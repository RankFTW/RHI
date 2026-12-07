// MainWindow.Control.cs -- runs RHI.Cli requests from the control pipe (ControlPipeServer) on the UI thread.
// Installs go through the helpers backup restore and Tune use (InstallForTuneAsync, UninstallForTune), so the card
// updates as if its button was clicked, and any dialog those flows show appears in the window while the request waits.
// What a request may do and what it gets back is in Services/ControlCommands.cs.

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
        if (command is not ("list" or "status" or "install" or "uninstall") && !IsExpandedGameCommand(command))
            return ControlErrors.UnknownCommand(request.Command);
        if (ControlLoading)
            return ControlErrors.Loading();
        if (IsExpandedGameCommand(command))
            return await RunExpandedGameControlRequestAsync(command, request);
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

        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = $"{command} {target.Name} {card.GameName}";
        try
        {
            if (target.Kind == ControlTargets.Kind.Extra)
                return installing ? await InstallExtraForControlAsync(card, id) : await UninstallExtraForControlAsync(card, id);
            return installing ? await InstallForControlAsync(card, id) : await UninstallForControlAsync(card, id);
        }
        finally
        {
            _controlBusyWith = null;
            _controlGate.Release();
        }
    }

    private async Task<ControlReply> InstallForControlAsync(GameCardViewModel card, string id)
    {
        if (ControlCommands.NothingToInstall(card, id, IsComponentInstalled))
            return ControlReply.Success(ControlCommands.ComponentResult(card, id, IsComponentInstalled, changed: false));

        bool updating = IsComponentInstalled(card, id);
        var before = ControlCommands.Snapshot(card, id);
        CrashReporter.Log($"[MainWindow.InstallForControlAsync] '{card.GameName}' ({card.Source}) → {id}{(updating ? " (update)" : "")}");
        await InstallForTuneAsync(card, id, Content?.XamlRoot);
        await FlushDispatcherAsync();
        RefreshAfterTune(card);
        card = CurrentControlCard(card);

        if (!IsComponentInstalled(card, id))
            return ControlErrors.NotInstalled(id, ControlCommands.ActionMessage(card, id));
        if (updating && ControlCommands.Snapshot(card, id) == before)
            return ControlErrors.NotUpdated(id, ControlCommands.ActionMessage(card, id));
        return ControlReply.Success(ControlCommands.ComponentResult(card, id, IsComponentInstalled, changed: true));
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
    private async Task<ControlReply> InstallExtraForControlAsync(GameCardViewModel card, string id)
    {
        var before = await ExtraStateAsync(card, id);
        if (!before.Installed && before.Blocked != null)
            return ControlErrors.ExtraBlocked(id, before.Blocked);
        var (option, optionError) = _detailPanelBuilder.TuneExtraResolveOption(card, id, "");
        if (optionError != null)
            return ControlErrors.ExtraBlocked(id, optionError);

        CrashReporter.Log($"[MainWindow.InstallExtraForControlAsync] '{card.GameName}' ({card.Source}) → {id}{(before.Installed ? " (reinstall)" : "")}");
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
}
