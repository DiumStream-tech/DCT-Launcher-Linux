using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace DctLauncher;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // For testing: --game <folder> and --data <folder> keep everything away from the real game and saves.
        // --sources <file> uses a local sources.json instead of the published list.
        string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var data = Arg("--data");
        var env = data == null ? Env.Default() : new Env
        {
            DataDir = Path.Combine(data, "data"), DocumentsDir = Path.Combine(data, "documents"), SavesDir = Path.Combine(data, "saves"),
        };

        Lang.Load(env);
        if (Updater.Handle(args)) return;

        using var mutex = new Mutex(true, data == null ? "DCT-Launcher" : "DCT-Launcher-test", out var first);
        // Initialize must come first: SetColorMode can create a window, and Initialize fails after that.
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.Dark);
        if (!first)
        {
            MessageBox.Show(T("ModRack Launcher is already open."), "ModRack Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageBox.Show(T("ModRack Launcher needs the Microsoft Edge WebView2 Runtime, which is missing on this PC.") + "\n\n" + T("Open Microsoft's download page?"),
                    "ModRack Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true });
            return;
        }
        Application.Run(new MainForm(env, Arg("--game"), Arg("--sources"), args));
    }
}
