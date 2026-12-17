using System.Diagnostics;
using System.Drawing;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace DockPad;

internal sealed class DockApp : ApplicationContext
{
    private const int DockHW = 780, DockHH = 100, DockVW = 100, DockVMinH = 300, TaskbarH = 48;

    private readonly SettingsStore _settings = new();
    private readonly AppService _apps = new();
    private readonly string _baseDir = AppContext.BaseDirectory;
    private readonly string _rendererDir;
    private readonly string _preloadScript;

    private CoreWebView2Environment? _wvEnv;
    private WebWindow? _dockWin;
    private WebWindow? _gridWin;
    private WebWindow? _previewWin;
    private WebWindow? _settingsWin;
    private NotifyIcon? _tray;

    private string _dockOrient = "h";
    private bool _orientBusy;
    private DateTime _orientChangedAt = DateTime.MinValue;
    private int _dockContentH;

    private bool _dockDodged;
    private DateTime _dockDodgeHold = DateTime.MinValue;
    private int _dockDodgeBaseY;
    private bool _dockAutoHidden;
    private Rectangle? _dockRestoreBounds;
    private DateTime _dockLastHoverAt = DateTime.MinValue;

    private Rectangle? _gridAnchor;
    private (int r, int b) _panelPad;
    private bool _gridClosing;
    private bool _nativeDialogOpen;
    private bool _pickPending;
    private TaskCompletionSource<List<ScanCandidate>?>? _pickTcs;
    private DateTime _settingsClosedAt = DateTime.MinValue;

    private readonly System.Windows.Forms.Timer _dodgeTimer = new() { Interval = 90 };
    private readonly System.Windows.Forms.Timer _autoHideTimer = new() { Interval = 110 };
    private readonly System.Windows.Forms.Timer _tipTimer = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer _gridIdleTimer = new() { Interval = 90_000 };
    private readonly System.Windows.Forms.Timer _previewIdleTimer = new() { Interval = 120_000 };
    private readonly System.Windows.Forms.Timer _dockMoveTimer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer _gridCloseTimer = new() { Interval = 450 };
    private readonly System.Windows.Forms.Timer _panelPadTimer = new() { Interval = 1400 };
    private DateTime _tipShownAt = DateTime.MinValue;
    private int _tipMaxMs = 12000;

    private readonly Dictionary<string, string> _activeShortcuts = new();
    private readonly Dictionary<int, Action> _hotkeyActions = new();
    private readonly CancellationTokenSource _pipeCts = new();

    public DockApp()
    {
        _rendererDir = Path.Combine(_baseDir, "renderer");
        _preloadScript = File.ReadAllText(Path.Combine(_baseDir, "preload-wv2.js"));

        _dockMoveTimer.Tick += (_, _) => { _dockMoveTimer.Stop(); OnDockMoveEnd(); };
        _dodgeTimer.Tick += (_, _) => PollTaskbarDodge();
        _autoHideTimer.Tick += (_, _) => TickAutoHide();
        _tipTimer.Tick += (_, _) => TickTipCursor();
        _gridIdleTimer.Tick += (_, _) => OnGridIdleDestroy();
        _previewIdleTimer.Tick += (_, _) => OnPreviewIdleDestroy();
        _gridCloseTimer.Tick += (_, _) => { _gridCloseTimer.Stop(); FinishGridClose(); };
        _panelPadTimer.Tick += (_, _) => { _panelPadTimer.Stop(); RestorePanelBounds(); };

        // 必须等 Application.Run() 建立 WinForms UI 消息循环后再启动 async，
        // 否则 await 续体会落到后台线程池线程，导致 NotifyIcon 和窗口消息泵异常
        var bootTimer = new System.Windows.Forms.Timer { Interval = 10 };
        bootTimer.Tick += async (_, _) =>
        {
            bootTimer.Stop();
            bootTimer.Dispose();
            await StartAsync();
        };
        bootTimer.Start();
    }

    private async Task StartAsync()
    {
        try
        {
            MakeTray();
            var userData = Path.Combine(DataPaths.UserDataDir, "wv2-profile");
            var opts = new CoreWebView2EnvironmentOptions();
            if (_settings.Get().lowGpu) opts.AdditionalBrowserArguments = "--disable-gpu";
            _wvEnv = await CoreWebView2Environment.CreateAsync(null, userData, opts);

            await CreateDockAsync();
            RegisterShortcuts();
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _dodgeTimer.Start();
            _autoHideTimer.Start();
            StartWakePipeServer();
        }
        catch { }
    }

