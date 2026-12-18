using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WpfBrush = System.Windows.Media.Brush;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDragDropEffects = System.Windows.DragDropEffects;

namespace DockPad;

internal sealed class DockWindow : Window
{
    private const double OuterMargin = 18;
    private readonly Border _bar;
    private readonly StackPanel _barContent;
    private readonly Border _grip;
    private readonly StackPanel _gripLines;
    private readonly StackPanel _appsPanel;
    private readonly Border _sep;
    private readonly List<Border> _quickBtns = new();
    private readonly Border _deskBtn;
    private readonly System.Windows.Shapes.Path _deskSlash;
    private readonly Border _gridBtn;

    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private Action? _pendingHoverAction;

    private string _orient = "h";
    private SettingsModel _settings = new();
    private bool _hasAppliedSettings;
    private bool _dockIsLight;
    private WpfBrush _itemHoverBrush = UiHelpers.Brush(Colors.White, 0.14);
    private WpfBrush _runDotBrush = System.Windows.Media.Brushes.White;
    private List<PinnedItemDto> _pinned = new();
    private HashSet<string> _runningProcs = new(StringComparer.OrdinalIgnoreCase);
    private bool _desktopIconsVisible = true;
    private string? _draggingPath;
    private WpfPoint _dragStartPt;

    public event Action<string, string, bool>? DockAppClicked; // (path, proc, forceNewInstance)
    public event Action<string>? LaunchAdminRequested;
    public event Action<string>? CloseAppRequested;
    public event Action<string>? RemoveFromDockRequested;
    public event Action<List<string>>? DockOrderChanged;
    public event Action? ToggleGridRequested;
    public event Action? OpenThisPcRequested;
    public event Action? OpenTaskMgrRequested;
    public event Action? ToggleDesktopIconsRequested;
    public event Action? RightClickMenuRequested;
    public event Action<string, string, double, double>? HoverAppRequested;
    public event Action<string, double, double>? HoverTipRequested;
    public event Action? HoverLeaveRequested;
    public event Action<string[]>? ExternalFilesDropped;
    public event Action? UserDragFinished;
    public event Action<int>? HotkeyPressed;

    public string Orient => _orient;

    public DockWindow()
    {
        Title = "DockPad";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        AllowDrop = true;

        UiHelpers.ApplyToolWindowStyle(this);

        SourceInitialized += (_, _) =>
        {
            var src = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            src?.AddHook(WndProcHook);
        };

        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            _pendingHoverAction?.Invoke();
            _pendingHoverAction = null;
        };

