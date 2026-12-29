extern alias cli;

using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;
using static RenoDXCommander.Services.ControlCommands;

namespace RenoDXCommander.Tests;

/// <summary>Parsing and rules for the game setup commands (settings files, channels, overrides) and how RHI.Cli / MCP send them.</summary>
public class ControlSettingsTests
{
    // ── Rules ────────────────────────────────────────────────────────────────

    [Fact]
    public void Refusal_GamesThatCantUseReFrameworkOrDofFix()
    {
        var card = new GameCardViewModel { GameName = "Control", Source = "Steam", InstallPath = @"C:\Games\Control" };
        var clear = new RefusalContext(false, true, false);
        Assert.Equal(ControlErrorCodes.Refused, Refusal(card, BackupComponents.ReFramework, true, clear)?.Error?.Code);
        Assert.Equal(ControlErrorCodes.Refused, Refusal(card, BackupComponents.DofFix, true, clear)?.Error?.Code);
        Assert.Null(Refusal(card, BackupComponents.ReFramework, installing: false, clear));
    }

    [Fact]
    public void SlidersBlocked_NeedsA64BitGameWithAMethod()
    {
        Assert.NotNull(SlidersBlocked(is32Bit: true, methodInstalled: true));
        Assert.NotNull(SlidersBlocked(is32Bit: false, methodInstalled: false));
        Assert.Null(SlidersBlocked(is32Bit: false, methodInstalled: true));
    }

    // ── Names ────────────────────────────────────────────────────────────────

    [Fact]
    public void MatchName_IgnoresSpellingButNeverGuesses()
    {
        Assert.Equal("SpecialK64.dll", MatchName(["SpecialK64.dll", "dxgi.dll"], "specialk64.DLL"));
        Assert.Equal("DLSS NR", MatchName(["Stable", "DLSS NR"], "dlss-nr"));
        Assert.Null(MatchName(["a-b.dll", "ab.dll"], "a_b.dll")); // two match
        Assert.Equal("ab.dll", MatchName(["a-b.dll", "ab.dll"], "AB.dll")); // exact wins
        Assert.Null(MatchName(["dxgi.dll"], ""));
        Assert.Null(MatchName(["dxgi.dll"], null));
        Assert.Null(MatchName(["dxgi.dll"], @"..\dxgi.exe"));
    }

    // ── Settings files ───────────────────────────────────────────────────────

    [Fact]
    public void ReadIni_SkipsCommentsAndKeepsTheFirstDuplicate()
    {
        var entries = ReadIni(["; note", "top=1", "[FrameLimiter]", "target_fps = 117 ; raw", "#x=1", "TARGET_FPS=60", "broken", "[Other]", "target_fps="]);
        Assert.Equal([new("", "top", "1"), new("FrameLimiter", "target_fps", "117 ; raw"), new("Other", "target_fps", "")], entries);
        Assert.Equal("117 ; raw", (string?)IniJson(entries)["FrameLimiter"]!["target_fps"]);
    }

    [Fact]
    public void TryParseAssignments_SplitsAtTheFirstEquals()
    {
        Assert.True(TryParseAssignments("FrameLimiter.target_fps=117\nA.B.C = x=y \nS.Empty=", out var list, out _));
        Assert.Equal([new("FrameLimiter.target_fps", "117"), new("A.B.C", "x=y"), new("S.Empty", "")], list);
    }

