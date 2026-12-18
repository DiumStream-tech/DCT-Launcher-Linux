global using static DctLauncher.Lang;
using System.Globalization;
using System.Text.Json;

namespace DctLauncher;

/// <summary>
/// The language of the launcher. The English texts in the code are the keys of lang/de.json, for the page as well.
/// A text without a translation is shown in English. To add a language, add a file next to de.json.
/// </summary>
public static class Lang
{
    public const string LikeWindows = "auto";
    static readonly Dictionary<string, Dictionary<string, string>> Files = ReadAll();

    /// <summary>Code and name of every language the launcher can show.</summary>
    public static IReadOnlyDictionary<string, string> All { get; } =
        new Dictionary<string, string>(Files.Select(f => KeyValuePair.Create(f.Key, f.Value["_name"])).Prepend(KeyValuePair.Create("en", "English")));

    /// <summary>What the player chose: "auto" or a code from All.</summary>
    public static string Chosen { get; private set; } = "en";
    public static string Shown { get; private set; } = "en";
    public static string Windows => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    /// <summary>Mods may have texts in languages the launcher does not know.</summary>
    public static string ForMods => Chosen == LikeWindows ? Windows : Chosen;
    public static IReadOnlyDictionary<string, string> Texts { get; private set; } = new Dictionary<string, string>();

    public static void Use(string? choice)
    {
        Chosen = choice != null && All.ContainsKey(choice) ? choice : LikeWindows;
        Shown = All.ContainsKey(ForMods) ? ForMods : "en";
        Texts = Files.GetValueOrDefault(Shown) ?? [];
    }

    static string SettingsFile(Env env) => Path.Combine(env.DataDir, "language.txt");

    public static void Load(Env env)
    {
        string? saved = null;
        try { if (File.Exists(SettingsFile(env))) saved = File.ReadAllText(SettingsFile(env)).Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Use(saved);
    }

    public static void Save(Env env, string choice)
    {
        Util.WriteText(SettingsFile(env), choice == LikeWindows || All.ContainsKey(choice) ? choice : LikeWindows);
        Use(choice);
    }

    /// <summary>Translates a fixed text.</summary>
    public static string T(string text) => Texts.GetValueOrDefault(text, text);

    /// <summary>Translates a text with values. $"Update {name}" has the key "Update {0}".</summary>
    public static string F(FormattableString text) => string.Format(CultureInfo.InvariantCulture, T(text.Format), text.GetArguments());

    static Dictionary<string, Dictionary<string, string>> ReadAll()
    {
        var assembly = typeof(Lang).Assembly;
        var all = new Dictionary<string, Dictionary<string, string>>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("lang/")).Order())
        {
            using var s = assembly.GetManifestResourceStream(name)!;
            all[Path.GetFileNameWithoutExtension(name)] = JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
        }
        return all;
    }
}
