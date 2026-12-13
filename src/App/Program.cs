using System.Windows;
using LyricsOverlay.Core;

namespace LyricsOverlay.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var options = StartupArgs.Parse(args);

        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpotifyLyricsOverlay");
        Directory.CreateDirectory(Path.Combine(root, "logs"));
        SetUpLogging(Path.Combine(root, "logs", "app.log"));

        // One copy only. A second launch asks the running copy to open its settings, then exits.
        using var instance = SingleInstance.Create(waitForPrevious: options.Restarted);
        if (!instance.IsPrimary)
        {
            if (!options.Silent) instance.SignalExisting();
            return 0;
        }

        // The Windows scheduled launcher: do nothing unless Spotify is running (and exit before any UI exists).
        if (options.IfSpotify && !StartupManager.ShouldLaunchNow()) return 0;

        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Info($"Unhandled exception: {e.ExceptionObject}");

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            AppLog.Info($"Error in the interface (the program keeps running): {e.Exception}");
            e.Handled = true;
        };

        var store = new SettingsStore(Path.Combine(root, "settings.json"));
        using var controller = new AppController(app, options, root, store, instance);
        controller.Start();
        app.Run();
        return 0;
    }

    private static void SetUpLogging(string logFile)
    {
        try
        {
            if (File.Exists(logFile) && new FileInfo(logFile).Length > 1_000_000)
                File.Move(logFile, Path.ChangeExtension(logFile, ".old.log"), overwrite: true);
        }
        catch { /* logging must never stop the program */ }

        var gate = new object();
        AppLog.Sink = line =>
        {
            try { lock (gate) File.AppendAllText(logFile, line + Environment.NewLine); }
            catch { }
        };
        AppLog.Info("---- started ----");
    }
}
