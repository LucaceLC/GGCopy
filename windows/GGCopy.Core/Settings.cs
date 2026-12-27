using System.Text.Json;
using System.Text.Json.Serialization;

namespace GGCopy.Core;

public enum ImageFormat
{
    Png,
    Jpeg,
    Heic,
}

public static class ImageFormatExtensions
{
    public static string Label(this ImageFormat f) => f switch
    {
        ImageFormat.Png => "PNG（无损）",
        ImageFormat.Jpeg => "JPEG（体积小）",
        ImageFormat.Heic => "HEIC（高压缩）",
        _ => f.ToString()
    };

    /// <summary>GDI+ has no system HEIC encoder on Windows; fall back to JPEG like the macOS build does on failure.</summary>
    public static string FileExtension(this ImageFormat f) => f == ImageFormat.Png ? "png" : "jpg";

    public static bool IsSupportedOnWindows(this ImageFormat f) => f != ImageFormat.Heic;
}

public enum CopyBehavior
{
    Always,
    Never,
    Ask,
}

public static class CopyBehaviorExtensions
{
    public static string Label(this CopyBehavior b) => b switch
    {
        CopyBehavior.Always => "总是复制到剪贴板",
        CopyBehavior.Never => "从不",
        CopyBehavior.Ask => "每次询问",
        _ => b.ToString()
    };
}

/// <summary>Persisted user settings. JSON shape mirrors the macOS build (camelCase keys, string enums).</summary>
public sealed class AppSettings
{
    public Dictionary<HotkeyAction, Hotkey> Hotkeys { get; set; } = new();

    public CopyBehavior CopyToClipboard { get; set; } = CopyBehavior.Always;
    public ImageFormat ImageFormat { get; set; } = ImageFormat.Png;
    public double JpegQuality { get; set; } = 0.9;
    public string SaveFolder { get; set; } = @"~\Pictures\GGCopy";
    public string FileNamePattern { get; set; } = "GGCopy-yyyyMMdd-HHmmss";
    public bool LaunchAtLogin { get; set; }
    public bool ShowMagnifier { get; set; } = true;
    public double MagnifierSize { get; set; } = 120;
    public bool DetectWindows { get; set; } = true;
    public bool SnapToEdges { get; set; } = true;
    public AnnotationColor DefaultColor { get; set; } = AnnotationColor.Red;
    public double DefaultStrokeWidth { get; set; } = AnnotationMath.DefaultStrokeWidth;
    public bool DefaultFilled { get; set; }
    public int HistoryLimit { get; set; } = 30;
    public double PinOpacity { get; set; } = 1.0;
    public bool PinAlwaysOnTop { get; set; } = true;
    public bool PinShadow { get; set; } = true;
    public string Language { get; set; } = "zh-Hans";
    public bool FirstRunDone { get; set; }
    /// <summary>Bumped when default hotkeys change so existing installs migrate automatically.
    /// Null when the key is absent from an older settings file (mirrors Swift decodeIfPresent).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? HotkeySchema { get; set; } = 3;

    public AppSettings()
    {
        foreach (var action in Enum.GetValues<HotkeyAction>())
            Hotkeys[action] = action.DefaultHotkey();
    }

