// MainWindow.Control.Library.cs -- control pipe commands that change the game list or what RHI knows about a game:
// refresh, game-remove, game-uninstall, game-set-folder, game-reset-folder, game-overrides. Plus the gate and game lookup that the
// other MainWindow.Control.*.cs partials share.

using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    internal static bool IsSettingsGameCommand(string command) => command is
        "refresh" or "game-remove" or "game-uninstall" or "game-set-folder" or "game-reset-folder" or "game-overrides" or "game-size" or "game-times" or "game-notes" or "game-info" or
        "recommended-list" or "recommended-install" or "recommended-update" or "recommended-uninstall" or
        "game-graphics" or "custom-dll-list" or "custom-dll-install" or "custom-dll-uninstall" or "component-config" or
        "reshade-settings" or "reshade-write-all" or "optiscaler-settings" or "addons" or
        "tune-list" or "tune-options" or "tune-preset" or "tune" or "untune" or
        "display-mode-edit" or "display-mode-custom" or "display-mode-options" or "display-layout" or "monitors" or
        "anti-deadzone" or
        "gyro4all" or "shaders-remove" or "app-update" or "cache-clear" or "zerohook" or "ultraplus-manager" or "starlit-observatory" or "capture";

    private Task<ControlReply> RunSettingsGameControlRequestAsync(string command, ControlRequest request) => command switch
    {
        "refresh" => RunRefreshForControlAsync(request),
        "game-remove" => RunGameRemoveForControlAsync(request),
        "game-uninstall" => RunGameUninstallForControlAsync(request),
        "game-set-folder" => RunGameSetFolderForControlAsync(request),
        "game-reset-folder" => RunGameResetFolderForControlAsync(request),
        "game-overrides" => RunGameOverridesForControlAsync(request),
        "game-graphics" => RunGameGraphicsForControlAsync(request),
        "game-size" => RunGameSizeForControlAsync(request),
        "game-times" => RunGameTimesForControlAsync(request),
        "game-notes" => RunGameNotesForControlAsync(request),
        "game-info" => RunGameInfoForControlAsync(request),
        "recommended-list" or "recommended-install" or "recommended-update" or "recommended-uninstall"
            => RecommendedForControlAsync(request, command["recommended-".Length..]),
        "custom-dll-list" => RunCustomDllListForControlAsync(request),
        "custom-dll-install" => RunCustomDllInstallForControlAsync(request),
        "custom-dll-uninstall" => RunCustomDllUninstallForControlAsync(request),
        "component-config" => RunComponentConfigForControlAsync(request),
        "reshade-settings" => RunReShadeSettingsForControlAsync(request),
        "reshade-write-all" => RunReShadeWriteAllForControlAsync(),
        "optiscaler-settings" => RunOptiScalerSettingsForControlAsync(request),
        "addons" => RunAddonsForControlAsync(request),
        "tune-list" => Task.FromResult(BuildTuneListReply()),
        "tune-options" => Task.FromResult(BuildTuneOptionsReply()),
        "tune-preset" => RunTunePresetForControlAsync(request),
        "tune" => RunTuneForControlAsync(request),
        "untune" => RunUntuneForControlAsync(request),
        "display-mode-edit" => RunDisplayModeEditForControlAsync(request),
        "display-mode-custom" => RunDisplayModeCustomForControlAsync(request),
        "display-mode-options" => Task.FromResult(BuildDisplayModeOptionsReply()),
        "display-layout" => RunDisplayLayoutForControlAsync(request),
        "monitors" => RunMonitorsForControlAsync(request),
        "anti-deadzone" => RunAntiDeadzoneAsync(request),
        "gyro4all" => RunGyro4AllForControlAsync(request),
        "shaders-remove" => RunShadersRemoveForControlAsync(request),
        "app-update" => RunAppUpdateForControlAsync(request),
        "cache-clear" => RunCacheClearForControlAsync(request),
        "zerohook" => RunZeroHookForControlAsync(request),
        "ultraplus-manager" => RunUltraPlusManagerForControlAsync(request),
        "starlit-observatory" => RunStarlitObservatoryForControlAsync(request),
        "capture" => RunCaptureForControlAsync(request),
        _ => Task.FromResult(ControlErrors.UnknownCommand(request.Command)),
    };

    // ── Shared ────────────────────────────────────────────────────────────────

    /// <summary>Runs a change while holding the one-change-at-a-time gate.</summary>
    private async Task<ControlReply> RunGatedControlChangeAsync(string what, Func<Task<ControlReply>> change)
    {
        if (!_controlGate.Wait(0)) return ControlErrors.Busy(_controlBusyWith);
        _controlBusyWith = what;
        try
        {
            CrashReporter.Log($"[MainWindow.Control] {what}");
            return await change();
        }
        finally { _controlBusyWith = null; _controlGate.Release(); }
    }

    /// <summary>The game a request names, checked for use: its folder is there and nothing else is changing it.</summary>
    private async Task<(GameCardViewModel Card, ControlReply? Error)> FindControlGameAsync(ControlRequest request, bool needsFolder = true)
    {
        if (ControlCommands.FindGame(ViewModel.AllCards, request, out var card) is { } notFound) return (null!, notFound);
        if (needsFolder && !await Task.Run(() => ControlCommands.FolderExists(card.InstallPath)))
            return (card, ControlErrors.FolderMissing(card.GameName, card.InstallPath));
        return (card, null);
    }

    private ControlReply? ControlGameBusy(GameCardViewModel card)
        => _tuneBusyGames.Contains(MainViewModel.DisplayModeKey(card)) || card.AntiDeadzoneBusy || card.IsInstalling || card.RsIsInstalling
            ? ControlErrors.GameBusy(card.GameName) : null;

    private static ControlReply VacConfirmation(GameCardViewModel card) => ControlErrors.NeedsConfirmation(
        "vac_protected",
        $"{card.GameName} uses Valve Anti-Cheat (VAC). Installing mods, ReShade, or DLLs into a VAC-protected game can result in a permanent VAC ban.",
        "Pass force: true (or --force) only if you play offline or know it is safe.");

    /// <summary>The components in the game, by reply name (as `list` shows them, custom DLLs added).</summary>
    private async Task<List<string>> InstalledForControlAsync(GameCardViewModel card)
    {
        var names = ControlCommands.StatusComponents.Where(id => IsComponentInstalled(card, id)).Select(ControlTargets.NameOf).ToList();
        names.AddRange(await Task.Run(() => InstalledExtrasAndNr(card).Select(ControlTargets.NameOf)
            .Concat(ViewModel.CustomDlls.GetRecords(card.GameName, card.Source ?? "").Select(r => $"custom-dll {r.Source}")).ToList()));
        return names.Distinct().ToList();
    }

    private static JsonArray JsonNames(IEnumerable<string> names) => new(names.Select(n => (JsonNode)n).ToArray());

    // ── Refresh ───────────────────────────────────────────────────────────────

    /// <summary>The Refresh button; with "full", Full Refresh (every cache dropped, so every game is scanned again), or one game's.</summary>
    private Task<ControlReply> RunRefreshForControlAsync(ControlRequest request)
    {
        bool full = ControlCommands.OptFlag(request.Options, "full");
        GameCardViewModel? rescan = null;
        if (!string.IsNullOrWhiteSpace(request.Game))
        {
            if (ControlCommands.FindGame(ViewModel.AllCards, request, out rescan) is { } notFound) return Task.FromResult(notFound);
            if (full) return RunFullGameRefreshForControlAsync(rescan!);
        }
        return RunGatedControlChangeAsync(full ? "refresh --full" : rescan == null ? "refresh" : $"refresh {rescan.GameName}", async () =>
        {
            static string Name(GameCardViewModel c) => $"{c.GameName} ({c.Source})";
            var before = ViewModel.AllCards.Select(Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var selected = GameList.SelectedItem as GameCardViewModel;
            SaveSpotlightShelfScroll();
            if (full) await ViewModel.FullRefreshAsync(null); // without the button's progress dialog
            else await ViewModel.RefreshAsync(rescan);
            RestoreScrollAndSelection(selected);
            await FlushDispatcherAsync();
            var after = ViewModel.AllCards.Select(Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return ControlReply.Success(new JsonObject
            {
                ["refreshed"] = true,
                ["full"] = full,
                ["games"] = ViewModel.AllCards.Count,
                ["added"] = JsonNames(after.Except(before, StringComparer.OrdinalIgnoreCase)),
                ["removed"] = JsonNames(before.Except(after, StringComparer.OrdinalIgnoreCase)),
            });
        });
    }

    /// <summary>Shift + click on Refresh, without its question: one game's caches dropped, its install records checked.</summary>
    private async Task<ControlReply> RunFullGameRefreshForControlAsync(GameCardViewModel card)
    {
        if (ControlGameBusy(card) is { } busy) return busy;
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
        return await RunGatedControlChangeAsync($"refresh {card.GameName} --full", async () =>
        {
            var before = await InstalledForControlAsync(card);
            var (fresh, problem, _, _) = await FullRefreshGameWithSelectionAsync(card);
            if (fresh == null) return ControlErrors.Failed(problem ?? $"{card.GameName} couldn't be refreshed.", "RHI's log shows why.");
            var after = await InstalledForControlAsync(fresh);
            return ControlReply.Success(new JsonObject
            {
                ["refreshed"] = true,
                ["full"] = true,
                ["game"] = fresh.GameName,
                ["store"] = fresh.Source,
                ["installPath"] = fresh.InstallPath,
                ["installed"] = JsonNames(after),
                ["noLongerInstalled"] = JsonNames(before.Except(after)),
                ["found"] = JsonNames(after.Except(before)),
            });
        });
    }

    // ── Remove a game ─────────────────────────────────────────────────────────

    private async Task<ControlReply> RunGameRemoveForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false); // a game whose folder is gone can still be removed
        if (error != null) return error;
        if (ControlGameBusy(card) is { } busy) return busy;
        bool uninstall = ControlCommands.OptFlag(request.Options, "uninstall-components");
        bool force = ControlCommands.OptFlag(request.Options, "force");
        if (uninstall && card.IsRunning) return ControlErrors.GameRunning(card.GameName);

        return await RunGatedControlChangeAsync($"game-remove {card.GameName}", async () =>
        {
            if (uninstall && !string.IsNullOrWhiteSpace(card.InstallPath)
                && await Task.Run(() => NrNexusBridgeInstall.HasLayout(card.InstallPath))) return BridgeInUse();
            var installed = await InstalledForControlAsync(card);
            if (installed.Count > 0 && !uninstall && !force)
                return ControlErrors.NeedsConfirmation("components_installed",
                    $"{card.GameName} has components installed: {string.Join(", ", installed)}. Removing the game leaves them in its folder, and RHI stops updating them.",
                    "Pass uninstall-components (--uninstall-components) to uninstall them first, or force: true (--force) to leave them in the folder.");

            if (uninstall && installed.Count > 0)
            {
                await UninstallAllForRemovalAsync(card);
                await FlushDispatcherAsync();
                // What the dialog's tick covers; anything of it still here means a file was locked
                var kept = ControlCommands.StatusComponents.Where(id => IsComponentInstalled(card, id)).Select(ControlTargets.NameOf).ToList();
                if (kept.Count > 0)
                {
                    RefreshAfterTune(card);
                    return ControlErrors.Failed($"{string.Join(", ", kept)} couldn't be uninstalled, so {card.GameName} wasn't removed.",
                        "The game may be running. Uninstall them one at a time, or pass force without uninstall-components to leave them.");
                }
            }
            var left = await InstalledForControlAsync(card);
            bool manual = card.IsManuallyAdded;
            RemoveCardFromRhi(card);
            if (ViewModel.AllCards.Contains(card)) return ControlErrors.Failed($"{card.GameName} wasn't removed.", "RHI's log shows why.");
            return ControlReply.Success(new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["removed"] = true,
                ["uninstalled"] = JsonNames(installed.Except(left)),
                ["leftInFolder"] = JsonNames(left),
                ["undo"] = manual ? "Add the game again (game add)." : "Settings › Tools & Maintenance › Removed games.",
            });
        });
    }

    // ── Uninstall a game ──────────────────────────────────────────────────────

    /// <summary>Game menu › Uninstall game…: replies once the store's uninstall has started; RHI cleans up when the game is gone.</summary>
    private async Task<ControlReply> RunGameUninstallForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false);
        if (error != null) return error;
        if (ControlGameBusy(card) is { } busy) return busy;
        if (_gameUninstalls.ContainsKey(MainViewModel.DisplayModeKey(card)))
            return ControlErrors.Refused($"RHI is already waiting for {card.GameName} to be uninstalled.");
        if (await UninstallGameBlockAsync(card) is { } blocked) return ControlErrors.Refused(blocked);

        return await RunGatedControlChangeAsync($"game-uninstall {card.GameName}", async () =>
        {
            var root = ViewModel.StoreFolderOf(card);
            var plan = await Task.Run(() => GameUninstalls.FindPlan(card.DetectedGame, card.Source ?? "", card.GameName, root));
            if (plan == null)
                return ControlErrors.Refused($"RHI couldn't find an uninstaller for {card.GameName}, so nothing was changed.",
                    "Uninstall it where it was installed from; 'game remove' takes it off RHI's list.");
            bool keepFolder = ControlCommands.OptFlag(request.Options, "keep-folder");
            // Steam: RHI does it all, unless the folder has to stay or Steam should ask the user
            bool direct = !keepFolder && !ControlCommands.OptFlag(request.Options, "ask-in-steam") && await CanUninstallDirectlyAsync(card, plan, root);
            bool asksUser = !direct && !plan.Quiet && plan.Kind != GameUninstallKind.Package;
            if (!ControlCommands.OptFlag(request.Options, "force"))
                return ControlErrors.NeedsConfirmation("uninstalls_game",
                    direct ? $"RHI uninstalls {card.GameName} without another question: its components go, and the whole folder '{root}' (with any mods, screenshots and saves in it) goes to the Recycle Bin. If Steam is open, it closes and opens again."
                    : (plan.Kind == GameUninstallKind.Package
                        ? $"Windows uninstalls {card.GameName} straight away, without asking again; saves that aren't in the cloud are deleted with it."
                        : asksUser ? $"This starts the uninstall of {card.GameName} ({card.Source}); its store or uninstaller asks the user to confirm."
                        : $"This runs the uninstaller of {card.GameName} ({card.Source}), without another question.")
                    + $" Once it's gone, RHI uninstalls its components{(keepFolder ? "" : $" and moves what's left in '{root}' (mods, screenshots, saves) to the Recycle Bin")}.",
                    "Only with the user's OK: pass force: true (or --force) to go ahead; keep-folder (--keep-folder) leaves what's left in the folder; ask-in-steam (--ask-in-steam) lets Steam uninstall a Steam game and ask the user.");

            StartGameUninstall(card, plan, root, deleteFolder: !keepFolder, direct);
            return ControlReply.Success(new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["started"] = true,
                ["confirmIn"] = !asksUser ? null : plan.Kind == GameUninstallKind.StoreLink ? card.Source : "the game's uninstaller",
                ["folder"] = root,
                ["deleteFolder"] = !keepFolder,
                ["note"] = "RHI cleans up once the game is gone, and must stay open until then. The game is off the list when it's done.",
            });
        });
    }

    /// <summary>The size of the whole game folder, measured now (read only).</summary>
    private async Task<ControlReply> RunGameSizeForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false);
        if (error != null) return error;
        var root = ViewModel.StoreFolderOf(card);
        if (await Task.Run(() => GameFolderSize.Measure(root, LifetimeToken)) is not { } bytes)
            return ControlErrors.Refused($"The folder '{root}' doesn't exist or can't be read.");
        return ControlReply.Success(new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["folder"] = root,
            ["bytes"] = bytes,
            ["size"] = DataLocationMigrationService.FormatBytes(bytes),
        });
    }

    /// <summary>How long the game takes to beat (IGDB), and how long it's been played (read only).</summary>
    private async Task<ControlReply> RunGameTimesForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false);
        if (error != null) return error;
        int? appId = DetailPanelBuilder.ResolveCommunityAppId(card, ViewModel.Manifest);
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        var http = App.Services.GetRequiredService<HttpClient>();
        var name = card.GameName;
        var (data, played) = await Task.Run(async () =>
            (await TimeToBeatService.GetAsync(http, LifetimeToken), DetailLayoutHost.PlayedMinutes(appId, key)));
        return data == null
            ? ControlErrors.Refused("The list of times couldn't be downloaded. Try again later.")
            : ControlReply.Success(ControlCommands.TimeToBeatJson(name, card.Source, data.Find(name, appId), played));
    }

    // ── Install folder ────────────────────────────────────────────────────────

    private async Task<ControlReply> RunGameSetFolderForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false);
        if (error != null) return error;
        var raw = request.Value?.Trim();
        if (string.IsNullOrEmpty(raw)) return ControlErrors.Usage("Missing the game's new folder or executable path.");

        string folder;
        try
        {
            if (!Path.IsPathFullyQualified(raw)) return ControlErrors.Usage($"'{raw}' isn't a full path.");
            var full = Path.GetFullPath(raw);
            folder = await Task.Run(() => File.Exists(full) ? Path.GetDirectoryName(full) ?? full : full);
            folder = Path.TrimEndingDirectorySeparator(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ControlErrors.Usage($"Invalid path '{raw}': {ex.Message}");
        }
        if (!await Task.Run(() => Directory.Exists(folder))) return ControlErrors.Refused($"The folder '{folder}' doesn't exist.");

        return await ChangeFolderForControlAsync(card, folder, request.Options, $"game-set-folder {card.GameName}", () =>
        {
            // As Game settings › Install folder › Change: the detected folder is what Reset goes back to
            var detectedRoot = card.DetectedGame?.InstallPath ?? card.InstallPath;
            card.InstallPath = folder;
            if (card.DetectedGame != null) card.DetectedGame.InstallPath = folder;
            ViewModel.SetFolderOverride(card.GameName, folder, card.Source, detectedRoot);
        });
    }

    private async Task<ControlReply> RunGameResetFolderForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request, needsFolder: false);
        if (error != null) return error;
        if (card.IsManuallyAdded)
            return ControlErrors.Refused($"{card.GameName} was added by hand, so there's no detected folder to go back to.", "Use game set-folder, or game remove.");

        var key = Models.GameKey.FromCard(card.GameName, card.Source).ToKey();
        var root = _gameNameService.FolderOverrides.TryGetValue(key, out var stored) && stored.IndexOf('|') is var bar and >= 0
            ? stored[(bar + 1)..] : "";
        if (root.Length == 0)
            return ControlReply.Success(FolderResult(card, changed: false, modsMoved: false));
        var folder = await Task.Run(() =>
        {
            if (!Directory.Exists(root)) return null;
            var resolved = ViewModel.ResolveDetectedInstallPath(card.GameName, root);
            return !string.IsNullOrEmpty(resolved) && Directory.Exists(resolved) ? resolved : root;
        });
        if (folder == null) return ControlErrors.Refused($"The detected folder '{root}' doesn't exist any more.");

        return await ChangeFolderForControlAsync(card, folder, request.Options, $"game-reset-folder {card.GameName}", () =>
        {
            ViewModel.ResetFolderOverride(card);
            card.InstallPath = folder;
            card.NotifyAll();
        });
    }

    private static JsonObject FolderResult(GameCardViewModel card, bool changed, bool modsMoved, string? note = null)
    {
        var result = new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["installPath"] = card.InstallPath,
            ["changed"] = changed,
            ["modsMoved"] = modsMoved,
        };
        if (note != null) result["note"] = note;
        return result;
    }

    /// <summary>
    /// Changes a game's folder and, when asked, moves RHI's installs there as the folder dialog does. Installs that
    /// would be left behind need a confirmation; everything is checked before the folder changes.
    /// </summary>
    private async Task<ControlReply> ChangeFolderForControlAsync(GameCardViewModel card, string folder,
        IReadOnlyDictionary<string, string>? options, string what, Action apply)
    {
        bool move = ControlCommands.OptFlag(options, "move-mods");
        bool force = ControlCommands.OptFlag(options, "force");
        if (ControlGameBusy(card) is { } busy) return busy;
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);

        return await RunGatedControlChangeAsync(what, async () =>
        {
            var old = card.InstallPath;
            bool same = !string.IsNullOrEmpty(old) && InstallFolderMover.SamePath(old, folder);
            if (move && !same && !string.IsNullOrEmpty(old)
                && await Task.Run(() => NrNexusBridgeInstall.HasLayout(old) || NrNexusBridgeInstall.HasLayout(folder)
                    || DgVoodooService.HasLegacyInstall(old) || DgVoodooService.HasLegacyInstall(folder)
                    || DxvkService.RecordOwnsD3d8(card.DxvkRecord)))
                return ControlErrors.Refused("Remove the managed converter and NR Nexus Bridge before moving mods between game folders.");
            bool hasInstalls = !same && !string.IsNullOrEmpty(old)
                && await Task.Run(() => Directory.Exists(old) && ViewModel.HasInstallsToMove(card, old, folder));
            if (hasInstalls && move && InstallFolderMover.IsWindowsApps(folder))
                return ControlErrors.Refused("The new folder is a Game Pass / Microsoft Store (WindowsApps) folder, which RHI can't write to, so the mods can't be moved there.");
            if (hasInstalls && !move && !force)
                return ControlErrors.NeedsConfirmation("mods_in_old_folder",
                    $"{card.GameName} has mods installed by RHI in '{old}'.",
                    "Pass move-mods (--move-mods) to move them with their settings to the new folder, or force: true (--force) to leave them.");

            apply();
            if (hasInstalls && move)
            {
                var outcome = await Task.Run(() => ViewModel.MigrateCardInstalls(card, old!, folder));
                if (!outcome.Success && !outcome.NothingToMove)
                {
                    RefreshShownGameAfterFolderChange(card);
                    return ControlErrors.Failed($"{card.GameName} now uses '{folder}', but its mods weren't moved: {outcome.Reason ?? "unknown error"}",
                        $"They're still in '{old}'.");
                }
                if (outcome.Success) ViewModel.ApplyFolderMigrationToCard(card, old!, folder);
            }
            await FlushDispatcherAsync();
            RefreshAfterTune(card);
            return ControlReply.Success(FolderResult(card, changed: !same, modsMoved: hasInstalls && move,
                same ? null : "Run refresh for this game to scan the new folder's engine, graphics API and DLSS files."));
        });
    }

    // ── Executable, graphics API and bitness overrides ────────────────────────

    private async Task<ControlReply> RunGameOverridesForControlAsync(ControlRequest request)
    {
        var exeOpt = ControlCommands.OptValue(request.Options, "exe");
        var apiOpt = ControlCommands.OptValue(request.Options, "api");
        var bitOpt = ControlCommands.OptValue(request.Options, "bitness");
        var excludeOpt = ControlCommands.OptValue(request.Options, "exclude-updates");
        var includeOpt = ControlCommands.OptValue(request.Options, "include-updates");
        var gammaOpt = ControlCommands.OptValue(request.Options, "gamma-override");
        var gamma = gammaOpt == null ? null : ControlCommands.ParseGammaOverride(gammaOpt);
        if (gammaOpt != null && gamma == null) return ControlErrors.Usage("Use auto, always or never for gamma-override.");
        bool changing = gamma != null || exeOpt != null || apiOpt != null || bitOpt != null || excludeOpt != null || includeOpt != null;
        var (card, error) = await FindControlGameAsync(request, needsFolder: apiOpt != null || bitOpt != null);
        if (error != null) return error;
        if (!changing) return ControlReply.Success(OverridesResult(card, changed: false));

        // Check everything first, so a bad value changes nothing
        string? exe = null;
        if (exeOpt != null)
        {
            exe = ControlCommands.IsDefaultWord(exeOpt) ? "" : exeOpt;
            if (exe.Length > 0 && (!Path.IsPathFullyQualified(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                return ControlErrors.Usage($"'{exe}' isn't the full path of an .exe file.", "Use 'auto' to go back to the detected executable.");
            if (exe.Length > 0 && !await Task.Run(() => File.Exists(exe)))
                return ControlErrors.Refused($"'{exe}' doesn't exist.");
        }
        if (!ControlCommands.TryParseUpdateComponents(excludeOpt, out var exclude, out var unknown)
            | !ControlCommands.TryParseUpdateComponents(includeOpt, out var include, out var unknownInclude))
            return ControlErrors.Usage($"Unknown component '{unknown ?? unknownInclude}'.", "Use: " + string.Join(", ", ControlCommands.UpdateAllComponents) + ".");
        if (exclude.Intersect(include).FirstOrDefault() is { } both)
            return ControlErrors.Usage($"'{both}' is in both exclude-updates and include-updates.");
        string? api = null, bitness = null;
        if (apiOpt != null && (api = ControlCommands.ParseApi(apiOpt, DetailPanelBuilder.ApiItems)) == null)
            return ControlErrors.Usage($"Unknown graphics API '{apiOpt}'.", "Use one of: " + string.Join(", ", DetailPanelBuilder.ApiItems) + ".");
        if (bitOpt != null && (bitness = ControlCommands.ParseBitness(bitOpt)) == null)
            return ControlErrors.Usage($"Unknown bitness '{bitOpt}'.", "Use 32, 64 or auto.");

        if (ControlGameBusy(card) is { } busy) return busy;
        return await RunGatedControlChangeAsync($"game-overrides {card.GameName}", async () =>
        {
            var change = await DetailPanelBuilder.CheckGraphicsOverridesAsync(card.InstallPath,
                api, api == null ? null : _detailPanelBuilder.GetApiDisplay(card),
                bitness, bitness == null ? null : _detailPanelBuilder.GetBitnessDisplay(card));
            if (change.Blocked) return BridgeInUse();
            (api, bitness) = (change.Api, change.Bitness);
            if (exe != null && await ViewModel.LaunchExeOverrideErrorAsync(card, exe) is { } conflict)
                return ControlErrors.Refused(conflict);
            var components = ControlCommands.StatusComponents.Where(id => IsComponentInstalled(card, id)).Select(ControlTargets.NameOf).ToList();
            // A bitness change uninstalls every component; moving between DirectX and Vulkan uninstalls ReShade.
            // "Auto" is worked out while it's applied, so it counts as a possible change.
            bool bitnessRemoves = bitness != null && components.Count > 0 && !card.RequiresVulkanInstall
                                  && (bitness == "Auto" || (bitness == "32-bit") != card.Is32Bit);
            bool apiRemoves = api != null && (card.IsRsInstalled || card.VulkanRsIniExists)
                              && (api == "Auto" || (api == "Vulkan") != card.RequiresVulkanInstall);
            if (bitnessRemoves || apiRemoves)
            {
                if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
                if (!ControlCommands.OptFlag(request.Options, "force"))
                    return ControlErrors.NeedsConfirmation("components_removed", bitnessRemoves
                        ? $"Changing {card.GameName}'s bitness can uninstall its components ({string.Join(", ", components)}); install them again afterwards."
                        : $"Changing {card.GameName}'s graphics API can uninstall its ReShade; install it again afterwards.");
            }

            bool changed = false;
            if (exe != null && !MainViewModel.SameLaunchExe(exe, ViewModel.GetLaunchExeOverride(card.GameName)))
            {
                ViewModel.SetLaunchExeOverride(card.GameName, exe);
                changed = true;
            }
            foreach (var (component, isExcluded, toggle) in UpdateAllSwitches(card))
            {
                if (!(isExcluded() ? include : exclude).Contains(component)) continue;
                toggle();
                changed = true;
            }
            if (bitness != null)
            {
                _detailPanelBuilder.ApplyBitnessOverride(card, card.GameName, bitness, rebuildNow: false, out var bitnessError);
                if (bitnessError != null)
                    return ControlErrors.Failed($"OptiScaler couldn't be removed from {card.GameName} (its files are in use), so the bitness wasn't changed."
                                                + (changed ? " The launch exe and update settings were saved." : ""));
                changed = true;
            }
            if (gamma != null && gamma != ViewModel.GetGammaOverride(card.GameName, card.Source ?? ""))
            {
                ViewModel.SetGammaOverride(card.GameName, gamma, card.Source ?? "");
                changed = true;
            }
            if (api != null) { await _detailPanelBuilder.ApplyApiOverrideAsync(card, card.GameName, api, rebuildNow: false); changed = true; }
            if (changed)
            {
                await FlushDispatcherAsync();
                RefreshAfterTune(card);
                card = CurrentControlCard(card);
            }
            var removed = components.Except(ControlCommands.StatusComponents.Where(id => IsComponentInstalled(card, id)).Select(ControlTargets.NameOf)).ToList();
            return ControlReply.Success(OverridesResult(card, changed, removed));
        });
    }

    /// <summary>Each component's Update All switch for this game, as in its ⚙ (<see cref="ControlCommands.UpdateAllComponents"/>).</summary>
    private (string Component, Func<bool> IsExcluded, Action Toggle)[] UpdateAllSwitches(GameCardViewModel card)
    {
        var vm = ViewModel;
        var name = card.GameName;
        var store = card.Source ?? "";
        return
        [
            ("reshade", () => vm.IsUpdateAllExcludedReShade(name, store), () => vm.ToggleUpdateAllExclusionReShade(name, store)),
            ("renodx", () => vm.IsUpdateAllExcludedRenoDx(name, store), () => vm.ToggleUpdateAllExclusionRenoDx(name, store)),
            ("relimiter", () => vm.IsUpdateAllExcludedUl(name, store), () => vm.ToggleUpdateAllExclusionUl(name, store)),
            ("display-commander", () => vm.IsUpdateAllExcludedDc(name, store), () => vm.ToggleUpdateAllExclusionDc(name, store)),
            ("optiscaler", () => vm.IsUpdateAllExcludedOs(name, store), () => vm.ToggleUpdateAllExclusionOs(name, store)),
            ("re-framework", () => vm.IsUpdateAllExcludedRef(name, store), () => vm.ToggleUpdateAllExclusionRef(name, store)),
            ("dxvk", () => vm.IsUpdateAllExcludedDxvk(name, store), () => vm.ToggleUpdateAllExclusionDxvk(name, store)),
            ("luma", () => vm.IsUpdateAllExcludedLuma(name, store), () => vm.ToggleUpdateAllExclusionLuma(name, store)),
        ];
    }

    private JsonObject OverridesResult(GameCardViewModel card, bool changed, IReadOnlyList<string>? removed = null)
    {
        var exe = ViewModel.GetLaunchExeOverride(card.GameName);
        var result = new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["changed"] = changed,
            ["exe"] = exe.Length == 0 ? "auto" : exe,
            ["api"] = _detailPanelBuilder.GetApiDisplay(card),
            ["effectiveApi"] = card.GraphicsApi.ToString(),
            ["bitness"] = _detailPanelBuilder.GetBitnessDisplay(card),
            ["effectiveBitness"] = card.Is32Bit ? 32 : 64,
            ["gammaOverride"] = ViewModel.GetGammaOverride(card.GameName, card.Source ?? ""),
            ["excludedFromUpdateAll"] = JsonNames(UpdateAllSwitches(card).Where(s => s.IsExcluded()).Select(s => s.Component).ToList()),
        };
        if (removed is { Count: > 0 }) result["uninstalled"] = JsonNames(removed);
        return result;
    }
}
