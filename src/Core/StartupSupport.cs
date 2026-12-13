using System.Security;

namespace LyricsOverlay.Core;

/// <summary>Command-line flags the app understands.</summary>
public sealed record StartupArgs(bool Startup, bool IfSpotify, bool Restarted)
{
    /// <summary>Background launches (Windows sign-in, the Spotify launcher task) stay quiet: tray only, no settings window.</summary>
    public bool Silent => Startup || IfSpotify;

    public static StartupArgs Parse(IEnumerable<string> args)
    {
        var set = new HashSet<string>(args, StringComparer.OrdinalIgnoreCase);
        return new StartupArgs(set.Contains("--startup"), set.Contains("--if-spotify"), set.Contains("--restarted"));
    }
}

public static class StartupSupport
{
    public const string RunValueName = "SpotifyLyricsOverlay";
    public const string LauncherTaskName = "SpotifyLyricsOverlay Launcher";

    /// <summary>Value stored under HKCU\...\Run so Windows starts the app at sign-in, straight into the tray.</summary>
    public static string RunCommand(string exePath) => $"\"{exePath}\" --startup";

    /// <summary>
    /// Task Scheduler definition that, once a minute while you are signed in, runs the app with --if-spotify.
    /// That run exits immediately unless Spotify is running and the app is not, so it costs almost nothing.
    /// </summary>
    public static string LauncherTaskXml(string exePath, string userId)
    {
        var exe = SecurityElement.Escape(exePath);
        var user = SecurityElement.Escape(userId);
        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>Starts Spotify Lyrics Overlay when Spotify is running. Does nothing otherwise.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Repetition>
        <Interval>PT1M</Interval>
        <StopAtDurationEnd>false</StopAtDurationEnd>
      </Repetition>
      <Enabled>true</Enabled>
      <UserId>{user}</UserId>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>{user}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>true</Hidden>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{exe}</Command>
      <Arguments>--if-spotify</Arguments>
    </Exec>
  </Actions>
</Task>
""";
    }
}

/// <summary>
/// Decides whether the Spotify launcher should start the app. After you choose Exit while Spotify is running,
/// the app stays off until Spotify itself is restarted, instead of popping back a minute later.
/// </summary>
public static class LaunchPolicy
{
    public static bool ShouldLaunch(long? spotifyStartTicks, long? suppressedTicks)
    {
        if (spotifyStartTicks is null) return false;
        if (suppressedTicks is null) return true;
        return Math.Abs(spotifyStartTicks.Value - suppressedTicks.Value) >= TimeSpan.TicksPerSecond;
    }
}
