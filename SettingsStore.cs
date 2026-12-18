using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DockPad;

internal static class DataPaths
{
    public static string UserDataDir
    {
        get
        {
            var ov = Environment.GetEnvironmentVariable("DOCKPAD_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(ov)) return ov.Trim();
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "dockpad");
        }
    }

    public static string UserFile(string name) => Path.Combine(UserDataDir, name);

    public static bool WriteJsonAtomic(string file, object data, bool indented = true)
    {
        var dir = Path.GetDirectoryName(file)!;
        var tmp = file + ".tmp";
        var text = JsonSerializer.Serialize(data, new JsonSerializerOptions
        {
            WriteIndented = indented,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(tmp, text);
            File.Move(tmp, file, true);
            return true;
        }
        catch
        {
            try { File.WriteAllText(file, text); return true; } catch { return false; }
        }
    }

    public static string ReadTextSafe(string file)
    {
        if (!File.Exists(file)) return "";
        return File.ReadAllText(file).TrimStart('\uFEFF');
    }
}

internal sealed class SettingsModel
{
    public double dockOpacity { get; set; } = 0.6;
    public string dockColor { get; set; } = "#1c1c1e";
    public string dockBtnColor { get; set; } = "#ffffff";
    public int iconSize { get; set; } = 50;
    public int gridIconSize { get; set; } = 54;
    public int snapEdge { get; set; } = 30;
    public bool hoverPreview { get; set; } = true;
    public bool dockOnTop { get; set; } = false;
    public bool autoHide { get; set; } = false;
    public bool hideDock { get; set; } = false;
    public int autoHideDelay { get; set; } = 700;
    public double panelOpacity { get; set; } = 0.92;
    public bool closeOnBlur { get; set; } = true;
    public string sortMode { get; set; } = "manual";
    public string panelColor { get; set; } = "#fafafc";
    public string appNameColor { get; set; } = "#1c1c1e";
    public string themeGradient { get; set; } = "";
    public bool lowGpu { get; set; } = false;
    public string hotkeyPanel { get; set; } = "";
    public string hotkeySettings { get; set; } = "";
    public string hotkeyScan { get; set; } = "";

