using RenoDXCommander.Services;
using Xunit;
using Api = RenoDXCommander.Models.GraphicsApiType;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void SourceLaunchRejectsAShadowingDxvkRuntimeInEitherDirectory(bool x64, bool nested)
    {
        var exe = AddGame("Client.exe", x64);
        Directory.CreateDirectory(FileInGame("bin"));
        AddSourceRenderer(x64, folder: nested ? "bin" : "");
        string other = FileInGame(nested ? "dxvk_d3d9.dll" : "bin/dxvk_d3d9.dll");
        File.WriteAllBytes(other, Pe("dxvk_d3d9.dll", x86: x64, dxvk: true, import: "vulkan-1.dll"));
        var target = Bridge.Select(GameRoot, exe, Api.Vulkan, !x64, null);
        Assert.True(target.BuiltInDxvk);
        Bridge.Install(GameRoot, target, StandaloneKit(), null, Version, null, Log);
        Assert.True(Bridge.LaunchProfile(GameRoot)!.BuiltInDxvk);
        File.WriteAllBytes(other, Pe("dxvk_d3d9.dll", x86: !x64, dxvk: true, import: "vulkan-1.dll"));
        Assert.Throws<InvalidDataException>(() => Bridge.Select(GameRoot, exe, Api.Vulkan, !x64, null));
        Assert.Throws<InvalidDataException>(() => Bridge.LaunchProfile(GameRoot));
        Bridge.Uninstall(GameRoot, Log);
        Assert.True(File.Exists(other));
        Assert.False(Bridge.HasLayout(GameRoot));
    }
}
