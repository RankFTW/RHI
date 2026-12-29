using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Owns batch update workflows: UpdateAllRenoDxAsync, UpdateAllReShadeAsync,
/// CheckForUpdatesAsync, CheckAuxUpdate.
/// Extracted from MainViewModel per Requirement 1.3.
/// </summary>
public class UpdateOrchestrationService : IUpdateOrchestrationService
{
    private readonly IModInstallService _installer;
    private readonly IAuxInstallService _auxInstaller;
    private readonly ICrashReporter _crashReporter;
    private readonly IAuxFileService _auxFileService;
    private readonly IREFrameworkService _refService;
    private readonly ILumaService _lumaService;
    private readonly HttpClient _http;
    private readonly IGyro4AllService? _gyro4All;

    public UpdateOrchestrationService(
        IModInstallService installer,
        IAuxInstallService auxInstaller,
        ICrashReporter crashReporter,
        IAuxFileService auxFileService,
        IREFrameworkService refService,
        ILumaService lumaService,
        HttpClient http,
        IGyro4AllService? gyro4All = null)
    {
        _gyro4All = gyro4All;
        _installer = installer;
        _auxInstaller = auxInstaller;
        _crashReporter = crashReporter;
        _auxFileService = auxFileService;
        _refService = refService;
        _lumaService = lumaService;
        _http = http;
    }

    /// <summary>
    /// Returns the set of cards eligible for batch update operations.
    /// Eligibility: card must not be hidden and must have a valid install path.
    /// DLL override games ARE eligible — the update methods resolve custom filenames.
    /// </summary>
    public IEnumerable<GameCardViewModel> UpdateAllEligible(IReadOnlyList<GameCardViewModel> allCards) =>
        allCards.Where(c => !c.IsHidden
                          && !string.IsNullOrEmpty(c.InstallPath)
                          && FolderExistsOrLog(c));

    // Paths already reported, so a missing folder is logged once per session, not on every pass.
    private static readonly HashSet<string> _missingFolderLogged = new(StringComparer.OrdinalIgnoreCase);

    private static bool FolderExistsOrLog(GameCardViewModel card)
    {
        if (Directory.Exists(card.InstallPath)) return true;
        bool firstTime;
        lock (_missingFolderLogged) firstTime = _missingFolderLogged.Add(card.InstallPath);
        if (firstTime)
            CrashReporter.Log($"[UpdateOrchestrationService.UpdateAllEligible] Skipping '{card.GameName}' ({card.Source}): game folder not found, game was probably updated or moved (Refresh finds it) — '{card.InstallPath}'");
        return false;
    }

    /// <summary>Set by MainViewModel: re-applies the Source engine mod's DXVK proxy setup after its addon updates.</summary>
    public static Func<GameCardViewModel, Task>? AfterSourceAddonUpdate { get; set; }

