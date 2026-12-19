// Runs the launcher core against a made-up game folder. Downloads are real, but the release lists come from tests/index.json:
// GitHub allows only 60 API requests per hour, so the tests never use its API.
// Usage: dotnet run --project tests
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DctLauncher;

var root = Directory.CreateTempSubdirectory("dct-launcher-test-").FullName;
int pass = 0, fail = 0;
void Ok(bool c, string name) { if (c) pass++; else fail++; Console.WriteLine((c ? "ok    " : "FAIL  ") + name); }
string Throws(Action a) { try { a(); return ""; } catch (UserError e) { return e.Message; } }
async Task<string> ThrowsAsync(Func<Task> a) { try { await a(); return ""; } catch (UserError e) { return e.Message; } }
string MakeZip(string name, params (string Path, string Text)[] files)
{
    var f = Path.Combine(root, name);
    File.Delete(f);
    using var z = ZipFile.Open(f, ZipArchiveMode.Create);
    foreach (var (p, t) in files) { using var w = new StreamWriter(z.CreateEntry(p).Open()); w.Write(t); }
    return f;
}

static string Here([CallerFilePath] string file = "") => file;
var running = false;
var mcp = 0; // dctmk_mcp.exe started by an AI assistant from the ModKit folder
var env = new Env { DataDir = root + @"\data", DocumentsDir = root + @"\docs", SavesDir = root + @"\saves", IsGameRunning = () => running, McpRunningIn = _ => mcp };
var lib = root + @"\lib";
var game = new Game(lib + @"\steamapps\common\DataCenter Tycoon");
Directory.CreateDirectory(game.Win64);
File.WriteAllText(game.Win64 + @"\AITycoon-Win64-Shipping.exe", "fake");
Directory.CreateDirectory(env.SavesDir);
File.WriteAllText(env.SavesDir + @"\a.sav", "one");

