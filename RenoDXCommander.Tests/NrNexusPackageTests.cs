using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using Xunit.Abstractions;

namespace RenoDXCommander.Tests;

[CollectionDefinition("Nexus package install", DisableParallelization = true)]
public class NexusPackageInstallCollection { }

[Collection("Nexus package install")]
public sealed class NrNexusPackageTests : IDisposable
{
    private const string Fx = "reshade-shaders/Shaders/NR Nexus.fx";
    private const string Nr = "NR-Nexus/nvngx_dlssnr.dll";
    private const string Sr = "NR-Nexus/nvngx_dlss.dll";
    private const string Sl = "NR-Nexus/streamline/sl.common.dll";
    private const string Intel = "NR-Nexus/libxess_fg.dll";
    private const string Maxine = "NR-Nexus/vfg/model.dll";
    private const string Notice = "licenses/LICENSE";
    private const string IntelRevision = "0123456789012345678901234567890123456789";

    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
        "rhi-nexus-package-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly ITestOutputHelper _output;
    private readonly Transport _transport = new();
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public NrNexusPackageTests(ITestOutputHelper output) => _output = output;

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private NrNexusPackage Resolver(string data) => new(new HttpClient(_transport, disposeHandler: false), data, _output.WriteLine);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Write(string path, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, value);
    }

    private sealed class Transport : HttpMessageHandler
    {
        public Dictionary<string, string> Paths { get; } = new();
        public List<(string Url, long Bytes)> Downloads { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (!Paths.TryGetValue(url, out var path))
            {
                Downloads.Add((url, 0));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            var stream = File.OpenRead(path);
            Downloads.Add((url, stream.Length));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) });
        }
    }

    private GitHubAsset Register(string path, string url)
    {
        _transport.Paths.Add(url, path);
        return new GitHubAsset(Path.GetFileName(path), url, new FileInfo(path).Length, "sha256:" + Hash(path));
    }

    private static void Zip(string file, IEnumerable<(string Path, byte[] Bytes)> entries)
    {
        using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var stream = archive.CreateEntry(entry.Path).Open();
            stream.Write(entry.Bytes);
        }
    }

    private sealed record Fixture(NrNexusService.Release Release, NrNexusPackage.Row[] Rows);

    private Fixture Make(string version, string intelVersion = "intel", bool legacy = false, string isolation = "")
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, version)).FullName;
        var data = new (string Path, string Content, string? Source, string? Entry)[]
        {
            (NrNexusService.Addon64, version + "-addon", null, null),
            ("NR-Nexus/nexus-temporal.dll", version + "-temporal", null, null),
            (Fx, "effect", null, null),
            (Notice, "license", null, null),
            (Nr, "nr" + isolation, "dlssnr", "nr.dll"),
            (Sr, "sr" + isolation, "dlss", "sr.dll"),
            (Sl, "sl" + isolation, "streamline", "sl.dll"),
            (Intel, intelVersion + isolation, "intel", "lib/libxess_fg.dll"),
            (Maxine, "maxine" + isolation, "maxine", "model.dll"),
        };
        var files = data.Select(x => (x.Path, Bytes: Encoding.UTF8.GetBytes(x.Content))).ToArray();
        var rows = data.Select((x, i) => new NrNexusPackage.Row(x.Path,
            x.Path == Notice ? "NR-Nexus/" + x.Path : x.Path,
            files[i].Bytes.Length, Hash(files[i].Bytes), x.Source, x.Entry)).ToArray();
        var full = Path.Combine(dir, $"NR-Nexus-v{version}-test-windows-x64.zip");
        var core = Path.Combine(dir, $"RHI-Nexus-v{version}-core.zip");
        var manifest = Path.Combine(dir, $"RHI-Nexus-v{version}-manifest.json");
        Zip(full, files.Append(("dxgi.dll", Encoding.UTF8.GetBytes("never deploy"))));
        Zip(core, files.Where((x, i) => rows[i].Source == null));
        var baseUrl = "https://nexus.invalid/" + version + "/";
        var fullAsset = Register(full, baseUrl + Path.GetFileName(full));
        if (legacy)
            return new(new(version, fullAsset.Url, fullAsset), rows);
        var coreAsset = Register(core, baseUrl + Path.GetFileName(core));
        var sources = new Dictionary<string, NrNexusPackage.Source>
        {
            ["dlssnr"] = new("310.9.16", "test", "https://nexus.invalid/nr"),
            ["dlss"] = new("test", "test", "https://nexus.invalid/sr"),
            ["streamline"] = new("2.14.16", "test", "https://nexus.invalid/sl"),
            ["intel"] = new("3.0.2", IntelRevision, $"https://raw.githubusercontent.com/intel/xess/{IntelRevision}/"),
            ["maxine"] = new("0.2.0.0", "wheel", "https://nexus.invalid/never-wheel"),
        };
        var index = new NrNexusPackage.Index(1, version,
            new(fullAsset.Name, fullAsset.Size, fullAsset.Sha256!),
            new(coreAsset.Name, coreAsset.Size, coreAsset.Sha256!), sources, rows);
        File.WriteAllText(manifest, JsonSerializer.Serialize(index, _json));
        var manifestAsset = Register(manifest, baseUrl + Path.GetFileName(manifest));
        return new(new(version, fullAsset.Url, fullAsset, coreAsset, manifestAsset), rows);
    }

    private void Traffic(params GitHubAsset[] assets)
    {
        Assert.Equal(assets.Select(a => (a.Url, a.Size)).ToArray(), _transport.Downloads.ToArray());
        _output.WriteLine($"Traffic: {_transport.Downloads.Sum(d => d.Bytes):N0} bytes ({_transport.Downloads.Count} assets).");
        _transport.Downloads.Clear();
    }

    private static void CheckPayload(string target, Fixture fixture, bool legacy = false)
    {
        Assert.Equal(fixture.Release.Version, File.ReadAllText(Path.Combine(target, "version.txt")));
        foreach (var row in fixture.Rows.Where(r => !legacy || r.Path != Notice))
        {
            Assert.Equal(row.Bytes, new FileInfo(Path.Combine(target, row.Destination)).Length);
            Assert.Equal(row.Sha256.ToUpperInvariant(), Hash(Path.Combine(target, row.Destination)));
        }
        Assert.False(File.Exists(Path.Combine(target, "dxgi.dll")));
    }

    [Fact]
    public async Task EmptyCacheDownloadsFullOnce_ThenCoreOnlyAndHistoricalVersion()
    {
        var first = Make("2.0.0");
        var update = Make("2.0.1");
        var old = Make("1.9.1", legacy: true);
        var data = Path.Combine(_root, "data");
        var latest = Path.Combine(data, "nr-nexus");
        var resolver = Resolver(data);
        await resolver.Stage(first.Release, latest);
        CheckPayload(latest, first);
        Traffic(first.Release.ManifestAsset!, first.Release.FullAsset!);
        await resolver.Stage(update.Release, latest);
        CheckPayload(latest, update);
        Traffic(update.Release.ManifestAsset!, update.Release.CoreAsset!);

        var pinned = Path.Combine(data, "nr-nexus-versions", first.Release.Version);
        await resolver.Stage(first.Release, pinned);
        CheckPayload(pinned, first);
        Traffic(first.Release.ManifestAsset!, first.Release.CoreAsset!);

        var legacy = Path.Combine(data, "nr-nexus-versions", old.Release.Version);
        await resolver.Stage(old.Release, legacy);
        CheckPayload(legacy, old, legacy: true);
        Traffic(old.Release.FullAsset!);
        CheckPayload(latest, update);
    }

    private sealed class RecordingProgress : IProgress<(string message, double percent)>
    {
        public List<(string message, double percent)> Reports { get; } = new();
        public void Report((string message, double percent) value) => Reports.Add(value);
    }

    [Fact]
    public async Task ReportsFullAndCoreTransferProgress_ThenChecksAndExtracts()
    {
        var first = Make("2.0.0");
        var next = Make("2.0.1");
        var data = Path.Combine(_root, "data");
        var target = Path.Combine(data, "nr-nexus");
        var resolver = Resolver(data);
        var progress = new RecordingProgress();

        void CheckTransfer(GitHubAsset asset)
        {
            var reports = progress.Reports.Where(p => p.message.Contains(asset.Name, StringComparison.Ordinal)).ToArray();
            Assert.Contains(reports, p => p.percent == 0);
            Assert.Contains(reports, p => p.percent == 100);
            Assert.Contains(reports, p => p.percent == -1 && p.message.Contains("Checking", StringComparison.Ordinal));
            Assert.Contains(reports, p => p.percent == -1 && p.message.Contains("Extracting", StringComparison.Ordinal));
        }

        await resolver.Stage(first.Release, target, progress);
        CheckTransfer(first.Release.FullAsset!);
        CheckPayload(target, first);
        Traffic(first.Release.ManifestAsset!, first.Release.FullAsset!);

        progress.Reports.Clear();
        await resolver.Stage(next.Release, target, progress);
        CheckTransfer(next.Release.CoreAsset!);
        Assert.DoesNotContain(progress.Reports, p => p.message.Contains(next.Release.FullAsset!.Name, StringComparison.Ordinal));
        CheckPayload(target, next);
        Traffic(next.Release.ManifestAsset!, next.Release.CoreAsset!);
    }

    [Fact]
    public async Task ImportsOldStagingAndSharedComponentCachesBeforeReplacing()
    {
        var first = Make("2.0.0", legacy: true);
        var next = Make("2.0.1");
        var data = Path.Combine(_root, "data");
        var latest = Path.Combine(data, "nr-nexus");
        var resolver = Resolver(data);
        await resolver.Stage(first.Release, latest);
        Traffic(first.Release.FullAsset!);
        var versions = new[]
        {
            (Nr, Path.Combine(data, "DLSS-NR", "310.9.16", Path.GetFileName(Nr))),
            (Sr, Path.Combine(data, "DLSS", "310.9.16", Path.GetFileName(Sr))),
            (Sl, Path.Combine(data, "Streamline", "2.14.16", Path.GetFileName(Sl))),
            (Intel, Path.Combine(data, "rtx40mfg", "xess", Path.GetFileName(Intel))),
        };
        foreach (var (source, dest) in versions)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Move(Path.Combine(latest, source), dest);
        }
        Assert.False(Directory.Exists(Path.Combine(data, "nr-nexus-runtime-cache")));
        await resolver.Stage(next.Release, latest);
        CheckPayload(latest, next);
        Traffic(next.Release.ManifestAsset!, next.Release.CoreAsset!);
        foreach (var row in next.Rows.Where(r => r.Source != null))
            Assert.Equal(row.Sha256, Hash(Path.Combine(data, "nr-nexus-runtime-cache", row.Sha256)));
        foreach (var (source, dest) in versions)
            Assert.Equal(next.Rows.Single(r => r.Path == source).Sha256, Hash(dest));
    }

    [Fact]
    public async Task ChangedRuntimeDownloadsOnlyTheNewFileAndCore()
    {
        var first = Make("2.0.0");
        var update = Make("2.0.1", "IntEl"); // same size, different hash
        var data = Path.Combine(_root, "data");
        var latest = Path.Combine(data, "nr-nexus");
        var resolver = Resolver(data);
        await resolver.Stage(first.Release, latest);
        Traffic(first.Release.ManifestAsset!, first.Release.FullAsset!);
        var vendor = Path.Combine(_root, "intel-next.dll");
        File.WriteAllText(vendor, "IntEl");
        var asset = Register(vendor, $"https://raw.githubusercontent.com/intel/xess/{IntelRevision}/lib/libxess_fg.dll");
        await resolver.Stage(update.Release, latest);
        CheckPayload(latest, update);
        Traffic(update.Release.ManifestAsset!, asset, update.Release.CoreAsset!);
        var previous = first.Rows.Single(r => r.Path == Intel);
        Assert.Equal(previous.Sha256, Hash(Path.Combine(data, "nr-nexus-runtime-cache", previous.Sha256)));
    }

    [Fact]
    public async Task DamagedCoreFallsBackToFull_DamagedFullPreservesOldStaging()
    {
        var first = Make("2.0.0");
        var next = Make("2.0.1");
        var bad = Make("2.0.2");
        var data = Path.Combine(_root, "data");
        var latest = Path.Combine(data, "nr-nexus");
        var resolver = Resolver(data);
        await resolver.Stage(first.Release, latest);
        Traffic(first.Release.ManifestAsset!, first.Release.FullAsset!);
        File.WriteAllText(_transport.Paths[next.Release.CoreAsset!.Url], "corrupt");
        await resolver.Stage(next.Release, latest);
        CheckPayload(latest, next);
        Assert.Equal(new[] { next.Release.ManifestAsset!.Url, next.Release.CoreAsset.Url, next.Release.FullAsset!.Url },
            _transport.Downloads.Select(x => x.Url));
        _transport.Downloads.Clear();
        File.WriteAllText(_transport.Paths[bad.Release.CoreAsset!.Url], "corrupt");
        File.WriteAllText(_transport.Paths[bad.Release.FullAsset!.Url], "corrupt");
        await Assert.ThrowsAsync<InvalidDataException>(() => resolver.Stage(bad.Release, latest));
        CheckPayload(latest, next);
        Assert.Equal(new[] { bad.Release.ManifestAsset!.Url, bad.Release.CoreAsset.Url, bad.Release.FullAsset.Url },
            _transport.Downloads.Select(x => x.Url));
    }

    private sealed class NullReporter : ICrashReporter
    {
        public bool VerboseLogging { get; set; }
        public void Log(string message) { }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
    }

    private sealed class Releases(params GitHubRelease[] values) : IGitHubReleaseClient
    {
        public bool IsRateLimited => false;
        public Task<GitHubRelease?> GetReleaseAsync(string url, bool forceRefresh = false) => Task.FromResult<GitHubRelease?>(values.FirstOrDefault());
        public Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(string url, bool forceRefresh = false) => Task.FromResult<IReadOnlyList<GitHubRelease>?>(values);
        public Task<string?> GetJsonAsync(string url, bool forceRefresh = false) => Task.FromResult<string?>(null);
        public void Invalidate(string url) { }
    }

    [Fact]
    public async Task PublicInstallEntryForSecondGameUsesAlreadyStagedPayload()
    {
        // A version unique to this test avoids sharing the static RHI stage with other test classes.
        var fixture = Make("99.123.456", isolation: "second-game");
        var r = fixture.Release;
        var gh = new GitHubRelease("v" + r.Version, null, null, false, false, null, null,
            [r.CoreAsset!, r.ManifestAsset!, r.FullAsset!]);
        using var client = new HttpClient(_transport, disposeHandler: false);
        var service = new NrNexusService(client, new NullReporter(), new Releases(gh));
        await service.FetchAvailableVersionsAsync(forceRefresh: true);
        var (dir, pinned) = await service.EnsureSourceAsync(r.Version);
        Assert.NotNull(dir);
        Traffic(r.ManifestAsset!, r.FullAsset!);
        var game1 = Directory.CreateDirectory(Path.Combine(_root, "game1")).FullName;
        var game2 = Directory.CreateDirectory(Path.Combine(_root, "game2")).FullName;
        service.Install(game1, null, dir!, pinned);
        var second = await service.EnsureSourceAsync(r.Version);
        Assert.Equal((dir, pinned), second);
        service.Install(game2, null, second.SourceDir!, second.Pinned);
        Assert.Empty(_transport.Downloads);
        foreach (var row in fixture.Rows.Where(r => r.Path != Fx))
            Assert.Equal(Hash(Path.Combine(game1, row.Destination)), Hash(Path.Combine(game2, row.Destination)));
        Assert.Equal(r.Version, NrNexusService.ReadMarker(game2).Installed);
    }

    [Fact]
    public async Task PrivateSrChoice_SwapUpgradeDowngradeAndRestore_LeavesSharedPayloadAndOtherGameUntouched()
    {
        var older = Make("93.1.1", isolation: "older-sr");
        var newer = Make("93.1.2", isolation: "newer-sr");
        var releases = new[] { newer, older }.Select(f => new GitHubRelease(
            "v" + f.Release.Version, null, null, false, false, null, null,
            [f.Release.CoreAsset!, f.Release.ManifestAsset!, f.Release.FullAsset!])).ToArray();
        using var client = new HttpClient(_transport, disposeHandler: false);
        var service = new NrNexusService(client, new NullReporter(), new Releases(releases));
        var dlss = new DlssStreamlineService(client);
        await service.FetchAvailableVersionsAsync(forceRefresh: true);
        var first = await service.EnsureSourceAsync(older.Release.Version);
        var second = await service.EnsureSourceAsync(newer.Release.Version);
        Assert.NotNull(first.SourceDir);
        Assert.NotNull(second.SourceDir);
        var game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        var chosen = Path.Combine(TestEnvironment.DataDir, "DLSS", "93.7.10.0", NrNexusService.SrDllName);
        Write(chosen, "selected SR");
        var nr = Path.Combine(_root, "selected-nr.dll");
        Write(nr, "selected NR");
        Write(Path.Combine(game, NrNexusService.SrDllName), "native SR");
        service.Install(game, nr, first.SourceDir!, first.Pinned);
        service.Install(other, null, first.SourceDir!, first.Pinned);
        var oldBundled = Hash(Path.Combine(first.SourceDir!, Sr));
        var newBundled = Hash(Path.Combine(second.SourceDir!, Sr));
        var before = NrNexusService.ReadMarker(game);
        var addon = Hash(Path.Combine(game, NrNexusService.Addon64));
        var streamline = Hash(Path.Combine(game, Sl));
        var downloadsBefore = _transport.Downloads.Count;

        Assert.Equal(chosen, await NrNexusService.ResolveSrDllAsync("93.7.10", dlss));
        await service.ReplaceSrDllAsync(game, "93.7.10", dlss);
        Assert.Equal(Hash(chosen), Hash(NrNexusService.SrDllPath(game)));
        Assert.Equal(oldBundled, Hash(NrNexusService.SrDllPath(other)));
        Assert.Equal(before, NrNexusService.ReadMarker(game));
        Assert.Equal(addon, Hash(Path.Combine(game, NrNexusService.Addon64)));
        Assert.Equal(streamline, Hash(Path.Combine(game, Sl)));
        Assert.Equal("selected NR", File.ReadAllText(NrNexusService.NrDllPath(game)));
        Assert.Equal("native SR", File.ReadAllText(Path.Combine(game, NrNexusService.SrDllName)));
        Assert.Equal(downloadsBefore, _transport.Downloads.Count);

        service.Install(game, nr, second.SourceDir!, second.Pinned, chosen);
        Assert.Equal(Hash(chosen), Hash(NrNexusService.SrDllPath(game)));
        await service.ReplaceSrDllAsync(game, "", dlss);
        Assert.Equal(newBundled, Hash(NrNexusService.SrDllPath(game)));
        service.Install(game, nr, second.SourceDir!, second.Pinned, chosen);
        service.Install(game, nr, first.SourceDir!, first.Pinned, chosen);
        Assert.Equal(Hash(chosen), Hash(NrNexusService.SrDllPath(game)));
        await service.ReplaceSrDllAsync(game, "", dlss);
        Assert.Equal(oldBundled, Hash(NrNexusService.SrDllPath(game)));
        Assert.Equal(oldBundled, Hash(Path.Combine(first.SourceDir!, Sr)));
        Assert.Equal(newBundled, Hash(Path.Combine(second.SourceDir!, Sr)));
        Assert.Equal("selected NR", File.ReadAllText(NrNexusService.NrDllPath(game)));
        Assert.Equal("native SR", File.ReadAllText(Path.Combine(game, NrNexusService.SrDllName)));

        await Assert.ThrowsAsync<FileNotFoundException>(() => service.ReplaceSrDllAsync(game, "93.7.11", dlss));
        Assert.Equal(oldBundled, Hash(NrNexusService.SrDllPath(game)));
        using (File.Open(NrNexusService.SrDllPath(game), FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<IOException>(() => service.ReplaceSrDllAsync(game, "93.7.10", dlss));
        Assert.Equal(oldBundled, Hash(NrNexusService.SrDllPath(game)));
        Assert.Throws<FileNotFoundException>(() => service.Install(game, nr, second.SourceDir!, second.Pinned, Path.Combine(_root, "missing.dll")));
        Assert.Equal(before, NrNexusService.ReadMarker(game));
        Assert.Equal(oldBundled, Hash(NrNexusService.SrDllPath(game)));

        // The independent SR override is also carried through the actual automatic package update.
        service.Install(game, nr, first.SourceDir!, null, chosen);
        Assert.True(await service.PrepareAutomaticUpdateAsync([game], enabled: true));
        Assert.True(service.UpdateInstalled(game, nr, chosen));
        Assert.Equal(newer.Release.Version, NrNexusService.ReadMarker(game).Installed);
        Assert.Null(NrNexusService.ReadMarker(game).Pinned);
        Assert.Equal(Hash(chosen), Hash(NrNexusService.SrDllPath(game)));
        await service.ReplaceSrDllAsync(game, "", dlss);
        Assert.Equal(newBundled, Hash(NrNexusService.SrDllPath(game)));
    }

    [Fact]
    public async Task PrivateSrLatest_UsesStableManifestAndDownloadsOnlyTheNeededDll()
    {
        var release = Make("93.2.1", isolation: "latest-sr");
        var r = release.Release;
        var gh = new GitHubRelease("v" + r.Version, null, null, false, false, null, null,
            [r.CoreAsset!, r.ManifestAsset!, r.FullAsset!]);
        const string manifestUrl = "https://raw.githubusercontent.com/RankFTW/RHI/main/dlss_manifest.json";
        const string stableUrl = "https://sr.invalid/stable.zip";
        const string oldUrl = "https://sr.invalid/old.zip";
        var manifest = Path.Combine(_root, "dlss_manifest.json");
        var stable = Path.Combine(_root, "stable.zip");
        var old = Path.Combine(_root, "old.zip");
        Zip(stable, [(NrNexusService.SrDllName, Encoding.UTF8.GetBytes("stable SR"))]);
        Zip(old, [(NrNexusService.SrDllName, Encoding.UTF8.GetBytes("old SR"))]);
        _transport.Paths.Add(stableUrl, stable);
        _transport.Paths.Add(oldUrl, old);
        _transport.Paths.Add(manifestUrl, manifest);
        Write(manifest, JsonSerializer.Serialize(new DlssManifestData
        {
            Dlss = [new() { Version = "93.8.2", Url = stableUrl }, new() { Version = "93.8.1", Url = oldUrl }],
            DlssDev = [new() { Version = "93.8.3", Url = "https://sr.invalid/dev.zip" }]
        }));
        using var client = new HttpClient(_transport, disposeHandler: false);
        var dlss = new DlssStreamlineService(client);
        var svc = new NrNexusService(client, new NullReporter(), new Releases(gh));
        await dlss.FetchManifestAsync();
        Assert.Equal("93.8.2", dlss.LatestStableDlssVersion);
        var source = await svc.EnsureSourceAsync(r.Version);
        Assert.NotNull(source.SourceDir);
        var game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        svc.Install(game, null, source.SourceDir!, source.Pinned);
        var baseline = NrNexusService.ReadMarker(game);
        var mark = _transport.Downloads.Count;
        await svc.ReplaceSrDllAsync(game, "93.8.1", dlss);
        Assert.Equal("old SR", File.ReadAllText(NrNexusService.SrDllPath(game)));
        Assert.Equal(new[] { oldUrl }, _transport.Downloads.Skip(mark).Select(d => d.Url));
        mark = _transport.Downloads.Count;
        await svc.RefreshLatestSrAsync(game, dlss);
        Assert.Equal("stable SR", File.ReadAllText(NrNexusService.SrDllPath(game)));
        Assert.Equal(new[] { stableUrl }, _transport.Downloads.Skip(mark).Select(d => d.Url));
        mark = _transport.Downloads.Count;
        await svc.RefreshLatestSrAsync(game, dlss);
        Assert.Equal(mark, _transport.Downloads.Count);
        Assert.Equal(baseline, NrNexusService.ReadMarker(game)); // pinned Nexus did not update

        // A newer stable DLL becomes available, but downloading it fails. Keep the working SR.
        Write(manifest, JsonSerializer.Serialize(new DlssManifestData
        {
            Dlss = [new() { Version = "93.8.4", Url = "https://sr.invalid/unavailable.zip" }]
        }));
        await dlss.FetchManifestAsync();
        await Assert.ThrowsAsync<FileNotFoundException>(() => svc.RefreshLatestSrAsync(game, dlss));
        Assert.Equal("stable SR", File.ReadAllText(NrNexusService.SrDllPath(game)));
        Assert.Equal(baseline, NrNexusService.ReadMarker(game));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task PublicEntryRepairsWarmStagingBeforeItCanChangeTheGame(bool pinned, bool delete)
    {
        var version = $"98.{(pinned ? 1 : 2)}.{(delete ? 1 : 2)}";
        var fixture = Make(version, isolation: version);
        var r = fixture.Release;
        var gh = new GitHubRelease("v" + r.Version, null, null, false, false, null, null,
            [r.CoreAsset!, r.ManifestAsset!, r.FullAsset!]);
        using var client = new HttpClient(_transport, disposeHandler: false);
        var service = new NrNexusService(client, new NullReporter(), new Releases(gh));
        await service.FetchAvailableVersionsAsync(forceRefresh: true);
        var wanted = pinned ? version : null;
        var source = await service.EnsureSourceAsync(wanted);
        Assert.NotNull(source.SourceDir);
        Traffic(r.ManifestAsset!, r.FullAsset!);

        var game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        var selected = Path.Combine(_root, "selected.dll");
        Write(selected, "player selected NR");
        service.Install(game, selected, source.SourceDir!, wanted);
        var installedBefore = NrNexusService.ReadMarker(game);
        var stagedDll = Path.Combine(source.SourceDir!, Maxine);
        if (delete) File.Delete(stagedDll);
        else File.WriteAllBytes(stagedDll, new byte[new FileInfo(stagedDll).Length]); // same length, wrong hash

        Assert.Throws<InvalidDataException>(() => service.Install(game, selected, source.SourceDir!, wanted));
        Assert.Equal(fixture.Rows.Single(f => f.Path == Maxine).Sha256, Hash(Path.Combine(game, Maxine)));
        Assert.Equal(installedBefore, NrNexusService.ReadMarker(game));
        Assert.Equal("player selected NR", File.ReadAllText(NrNexusService.NrDllPath(game)));

        source = await service.EnsureSourceAsync(wanted);
        Assert.NotNull(source.SourceDir);
        CheckPayload(source.SourceDir!, fixture);
        Traffic(r.ManifestAsset!, r.CoreAsset!);
        service.Install(game, selected, source.SourceDir!, wanted);
        Assert.Equal(installedBefore, NrNexusService.ReadMarker(game));
        Assert.Equal("player selected NR", File.ReadAllText(NrNexusService.NrDllPath(game)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublicEntryFailedWarmRepairKeepsOldInstall(bool pinned)
    {
        var version = $"97.{(pinned ? 1 : 2)}.0";
        var fixture = Make(version, isolation: version);
        var r = fixture.Release;
        var gh = new GitHubRelease("v" + r.Version, null, null, false, false, null, null,
            [r.CoreAsset!, r.ManifestAsset!, r.FullAsset!]);
        using var client = new HttpClient(_transport, disposeHandler: false);
        var service = new NrNexusService(client, new NullReporter(), new Releases(gh));
        await service.FetchAvailableVersionsAsync(forceRefresh: true);
        var wanted = pinned ? version : null;
        var source = await service.EnsureSourceAsync(wanted);
        Assert.NotNull(source.SourceDir);
        Traffic(r.ManifestAsset!, r.FullAsset!);
        var game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        var selected = Path.Combine(_root, "selected.dll");
        Write(selected, "player selected NR");
        service.Install(game, selected, source.SourceDir!, wanted);
        var marker = NrNexusService.ReadMarker(game);
        var ownership = File.ReadAllBytes(Path.Combine(game, RenoDXCommander.Models.RhiInstallManifest.FileName));
        Write(Path.Combine(game, "reshade.ini"), "player config");
        var stagedDll = Path.Combine(source.SourceDir!, Maxine);
        File.Delete(stagedDll);
        var hash = fixture.Rows.Single(row => row.Path == Maxine).Sha256;
        File.Delete(Path.Combine(TestEnvironment.DataDir, "nr-nexus-runtime-cache", hash));
        File.WriteAllText(_transport.Paths[r.FullAsset!.Url], "broken archive");

        var unavailable = await service.EnsureSourceAsync(wanted);
        Assert.Null(unavailable.SourceDir);
        Assert.Equal(new[] { r.ManifestAsset!.Url, r.FullAsset.Url }, _transport.Downloads.Select(d => d.Url));
        Assert.Equal(hash, Hash(Path.Combine(game, Maxine)));
        Assert.Equal(ownership, File.ReadAllBytes(Path.Combine(game, RenoDXCommander.Models.RhiInstallManifest.FileName)));
        Assert.Equal(marker, NrNexusService.ReadMarker(game));
        Assert.Equal("player selected NR", File.ReadAllText(NrNexusService.NrDllPath(game)));
        Assert.Equal("player config", File.ReadAllText(Path.Combine(game, "reshade.ini")));
    }

    [Theory]
    [InlineData(true, false, false)] // all games current
    [InlineData(true, true, true)] // only pinned game behind
    [InlineData(false, false, true)] // updates turned off
    [InlineData(true, false, true)] // an actual automatic update
    public async Task AutoRefreshOnlyStagesWhenAnUnpinnedGameNeedsARelease(
        bool enabled, bool pinned, bool newerRelease)
    {
        var version = $"94.{(enabled ? 1 : 2)}.{(pinned ? 1 : 2)}{(newerRelease ? 1 : 2)}";
        var first = Make(version, legacy: true, isolation: version);
        var next = newerRelease ? Make(version + ".1", isolation: version) : first;
        var releases = new[] { next, first }.Distinct().Select(f => new GitHubRelease(
            "v" + f.Release.Version, null, null, false, false, null, null,
            new[] { f.Release.FullAsset, f.Release.CoreAsset, f.Release.ManifestAsset }.OfType<GitHubAsset>().ToArray())).ToArray();
        using var client = new HttpClient(_transport, disposeHandler: false);
        // Distinct versions isolate this test from the shared test data/cache.
        var firstOnly = new NrNexusService(client, new NullReporter(), new Releases(releases[^1]));
        await firstOnly.FetchAvailableVersionsAsync(forceRefresh: true);
        var source = await firstOnly.EnsureSourceAsync(pinned ? version : null);
        Assert.NotNull(source.SourceDir);
        Traffic(first.Release.FullAsset!);
        var game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        firstOnly.Install(game, null, source.SourceDir!, pinned ? version : null);
        // This is exactly the stage produced by old RHI: valid files, no integrity receipt.
        File.Delete(Path.Combine(source.SourceDir!, "rhi-payload.json"));

        var service = new NrNexusService(client, new NullReporter(), new Releases(releases));
        var ready = await service.PrepareAutomaticUpdateAsync([game], enabled);
        Assert.Equal(enabled && !pinned && newerRelease, ready);
        if (ready)
        {
            Traffic(next.Release.ManifestAsset!, next.Release.CoreAsset!);
            Assert.True(service.UpdateInstalled(game));
            Assert.Equal(next.Release.Version, NrNexusService.ReadMarker(game).Installed);
        }
        else
        {
            Assert.Empty(_transport.Downloads);
            Assert.Equal(version, NrNexusService.ReadMarker(game).Installed);
            Assert.False(File.Exists(Path.Combine(source.SourceDir!, "rhi-payload.json")));
        }
    }

    [Fact]
    public async Task AutoRefreshCanFillMissingFxWithoutDownloadingPackage()
    {
        var fixture = Make("93.1.0", legacy: true, isolation: "fx-only");
        var r = fixture.Release;
        var gh = new GitHubRelease("v" + r.Version, null, null, false, false, null, null, [r.FullAsset!]);
        using var client = new HttpClient(_transport, disposeHandler: false);
        var service = new NrNexusService(client, new NullReporter(), new Releases(gh));
        await service.FetchAvailableVersionsAsync(forceRefresh: true);
        var source = await service.EnsureSourceAsync(null);
        Assert.NotNull(source.SourceDir);
        Traffic(r.FullAsset!);
        var game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        service.Install(game, null, source.SourceDir!, null);
        File.Delete(Path.Combine(source.SourceDir!, "rhi-payload.json"));
        File.Delete(Path.Combine(source.SourceDir!, Fx));
        var raw = Path.Combine(_root, "effect");
        Write(raw, "effect");
        var fxAsset = Register(raw, $"https://raw.githubusercontent.com/williamstosh/DLSS5-NR-Nexus/v{r.Version}/distribution/NR%20Nexus.fx");

        Assert.False(await service.PrepareAutomaticUpdateAsync([game], enabled: true));
        Assert.Empty(_transport.Downloads);
        Assert.True(await service.EnsureEffectAsync(game));
        Assert.True(NrNexusService.EffectMissing(game));
        Traffic(fxAsset);
        Assert.False(File.Exists(Path.Combine(source.SourceDir!, "rhi-payload.json")));

        // Explicit reinstall still verifies the legacy archive.
        source = await service.EnsureSourceAsync(null);
        Assert.NotNull(source.SourceDir);
        CheckPayload(source.SourceDir!, fixture, legacy: true);
        Traffic(r.FullAsset!);
    }

    [Fact]
    public async Task RestoreInstalledBundledNr_UsesVerifiedVersionWithoutDowngradingLatest()
    {
        var fixture = Make("95.1.0", isolation: "bundled-nr");
        var r = fixture.Release;
        var gh = new GitHubRelease("v" + r.Version, null, null, false, false, null, null,
            [r.CoreAsset!, r.ManifestAsset!, r.FullAsset!]);
        using var client = new HttpClient(_transport, disposeHandler: false);
        var service = new NrNexusService(client, new NullReporter(), new Releases(gh));
        await service.FetchAvailableVersionsAsync(forceRefresh: true);
        var source = await service.EnsureSourceAsync(null);
        Assert.NotNull(source.SourceDir);
        Traffic(r.ManifestAsset!, r.FullAsset!);
        var game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        var selected = Path.Combine(_root, "selected.dll");
        Write(selected, "player selected NR");
        service.Install(game, selected, source.SourceDir!, null);
        await service.ReplaceWithInstalledBundledNrDllAsync(game, r.Version);
        var nrHash = fixture.Rows.Single(f => f.Path == Nr).Sha256;
        Assert.Equal(nrHash, Hash(NrNexusService.NrDllPath(game)));
        Assert.Empty(_transport.Downloads);

        // The latest staged version is still correct by its label, but its bundled
        // NR DLL is now damaged. Never restore those bytes to the game.
        service.Install(game, selected, source.SourceDir!, null);
        File.WriteAllText(Path.Combine(source.SourceDir!, Nr), "damaged");
        await service.ReplaceWithInstalledBundledNrDllAsync(game, r.Version);
        Assert.Equal(nrHash, Hash(NrNexusService.NrDllPath(game)));
        Traffic(r.ManifestAsset!, r.CoreAsset!);
        Assert.Equal((r.Version, (string?)null), NrNexusService.ReadMarker(game));
    }

    [Fact]
    public async Task OldReleaseWithoutDependencyManifest_GainsReceiptAndChecksLaterInstalls()
    {
        var fixture = Make("96.1.0", legacy: true, isolation: "historical");
        var r = fixture.Release;
        var gh = new GitHubRelease("v" + r.Version, null, null, false, false, null, null, [r.FullAsset!]);
        using var client = new HttpClient(_transport, disposeHandler: false);
        var service = new NrNexusService(client, new NullReporter(), new Releases(gh));
        var source = await service.EnsureSourceAsync(r.Version);
        Assert.NotNull(source.SourceDir);
        Traffic(r.FullAsset!);
        // No manifest/receipt from a previous RHI: verify the same legacy full release once.
        File.Delete(Path.Combine(source.SourceDir!, "rhi-payload.json"));
        source = await service.EnsureSourceAsync(r.Version);
        Assert.NotNull(source.SourceDir);
        CheckPayload(source.SourceDir!, fixture, legacy: true);
        Traffic(r.FullAsset!);
        Assert.Equal(source, await service.EnsureSourceAsync(r.Version));
        Assert.Empty(_transport.Downloads);
    }

    [Fact]
    public async Task ActualReleaseArtifacts_AreByteIdenticalInFullAndCoreGameInstalls()
    {
        var assets = Environment.GetEnvironmentVariable("RHI_NEXUS_TEST_ASSETS");
        if (string.IsNullOrWhiteSpace(assets))
        {
            _output.WriteLine("Actual-release integration is opt-in via RHI_NEXUS_TEST_ASSETS; fixture tests run independently.");
            return;
        }
        var manifestPath = Assert.Single(Directory.GetFiles(assets, "RHI-Nexus-*-manifest.json"));
        var index = JsonSerializer.Deserialize<NrNexusPackage.Index>(File.ReadAllText(manifestPath), _json)!;
        var full = Register(Path.Combine(assets, index.Full.Name), "https://nexus.invalid/" + index.Full.Name);
        var core = Register(Path.Combine(assets, index.Core.Name), "https://nexus.invalid/" + index.Core.Name);
        var manifest = Register(manifestPath, "https://nexus.invalid/" + Path.GetFileName(manifestPath));
        var fixture = new Fixture(new(index.Version, full.Url, full, core, manifest), index.Files);
        var data = Path.Combine(_root, "actual");
        var latest = Path.Combine(TestEnvironment.DataDir, "nr-nexus-versions", index.Version);
        var resolver = Resolver(data);
        using var client = new HttpClient(_transport, disposeHandler: false);
        var service = new NrNexusService(client, new NullReporter(), null!);
        var fullGame = Directory.CreateDirectory(Path.Combine(_root, "full-game")).FullName;
        var coreGame = Directory.CreateDirectory(Path.Combine(_root, "core-game")).FullName;
        string external = Path.Combine(fullGame, "player.ini");
        string privateKeep = Path.Combine(Directory.CreateDirectory(Path.Combine(fullGame, "NR-Nexus")).FullName, "player.txt");
        File.WriteAllText(external, "other component");
        File.WriteAllText(privateKeep, "player data");
        Assert.True(RhiInstallManifest.TrySetComponent(fullGame, "OtherComponent", ["player.ini"]));

        await resolver.Stage(fixture.Release, latest);
        CheckPayload(latest, fixture);
        Traffic(manifest, full);
        service.Install(fullGame, null, latest, index.Version);
        // Simulate losing the old latest staging, while the immutable shared objects survive.
        Directory.Delete(latest, recursive: true);
        await resolver.Stage(fixture.Release, latest);
        CheckPayload(latest, fixture);
        Traffic(manifest, core);
        // Update the original Full installation from the reassembled Core stage as well as installing into an empty game.
        service.Install(fullGame, null, latest, index.Version);
        service.Install(coreGame, null, latest, index.Version);
        var previousExtras = ShaderPackService.ExtraGameFiles;
        try
        {
            ShaderPackService.ExtraGameFiles = NrNexusService.ShaderFilesFor;
            var shaders = new ShaderPackService(client, new Releases());
            shaders.SyncGameFolder(fullGame);
            shaders.SyncGameFolder(coreGame);
        }
        finally { ShaderPackService.ExtraGameFiles = previousExtras; }
        foreach (var row in index.Files)
        {
            Assert.Equal(row.Sha256.ToUpperInvariant(), Hash(Path.Combine(coreGame, row.Destination)));
            Assert.Equal(Hash(Path.Combine(fullGame, row.Destination)), Hash(Path.Combine(coreGame, row.Destination)));
        }
        Assert.Equal(NrNexusService.ReadMarker(fullGame), NrNexusService.ReadMarker(coreGame));
        foreach (var game in new[] { fullGame, coreGame })
        {
            var owned = RhiInstallManifest.GetComponentFiles(game, NrNexusService.Component);
            Assert.NotEmpty(owned);
            service.Uninstall(game);
            Assert.Empty(RhiInstallManifest.GetComponentFiles(game, NrNexusService.Component));
            foreach (var file in owned) Assert.False(File.Exists(Path.Combine(game, file)));
        }
        Assert.Equal("other component", File.ReadAllText(external));
        Assert.Equal("player data", File.ReadAllText(privateKeep));
        Assert.Contains("player.ini", RhiInstallManifest.GetComponentFiles(fullGame, "OtherComponent"));
        _output.WriteLine($"Verified {index.Files.Length} real files, full={full.Size:N0}, core={core.Size:N0}, manifest={manifest.Size:N0} bytes; Full to Core update and owned-file removal preserved external data.");
    }
}
