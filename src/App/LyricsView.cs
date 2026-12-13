using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using LyricsOverlay.Core;

namespace LyricsOverlay.App;

/// <summary>Sample lyrics for test mode, the unlocked preview and the settings window preview.</summary>
internal static class SampleLyrics
{
    public static readonly string[] Lines =
    {
        "This is where your lyrics will appear",
        "The current line takes the spotlight",
        "Nearby lines fade softly into the background",
        "Adjust size, colour and position until it feels right",
        "And here is a much longer line, to check how the text wraps when a lyric runs past the edge of the column",
        "Lock it in place with Ctrl+Alt+L",
        "Then forget it is there",
    };

    public static (string? P2, string? P1, string? Cur, string? N1, string? N2) At(int index)
    {
        string? L(int i) => i >= 0 && i < Lines.Length ? Lines[i] : null;
        return (L(index - 2), L(index - 1), L(index), L(index + 1), L(index + 2));
    }
}

/// <summary>One line of lyrics that cross-fades when its text changes.</summary>
internal sealed class FadingLine
{
    public TextBlock Block { get; } = new()
    {
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Left,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        TextTrimming = TextTrimming.CharacterEllipsis,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        Opacity = 0,
    };

    public double TargetOpacity { get; set; } = 1;

    /// <summary>Sets the font size / line height that suit this particular text (shrinks long lines a little).</summary>
    public Action<TextBlock, string>? Prepare { get; set; }

    private string? _shown;
    private int _version;

    public void Set(string? text, TimeSpan duration)
    {
        text = string.IsNullOrWhiteSpace(text) ? null : text;
        if (text == _shown) return;
        _shown = text;
        var version = ++_version;
        var half = TimeSpan.FromMilliseconds(Math.Max(duration.TotalMilliseconds / 2, 1));

        void ShowText(string t)
        {
            Prepare?.Invoke(Block, t);
            Block.Text = t;
            Block.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TargetOpacity, half));
        }

        if (string.IsNullOrEmpty(Block.Text))
        {
            if (text is not null) ShowText(text);
            return;
        }

        var fadeOut = new DoubleAnimation(0, half);
        fadeOut.Completed += (_, _) =>
        {
            if (version != _version) return;      // a newer line replaced this one mid-fade
            if (text is null) Block.Text = "";
            else ShowText(text);
        };
        Block.BeginAnimation(UIElement.OpacityProperty, fadeOut);
    }

    /// <summary>Re-apply opacity and font fitting right away (after a settings change).</summary>
    public void Refresh()
    {
        if (string.IsNullOrEmpty(Block.Text)) return;
        Prepare?.Invoke(Block, Block.Text);
        Block.BeginAnimation(UIElement.OpacityProperty, null);
        Block.Opacity = TargetOpacity;
    }

    public void ClearNow()
    {
        _version++;
        _shown = null;
        Block.BeginAnimation(UIElement.OpacityProperty, null);
        Block.Opacity = 0;
        Block.Text = "";
    }
}

/// <summary>
/// Draws the lyric stack (up to two previous lines, the current line, up to two upcoming lines).
/// Used both by the real overlay and by the live preview in the settings window, so they always look the same.
/// Rows get fixed regions from <see cref="OverlayPlacement.Plan"/>, so text can never spill outside the configured size.
/// </summary>
internal sealed class LyricsView : Grid
{
    private static readonly int[] Offsets = { -2, -1, 0, 1, 2 };

    private readonly Dictionary<int, FadingLine> _lines = new();
    private readonly Dictionary<int, RowDefinition> _defs = new();
    private readonly Grid _rows = new();
    private readonly TextBlock _probe = new() { TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
    private readonly string?[] _texts = new string?[5];
    private OverlaySettings? _s;
    private LayoutPlan _plan = new(Array.Empty<RowPlan>(), 0);

    public LyricsView()
    {
        foreach (var offset in Offsets)
        {
            var def = new RowDefinition { Height = new GridLength(0) };
            _rows.RowDefinitions.Add(def);
            _defs[offset] = def;

            var line = new FadingLine();
            _lines[offset] = line;
            Grid.SetRow(line.Block, offset + 2);
            _rows.Children.Add(line.Block);
        }
        Children.Add(_rows);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);   // clean edges on a transparent surface
    }