    public async Task<IReadOnlyList<GameCardViewModel>> UpdateAllRenoDxAsync(
        IReadOnlyList<GameCardViewModel> allCards,
        IDllOverrideService dllOverrideService,
        Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue,
        Action? saveLibrary,
        Action notifyUpdateState)
    {
        var completed = new List<GameCardViewModel>();
        var targets = UpdateAllEligible(allCards)
            .Where(c => !c.IsExternalOnly && !c.ExcludeFromUpdateAllRenoDx)
            .Where(c => c.Status == GameStatus.UpdateAvailable)
            .Where(c => c.Mod?.SnapshotUrl != null)
            .Where(c => !c.IsEmulator) // Emulator cards handled separately below
            .ToList();

        foreach (var card in targets)
        {
            card.IsInstalling  = true;
            card.ActionMessage = L("Updating...");

            string? originalSnapshotUrl = card.Mod!.SnapshotUrl;
            bool swappedTo32 = card.Is32Bit && card.Mod.SnapshotUrl32 != null;
            if (swappedTo32)
                card.Mod.SnapshotUrl = card.Mod.SnapshotUrl32;

            try
            {
                var progress = new Progress<(string msg, double pct)>(p =>
                    dispatcherQueue?.TryEnqueue(() =>
                    {
                        card.ActionMessage   = p.msg;
                        card.InstallProgress = p.pct;
                    }));
                var record = await _installer.InstallAsync(card.Mod!, card.InstallPath, progress, card.GameName, card.Source).ConfigureAwait(false);

                // Source engine mod: refresh its DXVK proxy setup (and Garry's Mod's second addon)
                if (card.Mod?.IsGenericSource == true && AfterSourceAddonUpdate != null)
                    await AfterSourceAddonUpdate(card).ConfigureAwait(false);

                // Preserve per-game Engine.ini toggle state from the previous record
                if (card.InstalledRecord != null)
                {
                    record.EngineIniHdr = card.InstalledRecord.EngineIniHdr;
                    record.EngineIniLut = card.InstalledRecord.EngineIniLut;
                    _installer.SaveRecordPublic(record);
                }

                // Apply [renodx] Native HDR settings for UE-Extended games
                // UE4: Set_Path=1 (SDR upgrade path), UE5: Set_Path=0 (native HDR path)
                if (card.UseUeExtended)
                {
                    bool isUe4 = card.EngineHint?.Contains("Unreal Engine 4") == true;
                    AuxInstallService.ApplyRenoDxNativeHdrSettings(card.InstallPath, usesSdrPath: isUe4);
                }

                // Pre-populate [renodx] key placeholders for generic UE/Unity addons (addon fills values on first launch)
                if (!card.UseUeExtended && card.EngineHint?.Contains("Unreal") == true)
                    AuxInstallService.ApplyRenodxKeyPlaceholders(card.InstallPath, "Unreal");
                else if (!card.UseUeExtended && card.EngineHint?.Contains("Unity") == true)
                {
                    AuxInstallService.ApplyRenodxKeyPlaceholders(card.InstallPath, "Unity");

                    // Apply per-game DB upgrades on top of the placeholders
                    if (AuxInstallService.GlobalUnityEntries.TryGetValue(card.GameName, out var unityEntry))
                    {
                        var upgrades = unityEntry.ParsedUpgrades;
                        if (upgrades.Count > 0)
                        {
                            AuxInstallService.ApplyUnityRenodxUpgrades(card.InstallPath, upgrades);
                            CrashReporter.Log($"[UpdateOrchestrationService] Unity DB upgrades applied for '{card.GameName}': {upgrades.Count} key(s)");
                        }
                    }
                }

                // Apply per-game [renodx] INI overrides from manifest
                if (AuxInstallService.GlobalManifest?.RenodxIniOverrides != null
                    && AuxInstallService.GlobalManifest.RenodxIniOverrides.TryGetValue(card.GameName, out var iniOverrides))
                    AuxInstallService.ApplyRenodxIniOverrides(card.InstallPath, iniOverrides);

                // Deploy Engine.ini HDR settings for UE-Extended games
                // Priority: ueExtendedCompatibility entry > UE4 detection > default (deploy for UE5)
                bool isUe4Update = card.EngineHint?.Contains("Unreal Engine 4") == true;
                var compatUpdate = AuxInstallService.GlobalManifest?.UeExtendedCompatibility
                    ?.TryGetValue(card.GameName, out var ceu) == true ? ceu : null;
                bool deployHdrUpdate = compatUpdate?.Hdr ?? !isUe4Update;
                bool deployLutUpdate = compatUpdate?.Lut ?? true;

                string? engineIniFilenameUpdate = null;
                AuxInstallService.GlobalManifest?.EngineIniFiles?.TryGetValue(card.GameName, out engineIniFilenameUpdate);

                if (card.UseUeExtended && !string.IsNullOrEmpty(engineIniFilenameUpdate))
                    await AuxInstallService.ApplyEngineIniFromFileAsync(_http, engineIniFilenameUpdate, card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source).ConfigureAwait(false);
                else if (card.UseUeExtended && card.InstalledRecord?.EngineIniHdr != false && deployHdrUpdate)
                    AuxInstallService.ApplyEngineIniHdrSettings(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);

                // Deploy r.LUT.UpdateEveryFrame=1 (skip if user disabled, compat entry says no, or custom Engine.ini file is in use)
                if (card.EngineHint?.Contains("Unreal") == true && card.InstalledRecord?.EngineIniLut != false && deployLutUpdate
                    && string.IsNullOrEmpty(engineIniFilenameUpdate))
                    AuxInstallService.ApplyEngineIniLutSetting(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);

                completed.Add(card);
                dispatcherQueue?.TryEnqueue(() =>
                {
                    card.InstalledRecord        = record;
                    card.InstalledAddonFileName = record.AddonFileName;
                    card.RdxInstalledVersion    = AuxInstallService.ReadInstalledVersion(record.InstallPath, record.AddonFileName);
                    card.Status                 = GameStatus.Installed;
                    var replacedNote = MainViewModel.ReplacedAddonMessage(record);
                    card.ActionMessage          = replacedNote ?? L("✅ Updated!");
                    card.NotifyAll();
                    card.FadeMessage(m => card.ActionMessage = m, card.ActionMessage, replacedNote != null ? 12000 : 4000);
                });
            }
            catch (Exception ex)
            {
                card.ActionMessage = L("❌ Failed: {0}", ex.Message);
                _crashReporter.Log($"[UpdateOrchestrationService.UpdateAllRenoDxAsync] '{card.GameName}' failed — {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                dispatcherQueue?.TryEnqueue(() =>
                {
                    card.IsInstalling = false;
                    if (swappedTo32 && card.Mod != null && originalSnapshotUrl != null)
                        card.Mod.SnapshotUrl = originalSnapshotUrl;
                });
            }
        }

        if (completed.Count > 0 && saveLibrary != null) dispatcherQueue?.TryEnqueue(() => saveLibrary());
        dispatcherQueue?.TryEnqueue(() => notifyUpdateState());
        return completed;
    }

