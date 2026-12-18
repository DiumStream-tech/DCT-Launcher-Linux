using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DctLauncher;

/// <summary>
/// Registers a per-user desktop entry so Wayland compositors can match the
/// window's application ID with its launcher icon. No administrator access
/// or system-wide files are required.
/// </summary>
internal static partial class LinuxDesktopIntegration
{
    private const string ApplicationId = "modrack-launcher";

    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_set_prgname", StringMarshalling = StringMarshalling.Utf8)]
    private static partial void SetProgramName(string name);

    public static void Initialize(string applicationDirectory)
    {
        // GTK/GDK uses the GLib program name as the Wayland application ID.
        // It must be set before the first PhotinoWindow initializes GTK.
        try
        {
            SetProgramName(ApplicationId);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Console.Error.WriteLine($"Desktop application ID could not be set: {ex.Message}");
        }

        try
        {
            RegisterCurrentApplication(applicationDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Icon registration is best-effort. The launcher must still run
            // when a locked-down or unusual desktop does not permit registration.
            Console.Error.WriteLine($"Desktop icon registration was skipped: {ex.Message}");
        }
    }

    private static void RegisterCurrentApplication(string applicationDirectory)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home)) return;

        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(dataHome) || !Path.IsPathRooted(dataHome))
            dataHome = Path.Combine(home, ".local", "share");

        var appIcon = Path.Combine(applicationDirectory, "modrack-launcher.png");
        if (!File.Exists(appIcon))
        {
            Console.Error.WriteLine($"Linux application icon is missing: {appIcon}");
            return;
        }

        var executable = ResolveExecutable(applicationDirectory);
        if (executable is null) return;

        var iconChanged = false;
        foreach (var size in new[] { "48x48", "128x128", "256x256" })
        {
            var source = Path.Combine(applicationDirectory, "icons", "hicolor", size, "apps", "modrack-launcher.png");
            if (!File.Exists(source)) continue;

            var destination = Path.Combine(dataHome, "icons", "hicolor", size, "apps", "modrack-launcher.png");
            iconChanged |= CopyIfChanged(source, destination);
        }

        // The Icon name resolves through the standard hicolor theme installed
        // above. The desktop file's basename must equal ApplicationId.
        var applicationsDirectory = Path.Combine(dataHome, "applications");
        Directory.CreateDirectory(applicationsDirectory);
        var desktopPath = Path.Combine(applicationsDirectory, ApplicationId + ".desktop");
        var desktopContents = BuildDesktopEntry(executable);
        var desktopChanged = WriteIfChanged(desktopPath, desktopContents);

        if (iconChanged || desktopChanged)
            RefreshDesktopDatabase();
    }

    private static string? ResolveExecutable(string applicationDirectory)
    {
        var bundledExecutable = Path.Combine(applicationDirectory, "ModRack-Launcher");
        if (File.Exists(bundledExecutable)) return Path.GetFullPath(bundledExecutable);

        var processPath = Environment.ProcessPath;
        return string.IsNullOrWhiteSpace(processPath) ? null : Path.GetFullPath(processPath);
    }

    private static string BuildDesktopEntry(string executable)
    {
        var exec = EscapeExecArgument(executable);
        return string.Join("\n", new[]
        {
            "[Desktop Entry]",
            "Version=1.0",
            "Type=Application",
            "Name=ModRack Launcher",
            "Comment=Manage DataCenter Tycoon mods",
            $"Exec={exec}",
            $"TryExec={exec}",
            $"Path={Path.GetDirectoryName(executable)}",
            "Icon=modrack-launcher",
            "Terminal=false",
            "Categories=Game;Utility;",
            "StartupNotify=true",
            $"StartupWMClass={ApplicationId}",
            string.Empty,
        });
    }

    private static string EscapeExecArgument(string value)
    {
        var escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }

    private static bool CopyIfChanged(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination) && File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(destination)))
            return false;

        File.Copy(source, destination, overwrite: true);
        return true;
    }

    private static bool WriteIfChanged(string destination, string contents)
    {
        if (File.Exists(destination) && File.ReadAllText(destination, Encoding.UTF8) == contents)
            return false;

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + ".tmp";
        File.WriteAllText(temporary, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporary, destination, overwrite: true);
        return true;
    }

    private static void RefreshDesktopDatabase()
    {
        // KDE caches desktop entries. Refresh it when available; other desktops
        // watch XDG application directories themselves.
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? string.Empty;
        if (!desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase)) return;

        foreach (var command in new[] { "kbuildsycoca6", "kbuildsycoca5" })
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = command,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                startInfo.ArgumentList.Add("--noincremental");
                using var process = Process.Start(startInfo);
                if (process is null) continue;
                process.WaitForExit(4000);
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                return;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Try the next KDE generation or continue without a cache refresh.
            }
        }
    }
}
