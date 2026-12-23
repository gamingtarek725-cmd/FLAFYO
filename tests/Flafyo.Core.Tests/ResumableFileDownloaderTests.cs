using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public sealed class ResumableFileDownloaderTests
{
    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(send(request));
    }

    private static string NewTempPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "FlafyoDownloadTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "model.part");
    }

    [Theory]
    [InlineData("http://example.test/model.bin")]
    [InlineData("https://user:password@example.test/model.bin")]
    [InlineData("https://example.test/model.bin#fragment")]
    public async Task Rejects_insecure_or_ambiguous_download_uris(string address)
    {
        var path = NewTempPath();
        using var handler = new DelegateHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("model"))
            });
        using var http = new HttpClient(handler);
        var downloader = new ResumableFileDownloader(http);

        await Assert.ThrowsAsync<ArgumentException>(() => downloader.DownloadAsync(
            new Uri(address), path, null, CancellationToken.None));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Resumes_from_existing_partial_file_when_server_returns_matching_range()
    {
        var path = NewTempPath();
        await File.WriteAllTextAsync(path, "abc");
        using var handler = new DelegateHandler(request =>
        {
            Assert.Equal(3L, request.Headers.Range?.Ranges.Single().From);
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("def"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(3, 5, 6);
            return response;
        });
        using var http = new HttpClient(handler);
        var downloader = new ResumableFileDownloader(http);

        var length = await downloader.DownloadAsync(
            new Uri("https://example.test/model.bin"), path, null, CancellationToken.None);

        Assert.Equal(6, length);
        Assert.Equal("abcdef", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Restarts_from_zero_when_server_ignores_range_request()
    {
        var path = NewTempPath();
        await File.WriteAllTextAsync(path, "stale-partial-data");
        using var handler = new DelegateHandler(request =>
        {
            Assert.NotNull(request.Headers.Range);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("complete"))
            };
        });
        using var http = new HttpClient(handler);
        var downloader = new ResumableFileDownloader(http);

        var length = await downloader.DownloadAsync(
            new Uri("https://example.test/model.bin"), path, null, CancellationToken.None);

        Assert.Equal(8, length);
        Assert.Equal("complete", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Accepts_range_not_satisfiable_only_when_server_confirms_existing_file_is_complete()
    {
        var path = NewTempPath();
        await File.WriteAllTextAsync(path, "complete");
        using var handler = new DelegateHandler(request =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable);
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(8);
            return response;
        });
        using var http = new HttpClient(handler);
        var downloader = new ResumableFileDownloader(http);

        var length = await downloader.DownloadAsync(
            new Uri("https://example.test/model.bin"), path, null, CancellationToken.None);

        Assert.Equal(8, length);
        Assert.Equal("complete", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Rejects_partial_response_for_the_wrong_offset()
    {
        var path = NewTempPath();
        await File.WriteAllTextAsync(path, "abc");
        using var handler = new DelegateHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("def"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(4, 6, 9);
            return response;
        });
        using var http = new HttpClient(handler);
        var downloader = new ResumableFileDownloader(http);

        await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadAsync(
            new Uri("https://example.test/model.bin"), path, null, CancellationToken.None));
        Assert.Equal("abc", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Rejects_range_with_inconsistent_content_length_before_writing()
    {
        var path = NewTempPath();
        await File.WriteAllTextAsync(path, "abc");
        using var handler = new DelegateHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("de"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(3, 5, 6);
            return response;
        });
        using var http = new HttpClient(handler);
        var downloader = new ResumableFileDownloader(http);

        await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadAsync(
            new Uri("https://example.test/model.bin"), path, null, CancellationToken.None));
        Assert.Equal("abc", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Does_not_report_a_short_range_as_a_complete_download()
    {
        var path = NewTempPath();
        await File.WriteAllTextAsync(path, "abc");
        using var handler = new DelegateHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("de"))
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(3, 4, 6);
            return response;
        });
        using var http = new HttpClient(handler);
        var downloader = new ResumableFileDownloader(http);

        await Assert.ThrowsAsync<EndOfStreamException>(() => downloader.DownloadAsync(
            new Uri("https://example.test/model.bin"), path, null, CancellationToken.None));
        Assert.Equal("abcde", await File.ReadAllTextAsync(path));
    }
}
