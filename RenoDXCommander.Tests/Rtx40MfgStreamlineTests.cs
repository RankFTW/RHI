using System.IO.Compression;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Universal MFG Unlocker 1.8.0: the RTXMFG-Streamline files for games without DLSS, and the RTX Hair setting in the
/// mod's new MFG-Unlocker folder. Real files in a temp folder.
/// </summary>
public class Rtx40MfgStreamlineTests : IDisposable
{
    private sealed class NullReporter : ICrashReporter
    {
        public void Log(string message) { }
        public void WriteCrashReport(string source, Exception? ex, bool isTerminating = false, string? note = null) { }
        public bool VerboseLogging { get; set; }
    }

    private const string InZip = "Only for games without DLSS/RTXMFG-Streamline/";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-umfgsl-" + Guid.NewGuid().ToString("N"));
    private readonly string _staging;
    private readonly string _game;
    private readonly Rtx40MfgService _svc;

    public Rtx40MfgStreamlineTests()
    {
        _staging = Path.Combine(_root, "rtx40mfg");
        _game    = Path.Combine(_root, "game");
        Directory.CreateDirectory(Path.Combine(_staging, "xess"));
        Directory.CreateDirectory(Path.Combine(_game, "OptiScaler"));
        File.WriteAllBytes(Path.Combine(_staging, Rtx40MfgService.StagedDllName), new byte[] { (byte)'M', (byte)'Z', 1 });
        File.WriteAllText(Path.Combine(_staging, "staging_format.txt"), "3");
        File.WriteAllBytes(Path.Combine(_staging, "xess", "libxess_fg.dll"), new byte[] { 7 });
        File.WriteAllBytes(Path.Combine(_staging, "xess", "libxell.dll"), new byte[] { 8 });
        _svc = NewService();
        _svc.FitsGamesWithoutDlssProvider = _ => true;
    }

