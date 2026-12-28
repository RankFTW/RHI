// MainWindow.Control.Display.cs -- control pipe commands for displays: editing Display modes (shared ones and a game's
// Custom mode), the display layout used on launch, and monitor colour profiles. Same methods as Settings › Displays,
// Settings › Launch & presets and the game's ⚙.

using System.Text.Json.Nodes;
using RenoDXCommander.Services;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── Display modes ─────────────────────────────────────────────────────────

    /// <summary>A mode's values as { item key: what RHI shows }.</summary>
    private static JsonObject ModeValuesJson(IEnumerable<KeyValuePair<string, string>> values)
    {
        var json = new JsonObject();
        foreach (var (key, value) in values) json[key] = DisplayModeItems.Get(key)?.Format(value) ?? value;
        return json;
    }

    private JsonObject DisplayModeJson(string id)
    {
        var store = ViewModel.DisplayModeStore;
        var mode = store.Modes.First(m => m.Id == id);
        return new JsonObject
        {
            ["id"] = mode.Id,
            ["name"] = mode.Name,
            ["values"] = ModeValuesJson(mode.Values),
            ["gamesInIt"] = store.GamesIn(id).Count(),
        };
    }

    private static ControlReply BuildDisplayModeOptionsReply()
    {
        var items = new JsonArray();
        foreach (var item in DisplayModeItems.All)
        {
            var json = new JsonObject { ["name"] = item.Key, ["label"] = item.Label, ["kind"] = item.Kind.ToString(), ["help"] = item.Help };
            if (item.Kind == DisplayModeValueKind.Choice) json["values"] = JsonNames((item.Choices?.Invoke() ?? Array.Empty<(string, string)>()).Select(c => c.Item1));
            if (item.Kind is DisplayModeValueKind.Number or DisplayModeValueKind.Decimal)
            {
                json["min"] = item.AllowZero ? 0 : item.Min;
                json["max"] = item.Max;
            }
            items.Add(json);
        }
        return ControlReply.Success(new JsonObject
        {
            ["maxModes"] = DisplayModeStore.MaxModes,
            ["maxNameLength"] = DisplayModeStore.MaxNameLength,
            ["items"] = items,
        });
    }

    /// <summary>The changes a request's set / unset options ask for (null value = unset), checked before any is made.</summary>
    private static (List<(DisplayModeItem Item, string? Value)> Changes, ControlReply? Error) ParseModeChanges(IReadOnlyDictionary<string, string>? options)
    {
        const string hint = "'display-mode options' (rhi_display_mode_edit action options) lists the settings and their values.";
        var changes = new List<(DisplayModeItem, string?)>();
        if (!ControlCommands.TryParseValues(ControlCommands.OptValue(options, "set"), out var values, out var error))
            return (changes, ControlErrors.Usage(error!, hint));
        foreach (var name in ControlCommands.SplitNames(ControlCommands.OptValue(options, "unset")))
        {
            if (ControlCommands.FindItem(DisplayModeItems.All, name) is not { } item) return (changes, ControlErrors.Usage($"A display mode has no setting called '{name}'.", hint));
            changes.Add((item, null));
        }
        foreach (var v in values)
        {
            if (ControlCommands.FindItem(DisplayModeItems.All, v.Name) is not { } item) return (changes, ControlErrors.Usage($"A display mode has no setting called '{v.Name}'.", hint));
            var (stored, bad) = ControlCommands.ParseItemValue(item, v.Value);
            if (bad != null) return (changes, ControlErrors.Usage(bad, hint));
            changes.Add((item, stored));
        }
        return (changes, null);
    }

    private async Task<ControlReply> RunDisplayModeEditForControlAsync(ControlRequest request)
    {
        var o = request.Options;
        var action = request.Value?.Trim().ToLowerInvariant() ?? "";
        var name = ControlCommands.OptValue(o, "mode");
        var store = ViewModel.DisplayModeStore;

        if (action is "enable" or "disable")
        {
            bool on = action == "enable";
            return await RunGatedControlChangeAsync($"display-mode {action}", () =>
            {
                bool changed = ViewModel.DisplayModesOn != on;
                ViewModel.SetDisplayModesEnabled(on);
                return Task.FromResult(ControlReply.Success(new JsonObject { ["changed"] = changed, ["enabled"] = ViewModel.DisplayModesOn }));
            });
        }

        ControlReply Done(string id, bool changed) => ControlReply.Success(new JsonObject
        {
            ["changed"] = changed,
            ["enabled"] = ViewModel.DisplayModesOn,
            ["mode"] = DisplayModeJson(id),
        });

        var (changes, badChange) = ParseModeChanges(o);
        if (badChange != null) return badChange;

        if (action == "add")
        {
            if (store.ValidateName(name) is { } badName) return ControlErrors.Usage(badName);
            if (store.Modes.Count >= DisplayModeStore.MaxModes)
                return ControlErrors.Refused($"There are already {DisplayModeStore.MaxModes} display modes, the most RHI keeps.", "Delete one first.");
            return await RunGatedControlChangeAsync($"display-mode add {name}", () =>
            {
                if (ViewModel.AddDisplayMode(name!) is not { } id) return Task.FromResult(ControlErrors.Failed("The display mode wasn't added."));
                foreach (var (item, value) in changes) ViewModel.SetDisplayModeDefault(id, item.Key, value);
                return Task.FromResult(Done(id, true));
            });
        }

        var modes = store.Modes;
        var names = "Modes: " + string.Join(", ", modes.Select(m => m.Name)) + ".";
        if (action is not ("edit" or "rename" or "move" or "delete"))
            return ControlErrors.Usage($"Unknown display mode action '{action}'.", "Use enable, disable, add, edit, rename, move or delete.");
        if (name == null) return ControlErrors.Usage("Which display mode?", names);
        var mode = modes.FirstOrDefault(m => m.Id.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? (ControlCommands.MatchName(modes.Select(m => m.Name), name) is { } match ? modes.First(m => m.Name == match) : null);
        if (mode == null) return ControlReply.Fail(ControlErrorCodes.NotFound, $"No display mode called '{name}'.", names);

        return await RunGatedControlChangeAsync($"display-mode {action} {mode.Name}", async () =>
        {
            switch (action)
            {
                case "edit":
                    if (changes.Count == 0) return ControlErrors.Usage("Nothing to change.", "Pass set (--set Name=Value) or unset (--unset \"A;B\").");
                    foreach (var (item, value) in changes) ViewModel.SetDisplayModeDefault(mode.Id, item.Key, value);
                    var edited = Done(mode.Id, true);
                    if (store.GamesIn(mode.Id).Any()) edited.Result!["note"] = "Games already in this mode get the new values the next time they're switched to it.";
                    return edited;
                case "rename":
                {
                    var newName = ControlCommands.OptValue(o, "new-name");
                    if (store.ValidateName(newName, mode.Id) is { } badName) return ControlErrors.Usage(badName);
                    return ViewModel.RenameDisplayMode(mode.Id, newName!) ? Done(mode.Id, true) : ControlErrors.Failed("The display mode wasn't renamed.");
                }
                case "move":
                {
                    var direction = ControlCommands.OptValue(o, "direction")?.ToLowerInvariant();
                    if (direction is not ("up" or "down")) return ControlErrors.Usage($"Unknown direction '{direction}'.", "Use up or down.");
                    return Done(mode.Id, ViewModel.MoveDisplayMode(mode.Id, direction == "up" ? -1 : 1));
                }
                default:
                {
                    if (store.Modes.Count <= 1) return ControlErrors.Refused("The last display mode can't be deleted.", "Turn Display modes off instead (display-mode disable).");
                    int inIt = store.GamesIn(mode.Id).Count();
                    if (!ControlCommands.OptFlag(o, "force"))
                        return ControlErrors.NeedsConfirmation("mode_delete", $"Deleting the {mode.Name} mode can't be undone."
                            + (inIt > 0 ? $" {inIt} game(s) in it go back to their normal settings." : ""));
                    var (deleted, turnedOff) = await ViewModel.DeleteDisplayModeAsync(mode.Id);
                    return deleted
                        ? ControlReply.Success(new JsonObject { ["changed"] = true, ["deleted"] = mode.Name, ["gamesTurnedOff"] = turnedOff })
                        : ControlErrors.Failed($"The display mode was kept. {turnedOff} game(s) turned off. Retry after restoring the remaining games.");
                }
            }
        });
    }

    /// <summary>A game's own Custom mode: read it, make it, change its values, or delete it.</summary>
    private async Task<ControlReply> RunDisplayModeCustomForControlAsync(ControlRequest request)
    {
        var (changes, badChange) = ParseModeChanges(request.Options);
        if (badChange != null) return badChange;
        bool delete = ControlCommands.OptFlag(request.Options, "delete");
        if (delete && changes.Count > 0) return ControlErrors.Usage("Delete the Custom mode or change it, not both.");
        var (card, error) = await FindControlGameAsync(request, needsFolder: delete || changes.Count > 0);
        if (error != null) return error;

        var store = ViewModel.DisplayModeStore;
        var key = ViewModels.MainViewModel.DisplayModeKey(card);
        JsonObject State(bool changed) => new()
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["changed"] = changed,
            ["enabled"] = ViewModel.DisplayModesOn,
            ["activeMode"] = ViewModel.ActiveDisplayModeName(card),
            ["hasCustom"] = store.HasCustom(key),
            ["values"] = ModeValuesJson(store.CustomItems(key).Where(k => store.CustomValue(key, k) != null)
                .Select(k => new KeyValuePair<string, string>(k, store.CustomValue(key, k)!))),
        };
        if (!delete && changes.Count == 0) return ControlReply.Success(State(false));
        if (ControlGameBusy(card) is { } busy) return busy;

        return await RunGatedControlChangeAsync($"display-mode custom {card.GameName}", async () =>
        {
            if (delete)
            {
                if (!store.HasCustom(key)) return ControlReply.Success(State(false));
                // Its values are in the game's files while it's the active mode, and a running game would write them back
                if (card.IsRunning && DisplayModeStore.IsCustom(store.ActiveModeId(key))) return ControlErrors.GameRunning(card.GameName);
                if (!ControlCommands.OptFlag(request.Options, "force"))
                    return ControlErrors.NeedsConfirmation("mode_delete", $"Deleting {card.GameName}'s Custom mode can't be undone.");
                if (!await ViewModel.DeleteCustomDisplayModeAsync(card))
                    return ControlErrors.Failed("The Custom mode was kept. Retry after restoring the game's settings.");
                return ControlReply.Success(State(true));
            }
            if (!store.HasCustom(key)) ViewModel.CreateCustomDisplayMode(card);
            var problems = new List<string>();
            foreach (var (item, value) in changes)
                if (await ViewModel.SetCustomDisplayModeItemAsync(card, item, included: value != null, value) is { } problem)
                    problems.Add($"{item.Key}: {problem}");
            var result = State(true);
            if (problems.Count > 0) result["problems"] = JsonNames(problems);
            return ControlReply.Success(result);
        });
    }

    // ── Display layout on launch ──────────────────────────────────────────────

    private async Task<ControlReply> RunDisplayLayoutForControlAsync(ControlRequest request)
    {
        var o = request.Options;
        var action = (request.Value ?? "list").Trim().ToLowerInvariant();
        var name = ControlCommands.OptValue(o, "name");
        var store = DisplayLayoutStore.Default;
        var monitors = await Task.Run(DisplayLayoutService.GetMonitors);

        JsonObject State(bool changed)
        {
            var saved = store.GetAll();
            return new JsonObject
            {
                ["changed"] = changed,
                ["default"] = DisplayLayoutService.Label(ViewModel.Settings.DisplayLayoutDefault, monitors, saved),
                ["choices"] = JsonNames(new[] { "off", "extend", "duplicate" }.Concat(monitors.Select(m => $"only {m.Name}")).Concat(monitors.Count > 1 ? monitors.Select(m => $"main {m.Name}") : Enumerable.Empty<string>()).Concat(saved.Select(s => s.Name))),
                ["saved"] = new JsonArray(saved.Select(s => (JsonNode)new JsonObject { ["id"] = s.Id, ["name"] = s.Name, ["layout"] = s.Layout.Summary }).ToArray()),
            };
        }
        ControlReply BadLayout(string? raw) => ControlErrors.Usage(string.IsNullOrWhiteSpace(raw) ? "Which layout?" : $"No display layout '{raw}'.",
            "Use off, extend, duplicate, \"only <monitor>\", \"main <monitor>\" (every display on, that one the main display) or a saved layout's name. Monitors: " + string.Join(", ", monitors.Select(m => m.Name)) + ".");
        SavedDisplayLayout? Saved() => store.GetAll().FirstOrDefault(s => s.Id.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? store.GetAll().FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        string? BadName(string? n, string? exceptId) =>
            n == null ? "The layout needs a name."
            : n.Length > 40 ? "Use 40 characters or fewer for the name."
            : store.GetAll().Any(s => s.Id != exceptId && s.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ? $"There's already a layout called '{n}'." : null;
        ControlReply NoSaved() => ControlReply.Fail(ControlErrorCodes.NotFound, $"No saved layout called '{name}'.",
            "Saved: " + (store.GetAll() is { Count: > 0 } all ? string.Join(", ", all.Select(s => s.Name)) : "none") + ".");

        switch (action)
        {
            case "list":
            {
                var result = State(false);
                result["now"] = await Task.Run(() => DisplayLayoutService.Capture()?.Summary);
                return ControlReply.Success(result);
            }
            case "game":
            {
                var (card, error) = await FindControlGameAsync(request, needsFolder: false);
                if (error != null) return error;
                var raw = ControlCommands.OptValue(o, "layout");
                bool follow = raw != null && ControlTargets.Normalize(raw) is "settings" or "default" or "follow" or "followsettings";
                string? value = raw == null || follow ? null : ControlCommands.ResolveLayout(raw, monitors, store.GetAll());
                if (raw != null && !follow && value == null) return BadLayout(raw);
                bool changed = raw != null && value != ViewModel.GetDisplayLayoutOverride(card.GameName);
                if (changed) ViewModel.SetDisplayLayoutOverride(card.GameName, value);
                var (resolved, source) = ViewModel.ResolveDisplayLayout(card);
                var own = ViewModel.GetDisplayLayoutOverride(card.GameName);
                return ControlReply.Success(new JsonObject
                {
                    ["game"] = card.GameName,
                    ["changed"] = changed,
                    ["layout"] = own == null ? "follow Settings" : DisplayLayoutService.Label(own, monitors, store.GetAll()),
                    ["usedOnLaunch"] = DisplayLayoutService.Label(resolved, monitors, store.GetAll()),
                    ["from"] = source,
                });
            }
            case "default":
            {
                var raw = ControlCommands.OptValue(o, "layout");
                if (ControlCommands.ResolveLayout(raw, monitors, store.GetAll()) is not { } value) return BadLayout(raw);
                bool changed = value != ViewModel.Settings.DisplayLayoutDefault;
                ViewModel.SetDisplayLayoutDefault(value);
                _settingsHandler.ReloadDisplayLayoutsCard();
                return ControlReply.Success(State(changed));
            }
            case "save":
            {
                if (BadName(name, null) is { } bad) return ControlErrors.Usage(bad);
                var snapshot = await Task.Run(DisplayLayoutService.Capture);
                if (snapshot == null) return ControlErrors.Failed("Couldn't read the current layout from Windows.");
                store.Add(name!, snapshot);
                CrashReporter.Log($"[MainWindow.Control.DisplayLayout] Saved layout '{name}': {snapshot.Summary}");
                break;
            }
            case "rename":
            {
                if (Saved() is not { } layout) return NoSaved();
                var newName = ControlCommands.OptValue(o, "new-name");
                if (BadName(newName, layout.Id) is { } bad) return ControlErrors.Usage(bad);
                store.Rename(layout.Id, newName!);
                break;
            }
            case "delete":
            {
                if (Saved() is not { } layout) return NoSaved();
                if (!ControlCommands.OptFlag(o, "force"))
                    return ControlErrors.NeedsConfirmation("layout_delete", $"Deleting the saved layout '{layout.Name}' can't be undone. Games set to it go back to following Settings.");
                store.Delete(layout.Id);
                ViewModel.ForgetSavedDisplayLayout(layout.Id);
                CrashReporter.Log($"[MainWindow.Control.DisplayLayout] Deleted saved layout '{layout.Name}'");
                break;
            }
            default:
                return ControlErrors.Usage($"Unknown display layout action '{action}'.", "Use list, save, rename, delete, default or game.");
        }
        DisplayModeItems.ResetDisplayLayoutChoices();
        _settingsHandler.ReloadDisplayLayoutsCard();
        return ControlReply.Success(State(true));
    }

    // ── Monitor colour profiles ───────────────────────────────────────────────

    private Task<ControlReply> RunMonitorsForControlAsync(ControlRequest request)
    {
        bool gamma = ControlCommands.HasGammaOptions(request.Options);
        bool profile = ControlCommands.OptValue(request.Options, "color-profile") != null;
        if (gamma && profile) return Task.FromResult(ControlErrors.Usage("Change the colour profile separately from SDR gamma, desktop EOTF boost or paper white."));
        return gamma || profile
            ? RunGatedControlChangeAsync("monitors", () => MonitorRequestAsync(request, gamma))
            : MonitorRequestAsync(request, false);
    }

    private async Task<ControlReply> MonitorRequestAsync(ControlRequest request, bool gamma)
    {
        var wanted = ControlCommands.OptValue(request.Options, "monitor");
        var profile = ControlCommands.OptValue(request.Options, "color-profile");
        var monitors = await Task.Run(HdrToggleService.GetMonitors);
        if (monitors.Count == 0) return ControlErrors.Failed("Couldn't read your monitors from Windows.");

        HdrToggleService.MonitorTarget? target = null;
        if (wanted != null || profile != null || gamma)
        {
            var known = "Monitors: " + string.Join(", ", monitors.Select(m => $"{m.Name} ({ControlCommands.DisplayName(m)})")) + ".";
            if (wanted == null) return ControlErrors.Usage("Which monitor?", known);
            target = ControlCommands.FindMonitor(monitors, wanted);
            if (target == null) return ControlReply.Fail(ControlErrorCodes.NotFound, $"No single monitor called '{wanted}'.", known + " Use the DISPLAY name when two monitors share a name.");
        }
        bool changed = false;
        if (gamma)
        {
            if (!ControlCommands.CanAdjustGamma(target!, monitors))
                return ControlErrors.Refused("Choose an HDR-capable monitor with its own display and device path.");
            var path = target!.DevicePath;
            var current = GammaService.Get(path);
            if (!ControlCommands.TryParseGammaOptions(request.Options!, current, out var updated, out var error))
                return ControlErrors.Usage(error);
            await GammaService.SetAsync(path, updated);
            _settingsHandler.ReloadMonitorsCard();
            var status = GammaService.Status(path);
            if (ControlCommands.HasPaperWhiteOptions(request.Options)
                && (status.PaperWhiteState == "RestorePending" || (!updated.FollowWindows && status.PaperWhiteState is not ("Manual" or "HdrOff"))))
                return ControlErrors.Failed($"Windows could not apply the requested SDR paper white ({status.PaperWhiteState}). Check the RHI log.");
            if (GammaService.Get(path) != updated)
                return ControlErrors.Failed("RHI couldn't save this monitor's display settings.");
            if (ControlCommands.HasProfileOptions(request.Options)
                && status.State is "Failed" or "RestorePending" or "Unavailable" or "Unsupported" or "CalibrationRequired")
                return ControlErrors.Failed($"Calibration settings saved but the monitor reported {status.State}. Check Windows HDR Calibration and the RHI log.");
            changed = current != updated;
        }
        if (profile != null)
        {
            if (!string.IsNullOrWhiteSpace(target!.DevicePath) && (GammaService.Get(target.DevicePath).AnyEnabled || GammaService.Original(target.DevicePath) != null))
                return ControlErrors.Refused("Turn off SDR gamma correction and desktop EOTF boost before switching colour profiles.");
            var now = await Task.Run(() => ColorProfileService.GetProfiles(target!));
            if (ControlCommands.FindColorProfile(now.Profiles, profile) is not { } match)
                return ControlErrors.Usage($"{target!.Name} has no colour profile '{profile}' for its {(now.AdvancedColor ? "HDR" : "SDR")} mode.",
                    now.Profiles.Count > 0 ? "Profiles: " + string.Join(", ", now.Profiles) + "." : "Add one in Windows › Settings › System › Display › Colour profile.");
            if (!match.Equals(now.Current, StringComparison.OrdinalIgnoreCase))
            {
                if (!await Task.Run(() => ColorProfileService.SetProfile(target!, match)))
                    return ControlErrors.Failed($"Windows didn't switch {target!.Name} to the colour profile {match}.");
                changed = true;
                _settingsHandler.ReloadMonitorsCard();
            }
        }

        var list = await Task.Run(() => (target == null ? monitors : [target]).Select(m =>
            (Monitor: m, Profiles: ColorProfileService.GetProfiles(m),
             White: m.HdrOn ? ColorProfileService.ReadWhiteNits(m) : 0)).ToList());
        return ControlReply.Success(new JsonObject
        {
            ["changed"] = changed,
            ["monitors"] = new JsonArray(list.Select(x => (JsonNode)new JsonObject
            {
                ["name"] = x.Monitor.Name,
                ["display"] = ControlCommands.DisplayName(x.Monitor),
                ["hdrSupported"] = x.Monitor.HdrSupported,
                ["hdrOn"] = x.Monitor.HdrOn,
                ["refreshHz"] = Math.Round(x.Monitor.RefreshHz, 3),
                ["profileMode"] = x.Profiles.AdvancedColor ? "HDR" : "SDR",
                ["colorProfile"] = x.Profiles.Current,
                ["colorProfiles"] = JsonNames(x.Profiles.Profiles),
                ["sdrGamma"] = ControlCommands.CanAdjustGamma(x.Monitor, monitors)
                    ? ControlCommands.GammaResult(GammaService.Get(x.Monitor.DevicePath), GammaService.Status(x.Monitor.DevicePath) with { WindowsWhiteNits = x.White })
                    : null,
            }).ToArray()),
        });
    }
}
