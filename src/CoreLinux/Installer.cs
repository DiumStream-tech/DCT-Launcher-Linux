using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DctLauncher;

/// <summary>State: "ok", "missing" or "other" (something we don't replace).</summary>
public sealed record Part(string State, string Version);

/// <summary>Installs, repairs and removes UE4SS and the DCT ModKit.</summary>
public sealed class Installer(Env env, Releases releases, Backups backups)
{
    string Manifest => ManifestOf(env);

    /// <summary>The list of UE4SS files this launcher installed.</summary>
    public static string ManifestOf(Env env) => Path.Combine(env.DataDir, "ue4ss-files.txt");

    public static Part Ue4ssState(Game g)
    {
        var dll = Path.Combine(g.Ue4ss, "UE4SS.dll");
        var loader = File.Exists(Path.Combine(g.Win64, "dwmapi.dll"));
        if (File.Exists(dll))
        {
            if (!loader) return new("missing", "");
            if (Util.Sha256(dll) == Releases.Ue4ssDllSha) return new("ok", Releases.Ue4ss.Version);
            var v = LogVersion(g);
            return v != null && Util.CompareVersions(v, "4.0.0") < 0 ? new("other", v) : new("ok", v ?? "");
        }
        // UE4SS 3.x keeps its files directly in Win64.
        if (File.Exists(Path.Combine(g.Win64, "UE4SS.dll"))) return new("other", "3.x");
        return loader ? new("other", "") : new("missing", "");
    }

    static string? LogVersion(Game g)
    {
        if (!File.Exists(g.Log)) return null;
        using var s = new StreamReader(new FileStream(g.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        for (var i = 0; i < 10 && s.ReadLine() is { } line; i++)
            if (Regex.Match(line, @"UE4SS - v(\d+\.\d+\.\d+)") is { Success: true } m) return m.Groups[1].Value;
        return null;
    }

    public static Part ModKitState(Game g)
    {
        var api = Path.Combine(g.ModKit, "Scripts", "dctmk", "api.lua");
        if (!File.Exists(api) || !File.Exists(Path.Combine(g.ModKit, "Scripts", "main.lua"))) return new("missing", "");
        var m = Regex.Match(File.ReadAllText(api), "VERSION\\s*=\\s*\"([^\"]+)\"");
        return new("ok", m.Success ? m.Groups[1].Value : "");
    }

    /// <summary>Runs the whole setup. Also used to repair and to update.</summary>
    public async Task Install(Game g, Action<int> step)
    {
        env.RequireModKitFree(g);
        var ue = Ue4ssState(g);
        if (ue.State == "other")
            throw new UserError(ue.Version == ""
                ? T("Another tool already uses dwmapi.dll in the game folder. Remove it first, then try again. Nothing was changed.")
                : F($"UE4SS {ue.Version} is installed, but the DCT ModKit needs 4.0.0 or newer. Remove the old version first. Nothing was changed."));

        step(0);
        backups.Create("Before installing mod support");

        step(1);
        if (ue.State == "missing")
        {
            var zip = await releases.Download(Releases.Ue4ss);
            env.RequireGameClosed();
            Unpack(zip, g.Win64);
        }

        step(2);
        var kit = await releases.ModKit(false)
            ?? throw new UserError(T("No ModKit release was found on GitHub. Try again later."));
        var installed = ModKitState(g);
        var kitZip = await releases.Download(kit);
        env.RequireModKitFree(g);
        // A newer, self-built ModKit stays.
        var keep = installed.State == "ok" && Util.CompareVersions(installed.Version, kit.Version) > 0;
        if (!keep) InstallModKit(g, kitZip);
        EnableInModsTxt(g.ModsTxt);

        step(3);
        if (Ue4ssState(g).State != "ok") throw new UserError(T("UE4SS is missing after the installation. An antivirus tool may have removed it."));
        if (!keep) VerifyModKit(g, kitZip);
        step(4);
    }

    void Unpack(string zipFile, string win64)
    {
        using var zip = ZipFile.OpenRead(zipFile);
        // Files from an earlier installation still belong to the launcher.
        var written = File.Exists(Manifest) ? File.ReadAllLines(Manifest).ToList() : [];
        try
        {
            if (zip.Entries.Count > 20_000) throw new UserError(T("This ZIP contains too many files."));
            long total = 0;
            foreach (var e in zip.Entries.Where(e => e.Name != ""))
            {
                ValidateZipEntry(e);
                if (e.Length > 256L * 1024 * 1024 || (total += e.Length) > 1024L * 1024 * 1024)
                    throw new UserError(T("This ZIP is unusually large and was not installed."));
                var target = SafePath(win64, e.FullName);
                // Keep settings the player may have changed after an earlier installation.
                if (File.Exists(target) && !target.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
                written.RemoveAll(l => l.EndsWith(" " + target, StringComparison.OrdinalIgnoreCase));
                written.Add($"{Util.Sha256(target)} {target}");
            }
        }
        // Written even after a failure, so "Remove" knows what belongs to the launcher.
        finally { Util.WriteText(Manifest, string.Join("\r\n", written) + "\r\n"); }
    }

    const string KitPrefix = "ue4ss/Mods/DCTModKit/";

    static IEnumerable<ZipArchiveEntry> KitFiles(ZipArchive zip) =>
        zip.Entries.Where(e => e.Name != "" && e.FullName.StartsWith(KitPrefix, StringComparison.Ordinal));

    static void InstallModKit(Game g, string zipFile)
    {
        // Outside of Mods, so UE4SS never sees a half-finished copy.
        var staging = Util.UniqueDir(g.Ue4ss, "_new-DCTModKit");
        try
        {
            using (var zip = ZipFile.OpenRead(zipFile))
            {
                if (zip.Entries.Count > 20_000) throw new UserError(T("This ZIP contains too many files."));
                long total = 0;
                foreach (var e in KitFiles(zip))
                {
                    ValidateZipEntry(e);
                    if (e.Length > 256L * 1024 * 1024 || (total += e.Length) > 512L * 1024 * 1024)
                        throw new UserError(T("This ZIP is unusually large and was not installed."));
                    var target = SafePath(staging, e.FullName[KitPrefix.Length..]);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    e.ExtractToFile(target);
                }
            }
            if (!File.Exists(Path.Combine(staging, "Scripts", "main.lua"))) throw new UserError(T("The ModKit download has an unexpected layout."));
            Directory.CreateDirectory(g.LuaMods);
            Util.SwapDir(staging, g.ModKit);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        // The examples in the download change prices and bind keys, so players don't get them.
        Directory.CreateDirectory(g.Mods);
    }

    internal static void ValidateZipEntry(ZipArchiveEntry entry)
    {
        // Unix file type bits in external attributes: 0xA000 is a symbolic link.
        var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
        if (unixType == 0xA000 || unixType == 0x6000 || unixType == 0x2000 || unixType == 0x1000)
            throw new UserError(T("This ZIP contains a link or special file. Nothing was installed."));
    }

    internal static string SafePath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) ||
            relative.Contains('\\') || relative.Contains('\0') ||
            relative.Split('/').Any(part => part is "." or ".."))
            throw new UserError(T("This ZIP contains unsafe file paths. Nothing was installed."));
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var full = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            HasSymlinkInPath(fullRoot, full))
            throw new UserError(T("This ZIP contains unsafe file paths or symbolic links. Nothing was installed."));
        return full;
    }

