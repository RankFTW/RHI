using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class StartupNetworkingPerfTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"rhi_pr3_tests_{Guid.NewGuid():N}");

    public StartupNetworkingPerfTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private sealed class CountingHandler(Func<HttpRequestMessage, int, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int Requests;
        public List<(HttpMethod Method, string Url, string? IfNoneMatch)> Seen = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int n = Interlocked.Increment(ref Requests);
            lock (Seen)
                Seen.Add((request.Method, request.RequestUri?.AbsoluteUri ?? "", request.Headers.IfNoneMatch.FirstOrDefault()?.ToString()));
            return Task.FromResult(responder(request, n));
        }
    }

    [Fact]
    public async Task AddonPackService_CoalescesConcurrentCalls_AndReusesFreshResultWithinTtl()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reqCount = 0;
        var handler = new DelegateAsyncHandler(async (req, ct) =>
        {
            int n = Interlocked.Increment(ref reqCount);
            if (n == 1) await gate.Task;
            var resp = new HttpResponseMessage(
                req.Headers.IfNoneMatch.Any(e => e.Tag == "\"ini-v1\"") ? HttpStatusCode.NotModified : HttpStatusCode.OK);
            if (resp.StatusCode == HttpStatusCode.OK)
            {
                resp.Content = new StringContent("[TestPack]\nPackageName=Test Pack\n", Encoding.UTF8, "text/plain");
                resp.Headers.ETag = new EntityTagHeaderValue("\"ini-v1\"");
            }
            return resp;
        });

        using var http = new HttpClient(handler);
        var svc = new AddonPackService(http);

        var t1 = svc.EnsureLatestAsync();
        var t2 = svc.EnsureLatestAsync();
        gate.SetResult();
        await Task.WhenAll(t1, t2);
        Assert.Equal(1, reqCount);

        // Within 60 s TTL — skipped completely.
        await svc.EnsureLatestAsync();
        Assert.Equal(1, reqCount);

        // forceRefresh sends If-None-Match and handles 304 without rewriting cache.
        await svc.EnsureLatestAsync(forceRefresh: true);
        Assert.Equal(2, reqCount);
    }

    private sealed class DelegateAsyncHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request, cancellationToken);
    }

    [Fact]
    public async Task GitHubETagCache_GetWithETagResultAsync_DistinguishesFreshFromStaleFallback()
    {
        var cachePath = Path.Combine(_tempDir, "etag.json.gz");
        var cache = new GitHubETagCache(cachePath);
        const string url = "https://api.github.com/repos/RankFTW/RHI/releases/latest";

        int mode = 0; // 0=200, 1=304, 2=500
        var handler = new CountingHandler((req, _) =>
        {
            if (mode == 0)
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"tag_name\":\"v2.9.7\"}", Encoding.UTF8, "application/json")
                };
                r.Headers.ETag = new EntityTagHeaderValue("\"e1\"");
                return r;
            }
            if (mode == 1)
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        using var http = new HttpClient(handler);

        // 200 fresh response
        var (b1, fresh1) = await cache.GetWithETagResultAsync(http, url);
        Assert.Equal("{\"tag_name\":\"v2.9.7\"}", b1);
        Assert.True(fresh1);
        cache.WriteNow();

        // Reload from disk: 304 Not Modified is fresh.
        var cache2 = new GitHubETagCache(cachePath);
        mode = 1;
        var (b2, fresh2) = await cache2.GetWithETagResultAsync(http, url);
        Assert.True(fresh2);
        Assert.Equal(b1, b2);

        // Reload from disk: 500 fallback returns cached body with IsFresh = false.
        var cache3 = new GitHubETagCache(cachePath);
        mode = 2;
        var (b3, fresh3) = await cache3.GetWithETagResultAsync(http, url);
        Assert.False(fresh3);
        Assert.Equal(b1, b3);
    }

    [Fact]
    public async Task UpdateService_SkipsWebFallbackWhenApiFresh_AndUsesHeadRedirectThenGetOn405()
    {
        var cachePath = Path.Combine(_tempDir, "update_etag.json.gz");
        var cache = new GitHubETagCache(cachePath);

        int webHits = 0;
        var apiHandler = new CountingHandler((req, _) =>
        {
            if (req.RequestUri!.Host == "api.github.com")
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"tag_name":"v1.0.0","assets":[{"name":"RHI-Setup.exe","browser_download_url":"https://example.invalid/RHI-Setup.exe"}]}""")
                };
                r.Headers.ETag = new EntityTagHeaderValue("\"u1\"");
                return r;
            }
            Interlocked.Increment(ref webHits);
            var getResp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") };
            getResp.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://github.com/RankFTW/RHI/releases/tag/v1.0.0");
            return getResp;
        });

        var noRedirectHandler = new CountingHandler((req, _) =>
        {
            Interlocked.Increment(ref webHits);
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("https://github.com/RankFTW/RHI/releases/tag/v9.9.9");
            return r;
        });

        using var apiHttp = new HttpClient(apiHandler);
        using var noRedirHttp = new HttpClient(noRedirectHandler);
        var svc = new UpdateService(apiHttp, cache, noRedirHttp);

        // Fresh 200 API response skips the web fallback completely.
        await svc.CheckForUpdateAsync(betaOptIn: false);
        Assert.Equal(0, webHits);

        // HEAD 302 Location tag parsing helper works directly.
        var parsed = UpdateService.ParseTagRedirectUrl(
            "https://github.com/RankFTW/RHI/releases/latest",
            "https://github.com/RankFTW/RHI/releases/tag/v9.9.9");
        Assert.NotNull(parsed);
        Assert.Equal("https://github.com/RankFTW/RHI/releases/download/v9.9.9/RHI-Setup.exe", parsed!.Value.downloadUrl);

        // When API returns 500 with no cache, HEAD 302 wins without calling GET on web.
        var cachePath2 = Path.Combine(_tempDir, "update_etag_fail.json.gz");
        var cache2 = new GitHubETagCache(cachePath2);
        int getWebHits = 0;
        int headHits = 0;
        var failApi = new CountingHandler((req, _) =>
        {
            if (req.RequestUri!.Host == "api.github.com")
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            Interlocked.Increment(ref getWebHits);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var head302 = new CountingHandler((req, _) =>
        {
            Interlocked.Increment(ref headHits);
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("https://github.com/RankFTW/RHI/releases/tag/v99.0.0");
            return r;
        });
        using var httpFail = new HttpClient(failApi);
        using var httpHead302 = new HttpClient(head302);
        var svcHead = new UpdateService(httpFail, cache2, httpHead302);
        var infoHead = await svcHead.CheckForUpdateAsync();
        Assert.NotNull(infoHead);
        Assert.True(headHits >= 1);
        Assert.Equal(0, getWebHits);

        // On HEAD 405 MethodNotAllowed, falls back to GET redirect inspection.
        var head405 = new CountingHandler((_, _) => new HttpResponseMessage(HttpStatusCode.MethodNotAllowed));
        int getFallbackHits = 0;
        var failApi2 = new CountingHandler((req, _) =>
        {
            if (req.RequestUri!.Host == "api.github.com")
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            Interlocked.Increment(ref getFallbackHits);
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") };
            r.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://github.com/RankFTW/RHI/releases/tag/v99.1.0");
            return r;
        });
        using var httpFail2 = new HttpClient(failApi2);
        using var httpHead405 = new HttpClient(head405);
        var svc405 = new UpdateService(httpFail2, cache2, httpHead405);
        var info405 = await svc405.CheckForUpdateAsync();
        Assert.NotNull(info405);
        Assert.True(getFallbackHits >= 1);
    }

    [Fact]
    public void ManifestKeyComparer_NormalizeKey_MatchesEdgeCasesAndLongStrings()
    {
        Assert.Equal("", ManifestService.ManifestKeyComparer.NormalizeKey(null));
        Assert.Equal("", ManifestService.ManifestKeyComparer.NormalizeKey(""));
        Assert.Equal("hello world", ManifestService.ManifestKeyComparer.NormalizeKey("hello world"));
        Assert.Equal("assassin's creed - odyssey",
            ManifestService.ManifestKeyComparer.NormalizeKey("  Assassin\u2019s   Creed\u2122 \u2013  Odyssey\u00AE  "));
        Assert.Equal("a'b-c", ManifestService.ManifestKeyComparer.NormalizeKey("A\u02BCb\u2014C\u00A9"));

        var longInput = "  " + new string('A', 300) + "   " + new string('B', 20) + "\u2122  ";
        var expected = new string('a', 300) + " " + new string('b', 20);
        Assert.Equal(expected, ManifestService.ManifestKeyComparer.NormalizeKey(longInput));
    }

    [Fact]
    public async Task LanguageUpdateService_FiltersCodes_AndEnforcesBoundedReadWithGzip()
    {
        var embedded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "de", "fr", "pl" };
        var wanted = new[] { "de", "fr", "pl", "ja" }; // "ja" not embedded

        var selected = LanguageUpdateService.SelectCodesToSync(wanted, currentLanguage: "pl", embedded);
        Assert.Equal(new[] { "pl", "ja" }, selected);

        var selectedEn = LanguageUpdateService.SelectCodesToSync(wanted, currentLanguage: "en", embedded);
        Assert.Equal(new[] { "ja" }, selectedEn);

        // Bounded read returns null when payload exceeds maxBytes.
        var payload = Encoding.UTF8.GetBytes("{\"_language\":\"Test\"}");
        using (var ms = new MemoryStream(payload))
            Assert.NotNull(await LanguageUpdateService.ReadBoundedBytesAsync(ms, payload.Length, CancellationToken.None));
        using (var ms = new MemoryStream(payload))
            Assert.Null(await LanguageUpdateService.ReadBoundedBytesAsync(ms, payload.Length - 1, CancellationToken.None));

        // Gzip decompression round-trip stays within bound.
        using var gzBuf = new MemoryStream();
        using (var gz = new GZipStream(gzBuf, CompressionLevel.Fastest, leaveOpen: true))
            gz.Write(payload);
        gzBuf.Position = 0;
        using var dec = new GZipStream(gzBuf, CompressionMode.Decompress);
        var readBack = await LanguageUpdateService.ReadBoundedBytesAsync(dec, 1024, CancellationToken.None);
        Assert.Equal(payload, readBack);
    }

    [Fact]
    public void ShaderPackService_PersistedCooldown_OnlySkipsWhenAllowedAndCached()
    {
        var now = DateTime.UtcNow;
        Assert.True(ShaderPackService.ShouldSkipForPersistedCooldown(now.AddMinutes(-30), now, allowPersistedCooldown: true, isPackCached: true));
        Assert.False(ShaderPackService.ShouldSkipForPersistedCooldown(now.AddMinutes(-90), now, allowPersistedCooldown: true, isPackCached: true));
        Assert.False(ShaderPackService.ShouldSkipForPersistedCooldown(now.AddMinutes(-5), now, allowPersistedCooldown: false, isPackCached: true));
        Assert.False(ShaderPackService.ShouldSkipForPersistedCooldown(now.AddMinutes(-5), now, allowPersistedCooldown: true, isPackCached: false));
        Assert.False(ShaderPackService.ShouldSkipForPersistedCooldown(null, now, allowPersistedCooldown: true, isPackCached: true));
    }
}
