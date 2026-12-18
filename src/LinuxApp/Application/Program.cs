using System.Drawing;
using System.Text.Json;
using Photino.NET;

namespace DctLauncher;

static class Program
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [STAThread]
    static void Main(string[] args)
    {
        LauncherDiagnostics.Initialize();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LauncherDiagnostics.Log("unhandled-exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LauncherDiagnostics.Log("unobserved-task-exception", e.Exception);
            e.SetObserved();
        };
        LinuxDesktopIntegration.Initialize(AppContext.BaseDirectory);
        string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var data = Arg("--data");
        var env = data == null ? Env.Default() : new Env
        {
            DataDir = Path.Combine(data, "data"),
            DocumentsDir = Path.Combine(data, "documents"),
            SavesDir = Path.Combine(data, "saves"),
        };

        Directory.CreateDirectory(env.DataDir);
        LauncherDiagnostics.SetPrivateDirectory(env.DataDir);
        Lang.Load(env);
        using var mutex = new Mutex(true, data == null ? "DCT-Launcher" : "DCT-Launcher-test", out var first);
        if (!first)
        {
            Console.Error.WriteLine(T("ModRack Launcher is already open."));
            return;
        }

        var uiPath = Path.Combine(AppContext.BaseDirectory, "ui");
        using var server = new StaticFileServer(uiPath);
        server.Start();

        var iconPath = Path.Combine(AppContext.BaseDirectory, "modrack-launcher.png");
        var window = new PhotinoWindow()
            .SetIconFile(iconPath)
            .SetTitle("ModRack Launcher")
            .SetUseOsDefaultSize(false)
            .SetSize(new Size(1280, 860))
            .SetUseOsDefaultLocation(false)
            .Center()
            .SetResizable(true)
            .SetContextMenuEnabled(false)
            .SetDevToolsEnabled(false);

        var platform = new LinuxPlatformService();
        var bridge = new Bridge(env, Arg("--game"), Arg("--sources"), args, platform,
            message => window.SendWebMessage(JsonSerializer.Serialize(message, Json)));

        window.RegisterWebMessageReceivedHandler((sender, message) => { _ = bridge.Handle(message, []); });
        window.Load(server.BaseUrl + "index.html");
        window.WaitForClose();
    }
}
