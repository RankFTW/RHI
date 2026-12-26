using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private static ControlReply BridgeInUse() => ControlErrors.Refused(
        "NR Nexus Bridge owns or depends on the graphics files in this folder.",
        "Remove NR Nexus through neural-rendering first. Repair an incomplete Bridge in RHI.");

    private async Task<ControlReply?> CheckGraphicsComponentAsync(GameCardViewModel card, string id)
    {
        if (id is not (TuneExtraIds.Dxvk or TuneExtraIds.DgVoodoo or BackupComponents.ReShade)) return null;
        var folder = card.InstallPath;
        if (await Task.Run(() => NrNexusBridgeInstall.HasLayout(folder))) return BridgeInUse();
        if (id is TuneExtraIds.Dxvk or TuneExtraIds.DgVoodoo)
        {
            if (await Task.Run(() => DgVoodooService.HasLegacyInstall(folder)))
                return ControlErrors.Refused("Use game graphics to manage the converter in this folder.");
            if (card.DxvkIsInstalling) return ControlErrors.GameBusy(card.GameName);
            if (id == TuneExtraIds.Dxvk && DxvkService.InstallApi(card, card.DxvkRecord) == GraphicsApiType.DirectX8)
                return ControlErrors.Refused("Use game graphics to manage the Direct3D 8 pair.",
                    "Preview with game graphics <game> --action preview --route dxvk --api dx8 --exe <filename.exe>.");
            var others = ViewModel.AllCards.Where(c => c != card).Select(c => c.InstallPath).ToArray();
            if (await Task.Run(() => ControlCommands.GraphicsFolderBlock(folder, others)) is { } reason)
                return ControlErrors.Refused(reason);
        }
        return null;
    }

    private async Task<ControlReply> RunGameGraphicsForControlAsync(ControlRequest request)
    {
        if (GraphicsControlOptions.Parse(request, out var options) is { } error) return ControlErrors.Usage(error);
        var (card, failure) = await FindControlGameAsync(request);
        if (failure != null) return failure;
        var folder = card.InstallPath;
        var game = card.GameName;
        var store = card.Source ?? "";
        bool x86 = card.Is32Bit;
        var dxvk = App.Services.GetRequiredService<IDxvkService>();
        var legacy = App.Services.GetRequiredService<DgVoodooService>();

        ControlReply? Busy()
        {
            if (IsShuttingDown) return ControlErrors.Closing();
            if (!ViewModel.AllCards.Contains(card) || card.GameName != game || (card.Source ?? "") != store
                || card.InstallPath != folder || x86 != card.Is32Bit || card.DxvkIsInstalling || ControlGameBusy(card) != null)
                return ControlErrors.GameBusy(game);
            if (card.IsRunning) return ControlErrors.GameRunning(game);
            if (SafeModeService.Default.IsActive(folder)) return ControlErrors.SafeMode([game]);
            return null;
        }

        async Task<ControlReply> StatusAsync(bool changed)
        {
            var result = await Task.Run(() => ControlCommands.GraphicsStatus(folder, dxvk.FindRecord(game, folder), x86));
            result["game"] = game;
            result["store"] = store;
            result["changed"] = changed;
            result["bits"] = x86 ? 32 : 64;
            result["apis"] = JsonNames(card.DetectedApis.Prepend(card.GraphicsApi).Distinct().Select(api => api.ToString()));
            result["executables"] = await Task.Run(() => JsonNames(Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(p => !File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint) && !CustomGameExeScorer.IsNeverGameExe(Path.GetFileName(p)))
                .Select(p => Path.GetFileName(p)).Order(StringComparer.OrdinalIgnoreCase).Take(128)));
            return ControlReply.Success(result);
        }

        async Task<ControlReply> RunAsync()
        {
            if (options.Action == "status") return await StatusAsync(false);
            if (Busy() is { } busy) return busy;
            var others = ViewModel.AllCards.Where(c => c != card).Select(c => c.InstallPath).ToArray();
            if (await Task.Run(() => ControlCommands.GraphicsFolderBlock(folder, others)) is { } reason)
                return ControlErrors.Refused(reason);
            // The pipeline action edits only the verified config. The service checks
            // that any installed Bridge still owns this exact DX8 -> Vulkan route.
            if (options.Action != "pipeline" && await Task.Run(() => NrNexusBridgeInstall.HasLayout(folder))) return BridgeInUse();

            var prior = await Task.Run(() => dxvk.FindRecord(game, folder));
            bool pair = options.Route == "dxvk";
            bool installing = options.Action is "preview" or "install";
            bool recovery = options.Action == "recover-uninstall";
            if (await Task.Run(() => DgVoodooService.HasPendingLegacy(folder)) != recovery)
                return ControlErrors.Refused(recovery ? "No interrupted transaction to recover."
                    : "An interrupted transaction requires recover-uninstall.");
            if (pair && await Task.Run(() => DgVoodooService.HasLegacyInstall(folder)))
                return ControlErrors.Refused("Remove the existing graphics converter first.");
            if (prior != null && !string.IsNullOrEmpty(prior.Store) && !prior.Store.Equals(store, StringComparison.OrdinalIgnoreCase))
                return ControlErrors.Refused("The DXVK record belongs to another store.");
            if ((!pair || prior == null) && await Task.Run(() => DxvkService.HasInstallInFolder(folder)))
                return ControlErrors.Refused("Resolve the existing DXVK installation in this folder first.");

            var api = GraphicsApiDetector.ParseApiString(options.Api);
            if (options.Action == "pipeline")
            {
                await Task.Run(() => ControlCommands.GraphicsExe(folder, options.Exe!, api, x86));
                if (Busy() is { } pending) return pending;
                var setting = await Task.Run(() => dxvk.SetDx8Pipeline(game, store, folder, x86, options.Pipeline == "reduce-stutter"));
                if (setting.Error != null) return ControlErrors.Refused(setting.Error);
                if (card.InstallPath == folder) card.DxvkRecord = setting.Record;
                return await StatusAsync(setting.Changed);
            }
            var route = options.Route switch
            {
                "dgvoodoo11" => LegacyGraphicsRoute.DgVoodoo11, "dgvoodoo12" => LegacyGraphicsRoute.DgVoodoo12,
                "d3d8to9" => LegacyGraphicsRoute.D3D8To9, _ => (LegacyGraphicsRoute?)null,
            };
            var variant = options.Variant switch
            {
                "stable" => DxvkVariant.Stable, "development" => DxvkVariant.Development, "liliumhdr" => DxvkVariant.LiliumHdr,
                _ => ViewModel.ResolveDxvkVariant(game, store),
            };
            string? exe = null;
            var plan = new JsonObject();
            if (installing)
            {
                if (card.GraphicsApi != api && !card.DetectedApis.Contains(api)
                    && !(pair && DxvkService.RecordOwnsD3d8(prior)))
                    return ControlErrors.Refused("Select the original graphics API in RHI before installing a converter.");
                exe = await Task.Run(() => ControlCommands.GraphicsExe(folder, options.Exe!, api, x86));
                if (pair)
                {
                    if (DxvkService.InstallApi(card, prior) != GraphicsApiType.DirectX8)
                        return ControlErrors.Refused("Select DirectX 8 for this game first.");
                    if (prior == null && _detailPanelBuilder.TuneExtraBlocked(card, TuneExtraIds.Dxvk) is { } blocked)
                        return ControlErrors.ExtraBlocked(TuneExtraIds.Dxvk, blocked);
                    if (DxvkService.FindHeldName(card, prior, ViewModel.GetRhiDllOwners(card)) is { } owner)
                        return ControlErrors.Refused($"{owner.Name} belongs to {owner.Owner}.");
                    bool rs = prior == null && card.RsRecord?.InstalledAs.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase) == true;
                    if (await Task.Run(() => DxvkService.CheckDx8Targets(folder, prior,
                        rs && AuxInstallService.IsReShadeFile(Path.Combine(folder, "d3d9.dll")))) is { } conflict)
                        return ControlErrors.Refused(conflict);
                    plan = new JsonObject
                    {
                        ["route"] = "dxvk", ["api"] = "dx8", ["exe"] = options.Exe, ["bits"] = x86 ? 32 : 64,
                        ["variant"] = variant.ToString(),
                        ["files"] = JsonNames(DxvkService.DetermineRequiredDlls(api, x86).dllNames),
                    };
                }
                else
                {
                    var preview = await Task.Run(() => DgVoodooService.PreviewLegacy(exe, api, route!.Value, options.Borderless));
                    plan = ControlCommands.LegacyGraphicsDetails(exe, preview);
                }
                if (options.Action == "preview")
                    return ControlReply.Success(new JsonObject { ["game"] = game, ["changed"] = false, ["plan"] = plan });
            }
            else if (pair)
            {
                if (!DxvkService.RecordOwnsD3d8(prior) || prior!.Dx8FileHashes == null)
                    return ControlErrors.Refused("No managed DXVK Direct3D 8 pair is recorded for this game.");
                if (await Task.Run(() => DxvkService.CheckDx8Targets(folder, prior, false)) is { } conflict)
                    return ControlErrors.Refused(conflict);
            }
            else if (!recovery && (await Task.Run(() => DgVoodooService.VerifiedLegacy(folder)))?.Install.Route != route)
                return ControlErrors.Refused("The requested route does not match the verified installation.");

            if (Busy() is { } changed) return changed;
            if (!options.Force)
            {
                var warnings = new List<string>();
                if (installing)
                {
                    warnings.Add($"Install {options.Route} for {game}? Graphics wrappers can cause crashes or visual glitches. Anti-cheat games may ban players using them.");
                    if (NeedsVacConfirmation(card)) warnings.Add(VacConfirmation(card).Error!.Message);
                    if (pair)
                    {
                        warnings.Add("DXVK can disrupt overlays, blocks exclusive fullscreen and may stutter while compiling shaders. A managed ReShade proxy may move to Vulkan.");
                        if (ViewModel.Manifest?.InstallWarnings?.TryGetValue(game, out var messages) == true
                            && messages.TryGetValue("dxvk", out var warning)) warnings.Add(warning);
                    }
                }
                else if (recovery) warnings.Add($"Recover the interrupted graphics transaction for {game} and uninstall the restored converter?");
                if (pair && (prior?.IsLiliumHdrMode == true) != (installing && variant == DxvkVariant.LiliumHdr))
                    warnings.Add("This also changes the game's Lilium HDR driver profile setting.");
                if (warnings.Count > 0) return ControlErrors.NeedsConfirmation("graphics_converter", string.Join("\n", warnings));
            }
            if (pair)
            {
                if (installing) await ViewModel.InstallConfirmedDxvkAsync(card, variant);
                else if (!await ViewModel.UninstallDxvkAsync(card))
                    return ControlErrors.Failed(card.DxvkActionMessage ?? "DXVK removal failed.");
                await FlushDispatcherAsync();
                var current = await Task.Run(() => dxvk.FindRecord(game, folder));
                if (installing ? current?.InstalledAt == prior?.InstalledAt || !await Task.Run(() => ControlCommands.VerifiedDx8Pair(folder, current, x86))
                               : current != null)
                    return ControlErrors.Failed($"Could not verify the DXVK change. {card.DxvkActionMessage}");
            }
            else
            {
                if (installing)
                    await legacy.InstallLegacyAsync(exe!, api, route!.Value, options.Borderless, cancellationToken: LifetimeToken);
                else await legacy.RemoveLegacyAsync(folder, LifetimeToken, route, requireRecovery: recovery);
                var verified = await Task.Run(() => DgVoodooService.VerifiedLegacy(folder));
                if (installing ? verified?.Install.Route != route : verified != null)
                    return ControlErrors.Failed("Failed to verify the graphics converter after the operation.");
            }
            RefreshAfterTune(card);
            return await StatusAsync(true);
        }

        try
        {
            return options.Action is "status" or "preview" ? await RunAsync()
                : await RunGatedControlChangeAsync($"game-graphics {options.Action} {options.Route} {game}", RunAsync);
        }
        catch (OperationCanceledException) when (IsShuttingDown) { return ControlErrors.Closing(); }
        catch (InvalidOperationException ex) { return ControlErrors.Refused(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or HttpRequestException or OperationCanceledException or BadImageFormatException)
        {
            return ControlErrors.Failed(ex.Message, "Check game graphics status before retrying.");
        }
    }
}
