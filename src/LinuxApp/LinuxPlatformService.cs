using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace DctLauncher;

/// <summary>Linux desktop integration for Bazzite, Fedora and other desktop Linux distributions.</summary>
sealed class LinuxPlatformService : IPlatformService
{
    public string ProductVersion => Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.1";

    public bool CanSelfUpdate
    {
        get
        {
            try
            {
                var executable = Environment.ProcessPath;
                var install = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
                if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable) ||
                    !Path.GetFullPath(executable).StartsWith(install + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    return false;
                return Path.GetFileName(executable).Equals("ModRack-Launcher", StringComparison.Ordinal);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }
    }

    public string? PickFolder(string title, string? initialDirectory)
    {
        var initial = Directory.Exists(initialDirectory) ? initialDirectory! : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var zenity = TryDialog("zenity", ["--file-selection", "--directory", "--title", title, "--filename", initial.TrimEnd('/') + "/"]);
        if (zenity.Found) return zenity.Value;
        var kdialog = TryDialog("kdialog", ["--getexistingdirectory", initial, "--title", title]);
        if (kdialog.Found) return kdialog.Value;
        throw new UserError("Install zenity or kdialog to choose a folder (Bazzite: use your desktop's package manager or install the matching dialog package).");
    }

    public string? PickZip(string title)
    {
        var zenity = TryDialog("zenity", ["--file-selection", "--title", title, "--file-filter=ZIP files | *.zip"]);
        if (zenity.Found) return zenity.Value;
        var initial = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var kdialog = TryDialog("kdialog", ["--getopenfilename", initial, "*.zip", "--title", title]);
        if (kdialog.Found) return kdialog.Value;
        throw new UserError("Install zenity or kdialog to choose a ZIP file.");
    }

    static (bool Found, string? Value) TryDialog(string executable, string[] arguments)
    {
        try
        {
            using var process = new Process { StartInfo = new ProcessStartInfo(executable) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true } };
            foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
            if (!process.Start()) return (true, null);
            var value = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return (true, process.ExitCode == 0 && value.Length > 0 ? value : null);
        }
        catch (System.ComponentModel.Win32Exception) { return (false, null); }
    }

