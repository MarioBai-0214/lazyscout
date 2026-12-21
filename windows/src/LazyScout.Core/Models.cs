using System.Text.Json;
using System.Text.Json.Serialization;

namespace LazyScout.Core;

public enum SceneMode
{
    ShortVideo = 1,
    Video = 2,
    Novel = 3,
    News = 4,
}

public enum DisplayMode
{
    Original = 0,
    Gray = 1,
    Sketch = 2,
    Mimic = 3,
}

public readonly record struct RectD(double X, double Y, double Width, double Height);

public readonly record struct RgbColor(double R, double G, double B);

public sealed class SavedMark
{
    public string Target { get; set; } = "";
    public string Title { get; set; } = "";
    public string Badge { get; set; } = "";
    public string SourceKind { get; set; } = "web";
    public int SceneMode { get; set; } = 1;
}

public sealed class SceneSnapshot
{
    public RectD? Frame { get; set; }
    public double? Opacity { get; set; }
    public int? DisplayMode { get; set; }
}

public sealed class AppConstants
{
    public const string Version = "0.5.2";
    public const int MaxSavedMarks = 12;
    public const int EdgeDockMaxVisibleMarks = 8;
    public const double DefaultOpacity = 0.82;
    public const double MinOpacity = 0.15;
    public const double MaxOpacity = 1.0;
    public const double DefaultWidth = 380;
    public const double DefaultHeight = 644;

    public static RectD DefaultFrame(SceneMode mode, double workWidth, double workHeight)
    {
        double w = workWidth > 0 ? workWidth : 1280;
        double h = workHeight > 0 ? workHeight : 800;

        (double sw, double sh) = mode switch
        {
            SceneMode.ShortVideo => (DefaultWidth, DefaultHeight),
            SceneMode.Video => (520.0, 293.0),
            SceneMode.Novel => (420.0, 260.0),
            SceneMode.News => (460.0, 520.0),
            _ => (DefaultWidth, DefaultHeight),
        };

        double width = Math.Min(sw, Math.Max(220.0, w - 48.0));
        double height = Math.Min(sh, Math.Max(220.0, h - 60.0));
        double x = Math.Max(0.0, w - width - 24.0);
        double y = Math.Min(30.0, Math.Max(0.0, h - height));
        return new RectD(x, y, width, height);
    }
}

