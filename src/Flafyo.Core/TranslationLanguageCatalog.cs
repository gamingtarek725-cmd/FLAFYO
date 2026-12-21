namespace Flafyo.Core;

/// <summary>
/// Explicit translation-language capabilities for the currently shipped desktop engines.
/// This is intentionally a finite tested shortlist, not a claim that every language pair works.
/// </summary>
public sealed record TranslationLanguage(
    string Code,
    string DisplayName,
    string NllbCode,
    bool OnlineAvailable,
    bool OfflineNllbAvailable,
    bool OfflineMarianAvailable,
    bool IsRightToLeft);

public static class TranslationLanguageCatalog
{
    private static readonly TranslationLanguage[] Items =
    [
        new("en", "English", "eng_Latn", true, true, true, false),
        new("ar", "العربية", "arb_Arab", true, true, true, true),
        new("es", "Español", "spa_Latn", true, true, false, false),
        new("fr", "Français", "fra_Latn", true, true, false, false),
        new("de", "Deutsch", "deu_Latn", true, true, false, false),
        new("it", "Italiano", "ita_Latn", true, true, false, false),
        new("pt", "Português", "por_Latn", true, true, false, false),
        new("ru", "Русский", "rus_Cyrl", true, true, false, false),
        new("ja", "日本語", "jpn_Jpan", true, true, false, false),
        new("ko", "한국어", "kor_Hang", true, true, false, false),
        new("zh-CN", "中文 (简体)", "zho_Hans", true, true, false, false),
        new("tr", "Türkçe", "tur_Latn", true, true, false, false)
    ];

    public static IReadOnlyList<TranslationLanguage> All => Items;

    public static bool TryGet(string code, out TranslationLanguage language)
    {
        language = Items.FirstOrDefault(item =>
            string.Equals(item.Code, code, StringComparison.OrdinalIgnoreCase))!;
        return language != null;
    }

    public static bool TryGetNllbCode(string code, out string nllbCode)
    {
        if (TryGet(code, out var language) && language.OfflineNllbAvailable)
        {
            nllbCode = language.NllbCode;
            return true;
        }
        nllbCode = "";
        return false;
    }

    public static bool SupportsOfflineMarian(string source, string target) =>
        string.Equals(source, "en", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(target, "ar", StringComparison.OrdinalIgnoreCase);
}
