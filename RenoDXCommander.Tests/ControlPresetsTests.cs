extern alias cli;

using System.Text.Json.Nodes;
using cli::RHI.Cli;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;
using static RenoDXCommander.Services.ControlCommands;

namespace RenoDXCommander.Tests;

/// <summary>Parsing and rules for Tune presets, display mode values, layouts and MFG, what RHI.Cli / MCP send, and what purging keeps.</summary>
public class ControlPresetsTests
{
    // ── Values ───────────────────────────────────────────────────────────────

    [Fact]
    public void TryParseValues_ReadsLinesAndRefusesOthers()
    {
        Assert.True(TryParseValues("ReShade=on\nLaunchArgs=-a=b", out var values, out _));
        Assert.Equal([new("ReShade", "on"), new("LaunchArgs", "-a=b")], values);
        Assert.True(TryParseValues(null, out values, out _));
        Assert.Empty(values);
        Assert.False(TryParseValues("=on", out _, out var error));
        Assert.NotNull(error);
        Assert.False(TryParseValues("ReShade", out _, out _));
    }

    [Theory]
    [InlineData("K", "11")]
    [InlineData("preset k", "11")]
    [InlineData("11", "11")]
    [InlineData("Z", null)]
    [InlineData("", null)]
    public void ResolveChoice_TakesLettersLabelsAndValues(string raw, string? expected)
        => Assert.Equal(expected, ResolveChoice([("Default", "0"), ("Preset J", "10"), ("Preset K", "11")], raw));

    [Theory]
    [InlineData(TuneItemKeys.FpsLimit, "off", "0")]
    [InlineData(TuneItemKeys.FpsLimit, "Follow global", "global")]
    [InlineData(TuneItemKeys.FpsLimit, "138 FPS (144Hz VRR Cap)", "138")]
    [InlineData(TuneItemKeys.FpsLimit, "117", "117")]
    [InlineData(TuneItemKeys.FpsLimit, "90 FPS", "90")]
    [InlineData(TuneItemKeys.FpsLimit, "19", null)]
    [InlineData(TuneItemKeys.FpsLimit, "1001", null)]
    [InlineData(TuneItemKeys.FpsLimit, "Custom...", null)]
    [InlineData(TuneItemKeys.MfgDynamicTargetFps, "Max Refresh Rate", "16777216")]
    [InlineData(TuneItemKeys.MfgDynamicTargetFps, "431", "431")]
    [InlineData(TuneItemKeys.MfgDynamicTargetFps, "240 FPS", "240")]
    [InlineData(TuneItemKeys.MfgDynamicTargetFps, "fast", null)]
    [InlineData(TuneItemKeys.VSync, "117", null)] // only the FPS settings take a number of your own
    public void TuneFpsValues_TakeVrrCapsAndCustomNumbers(string key, string raw, string? expected)
        => Assert.Equal(expected, ParseItemValue(TuneItems.Get(key)!, raw).Value);

    [Theory]
    [InlineData("0", "0")]
    [InlineData("400", "400")]
    [InlineData("850", "850")]
    [InlineData("4000", "4000")]
    [InlineData("399", null)]
    [InlineData("4001", null)]
    public void NexusPeak_UsesDisplayModeRange(string raw, string? expected)
    {
        var item = FindItem(DisplayModeItems.All, DisplayModeItemKeys.NexusPeakNits)!;
        var parsed = ParseItemValue(item, raw);
        Assert.Equal(expected, parsed.Value);
        Assert.Equal(expected == null, parsed.Error != null);
    }

    [Fact]
    public async Task NexusPeak_UsesExistingCliAndMcpModeCommands()
    {
        var cli = Cli("display-mode", "custom", "Control", "--set", "NexusPeakNits=0");
        Assert.Equal("display-mode-custom", cli.Command);
        Assert.Equal("NexusPeakNits=0", cli.Options!["set"]);
        var mcp = await Mcp("rhi_display_mode_edit", new JsonObject
        {
            ["action"] = "custom", ["game"] = "Control",
            ["set"] = new JsonObject { ["NexusPeakNits"] = "850" },
        });
        Assert.False(mcp.IsError);
        Assert.Equal("display-mode-custom", mcp.Sent!.Command);
        Assert.Equal("NexusPeakNits=850", mcp.Sent.Options!["set"]);
    }

