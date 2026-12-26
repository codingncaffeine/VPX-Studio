using System.Net;
using System.Net.Http.Headers;
using VpxStudio.Core.Net;

namespace VpxStudio.Core.Tests;

public sealed class NetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-test-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A server with one file: it answers "not modified" when the caller already holds the current tag.</summary>
    private sealed class OneFileServer : HttpMessageHandler
    {
        public string Body = "first";
        public string? Tag = "\"v1\"";
        public HttpStatusCode Status = HttpStatusCode.OK;
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests++;
            if (Status != HttpStatusCode.OK)
            {
                return Task.FromResult(new HttpResponseMessage(Status));
            }

            if (Tag is not null && request.Headers.IfNoneMatch.Any(tag => tag.Tag == Tag))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) };
            if (Tag is not null)
            {
                response.Headers.ETag = new EntityTagHeaderValue(Tag);
            }

            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task RefreshDownloadsOnceThenOnlyWhenTheFileChanges()
    {
        var server = new OneFileServer();
        using var http = new HttpClient(server);
        var source = new Uri("https://example.org/data.json");
        var target = Path.Combine(_root, "cache", "data.json");

        Assert.True(await CachedDownload.RefreshAsync(http, source, target, Cancel));
        Assert.Equal("first", File.ReadAllText(target));

        Assert.False(await CachedDownload.RefreshAsync(http, source, target, Cancel));
        Assert.Equal("first", File.ReadAllText(target));

        server.Body = "second";
        server.Tag = "\"v2\"";
        Assert.True(await CachedDownload.RefreshAsync(http, source, target, Cancel));
        Assert.Equal("second", File.ReadAllText(target));
        Assert.Equal(["data.json", "data.json.etag"], Directory.GetFiles(Path.GetDirectoryName(target)!).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task AFailedRefreshKeepsTheCopyWeHave()
    {
        var server = new OneFileServer();
        using var http = new HttpClient(server);
        var source = new Uri("https://example.org/data.json");
        var target = Path.Combine(_root, "data.json");
        await CachedDownload.RefreshAsync(http, source, target, Cancel);

        server.Status = HttpStatusCode.InternalServerError;

        await Assert.ThrowsAsync<HttpRequestException>(() => CachedDownload.RefreshAsync(http, source, target, Cancel));
        Assert.Equal("first", File.ReadAllText(target));
    }

    [Fact]
    public async Task APictureIsDownloadedOnceAndServedFromDiskAfterwards()
    {
        var server = new OneFileServer { Tag = null };
        using var http = new HttpClient(server);
        var cache = new ImageCache(http, Path.Combine(_root, "pictures"));

        var first = await cache.GetAsync("https://example.org/img/a.webp", Cancel);
        var second = await cache.GetAsync("https://example.org/img/a.webp", Cancel);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.EndsWith(".webp", first);
        Assert.Equal("first", File.ReadAllText(first!));
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task APictureThatCannotBeHadIsNullAndLeavesNothingBehind()
    {
        var server = new OneFileServer { Status = HttpStatusCode.NotFound };
        using var http = new HttpClient(server);
        var folder = Path.Combine(_root, "pictures");
        var cache = new ImageCache(http, folder);

        Assert.Null(await cache.GetAsync("https://example.org/img/missing.webp", Cancel));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task ADownloadThatComesSecondLeavesThePictureThatIsInUseAlone()
    {
        const string url = "https://example.org/img/a.webp";
        var folder = Path.Combine(_root, "pictures");
        FileStream? reader = null;
        using var http = new HttpClient(new Overtaken(() =>
        {
            // While this download runs, another one finishes, and its picture is opened.
            var path = new ImageCache(new HttpClient(), folder).PathFor(url);
            File.WriteAllText(path, "first");
            reader = File.OpenRead(path);
        }));

        var path = await new ImageCache(http, folder).GetAsync(url, Cancel);
        await reader!.DisposeAsync();
        Assert.NotNull(path);
        Assert.Equal("first", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(folder));
    }

    private sealed class Overtaken(Action meanwhile) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            meanwhile();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("second") });
        }
    }
}
