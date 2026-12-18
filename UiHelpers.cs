using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;

namespace DockPad;

internal static class UiHelpers
{
    public static readonly WpfFontFamily UiFont = new("Segoe UI, Microsoft YaHei UI, Microsoft YaHei");

    private const string PyLetters = "abcdefghjklmnopqrstwxyz";
    private const string PyBounds = "阿八嚓哒妸发旮哈讥咔拉妈拿噢妑七呥扨它穵夕丫帀";
    // GB2312 一级字库按 zh-CN 拼音序的 396 个音节首字表（零外部依赖实现准确全拼）
    private static readonly (string py, string ch)[] FullPyBounds =
    {
        ("a","啊"),("ai","埃"),("an","安"),("ang","肮"),("ao","凹"),
        ("ba","八"),("bai","白"),("ban","班"),("bang","帮"),("bao","包"),("bei","杯"),("ben","奔"),("beng","崩"),("bi","逼"),("bian","边"),("biao","标"),("bie","憋"),("bin","宾"),("bing","冰"),("bo","拨"),("bu","不"),
        ("ca","擦"),("cai","猜"),("can","餐"),("cang","仓"),("cao","操"),("ce","册"),("ceng","层"),("cha","叉"),("chai","拆"),("chan","搀"),("chang","昌"),("chao","抄"),("che","车"),("chen","尘"),("cheng","撑"),("chi","吃"),("chong","充"),("chou","抽"),("chu","出"),("chuai","揣"),("chuan","川"),("chuang","窗"),("chui","吹"),("chun","春"),("chuo","戳"),("ci","疵"),("cong","聪"),("cou","凑"),("cu","粗"),("cuan","窜"),("cui","崔"),("cun","村"),("cuo","搓"),
        ("da","搭"),("dai","呆"),("dan","丹"),("dang","当"),("dao","刀"),("de","德"),("deng","灯"),("di","低"),("dian","掂"),("diao","雕"),("die","爹"),("ding","丁"),("diu","丢"),("dong","东"),("dou","兜"),("du","都"),("duan","端"),("dui","堆"),("dun","敦"),("duo","多"),
        ("e","鹅"),("en","恩"),("er","而"),
        ("fa","发"),("fan","帆"),("fang","方"),("fei","飞"),("fen","分"),("feng","风"),("fo","佛"),("fou","否"),("fu","夫"),
        ("ga","嘎"),("gai","该"),("gan","干"),("gang","冈"),("gao","高"),("ge","戈"),("gei","给"),("gen","根"),("geng","更"),("gong","工"),("gou","勾"),("gu","估"),("gua","瓜"),("guai","乖"),("guan","关"),("guang","光"),("gui","归"),("gun","滚"),("guo","锅"),
        ("ha","哈"),("hai","孩"),("han","酣"),("hang","夯"),("hao","蒿"),("he","喝"),("hei","黑"),("hen","痕"),("heng","亨"),("hong","轰"),("hou","侯"),("hu","呼"),("hua","花"),("huai","怀"),("huan","欢"),("huang","荒"),("hui","灰"),("hun","昏"),("huo","豁"),
        ("ji","击"),("jia","加"),("jian","尖"),("jiang","江"),("jiao","交"),("jie","阶"),("jin","巾"),("jing","京"),("jiong","窘"),("jiu","纠"),("ju","居"),("juan","捐"),("jue","撅"),("jun","军"),
        ("ka","喀"),("kai","开"),("kan","刊"),("kang","康"),("kao","考"),("ke","科"),("ken","肯"),("keng","坑"),("kong","空"),("kou","抠"),("ku","枯"),("kua","夸"),("kuai","块"),("kuan","宽"),("kuang","筐"),("kui","亏"),("kun","昆"),("kuo","扩"),
        ("la","拉"),("lai","来"),("lan","兰"),("lang","郎"),("lao","捞"),("le","乐"),("lei","雷"),("leng","棱"),("li","厘"),("lia","俩"),("lian","连"),("liang","良"),("liao","撩"),("lie","列"),("lin","林"),("ling","伶"),("liu","溜"),("long","龙"),("lou","楼"),("lu","卢"),("lv","驴"),("luan","乱"),("lue","掠"),("lun","伦"),("luo","罗"),
        ("ma","妈"),("mai","埋"),("man","蛮"),("mang","忙"),("mao","猫"),("me","么"),("mei","枚"),("men","门"),("meng","蒙"),("mi","眯"),("mian","眠"),("miao","苗"),("mie","灭"),("min","民"),("ming","名"),("miu","谬"),("mo","摸"),("mou","谋"),("mu","母"),
        ("na","拿"),("nai","乃"),("nan","男"),("nang","囊"),("nao","挠"),("ne","呢"),("nei","内"),("nen","嫩"),("neng","能"),("ni","妮"),("nian","拈"),("niang","娘"),("niao","鸟"),("nie","捏"),("nin","您"),("ning","宁"),("niu","牛"),("nong","农"),("nu","奴"),("nv","女"),("nuan","暖"),("nue","虐"),("nuo","挪"),
        ("o","哦"),("ou","欧"),
        ("pa","啪"),("pai","拍"),("pan","潘"),("pang","乓"),("pao","抛"),("pei","呸"),("pen","喷"),("peng","烹"),("pi","批"),("pian","偏"),("piao","飘"),("pie","撇"),("pin","拼"),("ping","乒"),("po","坡"),("pou","剖"),("pu","扑"),
        ("qi","七"),("qia","掐"),("qian","千"),("qiang","枪"),("qiao","敲"),("qie","切"),("qin","亲"),("qing","青"),("qiong","穷"),("qiu","丘"),("qu","区"),("quan","圈"),("que","缺"),("qun","群"),
        ("ran","然"),("rang","嚷"),("rao","饶"),("re","惹"),("ren","人"),("reng","扔"),("ri","日"),("rong","容"),("rou","揉"),("ru","如"),("ruan","软"),("rui","蕊"),("run","润"),("ruo","若"),
        ("sa","撒"),("sai","腮"),("san","三"),("sang","桑"),("sao","骚"),("se","色"),("sen","森"),("seng","僧"),("sha","杀"),("shai","筛"),("shan","山"),("shang","商"),("shao","烧"),("she","奢"),("shen","申"),("sheng","升"),("shi","失"),("shou","收"),("shu","书"),("shua","刷"),("shuai","衰"),("shuan","栓"),("shuang","双"),("shui","谁"),("shun","吮"),("shuo","说"),("si","丝"),("song","松"),("sou","搜"),("su","苏"),("suan","酸"),("sui","虽"),("sun","孙"),("suo","梭"),
        ("ta","他"),("tai","胎"),("tan","坍"),("tang","汤"),("tao","涛"),("te","特"),("teng","疼"),("ti","梯"),("tian","天"),("tiao","挑"),("tie","贴"),("ting","厅"),("tong","通"),("tou","偷"),("tu","凸"),("tuan","湍"),("tui","推"),("tun","吞"),("tuo","拖"),
        ("wa","挖"),("wai","歪"),("wan","弯"),("wang","汪"),("wei","威"),("wen","温"),("weng","翁"),("wo","窝"),("wu","乌"),
        ("xi","夕"),("xia","瞎"),("xian","仙"),("xiang","乡"),("xiao","消"),("xie","些"),("xin","心"),("xing","兴"),("xiong","兄"),("xiu","休"),("xu","虚"),("xuan","宣"),("xue","靴"),("xun","勋"),
        ("ya","压"),("yan","烟"),("yang","央"),("yao","腰"),("ye","椰"),("yi","一"),("yin","因"),("ying","应"),("yo","哟"),("yong","拥"),("you","优"),("yu","迂"),("yuan","渊"),("yue","约"),("yun","晕"),
        ("za","匝"),("zai","栽"),("zan","咱"),("zang","赃"),("zao","遭"),("ze","则"),("zei","贼"),("zen","怎"),("zeng","增"),("zha","扎"),("zhai","摘"),("zhan","占"),("zhang","张"),("zhao","招"),("zhe","遮"),("zhen","珍"),("zheng","争"),("zhi","之"),("zhong","中"),("zhou","州"),("zhu","朱"),("zhua","抓"),("zhuai","拽"),("zhuan","专"),("zhuang","装"),("zhui","追"),("zhun","准"),("zhuo","卓"),("zi","资"),("zong","宗"),("zou","邹"),("zu","租"),("zuan","钻"),("zui","嘴"),("zun","尊"),("zuo","作"),
    };
    private static readonly CompareInfo ZhCol = new CultureInfo("zh-CN").CompareInfo;
    private static readonly (string py, string ch)[] SortedPyBounds = BuildSortedPyBounds();
    private static readonly Dictionary<char, string[]> PolyphoneMap = new()
    {
        ['乐'] = new[] { "yue", "le" },
        ['重'] = new[] { "chong", "zhong" },
        ['长'] = new[] { "chang", "zhang" },
        ['行'] = new[] { "xing", "hang" },
        ['调'] = new[] { "tiao", "diao" },
        ['传'] = new[] { "chuan", "zhuan" },
        ['解'] = new[] { "jie", "xie" },
        ['藏'] = new[] { "cang", "zang" },
    };

