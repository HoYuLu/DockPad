# DockPad

> 给 Windows 补一个 macOS 风格的 Dock，再配一个能装下几百个应用的可搜索启动面板。

DockPad 是一个 Windows 桌面美化 + 启动器工具：底部/侧边常驻一条 Dock 栏放常用应用，按快捷键弹出一个可搜索、可分组、可拖拽管理的「全部应用」面板。纯离线运行，不联网、不收集任何数据。

- 平台：Windows 10 / 11（x64）
- 技术栈：**纯原生 C# (.NET 10 WPF + Win32/COM)**（v3.0.0 彻底移除 WebView2/HTML/JS 渲染层，零浏览器内核开销）
- 许可：MIT

---

## v3.0.0 核心升级

### 1. 纯原生 WPF 重写
- 彻底摆脱 Electron 与 WebView2 运行时依赖，启动更快、原生高 DPI 清晰渲染、无白屏/黑屏与 WebView 进程残留
- 内置现代自绘圆角右键菜单、HSV 实时预览取色器、平滑惯性滚轮与原生窗口缩略图预览
- 完全兼容 v1.x / v2.x 用户数据（`%APPDATA%\dockpad\`），无缝升级

### 2. 美术、自定义渐变与动效体系
- **自定义多色渐变取色器**：Dock 底色与应用面板底色均可在取色器内自由切换「纯色 / 自定义渐变」，支持 2–4 色标自由增删与反转、0°–360° 角度调节、6 套精选渐变模板二次微调，以及按平均亮度自动适配深/浅色控件文字；取消时无损回滚
- **5 套一键外观预设**：极简全透 / 暗夜磨砂 / 浅色玻璃 / 深蓝星夜 / **暮光渐变（蓝紫→暖桃）**，支持透明度滑块实时联动
- **视觉体系深浅色统一**：排序浮层、外观快调、弹窗、多级右键菜单（含子菜单无缝命中桥）与细圆角滚动条全部随面板深浅色动态自适应
- **全透明模式质感升级**：去掉生硬灰黑文字底块，改用柔和文字投影 + 烟熏玻璃控件，全透明下彻底修复鼠标点击穿透
- **丝滑动效体系**：Dock 邻近波浪放大 + 点击弹性反馈 + 胶囊运行指示条（浅色底自动反色）、Dock 自动隐藏与任务栏让位平滑滑入滑出、应用面板对称缩放进退场、设置页开关平滑滑动、网格左右对称居中排版、预览卡片截图圆角裁剪

### 3. 实用效率与稳定性提升
- **纯任务栏启动器模式与固定引导**：支持将 DockPad 固定到 Windows 10/11 任务栏居中图标区，单击任务栏固定图标即可开关应用面板；设置页与托盘菜单支持「隐藏浮动 Dock 栏」，仅保留任务栏图标 / 托盘 / 快捷键唤出面板
- **启动器级搜索**：支持中文全拼（含常见多音字）+ 拼音首字母 + 英文模糊子序列 + 分类名匹配，搜索自动跨未锁定分类全局直达，首项默认高亮回车即开
- **Dock 高频操作**：单击运行中应用智能切前台 / 再次点击最小化（`Shift + 单击` 强制新开），右键新增「启动新窗口」「以管理员身份运行」「打开所在位置」「关闭窗口」；窗口预览卡片支持悬停保持、点击切窗与快捷关闭
- **失效应用闭环治理**：失效图标带醒目橙色 `!` 角标，点击可一键「重新选择路径」或「从库中移除」；排序菜单支持「仅看失效应用」，设置页支持「一键清理失效应用」
- **分类整理与窗口自由度**：应用右键新增「移动到分类 ▸」「复制路径」「以管理员身份运行」；更改路径支持文件浏览器选择；批量管理支持批量移分类 / 固定到 Dock / 删除；面板支持无边框八向自由缩放并记忆尺寸；支持左右竖排自动隐藏与全屏视频/游戏自动撤置顶
- **配置备份**：设置页支持一键导出配置与应用库备份（`.zip`）

---

## 下载与运行

### 方式一：解压即用独立版（推荐，免装任何运行库）

到 **[Releases](https://github.com/HoYuLu/DockPad/releases)** 下载最新版 `DockPad-*-windows-x64-portable.zip`，解压后直接双击 `DockPad.exe` 即可运行，无需预先安装 .NET 运行时。

### 方式二：轻量便携版

若本机已安装 [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)，可下载 `DockPad-*-windows-x64-lite.zip`（极小体积），解压即用。

### 从源码构建

```powershell
# 轻量构建（需本机 .NET 10 Desktop Runtime）
dotnet build DockPad.csproj -c Release

# 独立自包含单文件打包（解压即用）
dotnet publish DockPad.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false
```

---

## 目录结构

```text
DockPad/
├─ DockPad.csproj        # .NET 10 WPF 项目配置
├─ GlobalUsings.cs       # 全局命名空间
├─ Program.cs            # 入口、单实例互斥锁与命名管道唤醒
├─ NativeDockApp.cs      # 应用主控：多窗口调度、托盘、快捷键、吸附/让位/自动隐藏
├─ DockWindow.cs         # 原生 WPF Dock 栏（横竖排、波浪放大、拖拽排序与拖入导入）
├─ GridWindow.cs         # 应用启动面板（全局搜索、分组、拖拽、批量管理、无边框缩放）
├─ SettingsWindow.cs     # 设置窗口（主题预设、外观/行为/快捷键/应用库治理与备份）
├─ PreviewWindow.cs      # 可交互窗口缩略图预览与提示气泡
├─ ColorPickerWindow.cs  # 自绘 HSV 实时预览取色器
├─ UiHelpers.cs          # 玻璃材质、深浅色菜单、全拼搜索与平滑滚轮工具
├─ Win32Native.cs        # Win32 / COM 封装（窗口切换、PrintWindow、.lnk 解析、热键、自启）
├─ AppService.cs         # 应用清单缓存、Dock 固定项与路径迁移
├─ LibraryStore.cs       # 应用库读写、分类锁与密码、目录扫描与导入
├─ IconExtractor.cs      # 高分图标提取与 PNG 磁盘缓存
├─ SettingsStore.cs      # 设置模型、校验与防抖原子写盘
└─ icon.ico              # 应用图标
```

---

## 用户数据目录

全部配置与数据保存在 `%APPDATA%\dockpad\`（纯 JSON，原子写盘，离线无遥测）：
- `library.json`：应用库与分类
- `settings.json`：外观、主题预设与行为设置
- `icons/` 与 `custom-icons.json`：PNG 图标缓存与自定义图标
- `dock-items.json` / `dock-order.json` / `dock-pos.json` / `panel-pos.json`：Dock 与面板位置及尺寸状态
- `locked-groups.json` / `group-passwords.json`：分类锁与密码哈希

---

## 许可

[MIT](LICENSE)