public sealed class AppState
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new RectDJsonConverter() },
    };

    public int SceneModeRaw { get; set; } = 1;
    public int DisplayModeRaw { get; set; } = 2;
    public double Opacity { get; set; } = 0.82;
    public bool ClickThrough { get; set; } = true;
    public bool LoginMode { get; set; } = false;
    public bool Muted { get; set; } = true;
    public bool SmartFocus { get; set; } = true;
    public bool AutoFitAspect { get; set; } = true;
    public bool ScreenShareHidden { get; set; } = true;
    public string EdgeDockSide { get; set; } = "right";
    public bool NovelLogStyle { get; set; } = false;
    public bool MimicHasSample { get; set; } = false;
    public string MimicBgHex { get; set; } = "";
    public double MimicLineR { get; set; } = 0.18;
    public double MimicLineG { get; set; } = 0.18;
    public double MimicLineB { get; set; } = 0.18;
    public string MimicCardFieldB64 { get; set; } = "";
    public bool SuppressMimicCaptureNotice { get; set; } = false;
    public string Language { get; set; } = "zh";
    public string LastSource { get; set; } = "";
    public string LastSourceKind { get; set; } = "start";
    public Dictionary<int, SceneSnapshot> Scenes { get; set; } = new();
    public List<SavedMark> SavedMarks { get; set; } = new();

    [JsonIgnore]
    public SceneMode Scene
    {
        get => Enum.IsDefined(typeof(SceneMode), SceneModeRaw) ? (SceneMode)SceneModeRaw : SceneMode.ShortVideo;
        set => SceneModeRaw = (int)value;
    }

    [JsonIgnore]
    public DisplayMode Display
    {
        get => Enum.IsDefined(typeof(DisplayMode), DisplayModeRaw) ? (DisplayMode)DisplayModeRaw : DisplayMode.Sketch;
        set => DisplayModeRaw = (int)value;
    }

    [JsonIgnore]
    public bool IsEnglish => Language == "en";

    public IReadOnlyList<SavedMark> VisibleMarks()
    {
        var result = new List<SavedMark>();
        if (SavedMarks == null) return result;
        int take = Math.Min(SavedMarks.Count, AppConstants.EdgeDockMaxVisibleMarks);
        for (int i = 0; i < take; i++)
        {
            var mark = SavedMarks[i];
            if (mark != null) result.Add(mark);
        }
        return result;
    }

    public (SavedMark Mark, bool Updated) UpsertMark(string target, string title, string sourceKind, int sceneRaw)
    {
        string cleanTarget = (target ?? "").Trim();
        string cleanTitle = (title ?? "").Trim();
        if (cleanTitle.Length == 0) cleanTitle = cleanTarget;
        string kind = string.IsNullOrWhiteSpace(sourceKind) ? "web" : sourceKind;
        var mark = new SavedMark
        {
            Target = cleanTarget,
            Title = cleanTitle,
            Badge = MakeMarkBadge(cleanTitle),
            SourceKind = kind,
            SceneMode = sceneRaw,
        };

        SavedMarks ??= new List<SavedMark>();
        int existingIndex = SavedMarks.FindIndex(m => m != null && string.Equals(m.Target, cleanTarget, StringComparison.Ordinal));
        bool updated = existingIndex >= 0;
        if (existingIndex >= 0) SavedMarks.RemoveAt(existingIndex);
        SavedMarks.Insert(0, mark);
        while (SavedMarks.Count > AppConstants.MaxSavedMarks)
        {
            SavedMarks.RemoveAt(SavedMarks.Count - 1);
        }
        return (mark, updated);
    }

    public bool RemoveMarkAt(int index)
    {
        if (SavedMarks == null || index < 0 || index >= SavedMarks.Count) return false;
        SavedMarks.RemoveAt(index);
        return true;
    }

    public static string MakeMarkBadge(string raw)
    {
        string s = (raw ?? "").Trim();
        if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(4);
        }
        foreach (char c in s)
        {
            if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
            {
                return char.ToUpperInvariant(c).ToString();
            }
            if ((c >= 0x4E00 && c <= 0x9FFF)
                || (c >= 0x3400 && c <= 0x4DBF)
                || (c >= 0x3040 && c <= 0x30FF)
                || (c >= 0xAC00 && c <= 0xD7AF))
            {
                return c.ToString();
            }
        }
        return "★";
    }

    public void PersistSceneSnapshot(SceneMode mode, RectD frame)
    {
        Scenes ??= new Dictionary<int, SceneSnapshot>();
        int key = (int)mode;
        if (!Scenes.TryGetValue(key, out SceneSnapshot? snapshot) || snapshot == null)
        {
            snapshot = new SceneSnapshot();
            Scenes[key] = snapshot;
        }
        snapshot.Frame = frame;
    }

    public SceneSnapshot? GetSceneSnapshot(SceneMode mode)
    {
        if (Scenes == null) return null;
        return Scenes.TryGetValue((int)mode, out SceneSnapshot? snapshot) ? snapshot : null;
    }

    public static AppState LoadFromFile(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return new AppState();
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return new AppState();
            var state = JsonSerializer.Deserialize<AppState>(json, JsonOptions);
            if (state == null) return new AppState();
            state.Normalize();
            return state;
        }
        catch
        {
            return new AppState();
        }
    }

    public void SaveToFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Normalize();
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(path, json);
        }
        catch
        {
            // Persisting state must never crash the overlay.
        }
    }

    public static string DefaultConfigPath()
    {
        string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            baseDir = AppContext.BaseDirectory;
        }
        return Path.Combine(baseDir, "LazyScout", "config.json");
    }

    private void Normalize()
    {
        if (SceneModeRaw < 1 || SceneModeRaw > 4) SceneModeRaw = (int)SceneMode.ShortVideo;
        if (DisplayModeRaw < 0 || DisplayModeRaw > 3) DisplayModeRaw = (int)DisplayMode.Sketch;

        if (double.IsNaN(Opacity) || double.IsInfinity(Opacity))
        {
            Opacity = AppConstants.DefaultOpacity;
        }
        else
        {
            Opacity = Math.Min(AppConstants.MaxOpacity, Math.Max(AppConstants.MinOpacity, Opacity));
        }

        if (EdgeDockSide != "left" && EdgeDockSide != "right") EdgeDockSide = "right";
        if (Language != "zh" && Language != "en") Language = "zh";

        MimicBgHex ??= "";
        MimicCardFieldB64 ??= "";
        LastSource ??= "";
        LastSourceKind = string.IsNullOrWhiteSpace(LastSourceKind) ? "start" : LastSourceKind;

        if (Scenes == null) Scenes = new Dictionary<int, SceneSnapshot>();
        foreach (int key in Scenes.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList())
        {
            Scenes.Remove(key);
        }

        var cleaned = new List<SavedMark>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (SavedMarks != null)
        {
            foreach (var mark in SavedMarks)
            {
                if (mark == null) continue;
                string target = mark.Target ?? "";
                if (target.Trim().Length == 0) continue;
                if (!seen.Add(target)) continue;
                mark.Target = target;
                mark.Title ??= "";
                mark.Badge ??= "";
                mark.SourceKind = string.IsNullOrWhiteSpace(mark.SourceKind) ? "web" : mark.SourceKind;
                if (mark.SceneMode < 1 || mark.SceneMode > 4) mark.SceneMode = 1;
                if (mark.Badge.Length == 0)
                {
                    mark.Badge = MakeMarkBadge(mark.Title.Length > 0 ? mark.Title : mark.Target);
                }
                cleaned.Add(mark);
                if (cleaned.Count >= AppConstants.MaxSavedMarks) break;
            }
        }
        SavedMarks = cleaned;

        MimicLineR = NormalizeUnit(MimicLineR, 0.18);
        MimicLineG = NormalizeUnit(MimicLineG, 0.18);
        MimicLineB = NormalizeUnit(MimicLineB, 0.18);
    }

    private static double NormalizeUnit(double value, double fallback)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return fallback;
        if (value < 0.0) return 0.0;
        if (value > 1.0) return 1.0;
        return value;
    }

    private sealed class RectDJsonConverter : JsonConverter<RectD>
    {
        public override RectD Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) return default;
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Expected a RectD object.");
            double x = 0;
            double y = 0;
            double width = 0;
            double height = 0;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) return new RectD(x, y, width, height);
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                string name = (reader.GetString() ?? "").ToLowerInvariant();
                if (!reader.Read()) break;
                double value = reader.TokenType == JsonTokenType.Number ? reader.GetDouble() : 0.0;
                switch (name)
                {
                    case "x": x = value; break;
                    case "y": y = value; break;
                    case "width": width = value; break;
                    case "height": height = value; break;
                }
            }
            throw new JsonException("Unexpected end of RectD object.");
        }

        public override void Write(Utf8JsonWriter writer, RectD value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("X", value.X);
            writer.WriteNumber("Y", value.Y);
            writer.WriteNumber("Width", value.Width);
            writer.WriteNumber("Height", value.Height);
            writer.WriteEndObject();
        }
    }
}