    [Fact]
    public void TuneFpsLists_MatchTheGamePage()
    {
        static IEnumerable<string> Values(string key) => TuneItems.Get(key)!.Choices!().Select(c => c.Value);
        Assert.Equal(DlssPresetService.FpsLimiterPresets.Where(o => o.Value != uint.MaxValue).Select(o => o.Value.ToString()),
                     Values(TuneItemKeys.FpsLimit).Skip(1));
        Assert.Equal(DlssPresetService.MfgTargetFpsCaps.Select(o => o.Fps.ToString()), Values(TuneItemKeys.MfgDynamicTargetFps).Skip(2));
        Assert.Equal("144 FPS", TuneItems.Get(TuneItemKeys.MfgDynamicTargetFps)!.Format("144")); // saved by an older version
        Assert.Contains("20-1000", ChoiceNames(TuneItems.Get(TuneItemKeys.FpsLimit)!));
    }

    [Theory]
    [InlineData("F12", 0x7B, false, false, false)]
    [InlineData("ctrl+Shift+f12", 0x7B, true, true, false)]
    [InlineData("Alt+0x24", 0x24, false, false, true)]
    public void ParseHotkey_ReadsModifiers(string raw, int vk, bool shift, bool ctrl, bool alt) => Assert.Equal((vk, shift, ctrl, alt), ParseHotkey(raw));

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("F1+F2")]
    [InlineData("Ctrl+")]
    [InlineData("0x11")]
    [InlineData("Bogus")]
    public void ParseHotkey_RefusesOthers(string raw) => Assert.Null(ParseHotkey(raw));

    // ── Multi Frame Generation ───────────────────────────────────────────────

    private static Dictionary<string, string> Opts(params string[] pairs)
        => pairs.Chunk(2).ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void ParseMfg_ReadsCountsAndTargets()
    {
        Assert.Equal(2u, ParseMfg(Opts("fg-count", "3x"), MfgFixed, MfgDefault).Change!.Count);
        Assert.Equal(0u, ParseMfg(Opts("fg-count", "app"), null, MfgFixed).Change!.Count); // the game is in Fixed already
        var dynamic = ParseMfg(Opts("fg-max", "6", "fg-target", "max"), MfgDynamic, MfgDefault).Change!;
        Assert.Equal((5u, MfgMaxRefresh), (dynamic.Max, dynamic.Target));
        Assert.Equal(117u, ParseMfg(Opts("fg-target", "117 fps"), null, MfgDynamic).Change!.Target);
        Assert.False(ParseMfg(null, null, MfgDefault).Change!.Any);
        Assert.Equal(("App-controlled", "3x", "Max refresh rate"), (MfgMultiplierName(0, "App-controlled"), MfgMultiplierName(2, ""), MfgTargetName(MfgMaxRefresh)));
    }

    [Theory]
    [InlineData("fg-count", "7x", MfgFixed)]
    [InlineData("fg-count", "3x", MfgDynamic)] // Fixed only
    [InlineData("fg-max", "2x", MfgDynamic)]   // Dynamic starts at 3x
    [InlineData("fg-max", "4x", MfgFixed)]     // Dynamic only
    [InlineData("fg-target", "5", MfgDynamic)]
    [InlineData("fg-target", "120", MfgDefault)]
    public void ParseMfg_RefusesWhatTheModeCantUse(string key, string value, uint mode)
    {
        var (change, error) = ParseMfg(Opts(key, value), null, mode);
        Assert.Null(change);
        Assert.NotNull(error);
    }

    // ── Tune presets ─────────────────────────────────────────────────────────

    private static readonly TuneLists Lists = new()
    {
        DllVersions = new Dictionary<string, IReadOnlyList<string>> { [nameof(TunePreset.DlssSr)] = ["310.5.3"] },
        OsDllNames = ["dxgi.dll", "winmm.dll"],
    };

    [Fact]
    public void ApplyTuneValue_ChangesOneSetting()
    {
        var preset = new TunePreset();
        Assert.Null(ApplyTuneValue(preset, "reshade", "on", Lists));
        Assert.Null(ApplyTuneValue(preset, "hdr-mod", "renodx", Lists));
        Assert.Null(ApplyTuneValue(preset, "DlssSr", "newest", Lists));
        Assert.True(preset.ReShade);
        Assert.Equal(TuneHdrMod.RenoDx, preset.HdrMod);
        Assert.Equal(TuneDll.Newest, preset.DlssSr);
        Assert.Null(ApplyTuneValue(preset, "DlssSr", "310.5.3", Lists));
        Assert.Equal("310.5.3", preset.DlssSr);
        Assert.Null(ApplyTuneValue(preset, "DlssSr", "", Lists)); // unset
        Assert.Equal("", preset.DlssSr);
    }

    [Fact]
    public void ApplyTuneValue_RefusesUnknownNamesAndValues()
    {
        var preset = new TunePreset();
        Assert.NotNull(ApplyTuneValue(preset, "Bogus", "on", Lists));
        Assert.NotNull(ApplyTuneValue(preset, "DlssSr", "1.2.3", Lists));
        Assert.NotNull(ApplyTuneValue(preset, "HdrMod", "bogus", Lists));
        Assert.Equal("", preset.DlssSr);
    }

    [Fact]
    public void TunedGame_KeepsItsNvidiaOverrideFlag()
    {
        var store = new TunePresetStore();
        store.SetGameState("Control|Steam", new TunedGameState { PresetId = "x", Dlls = { ["SR"] = new TunedDll { DriverOverride = true } } });
        Assert.True(store.GameState("Control|Steam")!.Dlls["SR"].DriverOverride);
    }

    // ── Display layouts ──────────────────────────────────────────────────────

    [Fact]
    public void ResolveLayout_ReadsWordsMonitorsAndSavedLayouts()
    {
        DisplayLayoutMonitor[] monitors = [new(@"\\?\a", "LG TV", true), new(@"\\?\b", "X36", true), new(@"\\?\c", "X36", false)];
        Assert.Equal(DisplayLayoutService.Clone, ResolveLayout("duplicate", monitors, []));
        Assert.Equal(DisplayLayoutService.OnlyPrefix + @"\\?\a", ResolveLayout("only lg tv", monitors, []));
        Assert.Null(ResolveLayout("only X36", monitors, [])); // two monitors share the name
        Assert.Equal(DisplayLayoutService.OnlyPrefix + @"\\?\c", ResolveLayout(@"only \\?\c", monitors, []));
        Assert.Equal(DisplayLayoutService.PrimaryPrefix + @"\\?\a", ResolveLayout("main LG TV", monitors, []));
        Assert.Equal(DisplayLayoutService.PrimaryPrefix + @"\\?\a", ResolveLayout("primary display lg tv", monitors, []));
        Assert.Null(ResolveLayout("main X36", monitors, [])); // two monitors share the name
        Assert.Null(ResolveLayout("sideways", monitors, []));
        Assert.Null(ResolveLayout("", monitors, []));
    }

    [Fact]
    public void FindColorProfile_IgnoresTheExtension()
    {
        Assert.Equal("My TV.icc", FindColorProfile(["My TV.icc", "sRGB.icm"], "my tv"));
        Assert.Null(FindColorProfile(["a.icc", "a.icm"], "a")); // which one?
        Assert.Null(FindColorProfile(["a.icc"], "b"));
    }

    // ── Purging ──────────────────────────────────────────────────────────────

    [Fact]
    public void PurgeStaging_KeepsShadersMetadataAndInstalledAddons()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi-purge-" + Guid.NewGuid().ToString("N"));
        string Put(params string[] parts)
        {
            var path = Path.Combine([root, .. parts]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "12345");
            return path;
        }
        try
        {
            string[] gone = [Put("DLSS", "310", "nvngx_dlss.dll"), Put("Streamline", "loose.txt"), Put("downloads", "renodx", "old.addon64"),
                             Put("downloads", "optiscaler", "os.7z"), Put("downloads", "marker")];
            string[] kept = [Put("downloads", "shaders", "pack.zip"), Put("downloads", "renodx", "Used.addon64"), Put("downloads", "renodx", "meta.json"),
                             Put("zerohook", "ZeroHook.exe"), Put("settings.json")];
            var result = StagingCleanup.PurgeStaging(root, Path.Combine(root, "downloads"), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "used.addon64" });
            Assert.All(gone, f => Assert.False(File.Exists(f), f));
            Assert.All(kept, f => Assert.True(File.Exists(f), f));
            Assert.Equal(new StagingCleanup.Result(5, 25, 0), result);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    // ── RHI.Cli ──────────────────────────────────────────────────────────────

    private static cli::RenoDXCommander.Services.ControlRequest Cli(params string[] args)
    {
        var command = PipeCommand.Parse(args);
        Assert.Null(command.Error);
        return command.Request!;
    }

    [Fact]
    public void Cli_Tune()
    {
        var tune = Cli("tune", "game", "Control", "--preset", "RHI Tuned", "--dry-run", "--store", "Epic");
        Assert.Equal(("tune", "Control", "Epic", "RHI Tuned", "true"), (tune.Command, tune.Game, tune.Store, tune.Options!["preset"], tune.Options["dry-run"]));
        var update = Cli("tune", "game", "Control", "--update");
        Assert.Equal(("tune", "Control", "true"), (update.Command, update.Game, update.Options!["update"]));
        Assert.Equal("untune", Cli("untune", "Control").Command);
        Assert.Equal("tune-options", Cli("tune", "options").Command);
        var edit = Cli("tune", "preset", "edit", "Mine", "--set", "ReShade=on", "--set", "DlssSr=Newest", "--unset", "HdrMod");
        Assert.Equal(("tune-preset", "edit", "Mine", "ReShade=on\nDlssSr=Newest", "HdrMod"),
                     (edit.Command, edit.Value, edit.Options!["preset"], edit.Options["set"], edit.Options["unset"]));
        Assert.Equal("Yours", Cli("tune", "preset", "rename", "Mine", "Yours").Options!["new-name"]);
        Assert.Equal("up", Cli("tune", "preset", "move", "Mine", "up").Options!["direction"]);
        Assert.NotNull(PipeCommand.Parse(["tune", "Control"]).Error);
        Assert.NotNull(PipeCommand.Parse(["tune", "preset", "rename", "Mine"]).Error);
        Assert.True(PipeCommand.Parse(["untune", "Control"]).Timeout > TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void Cli_Displays()
    {
        var add = Cli("display-mode", "add", "Desk", "--set", "Hdr=On");
        Assert.Equal(("display-mode-edit", "add", "Desk", "Hdr=On"), (add.Command, add.Value, add.Options!["mode"], add.Options["set"]));
        Assert.Equal("display-mode-set", Cli("display-mode", "set", "TV", "Control").Command); // as before
        Assert.Equal("true", Cli("display-mode", "custom", "Control", "--delete").Options!["delete"]);
        Assert.Equal("only LG TV", Cli("display-layout", "game", "Control", "only LG TV").Options!["layout"]);
        Assert.Null(Cli("display-layout", "game", "Control").Options);
        Assert.Equal("list", Cli("display-layout").Value);
        var profile = Cli("monitor", "color-profile", "X36", "X36.icm");
        Assert.Equal(("monitors", "X36", "X36.icm"), (profile.Command, profile.Options!["monitor"], profile.Options["color-profile"]));
        Assert.NotNull(PipeCommand.Parse(["display-mode", "bogus"]).Error);
    }

    [Fact]
    public void Cli_ToolsAndDriver()
    {
        var gyro = Cli("gyro4all", "install", "Control", "--dll-name", "version.dll");
        Assert.Equal(("gyro4all", "install", "Control", "version.dll"), (gyro.Command, gyro.Value, gyro.Game, gyro.Options!["dll-name"]));
        Assert.Equal("shaders-remove", Cli("shaders", "remove", "Control").Command);
        Assert.Equal("check", Cli("app-update").Value);
        Assert.Equal("stable", Cli("app-update", "stable", "--force").Value);
        Assert.Equal("nvidia-shaders", Cli("cache", "clear", "nvidia-shaders").Value);
        Assert.Equal("status", Cli("zerohook").Value);
        Assert.Equal("open", Cli("ultraplus-manager", "open").Value);
        Assert.Equal("4x", Cli("driver-settings", "Control", "--fg-mode", "Dynamic", "--fg-max", "4x").Options!["fg-max"]);
        Assert.Equal("true", Cli("driver-settings", "Control", "--reset").Options!["reset"]);
        foreach (var wrong in new[] { "gyro4all install", "gyro4all bogus Control", "cache clear", "zerohook bogus", "app-update bogus", "untune" })
            Assert.NotNull(PipeCommand.Parse(wrong.Split(' ')).Error);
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
    public async Task Mcp_SendsTheSameRequestsAsTheCli()
    {
        var (preset, _) = await Mcp("rhi_tune_presets", new JsonObject
        {
            ["action"] = "edit", ["preset"] = "Mine", ["set"] = new JsonObject { ["ReShade"] = true, ["DlssSr"] = "Newest" }, ["unset"] = new JsonArray("HdrMod", "DlssFg"),
        });
        Assert.Equal(("tune-preset", "edit", "ReShade=true\nDlssSr=Newest", "HdrMod;DlssFg"),
                     (preset!.Command, preset.Value, preset.Options!["set"], preset.Options["unset"]));
        Assert.Equal("tune-list", (await Mcp("rhi_tune_presets", new JsonObject())).Sent!.Command);
        Assert.Equal("true", (await Mcp("rhi_tune_game", new JsonObject { ["game"] = "Control", ["dry-run"] = true })).Sent!.Options!["dry-run"]);
        Assert.Equal("true", (await Mcp("rhi_tune_game", new JsonObject { ["game"] = "Control", ["update"] = true })).Sent!.Options!["update"]);
        Assert.Equal("untune", (await Mcp("rhi_tune_game", new JsonObject { ["game"] = "Control", ["action"] = "untune" })).Sent!.Command);
        Assert.Equal("display-mode-custom", (await Mcp("rhi_display_mode_edit", new JsonObject { ["action"] = "custom", ["game"] = "Control" })).Sent!.Command);
        Assert.Equal(("display-layout", "default"), (await Mcp("rhi_display_layout", new JsonObject { ["action"] = "default", ["layout"] = "extend" })).Sent is { } l ? (l.Command, l.Value) : default);
        Assert.Equal("monitors", (await Mcp("rhi_monitors", new JsonObject())).Sent!.Command);
        Assert.Equal("status", (await Mcp("rhi_gyro4all", new JsonObject { ["game"] = "Control" })).Sent!.Value);
        Assert.Equal("staging", (await Mcp("rhi_cache_clear", new JsonObject { ["cache"] = "staging" })).Sent!.Value);
        Assert.Equal("shaders-remove", (await Mcp("rhi_shaders_remove", new JsonObject { ["game"] = "Control" })).Sent!.Command);
        Assert.Equal("check", (await Mcp("rhi_app_update", new JsonObject())).Sent!.Value);
        Assert.Equal("zerohook", (await Mcp("rhi_zerohook", new JsonObject())).Sent!.Command);
        Assert.Equal("ultraplus-manager", (await Mcp("rhi_ultraplus_manager", new JsonObject())).Sent!.Command);
        var (driver, _) = await Mcp("rhi_driver_settings", new JsonObject { ["game"] = "Control", ["fg-target"] = 120, ["reset"] = false });
        Assert.Equal("120", driver!.Options!["fg-target"]);
        Assert.False(driver.Options.ContainsKey("reset"));
    }

    [Fact]
    public async Task Mcp_MissingArgumentsSendNothing()
    {
        foreach (var (tool, args) in new (string, JsonObject)[]
        {
            ("rhi_tune_presets", new() { ["action"] = "delete" }),
            ("rhi_tune_game", new()),
            ("rhi_display_mode_edit", new() { ["action"] = "add" }),
            ("rhi_display_mode_edit", new()),
            ("rhi_display_layout", new() { ["action"] = "save" }),
            ("rhi_gyro4all", new()),
            ("rhi_cache_clear", new()),
            ("rhi_shaders_remove", new()),
        })
        {
            var (sent, isError) = await Mcp(tool, args);
            Assert.Null(sent);
            Assert.True(isError);
        }
    }
}
