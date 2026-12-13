using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LyricsOverlay.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace LyricsOverlay.App;

/// <summary>
/// The settings window. It is separate from the overlay, which stays a transparent layer with only lyrics on it.
/// Changes apply immediately and are saved automatically; closing this window never stops the program.
/// </summary>
internal sealed class SettingsWindow : Window
{
    private readonly AppController _c;
    private readonly List<Action> _sync = new();      // each one copies a setting into its control
    private bool _syncing;

    private readonly LyricsView _preview = new();
    private readonly Grid _previewBand = new();
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _sampleTimer = new() { Interval = TimeSpan.FromMilliseconds(2800) };
    private int _sampleIndex;

    private readonly TextBlock _spotifyText = new(), _songText = new(), _lyricsText = new(), _positionState = new();
    private ComboBox? _monitorCombo;

    private OverlaySettings S => _c.Settings;

    public SettingsWindow(AppController controller)
    {
        _c = controller;

        Title = "Spotify Lyrics Overlay: Settings";
        Width = 820;
        Height = 760;
        MinWidth = 720;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        var tabs = new TabControl { Margin = new Thickness(12, 12, 12, 6) };
        tabs.Items.Add(Tab("General", BuildGeneral()));
        tabs.Items.Add(Tab("Position", BuildPosition()));
        tabs.Items.Add(Tab("Layout", BuildLayout()));
        tabs.Items.Add(Tab("Typography", BuildTypography()));
        tabs.Items.Add(Tab("Animations", BuildAnimations()));
        tabs.Items.Add(Tab("Playback", BuildPlayback()));

        // live preview: the same renderer as the real overlay, over a wallpaper-like backdrop
        _previewBand.Children.Add(_preview);
        var backdrop = new Border
        {
            Height = 200,
            Margin = new Thickness(12, 0, 12, 12),
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x1B, 0x2A, 0x4A), Color.FromRgb(0x6B, 0x2D, 0x5C), 35),
            Child = new Viewbox { Stretch = Stretch.Uniform, Margin = new Thickness(6), Child = _previewBand },
        };
        var previewLabel = new TextBlock { Text = "Live preview", Opacity = 0.6, Margin = new Thickness(16, 0, 0, 4) };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(tabs, 0);
        Grid.SetRow(previewLabel, 1);
        Grid.SetRow(backdrop, 2);
        root.Children.Add(tabs);
        root.Children.Add(previewLabel);
        root.Children.Add(backdrop);
        Content = root;

        _preview.Opacity = 1;
        _sampleTimer.Tick += (_, _) => { _sampleIndex = (_sampleIndex + 1) % SampleLyrics.Lines.Length; ShowSample(); };
        _statusTimer.Tick += (_, _) => UpdateStatus();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized && S.MinimizeToTray) Hide(); };
        Closed += (_, _) => { _statusTimer.Stop(); _sampleTimer.Stop(); };

        RefreshMonitors();
        Sync();
        RefreshPreview();
        ShowSample();
        UpdateStatus();
        _sampleTimer.Start();
        _statusTimer.Start();
    }

    /// <summary>Brings the window to the front (also restores it from the tray).</summary>
    public void Present()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // ---------- live preview ----------

    public void RefreshPreview()
    {
        _preview.ApplySettings(S);
        var (w, h) = OverlayPlacement.BandSizeDips(S);
        _previewBand.Width = w;
        _previewBand.Height = h;
    }

    private void ShowSample()
    {
        var (p2, p1, cur, n1, n2) = SampleLyrics.At(_sampleIndex);
        _preview.Show(p2, p1, cur, n1, n2);
    }

    /// <summary>Re-reads every control from the settings (after the overlay or a shortcut changed something).</summary>
    public void SyncFromSettings() => Dispatcher.InvokeAsync(Sync);

    private void Sync()
    {
        _syncing = true;
        try { foreach (var refresh in _sync) refresh(); }
        finally { _syncing = false; }
    }

    private void UpdateStatus()
    {
        _spotifyText.Text = _c.SpotifyStatus();
        _songText.Text = _c.SongInfo();
        _lyricsText.Text = _c.LyricsInfo();
        _positionState.Text = S.Locked ? "Position is locked." : "Position is unlocked: drag the lyrics on your screen, then lock.";
    }

    // ---------- small UI building blocks ----------

    private void Commit(bool relayer = false, bool resync = false)
    {
        _c.NotifySettingsChanged(relayer);
        if (resync) Sync();
    }

    private static TabItem Tab(string header, UIElement page) => new()
    {
        Header = header,
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page },
    };

    private static StackPanel NewPage() => new() { Margin = new Thickness(18, 14, 18, 14) };

    private static void Header(StackPanel page, string text) =>
        page.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 8, 0, 10) });

    private static void Note(StackPanel page, string text) =>
        page.Children.Add(new TextBlock { Text = text, Opacity = 0.65, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

    private static Grid Row(string label, FrameworkElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(control, 1);
        grid.Children.Add(text);
        grid.Children.Add(control);
        return grid;
    }

    private CheckBox Check(string text, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Content = text, Margin = new Thickness(0, 0, 0, 10) };
        _sync.Add(() => box.IsChecked = get());
        box.Checked += (_, _) => { if (!_syncing) set(true); };
        box.Unchecked += (_, _) => { if (!_syncing) set(false); };
        return box;
    }

    private ComboBox EnumCombo<T>(Func<T> get, Action<T> set, Func<T, string>? label = null) where T : struct, Enum
    {
        var combo = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var value in Enum.GetValues<T>())
            combo.Items.Add(new ComboBoxItem { Content = label?.Invoke(value) ?? value.ToString(), Tag = value });
        _sync.Add(() =>
        {
            foreach (ComboBoxItem item in combo.Items)
                if (Equals(item.Tag, get())) combo.SelectedItem = item;
        });
        combo.SelectionChanged += (_, _) =>
        {
            if (_syncing || combo.SelectedItem is not ComboBoxItem item) return;
            set((T)item.Tag);
        };
        return combo;
    }

    /// <summary>A slider and a number box that edit the same value, with its unit (for example "640 px").</summary>
    private Grid NumberRow(string label, double min, double max, double step, string unit,
        Func<double> get, Action<double> set, Func<double>? maxFunc = null)
    {
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5, VerticalAlignment = VerticalAlignment.Center };
        var box = new TextBox { Width = 66, Margin = new Thickness(10, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Right };
        var unitText = new TextBlock { Text = unit, Width = 30, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
        var internalChange = false;

        void Show(double v)
        {
            internalChange = true;
            slider.Value = v;
            box.Text = v.ToString("0.##", CultureInfo.InvariantCulture);
            internalChange = false;
        }
        void Apply(double v)
        {
            v = Math.Clamp(Math.Round(v / step) * step, slider.Minimum, slider.Maximum);
            Show(v);
            if (!_syncing) set(v);
        }
        void FromBox()
        {
            if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) Apply(v);
            else Show(slider.Value);
        }

        slider.ValueChanged += (_, e) => { if (!internalChange) Apply(e.NewValue); };
        box.LostFocus += (_, _) => FromBox();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) FromBox(); };
        _sync.Add(() =>
        {
            if (maxFunc is not null) slider.Maximum = Math.Max(slider.Minimum + 1, maxFunc());
            Show(get());
        });

        var panel = new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(box, 1);
        Grid.SetColumn(unitText, 2);
        panel.Children.Add(slider);
        panel.Children.Add(box);
        panel.Children.Add(unitText);
        return Row(label, panel);
    }

    private static Button Btn(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    // ---------- General ----------

    private UIElement BuildGeneral()
    {
        var page = NewPage();
        Header(page, "Startup");

        page.Children.Add(Check("Start with Windows", () => S.StartWithWindows, on =>
        {
            if (!_c.SetStartWithWindows(on))
            {
                MessageBox.Show(this, "Windows would not let the startup entry be changed. See the log for details.",
                    "Start with Windows", MessageBoxButton.OK, MessageBoxImage.Warning);
                Sync();
            }
        }));
        Note(page, "Starts the program quietly in the tray when you sign in, with your saved settings, and begins watching Spotify.");

        page.Children.Add(Check("Also start automatically when Spotify is detected", () => S.LaunchWhenSpotifyDetected, on =>
        {
            if (!_c.SetLaunchWhenSpotifyDetected(on, out var error))
            {
                MessageBox.Show(this, "The scheduled task could not be changed:\n\n" + error,
                    "Launch when Spotify is detected", MessageBoxButton.OK, MessageBoxImage.Warning);
                Sync();
            }
        }));
        Note(page, "Adds a small Windows scheduled task that checks once a minute whether Spotify is running and starts this program if it is not already running. " +
                   "If you choose Exit from the tray while Spotify is open, it stays off until Spotify is restarted.");

        Header(page, "Behaviour");
        page.Children.Add(Check("Automatically show lyrics when Spotify starts playing", () => S.AutoShowLyrics, on =>
        {
            _c.SetAutoShow(on);
            Commit(resync: true);
        }));
        page.Children.Add(Check("Minimize the settings window to the system tray", () => S.MinimizeToTray, on =>
        {
            S.MinimizeToTray = on;
            Commit();
        }));
        page.Children.Add(new TextBlock
        {
            Text = "✓  Launches silently: this is a Windows program with no console window, and it does not depend on any terminal.",
            Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
        });

        Header(page, "Reset");
        Note(page, "Restores every setting (including position) to its default. Nothing is ever reset automatically.");
        var reset = Btn("Reset all settings to defaults…", () =>
        {
            var answer = MessageBox.Show(this, "Reset ALL settings, including the saved position, to their defaults?",
                "Reset to defaults", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes) _c.ResetSettings();
        });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(reset);
        return page;
    }

    // ---------- Position ----------

    private UIElement BuildPosition()
    {
        var page = NewPage();
        Header(page, "Lock");
        _positionState.Margin = new Thickness(0, 0, 0, 8);
        page.Children.Add(_positionState);

        var unlock = Btn("Unlock positioning", () => _c.Overlay.SetLocked(false));
        var lockButton = Btn("Lock positioning", () => _c.Overlay.SetLocked(true));
        _sync.Add(() => { unlock.IsEnabled = S.Locked; lockButton.IsEnabled = !S.Locked; });
        var lockRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        lockRow.Children.Add(unlock);
        lockRow.Children.Add(lockButton);
        page.Children.Add(lockRow);
        Note(page, "Unlocked, the lyrics float above your windows inside a faint outline: drag them anywhere, including other monitors. " +
                   "Locking puts them back behind your apps and saves the spot. Shortcut: Ctrl+Alt+L.");

        Header(page, "Where");
        _monitorCombo = new ComboBox { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
        _monitorCombo.SelectionChanged += (_, _) =>
        {
            if (_syncing || _monitorCombo.SelectedItem is not ComboBoxItem item) return;
            _c.Overlay.SelectMonitor((int)item.Tag);
        };
        _sync.Add(() =>
        {
            RefreshMonitors();
            var monitors = NativeMethods.GetMonitors();
            var index = OverlayPlacement.ResolveMonitor(S, monitors);
            foreach (ComboBoxItem item in _monitorCombo.Items)
                if ((int)item.Tag == index) _monitorCombo.SelectedItem = item;
        });
        page.Children.Add(Row("Monitor", _monitorCombo));

        page.Children.Add(NumberRow("Horizontal position", 0, 4000, 1, "px",
            () => _c.Overlay.CurrentPosition()?.X ?? 0,
            v => _c.Overlay.SetPositionPixels((int)v, _c.Overlay.CurrentPosition()?.Y ?? 0),
            () => _c.Overlay.CurrentPosition()?.MaxX ?? 4000));
        page.Children.Add(NumberRow("Vertical position", 0, 2500, 1, "px",
            () => _c.Overlay.CurrentPosition()?.Y ?? 0,
            v => _c.Overlay.SetPositionPixels(_c.Overlay.CurrentPosition()?.X ?? 0, (int)v),
            () => _c.Overlay.CurrentPosition()?.MaxY ?? 2500));
        Note(page, "Pixels from the top-left corner of the selected monitor to the top-left of the lyrics area.");

        var presets = new StackPanel { Orientation = Orientation.Horizontal };
        presets.Children.Add(Btn("Right side", () => _c.Overlay.UsePreset(OverlayPosition.Right)));
        presets.Children.Add(Btn("Left side", () => _c.Overlay.UsePreset(OverlayPosition.Left)));
        presets.Children.Add(Btn("Centre", () => _c.Overlay.UsePreset(OverlayPosition.Center)));
        presets.Children.Add(Btn("Restore last saved position", () => _c.Overlay.RestoreSavedPosition()));
        page.Children.Add(Row("Quick positions", presets));

        Header(page, "Layering");
        page.Children.Add(Row("Window layer", EnumCombo(() => S.Layer, v =>
        {
            S.Layer = v;
            Commit(relayer: true);
        }, v => v switch
        {
            OverlayLayer.Auto => "Auto: inside the desktop layer",
            OverlayLayer.Bottom => "Bottom: over wallpaper, behind apps",
            _ => "Above other apps",
        })));
        Note(page, "If the lyrics are ever invisible when locked, try another layer mode.");
        return page;
    }

    private void RefreshMonitors()
    {
        if (_monitorCombo is null) return;
        var monitors = NativeMethods.GetMonitors();
        var wasSyncing = _syncing;
        _syncing = true;
        _monitorCombo.Items.Clear();
        for (var i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            var name = i == 0 ? "Display 1 (primary)" : $"Display {i + 1}";
            _monitorCombo.Items.Add(new ComboBoxItem { Content = $"{name}: {m.Bounds.Width} × {m.Bounds.Height}", Tag = i });
        }
        _syncing = wasSyncing;
    }

    // ---------- Layout ----------

    private UIElement BuildLayout()
    {
        var page = NewPage();
        Header(page, "Size of the lyrics area");
        page.Children.Add(NumberRow("Width", OverlayPlacement.MinLyricsWidth, OverlayPlacement.MaxLyricsWidth, 10, "px",
            () => S.LyricsWidth, v => { S.LyricsWidth = v; Commit(); }));
        page.Children.Add(NumberRow("Height", OverlayPlacement.MinLyricsHeight, OverlayPlacement.MaxLyricsHeight, 10, "px",
            () => S.LyricsHeight, v => { S.LyricsHeight = v; Commit(); }));
        Note(page, "Width is how far a line may run before it wraps; height is the room for the previous, current and upcoming lines. " +
                   "They are independent. Lines wrap inside this area and are never drawn outside it. Sizes scale with Windows display zoom.");

        Header(page, "Lines");
        page.Children.Add(NumberRow("Visible lines", 1, 5, 1, "",
            () => S.VisibleLines, v => { S.VisibleLines = (int)v; Commit(); }));
        Note(page, "1 = current line only, 3 = previous + current + next, 5 = two on each side. A short height shows fewer lines automatically.");
        page.Children.Add(NumberRow("Line spacing", 0, 40, 1, "px", () => S.LineSpacing, v => { S.LineSpacing = v; Commit(); }));

        Header(page, "Alignment");
        page.Children.Add(Row("Horizontal alignment", EnumCombo(() => S.TextAlign, v => { S.TextAlign = v; Commit(); })));
        page.Children.Add(Row("Vertical alignment", EnumCombo(() => S.VerticalAlign, v => { S.VerticalAlign = v; Commit(); })));
        return page;
    }

    // ---------- Typography ----------

    private UIElement BuildTypography()
    {
        var page = NewPage();
        Header(page, "Font");

        var family = new ComboBox { IsEditable = true, Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var name in Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
            family.Items.Add(name);
        void ApplyFamily()
        {
            var text = family.Text.Trim();
            if (_syncing || text.Length == 0 || text == S.FontFamily) return;
            S.FontFamily = text;
            Commit();
        }
        _sync.Add(() => family.Text = S.FontFamily);
        family.SelectionChanged += (_, _) => { if (family.SelectedItem is string chosen && !_syncing) { S.FontFamily = chosen; Commit(); } };
        family.LostFocus += (_, _) => ApplyFamily();
        family.KeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyFamily(); };
        page.Children.Add(Row("Font family", family));

        var weight = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var w in new[] { "Light", "Normal", "Medium", "SemiBold", "Bold", "ExtraBold" }) weight.Items.Add(w);
        _sync.Add(() => weight.SelectedItem = S.FontWeight);
        weight.SelectionChanged += (_, _) => { if (!_syncing && weight.SelectedItem is string w) { S.FontWeight = w; Commit(); } };
        page.Children.Add(Row("Font weight", weight));

        page.Children.Add(NumberRow("Font size", OverlayPlacement.MinFontSize, OverlayPlacement.MaxFontSize, 1, "px",
            () => S.FontSize, v => { S.FontSize = v; Commit(); }));
        Note(page, "Long lines shrink slightly (never below about 80%) before they wrap.");
        page.Children.Add(Row("Font colour", ColorPicker()));

        Header(page, "Opacity and shadow");
        page.Children.Add(NumberRow("Text opacity", 10, 100, 1, "%", () => S.TextOpacity * 100, v => { S.TextOpacity = v / 100; Commit(); }));
        page.Children.Add(NumberRow("Shadow intensity", 0, 100, 1, "%", () => S.ShadowIntensity * 100, v => { S.ShadowIntensity = v / 100; Commit(); }));
        page.Children.Add(NumberRow("Previous-line opacity", 0, 100, 1, "%", () => S.PreviousLineOpacity * 100, v => { S.PreviousLineOpacity = v / 100; Commit(); }));
        page.Children.Add(NumberRow("Upcoming-line opacity", 0, 100, 1, "%", () => S.UpcomingLineOpacity * 100, v => { S.UpcomingLineOpacity = v / 100; Commit(); }));
        return page;
    }

    private static Brush BrushFor(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return Brushes.White; }
    }

    private FrameworkElement ColorPicker()
    {
        var box = new TextBox { Width = 100, VerticalContentAlignment = VerticalAlignment.Center };
        var swatch = new Border
        {
            Width = 28, Height = 28, Margin = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(6),
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
        };
        var pick = new Button { Content = "Choose…", Padding = new Thickness(12, 4, 12, 4) };

        void Show() { box.Text = S.TextColor; swatch.Background = BrushFor(S.TextColor); }
        void TryApply()
        {
            if (_syncing) return;
            var text = box.Text.Trim();
            if (!text.StartsWith('#')) text = "#" + text;
            if (Regex.IsMatch(text, @"^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$"))
            {
                S.TextColor = text.ToUpperInvariant();
                Commit();
            }
            Show();
        }
        _sync.Add(Show);
        box.LostFocus += (_, _) => TryApply();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) TryApply(); };
        pick.Click += (_, _) =>
        {
            var current = (Color)ColorConverter.ConvertFromString(S.TextColor);
            using var dialog = new WinForms.ColorDialog { FullOpen = true, Color = Drawing.Color.FromArgb(current.R, current.G, current.B) };
            if (dialog.ShowDialog() == WinForms.DialogResult.OK)
            {
                S.TextColor = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
                Commit();
                Show();
            }
        };

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(box);
        panel.Children.Add(swatch);
        panel.Children.Add(pick);
        return panel;
    }

    // ---------- Animations ----------

    private UIElement BuildAnimations()
    {
        var page = NewPage();
        Header(page, "Fades");
        page.Children.Add(NumberRow("Fade-in duration", 50, 3000, 10, "ms", () => S.FadeInMs, v => { S.FadeInMs = v; Commit(); }));
        Note(page, "How quickly the lyrics appear when playback starts or resumes.");
        page.Children.Add(NumberRow("Fade-out duration", 50, 3000, 10, "ms", () => S.FadeOutMs, v => { S.FadeOutMs = v; Commit(); }));
        Note(page, "How quickly they disappear on pause or when Spotify stops.");
        page.Children.Add(NumberRow("Line transition speed", 50, 2000, 10, "ms", () => S.AnimationMs, v => { S.AnimationMs = v; Commit(); }));
        Note(page, "The cross-fade between one line and the next. Smaller is faster.");

        Header(page, "Word highlighting");
        var words = new CheckBox { Content = "Highlight words as they are sung", IsEnabled = false, Margin = new Thickness(0, 0, 0, 6) };
        page.Children.Add(words);
        Note(page, "Not available: the lyrics source only provides timing for whole lines, not individual words, so there is nothing to highlight.");
        return page;
    }

    // ---------- Playback ----------

    private UIElement BuildPlayback()
    {
        var page = NewPage();
        Header(page, "Spotify");
        page.Children.Add(Row("Connection", _spotifyText));
        page.Children.Add(Row("Current song", _songText));
        page.Children.Add(Row("Lyrics", _lyricsText));
        _songText.TextWrapping = TextWrapping.Wrap;

        Header(page, "Visibility");
        page.Children.Add(Check("Automatically show lyrics when Spotify is playing", () => S.AutoShowLyrics, on =>
        {
            _c.SetAutoShow(on);
            Commit(resync: true);
        }));
        page.Children.Add(Row("When Spotify is paused", EnumCombo(() => S.WhenPaused, v => { S.WhenPaused = v; Commit(); },
            v => v == PausedBehavior.Hide ? "Hide the lyrics" : "Keep the lyrics visible")));
        page.Children.Add(Row("When Spotify closes", new TextBlock { Text = "The lyrics hide (there is nothing to follow).", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 }));

        Header(page, "Timing");
        page.Children.Add(NumberRow("Sync offset", -2000, 2000, 50, "ms", () => S.SyncOffsetMs, v => { S.SyncOffsetMs = (int)v; Commit(); }));
        Note(page, "Positive makes the lyrics appear earlier, negative later. Useful with Bluetooth speakers. Shortcuts: Ctrl+Alt+. and Ctrl+Alt+,");
        return page;
    }
}
