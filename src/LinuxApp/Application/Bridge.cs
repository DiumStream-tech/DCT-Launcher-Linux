using System.Text.Json;

namespace DctLauncher;

/// <summary>Runs the commands of the page. Every command gets one answer: a result or an error text.</summary>
sealed class Bridge
{
    readonly Env _env;
    readonly IPlatformService _platform;
    readonly Action<object> _send;
    readonly Releases _releases;
    readonly Backups _backups;
    readonly Installer _installer;
    readonly Resets _resets;
    readonly ModUpdateManager _updates;
    readonly SemaphoreSlim _one = new(1, 1);
    Game? _game;
    string? _zip; // ZIP the player picked and was asked about
    bool _zipTemporary;
    int _busy;
    readonly string[] _args;
    bool _updated; // This start follows an update. Reported once.
    const string RequiredSteamLaunchOption = "WINEDLLOVERRIDES=\"dwmapi=n,b\" %command%";

    string HiddenFile => Path.Combine(_env.DataDir, "hidden-report.txt"); // the game whose report the player closed
    string SettingsFile => Path.Combine(_env.DataDir, "game-folder.txt");
    public bool Busy => _busy > 0;

    public Bridge(Env env, string? gamePath, string? sourcesFile, string[] args, IPlatformService platform, Action<object> send)
    {
        (_env, _platform, _send, _args) = (env, platform, send, args);
        _updated = args.Contains("--updated");
        _releases = new Releases(env, null, sourcesFile);
        _backups = new Backups(env);
        // The exe that did the update needs a moment to close.
        _ = Task.Run(async () => { await Task.Delay(_updated ? 5000 : 0); await _one.WaitAsync(); try { _releases.RemoveOldLaunchers(); } finally { _one.Release(); } });
        _installer = new Installer(env, _releases, _backups);
        _resets = new Resets(env, _backups);
        _updates = new ModUpdateManager(env);
        var saved = File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile).Trim() : null;
        var path = gamePath ?? (Game.IsGame(saved) ? saved : Game.Find());
        if (Game.IsGame(path))
        {
            _game = new Game(Path.GetFullPath(path!));
            _env.SavesDir = Game.ProtonSaves(_game);
        }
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

            if (cmd == "chooseFolder") { ChooseFolder(); _send(new { id, ok = true }); return; }
            if (cmd == "pickZip")
            {
                var selected = _platform.PickZip(T("Choose a mod ZIP"));
                if (selected == null) { _send(new { id, ok = true }); return; }
                files = [selected];
                cmd = "dropZip";
            }
            // Photino cannot transfer WebView2 file objects. The Linux WebView shim sends a bounded base64 payload.
            if (cmd == "dropZip" && m.Str("fileError") is { } fileError) throw new UserError(T(fileError));
            if (cmd == "dropZip" && m.Str("fileData") is { } encoded)
            {
                if (encoded.Length > 180_000_000) throw new UserError(T("This ZIP is too large to import."));
                var name = Path.GetFileName(m.Str("fileName") ?? "mod.zip");
                if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new UserError(T("Drop one mod ZIP at a time."));
                byte[] bytes;
                try { bytes = Convert.FromBase64String(encoded); }
                catch (FormatException) { throw new UserError(T("The dropped ZIP could not be read.")); }
                if (bytes.Length > 128 * 1024 * 1024) throw new UserError(T("This ZIP is too large to import."));
                var importDir = Path.Combine(_env.DataDir, "imports");
                Directory.CreateDirectory(importDir);
                var imported = Path.Combine(importDir, Guid.NewGuid().ToString("N") + ".zip");
                await File.WriteAllBytesAsync(imported, bytes);
                files = [imported];
            }
            if (cmd == "running") { _send(new { id, ok = true, result = _env.IsGameRunning() }); return; }

