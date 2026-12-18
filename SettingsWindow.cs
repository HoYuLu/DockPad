using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace DockPad;

internal sealed class SettingsWindow : Window
{
    private readonly SettingsStore _store;
    private readonly AppService _apps;
    private readonly Func<Dictionary<string, string>> _getActiveShortcuts;
    private readonly Action _suspendShortcuts;
    private readonly Action _resumeShortcuts;
    private readonly Action<SettingsModel> _onSettingsChanged;
    private readonly Action _onResetPos;
    private readonly Action _onClearIcons;
    private readonly Action _onAppsMutated;
    private readonly Func<Task> _onScanApps;
    private readonly Func<Task> _onImportFolder;
    private readonly Func<Task> _onPickApp;

    private bool _syncing;
    private string? _recordingKey;
    private WpfButton? _recordingBtn;

    private Slider _sDockOpacity = null!, _sIconSize = null!, _sGridIcon = null!, _sPanelOpacity = null!, _sSnapEdge = null!, _sAutoHideDelay = null!;
    private TextBlock _vDockOpacity = null!, _vIconSize = null!, _vGridIcon = null!, _vPanelOpacity = null!, _vSnapEdge = null!, _vAutoHideDelay = null!;
    private Border _cPanel = null!, _cName = null!, _cDock = null!, _cDockBtn = null!;
    private Border _swPreview = null!, _swOnTop = null!, _swAutoHide = null!, _swHideDock = null!, _swCloseBlur = null!, _swAutoStart = null!;
    private WpfButton _pinTaskbarBtn = null!;
    private TextBlock _pinTaskbarHint = null!;
    private Window? _pinGuideWin;
    private readonly Dictionary<string, WpfButton> _hkBtns = new();
    private TextBlock _libInfoText = null!, _libPathText = null!;
    private WpfButton _cleanMissingBtn = null!;
    private readonly Border _toastBorder;
    private readonly TextBlock _toastText;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromMilliseconds(1800) };
    private readonly Style _darkSliderStyle = UiHelpers.MakeModernSliderStyle(dark: true);
    private readonly Style _btnDarkSecondary = UiHelpers.MakeModernButtonStyle("#17FFFFFF", "#28FFFFFF", "#38FFFFFF", "#EFFFFFFF", "#24FFFFFF", 8);
    private readonly Style _btnDarkPrimary = UiHelpers.MakeModernButtonStyle("#D90A84FF", "#FF0A84FF", "#FF006EDC", "#FFFFFFFF", "#FF0A84FF", 8);
    private readonly Style _btnHotkey = UiHelpers.MakeModernButtonStyle("#14FFFFFF", "#26FFFFFF", "#34FFFFFF", "#FFFFFFFF", "#29FFFFFF", 8);
    private readonly Style _btnHotkeyRec = UiHelpers.MakeModernButtonStyle("#380A84FF", "#480A84FF", "#580A84FF", "#FFFFFFFF", "#E60A84FF", 8);

    public SettingsWindow(
        SettingsStore store,
        AppService apps,
        Func<Dictionary<string, string>> getActiveShortcuts,
        Action suspendShortcuts,
        Action resumeShortcuts,
        Action<SettingsModel> onSettingsChanged,
        Action onResetPos,
        Action onClearIcons,
        Action onAppsMutated,
        Func<Task> onScanApps,
        Func<Task> onImportFolder,
        Func<Task> onPickApp)
    {
        _store = store;
        _apps = apps;
        _getActiveShortcuts = getActiveShortcuts;
        _suspendShortcuts = suspendShortcuts;
        _resumeShortcuts = resumeShortcuts;
        _onSettingsChanged = onSettingsChanged;
        _onResetPos = onResetPos;
        _onClearIcons = onClearIcons;
        _onAppsMutated = onAppsMutated;
        _onScanApps = onScanApps;
        _onImportFolder = onImportFolder;
        _onPickApp = onPickApp;

        Title = "DockPad 设置";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = UiHelpers.UiFont;

        UiHelpers.ApplyToolWindowStyle(this);

        var wa = SystemParameters.WorkArea;
        Width = 472;
        Height = Math.Clamp(wa.Height - 72, 480, 820);
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top + (wa.Height - Height) / 2;

        // 标题栏
        var closeBtn = new Border
        {
            Width = 28, Height = 28,
            CornerRadius = new CornerRadius(7),
            Background = System.Windows.Media.Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
            Child = UiHelpers.MakeVectorIcon("M5,5 L14,14 M14,5 L5,14", 10, UiHelpers.Brush(Colors.White, 0.68), 1.8),
        };
        closeBtn.MouseEnter += (_, _) => closeBtn.Background = UiHelpers.Brush(Colors.White, 0.14);
        closeBtn.MouseLeave += (_, _) => closeBtn.Background = System.Windows.Media.Brushes.Transparent;
        closeBtn.MouseLeftButtonDown += (_, e) => e.Handled = true;
        closeBtn.MouseLeftButtonUp += (_, e) => { e.Handled = true; Close(); };

        var titleBar = new DockPanel { Height = 44, LastChildFill = true };
        DockPanel.SetDock(closeBtn, Dock.Right);
        titleBar.Children.Add(closeBtn);
        titleBar.Children.Add(new TextBlock
        {
            Text = "DockPad 设置", FontSize = 13.5, FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(Colors.White, 0.92), VerticalAlignment = VerticalAlignment.Center,
        });
        var titleWrap = new Border
        {
            Padding = new Thickness(18, 0, 14, 0),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.08),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Background = System.Windows.Media.Brushes.Transparent,
            Child = titleBar,
        };
        titleWrap.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };

        // 主体滚动区
        var body = new StackPanel { Margin = new Thickness(18, 6, 18, 18) };

        AddSection(body, "外观");
        var presetRow = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5, Margin = new Thickness(0, 0, 0, 8) };
        var presets = new (string name, double dockOp, double panelOp, string dockCol, string panelCol, string nameCol, string grad, System.Windows.Media.Brush swatch)[]
        {
            ("极简全透", 0.0, 0.0, "#1c1c1e", "#1c1c1e", "#ffffff", "", UiHelpers.HexBrush("#64D2FF")),
            ("暗夜磨砂", 0.72, 0.86, "#18181e", "#1a1a22", "#f5f5f7", "", UiHelpers.HexBrush("#2C2C34")),
            ("浅色玻璃", 0.78, 0.90, "#f5f5f8", "#f7f7fb", "#1c1c1e", "", UiHelpers.HexBrush("#E5E5EC")),
            ("深蓝星夜", 0.74, 0.88, "#121c2e", "#141e30", "#eef4ff", "", UiHelpers.HexBrush("#1E3A5F")),
            ("暮光渐变", 0.84, 0.90, UiHelpers.TwilightGradientSpec, UiHelpers.TwilightGradientSpec, "#ffffff", "", UiHelpers.MakeTwilightGradientBrush(1.0)),
        };
        foreach (var pr in presets)
        {
            var p = pr;
            var card = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(4, 8, 4, 8),
                Margin = new Thickness(2.5, 0, 2.5, 0),
                Background = UiHelpers.Brush(Colors.White, 0.06),
                BorderBrush = UiHelpers.Brush(Colors.White, 0.11),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = new StackPanel
                {
                    HorizontalAlignment = WpfHorizontalAlignment.Center,
                    Children =
                    {
                        new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Fill = p.swatch, Stroke = UiHelpers.Brush(Colors.White, 0.34), StrokeThickness = 1.2, Margin = new Thickness(0, 0, 0, 5) },
                        new TextBlock { Text = p.name, FontSize = 11, Foreground = UiHelpers.Brush(Colors.White, 0.88), HorizontalAlignment = WpfHorizontalAlignment.Center },
                    },
                },
            };
            card.MouseEnter += (_, _) => { card.Background = UiHelpers.Brush(Colors.White, 0.12); card.BorderBrush = UiHelpers.HexBrush("#0A84FF", 0.7); };
            card.MouseLeave += (_, _) => { card.Background = UiHelpers.Brush(Colors.White, 0.06); card.BorderBrush = UiHelpers.Brush(Colors.White, 0.11); };
            card.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Patch(s =>
                {
                    s.themeGradient = p.grad;
                    s.dockOpacity = p.dockOp;
                    s.panelOpacity = p.panelOp;
                    s.dockColor = p.dockCol;
                    s.panelColor = p.panelCol;
                    s.appNameColor = p.nameCol;
                });
                ShowToast($"已应用「{p.name}」主题");
            };
            presetRow.Children.Add(card);
        }
        body.Children.Add(presetRow);

        (_sDockOpacity, _vDockOpacity) = AddSliderRow(body, "Dock 透明度", 0, 100, v => $"{v}%", v => Patch(s => s.dockOpacity = v / 100.0, deferPersist: true));
        (_sIconSize, _vIconSize) = AddSliderRow(body, "Dock 图标大小", 36, 64, v => $"{v}px", v => Patch(s => s.iconSize = v, deferPersist: true));
        (_sGridIcon, _vGridIcon) = AddSliderRow(body, "面板图标大小", 36, 96, v => $"{v}px", v => Patch(s => s.gridIconSize = v, deferPersist: true));
        (_sPanelOpacity, _vPanelOpacity) = AddSliderRow(body, "应用面板透明度", 0, 100, v => $"{v}%", v => Patch(s => s.panelOpacity = v / 100.0, deferPersist: true));
        _cDock = AddSurfaceColorRow(body, "Dock 底色", "支持纯色与自定义多色渐变，与 Dock 透明度叠加", () => _store.Get().dockColor, (spec, d) => Patch(s => { s.themeGradient = ""; s.dockColor = spec; }, d));
        _cDockBtn = AddColorRow(body, "Dock 按钮颜色", "右侧快捷按钮底色", () => _store.Get().dockBtnColor, (h, d) => Patch(s => s.dockBtnColor = h, d));
        _cPanel = AddSurfaceColorRow(body, "应用面板底色", "支持纯色与自定义渐变，自动适配深浅色文字", () => _store.Get().panelColor, (spec, d) => Patch(s => { s.themeGradient = ""; s.panelColor = spec; }, d));
        _cName = AddColorRow(body, "快捷方式名字颜色", "图标下方那行文字", () => _store.Get().appNameColor, (h, d) => Patch(s => s.appNameColor = h, d));

        AddSection(body, "行为");
        (_sSnapEdge, _vSnapEdge) = AddSliderRow(body, "贴边吸附距离", 0, 120, v => v == 0 ? "已关闭" : $"{v}px", v => Patch(s => s.snapEdge = v, deferPersist: true), "拖到屏幕左右边缘这个距离内自动吸附竖排，0 = 关闭");
        _swPreview = AddSwitchRow(body, "悬停窗口预览", "停在运行中图标上弹出原生窗口缩略图", on => Patch(s => s.hoverPreview = on));
        _swOnTop = AddSwitchRow(body, "Dock 始终置顶", "关闭时让位给浏览器和游戏", on => Patch(s => s.dockOnTop = on));
        _swAutoHide = AddSwitchRow(body, "自动隐藏 Dock", "鼠标移开后收起，移到屏幕边缘再滑出", on => Patch(s => s.autoHide = on));
        (_sAutoHideDelay, _vAutoHideDelay) = AddSliderRow(body, "自动隐藏延迟", 200, 3000, v => $"{v}ms", v => Patch(s => s.autoHideDelay = v, deferPersist: true), "鼠标离开 Dock 后等待多久再收起");
        _swHideDock = AddSwitchRow(body, "隐藏浮动 Dock 栏", "纯任务栏启动器模式：仅通过任务栏固定图标、托盘或快捷键开关面板", on =>
        {
            Patch(s => s.hideDock = on);
            ShowToast(on ? "已隐藏浮动 Dock，可通过任务栏图标/托盘/快捷键打开面板" : "已恢复显示浮动 Dock");
        });
        _swCloseBlur = AddSwitchRow(body, "点外部关闭面板", "关闭后只能用 Esc 或 Dock 按钮收起", on => Patch(s => s.closeOnBlur = on));

        AddSection(body, "快捷键");
        AddHotkeyRow(body, "打开应用面板", "hotkeyPanel");
        AddHotkeyRow(body, "打开设置", "hotkeySettings");
        AddHotkeyRow(body, "扫描文件夹添加应用", "hotkeyScan");
        var hkReset = MakeActionBtn("全部恢复默认", false);
        hkReset.HorizontalAlignment = WpfHorizontalAlignment.Left;
        hkReset.Margin = new Thickness(0, 4, 0, 0);
        hkReset.Click += (_, _) =>
        {
            Patch(s => { s.hotkeyPanel = ""; s.hotkeySettings = ""; s.hotkeyScan = ""; });
            RefreshHotkeys();
            ShowToast("已恢复默认快捷键");
        };
        body.Children.Add(hkReset);

        AddSection(body, "应用库");
        _libInfoText = new TextBlock { FontSize = 12.5, Foreground = UiHelpers.Brush(Colors.White, 0.85), TextWrapping = TextWrapping.Wrap };
        _libPathText = new TextBlock { FontSize = 10.5, Foreground = UiHelpers.Brush(Colors.White, 0.38), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        body.Children.Add(MakeRowCard(new StackPanel { Children = { _libInfoText, _libPathText } }));

        var scanBtn = MakeActionBtn("一键添加应用（扫描 exe）…", true);
        scanBtn.Margin = new Thickness(0, 2, 0, 6);
        scanBtn.Click += async (_, _) => await _onScanApps();
        body.Children.Add(scanBtn);

        var libRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        libRow.ColumnDefinitions.Add(new ColumnDefinition());
        libRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        libRow.ColumnDefinitions.Add(new ColumnDefinition());
        var impBtn = MakeActionBtn("从文件夹导入…", false);
        impBtn.Click += async (_, _) => await _onImportFolder();
        var addBtn = MakeActionBtn("添加应用 / 快捷方式", false);
        addBtn.Click += async (_, _) => { await _onPickApp(); RefreshLibInfo(); };
        Grid.SetColumn(impBtn, 0);
        Grid.SetColumn(addBtn, 2);
        libRow.Children.Add(impBtn);
        libRow.Children.Add(addBtn);
        body.Children.Add(libRow);

        _cleanMissingBtn = MakeActionBtn("一键清理失效应用", false);
        _cleanMissingBtn.Margin = new Thickness(0, 0, 0, 4);
        _cleanMissingBtn.Click += (_, _) => CleanMissingApps();
        body.Children.Add(_cleanMissingBtn);

        AddSection(body, "系统");
        _swAutoStart = AddSwitchRow(body, "开机自启", "登录 Windows 后自动启动 DockPad", on =>
        {
            bool ok = Win32Native.SetAutoStart(on, System.Windows.Forms.Application.ExecutablePath);
            if (!ok) { SetSwitch(_swAutoStart, !on); ShowToast("写入注册表失败"); }
            else ShowToast(on ? "已开启开机自启" : "已关闭开机自启");
        });

        // 固定到 Windows 任务栏居中图标区（支持 Win10 一键固定 + Win11 任务栏图标现身引导）
        _pinTaskbarBtn = new WpfButton
        {
            Content = "固定到任务栏",
            MinWidth = 104,
            FontSize = 12,
            Padding = new Thickness(12, 6, 12, 6),
            Style = _btnDarkPrimary,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _pinTaskbarBtn.Click += (_, _) => HandlePinToTaskbarClick();
        _pinTaskbarHint = new TextBlock
        {
            Text = "把 DockPad 固定到任务栏中间，单击即可开关面板",
            FontSize = 11,
            Foreground = UiHelpers.Brush(Colors.White, 0.44),
            Margin = new Thickness(0, 2, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        var pinRow = new DockPanel();
        DockPanel.SetDock(_pinTaskbarBtn, Dock.Right);
        pinRow.Children.Add(_pinTaskbarBtn);
        pinRow.Children.Add(new StackPanel
        {
            Margin = new Thickness(0, 0, 12, 0),
            Children =
            {
                new TextBlock { Text = "固定到任务栏", FontSize = 13, Foreground = UiHelpers.Brush(Colors.White, 0.92) },
                _pinTaskbarHint,
            },
        });
        body.Children.Add(MakeRowCard(pinRow));
        var sysRow = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        sysRow.ColumnDefinitions.Add(new ColumnDefinition());
        sysRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        sysRow.ColumnDefinitions.Add(new ColumnDefinition());
        var resetBtn = MakeActionBtn("重置 Dock 位置", false);
        resetBtn.Click += (_, _) => { _onResetPos(); ShowToast("Dock 已回到底部居中"); };
        var clearBtn = MakeActionBtn("清除图标缓存", false);
        clearBtn.Click += (_, _) => { _onClearIcons(); ShowToast("图标缓存已清除，正在重取"); };
        Grid.SetColumn(resetBtn, 0);
        Grid.SetColumn(clearBtn, 2);
        sysRow.Children.Add(resetBtn);
        sysRow.Children.Add(clearBtn);
        body.Children.Add(sysRow);

        var exportBtn = MakeActionBtn("导出配置与应用库备份 (.zip)…", false);
        exportBtn.Click += (_, _) => ExportBackupZip();
        body.Children.Add(exportBtn);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = body,
        };
        UiHelpers.ApplyModernScrollBar(scroll, dark: true);
        UiHelpers.EnableSmoothWheelScroll(scroll);

        _toastText = new TextBlock { FontSize = 12, Foreground = System.Windows.Media.Brushes.White };
        _toastBorder = new Border
        {
            Background = UiHelpers.HexBrush("#0a84ff", 0.95),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 7, 14, 7),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 16),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = _toastText,
        };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toastBorder.Visibility = Visibility.Collapsed; };

        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(titleWrap, Dock.Top);
        dock.Children.Add(titleWrap);
        dock.Children.Add(scroll);

        var host = new Grid();
        host.Children.Add(dock);
        host.Children.Add(_toastBorder);

        Content = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = UiHelpers.MakeGlassBrush(WpfColor.FromRgb(26, 27, 33), 0.97),
            BorderBrush = UiHelpers.MakeSpecularBorder(dark: true, strength: 0.9),
            BorderThickness = new Thickness(1),
            Child = host,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 28, ShadowDepth = 8, Opacity = 0.50 },
            Margin = new Thickness(10),
        };

        PreviewKeyDown += OnKeyDownHandler;
        Closed += (_, _) =>
        {
            try { _pinGuideWin?.Close(); } catch { }
            _pinGuideWin = null;
            _store.PersistNow();
            if (_recordingKey != null)
            {
                _recordingKey = null;
                _recordingBtn = null;
                _resumeShortcuts();
            }
        };
        // 不再在失焦时自动关闭，方便边改设置边点 Dock/面板观察实时效果（Esc 或点 ✕ 关闭）
        FillFromSettings(_store.Get());
        SetSwitch(_swAutoStart, Win32Native.IsAutoStartEnabled(System.Windows.Forms.Application.ExecutablePath));
        RefreshTaskbarPinState();
        RefreshLibInfo();
    }

    private void AddSection(StackPanel host, string title)
    {
        host.Children.Add(new TextBlock
        {
            Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(Colors.White, 0.42),
            Margin = new Thickness(2, 14, 0, 6),
        });
    }

    private static Border MakeRowCard(UIElement child)
    {
        var b = new Border
        {
            Background = UiHelpers.Brush(Colors.White, 0.05),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.07),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 6),
            Child = child,
        };
        b.MouseEnter += (_, _) => b.Background = UiHelpers.Brush(Colors.White, 0.075);
        b.MouseLeave += (_, _) => b.Background = UiHelpers.Brush(Colors.White, 0.05);
        return b;
    }

    private (Slider, TextBlock) AddSliderRow(StackPanel host, string label, int min, int max, Func<int, string> fmt, Action<int> onChange, string? hint = null)
    {
        var top = new DockPanel();
        var val = new TextBlock { FontSize = 12, Foreground = UiHelpers.Brush(Colors.White, 0.62) };
        DockPanel.SetDock(val, Dock.Right);
        top.Children.Add(val);
        top.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = UiHelpers.Brush(Colors.White, 0.92) });

        var sl = new Slider { Minimum = min, Maximum = max, IsSnapToTickEnabled = true, TickFrequency = 1, Style = _darkSliderStyle, Margin = new Thickness(0, 6, 0, 0) };
        sl.ValueChanged += (_, _) =>
        {
            int iv = (int)Math.Round(sl.Value);
            val.Text = fmt(iv);
            if (!_syncing) onChange(iv);
        };
        var sp = new StackPanel();
        sp.Children.Add(top);
        sp.Children.Add(sl);
        if (!string.IsNullOrEmpty(hint))
            sp.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = UiHelpers.Brush(Colors.White, 0.44), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
        host.Children.Add(MakeRowCard(sp));
        return (sl, val);
    }

    private Border AddColorRow(StackPanel host, string label, string hint, Func<string> getter, Action<string, bool> setter)
    {
        var sw = new Border
        {
            Width = 48, Height = 26,
            CornerRadius = new CornerRadius(7),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.25),
            BorderThickness = new Thickness(1.2),
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
        };
        sw.MouseEnter += (_, _) => sw.BorderBrush = UiHelpers.HexBrush("#0A84FF");
        sw.MouseLeave += (_, _) => sw.BorderBrush = UiHelpers.Brush(Colors.White, 0.25);
        sw.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            var cur = UiHelpers.ParseHex(getter(), Colors.White);
            var picked = UiHelpers.ShowColorPicker(this, cur, live =>
            {
                sw.Background = UiHelpers.Brush(live);
                setter(UiHelpers.ToHex(live), true);
            });
            if (picked.HasValue)
            {
                sw.Background = UiHelpers.Brush(picked.Value);
                setter(UiHelpers.ToHex(picked.Value), false);
            }
            else
            {
                _store.PersistNow();
            }
        };
        var dp = new DockPanel();
        DockPanel.SetDock(sw, Dock.Right);
        dp.Children.Add(sw);
        dp.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = label, FontSize = 13, Foreground = UiHelpers.Brush(Colors.White, 0.92) },
                new TextBlock { Text = hint, FontSize = 11, Foreground = UiHelpers.Brush(Colors.White, 0.44), Margin = new Thickness(0, 2, 0, 0) },
            },
        });
        host.Children.Add(MakeRowCard(dp));
        return sw;
    }

    private Border AddSurfaceColorRow(StackPanel host, string label, string hint, Func<string> getter, Action<string, bool> setter)
    {
        var sw = new Border
        {
            Width = 56, Height = 26,
            CornerRadius = new CornerRadius(7),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.25),
            BorderThickness = new Thickness(1.2),
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "点击可切换纯色或自定义渐变",
        };
        sw.MouseEnter += (_, _) => sw.BorderBrush = UiHelpers.HexBrush("#0A84FF");
        sw.MouseLeave += (_, _) => sw.BorderBrush = UiHelpers.Brush(Colors.White, 0.25);
        sw.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            var cur = getter();
            var picked = UiHelpers.ShowSurfaceColorPicker(this, cur, live =>
            {
                sw.Background = UiHelpers.MakeSurfaceBrush(live, 1.0, Colors.White);
                setter(live, true);
            });
            if (picked != null)
            {
                sw.Background = UiHelpers.MakeSurfaceBrush(picked, 1.0, Colors.White);
                setter(picked, false);
            }
            else
            {
                _store.PersistNow();
            }
        };
        var dp = new DockPanel();
        DockPanel.SetDock(sw, Dock.Right);
        dp.Children.Add(sw);
        dp.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = label, FontSize = 13, Foreground = UiHelpers.Brush(Colors.White, 0.92) },
                new TextBlock { Text = hint, FontSize = 11, Foreground = UiHelpers.Brush(Colors.White, 0.44), Margin = new Thickness(0, 2, 0, 0) },
            },
        });
        host.Children.Add(MakeRowCard(dp));
        return sw;
    }

    private Border AddSwitchRow(StackPanel host, string label, string hint, Action<bool> onChange)
    {
        var knob = new Border
        {
            Width = 17, Height = 17, CornerRadius = new CornerRadius(8.5),
            Background = System.Windows.Media.Brushes.White,
            HorizontalAlignment = WpfHorizontalAlignment.Left,
            Margin = new Thickness(3, 0, 3, 0),
            RenderTransform = new TranslateTransform(0, 0),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1, Opacity = 0.25 },
        };
        var sw = new Border
        {
            Width = 40, Height = 23, CornerRadius = new CornerRadius(11.5),
            Background = UiHelpers.Brush(Colors.White, 0.16),
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = false,
            Child = knob,
        };
        sw.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            bool next = !(bool)sw.Tag;
            SetSwitch(sw, next, animate: true);
            onChange(next);
        };
        var dp = new DockPanel();
        DockPanel.SetDock(sw, Dock.Right);
        dp.Children.Add(sw);
        dp.Children.Add(new StackPanel
        {
            Margin = new Thickness(0, 0, 12, 0),
            Children =
            {
                new TextBlock { Text = label, FontSize = 13, Foreground = UiHelpers.Brush(Colors.White, 0.92) },
                new TextBlock { Text = hint, FontSize = 11, Foreground = UiHelpers.Brush(Colors.White, 0.44), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap },
            },
        });
        host.Children.Add(MakeRowCard(dp));
        return sw;
    }

    private static void SetSwitch(Border sw, bool on, bool animate = false)
    {
        sw.Tag = on;
        sw.Background = on ? UiHelpers.HexBrush("#0a84ff") : UiHelpers.Brush(Colors.White, 0.16);
        if (sw.Child is Border knob && knob.RenderTransform is TranslateTransform tt)
        {
            double targetX = on ? 17.0 : 0.0;
            if (animate)
            {
                tt.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(targetX, TimeSpan.FromMilliseconds(140))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
                });
            }
            else
            {
                tt.BeginAnimation(TranslateTransform.XProperty, null);
                tt.X = targetX;
            }
        }
    }

    private void AddHotkeyRow(StackPanel host, string label, string settingKey)
    {
        var btn = new WpfButton
        {
            Content = "默认", MinWidth = 128, FontSize = 12,
            Padding = new Thickness(10, 6, 10, 6),
            Style = _btnHotkey,
            VerticalAlignment = VerticalAlignment.Center,
        };
        btn.Click += (_, _) =>
        {
            if (_recordingKey != null) return;
            _recordingKey = settingKey;
            _recordingBtn = btn;
            btn.Content = "按下组合键…";
            btn.Style = _btnHotkeyRec;
            _suspendShortcuts();
        };
        _hkBtns[settingKey] = btn;

        var dp = new DockPanel();
        DockPanel.SetDock(btn, Dock.Right);
        dp.Children.Add(btn);
        dp.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = label, FontSize = 13, Foreground = UiHelpers.Brush(Colors.White, 0.92) },
                new TextBlock { Text = "点右侧后按组合键；按 Backspace 设为不绑定", FontSize = 10.5, Foreground = UiHelpers.Brush(Colors.White, 0.44), Margin = new Thickness(0, 2, 0, 0) },
            },
        });
        host.Children.Add(MakeRowCard(dp));
    }

    private WpfButton MakeActionBtn(string text, bool primary)
    {
        return new WpfButton
        {
            Content = text,
            FontSize = 12.5,
            Padding = new Thickness(12, 8, 12, 8),
            Style = primary ? _btnDarkPrimary : _btnDarkSecondary,
        };
    }

    private void OnKeyDownHandler(object sender, WpfKeyEventArgs e)
    {
        if (_recordingKey != null && _recordingBtn != null)
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                EndRecord(null);
                return;
            }
            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.None && key is Key.Back or Key.Delete)
            {
                EndRecord("none");
                return;
            }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
                return;
            if (mods == ModifierKeys.None)
            {
                _recordingBtn.Content = "需含 Ctrl/Alt/Shift";
                return;
            }
            var parts = new List<string>();
            if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Control");
            if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Super");
            string? kName = KeyToAccelName(key);
            if (kName == null) return;
            parts.Add(kName);
            EndRecord(string.Join("+", parts));
            return;
        }
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
    }

    private static string? KeyToAccelName(Key k)
    {
        if (k is >= Key.A and <= Key.Z) return k.ToString();
        if (k is >= Key.D0 and <= Key.D9) return ((char)('0' + (k - Key.D0))).ToString();
        if (k is >= Key.F1 and <= Key.F24) return k.ToString();
        return k switch
        {
            Key.Space => "Space",
            Key.Tab => "Tab",
            Key.Home => "Home",
            Key.End => "End",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            _ => null,
        };
    }

    private void EndRecord(string? accel)
    {
        var key = _recordingKey!;
        var btn = _recordingBtn!;
        _recordingKey = null;
        _recordingBtn = null;
        btn.Style = _btnHotkey;
        if (accel != null)
        {
            Patch(s =>
            {
                if (key == "hotkeyPanel") s.hotkeyPanel = accel;
                else if (key == "hotkeySettings") s.hotkeySettings = accel;
                else if (key == "hotkeyScan") s.hotkeyScan = accel;
            });
        }
        _resumeShortcuts();
        RefreshHotkeys();
    }

    private void Patch(Action<SettingsModel> mutate, bool deferPersist = false)
    {
        var cur = _store.Get();
        mutate(cur);
        var json = System.Text.Json.JsonSerializer.SerializeToNode(cur) as System.Text.Json.Nodes.JsonObject;
        var updated = _store.Set(json, deferPersist);
        _onSettingsChanged(updated);
    }

    public void FillFromSettings(SettingsModel s)
    {
        _syncing = true;
        try
        {
            _sDockOpacity.Value = Math.Round(s.dockOpacity * 100);
            _vDockOpacity.Text = $"{(int)_sDockOpacity.Value}%";
            _sIconSize.Value = s.iconSize;
            _vIconSize.Text = $"{s.iconSize}px";
            _sGridIcon.Value = s.gridIconSize;
            _vGridIcon.Text = $"{s.gridIconSize}px";
            _sPanelOpacity.Value = Math.Round(s.panelOpacity * 100);
            _vPanelOpacity.Text = $"{(int)_sPanelOpacity.Value}%";
            _sSnapEdge.Value = s.snapEdge;
            _vSnapEdge.Text = s.snapEdge == 0 ? "已关闭" : $"{s.snapEdge}px";
            _sAutoHideDelay.Value = s.autoHideDelay;
            _vAutoHideDelay.Text = $"{s.autoHideDelay}ms";
            _cDock.Background = UiHelpers.MakeSurfaceBrush(s.dockColor, 1.0, WpfColor.FromRgb(28, 28, 30));
            _cDockBtn.Background = UiHelpers.HexBrush(s.dockBtnColor);
            _cPanel.Background = UiHelpers.MakeSurfaceBrush(s.panelColor, 1.0, WpfColor.FromRgb(250, 250, 252));
            _cName.Background = UiHelpers.HexBrush(s.appNameColor);
            SetSwitch(_swPreview, s.hoverPreview);
            SetSwitch(_swOnTop, s.dockOnTop);
            SetSwitch(_swAutoHide, s.autoHide);
            SetSwitch(_swHideDock, s.hideDock);
            SetSwitch(_swCloseBlur, s.closeOnBlur);
        }
        finally { _syncing = false; }
        RefreshHotkeys();
    }

    private void RefreshTaskbarPinState()
    {
        var exe = System.Windows.Forms.Application.ExecutablePath;
        _ = Task.Run(() => Win32Native.IsPinnedToTaskbar(exe)).ContinueWith(t =>
        {
            if (t.IsFaulted) return;
            bool pinned = t.Result;
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsLoaded) return;
                ApplyTaskbarPinUi(pinned);
            });
        });
    }

    private void ApplyTaskbarPinUi(bool pinned)
    {
        _pinTaskbarBtn.Content = pinned ? "已固定 ✓" : "固定到任务栏";
        _pinTaskbarBtn.Style = pinned ? _btnDarkSecondary : _btnDarkPrimary;
        _pinTaskbarHint.Text = pinned
            ? "已固定到任务栏中间，单击图标即可打开或收起面板"
            : "把 DockPad 固定到任务栏中间，单击图标即可开关面板";
    }

    private async void HandlePinToTaskbarClick()
    {
        var exe = System.Windows.Forms.Application.ExecutablePath;
        bool pinned = await Task.Run(() => Win32Native.IsPinnedToTaskbar(exe));
        ApplyTaskbarPinUi(pinned);
        if (pinned)
        {
            ShowToast("已在任务栏中固定；如需取消请直接右键任务栏图标");
            return;
        }
        ShowTaskbarPinGuide(exe);
    }

    // Windows 10/11 禁止第三方静默写入任务栏：弹出无 Owner、ShowInTaskbar=true 的独立引导窗，让 DockPad 图标直接现身任务栏中间供右键固定
    private void ShowTaskbarPinGuide(string exePath)
    {
        if (_pinGuideWin != null)
        {
            try { _pinGuideWin.Activate(); } catch { }
            return;
        }

        Window? guide = null;
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        bool polling = false;

        var btnFolder = MakeActionBtn("打开程序文件夹", false);
        btnFolder.Margin = new Thickness(0, 0, 8, 0);
        btnFolder.Click += (_, _) => Win32Native.RevealInExplorer(exePath);

        var btnDone = MakeActionBtn("我已固定 / 关闭", true);
        btnDone.Click += (_, _) => guide?.Close();

        var btnRow = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
            Children = { btnFolder, btnDone },
        };

        var card = new Border
        {
            Width = 368,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 16, 18, 16),
            Margin = new Thickness(12),
            Background = UiHelpers.MakeGlassBrush(WpfColor.FromRgb(28, 29, 36), 0.98),
            BorderBrush = UiHelpers.MakeSpecularBorder(dark: true, strength: 0.9),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 24, ShadowDepth = 8, Opacity = 0.5 },
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "固定 DockPad 到任务栏中间", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.White },
                    new TextBlock
                    {
                        Text = "DockPad 图标已临时显示在下方任务栏中间：\n1. 右键任务栏上的 DockPad 图标\n2. 选择「固定到任务栏」即可\n\n固定完成后本提示会自动关闭（此后单击任务栏图标即可开关应用面板）。",
                        FontSize = 12,
                        LineHeight = 20,
                        Foreground = UiHelpers.Brush(Colors.White, 0.76),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 8, 0, 0),
                    },
                    btnRow,
                },
            },
        };

        // 不设 Owner（父窗为 ToolWindow+ShowInTaskbar=false，设 Owner 会导致任务栏不显示图标）
        guide = new Window
        {
            Title = "DockPad",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            ShowInTaskbar = true,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = Left + Math.Max(0, (ActualWidth - 392) / 2),
            Top = Top + Math.Max(0, (ActualHeight - 230) / 2),
            FontFamily = UiHelpers.UiFont,
            Content = card,
        };
        try
        {
            var icoPath = Path.Combine(AppContext.BaseDirectory, "icon.ico");
            if (File.Exists(icoPath))
                guide.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(icoPath, UriKind.Absolute));
        }
        catch { }

        card.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { guide.DragMove(); } catch { } };
        guide.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; guide.Close(); } };
        poll.Tick += async (_, _) =>
        {
            if (polling) return;
            polling = true;
            try
            {
                bool pinned = await Task.Run(() => Win32Native.IsPinnedToTaskbar(exePath));
                if (pinned && _pinGuideWin == guide)
                {
                    poll.Stop();
                    guide.Close();
                    ApplyTaskbarPinUi(true);
                    ShowToast("已固定到任务栏！");
                }
            }
            finally { polling = false; }
        };
        guide.Closed += (_, _) =>
        {
            poll.Stop();
            _pinGuideWin = null;
            RefreshTaskbarPinState();
        };
        _pinGuideWin = guide;
        poll.Start();
        guide.Show();
    }

    public void RefreshHotkeys()
    {
        var s = _store.Get();
        var active = _getActiveShortcuts();
        string Pretty(string a) => a.Replace("Control", "Ctrl").Replace("Super", "Win");

        foreach (var (k, id, custom) in new[] { ("hotkeyPanel", "panel", s.hotkeyPanel), ("hotkeySettings", "settings", s.hotkeySettings), ("hotkeyScan", "scan", s.hotkeyScan) })
        {
            if (!_hkBtns.TryGetValue(k, out var btn)) continue;
            active.TryGetValue(id, out var live);
            if (string.Equals(custom, "none", StringComparison.OrdinalIgnoreCase))
            {
                btn.Content = "不绑定";
                btn.Foreground = UiHelpers.Brush(Colors.White, 0.45);
            }
            else if (!string.IsNullOrEmpty(custom))
            {
                if (!string.IsNullOrEmpty(live) && string.Equals(live, custom, StringComparison.OrdinalIgnoreCase))
                {
                    btn.Content = Pretty(custom);
                    btn.Foreground = UiHelpers.HexBrush("#7fc4ff");
                }
                else
                {
                    btn.Content = !string.IsNullOrEmpty(live) ? $"冲突→{Pretty(live)}" : $"{Pretty(custom)}（被占用）";
                    btn.Foreground = UiHelpers.HexBrush("#FF9F0A");
                }
            }
            else
            {
                btn.Content = !string.IsNullOrEmpty(live) ? $"默认（{Pretty(live)}）" : "默认（被占用）";
                btn.Foreground = !string.IsNullOrEmpty(live) ? System.Windows.Media.Brushes.White : UiHelpers.HexBrush("#FF9F0A");
            }
        }
    }

    public void RefreshLibInfo()
    {
        var lib = _apps.Library.Ensure();
        int missing = lib.apps.Count(a => !File.Exists(a.path));
        _libInfoText.Text = $"{lib.apps.Count} 个应用 · {lib.groups.Count} 个分类"
            + (missing > 0 ? $" · {missing} 个已失效" : " · 全部有效")
            + (lib.groups.Count > 0 ? $"（{string.Join(" / ", lib.groups)}）" : "");
        _libPathText.Text = "库文件：" + LibraryStore.LibraryFile;
        if (_cleanMissingBtn != null)
        {
            _cleanMissingBtn.Content = missing > 0 ? $"一键清理失效应用（{missing} 个）" : "应用库无失效项";
            _cleanMissingBtn.IsEnabled = missing > 0;
        }
    }

    private void CleanMissingApps()
    {
        var missing = _apps.Library.GetApps().Where(a => !File.Exists(a.path)).Select(a => a.path).ToList();
        if (missing.Count == 0) { ShowToast("没有失效的应用"); return; }
        var res = System.Windows.MessageBox.Show(this,
            $"检测到 {missing.Count} 个目标文件不存在的失效快捷方式。\n确认从 DockPad 列表移除它们吗？（不会删除磁盘文件）",
            "清理失效应用", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        foreach (var p in missing) _apps.RemoveFromDock(p);
        int removed = _apps.Library.RemoveApps(missing);
        _apps.InvalidateCache();
        _onAppsMutated();
        RefreshLibInfo();
        ShowToast($"已清理 {removed} 个失效应用");
    }

    private void ExportBackupZip()
    {
        try
        {
            using var dlg = new System.Windows.Forms.SaveFileDialog
            {
                Title = "导出 DockPad 配置与应用库备份",
                Filter = "ZIP 备份文件|*.zip",
                FileName = $"DockPad-backup-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            _store.PersistNow();
            if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
            using var zip = ZipFile.Open(dlg.FileName, ZipArchiveMode.Create);
            string[] files = { "settings.json", "library.json", "dock-items.json", "dock-order.json", "dock-pos.json", "panel-pos.json", "locked-groups.json", "group-passwords.json", "custom-icons.json" };
            foreach (var f in files)
            {
                var full = DataPaths.UserFile(f);
                if (File.Exists(full)) zip.CreateEntryFromFile(full, f);
            }
            if (Directory.Exists(IconExtractor.IconsDir))
            {
                foreach (var img in Directory.EnumerateFiles(IconExtractor.IconsDir, "custom-*.png"))
                    zip.CreateEntryFromFile(img, "icons/" + Path.GetFileName(img));
            }
            ShowToast("备份已导出：" + Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex) { ShowToast("导出失败：" + ex.Message); }
    }

    public void ShowToast(string msg)
    {
        _toastText.Text = msg;
        _toastBorder.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
