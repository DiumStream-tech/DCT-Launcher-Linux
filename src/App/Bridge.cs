using System.Diagnostics;
using System.Text.Json;

namespace DctLauncher;

/// <summary>Runs the commands of the page. Every command gets one answer: a result or an error text.</summary>
sealed class Bridge
{
    readonly Env _env;
    readonly Form _window;
    readonly Action<object> _send;
    readonly Releases _releases;
    readonly Backups _backups;
    readonly Installer _installer;
    readonly Resets _resets;
    readonly SemaphoreSlim _one = new(1, 1);
    Game? _game;
    string? _zip; // ZIP the player picked and was asked about
    int _busy;
    readonly string[] _args;
    bool _updated; // This start follows an update. Reported once.

    string HiddenFile => Path.Combine(_env.DataDir, "hidden-report.txt"); // the game whose report the player closed
    string SettingsFile => Path.Combine(_env.DataDir, "game-folder.txt");
    public bool Busy => _busy > 0;

    public Bridge(Env env, string? gamePath, string? sourcesFile, string[] args, Form window, Action<object> send)
    {
        (_env, _window, _send, _args) = (env, window, send, args);
        _updated = args.Contains(Updater.Done);
        _releases = new Releases(env, null, sourcesFile);
        _backups = new Backups(env);
        // The exe that did the update needs a moment to close.
        _ = Task.Run(async () => { await Task.Delay(_updated ? 5000 : 0); await _one.WaitAsync(); try { _releases.RemoveOldLaunchers(); } finally { _one.Release(); } });
        _installer = new Installer(env, _releases, _backups);
        _resets = new Resets(env, _backups);
        var saved = File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile).Trim() : null;
        var path = gamePath ?? (Game.IsGame(saved) ? saved : Game.Find());
        if (Game.IsGame(path)) _game = new Game(Path.GetFullPath(path!));
    }

    public async Task Handle(string json, List<string> files)
    {
        var id = 0;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement.Clone();
            id = m.GetProperty("id").GetInt32();
            var cmd = m.Str("cmd") ?? "";
            string A(string name) => m.Str(name) ?? "";

            // Windows dialogs must run on the window's own thread.
            if (cmd == "chooseFolder") { ChooseFolder(); _send(new { id, ok = true }); return; }
            if (cmd == "pickZip")
            {
                using var d = new OpenFileDialog { Title = T("Choose a mod ZIP"), Filter = "Mod ZIP (*.zip)|*.zip" };
                if (d.ShowDialog(_window) != DialogResult.OK) { _send(new { id, ok = true }); return; }
                files = [d.FileName];
                cmd = "dropZip";
            }
            if (cmd == "running") { _send(new { id, ok = true, result = _env.IsGameRunning() }); return; }

            object? result = null;
            await _one.WaitAsync();
            var changes = cmd is not ("state" or "texts" or "checkLauncher" or "log" or "find" or "check" or "settings" or "open" or "play" or "dropZip" or "copyReport" or "hideReport");
            if (changes) Interlocked.Increment(ref _busy);
            try { result = await Task.Run(() => Run(cmd, A, m, files)); }
            finally { if (changes) Interlocked.Decrement(ref _busy); _one.Release(); }
            _send(new { id, ok = true, result });
        }
        catch (Exception e)
        {
            _send(new { id, ok = false, error = e switch
            {
                UserError => e.Message,
                UnauthorizedAccessException => T("Windows did not allow a change in this folder. Close programs that use it, or check its permissions."),
                IOException => F($"A file could not be read or changed: {e.Message}"),
                _ => F($"Something unexpected went wrong: {e.Message}"),
            } });
        }
    }

    Game G => _game ?? throw new UserError(T("Choose your game folder first."));
    ModFolder Mods => new(_env, G);
    Workshop Shop => new(_env, G, Mods);
    Report Report => new(_env, G);
    Profiles Profiles => new(_env, G, Mods, _backups);

    async Task<object?> Run(string cmd, Func<string, string> a, JsonElement m, List<string> files)
    {
        switch (cmd)
        {
            case "state": return await State(m.TryGetProperty("refresh", out var r) && r.ValueKind == JsonValueKind.True);
            case "texts": return Language();
            case "language": Lang.Save(_env, a("to")); return Language();
            case "setup":
                await _installer.Install(G, step => _send(new { ev = "step", step }));
                return null;
            case "removeSupport": return _installer.Remove(G);
            case "reset": return _resets.Create(G);
            case "undoReset": _resets.Restore(G, a("reset")); return null;
            case "copyReport":
                var text = Report.Text(Application.ProductVersion, Mods.List());
                _window.Invoke(() => Clipboard.SetText(text));
                return null;
            case "hideReport": Util.WriteText(HiddenFile, a("run")); return null;
            case "checkLauncher":
            {
                var newest = await _releases.Launcher(true);
                if (_releases.Failed(Source.Launcher)) throw new UserError(_releases.Problem);
                return newest != null && Util.CompareVersions(newest.Version, Application.ProductVersion) > 0 ? newest.Version : "";
            }
            case "updateLauncher":
            {
                var latest = await _releases.Launcher(false) ?? throw new UserError(T("The new version is no longer available on GitHub."));
                Updater.Start(await _releases.Download(latest), _args);
                _window.BeginInvoke(Application.Exit);
                return null;
            }
            case "play": Shell($"steam://rungameid/{Game.SteamAppId}"); return null;

            case "install":
            {
                var release = (await _releases.Mods(false)).Mods.FirstOrDefault(x => x.Id == a("mod")) ?? throw new UserError(T("This mod is no longer available on GitHub."));
                _env.RequireGameClosed();
                return Mods.Install(await _releases.Download(release), release.Id);
            }
            case "toggle":
            {
                var on = m.GetProperty("on").GetBoolean();
                var safe = !on && BackupForParts("Before turning off ", a("mod"));
                Mods.SetOn(a("mod"), on);
                return safe;
            }
            case "approve":
                _env.RequireGameClosed();
                var saved = _backups.Create("Before allowing " + a("mod"));
                Mods.Approve(a("mod"));
                Mods.SetOn(a("mod"), true);
                return saved != null;
            case "back":
            {
                var safe = BackupForParts("Before going back to an older version of ", a("mod"));
                return new { mod = Mods.GoBack(a("mod")), safe };
            }
            case "up": Mods.MoveUp(a("mod")); return null;
            case "profileNew": return Profiles.Create(a("name"), m.GetProperty("allOff").GetBoolean());
            case "profileUse": return Profiles.Switch(a("profile"));
            case "profileRename": return Profiles.Rename(a("profile"), a("name"));
            case "profileDelete": Profiles.Delete(a("profile")); return null;
            case "settings": return Mods.Settings(a("mod"), ForMods);
            case "saveSettings": Mods.SaveSettings(a("mod"), m.GetProperty("values"), ForMods); return null;
            case "remove":
            {
                var safe = BackupForParts("Before removing ", a("mod"));
                Mods.Remove(a("mod"));
                return safe;
            }
            case "dropZip":
                if (files.Count != 1 || !files[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new UserError(T("Drop one mod ZIP at a time."));
                var info = Mods.Inspect(files[0]);
                _zip = files[0];
                return info;
            case "installZip":
            {
                var zip = _zip ?? throw new UserError(T("Choose the ZIP again."));
                _zip = null;
                return Mods.Install(zip);
            }

            case "backup": return _backups.Create("Made by you") ?? throw new UserError(T("There are no saves to back up yet."));
            case "restore": _backups.Restore(a("backup")); return null;

            case "create": return Shop.Create(a("name"), a("kind"));
            case "check": return Shop.Check(a("mod"));
            case "find": return Shop.Find(a("query"));
            case "log": return Shop.Log(m.GetProperty("onlyMods").GetBoolean());
            case "pack": var file = Shop.Pack(a("mod")); Reveal(file); return Path.GetFileName(file);
            case "open": await Open(a("what"), a("mod")); return null;
            default: throw new UserError(T("Unknown command."));
        }
    }

    static object Language() => new
    {
        shown = Shown, chosen = Chosen, texts = Texts, names = All.Select(l => new { id = l.Key, name = l.Value }),
        windows = All.GetValueOrDefault(Lang.Windows, All["en"]),
    };

    async Task<object> State(bool refresh)
    {
        var backups = _backups.List().Select(b => new { b.Id, time = b.Time, reason = Backups.ReasonText(b.Reason), b.Files, b.Bytes }).ToList();
        var version = Application.ProductVersion;
        if (_game is not { } g || !Game.IsGame(g.Root))
            return new { version, game = (string?)null, backups, running = false };

        var store = new Store([], []);
        var kitLatest = "";
        var offline = "";
        var launcher = "";
        try
        {
            store = await _releases.Mods(refresh);
            kitLatest = (await _releases.ModKit(refresh))?.Version ?? "";
        }
        catch (UserError e) { offline = e.Message; }
        if (offline == "" && Updater.Possible)
            try { launcher = (await _releases.Launcher(refresh))?.Version ?? ""; }
            catch (UserError) { } // Mods matter more than this hint.
        if (offline == "") offline = _releases.Problem; // Older lists are shown then.

        var updated = _updated;
        _updated = false;
        var kit = Installer.ModKitState(g);
        var mods = Mods.List();
        object? profiles = null;
        try { if (Profiles.List(mods) is { } p) profiles = new { active = p.Active, all = p.All }; }
        catch (UserError e) { profiles = new { problem = e.Message }; } // The mods still work.
        var running = _env.IsGameRunning();
        var run = running ? null : Report.Last(mods);
        return new
        {
            version,
            launcherUpdate = Util.CompareVersions(launcher, version) > 0 ? launcher : "",
            updated,
            game = g.Root,
            running,
            run,
            runHidden = run == null || (File.Exists(HiddenFile) && File.ReadAllText(HiddenFile) == run.Id),
            reset = _resets.List(g).FirstOrDefault(),
            ue4ss = Installer.Ue4ssState(g),
            modkit = kit,
            modkitUpdate = kit.State == "ok" && Util.CompareVersions(kitLatest, kit.Version) > 0 ? kitLatest : "",
            mods,
            profiles,
            older = Mods.Older(mods).ToDictionary(o => o.Key, o => o.Value.Version),
            store = store.Mods.Select(s => new { s.Id, s.Version, s.Title, s.Summary, s.Experimental, s.Author, s.Repo, s.Community, s.News }),
            missing = store.Missing,
            offline,
            backups,
            documents = _env.DocumentsDir,
            hasDump = Shop.HasDump,
        };
    }

    void ChooseFolder()
    {
        using var d = new FolderBrowserDialog { Description = T("Choose the DataCenter Tycoon folder"), UseDescriptionForTitle = true, InitialDirectory = _game?.Root ?? "" };
        if (d.ShowDialog(_window) != DialogResult.OK) return;
        if (!Game.IsGame(d.SelectedPath))
            throw new UserError(T("DataCenter Tycoon is not in this folder. In Steam, right-click the game and choose Manage, then Browse local files."));
        _game = new Game(d.SelectedPath);
        Util.WriteText(SettingsFile, d.SelectedPath);
    }

    /// <summary>Saves lose the new parts and buildables of a mod that is off or gone, so they are copied first. False if there was nothing to do.</summary>
    bool BackupForParts(string reason, string id)
    {
        _env.RequireGameClosed();
        return Mods.Get(id).InSaves && _backups.Create(reason + id) != null;
    }

    async Task Open(string what, string mod)
    {
        switch (what)
        {
            case "mods": Directory.CreateDirectory(G.Mods); Shell(G.Mods); break;
            case "mod": Shell(Mods.DirOf(Mods.Get(mod))); break;
            case "documents": Directory.CreateDirectory(_env.DocumentsDir); Shell(_env.DocumentsDir); break;
            case "backups": Directory.CreateDirectory(_env.BackupsDir); Shell(_env.BackupsDir); break;
            case "removed": Directory.CreateDirectory(_env.RemovedDir); Shell(_env.RemovedDir); break;
            case "launcherPage": Shell("https://github.com/MajinBarx/DCT-Launcher/releases"); break;
            case "guide": Shell("https://github.com/MajinBarx/DCTModKit#readme"); break;
            case "addMods": Shell("https://github.com/MajinBarx/DCT-Mods/blob/main/CONTRIBUTING.md"); break;
            case "page":
                var r = (await _releases.Mods(false)).Mods.FirstOrDefault(r => r.Id == mod);
                if (r != null && r.Page.StartsWith($"https://github.com/{r.Repo}/", StringComparison.OrdinalIgnoreCase)) Shell(r.Page);
                break;
        }
    }

    static void Shell(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
    static void Reveal(string file) => Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose();
}
