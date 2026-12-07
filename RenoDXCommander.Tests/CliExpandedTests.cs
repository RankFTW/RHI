extern alias cli;

using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class CliExpandedTests
{
    [Fact]
    public void Parse_LaunchAndReport_AndAutoStart()
    {
        var launch = PipeCommand.Parse(["launch", "Cyberpunk 2077", "--start"]);
        Assert.Null(launch.Error);
        Assert.True(launch.AutoStart);
        Assert.Equal("launch", launch.Request!.Command);
        Assert.Equal("Cyberpunk 2077", launch.Request.Game);

        var report = PipeCommand.Parse(["report", "Elden Ring", "--store", "Steam"]);
        Assert.Null(report.Error);
        Assert.Equal("report", report.Request!.Command);
        Assert.Equal("Elden Ring", report.Request.Game);
        Assert.Equal("Steam", report.Request.Store);
    }

    [Fact]
    public void Parse_UpdateSingleAndAll_AndCheckUpdates()
    {
        var check = PipeCommand.Parse(["check-updates"]);
        Assert.Null(check.Error);
        Assert.Equal("check-updates", check.Request!.Command);

        var all = PipeCommand.Parse(["update", "--all"]);
        Assert.Null(all.Error);
        Assert.Equal("update", all.Request!.Command);
        Assert.Equal("true", all.Request.Options?["all"]);

        var single = PipeCommand.Parse(["update", "Cyberpunk 2077"]);
        Assert.Null(single.Error);
        Assert.Equal("update", single.Request!.Command);
        Assert.Equal("Cyberpunk 2077", single.Request.Game);

        var invalid = PipeCommand.Parse(["update", "--all", "Cyberpunk 2077"]);
        Assert.NotNull(invalid.Error);
    }

    [Fact]
    public void Parse_DlssCommands()
    {
        var st = PipeCommand.Parse(["dlss", "status", "Control"]);
        Assert.Null(st.Error);
        Assert.Equal("dlss-status", st.Request!.Command);

        var qa = PipeCommand.Parse(["dlss", "quick-apply", "Control"]);
        Assert.Null(qa.Error);
        Assert.Equal("dlss-quick-apply", qa.Request!.Command);

        var rs = PipeCommand.Parse(["dlss", "restore", "Control"]);
        Assert.Null(rs.Error);
        Assert.Equal("dlss-restore", rs.Request!.Command);

        var pr = PipeCommand.Parse(["dlss", "preset", "Control", "--sr", "K", "--sr-scale", "67"]);
        Assert.Null(pr.Error);
        Assert.Equal("dlss-preset", pr.Request!.Command);
        Assert.Equal("K", pr.Request.Options?["sr"]);
        Assert.Equal("67", pr.Request.Options?["sr-scale"]);

        var missingOpts = PipeCommand.Parse(["dlss", "preset", "Control"]);
        Assert.NotNull(missingOpts.Error);

        Assert.Equal("dlss-versions", PipeCommand.Parse(["dlss", "versions"]).Request!.Command);
        var sw = PipeCommand.Parse(["dlss", "swap", "Control", "--sr", "latest"]);
        Assert.Null(sw.Error);
        Assert.Equal("dlss-swap", sw.Request!.Command);
        Assert.Equal("latest", sw.Request.Options?["sr"]);

        var shSel = PipeCommand.Parse(["shaders", "select", "--add", "Lilium,NiceGuyShaders"]);
        Assert.Null(shSel.Error);
        Assert.Equal("shaders-select", shSel.Request!.Command);
        Assert.Equal("Lilium,NiceGuyShaders", shSel.Request.Options?["add"]);

        var drv = PipeCommand.Parse(["driver-settings", "Control", "--fps", "120", "--low-latency", "Ultra"]);
        Assert.Null(drv.Error);
        Assert.Equal("driver-settings", drv.Request!.Command);
        Assert.Equal("120", drv.Request.Options?["fps"]);
        Assert.Equal("Ultra", drv.Request.Options?["low-latency"]);

        Assert.Equal("settings-get", PipeCommand.Parse(["settings"]).Request!.Command);
        var sSet = PipeCommand.Parse(["settings", "set", "--language", "fr", "--restart"]);
        Assert.Null(sSet.Error);
        Assert.Equal("settings-set", sSet.Request!.Command);
        Assert.Equal("fr", sSet.Request.Options?["language"]);
        Assert.Equal("true", sSet.Request.Options?["restart"]);
    }

    [Fact]
    public void Parse_Shaders_DisplayMode_Driver_GameConfig()
    {
        Assert.Equal("shaders-list", PipeCommand.Parse(["shaders", "list"]).Request!.Command);
        Assert.Equal("shaders-deploy", PipeCommand.Parse(["shaders", "deploy", "Control"]).Request!.Command);
        Assert.Equal("display-mode-list", PipeCommand.Parse(["display-mode", "list"]).Request!.Command);

        var dmAll = PipeCommand.Parse(["display-mode", "set", "TV HDR"]);
        Assert.Equal("display-mode-set", dmAll.Request!.Command);
        Assert.Equal("TV HDR", dmAll.Request.Value);
        Assert.Null(dmAll.Request.Game);

        var dmOne = PipeCommand.Parse(["display-mode", "set", "Off", "Control"]);
        Assert.Equal("display-mode-set", dmOne.Request!.Command);
        Assert.Equal("Off", dmOne.Request.Value);
        Assert.Equal("Control", dmOne.Request.Game);

        Assert.Equal("driver-status", PipeCommand.Parse(["driver", "status"]).Request!.Command);
        Assert.Equal("driver-check", PipeCommand.Parse(["driver", "check"]).Request!.Command);

        Assert.Equal("game-hide", PipeCommand.Parse(["game", "hide", "Control"]).Request!.Command);
        Assert.Equal("game-unhide", PipeCommand.Parse(["game", "unhide", "Control"]).Request!.Command);
        Assert.Equal("game-pin", PipeCommand.Parse(["game", "pin", "Control"]).Request!.Command);
        Assert.Equal("game-unpin", PipeCommand.Parse(["game", "unpin", "Control"]).Request!.Command);

        var setArgs = PipeCommand.Parse(["game", "launch-args", "Control", "--set", "-dx12"]);
        Assert.Equal("game-launch-args", setArgs.Request!.Command);
        Assert.Equal("-dx12", setArgs.Request.Value);

        var clearArgs = PipeCommand.Parse(["game", "launch-args", "Control", "--clear"]);
        Assert.Equal("game-launch-args", clearArgs.Request!.Command);
        Assert.Equal("true", clearArgs.Request.Options?["clear"]);
    }

    [Fact]
    public void ResolvePreset_MatchesShortLetter_FullName_Latest_AndNumbers()
    {
        var table = new (string Name, uint Value)[]
        {
            ("Default", 0),
            ("Preset E", 5),
            ("Preset K", 11),
            ("NVIDIA Recommended", 0x00FFFFFF),
        };

        Assert.Equal(0u, ControlCommands.ResolvePreset(table, "Default")?.Value);
        Assert.Equal(11u, ControlCommands.ResolvePreset(table, "K")?.Value);
        Assert.Equal(11u, ControlCommands.ResolvePreset(table, "preset k")?.Value);
        Assert.Equal(5u, ControlCommands.ResolvePreset(table, "E")?.Value);
        Assert.Equal(0x00FFFFFFu, ControlCommands.ResolvePreset(table, "latest")?.Value);
        Assert.Equal(11u, ControlCommands.ResolvePreset(table, "0x0B")?.Value);
        Assert.Equal(11u, ControlCommands.ResolvePreset(table, "11")?.Value);
        Assert.Null(ControlCommands.ResolvePreset(table, "not-a-preset"));
    }

    [Fact]
    public async Task McpServer_Initialize_ToolsList_AndToolCall()
    {
        Task<cli::RenoDXCommander.Services.ControlReply?> FakeSend(cli::RenoDXCommander.Services.ControlRequest req, TimeSpan _)
            => Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(
                cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject
                {
                    ["echoCommand"] = req.Command,
                    ["echoGame"] = req.Game,
                }));

        var init = await McpServer.HandleMessageAsync(
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize" }, FakeSend);
        Assert.NotNull(init);
        Assert.Equal(McpServer.ProtocolVersion, init!["result"]!["protocolVersion"]!.GetValue<string>());

        // Notifications return null
        var notif = await McpServer.HandleMessageAsync(
            new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }, FakeSend);
        Assert.Null(notif);

        // tools/list returns all 20 tools
        var list = await McpServer.HandleMessageAsync(
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list" }, FakeSend);
        var tools = list!["result"]!["tools"]!.AsArray();
        Assert.True(tools.Count >= 20);

        // tools/call routes to pipe
        var call = await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_launch_game",
                ["arguments"] = new JsonObject { ["game"] = "Control" },
            },
        }, FakeSend);
        Assert.False(call!["result"]!["isError"]!.GetValue<bool>());
        var text = call["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("\"echoCommand\":\"launch\"", text);
        Assert.Contains("\"echoGame\":\"Control\"", text);

        // Missing required argument returns isError: true
        var bad = await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 4,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_launch_game",
                ["arguments"] = new JsonObject(),
            },
        }, FakeSend);
        Assert.True(bad!["result"]!["isError"]!.GetValue<bool>());

        // Unknown method returns JSON-RPC -32601
        var unknown = await McpServer.HandleMessageAsync(
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 5, ["method"] = "nope/unknown" }, FakeSend);
        Assert.Equal(-32601, unknown!["error"]!["code"]!.GetValue<int>());
    }
}