    [Theory]
    [InlineData("target_fps=117")]
    [InlineData("=117")]
    [InlineData("A.=1")]
    [InlineData(".B=1")]
    [InlineData("A.B")]
    [InlineData("A].B=1")]
    [InlineData("")]
    public void TryParseAssignments_RefusesAnythingElse(string raw)
    {
        Assert.False(TryParseAssignments(raw, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ResolveSetting_PrefersTheFilesOwnNames()
    {
        List<IniEntry> entries = [new("Frame.Gen", "Mode", "1"), new("App", "Key.One", "2")];
        Assert.Equal(("Frame.Gen", "Mode", true), ResolveSetting("frame.gen.MODE", entries));
        Assert.Equal(("App", "Key.One", true), ResolveSetting("App.Key.One", entries));
        Assert.Equal(("App.Key", "Two", false), ResolveSetting("App.Key.Two", entries));
    }

    // ── Channels and overrides ───────────────────────────────────────────────

    [Theory]
    [InlineData("stable", RsChannelKind.Stable, null)]
    [InlineData("No Addons", RsChannelKind.NoAddons, null)]
    [InlineData("legacy_no-addons", RsChannelKind.LegacyNoAddons, null)]
    [InlineData("6.3.3", RsChannelKind.Legacy, "6.3.3")]
    public void ParseRsChannel_ReadsChannelsAndVersions(string raw, RsChannelKind kind, string? version)
        => Assert.Equal((kind, version), ParseRsChannel(raw));

    [Theory]
    [InlineData("633")]
    [InlineData("newest")]
    [InlineData("")]
    public void ParseRsChannel_RefusesOthers(string raw) => Assert.Null(ParseRsChannel(raw));

    [Theory]
    [InlineData("dx12", "DirectX12")]
    [InlineData("D3D11", "DirectX11")]
    [InlineData("DirectX 9", "DirectX9")]
    [InlineData("vulkan", "Vulkan")]
    [InlineData("auto", "Auto")]
    [InlineData("metal", null)]
    public void ParseApi_MatchesTheDropdown(string raw, string? expected) => Assert.Equal(expected, ParseApi(raw, DetailPanelBuilder.ApiItems));

    [Theory]
    [InlineData("32", "32-bit")]
    [InlineData("x64", "64-bit")]
    [InlineData("auto", "Auto")]
    [InlineData("128", null)]
    public void ParseBitness_MatchesTheDropdown(string raw, string? expected) => Assert.Equal(expected, ParseBitness(raw));

    // ── RHI.Cli ──────────────────────────────────────────────────────────────

    private static cli::RenoDXCommander.Services.ControlRequest Cli(params string[] args)
    {
        var command = PipeCommand.Parse(args);
        Assert.Null(command.Error);
        return command.Request!;
    }

    [Fact]
    public void Cli_CustomDlls()
    {
        var install = Cli("custom-dll", "install", "SpecialK64.dll", "Control", "--as", "dxgi.dll", "--store", "Epic");
        Assert.Equal(("custom-dll-install", "SpecialK64.dll", "Control", "Epic", "dxgi.dll"),
                     (install.Command, install.Component, install.Game, install.Store, install.Options!["as"]));
        Assert.Equal("custom-dll-uninstall", Cli("custom-dll", "uninstall", "all", "Control").Command);
        Assert.Null(Cli("custom-dll", "list").Game);
        Assert.NotNull(PipeCommand.Parse(["custom-dll", "install", "SpecialK64.dll"]).Error);
    }

    [Fact]
    public void Cli_ComponentConfig_TakesSeveralSets()
    {
        var request = Cli("component-config", "relimiter", "Control", "--set", "A.b=1", "--set", "A.c=2");
        Assert.Equal("A.b=1\nA.c=2", request.Options!["set"]);
        Assert.Null(Cli("component-config", "hsf", "Control").Options);
        Assert.Equal("-x", Cli("game", "launch-args", "Control", "--set", "-x").Value); // --set still works there
    }

    [Theory]
    [InlineData("Bundled", "")]
    [InlineData("Latest", "Latest")]
    [InlineData("310.9.16", "310.9.16")]
    [InlineData("310.8.0", "310.8.0")]
    public async Task NexusSrChoice_ParsesExactAndRoutesCliAndMcp(string input, string expected)
    {
        Assert.True(ControlCommands.TryParseNrNexusSrSelection(input, ["310.9.16"], "310.8.0", out var choice));
        Assert.Equal(expected, choice);
        Assert.False(ControlCommands.TryParseNrNexusSrSelection("310.9", ["310.9.16"], "", out _));
        Assert.False(ControlCommands.TryParseNrNexusSrSelection("", ["310.9.16"], "", out _));
        var cli = Cli("component-config", "nr-nexus", "Control", "--sr-version", input);
        Assert.Equal(("component-config", "nr-nexus", "Control", input),
            (cli.Command, cli.Component, cli.Game, cli.Options!["sr-version"]));
        var (mcp, failed) = await Mcp("rhi_component_config", new JsonObject
        {
            ["component"] = "nr-nexus", ["game"] = "Control", ["sr-version"] = input
        });
        Assert.False(failed);
        Assert.Equal(cli.Options!["sr-version"], mcp!.Options!["sr-version"]);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("remove")]
    public async Task HsfAnr_RoutesCliAndMcp(string action)
    {
        var cli = Cli("component-config", "hsf", "Control", "--anr", action, "--force");
        Assert.Equal(("component-config", "hsf", "Control", action, "true"),
            (cli.Command, cli.Component, cli.Game, cli.Options!["anr"], cli.Options!["force"]));
        var (mcp, failed) = await Mcp("rhi_component_config", new JsonObject
        {
            ["component"] = "hsf", ["game"] = "Control", ["anr"] = action, ["force"] = true
        });
        Assert.False(failed);
        Assert.Equal(action, mcp!.Options!["anr"]);
    }

    [Fact]
    public void Cli_GameAndRefreshCommands()
    {
        var folder = Cli("game", "set-folder", "Control", @"D:\Games\Control", "--move-mods");
        Assert.Equal(("game-set-folder", @"D:\Games\Control", "true"), (folder.Command, folder.Value, folder.Options!["move-mods"]));
        Assert.Equal("true", Cli("game", "remove", "Control", "--uninstall-components").Options!["uninstall-components"]);
        var uninstall = Cli("game", "uninstall", "Control", "--keep-folder", "--ask-in-steam", "--force");
        Assert.Equal(("game-uninstall", "true", "true"), (uninstall.Command, uninstall.Options!["keep-folder"], uninstall.Options["force"]));
        Assert.Equal("true", uninstall.Options["ask-in-steam"]);
        Assert.Equal("dx12", Cli("game", "overrides", "Control", "--api", "dx12").Options!["api"]);
        Assert.Equal("game-reset-folder", Cli("game", "reset-folder", "Control").Command);
        Assert.Equal(("game-times", "Control"), (Cli("game", "times", "Control").Command, Cli("game", "times", "Control").Game));
        var info = Cli("game", "changes", "Control");
        Assert.Equal(("game-info", "Control", "changes"), (info.Command, info.Game, info.Options!["what"]));
        Assert.Equal(("game-notes", (string?)null), (Cli("game", "notes", "Control").Command, Cli("game", "notes", "Control").Value));
        Assert.Equal("door code 451", Cli("game", "notes", "Control", "--set", "door code 451").Value);
        Assert.Equal("true", Cli("game", "notes", "Control", "--clear").Options!["clear"]);
        Assert.Equal(("game-size", "Control"), (Cli("game", "size", "Control").Command, Cli("game", "size", "Control").Game));
        Assert.Equal("true", Cli("refresh", "--full").Options!["full"]);
        Assert.Equal("Control", Cli("refresh", "Control").Game);
        var oneGame = Cli("refresh", "Control", "--full");
        Assert.Equal(("Control", "true"), (oneGame.Game, oneGame.Options!["full"]));
        Assert.True(PipeCommand.Parse(["refresh"]).Timeout > TimeSpan.FromMinutes(10));
        Assert.NotNull(PipeCommand.Parse(["game", "set-folder", "Control"]).Error);
    }

    [Fact]
    public void Cli_ReShadeOptiScalerAndAddons()
    {
        var reshade = Cli("reshade-settings", "Control", "--channel", "legacy", "--legacy-version", "6.3.3", "--preset-shaders", "--presets", "A.ini;B.ini");
        Assert.Equal(("legacy", "6.3.3", "true", "A.ini;B.ini"),
                     (reshade.Options!["channel"], reshade.Options["legacy-version"], reshade.Options["preset-shaders"], reshade.Options["presets"]));
        Assert.Equal("Mine.ini", Cli("reshade-settings", "Control", "--ini", "Mine.ini").Options!["ini"]);
        Assert.Equal("true", Cli("optiscaler-settings", "Control", "--channel", "Nightly", "--reinstall").Options!["reinstall"]);
        Assert.Equal("off", Cli("addons", "Control", "--mode", "off").Options!["mode"]);
        Assert.Equal("reshade-write-all", Cli("reshade-write-all").Command);
    }

    // ── MCP ──────────────────────────────────────────────────────────────────

    private static async Task<(cli::RenoDXCommander.Services.ControlRequest? Sent, bool IsError)> Mcp(string tool, JsonObject args)
    {
        cli::RenoDXCommander.Services.ControlRequest? sent = null;
        var reply = await McpServer.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = args },
        }, (request, _) =>
        {
            sent = request;
            return Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(cli::RenoDXCommander.Services.ControlReply.Success(new JsonObject()));
        });
        return (sent, (bool)reply!["result"]!["isError"]!);
    }

