using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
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

    private double _h; // 0..360
    private double _s; // 0..1
    private double _v; // 0..1
    private bool _updatingHex;
    private bool _draggingSv;
    private bool _draggingHue;
    private bool _reverted;

    private readonly WpfColor _initial;
    private readonly Action<WpfColor>? _onLive;
    private readonly Border _svBase;
    private readonly Canvas _svCanvas;
    private readonly Border _svKnob;
    private readonly Canvas _hueCanvas;
    private readonly Border _hueKnob;
    private readonly Border _previewSwatch;
    private readonly WpfTextBox _hexBox;
    private readonly TextBlock _rgbLabel;

    public WpfColor SelectedColor { get; private set; }
    public bool Confirmed { get; private set; }

    public ColorPickerWindow(Window? owner, WpfColor initial, Action<WpfColor>? onLive = null)
    {
        _initial = initial;
        _onLive = onLive;
        SelectedColor = initial;
        RgbToHsv(initial, out _h, out _s, out _v);

        Title = "选择颜色";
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

        var titleBar = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Background = System.Windows.Media.Brushes.Transparent };
        DockPanel.SetDock(closeBtn, Dock.Right);
        titleBar.Children.Add(closeBtn);
        titleBar.Children.Add(new TextBlock
        {
            Text = "选择颜色", FontSize = 13.5, FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(Colors.White, 0.94), VerticalAlignment = VerticalAlignment.Center,
        });
        titleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };

        // 2D 饱和度 / 明度色板
        const double svW = 276, svH = 166;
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

        var hueGrid = new Grid { Width = svW, Height = 20, Margin = new Thickness(0, 12, 0, 12) };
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

        var infoRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(_previewSwatch, Dock.Left);
        DockPanel.SetDock(hexWrap, Dock.Left);
        DockPanel.SetDock(_rgbLabel, Dock.Right);
        infoRow.Children.Add(_previewSwatch);
        infoRow.Children.Add(hexWrap);
        infoRow.Children.Add(_rgbLabel);

        // 16 个精选常用色块
        var presetPanel = new WrapPanel { Width = svW + 4, Margin = new Thickness(-2, 0, -2, 14) };
        foreach (var hex in Presets)
        {
            var pc = UiHelpers.ParseHex(hex, Colors.White);
            var cell = new Border
            {
                Width = 28, Height = 22, Margin = new Thickness(3.2),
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

        var btnRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = WpfHorizontalAlignment.Right };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(okBtn);

        var body = new StackPanel { Width = svW };
        body.Children.Add(titleBar);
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
            if (!Confirmed && !_reverted)
            {
                _reverted = true;
                _onLive?.Invoke(_initial);
            }
        };

        WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SyncUi(updateHex: true, notifyLive: false);
    }

    private void CancelAndClose()
    {
        Confirmed = false;
        if (!_reverted)
        {
            _reverted = true;
            _onLive?.Invoke(_initial);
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
        if (notifyLive) _onLive?.Invoke(SelectedColor);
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
