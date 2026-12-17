using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockPad;

internal sealed class IconExtractor
{
    private const int IconCacheVersion = 6;
    private const int IconEdge = 192;
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
        { ".ico", ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
    private static readonly Regex UrlIconRe = new(@"^\s*IconFile\s*=\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex IndexSuffixRe = new(@",\s*-?\d+\s*$", RegexOptions.Compiled);

    private Dictionary<string, string>? _custom;

    public static string IconsDir => Path.Combine(DataPaths.UserDataDir, "icons");
    private static string CustomIconsFile => DataPaths.UserFile("custom-icons.json");
    private static string LegacyCacheFile => DataPaths.UserFile("icon-cache.json");

    public static string StripIconIndex(string? p) =>
        IndexSuffixRe.Replace(p ?? "", "").Trim().Trim('"').Trim();

    private static string HashKey(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes, 0, 10).ToLowerInvariant();
    }

    public Dictionary<string, string> LoadCustomIcons()
    {
        if (_custom != null) return _custom;
        try { _custom = JsonSerializer.Deserialize<Dictionary<string, string>>(DataPaths.ReadTextSafe(CustomIconsFile)) ?? new(); }
        catch { _custom = new(); }
        return _custom;
    }

    public void SetCustomIcon(string appPath, string? url)
    {
        var map = LoadCustomIcons();
        if (!string.IsNullOrEmpty(url)) map[appPath] = url;
        else map.Remove(appPath);
        DataPaths.WriteJsonAtomic(CustomIconsFile, map, indented: false);
    }

    public string SaveCustomIconFromFile(string appPath, string imagePath)
    {
        Directory.CreateDirectory(IconsDir);
        var fileName = $"custom-{HashKey(appPath + "|" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())}.png";
        var full = Path.Combine(IconsDir, fileName);
        if (!SaveImageFileAsPng(imagePath, full, 256)) return "";
        var url = "https://icons.dockpad/" + fileName;
        SetCustomIcon(appPath, url);
        return url;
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

    public void FlushAndReleaseDisk()
    {
        // 图标已按独立 PNG 文件落盘，主进程不再常驻大字典
    }

    public void ClearCache()
    {
        try
        {
            if (Directory.Exists(IconsDir))
            {
                foreach (var f in Directory.EnumerateFiles(IconsDir, "*.png"))
                {
                    if (Path.GetFileName(f).StartsWith("custom-", StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(f); } catch { }
                }
            }
            if (File.Exists(LegacyCacheFile)) File.Delete(LegacyCacheFile);
        }
        catch { }
    }

    public string GetIconCached(string filePath, long mtimeMs)
    {
        var custom = LoadCustomIcons();
        if (custom.TryGetValue(filePath, out var ci) && !string.IsNullOrEmpty(ci)) return ci;

        Directory.CreateDirectory(IconsDir);
        var fileName = $"{HashKey($"{IconCacheVersion}|{filePath.ToLowerInvariant()}|{mtimeMs}")}.png";
        var full = Path.Combine(IconsDir, fileName);
        if (File.Exists(full)) return "https://icons.dockpad/" + fileName;

        if (ExtractIconToPng(filePath, full)) return "https://icons.dockpad/" + fileName;
        return "";
    }

    public string ExtractIcon(string filePath)
    {
        long mtime = 0;
        try { mtime = new DateTimeOffset(File.GetLastWriteTimeUtc(filePath)).ToUnixTimeMilliseconds(); } catch { }
        return GetIconCached(filePath, mtime);
    }

    private static bool ExtractIconToPng(string filePath, string destPng)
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
            if (SaveSourceToPng(src, idx, destPng)) return true;
        }
        return false;
    }

    public static bool SaveBitmapAsPng(Bitmap bmp, string destPng, int maxEdge = IconEdge)
    {
        int edge = Math.Max(bmp.Width, bmp.Height);
        if (edge <= 0) return false;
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
            var tmp = destPng + ".tmp";
            target.Save(tmp, ImageFormat.Png);
            File.Move(tmp, destPng, true);
            return true;
        }
        catch { return false; }
        finally { if (disposeTarget) target.Dispose(); }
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
        finally { if (disposeTarget) target.Dispose(); }
    }

    private static bool SaveImageFileAsPng(string path, string destPng, int maxEdge = IconEdge)
    {
        try
        {
            if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                using var ico = new Icon(path, 256, 256);
                using var bmp = ico.ToBitmap();
                return SaveBitmapAsPng(bmp, destPng, maxEdge);
            }
            using var img = Image.FromFile(path);
            using var bmp2 = new Bitmap(img);
            return SaveBitmapAsPng(bmp2, destPng, maxEdge);
        }
        catch { return false; }
    }

    private static bool SaveSourceToPng(string target, int iconIndex, string destPng)
    {
        var ext = Path.GetExtension(target);
        if (ImageExts.Contains(ext) && SaveImageFileAsPng(target, destPng)) return true;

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
                        return SaveBitmapAsPng(bmp, destPng);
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
                return SaveBitmapAsPng(bmp, destPng);
            }
        }
        catch { }
        return false;
    }
}