    [Fact]
    public async Task Mcp_ComponentConfig_TakesAnObject()
    {
        var (sent, _) = await Mcp("rhi_component_config", new JsonObject
        {
            ["component"] = "relimiter", ["game"] = "Control",
            ["set"] = new JsonObject { ["FrameLimiter.target_fps"] = 117, ["A.b"] = "x\ny" },
        });
        Assert.Equal(("component-config", "relimiter", "Control"), (sent!.Command, sent.Component, sent.Game));
        Assert.Equal("FrameLimiter.target_fps=117\nA.b=x y", sent.Options!["set"]);
    }

    [Fact]
    public async Task Mcp_SendsTheSameRequestsAsTheCli()
    {
        var (dll, _) = await Mcp("rhi_custom_dlls", new JsonObject { ["action"] = "install", ["dll"] = "SpecialK64.dll", ["game"] = "Control", ["as"] = "dxgi.dll" });
        Assert.Equal(("custom-dll-install", "SpecialK64.dll", "dxgi.dll"), (dll!.Command, dll.Component, dll.Options!["as"]));

        var (reshade, _) = await Mcp("rhi_reshade_settings", new JsonObject { ["game"] = "Control", ["presets"] = new JsonArray("A.ini", "B.ini"), ["force"] = true });
        Assert.Equal(("A.ini;B.ini", "true"), (reshade!.Options!["presets"], reshade.Options["force"]));

        var (folder, _) = await Mcp("rhi_edit_game", new JsonObject { ["action"] = "set-folder", ["game"] = "Control", ["path"] = @"D:\Control", ["move-mods"] = true });
        Assert.Equal(("game-set-folder", @"D:\Control", "true"), (folder!.Command, folder.Value, folder.Options!["move-mods"]));

        var (gone, _) = await Mcp("rhi_edit_game", new JsonObject { ["action"] = "uninstall", ["game"] = "Control" });
        Assert.Equal("game-uninstall", gone!.Command);
        Assert.False(gone.Options?.ContainsKey("force") == true);

        Assert.Equal("refresh", (await Mcp("rhi_refresh", new JsonObject())).Sent!.Command);
        Assert.Equal("addons", (await Mcp("rhi_addons", new JsonObject { ["game"] = "Control" })).Sent!.Command);
        Assert.Equal("reshade-write-all", (await Mcp("rhi_reshade_write_all", new JsonObject())).Sent!.Command);
        Assert.Equal("optiscaler-settings", (await Mcp("rhi_optiscaler_settings", new JsonObject { ["game"] = "Control" })).Sent!.Command);
        Assert.Equal("64", (await Mcp("rhi_game_overrides", new JsonObject { ["game"] = "Control", ["bitness"] = 64 })).Sent!.Options!["bitness"]);
    }

