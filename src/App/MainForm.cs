using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DctLauncher;

/// <summary>The window. Shows the embedded page and passes its messages to Bridge.</summary>
sealed class MainForm : Form
{
    const string Origin = "https://launcher.local/";
    const string Csp = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self'; font-src 'self'";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly Env _env;
    readonly Bridge _bridge;
    WebView2 _web = NewWeb();

    public MainForm(Env env, string? gamePath, string? sourcesFile, string[] args)
    {
        _env = env;
        _bridge = new Bridge(env, gamePath, sourcesFile, args, this, Send);
        Text = "ModRack Launcher";
        BackColor = Color.FromArgb(0x1b, 0x22, 0x28);
        Icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1280, 860);
        MinimumSize = new Size(480, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_web);
        Load += async (_, _) =>
        {
            try { await Start(); }
            catch (Exception e)
            {
                MessageBox.Show(this, T("The window could not be opened.") + "\n\n" + e.Message, "ModRack Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        };
        FormClosing += (_, e) =>
        {
            if (!_bridge.Busy || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Send(new { ev = "say", text = T("Please wait until this is finished."), bad = false });
        };
    }

    static WebView2 NewWeb() => new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(0x1b, 0x22, 0x28) };

    /// <summary>
    /// After a quick close and reopen, the old browser process may still hold its folder for a moment.
    /// Windows then reports "in use" (or "invalid state"), so try again for a while.
    /// </summary>
    async Task<CoreWebView2Environment> OpenBrowser()
    {
        for (var left = 20; ; left--)
        {
            try
            {
                var browser = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_env.DataDir, "webview"));
                await _web.EnsureCoreWebView2Async(browser);
                return browser;
            }
            catch (COMException e) when (left > 0 && (uint)e.HResult is 0x800700AA or 0x8007139F)
            {
                await Task.Delay(500);
                if (IsDisposed) throw;
                // A control that failed once can't be used again.
                Controls.Remove(_web);
                _web.Dispose();
                Controls.Add(_web = NewWeb());
            }
        }
    }

    async Task Start()
    {
        var browser = await OpenBrowser();
        var core = _web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;

        // The page only ever comes from inside the exe.
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => e.Response = Serve(browser, e.Request.Uri);
        core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin, StringComparison.Ordinal);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.WebMessageReceived += (_, e) =>
        {
            if (!e.Source.StartsWith(Origin, StringComparison.Ordinal)) return;
            var files = e.AdditionalObjects?.OfType<CoreWebView2File>().Select(f => f.Path).ToList() ?? [];
            _ = _bridge.Handle(e.WebMessageAsJson, files);
        };
        core.Navigate(Origin + "index.html");
    }

    static CoreWebView2WebResourceResponse Serve(CoreWebView2Environment browser, string uri)
    {
        var name = uri.StartsWith(Origin, StringComparison.Ordinal) ? uri[Origin.Length..].Split('?', '#')[0] : "";
        var data = typeof(MainForm).Assembly.GetManifestResourceStream("ui/" + name);
        if (data == null) return browser.CreateWebResourceResponse(null, 404, "Not found", "");
        var type = Path.GetExtension(name) switch
        {
            ".html" => "text/html; charset=utf-8", ".css" => "text/css; charset=utf-8", ".js" => "text/javascript; charset=utf-8",
            ".svg" => "image/svg+xml", ".woff2" => "font/woff2", _ => "application/octet-stream",
        };
        return browser.CreateWebResourceResponse(data, 200, "OK", $"Content-Type: {type}\r\nContent-Security-Policy: {Csp}");
    }

    void Send(object message)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Send(message)); return; }
        _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json));
    }
}
