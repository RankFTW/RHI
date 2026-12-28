using RenoDXCommander.Services;
using Xunit;
using Result = RenoDXCommander.Services.Dlssg20_30Service.ChangeResult;

namespace RenoDXCommander.Tests;

public sealed class DlssgRecoveryTests : IDisposable
{
    private const string Old = "version.dll", Next = "winmm.dll", Ini = "dlssg_sm86.ini";
    private const string Backend = @"dlssg_sm86\backend\sm86_backend.dll";
    private const string Hash = @"dlssg_sm86\rhi_proxy.sha256";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-fg-" + Guid.NewGuid().ToString("N"));
    private string Game => Path.Combine(_root, "game");
    private string G(string rel) => Path.Combine(Game, rel);
    private string S(string rel) => Path.Combine(_root, "stage", "pkg", rel);
    private readonly Dlssg20_30Service _service;
    private readonly HttpClient _http = new(new Offline());

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
    }

    public DlssgRecoveryTests()
    {
        Directory.CreateDirectory(Game);
        var releases = InstallFolderMigrationTests.FakeStore.Create<IGitHubReleaseClient>(out var store);
        store.Handlers[nameof(IGitHubReleaseClient.GetReleaseAsync)] = _ =>
            Task.FromResult<GitHubRelease?>(new GitHubRelease("2", null, null, false, false, null, null,
                [new GitHubAsset("dlssg-release-2-x64.zip", "https://example.invalid/release.zip")]));
        _service = new(_http, InstallFolderMigrationTests.FakeStore.Create<ICrashReporter>(out _),
            releases, Path.Combine(_root, "stage"));
        foreach (var file in new[] { Old, @"alternatives\winmm.dll", Ini, Backend,
            @"dlssg_sm86\kernels\fg_kernels.dll", @"dlssg_sm86\runtime\nvngx_dlssg.dll" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(S(file))!);
            File.WriteAllText(S(file), file);
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_root, true);
    }

    private string[] Snapshot() => Directory.EnumerateFiles(Game, "*", SearchOption.AllDirectories)
        .Order().Select(f => Path.GetRelativePath(Game, f) + "=" + Convert.ToHexString(File.ReadAllBytes(f))).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UninstallWithoutStaging_RestoresOnlyProvenSlot(bool original)
    {
        if (original) File.WriteAllText(G(Old), "original");
        Assert.True(_service.Install(Game, Old));
        Directory.Delete(S(""), true);
        Assert.True(_service.Uninstall(Game, Old));
        Assert.False(File.Exists(G(Old + ".original")));
        Assert.Equal(original, File.Exists(G(Old)));
        if (original) Assert.Equal("original", File.ReadAllText(G(Old)));
        Assert.False(Directory.Exists(G("dlssg_sm86")));
    }

    [Fact]
    public void Reinstall_RestoresValidSettingsForSameFolderWithNewProxyAndDefaults()
    {
        Assert.True(_service.Install(Game, Old));
        File.WriteAllText(G(Ini), "[FrameGeneration]\r\nEngine=XeSS\r\nMaxGeneratedFrames=2\r\n[Logging]\r\nLevel=9\r\n");
        Assert.True(_service.Uninstall(Game, Old));
        Assert.Empty(Snapshot());

        File.WriteAllText(S(Ini), "[FrameGeneration]\r\nEngine=DLSS\r\n[Logging]\r\nLevel=1\r\nFrameTiming=1\r\n");
        var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        Assert.True(_service.Install(other, Next));
        Assert.Equal(File.ReadAllText(S(Ini)), File.ReadAllText(Path.Combine(other, Ini)));

        Assert.True(_service.Install(Game.ToUpperInvariant().Replace('\\', '/') + "/", Next));
        Assert.Equal("XeSS", Dlssg20_30Service.ReadIniValue(G(Ini), "FrameGeneration", "Engine"));
        Assert.Equal("2", Dlssg20_30Service.ReadIniValue(G(Ini), "FrameGeneration", "MaxGeneratedFrames"));
        Assert.Equal("1", Dlssg20_30Service.ReadIniValue(G(Ini), "Logging", "Level"));
        Assert.Equal("1", Dlssg20_30Service.ReadIniValue(G(Ini), "Logging", "FrameTiming"));
    }

    [Fact]
    public void Reinstall_PrefersGameIniAndRolledBackRemovalKeepsPriorSnapshot()
    {
        Assert.True(_service.Install(Game, Old));
        File.WriteAllText(G(Ini), "[FrameGeneration]\r\nEngine=XeSS\r\n");
        Assert.True(_service.Uninstall(Game, Old));
        File.WriteAllText(G(Ini), "[FrameGeneration]\r\nEngine=DLSS\r\n");
        Assert.True(_service.Install(Game, Old));
        Assert.Equal("DLSS", Dlssg20_30Service.ReadIniValue(G(Ini), "FrameGeneration", "Engine"));

        var tx = new InstallFileTransaction(_ => { }, "fg");
        Assert.Equal(Result.Done, _service.Apply(tx, Game, Old, null));
        tx.Rollback();
        Assert.Equal("DLSS", Dlssg20_30Service.ReadIniValue(G(Ini), "FrameGeneration", "Engine"));
        File.Delete(G(Ini));
        Assert.True(_service.Uninstall(Game, Old));
        Assert.True(_service.Install(Game, Old));
        Assert.Equal("XeSS", Dlssg20_30Service.ReadIniValue(G(Ini), "FrameGeneration", "Engine"));
    }

    [Theory]
    [InlineData("replacement")]
    [InlineData("missing sentinel")]
    [InlineData("unverified legacy")]
    public void AmbiguousRemovalOrMove_KeepsEveryFile(string scenario)
    {
        Assert.True(_service.Install(Game, Old));
        if (scenario == "missing sentinel") File.Delete(G(Old + ".original"));
        else File.WriteAllText(G(Old), "other");
        if (scenario == "unverified legacy") File.Delete(G(Hash));
        var before = Snapshot();
        var expected = scenario == "replacement" ? Result.Replaced : Result.Unverified;
        Assert.Equal(expected, _service.Remove(Game, Old));
        Assert.Equal(expected, _service.Deploy(Game, Next, Old));
        if (scenario != "missing sentinel") Assert.Null(_service.Update(Game, Old));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(Old)]
    [InlineData(Old + ".original")]
    [InlineData(Ini)]
    [InlineData(Backend)]
    public void Uninstall_LockedFile_PreservesPackageAndTracking(string file)
    {
        File.WriteAllText(G(Old), "original");
        Assert.True(_service.Install(Game, Old));
        var before = Snapshot();
        using (File.Open(G(file), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(Result.Busy, _service.Remove(Game, Old));
        Assert.Equal(before, Snapshot());
        Assert.True(_service.Uninstall(Game, Old));
        Assert.Equal("original", File.ReadAllText(G(Old)));
    }

    [Fact]
    public async Task FailedRefreshWithCachedPackage_DoesNotMoveProxy()
    {
        Assert.True(_service.Install(Game, Old));
        var before = Snapshot();
        await _service.CheckForUpdateAsync();
        Assert.True(_service.HasUpdate);
        Assert.Equal(Result.DownloadFailed, await _service.InstallSelectedAsync(Game, Next, Old));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(Next)]
    [InlineData(Next + ".original")]
    public void OccupiedDestination_LeavesBothSlotsAlone(string file)
    {
        Assert.True(_service.Install(Game, Old));
        File.WriteAllText(G(file), "other game component");
        var before = Snapshot();
        Assert.Equal(Result.Occupied, _service.Deploy(Game, Next, Old));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void TruncatedRuntime_DoesNotReplaceWorkingInstall()
    {
        Assert.True(_service.Install(Game, Old));
        File.WriteAllBytes(S(Backend), []);
        var before = Snapshot();
        Assert.Equal(Result.DownloadFailed, _service.Deploy(Game, Next, Old));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void BeforeCommit_RollbackRestoresOldProxyOriginalAndTracking()
    {
        File.WriteAllText(G(Old), "game DLL");
        Assert.True(_service.Install(Game, Old));
        var before = Snapshot();
        var tx = new InstallFileTransaction(_ => { }, "fg");
        Assert.Equal(Result.Done, _service.Apply(tx, Game, Old, Next));
        Assert.Equal("game DLL", File.ReadAllText(G(Old)));
        Assert.True(File.Exists(G(Next)));
        tx.Rollback();
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void MatchingLegacyStaging_WithSentinelAndNoHash_CanBeRemoved()
    {
        Assert.True(_service.Install(Game, Old));
        File.Delete(G(Hash));
        Assert.True(_service.Uninstall(Game, Old));
        Assert.Empty(Snapshot());
    }

    [Theory]
    [InlineData(false, "dll")]
    [InlineData(false, "ini")]
    [InlineData(false, "backend")]
    [InlineData(true, "dll")]
    [InlineData(true, "ini")]
    [InlineData(true, "backend")]
    public void FailedMove_RollsBackThenRetries(bool legacy, string failure)
    {
        Assert.True(_service.Install(Game, Old));
        string current = legacy ? "winhttp.dll" : Old;
        string target = legacy ? Old : Next;
        if (legacy)
        {
            File.Move(G(Old), G(current));
            File.Move(G(Old + ".original"), G(current + ".original"));
            File.Delete(G(Hash));
            File.Copy(S(Old), Path.Combine(_root, "stage", Old));
        }
        File.WriteAllText(G(current + ".original"), "game DLL");
        File.WriteAllText(S(Backend), "new backend");
        File.WriteAllText(S(Ini), "new defaults");
        File.WriteAllText(S(legacy ? Old : @"alternatives\winmm.dll"), "new proxy");
        var before = Snapshot();
        var locked = failure switch { "ini" => G(Ini), "backend" => G(Backend),
            _ => S(legacy ? Old : @"alternatives\winmm.dll") };
        bool Move() => legacy ? _service.Update(Game, current) == target :
            _service.Deploy(Game, target, current) == Result.Done;
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(Move());
        Assert.Equal(before, Snapshot());
        Assert.True(Move());
        Assert.Equal("game DLL", File.ReadAllText(G(current)));
        Assert.Equal("new proxy", File.ReadAllText(G(target)));
        Assert.Equal("new backend", File.ReadAllText(G(Backend)));
        Assert.True(_service.Uninstall(Game, target));
        Assert.False(File.Exists(G(target)));
    }
}
