// MainViewModel.Install.Luma.cs -- ReShade install/uninstall, RE Framework, and Luma commands.

using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    // ── ReShade helpers ──────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the ReShade DLL filename implied by the game's detected graphics APIs,
    /// or <c>null</c> when the default <c>dxgi.dll</c> should be used.
    /// DX9 takes precedence over OpenGL if both are present.
    /// </summary>
    internal static string? ResolveAutoReShadeFilename(HashSet<GraphicsApiType> detectedApis)
    {
        // DX11/DX12 take precedence — many games import d3d9.dll for legacy reasons
        // even though they primarily use DX11/DX12.
        if (detectedApis.Contains(GraphicsApiType.DirectX11) || detectedApis.Contains(GraphicsApiType.DirectX12))
            return null; // fall through to default dxgi.dll
        if (detectedApis.Contains(GraphicsApiType.DirectX9))
            return "d3d9.dll";
        if (detectedApis.Contains(GraphicsApiType.DirectX8))
            return "d3d8.dll";
        if (detectedApis.Count == 1 && detectedApis.Contains(GraphicsApiType.OpenGL))
            return "opengl32.dll";
        return null; // fall through to default dxgi.dll
    }

    private string? UserReShadeName(GameCardViewModel card) =>
        card.DllOverrideEnabled ? GetDllOverride(card.GameName)?.ReShadeFileName : null;

    private string? ManifestReShadeName(GameCardViewModel card) =>
        _manifestDllOverrideOptOuts.Contains(card.GameName) ? null : GetManifestDllNames(card.GameName)?.ReShade;

    // Resolve the output API, not the API imported by the original EXE. A null
    // result means the existing installation cannot be changed safely.
    internal static string? ReShadeHostName(GameCardViewModel card, string? user = null, string? manifest = null)
    {
        var folder = card.InstallPath;
        var selected = !string.IsNullOrWhiteSpace(user) ? user
            : !string.IsNullOrWhiteSpace(manifest) ? manifest : null;
        try
        {
            if (!string.IsNullOrEmpty(folder))
            {
                if (DgVoodooService.VerifiedLegacy(folder) is { } legacy)
                {
                    var install = legacy.Install;
                    if (install.Is64Bit == card.Is32Bit || (selected != null && install.Files.Contains(selected, StringComparer.OrdinalIgnoreCase)))
                        return null;
                    return selected ?? (install.Route == LegacyGraphicsRoute.D3D8To9 ? "d3d9.dll" : AuxInstallService.RsNormalName);
                }
                if (selected == null && !card.Is32Bit && card.DxvkRecord == null
                    && card.GraphicsApi is GraphicsApiType.DirectX11 or GraphicsApiType.Unknown
                    && card.DetectedApis.Contains(GraphicsApiType.DirectX11)
                    && GraphicsApiDetector.SourceDx11Host(folder) is { } host) return host;
            }
            var name = selected ?? DefaultRsDllName(null, card.DetectedApis, card.Mod?.IsGenericSource == true,
                !string.IsNullOrEmpty(folder) && (card.DetectedApis.Contains(GraphicsApiType.DirectX8)
                    || card.DetectedApis.Contains(GraphicsApiType.DirectX9)) && File.Exists(Path.Combine(folder, "dgVoodoo.conf")));
            // A missing receipt cannot turn a manually installed converter into
            // a ReShade file. In particular, d3d8to9 has no dgVoodoo.conf.
            if (!string.IsNullOrEmpty(folder) && name.Equals("d3d8.dll", StringComparison.OrdinalIgnoreCase)
                && AuxInstallService.IsLegacyProxy(folder, name)) return null;
            return name;
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[ReShadeHostName] {card.GameName}: {e.Message}");
            return null;
        }
    }

    internal Task FlushUiQueueAsync()
    {
        var dq = DispatcherQueue;
        if (dq == null) return Task.CompletedTask;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!dq.TryEnqueue(() => tcs.TrySetResult()))
            tcs.TrySetResult();
        return tcs.Task;
    }

    /// <summary>
    /// Ensures ReShade (and RE Framework on RE Engine games) is installed before installing a
    /// component that relies on it, unless the user explicitly excluded ReShade for this game.
    /// Returns true when the prerequisite is met (already installed, excluded, or just installed).
    /// </summary>
    internal async Task<bool> EnsureReShadePrerequisiteAsync(GameCardViewModel card, Action<string>? setStatus = null)
    {
        if (card.IsRsInstalled || card.ExcludeFromUpdateAllReShade)
            return true;
        setStatus?.Invoke(L("Installing ReShade..."));
        await InstallReShadeInternalAsync(card, null);
        // InstallReShadeInternalAsync sets card.RsStatus inside DispatcherQueue.TryEnqueue —
        // flush the FIFO queue so card.IsRsInstalled reflects the completed install.
        await FlushUiQueueAsync();
        return card.IsRsInstalled;
    }

    [RelayCommand]
    public async Task InstallReShadeAsync(GameCardViewModel? card)
    {
        if (card == null) return;
        await InstallReShadeInternalAsync(card, null);
    }

    // A stale ReShade record can refer to a previous folder. Check it only for
    // operations that actually touch the record's files as well as the card's.
    internal static bool RefuseBridgeReShadeChange(GameCardViewModel card, bool removeRecordFiles = false)
    {
        if (!AuxInstallService.HasBridgeReShade(card.InstallPath) &&
            !(removeRecordFiles && AuxInstallService.HasBridgeReShade(card.RsRecord?.InstallPath))) return false;
        card.RsActionMessage = AuxInstallService.BridgeReShadeMessage;
        return true;
    }

    internal async Task InstallReShadeInternalAsync(GameCardViewModel? card, string? forceFilename)
    {
        if (card == null || RefuseBridgeReShadeChange(card)) return;

        if (string.IsNullOrEmpty(card.InstallPath) || !Directory.Exists(card.InstallPath))
        {
            card.RsActionMessage = L("No install path — use 📁 to pick the game folder.");
            return;
        }

        // RE Engine games require REFramework before ReShade — install it automatically first
        // (unless in Luma mode or user has excluded REF via Update Inclusion toggle)
        if (card.IsREEngineGame && !card.IsRefInstalled
            && !(card.LumaFeatureEnabled && card.IsLumaMode)
            && !card.ExcludeFromUpdateAllRef)
        {
            card.RsActionMessage = L("Installing RE Framework...");
            await InstallREFrameworkAsync(card);
            await FlushUiQueueAsync();
            if (!card.IsRefInstalled)
            {
                card.RsActionMessage = L("⚠ RE Framework install failed.");
                return;
            }
        }

        // Check for manifest-driven install warning
        if (!await CheckInstallWarningAsync(card.GameName, "reshade")) return;

        // ── Vulkan ReShade install flow ───────────────────────────────────────────
        if (card.RequiresVulkanInstall)
        {
            await InstallReShadeVulkanAsync(card);
            return;
        }

        // ── GAC symlink install flow (XNA Framework games like Terraria) ──────────
        var gacPath = GetGacSymlinkPath(card.GameName);
        if (gacPath != null)
        {
            await InstallReShadeGacAsync(card, gacPath);
            return;
        }

        var userRsOverride = UserReShadeName(card);
        var manifestRsOverride = ManifestReShadeName(card);
        var rsFilenameOverride = ReShadeHostName(card, forceFilename ?? userRsOverride, manifestRsOverride);
        if (rsFilenameOverride == null)
        {
            card.RsActionMessage = L("Choose another DLL name for ReShade.");
            return;
        }

        // Check for a foreign DLL at the name ReShade will actually use (after the ASI mode and
        // the OptiScaler / Display Commander coexistence renames), before overwriting it.
        {
            var destName = _auxInstaller.ResolveReShadeDestName(card.GameName, card.InstallPath,
                               rsFilenameOverride, card.Is32Bit, card.Source)
                           ?? (string.IsNullOrWhiteSpace(rsFilenameOverride) ? AuxInstallService.RsNormalName : rsFilenameOverride);
            var destPath = Path.Combine(card.InstallPath, destName);
            var otherOwner = OtherReShadeDllOwner(card.GameName, card.InstallPath, destName);
            if (otherOwner != null)
            {
                _crashReporter.Log($"[InstallReShadeAsync] {card.GameName}: '{destName}' is used by {otherOwner} — not installing");
                card.RsActionMessage = L("Skipped: {0} is used by {1}. Choose another DLL name for ReShade, or remove {1} first.", destName, otherOwner);
                return;
            }
            var blockedReason = AuxInstallService.ReShadeTargetBlockedReason(card.GameName, card.InstallPath, destName);
            if (blockedReason != null)
            {
                _crashReporter.Log($"[InstallReShadeAsync] {card.GameName}: '{destName}' blocked — {blockedReason}");
                card.RsActionMessage = L("Skipped: {0}", blockedReason);
                return;
            }
            if (AuxInstallService.IsForeignForReShade(destPath))
            {
                if (AuxInstallService.HasRealBackup(destPath))
                {
                    // The install would refuse anyway: it never replaces a real .original backup
                    _crashReporter.Log($"[InstallReShadeAsync] {card.GameName}: foreign '{destName}' and a non-empty '{destName}.original' — not installing");
                    card.RsActionMessage = L("⚠ Skipped — {0} isn't ReShade and {0}.original already exists. Move one of them out of the game folder.", destName);
                    return;
                }
                if (ConfirmForeignDxgiOverwrite != null)
                {
                    var confirmed = await ConfirmForeignDxgiOverwrite(card, destPath);
                    if (!confirmed)
                    {
                        card.RsActionMessage = L("⚠ Skipped — unknown {0} found. Use Overrides to proceed.", destName);
                        return;
                    }
                }
                else
                {
                    card.RsActionMessage = L("⚠ Skipped — unknown {0} found.", destName);
                    return;
                }
            }
        }

        card.RsIsInstalling  = true;
        card.RsActionMessage = L("Starting ReShade download...");
        try
        {
            var progress = new Progress<(string msg, double pct)>(p =>
            {
                card.RsActionMessage = p.msg;
                card.RsProgress      = p.pct;
            });
            var selectedPacks = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
            // Ensure needed shader packs are downloaded before install deploys them
            if (selectedPacks != null)
                await _shaderPackService.EnsurePacksAsync(selectedPacks);

            var effectiveChannel = ReShadeInstallChannel(card) ?? "(Normal/NoAddons)";
            var filenameSource = forceFilename != null ? "Forced"
                : !string.IsNullOrWhiteSpace(userRsOverride) ? "UserDllOverride"
                : !string.IsNullOrWhiteSpace(manifestRsOverride) ? "ManifestDllOverride"
                : "AutoDetect";
            _crashReporter.Log($"[InstallReShadeAsync] {card.GameName}: " +
                $"channel={effectiveChannel}, useNormalReShade={card.UseNormalReShade}, " +
                $"DllOverrideEnabled={card.DllOverrideEnabled}, filenameSource={filenameSource}, " +
                $"filenameOverride={rsFilenameOverride ?? "dxgi.dll"}, " +
                $"DetectedApis=[{string.Join(",", card.DetectedApis)}], is32Bit={card.Is32Bit}");

            var record = await _auxInstaller.InstallReShadeAsync(card.GameName, card.InstallPath,
                shaderModeOverride: card.ShaderModeOverride,
                use32Bit:       card.Is32Bit,
                filenameOverride: rsFilenameOverride,
                selectedPackIds: selectedPacks,
                progress:       progress,
                screenshotSavePath: BuildScreenshotSavePath(card.GameName),
                useNormalReShade: card.UseNormalReShade,
                overlayHotkey: _settingsViewModel.OverlayHotkey,
                screenshotHotkey: _settingsViewModel.ScreenshotHotkey,
                channel: ReShadeInstallChannel(card),
                store: card.Source,
                mergeIni: GetKeepRsIniUpdated(card.GameName, card.Source ?? ""));

            DispatcherQueue?.TryEnqueue(() =>
            {
                card.RsRecord           = record;
                card.RsInstalledFile    = record.InstalledAs;
                card.RsInstalledVersion = AuxInstallService.ReadInstalledVersion(record.InstallPath, record.InstalledAs);
                card.RsStatus           = GameStatus.Installed;
                card.RsActionMessage    = L("✅ ReShade installed!");
                card.NotifyAll();
                card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
                _filterViewModel.UpdateCounts();
                RefreshStatusBarText();

                // Deploy managed addons now that ReShade is present
                _ = DeployAddonsForCardAsync(card);
                // Sync bundled Quick Switch add-on (for Game Suspend) according to global + per-game setting
                VramEvictClient.SyncSingleFolder(card.InstallPath,
                    !card.UseNormalReShade && ResolveVramEvictAddon(card.GameName, card.Source ?? ""),
                    card.Is32Bit, card.RequiresVulkanInstall);
            });
        }
        catch (ReShadeInstallRefusedException ex)
        {
            // Nothing was changed; not a crash
            _crashReporter.Log($"[InstallReShadeAsync] {card.GameName}: refused — {ex.Message}");
            card.RsActionMessage = L("Skipped: {0}", ex.Message);
        }
        catch (Exception ex)
        {
            card.RsActionMessage = L("❌ ReShade Failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("InstallReShadeAsync", ex, note: $"Game: {card.GameName}");
        }
        finally
        {
            if (DispatchUiAction != null) DispatchUiAction(() => card.RsIsInstalling = false);
            else DispatcherQueue?.TryEnqueue(() => card.RsIsInstalling = false);
        }
    }

    /// <summary>
    /// Vulkan-specific ReShade install flow. Installs the global Vulkan implicit layer,
    /// deploys reshade.ini and ReShadePreset.ini to the game directory, and updates card status.
    /// </summary>
    internal async Task InstallReShadeVulkanAsync(GameCardViewModel card)
    {
        if (RefuseBridgeReShadeChange(card)) return;
        // ── Lightweight deploy path — layer already present, no admin needed ──
        if (IsVulkanLayerInstalledFunc())
        {
            card.RsIsInstalling  = true;
            card.RsActionMessage = L("Installing Vulkan ReShade...");
            try
            {
                // The layer is shared: make sure it holds the chosen channel's build, not whatever was there before
                bool layerCurrent = await SyncVulkanLayerAsync(card);
                if (RefuseBridgeReShadeChange(card)) return;
                if (!AuxInstallService.IsRsIniMergeLocked(card.GameName, card.Source, card.InstallPath))
                    AuxInstallService.MergeRsVulkanIni(card.InstallPath, card.GameName, BuildScreenshotSavePath(card.GameName), _settingsViewModel.OverlayHotkey, _settingsViewModel.ScreenshotHotkey);
                VulkanFootprintService.Create(card.InstallPath);
                var selVk1 = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
                var exclVk1 = selVk1 == null ? null : await Task.Run(() =>
                    selVk1.ToDictionary(id => id, id => _shaderPackService.GetExcludedFiles(id), StringComparer.OrdinalIgnoreCase));
                _shaderPackService.SyncGameFolder(card.InstallPath, selVk1, exclVk1);

                var vulkanVersion = AuxInstallService.ReadInstalledVersion(
                    VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName);
                Action updateCard = () =>
                {
                    card.RsInstalledVersion = vulkanVersion;
                    // The old layer is still there: a waiting update stays marked
                    if (layerCurrent || card.RsStatus != GameStatus.UpdateAvailable) card.RsStatus = GameStatus.Installed;
                    card.RsActionMessage = layerCurrent ? L("✅ Vulkan ReShade installed!") : L(VulkanLayerService.LayerNotReplacedMessage);
                    card.NotifyAll();
                    if (layerCurrent) card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
                    _filterViewModel.UpdateCounts();
                    RefreshStatusBarText();

                    // Deploy managed addons now that ReShade is present
                    _ = DeployAddonsForCardAsync(card);
                };
                // Refresh cached VulkanRsIniExists before notifying UI — panel reads this directly
                await Task.Run(() => card.RefreshBackupState());
                if (DispatchUiAction != null) DispatchUiAction(updateCard);
                else DispatcherQueue?.TryEnqueue(() => updateCard());
            }
            catch (Exception ex)
            {
                card.RsActionMessage = L("❌ Vulkan ReShade Failed: {0}", ex.Message);
                _crashReporter.WriteCrashReport("InstallReShadeVulkanAsync", ex, note: $"Game: {card.GameName}");
            }
            finally
            {
                if (DispatchUiAction != null) DispatchUiAction(() => card.RsIsInstalling = false);
                else DispatcherQueue?.TryEnqueue(() => card.RsIsInstalling = false);
            }
            return;
        }

        // ── Full install path — layer absent, requires admin + InstallLayer() ──

        // 1. Check admin privileges
        if (!IsRunningAsAdminFunc())
        {
            if (ShowVulkanAdminRequiredDialog != null)
                await ShowVulkanAdminRequiredDialog();
            else
                card.RsActionMessage = L("⚠ Administrator privileges are required for Vulkan layer installation. Restart RHI as admin.");
            return;
        }

        // 2. If warning not yet shown this session, show global warning
        if (!_vulkanLayerWarningShownThisSession)
        {
            if (ShowVulkanLayerWarningDialog != null)
            {
                var proceed = await ShowVulkanLayerWarningDialog();
                if (!proceed)
                {
                    card.RsActionMessage = L("Vulkan layer install cancelled.");
                    return;
                }
            }
        }

        if (RefuseBridgeReShadeChange(card)) return;
        card.RsIsInstalling  = true;
        card.RsActionMessage = L("Installing Vulkan ReShade layer...");
        try
        {
            // 3. Install the global Vulkan layer (copies DLL, writes manifest, registers in registry)
            await Task.Run(() => InstallLayerAction());
            // InstallLayer copies Stable; switch it to the chosen channel (Nightly / legacy)
            bool layerCurrent = await SyncVulkanLayerAsync(card);
            if (RefuseBridgeReShadeChange(card)) return;

            // 4. Deploy reshade.vulkan.ini (as reshade.ini) to game directory
            if (!AuxInstallService.IsRsIniMergeLocked(card.GameName, card.Source, card.InstallPath))
                AuxInstallService.MergeRsVulkanIni(card.InstallPath, card.GameName, BuildScreenshotSavePath(card.GameName), _settingsViewModel.OverlayHotkey, _settingsViewModel.ScreenshotHotkey);

            // 5b. Create Vulkan footprint file so RDXC can detect this game later
            VulkanFootprintService.Create(card.InstallPath);

            // 5c. Deploy shaders locally to the game folder
            var selVk2 = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
            var exclVk2 = selVk2 == null ? null : await Task.Run(() =>
                selVk2.ToDictionary(id => id, id => _shaderPackService.GetExcludedFiles(id), StringComparer.OrdinalIgnoreCase));
            _shaderPackService.SyncGameFolder(card.InstallPath, selVk2, exclVk2);

            // 6. Mark warning as shown for this session
            _vulkanLayerWarningShownThisSession = true;

            // 7. Update card RS status
            var vulkanVersion = AuxInstallService.ReadInstalledVersion(
                VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName);
            Action updateCard = () =>
            {
                card.RsInstalledVersion = vulkanVersion;
                if (layerCurrent || card.RsStatus != GameStatus.UpdateAvailable) card.RsStatus = GameStatus.Installed;
                card.RsActionMessage = layerCurrent ? L("✅ ReShade installed (Vulkan Layer)!") : L(VulkanLayerService.LayerNotReplacedMessage);
                card.NotifyAll();
                if (layerCurrent) card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
                _filterViewModel.UpdateCounts();
                RefreshStatusBarText();

                // Deploy managed addons now that ReShade is present
                _ = DeployAddonsForCardAsync(card);
                // Sync bundled Quick Switch add-on (for Game Suspend) according to global + per-game setting
                VramEvictClient.SyncSingleFolder(card.InstallPath,
                    !card.UseNormalReShade && ResolveVramEvictAddon(card.GameName, card.Source ?? ""),
                    card.Is32Bit, card.RequiresVulkanInstall);
            };
            // Refresh cached VulkanRsIniExists before notifying UI — panel reads this directly
            await Task.Run(() => card.RefreshBackupState());
            if (DispatchUiAction != null) DispatchUiAction(updateCard);
            else DispatcherQueue?.TryEnqueue(() => updateCard());
        }
        catch (Exception ex)
        {
            card.RsActionMessage = L("❌ Vulkan ReShade Failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("InstallReShadeVulkanAsync", ex, note: $"Game: {card.GameName}");
        }
        finally
        {
            if (DispatchUiAction != null) DispatchUiAction(() => card.RsIsInstalling = false);
            else DispatcherQueue?.TryEnqueue(() => card.RsIsInstalling = false);
        }
    }

    /// <summary>
    /// GAC symlink install flow for XNA Framework games (e.g. Terraria).
    /// Creates symbolic links in the GAC directory pointing to staged files in the game folder.
    /// Requires admin privileges.
    /// </summary>
    internal async Task InstallReShadeGacAsync(GameCardViewModel card, string gacDirectory)
    {
        if (RefuseBridgeReShadeChange(card)) return;
        // 1. Check admin privileges (same pattern as Vulkan)
        if (!IsRunningAsAdminFunc())
        {
            if (ShowVulkanAdminRequiredDialog != null)
                await ShowVulkanAdminRequiredDialog();
            else
                card.RsActionMessage = L("⚠ Administrator privileges are required for GAC symlink installation. Restart RHI as admin.");
            return;
        }

        // Resolve DLL filename from manifest or auto-detection
        var dllFileName = card.DllOverrideEnabled
            ? (GetDllOverride(card.GameName)?.ReShadeFileName)
            : (GetManifestDllNames(card.GameName)?.ReShade is { Length: > 0 } mRs
                ? mRs
                : ResolveAutoReShadeFilename(card.DetectedApis));
        dllFileName ??= "dxgi.dll"; // default — DX11/DX12 games use dxgi.dll

        card.RsIsInstalling = true;
        card.RsActionMessage = L("Installing ReShade (GAC symlink)...");
        try
        {
            AuxInstallService.EnsureReShadeStaging();

            await Task.Run(() =>
            {
                AuxInstallService.InstallGacSymlink(
                    card.InstallPath,
                    gacDirectory,
                    dllFileName,
                    use32Bit: card.Is32Bit,
                    screenshotSavePath: BuildScreenshotSavePath(card.GameName),
                    overlayHotkey: _settingsViewModel.OverlayHotkey,
                    mergeIni: !AuxInstallService.IsRsIniMergeLocked(card.GameName, card.Source, card.InstallPath));
            });

            // Deploy shaders to the game folder
            var selGac = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
            var exclGac = selGac == null ? null : await Task.Run(() =>
                selGac.ToDictionary(id => id, id => _shaderPackService.GetExcludedFiles(id), StringComparer.OrdinalIgnoreCase));
            _shaderPackService.SyncGameFolder(card.InstallPath, selGac, exclGac);

            // Read version from the staged DLL in the game folder
            var version = AuxInstallService.ReadInstalledVersion(card.InstallPath, dllFileName);

            Action updateCard = () =>
            {
                // The update check reads the record: one for another file (an old dxgi.dll) would flag the update again
                card.RsRecord = NewGacReShadeRecord(card.GameName, card.InstallPath, card.Source, dllFileName);
                card.RsInstalledFile = dllFileName;
                card.RsInstalledVersion = version;
                card.RsStatus = GameStatus.Installed;
                card.RsActionMessage = L("✅ ReShade installed (GAC symlink)!");
                card.NotifyAll();
                card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
                _ = DeployAddonsForCardAsync(card);
            };
            if (DispatchUiAction != null) DispatchUiAction(updateCard);
            else DispatcherQueue?.TryEnqueue(() => updateCard());
        }
        catch (Exception ex)
        {
            card.RsActionMessage = L("❌ GAC ReShade Failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("InstallReShadeGacAsync", ex, note: $"Game: {card.GameName}");
        }
        finally
        {
            if (DispatchUiAction != null) DispatchUiAction(() => card.RsIsInstalling = false);
            else DispatcherQueue?.TryEnqueue(() => card.RsIsInstalling = false);
        }
    }

    [RelayCommand]
    public void UninstallReShade(GameCardViewModel? card)
    {
        if (card == null || RefuseBridgeReShadeChange(card, removeRecordFiles: true)) return;

        // GAC symlink games may not have an RsRecord (the install skips creating one)
        var gacPath = GetGacSymlinkPath(card.GameName);
        bool isGacGame = gacPath != null;

        // For non-GAC games, RsRecord is required
        if (!isGacGame && card.RsRecord == null) return;

        // GAC symlink removal requires admin (files are in C:\Windows\...)
        if (isGacGame && !IsRunningAsAdminFunc())
        {
            card.RsActionMessage = L("⚠ Administrator privileges required to remove GAC symlinks. Enable Admin Mode in Settings.");
            card.NotifyAll();
            return;
        }

        // A running game holds the ReShade DLL: stop before shaders and add-ons are removed, or the game
        // keeps ReShade without its shaders (and the delete below throws).
        if (!isGacGame && card.RsRecord != null && !string.IsNullOrEmpty(card.RsRecord.InstallPath)
            && FileHelper.SafeCombine(card.RsRecord.InstallPath, card.RsRecord.InstalledAs) is { } rsDll)
        {
            try
            {
                if (File.Exists(rsDll))
                    using (new FileStream(rsDll, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _crashReporter.Log($"[UninstallReShade] '{card.GameName}': '{rsDll}' is in use — {ex.Message}");
                card.RsActionMessage = L("ReShade is in use (is the game running?). Close the game and try again.");
                card.NotifyAll();
                return;
            }
        }

        try
        {
            // Remove the RDXC-managed reshade-shaders folder BEFORE calling Uninstall.
            if (!string.IsNullOrEmpty(card.InstallPath))
                _shaderPackService.RemoveFromGameFolder(card.InstallPath);

            // Remove managed addons — they require ReShade to function
            if (!string.IsNullOrEmpty(card.InstallPath))
                _addonPackService.DeployAddonsForGame(card.GameName, card.InstallPath, card.Is32Bit,
                    useGlobalSet: true, perGameSelection: new List<string>());

            // Clean up GAC symlinks if this was a GAC symlink install (e.g. Terraria)
            if (isGacGame && !string.IsNullOrEmpty(card.RsInstalledFile))
            {
                AuxInstallService.UninstallGacSymlink(card.InstallPath, gacPath!, card.RsInstalledFile);

                // An old ReShade dxgi.dll beside it would be found as "installed" at the next scan
                var oldDxgi = Path.Combine(card.InstallPath, AuxInstallService.RsNormalName);
                if (AuxInstallService.IsReShadeFileStrict(oldDxgi)
                    && !CustomDllService.IsCustomDllFile(card.InstallPath, AuxInstallService.RsNormalName))
                {
                    try
                    {
                        File.Delete(oldDxgi);
                        _crashReporter.Log($"[UninstallReShade] '{card.GameName}': removed old ReShade '{AuxInstallService.RsNormalName}'");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { _crashReporter.Log($"[UninstallReShade] '{card.GameName}': couldn't remove old ReShade '{AuxInstallService.RsNormalName}' — {ex.Message}"); }
                }
            }

            // Remove reshade.ini from the game folder (GAC games stage it there), unless the user locked it
            if (isGacGame && !string.IsNullOrEmpty(card.InstallPath)
                && GetKeepRsIniUpdated(card.GameName, card.Source ?? ""))
            {
                var iniPath = Path.Combine(card.InstallPath, "reshade.ini");
                try
                {
                    if (File.Exists(iniPath)) File.Delete(iniPath);
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[UninstallGacReShade] Failed to delete reshade.ini — {ex.Message}");
                }
            }

            if (card.RsRecord != null)
                _auxInstaller.Uninstall(card.RsRecord);

            card.RsRecord           = null;
            card.RsInstalledFile    = null;
            card.RsInstalledVersion = null;
            card.RsStatus           = GameStatus.NotInstalled;
            card.RsActionMessage    = L("✖ ReShade removed.");
            card.NotifyAll();
            card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
            _filterViewModel.UpdateCounts();
            RefreshStatusBarText();
        }
        catch (Exception ex)
        {
            card.RsActionMessage = L("❌ Uninstall failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("UninstallReShade", ex, note: $"Game: {card.GameName}");
        }
    }

    [RelayCommand]
    public async Task UninstallVulkanReShade(GameCardViewModel? card)
    {
        if (card == null || string.IsNullOrEmpty(card.InstallPath) || RefuseBridgeReShadeChange(card)) return;

        try
        {
            // 1. Delete reshade.ini from the game folder (kept when the user locked it)
            var iniPath = Path.Combine(card.InstallPath, "reshade.ini");
            try
            {
                if (!GetKeepRsIniUpdated(card.GameName, card.Source ?? ""))
                    _crashReporter.Log($"[UninstallVulkanReShade] '{card.GameName}': reshade.ini is locked — keeping it");
                else if (File.Exists(iniPath))
                    File.Delete(iniPath);
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[ResetReShadeArtifacts] Failed to delete reshade.ini — {ex.Message}");
            }

            // 2. Delete the Vulkan footprint file
            VulkanFootprintService.Delete(card.InstallPath);

            // 3. Remove RDXC-managed reshade-shaders folder
            _shaderPackService.RemoveFromGameFolder(card.InstallPath);

            // 4. Restore reshade-shaders-original if it exists
            _shaderPackService.RestoreOriginalIfPresent(card.InstallPath);

            // 5. Remove managed addons — they require ReShade to function
            _addonPackService.DeployAddonsForGame(card.GameName, card.InstallPath, card.Is32Bit,
                useGlobalSet: true, perGameSelection: new List<string>());

            // 6. Update card status — do NOT touch the global Vulkan layer
            // Refresh cached VulkanRsIniExists before notifying UI — panel reads this directly
            await Task.Run(() => card.RefreshBackupState());
            card.RsStatus        = GameStatus.NotInstalled;
            card.RsActionMessage = L("✖ Vulkan ReShade removed.");
            card.NotifyAll();
            card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
            _filterViewModel.UpdateCounts();
            RefreshStatusBarText();
        }
        catch (Exception ex)
        {
            card.RsActionMessage = L("❌ Uninstall failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("UninstallVulkanReShade", ex, note: $"Game: {card.GameName}");
        }
    }

    // ── RE Framework commands ─────────────────────────────────────────────────────

    [RelayCommand]
    public async Task InstallREFrameworkAsync(GameCardViewModel? card)
    {
        if (card == null) return;

        if (string.IsNullOrEmpty(card.InstallPath) || !Directory.Exists(card.InstallPath))
        {
            card.RefActionMessage = L("No install path — use 📁 to pick the game folder.");
            return;
        }

        // RE Framework is dinput8.dll: never take that name from another RHI component (ASI Loader,
        // 20/30 FG Unlock, Universal MFG Unlocker, ...). Its .original would hold that component's file
        // and the two would overwrite or delete each other.
        if (GetRhiDllOwners(card).TryGetValue(REFrameworkService.DllFileName, out var dinputOwner)
            && !dinputOwner.Equals("RE Framework", StringComparison.OrdinalIgnoreCase))
        {
            card.RefActionMessage = L("dinput8.dll is used by {0}. Move {0} to another DLL name or uninstall it, then install RE Framework.", dinputOwner);
            _crashReporter.Log($"[MainViewModel.InstallREFrameworkAsync] '{card.GameName}': dinput8.dll is used by {dinputOwner} — not installing");
            return;
        }

        // Check for manifest-driven install warning
        if (!await CheckInstallWarningAsync(card.GameName, "reframework")) return;

        card.RefIsInstalling = true;
        card.RefActionMessage = L("Starting RE Framework download...");
        try
        {
            var progress = new Progress<(string msg, double pct)>(p =>
            {
                card.RefActionMessage = p.msg;
                card.RefProgress = p.pct;
            });
            var record = await _refService.InstallAsync(card.GameName, card.InstallPath, progress, card.Source);
            DispatcherQueue?.TryEnqueue(() =>
            {
                card.RefRecord = record;
                card.RefInstalledVersion = record.InstalledVersion;
                card.RefStatus = GameStatus.Installed;
                card.RefActionMessage = L("✅ RE Framework installed!");
                card.NotifyAll();
                card.FadeMessage(m => card.RefActionMessage = m, card.RefActionMessage);
            });
        }
        catch (Exception ex)
        {
            card.RefActionMessage = L("❌ RE Framework Failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("InstallREFrameworkAsync", ex, note: $"Game: {card.GameName}");
        }
        finally
        {
            if (DispatchUiAction != null) DispatchUiAction(() => card.RefIsInstalling = false);
            else DispatcherQueue?.TryEnqueue(() => card.RefIsInstalling = false);
        }
    }

    [RelayCommand]
    public void UninstallREFramework(GameCardViewModel? card)
    {
        if (card == null || card.RefRecord == null) return;
        try
        {
            _refService.Uninstall(card.GameName, card.InstallPath);
            card.RefRecord = null;
            card.RefInstalledVersion = null;
            card.RefStatus = GameStatus.NotInstalled;
            card.RefActionMessage = L("✖ RE Framework removed.");
            card.NotifyAll();
            card.FadeMessage(m => card.RefActionMessage = m, card.RefActionMessage);
        }
        catch (Exception ex)
        {
            card.RefActionMessage = L("❌ Uninstall failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("UninstallREFramework", ex, note: $"Game: {card.GameName}");
        }
    }

    // ── Luma Framework commands ───────────────────────────────────────────────────

    private sealed class LumaMatchIndex
    {
        public required List<LumaMod> Source { get; init; }
        public required int Count { get; init; }
        public required Dictionary<string, List<LumaMod>> ByNorm { get; init; }
        public required Dictionary<string, List<LumaMod>> ByLookup { get; init; }
    }

    private LumaMatchIndex? _lumaMatchIndex;

    private LumaMatchIndex GetLumaMatchIndex()
    {
        var mods = _lumaMods;
        int count = mods.Count;
        var current = Volatile.Read(ref _lumaMatchIndex);
        if (current != null && ReferenceEquals(current.Source, mods) && current.Count == count)
            return current;

        var byNorm = new Dictionary<string, List<LumaMod>>(count, StringComparer.Ordinal);
        var byLookup = new Dictionary<string, List<LumaMod>>(count, StringComparer.Ordinal);
        foreach (var lm in mods)
        {
            var n = _gameDetectionService.NormalizeName(lm.Name);
            if (!byNorm.TryGetValue(n, out var nl)) byNorm[n] = nl = new List<LumaMod>(1);
            nl.Add(lm);

            var l = NormalizeForLookup(lm.Name);
            if (!byLookup.TryGetValue(l, out var ll)) byLookup[l] = ll = new List<LumaMod>(1);
            ll.Add(lm);
        }

        var fresh = new LumaMatchIndex { Source = mods, Count = count, ByNorm = byNorm, ByLookup = byLookup };
        Volatile.Write(ref _lumaMatchIndex, fresh);
        return fresh;
    }

    /// <summary>Fuzzy-matches a game name against the Luma completed mods list.
    /// Also honours lumaNameOverrides (manifest) and _nameMappings (user) for Luma games.</summary>
    internal LumaMod? MatchLumaGame(string gameName, RemoteManifest? manifestOverride = null, bool? is32Bit = null)
    {
        var manifest = manifestOverride ?? _manifest;
        var index = GetLumaMatchIndex();
        var gameNorm = _gameDetectionService.NormalizeName(gameName);

        // 0. Manifest lumaNameOverrides take highest priority for Luma matching.
        // An explicit empty string ("") or "none" blocks Luma matching for that game.
        if (manifest?.LumaNameOverrides != null)
        {
            bool hasOverride = false;
            string? lumaOverride = null;
            if (manifest.LumaNameOverrides.TryGetValue(gameName, out var lo))
            { hasOverride = true; lumaOverride = lo; }
            else
            {
                foreach (var kv in manifest.LumaNameOverrides)
                {
                    if (_gameDetectionService.NormalizeName(kv.Key) == gameNorm)
                    { hasOverride = true; lumaOverride = kv.Value; break; }
                }
            }
            if (hasOverride)
            {
                if (string.IsNullOrWhiteSpace(lumaOverride)
                    || lumaOverride.Equals("none", StringComparison.OrdinalIgnoreCase))
                    return null;

                var mappedNorm = _gameDetectionService.NormalizeName(lumaOverride);
                if (index.ByNorm.TryGetValue(mappedNorm, out var normHits))
                    foreach (var lm in normHits)
                        if (!IsIncompatibleLumaMatch(lm, is32Bit)) return lm;

                var mappedLookup = NormalizeForLookup(lumaOverride);
                if (index.ByLookup.TryGetValue(mappedLookup, out var lookupHits))
                    foreach (var lm in lookupHits)
                        if (!IsIncompatibleLumaMatch(lm, is32Bit)) return lm;
            }
        }

        // 1. User-defined name mappings (wikiNameOverrides / name box) as fallback.
        string? mapped = null;
        if (_nameMappings.Count > 0)
        {
            if (_nameMappings.TryGetValue(gameName, out var m))
                mapped = m;
            else
            {
                foreach (var kv in _nameMappings)
                {
                    if (_gameDetectionService.NormalizeName(kv.Key) == gameNorm && !string.IsNullOrEmpty(kv.Value))
                    { mapped = kv.Value; break; }
                }
            }
            if (!string.IsNullOrEmpty(mapped))
            {
                var mappedNorm = _gameDetectionService.NormalizeName(mapped);
                if (index.ByNorm.TryGetValue(mappedNorm, out var normHits))
                    foreach (var lm in normHits)
                        if (!IsIncompatibleLumaMatch(lm, is32Bit)) return lm;

                var mappedLookup = NormalizeForLookup(mapped);
                if (index.ByLookup.TryGetValue(mappedLookup, out var lookupHits))
                    foreach (var lm in lookupHits)
                        if (!YearsConflict(mapped, lm.Name) && !IsIncompatibleLumaMatch(lm, is32Bit)) return lm;
            }
        }

        // 2. Direct normalized matching against detected game name.
        if (index.ByNorm.TryGetValue(gameNorm, out var directNormHits))
            foreach (var lm in directNormHits)
                if (!IsIncompatibleLumaMatch(lm, is32Bit)) return lm;

        // Also try the tolerant NormalizeForLookup which strips edition suffixes,
        // parenthetical text, etc. — preserving year-conflict and bitness guards.
        string? gameYear = ExtractParenYear(gameName) ?? ExtractParenYear(mapped);
        if (gameYear == null && manifest?.WikiNameOverrides != null
            && manifest.WikiNameOverrides.TryGetValue(gameName, out var wikiMapped))
            gameYear = ExtractParenYear(wikiMapped);
        if (gameYear == null && manifest?.OptiScalerWikiNames != null
            && manifest.OptiScalerWikiNames.TryGetValue(gameName, out var osMapped))
            gameYear = ExtractParenYear(osMapped);

        var normLookup = NormalizeForLookup(gameName);
        if (index.ByLookup.TryGetValue(normLookup, out var directLookupHits))
        {
            foreach (var lm in directLookupHits)
            {
                var modYear = ExtractParenYear(lm.Name);
                if (modYear != null && gameYear != null && !string.Equals(modYear, gameYear, StringComparison.Ordinal))
                    continue;
                if (IsIncompatibleLumaMatch(lm, is32Bit))
                    continue;
                return lm;
            }
        }
        return null;
    }

    /// <summary>
    /// Rejects Luma mods that only target a 32-bit original game when the detected game is 64-bit
    /// (e.g. Dead Space Remake 2023 is 64-bit DX12 named "Dead Space", while Luma's "Dead Space"
    /// mod is for the 32-bit 2008–2013 Dead Space Trilogy).
    /// </summary>
    internal static bool IsIncompatibleLumaMatch(LumaMod lm, bool? is32Bit)
    {
        if (is32Bit != false) return false;
        if (lm.RequiresDgVoodoo) return true;
        if (!string.IsNullOrEmpty(lm.DownloadUrl)
            && lm.DownloadUrl.Contains("_x32.", StringComparison.OrdinalIgnoreCase))
            return true;
        if (lm.Name.Equals("Dead Space", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private static bool YearsConflict(string? a, string? b)
    {
        var ya = ExtractParenYear(a);
        var yb = ExtractParenYear(b);
        return ya != null && yb != null && !string.Equals(ya, yb, StringComparison.Ordinal);
    }

    private static string? ExtractParenYear(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(name, @"\((19\d{2}|20\d{2})\)");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// Re-evaluates Luma injection for a single card after an API override change.
    /// Updates LumaMod without a full BuildCards run.
    /// </summary>
    public void ReevaluateLumaForCard(GameCardViewModel card)
    {
        if (card.LumaRecord != null || card.LumaStatus == GameStatus.Installed)
            return; // Already has Luma — don't change it

        var isUnreal = card.EngineHint?.Contains("Unreal") == true;
        var isDx11 = card.DetectedApis.Contains(GraphicsApiType.DirectX11)
                     || card.GraphicsApi == GraphicsApiType.DirectX11
                     || IsUe4Hint(card.EngineHint);
        var isUe5 = card.EngineHint?.Contains("Unreal Engine 5.") == true;

        // Named Luma match takes priority
        var lumaMatch = MatchLumaGame(card.GameName, is32Bit: card.Is32Bit);
        if (lumaMatch != null)
        {
            card.LumaMod = lumaMatch;
            card.NotifyAll();
            return;
        }

        // Generic Luma injection — DX11 UE games that are not UE5+
        // Exception: if the user has explicitly overridden the API to DX11, allow even UE5 games
        var hasExplicitDx11Override = GetApiOverride(card.GameName, card.Source ?? "")
            ?.Contains("DirectX11", StringComparer.OrdinalIgnoreCase) == true;
        if (LumaFeatureEnabled && isUnreal && isDx11 && (!isUe5 || hasExplicitDx11Override))
        {
            var blockCheck = _lumaGenericEntries.TryGetValue(card.GameName, out var bc)
                && bc.DlssFsrBlocked && !bc.HdrSupported;
            if (!blockCheck)
            {
                var genericLuma = new LumaMod
                {
                    Name = card.GameName,
                    IsGenericLuma = true,
                    Author = "Pumbo",
                    DownloadUrl = "https://github.com/Filoppi/Luma-Framework/releases/latest/download/Luma-Unreal_Engine.zip",
                    Status = "✅",
                };
                if (_lumaGenericEntries.TryGetValue(card.GameName, out var entry))
                {
                    genericLuma.SpecialNotes = entry.Notes;
                }
                card.LumaMod = genericLuma;
                card.LumaHdrSupported = _lumaGenericEntries.TryGetValue(card.GameName, out var e2) && e2.HdrSupported;
                card.LumaDlssFsrSupported = _lumaGenericEntries.TryGetValue(card.GameName, out var e3) && e3.DlssFsrSupported;
            }
        }
        else
        {
            // API is now DX12 or UE5 — remove generic Luma if it was there
            if (card.LumaMod?.IsGenericLuma == true)
            {
                card.LumaMod = null;
            }
        }
        card.NotifyAll();
    }

    /// <summary>Returns true when Luma TAA Engine.ini settings are deployed for this game.</summary>
    public bool IsLumaTaaEnabled(string gameName) =>        _gameNameService.LumaTaaEnabled.Contains(gameName);

    /// <summary>Sets the Luma TAA enabled state and persists it.</summary>
    public void SetLumaTaaEnabled(string gameName, bool enabled)
    {
        if (enabled)
            _gameNameService.LumaTaaEnabled.Add(gameName);
        else
            _gameNameService.LumaTaaEnabled.Remove(gameName);
        SaveNameMappings();
    }

    /// <summary>
    /// Toggles Luma mode for a game. When enabling: uninstalls RenoDX, ReShade, and
    /// DC (if installed as dxgi.dll). When disabling: uninstalls Luma files.
    /// </summary>
    public void ToggleLumaMode(GameCardViewModel card)
    {
        if (card.LumaMod == null) return;
        if (!card.IsLumaMode && card.RsRecord != null && RefuseBridgeReShadeChange(card, removeRecordFiles: true))
        {
            card.LumaActionMessage = AuxInstallService.BridgeReShadeMessage;
            return;
        }

        card.IsLumaMode = !card.IsLumaMode;

        if (card.IsLumaMode)
        {
            _lumaEnabledGames.Add(GameKey.FromCard(card.GameName, card.Source).ToKey());
            _lumaDisabledGames.Remove(GameKey.FromCard(card.GameName, card.Source).ToKey());

            // Remove ReShade if installed
            if (card.RsRecord != null)
            {
                try
                {
                    _auxInstaller.Uninstall(card.RsRecord);
                    card.RsRecord           = null;
                    card.RsInstalledFile    = null;
                    card.RsInstalledVersion = null;
                    card.RsStatus = GameStatus.NotInstalled;
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel.ToggleLumaMode] ReShade uninstall failed — {ex.Message}"); }
            }
        }
        else
        {
            _lumaEnabledGames.Remove(GameKey.FromCard(card.GameName, card.Source).ToKey());
            _lumaDisabledGames.Add(GameKey.FromCard(card.GameName, card.Source).ToKey());

            // Uninstall Luma files if installed
            if (card.LumaRecord != null)
            {
                try
                {
                    _lumaService.Uninstall(card.LumaRecord);
                    card.LumaRecord = null;
                    card.LumaStatus = GameStatus.NotInstalled;
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel.ToggleLumaMode] Luma uninstall failed — {ex.Message}"); }
            }
            else
            {
                // Fallback: even without a record, try to clean up known Luma artifacts
                // (handles cases where record was lost or never saved)
                try
                {
                    // reshade-shaders and reshade.ini belong to ReShade while it's installed, and a
                    // reshade-shaders folder without an RHI marker is the user's: leave those alone.
                    bool rsInstalled = card.RsRecord != null || AuxInstallService.HasBridgeReShade(card.InstallPath)
                        || _auxInstaller.FindRecord(card.GameName, card.InstallPath, AuxInstallService.TypeReShade) != null
                        || _auxInstaller.FindRecord(card.GameName, card.InstallPath, AuxInstallService.TypeReShadeNormal) != null;
                    var rsDir = Path.Combine(card.InstallPath, ShaderPackService.GameReShadeShaders);
                    if (rsInstalled)
                        _crashReporter.Log($"[MainViewModel.ToggleLumaMode] '{card.GameName}': ReShade is installed — keeping reshade-shaders and reshade.ini");
                    else
                    {
                        if (Directory.Exists(rsDir))
                        {
                            if (_shaderPackService.IsManagedByRdxc(card.InstallPath)
                                || File.Exists(Path.Combine(rsDir, ".rdxc-managed")))
                            {
                                Directory.Delete(rsDir, true);
                                _shaderPackService.RestoreOriginalIfPresent(card.InstallPath);
                            }
                            else
                                _crashReporter.Log($"[MainViewModel.ToggleLumaMode] '{card.GameName}': reshade-shaders has no RHI marker — leaving it");
                        }
                        var rsIni = Path.Combine(card.InstallPath, "reshade.ini");
                        if (File.Exists(rsIni) && GetKeepRsIniUpdated(card.GameName, card.Source ?? ""))
                            File.Delete(rsIni);
                    }

                    // Try to find and remove Luma dll files (common names)
                    foreach (var pattern in new[] { "dxgi.dll", "d3d11.dll", "Luma*.dll", "Luma*.addon*" })
                    {
                        foreach (var f in Directory.GetFiles(card.InstallPath, pattern))
                        {
                            // Only remove if it looks like a Luma file (not ReShade/DC)
                            var fn = Path.GetFileName(f);
                            if ((fn.StartsWith("Luma", StringComparison.OrdinalIgnoreCase)
                                || fn.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)
                                || fn.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase))
                                && !fn.StartsWith("renodx-devkit", StringComparison.OrdinalIgnoreCase)
                                && !fn.StartsWith("renodx-dlssfix", StringComparison.OrdinalIgnoreCase)
                                && !fn.StartsWith("renodx-upgrade", StringComparison.OrdinalIgnoreCase)
                                && !fn.StartsWith("renodx-mfgunlock", StringComparison.OrdinalIgnoreCase)
                                && !fn.StartsWith("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
                                && !fn.StartsWith("renodx-dlss.", StringComparison.OrdinalIgnoreCase)
                                && !fn.StartsWith("renodx-universal_ue", StringComparison.OrdinalIgnoreCase))
                            {
                                try { File.Delete(f); } catch (Exception ex) { _crashReporter.Log($"[MainViewModel.ToggleLumaMode] Failed to delete '{f}' — {ex.Message}"); }
                            }
                        }
                    }
                    card.LumaStatus = GameStatus.NotInstalled;
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel.ToggleLumaMode] Fallback cleanup failed — {ex.Message}"); }
            }

            // Always clear the persisted record if it exists on disk
            LumaService.RemoveRecordByPath(card.InstallPath);

            // Luma's uninstall removes its bundled ReShade (dxgi.dll).
            // Reset RS status if there's no standalone ReShade install.
            var rsRecord = _auxInstaller.FindRecord(card.GameName, card.InstallPath, AuxInstallService.TypeReShade)
                        ?? _auxInstaller.FindRecord(card.GameName, card.InstallPath, AuxInstallService.TypeReShadeNormal);
            if (rsRecord == null)
            {
                card.RsRecord           = null;
                card.RsInstalledFile    = null;
                card.RsInstalledVersion = null;
                card.RsStatus           = GameStatus.Available;
            }

            // Uninstall ReLimiter when leaving Luma mode
            if (card.IsUlInstalled)
            {
                try
                {
                    UninstallUl(card);
                }
                catch (Exception ex) { _crashReporter.Log($"[MainViewModel.ToggleLumaMode] ReLimiter uninstall failed — {ex.Message}"); }
            }
        }

        SaveNameMappings();
        card.NotifyAll();
    }

    /// <summary>
    /// Adds a Luma entry to Update History when an install replaced an older build
    /// (GitHub build number) or an older Nexus file. Fresh installs are not logged.
    /// </summary>
    private void RecordLumaUpdate(string gameName, LumaInstalledRecord? previous, LumaInstalledRecord? current)
    {
        if (previous == null || current == null) return;

        string? oldVer = null, newVer = null;
        if (current.InstalledBuildNumber > 0 && current.InstalledBuildNumber > previous.InstalledBuildNumber)
        {
            oldVer = previous.InstalledBuildNumber > 0 ? $"build {previous.InstalledBuildNumber}" : null;
            newVer = $"build {current.InstalledBuildNumber}";
        }
        else if (current.NexusFileId != null && current.NexusFileId != previous.NexusFileId)
        {
            oldVer = previous.NexusFileId != null ? $"file {previous.NexusFileId}" : null;
            newVer = $"file {current.NexusFileId}";
        }
        if (newVer == null) return;

        try
        {
            App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
            {
                Timestamp     = DateTime.UtcNow,
                Category      = "Luma",
                ComponentName = gameName,
                OldVersion    = oldVer,
                NewVersion    = newVer,
            });
        }
        catch (InvalidOperationException ex)
        {
            _crashReporter.Log($"[MainViewModel.RecordLumaUpdate] Could not write update history — {ex.Message}");
        }
    }

    public async Task InstallLumaAsync(GameCardViewModel? card, bool skipWarning = false)
    {
        if (card?.LumaMod == null) return;

        var mod = card.LumaMod;

        // Discord-only mod (no direct GitHub or Nexus download URL) — open in Discord app if installed, else browser
        if (mod.DownloadUrl == null && mod.NexusUrl == null && mod.DiscordUrl != null)
        {
            _crashReporter.Log($"[InstallLumaAsync] Discord-only mod '{mod.Name}' — opening Discord link");
            DispatcherQueue?.TryEnqueue(() =>
                _ = DiscordLinkHelper.OpenAsync(mod.DiscordUrl));
            return;
        }

        if (string.IsNullOrEmpty(card.InstallPath)) return;

        // Captured before install so a newer build can be logged to Update History
        // (and an update doesn't write the first-install settings again)
        var previousRecord = card.LumaRecord ?? LumaService.GetRecordByPath(card.InstallPath);

        // Nexus-only mod (no GitHub download URL) — either open browser or use premium CDN
        if (mod.DownloadUrl == null && mod.NexusUrl != null)
        {
            var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();
            if (!FeatureFlags.NexusMods || !nexusDl.IsApiKeyConfigured || !nexusDl.IsPremium)
            {
                // Free user — resolve the latest file ID (when an API key is configured) and open
                // directly to that file's download page so they only click "Slow Download" once.
                var targetUrl = mod.NexusUrl;
                var parsed = NexusUpdateService.ParseNexusUrl(mod.NexusUrl);
                if (parsed.HasValue && FeatureFlags.NexusMods && nexusDl.IsApiKeyConfigured)
                {
                    _crashReporter.Log($"[InstallLumaAsync] Nexus-only mod '{mod.Name}' — resolving file ID for browser");
                    try
                    {
                        var latestFile = await nexusDl.GetLatestMainFileAsync(parsed.Value.Domain, parsed.Value.ModId).ConfigureAwait(false);
                        if (latestFile != null)
                            targetUrl = NexusDownloadService.BuildDirectFilePageUrl(
                                parsed.Value.Domain, parsed.Value.ModId, latestFile.FileId,
                                useNxm: false); // RHI installs only RenoDX mods from nxm links: offer the normal download
                        else if (!targetUrl.Contains("?tab=", StringComparison.OrdinalIgnoreCase))
                            targetUrl = targetUrl.TrimEnd('/') + "?tab=files";
                    }
                    catch (Exception ex)
                    {
                        _crashReporter.Log($"[InstallLumaAsync] Failed to resolve latest Nexus file, using base URL — {ex.Message}");
                        if (!targetUrl.Contains("?tab=", StringComparison.OrdinalIgnoreCase))
                            targetUrl = targetUrl.TrimEnd('/') + "?tab=files";
                    }
                }
                else if (!string.IsNullOrEmpty(targetUrl) && !targetUrl.Contains("?tab=", StringComparison.OrdinalIgnoreCase))
                {
                    targetUrl = targetUrl.TrimEnd('/') + "?tab=files";
                }
                DispatcherQueue?.TryEnqueue(() =>
                {
                    _ = Windows.System.Launcher.LaunchUriAsync(new Uri(targetUrl));
                    // The Update button opened the download page: the update is acknowledged, as for RenoDX
                    // Nexus mods. With an API key the next check flags it again until the new file is installed.
                    if (card.LumaStatus == GameStatus.UpdateAvailable && card.LumaRecord?.NexusFileId == null)
                    {
                        ResetLumaNexusBaseline(card.GameName);
                        card.LumaStatus = GameStatus.Installed;
                        NotifyUpdateButtonChanged();
                    }
                });
                return;
            }
            // Premium user — fall through to the main install flow with nexusPremiumPath set below
        }

        // Check for manifest-driven install warning (skip during Update All)
        if (!skipWarning && !await CheckInstallWarningAsync(card.GameName, "luma")) return;

        card.IsLumaInstalling = true;
        card.LumaActionMessage = L("Installing Luma...");
        try
        {
            LumaInstalledRecord record;
            var selectedPacks = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");

            // ── Nexus premium path — download from CDN and install from archive ──
            if (mod.DownloadUrl == null && mod.NexusUrl != null && FeatureFlags.NexusMods)
            {
                var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();
                var parsed = NexusUpdateService.ParseNexusUrl(mod.NexusUrl);
                if (parsed == null)
                {
                    card.LumaActionMessage = L("❌ Invalid Nexus URL.");
                    return;
                }

                card.LumaActionMessage = L("Fetching mod info...");
                var latestFile = await nexusDl.GetLatestMainFileAsync(parsed.Value.Domain, parsed.Value.ModId).ConfigureAwait(false);
                if (latestFile == null)
                {
                    _crashReporter.Log($"[InstallLumaAsync] Nexus — no MAIN file for '{card.GameName}'");
                    DispatcherQueue?.TryEnqueue(() => card.LumaActionMessage = L("No downloadable file found on Nexus."));
                    return;
                }

                var uri = await nexusDl.GetDownloadUriAsync(parsed.Value.Domain, parsed.Value.ModId, latestFile.FileId).ConfigureAwait(false);
                if (uri == null)
                {
                    _crashReporter.Log($"[InstallLumaAsync] Nexus — could not resolve CDN URI for '{card.GameName}', falling back to browser");
                    var fallbackUrl = NexusDownloadService.BuildDirectFilePageUrl(
                        parsed.Value.Domain, parsed.Value.ModId, latestFile.FileId,
                        useNxm: false);
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        card.LumaActionMessage = "";
                        _ = Windows.System.Launcher.LaunchUriAsync(new Uri(fallbackUrl));
                    });
                    return;
                }

                var progress = new Progress<(string msg, double pct)>(p =>
                    DispatcherQueue?.TryEnqueue(() => { card.LumaActionMessage = p.msg; card.LumaProgress = p.pct; }));

                var tempPath = await nexusDl.DownloadToTempAsync(uri, progress).ConfigureAwait(false);
                if (tempPath == null)
                {
                    DispatcherQueue?.TryEnqueue(() => card.LumaActionMessage = L("Download failed."));
                    return;
                }

                try
                {
                    _crashReporter.Log($"[InstallLumaAsync] Nexus premium — installing from archive '{tempPath}' for '{card.GameName}'");
                    record = await _lumaService.InstallFromArchiveAsync(
                        tempPath,
                        card.InstallPath,
                        card.Is32Bit,
                        selectedPacks,
                        BuildScreenshotSavePath(card.GameName),
                        _settingsViewModel.OverlayHotkey,
                        _settingsViewModel.ScreenshotHotkey,
                        card.GameName,
                        null,
                        card.Source,
                        LumaBeforeExtract(card),
                        mergeIni: GetKeepRsIniUpdated(card.GameName, card.Source ?? "")).ConfigureAwait(false);
                    record.NexusFileId = latestFile.FileId;
                    _lumaService.SaveLumaRecord(record);
                    _nexusUpdateService.ResetBaseline(card.GameName);
                }
                finally
                {
                    try { File.Delete(tempPath); } catch (Exception ex) { CrashReporter.Log($"[MainViewModel.InstallLumaAsync] Temp file cleanup failed — {ex.Message}"); }
                }
            }
            else if (mod.DownloadUrl == null)
            {
                // Bespoke drag-drop install — no download URL available
                _crashReporter.Log($"[InstallLumaAsync] '{card.GameName}' Luma mod has no download URL (bespoke drag-drop install) — cannot reinstall automatically");
                DispatcherQueue?.TryEnqueue(() => card.LumaActionMessage = L("Drop a Luma archive onto the card to reinstall."));
                return;
            }
            else
            {
                // ── Standard GitHub path ──────────────────────────────────────────
                record = await _lumaService.InstallAsync(
                    mod,
                    card.InstallPath,
                    selectedPacks,
                    BuildScreenshotSavePath(card.GameName),
                    _settingsViewModel.OverlayHotkey,
                    _settingsViewModel.ScreenshotHotkey,
                    card.GameName,
                    new Progress<(string msg, double pct)>(p =>
                    {
                        DispatcherQueue?.TryEnqueue(() =>
                        {
                            card.LumaActionMessage = p.msg;
                            card.LumaProgress = p.pct;
                        });
                    }),
                    card.Source,
                    LumaBeforeExtract(card),
                    mergeIni: GetKeepRsIniUpdated(card.GameName, card.Source ?? ""));
            }

            RecordLumaUpdate(card.GameName, previousRecord, record);

            // Marshal card property mutations to the UI thread after ConfigureAwait(false) paths
            DispatcherQueue?.TryEnqueue(() =>
            {
                card.LumaRecord = record;
                card.LumaStatus = GameStatus.Installed;
                card.LumaActionMessage = L("Luma installed!");
                card.FadeMessage(m => card.LumaActionMessage = m, card.LumaActionMessage);
                // Rebuild the detail panel so the addon label and author badge update immediately
                RequestDetailPanelRebuild?.Invoke(card);
            });

            await ApplyLumaPostInstallAsync(card, record, LumaService.NeedsFirstSettings(previousRecord, record));
        }
        catch (LumaInstallRefusedException ex)
        {
            // Nothing was changed; not a crash
            _crashReporter.Log($"[InstallLumaAsync] '{card.GameName}': refused — {ex.Message}");
            DispatcherQueue?.TryEnqueue(() => card.LumaActionMessage = ex.Message);
        }
        catch (Exception ex)
        {
            DispatcherQueue?.TryEnqueue(() => card.LumaActionMessage = L("❌ Install failed: {0}", ex.Message));
            _crashReporter.WriteCrashReport("InstallLuma", ex, note: $"Game: {card.GameName}");
        }
        finally
        {
            DispatcherQueue?.TryEnqueue(() =>
            {
                card.IsLumaInstalling = false;
                EndLumaInstall(card);
                card.NotifyAll();
            });
        }
    }

    /// <summary>
    /// Applies all post-install steps after a Luma archive has been extracted to the game folder.
    /// Called by InstallLumaAsync, DragDropHandler.ProcessDroppedLumaArchiveAsync, and the Nexus premium path.
    /// Steps: DLSS deploy, [Luma] reshade.ini writes, ReShade install, dgVoodoo2 (conditional),
    /// Engine.ini keys (generic Luma), LumaTaaEnabled persistence, launch args auto-set.
    /// <paramref name="freshSettings"/> (<see cref="LumaService.NeedsFirstSettings"/>): also turns HDR on and writes the
    /// peak brightness; false on updates and reinstalls, which keep the game's own values unless the settings file is gone.
    /// </summary>
    public async Task ApplyLumaPostInstallAsync(GameCardViewModel card, LumaInstalledRecord record, bool freshSettings)
    {
        // A fresh install answers any Nexus update the page-date check had flagged
        ResetLumaNexusBaseline(card.GameName);

        // Deploy RHI's newest DLSS version (Luma bundles its own — RHI manages it instead)
        try
        {
            DispatcherQueue?.TryEnqueue(() => card.LumaActionMessage = L("Updating DLSS..."));
            var newestDlssPath = await _dlssStreamlineService.EnsureNewestDlssCachedAsync();
            if (newestDlssPath != null && File.Exists(newestDlssPath))
            {
                var targetDlssPath = Path.Combine(card.InstallPath, "nvngx_dlss.dll");
                AuxInstallService.SentinelBackup(targetDlssPath);
                File.Copy(newestDlssPath, targetDlssPath, overwrite: true);
                _dlssStreamlineService.RecordDlssFound(card.GameName); // so the DLSS skip cache doesn't hide it
                _crashReporter.Log($"[ApplyLumaPostInstall] Deployed newest DLSS to '{targetDlssPath}'");
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[ApplyLumaPostInstall] DLSS deploy failed for '{card.GameName}' — {ex.Message}");
        }

        // Determine dgVoodoo2 need up-front so we can pass the correct ReShade filename.
        // Also detect when the Luma archive itself already bundled dgVoodoo2 (dgVoodoo.conf + d3d9/d3d8.dll):
        // in that case ReShade must still target dxgi.dll, and we preserve the archive's bundled dgVoodoo2.
        bool hasBundledDgVoodoo = record.InstalledFiles.Any(f =>
                Path.GetFileName(f).Equals("dgVoodoo.conf", StringComparison.OrdinalIgnoreCase))
            && File.Exists(Path.Combine(card.InstallPath, "dgVoodoo.conf"));
        bool needsDgVoodoo = card.LumaMod?.RequiresDgVoodoo == true
            || _manifest?.LumaRequiresDgVoodoo?.Contains(card.GameName, StringComparer.OrdinalIgnoreCase) == true;
        bool usesDgVoodoo = needsDgVoodoo || hasBundledDgVoodoo;

        if (record.Standalone)
        {
            // Standalone Luma keeps its settings in Luma.toml. ReShade was already moved / installed beside it
            // (ReShade64.dll / ReShade32.dll) before the files were copied: PrepareStandaloneLumaAsync.
            ApplyStandaloneLumaSettings(card, freshSettings);
        }
        else
        {
            // A game that keeps its own reshade.ini only gets the keys it doesn't have yet
            bool rsIniLocked = !GetKeepRsIniUpdated(card.GameName, card.Source ?? "");
            void SetFirst(string key, string value)
            {
                if (rsIniLocked && AuxInstallService.GetLumaReshadeIniValue(card.InstallPath, key) != null) return;
                AuxInstallService.SetLumaReshadeIniValue(card.InstallPath, key, value);
            }
            // Also when the ini was deleted or reset since (e.g. DXVK's removal deletes it): there are no choices to keep
            if (freshSettings || AuxInstallService.LumaSettingsWereReset(card.InstallPath))
            {
                // Write EnableHDR=1 and DisplayMode=1 to reshade.ini [Luma] section — default On, user can disable via cog
                SetFirst("EnableHDR", "1");
                SetFirst("DisplayMode", "1");
                // Peak brightness from Settings (shared with RenoDX); unset = Luma uses the display's own
                if (GlobalLumaPeakNits > 0)
                    SetFirst(LumaToml.ScenePeakWhiteKey, GlobalLumaPeakNits.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            // Now install RHI's own ReShade (respects user's channel — Stable/Nightly)
            // Luma's bundled ReShade DLL was excluded from the zip — RHI manages ReShade.
            // When dgVoodoo2 is present (bundled or deployed): force ReShade to dxgi.dll so it hooks
            // dgVoodoo's DX11 output rather than competing with dgVoodoo2 for the d3d9.dll slot.
            DispatcherQueue?.TryEnqueue(() => card.LumaActionMessage = L("Installing ReShade..."));
            // On the UI thread: it may ask about a DLL that isn't RHI's (the Nexus path gets here on a pool thread).
            await OnUiThreadAsync(async () =>
            {
                await InstallReShadeInternalAsync(card, usesDgVoodoo ? "dxgi.dll" : null);
                return true;
            });
        }

        // ── dgVoodoo2 (DX9→DX11 translation layer — required for some legacy games) ────
        // Must be deployed AFTER ReShade so we can confirm dxgi.dll is claimed by ReShade.
        // Auto-detected from the Luma wiki SpecialNotes column (RequiresDgVoodoo flag),
        // with the manifest list as a fallback/override for cases the scraper misses.
        // Skip if the archive already bundled its own dgVoodoo2 + dgVoodoo.conf.
        if (needsDgVoodoo && !hasBundledDgVoodoo)
        {
            try
            {
                DispatcherQueue?.TryEnqueue(() => card.LumaActionMessage = L("Installing dgVoodoo2..."));
                var dgVoodooSvc = App.Services.GetRequiredService<DgVoodooService>();

                var preferredVersion = card.LumaMod?.DgVoodooVersion;
                var resolved = await dgVoodooSvc.ResolveVersionAsync(preferredVersion, _manifest?.DgVoodooVersions);
                if (resolved == null)
                {
                    _crashReporter.Log($"[ApplyLumaPostInstall] Could not resolve dgVoodoo2 release for '{card.GameName}'");
                }
                else
                {
                    var (dgVersion, dgUrl) = resolved.Value;
                    _crashReporter.Log($"[ApplyLumaPostInstall] Resolved dgVoodoo2 v{dgVersion} (preferred={preferredVersion ?? "latest"}) for '{card.GameName}'");
                    await dgVoodooSvc.EnsureStagedAsync(dgVersion, dgUrl);
                    var deployed = dgVoodooSvc.DeployToGame(card.InstallPath, dgVersion, is64Bit: !card.Is32Bit);
                    foreach (var f in deployed)
                        if (!record.InstalledFiles.Contains(f, StringComparer.OrdinalIgnoreCase))
                            record.InstalledFiles.Add(f);
                    _lumaService.SaveLumaRecord(record);
                    _crashReporter.Log($"[ApplyLumaPostInstall] dgVoodoo2 v{dgVersion} deployed for '{card.GameName}'");
                }
            }
            catch (Exception dgEx)
            {
                _crashReporter.Log($"[ApplyLumaPostInstall] dgVoodoo2 deploy failed for '{card.GameName}' — {dgEx.Message}");
            }
        }

        // ── Generic Luma post-install actions ─────────────────────────────────
        if (card.LumaMod?.IsGenericLuma == true)
        {
            if (_lumaGenericEntries.TryGetValue(card.GameName, out var genericEntry)
                && genericEntry.EngineIniKeys.Count > 0)
            {
                try
                {
                    AuxInstallService.ApplyEngineIniCustomKeys(
                        card.InstallPath,
                        genericEntry.EngineIniKeys,
                        card.EngineIniProjectOverride,
                        card.GameName,
                        card.Source);
                    _crashReporter.Log($"[ApplyLumaPostInstall] Wrote {genericEntry.EngineIniKeys.Count} Engine.ini key(s) for '{card.GameName}'");

                    bool hasTaaKeys = genericEntry.EngineIniKeys.Any(k =>
                        k.Key.Equals("r.DefaultFeature.AntiAliasing", StringComparison.OrdinalIgnoreCase)
                        || k.Key.Equals("r.PostProcessAAQuality", StringComparison.OrdinalIgnoreCase));
                    if (hasTaaKeys)
                    {
                        _gameNameService.LumaTaaEnabled.Add(card.GameName);
                        SaveNameMappings();
                    }
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[ApplyLumaPostInstall] Engine.ini write failed for '{card.GameName}' — {ex.Message}");
                }
            }

            if (_lumaGenericEntries.TryGetValue(card.GameName, out var launchEntry)
                && !string.IsNullOrWhiteSpace(launchEntry.LaunchArgs))
            {
                var existing = _gameNameService.LaunchArgsOverrides.TryGetValue(card.GameName, out var v) ? v : "";
                if (string.IsNullOrWhiteSpace(existing))
                {
                    _gameNameService.LaunchArgsOverrides[card.GameName] = launchEntry.LaunchArgs;
                    SaveNameMappings();
                    _crashReporter.Log($"[ApplyLumaPostInstall] Auto-set launch args '{launchEntry.LaunchArgs}' for '{card.GameName}'");
                    RequestOverridesPanelRebuild?.Invoke(card);
                }
            }
            else if (card.DetectedApis.Contains(GraphicsApiType.DirectX11)
                     && card.DetectedApis.Contains(GraphicsApiType.DirectX12))
            {
                var existing = _gameNameService.LaunchArgsOverrides.TryGetValue(card.GameName, out var vd) ? vd : "";
                if (string.IsNullOrWhiteSpace(existing))
                {
                    _gameNameService.LaunchArgsOverrides[card.GameName] = "-dx11";
                    SaveNameMappings();
                    _crashReporter.Log($"[ApplyLumaPostInstall] Auto-set -dx11 for dual-API game '{card.GameName}'");
                    RequestOverridesPanelRebuild?.Invoke(card);
                }
            }
        }

        // Clear the action message — drag-drop path has no subsequent step to overwrite it
        if (record.Standalone && card.IsRdxInstalled)
        {
            // Luma 2 does its own HDR; RenoDX alongside it can break the picture (kept installed: user decision)
            _crashReporter.Log($"[ApplyLumaPostInstall] '{card.GameName}': standalone Luma with RenoDX installed — warned");
            card.FadeMessage(m => card.LumaActionMessage = m,
                L("Luma installed. RenoDX may not work with Luma 2: if the picture looks wrong, remove RenoDX."), 12000);
        }
        else
            card.FadeMessage(m => card.LumaActionMessage = m, L("✅ Luma installed!"));
    }

    [RelayCommand]
    public void UninstallLuma(GameCardViewModel? card) => UninstallLuma(card, restoreReShade: true);

    /// <summary>
    /// <paramref name="restoreReShade"/> false = every component is being removed: nothing sets ReShade or its shaders up
    /// again in the background, which would put files back after ReShade is gone.
    /// </summary>
    internal void UninstallLuma(GameCardViewModel? card, bool restoreReShade)
    {
        if (card?.LumaRecord == null) return;
        try
        {
            // If dgVoodoo2 was deployed, D3D9.dll is in the installed files — capture before Uninstall clears it
            bool wasDgVoodoo = card.LumaRecord.InstalledFiles.Contains("D3D9.dll", StringComparer.OrdinalIgnoreCase)
                            || card.LumaRecord.InstalledFiles.Contains("d3d9.dll", StringComparer.OrdinalIgnoreCase);

            // If Feeder is also installed on this game, don't remove dgVoodoo2 — Feeder still needs it.
            // Remove D3D9.dll from the tracked file list so LumaService.Uninstall doesn't clean it up.
            if (card.LumaRecord.InstalledFiles.Contains("D3D9.dll", StringComparer.OrdinalIgnoreCase))
            {
                bool feederInstalled = File.Exists(Path.Combine(card.InstallPath ?? "", "dlss5-feed.addon32"))
                                    || File.Exists(Path.Combine(card.InstallPath ?? "", "dlss5-feed.addon64"));
                bool standaloneInstalled = GetDgVoodooStandalone(card.GameName, card.Source ?? "");
                if (feederInstalled || standaloneInstalled)
                {
                    card.LumaRecord.InstalledFiles.RemoveAll(f => f.Equals("D3D9.dll", StringComparison.OrdinalIgnoreCase)
                                                                || f.Equals("dgVoodoo.conf", StringComparison.OrdinalIgnoreCase));
                    _crashReporter.Log($"[UninstallLuma] {(feederInstalled ? "Feeder" : "Standalone")} still installed — preserving dgVoodoo2 files for '{card.GameName}'");
                    wasDgVoodoo = false; // dgVoodoo stays — don't change ReShade filename
                }
            }
            // Standalone Luma loaded ReShade from ReShade64.dll / ReShade32.dll; without it that name loads nothing
            bool wasStandalone = card.LumaRecord.Standalone;
            _lumaService.Uninstall(card.LumaRecord);
            card.LumaRecord = null;
            card.LumaStatus = GameStatus.NotInstalled;
            card.LumaActionMessage = L("✖ Luma removed.");
            RequestDetailPanelRebuild?.Invoke(card);

            // Clean up nvngx_dlss.dll deployed by ApplyLumaPostInstallAsync.
            // It's not in InstalledFiles (deployed after record was saved), so handle it here.
            // Use sentinel: 0-byte = RHI placed it (delete both), non-zero = restore original.
            // Not when OptiScaler uses it too: its next update would then overwrite the game's file without a backup.
            if (!string.IsNullOrEmpty(card.InstallPath)
                && !OptiScalerService.FilesListedIn(card.InstallPath).Contains("nvngx_dlss.dll"))
            {
                var dlssPath = Path.Combine(card.InstallPath, "nvngx_dlss.dll");
                var sentinelPath = dlssPath + ".original";
                if (File.Exists(sentinelPath))
                {
                    var sentinelSize = new FileInfo(sentinelPath).Length;
                    if (sentinelSize == 0)
                    {
                        try { File.Delete(dlssPath); } catch (Exception ex) { CrashReporter.Log($"[MainViewModel.UninstallLuma] Failed to delete RHI-deployed nvngx_dlss.dll — {ex.Message}"); }
                        try { File.Delete(sentinelPath); } catch (Exception ex) { CrashReporter.Log($"[MainViewModel.UninstallLuma] Failed to delete DLSS sentinel — {ex.Message}"); }
                        _crashReporter.Log($"[UninstallLuma] Removed RHI-deployed nvngx_dlss.dll from '{card.InstallPath}'");
                    }
                    else
                    {
                        AuxInstallService.SentinelRestore(dlssPath);
                        _crashReporter.Log($"[UninstallLuma] Restored original nvngx_dlss.dll in '{card.InstallPath}'");
                    }
                }
            }

            // If dgVoodoo2 was deployed (DX9 game), ReShade was forced to dxgi.dll.
            // Reinstall ReShade without the force override so it reverts to the
            // correct auto-detected filename (d3d9.dll for DX9 games).
            // InstallReShadeInternalAsync also redeploys reshade.ini with all RHI settings.
            bool wasDgVoodooGame = wasDgVoodoo;
            if (!restoreReShade)
                _crashReporter.Log($"[UninstallLuma] ReShade left as it is for '{card.GameName}' — it's being removed too");
            else if ((wasDgVoodooGame || wasStandalone) && card.IsRsInstalled)
            {
                card.LumaActionMessage = L("Restoring ReShade...");
                _ = InstallReShadeInternalAsync(card, forceFilename: null);
            }
            else if (card.IsRsInstalled)
            {
                // Redeploy a clean reshade.ini — Luma's [Luma] section is gone,
                // restore fresh RHI defaults (hotkeys, screenshot path, peak nits, etc.)
                if (!string.IsNullOrEmpty(card.InstallPath) && GetKeepRsIniUpdated(card.GameName, card.Source ?? ""))
                {
                    try
                    {
                        AuxInstallService.EnsureInisDir();
                        AuxInstallService.MergeRsIni(
                            card.InstallPath,
                            BuildScreenshotSavePath(card.GameName),
                            _settingsViewModel.OverlayHotkey,
                            _settingsViewModel.ScreenshotHotkey,
                            card.GameName);
                        _crashReporter.Log($"[UninstallLuma] Redeployed fresh reshade.ini for '{card.GameName}'");
                    }
                    catch (Exception ex)
                    {
                        _crashReporter.Log($"[UninstallLuma] reshade.ini redeploy failed for '{card.GameName}' — {ex.Message}");
                    }
                }

                // Redeploy globally managed shaders — Luma uninstall deleted the files it
                // tracked but left the reshade-shaders folder empty. SyncGameFolder restores
                // the global shader selection and the .rdxc-managed marker.
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var sel = ResolveShaderSelection(card.GameName, card.ShaderModeOverride, card.Source ?? "");
                        if (sel != null)
                            await _shaderPackService.EnsurePacksAsync(sel);
                        var excl = sel == null ? null : await Task.Run(() =>
                            sel.ToDictionary(id => id, id => _shaderPackService.GetExcludedFiles(id),
                                StringComparer.OrdinalIgnoreCase));
                        if (!string.IsNullOrEmpty(card.InstallPath))
                            _shaderPackService.SyncGameFolder(card.InstallPath, sel, excl);
                        _crashReporter.Log($"[UninstallLuma] Redeployed shaders for '{card.GameName}'");
                    }
                    catch (Exception ex)
                    {
                        _crashReporter.Log($"[UninstallLuma] Shader redeploy failed for '{card.GameName}' — {ex.Message}");
                    }
                });
            }
            // ReShade is managed independently by RHI — do not touch RS status on Luma uninstall.

            // Remove launch args if they were auto-set by Luma install
            if (card.LumaMod?.IsGenericLuma == true
                && _lumaGenericEntries.TryGetValue(card.GameName, out var entry)
                && !string.IsNullOrWhiteSpace(entry.LaunchArgs)
                && _gameNameService.LaunchArgsOverrides.TryGetValue(card.GameName, out var args)
                && string.Equals(args, entry.LaunchArgs, StringComparison.OrdinalIgnoreCase))
            {
                _gameNameService.LaunchArgsOverrides.Remove(card.GameName);
                SaveNameMappings();
                _crashReporter.Log($"[UninstallLuma] Removed auto-set -dx11 launch arg for '{card.GameName}'");
                RequestOverridesPanelRebuild?.Invoke(card);
            }
            else if (card.LumaMod?.IsGenericLuma == true
                && _gameNameService.LaunchArgsOverrides.TryGetValue(card.GameName, out var dualArgs)
                && string.Equals(dualArgs, "-dx11", StringComparison.OrdinalIgnoreCase)
                && card.DetectedApis.Contains(GraphicsApiType.DirectX11)
                && card.DetectedApis.Contains(GraphicsApiType.DirectX12))
            {
                _gameNameService.LaunchArgsOverrides.Remove(card.GameName);
                SaveNameMappings();
                _crashReporter.Log($"[UninstallLuma] Removed auto-set -dx11 for dual-API game '{card.GameName}'");
                RequestOverridesPanelRebuild?.Invoke(card);
            }

            // Remove wiki-scraped Engine.ini keys if they were written on install
            if (card.LumaMod?.IsGenericLuma == true
                && !string.IsNullOrEmpty(card.InstallPath)
                && _lumaGenericEntries.TryGetValue(card.GameName, out var iniEntry)
                && iniEntry.EngineIniKeys.Count > 0)
            {
                try
                {
                    AuxInstallService.RemoveEngineIniCustomKeys(
                        card.InstallPath,
                        iniEntry.EngineIniKeys.Select(k => k.Key),
                        card.EngineIniProjectOverride,
                        card.GameName,
                        card.Source);
                    _gameNameService.LumaTaaEnabled.Remove(card.GameName);
                    SaveNameMappings();
                    _crashReporter.Log($"[UninstallLuma] Removed Engine.ini keys for '{card.GameName}'");
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[UninstallLuma] Engine.ini key removal failed for '{card.GameName}' — {ex.Message}");
                }
            }

            card.NotifyAll();
            card.FadeMessage(m => card.LumaActionMessage = m, card.LumaActionMessage);
        }
        catch (Exception ex)
        {
            card.LumaActionMessage = L("❌ Uninstall failed: {0}", ex.Message);
            _crashReporter.WriteCrashReport("UninstallLuma", ex, note: $"Game: {card.GameName}");
        }
    }

    // ── Install warning helper ───────────────────────────────────────────────────

    /// <summary>
    /// Checks the manifest for a per-game, per-component install warning.
    /// If one exists, shows a dialog. Returns true if install should proceed, false if cancelled.
    /// </summary>
    public async Task<bool> CheckInstallWarningAsync(string gameName, string component)
    {
        string? message = null;
        if (_manifest?.InstallWarnings != null
            && _manifest.InstallWarnings.TryGetValue(gameName, out var warnings)
            && warnings.TryGetValue(component, out var manifestMsg)
            && !string.IsNullOrEmpty(manifestMsg))
        {
            message = manifestMsg;
        }
        else if (component.Equals("luma", StringComparison.OrdinalIgnoreCase))
        {
            // Derive the standard warning for unreleased WIP Luma mods automatically
            var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase));
            if (card?.LumaMod?.Status == "🚧")
                message = L("This is an unreleased WIP Luma mod and may have bugs or incomplete features. Please don't report issues to HDR Den or RHI unless you've been asked to test this mod. Continue with installation?");
        }

        if (string.IsNullOrEmpty(message)) return true;

        try
        {
            Microsoft.UI.Xaml.XamlRoot? xamlRoot = null;
            if (Microsoft.UI.Xaml.Application.Current is App app)
            {
                var field = typeof(App).GetField("_window", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (field?.GetValue(app) is MainWindow mw)
                    xamlRoot = mw.Content?.XamlRoot;
            }
            if (xamlRoot == null) return true;

            // Build content: extract any trailing https:// URL into a HyperlinkButton
            object dialogContent;
            var urlMatch = System.Text.RegularExpressions.Regex.Match(message, @"https?://\S+$");
            if (urlMatch.Success)
            {
                var textPart = message.Substring(0, urlMatch.Index).TrimEnd();
                var url = urlMatch.Value;
                var panel = new Microsoft.UI.Xaml.Controls.StackPanel { Spacing = 10 };
                panel.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
                {
                    Text = textPart,
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                    MaxWidth = 440,
                });
                var link = new Microsoft.UI.Xaml.Controls.HyperlinkButton
                {
                    Content = url.Length > 60 ? url.Substring(0, 57) + "…" : url,
                    NavigateUri = DiscordLinkHelper.LinkTarget(url),
                    Padding = new Microsoft.UI.Xaml.Thickness(0),
                    HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left,
                };
                panel.Children.Add(link);
                dialogContent = panel;
            }
            else
            {
                dialogContent = message;
            }

            var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
            {
                Title = L("⚠ Install Note — {0}", gameName),
                Content = dialogContent,
                PrimaryButtonText = L("Continue"),
                CloseButtonText = L("Cancel"),
                DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary,
                XamlRoot = xamlRoot,
            };

            var result = await DialogService.ShowSafeAsync(dialog);
            return result == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainViewModel.CheckInstallWarningAsync] Dialog failed — {ex.Message}");
            return true; // Proceed on error
        }
    }

    // ── Normal ReShade toggle orchestration ──────────────────────────────────────

    /// <summary>
    /// Toggles a game between addon-enabled ReShade and normal (non-addon) ReShade.
    /// When <paramref name="enable"/> is true: uninstalls existing ReShade (if any),
    /// removes managed addons, persists the flag. Does NOT install normal ReShade.
    /// When false: uninstalls existing ReShade (if any), clears the flag. Does NOT
    /// install addon ReShade. In both cases the user must click "Install ReShade"
    /// to get the correct version installed.
    /// </summary>
    public void SetUseNormalReShade(GameCardViewModel card, bool enable)
    {
        if (RefuseBridgeReShadeChange(card, removeRecordFiles: true)) return;
        if (enable)
        {
            // ── Enable: flag for normal (non-addon) ReShade ───────────────────

            // 1. Uninstall existing addon ReShade (if installed)
            if (card.RsRecord != null)
            {
                try
                {
                    // Remove reshade-shaders folder
                    if (!string.IsNullOrEmpty(card.InstallPath))
                        _shaderPackService.RemoveFromGameFolder(card.InstallPath);

                    _auxInstaller.Uninstall(card.RsRecord);
                    card.RsRecord = null;
                    card.RsInstalledFile = null;
                    card.RsInstalledVersion = null;
                    _crashReporter.Log($"[SetUseNormalReShade] Uninstalled addon RS for '{card.GameName}'");
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[SetUseNormalReShade] Addon RS uninstall failed — {ex.Message}");
                }
            }

            // 2. Remove all managed addon files from game folder
            if (!string.IsNullOrEmpty(card.InstallPath))
            {
                _addonPackService.DeployAddonsForGame(card.GameName, card.InstallPath, card.Is32Bit,
                    useGlobalSet: true, perGameSelection: new List<string>());
            }

            // 2b. Uninstall RenoDX mod (if installed)
            if (card.InstalledRecord != null)
            {
                try { UninstallMod(card); }
                catch (Exception ex) { _crashReporter.Log($"[SetUseNormalReShade] RenoDX uninstall failed — {ex.Message}"); }
            }

            // 2c. Uninstall ReLimiter (if installed)
            if (card.UlStatus == GameStatus.Installed || card.UlStatus == GameStatus.UpdateAvailable)
            {
                try { UninstallUl(card); }
                catch (Exception ex) { _crashReporter.Log($"[SetUseNormalReShade] ReLimiter uninstall failed — {ex.Message}"); }
            }

            // 2d. Uninstall Display Commander (if installed)
            if (card.DcStatus == GameStatus.Installed || card.DcStatus == GameStatus.UpdateAvailable)
            {
                try { UninstallDc(card); }
                catch (Exception ex) { _crashReporter.Log($"[SetUseNormalReShade] Display Commander uninstall failed — {ex.Message}"); }
            }

            // 3. Persist the flag — do NOT install normal ReShade
            _normalReShadeGames.Add(GameKey.FromCard(card.GameName, card.Source).ToKey());
            SaveNameMappings();

            card.UseNormalReShade = true;
            card.RsStatus = GameStatus.NotInstalled;
            card.RsActionMessage = L("Normal ReShade selected — click Install to deploy.");
            card.NotifyAll();
            card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
            _crashReporter.Log($"[SetUseNormalReShade] '{card.GameName}' flagged for normal ReShade (not installed yet)");
        }
        else
        {
            // ── Disable: clear the normal ReShade flag ────────────────────────

            // 1. Uninstall existing normal ReShade (if installed)
            if (card.RsRecord != null)
            {
                try
                {
                    // Remove reshade-shaders folder
                    if (!string.IsNullOrEmpty(card.InstallPath))
                        _shaderPackService.RemoveFromGameFolder(card.InstallPath);

                    _auxInstaller.Uninstall(card.RsRecord);
                    card.RsRecord = null;
                    card.RsInstalledFile = null;
                    card.RsInstalledVersion = null;
                    _crashReporter.Log($"[SetUseNormalReShade] Uninstalled normal RS for '{card.GameName}'");
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[SetUseNormalReShade] Normal RS uninstall failed — {ex.Message}");
                }
            }

            // 2. Clear the flag — do NOT install addon ReShade
            _normalReShadeGames.Remove(GameKey.FromCard(card.GameName, card.Source).ToKey());
            SaveNameMappings();

            card.UseNormalReShade = false;
            card.RsStatus = GameStatus.NotInstalled;
            card.RsActionMessage = L("Addon ReShade selected — click Install to deploy.");
            card.NotifyAll();
            card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
            _crashReporter.Log($"[SetUseNormalReShade] '{card.GameName}' flagged for addon ReShade (not installed yet)");
        }
    }
}
