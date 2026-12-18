using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockPad;

internal sealed class LibraryApp
{
    public string path { get; set; } = "";
    public string origName { get; set; } = "";
    public string name { get; set; } = "";
    public string group { get; set; } = LibraryStore.RootGroup;
    public int order { get; set; }
    public long lastUsed { get; set; }
}

internal sealed class LibraryData
{
    public int version { get; set; } = 1;
    public List<string> groups { get; set; } = new();
    public List<LibraryApp> apps { get; set; } = new();
}

internal sealed class ScanCandidate
{
    public string path { get; set; } = "";
    public string name { get; set; } = "";
    public string group { get; set; } = "";
    public bool dup { get; set; }
    public string? reason { get; set; }
    public string existingPath { get; set; } = "";
    public object? existing { get; set; }
    public bool replace { get; set; }
}

internal sealed class LibraryStore
{
    public const string RootGroup = "未分类";
    private static readonly string[] Exts = { ".lnk", ".url" };
    private static readonly Regex InvalidNameRe = new(@"[\\/:*?""<>|]", RegexOptions.Compiled);
    private static readonly Regex[] ExeSkipRe =
    {
        new(@"unins|uninstal|卸载", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"setup|install|安装", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^update|update$|upgrad|checkupdate|更新", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"crashpad|crash[-_.]?handler|crashreporter|crashrpt", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^helper$|[-_. ]helper$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^service$|[-_. ]service$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^repair|修复", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^elevate", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"vc_?redist|dxsetup|dotnet|microsoft\.net|oalinst", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^aria2c$|^ffmpeg$|^ffplay$|^curl$|^wget$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
    };
    private static readonly Regex[] DirSkipRe =
    {
        new(@"^uninstall", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^\$pluginsdir$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^\$recycle\.bin$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^redist$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^vcredist", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^directx$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^dotnet", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^windows$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^system32$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^syswow64$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^winsxs$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^temp$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^cache$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
    };

    private LibraryData? _lib;
    private List<string>? _locked;
    private Dictionary<string, string>? _passwords;

    public static string LibraryFile => DataPaths.UserFile("library.json");
    public static string LegacyDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "常用");
    private static string LockedFile => DataPaths.UserFile("locked-groups.json");
    private static string PasswordFile => DataPaths.UserFile("group-passwords.json");

    public static string BaseName(string p) => Path.GetFileNameWithoutExtension(p ?? "").Trim();

    // 保留用户当前的分类顺序，只做去重与空白过滤（不再用硬编码顺序覆盖）
    private static List<string> CleanGroups(IEnumerable<string> list) =>
        list.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();

    public LibraryData Ensure()
    {
        if (_lib != null) return _lib;
        try
        {
            var raw = DataPaths.ReadTextSafe(LibraryFile);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parsed = JsonSerializer.Deserialize<LibraryData>(raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (parsed?.apps != null)
                {
                    _lib = Normalize(parsed);
                    return _lib;
                }
            }
        }
        catch { }
        _lib = new LibraryData();
        Persist();
        return _lib;
    }

    private static LibraryData Normalize(LibraryData raw)
    {
        var apps = new List<LibraryApp>();
        foreach (var a in raw.apps ?? new List<LibraryApp>())
        {
            if (string.IsNullOrWhiteSpace(a?.path)) continue;
            var orig = BaseName(a.path);
            if (string.IsNullOrEmpty(orig)) orig = a.path;
            apps.Add(new LibraryApp
            {
                path = a.path,
                origName = string.IsNullOrWhiteSpace(a.origName) ? orig : a.origName,
                name = string.IsNullOrWhiteSpace(a.name) ? orig : a.name.Trim(),
                group = string.IsNullOrWhiteSpace(a.group) ? RootGroup : a.group,
                order = a.order,
                lastUsed = a.lastUsed > 0 ? a.lastUsed : 0,
            });
        }
        apps.Sort((a, b) => a.order.CompareTo(b.order));
        var groups = (raw.groups ?? new List<string>()).Where(g => !string.IsNullOrWhiteSpace(g)).ToList();
        foreach (var a in apps)
            if (a.group != RootGroup && !groups.Contains(a.group)) groups.Add(a.group);
        return new LibraryData { version = 1, groups = CleanGroups(groups), apps = apps };
    }

    public bool Persist() => _lib != null && DataPaths.WriteJsonAtomic(LibraryFile, _lib);
    public void Invalidate() { _lib = null; }
    public List<LibraryApp> GetApps() => Ensure().apps.ToList();
    public List<string> GetGroups() => CleanGroups(Ensure().groups);

    public void SetGroupOrder(List<string> ordered)
    {
        var lib = Ensure();
        var cur = CleanGroups(lib.groups);
        var next = new List<string>();
        foreach (var g in ordered)
            if (cur.Contains(g) && !next.Contains(g)) next.Add(g);
        foreach (var g in cur)
            if (!next.Contains(g)) next.Add(g);
        lib.groups = next;
        Persist();
    }

    public bool HasAppPath(string p) =>
        !string.IsNullOrWhiteSpace(p) && Ensure().apps.Any(a => a.path.Equals(p, StringComparison.OrdinalIgnoreCase));

    public bool HasAppName(string name) =>
        !string.IsNullOrWhiteSpace(name) && Ensure().apps.Any(a => (a.origName ?? "").Equals(name, StringComparison.OrdinalIgnoreCase));

    public bool TouchApp(string appPath)
    {
        var a = Ensure().apps.FirstOrDefault(x => x.path.Equals(appPath, StringComparison.OrdinalIgnoreCase));
        if (a == null) return false;
        a.lastUsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Persist();
        return true;
    }

    public (bool ok, string? name, string? error) AddExeApp(string exePath, string? displayName = null, string? group = null)
    {
        var lib = Ensure();
        var p = (exePath ?? "").Trim().Trim('"').Trim();
        if (string.IsNullOrEmpty(p)) return (false, null, "路径为空");
        if (!File.Exists(p)) return (false, null, "文件不存在");
        if (!p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return (false, null, "不是 exe 文件");
        if (HasAppPath(p)) return (false, null, "已经在库里了");
        var orig = string.IsNullOrWhiteSpace(displayName) ? BaseName(p) : displayName.Trim();
        if (HasAppName(orig)) return (false, null, "同名应用已在库里");
        lib.apps.Add(new LibraryApp
        {
            path = p, origName = orig, name = orig,
            group = !string.IsNullOrEmpty(group) && lib.groups.Contains(group) ? group : RootGroup,
            order = lib.apps.Count, lastUsed = 0,
        });
        Persist();
        return (true, orig, null);
    }

    public (bool ok, string? error) AddApp(string filePath, string? group = null)
    {
        var lib = Ensure();
        var p = (filePath ?? "").Trim().Trim('"').Trim();
        if (string.IsNullOrEmpty(p)) return (false, "路径为空");
        if (!File.Exists(p)) return (false, "文件不存在");
        var ext = Path.GetExtension(p).ToLowerInvariant();
        if (!Exts.Contains(ext)) return (false, "只支持 .lnk / .url");
        if (HasAppPath(p)) return (false, "已经在库里了");
        var orig = BaseName(p);
        lib.apps.Add(new LibraryApp
        {
            path = p, origName = orig, name = orig,
            group = !string.IsNullOrEmpty(group) && lib.groups.Contains(group) ? group : RootGroup,
            order = lib.apps.Count, lastUsed = 0,
        });
        Persist();
        return (true, null);
    }

    public (bool ok, string? error) RemoveApp(string appPath)
    {
        var lib = Ensure();
        int before = lib.apps.Count;
        lib.apps.RemoveAll(a => a.path.Equals(appPath, StringComparison.OrdinalIgnoreCase));
        if (lib.apps.Count == before) return (false, "库里没有这个应用");
        for (int i = 0; i < lib.apps.Count; i++) lib.apps[i].order = i;
        Persist();
        return (true, null);
    }

    public int RemoveApps(IEnumerable<string> appPaths)
    {
        var set = new HashSet<string>(appPaths ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        if (set.Count == 0) return 0;
        var lib = Ensure();
        int removed = lib.apps.RemoveAll(a => set.Contains(a.path));
        if (removed > 0)
        {
            for (int i = 0; i < lib.apps.Count; i++) lib.apps[i].order = i;
            Persist();
        }
        return removed;
    }

    public (bool ok, string? error) UpdateAppPath(string appPath, string newPath)
    {
        var lib = Ensure();
        var target = (newPath ?? "").Trim().Trim('"').Trim();
        if (string.IsNullOrEmpty(target)) return (false, "路径不能为空");
        if (!File.Exists(target)) return (false, "新路径不存在：" + target);
        var a = lib.apps.FirstOrDefault(x => x.path.Equals(appPath, StringComparison.OrdinalIgnoreCase));
        if (a == null) return (false, "库里没有这个应用");
        if (lib.apps.Any(x => x != a && x.path.Equals(target, StringComparison.OrdinalIgnoreCase)))
            return (false, "库里已经有这个路径了");
        a.path = target;
        Persist();
        return (true, null);
    }

    public (bool ok, string? name, string? error) Rename(string appPath, string newName)
    {
        var a = Ensure().apps.FirstOrDefault(x => x.path.Equals(appPath, StringComparison.OrdinalIgnoreCase));
        if (a == null) return (false, null, "库里没有这个应用");
        var t = (newName ?? "").Trim();
        a.name = string.IsNullOrEmpty(t) ? a.origName : t;
        Persist();
        return (true, a.name, null);
    }

    // 仅在子集原本占据的槽位内重排，避免分类/搜索视图下拖拽把子集整体顶到「全部」最前
    public void SetOrder(List<string> paths)
    {
        var lib = Ensure();
        var ordered = new List<LibraryApp>();
        var byPath = new Dictionary<string, LibraryApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in lib.apps) byPath.TryAdd(a.path, a);

        var subsetSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            if (byPath.TryGetValue(p, out var hit) && subsetSet.Add(hit.path))
                ordered.Add(hit);
        }
        if (ordered.Count <= 1) return;

        var slots = new List<int>(ordered.Count);
        for (int i = 0; i < lib.apps.Count; i++)
            if (subsetSet.Contains(lib.apps[i].path)) slots.Add(i);

        for (int i = 0; i < slots.Count && i < ordered.Count; i++)
            lib.apps[slots[i]] = ordered[i];

        for (int i = 0; i < lib.apps.Count; i++) lib.apps[i].order = i;
        Persist();
    }

    public (bool ok, string? group, string? error) CreateGroup(string name)
    {
        var safe = InvalidNameRe.Replace((name ?? "").Trim(), "");
        if (string.IsNullOrEmpty(safe)) return (false, null, "名字不能为空");
        if (safe == RootGroup) return (false, null, "这个名字被保留了");
        var lib = Ensure();
        if (lib.groups.Contains(safe)) return (false, null, "同名分类已存在");
        lib.groups.Add(safe);
        lib.groups = CleanGroups(lib.groups);
        Persist();
        return (true, safe, null);
    }

    public (bool ok, string? group, string? error) SetGroup(string appPath, string group)
    {
        var lib = Ensure();
        var a = lib.apps.FirstOrDefault(x => x.path.Equals(appPath, StringComparison.OrdinalIgnoreCase));
        if (a == null) return (false, null, "库里没有这个应用");
        var target = string.IsNullOrWhiteSpace(group) ? RootGroup : group.Trim();
        if (target != RootGroup && !lib.groups.Contains(target)) return (false, null, "目标分类不存在");
        a.group = target;
        Persist();
        return (true, target, null);
    }

    public int SetGroupBatch(IEnumerable<string> appPaths, string group)
    {
        var set = new HashSet<string>(appPaths ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        if (set.Count == 0) return 0;
        var lib = Ensure();
        var target = string.IsNullOrWhiteSpace(group) ? RootGroup : group.Trim();
        if (target != RootGroup && !lib.groups.Contains(target)) return 0;
        int moved = 0;
        foreach (var a in lib.apps)
        {
            if (set.Contains(a.path) && a.group != target) { a.group = target; moved++; }
        }
        if (moved > 0) Persist();
        return moved;
    }

    public (bool ok, int moved, string? error) RemoveGroup(string name)
    {
        var lib = Ensure();
        if (!lib.groups.Remove(name)) return (false, 0, "分类不存在");
        int moved = 0;
        foreach (var a in lib.apps)
            if (a.group == name) { a.group = RootGroup; moved++; }
        Persist();
        ClearGroupMeta(name);
        return (true, moved, null);
    }

    public (bool ok, string? group, int moved, string? error) RenameGroup(string oldName, string newName)
    {
        var lib = Ensure();
        var from = (oldName ?? "").Trim();
        var to = InvalidNameRe.Replace((newName ?? "").Trim(), "");
        if (string.IsNullOrEmpty(from)) return (false, null, 0, "分类为空");
        if (string.IsNullOrEmpty(to)) return (false, null, 0, "名字不能为空");
        if (from == to) return (true, to, 0, null);
        if (to == RootGroup) return (false, null, 0, "这个名字被保留了");
        int idx = lib.groups.IndexOf(from);
        if (idx < 0) return (false, null, 0, "分类不存在");
        if (lib.groups.Contains(to)) return (false, null, 0, "同名分类已存在");
        lib.groups[idx] = to;
        lib.groups = CleanGroups(lib.groups);
        int moved = 0;
        foreach (var a in lib.apps) if (a.group == from) { a.group = to; moved++; }
        Persist();

        var locked = LoadLocked();
        int li = locked.IndexOf(from);
        if (li >= 0) { locked[li] = to; DataPaths.WriteJsonAtomic(LockedFile, locked); }
        var pw = LoadPasswords();
        if (pw.Remove(from, out var hash)) { pw[to] = hash; DataPaths.WriteJsonAtomic(PasswordFile, pw); }
        return (true, to, moved, null);
    }

    // ---- 锁与密码 ----
    private List<string> LoadLocked()
    {
        if (_locked != null) return _locked;
        try { _locked = JsonSerializer.Deserialize<List<string>>(DataPaths.ReadTextSafe(LockedFile)) ?? new(); }
        catch { _locked = new(); }
        return _locked;
    }

    public List<string> GetLockedGroups() => LoadLocked().ToList();

    public List<string> SetGroupLocked(string group, bool locked)
    {
        var list = LoadLocked();
        if (locked && !list.Contains(group)) list.Add(group);
        if (!locked) list.Remove(group);
        DataPaths.WriteJsonAtomic(LockedFile, list);
        return list.ToList();
    }

    private Dictionary<string, string> LoadPasswords()
    {
        if (_passwords != null) return _passwords;
        try { _passwords = JsonSerializer.Deserialize<Dictionary<string, string>>(DataPaths.ReadTextSafe(PasswordFile)) ?? new(); }
        catch { _passwords = new(); }
        return _passwords;
    }

    private static string HashPass(string plain)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("dockpad::" + (plain ?? "")));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public (bool ok, bool hasPassword, string? error) SetGroupPassword(string group, string? plain)
    {
        var name = (group ?? "").Trim();
        if (string.IsNullOrEmpty(name)) return (false, false, "分类为空");
        var map = LoadPasswords();
        if (!string.IsNullOrEmpty(plain)) map[name] = HashPass(plain);
        else map.Remove(name);
        DataPaths.WriteJsonAtomic(PasswordFile, map);
        return (true, !string.IsNullOrEmpty(plain), null);
    }

    public List<string> GetPasswordGroups() => LoadPasswords().Keys.ToList();

    public bool VerifyGroupPassword(string group, string? plain)
    {
        var map = LoadPasswords();
        return !map.TryGetValue(group, out var h) || HashPass(plain ?? "") == h;
    }

    private void ClearGroupMeta(string name)
    {
        var locked = LoadLocked();
        if (locked.Remove(name)) DataPaths.WriteJsonAtomic(LockedFile, locked);
        var pw = LoadPasswords();
        if (pw.Remove(name)) DataPaths.WriteJsonAtomic(PasswordFile, pw);
    }

    // ---- 扫描 & 导入 ----
    private static void ScanShortcutDir(string dir, string baseDir, List<(string path, string group)> outList, int depth)
    {
        if (depth > 6) return;
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                var n = Path.GetFileName(d);
                if (n.StartsWith('.')) continue;
                ScanShortcutDir(d, baseDir, outList, depth + 1);
            }
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var n = Path.GetFileName(f);
                if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || n.StartsWith('.')) continue;
                var ext = Path.GetExtension(n).ToLowerInvariant();
                if (!Exts.Contains(ext)) continue;
                var rel = Path.GetRelativePath(baseDir, dir);
                var group = rel == "." ? RootGroup : rel.Split(Path.DirectorySeparatorChar)[0];
                outList.Add((f, group));
            }
        }
        catch { }
    }

    public (List<ScanCandidate> fresh, List<ScanCandidate> conflicts) ClassifyScan(List<(string path, string group)> files, string? forceGroup)
    {
        var lib = Ensure();
        var byPath = new Dictionary<string, LibraryApp>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, LibraryApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in lib.apps)
        {
            byPath[a.path] = a;
            if (!string.IsNullOrEmpty(a.origName) && !byName.ContainsKey(a.origName)) byName[a.origName] = a;
        }
        var fresh = new List<ScanCandidate>();
        var conflicts = new List<ScanCandidate>();
        var plannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plannedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (fp, fg) in files)
        {
            var orig = BaseName(fp);
            if (string.IsNullOrEmpty(orig)) continue;
            var grp = string.IsNullOrEmpty(forceGroup) ? (string.IsNullOrEmpty(fg) ? RootGroup : fg) : forceGroup;
            if (byPath.TryGetValue(fp, out var hp))
            {
                conflicts.Add(new ScanCandidate
                {
                    path = fp, name = orig, group = grp, dup = true, reason = "path", existingPath = hp.path,
                    existing = new { path = hp.path, name = hp.name, group = hp.group }
                });
                continue;
            }
            if (byName.TryGetValue(orig, out var hn))
            {
                conflicts.Add(new ScanCandidate
                {
                    path = fp, name = orig, group = grp, dup = true, reason = "name", existingPath = hn.path,
                    existing = new { path = hn.path, name = hn.name, group = hn.group }
                });
                continue;
            }
            if (!plannedPaths.Add(fp) || !plannedNames.Add(orig)) continue;
            fresh.Add(new ScanCandidate { path = fp, name = orig, group = grp });
        }
        return (fresh, conflicts);
    }

    public (bool ok, List<ScanCandidate> files, List<ScanCandidate> conflicts, string? error) PlanImportFolder(string dir)
    {
        if (!Directory.Exists(dir)) return (false, new(), new(), "文件夹不存在");
        var raw = new List<(string, string)>();
        ScanShortcutDir(dir, dir, raw, 0);
        var (f, c) = ClassifyScan(raw, null);
        return (true, f, c, null);
    }

    public (bool ok, string group, List<ScanCandidate> files, List<ScanCandidate> conflicts, string? error) PlanFolderAsGroup(string dir)
    {
        if (!Directory.Exists(dir)) return (false, "", new(), new(), "文件夹不存在");
        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Trim();
        if (string.IsNullOrEmpty(name) || name == RootGroup) return (false, "", new(), new(), "文件夹名不可用");
        var raw = new List<(string, string)>();
        ScanShortcutDir(dir, dir, raw, 0);
        var (f, c) = ClassifyScan(raw, name);
        return (true, name, f, c, null);
    }

    public (bool ok, string? oldPath) ReplaceExisting(string newPath, string origName, string? group, string? existingPath)
    {
        var lib = Ensure();
        LibraryApp? hit = null;
        if (!string.IsNullOrEmpty(existingPath))
            hit = lib.apps.FirstOrDefault(a => a.path.Equals(existingPath, StringComparison.OrdinalIgnoreCase));
        if (hit == null && !string.IsNullOrEmpty(newPath))
            hit = lib.apps.FirstOrDefault(a => a.path.Equals(newPath, StringComparison.OrdinalIgnoreCase));
        if (hit == null && !string.IsNullOrEmpty(origName))
            hit = lib.apps.FirstOrDefault(a => (a.origName ?? "").Equals(origName, StringComparison.OrdinalIgnoreCase));
        if (hit == null) return (false, null);

        var oldPath = hit.path;
        hit.path = newPath;
        if (hit.name == hit.origName) hit.name = origName;
        hit.origName = origName;
        if (!string.IsNullOrEmpty(group) && group != RootGroup)
        {
            if (!lib.groups.Contains(group)) lib.groups.Add(group);
            hit.group = group;
        }
        return (true, oldPath);
    }

    public (int added, int replaced, List<(string oldPath, string newPath)> migrated) ImportPicked(List<ScanCandidate> list)
    {
        var lib = Ensure();
        int added = 0, replaced = 0;
        var migrated = new List<(string, string)>();
        foreach (var f in list)
        {
            if (string.IsNullOrEmpty(f.path)) continue;
            var orig = string.IsNullOrEmpty(f.name) ? BaseName(f.path) : f.name;
            if (string.IsNullOrEmpty(orig)) continue;
            if (f.replace)
            {
                var r = ReplaceExisting(f.path, orig, f.group, f.existingPath);
                if (r.ok) { replaced++; if (r.oldPath != null) migrated.Add((r.oldPath, f.path)); }
                continue;
            }
            if (HasAppPath(f.path)) continue;
            var grp = string.IsNullOrEmpty(f.group) ? RootGroup : f.group;
            if (grp != RootGroup && !lib.groups.Contains(grp)) lib.groups.Add(grp);
            lib.apps.Add(new LibraryApp { path = f.path, origName = orig, name = orig, group = grp, order = lib.apps.Count });
            added++;
        }
        if (added > 0 || replaced > 0) { lib.groups = CleanGroups(lib.groups); Persist(); }
        return (added, replaced, migrated);
    }

    public (bool ok, string group, bool isNewGroup, int added, int replaced, int skipped, List<(string, string)> migrated)
        AddFolderAsGroup(string dir, HashSet<string>? only, HashSet<string>? replaces)
    {
        var migrated = new List<(string, string)>();
        if (!Directory.Exists(dir)) return (false, "", false, 0, 0, 0, migrated);
        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Trim();
        if (string.IsNullOrEmpty(name) || name == RootGroup) return (false, "", false, 0, 0, 0, migrated);

        var lib = Ensure();
        bool isNew = !lib.groups.Contains(name);
        if (isNew) { lib.groups.Add(name); lib.groups = CleanGroups(lib.groups); }

        var raw = new List<(string path, string group)>();
        ScanShortcutDir(dir, dir, raw, 0);
        bool filtered = only != null || replaces != null;
        int added = 0, replaced = 0, skipped = 0;

        foreach (var (fp, _) in raw)
        {
            var orig = BaseName(fp);
            if (string.IsNullOrEmpty(orig)) { skipped++; continue; }
            if (replaces != null && replaces.Contains(fp))
            {
                var old = lib.apps.FirstOrDefault(a => (a.origName ?? "").Equals(orig, StringComparison.OrdinalIgnoreCase))
                          ?? lib.apps.FirstOrDefault(a => a.path.Equals(fp, StringComparison.OrdinalIgnoreCase));
                var r = ReplaceExisting(fp, orig, name, old?.path);
                if (r.ok) { replaced++; if (r.oldPath != null) migrated.Add((r.oldPath, fp)); }
                else skipped++;
                continue;
            }
            if (filtered && (only == null || !only.Contains(fp))) continue;
            if (HasAppPath(fp) || HasAppName(orig)) { skipped++; continue; }
            lib.apps.Add(new LibraryApp { path = fp, origName = orig, name = orig, group = name, order = lib.apps.Count });
            added++;
        }
        Persist();
        return (true, name, isNew, added, replaced, skipped, migrated);
    }

    // ---- 扫描目录中的主程序 .exe ----
    private record ExeEntry(string Path, string Name, long Size, int Depth);

    private static void WalkForExe(string dir, List<ExeEntry> outList, int depth)
    {
        if (depth > 8) return;
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                var n = Path.GetFileName(d);
                if (n.StartsWith('.') || DirSkipRe.Any(r => r.IsMatch(n))) continue;
                WalkForExe(d, outList, depth + 1);
            }
            foreach (var f in Directory.EnumerateFiles(dir, "*.exe"))
            {
                var b = Path.GetFileNameWithoutExtension(f);
                if (ExeSkipRe.Any(r => r.IsMatch(b))) continue;
                var len = new FileInfo(f).Length;
                if (len < 16 * 1024) continue;
                outList.Add(new ExeEntry(f, b, len, depth));
            }
        }
        catch { }
    }

    private static string NormName(string s) =>
        Regex.Replace(Regex.Replace((s ?? "").ToLowerInvariant(), @"[\s._\-]+", ""), @"v?\d+(\.\d+)*", "");

    private static ExeEntry? PickMain(List<ExeEntry> list, string dirName)
    {
        var dn = NormName(dirName);
        ExeEntry? best = null;
        double bestScore = double.NegativeInfinity;
        foreach (var e in list)
        {
            var bn = NormName(e.Name);
            double score = 0;
            if (!string.IsNullOrEmpty(dn) && bn == dn) score += 120;
            else if (!string.IsNullOrEmpty(dn) && !string.IsNullOrEmpty(bn) && (bn.Contains(dn) || dn.Contains(bn))) score += 60;
            score += Math.Min(40, Math.Log10(Math.Max(1, e.Size / 1024.0)) * 12);
            score -= e.Depth * 6;
            if (score > bestScore) { bestScore = score; best = e; }
        }
        return best;
    }

    public (bool ok, List<ScanCandidate> picked, List<ScanCandidate> conflicts, int scanned, string? error) PlanAppsFromFolder(string dir)
    {
        if (!Directory.Exists(dir)) return (false, new(), new(), 0, "文件夹不存在");
        var all = new List<ExeEntry>();
        WalkForExe(dir, all, 0);
        var groups = new Dictionary<string, List<ExeEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in all)
        {
            var rel = Path.GetRelativePath(dir, e.Path);
            var parts = rel.Split(Path.DirectorySeparatorChar);
            var key = parts.Length > 1 ? parts[0] : "__root__";
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new();
            list.Add(e);
        }
        var chosen = new List<ExeEntry>();
        var rootName = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        foreach (var kv in groups)
        {
            var one = PickMain(kv.Value, kv.Key == "__root__" ? rootName : kv.Key);
            if (one != null) chosen.Add(one);
        }
        var raw = chosen.Select(x => (x.Path, "__root__")).ToList();
        var (fresh, conflicts) = ClassifyScan(raw, "__root__");
        return (true, fresh, conflicts, all.Count, null);
    }

    public (int added, int replaced, int duplicate, List<(string, string)> migrated) AddPickedApps(List<ScanCandidate> list)
    {
        var lib = Ensure();
        int added = 0, replaced = 0, dup = 0;
        var migrated = new List<(string, string)>();
        foreach (var e in list)
        {
            if (string.IsNullOrEmpty(e.path)) continue;
            if (e.replace)
            {
                var r = ReplaceExisting(e.path, e.name, null, e.existingPath);
                if (r.ok) { replaced++; if (r.oldPath != null) migrated.Add((r.oldPath, e.path)); }
                else dup++;
                continue;
            }
            if (HasAppPath(e.path) || HasAppName(e.name)) { dup++; continue; }
            lib.apps.Add(new LibraryApp
            {
                path = e.path, origName = e.name, name = e.name,
                group = RootGroup, order = lib.apps.Count, lastUsed = 0,
            });
            added++;
        }
        if (added > 0 || replaced > 0) Persist();
        return (added, replaced, dup, migrated);
    }
}
