using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LyricsOverlay.Core;
using Microsoft.Win32;

namespace LyricsOverlay.App;

/// <summary>Where the overlay is, as one unit, so "restore last saved position" can put all of it back.</summary>
internal sealed record PositionState(
    OverlayPosition Position, double CustomX, double CustomY, double? ExactX, double? ExactY,
    int? ExactW, int? ExactH, int MonitorIndex, string MonitorDeviceName)
{
    public static PositionState From(OverlaySettings s) => new(s.Position, s.CustomX, s.CustomY, s.ExactX, s.ExactY,
        s.ExactMonitorWidth, s.ExactMonitorHeight, s.MonitorIndex, s.MonitorDeviceName);

    public void ApplyTo(OverlaySettings s)
    {
        s.Position = Position; s.CustomX = CustomX; s.CustomY = CustomY; s.ExactX = ExactX; s.ExactY = ExactY;
        s.ExactMonitorWidth = ExactW; s.ExactMonitorHeight = ExactH; s.MonitorIndex = MonitorIndex; s.MonitorDeviceName = MonitorDeviceName;
    }
}

/// <summary>Where the band currently is, relative to its monitor, for the settings window.</summary>
internal sealed record PositionInfo(int X, int Y, int MaxX, int MaxY, int MonitorIndex);

