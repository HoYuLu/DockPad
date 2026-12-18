using System.Diagnostics;
using System.Drawing;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace DockPad;

internal sealed class NativeDockApp
{
    private const double TaskbarH = 48;

    private readonly SettingsStore _settings = new();
    private readonly AppService _apps = new();

    private DockWindow _dockWin = null!;
    private GridWindow? _gridWin;
    private PreviewWindow? _previewWin;
    private SettingsWindow? _settingsWin;
    private Window? _floatingMenuWin;
    private WinForms.NotifyIcon? _tray;

    private bool _orientBusy;
    private bool _dockDodged;
    private double _dockDodgeBaseTop;
    private DateTime _dockDodgeHold = DateTime.MinValue;
    private bool _dockAutoHidden;
    private double _dockRestoreLeft;
    private double _dockRestoreTop;
    private bool _suppressedForFullScreen;
    private DateTime _dockLastHoverAt = DateTime.MinValue;
    private DateTime _tipShownAt = DateTime.MinValue;
    private int _tipMaxMs = 12000;
    private int _hoverSeq;
    private DateTime _settingsClosedAt = DateTime.MinValue;
    private (string p, string s, string sc)? _registeredHotkeys;

    private double _dockLastWidth;
    private double _dockLastHeight;
    private bool _dockReady;
    private HashSet<string> _runningProcs = new(StringComparer.OrdinalIgnoreCase);

    private readonly DispatcherTimer _dodgeTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly DispatcherTimer _autoHideTimer = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private readonly DispatcherTimer _procTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _tipTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    private readonly Dictionary<string, string> _activeShortcuts = new();
    private readonly Dictionary<int, Action> _hotkeyActions = new();
    private readonly CancellationTokenSource _pipeCts = new();

    public void Start()
    {
        MakeTray();
        CreateDock();
        RegisterShortcuts();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _dodgeTimer.Tick += (_, _) => PollTaskbarDodge();
        _autoHideTimer.Tick += (_, _) => TickAutoHide();
        _procTimer.Tick += (_, _) => RefreshRunningProcs();
        _tipTimer.Tick += (_, _) => TickTipCursor();

        _dodgeTimer.Start();
        _autoHideTimer.Start();
        _procTimer.Start();
        RefreshRunningProcs();
        QueryDesktopIconsState();
        StartWakePipeServer();
        // 自动清理历史 Electron 遗留的超大旧图标缓存文件
        _ = Task.Run(() =>
        {
            try
            {
                var legacy = DataPaths.UserFile("icon-cache.json");
                if (File.Exists(legacy)) File.Delete(legacy);
            }
            catch { }
        });
        // 清理启动期临时对象，压低常驻私有内存
        _ = Task.Delay(1500).ContinueWith(_ => { GC.Collect(2, GCCollectionMode.Aggressive, true, true); });
    }

    private void CreateDock()
    {
        var s = _settings.Get();
        var saved = LoadDockPos();
        string orient = saved != null && (saved.Value.orient == "left" || saved.Value.orient == "right") ? saved.Value.orient : "h";

        _dockWin = new DockWindow();
        _dockWin.SetOrient(orient);
        _dockWin.ApplySettings(s);
        _dockWin.RenderPinned(_apps.BuildPinned());

        _dockWin.DockAppClicked += HandleDockAppClicked;
        _dockWin.LaunchAdminRequested += LaunchAppAsAdmin;
        _dockWin.CloseAppRequested += proc => { Win32Native.CloseProcessWindows(proc); _ = Task.Delay(350).ContinueWith(_ => RefreshRunningProcs()); };
        _dockWin.RemoveFromDockRequested += p => { _apps.RemoveFromDock(p); BroadcastAppsMutated(); };
        _dockWin.DockOrderChanged += order => { _apps.SaveDockOrder(order); _dockWin.RenderPinned(_apps.BuildPinned()); };
        _dockWin.ToggleGridRequested += ToggleGrid;
        _dockWin.OpenThisPcRequested += () => { try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:MyComputerFolder") { UseShellExecute = true }); } catch { } };
        _dockWin.OpenTaskMgrRequested += () => LaunchApp(@"C:\Windows\System32\Taskmgr.exe");
        _dockWin.ToggleDesktopIconsRequested += () =>
        {
            var r = Win32Native.DesktopIcons("toggle");
            if (r.ok) _dockWin.SetDesktopIconsVisible(r.visible);
        };
        _dockWin.RightClickMenuRequested += ShowDockModernMenu;
        _dockWin.HoverAppRequested += (path, name, x, y) => _ = ShowAppHoverAsync(path, name, x, y);
        _dockWin.HoverTipRequested += (label, x, y) => ShowTipBubble(null, label, x, y);
        _dockWin.HoverLeaveRequested += ScheduleHideTip;
        _dockWin.ExternalFilesDropped += files => _ = HandleImportDropAsync(files.ToList());
        _dockWin.UserDragFinished += OnDockUserDragFinished;
        _dockWin.HotkeyPressed += id => { if (_hotkeyActions.TryGetValue(id, out var act)) act(); };
        _dockWin.SizeChanged += OnDockSizeChanged;

        if (s.hideDock)
        {
            // 纯任务栏图标模式下不显示浮动 Dock，但先创建句柄以保证全局快捷键正常注册
            new WindowInteropHelper(_dockWin).EnsureHandle();
            _dockWin.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (saved != null) { _dockWin.Left = saved.Value.x; _dockWin.Top = saved.Value.y; }
        }
        else
        {
            _dockWin.Show();
            _dockWin.UpdateLayout();

            var waPx = WinForms.Screen.PrimaryScreen!.WorkingArea;
            double dpi = UiHelpers.GetDpiScale(_dockWin);
            var area = new Rect(waPx.X / dpi, waPx.Y / dpi, waPx.Width / dpi, waPx.Height / dpi);

            if (saved != null)
            {
                _dockWin.Left = saved.Value.x;
                _dockWin.Top = saved.Value.y;
            }
            else
            {
                _dockWin.Left = area.Left + (area.Width - _dockWin.ActualWidth) / 2;
                _dockWin.Top = area.Bottom - _dockWin.ActualHeight + 12;
            }
        }
        _dockLastWidth = _dockWin.ActualWidth;
        _dockLastHeight = _dockWin.ActualHeight;
        _dockReady = true;
    }

    // 图标增删或尺寸变化时保持居中对称与左右贴边不溢出
    private void OnDockSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_dockReady || _orientBusy || _dockAutoHidden)
        {
            _dockLastWidth = _dockWin.ActualWidth;
            _dockLastHeight = _dockWin.ActualHeight;
            return;
        }
        double dw = _dockWin.ActualWidth - _dockLastWidth;
        double dh = _dockWin.ActualHeight - _dockLastHeight;
        _dockLastWidth = _dockWin.ActualWidth;
        _dockLastHeight = _dockWin.ActualHeight;
        if (Math.Abs(dw) < 0.5 && Math.Abs(dh) < 0.5) return;

