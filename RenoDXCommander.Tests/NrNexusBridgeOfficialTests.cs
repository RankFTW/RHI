using System.Text;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;
using Hosts = RenoDXCommander.Services.NrNexusBridgeHosts;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    // The pin is part of the kit. No official binaries are required for the
    // synthetic package, launch-plan, conflict or recovery tests.
    private const string LockText = """
        {
          "schema": "nr-nexus-reshade-official/1",
          "edition": "full-addon",
          "version": "6.9.1",
          "setup": {
            "url": "https://reshade.me/downloads/ReShade_Setup_6.9.1_Addon.exe",
            "sha256": "BBC176D567B1C4F68B91F1362FB24F3F607104A494F431D99427C2D819551F5A",
            "bytes": 4426008,
            "zipOffset": 156160
          },
          "files": {
            "ReShade32.dll": {
              "sha256": "7010EA5137DC50973E03D355D201D02562A3CE07B9B09FA2A495203EB4F426A8",
              "bytes": 4495360,
              "fileVersion": "6.9.1.2250"
            },
            "ReShade32.json": {
              "sha256": "DBFDBADB8C64B398B2F8BF30469841AB8C35E10C9DA40BA69B966559D5FA15F6",
              "bytes": 526
            },
            "ReShade64.dll": {
              "sha256": "DF86E94E6ED75C8CC19866A33064CA6467E6122F8BCDB595F8D234241540852B",
              "bytes": 5757440,
              "fileVersion": "6.9.1.2251"
            },
            "ReShade64.json": {
              "sha256": "AA21713718843E531DA396E2BFC80772C9CB3C369D6C30B836BE6B0AE812D503",
              "bytes": 526
            }
          }
        }
        """;

    private void AddCompanions(Dictionary<string, byte[]> kit, string? fault, string version = Version)
    {
        kit[NrNexusBridgePackage.OfficialLock] = Encoding.UTF8.GetBytes(LockText.ReplaceLineEndings("\n") + "\n");
        foreach (int bits in new[] { 32, 64 })
        {
            bool x86 = bits == 32;
            string arch = x86 ? "x86" : "x64";
            string wgl = $"nexus-wgl{bits}.dll";
            kit["Bridge/" + wgl] = Pe(wgl, x86, productVersion: version, exports: ["NexusWglControlV1", "NexusWglDelegateV1", "wglSwapBuffers"]);
            kit[$"Bridge/DX10/{arch}/nexus-dx10.dll"] = Pe("nexus-dx10.dll", x86,
                productVersion: version, exports: ["CreateDXGIFactory", "CreateDXGIFactory1", "DXGID3D10CreateDevice"]);
            var wsi = $"nexus-vulkan-wsi{bits}";
            string prefix = $"Bridge/VulkanWSI/{arch}/{wsi}";
            kit[prefix + ".dll"] = Pe(wsi + ".dll", x86,
                productVersion: version, exports: ["vkNegotiateLoaderLayerInterfaceVersion", "NRNexusVulkanWsiV1"]);
            kit[prefix + ".json"] = Encode(new { file_format_version = "1.2.1", layer = new { name = NrNexusBridgeLaunch.WsiName,
                type = "GLOBAL", library_arch = bits.ToString(), library_path = fault == "wsi-path" ? @"..\wrong.dll" : @".\" + wsi + ".dll" } });
        }
        if (fault == "wrong-lock") kit[NrNexusBridgePackage.OfficialLock][3] ^= 1;
        if (fault == "missing-companion") kit.Remove("Bridge/nexus-wgl32.dll");
        if (fault == "wgl-bitness") kit["Bridge/nexus-wgl64.dll"] = kit["Bridge/nexus-wgl32.dll"];
        if (fault == "dx10-exports") kit["Bridge/DX10/x64/nexus-dx10.dll"] = Pe("nexus-dx10.dll", productVersion: version, exports: ["Other"]);
    }

    private NrNexusBridgePackage.Verified StandaloneKit()
    {
        var assets = Make(schema2: true);
        var kit = Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target);
        Assert.Equal(2, kit.Schema);
        return kit;
    }

    [Theory]
    [InlineData("mixed-schema")]
    [InlineData("mixed-host")]
    [InlineData("wrong-lock")]
    [InlineData("missing-companion")]
    [InlineData("dx10-exports")]
    [InlineData("wgl-bitness")]
    [InlineData("wsi-path")]
    public void RejectMixedOrDamagedStandalonePackages(string issue)
    {
        var assets = Make(issue, schema2: true);
        Assert.Throws<InvalidDataException>(() => Resolver.StageLocal(assets.Bridge, assets.Full, assets.Index, Target));
        Assert.False(Directory.Exists(Target));
    }

    [Theory]
    [InlineData(API.OpenGL, 32)]
    [InlineData(API.OpenGL, 64)]
    [InlineData(API.DirectX10, 32)]
    [InlineData(API.DirectX10, 64)]
    [InlineData(API.DirectX9, 32)]
    [InlineData(API.Vulkan, 32)]
    [InlineData(API.Vulkan, 64)]
    public void StandaloneComponentsFollowTheRendererAndLeavePlayerSettings(API api, int bits)
    {
        var exe = AddGame("Game.exe", bits == 64);
        var ini = FileInGame("ReShade.ini");
        File.WriteAllText(ini, "[ADDON]\nAddonPath=.\\mods\\Local\nDisabledAddons=Unrelated\nLoadFromDllMain=keep.dll\n[GENERAL]\nPresetPath=.\\Custom.ini\n");
        var game = Bridge.Select(GameRoot, exe, api, bits == 32, null);
        var kit = StandaloneKit();
        Bridge.Install(GameRoot, game, kit, null, Version, null, Log);
        Bridge.Install(GameRoot, game, kit, null, Version, null, Log);
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(GameRoot));
        Assert.Equal(api == API.Vulkan, profile.WsiDirectory != null);
        Assert.True(File.Exists(FileInGame($"mods/Local/{Bridge.Frontend(bits)}")));
        Assert.False(File.Exists(FileInGame(Bridge.Frontend(bits))));
        Assert.Equal(api == API.DirectX10, File.Exists(FileInGame("nexus-dx10.dll")));
        Assert.Equal(api == API.OpenGL, File.Exists(FileInGame($"mods/Local/nexus-wgl{bits}.dll")));
        Assert.False(File.Exists(FileInGame(Bridge.Carrier + "/nexus-dx10.dll")));
        string text = File.ReadAllText(ini);
        if (api == API.OpenGL)
        {
            Assert.Contains($"LoadFromDllMain=keep.dll,nexus-wgl{bits}.dll", text);
            Assert.Contains($@"ProxyLibrary=mods\Local\nexus-wgl{bits}.dll", text);
        }
        if (api == API.DirectX10) Assert.Contains("ProxyLibrary=nexus-dx10.dll", text);
        Assert.Equal(api is API.DirectX10 or API.OpenGL, text.Contains("EnableProxyLibrary=1"));
        Assert.Equal("bundled", ControlCommands.GraphicsStatus(GameRoot, null, bits == 32)["bridge"]!["gameHost"]!.GetValue<string>());
        Bridge.Uninstall(GameRoot, Log);
        string after = File.ReadAllText(ini);
        Assert.Contains("LoadFromDllMain=keep.dll", after);
        Assert.Contains("DisabledAddons=Unrelated", after);
        Assert.Contains(@"AddonPath=.\mods\Local", after);
        Assert.Contains(@"PresetPath=.\Custom.ini", after);
        Assert.DoesNotContain("ProxyLibrary=", after);
        Assert.DoesNotContain("nexus-wgl", after);
        Assert.False(Bridge.HasLayout(GameRoot));
    }

    [Theory]
    [InlineData("[ADDON]\nAddonPath=../external")]
    [InlineData("[ADDON]\nAddonPath=NR-Nexus-Carrier")]
    [InlineData("[ADDON]\nAddonPath=C:\\Shared")]
    [InlineData("[ADDON]\nAddonPath=mods\nAddonPath=another")]
    [InlineData("[ADDON]\nLoadFromDllMain=keep.dll,")]
    [InlineData("[ADDON]\nLoadFromDllMain=other.dll,nexus-wgl32.dll")]
    [InlineData("[ADDON]\nDisabledAddons=Other,NR Nexus Bridge")]
    [InlineData("[PROXY]\nEnableProxyLibrary=0\n[PROXY]\nProxyLibrary=player.dll")]
    [InlineData("[PROXY]\nEnableProxyLibrary=1\nProxyLibrary=player.dll")]
    public void RefuseUnsafePathsAndExistingProxySettings(string content)
    {
        var exe = AddGame("Game.exe");
        var file = FileInGame("ReShade.ini");
        File.WriteAllText(file, content);
        var game = Bridge.Select(GameRoot, exe, API.OpenGL, true, null);
        var kit = StandaloneKit();
        var error = Record.Exception(() => Bridge.Install(GameRoot, game, kit, null, Version, null, Log));
        Assert.True(error is IOException or InvalidDataException, error?.ToString());
        Assert.Equal(content, File.ReadAllText(file));
        Assert.False(Bridge.HasLayout(GameRoot));
        Assert.False(File.Exists(FileInGame("opengl32.dll")));
    }

    [Theory]
    [InlineData("[GENERAL]\nPresetPath=.\\MyPreset.ini")]
    [InlineData("[ADDON]\nLoadFromDllMain=one,,two.dll,three.dll\n[PROXY]\nEnableProxyLibrary=0\nProxyLibrary=\n")]
    [InlineData("[ADDON]\r\nAddonPath=.\\Mods (2)\\插件\r\nLoadFromDllMain=\r\n[PROXY]\r\nEnableProxyLibrary=\r\n")]
    public void ExistingUtf8ConfigRoundTripsAcrossStandaloneInstall(string original)
    {
        var exe = AddGame("Game.exe");
        var ini = FileInGame("ReShade.ini");
        File.WriteAllText(ini, original, new UTF8Encoding(true));
        var bytes = File.ReadAllBytes(ini);
        var game = Bridge.Select(GameRoot, exe, API.OpenGL, true, null);
        Bridge.Install(GameRoot, game, StandaloneKit(), null, Version, null, Log);
        Assert.NotNull(Bridge.LaunchProfile(GameRoot));
        Bridge.Uninstall(GameRoot, Log);
        Assert.Equal(bytes, File.ReadAllBytes(ini));
    }

    [Fact]
    public void RefuseShadowCarrierInAnAddonSubdirectory()
    {
        var exe = AddGame("Game.exe");
        var ini = FileInGame("ReShade.ini");
        File.WriteAllText(ini, "[ADDON]\nAddonPath=mods");
        var shadow = Directory.CreateDirectory(FileInGame("mods/" + Bridge.Carrier));
        var game = Bridge.Select(GameRoot, exe, API.DirectX10, true, null);
        var kit = StandaloneKit();
        Assert.Throws<IOException>(() => Bridge.Install(GameRoot, game, kit, null, Version, null, Log));
        Assert.False(Bridge.HasLayout(GameRoot));
        Assert.True(shadow.Exists);
    }

    [Fact]
    public void UpgradeIntegratedHostOnceAndKeepTheUsersList()
    {
        using var older = new NrNexusBridgePackageTests(output);
        var integrated = older.Staged();
        var kit = StandaloneKit();
        var exe = AddGame("Game.exe");
        var ini = FileInGame("ReShade.ini");
        const string existing = "[ADDON]\nLoadFromDllMain=first.dll\n";
        File.WriteAllText(ini, existing);
        var game = Bridge.Select(GameRoot, exe, API.OpenGL, true, null);
        Bridge.Install(GameRoot, game, integrated, null, Version, null, Log);
        Assert.False(File.Exists(FileInGame("nexus-wgl32.dll")));
        Bridge.Install(GameRoot, game, kit, null, Version, null, Log);
        Assert.NotNull(Bridge.LaunchProfile(GameRoot));
        Assert.Contains("LoadFromDllMain=first.dll,nexus-wgl32.dll", File.ReadAllText(ini));
        Assert.Throws<InvalidOperationException>(() => Bridge.Install(GameRoot, game, integrated, null, Version, null, Log));
        Assert.NotNull(Bridge.LaunchProfile(GameRoot));
        Bridge.Uninstall(GameRoot, Log);
        Assert.Equal(existing, File.ReadAllText(ini));
    }

    [Fact]
    public void DxvkUsesEarlyLoadAndWsiWithoutClaimingTheProxyOrWrapper()
    {
        using var pair = new DxvkDx8PipelineTests.Pair();
        var exe = Path.Combine(pair.Root, "Game.exe");
        var ini = Path.Combine(pair.Root, "ReShade.ini");
        const string existing = "[ADDON]\nAddonPath=plugins\nLoadFromDllMain=mine.dll\n[PROXY]\nEnableProxyLibrary=1\nProxyLibrary=original.dll";
        File.WriteAllText(ini, existing);
        var config = File.ReadAllBytes(pair.Conf);
        var target = Bridge.Select(pair.Root, exe, API.DirectX8, true, pair.Record);
        Bridge.Install(pair.Root, target, StandaloneKit(), null, Version, null, Log);
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(pair.Root));
        Assert.NotNull(profile.LayerDirectory);
        Assert.NotNull(profile.WsiDirectory);
        Assert.Contains("LoadFromDllMain=mine.dll,nexus-wgl32.dll", File.ReadAllText(ini));
        Assert.Contains("ProxyLibrary=original.dll", File.ReadAllText(ini));
        var early = Path.Combine(pair.Root, "plugins/nexus-wgl32.dll");
        Assert.True(File.Exists(early));
        Bridge.Uninstall(pair.Root, Log);
        Assert.False(File.Exists(early));
        Assert.False(File.Exists(Path.Combine(profile.WsiDirectory, "nexus-vulkan-wsi32.dll")));
        Assert.Equal(existing, File.ReadAllText(ini));
        Assert.Equal(config, File.ReadAllBytes(pair.Conf));
        Assert.NotNull(DxvkService.DetectDx8Pair(pair.Root, pair.Record));
    }

    [Fact]
    public void OnlyRemoveOurOwnEarlyLoadEntryAndLeaveAReplacedProxy()
    {
        var exe = AddGame("Game.exe");
        var ini = FileInGame("ReShade.ini");
        File.WriteAllText(ini, "[ADDON]\nLoadFromDllMain=first.dll\n");
        var game = Bridge.Select(GameRoot, exe, API.OpenGL, true, null);
        Bridge.Install(GameRoot, game, StandaloneKit(), null, Version, null, Log);
        File.WriteAllText(ini, File.ReadAllText(ini)
            .Replace("ProxyLibrary=nexus-wgl32.dll", "ProxyLibrary=other.dll")
            .Replace("first.dll,nexus-wgl32.dll", "first.dll,nexus-wgl32.dll,last.dll"));
        Assert.Throws<InvalidDataException>(() => Bridge.LaunchProfile(GameRoot));
        Bridge.Uninstall(GameRoot, Log);
        var final = File.ReadAllText(ini);
        Assert.Contains("ProxyLibrary=other.dll", final);
        Assert.Contains("EnableProxyLibrary=1", final);
        Assert.Contains("LoadFromDllMain=first.dll,last.dll", final);
        Assert.DoesNotContain("nexus-wgl", final);
    }

    public sealed class OfficialSetupFactAttribute : FactAttribute
    {
        public OfficialSetupFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RHI_NEXUS_OFFICIAL_SETUP")))
                Skip = "Set RHI_NEXUS_OFFICIAL_SETUP to the matching official full add-on setup to test borrowed and cached DLLs.";
        }
    }

    [OfficialSetupFact]
    public void ExactOfficialCacheAndBorrowedProxyHaveDifferentOwners()
    {
        var setup = Environment.GetEnvironmentVariable("RHI_NEXUS_OFFICIAL_SETUP")!;
        var kit = StandaloneKit();
        Assert.True(RecordRename.SamePath(AuxInstallService.RsStagingDir, Path.Combine(TestEnvironment.DataDir, "reshade")));
        Directory.CreateDirectory(AuxInstallService.RsStagingDir);
        foreach (int bits in new[] { 32, 64 })
        {
            var dll = Assert.IsType<NrNexusBridgePackage.FileEntry>(Hosts.FromSetup(setup, bits));
            Assert.NotNull(Hosts.FromSetup(setup, bits, json: true));
            string temp = bits == 32 ? AuxInstallService.RsStagedPath32 : AuxInstallService.RsStagedPath64;
            Assert.False(Path.Exists(temp));
            File.WriteAllBytes(temp, dll.Embedded!);
        }
        try
        {
            foreach (int bits in new[] { 32, 64 })
            {
                var exe = AddGame("game" + bits + ".exe", bits == 64);
                var game = Bridge.Select(GameRoot, exe, API.DirectX10, bits == 32, null);
                string proxy = FileInGame("dxgi.dll");
                var original = Assert.IsType<NrNexusBridgePackage.FileEntry>(Hosts.Cached(bits));
                File.WriteAllBytes(proxy, File.ReadAllBytes(original.FullPath));
                var before = File.GetLastWriteTimeUtc(proxy);
                Assert.True(RhiInstallManifest.TrySetComponent(GameRoot, "ReShade", ["dxgi.dll"]));
                Bridge.Install(GameRoot, game, kit, null, Version, null, Log);
                Assert.Equal(("existing-official", "official"), Bridge.HostStatus(GameRoot));
                Assert.Equal(before, File.GetLastWriteTimeUtc(proxy));
                Assert.DoesNotContain("dxgi.dll", RhiInstallManifest.GetComponentFiles(GameRoot, NrNexusService.Component));
                Bridge.Install(GameRoot, game, kit, null, Version, null, Log);
                Assert.NotNull(Bridge.LaunchProfile(GameRoot));
                var altered = File.ReadAllBytes(proxy);
                altered[^1] ^= 1;
                File.WriteAllBytes(proxy, altered);
                Assert.Throws<InvalidDataException>(() => Bridge.LaunchProfile(GameRoot));
                Assert.Equal(("unavailable", "official"), Bridge.HostStatus(GameRoot));
                Assert.True(Bridge.IsInstalled(GameRoot));
                Bridge.Uninstall(GameRoot, Log);
                Assert.Equal(altered, File.ReadAllBytes(proxy));
                Assert.Contains("dxgi.dll", RhiInstallManifest.GetComponentFiles(GameRoot, "ReShade"));
                Assert.Throws<IOException>(() => Bridge.Install(GameRoot, game, kit, null, Version, null, Log));
                File.Delete(proxy);
                RhiInstallManifest.Update(GameRoot, m => { m!.Components.Remove("ReShade"); return m; }, "test");
                Bridge.Install(GameRoot, game, kit, null, Version, null, Log);
                Assert.Equal(("official", "official"), Bridge.HostStatus(GameRoot));
                Bridge.Uninstall(GameRoot, Log);
                Assert.False(File.Exists(proxy));
            }
        }
        finally
        {
            File.Delete(AuxInstallService.RsStagedPath32);
            File.Delete(AuxInstallService.RsStagedPath64);
        }
    }
}
