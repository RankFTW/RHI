// MainWindow.Control.Experimental.cs — control pipe: install / remove for the Experimental section's items (Reflex2Warp),
// through the same view model methods as the row.

using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Installed and version (read off the UI thread), and why it can't go in (RHI's reason), as its row shows them.</summary>
    private async Task<ControlCommands.ExtraState> Reflex2WarpStateAsync(GameCardViewModel card)
    {
        var path = card.InstallPath ?? "";
        var (installed, version) = await Task.Run(() => (Reflex2WarpService.IsInstalledIn(path), Reflex2WarpService.InstalledVersion(path)));
        var blocked = FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalReflex2Warp)
            ? "RHI doesn't offer it right now." : ViewModel.Reflex2WarpBlock(card)?.Long;
        return new ControlCommands.ExtraState(ControlTargets.Reflex2WarpId, installed, blocked, version);
    }

    /// <summary>Installs (or reinstalls, which brings the newest release) or removes Reflex2Warp.</summary>
    private async Task<ControlReply> ChangeReflex2WarpForControlAsync(GameCardViewModel card, bool installing, bool force)
    {
        var id = ControlTargets.Reflex2WarpId;
        var before = await Reflex2WarpStateAsync(card);
        if (!installing && !before.Installed) return ControlReply.Success(ControlCommands.ExtraResult(before, changed: false));
        if (installing && before.Blocked is { } blocked) return ControlErrors.ExtraBlocked(id, blocked);
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
        if (installing && !force)
        {
            if (NeedsVacConfirmation(card)) return VacConfirmation(card);
            if (!before.Installed && await Task.Run(() => MainViewModel.Reflex2WarpConflictsWithFrameWarp(card)))
                return ControlErrors.NeedsConfirmation("framewarp_conflict",
                    $"FrameWarp (Experimental) is installed in {card.GameName}. It does the same job as Reflex2Warp: use one of them.",
                    "Remove FrameWarp first, or pass force: true (or --force) to install anyway.");
        }

        CrashReporter.Log($"[MainWindow.ChangeReflex2WarpForControlAsync] '{card.GameName}' ({card.Source}) → {(installing ? "install" : "uninstall")}");
        string? error = null;
        if (installing) error = await ViewModel.InstallReflex2WarpAsync(card);
        else await ViewModel.UninstallReflex2WarpAsync(card);
        await FlushDispatcherAsync();
        RefreshAfterTune(card);
        card = CurrentControlCard(card);

        var after = await Reflex2WarpStateAsync(card);
        if (error != null || after.Installed != installing)
            return ControlErrors.ExtraFailed(id, error ?? (installing ? "Reflex2Warp wasn't installed." : "Reflex2Warp is still installed."));
        return ControlReply.Success(ControlCommands.ExtraResult(after, changed: true, reinstalled: installing && before.Installed));
    }
}