    private static (string py, string ch)[] BuildSortedPyBounds()
    {
        var arr = ((string py, string ch)[])FullPyBounds.Clone();
        Array.Sort(arr, (a, b) => ZhCol.Compare(a.ch, b.ch, CompareOptions.None));
        return arr;
    }
    private static readonly ConcurrentDictionary<string, BitmapSource?> IconBitmaps = new();

    public static void ClearIconCache() => IconBitmaps.Clear();

    public static BitmapSource? LoadIcon(string? iconRef, int decodePx = 128)
    {
        if (string.IsNullOrWhiteSpace(iconRef)) return null;
        // 统一按 128px 解码并以路径为键，避免拖动图标大小滑块时按不同尺寸重复缓存导致内存暴涨
        return IconBitmaps.GetOrAdd(iconRef, _ => LoadIconCore(iconRef, 128));
    }

    private static BitmapSource? LoadIconCore(string iconRef, int decodePx)
    {
        try
        {
            if (iconRef.StartsWith("https://icons.dockpad/", StringComparison.OrdinalIgnoreCase))
            {
                var fname = iconRef["https://icons.dockpad/".Length..];
                iconRef = System.IO.Path.Combine(IconExtractor.IconsDir, fname);
            }
            if (iconRef.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                int comma = iconRef.IndexOf(',');
                if (comma < 0) return null;
                var bytes = Convert.FromBase64String(iconRef[(comma + 1)..]);
                using var ms = new MemoryStream(bytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = decodePx;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            if (!File.Exists(iconRef)) return null;
            using var fs = new FileStream(iconRef, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = decodePx;
            bmp.StreamSource = fs;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public static string PinyinInitials(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (char ch in text)
        {
            if (ch < 128)
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                continue;
            }
            if (ch >= 0x4E00 && ch <= 0x9FFF)
            {
                var s = ch.ToString();
                for (int i = PyBounds.Length - 1; i >= 0; i--)
                {
                    if (ZhCol.Compare(s, PyBounds[i].ToString(), CompareOptions.None) >= 0)
                    {
                        sb.Append(PyLetters[i]);
                        break;
                    }
                }
            }
        }
        return sb.ToString();
    }

    public static string PinyinFull(string? text, bool altPolyphone = false)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length * 3);
        foreach (char ch in text)
        {
            if (ch < 128)
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                continue;
            }
            if (PolyphoneMap.TryGetValue(ch, out var pps))
            {
                sb.Append(pps[altPolyphone && pps.Length > 1 ? 1 : 0]);
                continue;
            }
            if (ch >= 0x4E00 && ch <= 0x9FFF)
            {
                var s = ch.ToString();
                // 二分查找按 zh-CN 排序好的拼音边界表
                int lo = 0, hi = SortedPyBounds.Length - 1, hit = -1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1;
                    int cmp = ZhCol.Compare(s, SortedPyBounds[mid].ch, CompareOptions.None);
                    if (cmp >= 0) { hit = mid; lo = mid + 1; }
                    else hi = mid - 1;
                }
                if (hit >= 0) sb.Append(SortedPyBounds[hit].py);
            }
        }
        return sb.ToString();
    }

