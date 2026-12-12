using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DctLauncher;

public sealed record Choice(object Value, string Label);

/// <summary>
/// One setting a mod describes under "settings" in its mod.json. Type: bool, number, choice or key.
/// Current is what config.json holds now; NotAllowed shows a value there that the mod does not allow.
/// </summary>
public sealed record Setting(string Key, string Type, string Label, string Help, object Default,
    double? Min, double? Max, double? Step, string Unit, List<Choice> Options)
{
    public object Current { get; init; } = Default;
    public string NotAllowed { get; init; } = "";

    /// <summary>The value if the mod allows it, or null.</summary>
    public object? Accept(JsonElement e) => (Type, e.ValueKind) switch
    {
        ("bool", JsonValueKind.True) => true,
        ("bool", JsonValueKind.False) => false,
        ("number", JsonValueKind.Number) when e.TryGetDouble(out var n) && n >= Min && n <= Max && OnStep(n) => n,
        ("choice" or "key", _) => ModSettings.Scalar(e) is { } v && Options.Any(o => o.Value.Equals(v)) ? v : null,
        _ => null,
    };

    // The last value may be off by a rounding error: 0.1 + 0.2 is not exactly 0.3.
    bool OnStep(double n) => Step is not { } s || Math.Abs((n - Min!.Value) / s - Math.Round((n - Min.Value) / s)) < 1e-6;
}

public static class ModSettings
{
    const int MaxSettings = 60, MaxOptions = 60;
    static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Reads the list "settings" of a mod.json. Entries with mistakes are left out and named in issues.</summary>
    public static List<Setting> Parse(JsonElement manifest, string lang, List<string>? issues = null)
    {
        var list = new List<Setting>();
        if (manifest.ValueKind != JsonValueKind.Object || !manifest.TryGetProperty("settings", out var all)) return list;
        if (all.ValueKind != JsonValueKind.Array) { issues?.Add(T("mod.json: \"settings\" must be a list.")); return list; }
        var i = 0;
        foreach (var e in all.EnumerateArray())
        {
            i++;
            try
            {
                var s = One(e, lang);
                if (list.Any(o => o.Key == s.Key || o.Key.StartsWith(s.Key + ".") || s.Key.StartsWith(o.Key + ".")))
                    throw new UserError(F($"\"{s.Key}\" clashes with another setting."));
                if (list.Count == MaxSettings) throw new UserError(F($"Only {MaxSettings} settings are shown."));
                list.Add(s);
            }
            catch (UserError x) { issues?.Add(F($"mod.json, setting {i}: {x.Message}")); }
        }
        return list;
    }

    static Setting One(JsonElement e, string lang)
    {
        var key = e.Str("key") ?? "";
        if (!Regex.IsMatch(key, @"^[A-Za-z_]\w*(\.[A-Za-z_]\w*){0,2}\z", RegexOptions.ECMAScript)) throw new UserError(T("\"key\" is missing or not valid."));
        var type = e.Str("type") ?? "";
        double? Number(string name) => !e.TryGetProperty(name, out var v) ? null
            : v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : throw new UserError(F($"{key}: \"{name}\" must be a number."));
        var (min, max, step) = type == "number" ? (Number("min"), Number("max"), Number("step")) : (null, null, null);
        var options = new List<Choice>();
        switch (type)
        {
            case "bool": break;
            case "number":
                if (min == null || max == null || min >= max) throw new UserError(F($"{key}: a number needs \"min\" and \"max\"."));
                if (step <= 0) throw new UserError(F($"{key}: \"step\" must be greater than 0."));
                break;
            case "key": options = [.. Keys.Select(k => new Choice(k, KeyName(k)))]; break;
            case "choice":
                if (e.TryGetProperty("options", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var o in list.EnumerateArray().Take(MaxOptions))
                    {
                        var value = Scalar(o.ValueKind == JsonValueKind.Object && o.TryGetProperty("value", out var v) ? v : o)
                            ?? throw new UserError(F($"{key}: every option needs a value."));
                        var label = o.ValueKind == JsonValueKind.Object ? Text(o, "label", lang, 80) : "";
                        options.Add(new Choice(value, label == "" ? Show(value) : label));
                    }
                if (options.Count < 2) throw new UserError(F($"{key}: a choice needs at least two \"options\"."));
                break;
            default: throw new UserError(F($"{key}: \"type\" must be bool, number, choice or key."));
        }
        var name = Text(e, "label", lang, 80);
        var s = new Setting(key, type, name == "" ? key : name, Text(e, "help", lang, 400), "", min, max, step, Text(e, "unit", lang, 12), options);
        var def = (e.TryGetProperty("default", out var d) ? s.Accept(d) : null)
            ?? throw new UserError(F($"{key}: \"default\" is missing or not an allowed value."));
        return s with { Default = def, Current = def };
    }

    /// <summary>A text, or one per language: { "en": "...", "de": "..." }. English is used if the language is missing.</summary>
    static string Text(JsonElement e, string name, string lang, int max)
    {
        var t = e.Str(name) ?? (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var o)
            ? o.Str(lang) ?? o.Str("en") ?? (o.ValueKind == JsonValueKind.Object ? o.EnumerateObject().Select(p => o.Str(p.Name)).FirstOrDefault(x => x != null) : null) : null) ?? "";
        t = t.Trim();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }

