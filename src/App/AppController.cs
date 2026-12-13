using System.Net.Http;
using System.Diagnostics;
using System.Windows;
using LyricsOverlay.Core;
using LyricsOverlay.Platform;

namespace LyricsOverlay.App;

/// <summary>Owns everything that lives for the whole session and wires the pieces together.</summary>
internal sealed class AppController : IDisposable
{
    private readonly Application _app;
    private readonly HttpClient _http;
    private readonly List<IDisposable> _hotkeys = new();
    private TrayIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private bool _disposed;

    public StartupArgs Args { get; }
    public SettingsStore Store { get; }
    public OverlaySettings Settings => Store.Settings;
    public OverlayWindow Overlay { get; }
    public LyricsCoordinator Coordinator { get; }
    public SpotifySmtcMonitor Source { get; }
    public StartupManager Startup { get; } = new();
    public bool IsExiting { get; private set; }

    public AppController(Application app, StartupArgs args, string root, SettingsStore store, SingleInstance instance)
    {
        _app = app;
        Args = args;
        Store = store;

        Overlay = new OverlayWindow(Settings);
        Overlay.SettingsChanged += OnOverlaySettingsChanged;

        _http = LrcLibClient.CreateHttpClient();
        var provider = new LyricsProvider(new LrcLibClient(_http), Path.Combine(root, "cache"));
        Source = new SpotifySmtcMonitor();
        Coordinator = new LyricsCoordinator(Source, provider);
        Coordinator.Tracker.Offset = TimeSpan.FromMilliseconds(Settings.SyncOffsetMs);
        Coordinator.Tracker.FrameChanged += Overlay.OnFrame;
        Coordinator.Tracker.StatusChanged += Overlay.OnStatus;

        Overlay.SetUserHidden(!Settings.AutoShowLyrics);   // when automatic display is off, lyrics wait for "Show lyrics"
        instance.ActivationRequested += () => _app.Dispatcher.InvokeAsync(OpenSettings);
    }

    public void Start()
    {
        _tray = new TrayIcon(this);
        RegisterHotkeys();
        Overlay.Show();

        // Watches Spotify continuously, but only reacts to change events, so it idles at about zero CPU.
        _ = Task.Run(async () =>
        {
            try { await Source.StartAsync(); }
            catch (Exception ex) { AppLog.Info($"Spotify monitor failed to start: {ex}"); }
        });

        _app.SessionEnding += (_, _) => Store.Flush();   // Windows shutting down: make sure settings are on disk
        _app.Exit += (_, _) => Store.Flush();

        ReconcileStartupInBackground();
        ShowLoadNotice();
        if (!Args.Silent) OpenSettings();
    }

    // ---------- settings plumbing ----------

    /// <summary>Called after a setting changed: apply it everywhere and save it (debounced).</summary>
    public void NotifySettingsChanged(bool relayer = false)
    {
        Coordinator.Tracker.Offset = TimeSpan.FromMilliseconds(Settings.SyncOffsetMs);
        Overlay.Refresh(relayer);
        Store.RequestSave();
        _settingsWindow?.RefreshPreview();
    }

    private void OnOverlaySettingsChanged()
    {
        Store.RequestSave();
        _settingsWindow?.SyncFromSettings();
    }

    public void ResetSettings()
    {
        Store.ResetToDefaults();
        try { Startup.SetRunKey(false); } catch (Exception ex) { AppLog.Info($"Could not clear the Windows startup entry: {ex.Message}"); }
        Startup.SetLauncherTask(false, out _);
        Overlay.SetUserHidden(!Settings.AutoShowLyrics);
        NotifySettingsChanged(relayer: true);
        _settingsWindow?.SyncFromSettings();
        AppLog.Info("Settings reset to defaults (by request)");
    }

    // ---------- general options ----------

    public bool SetStartWithWindows(bool enabled)
    {
        try
        {
            Startup.SetRunKey(enabled);
            Settings.StartWithWindows = enabled;
            Store.RequestSave();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Info($"Could not change the Windows startup entry: {ex.Message}");
            return false;
        }
    }

    public bool SetLaunchWhenSpotifyDetected(bool enabled, out string error)
    {
        var ok = Startup.SetLauncherTask(enabled, out error);
        if (ok)
        {
            Settings.LaunchWhenSpotifyDetected = enabled;
            Store.RequestSave();
        }
        else AppLog.Info($"Could not {(enabled ? "create" : "remove")} the Spotify launcher task: {error}");
        return ok;
    }

    public void SetAutoShow(bool enabled)
    {
        Settings.AutoShowLyrics = enabled;
        Overlay.SetUserHidden(!enabled);
        Store.RequestSave();
    }

    /// <summary>Keeps Windows' startup entries in line with the saved choices (and repairs them if the program was moved).</summary>
    private void ReconcileStartupInBackground() => Task.Run(() =>
    {
        try
        {
            if (Settings.StartWithWindows) Startup.SetRunKey(true);
            else if (Startup.IsRunKeyRegistered())
            {
                // the system says it is enabled: trust that, never silently switch it off
                _app.Dispatcher.InvokeAsync(() => { Settings.StartWithWindows = true; Store.RequestSave(); _settingsWindow?.SyncFromSettings(); });
            }

            if (Settings.LaunchWhenSpotifyDetected && !Startup.SetLauncherTask(true, out var error))
                AppLog.Info($"Could not refresh the Spotify launcher task: {error}");
        }
        catch (Exception ex) { AppLog.Info($"Startup check failed: {ex.Message}"); }
    });

