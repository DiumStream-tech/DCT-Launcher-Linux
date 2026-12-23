using System.Diagnostics;
using System.Text;

namespace DctLauncher;

sealed class LinuxUpdater
{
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
        if ! chmod +x "$INSTALL/$EXECUTABLE"; then
          rm -rf -- "$INSTALL"
          mv -- "$BACKUP" "$INSTALL" || true
          echo "Could not make the updated launcher executable; rollback attempted" >> "$LOG"
          exit 1
        fi
        cd "$INSTALL"
        nohup "$INSTALL/$EXECUTABLE" {commandArgs} >> "$LOG" 2>&1 </dev/null &
        NEW_PID=$!
        sleep 5
        if ! kill -0 "$NEW_PID" 2>/dev/null; then
          rm -rf -- "$INSTALL"
          if ! mv -- "$BACKUP" "$INSTALL"; then
            echo "Updated launcher failed and automatic rollback failed. Backup: $BACKUP" >> "$LOG"
            exit 1
          fi
          echo "Updated launcher failed to start. Previous version restored." >> "$LOG"
          cd "$INSTALL"
          nohup "$INSTALL/$EXECUTABLE" {commandArgs} >> "$LOG" 2>&1 </dev/null &
          exit 1
        fi
        echo "Updated launcher installed. Previous version retained at: $BACKUP" >> "$LOG"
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
