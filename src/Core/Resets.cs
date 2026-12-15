using System.Globalization;

namespace DctLauncher;

/// <summary>Mods and tools that were taken out of the game in one step.</summary>
public sealed record Reset(string Id, DateTime Time, int Mods);

/// <summary>
/// Takes all mods, the ModKit and UE4SS out of the game, whoever installed them. They are copied to the folder
/// "Before reset" first, so everything can be brought back as it was. Original game files and saves are not touched.
/// </summary>
public sealed class Resets(Env env, Backups backups)
{
    string Place(string id) => Path.Combine(env.ResetsDir, id);

    /// <summary>Everything that does not belong to the game, with its name in the copy.</summary>
    List<(string Name, string Path)> Items(Game g) =>
    [
        ("DCTMods", g.Mods), ("ue4ss", g.Ue4ss), ("dwmapi.dll", Path.Combine(g.Win64, "dwmapi.dll")),
        ("ue4ss-files.txt", Installer.ManifestOf(env)),
    ];

    static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);

    /// <summary>Newest first. Only those of this copy of the game.</summary>
    public List<Reset> List(Game g)
    {
        if (!Directory.Exists(env.ResetsDir)) return [];
        var list = new List<Reset>();
        foreach (var dir in Directory.EnumerateDirectories(env.ResetsDir))
        {
            var id = Path.GetFileName(dir);
            var root = Path.Combine(dir, "game.txt");
            // A name with a space is finished, see Restore.
            if (id.Length < 15 || id.Contains(' ') || !File.Exists(root) || !DateTime.TryParseExact(id[..15], "yyyyMMdd-HHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) continue;
            if (!File.ReadAllText(root).Trim().Equals(Path.GetFullPath(g.Root), StringComparison.OrdinalIgnoreCase)) continue;
            var mods = Path.Combine(dir, "DCTMods");
            list.Add(new Reset(id, time, Directory.Exists(mods) ? Directory.EnumerateDirectories(mods)
                .Count(d => Path.GetFileName(d)[0] is not ('_' or '.') && File.Exists(Path.Combine(d, "mod.json"))) : 0));
        }
        return [.. list.OrderByDescending(r => r.Id, StringComparer.Ordinal)];
    }

    /// <summary>Returns true if saves were backed up too.</summary>
    public bool Create(Game g)
    {
        env.RequireModKitFree(g);
        if (Installer.Ue4ssState(g).State == "other")
            throw new UserError(T("Another mod tool that this launcher does not know is in the game folder. Remove it by hand first. Nothing was changed."));
        if (!Items(g).Any(i => Exists(i.Path))) throw new UserError(T("There are no mods or tools to remove."));
        var saved = backups.Create("Before resetting the game") != null;
        TakeOut(g, "");
        return saved;
    }

    void TakeOut(Game g, string ending)
    {
        var items = Items(g).Where(i => Exists(i.Path)).ToList();
        Directory.CreateDirectory(env.ResetsDir);
        var final = Util.UniqueDir(env.ResetsDir, Util.Stamp() + ending);
        // "_" marks an unfinished copy; it only gets its real name once complete.
        var copy = Util.UniqueDir(env.ResetsDir, "_" + Path.GetFileName(final));
        try
        {
            Directory.CreateDirectory(copy);
            foreach (var (name, path) in items) Copy(path, Path.Combine(copy, name));
            Util.WriteText(Path.Combine(copy, "game.txt"), Path.GetFullPath(g.Root));
            // Renaming fails at once if a program uses a file, so it is all or nothing.
            var aside = new List<(string From, string To)>();
            try
            {
                foreach (var (name, path) in items)
                {
                    var to = Util.UniqueDir(Path.GetDirectoryName(path)!, "_removed-" + name);
                    Directory.Move(path, to);
                    aside.Add((path, to));
                }
                Directory.Move(copy, final);
            }
            catch
            {
                foreach (var (from, to) in aside) Directory.Move(to, from);
                throw;
            }
            foreach (var (_, to) in aside)
                try { Delete(to); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new UserError(F($"Mods and tools are out of the game, but Windows kept some files. Delete this folder by hand: {to}"));
                }
        }
        finally { if (Directory.Exists(copy)) Delete(copy); }
    }

    /// <summary>Brings everything back as it was. Mods and tools that were installed in the meantime are kept in the same folder.</summary>
    public void Restore(Game g, string id)
    {
        env.RequireModKitFree(g);
        if (List(g).All(r => r.Id != id)) throw new UserError(T("This copy no longer exists."));
        var ready = new List<(string From, string To)>();
        try
        {
            foreach (var (name, path) in Items(g).Where(i => Exists(Path.Combine(Place(id), i.Name))))
            {
                var tmp = Util.UniqueDir(Path.GetDirectoryName(path)!, "_back-" + name);
                ready.Add((tmp, path));
                Copy(Path.Combine(Place(id), name), tmp);
            }
            if (Items(g).Any(i => Exists(i.Path))) TakeOut(g, " replaced");
            foreach (var (from, to) in ready) Directory.Move(from, to);
        }
        finally { foreach (var (from, _) in ready) if (Exists(from)) Delete(from); }
        Directory.Move(Place(id), Util.UniqueDir(env.ResetsDir, id + " restored"));
    }

    static void Copy(string from, string to)
    {
        if (File.Exists(from)) { File.Copy(from, to); return; }
        Util.CopyDir(from, to);
        foreach (var f in new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories))
            if (new FileInfo(Path.Combine(to, Path.GetRelativePath(from, f.FullName))) is not { Exists: true } c || c.Length != f.Length)
                throw new UserError(F($"{f.Name} could not be copied. Nothing was changed."));
    }

    static void Delete(string path)
    {
        if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); return; }
        foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            if ((File.GetAttributes(f) & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(path, true);
    }
}
