using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DctLauncher;

/// <summary>An error whose message is written for the player and shown as is.</summary>
public sealed class UserError(string message) : Exception(message);

/// <summary>All folders the launcher uses. Tests point them at a temporary folder.</summary>
public sealed class Env
{
    public required string DataDir { get; init; }      // settings and cache
    public required string DocumentsDir { get; init; } // backups, removed mods, packed mods
    public required string SavesDir { get; set; }
    public Func<bool> IsGameRunning { get; init; } =
        () => ProcessProbe.Count("AITycoon-Win64-Shipping") > 0;
    /// <summary>
    /// How many dctmk_mcp processes run from inside a folder. An AI assistant starts it from the ModKit folder (ModKit 0.6.0),
    /// and the launcher must not replace the folder while that process is using it.
    /// </summary>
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
    /// <summary>
    /// The folder "ModRack Launcher" in parent. Up to 0.10 it was called "DCT Launcher": that folder is renamed once.
    /// If that fails (a file is open), the old folder is used, so nothing gets lost.
    /// </summary>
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

    /// <summary>Before the ModKit folder is replaced, moved or deleted while its MCP process is running.</summary>
    public void RequireModKitFree(Game g)
    {
        RequireGameClosed();
        if (McpRunningIn(g.Win64) > 0)
            throw new UserError(T("An AI assistant is using the DCT ModKit, so its folder can't be changed. Close the assistant or turn off its dctmk server, then try again. Nothing was changed."));
    }
}

/// <summary>Finds Windows game processes running through Proton/Wine by inspecting Linux /proc.</summary>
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

    // The ModKit accepts // comments and trailing commas, so the launcher does too.
    public static readonly JsonDocumentOptions Lax = new()
    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss");

    public static string Sha256(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>Replaces a text file in one step, so a crash never leaves half a file.</summary>
    public static void WriteText(string path, string text)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                SetPrivateFile(tmp);
                using var writer = new StreamWriter(stream, Utf8);
                writer.Write(text);
            }
            SetPrivateFile(tmp);
            File.Move(tmp, path, true);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } }
    }

    public static void SetPrivateDirectory(string path)
    {
        if (!OperatingSystem.IsLinux()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
    }

    public static void SetPrivateFile(string path)
    {
        if (!OperatingSystem.IsLinux()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
    }

    public static bool Sha256Matches(string file, string expectedHex)
    {
        if (expectedHex.Length != 64 || !expectedHex.All(Uri.IsHexDigit)) return false;
        var expected = Convert.FromHexString(expectedHex);
        using var stream = File.OpenRead(file);
        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), expected);
    }

    public static void CopyDir(string src, string dst)
    {
        var sourceRoot = Path.GetFullPath(src);
        Directory.CreateDirectory(dst);
        var pending = new Stack<(string Source, string Destination)>();
        pending.Push((sourceRoot, Path.GetFullPath(dst)));
        while (pending.TryPop(out var current))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(current.Source))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new UserError(T("A backup contains a symbolic link. It was not copied for safety."));
                var target = Path.Combine(current.Destination, Path.GetFileName(entry));
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    Directory.CreateDirectory(target);
                    pending.Push((entry, target));
                }
                else
                {
                    File.Copy(entry, target, true);
                }
            }
        }
    }

    public static string UniqueDir(string parent, string name)
    {
        var path = Path.Combine(parent, name);
        for (var i = 2; Directory.Exists(path) || File.Exists(path); i++) path = Path.Combine(parent, $"{name}-{i}");
        return path;
    }

    /// <summary>Puts newDir in place of target. If that fails, the old folder is put back.</summary>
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
