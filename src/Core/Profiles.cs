using System.Text.Encodings.Web;
using System.Text.Json;

namespace DctLauncher;

/// <param name="Waiting">Its code patches were not allowed. It comes back like that, without a new question.</param>
/// <param name="Config">The text of its config.json, or null if it had none and used its default values.</param>
/// <param name="Gone">Was not installed when the player left the profile. Only its settings are kept.</param>
public sealed record ProfileMod(bool Waiting, string? Config, bool Gone = false);

/// <param name="Order">The text of load_order.txt, with the player's own comments.</param>
public sealed record Profile(string Id, string Name, string Order, Dictionary<string, ProfileMod> Mods);

/// <param name="On">How many mods are on in it.</param>
/// <param name="LosesParts">Mods with new hardware parts or buildables that are on now and would go off.</param>
public sealed record ProfileInfo(string Id, string Name, int On, List<string> LosesParts);

/// <param name="Ask">Mods that stay off because their code patches need permission again.</param>
public sealed record ProfileChange(string Name, bool Saved, List<string> Ask);

/// <summary>
/// Several sets of mods to switch between: what is on, the load order and the settings. The mods themselves are
/// installed once. What is in the game now is always the active profile, so a profile is only written when
/// the player leaves it. Permissions are not part of a profile, so switching never allows anything.
/// DCTMods/profiles.json holds them all. The ModKit ignores this file, and "Remove everything" keeps it with the mods.
/// </summary>
public sealed class Profiles(Env env, Game game, ModFolder mods, Backups backups)
{
    const int MaxName = 40;
    sealed record Data(string Active, List<Profile> Profiles);

