using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using WpfBrush = System.Windows.Media.Brush;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using Control = System.Windows.Controls.Control;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfColor = System.Windows.Media.Color;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPoint = System.Windows.Point;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DockPad;

internal sealed class GridWindow : Window
{
    private static readonly CompareInfo ZhCompare = new CultureInfo("zh-CN").CompareInfo;

    private readonly AppService _apps;
    private readonly SettingsStore _settingsStore;
    private readonly Action<SettingsModel> _onSettingsChanged;
    private readonly Action _onAppsMutated;
    private readonly Action<string> _onLaunch;
    private readonly Action<string> _onLaunchAdmin;
    private readonly Action _onToggleSettings;
    private readonly Action<string[]> _onExternalDrop;
    private readonly Func<Task> _onPickApp;
    private readonly Func<Task> _onScanApps;
    private readonly Func<Task> _onImportFolder;

    private SettingsModel _settings = new();
    private List<AppItemDto> _allApps = new();
    private List<string> _groups = new();
    private List<string> _lockedGroups = new();
    private List<string> _passwordGroups = new();
    private HashSet<string> _dockPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unlockedSession = new();

    private string _currentGroup = "";
    private string _sortMode = "manual";
    private bool _onlyMissing;
    private bool _batchMode;
    private readonly HashSet<string> _batchSel = new(StringComparer.OrdinalIgnoreCase);
    private int _kbdIdx = -1;
    private bool _modalOpen;
    private Action? _onModalEscape;
    private Action? _onModalEnter;
    private bool _nativeDialogOpen;
    private bool _contextMenuOpen;
    private bool _dataDirty = true;
    private bool _hasAppliedSettings;
    private bool _isDarkTheme;
    private bool _hiding;
    private DateTime _shownAt = DateTime.MinValue;
    public DateTime LastHiddenAt { get; private set; } = DateTime.MinValue;

    private string? _dragAppPath;
    private WpfPoint _dragStartPt;
    private bool _dragMovedToGroup;
    private List<string>? _dragStartOrder;
    private string? _dragTabName;

    // UI refs
    private readonly Border _veil;
    private readonly Border _dragHandle;
    private readonly Border _searchBoxBorder;
    private readonly System.Windows.Shapes.Path _searchIcon;
    private readonly WpfTextBox _searchBox;
    private readonly TextBlock _searchPlaceholder;
    private readonly Border _searchClearBtn;
    private readonly System.Windows.Shapes.Path _searchClearIcon;
    private readonly WrapPanel _tabsPanel;
    private readonly ScrollViewer _gridScroll;
    private readonly WrapPanel _gridPanel;
    private readonly TextBlock _emptyText;
    private readonly Border _addBtn;
    private readonly Border _sortBtn;
    private readonly Border _toneBtn;
    private readonly Border _settingsBtn;
    private readonly Border _sortPopup;
    private Border _missingFilterRow = null!;
    private readonly Border _tonePopup;
    private readonly Border _trashZone;
    private readonly Border _batchBar;
    private readonly TextBlock _batchCountText;
    private readonly WpfButton _batchMoveBtn;
    private readonly WpfButton _batchPinBtn;
    private readonly WpfButton _batchDelBtn;
    private readonly Border _dropOverlay;
    private readonly Grid _modalHost;
    private readonly ScaleTransform _veilScale = new(1, 1);

    // Tone popup controls
    private Slider _sDockAlpha = null!, _sPanelAlpha = null!, _sDockIcon = null!, _sGridIcon = null!;
    private TextBlock _vDockAlpha = null!, _vPanelAlpha = null!, _vDockIcon = null!, _vGridIcon = null!;
    private Border _cDock = null!, _cDockBtn = null!, _cPanel = null!, _cName = null!;
    private bool _syncingTone;

    // Theme brushes
    private WpfBrush _appNameBrush = System.Windows.Media.Brushes.White;
    private DropShadowEffect? _appNameShadow;
    private WpfBrush _toolBg = UiHelpers.Brush(Colors.White, 0.78);
    private WpfBrush _toolHoverBg = UiHelpers.Brush(Colors.White, 0.95);
    private WpfBrush _toolLine = UiHelpers.Brush(Colors.Black, 0.08);
    private WpfBrush _toolInk = UiHelpers.HexBrush("#17171a");
    private WpfBrush _toolInkDim = UiHelpers.Brush(Colors.Black, 0.55);
    private WpfBrush _tabSelBg = UiHelpers.HexBrush("#1c1c1e");
    private WpfBrush _tabSelInk = System.Windows.Media.Brushes.White;
    private WpfBrush _fieldHover = UiHelpers.Brush(Colors.Black, 0.08);
    private readonly Style _lightSliderStyle = UiHelpers.MakeModernSliderStyle(dark: false);
    private readonly Style _darkSliderStyle = UiHelpers.MakeModernSliderStyle(dark: true);
    private readonly Style _btnNeutralLight = UiHelpers.MakeModernButtonStyle("#14000000", "#22000000", "#30000000", "#17171A");
    private readonly Style _btnNeutralDark = UiHelpers.MakeModernButtonStyle("#18FFFFFF", "#2AFFFFFF", "#38FFFFFF", "#F2FFFFFF", "#22FFFFFF");
    private readonly Style _btnPrimary = UiHelpers.MakeModernButtonStyle("#0A84FF", "#0070E0", "#005EC4", "#FFFFFF");
    private readonly Style _btnDanger = UiHelpers.MakeModernButtonStyle("#E5484D", "#D13438", "#BA262A", "#FFFFFF");
    private readonly Style _btnBatch = UiHelpers.MakeModernButtonStyle("#24FFFFFF", "#38FFFFFF", "#4AFFFFFF", "#FFFFFF");

    private static readonly DropShadowEffect TransparentNameShadow = CreateFrozenTextShadow();
    private static DropShadowEffect CreateFrozenTextShadow()
    {
        var fx = new DropShadowEffect { Color = Colors.Black, BlurRadius = 5, ShadowDepth = 1, Direction = 270, Opacity = 0.88 };
        fx.Freeze();
        return fx;
    }

    public bool HasModalOpen => _modalOpen || _nativeDialogOpen || _contextMenuOpen;
    public bool KeepOpenOnBlur { get; set; }

    public GridWindow(
        AppService apps,
        SettingsStore settingsStore,
        Action<SettingsModel> onSettingsChanged,
        Action onAppsMutated,
        Action<string> onLaunch,
        Action<string> onLaunchAdmin,
        Action onToggleSettings,
        Action<string[]> onExternalDrop,
        Func<Task> onPickApp,
        Func<Task> onScanApps,
        Func<Task> onImportFolder)
    {
        _apps = apps;
        _settingsStore = settingsStore;
        _onSettingsChanged = onSettingsChanged;
        _onAppsMutated = onAppsMutated;
        _onLaunch = onLaunch;
        _onLaunchAdmin = onLaunchAdmin;
        _onToggleSettings = onToggleSettings;
        _onExternalDrop = onExternalDrop;
        _onPickApp = onPickApp;
        _onScanApps = onScanApps;
        _onImportFolder = onImportFolder;

        Title = "DockPad";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.CanResize;
        MinWidth = 640;
        MinHeight = 420;
        AllowDrop = true;
        FontFamily = UiHelpers.UiFont;

        UiHelpers.ApplyToolWindowStyle(this);
        SourceInitialized += (_, _) =>
        {
            var src = System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            src?.AddHook(ResizeWndProcHook);
        };

        // 尺寸与位置（全部用 WPF 逻辑像素 DIP，适配高 DPI）
        var wa = SystemParameters.WorkArea;
        double w = Math.Clamp(Math.Round(wa.Width * 0.66), 760, Math.Min(1320, wa.Width - 40));
        double h = Math.Clamp(Math.Round(wa.Height * 0.72), 500, Math.Min(860, wa.Height - 40));
        Width = w;
        Height = h;
        RestorePosition(wa, w, h);

        // ---- 顶栏 ----
        _dragHandle = new Border
        {
            Width = 52, Height = 4.5,
            CornerRadius = new CornerRadius(2.5),
            Background = UiHelpers.Brush(Colors.Gray, 0.42),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 0, 0),
            Cursor = System.Windows.Input.Cursors.SizeAll,
        };

        // 搜索框
        _searchIcon = UiHelpers.MakeVectorIcon("M11,4 A7,7 0 1 0 11,18 A7,7 0 1 0 11,4 Z M20,20 L16.5,16.5", 15, UiHelpers.Brush(Colors.Gray, 0.7), 2);
        _searchIcon.Margin = new Thickness(13, 0, 8, 0);
        _searchIcon.VerticalAlignment = VerticalAlignment.Center;

