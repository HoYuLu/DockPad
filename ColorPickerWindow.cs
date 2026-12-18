using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPoint = System.Windows.Point;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DockPad;

internal sealed class ColorPickerWindow : Window
{
    private static readonly string[] Presets =
    {
        "#ffffff", "#fafafc", "#e5e5ea", "#8e8e93", "#3a3a3c", "#242428", "#1c1c1e", "#000000",
        "#0a84ff", "#32ade6", "#30d158", "#ffd60a", "#ff9f0a", "#ff453a", "#ff375f", "#bf5af2",
    };

    private static readonly (string name, string spec)[] GradientTemplates =
    {
        ("暮光", UiHelpers.TwilightGradientSpec),
        ("极光", "grad:45:#0f2027:#203a43:#2c5364"),
        ("晚霞", "grad:45:#2b1055:#753a88:#ff6b6b"),
        ("深海", "grad:45:#0b2545:#134074:#38a3a5"),
        ("晨雾", "grad:45:#e0eafc:#cfdef3:#f9e2e7"),
        ("赛博", "grad:45:#1a103c:#5b247a:#1bcedf"),
    };

    private double _h; // 0..360
    private double _s; // 0..1
    private double _v; // 0..1
    private bool _updatingHex;
    private bool _draggingSv;
    private bool _draggingHue;
    private bool _reverted;
    private bool _dirty;
    private bool _syncingAngle;

    private readonly bool _allowGradient;
    private bool _gradientMode;
    private double _gradAngle = 45;
    private readonly List<WpfColor> _stops = new();
    private int _activeStop;

    private readonly WpfColor _initial;
    private readonly string _initialSpec;
    private readonly Action<WpfColor>? _onLive;
    private readonly Action<string>? _onLiveSpec;

    private readonly Border _svBase;
    private readonly Canvas _svCanvas;
    private readonly Border _svKnob;
    private readonly Canvas _hueCanvas;
    private readonly Border _hueKnob;
    private readonly Border _previewSwatch;
    private readonly WpfTextBox _hexBox;
    private readonly TextBlock _rgbLabel;

    // 渐变模式控件（仅 allowGradient 时创建）
    private Border? _tabSolid, _tabGrad;
    private TextBlock? _tabSolidText, _tabGradText;
    private StackPanel? _gradSection;
    private Border? _gradPreviewBar;
    private StackPanel? _stopsRow;
    private Slider? _angleSlider;
    private TextBlock? _angleValueText;

    public WpfColor SelectedColor { get; private set; }
    public string SelectedSpec { get; private set; }
    public bool Confirmed { get; private set; }

    public ColorPickerWindow(Window? owner, WpfColor initial, Action<WpfColor>? onLive = null)
        : this(owner, UiHelpers.ToHex(initial), allowGradient: false, onLiveColor: onLive, onLiveSpec: null)
    {
    }

    public ColorPickerWindow(Window? owner, string initialSpec, Action<string>? onLiveSpec = null)
        : this(owner, initialSpec, allowGradient: true, onLiveColor: null, onLiveSpec: onLiveSpec)
    {
    }

