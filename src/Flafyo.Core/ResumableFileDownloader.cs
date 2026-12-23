using System.Net;
using System.Net.Http.Headers;

namespace Flafyo.Core;

/// <summary>
/// Downloads a file to a temporary path and resumes an existing partial file when the server supports HTTP Range.
/// The caller is responsible for validating the completed file before moving it into its final location.
/// </summary>
public sealed class ResumableFileDownloader
{
    private readonly HttpClient _http;

    public ResumableFileDownloader(HttpClient http) =>
        _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <param name="uri">Absolute HTTPS source URI.</param>
    /// <param name="partPath">Temporary destination. It is intentionally retained after transient failures.</param>
    /// <param name="progress">Receives the total number of bytes currently present in the temporary file.</param>
    // Backward-compatible overload for existing download callers that only consume byte progress.
    public Task<long> DownloadAsync(
        Uri uri,
        string partPath,
        Action<long>? progress,
        CancellationToken ct) =>
        DownloadWithProgressAsync(uri, partPath,
            progress is null ? (Action<long, long?>?)null : (bytes, _) => progress(bytes),
            ct);

    public async Task<long> DownloadWithProgressAsync(
        Uri uri,
        string partPath,
        Action<long, long?>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentException.ThrowIfNullOrWhiteSpace(partPath);
        if (!uri.IsAbsoluteUri) throw new ArgumentException("Download URI must be absolute.", nameof(uri));
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Model downloads must use HTTPS.", nameof(uri));
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            throw new ArgumentException("Download URI must not contain credentials or a fragment.", nameof(uri));

        var directory = Path.GetDirectoryName(Path.GetFullPath(partPath));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        long existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (existing > 0)
            request.Headers.Range = new RangeHeaderValue(existing, null);

        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            ct).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0)
        {
            // A 416 response is accepted only when the server confirms that the partial file is already complete.
            var remoteLength = response.Content.Headers.ContentRange?.Length;
            if (remoteLength.HasValue && remoteLength.Value == existing)
            {
                progress?.Invoke(existing, existing);
                return existing;
            }

            throw new InvalidDataException("The server rejected the resume offset and did not confirm a complete file.");
        }

        response.EnsureSuccessStatusCode();

        long? totalBytes = response.StatusCode == HttpStatusCode.PartialContent
            ? response.Content.Headers.ContentRange?.Length
            : response.Content.Headers.ContentLength;
        bool append;
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.From != existing || range.To is null ||
                !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
                (range.Length.HasValue && range.To.Value >= range.Length.Value))
                throw new InvalidDataException("The server returned a partial response for an unexpected byte range.");
            var rangeLength = range.To.Value - existing + 1;
            if (response.Content.Headers.ContentLength is long contentLength && contentLength != rangeLength)
                throw new InvalidDataException("The response length does not match its byte range.");
            append = existing > 0;
        }
        else
        {
            // A normal 200 response means Range was ignored or the server restarted the transfer.
            // Start from byte zero rather than appending duplicate content.
            append = false;
        }

        var mode = append ? FileMode.Append : FileMode.Create;
        await using var destination = new FileStream(
            partPath, mode, FileAccess.Write, FileShare.None,
            bufferSize: 1024 * 1024, useAsync: true);

        long written = destination.Length;
        progress?.Invoke(written, totalBytes);
        var buffer = new byte[1024 * 1024];
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            if (response.StatusCode == HttpStatusCode.PartialContent &&
                response.Content.Headers.ContentRange?.To is long end && written + read > end + 1)
                throw new InvalidDataException("The response exceeds its declared byte range.");
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;
            progress?.Invoke(written, totalBytes);
        }

        await destination.FlushAsync(ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.PartialContent &&
            response.Content.Headers.ContentRange?.To is long lastByte && written != lastByte + 1)
            throw new EndOfStreamException("The response ended at an unexpected byte offset.");
        if (totalBytes.HasValue && written != totalBytes.Value)
            throw new EndOfStreamException("The download is incomplete.");
        return written;
    }
}
