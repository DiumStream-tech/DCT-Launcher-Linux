using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DctLauncher;

public sealed record ModErrors(string Id, string Name, List<string> Messages);

public sealed record GameRun(string Id, DateTime Ended, bool Crashed, List<ModErrors> Errors);

public sealed partial class Report(Env env, Game game)
{
    const int MaxMessages = 20, MaxLines = 6;

    [GeneratedRegex(@"^\[(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\S*\]")] private static partial Regex Time();
    [GeneratedRegex(@"^(?:code patches of )?\[(?<id>[^\]]+)\]|^(?:mod|mod folder|duplicate mod id) '(?<id>[^']+)'")] private static partial Regex Owner();

    sealed record Parsed(string Start, string Started, List<(string Mod, string Text)> Errors);
    static (string File, DateTime Time, long Size, Parsed? Result) _last;

    public GameRun? Last(List<Mod> mods)
    {
        var file = new FileInfo(game.Log);
        if (!file.Exists) return null;
        if (_last.File != file.FullName || _last.Time != file.LastWriteTimeUtc || _last.Size != file.Length)
            _last = (file.FullName, file.LastWriteTimeUtc, file.Length, Read(file.FullName));
        if (_last.Result is not { } log) return null;

        var errors = new List<ModErrors>();
        foreach (var group in log.Errors.GroupBy(e => e.Mod))
        {
            var mod = mods.FirstOrDefault(m => m.Id == group.Key) ?? mods.FirstOrDefault(m => m.Folder == group.Key);
            if (group.Key != "" && mod == null) continue;
            if (mod != null && Directory.GetCreationTimeUtc(Path.Combine(game.Mods, mod.Folder)) > file.LastWriteTimeUtc) continue;
            var texts = group.GroupBy(e => Shorten(e.Text, group.Key)).Take(MaxMessages).Select(t => t.Count() == 1 ? t.Key : $"{t.Key} (x{t.Count()})").ToList();
            errors.Add(new ModErrors(mod?.Id ?? "", mod?.Name ?? "", texts));
        }
        return new GameRun(log.Start, file.LastWriteTime, Crashed(log.Started), errors);
    }

    string Shorten(string text, string mod)
    {
        if (mod != "" && text.StartsWith($"[{mod}] ", StringComparison.Ordinal)) text = text[(mod.Length + 3)..];
        return Regex.Replace(text, Pattern(game.Root) + @"[\\/]+", "", RegexOptions.IgnoreCase);
    }

    static string Pattern(string folder) => Regex.Escape(folder.Replace('\\', '/')).Replace("/", @"[\\/]+");

    static Parsed? Read(string path)
    {
        using var s = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        Parsed? run = null;
        string first = "", mod = "";
        StringBuilder? text = null;
        var lines = 0;
        void Finish() { if (text != null) run?.Errors.Add((mod, text.ToString())); text = null; }
        while (s.ReadLine() is { } line)
        {
            var time = Time().Match(line);
            if (!time.Success)
            {
                if (text != null && line.Trim() != "" && ++lines < MaxLines) text.Append('\n').Append(line.TrimEnd());
                continue;
            }
            Finish();
            if (first == "") first = time.Groups["time"].Value;
            var at = line.IndexOf("[DCTModKit] ", StringComparison.Ordinal);
            if (at < 0) continue;
            var message = line[(at + "[DCTModKit] ".Length)..].Trim();
            if (Regex.IsMatch(message, @"^DCT ModKit \S+ starting")) run = new Parsed(line[..time.Length], first, []);
            else if (message.StartsWith("ERROR: ", StringComparison.Ordinal))
            {
                message = message["ERROR: ".Length..];
                mod = Owner().Match(message).Groups["id"].Value;
                text = new StringBuilder(message);
                lines = 1;
            }
        }
        Finish();
        return run;
    }

    bool Crashed(string started)
    {
        var dir = Path.Combine(Path.GetDirectoryName(env.SavesDir)!, "Crashes");
        return Directory.Exists(dir) && DateTime.TryParseExact(started, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            && new DirectoryInfo(dir).EnumerateDirectories("UECC-*").Any(d => d.CreationTime >= start && !IsHarmless(d.FullName));
    }

    static bool IsHarmless(string crash)
    {
        try { return File.ReadAllText(Path.Combine(crash, "CrashContext.runtime-xml")).Contains("<CrashType>Ensure</CrashType>", StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public string Text(string launcher, List<Mod> mods)
    {
        var run = Last(mods);
        var b = new StringBuilder();
        var os = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        b.Append($"ModRack Launcher {launcher}, DCT ModKit {Or(Installer.ModKitState(game).Version)}, UE4SS {Or(Installer.Ue4ssState(game).Version)}, {os}\n");
        b.Append(run == null ? "The game has not run with mods yet.\n" : $"Last game ended {run.Ended.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}{(run.Crashed ? " with a crash" : "")}.\n");
        b.Append("\nMods in load order:\n");
        foreach (var m in mods) b.Append($"- {m.Id} {m.Version}{(!m.On ? " (off)" : m.Partial ? " (without its code patches)" : "")}\n");
        if (mods.Count == 0) b.Append("- none\n");
        b.Append("\nErrors in the last game:\n");
        foreach (var e in run?.Errors ?? [])
            foreach (var text in e.Messages) b.Append($"- {(e.Id == "" ? "DCT ModKit" : e.Id)}: {text.Replace("\n", "\n  ")}\n");
        if (run is not { Errors.Count: > 0 }) b.Append("- none\n");
        return Clean(b.ToString());
        static string Or(string version) => version == "" ? "(unknown version)" : version;
    }

    string Clean(string text)
    {
        foreach (var (folder, name) in new[] { (game.Root, "<game>"), (env.DocumentsDir, "<documents>"), (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "<user>") })
            if (folder != "") text = Regex.Replace(text, Pattern(folder), name, RegexOptions.IgnoreCase);
        return Regex.Replace(text, @"[A-Z]:[\\/]+Users[\\/]+[^\\/\r\n]+", "<user>", RegexOptions.IgnoreCase);
    }
}
