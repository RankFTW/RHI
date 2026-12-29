using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;
using Kit = RenoDXCommander.Services.NrNexusBridgePackage;
using Nexus = RenoDXCommander.Services.NrNexusService;
using Route = RenoDXCommander.Services.LegacyGraphicsRoute;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    private const string LegacyAssets = "RHI_NEXUS_LEGACY_TEST_ASSETS";
    private const string BridgeAssets = "RHI_NEXUS_BRIDGE_TEST_ASSETS";
    private const string DgArchive = "dg/dgVoodoo2_87_8.zip";
    private const string D3D8To9 = "89/d3d8.dll";
    private const string DxvkArchive = "vk/dxvk-3.2.1.tar.gz";
    private const DxvkVariant Stable = DxvkVariant.Stable;

    public sealed class LegacyAssetsFactAttribute : FactAttribute
    {
        public LegacyAssetsFactAttribute()
        {
            var root = Environment.GetEnvironmentVariable(LegacyAssets);
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BridgeAssets)))
                Skip = $"Set {BridgeAssets} to the matching Bridge, Full, Core and index directory.";
            else if (string.IsNullOrWhiteSpace(root))
                Skip = $"Set {LegacyAssets} to the original dgVoodoo2, d3d8to9 and DXVK package directory.";
            else if (new[] { DgArchive, D3D8To9, DxvkArchive }.FirstOrDefault(f => !File.Exists(Path.Combine(root, f))) is { } missing)
                Skip = $"Missing {missing} under {LegacyAssets}.";
        }
    }

    // This non-parallel collection shares one real Full/Core cache across the
    // routes. The only game EXEs are inert test images. No installer or PE runs.
    [LegacyAssetsFact]
    public async Task ActualBridgeAndLegacyConverters()
    {
        string assets = Environment.GetEnvironmentVariable(BridgeAssets)!;
        string wrappers = Environment.GetEnvironmentVariable(LegacyAssets)!;
        string bridge = Assert.Single(Directory.GetFiles(assets, "Bridge-Nexus-v*.zip"));
        string indexPath = Assert.Single(Directory.GetFiles(assets, "RHI-Nexus-*-manifest.json"));
        var index = JsonSerializer.Deserialize<NrNexusPackage.Index>(File.ReadAllBytes(indexPath), Json)!;
        var full = Resolver.StageLocal(bridge, Path.Combine(assets, index.Full.Name), indexPath, Target);
        var core = Resolver.StageLocal(bridge, Path.Combine(assets, index.Core.Name), indexPath, Path.Combine(_root, "core"));
        Assert.Equal(full.Source, core.Source);
        Assert.Equal(full.Version, core.Version);

        var dg = new DgVoodooService(_offline);
        var dxvk = new DxvkService(_offline, new AuxInstallService(_offline, null!), null!, TestEnvironment.NewReleaseClient(_offline));
        string archive = Path.Combine(wrappers, DgArchive);
        await CheckLegacy("Glide2", "glide2x.dll", API.Glide, Route.DgVoodoo11, API.DirectX11, archive);
        await CheckLegacy("D3D7", "ddraw.dll", API.DirectDraw, Route.DgVoodoo12, API.DirectX12, archive);
        await CheckLegacy("DX8", "d3d8.dll", API.DirectX8, Route.DgVoodoo11, API.DirectX11, archive);
        await CheckLegacy("DX8to9", "d3d8.dll", API.DirectX8, Route.D3D8To9, API.DirectX9, Path.Combine(wrappers, D3D8To9));

        StageActualDxvk(Path.Combine(wrappers, DxvkArchive));
        var (exe, card) = MakeLegacyGame("DX8toVK", "d3d8.dll", API.DirectX8);
        string root = card.InstallPath;
        Assert.True(await dxvk.InstallAsync(card, Stable, 0));
        Assert.True(await dxvk.UpdateAsync(card, Stable, 0));
        Assert.Equal(API.Vulkan, card.GraphicsApi);
        var record = Assert.IsType<DxvkInstalledRecord>(dxvk.FindRecord(card.GameName, root));
        Assert.True(ControlCommands.VerifiedDx8Pair(root, record, true));
        Assert.True(File.Exists(Path.Combine(root, VulkanFootprintService.FootprintFileName)));
        Assert.Throws<InvalidOperationException>(() => DgVoodooService.PreviewLegacy(exe, API.DirectX8, Route.D3D8To9));
        var vk = Bridge.Select(root, exe, card.GraphicsApi, true, record);
        Assert.Equal(API.DirectX8, vk.Original);
        Assert.Equal(API.Vulkan, vk.Renderer);
        Assert.Null(vk.Proxy);
        Assert.Equal(2, vk.Converters.Count);
        await CheckLegacyBridge(exe, vk, full, core, async () =>
        {
            Assert.False(await dxvk.UpdateAsync(card, Stable, 0));
            Assert.NotNull(await dxvk.UninstallAsync(card));
            Assert.True(ControlCommands.VerifiedDx8Pair(root, record, true));
        });
        Assert.Null(await dxvk.UninstallAsync(card));
        Assert.Equal(API.DirectX8, card.GraphicsApi);
        Assert.Null(dxvk.FindRecord(card.GameName, root));
        Assert.False(File.Exists(Path.Combine(root, VulkanFootprintService.FootprintFileName)));
        Assert.False(File.Exists(Path.Combine(root, "dxvk.conf")));
        AssertRemoved(root, vk);

        async Task CheckLegacy(string label, string import, API api, Route route, API renderer, string path)
        {
            var (game, source) = MakeLegacyGame(label, import, api);
            string dir = source.InstallPath;
            bool force = route != Route.D3D8To9;
            var installed = await dg.InstallLegacyAsync(game, api, route, force, path);
            Assert.False(installed.Is64Bit);
            Assert.Contains(import, installed.Files, StringComparer.OrdinalIgnoreCase);
            if (api == API.DirectDraw) Assert.Contains("D3DImm.dll", installed.Files);
            if (api == API.Glide) Assert.Equal(new[] { "Glide2x.dll", "dgVoodoo.conf" }, installed.Files);
            if (force)
            {
                string config = File.ReadAllText(Path.Combine(dir, "dgVoodoo.conf"));
                Assert.Contains(renderer == API.DirectX11 ? "OutputAPI = d3d11_fl11_0" : "OutputAPI = d3d12_fl11_0", config);
                Assert.Contains("FullScreenMode = false", config);
                Assert.Contains("WindowedAttributes = borderless,fullscreensize", config);
                Assert.Contains("ScalingMode = stretched_ar", config);
                Assert.Contains("FullscreenAttributes = fake", config);
            }
            else Assert.False(File.Exists(Path.Combine(dir, "dgVoodoo.conf")));
            Assert.False(await dxvk.InstallAsync(source, Stable, 0));
            var target = Bridge.Select(dir, game, api, true, null);
            Assert.Equal(api, target.Original);
            Assert.Equal(renderer, target.Renderer);
            Assert.Equal(renderer == API.DirectX9 ? "d3d9.dll" : "dxgi.dll", target.Proxy);
            Assert.Equal(installed.Files.Length, target.Converters.Count);
            await CheckLegacyBridge(game, target, full, core, async () =>
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => dg.RemoveLegacyAsync(dir));
                await Assert.ThrowsAsync<InvalidOperationException>(() => dg.InstallLegacyAsync(game, api, route, force, path));
            });
            if (api == API.DirectX8 && route == Route.DgVoodoo11)
            {
                await dg.InstallLegacyAsync(game, api, Route.DgVoodoo12, false, path);
                Assert.Equal(API.DirectX12, Bridge.Select(dir, game, api, true, null).Renderer);
                Assert.DoesNotContain("FullscreenAttributes", File.ReadAllText(Path.Combine(dir, "dgVoodoo.conf")));
            }
            await dg.RemoveLegacyAsync(dir);
            Assert.False(DgVoodooService.HasLegacyInstall(dir));
            AssertRemoved(dir, target);
        }
    }

    private (string Exe, GameCardViewModel Card) MakeLegacyGame(string label, string import, API api)
    {
        string dir = Directory.CreateDirectory(Path.Combine(_root, label)).FullName;
        string exe = Path.Combine(dir, $"Test{label}.exe");
        File.Copy(_images.Image(Path.GetFileName(exe), [import]), exe);
        File.WriteAllText(Path.Combine(dir, "ReShade.ini"), "[PLAYER]\r\nKeep=1\r\n");
        Assert.Equal(api, GraphicsApiDetector.Detect(exe));
        return (exe, new GameCardViewModel
        {
            GameName = label, InstallPath = dir, Source = "Manual", GraphicsApi = api, Is32Bit = true,
        });
    }

    private static string FileDigest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static async Task CheckLegacyBridge(string exe, Bridge.Target target, Kit.Verified full, Kit.Verified core, Func<Task> conflict)
    {
        string dir = Path.GetDirectoryName(exe)!;
        string At(string rel) => Path.Combine(dir, rel);
        string ini = At("ReShade.ini");
        string backend = At(Bridge.Carrier + "/ReShade.ini");
        string front = At(Bridge.Frontend(32));
        var gameHash = FileDigest(exe);
        Bridge.Install(dir, target, full, null, full.Version, null, Log);
        Assert.Equal((full.Version, full.Version), Nexus.ReadMarker(dir));
        Assert.True(Bridge.IsInstalled(dir));
        Assert.False(File.Exists(At(Nexus.Addon64)));
        Assert.False(File.Exists(At(Bridge.Frontend(64))));
        Assert.Equal(full.Files[Front32].Sha256, FileDigest(front), ignoreCase: true);
        Assert.Equal(full.Files[Carrier].Sha256, FileDigest(At(Bridge.Carrier + "/nexus-carrier.exe")), ignoreCase: true);
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(dir));
        Assert.Equal(exe, profile.ExePath);
        Assert.Equal(32, profile.Bits);
        if (target.Proxy == null)
        {
            Assert.NotNull(profile.LayerDirectory);
            Assert.False(File.Exists(At("dxgi.dll")));
            Assert.Equal(full.Files["Bridge/ReShade32.json"].Sha256, FileDigest(Path.Combine(profile.LayerDirectory!, "ReShade32.json")), ignoreCase: true);
        }
        else Assert.Null(profile.LayerDirectory);
        string host = At(target.Proxy ?? Bridge.Carrier + "/Vulkan/ReShade32.dll");
        Assert.Equal(full.Files["Bridge/ReShade32.dll"].Sha256, FileDigest(host), ignoreCase: true);
        bool seeded = target.Converters.ContainsKey("dgVoodoo.conf");
        if (seeded) Assert.Equal("1", Nexus.ReadIniSection(dir)["NRFullscreenMode"]);
        var changes = new Dictionary<string, string?>
        {
            ["NRFullscreenMode"] = seeded ? "0" : "1", ["NRBridgeDpiAware"] = "1",
            ["NRPasses"] = "2", ["NRHdrRhiPeakNits"] = "800",
        };
        if (target.Renderer == API.DirectX9) changes.Add("NRBridgeUpgradeD3D9", "1");
        Assert.True(Nexus.WriteIniValues(dir, changes));
        Assert.DoesNotContain("NRPasses=", File.ReadAllText(ini));
        Assert.DoesNotContain("NRFullscreenMode=", File.ReadAllText(backend));
        await conflict();

        // Do not overwrite an altered converter, even through the Core update entry.
        string converter = At(target.Converters.Keys.First(k => k.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)));
        byte[] original = File.ReadAllBytes(converter);
        File.AppendAllText(converter, "foreign");
        string changed = FileDigest(converter);
        Assert.Throws<InvalidDataException>(() => Bridge.LaunchProfile(dir));
        Assert.Throws<InvalidDataException>(() => Bridge.Install(dir, target, core, null, null, null, Log));
        Assert.Equal(changed, FileDigest(converter));
        File.WriteAllBytes(converter, original);

        // Same-revision Full -> Core repair must restore missing files without
        // replacing the user's display choice or discarding private settings.
        File.Delete(front);
        Bridge.Install(dir, target, core, null, null, null, Log);
        Assert.Equal(core.Version, Nexus.ReadMarker(dir).Installed);
        Assert.Null(Nexus.ReadMarker(dir).Pinned);
        Assert.Equal(core.Files[Front32].Sha256, FileDigest(front), ignoreCase: true);
        var settings = Nexus.ReadIniSection(dir);
        foreach (var (key, value) in changes) Assert.Equal(value, settings[key]);
        Assert.True(Bridge.LaunchProfile(dir)!.DpiAware);
        Bridge.Uninstall(dir, Log);
        Assert.False(Bridge.HasLayout(dir));
        Assert.False(File.Exists(front));
        Assert.False(File.Exists(host));
        Assert.False(File.Exists(At(Bridge.Carrier + "/nexus-carrier.exe")));
        Assert.Contains("NRPasses=2", File.ReadAllText(backend));
        Assert.Equal(gameHash, FileDigest(exe));
        foreach (var (name, hash) in target.Converters) Assert.Equal(hash, FileDigest(At(name)), ignoreCase: true);
    }

    private static void AssertRemoved(string dir, Bridge.Target target)
    {
        foreach (var name in target.Converters.Keys) Assert.False(File.Exists(Path.Combine(dir, name)));
        Assert.Contains("Keep=1", File.ReadAllText(Path.Combine(dir, "ReShade.ini")));
        Assert.True(File.Exists(Path.Combine(dir, target.Executable)));
    }

    // Use the production stable installer without invoking 7-Zip, downloading
    // anything or touching a machine-wide Vulkan layer. Only copy known members
    // of this pinned archive into the test assembly's isolated RHI_DATA_DIR.
    private static void StageActualDxvk(string archive)
    {
        const string tag = "v3.2.1";
        const string digest = "18798917339C189A6B310F7F72A52FB85BBFFC3B2C947B7934B5D271E522405C";
        string staging = DxvkService.GetStagingDirForVariant(Stable);
        Assert.Equal(Path.Combine(TestEnvironment.DataDir, "dxvk-stable"), staging, ignoreCase: true);
        Assert.False(Path.Exists(staging));
        var expected = DxvkService.GetExpectedStagedFiles(Stable).ToDictionary(
            f => "dxvk-3.2.1/" + Path.GetRelativePath(staging, f).Replace('\\', '/'), StringComparer.Ordinal);
        using var source = File.OpenRead(archive);
        Assert.Equal(digest, Convert.ToHexString(SHA256.HashData(source)));
        source.Position = 0;
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        while (tar.GetNextEntry() is { } entry)
        {
            if (!expected.Remove(entry.Name, out var path)) continue;
            Assert.Equal(TarEntryType.RegularFile, entry.EntryType);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            entry.DataStream!.CopyTo(file);
        }
        Assert.Empty(expected);
        File.WriteAllText(DxvkService.GetVersionFileForVariant(Stable), tag);
        DxvkService.WriteDx8Receipt(staging, Stable, tag);
        Assert.True(DxvkService.IsStagingReadyForVariant(Stable));
    }
}
