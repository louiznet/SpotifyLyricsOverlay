using System.Diagnostics;

namespace LyricsOverlay.Core;

public enum PlaybackState { Stopped, Paused, Playing }

/// <summary>What the overlay cares about: is Spotify closed, paused, or playing?</summary>
public enum PlaybackStatus { Closed, Paused, Playing }

public sealed record TrackInfo(string Title, string Artist, string Album, TimeSpan Duration)
{
    /// <summary>Stable identity used for caching and for detecting track changes.</summary>
    public string Key => $"{Artist}|{Title}|{Album}|{(int)Math.Round(Duration.TotalSeconds)}";

    /// <summary>Heuristic: Spotify Free reports ads with a generic title.</summary>
    public bool LooksLikeAd =>
        string.Equals(Title, "Advertisement", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Title, "Spotify", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A playback position anchored to a monotonic clock. <see cref="CurrentPosition"/> keeps
/// advancing by itself while playing, so consumers never have to poll the source.
/// </summary>
public sealed record PlaybackSnapshot(
    TrackInfo? Track,
    PlaybackState State,
    TimeSpan Position,
    long AnchorTimestamp,
    double Rate = 1.0)
{
    public TimeSpan CurrentPosition
    {
        get
        {
            if (State != PlaybackState.Playing) return Position;
            var elapsed = Stopwatch.GetElapsedTime(AnchorTimestamp);
            return Position + TimeSpan.FromTicks((long)(elapsed.Ticks * Rate));
        }
    }

    public static PlaybackSnapshot None =>
        new(null, PlaybackState.Stopped, TimeSpan.Zero, Stopwatch.GetTimestamp());
}

/// <summary>Anything that can report what is playing (Windows media session, a fake for tests, ...).</summary>
public interface IPlaybackSource : IDisposable
{
    event Action<PlaybackSnapshot>? Changed;
    Task StartAsync(CancellationToken ct = default);
}

public enum LyricsKind { None, Synced, PlainOnly, Instrumental }

public sealed record LyricLine(TimeSpan Time, string Text);

public sealed record LyricsResult(
    LyricsKind Kind,
    IReadOnlyList<LyricLine> Lines,
    bool IsApproximate,
    string Source)
{
    public static LyricsResult Empty { get; } = new(LyricsKind.None, Array.Empty<LyricLine>(), false, "");
}
