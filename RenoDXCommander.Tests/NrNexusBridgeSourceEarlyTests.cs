using System.Text.Json.Nodes;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    private Bridge.Target SourceDx9Target(int bits, bool nested)
    {
        var exe = AddGame("RenamedClient.exe", bits == 64);
        var folder = nested ? Directory.CreateDirectory(FileInGame("bin")).FullName : GameRoot;
        File.WriteAllBytes(Path.Combine(folder, "shaderapidx9.dll"), Pe("shaderapidx9.dll", x86: bits == 32, import: "d3d9.dll"));
        return Bridge.Select(GameRoot, exe, GraphicsApiType.DirectX9, bits == 32, null);
    }

    [Theory]
    [InlineData(32, true, "1")]
    [InlineData(32, false, "0")]
    [InlineData(64, true, "0")]
    [InlineData(64, false, "1")]
    public void SourceDx9LoadsBeforeAddonInitAndKeepsOtherAddons(int bits, bool nested, string mode)
    {
        var target = SourceDx9Target(bits, nested);
        var ini = FileInGame("ReShade.ini");
        var original = (nested ? "[INSTALL]\nBasePath=..\n" : "") +
            "[ADDON]\nAddonPath=plugins\nLoadFromDllMain=one,,two.dll,keep.dll\n" +
            "[PROXY]\nEnableProxyLibrary=1\nProxyLibrary=player.dll\n[RenoDX.DLSS5]\nNRFullscreenMode=" + mode + "\n";
        File.WriteAllText(ini, original);
        var kit = StandaloneKit();
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);
        var bound = Bridge.InstalledTarget(GameRoot);
        Assert.True(bound.SourceD3D9Early);
        var early = $"nexus-wgl{bits}.dll";
        Assert.Equal(early, bound.Early);
        Assert.Null(bound.ProxyLibrary);
        Assert.True(File.Exists(FileInGame("plugins/" + early)));
        Assert.False(File.Exists(FileInGame("plugins/nexus-wgl" + (96 - bits) + ".dll")));
        Assert.False(File.Exists(FileInGame(Bridge.Carrier + "/" + early)));
        var installed = original.Replace("keep.dll", "keep.dll," + early);
        Assert.Equal(installed, File.ReadAllText(ini));
        Bridge.Install(GameRoot, bound, kit, null, Version, null, Log);
        Assert.Equal(installed, File.ReadAllText(ini));
        Assert.NotNull(Bridge.LaunchProfile(GameRoot));
        var next = mode == "0" ? "1" : "0";
        Bridge.WriteConfig(GameRoot, new Dictionary<string, string?> { ["NRFullscreenMode"] = next }, Log);
        Assert.NotNull(Bridge.LaunchProfile(GameRoot));
        var changed = File.ReadAllText(ini).Replace(early, early + ",later.dll");
        File.WriteAllText(ini, changed);
        Bridge.Uninstall(GameRoot, Log);
        Assert.Equal(original.Replace("keep.dll", "keep.dll,later.dll").Replace("NRFullscreenMode=" + mode,
            "NRFullscreenMode=" + next), File.ReadAllText(ini));
        Assert.False(File.Exists(FileInGame("plugins/" + early)));
        Assert.True(File.Exists(FileInGame(target.SourceModule!)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OldSchemaTwoSourceReceiptCanBeRemovedOrUpgraded(bool upgrade)
    {
        var target = SourceDx9Target(32, nested: true);
        var ini = FileInGame("ReShade.ini");
        const string original = "[INSTALL]\nBasePath=..\n[ADDON]\nAddonPath=plugins\nLoadFromDllMain=keep.dll\n";
        File.WriteAllText(ini, original);
        var kit = StandaloneKit();
        Bridge.Install(GameRoot, target, kit, null, Version, null, Log);

        // Recreate a schema 2 receipt written before Source DX9 used an early loader.
        const string dll = "plugins/nexus-wgl32.dll";
        var receipt = FileInGame(Bridge.Carrier + "/rhi-bridge-install.json");
        var state = JsonNode.Parse(File.ReadAllText(receipt))!;
        Assert.True(state["Game"]!.AsObject().Remove("SourceD3D9Early"));
        Assert.True(state["Files"]!.AsObject().Remove(dll));
        state["Edits"] = null;
        File.WriteAllText(receipt, state.ToJsonString());
        File.Delete(FileInGame(dll));
        File.WriteAllText(ini, original);
        var files = RhiInstallManifest.GetComponentFiles(GameRoot, NrNexusService.Component);
        Assert.True(RhiInstallManifest.TrySetComponent(GameRoot, NrNexusService.Component,
            files.Where(f => f.Replace('\\', '/') != dll)));
        Assert.Null(Bridge.InstalledTarget(GameRoot).Early);
        Assert.NotNull(Bridge.LaunchProfile(GameRoot));
        if (upgrade)
        {
            Bridge.Install(GameRoot, Bridge.InstalledTarget(GameRoot), kit, null, Version, null, Log);
            Assert.True(File.Exists(FileInGame(dll)));
            Assert.Equal("nexus-wgl32.dll", Bridge.InstalledTarget(GameRoot).Early);
            Assert.NotNull(Bridge.LaunchProfile(GameRoot));
        }
        Bridge.Uninstall(GameRoot, Log);
        Assert.False(File.Exists(FileInGame(dll)));
        Assert.Equal(original, File.ReadAllText(ini));
    }

    [Fact]
    public void SourceDx9EarlyLoadRequiresStandaloneHostsAndARealRenderer()
    {
        using var older = new NrNexusBridgePackageTests(output);
        var integrated = older.Staged();
        var kit = StandaloneKit();
        var target = SourceDx9Target(32, nested: false);
        const string original = "[ADDON]\nLoadFromDllMain=keep.dll\n";
        var ini = FileInGame("ReShade.ini");
        File.WriteAllText(ini, original);
        Bridge.Install(GameRoot, target, integrated, null, Version, null, Log);
        Assert.Null(Bridge.InstalledTarget(GameRoot).Early);
        Assert.Equal(original, File.ReadAllText(ini));
        Bridge.Install(GameRoot, Bridge.InstalledTarget(GameRoot), kit, null, Version, null, Log);
        Assert.True(File.Exists(FileInGame("nexus-wgl32.dll")));
        Assert.Throws<InvalidOperationException>(() => Bridge.Install(GameRoot, target, integrated, null, Version, null, Log));
        File.Delete(FileInGame("shaderapidx9.dll"));
        Assert.Throws<InvalidDataException>(() => Bridge.LaunchProfile(GameRoot));
        Bridge.Uninstall(GameRoot, Log);
        var plain = Bridge.Select(GameRoot, FileInGame(target.Executable), GraphicsApiType.DirectX9, true, null);
        Bridge.Install(GameRoot, plain, kit, null, Version, null, Log);
        Assert.Null(Bridge.InstalledTarget(GameRoot).Early);
        Assert.Equal(original, File.ReadAllText(ini));
        Assert.False(File.Exists(FileInGame("nexus-wgl32.dll")));
    }

    [Theory]
    [InlineData("[ADDON]\nLoadFromDllMain=keep.dll,nexus-wgl32.dll\n")]
    [InlineData("[ADDON]\nLoadFromDllMain=plugins\\nexus-wgl64.dll\n")]
    [InlineData("[ADDON]\nLoadFromDllMain=keep.dll,\n")]
    [InlineData("[PROXY]\nEnableProxyLibrary=1\nProxyLibrary=plugins\\nexus-wgl32.dll\n")]
    public void SourceDx9ConflictsDoNotRewritePlayerEntries(string original)
    {
        var target = SourceDx9Target(32, nested: false);
        var ini = FileInGame("ReShade.ini");
        File.WriteAllText(ini, original);
        var kit = StandaloneKit();
        var error = Record.Exception(() => Bridge.Install(GameRoot, target, kit, null, Version, null, Log));
        Assert.True(error is IOException or InvalidDataException);
        Assert.Equal(original, File.ReadAllText(ini));
        Assert.False(File.Exists(FileInGame("nexus-wgl32.dll")));
        Assert.False(Bridge.HasLayout(GameRoot));
    }
}
