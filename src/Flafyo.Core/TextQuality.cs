using System.Text.RegularExpressions;

using System.Text.RegularExpressions;

namespace Flafyo.Core;

/// <summary>Helps ignore OCR garbage (moving camera, blur) and tiny OCR misreads of the same text.</summary>
public static class TextQuality
{
    private static readonly HashSet<string> ShortWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "i", "an", "am", "is", "it", "in", "on", "of", "to", "at", "as", "by", "do", "go", "he", "if", "me", "my",
        "no", "oh", "ok", "or", "so", "up", "us", "we", "yo", "hi", "be", "ye", "uh", "um", "hm", "mm",
        "mr", "mrs", "ms", "dr"
    };

    private static readonly char[] Punctuation = { '.', ',', '!', '?', ':', ';', '"', '\'', '(', ')', '-', '–', '—', '/', '+', '“', '”', '…' };
    private static readonly HashSet<string> ShortDialogueWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "help", "wait", "stop", "look", "yes", "yeah", "okay", "open", "run", "go", "no"
    };

    // These guards are intentionally limited to live region OCR. File translators use
    // LooksLikeText and must continue accepting markup placeholders and XML entities.
    private static readonly HashSet<string> RegionShortWords = new(ShortWords, StringComparer.OrdinalIgnoreCase)
    {
        "uh", "um", "hm", "mm", "mr", "mrs", "ms", "dr"
    };

    private static readonly Regex RegionHashtag = new(
        @"(?:^|\\s)#[\\p{L}\\p{N}_]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RegionKeyboardShortcut = new(
        @"^\\s*(?:(?:ctrl|control|alt|shift|win|windows|cmd|command)\\s*\\+\\s*)+(?:[a-z0-9]|f(?:[1-9]|1[0-2])|tab|esc|escape|enter|space|delete|home|end|insert|left|right|up|down)\\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex RegionEmbeddedOcrPunctuation = new(
        @"(?<=\\p{L})[!@#$%^&*_+=|~<>](?=\\p{L})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Hashtag = new(
        @"(?:^|\s)#[\p{L}\p{N}_]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex KeyboardShortcut = new(
        @"^\s*(?:(?:ctrl|control|alt|shift|win|windows|cmd|command)\s*\+\s*)+(?:[a-z0-9]|f(?:[1-9]|1[0-2])|tab|esc|escape|enter|space|delete|home|end|insert|left|right|up|down)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex EmbeddedOcrPunctuation = new(
        @"(?<=\p{L})[!@#$%^&*_+=|~<>](?=\p{L})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>True when the text looks like real words and not OCR noise.</summary>
    public static bool LooksLikeText(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        if (Hashtag.IsMatch(s) || KeyboardShortcut.IsMatch(s) || EmbeddedOcrPunctuation.IsMatch(s))
            return false;

        // Reject decorative symbols (for example bullets) rather than letting a few
        // correctly recognized letters turn a logo fragment into translatable text.
        if (s.Any(ch => !(char.IsLetterOrDigit(ch) || char.IsWhiteSpace(ch) || Punctuation.Contains(ch))))
            return false;

        int letters = 0, digits = 0, nonSpace = 0;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch)) continue;
            nonSpace++;
            if (char.IsLetter(ch)) letters++;
            else if (char.IsDigit(ch)) digits++;
        }
        if (letters < 3 || letters < nonSpace * 0.6) return false;

        // Game/video UI counters, timestamps, build labels and OCR-combined HUD values
        // are frequent false positives in both capture modes.
        if (digits >= 2 && digits > letters * 0.18) return false;

        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 1)
        {
            var single = words[0].Trim(Punctuation);
            // A short isolated OCR token (Yai, RTX, VSR, Oot...) is rarely dialogue.
            // Preserve common spoken commands and acknowledgements.
            if (single.Length < 5 && !ShortDialogueWords.Contains(single))
                return false;
            if (single.Length <= 5 && single.All(char.IsUpper)) return false;
        }

        // Ignore acronym-only HUD labels such as "RTX VSR" while preserving normal
        // all-caps headings with longer words (for example, "ACTIVE OBJECTIVES").
        if (words.Length > 1 && words.All(w =>
        {
            var core = w.Trim(Punctuation);
            return core.Length is >= 2 and <= 4 && core.All(ch => !char.IsLetter(ch) || char.IsUpper(ch));
        }))
            return false;

        int valid = 0;
        int suspiciousShortTokens = 0;
        for (int i = 0; i < words.Length; i++)
        {
            var core = words[i].Trim(Punctuation);
            if (core.Length == 0) continue;

            // A single key between "Press" and an instruction is legitimate ("Press E to open").
            bool keyBinding = core.Length == 1 && i == 1 && words.Length >= 3 &&
                (words[0].Equals("press", StringComparison.OrdinalIgnoreCase)
                 || words[0].Equals("hold", StringComparison.OrdinalIgnoreCase)
                 || words[0].Equals("tap", StringComparison.OrdinalIgnoreCase)
                 || words[0].Equals("hit", StringComparison.OrdinalIgnoreCase)
                 || words[0].Equals("use", StringComparison.OrdinalIgnoreCase));
            bool allowedShort = ShortWords.Contains(core) || keyBinding;

            // Unknown one- or two-letter fragments are a strong OCR-noise signal.
            if (core.Length <= 2 && !allowedShort) suspiciousShortTokens++;
            if (core.Length >= 3 || allowedShort) valid++;
        }

        if (suspiciousShortTokens >= 2 || (suspiciousShortTokens == 1 && words.Length <= 3))
            return false;

        return valid >= Math.Max(1, (words.Length + 1) / 2);
    }

    /// <summary>
    /// Stricter quality gate for live region OCR. This must not replace LooksLikeText
    /// in file translators, where characters such as &, [ and ] can be valid markup.
    /// </summary>
    public static bool LooksLikeRegionText(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        if (RegionHashtag.IsMatch(s) || RegionKeyboardShortcut.IsMatch(s) || RegionEmbeddedOcrPunctuation.IsMatch(s))
            return false;

        // Reject decorative OCR symbols while preserving punctuation commonly shown in subtitles.
        if (s.Any(ch => !(char.IsLetterOrDigit(ch) || char.IsWhiteSpace(ch) || Punctuation.Contains(ch)
            || ch is '–' or '—' or '+' or '&' or '[' or ']' or '{' or '}' or '@' or '
    public static bool IsJitterOf(string a, string b)
    {
        if (a == b) return true;
        if (a.Length < 12 || b.Length < 12 || Math.Abs(a.Length - b.Length) > 2) return false;
        if (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return false;
        int max = Math.Max(1, (int)(Math.Max(a.Length, b.Length) * 0.06));
        return Distance(a, b, max) <= max;
    }

    private static int Distance(string a, string b, int max)
    {
        var prev = new int[b.Length + 1]; var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i; int rowMin = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                if (cur[j] < rowMin) rowMin = cur[j];
            }
            if (rowMin > max) return max + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
 or '%' or '/' or '\\\\')))
            return false;

        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int suspiciousShortTokens = 0;
        foreach (var word in words)
        {
            var core = word.Trim(Punctuation);
            if (core.Length is > 0 and <= 2 && !RegionShortWords.Contains(core))
                suspiciousShortTokens++;
        }

        // A single unknown tiny token can be a valid key prompt ("Press E to open"),
        // but a cluster of these fragments is characteristic of an OCR misread.
        if (suspiciousShortTokens >= 2 || (suspiciousShortTokens == 1 && words.Length <= 3))
            return false;

        return LooksLikeText(s);
    }

    /// <summary>True when b is the same text as a with a few misread characters (not when text was added or removed at the end).</summary>
    public static bool IsJitterOf(string a, string b)
    {
        if (a == b) return true;
        if (a.Length < 12 || b.Length < 12 || Math.Abs(a.Length - b.Length) > 2) return false;
        if (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return false;
        int max = Math.Max(1, (int)(Math.Max(a.Length, b.Length) * 0.06));
        return Distance(a, b, max) <= max;
    }

    private static int Distance(string a, string b, int max)
    {
        var prev = new int[b.Length + 1]; var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i; int rowMin = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                if (cur[j] < rowMin) rowMin = cur[j];
            }
            if (rowMin > max) return max + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
