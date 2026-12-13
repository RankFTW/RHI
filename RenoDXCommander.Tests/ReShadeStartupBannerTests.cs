extern alias cli;

using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Settings › ReShade › Startup banner: [OVERLAY] TutorialProgress=5 hides it (ReShade 6.9+).</summary>
public class ReShadeStartupBannerTests
{
    [Theory]
    [InlineData("[OVERLAY]\r\nTutorialProgress=4\r\nA=1\r\n", "[OVERLAY]\r\nTutorialProgress=5\r\nA=1\r\n")]
    [InlineData("[OVERLAY]\nTutorialProgress = 0\n", "[OVERLAY]\nTutorialProgress =5\n")]
    [InlineData("[OVERLAY]\r\nA=1\r\n[INPUT]\r\nB=2\r\n", "[OVERLAY]\r\nTutorialProgress=5\r\nA=1\r\n[INPUT]\r\nB=2\r\n")]
    [InlineData("[INPUT]\r\nB=2\r\n", "[INPUT]\r\nB=2\r\n\r\n[OVERLAY]\r\nTutorialProgress=5\r\n")]
    [InlineData("[INPUT]\r\nB=2", "[INPUT]\r\nB=2\r\n\r\n[OVERLAY]\r\nTutorialProgress=5\r\n")]
    [InlineData("[OVERLAY]", "[OVERLAY]\r\nTutorialProgress=5")]
    [InlineData("", "[OVERLAY]\r\nTutorialProgress=5\r\n")]
    [InlineData("[X]\r\nTutorialProgress=4\r\n[overlay]\r\ntutorialprogress=4\r\n", "[X]\r\nTutorialProgress=4\r\n[overlay]\r\ntutorialprogress=5\r\n")]
    public void Hide(string before, string after)
    {
        Assert.Equal(after, ReShadeStartupBanner.SetInText(before, hidden: true));
        Assert.Equal(after, ReShadeStartupBanner.SetInText(after, hidden: true)); // already hidden: nothing changes
    }

    [Theory]
    [InlineData("[OVERLAY]\r\nTutorialProgress=5\r\n", "[OVERLAY]\r\nTutorialProgress=4\r\n")]
    [InlineData("[OVERLAY]\r\nTutorialProgress=2\r\n", "[OVERLAY]\r\nTutorialProgress=2\r\n")] // part way through the tutorial
    [InlineData("[OVERLAY]\r\nA=1\r\n", "[OVERLAY]\r\nA=1\r\n")]
    [InlineData("[INPUT]\r\nB=2\r\n", "[INPUT]\r\nB=2\r\n")]
    public void Show(string before, string after)
        => Assert.Equal(after, ReShadeStartupBanner.SetInText(before, hidden: false));

    [Fact]
    public void Write_ChangesConfigsNotPresets()
    {
        var dir = Directory.CreateTempSubdirectory("rhi-banner-").FullName;
        try
        {
            const string ini = "[OVERLAY]\r\nTutorialProgress=4\r\n";
            foreach (var f in new[] { "ReShade.ini", "ReShade2.ini", "ReShadePreset.ini" }) File.WriteAllText(Path.Combine(dir, f), ini);
            Assert.Equal(2, AuxInstallService.WriteStartupBanner(dir, hidden: true));
            Assert.Contains("TutorialProgress=5", File.ReadAllText(Path.Combine(dir, "ReShade2.ini")));
            Assert.Equal(ini, File.ReadAllText(Path.Combine(dir, "ReShadePreset.ini")));
            Assert.Equal(0, AuxInstallService.WriteStartupBanner(dir, hidden: true));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Setting_IsSavedAndLoaded()
    {
        var vm = new RenoDXCommander.ViewModels.SettingsViewModel();
        Assert.False(vm.RsHideStartupBanner);
        vm.LoadSettingsFromDict(new Dictionary<string, string> { ["RsHideStartupBanner"] = "true" });
        Assert.True(vm.RsHideStartupBanner);
        vm.LoadSettingsFromDict(new Dictionary<string, string> { ["RsHideStartupBanner"] = "false" });
        Assert.False(vm.RsHideStartupBanner);
    }

    [Theory]
    [InlineData("hidden", true)]
    [InlineData("Off", true)]
    [InlineData(" shown ", false)]
    [InlineData("on", false)]
    public void Cli_Values(string value, bool hidden)
    {
        Assert.True(ControlCommands.TryParseStartupBanner(value, out var parsed));
        Assert.Equal(hidden, parsed);
    }

    [Fact]
    public async Task CliAndMcp_PassItThrough()
    {
        Assert.False(ControlCommands.TryParseStartupBanner("maybe", out _));
        var set = PipeCommand.Parse(["settings", "set", "--reshade-banner", "hidden"]);
        Assert.Null(set.Error);
        Assert.Equal("hidden", set.Request!.Options?["reshade-banner"]);

        cli::RenoDXCommander.Services.ControlRequest? sent = null;
        await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "rhi_settings_set", ["arguments"] = new JsonObject { ["reshade-banner"] = "hidden" } },
        }, (r, _) =>
        {
            sent = r;
            return Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject()));
        });
        Assert.Equal("settings-set", sent!.Command);
        Assert.Equal("hidden", sent.Options?["reshade-banner"]);
    }
}
