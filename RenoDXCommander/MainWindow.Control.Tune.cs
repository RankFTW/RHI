// MainWindow.Control.Tune.cs -- control pipe commands for Tune presets: tune-list, tune-options, tune-preset (add,
// edit, rename, move, hide, show, delete, reset), tune and untune. Planning, running and undoing are the Tune button's
// own methods (MainWindow.Tune.cs); only its dialogs are left out.

using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private async Task<ControlReply?> CheckGraphicsStepsAsync(GameCardViewModel card, IEnumerable<string> ids)
    {
        foreach (var id in ids.Distinct())
        {
            if (id == TuneComponentIds.NeuralRendering && await Task.Run(() => NrNexusBridgeInstall.HasLayout(card.InstallPath)))
                return BridgeInUse();
            var component = id.StartsWith(TuneComponentIds.ExtraPrefix, StringComparison.Ordinal)
                ? id[TuneComponentIds.ExtraPrefix.Length..] : id;
            if (await CheckGraphicsComponentAsync(card, component) is { } blocked) return blocked;
        }
        return null;
    }

    private ControlCommands.TuneLists TuneListsForControl()
    {
        var dlss = App.Services.GetRequiredService<IDlssStreamlineService>();
        return new ControlCommands.TuneLists
        {
            DllVersions = new Dictionary<string, IReadOnlyList<string>>
            {
                [nameof(TunePreset.DlssSr)] = dlss.DlssVersions,
                [nameof(TunePreset.DlssRr)] = dlss.DlssdVersions,
                [nameof(TunePreset.DlssFg)] = dlss.DlssgVersions,
                [nameof(TunePreset.Streamline)] = dlss.StreamlineVersions,
            },
            NrDllVersions = dlss.DlssnrVersions,
            NrMethods = DetailPanelBuilder.TuneNrMethods,
            NrAddonVersions = DetailPanelBuilder.NrAddonVersionsFor,
            OsDllNames = OptiScalerService.SupportedDllNames,
            ExtraOptions = _detailPanelBuilder.TuneExtraOptions,
        };
    }

    private ControlReply BuildTuneListReply()
    {
        var store = ViewModel.TunePresetStore;
        var tuned = new JsonArray();
        foreach (var (key, st) in store.Snapshot().Games.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var game = GameKey.Parse(key);
            tuned.Add(new JsonObject { ["game"] = game.Name, ["store"] = game.Store, ["preset"] = st.PresetName, ["tunedUtc"] = st.TunedUtc.ToString("s") + "Z" });
        }
        return ControlReply.Success(new JsonObject
        {
            ["shownOnGamePages"] = ViewModel.TunePresetsOn,
            ["presets"] = new JsonArray(store.Presets.Select(p => (JsonNode)ControlCommands.TunePresetJson(p, store.CountTunedWith(p.Id))).ToArray()),
            ["tunedGames"] = tuned,
        });
    }

    /// <summary>Every setting a preset can hold and the values it takes.</summary>
    private ControlReply BuildTuneOptionsReply()
    {
        var lists = TuneListsForControl();
        JsonArray Dll(string field, bool driverOverride) => JsonNames(new[] { "leave", "newest", "custom" }
            .Concat(driverOverride ? new[] { "nvidia-override" } : Array.Empty<string>()).Concat(lists.DllVersions[field]));
        var settings = new JsonObject
        {
            [nameof(TunePreset.ReShade)] = JsonNames(["on", "leave"]),
            [nameof(TunePreset.HdrMod)] = JsonNames(["leave", "renodx", "luma", "renodx-else-luma"]),
            [nameof(TunePreset.FrameLimiter)] = JsonNames(["leave", "relimiter", "display-commander"]),
            [nameof(TunePreset.DofFix)] = JsonNames(["on", "leave"]),
            [nameof(TunePreset.OptiScaler)] = JsonNames(["on", "leave"]),
            [nameof(TunePreset.OsDllName)] = JsonNames(lists.OsDllNames.Prepend("default")),
            [nameof(TunePreset.NrMethod)] = JsonNames(lists.NrMethods.Select(ControlCommands.NrMethodName).Prepend("auto").Prepend("leave")),
            [nameof(TunePreset.NrDllVersion)] = JsonNames(lists.NrDllVersions.Prepend("latest")),
            [nameof(TunePreset.DlssSr)] = Dll(nameof(TunePreset.DlssSr), true),
            [nameof(TunePreset.DlssRr)] = Dll(nameof(TunePreset.DlssRr), true),
            [nameof(TunePreset.DlssFg)] = Dll(nameof(TunePreset.DlssFg), true),
            [nameof(TunePreset.Streamline)] = Dll(nameof(TunePreset.Streamline), false),
        };
        var addons = new JsonObject();
        foreach (var m in lists.NrMethods) addons[ControlCommands.NrMethodName(m)] = JsonNames(lists.NrAddonVersions(m).Prepend("latest"));
        settings[nameof(TunePreset.NrAddonVersion)] = addons;
        foreach (var id in TuneComponentIds.ExtraOrder)
            settings[ControlTargets.NameOf(id)] = JsonNames(new[] { "on", "leave" }.Concat(lists.ExtraOptions(id)));
        foreach (var item in TuneItems.All)
            settings[item.Key] = JsonNames(ControlCommands.ChoiceNames(item).Prepend("leave"));
        return ControlReply.Success(new JsonObject
        {
            ["maxPresets"] = TunePresetStore.MaxPresets,
            ["maxNameLength"] = TunePresetStore.MaxNameLength,
            ["settings"] = settings,
        });
    }

    private (TunePreset? Preset, ControlReply? Error) FindTunePreset(string? name)
    {
        var presets = ViewModel.TunePresetStore.Presets;
        var names = "Presets: " + string.Join(", ", presets.Select(p => p.Name)) + ".";
        if (string.IsNullOrWhiteSpace(name)) return (null, ControlErrors.Usage("Which Tune preset?", names));
        if (presets.FirstOrDefault(p => p.Id.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) is { } byId) return (byId, null);
        return ControlCommands.MatchName(presets.Select(p => p.Name), name) is { } match
            ? (presets.First(p => p.Name == match), null)
            : (null, ControlReply.Fail(ControlErrorCodes.NotFound, $"No Tune preset called '{name}'.", names));
    }

    /// <summary>Creates or changes a preset. Every value is checked on a copy first, so a bad one changes nothing.</summary>
    private Task<ControlReply> RunTunePresetForControlAsync(ControlRequest request)
    {
        var o = request.Options;
        var action = request.Value?.Trim().ToLowerInvariant() ?? "";
        var name = ControlCommands.OptValue(o, "preset");
        var newName = ControlCommands.OptValue(o, "new-name");
        var store = ViewModel.TunePresetStore;

        TunePreset? preset = null;
        if (action != "add")
        {
            (preset, var missing) = FindTunePreset(name);
            if (missing != null) return Task.FromResult(missing);
        }

        ControlReply Done(string id, bool changed) => ControlReply.Success(new JsonObject
        {
            ["changed"] = changed,
            ["preset"] = store.Get(id) is { } now ? ControlCommands.TunePresetJson(now, store.CountTunedWith(id)) : null,
        });

        ControlReply Run()
        {
            switch (action)
            {
                case "add":
                {
                    if (store.ValidateName(name, null) is { } bad) return ControlErrors.Usage(bad);
                    if (store.Presets.Count >= TunePresetStore.MaxPresets)
                        return ControlErrors.Refused($"There are already {TunePresetStore.MaxPresets} Tune presets, the most RHI keeps.", "Delete one first.");
                    var source = TunePresetStore.CreateBuiltIn();
                    if (ControlCommands.OptValue(o, "copy-from") is { } from)
                    {
                        if (ControlTargets.Normalize(from) is "empty" or "none") source = new TunePreset();
                        else
                        {
                            var (copied, missing) = FindTunePreset(from);
                            if (missing != null) return missing;
                            source = copied!;
                        }
                    }
                    if (Change(source, out _) is { } error) return error;
                    if (ViewModel.AddTunePreset(name!) is not { } id) return ControlErrors.Failed("The preset wasn't added.");
                    source.Id = id;
                    ViewModel.UpdateTunePreset(source);
                    return Done(id, true);
                }
                case "edit":
                {
                    if (Change(preset!, out bool any) is { } error) return error;
                    if (!any) return ControlErrors.Usage("Nothing to change.", "Pass set (--set Name=Value) or unset (--unset \"A;B\"). 'tune options' lists the settings.");
                    return ViewModel.UpdateTunePreset(preset!) ? Done(preset!.Id, true) : ControlErrors.Failed("The preset wasn't saved.");
                }
                case "rename":
                    if (store.ValidateName(newName, preset!.Id) is { } badName) return ControlErrors.Usage(badName);
                    return ViewModel.RenameTunePreset(preset.Id, newName!) ? Done(preset.Id, true) : ControlErrors.Failed("The preset wasn't renamed.");
                case "move":
                {
                    var direction = ControlCommands.OptValue(o, "direction")?.ToLowerInvariant();
                    if (direction is not ("up" or "down")) return ControlErrors.Usage($"Unknown direction '{direction}'.", "Use up or down.");
                    var before = store.Presets.Select(p => p.Id).ToList();
                    ViewModel.MoveTunePreset(preset!.Id, direction == "up" ? -1 : 1);
                    return Done(preset.Id, !before.SequenceEqual(store.Presets.Select(p => p.Id)));
                }
                case "hide" or "show":
                    bool hide = action == "hide";
                    ViewModel.SetTunePresetHidden(preset!.Id, hide);
                    return Done(preset.Id, preset.Hidden != hide);
                case "reset":
                    if (!TunePresetStore.IsBuiltIn(preset!.Id)) return ControlErrors.Refused($"Only {TunePresetStore.BuiltInName} can be reset.", "Edit or delete the preset instead.");
                    if (!ControlCommands.OptFlag(o, "force"))
                        return ControlErrors.NeedsConfirmation("preset_reset", $"Resetting {preset.Name} drops the changes made to it.");
                    return ViewModel.ResetBuiltInTunePreset() ? Done(preset.Id, true) : ControlErrors.Failed("The preset wasn't reset.");
                case "delete":
                    if (TunePresetStore.IsBuiltIn(preset!.Id)) return ControlErrors.Refused($"{preset.Name} is RHI's own preset and can't be deleted.", "Hide it instead.");
                    if (!ControlCommands.OptFlag(o, "force"))
                        return ControlErrors.NeedsConfirmation("preset_delete", $"Deleting {preset.Name} can't be undone. Games tuned with it stay tuned and can still be untuned.");
                    return ViewModel.DeleteTunePreset(preset.Id)
                        ? ControlReply.Success(new JsonObject { ["changed"] = true, ["deleted"] = preset.Name })
                        : ControlErrors.Failed("The preset wasn't deleted.");
                default:
                    return ControlErrors.Usage($"Unknown Tune preset action '{action}'.", "Use add, edit, rename, move, hide, show, reset or delete.");
            }
        }

        ControlReply? Change(TunePreset target, out bool any)
        {
            any = false;
            if (!ControlCommands.TryParseValues(ControlCommands.OptValue(o, "set"), out var values, out var error)) return ControlErrors.Usage(error!);
            var lists = TuneListsForControl();
            // The method first: changing it resets its add-on version
            var all = ControlCommands.SplitNames(ControlCommands.OptValue(o, "unset")).Select(n => new ControlCommands.IniAssignment(n, ""))
                .Concat(values.OrderBy(v => ControlTargets.Normalize(v.Name) == "nrmethod" ? 0 : 1)).ToList();
            foreach (var v in all)
                if (ControlCommands.ApplyTuneValue(target, v.Name, v.Value, lists) is { } bad)
                    return ControlErrors.Usage(bad, "'tune options' (rhi_tune_presets action options) lists the settings and their values.");
            any = all.Count > 0;
            return null;
        }

        return RunGatedControlChangeAsync($"tune-preset {action} {name}", () => Task.FromResult(Run()));
    }

    // ── Tune / untune a game ──────────────────────────────────────────────────

    private async Task<ControlReply> RunTuneForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request);
        if (error != null) return error;
        if (ControlCommands.OptFlag(request.Options, "update")) return await RunTuneUpdateForControlAsync(card, request);
        TunePreset? preset;
        if (ControlCommands.OptValue(request.Options, "preset") is { } wanted)
        {
            (preset, var missing) = FindTunePreset(wanted);
            if (missing != null) return missing;
        }
        else
        {
            var visible = ViewModel.TunePresetStore.Visible;
            if (visible.Count != 1) return FindTunePreset(null).Error!;
            preset = visible[0];
        }
        if (ControlGameBusy(card) is { } busy) return busy;
        bool dryRun = ControlCommands.OptFlag(request.Options, "dry-run");
        if (!dryRun && ViewModel.TunedStateFor(card) is { } st)
            return ControlErrors.Refused($"{card.GameName} is already tuned with {st.PresetName}.", "Pass update (--update) to bring it up to date with its preset, or untune it first.");

        return await RunGatedControlChangeAsync($"tune {card.GameName}", async () =>
        {
            var plan = await PlanTuneAsync(card, preset!);
            if (plan.Blocker != null) return ControlErrors.Refused($"{card.GameName} can't be tuned: {plan.Blocker}");
            var running = plan.Running.ToList();
            var result = new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["preset"] = preset!.Name,
                ["skipped"] = JsonNames(plan.Skipped.Select(s => $"{s.Label}: {s.Skip}")),
            };
            if (dryRun || running.Count == 0)
            {
                result["changed"] = false;
                result["tuned"] = ViewModel.TunedStateFor(card) != null;
                result["plan"] = JsonNames(running.Select(s => s.Kind == TuneStepKind.Install
                    ? $"Install {s.Label}{(string.IsNullOrEmpty(s.Detail) ? "" : $" ({s.Detail})")}" : $"{s.Label}: {s.Detail}"));
                return ControlReply.Success(result);
            }

            // The warnings the installs would show, settled before anything changes
            if (await CheckGraphicsStepsAsync(card, running.Select(s => s.Id)) is { } blocked) return blocked;
            if (!ControlCommands.OptFlag(request.Options, "force"))
                foreach (var step in running.Where(s => s.Kind == TuneStepKind.Install))
                    if (await CheckControlInstallConfirmationAsync(card, step.Id) is { } confirm) return confirm;

            if (await RunTunePlanAsync(card, preset, plan, Content?.XamlRoot, ask: false) is not { } outcome) return ControlErrors.Closing();
            RefreshAfterTune(card);
            if (outcome.Done.Count == 0)
                return ControlErrors.Failed($"{card.GameName} wasn't tuned: {string.Join("; ", outcome.Failed)}");
            result["changed"] = true;
            result["tuned"] = ViewModel.TunedStateFor(card) != null;
            result["done"] = JsonNames(outcome.Done);
            result["failed"] = JsonNames(outcome.Failed);
            return ControlReply.Success(result);
        });
    }

    /// <summary>tune --update: the Tuned button's Update, for a game that no longer matches its preset.</summary>
    private async Task<ControlReply> RunTuneUpdateForControlAsync(GameCardViewModel card, ControlRequest request)
    {
        if (ViewModel.TunedStateFor(card) is not { } st)
            return ControlErrors.Refused($"{card.GameName} isn't tuned.", "Leave out update to tune it.");
        if (ControlCommands.OptValue(request.Options, "preset") is { } wanted)
        {
            var (other, missing) = FindTunePreset(wanted);
            if (missing != null) return missing;
            if (!other!.Id.Equals(st.PresetId, StringComparison.OrdinalIgnoreCase))
                return ControlErrors.Refused($"{card.GameName} is tuned with {st.PresetName}, not {other.Name}.", "To switch presets, untune it and tune it again.");
        }
        if (ControlGameBusy(card) is { } busy) return busy;
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);

        return await RunGatedControlChangeAsync($"tune-update {card.GameName}", async () =>
        {
            if (await PlanTuneUpdateAsync(card, st) is not { } update)
                return ControlErrors.Refused($"The preset {card.GameName} was tuned with ({st.PresetName}) was deleted.", "Untune it, then tune it with another preset.");
            if (update.Plan.Blocker != null) return ControlErrors.Refused($"{card.GameName} can't be updated: {update.Plan.Blocker}");
            var result = new JsonObject { ["game"] = card.GameName, ["store"] = card.Source, ["preset"] = update.Preset.Name };
            if (!update.Any || ControlCommands.OptFlag(request.Options, "dry-run"))
            {
                result["changed"] = false;
                result["tuned"] = true;
                result["plan"] = JsonNames(update.Removes.Concat(update.Plan.Running.Select(TuneStepLine)));
                return ControlReply.Success(result);
            }
            if (await CheckGraphicsStepsAsync(card, update.Split.Undo.Installed.Concat(update.Plan.Running.Select(s => s.Id))) is { } blocked)
                return blocked;
            if (!ControlCommands.OptFlag(request.Options, "force"))
                foreach (var step in update.Plan.Running.Where(s => s.Kind == TuneStepKind.Install))
                    if (await CheckControlInstallConfirmationAsync(card, step.Id) is { } confirm) return confirm;

            if (await RunTuneUpdateAsync(card, update, Content?.XamlRoot, ask: false) is not { } ran) return ControlErrors.Closing();
            RefreshAfterTune(card);
            if (ran.Outcome.Done.Count == 0 && ran.Outcome.Failed.Count > 0)
                return ControlErrors.Failed($"{card.GameName} wasn't updated: {string.Join("; ", ran.Outcome.Failed)}");
            result["changed"] = ran.Outcome.Done.Count > 0;
            result["tuned"] = ViewModel.TunedStateFor(card) != null;
            result["done"] = JsonNames(ran.Outcome.Done);
            result["failed"] = JsonNames(ran.Outcome.Failed);
            return ControlReply.Success(result);
        });
    }

    private async Task<ControlReply> RunUntuneForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request);
        if (error != null) return error;
        if (ControlGameBusy(card) is { } busy) return busy;
        var result = new JsonObject { ["game"] = card.GameName, ["store"] = card.Source };
        if (ViewModel.TunedStateFor(card) is not { } st)
        {
            result["changed"] = false;
            result["tuned"] = false;
            return ControlReply.Success(result);
        }
        result["preset"] = st.PresetName;
        if (ControlCommands.OptFlag(request.Options, "dry-run"))
        {
            result["changed"] = false;
            result["tuned"] = true;
            result["plan"] = JsonNames(TunePlanner.DescribeUndo(st));
            return ControlReply.Success(result);
        }
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);

        return await RunGatedControlChangeAsync($"untune {card.GameName}", async () =>
        {
            if (await CheckGraphicsStepsAsync(card, st.Installed) is { } blocked) return blocked;
            var outcome = await RunUntuneAsync(card, st);
            RefreshAfterTune(card);
            result["changed"] = true;
            result["tuned"] = ViewModel.TunedStateFor(card) != null;
            result["putBack"] = JsonNames(outcome.Done);
            result["left"] = JsonNames(outcome.Failed);
            return ControlReply.Success(result);
        });
    }
}
