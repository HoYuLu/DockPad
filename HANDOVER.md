# DockPad 维护文档（v2.0.0）

> 版本：2.0.0 ｜ 架构：C# (.NET 10 WinForms) + WebView2 + 原生 HTML/CSS/JS

## 1. 目录结构

- **源码仓库**：`D:\app\DockPad-src\`（git 仓库，推送到 `HoYuLu/DockPad`）
- **开发工程**：`D:\app\DockPad-wv2\`（与仓库保持同步）
- **运行副本**：`D:\app\DockPad\`（编译后的 Release 产物，约 2.38 MB）
- **用户数据**：`%APPDATA%\dockpad\`（与 v1.x 完全兼容，纯 JSON 原子写盘）

## 2. 构建与部署

```powershell
# 编译 Release
dotnet build DockPad.csproj -c Release

# 退出正在运行的 DockPad 后，将产物复制到运行目录
Copy-Item "bin\Release\net10.0-windows\*" "D:\app\DockPad\" -Recurse -Force
```

## 3. 架构要点与防踩坑

1. **托盘图标必须在 `Application.Run()` 建立消息循环后再创建**：`DockApp` 通过 10ms `Timer` 在 UI 消息循环启动后调用 `StartAsync()` -> `MakeTray()`，否则 `await` 续体会落到后台线程导致 `NotifyIcon` 无法注册。
2. **禁止在 DWM 透明 WebView2 窗口上修改 `Form.Opacity`**：WinForms 修改 `Opacity` 会附带 `WS_EX_LAYERED`，与 `DwmExtendFrameIntoClientArea(-1)` 冲突导致窗口不可见。
3. **`WebWindow.InitAsync()` 必须等待 `NavigationCompleted`**：确保 `window.dockpad` 监听器注册完毕后再发送 `grid-opening` / `dock-orient` 等事件。
4. **单实例唤醒**：`Program.cs` 通过 `Mutex` + `NamedPipeClientStream("DockPadWakePipe")` 通知已有实例，并在退出前调用 `AllowSetForegroundWindow(-1)` 允许已有实例将面板提到前台。
5. **前端零侵入复用**：`preload-wv2.js` 通过 `AddScriptToExecuteOnDocumentCreatedAsync` 注入，提供与旧 Electron `preload.js` 相同的 `window.dockpad` API，并兼容 `-webkit-app-region: drag` 与 `postMessageWithAdditionalObjects` 文件拖放。
