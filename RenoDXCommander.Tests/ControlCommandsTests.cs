using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>What a control pipe request may do to a game (refusals, game lookup, components) and the JSON it gets back.</summary>
public class ControlCommandsTests
{
    private static readonly ControlCommands.RefusalContext Clear = new(TuneRunning: false, FolderFound: true, LumaWarningDismissed: false);

    private static GameCardViewModel Card(string name = "Cloudpunk", string store = "Steam", bool withMod = true) => new()
    {
        GameName = name,
        Source = store,
        InstallPath = @"C:\Games\" + name,
        Mod = withMod ? new GameMod { SnapshotUrl = "https://example.invalid/renodx-unityengine.addon64" } : null,
    };

    private static ControlRequest Request(string command, string? game = null, string? store = null, string? component = null)
        => new(ControlPipe.ProtocolVersion, command, game, store, component);

    private static string? Code(ControlReply? reply) => reply?.Error?.Code;

    private static bool Installed(GameCardViewModel card, string id) => id switch
    {
        BackupComponents.ReShade => card.IsRsInstalled,
        BackupComponents.RenoDx => card.IsRdxInstalled,
        _ => false,
    };

    // ── Refusal ──────────────────────────────────────────────────────────────

    [Fact]
    public void Refusal_LetsAnInstallWithAModAndAFolderThrough()
    {
        Assert.Null(ControlCommands.Refusal(Card(), BackupComponents.RenoDx, installing: true, Clear));
        Assert.Null(ControlCommands.Refusal(Card(), BackupComponents.ReShade, installing: true, Clear));
    }

    [Fact]
    public void Refusal_MissingFolder_IsRefusedBeforeAnythingRuns()
        => Assert.Equal(ControlErrorCodes.Refused,
                        Code(ControlCommands.Refusal(Card(), BackupComponents.ReShade, true, Clear with { FolderFound = false })));

    [Fact]
    public void Refusal_TuneRunningOrAnInstallInProgress_IsBusy()
    {
        Assert.Equal(ControlErrorCodes.Busy, Code(ControlCommands.Refusal(Card(), BackupComponents.ReShade, true, Clear with { TuneRunning = true })));
        var installing = Card();
        installing.RsIsInstalling = true;
        Assert.Equal(ControlErrorCodes.Busy, Code(ControlCommands.Refusal(installing, BackupComponents.RenoDx, false, Clear)));
    }

    [Fact]
    public void Refusal_RenoDxWithoutADownloadableMod_IsRefused()
    {
        Assert.Equal(ControlErrorCodes.Refused, Code(ControlCommands.Refusal(Card(withMod: false), BackupComponents.RenoDx, true, Clear)));

        var external = Card();
        external.IsExternalOnly = true;
        external.ExternalUrl = "https://www.nexusmods.com/example";
        var reply = ControlCommands.Refusal(external, BackupComponents.RenoDx, true, Clear);
        Assert.Equal(ControlErrorCodes.Refused, Code(reply));
        Assert.Equal("https://www.nexusmods.com/example", reply!.Error!.Hint);
    }

    [Fact]
    public void Refusal_RtxHdrOrAutoHdrOn_RefusesRenoDxButNotItsRemoval()
    {
        var rtx = Card();
        rtx.IsRtxHdrEnabled = true;
        var auto = Card();
        auto.IsAutoHdrEnabled = true;
        Assert.Equal(ControlErrorCodes.Refused, Code(ControlCommands.Refusal(rtx, BackupComponents.RenoDx, true, Clear)));
        Assert.Equal(ControlErrorCodes.Refused, Code(ControlCommands.Refusal(auto, BackupComponents.RenoDx, true, Clear)));
        Assert.Null(ControlCommands.Refusal(rtx, BackupComponents.RenoDx, installing: false, Clear));
    }

    [Fact]
    public void Refusal_RenoDxOnLuma_NeedsTheWarningDismissedInRhi()
    {
        var card = Card();
        card.LumaStatus = GameStatus.Installed;
        Assert.Equal(ControlErrorCodes.Refused, Code(ControlCommands.Refusal(card, BackupComponents.RenoDx, true, Clear)));
        Assert.Null(ControlCommands.Refusal(card, BackupComponents.RenoDx, true, Clear with { LumaWarningDismissed = true }));
    }

