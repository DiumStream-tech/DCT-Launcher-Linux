using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace DctLauncher;

internal static class ProtonDiagnostics
{
    const string AppId = Game.SteamAppId;
    const string RequiredLaunchOption = "WINEDLLOVERRIDES=\"dwmapi=n,b\" %command%";

    sealed record Check(string Id, string Status, string Title, string Detail, string? Value = null);

    public static object Run(Game game)
    {
        var checks = new List<Check>();
        var steamRoots = FindSteamRoots().ToList();
        var steamRoot = steamRoots.FirstOrDefault(IsSteamRoot);

        checks.Add(steamRoot is not null
            ? new("steam", "ok", "Steam installation", "Steam was found at {0}.", steamRoot)
            : new("steam", "warning", "Steam installation", "Steam could not be located in the standard Linux installation folders."));

        var gameExists = Game.IsGame(game.Root);
        checks.Add(gameExists
            ? new("game", "ok", "Game installation", "The DataCenter Tycoon executable was found.", game.Root)
            : new("game", "error", "Game installation", "The DataCenter Tycoon executable is missing from the selected folder.", game.Root));

        var steamApps = SteamAppsDirectory(game.Root);
        var compatData = steamApps is null ? null : Path.Combine(steamApps, "compatdata", AppId);
        var prefix = compatData is null ? null : Path.Combine(compatData, "pfx");
        if (prefix is not null && Directory.Exists(prefix)
            && File.Exists(Path.Combine(prefix, "system.reg"))
            && Directory.Exists(Path.Combine(prefix, "drive_c", "windows")))
        {
            checks.Add(new("prefix", "ok", "Proton prefix", "The Proton prefix is initialized and contains a Windows environment.", prefix));
        }
        else if (compatData is not null && Directory.Exists(compatData))
        {
            checks.Add(new("prefix", "warning", "Proton prefix", "The compatdata folder exists, but its Proton prefix is not fully initialized. Start the game once from Steam, then run the checks again.", compatData));
        }
        else
        {
            checks.Add(new("prefix", "warning", "Proton prefix", "No Proton prefix was found for this Steam game library. Start DataCenter Tycoon once from Steam with Proton enabled.", compatData ?? ""));
        }

