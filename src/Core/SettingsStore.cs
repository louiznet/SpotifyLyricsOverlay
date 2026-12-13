using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LyricsOverlay.Core;

/// <summary>Brings every value into its legal range so a hand-edited or damaged file can never break the overlay.</summary>
public static class SettingsValidator
{
    private static readonly string[] Weights = { "Light", "Normal", "Medium", "SemiBold", "Bold", "ExtraBold" };
    private static readonly Regex Color = new(@"^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.Compiled);

    public static List<string> Validate(OverlaySettings s)
    {
        var notes = new List<string>();
        var d = new OverlaySettings();

        void Num(string name, double value, double min, double max, double fallback, Action<double> set)
        {
            var fixedValue = double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
            if (fixedValue != value) notes.Add($"{name} adjusted to {fixedValue}");
            set(fixedValue);
        }
        void Int(string name, int value, int min, int max, Action<int> set)
        {
            var fixedValue = Math.Clamp(value, min, max);
            if (fixedValue != value) notes.Add($"{name} adjusted to {fixedValue}");
            set(fixedValue);
        }
        void Enum<T>(string name, T value, T fallback, Action<T> set) where T : struct, Enum
        {
            if (!System.Enum.IsDefined(value)) { notes.Add($"{name} reset to {fallback}"); set(fallback); }
        }

        Num("FontSize", s.FontSize, OverlayPlacement.MinFontSize, OverlayPlacement.MaxFontSize, d.FontSize, v => s.FontSize = v);
        Num("TextOpacity", s.TextOpacity, 0.1, 1, d.TextOpacity, v => s.TextOpacity = v);
        Num("ShadowIntensity", s.ShadowIntensity, 0, 1, d.ShadowIntensity, v => s.ShadowIntensity = v);
        Num("PreviousLineOpacity", s.PreviousLineOpacity, 0, 1, d.PreviousLineOpacity, v => s.PreviousLineOpacity = v);
        Num("UpcomingLineOpacity", s.UpcomingLineOpacity, 0, 1, d.UpcomingLineOpacity, v => s.UpcomingLineOpacity = v);
        Num("LyricsWidth", s.LyricsWidth, OverlayPlacement.MinLyricsWidth, OverlayPlacement.MaxLyricsWidth, d.LyricsWidth, v => s.LyricsWidth = v);
        Num("LyricsHeight", s.LyricsHeight, OverlayPlacement.MinLyricsHeight, OverlayPlacement.MaxLyricsHeight, d.LyricsHeight, v => s.LyricsHeight = v);
        Num("LineSpacing", s.LineSpacing, 0, 40, d.LineSpacing, v => s.LineSpacing = v);
        Num("FadeInMs", s.FadeInMs, 50, 3000, d.FadeInMs, v => s.FadeInMs = v);
        Num("FadeOutMs", s.FadeOutMs, 50, 3000, d.FadeOutMs, v => s.FadeOutMs = v);
        Num("AnimationMs", s.AnimationMs, 50, 2000, d.AnimationMs, v => s.AnimationMs = v);
        Num("CustomX", s.CustomX, 0, 1, d.CustomX, v => s.CustomX = v);
        Num("CustomY", s.CustomY, 0, 1, d.CustomY, v => s.CustomY = v);
        Int("VisibleLines", s.VisibleLines, 1, 5, v => s.VisibleLines = v);
        Int("MonitorIndex", s.MonitorIndex, 0, 15, v => s.MonitorIndex = v);
        Int("SyncOffsetMs", s.SyncOffsetMs, -5000, 5000, v => s.SyncOffsetMs = v);

        if (s.ExactX is { } ex && (!double.IsFinite(ex) || Math.Abs(ex) > 100000)) { s.ExactX = null; s.ExactY = null; notes.Add("Exact position discarded"); }
        if (s.ExactY is { } ey && (!double.IsFinite(ey) || Math.Abs(ey) > 100000)) { s.ExactX = null; s.ExactY = null; notes.Add("Exact position discarded"); }
        if (s.ExactMonitorWidth is <= 0 || s.ExactMonitorHeight is <= 0) { s.ExactMonitorWidth = null; s.ExactMonitorHeight = null; s.ExactX = null; s.ExactY = null; }

        Enum("Position", s.Position, d.Position, v => s.Position = v);
        Enum("Layer", s.Layer, d.Layer, v => s.Layer = v);
        Enum("TextAlign", s.TextAlign, d.TextAlign, v => s.TextAlign = v);
        Enum("VerticalAlign", s.VerticalAlign, d.VerticalAlign, v => s.VerticalAlign = v);
        Enum("WhenPaused", s.WhenPaused, d.WhenPaused, v => s.WhenPaused = v);

        if (string.IsNullOrWhiteSpace(s.TextColor) || !Color.IsMatch(s.TextColor)) { s.TextColor = d.TextColor; notes.Add("TextColor reset"); }
        if (string.IsNullOrWhiteSpace(s.FontFamily) || s.FontFamily.Length > 100) { s.FontFamily = d.FontFamily; notes.Add("FontFamily reset"); }
        if (!Weights.Contains(s.FontWeight)) { s.FontWeight = d.FontWeight; notes.Add("FontWeight reset"); }
        s.MonitorDeviceName ??= "";
        return notes;
    }
}

public enum SettingsLoadResult { Loaded, CreatedDefaults, RecoveredFromBackup, CorruptUsedDefaults }

/// <summary>
/// Loads and saves settings.json safely: values are validated, a damaged file is set aside (never deleted),
/// the previous good file is kept as .bak, and writes are atomic so a crash or shutdown cannot leave a half-written file.
/// </summary>
public sealed class SettingsStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private enum ReadState { Missing, Corrupt, Ok }

