using System.Security.Cryptography;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using API = RenoDXCommander.Models.GraphicsApiType;

namespace RenoDXCommander.Tests;

public sealed class SourceGraphicsDetectionTests : IDisposable
{
    readonly LegacyGraphicsApiDetectionTests files = new();
    public void Dispose() => files.Dispose();
    [Fact]
    public void RendererMatchesArchitectureAndOwnsExplicitProxy()
    {
        string exe=files.Image("client64.exe",[],x64:true);
        string root=Path.GetDirectoryName(exe)!;
        string bin=Directory.CreateDirectory(Path.Combine(root,"bin")).FullName;
        string win=Directory.CreateDirectory(Path.Combine(bin,"win64")).FullName;
        files.Image(Path.Combine(bin,"shaderapidx11.dll"),["d3d11.dll"]);
        files.Image(Path.Combine(win,"shaderapidx11.dll"),[],["d3d11.dll"],x64:true);
        var route=Assert.IsType<GraphicsApiDetector.SourceRenderer>(GraphicsApiDetector.SourceRoute(exe,API.DirectX11));
        Assert.Equal("bin/win64/shaderapidx11.dll",route.Module);
        Assert.Equal("bin/win64/d3d11.dll",route.Proxy);
        Assert.True(route.MatchesFolder(root,win));Assert.False(route.MatchesFolder(root,bin));
    }
    [Fact]
    public void AmbiguousOrWrongMachineRendererCannotClaimTheGame()
    {
        string exe=files.Image("client64.exe",[],x64:true);
        string root=Path.GetDirectoryName(exe)!;
        string bin=Directory.CreateDirectory(Path.Combine(root,"bin")).FullName;
        files.Image(Path.Combine(bin,"shaderapidx9.dll"),["d3d9.dll"]);
        Assert.Throws<InvalidDataException>(()=>GraphicsApiDetector.SourceRoute(exe,API.DirectX9));
        files.Image(Path.Combine(bin,"shaderapidx11.dll"),["d3d11.dll"],x64:true);
        files.Image(Path.Combine(bin,"rendersystemdx11.dll"),["dxgi.dll","d3d11.dll"],x64:true);
        Assert.Throws<InvalidDataException>(()=>GraphicsApiDetector.SourceRoute(exe,API.DirectX11));
    }
    [Fact]
    public void ToolsDoNotBindSourceRenderer()
    {
        var exe=files.Image("hammer.exe",["d3d9.dll"]);
        var root=Path.GetDirectoryName(exe)!;
        files.Image("shaderapidx9.dll",["d3d9.dll"]);
        Assert.Null(GraphicsApiDetector.UniqueSourceExecutable(root));
        Assert.Throws<InvalidDataException>(()=>GraphicsApiDetector.SourceRoute(exe,API.DirectX9));
    }

    [Fact]
    public void GameCardUsesBothSourceRenderersUntilTheOptionalModIsInstalled()
    {
        var exe=files.Image("client.exe",["kernel32.dll"]);
        string root=Path.GetDirectoryName(exe)!;
        string bin=Directory.CreateDirectory(Path.Combine(root,"bin")).FullName;
        files.Image(Path.Combine(bin,"shaderapidx9.dll"),["d3d9.dll"]);
        files.Image(Path.Combine(bin,"shaderapivk.dll"),["vulkan-1.dll"]);
        var card=new GameCardViewModel
        {
            GameName="Source fixture", InstallPath=bin, DetectedGame=new DetectedGame{InstallPath=root},
            Mod=new GameMod{IsGenericSource=true}, GraphicsApi=API.DirectX9, DetectedApis=[API.DirectX9], VulkanRenderingPath="Vulkan"
        };
        MainViewModel.CorrectSourceRenderer(card, MainViewModel.DetectSourceRenderers(bin, root));
        Assert.True(card.IsDualApiGame);
        Assert.True(card.DetectedApis.SetEquals(new[] { API.DirectX9, API.Vulkan }));
        Assert.Equal(API.DirectX9,card.GraphicsApi);
        var cachedApis = new HashSet<API>(card.DetectedApis);
        MainViewModel.CorrectSourceRenderer(card);
        Assert.True(card.DetectedApis.SetEquals(cachedApis));
        card.InstalledRecord=new InstalledModRecord();
        MainViewModel.CorrectSourceRenderer(card);
        Assert.False(card.IsDualApiGame);
        Assert.Equal(API.DirectX9,Assert.Single(card.DetectedApis));
    }

    public sealed class ActualSourceFactAttribute : FactAttribute
    {
        public ActualSourceFactAttribute()
        {
            if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RHI_SOURCE_TEST_EXE")))
                Skip="Set RHI_SOURCE_TEST_EXE to an original game with both Source renderers and the built-in DXVK shim.";
        }
    }
    [ActualSourceFact]
    public void ActualSourceDualRendererImportIdentityIsReadOnly()
    {
        var exe=Environment.GetEnvironmentVariable("RHI_SOURCE_TEST_EXE")!;
        string root=Path.GetDirectoryName(exe)!;
        var input=new[]{exe,Path.Combine(root,"bin","shaderapidx9.dll"),Path.Combine(root,"bin","shaderapivk.dll"),Path.Combine(root,"bin","dxvk_d3d9.dll")};
        static string Hash(string p){using var f=File.OpenRead(p);return Convert.ToHexString(SHA256.HashData(f));}
        var before=input.ToDictionary(p=>p,Hash);
        var dx9=Assert.IsType<GraphicsApiDetector.SourceRenderer>(GraphicsApiDetector.SourceRoute(exe,API.DirectX9));
        var vk=Assert.IsType<GraphicsApiDetector.SourceRenderer>(GraphicsApiDetector.SourceRoute(exe,API.Vulkan));
        Assert.Equal("bin/shaderapidx9.dll",dx9.Module);Assert.Equal("bin/d3d9.dll",dx9.Proxy);
        Assert.Equal("bin/shaderapivk.dll",vk.Module);Assert.True(vk.BuiltInDxvk);Assert.Null(vk.Proxy);
        Assert.All(before,p=>Assert.Equal(p.Value,Hash(p.Key)));
    }
}
