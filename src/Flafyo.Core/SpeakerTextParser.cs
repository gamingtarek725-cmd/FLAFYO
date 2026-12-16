using System.Text.RegularExpressions;

namespace Flafyo.Core;

/// <summary>A detected game speaker label and the translated dialogue that follows it.</summary>
public sealed record SpeakerText(string Name, string Body);

/// <summary>
/// Recognizes common subtitle speaker cues such as "Tommy:" and keeps the name separate
/// from the Arabic dialogue so the UI can render it with an independent color.
/// </summary>
public static class SpeakerTextParser
{
    private static readonly Regex Prefix = new(
        @"^\s*(?<name>[\p{Lu}][\p{L}\p{M}0-9'’.-]*(?:\s+[\p{Lu}][\p{L}\p{M}0-9'’.-]*){0,2})\s*:\s*(?<body>.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TranslatedPrefix = new(
        @"^\s*(?<name>[^:\r\n]{1,36})\s*:\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> NonSpeakerLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "WARNING", "CAUTION", "OBJECTIVE", "OBJECTIVES", "MISSION", "QUEST", "QUESTS",
        "INVENTORY", "HEALTH", "LEVEL", "CHAPTER", "TUTORIAL", "STATUS", "LOADING",
        "PAUSED", "PAUSE", "SCORE", "TIME", "HELP", "OPTIONS", "SETTINGS", "MAP", "MENU",
        "ACTIVE QUESTS", "MAIN MENU", "NEW GAME", "LOAD GAME", "GAME OVER", "MISSION FAILED",
        "FIND", "OPEN", "RUN", "GO", "LOOK", "STOP", "START", "CONTINUE", "EXIT",
        "SELECT", "PRESS", "HOLD", "TALK", "USE", "TAKE", "FOLLOW", "ATTACK", "DEFEND",
        "SAVE", "LOAD", "BACK", "RETURN", "RESUME", "YES", "NO", "OK", "WAIT", "WANTED",
        "YEAH", "SURE", "THANKS", "HELLO", "HEY", "SORRY", "PLEASE",
        "NPC", "FPS", "GPU", "CPU", "HUD", "XP", "DLC", "HP", "MP"
    };

    private static readonly HashSet<string> ShortStandaloneNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CJ", "AJ", "JD", "JJ"
    };

    /// <summary>
    /// Identifies a likely character label on its own OCR line. Callers must also verify
    /// that a dialogue line is immediately below it and geometrically aligned before joining.
    /// </summary>
    public static bool IsStandaloneSpeakerLabel(string? sourceLine)
    {
        if (string.IsNullOrWhiteSpace(sourceLine)) return false;
        var candidate = sourceLine.Trim();
        if (candidate.Contains(':') || candidate.Length > 36 || NonSpeakerLabels.Contains(candidate))
            return false;

        var words = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is < 1 or > 3) return false;

        if (words.Length == 1 && candidate.Length < 3 && !ShortStandaloneNames.Contains(candidate))
            return false;

        foreach (var word in words)
        {
            if (word.Length < 2 || !char.IsUpper(word[0])) return false;
            if (word.Any(ch => !(char.IsLetter(ch) || ch is '\'' or '’' or '-')))
                return false;
            // Preserve all-caps character names (for example, ALI) while rejecting
            // one/two-letter acronyms unless they are known short character labels.
            if (!word.Any(char.IsLower) && word.Length <= 2 && !ShortStandaloneNames.Contains(word))
                return false;
        }

        return true;
    }

    public static bool IsSpeakerCue(string? sourceLine) =>
        TryGetSpeakerName(sourceLine, out _) &&
        Prefix.Match(sourceLine!).Groups["body"].Value.Length == 0;

    public static bool HasSpeakerPrefix(string? sourceText) =>
        TryGetSpeakerName(sourceText, out _);

    /// <summary>Returns only dialogue text when OCR recognized a "Speaker: dialogue" prefix.</summary>
    public static string GetTranslationBody(string? sourceText)
    {
        if (string.IsNullOrWhiteSpace(sourceText)) return "";
        var match = Prefix.Match(sourceText);
        if (!match.Success) return sourceText.Trim();

        var candidate = match.Groups["name"].Value.Trim();
        if (candidate.Length is < 2 or > 36 || NonSpeakerLabels.Contains(candidate))
            return sourceText.Trim();

        var body = match.Groups["body"].Value.Trim();
        return body.Length > 0 ? body : sourceText.Trim();
    }

    public static bool TryGetSpeakerName(string? sourceText, out string speakerName)
    {
        speakerName = "";
        if (string.IsNullOrWhiteSpace(sourceText)) return false;

        var match = Prefix.Match(sourceText);
        if (!match.Success) return false;

        var candidate = match.Groups["name"].Value.Trim();
        if (candidate.Length is < 2 or > 36 || NonSpeakerLabels.Contains(candidate)) return false;
        speakerName = candidate;
        return true;
    }

    public static SpeakerText? Parse(ScreenBlock block, string translated)
    {
        if (block.Kind == BlockKind.Heading) return null;
        return Parse(block.Text, translated);
    }

    public static SpeakerText? Parse(string source, string translated)
    {
        if (!TryGetSpeakerName(source, out var name)) return null;

        var body = translated?.Trim() ?? "";
        var translatedPrefix = TranslatedPrefix.Match(body);
        if (translatedPrefix.Success &&
            string.Equals(translatedPrefix.Groups["name"].Value.Trim(), name, StringComparison.OrdinalIgnoreCase))
        {
            body = body[translatedPrefix.Length..].TrimStart();
        }

        return new SpeakerText(name, body);
    }
}
