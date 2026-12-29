using System.IO.Compression;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using Bridge = RenoDXCommander.Services.NrNexusBridgeInstall;

namespace RenoDXCommander.Tests;

public sealed partial class NrNexusBridgePackageTests
{
    // Manage.ps1 leaves its own receipt outside the game's directory. These are
    // synthetic PE fixtures from the package tests, without an RHI installation.
    private (string Folder, string Host) ManualSourceHost(int bits, string relative, string proxy, bool integrated = false)
    {
        var kit = integrated ? Staged() : StandaloneKit();
        var renderer = Directory.CreateDirectory(FileInGame(relative)).FullName;
        AddGame("client.exe", x64: bits == 64);
        Directory.CreateDirectory(FileInGame(Bridge.Carrier));
        void Put(string source, string target) => File.Copy(kit.Files[source].FullPath, FileInGame(target));
        Put("Bridge/" + Bridge.Frontend(bits), Bridge.Frontend(bits));
        Put("Bridge/nexus-carrier.exe", Bridge.Carrier + "/nexus-carrier.exe");
        Put(NrNexusService.Addon64, Bridge.Carrier + "/" + NrNexusService.Addon64);
        Put(bits == 32 ? "Bridge/ReShade32.dll" : "dxgi.dll", relative + "/" + proxy);
        if (proxy == "d3d9.dll")
            _images.Image(Path.Combine(renderer, "shaderapidx9.dll"), [], ["d3d9.dll"], x64: bits == 64);
        else
            _images.Image(Path.Combine(renderer, "rendersystemdx11.dll"), proxy == "dxgi.dll" ? ["dxgi.dll"] : [],
                ["d3d11.dll"], x64: bits == 64);
        File.WriteAllText(FileInGame("ReShade.ini"), "[INSTALL]\nBasePath=" + (relative == "bin" ? ".." : @"..\..") + "\n[ADDON]\n");
        Assert.False(Bridge.IsPresent(GameRoot));
        Assert.False(File.Exists(FileInGame(RhiInstallManifest.FileName)));
        return (renderer, Path.Combine(renderer, proxy));
    }

    [Theory]
    [InlineData(32, "bin", "d3d9.dll", true)]
    [InlineData(32, "bin", "dxgi.dll", false)]
    [InlineData(64, "bin", "d3d11.dll", false)]
    [InlineData(64, "bin/win64", "dxgi.dll", false)]
    public async Task ManualSourceBridgeProtectsTheActualHostFromReShade(int bits, string relative, string proxy, bool integrated)
    {
        var (dir, host) = ManualSourceHost(bits, relative, proxy, integrated);
        var original = File.ReadAllBytes(host);
        var aux = new AuxInstallService(_offline, null!);
        Assert.True(AuxInstallService.HasBridgeReShade(dir + Path.DirectorySeparatorChar));
        await Assert.ThrowsAsync<ReShadeInstallRefusedException>(() =>
            aux.InstallReShadeAsync("client", dir, use32Bit: bits == 32, filenameOverride: proxy));
        Assert.Equal(original, File.ReadAllBytes(host));
        Assert.False(File.Exists(host + ".original"));
    }

    [Theory]
    [InlineData(32, "bin", "dxgi.dll")]
    [InlineData(32, "bin", "d3d9.dll")]
    [InlineData(64, "bin/win64", "dxgi.dll")]
    public async Task ManualSourceBridgeRefusesLumaBeforeStandaloneOrWrapperBackup(int bits, string relative, string proxy)
    {
        var (dir, host) = ManualSourceHost(bits, relative, proxy);
        var original = File.ReadAllBytes(host);
        var archive = Path.Combine(_root, "local-luma.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            if (proxy == "d3d9.dll") zip.CreateEntry("dgVoodoo.conf");
            using var writer = new StreamWriter(zip.CreateEntry(proxy).Open());
            writer.Write("new host");
        }
        try
        {
            await Assert.ThrowsAsync<LumaInstallRefusedException>(() =>
                AddonPathLuma().InstallFromArchiveAsync(archive, dir, bits == 32, mergeIni: false));
            Assert.Equal(original, File.ReadAllBytes(host));
            Assert.False(File.Exists(host + ".original"));
            Assert.False(File.Exists(Path.Combine(dir, "dgVoodoo.conf")));
        }
        finally { LumaService.RemoveRecordByPath(dir); }
    }

