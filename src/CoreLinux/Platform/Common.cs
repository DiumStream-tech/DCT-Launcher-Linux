using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DctLauncher;

public sealed class UserError(string message) : Exception(message);

public sealed class Env
{
    public required string DataDir { get; init; }
    public required string DocumentsDir { get; init; }
    public required string SavesDir { get; set; }
    public Func<bool> IsGameRunning { get; init; } =
        () => ProcessProbe.Count("AITycoon-Win64-Shipping") > 0;
    public Func<string, int> McpRunningIn { get; init; } = folder => ProcessProbe.Count("dctmk_mcp", folder);

    public string BackupsDir => Path.Combine(DocumentsDir, "Backups");
    public string RemovedDir => Path.Combine(DocumentsDir, "Removed mods");
    public string ResetsDir => Path.Combine(DocumentsDir, "Before reset");

    public static Env Default()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg
            ? xdg : Path.Combine(home, ".local", "share");
        var documents = UserDocuments(home);
        var game = Game.Find();
        var saves = game != null ? Game.ProtonSaves(new Game(game))
            : Path.Combine(local, "AITycoon", "Saved", "SaveGames");
        return new Env
        {
            DataDir = Renamed(local),
            DocumentsDir = Renamed(documents),
            SavesDir = saves,
        };
    }

    static string UserDocuments(string home)
    {
        var config = Path.Combine(home, ".config", "user-dirs.dirs");
        if (File.Exists(config))
        {
            var line = File.ReadLines(config).FirstOrDefault(x => x.StartsWith("XDG_DOCUMENTS_DIR=", StringComparison.Ordinal));
            if (line != null)
            {
                var value = line[(line.IndexOf('=') + 1)..].Trim().Trim('"').Replace("$HOME", home, StringComparison.Ordinal);
                if (Path.IsPathRooted(value)) return value;
            }
        }
        return Path.Combine(home, "Documents");
    }
    public static string Renamed(string parent)
    {
        string now = Path.Combine(parent, Name), old = Path.Combine(parent, OldName);
        if (Directory.Exists(now) || !Directory.Exists(old)) return now;
        try { Directory.Move(old, now); return now; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return old; }
    }
    public const string Name = "ModRack Launcher", OldName = "DCT Launcher";

    public void RequireGameClosed()
    {
        if (IsGameRunning()) throw new UserError(T("Close DataCenter Tycoon first. Nothing was changed."));
    }

    public void RequireModKitFree(Game g)
    {
        RequireGameClosed();
        if (McpRunningIn(g.Win64) > 0)
            throw new UserError(T("An AI assistant is using the DCT ModKit, so its folder can't be changed. Close the assistant or turn off its dctmk server, then try again. Nothing was changed."));
    }
}

static class ProcessProbe
{
    public static int Count(string name, string? withinFolder = null)
    {
        if (!Directory.Exists("/proc")) return 0;
        var found = 0;
        foreach (var directory in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(directory), out _)) continue;
            try
            {
                var command = File.ReadAllText(Path.Combine(directory, "cmdline")).Replace('\0', ' ');
                var executable = new FileInfo(Path.Combine(directory, "exe")).ResolveLinkTarget(true)?.FullName ?? "";
                if (!command.Contains(name, StringComparison.OrdinalIgnoreCase)
                    && !executable.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
                if (withinFolder != null)
                {
                    var cwd = new DirectoryInfo(Path.Combine(directory, "cwd")).ResolveLinkTarget(true)?.FullName ?? "";
                    if (!IsWithin(cwd, withinFolder)
                        && !command.Contains(Path.GetFullPath(withinFolder), StringComparison.Ordinal)) continue;
                }
                found++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        }
        return found;
    }

    static bool IsWithin(string path, string folder)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        return full.Equals(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal)
            || full.StartsWith(root, StringComparison.Ordinal);
    }
}

public static class Util
{
    public static readonly UTF8Encoding Utf8 = new(false);

    public static readonly JsonDocumentOptions Lax = new()
    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss");

    public static string Sha256(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    public static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, Utf8);
        File.Move(tmp, path, true);
    }

    public static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var d in Directory.EnumerateDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dst, Path.GetRelativePath(src, d)));
        foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(dst, Path.GetRelativePath(src, f)), true);
    }

    public static string UniqueDir(string parent, string name)
    {
        var path = Path.Combine(parent, name);
        for (var i = 2; Directory.Exists(path) || File.Exists(path); i++) path = Path.Combine(parent, $"{name}-{i}");
        return path;
    }

    public static void SwapDir(string newDir, string target)
    {
        var old = UniqueDir(Path.GetDirectoryName(target)!, "_old-" + Path.GetFileName(target));
        var had = Directory.Exists(target);
        if (had) Directory.Move(target, old);
        try { Directory.Move(newDir, target); }
        catch { if (had) Directory.Move(old, target); throw; }
        if (had) Directory.Delete(old, true);
    }

    public static int CompareVersions(string? a, string? b)
    {
        static int[] Parts(string? v) => (v ?? "").TrimStart('v').Split('.', '-', '+')
            .Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        var (x, y) = (Parts(a), Parts(b));
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (c != 0) return c;
        }
        return 0;
    }

    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;
}
