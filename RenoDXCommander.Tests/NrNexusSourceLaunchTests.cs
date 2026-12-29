using System.Diagnostics;
using RenoDXCommander.Services;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;
using Launch = RenoDXCommander.Services.NrNexusBridgeLaunch;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    [Theory]
    [InlineData("+echo \"a \\\" -vulkan \\\" b\"", false, false)]
    [InlineData("+name \"Team \\\" -vulkan \\\" pick\" -dx9", false, false)]
    [InlineData("\\\"-vulkan\\\" -dx9", false, false)]
    [InlineData("+exec \"a -shaderapi shaderapivk.dll b\" -dx9", false, false)]
    [InlineData("-shaderapi \"C:\\custom folder\\shaderapidx9.dll\"", false, true)]
    [InlineData("-shaderapi=\"C:\\custom folder\\shaderapivk.dll\"", true, true)]
    [InlineData("-shaderapi \\\"shaderapivk.dll\\\"", false, true)]
    [InlineData("-shaderapi=\\\"shaderapidx9.dll\\\"", false, true)]
    [InlineData("+name \"Team \\\" -dx9 \\\" pick\" -vulkan", true, true)]
    public void SourceSwitchesFollowWindowsArgumentBoundaries(string args, bool vulkan, bool conflictsWithDx9)
    {
        var profile = new NrNexusLaunchProfile("game.exe", null, 32, false, SourceApi: API.DirectX9);
        var start = new ProcessStartInfo(profile.ExePath, args) { UseShellExecute = true };
        Assert.Equal(vulkan, Launch.RequestsVulkan(args));
        if (conflictsWithDx9)
            Assert.Throws<InvalidOperationException>(() => Launch.Apply(start, profile, false, []));
        else
            Assert.Null(Launch.Apply(start, profile, false, []));
        Assert.Equal(args, start.Arguments);
        Assert.True(start.UseShellExecute);
    }

    [Theory]
    [InlineData(API.Vulkan, "shaderapivk", "vulkan-1.dll")]
    [InlineData(API.DirectX9, "shaderapidx9", "d3d9.dll")]
    [InlineData(API.DirectX11, "rendersystemdx11", "d3d11.dll")]
    public void ShaderApiUsesTheVerifiedModuleAndActualWorkingDirectory(API api, string name, string import)
    {
        string exe = AddGame("Player x64.exe", x64: true);
        var bin = Directory.CreateDirectory(FileInGame("bin")).FullName;
        var win64 = Directory.CreateDirectory(Path.Combine(bin, "win64")).FullName;
        var module = _images.Image(Path.Combine(win64, name + ".dll"), [import], x64: true);
        _images.Image(Path.Combine(bin, name + ".dll"), [import]);
        Bridge.Install(GameRoot, Bridge.Select(GameRoot, exe, api, false, null), StandaloneKit(), null, Version, null, Log);
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(win64));
        Assert.Equal(module, profile.SourceModule, ignoreCase: true);
        var start = new ProcessStartInfo(exe) { WorkingDirectory = GameRoot, UseShellExecute = true };
        foreach (var request in new[] { $"-shaderapi {name}", $"-shaderapi=BIN\\win64\\{name}.DLL",
            $"-shaderapi=./bin/Win64/{name}", $"-shaderapi \"{module}\"" })
        {
            start.Arguments = request;
            Launch.CheckSourceArguments(api, start.Arguments, profile.SourceModule, start.WorkingDirectory);
            Assert.Equal(request, start.Arguments);
        }
        foreach (var request in new[] { $"-shaderapi bin/{name}.dll", $"-shaderapi=\"{Path.Combine(bin, name)}\"",
            $"-shaderapi=\"{FileInGame("other folder")}/{name}.dll\"", $"-shaderapi bin/win64/../{name}" })
        {
            start.Arguments = request;
            Assert.Throws<InvalidOperationException>(() => Launch.Apply(start, profile, false, []));
            Assert.Equal(request, start.Arguments);
            Assert.True(start.UseShellExecute);
        }
        start.WorkingDirectory = bin;
        start.Arguments = $"-shaderapi win64/{name}";
        start.Environment.Clear();
        Launch.Apply(start, profile, false, []);
        if (api == API.DirectX11)
            Assert.Throws<InvalidOperationException>(() => Launch.Apply(null, profile, false, [], "-shaderapi shaderapidx11"));
        Bridge.Uninstall(win64, Log);
    }

    [Fact]
    public void SourceInstallRefusesAnExplicitPathOutsideTheSelectedRenderer()
    {
        var exe = AddGame("client.exe");
        AddSourceRenderer(import: "vulkan-1.dll");
        Assert.Equal(API.Vulkan, DetailPanelBuilder.NexusSourceRoute(exe, API.DirectX9, true, false,
            "DX9, VLK", "-shaderapi bin/shaderapivk").Api);
        Assert.Throws<InvalidOperationException>(() => DetailPanelBuilder.NexusSourceRoute(exe,
            API.DirectX9, true, false, "DX9, VLK", "-shaderapi=other/shaderapivk.dll"));
    }

    [Theory]
    [InlineData(API.DirectX9, "-VULKAN", "-novulkan -d3d9")]
    [InlineData(API.DirectX9, "-shaderapi shaderapivk", "+exec \"my -vulkan profile\" -dx9")]
    [InlineData(API.DirectX11, "-dx9", "-shaderapi=\"shaderapidx11.dll\"")]
    [InlineData(API.Vulkan, "-D3D9", "-shaderapi \"shaderapivk.dll\"")]
    [InlineData(API.Vulkan, "-vulkan -novulkan", "-game custom -vulkan")]
    public void SourceLaunchUsesInstalledRouteEvenAfterArgumentsChange(API api, string conflicting, string matching)
    {
        var exe = AddGame("Player.exe");
        var bin = Directory.CreateDirectory(FileInGame("bin")).FullName;
        foreach (var (name, import) in new[] { ("shaderapidx9.dll", "d3d9.dll"), ("shaderapidx11.dll", "d3d11.dll"),
                                             ("shaderapivk.dll", "vulkan-1.dll") })
            File.WriteAllBytes(Path.Combine(bin, name), Pe(name, x86: true, import: import));

        Bridge.Install(GameRoot, Bridge.Select(GameRoot, exe, api, true, null), StandaloneKit(), null, Version, null, Log);
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(bin));
        Assert.Equal(api, profile.SourceApi);
        Assert.False(profile.BuiltInDxvk);
        var start = new ProcessStartInfo(exe, conflicting) { UseShellExecute = true };
        start.Environment.Clear();
        foreach (bool dpi in new[] { false, true })
            Assert.Throws<InvalidOperationException>(() => Launch.Apply(start, profile with { DpiAware = dpi }, false, []));
        Assert.True(start.UseShellExecute);
        Assert.Equal(conflicting, start.Arguments);
        Assert.Empty(start.Environment);

        start.Arguments = matching;
        var normal = profile with { DpiAware = false };
        Launch.Apply(start, normal, false, []);
        Assert.Equal(matching, start.Arguments);
        if (api != API.Vulkan)
        {
            Assert.True(start.UseShellExecute);
            Assert.Empty(start.Environment);
            Assert.Throws<InvalidOperationException>(() => Launch.Apply(null, normal, false, [], conflicting));
            Assert.Null(Launch.Apply(null, normal, false, [], matching));
        }
        Bridge.Uninstall(bin, Log);
    }

    [Theory]
    [InlineData("dxvk_d3d9.dll")]
    [InlineData("vulkan-1.dll")]
    public void SourceAutoSelectionHonoursUserAndManifestWithBothVulkanModuleTypes(string import)
    {
        var exe = AddGame("Client.exe");
        AddSourceRenderer(import: import);
        File.WriteAllBytes(FileInGame("bin/shaderapidx9.dll"), Pe("shaderapidx9.dll", x86: true, import: "d3d9.dll"));
        var selected = DetailPanelBuilder.NexusSourceRoute(exe, API.DirectX9, true, false, "unknown", "-vulkan");
        Assert.Equal(API.Vulkan, selected.Api);
        Assert.Equal(import == "dxvk_d3d9.dll", selected.Route!.BuiltInDxvk);
        Assert.Equal(selected, DetailPanelBuilder.NexusSourceRoute(exe, API.DirectX9, true, false, "DX9, VLK", "-vulkan"));
        Assert.Equal(API.DirectX9, DetailPanelBuilder.NexusSourceRoute(exe, API.DirectX9, true, false, "DX9, VLK", null).Api);
        Assert.Throws<InvalidOperationException>(() =>
            DetailPanelBuilder.NexusSourceRoute(exe, API.DirectX9, true, true, "DX9, VLK", "-vulkan"));
        Assert.Throws<InvalidOperationException>(() =>
            DetailPanelBuilder.NexusSourceRoute(exe, API.DirectX9, true, false, "DX9", "-vulkan"));
        Assert.Throws<InvalidOperationException>(() =>
            DetailPanelBuilder.NexusSourceRoute(exe, API.DirectX9, true, false, "DX9, DX11", "-vulkan"));
        Assert.Equal(API.Vulkan, DetailPanelBuilder.NexusSourceRoute(exe, API.Vulkan, true, false, "VLK", "-vulkan").Api);
        Assert.False(Bridge.HasLayout(GameRoot));
    }

    [Fact]
    public void OtherGamesDoNotAcquireSourceArgumentRestrictions()
    {
        var exe = AddGame("Client.exe");
        Bridge.Install(GameRoot, Bridge.Select(GameRoot, exe, API.DirectX9, true, null), StandaloneKit(), null, Version, null, Log);
        var profile = Assert.IsType<NrNexusLaunchProfile>(Bridge.LaunchProfile(GameRoot));
        Assert.False(profile.SourceRenderer);
        Assert.Null(Launch.Apply(null, profile with { DpiAware = false }, false, [], "-vulkan"));
        Bridge.Uninstall(GameRoot, Log);
    }
}
