using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LyricsOverlay.Core;

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

/// <summary>One record as returned by LRCLIB (https://lrclib.net).</summary>
public sealed class LrcLibRecord
{
    public int Id { get; set; }
    public string? TrackName { get; set; }
    public string? ArtistName { get; set; }
    public string? AlbumName { get; set; }
    public double? Duration { get; set; }
    public bool Instrumental { get; set; }
    public string? PlainLyrics { get; set; }
    public string? SyncedLyrics { get; set; }
}

public static class TitleCleaner
{
    /// <summary>"Song (feat. X) - Remastered 2011" -> "Song". Used only for fallback searches.</summary>
    public static string Clean(string title)
    {
        var s = Regex.Replace(title, @"\s*[\(\[][^\)\]]*[\)\]]", "");
        s = Regex.Replace(s, @"\s+-\s+.*$", "");
        s = s.Trim();
        return s.Length > 0 ? s : title;
    }

    public static string Normalize(string s) =>
        new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    public static bool LooseMatch(string? a, string? b)
    {
        var na = Normalize(a ?? ""); var nb = Normalize(b ?? "");
        return na.Length > 0 && nb.Length > 0 && (na.Contains(nb) || nb.Contains(na));
    }
}

public sealed class LrcLibClient
{
    private const double DurationToleranceSeconds = 4.0;
    private readonly HttpClient _http;

    public LrcLibClient(HttpClient http) => _http = http;

    public static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { BaseAddress = new Uri("https://lrclib.net/api/"), Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SpotifyLyricsOverlay/0.1 (personal desktop project)");
        return http;
    }

    private static string Esc(string s) => Uri.EscapeDataString(s);

    public async Task<LrcLibRecord?> FindAsync(TrackInfo t, CancellationToken ct)
    {
        // 1) Exact lookup (needs a duration).
        if (t.Duration > TimeSpan.Zero)
        {
            var secs = (int)Math.Round(t.Duration.TotalSeconds);
            var url = $"get?track_name={Esc(t.Title)}&artist_name={Esc(t.Artist)}&album_name={Esc(t.Album)}&duration={secs}";
            using var resp = await _http.GetAsync(url, ct);
            if (resp.StatusCode == HttpStatusCode.OK)
            {
                var exact = await resp.Content.ReadFromJsonAsync<LrcLibRecord>(Json.Options, ct);
                if (exact is not null) { AppLog.Debug("LRCLIB: exact match"); return exact; }
            }
            else if (resp.StatusCode != HttpStatusCode.NotFound)
            {
                resp.EnsureSuccessStatusCode();
            }
        }

        // 2) Fuzzy searches, most specific first.
        var cleaned = TitleCleaner.Clean(t.Title);
        var queries = new[]
        {
            $"search?track_name={Esc(t.Title)}&artist_name={Esc(t.Artist)}",
            $"search?track_name={Esc(cleaned)}&artist_name={Esc(t.Artist)}",
            $"search?q={Esc(cleaned + " " + t.Artist)}",
        }.Distinct();

        foreach (var q in queries)
        {
            var results = await _http.GetFromJsonAsync<List<LrcLibRecord>>(q, Json.Options, ct) ?? new();
            var best = PickBest(results, t, cleaned);
            if (best is not null) { AppLog.Debug($"LRCLIB: search match via '{q}'"); return best; }
        }
        return null;
    }

    public static LrcLibRecord? PickBest(IEnumerable<LrcLibRecord> results, TrackInfo t, string cleanedTitle)
    {
        double Diff(LrcLibRecord r) => r.Duration is null ? 0 : Math.Abs(r.Duration.Value - t.Duration.TotalSeconds);
        return results
            .Where(r => r.Instrumental || !string.IsNullOrWhiteSpace(r.SyncedLyrics) || !string.IsNullOrWhiteSpace(r.PlainLyrics))
            .Where(r => TitleCleaner.LooseMatch(r.TrackName, t.Title) || TitleCleaner.LooseMatch(r.TrackName, cleanedTitle))
            .Where(r => TitleCleaner.LooseMatch(r.ArtistName, t.Artist))
            .Where(r => t.Duration <= TimeSpan.Zero || Diff(r) <= DurationToleranceSeconds)
            .OrderByDescending(r => !string.IsNullOrWhiteSpace(r.SyncedLyrics))
            .ThenBy(Diff)
            .FirstOrDefault();
    }
}
