using System.Diagnostics;

namespace DctLauncher;

/// <summary>
/// Replaces the launcher with a newer one. The new exe does the swap after the old one has closed, because a
/// running single-file app still reads from its own file. The old file stays until a complete copy is ready.
/// </summary>
static class Updater
{
    const string Install = "--install-update";
    public const string Done = "--updated";

    /// <summary>The file to replace, or null for developer builds, which are not a single file.</summary>
#pragma warning disable IL3000 // An empty location is exactly how a single-file app is recognized.
    static string? Exe => typeof(Updater).Assembly.Location == "" ? Environment.ProcessPath : null;
#pragma warning restore IL3000
    public static bool Possible => Exe != null;

    static string EventName(int pid) => "DCT-Launcher-update-" + pid;

    /// <summary>Starts the new exe and returns once it runs and waits for this one to close.</summary>
    public static void Start(string newExe, string[] args)
    {
        var exe = Exe ?? throw new UserError(T("This build can't update itself."));
        try
        {
            var probe = exe + ".new";
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserError(T("The launcher can't change files in its own folder. Move it to another folder, or download the new version by hand."));
        }

        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(Environment.ProcessId));
        Process? p = null;
        try
        {
            p = Run(newExe, [Install, exe, Environment.ProcessId.ToString(), .. args.Where(a => a != Done)]);
            for (var i = 0; i < 300; i++)
            {
                if (ready.WaitOne(100)) return;
                if (p.HasExited) break;
            }
            if (!p.HasExited) p.Kill();
        }
        catch (System.ComponentModel.Win32Exception) { }
        finally { p?.Dispose(); }
        throw new UserError(T("The new version could not be started, maybe because of an antivirus tool. You still have your current version."));
    }

    static Process Run(string exe, IEnumerable<string> args) =>
        Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })!;

    /// <summary>Runs in the new exe. Returns false if this is a normal start.</summary>
    public static bool Handle(string[] args)
    {
        if (args.Length < 3 || args[0] != Install) return false;
        var (target, rest) = (args[1], args[3..]);
        if (!File.Exists(target) || !int.TryParse(args[2], out var pid)) return true;
        Process? old = null;
        try { old = Process.GetProcessById(pid); } catch (ArgumentException) { }
        if (EventWaitHandle.TryOpenExisting(EventName(pid), out var ready)) using (ready) ready.Set();
        // Up to 0.10 the file was DCT-Launcher.exe. The new version gets the new name, and the old file goes.
        var renamed = Path.GetFileName(target).Equals(Releases.OldExeName, StringComparison.OrdinalIgnoreCase);
        var dest = renamed ? Path.Combine(Path.GetDirectoryName(target)!, Releases.ExeName) : target;
        var error = old == null || old.WaitForExit(30000) ? Replace(Environment.ProcessPath!, dest) : T("The old version did not close.");
        if (error != null)
            MessageBox.Show(T("The launcher could not be updated. You still have your current version.") + "\n\n" + error, "ModRack Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (renamed)
            try { File.Delete(target); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (old is not { HasExited: false }) Run(error == null ? dest : target, error == null ? [.. rest, Done] : rest).Dispose();
        return true;
    }

    static string? Replace(string source, string target)
    {
        var copy = target + ".new";
        try
        {
            File.Copy(source, copy, true);
            if (Util.Sha256(copy) != Util.Sha256(source)) throw new IOException(T("The copy is damaged."));
            // An antivirus tool may hold the old file for a moment.
            for (var left = 20; ; left--)
                try { File.Move(copy, target, true); return null; }
                catch (Exception e) when (left > 0 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(500); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(copy); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            return e.Message;
        }
    }
}
