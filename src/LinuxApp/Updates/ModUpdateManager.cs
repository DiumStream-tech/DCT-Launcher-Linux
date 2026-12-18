using System.Text.Json;

namespace DctLauncher;

/// <summary>Linux-side persistence for mod update preferences and a local update history.</summary>
sealed class ModUpdateManager(Env env)
{
    const int MaxHistory = 300;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public sealed record Preference(bool Paused = false, string IgnoredVersion = "");
    public sealed record HistoryItem(string ModId, string ModName, string FromVersion, string ToVersion,
        string Action, string Source, DateTime AtUtc);

    string PreferencesFile => Path.Combine(env.DataDir, "mod-update-preferences.json");
    string HistoryFile => Path.Combine(env.DataDir, "mod-update-history.json");

    public Dictionary<string, Preference> Preferences => Read<Dictionary<string, Preference>>(PreferencesFile) ?? [];

    public List<HistoryItem> History => [.. (Read<List<HistoryItem>>(HistoryFile) ?? [])
        .OrderByDescending(x => x.AtUtc).Take(MaxHistory)];

    public void SetPaused(string id, bool paused)
    {
        RequireId(id);
        var all = Preferences;
        var current = all.GetValueOrDefault(id) ?? new Preference();
        var next = current with { Paused = paused };
        if (!next.Paused && next.IgnoredVersion.Length == 0) all.Remove(id);
        else all[id] = next;
        Save(PreferencesFile, all);
    }

    /// <summary>Ignores one exact release, not all future versions. Empty version clears the ignore rule.</summary>
    public void IgnoreVersion(string id, string version)
    {
        RequireId(id);
        if (version.Length > 64) throw new UserError(T("The version number is not valid."));
        var all = Preferences;
        var current = all.GetValueOrDefault(id) ?? new Preference();
        var next = current with { IgnoredVersion = version.Trim() };
        if (!next.Paused && next.IgnoredVersion.Length == 0) all.Remove(id);
        else all[id] = next;
        Save(PreferencesFile, all);
    }

    public void Record(string id, string name, string from, string to, string action, string source)
    {
        if (!ModFolder.IsId(id) || from.Length == 0 || to.Length == 0 || from == to) return;
        var all = Read<List<HistoryItem>>(HistoryFile) ?? [];
        all.Insert(0, new HistoryItem(id, name, from, to, action, source, DateTime.UtcNow));
        if (all.Count > MaxHistory) all.RemoveRange(MaxHistory, all.Count - MaxHistory);
        // A failed history write must never make an already completed mod installation look unsuccessful.
        try { Save(HistoryFile, all); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void RequireId(string id)
    {
        if (!ModFolder.IsId(id)) throw new UserError(T("The mod id is not valid."));
    }

    static T? Read<T>(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json) : default; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return default; }
    }

    static void Save<T>(string file, T value) => Util.WriteText(file, JsonSerializer.Serialize(value, Json));
}