    private Rtx40MfgService NewService() =>
        new(new HttpClient(), new NullReporter(), TestEnvironment.NewReleaseClient(), _staging);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* temp folder; ignore */ }
    }

    private string G(params string[] parts) => Path.Combine(new[] { _game }.Concat(parts).ToArray());
    private string Sl(string file) => G(Rtx40MfgService.StreamlineFolderName, file);

    private static byte[] Dll(byte fill) => new byte[] { (byte)'M', (byte)'Z' }.Concat(Enumerable.Repeat(fill, 2000)).ToArray();

    private static ZipArchive Zip(params (string Name, byte[] Data)[] files)
    {
        var ms = new MemoryStream();
        using (var w = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in files)
                using (var s = w.CreateEntry(name).Open()) s.Write(data);
        ms.Position = 0;
        return new ZipArchive(ms, ZipArchiveMode.Read);
    }

    private async Task StageAsync(byte fill = 5)
    {
        using var zip = Zip(("MFGUnlocker.dll", Dll(1)), (InZip + "sl.interposer.dll", Dll(fill)),
            (InZip + "LICENSE-Streamline.txt", new byte[] { 1 }), (InZip + "Streamline-3rd-party-licenses.md", new byte[] { 2 }));
        await _svc.StageStreamlineFilesAsync(zip);
    }

    // ── Staging ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Staging_TakesEveryFileOfTheFolder_AndNothingElse()
    {
        await StageAsync();
        Assert.True(_svc.IsStreamlineStagingReady);
        Assert.Equal(new[] { "LICENSE-Streamline.txt", "sl.interposer.dll", "Streamline-3rd-party-licenses.md" },
            Directory.GetFiles(Path.Combine(_staging, "streamline")).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Staging_ReleaseWithoutTheFolder_OrWithABrokenFile_KeepsWhatIsStaged()
    {
        await StageAsync(5);
        using (var old = Zip(("MFGUnlocker.dll", Dll(1)))) await _svc.StageStreamlineFilesAsync(old);
        using (var bad = Zip((InZip + "sl.interposer.dll", new byte[] { 1, 2 }))) await _svc.StageStreamlineFilesAsync(bad);
        Assert.Equal(Dll(5), File.ReadAllBytes(Path.Combine(_staging, "streamline", "sl.interposer.dll")));
        Assert.False(Directory.Exists(Path.Combine(_staging, "streamline.new")));
    }

    [Theory]
    [InlineData("2", false)]
    [InlineData("3", true)]
    public void StagingFromBeforeThisVersion_IsDownloadedAgain_ButStaysUsable(string format, bool keepsVersion)
    {
        File.WriteAllText(Path.Combine(_staging, "version.txt"), "v1.8.0");
        File.WriteAllText(Path.Combine(_staging, "staging_format.txt"), format);
        var svc = NewService();
        Assert.Equal(keepsVersion ? "v1.8.0" : null, svc.StagedVersion);
        Assert.True(svc.IsStagingReady);
    }

    // ── Which games ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false, false, GraphicsApiType.DirectX11, null, true)]
    [InlineData(false, false, GraphicsApiType.DirectX12, null, true)]
    [InlineData(false, false, GraphicsApiType.Vulkan,    null, true)]  // 1.8.1: Vulkan without DLSS
    [InlineData(true,  false, GraphicsApiType.DirectX11, null, false)] // 32-bit
    [InlineData(true,  true,  GraphicsApiType.Vulkan,    null, false)] // 32-bit Vulkan
    [InlineData(false, true,  GraphicsApiType.DirectX12, null, true)]  // runs Vulkan (1.8.1+)
    [InlineData(false, false, GraphicsApiType.DirectX9,  null, false)]
    [InlineData(false, false, GraphicsApiType.Unknown,   null, false)]
    [InlineData(false, false, GraphicsApiType.DirectX11, "DirectX9", false)] // the user's override wins
    [InlineData(false, false, GraphicsApiType.Unknown,   "DirectX12", true)]
    [InlineData(false, false, GraphicsApiType.Unknown,   "Vulkan", true)]
    public void SceneFeedApi_Is64BitDx11Dx12AndVulkan(bool is32, bool vulkan, GraphicsApiType api, string? over, bool expected) =>
        Assert.Equal(expected, MainViewModel.UmfgSceneFeedApi(is32, vulkan, over == null ? null : new[] { over }, api, Array.Empty<GraphicsApiType>()));

    [Fact]
    public void Card_AnyRtxOrUnknown_ButNotOtherCards()
    {
        Assert.True(Rtx40MfgService.StreamlineCardWanted(null, false));
        Assert.True(Rtx40MfgService.StreamlineCardWanted(Array.Empty<NvidiaGpu>(), true));
        Assert.False(Rtx40MfgService.StreamlineCardWanted(Array.Empty<NvidiaGpu>(), false)); // AMD / Intel
        Assert.False(Rtx40MfgService.StreamlineCardWanted(new[] { new NvidiaGpu("GTX 1080", GpuFamily.NotRtx) }, false));
        foreach (var f in new[] { GpuFamily.Rtx20, GpuFamily.Rtx30, GpuFamily.Rtx40, GpuFamily.Rtx50, GpuFamily.Newer })
            Assert.True(Rtx40MfgService.StreamlineCardWanted(new[] { new NvidiaGpu("RTX", f) }, false));
    }

    [Fact]
    public void Scan_IgnoresTheModsOwnFolder()
    {
        Assert.True(DlssStreamlineService.IsModOwnedFolder(G(Rtx40MfgService.StreamlineFolderName)));
        Assert.True(DlssStreamlineService.IsInModOwnedFolder(Sl("sl.interposer.dll")));
    }

    // ── Install, update, uninstall ───────────────────────────────────────────

    [Fact]
    public async Task Install_AddsTheFolder_UninstallRemovesIt()
    {
        await StageAsync();
        Assert.True(_svc.Install(_game, "winmm.dll"));
        // The PC running the tests may have no RTX card: RHI then leaves the folder out
        Assert.Equal(Rtx40MfgService.HasRtxCard, Rtx40MfgService.HasStreamlineFiles(_game));

        Assert.True(_svc.DeployStreamlineFiles(_game, recreateRemoved: true));
        Assert.True(File.Exists(Sl("LICENSE-Streamline.txt")));
        Assert.True(_svc.Uninstall(_game, "winmm.dll"));
        Assert.False(Directory.Exists(G(Rtx40MfgService.StreamlineFolderName)));
    }

    [Fact]
    public async Task GameWithDlssFrameGeneration_AndOptiScalerPlugin_GetNoFolder()
    {
        await StageAsync();
        _svc.FitsGamesWithoutDlssProvider = _ => false;
        Assert.True(_svc.Install(_game, "winmm.dll"));
        Assert.False(Rtx40MfgService.HasStreamlineFiles(_game));

        _svc.FitsGamesWithoutDlssProvider = _ => true;
        Directory.CreateDirectory(G("OptiScaler", "plugins"));
        Assert.True(_svc.Install(_game, Rtx40MfgService.PluginRelPath));
        Assert.False(_svc.WantsStreamlineFiles(_game, Rtx40MfgService.PluginRelPath));
        Assert.False(Rtx40MfgService.HasStreamlineFiles(_game));
    }

    [Fact]
    public async Task MoveIntoOptiScaler_RemovesTheFolder()
    {
        await StageAsync();
        Assert.True(_svc.Install(_game, "winmm.dll"));
        Assert.True(_svc.DeployStreamlineFiles(_game, recreateRemoved: true));
        Assert.Equal(Rtx40MfgService.PluginRelPath, _svc.MoveToOptiScalerPlugin(_game, "winmm.dll"));
        Assert.False(Directory.Exists(G(Rtx40MfgService.StreamlineFolderName)));
    }

    private string Cached(string file, byte fill)
    {
        var p = Path.Combine(_root, "cache", fill.ToString(), file);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, Dll(fill));
        return p;
    }

    [Fact]
    public async Task DlssFiles_AreAdded_Refreshed_AndRemovedWithTheMod()
    {
        await StageAsync();
        // A game from before RHI added them: only the mod's own files
        _svc.DeployStreamlineFiles(_game, recreateRemoved: false);
        Assert.Equal(Rtx40MfgService.StreamlineDlssFiles, Rtx40MfgService.MissingStreamlineFiles(_game));

        byte v = 10;
        _svc.DlssFilesProvider = () => Task.FromResult<IReadOnlyList<string>>(
            new[] { Cached("nvngx_dlss.dll", v), Cached("nvngx_dlssg.dll", v) });
        await _svc.EnsureStreamlineDlssFilesAsync();
        _svc.DeployStreamlineFiles(_game, recreateRemoved: false);
        Assert.Empty(Rtx40MfgService.MissingStreamlineFiles(_game));

        v = 11;
        await _svc.EnsureStreamlineDlssFilesAsync();
        _svc.DeployStreamlineFiles(_game, recreateRemoved: false);
        Assert.Equal(Dll(11), File.ReadAllBytes(Sl("nvngx_dlss.dll")));

        // Offline: what's there stays
        _svc.DlssFilesProvider = () => throw new HttpRequestException("offline");
        await _svc.EnsureStreamlineDlssFilesAsync();
        _svc.DeployStreamlineFiles(_game, recreateRemoved: false);
        Assert.Empty(Rtx40MfgService.MissingStreamlineFiles(_game));
        Assert.Empty(Directory.GetFiles(G(Rtx40MfgService.StreamlineFolderName), "*.rhi-new"));

        _svc.RemoveStreamlineFiles(_game);
        Assert.False(Directory.Exists(G(Rtx40MfgService.StreamlineFolderName)));
    }

    [Fact]
    public async Task DlssFiles_AreNotFetched_ForGamesThatDontNeedThem()
    {
        _svc.FitsGamesWithoutDlssProvider = _ => false;
        bool asked = false;
        _svc.DlssFilesProvider = () => { asked = true; return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>()); };
        await _svc.PrepareStreamlineFilesAsync(_game, "winmm.dll");
        Assert.False(asked);
    }

    [Fact]
    public async Task UsersOwnFile_IsNeverReplacedOrDeleted()
    {
        await StageAsync();
        Directory.CreateDirectory(G(Rtx40MfgService.StreamlineFolderName));
        File.WriteAllBytes(Sl("sl.interposer.dll"), Dll(99));
        Assert.True(_svc.DeployStreamlineFiles(_game, recreateRemoved: true));
        Assert.Equal(Dll(99), File.ReadAllBytes(Sl("sl.interposer.dll")));
        _svc.RemoveStreamlineFiles(_game);
        Assert.Equal(new[] { Sl("sl.interposer.dll") }, Directory.GetFiles(G(Rtx40MfgService.StreamlineFolderName)));
    }

    [Fact]
    public async Task Update_RefreshesRhisCopy_ButNotAReplacedOrRemovedOne()
    {
        await StageAsync(5);
        _svc.DeployStreamlineFiles(_game, recreateRemoved: false);
        await StageAsync(6);
        _svc.DeployStreamlineFiles(_game, recreateRemoved: false);
        Assert.Equal(Dll(6), File.ReadAllBytes(Sl("sl.interposer.dll")));

        File.Delete(Sl("sl.interposer.dll"));
        _svc.DeployStreamlineFiles(_game, recreateRemoved: false);
        Assert.False(File.Exists(Sl("sl.interposer.dll")));
        _svc.DeployStreamlineFiles(_game, recreateRemoved: true);
        Assert.True(File.Exists(Sl("sl.interposer.dll")));

        File.WriteAllBytes(Sl("sl.interposer.dll"), Dll(42));
        _svc.DeployStreamlineFiles(_game, recreateRemoved: false);
        _svc.RemoveStreamlineFiles(_game);
        Assert.Equal(Dll(42), File.ReadAllBytes(Sl("sl.interposer.dll")));
    }

    [Fact]
    public void Marker_WithAPathOutsideTheFolder_DeletesNothingThere()
    {
        var outside = G("keep.txt");
        File.WriteAllText(outside, "x");
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(outside)));
        Directory.CreateDirectory(G(Rtx40MfgService.StreamlineFolderName));
        File.WriteAllText(Sl("rhi_installed.txt"), "..\\keep.txt|" + hash);
        _svc.RemoveStreamlineFiles(_game);
        Assert.True(File.Exists(outside));
    }

    // ── RTX Hair setting in MFG-Unlocker ─────────────────────────────────────

    private string FolderIni => G(Rtx40MfgService.SettingsFolderName, Rtx40MfgService.RtxHairIniName);
    private string ExeIni => G(Rtx40MfgService.RtxHairIniName);

    [Fact]
    public void RtxHair_WritesToTheModsFolderOnceItExists()
    {
        Directory.CreateDirectory(G(Rtx40MfgService.SettingsFolderName));
        Assert.True(Rtx40MfgService.SetRtxHairOn(_game, false));
        Assert.Equal(new[] { "[RtxHair]", "Universal=0" }, File.ReadAllLines(FolderIni));
        Assert.False(File.Exists(ExeIni));
        Assert.False(Rtx40MfgService.IsRtxHairOn(_game));
        Assert.True(Rtx40MfgService.SetRtxHairOn(_game, true));
        Assert.True(Rtx40MfgService.IsRtxHairOn(_game));
    }

    [Fact]
    public void RtxHair_OldFileBesideTheExe_WinsUntilTheSettingIsChanged()
    {
        Directory.CreateDirectory(G(Rtx40MfgService.SettingsFolderName));
        File.WriteAllLines(FolderIni, new[] { "[RtxHair]", "Universal=1" });
        File.WriteAllLines(ExeIni, new[] { "[RtxHair]", "Universal=0", "DumpSpirv=1" });
        Assert.False(Rtx40MfgService.IsRtxHairOn(_game)); // the mod copies the old file's keys over at its next launch

        Assert.True(Rtx40MfgService.SetRtxHairOn(_game, true));
        Assert.True(Rtx40MfgService.IsRtxHairOn(_game));
        Assert.Equal(new[] { "[RtxHair]", "DumpSpirv=1" }, File.ReadAllLines(ExeIni));
    }

    [Fact]
    public void RtxHair_OldFileWithoutTheKey_LeavesTheFoldersValue()
    {
        Directory.CreateDirectory(G(Rtx40MfgService.SettingsFolderName));
        File.WriteAllLines(FolderIni, new[] { "[RtxHair]", "Universal=0" });
        File.WriteAllLines(ExeIni, new[] { "[RtxHair]", "DumpSpirv=1" });
        Assert.False(Rtx40MfgService.IsRtxHairOn(_game));
    }
}