    /// <summary>
    /// True when ReShade's own file name in this game holds a file that's neither ReShade nor known to RHI.
    /// Update All skips those (the game's Install button asks first). A name another RHI component holds
    /// is not "unknown": the install refuses it and says who uses it.
    /// </summary>
    internal static bool HasUnknownFileAt(string gameName, string installPath, string destName) =>
        AuxInstallService.IsForeignForReShade(Path.Combine(installPath, destName))
        && AuxInstallService.ReShadeTargetBlockedReason(gameName, installPath, destName) == null;

    public async Task UpdateAllReShadeAsync(
        IReadOnlyList<GameCardViewModel> allCards,
        IDllOverrideService dllOverrideService,
        Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue,
        Action notifyUpdateState,
        Func<string, string, string?, IEnumerable<string>?>? shaderResolver = null,
        Func<string, ManifestDllNames?>? manifestDllResolver = null,
        Func<string, string?, string>? channelResolver = null,
        Func<string, string, bool>? keepRsIniUpdatedResolver = null)
    {
        // ── DX proxy games (per-game DLL) ─────────────────────────────────────
        var targets = UpdateAllEligible(allCards)
            .Where(c => !c.ExcludeFromUpdateAllReShade)
            .Where(c => c.RsStatus == GameStatus.Installed || c.RsStatus == GameStatus.UpdateAvailable)
            .Where(c => !c.RequiresVulkanInstall) // Vulkan games handled separately below
            .Where(c => !c.IsLumaMode) // Luma games use an older ReShade version — skip global updates
            .Where(c => !AuxInstallService.HasBridgeReShade(c.InstallPath))
            .ToList();

        foreach (var card in targets)
        {
            var userRs = card.DllOverrideEnabled
                ? dllOverrideService.GetDllOverride(card.GameName)?.ReShadeFileName
                : null;
            var manifestRs = dllOverrideService.ManifestDllOverrideOptOuts.Contains(card.GameName)
                ? null : manifestDllResolver?.Invoke(card.GameName)?.ReShade;
            var rsOverride = MainViewModel.ReShadeHostName(card, userRs, manifestRs);
            if (rsOverride == null)
            {
                dispatcherQueue?.TryEnqueue(() => card.RsActionMessage = L("Choose another DLL name for ReShade."));
                continue;
            }
            // Only the file name ReShade uses in this game matters: dxgi.dll can be standalone Luma or the
            // ASI Loader, with ReShade beside it as ReShade64.dll / ReShade32.dll / ReShade64.asi.
            var destName = _auxInstaller.ResolveReShadeDestName(card.GameName, card.InstallPath, rsOverride, card.Is32Bit, card.Source);
            if (HasUnknownFileAt(card.GameName, card.InstallPath, destName))
            {
                _crashReporter.Log($"[UpdateOrchestrationService.UpdateAllReShade] Skipping {card.GameName} — foreign {destName} detected");
                dispatcherQueue?.TryEnqueue(() => card.RsActionMessage = L("⚠ Skipped — unknown {0} found.", destName));
                continue;
            }

            card.RsIsInstalling  = true;
            card.RsActionMessage = L("Updating...");
            try
            {
                var progress = new Progress<(string msg, double pct)>(p =>
                    dispatcherQueue?.TryEnqueue(() =>
                    {
                        card.RsActionMessage = p.msg;
                        card.RsProgress      = p.pct;
                    }));
                var resolvedChannel = channelResolver?.Invoke(card.GameName, card.Source) ?? AuxInstallService.ChannelStable;
                // No Addons installs the latest build without add-ons, unless the channel is a legacy version without them
                var effectiveChannel = card.UseNormalReShade && !AuxInstallService.IsLegacyNoAddonChannel(resolvedChannel) ? null : resolvedChannel;
                var record = await _auxInstaller.InstallReShadeAsync(
                    card.GameName, card.InstallPath,
                    shaderModeOverride: card.ShaderModeOverride,
                    use32Bit:       card.Is32Bit,
                    filenameOverride: rsOverride,
                    selectedPackIds: shaderResolver?.Invoke(card.GameName, card.Source ?? "", card.ShaderModeOverride),
                    progress:       progress,
                    useNormalReShade: card.UseNormalReShade,
                    channel: effectiveChannel,
                    store: card.Source,
                    mergeIni: keepRsIniUpdatedResolver == null || keepRsIniUpdatedResolver(card.GameName, card.Source ?? "")).ConfigureAwait(false);
                dispatcherQueue?.TryEnqueue(() =>
                {
                    card.RsRecord           = record;
                    card.RsInstalledFile    = record.InstalledAs;
                    card.RsInstalledVersion = _auxFileService.ReadInstalledVersion(record.InstallPath, record.InstalledAs);
                    card.RsStatus           = GameStatus.Installed;
                    card.RsActionMessage    = L("✅ Updated!");
                    card.NotifyAll();
                    card.FadeMessage(m => card.RsActionMessage = m, card.RsActionMessage);
                });
            }
            catch (FileNotFoundException ex)
            {
                // Expected when the game uses the Custom channel and its DLL was removed from the Custom folder.
                dispatcherQueue?.TryEnqueue(() => card.RsActionMessage = L("❌ ReShade DLL not found — see Custom ReShade folder"));
                _crashReporter.Log($"[UpdateOrchestrationService.UpdateAllReShade] Skipped '{card.GameName}' — {ex.Message.Replace('\n', ' ')}");
            }
            catch (ReShadeInstallRefusedException ex)
            {
                // Name held by another RHI component, or a foreign DLL that can't be backed up: nothing changed
                _crashReporter.Log($"[UpdateOrchestrationService.UpdateAllReShade] Skipped '{card.GameName}' — {ex.Message}");
                dispatcherQueue?.TryEnqueue(() => card.RsActionMessage = L("Skipped: {0}", ex.Message));
            }
            catch (Exception ex)
            {
                card.RsActionMessage = L("❌ Failed: {0}", ex.Message);
                _crashReporter.WriteCrashReport("UpdateAllReShade", ex, note: $"Game: {card.GameName}");
            }
            finally { dispatcherQueue?.TryEnqueue(() => card.RsIsInstalling = false); }
        }

        // ── Vulkan games (global layer DLL) ───────────────────────────────────
        // Only users of the shared Vulkan layer can opt it out of the update.
        // Bridge's private layer must neither select nor veto the shared build.
        var allVulkanInstalled = UpdateAllEligible(allCards)
            .Where(c => c.RequiresVulkanInstall)
            .Where(c => c.RsStatus == GameStatus.Installed || c.RsStatus == GameStatus.UpdateAvailable)
            .Where(c => !c.IsLumaMode)
            .Where(c => !AuxInstallService.HasBridgeReShade(c.InstallPath))
            .ToList();

        bool anyVulkanExcluded = allVulkanInstalled.Any(c => c.ExcludeFromUpdateAllReShade);
        var vulkanTargets = anyVulkanExcluded
            ? new List<GameCardViewModel>()
            : allVulkanInstalled;

        if (vulkanTargets.Count > 0)
        {
            // Update the global Vulkan layer DLLs (copy from staging)
            // Determine effective Vulkan channel: per-game override (if any Vulkan game has one) or global
            var effectiveVulkanChannel = VulkanLayerService.ResolveLayerChannel(
                vulkanTargets.Select(c => channelResolver?.Invoke(c.GameName, c.Source)));

            // Copy the staged build for that channel over the layer DLLs when the contents differ
            // (Stable and Nightly can be the same size, so size alone isn't enough).
            _crashReporter.Log($"[UpdateOrchestrationService.UpdateAllReShade] Vulkan layer channel: {effectiveVulkanChannel}");
            bool layerUpdated = await Task.Run(() => VulkanLayerService.SyncLayerToChannel(effectiveVulkanChannel)).ConfigureAwait(false);
            // Still the old build: a Vulkan game has it open, or the administrator prompt was declined
            bool layerStuck = await Task.Run(() => VulkanLayerService.IsLayerOutdated(effectiveVulkanChannel)).ConfigureAwait(false);

            // Update each Vulkan game's reshade.ini and status
            foreach (var vCard in vulkanTargets)
            {
                if (AuxInstallService.HasBridgeReShade(vCard.InstallPath)) continue;
                vCard.RsIsInstalling = true;
                vCard.RsActionMessage = L("Updating Vulkan ReShade...");
                try
                {
                    if (keepRsIniUpdatedResolver == null || keepRsIniUpdatedResolver(vCard.GameName, vCard.Source ?? ""))
                        AuxInstallService.MergeRsVulkanIni(vCard.InstallPath, vCard.GameName);

                    var vulkanVersion = AuxInstallService.ReadInstalledVersion(
                        VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName);
                    dispatcherQueue?.TryEnqueue(() =>
                    {
                        vCard.RsInstalledVersion = vulkanVersion;
                        vCard.SetVulkanLayerInstalledVersion(vulkanVersion);
                        if (!layerStuck) vCard.RsStatus = GameStatus.Installed; // else the update stays marked
                        vCard.RsActionMessage = layerStuck ? L(VulkanLayerService.LayerNotReplacedMessage)
                            : layerUpdated ? L("✅ Updated!") : L("✅ Up to date");
                        vCard.NotifyAll();
                        if (!layerStuck) vCard.FadeMessage(m => vCard.RsActionMessage = m, vCard.RsActionMessage);
                    });
                }
                catch (Exception ex)
                {
                    vCard.RsActionMessage = L("❌ Failed: {0}", ex.Message);
                    _crashReporter.WriteCrashReport("UpdateAllReShade.Vulkan", ex, note: $"Game: {vCard.GameName}");
                }
                finally { dispatcherQueue?.TryEnqueue(() => vCard.RsIsInstalling = false); }
            }
        }

        dispatcherQueue?.TryEnqueue(() => notifyUpdateState());
    }

