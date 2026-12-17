using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DockPad;

internal sealed class WebWindow : Form
{
    public readonly WebView2 WebView = new();
    private readonly bool _noActivate;
    private readonly bool _clickThrough;
    private readonly TaskCompletionSource _readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Ready => _readyTcs.Task;
    public bool IsReady { get; private set; }
    public Func<WebWindow, string, JsonArray, IReadOnlyList<object>, Task<object?>>? OnInvoke;
    public Action<WebWindow, string, JsonArray>? OnSend;
    public Action<int>? OnHotkey;

    public WebWindow(string title, int x, int y, int width, int height, bool topMost, bool noActivate = false, bool clickThrough = false)
    {
        _noActivate = noActivate;
        _clickThrough = clickThrough;

        Text = title;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(x, y, width, height);
        TopMost = topMost;
        BackColor = Color.Black;
        DoubleBuffered = true;

        WebView.Dock = DockStyle.Fill;
        WebView.DefaultBackgroundColor = Color.Transparent;
        Controls.Add(WebView);
    }

    protected override bool ShowWithoutActivation => _noActivate;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32Native.WS_EX_TOOLWINDOW;
            if (_noActivate) cp.ExStyle |= Win32Native.WS_EX_NOACTIVATE;
            if (_clickThrough) cp.ExStyle |= Win32Native.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win32Native.EnableTransparentFrame(Handle);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.FromArgb(0, 0, 0, 0));
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32Native.WM_HOTKEY)
        {
            OnHotkey?.Invoke(m.WParam.ToInt32());
            return;
        }
        base.WndProc(ref m);
    }

    public async Task InitAsync(CoreWebView2Environment env, string rendererDir, string htmlFile, string preloadScript)
    {
        await WebView.EnsureCoreWebView2Async(env);
        var core = WebView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;

        Directory.CreateDirectory(IconExtractor.IconsDir);
        core.SetVirtualHostNameToFolderMapping("app.dockpad", rendererDir, CoreWebView2HostResourceAccessKind.Allow);
        core.SetVirtualHostNameToFolderMapping("icons.dockpad", IconExtractor.IconsDir, CoreWebView2HostResourceAccessKind.Allow);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(preloadScript);

        core.WebMessageReceived += async (_, args) =>
        {
            try
            {
                var node = JsonNode.Parse(args.WebMessageAsJson) as JsonObject;
                if (node == null) return;
                var type = node["type"]?.ToString();
                var channel = node["channel"]?.ToString() ?? "";
                var arr = node["args"] as JsonArray ?? new JsonArray();

                if (type == "send")
                {
                    if (channel == "_start-drag")
                    {
                        Win32Native.BeginWindowDrag(Handle);
                        return;
                    }
                    OnSend?.Invoke(this, channel, arr);
                }
                else if (type == "invoke")
                {
                    long id = node["id"]?.GetValue<long>() ?? 0;
                    try
                    {
                        object? res = OnInvoke != null
                            ? await OnInvoke(this, channel, arr, args.AdditionalObjects)
                            : null;
                        PostJson(new { type = "reply", id, result = res });
                    }
                    catch (Exception ex)
                    {
                        PostJson(new { type = "reply", id, error = ex.Message });
                    }
                }
            }
            catch { }
        };

        core.NavigationCompleted += (_, _) =>
        {
            IsReady = true;
            _readyTcs.TrySetResult();
        };
        core.Navigate($"https://app.dockpad/{htmlFile}");
        await Task.WhenAny(_readyTcs.Task, Task.Delay(5000));
    }

    public void SendEvent(string channel, object? payload = null)
    {
        if (IsDisposed || !IsReady || WebView.CoreWebView2 == null) return;
        PostJson(new { type = "event", channel, payload });
    }

    private void PostJson(object obj)
    {
        if (IsDisposed || WebView.CoreWebView2 == null) return;
        try
        {
            var json = JsonSerializer.Serialize(obj);
            WebView.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch { }
    }

    public async Task<string?> EvalAsync(string js)
    {
        if (IsDisposed || WebView.CoreWebView2 == null) return null;
        return await WebView.CoreWebView2.ExecuteScriptAsync(js);
    }

    public async Task SuspendAsync()
    {
        if (IsDisposed || WebView.CoreWebView2 == null) return;
        try { await WebView.CoreWebView2.TrySuspendAsync(); } catch { }
    }

    public void MoveTop()
    {
        if (IsDisposed) return;
        Win32Native.SetWindowPos(Handle, TopMost ? Win32Native.HWND_TOPMOST : Win32Native.HWND_TOP, 0, 0, 0, 0,
            Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
    }
}
