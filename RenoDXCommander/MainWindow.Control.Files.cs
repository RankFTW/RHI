// MainWindow.Control.Files.cs -- control pipe commands for the user's own DLLs (custom-dll-*) and for a component's
// settings file in a game (component-config).

using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── Custom DLLs ───────────────────────────────────────────────────────────

    private async Task<ControlReply> RunCustomDllListForControlAsync(ControlRequest request)
    {
        GameCardViewModel? card = null;
        if (!string.IsNullOrWhiteSpace(request.Game)
            && ControlCommands.FindGame(ViewModel.AllCards, request, out card) is { } notFound) return notFound;
        return ControlReply.Success(await CustomDllResultAsync(card));
    }

    private async Task<JsonObject> CustomDllResultAsync(GameCardViewModel? card, bool? changed = null, string? note = null)
    {
        var service = ViewModel.CustomDlls;
        var (sources, states) = await Task.Run(() => (service.ListSources(),
            card == null ? null : service.GetStates(card.GameName, card.Source ?? "")));
        var dlls = new JsonArray();
        foreach (var s in sources)
        {
            var item = new JsonObject { ["file"] = s.FileName, ["name"] = s.Label };
            if (s.Problem != null) item["problem"] = s.Problem;
            else item["bitness"] = s.Is64Bit ? 64 : 32;
            dlls.Add(item);
        }
        var result = new JsonObject { ["folder"] = service.Folder, ["dlls"] = dlls };
        if (card == null || states == null) return result;
        result["game"] = card.GameName;
        result["store"] = card.Source;
        if (changed != null) result["changed"] = changed;
        var installed = new JsonArray();
        foreach (var (record, state) in states)
            installed.Add(new JsonObject { ["file"] = record.Source, ["installedAs"] = record.InstalledAs, ["state"] = state.ToString() });
        result["installed"] = installed;
        result["targetNames"] = JsonNames(CustomDllService.TargetNames(card.Is32Bit));
        if (note != null) result["note"] = note;
        return result;
    }

    private async Task<ControlReply> RunCustomDllInstallForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request);
        if (error != null) return error;
        var service = ViewModel.CustomDlls;
        var (sources, states) = await Task.Run(() => (service.ListSources(), service.GetStates(card.GameName, card.Source ?? "")));
        var files = sources.Select(s => s.FileName).ToList();
        if ((ControlCommands.MatchName(files, request.Component) ?? ControlCommands.MatchName(files, request.Component + ".dll")) is not { } file)
            return ControlErrors.Usage($"There's no custom DLL '{request.Component}'.",
                files.Count == 0 ? $"Put DLLs in {service.Folder}." : "Available: " + string.Join(", ", files) + ".");
        if (sources.First(s => s.FileName == file).Problem is { } problem)
            return ControlErrors.Refused($"{file} can't be used: {problem}.");

        var (current, currentState) = states.FirstOrDefault(s => s.Record.Source.Equals(file, StringComparison.OrdinalIgnoreCase));
        var proxyNames = CustomDllService.TargetNames(card.Is32Bit);
        var names = proxyNames.Append(file).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string? target;
        if (ControlCommands.OptValue(request.Options, "as") is { } asOpt)
            target = ControlCommands.MatchName(names, asOpt) ?? ControlCommands.MatchName(names, asOpt + ".dll");
        else
            target = current?.InstalledAs ?? proxyNames.FirstOrDefault(n => n.Equals(file, StringComparison.OrdinalIgnoreCase));
        if (target == null)
            return ControlErrors.Usage($"Which file name should {file} have in the game folder? Pass 'as' (--as dxgi.dll).", "Use one of: " + string.Join(", ", names) + ".");
        if (current != null && current.InstalledAs.Equals(target, StringComparison.OrdinalIgnoreCase))
            return ControlReply.Success(await CustomDllResultAsync(card, changed: false));
        if (current != null && currentState == CustomDllState.ChangedOutsideRhi)
            return ControlErrors.Refused($"{current.InstalledAs} was changed outside RHI, so RHI won't rename it.", "Uninstall the custom DLL first.");

        var game = MainViewModel.CustomDllGameFor(card);
        if (await Task.Run(() => CustomDllService.FolderBlockedReason(game)) is { } blocked) return ControlErrors.Refused(blocked);
        if (ControlGameBusy(card) is { } busy) return busy;
        if (!ControlCommands.OptFlag(request.Options, "force") && states.Count == 0) // the row asks for a game's first one only
        {
            if (NeedsVacConfirmation(card)) return VacConfirmation(card);
            var dismissed = (ViewModel.Settings.AntiCheatNoticesDismissed ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (card.IsDxvkBlacklisted && !dismissed.Contains("CustomDll", StringComparer.OrdinalIgnoreCase))
                return ControlErrors.NeedsConfirmation("anti_cheat",
                    $"{card.GameName} is on RHI's anti-cheat list. Using a custom DLL there can get the account banned.",
                    "Pass force: true (--force) only if you play offline or know its anti-cheat allows it.");
        }

        return await RunGatedControlChangeAsync($"custom-dll-install {file} {card.GameName}", async () =>
        {
            var owners = ViewModel.NonCustomDllOwners(card);
            var failure = await Task.Run(() =>
            {
                if (current == null) return service.Install(game, file, target, owners);
                // Renaming: check the new name is free, take the old copy out, and put it back if the new one can't go in
                if (owners.TryGetValue(target, out var owner)) return $"{target} is used by {owner} in this game.";
                if (service.Remove(game, file) is { } removeError) return removeError;
                var installError = service.Install(game, file, target, owners);
                if (installError != null && service.Install(game, file, current.InstalledAs, owners) is { } restoreError)
                    installError += $" It also couldn't be put back as {current.InstalledAs}: {restoreError}";
                return installError;
            });
            _detailPanelBuilder.RequestExtrasRebuild(card);
            return failure != null ? ControlErrors.Failed(failure) : ControlReply.Success(await CustomDllResultAsync(card, changed: true));
        });
    }

    private async Task<ControlReply> RunCustomDllUninstallForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false);
        if (error != null) return error;
        var service = ViewModel.CustomDlls;
        var installed = service.GetRecords(card.GameName, card.Source ?? "").Select(r => r.Source).ToList();
        List<string> remove;
        if (string.Equals(request.Component?.Trim(), "all", StringComparison.OrdinalIgnoreCase)) remove = installed;
        else
        {
            var files = installed.Concat(await Task.Run(() => service.ListSources().Select(s => s.FileName).ToList()))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if ((ControlCommands.MatchName(files, request.Component) ?? ControlCommands.MatchName(files, request.Component + ".dll")) is not { } file)
                return ControlErrors.Usage($"There's no custom DLL '{request.Component}'.",
                    installed.Count == 0 ? $"{card.GameName} has none installed." : "Installed: " + string.Join(", ", installed) + ".");
            remove = installed.Where(i => i.Equals(file, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (remove.Count == 0) return ControlReply.Success(await CustomDllResultAsync(card, changed: false));
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
        if (ControlGameBusy(card) is { } busy) return busy;

        return await RunGatedControlChangeAsync($"custom-dll-uninstall {string.Join(", ", remove)} {card.GameName}", async () =>
        {
            var game = MainViewModel.CustomDllGameFor(card);
            var messages = await Task.Run(() => remove.Select(f => service.Remove(game, f)).OfType<string>().ToList());
            _detailPanelBuilder.RequestExtrasRebuild(card);
            var errors = messages.Where(m => !m.StartsWith("Note:", StringComparison.Ordinal)).ToList(); // a note = removed, but a changed file stayed
            return errors.Count > 0
                ? ControlErrors.Failed(string.Join(" ", errors))
                : ControlReply.Success(await CustomDllResultAsync(card, changed: true, note: messages.Count > 0 ? string.Join(" ", messages) : null));
        });
    }

    // ── A component's settings file ───────────────────────────────────────────

    /// <summary>NR Nexus is a Neural Rendering method, not a target of its own; only its settings are reached by name.</summary>
    private static readonly ControlTargets.Target NrNexusTarget = new(NrNexusService.Component, "NR Nexus", ControlTargets.Kind.NeuralRendering);

    private static readonly string[] ControlConfigIds =
    {
        BackupComponents.ReLimiter, BackupComponents.DisplayCommander, BackupComponents.OptiScaler,
        TuneExtraIds.BfiPresenter, TuneExtraIds.HdrBridge, TuneExtraIds.UnityBridge, TuneExtraIds.Dlssg2030, TuneExtraIds.Hsf, ControlTargets.Reflex2WarpId,
        TuneExtraIds.MfgUnlock, TuneExtraIds.AnrStandalone, NrNexusTarget.AppId,
    };

    private string? ControlConfigPath(GameCardViewModel card, string id)
    {
        var dir = card.InstallPath!;
        if (id == NrNexusTarget.AppId) return NrNexusBridgeInstall.IsPresent(dir)
            ? Path.Combine(NrNexusService.AddonDir(dir), "ReShade.ini") : Path.Combine(dir, "reshade.ini");
        if (id == BackupComponents.ReLimiter) return Path.Combine(ModInstallService.GetAddonDeployPath(dir), "relimiter.ini");
        if (id == BackupComponents.DisplayCommander) return Path.Combine(ModInstallService.GetAddonDeployPath(dir), "DisplayCommander.ini");
        if (id == BackupComponents.OptiScaler) return Path.Combine(dir, OptiScalerService.IniFileName);
        if (id == TuneExtraIds.BfiPresenter) return BfiPresenterService.IniPathOf(dir, ViewModel.GetBfiPresenterInstalledAs(card.GameName, card.Source ?? ""));
        if (id == TuneExtraIds.HdrBridge) return HdrBridgeService.CfgPathOf(dir, ViewModel.GetHdrBridgeInstalledAs(card.GameName, card.Source ?? ""));
        if (id == TuneExtraIds.UnityBridge) return UnityBridgeService.IniPathOf(dir);
        if (id == TuneExtraIds.Dlssg2030) return Path.Combine(dir, Dlssg20_30Service.IniFileName);
        if (id == TuneExtraIds.MfgUnlock) return MfgUnlockService.GetIniPath(dir, card.Is32Bit);
        if (id == TuneExtraIds.AnrStandalone) return AnrStandaloneService.GetIniPath(dir);
        if (id == ControlTargets.Reflex2WarpId) return Reflex2WarpService.IniPath(dir);
        return HsfService.IniPath(dir);
    }

    private async Task<ControlReply> RunComponentConfigForControlAsync(ControlRequest request)
    {
        var named = NrNexusTarget.Aliases.Contains(ControlTargets.Normalize(request.Component ?? "")) ? NrNexusTarget : ControlTargets.Find(request.Component);
        if (named is not { } component || !ControlConfigIds.Contains(component.AppId))
            return ControlErrors.Usage($"'{request.Component}' has no settings file RHI can change.",
                "Use one of: " + string.Join(", ", ControlConfigIds.Select(ConfigNameOf)) + ".");
        var id = component.AppId;
        var (card, error) = await FindControlGameAsync(request);
        if (error != null) return error;
        if (id == NrNexusTarget.AppId && await Task.Run(() => ViewModel.NexusCardError(card)) is { } conflict)
            return ControlErrors.Refused(conflict);
        bool force = ControlCommands.OptFlag(request.Options, "force");
        var filter = ControlCommands.OptValue(request.Options, "filter");

        List<ControlCommands.IniAssignment>? wanted = null;
        if (ControlCommands.OptValue(request.Options, "set") is { } set
            && !ControlCommands.TryParseAssignments(set, out wanted, out var parseError))
            return ControlErrors.Usage(parseError!, "For example: --set FrameLimiter.target_fps=117");

        if (request.Options?.ContainsKey("sr-version") == true)
        {
            if (id != NrNexusTarget.AppId || wanted != null || request.Options.ContainsKey("dll-name"))
                return ControlErrors.Usage("sr-version is a standalone NR Nexus choice; use it without set or dll-name.");
            var dlss = App.Services.GetRequiredService<IDlssStreamlineService>();
            var previous = ViewModel.GetNrNexusSrVersion(card.GameName, card.Source ?? "");
            if (!ControlCommands.TryParseNrNexusSrSelection(ControlCommands.OptValue(request.Options, "sr-version"),
                    dlss.DlssVersions, previous, out var srSelection))
                return ControlErrors.Usage("Unknown NR Nexus SR version.", "Use Bundled, Latest or an offered exact SR version.");
            if (ControlGameBusy(card) is { } srBusy) return srBusy;
            if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
            return await RunGatedControlChangeAsync($"component-config NR Nexus SR {card.GameName}", async () =>
            {
                try { await ViewModel.ApplyNrNexusSrSelectionAsync(card, srSelection); }
                catch (Exception ex) { return ControlErrors.Failed($"NR Nexus SR selection not changed: {ex.Message}"); }
                RefreshAfterTune(card);
                var result = new JsonObject
                {
                    ["game"] = card.GameName, ["store"] = card.Source, ["component"] = ConfigNameOf(id),
                    ["installed"] = await Task.Run(() => NrNexusService.IsInstalledIn(card.InstallPath!)),
                    ["changed"] = true,
                };
                await AddNrNexusSrConfigAsync(result, card);
                return ControlReply.Success(result);
            });
        }

        if (request.Options?.ContainsKey("anr") == true)
        {
            if (id != TuneExtraIds.Hsf || wanted != null || request.Options.ContainsKey("dll-name") || request.Options.ContainsKey("sr-version"))
                return ControlErrors.Usage("anr is a standalone HSF choice; use it without set, dll-name or sr-version.");
            var anrAction = (ControlCommands.OptValue(request.Options, "anr") ?? "").Trim().ToLowerInvariant();
            if (anrAction is not ("install" or "remove"))
                return ControlErrors.Usage("Unknown ANR action.", "Use --anr install or --anr remove.");
            if (!await Task.Run(() => HsfService.IsInstalledIn(card.InstallPath ?? "", card.Is32Bit)))
                return ControlErrors.Refused($"HSF isn't installed in {card.GameName}.", "Install HSF first.");
            if (ControlGameBusy(card) is { } anrBusy) return anrBusy;
            if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);

            bool hasAnr = await Task.Run(() => HsfService.HasAnrFiles(card.InstallPath!));
            bool rhiAnr = await Task.Run(() => HsfService.IsRhiAnrInstalled(card.InstallPath!));
            if (anrAction == "install" && !hasAnr && !ViewModel.Settings.AnrFgClosedSourceDismissed && !force)
                return ControlErrors.NeedsConfirmation("closed_source",
                    "ANR FG (Apex Compute) is closed source and has no open-source licence.",
                    "Pass force: true (--force) to download and install ANR files into HSF_anr.");
            if (anrAction == "remove" && hasAnr && !rhiAnr && !force)
                return ControlErrors.NeedsConfirmation("manual_anr",
                    $"HSF_anr in {card.GameName} was installed manually, not by RHI.",
                    "Pass force: true (--force) to remove it.");

            return await RunGatedControlChangeAsync($"component-config HSF ANR {anrAction} {card.GameName}", async () =>
            {
                var anrError = anrAction == "install"
                    ? await ViewModel.InstallHsfAnrAsync(card)
                    : await ViewModel.RemoveHsfAnrAsync(card);
                if (anrError != null) return ControlErrors.Failed(anrError);
                _detailPanelBuilder.RequestExtrasRebuild(card);
                var result = new JsonObject
                {
                    ["game"] = card.GameName, ["store"] = card.Source, ["component"] = ConfigNameOf(id),
                    ["installed"] = true, ["changed"] = true, ["action"] = anrAction,
                };
                await AddHsfAnrConfigAsync(result, card);
                return ControlReply.Success(result);
            });
        }

        string? dcName = null;
        if (ControlCommands.OptValue(request.Options, "dll-name") is { } dllOpt)
        {
            if (id != BackupComponents.DisplayCommander)
                return ControlErrors.Usage("dll-name is for display-commander here.", "Use reshade-settings or optiscaler-settings for theirs.");
            var (items, selected) = _detailPanelBuilder.GetDcDllNameChoices(card);
            dcName = ControlCommands.IsDefaultWord(dllOpt) ? DllOverrideService.PlaceholderName
                : ControlCommands.MatchName(items, dllOpt) ?? ControlCommands.MatchName(items, dllOpt + ".dll");
            if (dcName == null)
                return ControlErrors.Usage($"Display Commander can't use the DLL name '{dllOpt}' in {card.GameName}.",
                    "Use one of: default, " + string.Join(", ", items.Where(i => i != DllOverrideService.PlaceholderName)) + ".");
            if (dcName == selected) dcName = null;
            else if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
            else if (await Task.Run(() => DetailPanelBuilder.DcNamePickNeedsDialog(card, dcName)))
                return ControlErrors.Refused($"{dcName} is already in {card.GameName}'s folder and isn't Display Commander's.", "Use another name.");
        }

        bool installed = id == NrNexusTarget.AppId ? await Task.Run(() => NrNexusService.IsInstalledIn(card.InstallPath ?? ""))
            : component.Kind == ControlTargets.Kind.Extra
            ? await Task.Run(() => _detailPanelBuilder.TuneExtraInstalled(card, id))
            : component.Kind == ControlTargets.Kind.Experimental ? await Task.Run(() => Reflex2WarpService.IsInstalledIn(card.InstallPath ?? ""))
            : IsComponentInstalled(card, id);
        var path = ControlConfigPath(card, id);
        var (entries, documented, readError) = await ReadControlConfigAsync(card, id, path);
        if (readError != null) return ControlErrors.Failed($"The settings file couldn't be read: {readError}");
        if (wanted == null && dcName == null)
        {
            var readResult = ConfigResult(card, id, installed, path, false, entries, documented, filter);
            if (id == NrNexusTarget.AppId) await AddNrNexusSrConfigAsync(readResult, card);
            if (id == TuneExtraIds.Hsf) await AddHsfAnrConfigAsync(readResult, card);
            return ControlReply.Success(readResult);
        }

        var values = new List<(string Section, string Key, string Value)>();
        if (wanted != null)
        {
            if (!installed) return ControlErrors.Refused($"{component.Name} isn't installed in {card.GameName}.", "Install it first.");
            if (path == null || (id == BackupComponents.OptiScaler && entries == null))
                return ControlErrors.Refused($"{component.Name} has no settings file in {card.GameName} yet.", "Start the game once, or reinstall it.");
            // OptiScaler's settings include the ones its build knows but the file doesn't list yet
            var known = documented?.Select(s => new ControlCommands.IniEntry(s.Section, s.Key, s.Value)).ToList() ?? entries ?? new();
            var nexusKeys = id == NrNexusTarget.AppId ? await Task.Run(() => NexusConfigKeys(card.InstallPath!)) : null;
            var nexusVersion = nexusKeys != null ? NrNexusService.InstalledConfigVersion(card.InstallPath!) : null;
            if (nexusKeys != null) known.AddRange(nexusKeys.Where(k => known.All(e => !e.Key.Equals(k, StringComparison.OrdinalIgnoreCase)))
                .Select(k => new ControlCommands.IniEntry(NrNexusService.IniSection, k, "")));
            if (id == TuneExtraIds.Hsf && known.All(e => !e.Key.Equals(HsfService.FgEngineKey, StringComparison.OrdinalIgnoreCase)))
                known.Add(new ControlCommands.IniEntry("HSF", HsfService.FgEngineKey, HsfService.EngineDlssg));
            var unknown = new List<string>();
            foreach (var w in wanted)
            {
                var (section, key, isKnown) = ControlCommands.ResolveSetting(w.Name, known);
                if (section.Length == 0 || key.Length == 0) return ControlErrors.Usage($"'{w.Name}' isn't Section.Key.");
                // reshade.ini is ReShade's: only NR Nexus's own section is changed here
                if (id == NrNexusTarget.AppId && !section.Equals(NrNexusService.IniSection, StringComparison.OrdinalIgnoreCase))
                    return ControlErrors.Usage($"'{w.Name}' isn't an NR Nexus setting.", $"Use {NrNexusService.IniSection}.<Name>, for example {NrNexusService.IniSection}.{NrNexusFg.Enabled}=1.");
                if (nexusKeys != null && NexusDisplayKeys.Contains(key))
                {
                    if (!nexusKeys.Contains(key)) return ControlErrors.Refused($"The installed NR Nexus version or graphics API doesn't support {key}.");
                    int maximum = key.Equals(NrNexusFg.Fullscreen, StringComparison.OrdinalIgnoreCase)
                        ? NrNexusFg.FullscreenMaximum(nexusVersion) : 1;
                    if (!NrNexusFg.ValidChoice(w.Value, maximum))
                        return ControlErrors.Usage($"Use 0 through {maximum} for {key}.");
                }
                if (nexusKeys != null && nexusKeys.Contains(key)
                    && NrNexusFg.ValueMaximum(key, nexusVersion) is { } limit && !NrNexusFg.ValidChoice(w.Value, limit))
                    return ControlErrors.Usage($"Use 0 through {limit} for {key}.");
                if (!isKnown) unknown.Add(w.Name);
                values.Add((section, key, w.Value));
            }
            if (unknown.Count > 0 && !force)
                return ControlErrors.NeedsConfirmation("unknown_setting",
                    entries == null ? $"{Path.GetFileName(path)} isn't in the game folder yet, so RHI can't check the names: {string.Join(", ", unknown)}."
                                    : $"Not in {Path.GetFileName(path)}: {string.Join(", ", unknown)}.",
                    "Run component-config without set to see the names, or pass force: true (--force) to add them.");
        }
        if (ControlGameBusy(card) is { } busy) return busy;

        string? frameWarpNote = null;
        return await RunGatedControlChangeAsync($"component-config {component.Name} {card.GameName}", async () =>
        {
            if (dcName != null)
            {
                if (!await _detailPanelBuilder.ApplyDcDllNameAsync(card, card.GameName, dcName))
                    return ControlErrors.Refused($"Display Commander can't use {dcName} in {card.GameName}: another component has that name, or the game needs it.");
                await FlushDispatcherAsync();
                RefreshAfterTune(card);
                card = CurrentControlCard(card);
            }
            if (values.Count > 0)
            {
                var writeError = await Task.Run(() => (id == NrNexusTarget.AppId ? ViewModel.NexusCardError(card) : null)
                    ?? WriteControlConfig(card.InstallPath!, id, path!, values));
                if (writeError != null) return ControlErrors.Failed($"The settings file couldn't be written: {writeError}");
                if (id == BackupComponents.OptiScaler) KeepOptiScalerEdits(card, values);
                if (id == TuneExtraIds.MfgUnlock && values.Any(v => v.Section.Equals(MfgUnlockLatewarp.IniSection, StringComparison.OrdinalIgnoreCase)
                        && v.Key.Equals("Enabled", StringComparison.OrdinalIgnoreCase)))
                    frameWarpNote = await SyncMfgFrameWarpForControlAsync(card);
                _detailPanelBuilder.RequestExtrasRebuild(card);
            }
            path = ControlConfigPath(card, id);
            (entries, documented, readError) = await ReadControlConfigAsync(card, id, path);
            if (readError != null) return ControlErrors.Failed($"The settings could not be read back: {readError}");
            var result = ConfigResult(card, id, installed, path, true, entries, documented, filter, values);
            if (card.IsRunning && values.Count > 0) result["note"] = "The game is running: it may need a restart, and it may overwrite the file when it closes.";
            if (frameWarpNote != null) result["note"] = frameWarpNote;
            if (id == NrNexusTarget.AppId) await AddNrNexusSrConfigAsync(result, card);
            if (id == TuneExtraIds.Hsf) await AddHsfAnrConfigAsync(result, card);
            return ControlReply.Success(result);
        });
    }

    private static async Task AddHsfAnrConfigAsync(JsonObject result, GameCardViewModel card)
    {
        var dir = card.InstallPath ?? "";
        var (supported, hasFiles, rhiOwned, ver) = await Task.Run(() => (
            HsfService.SupportsAnr(dir, card.Is32Bit),
            HsfService.HasAnrFiles(dir),
            HsfService.IsRhiAnrInstalled(dir),
            HsfService.ReadAnrVersion(dir)));
        result["anr"] = new JsonObject
        {
            ["supported"] = supported,
            ["installed"] = hasFiles,
            ["rhiManaged"] = rhiOwned,
            ["version"] = ver,
        };
    }

    private async Task AddNrNexusSrConfigAsync(JsonObject result, GameCardViewModel card)
    {
        var dlss = App.Services.GetRequiredService<IDlssStreamlineService>();
        var selected = ViewModel.GetNrNexusSrVersion(card.GameName, card.Source ?? "");
        var actual = await Task.Run(() =>
        {
            var path = NrNexusService.SrDllPath(card.InstallPath!);
            return File.Exists(path) ? DlssStreamlineService.FormatVersion(dlss.GetFileVersion(path)) : null;
        });
        result["srSelection"] = string.IsNullOrEmpty(selected) ? "Bundled" : selected;
        result["srInstalledVersion"] = actual;
        result["srLatestStableVersion"] = dlss.LatestStableDlssVersion;
        result["srVersions"] = JsonNames(dlss.DlssVersions.Prepend("Latest").Prepend("Bundled"));
    }

    /// <summary>After FrameWarp.Enabled was written: nvngx_latewarp.dll comes or goes with it, as in the ⚙. Returns a note, or null.</summary>
    private async Task<string?> SyncMfgFrameWarpForControlAsync(GameCardViewModel card)
    {
        if (!await Task.Run(() => MfgUnlockLatewarp.IsEnabled(card.InstallPath!)))
        {
            if (!card.IsRunning) await Task.Run(() => ViewModel.RemoveMfgLatewarp(card));
            return null;
        }
        if (ViewModel.MfgFrameWarpBlock(card) is { } block) return $"Frame Warp won't run here: {block}";
        if (card.IsRunning) return "The game is running: RHI adds nvngx_latewarp.dll at its next check after the game is closed.";
        return await Task.Run(() => ViewModel.ReconcileMfgLatewarpAsync(card)) is { } error
            ? $"nvngx_latewarp.dll couldn't be added, so Frame Warp can't run yet: {error}" : null;
    }

    /// <summary>The file's settings (null = no file yet), and for OptiScaler the documented ones with their help.</summary>
    private static Task<(List<ControlCommands.IniEntry>? Entries, List<OsIniSetting>? Documented, string? Error)> ReadControlConfigAsync(
        GameCardViewModel card, string id, string? path)
    {
        var dir = card.InstallPath!;
        return Task.Run<(List<ControlCommands.IniEntry>?, List<OsIniSetting>?, string?)>(() =>
        {
            try
            {
                if (path == null || !File.Exists(path)) return (null, null, null);
                if (id == NrNexusTarget.AppId)
                    return (ReadNexusEntries(dir), null, null);
                var read = ControlCommands.ReadIni(File.ReadAllLines(path));
                // hdrbridge.cfg and anr.ini have no sections: their lines are listed as "cfg.<Name>" so --set cfg.sr=1 works
                if (id is TuneExtraIds.HdrBridge or TuneExtraIds.AnrStandalone)
                    read = read.Select(e => e.Section.Length == 0 ? e with { Section = HdrBridgeCfgSection } : e).ToList();
                return (read, id == BackupComponents.OptiScaler ? OsIniEditor.Load(dir) : null, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[MainWindow.Control.ReadControlConfig] '{path}' — {ex.Message}");
                return (null, null, ex.Message);
            }
        });
    }

    /// <summary>The pseudo-section that stands for hdrbridge.cfg's section-less lines in component-config.</summary>
    private const string HdrBridgeCfgSection = "cfg";

    private static string ConfigNameOf(string id) => id == NrNexusTarget.AppId ? NrNexusTarget.Name : ControlTargets.NameOf(id);

    private static readonly HashSet<string> NexusDisplayKeys = new(StringComparer.OrdinalIgnoreCase)
        { "NRFullscreenMode", "NRBridgeDpiAware", "NRBridgeUpgradeD3D9" };

    internal static HashSet<string> NexusConfigKeys(string folder)
    {
        bool bridge = NrNexusBridgeInstall.IsInstalled(folder);
        var keys = NrNexusFg.KnownKeys(NrNexusService.InstalledConfigVersion(folder))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (NrNexusService.SupportsFullscreenMode(folder)) keys.Add("NRFullscreenMode");
        if (bridge)
        {
            keys.Add("NRBridgeDpiAware");
            if (NrNexusBridgeInstall.ReadApi(folder) == GraphicsApiType.DirectX9) keys.Add("NRBridgeUpgradeD3D9");
        }
        return keys;
    }

    internal static List<ControlCommands.IniEntry> ReadNexusEntries(string folder)
    {
        var keys = NexusConfigKeys(folder);
        return NrNexusService.ReadIniSection(folder)
            .Where(kv => !NexusDisplayKeys.Contains(kv.Key) || keys.Contains(kv.Key))
            .Select(kv => new ControlCommands.IniEntry(NrNexusService.IniSection, kv.Key, kv.Value)).ToList();
    }

    private static string? WriteControlConfig(string gameDir, string id, string path, List<(string Section, string Key, string Value)> values)
    {
        if (id == BackupComponents.OptiScaler) return OsIniEditor.WriteValues(gameDir, values); // backs the file up first
        if (id == NrNexusTarget.AppId)
        {
            // As the ⚙: with the keys that belong to the change
            var changes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, key, value) in values) changes[key] = value;
            var all = changes.Keys.All(NexusDisplayKeys.Contains) ? changes
                : NrNexusFg.Complete(NrNexusService.ReadIniSection(gameDir), changes,
                    NrNexusService.InstalledConfigVersion(gameDir));
            return NrNexusService.WriteIniValues(gameDir, all) ? null : "reshade.ini is in use or read-only; close the game.";
        }
        try
        {
            foreach (var (section, key, value) in values)
            {
                if (id == TuneExtraIds.HdrBridge)
                {
                    if (!section.Equals(HdrBridgeCfgSection, StringComparison.OrdinalIgnoreCase))
                        return $"HDR Bridge's file has no sections: use {HdrBridgeCfgSection}.<Name>, for example {HdrBridgeCfgSection}.Enabled=0.";
                    HdrBridgeService.SetCfg(path, key, value);
                }
                else if (id == TuneExtraIds.AnrStandalone)
                {
                    if (!section.Equals(HdrBridgeCfgSection, StringComparison.OrdinalIgnoreCase))
                        return $"ANR's anr.ini has no sections: use {HdrBridgeCfgSection}.<Name>, for example {HdrBridgeCfgSection}.fg=0.";
                    AnrStandaloneService.SetIniKey(path, key, value);
                }
                else Dlssg20_30Service.WriteIniValue(path, section, key, value);
                CrashReporter.Log($"[MainWindow.Control.WriteControlConfig] [{section}] {key}={value} in '{path}'");
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[MainWindow.Control.WriteControlConfig] '{path}' — {ex.Message}");
            return ex.Message;
        }
    }

    /// <summary>As the ⚙'s Apply: edits are kept for the next reinstall, and the Frame Generation choices follow them.</summary>
    private void KeepOptiScalerEdits(GameCardViewModel card, List<(string Section, string Key, string Value)> values)
    {
        var store = card.Source ?? "";
        var saved = ViewModel.GetOsIniEdits(card.GameName, store);
        foreach (var (section, key, value) in values)
        {
            saved[OsIniEditor.MakeId(section, key)] = value;
            if (!section.Equals("FrameGen", StringComparison.OrdinalIgnoreCase)) continue;
            if (key.Equals("FGInput", StringComparison.OrdinalIgnoreCase)) ViewModel.SetOsFgInput(card.GameName, value, store);
            else if (key.Equals("FGOutput", StringComparison.OrdinalIgnoreCase)) ViewModel.SetOsFgOutput(card.GameName, value, store);
            else if (key.Equals("FGNvngxReplacement", StringComparison.OrdinalIgnoreCase)) ViewModel.SetOsFgNvngxReplacement(card.GameName, value, store);
        }
        ViewModel.SetOsIniEdits(card.GameName, saved, store);
    }

    private JsonObject ConfigResult(GameCardViewModel card, string id, bool installed, string? path, bool changed, List<ControlCommands.IniEntry>? entries,
        List<OsIniSetting>? documented, string? filter, List<(string Section, string Key, string Value)>? written = null)
    {
        var result = new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["component"] = ConfigNameOf(id),
            ["installed"] = installed,
            ["changed"] = changed,
            ["file"] = entries == null ? null : path,
        };
        if (id == BackupComponents.DisplayCommander)
        {
            var name = _detailPanelBuilder.GetDcDllNameChoices(card).Selected;
            result["dllName"] = name == DllOverrideService.PlaceholderName ? "default" : name;
        }
        bool Matches(string section, string key) => filter == null || $"{section}.{key}".Contains(filter, StringComparison.OrdinalIgnoreCase);
        if (written is { Count: > 0 })
        {
            // After a change only what was set is sent back, read from the file again
            result["settings"] = ControlCommands.IniJson((entries ?? new()).Where(e => written.Any(w =>
                w.Section.Equals(e.Section, StringComparison.OrdinalIgnoreCase) && w.Key.Equals(e.Key, StringComparison.OrdinalIgnoreCase))));
        }
        else if (documented != null && filter != null)
        {
            // A filtered OptiScaler list has room for what each setting does
            var details = new JsonArray();
            foreach (var s in documented.Where(s => Matches(s.Section, s.Key)))
                details.Add(new JsonObject
                {
                    ["name"] = $"{s.Section}.{s.Key}", ["value"] = s.Value, ["default"] = s.Default,
                    ["options"] = JsonNames(s.Options.Select(o => o.Value)), ["help"] = s.Help,
                });
            result["settings"] = details;
        }
        else if (documented != null)
            result["settings"] = ControlCommands.IniJson(documented.Select(s => new ControlCommands.IniEntry(s.Section, s.Key, s.Value)));
        else if (entries != null)
            result["settings"] = ControlCommands.IniJson(entries.Where(e => Matches(e.Section, e.Key)));
        return result;
    }
}