    // ---- 单实例唤醒管道 ----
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
                    _ = await sr.ReadToEndAsync();
                    if (_dockWin != null && !_dockWin.IsDisposed)
                    {
                        _dockWin.BeginInvoke(() =>
                        {
                            if (_dockWin != null && !_dockWin.IsDisposed)
                            {
                                if (!_dockWin.Visible) _dockWin.Show();
                                _dockWin.MoveTop();
                            }
                            _ = ShowGridAsync(null);
                        });
                    }
                }
                catch { await Task.Delay(200); }
            }
        });
    }

    // ---- 窗口创建 ----
    private static bool AreaLooksSane(Rectangle a) => a.Width >= 200 && a.Height >= 200;

    private (int x, int y, string orient)? LoadDockPos()
    {
        try
        {
            var raw = DataPaths.ReadTextSafe(DataPaths.UserFile("dock-pos.json"));
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var obj = JsonNode.Parse(raw) as JsonObject;
            if (obj == null) return null;
            int x = obj["x"]?.GetValue<int>() ?? 0;
            int y = obj["y"]?.GetValue<int>() ?? 0;
            string o = obj["orient"]?.ToString() ?? "h";
            bool ok = Screen.AllScreens.Any(s => x + 40 >= s.Bounds.Left && x + 40 <= s.Bounds.Right && y + 20 >= s.Bounds.Top && y + 20 <= s.Bounds.Bottom);
            return ok ? (x, y, o) : null;
        }
        catch { return null; }
    }

    private void SaveDockPos(int x, int y, string? orient = null)
    {
        DataPaths.WriteJsonAtomic(DataPaths.UserFile("dock-pos.json"), new { x, y, orient = orient ?? _dockOrient }, indented: false);
    }

    private static bool IsVertical(string o) => o == "left" || o == "right";

    private async Task CreateDockAsync()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        var saved = LoadDockPos();
        _dockOrient = saved != null && IsVertical(saved.Value.orient) ? saved.Value.orient : "h";
        bool pin = _settings.Get().dockOnTop;

        int w = IsVertical(_dockOrient) ? DockVW : DockHW;
        int h = IsVertical(_dockOrient) ? Math.Min(DockVMinH, area.Height - 40) : DockHH;
        int x = saved?.x ?? (area.X + (area.Width - w) / 2);
        int y = saved?.y ?? (area.Y + area.Height - h - 6);
        if (IsVertical(_dockOrient)) _orientChangedAt = DateTime.UtcNow;

        _dockWin = new WebWindow("DockPad", x, y, w, h, pin);
        _dockWin.OnInvoke = HandleInvokeAsync;
        _dockWin.OnSend = HandleSend;
        _dockWin.OnHotkey = HandleHotkey;
        _dockWin.LocationChanged += (_, _) =>
        {
            if (_orientBusy) return;
            HideTipNow();
            _dockMoveTimer.Stop();
            _dockMoveTimer.Start();
        };
        _dockWin.Deactivate += (_, _) => HideTipNow();
        _dockWin.Show();
        await _dockWin.InitAsync(_wvEnv!, _rendererDir, "dock.html", _preloadScript);
        _dockWin.SendEvent("dock-orient", _dockOrient);
        if (!pin) _dockWin.MoveTop();
    }

    private async Task EnsureGridAsync()
    {
        if (_gridWin != null && !_gridWin.IsDisposed) return;
        _panelPad = (0, 0);
        var area = Screen.PrimaryScreen!.WorkingArea;
        int w = Math.Min(1320, Math.Max(760, (int)Math.Round(area.Width * 0.66)));
        int h = Math.Min(860, Math.Max(520, (int)Math.Round(area.Height * 0.70)));
        int px = area.X + (area.Width - w) / 2;
        int py = area.Y + (area.Height - h) / 2;

        try
        {
            var raw = DataPaths.ReadTextSafe(DataPaths.UserFile("panel-pos.json"));
            if (!string.IsNullOrWhiteSpace(raw) && JsonNode.Parse(raw) is JsonObject p)
            {
                int sx = p["x"]?.GetValue<int>() ?? px;
                int sy = p["y"]?.GetValue<int>() ?? py;
                bool onScreen = Screen.AllScreens.Any(s =>
                    sx + w > s.WorkingArea.X + 120 && sx < s.WorkingArea.Right - 120 &&
                    sy + h > s.WorkingArea.Y + 80 && sy < s.WorkingArea.Bottom - 80);
                if (onScreen) { px = sx; py = sy; }
            }
        }
        catch { }

        _gridWin = new WebWindow("DockPad", px, py, w, h, topMost: true);
        _gridWin.OnInvoke = HandleInvokeAsync;
        _gridWin.OnSend = HandleSend;
        _gridWin.LocationChanged += (_, _) => SavePanelPos();
        _gridWin.Deactivate += (_, _) =>
        {
            if (!_settings.Get().closeOnBlur) return;
            var t = new System.Windows.Forms.Timer { Interval = 260 };
            t.Tick += (_, _) =>
            {
                t.Stop(); t.Dispose();
                if (_gridWin == null || _gridWin.IsDisposed || !_gridWin.Visible) return;
                if (_nativeDialogOpen || _pickPending) return;
                if (_settingsWin != null && !_settingsWin.IsDisposed && _settingsWin.Visible) return;
                if (Form.ActiveForm == _gridWin) return;
                HideGridAnimated();
            };
            t.Start();
        };

        _gridWin.Show();
        await _gridWin.InitAsync(_wvEnv!, _rendererDir, "grid.html", _preloadScript);
    }

    private void SavePanelPos()
    {
        if (_gridWin == null || _gridWin.IsDisposed) return;
        DataPaths.WriteJsonAtomic(DataPaths.UserFile("panel-pos.json"), new { x = _gridWin.Left, y = _gridWin.Top }, indented: false);
    }

    private async Task ShowGridAsync(Rectangle? anchor)
    {
        _gridCloseTimer.Stop();
        _gridClosing = false;
        _gridIdleTimer.Stop();

        await EnsureGridAsync();
        if (_gridWin == null || _gridWin.IsDisposed) return;

        var a = anchor ?? _gridAnchor;
        var baseB = BasePanelBounds();
        _gridWin.SendEvent("grid-opening", a.HasValue
            ? new { x = a.Value.X + a.Value.Width / 2, y = a.Value.Y + a.Value.Height / 2, padR = 0, padB = 0, w = baseB.Width, h = baseB.Height }
            : null);

        HideTipNow();
        if (!_gridWin.Visible) _gridWin.Show();
        _gridWin.Activate();
        _gridWin.MoveTop();
        Win32Native.SetForegroundWindow(_gridWin.Handle);
        _panelPadTimer.Stop();
        _panelPadTimer.Start();
    }

    private void HideGridAnimated()
    {
        if (_gridWin == null || _gridWin.IsDisposed || !_gridWin.Visible || _gridClosing || _pickPending) return;
        _gridClosing = true;
        SavePanelPos();
        var a = _gridAnchor;
        var baseB = BasePanelBounds();
        _gridWin.SendEvent("grid-closing", a.HasValue
            ? new { x = a.Value.X + a.Value.Width / 2, y = a.Value.Y + a.Value.Height / 2, padR = 0, padB = 0, w = baseB.Width, h = baseB.Height }
            : null);
        _gridCloseTimer.Stop();
        _gridCloseTimer.Start();
    }

    private static double DpiScale(WebWindow? w) => (w != null && !w.IsDisposed && w.DeviceDpi > 0 ? w.DeviceDpi : 96) / 96.0;

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_dockWin == null || _dockWin.IsDisposed) return;
        try
        {
            _dockWin.BeginInvoke(() =>
            {
                if (_dockWin == null || _dockWin.IsDisposed) return;
                var b = _dockWin.Bounds;
                var area = Screen.FromRectangle(b).WorkingArea;
                if (!AreaLooksSane(area)) return;
                int x = b.X, y = b.Y;
                if (IsVertical(_dockOrient))
                {
                    x = _dockOrient == "left" ? area.X + 2 : area.Right - b.Width - 2;
                    y = Math.Clamp(y, area.Y, area.Bottom - 60);
                }
                else
                {
                    x = Math.Clamp(x, area.X - b.Width + 120, area.Right - 120);
                    y = Math.Clamp(y, area.Y, area.Bottom - 48);
                }
                if (x != b.X || y != b.Y)
                {
                    _orientBusy = true;
                    _dockWin.Location = new Point(x, y);
                    SaveDockPos(x, y, _dockOrient);
                    ResetOrientBusySoon(200);
                }
            });
        }
        catch { }
    }

    private void FinishGridClose()
    {
        _gridClosing = false;
        if (_gridWin != null && !_gridWin.IsDisposed && _gridWin.Visible)
        {
            _gridWin.Hide();
            // 隐藏后立即挂起渲染进程释放内存，90 秒后再彻底销毁
            _ = _gridWin.SuspendAsync();
        }
        RestorePanelBounds();
        _gridIdleTimer.Stop();
        _gridIdleTimer.Start();
    }

    private void OnGridIdleDestroy()
    {
        _gridIdleTimer.Stop();
        if (_gridWin == null || _gridWin.IsDisposed || _gridWin.Visible || _gridClosing || _pickPending) return;
        SavePanelPos();
        _gridWin.Dispose();
        _gridWin = null;
    }

    private Rectangle BasePanelBounds()
    {
        if (_gridWin == null || _gridWin.IsDisposed) return Rectangle.Empty;
        return new Rectangle(_gridWin.Left, _gridWin.Top, _gridWin.Width - _panelPad.r, _gridWin.Height - _panelPad.b);
    }

    private void RestorePanelBounds()
    {
        if (_gridWin == null || _gridWin.IsDisposed || (_panelPad.r == 0 && _panelPad.b == 0)) return;
        var b = BasePanelBounds();
        _panelPad = (0, 0);
        _gridWin.Bounds = b;
    }

    // ---- 预览气泡 ----
    private async Task EnsurePreviewAsync()
    {
        _previewIdleTimer.Stop();
        if (_previewWin != null && !_previewWin.IsDisposed) return;
        _previewWin = new WebWindow("DockPad", 0, 0, 380, 252, topMost: true, noActivate: true, clickThrough: true);
        _previewWin.Show();
        await _previewWin.InitAsync(_wvEnv!, _rendererDir, "preview.html", _preloadScript);
        _previewWin.Hide();
    }

    private async Task<bool> ShowTipCardAsync(string url, string label, int anchorX, int anchorY, int textW)
    {
        if (_dockWin == null || _dockWin.IsDisposed) return false;
        await EnsurePreviewAsync();
        if (_previewWin == null || _previewWin.IsDisposed) return false;

        double s = DpiScale(_dockWin);
        int pxAnchorX = (int)Math.Round(anchorX * s);
        int pxAnchorY = (int)Math.Round(anchorY * s);
        int est = label.Sum(ch => ch > 255 ? 13 : 7);
        int w = (int)Math.Round((!string.IsNullOrEmpty(url) ? 380 : Math.Clamp((textW > 0 ? textW : est) + 22, 64, 320)) * s);
        int h = (int)Math.Round((!string.IsNullOrEmpty(url) ? 252 : 30) * s);
        int gap = (int)Math.Round((!string.IsNullOrEmpty(url) ? 8 : 16) * s);

        var db = _dockWin.Bounds;
        var area = Screen.FromRectangle(db).WorkingArea;
        int x, y;
        if (IsVertical(_dockOrient))
        {
            x = _dockOrient == "left" ? db.Right + gap : db.Left - w - gap;
            y = (pxAnchorY > 0 ? pxAnchorY : db.Top + db.Height / 2) - h / 2;
        }
        else
        {
            x = pxAnchorX - w / 2;
            y = db.Top - h - gap;
            if (y < area.Top + 8) y = db.Bottom + gap;
        }
        x = Math.Clamp(x, area.Left + 8, area.Right - w - 8);
        y = Math.Clamp(y, area.Top + 8, area.Bottom - h - 8);

        _previewWin.Bounds = new Rectangle(x, y, w, h);
        _previewWin.SendEvent("preview-src", new { src = url, name = label });
        _previewWin.Show();
        _previewWin.MoveTop();

        _tipShownAt = DateTime.UtcNow;
        _tipMaxMs = !string.IsNullOrEmpty(url) ? 25000 : 12000;
        _tipTimer.Start();
        return true;
    }

    private void TickTipCursor()
    {
        if (_previewWin == null || _previewWin.IsDisposed || !_previewWin.Visible) { _tipTimer.Stop(); return; }
        bool expired = (DateTime.UtcNow - _tipShownAt).TotalMilliseconds > _tipMaxMs;
        bool inside = false;
        if (_dockWin != null && !_dockWin.IsDisposed)
        {
            var db = _dockWin.Bounds;
            var p = Cursor.Position;
            inside = p.X >= db.Left - 10 && p.X <= db.Right + 10 && p.Y >= db.Top - 6 && p.Y <= db.Bottom + 6;
        }
        if (inside && !expired) return;
        HideTipNow();
    }

    private void HideTipNow()
    {
        _tipTimer.Stop();
        if (_previewWin != null && !_previewWin.IsDisposed && _previewWin.Visible)
        {
            _previewWin.Hide();
            _previewIdleTimer.Stop();
            _previewIdleTimer.Start();
        }
    }

    private void OnPreviewIdleDestroy()
    {
        _previewIdleTimer.Stop();
        if (_previewWin == null || _previewWin.IsDisposed || _previewWin.Visible) return;
        _previewWin.Dispose();
        _previewWin = null;
    }

    // ---- 设置窗口 ----
    private async Task OpenSettingsAsync()
    {
        if (_settingsWin != null && !_settingsWin.IsDisposed)
        {
            _settingsWin.Show();
            _settingsWin.Activate();
            return;
        }
        var area = Screen.PrimaryScreen!.WorkingArea;
        int w = 472, h = Math.Min(870, area.Height - 80);
        int x = area.X + (area.Width - w) / 2;
        int y = area.Y + (area.Height - h) / 2;

        _settingsWin = new WebWindow("DockPad 设置", x, y, w, h, topMost: true);
        _settingsWin.OnInvoke = HandleInvokeAsync;
        _settingsWin.OnSend = HandleSend;
        _settingsWin.Deactivate += (_, _) =>
        {
            var t = new System.Windows.Forms.Timer { Interval = 80 };
            t.Tick += (_, _) =>
            {
                t.Stop(); t.Dispose();
                if (_settingsWin == null || _settingsWin.IsDisposed || _nativeDialogOpen) return;
                if (Form.ActiveForm == _settingsWin) return;
                CloseSettingsWindow();
            };
            t.Start();
        };
        _settingsWin.Show();
        await _settingsWin.InitAsync(_wvEnv!, _rendererDir, "settings.html", _preloadScript);
        _settingsWin.Activate();
    }

    private void CloseSettingsWindow()
    {
        if (_settingsWin == null || _settingsWin.IsDisposed) return;
        _settingsWin.Hide();
        _settingsWin.Dispose();
        _settingsWin = null;
        _settingsClosedAt = DateTime.UtcNow;
    }

    // ---- Dock 吸附 / 任务栏让位 / 自动隐藏 ----
    private void ApplyDockOrient(string orient)
    {
        if (_dockWin == null || _dockWin.IsDisposed) return;
        var b = _dockWin.Bounds;
        var area = Screen.FromRectangle(b).WorkingArea;
        if (!AreaLooksSane(area)) return;

        int w, h, x, y;
        if (orient == "h")
        {
            w = DockHW; h = DockHH;
            x = Math.Clamp(b.X + b.Width / 2 - w / 2, area.X + 8, area.Right - w - 8);
            y = Math.Clamp(b.Y + b.Height / 2 - h / 2, area.Y, area.Bottom - h - 6);
        }
        else
        {
            w = DockVW;
            h = Math.Min(Math.Max(_dockContentH + 24, DockVMinH), area.Height - 40);
            x = orient == "left" ? area.X + 2 : area.Right - w - 2;
            y = area.Y + (area.Height - h) / 2;
        }
        _orientBusy = true;
        _dockOrient = orient;
        _orientChangedAt = DateTime.UtcNow;
        _dockWin.Bounds = new Rectangle(x, y, w, h);
        _dockWin.SendEvent("dock-orient", orient);
        SaveDockPos(x, y, orient);
        ResetOrientBusySoon(320);
    }

    private void OnDockMoveEnd()
    {
        if (_dockWin == null || _dockWin.IsDisposed || _orientBusy) return;
        if (DateTime.UtcNow < _dockDodgeHold) return;
        if (_dockDodged) { RestoreDockDodge(); return; }

        var b = _dockWin.Bounds;
        var area = Screen.FromRectangle(b).WorkingArea;
        if (!AreaLooksSane(area)) return;

        int snap = Math.Max(0, _settings.Get().snapEdge);
        string target = "h";
        if (snap > 0 && b.Left <= area.Left + snap) target = "left";
        else if (snap > 0 && b.Right >= area.Right - snap) target = "right";
        if (target != _dockOrient) { ApplyDockOrient(target); return; }

        int x = b.X, y = b.Y;
        if (_dockOrient == "left") x = area.X + 2;
        else if (_dockOrient == "right") x = area.Right - b.Width - 2;
        else x = Math.Clamp(x, area.X - b.Width + 120, area.Right - 120);
        y = Math.Clamp(y, area.Y - 24, area.Bottom - 48);

        if (x != b.X || y != b.Y)
        {
            _orientBusy = true;
            _dockWin.Location = new Point(x, y);
            ResetOrientBusySoon(200);
        }
        SaveDockPos(x, y, _dockOrient);
        _dockWin.SendEvent("dock-moved");
    }

    private void ResetDockPosition()
    {
        if (_dockWin == null || _dockWin.IsDisposed) return;
        var area = Screen.PrimaryScreen!.WorkingArea;
        int x = area.X + (area.Width - DockHW) / 2;
        int y = area.Bottom - DockHH - 6;
        _orientBusy = true;
        _dockOrient = "h";
        _dockWin.Bounds = new Rectangle(x, y, DockHW, DockHH);
        _dockWin.SendEvent("dock-orient", "h");
        SaveDockPos(x, y, "h");
        ResetOrientBusySoon(320);
    }

    private void ResetOrientBusySoon(int ms)
    {
        var t = new System.Windows.Forms.Timer { Interval = ms };
        t.Tick += (_, _) => { t.Stop(); t.Dispose(); _orientBusy = false; };
        t.Start();
    }

    private void PollTaskbarDodge()
    {
        if (Win32Native.IsFullScreenAppActive()) return;
        if (_dockWin == null || _dockWin.IsDisposed || !_dockWin.Visible || _settings.Get().autoHide || _dockOrient != "h")
        {
            if (_dockDodged) RestoreDockDodge();
            return;
        }
        var b = _dockWin.Bounds;
        var scr = Screen.FromRectangle(b);
        var area = scr.Bounds;
        var wa = scr.WorkingArea;
        if (wa.Top > area.Top + 4 || wa.Left > area.Left + 4 || wa.Width < area.Width - 4 || wa.Bottom < area.Bottom - 4)
        {
            if (_dockDodged) RestoreDockDodge();
            return;
        }
        int baseY = _dockDodged ? _dockDodgeBaseY : b.Y;
        int gap = area.Bottom - (baseY + b.Height);
        if (gap < -2 || gap > 28) { if (_dockDodged) RestoreDockDodge(); return; }

        var p = Cursor.Position;
        if (b.Contains(p)) return;
        bool nearBottom = p.Y >= area.Bottom - 3 && p.X >= area.Left && p.X <= area.Right;
        if (nearBottom && !_dockDodged)
        {
            _dockDodgeBaseY = b.Y;
            _dockDodged = true;
            _dockDodgeHold = DateTime.UtcNow.AddMilliseconds(900);
            _orientBusy = true;
            _dockWin.Location = new Point(b.X, b.Y - TaskbarH);
            ResetOrientBusySoon(260);
            _dockWin.SendEvent("dock-moved");
        }
        else if (_dockDodged && p.Y < area.Bottom - TaskbarH - 10)
        {
            RestoreDockDodge();
            _dockWin.SendEvent("dock-moved");
        }
    }

    private void RestoreDockDodge()
    {
        if (!_dockDodged) return;
        _dockDodged = false;
        if (_dockWin == null || _dockWin.IsDisposed) return;
        var b = _dockWin.Bounds;
        var area = Screen.FromRectangle(b).Bounds;
        _orientBusy = true;
        _dockWin.Location = new Point(b.X, Math.Min(_dockDodgeBaseY, area.Bottom - b.Height - 2));
        ResetOrientBusySoon(240);
    }

    private void TickAutoHide()
    {
        if (Win32Native.IsFullScreenAppActive()) return;
        if (_dockWin == null || _dockWin.IsDisposed) return;
        if (_dockLastHoverAt == DateTime.MinValue) _dockLastHoverAt = DateTime.UtcNow;
        var s = _settings.Get();
        if (!s.autoHide || IsVertical(_dockOrient))
        {
            if (_dockAutoHidden) RevealDock();
            return;
        }
        var area = Screen.PrimaryScreen!.WorkingArea;
        var rect = _dockAutoHidden && _dockRestoreBounds.HasValue ? _dockRestoreBounds.Value : _dockWin.Bounds;
        var p = Cursor.Position;
        bool over = p.X >= rect.Left - 2 && p.X <= rect.Right + 2 && p.Y >= rect.Top - 2 && p.Y <= rect.Bottom + 2;
        if (over) { _dockLastHoverAt = DateTime.UtcNow; if (_dockAutoHidden) RevealDock(); return; }
        if (_dockAutoHidden)
        {
            if (p.Y >= area.Bottom - 8 && p.X >= rect.Left && p.X <= rect.Right) RevealDock();
            return;
        }
        if ((DateTime.UtcNow - _dockLastHoverAt).TotalMilliseconds > s.autoHideDelay)
        {
            _dockRestoreBounds = _dockWin.Bounds;
            _dockAutoHidden = true;
            HideTipNow();
            _orientBusy = true;
            _dockWin.Location = new Point(rect.X, rect.Bottom + 12);
            ResetOrientBusySoon(220);
        }
    }

    private void RevealDock()
    {
        if (!_dockAutoHidden || _dockWin == null || _dockWin.IsDisposed || !_dockRestoreBounds.HasValue) return;
        _dockAutoHidden = false;
        _orientBusy = true;
        _dockWin.Bounds = _dockRestoreBounds.Value;
        ResetOrientBusySoon(220);
    }

    // ---- 全局快捷键 ----
    private void UnregisterAllShortcuts()
    {
        if (_dockWin == null || _dockWin.IsDisposed) return;
        foreach (var id in _hotkeyActions.Keys) Win32Native.UnregisterHotKey(_dockWin.Handle, id);
        _hotkeyActions.Clear();
        _activeShortcuts.Clear();
    }

    private Dictionary<string, string> RegisterShortcuts()
    {
        UnregisterAllShortcuts();
        if (_dockWin == null || _dockWin.IsDisposed) return new();
        var conf = _settings.Get();
        var defs = new (int id, string name, string custom, string[] fallbacks, Action run)[]
        {
            (1, "panel", conf.hotkeyPanel, new[] { "Control+Alt+Space", "Control+Shift+Space", "Control+Alt+D" }, () => ToggleGrid(null)),
            (2, "settings", conf.hotkeySettings, new[] { "Control+Alt+S", "Control+Shift+S", "Control+Alt+O" }, () => _ = OpenSettingsAsync()),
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
                    Win32Native.RegisterHotKey(_dockWin.Handle, d.id, mods, vk))
                {
                    _hotkeyActions[d.id] = d.run;
                    _activeShortcuts[d.name] = accel;
                    break;
                }
            }
        }
        return new Dictionary<string, string>(_activeShortcuts);
    }

    private void HandleHotkey(int id)
    {
        if (_hotkeyActions.TryGetValue(id, out var act)) act();
    }

    // ---- 托盘菜单 ----
    private ContextMenuStrip BuildMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.Add("打开应用网格", null, (_, _) => _ = ShowGridAsync(null));
        m.Items.Add("扫描文件夹添加应用…", null, (_, _) => _ = RunScanDialogAsync());
        m.Items.Add("设置…", null, (_, _) => _ = OpenSettingsAsync());
        m.Items.Add("刷新图标", null, (_, _) => { _apps.InvalidateAll(); BroadcastAppsReset(); });
        m.Items.Add("把 Dock 拉回屏幕底部", null, (_, _) => ResetDockPosition());
        m.Items.Add(new ToolStripSeparator());
        var autoItem = new ToolStripMenuItem("开机自启")
        {
            CheckOnClick = true,
            Checked = !string.IsNullOrEmpty(Win32Native.GetAutoStartRaw()),
        };
        autoItem.Click += (_, _) => Win32Native.SetAutoStart(autoItem.Checked, Application.ExecutablePath);
        m.Items.Add(autoItem);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("重启 DockPad", null, (_, _) => RestartApp());
        m.Items.Add("退出", null, (_, _) => QuitApp());
        return m;
    }

    private void NotifyBalloon(string body)
    {
        if (_tray == null || string.IsNullOrWhiteSpace(body)) return;
        try { _tray.ShowBalloonTip(2500, "DockPad", body, ToolTipIcon.None); } catch { }
    }

    private void RestartApp()
    {
        Program.RestartRequested = true;
        QuitApp();
    }

    private void MakeTray()
    {
        Icon trayIcon = SystemIcons.Application;
        try
        {
            var icoPath = Path.Combine(_baseDir, "icon.ico");
            if (File.Exists(icoPath)) trayIcon = new Icon(icoPath, 32, 32);
            else trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        }
        catch
        {
            try { trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application; }
            catch { }
        }
        _tray = new NotifyIcon
        {
            Icon = trayIcon,
            Text = "DockPad",
            ContextMenuStrip = BuildMenu(),
            Visible = true,
        };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ToggleGrid(null); };
    }

    private void BroadcastAppsReset()
    {
        _dockWin?.SendEvent("apps-reset");
        _gridWin?.SendEvent("apps-reset");
    }

    private void BroadcastSettings(SettingsModel s)
    {
        _dockWin?.SendEvent("settings-changed", s);
        _gridWin?.SendEvent("settings-changed", s);
        _settingsWin?.SendEvent("settings-changed", s);
    }

    private void ToggleGrid(Rectangle? anchor)
    {
        if (_gridWin != null && !_gridWin.IsDisposed && _gridWin.Visible) HideGridAnimated();
        else _ = ShowGridAsync(anchor);
    }

    // ---- 交互勾选清单 ----
    private async Task<List<ScanCandidate>?> PickAppsInteractiveAsync(List<ScanCandidate> candidates, bool preferReplace)
    {
        if (_settingsWin != null && !_settingsWin.IsDisposed) CloseSettingsWindow();
        if (_gridWin == null || _gridWin.IsDisposed || !_gridWin.Visible) await ShowGridAsync(null);
        if (_gridWin == null || _gridWin.IsDisposed) return null;

        _pickPending = true;
        _pickTcs?.TrySetResult(null);
        _pickTcs = new TaskCompletionSource<List<ScanCandidate>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Task.Delay(120);
            _gridWin.Activate();
            _gridWin.MoveTop();
            var cJson = JsonSerializer.Serialize(candidates);
            var oJson = JsonSerializer.Serialize(new { preferReplace });
            var js = $"window.pickApps ? window.pickApps({cJson}, {oJson}).then(r => window.dockpad._pickResult(r)) : window.dockpad._pickResult(null)";
            await _gridWin.EvalAsync(js);
            var winner = await Task.WhenAny(_pickTcs.Task, Task.Delay(TimeSpan.FromMinutes(10)));
            return winner == _pickTcs.Task ? await _pickTcs.Task : null;
        }
        catch { return null; }
        finally { _pickPending = false; _pickTcs = null; }
    }

    private async Task<object> RunScanDialogAsync()
    {
        _nativeDialogOpen = true;
        string? folder = null;
        try
        {
            using var dlg = new FolderBrowserDialog { Description = "选择要扫描的文件夹（会递归查找其中的 .exe）" };
            if (dlg.ShowDialog() == DialogResult.OK) folder = dlg.SelectedPath;
        }
        finally { _nativeDialogOpen = false; }
        if (string.IsNullOrEmpty(folder)) return new { ok = false, canceled = true };

        var plan = _apps.Library.PlanAppsFromFolder(folder);
        if (!plan.ok) return new { ok = false, error = plan.error ?? "扫描失败" };
        var cands = plan.picked.Concat(plan.conflicts).ToList();
        if (cands.Count == 0) return new { ok = true, scanned = plan.scanned, added = 0, duplicate = 0 };

        var chosen = await PickAppsInteractiveAsync(cands, plan.picked.Count == 0);
        if (chosen == null || chosen.Count == 0) return new { ok = false, canceled = true };

        var outRes = _apps.Library.AddPickedApps(chosen);
        foreach (var (o, n) in outRes.migrated) _apps.MigratePath(o, n);
        if (outRes.added > 0 || outRes.replaced > 0)
        {
            _apps.InvalidateCache(); BroadcastAppsReset();
            NotifyBalloon($"扫描完成：新增 {outRes.added} 个" + (outRes.replaced > 0 ? $"，替换 {outRes.replaced} 个" : ""));
        }
        return new { ok = true, scanned = plan.scanned, added = outRes.added, replaced = outRes.replaced, duplicate = outRes.duplicate };
    }

    private async Task<object> RunImportFolderAsync()
    {
        _nativeDialogOpen = true;
        string? folder = null;
        try
        {
            using var dlg = new FolderBrowserDialog { Description = "选择要导入的文件夹（会递归扫描 .lnk / .url）" };
            if (Directory.Exists(LibraryStore.LegacyDir)) dlg.InitialDirectory = LibraryStore.LegacyDir;
            if (dlg.ShowDialog() == DialogResult.OK) folder = dlg.SelectedPath;
        }
        finally { _nativeDialogOpen = false; }
        if (string.IsNullOrEmpty(folder)) return new { ok = false, canceled = true };

        var plan = _apps.Library.PlanImportFolder(folder);
        if (!plan.ok) return new { ok = false, error = plan.error ?? "导入失败" };
        var cands = plan.files.Concat(plan.conflicts).ToList();
        if (cands.Count == 0) return new { ok = true, added = 0 };

        var chosen = await PickAppsInteractiveAsync(cands, plan.files.Count == 0);
        if (chosen == null || chosen.Count == 0) return new { ok = false, canceled = true };

        var outRes = _apps.Library.ImportPicked(chosen);
        foreach (var (o, n) in outRes.migrated) _apps.MigratePath(o, n);
        if (outRes.added > 0 || outRes.replaced > 0)
        {
            _apps.InvalidateCache(); BroadcastAppsReset();
            NotifyBalloon($"导入完成：新增 {outRes.added} 个" + (outRes.replaced > 0 ? $"，替换 {outRes.replaced} 个" : ""));
        }
        return new { ok = true, added = outRes.added, replaced = outRes.replaced };
    }

    // ---- IPC 分发 ----
    private void HandleSend(WebWindow sender, string channel, JsonArray args)
    {
        switch (channel)
        {
            case "open-this-pc":
                try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:MyComputerFolder") { UseShellExecute = true }); } catch { }
                break;
            case "hide-preview": HideTipNow(); break;
            case "show-grid": _ = ShowGridAsync(ParseRect(args, 0)); break;
            case "toggle-grid": ToggleGrid(ParseRect(args, 0)); break;
            case "hide-grid": HideGridAnimated(); break;
            case "grid-anchor":
                var r = ParseRect(args, 0);
                if (r.HasValue) _gridAnchor = r;
                break;
            case "grid-closed": _gridCloseTimer.Stop(); FinishGridClose(); break;
            case "grid-opened": _panelPadTimer.Stop(); RestorePanelBounds(); break;
            case "quit-app": QuitApp(); break;
            case "reload-apps": _apps.InvalidateAll(); BroadcastAppsReset(); break;
            case "dock-resize":
                if (args.Count > 0 && int.TryParse(args[0]?.ToString(), out int hh) && hh > 0 && _dockWin != null && !_dockWin.IsDisposed)
                {
                    _dockContentH = hh;
                    if (IsVertical(_dockOrient))
                    {
                        var b = _dockWin.Bounds;
                        var area = Screen.FromRectangle(b).WorkingArea;
                        int nh = Math.Min(Math.Max(hh + 24, DockVMinH), area.Height - 40);
                        if (Math.Abs(nh - b.Height) >= 4)
                        {
                            bool recent = (DateTime.UtcNow - _orientChangedAt).TotalMilliseconds < 1800;
                            int ny = recent ? area.Y + (area.Height - nh) / 2 : Math.Clamp(b.Y, area.Y, area.Bottom - nh);
                            _orientBusy = true;
                            _dockWin.Bounds = new Rectangle(b.X, ny, b.Width, nh);
                            SaveDockPos(b.X, ny, _dockOrient);
                            ResetOrientBusySoon(260);
                        }
                    }
                }
                break;
            case "open-settings": _ = OpenSettingsAsync(); break;
            case "toggle-settings":
                if (_settingsWin != null && !_settingsWin.IsDisposed && _settingsWin.Visible) CloseSettingsWindow();
                else if (_settingsWin == null && (DateTime.UtcNow - _settingsClosedAt).TotalMilliseconds >= 400) _ = OpenSettingsAsync();
                break;
            case "close-settings": CloseSettingsWindow(); break;
            case "dock-menu": BuildMenu().Show(Cursor.Position); break;
            case "_pick-result":
                if (_pickTcs != null)
                {
                    List<ScanCandidate>? list = null;
                    if (args.Count > 0 && args[0] is JsonArray arr)
                        list = JsonSerializer.Deserialize<List<ScanCandidate>>(arr.ToJsonString());
                    _pickTcs.TrySetResult(list);
                }
                break;
        }
    }

    private async Task<object?> HandleInvokeAsync(WebWindow sender, string channel, JsonArray args, IReadOnlyList<object> additional)
    {
        string S(int i) => i < args.Count ? args[i]?.ToString() ?? "" : "";
        bool B(int i) => i < args.Count && args[i] != null && (args[i]!.GetValueKind() == JsonValueKind.True || bool.TryParse(args[i]!.ToString(), out var b) && b);
        int I(int i) => i < args.Count && args[i] != null && double.TryParse(args[i]!.ToString(), out var d) ? (int)Math.Round(d) : 0;

        switch (channel)
        {
            case "get-apps": return await Task.Run(() => _apps.BuildApps());
            case "get-pinned": return await Task.Run(() => _apps.BuildPinned());
            case "get-groups": return _apps.Library.GetGroups();
            case "rename-app":
                { var r = _apps.Library.Rename(S(0), S(1)); _apps.InvalidateCache(); BroadcastAppsReset(); return r.ok; }
            case "remove-app":
                { var r = _apps.Library.RemoveApp(S(0)); if (r.ok) { _apps.InvalidateCache(); BroadcastAppsReset(); } return new { ok = r.ok, error = r.error }; }
            case "set-app-path":
                { var r = _apps.Library.UpdateAppPath(S(0), S(1)); if (r.ok) { _apps.MigratePath(S(0), S(1)); _apps.InvalidateCache(); BroadcastAppsReset(); } return new { ok = r.ok, error = r.error }; }
            case "desktop-icons":
                { var r = Win32Native.DesktopIcons(S(0) == "query" ? "query" : "toggle"); return new { ok = r.ok, visible = r.visible, error = r.error }; }
            case "save-order":
                { var ps = ParseStrList(args, 0); _apps.Library.SetOrder(ps); _apps.InvalidateCache(); _dockWin?.SendEvent("apps-reset"); return true; }
            case "save-dock-order":
                { _apps.SaveDockOrder(ParseStrList(args, 0)); _dockWin?.SendEvent("apps-reset"); return true; }
            case "save-group-order":
                { _apps.Library.SetGroupOrder(ParseStrList(args, 0)); return true; }
            case "reveal-path":
                return Win32Native.RevealInExplorer(S(0));
            case "window-thumb":
                return await Task.Run(() => _apps.WindowThumbFor(S(0)));
            case "pick-icon":
                _nativeDialogOpen = true;
                try
                {
                    using var dlg = new OpenFileDialog { Title = "选择图标图片", Filter = "图片|*.png;*.ico;*.jpg;*.jpeg;*.webp;*.bmp" };
                    if (dlg.ShowDialog() != DialogResult.OK) return "";
                    var url = _apps.Icons.SaveCustomIconFromFile(S(0), dlg.FileName);
                    if (string.IsNullOrEmpty(url)) return "";
                    _apps.InvalidateCache();
                    BroadcastAppsReset();
                    return url;
                }
                finally { _nativeDialogOpen = false; }
            case "reset-icon":
                _apps.Icons.SetCustomIcon(S(0), ""); _apps.InvalidateCache(); BroadcastAppsReset(); return true;
            case "create-group":
                { var r = _apps.Library.CreateGroup(S(0)); if (r.ok) { _apps.InvalidateCache(); BroadcastAppsReset(); } return new { ok = r.ok, group = r.group, error = r.error }; }
            case "move-to-group":
                { var r = _apps.Library.SetGroup(S(0), S(1)); if (r.ok) { _apps.InvalidateCache(); _dockWin?.SendEvent("apps-reset"); } return new { ok = r.ok, group = r.group, error = r.error }; }
            case "get-locked-groups": return _apps.Library.GetLockedGroups();
            case "set-group-locked":
                { var l = _apps.Library.SetGroupLocked(S(0), B(1)); _gridWin?.SendEvent("apps-reset"); return new { ok = true, locked = l }; }
            case "get-password-groups": return _apps.Library.GetPasswordGroups();
            case "set-group-password":
                { var r = _apps.Library.SetGroupPassword(S(0), S(1)); return new { ok = r.ok, hasPassword = r.hasPassword, error = r.error }; }
            case "verify-group-password": return _apps.Library.VerifyGroupPassword(S(0), S(1));
            case "rename-group":
                { var r = _apps.Library.RenameGroup(S(0), S(1)); if (r.ok) { _apps.InvalidateCache(); BroadcastAppsReset(); } return new { ok = r.ok, group = r.group, moved = r.moved, error = r.error }; }
            case "remove-group":
                { var r = _apps.Library.RemoveGroup(S(0)); if (r.ok) { _apps.InvalidateCache(); BroadcastAppsReset(); } return new { ok = r.ok, movedToRoot = r.moved, error = r.error }; }
            case "get-dock-paths": return _apps.GetDockPaths();
            case "add-to-dock":
                { var ps = _apps.AddToDock(S(0)); BroadcastAppsReset(); return new { ok = true, paths = ps }; }
            case "remove-from-dock":
                { var ps = _apps.RemoveFromDock(S(0)); BroadcastAppsReset(); return new { ok = true, paths = ps }; }
            case "show-preview":
                if (!_settings.Get().hoverPreview) return false;
                var thumb = await Task.Run(() => _apps.WindowThumbFor(S(0)));
                return await ShowTipCardAsync(thumb, S(1), I(2), I(3), I(4));
            case "show-name-tip":
                return await ShowTipCardAsync("", S(0), I(1), I(2), I(3));
            case "launch":
                if (_gridWin != null && !_gridWin.IsDisposed && _gridWin.Visible) HideGridAnimated();
                var target = S(0);
                if (_apps.TouchApp(target))
                    _gridWin?.SendEvent("usage-changed", new { path = target, lastUsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
                try
                {
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    return "";
                }
                catch (Exception ex) { return ex.Message; }
            case "running-procs": return await Task.Run(Win32Native.ListRunningProcs);
            case "activate-app": return Win32Native.ActivateProcessByName(AppService.ExeOf(S(0)));
            case "get-settings": return _settings.Get();
            case "get-shortcuts": return new Dictionary<string, string>(_activeShortcuts);
            case "suspend-shortcuts": UnregisterAllShortcuts(); return true;
            case "resume-shortcuts": return RegisterShortcuts();
            case "set-settings":
                {
                    var prev = _settings.Get();
                    var s = _settings.Set(args.Count > 0 ? args[0] as JsonObject : null);
                    if (s.dockOnTop != prev.dockOnTop && _dockWin != null && !_dockWin.IsDisposed)
                    {
                        _dockWin.TopMost = s.dockOnTop;
                        if (s.dockOnTop) _dockWin.MoveTop();
                    }
                    if (s.hotkeyPanel != prev.hotkeyPanel || s.hotkeySettings != prev.hotkeySettings || s.hotkeyScan != prev.hotkeyScan)
                        RegisterShortcuts();
                    BroadcastSettings(s);
                    return s;
                }
            case "get-autostart": return !string.IsNullOrEmpty(Win32Native.GetAutoStartRaw());
            case "set-autostart": return Win32Native.SetAutoStart(B(0), Application.ExecutablePath);
            case "reset-dock-pos": ResetDockPosition(); return true;
            case "clear-icon-cache": _apps.InvalidateAll(); BroadcastAppsReset(); return true;
            case "library-info": return _apps.GetLibraryInfo();
            case "library-import": return await RunImportFolderAsync();
            case "library-add":
                _nativeDialogOpen = true;
                try
                {
                    using var dlg = new OpenFileDialog { Title = "添加快捷方式", Filter = "快捷方式|*.lnk;*.url", Multiselect = true };
                    if (dlg.ShowDialog() != DialogResult.OK) return new { ok = false, canceled = true };
                    int added = 0; string lastName = "", lastErr = "";
                    foreach (var p in dlg.FileNames)
                    {
                        var r = _apps.Library.AddApp(p);
                        if (r.ok) { added++; lastName = LibraryStore.BaseName(p); }
                        else lastErr = r.error ?? "";
                    }
                    if (added == 0) return new { ok = false, error = string.IsNullOrEmpty(lastErr) ? "没有添加成功" : lastErr };
                    _apps.InvalidateCache(); BroadcastAppsReset();
                    return new { ok = true, added, name = lastName };
                }
                finally { _nativeDialogOpen = false; }
            case "scan-apps": return await RunScanDialogAsync();
            case "import-drop":
                {
                    var realPaths = new List<string>();
                    foreach (var obj in additional)
                    {
                        if (obj is CoreWebView2File f && !string.IsNullOrEmpty(f.Path)) realPaths.Add(f.Path);
                    }
                    if (realPaths.Count == 0)
                    {
                        foreach (var p in ParseStrList(args, 0))
                            if (!p.StartsWith("__wv2_file_")) realPaths.Add(p);
                    }
                    return await HandleImportDropAsync(realPaths);
                }
        }
        return null;
    }

    private async Task<object> HandleImportDropAsync(List<string> paths)
    {
        int added = 0, replaced = 0, skipped = 0;
        var folders = new List<object>();
        var errors = new List<string>();

        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                var plan = _apps.Library.PlanFolderAsGroup(p);
                if (plan.ok && (plan.files.Count > 0 || plan.conflicts.Count > 0))
                {
                    var cands = plan.files.Concat(plan.conflicts).ToList();
                    var chosen = await PickAppsInteractiveAsync(cands, plan.files.Count == 0);
                    if (chosen == null || chosen.Count == 0) { skipped += cands.Count; continue; }
                    var only = chosen.Where(c => !c.replace).Select(c => c.path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var reps = chosen.Where(c => c.replace).Select(c => c.path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var r = _apps.Library.AddFolderAsGroup(p, only, reps);
                    foreach (var (o, n) in r.migrated) _apps.MigratePath(o, n);
                    added += r.added; replaced += r.replaced; skipped += r.skipped;
                    folders.Add(new { name = r.group, added = r.added, replaced = r.replaced, isNewGroup = r.isNewGroup, skipped = r.skipped });
                }
                else
                {
                    var sp = _apps.Library.PlanAppsFromFolder(p);
                    var cands = sp.picked.Concat(sp.conflicts).ToList();
                    if (cands.Count > 0)
                    {
                        var chosen = await PickAppsInteractiveAsync(cands, sp.picked.Count == 0);
                        if (chosen != null && chosen.Count > 0)
                        {
                            var r = _apps.Library.AddPickedApps(chosen);
                            foreach (var (o, n) in r.migrated) _apps.MigratePath(o, n);
                            added += r.added; replaced += r.replaced; skipped += r.duplicate;
                        }
                    }
                }
            }
            else if (File.Exists(p))
            {
                var ext = Path.GetExtension(p).ToLowerInvariant();
                if (ext == ".exe")
                {
                    var r = _apps.Library.AddExeApp(p);
                    if (r.ok) added++; else { skipped++; if (r.error != null) errors.Add(r.error); }
                }
                else
                {
                    var r = _apps.Library.AddApp(p);
                    if (r.ok) added++; else { skipped++; if (r.error != null) errors.Add(r.error); }
                }
            }
        }
        if (added > 0 || replaced > 0)
        {
            _apps.InvalidateCache(); BroadcastAppsReset();
            NotifyBalloon($"已导入：新增 {added} 个" + (replaced > 0 ? $"，替换 {replaced} 个" : ""));
        }
        return new { added, replaced, skipped, folders, errors };
    }

    private static Rectangle? ParseRect(JsonArray args, int idx)
    {
        if (idx >= args.Count || args[idx] is not JsonObject o) return null;
        if (!double.TryParse(o["x"]?.ToString(), out var x) || !double.TryParse(o["y"]?.ToString(), out var y)) return null;
        double.TryParse(o["w"]?.ToString(), out var w);
        double.TryParse(o["h"]?.ToString(), out var h);
        return new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h));
    }

    private static List<string> ParseStrList(JsonArray args, int idx)
    {
        var list = new List<string>();
        if (idx < args.Count && args[idx] is JsonArray a)
            foreach (var n in a) if (n != null) list.Add(n.ToString());
        return list;
    }

    private void QuitApp()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _pipeCts.Cancel();
        UnregisterAllShortcuts();
        _dodgeTimer.Stop();
        _autoHideTimer.Stop();
        _tipTimer.Stop();
        _gridIdleTimer.Stop();
        _previewIdleTimer.Stop();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        _previewWin?.Dispose();
        _settingsWin?.Dispose();
        _gridWin?.Dispose();
        _dockWin?.Dispose();
        ExitThread();
    }
}
