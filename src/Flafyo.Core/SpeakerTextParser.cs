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
        "PAUSED", "PAUSE", "SCORE", "TIME", "HELP", "OPTIONS", "SETTINGS", "MAP", "MENU"
    };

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