            object? result = null;
            await _one.WaitAsync();
            var changes = cmd is not ("state" or "texts" or "checkLauncher" or "log" or "settings" or "open" or "dropZip" or "copyReport" or "copySteamLaunchOption" or "protonDiagnostics" or "protonQuickCheck" or "acceptProtonDiagnostics" or "protonWarningAccepted" or "acceptProtonWarning" or "hideReport" or "needs" or "profileCode");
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
                UnauthorizedAccessException => T("The system did not allow a change in this folder. Close programs that use it, or check its permissions."),
                IOException => F($"A file could not be read or changed: {e.Message}"),
                _ => F($"Something unexpected went wrong: {e.Message}"),
            } });
        }
    }

    Game G => _game ?? throw new UserError(T("Choose your game folder first."));
    ModFolder Mods => new(_env, G);
    GameLog Log => new(G);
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
                var text = Report.Text(_platform.ProductVersion, Mods.List());
                _platform.SetClipboard(text);
                return null;
            case "copySteamLaunchOption":
                _platform.SetClipboard(RequiredSteamLaunchOption);
                return null;
            case "protonDiagnostics":
                return ProtonDiagnostics.Run(G);
            case "protonQuickCheck":
            {
                var accepted = Path.Combine(_env.DataDir, "proton-diagnostics-accepted");
                if (!File.Exists(accepted)) return false;
                var report = JsonSerializer.SerializeToElement(ProtonDiagnostics.Run(G));
                var healthy = report.GetProperty("status").GetString() == "ok";
                if (!healthy) File.Delete(accepted);
                return healthy;
            }
            case "acceptProtonDiagnostics":
            {
                var report = JsonSerializer.SerializeToElement(ProtonDiagnostics.Run(G));
                if (report.GetProperty("status").GetString() != "ok")
                    throw new UserError(T("Proton diagnostics still report problems. Fix them and run the checks again before continuing."));
                Directory.CreateDirectory(_env.DataDir);
                File.WriteAllText(Path.Combine(_env.DataDir, "proton-diagnostics-accepted"), DateTimeOffset.UtcNow.ToString("O"));
                return true;
            }
            case "protonWarningAccepted":
            {
                var acceptedVersion = Path.Combine(_env.DataDir, "proton-warning-accepted-version.txt");
                return File.Exists(acceptedVersion)
                    && string.Equals(File.ReadAllText(acceptedVersion).Trim(), _platform.ProductVersion, StringComparison.Ordinal);
            }
            case "acceptProtonWarning":
            {
                Directory.CreateDirectory(_env.DataDir);
                var acceptedVersion = Path.Combine(_env.DataDir, "proton-warning-accepted-version.txt");
                File.WriteAllText(acceptedVersion, _platform.ProductVersion);
                return true;
            }
            case "hideReport": Util.WriteText(HiddenFile, a("run")); return null;
            case "checkLauncher":
            {
                if (!_platform.CanSelfUpdate) return "";
                var newest = await _releases.Launcher(true);
                if (_releases.Failed(Source.Launcher)) throw new UserError(_releases.Problem);
                return newest != null && Util.CompareVersions(newest.Version, _platform.ProductVersion) > 0 ? newest.Version : "";
            }
            case "updateLauncher":
            {
                if (!_platform.CanSelfUpdate) throw new UserError(T("Automatic launcher updates are not available in this build. Open the Releases page to install a newer version manually."));
                var latest = await _releases.Launcher(false) ?? throw new UserError(T("The new version is no longer available on GitHub."));
                _platform.StartUpdate(await _releases.Download(latest), _args);
                _platform.Exit();
                return null;
            }
            case "play":
            {
                var options = Options.Load(_env);
                // The game may be running already, then its saves are in use.
                var daily = options.DailyBackup && !_env.IsGameRunning() && _backups.Daily() != null;
                _platform.Open($"steam://rungameid/{Game.SteamAppId}");
                if (options.CloseOnPlay) _ = Task.Run(async () => { await Task.Delay(2500); _platform.Exit(); });
                return new { saved = daily, close = options.CloseOnPlay };
            }
            case "options": return Options.Load(_env);
            case "saveOptions":
            {
                var o = Options.Load(_env);
                if (m.TryGetProperty("dailyBackup", out var db) && db.ValueKind is JsonValueKind.True or JsonValueKind.False) o = o with { DailyBackup = db.GetBoolean() };
                if (m.TryGetProperty("closeOnPlay", out var cp) && cp.ValueKind is JsonValueKind.True or JsonValueKind.False) o = o with { CloseOnPlay = cp.GetBoolean() };
                o.Save(_env);
                return o;
            }
            case "setUpdatePaused":
            {
                var mod = Mods.Get(a("mod"));
                _updates.SetPaused(mod.Id, m.GetProperty("paused").GetBoolean());
                return null;
            }
            case "setIgnoredUpdate":
            {
                var mod = Mods.Get(a("mod"));
                _updates.IgnoreVersion(mod.Id, a("version"));
                return null;
            }

            case "needs":
            {
                var store = (await _releases.Mods(false)).Mods;
                ModZip need;
                if (a("mod") == "") need = Mods.Inspect(_zip ?? throw new UserError(T("Choose the ZIP again.")));
                else
                {
                    var release = store.FirstOrDefault(x => x.Id == a("mod")) ?? throw new UserError(T("This mod is no longer available on GitHub."));
                    need = Mods.Inspect(await _releases.Download(release));
                }
                return await Needs(need, store);
            }
            case "install":
            {
                var release = (await _releases.Mods(false)).Mods.FirstOrDefault(x => x.Id == a("mod")) ?? throw new UserError(T("This mod is no longer available on GitHub."));
                _env.RequireGameClosed();
                var deps = await InstallNeeds(m);
                return new { mod = InstallRelease(await _releases.Download(release), release.Id, "GitHub"), deps };
            }
            case "apply":
            {
                var on = m.TryGetProperty("on", out var o) && o.ValueKind == JsonValueKind.Object
                    ? o.EnumerateObject().Where(p => p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False).ToDictionary(p => p.Name, p => p.Value.GetBoolean()) : [];
                List<string>? order = m.TryGetProperty("order", out var ord) && ord.ValueKind == JsonValueKind.Array
                    ? [.. ord.EnumerateArray().Select(x => x.GetString() ?? "")] : null;
                _env.RequireGameClosed();
                // Saves lose the new parts and buildables of mods that go off, so they are copied first.
                var off = Mods.GoesOffFromSaves(on);
                var safe = off.Count > 0 && _backups.Create("Before turning off " + string.Join(", ", off.Select(x => x.Id))) != null;
                Mods.Apply(on, order);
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
                var id = a("mod");
                var before = Mods.Get(id);
                var safe = BackupForParts("Before going back to an older version of ", id);
                var mod = Mods.GoBack(id);
                _updates.Record(mod.Id, mod.Name, before.Version, mod.Version, "rollback", "local");
                return new { mod, safe };
            }
            case "profileNew": return Profiles.Create(a("name"), m.GetProperty("allOff").GetBoolean());
            case "profileUse": return Profiles.Switch(a("profile"));
            case "profileRename": return Profiles.Rename(a("profile"), a("name"));
            case "profileDelete": Profiles.Delete(a("profile")); return null;
            case "profileCode":
            {
                var code = Profiles.Code(a("profile"));
                _platform.SetClipboard(code);
                return code;
            }
            case "profileImport": return Profiles.Import(a("code"));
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
                if (_zipTemporary && _zip != null) try { File.Delete(_zip); } catch (IOException) { }
                _zip = files[0];
                _zipTemporary = files[0].StartsWith(Path.Combine(_env.DataDir, "imports") + Path.DirectorySeparatorChar, StringComparison.Ordinal);
                return info;
            case "installZip":
            {
                var zip = _zip ?? throw new UserError(T("Choose the ZIP again."));
                _env.RequireGameClosed();
                var deps = await InstallNeeds(m);
                var installed = InstallRelease(zip, Mods.Inspect(zip).Id, "ZIP");
                if (_zipTemporary) try { File.Delete(zip); } catch (IOException) { }
                _zip = null;
                _zipTemporary = false;
                return new { mod = installed, deps };
            }

            case "backup": return _backups.Create("Made by you") ?? throw new UserError(T("There are no saves to back up yet."));
            case "restore": _backups.Restore(a("backup")); return null;

            case "log": return Log.Lines(m.GetProperty("onlyMods").GetBoolean());
            case "open": await Open(a("what"), a("mod")); return null;
            default: throw new UserError(T("Unknown command."));
        }
    }

    static object Language() => new
    {
        shown = Shown, chosen = Chosen, texts = Texts, names = All.Select(l => new { id = l.Key, name = l.Value }),
        system = All.GetValueOrDefault(Lang.SystemLanguage, All["en"]),
    };

    async Task<object> State(bool refresh)
    {
        var backups = _backups.List().Select(b => new { b.Id, time = b.Time, reason = Backups.ReasonText(b.Reason), b.Files, b.Bytes,
            saves = b.Saves.Select(x => new { name = x.Name, bytes = x.Bytes }) }).ToList();
        var version = _platform.ProductVersion;
        if (_game is not { } g || !Game.IsGame(g.Root))
            return new { version, game = (string?)null, backups, running = false, advancedUpdates = true,
                updatePreferences = _updates.Preferences, updateHistory = _updates.History };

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
        if (offline == "" && _platform.CanSelfUpdate)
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
            store = store.Mods.Select(s => new { s.Id, s.Version, s.Title, s.Summary, s.Experimental, s.Author, s.Repo, s.Community, s.News, s.Downloads, s.Published, s.Builds, s.Coop }),
            gameBuild = g.Build,
            options = Options.Load(_env),
            missing = store.Missing,
            offline,
            advancedUpdates = true,
            updatePreferences = _updates.Preferences,
            updateHistory = _updates.History,
            backups,
            documents = _env.DocumentsDir,
        };
    }

    void ChooseFolder()
    {
        var selectedPath = _platform.PickFolder(T("Choose the DataCenter Tycoon folder"), _game?.Root);
        if (selectedPath == null) return;
        if (!Game.IsGame(selectedPath))
            throw new UserError(T("DataCenter Tycoon is not in this folder. In Steam, right-click the game and choose Manage, then Browse local files."));
        _game = new Game(selectedPath);
        _env.SavesDir = Game.ProtonSaves(_game);
        Util.WriteText(SettingsFile, selectedPath);
    }

    /// <summary>
    /// What a mod needs from "requires" that is not installed in a fitting version: mods from the list that come with it,
    /// mods that are nowhere to be found, and installed mods that are off. Looks into the needed mods too.
    /// </summary>
    async Task<object> Needs(ModZip info, List<Release> store)
    {
        var installed = Mods.List();
        var add = new List<Release>();
        var lost = new List<object>();
        var off = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { info.Id };
        var todo = new Queue<IReadOnlyDictionary<string, string>>([info.Requires]);
        while (todo.Count > 0 && seen.Count < 50)
            foreach (var (id, min) in todo.Dequeue())
            {
                if (!seen.Add(id)) continue;
                var have = installed.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (have != null && (min == "" || Util.CompareVersions(have.Version, min) >= 0))
                {
                    if (!have.On) off.Add(have.Id);
                    continue;
                }
                var r = store.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (r == null || (min != "" && Util.CompareVersions(r.Version, min) < 0)) { lost.Add(new { id, version = min }); continue; }
                add.Add(r);
                todo.Enqueue(Mods.Inspect(await _releases.Download(r)).Requires);
            }
        return new
        {
            install = add.Select(r => new { r.Id, r.Title, r.Version, r.Author, r.Community, update = installed.Any(x => x.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase)) }),
            missing = lost,
            off,
        };
    }

    /// <summary>Installs the needed mods the player agreed to ("deps", ids from the list) and turns on needed mods that are off ("turnOn").</summary>
    async Task<object> InstallNeeds(JsonElement m)
    {
        var store = (await _releases.Mods(false)).Mods;
        var done = new List<string>();
        var ask = new List<string>();
        static IEnumerable<string> Ids(JsonElement m, string name) => m.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Select(x => x.GetString() ?? "").Where(ModFolder.IsId) : [];
        // The deepest needs come last in the list, and are installed first.
        foreach (var id in Ids(m, "deps").Reverse())
        {
            var r = store.FirstOrDefault(x => x.Id == id) ?? throw new UserError(T("This mod is no longer available on GitHub."));
            var mod = InstallRelease(await _releases.Download(r), r.Id, "GitHub");
            done.Add(mod.Name);
            if (!mod.On && mod.ChangesCode) ask.Add(mod.Name);
        }
        foreach (var id in Ids(m, "turnOn"))
        {
            var mod = Mods.List().FirstOrDefault(x => x.Id == id);
            if (mod == null || mod.On || mod.Blocked) continue;
            if (mod.ChangesCode && !mod.Approved) { ask.Add(mod.Name); continue; }
            Mods.SetOn(id, true);
            done.Add(mod.Name);
        }
        return new { done, ask };
    }

    Mod InstallRelease(string zip, string id, string source)
    {
        var before = Mods.List().FirstOrDefault(x => x.Id == id);
        var installed = Mods.Install(zip, id);
        if (before != null && before.Version != installed.Version)
        {
            var comparison = Util.CompareVersions(installed.Version, before.Version);
            var action = comparison > 0 ? "update" : "downgrade";
            _updates.Record(installed.Id, installed.Name, before.Version, installed.Version, action, source);
        }
        return installed;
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
            case "mods": Directory.CreateDirectory(G.Mods); _platform.Open(G.Mods); break;
            case "mod": _platform.Open(Mods.DirOf(Mods.Get(mod))); break;
            case "documents": Directory.CreateDirectory(_env.DocumentsDir); _platform.Open(_env.DocumentsDir); break;
            case "backups": Directory.CreateDirectory(_env.BackupsDir); _platform.Open(_env.BackupsDir); break;
            case "removed": Directory.CreateDirectory(_env.RemovedDir); _platform.Open(_env.RemovedDir); break;
            case "launcherPage": _platform.Open("https://github.com/DiumStream-tech/DCT-Launcher-Linux/releases"); break;
            case "addMods": _platform.Open("https://github.com/ModworksDCT/DCT-Mods/blob/main/CONTRIBUTING.md"); break;
            case "page":
                var r = (await _releases.Mods(false)).Mods.FirstOrDefault(r => r.Id == mod);
                if (r != null && new Source(r.Repo, r.Author).Holds(r.Page)) _platform.Open(r.Page);
                break;
        }
    }

}