    public async Task UpdateAllREFrameworkAsync(
        IReadOnlyList<GameCardViewModel> allCards,
        Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue,
        Action notifyUpdateState)
    {
        var targets = UpdateAllEligible(allCards)
            .Where(c => !c.ExcludeFromUpdateAllRef)
            .Where(c => c.IsREEngineGame && c.RefStatus == GameStatus.UpdateAvailable)
            .ToList();

        foreach (var card in targets)
        {
            card.RefIsInstalling = true;
            card.RefActionMessage = L("Updating...");
            try
            {
                var progress = new Progress<(string msg, double pct)>(p =>
                    dispatcherQueue?.TryEnqueue(() =>
                    {
                        card.RefActionMessage = p.msg;
                        card.RefProgress = p.pct;
                    }));
                var record = await _refService.InstallAsync(card.GameName, card.InstallPath, progress, card.Source).ConfigureAwait(false);
                dispatcherQueue?.TryEnqueue(() =>
                {
                    card.RefRecord = record;
                    card.RefInstalledVersion = record.InstalledVersion;
                    card.RefStatus = GameStatus.Installed;
                    card.RefActionMessage = L("✅ Updated!");
                    card.NotifyAll();
                    card.FadeMessage(m => card.RefActionMessage = m, card.RefActionMessage);
                });
            }
            catch (Exception ex)
            {
                card.RefActionMessage = L("❌ Failed: {0}", ex.Message);
                _crashReporter.WriteCrashReport("UpdateAllREFramework", ex, note: $"Game: {card.GameName}");
            }
            finally { dispatcherQueue?.TryEnqueue(() => card.RefIsInstalling = false); }
        }

        dispatcherQueue?.TryEnqueue(() => notifyUpdateState());
    }