try
{
    // Finding the game
    Directory.CreateDirectory(root + @"\steam\steamapps");
    File.WriteAllText(root + @"\steam\steamapps\libraryfolders.vdf", "\"0\" { \"path\"  \"" + lib.Replace(@"\", @"\\") + "\" }");
    Ok(Game.Libraries(root + @"\steam").Select(Game.InLibrary).FirstOrDefault(Game.IsGame) == game.Root, "finds the game in a second Steam library");
    Ok(!Game.IsGame(root), "rejects a folder without the game");

    // Setup
    var noApi = new NoApi(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here())!, "index.json")));
    var rel = new Releases(env, noApi);
    var backups = new Backups(env);
    var inst = new Installer(env, rel, backups);
    running = true;
    Ok((await ThrowsAsync(() => inst.Install(game, _ => { }))).StartsWith("Close DataCenter") && !Directory.Exists(game.Ue4ss), "setup refuses while the game runs");
    running = false;
    mcp = 2;
    Ok((await ThrowsAsync(() => inst.Install(game, _ => { }))).StartsWith("An AI assistant") && !Directory.Exists(game.Ue4ss), "setup refuses while an AI assistant uses the ModKit");
    mcp = 0;
    {
        // The real search: a program called dctmk_mcp.exe in one folder, but not in another.
        var (inside, outside) = (root + @"\mcp\Win64", root + @"\mcp\Win64x");
        Directory.CreateDirectory(inside + @"\ue4ss");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), inside + @"\ue4ss\dctmk_mcp.exe");
        using var p = Process.Start(new ProcessStartInfo(inside + @"\ue4ss\dctmk_mcp.exe", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        var real = Env.Default();
        Ok(real.McpRunningIn(inside) == 1 && real.McpRunningIn(outside) == 0 && real.McpRunningIn(root + @"\mcp\Win") == 0, "finds dctmk_mcp.exe only inside the game folder");
        p.Kill(); p.WaitForExit();
    }
    File.WriteAllText(game.Win64 + @"\dwmapi.dll", "other tool");
    Ok((await ThrowsAsync(() => inst.Install(game, _ => { }))).StartsWith("Another tool") && File.ReadAllText(game.Win64 + @"\dwmapi.dll") == "other tool", "keeps a foreign dwmapi.dll");
    File.Delete(game.Win64 + @"\dwmapi.dll");
    var steps = new List<int>();
    await inst.Install(game, steps.Add);
    Ok(steps.SequenceEqual([0, 1, 2, 3, 4]), "setup runs all steps");
    Ok(Installer.Ue4ssState(game) is { State: "ok", Version: "4.0.0" }, "UE4SS 4.0.0 installed");
    Ok(Installer.ModKitState(game).State == "ok", "ModKit installed: " + Installer.ModKitState(game).Version);
    var txt = File.ReadAllLines(game.ModsTxt);
    Ok(Array.IndexOf(txt, "DCTModKit : 1") is var a && a >= 0 && a < Array.FindIndex(txt, l => l.StartsWith("Keybinds")), "mods.txt: ModKit before Keybinds");
    Ok(!Directory.EnumerateFileSystemEntries(game.Mods).Any(), "no example mods for players");
    Ok(backups.List().Count == 1, "backup made before setup");

    // Damaged download
    var bad = new Releases(new Env { DataDir = root + @"\data2", DocumentsDir = env.DocumentsDir, SavesDir = env.SavesDir }, new Fake());
    Ok((await ThrowsAsync(async () => await bad.Download(Releases.Ue4ss))).Contains("damaged") && !Directory.EnumerateFiles(root + @"\data2\cache").Any(), "rejects a download with a wrong checksum");

    // Pre-releases
    static string Rel(string tag, bool pre, string repo = "MajinBarx/DCT-Mods", string? sha = null) { var f = tag.StartsWith('v') ? "DCTModKit-" + tag : tag; return $$"""{"tag_name":"{{tag}}","prerelease":{{(pre ? "true" : "false")}},"assets":[{"name":"{{f}}.zip","size":1,"digest":"sha256:{{sha ?? new string('0', 64)}}","browser_download_url":"https://github.com/{{(tag.StartsWith('v') ? "MajinBarx/DCTModKit" : repo)}}/releases/download/x"}]}"""; }
    Ok(Releases.Parse($"[{Rel("v0.3.0", true)},{Rel("v0.2.0", false)},{Rel("v0.1.0", false)}]", Source.Kit, "DCTModKit").Single().Version == "0.2.0", "a newer pre-release is not offered");
    var movedKit = Rel("v0.6.1", false).Replace("MajinBarx/DCTModKit", "ModworksDCT/DCTModKit");
    Ok(Releases.Parse($"[{movedKit}]", Source.Kit, "DCTModKit") is [{ Version: "0.6.1", Community: false, Author: "MajinBarx" }],
        "moved ModKit: downloads under ModworksDCT for MajinBarx/DCTModKit are taken, not as community");
    Ok(Releases.Parse($"[{Rel("v0.6.1", false).Replace("MajinBarx/DCTModKit", "eve/DCTModKit")}]", Source.Kit, "DCTModKit").Count == 0,
        "moved ModKit: downloads from a third account are refused");
    Ok(await new Releases(new Env { DataDir = root + @"\data-kit", DocumentsDir = env.DocumentsDir, SavesDir = env.SavesDir },
        new FakeNet(new() { ["repos/ModworksDCT/DCTModKit/"] = $"[{movedKit}]" })).ModKit(true) is { Version: "0.6.1", Community: false },
        "moved ModKit: found under ModworksDCT when the old address is gone");
    Ok(Releases.Parse($"[{Rel("A-v1.0.0", false)},{Rel("A-v2.0.0", true)},{Rel("B-v0.1.0", true)},{Rel("B-v0.2.0", true)}]", Source.Own) is [{ Version: "1.0.0" }, { Version: "0.2.0", Experimental: true }], "a mod with only pre-releases stays available");
    var preOnly = new Releases(new Env { DataDir = root + @"\data3", DocumentsDir = env.DocumentsDir, SavesDir = env.SavesDir }, new Fake($"[{Rel("v0.3.0", true)}]"));
    Ok(await preOnly.ModKit(true) == null, "never installs a ModKit pre-release");

    // Community repos
    Ok(Source.ParseList("""[{"repo":"a/b","mods":["X"]},{"repo":"../evil","mods":["X"]},{"repo":"a/..","mods":["X"]},{"repo":"c/d"},{"repo":"A/B","mods":["Y"]},7,{"repo":"e/f","author":"Eve","mods":["Z"]}]""")
        is [{ Repo: "a/b", Author: "a" }, { Repo: "e/f", Author: "Eve" }], "sources.json: bad entries are skipped, the others stay");
    var answers = new Dictionary<string, string>
    {
        ["MajinBarx/DCT-Mods/main/sources.json"] = """[{"repo":"amy/mods","author":"Amy","mods":["Cool","LongerCables","UE4SS"]},{"repo":"bob/mods","author":"Bob","mods":["Cool","Bobs","Foreign"]},{"repo":"gone/mods","author":"Gone","mods":["Gone"]}]""",
        ["repos/MajinBarx/DCT-Mods/"] = $"[{Rel("LongerCables-v1.0.0", false)}]",
        ["repos/amy/mods/"] = $"[{Rel("Cool-v1.0.0", false, "amy/mods")},{Rel("LongerCables-v9.0.0", false, "amy/mods")},{Rel("UE4SS-v9.0.0", false, "amy/mods")},{Rel("Hidden-v1.0.0", false, "amy/mods")}]",
        ["repos/bob/mods/"] = $"[{Rel("Cool-v2.0.0", false, "bob/mods")},{Rel("Bobs-v1.0.0", false, "bob/mods")},{Rel("Foreign-v1.0.0", false, "eve/mods")}]",
    };
    Env At(string dir) => new() { DataDir = Path.Combine(root, dir), DocumentsDir = env.DocumentsDir, SavesDir = env.SavesDir };
    var net = new FakeNet(answers);
    var many = new Releases(At("data4"), net);
    var all = await many.Mods(true);
    Ok(all.Mods.Select(m => $"{m.Id} {m.Version} {m.Author} {m.Community}").SequenceEqual(["LongerCables 1.0.0 MajinBarx False", "Cool 1.0.0 Amy True", "Bobs 1.0.0 Bob True"]),
        "community: only approved ids, own mods and the first repo win, links to other repos are refused");
    Ok(all.Missing.SequenceEqual(["Gone"]), "a repo that fails does not hide the others");
    var asked = net.Count;
    await many.Mods(false);
    Ok(net.Count == asked, "a failed repo is not asked again right away");
    var community = answers["MajinBarx/DCT-Mods/main/sources.json"];
    answers.Remove("MajinBarx/DCT-Mods/main/sources.json");
    Ok(await new Releases(At("data5"), new FakeNet(answers)).Mods(false) is { Mods.Count: 1, Missing.Count: 0 }, "works before a list is published");
    void Age(string dir) { foreach (var f in Directory.GetFiles(Path.Combine(root, dir, "cache"), "*.json")) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-3)); }
    asked = net.Count;
    await many.Mods(true);
    Ok(net.Count == asked + 1, "looking again right away only asks for what is missing");
    Ok(many.Problem == "", "a community repo that is gone is no general problem");
    Age("data4");
    net.Down = true;
    Ok((await many.Mods(true)).Mods.Count == 3 && many.Problem.StartsWith("GitHub can't be reached"), "without a connection the last lists are used");

    // GitHub's limit of 60 requests per hour
    net.Down = false; net.Reset = DateTimeOffset.UtcNow.AddMinutes(20);
    answers["MajinBarx/DCT-Mods/main/sources.json"] = community;
    Ok((await many.Mods(true)).Mods.Count == 3 && many.Problem.StartsWith("GitHub doesn't allow more"), "limit: the last lists are used, with the right reason");
    var shown = many.Problem[^6..^1];
    Ok(new[] { 0, 1 }.Any(m => net.Reset.Value.AddMinutes(m).ToLocalTime().ToString("HH:mm") == shown), "limit: names the time when it works again: " + shown);
    answers.Remove("MajinBarx/DCT-Mods/main/sources.json");
    var last = net.Count;
    await many.ModKit(true).ContinueWith(t => Ok(t.Exception?.InnerException?.Message.StartsWith("GitHub doesn't allow more") == true, "limit: a missing list names the reason too"));
    Ok(net.Count == last, "limit: GitHub is not asked again before that time");
    var soon = new FakeNet(answers) { Reset = DateTimeOffset.UtcNow };
    var back = new Releases(At("data9"), soon);
    await ThrowsAsync(() => back.Mods(true));
    soon.Reset = null;
    await Task.Delay(2500);
    Ok((await back.Mods(true)).Mods.Count == 1 && back.Problem == "", "limit: works again afterwards");
    Ok((await ThrowsAsync(() => new Releases(At("data10"), new FakeNet(answers) { Refuse = true }).Mods(true))).StartsWith("GitHub can't be reached"), "a refusal without the limit is not called a limit");

    // The index: all release lists in one file, without GitHub's API
    string Index(DateTime time, params (string Repo, string Releases)[] repos) =>
        "{\"time\":\"" + time.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\",\"repos\":{" + string.Join(",", repos.Select(r => $"\"{r.Repo}\":[{r.Releases}]")) + "}}";
    const string IndexUrl = "ModworksDCT/DCT-Mods/index/index.json";
    static bool IsApi(string url) => url.StartsWith("https://api.github.com/");
    var lists = new Dictionary<string, string>
    {
        ["DCT-Mods/main/sources.json"] = """[{"repo":"amy/mods","author":"Amy","mods":["Cool","Late"]},{"repo":"bob/mods","author":"Bob","mods":["Bobs"]}]""",
        [IndexUrl] = Index(DateTime.UtcNow.AddMinutes(-20), ("ModworksDCT/DCT-Mods", Rel("LongerCables-v1.0.0", false)), ("ModworksDCT/DCTModKit", Rel("v0.6.1", false)),
            ("Amy/Mods", $"{Rel("Cool-v1.0.0", false, "amy/mods")},{Rel("Late-v1.0.0", false, "eve/mods")},{Rel("Hidden-v1.0.0", false, "amy/mods")}"), ("bob/mods", Rel("Bobs-v1.0.0", false, "bob/mods"))),
        ["repos/bob/mods/"] = $"[{Rel("Bobs-v2.0.0", false, "bob/mods")}]",
        ["repos/ModworksDCT/DCT-Mods/"] = $"[{Rel("LongerCables-v2.0.0", false)}]",
        ["repos/amy/mods/"] = $"[{Rel("Cool-v2.0.0", false, "amy/mods")}]",
    };
    static string Names(Store s) => string.Join(" ", s.Mods.Select(m => $"{m.Id}={m.Version}"));
    var viaIndex = new FakeNet(lists);
    var indexed = new Releases(At("index1"), viaIndex);
    Ok(Names(await indexed.Mods(true)) == "LongerCables=1.0.0 Cool=1.0.0 Bobs=1.0.0" && await indexed.ModKit(true) is { Version: "0.6.1" } && !viaIndex.Urls.Any(IsApi) && viaIndex.Urls.Count(u => u.Contains("index.json")) == 1,
        "index: loaded once for all lists, without an API request, and checked like an answer from GitHub");
    viaIndex.Down = true;
    Ok(Names(await new Releases(At("index1"), viaIndex).Mods(true)) == "LongerCables=1.0.0 Cool=1.0.0 Bobs=1.0.0", "index: its lists are still there without a connection");
    var limited = new FakeNet(lists) { Reset = DateTimeOffset.UtcNow.AddMinutes(20) };
    var underLimit = new Releases(At("index2"), limited);
    Ok((await underLimit.Mods(true)).Missing.Count == 0 && underLimit.Problem == "", "index: works while GitHub's limit is used up");
    async Task<(string Names, int Api)> With(string dir, string? index)
    {
        var l = new Dictionary<string, string>(lists);
        l.Remove(IndexUrl);
        if (index != null) l[IndexUrl] = index;
        var n = new FakeNet(l);
        return (Names(await new Releases(At(dir), n).Mods(true)), n.Urls.Count(IsApi));
    }
    var direct = ("LongerCables=2.0.0 Cool=2.0.0 Bobs=2.0.0", 3);
    Ok(await With("index3", null) == direct, "index: without one, the projects are asked directly");
    Ok(await With("index4", Index(DateTime.UtcNow.AddHours(-25), ("ModworksDCT/DCT-Mods", Rel("LongerCables-v1.0.0", false)))) == direct, "index: one that is more than a day old is not used");
    foreach (var hours in new[] { 4, 6, 23 })
        Ok(await With("index-late" + hours, lists[IndexUrl].Replace(lists[IndexUrl][9..29], DateTime.UtcNow.AddHours(-hours).ToString("yyyy-MM-ddTHH:mm:ssZ"))) == ("LongerCables=1.0.0 Cool=1.0.0 Bobs=1.0.0", 0),
            $"index: {hours} hours old, because the Action is late: used, without an API request");
    Ok(await With("index-late-part", Index(DateTime.UtcNow.AddHours(-5), ("ModworksDCT/DCT-Mods", Rel("LongerCables-v1.0.0", false)), ("bob/mods", Rel("Bobs-v1.0.0", false, "bob/mods")))) == ("LongerCables=1.0.0 Cool=2.0.0 Bobs=1.0.0", 1),
        "index: 5 hours old and one project missing: only that one is asked directly");
    Ok(await With("index5", "<html>") == direct && await With("index6", "[]") == direct && await With("index7", """{"time":"x","repos":{}}""") == direct, "index: a broken one is not used");
    Ok(await With("index8", Index(DateTime.UtcNow, ("ModworksDCT/DCT-Mods", Rel("LongerCables-v1.0.0", false)), ("amy/mods", "{\"tag_name\":\"Cool-v1.0.0\"}"))) == ("LongerCables=1.0.0 Cool=2.0.0 Bobs=2.0.0", 2), "index: only projects that are missing or broken in it are asked directly");
    // Cool 2.0.0 was asked for directly ten minutes ago, the index is 20 minutes old.
    Directory.CreateDirectory(Path.Combine(root, "index9", "cache"));
    var newer = Path.Combine(root, "index9", "cache", "amy~mods.json");
    File.WriteAllText(newer, lists["repos/amy/mods/"]);
    File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddMinutes(-10));
    Ok(await With("index9", lists[IndexUrl]) == ("LongerCables=1.0.0 Cool=2.0.0 Bobs=1.0.0", 0), "index: never replaces a newer list");

    // Mods from GitHub
    var store = (await rel.Mods(false)).Mods;
    Ok(new[] { "LongerCables", "FewerRepairs", "QuickHands", "LongReach", "BetterBots", "SameKindStacking" }.All(i => store.Any(r => r.Id == i)), "catalogue has all six mods");
    foreach (var r in store) Console.WriteLine($"      {r.Id} {r.Version} \"{r.Title}\" exp={r.Experimental} | {r.Summary}");
    var mods = new ModFolder(env, game);
    foreach (var id in new[] { "LongerCables", "FewerRepairs", "SameKindStacking" }) mods.Install(await rel.Download(store.First(r => r.Id == id)));
    var list = mods.List();
    Ok(list.Select(m => m.Id).SequenceEqual(["LongerCables", "FewerRepairs", "SameKindStacking"]), "mods listed in install order");
    Ok(list[0].On && list[1].On && !list[2].On && list[2].ChangesCode, "code patch mod starts off");
    Ok(Throws(() => mods.SetOn("SameKindStacking", true)).Contains("permission") && !mods.Get("SameKindStacking").On, "code patch mod needs permission");
    mods.Approve("SameKindStacking"); mods.SetOn("SameKindStacking", true);
    Ok(mods.Get("SameKindStacking").On && File.ReadAllLines(game.Mods + @"\code_patches.txt").Contains("SameKindStacking"), "permission turns it on");
    var allowed = game.Mods + @"\code_patches.txt";
    File.WriteAllText(allowed, "# mine\r\nOther # SameKindStacking\r\n  SameKindStacking # tested, works\r\n");
    Ok(mods.Get("SameKindStacking") is { Approved: true, On: true }, "a comment after the id in code_patches.txt is fine");
    mods.Approve("SameKindStacking");
    Ok(File.ReadAllLines(allowed).Length == 3, "an allowed mod is not listed twice");
    mods.Install(await rel.Download(store.First(r => r.Id == "SameKindStacking")));
    Ok(!mods.Get("SameKindStacking").On && !mods.Get("SameKindStacking").Approved, "an update of game code asks again");
    Ok(File.ReadAllText(allowed).Replace("\r", "").TrimEnd() == "# mine\nOther # SameKindStacking", "other lines in code_patches.txt stay");

    // Copied into the folder by hand, so load_order.txt doesn't know them.
    var copied = game.Mods + @"\Copied";
    Directory.CreateDirectory(copied + @"\patches");
    File.WriteAllText(copied + @"\mod.json", "{\"id\":\"Copied\",\"version\":\"1.0.0\"}");
    File.WriteAllText(copied + @"\patches\a.json", "{\"patches\":[]}");
    Ok(mods.Get("Copied") is { On: false, Partial: false }, "a mod with only code patches does nothing without permission");
    File.WriteAllText(copied + @"\main.lua", "");
    Ok(mods.Get("Copied") is { On: true, Partial: true }, "a mod with Lua code runs without its code patches");
    File.Delete(copied + @"\main.lua");
    Directory.CreateDirectory(copied + @"\tweaks");
    File.WriteAllText(copied + @"\tweaks\a.json", "{}");
    Ok(mods.Get("Copied") is { On: true, Partial: true }, "a mod with changed values runs without its code patches");
    mods.SetOn("Copied", false);
    Ok(mods.Get("Copied") is { On: false, Partial: false }, "it can be turned off completely");
    Ok(Throws(() => mods.SetOn("Copied", true)).Contains("permission"), "turning it on again needs permission");
    mods.Approve("Copied"); mods.SetOn("Copied", true);
    Ok(mods.Get("Copied") is { On: true, Partial: false }, "with permission everything runs");
    Directory.Delete(copied + @"\tweaks", true);
    Directory.CreateDirectory(copied + @"\parts");
    File.WriteAllText(copied + @"\parts\a.json", "{\"parts\":[]}");
    File.WriteAllText(allowed, "");
    Ok(mods.Get("Copied") is { On: true, Partial: true, HasParts: true }, "a mod with new parts runs without its code patches");
    mods.Approve("Copied");
    var partsZip = root + @"\Copied.zip";
    ZipFile.CreateFromDirectory(copied, partsZip, CompressionLevel.Fastest, true);
    Ok(mods.Inspect(partsZip) is { HasParts: true, ChangesCode: true } && mods.Install(partsZip) is { On: true, Partial: true, Approved: false }, "an update keeps new parts on, only the code patches need permission again");
    mods.SetOn("Copied", false);
    Ok(!mods.Install(partsZip).On, "an update does not turn a mod on that was off");
    mods.Remove("Copied");
    Ok(!mods.Install(partsZip).On, "a new mod with code patches still starts off");
    mods.Remove("Copied");
    mods.SetOn("FewerRepairs", false);
    Ok(File.ReadAllLines(game.Mods + @"\load_order.txt").Contains("-FewerRepairs") && !mods.Get("FewerRepairs").On, "turning a mod off");
    mods.MoveUp("FewerRepairs");
    Ok(mods.List()[0] is { Id: "FewerRepairs", On: false }, "moving up keeps the mod off");
    running = true;
    Ok(Throws(() => mods.Remove("LongerCables")).StartsWith("Close") && mods.List().Count == 3, "no changes while the game runs");
    running = false;

    // ZIP files
    File.WriteAllText(game.Mods + @"\LongerCables\config.json", "{\"mine\":1}");
    mods.Install(MakeZip("u.zip", ("LongerCables/mod.json", "{\"version\":\"9.0.0\"}"), ("LongerCables/config.json", "{}"), ("LongerCables/main.lua", "")));
    Ok(mods.Get("LongerCables") is { Version: "9.0.0", On: true } && File.ReadAllText(game.Mods + @"\LongerCables\config.json").Contains("mine"), "update keeps config.json");
    Ok(!Directory.Exists(game.Mods + @"\LongerCables\tweaks") && Directory.EnumerateDirectories(env.RemovedDir, "LongerCables-*").Any(), "update keeps a copy of the old version");
    Ok(Throws(() => mods.Install(MakeZip("e.zip", ("X/mod.json", "{}"), ("X/../../../evil.txt", "x")))).Contains("unsafe") && !Directory.Exists(game.Mods + @"\X") && Directory.GetFiles(root, "evil.txt", SearchOption.AllDirectories).Length == 0, "refuses paths outside the mod");
    Ok(Throws(() => mods.Inspect(MakeZip("n.zip", ("readme.txt", "")))).Contains("no mod.json"), "refuses a ZIP without a mod");
    Ok(Throws(() => mods.Install(MakeZip("s.zip", ("FewerRepairs/mod.json", "{\"version\":\"6.6.6\"}")), "Cool")).Contains("instead of Cool") && mods.Get("FewerRepairs").Version != "6.6.6", "a download can't replace another mod");
    File.WriteAllText(root + @"\t.zip", "not a zip");
    Ok(Throws(() => mods.Inspect(root + @"\t.zip")).Contains("not a readable"), "refuses a broken ZIP");
    Ok(Throws(() => mods.Inspect(MakeZip("i.zip", ("mod.json", "{\"id\":\"../x\"}")))).Contains("valid id"), "refuses a bad id");
    Ok(!Directory.EnumerateDirectories(game.Mods, "_*").Any(), "no leftovers in DCTMods");

    // Comments and unknown lines in load_order.txt
    File.WriteAllText(game.Mods + @"\load_order.txt", "# mine\r\nNotInstalled\r\n-LongerCables\r\nLongerCables\r\n");
    Ok(!mods.Get("LongerCables").On, "\"-Id\" wins like in the ModKit");
    mods.SetOn("LongerCables", true);
    Ok(File.ReadAllText(game.Mods + @"\load_order.txt") == "# mine\r\nNotInstalled\r\nLongerCables\r\n", "keeps comments and other lines");
    var orderFile = game.Mods + @"\load_order.txt";
    File.WriteAllText(orderFile, "# cables\r\nLongerCables\r\n\r\n# repairs\r\n  FewerRepairs\r\n\r\n# not here\r\nNotInstalled\r\n");
    mods.SetOn("LongerCables", false);
    Ok(File.ReadAllText(orderFile) == "# cables\r\n-LongerCables\r\n\r\n# repairs\r\n  FewerRepairs\r\n\r\n# not here\r\nNotInstalled\r\n", "on/off keeps groups, blank lines and indents");
    mods.MoveUp("FewerRepairs");
    Ok(File.ReadAllText(orderFile) == "# cables\r\n  FewerRepairs\r\n\r\n# repairs\r\n-LongerCables\r\n\r\n# not here\r\nNotInstalled\r\n" && mods.List()[0].Id == "FewerRepairs", "moving swaps two mods, comments stay");
    File.WriteAllText(orderFile, "# only one\nLongerCables\n");
    mods.MoveUp("SameKindStacking");
    Ok(File.ReadAllText(orderFile) == "# only one\nLongerCables\nSameKindStacking\nFewerRepairs\n" && mods.List().Select(m => m.Id).SequenceEqual(["LongerCables", "SameKindStacking", "FewerRepairs"]), "moving an unlisted mod, keeps line ends");
    Directory.CreateDirectory(game.Mods + @"\Broken"); File.WriteAllText(game.Mods + @"\Broken\mod.json", "{ nope");
    Ok(mods.Get("Broken") is { On: false, Blocked: true }, "a broken mod.json is shown, not fatal");

    // Removing
    var where = mods.Remove("LongerCables");
    Ok(File.Exists(where + @"\mod.json") && !Directory.Exists(game.Mods + @"\LongerCables"), "removed mod is kept outside the game");

    // Backups
    File.WriteAllText(env.SavesDir + @"\b.sav", "new");
    File.WriteAllText(env.SavesDir + @"\a.sav", "two");
    var first = backups.List()[^1];
    backups.Restore(first.Id);
    Ok(File.ReadAllText(env.SavesDir + @"\a.sav") == "one" && File.Exists(env.SavesDir + @"\b.sav"), "restore brings the old save back, keeps others");
    Ok(File.ReadAllText(Path.Combine(env.BackupsDir, backups.List()[0].Id, "SaveGames", "a.sav")) == "two", "restore backs up the current save first");
    Ok(Throws(() => backups.Restore(@"..\..\x")) != "", "restore refuses unknown ids");

    // Game log
    var log = new GameLog(game);
    Directory.CreateDirectory(Path.GetDirectoryName(game.Log)!);
    File.WriteAllText(game.Log, "[2026-12-12 23:11:42.4448620] Console created\nnot ours\n[2026-12-12 23:11:45.0093954] [Lua] [DCTModKit] \nLongerCables on\n\n  QuickHands off\n[2026-12-12 23:11:47.9463130] [Lua] [Other] Hi\n");
    Ok(log.Lines(true).Count == 3 && log.Lines(true)[1] == "LongerCables on" && log.Lines(true)[2] == "  QuickHands off", "log of mods keeps messages with several lines");
    Ok(log.Lines(false).Count == 6, "the whole log is shown too");

    // New hardware parts
    string ModWith(string id, string json, string more = ",\"min_modkit\":\"0.3.0\"")
    {
        Directory.CreateDirectory(game.Mods + $@"\{id}\parts");
        File.WriteAllText(game.Mods + $@"\{id}\mod.json", $"{{\"id\":\"{id}\",\"version\":\"1.0.0\",\"author\":\"x\",\"description\":\"x\"{more}}}");
        File.WriteAllText(game.Mods + $@"\{id}\parts\a.json", json);
        return id;
    }
    // The ModKit on GitHub may be older than 0.3.0, so the test pretends.
    var api = Path.Combine(game.ModKit, "Scripts", "dctmk", "api.lua");
    var apiText = File.ReadAllText(api);
    File.WriteAllText(api, "VERSION = \"0.3.0\"");
    Directory.CreateDirectory(game.Mods + @"\_dump");
    File.WriteAllText(game.Mods + @"\_dump\assets.json", """{"asset:/Game/DCT/Data/DA_DCT_HardwareCatalog.DA_DCT_HardwareCatalog":{"Parts":{"type":"ArrayProperty","value":[{"ID":"ram_256","BuildDefinition":"B /P/DA_Part_ram_256.DA_Part_ram_256"},{"ID":"ram_512","BuildDefinition":"B /P/DA_Part_ram_256.DA_Part_ram_512"}]}}}""");
    const string good = """{"parts":[{"id":"ram_512","base":"ram_256","name":"512 GB","price":4500,"set":{"RamGB":512,"PowerWatts":24.5}}]}""";
    ModWith("PartsA", good);
    Ok(mods.Get("PartsA") is { HasParts: true, InSaves: true }, "parts: a mod with parts/*.json is known");
    mods.Remove("PartsA");

    // New buildables (ModKit 0.6.0)
    string Buildables(string id, string json, string more = ",\"min_modkit\":\"0.6.0\"")
    {
        Directory.CreateDirectory(game.Mods + $@"\{id}\buildables");
        Directory.CreateDirectory(game.Mods + $@"\{id}\models");
        File.WriteAllText(game.Mods + $@"\{id}\mod.json", $"{{\"id\":\"{id}\",\"version\":\"1.0.0\",\"author\":\"x\",\"description\":\"x\"{more}}}");
        File.WriteAllText(game.Mods + $@"\{id}\buildables\a.json", json);
        File.WriteAllText(game.Mods + $@"\{id}\picture.png", "png");
        File.WriteAllText(game.Mods + $@"\{id}\models\box.obj", "mtllib box.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
        File.WriteAllText(game.Mods + $@"\{id}\models\box.mtl", "newmtl a\n");
        File.WriteAllText(game.Mods + $@"\{id}\models\flat.obj", "v 0 0 0\n");
        File.WriteAllText(game.Mods + $@"\{id}\models\lost.obj", "mtllib gone.mtl\nf 1 2 3\n");
        return id;
    }
    File.WriteAllText(api, "VERSION = \"0.6.0\"");
    File.WriteAllText(game.Mods + @"\_dump\settings.json", """{"asset:/Game/DCT/Data/Build/DA_Build_NetworkSwitch8.DA_Build_NetworkSwitch8":{}}""");
    const string goodBuild = """{"buildables":[{"id":"FiberSwitch","base":"NetworkSwitch8","name":"Fiber switch","description":"d","category":"Network","price":900,"refund":0.75,"unlock_level":3,"max_cable_m":60,"outputs":14,"picture":"picture.png","model":{"file":"models/box.obj","up":"z","scale":100,"keep":["a"]}}]}""";
    Buildables("BuildA", goodBuild);
    Ok(mods.Get("BuildA") is { HasBuildables: true, InSaves: true, HasParts: false, MinModKit: "0.6.0" }, "buildables: a mod with buildables/*.json is known");
    // Without the mod, a save loses the buildables, so an update with code patches keeps it on like a mod with parts.
    var buildDir = mods.DirOf(mods.Get("BuildA"));
    Directory.CreateDirectory(buildDir + @"\patches");
    File.WriteAllText(buildDir + @"\patches\a.json", "{\"patches\":[]}");
    var buildZip = root + @"\BuildA.zip";
    ZipFile.CreateFromDirectory(buildDir, buildZip, CompressionLevel.Fastest, true);
    Ok(mods.Inspect(buildZip) is { HasBuildables: true, InSaves: true, ChangesCode: true } && mods.Install(buildZip) is { On: true, Partial: true }, "buildables: an update keeps the mod on, only the code patches wait");
    mods.Remove("BuildA");
    File.WriteAllText(api, "VERSION = \"0.3.0\"");
    Directory.Delete(game.Mods + @"\_dump", true);
    File.WriteAllText(api, apiText);


    // Mod settings
    var sdir = game.Mods + @"\SetMod"; Directory.CreateDirectory(sdir);
    var conf = sdir + @"\config.json";
    void Manifest(string settings) => File.WriteAllText(sdir + @"\mod.json", $$"""{ "id": "SetMod", "name": "Set Mod", "version": "1.0.0", "settings": {{settings}} }""");
    string Save(string json) => Throws(() => mods.SaveSettings("SetMod", System.Text.Json.JsonDocument.Parse(json).RootElement, "en"));
    Setting Get(string key, string lang = "en") => mods.Settings("SetMod", lang).Single(s => s.Key == key);
    Manifest("""
        [ { "key": "lang", "type": "choice", "default": "auto", "label": { "en": "Language", "de": "Sprache" }, "options": [ { "value": "auto", "label": { "en": "Like the game", "de": "Wie im Spiel" } }, "de", "en" ] },
          { "key": "cable_values.ShelfLaneWidth", "type": "number", "default": 25, "min": 20, "max": 25, "step": 0.1, "unit": "cm", "label": "Lane" },
          { "key": "stacking", "type": "bool", "default": true },
          { "key": "up", "type": "key", "default": "PAGE_UP" },
          { "key": "bad1", "type": "number", "default": 5 }, { "key": "bad2", "type": "number", "default": 9, "min": 1, "max": 5 },
          { "key": "../x", "type": "bool", "default": true }, { "key": "stacking", "type": "bool", "default": false }, 7 ]
        """);
    var shipped = "{\n  // keep me\n  \"stacking\": true, // and me\n  \"cable_values\": { \"ShelfLaneWidth\": 40, \"BundleGap\": 0 },\n  \"lang\": \"auto\",\n  \"dev\": false,\n}\n";
    File.WriteAllText(conf, shipped);
    Ok(mods.Get("SetMod").HasSettings && mods.Settings("SetMod", "en").Count == 4, "settings: shows the valid ones only, dev stays hidden");
    Ok(Get("lang", "de").Label == "Sprache" && Get("lang", "de").Options[0].Label == "Wie im Spiel" && Get("lang", "fr").Label == "Language", "settings: texts in two languages, English as fallback");
    Ok(Get("cable_values.ShelfLaneWidth") is { NotAllowed: "40", Current: 25.0 }, "settings: names a value above the maximum");
    foreach (var bad1 in new[] { """{"cable_values.ShelfLaneWidth":25.1}""", """{"cable_values.ShelfLaneWidth":22.55}""", """{"cable_values.ShelfLaneWidth":"25"}""", """{"lang":"fr"}""", """{"stacking":1}""", """{"up":"NOKEY"}""", """{"dev":true}""" })
        Ok(Save(bad1) != "" && File.ReadAllText(conf) == shipped, "settings: refuses " + bad1);
    Ok(Save("""{"cable_values.ShelfLaneWidth":22.3,"lang":"de","stacking":true,"up":"PAGE_UP"}""") == "" &&
        File.ReadAllText(conf) == shipped.Replace("40", "22.3").Replace("\"auto\"", "\"de\""), "settings: saves and keeps comments, order and other values");
    Ok(Save("""{"up":"F6"}""") == "" && Get("up").Current.Equals("F6") && File.ReadAllText(conf).Contains("// keep me"), "settings: adds a missing value");
    File.Delete(conf);
    Ok(Save("""{"cable_values.ShelfLaneWidth":21}""") == "" && Get("cable_values.ShelfLaneWidth").Current.Equals(21.0), "settings: creates config.json");
    File.WriteAllText(conf, "{ oops");
    Ok(Throws(() => mods.Settings("SetMod", "en")).Contains("config.json") && Save("""{"stacking":false}""") != "" && File.ReadAllText(conf) == "{ oops", "settings: leaves a broken config.json alone");
    File.WriteAllText(conf, shipped); running = true;
    Ok(Save("""{"stacking":false}""").StartsWith("Close") && File.ReadAllText(conf) == shipped, "settings: refuses while the game runs");
    running = false;
    Manifest("\"x\"");
    Ok(!mods.Get("SetMod").HasSettings && mods.Get("SetMod").Problem == "", "settings: a wrong list does not break the mod");
    Directory.Delete(sdir, true);

    // MajinBarx's own repos
    Ok(Source.ParseList("""[{"repo":"majinbarx/Extra","author":"Nobody","mods":["X"]},{"repo":"eve/mods","author":"MajinBarx","mods":["Y"]}]""")
        is [{ Community: false, Author: "MajinBarx" }, { Community: true, Author: "eve" }], "own repos count as own mods, and nobody else can use the name");

    // ModworksDCT is MajinBarx's second account: repos may move there with a GitHub transfer
    Ok(Releases.Parse($"[{Rel("A-v1.0.0", false, "ModworksDCT/DCT-Mods")}]", Source.Own) is [{ Community: false, Author: "MajinBarx" }],
        "moved repo: a download from ModworksDCT for MajinBarx/DCT-Mods is taken");
    Ok(Releases.Parse($"[{Rel("A-v1.0.0", false, "eve/DCT-Mods")},{Rel("B-v1.0.0", false, "ModworksDCT/Other")}]", Source.Own).Count == 0,
        "moved repo: a download from a third account or another repo is refused");
    Ok(Releases.Parse($"[{Rel("A-v1.0.0", false)}]", new Source("ModworksDCT/DCT-Mods", "MajinBarx")).Count == 1
        && Releases.Parse($"[{Rel("A-v1.0.0", false, "ModworksDCT/mods")}]", new Source("amy/mods", "Amy", ["A"])).Count == 0,
        "moved repo: works both ways between the own accounts, never for community repos");
    Ok(Source.ParseList("""[{"repo":"ModworksDCT/DCT-OutdoorArea","author":"Nobody","mods":["OutdoorArea"]}]""") is [{ Community: false, Author: "MajinBarx" }],
        "moved repo: ModworksDCT counts as own, not as community");
    Ok(new Source("MajinBarx/DCT-Mods", "MajinBarx").Holds("https://github.com/ModworksDCT/DCT-Mods/releases/tag/A-v1.0.0")
        && !new Source("MajinBarx/DCT-Mods", "MajinBarx").Holds("https://github.com/eve/DCT-Mods/releases/tag/A-v1.0.0"), "moved repo: the release page opens");
    var moved = new FakeNet(new()
    {
        ["ModworksDCT/DCT-Mods/main/sources.json"] = """[{"repo":"amy/mods","author":"Amy","mods":["Cool"]}]""",
        ["repos/ModworksDCT/DCT-Mods/"] = $"[{Rel("LongerCables-v1.0.0", false, "ModworksDCT/DCT-Mods")}]",
        ["repos/amy/mods/"] = $"[{Rel("Cool-v1.0.0", false, "amy/mods")}]",
    });
    Ok((await new Releases(At("moved"), moved).Mods(true)).Mods.Select(m => $"{m.Id} {m.Community}").SequenceEqual(["LongerCables False", "Cool True"]),
        "moved repo: list and releases are found under ModworksDCT when the old address is gone");

    // What's new
    Ok(Releases.Changes("Text.\n\n**New in 0.2.0**\n\n- One thing that\n  goes on.\n- `Two` in [a file](https://x.y)\n\nStack them.\n**Fixed**\n- Three\n\n## Install\n- no\n") is ["- One thing that goes on.", "- Two in a file", "- Three"], "news: takes the changes, not the rest");
    Ok(Releases.Changes("Text.\n\nUpdate;\n\nNow with repeaters.\n") is ["Now with repeaters."] && Releases.Changes("A mod.\n\n**Status:** new and tested.\n- x").Count == 0, "news: a plain title works, a text without changes gives nothing");
    static string Note(string version, string body, bool pre = false) => Rel("A-v" + version, pre)[..^1] + ",\"body\":" + System.Text.Json.JsonSerializer.Serialize(body) + "}";
    Ok(Releases.Parse($"[{Note("2.0.0", "**New**\n- c", true)},{Note("1.9.0", "**New**\n- a")},{Note("1.10.0", "**New**\n- b")}]", Source.Own).Single() is { Version: "1.10.0", News: [{ Version: "1.10.0", Lines: ["- b"] }, { Version: "1.9.0" }] }, "news: all versions up to the offered one, newest first");
    Ok(Releases.Parse($"[{Note("1.1.0", "**New**\n- b")[..^1]},\"published_at\":\"2026-12-14T10:00:00Z\"}},{Note("1.0.0", "**New**\n- a", true)}]", Source.Own).Single().News
        is [{ Version: "1.1.0", Experimental: false } n1, { Version: "1.0.0", Experimental: true, Published.Year: 1 }] && n1.Published == new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc),
        "news: each version knows when it came out and whether it is experimental");

    // Going back to an older version
    string Dir(string id) => game.Mods + "\\" + id;
    mods.Install(MakeZip("b1.zip", ("Backy/mod.json", "{\"version\":\"1.0.0\"}"), ("Backy/main.lua", "one")));
    File.WriteAllText(Dir("Backy") + @"\config.json", "{\"old\":1}");
    Ok(!mods.Older(mods.List()).ContainsKey("Backy"), "back: nothing to go back to at first");
    mods.Install(MakeZip("b2.zip", ("Backy/mod.json", "{\"version\":\"1.1.0\"}"), ("Backy/main.lua", "two"), ("Backy/patches/a.json", "{\"patches\":[]}")));
    File.WriteAllText(Dir("Backy") + @"\config.json", "{\"new\":1}");
    mods.Approve("Backy"); mods.SetOn("Backy", true);
    Ok(mods.Older(mods.List())["Backy"].Version == "1.0.0", "back: offers the version before the update");
    running = true; Ok(Throws(() => mods.GoBack("Backy")).StartsWith("Close"), "back: not while the game runs"); running = false;
    Ok(mods.GoBack("Backy") is { Version: "1.0.0", On: true, ChangesCode: false } && File.ReadAllText(Dir("Backy") + @"\main.lua") == "one" && File.ReadAllText(Dir("Backy") + @"\config.json").Contains("old"), "back: brings files and settings of that version");
    Ok(!mods.Older(mods.List()).ContainsKey("Backy") && Directory.GetDirectories(env.RemovedDir, "Backy-*").Any(d => File.Exists(d + @"\main.lua") && File.ReadAllText(d + @"\main.lua") == "two"), "back: a newer version is kept, but not offered as older");
    mods.Install(root + @"\b2.zip"); mods.Approve("Backy"); mods.SetOn("Backy", true);
    mods.Install(MakeZip("b3.zip", ("Backy/mod.json", "{\"version\":\"1.2.0\"}"), ("Backy/main.lua", "three")));
    Ok(mods.GoBack("Backy") is { Version: "1.1.0", On: false, Approved: false }, "back: game code needs permission again");

    // How the last game went
    var report = new Report(env, game);
    Directory.CreateDirectory(Dir("Good")); File.WriteAllText(Dir("Good") + @"\mod.json", "{\"id\":\"Good\",\"name\":\"Good Mod\",\"version\":\"1.0.0\"}");
    void WriteLog(string text) { File.WriteAllText(game.Log, text); File.SetLastWriteTimeUtc(game.Log, DateTime.UtcNow.AddSeconds(5)); }
    File.Delete(game.Log);
    Ok(report.Last(mods.List()) == null, "report: nothing before the first game");
    var begin = DateTime.Now.AddMinutes(-1).ToString("yyyy-MM-dd HH:mm:ss");
    string L(string text) => $"[{begin}.1234567] {text}\n";
    string K(string text) => L("[Lua] [DCTModKit] " + text);
    WriteLog(L("UE4SS - v4.0.0") + K("ERROR: [Good] from an earlier load") + K("DCT ModKit 0.4.0 starting, mods folder: x") + L("FArchiveState::ArIsError = 0x29")
        + K("ERROR: [Good] main.lua: line 4\nstack one\nstack two") + K("ERROR: [Good] timer: oops") + K("ERROR: [Good] timer: oops") + K("loaded Good 1.0.0 (0 tweaks)")
        + K("ERROR: mod 'Good' failed in event 'x': bad") + K("ERROR: mod 'Gone' not loaded: x") + K("WARN: [Good] wants to change game code") + K("[Good] my own error")
        + K($"ERROR: deliveries: {game.Root.Replace('\\', '/')}/DCTMods/a.lua C:\\Users\\Jane Doe\\x"));
    var ran = report.Last(mods.List());
    Ok(ran is { Crashed: false, Errors: [{ Id: "Good", Name: "Good Mod", Messages: ["main.lua: line 4\nstack one\nstack two", "timer: oops (x2)", "mod 'Good' failed in event 'x': bad"] }, { Id: "", Messages.Count: 1 }] },
        "report: errors since the last start, per mod, equal ones once, nothing about mods that are gone");
    var sent = report.Text("9.9.9", mods.List());
    Ok(sent.Contains("- Good 1.0.0\n") && sent.Contains("Backy 1.1.0 (off)") && sent.Contains("(x2)") && sent.Contains("deliveries: DCTMods/a.lua <user>\\x") && !sent.Contains("Jane") && !sent.Contains(game.Root), "report: text with mods and errors, without private folders");
    Lang.Use("de"); Ok(report.Text("9.9.9", mods.List()) == sent, "report: always in English"); Lang.Use("en");
    var crash = Path.Combine(Path.GetDirectoryName(env.SavesDir)!, "Crashes", "UECC-Windows-1");
    Directory.CreateDirectory(crash); File.WriteAllText(crash + @"\CrashContext.runtime-xml", "<CrashType>Ensure</CrashType>");
    Ok(report.Last(mods.List()) is { Crashed: false }, "report: an ensure is no crash");
    File.WriteAllText(crash + @"\CrashContext.runtime-xml", "<CrashType>GPUCrash</CrashType>");
    Ok(report.Last(mods.List()) is { Crashed: true }, "report: sees a crash after the start");
    Directory.SetCreationTime(crash, DateTime.Now.AddDays(-1));
    Ok(report.Last(mods.List()) is { Crashed: false }, "report: an older crash does not count");
    File.SetLastWriteTimeUtc(game.Log, DateTime.UtcNow.AddSeconds(-3));
    mods.Install(MakeZip("g2.zip", ("Good/mod.json", "{\"id\":\"Good\",\"version\":\"1.1.0\"}")));
    Ok(report.Last(mods.List())!.Errors.All(e => e.Id != "Good"), "report: old errors are gone after an update");
    WriteLog(L("UE4SS - v4.0.0")); Ok(report.Last(mods.List()) == null, "report: a game without the ModKit has none");

    // Removing everything and bringing it back
    var resets = new Resets(env, backups);
    Directory.CreateDirectory(game.LuaMods + @"\Foreign"); File.WriteAllText(game.LuaMods + @"\Foreign\main.lua", "x");
    File.SetAttributes(game.LuaMods + @"\Foreign\main.lua", FileAttributes.ReadOnly);
    string Tree(string dir) => string.Join("\n", Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => f[dir.Length..] + " " + (File.Exists(f) ? Util.Sha256(f) : "")));
    var (treeBefore, savesBefore, backupsBefore, modsBefore) = (Tree(game.Root), Tree(env.SavesDir), backups.List().Count, mods.List().Count);
    running = true; Ok(Throws(() => resets.Create(game)).StartsWith("Close") && Tree(game.Root) == treeBefore, "reset: not while the game runs"); running = false;
    mcp = 1; Ok(Throws(() => resets.Create(game)).StartsWith("An AI assistant") && Tree(game.Root) == treeBefore, "reset: not while an AI assistant uses the ModKit"); mcp = 0;
    using (File.Open(game.LuaMods + @"\mods.txt", FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        var refused = false;
        try { resets.Create(game); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { refused = true; }
        Ok(refused && resets.List(game).Count == 0 && !Directory.EnumerateDirectories(env.ResetsDir).Any(), "reset: a file in use stops it");
    }
    Ok(Tree(game.Root) == treeBefore, "reset: and then nothing is changed");
    Ok(resets.Create(game) && Directory.EnumerateFiles(game.Root, "*", SearchOption.AllDirectories).Single().EndsWith("AITycoon-Win64-Shipping.exe") && !Directory.Exists(game.Mods) && !Directory.Exists(game.Ue4ss), "reset: only the game is left");
    Ok(Tree(env.SavesDir) == savesBefore && backups.List().Count == backupsBefore + 2, "reset: saves stay and are backed up");
    Ok(Installer.Ue4ssState(game).State == "missing" && Installer.ModKitState(game).State == "missing" && mods.List().Count == 0 && Throws(() => resets.Create(game)).StartsWith("There are no"), "reset: nothing left to remove");
    Ok(resets.List(game) is [var one] && one.Mods == modsBefore && resets.List(new Game(root)).Count == 0, "reset: can be undone, only for this game folder");
    await inst.Install(game, _ => { });
    mods.Install(root + @"\b1.zip");
    resets.Restore(game, resets.List(game)[0].Id);
    Ok(Tree(game.Root) == treeBefore, "reset: everything comes back exactly as it was");
    Ok(resets.List(game).Count == 0 && Directory.GetDirectories(env.ResetsDir).Any(d => d.EndsWith(" replaced") && File.Exists(d + @"\DCTMods\Backy\mod.json")), "reset: what was installed in between is kept");
    File.SetAttributes(game.LuaMods + @"\Foreign\main.lua", FileAttributes.Normal);
    Directory.Delete(game.LuaMods + @"\Foreign", true);
    foreach (var id in new[] { "Backy", "Good" }) mods.Remove(id);

    // Helper scripts in tools/ stay out of the game
    mods.Install(MakeZip("tools.zip", ("Tooly/mod.json", "{\"id\":\"Tooly\",\"version\":\"1.0.0\"}"), ("Tooly/main.lua", ""), ("Tooly/Tools/build.ps1", "x"), ("Tooly/tools/a/b.js", "x"), ("Tooly/toolsx/keep.txt", "x"), ("Tooly/src/tools/keep.txt", "x")));
    Ok(!Directory.Exists(Dir("Tooly") + @"\Tools") && File.Exists(Dir("Tooly") + @"\toolsx\keep.txt") && File.Exists(Dir("Tooly") + @"\src\tools\keep.txt") && File.Exists(Dir("Tooly") + @"\main.lua"), "install: leaves out tools/, keeps everything else");
    mods.Remove("Tooly");

    // Profiles
    var profiles = new Profiles(env, game, mods, backups);
    var pfile = game.Mods + @"\profiles.json";
    void Make(string id, string extra = "", params (string File, string Text)[] files)
    {
        foreach (var (f, x) in files.Append(("mod.json", $"{{\"id\":\"{id}\",\"version\":\"1.0.0\"{extra}}}")))
        { Directory.CreateDirectory(Path.GetDirectoryName(Dir(id) + "/" + f)!); File.WriteAllText(Dir(id) + "/" + f, x); }
    }
    string Conf(string id) => File.Exists(Dir(id) + @"\config.json") ? File.ReadAllText(Dir(id) + @"\config.json") : "none";
    string Ons() => string.Join(",", mods.List().Where(m => m.On && m.Id.StartsWith('P')).Select(m => m.Id));
    string Id(string name) => profiles.List(mods.List())!.Value.All.Single(p => p.Name == name).Id;
    Make("PA", "", ("main.lua", "")); Make("PB", "", ("main.lua", "")); Make("PParts", "", ("parts/a.json", "{}")); Make("PCode", "", ("patches/a.json", "{}"), ("main.lua", ""));
    mods.Approve("PCode");
    File.WriteAllText(orderFile, "# my group\nPB\nPA\nPParts\n-PCode\n");
    File.WriteAllText(Dir("PA") + @"\config.json", "{ // mine\n \"speed\": 1 }");
    Ok(profiles.List(mods.List()) == null && !File.Exists(pfile), "profiles: none at first");
    var solo = Tree(game.Mods);
    running = true; Ok(Throws(() => profiles.Create("Co-op", false)).StartsWith("Close") && Tree(game.Mods) == solo, "profiles: not while the game runs"); running = false;
    Ok(Throws(() => profiles.Create("  ", false)).StartsWith("Give") && Throws(() => profiles.Create("default", false)).StartsWith("There is already") && Throws(() => profiles.Create(new string('x', 41), false)).Contains("40") && !File.Exists(pfile), "profiles: names are checked");
    Ok(profiles.Create(" Co-op ", false) is { Name: "Co-op", Saved: false, Ask.Count: 0 }, "profiles: the first one");
    Ok(profiles.List(mods.List()) is { Active: "2", All: [{ Name: "Default" }, { Name: "Co-op" }] }, "profiles: what was there becomes Default");
    File.Move(pfile, root + @"\p.json"); Ok(Tree(game.Mods) == solo, "profiles: a copy changes nothing in the game"); File.Move(root + @"\p.json", pfile);
    mods.SetOn("PA", false); mods.SetOn("PCode", true); mods.MoveUp("PA");
    File.WriteAllText(Dir("PA") + @"\config.json", "{\"speed\":9}"); File.WriteAllText(Dir("PB") + @"\config.json", "{}");
    var coop = File.ReadAllText(orderFile);
    var count0 = backups.List().Count;
    profiles.Switch(Id("Default"));
    File.Move(pfile, root + @"\p.json"); Ok(Tree(game.Mods) == solo, "profiles: on/off, order, comments and settings come back exactly"); File.Move(root + @"\p.json", pfile);
    Ok(profiles.Switch(Id("Co-op")) is { Saved: false } && File.ReadAllText(orderFile) == coop && Conf("PA") == "{\"speed\":9}" && Conf("PB") == "{}" && Ons() == "PB,PParts,PCode", "profiles: and the other way round");
    Ok(backups.List().Count == count0, "profiles: no backup if no parts are lost");

    var onBefore = mods.List().Count(m => m.On);
    Ok(profiles.Create("Empty", true) is { Saved: true } && Ons() == "" && mods.List().Count(m => m.On) == 0 && Conf("PA") == "{\"speed\":9}", "profiles: can start with all mods off");
    Ok(backups.List()[0].Reason == "Before switching to the profile Empty", "profiles: saves are backed up before parts go off");
    Ok(profiles.List(mods.List())!.Value.All.Single(p => p.Name == "Co-op") is { LosesParts.Count: 0 } co && co.On == onBefore, "profiles: shows how many mods are on");
    Make("PNew", "", ("main.lua", ""));
    Ok(Ons() == "PNew", "profiles: a new mod is on where it was added");
    // New game code needs a new permission, in every profile.
    File.WriteAllText(game.Mods + @"\code_patches.txt", "# none\n");
    Ok(profiles.Switch(Id("Co-op")) is { Ask: ["PCode"] } && Ons() == "PB,PParts", "profiles: mods without permission and unknown mods stay off");
    Ok(!File.ReadAllText(game.Mods + @"\code_patches.txt").Contains("PCode"), "profiles: never gives a permission");
    Ok(profiles.List(mods.List())!.Value.All.Single(p => p.Name == "Empty").LosesParts is ["PParts"], "profiles: knows which mods with parts would go off");
    File.WriteAllText(orderFile, "PCode\nPB\nPParts\n-PA\n-PNew\n");
    Ok(mods.Get("PCode").Partial && profiles.Switch(Id("Default")) is { Ask.Count: 0 } && profiles.Switch(Id("Co-op")) is { Ask.Count: 0 } && mods.Get("PCode").Partial, "profiles: what ran without its patches does so again");

    // Removed here, installed again elsewhere
    File.WriteAllText(Dir("PB") + @"\config.json", "{\"keep\":1}"); profiles.Switch(Id("Default")); profiles.Switch(Id("Co-op"));
    mods.Remove("PB"); profiles.Switch(Id("Default")); Make("PB", "", ("main.lua", "")); profiles.Switch(Id("Co-op"));
    Ok(!mods.Get("PB").On && Conf("PB") == "{\"keep\":1}", "profiles: a mod removed in one profile stays off there, its settings are kept");

    // A file in use
    var mid = Tree(game.Mods);
    using (File.Open(orderFile, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        var stopped = false;
        try { profiles.Switch(Id("Default")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { stopped = true; }
        Ok(stopped, "profiles: a file in use stops the switch");
    }
    foreach (var f in Directory.EnumerateFiles(game.Mods, "*.tmp", SearchOption.AllDirectories)) File.Delete(f);
    Ok(Tree(game.Mods) == mid, "profiles: and then nothing is changed");

    Ok(Throws(() => profiles.Delete(Id("Co-op"))).StartsWith("Switch") && Throws(() => profiles.Rename(Id("Co-op"), "EMPTY")).StartsWith("There is already"), "profiles: the active one can't be deleted, names stay unique");
    profiles.Rename(Id("Co-op"), "CO-OP"); profiles.Delete(Id("Empty"));
    Ok(Tree(game.Mods).Split('\n').Where(l => !l.Contains("profiles.json")).SequenceEqual(mid.Split('\n').Where(l => !l.Contains("profiles.json"))) && profiles.List(mods.List()) is { All: [{ Name: "Default" }, { Name: "CO-OP" }] }, "profiles: rename and delete only touch the list");
    Ok(Throws(() => profiles.Switch("77")).StartsWith("This profile"), "profiles: unknown profile");
    File.Copy(pfile, root + @"\p.json", true);
    foreach (var broken in new[] { "{", "null", "[]", "{\"active\":\"9\",\"profiles\":[]}", "{\"active\":\"1\",\"profiles\":[null]}", "{\"active\":\"1\"}" })
    {
        File.WriteAllText(pfile, broken);
        Ok(Throws(() => profiles.Create("X", false)).Contains("profiles.json") && File.ReadAllText(pfile) == broken, "profiles: a damaged file is named and kept: " + broken);
    }
    File.Delete(pfile);
    foreach (var id in new[] { "PA", "PB", "PParts", "PCode", "PNew" }) mods.Remove(id);

    // Changes applied in one go (1.0.0)
    void Mk(string id, string more = "")
    {
        Directory.CreateDirectory(game.Mods + $@"\{id}");
        File.WriteAllText(game.Mods + $@"\{id}\mod.json", $"{{\"id\":\"{id}\",\"version\":\"1.0.0\"{more}}}");
        File.WriteAllText(game.Mods + $@"\{id}\main.lua", "");
    }
    Mk("QA"); Mk("QB", ",\"requires\":{\"QA\":\"1.0.0\",\"bad id\":\"\"},\"multiplayer\":\"any\""); Mk("QC", ",\"settings\":[{\"key\":\"speed\",\"type\":\"number\",\"default\":1,\"min\":1,\"max\":5}]");
    Directory.CreateDirectory(game.Mods + @"\QB\parts"); File.WriteAllText(game.Mods + @"\QB\parts\a.json", "{}");
    File.WriteAllText(game.Mods + @"\QC\config.json", "{\"speed\":3}");
    var lo = game.Mods + @"\load_order.txt";
    File.WriteAllText(lo, "# mine\r\n" + File.ReadAllText(lo));
    Ok(mods.Get("QB") is { Multiplayer: "any", Requires.Count: 1 } && mods.Get("QB").Requires["QA"] == "1.0.0" && mods.Get("QA").Multiplayer == "host_only", "mod.json: requires and multiplayer are read");
    Mk("QD", ",\"coop\":\"not_supported\""); Mk("QE", ",\"coop\":\"testing\""); Mk("QF", ",\"coop\":5");
    Ok(mods.Get("QD").Coop == Coop.NotSupported && mods.Get("QE").Coop == Coop.Testing && mods.Get("QF") is { Coop: "", Blocked: false } && mods.Get("QA").Coop == "", "mod.json: the co-op state is read, anything else is ignored");
    Ok(ModFolder.RequiresOf(System.Text.Json.JsonDocument.Parse("{\"requires\":{\"QA\":\"\",\"QX\":\" \"}}").RootElement) is { Count: 2 } any && any["QA"] == "" && any["QX"] == "", "mod.json: an empty version in requires means any version");
    var ids = mods.List().Where(m => ModFolder.IsId(m.Id)).Select(m => m.Id).Distinct().ToList();
    var wantOrder = ids.Where(i => i is not ("QA" or "QB" or "QC")).Prepend("QA").Prepend("QB").Prepend("QC").ToList();
    var loBefore = File.ReadAllText(lo);
    Ok(Throws(() => mods.Apply(new Dictionary<string, bool>(), wantOrder.Skip(1).ToList())).Contains("changed") && File.ReadAllText(lo) == loBefore, "apply: refuses an order that misses a mod");
    Mk("QP"); Directory.CreateDirectory(game.Mods + @"\QP\patches"); File.WriteAllText(game.Mods + @"\QP\patches\a.json", "{}");
    mods.SetOn("QP", false);
    Ok(Throws(() => mods.Apply(new Dictionary<string, bool> { ["QA"] = false, ["QP"] = true }, null)).Contains("permission") && mods.Get("QA").On, "apply: checks permissions before writing anything");
    mods.Remove("QP");
    ids = mods.List().Where(m => ModFolder.IsId(m.Id)).Select(m => m.Id).Distinct().ToList();
    wantOrder = ids.Where(i => i is not ("QA" or "QB" or "QC")).Prepend("QA").Prepend("QB").Prepend("QC").ToList();
    Ok(mods.GoesOffFromSaves(new Dictionary<string, bool> { ["QB"] = false, ["QA"] = false }).Select(m => m.Id).SequenceEqual(["QB"]), "apply: knows which mods take something out of the saves");
    mods.Apply(new Dictionary<string, bool> { ["QA"] = false }, wantOrder);
    Ok(mods.List().Where(m => ModFolder.IsId(m.Id)).Select(m => m.Id).Distinct().SequenceEqual(wantOrder) && !mods.Get("QA").On && File.ReadAllText(lo).StartsWith("# mine\r\n"), "apply: order and on/off in one step, comments stay");
    mods.Apply(new Dictionary<string, bool> { ["QA"] = true }, null);

    // Profile codes
    var pcode = profiles.Code("");
    Ok(pcode.StartsWith("MRL1-") && !pcode.Contains(root, StringComparison.OrdinalIgnoreCase) && pcode.Length < 2000, "profile code: short and without paths: " + pcode.Length);
    File.WriteAllText(game.Mods + @"\QC\config.json", "{\"speed\":5}");
    mods.Apply(new Dictionary<string, bool> { ["QA"] = false }, null);
    var qa = mods.Remove("QA");
    var imported = profiles.Import(" " + pcode[..20] + "\r\n" + pcode[20..]);
    Ok(imported is { Name: "Default 2" } && imported.Missing!.Select(m => m.Id).SequenceEqual(["QA"]) && imported.Missing![0] is { On: true, Version: "1.0.0" }, "profile code: makes a profile and names missing mods");
    Ok(File.ReadAllText(game.Mods + @"\QC\config.json").Contains("3") && mods.List().Where(m => ModFolder.IsId(m.Id)).Select(m => m.Id).Distinct().SequenceEqual(wantOrder.Where(i => i != "QA")), "profile code: settings and order come along");
    Ok(profiles.List(mods.List())!.Value.All.Count == 2, "profile code: the old mods are kept as a profile");
    Ok(Throws(() => profiles.Import("hello")).Contains("MRL1-") && Throws(() => profiles.Import("MRL1-abc")).Contains("not complete") && profiles.List(mods.List())!.Value.All.Count == 2, "profile code: refuses text that is not a code");
    Ok(profiles.Code("1").StartsWith("MRL1-"), "profile code: also for a profile that is not active");
    File.Delete(pfile);
    Util.CopyDir(qa, game.Mods + @"\QA"); Directory.Delete(qa, true);
    foreach (var id in new[] { "QA", "QB", "QC" }) mods.Remove(id);

    // Daily backup and options
    var daily = new Backups(At("daily"));
    Ok(daily.Daily() == null, "daily backup: not when there is one from today");
    var other = new Env { DataDir = root + @"\opt", DocumentsDir = root + @"\docs2", SavesDir = env.SavesDir };
    Ok(new Backups(other).Daily() is { Reason: "Daily backup" } && new Backups(other).Daily() == null, "daily backup: once a day");
    Ok(Options.Load(other) is { DailyBackup: true, CloseOnPlay: false }, "options: defaults");
    new Options(false, true).Save(other);
    Ok(Options.Load(other) is { DailyBackup: false, CloseOnPlay: true }, "options: are remembered");
    File.WriteAllText(root + @"\opt\options.json", "{oops");
    Ok(Options.Load(other) == new Options(), "options: a broken file means defaults");

    // Release data: downloads, date and game build
    var relJson = """
        [{"tag_name":"X-v1.1.0","published_at":"2026-12-14T10:00:00Z","body":"New stuff.\n\n**Game build:** 27393617, 27400000\n\n## New\n- faster\n- Game build: 27393617","assets":[{"name":"X-v1.1.0.zip","size":1,"download_count":7,"digest":"sha256:%H","browser_download_url":"https://github.com/MajinBarx/DCT-Mods/releases/download/x"},{"name":"X-v1.1.0-src.zip","size":1,"download_count":100,"digest":"sha256:%H","browser_download_url":"https://github.com/MajinBarx/DCT-Mods/releases/download/y"}]},
         {"tag_name":"X-v1.0.0","published_at":"2026-12-01T10:00:00Z","body":"Old.","assets":[{"name":"X-v1.0.0.zip","size":1,"download_count":5,"digest":"sha256:%H","browser_download_url":"https://github.com/MajinBarx/DCT-Mods/releases/download/z"}]},
         {"tag_name":"Y-v1.0.0","body":"Tested with game build 1234","assets":[{"name":"Y-v1.0.0.zip","size":1,"download_count":3,"digest":"sha256:%H","browser_download_url":"https://github.com/MajinBarx/DCT-Mods/releases/download/w"}]}]
        """.Replace("%H", new string('a', 64));
    var parsed = Releases.Parse(relJson, Source.Own).ToDictionary(r => r.Id);
    Ok(parsed["X"] is { Version: "1.1.0", Downloads: 12, Summary: "New stuff." } && parsed["X"].Builds.SequenceEqual(["27393617", "27400000"]) && parsed["X"].Published == new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc), "releases: downloads of all versions, date and game builds");
    Ok(parsed["X"].News![0].Lines.SequenceEqual(["- faster"]) && parsed["Y"] is { Downloads: 3, Summary: "" } && parsed["Y"].Builds.SequenceEqual(["1234"]), "releases: the build line is not part of the text");
    string CoopOf(string line) => Releases.Parse(relJson.Replace("New stuff.", "New stuff.\\n" + line), Source.Own).Single(r => r.Id == "X").Coop;
    Ok(new[] { "Co-op: working", "**Co-op:** works", "- coop: Supported." }.All(l => CoopOf(l) == Coop.Working) && new[] { "Co-op: testing", "Co-op: in testing" }.All(l => CoopOf(l) == Coop.Testing)
        && new[] { "Co-op: not supported", "**Co-op: not_supported**", "Co-op: unsupported" }.All(l => CoopOf(l) == Coop.NotSupported), "co-op: the three states are read from a line of the release text");
    Ok(new[] { "", "Co-op: every player needs this mod", "Tested in co-op.", "Co-op: update together", "Co-op works", "Co-op:" }.All(l => CoopOf(l) == ""), "co-op: other sentences about it say nothing");
    var coopText = Releases.Parse(relJson.Replace("New stuff.", "Co-op: working\\nNew stuff.").Replace("- faster", "- faster\\n- Co-op: working"), Source.Own).Single(r => r.Id == "X");
    Ok(coopText is { Summary: "New stuff.", Coop: Coop.Working } && coopText.News![0].Lines.SequenceEqual(["- faster"]), "co-op: the line is not part of the text");
    Ok(game.Build == "", "game build: empty without Steam's file");
    File.WriteAllText(lib + @"\steamapps\appmanifest_5458740.acf", "\"AppState\"\n{\n\t\"appid\"\t\t\"5458740\"\n\t\"buildid\"\t\t\"27393617\"\n}\n");
    Ok(game.Build == "27393617", "game build: read from Steam's appmanifest");
    File.Delete(lib + @"\steamapps\appmanifest_5458740.acf");

    // Language
    var src = Path.Combine(Path.GetDirectoryName(Here())!, "..", "src");
    var used = new HashSet<string>();
    foreach (var f in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories).Where(f => (f.EndsWith(".cs") || f.EndsWith("app.js")) && !f.Contains(@"\obj\") && !f.Contains(@"\bin\")))
        foreach (Match m in Regex.Matches(File.ReadAllText(f), """\b[tT]\("(?<t>(?:[^"\\\n]|\\.)*)"|\bF\(\$"(?<f>(?:\{(?:[^{}]|"[^"]*")*\}|[^"\\\n{}]|\\.)*)"\)|\bCreate\("(?<t>(?:[^"\\\n]|\\.)*)"\)"""))
        {
            var i = 0;
            var text = m.Groups["f"].Success ? Regex.Replace(m.Groups["f"].Value, @"\{[^{}]*\}", _ => $"{{{i++}}}") : m.Groups["t"].Value;
            used.Add(Regex.Unescape(text.Replace(@"\""", "\"")));
        }
    Ok(Lang.All.Count >= 2 && used.Count > 290, $"language: {used.Count} texts found in the code");
    foreach (var code in Lang.All.Keys.Where(k => k != "en"))
    {
        Lang.Use(code);
        var missing = used.Where(u => !Lang.Texts.ContainsKey(u)).Concat(Lang.Texts.Keys.Where(k => k != "_name" && !used.Contains(k))).ToList();
        Ok(missing.Count == 0, $"language {code}: complete, nothing left over {string.Join(" | ", missing)}");
        static string Slots(string x) => string.Join(",", Regex.Matches(x, @"\{\d\}").Select(m => m.Value).Distinct().Order());
        Ok(Lang.Texts.All(t => Slots(t.Key) == Slots(t.Value) && t.Value.Trim() != ""), $"language {code}: every value has its place");
    }
    Lang.Save(env, "de");
    Ok(Throws(() => mods.Get("Nope")) == "Dieser Mod ist nicht mehr installiert.", "language: errors are translated");
    Ok(Backups.ReasonText("Before allowing Cool") == "Bevor Cool erlaubt wurde" && Backups.ReasonText("Before turning off Cool") == "Bevor Cool ausgeschaltet wurde" && Backups.ReasonText("Before removing Cool") == "Bevor Cool entfernt wurde" && Backups.ReasonText("My own words") == "My own words" && File.ReadAllText(Path.Combine(env.BackupsDir, first.Id, "reason.txt")).StartsWith("Before"), "language: backup reasons are stored in English");
    Lang.Use("en"); Lang.Load(env);
    Ok(Lang.Shown == "de" && Lang.Chosen == "de" && Lang.ForMods == "de", "language: the choice is remembered");
    static string Says(string body, string lang)
    {
        Lang.Use(lang);
        return Releases.Parse(System.Text.Json.JsonSerializer.Serialize(new[] { new { tag_name = "X-v1.0.0", body, assets = new[] { new { name = "X-v1.0.0.zip", size = 1, digest = "sha256:" + new string('0', 64), browser_download_url = "https://github.com/MajinBarx/DCT-Mods/releases/download/x" } } } }), Source.Own).Single().Summary;
    }
    var both = "More cables.\r\n\r\n**DE:** Mehr Kabel: viel mehr.\r\n\r\nInstall: unzip.";
    Ok(Says(both, "de") == "Mehr Kabel: viel mehr." && Says(both, "en") == "More cables.", "descriptions: release text in two languages");
    Ok(Says("DE: Mehr Kabel.\nMore cables.", "en") == "More cables." && Says("DE: Mehr.\nEN: More.", "en") == "More." && Says("- DE: Mehr.\nMore.", "de") == "Mehr.", "descriptions: the order does not matter");
    Ok(Says("More cables.\nDE:\nNote: x", "de") == "More cables." && Says("UI: nicer buttons.", "de") == "UI: nicer buttons.", "descriptions: English if there is no German text");
    Directory.CreateDirectory(game.Mods + @"\TwoLang");
    void Two(string more) => File.WriteAllText(game.Mods + @"\TwoLang\mod.json", $$"""{ "author": "x", "description": "Hello"{{more}} }""");
    string Shows(string lang) { Lang.Use(lang); return mods.Get("TwoLang").Description; }
    Two(""", "descriptions": { "de": "Hallo" }""");
    Ok(Shows("de") == "Hallo" && Shows("en") == "Hello", "descriptions: mod.json in two languages");
    foreach (var wrong in new[] { "", """, "descriptions": "Hallo" """, """, "descriptions": { "de": 5 }""", """, "descriptions": { "de": " " }""" })
    {
        Two(wrong);
        Ok(Shows("de") == "Hello", "descriptions: falls back to English" + wrong);
    }
    Two(""", "descriptions": "Hallo" """); Lang.Use("en");
    Ok(mods.Get("TwoLang") is { Blocked: false }, "descriptions: a wrong field does not block the mod");
    Directory.Delete(game.Mods + @"\TwoLang", true);
    Lang.Save(env, "xx");
    Ok(Lang.Chosen == "auto" && Lang.Shown == (Lang.All.ContainsKey(Lang.Windows) ? Lang.Windows : "en") && Lang.ForMods == Lang.Windows, "language: anything unknown follows Windows");
    Lang.Save(env, "en");
    Ok(Throws(() => mods.Get("Nope")) == "This mod is no longer installed.", "language: back to English");

    // Launcher updates
    string Exe(string tag, bool pre, string name = "DCT-Launcher.exe", string repo = "DCT-Launcher") => $$"""{"tag_name":"{{tag}}","prerelease":{{(pre ? "true" : "false")}},"draft":false,"name":"x","assets":[{"name":"{{name}}","size":7,"digest":"sha256:{{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("new exe"u8))}}","browser_download_url":"https://github.com/MajinBarx/{{repo}}/releases/download/{{tag}}/{{name}}"}]}""";
    Ok(Releases.ParseLauncher($"[{Exe("v0.9.0", true)},{Exe("v0.10.0", true)}]")?.Version == "0.10.0", "launcher: offers the newest pre-release while there is nothing else");
    Ok(Releases.ParseLauncher($"[{Exe("v1.1.0", true)},{Exe("v1.0.0", false)}]")?.Version == "1.0.0", "launcher: prefers a finished version");
    Ok(Releases.ParseLauncher($"[{Exe("v2.0.0", false, "Other.exe")},{Exe("v2.0.0", false, repo: "Elsewhere")}]") == null, "launcher: ignores other files and other repos");
    Ok(Releases.ParseLauncher($"[{Exe("v1.0.0", false, "ModRack-Launcher.exe")},{Exe("v1.0.0", false)}]") is { Version: "1.0.0" } twoNames && twoNames.Url.EndsWith("/ModRack-Launcher.exe")
        && Releases.ParseLauncher($"[{Exe("v1.1.0", false, "ModRack-Launcher.exe")},{Exe("v1.0.0", false)}]")?.Version == "1.1.0"
        && Releases.ParseLauncher($"[{Exe("v1.0.0", false)}]")?.Version == "1.0.0", "launcher: takes ModRack-Launcher.exe, and DCT-Launcher.exe from older releases");
    string MovedExe(string tag, string name) => Exe(tag, false, name).Replace("github.com/MajinBarx/DCT-Launcher/", "github.com/ModworksDCT/DCT-Launcher/");
    Ok(Releases.ParseLauncher($"[{MovedExe("v1.0.1", "ModRack-Launcher.exe")}]") is { Version: "1.0.1" } movedNew && movedNew.Url.StartsWith("https://github.com/ModworksDCT/DCT-Launcher/releases/download/")
        && Releases.ParseLauncher($"[{MovedExe("v1.0.1", "DCT-Launcher.exe")}]")?.Version == "1.0.1"
        && Releases.ParseLauncher($"[{Exe("v1.0.1", false).Replace("github.com/MajinBarx/", "github.com/eve/")}]") == null,
        "moved launcher: both exe names under ModworksDCT/DCT-Launcher are taken, other accounts are not");
    var movedNet = new Dictionary<string, string> { ["api.github.com/repos/ModworksDCT/DCT-Launcher/"] = $"[{MovedExe("v9.0.0", "ModRack-Launcher.exe")},{MovedExe("v9.0.0", "DCT-Launcher.exe")}]", ["ModworksDCT/DCT-Launcher/releases/download/v9.0.0/ModRack-Launcher.exe"] = "new exe" };
    var movedUpd = new Releases(At("data8m"), new FakeNet(movedNet));
    var movedLatest = await movedUpd.Launcher(true);
    Ok(movedLatest is { Version: "9.0.0" } && File.ReadAllText(await movedUpd.Download(movedLatest)) == "new exe",
        "moved launcher: found, offered and downloaded from ModworksDCT when MajinBarx/DCT-Launcher is gone");
    var parent = Path.Combine(root, "folders");
    Directory.CreateDirectory(Path.Combine(parent, "DCT Launcher", "Backups"));
    Ok(Env.Renamed(parent) == Path.Combine(parent, "ModRack Launcher") && Directory.Exists(Path.Combine(parent, "ModRack Launcher", "Backups")) && !Directory.Exists(Path.Combine(parent, "DCT Launcher")),
        "folders: DCT Launcher is renamed to ModRack Launcher once, with everything in it");
    Directory.CreateDirectory(Path.Combine(parent, "DCT Launcher"));
    Ok(Env.Renamed(parent) == Path.Combine(parent, "ModRack Launcher") && Directory.Exists(Path.Combine(parent, "DCT Launcher")), "folders: an existing ModRack Launcher folder wins, nothing is merged");
    var lockedParent = Path.Combine(root, "folders2");
    Directory.CreateDirectory(Path.Combine(lockedParent, "DCT Launcher"));
    string usedFolder;
    using (File.Open(Path.Combine(lockedParent, "DCT Launcher", "open.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None)) usedFolder = Env.Renamed(lockedParent);
    Ok(usedFolder == Path.Combine(lockedParent, "DCT Launcher"), "folders: if renaming fails, the old folder is used");
    var upNet = new Dictionary<string, string> { ["api.github.com/repos/MajinBarx/DCT-Launcher/"] = $"[{Exe("v9.0.0", true, "ModRack-Launcher.exe")}]", ["/v9.0.0/ModRack-Launcher.exe"] = "new exe" };
    var upd = new Releases(At("data8"), new FakeNet(upNet));
    var newExe = await upd.Download((await upd.Launcher(true))!);
    Ok(newExe.EndsWith(".exe") && File.ReadAllText(newExe) == "new exe", "launcher: downloads the new version");
    upd.RemoveOldLaunchers();
    Ok(!File.Exists(newExe) && Directory.EnumerateFiles(Path.GetDirectoryName(newExe)!).Any(), "launcher: removes the download afterwards, keeps the rest");
    upNet["/v9.0.0/ModRack-Launcher.exe"] = "evil exe";
    Ok((await ThrowsAsync(async () => await upd.Download((await upd.Launcher(false))!))).Contains("damaged") && !Directory.EnumerateFiles(Path.GetDirectoryName(newExe)!, "*.exe*").Any(), "launcher: refuses a changed download");

    Ok(noApi.Refused == 0, "the tests don't use GitHub's API");

    // Repair and removal
    File.Delete(game.ModKit + @"\Scripts\main.lua");
    File.Delete(game.Win64 + @"\dwmapi.dll");
    File.AppendAllText(game.Ue4ss + @"\UE4SS-settings.ini", "; mine");
    await inst.Install(game, _ => { });
    Ok(Installer.ModKitState(game).State == "ok" && Installer.Ue4ssState(game).State == "ok" && File.ReadAllText(game.Ue4ss + @"\UE4SS-settings.ini").EndsWith("; mine"), "repair restores both, keeps settings");
    var count = mods.List().Count;
    Directory.CreateDirectory(game.LuaMods + @"\Foreign"); File.WriteAllText(game.LuaMods + @"\Foreign\main.lua", "");
    mcp = 1;
    Ok(Throws(() => inst.Remove(game)).StartsWith("An AI assistant") && Installer.ModKitState(game).State == "ok", "removal: not while an AI assistant uses the ModKit, and nothing is half deleted");
    mcp = 0;
    Ok(!inst.Remove(game) && Installer.ModKitState(game).State == "missing" && Installer.Ue4ssState(game).State == "ok", "removal keeps UE4SS for other Lua mods");
    Directory.Delete(game.LuaMods + @"\Foreign", true);
    Ok(inst.Remove(game) && Installer.Ue4ssState(game).State == "missing" && !File.Exists(game.Win64 + @"\dwmapi.dll"), "removal takes UE4SS away");
    Ok(File.Exists(game.Win64 + @"\AITycoon-Win64-Shipping.exe") && mods.List().Count == count, "removal keeps the game and the mods");
    var left = Directory.GetFiles(game.Ue4ss, "*", SearchOption.AllDirectories);
    Ok(left.Length == 1 && left[0].EndsWith("UE4SS-settings.ini"), "only the changed settings file stays");
    await inst.Install(game, _ => { });
    Ok(Installer.Ue4ssState(game).State == "ok" && Installer.ModKitState(game).State == "ok", "can be installed again");
}
finally
{
    foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
    Directory.Delete(root, true);
}
Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail;

sealed class Fake(string body = "changed") : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
}

/// <summary>Real downloads, but the release lists come from a file and GitHub's API is never asked.</summary>
sealed class NoApi(string index) : DelegatingHandler(new HttpClientHandler())
{
    public int Refused;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
    {
        var url = r.RequestUri!.ToString();
        if (url.EndsWith("/index.json")) return Answer(index.Replace("%TIME%", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")));
        if (url.EndsWith("/sources.json")) return Answer("[]");
        if (r.RequestUri!.Host != "api.github.com") return base.SendAsync(r, c);
        Interlocked.Increment(ref Refused);
        throw new HttpRequestException("The tests must not use GitHub's API: " + url);
    }
    static Task<HttpResponseMessage> Answer(string text) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
}

/// <summary>Answers by a part of the address. Everything else is "not found".</summary>
sealed class FakeNet(Dictionary<string, string> answers) : HttpMessageHandler
{
    public int Count;
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> Urls = new();
    public bool Down, Refuse;
    public DateTimeOffset? Reset;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
    {
        Interlocked.Increment(ref Count);
        Urls.Enqueue(r.RequestUri!.ToString());
        if (Down) throw new HttpRequestException("down");
        if ((Reset != null || Refuse) && r.RequestUri!.Host == "api.github.com")
        {
            var no = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") };
            if (Reset is { } at) { no.Headers.Add("x-ratelimit-remaining", "0"); no.Headers.Add("x-ratelimit-reset", at.ToUnixTimeSeconds().ToString()); }
            return Task.FromResult(no);
        }
        var body = answers.FirstOrDefault(a => r.RequestUri!.ToString().Contains(a.Key)).Value;
        return Task.FromResult(new HttpResponseMessage(body == null ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = new StringContent(body ?? "") });
    }
}
