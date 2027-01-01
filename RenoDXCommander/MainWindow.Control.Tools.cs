// MainWindow.Control.Tools.cs -- control pipe commands for Gyro4All, removing a game's shaders, RHI's own updates,
// clearing caches, and the ZeroHook / Ultra+ Manager top bar items. Same methods as their buttons; what a button would
// ask comes back as needs_confirmation.

using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // ── Gyro4All ──────────────────────────────────────────────────────────────

    private async Task<ControlReply> RunGyro4AllForControlAsync(ControlRequest request)
    {
        var action = (request.Value ?? "status").Trim().ToLowerInvariant();
        if (action is not ("status" or "install" or "adopt" or "uninstall" or "fix-runtimes"))
            return ControlErrors.Usage($"Unknown Gyro4All action '{action}'.", "Use status, install, adopt, uninstall or fix-runtimes.");
        bool force = ControlCommands.OptFlag(request.Options, "force");
        string? dll = null;
        if (ControlCommands.OptValue(request.Options, "dll-name") is { } raw)
        {
            dll = ControlTargets.Normalize(raw) == "asi" ? Gyro4AllService.AsiName
                : ControlCommands.MatchName(Gyro4AllService.InstallNames, raw) ?? ControlCommands.MatchName(Gyro4AllService.InstallNames, raw + ".dll");
            if (dll == null) return ControlErrors.Usage($"Gyro4All can't load as '{raw}'.", "Use " + string.Join(", ", Gyro4AllService.InstallNames) + ".");
            if (action != "install") return ControlErrors.Usage("dll-name goes with install (it also moves an installed copy to the new name).");
        }
        var (card, error) = await FindControlGameAsync(request, needsFolder: action != "status");
        if (error != null) return error;
        if (action == "status") return ControlReply.Success(await Gyro4AllResultAsync(card, false));

        if (card.Gyro4AllIsInstalling || ControlGameBusy(card) != null) return ControlErrors.GameBusy(card.GameName);
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);

        return await RunGatedControlChangeAsync($"gyro4all {action} {card.GameName}", async () =>
        {
            var disk = await ViewModel.ReadGyro4AllDiskStateAsync(card);
            var record = card.Gyro4AllRecord;
            string? problem;
            switch (action)
            {
                case "adopt":
                    if (record != null) return ControlReply.Success(await Gyro4AllResultAsync(card, false));
                    if (disk.Manual == null) return ControlErrors.Refused($"There's no Gyro4All installed by hand in {card.GameName}'s folder.", "Use install.");
                    problem = await ViewModel.AdoptGyro4AllAsync(card);
                    break;
                case "uninstall":
                    if (record == null)
                        return disk.Manual == null
                            ? ControlReply.Success(await Gyro4AllResultAsync(card, false))
                            : ControlErrors.Refused($"The Gyro4All in {card.GameName} was installed by hand, so RHI doesn't remove it.", "Adopt it first, then uninstall.");
                    problem = await ViewModel.UninstallGyro4AllAsync(card);
                    break;
                case "fix-runtimes":
                    if (record == null) return ControlErrors.Refused($"Gyro4All isn't installed in {card.GameName}.");
                    if (disk.Runtimes is not { Old.Count: > 0 } runtimes) return ControlReply.Success(await Gyro4AllResultAsync(card, false));
                    if (!runtimes.SystemOk)
                        return ControlErrors.Refused("Windows' own Visual C++ runtime is missing or too old too, so the game's copies can't be renamed yet.",
                            $"Install the latest Visual C++ Redistributable first: https://aka.ms/vs/17/release/vc_redist.{(card.Is32Bit ? "x86" : "x64")}.exe");
                    problem = await ViewModel.RenameGyro4AllRuntimesAsync(card);
                    break;
                default:
                    if (record == null && disk.Manual is { } manual)
                        return ControlErrors.Refused($"{card.GameName} already has Gyro4All {manual.Version}, installed by hand as {manual.DllName}.",
                            "Use adopt: RHI then updates and uninstalls that copy.");
                    if (record != null && dll != null && !record.DllName.Equals(dll, StringComparison.OrdinalIgnoreCase))
                    {
                        problem = await ViewModel.SwitchGyro4AllNameAsync(card, dll);
                        break;
                    }
                    if (record != null && !card.Gyro4AllUpdateAvailable && !force) return ControlReply.Success(await Gyro4AllResultAsync(card, false));
                    if (record == null && !force && ViewModel.Gyro4AllBlockReason(card) == null && NeedsVacConfirmation(card)) return VacConfirmation(card);
                    problem = await ViewModel.InstallGyro4AllAsync(card, record?.DllName ?? dll ?? Gyro4AllService.DefaultDllName);
                    break;
            }
            // Same as the row after each action
            if (ReferenceEquals(ViewModel.SelectedGame, card)) DetailPanelBuilder.UpdateGyro4AllBadge(this, card);
            _detailPanelBuilder.Layout.RefreshHeader();
            ViewModel.NotifyUpdateButtonChanged();
            return problem != null ? ControlErrors.Failed(problem) : ControlReply.Success(await Gyro4AllResultAsync(card, true));
        });
    }

    private async Task<JsonObject> Gyro4AllResultAsync(GameCardViewModel card, bool changed)
    {
        var disk = await ViewModel.ReadGyro4AllDiskStateAsync(card);
        var games = await ViewModel.Gyro4AllSvc.GetGamesListAsync();
        var listed = Gyro4AllService.FindGame(games, card.GameName);
        var record = card.Gyro4AllRecord;
        var blocked = ViewModel.Gyro4AllBlockReason(card);
        var result = new JsonObject
        {
            ["game"] = card.GameName,
            ["store"] = card.Source,
            ["changed"] = changed,
            ["installed"] = record != null,
            ["version"] = record?.InstalledVersion,
            ["dllName"] = record?.DllName,
            ["updateAvailable"] = record != null && card.Gyro4AllUpdateAvailable,
            ["latestVersion"] = card.Gyro4AllLatestVersion,
            ["dllNames"] = JsonNames(Gyro4AllService.InstallNames),
            ["hasAsiLoader"] = disk.HasAsiLoader,
        };
        if (blocked != null) result["blocked"] = blocked;
        if (disk.Manual is { } manual) result["installedByHand"] = new JsonObject { ["dllName"] = manual.DllName, ["version"] = manual.Version };
        if (record != null) result["lastRan"] = disk.Log?.LastWriteLocal?.ToString("yyyy-MM-dd HH:mm");
        if (disk.Runtimes is { Old.Count: > 0 } rt)
            result["oldRuntimes"] = new JsonObject
            {
                ["files"] = JsonNames(rt.Old.Select(o => $"{o.Name} {o.Version}")),
                ["canFix"] = rt.SystemOk,
                ["note"] = "Gyro4All turns gyro off with these old Visual C++ files. fix-runtimes renames them so the game uses Windows' copies.",
            };
        if (listed != null)
            result["compatibilityList"] = new JsonObject { ["status"] = listed.Status, ["engine"] = listed.Engine, ["notes"] = listed.Notes };
        return result;
    }

    // ── Remove a game's shaders ───────────────────────────────────────────────

    /// <summary>
    /// Takes RHI's shader packs out of a game and sets its Shaders to Off, so the next sync doesn't bring them back.
    /// Also works without ReShade installed, where the Shaders setting alone deploys and removes nothing.
    /// </summary>
    private async Task<ControlReply> RunShadersRemoveForControlAsync(ControlRequest request)
    {
        var (card, error) = await FindControlGameAsync(request);
        if (error != null) return error;
        if (ControlGameBusy(card) is { } busy) return busy;
        if (card.IsRunning) return ControlErrors.GameRunning(card.GameName);
        return await RunGatedControlChangeAsync($"shaders-remove {card.GameName}", async () =>
        {
            var path = card.InstallPath!;
            bool had = await Task.Run(() => _shaderPackService.IsManagedByRdxc(path));
            ViewModel.SetPerGameShaderMode(card.GameName, "Off", card.Source ?? "");
            await Task.Run(() => _shaderPackService.SyncGameFolder(path, null));
            bool left = await Task.Run(() => _shaderPackService.IsManagedByRdxc(path));
            await FlushDispatcherAsync();
            RefreshAfterTune(card);
            return ControlReply.Success(new JsonObject
            {
                ["game"] = card.GameName,
                ["store"] = card.Source,
                ["changed"] = had,
                ["shaders"] = "Off",
                ["folderRemoved"] = had && !left,
                ["note"] = left ? "Some shaders are still there: a component in this game needs them, or a file was locked."
                    : "Undo with reshade-settings --shaders global. A reshade-shaders folder of your own is left alone.",
            });
        });
    }

    // ── RHI's own updates ─────────────────────────────────────────────────────

    private async Task<ControlReply> RunAppUpdateForControlAsync(ControlRequest request)
    {
        var action = (request.Value ?? "check").Trim().ToLowerInvariant();
        if (action is not ("check" or "install" or "stable"))
            return ControlErrors.Usage($"Unknown update action '{action}'.", "Use check, install or stable.");
        if (action == "stable" && !AppVersionInfo.IsBeta)
            return ControlErrors.Refused($"RHI {AppVersionInfo.Display} is already a stable version.");

        return await RunGatedControlChangeAsync($"app-update {action}", async () =>
        {
            var updates = App.Services.GetRequiredService<IUpdateService>();
            var info = action == "stable" ? await updates.FetchStableReleaseAsync() : await updates.CheckForUpdateAsync(ViewModel.BetaOptIn);
            var version = info?.DisplayVersion ?? info?.RemoteVersion.ToString();
            var result = new JsonObject
            {
                ["installedVersion"] = AppVersionInfo.Display,
                ["isBeta"] = AppVersionInfo.IsBeta,
                ["getBetaUpdates"] = ViewModel.BetaOptIn,
                ["updateAvailable"] = info != null,
                ["availableVersion"] = version,
            };
            if (action == "check" || (action == "install" && info == null)) return ControlReply.Success(result);
            if (info == null) return ControlErrors.Failed("Couldn't find the stable version on GitHub.", "Try again later.");
            if (!ControlCommands.OptFlag(request.Options, "force"))
                return ControlErrors.NeedsConfirmation("app_restart", $"This downloads RHI {version}, closes RHI, installs it and opens RHI again."
                    + (action == "stable" ? " Your settings and installed mods stay." : ""));

            var download = await updates.DownloadInstallerAsync(info.DownloadUrl, null, LifetimeToken);
            if (!download.Ok)
                return ControlErrors.Failed(download.Problem switch
                {
                    InstallerProblem.NoChecksum => $"RHI {version} wasn't installed: its checksum couldn't be read from GitHub.",
                    InstallerProblem.ChecksumMismatch => $"RHI {version} wasn't installed: the downloaded file doesn't match the one on GitHub, so it was deleted.",
                    _ => $"RHI {version} wasn't downloaded.",
                }, "Try again later; RHI's log shows why.");
            _ = LaunchUpdateSoonAsync(updates, download.Path!);
            result["installing"] = version;
            result["note"] = "RHI closes now and opens again when it's done. Windows may ask for permission.";
            return ControlReply.Success(result);
        });
    }

    /// <summary>Starts the installer, which closes RHI, once the reply has had time to go out.</summary>
    private async Task LaunchUpdateSoonAsync(IUpdateService updates, string installer)
    {
        try
        {
            await Task.Delay(1000, LifetimeToken);
            if (!IsShuttingDown) updates.LaunchInstallerAndExit(installer, RequestExit);
        }
        catch (OperationCanceledException) { /* RHI is already closing */ }
        catch (Exception ex) { CrashReporter.Log($"[MainWindow.Control.AppUpdate] Installer didn't start — {ex.Message}"); }
    }

    // ── Caches ────────────────────────────────────────────────────────────────

    private async Task<ControlReply> RunCacheClearForControlAsync(ControlRequest request)
    {
        var what = ControlTargets.Normalize(request.Value ?? "");
        bool staging = what is "staging" or "stagingfiles";
        if (!staging && what is not ("nvidiashaders" or "nvidiashadercache"))
            return ControlErrors.Usage(what.Length == 0 ? "Which cache?" : $"Unknown cache '{request.Value}'.", "Use staging or nvidia-shaders.");
        if (!ControlCommands.OptFlag(request.Options, "force"))
            return staging
                ? ControlErrors.NeedsConfirmation("cache_clear", "This deletes the DLSS, Streamline and component files RHI downloaded. Shader packs, installed RenoDX add-ons and games aren't touched; RHI downloads the rest again when it needs them.")
                : ControlErrors.NeedsConfirmation("cache_clear", "This deletes the NVIDIA DXCache and GLCache folders. Every game rebuilds its shaders on its next launch, which can stutter the first time.");
        return await RunGatedControlChangeAsync($"cache-clear {(staging ? "staging" : "nvidia-shaders")}", async () =>
        {
            StagingCleanup.Result done;
            try
            {
                var keep = StagingCleanup.InstalledAddons(ViewModel.AllCards);
                done = await Task.Run(() => staging ? StagingCleanup.PurgeStaging(keep) : StagingCleanup.ClearNvidiaShaderCache());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[MainWindow.Control.CacheClear] Failed — {ex.Message}");
                return ControlErrors.Failed($"Couldn't clear it all: {ex.Message}");
            }
            CrashReporter.Log($"[MainWindow.Control.CacheClear] {(staging ? "Staging" : "NVIDIA shaders")}: {done.Deleted} files, {done.Bytes} bytes, {done.Skipped} skipped");
            return ControlReply.Success(new JsonObject
            {
                ["cache"] = staging ? "staging" : "nvidia-shaders",
                ["filesDeleted"] = done.Deleted,
                ["megabytesFreed"] = Math.Round(done.Bytes / 1048576.0, 1),
                ["skippedInUse"] = done.Skipped,
            });
        });
    }

    // ── ZeroHook ──────────────────────────────────────────────────────────────

    private async Task<ControlReply> RunZeroHookForControlAsync(ControlRequest request)
    {
        var action = (request.Value ?? "status").Trim().ToLowerInvariant();
        if (action is not ("status" or "open" or "update" or "remove"))
            return ControlErrors.Usage($"Unknown ZeroHook action '{action}'.", "Use status, open, update or remove.");
        var svc = App.Services.GetRequiredService<IZeroHookService>();
        bool force = ControlCommands.OptFlag(request.Options, "force");

        async Task<ControlReply> StateAsync(bool changed) => ControlReply.Success(await Task.Run(() => new JsonObject
        {
            ["changed"] = changed,
            ["downloaded"] = svc.IsDownloaded,
            ["version"] = svc.InstalledVersion,
            ["latestVersion"] = svc.LatestVersion,
            ["running"] = svc.IsRunning(),
            ["updatesItself"] = svc.UpdatesItself(),
            ["page"] = ZeroHookService.RepoUrl,
        }));
        if (action == "status") return await StateAsync(false);
        if (action != "remove" && FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalZeroHook))
            return ControlErrors.Refused("ZeroHook is switched off in RHI for now.");
        if (_zeroHookBusy) return ControlErrors.Busy("ZeroHook");
        if (action == "open" && !ViewModel.Settings.ZeroHookNoticeSeen && !force)
            return ControlErrors.NeedsConfirmation("zerohook_intro",
                "ZeroHook is made by GS. It's a separate app that RHI fully recommends: it stops overlays and background bloat from hooking into games. "
                + "What you block applies to the whole PC, and its Restore buttons undo it. Blocking NVIDIA's capture also turns off Instant Replay and RTX HDR.");
        if (action == "remove" && !force)
            return ControlErrors.NeedsConfirmation("zerohook_remove",
                "This deletes the ZeroHook that RHI downloaded. It doesn't undo what ZeroHook blocked, and its Auto-Run keeps running ZeroHook's own copy: "
                + "use its Restore buttons and turn Auto-Run off there first if those should go too.");

        return await RunGatedControlChangeAsync($"zerohook {action}", async () =>
        {
            _zeroHookBusy = true;
            try
            {
                switch (action)
                {
                    case "open":
                    {
                        if (!svc.HasExe && !await Task.Run(() => svc.EnsureDownloadedAsync()))
                            return ControlErrors.Failed(svc.LastError ?? "Couldn't download ZeroHook.", "Try again later.");
                        var (launch, problem) = await Task.Run(svc.Launch); // waits for Windows' permission prompt when RHI isn't elevated
                        return launch switch
                        {
                            ZeroHookLaunchResult.Started => await StateAsync(true),
                            ZeroHookLaunchResult.Cancelled => ControlErrors.Failed("Windows' permission prompt was declined, so ZeroHook didn't open."),
                            _ => ControlErrors.Failed(problem ?? "ZeroHook didn't open.", "RHI's log shows why."),
                        };
                    }
                    case "update":
                    {
                        if (!svc.IsDownloaded) return ControlErrors.Refused("ZeroHook isn't downloaded yet.", "Use open.");
                        if (svc.HasExe && await Task.Run(svc.IsRunning)) return ControlErrors.Refused("ZeroHook is running.", "Close ZeroHook first, then update.");
                        var before = svc.InstalledVersion;
                        await Task.Run(() => svc.UpdateIfNewerAsync("MainWindow.Control.ZeroHook"));
                        if (svc.LatestVersion == null) return ControlErrors.Failed("Couldn't check ZeroHook's latest release on GitHub.", "Try again later.");
                        if (!string.Equals(svc.LatestVersion, svc.InstalledVersion, StringComparison.OrdinalIgnoreCase))
                            return ControlErrors.Failed($"Couldn't update ZeroHook to v{svc.LatestVersion}.", "Try again later.");
                        return await StateAsync(!string.Equals(before, svc.InstalledVersion, StringComparison.OrdinalIgnoreCase));
                    }
                    default:
                    {
                        if (!svc.IsDownloaded) return await StateAsync(false);
                        return await Task.Run(svc.Remove) is { } refusal ? ControlErrors.Refused(refusal) : await StateAsync(true);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                CrashReporter.Log($"[MainWindow.Control.ZeroHook] {action} failed — {ex.Message}");
                return ControlErrors.Failed($"ZeroHook {action} failed: {ex.Message}");
            }
            finally { _zeroHookBusy = false; }
        });
    }

    // ── Ultra+ Manager ────────────────────────────────────────────────────────

    private async Task<ControlReply> RunUltraPlusManagerForControlAsync(ControlRequest request)
    {
        var action = (request.Value ?? "status").Trim().ToLowerInvariant();
        if (action is not ("status" or "open" or "install"))
            return ControlErrors.Usage($"Unknown Ultra+ Manager action '{action}'.", "Use status, open or install.");
        var exe = await Task.Run(UltraPlusManagerLauncher.FindInstalledExe);
        JsonObject State(bool changed) => new() { ["changed"] = changed, ["installed"] = exe != null, ["path"] = exe };
        if (action == "status" || (action == "install" && exe != null)) return ControlReply.Success(State(false));
        if (FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalUpm)) return ControlErrors.Refused("Ultra+ Manager is switched off in RHI for now.");
        if (_upmBusy) return ControlErrors.Busy("Ultra+ Manager");
        if (action == "open" && exe == null) return ControlErrors.Refused("Ultra+ Manager isn't installed.", "Use install.");
        if (action == "install" && !ControlCommands.OptFlag(request.Options, "force"))
            return ControlErrors.NeedsConfirmation("upm_install",
                "Ultra+ Manager (UPM) is the Ultra+ team's own app for installing and setting up Ultra+ mods. RHI downloads the latest version and starts its installer; Windows asks for permission.");

        return await RunGatedControlChangeAsync($"ultraplus-manager {action}", async () =>
        {
            _upmBusy = true;
            try
            {
                if (action == "open")
                    return await Task.Run(() => UltraPlusManagerLauncher.Launch(exe!)) is { } openError ? ControlErrors.Failed(openError) : ControlReply.Success(State(true));
                var http = App.Services.GetRequiredService<HttpClient>();
                var token = LifetimeToken;
                var info = await UltraPlusManagerLauncher.GetInstallerInfoAsync(http, token) ?? UltraPlusManagerLauncher.StableInstaller;
                var installer = await Task.Run(() => UltraPlusManagerLauncher.DownloadInstallerAsync(http, info, null, token));
                if (installer == null) return ControlErrors.Failed("Couldn't download Ultra+ Manager.", "Try again later.");
                if (await Task.Run(() => UltraPlusManagerLauncher.Launch(installer)) is { } runError) return ControlErrors.Failed(runError);
                var result = State(true);
                result["installerStarted"] = true;
                result["version"] = info.Version;
                result["note"] = "The installer is open on the PC. Ultra+ Manager opens when it's done.";
                return ControlReply.Success(result);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                CrashReporter.Log($"[MainWindow.Control.Upm] {action} failed — {ex.Message}");
                return ControlErrors.Failed($"Ultra+ Manager {action} failed: {ex.Message}");
            }
            finally { _upmBusy = false; }
        });
    }

    // ── Starlit Observatory ───────────────────────────────────────────────────

    private async Task<ControlReply> RunStarlitObservatoryForControlAsync(ControlRequest request)
    {
        var action = (request.Value ?? "status").Trim().ToLowerInvariant();
        if (action is not ("status" or "open" or "update" or "remove"))
            return ControlErrors.Usage($"Unknown Starlit Observatory action '{action}'.", "Use status, open, update or remove.");
        var svc = App.Services.GetRequiredService<IStarlitObservatoryService>();
        bool force = ControlCommands.OptFlag(request.Options, "force");

        async Task<ControlReply> StateAsync(bool changed) => ControlReply.Success(await Task.Run(() => new JsonObject
        {
            ["changed"] = changed,
            ["downloaded"] = svc.IsDownloaded,
            ["version"] = svc.InstalledVersion,
            ["latestVersion"] = svc.LatestVersion,
            ["running"] = svc.IsRunning(),
            ["page"] = StarlitObservatoryService.RepoUrl,
        }));
        if (action == "status") return await StateAsync(false);
        if (action != "remove" && FeatureFlags.IsExperimentalHidden(FeatureFlags.ExperimentalStarlitObservatory))
            return ControlErrors.Refused("Starlit Observatory is switched off in RHI for now.");
        if (_starlitObservatoryBusy) return ControlErrors.Busy("Starlit Observatory");
        if (action == "open" && !ViewModel.Settings.StarlitObservatoryNoticeSeen && !force)
            return ControlErrors.NeedsConfirmation("starlit_intro",
                "Starlit Observatory is a separate app by Kronir10 that shows what your PC is doing, which apps are writing to your drives (Write Trails), per-app VRAM usage, drive health, and an optional desktop widget (Stargazer).");
        if (action == "remove" && !force)
            return ControlErrors.NeedsConfirmation("starlit_remove",
                "This deletes the Starlit Observatory files that RHI downloaded. If you turned on its background tracker, turn that off inside Starlit Observatory first.");

        return await RunGatedControlChangeAsync($"starlit-observatory {action}", async () =>
        {
            _starlitObservatoryBusy = true;
            try
            {
                switch (action)
                {
                    case "open":
                    {
                        if (!svc.IsDownloaded && !await Task.Run(() => svc.EnsureDownloadedAsync()))
                            return ControlErrors.Failed(svc.LastError ?? "Couldn't download Starlit Observatory.", "Try again later.");
                        var (launch, problem) = await Task.Run(svc.Launch);
                        return launch == StarlitLaunchResult.Started
                            ? await StateAsync(true)
                            : ControlErrors.Failed(problem ?? "Starlit Observatory didn't open.", "RHI's log shows why.");
                    }
                    case "update":
                    {
                        if (!svc.IsDownloaded) return ControlErrors.Refused("Starlit Observatory isn't downloaded yet.", "Use open.");
                        var before = svc.InstalledVersion;
                        await Task.Run(() => svc.UpdateIfNewerAsync("MainWindow.Control.StarlitObservatory"));
                        if (svc.LatestVersion == null) return ControlErrors.Failed("Couldn't check Starlit Observatory's latest release on GitHub.", "Try again later.");
                        if (!string.Equals(svc.LatestVersion, svc.InstalledVersion, StringComparison.OrdinalIgnoreCase))
                            return ControlErrors.Failed($"Couldn't update Starlit Observatory to v{svc.LatestVersion}.", "Try again later.");
                        return await StateAsync(!string.Equals(before, svc.InstalledVersion, StringComparison.OrdinalIgnoreCase));
                    }
                    default:
                    {
                        if (!svc.IsDownloaded) return await StateAsync(false);
                        return await Task.Run(svc.Remove) is { } refusal ? ControlErrors.Refused(refusal) : await StateAsync(true);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                CrashReporter.Log($"[MainWindow.Control.StarlitObservatory] {action} failed — {ex.Message}");
                return ControlErrors.Failed($"Starlit Observatory {action} failed: {ex.Message}");
            }
            finally { _starlitObservatoryBusy = false; }
        });
    }

    private async Task<ControlReply> RunCaptureForControlAsync(ControlRequest request)
    {
        var action = (request.Value ?? "status").Trim().ToLowerInvariant();
        if (action is not ("status" or "capabilities" or "record-start" or "record-stop" or "replay-start" or "replay-stop" or "replay-save"))
            return ControlErrors.Usage($"Unknown capture action '{request.Value}'.",
                "Use status, capabilities, record-start, record-stop, replay-start, replay-stop or replay-save.");

        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (action == "status")
        {
            var st = await svc.RefreshStatusAsync() ?? svc.LastStatus;
            return ControlReply.Success(new JsonObject
            {
                ["helperAvailable"] = svc.IsHelperAvailable,
                ["helperRunning"] = svc.IsHelperRunning,
                ["enabled"] = ViewModel.Settings.CaptureEnabled,
                ["recording"] = st.Recording,
                ["replayArmed"] = st.ReplayArmed,
                ["recordingPath"] = st.RecordingPath,
                ["recordingSeconds"] = st.RecordingSeconds,
                ["replayBufferedSeconds"] = st.ReplayBufferedSeconds,
                ["replayMemoryBytes"] = st.ReplayMemoryBytes,
                ["hdrActive"] = st.HdrActive,
                ["activeCodec"] = st.ActiveCodec,
                ["droppedFrames"] = st.DroppedFrames,
            });
        }
        if (action == "capabilities")
        {
            if (!svc.IsHelperAvailable) return ControlErrors.Failed("RHI.Capture.exe isn't installed next to RHI.exe.");
            var caps = await svc.ProbeCapabilitiesAsync();
            if (caps == null) return ControlErrors.Failed("Couldn't probe RHI.Capture capabilities.");
            return ControlReply.Success(new JsonObject
            {
                ["gpuVendor"] = caps.GpuVendor,
                ["gpuName"] = caps.GpuName,
                ["codecs"] = JsonNames(caps.Codecs),
                ["hdr10Supported"] = caps.Hdr10Supported,
                ["av1Hdr10Supported"] = caps.Av1Hdr10Supported,
                ["wgcBorderlessSupported"] = caps.WgcBorderlessSupported,
            });
        }

        if (!svc.IsHelperAvailable) return ControlErrors.Failed("RHI.Capture.exe isn't installed next to RHI.exe.");
        return await RunGatedControlChangeAsync($"capture {action}", async () =>
        {
            var target = action == "record-start" ? ResolveCaptureTarget() : default;
            CaptureSaveResult res = action switch
            {
                "record-start" => await svc.StartRecordingAsync(
                    CaptureProtocol.BuildOutputPath(ViewModel.Settings.CaptureOutputFolder, target.GameName, isReplay: false),
                    BuildCaptureStartOptions(target.Hwnd)),
                "record-stop" => await svc.StopRecordingAsync(),
                "replay-start" => await svc.StartReplayAsync(BuildCaptureStartOptions()),
                "replay-stop" => await svc.StopReplayAsync(),
                "replay-save" => await SaveCaptureReplayAsync(),
                _ => new CaptureSaveResult(false, null, 0, 0, false, 0, "bad_request", "Unknown action"),
            };
            if (!res.Ok) return ControlErrors.Failed(res.Error ?? $"capture {action} failed.");
            if (action is "record-stop" or "replay-save")
                _detailPanelBuilder.Layout.RefreshClipsCard();
            var result = new JsonObject
            {
                ["action"] = action,
                ["outputPath"] = res.OutputPath,
                ["durationSec"] = res.DurationSec,
                ["sizeBytes"] = res.SizeBytes,
                ["hdr"] = res.Hdr,
                ["droppedFrames"] = res.DroppedFrames,
                ["recording"] = svc.LastStatus.Recording,
                ["replayArmed"] = svc.LastStatus.ReplayArmed,
            };
            if (res.Performance is { } performance)
                result["performance"] = performance.DeepClone();
            return ControlReply.Success(result);
        });
    }
}
