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
    private static readonly Uri ArchiveUri = new(
        "https://github.com/niedev/OnnxModelsEnhancer/releases/download/v1.0.0-beta/Madlad.zip");

    private static readonly (string ArchivePath, string TargetPath)[] RequiredFiles =
    {
        ("Madlad/Int4Acc4/madlad_encoder_4bit.onnx", "onnx/madlad_encoder_4bit.onnx"),
        ("Madlad/Int4Acc4/madlad_decoder_4bit.onnx", "onnx/madlad_decoder_4bit.onnx"),
        ("Madlad/Int4Acc4/madlad_cache_initializer_4bit.onnx", "onnx/madlad_cache_initializer_4bit.onnx"),
        ("Madlad/madlad_embed_8bit.onnx", "onnx/madlad_embed_8bit.onnx"),
        ("Madlad/spiece.model", "spiece.model")
    };

    internal static readonly string[] GraphFiles = RequiredFiles
        .Where(file => file.TargetPath.StartsWith("onnx/", StringComparison.Ordinal))
        .Select(file => Path.GetFileName(file.TargetPath))
        .ToArray();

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
        await DownloadVerifiedAsync(downloader, ArchiveUri, archivePath, ArchiveBytes, ArchiveSha256,
            bytes => progress?.Report(Math.Min(0.95, (double)bytes / ArchiveBytes * 0.95)), ct)
            .ConfigureAwait(false);

        var staging = Path.Combine(dir, ".madlad-install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            ExtractRequiredGraphs(archivePath, staging, ct);
            foreach (var file in RequiredFiles)
            {
                ct.ThrowIfCancellationRequested();
                var source = Path.Combine(staging, Path.GetFileName(file.TargetPath));
                var target = Path.Combine(dir, file.TargetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (!File.Exists(source) || new FileInfo(source).Length == 0)
                    throw new InvalidDataException("MADLAD archive is missing a required file: " + file.ArchivePath);
                File.Move(source, target, overwrite: true);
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
        foreach (var required in RequiredFiles)
        {
            ct.ThrowIfCancellationRequested();
            var matches = archive.Entries.Where(entry =>
                entry.FullName.Replace('\\\\', '/').Equals(required.ArchivePath, StringComparison.Ordinal)).ToArray();
            if (matches.Length != 1)
                throw new InvalidDataException($"MADLAD archive expected exactly one entry at {required.ArchivePath}, found {matches.Length}.");
            var entry = matches[0];
            if (entry.Length <= 0 || entry.Length > 2_000_000_000)
                throw new InvalidDataException("MADLAD archive contains an invalid file size: " + required.ArchivePath);

            var stagedPath = Path.Combine(staging, Path.GetFileName(required.TargetPath));
            using var source = entry.Open();
            using var destination = new FileStream(
                stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1024 * 1024, useAsync: true);
            source.CopyTo(destination);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
