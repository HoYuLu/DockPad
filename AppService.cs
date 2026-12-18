using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace DockPad;

internal sealed class AppItemDto
{
    public string name { get; set; } = "";
    public string origName { get; set; } = "";
    public string path { get; set; } = "";
    public string icon { get; set; } = "";
    public string group { get; set; } = "";
    public bool missing { get; set; }
    public long lastUsed { get; set; }
    public string? SearchKey { get; set; }
}

internal sealed class PinnedItemDto
{
    public string name { get; set; } = "";
    public string path { get; set; } = "";
    public string icon { get; set; } = "";
    public string proc { get; set; } = "";
}

internal sealed class AppService
{
    public readonly LibraryStore Library = new();
    public readonly IconExtractor Icons = new();

    private List<AppItemDto>? _appsCache;
    private List<string>? _dockItems;
    private bool _dockItemsLoaded;
    private List<string>? _dockOrder;
    private readonly Dictionary<string, (BitmapSource? img, long ts)> _thumbCache = new(StringComparer.OrdinalIgnoreCase);

    private static string DockItemsFile => DataPaths.UserFile("dock-items.json");
    private static string DockOrderFile => DataPaths.UserFile("dock-order.json");

    public void InvalidateCache() => _appsCache = null;

    public void InvalidateAll()
    {
        _appsCache = null;
        Library.Invalidate();
        Icons.ClearCache();
        UiHelpers.ClearIconCache();
        lock (_thumbCache) _thumbCache.Clear();
    }

