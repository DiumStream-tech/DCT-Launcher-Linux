using System.Globalization;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DctLauncher;

public sealed record Value(string Target, string Property, string Type, string Current);

/// <summary>Tools for people who make mods.</summary>
public sealed class Workshop(Env env, Game game, ModFolder mods)
{
    string DumpDir => Path.Combine(game.Mods, "_dump");
    IEnumerable<string> DumpFiles => new[] { "settings.json", "assets.json" }.Select(n => Path.Combine(DumpDir, n)).Where(File.Exists);
    public bool HasDump => DumpFiles.Any();

    public static string IdFrom(string name) =>
        string.Concat(Regex.Matches(name, "[A-Za-z0-9]+").Select(m => char.ToUpperInvariant(m.Value[0]) + m.Value[1..]));

    public string Create(string name, string kind)
    {
        name = name.Trim();
        var id = IdFrom(name);
        if (id == "") throw new UserError(T("Enter a name with at least one letter or number."));
        if (id.Length > 60) throw new UserError(T("Use a shorter name."));
        var dir = Path.Combine(game.Mods, id);
        if (Directory.Exists(dir) || mods.List().Any(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            throw new UserError(F($"A mod called {id} already exists. Choose another name."));
        var (file, text) = kind switch
        {
            "values" => (Path.Combine("tweaks", "values.json"), TweakTemplate),
            "lua" => ("main.lua", LuaTemplate),
            "patch" => (Path.Combine("patches", "patch.json"), PatchTemplate),
            _ => throw new UserError(T("Choose what the mod should do.")),
        };
        var manifest = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["id"] = id, ["name"] = name, ["version"] = "1.0.0", ["author"] = "", ["description"] = "",
            ["min_modkit"] = kind == "patch" ? "0.2.0" : "0.1.0", ["multiplayer"] = "host_only",
            ["settings"] = kind == "lua" ? LuaSettings : null!,
        }.Where(p => p.Value != null).ToDictionary(), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        Util.WriteText(Path.Combine(dir, file), text);
        Util.WriteText(Path.Combine(dir, "mod.json"), manifest + "\r\n");
        return id;
    }

    const string TweakTemplate = """
        {
          // Press Ctrl+F8 in the game, then use "Find a value" in the launcher
          // to look up targets and property names.
          // Operations: set, mul, add, clamp. Ctrl+F7 reloads this file in the game.
          "tweaks": [
            {
              // Example: every server rack costs 10 % less
              "target": "asset:/Game/DCT/Data/DA_Build_ServerRack*",
              "mul": { "Cost": 0.9 }
            }
          ]
        }

        """;

    // The launcher shows these to players. The defaults must match DCT.config in main.lua.
    static readonly object LuaSettings = new object[]
    {
        new
        {
            key = "say_hello", type = "bool", @default = true,
            label = new { en = "Say hello", de = "Begrüßung" },
            help = new { en = "Writes a greeting to the log.", de = "Schreibt eine Begrüßung ins Log." },
        },
    };

    const string LuaTemplate = """
        -- DCT is the ModKit API: https://github.com/MajinBarx/DCTModKit#readme
        -- Players change these under Settings in the launcher, if mod.json describes them.
        local cfg = DCT.config({ say_hello = true })

        DCT.on("game_ready", function(game_state)
          if cfg.say_hello then
            DCT.log("Hello from my mod, host or solo: %s", tostring(DCT.has_authority()))
          end
        end)

        """;

    const string PatchTemplate = """
        {
          // Code patches change the running game. Only use this if you know the exact bytes.
          // Guide: https://github.com/MajinBarx/DCTModKit#readme
          "patches": [
            // {
            //   "name": "Short description",
            //   "find": "84 C0 74 ?? 48 8B 5C 24 30",
            //   "offset": 2,
            //   "expect": "74",
            //   "replace": "EB"
            // }
          ]
        }

        """;

    // Finding values ----------------------------------------------------------------

    public List<Value> Find(string query, int max = 100)
    {
        if (!HasDump) throw new UserError(T("There is no value list yet. Start the game, press Ctrl+F8 and come back."));
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<Value>();
        foreach (var f in DumpFiles)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f), Util.Lax);
            foreach (var target in doc.RootElement.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.Object))
                foreach (var v in Flatten(target.Name, "", target.Value))
                {
                    if (!words.All(w => (v.Target + " " + v.Property).Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
                    result.Add(v);
                    if (result.Count >= max) return result;
                }
        }
        return result;
    }

    static IEnumerable<Value> Flatten(string target, string prefix, JsonElement props)
    {
        foreach (var p in props.EnumerateObject())
        {
            // Top level entries are { type, value }; inside structs the values stand alone.
            var typed = p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("value", out _) && p.Value.Str("type") != null;
            if (prefix == "" && !typed) continue;
            var v = typed ? p.Value.GetProperty("value") : p.Value;
            if (v.ValueKind == JsonValueKind.Object)
            {
                foreach (var inner in Flatten(target, prefix + p.Name + ".", v)) yield return inner;
                continue;
            }
            var text = v.ValueKind switch
            {
                JsonValueKind.String => v.GetString()!,
                // The game stores 32-bit numbers: show 0.12 instead of 0.11999999731779.
                JsonValueKind.Number when v.GetRawText().Contains('.') => ((float)v.GetDouble()).ToString(CultureInfo.InvariantCulture),
                _ => Regex.Replace(v.GetRawText(), @"\s+", " "),
            };
            yield return new Value(target, prefix + p.Name, typed ? p.Value.Str("type")!.Replace("Property", "") : "",
                text.Length > 120 ? text[..120] + "…" : text);
        }
    }

    // Checking ------------------------------------------------------------------------

    /// <summary>Lists mistakes the ModKit would report in the game. Lua code is not checked.</summary>
    public List<string> Check(string id)
    {
        var mod = mods.Get(id);
        var dir = mods.DirOf(mod);
        var issues = new List<string>();
        if (mod.Problem != "") issues.Add("mod.json: " + mod.Problem);
        if (mod.Description == "") issues.Add(T("mod.json: The description is empty."));
        if (mod.Author == "") issues.Add(T("mod.json: The author is empty."));
        if (File.Exists(Path.Combine(dir, "mod.json")) && !mod.Blocked)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "mod.json")), Util.Lax);
            if (doc.RootElement.TryGetProperty("descriptions", out var d) && (d.ValueKind != JsonValueKind.Object ||
                d.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.String || !Regex.IsMatch(p.Name, "^[a-z]{2}$"))))
                issues.Add(T("mod.json: \"descriptions\" must hold one text per language, such as \"de\"."));
            ModSettings.Parse(doc.RootElement, "en", issues);
        }
        var targets = HasDump ? DumpTargets() : null;
        var (tweaks, patches, parts) = (JsonFiles(dir, "tweaks"), JsonFiles(dir, "patches"), JsonFiles(dir, "parts"));
        foreach (var file in tweaks) Read(file, "tweaks", issues, (t, at) => CheckTweak(t, at, issues, targets));
        foreach (var file in patches) Read(file, "patches", issues, (p, at) => CheckPatch(p, at, issues));
        if (parts.Length > 0)
        {
            var (others, game) = (PartsOfOtherMods(mod), GameParts());
            var own = new HashSet<string>();
            foreach (var file in parts) Read(file, "parts", issues, (p, at) => CheckPart(p, at, issues, own, others, game));
            if (!NeedsKit(dir, "0.3.0")) issues.Add(T("mod.json: New parts need \"min_modkit\": \"0.3.0\" or newer."));
        }
        var buildables = JsonFiles(dir, "buildables");
        if (buildables.Length > 0)
        {
            var (others, game) = (BuildablesOfOtherMods(mod), GameBuildables());
            var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in buildables) Read(file, "buildables", issues, (b, at) => CheckBuildable(b, at, dir, issues, own, others, game));
            if (!NeedsKit(dir, "0.6.0")) issues.Add(T("mod.json: New buildables need \"min_modkit\": \"0.6.0\" or newer."));
        }
        if (tweaks.Length + patches.Length + parts.Length + buildables.Length == 0 && !mod.HasScript)
            issues.Add(T("The mod does nothing yet. Add tweaks, patches, parts, buildables or a main.lua."));
        return issues;
    }

    static string[] JsonFiles(string dir, string sub) =>
        Directory.Exists(Path.Combine(dir, sub)) ? Directory.GetFiles(Path.Combine(dir, sub), "*.json") : [];

    static void Read(string file, string list, List<string> issues, Action<JsonElement, string> each)
    {
        var name = list + "/" + Path.GetFileName(file);
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file), Util.Lax);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(list, out var items) || items.ValueKind != JsonValueKind.Array)
            {
                issues.Add(F($"{name}: The list \"{list}\" is missing."));
                return;
            }
            if (list is "parts" or "buildables" && items.GetArrayLength() == 0) issues.Add(F($"{name}: The list \"{list}\" is empty."));
            var i = 0;
            foreach (var item in items.EnumerateArray()) each(item, F($"{name}, entry {++i}"));
        }
        catch (JsonException e) { issues.Add(F($"{name}: Not valid JSON near line {e.LineNumber + 1}.")); }
    }

    Dictionary<string, HashSet<string>> DumpTargets()
    {
        var all = new Dictionary<string, HashSet<string>>();
        foreach (var f in DumpFiles)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f), Util.Lax);
            foreach (var t in doc.RootElement.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.Object))
                all[t.Name] = [.. t.Value.EnumerateObject().Select(p => p.Name)];
        }
        return all;
    }

    static void CheckTweak(JsonElement t, string at, List<string> issues, Dictionary<string, HashSet<string>>? targets)
    {
        var target = t.Str("target");
        if (target == null || !Regex.IsMatch(target, "^(settings|asset|all):.+"))
        {
            issues.Add(F($"{at}: \"target\" must start with settings:, asset: or all:."));
            return;
        }
        var ops = new[] { "set", "mul", "add", "clamp" }.Where(o => t.TryGetProperty(o, out var v) && v.ValueKind == JsonValueKind.Object).ToList();
        if (ops.Count == 0) { issues.Add(F($"{at}: No set, mul, add or clamp.")); return; }
        if (targets == null || target.StartsWith("all:")) return; // placed objects are not in the value list
        var pattern = new Regex("^" + Regex.Escape(target).Replace(@"\*", ".*") + "$", RegexOptions.IgnoreCase);
        var hits = targets.Where(x => pattern.IsMatch(x.Key)).ToList();
        if (hits.Count == 0) { issues.Add(F($"{at}: {target} is not in your value list.")); return; }
        foreach (var prop in ops.SelectMany(o => t.GetProperty(o).EnumerateObject()).Select(p => Regex.Split(p.Name, @"[.\[]")[0]).Distinct())
            if (!hits.Any(h => h.Value.Contains(prop))) issues.Add(F($"{at}: {target} has no value called {prop}."));
    }

    static void CheckPatch(JsonElement p, string at, List<string> issues)
    {
        string[] Bytes(string n) => (p.Str(n) ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        static bool Hex(string b) => Regex.IsMatch(b, "^[0-9A-Fa-f]{2}$");
        var (find, expect, replace) = (Bytes("find"), Bytes("expect"), Bytes("replace"));
        if (find.Length == 0 || expect.Length == 0 || replace.Length == 0) { issues.Add(F($"{at}: find, expect and replace are all needed.")); return; }
        if (!find.All(b => b == "??" || Hex(b)) || !expect.All(Hex) || !replace.All(Hex)) { issues.Add(F($"{at}: Bytes must be written like \"74 3A\".")); return; }
        if (find.Count(Hex) < 6) issues.Add(F($"{at}: find needs at least 6 fixed bytes."));
        if (expect.Length != replace.Length) issues.Add(F($"{at}: expect and replace must have the same length."));
        if (replace.Length > 64) issues.Add(F($"{at}: replace can have at most 64 bytes."));
        var offset = p.TryGetProperty("offset", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out var n) ? n : 0;
        if (offset < 0 || offset + expect.Length > find.Length) issues.Add(F($"{at}: expect must lie inside find."));
        else if (expect.Where((b, i) => find[offset + i] != "??" && !find[offset + i].Equals(b, StringComparison.OrdinalIgnoreCase)).Any())
            issues.Add(F($"{at}: expect does not match find at this offset."));
    }

    // The same rules as parts.lua in the ModKit. True: whole numbers only.
    static readonly Dictionary<string, bool> PartValues = new()
    {
        ["CpuMultiplier"] = false, ["FailWeight"] = false, ["FaultTolerance"] = true, ["HashRate"] = false, ["MaxGpus"] = true,
        ["PowerWatts"] = false, ["PsuCapacityWatts"] = false, ["PsuEfficiency"] = false, ["RamGB"] = false, ["RamNeedGB"] = false,
        ["RebuildSeconds"] = false, ["StorageTokens"] = true, ["Tier"] = true, ["TokensPerSecond"] = false,
    };

    static void CheckPart(JsonElement p, string at, List<string> issues, HashSet<string> own, Dictionary<string, string> others, Dictionary<string, bool>? game)
    {
        static bool Id(string? s) => s != null && Regex.IsMatch(s, @"^[a-z]+_[a-z0-9_]+\z");
        static bool Number(JsonElement v, bool whole) => v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)
            && double.IsFinite(d) && d >= 0 && (!whole || d == Math.Floor(d));
        if (p.ValueKind != JsonValueKind.Object) { issues.Add(F($"{at}: Must be an object in curly brackets.")); return; }
        var (id, basis) = (p.Str("id"), p.Str("base"));
        foreach (var (key, value) in new[] { ("id", id), ("base", basis) })
            if (!Id(value)) issues.Add(F($"{at}: \"{key}\" must look like \"ram_512\", with small letters, digits and _."));
        if (Id(id) && Id(basis) && id!.Split('_')[0] != basis!.Split('_')[0]) issues.Add(F($"{at}: The id must start with {basis.Split('_')[0] + "_"} like its base."));
        if (Id(id))
        {
            if (!own.Add(id!)) issues.Add(F($"{at}: The id {id} is used twice in this mod."));
            else if (others.TryGetValue(id!, out var mod)) issues.Add(F($"{at}: The mod {mod} already adds a part with the id {id}."));
            else if (game != null && game.TryGetValue(id!, out var real) && real) issues.Add(F($"{at}: The game already has a part with the id {id}."));
        }
        if (Id(basis) && game != null && !game.ContainsKey(basis!)) issues.Add(F($"{at}: The part {basis} is not in your value list."));
        foreach (var key in new[] { "name", "description", "short_name" })
            if (p.TryGetProperty(key, out var v) ? v.ValueKind != JsonValueKind.String || v.GetString()!.Trim() == "" : key == "name")
                issues.Add(F($"{at}: \"{key}\" must be a text."));
        if (p.TryGetProperty("price", out var price) && !Number(price, true)) issues.Add(F($"{at}: \"{"price"}\" must be a whole number from 0."));
        if (!p.TryGetProperty("set", out var set)) return;
        if (set.ValueKind != JsonValueKind.Object) { issues.Add(F($"{at}: \"set\" must hold names and numbers in curly brackets.")); return; }
        foreach (var v in set.EnumerateObject())
            if (!PartValues.TryGetValue(v.Name, out var whole)) issues.Add(F($"{at}: \"set\" has no value called {v.Name}."));
            else if (!Number(v.Value, whole))
                issues.Add(whole ? F($"{at}: \"{v.Name}\" must be a whole number from 0.") : F($"{at}: \"{v.Name}\" must be a number from 0."));
    }

    static bool NeedsKit(string dir, string version)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "mod.json")), Util.Lax);
        return doc.RootElement.Str("min_modkit") is { } min && Util.CompareVersions(min, version) >= 0;
    }

    // The same rules as buildables.lua in the ModKit 0.6.0.
    static void CheckBuildable(JsonElement b, string at, string dir, List<string> issues, HashSet<string> own, Dictionary<string, string> others, HashSet<string>? game)
    {
        if (b.ValueKind != JsonValueKind.Object) { issues.Add(F($"{at}: Must be an object in curly brackets.")); return; }
        static bool Name(string? s) => s != null && Regex.IsMatch(s, @"^[A-Za-z][A-Za-z0-9_]*\z");
        var (id, basis) = (b.Str("id"), b.Str("base"));
        foreach (var (key, value) in new[] { ("id", id), ("base", basis) })
            if (!Name(value)) issues.Add(F($"{at}: \"{key}\" must look like \"FiberCabinet\", with letters, digits and _."));
        if (Name(id))
        {
            if (!own.Add(id!)) issues.Add(F($"{at}: The id {id} is used twice in this mod."));
            else if (others.TryGetValue(id!, out var mod)) issues.Add(F($"{at}: The mod {mod} already adds a buildable with the id {id}."));
            else if (game != null && game.Contains(id!)) issues.Add(F($"{at}: The game already has a buildable with the id {id}."));
        }
        if (Name(basis) && game != null && !game.Contains(basis!)) issues.Add(F($"{at}: The buildable {basis} is not in your value list."));
        foreach (var key in new[] { "name", "description", "category" })
            if (b.TryGetProperty(key, out var v) ? v.ValueKind != JsonValueKind.String || v.GetString()!.Trim() == "" : key == "name")
                issues.Add(F($"{at}: \"{key}\" must be a text."));
        foreach (var (key, low, high, whole) in new[] { ("price", 0d, 1e12, true), ("refund", 0d, 1d, false), ("unlock_level", 1d, 99d, true),
            ("max_cable_m", 1d, 1000d, true), ("outputs", 1d, 128d, true) })
            if (b.TryGetProperty(key, out var v) && !(v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && d >= low && d <= high && (!whole || d == Math.Floor(d))))
            {
                var (lo, hi) = (low.ToString("0.###", CultureInfo.InvariantCulture), high.ToString("0.###", CultureInfo.InvariantCulture));
                issues.Add(whole ? F($"{at}: \"{key}\" must be a whole number from {lo} to {hi}.") : F($"{at}: \"{key}\" must be a number from {lo} to {hi}."));
            }
        if (b.TryGetProperty("picture", out var pic))
        {
            var file = pic.ValueKind == JsonValueKind.String ? pic.GetString()! : "";
            if (!Inside(file) || !Regex.IsMatch(file, @"\.(png|jpe?g)\z", RegexOptions.IgnoreCase)) issues.Add(F($"{at}: \"picture\" must be a .png or .jpg file inside the mod folder."));
            else if (!File.Exists(Path.Combine(dir, file))) issues.Add(F($"{at}: The picture {file} is missing."));
        }
        if (!b.TryGetProperty("model", out var model)) return;
        var obj = model.ValueKind == JsonValueKind.String ? model.GetString() : model.ValueKind == JsonValueKind.Object ? model.Str("file") : null;
        if (obj == null) { issues.Add(F($"{at}: \"model\" must be a file name or an object with \"file\".")); return; }
        if (!Inside(obj) || !obj.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)) { issues.Add(F($"{at}: \"model\" must be an .obj file inside the mod folder.")); return; }
        if (model.ValueKind == JsonValueKind.Object)
        {
            if (model.TryGetProperty("up", out var up) && up.ValueKind is not JsonValueKind.String || model.Str("up") is { } u && u is not ("y" or "z"))
                issues.Add(F($"{at}: The model's \"up\" must be \"y\" or \"z\"."));
            if (model.TryGetProperty("scale", out var sc) && !(sc.ValueKind == JsonValueKind.Number && sc.GetDouble() is >= 0.001 and <= 100000))
                issues.Add(F($"{at}: The model's \"scale\" must be a number from 0.001 to 100000."));
            if (model.TryGetProperty("keep", out var keep) && keep.ValueKind != JsonValueKind.Array)
                issues.Add(F($"{at}: The model's \"keep\" must be a list of names."));
        }
        var path = Path.Combine(dir, obj);
        if (!File.Exists(path)) { issues.Add(F($"{at}: The model {obj} is missing.")); return; }
        var lines = File.ReadLines(path).Select(l => l.TrimStart()).ToList();
        if (!lines.Any(l => l.StartsWith("f "))) issues.Add(F($"{at}: The model {obj} has no faces."));
        foreach (var mtl in lines.Where(l => l.StartsWith("mtllib ")).Select(l => l[7..].Trim()))
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(path)!, mtl))) issues.Add(F($"{at}: The model {obj} needs {mtl}, which is missing."));
    }

    /// <summary>A path inside the mod folder, as the ModKit wants it.</summary>
    static bool Inside(string file) => file.Trim() != "" && !file.Contains("..") && !Regex.IsMatch(file.Replace('\\', '/'), @"^(/|[A-Za-z]:)");

    /// <summary>Buildable ids of the other installed mods with the name of their mod.</summary>
    Dictionary<string, string> BuildablesOfOtherMods(Mod mod)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods.List().Where(m => m.HasBuildables && m.Folder != mod.Folder))
            foreach (var file in JsonFiles(mods.DirOf(m), "buildables"))
                Read(file, "buildables", [], (b, _) => { if (b.ValueKind == JsonValueKind.Object && b.Str("id") is { } id) all.TryAdd(id, m.Name); });
        return all;
    }

    /// <summary>Names of the game's buildables (DA_Build_*) in the value list, or null if it has none.</summary>
    HashSet<string>? GameBuildables()
    {
        if (!HasDump) return null;
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in DumpFiles)
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"DA_Build_([A-Za-z0-9_]+)\."))
                all.Add(m.Groups[1].Value);
        return all.Count > 0 ? all : null;
    }

    /// <summary>Part ids of the other installed mods with the name of their mod. Files with mistakes are left out.</summary>
    Dictionary<string, string> PartsOfOtherMods(Mod mod)
    {
        var all = new Dictionary<string, string>();
        foreach (var m in mods.List().Where(m => m.HasParts && m.Folder != mod.Folder))
            foreach (var file in JsonFiles(mods.DirOf(m), "parts"))
                Read(file, "parts", [], (p, _) => { if (p.ValueKind == JsonValueKind.Object && p.Str("id") is { } id) all.TryAdd(id, m.Name); });
        return all;
    }

    /// <summary>Part ids in the value list, or null without one. False: a mod had added this part when the list was made.</summary>
    Dictionary<string, bool>? GameParts()
    {
        var file = Path.Combine(DumpDir, "assets.json");
        if (!File.Exists(file)) return null;
        using var doc = JsonDocument.Parse(File.ReadAllText(file), Util.Lax);
        var catalog = doc.RootElement.EnumerateObject().FirstOrDefault(a => a.Name.Contains("DA_DCT_HardwareCatalog")).Value;
        if (catalog.ValueKind != JsonValueKind.Object || !catalog.TryGetProperty("Parts", out var list) || list.ValueKind != JsonValueKind.Object
            || !list.TryGetProperty("value", out var rows) || rows.ValueKind != JsonValueKind.Array) return null;
        var all = new Dictionary<string, bool>();
        foreach (var r in rows.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object))
            // The game's own parts are in a package with their name, parts of mods in the package of their base.
            if (r.Str("ID")?.ToLowerInvariant() is { } id)
                all[id] = r.Str("BuildDefinition")?.Contains($"/DA_Part_{id}.", StringComparison.OrdinalIgnoreCase) ?? true;
        return all;
    }

    // Sharing and log ------------------------------------------------------------------

    public string Pack(string id)
    {
        var mod = mods.Get(id);
        var dir = mods.DirOf(mod);
        Directory.CreateDirectory(env.PackedDir);
        var file = Path.Combine(env.PackedDir, $"{mod.Id}-v{Regex.Replace(mod.Version, "[^0-9A-Za-z.+-]", "_")}.zip");
        var tmp = file + ".tmp";
        File.Delete(tmp);
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(dir, f).Replace('\\', '/');
                // config.json holds this player's own settings; the mod writes a new one.
                if (rel.Split('/').Any(p => p[0] == '.') || rel == "config.json") continue;
                zip.CreateEntryFromFile(f, mod.Id + "/" + rel);
            }
        File.Move(tmp, file, true);
        return file;
    }

    public List<string> Log(bool onlyMods, int max = 400)
    {
        if (!File.Exists(game.Log)) return [];
        using var s = new StreamReader(new FileStream(game.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var lines = new Queue<string>();
        var fromMods = false;
        while (s.ReadLine() is { } line)
        {
            // Every message starts with a time. Lines without one continue the message above.
            if (Regex.IsMatch(line, @"^\[\d{4}-\d\d-\d\d ")) fromMods = line.Contains("[DCTModKit]", StringComparison.Ordinal);
            if (line.Trim() == "" || (onlyMods && !fromMods)) continue;
            lines.Enqueue(line);
            if (lines.Count > max) lines.Dequeue();
        }
        return [.. lines];
    }
}
