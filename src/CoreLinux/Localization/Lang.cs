global using static DctLauncher.Lang;
using System.Globalization;
using System.Text.Json;

namespace DctLauncher;

public static class Lang
{
    public const string LikeSystem = "auto";
    static readonly Dictionary<string, Dictionary<string, string>> Files = ReadAll();

    public static IReadOnlyDictionary<string, string> All { get; } =
        Files.ToDictionary(f => f.Key, f => f.Value["_name"]);

    public static string Chosen { get; private set; } = "en";
    public static string Shown { get; private set; } = "en";
    public static string SystemLanguage
    {
        get
        {
            var culture = CultureInfo.CurrentUICulture;
            if (culture.Equals(CultureInfo.InvariantCulture))
                culture = CultureInfo.CurrentCulture;
            return culture.TwoLetterISOLanguageName;
        }
    }
    public static string ForMods => Chosen == LikeSystem ? SystemLanguage : Chosen;
    public static IReadOnlyDictionary<string, string> Texts { get; private set; } = Files["en"];

    public static void Use(string? choice)
    {
        Chosen = choice != null && (choice == LikeSystem || All.ContainsKey(choice)) ? choice : LikeSystem;
        Shown = All.ContainsKey(ForMods) ? ForMods : "en";

        var texts = new Dictionary<string, string>(Files["en"]);
        if (Shown != "en")
            foreach (var item in Files[Shown])
                texts[item.Key] = item.Value;

        Texts = texts;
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
        Util.WriteText(SettingsFile(env), choice == LikeSystem || All.ContainsKey(choice) ? choice : LikeSystem);
        Use(choice);
    }

    public static string T(string text) => Texts.GetValueOrDefault(text, Files["en"].GetValueOrDefault(text, text));

    public static string F(FormattableString text) =>
        string.Format(CultureInfo.InvariantCulture, T(text.Format), text.GetArguments());

    static Dictionary<string, Dictionary<string, string>> ReadAll()
    {
        var assembly = typeof(Lang).Assembly;
        var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("lang/", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var locale = Path.GetFileNameWithoutExtension(name);
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                ?? throw new InvalidDataException($"Language resource '{name}' is empty or invalid.");
            if (!values.TryGetValue("_name", out var displayName) || string.IsNullOrWhiteSpace(displayName))
                throw new InvalidDataException($"Language resource '{name}' has no valid _name.");
            if (!all.TryAdd(locale, values))
                throw new InvalidDataException($"Duplicate language resource '{locale}'.");
        }

        if (!all.ContainsKey("en"))
            throw new InvalidDataException("The required English language resource lang/en.json is missing.");

        return all;
    }
}
