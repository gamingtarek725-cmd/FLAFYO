using System.Security.Cryptography;

namespace Flafyo.Core;

public enum PackKind { Light, Heavy, Madlad }

/// <summary>Optional downloadable offline translation packs. MADLAD is the largest and slowest model.</summary>
public sealed class LanguagePack
{
    private const string Marker = ".complete";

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
            new ModelFile("config.json", 1_400), new ModelFile("generation_config.json", 300),
            new ModelFile("source.spm", 801_000), new ModelFile("target.spm", 917_000),
            new ModelFile("vocab.json", 2_240_000),
            new ModelFile("onnx/encoder_model_quantized.onnx", 51_800_000),
            new ModelFile("onnx/decoder_model_quantized.onnx", 91_200_000),
        });

    public static LanguagePack Heavy { get; } = new(PackKind.Heavy, "التقيلة", "nllb-200-600m",
        "https://huggingface.co/Xenova/nllb-200-distilled-600M/resolve/bfaad393bfa9f83f73fb0ddaeb21f42d3323e821/",
        new[]
        {
            new ModelFile("config.json", 1_500), new ModelFile("generation_config.json", 300),
            new ModelFile("tokenizer.json", 17_300_000),
            new ModelFile("onnx/encoder_model_quantized.onnx", 419_000_000),
            new ModelFile("onnx/decoder_model_merged_quantized.onnx", 476_000_000),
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
        if (!File.Exists(Path.Combine(Dir, Marker))) return false;
        if (Kind == PackKind.Madlad) return MadladModelInstaller.IsInstalled(Dir);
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
                await using var existing = File.OpenRead(target);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(existing, ct).ConfigureAwait(false)).ToLowerInvariant();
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
                await using var downloadedFile = File.OpenRead(part);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(downloadedFile, ct).ConfigureAwait(false)).ToLowerInvariant();
                if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(part);
                    throw new InvalidDataException($"فشل التحقق من سلامة الملف {file.File} (SHA-256).");
                }
            }
            File.Move(part, target, overwrite: true);
            done += file.Bytes;
        }
        File.WriteAllText(Path.Combine(dir, Marker), DateTime.UtcNow.ToString("O"));
        progress?.Report(1.0);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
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
