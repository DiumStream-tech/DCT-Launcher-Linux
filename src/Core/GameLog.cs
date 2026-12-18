using System.Text.RegularExpressions;

namespace DctLauncher;

/// <summary>The UE4SS log of the game, to see what mods do.</summary>
public sealed class GameLog(Game game)
{
    public List<string> Lines(bool onlyMods, int max = 400)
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
