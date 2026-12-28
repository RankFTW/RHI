using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class StoreIsolationTests
{
    private static GameCardViewModel Copy(string store) => new()
    {
        GameName = "Control", Source = store, RsStatus = GameStatus.Installed,
        LumaRecord = new() { NexusFileId = 5 }, LumaStatus = GameStatus.Installed,
        DofFixStatus = GameStatus.Installed, UlStatus = GameStatus.Installed
    };

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void UpdateFlagsStayOnTheirCopy(bool reverse, bool cached)
    {
        var steam = Copy("Steam");
        var gog = Copy("GOG");
        steam.DofFixStatus = steam.LumaStatus = steam.UlStatus = GameStatus.UpdateAvailable;
        gog.RsStatus = GameStatus.UpdateAvailable;
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in reverse ? new[] { gog, steam } : new[] { steam, gog })
            MainViewModel.CaptureUpdateFlags(card, flags);
        steam = Copy("steam");
        gog = Copy("gog");
        MainViewModel.RestoreUpdateFlags(steam, flags, _ => true, cached);
        MainViewModel.RestoreUpdateFlags(gog, flags, _ => false, cached);
        Assert.Equal(GameStatus.UpdateAvailable, steam.DofFixStatus);
        Assert.Equal(GameStatus.UpdateAvailable, steam.LumaStatus);
        Assert.Equal(GameStatus.Installed, steam.UlStatus);
        Assert.Equal(GameStatus.Installed, steam.RsStatus);
        Assert.Equal(GameStatus.UpdateAvailable, gog.RsStatus);
        Assert.Equal(GameStatus.Installed, gog.LumaStatus);
        Assert.Equal(GameStatus.Installed, gog.DofFixStatus);
        var excluded = Copy("Steam");
        excluded.ExcludeFromUpdateAllLuma = true;
        excluded.DofFixStatus = GameStatus.NotInstalled;
        MainViewModel.RestoreUpdateFlags(excluded, flags, _ => false, cached);
        Assert.Equal(GameStatus.Installed, excluded.LumaStatus);
        Assert.Equal(GameStatus.NotInstalled, excluded.DofFixStatus);
    }

    [Theory]
    [InlineData("Steam", "GOG")]
    [InlineData("GOG", "Steam")]
    public async Task PresetAwaitsOnlySelectedCopy(string first, string second)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var other = Copy(first);
            var selected = Copy(second);
            other.InstallPath = root.CreateSubdirectory(first).FullName;
            selected.InstallPath = root.CreateSubdirectory(second).FullName;
            string FileFor(GameCardViewModel c) => Path.Combine(c.InstallPath!, "sample.fx");
            File.WriteAllText(FileFor(other), "original");
            var selections = new Dictionary<string, List<string>> { ["Control|" + first] = ["A"], ["Control|" + second] = ["B"] };
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool saved = false;
            var pending = MainViewModel.MergeAndDeployPresetAsync(selected, ["C"], selections, () => saved = true, async target =>
            {
                Assert.True(saved);
                await release.Task;
                File.WriteAllText(FileFor(target), "deployed");
            });
            Assert.False(pending.IsCompleted);
            release.SetResult();
            await pending;
            Assert.Equal("original", File.ReadAllText(FileFor(other)));
            Assert.Equal("deployed", File.ReadAllText(FileFor(selected)));
            Assert.Equal(new[] { "A" }, selections["Control|" + first]);
            Assert.Equal(new[] { "B", "C" }, selections["Control|" + second]);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetryAfterRefreshUsesSelectedCopyAndItsLumaWarning(bool reverse)
    {
        var target = Copy("Steam");
        var sibling = Copy("GOG");
        target.InstallPath = @"C:\Games\Steam\Control";
        sibling.InstallPath = @"C:\Games\GOG\Control";
        target.LumaMod = new() { Status = "🚧", DownloadUrl = "target" };
        sibling.LumaMod = new() { DownloadUrl = "other" };
        target.LumaStatus = sibling.LumaStatus = GameStatus.UpdateAvailable;
        var cards = reverse ? new[] { sibling, target } : new[] { target, sibling };
        var retry = new AutoUpdateService.RetryEntry(GameKey.From("CONTROL", "steam"), "Luma");
        var selected = AutoUpdateService.FindWanted(cards, retry);
        Assert.Same(target, selected);
        Assert.False(string.IsNullOrEmpty(MainViewModel.ResolveInstallWarning(null, selected!, "luma")));
        Assert.Null(MainViewModel.ResolveInstallWarning(null, sibling, "luma"));
        Assert.Null(MainViewModel.ResolveInstallWarning(null, target, "reshade"));
        var manifest = new RemoteManifest { InstallWarnings = new() { ["Control"] = new() { ["luma"] = "special" } } };
        foreach (var card in cards)
            Assert.Equal("special", MainViewModel.ResolveInstallWarning(manifest, card, "luma"));

        target.ExcludeFromUpdateAllLuma = true;
        Assert.Null(AutoUpdateService.FindWanted(cards, retry));
        Assert.Null(AutoUpdateService.FindWanted([sibling], retry));
        Assert.True(AutoUpdateService.IsWanted(sibling, "Luma"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("Nightly", "20261201")]
    [InlineData(null, "v0.9.4")]
    [InlineData("F5", null)]
    [InlineData("DlssNr", null)]
    public void OptiScalerVersionRequiresPerGameEvidence(string? variant, string? build)
    {
        var record = new AuxInstalledRecord { InstalledAs = "dxgi.dll", OsVariant = variant, OsNightlyBuild = build };
        Assert.Equal(build, RhiInstallManifest.OptiScalerVersion(record, null));
        var receipt = new RhiInstallManifest
        {
            Component = "OptiScaler", Variant = variant ?? "Stable", InstalledAs = "DXGI.dll", Version = "deployed"
        };
        Assert.Equal("deployed", RhiInstallManifest.OptiScalerVersion(record, receipt));
        receipt.InstalledAs = "winmm.dll";
        Assert.Null(RhiInstallManifest.OptiScalerVersion(record, receipt));
        receipt.InstalledAs = record.InstalledAs;
        receipt.Variant = "other";
        Assert.Null(RhiInstallManifest.OptiScalerVersion(record, receipt));
        receipt.Component = "RHI";
        Assert.Equal(build, RhiInstallManifest.OptiScalerVersion(record, receipt));
    }

    [Theory]
    [InlineData("Nightly")]
    [InlineData("DlssNr")]
    [InlineData("F5")]
    public void DetectedOptiScalerRecoversVariantOnlyWithMatchingReceipt(string variant)
    {
        var record = new AuxInstalledRecord { InstalledAs = "dxgi.dll" };
        var receipt = new RhiInstallManifest { Component = "OptiScaler", InstalledAs = "other.dll", Variant = variant, Version = "v1" };
        RhiInstallManifest.RecoverDetectedOptiScaler(record, receipt);
        Assert.Null(record.OsVariant);
        receipt.InstalledAs = "DXGI.dll";
        RhiInstallManifest.RecoverDetectedOptiScaler(record, receipt);
        var json = System.Text.Json.JsonSerializer.Serialize(record);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AuxInstalledRecord>(json)!;
        Assert.Equal(variant, loaded.OsVariant);
        Assert.Equal("v1", RhiInstallManifest.OptiScalerVersion(loaded, receipt));
    }
}