/// <summary>
/// The lyrics overlay: a transparent window that only draws the lyric text.
/// Locked, it lives behind your apps and ignores the mouse.
/// Unlocked, it floats so it can be dragged anywhere, then locks back into place.
/// It is created once and never recreated, so nothing flickers.
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly OverlaySettings _s;
    private readonly LyricsView _view = new();
    private readonly Border _frame = new() { CornerRadius = new CornerRadius(14) };

    private readonly DispatcherTimer _testTimer = new() { Interval = TimeSpan.FromMilliseconds(2800) };
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };   // grace period against flicker
    private readonly DispatcherTimer _layerTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _displayTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    private DesktopLayerController? _layer;
    private LyricsFrame? _lastFrame;
    private PlaybackStatus _status = PlaybackStatus.Closed;
    private bool _hasLyrics, _testMode, _userHidden, _rootShown;
    private int _testIndex;
    private PositionState _savedPosition;

    // dragging
    private bool _dragging;
    private NativeMethods.POINT _dragCursor;
    private NativeMethods.RECT _dragStart;
    private PixelRect _dragBand;

    /// <summary>Raised when something worth saving changed (a drop, lock/unlock, a position edit).</summary>
    public event Action? SettingsChanged;

    public OverlayWindow(OverlaySettings settings)
    {
        _s = settings;
        _savedPosition = PositionState.From(settings);

        Title = "Lyrics overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        UseLayoutRounding = true;

        _view.Opacity = 0;
        _frame.Child = _view;
        Content = _frame;

        _testTimer.Tick += (_, _) => { _testIndex = (_testIndex + 1) % SampleLyrics.Lines.Length; ShowSample(); };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!ShouldShowNow()) FadeRoot(false);
        };
        _layerTimer.Tick += (_, _) => _layer?.Maintain();
        _displayTimer.Tick += (_, _) =>
        {
            _displayTimer.Stop();
            ApplyPlacement();
            AppLog.Info("Display configuration changed: overlay position re-applied");
        };

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        Loaded += (_, _) =>
        {
            ApplyInputState();
            ApplyLayer();
            UpdatePreview();        // starts in the preview if it was left unlocked
            EvaluateVisibility();
            _layerTimer.Start();
        };

        ApplySettings();
    }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    // ---------- state the tray and settings window read ----------

    public bool IsLocked => _s.Locked;
    public bool IsHidden => _userHidden;
    public bool TestMode => _testMode;

    // ---------- native window behaviour ----------

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = Handle;
        var ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
            ex | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        _layer = new DesktopLayerController(hwnd);
        ApplyPlacement();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.InvokeAsync(ApplyPlacement);   // WPF resizes on a DPI change; put our pixel size back
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _testTimer.Stop(); _hideTimer.Stop(); _layerTimer.Stop(); _displayTimer.Stop();
        base.OnClosed(e);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.InvokeAsync(() => { _displayTimer.Stop(); _displayTimer.Start(); });   // wait for the change to settle

    /// <summary>Click-through while locked; mouse-aware (with a faint outline) while unlocked so it can be dragged.</summary>
    private void ApplyInputState()
    {
        var hwnd = Handle;
        if (hwnd != IntPtr.Zero)
        {
            var ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            var transparent = _s.Locked && _s.ClickThrough;
            ex = transparent ? ex | NativeMethods.WS_EX_TRANSPARENT : ex & ~NativeMethods.WS_EX_TRANSPARENT;
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, ex);
        }

        if (_s.Locked)
        {
            _frame.Background = null;
            _frame.BorderBrush = null;
            _frame.BorderThickness = new Thickness(0);
            Cursor = null;
        }
        else
        {
            _frame.Background = new SolidColorBrush(Color.FromArgb(0x3A, 0, 0, 0));   // faint tint: shows the grab area and receives the mouse
            _frame.BorderBrush = new SolidColorBrush(Color.FromArgb(0xB4, 255, 255, 255));
            _frame.BorderThickness = new Thickness(1.5);
            Cursor = Cursors.SizeAll;
        }
    }

    /// <summary>Puts the window in the right layer for the current lock state and layer mode.</summary>
    private void ApplyLayer()
    {
        var rect = ComputeRect();
        if (_layer is null || rect is null) return;
        var r = rect.Value;

        if (!_s.Locked || _s.Layer == OverlayLayer.AboveApps)
        {
            _layer.Float(r);
            if (_s.Locked) AppLog.Info("Layer: above other windows");
            return;
        }

        if (_s.Layer == OverlayLayer.Bottom)
        {
            _layer.PlaceBottom(r);
            AppLog.Info("Layer: bottom of the window stack, just above the wallpaper");
            return;
        }

        if (_layer.TryAttach(r, out var info))
        {
            AppLog.Info($"Layer: inside the desktop layer, behind all apps ({info})");
        }
        else
        {
            AppLog.Info($"Layer: could not attach to the desktop ({info}); using the bottom-of-stack fallback");
            _layer.PlaceBottom(r);
        }
    }

    private (PixelRect Band, MonitorGeometry Monitor, int Index)? ComputeBand()
    {
        var monitors = NativeMethods.GetMonitors();
        if (monitors.Count == 0) return null;
        var index = OverlayPlacement.ResolveMonitor(_s, monitors);
        return (OverlayPlacement.Compute(_s, monitors[index]), monitors[index], index);
    }

    private PixelRect? ComputeRect() => ComputeBand()?.Band;

    /// <summary>Moves/resizes the band without touching its layer.</summary>
    private void ApplyPlacement()
    {
        var rect = ComputeRect();
        if (_layer is null || rect is null) return;
        _layer.Move(rect.Value);
    }

    // ---------- appearance ----------

    /// <summary>Re-applies every setting. Call on the UI thread (or use <see cref="Refresh"/>).</summary>
    public void ApplySettings()
    {
        _view.ApplySettings(_s);
        ApplyInputState();
        ApplyPlacement();
    }

    /// <summary>Applies settings from any thread; set <paramref name="relayer"/> to also re-apply the layer mode.</summary>
    public void Refresh(bool relayer = false) => Dispatcher.Invoke(() =>
    {
        ApplySettings();
        if (relayer)
        {
            ApplyLayer();
            UpdatePreview();   // the lock state may have changed (for example after a reset)
        }
        EvaluateVisibility();
    });

    private void ShowFrame(LyricsFrame f) => _view.Show(f.Previous2, f.Previous, f.Current, f.Next, f.Next2);

    // ---------- visibility: while Spotify plays (or paused, if kept) and lyrics exist ----------

    private bool Previewing => _testMode || !_s.Locked;

    private bool ShouldShowNow() =>
        OverlayVisibility.ShouldShow(_status, _hasLyrics, _userHidden, Previewing, _s.WhenPaused);

    private void EvaluateVisibility()
    {
        if (ShouldShowNow())
        {
            _hideTimer.Stop();      // coming back (or never left): show at once
            FadeRoot(true);
        }
        else if (_rootShown && !_hideTimer.IsEnabled)
        {
            _hideTimer.Start();     // hide only if it stays hidden for a moment, so track changes do not flicker
        }
    }

    private void FadeRoot(bool visible)
    {
        if (_rootShown == visible) return;
        _rootShown = visible;
        _view.FadeTo(visible, visible ? _s.FadeInMs : _s.FadeOutMs);
    }

    // ---------- feeds from the lyrics engine (any thread) ----------

    public void OnFrame(LyricsFrame frame) => Dispatcher.InvokeAsync(() =>
    {
        _lastFrame = frame;
        _hasLyrics = frame.Kind != LyricsKind.None;
        if (!Previewing) ShowFrame(frame);
        EvaluateVisibility();
    });

    public void OnStatus(PlaybackStatus status) => Dispatcher.InvokeAsync(() =>
    {
        _status = status;
        EvaluateVisibility();
    });

    // ---------- preview (test mode, or unlocked for moving) ----------

    private void UpdatePreview()
    {
        if (Previewing)
        {
            if (_testTimer.IsEnabled) return;
            _testIndex = 0;
            ShowSample();
            _testTimer.Start();
        }
        else if (_testTimer.IsEnabled)
        {
            _testTimer.Stop();
            if (_lastFrame is not null) ShowFrame(_lastFrame);
            else _view.Show(null, null, null, null, null);
        }
    }

    private void ShowSample()
    {
        var (p2, p1, cur, n1, n2) = SampleLyrics.At(_testIndex);
        _view.Show(p2, p1, cur, n1, n2);
    }

    // ---------- controls (any thread) ----------

    public void SetUserHidden(bool hidden) => Dispatcher.Invoke(() =>
    {
        _userHidden = hidden;
        EvaluateVisibility();
    });

    public void ToggleHidden() => SetUserHidden(!_userHidden);

    /// <summary>Shows sample lyrics so you can judge the look without playing music.</summary>
    public void ToggleTestMode() => Dispatcher.Invoke(() =>
    {
        _testMode = !_testMode;
        UpdatePreview();
        EvaluateVisibility();
    });

    public void ToggleLock() => SetLocked(!_s.Locked);

    public void SetLocked(bool locked) => Dispatcher.Invoke(() =>
    {
        if (_s.Locked == locked) return;
        if (_dragging) { _dragging = false; ReleaseMouseCapture(); }
        _s.Locked = locked;
        if (locked) _savedPosition = PositionState.From(_s);   // the position you just chose becomes the one to restore
        ApplyInputState();
        ApplyLayer();          // unlocked -> floats above apps so you can grab it; locked -> back to the chosen layer
        UpdatePreview();
        EvaluateVisibility();
        SettingsChanged?.Invoke();
        AppLog.Info(locked
            ? "Position locked"
            : "Unlocked: drag the lyrics where you want them, then lock again (Ctrl+Alt+L, the tray menu, or Settings)");
    });

    // ---------- position edits from the settings window ----------

    public void UsePreset(OverlayPosition preset) => Dispatcher.Invoke(() =>
    {
        _s.Position = preset;
        ApplyPlacement();
        SettingsChanged?.Invoke();
    });

    public void SelectMonitor(int index) => Dispatcher.Invoke(() =>
    {
        var monitors = NativeMethods.GetMonitors();
        if (index < 0 || index >= monitors.Count) return;
        _s.MonitorIndex = index;
        _s.MonitorDeviceName = monitors[index].DeviceName;
        ApplyPlacement();
        SettingsChanged?.Invoke();
    });

    /// <summary>Sets an exact position, in pixels from the top-left of the selected monitor.</summary>
    public void SetPositionPixels(int x, int y) => Dispatcher.Invoke(() =>
    {
        var current = ComputeBand();
        if (current is null) return;
        var (band, monitor, index) = current.Value;
        var moved = new PixelRect(monitor.Bounds.Left + x, monitor.Bounds.Top + y,
            monitor.Bounds.Left + x + band.Width, monitor.Bounds.Top + y + band.Height);
        OverlayPlacement.SetCustom(_s, index, monitor, moved);
        ApplyPlacement();
        SettingsChanged?.Invoke();
    });

    /// <summary>Goes back to the position you last locked in (undoes drags made while unlocked).</summary>
    public void RestoreSavedPosition() => Dispatcher.Invoke(() =>
    {
        _savedPosition.ApplyTo(_s);
        ApplyPlacement();
        SettingsChanged?.Invoke();
        AppLog.Info("Restored the last saved position");
    });

    internal PositionInfo? CurrentPosition() => Dispatcher.Invoke(() =>
    {
        var current = ComputeBand();
        if (current is null) return null;
        var (band, monitor, index) = current.Value;
        return new PositionInfo(band.Left - monitor.Bounds.Left, band.Top - monitor.Bounds.Top,
            Math.Max(0, monitor.Bounds.Width - band.Width), Math.Max(0, monitor.Bounds.Height - band.Height), index);
    });

    // ---------- dragging (only while unlocked) ----------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_s.Locked || _layer is null) return;
        NativeMethods.GetCursorPos(out _dragCursor);
        NativeMethods.GetWindowRect(Handle, out _dragStart);
        _dragBand = new PixelRect(_dragStart.Left, _dragStart.Top, _dragStart.Right, _dragStart.Bottom);
        _dragging = true;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging || _layer is null) return;
        NativeMethods.GetCursorPos(out var p);
        var x = _dragStart.Left + (p.X - _dragCursor.X);
        var y = _dragStart.Top + (p.Y - _dragCursor.Y);
        _dragBand = new PixelRect(x, y, x + _dragStart.Width, y + _dragStart.Height);
        _layer.Move(_dragBand);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        CommitDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!_dragging) return;
        _dragging = false;
        CommitDrag();
    }

    /// <summary>Records where the band was dropped (exact pixels, fractions and monitor) and asks for it to be saved.</summary>
    private void CommitDrag()
    {
        var monitors = NativeMethods.GetMonitors();
        if (monitors.Count == 0) return;
        var index = OverlayPlacement.MonitorIndexFor(_dragBand, monitors);
        OverlayPlacement.SetCustom(_s, index, monitors[index], _dragBand);
        ApplyPlacement();   // also keeps the band fully on its monitor
        SettingsChanged?.Invoke();
        AppLog.Info($"Position remembered: monitor {index}, {_s.ExactX:0} px across, {_s.ExactY:0} px down");
    }
}