    // ----- Persistence -----------------------------------------------------

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters =
        {
            new HotkeyDictionaryConverter(),
            new AnnotationColorConverter(),
            new CopyBehaviorConverter(),
            new ImageFormatConverter(),
            new HotkeyModifiersConverter(),
        }
    };

    /// <summary>%APPDATA%\GGCopy\settings.json (Windows counterpart of ~/Library/Application Support/GGCopy).</summary>
    public static string DefaultDirectory
    {
        get
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var dir = Path.Combine(appData, "GGCopy");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string DefaultPath => Path.Combine(DefaultDirectory, "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            // A file written by an older build has no hotkeySchema key; System.Text.Json keeps the property
            // default (2) in that case, so detect absence explicitly and treat it as 0 (needs migration).
            if (!json.Contains("hotkeySchema", StringComparison.OrdinalIgnoreCase)) settings.HotkeySchema = 0;
            settings.Normalize();
            // Migrate legacy bare function keys (mac v0.1 defaults) to modifier combos, exactly once.
            if ((settings.HotkeySchema ?? 0) < 2)
            {
                var legacy = new Dictionary<HotkeyAction, Hotkey>
                {
                    [HotkeyAction.StartCapture] = new Hotkey(null, "f1"),
                    [HotkeyAction.PasteImage] = new Hotkey(null, "f3"),
                    [HotkeyAction.ToggleColors] = new Hotkey(new[] { HotkeyModifier.Shift }, "f3"),
                };
                var changed = false;
                foreach (var (action, old) in legacy)
                {
                    if (settings.Hotkeys.TryGetValue(action, out var cur) && cur.Equals(old))
                    {
                        settings.Hotkeys[action] = action.DefaultHotkey();
                        changed = true;
                    }
                }
                settings.HotkeySchema = 2;
                if (changed) settings.Save(path);
            }
            // Schema 3: Windows defaults moved from Ctrl+Shift+A/P to Snipaste-style F1/F3.
            // Only entries still holding the OLD default are migrated; user-customised bindings are kept.
            if ((settings.HotkeySchema ?? 0) < 3)
            {
                var previousDefaults = new Dictionary<HotkeyAction, Hotkey>
                {
                    [HotkeyAction.StartCapture] = new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "a"),
                    [HotkeyAction.PasteImage] = new Hotkey(new[] { HotkeyModifier.Control, HotkeyModifier.Shift }, "p"),
                };
                var migrated = false;
                foreach (var (action, oldDefault) in previousDefaults)
                {
                    if (settings.Hotkeys.TryGetValue(action, out var cur) && cur.Equals(oldDefault))
                    {
                        settings.Hotkeys[action] = action.DefaultHotkey();
                        migrated = true;
                    }
                }
                settings.HotkeySchema = 3;
                if (migrated) settings.Save(path);
            }
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(path, json);
        }
        catch
        {
            // Best effort: a read-only profile or full disk must not crash the app.
        }
    }

    /// <summary>Fill in missing hotkey entries and clamp out-of-range values.</summary>
    public void Normalize()
    {
        Hotkeys ??= new Dictionary<HotkeyAction, Hotkey>();
        foreach (var action in Enum.GetValues<HotkeyAction>())
            if (!Hotkeys.TryGetValue(action, out var hk) || hk == null)
                Hotkeys[action] = action.DefaultHotkey();
        if (JpegQuality is <= 0 or >= 1) JpegQuality = 0.9;
        if (MagnifierSize <= 40) MagnifierSize = 120;
        if (DefaultStrokeWidth < 1) DefaultStrokeWidth = AnnotationMath.DefaultStrokeWidth;
        if (HistoryLimit < 0) HistoryLimit = 0;
        if (PinOpacity <= 0) PinOpacity = 1.0;
        if (string.IsNullOrWhiteSpace(SaveFolder)) SaveFolder = @"~\Pictures\GGCopy";
        if (string.IsNullOrWhiteSpace(FileNamePattern)) FileNamePattern = "GGCopy-yyyyMMdd-HHmmss";
        if (!Enum.IsDefined(ImageFormat)) ImageFormat = ImageFormat.Png;
        if (!Enum.IsDefined(CopyToClipboard)) CopyToClipboard = CopyBehavior.Always;
    }

    /// <summary>Expand ~ and create the folder if needed.</summary>
    public string ResolvedSaveFolder()
    {
        var path = SaveFolder;
        if (path.StartsWith("~"))
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            path = Path.Combine(profile, path[1..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
        try { Directory.CreateDirectory(path); } catch { }
        return path;
    }

    /// <summary>Format file name from pattern with date tokens (yyyyMMdd, HHmmss, yyyy, MM, dd, HH, mm, ss).</summary>
    public string FileName(DateTime? date = null)
    {
        var d = date ?? DateTime.Now;
        var pattern = FileNamePattern;
        var tokens = new (string Token, string Format)[]
        {
            ("yyyyMMdd", "yyyyMMdd"), ("HHmmss", "HHmmss"),
            ("yyyy", "yyyy"), ("MM", "MM"), ("dd", "dd"), ("HH", "HH"), ("mm", "mm"), ("ss", "ss")
        };
        foreach (var (token, format) in tokens)
            if (pattern.Contains(token)) pattern = pattern.Replace(token, d.ToString(format));
        return pattern + "." + ImageFormat.FileExtension();
    }

    // ----- JSON converters (match the macOS settings.json shape) --------------------

    private sealed class HotkeyDictionaryConverter : JsonConverter<Dictionary<HotkeyAction, Hotkey>>
    {
        public override Dictionary<HotkeyAction, Hotkey>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject) return new Dictionary<HotkeyAction, Hotkey>();
            var result = new Dictionary<HotkeyAction, Hotkey>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                var name = reader.GetString()!;
                reader.Read();
                var hk = JsonSerializer.Deserialize<Hotkey>(ref reader, options);
                var action = Enum.GetValues<HotkeyAction>().FirstOrDefault(a =>
                    string.Equals(a.ToString(), name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a.ToSettingsKey(), name, StringComparison.OrdinalIgnoreCase));
                if (hk != null && Enum.IsDefined(action)) result[action] = hk;
            }
            return result;
        }

        public override void Write(Utf8JsonWriter writer, Dictionary<HotkeyAction, Hotkey> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (action, hk) in value.OrderBy(kv => (int)kv.Key))
            {
                writer.WritePropertyName(action.ToSettingsKey());
                JsonSerializer.Serialize(writer, hk, options);
            }
            writer.WriteEndObject();
        }
    }

    /// <summary>Serializes "cmd"/"alt"/"ctrl"/"shift" exactly like the macOS settings file.</summary>
    public sealed class HotkeyModifiersConverter : JsonConverter<HashSet<HotkeyModifier>>
    {
        private static string Name(HotkeyModifier m) => m switch
        {
            HotkeyModifier.Command => "cmd",
            HotkeyModifier.Option => "alt",
            HotkeyModifier.Control => "ctrl",
            HotkeyModifier.Shift => "shift",
            _ => m.ToString()
        };

        private static HotkeyModifier? Parse(string s) => s.ToLowerInvariant() switch
        {
            "cmd" or "command" => HotkeyModifier.Command,
            "alt" or "option" => HotkeyModifier.Option,
            "ctrl" or "control" => HotkeyModifier.Control,
            "shift" => HotkeyModifier.Shift,
            _ => null
        };

        public override HashSet<HotkeyModifier>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var set = new HashSet<HotkeyModifier>();
            if (reader.TokenType != JsonTokenType.StartArray) return set;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) break;
                var m = Parse(reader.GetString() ?? "");
                if (m.HasValue) set.Add(m.Value);
            }
            return set;
        }

        public override void Write(Utf8JsonWriter writer, HashSet<HotkeyModifier> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var m in value.OrderBy(x => x)) writer.WriteStringValue(Name(m));
            writer.WriteEndArray();
        }
    }

    private sealed class AnnotationColorConverter : JsonConverter<AnnotationColor>
    {
        public override AnnotationColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            double r = 0, g = 0, b = 0, a = 1;
            if (reader.TokenType != JsonTokenType.StartObject) return AnnotationColor.Red;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                var name = reader.GetString();
                reader.Read();
                switch (name?.ToLowerInvariant())
                {
                    case "r": r = reader.GetDouble(); break;
                    case "g": g = reader.GetDouble(); break;
                    case "b": b = reader.GetDouble(); break;
                    case "a": a = reader.GetDouble(); break;
                }
            }
            return new AnnotationColor(r, g, b, a);
        }

        public override void Write(Utf8JsonWriter writer, AnnotationColor value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("r", value.R);
            writer.WriteNumber("g", value.G);
            writer.WriteNumber("b", value.B);
            writer.WriteNumber("a", value.A);
            writer.WriteEndObject();
        }
    }

    private sealed class CopyBehaviorConverter : JsonConverter<CopyBehavior>
    {
        public override CopyBehavior Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && Enum.TryParse<CopyBehavior>(reader.GetString(), true, out var v)) return v;
            if (reader.TokenType == JsonTokenType.Number) return (CopyBehavior)(reader.GetInt32() % 3);
            return CopyBehavior.Always;
        }

        public override void Write(Utf8JsonWriter writer, CopyBehavior value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value switch
            {
                CopyBehavior.Always => "always",
                CopyBehavior.Never => "never",
                _ => "ask"
            });
    }

    private sealed class ImageFormatConverter : JsonConverter<ImageFormat>
    {
        public override ImageFormat Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType switch
            {
                JsonTokenType.String when Enum.TryParse<ImageFormat>(reader.GetString(), true, out var v) => v,
                JsonTokenType.Number => (ImageFormat)(reader.GetInt32() % 3),
                _ => ImageFormat.Png
            };

        public override void Write(Utf8JsonWriter writer, ImageFormat value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value switch
            {
                ImageFormat.Png => "png",
                ImageFormat.Jpeg => "jpeg",
                _ => "heic"
            });
    }
}

internal static class HotkeyActionSettingsKeys
{
    /// <summary>camelCase keys as written by the macOS build (Swift enum raw values).</summary>
    public static string ToSettingsKey(this HotkeyAction action) => action switch
    {
        HotkeyAction.StartCapture => "startCapture",
        HotkeyAction.PasteImage => "pasteImage",
        HotkeyAction.ToggleColors => "toggleColors",
        HotkeyAction.QuickSave => "quickSave",
        _ => action.ToString()
    };
}