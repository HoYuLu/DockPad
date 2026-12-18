using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace DockPad;

internal static class Win32Native
{
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_TOPMOST = 0x00000008;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_LAYERED = 0x00080000;

    public const int WM_NCLBUTTONDOWN = 0x00A1;
    public const int WM_HOTKEY = 0x0312;
    public const int WM_COMMAND = 0x0111;
    public const int HTCAPTION = 2;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    public struct MARGINS { public int Left, Right, Top, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    public static double GetMonitorDpiScale(int physX, int physY)
    {
        try
        {
            var mon = MonitorFromPoint(new POINT { X = physX, Y = physY }, 2); // MONITOR_DEFAULTTONEAREST
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 && dx >= 72)
                return dx / 96.0;
        }
        catch { }
        return 1.0;
    }
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr childAfter, string? cls, string? title);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int dwProcessId);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
    [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS margins);
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint PrivateExtractIconsW(string szFileName, int nIconIndex, int cxIcon, int cyIcon, IntPtr[] phicon, uint[] piconid, uint nIcons, uint flags);

    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public static readonly IntPtr HWND_NOTOPMOST = new(-2);
    public static readonly IntPtr HWND_TOP = IntPtr.Zero;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    public static void BeginWindowDrag(IntPtr hwnd)
    {
        ReleaseCapture();
        SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }

    public static void EnableTransparentFrame(IntPtr hwnd)
    {
        var m = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        try { DwmExtendFrameIntoClientArea(hwnd, ref m); } catch { }
    }

    public static bool IsFullScreenAppActive()
    {
        try
        {
            if (SHQueryUserNotificationState(out int st) == 0 && (st == 2 || st == 3 || st == 7))
                return true;
        }
        catch { }
        return false;
    }

    // ---- 桌面图标显示/隐藏（直接发 WM_COMMAND 0x7402，无需 Python）----
    private static IntPtr FindDesktopDefView()
    {
        var prog = FindWindowW("Progman", null);
        if (prog != IntPtr.Zero)
        {
            var v = FindWindowExW(prog, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (v != IntPtr.Zero) return v;
        }
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            var v = FindWindowExW(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (v != IntPtr.Zero) { found = v; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static (bool ok, bool visible, string? error) DesktopIcons(string action)
    {
        var def = FindDesktopDefView();
        if (def == IntPtr.Zero) return (false, true, "找不到桌面窗口");
        if (action == "toggle")
        {
            SendMessage(def, WM_COMMAND, (IntPtr)0x7402, IntPtr.Zero);
            Thread.Sleep(80);
        }
        var lst = FindWindowExW(def, IntPtr.Zero, "SysListView32", null);
        bool vis = IsWindowVisible(lst != IntPtr.Zero ? lst : def);
        return (true, vis, null);
    }

    // ---- 运行中进程 & 激活窗口（无需 tasklist / PowerShell）----
    public static List<string> ListRunningProcs()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try { set.Add(p.ProcessName.ToLowerInvariant()); } catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return set.ToList();
    }

    public static List<IntPtr> FindProcessWindows(string procName)
    {
        var list = new List<IntPtr>();
        if (string.IsNullOrWhiteSpace(procName)) return list;
        var pids = new HashSet<uint>();
        try
        {
            foreach (var p in Process.GetProcessesByName(procName))
            {
                try { pids.Add((uint)p.Id); } finally { p.Dispose(); }
            }
        }
        catch { return list; }
        if (pids.Count == 0) return list;

        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (!pids.Contains(pid)) return true;
            int ex = GetWindowLong(h, -20);
            if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
            if (GetWindowRect(h, out var r) && (r.Right - r.Left) >= 80 && (r.Bottom - r.Top) >= 60)
                list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static bool ActivateOrToggleProcessByName(string procName)
    {
        var wins = FindProcessWindows(procName);
        if (wins.Count == 0) return ActivateProcessByName(procName);
        var fg = GetForegroundWindow();
        // 如果当前焦点就是该应用的唯一窗口，最小化它；否则把目标窗口切到前台
        if (wins.Count == 1 && wins[0] == fg && !IsIconic(fg))
        {
            ShowWindow(fg, 6); // SW_MINIMIZE
            return true;
        }
        var target = wins.FirstOrDefault(h => h != fg) is IntPtr alt && alt != IntPtr.Zero ? alt : wins[0];
        if (IsIconic(target)) ShowWindow(target, 9); // SW_RESTORE
        return SetForegroundWindow(target);
    }

    public static bool CloseProcessWindows(string procName)
    {
        var wins = FindProcessWindows(procName);
        if (wins.Count == 0) return false;
        const int WM_CLOSE = 0x0010;
        foreach (var h in wins) SendMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        return true;
    }

    public static bool ActivateProcessByName(string procName)
    {
        if (string.IsNullOrWhiteSpace(procName)) return false;
        try
        {
            foreach (var p in Process.GetProcessesByName(procName))
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero)
                    {
                        if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9); // SW_RESTORE
                        return SetForegroundWindow(p.MainWindowHandle);
                    }
                }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return false;
    }

    // ---- 原生窗口缩略图（PrintWindow PW_RENDERFULLCONTENT）----
    public static System.Windows.Media.Imaging.BitmapSource? CaptureWindowBitmapSource(string procName, int maxW = 420, int maxH = 260)
    {
        if (string.IsNullOrWhiteSpace(procName)) return null;
        try
        {
            IntPtr hwnd = IntPtr.Zero;
            foreach (var p in Process.GetProcessesByName(procName))
            {
                try
                {
                    var h = p.MainWindowHandle;
                    if (h != IntPtr.Zero && IsWindowVisible(h) && !IsIconic(h)) { hwnd = h; break; }
                }
                finally { p.Dispose(); }
            }
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return null;
            int w = r.Right - r.Left, hgt = r.Bottom - r.Top;
            if (w < 40 || hgt < 40 || w > 8192 || hgt > 8192) return null;

            using var full = new System.Drawing.Bitmap(w, hgt, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(full))
            {
                var hdc = g.GetHdc();
                bool ok;
                try { ok = PrintWindow(hwnd, hdc, 2); }
                finally { g.ReleaseHdc(hdc); }
                if (!ok) return null;
            }
            double k = Math.Min(1.0, Math.Min((double)maxW / w, (double)maxH / hgt));
            int tw = Math.Max(1, (int)Math.Round(w * k));
            int th = Math.Max(1, (int)Math.Round(hgt * k));
            using var scaled = new System.Drawing.Bitmap(tw, th, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g2 = System.Drawing.Graphics.FromImage(scaled))
            {
                g2.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g2.DrawImage(full, 0, 0, tw, th);
            }
            var hBmp = scaled.GetHbitmap();
            try
            {
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    hBmp, IntPtr.Zero, System.Windows.Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DeleteObject(hBmp); }
        }
        catch { return null; }
    }

    public static bool RevealInExplorer(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return false;
        try
        {
            string real = targetPath;
            if (File.Exists(real))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{real}\"") { UseShellExecute = true });
                return true;
            }
            var dir = Path.GetDirectoryName(real);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
                return true;
            }
        }
        catch { }
        return false;
    }

    // ---- 开机自启（直接读写 HKCU Run，无需 PowerShell）----
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string? GetAutoStartRaw()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunSubKey, false);
            return k?.GetValue("DockPad") as string;
        }
        catch { return null; }
    }

    public static bool IsAutoStartEnabled(string currentExePath)
    {
        var raw = GetAutoStartRaw();
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var clean = raw.Trim().Trim('"');
        return clean.Equals(currentExePath.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
    }

    public static bool SetAutoStart(bool enabled, string exePath)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunSubKey, true);
            if (k == null) return false;
            if (enabled) k.SetValue("DockPad", $"\"{exePath}\"", RegistryValueKind.String);
            else k.DeleteValue("DockPad", false);
            return true;
        }
        catch { return false; }
    }

    // ---- 检测与尝试固定到 Windows 任务栏居中图标区 ----
    public static bool IsPinnedToTaskbar(string currentExePath)
    {
        if (string.IsNullOrWhiteSpace(currentExePath)) return false;
        try
        {
            var pinDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if (!Directory.Exists(pinDir)) return false;
            var targetClean = Path.GetFullPath(currentExePath.Trim().Trim('"'));
            foreach (var lnk in Directory.EnumerateFiles(pinDir, "*.lnk", SearchOption.AllDirectories))
            {
                var info = ReadShortcut(lnk);
                if (info == null || string.IsNullOrWhiteSpace(info.Target)) continue;
                try
                {
                    if (Path.GetFullPath(info.Target.Trim().Trim('"')).Equals(targetClean, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { }
            }
        }
        catch { }
        return false;
    }

    public static bool TryPinToTaskbarDirect(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return false;
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return false;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return false;
            dynamic? folder = shell.NameSpace(Path.GetDirectoryName(exePath));
            dynamic? item = folder?.ParseName(Path.GetFileName(exePath));
            if (item == null) return false;
            foreach (dynamic verb in item.Verbs())
            {
                string name = ((string?)verb.Name ?? "").Replace("&", "");
                if (name.Contains("固定到任务栏", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Pin to taskbar", StringComparison.OrdinalIgnoreCase))
                {
                    verb.DoIt();
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    // ---- 读取 .lnk 快捷方式（原生 COM IShellLinkW）----
    public record ShortcutInfo(string Target, string Icon, int IconIndex, string WorkingDir);

    public static ShortcutInfo? ReadShortcut(string lnkPath)
    {
        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);
            var target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            var icon = new StringBuilder(1024);
            link.GetIconLocation(icon, icon.Capacity, out int idx);
            var cwd = new StringBuilder(1024);
            link.GetWorkingDirectory(cwd, cwd.Capacity);
            return new ShortcutInfo(target.ToString(), icon.ToString(), idx, cwd.ToString());
        }
        catch { return null; }
        finally { if (link != null) try { Marshal.ReleaseComObject(link); } catch { } }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    // ---- 解析 Electron accelerator 字符串 -> Win32 RegisterHotKey ----
    public static bool TryParseAccelerator(string accel, out uint mods, out uint vk)
    {
        mods = MOD_NOREPEAT;
        vk = 0;
        if (string.IsNullOrWhiteSpace(accel)) return false;
        var parts = accel.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "control": case "ctrl": case "cmdorctrl": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "super": case "win": case "meta": mods |= MOD_WIN; break;
                default: return false;
            }
        }
        var key = parts[^1];
        if (key.Length == 1)
        {
            char c = char.ToUpperInvariant(key[0]);
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) { vk = c; return true; }
        }
        if (key.StartsWith("F", StringComparison.OrdinalIgnoreCase) && int.TryParse(key[1..], out int fn) && fn is >= 1 and <= 24)
        {
            vk = (uint)(0x70 + fn - 1);
            return true;
        }
        vk = key.ToLowerInvariant() switch
        {
            "space" => 0x20,
            "escape" or "esc" => 0x1B,
            "enter" or "return" => 0x0D,
            "tab" => 0x09,
            "backspace" => 0x08,
            "delete" => 0x2E,
            "insert" => 0x2D,
            "home" => 0x24,
            "end" => 0x23,
            "up" => 0x26,
            "down" => 0x28,
            "left" => 0x25,
            "right" => 0x27,
            "pageup" => 0x21,
            "pagedown" => 0x22,
            _ => 0u
        };
        return vk != 0;
    }
}