    internal static object? Scalar(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number when e.TryGetDouble(out var n) && double.IsFinite(n) => n,
        _ => null,
    };
    static string Show(object v) => v is double d ? d.ToString(CultureInfo.InvariantCulture) : v.ToString()!;
    static string Json(object v) => JsonSerializer.Serialize(v, Plain);

    // config.json ----------------------------------------------------------------------

    /// <summary>Fills in what the player's config.json holds now.</summary>
    public static List<Setting> WithCurrent(List<Setting> settings, string configFile)
    {
        if (!File.Exists(configFile)) return settings;
        using var doc = Read(configFile);
        return [.. settings.Select(s =>
        {
            var e = doc.RootElement;
            foreach (var part in s.Key.Split('.'))
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(part, out e)) return s;
            var raw = e.GetRawText();
            return s.Accept(e) is { } v ? s with { Current = v } : s with { NotAllowed = raw.Length > 40 ? raw[..39] + "…" : raw };
        })];
    }

    static JsonDocument Read(string file)
    {
        try
        {
            var doc = JsonDocument.Parse(File.ReadAllText(file), Util.Lax);
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
            doc.Dispose();
            throw new UserError(T("The config.json of this mod is not valid. Fix it, or delete it to use the default values."));
        }
        catch (JsonException e)
        {
            throw new UserError(F($"The config.json of this mod has a mistake near line {e.LineNumber + 1}. Fix it, or delete it to use the default values."));
        }
    }

    /// <summary>
    /// Writes changed values into config.json. Comments, order and everything the mod does not describe stay.
    /// Values that are not allowed are refused before anything is written.
    /// </summary>
    public static void Save(List<Setting> settings, JsonElement values, string configFile)
    {
        var now = WithCurrent(settings, configFile);
        var wanted = now.ToDictionary(s => s.Key, s => s.Current);
        foreach (var p in values.EnumerateObject())
        {
            var s = now.FirstOrDefault(x => x.Key == p.Name) ?? throw new UserError(F($"This mod has no setting called {p.Name}."));
            wanted[s.Key] = s.Accept(p.Value) ?? throw new UserError(F($"{s.Label}: this value is not allowed. Nothing was saved."));
        }
        var text = File.Exists(configFile) ? File.ReadAllText(configFile) : "{}";
        var before = text;
        foreach (var s in now.Where(s => s.NotAllowed != "" || !wanted[s.Key].Equals(s.Current)))
        {
            // The ModKit replaces a whole default table with the one in config.json. A new table must be complete.
            var parent = s.Key.LastIndexOf('.') is var dot and > 0 ? s.Key[..(dot + 1)] : null;
            if (parent != null && !JsonEdit.Has(text, parent.TrimEnd('.').Split('.')))
                foreach (var o in now.Where(o => o.Key.StartsWith(parent) && o.Key != s.Key))
                    text = JsonEdit.Set(text, o.Key.Split('.'), Json(wanted[o.Key]));
            text = JsonEdit.Set(text, s.Key.Split('.'), Json(wanted[s.Key]));
        }
        if (text != before) Util.WriteText(configFile, text);
    }

    // Names as in UE4SS' Key table.
    static readonly string[] Keys =
    [
        .. Enumerable.Range(1, 12).Select(i => "F" + i), .. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()),
        "ZERO", "ONE", "TWO", "THREE", "FOUR", "FIVE", "SIX", "SEVEN", "EIGHT", "NINE",
        "PAGE_UP", "PAGE_DOWN", "HOME", "END", "INS", "DEL", "UP_ARROW", "DOWN_ARROW", "LEFT_ARROW", "RIGHT_ARROW",
        "NUM_ZERO", "NUM_ONE", "NUM_TWO", "NUM_THREE", "NUM_FOUR", "NUM_FIVE", "NUM_SIX", "NUM_SEVEN", "NUM_EIGHT", "NUM_NINE",
    ];
    static string KeyName(string k)
    {
        string[] digits = ["ZERO", "ONE", "TWO", "THREE", "FOUR", "FIVE", "SIX", "SEVEN", "EIGHT", "NINE"];
        if (Array.IndexOf(digits, k) is var d and >= 0) return d.ToString();
        if (k.StartsWith("NUM_")) return T("Numpad") + " " + Array.IndexOf(digits, k[4..]);
        if (k.Length <= 3 && k is not ("INS" or "DEL" or "END")) return k;
        return string.Join(' ', k.Split('_').Select(w => w[0] + w[1..].ToLowerInvariant()));
    }
}

