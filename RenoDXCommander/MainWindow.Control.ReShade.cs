// MainWindow.Control.ReShade.cs -- control pipe commands for a game's ReShade settings (reshade-settings: channel,
// DLL name, shaders, presets, the user's own ReShade.ini), its ReShade add-ons (addons) and Settings' "Write these to all games" (reshade-write-all).
// Changes go through the ReShade ⚙'s shared methods (DetailPanelBuilder.Overrides.RsShared.cs).

using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private async Task<ControlReply> RunReShadeWriteAllForControlAsync()
        => await RunGatedControlChangeAsync("reshade-write-all", async () =>
        {
            int written = await _settingsHandler.WriteReShadeSettingsToAllGamesAsync();
            return ControlReply.Success(new JsonObject { ["written"] = written });
        });

    private static List<string> FileNamesIn(string dir, string pattern)
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory.GetFiles(dir, pattern).Select(f => Path.GetFileName(f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[MainWindow.Control.FileNamesIn] '{dir}' — {ex.Message}");
            return new List<string>();
        }
    }

    private async Task<ControlReply> RunReShadeSettingsForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request);
        if (error != null) return error;
        var o = request.Options;
        if (o != null && (o.ContainsKey("crcgi-cascades") || o.ContainsKey("crcgi-probe-density")))
        {
            if (!ControlCommands.TryParseCrcgiQuality(o, out var cascades, out var density))
                return ControlErrors.Usage("Use crcgi-cascades (4 to 8) and/or crcgi-probe-density (100, 125, 150, 200) separately from other ReShade changes. Use default to clear either override.");
            if (ControlGameBusy(card) is { } occupied) return occupied;
            if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
            if (ViewModel.CrcgiBlock(card) is { } reason) return ControlErrors.Refused(reason.Long);
            var path = card.InstallPath!;
            var name = card.GameName;
            var service = App.Services.GetRequiredService<CrcgiService>();
            return await RunGatedControlChangeAsync($"reshade-settings CRCGI {name}", () => Task.Run(() =>
            {
                if (CrcgiService.InstalledV5Section(path) is not { } section)
                    return ControlErrors.Refused($"No installed CRCGI v5 effect was found in {name}.");
                var preset = CrcgiService.PresetFile(path);
                if (XboxPaths.IsWindowsApps(path) || XboxPaths.IsWindowsApps(preset) || !File.Exists(preset))
                    return ControlErrors.Refused($"No writable ReShade preset was found for {name}.");
                bool changed = false;
                string? updated = null;
                bool written = service.EditPreset(path, text =>
                {
                    updated = text ?? "";
                    if (cascades != null) updated = CrcgiPreset.SetDefine(updated, section, "CRCGI_CASCADES", cascades == "default" ? null : cascades);
                    if (density != null) updated = CrcgiPreset.SetDefine(updated, section, "CRCGI_PROBE_DENSITY", density == "default" ? null : density);
                    changed = updated != text;
                    return updated;
                }, "CRCGI quality");
                if (!written) return ControlErrors.Failed($"Could not write the ReShade preset for {name}.");
                return ControlReply.Success(new JsonObject
                {
                    ["game"] = name, ["changed"] = changed, ["crcgi"] = CrcgiQualityResult(section, updated),
                });
            }));
        }
        string? channelOpt = ControlCommands.OptValue(o, "channel"), legacyOpt = ControlCommands.OptValue(o, "legacy-version"),
                customOpt = ControlCommands.OptValue(o, "custom-file"), dllOpt = ControlCommands.OptValue(o, "dll-name"),
                shadersOpt = ControlCommands.OptValue(o, "shaders"), presetsOpt = ControlCommands.OptValue(o, "presets"),
                iniOpt = ControlCommands.OptValue(o, "ini");
        bool presetShaders = ControlCommands.OptFlag(o, "preset-shaders");
        bool force = ControlCommands.OptFlag(o, "force");
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        var (customFiles, presetFiles, iniFiles) = await Task.Run(() => (FileNamesIn(DlssStreamlineService.RsCustomDir, "*.dll"),
            FileNamesIn(PresetPopupHelper.PresetsDir, "*.ini"), FileNamesIn(ReShadeIniLibrary.Folder, "*.ini")));

        if (legacyOpt != null && channelOpt == null) return ControlErrors.Usage("legacy-version needs channel 'legacy' or 'legacy-no-addons'.");
        if (customOpt != null && channelOpt == null) return ControlErrors.Usage("custom-file needs channel 'custom'.");
        if (presetShaders && presetsOpt == null) return ControlErrors.Usage("preset-shaders needs presets.");
        if (channelOpt == null && dllOpt == null && shadersOpt == null && presetsOpt == null && iniOpt == null)
        {
            var result = ReShadeSettingsResult(card, false, customFiles, presetFiles, iniFiles);
            var path = card.InstallPath!;
            if (await Task.Run(() => CrcgiService.InstalledV5Section(path) is { } section
                    ? CrcgiQualityResult(section, CrcgiService.ReadPreset(path)) : null) is { } quality)
                result["crcgi"] = quality;
            return ControlReply.Success(result);
        }

        // ── Check everything before changing anything ──
        string? channelItem = null;
        DetailPanelBuilder.RsChannelPick? pick = null;
        bool toNoAddons = false;
        if (channelOpt != null)
        {
            if (ControlCommands.ParseRsChannel(channelOpt) is not { } parsed)
                return ControlErrors.Usage($"Unknown ReShade channel '{channelOpt}'.",
                    "Use stable, nightly, async, no-addons, legacy, legacy-no-addons, custom, or a version such as 6.3.3.");
            var current = _detailPanelBuilder.GetRsChannelChoices(card).Selected;
            string target;
            switch (parsed.Kind)
            {
                case ControlCommands.RsChannelKind.Stable: channelItem = target = "Stable"; break;
                case ControlCommands.RsChannelKind.Nightly: channelItem = target = "Nightly"; break;
                case ControlCommands.RsChannelKind.Async: channelItem = target = "Async"; break;
                case ControlCommands.RsChannelKind.NoAddons: channelItem = target = "No Addons"; break;
                case ControlCommands.RsChannelKind.Custom:
                    if (customFiles.Count == 0)
                        return ControlErrors.Refused("There are no custom ReShade DLLs.", $"Put one in {DlssStreamlineService.RsCustomDir}.");
                    _gameNameService.CustomReShadeSelection.TryGetValue(key, out var previous);
                    var file = customOpt != null ? ControlCommands.MatchName(customFiles, customOpt)
                        : customFiles.Contains(previous ?? "", StringComparer.OrdinalIgnoreCase) ? previous
                        : customFiles.Count == 1 ? customFiles[0] : null;
                    if (file == null)
                        return ControlErrors.Usage(customOpt != null ? $"There's no custom ReShade DLL '{customOpt}'." : "Which custom ReShade DLL? Pass custom-file.",
                            "Available: " + string.Join(", ", customFiles) + ".");
                    channelItem = "Custom";
                    target = current == "Custom" && file.Equals(previous, StringComparison.OrdinalIgnoreCase) ? "Custom" : $"Custom {file}";
                    pick = new(CustomFile: file);
                    break;
                default:
                    bool noAddon = parsed.Kind == ControlCommands.RsChannelKind.LegacyNoAddons;
                    var versions = ViewModel.Manifest?.LegacyReShadeAvailable ?? new List<string>();
                    var wanted = legacyOpt ?? parsed.Version;
                    if (wanted == null || !versions.Contains(wanted))
                        return ControlErrors.Usage(wanted == null ? "Which ReShade version? Pass legacy-version." : $"RHI doesn't offer ReShade {wanted}.",
                            versions.Count == 0 ? "No legacy versions are available right now." : "Available: " + string.Join(", ", versions) + ".");
                    channelItem = noAddon ? DetailPanelBuilder.RsChannelLegacyNoAddonItem : DetailPanelBuilder.RsChannelLegacyItem;
                    target = noAddon ? AuxInstallService.MakeLegacyNoAddonChannel(wanted) : wanted;
                    pick = new(LegacyVersion: wanted);
                    break;
            }
            toNoAddons = parsed.Kind is ControlCommands.RsChannelKind.NoAddons or ControlCommands.RsChannelKind.LegacyNoAddons;
            if (toNoAddons && card.RequiresVulkanInstall)
                return ControlErrors.Refused("Vulkan games share one ReShade, so they can't use a No Addons build.");
            if (target == current) channelItem = null; // already on it
            pick ??= new();
        }

        string? dllName = null;
        if (dllOpt != null)
        {
            if (card.RequiresVulkanInstall) return ControlErrors.Refused("Vulkan games load ReShade through a shared layer, so it has no DLL name.");
            var (items, selected) = _detailPanelBuilder.GetRsDllNameChoices(card);
            dllName = ControlCommands.IsDefaultWord(dllOpt) ? DllOverrideService.PlaceholderName
                : ControlCommands.MatchName(items, dllOpt) ?? ControlCommands.MatchName(items, dllOpt + ".dll");
            if (dllName == null)
                return ControlErrors.Usage($"ReShade can't use the DLL name '{dllOpt}' in {card.GameName}.",
                    "Use one of: default, " + string.Join(", ", items.Where(i => i != DllOverrideService.PlaceholderName)) + ".");
            if (dllName == selected) dllName = null;
            else if (dllName != DllOverrideService.PlaceholderName && !dllName.Equals(card.RsInstalledFile, StringComparison.OrdinalIgnoreCase)
                     && await Task.Run(() => File.Exists(Path.Combine(card.InstallPath!, dllName))))
                return ControlErrors.Refused($"{dllName} is already in {card.GameName}'s folder and isn't RHI's ReShade.", "Use another name.");
        }

        string? shaderMode = null;
        List<string>? packIds = null;
        if (shadersOpt != null)
        {
            shaderMode = ControlCommands.MatchName(new[] { "Global", "Custom", "Off" }, shadersOpt);
            if (shaderMode == null)
            {
                packIds = new List<string>();
                var packs = _shaderPackService.AvailablePacks;
                bool withGlobal = ReShadeModes.TrySplitGlobalPlus(shadersOpt, out var extras);
                foreach (var name in ControlCommands.SplitNames((withGlobal ? extras : shadersOpt).Replace(',', ';')))
                {
                    var id = ControlCommands.MatchName(packs.Select(p => p.Id), name)
                             ?? (ControlCommands.MatchName(packs.Select(p => p.DisplayName), name) is { } label
                                 ? packs.First(p => p.DisplayName == label).Id : null);
                    if (id == null)
                        return ControlErrors.Usage($"Unknown shader pack '{name}'.", "Use global, custom, off, pack ids from shaders list, or global+id1,id2 to add packs to the global ones.");
                    packIds.Add(id);
                }
                if (withGlobal && packIds.Count == 0)
                    return ControlErrors.Usage("Which shader packs on top of the global ones? Use global+id1,id2.");
                shaderMode = withGlobal ? ReShadeModes.GlobalSelect : "Select";
                if (withGlobal && !ViewModel.Settings.GlobalShadersOff && !ViewModel.Settings.UseCustomShaders)
                    packIds = ReShadeModes.Extras(packIds, ViewModel.Settings.SelectedShaderPacks);
            }
        }

        List<string>? presets = null;
        if (presetsOpt != null)
        {
            presets = new List<string>();
            foreach (var name in ControlCommands.SplitNames(presetsOpt))
            {
                if ((ControlCommands.MatchName(presetFiles, name) ?? ControlCommands.MatchName(presetFiles, name + ".ini")) is not { } file)
                    return ControlErrors.Usage($"There's no ReShade preset '{name}'.",
                        presetFiles.Count == 0 ? $"Put presets in {PresetPopupHelper.PresetsDir}." : "Available: " + string.Join(", ", presetFiles) + ".");
                presets.Add(file);
            }
        }

        string? ini = null;
        if (iniOpt != null && (ini = ControlCommands.MatchName(iniFiles, iniOpt) ?? ControlCommands.MatchName(iniFiles, iniOpt + ".ini")) == null)
            return ControlErrors.Usage($"There's no ReShade.ini file '{iniOpt}'.",
                iniFiles.Count == 0 ? $"Put your own in {ReShadeIniLibrary.Folder}, under any name." : "Available: " + string.Join(", ", iniFiles) + ".");

        if (ControlGameBusy(card) is { } busy) return busy;
        bool reinstalls = channelItem != null || dllName != null;
        if ((reinstalls || ini != null) && await CheckGraphicsComponentAsync(card, BackupComponents.ReShade) is { } blocked)
            return blocked;
        if ((reinstalls || ini != null) && card.IsRunning) return ControlErrors.GameRunning(card.GameName);
        if (!force && reinstalls && NeedsVacConfirmation(card)) return VacConfirmation(card);
        if (!force && channelItem != null && card.RequiresVulkanInstall)
            return ControlErrors.NeedsConfirmation("all_vulkan_games", "Vulkan games share one ReShade, so this changes the channel for ALL Vulkan games.");
        if (!force && channelItem != null && toNoAddons)
        {
            var lost = new[] { BackupComponents.RenoDx, BackupComponents.ReLimiter, BackupComponents.DisplayCommander }
                .Where(id => IsComponentInstalled(card, id)).Select(ControlTargets.NameOf).ToList();
            if (lost.Count > 0 && !card.UseNormalReShade)
                return ControlErrors.NeedsConfirmation("addons_removed",
                    $"A ReShade without add-on support removes {string.Join(", ", lost)} from {card.GameName}.");
        }

        return await RunGatedControlChangeAsync($"reshade-settings {card.GameName}", async () =>
        {
            bool changed = false;
            if (channelItem != null)
            {
                if (!await _detailPanelBuilder.ApplyRsChannelAsync(card, card.GameName, channelItem, pick))
                    return ControlErrors.Failed("The ReShade channel wasn't changed.", "The version may have failed to download; RHI's log shows why.");
                await FlushDispatcherAsync();
                card = CurrentControlCard(card);
                changed = true;
            }
            if (dllName != null)
            {
                if (_detailPanelBuilder.ApplyRsDllName(card, card.GameName, dllName) is { } nameError)
                    return ControlErrors.Refused($"ReShade's DLL name wasn't changed in {card.GameName}. {nameError}"
                                                 + (changed ? " The channel was changed." : ""));
                changed = true;
            }
            if (shaderMode != null)
            {
                if (packIds != null) _gameNameService.PerGameShaderSelection[key] = packIds;
                ViewModel.SetPerGameShaderMode(card.GameName, shaderMode, card.Source ?? "");
                var sync = await ViewModel.DeployShadersForCardAsync(card);
                if (!sync.Completed) return ControlErrors.Failed(sync.FormatIncompleteReason());
                changed = true;
            }
            int copied = 0;
            if (presets != null)
            {
                var path = card.InstallPath!;
                var deployed = await Task.Run(() => PresetPopupHelper.CopyPresets(presets, path));
                copied = deployed.Count;
                if (copied < presets.Count)
                    return ControlErrors.Failed($"{presets.Count - copied} of {presets.Count} presets couldn't be copied to '{path}'.", "RHI's log shows why.");
                if (presetShaders)
                {
                    var sync = await ViewModel.ApplyPresetShadersAsync(card, deployed);
                    if (!sync.Completed) return ControlErrors.Failed(sync.FormatIncompleteReason());
                }
                changed = true;
            }
            if (ini != null) // last: a channel or DLL name change merges RHI's template into it
            {
                if (await DeployReShadeIniAsync(card, ini) is { } iniError) return ControlErrors.Failed(iniError);
                changed = true;
            }
            await FlushDispatcherAsync();
            RefreshAfterTune(card);
            card = CurrentControlCard(card);
            var result = ReShadeSettingsResult(card, changed, customFiles, presetFiles, iniFiles);
            if (ini != null) result["iniCopied"] = ini;
            if (presets != null) result["presetsCopied"] = JsonNames(presets);
            return ControlReply.Success(result);
        });
    }

    private static JsonObject CrcgiQualityResult(string section, string? text) => new()
    {
        ["effect"] = section,
        ["cascades"] = CrcgiPreset.GetDefine(text, section, "CRCGI_CASCADES") ?? "default",
        ["probeDensity"] = CrcgiPreset.GetDefine(text, section, "CRCGI_PROBE_DENSITY") ?? "default",
    };

    private JsonObject ReShadeSettingsResult(GameCardViewModel card, bool changed, List<string> customFiles, List<string> presetFiles,
        List<string> iniFiles)
    {
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        var (dllNames, dllName) = _detailPanelBuilder.GetRsDllNameChoices(card);
        var channel = _detailPanelBuilder.GetRsChannelChoices(card).Selected;
        var shaderMode = ReShadeModes.FromLabel(_detailPanelBuilder.GetShaderModeDisplay(card));
        var result = new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["changed"] = changed,
            ["installed"] = IsComponentInstalled(card, BackupComponents.ReShade),
            ["version"] = ControlCommands.ComponentResult(card, BackupComponents.ReShade, IsComponentInstalled)["version"]?.DeepClone(),
            ["channel"] = channel,
            ["dllName"] = dllName == DllOverrideService.PlaceholderName ? "default" : dllName,
            ["installedAs"] = card.RsInstalledFile,
            ["shaders"] = shaderMode,
        };
        if (channel == "Custom" && _gameNameService.CustomReShadeSelection.TryGetValue(key, out var file)) result["customFile"] = file;
        if ((shaderMode == "Select" || shaderMode == ReShadeModes.GlobalSelect) && _gameNameService.PerGameShaderSelection.TryGetValue(key, out var packs)) result["shaderPacks"] = JsonNames(packs);
        result["available"] = new JsonObject
        {
            ["legacyVersions"] = JsonNames(ViewModel.Manifest?.LegacyReShadeAvailable ?? new List<string>()),
            ["customFiles"] = JsonNames(customFiles),
            ["dllNames"] = JsonNames(dllNames.Where(n => n != DllOverrideService.PlaceholderName)),
            ["presets"] = JsonNames(presetFiles),
            ["inis"] = JsonNames(iniFiles),
        };
        return result;
    }

    // ── ReShade add-ons ───────────────────────────────────────────────────────

    private async Task<ControlReply> RunAddonsForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request);
        if (error != null) return error;
        var modeOpt = ControlCommands.OptValue(request.Options, "mode");
        var selectOpt = ControlCommands.OptValue(request.Options, "select");
        var service = ViewModel.AddonPackServiceInstance;
        var custom = await Task.Run(() => service.GetCustomAddons());
        var offered = service.AvailablePacks.Where(AddonPopupHelper.IsOffered).Concat(custom).ToList();
        if (modeOpt == null && selectOpt == null)
            return ControlReply.Success(await Task.Run(() => AddonsResult(card, false, offered)));

        var mode = selectOpt != null && modeOpt == null ? "Select" : ReShadeModes.ParseAddonMode(modeOpt);
        if (mode == null) return ControlErrors.Usage($"Unknown add-on mode '{modeOpt}'.", "Use global, select, global+select or off.");
        if (selectOpt != null && mode != "Select" && mode != ReShadeModes.GlobalSelect) return ControlErrors.Usage($"select can't be combined with mode '{modeOpt}'.");
        if (card.UseNormalReShade)
            return ControlErrors.Refused($"{card.GameName} uses a ReShade without add-on support.", "Change it with reshade-settings --channel stable first.");

        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        var picked = new List<AddonEntry>();
        if (selectOpt != null)
        {
            foreach (var name in ControlCommands.SplitNames(selectOpt))
            {
                if (ControlCommands.MatchName(offered.Select(a => a.PackageName), name) is not { } match)
                    return ControlErrors.Usage($"Unknown add-on '{name}'.", "Run addons without options to list them.");
                var entry = offered.First(a => a.PackageName == match);
                if (!picked.Contains(entry)) picked.Add(entry);
            }
            bool Has(string section) => picked.Any(a => a.SectionId.Equals(section, StringComparison.OrdinalIgnoreCase));
            if (Has("renodx-dlss5") && Has("renodx-dlss-sf"))
                return ControlErrors.Usage("DLSS5 Tool and DLSS Tool (ShortFuse) can't be used together.");
            if (Has("mfgunlock") && await Task.Run(() => AddonPopupHelper.MfgUnlockConflict(card.InstallPath)) is { } conflict)
                return ControlErrors.Refused(conflict == AddonPopupHelper.MfgConflict.Extras
                    ? "MFG Unlock is installed from the Extras section." : "Universal MFG Unlocker is installed and conflicts with this add-on.",
                    "Uninstall it first.");
        }
        else if ((mode == "Select" || mode == ReShadeModes.GlobalSelect) && ViewModel.PerGameAddons(card.GameName, card.Source ?? "") == null)
            return ControlErrors.Usage("Which add-ons? Pass select with their names, separated by ';'.");

        if (ControlGameBusy(card) is { } busy) return busy;
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
        if (mode != "Off" && !ControlCommands.OptFlag(request.Options, "force") && NeedsVacConfirmation(card)) return VacConfirmation(card);

        return await RunGatedControlChangeAsync($"addons {card.GameName}", async () =>
        {
            foreach (var entry in picked)
            {
                if (entry.SectionId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase) || service.IsDownloaded(entry.PackageName)) continue;
                try { await Task.Run(() => service.DownloadAddonAsync(entry)); }
                catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
                { CrashReporter.Log($"[MainWindow.Control.Addons] '{entry.PackageName}' download failed — {ex.Message}"); }
                if (!service.IsDownloaded(entry.PackageName))
                    return ControlErrors.Failed($"{entry.PackageName} couldn't be downloaded, so nothing was changed.");
            }
            // Select holds every add-on, Global + Select only the extras: a list that's kept is turned into the other kind
            var global = ViewModel.Settings.EnabledGlobalAddons;
            var own = selectOpt != null ? picked.Select(a => a.PackageName).ToList() : ViewModel.PerGameAddons(card.GameName, card.Source ?? "");
            if (own != null && mode == ReShadeModes.GlobalSelect)
                _gameNameService.PerGameAddonSelection[key] = ReShadeModes.Extras(own, global);
            else if (own != null && mode == "Select")
                _gameNameService.PerGameAddonSelection[key] = selectOpt == null && ReShadeModes.IsGlobalSelect(ViewModel.GetPerGameAddonMode(card.GameName, card.Source ?? ""))
                    ? ReShadeModes.ResolveAddons(ReShadeModes.GlobalSelect, own, global) : own;
            ViewModel.SetPerGameAddonMode(card.GameName, mode, card.Source ?? "");
            await ViewModel.DeployAddonsForCardAsync(card);
            await FlushDispatcherAsync();
            RefreshAfterTune(card);
            card = CurrentControlCard(card);
            var result = await Task.Run(() => AddonsResult(card, true, offered));
            if (!IsComponentInstalled(card, BackupComponents.ReShade))
                result["note"] = "ReShade isn't installed, so the add-ons are copied when it is.";
            return ControlReply.Success(result);
        });
    }

    private JsonObject AddonsResult(GameCardViewModel card, bool changed, List<AddonEntry> offered)
    {
        var mode = ReShadeModes.FromLabel(_detailPanelBuilder.GetAddonModeDisplay(card));
        var own = ViewModel.PerGameAddons(card.GameName, card.Source ?? "");
        var active = ReShadeModes.ResolveAddons(mode, own, ViewModel.Settings.EnabledGlobalAddons);
        var list = new JsonArray();
        foreach (var a in offered)
            list.Add(new JsonObject
            {
                ["name"] = a.PackageName,
                ["custom"] = a.SectionId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase),
                ["active"] = active.Contains(a.PackageName, StringComparer.OrdinalIgnoreCase),
            });
        return new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["changed"] = changed,
            ["mode"] = mode,
            ["extras"] = mode == ReShadeModes.GlobalSelect ? JsonNames(own ?? new()) : null,
            ["supported"] = !card.UseNormalReShade,
            ["active"] = JsonNames(active),
            ["available"] = list,
        };
    }
}
