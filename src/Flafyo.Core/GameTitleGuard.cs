using System.Text.RegularExpressions;

namespace Flafyo.Core;

/// <summary>
/// Protects common game franchises and character names from being translated literally.
/// The numeric markers follow the same placeholder convention used by game-file translation.
/// </summary>
public static class GameTitleGuard
{
    private static readonly string[] Names =
    {
        "Red Dead Redemption", "Grand Theft Auto", "Assassin's Creed", "The Last of Us",
        "The Walking Dead", "PC Building Simulator", "Need for Speed Most Wanted Black Edition",
        "Need for Speed Most Wanted", "Ravenfield", "Raven Field", "iRacing Arcade", "Dying Light",
        "Resident Evil Village", "Resident Evil", "Far Cry", "Call of Duty", "God of War",
        "Tomb Raider", "Cyberpunk 2077", "Need for Speed", "Forza Horizon", "Mortal Kombat",
        "Street Fighter", "Metal Gear Solid", "Silent Hill", "Final Fantasy", "The Witcher",
        "Dark Souls", "Elden Ring", "Counter-Strike", "League of Legends", "Gears of War",
        "BioShock", "Borderlands", "Watch Dogs", "Splinter Cell", "Apex Legends",
        "PUBG Mobile", "PUBG", "Minecraft", "Fortnite", "Valorant", "Overwatch", "Battlefield",
        "Halo", "Audacity", "Tommy", "Ellie", "Joel", "Lara Croft", "Leon Kennedy", "Jill Valentine",
        "Kyle Crane", "Rais", "Zere", "Harran",
        "Kratos", "Atreus", "Arthur Morgan", "John Marston", "Nathan Drake", "Master Chief",
        "Geralt", "Ciri", "Ezio", "Altair", "Aloy"
    };

    private static readonly Regex NamePattern = new(
        @"(?<![\p{L}\p{N}])(?:" +
        string.Join("|", Names.OrderByDescending(x => x.Length).Select(Regex.Escape)) +
        @")(?:\s+(?:[0-9]{1,3}|[IVX]{1,4}))?(?![\p{L}\p{N}])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex MarkerPattern = new(
        @"\[\s*([0-9\u0660-\u0669]{1,3})\s*\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Protect(string text, out IReadOnlyList<string> protectedNames)
    {
        var names = new List<string>();
        var protectedText = NamePattern.Replace(text, match =>
        {
            names.Add(match.Value);
            return $"[{names.Count}]";
        });
        protectedNames = names;
        return protectedText;
    }

    public static string Restore(string translated, IReadOnlyList<string> protectedNames)
    {
        if (protectedNames.Count == 0) return translated;
        var seen = new HashSet<int>();
        var restored = MarkerPattern.Replace(translated, match =>
        {
            int index = ParseDigits(match.Groups[1].Value);
            if (index < 1 || index > protectedNames.Count || !seen.Add(index)) return match.Value;
            return protectedNames[index - 1];
        });
        // If the model dropped or duplicated a marker, leave the output untouched rather
        // than inserting a title at a guessed position.
        return seen.Count == protectedNames.Count ? restored : translated;
    }

    private static int ParseDigits(string value)
    {
        int result = 0;
        foreach (char c in value)
            result = result * 10 + (c >= '\u0660' && c <= '\u0669' ? c - '\u0660' : c - '0');
        return result;
    }
}
