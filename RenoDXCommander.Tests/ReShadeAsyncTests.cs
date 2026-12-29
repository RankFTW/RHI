using System.Net;
using System.Text;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class ReShadeAsyncTests : IDisposable
{
    private readonly string _tempDir;

    public ReShadeAsyncTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rhi_rs_async_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
        catch (IOException) { }
    }

    [Fact]
    public void ChannelAsync_IsNotLegacyVersion()
    {
        Assert.False(AuxInstallService.IsLegacyVersion(AuxInstallService.ChannelAsync));
        Assert.False(AuxInstallService.IsLegacyVersion("async"));
    }

    [Fact]
    public void GetStagedPathForChannel_Async_ReturnsDedicatedStagingPaths()
    {
        Assert.Equal(AuxInstallService.RsAsyncStagedPath64,
            AuxInstallService.GetStagedPathForChannel(AuxInstallService.ChannelAsync, use32Bit: false));
        Assert.Equal(AuxInstallService.RsAsyncStagedPath32,
            AuxInstallService.GetStagedPathForChannel(AuxInstallService.ChannelAsync, use32Bit: true));
        Assert.Equal(AuxInstallService.RsAsyncStagedPath64,
            AuxInstallService.GetStagedPathForChannel("async", use32Bit: false));
    }

    [Fact]
    public void ParseRsChannel_Async_ReturnsAsyncKind()
    {
        var parsed = ControlCommands.ParseRsChannel("async");
        Assert.NotNull(parsed);
        Assert.Equal(ControlCommands.RsChannelKind.Async, parsed.Value.Kind);
        Assert.Null(parsed.Value.Version);

        var parsedUpper = ControlCommands.ParseRsChannel("Async");
        Assert.NotNull(parsedUpper);
        Assert.Equal(ControlCommands.RsChannelKind.Async, parsedUpper.Value.Kind);
    }

    [Fact]
    public async Task EnsureLatestAsync_StagesBothDlls_NoOpWhenCurrent_UpdatesOnNewTag()
    {
        var v1Release = new GitHubRelease(
            Tag: "v6.9.1-async.1",
            Name: "ReShade 6.9.1 Async 1",
            Body: null,
            Draft: false,
            Prerelease: false,
            PublishedAt: DateTimeOffset.UtcNow,
            ZipballUrl: null,
            Assets: new[]
            {
                new GitHubAsset("ReShade64.dll", "https://example.test/v1/ReShade64.dll", 128),
                new GitHubAsset("ReShade32.dll", "https://example.test/v1/ReShade32.dll", 128),
            });

        var v2Release = v1Release with
        {
            Tag = "v6.9.1-async.2",
            Assets = new[]
            {
                new GitHubAsset("ReShade64.dll", "https://example.test/v2/ReShade64.dll", 128),
                new GitHubAsset("ReShade32.dll", "https://example.test/v2/ReShade32.dll", 128),
            }
        };

        var fakeReleases = new FakeReleaseClient(v1Release);
        int downloadCalls = 0;
        var handler = new StubHttpHandler(req =>
        {
            downloadCalls++;
            var body = req.RequestUri!.AbsolutePath.Contains("/v2/")
                ? new string('B', 256)
                : new string('A', 256);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.ASCII.GetBytes(body))
            };
        });
        using var http = new HttpClient(handler);

        var svc = new ReShadeAsyncService(http, fakeReleases, _tempDir, minDllSize: 64);

        // 1. Initial download stages both DLLs and writes version file
        bool first = await svc.EnsureLatestAsync();
        Assert.True(first);
        Assert.Equal(2, downloadCalls);
        Assert.Equal("v6.9.1-async.1", svc.GetStagedVersionLocal());
        Assert.True(File.Exists(Path.Combine(_tempDir, AuxInstallService.RsStaged64)));
        Assert.True(File.Exists(Path.Combine(_tempDir, AuxInstallService.RsStaged32)));
        Assert.Equal(new string('A', 256), File.ReadAllText(Path.Combine(_tempDir, AuxInstallService.RsStaged64)));

        // 2. Same tag is a no-op (no downloads)
        bool second = await svc.EnsureLatestAsync();
        Assert.False(second);
        Assert.Equal(2, downloadCalls);

        // 3. New tag triggers an update
        fakeReleases.Release = v2Release;
        bool third = await svc.EnsureLatestAsync();
        Assert.True(third);
        Assert.Equal(4, downloadCalls);
        Assert.Equal("v6.9.1-async.2", svc.GetStagedVersionLocal());
        Assert.Equal(new string('B', 256), File.ReadAllText(Path.Combine(_tempDir, AuxInstallService.RsStaged64)));
    }

    [Fact]
    public async Task EnsureLatestAsync_ReturnsFalseWhenOfflineOrMissingAssets()
    {
        var fakeReleases = new FakeReleaseClient(null);
        using var http = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var svc = new ReShadeAsyncService(http, fakeReleases, _tempDir, minDllSize: 64);

        Assert.False(await svc.EnsureLatestAsync());

        // Missing ReShade32.dll
        fakeReleases.Release = new GitHubRelease(
            "v6.9.1-async.1", null, null, false, false, null, null,
            new[] { new GitHubAsset("ReShade64.dll", "https://example.test/ReShade64.dll", 128) });
        Assert.False(await svc.EnsureLatestAsync());
    }

    private sealed class FakeReleaseClient : IGitHubReleaseClient
    {
        public GitHubRelease? Release { get; set; }
        public bool IsRateLimited => false;
        public FakeReleaseClient(GitHubRelease? release) => Release = release;
        public Task<GitHubRelease?> GetReleaseAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult(Release);
        public Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(string apiUrl, bool forceRefresh = false) =>
            Task.FromResult<IReadOnlyList<GitHubRelease>?>(Release != null ? new[] { Release } : Array.Empty<GitHubRelease>());
        public Task<string?> GetJsonAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult<string?>(null);
        public void Invalidate(string apiUrl) { }
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request));
    }
}
