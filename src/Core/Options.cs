using System.Text.Json;

namespace DctLauncher;

/// <summary>Choices of the player about the launcher itself, in options.json next to the other settings.</summary>
/// <param name="DailyBackup">Before the game starts, back up the saves if there is no backup from today yet.</param>
/// <param name="CloseOnPlay">Close the launcher once the game was started.</param>
public sealed record Options(bool DailyBackup = true, bool CloseOnPlay = false)
{
    static string FileOf(Env env) => Path.Combine(env.DataDir, "options.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static Options Load(Env env)
    {
        try { return File.Exists(FileOf(env)) ? JsonSerializer.Deserialize<Options>(File.ReadAllText(FileOf(env)), Json) ?? new() : new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(Env env) => Util.WriteText(FileOf(env), JsonSerializer.Serialize(this, Json));
}
