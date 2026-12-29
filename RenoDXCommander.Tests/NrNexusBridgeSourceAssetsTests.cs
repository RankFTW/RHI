using System.Diagnostics;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;
using Hosts = RenoDXCommander.Services.NrNexusBridgeHosts;
using Kit = RenoDXCommander.Services.NrNexusBridgePackage;
using Launch = RenoDXCommander.Services.NrNexusBridgeLaunch;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    // Only the two read-only selectors see the real game. Return layout and bitness,
    // never a player directory or a target that can be passed to Install.
    private static (int Bits, GraphicsApiDetector.SourceRenderer Dx9, GraphicsApiDetector.SourceRenderer Vulkan)
        ReadSourceLayout(string exe)
    {
        Assert.True(Path.IsPathFullyQualified(exe) && File.Exists(exe));
        string root = Path.GetDirectoryName(exe)!;
        var dx9 = Assert.IsType<GraphicsApiDetector.SourceRenderer>(GraphicsApiDetector.SourceRoute(exe, API.DirectX9));
        var vk = Assert.IsType<GraphicsApiDetector.SourceRenderer>(GraphicsApiDetector.SourceRoute(exe, API.Vulkan));
        Assert.Equal("bin/d3d9.dll", dx9.Proxy);
        Assert.True(vk.BuiltInDxvk);
        Bridge.Target native;
        try { native = Bridge.Select(root, exe, API.DirectX9, true, null); }
        catch (InvalidDataException x86)
        {
            try { native = Bridge.Select(root, exe, API.DirectX9, false, null); }
            catch (InvalidDataException x64) { throw new AggregateException(x86, x64); }
        }
        var vulkan = Bridge.Select(root, exe, API.Vulkan, native.Bits == 32, null);
        Assert.Equal((dx9.Module, dx9.Proxy, dx9.BuiltInDxvk), (native.SourceModule, native.Proxy, native.BuiltInDxvk));
        Assert.Equal((vk.Module, vk.Proxy, vk.BuiltInDxvk), (vulkan.SourceModule, vulkan.Proxy, vulkan.BuiltInDxvk));
        Assert.Empty(native.Converters);
        Assert.Empty(vulkan.Converters);
        return (native.Bits, dx9, vk);
    }

    // Reuse ActualBridgeAndFullCoreAssets' two verified stages. All writes,
    // including the optional official host cache, stay in the test sandbox.
    private void CheckSourceAssets(Kit.Verified full, Kit.Verified core)
    {
        var actual = Environment.GetEnvironmentVariable("RHI_NEXUS_SOURCE_TEST_EXE");
        var setup = Environment.GetEnvironmentVariable("RHI_NEXUS_OFFICIAL_SETUP");
        if (full.Schema == 1)
        {
            Assert.True(string.IsNullOrWhiteSpace(actual), "The Source early-loader test requires a schema 2 kit.");
            output.WriteLine("Schema 1 kit. Source early-loader verification skipped.");
            return;
        }
        Assert.Equal(2, full.Schema);
        Assert.Equal(full.Schema, core.Schema);
        var layout = !string.IsNullOrWhiteSpace(actual) ? ReadSourceLayout(actual) :
            (Bits: 32, Dx9: new GraphicsApiDetector.SourceRenderer("bin/shaderapidx9.dll", "bin/d3d9.dll", false),
                Vulkan: new GraphicsApiDetector.SourceRenderer("bin/shaderapivk.dll", null, true));
        int bits = layout.Bits;
        AddSourceRenderer(x64: bits == 64);
        var dx9 = SourceDx9Target(bits, nested: true);
        string exe = FileInGame(dx9.Executable);
        var vk = Bridge.Select(GameRoot, exe, API.Vulkan, bits == 32, null);
        Assert.Equal(layout.Dx9, GraphicsApiDetector.SourceRoute(exe, API.DirectX9));
        Assert.Equal(layout.Vulkan, GraphicsApiDetector.SourceRoute(exe, API.Vulkan));
        var modules = new[] { exe, FileInGame("bin/shaderapidx9.dll"), FileInGame("bin/shaderapivk.dll"),
            FileInGame("bin/dxvk_d3d9.dll") }.ToDictionary(file => file, FileDigest);
        string ini = FileInGame("ReShade.ini");
        File.WriteAllText(ini, "[ADDON]\nAddonPath=.\\extras\nLoadFromDllMain=keep.dll\n[RenoDX.DLSS5]\nNRFullscreenMode=1\n");
        string bin = FileInGame("bin");
        string early = $"nexus-wgl{bits}.dll";
        string loader = FileInGame("extras/" + early);
        var staged = new List<string>();
        try
        {
            foreach (var game in new[] { dx9, vk })
            {
                bool vulkan = game.Renderer == API.Vulkan;
                string host = vulkan ? Path.Combine(GameRoot, Bridge.Carrier, "Vulkan", $"ReShade{bits}.dll")
                                     : Path.Combine(bin, "d3d9.dll");
                Bridge.Install(GameRoot, game, full, null, full.Version, null, Log);
                Assert.Equal(staged.Count == 0 ? ("bundled", "bundled") : ("official", "official"), Bridge.HostStatus(bin));
                if (!vulkan && !string.IsNullOrWhiteSpace(setup))
                {
                    // Test the host transition on a real Core update without executing the setup.
                    Assert.True(RecordRename.SamePath(AuxInstallService.RsStagingDir, Path.Combine(TestEnvironment.DataDir, "reshade")));
                    Directory.CreateDirectory(AuxInstallService.RsStagingDir);
                    foreach (int arch in new[] { bits, 64 }.Distinct())
                    {
                        var file = Assert.IsType<Kit.FileEntry>(Hosts.FromSetup(setup, arch));
                        string path = arch == 32 ? AuxInstallService.RsStagedPath32 : AuxInstallService.RsStagedPath64;
                        using var cache = File.Open(path, FileMode.CreateNew, FileAccess.Write);
                        staged.Add(path);
                        cache.Write(Assert.IsType<byte[]>(file.Embedded));
                    }
                }

                File.Delete(loader);
                Bridge.Install(bin, Bridge.InstalledTarget(bin), core, null, null, null, Log);
                Assert.Equal(staged.Count == 0 ? ("bundled", "bundled") : ("official", "official"), Bridge.HostStatus(bin));
                Assert.Equal(core.Files["Bridge/" + early].Sha256, FileDigest(loader), ignoreCase: true);
                var bound = Bridge.InstalledTarget(bin);
                Assert.Equal(bits, bound.Bits);
                Assert.Equal(!vulkan, bound.SourceD3D9Early);
                Assert.Equal(vulkan, bound.BuiltInDxvk);
                Assert.Equal(early, bound.Early);
                Assert.Equal(core.Files["Bridge/" + Bridge.Frontend(bits)].Sha256, FileDigest(FileInGame(bound.Front)), ignoreCase: true);
                Assert.False(File.Exists(FileInGame("d3d9.dll")));
                Assert.Equal(!vulkan, File.Exists(FileInGame("bin/d3d9.dll")));
                Assert.Equal(!vulkan, File.ReadAllLines(ini).Contains("BasePath=.."));
                Assert.Contains("LoadFromDllMain=keep.dll," + early, File.ReadAllLines(ini));
                Assert.Throws<IOException>(() => Bridge.Install(bin, vulkan ? dx9 : vk, core, null, null, null, Log));
                var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(bin));
                Assert.True(profile.SourceRenderer);
                Assert.Equal(exe, profile.ExePath);
                Assert.Equal(vulkan, profile.BuiltInDxvk);
                if (vulkan)
                {
                    var start = new ProcessStartInfo(exe, "-novid -vulkan");
                    start.Environment.Clear();
                    Assert.Equal(host, Launch.Apply(start, profile, false, []));
                    Assert.Equal("-novid -vulkan", start.Arguments);
                    Assert.Equal(profile.LayerDirectory, start.Environment["VK_ADD_IMPLICIT_LAYER_PATH"]);
                    Assert.Equal(profile.WsiDirectory, start.Environment["VK_ADD_LAYER_PATH"]);
                    Assert.Equal(Launch.WsiName, start.Environment["VK_LOADER_LAYERS_ENABLE"]);
                }
                else Assert.Null(profile.LayerDirectory);

                Bridge.Uninstall(bin, Log);
                Assert.False(Bridge.HasLayout(GameRoot));
                Assert.False(File.Exists(host));
                Assert.False(File.Exists(loader));
                Assert.False(File.Exists(FileInGame(bound.Front)));
                Assert.DoesNotContain("BasePath=", File.ReadAllText(ini));
                Assert.Contains("LoadFromDllMain=keep.dll", File.ReadAllLines(ini));
                Assert.Contains("NRFullscreenMode=1", File.ReadAllLines(ini));
                foreach (var (file, hash) in modules) Assert.Equal(hash, FileDigest(file));
            }
            output.WriteLine($"Source x{bits} DX9 and built-in Vulkan. Real layout checked: {!string.IsNullOrWhiteSpace(actual)}. Official cache checked: {staged.Count != 0}.");
        }
        finally { foreach (var path in staged) File.Delete(path); }
    }
}
