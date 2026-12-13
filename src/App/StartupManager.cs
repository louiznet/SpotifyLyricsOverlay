using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using LyricsOverlay.Core;
using Microsoft.Win32;

namespace LyricsOverlay.App;

/// <summary>
/// Windows startup integration.
///   Start with Windows: a value under HKCU\...\Run (no admin rights, the standard per-user mechanism).
///   Launch when Spotify is detected: a per-user Task Scheduler task that runs "--if-spotify" once a minute.
/// </summary>
internal sealed class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string ExePath => Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine the program path");

    private static string SuppressFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpotifyLyricsOverlay", "suppress-launch.txt");

    // ---------- Start with Windows ----------

    public bool IsRunKeyRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(StartupSupport.RunValueName) is string;
    }

    public void SetRunKey(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (enabled) key.SetValue(StartupSupport.RunValueName, StartupSupport.RunCommand(ExePath));
        else key.DeleteValue(StartupSupport.RunValueName, throwOnMissingValue: false);
    }

    // ---------- Launch when Spotify is detected ----------

    public bool SetLauncherTask(bool enabled, out string error)
    {
        error = "";
        try
        {
            if (!enabled)
            {
                var code = RunSchtasks($"/Delete /TN \"{StartupSupport.LauncherTaskName}\" /F", out var output);
                // "cannot find" just means it was already gone
                if (code != 0 && !output.Contains("cannot find", StringComparison.OrdinalIgnoreCase) &&
                    !output.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
                {
                    error = output;
                    return false;
                }
                return true;
            }

            var xml = StartupSupport.LauncherTaskXml(ExePath, WindowsIdentity.GetCurrent().Name);
            var tmp = Path.Combine(Path.GetTempPath(), $"lyrics-launcher-{Guid.NewGuid():N}.xml");
            File.WriteAllText(tmp, xml, Encoding.Unicode);   // Task Scheduler wants UTF-16
            try
            {
                var code = RunSchtasks($"/Create /TN \"{StartupSupport.LauncherTaskName}\" /XML \"{tmp}\" /F", out var output);
                if (code != 0) { error = output; return false; }
                return true;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool IsLauncherTaskPresent()
    {
        try { return RunSchtasks($"/Query /TN \"{StartupSupport.LauncherTaskName}\"", out _) == 0; }
        catch { return false; }
    }

    private static int RunSchtasks(string arguments, out string output)
    {
        var psi = new ProcessStartInfo("schtasks.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start schtasks.exe");
        var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        output = text.Trim();
        return process.ExitCode;
    }

    // ---------- the launcher's decision ----------

    /// <summary>Start time of the running Spotify (earliest process), or null when Spotify is not running.</summary>
    public static long? SpotifyStartTicks()
    {
        long? earliest = null;
        foreach (var process in Process.GetProcessesByName("Spotify"))
        {
            try
            {
                var ticks = process.StartTime.ToUniversalTime().Ticks;
                if (earliest is null || ticks < earliest) earliest = ticks;
            }
            catch { earliest ??= 1; /* running, but its start time is not readable */ }
            finally { process.Dispose(); }
        }
        return earliest;
    }

    private static long? ReadSuppressed()
    {
        try { return long.TryParse(File.ReadAllText(SuppressFile).Trim(), out var v) ? v : null; }
        catch { return null; }
    }

    /// <summary>Used by "--if-spotify": start only if Spotify is running and you did not just choose Exit during this Spotify session.</summary>
    public static bool ShouldLaunchNow()
    {
        var spotify = SpotifyStartTicks();
        var launch = LaunchPolicy.ShouldLaunch(spotify, ReadSuppressed());
        if (launch) { try { File.Delete(SuppressFile); } catch { } }
        return launch;
    }

    /// <summary>Called on Exit: stay off until Spotify itself is restarted, instead of reappearing a minute later.</summary>
    public void RecordExitWhileSpotifyRunning()
    {
        var spotify = SpotifyStartTicks();
        if (spotify is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(SuppressFile)!);
        File.WriteAllText(SuppressFile, spotify.Value.ToString());
    }
}