    public void SetClipboard(string text)
    {
        foreach (var (command, args) in new[]
        {
            ("wl-copy", Array.Empty<string>()),
            ("xclip", new[] { "-selection", "clipboard" }),
            ("xsel", new[] { "--clipboard", "--input" })
        })
        {
            try
            {
                using var process = new Process { StartInfo = new ProcessStartInfo(command) { RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true } };
                foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
                if (!process.Start()) continue;
                process.StandardInput.Write(text);
                process.StandardInput.Close();
                if (!process.WaitForExit(3000)) { process.Kill(true); continue; }
                if (process.ExitCode == 0) return;
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
        throw new UserError("No clipboard utility was found. Install wl-clipboard (Wayland), xclip or xsel (X11).");
    }

    public void Open(string target)
    {
        if (target.Equals("https://github.com/ModworksDCT/DCT-Launcher/releases", StringComparison.OrdinalIgnoreCase))
            target = "https://github.com/DiumStream-tech/DCT-Launcher-Linux/releases";
        try
        {
            var start = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            start.ArgumentList.Add(target);
            Process.Start(start)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            var start = new ProcessStartInfo("gio") { UseShellExecute = false };
            start.ArgumentList.Add("open");
            start.ArgumentList.Add(target);
            Process.Start(start)?.Dispose();
        }
    }

    public void Exit() => Environment.Exit(0);

    public void StartUpdate(string downloadedFile, string[] args)
    {
        if (!CanSelfUpdate) throw new UserError("This launcher is running from a location that cannot be updated automatically. Move it to a writable folder in your home directory and try again.");
        if (!File.Exists(downloadedFile)) throw new UserError("The downloaded Linux update could not be found.");

        var installDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        var executableName = Path.GetFileName(Environment.ProcessPath!);
        if (!executableName.Equals("ModRack-Launcher", StringComparison.Ordinal))
            throw new UserError("Automatic update is available only for the published ModRack-Launcher executable.");

        var parent = Directory.GetParent(installDir)?.FullName
            ?? throw new UserError("The launcher installation folder has no parent directory.");
        var writeProbe = Path.Combine(parent, ".modrack-update-write-test-" + Guid.NewGuid().ToString("N"));
        try { using (File.Create(writeProbe)) { } File.Delete(writeProbe); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { throw new UserError("The launcher folder is read-only. Move it to a writable folder in your home directory before updating."); }
        var token = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(parent, ".modrack-update-" + token);
        var backup = Path.Combine(parent, ".modrack-backup-" + token);
        var script = Path.Combine(parent, ".modrack-update-" + token + ".sh");
        Directory.CreateDirectory(stage);

        try
        {
            ValidateArchive(downloadedFile);
            RunChecked("tar", ["-xzf", downloadedFile, "-C", stage, "--no-same-owner", "--no-same-permissions"]);
            var stagedExe = Path.Combine(stage, executableName);
            if (!File.Exists(stagedExe)) throw new UserError("The Linux update archive does not contain ModRack-Launcher.");
            SetExecutable(stagedExe);

            var restartArgs = args.Where(a => a != "--updated").Prepend("--updated").ToArray();
            File.WriteAllText(script, BuildUpdateScript(Environment.ProcessId, installDir, stage, backup, executableName, restartArgs), new UTF8Encoding(false));
            SetExecutable(script);
            var start = new ProcessStartInfo("nohup") { UseShellExecute = false, WorkingDirectory = parent };
            start.ArgumentList.Add("/bin/bash");
            start.ArgumentList.Add(script);
            using var updater = Process.Start(start) ?? throw new UserError("Could not start the Linux update helper.");
        }
        catch
        {
            TryDeleteDirectory(stage);
            TryDeleteFile(script);
            throw;
        }
    }

    static void SetExecutable(string path)
    {
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    static void ValidateArchive(string archive)
    {
        var verbose = RunChecked("tar", ["-tvzf", archive]);
        if (verbose.Split('\n', StringSplitOptions.RemoveEmptyEntries).Any(line => line.Length > 0 && (line[0] == 'l' || line[0] == 'h')))
            throw new UserError("The Linux update archive contains a link entry. Nothing was changed.");
        var listing = RunChecked("tar", ["-tzf", archive]);
        var entries = listing.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length == 0) throw new UserError("The Linux update archive is empty.");
        foreach (var entry in entries)
        {
            var normalized = entry.Replace('\\', '/');
            if (normalized.StartsWith('/') || normalized.Split('/').Any(part => part == "..") || normalized.Contains('\0'))
                throw new UserError("The Linux update archive contains an unsafe file path. Nothing was changed.");
        }
        var files = entries.Select(e => e.TrimStart('.', '/')).ToArray();
        if (!files.Contains("ModRack-Launcher", StringComparer.Ordinal))
            throw new UserError("The Linux update archive does not contain the launcher executable.");
        if (!files.Contains("ui/index.html", StringComparer.Ordinal))
            throw new UserError("The Linux update archive does not contain the launcher interface.");
    }

    static string RunChecked(string command, IEnumerable<string> arguments)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(command)
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new UserError($"Could not start {command}.");
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var output = outputTask.GetAwaiter().GetResult();
        var error = errorTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0) throw new UserError($"Linux update preparation failed: {error.Trim()}");
        return output;
    }

    static string BuildUpdateScript(int pid, string install, string stage, string backup, string executable, string[] args)
    {
        static string Q(string value) => "'" + value.Replace("'", "'\\''") + "'";
        var commandArgs = string.Join(" ", args.Select(Q));
        var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state", "ModRack Launcher", "updater.log");
        return $"""
        #!/usr/bin/env bash
        set -Eeuo pipefail
        PID={pid}
        INSTALL={Q(install)}
        STAGE={Q(stage)}
        BACKUP={Q(backup)}
        EXECUTABLE={Q(executable)}
        LOG={Q(log)}
        mkdir -p "$(dirname "$LOG")"
        for _ in $(seq 1 300); do
          kill -0 "$PID" 2>/dev/null || break
          sleep 0.1
        done
        if kill -0 "$PID" 2>/dev/null; then
          echo "Timed out waiting for the old launcher process $PID" >> "$LOG"
          exit 1
        fi
        if ! mv -- "$INSTALL" "$BACKUP"; then
          echo "Could not move the old installation" >> "$LOG"
          exit 1
        fi
        if ! mv -- "$STAGE" "$INSTALL"; then
          mv -- "$BACKUP" "$INSTALL" || true
          echo "Could not install the staged update; rollback attempted" >> "$LOG"
          exit 1
        fi
        chmod +x "$INSTALL/$EXECUTABLE"
        cd "$INSTALL"
        nohup "$INSTALL/$EXECUTABLE" {commandArgs} >> "$LOG" 2>&1 </dev/null &
        echo "Updated launcher installed. Previous version: $BACKUP" >> "$LOG"
        """;
    }

    static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
