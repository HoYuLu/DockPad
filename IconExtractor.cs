using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockPad;

internal sealed class IconExtractor
{
    private const int IconCacheVersion = 5;
    private const int IconEdge = 192;
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
        { ".ico", ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
    private static readonly Regex UrlIconRe = new(@"^\s*IconFile\s*=\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex IndexSuffixRe = new(@",\s*-?\d+\s*$", RegexOptions.Compiled);

    private Dictionary<string, string>? _disk;
    private bool _diskDirty;
    private Dictionary<string, string>? _custom;

    private static string CacheFile => DataPaths.UserFile("icon-cache.json");
    private static string CustomIconsFile => DataPaths.UserFile("custom-icons.json");

    public static string StripIconIndex(string? p) =>
        IndexSuffixRe.Replace(p ?? "", "").Trim().Trim('"').Trim();

    public Dictionary<string, string> LoadCustomIcons()
    {
        if (_custom != null) return _custom;
        try { _custom = JsonSerializer.Deserialize<Dictionary<string, string>>(DataPaths.ReadTextSafe(CustomIconsFile)) ?? new(); }
        catch { _custom = new(); }
        return _custom;
    }

    public void SetCustomIcon(string appPath, string? dataUrl)
    {
        var map = LoadCustomIcons();
        if (!string.IsNullOrEmpty(dataUrl)) map[appPath] = dataUrl;
        else map.Remove(appPath);
        DataPaths.WriteJsonAtomic(CustomIconsFile, map, indented: false);
    }

    public void MigrateCustomIcon(string oldPath, string newPath)
    {
        var map = LoadCustomIcons();
        if (map.Remove(oldPath, out var v))
        {
            map[newPath] = v;
            DataPaths.WriteJsonAtomic(CustomIconsFile, map, indented: false);
        }
    }

    private Dictionary<string, string> LoadDisk()
    {
        if (_disk != null) return _disk;
        try { _disk = JsonSerializer.Deserialize<Dictionary<string, string>>(DataPaths.ReadTextSafe(CacheFile)) ?? new(); }
        catch { _disk = new(); }
        return _disk;
    }

    public void FlushAndReleaseDisk()
    {
        if (_disk == null) return;
        var prefix = IconCacheVersion + "|";
        var stale = _disk.Keys.Where(k => !k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        foreach (var k in stale) { _disk.Remove(k); _diskDirty = true; }
        if (_diskDirty)
        {
            DataPaths.WriteJsonAtomic(CacheFile, _disk, indented: false);
            _diskDirty = false;
        }
        _disk = null;
    }

    public void ClearCache()
    {
        _disk = null;
        _diskDirty = false;
        try { if (File.Exists(CacheFile)) File.Delete(CacheFile); } catch { }
    }

    public string GetIconCached(string filePath, long mtimeMs)
    {
        var custom = LoadCustomIcons();
        if (custom.TryGetValue(filePath, out var ci) && !string.IsNullOrEmpty(ci)) return ci;

        var store = LoadDisk();
        var key = $"{IconCacheVersion}|{filePath}|{mtimeMs}";
        if (store.TryGetValue(key, out var hit) && !string.IsNullOrEmpty(hit)) return hit;

        var extracted = ExtractIcon(filePath);
        if (!string.IsNullOrEmpty(extracted))
        {
            store[key] = extracted;
            _diskDirty = true;
        }
        return extracted;
    }

    public string ExtractIcon(string filePath)
    {
        var sources = new List<(string path, int index)>();
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext == ".lnk")
        {
            var sc = Win32Native.ReadShortcut(filePath);
            if (sc != null)
            {
                var ip = StripIconIndex(sc.Icon);
                if (!string.IsNullOrEmpty(ip)) sources.Add((ip, sc.IconIndex));
                if (!string.IsNullOrEmpty(sc.Target))
                {
                    sources.Add((sc.Target, 0));
                    var dir = Path.GetDirectoryName(sc.Target) ?? "";
                    var b = Path.GetFileNameWithoutExtension(sc.Target);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        sources.Add((Path.Combine(dir, b + ".ico"), 0));
                        sources.Add((Path.Combine(dir, "icon.ico"), 0));
                    }
                }
                if (!string.IsNullOrEmpty(sc.WorkingDir))
                    sources.Add((Path.Combine(sc.WorkingDir, "icon.ico"), 0));
            }
        }
        else if (ext == ".url")
        {
            try
            {
                var m = UrlIconRe.Match(File.ReadAllText(filePath));
                if (m.Success)
                {
                    var p = m.Groups[1].Value.Trim().Trim('"');
                    if (File.Exists(p)) sources.Add((p, 0));
                }
            }
            catch { }
        }
        sources.Add((filePath, 0));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (src, idx) in sources)
        {
            if (string.IsNullOrEmpty(src) || !seen.Add($"{src}|{idx}") || !File.Exists(src)) continue;
            var url = IconFromSource(src, idx);
            if (!string.IsNullOrEmpty(url)) return url;
        }
        return "";
    }

    public static string BitmapToDataUrl(Bitmap bmp, int maxEdge = IconEdge)
    {
        int edge = Math.Max(bmp.Width, bmp.Height);
        if (edge <= 0) return "";
        Bitmap target = bmp;
        bool disposeTarget = false;
        if (edge > maxEdge)
        {
            double k = (double)maxEdge / edge;
            int w = Math.Max(1, (int)Math.Round(bmp.Width * k));
            int h = Math.Max(1, (int)Math.Round(bmp.Height * k));
            target = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            disposeTarget = true;
            using var g = Graphics.FromImage(target);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(bmp, 0, 0, w, h);
        }
        try
        {
            using var ms = new MemoryStream();
            target.Save(ms, ImageFormat.Png);
            return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
        }
        finally
        {
            if (disposeTarget) target.Dispose();
        }
    }

    public static string IconFromImageFile(string path, int maxEdge = IconEdge)
    {
        try
        {
            if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                using var ico = new Icon(path, 256, 256);
                using var bmp = ico.ToBitmap();
                return BitmapToDataUrl(bmp, maxEdge);
            }
            using var img = Image.FromFile(path);
            using var bmp2 = new Bitmap(img);
            return BitmapToDataUrl(bmp2, maxEdge);
        }
        catch { return ""; }
    }

    private static string IconFromSource(string target, int iconIndex)
    {
        var ext = Path.GetExtension(target);
        if (ImageExts.Contains(ext))
        {
            var direct = IconFromImageFile(target);
            if (!string.IsNullOrEmpty(direct)) return direct;
        }
        if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var sz in new[] { 256, 128, 64, 48 })
            {
                var hIcons = new IntPtr[1];
                var ids = new uint[1];
                uint count = Win32Native.PrivateExtractIconsW(target, iconIndex, sz, sz, hIcons, ids, 1, 0);
                if (count > 0 && hIcons[0] != IntPtr.Zero)
                {
                    try
                    {
                        using var ico = Icon.FromHandle(hIcons[0]);
                        using var bmp = ico.ToBitmap();
                        return BitmapToDataUrl(bmp);
                    }
                    finally { Win32Native.DestroyIcon(hIcons[0]); }
                }
            }
        }
        try
        {
            using var assoc = Icon.ExtractAssociatedIcon(target);
            if (assoc != null)
            {
                using var bmp = assoc.ToBitmap();
                return BitmapToDataUrl(bmp);
            }
        }
        catch { }
        return "";
    }
}
