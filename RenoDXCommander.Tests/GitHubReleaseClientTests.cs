using System.Net;
using System.Net.Http.Headers;
using System.Text;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>GitHubReleaseClient: parsing, asset selection, and what it does with the ETag cache's answers
/// (304, rate limit, errors, 404, overlapping calls). The HTTP side is a fake handler; the cache uses a temp file.</summary>
public class GitHubReleaseClientTests : IDisposable
{
    private const string LatestUrl = "https://api.github.com/repos/owner/repo/releases/latest";
    private const string ListUrl = "https://api.github.com/repos/owner/repo/releases?per_page=10";

    private const string ReleaseJson = """
        {
          "tag_name": "v2.5.0",
          "name": "FrameWarp 2.5.0",
          "body": "Notes",
          "draft": false,
          "prerelease": true,
          "published_at": "2026-12-01T10:20:30Z",
          "zipball_url": "https://api.github.com/repos/owner/repo/zipball/v2.5.0",
          "assets": [
            { "name": "display-filter-preview.zip", "browser_download_url": "https://github.com/o/r/releases/download/v2.5.0/display-filter-preview.zip", "size": 10 },
            { "name": "FrameWarp-2.5.0.zip", "browser_download_url": "https://github.com/o/r/releases/download/v2.5.0/FrameWarp-2.5.0.zip", "size": 12345,
              "digest": "sha256:ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789" },
            { "name": "FrameWarp-2.5.0-debug.zip", "browser_download_url": "https://github.com/o/r/releases/download/v2.5.0/FrameWarp-2.5.0-debug.zip" },
            { "name": "no-url.zip" },
            { "browser_download_url": "https://github.com/o/r/releases/download/v2.5.0/no-name.zip" },
            "not an object"
          ]
        }
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-release-client-" + Guid.NewGuid().ToString("N"));
    private string CacheFile => Path.Combine(_dir, "etag.json");

    public GitHubReleaseClientTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Answers each request with the next queued response and records what was asked.</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _answers = new();
        public List<HttpRequestMessage> Requests { get; } = new();
        public Exception? Throw { get; set; }

        public FakeGitHub Then(Func<HttpRequestMessage, HttpResponseMessage> answer) { _answers.Enqueue(answer); return this; }

        public FakeGitHub ThenJson(string json, string? etag = "\"e1\"", HttpStatusCode status = HttpStatusCode.OK)
            => Then(_ =>
            {
                var r = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                if (etag != null) r.Headers.ETag = EntityTagHeaderValue.Parse(etag);
                return r;
            });

        public FakeGitHub ThenStatus(HttpStatusCode status, params (string Name, string Value)[] headers)
            => Then(_ =>
            {
                var r = new HttpResponseMessage(status) { Content = new StringContent("{\"message\":\"x\"}") };
                foreach (var (n, v) in headers) r.Headers.TryAddWithoutValidation(n, v);
                return r;
            });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            if (Throw != null) throw Throw;
            if (_answers.Count == 0) throw new InvalidOperationException("Unexpected request: " + request.RequestUri);
            return Task.FromResult(_answers.Dequeue()(request));
        }
    }

    private (GitHubReleaseClient Client, GitHubETagCache Cache) NewClient(FakeGitHub fake)
    {
        var cache = new GitHubETagCache(CacheFile);
        return (new GitHubReleaseClient(new HttpClient(fake), cache), cache);
    }

    // ── Parsing ─────────────────────────────────────────────────────────────────

    [Fact]
    public void ParseRelease_ReadsEveryField()
    {
        var r = GitHubReleaseClient.ParseRelease(ReleaseJson)!;
        Assert.Equal("v2.5.0", r.Tag);
        Assert.Equal("FrameWarp 2.5.0", r.Name);
        Assert.Equal("Notes", r.Body);
        Assert.False(r.Draft);
        Assert.True(r.Prerelease);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 20, 30, TimeSpan.Zero), r.PublishedAt);
        Assert.Equal("https://api.github.com/repos/owner/repo/zipball/v2.5.0", r.ZipballUrl);
    }

    [Fact]
    public void ParseRelease_KeepsOnlyAssetsWithNameAndUrl_InOrder()
    {
        var r = GitHubReleaseClient.ParseRelease(ReleaseJson)!;
        Assert.Equal(new[] { "display-filter-preview.zip", "FrameWarp-2.5.0.zip", "FrameWarp-2.5.0-debug.zip" }, r.Assets.Select(a => a.Name));
        Assert.Equal(12345, r.Assets[1].Size);
        Assert.Equal(-1, r.Assets[2].Size);
        Assert.Null(r.Assets[2].Digest);
    }

    [Fact]
    public void ParseRelease_MissingOrWrongTypedFields_ReadAsEmpty()
    {
        var r = GitHubReleaseClient.ParseRelease("""{ "tag_name": 5, "draft": "yes", "published_at": "not a date", "assets": {} }""")!;
        Assert.Equal("", r.Tag);
        Assert.Null(r.Name);
        Assert.False(r.Draft);
        Assert.Null(r.PublishedAt);
        Assert.Empty(r.Assets);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    public void ParseRelease_NotAReleaseObject_IsNull(string json) => Assert.Null(GitHubReleaseClient.ParseRelease(json));

    [Fact]
    public void ParseReleases_ReadsListInOrder_SkippingNonObjects()
    {
        var list = GitHubReleaseClient.ParseReleases("""[ { "tag_name": "v2" }, 7, { "tag_name": "v1", "draft": true } ]""")!;
        Assert.Equal(new[] { "v2", "v1" }, list.Select(r => r.Tag));
        Assert.True(list[1].Draft);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("nope")]
    public void ParseReleases_NotAList_IsNull(string json) => Assert.Null(GitHubReleaseClient.ParseReleases(json));

    // ── Asset selection ─────────────────────────────────────────────────────────

    [Fact]
    public void FindAsset_TakesTheFirstMatch()
    {
        var r = GitHubReleaseClient.ParseRelease(ReleaseJson)!;
        var a = r.FindAsset(GitHubReleaseClient.StartsAndEndsWith("FrameWarp-", ".zip"));
        Assert.Equal("FrameWarp-2.5.0.zip", a?.Name); // not the -debug one after it
    }

    [Fact]
    public void AssetNamed_IgnoresCase_AndNullWhenAbsent()
    {
        var r = GitHubReleaseClient.ParseRelease(ReleaseJson)!;
        Assert.Equal("FrameWarp-2.5.0.zip", r.AssetNamed("framewarp-2.5.0.ZIP")?.Name);
        Assert.Null(r.AssetNamed("FrameWarp.zip"));
        Assert.Null(r.AssetNamed("no-url.zip")); // dropped: no download URL
    }

    [Fact]
    public void EndsWithContaining_NeedsEveryPart()
    {
        var r = GitHubReleaseClient.ParseRelease(ReleaseJson)!;
        Assert.Equal("FrameWarp-2.5.0-debug.zip", r.FindAsset(GitHubReleaseClient.EndsWithContaining(".zip", "framewarp", "DEBUG"))?.Name);
        Assert.Null(r.FindAsset(GitHubReleaseClient.EndsWithContaining(".7z", "FrameWarp")));
    }

    [Fact]
    public void AssetUrlsByName_IsCaseInsensitive()
    {
        var map = GitHubReleaseClient.ParseRelease(ReleaseJson)!.AssetUrlsByName();
        Assert.Equal(3, map.Count);
        Assert.EndsWith("/FrameWarp-2.5.0.zip", map["FRAMEWARP-2.5.0.zip"]);
    }

    [Theory]
    [InlineData("sha256:ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789", "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    [InlineData("  SHA256: abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789 ", "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    [InlineData("sha512:abcdef", null)]
    [InlineData("sha256:xyz", null)]
    [InlineData("sha256:abcdef01", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Sha256FromDigest_OnlyAccepts64HexSha256(string? digest, string? expected)
    {
        Assert.Equal(expected, GitHubReleaseClient.Sha256FromDigest(digest));
        Assert.Equal(expected, new GitHubAsset("a", "u", Digest: digest).Sha256);
    }

    [Fact]
    public void Sha256FromDigest_MatchesZeroHooksOwnParser()
    {
        foreach (var d in new[] { "sha256:ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789", " sha256:00 ", null, "md5:1" })
            Assert.Equal(ZeroHookService.ParseSha256Digest(d), GitHubReleaseClient.Sha256FromDigest(d));
    }

    // ── Fetching ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetRelease_200_ParsesAndSendsGitHubHeaders()
    {
        var fake = new FakeGitHub().ThenJson(ReleaseJson);
        var (client, _) = NewClient(fake);

        var r = await client.GetReleaseAsync(LatestUrl);

        Assert.Equal("v2.5.0", r?.Tag);
        var req = Assert.Single(fake.Requests);
        Assert.Equal(LatestUrl, req.RequestUri!.ToString()); // the URL (and so the ETag key) is used as given
        Assert.Contains(req.Headers.Accept, h => h.MediaType == "application/vnd.github+json");
        Assert.Empty(req.Headers.IfNoneMatch);
    }

    [Fact]
    public async Task GetRelease_304_AnswersFromTheSavedCopy()
    {
        // First run saves the answer and its ETag...
        var first = new FakeGitHub().ThenJson(ReleaseJson, etag: "W/\"abc\"");
        var (c1, cache1) = NewClient(first);
        Assert.NotNull(await c1.GetReleaseAsync(LatestUrl));
        cache1.WriteNow();

        // ...the next run (new cache instance, same file) asks with If-None-Match and gets 304.
        var second = new FakeGitHub().Then(_ => new HttpResponseMessage(HttpStatusCode.NotModified));
        var (c2, _) = NewClient(second);
        var r = await c2.GetReleaseAsync(LatestUrl);

        Assert.Equal("v2.5.0", r?.Tag);
        Assert.Equal("FrameWarp-2.5.0.zip", r?.AssetNamed("FrameWarp-2.5.0.zip")?.Name);
        var sent = Assert.Single(Assert.Single(second.Requests).Headers.IfNoneMatch);
        Assert.Equal("W/\"abc\"", sent.ToString()); // weak tag sent back whole
    }

    [Fact]
    public async Task GetRelease_WithinFreshWindow_DoesNotAskAgain()
    {
        var fake = new FakeGitHub().ThenJson(ReleaseJson);
        var (client, _) = NewClient(fake);
        await client.GetReleaseAsync(LatestUrl);
        var again = await client.GetReleaseAsync(LatestUrl);
        Assert.Equal("v2.5.0", again?.Tag);
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task ForceRefresh_DropsTheETag_AndAsksAgain()
    {
        var fake = new FakeGitHub().ThenJson(ReleaseJson).ThenJson(ReleaseJson.Replace("v2.5.0", "v2.6.0"), etag: "\"e2\"");
        var (client, _) = NewClient(fake);
        await client.GetReleaseAsync(LatestUrl);

        var r = await client.GetReleaseAsync(LatestUrl, forceRefresh: true);

        Assert.Equal("v2.6.0", r?.Tag);
        Assert.Equal(2, fake.Requests.Count);
        Assert.Empty(fake.Requests[1].Headers.IfNoneMatch);
    }

    [Fact]
    public async Task Invalidate_MakesTheNextReadUnconditional()
    {
        var fake = new FakeGitHub().ThenJson(ReleaseJson).ThenJson(ReleaseJson, etag: "\"e2\"");
        var (client, _) = NewClient(fake);
        await client.GetReleaseAsync(LatestUrl);
        client.Invalidate(LatestUrl);
        await client.GetReleaseAsync(LatestUrl);
        Assert.Equal(2, fake.Requests.Count);
        Assert.Empty(fake.Requests[1].Headers.IfNoneMatch);
    }

    [Fact]
    public async Task RateLimited403_SetsTheFlag_AndLaterCallsDontAsk()
    {
        var reset = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds().ToString();
        var fake = new FakeGitHub().ThenStatus(HttpStatusCode.Forbidden, ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset", reset));
        var (client, _) = NewClient(fake);

        Assert.Null(await client.GetReleaseAsync(LatestUrl));
        Assert.True(client.IsRateLimited);

        // While limited: no request at all, and with no saved copy the answer is null.
        Assert.Null(await client.GetReleasesAsync(ListUrl));
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task RateLimited_AnswersFromTheSavedCopy()
    {
        var reset = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds().ToString();
        var fake = new FakeGitHub()
            .ThenJson(ReleaseJson)
            .ThenStatus(HttpStatusCode.Forbidden, ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset", reset));
        var (client, _) = NewClient(fake);
        await client.GetReleaseAsync(LatestUrl);

        // Another URL trips the limit (a forced refresh of the first would drop its saved copy).
        Assert.Null(await client.GetReleasesAsync(ListUrl));
        Assert.True(client.IsRateLimited);

        var r = await client.GetReleaseAsync(LatestUrl);
        Assert.Equal("v2.5.0", r?.Tag);
        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public async Task Plain403_IsNotARateLimit()
    {
        var fake = new FakeGitHub().ThenStatus(HttpStatusCode.Forbidden, ("X-RateLimit-Remaining", "42"));
        var (client, _) = NewClient(fake);
        Assert.Null(await client.GetReleaseAsync(LatestUrl));
        Assert.False(client.IsRateLimited);
    }

    [Fact]
    public async Task ServerError_FallsBackToTheSavedCopy()
    {
        var fake = new FakeGitHub().ThenJson(ReleaseJson).ThenStatus(HttpStatusCode.BadGateway);
        var (client, cache) = NewClient(fake);
        await client.GetReleaseAsync(LatestUrl);
        cache.WriteNow();

        // A new instance on the same file (no fresh window): the 502 answers with the saved copy.
        var (c2, _) = NewClient(new FakeGitHub().ThenStatus(HttpStatusCode.BadGateway));
        Assert.Equal("v2.5.0", (await c2.GetReleaseAsync(LatestUrl))?.Tag);
    }

    [Fact]
    public async Task ServerError_WithNoSavedCopy_IsNull()
    {
        var (client, _) = NewClient(new FakeGitHub().ThenStatus(HttpStatusCode.InternalServerError));
        Assert.Null(await client.GetReleaseAsync(LatestUrl));
    }

    [Fact]
    public async Task NotFound_DropsTheSavedCopy_AndIsNull()
    {
        var first = new FakeGitHub().ThenJson(ReleaseJson);
        var (c1, cache1) = NewClient(first);
        await c1.GetReleaseAsync(LatestUrl);
        cache1.WriteNow();

        var (c2, _) = NewClient(new FakeGitHub().ThenStatus(HttpStatusCode.NotFound).ThenStatus(HttpStatusCode.InternalServerError));
        Assert.Null(await c2.GetReleaseAsync(LatestUrl)); // release deleted: never the old copy
        Assert.Null(await c2.GetReleaseAsync(LatestUrl)); // and a later error has nothing to fall back on
    }

    [Fact]
    public async Task NetworkError_IsNull_NotAnException()
    {
        var fake = new FakeGitHub { Throw = new HttpRequestException("offline") };
        var (client, _) = NewClient(fake);
        Assert.Null(await client.GetReleaseAsync(LatestUrl));
        Assert.Null(await client.GetReleasesAsync(ListUrl));
        Assert.Null(await client.GetJsonAsync(LatestUrl));
    }

    [Fact]
    public async Task NotAReleaseBody_IsNull()
    {
        var (client, _) = NewClient(new FakeGitHub().ThenJson("[1,2,3]"));
        Assert.Null(await client.GetReleaseAsync(LatestUrl));
    }

    [Fact]
    public async Task GetReleases_ParsesTheList()
    {
        var (client, _) = NewClient(new FakeGitHub().ThenJson("""[ { "tag_name": "nightly-2", "prerelease": true }, { "tag_name": "nightly-1" } ]"""));
        var list = await client.GetReleasesAsync(ListUrl);
        Assert.NotNull(list);
        Assert.Equal(new[] { "nightly-2", "nightly-1" }, list.Select(r => r.Tag));
        Assert.True(list[0].Prerelease);
    }

    [Fact]
    public async Task GetJson_ReturnsTheRawBody()
    {
        var (client, _) = NewClient(new FakeGitHub().ThenJson("""{"tag_name":"v1","custom":42}"""));
        Assert.Contains("\"custom\":42", await client.GetJsonAsync(LatestUrl));
    }

    [Fact]
    public async Task OverlappingCalls_ShareOneRequest()
    {
        var gate = new TaskCompletionSource();
        var fake = new FakeGitHub().Then(_ =>
        {
            gate.Task.Wait(TimeSpan.FromSeconds(5));
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ReleaseJson) };
            r.Headers.ETag = EntityTagHeaderValue.Parse("\"e1\"");
            return r;
        });
        var (client, _) = NewClient(fake);

        var a = Task.Run(() => client.GetReleaseAsync(LatestUrl));
        var b = Task.Run(() => client.GetReleaseAsync(LatestUrl));
        await Task.Delay(200);
        gate.SetResult();

        Assert.Equal("v2.5.0", (await a)?.Tag);
        Assert.Equal("v2.5.0", (await b)?.Tag);
        Assert.Single(fake.Requests);
    }
}
