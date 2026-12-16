using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DctLauncher;

/// <summary>The game folder and the places inside it that matter for mods.</summary>
public sealed record Game(string Root)
{
    public const string SteamAppId = "5458740";
    const string FolderName = "DataCenter Tycoon";

    public string Win64 => Path.Combine(Root, "AITycoon", "Binaries", "Win64");
    public string Ue4ss => Path.Combine(Win64, "ue4ss");
    public string LuaMods => Path.Combine(Ue4ss, "Mods");
    public string ModKit => Path.Combine(LuaMods, "DCTModKit");
    public string ModsTxt => Path.Combine(LuaMods, "mods.txt");
    public string Mods => Path.Combine(Root, "DCTMods");
    public string Log => Path.Combine(Ue4ss, "UE4SS.log");

    /// <summary>The Steam build of the game, from appmanifest_5458740.acf next to "common". "" if Steam has no such file.</summary>
    public string Build
    {
        get
        {
            try
            {
                var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Root));
                var steamApps = Directory.GetParent(Directory.GetParent(root)?.FullName ?? root)?.FullName ?? "";
                var manifest = Path.Combine(steamApps, $"appmanifest_{SteamAppId}.acf");
                var m = File.Exists(manifest) ? Regex.Match(File.ReadAllText(manifest), "\"buildid\"\\s+\"(\\d+)\"") : null;
                return m is { Success: true } ? m.Groups[1].Value : "";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
        }
    }

    public static bool IsGame(string? root) => !string.IsNullOrWhiteSpace(root)
        && File.Exists(Path.Combine(root, "AITycoon", "Binaries", "Win64", "AITycoon-Win64-Shipping.exe"));

    /// <summary>Looks through every Steam library for the game.</summary>
    public static string? Find() => SteamRoots().SelectMany(Libraries).Select(InLibrary).FirstOrDefault(IsGame);

    static IEnumerable<string> SteamRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            candidates.Add(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ?? "");
            candidates.Add(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string ?? "");
        }
        else
        {
            candidates.Add(Environment.GetEnvironmentVariable("STEAM_DIR") ?? "");
            candidates.Add(Environment.GetEnvironmentVariable("STEAM_COMPAT_CLIENT_INSTALL_PATH") ?? "");
            candidates.Add(Path.Combine(home, ".steam", "steam"));
            candidates.Add(Path.Combine(home, ".steam", "root"));
            candidates.Add(Path.Combine(home, ".local", "share", "Steam"));
            candidates.Add(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"));
            if (Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg)
                candidates.Add(Path.Combine(xdg, "Steam"));
        }
        return candidates.Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p)).Select(p => Path.GetFullPath(p!))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    /// <summary>Finds the game's Proton save folder for this Steam library.</summary>
    public static string ProtonSaves(Game game)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(game.Root));
        var steamApps = Directory.GetParent(Directory.GetParent(root)?.FullName ?? root)?.FullName ?? "";
        var users = Path.Combine(steamApps, "compatdata", SteamAppId, "pfx", "drive_c", "users");
        var user = Directory.Exists(Path.Combine(users, "steamuser")) ? "steamuser"
            : Directory.Exists(users) ? Directory.EnumerateDirectories(users).Select(Path.GetFileName).FirstOrDefault() ?? "steamuser"
            : "steamuser";
        return Path.Combine(users, user, "AppData", "Local", "AITycoon", "Saved", "SaveGames");
    }

    public static IEnumerable<string> Libraries(string steamRoot)
    {
        yield return steamRoot;
        var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
            yield return m.Groups[1].Value.Replace(@"\\", @"\");
    }

    public static string InLibrary(string library)
    {
        var apps = Path.Combine(library, "steamapps");
        var manifest = Path.Combine(apps, $"appmanifest_{SteamAppId}.acf");
        var dir = FolderName;
        if (File.Exists(manifest))
        {
            var m = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"");
            if (m.Success) dir = m.Groups[1].Value;
        }
        return Path.Combine(apps, "common", dir);
    }
}
