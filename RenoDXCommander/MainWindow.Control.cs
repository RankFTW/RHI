// MainWindow.Control.cs -- runs RHI.Cli requests from the control pipe (ControlPipeServer) on the UI thread.
// Installs go through the helpers backup restore and Tune use (InstallForTuneAsync, UninstallForTune), so the card
// updates as if its button was clicked, and any dialog those flows show appears in the window while the request waits.
// What a request may do and what it gets back is in Services/ControlCommands.cs.

using System.Text.Json;
using System.Text.Json.Nodes;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // One change at a time, like a person clicking: a second change request gets "busy" instead of queueing
    private readonly SemaphoreSlim _controlGate = new(1, 1);
    private string? _controlBusyWith;

    /// <summary>Starts or stops the control pipe (Settings › General › RHI.Cli).</summary>
    public void SetControlPipeEnabled(bool on)
    {
        if (on) ControlPipeServer.Start(HandleControlRequestAsync);
        else ControlPipeServer.Stop();
    }

    public async Task<ControlReply> HandleControlRequestAsync(ControlRequest request, CancellationToken cancellationToken)
    {
        try
        {
            // Starts the request on the UI thread; the returned task finishes when the install does
            var running = await UiDispatch.InvokeAsync(action => DispatcherQueue.TryEnqueue(() => action()),
                                                       () => RunControlRequestAsync(request), cancellationToken);
            return await running;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ControlErrors.Closing();
        }
        catch (InvalidOperationException ex) when (IsShuttingDown)
        {
            CrashReporter.Log($"[MainWindow.HandleControlRequestAsync] {request.Command} — closing: {ex.Message}");
            return ControlErrors.Closing();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.HandleControlRequestAsync] {request.Command} — {ex.GetType().Name}: {ex.Message}");
            return ControlErrors.Unexpected(ex);
        }
    }

    // The game list is complete only after the store scan, not when the cached cards show (same test as backup restore)
    private bool ControlLoading => ViewModel.IsLoading || ViewModel.IsBackgroundScanning;

    private async Task<ControlReply> RunControlRequestAsync(ControlRequest request)
    {
        if (IsShuttingDown) return ControlErrors.Closing();

        var command = request.Command.Trim().ToLowerInvariant();
        if (command == "ping")
            return ControlReply.Success(ControlCommands.PingResult(ControlLoading, ViewModel.AllCards.Count, _controlBusyWith));
        if (command == "describe")
            return ControlReply.Success(ControlCommands.DescribeResult());
        if (command is "driver-status" or "driver-check" or "shaders-list" or "shaders-select"
            or "display-mode-list" or "dlss-versions" or "settings-get" or "settings-set")
            return await RunExpandedNoLoadControlRequestAsync(command, request);
        if (command is not ("list" or "status" or "install" or "uninstall" or "bulk-install" or "bulk-uninstall") && !IsExpandedGameCommand(command))
            return ControlErrors.UnknownCommand(request.Command);
        if (ControlLoading)
            return ControlErrors.Loading();
        if (IsExpandedGameCommand(command))
            return await RunExpandedGameControlRequestAsync(command, request);
        if (command is "bulk-install" or "bulk-uninstall")
            return await RunBulkControlRequestAsync(command == "bulk-install", request);
        if (command == "list")
        {
            var cards = ViewModel.AllCards.ToList();
            var extras = await Task.Run(() => cards.ToDictionary(c => c, c => (IReadOnlyList<string>)InstalledExtras(c)));
            return ControlReply.Success(ControlCommands.ListResult(cards, IsComponentInstalled, extras));
        }

        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } notFound)
            return notFound;
        var path = card.InstallPath;
        bool folderFound = await Task.Run(() => ControlCommands.FolderExists(path)); // a sleeping drive must not freeze the window
        if (command == "status")
            return ControlReply.Success(ControlCommands.StatusResult(card, folderFound, IsComponentInstalled, await ExtraStatesAsync(card)));

        if (ControlTargets.Find(request.Component) is not { } target)
            return ControlErrors.BadComponent(command, request.Component);
        var id = target.AppId;
        bool installing = command == "install";
        var context = new ControlCommands.RefusalContext(_tuneBusyGames.Contains(MainViewModel.DisplayModeKey(card)), folderFound,
                                                         ViewModel.Settings.LumaRenodxCombinedWarningDismissed);
        if (ControlCommands.Refusal(card, id, installing, context) is { } refusal)
            return refusal;

        bool force = request.Options?.TryGetValue("force", out var forceVal) == true
                     && forceVal.Equals("true", StringComparison.OrdinalIgnoreCase);

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = $"{command} {target.Name} {card.GameName}";
        try
        {
            if (target.Kind == ControlTargets.Kind.Extra)
                return installing ? await InstallExtraForControlAsync(card, id, force) : await UninstallExtraForControlAsync(card, id);
            return installing ? await InstallForControlAsync(card, id, force) : await UninstallForControlAsync(card, id);
        }
        finally
        {
            _controlBusyWith = null;
            _controlGate.Release();
        }
    }

    private async Task<ControlReply> InstallForControlAsync(GameCardViewModel card, string id, bool force)
    {
        if (ControlCommands.NothingToInstall(card, id, IsComponentInstalled))
            return ControlReply.Success(ControlCommands.ComponentResult(card, id, IsComponentInstalled, changed: false, note: BuildControlInstallNote(card, id)));

        // Never block a remote CLI/MCP caller on a modal GUI confirmation dialog:
        // check all confirmation triggers up front and return needs_confirmation unless force=true.
        if (!force && await CheckControlInstallConfirmationAsync(card, id) is { } confirmReply)
            return confirmReply;

        bool updating = IsComponentInstalled(card, id);
        var before = ControlCommands.Snapshot(card, id);
        CrashReporter.Log($"[MainWindow.InstallForControlAsync] '{card.GameName}' ({card.Source}) → {id}{(updating ? " (update)" : "")}{(force ? " [force]" : "")}");
        if (id == BackupComponents.OptiScaler)
            await _installEventHandler.InstallOptiScalerAsync(card, null, skipDialogs: true);
        else
            await InstallForRestoreAsync(card, id);
        await FlushDispatcherAsync();
        RefreshAfterTune(card);
        card = CurrentControlCard(card);

        if (!IsComponentInstalled(card, id))
            return ControlErrors.NotInstalled(id, ControlCommands.ActionMessage(card, id));
        if (updating && ControlCommands.Snapshot(card, id) == before)
            return ControlErrors.NotUpdated(id, ControlCommands.ActionMessage(card, id));
        return ControlReply.Success(ControlCommands.ComponentResult(card, id, IsComponentInstalled, changed: true, note: BuildControlInstallNote(card, id)));
    }

    private bool NeedsVacConfirmation(GameCardViewModel card)
    {
        if (!card.IsVacProtected) return false;
        var key = Models.GameKey.FromCard(card.GameName, card.Source).ToKey();
        var dismissed = (ViewModel.Settings.VacWarningsDismissed ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return !dismissed.Contains(key, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Checks every confirmation dialog that the GUI button flow would show for this install.
    /// Returns a structured <c>needs_confirmation</c> reply instead of popping a blocking modal dialog.
    /// </summary>
    private async Task<ControlReply?> CheckControlInstallConfirmationAsync(GameCardViewModel card, string id)
    {
        if (NeedsVacConfirmation(card))
        {
            return ControlErrors.NeedsConfirmation(
                "vac_protected",
                $"{card.GameName} uses Valve Anti-Cheat (VAC). Installing mods, ReShade, or DLLs into a VAC-protected game can result in a permanent VAC ban.",
                "Pass force: true (or --force) only if you play offline or know it is safe.");
        }

        if (id == BackupComponents.ReLimiter)
        {
            if (await ViewModel.UlInstallWillBeV4Async(card))
            {
                bool noticeDismissed = ViewModel.Settings.UlMfgModsNoticeDismissed;
                var (dmfgOn, mfgMods) = await Task.Run(() => (
                    ViewModel.IsDmfgOn(card),
                    noticeDismissed ? new List<string>() : ViewModel.InstalledMfgModsForUl(card)));
                if (dmfgOn)
                {
                    return ControlErrors.NeedsConfirmation(
                        "dmfg_enabled",
                        $"Dynamic Multi Frame Generation (DMFG) is enabled for {card.GameName}. ReLimiter v4 recommends switching FG Mode to Default or Fixed.",
                        "Use rhi_driver_settings with fg-mode='Default' or 'Fixed', or pass force: true (or --force) to install anyway.");
                }
                if (mfgMods.Count > 0)
                {
                    return ControlErrors.NeedsConfirmation(
                        "ul_mfg_mods",
                        $"{card.GameName} has frame generation mods installed ({string.Join(", ", mfgMods)}). ReLimiter v4 warns about potential interactions with MFG mods.",
                        "Pass force: true (or --force) to install anyway.");
                }
            }

            if (!card.IsUlInstalled && await Task.Run(() => !string.IsNullOrEmpty(card.InstallPath) && FrameWarpService.IsInstalledIn(card.InstallPath)))
            {
                return ControlErrors.NeedsConfirmation(
                    "framewarp_conflict",
                    $"FrameWarp (Experimental) is installed in {card.GameName}. FrameWarp paces the game itself and asks for frame rate limiters to be off.",
                    "Keep ReLimiter's frame rate cap off, remove FrameWarp, or pass force: true (or --force) to install anyway.");
            }
        }
        else if (id == BackupComponents.DisplayCommander)
        {
            if (!card.IsDcInstalled && await Task.Run(() => !string.IsNullOrEmpty(card.InstallPath) && FrameWarpService.IsInstalledIn(card.InstallPath)))
            {
                return ControlErrors.NeedsConfirmation(
                    "framewarp_conflict",
                    $"FrameWarp (Experimental) is installed in {card.GameName}. FrameWarp paces the game itself and asks for frame rate limiters to be off.",
                    "Keep Display Commander's frame rate cap off, remove FrameWarp, or pass force: true (or --force) to install anyway.");
            }
        }
        else if (id == BackupComponents.OptiScaler && !ViewModel.Settings.OsFirstTimeWarningDismissed)
        {
            return ControlErrors.NeedsConfirmation(
                "optiscaler_first_time",
                "OptiScaler first-time setup notice: configure GPU type and DLSS input settings in RHI Settings → Components → OptiScaler before installing.",
                "Pass force: true (or --force) to install anyway.");
        }

        return null;
    }

    private string? BuildControlInstallNote(GameCardViewModel card, string id)
    {
        if (id != BackupComponents.ReLimiter || !card.IsUlInstalled) return null;
        if (UlV4Rules.MajorOf(card.UlInstalledVersion) != 3) return null;

        if (ViewModel.GetUlMajorChoice(card.GameName, card.Source ?? "") == "3")
            return "ReLimiter v3 installed (per-game major version override is set to v3).";
        if (ViewModel.GetUlPinnedVersion(card.GameName, card.Source ?? "") is { Length: > 0 } pin)
            return $"ReLimiter {card.UlInstalledVersion} installed (pinned to {pin}).";
        var verdict = ViewModel.UlV4VerdictFor(card);
        if (!string.IsNullOrWhiteSpace(verdict.Reason))
            return verdict.Reason;
        if (!string.IsNullOrWhiteSpace(verdict.Note))
            return $"ReLimiter v3 installed instead of v4: {verdict.Note}";
        return "ReLimiter v3 installed instead of v4.";
    }

    private async Task<ControlReply> UninstallForControlAsync(GameCardViewModel card, string id)
    {
        if (!IsComponentInstalled(card, id))
            return ControlReply.Success(ControlCommands.ComponentResult(card, id, IsComponentInstalled, changed: false));

        CrashReporter.Log($"[MainWindow.UninstallForControlAsync] '{card.GameName}' ({card.Source}) → {id}");
        // Vulkan ReShade: per-game files only, as the remove button does (the shared layer stays)
        if (id == BackupComponents.ReShade && card.RequiresVulkanInstall)
            await ViewModel.UninstallVulkanReShadeCommand.ExecuteAsync(card);
        else
            UninstallForTune(card, id);
        await FlushDispatcherAsync();
        RefreshAfterTune(card);
        card = CurrentControlCard(card);

        if (IsComponentInstalled(card, id))
            return ControlErrors.StillInstalled(id, ControlCommands.ActionMessage(card, id));
        return ControlReply.Success(ControlCommands.ComponentResult(card, id, IsComponentInstalled, changed: true));
    }

    // ── Extras (frame-generation unlocks), through the Extras rows' own code ──────

    /// <summary>The extras requests can change that are in this game. File checks: call off the UI thread.</summary>
    private List<string> InstalledExtras(GameCardViewModel card)
        => ControlExtraIds.Where(id => _detailPanelBuilder.TuneExtraInstalled(card, id)).ToList();

    private static IEnumerable<string> ControlExtraIds
        => ControlTargets.All.Where(t => t.Kind == ControlTargets.Kind.Extra).Select(t => t.AppId);

    /// <summary>Installed (read off the UI thread) and blocked (UI thread, as Tune reads it) for each extra.</summary>
    private async Task<List<ControlCommands.ExtraState>> ExtraStatesAsync(GameCardViewModel card)
    {
        var installed = await Task.Run(() => InstalledExtras(card));
        return ControlExtraIds
            .Select(id => new ControlCommands.ExtraState(id, installed.Contains(id), _detailPanelBuilder.TuneExtraBlocked(card, id)))
            .ToList();
    }

    private async Task<ControlCommands.ExtraState> ExtraStateAsync(GameCardViewModel card, string id)
        => (await ExtraStatesAsync(card)).Single(x => x.Id == id);

    /// <summary>
    /// Installs an extra the way its row does (prompts included, name picker left out: the row's default name).
    /// One that's already in the game is reinstalled, which brings RHI's newest staged build.
    /// </summary>
    private async Task<ControlReply> InstallExtraForControlAsync(GameCardViewModel card, string id, bool force)
    {
        var before = await ExtraStateAsync(card, id);
        if (!before.Installed && before.Blocked != null)
            return ControlErrors.ExtraBlocked(id, before.Blocked);
        if (!force && NeedsVacConfirmation(card))
        {
            return ControlErrors.NeedsConfirmation(
                "vac_protected",
                $"{card.GameName} uses Valve Anti-Cheat (VAC). Installing mods, ReShade, or DLLs into a VAC-protected game can result in a permanent VAC ban.",
                "Pass force: true (or --force) only if you play offline or know it is safe.");
        }
        var (option, optionError) = _detailPanelBuilder.TuneExtraResolveOption(card, id, "");
        if (optionError != null)
            return ControlErrors.ExtraBlocked(id, optionError);

        CrashReporter.Log($"[MainWindow.InstallExtraForControlAsync] '{card.GameName}' ({card.Source}) → {id}{(before.Installed ? " (reinstall)" : "")}{(force ? " [force]" : "")}");
        var error = await _detailPanelBuilder.InstallExtraForTuneAsync(card, id, option ?? "", Content?.XamlRoot);
        await FlushDispatcherAsync();
        RefreshAfterTune(card);
        card = CurrentControlCard(card);

        var after = await ExtraStateAsync(card, id);
        if (error != null || !after.Installed)
            return ControlErrors.ExtraFailed(id, error ?? $"{ControlTargets.NameOf(id)} wasn't installed.");
        return ControlReply.Success(ControlCommands.ExtraResult(after, changed: true, reinstalled: before.Installed));
    }

    private async Task<ControlReply> UninstallExtraForControlAsync(GameCardViewModel card, string id)
    {
        var before = await ExtraStateAsync(card, id);
        if (!before.Installed)
            return ControlReply.Success(ControlCommands.ExtraResult(before, changed: false));

        CrashReporter.Log($"[MainWindow.UninstallExtraForControlAsync] '{card.GameName}' ({card.Source}) → {id}");
        var error = await _detailPanelBuilder.UninstallExtraForTuneAsync(card, id);
        await FlushDispatcherAsync();
        RefreshAfterTune(card);
        card = CurrentControlCard(card);

        var after = await ExtraStateAsync(card, id);
        if (error != null || after.Installed)
            return ControlErrors.ExtraFailed(id, error ?? $"{ControlTargets.NameOf(id)} is still installed.");
        return ControlReply.Success(ControlCommands.ExtraResult(after, changed: true));
    }

    /// <summary>The card shown now for this game: a Refresh during the request replaces every card.</summary>
    private GameCardViewModel CurrentControlCard(GameCardViewModel card)
    {
        if (ViewModel.AllCards.Contains(card)) return card;
        return ViewModel.AllCards.FirstOrDefault(c => c.GameName.Equals(card.GameName, StringComparison.OrdinalIgnoreCase)
                                                      && string.Equals(c.Source, card.Source, StringComparison.OrdinalIgnoreCase))
               ?? card;
    }

    // ── Bulk install / uninstall ──────────────────────────────────────────────

    private async Task<ControlReply> RunBulkControlRequestAsync(bool installing, ControlRequest request)
    {
        var commandName = installing ? "bulk-install" : "bulk-uninstall";
        if (ControlTargets.Find(request.Component) is not { } target)
            return ControlErrors.BadComponent(commandName, request.Component);

        var opts = request.Options;
        bool all = opts?.TryGetValue("all", out var allVal) == true
                   && allVal.Equals("true", StringComparison.OrdinalIgnoreCase);
        bool force = opts?.TryGetValue("force", out var forceVal) == true
                     && forceVal.Equals("true", StringComparison.OrdinalIgnoreCase);
        bool reinstall = installing && opts?.TryGetValue("reinstall", out var riVal) == true
                         && riVal.Equals("true", StringComparison.OrdinalIgnoreCase);
        var rawGames = opts != null && opts.TryGetValue("games", out var gVal) ? gVal : null;

        var requestedNames = ParseBulkGameNames(rawGames);
        if (!all && requestedNames.Count == 0)
            return ControlReply.Fail(ControlErrorCodes.Usage,
                $"'{commandName}' needs either 'games' (list of game names) or 'all: true'.");

        var id = target.AppId;
        var results = new JsonArray();
        var targets = new List<GameCardViewModel>();
        int changed = 0, unchanged = 0, needsConfirmation = 0, skipped = 0, failed = 0;

        if (all)
        {
            IEnumerable<GameCardViewModel> pool = ViewModel.AllCards.Where(c => !c.IsHidden);
            if (!string.IsNullOrWhiteSpace(request.Store))
                pool = pool.Where(c => string.Equals(c.Source, request.Store, StringComparison.OrdinalIgnoreCase));
            var poolList = pool.OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase).ToList();

            if (!installing)
            {
                // For bulk-uninstall --all, only target games that currently have the component/extra installed
                if (target.Kind == ControlTargets.Kind.Extra)
                {
                    var installedSet = await Task.Run(() => poolList.Where(c => _detailPanelBuilder.TuneExtraInstalled(c, id)).ToHashSet());
                    targets = poolList.Where(installedSet.Contains).ToList();
                }
                else
                {
                    targets = poolList.Where(c => IsComponentInstalled(c, id)).ToList();
                }
            }
            else
            {
                targets = poolList;
            }
        }
        else
        {
            var seen = new HashSet<GameCardViewModel>();
            foreach (var entry in requestedNames)
            {
                var pipeIdx = entry.LastIndexOf('|');
                var gameName = pipeIdx > 0 ? entry[..pipeIdx].Trim() : entry;
                var store = pipeIdx > 0 ? entry[(pipeIdx + 1)..].Trim() : request.Store;
                var lookupReq = new ControlRequest(ControlPipe.ProtocolVersion, commandName, gameName, store);
                if (ControlCommands.FindGame(ViewModel.AllCards, lookupReq, out var found) is { } err)
                {
                    failed++;
                    results.Add(new JsonObject
                    {
                        ["game"] = gameName,
                        ["store"] = store,
                        ["status"] = "failed",
                        ["code"] = err.Error?.Code ?? ControlErrorCodes.NotFound,
                        ["message"] = err.Error?.Message,
                    });
                }
                else if (seen.Add(found))
                {
                    targets.Add(found);
                }
            }
        }

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = $"{commandName} {target.Name} ({targets.Count} games)";
        try
        {
            CrashReporter.Log($"[MainWindow.RunBulkControlRequestAsync] {commandName} {target.Name} across {targets.Count} game(s) (force={force}, reinstall={reinstall})");

            // Check all folders off the UI thread in one batch
            var foldersFound = await Task.Run(() => targets.ToDictionary(c => c, c => ControlCommands.FolderExists(c.InstallPath)));

            for (int i = 0; i < targets.Count; i++)
            {
                if (IsShuttingDown) break;
                var card = targets[i];
                _controlBusyWith = $"{commandName} {target.Name} ({i + 1}/{targets.Count}: {card.GameName})";
                bool folderFound = foldersFound.GetValueOrDefault(card);

                var context = new ControlCommands.RefusalContext(
                    _tuneBusyGames.Contains(MainViewModel.DisplayModeKey(card)),
                    folderFound,
                    ViewModel.Settings.LumaRenodxCombinedWarningDismissed);

                if (ControlCommands.Refusal(card, id, installing, context) is { } refusal)
                {
                    skipped++;
                    results.Add(new JsonObject
                    {
                        ["game"] = card.GameName,
                        ["store"] = card.Source,
                        ["status"] = "skipped",
                        ["code"] = refusal.Error?.Code,
                        ["message"] = refusal.Error?.Message,
                    });
                    continue;
                }

                if (target.Kind == ControlTargets.Kind.Extra)
                {
                    var item = await RunBulkExtraStepAsync(card, id, installing, force, reinstall);
                    ClassifyBulkOutcome(item, ref changed, ref unchanged, ref needsConfirmation, ref skipped, ref failed);
                    results.Add(item);
                }
                else
                {
                    var item = await RunBulkComponentStepAsync(card, id, installing, force, reinstall);
                    ClassifyBulkOutcome(item, ref changed, ref unchanged, ref needsConfirmation, ref skipped, ref failed);
                    results.Add(item);
                }
            }

            // Save library & refresh UI once for the whole batch
            await FlushDispatcherAsync();
            ViewModel.SaveLibraryPublic();
            if (_detailPanelBuilder.CurrentDetailCard is { } selected)
            {
                var current = CurrentControlCard(selected);
                PopulateDetailPanel(current);
                BuildOverridesPanel(current);
            }
            RefreshTuneButtons();

            return ControlReply.Success(new JsonObject
            {
                ["component"] = target.Name,
                ["action"] = installing ? (reinstall ? "reinstall" : "install") : "uninstall",
                ["total"] = results.Count,
                ["changed"] = changed,
                ["unchanged"] = unchanged,
                ["needsConfirmation"] = needsConfirmation,
                ["skipped"] = skipped,
                ["failed"] = failed,
                ["results"] = results,
            });
        }
        finally
        {
            _controlBusyWith = null;
            _controlGate.Release();
        }
    }

    private async Task<JsonObject> RunBulkComponentStepAsync(GameCardViewModel card, string id, bool installing, bool force, bool reinstall)
    {
        if (installing)
        {
            if (!reinstall && ControlCommands.NothingToInstall(card, id, IsComponentInstalled))
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "unchanged",
                };
            }

            if (!force && await CheckControlInstallConfirmationAsync(card, id) is { } confirmReply)
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "needs_confirmation",
                    ["reason"] = confirmReply.Error?.Reason,
                    ["message"] = confirmReply.Error?.Message,
                    ["hint"] = confirmReply.Error?.Hint,
                };
            }

            if (reinstall && IsComponentInstalled(card, id))
            {
                if (id == BackupComponents.ReShade && card.RequiresVulkanInstall)
                    await ViewModel.UninstallVulkanReShadeCommand.ExecuteAsync(card);
                else
                    UninstallForTune(card, id);
                await FlushDispatcherAsync();
                card = CurrentControlCard(card);
            }

            bool updating = IsComponentInstalled(card, id);
            var before = ControlCommands.Snapshot(card, id);
            if (id == BackupComponents.OptiScaler)
                await _installEventHandler.InstallOptiScalerAsync(card, null, skipDialogs: true);
            else
                await InstallForRestoreAsync(card, id);
            await FlushDispatcherAsync();
            card = CurrentControlCard(card);

            if (!IsComponentInstalled(card, id))
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "failed",
                    ["message"] = ControlCommands.ActionMessage(card, id) ?? $"{BackupComponents.Label(id)} wasn't installed.",
                };
            }
            if (updating && !reinstall && ControlCommands.Snapshot(card, id) == before)
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "failed",
                    ["message"] = ControlCommands.ActionMessage(card, id) ?? $"{BackupComponents.Label(id)} wasn't updated.",
                };
            }

            var comp = ControlCommands.ComponentResult(card, id, IsComponentInstalled, changed: true, note: BuildControlInstallNote(card, id));
            var ok = new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["status"] = "changed",
                ["version"] = comp["version"]?.DeepClone(),
                ["file"] = comp["file"]?.DeepClone(),
            };
            if (comp["note"] != null) ok["note"] = comp["note"]!.DeepClone();
            return ok;
        }
        else
        {
            if (!IsComponentInstalled(card, id))
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "unchanged",
                };
            }

            if (id == BackupComponents.ReShade && card.RequiresVulkanInstall)
                await ViewModel.UninstallVulkanReShadeCommand.ExecuteAsync(card);
            else
                UninstallForTune(card, id);
            await FlushDispatcherAsync();
            card = CurrentControlCard(card);

            if (IsComponentInstalled(card, id))
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "failed",
                    ["message"] = ControlCommands.ActionMessage(card, id) ?? $"{BackupComponents.Label(id)} is still installed.",
                };
            }

            return new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["status"] = "changed",
            };
        }
    }

    private async Task<JsonObject> RunBulkExtraStepAsync(GameCardViewModel card, string id, bool installing, bool force, bool reinstall)
    {
        var before = await ExtraStateAsync(card, id);
        if (installing)
        {
            if (before.Installed && !reinstall)
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "unchanged",
                };
            }
            if (!before.Installed && before.Blocked != null)
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "skipped",
                    ["message"] = before.Blocked,
                };
            }
            if (!force && NeedsVacConfirmation(card))
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "needs_confirmation",
                    ["reason"] = "vac_protected",
                    ["message"] = $"{card.GameName} uses Valve Anti-Cheat (VAC).",
                };
            }
            var (option, optionError) = _detailPanelBuilder.TuneExtraResolveOption(card, id, "");
            if (optionError != null)
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "skipped",
                    ["message"] = optionError,
                };
            }

            var error = await _detailPanelBuilder.InstallExtraForTuneAsync(card, id, option ?? "", Content?.XamlRoot);
            await FlushDispatcherAsync();
            card = CurrentControlCard(card);
            var after = await ExtraStateAsync(card, id);
            if (error != null || !after.Installed)
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "failed",
                    ["message"] = error ?? $"{ControlTargets.NameOf(id)} wasn't installed.",
                };
            }
            return new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["status"] = "changed",
            };
        }
        else
        {
            if (!before.Installed)
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "unchanged",
                };
            }
            var error = await _detailPanelBuilder.UninstallExtraForTuneAsync(card, id);
            await FlushDispatcherAsync();
            card = CurrentControlCard(card);
            var after = await ExtraStateAsync(card, id);
            if (error != null || after.Installed)
            {
                return new JsonObject
                {
                    ["game"] = card.GameName,
                    ["store"] = card.Source,
                    ["status"] = "failed",
                    ["message"] = error ?? $"{ControlTargets.NameOf(id)} is still installed.",
                };
            }
            return new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["status"] = "changed",
            };
        }
    }

    private static void ClassifyBulkOutcome(JsonObject item, ref int changed, ref int unchanged, ref int needsConfirmation, ref int skipped, ref int failed)
    {
        switch (item["status"]?.GetValue<string>())
        {
            case "changed": changed++; break;
            case "unchanged": unchanged++; break;
            case "needs_confirmation": needsConfirmation++; break;
            case "skipped": skipped++; break;
            default: failed++; break;
        }
    }

    private static List<string> ParseBulkGameNames(string? raw)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return list;
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('['))
        {
            try
            {
                if (JsonNode.Parse(trimmed) is JsonArray arr)
                {
                    foreach (var node in arr)
                    {
                        var s = node?.GetValue<string>()?.Trim();
                        if (!string.IsNullOrEmpty(s)) list.Add(s);
                    }
                    return list;
                }
            }
            catch (JsonException) { /* fall through to delimiter split */ }
        }
        foreach (var part in trimmed.Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!string.IsNullOrEmpty(part)) list.Add(part);
        }
        if (list.Count == 1 && !trimmed.Contains('\n') && !trimmed.Contains(';'))
        {
            // Support simple comma-separated CLI lists when not using JSON array or semicolons
            var commaParts = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (commaParts.Length > 1) return commaParts.ToList();
        }
        return list;
    }
}
