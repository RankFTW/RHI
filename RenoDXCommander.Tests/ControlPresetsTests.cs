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
    public async Task Gamma_MonitorCliAndMcpUseTheSameSettings()
    {
        var read = Cli("monitor", "gamma", "DISPLAY1");
        Assert.Equal("monitors", read.Command);
        Assert.False(HasGammaOptions(read.Options));
        Assert.NotNull(PipeCommand.Parse(["monitor", "gamma", "--sdr-gamma", "on"]).Error);
        Assert.NotNull(PipeCommand.Parse(["monitor", "list", "--sdr-gamma", "on"]).Error);
        var cliOptions = Cli("monitor", "gamma", "DISPLAY1", "--sdr-gamma", "on", "--gamma", "2.4",
            "--black-floor", "0.1", "--pause-for-hdr", "off", "--restore-on-exit", "off").Options!;
        var mcp = await Mcp("rhi_monitors", new JsonObject
        {
            ["monitor"] = "DISPLAY1", ["sdr-gamma"] = true, ["gamma"] = 2.4, ["black-floor"] = 0.1,
            ["pause-for-hdr"] = false, ["restore-on-exit"] = false,
        });
        foreach (var options in new[] { cliOptions, mcp.Sent!.Options! })
        {
            Assert.Equal("DISPLAY1", options["monitor"]);
            Assert.True(HasGammaOptions(options));
            Assert.True(TryParseGammaOptions(options, new GammaOptions(), out var parsed, out _));
            Assert.True(parsed.Enabled);
            Assert.Equal(2.4, parsed.Gamma);
            Assert.Equal(0.1, parsed.BlackFloor);
            Assert.False(parsed.PauseForHdr);
            Assert.False(parsed.RestoreOnExit);
            Assert.True(TryParseGammaOptions(new Dictionary<string, string> { ["sdr-gamma"] = "off" }, parsed, out var disabled, out _));
            Assert.Equal(parsed with { Enabled = false }, disabled);
        }
    }

    [Theory]
    [InlineData(80)]
    [InlineData(203)]
    [InlineData(480)]
    public async Task PaperWhite_CliAndMcpSelectManualAndKeepOtherSettings(int nits)
    {
        var cli = Cli("monitor", "gamma", "DISPLAY1", "--paper-white", nits.ToString()).Options!;
        var mcp = await Mcp("rhi_monitors", new JsonObject
        {
            ["monitor"] = "DISPLAY1", ["paper-white"] = nits, ["follow-windows"] = false,
        });
        var original = new GammaOptions(Gamma: 2.4, BoostStrength: 76);
        foreach (var options in new[] { cli, mcp.Sent!.Options! })
        {
            Assert.True(HasGammaOptions(options));
            Assert.True(HasPaperWhiteOptions(options));
            Assert.False(HasProfileOptions(options));
            Assert.True(TryParseGammaOptions(options, original, out var parsed, out _));
            Assert.Equal(original with { FollowWindows = false, PaperWhite = nits }, parsed);
            Assert.False(parsed.AnyEnabled);
            var follow = Cli("monitor", "gamma", "DISPLAY1", "--follow-windows", "on").Options!;
            Assert.True(HasGammaOptions(follow));
            Assert.True(TryParseGammaOptions(follow, parsed, out var automatic, out _));
            Assert.Equal(parsed with { FollowWindows = true }, automatic);
            var read = GammaResult(automatic, new GammaStatus("Off", WindowsWhiteNits: 176.08));
            Assert.True(read["followWindows"]!.GetValue<bool>());
            Assert.Equal(nits, read["paperWhite"]!.GetValue<int>());
            Assert.Equal("Windows", read["paperWhiteState"]!.GetValue<string>());
            Assert.Equal(176.08, read["windowsWhiteNits"]!.GetValue<double>());
            var reuse = Cli("monitor", "gamma", "DISPLAY1", "--follow-windows", "off", "--sdr-gamma", "on").Options!;
            Assert.True(HasProfileOptions(reuse));
            Assert.True(TryParseGammaOptions(reuse, automatic, out var manual, out _));
            Assert.Equal(parsed with { Enabled = true }, manual);
        }
    }

    [Fact]
    public async Task PaperWhite_RejectsContradictoryInputsAndWrongCommands()
    {
        Assert.NotNull(PipeCommand.Parse(["monitor", "list", "--paper-white", "220"]).Error);
        Assert.NotNull(PipeCommand.Parse(["game", "overrides", "Test", "--follow-windows", "off"]).Error);
        var mcp = await Mcp("rhi_monitors", new JsonObject
        {
            ["monitor"] = "DISPLAY1", ["paper-white"] = 220, ["follow-windows"] = true,
        });
        var current = new GammaOptions(Enabled: true);
        Assert.False(TryParseGammaOptions(mcp.Sent!.Options!, current, out var parsed, out var error));
        Assert.Equal(current, parsed);
        Assert.NotEmpty(error);
    }

    [Fact]
    public async Task DesktopBoost_CliAndMcpAgreeAndPreserveGammaSettings()
    {
        Assert.NotNull(PipeCommand.Parse(["monitor", "list", "--eotf-boost", "on"]).Error);
        var cliOptions = Cli("monitor", "gamma", "DISPLAY1", "--eotf-boost", "on", "--boost-strength", "70",
            "--boost-peak", "1300", "--boost-roll-off", "off").Options!;
        var mcp = await Mcp("rhi_monitors", new JsonObject
        {
            ["monitor"] = "DISPLAY1", ["eotf-boost"] = true, ["boost-strength"] = 70,
            ["boost-peak"] = 1300, ["boost-roll-off"] = false,
        });
        var original = new GammaOptions(Gamma: 2.4, PauseForHdr: false, RestoreOnExit: false);
        Assert.False(original.AnyEnabled);
        foreach (var options in new[] { cliOptions, mcp.Sent!.Options! })
        {
            Assert.True(HasGammaOptions(options));
            Assert.True(TryParseGammaOptions(options, original, out var parsed, out _));
            Assert.Equal(original with { EotfBoost = true, BoostStrength = 70, BoostPeak = 1300, BoostRollOff = false }, parsed);
            Assert.True(parsed.AnyEnabled);
            var gamma = new Dictionary<string, string> { ["sdr-gamma"] = "on" };
            Assert.True(TryParseGammaOptions(gamma, parsed, out var both, out _));
            Assert.Equal(parsed with { Enabled = true }, both);
            var result = GammaResult(both, new GammaStatus("GammaOnly", 200));
            Assert.Equal("GammaOnly", result["state"]!.GetValue<string>());
            Assert.True(result["eotfBoost"]!.GetValue<bool>());
            Assert.Equal(70, result["boostStrength"]!.GetValue<int>());
            Assert.Equal(1300, result["boostPeak"]!.GetValue<int>());
            Assert.False(result["boostRollOff"]!.GetValue<bool>());
            var off = new Dictionary<string, string> { ["eotf-boost"] = "off" };
            Assert.True(TryParseGammaOptions(off, both, out var gammaOnly, out _));
            Assert.Equal(both with { EotfBoost = false }, gammaOnly);
        }
    }

    [Theory]
    [InlineData("boost-strength", "0")]
    [InlineData("boost-strength", "100")]
    [InlineData("boost-peak", "0")]
    [InlineData("boost-peak", "80")]
    [InlineData("boost-peak", "10000")]
    [InlineData("boost-roll-off", "off")]
    [InlineData("eotf-boost", "on")]
    public void DesktopBoost_RecognisesEachSwitchIndependently(string key, string value)
    {
        var request = Cli("monitor", "gamma", "DISPLAY1", "--" + key, value);
        Assert.True(HasGammaOptions(request.Options));
        Assert.True(TryParseGammaOptions(request.Options!, new GammaOptions(), out _, out _));
    }

    [Theory]
    [InlineData("paper-white", "79")]
    [InlineData("paper-white", "481")]
    [InlineData("paper-white", "203.5")]
    [InlineData("paper-white", "")]
    [InlineData("follow-windows", "sometimes")]
    [InlineData("eotf-boost", "sometimes")]
    [InlineData("boost-roll-off", "maybe")]
    [InlineData("boost-peak", "79")]
    [InlineData("boost-peak", "10001")]
    [InlineData("boost-peak", "900.5")]
    [InlineData("boost-strength", "-1")]
    [InlineData("boost-strength", "101")]
    [InlineData("boost-strength", "50.5")]
    [InlineData("gamma", "2.3")]
    [InlineData("gamma", "2,2")]
    [InlineData("black-floor", "-1")]
    [InlineData("black-floor", "1.01")]
    [InlineData("black-floor", "NaN")]
    [InlineData("pause-for-hdr", "sometimes")]
    [InlineData("restore-on-exit", "")]
    public void Gamma_InvalidOptionRejectsEntireChange(string key, string value)
    {
        var options = new Dictionary<string, string> { ["sdr-gamma"] = "on", [key] = value };
        var original = new GammaOptions();
        Assert.False(TryParseGammaOptions(options, original, out var result, out var error));
        Assert.NotEmpty(error);
        Assert.Equal(original, result);
    }

    [Fact]
    public void Gamma_RefusesUnidentifiedOrClonedDisplays()
    {
        var target = new HdrToggleService.MonitorTarget("DISPLAY1", "LG TV", 1, 0, 1, true, false, 60, 0, "monitor-a");
        var other = target with { GdiName = "DISPLAY2", DevicePath = "monitor-b", TargetId = 2, SourceId = 1 };
        Assert.True(CanAdjustGamma(target, [target, other]));
        Assert.False(CanAdjustGamma(target, [target, other with { GdiName = "DISPLAY1" }]));
        Assert.False(CanAdjustGamma(target, [target, other with { SourceId = 0 }]));
        Assert.False(CanAdjustGamma(target, [target, other with { DevicePath = "MONITOR-A" }]));
        var unidentified = target with { DevicePath = "" };
        Assert.False(CanAdjustGamma(unidentified, [unidentified]));
        var sdr = target with { HdrSupported = false };
        Assert.False(CanAdjustGamma(sdr, [sdr]));
    }

    [Fact]
    public async Task Gamma_GameOverridePreservesStoreAndRequiresKnownValue()
    {
        var cliGame = Cli("game", "overrides", "Control", "--store", "Steam", "--gamma-override", "never");
        var mcpGame = (await Mcp("rhi_game_overrides", new JsonObject
            { ["game"] = "Control", ["store"] = "Steam", ["gamma-override"] = "never" })).Sent!;
        foreach (var game in new[] { cliGame, mcpGame })
        {
            Assert.Equal("Steam", game.Store);
            Assert.Equal("Never", ParseGammaOverride(game.Options!["gamma-override"]));
        }
        Assert.Equal("Always", ParseGammaOverride("ALWAYS"));
        Assert.Equal("Auto", ParseGammaOverride("auto"));
        Assert.Null(ParseGammaOverride("on"));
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
        var stick = Cli("anti-deadzone", "install", "Control", "--dll-name", "version.dll", "--left", "14", "--right-buffer", "2");
        Assert.Equal(("anti-deadzone", "install", "Control", "14", "2"), (stick.Command, stick.Value, stick.Game, stick.Options!["left"], stick.Options["right-buffer"]));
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
        var stick = (await Mcp("rhi_anti_deadzone", new JsonObject { ["game"] = "Control", ["action"] = "set", ["left"] = 13, ["enabled"] = false })).Sent!;
        Assert.Equal("anti-deadzone", stick.Command);
        Assert.Equal("13", stick.Options!["left"]);
        Assert.Equal("false", stick.Options["enabled"].ToLowerInvariant());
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
            ("rhi_anti_deadzone", new()),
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