    [Fact]
    public void Refusal_ReShadeThatCameWithLuma_IsNotRemovedOnItsOwn()
    {
        var card = Card();
        card.LumaStatus = GameStatus.Installed; // RsStatus stays NotInstalled: ReShade is Luma's
        Assert.Equal(ControlErrorCodes.Refused, Code(ControlCommands.Refusal(card, BackupComponents.ReShade, false, Clear)));
    }

    [Fact]
    public void Refusal_VulkanReShade_CanBeInstalledAndRemoved()
    {
        var card = Card();
        card.GraphicsApi = GraphicsApiType.Vulkan;
        card.RsStatus = GameStatus.Installed;
        Assert.Null(ControlCommands.Refusal(card, BackupComponents.ReShade, installing: true, Clear));
        Assert.Null(ControlCommands.Refusal(card, BackupComponents.ReShade, installing: false, Clear));
    }

    [Fact]
    public void Refusal_EmulatorBundle_InstallsWithoutASnapshotButNotWithoutAMod()
    {
        var bundle = Card(withMod: false);
        bundle.IsEmulator = true;
        Assert.Equal(ControlErrorCodes.Refused, Code(ControlCommands.Refusal(bundle, BackupComponents.RenoDx, true, Clear)));

        bundle.Mod = new GameMod();
        Assert.Null(ControlCommands.Refusal(bundle, BackupComponents.RenoDx, installing: true, Clear));
    }

    [Fact]
    public void NothingToInstall_OnlyWhenInstalledAndCurrent()
    {
        var card = Card();
        Assert.False(ControlCommands.NothingToInstall(card, BackupComponents.ReShade, Installed));
        card.RsStatus = GameStatus.Installed;
        Assert.True(ControlCommands.NothingToInstall(card, BackupComponents.ReShade, Installed));
        card.RsStatus = GameStatus.UpdateAvailable;
        Assert.False(ControlCommands.NothingToInstall(card, BackupComponents.ReShade, Installed));
    }

    // ── Game lookup and components ───────────────────────────────────────────

    [Fact]
    public void FindGame_NeedsAName_AndAStoreWhenTheNameIsInTwo()
    {
        var cards = new[] { Card("Cyberpunk 2077", "Steam"), Card("Cyberpunk 2077", "GOG") };

        Assert.Equal(ControlErrorCodes.Usage, Code(ControlCommands.FindGame(cards, Request("status"), out _)));
        Assert.Equal(ControlErrorCodes.Ambiguous, Code(ControlCommands.FindGame(cards, Request("status", "cyberpunk 2077"), out _)));
        Assert.Null(ControlCommands.FindGame(cards, Request("status", "cyberpunk 2077", "GOG"), out var card));
        Assert.Equal("GOG", card.Source);
    }

    [Fact]
    public void FindGame_UnknownName_SuggestsCloseNames()
    {
        var reply = ControlCommands.FindGame(new[] { Card("Cloudpunk") }, Request("status", "cloud"), out _);
        Assert.Equal(ControlErrorCodes.NotFound, Code(reply));
        Assert.Contains("Cloudpunk (Steam)", reply!.Error!.Hint);
    }

    // ── Targets (what a request can name) ────────────────────────────────────