    private readonly object _lock = new();
    private readonly object _ioLock = new();
    private readonly TimeSpan _debounce;
    private Timer? _timer;
    private string? _pendingJson;
    private bool _disposed;

    public string FilePath { get; }
    public string BackupPath => FilePath + ".bak";
    public OverlaySettings Settings { get; private set; } = new();
    public SettingsLoadResult LoadResult { get; private set; }
    public List<string> Notes { get; } = new();
    public string? LastSaveError { get; private set; }

    public SettingsStore(string filePath, TimeSpan? debounce = null)
    {
        FilePath = filePath;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(500);
        Load();
    }

    // ---------- loading ----------

    private void Load()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);

        var main = TryRead(FilePath, out var mainState);
        if (mainState == ReadState.Ok)
        {
            Settings = main!;
            LoadResult = SettingsLoadResult.Loaded;
            return;
        }

        if (mainState == ReadState.Corrupt)
        {
            var aside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(FilePath))!,
                $"settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Move(FilePath, aside, overwrite: true); Notes.Add($"Damaged settings file kept as {Path.GetFileName(aside)}"); }
            catch (Exception ex) { Notes.Add($"Could not set aside damaged settings file: {ex.Message}"); }
        }

        var backup = TryRead(BackupPath, out var backupState);
        if (backupState == ReadState.Ok)
        {
            Settings = backup!;
            LoadResult = SettingsLoadResult.RecoveredFromBackup;
            Notes.Add("Settings restored from the last good backup");
            SaveNow();
            return;
        }

        Settings = new OverlaySettings();
        LoadResult = mainState == ReadState.Corrupt ? SettingsLoadResult.CorruptUsedDefaults : SettingsLoadResult.CreatedDefaults;
        if (LoadResult == SettingsLoadResult.CreatedDefaults) SaveNow();   // first run: nothing valid exists to protect
    }

    private OverlaySettings? TryRead(string path, out ReadState state)
    {
        if (!File.Exists(path)) { state = ReadState.Missing; return null; }
        try
        {
            var text = File.ReadAllText(path);
            var parsed = string.IsNullOrWhiteSpace(text) ? null : Parse(text, Notes);
            state = parsed is null ? ReadState.Corrupt : ReadState.Ok;
            return parsed;
        }
        catch (IOException) { state = ReadState.Corrupt; return null; }
        catch (UnauthorizedAccessException) { state = ReadState.Corrupt; return null; }
    }

    /// <summary>Reads each known field on its own, so one bad value never discards the rest.</summary>
    public static OverlaySettings? Parse(string json, List<string> notes)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return null; }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var settings = new OverlaySettings();
            var props = typeof(OverlaySettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite)
                .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

            foreach (var member in doc.RootElement.EnumerateObject())
            {
                if (!props.TryGetValue(member.Name, out var prop)) continue;   // unknown or future field
                try
                {
                    var value = JsonSerializer.Deserialize(member.Value, prop.PropertyType, JsonOptions);
                    var nullable = !prop.PropertyType.IsValueType || Nullable.GetUnderlyingType(prop.PropertyType) is not null;
                    if (value is not null || nullable) prop.SetValue(settings, value);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or FormatException)
                {
                    notes.Add($"Ignored invalid value for {prop.Name}");
                }
            }
            notes.AddRange(SettingsValidator.Validate(settings));
            return settings;
        }
    }

    // ---------- saving ----------

    /// <summary>Save soon: bursts of changes (a slider drag, a window drag) collapse into one write.</summary>
    public void RequestSave()
    {
        var json = JsonSerializer.Serialize(Settings, JsonOptions);   // snapshot now, on the caller's thread
        lock (_lock)
        {
            if (_disposed) return;
            _pendingJson = json;
            _timer ??= new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Writes any pending change immediately (used on exit and Windows shutdown).</summary>
    public void Flush()
    {
        string? json;
        lock (_lock) { json = _pendingJson; _pendingJson = null; }
        if (json is not null) Write(json);
    }

    public bool SaveNow()
    {
        lock (_lock) _pendingJson = null;
        return Write(JsonSerializer.Serialize(Settings, JsonOptions));
    }

    private bool Write(string json)
    {
        lock (_ioLock)
        {
            try
            {
                var tmp = FilePath + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    fs.Flush(true);   // really on disk before we swap it in
                }
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, BackupPath, ignoreMetadataErrors: true);
                else File.Move(tmp, FilePath);
                LastSaveError = null;
                return true;
            }
            catch (Exception ex)
            {
                LastSaveError = ex.Message;
                return false;
            }
        }
    }

    /// <summary>Only ever called because the user asked for it.</summary>
    public void ResetToDefaults()
    {
        Settings.CopyFrom(new OverlaySettings());
        RequestSave();
    }

    public void Dispose()
    {
        Timer? timer;
        lock (_lock) { _disposed = true; timer = _timer; _timer = null; }
        timer?.Dispose();
        Flush();
    }
}
