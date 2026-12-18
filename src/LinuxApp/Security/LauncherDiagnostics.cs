using System.Security.Cryptography;
using System.Text;

namespace DctLauncher;

/// <summary>Linux-only security primitives and private diagnostics.</summary>
internal static class LauncherDiagnostics
{
    static readonly object Gate = new();
    static string StateDirectory
    {
        get
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var state = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            return Path.Combine(string.IsNullOrWhiteSpace(state) ? Path.Combine(home, ".local", "state") : state,
                "ModRack Launcher");
        }
    }

    public static void Initialize()
    {
        Directory.CreateDirectory(StateDirectory);
        SetPrivateDirectory(StateDirectory);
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

    public static string CreatePrivateTempDirectory(string parent, string prefix)
    {
        Directory.CreateDirectory(parent);
        var path = Path.Combine(parent, prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        SetPrivateDirectory(path);
        return path;
    }

    public static void Log(string category, Exception? error = null, string? detail = null)
    {
        try
        {
            Initialize();
            var line = $"{DateTimeOffset.UtcNow:O} [{category}] {detail ?? error?.Message ?? "event"}";
            if (error != null) line += Environment.NewLine + error;
            lock (Gate)
            {
                var file = Path.Combine(StateDirectory, "launcher.log");
                File.AppendAllText(file, line + Environment.NewLine, new UTF8Encoding(false));
                SetPrivateFile(file);
                var info = new FileInfo(file);
                if (info.Length > 2 * 1024 * 1024)
                {
                    var old = file + ".1";
                    File.Move(file, old, true);
                    SetPrivateFile(old);
                }
            }
        }
        catch { /* Diagnostics must never crash the launcher. */ }
    }

    public static bool IsPathInside(string root, string candidate)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var fullCandidate = Path.GetFullPath(candidate);
        return fullCandidate.Equals(fullRoot, StringComparison.Ordinal)
            || fullCandidate.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    public static bool HasSymlinkInPath(string root, string candidate)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var fullCandidate = Path.GetFullPath(candidate);
        if (!IsPathInside(fullRoot, fullCandidate)) return true;
        try { if ((File.GetAttributes(fullRoot) & FileAttributes.ReparsePoint) != 0) return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        var relative = Path.GetRelativePath(fullRoot, fullCandidate);
        var current = fullRoot;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (!File.Exists(current) && !Directory.Exists(current)) continue;
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        }
        return false;
    }

    public static bool FixedTimeSha256Equals(string file, string expectedHex)
    {
        if (expectedHex.Length != 64 || !expectedHex.All(Uri.IsHexDigit)) return false;
        var expected = Convert.FromHexString(expectedHex);
        using var stream = File.OpenRead(file);
        var actual = SHA256.HashData(stream);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