    public void ApplySettings(OverlaySettings s)
    {
        _s = s;
        _plan = OverlayPlacement.Plan(s);

        FontFamily family;
        try { family = new FontFamily($"{s.FontFamily}, Segoe UI Variable Display, Segoe UI"); }
        catch { family = new FontFamily("Segoe UI"); }

        FontWeight weight;
        try { weight = (FontWeight)new FontWeightConverter().ConvertFromString(s.FontWeight)!; }
        catch { weight = FontWeights.SemiBold; }

        Color color;
        try { color = (Color)ColorConverter.ConvertFromString(s.TextColor); }
        catch { color = Colors.White; }
        var brush = new SolidColorBrush(color);
        brush.Freeze();

        _probe.FontFamily = family;
        _probe.FontWeight = weight;

        var opacity = Math.Clamp(s.TextOpacity, 0.1, 1.0);
        var align = s.TextAlign switch
        {
            TextAlignSetting.Center => TextAlignment.Center,
            TextAlignSetting.Right => TextAlignment.Right,
            _ => TextAlignment.Left,
        };

        // a fixed-width column with even padding, so every line shares the same edges
        _rows.Width = OverlayPlacement.ClampWidth(s.LyricsWidth);
        _rows.Height = _plan.ContentHeight;
        _rows.Margin = new Thickness(OverlayPlacement.Padding);
        _rows.HorizontalAlignment = HorizontalAlignment.Left;
        _rows.VerticalAlignment = s.VerticalAlign switch
        {
            BlockAlignSetting.Middle => VerticalAlignment.Center,
            BlockAlignSetting.Bottom => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Top,
        };

        foreach (var offset in Offsets)
        {
            var line = _lines[offset];
            var row = _plan.Rows.FirstOrDefault(r => r.Offset == offset);
            if (row is null)
            {
                _defs[offset].Height = new GridLength(0);
                line.Block.Visibility = Visibility.Collapsed;
                line.Prepare = null;
                line.ClearNow();
                continue;
            }

            line.Block.Visibility = Visibility.Visible;
            line.Block.FontFamily = family;
            line.Block.FontWeight = weight;
            line.Block.Foreground = brush;
            line.Block.TextAlignment = align;

            // previous rows grow upwards, the current row is anchored, upcoming rows grow downwards
            _defs[offset].Height = new GridLength(row.RegionHeight + row.Gap);
            line.Block.VerticalAlignment = offset < 0 ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            line.Block.Margin = offset < 0 ? new Thickness(0, 0, 0, row.Gap)
                              : offset > 0 ? new Thickness(0, row.Gap, 0, 0)
                              : new Thickness(0);

            var rowPlan = row;
            line.Prepare = (b, t) => FitBlock(b, t, rowPlan.FontSize, Math.Min(2, rowPlan.MaxLines), rowPlan.MaxLines);

            var neighbour = offset == 0 ? 1.0
                : (offset < 0 ? s.PreviousLineOpacity : s.UpcomingLineOpacity) * (Math.Abs(offset) == 2 ? 0.55 : 1.0);
            line.TargetOpacity = opacity * neighbour;
            line.Refresh();
        }

        var shadow = Math.Clamp(s.ShadowIntensity, 0, 1);
        _rows.Effect = shadow <= 0
            ? null
            : new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 6 + 14 * shadow,
                ShadowDepth = 1 + 2 * shadow,
                Direction = 270,
                Opacity = 0.35 + 0.6 * shadow,
            };

        ApplyTexts();
    }

    /// <summary>Shows a set of lines (any of them may be null). Lines the layout has no room for are simply not shown.</summary>
    public void Show(string? previous2, string? previous, string? current, string? next, string? next2)
    {
        _texts[0] = previous2; _texts[1] = previous; _texts[2] = current; _texts[3] = next; _texts[4] = next2;
        ApplyTexts();
    }

    private void ApplyTexts()
    {
        if (_s is null) return;
        var duration = TimeSpan.FromMilliseconds(Math.Max(_s.AnimationMs, 1));
        foreach (var offset in Offsets)
        {
            var visible = _plan.Rows.Any(r => r.Offset == offset);
            _lines[offset].Set(visible ? _texts[offset + 2] : null, duration);
        }
    }

    /// <summary>Fades the whole stack in or out.</summary>
    public void FadeTo(bool visible, double milliseconds) =>
        BeginAnimation(OpacityProperty, new DoubleAnimation(visible ? 1 : 0, TimeSpan.FromMilliseconds(Math.Max(milliseconds, 1))));

    private void FitBlock(TextBlock block, string text, double baseSize, int targetLines, int hardLines)
    {
        var size = FontFit.Choose(baseSize, FontFit.MinFor(baseSize), targetLines, s => CountLines(text, s));
        block.FontSize = size;
        block.LineHeight = OverlayPlacement.LineHeight(size);
        block.MaxHeight = hardLines * block.LineHeight + 1;   // anything beyond the allowed lines is trimmed with an ellipsis
    }

    private int CountLines(string text, double size)
    {
        _probe.Text = text;
        _probe.FontSize = size;
        _probe.LineHeight = OverlayPlacement.LineHeight(size);
        _probe.Measure(new Size(OverlayPlacement.ClampWidth(_s?.LyricsWidth ?? 640), double.PositiveInfinity));
        return Math.Max(1, (int)Math.Round(_probe.DesiredSize.Height / _probe.LineHeight));
    }
}