        try
        {
            var ue4ss = Installer.Ue4ssState(game);
            checks.Add(ue4ss.State switch
            {
                "ok" => new("ue4ss", "ok", "UE4SS loader", "UE4SS {0} and its dwmapi loader are installed.", string.IsNullOrWhiteSpace(ue4ss.Version) ? "unknown version" : ue4ss.Version),
                "other" => new("ue4ss", "warning", "UE4SS loader", "A different or incompatible UE4SS installation was detected. Check the launcher repair instructions.", ue4ss.Version),
                _ => new("ue4ss", "error", "UE4SS loader", "UE4SS or the required dwmapi.dll loader is missing from the game folder.", game.Win64)
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            checks.Add(new("ue4ss", "unknown", "UE4SS loader", "UE4SS files could not be checked because the game folder could not be read."));
        }

        try
        {
            var modKit = Installer.ModKitState(game);
            checks.Add(modKit.State == "ok"
                ? new("modkit", "ok", "DCT ModKit", "The DCT ModKit scripts were found. Version: {0}.", string.IsNullOrWhiteSpace(modKit.Version) ? "unknown version" : modKit.Version)
                : new("modkit", "error", "DCT ModKit", "The DCT ModKit is missing or incomplete. Use Repair in the launcher settings.", game.ModKit));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            checks.Add(new("modkit", "unknown", "DCT ModKit", "The DCT ModKit files could not be checked because the game folder could not be read."));
        }

        if (!File.Exists(game.ModsTxt))
        {
            checks.Add(new("modkit-enabled", "info", "ModKit activation", "mods.txt is not present. UE4SS can use the ModKit's default activation configuration."));
        }
        else
        {
            try
            {
                var enabled = File.ReadLines(game.ModsTxt).Any(line =>
                    Regex.IsMatch(line, @"^\s*DCTModKit\s*:\s*1\s*(?:;.*)?$", RegexOptions.IgnoreCase));
                checks.Add(enabled
                    ? new("modkit-enabled", "ok", "ModKit activation", "DCT ModKit is enabled in mods.txt.")
                    : new("modkit-enabled", "warning", "ModKit activation", "DCT ModKit is not enabled in mods.txt. Use Repair in the launcher settings to restore its activation entry."));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                checks.Add(new("modkit-enabled", "unknown", "ModKit activation", "mods.txt could not be read."));
            }
        }

        checks.Add(ReadLaunchOptionCheck(steamRoots));

        var steamRunning = IsSteamRunning();
        checks.Add(steamRunning
            ? new("steam-process", "info", "Steam status", "The Steam client is currently running.")
            : new("steam-process", "info", "Steam status", "The Steam client is not currently running. Launch-option checks use the saved local Steam configuration."));

        var errors = checks.Count(check => check.Status == "error");
        var warnings = checks.Count(check => check.Status is "warning" or "unknown");
        var status = errors > 0 ? "error" : warnings > 0 ? "warning" : "ok";

        return new
        {
            status,
            errors,
            warnings,
            requiredLaunchOption = RequiredLaunchOption,
            checkedAt = DateTimeOffset.UtcNow,
            checks
        };
    }

    static Check ReadLaunchOptionCheck(IEnumerable<string> steamRoots)
    {
        var files = new List<string>();
        foreach (var root in steamRoots)
        {
            var userdata = Path.Combine(root, "userdata");
            if (!Directory.Exists(userdata)) continue;

            try
            {
                foreach (var user in Directory.EnumerateDirectories(userdata))
                {
                    var config = Path.Combine(user, "config", "localconfig.vdf");
                    if (File.Exists(config)) files.Add(config);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        if (files.Count == 0)
            return new("launch-option", "unknown", "Steam launch option", "No local Steam account configuration was found, so the launch option could not be verified.");

        var parsedConfigs = 0;
        var hasGameOptions = false;

        foreach (var file in files.Distinct(StringComparer.Ordinal))
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length > 16 * 1024 * 1024)
                {
                    continue;
                }

                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                var root = new VdfParser(reader.ReadToEnd()).Parse();
                parsedConfigs++;

                var launchOptions = FindLaunchOptions(root, AppId);
                if (launchOptions is null) continue;
                hasGameOptions = true;
                if (HasRequiredLaunchOption(launchOptions))
                    return new("launch-option", "ok", "Steam launch option", "The required DLL override and %command% placeholder were found in Steam's saved launch options.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
            }
        }

        if (parsedConfigs == 0)
            return new("launch-option", "unknown", "Steam launch option", "Steam account configuration files were found, but none could be read reliably.");

        return hasGameOptions
            ? new("launch-option", "warning", "Steam launch option", "Steam has launch options for this game, but the required WINEDLLOVERRIDES setting or %command% placeholder is missing.")
            : new("launch-option", "warning", "Steam launch option", "The required launch option was not found in the saved Steam account configuration.");
    }

    static bool HasRequiredLaunchOption(string options)
    {
        var hasOverride = Regex.IsMatch(options,
            """WINEDLLOVERRIDES\s*=\s*["']?dwmapi=n,b["']?""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return hasOverride && options.Contains("%command%", StringComparison.OrdinalIgnoreCase);
    }

    static string? FindLaunchOptions(Dictionary<string, object?> root, string appId)
    {
        return FindLaunchOptionsIn(root, appId, 0);
    }

    static string? FindLaunchOptionsIn(object? node, string appId, int depth)
    {
        if (depth > 64 || node is not Dictionary<string, object?> values) return null;

        foreach (var pair in values)
        {
            if (pair.Key.Equals("Apps", StringComparison.OrdinalIgnoreCase)
                && pair.Value is Dictionary<string, object?> apps
                && apps.TryGetValue(appId, out var appValue)
                && appValue is Dictionary<string, object?> app
                && app.TryGetValue("LaunchOptions", out var options)
                && options is string text)
            {
                return text;
            }
        }

        foreach (var value in values.Values)
        {
            var found = FindLaunchOptionsIn(value, appId, depth + 1);
            if (found is not null) return found;
        }

        return null;
    }

    static IEnumerable<string> FindSteamRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string>
        {
            Environment.GetEnvironmentVariable("STEAM_DIR") ?? "",
            Environment.GetEnvironmentVariable("STEAM_COMPAT_CLIENT_INSTALL_PATH") ?? "",
            Path.Combine(home, ".steam", "steam"),
            Path.Combine(home, ".steam", "root"),
            Path.Combine(home, ".local", "share", "Steam"),
            Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam")
        };

        if (Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg)
            candidates.Add(Path.Combine(xdg, "Steam"));

        return candidates
            .Where(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            .Select(path => Path.GetFullPath(path))
            .Distinct(StringComparer.Ordinal);
    }

    static bool IsSteamRoot(string path) =>
        Directory.Exists(Path.Combine(path, "steamapps"))
        || Directory.Exists(Path.Combine(path, "userdata"))
        || File.Exists(Path.Combine(path, "steam.sh"));

    static string? SteamAppsDirectory(string gameRoot)
    {
        try
        {
            var common = Directory.GetParent(Path.GetFullPath(gameRoot));
            var steamApps = common?.Parent;
            return steamApps is not null && steamApps.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)
                ? steamApps.FullName
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    static bool IsSteamRunning()
    {
        try
        {
            var processes = Process.GetProcessesByName("steam");
            var running = processes.Length > 0;
            foreach (var process in processes) process.Dispose();
            return running;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    sealed class VdfParser(string source)
    {
        readonly string _source = source;
        int _position;

        public Dictionary<string, object?> Parse()
        {
            var result = ReadObject(false, 0);
            return result;
        }

        Dictionary<string, object?> ReadObject(bool nested, int depth)
        {
            if (depth > 128) throw new InvalidDataException("The Steam configuration is nested too deeply.");
            var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

            while (true)
            {
                var key = NextToken();
                if (key is null)
                {
                    if (nested) throw new InvalidDataException("The Steam configuration has an incomplete object.");
                    return result;
                }

                if (key == "}")
                {
                    if (!nested) throw new InvalidDataException("The Steam configuration has an unexpected closing brace.");
                    return result;
                }

                if (key == "{") throw new InvalidDataException("The Steam configuration has an unexpected opening brace.");

                var value = NextToken() ?? throw new InvalidDataException("The Steam configuration has an incomplete key/value pair.");
                if (value == "{") result[key] = ReadObject(true, depth + 1);
                else if (value is "}") throw new InvalidDataException("The Steam configuration has an incomplete key/value pair.");
                else result[key] = value;
            }
        }

        string? NextToken()
        {
            SkipWhitespaceAndComments();
            if (_position >= _source.Length) return null;

            var current = _source[_position++];
            if (current is '{' or '}') return current.ToString();

            if (current == '"')
            {
                var value = new StringBuilder();
                while (_position < _source.Length)
                {
                    current = _source[_position++];
                    if (current == '"') return value.ToString();
                    if (current == '\\' && _position < _source.Length)
                    {
                        var escaped = _source[_position++];
                        value.Append(escaped switch
                        {
                            'n' => '\n',
                            'r' => '\r',
                            't' => '\t',
                            _ => escaped
                        });
                    }
                    else value.Append(current);
                }
                throw new InvalidDataException("The Steam configuration contains an unterminated string.");
            }

            var start = _position - 1;
            while (_position < _source.Length && !char.IsWhiteSpace(_source[_position])
                && _source[_position] is not '{' and not '}') _position++;
            return _source[start.._position];
        }

        void SkipWhitespaceAndComments()
        {
            while (_position < _source.Length)
            {
                if (char.IsWhiteSpace(_source[_position]) || _source[_position] == '\uFEFF')
                {
                    _position++;
                    continue;
                }

                if (_position + 1 < _source.Length && _source[_position] == '/' && _source[_position + 1] == '/')
                {
                    _position += 2;
                    while (_position < _source.Length && _source[_position] is not '\r' and not '\n') _position++;
                    continue;
                }

                break;
            }
        }
    }
}
