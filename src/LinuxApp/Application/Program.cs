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
        LinuxDesktopIntegration.Initialize(AppContext.BaseDirectory);
        string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var data = Arg("--data");
        var env = data == null ? Env.Default() : new Env
        {
            DataDir = Path.Combine(data, "data"),
            DocumentsDir = Path.Combine(data, "documents"),
            SavesDir = Path.Combine(data, "saves"),
        };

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

        window.RegisterWebMessageReceivedHandler((sender, message) =>
        {
            if (message == "launcher:ready")
            {
                _ = FinishStartup(window, server, bridge);
                return;
            }
            _ = bridge.Handle(message, []);
        });
        window.Load(server.BaseUrl + "loading.html");
        window.WaitForClose();
    }

    static async Task FinishStartup(PhotinoWindow window, StaticFileServer server, Bridge bridge)
    {
        var minimumDisplay = Task.Delay(TimeSpan.FromSeconds(10));
        var updateCheck = bridge.CheckStartupUpdates();
        try
        {
            await Task.WhenAll(minimumDisplay, updateCheck);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Startup update check failed: {e.Message}");
            await minimumDisplay;
        }

        window.Load(server.BaseUrl + "index.html");
    }
}
