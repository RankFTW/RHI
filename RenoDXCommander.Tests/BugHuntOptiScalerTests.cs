using System.IO.Compression;
using System.Net;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// OptiScaler installs, renames and uninstalls that fail or replace another build: the game's own files, ReShade and
/// the game's OptiScaler settings stay as they were.
/// </summary>
public sealed class BugHuntOptiScalerTests : IDisposable
{
    // Two staged "nightly builds" in the test run's own data folder (TestEnvironment)
    private const string OldBuild = "19990101";
    private const string NewBuild = "19990102";
    private const string MissingBuild = "19981231";

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class NoReleases : IGitHubReleaseClient
    {
        public bool IsRateLimited => false;
        public Task<GitHubRelease?> GetReleaseAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult<GitHubRelease?>(null);
        public Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(string apiUrl, bool forceRefresh = false)
            => Task.FromResult<IReadOnlyList<GitHubRelease>?>(new List<GitHubRelease>());
        public Task<string?> GetJsonAsync(string apiUrl, bool forceRefresh = false) => Task.FromResult<string?>(null);
        public void Invalidate(string apiUrl) { }
    }

    private readonly string _game = Path.Combine(Path.GetTempPath(), "rhi-bhos-" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "BugHunt OptiScaler " + Guid.NewGuid().ToString("N");
    private readonly AuxInstallService _aux;
    private readonly OptiScalerService _svc;
    private readonly GameCardViewModel _card;

    public BugHuntOptiScalerTests()
    {
        Directory.CreateDirectory(_game);
        var http = new HttpClient(new Offline());
        _aux = new AuxInstallService(http, null!);
        _svc = new OptiScalerService(http, _aux, new DllOverrideService(_aux), new NoReleases(),
            new Lazy<IDxvkService>(() => throw new InvalidOperationException("no DXVK in this test")),
            new Lazy<IDlssStreamlineService>(() => throw new InvalidOperationException("no DLSS in this test")));
        _card = new GameCardViewModel { GameName = _name, Source = "Steam", InstallPath = _game, GraphicsApi = GraphicsApiType.DirectX12 };
    }

    public void Dispose()
    {
        foreach (var record in _aux.LoadAll().Where(r => r.GameName == _name)) _aux.RemoveRecord(record);
        foreach (var dir in new[] { _game, BuildDir(OldBuild), BuildDir(NewBuild), BuildDir(MissingBuild) })
            if (Directory.Exists(dir))
            {
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(dir, recursive: true);
            }
    }

    private static string BuildDir(string build) => RhiPaths.Combine("optiscaler-nightly", build);

    private static void Stage(string build, params string[] extraFiles)
    {
        Directory.CreateDirectory(BuildDir(build));
        foreach (var f in extraFiles.Append("OptiScaler.dll")) File.WriteAllText(Path.Combine(BuildDir(build), f), $"{build} {f}");
    }

    private string At(string file) => Path.Combine(_game, file);
    private void Put(string file, string text) => File.WriteAllText(At(file), text);
    private string Text(string file) => File.ReadAllText(At(file));

    private AuxInstalledRecord? OsRecord => _aux.FindRecord(_name, _game, OptiScalerService.AddonType);

    /// <summary>An OptiScaler install as RHI leaves it: DLL, ini, one companion that replaced the game's own.</summary>
    private void PutInstalled(string dllName)
    {
        Put(dllName, "opti");
        Put(dllName + ".original", "game's " + dllName);
        Put("OptiScaler.ini", "[Menu]");
        Put("libxess.dll", "opti xess");
        Put("libxess.dll.original", "game xess");
        RhiInstallManifest.Write(_game, new RhiInstallManifest
        {
            Component = OptiScalerService.AddonType, InstalledAs = dllName, Version = "1",
            Files = [dllName, "libxess.dll", "OptiScaler.ini"],
        });
        SaveRecord(OptiScalerService.AddonType, dllName);
        _card.OsStatus = GameStatus.Installed;
        _card.OsInstalledFile = dllName;
    }

    private void SaveRecord(string type, string installedAs) => _aux.SaveAuxRecord(new AuxInstalledRecord
    {
        GameName = _name, InstallPath = _game, Store = "Steam", AddonType = type, InstalledAs = installedAs, InstalledAt = DateTime.UtcNow,
    });

    private Task<AuxInstalledRecord?> InstallAsync(string build) => _svc.InstallAsync(_card, variant: "Nightly", nightlyBuildHint: build);

    // ── Uninstall ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Update_LockedProxy_FailsThenRetryCommits()
    {
        Stage(NewBuild, "libxess.dll");
        PutInstalled("dxgi.dll");
        _card.OsStatus = GameStatus.UpdateAvailable;
        using (File.Open(At("dxgi.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(await _svc.UpdateAsync(_card, variantHint: "Nightly", nightlyBuildHint: NewBuild));
        Assert.Equal(GameStatus.UpdateAvailable, _card.OsStatus);
        Assert.Equal("opti", Text("dxgi.dll"));
        Assert.Equal("1", RhiInstallManifest.Read(_game)!.Version);

        Assert.True(await _svc.UpdateAsync(_card, variantHint: "Nightly", nightlyBuildHint: NewBuild));
        Assert.Equal(NewBuild + " OptiScaler.dll", Text("dxgi.dll"));
        Assert.Equal(NewBuild, RhiInstallManifest.Read(_game)!.Version);
        Assert.Equal(GameStatus.Installed, _card.OsStatus);
    }

    [Fact]
    public async Task Update_AbortedBuild_ReportsFailure()
    {
        PutInstalled("dxgi.dll");
        var result = _svc.UpdateAsync(_card, variantHint: "Custom:missing-" + Guid.NewGuid().ToString("N"));
        Assert.False(await result);
        Assert.Equal("opti", Text("dxgi.dll"));
    }

    [Fact]
    public void Uninstall_DllInUse_ReportsFailure_ChangesNothing()
    {
        PutInstalled("dxgi.dll");
        using (new FileStream(At("dxgi.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(_svc.Uninstall(_card));

        Assert.Equal("opti", Text("dxgi.dll"));
        Assert.Equal("opti xess", Text("libxess.dll"));
        Assert.True(File.Exists(At("OptiScaler.ini")));
        Assert.True(_card.IsOsInstalled);
        Assert.NotNull(OsRecord);
        Assert.Equal("dxgi.dll", RhiInstallManifest.Read(_game)!.InstalledAs);

        Assert.True(_svc.Uninstall(_card)); // game closed
        Assert.Equal("game's dxgi.dll", Text("dxgi.dll"));
        Assert.Equal("game xess", Text("libxess.dll"));
        Assert.Null(OsRecord);
    }

    [Fact]
    public void Uninstall_CompanionInUse_FinishesTheRest_RetryKeepsRestoredFiles()
    {
        PutInstalled("dxgi.dll");
        using (new FileStream(At("libxess.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(_svc.Uninstall(_card, out var leftBehind));
            Assert.Equal(new[] { "libxess.dll" }, leftBehind);
        }

        Assert.Equal("game's dxgi.dll", Text("dxgi.dll"));
        Assert.False(File.Exists(At("OptiScaler.ini")));
        Assert.Null(OsRecord);
        Assert.False(_card.IsOsInstalled);
        Assert.Equal("game xess", Text("libxess.dll.original"));
        Assert.Equal(new[] { "libxess.dll" }, RhiInstallManifest.Read(_game)!.Files);

        Assert.True(_svc.Uninstall(_card));
        Assert.Equal("game's dxgi.dll", Text("dxgi.dll"));
        Assert.Equal("game xess", Text("libxess.dll"));
        Assert.False(File.Exists(At("libxess.dll.original")));
    }

    [Fact]
    public void Uninstall_ReadOnlyIni_RemovesEverything()
    {
        PutInstalled("dxgi.dll");
        File.SetAttributes(At("OptiScaler.ini"), FileAttributes.ReadOnly);

        Assert.True(_svc.Uninstall(_card));
        Assert.False(File.Exists(At("OptiScaler.ini")));
        Assert.Equal("game xess", Text("libxess.dll"));
        Assert.Null(OsRecord);
    }

    [Fact]
    public void Uninstall_ListedFileWithoutMarker_IsTheGamesOwn_AndStays()
    {
        PutInstalled("dxgi.dll");
        // Luma's uninstall (2.9.7.1, or with OptiScaler's DLL gone) already put the game's libxess.dll back
        File.Delete(At("libxess.dll"));
        File.Move(At("libxess.dll.original"), At("libxess.dll"));
        Put("fakenvapi.dll", "opti");
        Put("fakenvapi.dll.original", "");
        RhiInstallManifest.Write(_game, new RhiInstallManifest
        {
            Component = OptiScalerService.AddonType, InstalledAs = "dxgi.dll", Version = "1",
            Files = ["dxgi.dll", "libxess.dll", "fakenvapi.dll", "OptiScaler.ini"],
        });
        Assert.Equal(new[] { "libxess.dll" }, OptiScalerService.UnmarkedFiles(_game, new[] { "libxess.dll", "fakenvapi.dll", "gone.dll" }));
        Assert.Empty(OptiScalerService.UnmarkedFiles(_game, new[] { "libxess.dll" })); // no markers at all: an old install

        Assert.True(_svc.Uninstall(_card));
        Assert.Equal("game xess", Text("libxess.dll"));
        Assert.False(File.Exists(At("fakenvapi.dll")));
        Assert.Equal("game's dxgi.dll", Text("dxgi.dll"));
    }

    // ── With Luma in the same game (both ship libxess.dll) ──────────────────

    [Fact]
    public void FilesListedIn_EmptyOnceTheDllWasDeletedByHand()
    {
        PutInstalled("dxgi.dll");
        Assert.Contains("libxess.dll", OptiScalerService.FilesListedIn(_game));
        File.Delete(At("dxgi.dll"));
        Assert.Empty(OptiScalerService.FilesListedIn(_game));
    }

    private async Task<(LumaService Service, LumaInstalledRecord Record)> InstallLumaAsync(string text = "luma's xess")
    {
        var zipPath = Path.Combine(Path.GetTempPath(), $"rhi-bhos-{Guid.NewGuid():N}.zip");
        try
        {
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("libxess.dll").Open()))
                writer.Write(text);
            var http = new HttpClient(new Offline());
            var luma = new LumaService(http, InstallFolderMigrationTests.FakeStore.Create<IAuxFileService>(out _), new NoReleases());
            return (luma, await luma.InstallFromArchiveAsync(zipPath, _game, is32Bit: false, gameName: _name));
        }
        finally { File.Delete(zipPath); }
    }

    [Fact]
    public void LumaInstalledByAnOlderRhi_IsToldByItsDownload()
    {
        var zipPath = At("luma_download.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("Luma-Game/libxess.dll").Open()))
            writer.Write("luma's xess");
        var dll = At("libxess.dll");
        Put("libxess.dll", "luma's xess");
        var originalStamp = File.GetLastWriteTimeUtc(dll);
        var originalSize = new FileInfo(dll).Length;
        Assert.True(LumaService.ArchiveHasCopyOf(zipPath, dll));
        Put("libxess.dll", "games's xess"); // the game's own (another size), then same size but other content
        Assert.False(LumaService.ArchiveHasCopyOf(zipPath, dll));
        Put("libxess.dll", "game's xess");
        File.SetLastWriteTimeUtc(dll, originalStamp);
        Assert.Equal(originalStamp, File.GetLastWriteTimeUtc(dll));
        Assert.Equal(originalSize, new FileInfo(dll).Length);
        Assert.False(LumaService.ArchiveHasCopyOf(zipPath, dll));
        Put("notazip.zip", "x");
        Assert.False(LumaService.ArchiveHasCopyOf(At("notazip.zip"), At("libxess.dll")));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public async Task WithLuma_AnyOrder_TheGameEndsUpAsItWas(bool gameHasFile, bool lumaFirst, bool lumaRemovedFirst)
    {
        Stage(NewBuild, "libxess.dll");
        if (gameHasFile) Put("libxess.dll", "the game's own xess");

        if (!lumaFirst) Assert.NotNull(await InstallAsync(NewBuild));
        var (luma, record) = await InstallLumaAsync();
        if (lumaFirst) Assert.NotNull(await InstallAsync(NewBuild));

        if (lumaRemovedFirst) luma.Uninstall(record);
        else Assert.True(_svc.Uninstall(_card));
        Assert.True(File.Exists(At("libxess.dll"))); // the other one still needs it

        if (lumaRemovedFirst) Assert.True(_svc.Uninstall(_card));
        else
        {
            (luma, record) = await InstallLumaAsync("luma's newer xess"); // an update in between
            Assert.Equal("luma's newer xess", Text("libxess.dll"));
            luma.Uninstall(record);
        }

        Assert.Equal(gameHasFile, File.Exists(At("libxess.dll")));
        if (gameHasFile) Assert.Equal("the game's own xess", Text("libxess.dll"));
        Assert.False(File.Exists(At("libxess.dll.original")));
    }

    // ── Install ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Install_PinnedNightlyNotAvailable_StopsBeforeReShadeIsRenamed()
    {
        Stage(NewBuild);
        Put("dxgi.dll", "reshade");
        SaveRecord(AuxInstallService.TypeReShade, "dxgi.dll");

        Assert.Null(await InstallAsync(MissingBuild));
        Assert.Equal("reshade", Text("dxgi.dll"));
        Assert.False(File.Exists(At(OptiScalerService.ReShadeCoexistName)));
        Assert.Null(OsRecord);
        Assert.False(Directory.Exists(BuildDir(MissingBuild)));
    }

    [Fact]
    public async Task Install_OlderPinnedNightly_RecordsThatVersion()
    {
        Stage(OldBuild);
        Stage(NewBuild);

        Assert.NotNull(await InstallAsync(OldBuild));
        Assert.Equal(OldBuild + " OptiScaler.dll", Text("dxgi.dll"));
        Assert.Equal(OldBuild, RhiInstallManifest.Read(_game)!.Version);
        Assert.Equal(OldBuild, _card.OsInstalledVersion);
    }

    [Fact]
    public async Task Install_CopyFails_ReShadeAndGameFilesAsBefore()
    {
        Stage(NewBuild, "libxess.dll", "zz_locked.dll");
        Put("dxgi.dll", "reshade");
        Put("libxess.dll", "game xess");
        Put("zz_locked.dll", "game's own");
        SaveRecord(AuxInstallService.TypeReShade, "dxgi.dll");
        _card.RsInstalledFile = "dxgi.dll";

        using (new FileStream(At("zz_locked.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Null(await InstallAsync(NewBuild));

        Assert.Equal("reshade", Text("dxgi.dll"));
        Assert.Equal("game xess", Text("libxess.dll"));
        Assert.Equal("game's own", Text("zz_locked.dll"));
        Assert.Empty(Directory.GetFiles(_game, "*.original"));
        Assert.False(File.Exists(At(OptiScalerService.ReShadeCoexistName)));
        Assert.False(File.Exists(At("OptiScaler.ini")));
        Assert.Equal("dxgi.dll", _aux.FindRecord(_name, _game, AuxInstallService.TypeReShade)!.InstalledAs);
        Assert.Equal("dxgi.dll", _card.RsInstalledFile);
        Assert.Null(OsRecord);
    }

    [Fact]
    public async Task Install_OverOtherDllName_KeepsThatName()
    {
        Stage(NewBuild);
        PutInstalled("winmm.dll");

        Assert.NotNull(await InstallAsync(NewBuild));
        Assert.Equal(NewBuild + " OptiScaler.dll", Text("winmm.dll"));
        Assert.False(File.Exists(At("dxgi.dll")));
        Assert.Equal("winmm.dll", OsRecord!.InstalledAs);
        // The build has no libxess.dll any more: the game's own is back
        Assert.Equal("game xess", Text("libxess.dll"));
        Assert.False(File.Exists(At("libxess.dll.original")));
    }

    [Fact]
    public async Task Install_VulkanGame_ReplacesTheOldName()
    {
        Stage(NewBuild);
        PutInstalled("dxgi.dll");
        _card.GraphicsApi = GraphicsApiType.Vulkan;

        Assert.NotNull(await InstallAsync(NewBuild));
        Assert.Equal(NewBuild + " OptiScaler.dll", Text("winmm.dll"));
        Assert.Equal("game's dxgi.dll", Text("dxgi.dll"));
        Assert.Equal("winmm.dll", OsRecord!.InstalledAs);
    }

    [Fact]
    public async Task Install_VulkanGame_OldDllInUse_ChangesNothing()
    {
        Stage(NewBuild);
        PutInstalled("dxgi.dll");
        _card.GraphicsApi = GraphicsApiType.Vulkan;

        using (new FileStream(At("dxgi.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Null(await InstallAsync(NewBuild));
        Assert.Equal("opti", Text("dxgi.dll"));
        Assert.False(File.Exists(At("winmm.dll")));
        Assert.Equal("dxgi.dll", OsRecord!.InstalledAs);
    }

    [Fact]
    public void KeepsInstalledDllName_OnlyWhenNothingAsksForAnother()
    {
        Assert.True(OptiScalerService.KeepsInstalledDllName("Game", "winmm.dll", false, GraphicsApiType.DirectX12));
        Assert.False(OptiScalerService.KeepsInstalledDllName("Game", "winmm.dll", true, GraphicsApiType.DirectX12));
        Assert.False(OptiScalerService.KeepsInstalledDllName("Game", "dxgi.dll", false, GraphicsApiType.Vulkan));
        Assert.False(OptiScalerService.KeepsInstalledDllName("Cyberpunk 2077", "winmm.dll", false, GraphicsApiType.DirectX12));
    }

    [Fact]
    public void DeployFile_OverOwnCopy_IsNeverSavedAsTheOriginal()
    {
        Put("new.src", "new");
        Put("fakenvapi.dll", "old opti");
        var deployed = new List<OptiScalerService.DeployedFile>();
        OptiScalerService.DeployFile(At("new.src"), At("fakenvapi.dll"), deployed, existingIsOwn: true);
        Assert.Equal("new", Text("fakenvapi.dll"));
        Assert.Equal(0, new FileInfo(At("fakenvapi.dll.original")).Length);

        OptiScalerService.UndoDeployedFiles(deployed); // a reinstall that fails leaves OptiScaler in place
        Assert.True(File.Exists(At("fakenvapi.dll")));
    }

    // ── Rename ──────────────────────────────────────────────────────────────

    [Fact]
    public void Rename_BacksUpTheFileThere_AndRestoresTheOldName()
    {
        Put("dxgi.dll", "opti");
        Put("dxgi.dll.original", "special k");
        Put("version.dll", "game's version");

        Assert.True(OptiScalerService.RenameDeployedDll(At("dxgi.dll"), At("version.dll")));
        Assert.Equal("opti", Text("version.dll"));
        Assert.Equal("game's version", Text("version.dll.original"));
        Assert.Equal("special k", Text("dxgi.dll"));
        Assert.False(File.Exists(At("dxgi.dll.original")));
    }

    [Fact]
    public void Rename_BackupSlotTaken_ChangesNothing()
    {
        Put("dxgi.dll", "opti");
        Put("version.dll", "asi loader");
        Put("version.dll.original", "game's version");

        Assert.False(OptiScalerService.RenameDeployedDll(At("dxgi.dll"), At("version.dll")));
        Assert.Equal("opti", Text("dxgi.dll"));
        Assert.Equal("asi loader", Text("version.dll"));
    }

    [Fact]
    public void Rename_DllLocked_PutsTheOtherFileBack()
    {
        Put("dxgi.dll", "opti");
        Put("version.dll", "game's version");
        using (new FileStream(At("dxgi.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => OptiScalerService.RenameDeployedDll(At("dxgi.dll"), At("version.dll")));

        Assert.Equal("opti", Text("dxgi.dll"));
        Assert.Equal("game's version", Text("version.dll"));
        Assert.False(File.Exists(At("version.dll.original")));
    }

    // ── Files a new build no longer has ─────────────────────────────────────

    [Fact]
    public void DroppedFiles_OnlyBackedUpOnesOfOptiScaler()
    {
        PutInstalled("dxgi.dll");
        Put("amd.dll", "opti amd");
        Put("amd.dll.original", "");
        Put("nobackup.dll", "unknown");
        Put("shared.dll", "shared");
        Put("shared.dll.original", "game shared");
        var previous = new RhiInstallManifest
        {
            Component = OptiScalerService.AddonType, InstalledAs = "dxgi.dll",
            Files = ["dxgi.dll", "libxess.dll", "amd.dll", "nobackup.dll", "shared.dll", @"..\outside.dll", "OptiScaler.ini"],
        };
        previous.SharedFiles["shared.dll"] = ["OptiScaler", "ShortFuse"];

        Assert.Empty(OptiScalerService.RemoveDroppedFiles(_game, previous, ["dxgi.dll", "OptiScaler.ini"]));
        Assert.Equal("game xess", Text("libxess.dll"));
        Assert.False(File.Exists(At("amd.dll")));
        Assert.False(File.Exists(At("amd.dll.original")));
        Assert.True(File.Exists(At("nobackup.dll")));
        Assert.Equal("shared", Text("shared.dll"));
        Assert.Equal("opti", Text("dxgi.dll"));
        Assert.True(File.Exists(At("OptiScaler.ini")));
    }

    [Fact]
    public void DroppedFiles_InUse_AreKeptForTheNextUninstall()
    {
        PutInstalled("dxgi.dll");
        using (new FileStream(At("libxess.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(new[] { "libxess.dll" }, OptiScalerService.RemoveDroppedFiles(_game, RhiInstallManifest.Read(_game), ["dxgi.dll"]));
        Assert.Equal("game xess", Text("libxess.dll.original"));
    }

    // ── Update All exclusion ────────────────────────────────────────────────

    [Fact]
    public void RemovingAPin_EndsItsExclusion_ButNotTheUsersOwn()
    {
        var pins = new Dictionary<string, string>();
        var excluded = new HashSet<string> { "Game|Steam" }; // the user turned Update All off
        MainViewModel.ApplyOsPin(pins, excluded, "Game|Steam", "Game", null);
        Assert.Contains("Game|Steam", excluded);

        excluded.Clear();
        MainViewModel.ApplyOsPin(pins, excluded, "Game|Steam", "Game", OldBuild);
        Assert.Equal(OldBuild, pins["Game|Steam"]);
        Assert.Contains("Game|Steam", excluded);
        MainViewModel.ApplyOsPin(pins, excluded, "Game|Steam", "Game", null);
        Assert.Empty(pins);
        Assert.Empty(excluded);
    }
}