    /// <summary>Updates Gyro4All on cards whose check found a newer release (same DLL name, overwrite extract).</summary>
    public async Task UpdateAllGyro4AllAsync(
        IReadOnlyList<GameCardViewModel> allCards,
        Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue,
        Action notifyUpdateState)
    {
        if (_gyro4All == null) return;
        var targets = UpdateAllEligible(allCards)
            .Where(c => c.Gyro4AllRecord != null && c.Gyro4AllUpdateAvailable && !c.Gyro4AllIsInstalling)
            .ToList();

        foreach (var card in targets)
        {
            var old = card.Gyro4AllRecord!;
            dispatcherQueue?.TryEnqueue(() => { card.Gyro4AllIsInstalling = true; card.Gyro4AllActionMessage = L("Updating..."); });
            try
            {
                var record = await _gyro4All.InstallAsync(card.GameName, card.InstallPath, old.DllName, old.Is32Bit, null, card.Source).ConfigureAwait(false);
                dispatcherQueue?.TryEnqueue(() =>
                {
                    card.Gyro4AllRecord = record;
                    card.Gyro4AllUpdateAvailable = false;
                    card.Gyro4AllActionMessage = "";
                    card.NotifyAll();
                });
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                _crashReporter.Log($"[UpdateOrchestrationService.UpdateAllGyro4AllAsync] '{card.GameName}' failed — {ex.Message}");
                dispatcherQueue?.TryEnqueue(() => card.Gyro4AllActionMessage = L("Update failed: {0}", ex.Message));
            }
            finally { dispatcherQueue?.TryEnqueue(() => card.Gyro4AllIsInstalling = false); }
        }

        dispatcherQueue?.TryEnqueue(() => notifyUpdateState());
    }

