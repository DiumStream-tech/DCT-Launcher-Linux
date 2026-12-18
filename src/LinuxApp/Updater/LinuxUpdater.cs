using System.Diagnostics;
using System.Text;

namespace DctLauncher;

/// <summary>Downloads are handled by Releases; this class safely stages and installs Linux launcher updates.</summary>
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
                    !LauncherDiagnostics.IsPathInside(install, executable) || LauncherDiagnostics.HasSymlinkInPath(install, executable))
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
        LauncherDiagnostics.SetPrivateDirectory(stage);

        try
        {
            ValidateArchive(downloadedFile);
            RunChecked("tar", ["-xzf", downloadedFile, "-C", stage, "--no-same-owner", "--no-same-permissions"], TimeSpan.FromMinutes(2));
            var stagedExe = Path.Combine(stage, executableName);
            if (!File.Exists(stagedExe)) throw new UserError("The Linux update archive does not contain ModRack-Launcher.");
            SetExecutable(stagedExe);

            var restartArgs = args.Where(a => a != "--updated").Prepend("--updated").ToArray();
            File.WriteAllText(script, BuildUpdateScript(Environment.ProcessId, installDir, stage, backup, executableName, restartArgs), new UTF8Encoding(false));
            LauncherDiagnostics.SetPrivateFile(script);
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
        const long maxCompressed = 256L * 1024 * 1024;
        const long maxExpanded = 1024L * 1024 * 1024;
        const int maxEntries = 20_000;
        var archiveInfo = new FileInfo(archive);
        if (!archiveInfo.Exists || archiveInfo.Length == 0 || archiveInfo.Length > maxCompressed)
            throw new UserError("The Linux update archive is empty or exceeds the allowed size.");

        var verbose = RunChecked("tar", ["-tvzf", archive, "--quoting-style=escape"], TimeSpan.FromSeconds(30));
        var verboseLines = verbose.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (verboseLines.Length > maxEntries)
            throw new UserError("The Linux update archive contains too many entries.");
        long expanded = 0;
        foreach (var line in verboseLines)
        {
            if (line.Length == 0 || (line[0] != '-' && line[0] != 'd'))
                throw new UserError("The Linux update archive contains a special file or link. Nothing was changed.");
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3 || !long.TryParse(fields[2], out var size) || size < 0 ||
                size > 256L * 1024 * 1024 || (expanded += size) > maxExpanded)
                throw new UserError("The Linux update archive exceeds the allowed expanded size.");
        }
        var listing = RunChecked("tar", ["-tzf", archive, "--quoting-style=escape"], TimeSpan.FromSeconds(30));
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

    static string RunChecked(string command, IEnumerable<string> arguments, TimeSpan? timeout = null)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(command)
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new UserError($"Could not start {command}.");
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(20));
        try { process.WaitForExitAsync(cts.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            throw new UserError($"The {command} operation timed out.");
        }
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
        return $$"""
        #!/usr/bin/env bash
        umask 077
        set -Eeuo pipefail
        PID={{pid}}
        INSTALL={{Q(install)}}
        STAGE={{Q(stage)}}
        BACKUP={{Q(backup)}}
        EXECUTABLE={{Q(executable)}}
        LOG={{Q(log)}}
        ROLLBACK_PENDING=0
        mkdir -p "$(dirname "$LOG")"
        chmod 700 "$(dirname "$LOG")" || true
        recover_interrupted_update() {
          STATUS=$?
          if [[ "$ROLLBACK_PENDING" == "1" && -d "$BACKUP" ]]; then
            if [[ -e "$INSTALL" ]]; then
              mv -- "$INSTALL" "$INSTALL.failed-$(date +%s)" || true
            fi
            if mv -- "$BACKUP" "$INSTALL"; then
              echo "Interrupted update detected; previous installation restored." >> "$LOG"
            else
              echo "CRITICAL: automatic recovery failed. Previous installation: $BACKUP" >> "$LOG"
            fi
          fi
          exit "$STATUS"
        }
        trap recover_interrupted_update EXIT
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
        ROLLBACK_PENDING=1
        if ! mv -- "$STAGE" "$INSTALL"; then
          echo "Could not install the staged update; rollback will be attempted" >> "$LOG"
          exit 1
        fi
        if ! chmod +x "$INSTALL/$EXECUTABLE"; then
          echo "Could not make the updated launcher executable; rollback will be attempted" >> "$LOG"
          exit 1
        fi
        # Keep the backup until the restarted application has had a chance to start.
        cd "$INSTALL"
        nohup "$INSTALL/$EXECUTABLE" {{commandArgs}} >> "$LOG" 2>&1 </dev/null &
        NEW_PID=$!
        sleep 5
        if ! kill -0 "$NEW_PID" 2>/dev/null; then
          FAILED="$INSTALL.failed-$(date +%s)"
          mv -- "$INSTALL" "$FAILED"
          if mv -- "$BACKUP" "$INSTALL"; then
            ROLLBACK_PENDING=0
            echo "Updated launcher failed to start; previous version restored." >> "$LOG"
            nohup "$INSTALL/$EXECUTABLE" {{commandArgs}} >> "$LOG" 2>&1 </dev/null &
          else
            echo "CRITICAL: updated launcher failed and automatic rollback failed. Backup: $BACKUP" >> "$LOG"
          fi
          exit 1
        fi
        ROLLBACK_PENDING=0
        echo "Updated launcher started successfully. Previous version retained at: $BACKUP" >> "$LOG"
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
