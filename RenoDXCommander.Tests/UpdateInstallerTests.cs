using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>In-app updates: the installer only counts when it matches the SHA-256 GitHub publishes.</summary>
public class UpdateInstallerTests : IDisposable
{
    private const string Url = "https://github.com/RankFTW/RHI/releases/download/RHI-2.9.6.9/RHI-Setup.exe";
    private static readonly byte[] Installer = Encoding.UTF8.GetBytes("MZ the real installer");
    private static readonly string Sha = Convert.ToHexString(SHA256.HashData(Installer)).ToLowerInvariant();

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-update-tests-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_dir, "app-update");

    public UpdateInstallerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* temp folder; left for the OS to clean */ }
    }

    private static string Api(string? digest) =>
        $$"""{"tag_name":"RHI-2.9.6.9","assets":[{"name":"other.zip","digest":"sha256:{{new string('a', 64)}}"},{"name":"RHI-Setup.exe","digest":{{(digest == null ? "null" : $"\"sha256:{digest}\"")}}}]}""";

    private static string Page(string digest) => $"""
        <a href="/RankFTW/RHI/releases/download/RHI-2.9.6.9/other.zip">other.zip</a><span>sha256:{new string('a', 64)}</span>
        <a href="/RankFTW/RHI/releases/download/RHI-2.9.6.9/RHI-Setup.exe" rel="nofollow">RHI-Setup.exe</a>
        <span class="Truncate-text">sha256:{digest}</span><clipboard-copy id="clipboard-button-sha256:{digest}" value="sha256:{digest}">
        <a href="/RankFTW/RHI/archive/refs/tags/RHI-2.9.6.9.zip">Source code</a>
        """;

    private sealed class FakeGitHub(string? api, string? page, byte[]? file) : HttpMessageHandler
    {
        public int Downloads;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            HttpContent? content = null;
            if (url == "https://api.github.com/repos/RankFTW/RHI/releases/tags/RHI-2.9.6.9") content = api == null ? null : new StringContent(api);
            else if (url == "https://github.com/RankFTW/RHI/releases/expanded_assets/RHI-2.9.6.9") content = page == null ? null : new StringContent(page);
            else if (url == Url) { Downloads++; content = file == null ? null : new ByteArrayContent(file); }
            return Task.FromResult(content == null ? new HttpResponseMessage(HttpStatusCode.Forbidden) : new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private UpdateService Service(FakeGitHub gitHub) =>
        new(new HttpClient(gitHub), new GitHubETagCache(Path.Combine(_dir, "etag.json"))) { DownloadRoot = Root };

    [Fact]
    public async Task MatchingFile_IsReturned_AndCantBeSwapped()
    {
        Directory.CreateDirectory(Path.Combine(Root, "from-an-earlier-update"));
        var result = await Service(new FakeGitHub(Api(Sha), null, Installer)).DownloadInstallerAsync(Url);

        Assert.True(result.Ok);
        Assert.Equal(Installer, ReadShared(result.Path!));
        Assert.Equal("RHI-Setup.exe", Path.GetFileName(result.Path));
        Assert.Equal(Path.GetDirectoryName(result.Path), Assert.Single(Directory.GetDirectories(Root))); // the old one is gone
        Assert.ThrowsAny<IOException>(() => File.WriteAllText(result.Path!, "swapped"));
        Assert.ThrowsAny<IOException>(() => File.Delete(result.Path!));
    }

    private static byte[] ReadShared(string path) => File.ReadAllBytes(path);

    [Fact]
    public async Task ApiLimitUsedUp_UsesTheReleasePage()
    {
        var result = await Service(new FakeGitHub(null, Page(Sha), Installer)).DownloadInstallerAsync(Url);
        Assert.True(result.Ok);
    }

    [Fact]
    public async Task DifferentFile_IsDeleted()
    {
        var result = await Service(new FakeGitHub(Api(Sha), null, Encoding.UTF8.GetBytes("MZ something else"))).DownloadInstallerAsync(Url);
        Assert.Equal(InstallerProblem.ChecksumMismatch, result.Problem);
        Assert.Null(result.Path);
        Assert.Empty(Directory.GetDirectories(Root));
    }

    [Fact]
    public async Task NoChecksum_IsntDownloaded()
    {
        var gitHub = new FakeGitHub(Api(null), null, Installer);
        var result = await Service(gitHub).DownloadInstallerAsync(Url);
        Assert.Equal(InstallerProblem.NoChecksum, result.Problem);
        Assert.Equal(0, gitHub.Downloads);
    }

    [Fact]
    public async Task FailedDownload_LeavesNothing()
    {
        var result = await Service(new FakeGitHub(Api(Sha), null, null)).DownloadInstallerAsync(Url);
        Assert.Equal(InstallerProblem.DownloadFailed, result.Problem);
        Assert.Empty(Directory.GetDirectories(Root));
    }

    [Fact]
    public async Task LockedInstaller_StillStarts()
    {
        var exe = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "whoami.exe"));
        var sha = Convert.ToHexString(SHA256.HashData(exe)).ToLowerInvariant();
        var result = await Service(new FakeGitHub(Api(sha), null, exe)).DownloadInstallerAsync(Url);
        Assert.True(result.Ok);
        using var p = Process.Start(new ProcessStartInfo(result.Path!) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
        Assert.NotNull(p);
        Assert.True(p!.WaitForExit(15000));
    }

    [Theory]
    [InlineData("http://github.com/RankFTW/RHI/releases/download/t/RHI-Setup.exe")]
    [InlineData("https://example.com/RankFTW/RHI/releases/download/t/RHI-Setup.exe")]
    [InlineData("https://github.com/RankFTW/RHI/releases/tag/t")]
    public void OnlyGitHubReleaseFiles(string url) => Assert.Null(UpdateService.ParseReleaseFileUrl(url));

    [Fact]
    public void ReleasePage_TakesOnlyThatFilesChecksum()
    {
        Assert.Equal(Sha, UpdateService.Sha256FromReleasePage(Page(Sha), "RHI-Setup.exe"));
        Assert.Null(UpdateService.Sha256FromReleasePage(Page(Sha), "RDXC-Setup.exe"));
        Assert.Null(UpdateService.Sha256FromReleasePage(Page("none"), "RHI-Setup.exe"));
        Assert.Equal("https://github.com/RankFTW/RHI/releases/tag/RHI-2.9.6.9", UpdateService.ReleasePageUrl(Url));
    }
}
