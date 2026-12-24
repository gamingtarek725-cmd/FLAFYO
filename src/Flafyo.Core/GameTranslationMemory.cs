using System.Text.Json;

namespace Flafyo.Core;

/// <summary>Bounded local translation memory for one game and one language pair.</summary>
public sealed class GameTranslationMemory
{
    public const int MaxEntries = 2000;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _sourceLanguage;
    private readonly string _targetLanguage;
    private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);

    public GameTranslationMemory(string path, string sourceLanguage, string targetLanguage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        _sourceLanguage = NormalizeLanguage(sourceLanguage);
        _targetLanguage = NormalizeLanguage(targetLanguage);
        Load();
    }

    public int Count { get { lock (_gate) return _entries.Count; } }

    public IReadOnlyDictionary<string, string> Snapshot()
    {
        lock (_gate) return new Dictionary<string, string>(_entries, StringComparer.OrdinalIgnoreCase);
    }

    public bool TryGet(string source, out string translation)
    {
        lock (_gate) return _entries.TryGetValue(NormalizeText(source), out translation!);
    }

    public bool Remember(string source, string translation)
    {
        source = NormalizeText(source);
        translation = NormalizeText(translation);
        if (source.Length == 0 || translation.Length == 0 || source.Length > 2000 || translation.Length > 4000)
            return false;

        lock (_gate)
        {
            if (_entries.TryGetValue(source, out var old) && string.Equals(old, translation, StringComparison.Ordinal)) return false;
            _entries[source] = translation;
            while (_entries.Count > MaxEntries) _entries.Remove(_entries.Keys.First());
            Save();
            return true;
        }
    }

    private void Load()
    {
        try
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length is <= 0 or > 12_000_000) return;
            var data = JsonSerializer.Deserialize<MemoryFile>(File.ReadAllText(_path));
            if (data?.Version != 1 || !string.Equals(data.SourceLanguage, _sourceLanguage, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(data.TargetLanguage, _targetLanguage, StringComparison.OrdinalIgnoreCase) || data.Entries == null) return;
            foreach (var item in data.Entries.Take(MaxEntries))
                if (!string.IsNullOrWhiteSpace(item.Source) && !string.IsNullOrWhiteSpace(item.Translation))
                    _entries[NormalizeText(item.Source)] = NormalizeText(item.Translation);
        }
        catch { /* damaged memory is ignored; translation remains available */ }
    }

    private void Save()
    {
        var data = new MemoryFile(1, _sourceLanguage, _targetLanguage,
            _entries.Select(pair => new MemoryEntry(pair.Key, pair.Value)).ToList());
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(data, Options));
    }

    private static string NormalizeLanguage(string? code) =>
        string.IsNullOrWhiteSpace(code) ? throw new ArgumentException("Language code is required.") : code.Trim().ToLowerInvariant();

    private static string NormalizeText(string? text) => (text ?? "").Trim();

    private sealed record MemoryFile(int Version, string SourceLanguage, string TargetLanguage, List<MemoryEntry>? Entries);
    private sealed record MemoryEntry(string Source, string Translation);
}

