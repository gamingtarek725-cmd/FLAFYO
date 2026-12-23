using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public sealed class TranslationLanguageCatalogTests
{
    [Fact]
    public void Online_request_chunks_respect_utf8_byte_limit_without_losing_text()
    {
        string input = string.Concat(Enumerable.Repeat("مرحبا 世界 game text ", 80));
        var chunks = OnlineTranslator.SplitUtf8(input, 450);

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk => Assert.True(System.Text.Encoding.UTF8.GetByteCount(chunk) <= 450));
        Assert.Equal(input, string.Concat(chunks));
    }

    [Fact]
    public void Online_request_chunking_preserves_supplementary_unicode()
    {
        string input = string.Concat(Enumerable.Repeat("A😀B", 200));
        var chunks = OnlineTranslator.SplitUtf8(input, 64);
        Assert.Equal(input, string.Concat(chunks));
        Assert.All(chunks, chunk => Assert.True(System.Text.Encoding.UTF8.GetByteCount(chunk) <= 64));
    }

    [Fact]
    public void Catalog_contains_unique_language_codes()
    {
        var codes = TranslationLanguageCatalog.All.Select(item => item.Code).ToArray();
        Assert.Equal(codes.Length, codes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [InlineData("en", "eng_Latn")]
    [InlineData("ar", "arb_Arab")]
    [InlineData("es", "spa_Latn")]
    [InlineData("fr", "fra_Latn")]
    [InlineData("de", "deu_Latn")]
    [InlineData("it", "ita_Latn")]
    [InlineData("pt", "por_Latn")]
    [InlineData("ru", "rus_Cyrl")]
    [InlineData("ja", "jpn_Jpan")]
    [InlineData("ko", "kor_Hang")]
    [InlineData("zh-CN", "zho_Hans")]
    [InlineData("tr", "tur_Latn")]
    public void Nllb_codes_are_registered(string code, string expected)
    {
        Assert.True(TranslationLanguageCatalog.TryGetNllbCode(code, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("en", "en-US")]
    [InlineData("ar", "ar-SA")]
    [InlineData("es", "es-ES")]
    [InlineData("fr", "fr-FR")]
    [InlineData("de", "de-DE")]
    [InlineData("it", "it-IT")]
    [InlineData("pt", "pt-BR")]
    [InlineData("ru", "ru-RU")]
    [InlineData("ja", "ja-JP")]
    [InlineData("ko", "ko-KR")]
    [InlineData("zh-CN", "zh-Hans-CN")]
    [InlineData("tr", "tr-TR")]
    public void Windows_ocr_language_tags_are_registered(string code, string expected)
    {
        Assert.True(TranslationLanguageCatalog.TryGetWindowsOcrTag(code, out var actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Marian_pack_is_limited_to_english_to_arabic()
    {
        Assert.True(TranslationLanguageCatalog.SupportsOfflineMarian("en", "ar"));
        Assert.False(TranslationLanguageCatalog.SupportsOfflineMarian("es", "ar"));
        Assert.False(TranslationLanguageCatalog.SupportsOfflineMarian("en", "fr"));
    }

    [Fact]
    public void Arabic_is_marked_right_to_left()
    {
        Assert.True(TranslationLanguageCatalog.TryGet("ar", out var arabic));
        Assert.True(arabic.IsRightToLeft);
        Assert.True(TranslationLanguageCatalog.TryGet("en", out var english));
        Assert.False(english.IsRightToLeft);
    }
}
