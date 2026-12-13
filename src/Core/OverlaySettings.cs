using System.Reflection;

namespace LyricsOverlay.Core;

public enum OverlayPosition { Right, Left, Center, Custom }

/// <summary>How the overlay sits relative to other windows.</summary>
public enum OverlayLayer
{
    Auto,       // inside the desktop layer, behind every app; falls back to Bottom if Windows won't allow it
    Bottom,     // ordinary window kept at the very bottom of the window stack, just above the wallpaper
    AboveApps,  // always on top of other windows
}

public enum TextAlignSetting { Left, Center, Right }
public enum BlockAlignSetting { Top, Middle, Bottom }
public enum PausedBehavior { Hide, KeepVisible }

/// <summary>
/// Every user setting. This whole object is saved to settings.json, so anything added here persists
/// automatically. Missing or invalid values in the file fall back to the defaults below.
/// </summary>
public sealed class OverlaySettings
{
    public int SchemaVersion { get; set; } = 1;

    // ---- general ----
    public bool StartWithWindows { get; set; }
    public bool LaunchWhenSpotifyDetected { get; set; }
    public bool AutoShowLyrics { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;

    // ---- typography ----
    public string FontFamily { get; set; } = "Segoe UI Variable Display";
    public double FontSize { get; set; } = 36;            // current line, DIPs; 14..48
    public string FontWeight { get; set; } = "SemiBold";
    public string TextColor { get; set; } = "#FFFFFF";    // #RRGGBB or #AARRGGBB
    public double TextOpacity { get; set; } = 1.0;        // 0.1 - 1
    public double ShadowIntensity { get; set; } = 0.7;    // 0 - 1
    public double PreviousLineOpacity { get; set; } = 0.45;
    public double UpcomingLineOpacity { get; set; } = 0.45;

    // ---- layout ----
    public double LyricsWidth { get; set; } = 640;        // px (scales with display zoom); lines wrap at this width
    public double LyricsHeight { get; set; } = 300;       // px (scales with display zoom); the area the lines may use
    public TextAlignSetting TextAlign { get; set; } = TextAlignSetting.Left;
    public BlockAlignSetting VerticalAlign { get; set; } = BlockAlignSetting.Top;
    public double LineSpacing { get; set; } = 10;         // 0..40
    public int VisibleLines { get; set; } = 3;            // 1..5 (current line plus neighbours)

    // ---- animation ----
    public double FadeInMs { get; set; } = 300;           // overlay appears (play / resume)
    public double FadeOutMs { get; set; } = 350;          // overlay disappears (pause / stop)
    public double AnimationMs { get; set; } = 240;        // line-to-line transition

    // ---- placement ----
    public OverlayPosition Position { get; set; } = OverlayPosition.Right;
    public double CustomX { get; set; } = 0.62;           // band's left edge as a fraction of its monitor
    public double CustomY { get; set; } = 0.15;           // band's top edge as a fraction of its monitor
    public double? ExactX { get; set; }                   // exact pixel offset from the monitor's left edge
    public double? ExactY { get; set; }                   // exact pixel offset from the monitor's top edge
    public int? ExactMonitorWidth { get; set; }           // monitor size the exact offsets were saved on
    public int? ExactMonitorHeight { get; set; }
    public int MonitorIndex { get; set; }                 // 0 = primary
    public string MonitorDeviceName { get; set; } = "";   // e.g. \\.\DISPLAY2, survives monitors being re-ordered

    // ---- behaviour ----
    public bool Locked { get; set; } = true;              // locked = cannot move, ignores the mouse
    public bool ClickThrough { get; set; } = true;        // applies while locked
    public OverlayLayer Layer { get; set; } = OverlayLayer.Bottom;
    public int SyncOffsetMs { get; set; }                 // positive = lyrics appear earlier
    public PausedBehavior WhenPaused { get; set; } = PausedBehavior.Hide;

    private static PropertyInfo[] Props() =>
        typeof(OverlaySettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite).ToArray();

    /// <summary>Copies every value from <paramref name="other"/> into this instance (keeps object identity).</summary>
    public void CopyFrom(OverlaySettings other)
    {
        foreach (var p in Props()) p.SetValue(this, p.GetValue(other));
    }

    public OverlaySettings Clone()
    {
        var copy = new OverlaySettings();
        copy.CopyFrom(this);
        return copy;
    }
}
