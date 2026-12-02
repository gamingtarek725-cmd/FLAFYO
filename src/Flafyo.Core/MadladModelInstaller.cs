using System.IO.Compression;
using System.Security.Cryptography;

namespace Flafyo.Core;

/// <summary>
/// Installs the upstream four-graph MADLAD INT4 export. The ZIP is verified before any graph is trusted.
/// Graphs are extracted by their documented filenames into a private staging directory (never by archive paths).
/// </summary>
internal static class MadladModelInstaller
{
    private const long ArchiveBytes = 1_482_639_037;
    private const string ArchiveSha256 = "ec3183e6106182938fe095d8e48057e2412ded278b560c2dc818c72cfedd682d";
    private const long TokenizerBytes = 4_427_844;
    private const string TokenizerSha256 = "ef11ac9a22c7503492f56d48dce53be20e339b63605983e9f27d2cd0e0f3922c";
    private static readonly Uri ArchiveUri = new(
        "https://github.com/niedev/OnnxModelsEnhancer/releases/download/v1.0.0-beta/Madlad.zip");
    private static readonly Uri TokenizerUri = new(
        "https://huggingface.co/jbochi/madlad400-3b-mt/resolve/0f5ee373e3124a5613dbd37187c7cd11d6b043f4/spiece.model");

    internal static readonly string[] GraphFiles =
    {
        "madlad_encoder_4bit.onnx",
        "madlad_decoder_4bit.onnx",
        "madlad_cache_initializer_4bit.onnx",
        "madlad_embed_8bit.onnx"
    };

    internal static bool IsInstalled(string dir)
    {
        if (!File.Exists(Path.Combine(dir, "spiece.model"))) return false;
        var onnx = Path.Combine(dir, "onnx");
        return GraphFiles.All(name =>
        {
            var path = Path.Combine(onnx, name);
            return File.Exists(path) && new FileInfo(path).Length > 0;
        });
    }

    internal static async Task InstallAsync(string dir, IProgress<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        var downloads = Path.Combine(dir, ".downloads");
        Directory.CreateDirectory(downloads);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var downloader = new ResumableFileDownloader(http);

        var archivePath = Path.Combine(downloads, "Madlad.zip");
        var tokenizerPath = Path.Combine(dir, "spiece.model");
        long total = ArchiveBytes + TokenizerBytes;
        long completed = 0;

        await DownloadVerifiedAsync(downloader, ArchiveUri, archivePath, ArchiveBytes, ArchiveSha256,
            bytes => progress?.Report(Math.Min(0.94, (double)(completed + bytes) / total * 0.94)), ct)
            .ConfigureAwait(false);
        completed += ArchiveBytes;

        await DownloadVerifiedAsync(downloader, TokenizerUri, tokenizerPath, TokenizerBytes, TokenizerSha256,
            bytes => progress?.Report(Math.Min(0.99, (double)(completed + bytes) / total * 0.94)), ct)
            .ConfigureAwait(false);

        var staging = Path.Combine(dir, ".madlad-install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            ExtractRequiredGraphs(archivePath, staging, ct);
            var targetOnnx = Path.Combine(dir, "onnx");
            Directory.CreateDirectory(targetOnnx);
            foreach (var name in GraphFiles)
            {
                ct.ThrowIfCancellationRequested();
                var source = Path.Combine(staging, name);
                if (!File.Exists(source) || new FileInfo(source).Length == 0)
                    throw new InvalidDataException("MADLAD archive is missing a required graph: " + name);
                File.Move(source, Path.Combine(targetOnnx, name), overwrite: true);
            }

            if (!IsInstalled(dir))
                throw new InvalidDataException("MADLAD model files failed the final installation check.");

            // Write the completion marker before deleting the verified archive. If the process exits
            // immediately afterward, the next launch can still recognize the extracted model pack.
            File.WriteAllText(Path.Combine(dir, ".complete"), DateTime.UtcNow.ToString("O"));
            TryDelete(archivePath);
            progress?.Report(1.0);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private static async Task DownloadVerifiedAsync(
        ResumableFileDownloader downloader,
        Uri uri,
        string target,
        long expectedLength,
        string expectedSha256,
        Action<long>? progress,
        CancellationToken ct)
    {
        if (File.Exists(target))
        {
            var existing = new FileInfo(target);
            if (existing.Length == expectedLength && await HasHashAsync(target, expectedSha256, ct).ConfigureAwait(false))
            {
                progress?.Invoke(expectedLength);
                return;
            }
            TryDelete(target);
        }

        var part = target + ".part";
        var actualLength = await downloader.DownloadAsync(uri, part, progress, ct).ConfigureAwait(false);
        if (actualLength != expectedLength || !await HasHashAsync(part, expectedSha256, ct).ConfigureAwait(false))
        {
            TryDelete(part);
            throw new InvalidDataException("Downloaded MADLAD asset failed its pinned size or SHA-256 check: " + Path.GetFileName(target));
        }
        File.Move(part, target, overwrite: true);
    }

    private static async Task<bool> HasHashAsync(string path, string expected, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
        return actual.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    private static void ExtractRequiredGraphs(string archivePath, string staging, CancellationToken ct)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var matches = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var normalized = entry.FullName.Replace('\\', '/');
            var basename = normalized[(normalized.LastIndexOf('/') + 1)..];
            if (!GraphFiles.Contains(basename, StringComparer.OrdinalIgnoreCase)) continue;
            if (entry.Length <= 0 || entry.Length > 2_000_000_000)
                throw new InvalidDataException("MADLAD archive contains an invalid graph size: " + basename);
            if (!matches.TryAdd(basename, entry))
                throw new InvalidDataException("MADLAD archive contains duplicate graph names: " + basename);
        }

        foreach (var required in GraphFiles)
            if (!matches.ContainsKey(required))
                throw new InvalidDataException("MADLAD archive is missing the documented graph: " + required);

        foreach (var required in GraphFiles)
        {
            ct.ThrowIfCancellationRequested();
            using var source = matches[required].Open();
            using var destination = new FileStream(
                Path.Combine(staging, required), FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1024 * 1024, useAsync: true);
            source.CopyTo(destination);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