    public async Task<bool> UpdateAllDofFixAsync(
        IReadOnlyList<GameCardViewModel> allCards,
        DofFixService dofFixService,
        Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue,
        Action notifyUpdateState)
    {
        bool updated = false;
        var targets = UpdateAllEligible(allCards)
            .Where(c => !c.ExcludeFromUpdateAllDofFix)
            .Where(c => c.IsDofFixEligible && c.DofFixStatus == GameStatus.UpdateAvailable)
            .ToList();

        foreach (var card in targets)
        {
            card.DofFixIsInstalling = true;
            card.DofFixActionMessage = L("Updating...");
            try
            {
                var progress = new Progress<(string msg, double pct)>(p =>
                    dispatcherQueue?.TryEnqueue(() =>
                    {
                        card.DofFixActionMessage = p.msg;
                        card.DofFixProgress = p.pct;
                    }));
                var deployed = await dofFixService.InstallAsync(card.InstallPath, progress, update: true).ConfigureAwait(false);
                updated |= deployed.Success;
                dispatcherQueue?.TryEnqueue(() =>
                {
                    if (deployed.Success)
                    {
                        card.DofFixInstalledVersion = deployed.Version;
                        card.DofFixStatus = GameStatus.Installed;
                        card.DofFixActionMessage = L("✅ Updated!");
                        card.NotifyAll();
                        card.FadeMessage(m => card.DofFixActionMessage = m, card.DofFixActionMessage);
                    }
                    else
                    {
                        card.DofFixActionMessage = L("❌ Update failed");
                    }
                });
            }
            catch (Exception ex)
            {
                card.DofFixActionMessage = L("❌ Failed: {0}", ex.Message);
                _crashReporter.WriteCrashReport("UpdateAllDofFix", ex, note: $"Game: {card.GameName}");
            }
            finally { dispatcherQueue?.TryEnqueue(() => card.DofFixIsInstalling = false); }
        }

        dispatcherQueue?.TryEnqueue(() => notifyUpdateState());
        return updated;
    }

    public async Task CheckForUpdatesAsync(
        List<GameCardViewModel> cards,
        List<InstalledModRecord> records,
        List<AuxInstalledRecord> auxRecords,
        Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue,
        Action notifyUpdateState,
        bool skipRdx = false,
        bool skipRs = false,
        bool skipRef = false,
        bool skipLuma = false,
        Func<string, string?, string?>? vulkanChannelResolver = null)
    {
        _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] {cards.Count} total cards (skipRdx={skipRdx}, skipRs={skipRs}, skipRef={skipRef}, skipLuma={skipLuma})");

        if (!skipRdx)
        {
        var installed = cards
            .Where(c => c.Status == GameStatus.Installed
                     && !c.IsExternalOnly
                     && c.Mod?.SnapshotUrl != null
                     && c.InstalledRecord?.SnapshotUrl != null)
            .ToList();

        _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] {installed.Count} RenoDX mods to check");

        // Deduplicate: group by resolved URL so each unique addon is only downloaded once.
        // Games sharing the same snapshot URL (e.g. all generic Unity games) are checked together.
        var groupedByUrl = installed.GroupBy(c => ModInstallService.ResolveSnapshotUrlPublic(c.InstalledRecord!.SnapshotUrl!),
            StringComparer.OrdinalIgnoreCase);

