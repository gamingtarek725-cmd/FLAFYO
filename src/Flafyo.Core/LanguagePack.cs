using System.Security.Cryptography;

namespace Flafyo.Core;

public enum PackKind { Light, Heavy, Madlad }

/// <summary>Optional downloadable offline translation packs. MADLAD is the largest and slowest model.</summary>
public sealed class LanguagePack
{
    private const string Marker = ".complete";
    private const string VerifiedMarker = "sha256-v1";

    private sealed record ModelFile(string File, long Bytes, string? Sha256 = null, bool ExactLength = false);

    public PackKind Kind { get; }
    public string ShortName { get; }
    public string Folder { get; }
    private readonly string _baseUrl;
    private readonly ModelFile[] _files;

    private LanguagePack(PackKind kind, string shortName, string folder, string baseUrl, ModelFile[] files)
    { Kind = kind; ShortName = shortName; Folder = folder; _baseUrl = baseUrl; _files = files; }

    public static LanguagePack Light { get; } = new(PackKind.Light, "الخفيفة", "opus-mt-en-ar",
        "https://huggingface.co/Xenova/opus-mt-en-ar/resolve/63765349ac9f6c43f6e5bd8c0a5583224cfd8587/",
        new[]
        {
            new ModelFile("config.json", 1389, "cb49ff5ebc0d561335f141026ab7bd3bbf30d6621270694181f7cfdc3ca64b99", true),
            new ModelFile("generation_config.json", 293, "e583c08d238e691606c84d1a494dbf30a53fa460a80a9ef11eb444d2a4f698a1", true),
            new ModelFile("source.spm", 801074, "81ac8f4d4ee271f4109eac67560a31f9c2d555463ba5eb95c32c6deee8ae819d", true),
            new ModelFile("target.spm", 916890, "67d0f6afb87768c078ee46c0756b8cc94b1ec23c5526b49ecf6c3b2f9197ec39", true),
            new ModelFile("vocab.json", 2243581, "8b74af9e4c1ec122b8d06362db6c38795e10ca2b0156b2110cf08d4716744b76", true),
            new ModelFile("onnx/encoder_model_quantized.onnx", 51773854, "53c354d87ced44b39085fe8a46a25f09ea4578d442dbce9663f3977228f8a04e", true),
            new ModelFile("onnx/decoder_model_quantized.onnx", 91176810, "0b6b843f0d4b3438b3341451b079c7fafce89c2fc3d6f29ae50e89b57dc14385", true),
        });

    public static LanguagePack Heavy { get; } = new(PackKind.Heavy, "التقيلة", "nllb-200-600m",
        "https://huggingface.co/Xenova/nllb-200-distilled-600M/resolve/bfaad393bfa9f83f73fb0ddaeb21f42d3323e821/",
        new[]
        {
            new ModelFile("config.json", 873, "52f035acb54ac80e5ef7fe78d6967f8ddf8e8799f078d1a92a2c8168d8ff4a20", true),
            new ModelFile("generation_config.json", 189, "1ce846259ae04c572ae1863e358534bbc376ff3d3f100b1494feda6200b51de8", true),
            new ModelFile("tokenizer.json", 17331224, "8ac789ad7dabea44d41537822d48c516ba358374c51813e2cba78c006e150c94", true),
            new ModelFile("onnx/encoder_model_quantized.onnx", 419120483, "5cde664eacba07a62f198857ec6c06e09572b1ebb77c8137f1fa99ac604a3a28", true),
            new ModelFile("onnx/decoder_model_merged_quantized.onnx", 475505771, "dd66608c2a4194e78f95548fa0e64f24302303698c5b09fa8e1f9e16ec00676b", true),
        });

    // Verified upstream MADLAD export: a pinned archive containing the four reduced-RAM graphs.
    // The archive is SHA-256 checked before its required graph files are extracted.
    public static LanguagePack Madlad { get; } = new(PackKind.Madlad, "MADLAD-400 3B INT4",
        "madlad-400-3b-int4", "", Array.Empty<ModelFile>());

    public string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FLAFYO", "models", Folder);

    public long ApproxBytes => Kind == PackKind.Madlad ? 1_700_000_000 : _files.Sum(f => f.Bytes);

    public bool IsInstalled()
    {
        if (Kind == PackKind.Madlad) return MadladModelInstaller.IsInstalled(Dir);
        var marker = Path.Combine(Dir, Marker);
        try
        {
            if (!File.Exists(marker) || File.ReadAllText(marker) != VerifiedMarker) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        return _files.All(f =>
        {
            var info = new FileInfo(Path.Combine(Dir, f.File));
            return info.Exists && info.Length > 0 && (!f.ExactLength || info.Length == f.Bytes);
        });
    }

    public async Task DownloadAsync(IProgress<double>? progress, CancellationToken ct)
    {
        var dir = Dir;
        Directory.CreateDirectory(dir);
        if (Kind == PackKind.Madlad)
        {
            await MadladModelInstaller.InstallAsync(dir, progress, ct).ConfigureAwait(false);
            File.WriteAllText(Path.Combine(dir, Marker), DateTime.UtcNow.ToString("O"));
            progress?.Report(1.0);
            return;
        }
        long total = ApproxBytes, done = 0;
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        foreach (var file in _files)
        {
            var target = Path.Combine(dir, file.File);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            bool validExisting = File.Exists(target) && new FileInfo(target).Length > 0 &&
                (!file.ExactLength || new FileInfo(target).Length == file.Bytes);
            if (validExisting && file.Sha256 != null)
            {
                var hash = await HashFileAsync(target, ct).ConfigureAwait(false);
                validExisting = hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase);
                if (!validExisting) File.Delete(target);
            }
            if (validExisting)
            {
                done += file.Bytes;
                progress?.Report((double)done / total);
                continue;
            }

            var part = target + ".part";
            var downloader = new ResumableFileDownloader(http);
            var actualLength = await downloader.DownloadAsync(
                new Uri(_baseUrl + file.File),
                part,
                downloaded => progress?.Report(Math.Min(1.0, (double)(done + Math.Min(downloaded, file.Bytes)) / total)),
                ct).ConfigureAwait(false);

            // Keep a partial file after network/cancellation errors so the next attempt can resume it.
            // Delete it only when a completed response fails the pinned integrity checks.
            if (file.ExactLength && actualLength != file.Bytes)
            {
                TryDelete(part);
                throw new InvalidDataException($"حجم الملف {file.File} غير مطابق للنسخة المعتمدة.");
            }
            if (file.Sha256 != null)
            {
                var hash = await HashFileAsync(part, ct).ConfigureAwait(false);
                if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(part);
                    throw new InvalidDataException($"فشل التحقق من سلامة الملف {file.File} (SHA-256).");
                }
            }
            File.Move(part, target, overwrite: true);
            done += file.Bytes;
        }
        AtomicFile.WriteAllText(Path.Combine(dir, Marker), VerifiedMarker);
        progress?.Report(1.0);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
    }

    /// <summary>Loads the selected pack; do this through LazyTranslator so model loading stays off the UI thread.</summary>
    public ITranslator CreateTranslator(int threads, int beams)
    {
        return Kind switch
        {
            PackKind.Madlad => OnnxMadladTranslator.Load(Dir, threads),
            PackKind.Heavy => OnnxNllbTranslator.Load(Dir, threads),
            _ => CreateLightTranslator(threads, beams),
        };
    }

    private ITranslator CreateLightTranslator(int threads, int beams)
    {
        var translator = OnnxMarianTranslator.Load(Dir, threads);
        translator.Beams = beams;
        return translator;
    }
}
