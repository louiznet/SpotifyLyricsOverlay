namespace LyricsOverlay.Core;

public sealed record LyricsFrame(
    int Index, string? Previous, string? Current, string? Next, LyricsKind Kind, bool IsApproximate,
    string? Previous2 = null, string? Next2 = null);

/// <summary>
/// Turns "playback position + lyric lines" into line-change events. It sleeps until the next
/// line is due instead of polling, so idle CPU use is essentially zero.
/// </summary>
public sealed class LyricsTracker : IDisposable
{
    private readonly object _gate = new();
    private PlaybackSnapshot _snap = PlaybackSnapshot.None;
    private LyricsResult _lyrics = LyricsResult.Empty;
    private TimeSpan _offset;
    private CancellationTokenSource _cts = new();
    private (int index, LyricsResult lyrics)? _last;

    public event Action<LyricsFrame>? FrameChanged;

    /// <summary>Raised when Spotify goes between closed / paused / playing.</summary>
    public event Action<PlaybackStatus>? StatusChanged;
    private PlaybackStatus _status = PlaybackStatus.Closed;

    public PlaybackStatus Status { get { lock (_gate) return _status; } }

    /// <summary>Positive = lyrics appear earlier. Use it to compensate for Spotify's reporting lag.</summary>
    public TimeSpan Offset
    {
        get { lock (_gate) return _offset; }
        set { lock (_gate) _offset = value; Restart(); }
    }

    public void SetPlayback(PlaybackSnapshot snapshot)
    {
        PlaybackStatus? changedTo = null;
        lock (_gate)
        {
            _snap = snapshot;
            var status = snapshot.Track is null ? PlaybackStatus.Closed
                : snapshot.State == PlaybackState.Playing ? PlaybackStatus.Playing
                : PlaybackStatus.Paused;
            if (status != _status) { _status = status; changedTo = status; }
        }
        Restart();
        if (changedTo is { } now) StatusChanged?.Invoke(now);
    }

    public void SetLyrics(LyricsResult lyrics) { lock (_gate) { _lyrics = lyrics; _last = null; } Restart(); }

    private void Restart()
    {
        CancellationTokenSource cts;
        lock (_gate) { _cts.Cancel(); cts = _cts = new CancellationTokenSource(); }
        _ = Task.Run(() => RunAsync(cts.Token));
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                LyricsFrame? frame; TimeSpan? wait;
                lock (_gate)
                {
                    if (ct.IsCancellationRequested) return;
                    (frame, wait) = Evaluate();
                }
                if (frame is not null) FrameChanged?.Invoke(frame);
                if (wait is null) return;
                await Task.Delay(wait.Value, ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    private (LyricsFrame? frame, TimeSpan? wait) Evaluate()
    {
        var lines = _lyrics.Lines;

        if (lines.Count == 0)
        {
            if (_last is { } l0 && l0.index == -2 && ReferenceEquals(l0.lyrics, _lyrics)) return (null, null);
            _last = (-2, _lyrics);
            return (new LyricsFrame(-1, null, null, null, _lyrics.Kind, false), null);
        }

        var pos = _snap.CurrentPosition + _offset;
        var idx = LrcParser.FindIndex(lines, pos);

        LyricsFrame? frame = null;
        if (_last is not { } last || last.index != idx || !ReferenceEquals(last.lyrics, _lyrics))
        {
            _last = (idx, _lyrics);
            frame = new LyricsFrame(
                idx,
                idx > 0 ? lines[idx - 1].Text : null,
                idx >= 0 ? lines[idx].Text : null,
                idx + 1 < lines.Count ? lines[idx + 1].Text : null,
                _lyrics.Kind, _lyrics.IsApproximate,
                idx > 1 ? lines[idx - 2].Text : null,
                idx + 2 < lines.Count ? lines[idx + 2].Text : null);
        }

        TimeSpan? wait = null;
        if (_snap.State == PlaybackState.Playing && idx + 1 < lines.Count)
        {
            var until = lines[idx + 1].Time - pos;
            var real = (long)(until.Ticks / Math.Max(_snap.Rate, 0.1));
            // Wake at the next line, but never sleep longer than 2 s so drift self-corrects.
            wait = TimeSpan.FromTicks(Math.Clamp(real, TimeSpan.FromMilliseconds(5).Ticks, TimeSpan.FromSeconds(2).Ticks));
        }
        return (frame, wait);
    }

    public void Dispose() { lock (_gate) _cts.Cancel(); }
}