    public BitmapSource? WindowThumbFor(string appPath)
    {
        var proc = ExeOf(appPath);
        if (string.IsNullOrEmpty(proc)) return null;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_thumbCache)
        {
            if (_thumbCache.TryGetValue(proc, out var hit) && now - hit.ts < 1500) return hit.img;
        }
        var img = Win32Native.CaptureWindowBitmapSource(proc, 400, 240);
        lock (_thumbCache)
        {
            if (_thumbCache.Count >= 8)
            {
                var oldest = _thumbCache.OrderBy(kv => kv.Value.ts).First().Key;
                _thumbCache.Remove(oldest);
            }
            _thumbCache[proc] = (img, now);
        }
        return img;
    }

    public List<string>? LoadDockItems()
    {
        if (_dockItemsLoaded) return _dockItems;
        _dockItemsLoaded = true;
        try { _dockItems = JsonSerializer.Deserialize<List<string>>(DataPaths.ReadTextSafe(DockItemsFile)); }
        catch { _dockItems = null; }
        return _dockItems;
    }

    public void SaveDockItems(List<string>? paths)
    {
        _dockItems = paths?.ToList();
        _dockItemsLoaded = true;
        if (_dockItems != null) DataPaths.WriteJsonAtomic(DockItemsFile, _dockItems);
        else try { if (File.Exists(DockItemsFile)) File.Delete(DockItemsFile); } catch { }
        InvalidateCache();
    }

    public List<string> LoadDockOrder()
    {
        if (_dockOrder != null) return _dockOrder;
        try { _dockOrder = JsonSerializer.Deserialize<List<string>>(DataPaths.ReadTextSafe(DockOrderFile)) ?? new(); }
        catch { _dockOrder = new(); }
        return _dockOrder;
    }

    public void SaveDockOrder(List<string> paths)
    {
        _dockOrder = paths.ToList();
        DataPaths.WriteJsonAtomic(DockOrderFile, _dockOrder);
        InvalidateCache();
    }

    public void MigratePath(string oldPath, string newPath)
    {
        if (string.IsNullOrEmpty(oldPath) || string.IsNullOrEmpty(newPath) || oldPath.Equals(newPath, StringComparison.OrdinalIgnoreCase)) return;
        Icons.MigrateCustomIcon(oldPath, newPath);
        var items = LoadDockItems();
        if (items != null && items.Any(p => p.Equals(oldPath, StringComparison.OrdinalIgnoreCase)))
            SaveDockItems(items.Select(p => p.Equals(oldPath, StringComparison.OrdinalIgnoreCase) ? newPath : p).ToList());
        var order = LoadDockOrder();
        if (order.Any(p => p.Equals(oldPath, StringComparison.OrdinalIgnoreCase)))
            SaveDockOrder(order.Select(p => p.Equals(oldPath, StringComparison.OrdinalIgnoreCase) ? newPath : p).ToList());
    }

    public static string ExeOf(string shortcutPath)
    {
        string target = shortcutPath;
        if (shortcutPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var sc = Win32Native.ReadShortcut(shortcutPath);
            if (sc != null)
            {
                var targetExe = sc.Target;
                var targetBase = Path.GetFileNameWithoutExtension(targetExe ?? "").ToLowerInvariant();
                var iconExe = IconExtractor.StripIconIndex(sc.Icon);
                // 优先采用快捷方式真正的 Target（排除 Squirrel Update.exe 等引导壳），否则退回 IconFile
                if (!string.IsNullOrEmpty(targetExe) && targetExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    && targetBase != "update" && targetBase != "cmd" && targetBase != "wscript")
                    target = targetExe;
                else if (!string.IsNullOrEmpty(iconExe) && iconExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    target = iconExe;
                else if (!string.IsNullOrEmpty(targetExe))
                    target = targetExe;
            }
        }
        return Path.GetFileNameWithoutExtension(target).ToLowerInvariant();
    }

    public List<AppItemDto> BuildApps()
    {
        if (_appsCache != null) return _appsCache;
        var items = Library.GetApps();
        var list = new List<AppItemDto>(items.Count);
        foreach (var item in items)
        {
            bool exists = File.Exists(item.path);
            long mtime = 0;
            if (exists)
            {
                try { mtime = new DateTimeOffset(File.GetLastWriteTimeUtc(item.path)).ToUnixTimeMilliseconds(); }
                catch { }
            }
            string icon = exists ? Icons.GetIconCached(item.path, mtime) : "";
            list.Add(new AppItemDto
            {
                name = item.name,
                origName = item.origName,
                path = item.path,
                icon = icon,
                group = item.group,
                missing = !exists,
                lastUsed = item.lastUsed,
            });
        }
        _appsCache = list;
        return list;
    }

    public List<PinnedItemDto> BuildPinned()
    {
        // 只给固定在 Dock 上的那几个条目提取图标，启动时不提前扫描整个应用库
        var libApps = Library.GetApps();
        var custom = LoadDockItems();
        var result = new List<PinnedItemDto>();

        string IconFor(string p)
        {
            if (!File.Exists(p)) return "";
            long mt = 0;
            try { mt = new DateTimeOffset(File.GetLastWriteTimeUtc(p)).ToUnixTimeMilliseconds(); } catch { }
            return Icons.GetIconCached(p, mt);
        }

        if (custom != null)
        {
            foreach (var p in custom)
            {
                var hit = libApps.FirstOrDefault(a => a.path.Equals(p, StringComparison.OrdinalIgnoreCase));
                if (hit != null)
                {
                    result.Add(new PinnedItemDto { name = hit.name, path = hit.path, icon = IconFor(hit.path), proc = ExeOf(hit.path) });
                }
                else if (File.Exists(p))
                {
                    result.Add(new PinnedItemDto
                    {
                        name = Path.GetFileNameWithoutExtension(p),
                        path = p,
                        icon = IconFor(p),
                        proc = ExeOf(p),
                    });
                }
            }
        }
        else
        {
            var defaults = new (string label, Regex re, string? fallback)[]
            {
                ("QQ", new Regex("^qq$", RegexOptions.IgnoreCase), null),
                ("微信", new Regex("微信|wechat", RegexOptions.IgnoreCase), null),
                ("Edge", new Regex("edge", RegexOptions.IgnoreCase), @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"),
                ("WeGame", new Regex("wegame", RegexOptions.IgnoreCase), null),
            };
            foreach (var (label, re, fb) in defaults)
            {
                var hit = libApps.FirstOrDefault(a => re.IsMatch(a.origName));
                if (hit != null)
                    result.Add(new PinnedItemDto { name = hit.name, path = hit.path, icon = IconFor(hit.path), proc = ExeOf(hit.path) });
                else if (fb != null && File.Exists(fb))
                    result.Add(new PinnedItemDto { name = label, path = fb, icon = IconFor(fb), proc = ExeOf(fb) });
            }
        }

        var order = LoadDockOrder();
        if (order.Count > 0)
        {
            result.Sort((a, b) =>
            {
                int ia = order.FindIndex(p => p.Equals(a.path, StringComparison.OrdinalIgnoreCase));
                int ib = order.FindIndex(p => p.Equals(b.path, StringComparison.OrdinalIgnoreCase));
                if (ia < 0 && ib < 0) return 0;
                if (ia < 0) return 1;
                if (ib < 0) return -1;
                return ia.CompareTo(ib);
            });
        }
        return result;
    }

    public List<string> GetDockPaths() => BuildPinned().Select(x => x.path).ToList();

    public List<string> AddToDock(string appPath)
    {
        var list = LoadDockItems()?.ToList() ?? GetDockPaths();
        if (!string.IsNullOrEmpty(appPath) && !list.Any(p => p.Equals(appPath, StringComparison.OrdinalIgnoreCase))) list.Add(appPath);
        SaveDockItems(list);
        return list;
    }

    public List<string> RemoveFromDock(string appPath)
    {
        var list = LoadDockItems()?.ToList() ?? GetDockPaths();
        list.RemoveAll(p => p.Equals(appPath, StringComparison.OrdinalIgnoreCase));
        SaveDockItems(list);
        return list;
    }

    public bool TouchApp(string appPath)
    {
        bool ok = Library.TouchApp(appPath);
        if (ok && _appsCache != null)
        {
            var hit = _appsCache.FirstOrDefault(a => a.path.Equals(appPath, StringComparison.OrdinalIgnoreCase));
            if (hit != null) hit.lastUsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
        return ok;
    }
}
