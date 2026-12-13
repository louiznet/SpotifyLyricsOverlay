namespace LyricsOverlay.Core;

/// <summary>Minimal logger. The host app decides where lines go by setting <see cref="Sink"/>.</summary>
public static class AppLog
{
    public static Action<string>? Sink { get; set; }
    public static bool Verbose { get; set; }

    public static void Info(string message) => Sink?.Invoke($"{DateTime.Now:HH:mm:ss.fff}  {message}");
    public static void Debug(string message) { if (Verbose) Info(message); }
}
