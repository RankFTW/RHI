// MainWindow.Control.Expanded.cs -- Tier 1 & Tier 2 RHI.Cli / MCP commands on the control pipe:
// launch, check-updates, update, dlss-*, shaders-*, display-mode-*, report, driver-*, game-*.

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    internal static bool IsExpandedGameCommand(string command) => command is
        "launch" or "check-updates" or "update" or
        "dlss-status" or "dlss-quick-apply" or "dlss-restore" or "dlss-preset" or "dlss-swap" or "dlss-batch-deploy" or
        "shaders-deploy" or "display-mode-set" or "report" or "driver-settings" or
        "game-hide" or "game-unhide" or "game-pin" or "game-unpin" or "game-mods-back" or "game-suspend" or "game-resume" or
        "game-launch-args" or "game-add";

    /// <summary>Commands that do not require the full game library to be loaded.</summary>
    private async Task<ControlReply> RunExpandedNoLoadControlRequestAsync(string command, ControlRequest request)
    {
        return command switch
        {
            "driver-status" => BuildDriverStatusReply(),
            "driver-check" => await RunDriverCheckForControlAsync(),
            "shaders-list" => await BuildShadersListReplyAsync(),
            "shaders-select" => RunShadersSelectForControl(request),
            "display-mode-list" => BuildDisplayModeListReply(),
            "dlss-versions" => BuildDlssVersionsReply(),
            "settings-get" => await BuildSettingsGetReplyAsync(),
            "settings-set" => await RunSettingsSetForControlAsync(request),
            _ => ControlErrors.UnknownCommand(request.Command),
        };
    }

    private async Task<ControlReply> RunExpandedGameControlRequestAsync(string command, ControlRequest request)
    {
        return command switch
        {
            "check-updates" => await RunCheckUpdatesForControlAsync(),
            "update" => await RunUpdateForControlAsync(request),
            "display-mode-set" => await RunDisplayModeSetForControlAsync(request),
            "launch" => await RunLaunchForControlAsync(request),
            "dlss-status" => await RunDlssStatusForControlAsync(request),
            "dlss-quick-apply" => await RunDlssQuickApplyForControlAsync(request),
            "dlss-restore" => await RunDlssRestoreForControlAsync(request),
            "dlss-preset" => await RunDlssPresetForControlAsync(request),
            "dlss-swap" => await RunDlssSwapForControlAsync(request),
            "dlss-batch-deploy" => await RunDlssBatchDeployForControlAsync(request),
            "shaders-deploy" => await RunShadersDeployForControlAsync(request),
            "report" => await RunReportForControlAsync(request),
            "driver-settings" => await RunDriverSettingsForControlAsync(request),
            "game-hide" => RunGameFlagForControl(request, hide: true),
            "game-unhide" => RunGameFlagForControl(request, hide: false),
            "game-pin" => RunGamePinForControl(request, pin: true),
            "game-unpin" => RunGamePinForControl(request, pin: false),
            "game-mods-back" => await RunModsBackForControlAsync(request),
            "game-suspend" => await RunGameSuspendForControlAsync(request, suspend: true),
            "game-resume" => await RunGameSuspendForControlAsync(request, suspend: false),
            "game-launch-args" => RunGameLaunchArgsForControl(request),
            "game-add" => RunGameAddForControl(request),
            _ => ControlErrors.UnknownCommand(request.Command),
        };
    }

    // ── Launch ────────────────────────────────────────────────────────────────

    private async Task<ControlReply> RunLaunchForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        bool folderFound = await Task.Run(() => ControlCommands.FolderExists(card.InstallPath));
        if (!folderFound) return ControlErrors.FolderMissing(card.GameName, card.InstallPath);
        if (card.IsRunning && !card.IsSuspended)
            return ControlReply.Success(new JsonObject { ["game"] = card.GameName, ["launched"] = false, ["alreadyRunning"] = true });

        if (request.Options?.ContainsKey("safe-mode") == true)
        {
            CrashReporter.Log($"[MainWindow.Control] launch '{card.GameName}' ({card.Source}) in safe mode");
            var (problem, others) = await LaunchInSafeModeAsync(card);
            if (problem != null) return ControlErrors.Refused(problem);
            return ControlReply.Success(new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["launched"] = true,
                ["safeMode"] = true,
                ["setAside"] = SafeModeService.Default.Find(card.InstallPath)?.Files.Count ?? 0,
                ["otherMods"] = new JsonArray(others.Select(o => (JsonNode)o).ToArray()),
            });
        }

        CrashReporter.Log($"[MainWindow.Control] launch '{card.GameName}' ({card.Source})");
        if (await LaunchGameAsync(card) is { } notStarted) return ControlErrors.Refused(notStarted);
        return ControlReply.Success(new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["launched"] = true,
        });
    }

    /// <summary>Ends safe mode by hand: the bar's Put mods back.</summary>
    private async Task<ControlReply> RunModsBackForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        var path = card.InstallPath;
        if (!SafeModeService.Default.IsActive(path))
            return ControlReply.Success(new JsonObject { ["game"] = card.GameName, ["safeMode"] = false, ["changed"] = false });
        if (await Task.Run(() => IsGameRunningNow(path))) return ControlErrors.GameRunning(card.GameName);
        var failed = await Task.Run(() => SafeModeService.Default.TurnOff(path));
        return failed.Count == 0
            ? ControlReply.Success(new JsonObject { ["game"] = card.GameName, ["safeMode"] = false, ["changed"] = true })
            : ControlErrors.Failed($"These files are still in use: {string.Join(", ", failed)}.", "RHI keeps trying; close whatever uses them.");
    }

    private async Task<ControlReply> RunGameSuspendForControlAsync(ControlRequest request, bool suspend)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        var res = suspend
            ? await SuspendGameAsync(card, skipPrompt: true)
            : await ResumeGameAsync(card);
        if (!res.Success)
            return ControlErrors.Failed(res.Error ?? (suspend ? "Could not suspend the game." : "Could not resume the game."));
        long freedMb = Math.Max(0, (res.RamBeforeBytes - res.RamAfterBytes) / (1024 * 1024));
        return ControlReply.Success(new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["suspended"] = suspend,
            ["processCount"] = res.ProcessCount,
            ["ramFreedMb"] = freedMb,
        });
    }

    // ── Check updates / Update ────────────────────────────────────────────────

    private async Task<ControlReply> RunCheckUpdatesForControlAsync()
    {
        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = "check-updates";
        try
        {
            CrashReporter.Log("[MainWindow.Control] check-updates");
            await ViewModel.CheckForUpdatesNowAsync();
            await FlushDispatcherAsync();
            var outdated = ViewModel.AllCards
                .Where(c => !c.IsHidden && (
                    c.Status == GameStatus.UpdateAvailable
                    || c.RsStatus == GameStatus.UpdateAvailable
                    || c.LumaStatus == GameStatus.UpdateAvailable
                    || c.UlStatus == GameStatus.UpdateAvailable
                    || c.DcStatus == GameStatus.UpdateAvailable
                    || c.OsStatus == GameStatus.UpdateAvailable
                    || c.DxvkStatus == GameStatus.UpdateAvailable
                    || c.RefStatus == GameStatus.UpdateAvailable
                    || c.DofFixStatus == GameStatus.UpdateAvailable))
                .Select(c => (JsonNode)new JsonObject
                {
                    ["name"] = c.GameName,
                    ["store"] = c.Source,
                    ["renodx"] = c.Status == GameStatus.UpdateAvailable,
                    ["reshade"] = c.RsStatus == GameStatus.UpdateAvailable,
                    ["luma"] = c.LumaStatus == GameStatus.UpdateAvailable,
                    ["relimiter"] = c.UlStatus == GameStatus.UpdateAvailable,
                    ["displayCommander"] = c.DcStatus == GameStatus.UpdateAvailable,
                    ["optiscaler"] = c.OsStatus == GameStatus.UpdateAvailable,
                    ["dxvk"] = c.DxvkStatus == GameStatus.UpdateAvailable,
                    ["reFramework"] = c.RefStatus == GameStatus.UpdateAvailable,
                    ["dofFix"] = c.DofFixStatus == GameStatus.UpdateAvailable,
                })
                .ToArray();
            return ControlReply.Success(new JsonObject
            {
                ["checked"] = true,
                ["updatesAvailable"] = outdated.Length,
                ["games"] = new JsonArray(outdated),
            });
        }
        finally { _controlBusyWith = null; _controlGate.Release(); }
    }

    private async Task<ControlReply> RunUpdateForControlAsync(ControlRequest request)
    {
        bool all = request.Options?.TryGetValue("all", out var allVal) == true
                   && allVal.Equals("true", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<GameCardViewModel> targets;
        string label;
        if (all)
        {
            targets = ViewModel.AllCards.Where(c => !c.IsHidden && !c.IsRunning).ToList();
            label = "update --all";
        }
        else
        {
            if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
            if (card.IsRunning) return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} is currently running.", "Close the game before updating.");
            targets = new[] { card };
            label = $"update {card.GameName}";
        }

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = label;
        try
        {
            CrashReporter.Log($"[MainWindow.Control] {label} ({targets.Count} game(s))");
            // Like the Update All button: not what's off under Settings > Components to check
            var s = ViewModel.Settings;
            string? vulkanRunning = null;
            if (!s.GlobalSkipRsUpdates)
            {
                var (rsCards, running) = ControlCommands.ReShadeUpdateCards(targets, ViewModel.AllCards);
                vulkanRunning = running;
                await ViewModel.UpdateAllReShadeAsync(rsCards);
            }
            if (!s.GlobalSkipRdxUpdates) await ViewModel.UpdateAllRenoDxAsync(targets);
            if (!s.GlobalSkipLumaUpdates) await ViewModel.UpdateAllLumaAsync(targets);
            if (!s.GlobalSkipUlUpdates) await ViewModel.UpdateAllUlAsync(targets);
            if (!s.GlobalSkipDcUpdates) await ViewModel.UpdateAllDcAsync(targets);
            if (!s.GlobalSkipOsUpdates) await ViewModel.UpdateAllOsAsync(targets);
            if (!s.GlobalSkipDxvkUpdates) await ViewModel.UpdateAllDxvkAsync(targets);
            if (!s.GlobalSkipRefUpdates) await ViewModel.UpdateAllRefAsync(targets);
            await ViewModel.UpdateAllDofFixAsync(targets);
            if (all) await ViewModel.UpdateAllGyro4AllAsync();
            await FlushDispatcherAsync();

            // Same list as the Update All button: what's left, and why when the component says so
            var left = ViewModel.UpdateAllItems().Where(i => targets.Contains(i.Card)).ToList();
            var reply = new JsonObject
            {
                ["scope"] = all ? "all" : targets[0].GameName,
                ["gamesChecked"] = targets.Count,
                ["remainingUpdates"] = ViewModel.UpdateAllItems().Select(i => i.Card).Distinct().Count(),
                ["notUpdated"] = new JsonArray(left.Select(i => (JsonNode)new JsonObject
                {
                    ["game"] = i.Card.GameName,
                    ["store"] = i.Card.Source,
                    ["component"] = i.Component,
                    ["reason"] = i.Message,
                }).ToArray()),
            };
            if (vulkanRunning != null)
                reply["note"] = $"ReShade wasn't updated for Vulkan games: they share one ReShade, and {vulkanRunning} is running. Close it and run the update again.";
            return ControlReply.Success(reply);
        }
        finally { _controlBusyWith = null; _controlGate.Release(); }
    }

    // ── DLSS (status, quick-apply, restore, preset) ───────────────────────────

    private async Task<ControlReply> RunDlssStatusForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        var installPath = card.InstallPath ?? "";
        var pSvc = _dlssPresetService;
        var (sr, rr, fg, nr, srScale, rrScale, fgMode) = await Task.Run(() =>
            pSvc.IsSupported
                ? (pSvc.GetSrPreset(card.GameName, installPath),
                   pSvc.GetRrPreset(card.GameName, installPath),
                   pSvc.GetFgPreset(card.GameName, installPath),
                   pSvc.GetNrPreset(card.GameName, installPath),
                   pSvc.GetSrRenderScale(card.GameName, installPath),
                   pSvc.GetRrRenderScale(card.GameName, installPath),
                   pSvc.GetMfgMode(card.GameName, installPath))
                : (0u, 0u, 0u, 0u, 0u, 0u, 0u));

        return ControlReply.Success(new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["nvapiSupported"] = pSvc.IsSupported,
            ["fgMode"] = ControlCommands.FormatPresetName(DlssPresetService.MfgModeOptions, fgMode),
            ["dmfgOn"] = fgMode == 4u,
            ["detected"] = new JsonObject
            {
                ["dlss"] = card.HasDlss ? (card.DlssInstalledVersion ?? "present") : null,
                ["dlssd"] = card.HasDlssd ? (card.DlssdInstalledVersion ?? "present") : null,
                ["dlssg"] = card.HasDlssg ? (card.DlssgInstalledVersion ?? "present") : null,
                ["dlssnr"] = card.HasDlssnr ? (card.DlssnrInstalledVersion ?? "present") : null,
                ["streamline"] = card.HasStreamline ? (card.StreamlineInstalledVersion ?? "present") : null,
            },
            ["presets"] = new JsonObject
            {
                ["sr"] = ControlCommands.FormatPresetName(DlssPresetService.SrPresets, sr),
                ["rr"] = ControlCommands.FormatPresetName(DlssPresetService.RrPresets, rr),
                ["fg"] = ControlCommands.FormatPresetName(DlssPresetService.FgPresets, fg),
                ["nr"] = ControlCommands.FormatPresetName(DlssPresetService.NrPresets, nr),
                ["srRenderScale"] = srScale,
                ["rrRenderScale"] = rrScale,
            },
        });
    }

    private async Task<ControlReply> RunDlssQuickApplyForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        bool folderFound = await Task.Run(() => ControlCommands.FolderExists(card.InstallPath));
        if (!folderFound) return ControlErrors.FolderMissing(card.GameName, card.InstallPath);
        if (card.IsRunning) return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} is currently running.");

        if (ControlGameBusy(card) is { } busy) return busy;
        if (!ControlCommands.OptFlag(request.Options, "force") && NeedsVacConfirmation(card)) return VacConfirmation(card);

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = $"dlss-quick-apply {card.GameName}";
        try
        {
            // The same as the Quick Apply button
            var result = await DlssQuickApply.RunAsync(card, ViewModel.Settings, App.Services.GetRequiredService<IDlssStreamlineService>(), _dlssPresetService);
            if (ReferenceEquals(ViewModel.SelectedGame, card)) BuildOverridesPanel(card);
            if (result.Errors.Count > 0)
                return ControlErrors.Failed(string.Join(" ", result.Errors),
                    result.Applied.Count > 0 ? $"Applied before that or besides it: {string.Join(", ", result.Applied)}." : null);
            return ControlReply.Success(new JsonObject
            {
                ["game"] = card.GameName,
                ["applied"] = new JsonArray(result.Applied.Select(a => (JsonNode)a).ToArray()),
                ["failed"] = new JsonArray(result.Failed.Select(f => (JsonNode)f).ToArray()),
            });
        }
        finally { _controlBusyWith = null; _controlGate.Release(); }
    }

    private async Task<ControlReply> RunDlssRestoreForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        bool folderFound = await Task.Run(() => ControlCommands.FolderExists(card.InstallPath));
        if (!folderFound) return ControlErrors.FolderMissing(card.GameName, card.InstallPath);
        if (card.IsRunning) return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} is currently running.");

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = $"dlss-restore {card.GameName}";
        try
        {
            var svc = App.Services.GetRequiredService<IDlssStreamlineService>();
            var pSvc = _dlssPresetService;
            var installPath = card.InstallPath ?? "";
            int restored = 0;
            await Task.Run(() =>
            {
                if (card.DlssDetection != null)
                    restored = svc.RestoreAll(card.DlssDetection, installPath);
                if (pSvc.IsSupported) pSvc.ResetDlssOverrides(card.GameName, installPath);
            });
            card.RefreshDlssVersions(svc);
            if (ReferenceEquals(ViewModel.SelectedGame, card)) BuildOverridesPanel(card);
            return ControlReply.Success(new JsonObject
            {
                ["game"] = card.GameName,
                ["restoredFiles"] = restored,
                ["presetsReset"] = pSvc.IsSupported,
            });
        }
        catch (DlssSwapException ex)
        {
            return ControlReply.Fail(ControlErrorCodes.Failed, ex.Message);
        }
        finally { _controlBusyWith = null; _controlGate.Release(); }
    }

    private async Task<ControlReply> RunDlssPresetForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        var pSvc = _dlssPresetService;
        if (!pSvc.IsSupported)
            return ControlReply.Fail(ControlErrorCodes.Refused, "NVIDIA NVAPI is not available on this system.");
        var opts = request.Options;
        if (opts == null || opts.Count == 0)
            return ControlReply.Fail(ControlErrorCodes.Usage, "Specify at least one preset option: --sr, --rr, --fg, --nr, --sr-scale, --rr-scale.");

        var installPath = card.InstallPath ?? "";
        var changes = new JsonObject();

        (string Name, uint Value)? sr = null, rr = null, fg = null, nr = null;
        uint? srScale = null, rrScale = null;

        if (opts.TryGetValue("sr", out var srRaw))
        {
            sr = ControlCommands.ResolvePreset(DlssPresetService.SrPresets, srRaw);
            if (sr == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown SR preset '{srRaw}'.",
                "Valid: " + string.Join(", ", DlssPresetService.SrPresets.Select(p => p.Name)));
        }
        if (opts.TryGetValue("rr", out var rrRaw))
        {
            rr = ControlCommands.ResolvePreset(DlssPresetService.RrPresets, rrRaw);
            if (rr == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown RR preset '{rrRaw}'.",
                "Valid: " + string.Join(", ", DlssPresetService.RrPresets.Select(p => p.Name)));
        }
        if (opts.TryGetValue("fg", out var fgRaw))
        {
            fg = ControlCommands.ResolvePreset(DlssPresetService.FgPresets, fgRaw);
            if (fg == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown FG preset '{fgRaw}'.",
                "Valid: " + string.Join(", ", DlssPresetService.FgPresets.Select(p => p.Name)));
        }
        if (opts.TryGetValue("nr", out var nrRaw))
        {
            nr = ControlCommands.ResolvePreset(DlssPresetService.NrPresets, nrRaw);
            if (nr == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown NR preset '{nrRaw}'.",
                "Valid: " + string.Join(", ", DlssPresetService.NrPresets.Select(p => p.Name)));
        }
        if (opts.TryGetValue("sr-scale", out var srScaleRaw))
        {
            if (!uint.TryParse(srScaleRaw, out var v) || (v != 0 && v is < 33 or > 100))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --sr-scale '{srScaleRaw}'. Use 0 (default) or 33-100.");
            srScale = v;
        }
        if (opts.TryGetValue("rr-scale", out var rrScaleRaw))
        {
            if (!uint.TryParse(rrScaleRaw, out var v) || (v != 0 && v is < 33 or > 100))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --rr-scale '{rrScaleRaw}'. Use 0 (default) or 33-100.");
            rrScale = v;
        }

        await Task.Run(() =>
        {
            if (sr is { } s) { pSvc.SetSrPreset(card.GameName, installPath, s.Value); changes["sr"] = s.Name; }
            if (rr is { } r) { pSvc.SetRrPreset(card.GameName, installPath, r.Value); changes["rr"] = r.Name; }
            if (fg is { } f) { pSvc.SetFgPreset(card.GameName, installPath, f.Value); changes["fg"] = f.Name; }
            if (nr is { } n) { pSvc.SetNrPreset(card.GameName, installPath, n.Value); changes["nr"] = n.Name; }
            if (srScale is { } ss) { pSvc.SetSrRenderScale(card.GameName, installPath, ss); changes["srRenderScale"] = ss; }
            if (rrScale is { } rs) { pSvc.SetRrRenderScale(card.GameName, installPath, rs); changes["rrRenderScale"] = rs; }
        });

        if (ReferenceEquals(ViewModel.SelectedGame, card)) BuildOverridesPanel(card);
        return ControlReply.Success(new JsonObject { ["game"] = card.GameName, ["updated"] = changes });
    }

    // ── Shaders ───────────────────────────────────────────────────────────────

    private async Task<ControlReply> BuildShadersListReplyAsync()
    {
        var svc = _shaderPackService;
        var selected = new HashSet<string>(ViewModel.Settings.SelectedShaderPacks ?? new(), StringComparer.OrdinalIgnoreCase);
        var catalogue = svc.AvailablePacks;
        var states = await svc.GetAllPackCacheStatesAsync();
        var packs = new JsonArray();
        foreach (var (id, name, cat) in catalogue)
        {
            if (id == "DLSS5Feeder") continue;
            packs.Add(new JsonObject
            {
                ["id"] = id,
                ["name"] = name,
                ["category"] = cat.ToString(),
                ["description"] = svc.GetPackDescription(id),
                ["repoUrl"] = svc.GetPackRepoUrl(id),
                ["cached"] = states.TryGetValue(id, out var state) && state.IsCached,
                ["selected"] = selected.Contains(id),
            });
        }
        return ControlReply.Success(new JsonObject { ["packs"] = packs });
    }

    private async Task<ControlReply> RunShadersDeployForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        bool folderFound = await Task.Run(() => ControlCommands.FolderExists(card.InstallPath));
        if (!folderFound) return ControlErrors.FolderMissing(card.GameName, card.InstallPath);

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = $"shaders-deploy {card.GameName}";
        try
        {
            var sel = ViewModel.ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
            var syncResult = await _shaderPackService.SyncGameFolderAndAwaitAsync(card.InstallPath!, sel);
            if (!syncResult.Completed)
            {
                var errorCode = syncResult.HasCopyFailures || syncResult.Problems.Count > 0 ? ControlErrorCodes.Failed : ControlErrorCodes.Busy;
                return ControlReply.Fail(errorCode, syncResult.FormatIncompleteReason());
            }
            return ControlReply.Success(new JsonObject
            {
                ["game"] = card.GameName,
                ["deployed"] = true,
                ["packCount"] = sel?.Count() ?? 0,
            });
        }
        finally { _controlBusyWith = null; _controlGate.Release(); }
    }

    // ── Display modes ─────────────────────────────────────────────────────────

    private ControlReply BuildDisplayModeListReply()
    {
        var store = ViewModel.DisplayModeStore;
        var modes = new JsonArray();
        foreach (var m in store.Modes)
        {
            modes.Add(new JsonObject
            {
                ["id"] = m.Id,
                ["name"] = m.Name,
                ["values"] = ModeValuesJson(m.Values),
            });
        }
        return ControlReply.Success(new JsonObject
        {
            ["enabled"] = ViewModel.DisplayModesOn,
            ["modes"] = modes,
        });
    }

    private async Task<ControlReply> RunDisplayModeSetForControlAsync(ControlRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Value))
            return ControlReply.Fail(ControlErrorCodes.Usage, "'display-mode set' needs a mode name (or 'Off').");
        var reply = await RunDisplayModeCommandAsync(request.Value, request.Game);
        var parts = reply.Split('\t', 2);
        int code = parts.Length > 0 && int.TryParse(parts[0], out var c) ? c : DisplayModeCommand.Failed;
        var msg = parts.Length > 1 ? parts[1] : reply;
        if (code is DisplayModeCommand.Ok or DisplayModeCommand.SomeRunning)
        {
            return ControlReply.Success(new JsonObject
            {
                ["mode"] = request.Value,
                ["game"] = request.Game,
                ["message"] = msg,
                ["someRunning"] = code == DisplayModeCommand.SomeRunning,
            });
        }
        var errCode = code switch
        {
            DisplayModeCommand.NoSuchMode or DisplayModeCommand.NoSuchGame => ControlErrorCodes.NotFound,
            DisplayModeCommand.ModesOff => ControlErrorCodes.Refused,
            _ => ControlErrorCodes.Failed,
        };
        return ControlReply.Fail(errCode, msg);
    }

    // ── Diagnostic Report ─────────────────────────────────────────────────────

    private async Task<ControlReply> RunReportForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        var report = await Task.Run(() => GameReportEncoder.BuildReport(card, ViewModel, ""));
        var jsonNode = JsonSerializer.SerializeToNode(report, ControlPipe.Json);
        return ControlReply.Success(jsonNode);
    }

    // ── NVIDIA Driver ─────────────────────────────────────────────────────────

    private ControlReply BuildDriverStatusReply()
    {
        var svc = DriverSvc;
        return ControlReply.Success(new JsonObject
        {
            ["applicable"] = svc.IsApplicable,
            ["installedVersion"] = string.IsNullOrEmpty(svc.InstalledVersion) ? null : svc.InstalledVersion,
            ["latestVersion"] = svc.Latest?.Version,
            ["branch"] = ViewModel.Settings.DriverUpdateBranch,
            ["updateAvailable"] = svc.UpdateAvailable,
            ["released"] = svc.Latest?.Released?.ToString("O"),
            ["detailsUrl"] = svc.Latest?.DetailsUrl,
        });
    }

    private async Task<ControlReply> RunDriverCheckForControlAsync()
    {
        await ViewModel.RunDriverUpdateCheckAsync("cli", force: true);
        return BuildDriverStatusReply();
    }

    // ── Game Config (hide / unhide / pin / unpin / launch-args) ───────────────

    private ControlReply RunGameFlagForControl(ControlRequest request, bool hide)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        bool changed = card.IsHidden != hide;
        if (changed) ViewModel.ToggleHideGameCommand.Execute(card);
        return ControlReply.Success(new JsonObject
        {
            ["game"] = card.GameName,
            ["hidden"] = card.IsHidden,
            ["changed"] = changed,
        });
    }

    private ControlReply RunGamePinForControl(ControlRequest request, bool pin)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        bool changed = card.IsFavourite != pin;
        if (changed) ViewModel.ToggleFavouriteCommand.Execute(card);
        return ControlReply.Success(new JsonObject
        {
            ["game"] = card.GameName,
            ["pinned"] = card.IsFavourite,
            ["changed"] = changed,
        });
    }

    private ControlReply RunGameLaunchArgsForControl(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        bool clear = request.Options?.TryGetValue("clear", out var cl) == true
                     && cl.Equals("true", StringComparison.OrdinalIgnoreCase);
        bool hasSet = request.Value != null;
        bool changed = false;

        if (clear)
        {
            changed = _gameNameService.LaunchArgsOverrides.Remove(card.GameName);
            if (changed) ViewModel.SaveNameMappingsPublic();
        }
        else if (hasSet)
        {
            var newArgs = request.Value!.Trim();
            if (string.IsNullOrEmpty(newArgs))
            {
                changed = _gameNameService.LaunchArgsOverrides.Remove(card.GameName);
            }
            else
            {
                _gameNameService.LaunchArgsOverrides.TryGetValue(card.GameName, out var prev);
                changed = !string.Equals(prev, newArgs, StringComparison.Ordinal);
                _gameNameService.LaunchArgsOverrides[card.GameName] = newArgs;
            }
            if (changed) ViewModel.SaveNameMappingsPublic();
        }

        _gameNameService.LaunchArgsOverrides.TryGetValue(card.GameName, out var current);
        return ControlReply.Success(new JsonObject
        {
            ["game"] = card.GameName,
            ["launchArgs"] = string.IsNullOrWhiteSpace(current) ? null : current,
            ["changed"] = changed,
        });
    }

    // ── DLSS versions & individual DLL swap ───────────────────────────────────

    private ControlReply BuildDlssVersionsReply()
    {
        var svc = App.Services.GetRequiredService<IDlssStreamlineService>();
        return ControlReply.Success(new JsonObject
        {
            ["sr"] = new JsonArray(svc.DlssVersions.Select(v => (JsonNode)v).ToArray()),
            ["rr"] = new JsonArray(svc.DlssdVersions.Select(v => (JsonNode)v).ToArray()),
            ["fg"] = new JsonArray(svc.DlssgVersions.Select(v => (JsonNode)v).ToArray()),
            ["nr"] = new JsonArray(svc.DlssnrVersions.Select(v => (JsonNode)v).ToArray()),
            ["streamline"] = new JsonArray(svc.StreamlineVersions.Select(v => (JsonNode)v).ToArray()),
        });
    }

    private async Task<ControlReply> RunDlssSwapForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        bool folderFound = await Task.Run(() => ControlCommands.FolderExists(card.InstallPath));
        if (!folderFound) return ControlErrors.FolderMissing(card.GameName, card.InstallPath);
        if (card.IsRunning) return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} is currently running.");

        var opts = request.Options;
        if (opts == null || opts.Count == 0)
            return ControlReply.Fail(ControlErrorCodes.Usage, "Specify at least one DLL to swap: --sr, --rr, --fg, --nr, --streamline (use a version or 'latest').");

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = $"dlss-swap {card.GameName}";
        try
        {
            var svc = App.Services.GetRequiredService<IDlssStreamlineService>();
            var swapped = new JsonObject();
            string? Resolve(string raw, IReadOnlyList<string> avail)
                => raw.Equals("latest", StringComparison.OrdinalIgnoreCase)
                    ? avail.FirstOrDefault()
                    : avail.FirstOrDefault(v => v.Equals(raw, StringComparison.OrdinalIgnoreCase));

            if (opts.TryGetValue("sr", out var srRaw))
            {
                if (!card.HasDlss || card.DlssDetection?.DlssPath == null)
                    return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} has no DLSS SR DLL detected.");
                var ver = Resolve(srRaw, svc.DlssVersions);
                if (ver == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown DLSS SR version '{srRaw}'.", "Run 'dlss versions' to list available versions.");
                await svc.SwapDlssAsync(card.DlssDetection.DlssPath, ver);
                swapped["sr"] = ver;
            }
            if (opts.TryGetValue("rr", out var rrRaw))
            {
                if (!card.HasDlssd || card.DlssDetection?.DlssdPath == null)
                    return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} has no DLSS RR DLL detected.");
                var ver = Resolve(rrRaw, svc.DlssdVersions);
                if (ver == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown DLSS RR version '{rrRaw}'.");
                await svc.SwapDlssdAsync(card.DlssDetection.DlssdPath, ver);
                swapped["rr"] = ver;
            }
            if (opts.TryGetValue("fg", out var fgRaw))
            {
                if (!card.HasDlssg || card.DlssDetection?.DlssgPath == null)
                    return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} has no DLSS FG DLL detected.");
                var ver = Resolve(fgRaw, svc.DlssgVersions);
                if (ver == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown DLSS FG version '{fgRaw}'.");
                await svc.SwapDlssgAsync(card.DlssDetection.DlssgPath, ver);
                swapped["fg"] = ver;
            }
            if (opts.TryGetValue("nr", out var nrRaw))
            {
                if (!card.HasDlssnr || card.DlssDetection?.DlssnrPath == null)
                    return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} has no DLSS NR DLL detected.");
                var ver = Resolve(nrRaw, svc.DlssnrVersions);
                if (ver == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown DLSS NR version '{nrRaw}'.");
                await svc.SwapDlssnrAsync(card.DlssDetection.DlssnrPath, ver);
                swapped["nr"] = ver;
            }
            if (opts.TryGetValue("streamline", out var slRaw) || opts.TryGetValue("sl", out slRaw))
            {
                var slFolder = card.DlssDetection?.StreamlineFolder;
                if (!card.HasStreamline || string.IsNullOrEmpty(slFolder))
                    return ControlReply.Fail(ControlErrorCodes.Refused, $"{card.GameName} has no Streamline DLLs detected.");
                var ver = Resolve(slRaw, svc.StreamlineVersions);
                if (ver == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown Streamline version '{slRaw}'.", "Run 'dlss versions' to list available versions.");
                await svc.SwapStreamlineAsync(slFolder, ver);
                swapped["streamline"] = ver;
            }

            card.RefreshDlssVersions(svc);
            if (ReferenceEquals(ViewModel.SelectedGame, card)) BuildOverridesPanel(card);
            return ControlReply.Success(new JsonObject { ["game"] = card.GameName, ["swapped"] = swapped });
        }
        catch (DlssSwapException ex)
        {
            return ControlReply.Fail(ControlErrorCodes.Failed, ex.Message);
        }
        finally { _controlBusyWith = null; _controlGate.Release(); }
    }

    private async Task<ControlReply> RunDlssBatchDeployForControlAsync(ControlRequest request)
    {
        var opts = request.Options ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool all = opts.TryGetValue("all", out var allVal) && allVal.Equals("true", StringComparison.OrdinalIgnoreCase);
        var rawGames = opts.TryGetValue("games", out var gVal) ? gVal : null;
        var requestedNames = ParseBulkGameNames(rawGames);
        if (!all && requestedNames.Count == 0)
            return ControlReply.Fail(ControlErrorCodes.Usage, "'dlss-batch-deploy' needs either 'games' (list of game names) or 'all: true'.");

        var svc = App.Services.GetRequiredService<IDlssStreamlineService>();
        var pSvc = _dlssPresetService;
        var settings = ViewModel.Settings;

        bool useDefaults = (opts.TryGetValue("use-defaults", out var udVal) && udVal.Equals("true", StringComparison.OrdinalIgnoreCase))
                        || (opts.TryGetValue("defaults", out var dVal) && dVal.Equals("true", StringComparison.OrdinalIgnoreCase));
        bool autoCreateProfiles = !(opts.TryGetValue("auto-create-profiles", out var acVal) && acVal.Equals("false", StringComparison.OrdinalIgnoreCase));

        static bool IsRestoreToken(string s) =>
            s.Equals("restore", StringComparison.OrdinalIgnoreCase) || s.Equals("default", StringComparison.OrdinalIgnoreCase);
        static bool IsCustomToken(string s) => s.Equals("custom", StringComparison.OrdinalIgnoreCase);
        static string? ResolveVer(string? raw, IReadOnlyList<string> avail)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (IsRestoreToken(raw)) return "__restore__";
            if (IsCustomToken(raw)) return "__custom__";
            return raw.Equals("latest", StringComparison.OrdinalIgnoreCase)
                ? avail.FirstOrDefault()
                : avail.FirstOrDefault(v => v.Equals(raw, StringComparison.OrdinalIgnoreCase));
        }

        string? srRaw = opts.TryGetValue("sr", out var s1) ? s1 : (useDefaults && !string.IsNullOrEmpty(settings.DefaultDlssVersion) ? settings.DefaultDlssVersion : null);
        string? rrRaw = opts.TryGetValue("rr", out var s2) ? s2 : (useDefaults && !string.IsNullOrEmpty(settings.DefaultDlssdVersion) ? settings.DefaultDlssdVersion : null);
        string? fgRaw = opts.TryGetValue("fg", out var s3) ? s3 : (useDefaults && !string.IsNullOrEmpty(settings.DefaultDlssgVersion) ? settings.DefaultDlssgVersion : null);
        string? nrRaw = opts.TryGetValue("nr", out var s4) ? s4 : null;
        string? slRaw = opts.TryGetValue("streamline", out var s5) ? s5
                      : opts.TryGetValue("sl", out var s6) ? s6
                      : (useDefaults && !string.IsNullOrEmpty(settings.DefaultStreamlineVersion) ? settings.DefaultStreamlineVersion : null);

        string? srVer = ResolveVer(srRaw, svc.DlssVersions);
        if (srRaw != null && srVer == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown DLSS SR version '{srRaw}'.", "Run 'dlss versions' to list available versions.");
        string? rrVer = ResolveVer(rrRaw, svc.DlssdVersions);
        if (rrRaw != null && rrVer == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown DLSS RR version '{rrRaw}'.");
        string? fgVer = ResolveVer(fgRaw, svc.DlssgVersions);
        if (fgRaw != null && fgVer == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown DLSS FG version '{fgRaw}'.");
        string? nrVer = ResolveVer(nrRaw, svc.DlssnrVersions);
        if (nrRaw != null && nrVer == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown DLSS NR version '{nrRaw}'.");
        string? slVer = ResolveVer(slRaw, svc.StreamlineVersions);
        if (slRaw != null && slVer == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown Streamline version '{slRaw}'.", "Run 'dlss versions' to list available versions.");

        uint? srPreset = null, rrPreset = null, fgPreset = null;
        if (opts.TryGetValue("sr-preset", out var spRaw))
        {
            var r = ControlCommands.ResolvePreset(DlssPresetService.SrPresets, spRaw);
            if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown sr-preset '{spRaw}'.");
            srPreset = r.Value.Value;
        }
        else if (useDefaults && settings.DefaultSrPreset != 0) srPreset = settings.DefaultSrPreset;

        if (opts.TryGetValue("rr-preset", out var rpRaw))
        {
            var r = ControlCommands.ResolvePreset(DlssPresetService.RrPresets, rpRaw);
            if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown rr-preset '{rpRaw}'.");
            rrPreset = r.Value.Value;
        }
        else if (useDefaults && settings.DefaultRrPreset != 0) rrPreset = settings.DefaultRrPreset;

        if (opts.TryGetValue("fg-preset", out var fpRaw))
        {
            var r = ControlCommands.ResolvePreset(DlssPresetService.FgPresets, fpRaw);
            if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown fg-preset '{fpRaw}'.");
            fgPreset = r.Value.Value;
        }
        else if (useDefaults && settings.DefaultFgPreset != 0) fgPreset = settings.DefaultFgPreset;

        if (srVer == null && rrVer == null && fgVer == null && nrVer == null && slVer == null
            && srPreset == null && rrPreset == null && fgPreset == null)
            return ControlReply.Fail(ControlErrorCodes.Usage, "Specify at least one DLL version (sr, rr, fg, nr, streamline), preset (sr-preset, rr-preset, fg-preset), or use-defaults: true.");

        var targets = new List<GameCardViewModel>();
        var results = new JsonArray();
        int updated = 0, unchanged = 0, skipped = 0, failed = 0;

        if (all)
        {
            var storeFilter = request.Store?.Trim();
            targets.AddRange(ViewModel.AllCards.Where(c =>
                !c.IsHidden && c.HasAnyDlssStreamline
                && (string.IsNullOrEmpty(storeFilter) || c.Source.Equals(storeFilter, StringComparison.OrdinalIgnoreCase))));
        }
        else
        {
            foreach (var rawName in requestedNames)
            {
                string gName = rawName;
                string? gStore = request.Store;
                int pipeIdx = rawName.IndexOf('|');
                if (pipeIdx > 0) { gName = rawName[..pipeIdx].Trim(); gStore = rawName[(pipeIdx + 1)..].Trim(); }
                var subReq = new ControlRequest(request.V, "dlss-batch-deploy", gName, gStore);
                if (ControlCommands.FindGame(ViewModel.AllCards, subReq, out var card) is { } findErr)
                {
                    failed++;
                    results.Add(new JsonObject { ["game"] = rawName, ["status"] = "failed", ["error"] = findErr.Error?.Message });
                    continue;
                }
                targets.Add(card);
            }
        }

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = $"dlss-batch-deploy ({targets.Count} games)";
        var prevAutoCreate = pSvc.AutoCreateProfiles;
        try
        {
            pSvc.AutoCreateProfiles = autoCreateProfiles;
            CrashReporter.Log($"[MainWindow.Control] dlss-batch-deploy across {targets.Count} game(s)");
            bool selectedTouched = false;

            foreach (var card in targets)
            {
                if (card.IsRunning)
                {
                    skipped++;
                    results.Add(new JsonObject { ["game"] = card.GameName, ["store"] = card.Source, ["status"] = "skipped", ["reason"] = "game_running" });
                    continue;
                }
                if (string.IsNullOrEmpty(card.InstallPath) || !Directory.Exists(card.InstallPath))
                {
                    skipped++;
                    results.Add(new JsonObject { ["game"] = card.GameName, ["store"] = card.Source, ["status"] = "skipped", ["reason"] = "folder_missing" });
                    continue;
                }

                var det = card.DlssDetection;
                if (det == null)
                {
                    skipped++;
                    results.Add(new JsonObject { ["game"] = card.GameName, ["store"] = card.Source, ["status"] = "skipped", ["reason"] = "no_dlss_detected" });
                    continue;
                }

                var applied = new JsonArray();
                string? restoreError = null;
                try
                {
                    // DLSS SR (skip v1.x: newer versions can't replace it)
                    if (srVer != null && det.DlssPath != null && !DlssQuickApply.IsVersion1(card.DlssInstalledVersion))
                    {
                        if (srVer == "__restore__") { if (svc.HasBackup(det.DlssPath) && svc.Restore(det.DlssPath, card.InstallPath)) applied.Add("sr=restored"); }
                        else if (srVer == "__custom__") { await svc.SwapDlssCustomAsync(det.DlssPath); applied.Add("sr=custom"); }
                        else
                        {
                            var cur = DlssStreamlineService.FormatVersion(svc.GetFileVersion(det.DlssPath));
                            if (!string.Equals(cur, srVer, StringComparison.OrdinalIgnoreCase))
                            { await svc.SwapDlssAsync(det.DlssPath, srVer); applied.Add($"sr={srVer}"); }
                        }
                    }
                    // DLSS RR (skip v1.x)
                    if (rrVer != null && det.DlssdPath != null && !DlssQuickApply.IsVersion1(card.DlssdInstalledVersion))
                    {
                        if (rrVer == "__restore__") { if (svc.HasBackup(det.DlssdPath) && svc.Restore(det.DlssdPath, card.InstallPath)) applied.Add("rr=restored"); }
                        else if (rrVer == "__custom__") { await svc.SwapDlssCustomAsync(det.DlssdPath); applied.Add("rr=custom"); }
                        else
                        {
                            var cur = DlssStreamlineService.FormatVersion(svc.GetFileVersion(det.DlssdPath));
                            if (!string.Equals(cur, rrVer, StringComparison.OrdinalIgnoreCase))
                            { await svc.SwapDlssdAsync(det.DlssdPath, rrVer); applied.Add($"rr={rrVer}"); }
                        }
                    }
                    // DLSS FG
                    if (fgVer != null && det.DlssgPath != null)
                    {
                        if (fgVer == "__restore__") { if (svc.HasBackup(det.DlssgPath) && svc.Restore(det.DlssgPath, card.InstallPath)) applied.Add("fg=restored"); }
                        else if (fgVer == "__custom__") { await svc.SwapDlssCustomAsync(det.DlssgPath); applied.Add("fg=custom"); }
                        else
                        {
                            var cur = DlssStreamlineService.FormatVersion(svc.GetFileVersion(det.DlssgPath));
                            if (!string.Equals(cur, fgVer, StringComparison.OrdinalIgnoreCase))
                            { await svc.SwapDlssgAsync(det.DlssgPath, fgVer); applied.Add($"fg={fgVer}"); }
                        }
                    }
                    // DLSS NR
                    if (nrVer != null && det.DlssnrPath != null)
                    {
                        if (nrVer == "__restore__") { if (svc.HasBackup(det.DlssnrPath) && svc.Restore(det.DlssnrPath, card.InstallPath)) applied.Add("nr=restored"); }
                        else
                        {
                            var cur = DlssStreamlineService.FormatVersion(svc.GetFileVersion(DlssNrCostScalerService.ResolveRealNrDllPath(det.DlssnrPath)));
                            if (!string.Equals(cur, nrVer, StringComparison.OrdinalIgnoreCase))
                            { await svc.SwapDlssnrAsync(det.DlssnrPath, nrVer); applied.Add($"nr={nrVer}"); }
                        }
                    }
                    // Streamline (skip v1.x)
                    if (slVer != null && !string.IsNullOrEmpty(det.StreamlineFolder) && !DlssQuickApply.IsVersion1(card.StreamlineInstalledVersion))
                    {
                        if (slVer == "__restore__")
                        {
                            if (DlssStreamlineService.HasStreamlineBackup(det.StreamlineFolder))
                            {
                                // Returns how many files were left alone for another component
                                int kept = svc.RestoreStreamline(det.StreamlineFolder, card.InstallPath, out bool restoreFailed);
                                if (restoreFailed)
                                    restoreError = "Not all of the game's Streamline files could be put back. Is the game running, or its folder write-protected?";
                                else applied.Add(kept == 0 ? "streamline=restored" : $"streamline=kept {kept} file(s) another component uses");
                            }
                        }
                        else if (slVer == "__custom__") { await svc.SwapStreamlineCustomAsync(det.StreamlineFolder); applied.Add("streamline=custom"); }
                        else
                        {
                            var cur = det.StreamlineInterposerPath != null ? DlssStreamlineService.FormatVersion(svc.GetFileVersion(det.StreamlineInterposerPath)) : null;
                            if (!string.Equals(cur, slVer, StringComparison.OrdinalIgnoreCase))
                            { await svc.SwapStreamlineAsync(det.StreamlineFolder, slVer); applied.Add($"streamline={slVer}"); }
                        }
                    }
                    // Presets
                    if (pSvc.IsSupported && (srPreset != null || rrPreset != null || fgPreset != null))
                    {
                        var gName = card.GameName;
                        var gPath = card.InstallPath;
                        var hasSr = card.HasDlss && !(card.DlssInstalledVersion?.StartsWith("1.") == true);
                        var hasRr = card.HasDlssd && !(card.DlssdInstalledVersion?.StartsWith("1.") == true);
                        var hasFg = card.HasDlssg;
                        await Task.Run(() =>
                        {
                            if (srPreset is uint sp && hasSr && pSvc.SetSrPreset(gName, gPath, sp)) applied.Add($"srPreset={sp}");
                            if (rrPreset is uint rp && hasRr && pSvc.SetRrPreset(gName, gPath, rp)) applied.Add($"rrPreset={rp}");
                            if (fgPreset is uint fp && hasFg && pSvc.SetFgPreset(gName, gPath, fp)) applied.Add($"fgPreset={fp}");
                        });
                    }

                    if (applied.Count > 0 || restoreError != null)
                    {
                        card.RefreshDlssVersions(svc);
                        if (ReferenceEquals(ViewModel.SelectedGame, card)) selectedTouched = true;
                    }
                    if (restoreError != null)
                    {
                        failed++;
                        results.Add(new JsonObject { ["game"] = card.GameName, ["store"] = card.Source, ["status"] = "failed", ["error"] = restoreError, ["applied"] = applied });
                    }
                    else if (applied.Count > 0)
                    {
                        updated++;
                        results.Add(new JsonObject { ["game"] = card.GameName, ["store"] = card.Source, ["status"] = "updated", ["applied"] = applied });
                    }
                    else
                    {
                        unchanged++;
                        results.Add(new JsonObject { ["game"] = card.GameName, ["store"] = card.Source, ["status"] = "unchanged" });
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    results.Add(new JsonObject { ["game"] = card.GameName, ["store"] = card.Source, ["status"] = "failed", ["error"] = ex.Message });
                }
            }

            if (selectedTouched && ViewModel.SelectedGame != null)
                BuildOverridesPanel(ViewModel.SelectedGame);

            return ControlReply.Success(new JsonObject
            {
                ["total"] = results.Count,
                ["updated"] = updated,
                ["unchanged"] = unchanged,
                ["skipped"] = skipped,
                ["failed"] = failed,
                ["results"] = results,
            });
        }
        finally
        {
            pSvc.AutoCreateProfiles = prevAutoCreate;
            _controlBusyWith = null;
            _controlGate.Release();
        }
    }

    // ── Shaders select (global) ───────────────────────────────────────────────

    private ControlReply RunShadersSelectForControl(ControlRequest request)
    {
        var opts = request.Options;
        if (opts == null || opts.Count == 0)
            return ControlReply.Fail(ControlErrorCodes.Usage, "Specify --add <packId> and/or --remove <packId> (comma-separated allowed).");

        var validIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, _, _) in _shaderPackService.AvailablePacks)
            validIds[id] = id;

        var selected = new HashSet<string>(ViewModel.Settings.SelectedShaderPacks ?? new(), StringComparer.OrdinalIgnoreCase);
        var added = new JsonArray();
        var removed = new JsonArray();

        if (opts.TryGetValue("add", out var addRaw))
        {
            foreach (var token in addRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!validIds.TryGetValue(token, out var canonical))
                    return ControlReply.Fail(ControlErrorCodes.NotFound, $"Unknown shader pack '{token}'.", "Run 'shaders list' for pack IDs.");
                if (selected.Add(canonical)) added.Add(canonical);
            }
        }
        if (opts.TryGetValue("remove", out var remRaw))
        {
            foreach (var token in remRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (selected.Remove(token)) removed.Add(token);
            }
        }

        ViewModel.Settings.SelectedShaderPacks = selected.ToList();
        ViewModel.SaveSettingsPublic();
        return ControlReply.Success(new JsonObject
        {
            ["added"] = added,
            ["removed"] = removed,
            ["selectedCount"] = selected.Count,
        });
    }

    // ── Per-game NVIDIA Driver Settings ───────────────────────────────────────

    private async Task<ControlReply> RunDriverSettingsForControlAsync(ControlRequest request)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } err) return err;
        var pSvc = _dlssPresetService;
        if (!pSvc.IsSupported)
            return ControlReply.Fail(ControlErrorCodes.Refused, "NVIDIA NVAPI is not available on this system.");

        var installPath = card.InstallPath ?? "";
        var opts = request.Options;
        var updated = new JsonObject();

        if (ControlCommands.OptFlag(opts, "reset"))
            return opts!.Keys.Any(k => k is not ("reset" or "force"))
                ? ControlErrors.Usage("Reset the profile or change settings, not both.")
                : await ResetDriverProfileForControlAsync(card, ControlCommands.OptFlag(opts, "force"));

        if (opts is { Count: > 0 })
        {
            uint? fps = null, vsync = null, lowLatency = null, power = null, smoothMotion = null, fgMode = null, presentMethod = null;
            string? vsyncName = null, llName = null, powerName = null, smName = null, fgModeName = null, presentMethodName = null;
            bool setBgFps = false; uint? bgFps = null;
            bool vsyncFollowGlobal = false, presentMethodFollowGlobal = false;

            if (opts.TryGetValue("fps", out var fpsRaw))
            {
                if (fpsRaw.Equals("off", StringComparison.OrdinalIgnoreCase) || fpsRaw == "0") fps = 0;
                else if (uint.TryParse(fpsRaw, out var f) && f is >= 20 and <= 1000) fps = f;
                else return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --fps '{fpsRaw}'. Use 0 / 'off', or 20-1000.");
            }
            if (opts.TryGetValue("bg-fps", out var bgRaw))
            {
                if (!ControlCommands.TryParseBackgroundFps(bgRaw, allowGlobal: true, out bgFps))
                    return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --bg-fps '{bgRaw}'. Use 'global', 0 / 'off', or 5-1000.");
                setBgFps = true;
            }
            if (opts.TryGetValue("vsync", out var vsRaw))
            {
                if (vsRaw.Trim().Equals("global", StringComparison.OrdinalIgnoreCase)) vsyncFollowGlobal = true;
                else
                {
                    var r = ControlCommands.ResolvePreset(DlssPresetService.VSyncModeOptions, vsRaw);
                    if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --vsync '{vsRaw}'.",
                        "Valid: global, " + string.Join(", ", DlssPresetService.VSyncModeOptions.Select(o => o.Name)));
                    vsync = r.Value.Value; vsyncName = r.Value.Name;
                }
            }
            if (opts.TryGetValue("low-latency", out var llRaw))
            {
                var r = ControlCommands.ResolvePreset(DlssPresetService.LowLatencyModeOptions, llRaw);
                if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --low-latency '{llRaw}'.",
                    "Valid: " + string.Join(", ", DlssPresetService.LowLatencyModeOptions.Select(o => o.Name)));
                lowLatency = r.Value.Value; llName = r.Value.Name;
            }
            if (opts.TryGetValue("power", out var pwRaw))
            {
                var r = ControlCommands.ResolvePreset(DlssPresetService.PowerManagementOptions, pwRaw);
                if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --power '{pwRaw}'.",
                    "Valid: " + string.Join(", ", DlssPresetService.PowerManagementOptions.Select(o => o.Name)));
                power = r.Value.Value; powerName = r.Value.Name;
            }
            if (opts.TryGetValue("smooth-motion", out var smRaw))
            {
                var r = ControlCommands.ResolvePreset(DlssPresetService.SmoothMotionEnableOptions, smRaw);
                if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --smooth-motion '{smRaw}'.",
                    "Valid: " + string.Join(", ", DlssPresetService.SmoothMotionEnableOptions.Select(o => o.Name)));
                smoothMotion = r.Value.Value; smName = r.Value.Name;
            }
            if (opts.TryGetValue("fg-mode", out var fgmRaw))
            {
                var normalizedFgm = fgmRaw.Trim().Equals("off", StringComparison.OrdinalIgnoreCase) ? "Default" : fgmRaw;
                var r = ControlCommands.ResolvePreset(DlssPresetService.MfgModeOptions, normalizedFgm);
                if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --fg-mode '{fgmRaw}'.",
                    "Valid: " + string.Join(", ", DlssPresetService.MfgModeOptions.Select(o => o.Name)));
                fgMode = r.Value.Value; fgModeName = r.Value.Name;
            }
            if (opts.TryGetValue("present-method", out var pmRaw))
            {
                if (pmRaw.Trim().Equals("global", StringComparison.OrdinalIgnoreCase)) presentMethodFollowGlobal = true;
                else
                {
                    var normalizedPm = pmRaw.Trim().ToLowerInvariant() switch
                    {
                        "native" => "Prefer native",
                        "dxgi" or "layered" => "Prefer layered on DXGI Swapchain",
                        _ => pmRaw,
                    };
                    var r = ControlCommands.ResolvePreset(DlssPresetService.VulkanPresentMethodOptions, normalizedPm);
                    if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --present-method '{pmRaw}'.",
                        "Valid: global, auto, native, dxgi, " + string.Join(", ", DlssPresetService.VulkanPresentMethodOptions.Select(o => o.Name)));
                    presentMethod = r.Value.Value; presentMethodName = r.Value.Name;
                }
            }

            var currentMode = await Task.Run(() => pSvc.GetMfgMode(card.GameName, installPath));
            var (mfg, mfgError) = ControlCommands.ParseMfg(opts, fgMode, currentMode);
            if (mfg == null) return ControlErrors.Usage(mfgError!);
            var mfgFailed = new List<string>();

            await Task.Run(() =>
            {
                if (fps is { } f) { pSvc.SetPerGameFpsLimit(card.GameName, installPath, f); updated["fpsLimit"] = f; }
                if (vsync is { } v) { pSvc.SetVSyncMode(card.GameName, installPath, v); updated["vsync"] = vsyncName; }
                if (vsyncFollowGlobal)
                    updated["vsync"] = pSvc.ClearOwnSettings(card.GameName, installPath, DlssPresetService.OwnSettingIds.VSync) ? "global" : "failed";
                if (lowLatency is { } l) { pSvc.SetLowLatencyMode(card.GameName, installPath, l); updated["lowLatency"] = llName; }
                if (power is { } p) { pSvc.SetPowerManagementMode(card.GameName, installPath, p); updated["powerManagement"] = powerName; }
                if (smoothMotion is { } s) { pSvc.SetSmoothMotionEnable(card.GameName, installPath, s); updated["smoothMotion"] = smName; }
                if (mfg.Any)
                {
                    mfgFailed = ApplyMfgChange(pSvc, card.GameName, installPath, mfg, currentMode);
                    string Done(string name, string value) => mfgFailed.Contains(name) ? "failed" : value;
                    if (mfg.Mode != null) updated["fgMode"] = Done("fgMode", fgModeName!);
                    if (mfg.Count is { } mc) updated["fgCount"] = Done("fgCount", ControlCommands.MfgMultiplierName(mc, "App-controlled"));
                    if (mfg.Max is { } mm) updated["fgMax"] = Done("fgMax", ControlCommands.MfgMultiplierName(mm, "Follow global"));
                    if (mfg.Target is { } mt) updated["fgTarget"] = Done("fgTarget", ControlCommands.MfgTargetName(mt));
                }
                if (setBgFps)
                {
                    bool ok = bgFps is { } b
                        ? pSvc.SetPerGameBackgroundFpsLimit(card.GameName, installPath, b)
                        : pSvc.ClearPerGameBackgroundFpsLimit(card.GameName, installPath);
                    CrashReporter.Log($"[MainWindow.Control.DriverSettings] '{card.GameName}' background FPS → {(bgFps?.ToString() ?? "global")} ({(ok ? "ok" : "failed")})");
                    updated["backgroundFpsLimit"] = ok ? (bgFps is { } u ? JsonValue.Create(u) : JsonValue.Create("global")) : JsonValue.Create("failed");
                }
                if (presentMethod is { } pm)
                {
                    bool ok = pSvc.SetVulkanPresentMethod(card.GameName, installPath, pm);
                    updated["presentMethod"] = ok ? presentMethodName : "failed";
                }
                if (presentMethodFollowGlobal)
                    updated["presentMethod"] = pSvc.ClearPerGameVulkanPresentMethod(card.GameName, installPath) ? "global" : "failed";
            });
            if (ReferenceEquals(ViewModel.SelectedGame, card)) BuildOverridesPanel(card);
            if (mfgFailed.Count > 0)
                return ControlErrors.Failed($"The driver didn't take {string.Join(", ", mfgFailed)}. Anything else asked for was set.", "RHI's log shows why.");
        }

        var (curFps, curVsync, curLl, curPower, curSm, curFgMode, curBgFps, globalBgFps, curPm, globalPm) = await Task.Run(() => (
            pSvc.GetPerGameFpsLimit(card.GameName, installPath),
            pSvc.GetVSyncMode(card.GameName, installPath),
            pSvc.GetLowLatencyMode(card.GameName, installPath),
            pSvc.GetPowerManagementMode(card.GameName, installPath),
            pSvc.GetSmoothMotionEnable(card.GameName, installPath),
            pSvc.GetMfgMode(card.GameName, installPath),
            pSvc.GetPerGameBackgroundFpsLimit(card.GameName, installPath),
            pSvc.GetGlobalBackgroundFpsLimit(),
            pSvc.GetPerGameVulkanPresentMethod(card.GameName, installPath),
            pSvc.GetGlobalVulkanPresentMethod() ?? 0x00000002u));

        var result = new JsonObject
        {
            ["game"] = card.GameName,
            ["fpsLimit"] = curFps ?? 0,
            ["vsync"] = ControlCommands.FormatPresetName(DlssPresetService.VSyncModeOptions, curVsync),
            ["lowLatency"] = ControlCommands.FormatPresetName(DlssPresetService.LowLatencyModeOptions, curLl),
            ["powerManagement"] = ControlCommands.FormatPresetName(DlssPresetService.PowerManagementOptions, curPower),
            ["smoothMotion"] = ControlCommands.FormatPresetName(DlssPresetService.SmoothMotionEnableOptions, curSm),
            ["fgMode"] = ControlCommands.FormatPresetName(DlssPresetService.MfgModeOptions, curFgMode),
            ["dmfgOn"] = curFgMode == 4u,
            // Effective cap (0 = Off); followsGlobal = the game has no value of its own.
            ["backgroundFpsLimit"] = curBgFps ?? globalBgFps,
            ["backgroundFpsFollowsGlobal"] = curBgFps == null,
            ["globalBackgroundFpsLimit"] = globalBgFps,
            ["presentMethod"] = ControlCommands.FormatPresetName(DlssPresetService.VulkanPresentMethodOptions, curPm ?? globalPm),
            ["presentMethodFollowsGlobal"] = curPm == null,
            ["globalPresentMethod"] = ControlCommands.FormatPresetName(DlssPresetService.VulkanPresentMethodOptions, globalPm),
        };
        await Task.Run(() => AddMfgResult(result, pSvc, card.GameName, installPath));
        if (updated.Count > 0) result["updated"] = updated;
        return ControlReply.Success(result);
    }

    // ── Global RHI Settings snapshot ──────────────────────────────────────────

    private async Task<ControlReply> BuildSettingsGetReplyAsync()
    {
        var s = ViewModel.Settings;
        var pSvc = _dlssPresetService;
        uint? globalBgFps = pSvc.IsSupported ? await Task.Run(() => pSvc.GetGlobalBackgroundFpsLimit()) : null;
        string? globalPresentMethod = pSvc.IsSupported
            ? ControlCommands.FormatPresetName(DlssPresetService.VulkanPresentMethodOptions,
                await Task.Run(() => pSvc.GetGlobalVulkanPresentMethod() ?? 0x00000002u))
            : null;
        string? globalDxvkAsNative = pSvc.IsSupported
            ? ControlCommands.FormatPresetName(DlssPresetService.DxvkAsNativeOptions,
                await Task.Run(() => pSvc.GetGlobalVulkanPresentMethodFlags() ?? 0u))
            : null;
        return ControlReply.Success(new JsonObject
        {
            ["dataDir"] = RhiPaths.DataDir,
            ["selfContainedData"] = RhiPaths.IsLocalMode,
            ["language"] = string.IsNullOrEmpty(s.UiLanguage) ? "en" : s.UiLanguage,
            ["getBetaUpdates"] = s.BetaOptIn,
            ["controlPipeEnabled"] = s.ControlPipeEnabled,
            ["displayModesEnabled"] = ViewModel.DisplayModesOn,
            ["driverBranch"] = s.DriverUpdateBranch,
            ["defaultDlss"] = new JsonObject
            {
                ["srVersion"] = s.DefaultDlssVersion,
                ["rrVersion"] = s.DefaultDlssdVersion,
                ["fgVersion"] = s.DefaultDlssgVersion,
                ["srPreset"] = ControlCommands.FormatPresetName(DlssPresetService.SrPresets, s.DefaultSrPreset),
                ["rrPreset"] = ControlCommands.FormatPresetName(DlssPresetService.RrPresets, s.DefaultRrPreset),
                ["fgPreset"] = ControlCommands.FormatPresetName(DlssPresetService.FgPresets, s.DefaultFgPreset),
                ["srRenderScale"] = s.DefaultSrRenderScale,
                ["rrRenderScale"] = s.DefaultRrRenderScale,
            },
            ["selectedShaderPackCount"] = s.SelectedShaderPacks?.Count ?? 0,
            ["reshadeStartupBanner"] = s.RsHideStartupBanner ? "hidden" : "shown",
            // Settings > Components to check: update checks, Update All and automatic updates, for every game
            ["checkDxvkUpdates"] = !s.GlobalSkipDxvkUpdates,
            ["checkLumaUpdates"] = !s.GlobalSkipLumaUpdates,
            ["lumaRepo"] = Services.LumaSource.Repo,
            // NVIDIA global Background Application Max Frame Rate (0 = Off); null when NVAPI isn't available.
            ["globalBackgroundFpsLimit"] = globalBgFps,
            ["globalPresentMethod"] = globalPresentMethod,
            ["globalDxvkAsNative"] = globalDxvkAsNative,
            ["quickSwitchHotkey"] = HotkeyManager.FormatHotkeyDisplay(s.EffectiveQuickSwitchHotkey),
            ["quickSwitchVramAddon"] = s.QuickSwitchVramAddon,
            ["screenshotProvider"] = s.ScreenshotProvider,
            ["picturesFolder"] = string.IsNullOrWhiteSpace(s.CapturePicturesFolder) ? CaptureProtocol.DefaultPicturesFolder() : s.CapturePicturesFolder,
            ["perGamePicturesFolders"] = s.CapturePerGamePicturesFolders,
            ["capturePreset"] = s.CapturePreset,
            ["captureMethod"] = CaptureProtocol.NormalizeMethod(s.CaptureMethod),
            ["captureAudioChannels"] = CaptureProtocol.NormalizeAudioChannels(s.CaptureAudioChannels),
            ["antiDeadzoneDefaults"] = new JsonObject
            {
                ["shape"] = s.AntiDeadzoneDefaultShape,
                ["left"] = s.AntiDeadzoneDefaultLeft,
                ["leftBuffer"] = s.AntiDeadzoneDefaultLeftBuffer,
                ["right"] = s.AntiDeadzoneDefaultRight,
                ["rightBuffer"] = s.AntiDeadzoneDefaultRightBuffer,
            },
        });
    }

    private async Task<ControlReply> RunSettingsSetForControlAsync(ControlRequest request)
    {
        var opts = request.Options;
        if (opts == null || opts.Count == 0)
            return ControlReply.Fail(ControlErrorCodes.Usage,
                "Specify at least one setting: --language, --beta, --driver-branch, --default-dlss-sr, --default-dlss-rr, --default-dlss-fg, --default-sr-preset, --default-rr-preset, --default-fg-preset, --default-sr-scale, --default-rr-scale, --global-bg-fps, --reshade-banner, --check-dxvk, --check-luma, --capture-preset, --restart.");

        var s = ViewModel.Settings;
        var updated = new JsonObject();
        bool restartRequired = false;

        bool? hideBanner = null;
        if (opts.TryGetValue("reshade-banner", out var bannerRaw))
        {
            if (!ControlCommands.TryParseStartupBanner(bannerRaw, out var hide))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --reshade-banner '{bannerRaw}'. Use shown or hidden.");
            hideBanner = hide;
        }

        bool? checkDxvk = null, checkLuma = null, quickSwitchVramAddon = null;
        if (opts.TryGetValue("quick-switch-vram-addon", out var qsvaRaw))
        {
            if (!ControlCommands.TryParseOnOff(qsvaRaw, out var on))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --quick-switch-vram-addon '{qsvaRaw}'. Use on or off.");
            quickSwitchVramAddon = on;
        }
        if (opts.TryGetValue("check-dxvk", out var checkDxvkRaw))
        {
            if (!ControlCommands.TryParseOnOff(checkDxvkRaw, out var on))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --check-dxvk '{checkDxvkRaw}'. Use on or off.");
            checkDxvk = on;
        }
        if (opts.TryGetValue("check-luma", out var checkLumaRaw))
        {
            if (!ControlCommands.TryParseOnOff(checkLumaRaw, out var on))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --check-luma '{checkLumaRaw}'. Use on or off.");
            checkLuma = on;
        }
        string? lumaRepo = null;
        if (opts.TryGetValue("luma-repo", out var lumaRepoRaw))
        {
            var t = lumaRepoRaw.Trim();
            if (t.Equals("official", StringComparison.OrdinalIgnoreCase)
                || t.Equals("filoppi", StringComparison.OrdinalIgnoreCase)
                || t.Equals(Services.LumaSource.DefaultRepo, StringComparison.OrdinalIgnoreCase))
                lumaRepo = Services.LumaSource.DefaultRepo;
            else if (t.Equals("izueh", StringComparison.OrdinalIgnoreCase)
                || t.Equals(Services.LumaSource.IzuehRepo, StringComparison.OrdinalIgnoreCase))
                lumaRepo = Services.LumaSource.IzuehRepo;
            else
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --luma-repo '{lumaRepoRaw}'. Use official or izueh.");
        }

        string? adShape = null;
        double? adLeft = null, adLeftBuf = null, adRight = null, adRightBuf = null;
        if (opts.TryGetValue("ad-shape", out var adShapeRaw))
        {
            var sh = adShapeRaw.Trim().ToLowerInvariant();
            if (sh is not ("circle" or "square" or "cross"))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --ad-shape '{adShapeRaw}'. Use circle, square, or cross.");
            adShape = sh;
        }
        static bool TryParseAdPercent(string raw, out double val)
            => double.TryParse(raw.Trim().TrimEnd('%'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out val) && double.IsFinite(val) && val is >= 0 and <= 100;
        if (opts.TryGetValue("ad-left", out var adLeftRaw))
        {
            if (!TryParseAdPercent(adLeftRaw, out var v))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --ad-left '{adLeftRaw}'. Use a number from 0 to 100.");
            adLeft = v;
        }
        if (opts.TryGetValue("ad-left-buffer", out var adLeftBufRaw))
        {
            if (!TryParseAdPercent(adLeftBufRaw, out var v))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --ad-left-buffer '{adLeftBufRaw}'. Use a number from 0 to 100.");
            adLeftBuf = v;
        }
        if (opts.TryGetValue("ad-right", out var adRightRaw))
        {
            if (!TryParseAdPercent(adRightRaw, out var v))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --ad-right '{adRightRaw}'. Use a number from 0 to 100.");
            adRight = v;
        }
        if (opts.TryGetValue("ad-right-buffer", out var adRightBufRaw))
        {
            if (!TryParseAdPercent(adRightBufRaw, out var v))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --ad-right-buffer '{adRightBufRaw}'. Use a number from 0 to 100.");
            adRightBuf = v;
        }
        string? screenshotProvider = null;
        if (opts.TryGetValue("screenshot-provider", out var spRaw))
        {
            var t = spRaw.Trim();
            if (t.Equals("rhi", StringComparison.OrdinalIgnoreCase)) screenshotProvider = CaptureProtocol.ProviderRhi;
            else if (t.Equals("reshade", StringComparison.OrdinalIgnoreCase)) screenshotProvider = CaptureProtocol.ProviderReShade;
            else return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --screenshot-provider '{spRaw}'. Use rhi or reshade.");
        }
        string? picturesFolder = null;
        if (opts.TryGetValue("pictures-folder", out var pfRaw))
            picturesFolder = pfRaw.Trim().Equals("default", StringComparison.OrdinalIgnoreCase) ? "" : pfRaw.Trim();
        string? capturePreset = null;
        if (opts.TryGetValue("capture-preset", out var presetRaw))
        {
            if (!ControlCommands.TryParseCapturePreset(presetRaw, out capturePreset))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --capture-preset '{presetRaw}'. Use {string.Join(", ", CapturePresets.Names)}.");
        }
        string? captureMethod = null;
        if (opts.TryGetValue("capture-method", out var methodRaw))
        {
            if (!ControlCommands.TryParseCaptureMethod(methodRaw, out captureMethod))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --capture-method '{methodRaw}'. Use auto, wgc or dxgi.");
        }
        string? captureAudioChannels = null;
        if (opts.TryGetValue("capture-audio-channels", out var cacRaw))
        {
            var t = cacRaw.Trim();
            if (t.Equals("stereo", StringComparison.OrdinalIgnoreCase)) captureAudioChannels = CaptureProtocol.AudioChannelsStereo;
            else if (t.Equals("surround", StringComparison.OrdinalIgnoreCase)) captureAudioChannels = CaptureProtocol.AudioChannelsSurround;
            else return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --capture-audio-channels '{cacRaw}'. Use stereo or surround.");
        }

        if (opts.TryGetValue("global-bg-fps", out var gBgRaw))
        {
            if (!ControlCommands.TryParseBackgroundFps(gBgRaw, allowGlobal: false, out var gBg))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --global-bg-fps '{gBgRaw}'. Use 0 / 'off', or 5-1000.");
            var pSvc = _dlssPresetService;
            if (!pSvc.IsSupported)
                return ControlReply.Fail(ControlErrorCodes.Refused, "NVIDIA NVAPI is not available on this system.");
            uint target = gBg ?? 0;
            bool ok = await Task.Run(() => pSvc.SetGlobalBackgroundFpsLimit(target));
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] Global background FPS → {target} ({(ok ? "ok" : "failed")})");
            if (!ok)
                return ControlReply.Fail(ControlErrorCodes.Failed, "Could not save the global Background FPS limit to the NVIDIA driver profile.");
            updated["globalBackgroundFpsLimit"] = target;
        }

        if (opts.TryGetValue("language", out var langRaw))
        {
            var normalized = langRaw.Trim().ToLowerInvariant() switch
            {
                "en" or "english" or "default" or "" => "",
                "fr" or "french" or "français" or "francais" => "fr",
                "de" or "german" or "deutsch" => "de",
                "zh" or "zh-cn" or "chinese" or "中文" => "zh-CN",
                "sco" or "scots" or "scottish" => "sco",
                "mt" or "maltese" or "malti" => "mt",
                _ => langRaw.Trim(),
            };
            if (!string.IsNullOrEmpty(normalized))
            {
                var match = Localization.Available().FirstOrDefault(l =>
                    l.Code.Equals(normalized, StringComparison.OrdinalIgnoreCase)
                    || l.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                {
                    var valid = string.Join(", ", Localization.Available().Select(l => l.Code));
                    return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown language '{langRaw}'.", $"Available: en, {valid}");
                }
                normalized = match.Code;
            }
            s.UiLanguage = normalized;
            updated["language"] = string.IsNullOrEmpty(normalized) ? "en" : normalized;
            restartRequired = true;
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] Language set to '{(string.IsNullOrEmpty(normalized) ? "en" : normalized)}'");
        }

        if (opts.TryGetValue("beta", out var betaRaw))
        {
            if (betaRaw.Equals("on", StringComparison.OrdinalIgnoreCase) || betaRaw.Equals("true", StringComparison.OrdinalIgnoreCase))
                s.BetaOptIn = true;
            else if (betaRaw.Equals("off", StringComparison.OrdinalIgnoreCase) || betaRaw.Equals("false", StringComparison.OrdinalIgnoreCase))
                s.BetaOptIn = false;
            else
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --beta '{betaRaw}'. Use on/off or true/false.");
            updated["getBetaUpdates"] = s.BetaOptIn;
        }

        if (opts.TryGetValue("driver-branch", out var branchRaw))
        {
            if (branchRaw.Equals("GameReady", StringComparison.OrdinalIgnoreCase) || branchRaw.Equals("Game Ready", StringComparison.OrdinalIgnoreCase))
                ViewModel.SetDriverUpdateOption("Branch", "GameReady");
            else if (branchRaw.Equals("Studio", StringComparison.OrdinalIgnoreCase))
                ViewModel.SetDriverUpdateOption("Branch", "Studio");
            else
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --driver-branch '{branchRaw}'. Use GameReady or Studio.");
            updated["driverBranch"] = s.DriverUpdateBranch;
        }

        if (opts.TryGetValue("default-dlss-sr", out var dSr))
        { s.DefaultDlssVersion = dSr.Equals("off", StringComparison.OrdinalIgnoreCase) || dSr.Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : dSr; updated["defaultDlssSr"] = s.DefaultDlssVersion; }
        if (opts.TryGetValue("default-dlss-rr", out var dRr))
        { s.DefaultDlssdVersion = dRr.Equals("off", StringComparison.OrdinalIgnoreCase) || dRr.Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : dRr; updated["defaultDlssRr"] = s.DefaultDlssdVersion; }
        if (opts.TryGetValue("default-dlss-fg", out var dFg))
        { s.DefaultDlssgVersion = dFg.Equals("off", StringComparison.OrdinalIgnoreCase) || dFg.Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : dFg; updated["defaultDlssFg"] = s.DefaultDlssgVersion; }

        if (opts.TryGetValue("default-sr-preset", out var pSr))
        {
            var r = ControlCommands.ResolvePreset(DlssPresetService.SrPresets, pSr);
            if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --default-sr-preset '{pSr}'.");
            s.DefaultSrPreset = r.Value.Value; updated["defaultSrPreset"] = r.Value.Name;
        }
        if (opts.TryGetValue("default-rr-preset", out var pRr))
        {
            var r = ControlCommands.ResolvePreset(DlssPresetService.RrPresets, pRr);
            if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --default-rr-preset '{pRr}'.");
            s.DefaultRrPreset = r.Value.Value; updated["defaultRrPreset"] = r.Value.Name;
        }
        if (opts.TryGetValue("default-fg-preset", out var pFg))
        {
            var r = ControlCommands.ResolvePreset(DlssPresetService.FgPresets, pFg);
            if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --default-fg-preset '{pFg}'.");
            s.DefaultFgPreset = r.Value.Value; updated["defaultFgPreset"] = r.Value.Name;
        }
        if (opts.TryGetValue("default-sr-scale", out var sSr))
        {
            if (!uint.TryParse(sSr, out var v) || (v != 0 && v is < 33 or > 100))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --default-sr-scale '{sSr}'. Use 0 or 33-100.");
            s.DefaultSrRenderScale = v; updated["defaultSrScale"] = v;
        }
        if (opts.TryGetValue("default-rr-scale", out var sRr))
        {
            if (!uint.TryParse(sRr, out var v) || (v != 0 && v is < 33 or > 100))
                return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid --default-rr-scale '{sRr}'. Use 0 or 33-100.");
            s.DefaultRrRenderScale = v; updated["defaultRrScale"] = v;
        }

        if (opts.TryGetValue("global-present-method", out var gpmRaw))
        {
            var pSvc = _dlssPresetService;
            if (!pSvc.IsSupported)
                return ControlReply.Fail(ControlErrorCodes.Refused, "NVIDIA NVAPI is not available on this system.");
            var normalizedGpm = gpmRaw.Trim().ToLowerInvariant() switch
            {
                "native" => "Prefer native",
                "dxgi" or "layered" => "Prefer layered on DXGI Swapchain",
                _ => gpmRaw,
            };
            var r = ControlCommands.ResolvePreset(DlssPresetService.VulkanPresentMethodOptions, normalizedGpm);
            if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --global-present-method '{gpmRaw}'.",
                "Valid: auto, native, dxgi, " + string.Join(", ", DlssPresetService.VulkanPresentMethodOptions.Select(o => o.Name)));
            bool ok = await Task.Run(() => pSvc.SetGlobalVulkanPresentMethod(r.Value.Value));
            updated["globalPresentMethod"] = ok ? r.Value.Name : "failed";
        }

        if (opts.TryGetValue("global-dxvk-as-native", out var gdnRaw))
        {
            var pSvc = _dlssPresetService;
            if (!pSvc.IsSupported)
                return ControlReply.Fail(ControlErrorCodes.Refused, "NVIDIA NVAPI is not available on this system.");
            var r = ControlCommands.ResolvePreset(DlssPresetService.DxvkAsNativeOptions, gdnRaw);
            if (r == null) return ControlReply.Fail(ControlErrorCodes.Usage, $"Unknown --global-dxvk-as-native '{gdnRaw}'.",
                "Valid: " + string.Join(", ", DlssPresetService.DxvkAsNativeOptions.Select(o => o.Name)));
            bool ok = await Task.Run(() => pSvc.SetGlobalVulkanPresentMethodFlags(r.Value.Value));
            updated["globalDxvkAsNative"] = ok ? r.Value.Name : "failed";
        }

        if (hideBanner is { } hidden)
        {
            // Like the Settings row: games get it on RHI's next reshade.ini write, or with reshade-write-all
            s.RsHideStartupBanner = hidden;
            updated["reshadeStartupBanner"] = hidden ? "hidden" : "shown";
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] ReShade startup banner → {(hidden ? "hidden" : "shown")}");
        }

        if (checkDxvk is { } dxvkOn) { s.GlobalSkipDxvkUpdates = !dxvkOn; updated["checkDxvkUpdates"] = dxvkOn; }
        if (checkLuma is { } lumaOn) { s.GlobalSkipLumaUpdates = !lumaOn; updated["checkLumaUpdates"] = lumaOn; }
        if (lumaRepo != null)
        {
            s.LumaRepo = lumaRepo;
            Services.LumaSource.SetConfiguredRepo(lumaRepo);
            updated["lumaRepo"] = lumaRepo;
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] LumaRepo → {lumaRepo}");
        }
        if (adShape != null || adLeft != null || adLeftBuf != null || adRight != null || adRightBuf != null)
        {
            var cur = s.GetDefaultAntiDeadzoneSettings();
            var next = cur with
            {
                Shape = adShape ?? cur.Shape,
                Left = adLeft ?? cur.Left,
                LeftBuffer = adLeftBuf ?? cur.LeftBuffer,
                Right = adRight ?? cur.Right,
                RightBuffer = adRightBuf ?? cur.RightBuffer,
            };
            s.SetDefaultAntiDeadzoneSettings(next);
            _settingsHandler.RefreshMiscSettingsCard();
            updated["antiDeadzoneDefaults"] = new JsonObject
            {
                ["shape"] = next.Shape,
                ["left"] = next.Left,
                ["leftBuffer"] = next.LeftBuffer,
                ["right"] = next.Right,
                ["rightBuffer"] = next.RightBuffer,
            };
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] AntiDeadzoneDefaults → shape={next.Shape}, L={next.Left}/{next.LeftBuffer}, R={next.Right}/{next.RightBuffer}");
        }
        if (screenshotProvider != null)
        {
            s.ScreenshotProvider = screenshotProvider;
            updated["screenshotProvider"] = screenshotProvider;
            await ViewModel.SyncReShadeScreenshotHotkeyToAllAsync();
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] ScreenshotProvider → {screenshotProvider}");
        }
        if (picturesFolder != null)
        {
            s.CapturePicturesFolder = picturesFolder;
            updated["picturesFolder"] = string.IsNullOrWhiteSpace(picturesFolder) ? CaptureProtocol.DefaultPicturesFolder() : picturesFolder;
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] CapturePicturesFolder → {(picturesFolder.Length == 0 ? "(default)" : picturesFolder)}");
        }
        if (capturePreset != null)
        {
            updated["capturePreset"] = capturePreset;
            if (s.CapturePreset != capturePreset)
            {
                s.ApplyCapturePreset(capturePreset);
                if (capturePreset != "Custom")
                    ScheduleCaptureReplayRestart();
                CrashReporter.Log($"[MainWindow.Control.SettingsSet] CapturePreset → {capturePreset}");
            }
        }
        if (captureMethod != null)
        {
            updated["captureMethod"] = captureMethod;
            if (s.CaptureMethod != captureMethod)
            {
                s.CaptureMethod = captureMethod;
                ScheduleCaptureReplayRestart();
                CrashReporter.Log($"[MainWindow.Control.SettingsSet] CaptureMethod → {captureMethod}");
            }
        }
        if (captureAudioChannels != null)
        {
            s.CaptureAudioChannels = captureAudioChannels;
            updated["captureAudioChannels"] = captureAudioChannels;
            ScheduleCaptureReplayRestart();
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] CaptureAudioChannels → {captureAudioChannels}");
        }
        if (quickSwitchVramAddon is { } qsvaOn)
        {
            s.QuickSwitchVramAddon = qsvaOn;
            updated["quickSwitchVramAddon"] = qsvaOn;
            ApplyQuickSwitchVramAddonSetting(syncFiles: true);
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] QuickSwitchVramAddon → {qsvaOn}");
        }
        if (checkDxvk != null || checkLuma != null)
        {
            CrashReporter.Log($"[MainWindow.Control.SettingsSet] Components to check: DXVK={!s.GlobalSkipDxvkUpdates}, Luma={!s.GlobalSkipLumaUpdates}");
            ViewModel.NotifyUpdateButtonChanged();
            _settingsHandler.RefreshGlobalUpdateSummary();
        }

        ViewModel.SaveSettingsPublic();

        bool doRestart = opts.TryGetValue("restart", out var rst) && rst.Equals("true", StringComparison.OrdinalIgnoreCase);
        if (doRestart)
        {
            DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => RestartRhi(openSettings: false));
        }

        return ControlReply.Success(new JsonObject
        {
            ["updated"] = updated,
            ["restartRequired"] = restartRequired,
            ["restarting"] = doRestart,
        });
    }

    // ── Add manual game ───────────────────────────────────────────────────────

    private ControlReply RunGameAddForControl(ControlRequest request)
    {
        var name = request.Game?.Trim();
        var rawPath = request.Value?.Trim();
        if (string.IsNullOrEmpty(name))
            return ControlReply.Fail(ControlErrorCodes.Usage, "Missing game name.");
        if (string.IsNullOrEmpty(rawPath))
            return ControlReply.Fail(ControlErrorCodes.Usage, "Missing game folder or executable path.");

        string folder;
        try
        {
            var full = Path.GetFullPath(rawPath);
            folder = File.Exists(full) ? (Path.GetDirectoryName(full) ?? full) : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ControlReply.Fail(ControlErrorCodes.Usage, $"Invalid path '{rawPath}': {ex.Message}");
        }

        if (!Directory.Exists(folder))
            return ControlErrors.FolderMissing(name, folder);

        var existing = ViewModel.AllCards.FirstOrDefault(c =>
            c.GameName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            return ControlReply.Success(new JsonObject
            {
                ["added"] = false,
                ["alreadyExists"] = true,
                ["game"] = existing.GameName,
                ["store"] = existing.Source,
                ["installPath"] = existing.InstallPath,
            });
        }

        var store = string.IsNullOrWhiteSpace(request.Store) ? "Manual" : request.Store.Trim();
        CrashReporter.Log($"[MainWindow.Control] game-add '{name}' at '{folder}' (store={store})");
        ViewModel.AddManualGame(new DetectedGame
        {
            Name = name,
            InstallPath = folder,
            Source = store,
            IsManuallyAdded = true,
        });

        var added = ViewModel.AllCards.FirstOrDefault(c =>
            c.GameName.Equals(name, StringComparison.OrdinalIgnoreCase));
        return ControlReply.Success(new JsonObject
        {
            ["added"] = added != null,
            ["game"] = added?.GameName ?? name,
            ["store"] = added?.Source ?? store,
            ["installPath"] = added?.InstallPath ?? folder,
            ["engine"] = added?.EngineHint,
            ["graphicsApi"] = added?.GraphicsApi.ToString(),
            ["is32Bit"] = added?.Is32Bit ?? false,
            ["hasRenoDxMod"] = added?.Mod != null,
            ["hasLumaMod"] = added?.LumaMod != null,
        });
    }
}
