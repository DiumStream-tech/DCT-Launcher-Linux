using System.Globalization;

namespace DctLauncher;

public sealed record Backup(string Id, DateTime Time, string Reason, int Files, long Bytes)
{
    /// <summary>The saves in it: path inside SaveGames and size. At most 50.</summary>
    public List<(string Name, long Bytes)> Saves { get; init; } = [];
}

public sealed class Backups(Env env)
{
    /// <summary>Copies all saves. Returns null if there are no saves yet.</summary>
    public Backup? Create(string reason)
    {
        if (!Directory.Exists(env.SavesDir) || !Directory.EnumerateFiles(env.SavesDir, "*.sav").Any()) return null;
        Directory.CreateDirectory(env.BackupsDir);
        var final = Util.UniqueDir(env.BackupsDir, Util.Stamp());
        // "_" marks an unfinished copy; it only gets its real name once complete.
        var tmp = Util.UniqueDir(env.BackupsDir, "_" + Path.GetFileName(final));
        try
        {
            Util.CopyDir(env.SavesDir, Path.Combine(tmp, "SaveGames"));
            File.WriteAllText(Path.Combine(tmp, "reason.txt"), reason, Util.Utf8);
            Directory.Move(tmp, final);
        }
        catch { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); throw; }
        return Read(final);
    }

    /// <summary>The backup of the day: only if there is none from today yet. Null if nothing was copied.</summary>
    public Backup? Daily() => List().Any(b => b.Time.Date == DateTime.Today) ? null : Create("Daily backup");

    public List<Backup> List() => !Directory.Exists(env.BackupsDir) ? [] :
        [.. Directory.EnumerateDirectories(env.BackupsDir).Select(Read).OfType<Backup>()
            .OrderByDescending(b => b.Time).ThenByDescending(b => b.Id, StringComparer.Ordinal)];

    /// <summary>Reasons are stored in English and translated when they are shown.</summary>
    public static string ReasonText(string reason) =>
        reason.StartsWith("Before allowing ") ? F($"Before allowing {reason["Before allowing ".Length..]}")
        : reason.StartsWith("Before turning off ") ? F($"Before turning off {reason["Before turning off ".Length..]}")
        : reason.StartsWith("Before going back to an older version of ") ? F($"Before going back to an older version of {reason["Before going back to an older version of ".Length..]}")
        : reason.StartsWith("Before switching to the profile ") ? F($"Before switching to the profile {reason["Before switching to the profile ".Length..]}")
        : reason.StartsWith("Before removing ") ? F($"Before removing {reason["Before removing ".Length..]}")
        : reason == "Daily backup" ? T("Daily backup") : T(reason);

    static Backup? Read(string dir)
    {
        var id = Path.GetFileName(dir);
        var saves = Path.Combine(dir, "SaveGames");
        if (id.Length < 15 || !Directory.Exists(saves) || !DateTime.TryParseExact(id[..15], "yyyyMMdd-HHmmss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        var reasonFile = Path.Combine(dir, "reason.txt");
        var files = new DirectoryInfo(saves).GetFiles("*.sav", SearchOption.AllDirectories);
        return new Backup(id, time, File.Exists(reasonFile) ? File.ReadAllText(reasonFile).Trim() : "",
            files.Length, files.Sum(f => f.Length))
        {
            Saves = [.. files.OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).Take(50)
                .Select(f => (Path.GetRelativePath(saves, f.FullName), f.Length))],
        };
    }

    /// <summary>Copies a backup over the current saves, after backing those up. Saves with other names stay.</summary>
    public void Restore(string id)
    {
        env.RequireGameClosed();
        if (List().All(b => b.Id != id)) throw new UserError(T("This backup no longer exists."));
        Create("Before restoring a backup");
        var source = Path.Combine(env.BackupsDir, id, "SaveGames");
        foreach (var f in Directory.EnumerateFiles(source, "*.sav", SearchOption.AllDirectories))
        {
            var target = Path.Combine(env.SavesDir, Path.GetRelativePath(source, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var tmp = target + ".tmp";
            File.Copy(f, tmp, true);
            // Steam Cloud compares times, so the restored save must count as new.
            File.SetLastWriteTime(tmp, DateTime.Now);
            File.Move(tmp, target, true);
        }
    }
}
