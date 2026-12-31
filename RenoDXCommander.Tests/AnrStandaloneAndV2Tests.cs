using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class AnrStandaloneAndV2Tests
{
    private sealed class NullReporter : ICrashReporter
    {
        public void Log(string message) { }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
        public bool VerboseLogging { get; set; }
    }

    private sealed class FakeGitHubReleaseClient : IGitHubReleaseClient
    {
        private readonly GitHubRelease _info;
        public FakeGitHubReleaseClient(GitHubRelease info) => _info = info;
        public bool IsRateLimited => false;
        public Task<GitHubRelease?> GetReleaseAsync(string apiUrl, bool forceRefresh = false)
            => Task.FromResult<GitHubRelease?>(_info);
        public Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(string apiUrl, bool forceRefresh = false)
            => Task.FromResult<IReadOnlyList<GitHubRelease>?>(new[] { _info });
        public Task<string?> GetJsonAsync(string apiUrl, bool forceRefresh = false)
            => Task.FromResult<string?>(null);
        public void Invalidate(string apiUrl) { }
    }

    private sealed class FakeHttpHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _responses;
        public FakeHttpHandler(Dictionary<string, byte[]> responses) => _responses = responses;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri != null && _responses.TryGetValue(request.RequestUri.ToString(), out var bytes))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static byte[] MakeZip(params (string Entry, string Content)[] files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (entry, content) in files)
            {
                var e = zip.CreateEntry(entry);
                using var w = new StreamWriter(e.Open());
                w.Write(content);
            }
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task AnrFgService_V020Addon_StagesMigratesLegacyAndPreservesInis()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi_anr_v020_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var zipBytes = MakeZip(
                ("Apex Neural Rendering/dlss/nvngx.dll", "sr-dll"),
                ("Apex Neural Rendering/dlss/anr_sr.ini", "sr = 1\nrr = 1\n"),
                ("Apex Neural Rendering/dlssg/nvngx_dlssg.dll", "fg-dll"),
                ("Apex Neural Rendering/dlssg/nr_fg.ini", "max_generated = 5\n"),
                ("Apex Neural Rendering/dlssg/programs/fg-lite/pack.nrx", "prog"));
            var sha = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
            var sumsBytes = System.Text.Encoding.UTF8.GetBytes($"{sha}  anr-0.2.0-optiscaler-addon.zip\n");

            var release = new GitHubRelease(
                "v0.2.0", "ANR 0.2.0", null, false, false, null, null,
                new List<GitHubAsset>
                {
                    new("anr-0.2.0-optiscaler-addon.zip", "https://example.test/addon.zip", zipBytes.Length),
                    new("SHA256SUMS.txt", "https://example.test/SHA256SUMS.txt", sumsBytes.Length),
                });
            using var http = new HttpClient(new FakeHttpHandler(new()
            {
                ["https://example.test/addon.zip"] = zipBytes,
                ["https://example.test/SHA256SUMS.txt"] = sumsBytes,
            }));

            var staging = Path.Combine(root, "staging");
            var svc = new AnrFgService(http, new FakeGitHubReleaseClient(release), staging);
            Assert.True(await svc.EnsureStagingAsync());
            Assert.Equal("v0.2.0", svc.StagedVersion);
            Assert.True(svc.IsStagingReady);

            // Game with legacy "Apex Neural Rendering FG" folder + custom nr_fg.ini
            var game = Path.Combine(root, "game");
            var legacyDir = Path.Combine(game, "OptiScaler", "custom", AnrFgService.LegacyProviderName, "dlssg");
            Directory.CreateDirectory(legacyDir);
            File.WriteAllText(Path.Combine(legacyDir, "nvngx_dlssg.dll"), "old-fg");
            File.WriteAllText(Path.Combine(legacyDir, "nr_fg.ini"), "max_generated = 3\n");

            Assert.Null(svc.Install(game));
            Assert.False(Directory.Exists(Path.Combine(game, "OptiScaler", "custom", AnrFgService.LegacyProviderName)));
            Assert.True(AnrFgService.IsInstalledIn(game));
            Assert.Equal("max_generated = 3\n", File.ReadAllText(Path.Combine(AnrFgService.GetInstallDir(game), "dlssg", "nr_fg.ini")));
            Assert.True(File.Exists(Path.Combine(AnrFgService.GetInstallDir(game), "dlss", "anr_sr.ini")));

            // Customize anr_sr.ini and reinstall — both INIs must survive
            var srIni = Path.Combine(AnrFgService.GetInstallDir(game), "dlss", "anr_sr.ini");
            File.WriteAllText(srIni, "sr = 0\nrr = 1\n");
            Assert.Null(svc.Install(game));
            Assert.Equal("sr = 0\nrr = 1\n", File.ReadAllText(srIni));
            Assert.Equal("max_generated = 3\n", File.ReadAllText(Path.Combine(AnrFgService.GetInstallDir(game), "dlssg", "nr_fg.ini")));

            // HSF InstallAnr places into HSF_anr\Apex Neural Rendering\dlssg\nvngx_dlssg.dll
            var hsfGame = Path.Combine(root, "hsf_game");
            Directory.CreateDirectory(hsfGame);
            var hsf = new HsfService(http, new NullReporter(), new FakeGitHubReleaseClient(release));
            Assert.Null(hsf.InstallAnr(hsfGame, svc));
            Assert.True(HsfService.HasAnrFiles(hsfGame));
            Assert.True(File.Exists(Path.Combine(hsfGame, HsfService.AnrFolder, "Apex Neural Rendering", "dlssg", "nvngx_dlssg.dll")));
            Assert.Equal("v0.2.0", HsfService.ReadAnrVersion(hsfGame));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task AnrStandaloneService_InstallSettingsAndUninstallWithOriginalSentinel()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi_anr_standalone_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var zipBytes = MakeZip(
                ("game/_nvngx.dll", "anr-standalone-dll"),
                ("game/anr/anr.ini", "; header\nsr = 1\nrr = 1\nfg = 1\noverlay = 1\nmax_generated = 5\nhud_input = auto\nfallback = nvidia\n"),
                ("game/anr/path_table.json", "{}"));
            var sha = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
            var sumsBytes = System.Text.Encoding.UTF8.GetBytes($"{sha}  anr-0.2.0-standalone.zip\n");

            var release = new GitHubRelease(
                "v0.2.0", "ANR 0.2.0", null, false, false, null, null,
                new List<GitHubAsset>
                {
                    new("anr-0.2.0-standalone.zip", "https://example.test/standalone.zip", zipBytes.Length),
                    new("SHA256SUMS.txt", "https://example.test/SHA256SUMS.txt", sumsBytes.Length),
                });
            using var http = new HttpClient(new FakeHttpHandler(new()
            {
                ["https://example.test/standalone.zip"] = zipBytes,
                ["https://example.test/SHA256SUMS.txt"] = sumsBytes,
            }));

            var staging = Path.Combine(root, "staging");
            var svc = new AnrStandaloneService(http, new FakeGitHubReleaseClient(release), staging);
            Assert.True(await svc.EnsureStagingAsync());
            Assert.Equal("v0.2.0", svc.StagedVersion);

            // Case 1: Fresh game (no prior _nvngx.dll)
            var game1 = Path.Combine(root, "game1");
            Directory.CreateDirectory(game1);
            Assert.Null(svc.Install(game1));
            Assert.True(AnrStandaloneService.IsInstalledIn(game1));
            Assert.True(AnrStandaloneService.IsRhiInstalled(game1));
            Assert.Equal("v0.2.0", AnrStandaloneService.ReadVersion(game1));
            Assert.Equal(0, new FileInfo(Path.Combine(game1, "_nvngx.dll.original")).Length);

            // Settings read/write + preserve on reinstall
            Assert.Null(AnrStandaloneService.WriteSettings(game1, new AnrStandaloneSettings(Sr: true, Rr: false, Fg: true, Overlay: false, MaxGenerated: 3, HudInput: "backbuffer", Fallback: "none")));
            var read = AnrStandaloneService.ReadSettings(game1);
            Assert.True(read.Sr);
            Assert.False(read.Rr);
            Assert.True(read.Fg);
            Assert.False(read.Overlay);
            Assert.Equal(3, read.MaxGenerated);
            Assert.Equal("backbuffer", read.HudInput);
            Assert.Equal("none", read.Fallback);

            // Reinstall preserves anr.ini
            Assert.Null(svc.Install(game1));
            Assert.False(AnrStandaloneService.ReadSettings(game1).Rr);

            // Uninstall deletes _nvngx.dll, sentinel, and anr\
            Assert.Null(svc.Uninstall(game1));
            Assert.False(AnrStandaloneService.IsInstalledIn(game1));
            Assert.False(File.Exists(Path.Combine(game1, "_nvngx.dll")));
            Assert.False(File.Exists(Path.Combine(game1, "_nvngx.dll.original")));
            Assert.False(Directory.Exists(Path.Combine(game1, "anr")));

            // Case 2: Game with pre-existing _nvngx.dll -> backed up and restored on uninstall
            var game2 = Path.Combine(root, "game2");
            Directory.CreateDirectory(game2);
            File.WriteAllText(Path.Combine(game2, "_nvngx.dll"), "original-game-nvngx");
            Assert.Null(svc.Install(game2));
            Assert.Equal("anr-standalone-dll", File.ReadAllText(Path.Combine(game2, "_nvngx.dll")));
            Assert.Null(svc.Uninstall(game2));
            Assert.Equal("original-game-nvngx", File.ReadAllText(Path.Combine(game2, "_nvngx.dll")));
            Assert.False(File.Exists(Path.Combine(game2, "_nvngx.dll.original")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
