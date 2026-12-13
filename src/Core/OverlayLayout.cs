namespace LyricsOverlay.Core;

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>One monitor in physical pixels. Scale is the DPI scale (1.0 = 100%).</summary>
public sealed record MonitorGeometry(PixelRect Bounds, PixelRect WorkArea, double Scale, string DeviceName = "");

/// <summary>One row of the lyric stack (offset 0 = current line, -1 = previous, +1 = next, ...).</summary>
public sealed record RowPlan(int Offset, double FontSize, int MaxLines, double RegionHeight, double Gap);

/// <summary>Which rows fit in the configured height and how many wrapped lines each may use.</summary>
public sealed record LayoutPlan(IReadOnlyList<RowPlan> Rows, double ContentHeight);

/// <summary>Pure placement and layout maths, so it can be tested without a screen.</summary>
public static class OverlayPlacement
{
    public const double Padding = 20;            // DIPs of room around the text so the shadow is never clipped
    public const double LineHeightFactor = 1.22; // line height = font size * this
    public const double SideFontFactor = 0.62;   // neighbouring lines relative to the current line
    public const double MinFontSize = 14;
    public const double MaxFontSize = 48;
    public const double MinLyricsWidth = 240;
    public const double MaxLyricsWidth = 1600;
    public const double MinLyricsHeight = 80;
    public const double MaxLyricsHeight = 1000;

    public static double ClampFontSize(double size) => Math.Clamp(size, MinFontSize, MaxFontSize);
    public static double ClampWidth(double width) => Math.Clamp(width, MinLyricsWidth, MaxLyricsWidth);
    public static double LineHeight(double fontSize) => fontSize * LineHeightFactor;

    /// <summary>The configured height, but never so small that one line of the current font cannot fit.</summary>
    public static double EffectiveHeight(OverlaySettings s) =>
        Math.Max(Math.Clamp(s.LyricsHeight, MinLyricsHeight, MaxLyricsHeight),
                 2 * Padding + LineHeight(ClampFontSize(s.FontSize)));

    /// <summary>Band size in DIPs. Width and height are independent of each other.</summary>
    public static (double Width, double Height) BandSizeDips(OverlaySettings s) =>
        (ClampWidth(s.LyricsWidth) + 2 * Padding, EffectiveHeight(s));

    // ---------- row planning ----------

    private static double FontFor(double main, int offset) =>
        offset == 0 ? main
        : Math.Abs(offset) == 1 ? Math.Round(main * SideFontFactor)
        : Math.Max(Math.Round(main * 0.5), 10);

    /// <summary>
    /// Decides how many neighbouring lines fit in the configured height and how many wrapped lines each row may use.
    /// The total is guaranteed not to exceed the height, so text can never spill outside the configured area.
    /// </summary>
    public static LayoutPlan Plan(OverlaySettings s)
    {
        var main = ClampFontSize(s.FontSize);
        var gap = Math.Clamp(s.LineSpacing, 0, 40);
        var wanted = Math.Clamp(s.VisibleLines, 1, 5);
        var (before, after) = wanted switch { 1 => (0, 0), 2 => (0, 1), 3 => (1, 1), 4 => (1, 2), _ => (2, 2) };
        var avail = EffectiveHeight(s) - 2 * Padding;

        var rows = new List<(int Offset, int Lines)>();
        for (var o = -before; o <= after; o++) rows.Add((o, 1));

        double Total() => rows.Sum(r => LineHeight(FontFor(main, r.Offset)) * r.Lines) + gap * (rows.Count - 1);

        // 1) Too short for all the requested lines: drop the farthest neighbours first (previous before upcoming).
        while (rows.Count > 1 && Total() > avail + 1e-6)
        {
            var farthest = rows.Where(r => r.Offset != 0)
                .OrderByDescending(r => Math.Abs(r.Offset)).ThenBy(r => r.Offset).First();
            rows.Remove(farthest);
        }

        // 2) Spare height lets rows wrap onto extra lines, in order of importance.
        var priority = new (int Offset, int Lines)[] { (0, 2), (1, 2), (-1, 2), (0, 3), (2, 2), (-2, 2) };
        foreach (var (offset, target) in priority)
        {
            var i = rows.FindIndex(r => r.Offset == offset);
            if (i < 0) continue;
            while (rows[i].Lines < target && avail - Total() >= LineHeight(FontFor(main, offset)) - 1e-6)
                rows[i] = (offset, rows[i].Lines + 1);
        }

        var plan = rows.Select(r =>
        {
            var font = FontFor(main, r.Offset);
            return new RowPlan(r.Offset, font, r.Lines, LineHeight(font) * r.Lines, r.Offset == 0 ? 0 : gap);
        }).ToList();
        return new LayoutPlan(plan, Total());
    }

    // ---------- placement ----------

