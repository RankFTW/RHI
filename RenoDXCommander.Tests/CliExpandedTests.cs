extern alias cli;

using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class CliExpandedTests
{
    [Fact]
    public async Task RecommendedMods_CliAndMcp()
    {
        Assert.Equal("recommended-list", PipeCommand.Parse(["recommended", "list", "Game"]).Request!.Command);
        Assert.NotNull(PipeCommand.Parse(["recommended", "install", "Game"]).Error);
        var request = PipeCommand.Parse(["recommended", "update", "mod", "Game", "--store", "Steam", "--force"]).Request!;
        Assert.Equal("recommended-update", request.Command);
        Assert.Equal("mod", request.Component);
        Assert.Equal("Steam", request.Store);
        Assert.True(ControlCommands.OptFlag(request.Options, "force"));
        cli::RenoDXCommander.Services.ControlRequest? captured = null;
        await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_recommended_mods",
                ["arguments"] = new JsonObject { ["game"] = "Game", ["action"] = "uninstall", ["id"] = "mod" }
            }
        }, (req, _) =>
        {
            captured = req;
            return Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject()));
        });
        Assert.Equal("recommended-uninstall", captured!.Command);
        Assert.Equal("mod", captured.Component);
    }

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

    [Fact]
    public async Task ParseAndMcp_InstallForce_AndDriverSettingsFgMode()
    {
        var cliForce = PipeCommand.Parse(["install", "relimiter", "Halo: Campaign Evolved", "--store", "Xbox", "--force"]);
        Assert.Null(cliForce.Error);
        Assert.Equal("install", cliForce.Request!.Command);
        Assert.Equal("relimiter", cliForce.Request.Component);
        Assert.Equal("Halo: Campaign Evolved", cliForce.Request.Game);
        Assert.Equal("Xbox", cliForce.Request.Store);
        Assert.Equal("true", cliForce.Request.Options?["force"]);

        var cliFg = PipeCommand.Parse(["driver-settings", "Halo: Campaign Evolved", "--fg-mode", "Fixed"]);
        Assert.Null(cliFg.Error);
        Assert.Equal("driver-settings", cliFg.Request!.Command);
        Assert.Equal("Fixed", cliFg.Request.Options?["fg-mode"]);

        cli::RenoDXCommander.Services.ControlRequest? captured = null;
        Task<cli::RenoDXCommander.Services.ControlReply?> CaptureSend(cli::RenoDXCommander.Services.ControlRequest req, TimeSpan _)
        {
            captured = req;
            return Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(
                cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject { ["ok"] = true }));
        }

        var mcpInstall = await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 10,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_install",
                ["arguments"] = new JsonObject { ["component"] = "relimiter", ["game"] = "Halo", ["force"] = true },
            },
        }, CaptureSend);
        Assert.False(mcpInstall!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal("install", captured!.Command);
        Assert.Equal("true", captured.Options?["force"]);

        var mcpFg = await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 11,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_driver_settings",
                ["arguments"] = new JsonObject { ["game"] = "Halo", ["fg-mode"] = "Default" },
            },
        }, CaptureSend);
        Assert.False(mcpFg!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal("driver-settings", captured!.Command);
        Assert.Equal("Default", captured.Options?["fg-mode"]);
    }

    [Fact]
    public void BackgroundFps_ParsesOnCliAndMcp_AndValidates()
    {
        var drv = PipeCommand.Parse(["driver-settings", "Control", "--bg-fps", "global"]);
        Assert.Null(drv.Error);
        Assert.Equal("global", drv.Request!.Options?["bg-fps"]);

        var set = PipeCommand.Parse(["settings", "set", "--global-bg-fps", "30"]);
        Assert.Null(set.Error);
        Assert.Equal("settings-set", set.Request!.Command);
        Assert.Equal("30", set.Request.Options?["global-bg-fps"]);

        Assert.True(ControlCommands.TryParseBackgroundFps("global", allowGlobal: true, out var g));
        Assert.Null(g);
        Assert.False(ControlCommands.TryParseBackgroundFps("global", allowGlobal: false, out _));
        Assert.True(ControlCommands.TryParseBackgroundFps("Off", allowGlobal: false, out var off));
        Assert.Equal(0u, off);
        Assert.True(ControlCommands.TryParseBackgroundFps("0", allowGlobal: false, out var zero));
        Assert.Equal(0u, zero);
        Assert.True(ControlCommands.TryParseBackgroundFps(" 30 ", allowGlobal: true, out var thirty));
        Assert.Equal(30u, thirty);
        Assert.False(ControlCommands.TryParseBackgroundFps("4", allowGlobal: true, out _));
        Assert.False(ControlCommands.TryParseBackgroundFps("1001", allowGlobal: true, out _));
        Assert.False(ControlCommands.TryParseBackgroundFps("fast", allowGlobal: true, out _));
    }

    [Theory]
    [InlineData("auto", "auto")]
    [InlineData("WGC", "wgc")]
    [InlineData("dxgi", "dxgi")]
    public void CaptureMethod_CliPassesSupportedValuesAndControlRejectsInvalidOnes(string value, string expected)
    {
        var set = PipeCommand.Parse(["settings", "set", "--capture-method", value]);
        Assert.Null(set.Error);
        Assert.Equal("settings-set", set.Request!.Command);
        Assert.True(ControlCommands.TryParseCaptureMethod(set.Request.Options?["capture-method"], out var method));
        Assert.Equal(expected, method);
        Assert.False(ControlCommands.TryParseCaptureMethod("desktop", out _));
    }

    [Theory]
    [InlineData("performance", "Performance")]
    [InlineData("Balanced", "Balanced")]
    [InlineData("HighQuality", "HighQuality")]
    [InlineData("ULTRA", "Ultra")]
    [InlineData("sharing", "Sharing")]
    [InlineData("Custom", "Custom")]
    public void CapturePreset_CliPassesAllPresetsToControl(string value, string expected)
    {
        var set = PipeCommand.Parse(["settings", "set", "--capture-preset", value]);
        Assert.Null(set.Error);
        Assert.Equal("settings-set", set.Request!.Command);
        Assert.True(ControlCommands.TryParseCapturePreset(set.Request.Options?["capture-preset"], out var preset));
        Assert.Equal(expected, preset);
    }

    [Fact]
    public void CapturePreset_RejectsMissingOrUnknownNames()
    {
        Assert.NotNull(PipeCommand.Parse(["settings", "set", "--capture-preset"]).Error);
        Assert.NotNull(PipeCommand.Parse(["settings", "--capture-preset", "Ultra"]).Error);
        Assert.False(ControlCommands.TryParseCapturePreset(" ", out _));
        Assert.False(ControlCommands.TryParseCapturePreset("fastest", out _));
    }

    [Fact]
    public async Task CrcgiV5_QualityControlsValidateAndReachTheGame()
    {
        var cliRequest = PipeCommand.Parse(["reshade-settings", "Halo", "--crcgi-cascades", "8", "--crcgi-probe-density", "125"]);
        Assert.Null(cliRequest.Error);
        Assert.True(ControlCommands.TryParseCrcgiQuality(cliRequest.Request!.Options!, out var cascades, out var density));
        Assert.Equal(("8", "125"), (cascades, density));
        foreach (var invalid in new[] { "0", "9", "101", "175", "" })
            Assert.False(ControlCommands.TryParseCrcgiQuality(new Dictionary<string, string> { ["crcgi-probe-density"] = invalid }, out _, out _));
        Assert.False(ControlCommands.TryParseCrcgiQuality(new Dictionary<string, string> { ["crcgi-cascades"] = "9" }, out _, out _));

        cli::RenoDXCommander.Services.ControlRequest? captured = null;
        Task<cli::RenoDXCommander.Services.ControlReply?> Send(cli::RenoDXCommander.Services.ControlRequest r, TimeSpan _)
        {
            captured = r;
            return Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject()));
        }
        await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_reshade_settings",
                ["arguments"] = new JsonObject { ["game"] = "Halo", ["crcgi-cascades"] = "7", ["crcgi-probe-density"] = "default" },
            },
        }, Send);
        Assert.Equal("reshade-settings", captured!.Command);
        Assert.Equal("7", captured.Options?["crcgi-cascades"]);
        Assert.Equal("default", captured.Options?["crcgi-probe-density"]);
    }

    [Fact]
    public async Task BackgroundFpsAndCaptureSettings_Mcp_PassOptionsThrough()
    {
        cli::RenoDXCommander.Services.ControlRequest? captured = null;
        Task<cli::RenoDXCommander.Services.ControlReply?> Send(cli::RenoDXCommander.Services.ControlRequest r, TimeSpan _)
        {
            captured = r;
            return Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject()));
        }

        await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_driver_settings",
                ["arguments"] = new JsonObject { ["game"] = "Halo", ["bg-fps"] = "off" },
            },
        }, Send);
        Assert.Equal("off", captured!.Options?["bg-fps"]);

        await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_settings_set",
                ["arguments"] = new JsonObject { ["global-bg-fps"] = "20", ["capture-method"] = "dxgi", ["capture-preset"] = "Sharing" },
            },
        }, Send);
        Assert.Equal("settings-set", captured!.Command);
        Assert.Equal("20", captured.Options?["global-bg-fps"]);
        Assert.Equal("dxgi", captured.Options?["capture-method"]);
        Assert.Equal("Sharing", captured.Options?["capture-preset"]);
    }

    [Fact]
    public void ControlCommands_ActionMessage_NeedsConfirmation_AndComponentNote()
    {
        var card = new RenoDXCommander.ViewModels.GameCardViewModel
        {
            GameName = "Nobody Wants to Die",
            UlActionMessage = "ReLimiter failed: file locked",
            DcActionMessage = "DC failed",
            OsActionMessage = "OS failed",
            LumaActionMessage = "Luma failed",
            RsActionMessage = "RS failed",
            ActionMessage = "RDX failed",
        };
        Assert.Equal("ReLimiter failed: file locked", ControlCommands.ActionMessage(card, BackupComponents.ReLimiter));
        Assert.Equal("DC failed", ControlCommands.ActionMessage(card, BackupComponents.DisplayCommander));
        Assert.Equal("OS failed", ControlCommands.ActionMessage(card, BackupComponents.OptiScaler));
        Assert.Equal("Luma failed", ControlCommands.ActionMessage(card, BackupComponents.Luma));
        Assert.Equal("RS failed", ControlCommands.ActionMessage(card, BackupComponents.ReShade));
        Assert.Equal("RDX failed", ControlCommands.ActionMessage(card, BackupComponents.RenoDx));

        var reply = ControlErrors.NeedsConfirmation("dmfg_enabled", "DMFG is on");
        Assert.False(reply.Ok);
        Assert.Equal(ControlErrorCodes.NeedsConfirmation, reply.Error!.Code);
        Assert.Equal("dmfg_enabled", reply.Error.Reason);

        var compWithNote = ControlCommands.ComponentResult(card, BackupComponents.ReLimiter, (_, _) => true, changed: true, note: "ReLimiter v3 installed");
        Assert.Equal("ReLimiter v3 installed", compWithNote["note"]!.GetValue<string>());
    }

    [Fact]
    public async Task ParseAndMcp_BulkInstallAndBulkUninstall()
    {
        var cliAll = PipeCommand.Parse(["bulk-install", "relimiter", "--all", "--force", "--reinstall"]);
        Assert.Null(cliAll.Error);
        Assert.Equal("bulk-install", cliAll.Request!.Command);
        Assert.Equal("relimiter", cliAll.Request.Component);
        Assert.Equal("true", cliAll.Request.Options?["all"]);
        Assert.Equal("true", cliAll.Request.Options?["force"]);
        Assert.Equal("true", cliAll.Request.Options?["reinstall"]);
        Assert.Equal(TimeSpan.FromSeconds(1800), cliAll.Timeout);

        var cliGames = PipeCommand.Parse(["bulk-uninstall", "reshade", "--games", "Control;Cyberpunk 2077", "--store", "Steam"]);
        Assert.Null(cliGames.Error);
        Assert.Equal("bulk-uninstall", cliGames.Request!.Command);
        Assert.Equal("reshade", cliGames.Request.Component);
        Assert.Equal("Steam", cliGames.Request.Store);
        Assert.Equal("Control;Cyberpunk 2077", cliGames.Request.Options?["games"]);

        var cliMissing = PipeCommand.Parse(["bulk-install", "relimiter"]);
        Assert.NotNull(cliMissing.Error);

        cli::RenoDXCommander.Services.ControlRequest? captured = null;
        Task<cli::RenoDXCommander.Services.ControlReply?> CaptureSend(cli::RenoDXCommander.Services.ControlRequest req, TimeSpan _)
        {
            captured = req;
            return Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(
                cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject { ["total"] = 2, ["changed"] = 2 }));
        }

        var mcpBulkInstall = await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 20,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_bulk_install",
                ["arguments"] = new JsonObject
                {
                    ["component"] = "relimiter",
                    ["games"] = new JsonArray("Control", "Warhammer 40,000: Darktide"),
                    ["reinstall"] = true,
                },
            },
        }, CaptureSend);
        Assert.False(mcpBulkInstall!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal("bulk-install", captured!.Command);
        Assert.Equal("relimiter", captured.Component);
        Assert.Equal("true", captured.Options?["reinstall"]);
        Assert.Contains("Warhammer 40,000: Darktide", captured.Options?["games"]);

        var mcpBulkUninstall = await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 21,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "rhi_bulk_uninstall",
                ["arguments"] = new JsonObject { ["component"] = "relimiter", ["all"] = true },
            },
        }, CaptureSend);
        Assert.False(mcpBulkUninstall!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal("bulk-uninstall", captured!.Command);
        Assert.Equal("true", captured.Options?["all"]);
    }
}