    private static bool IsSubsequence(string hay, string needle)
    {
        if (needle.Length < 2 || needle.Length > hay.Length) return false;
        int j = 0;
        for (int i = 0; i < hay.Length && j < needle.Length; i++)
            if (hay[i] == needle[j]) j++;
        return j == needle.Length;
    }

    public static bool MatchApp(AppItemDto a, string queryLower)
    {
        if (a.SearchKey == null)
        {
            string nl = a.name.ToLowerInvariant();
            string ol = a.origName.ToLowerInvariant();
            string gl = (a.group ?? "").ToLowerInvariant();
            string ini = PinyinInitials(a.name);
            string oini = PinyinInitials(a.origName);
            string full = PinyinFull(a.name);
            string fullAlt = PinyinFull(a.name, altPolyphone: true);
            string ofull = PinyinFull(a.origName);
            a.SearchKey = $"{nl}\n{ol}\n{gl}\n{ini}\n{oini}\n{full}\n{fullAlt}\n{ofull}\n{PinyinInitials(a.group)}";
        }
        if (a.SearchKey.Contains(queryLower, StringComparison.Ordinal)) return true;
        // 短英文/拼音缩写支持有序模糊子序列匹配（如 vsc -> visualstudiocode）
        if (queryLower.Length >= 2 && queryLower.All(c => c < 128 && char.IsLetterOrDigit(c)))
        {
            foreach (var part in a.SearchKey.Split('\n'))
                if (IsSubsequence(part, queryLower)) return true;
        }
        return false;
    }