        using var rdxGate = new SemaphoreSlim(6, 6);
        var tasks = groupedByUrl.Select(async group =>
        {
            await rdxGate.WaitAsync().ConfigureAwait(false);
            try
            {
                var resolvedUrl = group.Key;
                var firstCard = group.First();
                var firstRecord = firstCard.InstalledRecord!;

                bool updateAvailable;
                try
                {
                    updateAvailable = await _installer.CheckForUpdateAsync(firstRecord).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Update check failed for URL '{resolvedUrl}' (representative: '{firstCard.GameName}') — {ex.Message}");
                    return;
                }

                if (updateAvailable)
                {
                    // Apply result to ALL games sharing this URL (single batched DB write instead of N fsyncs)
                    try { _installer.SaveRecordsBatch(group.Select(c => c.InstalledRecord!)); }
                    catch (Exception ex) { _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Failed to save records for '{resolvedUrl}' — {ex.Message}"); }
                    foreach (var card in group)
                        dispatcherQueue?.TryEnqueue(() => { card.Status = GameStatus.UpdateAvailable; });
                    _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Update detected for '{resolvedUrl}' — {group.Count()} game(s) flagged");
                }
            }
            finally { rdxGate.Release(); }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        _crashReporter.Log("[UpdateOrchestrationService.CheckForUpdatesAsync] RenoDX mod checks complete");
        }

        if (!skipRs)
        {
        var auxInstalled = cards
            .Where(c => c.RsStatus == GameStatus.Installed)
            .Where(c => !c.IsLumaMode) // Luma games bundle their own ReShade — skip update check
            .Where(c => !c.RequiresVulkanInstall) // Vulkan games use a global layer — handled separately in UpdateAllReShade
            .Where(c => c.OsStatus != GameStatus.Installed) // OptiScaler deploys as dxgi.dll — size check gives false positive
            .ToList();

        _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] {auxInstalled.Count} aux (RS) cards to check");
        // One line per card only when something is off (no record) or with verbose logging
        foreach (var c in auxInstalled.Where(c => c.RsRecord == null || CrashReporter.VerboseLogging))
            _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Aux check: {c.GameName} RS={c.RsStatus} RsRec={c.RsRecord != null}");

        using var auxGate = new SemaphoreSlim(6, 6);
        var auxTasks = auxInstalled.Select(async card =>
        {
            if (card.RsRecord == null) return;
            await auxGate.WaitAsync().ConfigureAwait(false);
            try { await CheckAuxUpdate(card, card.RsRecord, isRs: true, dispatcherQueue).ConfigureAwait(false); }
            finally { auxGate.Release(); }
        });

        await Task.WhenAll(auxTasks).ConfigureAwait(false);

        // Vulkan games share one layer DLL: it's outdated when it differs from the staged
        // Stable / Nightly build (legacy and Custom picks are fixed versions, never flagged).
        try
        {
            var vulkanInstalled = cards
                .Where(c => c.RequiresVulkanInstall && c.RsStatus == GameStatus.Installed && !c.IsLumaMode)
                .ToList();
            if (vulkanInstalled.Count > 0)
            {
                var vChannel = VulkanLayerService.ResolveLayerChannel(
                    vulkanInstalled.Select(c => vulkanChannelResolver?.Invoke(c.GameName, c.Source)));
                bool checkable = string.Equals(vChannel, AuxInstallService.ChannelStable, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(vChannel, AuxInstallService.ChannelNightly, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(vChannel, AuxInstallService.ChannelAsync, StringComparison.OrdinalIgnoreCase);
                bool outdated = checkable && await Task.Run(() => VulkanLayerService.IsLayerOutdated(vChannel)).ConfigureAwait(false);
                _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Vulkan layer ({vulkanInstalled.Count} games, channel={vChannel}): {(outdated ? "update available" : checkable ? "up to date" : "fixed version, not checked")}");
                if (outdated)
                    dispatcherQueue?.TryEnqueue(() =>
                    {
                        foreach (var c in vulkanInstalled) c.RsStatus = GameStatus.UpdateAvailable;
                        notifyUpdateState();
                    });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Vulkan layer check failed — {ex.Message}");
        }

        _crashReporter.Log("[UpdateOrchestrationService.CheckForUpdatesAsync] All checks complete");
        }

        // ── RE Framework update check ─────────────────────────────────────────
        if (!skipRef)
        {
        try
        {
            var refInstalled = cards
                .Where(c => c.IsREEngineGame && c.IsRefInstalled && c.RefRecord != null)
                .ToList();

            _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] {refInstalled.Count} REF cards to check");

            if (refInstalled.Count > 0)
            {
                // Find the highest installed standard version for the update check.
                // Using the newest avoids false positives from stale records on games
                // the user hasn't reinstalled since an older update.
                var standardCard = refInstalled
                    .Where(c => !string.Equals(c.RefRecord!.InstalledVersion, "PD-Upscaler", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(c => c.RefRecord!.InstalledVersion, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();

                if (standardCard != null)
                {
                    var firstVersion = standardCard.RefRecord!.InstalledVersion;
                    _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] REF version check using '{standardCard.GameName}' installed={firstVersion}");
                    var refUpdateAvailable = await _refService.CheckForUpdateAsync(firstVersion).ConfigureAwait(false);

                    if (refUpdateAvailable)
                    {
                        dispatcherQueue?.TryEnqueue(() =>
                        {
                            // Only flag standard REF cards as needing update, not PD-Upscaler ones
                            foreach (var card in refInstalled)
                            {
                                if (!string.Equals(card.RefRecord!.InstalledVersion, "PD-Upscaler", StringComparison.OrdinalIgnoreCase))
                                    card.RefStatus = GameStatus.UpdateAvailable;
                            }
                        });
                    }
                    else
                    {
                        // Up to date — sync card display version from the live GitHub tag
                        // so the card shows the actual installed build even if the tracking
                        // record is stale (e.g. REF updated outside RHI).
                        var latestTag = await _refService.GetLatestVersionAsync().ConfigureAwait(false);
                        // Not when the author's latest is older (a pulled release held by PulledReleases): the
                        // games still have the newer build, and syncing would make the older one look installed
                        if (latestTag != null && !ReleaseVersions.IsOlder(latestTag, firstVersion))
                        {
                            if (!string.Equals(latestTag, firstVersion, StringComparison.OrdinalIgnoreCase))
                                _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] REF tracking record stale ({firstVersion} → {latestTag}), syncing display version");
                            // Always persist so Refresh also shows the correct version
                            _refService.SyncInstalledVersion(latestTag);
                            dispatcherQueue?.TryEnqueue(() =>
                            {
                                foreach (var card in refInstalled)
                                {
                                    if (card.RefRecord != null &&
                                        !string.Equals(card.RefRecord.InstalledVersion, "PD-Upscaler", StringComparison.OrdinalIgnoreCase))
                                    {
                                        card.RefRecord.InstalledVersion = latestTag;
                                        card.RefInstalledVersion = latestTag;
                                    }
                                }
                            });
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] REF update check failed — {ex.Message}");
        }
        }

        // ── Gyro4All update check (one releases/latest call, only when a game has it) ──
        try
        {
            var gyroInstalled = _gyro4All == null ? new List<GameCardViewModel>()
                : cards.Where(c => c.Gyro4AllRecord != null).ToList();
            if (gyroInstalled.Count > 0)
            {
                var latest = await _gyro4All!.GetLatestVersionAsync().ConfigureAwait(false);
                if (latest != null)
                {
                    dispatcherQueue?.TryEnqueue(() =>
                    {
                        foreach (var card in gyroInstalled)
                        {
                            if (card.Gyro4AllRecord == null) continue;
                            card.Gyro4AllLatestVersion = latest;
                            card.Gyro4AllUpdateAvailable = _gyro4All.IsUpdateAvailable(card.Gyro4AllRecord.InstalledVersion, latest);
                        }
                    });
                    _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Gyro4All: {gyroInstalled.Count} card(s) checked against {latest}");
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Gyro4All update check failed — {ex.Message}");
        }

        // ── Luma update check ─────────────────────────────────────────────────
        if (!skipLuma)
        try
        {
            var lumaInstalled = cards
                .Where(c => c.LumaRecord != null && c.LumaRecord.InstalledBuildNumber > 0)
                // The GitHub build number only applies to mods RHI can download from GitHub.
                // Mods the wiki lists as Nexus-only or Discord-only are not checked against GitHub builds.
                .Where(c => !c.LumaIsExternalOnly)
                .ToList();

            // Clear a purple badge an earlier GitHub check left on mods that are now Nexus-only or Discord-only;
            // the Nexus check that runs after this sets it again if Nexus has a newer file.
            foreach (var card in cards.Where(c => c.LumaStatus == GameStatus.UpdateAvailable
                && c.LumaRecord?.InstalledBuildNumber > 0 && c.LumaRecord.NexusFileId == null
                && c.LumaIsExternalOnly))
            {
                var stale = card;
                dispatcherQueue?.TryEnqueue(() => { stale.LumaStatus = GameStatus.Installed; });
            }

            if (lumaInstalled.Count > 0)
            {
                _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] {lumaInstalled.Count} Luma cards to check");

                // Single API call — all Luma mods share the same release
                var latestBuild = await _lumaService.GetLatestBuildNumberAsync().ConfigureAwait(false);
                if (latestBuild > 0)
                {
                    foreach (var card in lumaInstalled)
                    {
                        if (latestBuild > card.LumaRecord!.InstalledBuildNumber)
                        {
                            dispatcherQueue?.TryEnqueue(() => { card.LumaStatus = GameStatus.UpdateAvailable; });
                        }
                        else if (card.LumaStatus == GameStatus.UpdateAvailable)
                        {
                            // Clear stale update status from previous snapshot
                            dispatcherQueue?.TryEnqueue(() => { card.LumaStatus = GameStatus.Installed; });
                        }
                    }
                }

                _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Luma check complete (latest build: {latestBuild})");
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[UpdateOrchestrationService.CheckForUpdatesAsync] Luma update check failed — {ex.Message}");
        }

        dispatcherQueue?.TryEnqueue(() => notifyUpdateState());
    }

    private async Task CheckAuxUpdate(GameCardViewModel card, AuxInstalledRecord record, bool isRs,
        Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue)
    {
        try
        {
            bool upd;
            if (isRs && record.SourceUrl == null)
            {
                upd = _auxFileService.CheckReShadeUpdateLocal(record);
            }
            else
            {
                upd = await _auxInstaller.CheckForUpdateAsync(record).ConfigureAwait(false);
            }
            if (upd)
                dispatcherQueue?.TryEnqueue(() =>
                {
                    card.RsStatus = GameStatus.UpdateAvailable;
                });
        }
        catch (Exception ex) { _crashReporter.Log($"[UpdateOrchestrationService.CheckAuxUpdate] Aux update check failed for '{card.GameName}' ({record.AddonType}) — {ex.Message}"); }
    }
}
