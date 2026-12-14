// Settings > Components to check: DXVK and Luma (and the rest) left out of Update All and automatic updates.
extern alias cli;

using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class ComponentsToCheckTests
{
    [Fact]
    public void DxvkAndLuma_AreOnByDefault_AndSaved()
    {
        var fresh = new SettingsViewModel();
        fresh.LoadSettingsFromDict(new Dictionary<string, string>());
        Assert.False(fresh.GlobalSkipDxvkUpdates);
        Assert.False(fresh.GlobalSkipLumaUpdates);

        var saved = new Dictionary<string, string>();
        new SettingsViewModel { GlobalSkipDxvkUpdates = true, GlobalSkipLumaUpdates = true }.SaveSettingsToDict(saved);
        var restored = new SettingsViewModel();
        restored.LoadSettingsFromDict(saved);
        Assert.True(restored.GlobalSkipDxvkUpdates);
        Assert.True(restored.GlobalSkipLumaUpdates);
    }

    [Fact]
    public void UpdateAll_LeavesOutWhatIsOff()
    {
        var card = new GameCardViewModel
        {
            GameName = "Control", InstallPath = @"C:\Games\Control",
            DxvkStatus = GameStatus.UpdateAvailable, LumaStatus = GameStatus.UpdateAvailable,
        };
        string[] Left(UpdateAllSkips skips) => UpdateAllList.For(card, skips).Select(i => i.Component).ToArray();

        Assert.Equal(["DXVK", "Luma"], Left(new UpdateAllSkips()));
        Assert.Equal(["Luma"], Left(new UpdateAllSkips(Dxvk: true)));
        Assert.Equal(["DXVK"], Left(new UpdateAllSkips(Luma: true)));

        card.ExcludeFromUpdateAllLuma = true; // this game only
        Assert.Equal(["DXVK"], Left(new UpdateAllSkips()));
    }

    [Theory]
    [InlineData("RenoDX", nameof(SettingsViewModel.GlobalSkipRdxUpdates))]
    [InlineData("Nexus", nameof(SettingsViewModel.GlobalSkipRdxUpdates))]
    [InlineData("ReShade", nameof(SettingsViewModel.GlobalSkipRsUpdates))]
    [InlineData("ReLimiter", nameof(SettingsViewModel.GlobalSkipUlUpdates))]
    [InlineData("DC", nameof(SettingsViewModel.GlobalSkipDcUpdates))]
    [InlineData("OptiScaler", nameof(SettingsViewModel.GlobalSkipOsUpdates))]
    [InlineData("REFramework", nameof(SettingsViewModel.GlobalSkipRefUpdates))]
    [InlineData("DXVK", nameof(SettingsViewModel.GlobalSkipDxvkUpdates))]
    [InlineData("Luma", nameof(SettingsViewModel.GlobalSkipLumaUpdates))]
    public void AutomaticUpdates_FollowEachSwitch(string component, string setting)
    {
        var s = new SettingsViewModel();
        Assert.False(AutoUpdateService.IsOffForEveryGame(s, component));
        typeof(SettingsViewModel).GetProperty(setting)!.SetValue(s, true);
        Assert.True(AutoUpdateService.IsOffForEveryGame(s, component));
        Assert.False(AutoUpdateService.IsOffForEveryGame(s, "DofFix"));
    }

    [Fact]
    public void UpdateComponents_Parse()
    {
        Assert.True(ControlCommands.TryParseUpdateComponents("DXVK, luma,Display Commander,dxvk", out var list, out _));
        Assert.Equal(["dxvk", "luma", "display-commander"], list);
        Assert.True(ControlCommands.TryParseUpdateComponents(null, out var none, out _));
        Assert.Empty(none);
        Assert.False(ControlCommands.TryParseUpdateComponents("luma,hsf", out _, out var unknown));
        Assert.Equal("hsf", unknown);

        var cmd = PipeCommand.Parse(["game", "overrides", "Control", "--exclude-updates", "dxvk,luma", "--include-updates", "reshade"]);
        Assert.Null(cmd.Error);
        Assert.Equal("game-overrides", cmd.Request!.Command);
        Assert.Equal("dxvk,luma", cmd.Request.Options?["exclude-updates"]);
        Assert.Equal("reshade", cmd.Request.Options?["include-updates"]);
    }

    [Theory]
    [InlineData("on", true, true)]
    [InlineData(" Off ", true, false)]
    [InlineData("true", true, true)]
    [InlineData("false", true, false)]
    [InlineData("maybe", false, false)]
    [InlineData("", false, false)]
    public void OnOff_Parses(string raw, bool ok, bool on)
    {
        Assert.Equal(ok, ControlCommands.TryParseOnOff(raw, out var parsed));
        Assert.Equal(on, parsed);
    }

    [Fact]
    public async Task CliAndMcp_PassThemThrough()
    {
        var set = PipeCommand.Parse(["settings", "set", "--check-dxvk", "off", "--check-luma", "on"]);
        Assert.Null(set.Error);
        Assert.Equal("off", set.Request!.Options?["check-dxvk"]);
        Assert.Equal("on", set.Request.Options?["check-luma"]);

        cli::RenoDXCommander.Services.ControlRequest? sent = null;
        await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "rhi_settings_set", ["arguments"] = new JsonObject { ["check-dxvk"] = "off", ["check-luma"] = "on" } },
        }, (r, _) =>
        {
            sent = r;
            return Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject()));
        });
        Assert.Equal("settings-set", sent!.Command);
        Assert.Equal("off", sent.Options?["check-dxvk"]);
        Assert.Equal("on", sent.Options?["check-luma"]);
    }
}