        // 握把
        _gripLines = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _grip = new Border
        {
            Width = 26,
            Height = 46,
            CornerRadius = new CornerRadius(9),
            Background = UiHelpers.HitTestSafeBrush(Colors.Black, 0),
            Cursor = System.Windows.Input.Cursors.SizeAll,
            ToolTip = null,
            Child = _gripLines,
        };
        RebuildGripLines();
        _grip.MouseEnter += (_, _) => _grip.Background = UiHelpers.Brush(WpfColor.FromRgb(120, 120, 130), 0.16);
        _grip.MouseLeave += (_, _) => _grip.Background = UiHelpers.HitTestSafeBrush(Colors.Black, 0);
        _grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            CancelHover();
            try
            {
                DragMove();
                UserDragFinished?.Invoke();
            }
            catch { }
        };

        _appsPanel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        _sep = new Border
        {
            Width = 1,
            Height = 28,
            Margin = new Thickness(6, 0, 6, 0),
            Background = UiHelpers.Brush(Colors.White, 0.18),
        };

        // 四个快捷按钮
        (_deskBtn, _deskSlash) = CreateDesktopBtn();
        var pcBtn = CreateQuickBtn(
            "M1.9,5 H14.9 V13.6 H1.9 Z M5.7,17 H10.3 M8,13.6 V17 M16.9,5 H20.6 V19.6 H16.9 Z M17.9,7.8 H19.6",
            "打开此电脑", () => OpenThisPcRequested?.Invoke());
        var taskBtn = CreateQuickBtn(
            "M4.8,6 H19.2 V18 H4.8 Z M7.5,14.3 L9.7,11.4 L11.7,13.1 L13.7,10 L15.8,12.7",
            "打开任务管理器", () => OpenTaskMgrRequested?.Invoke());
        _gridBtn = CreateQuickBtn(
            "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z",
            "打开全部应用面板", () => ToggleGridRequested?.Invoke());

        _quickBtns.AddRange(new[] { _deskBtn, pcBtn, taskBtn, _gridBtn });

        _barContent = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
        };
        _barContent.Children.Add(_grip);
        _barContent.Children.Add(_appsPanel);
        _barContent.Children.Add(_sep);
        foreach (var qb in _quickBtns) _barContent.Children.Add(qb);

        _bar = new Border
        {
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(11, 8, 12, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = UiHelpers.MakeSpecularBorder(dark: true),
            Child = _barContent,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 26,
                ShadowDepth = 7,
                Opacity = 0.30,
            },
        };
        _bar.MouseRightButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            RightClickMenuRequested?.Invoke();
        };

        var root = new Grid
        {
            Margin = new Thickness(OuterMargin),
            Background = System.Windows.Media.Brushes.Transparent,
        };
        root.Children.Add(_bar);
        Content = root;

        MouseLeave += (_, _) => CancelHover();
        Deactivated += (_, _) => CancelHover();

        // 外部拖放导入
        DragEnter += OnExternalDragOver;
        DragOver += OnExternalDragOver;
        DragLeave += (_, _) => RestoreBarBorder();
        Drop += (_, e) =>
        {
            RestoreBarBorder();
            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                if (e.Data.GetData(WpfDataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    e.Handled = true;
                    ExternalFilesDropped?.Invoke(files);
                }
            }
        };
    }

    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Native.WM_HOTKEY)
        {
            HotkeyPressed?.Invoke(wParam.ToInt32());
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void OnExternalDragOver(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
        {
            e.Effects = WpfDragDropEffects.Copy;
            _bar.BorderBrush = UiHelpers.HexBrush("#0a84ff", 0.95);
            e.Handled = true;
        }
    }

    private void RebuildGripLines()
    {
        _gripLines.Children.Clear();
        bool v = _orient == "left" || _orient == "right";
        // 精致三点式握把，比两条粗灰线更轻盈现代
        _gripLines.Orientation = v ? System.Windows.Controls.Orientation.Horizontal : System.Windows.Controls.Orientation.Vertical;
        WpfColor dotCol = _dockIsLight ? WpfColor.FromRgb(72, 72, 82) : Colors.White;
        double dotOp = _settings.dockOpacity < 0.08 ? 0.36 : 0.44;
        for (int i = 0; i < 3; i++)
        {
            _gripLines.Children.Add(new Ellipse
            {
                Width = 3.6,
                Height = 3.6,
                Margin = v ? new Thickness(2.2, 0, 2.2, 0) : new Thickness(0, 2.2, 0, 2.2),
                Fill = UiHelpers.Brush(dotCol, dotOp),
            });
        }
    }

    private (Border btn, System.Windows.Shapes.Path slash) CreateDesktopBtn()
    {
        var g = new Grid { Width = 24, Height = 24, IsHitTestVisible = false };
        var eye = UiHelpers.MakeVectorIcon(
            "M2.7,12 C2.7,12 6.3,5.9 12,5.9 C17.7,5.9 21.3,12 21.3,12 C21.3,12 17.7,18.1 12,18.1 C6.3,18.1 2.7,12 2.7,12 Z M14.9,12 A2.9,2.9 0 1 1 9.1,12 A2.9,2.9 0 1 1 14.9,12 Z",
            22, System.Windows.Media.Brushes.White, 1.7);
        var slash = UiHelpers.MakeVectorIcon("M4.6,19.4 L19.4,4.6", 22, System.Windows.Media.Brushes.White, 1.8);
        slash.Visibility = Visibility.Collapsed;
        g.Children.Add(eye);
        g.Children.Add(slash);

        var btn = WrapQuickButton(g, () => _desktopIconsVisible ? "隐藏桌面图标" : "显示桌面图标", () => ToggleDesktopIconsRequested?.Invoke());
        return (btn, slash);
    }

    private Border CreateQuickBtn(string geom, string tip, Action onClick)
    {
        var icon = UiHelpers.MakeVectorIcon(geom, 22, System.Windows.Media.Brushes.White, 1.7);
        return WrapQuickButton(icon, () => tip, onClick);
    }

    private Border WrapQuickButton(UIElement inner, Func<string> tipGetter, Action onClick)
    {
        var btn = new Border
        {
            Width = 50,
            Height = 50,
            CornerRadius = new CornerRadius(13),
            Margin = new Thickness(2),
            Cursor = System.Windows.Input.Cursors.Hand,
            RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            RenderTransform = MakeAnimTransform(),
            Child = inner,
        };
        btn.MouseEnter += (_, _) =>
        {
            AnimateDockWave(btn);
            double hoverOp = _settings.dockOpacity < 0.08 ? 0.24 : 0.20;
            btn.Background = UiHelpers.Brush(UiHelpers.ParseHex(_settings.dockBtnColor, Colors.White), hoverOp);
            ScheduleHover(() =>
            {
                var pt = GetElementScreenCenterDip(btn);
                HoverTipRequested?.Invoke(tipGetter(), pt.X, pt.Y);
            });
        };
        btn.MouseLeave += (_, _) =>
        {
            ResetDockWave();
            double restOp = _settings.dockOpacity < 0.08 ? 0.11 : 0.09;
            btn.Background = UiHelpers.Brush(UiHelpers.ParseHex(_settings.dockBtnColor, Colors.White), restOp);
            CancelHover();
        };
        btn.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CancelHover();
            AnimateClickBounce(btn);
            onClick();
        };
        return btn;
    }

    private static TransformGroup MakeAnimTransform()
    {
        var tg = new TransformGroup();
        tg.Children.Add(new ScaleTransform(1, 1));
        tg.Children.Add(new TranslateTransform(0, 0));
        return tg;
    }

    private List<FrameworkElement> GetAllDockIcons()
    {
        var all = new List<FrameworkElement>(_appsPanel.Children.Count + _quickBtns.Count);
        foreach (var b in _appsPanel.Children.OfType<FrameworkElement>()) all.Add(b);
        foreach (var qb in _quickBtns) all.Add(qb);
        return all;
    }

    // macOS 风格邻近波浪放大：当前图标 1.20x + 紧邻左右各 1.08x，平滑无抖动
    private void AnimateDockWave(FrameworkElement active)
    {
        var all = GetAllDockIcons();
        int idx = all.IndexOf(active);
        for (int i = 0; i < all.Count; i++)
        {
            int dist = idx >= 0 ? Math.Abs(i - idx) : 99;
            double scale = dist == 0 ? 1.20 : dist == 1 ? 1.08 : 1.0;
            double lift = dist == 0 ? 8.0 : dist == 1 ? 3.0 : 0.0;
            AnimateItemTransform(all[i], scale, lift);
        }
    }

    private void ResetDockWave()
    {
        foreach (var el in GetAllDockIcons())
            AnimateItemTransform(el, 1.0, 0.0);
    }

    private void AnimateItemTransform(FrameworkElement el, double targetScale, double lift)
    {
        if (el.RenderTransform is not TransformGroup tg) return;
        var st = (ScaleTransform)tg.Children[0];
        var tt = (TranslateTransform)tg.Children[1];
        var dur = TimeSpan.FromMilliseconds(145);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        double tx = 0, ty = 0;
        if (lift > 0)
        {
            if (_orient == "left") tx = lift;
            else if (_orient == "right") tx = -lift;
            else ty = -lift;
        }
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetScale, dur) { EasingFunction = ease });
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetScale, dur) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(tx, dur) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(ty, dur) { EasingFunction = ease });
    }

    private static void AnimateClickBounce(FrameworkElement el)
    {
        if (el.RenderTransform is not TransformGroup tg) return;
        var st = (ScaleTransform)tg.Children[0];
        var press = new DoubleAnimation(0.90, TimeSpan.FromMilliseconds(75)) { AutoReverse = true, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, press);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, press);
    }

    private void ScheduleHover(Action act)
    {
        _hoverTimer.Stop();
        _pendingHoverAction = act;
        _hoverTimer.Start();
    }

    private void CancelHover()
    {
        _hoverTimer.Stop();
        _pendingHoverAction = null;
        HoverLeaveRequested?.Invoke();
    }

    public Rect GetBarScreenRectDip()
    {
        try
        {
            var dpi = UiHelpers.GetDpiScale(this);
            var tl = _bar.PointToScreen(new WpfPoint(0, 0));
            return new Rect(tl.X / dpi, tl.Y / dpi, _bar.ActualWidth, _bar.ActualHeight);
        }
        catch { return new Rect(Left + OuterMargin, Top + OuterMargin, Math.Max(100, ActualWidth - OuterMargin * 2), Math.Max(60, ActualHeight - OuterMargin * 2)); }
    }

    public WpfPoint GetElementScreenCenterDip(FrameworkElement el)
    {
        var dpi = UiHelpers.GetDpiScale(this);
        var pt = el.PointToScreen(new WpfPoint(el.ActualWidth / 2, el.ActualHeight / 2));
        return new WpfPoint(pt.X / dpi, pt.Y / dpi);
    }

    public WpfPoint GetGridButtonCenterDip() => GetElementScreenCenterDip(_gridBtn);

    public void SetDesktopIconsVisible(bool visible)
    {
        _desktopIconsVisible = visible;
        _deskSlash.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        _deskBtn.Opacity = visible ? 1.0 : 0.65;
    }

    public void SetOrient(string orient)
    {
        _orient = orient;
        bool v = orient == "left" || orient == "right";
        var o = v ? System.Windows.Controls.Orientation.Vertical : System.Windows.Controls.Orientation.Horizontal;
        _barContent.Orientation = o;
        _appsPanel.Orientation = o;
        _bar.Padding = v ? new Thickness(8, 10, 8, 12) : new Thickness(10, 8, 12, 8);
        _grip.Width = v ? _settings.iconSize : 26;
        _grip.Height = v ? 26 : _settings.iconSize;
        _sep.Width = v ? 28 : 1;
        _sep.Height = v ? 1 : 28;
        _sep.Margin = v ? new Thickness(0, 6, 0, 6) : new Thickness(6, 0, 6, 0);
        RebuildGripLines();
    }

    private void RestoreBarBorder()
    {
        _bar.BorderBrush = _settings.dockOpacity < 0.05
            ? System.Windows.Media.Brushes.Transparent
            : UiHelpers.MakeSpecularBorder(!_dockIsLight);
    }

    public void ApplySettings(SettingsModel s)
    {
        int prevIconSize = _settings.iconSize;
        bool first = !_hasAppliedSettings;
        _hasAppliedSettings = true;
        _settings = s.Clone();
        Topmost = s.dockOnTop;

        var bgCol = UiHelpers.ParseHex(s.dockColor, WpfColor.FromRgb(28, 28, 30));
        double alpha = Math.Clamp(s.dockOpacity, 0, 1);
        bool isTwilight = string.Equals(s.themeGradient, "twilight", StringComparison.OrdinalIgnoreCase);
        double bgLum = isTwilight ? 0.25 : UiHelpers.Luminance(bgCol);
        _dockIsLight = !isTwilight && alpha >= 0.30 && bgLum > 0.55;

        _bar.Background = alpha < 0.04
            ? UiHelpers.HitTestSafeBrush(bgCol, alpha)
            : isTwilight
                ? UiHelpers.MakeTwilightGradientBrush(alpha)
                : UiHelpers.MakeGlassBrush(bgCol, alpha);
        RestoreBarBorder();
        _bar.Effect = alpha < 0.05 ? null : (_bar.Effect ?? new DropShadowEffect { Color = Colors.Black, BlurRadius = 26, ShadowDepth = 7, Opacity = 0.30 });

        _sep.Background = alpha < 0.05
            ? UiHelpers.Brush(Colors.White, 0.22)
            : UiHelpers.Brush(_dockIsLight ? Colors.Black : Colors.White, _dockIsLight ? 0.14 : 0.18);

        // 自适应悬停高亮与运行胶囊颜色（浅色 Dock 上不再隐身）
        _itemHoverBrush = _dockIsLight ? UiHelpers.Brush(Colors.Black, 0.08) : UiHelpers.Brush(Colors.White, 0.15);
        _runDotBrush = _dockIsLight ? UiHelpers.HexBrush("#1C1C1E", 0.85) : UiHelpers.Brush(Colors.White, 0.92);

        // 自动计算快捷按钮图标颜色对比度
        var nameCol = UiHelpers.ParseHex(s.appNameColor, Colors.White);
        WpfColor inkCol = alpha >= 0.35 && Math.Abs(bgLum - UiHelpers.Luminance(nameCol)) < 0.35
            ? (bgLum > 0.5 ? WpfColor.FromRgb(23, 23, 26) : Colors.White)
            : nameCol;
        var inkBrush = UiHelpers.Brush(inkCol);
        double restBtnOp = alpha < 0.08 ? 0.11 : 0.09;
        var btnBg = UiHelpers.Brush(UiHelpers.ParseHex(s.dockBtnColor, Colors.White), restBtnOp);
        var btnBorder = alpha < 0.08 ? UiHelpers.Brush(Colors.White, 0.18) : System.Windows.Media.Brushes.Transparent;

        foreach (var qb in _quickBtns)
        {
            qb.Width = s.iconSize;
            qb.Height = s.iconSize;
            qb.CornerRadius = new CornerRadius(Math.Round(s.iconSize * 0.28));
            qb.Background = btnBg;
            qb.BorderBrush = btnBorder;
            qb.BorderThickness = new Thickness(alpha < 0.08 ? 1 : 0);
            ApplyStrokeRecursive(qb.Child, inkBrush, useShadow: !_dockIsLight);
        }
        bool v = _orient == "left" || _orient == "right";
        _grip.Width = v ? s.iconSize : 22;
        _grip.Height = v ? 22 : s.iconSize;
        RebuildGripLines();

        if (first || prevIconSize != s.iconSize) RenderPinned(_pinned);
        else UpdateRunningProcs(_runningProcs);
    }

    private static readonly DropShadowEffect SharedIconShadow = CreateFrozenShadow();
    private static DropShadowEffect CreateFrozenShadow()
    {
        var fx = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1, Opacity = 0.42 };
        fx.Freeze();
        return fx;
    }

    private static void ApplyStrokeRecursive(UIElement el, WpfBrush brush, bool useShadow)
    {
        if (el is System.Windows.Shapes.Path p)
        {
            p.Stroke = brush;
            p.Effect = useShadow ? SharedIconShadow : null;
        }
        else if (el is System.Windows.Controls.Panel panel)
        {
            foreach (UIElement c in panel.Children) ApplyStrokeRecursive(c, brush, useShadow);
        }
    }

    public void RenderPinned(List<PinnedItemDto> items)
    {
        _pinned = items;
        _appsPanel.Children.Clear();
        int sz = _settings.iconSize;

        foreach (var app in items)
        {
            var grid = new Grid { Width = sz, Height = sz };
            var bmp = UiHelpers.LoadIcon(app.icon, Math.Max(64, sz * 2));
            if (bmp != null)
            {
                var img = new System.Windows.Controls.Image
                {
                    Source = bmp,
                    Width = sz * 0.76,
                    Height = sz * 0.76,
                    Stretch = Stretch.Uniform,
                    IsHitTestVisible = false,
                    Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 5, ShadowDepth = 2, Opacity = 0.28 },
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                grid.Children.Add(img);
            }
            else
            {
                grid.Children.Add(new Border
                {
                    Width = sz * 0.56,
                    Height = sz * 0.56,
                    CornerRadius = new CornerRadius(7),
                    Background = UiHelpers.Brush(Colors.White, 0.22),
                    Child = new TextBlock
                    {
                        Text = app.name.Length > 0 ? app.name[..1] : "?",
                        Foreground = System.Windows.Media.Brushes.White,
                        FontFamily = UiHelpers.UiFont,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                });
            }

            // 现代圆角胶囊运行指示条（自适应深浅色）
            var runDot = new Border
            {
                Width = 10,
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = _runDotBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 1.5),
                Opacity = _runningProcs.Contains(app.proc) ? 1 : 0,
                IsHitTestVisible = false,
                Tag = "rundot",
            };
            grid.Children.Add(runDot);

            bool vert = _orient == "left" || _orient == "right";
            var item = new Border
            {
                Width = sz,
                Height = sz,
                Margin = vert ? new Thickness(2, 3.5, 2, 3.5) : new Thickness(3.5, 2, 3.5, 2),
                CornerRadius = new CornerRadius(Math.Round(sz * 0.28)),
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                RenderTransformOrigin = new WpfPoint(0.5, 0.5),
                RenderTransform = MakeAnimTransform(),
                Tag = app,
                Child = grid,
            };

            item.MouseEnter += (_, _) =>
            {
                AnimateDockWave(item);
                item.Background = _itemHoverBrush;
                ScheduleHover(() =>
                {
                    var pt = GetElementScreenCenterDip(item);
                    HoverAppRequested?.Invoke(app.path, app.name, pt.X, pt.Y);
                });
            };
            item.MouseLeave += (_, _) =>
            {
                ResetDockWave();
                item.Background = System.Windows.Media.Brushes.Transparent;
                if (Mouse.LeftButton != MouseButtonState.Pressed && _draggingPath == app.path) _draggingPath = null;
                CancelHover();
            };

            // 拖拽排序 + 单击启动
            item.MouseLeftButtonDown += (_, e) =>
            {
                _dragStartPt = e.GetPosition(this);
                _draggingPath = app.path;
            };
            item.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _draggingPath != app.path) return;
                var cur = e.GetPosition(this);
                if (Math.Abs(cur.X - _dragStartPt.X) > 6 || Math.Abs(cur.Y - _dragStartPt.Y) > 6)
                {
                    CancelHover();
                    item.Opacity = 0.35;
                    var data = new System.Windows.DataObject("dockpad-dock-item", app.path);
                    DragDrop.DoDragDrop(item, data, WpfDragDropEffects.Move);
                    item.Opacity = 1.0;
                    _draggingPath = null;
                    PersistCurrentOrder();
                }
            };
            item.MouseLeftButtonUp += (_, e) =>
            {
                if (_draggingPath == app.path)
                {
                    _draggingPath = null;
                    e.Handled = true;
                    CancelHover();
                    AnimateClickBounce(item);
                    bool forceNew = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                    DockAppClicked?.Invoke(app.path, app.proc, forceNew);
                }
            };
            item.DragOver += (_, e) =>
            {
                if (!e.Data.GetDataPresent("dockpad-dock-item")) return;
                e.Effects = WpfDragDropEffects.Move;
                e.Handled = true;
                var srcPath = e.Data.GetData("dockpad-dock-item") as string;
                if (srcPath == null || srcPath == app.path) return;
                var srcEl = _appsPanel.Children.OfType<Border>().FirstOrDefault(b => (b.Tag as PinnedItemDto)?.path == srcPath);
                if (srcEl == null) return;
                var pos = e.GetPosition(item);
                bool v = _orient == "left" || _orient == "right";
                bool after = v ? pos.Y > item.ActualHeight / 2 : pos.X > item.ActualWidth / 2;
                int targetIdx = _appsPanel.Children.IndexOf(item);
                int srcIdx = _appsPanel.Children.IndexOf(srcEl);
                int destIdx = after ? targetIdx + 1 : targetIdx;
                if (srcIdx < destIdx) destIdx--;
                if (destIdx != srcIdx && destIdx >= 0 && destIdx < _appsPanel.Children.Count)
                {
                    _appsPanel.Children.RemoveAt(srcIdx);
                    _appsPanel.Children.Insert(destIdx, srcEl);
                }
            };
            item.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                CancelHover();
                var cm = UiHelpers.CreateModernMenu(dark: !_dockIsLight);
                bool running = !string.IsNullOrEmpty(app.proc) && _runningProcs.Contains(app.proc);
                UiHelpers.AddModernMenuItem(cm, running ? "启动新窗口" : "打开", () => DockAppClicked?.Invoke(app.path, app.proc, true));
                UiHelpers.AddModernMenuItem(cm, "以管理员身份运行", () => LaunchAdminRequested?.Invoke(app.path));
                UiHelpers.AddModernMenuItem(cm, "打开所在位置", () => Win32Native.RevealInExplorer(app.path));
                if (running)
                {
                    UiHelpers.AddModernSeparator(cm);
                    UiHelpers.AddModernMenuItem(cm, $"关闭「{app.name}」窗口", () => CloseAppRequested?.Invoke(app.proc));
                }
                UiHelpers.AddModernSeparator(cm);
                UiHelpers.AddModernMenuItem(cm, $"从 Dock 移除「{app.name}」", () => RemoveFromDockRequested?.Invoke(app.path), danger: true);
                cm.IsOpen = true;
            };

            _appsPanel.Children.Add(item);
        }
    }

    private void PersistCurrentOrder()
    {
        var paths = _appsPanel.Children.OfType<Border>()
            .Select(b => (b.Tag as PinnedItemDto)?.path)
            .Where(p => !string.IsNullOrEmpty(p))
            .Cast<string>()
            .ToList();
        if (paths.Count > 0) DockOrderChanged?.Invoke(paths);
    }

    public void UpdateRunningProcs(HashSet<string> procs)
    {
        _runningProcs = procs;
        foreach (var b in _appsPanel.Children.OfType<Border>())
        {
            if (b.Tag is not PinnedItemDto app || b.Child is not Grid g) continue;
            var dot = g.Children.OfType<Border>().FirstOrDefault(x => x.Tag as string == "rundot");
            if (dot != null)
            {
                dot.Background = _runDotBrush;
                dot.Opacity = _runningProcs.Contains(app.proc) ? 1 : 0;
            }
        }
    }
}
