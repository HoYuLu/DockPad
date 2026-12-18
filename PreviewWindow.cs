using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using WpfColor = System.Windows.Media.Color;

namespace DockPad;

internal sealed class PreviewWindow : Window
{
    private readonly Border _card;
    private readonly TextBlock _nameText;
    private readonly Border _closeWinBtn;
    private readonly Border _shotFrame;
    private readonly System.Windows.Controls.Image _shotImg;
    private string? _activeProc;

    public event Action<string>? ActivateWindowRequested;
    public event Action<string>? CloseWindowRequested;

    public PreviewWindow()
    {
        Title = "DockPad";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Manual;

        // 改为可点击交互，便于点击预览图直接切换窗口或关闭窗口
        UiHelpers.ApplyToolWindowStyle(this, noActivate: true, clickThrough: false);

        _nameText = new TextBlock
        {
            FontFamily = UiHelpers.UiFont,
            FontSize = 12,
            Foreground = System.Windows.Media.Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _closeWinBtn = new Border
        {
            Width = 20, Height = 20,
            CornerRadius = new CornerRadius(5),
            Background = System.Windows.Media.Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
            Visibility = Visibility.Collapsed,
            ToolTip = "关闭窗口",
            Margin = new Thickness(6, 0, 0, 0),
            Child = UiHelpers.MakeVectorIcon("M5,5 L15,15 M15,5 L5,15", 9, UiHelpers.Brush(Colors.White, 0.72), 1.8),
        };
        _closeWinBtn.MouseEnter += (_, _) => _closeWinBtn.Background = UiHelpers.HexBrush("#D93025", 0.85);
        _closeWinBtn.MouseLeave += (_, _) => _closeWinBtn.Background = System.Windows.Media.Brushes.Transparent;
        _closeWinBtn.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(_activeProc))
            {
                var p = _activeProc;
                Hide();
                CloseWindowRequested?.Invoke(p);
            }
        };

        var header = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_closeWinBtn, Dock.Right);
        header.Children.Add(_closeWinBtn);
        header.Children.Add(_nameText);

        _shotImg = new System.Windows.Controls.Image
        {
            Stretch = Stretch.Uniform,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        RenderOptions.SetBitmapScalingMode(_shotImg, BitmapScalingMode.HighQuality);

        // 截图使用圆角裁剪容器，告别直角截图顶在圆角卡片上的违和感
        _shotFrame = new Border
        {
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(0, 7, 0, 0),
            BorderBrush = UiHelpers.Brush(Colors.White, 0.12),
            BorderThickness = new Thickness(1),
            Background = UiHelpers.Brush(Colors.Black, 0.35),
            ClipToBounds = true,
            Visibility = Visibility.Collapsed,
            Child = _shotImg,
        };
        _shotFrame.SizeChanged += (_, _) =>
        {
            if (_shotFrame.ActualWidth > 0 && _shotFrame.ActualHeight > 0)
                _shotFrame.Clip = new RectangleGeometry(new Rect(0, 0, _shotFrame.ActualWidth, _shotFrame.ActualHeight), 8, 8);
        };

        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(_shotFrame);

        _card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = UiHelpers.MakeGlassBrush(WpfColor.FromRgb(24, 25, 31), 0.94),
            BorderBrush = UiHelpers.MakeSpecularBorder(dark: true, strength: 0.95),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(8),
            Child = dock,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 18,
                ShadowDepth = 5,
                Opacity = 0.42,
            },
        };
        _card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled || string.IsNullOrEmpty(_activeProc)) return;
            e.Handled = true;
            var p = _activeProc;
            Hide();
            ActivateWindowRequested?.Invoke(p);
        };

        Content = _card;
    }

    public Rect GetCardScreenRectDip()
    {
        try
        {
            double dpi = UiHelpers.GetDpiScale(this);
            var tl = _card.PointToScreen(new System.Windows.Point(0, 0));
            return new Rect(tl.X / dpi, tl.Y / dpi, _card.ActualWidth, _card.ActualHeight);
        }
        catch { return new Rect(Left, Top, ActualWidth, ActualHeight); }
    }

    public void ShowCard(BitmapSource? thumb, string label, Rect dockDipRect, string dockOrient, double anchorDipX, double anchorDipY, string? procName = null)
    {
        bool hasThumb = thumb != null;
        _activeProc = hasThumb ? procName : null;
        _nameText.Text = label ?? "";
        _nameText.HorizontalAlignment = hasThumb ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Center;
        _closeWinBtn.Visibility = hasThumb && !string.IsNullOrEmpty(procName) ? Visibility.Visible : Visibility.Collapsed;
        _shotImg.Source = thumb;
        _shotFrame.Visibility = hasThumb ? Visibility.Visible : Visibility.Collapsed;
        _card.Cursor = hasThumb ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;

        double cardW, cardH;
        if (hasThumb)
        {
            _card.CornerRadius = new CornerRadius(14);
            _card.Padding = new Thickness(11, 8, 11, 11);
            cardW = 364;
            cardH = 240;
        }
        else
        {
            _card.CornerRadius = new CornerRadius(9);
            _card.Padding = new Thickness(11, 5, 11, 5);
            double est = (label ?? "").Sum(c => c > 255 ? 13.0 : 7.2);
            cardW = Math.Clamp(est + 24, 56, 320);
            cardH = 30;
        }

        double winW = cardW + 16;
        double winH = cardH + 16;
        Width = winW;
        Height = winH;

        double gap = hasThumb ? 4 : 10;
        double dockDpi = UiHelpers.GetDpiScale(System.Windows.Application.Current?.MainWindow ?? this);
        int pxX = (int)Math.Round((dockDipRect.Left + dockDipRect.Width / 2) * dockDpi);
        int pxY = (int)Math.Round((dockDipRect.Top + dockDipRect.Height / 2) * dockDpi);
        var (area, _, _) = UiHelpers.GetScreenDipAt(pxX, pxY);

        double x, y;
        if (dockOrient == "left" || dockOrient == "right")
        {
            x = dockOrient == "left" ? dockDipRect.Right + gap : dockDipRect.Left - winW - gap;
            y = anchorDipY - winH / 2;
        }
        else
        {
            x = anchorDipX - winW / 2;
            y = dockDipRect.Top - winH - gap;
            if (y < area.Top + 4) y = dockDipRect.Bottom + gap;
        }

        Left = Math.Clamp(x, area.Left + 4, Math.Max(area.Left + 4, area.Right - winW - 4));
        Top = Math.Clamp(y, area.Top + 4, Math.Max(area.Top + 4, area.Bottom - winH - 4));

        if (!IsVisible)
        {
            _card.Opacity = 0;
            Show();
            _card.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
        }
        else
        {
            _card.BeginAnimation(OpacityProperty, null);
            _card.Opacity = 1;
        }
    }
}