    public static WpfColor ParseHex(string? hex, WpfColor fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex))
                return (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        }
        catch { }
        return fallback;
    }

    public static string ToHex(WpfColor c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    public static double Luminance(WpfColor c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    public static SolidColorBrush Brush(WpfColor c, double alpha = 1.0)
    {
        var b = new SolidColorBrush(WpfColor.FromArgb((byte)Math.Clamp(Math.Round(alpha * 255), 0, 255), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    // WPF AllowsTransparency 窗口中 Alpha=0 会导致鼠标点击穿透，保底 1/255（肉眼不可见但保留命中测试）
    public static SolidColorBrush HitTestSafeBrush(WpfColor c, double alpha)
    {
        byte a = (byte)Math.Clamp(Math.Round(alpha * 255), 1, 255);
        var b = new SolidColorBrush(WpfColor.FromArgb(a, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public static SolidColorBrush HexBrush(string hex, double alpha = 1.0) => Brush(ParseHex(hex, Colors.White), alpha);

    public static void ApplyToolWindowStyle(Window w, bool noActivate = false, bool clickThrough = false)
    {
        w.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            int ex = Win32Native.GetWindowLong(hwnd, -20);
            ex |= Win32Native.WS_EX_TOOLWINDOW;
            if (noActivate) ex |= Win32Native.WS_EX_NOACTIVATE;
            if (clickThrough) ex |= Win32Native.WS_EX_TRANSPARENT;
            Win32Native.SetWindowLong(hwnd, -20, ex);
        };
    }

    public static double GetDpiScale(Window w)
    {
        try { return VisualTreeHelper.GetDpi(w).DpiScaleX; }
        catch { return 1.0; }
    }

    public static Rect PhysRectToDip(System.Drawing.Rectangle r, double dpi) =>
        new(r.X / dpi, r.Y / dpi, r.Width / dpi, r.Height / dpi);

    public static (Rect workArea, Rect bounds, double dpi) GetScreenDipAt(int physX, int physY)
    {
        var scr = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(physX, physY));
        double dpi = Win32Native.GetMonitorDpiScale(physX, physY);
        return (PhysRectToDip(scr.WorkingArea, dpi), PhysRectToDip(scr.Bounds, dpi), dpi);
    }

    public static System.Windows.Shapes.Path MakeVectorIcon(string geometryData, double size, WpfBrush stroke, double strokeThickness = 1.8, bool fill = false)
    {
        return new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(geometryData),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Stroke = fill ? null : stroke,
            Fill = fill ? stroke : null,
            StrokeThickness = strokeThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
        };
    }

    // ---- 现代细圆角滚动条（无箭头、透明轨道、柔和胶囊滑块）----
    private static Style? _modernScrollBarStyle;

    public static void ApplyModernScrollBar(ScrollViewer sv, bool dark = false)
    {
        string thumbColor = dark ? "#38FFFFFF" : "#34000000";
        string thumbHover = dark ? "#5CFFFFFF" : "#58000000";
        string xaml = $@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='ScrollBar'>
  <Setter Property='Width' Value='7'/>
  <Setter Property='MinWidth' Value='7'/>
  <Setter Property='Margin' Value='2,6,4,6'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>
            </Track.DecreaseRepeatButton>
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='Bd' CornerRadius='3.5' Background='{thumbColor}'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='Bd' Property='Background' Value='{thumbHover}'/>
                      </Trigger>
                      <Trigger Property='IsDragging' Value='True'>
                        <Setter TargetName='Bd' Property='Background' Value='{thumbHover}'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>
            </Track.IncreaseRepeatButton>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        var style = (Style)XamlReader.Parse(xaml);
        sv.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = style;
        _modernScrollBarStyle ??= style;
    }

    // ---- 平滑惯性鼠标滚轮（告别 WPF 锯齿跳跃，带卸载清理与外部跳转打断）----
    public static void EnableSmoothWheelScroll(ScrollViewer sv)
    {
        double target = 0;
        double lastSet = 0;
        bool animating = false;
        EventHandler? onRender = null;

        void Stop()
        {
            if (!animating) return;
            CompositionTarget.Rendering -= onRender;
            animating = false;
        }

        onRender = (_, _) =>
        {
            if (!sv.IsLoaded) { Stop(); return; }
            double cur = sv.VerticalOffset;
            if (Math.Abs(cur - lastSet) > 2.5) { Stop(); return; }
            target = Math.Clamp(target, 0, sv.ScrollableHeight);
            double diff = target - cur;
            if (Math.Abs(diff) < 0.6)
            {
                sv.ScrollToVerticalOffset(target);
                Stop();
                return;
            }
            double next = cur + diff * 0.28;
            lastSet = next;
            sv.ScrollToVerticalOffset(next);
        };

        sv.Unloaded += (_, _) => Stop();
        sv.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (!animating) { target = sv.VerticalOffset; lastSet = target; }
            target = Math.Clamp(target - e.Delta * 0.85, 0, sv.ScrollableHeight);
            if (!animating)
            {
                animating = true;
                CompositionTarget.Rendering += onRender;
            }
        };
    }

    // ---- 玻璃渐变与自定义多色渐变（纯 WPF 抗锯齿圆角，规避 DWM Acrylic 拖动掉帧与方角毛边）----
    public const string TwilightGradientSpec = "grad:45:#16223e:#304880:#765c9a:#d4947e";

    private static readonly System.Text.RegularExpressions.Regex Hex6Re =
        new("^#[0-9a-f]{6}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    public static bool TryParseGradient(string? spec, out double angle, out List<WpfColor> stops)
    {
        angle = 45;
        stops = new List<WpfColor>();
        if (string.IsNullOrWhiteSpace(spec)) return false;
        var s = spec.Trim();
        if (!s.StartsWith("grad:", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = s.Split(':', StringSplitOptions.RemoveEmptyEntries);
        // grad:<angle>:<#c1>:<#c2>[:<#c3>[:<#c4>]]
        if (parts.Length < 4 || parts.Length > 6) return false;
        if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var deg) || !double.IsFinite(deg))
            return false;
        angle = ((deg % 360) + 360) % 360;
        for (int i = 2; i < parts.Length; i++)
        {
            if (!Hex6Re.IsMatch(parts[i])) return false;
            stops.Add(ParseHex(parts[i], Colors.Black));
        }
        return stops.Count >= 2;
    }

    public static string FormatGradient(double angle, IReadOnlyList<WpfColor> stops)
    {
        int deg = (int)Math.Round(((angle % 360) + 360) % 360) % 360;
        var hexes = stops.Take(4).Select(ToHex);
        return $"grad:{deg}:{string.Join(":", hexes)}";
    }

    public static bool IsValidSurfaceColor(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return false;
        var s = spec.Trim();
        return Hex6Re.IsMatch(s) || TryParseGradient(s, out _, out _);
    }

    public static WpfColor PrimaryColorOf(string? spec, WpfColor fallback)
    {
        if (TryParseGradient(spec, out _, out var stops) && stops.Count > 0) return stops[0];
        return ParseHex(spec, fallback);
    }

    public static double SurfaceLuminance(string? spec, WpfColor fallback)
    {
        if (TryParseGradient(spec, out _, out var stops) && stops.Count > 0)
            return stops.Average(Luminance);
        return Luminance(ParseHex(spec, fallback));
    }

    public static LinearGradientBrush MakeGradientBrush(double angle, IReadOnlyList<WpfColor> stops, double alpha)
    {
        byte a = (byte)Math.Clamp(Math.Round(alpha * 255), 1, 255);
        double rad = angle * Math.PI / 180.0;
        double dx = Math.Cos(rad);
        double dy = Math.Sin(rad);
        double norm = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (norm > 1e-6) { dx /= norm; dy /= norm; }
        var g = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0.5 - dx * 0.5, 0.5 - dy * 0.5),
            EndPoint = new System.Windows.Point(0.5 + dx * 0.5, 0.5 + dy * 0.5),
        };
        int n = stops.Count;
        for (int i = 0; i < n; i++)
        {
            double offset = n == 1 ? 0.0 : (double)i / (n - 1);
            var c = stops[i];
            g.GradientStops.Add(new GradientStop(WpfColor.FromArgb(a, c.R, c.G, c.B), offset));
        }
        g.Freeze();
        return g;
    }

    public static WpfBrush MakeSurfaceBrush(string? spec, double alpha, WpfColor fallback)
    {
        double a = Math.Clamp(alpha, 0, 1);
        if (a < 0.04)
            return HitTestSafeBrush(PrimaryColorOf(spec, fallback), a);
        if (TryParseGradient(spec, out var angle, out var stops))
            return MakeGradientBrush(angle, stops, a);
        return MakeGlassBrush(ParseHex(spec, fallback), a);
    }

    public static LinearGradientBrush MakeTwilightGradientBrush(double alpha)
    {
        TryParseGradient(TwilightGradientSpec, out var angle, out var stops);
        return MakeGradientBrush(angle, stops, alpha);
    }

    public static LinearGradientBrush MakeGlassBrush(WpfColor baseCol, double alpha)
    {
        byte aTop = (byte)Math.Clamp(Math.Round(Math.Min(1.0, alpha * 1.06) * 255), 1, 255);
        byte aBot = (byte)Math.Clamp(Math.Round(alpha * 255), 1, 255);
        bool dark = Luminance(baseCol) < 0.5;
        int lift = dark ? 14 : 6;
        var topCol = WpfColor.FromArgb(aTop,
            (byte)Math.Min(255, baseCol.R + lift),
            (byte)Math.Min(255, baseCol.G + lift),
            (byte)Math.Min(255, baseCol.B + lift));
        var botCol = WpfColor.FromArgb(aBot, baseCol.R, baseCol.G, baseCol.B);
        var lg = new LinearGradientBrush(topCol, botCol, 90);
        lg.Freeze();
        return lg;
    }

    public static LinearGradientBrush MakeSpecularBorder(bool dark, double strength = 1.0)
    {
        byte aTop = (byte)Math.Clamp(Math.Round((dark ? 68 : 210) * strength), 0, 255);
        byte aMid = (byte)Math.Clamp(Math.Round((dark ? 28 : 42) * strength), 0, 255);
        byte aBot = (byte)Math.Clamp(Math.Round((dark ? 16 : 32) * strength), 0, 255);
        WpfColor cTop = dark ? Colors.White : Colors.White;
        WpfColor cBot = dark ? Colors.White : Colors.Black;
        var lg = new LinearGradientBrush { StartPoint = new System.Windows.Point(0.5, 0), EndPoint = new System.Windows.Point(0.5, 1) };
        lg.GradientStops.Add(new GradientStop(WpfColor.FromArgb(aTop, cTop.R, cTop.G, cTop.B), 0.0));
        lg.GradientStops.Add(new GradientStop(WpfColor.FromArgb(aMid, cBot.R, cBot.G, cBot.B), 0.45));
        lg.GradientStops.Add(new GradientStop(WpfColor.FromArgb(aBot, cBot.R, cBot.G, cBot.B), 1.0));
        lg.Freeze();
        return lg;
    }

    // ---- 现代圆角阴影右键菜单（支持深浅色自适应 + 双栏对齐）----
    private static Style? _modernMenuLightStyle, _modernMenuDarkStyle;
    private static Style? _modernItemLightStyle, _modernItemDarkStyle;
    private static Style? _modernSubLightStyle, _modernSubDarkStyle;
    private static Style? _modernDangerLightStyle, _modernDangerDarkStyle;
    private static Style? _modernSepLightStyle, _modernSepDarkStyle;

    private static void EnsureMenuStyles()
    {
        if (_modernMenuLightStyle != null) return;
        _modernMenuLightStyle = MakeContextMenuStyle("#F7FFFFFF", "#1C000000", 0.16);
        _modernMenuDarkStyle = MakeContextMenuStyle("#F222232A", "#26FFFFFF", 0.36);

        _modernItemLightStyle = MakeMenuItemStyle("#1C1C1E", "#12000000");
        _modernItemDarkStyle = MakeMenuItemStyle("#F2FFFFFF", "#1EFFFFFF");
        _modernSubLightStyle = MakeSubMenuStyle("#1C1C1E", "#12000000", "#66000000", "#F7FFFFFF", "#1C000000", 0.16);
        _modernSubDarkStyle = MakeSubMenuStyle("#F2FFFFFF", "#1EFFFFFF", "#8CFFFFFF", "#F222232A", "#26FFFFFF", 0.36);
        _modernDangerLightStyle = MakeMenuItemStyle("#D93025", "#18D93025");
        _modernDangerDarkStyle = MakeMenuItemStyle("#FF6961", "#24FF453A");

        _modernSepLightStyle = MakeSepStyle("#14000000");
        _modernSepDarkStyle = MakeSepStyle("#1CFFFFFF");
    }

    private static Style MakeContextMenuStyle(string bg, string border, double shadowOp) => (Style)XamlReader.Parse($@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContextMenu'>
  <Setter Property='HasDropShadow' Value='False'/>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ContextMenu'>
        <Border Margin='10' Padding='5' CornerRadius='12' Background='{bg}' BorderBrush='{border}' BorderThickness='1' MinWidth='166'>
          <Border.Effect>
            <DropShadowEffect Color='Black' BlurRadius='22' ShadowDepth='6' Opacity='{shadowOp:F2}'/>
          </Border.Effect>
          <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
        </Border>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");

    private static Style MakeSepStyle(string color) => (Style)XamlReader.Parse($@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Separator'>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Separator'>
        <Border Height='1' Margin='8,4' Background='{color}'/>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");

    private static Style MakeMenuItemStyle(string fg, string hoverBg) => (Style)XamlReader.Parse($@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='MenuItem'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='FontFamily' Value='Segoe UI, Microsoft YaHei UI'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Foreground' Value='{fg}'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='MenuItem'>
        <Border x:Name='Bd' CornerRadius='7' Padding='11,7' Background='Transparent'>
          <ContentPresenter ContentSource='Header' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsHighlighted' Value='True'>
            <Setter TargetName='Bd' Property='Background' Value='{hoverBg}'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");

    private static Style MakeSubMenuStyle(string fg, string hoverBg, string arrowFg, string popupBg, string popupBorder, double shadowOp) => (Style)XamlReader.Parse($@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='MenuItem'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='FontFamily' Value='Segoe UI, Microsoft YaHei UI'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Foreground' Value='{fg}'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='MenuItem'>
        <Grid>
          <Border x:Name='Bd' CornerRadius='7' Padding='11,7' Background='Transparent'>
            <Grid>
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width='*'/>
                <ColumnDefinition Width='Auto'/>
              </Grid.ColumnDefinitions>
              <ContentPresenter ContentSource='Header' VerticalAlignment='Center'/>
              <Path Grid.Column='1' Data='M0,0 L4.5,4 L0,8' Stroke='{arrowFg}' StrokeThickness='1.5'
                    StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round'
                    VerticalAlignment='Center' Margin='14,0,2,0' IsHitTestVisible='False'/>
            </Grid>
          </Border>
          <Popup x:Name='PART_Popup' AllowsTransparency='True' Focusable='False'
                 IsOpen='{{Binding IsSubmenuOpen, RelativeSource={{RelativeSource TemplatedParent}}}}'
                 Placement='Custom' PopupAnimation='Fade'>
            <Grid>
              <Border x:Name='BridgeL' Width='14' HorizontalAlignment='Left' Margin='0,10,0,10' Background='#01000000'/>
              <Border x:Name='BridgeR' Width='14' HorizontalAlignment='Right' Margin='0,10,0,10' Background='#01000000'/>
              <Border x:Name='SubBd' Margin='10' Padding='5' CornerRadius='12' Background='{popupBg}' BorderBrush='{popupBorder}' BorderThickness='1' MinWidth='152'>
                <Border.Effect>
                  <DropShadowEffect Color='Black' BlurRadius='22' ShadowDepth='6' Opacity='{shadowOp:F2}'/>
                </Border.Effect>
                <ScrollViewer CanContentScroll='True' VerticalScrollBarVisibility='Auto' MaxHeight='380'>
                  <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
                </ScrollViewer>
              </Border>
            </Grid>
          </Popup>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsHighlighted' Value='True'>
            <Setter TargetName='Bd' Property='Background' Value='{hoverBg}'/>
          </Trigger>
          <Trigger Property='IsSubmenuOpen' Value='True'>
            <Setter TargetName='Bd' Property='Background' Value='{hoverBg}'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");

    public static ContextMenu CreateModernMenu(bool dark = false)
    {
        EnsureMenuStyles();
        return new ContextMenu
        {
            Style = dark ? _modernMenuDarkStyle : _modernMenuLightStyle,
            Tag = dark,
        };
    }

    public static MenuItem AddModernMenuItem(ContextMenu cm, string header, Action? onClick, bool danger = false)
    {
        EnsureMenuStyles();
        bool dark = cm.Tag is true;
        var style = danger
            ? (dark ? _modernDangerDarkStyle : _modernDangerLightStyle)
            : (dark ? _modernItemDarkStyle : _modernItemLightStyle);
        var mi = new MenuItem { Header = header, Style = style };
        if (onClick != null) mi.Click += (_, _) => onClick();
        cm.Items.Add(mi);
        return mi;
    }

    public static MenuItem AddModernSubMenu(ContextMenu cm, string header)
    {
        EnsureMenuStyles();
        bool dark = cm.Tag is true;
        var sub = new MenuItem
        {
            Header = header,
            Style = dark ? _modernSubDarkStyle : _modernSubLightStyle,
            StaysOpenOnClick = true,
            Tag = dark,
        };
        sub.Loaded += (_, _) =>
        {
            if (sub.Template?.FindName("PART_Popup", sub) is not System.Windows.Controls.Primitives.Popup popup) return;
            if (popup.CustomPopupPlacementCallback != null) return;
            popup.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
            {
                double dpi = VisualTreeHelper.GetDpi(sub).DpiScaleX;
                if (dpi <= 0) dpi = 1.0;
                // Subcard sits 10dip inside popup; main card extends 6dip outside MenuItem.
                // Overlap 2dip into main card border so BridgeL/BridgeR (14dip) overlaps MenuItem by 6dip -> zero dead gap even when MenuShowDelay=0.
                double dxRight = targetSize.Width - 6 * dpi;
                double dxLeft = -popupSize.Width + 6 * dpi;
                double dy = -16 * dpi;
                return new[]
                {
                    new System.Windows.Controls.Primitives.CustomPopupPlacement(new System.Windows.Point(dxRight, dy), System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
                    new System.Windows.Controls.Primitives.CustomPopupPlacement(new System.Windows.Point(dxLeft, dy), System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
                };
            };
        };
        cm.Items.Add(sub);
        return sub;
    }

    public static void AddModernSubItem(MenuItem parent, string header, Action onClick, bool danger = false, bool isChecked = false)
    {
        EnsureMenuStyles();
        bool dark = parent.Tag is true;
        var style = danger
            ? (dark ? _modernDangerDarkStyle : _modernDangerLightStyle)
            : (dark ? _modernItemDarkStyle : _modernItemLightStyle);
        var row = BuildAlignedMenuLabel(header, isChecked, dark ? HexBrush("#F2FFFFFF") : HexBrush("#1C1C1E"), danger);
        var mi = new MenuItem { Header = row, Style = style };
        mi.Click += (_, _) => onClick();
        parent.Items.Add(mi);
    }

    public static void AddModernSeparator(ContextMenu cm)
    {
        EnsureMenuStyles();
        bool dark = cm.Tag is true;
        cm.Items.Add(new Separator { Style = dark ? _modernSepDarkStyle : _modernSepLightStyle });
    }

    private static Grid BuildAlignedMenuLabel(string text, bool isChecked, WpfBrush fg, bool danger)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (isChecked)
        {
            var chk = MakeVectorIcon("M3,8.5 L6.5,12 L13,4.5", 11, danger ? fg : HexBrush("#0A84FF"), 2.1);
            chk.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            chk.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(chk, 0);
            g.Children.Add(chk);
        }
        var tb = new TextBlock { Text = text, FontFamily = UiFont, FontSize = 13, Foreground = fg, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(tb, 1);
        g.Children.Add(tb);
        return g;
    }

    // ---- 现代细圆角滑块（左侧蓝色进度条 + 圆形白滑块）----
    public static Style MakeModernSliderStyle(bool dark)
    {
        string trackBg = dark ? "#2EFFFFFF" : "#20000000";
        string thumbBorder = dark ? "#30000000" : "#26000000";
        return (Style)XamlReader.Parse($@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='Slider'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Height' Value='22'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Slider'>
        <Grid VerticalAlignment='Center' Height='22'>
          <Border Height='4' CornerRadius='2' Background='{trackBg}' VerticalAlignment='Center'/>
          <Track x:Name='PART_Track'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Height='4' CornerRadius='2' Background='#0A84FF' VerticalAlignment='Center'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.Thumb>
              <Thumb Width='15' Height='15'>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='Knob' Width='15' Height='15' CornerRadius='7.5' Background='#FFFFFF' BorderBrush='{thumbBorder}' BorderThickness='1'>
                      <Border.Effect>
                        <DropShadowEffect Color='Black' BlurRadius='5' ShadowDepth='1' Opacity='0.28'/>
                      </Border.Effect>
                    </Border>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='Knob' Property='Background' Value='#F4F8FF'/>
                        <Setter TargetName='Knob' Property='BorderBrush' Value='#0A84FF'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='Slider.IncreaseLarge' Opacity='0' Focusable='False'/>
            </Track.IncreaseRepeatButton>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");
    }

    // ---- 现代圆角扁平按钮（替代 WPF 默认方角灰按钮）----
    public static Style MakeModernButtonStyle(string bg, string hoverBg, string pressBg, string fg, string border = "Transparent", double radius = 8)
    {
        return (Style)XamlReader.Parse($@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='Button'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='FontFamily' Value='Segoe UI, Microsoft YaHei UI'/>
  <Setter Property='Foreground' Value='{fg}'/>
  <Setter Property='Background' Value='{bg}'/>
  <Setter Property='BorderBrush' Value='{border}'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='Bd' CornerRadius='{radius}' Background='{{TemplateBinding Background}}'
                BorderBrush='{{TemplateBinding BorderBrush}}' BorderThickness='{{TemplateBinding BorderThickness}}'
                Padding='{{TemplateBinding Padding}}'>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='Bd' Property='Background' Value='{hoverBg}'/>
          </Trigger>
          <Trigger Property='IsPressed' Value='True'>
            <Setter TargetName='Bd' Property='Background' Value='{pressBg}'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter TargetName='Bd' Property='Opacity' Value='0.42'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");
    }

    private static Style? _modernCheckBoxStyle;
    public static Style GetModernCheckBoxStyle() => _modernCheckBoxStyle ??= (Style)XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='CheckBox'>
  <Setter Property='OverridesDefaultStyle' Value='True'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='CheckBox'>
        <Border x:Name='Box' Width='16' Height='16' CornerRadius='4.5' Background='#FFFFFF' BorderBrush='#38000000' BorderThickness='1.3'>
          <Path x:Name='Mark' Data='M3.5,8.2 L6.7,11.4 L12.6,4.8' Stroke='#FFFFFF' StrokeThickness='2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='Box' Property='Background' Value='#0A84FF'/>
            <Setter TargetName='Box' Property='BorderBrush' Value='#0A84FF'/>
            <Setter TargetName='Mark' Property='Visibility' Value='Visible'/>
          </Trigger>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='Box' Property='BorderBrush' Value='#0A84FF'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");

    // ---- 现代自绘 WPF 取色器（支持实时预览与取消回滚，替代 Win95 系统颜色弹窗）----
    public static WpfColor? ShowColorPicker(Window owner, WpfColor current, Action<WpfColor>? onLive = null)
    {
        var dlg = new ColorPickerWindow(owner, current, onLive);
        dlg.ShowDialog();
        return dlg.Confirmed ? dlg.SelectedColor : null;
    }

    public static string? ShowSurfaceColorPicker(Window owner, string currentSpec, Action<string>? onLive = null)
    {
        var dlg = new ColorPickerWindow(owner, currentSpec, onLive);
        dlg.ShowDialog();
        return dlg.Confirmed ? dlg.SelectedSpec : null;
    }

    // ---- 现代自绘 WPF 浮窗菜单（支持深浅色主题 + 精准图标列对齐）----
    public sealed record FloatingMenuEntry(string? Label, Action? OnClick = null, bool Danger = false, bool IsSeparator = false, bool Checked = false);

    public static Window ShowModernFloatingMenu(IEnumerable<FloatingMenuEntry> entries, bool dark = false)
    {
        var itemList = entries.ToList();
        bool hasAnyCheck = itemList.Any(e => e.Checked);
        var list = new StackPanel();
        Window? win = null;

        foreach (var entry in itemList)
        {
            if (entry.IsSeparator)
            {
                list.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(8, 4, 8, 4),
                    Background = dark ? Brush(Colors.White, 0.11) : Brush(Colors.Black, 0.08),
                });
                continue;
            }

            var fg = entry.Danger
                ? (dark ? HexBrush("#FF6961") : HexBrush("#D93025"))
                : (dark ? HexBrush("#F2FFFFFF") : HexBrush("#1C1C1E"));
            var hoverBg = entry.Danger
                ? (dark ? HexBrush("#FF453A", 0.18) : HexBrush("#D93025", 0.11))
                : (dark ? Brush(Colors.White, 0.11) : Brush(Colors.Black, 0.07));

            UIElement content = hasAnyCheck
                ? BuildAlignedMenuLabel(entry.Label ?? "", entry.Checked, fg, entry.Danger)
                : new TextBlock
                {
                    Text = entry.Label ?? "",
                    FontFamily = UiFont,
                    FontSize = 13,
                    Foreground = fg,
                    VerticalAlignment = VerticalAlignment.Center,
                };

            var row = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(12, 7, 16, 7),
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = content,
            };
            row.MouseEnter += (_, _) => row.Background = hoverBg;
            row.MouseLeave += (_, _) => row.Background = System.Windows.Media.Brushes.Transparent;
            var act = entry.OnClick;
            row.MouseLeftButtonDown += (_, e) => e.Handled = true;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                win?.Close();
                if (act != null) System.Windows.Application.Current?.Dispatcher.BeginInvoke(act);
            };
            list.Children.Add(row);
        }

        var slide = new TranslateTransform(0, 4);
        var card = new Border
        {
            MinWidth = 186,
            Margin = new Thickness(12),
            Padding = new Thickness(5),
            CornerRadius = new CornerRadius(12),
            Background = dark ? MakeGlassBrush(WpfColor.FromRgb(30, 31, 38), 0.94) : MakeGlassBrush(WpfColor.FromRgb(252, 252, 254), 0.97),
            BorderBrush = MakeSpecularBorder(dark, 0.9),
            BorderThickness = new Thickness(1),
            RenderTransform = slide,
            Opacity = 0,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 22,
                ShadowDepth = 6,
                Opacity = dark ? 0.36 : 0.18,
            },
            Child = list,
        };
        TextOptions.SetTextRenderingMode(card, TextRenderingMode.ClearType);

        win = new Window
        {
            Title = "DockPad",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            ShowInTaskbar = false,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            Content = card,
        };
        ApplyToolWindowStyle(win);
        bool closing = false;
        void CloseOnce() { if (closing) return; closing = true; try { win.Close(); } catch { } }
        var openedAt = DateTime.UtcNow;
        win.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; CloseOnce(); } };
        win.Deactivated += (_, _) =>
        {
            if (closing) return;
            if ((DateTime.UtcNow - openedAt).TotalMilliseconds < 150) return;
            win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                if (!closing && !win.IsActive) CloseOnce();
            });
        };

        // 先按光标所在显示器 DPI 计算坐标并定位，避免在 (-20000,-20000) 误取主屏 DPI
        var cpPx = System.Windows.Forms.Cursor.Position;
        var (wa, _, dpi) = GetScreenDipAt(cpPx.X, cpPx.Y);
        win.Left = wa.Left + 8;
        win.Top = wa.Top + 8;
        win.Opacity = 0;
        win.Show();
        win.UpdateLayout();

        double cx = cpPx.X / dpi;
        double cy = cpPx.Y / dpi;
        double w = win.ActualWidth;
        double h = win.ActualHeight;

        double x = cx - 10;
        if (x + w > wa.Right - 2) x = cx - w + 10;
        double y = cy - h + 10;
        if (y < wa.Top + 2) y = cy - 6;

        win.Left = Math.Clamp(x, wa.Left + 2, Math.Max(wa.Left + 2, wa.Right - w - 2));
        win.Top = Math.Clamp(y, wa.Top + 2, Math.Max(wa.Top + 2, wa.Bottom - h + 6));
        win.Opacity = 1;
        win.Activate();
        Win32Native.SetForegroundWindow(new WindowInteropHelper(win).Handle);

        var dur = TimeSpan.FromMilliseconds(110);
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        card.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(4, 0, dur) { EasingFunction = ease });
        return win;
    }
}
