namespace Flafyo.Core;

public static class TextSegments
{
    public static List<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    public static IEnumerable<string> SplitLongText(string text, int maxLength = 650)
    {
        if (maxLength < 2) throw new ArgumentOutOfRangeException(nameof(maxLength));
        text = text.Trim();
        while (text.Length > maxLength)
        {
            int cut = text.LastIndexOf(' ', maxLength);
            if (cut < maxLength / 2) cut = maxLength;
            if (char.IsHighSurrogate(text[cut - 1]) && char.IsLowSurrogate(text[cut])) cut--;
            yield return text[..cut].Trim();
            text = text[cut..].Trim();
        }
        if (text.Length > 0) yield return text;
    }
}