    static bool HasSymlinkInPath(string root, string candidate)
    {
        try { if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        var relative = Path.GetRelativePath(root, candidate);
        var current = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (!Directory.Exists(current) && !File.Exists(current)) continue;
            try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        }
        return false;
    }

    public static void EnableInModsTxt(string file)
    {
        if (!File.Exists(file)) return; // enabled.txt inside the ModKit is enough then
        var lines = File.ReadAllLines(file).ToList();
        var own = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*DCTModKit\s*:"));
        if (own >= 0)
        {
            if (Regex.IsMatch(lines[own], @":\s*1\s*$")) return;
            lines[own] = "DCTModKit : 1";
        }
        else
        {
            // UE4SS wants its "Keybinds" entry, with its comment, to stay last.
            var last = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*(;\s*Built-in keybinds|Keybinds\s*:)"));
            lines.Insert(last < 0 ? lines.Count : last, "DCTModKit : 1");
        }
        Util.WriteText(file, string.Join("\r\n", lines) + "\r\n");
    }

    static void VerifyModKit(Game g, string kitZip)
    {
        using var zip = ZipFile.OpenRead(kitZip);
        foreach (var e in KitFiles(zip))
        {
            var f = new FileInfo(Path.Combine(g.ModKit, e.FullName[KitPrefix.Length..]));
            if (!f.Exists || f.Length != e.Length)
                throw new UserError(F($"{f.Name} is missing after the installation. An antivirus tool may have removed it."));
        }
    }

    /// <summary>
    /// Removes the ModKit, and UE4SS if this launcher installed it. Mods, their settings and files changed
    /// since the installation stay. Returns true if UE4SS was removed too.
    /// </summary>
    public bool Remove(Game g)
    {
        env.RequireModKitFree(g);
        if (Directory.Exists(g.ModKit)) Directory.Delete(g.ModKit, true);
        if (File.Exists(g.ModsTxt))
        {
            var lines = File.ReadAllLines(g.ModsTxt);
            var kept = lines.Where(l => !Regex.IsMatch(l, @"^\s*DCTModKit\s*:")).ToArray();
            if (kept.Length != lines.Length) Util.WriteText(g.ModsTxt, string.Join("\r\n", kept) + "\r\n");
        }
        if (!File.Exists(Manifest)) return false;

        var root = Path.GetFullPath(g.Win64) + Path.DirectorySeparatorChar;
        var entries = File.ReadAllLines(Manifest).Where(l => l.Length > 65).Select(l => (Sha: l[..64], File: l[65..]))
            .Where(x => Path.GetFullPath(x.File).StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList();
        if (entries.Count == 0) return false; // it was installed into another copy of the game
        // Other Lua mods still need UE4SS.
        var own = entries.Select(x => Path.GetFullPath(x.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(g.LuaMods) && Directory.EnumerateFiles(g.LuaMods, "*.lua", SearchOption.AllDirectories).Any(f => !own.Contains(Path.GetFullPath(f))))
            return false;
        foreach (var (sha, file) in entries)
            if (File.Exists(file) && (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(file) == "mods.txt" || Util.Sha256(file) == sha)) File.Delete(file);
        File.Delete(g.Log);
        if (Directory.Exists(g.Ue4ss))
            foreach (var d in Directory.GetDirectories(g.Ue4ss, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Append(g.Ue4ss))
                if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
        File.Delete(Manifest);
        return true;
    }
}
