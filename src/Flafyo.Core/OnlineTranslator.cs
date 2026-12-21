using System.Text;
using System.Text.Json;

namespace Flafyo.Core;

/// <summary>
/// TEMPORARY translator (needs internet) using the free MyMemory API, so the app works end-to-end today.
/// It is a network fallback; requests are split at Unicode boundaries to stay below the provider byte limit.
/// </summary>
public sealed class OnlineTranslator : ITranslator, IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly string _pair;

    public OnlineTranslator(string from = "en", string to = "ar") => _pair = $"{from}|{to}";

    public async Task<string> TranslateAsync(string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";

        // MyMemory documents a 500-byte request limit, not a 500-character limit.
        // Split by Unicode scalar values so Arabic, CJK and emoji are never cut mid-encoding.
        var chunks = SplitUtf8(text, 450);
        var translated = new List<string>(chunks.Count);
        foreach (var chunk in chunks)
        {
            ct.ThrowIfCancellationRequested();
            var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(chunk)}&langpair={Uri.EscapeDataString(_pair)}";
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            translated.Add(ParseMyMemory(json));
        }
        return string.Join(" ", translated.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    public static IReadOnlyList<string> SplitUtf8(string text, int maxBytes)
    {
        if (maxBytes < 4) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        var chunks = new List<string>();
        var current = new StringBuilder();
        int bytes = 0;

        foreach (var rune in text.EnumerateRunes())
        {
            string value = rune.ToString();
            int runeBytes = Encoding.UTF8.GetByteCount(value);
            if (bytes > 0 && bytes + runeBytes > maxBytes)
            {
                chunks.Add(current.ToString());
                current.Clear();
                bytes = 0;
            }
            current.Append(value);
            bytes += runeBytes;
        }

        if (current.Length > 0) chunks.Add(current.ToString());
        return chunks;
    }

    public static string ParseMyMemory(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        int status = 200;
        if (root.TryGetProperty("responseStatus", out var s))
            status = s.ValueKind == JsonValueKind.Number ? s.GetInt32() : int.TryParse(s.GetString(), out var n) ? n : 0;
        if (status != 200) throw new InvalidOperationException($"Translation service returned status {status}");
        var text = root.GetProperty("responseData").GetProperty("translatedText").GetString() ?? "";
        if (text.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Translation service daily limit reached");
        return text;
    }

    public void Dispose() => _http.Dispose();
}