    [Fact]
    public void ManualSourceBridgeRequiresMatchingBasePathHostAndRendererArchitecture()
    {
        var (dir, host) = ManualSourceHost(64, "bin/win64", "dxgi.dll");
        var sibling = Directory.GetParent(dir)!.FullName;
        var module = Path.Combine(dir, "rendersystemdx11.dll");
        _images.Image(Path.Combine(sibling, "shaderapidx11.dll"), ["dxgi.dll", "d3d11.dll"]);
        File.Copy(host, Path.Combine(sibling, "dxgi.dll"));
        Assert.False(AuxInstallService.HasBridgeReShade(sibling));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(new GameCardViewModel { InstallPath = sibling }, "dxgi.dll"));
        File.WriteAllText(FileInGame("ReShade.ini"), "[INSTALL]\nBasePath=..\n");
        Assert.False(AuxInstallService.HasBridgeReShade(dir));
        Assert.False(AuxInstallService.HasBridgeReShade(sibling));
        File.WriteAllText(FileInGame("ReShade.ini"), "[INSTALL]\nBasePath=../..\n");
        _images.Image(module, ["dxgi.dll", "d3d11.dll"]);
        Assert.False(AuxInstallService.HasBridgeReShade(dir));
        _images.Image(module, ["dxgi.dll"], x64: true);
        Assert.False(AuxInstallService.HasBridgeReShade(dir));
        _images.Image(module, ["d3d11.dll"], x64: true);
        Assert.False(AuxInstallService.HasBridgeReShade(dir));
        _images.Image(module, ["d3d11.dll", "dxgi.dll"], x64: true);
        Assert.True(AuxInstallService.HasBridgeReShade(dir));
        var actualHost = File.ReadAllBytes(host);
        File.WriteAllBytes(host, Pe("dxgi.dll", x86: true, host: true));
        Assert.False(AuxInstallService.HasBridgeReShade(dir));
        File.WriteAllBytes(host, Pe("dxgi.dll"));
        Assert.False(AuxInstallService.HasBridgeReShade(dir));
        Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(new GameCardViewModel { InstallPath = dir }, "dxgi.dll"));
        File.WriteAllBytes(host, actualHost);
        File.Delete(FileInGame(Bridge.Carrier + "/nexus-carrier.exe"));
        Assert.False(AuxInstallService.HasBridgeReShade(dir));
    }

    [Theory]
    [InlineData(32, "bin", "d3d9.dll", "install")]
    [InlineData(64, "bin/win64", "dxgi.dll", "repair")]
    [InlineData(32, "bin", "dxgi.dll", "update")]
    [InlineData(64, "bin/win64", "d3d11.dll", "remove")]
    [InlineData(64, "bin/win64", "dxgi.dll", "remove-hooked")]
    [InlineData(32, "bin", "d3d9.dll", "remove-copy")]
    public async Task ManualSourceBridgeRetainsItsProxyAcrossAsiLoaderOperations(int bits, string relative, string proxy, string action)
    {
        var (dir, host) = ManualSourceHost(bits, relative, proxy);
        var original = File.ReadAllBytes(host);
        var hooked = Path.Combine(dir, HookedDllNames.ToHooked(proxy));
        var card = new GameCardViewModel { GameName = Guid.NewGuid().ToString("N"), InstallPath = dir, Is32Bit = bits == 32 };
        var aux = new AuxInstallService(_offline, null!);
        var loader = new UltimateAsiLoaderService(_offline, InstallFolderMigrationTests.FakeStore.Create<ICrashReporter>(out _),
            aux, TestEnvironment.NewReleaseClient(_offline));
        var staged = Path.Combine(Directory.CreateDirectory(Path.Combine(TestEnvironment.DataDir, bits == 32 ? "ual" : "ual64")).FullName,
            UltimateAsiLoaderService.DefaultDllName);
        using (var writer = new StreamWriter(File.Open(staged, FileMode.CreateNew))) writer.Write("staged loader");
        try
        {
            if (action != "install")
                aux.SaveAuxRecord(new AuxInstalledRecord { GameName = card.GameName, InstallPath = dir,
                    AddonType = UltimateAsiLoaderService.AddonType, InstalledAs = proxy });
            if (action.StartsWith("remove", StringComparison.Ordinal))
            {
                var backup = action == "remove-hooked" ? hooked : host + ".original";
                var content = action == "remove-copy" ? File.ReadAllText(staged) : "player backup";
                File.WriteAllText(backup, content);
                Assert.True(loader.Uninstall(card));
                Assert.Null(aux.FindRecord(card.GameName, dir, UltimateAsiLoaderService.AddonType));
                Assert.True(File.Exists(backup));
                Assert.Equal(content, File.ReadAllText(backup));
            }
            else if (action == "update")
                await loader.AutoUpdateInstalledGamesAsync([card]);
            else
                Assert.False((await loader.InstallAsync(card, proxy)).success);
            Assert.True(File.Exists(host));
            Assert.Equal(original, File.ReadAllBytes(host));
            Assert.Equal(action == "remove-hooked", File.Exists(hooked));
            Assert.Equal("NR Nexus Bridge", UltimateAsiLoaderService.FixedRhiDllOwner(card, proxy));
            Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, "version.dll"));
            card.InstallPath = GameRoot;
            Assert.Null(UltimateAsiLoaderService.FixedRhiDllOwner(card, proxy));
            Assert.Equal("NR Nexus Bridge", UltimateAsiLoaderService.FixedRhiDllOwner(card, relative + "/" + proxy));
        }
        finally
        {
            File.Delete(staged);
            if (aux.FindRecord(card.GameName, dir, UltimateAsiLoaderService.AddonType) is { } record) aux.RemoveRecord(record);
        }
    }
}