        double dpi = UiHelpers.GetDpiScale(_dockWin);
        int pxX = (int)Math.Round((_dockWin.Left + _dockWin.ActualWidth / 2) * dpi);
        int pxY = (int)Math.Round((_dockWin.Top + _dockWin.ActualHeight / 2) * dpi);
        var (area, _, _) = UiHelpers.GetScreenDipAt(pxX, pxY);

        if (_dockWin.Orient == "right")
        {
            _dockWin.Left = area.Right - _dockWin.ActualWidth + 14;
            _dockWin.Top = Math.Clamp(_dockWin.Top - dh / 2, area.Top - 10, Math.Max(area.Top - 10, area.Bottom - _dockWin.ActualHeight + 10));
        }
        else if (_dockWin.Orient == "left")
        {
            _dockWin.Left = area.Left - 14;
            _dockWin.Top = Math.Clamp(_dockWin.Top - dh / 2, area.Top - 10, Math.Max(area.Top - 10, area.Bottom - _dockWin.ActualHeight + 10));
        }
        else
        {
            _dockWin.Left = Math.Clamp(_dockWin.Left - dw / 2, area.Left - 12, Math.Max(area.Left - 12, area.Right - _dockWin.ActualWidth + 12));
            _dockWin.Top = Math.Clamp(_dockWin.Top - dh, area.Top - 12, area.Bottom - _dockWin.ActualHeight + 12);
        }
    }

    private (double x, double y, string orient)? LoadDockPos()
    {
        try
        {
            var raw = DataPaths.ReadTextSafe(DataPaths.UserFile("dock-pos.json"));
            if (string.IsNullOrWhiteSpace(raw) || JsonNode.Parse(raw) is not JsonObject o) return null;
            double x = o["x"]?.GetValue<double>() ?? 0;
            double y = o["y"]?.GetValue<double>() ?? 0;
            string orient = o["orient"]?.ToString() ?? "h";
            double vl = SystemParameters.VirtualScreenLeft;
            double vt = SystemParameters.VirtualScreenTop;
            double vr = vl + SystemParameters.VirtualScreenWidth;
            double vb = vt + SystemParameters.VirtualScreenHeight;
            bool ok = x + 40 >= vl && x + 40 <= vr && y + 20 >= vt && y + 20 <= vb;
            return ok ? (x, y, orient) : null;
        }
        catch { return null; }
    }

    private void SaveDockPos()
    {
        DataPaths.WriteJsonAtomic(DataPaths.UserFile("dock-pos.json"), new
        {
            x = (int)Math.Round(_dockWin.Left),
            y = (int)Math.Round(_dockWin.Top),
            orient = _dockWin.Orient,
        }, indented: false);
    }

    private void OnDockUserDragFinished()
    {
        if (_orientBusy) return;
        if (_dockDodged) { RestoreDockDodge(); return; }

        double dpi = UiHelpers.GetDpiScale(_dockWin);
        var bar = _dockWin.GetBarScreenRectDip();
        var pxPt = new System.Drawing.Point((int)Math.Round((bar.Left + bar.Width / 2) * dpi), (int)Math.Round((bar.Top + bar.Height / 2) * dpi));
        var waPx = WinForms.Screen.FromPoint(pxPt).WorkingArea;
        var area = new Rect(waPx.X / dpi, waPx.Y / dpi, waPx.Width / dpi, waPx.Height / dpi);

        int snap = Math.Max(0, _settings.Get().snapEdge);
        string target = "h";
        if (snap > 0 && bar.Left <= area.Left + snap) target = "left";
        else if (snap > 0 && bar.Right >= area.Right - snap) target = "right";

        if (target != _dockWin.Orient)
        {
            _orientBusy = true;
            _dockWin.SetOrient(target);
            _dockWin.UpdateLayout();
            if (target == "h")
            {
                _dockWin.Left = Math.Clamp(bar.Left + bar.Width / 2 - _dockWin.ActualWidth / 2, area.Left, area.Right - _dockWin.ActualWidth);
                _dockWin.Top = Math.Clamp(bar.Top + bar.Height / 2 - _dockWin.ActualHeight / 2, area.Top, area.Bottom - _dockWin.ActualHeight + 12);
            }
            else
            {
                _dockWin.Left = target == "left" ? area.Left - 14 : area.Right - _dockWin.ActualWidth + 14;
                _dockWin.Top = area.Top + (area.Height - _dockWin.ActualHeight) / 2;
            }
            _orientBusy = false;
        }
        else if (target == "left") _dockWin.Left = area.Left - 14;
        else if (target == "right") _dockWin.Left = area.Right - _dockWin.ActualWidth + 14;
        else
        {
            _dockWin.Left = Math.Clamp(_dockWin.Left, area.Left - _dockWin.ActualWidth + 120, area.Right - 120);
            _dockWin.Top = Math.Clamp(_dockWin.Top, area.Top - 24, area.Bottom - 48);
        }
        SaveDockPos();
    }

    private void ResetDockPosition()
    {
        _orientBusy = true;
        _dockDodged = false;
        _dockAutoHidden = false;
        _dockWin.SetOrient("h");
        _dockWin.UpdateLayout();
        var waPx = WinForms.Screen.PrimaryScreen!.WorkingArea;
        double dpi = UiHelpers.GetDpiScale(_dockWin);
        var area = new Rect(waPx.X / dpi, waPx.Y / dpi, waPx.Width / dpi, waPx.Height / dpi);
        _dockWin.Left = area.Left + (area.Width - _dockWin.ActualWidth) / 2;
        _dockWin.Top = area.Bottom - _dockWin.ActualHeight + 12;
        _orientBusy = false;
        SaveDockPos();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _dockWin.Dispatcher.BeginInvoke(() =>
        {
            double dpi = UiHelpers.GetDpiScale(_dockWin);
            var bar = _dockWin.GetBarScreenRectDip();
            var waPx = WinForms.Screen.FromPoint(new System.Drawing.Point((int)(bar.Left * dpi), (int)(bar.Top * dpi))).WorkingArea;
            var area = new Rect(waPx.X / dpi, waPx.Y / dpi, waPx.Width / dpi, waPx.Height / dpi);
            if (_dockWin.Orient == "left") _dockWin.Left = area.Left - 14;
            else if (_dockWin.Orient == "right") _dockWin.Left = area.Right - _dockWin.ActualWidth + 14;
            else
            {
                _dockWin.Left = Math.Clamp(_dockWin.Left, area.Left - _dockWin.ActualWidth + 120, area.Right - 120);
                _dockWin.Top = Math.Clamp(_dockWin.Top, area.Top, area.Bottom - 48);
            }
            SaveDockPos();
        });
    }

    // ---- 任务栏让位 & 自动隐藏（带全屏游戏防护）----
    private void PollTaskbarDodge()
    {
        if (Win32Native.IsFullScreenAppActive()) return;
        var cur = _settings.Get();
        if (cur.hideDock || !_dockWin.IsVisible || cur.autoHide || _dockWin.Orient != "h")
        {
            if (_dockDodged) RestoreDockDodge();
            return;
        }
        double dpi = UiHelpers.GetDpiScale(_dockWin);
        var bar = _dockWin.GetBarScreenRectDip();
        var scr = WinForms.Screen.FromPoint(new System.Drawing.Point((int)((bar.Left + bar.Width / 2) * dpi), (int)((bar.Top + bar.Height / 2) * dpi)));
        var area = new Rect(scr.Bounds.X / dpi, scr.Bounds.Y / dpi, scr.Bounds.Width / dpi, scr.Bounds.Height / dpi);
        var wa = new Rect(scr.WorkingArea.X / dpi, scr.WorkingArea.Y / dpi, scr.WorkingArea.Width / dpi, scr.WorkingArea.Height / dpi);

        // 仅当任务栏自动隐藏（底部未预留工作区）时生效
        if (wa.Top > area.Top + 4 || wa.Left > area.Left + 4 || wa.Width < area.Width - 4 || wa.Bottom < area.Bottom - 4)
        {
            if (_dockDodged) RestoreDockDodge();
            return;
        }
        double baseBottom = _dockDodged ? (_dockDodgeBaseTop + _dockWin.ActualHeight - 18) : bar.Bottom;
        double gap = area.Bottom - baseBottom;
        if (gap < -4 || gap > 30) { if (_dockDodged) RestoreDockDodge(); return; }

        var cpPx = WinForms.Cursor.Position;
        double cx = cpPx.X / dpi, cy = cpPx.Y / dpi;
        if (bar.Contains(cx, cy)) return;

        bool nearBottom = cy >= area.Bottom - 3 && cx >= area.Left && cx <= area.Right;
        if (nearBottom && !_dockDodged)
        {
            _dockDodgeBaseTop = _dockWin.Top;
            _dockDodged = true;
            _dockDodgeHold = DateTime.UtcNow.AddMilliseconds(900);
            AnimateDockPos(_dockWin.Left, _dockDodgeBaseTop - TaskbarH);
        }
        else if (_dockDodged && DateTime.UtcNow >= _dockDodgeHold && cy < area.Bottom - TaskbarH - 10)
        {
            RestoreDockDodge();
        }
    }

    private void AnimateDockPos(double targetLeft, double targetTop)
    {
        var dur = TimeSpan.FromMilliseconds(180);
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        if (Math.Abs(_dockWin.Left - targetLeft) > 0.5)
            _dockWin.BeginAnimation(Window.LeftProperty, new System.Windows.Media.Animation.DoubleAnimation(_dockWin.Left, targetLeft, dur) { EasingFunction = ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
        if (Math.Abs(_dockWin.Top - targetTop) > 0.5)
            _dockWin.BeginAnimation(Window.TopProperty, new System.Windows.Media.Animation.DoubleAnimation(_dockWin.Top, targetTop, dur) { EasingFunction = ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
        _dockWin.Left = targetLeft;
        _dockWin.Top = targetTop;
    }

    private void RestoreDockDodge()
    {
        if (!_dockDodged) return;
        _dockDodged = false;
        AnimateDockPos(_dockWin.Left, _dockDodgeBaseTop);
    }

    private void TickAutoHide()
    {
        bool fs = Win32Native.IsFullScreenAppActive();
        if (fs)
        {
            // 全屏视频/游戏时自动撤掉 Dock 置顶，避免挡住全屏画面
            if (_settings.Get().dockOnTop && !_suppressedForFullScreen)
            {
                _suppressedForFullScreen = true;
                _dockWin.Topmost = false;
            }
            return;
        }
        else if (_suppressedForFullScreen)
        {
            _suppressedForFullScreen = false;
            _dockWin.Topmost = _settings.Get().dockOnTop;
        }

        if (_dockLastHoverAt == DateTime.MinValue) _dockLastHoverAt = DateTime.UtcNow;
        var s = _settings.Get();
        if (s.hideDock || !_dockWin.IsVisible) return;
        if (!s.autoHide)
        {
            if (_dockAutoHidden) RevealDock();
            return;
        }
        double dpi = UiHelpers.GetDpiScale(_dockWin);
        var bar = _dockWin.GetBarScreenRectDip();
        var (area, _, _) = UiHelpers.GetScreenDipAt((int)((bar.Left + bar.Width / 2) * dpi), (int)((bar.Top + bar.Height / 2) * dpi));
        var cpPx = WinForms.Cursor.Position;
        double cx = cpPx.X / dpi, cy = cpPx.Y / dpi;

        if (!_dockAutoHidden && bar.Contains(cx, cy)) { _dockLastHoverAt = DateTime.UtcNow; return; }
        if (_dockAutoHidden)
        {
            bool trigger = _dockWin.Orient switch
            {
                "left" => cx <= area.Left + 6 && cy >= _dockRestoreTop && cy <= _dockRestoreTop + _dockWin.ActualHeight,
                "right" => cx >= area.Right - 6 && cy >= _dockRestoreTop && cy <= _dockRestoreTop + _dockWin.ActualHeight,
                _ => cy >= area.Bottom - 8 && cx >= _dockRestoreLeft && cx <= _dockRestoreLeft + _dockWin.ActualWidth,
            };
            if (trigger) RevealDock();
            return;
        }
        if ((DateTime.UtcNow - _dockLastHoverAt).TotalMilliseconds > s.autoHideDelay)
        {
            _dockRestoreLeft = _dockWin.Left;
            _dockRestoreTop = _dockWin.Top;
            _dockAutoHidden = true;
            HideTipNow();
            if (_dockWin.Orient == "left") AnimateDockPos(area.Left - _dockWin.ActualWidth + 6, _dockWin.Top);
            else if (_dockWin.Orient == "right") AnimateDockPos(area.Right - 6, _dockWin.Top);
            else AnimateDockPos(_dockWin.Left, area.Bottom + 14);
        }
    }

    private void RevealDock()
    {
        if (!_dockAutoHidden) return;
        _dockAutoHidden = false;
        AnimateDockPos(_dockRestoreLeft, _dockRestoreTop);
        _dockLastHoverAt = DateTime.UtcNow;
    }

    // ---- 悬停提示与窗口缩略图 ----
    private async Task ShowAppHoverAsync(string appPath, string appName, double anchorX, double anchorY)
    {
        int seq = ++_hoverSeq;
        var proc = AppService.ExeOf(appPath);
        if (!_settings.Get().hoverPreview || string.IsNullOrEmpty(proc) || !_runningProcs.Contains(proc))
        {
            ShowTipBubble(null, appName, anchorX, anchorY);
            return;
        }
        var thumb = await Task.Run(() => _apps.WindowThumbFor(appPath));
        if (seq != _hoverSeq) return;
        ShowTipBubble(thumb, appName, anchorX, anchorY, proc);
    }

    private void ShowTipBubble(System.Windows.Media.Imaging.BitmapSource? thumb, string label, double anchorX, double anchorY, string? procName = null)
    {
        if (_previewWin == null)
        {
            _previewWin = new PreviewWindow();
            _previewWin.ActivateWindowRequested += p => Win32Native.ActivateOrToggleProcessByName(p);
            _previewWin.CloseWindowRequested += p => { Win32Native.CloseProcessWindows(p); _ = Task.Delay(350).ContinueWith(_ => RefreshRunningProcs()); };
        }
        _previewWin.ShowCard(thumb, label, _dockWin.GetBarScreenRectDip(), _dockWin.Orient, anchorX, anchorY, procName);
        _tipShownAt = DateTime.UtcNow;
        _tipMaxMs = thumb != null ? 25000 : 12000;
        _tipTimer.Start();
    }

    private void ScheduleHideTip()
    {
        // 如果预览卡片正显示缩略图，给用户时间把鼠标移到卡片上点击切换/关闭，交给 _tipTimer 判定
        if (_previewWin != null && _previewWin.IsVisible && _tipMaxMs > 15000) return;
        HideTipNow();
    }

    private void TickTipCursor()
    {
        if (_previewWin == null || !_previewWin.IsVisible) { _tipTimer.Stop(); return; }
        bool expired = (DateTime.UtcNow - _tipShownAt).TotalMilliseconds > _tipMaxMs;
        double dpi = UiHelpers.GetDpiScale(_dockWin);
        var cp = WinForms.Cursor.Position;
        double cx = cp.X / dpi, cy = cp.Y / dpi;
        var bar = _dockWin.GetBarScreenRectDip();
        bool inDock = cx >= bar.Left - 14 && cx <= bar.Right + 14 && cy >= bar.Top - 16 && cy <= bar.Bottom + 14;
        var card = _previewWin.GetCardScreenRectDip();
        bool inCard = cx >= card.Left - 14 && cx <= card.Right + 14 && cy >= card.Top - 14 && cy <= card.Bottom + 24;
        if ((inDock || inCard) && !expired) return;
        HideTipNow();
    }

    private void HideTipNow()
    {
        _hoverSeq++;
        _tipTimer.Stop();
        if (_previewWin != null && _previewWin.IsVisible) _previewWin.Hide();
    }

    // ---- 应用面板 & 设置窗 ----
    private GridWindow EnsureGrid()
    {
        if (_gridWin != null) return _gridWin;
        _gridWin = new GridWindow(
            _apps, _settings,
            OnSettingsBroadcast,
            BroadcastAppsMutated,
            LaunchApp,
            LaunchAppAsAdmin,
            ToggleSettings,
            files => _ = HandleImportDropAsync(files.ToList()),
            RunPickAppAsync,
            RunScanDialogAsync,
            RunImportFolderAsync);
        _gridWin.ApplySettings(_settings.Get());
        return _gridWin;
    }

    private void ShowGrid()
    {
        HideTipNow();
        EnsureGrid().ShowAnimated();
    }

    private void ToggleGrid()
    {
        if (_gridWin != null && _gridWin.IsVisible)
        {
            _gridWin.HideAnimated();
            return;
        }
        // 点托盘图标时面板可能刚因失焦在 350ms 内关闭，避免“关掉又立刻闪开”
        if (_gridWin != null && (DateTime.UtcNow - _gridWin.LastHiddenAt).TotalMilliseconds < 350) return;
        ShowGrid();
    }

    private void OpenSettings()
    {
        if (_settingsWin != null && _settingsWin.IsLoaded)
        {
            _settingsWin.Activate();
            return;
        }
        _settingsWin = new SettingsWindow(
            _settings, _apps,
            () => new Dictionary<string, string>(_activeShortcuts),
            UnregisterAllShortcuts,
            RegisterShortcuts,
            OnSettingsBroadcast,
            ResetDockPosition,
            () => { _apps.InvalidateAll(); BroadcastAppsMutated(); },
            BroadcastAppsMutated,
            RunScanDialogAsync,
            RunImportFolderAsync,
            RunPickAppAsync);
        bool wasActiveOnClose = false;
        _settingsWin.Closing += (_, _) => wasActiveOnClose = _settingsWin?.IsActive == true;
        _settingsWin.Closed += (_, _) =>
        {
            _settingsWin = null;
            _settingsClosedAt = DateTime.UtcNow;
            if (_gridWin != null)
            {
                _gridWin.KeepOpenOnBlur = false;
                if (wasActiveOnClose && _gridWin.IsVisible) _gridWin.Activate();
            }
        };
        if (_gridWin != null) _gridWin.KeepOpenOnBlur = true;
        _settingsWin.Show();
        _settingsWin.Activate();
    }

    private void ToggleSettings()
    {
        if (_settingsWin != null && _settingsWin.IsVisible) { _settingsWin.Close(); return; }
        if ((DateTime.UtcNow - _settingsClosedAt).TotalMilliseconds < 400) return;
        OpenSettings();
    }

    private void ToggleGridFromTaskbar(DateTime clickUtc)
    {
        if (_gridWin != null && _gridWin.IsVisible)
        {
            _gridWin.HideAnimated();
            return;
        }
        // 点任务栏固定图标时若开启了“失焦关闭”，面板可能在点击瞬间先因失焦收起，避免刚关又立刻闪开
        if (_gridWin != null && Math.Abs((clickUtc - _gridWin.LastHiddenAt).TotalMilliseconds) < 550) return;
        ShowGrid();
    }

    private void OnSettingsBroadcast(SettingsModel s)
    {
        _dockWin.ApplySettings(s);
        ApplyDockVisibility(s.hideDock);
        _gridWin?.ApplySettings(s);
        _settingsWin?.FillFromSettings(s);
        var hk = (s.hotkeyPanel ?? "", s.hotkeySettings ?? "", s.hotkeyScan ?? "");
        if (_registeredHotkeys != hk) RegisterShortcuts();
    }

    private void ApplyDockVisibility(bool hideDock)
    {
        if (hideDock)
        {
            HideTipNow();
            _dockDodged = false;
            _dockAutoHidden = false;
            if (_dockWin.IsVisible) _dockWin.Hide();
            return;
        }
        if (!_dockWin.IsVisible)
        {
            _dockWin.Show();
            _dockWin.UpdateLayout();
            var saved = LoadDockPos();
            if (saved != null)
            {
                _dockWin.Left = saved.Value.x;
                _dockWin.Top = saved.Value.y;
            }
            else
            {
                var waPx = WinForms.Screen.PrimaryScreen!.WorkingArea;
                double dpi = UiHelpers.GetDpiScale(_dockWin);
                var area = new Rect(waPx.X / dpi, waPx.Y / dpi, waPx.Width / dpi, waPx.Height / dpi);
                _dockWin.Left = area.Left + (area.Width - _dockWin.ActualWidth) / 2;
                _dockWin.Top = area.Bottom - _dockWin.ActualHeight + 12;
            }
            _dockLastWidth = _dockWin.ActualWidth;
            _dockLastHeight = _dockWin.ActualHeight;
        }
    }

    private void BroadcastAppsMutated()
    {
        _dockWin.RenderPinned(_apps.BuildPinned());
        if (_gridWin != null)
        {
            if (_gridWin.IsVisible) _gridWin.ReloadData();
            else _gridWin.MarkDirty();
        }
        _settingsWin?.RefreshLibInfo();
    }

    private void HandleDockAppClicked(string targetPath, string proc, bool forceNew)
    {
        if (!forceNew && !string.IsNullOrEmpty(proc) && _runningProcs.Contains(proc))
        {
            if (Win32Native.ActivateOrToggleProcessByName(proc)) return;
        }
        LaunchApp(targetPath);
    }

    private void LaunchAppAsAdmin(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
        {
            NotifyBalloon($"目标文件不存在：{Path.GetFileName(targetPath)}");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(targetPath) { UseShellExecute = true, Verb = "runas" });
            if (_gridWin != null && _gridWin.IsVisible) _gridWin.HideAnimated();
            if (_apps.TouchApp(targetPath))
                _gridWin?.NotifyUsageChanged(targetPath, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
        catch { }
    }

    private void LaunchApp(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
        {
            NotifyBalloon($"目标文件不存在：{Path.GetFileName(targetPath)}");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(targetPath) { UseShellExecute = true });
            if (_gridWin != null && _gridWin.IsVisible) _gridWin.HideAnimated();
            if (_apps.TouchApp(targetPath))
                _gridWin?.NotifyUsageChanged(targetPath, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
        catch (Exception ex)
        {
            NotifyBalloon($"无法启动 {Path.GetFileNameWithoutExtension(targetPath)}：{ex.Message}");
        }
    }

    // ---- 扫描 / 导入 / 拖放 ----
    private async Task RunScanDialogAsync()
    {
        string? folder = null;
        using (var dlg = new WinForms.FolderBrowserDialog { Description = "选择要扫描的文件夹（会递归查找其中的 .exe）" })
        {
            if (dlg.ShowDialog() == WinForms.DialogResult.OK) folder = dlg.SelectedPath;
        }
        if (string.IsNullOrEmpty(folder)) return;

        var plan = _apps.Library.PlanAppsFromFolder(folder);
        if (!plan.ok) { NotifyBalloon(plan.error ?? "扫描失败"); return; }
        var cands = plan.picked.Concat(plan.conflicts).ToList();
        if (cands.Count == 0) { NotifyBalloon("没找到可添加的主程序"); return; }

        _settingsWin?.Close();
        ShowGrid();
        var chosen = await EnsureGrid().PickAppsAsync(cands, plan.picked.Count == 0);
        if (chosen == null || chosen.Count == 0) return;

        var r = _apps.Library.AddPickedApps(chosen);
        foreach (var (o, n) in r.migrated) _apps.MigratePath(o, n);
        if (r.added > 0 || r.replaced > 0)
        {
            _apps.InvalidateCache();
            BroadcastAppsMutated();
            NotifyBalloon($"扫描完成：新增 {r.added} 个" + (r.replaced > 0 ? $"，替换 {r.replaced} 个" : ""));
        }
    }

    private async Task RunImportFolderAsync()
    {
        string? folder = null;
        using (var dlg = new WinForms.FolderBrowserDialog { Description = "选择要导入的文件夹（会递归扫描 .lnk / .url）" })
        {
            if (Directory.Exists(LibraryStore.LegacyDir)) dlg.InitialDirectory = LibraryStore.LegacyDir;
            if (dlg.ShowDialog() == WinForms.DialogResult.OK) folder = dlg.SelectedPath;
        }
        if (string.IsNullOrEmpty(folder)) return;

        var plan = _apps.Library.PlanImportFolder(folder);
        if (!plan.ok) { NotifyBalloon(plan.error ?? "导入失败"); return; }
        var cands = plan.files.Concat(plan.conflicts).ToList();
        if (cands.Count == 0) { NotifyBalloon("没有可导入的快捷方式"); return; }

        _settingsWin?.Close();
        ShowGrid();
        var chosen = await EnsureGrid().PickAppsAsync(cands, plan.files.Count == 0);
        if (chosen == null || chosen.Count == 0) return;

        var r = _apps.Library.ImportPicked(chosen);
        foreach (var (o, n) in r.migrated) _apps.MigratePath(o, n);
        if (r.added > 0 || r.replaced > 0)
        {
            _apps.InvalidateCache();
            BroadcastAppsMutated();
            NotifyBalloon($"导入完成：新增 {r.added} 个" + (r.replaced > 0 ? $"，替换 {r.replaced} 个" : ""));
        }
    }

    private Task RunPickAppAsync()
    {
        using var dlg = new WinForms.OpenFileDialog { Title = "添加应用或快捷方式", Filter = "应用与快捷方式|*.lnk;*.url;*.exe", Multiselect = true };
        if (dlg.ShowDialog() != WinForms.DialogResult.OK) return Task.CompletedTask;
        int added = 0;
        foreach (var p in dlg.FileNames)
        {
            bool ok = p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? _apps.Library.AddExeApp(p).ok
                : _apps.Library.AddApp(p).ok;
            if (ok) added++;
        }
        if (added > 0)
        {
            _apps.InvalidateCache();
            BroadcastAppsMutated();
            NotifyBalloon($"已添加 {added} 个应用");
        }
        return Task.CompletedTask;
    }

    private async Task HandleImportDropAsync(List<string> paths)
    {
        int added = 0, replaced = 0;
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                var plan = _apps.Library.PlanFolderAsGroup(p);
                if (plan.ok && (plan.files.Count > 0 || plan.conflicts.Count > 0))
                {
                    ShowGrid();
                    var cands = plan.files.Concat(plan.conflicts).ToList();
                    var chosen = await EnsureGrid().PickAppsAsync(cands, plan.files.Count == 0);
                    if (chosen == null || chosen.Count == 0) continue;
                    var only = chosen.Where(c => !c.replace).Select(c => c.path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var reps = chosen.Where(c => c.replace).Select(c => c.path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var r = _apps.Library.AddFolderAsGroup(p, only, reps);
                    foreach (var (o, n) in r.migrated) _apps.MigratePath(o, n);
                    added += r.added; replaced += r.replaced;
                }
                else
                {
                    var sp = _apps.Library.PlanAppsFromFolder(p);
                    var cands = sp.picked.Concat(sp.conflicts).ToList();
                    if (cands.Count == 0) continue;
                    ShowGrid();
                    var chosen = await EnsureGrid().PickAppsAsync(cands, sp.picked.Count == 0);
                    if (chosen == null || chosen.Count == 0) continue;
                    var r = _apps.Library.AddPickedApps(chosen);
                    foreach (var (o, n) in r.migrated) _apps.MigratePath(o, n);
                    added += r.added; replaced += r.replaced;
                }
            }
            else if (File.Exists(p))
            {
                if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { if (_apps.Library.AddExeApp(p).ok) added++; }
                else { if (_apps.Library.AddApp(p).ok) added++; }
            }
        }
        if (added > 0 || replaced > 0)
        {
            _apps.InvalidateCache();
            BroadcastAppsMutated();
            NotifyBalloon($"已导入：新增 {added} 个" + (replaced > 0 ? $"，替换 {replaced} 个" : ""));
        }
    }

    // ---- 进程状态 & 桌面图标状态 ----
    private void RefreshRunningProcs()
    {
        _ = Task.Run(Win32Native.ListRunningProcs).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully)
            {
                var set = new HashSet<string>(t.Result, StringComparer.OrdinalIgnoreCase);
                _dockWin.Dispatcher.BeginInvoke(() =>
                {
                    _runningProcs = set;
                    _dockWin.UpdateRunningProcs(set);
                });
            }
        });
    }

    private void QueryDesktopIconsState()
    {
        var r = Win32Native.DesktopIcons("query");
        if (r.ok) _dockWin.SetDesktopIconsVisible(r.visible);
    }

    // ---- 全局快捷键 ----
    private void UnregisterAllShortcuts()
    {
        var hwnd = new WindowInteropHelper(_dockWin).Handle;
        if (hwnd != IntPtr.Zero)
            foreach (var id in _hotkeyActions.Keys) Win32Native.UnregisterHotKey(hwnd, id);
        _hotkeyActions.Clear();
        _activeShortcuts.Clear();
    }

    private void RegisterShortcuts()
    {
        UnregisterAllShortcuts();
        var hwnd = new WindowInteropHelper(_dockWin).Handle;
        if (hwnd == IntPtr.Zero) return;
        var conf = _settings.Get();
        _registeredHotkeys = (conf.hotkeyPanel, conf.hotkeySettings, conf.hotkeyScan);
        var defs = new (int id, string name, string custom, string[] fallbacks, Action run)[]
        {
            (1, "panel", conf.hotkeyPanel, new[] { "Control+Alt+Space", "Control+Shift+Space", "Control+Alt+D" }, ToggleGrid),
            (2, "settings", conf.hotkeySettings, new[] { "Control+Alt+S", "Control+Shift+S", "Control+Alt+O" }, OpenSettings),
            (3, "scan", conf.hotkeyScan, new[] { "Control+Alt+A", "Control+Alt+Shift+A", "Control+Alt+G" }, () => _ = RunScanDialogAsync()),
        };
        foreach (var d in defs)
        {
            var custom = (d.custom ?? "").Trim();
            if (custom.Equals("none", StringComparison.OrdinalIgnoreCase)) continue;
            var tries = string.IsNullOrEmpty(custom) ? d.fallbacks : new[] { custom }.Concat(d.fallbacks);
            foreach (var accel in tries)
            {
                if (Win32Native.TryParseAccelerator(accel, out uint mods, out uint vk) &&
                    Win32Native.RegisterHotKey(hwnd, d.id, mods, vk))
                {
                    _hotkeyActions[d.id] = d.run;
                    _activeShortcuts[d.name] = accel;
                    break;
                }
            }
        }
    }

    // Dock 空白处 & 系统托盘右键统一使用现代 WPF 圆角阴影浮窗菜单
    private void ShowDockModernMenu()
    {
        if (_floatingMenuWin != null)
        {
            try { _floatingMenuWin.Close(); } catch { }
            _floatingMenuWin = null;
        }
        bool autoOn = Win32Native.IsAutoStartEnabled(WinForms.Application.ExecutablePath);
        var s = _settings.Get();
        bool menuDark = s.dockOpacity < 0.30 || UiHelpers.SurfaceLuminance(s.dockColor, System.Windows.Media.Colors.Black) < 0.55;
        var entries = new UiHelpers.FloatingMenuEntry[]
        {
            new("打开应用网格", ShowGrid),
            new("扫描文件夹添加应用…", () => _ = RunScanDialogAsync()),
            new("设置…", OpenSettings),
            new("刷新图标", () => { _apps.InvalidateAll(); BroadcastAppsMutated(); }),
            new("把 Dock 拉回屏幕底部", () =>
            {
                if (_settings.Get().hideDock)
                {
                    var next = _settings.Set(new JsonObject { ["hideDock"] = false });
                    OnSettingsBroadcast(next);
                }
                ResetDockPosition();
            }),
            new(null, IsSeparator: true),
            new("隐藏浮动 Dock 栏", () =>
            {
                var next = _settings.Set(new JsonObject { ["hideDock"] = !s.hideDock });
                OnSettingsBroadcast(next);
            }, Checked: s.hideDock),
            new("开机自启", () => Win32Native.SetAutoStart(!autoOn, WinForms.Application.ExecutablePath), Checked: autoOn),
            new(null, IsSeparator: true),
            new("重启 DockPad", () => { Program.RestartRequested = true; Quit(); }),
            new("退出", Quit, Danger: true),
        };
        _floatingMenuWin = UiHelpers.ShowModernFloatingMenu(entries, dark: menuDark);
        _floatingMenuWin.Closed += (_, _) => _floatingMenuWin = null;
    }

    private void MakeTray()
    {
        Icon ico = SystemIcons.Application;
        try
        {
            var p = Path.Combine(AppContext.BaseDirectory, "icon.ico");
            if (File.Exists(p)) ico = new Icon(p, 32, 32);
            else ico = Icon.ExtractAssociatedIcon(WinForms.Application.ExecutablePath) ?? SystemIcons.Application;
        }
        catch { }

        _tray = new WinForms.NotifyIcon
        {
            Icon = ico,
            Text = "DockPad",
            Visible = true,
        };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) _dockWin.Dispatcher.BeginInvoke(ToggleGrid);
            else if (e.Button == WinForms.MouseButtons.Right) _dockWin.Dispatcher.BeginInvoke(ShowDockModernMenu);
        };
    }

    private void NotifyBalloon(string body)
    {
        if (_tray == null || string.IsNullOrWhiteSpace(body)) return;
        try { _tray.ShowBalloonTip(2500, "DockPad", body, WinForms.ToolTipIcon.None); } catch { }
    }

    // ---- 单实例唤醒 ----
    private void StartWakePipeServer()
    {
        _ = Task.Run(async () =>
        {
            while (!_pipeCts.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream("DockPadWakePipe", PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(_pipeCts.Token);
                    using var sr = new StreamReader(server, Encoding.UTF8);
                    var msg = (await sr.ReadToEndAsync()).Trim();
                    DateTime clickUtc = DateTime.UtcNow;
                    if (msg.StartsWith("toggle:", StringComparison.OrdinalIgnoreCase) && long.TryParse(msg[7..], out var ms))
                        clickUtc = DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
                    _ = _dockWin.Dispatcher.BeginInvoke(() =>
                    {
                        if (!_settings.Get().hideDock && !_dockWin.IsVisible) _dockWin.Show();
                        ToggleGridFromTaskbar(clickUtc);
                    });
                }
                catch { await Task.Delay(200); }
            }
        });
    }

    public void Quit()
    {
        _settings.PersistNow();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _pipeCts.Cancel();
        UnregisterAllShortcuts();
        _dodgeTimer.Stop();
        _autoHideTimer.Stop();
        _procTimer.Stop();
        _tipTimer.Stop();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        try { _floatingMenuWin?.Close(); } catch { }
        _previewWin?.Close();
        _settingsWin?.Close();
        _gridWin?.Close();
        _dockWin?.Close();
        System.Windows.Application.Current?.Shutdown();
    }
}
