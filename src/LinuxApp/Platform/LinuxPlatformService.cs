using System.Diagnostics;
using System.Reflection;

namespace DctLauncher;

/// <summary>Linux desktop integration for Bazzite, Fedora and other desktop Linux distributions.</summary>
sealed class LinuxPlatformService : IPlatformService
{
    public string ProductVersion => Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.4";

    readonly LinuxUpdater _updater = new();
    public bool CanSelfUpdate => _updater.CanSelfUpdate;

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
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(15000))
            {
                try { process.Kill(true); } catch { }
                return (true, null);
            }
            var value = outputTask.GetAwaiter().GetResult().Trim();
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

    public void StartUpdate(string downloadedFile, string[] args) => _updater.StartUpdate(downloadedFile, args);
}
