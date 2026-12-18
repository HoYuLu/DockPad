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
    private const int IconEdge = 128;
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
        { ".ico", ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
    private static readonly Regex UrlIconRe = new(@"^\s*IconFile\s*=\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex UrlIconIdxRe = new(@"^\s*IconIndex\s*=\s*(-?\d+)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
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
        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(DataPaths.ReadTextSafe(CustomIconsFile));
            _custom = raw != null
                ? new Dictionary<string, string>(raw, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch { _custom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
        return _custom;
    }

    public void SetCustomIcon(string appPath, string? iconRef)
    {
        var map = LoadCustomIcons();
        if (!string.IsNullOrEmpty(iconRef)) map[appPath] = iconRef;
        else map.Remove(appPath);
        DataPaths.WriteJsonAtomic(CustomIconsFile, map, indented: false);
    }

    public string SaveCustomIconFromFile(string appPath, string imagePath)
    {
        Directory.CreateDirectory(IconsDir);
        var fileName = $"custom-{HashKey(appPath + "|" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())}.png";
        var full = Path.Combine(IconsDir, fileName);
        if (!SaveImageFileAsPng(imagePath, full, 192)) return "";
        SetCustomIcon(appPath, full);
        return full;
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
        if (custom.TryGetValue(filePath, out var ci) && !string.IsNullOrEmpty(ci))
        {
            bool isRemoteOrData = ci.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                                  || ci.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
            if (isRemoteOrData || File.Exists(ci)) return ci;
        }

        Directory.CreateDirectory(IconsDir);
        var fileName = $"{HashKey($"{IconCacheVersion}|{filePath.ToLowerInvariant()}|{mtimeMs}")}.png";
        var full = Path.Combine(IconsDir, fileName);
        if (File.Exists(full)) return full;

        return ExtractIconToPng(filePath, full) ? full : "";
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
                var txt = File.ReadAllText(filePath);
                var m = UrlIconRe.Match(txt);
                if (m.Success)
                {
                    var p = m.Groups[1].Value.Trim().Trim('"');
                    int idx = 0;
                    var im = UrlIconIdxRe.Match(txt);
                    if (im.Success) int.TryParse(im.Groups[1].Value, out idx);
                    if (File.Exists(p)) sources.Add((p, idx));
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

    private static bool SaveBitmapAsPng(Bitmap bmp, string destPng, int maxEdge = IconEdge)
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
        var tmp = destPng + ".tmp";
        try
        {
            target.Save(tmp, ImageFormat.Png);
            File.Move(tmp, destPng, true);
            return true;
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            return false;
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
        catch
        {
            // GDI+ 不支持 .webp 等格式，降级用 WPF/WIC 解码再转存 PNG
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(fs,
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var frame = dec.Frames.OrderByDescending(f => f.PixelWidth * f.PixelHeight).First();
                System.Windows.Media.Imaging.BitmapSource src = frame;
                int edge = Math.Max(frame.PixelWidth, frame.PixelHeight);
                if (edge > maxEdge && edge > 0)
                {
                    double k = (double)maxEdge / edge;
                    src = new System.Windows.Media.Imaging.TransformedBitmap(frame, new System.Windows.Media.ScaleTransform(k, k));
                }
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(src));
                var tmp = destPng + ".tmp";
                using (var outFs = File.Create(tmp)) enc.Save(outFs);
                File.Move(tmp, destPng, true);
                return true;
            }
            catch { return false; }
        }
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