    static readonly JsonSerializerOptions Json = new()
    { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    string FileName => Path.Combine(game.Mods, "profiles.json");
    string OrderFile => Path.Combine(game.Mods, "load_order.txt");

    // Reading ---------------------------------------------------------------------

    Data? Read()
    {
        if (!File.Exists(FileName)) return null;
        try
        {
            if (JsonSerializer.Deserialize<Data>(File.ReadAllText(FileName), Json) is { Profiles: { } list } d
                && list.All(p => p is { Id: not null, Name: not null, Order: not null, Mods: not null } && p.Mods.Values.All(m => m != null))
                && list.Count(p => p.Id == d.Active) == 1) return d;
        }
        catch (JsonException) { }
        throw new UserError(T("The file profiles.json in DCTMods can't be read. Fix it, or delete it to start without profiles. Your mods are not affected."));
    }

    void Write(Data d) => Util.WriteText(FileName, JsonSerializer.Serialize(d, Json));

    /// <summary>The active profile and all of them, or null if the player has none.</summary>
    public (string Active, List<ProfileInfo> All)? List(List<Mod> installed)
    {
        if (Read() is not { } d) return null;
        return (d.Active, [.. d.Profiles.Select(p =>
        {
            if (p.Id == d.Active) return new ProfileInfo(p.Id, p.Name, installed.Count(m => m.On), []);
            var (order, _) = Wanted(p, installed);
            return new ProfileInfo(p.Id, p.Name, installed.Count(m => !m.Blocked && order.IsOn(m.Id) && !(m.OnlyPatches && Waits(m))), LosesParts(order, installed));
        })]);
    }

    static List<string> LosesParts(LoadOrder order, List<Mod> installed) =>
        [.. installed.Where(m => m.On && m.InSaves && !order.IsOn(m.Id)).Select(m => m.Id)];

    /// <summary>Mods the launcher can name in load_order.txt. If two share an id, the first one counts.</summary>
    static IEnumerable<Mod> Usable(List<Mod> installed) => installed.Where(m => ModFolder.IsId(m.Id)).DistinctBy(m => m.Id);

    static bool Waits(Mod m) => m.ChangesCode && !m.Approved;
    static string? ReadOrNull(string file) => File.Exists(file) ? File.ReadAllText(file) : null;
    string ConfigOf(Mod m) => Path.Combine(mods.DirOf(m), "config.json");

    /// <summary>What is in the game now.</summary>
    Profile Now(string id, string name, List<Mod> installed) => new(id, name, ReadOrNull(OrderFile) ?? "",
        Usable(installed).ToDictionary(m => m.Id, m => new ProfileMod(Waits(m), ReadOrNull(ConfigOf(m)))));

    /// <summary>The load order of a profile, fitted to the mods that are installed and allowed today.</summary>
    (LoadOrder Order, List<string> Ask) Wanted(Profile p, List<Mod> installed)
    {
        var order = new LoadOrder(game.Mods, p.Order);
        var ask = new List<string>();
        foreach (var m in Usable(installed))
        {
            var known = p.Mods.TryGetValue(m.Id, out var was);
            // Installed while another profile was active.
            if ((!known || was!.Gone) && order.IndexOf(m.Id) < 0) { order.Set(m.Id, false); continue; }
            // As after an update: new game code waits for permission, but parts must not vanish from the saves.
            if (!order.IsOn(m.Id) || !Waits(m) || m.InSaves || was is { Waiting: true }) continue;
            order.Set(m.Id, false);
            ask.Add(m.Id);
        }
        return (order, ask);
    }

    // Changing --------------------------------------------------------------------

    static Profile Find(Data? d, string id) =>
        d?.Profiles.FirstOrDefault(p => p.Id == id) ?? throw new UserError(T("This profile no longer exists."));

    static string Name(string name, IEnumerable<Profile> others)
    {
        name = name.Trim();
        if (name == "") throw new UserError(T("Give the profile a name."));
        if (name.Length > MaxName || name.Any(char.IsControl)) throw new UserError(F($"A profile name can have at most {MaxName} characters."));
        if (others.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new UserError(F($"There is already a profile called {name}."));
        return name;
    }

    /// <summary>Makes a profile and switches to it. It starts as a copy of what is in the game now, or with all mods off.</summary>
    public ProfileChange Create(string name, bool allOff)
    {
        env.RequireGameClosed();
        var installed = mods.List();
        // The first time, what the player has now becomes a profile too.
        var d = Read() is { } old ? Leave(old, installed) : new Data("1", [Now("1", T("Default"), installed)]);
        name = Name(name, d.Profiles);
        var id = (d.Profiles.Max(p => int.TryParse(p.Id, out var n) ? n : 0) + 1).ToString();
        var order = new LoadOrder(game.Mods, ReadOrNull(OrderFile) ?? "");
        if (allOff) foreach (var m in Usable(installed)) order.Set(m.Id, false);
        var added = Now(id, name, installed) with { Order = allOff ? order.Text : ReadOrNull(OrderFile) ?? "" };
        return Use(d with { Profiles = [.. d.Profiles, added] }, added, installed);
    }

    public ProfileChange Switch(string id)
    {
        env.RequireGameClosed();
        var d = Read();
        var to = Find(d, id);
        if (d!.Active == id) return new(to.Name, false, []);
        var installed = mods.List();
        return Use(Leave(d, installed), to, installed);
    }

    /// <summary>Writes what is in the game now into the active profile.</summary>
    Data Leave(Data d, List<Mod> installed) => d with
    {
        Profiles = [.. d.Profiles.Select(p => p.Id != d.Active ? p : Now(p.Id, p.Name, installed) is var now
            // Settings of mods that are not installed at the moment stay in the profile.
            ? now with { Mods = p.Mods.Where(m => !now.Mods.ContainsKey(m.Key))
                .Select(m => KeyValuePair.Create(m.Key, m.Value with { Gone = true })).Concat(now.Mods).ToDictionary() } : p)],
    };

    ProfileChange Use(Data d, Profile to, List<Mod> installed)
    {
        var (order, ask) = Wanted(to, installed);
        // Saves lose the new parts of mods that go off.
        var saved = LosesParts(order, installed).Count > 0 && backups.Create("Before switching to the profile " + to.Name) != null;
        var files = new List<(string File, string? Text)> { (FileName, JsonSerializer.Serialize(d with { Active = to.Id }, Json)) };
        foreach (var m in Usable(installed))
            if (to.Mods.TryGetValue(m.Id, out var was)) files.Add((ConfigOf(m), was.Config));
        // Without a mod there is nothing to order, and a missing file stays missing.
        if (File.Exists(OrderFile) || order.Text != new LoadOrder(game.Mods, "").Text) files.Add((OrderFile, order.Text));

        var before = new List<(string File, string? Text)>();
        try
        {
            foreach (var (file, text) in files)
            {
                var now = ReadOrNull(file);
                if (now == text) continue;
                before.Add((file, now));
                Put(file, text);
            }
        }
        catch
        {
            // All or nothing: half a profile would be taken for the player's choice.
            foreach (var (file, text) in before)
                try { if (ReadOrNull(file) != text) Put(file, text); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        return new(to.Name, saved, ask);
    }

    static void Put(string file, string? text)
    {
        if (text == null) File.Delete(file); else Util.WriteText(file, text);
    }

    public string Rename(string id, string name)
    {
        env.RequireGameClosed();
        var d = Read();
        var p = Find(d, id);
        name = Name(name, d!.Profiles.Where(x => x.Id != id));
        Write(d with { Profiles = [.. d.Profiles.Select(x => x == p ? x with { Name = name } : x)] });
        return name;
    }

    public void Delete(string id)
    {
        env.RequireGameClosed();
        var d = Read();
        var p = Find(d, id);
        if (d!.Active == id) throw new UserError(T("Switch to another profile first."));
        Write(d with { Profiles = [.. d.Profiles.Where(x => x != p)] });
    }
}