        _searchBox = new WpfTextBox
        {
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 14,
            FontFamily = UiHelpers.UiFont,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 0, 28, 0),
        };
        _searchPlaceholder = new TextBlock
        {
            Text = "搜索应用（支持全拼 / 首字母 / 分类）…",
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Margin = new Thickness(2, 0, 0, 0),
        };
        _searchClearIcon = UiHelpers.MakeVectorIcon("M5,5 L13,13 M13,5 L5,13", 9, _toolInk, 1.9);
        _searchClearBtn = new Border
        {
            Width = 22, Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = UiHelpers.Brush(WpfColor.FromRgb(128, 128, 136), 0.24),
            HorizontalAlignment = WpfHorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Visibility = Visibility.Collapsed,
            Tag = "interactive",
            Child = _searchClearIcon,
        };
        _searchClearBtn.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _searchBox.Text = "";
            _searchBox.Focus();
        };

        var searchInner = new Grid();
        searchInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_searchIcon, 0);
        Grid.SetColumn(_searchPlaceholder, 1);
        Grid.SetColumn(_searchBox, 1);
        Grid.SetColumn(_searchClearBtn, 1);
        searchInner.Children.Add(_searchIcon);
        searchInner.Children.Add(_searchPlaceholder);
        searchInner.Children.Add(_searchBox);
        searchInner.Children.Add(_searchClearBtn);

        _searchBoxBorder = new Border
        {
            Width = 420, Height = 42,
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1.2),
            Child = searchInner,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 12, ShadowDepth = 2, Opacity = 0.08 },
        };
        _searchBox.GotKeyboardFocus += (_, _) => _searchBoxBorder.BorderBrush = UiHelpers.HexBrush("#0A84FF", 0.85);
        _searchBox.LostKeyboardFocus += (_, _) => _searchBoxBorder.BorderBrush = _toolLine;
        _searchBox.TextChanged += (_, _) =>
        {
            bool has = !string.IsNullOrEmpty(_searchBox.Text);
            _searchPlaceholder.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            _searchClearBtn.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            FilterAndPaint();
        };

        // 右上角 4 个工具按钮（+ 添加应用 / 排序 / 外观快调 / 设置）
        _addBtn = MakeToolButton("M12,5 V19 M5,12 H19", "添加应用", OpenAddAppsMenu);
        _sortBtn = MakeToolButton("M4,7 H14 M4,12 H11 M4,17 H8 M18,6 V18 M15,15 L18,18 L21,15", "排序与筛选", ToggleSortPopup);
        _toneBtn = MakeToolButton("M12,3.4 A8.6,8.6 0 1 0 12,20.6 A8.6,8.6 0 1 0 12,3.4 Z M12,3.4 V20.6", "外观快调", ToggleTonePopup);
        _settingsBtn = MakeToolButton(
            "M12,8.8 A3.2,3.2 0 1 0 12,15.2 A3.2,3.2 0 1 0 12,8.8 Z M19.4,15 A1.65,1.65 0 0 0 19.73,16.82 L19.79,16.88 A2,2 0 1 1 16.96,19.71 L16.9,19.65 A1.65,1.65 0 0 0 15.08,19.32 A1.65,1.65 0 0 0 14.08,20.83 V21 A2,2 0 1 1 10.08,21 V20.91 A1.65,1.65 0 0 0 9.08,19.4 A1.65,1.65 0 0 0 7.26,19.73 L7.2,19.79 A2,2 0 1 1 4.37,16.96 L4.43,16.9 A1.65,1.65 0 0 0 4.76,15.08 A1.65,1.65 0 0 0 3.25,14.08 H3 A2,2 0 1 1 3,10.08 H3.09 A1.65,1.65 0 0 0 4.6,9.08 A1.65,1.65 0 0 0 4.27,7.26 L4.21,7.2 A2,2 0 1 1 7.04,4.37 L7.1,4.43 A1.65,1.65 0 0 0 8.92,4.76 H9 A1.65,1.65 0 0 0 10,3.25 V3 A2,2 0 1 1 14,3 V3.09 A1.65,1.65 0 0 0 15,4.6 A1.65,1.65 0 0 0 16.82,4.27 L16.88,4.21 A2,2 0 1 1 19.71,7.04 L19.65,7.1 A1.65,1.65 0 0 0 19.32,8.92 V9 A1.65,1.65 0 0 0 20.83,10 H21 A2,2 0 1 1 21,14 H20.91 A1.65,1.65 0 0 0 19.4,15 Z",
            "设置", () => _onToggleSettings());

        var toolsRow = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 26, 30, 0),
        };
        toolsRow.Children.Add(_addBtn);
        toolsRow.Children.Add(_sortBtn);
        toolsRow.Children.Add(_toneBtn);
        toolsRow.Children.Add(_settingsBtn);

        _tabsPanel = new WrapPanel
        {
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            Margin = new Thickness(28, 12, 28, 4),
        };

        var topStack = new StackPanel { Margin = new Thickness(0, 26, 0, 0) };
        topStack.Children.Add(_searchBoxBorder);
        topStack.Children.Add(_tabsPanel);

        // ---- 网格区 ----
        _gridPanel = new WrapPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Left,
            Margin = new Thickness(28, 14, 28, 36),
        };
        _emptyText = new TextBlock
        {
            Text = "没有匹配的应用",
            FontSize = 14,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            Margin = new Thickness(0, 80, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        var scrollHost = new StackPanel();
        scrollHost.Children.Add(_gridPanel);
        scrollHost.Children.Add(_emptyText);

        _gridScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = scrollHost,
        };
        UiHelpers.ApplyModernScrollBar(_gridScroll, dark: false);
        UiHelpers.EnableSmoothWheelScroll(_gridScroll);

        // ---- 浮层（排序 + 快调外观 + 垃圾桶 + 批量栏 + 拖放提示 + 模态框）----
        _sortPopup = BuildSortPopup();
        _tonePopup = BuildTonePopup();
        _trashZone = BuildTrashZone();
        (_batchBar, _batchCountText, _batchMoveBtn, _batchPinBtn, _batchDelBtn) = BuildBatchBar();
        _dropOverlay = new Border
        {
            Background = UiHelpers.Brush(WpfColor.FromRgb(10, 132, 255), 0.14),
            BorderBrush = UiHelpers.HexBrush("#0a84ff", 0.9),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(16),
            Margin = new Thickness(12),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = new Border
            {
                Background = UiHelpers.HexBrush("#0a84ff", 0.94),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(22, 12, 22, 12),
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "松开即可导入 · 文件夹会建成同名分类",
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = 14,
                    FontWeight = FontWeights.Medium,
                },
            },
        };
        _modalHost = new Grid { Visibility = Visibility.Collapsed };

        // ---- 组装主内容 ----
        var layout = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(topStack, Dock.Top);
        layout.Children.Add(topStack);
        layout.Children.Add(_gridScroll);

        var rootGrid = new Grid();
        rootGrid.Children.Add(layout);
        rootGrid.Children.Add(_dragHandle);
        rootGrid.Children.Add(toolsRow);
        rootGrid.Children.Add(_sortPopup);
        rootGrid.Children.Add(_tonePopup);
        rootGrid.Children.Add(_trashZone);
        rootGrid.Children.Add(_batchBar);
        rootGrid.Children.Add(_dropOverlay);
        rootGrid.Children.Add(_modalHost);

        _veil = new Border
        {
            CornerRadius = new CornerRadius(20),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = rootGrid,
            RenderTransformOrigin = new WpfPoint(0.5, 0.95),
            RenderTransform = _veilScale,
        };
        SizeChanged += (_, _) => UpdateGridSymmetry();

        // 空白处拖动窗口 + 收起浮层
        _veil.MouseLeftButtonDown += (_, e) =>
        {
            if (_modalOpen) return;
            if (e.OriginalSource is DependencyObject d && IsInteractive(d)) return;
            ClosePopups();
            try
            {
                DragMove();
                SavePosition();
            }
            catch { }
        };

        Content = _veil;

        PreviewKeyDown += OnWindowKeyDown;
        Deactivated += (_, _) =>
        {
            if (!_settings.closeOnBlur || HasModalOpen || KeepOpenOnBlur || !IsVisible) return;
            // 打开后 300ms 内忽略任务栏/托盘交接焦点的瞬时失焦，避免刚弹出来就闪退
            if ((DateTime.UtcNow - _shownAt).TotalMilliseconds < 300) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                if (!IsActive && IsVisible && !HasModalOpen && !KeepOpenOnBlur && (DateTime.UtcNow - _shownAt).TotalMilliseconds >= 300)
                    HideAnimated();
            });
        };

        // 外部拖放导入
        DragEnter += (_, e) =>
        {
            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                e.Effects = WpfDragDropEffects.Copy;
                _dropOverlay.Visibility = Visibility.Visible;
                e.Handled = true;
            }
        };
        DragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                e.Effects = WpfDragDropEffects.Copy;
                e.Handled = true;
            }
        };
        DragLeave += (_, _) => _dropOverlay.Visibility = Visibility.Collapsed;
        Drop += (_, e) =>
        {
            _dropOverlay.Visibility = Visibility.Collapsed;
            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop) && e.Data.GetData(WpfDataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                e.Handled = true;
                _onExternalDrop(files);
            }
        };
    }

    private static bool IsInteractive(DependencyObject d)
    {
        while (d != null)
        {
            if (d is WpfTextBox or PasswordBox or WpfButton or Slider or WpfCheckBox or Thumb or System.Windows.Controls.Primitives.ScrollBar) return true;
            if (d is FrameworkElement fe && fe.Tag is AppItemDto or string) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    private Border MakeToolButton(string geom, string tip, Action onClick)
    {
        var icon = UiHelpers.MakeVectorIcon(geom, 17, _toolInkDim, 1.8);
        var btn = new Border
        {
            Width = 36, Height = 36,
            Margin = new Thickness(4, 0, 0, 0),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = tip,
            Child = icon,
            Tag = "toolbtn",
        };
        btn.MouseEnter += (_, _) => btn.Background = _toolHoverBg;
        btn.MouseLeave += (_, _) => btn.Background = _toolBg;
        btn.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return btn;
    }

    private Border BuildSortPopup()
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = "图标排序", FontSize = 11,
            Foreground = UiHelpers.Brush(Colors.Black, 0.45),
            Margin = new Thickness(8, 2, 8, 6),
        });
        foreach (var (mode, label) in new[] { ("manual", "手动排序"), ("recent", "按最近使用"), ("name", "按名称") })
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 7, 10, 7),
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = System.Windows.Media.Brushes.Transparent,
                Tag = mode,
                Child = new TextBlock { Text = label, FontSize = 13, Foreground = UiHelpers.HexBrush("#1c1c1e") },
            };
            b.MouseEnter += (_, _) => b.Background = _isDarkTheme ? UiHelpers.Brush(Colors.White, 0.11) : UiHelpers.Brush(Colors.Black, 0.06);
            b.MouseLeave += (_, _) => b.Background = System.Windows.Media.Brushes.Transparent;
            b.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                SetSortMode(mode, save: true);
                ClosePopups();
            };
            sp.Children.Add(b);
        }
        sp.Children.Add(new Border { Height = 1, Background = UiHelpers.Brush(Colors.Black, 0.08), Margin = new Thickness(6, 5, 6, 5), Tag = "popup-sep" });
        _missingFilterRow = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 7, 10, 7),
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = System.Windows.Media.Brushes.Transparent,
            Tag = "missing-filter",
            Child = new TextBlock { Text = "   仅看失效应用", FontSize = 13, Foreground = UiHelpers.HexBrush("#c94a00") },
        };
        _missingFilterRow.MouseEnter += (_, _) => _missingFilterRow.Background = _isDarkTheme ? UiHelpers.Brush(Colors.White, 0.11) : UiHelpers.Brush(Colors.Black, 0.06);
        _missingFilterRow.MouseLeave += (_, _) => _missingFilterRow.Background = System.Windows.Media.Brushes.Transparent;
        _missingFilterRow.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _onlyMissing = !_onlyMissing;
            SyncSortMarks();
            FilterAndPaint();
            ClosePopups();
        };
        sp.Children.Add(_missingFilterRow);

        sp.Children.Add(new TextBlock
        {
            Text = "自动排序下拖动图标会切回手动",
            FontSize = 10.5,
            Foreground = UiHelpers.Brush(Colors.Black, 0.4),
            Margin = new Thickness(8, 6, 8, 2),
        });

        var popup = new Border
        {
            Width = 186,
            Padding = new Thickness(8, 10, 8, 8),
            CornerRadius = new CornerRadius(12),
            Background = System.Windows.Media.Brushes.White,
            BorderBrush = UiHelpers.Brush(Colors.Black, 0.1),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = WpfHorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 70, 110, 0),
            Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 24, ShadowDepth = 6, Opacity = 0.18 },
            Child = sp,
        };
        popup.MouseLeftButtonDown += (_, e) => e.Handled = true;
        return popup;
    }

    private Border BuildTonePopup()
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = "一键主题预设", FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(Colors.Black, 0.45),
            Margin = new Thickness(0, 0, 0, 6),
            Tag = "popup-dim",
        });

        var presetGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 8) };
        var presets = new (string name, double dockOp, double panelOp, string dockCol, string panelCol, string nameCol, string dot)[]
        {
            ("极简全透", 0.0, 0.0, "#1c1c1e", "#1c1c1e", "#ffffff", "#64D2FF"),
            ("暗夜磨砂", 0.72, 0.86, "#18181e", "#1a1a22", "#f5f5f7", "#2C2C34"),
            ("浅色玻璃", 0.78, 0.90, "#f5f5f8", "#f7f7fb", "#1c1c1e", "#E5E5EC"),
            ("深蓝星夜", 0.74, 0.88, "#121c2e", "#141e30", "#eef4ff", "#1E3A5F"),
        };
        foreach (var pr in presets)
        {
            var p = pr;
            var pill = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(2),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = "preset-pill",
                Child = new StackPanel
                {
                    Orientation = WpfOrientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new Ellipse { Width = 10, Height = 10, Fill = UiHelpers.HexBrush(p.dot), Stroke = UiHelpers.Brush(Colors.Gray, 0.4), StrokeThickness = 1, Margin = new Thickness(0, 0, 6, 0) },
                        new TextBlock { Text = p.name, FontSize = 11.5, Tag = "popup-ink" },
                    },
                },
            };
            pill.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                PatchSetting(s =>
                {
                    s.themeGradient = "";
                    s.dockOpacity = p.dockOp;
                    s.panelOpacity = p.panelOp;
                    s.dockColor = p.dockCol;
                    s.panelColor = p.panelCol;
                    s.appNameColor = p.nameCol;
                });
            };
            presetGrid.Children.Add(pill);
        }
        sp.Children.Add(presetGrid);

        // 特色渐变预设：暮光渐变（对比图同款蓝紫暖桃渐变）
        var twilightPill = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(2, 0, 2, 8),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = "preset-pill",
            Child = new DockPanel
            {
                Children =
                {
                    new Border
                    {
                        Width = 34, Height = 12, CornerRadius = new CornerRadius(6),
                        Background = UiHelpers.MakeTwilightGradientBrush(1.0),
                        BorderBrush = UiHelpers.Brush(Colors.White, 0.35),
                        BorderThickness = new Thickness(1),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 8, 0),
                    },
                    new TextBlock { Text = "暮光渐变（蓝紫→暖桃）", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Tag = "popup-ink" },
                },
            },
        };
        twilightPill.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            PatchSetting(s =>
            {
                s.themeGradient = "";
                s.dockOpacity = 0.84;
                s.panelOpacity = 0.90;
                s.dockColor = UiHelpers.TwilightGradientSpec;
                s.panelColor = UiHelpers.TwilightGradientSpec;
                s.appNameColor = "#ffffff";
            });
        };
        sp.Children.Add(twilightPill);

        sp.Children.Add(new Border { Height = 1, Background = UiHelpers.Brush(Colors.Black, 0.08), Margin = new Thickness(0, 0, 0, 6), Tag = "popup-sep" });
        sp.Children.Add(new TextBlock
        {
            Text = "精细调节", FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            Foreground = UiHelpers.Brush(Colors.Black, 0.45),
            Margin = new Thickness(0, 0, 0, 4),
            Tag = "popup-dim",
        });
        (_sDockAlpha, _vDockAlpha) = AddToneSlider(sp, "Dock 透明度", 0, 100, v => $"{v}%", v => PatchSetting(s => s.dockOpacity = v / 100.0, deferPersist: true));
        (_sPanelAlpha, _vPanelAlpha) = AddToneSlider(sp, "应用面板透明度", 0, 100, v => $"{v}%", v => PatchSetting(s => s.panelOpacity = v / 100.0, deferPersist: true));
        (_sDockIcon, _vDockIcon) = AddToneSlider(sp, "Dock 图标大小", 36, 64, v => $"{v}px", v => PatchSetting(s => s.iconSize = v, deferPersist: true));
        (_sGridIcon, _vGridIcon) = AddToneSlider(sp, "面板图标大小", 36, 96, v => $"{v}px", v => PatchSetting(s => s.gridIconSize = v, deferPersist: true));

        sp.Children.Add(new Border { Height = 1, Background = UiHelpers.Brush(Colors.Black, 0.08), Margin = new Thickness(0, 4, 0, 6), Tag = "popup-sep" });
        _cDock = AddToneSurfaceColor(sp, "Dock 底色", () => _settings.dockColor, (spec, defer) => PatchSetting(s => { s.themeGradient = ""; s.dockColor = spec; }, defer));
        _cDockBtn = AddToneColor(sp, "Dock 按钮颜色", () => _settings.dockBtnColor, (hex, defer) => PatchSetting(s => s.dockBtnColor = hex, defer));
        _cPanel = AddToneSurfaceColor(sp, "面板底色", () => _settings.panelColor, (spec, defer) => PatchSetting(s => { s.themeGradient = ""; s.panelColor = spec; }, defer));
        _cName = AddToneColor(sp, "名字颜色", () => _settings.appNameColor, (hex, defer) => PatchSetting(s => s.appNameColor = hex, defer));

        var popup = new Border
        {
            Width = 278,
            Padding = new Thickness(15, 13, 15, 13),
            CornerRadius = new CornerRadius(14),
            Background = System.Windows.Media.Brushes.White,
            BorderBrush = UiHelpers.Brush(Colors.Black, 0.1),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = WpfHorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 70, 30, 0),
            Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 26, ShadowDepth = 7, Opacity = 0.22 },
            Child = sp,
        };
        // 阻止浮层内部任何点击冒泡到 _veil，防止触发 DragMove/ClosePopups 吞掉色块点击
        popup.MouseLeftButtonDown += (_, e) => e.Handled = true;
        return popup;
    }

    private (Slider, TextBlock) AddToneSlider(StackPanel host, string title, int min, int max, Func<int, string> fmt, Action<int> onChange)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
        var val = new TextBlock { FontSize = 12, Foreground = UiHelpers.Brush(Colors.Black, 0.48), HorizontalAlignment = WpfHorizontalAlignment.Right, Tag = "popup-dim" };
        DockPanel.SetDock(val, Dock.Right);
        row.Children.Add(val);
        row.Children.Add(new TextBlock { Text = title, FontSize = 12.5, Foreground = UiHelpers.HexBrush("#222226"), Tag = "popup-ink" });
        var sl = new Slider { Minimum = min, Maximum = max, IsSnapToTickEnabled = true, TickFrequency = 1, Style = _lightSliderStyle, Margin = new Thickness(0, 0, 0, 4) };
        sl.ValueChanged += (_, _) =>
        {
            int iv = (int)Math.Round(sl.Value);
            val.Text = fmt(iv);
            if (!_syncingTone) onChange(iv);
        };
        host.Children.Add(row);
        host.Children.Add(sl);
        return (sl, val);
    }

    private Border AddToneColor(StackPanel host, string title, Func<string> getter, Action<string, bool> setter)
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 3) };
        var sw = new Border
        {
            Width = 48, Height = 24,
            CornerRadius = new CornerRadius(6),
            BorderBrush = UiHelpers.Brush(Colors.Black, 0.22),
            BorderThickness = new Thickness(1.2),
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = "color-swatch",
        };
        sw.MouseEnter += (_, _) => sw.BorderBrush = UiHelpers.HexBrush("#0A84FF");
        sw.MouseLeave += (_, _) => sw.BorderBrush = UiHelpers.Brush(Colors.Black, 0.22);
        sw.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _nativeDialogOpen = true;
            try
            {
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
                    _settingsStore.PersistNow();
                }
            }
            finally { _nativeDialogOpen = false; }
        };
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        row.Children.Add(new TextBlock { Text = title, FontSize = 12.5, Foreground = UiHelpers.HexBrush("#222226"), VerticalAlignment = VerticalAlignment.Center, Tag = "popup-ink" });
        host.Children.Add(row);
        return sw;
    }

    private Border AddToneSurfaceColor(StackPanel host, string title, Func<string> getter, Action<string, bool> setter)
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 3) };
        var sw = new Border
        {
            Width = 54, Height = 24,
            CornerRadius = new CornerRadius(6),
            BorderBrush = UiHelpers.Brush(Colors.Black, 0.22),
            BorderThickness = new Thickness(1.2),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "点击可切换纯色或自定义渐变",
            Tag = "color-swatch",
        };
        sw.MouseEnter += (_, _) => sw.BorderBrush = UiHelpers.HexBrush("#0A84FF");
        sw.MouseLeave += (_, _) => sw.BorderBrush = UiHelpers.Brush(Colors.Black, 0.22);
        sw.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _nativeDialogOpen = true;
            try
            {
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
                    _settingsStore.PersistNow();
                }
            }
            finally { _nativeDialogOpen = false; }
        };
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        row.Children.Add(new TextBlock { Text = title, FontSize = 12.5, Foreground = UiHelpers.HexBrush("#222226"), VerticalAlignment = VerticalAlignment.Center, Tag = "popup-ink" });
        host.Children.Add(row);
        return sw;
    }

    private Border BuildTrashZone()
    {
        var sp = new StackPanel { HorizontalAlignment = WpfHorizontalAlignment.Center };
        sp.Children.Add(UiHelpers.MakeVectorIcon(
            "M4,7 H20 M9.5,7 V4.8 C9.5,4.3 9.9,4 10.4,4 H13.6 C14.1,4 14.5,4.3 14.5,4.8 V7 M6.5,7 L7.5,19.2 C7.6,20.1 8.3,20.8 9.2,20.8 H14.8 C15.7,20.8 16.4,20.1 16.5,19.2 L17.5,7 M10,11 V17 M14,11 V17",
            22, UiHelpers.HexBrush("#d93025"), 1.7));
        sp.Children.Add(new TextBlock
        {
            Text = "拖到这里删除",
            FontSize = 12,
            Foreground = UiHelpers.HexBrush("#d93025"),
            Margin = new Thickness(0, 4, 0, 0),
        });
        var b = new Border
        {
            Width = 148,
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(14),
            Background = UiHelpers.Brush(Colors.White, 0.96),
            BorderBrush = UiHelpers.HexBrush("#e65a5a", 0.75),
            BorderThickness = new Thickness(2),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 22),
            Visibility = Visibility.Collapsed,
            AllowDrop = true,
            Child = sp,
        };
        b.DragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent("dockpad-grid-app"))
            {
                e.Effects = WpfDragDropEffects.Move;
                b.Background = UiHelpers.HexBrush("#ffe5e5");
                e.Handled = true;
            }
        };
        b.DragLeave += (_, _) => b.Background = UiHelpers.Brush(Colors.White, 0.96);
        b.Drop += (_, e) =>
        {
            b.Background = UiHelpers.Brush(Colors.White, 0.96);
            b.Visibility = Visibility.Collapsed;
            if (e.Data.GetData("dockpad-grid-app") is string p && !string.IsNullOrEmpty(p))
            {
                e.Handled = true;
                _dragMovedToGroup = true;
                RemoveAppAndSync(p);
            }
        };
        return b;
    }

    private (Border, TextBlock, WpfButton, WpfButton, WpfButton) BuildBatchBar()
    {
        var countTxt = new TextBlock { Text = "已选 0 个", Foreground = System.Windows.Media.Brushes.White, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
        var bAll = MakeDarkPillBtn("全选", () =>
        {
            foreach (Border el in _gridPanel.Children.OfType<Border>())
                if (el.Tag is AppItemDto a) _batchSel.Add(a.path);
            UpdateBatchVisuals();
        });
        var bNone = MakeDarkPillBtn("清空", () => { _batchSel.Clear(); UpdateBatchVisuals(); });
        var bMove = MakeDarkPillBtn("移到分类…", () =>
        {
            var list = _batchSel.ToList();
            if (list.Count == 0) return;
            var entries = new List<UiHelpers.FloatingMenuEntry>
            {
                new(LibraryStore.RootGroup, () =>
                {
                    _apps.Library.SetGroupBatch(list, LibraryStore.RootGroup);
                    _apps.InvalidateCache();
                    _onAppsMutated();
                }),
            };
            foreach (var g in _groups)
            {
                var grp = g;
                entries.Add(new(grp, () =>
                {
                    _apps.Library.SetGroupBatch(list, grp);
                    _apps.InvalidateCache();
                    _onAppsMutated();
                }));
            }
            UiHelpers.ShowModernFloatingMenu(entries, dark: _isDarkTheme);
        });
        var bPin = MakeDarkPillBtn("固定到 Dock", () =>
        {
            var list = _batchSel.ToList();
            if (list.Count == 0) return;
            foreach (var p in list) _apps.AddToDock(p);
            _onAppsMutated();
        });
        var bDel = MakeDarkPillBtn("删除", async () =>
        {
            var list = _batchSel.ToList();
            if (list.Count == 0) return;
            bool ok = await AskConfirmAsync($"删除选中的 {list.Count} 个应用？", "只从 DockPad 列表里移除，不会动磁盘上的文件。", "删除", isDanger: true);
            if (!ok) return;
            foreach (var p in list)
                if (_dockPaths.Contains(p)) _apps.RemoveFromDock(p);
            _apps.Library.RemoveApps(list);
            _batchSel.Clear();
            _apps.InvalidateCache();
            _onAppsMutated();
        }, danger: true);
        var bDone = MakeDarkPillBtn("完成", ExitBatchMode);

        var sp = new StackPanel { Orientation = WpfOrientation.Horizontal };
        sp.Children.Add(countTxt);
        sp.Children.Add(bAll);
        sp.Children.Add(bNone);
        sp.Children.Add(bMove);
        sp.Children.Add(bPin);
        sp.Children.Add(bDel);
        sp.Children.Add(bDone);

        var bar = new Border
        {
            Background = UiHelpers.Brush(WpfColor.FromRgb(32, 33, 36), 0.94),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 8, 12, 8),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 22),
            Visibility = Visibility.Collapsed,
            Tag = "interactive",
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 24, ShadowDepth = 6, Opacity = 0.28 },
            Child = sp,
        };
        return (bar, countTxt, bMove, bPin, bDel);
    }

    private WpfButton MakeDarkPillBtn(string text, Action onClick, bool danger = false)
    {
        var b = new WpfButton
        {
            Content = text,
            FontSize = 12.5,
            Padding = new Thickness(13, 6, 13, 6),
            Margin = new Thickness(4, 0, 0, 0),
            Style = danger ? _btnDanger : _btnBatch,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void PatchSetting(Action<SettingsModel> mutate, bool deferPersist = false)
    {
        var cur = _settingsStore.Get();
        mutate(cur);
        var json = System.Text.Json.JsonSerializer.SerializeToNode(cur) as System.Text.Json.Nodes.JsonObject;
        var updated = _settingsStore.Set(json, deferPersist);
        _onSettingsChanged(updated);
    }

    // ---- 位置与尺寸记忆 + 无边框八向缩放 ----
    private IntPtr ResizeWndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x0084;
        if (msg == WM_NCHITTEST && !_modalOpen && WindowState == WindowState.Normal)
        {
            int px = (short)(lParam.ToInt64() & 0xFFFF);
            int py = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            var pt = PointFromScreen(new WpfPoint(px, py));
            const double edge = 8;
            bool l = pt.X <= edge, r = pt.X >= ActualWidth - edge;
            bool t = pt.Y <= edge, b = pt.Y >= ActualHeight - edge;
            int hit = 0;
            if (t && l) hit = 13;      // HTTOPLEFT
            else if (t && r) hit = 14; // HTTOPRIGHT
            else if (b && l) hit = 16; // HTBOTTOMLEFT
            else if (b && r) hit = 17; // HTBOTTOMRIGHT
            else if (l) hit = 10;      // HTLEFT
            else if (r) hit = 11;      // HTRIGHT
            else if (t) hit = 12;      // HTTOP
            else if (b) hit = 15;      // HTBOTTOM
            if (hit != 0) { handled = true; return new IntPtr(hit); }
        }
        return IntPtr.Zero;
    }

    private void OpenAddAppsMenu()
    {
        ClosePopups();
        var entries = new UiHelpers.FloatingMenuEntry[]
        {
            new("添加应用 / 快捷方式…", () => _ = RunNativeDialogGuardedAsync(_onPickApp)),
            new("扫描文件夹添加应用 (.exe)…", () => _ = RunNativeDialogGuardedAsync(_onScanApps)),
            new("从文件夹导入 (.lnk / .url)…", () => _ = RunNativeDialogGuardedAsync(_onImportFolder)),
        };
        UiHelpers.ShowModernFloatingMenu(entries, dark: _isDarkTheme);
    }

    private async Task RunNativeDialogGuardedAsync(Func<Task> action)
    {
        _nativeDialogOpen = true;
        try { await action(); }
        finally { _nativeDialogOpen = false; }
    }

    private void RestorePosition(Rect wa, double w, double h)
    {
        double defX = wa.Left + (wa.Width - w) / 2;
        double defY = wa.Top + (wa.Height - h) / 2;
        Left = defX;
        Top = defY;
        try
        {
            var raw = DataPaths.ReadTextSafe(DataPaths.UserFile("panel-pos.json"));
            if (!string.IsNullOrWhiteSpace(raw) && System.Text.Json.Nodes.JsonNode.Parse(raw) is System.Text.Json.Nodes.JsonObject o)
            {
                double sw = o["w"]?.GetValue<double>() ?? w;
                double sh = o["h"]?.GetValue<double>() ?? h;
                if (sw >= MinWidth && sw <= wa.Width) Width = sw;
                if (sh >= MinHeight && sh <= wa.Height) Height = sh;
                double sx = o["x"]?.GetValue<double>() ?? defX;
                double sy = o["y"]?.GetValue<double>() ?? defY;
                double vl = SystemParameters.VirtualScreenLeft;
                double vt = SystemParameters.VirtualScreenTop;
                double vr = vl + SystemParameters.VirtualScreenWidth;
                double vb = vt + SystemParameters.VirtualScreenHeight;
                bool ok = sx + Width > vl + 120 && sx < vr - 120 && sy + Height > vt + 80 && sy < vb - 80;
                if (ok) { Left = sx; Top = sy; }
            }
        }
        catch { }
    }

    private void SavePosition()
    {
        DataPaths.WriteJsonAtomic(DataPaths.UserFile("panel-pos.json"), new
        {
            x = (int)Math.Round(Left),
            y = (int)Math.Round(Top),
            w = (int)Math.Round(ActualWidth > 0 ? ActualWidth : Width),
            h = (int)Math.Round(ActualHeight > 0 ? ActualHeight : Height),
        }, indented: false);
    }

    // ---- 主题与开关动画 ----
    public void ApplySettings(SettingsModel s)
    {
        bool first = !_hasAppliedSettings;
        bool needRebuildTiles = first
            || _settings.gridIconSize != s.gridIconSize
            || !string.Equals(_settings.sortMode, s.sortMode, StringComparison.OrdinalIgnoreCase);
        bool colorOrAlphaChanged = first
            || Math.Abs(_settings.panelOpacity - s.panelOpacity) > 0.001
            || !string.Equals(_settings.panelColor, s.panelColor, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(_settings.appNameColor, s.appNameColor, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(_settings.themeGradient, s.themeGradient, StringComparison.OrdinalIgnoreCase);
        _hasAppliedSettings = true;

        _settings = s.Clone();
        _sortMode = string.IsNullOrEmpty(s.sortMode) ? "manual" : s.sortMode;
        SyncSortMarks();

        var fallbackCol = WpfColor.FromRgb(250, 250, 252);
        string panelSpec = string.Equals(s.themeGradient, "twilight", StringComparison.OrdinalIgnoreCase) && !UiHelpers.TryParseGradient(s.panelColor, out _, out _)
            ? UiHelpers.TwilightGradientSpec
            : s.panelColor;
        var nameCol = UiHelpers.ParseHex(s.appNameColor, WpfColor.FromRgb(28, 28, 30));
        double alpha = Math.Clamp(s.panelOpacity, 0, 1);
        double panelLum = UiHelpers.SurfaceLuminance(panelSpec, fallbackCol);
        // 半透明/实色按底色平均亮度判断深浅（浅色渐变自动配深色文字，深色渐变自动配浅色文字）；接近全透明 (<0.30) 时按文字颜色判断
        bool dark = alpha >= 0.30 ? panelLum < 0.52 : UiHelpers.Luminance(nameCol) > 0.55;
        bool themeFlipped = first || dark != _isDarkTheme;
        _isDarkTheme = dark;

        _veil.Background = UiHelpers.MakeSurfaceBrush(panelSpec, alpha, fallbackCol);
        _veil.BorderBrush = alpha < 0.05
            ? System.Windows.Media.Brushes.Transparent
            : UiHelpers.MakeSpecularBorder(dark);

        // 全透明模式下弱化/隐藏悬浮灰条，避免凭空一条杠的突兀感
        _dragHandle.Opacity = alpha < 0.08 ? 0.18 : 0.65;
        _dragHandle.Background = dark ? UiHelpers.Brush(Colors.White, 0.38) : UiHelpers.Brush(Colors.Black, 0.25);

        _appNameBrush = UiHelpers.Brush(nameCol);
        // 全透明白字用细腻文字阴影代替生硬灰黑补丁块，观感通透如 Launchpad
        _appNameShadow = alpha < 0.30 && UiHelpers.Luminance(nameCol) > 0.55 ? TransparentNameShadow : null;

        bool isTrans = alpha < 0.28;
        _toolBg = dark
            ? (isTrans ? UiHelpers.Brush(WpfColor.FromRgb(20, 22, 28), 0.64) : UiHelpers.Brush(Colors.White, 0.11))
            : (isTrans ? UiHelpers.Brush(Colors.White, 0.84) : UiHelpers.Brush(Colors.White, 0.76));
        _toolHoverBg = dark
            ? (isTrans ? UiHelpers.Brush(WpfColor.FromRgb(34, 38, 48), 0.78) : UiHelpers.Brush(Colors.White, 0.20))
            : UiHelpers.Brush(Colors.White, 0.96);
        _toolLine = dark
            ? UiHelpers.Brush(Colors.White, isTrans ? 0.20 : 0.14)
            : UiHelpers.Brush(Colors.Black, 0.09);
        _toolInk = dark ? System.Windows.Media.Brushes.White : UiHelpers.HexBrush("#17171a");
        _toolInkDim = dark ? UiHelpers.Brush(Colors.White, 0.74) : UiHelpers.Brush(Colors.Black, 0.56);
        _tabSelBg = dark ? UiHelpers.HexBrush("#FFFFFF", 0.94) : UiHelpers.HexBrush("#1c1c1e");
        _tabSelInk = dark ? UiHelpers.HexBrush("#17171a") : System.Windows.Media.Brushes.White;
        _fieldHover = dark ? UiHelpers.Brush(Colors.White, isTrans ? 0.16 : 0.11) : UiHelpers.Brush(Colors.Black, 0.065);

        _searchBoxBorder.Background = _toolBg;
        _searchBoxBorder.BorderBrush = _toolLine;
        _searchIcon.Stroke = _toolInkDim;
        _searchBox.Foreground = _toolInk;
        _searchBox.CaretBrush = _toolInk;
        _searchPlaceholder.Foreground = _toolInkDim;
        _searchClearIcon.Stroke = _toolInk;
        _emptyText.Foreground = _toolInkDim;

        foreach (var tb in new[] { _addBtn, _sortBtn, _toneBtn, _settingsBtn })
        {
            tb.Background = _toolBg;
            tb.BorderBrush = _toolLine;
            if (tb.Child is System.Windows.Shapes.Path p) p.Stroke = _toolInkDim;
        }

        if (themeFlipped)
        {
            UiHelpers.ApplyModernScrollBar(_gridScroll, dark);
            ApplyPopupTheme(dark);
        }

        SyncToneControls();
        if (needRebuildTiles)
        {
            RebuildTabs();
            FilterAndPaint();
        }
        else if (colorOrAlphaChanged)
        {
            RebuildTabs();
            UpdateTileBrushesInPlace();
        }
    }

    private void ApplyPopupTheme(bool dark)
    {
        var popBg = dark ? UiHelpers.MakeGlassBrush(WpfColor.FromRgb(28, 29, 36), 0.96) : UiHelpers.MakeGlassBrush(WpfColor.FromRgb(252, 252, 254), 0.98);
        var popBorder = UiHelpers.MakeSpecularBorder(dark, 0.9);
        var ink = dark ? UiHelpers.HexBrush("#F2FFFFFF") : UiHelpers.HexBrush("#1C1C1E");
        var dim = dark ? UiHelpers.Brush(Colors.White, 0.50) : UiHelpers.Brush(Colors.Black, 0.45);
        var sep = dark ? UiHelpers.Brush(Colors.White, 0.11) : UiHelpers.Brush(Colors.Black, 0.08);
        var pillBg = dark ? UiHelpers.Brush(Colors.White, 0.07) : UiHelpers.Brush(Colors.Black, 0.045);
        var pillBorder = dark ? UiHelpers.Brush(Colors.White, 0.13) : UiHelpers.Brush(Colors.Black, 0.10);

        foreach (var pop in new[] { _sortPopup, _tonePopup })
        {
            pop.Background = popBg;
            pop.BorderBrush = popBorder;
            RestylePopupTree(pop.Child, dark, ink, dim, sep, pillBg, pillBorder);
        }
        if (_missingFilterRow.Child is TextBlock mtb)
            mtb.Foreground = dark ? UiHelpers.HexBrush("#FFB340") : UiHelpers.HexBrush("#C94A00");
    }

    private void RestylePopupTree(DependencyObject? node, bool dark, WpfBrush ink, WpfBrush dim, WpfBrush sep, WpfBrush pillBg, WpfBrush pillBorder)
    {
        if (node == null) return;
        if (node is TextBlock tb)
        {
            if (tb.Tag as string == "popup-dim") tb.Foreground = dim;
            else if (tb.Tag as string == "popup-ink" || (tb.Parent is Border pb && pb.Tag is string m && (m == "manual" || m == "recent" || m == "name"))) tb.Foreground = ink;
            else if (tb.FontSize <= 11.5) tb.Foreground = dim;
        }
        else if (node is Slider sl)
        {
            sl.Style = dark ? _darkSliderStyle : _lightSliderStyle;
        }
        else if (node is Border b)
        {
            if (b.Tag as string == "popup-sep") b.Background = sep;
            else if (b.Tag as string == "preset-pill") { b.Background = pillBg; b.BorderBrush = pillBorder; }
            else if (b.Tag as string == "color-swatch") b.BorderBrush = dark ? UiHelpers.Brush(Colors.White, 0.25) : UiHelpers.Brush(Colors.Black, 0.22);
        }
        int cnt = VisualTreeHelper.GetChildrenCount(node);
        if (cnt > 0)
        {
            for (int i = 0; i < cnt; i++) RestylePopupTree(VisualTreeHelper.GetChild(node, i), dark, ink, dim, sep, pillBg, pillBorder);
        }
        else if (node is System.Windows.Controls.Panel panel)
        {
            foreach (UIElement c in panel.Children) RestylePopupTree(c, dark, ink, dim, sep, pillBg, pillBorder);
        }
        else if (node is Decorator dec && dec.Child != null)
        {
            RestylePopupTree(dec.Child, dark, ink, dim, sep, pillBg, pillBorder);
        }
    }

    private void UpdateTileBrushesInPlace()
    {
        foreach (var tile in _gridPanel.Children.OfType<Border>())
        {
            if (tile.Child is not Grid g) continue;
            var stack = g.Children.OfType<StackPanel>().FirstOrDefault();
            if (stack == null) continue;
            var pill = stack.Children.OfType<Border>().FirstOrDefault();
            if (pill != null && !tile.IsMouseOver)
            {
                pill.Background = System.Windows.Media.Brushes.Transparent;
                if (pill.Child is TextBlock tb)
                {
                    tb.Foreground = _appNameBrush;
                    tb.Effect = _appNameShadow;
                }
            }
        }
    }

    // 动态计算左右对称边距，消除右侧多余空白带
    private void UpdateGridSymmetry()
    {
        double avail = _gridScroll.ViewportWidth > 0 ? _gridScroll.ViewportWidth : Math.Max(400, ActualWidth - 16);
        double tileStep = (_settings.gridIconSize + 50) + 4;
        int cols = Math.Max(1, (int)Math.Floor((avail - 40) / tileStep));
        double used = cols * tileStep;
        double padX = Math.Max(20, Math.Floor((avail - used) / 2));
        _gridPanel.Margin = new Thickness(padX, 14, padX, 36);
    }

    private void SyncToneControls()
    {
        _syncingTone = true;
        try
        {
            _sDockAlpha.Value = Math.Round(_settings.dockOpacity * 100);
            _vDockAlpha.Text = $"{(int)_sDockAlpha.Value}%";
            _sPanelAlpha.Value = Math.Round(_settings.panelOpacity * 100);
            _vPanelAlpha.Text = $"{(int)_sPanelAlpha.Value}%";
            _sDockIcon.Value = _settings.iconSize;
            _vDockIcon.Text = $"{_settings.iconSize}px";
            _sGridIcon.Value = _settings.gridIconSize;
            _vGridIcon.Text = $"{_settings.gridIconSize}px";
            _cDock.Background = UiHelpers.MakeSurfaceBrush(_settings.dockColor, 1.0, WpfColor.FromRgb(28, 28, 30));
            _cDockBtn.Background = UiHelpers.HexBrush(_settings.dockBtnColor);
            _cPanel.Background = UiHelpers.MakeSurfaceBrush(_settings.panelColor, 1.0, WpfColor.FromRgb(250, 250, 252));
            _cName.Background = UiHelpers.HexBrush(_settings.appNameColor);
        }
        finally { _syncingTone = false; }
    }

    public void MarkDirty() => _dataDirty = true;

    public void ShowAnimated()
    {
        _hiding = false;
        ClosePopups();
        if (_dataDirty) ReloadData();
        if (!string.IsNullOrEmpty(_searchBox.Text)) _searchBox.Text = "";

        // 先停止旧动画并把透明度/缩放归到起始态再 Show()，杜绝首帧闪全亮
        _veil.BeginAnimation(OpacityProperty, null);
        _veilScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _veilScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _veil.Opacity = 0;
        _veilScale.ScaleX = 0.95;
        _veilScale.ScaleY = 0.95;

        _shownAt = DateTime.UtcNow;
        if (!IsVisible) Show();
        Activate();
        Win32Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle);

        // 动画期间给整个面板开 BitmapCache，彻底 60fps 顺滑不掉帧
        _veil.CacheMode = new BitmapCache();
        var dur = TimeSpan.FromMilliseconds(160);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var opAnim = new DoubleAnimation(0, 1, dur) { EasingFunction = ease };
        opAnim.Completed += (_, _) => _veil.CacheMode = null;
        _veil.BeginAnimation(OpacityProperty, opAnim);
        _veilScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1, dur) { EasingFunction = ease });
        _veilScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1, dur) { EasingFunction = ease });

        _searchBox.Focus();
    }

    public void HideAnimated()
    {
        if (!IsVisible || HasModalOpen || _hiding) return;
        _hiding = true;
        ClosePopups();
        if (_batchMode) ExitBatchMode();
        _unlockedSession.Clear();
        SavePosition();
        LastHiddenAt = DateTime.UtcNow;

        _veil.CacheMode = new BitmapCache();
        var dur = TimeSpan.FromMilliseconds(125);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var opAnim = new DoubleAnimation(_veil.Opacity, 0, dur) { EasingFunction = ease };
        opAnim.Completed += (_, _) =>
        {
            _veil.CacheMode = null;
            if (_hiding)
            {
                _hiding = false;
                Hide();
                _veil.BeginAnimation(OpacityProperty, null);
                _veil.Opacity = 1;
            }
        };
        _veil.BeginAnimation(OpacityProperty, opAnim);
        _veilScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.96, dur) { EasingFunction = ease });
        _veilScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.96, dur) { EasingFunction = ease });
    }

    public void ReloadData()
    {
        _dataDirty = false;
        _allApps = _apps.BuildApps();
        _groups = _apps.Library.GetGroups();
        _lockedGroups = _apps.Library.GetLockedGroups();
        _passwordGroups = _apps.Library.GetPasswordGroups();
        _dockPaths = _apps.GetDockPaths().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(_currentGroup) && !_groups.Contains(_currentGroup)) _currentGroup = "";
        RebuildTabs();
        FilterAndPaint();
    }

    public void NotifyUsageChanged(string appPath, long ts)
    {
        var hit = _allApps.FirstOrDefault(a => a.path.Equals(appPath, StringComparison.OrdinalIgnoreCase));
        if (hit == null) return;
        hit.lastUsed = ts;
        if (_sortMode == "recent" && IsVisible) FilterAndPaint();
    }

    private void ClosePopups()
    {
        _sortPopup.Visibility = Visibility.Collapsed;
        _tonePopup.Visibility = Visibility.Collapsed;
    }

    private void ToggleSortPopup()
    {
        bool open = _sortPopup.Visibility != Visibility.Visible;
        ClosePopups();
        if (open) _sortPopup.Visibility = Visibility.Visible;
    }

    private void ToggleTonePopup()
    {
        bool open = _tonePopup.Visibility != Visibility.Visible;
        ClosePopups();
        if (open) { SyncToneControls(); _tonePopup.Visibility = Visibility.Visible; }
    }

    private void SetSortMode(string mode, bool save)
    {
        _sortMode = mode;
        SyncSortMarks();
        FilterAndPaint();
        if (save) PatchSetting(s => s.sortMode = mode);
    }

    private void SyncSortMarks()
    {
        if (_sortPopup.Child is not StackPanel sp) return;
        foreach (var b in sp.Children.OfType<Border>())
        {
            if (b.Tag is not string m || b.Child is not TextBlock tb) continue;
            if (m == "missing-filter")
            {
                int missCnt = _allApps.Count(a => a.missing && !IsGroupHiddenFromAll(a.group));
                tb.Text = (_onlyMissing ? "✓ " : "   ") + (missCnt > 0 ? $"仅看失效应用 ({missCnt})" : "仅看失效应用");
                continue;
            }
            string lbl = m switch { "recent" => "按最近使用", "name" => "按名称", _ => "手动排序" };
            tb.Text = (m == _sortMode ? "✓ " : "   ") + lbl;
        }
    }

    private bool IsGroupHiddenFromAll(string group) =>
        _lockedGroups.Contains(group) || (_passwordGroups.Contains(group) && !_unlockedSession.Contains(group));

    // ---- 分类标签 ----
    private void RebuildTabs()
    {
        _tabsPanel.Children.Clear();
        int visibleCount = _allApps.Count(a => !IsGroupHiddenFromAll(a.group));
        _tabsPanel.Children.Add(MakeTabButton("全部", "", false, visibleCount));

        foreach (var g in _groups)
        {
            int n = _allApps.Count(a => a.group == g);
            _tabsPanel.Children.Add(MakeTabButton(g, g, _lockedGroups.Contains(g) || _passwordGroups.Contains(g), n));
        }

        var addBtn = new Border
        {
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(4, 3, 4, 3),
            Background = _toolBg,
            BorderBrush = _toolLine,
            BorderThickness = new Thickness(1),
            Opacity = 0.72,
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = "interactive",
            Child = new TextBlock { Text = "+ 新建分类", FontSize = 12.5, Foreground = _toolInk },
        };
        addBtn.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            var name = await AskTextAsync("新建分类", "输入分类名称", "", false, "创建");
            if (string.IsNullOrWhiteSpace(name)) return;
            var r = _apps.Library.CreateGroup(name);
            if (!r.ok) { await AskConfirmAsync("创建失败", r.error ?? "创建失败", "知道了", isDanger: false, onlyOk: true); return; }
            _apps.InvalidateCache();
            _onAppsMutated();
        };
        _tabsPanel.Children.Add(addBtn);
    }

    private Border MakeTabButton(string label, string value, bool locked, int count)
    {
        bool active = _currentGroup == value;
        var sp = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var fg = active ? _tabSelInk : _toolInk;
        if (locked)
        {
            var lockIcon = UiHelpers.MakeVectorIcon(
                "M6,11 H18 V21 H6 Z M8,11 V7.5 A4,4 0 0 1 16,7.5 V11",
                11, fg, 2.2);
            lockIcon.Margin = new Thickness(0, 0, 4, 0);
            sp.Children.Add(lockIcon);
        }
        sp.Children.Add(new TextBlock { Text = $"{label} {count}", FontSize = 12.5, Foreground = fg, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal });

        var tab = new Border
        {
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(4, 3, 4, 3),
            Background = active ? _tabSelBg : _toolBg,
            BorderBrush = active ? System.Windows.Media.Brushes.Transparent : _toolLine,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            AllowDrop = !string.IsNullOrEmpty(value),
            Tag = value,
            Child = sp,
        };

        tab.MouseLeftButtonDown += (_, e) =>
        {
            if (!string.IsNullOrEmpty(value))
            {
                _dragStartPt = e.GetPosition(this);
                _dragTabName = value;
            }
        };
        tab.MouseMove += (_, e) =>
        {
            if (string.IsNullOrEmpty(value) || e.LeftButton != MouseButtonState.Pressed || _dragTabName != value) return;
            var cur = e.GetPosition(this);
            if (Math.Abs(cur.X - _dragStartPt.X) > 6 || Math.Abs(cur.Y - _dragStartPt.Y) > 6)
            {
                tab.Opacity = 0.45;
                DragDrop.DoDragDrop(tab, new System.Windows.DataObject("dockpad-group-tab", value), WpfDragDropEffects.Move);
                tab.Opacity = 1.0;
                _dragTabName = null;
                PersistTabOrder();
            }
        };
        tab.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            _dragTabName = null;
            if (!await EnsureGroupAccessAsync(value)) return;
            _currentGroup = value;
            _gridScroll.ScrollToTop();
            RebuildTabs();
            FilterAndPaint();
        };

        if (!string.IsNullOrEmpty(value))
        {
            tab.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                OpenGroupContextMenu(value);
            };
            tab.DragOver += (_, e) =>
            {
                if (e.Data.GetDataPresent("dockpad-group-tab"))
                {
                    e.Effects = WpfDragDropEffects.Move;
                    e.Handled = true;
                    var srcName = e.Data.GetData("dockpad-group-tab") as string;
                    if (srcName == null || srcName == value) return;
                    var srcEl = _tabsPanel.Children.OfType<Border>().FirstOrDefault(x => x.Tag as string == srcName);
                    if (srcEl == null) return;
                    bool after = e.GetPosition(tab).X > tab.ActualWidth / 2;
                    int ti = _tabsPanel.Children.IndexOf(tab);
                    int si = _tabsPanel.Children.IndexOf(srcEl);
                    int di = after ? ti + 1 : ti;
                    if (si < di) di--;
                    if (di != si && di >= 1 && di < _tabsPanel.Children.Count - 1)
                    {
                        _tabsPanel.Children.RemoveAt(si);
                        _tabsPanel.Children.Insert(di, srcEl);
                    }
                    return;
                }
                if (e.Data.GetDataPresent("dockpad-grid-app"))
                {
                    e.Effects = WpfDragDropEffects.Move;
                    tab.BorderBrush = UiHelpers.HexBrush("#0a84ff");
                    e.Handled = true;
                }
            };
            tab.DragLeave += (_, _) => tab.BorderBrush = active ? System.Windows.Media.Brushes.Transparent : _toolLine;
            tab.Drop += (_, e) =>
            {
                tab.BorderBrush = active ? System.Windows.Media.Brushes.Transparent : _toolLine;
                if (e.Data.GetData("dockpad-grid-app") is string appPath && !string.IsNullOrEmpty(appPath))
                {
                    e.Handled = true;
                    _dragMovedToGroup = true;
                    var r = _apps.Library.SetGroup(appPath, value);
                    if (r.ok)
                    {
                        var hit = _allApps.FirstOrDefault(a => a.path.Equals(appPath, StringComparison.OrdinalIgnoreCase));
                        if (hit != null) hit.group = value;
                        _apps.InvalidateCache();
                        _onAppsMutated();
                    }
                }
            };
        }
        return tab;
    }

    private void PersistTabOrder()
    {
        var order = _tabsPanel.Children.OfType<Border>()
            .Select(b => b.Tag as string)
            .Where(s => !string.IsNullOrEmpty(s))
            .Cast<string>()
            .ToList();
        if (order.Count > 0)
        {
            _apps.Library.SetGroupOrder(order);
            _groups = _apps.Library.GetGroups();
        }
    }

    private async Task<bool> EnsureGroupAccessAsync(string group)
    {
        if (string.IsNullOrEmpty(group) || !_passwordGroups.Contains(group) || _unlockedSession.Contains(group)) return true;
        var pw = await AskTextAsync($"解锁「{group}」", "该分类已设密码，请输入密码进入", "", isPassword: true, "解锁");
        if (pw == null) return false;
        if (!_apps.Library.VerifyGroupPassword(group, pw))
        {
            await AskConfirmAsync("密码错误", "请输入正确的分类密码", "知道了", isDanger: false, onlyOk: true);
            return false;
        }
        _unlockedSession.Add(group);
        return true;
    }

    private void OpenGroupContextMenu(string group)
    {
        bool locked = _lockedGroups.Contains(group);
        bool hasPw = _passwordGroups.Contains(group);
        var cm = UiHelpers.CreateModernMenu(dark: _isDarkTheme);

        UiHelpers.AddModernMenuItem(cm, "重命名分类", async () =>
        {
            if (hasPw && !await EnsureGroupAccessAsync(group)) return;
            var nv = await AskTextAsync("重命名分类", $"修改「{group}」的名称", group, false, "保存");
            if (string.IsNullOrWhiteSpace(nv) || nv.Trim() == group) return;
            var r = _apps.Library.RenameGroup(group, nv);
            if (!r.ok) { await AskConfirmAsync("重命名失败", r.error ?? "失败", "知道了", false, true); return; }
            if (_currentGroup == group) _currentGroup = r.group ?? "";
            _apps.InvalidateCache();
            _onAppsMutated();
        });
        UiHelpers.AddModernMenuItem(cm, locked ? "取消锁定（在「全部」中显示）" : "锁定分类（在「全部」中隐藏）", async () =>
        {
            if (hasPw && !await EnsureGroupAccessAsync(group)) return;
            _apps.Library.SetGroupLocked(group, !locked);
            ReloadData();
        });
        UiHelpers.AddModernMenuItem(cm, hasPw ? "修改 / 清除密码…" : "设置访问密码…", async () =>
        {
            if (hasPw && !await EnsureGroupAccessAsync(group)) return;
            var pw = await AskTextAsync(hasPw ? $"修改「{group}」密码" : $"为「{group}」设密码", "留空确定可清除密码", "", true, "保存");
            if (pw == null) return;
            _apps.Library.SetGroupPassword(group, pw);
            _unlockedSession.Remove(group);
            ReloadData();
        });
        UiHelpers.AddModernSeparator(cm);
        UiHelpers.AddModernMenuItem(cm, "删除分类", async () =>
        {
            if (hasPw && !await EnsureGroupAccessAsync(group)) return;
            bool ok = await AskConfirmAsync($"删除分类「{group}」？", "分类中的应用会退回「未分类」，不会丢失。", "删除", isDanger: true);
            if (!ok) return;
            _apps.Library.RemoveGroup(group);
            if (_currentGroup == group) _currentGroup = "";
            _apps.InvalidateCache();
            _onAppsMutated();
        }, danger: true);
        ShowContextMenu(cm);
    }

    private void ShowContextMenu(ContextMenu cm)
    {
        cm.PlacementTarget = this;
        cm.Opened += (_, _) => _contextMenuOpen = true;
        cm.Closed += (_, _) => _contextMenuOpen = false;
        cm.IsOpen = true;
    }

    // ---- 过滤排序与绘制网格 ----
    private void FilterAndPaint()
    {
        string q = (_searchBox.Text ?? "").Trim().ToLowerInvariant();
        IEnumerable<AppItemDto> list = _allApps;
        if (!string.IsNullOrEmpty(q))
        {
            // 搜索时跨所有未锁定/已解锁分类全局直达，不必先切回「全部」
            list = list.Where(a => !IsGroupHiddenFromAll(a.group) || (!string.IsNullOrEmpty(_currentGroup) && a.group == _currentGroup));
            list = list.Where(a => UiHelpers.MatchApp(a, q));
        }
        else
        {
            list = !string.IsNullOrEmpty(_currentGroup)
                ? list.Where(a => a.group == _currentGroup)
                : list.Where(a => !IsGroupHiddenFromAll(a.group));
        }
        if (_onlyMissing) list = list.Where(a => a.missing);

        var sorted = _sortMode switch
        {
            "name" => list.OrderBy(a => a.name, Comparer<string>.Create((x, y) => ZhCompare.Compare(x, y, CompareOptions.StringSort))).ToList(),
            "recent" => list.OrderByDescending(a => a.lastUsed).ThenBy(a => a.name, Comparer<string>.Create((x, y) => ZhCompare.Compare(x, y, CompareOptions.StringSort))).ToList(),
            _ => list.ToList(),
        };

        _gridPanel.Children.Clear();
        _kbdIdx = !string.IsNullOrEmpty(q) && sorted.Count > 0 ? 0 : -1;
        int iconSz = _settings.gridIconSize;
        double tileW = iconSz + 50;

        foreach (var app in sorted)
        {
            _gridPanel.Children.Add(MakeAppTile(app, iconSz, tileW));
        }
        _emptyText.Text = _onlyMissing ? "没有失效的应用" : "没有匹配的应用";
        _emptyText.Visibility = sorted.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateGridSymmetry();
        SyncSortMarks();
        UpdateBatchVisuals();
    }

    private Border MakeAppTile(AppItemDto app, int iconSz, double tileW)
    {
        var iconHost = new Grid
        {
            Width = iconSz, Height = iconSz,
            RenderTransform = new TranslateTransform(0, 0),
        };
        var bmp = UiHelpers.LoadIcon(app.icon, Math.Max(96, iconSz * 2));
        if (bmp != null)
        {
            var img = new System.Windows.Controls.Image
            {
                Source = bmp,
                Width = iconSz, Height = iconSz,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false,
                Opacity = app.missing ? 0.46 : 1.0,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconHost.Children.Add(img);
        }
        else
        {
            var fallBg = _isDarkTheme
                ? new LinearGradientBrush(WpfColor.FromRgb(64, 74, 98), WpfColor.FromRgb(40, 46, 62), 45)
                : new LinearGradientBrush(WpfColor.FromRgb(226, 232, 244), WpfColor.FromRgb(204, 212, 228), 45);
            fallBg.Freeze();
            iconHost.Children.Add(new Border
            {
                Width = Math.Round(iconSz * 0.86), Height = Math.Round(iconSz * 0.86),
                CornerRadius = new CornerRadius(Math.Round(iconSz * 0.24)),
                Background = fallBg,
                BorderBrush = UiHelpers.Brush(_isDarkTheme ? Colors.White : Colors.Black, 0.14),
                BorderThickness = new Thickness(1),
                Opacity = app.missing ? 0.48 : 1.0,
                Child = new TextBlock
                {
                    Text = app.name.Length > 0 ? app.name[..1] : "?",
                    FontSize = Math.Max(18, Math.Round(iconSz * 0.36)), FontWeight = FontWeights.SemiBold,
                    Foreground = _isDarkTheme ? System.Windows.Media.Brushes.White : UiHelpers.HexBrush("#2C3446"),
                    HorizontalAlignment = WpfHorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }

        // 失效快捷方式增加醒目橙色感叹号角标，一眼可辨而非误以为加载失败
        if (app.missing)
        {
            var badge = new Border
            {
                Width = 18, Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = UiHelpers.HexBrush("#F59E0B"),
                BorderBrush = UiHelpers.HexBrush("#1C1C1E", 0.75),
                BorderThickness = new Thickness(1.5),
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -2, -2),
                IsHitTestVisible = false,
                Child = UiHelpers.MakeVectorIcon("M9,4.5 V10.2 M9,13.2 V13.6", 11, UiHelpers.HexBrush("#1C1C1E"), 2.1),
            };
            iconHost.Children.Add(badge);
        }

        var nameText = new TextBlock
        {
            Text = app.name,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            Foreground = _appNameBrush,
            Effect = _appNameShadow,
            Opacity = app.missing ? 0.56 : 1.0,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 34,
            MaxWidth = tileW - 10,
        };
        var namePill = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(4, 1, 4, 1),
            Margin = new Thickness(0, 7, 0, 0),
            Background = System.Windows.Media.Brushes.Transparent,
            Child = nameText,
        };

        var tickMark = UiHelpers.MakeVectorIcon("M3,8.5 L6.5,12 L13,4.5", 10, System.Windows.Media.Brushes.White, 2.2);
        tickMark.Visibility = _batchSel.Contains(app.path) ? Visibility.Visible : Visibility.Collapsed;
        var tick = new Border
        {
            Width = 18, Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = _batchSel.Contains(app.path) ? UiHelpers.HexBrush("#10B981") : UiHelpers.Brush(Colors.White, 0.90),
            BorderBrush = _batchSel.Contains(app.path) ? UiHelpers.HexBrush("#10B981") : UiHelpers.Brush(Colors.Gray, 0.55),
            BorderThickness = new Thickness(1.5),
            HorizontalAlignment = WpfHorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4, 4, 0, 0),
            Visibility = _batchMode ? Visibility.Visible : Visibility.Collapsed,
            Tag = "tick",
            Child = tickMark,
        };

        var stack = new StackPanel { HorizontalAlignment = WpfHorizontalAlignment.Center };
        stack.Children.Add(iconHost);
        stack.Children.Add(namePill);

        var cellGrid = new Grid();
        cellGrid.Children.Add(stack);
        cellGrid.Children.Add(tick);

        var tile = new Border
        {
            Width = tileW,
            Padding = new Thickness(4, 10, 4, 8),
            Margin = new Thickness(2, 3, 2, 3),
            CornerRadius = new CornerRadius(14),
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(2),
            BorderBrush = System.Windows.Media.Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
            AllowDrop = true,
            ToolTip = app.missing ? $"{app.name}（快捷方式已失效）" : null,
            Tag = app,
            Child = cellGrid,
        };

        tile.MouseEnter += (_, _) =>
        {
            tile.Background = _fieldHover;
            if (iconHost.RenderTransform is TranslateTransform tt)
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-3.5, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };
        tile.MouseLeave += (_, _) =>
        {
            tile.Background = System.Windows.Media.Brushes.Transparent;
            if (iconHost.RenderTransform is TranslateTransform tt)
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        };

        tile.MouseLeftButtonDown += (_, e) =>
        {
            _dragStartPt = e.GetPosition(this);
            _dragAppPath = app.path;
        };
        tile.MouseMove += (_, e) =>
        {
            if (_batchMode || e.LeftButton != MouseButtonState.Pressed || _dragAppPath != app.path) return;
            var cur = e.GetPosition(this);
            if (Math.Abs(cur.X - _dragStartPt.X) > 6 || Math.Abs(cur.Y - _dragStartPt.Y) > 6)
            {
                _dragStartOrder = _gridPanel.Children.OfType<Border>().Select(b => (b.Tag as AppItemDto)?.path ?? "").Where(p => p != "").ToList();
                _dragMovedToGroup = false;
                _trashZone.Visibility = Visibility.Visible;
                tile.Opacity = 0.35;
                DragDrop.DoDragDrop(tile, new System.Windows.DataObject("dockpad-grid-app", app.path), WpfDragDropEffects.Move);
                tile.Opacity = 1.0;
                _trashZone.Visibility = Visibility.Collapsed;
                _dragAppPath = null;
                if (_dragMovedToGroup)
                {
                    _dragMovedToGroup = false;
                }
                else
                {
                    var curOrder = _gridPanel.Children.OfType<Border>()
                        .Select(b => (b.Tag as AppItemDto)?.path ?? "")
                        .Where(p => p != "")
                        .ToList();
                    if (_dragStartOrder == null || !curOrder.SequenceEqual(_dragStartOrder))
                        PersistGridOrder();
                }
                _dragStartOrder = null;
            }
        };
        tile.MouseLeftButtonUp += async (_, e) =>
        {
            if (_dragAppPath != app.path) return;
            _dragAppPath = null;
            e.Handled = true;
            ClosePopups();
            if (_batchMode)
            {
                if (!_batchSel.Add(app.path)) _batchSel.Remove(app.path);
                UpdateBatchVisuals();
                return;
            }
            if (app.missing || !File.Exists(app.path))
            {
                await HandleMissingAppClickAsync(app);
                return;
            }
            _onLaunch(app.path);
        };
        tile.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent("dockpad-grid-app")) return;
            e.Effects = WpfDragDropEffects.Move;
            e.Handled = true;
            var srcPath = e.Data.GetData("dockpad-grid-app") as string;
            if (srcPath == null || srcPath.Equals(app.path, StringComparison.OrdinalIgnoreCase)) return;
            var srcEl = _gridPanel.Children.OfType<Border>().FirstOrDefault(b => (b.Tag as AppItemDto)?.path.Equals(srcPath, StringComparison.OrdinalIgnoreCase) == true);
            if (srcEl == null) return;
            bool after = e.GetPosition(tile).X > tile.ActualWidth / 2;
            int ti = _gridPanel.Children.IndexOf(tile);
            int si = _gridPanel.Children.IndexOf(srcEl);
            int di = after ? ti + 1 : ti;
            if (si < di) di--;
            if (di != si && di >= 0 && di < _gridPanel.Children.Count)
            {
                _gridPanel.Children.RemoveAt(si);
                _gridPanel.Children.Insert(di, srcEl);
            }
        };
        tile.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ClosePopups();
            OpenAppContextMenu(app);
        };

        return tile;
    }

    private void PersistGridOrder()
    {
        var paths = _gridPanel.Children.OfType<Border>()
            .Select(b => (b.Tag as AppItemDto)?.path)
            .Where(p => !string.IsNullOrEmpty(p))
            .Cast<string>()
            .ToList();
        if (paths.Count == 0) return;
        _apps.Library.SetOrder(paths);
        _apps.InvalidateCache();
        if (_sortMode != "manual") SetSortMode("manual", save: true);
        _onAppsMutated();
    }

    private void RestoreLocalOrder(List<string>? snapshot)
    {
        if (snapshot == null || snapshot.Count == 0) return;
        var pos = snapshot.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);
        _allApps.Sort((a, b) => (pos.TryGetValue(a.path, out var ia) ? ia : int.MaxValue).CompareTo(pos.TryGetValue(b.path, out var ib) ? ib : int.MaxValue));
        FilterAndPaint();
    }

    private async Task HandleMissingAppClickAsync(AppItemDto app)
    {
        var np = await AskPathAsync($"「{app.name}」已失效", $"目标文件不存在：\n{app.path}\n\n可重新选择文件修复，或直接从库中移除。", app.path, allowRemove: true);
        if (np == "__REMOVE__")
        {
            RemoveAppAndSync(app.path);
            return;
        }
        if (string.IsNullOrWhiteSpace(np) || np.Trim().Equals(app.path, StringComparison.OrdinalIgnoreCase)) return;
        var r = _apps.Library.UpdateAppPath(app.path, np.Trim());
        if (!r.ok) { await AskConfirmAsync("修复失败", r.error ?? "失败", "知道了", false, true); return; }
        _apps.MigratePath(app.path, np.Trim());
        _apps.InvalidateCache();
        _onAppsMutated();
    }

    private void OpenAppContextMenu(AppItemDto app)
    {
        var cm = UiHelpers.CreateModernMenu(dark: _isDarkTheme);
        if (!app.missing)
            UiHelpers.AddModernMenuItem(cm, "以管理员身份运行", () => _onLaunchAdmin(app.path));
        UiHelpers.AddModernMenuItem(cm, "重命名", async () =>
        {
            var nv = await AskTextAsync("重命名应用", $"修改「{app.name}」的显示名称", app.name, false, "保存");
            if (nv == null) return;
            _apps.Library.Rename(app.path, nv);
            _apps.InvalidateCache();
            _onAppsMutated();
        });
        UiHelpers.AddModernMenuItem(cm, "更换图标…", () =>
        {
            _nativeDialogOpen = true;
            try
            {
                using var dlg = new System.Windows.Forms.OpenFileDialog { Title = "选择图标图片", Filter = "图片|*.png;*.ico;*.jpg;*.jpeg;*.webp;*.bmp" };
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _apps.Icons.SaveCustomIconFromFile(app.path, dlg.FileName);
                    _apps.InvalidateCache();
                    _onAppsMutated();
                }
            }
            finally { _nativeDialogOpen = false; }
        });
        UiHelpers.AddModernMenuItem(cm, "更改路径…", async () =>
        {
            var np = await AskPathAsync("更改路径", $"「{app.name}」现在指向的位置", app.path, allowRemove: false);
            if (string.IsNullOrWhiteSpace(np) || np == "__REMOVE__" || np.Trim().Equals(app.path, StringComparison.OrdinalIgnoreCase)) return;
            var r = _apps.Library.UpdateAppPath(app.path, np.Trim());
            if (!r.ok) { await AskConfirmAsync("修改失败", r.error ?? "失败", "知道了", false, true); return; }
            _apps.MigratePath(app.path, np.Trim());
            _apps.InvalidateCache();
            _onAppsMutated();
        });
        var moveSub = UiHelpers.AddModernSubMenu(cm, "移动到分类");
        var allTargets = new List<string> { LibraryStore.RootGroup };
        allTargets.AddRange(_groups);
        foreach (var grp in allTargets)
        {
            var targetGroup = grp;
            bool isCur = string.Equals(app.group, targetGroup, StringComparison.Ordinal);
            UiHelpers.AddModernSubItem(moveSub, targetGroup, () =>
            {
                if (isCur) return;
                _apps.Library.SetGroup(app.path, targetGroup);
                _apps.InvalidateCache();
                _onAppsMutated();
            }, isChecked: isCur);
        }
        UiHelpers.AddModernMenuItem(cm, "打开所在位置", () => Win32Native.RevealInExplorer(app.path));
        UiHelpers.AddModernMenuItem(cm, "复制路径", () => { try { System.Windows.Clipboard.SetText(app.path); } catch { } });
        bool onDock = _dockPaths.Contains(app.path);
        UiHelpers.AddModernMenuItem(cm, onDock ? "从 Dock 移除" : "固定到 Dock", () =>
        {
            if (onDock) _apps.RemoveFromDock(app.path);
            else _apps.AddToDock(app.path);
            _onAppsMutated();
        });
        UiHelpers.AddModernSeparator(cm);
        UiHelpers.AddModernMenuItem(cm, "恢复默认图标", () =>
        {
            _apps.Icons.SetCustomIcon(app.path, "");
            _apps.InvalidateCache();
            _onAppsMutated();
        });
        UiHelpers.AddModernSeparator(cm);
        UiHelpers.AddModernMenuItem(cm, "批量管理", EnterBatchMode);
        UiHelpers.AddModernMenuItem(cm, "删除", async () =>
        {
            bool ok = await AskConfirmAsync($"删除「{app.name}」？", "只从 DockPad 列表里移除，不会动磁盘上的文件。", "删除", isDanger: true);
            if (ok) RemoveAppAndSync(app.path);
        }, danger: true);
        ShowContextMenu(cm);
    }

    private void RemoveAppAndSync(string appPath)
    {
        if (_dockPaths.Contains(appPath)) _apps.RemoveFromDock(appPath);
        _apps.Library.RemoveApp(appPath);
        _apps.InvalidateCache();
        _onAppsMutated();
    }

    private void EnterBatchMode()
    {
        _batchMode = true;
        _batchSel.Clear();
        _batchBar.Visibility = Visibility.Visible;
        UpdateBatchVisuals();
    }

    private void ExitBatchMode()
    {
        _batchMode = false;
        _batchSel.Clear();
        _batchBar.Visibility = Visibility.Collapsed;
        UpdateBatchVisuals();
    }

    private void UpdateBatchVisuals()
    {
        _batchCountText.Text = $"已选 {_batchSel.Count} 个";
        bool anySel = _batchSel.Count > 0;
        _batchMoveBtn.IsEnabled = anySel;
        _batchPinBtn.IsEnabled = anySel;
        _batchDelBtn.IsEnabled = anySel;
        var items = _gridPanel.Children.OfType<Border>().ToList();
        for (int i = 0; i < items.Count; i++)
        {
            var tile = items[i];
            if (tile.Tag is not AppItemDto a || tile.Child is not Grid g) continue;
            bool sel = _batchMode && _batchSel.Contains(a.path);
            bool kbd = i == _kbdIdx;
            tile.BorderBrush = kbd
                ? UiHelpers.HexBrush("#0a84ff", 0.92)
                : sel ? UiHelpers.HexBrush("#1c7c3c", 0.78) : System.Windows.Media.Brushes.Transparent;
            var tick = g.Children.OfType<Border>().FirstOrDefault(x => x.Tag as string == "tick");
            if (tick != null)
            {
                tick.Visibility = _batchMode ? Visibility.Visible : Visibility.Collapsed;
                tick.Background = sel ? UiHelpers.HexBrush("#10B981") : UiHelpers.Brush(Colors.White, 0.90);
                tick.BorderBrush = sel ? UiHelpers.HexBrush("#10B981") : UiHelpers.Brush(Colors.Gray, 0.55);
                if (tick.Child is UIElement mk) mk.Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    // ---- 键盘方向键导航 & 多级 Esc ----
    private void OnWindowKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (_modalOpen)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _onModalEscape?.Invoke();
            }
            else if (e.Key == Key.Enter && _onModalEnter != null)
            {
                e.Handled = true;
                _onModalEnter.Invoke();
            }
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_sortPopup.Visibility == Visibility.Visible || _tonePopup.Visibility == Visibility.Visible) { ClosePopups(); return; }
            if (_batchMode) { ExitBatchMode(); return; }
            if (!string.IsNullOrEmpty(_searchBox.Text)) { _searchBox.Text = ""; return; }
            HideAnimated();
            return;
        }

        if (_sortPopup.Visibility == Visibility.Visible || _tonePopup.Visibility == Visibility.Visible) return;

        if (e.Key == Key.Enter)
        {
            var items = _gridPanel.Children.OfType<Border>().ToList();
            if (items.Count > 0)
            {
                e.Handled = true;
                int idx = _kbdIdx >= 0 && _kbdIdx < items.Count ? _kbdIdx : 0;
                if (items[idx].Tag is AppItemDto a)
                {
                    if (_batchMode)
                    {
                        if (!_batchSel.Add(a.path)) _batchSel.Remove(a.path);
                        UpdateBatchVisuals();
                    }
                    else if (a.missing || !File.Exists(a.path)) _ = HandleMissingAppClickAsync(a);
                    else _onLaunch(a.path);
                }
            }
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            if (_searchBox.IsFocused && !string.IsNullOrEmpty(_searchBox.Text) && (e.Key == Key.Left || e.Key == Key.Right)) return;
            var items = _gridPanel.Children.OfType<Border>().ToList();
            if (items.Count == 0) return;
            e.Handled = true;
            int cols = ComputeGridCols(items);
            int next = _kbdIdx < 0 ? 0 : e.Key switch
            {
                Key.Right => _kbdIdx + 1,
                Key.Left => _kbdIdx - 1,
                Key.Down => _kbdIdx + cols,
                Key.Up => _kbdIdx - cols,
                _ => _kbdIdx,
            };
            _kbdIdx = Math.Clamp(next, 0, items.Count - 1);
            UpdateBatchVisuals();
            items[_kbdIdx].BringIntoView();
        }
    }

    private int ComputeGridCols(List<Border> items)
    {
        if (items.Count < 2) return 1;
        double y0 = items[0].TransformToAncestor(_gridPanel).Transform(new WpfPoint(0, 0)).Y;
        int c = 1;
        for (int i = 1; i < items.Count; i++)
        {
            double yi = items[i].TransformToAncestor(_gridPanel).Transform(new WpfPoint(0, 0)).Y;
            if (Math.Abs(yi - y0) > 4) break;
            c++;
        }
        return Math.Max(1, c);
    }

    public Task<string?> AskPathAsync(string title, string sub, string initial, bool allowRemove)
    {
        var tcs = new TaskCompletionSource<string?>();
        _modalOpen = true;

        var inkInput = _isDarkTheme ? UiHelpers.HexBrush("#F4FFFFFF") : UiHelpers.HexBrush("#17171a");
        var inpBg = _isDarkTheme ? UiHelpers.Brush(Colors.White, 0.08) : UiHelpers.Brush(Colors.Black, 0.05);
        var inpBd = _isDarkTheme ? UiHelpers.Brush(Colors.White, 0.16) : UiHelpers.Brush(Colors.Black, 0.14);
        var tb = new WpfTextBox
        {
            Text = initial, FontSize = 13,
            Foreground = inkInput,
            CaretBrush = inkInput,
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
        };
        var inputWrap = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = inpBg,
            BorderBrush = inpBd,
            BorderThickness = new Thickness(1.2),
            Padding = new Thickness(7, 6, 7, 6),
            Child = tb,
        };
        tb.GotKeyboardFocus += (_, _) => inputWrap.BorderBrush = UiHelpers.HexBrush("#0A84FF");
        tb.LostKeyboardFocus += (_, _) => inputWrap.BorderBrush = inpBd;

        var browseBtn = MakeModalBtn("浏览…", false, false);
        browseBtn.Margin = new Thickness(8, 0, 0, 0);
        browseBtn.Click += (_, _) =>
        {
            _nativeDialogOpen = true;
            try
            {
                using var dlg = new System.Windows.Forms.OpenFileDialog
                {
                    Title = "选择目标程序或快捷方式",
                    Filter = "应用与快捷方式|*.exe;*.lnk;*.url|所有文件|*.*",
                };
                var dir = System.IO.Path.GetDirectoryName(tb.Text);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    tb.Text = dlg.FileName;
            }
            finally { _nativeDialogOpen = false; }
        };

        var row = new DockPanel();
        DockPanel.SetDock(browseBtn, Dock.Right);
        row.Children.Add(browseBtn);
        row.Children.Add(inputWrap);

        void Finish(string? val)
        {
            _modalHost.Children.Clear();
            _modalHost.Visibility = Visibility.Collapsed;
            _modalOpen = false;
            _onModalEscape = null;
            _onModalEnter = null;
            tcs.TrySetResult(val);
        }

        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Finish(tb.Text); }
            else if (e.Key == Key.Escape) { e.Handled = true; Finish(null); }
        };

        var sp = new StackPanel();
        var inkTitle = _isDarkTheme ? UiHelpers.HexBrush("#F4FFFFFF") : UiHelpers.HexBrush("#17171a");
        var inkSub = _isDarkTheme ? UiHelpers.Brush(Colors.White, 0.58) : UiHelpers.Brush(Colors.Black, 0.52);
        sp.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = inkTitle, Margin = new Thickness(0, 0, 0, 6) });
        if (!string.IsNullOrEmpty(sub))
            sp.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = inkSub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        sp.Children.Add(row);

        var btns = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 16, 0, 0) };
        if (allowRemove)
        {
            var rm = MakeModalBtn("从库中移除", false, true);
            rm.Margin = new Thickness(0);
            rm.Click += (_, _) => Finish("__REMOVE__");
            DockPanel.SetDock(rm, Dock.Left);
            btns.Children.Add(rm);
        }
        var ok = MakeModalBtn("保存", true, false);
        ok.Click += (_, _) => Finish(tb.Text);
        var cancel = MakeModalBtn("取消", false, false);
        cancel.Click += (_, _) => Finish(null);
        DockPanel.SetDock(ok, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        sp.Children.Add(btns);

        var card = new Border
        {
            Width = 440,
            Padding = new Thickness(20, 18, 20, 16),
            CornerRadius = new CornerRadius(14),
            Background = _isDarkTheme ? UiHelpers.MakeGlassBrush(WpfColor.FromRgb(32, 33, 40), 0.97) : System.Windows.Media.Brushes.White,
            BorderBrush = UiHelpers.MakeSpecularBorder(_isDarkTheme),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 32, ShadowDepth = 8, Opacity = _isDarkTheme ? 0.45 : 0.28 },
            Child = sp,
        };
        ShowModal(card, () => Finish(null));
        Dispatcher.BeginInvoke(() => { tb.Focus(); tb.SelectAll(); });
        return tcs.Task;
    }

    // ---- 面板内模态对话框（不抢焦点、不触发 closeOnBlur）----
    public Task<string?> AskTextAsync(string title, string sub, string initial, bool isPassword, string okText)
    {
        var tcs = new TaskCompletionSource<string?>();
        _modalOpen = true;

        var inkInput = _isDarkTheme ? UiHelpers.HexBrush("#F4FFFFFF") : UiHelpers.HexBrush("#17171a");
        var inpBg = _isDarkTheme ? UiHelpers.Brush(Colors.White, 0.08) : UiHelpers.Brush(Colors.Black, 0.05);
        var inpBd = _isDarkTheme ? UiHelpers.Brush(Colors.White, 0.16) : UiHelpers.Brush(Colors.Black, 0.14);
        Control input = isPassword
            ? new PasswordBox { FontSize = 13, Foreground = inkInput, CaretBrush = inkInput, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(4, 2, 4, 2) }
            : new WpfTextBox { Text = initial, FontSize = 13, Foreground = inkInput, CaretBrush = inkInput, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(4, 2, 4, 2) };

        var inputWrap = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = inpBg,
            BorderBrush = inpBd,
            BorderThickness = new Thickness(1.2),
            Padding = new Thickness(7, 6, 7, 6),
            Child = input,
        };
        input.GotKeyboardFocus += (_, _) => inputWrap.BorderBrush = UiHelpers.HexBrush("#0A84FF");
        input.LostKeyboardFocus += (_, _) => inputWrap.BorderBrush = inpBd;

        void Finish(string? val)
        {
            _modalHost.Children.Clear();
            _modalHost.Visibility = Visibility.Collapsed;
            _modalOpen = false;
            _onModalEscape = null;
            tcs.TrySetResult(val);
        }

        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Finish(input is PasswordBox pb ? pb.Password : ((WpfTextBox)input).Text); }
            else if (e.Key == Key.Escape) { e.Handled = true; Finish(null); }
        };

        var card = BuildModalCard(title, sub, inputWrap, okText, isDanger: false, onlyOk: false,
            onOk: () => Finish(input is PasswordBox pb ? pb.Password : ((WpfTextBox)input).Text),
            onCancel: () => Finish(null));
        ShowModal(card, () => Finish(null));
        Dispatcher.BeginInvoke(() => { input.Focus(); if (input is WpfTextBox tb) tb.SelectAll(); });
        return tcs.Task;
    }

    public Task<bool> AskConfirmAsync(string title, string sub, string okText, bool isDanger, bool onlyOk = false)
    {
        var tcs = new TaskCompletionSource<bool>();
        _modalOpen = true;
        void Finish(bool ok)
        {
            _modalHost.Children.Clear();
            _modalHost.Visibility = Visibility.Collapsed;
            _modalOpen = false;
            _onModalEscape = null;
            _onModalEnter = null;
            tcs.TrySetResult(ok);
        }
        var card = BuildModalCard(title, sub, null, okText, isDanger, onlyOk, () => Finish(true), () => Finish(false));
        ShowModal(card, () => Finish(false), onEnter: () => Finish(true));
        return tcs.Task;
    }

    public Task<List<ScanCandidate>?> PickAppsAsync(List<ScanCandidate> candidates, bool preferReplace)
    {
        var tcs = new TaskCompletionSource<List<ScanCandidate>?>();
        _modalOpen = true;

        bool hasDup = candidates.Any(c => c.dup);
        bool replaceMode = preferReplace && hasDup;
        var rows = new List<(ScanCandidate cand, WpfCheckBox cb)>();

        var listStack = new StackPanel();
        var okBtn = MakeModalBtn("添加", isPrimary: true, isDanger: false);
        var skipBtn = MakeModalBtn("跳过重复", isPrimary: !replaceMode, isDanger: false);
        var repBtn = MakeModalBtn("替换重复", isPrimary: replaceMode, isDanger: false);

        void UpdateOkLabel()
        {
            var checkedRows = rows.Where(r => r.cb.IsChecked == true).ToList();
            int nDup = checkedRows.Count(r => r.cand.dup);
            int nNew = checkedRows.Count - nDup;
            if (checkedRows.Count == 0) { okBtn.Content = hasDup ? "全部跳过" : "添加"; return; }
            var parts = new List<string>();
            if (nNew > 0) parts.Add($"新增 {nNew}");
            if (nDup > 0) parts.Add($"替换 {nDup}");
            okBtn.Content = string.Join(" + ", parts) + " 个";
        }

        void ApplyDupMode(bool rep)
        {
            replaceMode = rep;
            foreach (var (c, cb) in rows) if (c.dup) cb.IsChecked = rep;
            skipBtn.Style = !rep ? _btnPrimary : _btnNeutralLight;
            repBtn.Style = rep ? _btnPrimary : _btnNeutralLight;
            UpdateOkLabel();
        }

        foreach (var c in candidates)
        {
            var cb = new WpfCheckBox { IsChecked = c.dup ? replaceMode : true, Style = UiHelpers.GetModernCheckBoxStyle(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            cb.Click += (_, _) => UpdateOkLabel();
            rows.Add((c, cb));

            var dp = new DockPanel();
            DockPanel.SetDock(cb, Dock.Left);
            dp.Children.Add(cb);
            if (!string.IsNullOrEmpty(c.group) && c.group != "__root__")
            {
                var gp = new TextBlock { Text = "→ " + c.group, FontSize = 11.5, Foreground = UiHelpers.HexBrush("#9a9aa0"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(gp, Dock.Right);
                dp.Children.Add(gp);
            }
            if (c.dup)
            {
                var tag = new Border
                {
                    Background = UiHelpers.Brush(WpfColor.FromRgb(255, 159, 10), 0.22),
                    CornerRadius = new CornerRadius(999),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = c.reason == "path" ? "同一文件" : "同名", FontSize = 10.5, Foreground = UiHelpers.HexBrush("#7a5200") },
                };
                DockPanel.SetDock(tag, Dock.Right);
                dp.Children.Add(tag);
            }
            dp.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(c.name) ? c.path : c.name,
                FontSize = 13,
                Foreground = c.dup ? UiHelpers.HexBrush("#7a5200") : UiHelpers.HexBrush("#17171a"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var rowBorder = new Border
            {
                Padding = new Thickness(10, 7, 10, 7),
                Background = c.dup ? UiHelpers.Brush(WpfColor.FromRgb(255, 159, 10), 0.08) : System.Windows.Media.Brushes.Transparent,
                Child = dp,
            };
            listStack.Children.Add(rowBorder);
        }

        void Finish(List<ScanCandidate>? res)
        {
            _modalHost.Children.Clear();
            _modalHost.Visibility = Visibility.Collapsed;
            _modalOpen = false;
            _onModalEscape = null;
            tcs.TrySetResult(res);
        }

        var body = new StackPanel();
        int nFresh = candidates.Count(c => !c.dup);
        int nDupCnt = candidates.Count(c => c.dup);
        body.Children.Add(new TextBlock
        {
            Text = $"新增 {nFresh} 个" + (nDupCnt > 0 ? $"，重复 {nDupCnt} 个" : ""),
            FontSize = 12, Foreground = UiHelpers.Brush(Colors.Black, 0.5), Margin = new Thickness(0, 0, 0, 8),
        });

        if (hasDup)
        {
            skipBtn.Click += (_, _) => ApplyDupMode(false);
            repBtn.Click += (_, _) => ApplyDupMode(true);
            var dupBar = new DockPanel();
            DockPanel.SetDock(repBtn, Dock.Right);
            DockPanel.SetDock(skipBtn, Dock.Right);
            dupBar.Children.Add(repBtn);
            dupBar.Children.Add(skipBtn);
            dupBar.Children.Add(new TextBlock { Text = $"有 {nDupCnt} 个已在库中", FontSize = 12, Foreground = UiHelpers.HexBrush("#7a5200"), VerticalAlignment = VerticalAlignment.Center });
            body.Children.Add(new Border
            {
                Background = UiHelpers.Brush(WpfColor.FromRgb(255, 159, 10), 0.14),
                BorderBrush = UiHelpers.Brush(WpfColor.FromRgb(255, 159, 10), 0.4),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Child = dupBar,
            });
        }

        var pickScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listStack };
        UiHelpers.ApplyModernScrollBar(pickScroll, dark: false);
        UiHelpers.EnableSmoothWheelScroll(pickScroll);
        body.Children.Add(new Border
        {
            BorderBrush = UiHelpers.Brush(Colors.Black, 0.1),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            MaxHeight = 320,
            Margin = new Thickness(0, 0, 0, 12),
            Child = pickScroll,
        });

        var allBtn = MakeModalBtn("全选", false, false);
        allBtn.Click += (_, _) => { foreach (var (c, cb) in rows) if (!c.dup || replaceMode) cb.IsChecked = true; UpdateOkLabel(); };
        var noneBtn = MakeModalBtn("清空", false, false);
        noneBtn.Click += (_, _) => { foreach (var (_, cb) in rows) cb.IsChecked = false; UpdateOkLabel(); };
        var cancelBtn = MakeModalBtn("取消", false, false);
        cancelBtn.Click += (_, _) => Finish(null);
        okBtn.Click += (_, _) =>
        {
            var picked = rows.Where(r => r.cb.IsChecked == true).Select(r => new ScanCandidate
            {
                path = r.cand.path,
                name = r.cand.name,
                group = r.cand.group,
                dup = r.cand.dup,
                existingPath = r.cand.existingPath,
                replace = r.cand.dup,
            }).ToList();
            Finish(picked);
        };

        var foot = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(allBtn, Dock.Left);
        DockPanel.SetDock(noneBtn, Dock.Left);
        DockPanel.SetDock(okBtn, Dock.Right);
        DockPanel.SetDock(cancelBtn, Dock.Right);
        foot.Children.Add(allBtn);
        foot.Children.Add(noneBtn);
        foot.Children.Add(okBtn);
        foot.Children.Add(cancelBtn);
        body.Children.Add(foot);

        ApplyDupMode(replaceMode);

        var card = new Border
        {
            Width = 500,
            Padding = new Thickness(20, 18, 20, 16),
            CornerRadius = new CornerRadius(14),
            Background = System.Windows.Media.Brushes.White,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 32, ShadowDepth = 8, Opacity = 0.28 },
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "选择要添加的应用", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = UiHelpers.HexBrush("#17171a"), Margin = new Thickness(0, 0, 0, 4) },
                    body,
                },
            },
        };
        ShowModal(card, () => Finish(null));
        return tcs.Task;
    }

    private Border BuildModalCard(string title, string sub, UIElement? body, string okText, bool isDanger, bool onlyOk, Action onOk, Action onCancel)
    {
        var sp = new StackPanel();
        var inkTitle = _isDarkTheme ? UiHelpers.HexBrush("#F4FFFFFF") : UiHelpers.HexBrush("#17171a");
        var inkSub = _isDarkTheme ? UiHelpers.Brush(Colors.White, 0.58) : UiHelpers.Brush(Colors.Black, 0.52);
        sp.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = inkTitle, Margin = new Thickness(0, 0, 0, 6) });
        if (!string.IsNullOrEmpty(sub))
            sp.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = inkSub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        if (body != null) sp.Children.Add(body);

        var btns = new StackPanel { Orientation = WpfOrientation.Horizontal, HorizontalAlignment = WpfHorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        if (!onlyOk)
        {
            var c = MakeModalBtn("取消", false, false);
            c.Click += (_, _) => onCancel();
            btns.Children.Add(c);
        }
        var ok = MakeModalBtn(okText, !isDanger, isDanger);
        ok.Click += (_, _) => onOk();
        btns.Children.Add(ok);
        sp.Children.Add(btns);

        return new Border
        {
            Width = 360,
            Padding = new Thickness(20, 18, 20, 16),
            CornerRadius = new CornerRadius(14),
            Background = _isDarkTheme ? UiHelpers.MakeGlassBrush(WpfColor.FromRgb(32, 33, 40), 0.97) : System.Windows.Media.Brushes.White,
            BorderBrush = UiHelpers.MakeSpecularBorder(_isDarkTheme),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 32, ShadowDepth = 8, Opacity = _isDarkTheme ? 0.45 : 0.28 },
            Child = sp,
        };
    }

    private WpfButton MakeModalBtn(string text, bool isPrimary, bool isDanger)
    {
        return new WpfButton
        {
            Content = text,
            FontSize = 12.5,
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(6, 0, 0, 0),
            Style = isDanger ? _btnDanger : isPrimary ? _btnPrimary : (_isDarkTheme ? _btnNeutralDark : _btnNeutralLight),
        };
    }

    private void ShowModal(Border card, Action onBackdrop, Action? onEnter = null)
    {
        _onModalEscape = onBackdrop;
        _onModalEnter = onEnter;
        _modalHost.Children.Clear();
        var backdrop = new Border { Background = UiHelpers.Brush(Colors.Black, 0.32) };
        backdrop.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == backdrop) onBackdrop(); };
        _modalHost.Children.Add(backdrop);
        _modalHost.Children.Add(card);
        _modalHost.Visibility = Visibility.Visible;
    }
}
