using System.Text;
using LyricsOverlay.Core;
using LyricsOverlay.Platform;

// Stage 1 console harness: proves Spotify detection, lyrics lookup and sync before any UI exists.
//   dotnet run --project src/Harness            normal
//   dotnet run --project src/Harness -- --verbose   also logs raw Windows media-session values
Console.OutputEncoding = Encoding.UTF8;

var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpotifyLyricsOverlay");
Directory.CreateDirectory(Path.Combine(root, "logs"));
var logFile = Path.Combine(root, "logs", "harness.log");
var fileLock = new object();

AppLog.Verbose = args.Contains("--verbose");
AppLog.Sink = line =>
{
    Console.WriteLine(line);
    lock (fileLock) File.AppendAllText(logFile, line + Environment.NewLine);
};

AppLog.Info($"Log file: {logFile}");

using var http = LrcLibClient.CreateHttpClient();
var provider = new LyricsProvider(new LrcLibClient(http), Path.Combine(root, "cache"));
using var source = new SpotifySmtcMonitor();
using var coordinator = new LyricsCoordinator(source, provider);

coordinator.Tracker.FrameChanged += f =>
{
    if (f.Current is null) return;   // before the first line, or no lyrics
    AppLog.Info($"  [{f.Index,3}] {f.Current}");
};

await source.StartAsync();

AppLog.Info("Running. Play a song in the Spotify desktop app.");
AppLog.Info("Keys:  ]  lyrics earlier by 100 ms     [  lyrics later by 100 ms     q  quit");

while (true)
{
    var key = Console.ReadKey(intercept: true).KeyChar;
    if (key == 'q') break;
    if (key == ']') coordinator.Tracker.Offset += TimeSpan.FromMilliseconds(100);
    else if (key == '[') coordinator.Tracker.Offset -= TimeSpan.FromMilliseconds(100);
    else continue;
    AppLog.Info($"Offset = {coordinator.Tracker.Offset.TotalMilliseconds:+0;-0;0} ms");
}
