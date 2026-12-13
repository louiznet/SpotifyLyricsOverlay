namespace LyricsOverlay.Core;

/// <summary>Glue: playback source -> lyrics lookup -> tracker. The overlay subscribes to <see cref="Tracker"/>.</summary>
public sealed class LyricsCoordinator : IDisposable
{
    private readonly IPlaybackSource _source;
    private readonly LyricsProvider _provider;
    private readonly object _lock = new();
    private CancellationTokenSource _trackCts = new();
    private string? _currentKey;

    public LyricsTracker Tracker { get; } = new();

    /// <summary>Latest playback report and lyrics, for status displays.</summary>
    public PlaybackSnapshot? LastSnapshot { get; private set; }
    public LyricsResult CurrentLyrics { get; private set; } = LyricsResult.Empty;

    /// <summary>
    /// Spotify updates the track title and the track length a moment apart. Waiting briefly means
    /// we only look up a song once both agree (otherwise we would query a half-updated track).
    /// </summary>
    public TimeSpan SettleDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    public LyricsCoordinator(IPlaybackSource source, LyricsProvider provider)
    {
        _source = source;
        _provider = provider;
        _source.Changed += OnChanged;
    }

    private void OnChanged(PlaybackSnapshot snap)
    {
        lock (_lock)
        {
            LastSnapshot = snap;
            var track = snap.Track;
            var key = track is null || track.LooksLikeAd ? null : track.Key;

            if (key != _currentKey)
            {
                _currentKey = key;
                _trackCts.Cancel();
                _trackCts = new CancellationTokenSource();
                CurrentLyrics = LyricsResult.Empty;
                Tracker.SetLyrics(LyricsResult.Empty);   // clear first so old lines never show on the new song
                _ = HandleTrackAsync(track, key, _trackCts.Token);
            }
            Tracker.SetPlayback(snap);
        }
    }

    private async Task HandleTrackAsync(TrackInfo? track, string? key, CancellationToken ct)
    {
        try
        {
            await Task.Delay(SettleDelay, ct);

            if (track is null) { AppLog.Info("No Spotify playback"); return; }
            AppLog.Info($"Track: {track.Artist} - {track.Title}  [{track.Album}]  {track.Duration:m\\:ss}");
            if (key is null) { AppLog.Info("Advertisement detected, no lyrics"); return; }
            if (track.Duration <= TimeSpan.Zero)
            {
                AppLog.Info("No track length reported (DJ, ad or still loading), skipping lookup");
                return;
            }

            var result = await _provider.GetAsync(track, ct);
            if (ct.IsCancellationRequested) return;
            AppLog.Info(result.Kind == LyricsKind.None
                ? "Lyrics: none found"
                : $"Lyrics: {result.Kind}, {result.Lines.Count} lines{(result.IsApproximate ? " (approximate timing)" : "")}");
            CurrentLyrics = result;
            Tracker.SetLyrics(result);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (HttpRequestException ex) { AppLog.Info($"Lyrics lookup failed (offline?): {ex.Message}"); }
        catch (Exception ex) { AppLog.Info($"Lyrics lookup error: {ex}"); }
    }

    public void Dispose()
    {
        _source.Changed -= OnChanged;
        _trackCts.Cancel();
        Tracker.Dispose();
    }
}