    [Fact]
    public async Task Mcp_MissingArgumentsSendNothing()
    {
        foreach (var (tool, args) in new (string, JsonObject)[]
        {
            ("rhi_edit_game", new() { ["action"] = "set-folder", ["game"] = "Control" }),
            ("rhi_edit_game", new() { ["action"] = "delete", ["game"] = "Control" }),
            ("rhi_custom_dlls", new() { ["action"] = "install", ["dll"] = "x.dll" }),
            ("rhi_component_config", new() { ["game"] = "Control" }),
            ("rhi_game_info", new() { ["game"] = "Control", ["what"] = "everything" }),
            ("rhi_reshade_settings", new()),
        })
        {
            var (sent, isError) = await Mcp(tool, args);
            Assert.Null(sent);
            Assert.True(isError);
        }
    }

    [Fact]
    public async Task Mcp_ListsEachToolOnce()
    {
        var reply = await McpServer.HandleMessageAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/list" },
            (_, _) => Task.FromResult<cli::RenoDXCommander.Services.ControlReply?>(null));
        var names = reply!["result"]!["tools"]!.AsArray().Select(t => (string?)t!["name"]).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        foreach (var name in new[] { "rhi_refresh", "rhi_edit_game", "rhi_game_size", "rhi_game_times", "rhi_game_info", "rhi_game_notes", "rhi_game_overrides", "rhi_custom_dlls", "rhi_reshade_settings",
                                     "rhi_reshade_write_all", "rhi_optiscaler_settings", "rhi_addons", "rhi_component_config" })
            Assert.Contains(name, names);
    }
}
