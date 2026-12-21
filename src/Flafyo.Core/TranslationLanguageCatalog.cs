namespace Flafyo.Core;

/// <summary>
/// Explicit translation-language capabilities for the currently shipped desktop engines.
/// This is intentionally a finite tested shortlist, not a claim that every language pair works.
/// </summary>
public sealed record TranslationLanguage(
    string Code,
    string DisplayName,
    string NllbCode,
    string WindowsOcrTag,
    bool OnlineAvailable,
    bool OfflineNllbAvailable,
    bool OfflineMarianAvailable,
    bool IsRightToLeft);

public static class TranslationLanguageCatalog
{
    private static readonly TranslationLanguage[] Items =
    [
        new("en", "English", "eng_Latn", "en-US", true, true, true, false),
        new("ar", "العربية", "arb_Arab", "ar-SA", true, true, true, true),
        new("es", "Español", "spa_Latn", "es-ES", true, true, false, false),
        new("fr", "Français", "fra_Latn", "fr-FR", true, true, false, false),
        new("de", "Deutsch", "deu_Latn", "de-DE", true, true, false, false),
        new("it", "Italiano", "ita_Latn", "it-IT", true, true, false, false),
        new("pt", "Português", "por_Latn", "pt-BR", true, true, false, false),
        new("ru", "Русский", "rus_Cyrl", "ru-RU", true, true, false, false),
        new("ja", "日本語", "jpn_Jpan", "ja-JP", true, true, false, false),
        new("ko", "한국어", "kor_Hang", "ko-KR", true, true, false, false),
        new("zh-CN", "中文 (简体)", "zho_Hans", "zh-Hans-CN", true, true, false, false),
        new("tr", "Türkçe", "tur_Latn", "tr-TR", true, true, false, false)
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

    public static bool TryGetWindowsOcrTag(string code, out string languageTag)
    {
        if (TryGet(code, out var language))
        {
            languageTag = language.WindowsOcrTag;
            return true;
        }
        languageTag = "";
        return false;
    }

    public static bool SupportsOfflineMarian(string source, string target) =>
        string.Equals(source, "en", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(target, "ar", StringComparison.OrdinalIgnoreCase);
}
