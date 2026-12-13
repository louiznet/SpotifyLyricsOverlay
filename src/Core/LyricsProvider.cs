using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LyricsOverlay.Core;

/// <summary>LRCLIB client plus a small on-disk cache (personal use) so each song is fetched once.</summary>
public sealed class LyricsProvider
{
    private readonly LrcLibClient _client;
    private readonly string _cacheDir;

    public LyricsProvider(LrcLibClient client, string cacheDir)
    {
        _client = client;
        _cacheDir = cacheDir;
    }

    public async Task<LyricsResult> GetAsync(TrackInfo track, CancellationToken ct)
    {
        var path = Path.Combine(_cacheDir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(track.Key))) + ".json");
        LrcLibRecord? rec = null;

        if (File.Exists(path))
        {
            try
            {
                rec = JsonSerializer.Deserialize<LrcLibRecord>(await File.ReadAllTextAsync(path, ct), Json.Options);
                if (rec is not null) AppLog.Debug("Lyrics: cache hit");
            }
            catch (JsonException) { /* corrupt cache entry, refetch */ }
        }

        if (rec is null)
        {
            rec = await _client.FindAsync(track, ct);
            if (rec is not null)
            {
                Directory.CreateDirectory(_cacheDir);
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(rec, Json.Options), ct);
            }
        }
        return ToResult(rec, track);
    }

    public static LyricsResult ToResult(LrcLibRecord? rec, TrackInfo track)
    {
        if (rec is null) return LyricsResult.Empty;

        if (!string.IsNullOrWhiteSpace(rec.SyncedLyrics))
        {
            var lines = LrcParser.Parse(rec.SyncedLyrics);
            if (lines.Count > 0) return new LyricsResult(LyricsKind.Synced, lines, false, "LRCLIB");
        }
        if (rec.Instrumental)
            return new LyricsResult(LyricsKind.Instrumental, new[] { new LyricLine(TimeSpan.Zero, "♪") }, false, "LRCLIB");

        if (!string.IsNullOrWhiteSpace(rec.PlainLyrics))
        {
            var spread = LrcParser.Spread(rec.PlainLyrics, track.Duration);
            if (spread.Count > 0) return new LyricsResult(LyricsKind.PlainOnly, spread, true, "LRCLIB");
        }
        return LyricsResult.Empty;
    }
}