    /// <summary>Finds the monitor the settings refer to: by device name, else by index, else the primary one.</summary>
    public static int ResolveMonitor(OverlaySettings s, IReadOnlyList<MonitorGeometry> monitors)
    {
        if (monitors.Count == 0) return 0;
        if (!string.IsNullOrEmpty(s.MonitorDeviceName))
        {
            for (var i = 0; i < monitors.Count; i++)
                if (string.Equals(monitors[i].DeviceName, s.MonitorDeviceName, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return s.MonitorIndex >= 0 && s.MonitorIndex < monitors.Count ? s.MonitorIndex : 0;
    }

    /// <summary>Where the band goes on the given monitor, in physical pixels, always fully on that monitor.</summary>
    public static PixelRect Compute(OverlaySettings s, MonitorGeometry m)
    {
        var (wDip, hDip) = BandSizeDips(s);
        var work = m.WorkArea;
        var bounds = m.Bounds;
        var w = Math.Min((int)Math.Round(wDip * m.Scale), work.Width);
        var h = Math.Min((int)Math.Round(hDip * m.Scale), work.Height);

        int x;
        var y = work.Top + (int)(work.Height * 0.15);

        switch (s.Position)
        {
            case OverlayPosition.Left:
                x = work.Left + (int)(work.Width * 0.03);
                break;
            case OverlayPosition.Center:
                x = work.Left + (work.Width - w) / 2;
                break;
            case OverlayPosition.Custom:
                // Same monitor size as when it was saved: restore the exact pixels. Otherwise scale by fraction.
                if (s.ExactX is { } ex && s.ExactY is { } ey &&
                    s.ExactMonitorWidth == bounds.Width && s.ExactMonitorHeight == bounds.Height)
                {
                    x = bounds.Left + (int)Math.Round(ex);
                    y = bounds.Top + (int)Math.Round(ey);
                }
                else
                {
                    x = bounds.Left + (int)Math.Round(bounds.Width * s.CustomX);
                    y = bounds.Top + (int)Math.Round(bounds.Height * s.CustomY);
                }
                break;
            default: // Right
                x = work.Right - w - (int)(work.Width * 0.03);
                break;
        }

        x = Math.Clamp(x, bounds.Left, Math.Max(bounds.Left, bounds.Right - w));
        y = Math.Clamp(y, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - h));
        return new PixelRect(x, y, x + w, y + h);
    }

    /// <summary>Records a dropped / typed position: exact pixels plus fractions, tied to a monitor by index and device name.</summary>
    public static void SetCustom(OverlaySettings s, int monitorIndex, MonitorGeometry m, PixelRect band)
    {
        var (fx, fy) = ToFractions(band, m.Bounds);
        s.MonitorIndex = monitorIndex;
        s.MonitorDeviceName = m.DeviceName;
        s.Position = OverlayPosition.Custom;
        s.CustomX = Math.Clamp(fx, 0, 1);
        s.CustomY = Math.Clamp(fy, 0, 1);
        s.ExactX = band.Left - m.Bounds.Left;
        s.ExactY = band.Top - m.Bounds.Top;
        s.ExactMonitorWidth = m.Bounds.Width;
        s.ExactMonitorHeight = m.Bounds.Height;
    }

    /// <summary>Which monitor a dragged band belongs to (the one under its centre, else the nearest).</summary>
    public static int MonitorIndexFor(PixelRect band, IReadOnlyList<MonitorGeometry> monitors)
    {
        int cx = (band.Left + band.Right) / 2, cy = (band.Top + band.Bottom) / 2;
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < monitors.Count; i++)
        {
            var b = monitors[i].Bounds;
            double dx = cx < b.Left ? b.Left - cx : cx > b.Right ? cx - b.Right : 0;
            double dy = cy < b.Top ? b.Top - cy : cy > b.Bottom ? cy - b.Bottom : 0;
            var d = Math.Sqrt(dx * dx + dy * dy);
            if (d < bestDistance) { bestDistance = d; best = i; }
        }
        return best;
    }

    /// <summary>Band's top-left corner as fractions of the monitor, so a position survives resolution changes.</summary>
    public static (double X, double Y) ToFractions(PixelRect band, PixelRect monitorBounds) =>
        ((band.Left - monitorBounds.Left) / (double)monitorBounds.Width,
         (band.Top - monitorBounds.Top) / (double)monitorBounds.Height);
}

/// <summary>Chooses a slightly smaller font when a line is too long, but never an uncomfortably small one.</summary>
public static class FontFit
{
    /// <summary>The smallest size we will shrink to: 80% of the base, but not below 18 (unless the base is smaller).</summary>
    public static double MinFor(double baseSize) =>
        Math.Max(Math.Round(baseSize * 0.8), Math.Min(baseSize, 18));

    /// <summary>Largest size from <paramref name="baseSize"/> down to <paramref name="minSize"/> that fits in <paramref name="maxLines"/>.</summary>
    public static double Choose(double baseSize, double minSize, int maxLines, Func<double, int> linesAt)
    {
        for (var size = baseSize; size >= minSize; size -= 1)
            if (linesAt(size) <= maxLines) return size;
        return minSize;
    }
}

/// <summary>When the overlay should be visible.</summary>
public static class OverlayVisibility
{
    /// <summary>
    /// Lyrics show while Spotify is playing and lyrics exist (and while paused only if the user chose to keep them).
    /// Previewing (test mode or unlocked for moving) always shows so you can see what you are placing.
    /// </summary>
    public static bool ShouldShow(PlaybackStatus status, bool hasLyrics, bool userHidden, bool previewing, PausedBehavior whenPaused)
    {
        if (previewing) return true;
        if (userHidden || !hasLyrics) return false;
        return status switch
        {
            PlaybackStatus.Playing => true,
            PlaybackStatus.Paused => whenPaused == PausedBehavior.KeepVisible,
            _ => false,
        };
    }
}