    private ColorPickerWindow(Window? owner, string initialSpec, bool allowGradient, Action<WpfColor>? onLiveColor, Action<string>? onLiveSpec)
    {
        _allowGradient = allowGradient;
        _onLive = onLiveColor;
        _onLiveSpec = onLiveSpec;

        if (allowGradient && UiHelpers.TryParseGradient(initialSpec, out var ang, out var parsedStops))
        {
            _gradientMode = true;
            _gradAngle = ang;
            _stops.AddRange(parsedStops);
            _initial = parsedStops[0];
            _initialSpec = UiHelpers.FormatGradient(ang, parsedStops);
        }
        else
        {
            _gradientMode = false;
            _initial = UiHelpers.ParseHex(initialSpec, WpfColor.FromRgb(28, 28, 30));
            _initialSpec = UiHelpers.ToHex(_initial);
            // 从当前纯色出发预设一个柔和的默认双色渐变，切到“渐变”立刻有好看起点
            _stops.Add(_initial);
            _stops.Add(ShiftPartnerColor(_initial));
            _gradAngle = 45;
        }

        SelectedColor = _initial;
        SelectedSpec = _initialSpec;
        RgbToHsv(_initial, out _h, out _s, out _v);

        Title = allowGradient ? "选择颜色与渐变" : "选择颜色";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = UiHelpers.UiFont;
        if (owner != null) Owner = owner;

        UiHelpers.ApplyToolWindowStyle(this);

        // 标题栏
        var closeBtn = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(7),
            Background = System.Windows.Media.Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
            Child = UiHelpers.MakeVectorIcon("M5,5 L14,14 M14,5 L5,14", 9.5, UiHelpers.Brush(Colors.White, 0.65), 1.8),
        };
        closeBtn.MouseEnter += (_, _) => closeBtn.Background = UiHelpers.Brush(Colors.White, 0.14);
        closeBtn.MouseLeave += (_, _) => closeBtn.Background = System.Windows.Media.Brushes.Transparent;
        closeBtn.MouseLeftButtonDown += (_, e) => e.Handled = true;
        closeBtn.MouseLeftButtonUp += (_, e) => { e.Handled = true; CancelAndClose(); };

