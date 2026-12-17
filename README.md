# DockPad

> 给 Windows 补一个 macOS 风格的 Dock，再配一个能装下几百个应用的可搜索启动面板。

DockPad 是一个 Windows 桌面美化 + 启动器工具：底部常驻一条 Dock 栏放常用应用，按快捷键弹出一个可搜索、可分组、可拖拽管理的「全部应用」面板。纯离线运行，不联网、不收集任何数据。

- 平台：Windows 10 / 11（x64）
- 技术栈：**C# (.NET 10 WinForms) + WebView2** + 原生 HTML / CSS / JavaScript（v2.0.0 从 Electron 迁移，体积从 ~260 MB 缩小至 **~2.4 MB**）
- 许可：MIT

---

## v2.1.0 新特性

- **静态 PNG 图标缓存**：图标独立落盘至 `%APPDATA%\dockpad\icons\*.png`，经 WebView2 虚拟域名 `icons.dockpad` 懒加载，不再序列化数 MB 的 Base64 JSON
- **面板隐藏即挂起**：关闭面板时立即调用 `TrySuspendAsync()` 释放渲染内存，90 秒后再销毁窗口
- **原生 Win32 缩略图与防护**：`PrintWindow` 抓取悬停窗口缩略图、全屏游戏防误触、多屏/高 DPI 坐标对齐、导入气泡通知、托盘一键重启
- **效率交互**：支持拼音首字母 + 原名搜索、网格方向键 `↑↓←→` 选图标、右键「打开所在位置」、拖拽分类标签自定义排序（移除硬编码分类顺序）

## v2.0.0 核心变化

- **体积缩小 100 倍**：便携包从 112 MB（解压 ~260 MB）缩减到 **~2.4 MB**（复用系统自带 WebView2 Runtime）
- **零外部进程依赖**：
  - 原生 `WS_EX_TOOLWINDOW` 隔离任务栏（不再需要 PowerShell 补样式）
  - 原生 Win32 `SHELLDLL_DefView` 切换桌面图标（不再依赖 Python）
  - 原生 COM `IShellLinkW` 解析快捷方式、`PrivateExtractIconsW` 提取高分图标、`Process.GetProcesses()` 检测运行态（不再拉起 `tasklist.exe`）
  - 原生 DWM 透明帧，无需独立 C# 黑屏探针进程
- **完全兼容 v1.x 用户数据**：继续读写 `%APPDATA%\dockpad\` 下的全部 JSON 文件，无缝升级
- **交互与 Bug 修复**：搜索框支持一键清空与多级 `Esc` 关闭、面板按需创建（闲置 90 秒自动销毁）、修复导入勾选与竖排拖拽排序等问题

---

## 功能

### Dock 栏

| 功能 | 说明 |
|---|---|
| 常驻 Dock | 放常用应用的图标，单击启动；右键可从 Dock 移除 |
| 横竖自适应 | 贴屏幕底边时横排，贴左右边时自动竖排 |
| 拖动与吸附 | 左侧握把可拖动整条 Dock，靠近屏幕边缘时按设定距离自动吸附 |
| 自动隐藏 | 开启后鼠标离开 Dock 收进屏幕外，移到底边再滑出（延迟可调） |
| 始终置顶 | 可关闭：不置顶时 Dock 会待在其他窗口下面 |
| 任务栏让位 | 系统任务栏设为自动隐藏时，鼠标碰到屏幕底边，Dock 自动上移，避免与任务栏互相遮挡 |
| 悬停提示 | 鼠标悬停图标与快捷按钮弹出统一气泡提示 |
| 快捷按钮 | Dock 右侧四个圆按钮：显示/隐藏桌面图标、此电脑、任务管理器、全部应用 |

### 应用面板

| 功能 | 说明 |
|---|---|
| 即时搜索 | 顶部搜索框实时过滤，带清空按钮，回车直接启动首项 |
| 分类标签 | 新建 / 重命名 / 删除分类；分类可「上锁」或「设置密码」 |
| 排序方式 | 手动排序 / 按最近使用 / 按名称 |
| 拖拽排序 | 直接拖动图标调整顺序，拖动后自动切回手动排序；拖到分类标签只改分类不乱序 |
| 拖入导入 | 从资源管理器拖文件、快捷方式、整个文件夹到 Dock 或面板即可导入；拖文件夹按文件夹名建分类，支持跳过/替换重复项 |
| 拖拽删除 & 批量管理 | 拖动图标到底部垃圾桶移除，或右键进入批量管理多选删除（不动磁盘文件） |

### 外观与设置

- 支持调节 Dock / 面板透明度、图标大小、底色、按钮色、文字色，实时生效并自动计算对比度
- 全局快捷键可自定义（打开面板 / 打开设置 / 扫描添加应用），支持「不绑定」
- 省内存模式（关闭 WebView2 GPU 加速，重启生效）与开机自启

---

## 下载与运行

### 直接用便携版（推荐）

到 **[Releases](https://github.com/HoYuLu/DockPad/releases)** 下载 `DockPad-2.1.0-windows-x64.zip`，解压后双击 `DockPad.exe` 即可运行（需系统已安装 Windows 11/10 自带的 WebView2 Runtime 与 [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)）。

### 从源码构建

```powershell
dotnet build DockPad.csproj -c Release
```

产物位于 `bin/Release/net10.0-windows/`，整个目录约 2.4 MB，可直接分发。

---

## 目录结构

```text
DockPad/
├─ DockPad.csproj       # .NET 10 WinForms + WebView2 项目配置
├─ Program.cs           # 入口与单实例互斥锁 / 命名管道唤醒
├─ DockApp.cs           # 应用主控：4 窗口管理、托盘、全局快捷键、吸附/让位/自动隐藏、IPC 分发
├─ WebWindow.cs         # 无边框 DWM 透明 WebView2 窗口宿主（原生 WS_EX_TOOLWINDOW）
├─ Win32Native.cs       # Win32 / COM 封装（拖拽、桌面图标、.lnk 解析、快捷键、自启）
├─ AppService.cs        # 应用清单缓存、Dock 固定项与路径迁移
├─ LibraryStore.cs      # 应用库（library.json）读写、分组、锁与密码、扫描/导入
├─ IconExtractor.cs     # 原生高分图标提取与磁盘缓存
├─ SettingsStore.cs     # 设置读写、范围校验与原子写盘
├─ preload-wv2.js       # 注入 WebView2 的 window.dockpad 桥接脚本
├─ icon.ico             # 应用图标
└─ renderer/
   ├─ dock.html         # Dock 栏
   ├─ grid.html         # 应用面板
   ├─ settings.html     # 设置窗口
   └─ preview.html      # 悬停提示气泡
```

---

## 用户数据目录

全部配置与数据保存在 `%APPDATA%\dockpad\`（纯 JSON，原子写盘，离线无遥测）：
- `library.json`：应用库与分类
- `settings.json`：外观与行为设置
- `icon-cache.json` / `custom-icons.json`：图标缓存与自定义图标
- `dock-items.json` / `dock-order.json` / `dock-pos.json` / `panel-pos.json`：Dock 与面板状态
- `locked-groups.json` / `group-passwords.json`：分类锁与密码哈希

---

## 许可

[MIT](LICENSE)
