// MainWindow.Control.OptiScaler.cs -- control pipe commands for a game's OptiScaler version and DLL name
// (optiscaler-settings) and the DLSS 5 Neural Sliders add-on (install / uninstall neural-sliders).
// OptiScaler.ini is component-config's (MainWindow.Control.Files.cs).

using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private async Task<ControlReply> RunOptiScalerSettingsForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request);
        if (error != null) return error;
        var store = card.Source ?? "";
        var channelOpt = ControlCommands.OptValue(request.Options, "channel");
        var releaseOpt = ControlCommands.OptValue(request.Options, "release");
        var dllOpt = ControlCommands.OptValue(request.Options, "dll-name");
        bool reinstall = ControlCommands.OptFlag(request.Options, "reinstall");
        bool force = ControlCommands.OptFlag(request.Options, "force");
        if (channelOpt == null && releaseOpt == null && dllOpt == null && !reinstall)
            return ControlReply.Success(await OptiScalerSettingsResultAsync(card, false));

        // ── Check everything before changing anything ──
        var variant = ViewModel.GetOsVariant(card.GameName, store);
        var newVariant = variant;
        if (channelOpt != null)
        {
            var all = OsVariants.All();
            var match = ControlCommands.MatchName(all.Select(v => v.Label), channelOpt) is { } label ? all.First(v => v.Label == label).Value
                : ControlCommands.MatchName(all.Select(v => v.Value), channelOpt);
            if (match == null)
                return ControlErrors.Usage($"Unknown OptiScaler channel '{channelOpt}'.", "Use one of: " + string.Join(", ", all.Select(v => v.Label)) + ".");
            newVariant = match;
        }
        // A pin belongs to its channel: another channel starts at its latest
        var pin = ViewModel.GetOsNightlyBuild(card.GameName, store);
        var newPin = newVariant == variant ? pin : "";
        if (releaseOpt != null && (releaseOpt.Equals("latest", StringComparison.OrdinalIgnoreCase) || ControlCommands.IsDefaultWord(releaseOpt)))
            newPin = "";
        else if (releaseOpt != null && newVariant == OsVariants.Nightly)
        {
            var date = releaseOpt.Replace("-", "");
            if (_optiScalerService.AvailableNightlyBuilds.Count == 0) await _optiScalerService.FetchAvailableNightlyBuildsAsync();
            if (date.Length != 8 || !date.All(char.IsDigit)
                || (!_optiScalerService.AvailableNightlyBuilds.Contains(date) && !_optiScalerService.IsNightlyBuildStaged(date)))
                return ControlErrors.Usage($"There's no OptiScaler nightly build '{releaseOpt}'.",
                    "Newest builds: " + string.Join(", ", _optiScalerService.AvailableNightlyBuilds.Take(10)) + ".");
            newPin = date;
        }
        else if (releaseOpt != null)
        {
            if (!OsReleaseService.SupportsPinning(newVariant))
                return ControlErrors.Refused($"{OsVariants.Label(newVariant)} has no releases to pick from.");
            if (await Task.Run(() => OsReleaseService.ListAsync(newVariant)) is not { } releases)
                return ControlErrors.Failed("The OptiScaler releases couldn't be read (offline, or GitHub's limit).");
            if (ControlCommands.MatchName(releases.Select(r => r.Tag), releaseOpt) is not { } tag)
                return ControlErrors.Usage($"There's no {OsVariants.Label(newVariant)} release '{releaseOpt}'.",
                    "Newest: " + string.Join(", ", releases.Take(10).Select(r => r.Tag)) + ".");
            newPin = tag;
        }
        bool versionChanges = newVariant != variant || newPin != pin;

        string? dllName = null;
        if (dllOpt != null)
        {
            if (ViewModel.GetOsAsiMode(card.GameName))
                return ControlErrors.Refused("OptiScaler loads as an ASI in this game, so it has no DLL name.", "Turn off 'Load OptiScaler as ASI' in its settings in RHI first.");
            var (items, selected) = _detailPanelBuilder.GetOsDllNameChoices(card);
            dllName = ControlCommands.IsDefaultWord(dllOpt) ? DllOverrideService.PlaceholderName
                : ControlCommands.MatchName(items, dllOpt) ?? ControlCommands.MatchName(items, dllOpt + ".dll");
            if (dllName == null)
                return ControlErrors.Usage($"OptiScaler can't use the DLL name '{dllOpt}' in {card.GameName}.",
                    "Use one of: default, " + string.Join(", ", items.Where(i => i != DllOverrideService.PlaceholderName)) + ".");
            if (dllName == selected) dllName = null;
            // The app backs up a file that already has the name; a script gets a refusal instead
            else if (card.IsOsInstalled && dllName != DllOverrideService.PlaceholderName && !dllName.Equals(card.OsInstalledFile, StringComparison.OrdinalIgnoreCase)
                     && await Task.Run(() => File.Exists(Path.Combine(card.InstallPath!, dllName))))
                return ControlErrors.Refused($"{dllName} is already in {card.GameName}'s folder and isn't OptiScaler's.", "Use another name, or uninstall OptiScaler first.");
        }
        if (!versionChanges && dllName == null && !reinstall)
            return ControlReply.Success(await OptiScalerSettingsResultAsync(card, false));

        bool wasInstalled = card.IsOsInstalled;
        if (ControlGameBusy(card) is { } busy) return busy;
        if (card.IsRunning && (wasInstalled || reinstall)) return ControlErrors.GameRunning(card.GameName);
        if (reinstall)
        {
            var context = new ControlCommands.RefusalContext(false, true, ViewModel.Settings.LumaRenodxCombinedWarningDismissed);
            if (ControlCommands.Refusal(card, BackupComponents.OptiScaler, true, context) is { } refusal) return refusal;
            if (!force && await CheckControlInstallConfirmationAsync(card, BackupComponents.OptiScaler) is { } confirm) return confirm;
        }
        else if (versionChanges && wasInstalled && !force)
            return ControlErrors.NeedsConfirmation("optiscaler_uninstalled",
                $"Changing the OptiScaler version uninstalls it from {card.GameName}.",
                "Pass reinstall (--reinstall) to install the new version straight away, or force: true (--force) to only uninstall it.");

        return await RunGatedControlChangeAsync($"optiscaler-settings {card.GameName}", async () =>
        {
            if (newPin.Length > 0 && newPin != pin) // download first: a failed download changes nothing
            {
                bool ready;
                if (newVariant == OsVariants.Nightly)
                {
                    if (!_optiScalerService.IsNightlyBuildStaged(newPin))
                        await Task.Run(() => _optiScalerService.EnsureNightlyBuildStagingAsync(newPin));
                    ready = _optiScalerService.IsNightlyBuildStaged(newPin);
                }
                else ready = await Task.Run(() => OsReleaseService.EnsurePinnedAsync(newVariant, newPin, null, LifetimeToken)) != null;
                if (!ready) return ControlErrors.Failed($"OptiScaler {newPin} couldn't be downloaded, so nothing was changed.");
            }
            if (versionChanges)
            {
                // As the ⚙ does: another version's files would stay behind. First, so a failure changes nothing
                if (wasInstalled && !_optiScalerService.Uninstall(card))
                    return ControlErrors.Failed($"OptiScaler couldn't be removed from {card.GameName} (its files are in use), so nothing was changed.");
                ViewModel.SetOsNightlyBuild(card.GameName, null, store);
                ViewModel.SetOsVariant(card.GameName, newVariant, store);
                if (newPin.Length > 0) ViewModel.SetOsNightlyBuild(card.GameName, newPin, store);
                if (wasInstalled)
                {
                    card.NotifyAll();
                    await FlushDispatcherAsync();
                }
            }
            if (dllName != null && !_detailPanelBuilder.ApplyOsDllName(card, card.GameName, dllName, out var nameError))
                return ControlErrors.Refused($"OptiScaler's DLL name wasn't changed in {card.GameName}: {nameError}"
                                             + (versionChanges ? " The version was changed." : ""));
            if (reinstall)
            {
                await _installEventHandler.InstallOptiScalerAsync(card, null, skipDialogs: true);
                await FlushDispatcherAsync();
            }
            RefreshAfterTune(card);
            card = CurrentControlCard(card);
            if (reinstall && !card.IsOsInstalled)
                return ControlErrors.NotInstalled(BackupComponents.OptiScaler, ControlCommands.ActionMessage(card, BackupComponents.OptiScaler));
            return ControlReply.Success(await OptiScalerSettingsResultAsync(card, true));
        });
    }

    private async Task<JsonObject> OptiScalerSettingsResultAsync(GameCardViewModel card, bool changed)
    {
        var store = card.Source ?? "";
        var variant = ViewModel.GetOsVariant(card.GameName, store);
        var pin = ViewModel.GetOsNightlyBuild(card.GameName, store);
        var (names, name) = _detailPanelBuilder.GetOsDllNameChoices(card);
        var releases = new List<string>();
        if (variant == OsVariants.Nightly) releases = _optiScalerService.AvailableNightlyBuilds.ToList();
        else if (OsReleaseService.SupportsPinning(variant) && await Task.Run(() => OsReleaseService.ListAsync(variant)) is { } list)
            releases = list.Select(r => r.Tag).ToList();
        return new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["changed"] = changed,
            ["installed"] = card.IsOsInstalled,
            ["version"] = card.IsOsInstalled ? card.OsInstalledVersion : null,
            ["installedAs"] = card.IsOsInstalled ? card.OsInstalledFile : null,
            ["channel"] = OsVariants.Label(variant),
            ["release"] = pin.Length == 0 ? "latest" : pin,
            ["dllName"] = ViewModel.GetOsAsiMode(card.GameName) ? OptiScalerService.AsiName : name == DllOverrideService.PlaceholderName ? "default" : name,
            ["available"] = new JsonObject
            {
                ["channels"] = JsonNames(OsVariants.All().Select(v => v.Label)),
                ["releases"] = JsonNames(releases.Take(20)),
                ["dllNames"] = JsonNames(names.Where(n => n != DllOverrideService.PlaceholderName)),
            },
        };
    }

    // ── DLSS 5 Neural Sliders ─────────────────────────────────────────────────

    private async Task<ControlReply> ChangeNeuralSlidersForControlAsync(GameCardViewModel card, bool installing, bool force)
    {
        var id = ControlTargets.NeuralSlidersId;
        var before = await NrStateAsync(card);
        if (before.SlidersInstalled == installing) return ControlReply.Success(ControlCommands.SlidersResult(before, changed: false));
        if (installing && before.SlidersBlocked is { } blocked) return ControlErrors.ExtraBlocked(id, blocked);
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
        if (installing && !force && NeedsVacConfirmation(card)) return VacConfirmation(card);

        CrashReporter.Log($"[MainWindow.ChangeNeuralSlidersForControlAsync] '{card.GameName}' ({card.Source}) → {(installing ? "install" : "uninstall")}");
        var service = App.Services.GetRequiredService<NeuralSlidersService>();
        var path = card.InstallPath!;
        bool ok = await Task.Run(async () => installing ? await service.InstallAsync(path) : service.Uninstall(path));
        await FlushDispatcherAsync();
        RefreshAfterTune(card);
        card = CurrentControlCard(card);

        var after = await NrStateAsync(card);
        if (!ok || after.SlidersInstalled != installing)
            return ControlErrors.ExtraFailed(id, installing ? "Neural Sliders wasn't installed." : "Neural Sliders is still installed.");
        return ControlReply.Success(ControlCommands.SlidersResult(after, changed: true));
    }
}