        var titleBar = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = System.Windows.Media.Brushes.Transparent };
        DockPanel.SetDock(closeBtn, Dock.Right);
        titleBar.Children.Add(closeBtn);
        titleBar.Children.Add(new TextBlock
        {
            Text = allowGradient ? "选择颜色 / 渐变" : "选择颜色",
            FontSize = 13.5, FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(Colors.White, 0.94), VerticalAlignment = VerticalAlignment.Center,
        });
        titleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };

        const double svW = 286, svH = 156;

        var body = new StackPanel { Width = svW };
        body.Children.Add(titleBar);

        if (_allowGradient)
        {
            body.Children.Add(BuildModeSwitcher());
            _gradSection = BuildGradientSection();
            body.Children.Add(_gradSection);
        }

        // 2D 饱和度 / 明度色板
        _svBase = new Border { CornerRadius = new CornerRadius(10) };
        var whiteGrad = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = new LinearGradientBrush(Colors.White, WpfColor.FromArgb(0, 255, 255, 255), new WpfPoint(0, 0.5), new WpfPoint(1, 0.5)),
        };
        var blackGrad = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = new LinearGradientBrush(WpfColor.FromArgb(0, 0, 0, 0), Colors.Black, new WpfPoint(0.5, 0), new WpfPoint(0.5, 1)),
        };

        _svKnob = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
            BorderBrush = System.Windows.Media.Brushes.White,
            BorderThickness = new Thickness(2.2),
            Background = System.Windows.Media.Brushes.Transparent,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 0, Opacity = 0.7 },
        };
        _svCanvas = new Canvas { Width = svW, Height = svH, Background = System.Windows.Media.Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Cross };
        _svCanvas.Children.Add(_svKnob);

        var svGrid = new Grid { Width = svW, Height = svH, ClipToBounds = true };
        svGrid.Children.Add(_svBase);
        svGrid.Children.Add(whiteGrad);
        svGrid.Children.Add(blackGrad);
        svGrid.Children.Add(_svCanvas);

        _svCanvas.MouseLeftButtonDown += (_, e) =>
        {
            _draggingSv = true;
            _svCanvas.CaptureMouse();
            UpdateSvFromPoint(e.GetPosition(_svCanvas));
        };
        _svCanvas.MouseMove += (_, e) => { if (_draggingSv) UpdateSvFromPoint(e.GetPosition(_svCanvas)); };
        _svCanvas.MouseLeftButtonUp += (_, _) => { _draggingSv = false; _svCanvas.ReleaseMouseCapture(); };

        // 彩虹色相条
        const double hueH = 14;
        var rainbow = new LinearGradientBrush { StartPoint = new WpfPoint(0, 0.5), EndPoint = new WpfPoint(1, 0.5) };
        rainbow.GradientStops.Add(new GradientStop(WpfColor.FromRgb(255, 0, 0), 0.00));
        rainbow.GradientStops.Add(new GradientStop(WpfColor.FromRgb(255, 255, 0), 0.167));
        rainbow.GradientStops.Add(new GradientStop(WpfColor.FromRgb(0, 255, 0), 0.333));
        rainbow.GradientStops.Add(new GradientStop(WpfColor.FromRgb(0, 255, 255), 0.50));
        rainbow.GradientStops.Add(new GradientStop(WpfColor.FromRgb(0, 0, 255), 0.667));
        rainbow.GradientStops.Add(new GradientStop(WpfColor.FromRgb(255, 0, 255), 0.833));
        rainbow.GradientStops.Add(new GradientStop(WpfColor.FromRgb(255, 0, 0), 1.00));

        var hueBar = new Border { Height = hueH, CornerRadius = new CornerRadius(7), Background = rainbow, VerticalAlignment = VerticalAlignment.Center };
        _hueKnob = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
            Background = System.Windows.Media.Brushes.White,
            BorderBrush = UiHelpers.Brush(Colors.Black, 0.28),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1, Opacity = 0.45 },
        };
        _hueCanvas = new Canvas { Width = svW, Height = 20, Background = System.Windows.Media.Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
        _hueCanvas.Children.Add(_hueKnob);

        var hueGrid = new Grid { Width = svW, Height = 20, Margin = new Thickness(0, 10, 0, 10) };
        hueGrid.Children.Add(hueBar);
        hueGrid.Children.Add(_hueCanvas);

        _hueCanvas.MouseLeftButtonDown += (_, e) =>
        {
            _draggingHue = true;
            _hueCanvas.CaptureMouse();
            UpdateHueFromPoint(e.GetPosition(_hueCanvas));
        };
        _hueCanvas.MouseMove += (_, e) => { if (_draggingHue) UpdateHueFromPoint(e.GetPosition(_hueCanvas)); };
        _hueCanvas.MouseLeftButtonUp += (_, _) => { _draggingHue = false; _hueCanvas.ReleaseMouseCapture(); };

        // 实时色块 + Hex 输入 + RGB 显示
        _previewSwatch = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.22),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 10, 0),
        };
        _hexBox = new WpfTextBox
        {
            Width = 96, FontSize = 13, FontFamily = new System.Windows.Media.FontFamily("Consolas, Segoe UI"),
            Foreground = System.Windows.Media.Brushes.White,
            CaretBrush = System.Windows.Media.Brushes.White,
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            MaxLength = 7,
        };
        var hexWrap = new Border
        {
            Height = 34, CornerRadius = new CornerRadius(8),
            Background = UiHelpers.Brush(Colors.White, 0.08),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 0, 9, 0),
            Child = _hexBox,
        };
        _hexBox.GotKeyboardFocus += (_, _) => hexWrap.BorderBrush = UiHelpers.HexBrush("#0A84FF");
        _hexBox.LostKeyboardFocus += (_, _) => hexWrap.BorderBrush = UiHelpers.Brush(Colors.White, 0.14);
        _hexBox.TextChanged += (_, _) =>
        {
            if (_updatingHex) return;
            var txt = _hexBox.Text.Trim();
            if (!txt.StartsWith('#')) txt = "#" + txt;
            if (txt.Length == 7 && System.Text.RegularExpressions.Regex.IsMatch(txt, "^#[0-9a-fA-F]{6}$"))
            {
                var c = UiHelpers.ParseHex(txt, SelectedColor);
                RgbToHsv(c, out _h, out _s, out _v);
                SyncUi(updateHex: false, notifyLive: true);
            }
        };

        _rgbLabel = new TextBlock
        {
            FontSize = 11.5,
            Foreground = UiHelpers.Brush(Colors.White, 0.52),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Right,
        };

        var infoRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_previewSwatch, Dock.Left);
        DockPanel.SetDock(hexWrap, Dock.Left);
        DockPanel.SetDock(_rgbLabel, Dock.Right);
        infoRow.Children.Add(_previewSwatch);
        infoRow.Children.Add(hexWrap);
        infoRow.Children.Add(_rgbLabel);

        // 16 个精选常用色块（渐变模式下点击直接应用到当前选中色标）
        var presetPanel = new WrapPanel { Width = svW + 4, Margin = new Thickness(-2, 0, -2, 12) };
        foreach (var hex in Presets)
        {
            var pc = UiHelpers.ParseHex(hex, Colors.White);
            var cell = new Border
            {
                Width = 29.5, Height = 21, Margin = new Thickness(3.1),
                CornerRadius = new CornerRadius(6),
                Background = UiHelpers.Brush(pc),
                BorderBrush = UiHelpers.Brush(Colors.White, 0.2),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = hex,
            };
            cell.MouseEnter += (_, _) => cell.BorderBrush = UiHelpers.HexBrush("#0A84FF");
            cell.MouseLeave += (_, _) => cell.BorderBrush = UiHelpers.Brush(Colors.White, 0.2);
            cell.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                RgbToHsv(pc, out _h, out _s, out _v);
                SyncUi(updateHex: true, notifyLive: true);
            };
            presetPanel.Children.Add(cell);
        }

        // 底部按钮
        var btnSec = UiHelpers.MakeModernButtonStyle("#18FFFFFF", "#2AFFFFFF", "#38FFFFFF", "#EFFFFFFF", "#22FFFFFF", 8);
        var btnPri = UiHelpers.MakeModernButtonStyle("#FF0A84FF", "#FF2492FF", "#FF006EDC", "#FFFFFFFF", "#FF0A84FF", 8);

        var cancelBtn = new WpfButton { Content = "取消", FontSize = 12.5, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0), Style = btnSec };
        cancelBtn.Click += (_, _) => CancelAndClose();
        var okBtn = new WpfButton { Content = "确定", FontSize = 12.5, Padding = new Thickness(18, 7, 18, 7), Style = btnPri };
        okBtn.Click += (_, _) => { Confirmed = true; Close(); };

        var btnRow = new StackPanel { Orientation = WpfOrientation.Horizontal, HorizontalAlignment = WpfHorizontalAlignment.Right };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(okBtn);

        body.Children.Add(svGrid);
        body.Children.Add(hueGrid);
        body.Children.Add(infoRow);
        body.Children.Add(presetPanel);
        body.Children.Add(btnRow);

        Content = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 14, 16, 16),
            Margin = new Thickness(14),
            Background = UiHelpers.MakeGlassBrush(WpfColor.FromRgb(30, 31, 38), 0.97),
            BorderBrush = UiHelpers.MakeSpecularBorder(dark: true, strength: 0.9),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 26, ShadowDepth = 8, Opacity = 0.52 },
            Child = body,
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; CancelAndClose(); }
            else if (e.Key == Key.Enter && !cancelBtn.IsFocused) { e.Handled = true; Confirmed = true; Close(); }
        };
        Closing += (_, _) =>
        {
            if (!Confirmed && _dirty && !_reverted)
            {
                _reverted = true;
                _onLive?.Invoke(_initial);
                _onLiveSpec?.Invoke(_initialSpec);
            }
        };

        WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SyncModeUi(notifyLive: false);
        SyncUi(updateHex: true, notifyLive: false);
    }

    private Border BuildModeSwitcher()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        _tabSolidText = new TextBlock { Text = "纯色", FontSize = 12, FontWeight = FontWeights.Medium, HorizontalAlignment = WpfHorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _tabSolid = new Border { Height = 28, CornerRadius = new CornerRadius(7), Cursor = System.Windows.Input.Cursors.Hand, Child = _tabSolidText };
        _tabSolid.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!_gradientMode) return;
            _gradientMode = false;
            RgbToHsv(_stops[Math.Clamp(_activeStop, 0, _stops.Count - 1)], out _h, out _s, out _v);
            SyncModeUi(notifyLive: true);
            SyncUi(updateHex: true, notifyLive: true);
        };

        _tabGradText = new TextBlock { Text = "自定义渐变", FontSize = 12, FontWeight = FontWeights.Medium, HorizontalAlignment = WpfHorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _tabGrad = new Border { Height = 28, CornerRadius = new CornerRadius(7), Cursor = System.Windows.Input.Cursors.Hand, Child = _tabGradText };
        _tabGrad.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (_gradientMode) return;
            _gradientMode = true;
            if (_stops.Count < 2)
            {
                _stops.Clear();
                _stops.Add(SelectedColor);
                _stops.Add(ShiftPartnerColor(SelectedColor));
            }
            else
            {
                _stops[0] = SelectedColor;
            }
            _activeStop = 0;
            RgbToHsv(_stops[0], out _h, out _s, out _v);
            SyncModeUi(notifyLive: true);
            SyncUi(updateHex: true, notifyLive: true);
        };

        Grid.SetColumn(_tabSolid, 0);
        Grid.SetColumn(_tabGrad, 1);
        grid.Children.Add(_tabSolid);
        grid.Children.Add(_tabGrad);

        return new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(3),
            Margin = new Thickness(0, 0, 0, 10),
            Background = UiHelpers.Brush(Colors.White, 0.07),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.10),
            BorderThickness = new Thickness(1),
            Child = grid,
        };
    }

    private StackPanel BuildGradientSection()
    {
        var sec = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

        // 实时渐变预览条
        _gradPreviewBar = new Border
        {
            Height = 32,
            CornerRadius = new CornerRadius(9),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.24),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 8),
        };
        sec.Children.Add(_gradPreviewBar);

        // 色标栏 + 增删/反转按钮
        _stopsRow = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var actions = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var addBtn = MakeTinyBtn("+", "增加色标（最多 4 色）", () =>
        {
            if (_stops.Count >= 4) return;
            var a = _stops[_activeStop];
            var b = _stops[Math.Min(_stops.Count - 1, _activeStop + 1)];
            var mid = _activeStop < _stops.Count - 1
                ? WpfColor.FromRgb((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2))
                : ShiftPartnerColor(a);
            int insertIdx = Math.Min(_stops.Count, _activeStop + 1);
            _stops.Insert(insertIdx, mid);
            _activeStop = insertIdx;
            RgbToHsv(mid, out _h, out _s, out _v);
            RebuildStopsRow();
            SyncUi(updateHex: true, notifyLive: true);
        });
        var delBtn = MakeTinyBtn("−", "删除当前色标（最少 2 色）", () =>
        {
            if (_stops.Count <= 2) return;
            _stops.RemoveAt(_activeStop);
            _activeStop = Math.Clamp(_activeStop, 0, _stops.Count - 1);
            RgbToHsv(_stops[_activeStop], out _h, out _s, out _v);
            RebuildStopsRow();
            SyncUi(updateHex: true, notifyLive: true);
        });
        var revBtn = MakeTinyBtn("⇄", "反转渐变方向", () =>
        {
            _stops.Reverse();
            _activeStop = _stops.Count - 1 - _activeStop;
            RgbToHsv(_stops[_activeStop], out _h, out _s, out _v);
            RebuildStopsRow();
            SyncUi(updateHex: true, notifyLive: true);
        });
        actions.Children.Add(addBtn);
        actions.Children.Add(delBtn);
        actions.Children.Add(revBtn);

        var stopBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(actions, Dock.Right);
        stopBar.Children.Add(actions);
        stopBar.Children.Add(_stopsRow);
        sec.Children.Add(stopBar);

        // 角度调节行：4 个快捷方向 + 0..360° 滑块 + 读数
        var angleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var dirPanel = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var (glyph, deg) in new[] { ("→", 0), ("↘", 45), ("↓", 90), ("↙", 135) })
        {
            int targetDeg = deg;
            dirPanel.Children.Add(MakeTinyBtn(glyph, $"{deg}°", () =>
            {
                _gradAngle = targetDeg;
                SyncAngleSlider();
                SyncGradientPreview(notifyLive: true);
            }));
        }
        _angleValueText = new TextBlock
        {
            Width = 34, TextAlignment = TextAlignment.Right, FontSize = 11.5,
            Foreground = UiHelpers.Brush(Colors.White, 0.62), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        _angleSlider = new Slider
        {
            Minimum = 0, Maximum = 360, IsSnapToTickEnabled = true, TickFrequency = 1,
            Style = UiHelpers.MakeModernSliderStyle(dark: true),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _angleSlider.ValueChanged += (_, _) =>
        {
            if (_syncingAngle) return;
            _gradAngle = Math.Round(_angleSlider.Value) % 360;
            if (_angleValueText != null) _angleValueText.Text = $"{(int)_gradAngle}°";
            SyncGradientPreview(notifyLive: true);
        };
        DockPanel.SetDock(dirPanel, Dock.Left);
        DockPanel.SetDock(_angleValueText, Dock.Right);
        angleRow.Children.Add(dirPanel);
        angleRow.Children.Add(_angleValueText);
        angleRow.Children.Add(_angleSlider);
        sec.Children.Add(angleRow);

        // 6 个一键渐变灵感条（套用后可继续改色标和角度）
        var tplGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6 };
        foreach (var (name, spec) in GradientTemplates)
        {
            string s = spec;
            var chip = new Border
            {
                Height = 20, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(6),
                Background = UiHelpers.MakeSurfaceBrush(s, 1.0, Colors.Black),
                BorderBrush = UiHelpers.Brush(Colors.White, 0.24), BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"{name}（点击套用并微调）",
            };
            chip.MouseEnter += (_, _) => chip.BorderBrush = UiHelpers.HexBrush("#0A84FF");
            chip.MouseLeave += (_, _) => chip.BorderBrush = UiHelpers.Brush(Colors.White, 0.24);
            chip.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (!UiHelpers.TryParseGradient(s, out var ang, out var parsed)) return;
                _gradAngle = ang;
                _stops.Clear();
                _stops.AddRange(parsed);
                _activeStop = 0;
                RgbToHsv(_stops[0], out _h, out _s, out _v);
                SyncAngleSlider();
                RebuildStopsRow();
                SyncUi(updateHex: true, notifyLive: true);
            };
            tplGrid.Children.Add(chip);
        }
        sec.Children.Add(tplGrid);

        return sec;
    }

    private static Border MakeTinyBtn(string text, string tip, Action onClick)
    {
        var b = new Border
        {
            Width = 24, Height = 24, Margin = new Thickness(2, 0, 0, 0), CornerRadius = new CornerRadius(6),
            Background = UiHelpers.Brush(Colors.White, 0.08),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.14),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = tip,
            Child = new TextBlock
            {
                Text = text, FontSize = 12, Foreground = UiHelpers.Brush(Colors.White, 0.88),
                HorizontalAlignment = WpfHorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        b.MouseEnter += (_, _) => b.Background = UiHelpers.Brush(Colors.White, 0.18);
        b.MouseLeave += (_, _) => b.Background = UiHelpers.Brush(Colors.White, 0.08);
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    private void RebuildStopsRow()
    {
        if (_stopsRow == null) return;
        _stopsRow.Children.Clear();
        for (int i = 0; i < _stops.Count; i++)
        {
            int idx = i;
            bool sel = idx == _activeStop;
            var dot = new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(7),
                Background = UiHelpers.Brush(_stops[idx]),
                BorderBrush = UiHelpers.Brush(Colors.White, 0.45), BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 5, 0),
            };
            var pill = new Border
            {
                Height = 24, Padding = new Thickness(6, 0, 7, 0), Margin = new Thickness(0, 0, 4, 0),
                CornerRadius = new CornerRadius(7),
                Background = sel ? UiHelpers.HexBrush("#0A84FF", 0.24) : UiHelpers.Brush(Colors.White, 0.07),
                BorderBrush = sel ? UiHelpers.HexBrush("#0A84FF") : UiHelpers.Brush(Colors.White, 0.14),
                BorderThickness = new Thickness(sel ? 1.4 : 1),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"色标 {idx + 1}（{UiHelpers.ToHex(_stops[idx])}）",
                Child = new StackPanel
                {
                    Orientation = WpfOrientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        dot,
                        new TextBlock { Text = $"{idx + 1}", FontSize = 11, Foreground = UiHelpers.Brush(Colors.White, sel ? 0.96 : 0.72), VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            };
            pill.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _activeStop = idx;
                RgbToHsv(_stops[idx], out _h, out _s, out _v);
                RebuildStopsRow();
                SyncUi(updateHex: true, notifyLive: false);
            };
            _stopsRow.Children.Add(pill);
        }
    }

    private void SyncModeUi(bool notifyLive)
    {
        if (!_allowGradient) return;
        if (_tabSolid != null && _tabSolidText != null)
        {
            _tabSolid.Background = !_gradientMode ? UiHelpers.HexBrush("#0A84FF") : System.Windows.Media.Brushes.Transparent;
            _tabSolidText.Foreground = !_gradientMode ? System.Windows.Media.Brushes.White : UiHelpers.Brush(Colors.White, 0.62);
        }
        if (_tabGrad != null && _tabGradText != null)
        {
            _tabGrad.Background = _gradientMode ? UiHelpers.HexBrush("#0A84FF") : System.Windows.Media.Brushes.Transparent;
            _tabGradText.Foreground = _gradientMode ? System.Windows.Media.Brushes.White : UiHelpers.Brush(Colors.White, 0.62);
        }
        if (_gradSection != null)
            _gradSection.Visibility = _gradientMode ? Visibility.Visible : Visibility.Collapsed;
        if (_gradientMode)
        {
            SyncAngleSlider();
            RebuildStopsRow();
            SyncGradientPreview(notifyLive);
        }
    }

    private void SyncAngleSlider()
    {
        if (_angleSlider == null || _angleValueText == null) return;
        _syncingAngle = true;
        _angleSlider.Value = Math.Clamp(_gradAngle, 0, 360);
        _angleValueText.Text = $"{(int)Math.Round(_gradAngle) % 360}°";
        _syncingAngle = false;
    }

    private void SyncGradientPreview(bool notifyLive)
    {
        if (!_gradientMode || _stops.Count < 2) return;
        if (_gradPreviewBar != null)
            _gradPreviewBar.Background = UiHelpers.MakeGradientBrush(_gradAngle, _stops, 1.0);
        SelectedSpec = UiHelpers.FormatGradient(_gradAngle, _stops);
        if (notifyLive)
        {
            _dirty = true;
            _onLiveSpec?.Invoke(SelectedSpec);
        }
    }

    private static WpfColor ShiftPartnerColor(WpfColor c)
    {
        RgbToHsv(c, out var h, out var s, out var v);
        double nh = (h + 48) % 360;
        double ns = Math.Clamp(s < 0.18 ? 0.42 : s, 0.25, 0.85);
        double nv = v < 0.35 ? Math.Min(0.75, v + 0.32) : Math.Max(0.28, v - 0.18);
        return HsvToRgb(nh, ns, nv);
    }

    private void CancelAndClose()
    {
        Confirmed = false;
        if (_dirty && !_reverted)
        {
            _reverted = true;
            _onLive?.Invoke(_initial);
            _onLiveSpec?.Invoke(_initialSpec);
        }
        Close();
    }

    private void UpdateSvFromPoint(WpfPoint p)
    {
        _s = Math.Clamp(p.X / _svCanvas.Width, 0, 1);
        _v = Math.Clamp(1.0 - p.Y / _svCanvas.Height, 0, 1);
        SyncUi(updateHex: true, notifyLive: true);
    }

    private void UpdateHueFromPoint(WpfPoint p)
    {
        _h = Math.Clamp(p.X / _hueCanvas.Width, 0, 1) * 360.0;
        if (_h >= 360.0) _h = 359.99;
        SyncUi(updateHex: true, notifyLive: true);
    }

    private void SyncUi(bool updateHex, bool notifyLive)
    {
        _svBase.Background = UiHelpers.Brush(HsvToRgb(_h, 1, 1));
        Canvas.SetLeft(_svKnob, _s * _svCanvas.Width - _svKnob.Width / 2);
        Canvas.SetTop(_svKnob, (1.0 - _v) * _svCanvas.Height - _svKnob.Height / 2);
        Canvas.SetLeft(_hueKnob, (_h / 360.0) * _hueCanvas.Width - _hueKnob.Width / 2);
        Canvas.SetTop(_hueKnob, (_hueCanvas.Height - _hueKnob.Height) / 2);

        SelectedColor = HsvToRgb(_h, _s, _v);
        _previewSwatch.Background = UiHelpers.Brush(SelectedColor);
        _rgbLabel.Text = $"{SelectedColor.R}, {SelectedColor.G}, {SelectedColor.B}";

        if (updateHex)
        {
            _updatingHex = true;
            _hexBox.Text = UiHelpers.ToHex(SelectedColor);
            _updatingHex = false;
        }

        if (_gradientMode && _stops.Count >= 2)
        {
            _activeStop = Math.Clamp(_activeStop, 0, _stops.Count - 1);
            _stops[_activeStop] = SelectedColor;
            // 仅更新当前色标圆点颜色，拖动时避免整排重建
            if (_stopsRow != null && _activeStop < _stopsRow.Children.Count
                && _stopsRow.Children[_activeStop] is Border pill
                && pill.Child is StackPanel sp && sp.Children.Count > 0 && sp.Children[0] is Border dot)
            {
                dot.Background = UiHelpers.Brush(SelectedColor);
                pill.ToolTip = $"色标 {_activeStop + 1}（{UiHelpers.ToHex(SelectedColor)}）";
            }
            SyncGradientPreview(notifyLive);
        }
        else
        {
            SelectedSpec = UiHelpers.ToHex(SelectedColor);
            if (notifyLive)
            {
                _dirty = true;
                _onLive?.Invoke(SelectedColor);
                _onLiveSpec?.Invoke(SelectedSpec);
            }
        }
    }

    private static WpfColor HsvToRgb(double h, double s, double v)
    {
        double c = v * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return WpfColor.FromRgb(
            (byte)Math.Clamp(Math.Round((r + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((g + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((b + m) * 255), 0, 255));
    }

    private static void RgbToHsv(WpfColor col, out double h, out double s, out double v)
    {
        double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double d = max - min;
        v = max;
        s = max == 0 ? 0 : d / max;
        if (d == 0) h = 0;
        else if (max == r) h = 60 * (((g - b) / d) % 6);
        else if (max == g) h = 60 * (((b - r) / d) + 2);
        else h = 60 * (((r - g) / d) + 4);
        if (h < 0) h += 360;
    }
}