    public SettingsModel Clone() => (SettingsModel)MemberwiseClone();
}

internal sealed class SettingsStore
{
    private static readonly Regex ColorRe = new("^#[0-9a-f]{6}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HotkeyRe = new("^[A-Za-z0-9+\\-]{0,40}$", RegexOptions.Compiled);
    private static readonly HashSet<string> SortModes = new() { "manual", "recent", "name" };

    private SettingsModel? _cache;
    private System.Threading.Timer? _flushTimer;
    private readonly object _saveLock = new();
    private static string FilePath => DataPaths.UserFile("settings.json");

    public SettingsModel Get() => Load().Clone();

    private SettingsModel Load()
    {
        if (_cache != null) return _cache;
        var s = new SettingsModel();
        try
        {
            var raw = DataPaths.ReadTextSafe(FilePath);
            if (!string.IsNullOrWhiteSpace(raw) && JsonNode.Parse(raw) is JsonObject obj)
                ApplyPatch(s, obj);
        }
        catch { }
        _cache = s;
        return s;
    }

    public SettingsModel Set(JsonObject? patch, bool deferPersist = false)
    {
        var cur = Load();
        if (patch != null) ApplyPatch(cur, patch);
        if (deferPersist) SchedulePersist();
        else PersistNow();
        return cur.Clone();
    }

    public void PersistNow()
    {
        SettingsModel? snap;
        lock (_saveLock)
        {
            _flushTimer?.Dispose();
            _flushTimer = null;
            snap = _cache?.Clone();
        }
        if (snap != null) DataPaths.WriteJsonAtomic(FilePath, snap);
    }

    private void SchedulePersist()
    {
        lock (_saveLock)
        {
            _flushTimer?.Dispose();
            _flushTimer = new System.Threading.Timer(_ => PersistNow(), null, 200, Timeout.Infinite);
        }
    }

    private static void ApplyPatch(SettingsModel s, JsonObject obj)
    {
        if (TryDouble(obj, "dockOpacity", out var d1)) s.dockOpacity = Math.Clamp(d1, 0, 1);
        if (TryDouble(obj, "panelOpacity", out var d2)) s.panelOpacity = Math.Clamp(d2, 0, 1);
        if (TryInt(obj, "iconSize", out var i1)) s.iconSize = Math.Clamp(i1, 36, 64);
        if (TryInt(obj, "gridIconSize", out var i2)) s.gridIconSize = Math.Clamp(i2, 36, 96);
        if (TryInt(obj, "snapEdge", out var i3)) s.snapEdge = Math.Clamp(i3, 0, 120);
        if (TryInt(obj, "autoHideDelay", out var i4)) s.autoHideDelay = Math.Clamp(i4, 200, 3000);
        if (TryBool(obj, "hoverPreview", out var b1)) s.hoverPreview = b1;
        if (TryBool(obj, "dockOnTop", out var b2)) s.dockOnTop = b2;
        if (TryBool(obj, "autoHide", out var b3)) s.autoHide = b3;
        if (TryBool(obj, "hideDock", out var b6)) s.hideDock = b6;
        if (TryBool(obj, "closeOnBlur", out var b4)) s.closeOnBlur = b4;
        if (TryBool(obj, "lowGpu", out var b5)) s.lowGpu = b5;
        if (TrySurfaceColor(obj, "dockColor", out var c1)) s.dockColor = c1;
        if (TryColor(obj, "dockBtnColor", out var c2)) s.dockBtnColor = c2;
        if (TrySurfaceColor(obj, "panelColor", out var c3)) s.panelColor = c3;
        if (TryColor(obj, "appNameColor", out var c4)) s.appNameColor = c4;
        if (TryStr(obj, "sortMode", out var sm) && SortModes.Contains(sm)) s.sortMode = sm;
        if (TryStr(obj, "themeGradient", out var tg))
        {
            s.themeGradient = tg == "twilight" ? "twilight" : "";
            // 兼容旧版 themeGradient="twilight" 配置，平滑映射到独立渐变色字段
            if (s.themeGradient == "twilight")
            {
                if (!UiHelpers.TryParseGradient(s.dockColor, out _, out _)) s.dockColor = UiHelpers.TwilightGradientSpec;
                if (!UiHelpers.TryParseGradient(s.panelColor, out _, out _)) s.panelColor = UiHelpers.TwilightGradientSpec;
                s.themeGradient = "";
            }
        }
        if (TryHotkey(obj, "hotkeyPanel", out var h1)) s.hotkeyPanel = h1;
        if (TryHotkey(obj, "hotkeySettings", out var h2)) s.hotkeySettings = h2;
        if (TryHotkey(obj, "hotkeyScan", out var h3)) s.hotkeyScan = h3;
    }

    private static bool TryDouble(JsonObject o, string k, out double v)
    {
        v = 0;
        if (!o.TryGetPropertyValue(k, out var n) || n == null) return false;
        try { v = n.GetValue<double>(); return double.IsFinite(v); } catch { return double.TryParse(n.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && double.IsFinite(v); }
    }

    private static bool TryInt(JsonObject o, string k, out int v)
    {
        v = 0;
        if (!TryDouble(o, k, out var d)) return false;
        v = (int)Math.Round(d);
        return true;
    }

    private static bool TryBool(JsonObject o, string k, out bool v)
    {
        v = false;
        if (!o.TryGetPropertyValue(k, out var n) || n == null) return false;
        try { v = n.GetValue<bool>(); return true; } catch { return bool.TryParse(n.ToString(), out v); }
    }

    private static bool TryStr(JsonObject o, string k, out string v)
    {
        v = "";
        if (!o.TryGetPropertyValue(k, out var n) || n == null) return false;
        v = n.ToString();
        return true;
    }

    private static bool TryColor(JsonObject o, string k, out string v)
    {
        if (TryStr(o, k, out v) && ColorRe.IsMatch(v)) { v = v.ToLowerInvariant(); return true; }
        v = "";
        return false;
    }

    private static bool TrySurfaceColor(JsonObject o, string k, out string v)
    {
        if (TryStr(o, k, out var s))
        {
            var trimmed = s.Trim();
            if (ColorRe.IsMatch(trimmed)) { v = trimmed.ToLowerInvariant(); return true; }
            if (UiHelpers.TryParseGradient(trimmed, out var ang, out var stops))
            {
                v = UiHelpers.FormatGradient(ang, stops);
                return true;
            }
        }
        v = "";
        return false;
    }

    private static bool TryHotkey(JsonObject o, string k, out string v)
    {
        if (TryStr(o, k, out v)) { v = HotkeyRe.IsMatch(v) ? v : ""; return true; }
        return false;
    }
}