/// <summary>Changes single values in JSON text and keeps everything else, including comments.</summary>
public static class JsonEdit
{
    static readonly JsonReaderOptions Lax = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static bool Has(string text, string[] path)
    {
        var json = Encoding.UTF8.GetBytes(text);
        var at = Root(json);
        foreach (var name in path)
        {
            if (json[at] != '{' || Find(json, at, name, out _) is not { } v) return false;
            at = v.Start;
        }
        return true;
    }

    public static string Set(string text, string[] path, string value)
    {
        var json = Encoding.UTF8.GetBytes(text);
        var line = text.Contains('\n') && !text.Contains("\r\n") ? "\n" : "\r\n";
        var at = Root(json);
        for (var i = 0; i < path.Length; i++)
        {
            if (Find(json, at, path[i], out var any) is { } v)
            {
                if (i == path.Length - 1) return Replace(json, v.Start, v.End, value);
                if (json[v.Start] != '{') return Replace(json, v.Start, v.End, Nest(path[(i + 1)..], value));
                at = v.Start;
                continue;
            }
            var pad = new string(' ', 2 * (i + 1));
            return Replace(json, at + 1, at + 1, $"{line}{pad}\"{path[i]}\": {Nest(path[(i + 1)..], value)}" + (any ? "," : line + pad[2..]));
        }
        return text;
    }

    static string Nest(string[] path, string value) => path.Aggregate((Open: "", Close: ""), (x, p) => (x.Open + $"{{ \"{p}\": ", " }" + x.Close)) is var n
        ? n.Open + value + n.Close : value;

    static string Replace(byte[] json, int start, int end, string value) =>
        Encoding.UTF8.GetString(json, 0, start) + value + Encoding.UTF8.GetString(json, end, json.Length - end);

    static int Root(byte[] json)
    {
        var r = new Utf8JsonReader(json, Lax);
        r.Read();
        return (int)r.TokenStartIndex;
    }

    /// <summary>Where the value of a property lies. The last one counts, like in every JSON reader.</summary>
    static (int Start, int End)? Find(byte[] json, int at, string name, out bool any)
    {
        var r = new Utf8JsonReader(json.AsSpan(at), Lax);
        (int, int)? found = null;
        any = false;
        r.Read();
        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
        {
            any = true;
            var hit = r.ValueTextEquals(name);
            r.Read();
            var start = at + (int)r.TokenStartIndex;
            r.Skip();
            if (hit) found = (start, at + (int)r.BytesConsumed);
        }
        return found;
    }
}