    private void ShowLoadNotice()
    {
        switch (Store.LoadResult)
        {
            case SettingsLoadResult.RecoveredFromBackup:
                AppLog.Info("Settings file was damaged; restored from the last good backup. " + string.Join("; ", Store.Notes));
                _tray?.ShowBalloon("Settings restored", "Your settings file was damaged, so the last good backup was used. The damaged file was kept.");
                break;
            case SettingsLoadResult.CorruptUsedDefaults:
                AppLog.Info("Settings file was damaged and no backup was usable; defaults are in use. " + string.Join("; ", Store.Notes));
                _tray?.ShowBalloon("Settings could not be read", "Default settings are in use. Your damaged settings file was kept next to the new one.");
                break;
            default:
                if (Store.Notes.Count > 0) AppLog.Info("Settings adjusted while loading: " + string.Join("; ", Store.Notes));
                break;
        }
    }

    // ---------- keyboard shortcuts (work from anywhere) ----------

    private void RegisterHotkeys()
    {
        const uint mods = GlobalHotkey.MOD_CONTROL | GlobalHotkey.MOD_ALT;
        _hotkeys.Add(new GlobalHotkey(1, mods, 0x4C, () => Overlay.ToggleLock(), "Ctrl+Alt+L (lock / unlock)"));
        _hotkeys.Add(new GlobalHotkey(2, mods, 0x48, () => Overlay.ToggleHidden(), "Ctrl+Alt+H (show / hide)"));
        _hotkeys.Add(new GlobalHotkey(3, mods, 0x54, () => Overlay.ToggleTestMode(), "Ctrl+Alt+T (test mode)"));
        _hotkeys.Add(new GlobalHotkey(4, mods, 0x53, () => OpenSettings(), "Ctrl+Alt+S (settings)"));
        _hotkeys.Add(new GlobalHotkey(5, mods, 0xBE, () => NudgeOffset(+100), "Ctrl+Alt+. (lyrics earlier)"));
        _hotkeys.Add(new GlobalHotkey(6, mods, 0xBC, () => NudgeOffset(-100), "Ctrl+Alt+, (lyrics later)"));
    }

    private void NudgeOffset(int deltaMs)
    {
        Settings.SyncOffsetMs = Math.Clamp(Settings.SyncOffsetMs + deltaMs, -5000, 5000);
        NotifySettingsChanged();
        _settingsWindow?.SyncFromSettings();
        AppLog.Info($"Sync offset: {Settings.SyncOffsetMs:+0;-0;0} ms");
    }

    // ---------- windows ----------

    public void OpenSettings()
    {
        if (IsExiting) return;
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;   // closing it never ends the program
        }
        _settingsWindow.Present();
    }

    // ---------- status text for the settings window ----------

    public string SpotifyStatus()
    {
        if (!Source.IsSessionAttached) return "Spotify not detected. Open Spotify and play a song.";
        return Coordinator.LastSnapshot?.State switch
        {
            PlaybackState.Playing => "Connected: Spotify is playing",
            PlaybackState.Paused => "Connected: Spotify is paused",
            _ => "Connected: nothing is playing",
        };
    }

    public string SongInfo()
    {
        var t = Coordinator.LastSnapshot?.Track;
        return t is null ? "No song" : $"{t.Title}  by  {t.Artist}   [{t.Album}]   {t.Duration:m\\:ss}";
    }

    public string LyricsInfo() => Coordinator.CurrentLyrics.Kind switch
    {
        LyricsKind.Synced => $"Synced lyrics ({Coordinator.CurrentLyrics.Lines.Count} lines)",
        LyricsKind.PlainOnly => "Plain lyrics with approximate timing",
        LyricsKind.Instrumental => "Instrumental",
        _ => "No lyrics yet (none found, or still loading)",
    };

    // ---------- leaving ----------

    public void Exit(bool rememberExit = true)
    {
        if (IsExiting) return;
        IsExiting = true;
        try { if (rememberExit && Settings.LaunchWhenSpotifyDetected) Startup.RecordExitWhileSpotifyRunning(); }
        catch (Exception ex) { AppLog.Info($"Could not record exit: {ex.Message}"); }
        Dispose();
        _app.Shutdown();
    }

    public void Restart()
    {
        try { Process.Start(new ProcessStartInfo(StartupManager.ExePath, "--restarted") { UseShellExecute = false }); }
        catch (Exception ex)
        {
            AppLog.Info($"Could not restart: {ex.Message}");
            return;
        }
        Exit(rememberExit: false);   // the new copy waits for this one to release the instance lock
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsExiting = true;
        _tray?.Dispose();
        foreach (var hotkey in _hotkeys) hotkey.Dispose();
        _settingsWindow?.Close();
        Store.Flush();
        Coordinator.Dispose();
        Source.Dispose();
        _http.Dispose();
        Store.Dispose();
        Overlay.Close();
    }
}