    [Theory]
    [InlineData("reshade", BackupComponents.ReShade)]
    [InlineData(" RenoDX ", BackupComponents.RenoDx)]
    [InlineData("display-commander", BackupComponents.DisplayCommander)]
    [InlineData("DisplayCommander", BackupComponents.DisplayCommander)]
    [InlineData("universal-mfg-unlocker", TuneExtraIds.UniversalMfg)]
    [InlineData("universal_mfg", TuneExtraIds.UniversalMfg)]
    [InlineData("UniversalMfg", TuneExtraIds.UniversalMfg)]
    [InlineData("mfg-unlock", TuneExtraIds.MfgUnlock)]
    [InlineData("dlssg-for-sm86", TuneExtraIds.Dlssg2030)]
    [InlineData("20-30-fg-unlock", TuneExtraIds.Dlssg2030)]
    [InlineData("20/30 FG Unlock", TuneExtraIds.Dlssg2030)]
    [InlineData("asi-loader", TuneExtraIds.AsiLoader)]
    [InlineData("ultimate-asi-loader", TuneExtraIds.AsiLoader)]
    [InlineData("HSF", TuneExtraIds.Hsf)]
    [InlineData("dxvk", TuneExtraIds.Dxvk)]
    [InlineData("re-framework", BackupComponents.ReFramework)]
    [InlineData("dof-fix", BackupComponents.DofFix)]
    [InlineData("Neural Sliders", ControlTargets.NeuralSlidersId)]
    [InlineData("reflex2warp", ControlTargets.Reflex2WarpId)]
    [InlineData("frobnicate", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Find_MatchesTheLabelOrRhisIdInAnySpelling(string? name, string? expectedAppId)
        => Assert.Equal(expectedAppId, ControlTargets.Find(name)?.AppId);

    [Fact]
    public void All_CoversTheRemovableComponentsAndEveryTuneExtra()
    {
        var components = ControlTargets.All.Where(t => t.Kind == ControlTargets.Kind.Component).Select(t => t.AppId);
        Assert.Equal(new[] { BackupComponents.ReShade, BackupComponents.RenoDx, BackupComponents.Luma, BackupComponents.ReLimiter,
                             BackupComponents.DisplayCommander, BackupComponents.OptiScaler,
                             BackupComponents.ReFramework, BackupComponents.DofFix }, components);
        Assert.Equal(TuneExtraIds.All, ControlTargets.All.Where(t => t.Kind == ControlTargets.Kind.Extra).Select(t => t.AppId));
    }

    [Fact]
    public void All_NoTwoTargetsShareANameOrAnAlias()
    {
        var names = ControlTargets.All.Select(t => t.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        var aliases = ControlTargets.All.SelectMany(t => t.Aliases).ToList();
        Assert.Equal(aliases.Count, aliases.Distinct().Count());
    }

    [Theory]
    [InlineData("Universal MFG Unlocker", "universal-mfg-unlocker")]
    [InlineData("20/30 FG Unlock", "20-30-fg-unlock")]
    [InlineData("dgVoodoo2", "dgvoodoo2")]
    [InlineData("RenoDX", "renodx")]
    [InlineData("  RE  Framework ", "re-framework")]
    public void Kebab_TurnsLabelsIntoNames(string label, string expected) => Assert.Equal(expected, ControlTargets.Kebab(label));

    [Fact]
    public void ReadOnlyComponents_IsEmptyNowEveryComponentCanBeRemoved() => Assert.Empty(ControlTargets.ReadOnlyComponents);

    [Fact]
    public void DescribeResult_ListsEveryTargetWithItsSpellings()
    {
        var targets = ControlCommands.DescribeResult()["targets"]!.AsArray();
        Assert.Equal(ControlTargets.All.Count, targets.Count);
        var umfg = targets.Single(t => (string?)t!["name"] == "universal-mfg-unlocker")!;
        Assert.Equal("extra", (string?)umfg["kind"]);
        Assert.Contains("universalmfg", umfg["aliases"]!.AsArray().Select(a => (string?)a));
    }

    [Theory]
    [InlineData("neural-rendering")]
    [InlineData("NeuralRendering")]
    [InlineData("neural_rendering")]
    public void NeuralRendering_IsATargetInAnySpelling(string name)
    {
        var target = ControlTargets.Find(name);
        Assert.NotNull(target);
        Assert.Equal(ControlTargets.Kind.NeuralRendering, target!.Kind);
        Assert.Equal("neural-rendering", target.Name);
    }

    [Fact]
    public void DescribeResult_ListsNeuralRenderingAndItsMethods()
    {
        var result = ControlCommands.DescribeResult();
        var nr = result["targets"]!.AsArray().Single(t => (string?)t!["name"] == "neural-rendering")!;
        Assert.Equal("neural-rendering", (string?)nr["kind"]);
        var methods = result["neuralRenderingMethods"]!.AsArray().Select(m => (string?)m!["name"]).ToList();
        Assert.Contains("gitc-uplift", methods);
        Assert.Equal(DetailPanelBuilder.TuneNrMethods.Count, methods.Count);
    }

    [Theory]
    [InlineData("gitc-uplift", "Uplift")]
    [InlineData("Uplift", "Uplift")]
    [InlineData("GITC Uplift", "Uplift")]
    [InlineData("shortfuse-dlss-tool", "ShortFuse")]
    [InlineData("dlss5-feeder", "Feeder")]
    [InlineData("nonsense", null)]
    [InlineData("", null)]
    public void FindNrMethod_MatchesLabelOrKey(string name, string? expected)
        => Assert.Equal(expected, ControlCommands.FindNrMethod(name, DetailPanelBuilder.TuneNrMethods));

    [Fact]
    public void NrResult_ReportsTheInstalledMethodAndBlockedOnes()
    {
        var state = new ControlCommands.NrState("Uplift", "2.1.0", "310.9.16", "Uplift", "Uplift", new[]
        {
            new ControlCommands.NrMethodState("Uplift", null),
            new ControlCommands.NrMethodState("ShortFuse", "Needs a 64-bit game"),
        });
        var json = ControlCommands.NrResult(state, changed: true, removedMethod: "Feeder");
        Assert.Equal("neural-rendering", (string?)json["id"]);
        Assert.True((bool)json["installed"]!);
        Assert.Equal("gitc-uplift", (string?)json["method"]);
        Assert.Equal("2.1.0", (string?)json["version"]);
        Assert.Equal("310.9.16", (string?)json["nrDllVersion"]);
        Assert.Equal("dlss5-feeder", (string?)json["replaced"]);
        var sf = json["methods"]!.AsArray().Single(m => (string?)m!["name"] == "shortfuse-dlss-tool")!;
        Assert.False((bool)sf["available"]!);
        Assert.Equal("Needs a 64-bit game", (string?)sf["blocked"]);
    }

    [Theory]
    [InlineData(true, true, "", true)]
    [InlineData(true, false, "", false)]
    [InlineData(false, true, "", false)]
    [InlineData(true, true, "dgvoodoo-dx11", false)]
    public void NexusNoopRequiresCompleteVerifiedInstallationAndNoRouteRequest(bool complete, bool verified, string route, bool expected)
    {
        var state = new ControlCommands.NrState(DetailPanelBuilder.NrMethodNrNexus, "2.3.0", "310.9.16",
            DetailPanelBuilder.NrMethodNrNexus, DetailPanelBuilder.NrMethodNrNexus, [],
            GraphicsDependency: new System.Text.Json.Nodes.JsonObject { ["verified"] = verified });
        Assert.Equal(expected, ControlCommands.NrInstallIsNoop(state, DetailPanelBuilder.NrMethodNrNexus, "", "", route, complete));
    }

    [Fact]
    public void NrResult_NothingInstalled_HasNoMethod()
    {
        var state = new ControlCommands.NrState(null, null, null, "Uplift", "Uplift", Array.Empty<ControlCommands.NrMethodState>());
        var json = ControlCommands.NrResult(state);
        Assert.False((bool)json["installed"]!);
        Assert.Null(json["method"]);
        Assert.Equal("gitc-uplift", (string?)json["selectedMethod"]);
    }

    [Fact]
    public void Refusal_OtherComponents_DontGetRenoDxsModRules()
    {
        Assert.Null(ControlCommands.Refusal(Card(withMod: false), BackupComponents.ReLimiter, installing: true, Clear));
        Assert.Null(ControlCommands.Refusal(Card(withMod: false), BackupComponents.OptiScaler, installing: true, Clear));
    }

    [Fact]
    public void Refusal_LumaOnRenoDx_NeedsTheWarningDismissedInRhi()
    {
        var card = Card();
        card.Status = GameStatus.Installed;
        Assert.Equal(ControlErrorCodes.Refused, Code(ControlCommands.Refusal(card, BackupComponents.Luma, true, Clear)));
        Assert.Null(ControlCommands.Refusal(card, BackupComponents.Luma, true, Clear with { LumaWarningDismissed = true }));
    }

    [Fact]
    public void Refusal_Extras_OnlyChecksBusyAndTheFolder()
    {
        Assert.Null(ControlCommands.Refusal(Card(withMod: false), TuneExtraIds.UniversalMfg, installing: true, Clear));
        Assert.Equal(ControlErrorCodes.Refused,
                     Code(ControlCommands.Refusal(Card(), TuneExtraIds.Hsf, true, Clear with { FolderFound = false })));
    }

    [Fact]
    public void ExtraResult_ShowsWhyItCantGoInOnlyWhenItIsntInstalled()
    {
        var blocked = ControlCommands.ExtraResult(new ControlCommands.ExtraState(TuneExtraIds.MfgUnlock, false, "Install ReShade first"));
        Assert.Equal("Install ReShade first", (string?)blocked["blocked"]);

        var reinstalled = ControlCommands.ExtraResult(new ControlCommands.ExtraState(TuneExtraIds.Hsf, true, "anything"),
                                                      changed: true, reinstalled: true);
        Assert.False(reinstalled.ContainsKey("blocked"));
        Assert.True((bool?)reinstalled["reinstalled"]);
        Assert.Equal("hsf", (string?)reinstalled["id"]);
    }

    // ── Results ──────────────────────────────────────────────────────────────

    [Fact]
    public void StatusResult_ListsEveryComponentWithItsVersionAndFile()
    {
        var card = Card();
        card.RsStatus = GameStatus.Installed;
        card.RsInstalledVersion = "6.8.0";
        card.RsInstalledFile = "dxgi.dll";
        card.Status = GameStatus.UpdateAvailable;

        var status = ControlCommands.StatusResult(card, folderFound: true, Installed);

        Assert.Equal("available", (string?)status["renodxMod"]);
        Assert.True((bool?)status["folderFound"]);
        Assert.Empty(status["antiCheat"]!.AsArray());
        Assert.Equal("BattlEye", (string?)ControlCommands.StatusResult(card, folderFound: true, Installed, antiCheat: ["BattlEye"])["antiCheat"]![0]);
        var components = status["components"]!.AsArray();
        Assert.Equal(ControlCommands.StatusComponents.Count(), components.Count);
        Assert.DoesNotContain(components, c => (string?)c!["id"] == "dxvk"); // reported under extras
        Assert.DoesNotContain(components, c => c!.AsObject().ContainsKey("changeable")); // every one can be installed and removed
        var reshade = components.Single(c => (string?)c!["id"] == "reshade")!.AsObject();
        Assert.Equal("6.8.0", (string?)reshade["version"]);
        Assert.Equal("dxgi.dll", (string?)reshade["file"]);
        Assert.False(reshade.ContainsKey("changed"));
        Assert.True((bool?)components.Single(c => (string?)c!["id"] == "renodx")!["updateAvailable"]);
    }

    [Fact]
    public void ComponentResult_SaysWhetherTheRequestChangedAnything()
        => Assert.False((bool?)ControlCommands.ComponentResult(Card(), BackupComponents.ReShade, Installed, changed: false)["changed"]);

    [Fact]
    public void ListResult_SortsByNameAndListsInstalledIds()
    {
        var list = ControlCommands.ListResult(new[] { Card("Witchfire"), Card("Cloudpunk") },
                                              (c, id) => c.GameName == "Cloudpunk" && id == BackupComponents.ReShade);

        var games = list["games"]!.AsArray();
        Assert.Equal("Cloudpunk", (string?)games[0]!["name"]);
        Assert.Equal("reshade", (string?)games[0]!["installed"]!.AsArray().Single());
        Assert.Empty(games[1]!["installed"]!.AsArray());
    }

    [Fact]
    public void PingResult_NamesTheRunningChangeOnlyWhenThereIsOne()
    {
        Assert.False(ControlCommands.PingResult(false, 3, null).ContainsKey("busyWith"));
        Assert.Equal("install reshade Cloudpunk", (string?)ControlCommands.PingResult(false, 3, "install reshade Cloudpunk")["busyWith"]);
    }

    [Fact]
    public void SettingsGameCommand_IncludesStarlitObservatory()
    {
        Assert.True(MainWindow.IsSettingsGameCommand("starlit-observatory"));
        Assert.True(MainWindow.IsSettingsGameCommand("zerohook"));
        Assert.True(MainWindow.IsSettingsGameCommand("ultraplus-manager"));
    }
}
