using System.Text.RegularExpressions;

namespace Flafyo.Core;

/// <summary>
/// Cleans region OCR line-by-line before flattening it into dialogue. A standalone character
/// label immediately above dialogue is retained as a speaker prefix, not translated as a word.
/// </summary>
public static class RegionOcrTextBuilder
{
    private static readonly Regex InlineTitleSpeaker = new(
        @"^\\s*(?<name>\\p{Lu}[\\p{Ll}\\p{M}'’\\-]{2,23}(?:\\s+\\p{Lu}[\\p{Ll}\\p{M}'’\\-]{1,23}){0,2})\\.\\s+(?<body>(?:Mrs|Mr|Ms|Dr)\\.\\s+\\S.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> NonSpeakerLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "WARNING", "CAUTION", "OBJECTIVE", "OBJECTIVES", "MISSION", "QUEST", "QUESTS",
        "INVENTORY", "HEALTH", "LEVEL", "CHAPTER", "TUTORIAL", "STATUS", "LOADING",
        "PAUSED", "PAUSE", "SCORE", "TIME", "HELP", "OPTIONS", "SETTINGS", "MAP", "MENU",
        "WAIT", "STOP", "LOOK", "YES", "NO", "OK", "OPEN", "RUN", "GO", "EXIT", "START",
        "CONTINUE", "WANTED"
    };

    public static string Build(IEnumerable<string?> rawLines)
    {
        var lines = rawLines
            .Select(TextNormalizer.Normalize)
            .Where(line => line.Length > 0)
            .ToList();

        if (lines.Count == 0) return "";

        // Some subtitle fonts make the speaker separator look like a full stop.
        // Repair only the high-confidence "Name. Mr./Mrs./Ms./Dr. ..." pattern.
        for (int i = 0; i < lines.Count; i++)
        {
            var match = InlineTitleSpeaker.Match(lines[i]);
            if (!match.Success) continue;
            var name = match.Groups["name"].Value.Trim();
            if (name.Length is >= 3 and <= 36 && !NonSpeakerLabels.Contains(name))
                lines[i] = name + ": " + match.Groups["body"].Value.Trim();
        }

        // A character name is often rendered as its own line above the subtitle. Keep it
        // as a speaker cue so the translator sees only the actual dialogue.
        if (IsStandaloneSpeakerLabel(lines[0]))
        {
            if (lines.Count == 1) return "";
            var dialogueLines = lines.Skip(1)
                .Where(line => TextQuality.LooksLikeText(line) || SpeakerTextParser.IsSpeakerCue(line))
                .ToList();
            if (dialogueLines.Count == 0) return "";
            return TextNormalizer.Normalize(lines[0].TrimEnd(':') + ": " + string.Join(" ", dialogueLines));
        }

        var validLines = lines
            .Where(line => TextQuality.LooksLikeText(line) || SpeakerTextParser.IsSpeakerCue(line))
            .ToList();
        return TextNormalizer.Normalize(string.Join(" ", validLines));
    }

    private static bool IsStandaloneSpeakerLabel(string line)
    {
        var candidate = line.Trim();
        if (candidate.EndsWith(':')) candidate = candidate[..^1].Trim();
        if (candidate.Length is < 3 or > 24 || NonSpeakerLabels.Contains(candidate))
            return false;
        if (!char.IsUpper(candidate[0])) return false;
        return candidate.All(ch => char.IsLetter(ch) || ch is '\'' or '’' or '-');
    }
}
