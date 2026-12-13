using System.Text.RegularExpressions;

namespace LyricsOverlay.Core;

public static class LrcParser
{
    // [mm:ss], [mm:ss.x], [mm:ss.xx], [mm:ss.xxx]  (also accepts ':' before the fraction)
    private static readonly Regex Stamp = new(@"\G\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    // Enhanced-LRC word timestamps like <00:12.34>; we only need line timing.
    private static readonly Regex WordStamp = new(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>", RegexOptions.Compiled);

    public static List<LyricLine> Parse(string lrc)
    {
        var result = new List<LyricLine>();
        foreach (var rawLine in lrc.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var times = new List<TimeSpan>();
            var pos = 0;
            while (pos < line.Length && line[pos] == '[')
            {
                var m = Stamp.Match(line, pos);
                if (!m.Success) break;
                var minutes = int.Parse(m.Groups[1].Value);
                var seconds = int.Parse(m.Groups[2].Value);
                var millis = m.Groups[3].Success ? int.Parse(m.Groups[3].Value.PadRight(3, '0')) : 0;
                times.Add(new TimeSpan(0, 0, minutes, seconds, millis));
                pos += m.Length;
            }
            if (times.Count == 0) continue; // metadata such as [ar:...] or a blank line

            var text = WordStamp.Replace(line[pos..], "").Trim();
            foreach (var t in times) result.Add(new LyricLine(t, text));
        }
        // OrderBy is stable, so equal timestamps keep file order.
        return result.OrderBy(l => l.Time).ToList();
    }

    /// <summary>
    /// For songs that only have plain lyrics: spread the lines evenly over the track.
    /// Callers must flag the result as approximate.
    /// </summary>
    public static List<LyricLine> Spread(string plain, TimeSpan duration)
    {
        var texts = plain.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (texts.Count == 0 || duration <= TimeSpan.Zero) return new List<LyricLine>();
        var start = duration * 0.05;
        var span = duration * 0.90;
        return texts.Select((t, i) => new LyricLine(start + span * ((double)i / texts.Count), t)).ToList();
    }

    /// <summary>Index of the last line whose time is &lt;= pos, or -1 before the first line.</summary>
    public static int FindIndex(IReadOnlyList<LyricLine> lines, TimeSpan pos)
    {
        int lo = 0, hi = lines.Count - 1, ans = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (lines[mid].Time <= pos) { ans = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return ans;
    }
}
