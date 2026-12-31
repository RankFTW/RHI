using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class OptiScalerService
{
    // ── Install / Uninstall / Update ──────────────────────────────────────────

    /// <inheritdoc />
    /// <summary>
    /// Returns the path to the bundled OptiScaler INI template that matches
    /// the current GPU type and DLSS input settings.
    /// </summary>
    public static string GetBundledIniPath(string gpuType, bool dlssInputs, string variant = "Stable")
    {
        var suffix = IniSuffix(variant);
        var fileName = gpuType.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase)
            ? $"OptiScaler{suffix}.nvidia.ini"
            : dlssInputs
                ? $"OptiScaler{suffix}.amd-dlss.ini"
                : $"OptiScaler{suffix}.amd-nodlss.ini";
        return AppPaths.InExeDir(fileName);
    }

    public async Task<AuxInstalledRecord?> InstallAsync(
        GameCardViewModel card,
        IProgress<(string message, double percent)>? progress = null,
        string gpuType = "NVIDIA",
        bool dlssInputs = true,
        string? hotkey = null,
        string variant = "Stable",
        string? nightlyBuildHint = null)
    {
        bool ranV10Hook = false; // set once plugin-folder components have been moved in
        DxvkCoexistMove? dxvkMove = null; // set when step 4b moved DXVK's DLL into OptiScaler's plugins folder
        bool osRecordSaved = false;
        var deployed = new List<DeployedFile>();  // root files copied so far, undone when the install fails
        bool createdIni = false;                  // OptiScaler.ini written by this install
        string? rsRenamedFrom = null;             // ReShade's name before step 4 renamed it to ReShade64.dll
        string? rsCardFileBefore = null;
        try
        {
            // ── 1. First-time warning check ──────────────────────────────────
            if (!FirstTimeWarningAcknowledged)
            {
                // The actual dialog is wired in the UI layer; here we just
                // record the acknowledgement so it is only shown once.
                FirstTimeWarningAcknowledged = true;
            }

            progress?.Report((L("Preparing OptiScaler install..."), 5));

            // ── 2. Resolve effective staging dir based on variant ────────────
            bool isNightly = variant.Equals("Nightly", StringComparison.OrdinalIgnoreCase);
            bool isDlssNr  = variant.Equals("DlssNr",  StringComparison.OrdinalIgnoreCase);
            bool isF5      = variant.Equals("F5",      StringComparison.OrdinalIgnoreCase);
            bool isDlssNrOrF5 = isDlssNr || isF5;
            // Custom build (OsCustomBuildService): a fixed copy, never updated, staged in its own folder
            bool isCustom = OsVariants.IsCustom(variant);
            var customBuild = isCustom ? OsCustomBuildService.Get(variant) : null;
            if (isCustom && customBuild == null)
            {
                CrashReporter.Log($"[OptiScalerService] {card.GameName}: custom build {variant} no longer exists — aborting");
                progress?.Report((L("This custom OptiScaler build was removed. Pick another version in the OptiScaler settings."), 0));
                return null;
            }
            // Recommended fork (manifest osForks, OsForkService): downloaded / updated from its GitHub releases
            bool isFork = OsVariants.IsFork(variant);
            var fork = isFork ? OsForkService.Get(variant) : null;
            if (isFork && fork == null)
            {
                CrashReporter.Log($"[OptiScalerService] {card.GameName}: fork {variant} is no longer listed — aborting");
                progress?.Report((L("This OptiScaler fork is no longer available. Pick another version in the OptiScaler settings."), 0));
                return null;
            }
            // A game pinned to a release of Stable / DLSS NR / F5 / a fork (OptiScaler ⚙ › Release). The pin
            // shares the per-game OsNightlyBuild value; an 8-digit nightly date left from an old Nightly pin isn't one.
            bool isPinned = !isNightly && !string.IsNullOrEmpty(nightlyBuildHint)
                && !(nightlyBuildHint!.Length == 8 && nightlyBuildHint.All(char.IsDigit))
                && OsReleaseService.SupportsPinning(variant);
            bool isFixedDir = isCustom || isFork || isPinned; // staged in its own folder, no built-in update flags
            bool isPinnedNightly = isNightly && !string.IsNullOrEmpty(nightlyBuildHint);
            bool isOs10Build = isNightly || isDlssNrOrF5 || customBuild?.IsOs10 == true || fork?.IsOs10 == true;
            bool needsNrDll  = isDlssNrOrF5 || customBuild?.NeedsNrDll == true || fork?.NeedsNrDll == true;
            string? effectiveNightlyBuild = null;
            string effectiveStagingDir;
            if (isPinnedNightly)
            {
                // Always through the Ensure method: it waits for a download of this build that is still running
                await EnsureNightlyBuildStagingAsync(nightlyBuildHint!, IsNightlyBuildStaged(nightlyBuildHint!) ? null : progress);
                if (!IsNightlyBuildStaged(nightlyBuildHint!))
                {
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: pinned nightly build {nightlyBuildHint} unavailable — aborting");
                    progress?.Report((L("Nightly build {0} couldn't be downloaded. Pick another in the OptiScaler settings (Nightly Build), or Latest.", nightlyBuildHint!), 0));
                    return null;
                }
            }
            if (isNightly)
            {
                effectiveNightlyBuild = !string.IsNullOrEmpty(nightlyBuildHint) ? nightlyBuildHint : GetLatestStagedNightlyBuild();
                effectiveStagingDir = effectiveNightlyBuild != null
                    ? GetNightlyBuildDir(effectiveNightlyBuild)
                    : NightlyStagingDir;
                CrashReporter.Log($"[OptiScalerService.InstallAsync] Nightly: hint={nightlyBuildHint ?? "(null)"}, effective={effectiveNightlyBuild ?? "(null)"}, stagingDir={effectiveStagingDir}");
            }
            else if (isPinned)
            {
                effectiveStagingDir = await OsReleaseService.EnsurePinnedAsync(variant, nightlyBuildHint!, progress, CancellationToken.None) ?? "";
                if (effectiveStagingDir.Length == 0)
                {
                    CrashReporter.Log($"[OptiScalerService] {card.GameName}: pinned release {nightlyBuildHint} of {variant} unavailable — aborting");
                    progress?.Report((L("Release {0} couldn't be downloaded. Pick another in the OptiScaler settings (Release), or Latest.", nightlyBuildHint), 0));
                    return null;
                }
                isOs10Build = Directory.Exists(Path.Combine(effectiveStagingDir, "OptiScaler"));
            }
            else if (customBuild != null)
            {
                effectiveStagingDir = customBuild.Dir;
            }
            else if (fork != null)
            {
                // Downloads the fork's newest release when it isn't staged or is out of date
                effectiveStagingDir = await OsForkService.EnsureStagedAsync(variant, progress, CancellationToken.None) ?? fork.Dir;
                fork = OsForkService.Get(variant) ?? fork;
                isOs10Build = Directory.Exists(Path.Combine(effectiveStagingDir, "OptiScaler"));
            }
            else
            {
                effectiveStagingDir = isDlssNrOrF5 ? (isF5 ? F5StagingDir : DlssNrStagingDir) : StagingDir;
            }

            // ── 3. Check for a newer release before using the staged copy ────
            // The update flags are otherwise only set by the periodic check, which skips variants
            // no installed game uses: a fresh install (or remove + reinstall) kept deploying an
            // old staged build (issue #163). ETag-cached, so an unchanged release costs nothing.
            // A pinned nightly build is installed as pinned.
            if (!isFixedDir && !isPinnedNightly)
            {
                progress?.Report((L("Checking for a newer OptiScaler release..."), 6));
                if (isF5) await CheckForF5UpdateAsync();
                else if (isDlssNr) await CheckForDlssNrUpdateAsync();
                else if (isNightly) await CheckForNightlyUpdateAsync();
                else await CheckForUpdateAsync();
            }

            // ── 3b. If updating, download the new build below. The staged build is kept until the new
            // one has downloaded and extracted (the Ensure* methods replace it only then), so a failed
            // download still installs the build already staged instead of nothing. ──
            bool hasUpdate = !isFixedDir && !isPinnedNightly && (isF5 ? HasUpdateF5 : isDlssNr ? HasUpdateDlssNr : isNightly ? HasUpdateNightly : HasUpdate);
            var stagedBefore = isFixedDir ? null : isF5 ? StagedVersionF5 : isDlssNr ? StagedVersionDlssNr : isNightly ? GetLatestStagedNightlyBuild() : StagedVersion;
            bool updateNotDownloaded = false; // an update was found but couldn't be staged: HasUpdate* stays set
            if (hasUpdate)
            {
                CrashReporter.Log($"[OptiScalerService.InstallAsync] Update available ({variant}) — downloading it before install");
                if (isNightly) ClearNightlyStaging(); // only the build list; staged builds are kept
            }

            // ── 4. Validate staging ──────────────────────────────────────────
            // For nightly with an update, always re-ensure staging (ClearNightlyStaging
            // preserves versioned dirs so IsStagingReadyNightly stays true, but the
            // latest build may not be staged yet).
            bool stagingReady = isFixedDir ? File.Exists(Path.Combine(effectiveStagingDir, "OptiScaler.dll"))
                : isPinnedNightly // checked above
                || (isF5 ? IsStagingReadyF5 : isDlssNr ? IsStagingReadyDlssNr : isNightly ? IsStagingReadyNightly : IsStagingReady);
            if (isFixedDir && !stagingReady)
            {
                CrashReporter.Log($"[OptiScalerService.InstallAsync] {variant} has no OptiScaler.dll — aborting");
                progress?.Report((isFork
                    ? L("This OptiScaler fork couldn't be downloaded. Check your connection (or GitHub token) and try again.")
                    : L("This custom OptiScaler build is missing its files. Re-import it in Settings."), 0));
                return null;
            }
            if (!stagingReady || hasUpdate)
            {
                CrashReporter.Log($"[OptiScalerService.InstallAsync] {variant} staging {(stagingReady ? "has an update" : "not ready")} — attempting download");
                if (isF5) await EnsureF5StagingAsync(progress);
                else if (isDlssNr) await EnsureDlssNrStagingAsync(progress);
                else if (isNightly) await EnsureNightlyStagingAsync(progress);
                else await EnsureStagingAsync(progress);
                stagingReady = isF5 ? IsStagingReadyF5 : isDlssNr ? IsStagingReadyDlssNr : isNightly ? IsStagingReadyNightly : IsStagingReady;
                if (!stagingReady)
                {
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] {variant} staging still not ready after download attempt — aborting");
                    progress?.Report((L("OptiScaler {0} staging not available", variant), 0));
                    return null;
                }
                var stagedAfter = isF5 ? StagedVersionF5 : isDlssNr ? StagedVersionDlssNr : isNightly ? GetLatestStagedNightlyBuild() : StagedVersion;
                // The Ensure* methods clear the flag themselves when the staged build turns out to be the latest
                bool stillFlagged = isF5 ? HasUpdateF5 : isDlssNr ? HasUpdateDlssNr : isNightly ? HasUpdateNightly : HasUpdate;
                updateNotDownloaded = hasUpdate && stillFlagged && stagedBefore != null
                    && string.Equals(stagedBefore, stagedAfter, StringComparison.Ordinal);
                if (updateNotDownloaded)
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] {variant} update couldn't be downloaded — installing the staged {stagedBefore}");
                // Re-resolve nightly build dir — a new build may have been downloaded
                if (isNightly)
                {
                    effectiveNightlyBuild = GetLatestStagedNightlyBuild();
                    effectiveStagingDir   = effectiveNightlyBuild != null ? GetNightlyBuildDir(effectiveNightlyBuild) : NightlyStagingDir;
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] Nightly re-resolved after download: build={effectiveNightlyBuild}, dir={effectiveStagingDir}");
                }
            }

            // ── 4. Resolve effective DLL name ────────────────────────────────
            var effectiveDllName = _dllOverrideService.GetEffectiveOsName(card.GameName);

            // For Vulkan games, OptiScaler must be named winmm.dll (dxgi.dll won't load).
            // Only override if no user/manifest override is already set.
            if (effectiveDllName == DefaultDllName
                && card.GraphicsApi == Models.GraphicsApiType.Vulkan)
            {
                effectiveDllName = GetDefaultDllName(card.GraphicsApi);
                CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: Vulkan game — auto-selected winmm.dll");
            }

            // An OptiScaler that is already here under another name (put in by hand, or installed before the
            // graphics API changed): keep its name, or replace it. A second copy beside it would load as well.
            var previousName = _auxInstaller.FindRecord(card.GameName, card.InstallPath, AddonType)?.InstalledAs;
            if (string.IsNullOrEmpty(previousName)) previousName = card.OsInstalledFile;
            var installedManifest = RhiInstallManifest.Read(card.InstallPath);
            bool previousOsPresent = !string.IsNullOrEmpty(previousName)
                && !CustomDllService.IsCustomDllFile(card.InstallPath, previousName)
                && IsInstalledOsDll(card.InstallPath, previousName, installedManifest);
            string? replacedOsName = null; // the old DLL, removed once the new install is recorded
            if (previousOsPresent && !previousName!.Equals(effectiveDllName, StringComparison.OrdinalIgnoreCase))
            {
                bool hasNameOverride = !string.IsNullOrWhiteSpace(_dllOverrideService.GetDllOverride(card.GameName)?.OsFileName);
                if (KeepsInstalledDllName(card.GameName, previousName, hasNameOverride, card.GraphicsApi))
                {
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: OptiScaler is installed as '{previousName}' — keeping that name");
                    effectiveDllName = previousName;
                }
                else
                    replacedOsName = previousName;
            }
            // Installed by hand (no file list in rhi_install.txt): its companion DLLs aren't the game's originals
            bool adoptsHandInstall = previousOsPresent && !HasOptiScalerFileList(installedManifest);

            CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: effective DLL name = {effectiveDllName}");

            // A name kept free for another mod RHI can't see (Cyberpunk 2077: CET / RED4ext through MO2)
            if (ReservedDllNames.IsReserved(card.GameName, effectiveDllName))
            {
                CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: aborting — {ReservedDllNames.Explain(card.GameName, effectiveDllName)}");
                progress?.Report((ReservedDllNames.Explain(card.GameName, effectiveDllName) + " " + L("Pick another DLL name for OptiScaler in its settings."), 0));
                return null;
            }

            // Standalone Luma is dxgi.dll in this game: never overwrite it
            if (effectiveDllName.Equals(LumaPackage.StandaloneDll, StringComparison.OrdinalIgnoreCase)
                && LumaService.HasStandaloneLuma(card.InstallPath))
            {
                CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: '{effectiveDllName}' is Luma's — aborting");
                progress?.Report((L("{0} is used by Luma in this game. Pick another DLL name for OptiScaler in its settings.", effectiveDllName), 0));
                return null;
            }

            // A custom DLL the user installed through RHI holds that name: never overwrite it
            if (CustomDllService.OwnersInFolder(card.InstallPath).TryGetValue(effectiveDllName, out var customOwner))
            {
                CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: '{effectiveDllName}' is used by {customOwner} — aborting");
                progress?.Report((L("{0} is used by {1}. Pick another DLL name for OptiScaler in its settings, or remove the custom DLL first.", effectiveDllName, customOwner), 0));
                return null;
            }

            // The old DLL can't be removed while the game runs: stop before anything is changed
            if (replacedOsName != null && !CanReplaceFile(Path.Combine(card.InstallPath, replacedOsName)))
            {
                CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: the installed '{replacedOsName}' is in use — aborting");
                progress?.Report((L("Couldn't copy the files. If the game is running, close it and try again. ({0})", replacedOsName), 0));
                return null;
            }

            progress?.Report((L("Copying OptiScaler files..."), 20));

            // ── 4. ReShade coexistence — rename RS DLL to ReShade64.dll BEFORE deploying files ──
            // This MUST happen before file deployment because OptiScaler may use the same
            // DLL name as ReShade (e.g. dxgi.dll). If we deploy first, OptiScaler overwrites
            // ReShade, and the backup saves the game's original dxgi.dll instead of ReShade.
            try
            {
                // Check tracking record first
                var rsRecord = _auxInstaller.FindRecord(card.GameName, card.InstallPath, AuxInstallService.TypeReShade)
                            ?? _auxInstaller.FindRecord(card.GameName, card.InstallPath, AuxInstallService.TypeReShadeNormal);

                string? rsFilePath = null;
                if (rsRecord != null)
                {
                    var candidatePath = Path.Combine(card.InstallPath, rsRecord.InstalledAs);
                    if (File.Exists(candidatePath))
                        rsFilePath = candidatePath;
                }

                // If no record or file not found, scan for known ReShade DLL names
                if (rsFilePath == null)
                {
                    foreach (var dllName in DllOverrideConstants.CommonDllNames)
                    {
                        var candidatePath = Path.Combine(card.InstallPath, dllName);
                        if (File.Exists(candidatePath) && !CustomDllService.IsCustomDllFile(card.InstallPath, dllName)
                            && _auxInstaller is IAuxFileService auxFile && auxFile.IsReShadeFile(candidatePath))
                        {
                            rsFilePath = candidatePath;
                            break;
                        }
                    }
                }

                if (rsFilePath != null)
                {
                    var rsCurrentName = Path.GetFileName(rsFilePath);
                    var rsDestPath = Path.Combine(card.InstallPath, ReShadeCoexistName);

                    // Only rename if ReShade's current filename would conflict with OptiScaler's deploy name.
                    // If ReShade is already e.g. d3d12.dll and OptiScaler deploys as dxgi.dll, no rename needed.
                    bool conflicts = rsCurrentName.Equals(effectiveDllName, StringComparison.OrdinalIgnoreCase);
                    if (conflicts && !rsCurrentName.Equals(ReShadeCoexistName, StringComparison.OrdinalIgnoreCase))
                    {
                        // If a file already exists at the destination, delete it first (stale leftover)
                        if (File.Exists(rsDestPath))
                            File.Delete(rsDestPath);

                        File.Move(rsFilePath, rsDestPath);
                        rsRenamedFrom = rsCurrentName; // the failure path below undoes this
                        rsCardFileBefore = card.RsInstalledFile;
                        CrashReporter.Log($"[OptiScalerService.InstallAsync] Renamed ReShade '{rsCurrentName}' → '{ReShadeCoexistName}' (conflict with OptiScaler DLL name)");

                        // Update ReShade tracking record
                        if (rsRecord != null)
                        {
                            rsRecord.InstalledAs = ReShadeCoexistName;
                            _auxInstaller.SaveAuxRecord(rsRecord);
                            CrashReporter.Log($"[OptiScalerService.InstallAsync] Updated ReShade record InstalledAs → '{ReShadeCoexistName}'");
                        }

                        // Update card RS state
                        card.RsInstalledFile = ReShadeCoexistName;
                        if (card.RsRecord != null)
                            card.RsRecord.InstalledAs = ReShadeCoexistName;
                    }
                    else if (!conflicts)
                    {
                        CrashReporter.Log($"[OptiScalerService.InstallAsync] ReShade '{rsCurrentName}' does not conflict with OptiScaler '{effectiveDllName}' — no rename needed");
                    }
                }
            }
            catch (Exception rsEx)
            {
                CrashReporter.Log($"[OptiScalerService.InstallAsync] ReShade rename failed — {rsEx.Message}");
            }

            // ── 4b. DXVK coexistence — move a conflicting DXVK DLL to OptiScaler's plugins folder ──
            // Must run before the files are deployed (step 5): once OptiScaler's DLL is copied over
            // DXVK's, the DXVK file is gone (or saved as the .original) and can't be moved.
            // The folder the build being installed loads same-name DLLs from: OptiScaler\plugins on
            // OptiScaler 10 builds, <game>\plugins on 0.9 (never OptiScaler\ for 0.9: that folder would mark
            // the game as an OptiScaler 10 host, GetPluginsDir / IsOptiScalerPluginHost). When that folder
            // already holds another file of this name, DXVK's DLL stays and step 5 saves it as the .original.
            {
                try
                {
                    var dxvkService = _dxvkServiceLazy.Value;
                    var dxvkRecord = dxvkService.FindRecord(card.GameName, card.InstallPath);
                    // Check if any DXVK DLL in the game root conflicts with OptiScaler's filename
                    var conflictingDll = dxvkRecord?.InstalledDlls
                        .FirstOrDefault(dll => string.Equals(dll, effectiveDllName, StringComparison.OrdinalIgnoreCase));

                    if (dxvkRecord != null && conflictingDll != null)
                    {
                        var srcPath = Path.Combine(card.InstallPath, conflictingDll);
                        if (File.Exists(srcPath) && DxvkService.IsDxvkFileStatic(srcPath))
                        {
                            dxvkMove = MoveDxvkToPluginsDir(card.InstallPath, conflictingDll, isOs10Build);
                            if (dxvkMove == null)
                            {
                                CrashReporter.Log($"[OptiScalerService.InstallAsync] DXVK '{conflictingDll}' not moved: '{PluginsDirForBuild(card.InstallPath, isOs10Build)}' already has a '{conflictingDll}' that isn't DXVK — step 5 backs DXVK's up as the .original instead");
                            }
                            else
                            {
                                CrashReporter.Log($"[OptiScalerService.InstallAsync] Moved DXVK '{conflictingDll}' to {Path.GetRelativePath(card.InstallPath, Path.GetDirectoryName(dxvkMove.PluginPath)!)} (coexistence, {(isOs10Build ? "OptiScaler 10" : "0.9")} build)");

                                // Update the DxvkInstalledRecord (the failure path below undoes this)
                                dxvkRecord.InstalledDlls.Remove(conflictingDll);
                                if (!dxvkRecord.PluginFolderDlls.Contains(conflictingDll))
                                    dxvkRecord.PluginFolderDlls.Add(conflictingDll);
                                dxvkRecord.InOptiScalerPlugins = dxvkRecord.PluginFolderDlls.Count > 0;
                                // DxvkService.SaveRecord is internal to the class, so go through the public wrapper
                                if (dxvkService is DxvkService dxvkSvc)
                                    dxvkSvc.SaveRecordPublic(dxvkRecord);
                                if (card.DxvkRecord != null) card.DxvkRecord = dxvkRecord;
                            }
                        }
                    }
                }
                catch (Exception dxvkEx)
                {
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] DXVK coexistence check failed — {dxvkEx.Message}");
                    if (dxvkMove != null)
                    {
                        // The file moved but its record wasn't saved: put it back so DXVK keeps working
                        // (step 5 then backs it up as the .original)
                        UndoDxvkCoexistMove(card, dxvkMove, recordChanged: false);
                        dxvkMove = null;
                    }
                }
            }

            // ── 4c. Components that belong in OptiScaler\plugins on OptiScaler 10 builds ──
            // (Universal MFG Unlocker) move there before OptiScaler's files are copied.
            if (isOs10Build)
            {
                ranV10Hook = true;
                try { BeforeV10DeployHook?.Invoke(card); }
                catch (Exception hookEx) { CrashReporter.Log($"[OptiScalerService.InstallAsync] Plugin move hook failed — {hookEx.Message}"); }
            }

            // ── 5. Deploy all files from staging to game folder ──────────────
            // OptiScaler.dll is renamed to the effective DLL name.
            // All other files are copied with their original names.
            // Game-owned originals are backed up to <filename>.original before overwriting.
            var stagingFiles = Directory.GetFiles(effectiveStagingDir, "*", SearchOption.TopDirectoryOnly);
            foreach (var stagingFile in stagingFiles)
            {
                var fileName = Path.GetFileName(stagingFile);

                // Skip version.txt — it's RHI's staging metadata, not an OptiScaler file
                if (fileName.Equals("version.txt", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (fileName.Equals("available_builds.json", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Skip non-game files: scripts, docs, executables, licence files
                if (fileName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("LICENSE", StringComparison.OrdinalIgnoreCase)
                    || fileName.StartsWith("!!", StringComparison.OrdinalIgnoreCase))
                    continue;

                string destPath;
                if (fileName.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase))
                {
                    // OptiScaler.dll gets renamed to the effective DLL name
                    destPath = Path.Combine(card.InstallPath, effectiveDllName);
                }
                else
                {
                    destPath = Path.Combine(card.InstallPath, fileName);
                }

                // Skip OptiScaler.ini here — it's handled separately in step 5 with INI seeding logic
                if (fileName.Equals(IniFileName, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Never copy over a custom DLL the user installed through RHI
                if (CustomDllService.IsCustomDllFile(card.InstallPath, Path.GetFileName(destPath)))
                {
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] Skipped {fileName}: '{Path.GetFileName(destPath)}' is a custom DLL");
                    continue;
                }

                // Back up any game-original file at this path before overwriting.
                // Games like Stalker 2 and The First Berserker ship companion DLLs
                // (e.g. amd_fidelityfx_*.dll) that OptiScaler replaces — these must
                // be restored on uninstall so the game still works without OptiScaler.
                // An OptiScaler put in by hand has no .original files: its DLL (and, with no file list, the
                // companions only OptiScaler ships) isn't the game's, or uninstall would put it back.
                bool existingIsOwn = fileName.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase)
                    ? IsOptiScalerFileStatic(destPath)
                    : (adoptsHandInstall && CompanionFiles.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                        // Luma's copy, in a game that has no such file: mustn't come back as the game's
                        || LumaService.IsLumaCopy(card.InstallPath, fileName);
                DeployFile(stagingFile, destPath, deployed, existingIsOwn);
                CrashReporter.Log($"[OptiScalerService.InstallAsync] Deployed {fileName}" +
                    (fileName.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase) ? $" as {effectiveDllName}" : ""));
            }

            // ── Deploy subdirectories from staging (e.g. D3D12_Optiscaler) ──
            RemoveCopiedRhiDataDirs(card.InstallPath); // rhi_install.txt is rewritten below without them
            foreach (var stagingSubDir in Directory.GetDirectories(effectiveStagingDir))
            {
                var dirName = Path.GetFileName(stagingSubDir);

                // Skip Licenses folder — not needed in game folder
                if (dirName.Equals("Licenses", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (dirName.Equals("redist", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (dirName.Equals("docs", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsRhiStagingDataDir(dirName)) // RHI data in the stable staging folder (saved-inis, ini-reference)
                    continue;
                // Skip dated nightly build subfolders (8-digit names) — staging-only, not game content
                if (string.IsNullOrEmpty(dirName) || (dirName.Length == 8 && dirName.All(char.IsDigit)))
                    continue;

                var destSubDir = Path.Combine(card.InstallPath, dirName);
                Directory.CreateDirectory(destSubDir);

                foreach (var subFile in Directory.GetFiles(stagingSubDir, "*", SearchOption.AllDirectories))
                {
                    var relativePath = Path.GetRelativePath(stagingSubDir, subFile);
                    var destPath = Path.Combine(destSubDir, relativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    // Subdirectory files (D3D12_OptiScaler, Streamline etc.) are OptiScaler's own —
                    // never back them up as they are not game originals.
                    File.Copy(subFile, destPath, overwrite: true);
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] Deployed {dirName}/{relativePath}");
                }
            }

            progress?.Report((L("Configuring OptiScaler INI..."), 60));

            // ── 5. INI seeding and deployment ────────────────────────────────
            Directory.CreateDirectory(AuxInstallService.InisDir);

            var userIniPath = GetUserIniPath(gpuType, dlssInputs, variant);
            var gameIniPath = Path.Combine(card.InstallPath, IniFileName);

            // Seed the per-GPU/variant INI in appdata only if it doesn't exist yet.
            // Never overwrite — users can edit these files freely.
            var bundledIniPath = GetBundledIniPath(gpuType, dlssInputs, variant);
            if (!File.Exists(userIniPath) && File.Exists(bundledIniPath))
            {
                File.Copy(bundledIniPath, userIniPath, overwrite: false);
                CrashReporter.Log($"[OptiScalerService.InstallAsync] Seeded {Path.GetFileName(userIniPath)} in INIs folder (first run)");
            }

            // Deploy INI to game folder as OptiScaler.ini (renamed from GPU/variant-specific source)
            if (!File.Exists(gameIniPath))
            {
                if (File.Exists(userIniPath))
                {
                    File.Copy(userIniPath, gameIniPath, overwrite: false);
                    createdIni = true;
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] Deployed {Path.GetFileName(userIniPath)} → OptiScaler.ini in game folder");
                }
            }
            else
            {
                CrashReporter.Log("[OptiScalerService.InstallAsync] OptiScaler.ini already exists in game folder — preserved");
            }

            // The build's own ini lists its options (cog › All Settings)
            OsIniEditor.SaveReferenceIni(card.InstallPath, Path.Combine(effectiveStagingDir, IniFileName));

            // Always enforce LoadReshade=true in the deployed INI
            if (File.Exists(gameIniPath))
            {
                ClearReadOnly(gameIniPath);
                EnforceLoadReshade(gameIniPath);
                CrashReporter.Log("[OptiScalerService.InstallAsync] Enforced LoadReshade=true in deployed INI");

                // Apply the user's configured hotkey
                if (!string.IsNullOrEmpty(hotkey))
                {
                    WriteShortcutKey(gameIniPath, hotkey);
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] Set ShortcutKey={hotkey} in deployed INI");
                }

                // Always enforce LoadAsiPlugins=true so OptiPatcher can load when present
                EnforceLoadAsiPlugins(gameIniPath);
                CrashReporter.Log("[OptiScalerService.InstallAsync] Enforced LoadAsiPlugins=true in deployed INI");

                // Point OptiScaler to the staged DLSS DLL — deploy it directly to the game folder
                // since OptiScaler's NVNGX_DLSS_Path INI override doesn't work reliably.
                // The DLL must be physically present in the game directory.
                // If the game ships its own copy, back it up first so we can restore it on uninstall.
                var stagedDlssPath = GetStagedDlssPath();
                if (stagedDlssPath != null)
                {
                    var gameDlssPath = Path.Combine(card.InstallPath, DlssDllFileName);
                    DeployFile(stagedDlssPath, gameDlssPath, deployed);
                    RhiInstallManifest.AddSharedFileOwner(card.InstallPath, DlssDllFileName, AddonType);
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] Deployed {DlssDllFileName} ({new FileInfo(gameDlssPath).Length} bytes) to game folder");
                }

                // Deploy DLSS Ray Reconstruction DLL if staged
                var stagedDlssdPath = GetStagedDlssdPath();
                if (stagedDlssdPath != null)
                {
                    var gameDlssdPath = Path.Combine(card.InstallPath, DlssdDllFileName);
                    DeployFile(stagedDlssdPath, gameDlssdPath, deployed);
                    RhiInstallManifest.AddSharedFileOwner(card.InstallPath, DlssdDllFileName, AddonType);
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] Deployed {DlssdDllFileName} ({new FileInfo(gameDlssdPath).Length} bytes) to game folder");
                }

                // Deploy DLSS Frame Generation DLL if staged
                var stagedDlssgPath = GetStagedDlssgPath();
                if (stagedDlssgPath != null)
                {
                    var gameDlssgPath = Path.Combine(card.InstallPath, DlssgDllFileName);
                    DeployFile(stagedDlssgPath, gameDlssgPath, deployed);
                    RhiInstallManifest.AddSharedFileOwner(card.InstallPath, DlssgDllFileName, AddonType);
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] Deployed {DlssgDllFileName} ({new FileInfo(gameDlssgPath).Length} bytes) to game folder");
                }
            }

            // ── 5b. DlssNr/F5 variant: deploy forwarder + nvngx_dlssnr.dll ─────
            if (needsNrDll)
            {
                progress?.Report((L("Deploying DLSS NR runtime..."), 72));
                try
                {
                    var cachedNrDll = await GetNrRuntimeForAsync(card);
                    if (cachedNrDll != null)
                    {
                        var gameNrPath = Path.Combine(card.InstallPath, "nvngx_dlssnr.dll");
                        DeployFile(cachedNrDll, gameNrPath, deployed);
                        RhiInstallManifest.AddSharedFileOwner(card.InstallPath, "nvngx_dlssnr.dll", AddonType);
                        CrashReporter.Log($"[OptiScalerService.InstallAsync] Deployed nvngx_dlssnr.dll to game folder");
                    }
                    else
                    {
                        CrashReporter.Log($"[OptiScalerService.InstallAsync] nvngx_dlssnr.dll not available from manifest — skipping NR runtime deploy");
                    }
                }
                catch (Exception nrEx)
                {
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] NR runtime deploy failed — {nrEx.Message}");
                }
            }

            progress?.Report((L("Saving install record..."), 80));

            // ── 6. Create/update AuxInstalledRecord ──────────────────────────
            var record = new AuxInstalledRecord
            {
                GameName       = card.GameName,
                InstallPath    = card.InstallPath,
                Store          = card.Source ?? "",
                AddonType      = AddonType,
                InstalledAs    = effectiveDllName,
                SourceUrl      = null,
                RemoteFileSize = null,
                InstalledAt    = DateTime.UtcNow,
                OsVariant      = variant.Equals("Stable", StringComparison.OrdinalIgnoreCase) ? null : variant,
                OsNightlyBuild = isNightly ? effectiveNightlyBuild : isPinned ? nightlyBuildHint : null,
            };
            _auxInstaller.SaveAuxRecord(record);
            osRecordSaved = true;
            CrashReporter.Log($"[OptiScalerService.InstallAsync] Saved tracking record for {card.GameName}");
            if (replacedOsName != null) RemoveReplacedDll(card.InstallPath, replacedOsName);

            // ── 6b. Write rhi_install.txt manifest to game folder ────────────
            // Written as soon as the files and record are in place: a later step that throws (Nov 2026: a
            // background-thread card update after the release check) left uninstall with no file list, so
            // OptiScaler's root files stayed in the game folder.
            // Records the exact version, variant, and deployed file/folder list so that
            // RHI always knows what version is installed (not the current staging version)
            // and always knows which files to clean up on uninstall, regardless of whether
            // the staging folder still exists or has been updated since.
            {
                var installedVersion = isPinned ? nightlyBuildHint! : customBuild != null ? customBuild.Name : fork != null ? (fork.StagedTag ?? fork.Label) : isF5 ? StagedVersionF5 : isDlssNr ? StagedVersionDlssNr : isNightly ? (effectiveNightlyBuild ?? StagedVersionNightly) : StagedVersion;
                var manifestFiles = new List<string>();
                var manifestFolders = new List<string>();

                // Root files — mirror the install loop's skip logic
                foreach (var stagingFile in Directory.GetFiles(effectiveStagingDir, "*", SearchOption.TopDirectoryOnly))
                {
                    var fn = Path.GetFileName(stagingFile);
                    if (fn.Equals("version.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    if (fn.Equals("available_builds.json", StringComparison.OrdinalIgnoreCase)) continue;
                    if (fn.Equals(RhiInstallManifest.FileName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (fn.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                        || fn.Equals("LICENSE", StringComparison.OrdinalIgnoreCase)
                        || fn.StartsWith("!!", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (fn.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase))
                        manifestFiles.Add(effectiveDllName); // record actual deployed filename
                    else if (!fn.Equals(IniFileName, StringComparison.OrdinalIgnoreCase))
                        manifestFiles.Add(fn);
                }
                // Always include the INI and DLSS DLLs (deployed separately)
                manifestFiles.Add(IniFileName);
                if (GetStagedDlssPath()  != null) manifestFiles.Add(DlssDllFileName);
                if (GetStagedDlssdPath() != null) manifestFiles.Add(DlssdDllFileName);
                if (GetStagedDlssgPath() != null) manifestFiles.Add(DlssgDllFileName);
                if (needsNrDll) manifestFiles.Add("nvngx_dlssnr.dll");
                if (isF5 && File.Exists(Path.Combine(effectiveStagingDir, DlssNrForwarderName)))
                    manifestFiles.Add(DlssNrForwarderName);

                // Subdirectories — mirror the install loop's skip logic
                foreach (var stagingSubDir in Directory.GetDirectories(effectiveStagingDir))
                {
                    var dn = Path.GetFileName(stagingSubDir);
                    if (dn.Equals("Licenses", StringComparison.OrdinalIgnoreCase)) continue;
                    if (dn.Equals("redist",   StringComparison.OrdinalIgnoreCase)) continue;
                    if (dn.Equals("docs",     StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsRhiStagingDataDir(dn)) continue; // RHI data in the stable staging folder
                    manifestFolders.Add(dn);
                }
                // OptiPatcher lives in plugins/ — always record it
                manifestFolders.Add("plugins");

                // Files the previous build had and this one doesn't
                var previousManifest = RhiInstallManifest.Read(card.InstallPath);
                manifestFiles.AddRange(RemoveDroppedFiles(card.InstallPath, previousManifest, manifestFiles));
                manifestFolders.AddRange(RemoveDroppedFolders(card.InstallPath, previousManifest, manifestFolders));

                // Only OptiScaler's fields change — other components' data (shared-file owners,
                // NR method, component file lists, DLSS5 Tool build) stays as it is
                if (!RhiInstallManifest.Update(card.InstallPath,
                        m => SetOptiScalerFields(m, variant, installedVersion ?? "", effectiveDllName, manifestFiles, manifestFolders),
                        "OptiScalerService.InstallAsync"))
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName}: rhi_install.txt not updated");
            }

            // ── 7. Deploy OptiPatcher (all GPU types) ────────────────────────
            {
                try
                {
                    progress?.Report((L("Downloading OptiPatcher..."), 85));
                    await EnsureOptiPatcherStagingAsync(progress);

                    var stagedAsi = Path.Combine(OptiPatcherStagingDir, OptiPatcherFileName);
                    if (File.Exists(stagedAsi))
                    {
                        // OptiScaler\plugins for OptiScaler 10 builds, plugins\ for 0.9 stable
                        var pluginsDir = GetPluginsDir(card.InstallPath);
                        Directory.CreateDirectory(pluginsDir);
                        var destAsi = Path.Combine(pluginsDir, OptiPatcherFileName);
                        File.Copy(stagedAsi, destAsi, overwrite: true);
                        CrashReporter.Log($"[OptiScalerService.InstallAsync] Deployed OptiPatcher.asi to '{Path.GetRelativePath(card.InstallPath, pluginsDir)}'");
                        // A copy left in the root plugins\ by an older RHI is never read by OptiScaler 10
                        var staleAsi = Path.Combine(card.InstallPath, "plugins", OptiPatcherFileName);
                        if (!staleAsi.Equals(destAsi, StringComparison.OrdinalIgnoreCase) && File.Exists(staleAsi))
                        {
                            File.Delete(staleAsi);
                            var rootPlugins = Path.GetDirectoryName(staleAsi)!;
                            if (!Directory.EnumerateFileSystemEntries(rootPlugins).Any()) Directory.Delete(rootPlugins);
                        }
                        progress?.Report((L("OptiPatcher deployed"), 90));
                    }
                    else
                    {
                        CrashReporter.Log("[OptiScalerService.InstallAsync] OptiPatcher staging not available — skipping deployment");
                    }
                }
                catch (Exception opEx)
                {
                    CrashReporter.Log($"[OptiScalerService.InstallAsync] OptiPatcher deployment failed — {opEx.Message}");
                }
            }

            // Unity Upscaler Bridge set aside by an OptiScaler version change — only put back on OptiScaler 10/Nightly builds
            try
            {
                if (isOs10Build) UnityBridgeService.PutBack(card.InstallPath);
                else UnityBridgeService.ForgetKept(card.InstallPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[OptiScalerService.InstallAsync] Unity Upscaler Bridge not put back — {ex.Message}"); }

            // ── 8. Update card VM properties ─────────────────────────────────
            card.OsInstalledFile = effectiveDllName;
            card.OsInstalledVersion = isPinned ? nightlyBuildHint! : customBuild != null ? customBuild.Name : fork != null ? (fork.StagedTag ?? fork.Label) : isF5 ? StagedVersionF5 : isDlssNr ? StagedVersionDlssNr : isNightly ? (effectiveNightlyBuild ?? StagedVersionNightly) : StagedVersion;
            card.OsStatus = GameStatus.Installed;
            if (isFixedDir || isPinnedNightly) { /* custom builds have no update flag; forks clear theirs when staged; a pinned nightly isn't the newest */ }
            else if (updateNotDownloaded) { /* the newer build wasn't staged: the update is still pending */ }
            else if (isF5) HasUpdateF5 = false;
            else if (isDlssNr) HasUpdateDlssNr = false;
            else if (isNightly) HasUpdateNightly = false;
            else HasUpdate = false;

            progress?.Report((L("OptiScaler installed!"), 100));
            CrashReporter.Log($"[OptiScalerService.InstallAsync] Install complete for {card.GameName}");

            return record;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.InstallAsync] {card.GameName} — {ex.GetType().Name}: {ex.Message}");
            progress?.Report((L("Install failed: {0}", ex.Message), 0));
            // Before the record is saved nothing counts as installed: take the copied files out again, so the
            // names are free for what the steps below put back
            if (!osRecordSaved)
            {
                UndoDeployedFiles(deployed);
                if (createdIni)
                {
                    try { File.Delete(Path.Combine(card.InstallPath, IniFileName)); }
                    catch (Exception iniEx) when (iniEx is IOException or UnauthorizedAccessException)
                    { CrashReporter.Log($"[OptiScalerService.InstallAsync] {IniFileName} not removed after the failed install — {iniEx.Message}"); }
                }
            }
            if (ranV10Hook)
            {
                try { V10InstallFailedHook?.Invoke(card); }
                catch (Exception hookEx) { CrashReporter.Log($"[OptiScalerService.InstallAsync] Plugin restore hook failed — {hookEx.Message}"); }
            }
            if (rsRenamedFrom != null && !osRecordSaved)
                UndoReShadeCoexistRename(card, rsRenamedFrom, rsCardFileBefore);
            // Step 4b moved DXVK's DLL out of the root: without OptiScaler there the game would silently
            // lose DXVK. Once OptiScaler's record is saved its DLL is in place, so the move stands.
            if (dxvkMove != null && !osRecordSaved)
                UndoDxvkCoexistMove(card, dxvkMove, recordChanged: true);
            return null;
        }
    }

    /// <summary>What step 4b of <see cref="InstallAsync"/> moved, so a failed install can put it back.</summary>
    internal sealed record DxvkCoexistMove(string DllName, string RootPath, string PluginPath,
        bool OriginalExisted, bool CreatedOptiScalerDir, bool CreatedPluginsDir);

    /// <summary>
    /// Plugins folder the build being installed loads same-name DLLs from: &lt;game&gt;\OptiScaler\plugins for
    /// OptiScaler 10 builds, &lt;game&gt;\plugins for 0.9 (its DLL has no OptiScaler\ path, only "plugins", and
    /// logs "original dll loaded from plugin folder" for dxgi / d3d12 / winmm / version …). Used before the
    /// files are copied, when <see cref="GetPluginsDir"/> can't tell yet.
    /// </summary>
    internal static string PluginsDirForBuild(string gameDir, bool os10Build) =>
        os10Build ? Path.Combine(gameDir, "OptiScaler", "plugins") : Path.Combine(gameDir, "plugins");

    /// <summary>
    /// Moves DXVK's root <paramref name="dllName"/> into the plugins folder of the build being installed
    /// (install step 4b, <see cref="PluginsDirForBuild"/>). Only an OptiScaler 10 build gets an OptiScaler\
    /// folder. Null (nothing moved) when that folder already holds a file of this name that isn't DXVK: the
    /// root plugins folder can be the game's, and its files are never replaced.
    /// </summary>
    internal static DxvkCoexistMove? MoveDxvkToPluginsDir(string gameDir, string dllName, bool os10Build)
    {
        var rootPath      = Path.Combine(gameDir, dllName);
        var pluginsFolder = PluginsDirForBuild(gameDir, os10Build);
        var pluginPath    = Path.Combine(pluginsFolder, dllName);
        if (!DxvkService.CanWritePluginCopy(pluginPath)) return null;
        var osDir         = Path.Combine(gameDir, "OptiScaler");
        bool createdOsDir      = os10Build && !Directory.Exists(osDir);
        bool createdPluginsDir = !Directory.Exists(pluginsFolder);
        bool originalExisted   = File.Exists(rootPath + ".original");
        Directory.CreateDirectory(pluginsFolder);
        File.Move(rootPath, pluginPath, overwrite: true);
        return new DxvkCoexistMove(dllName, rootPath, pluginPath, originalExisted, createdOsDir, createdPluginsDir);
    }

    /// <summary>
    /// Undoes <see cref="MoveDxvkToPluginsDir"/> (either plugins folder): DXVK's DLL goes back into the root, replacing what
    /// this install copied there after the move (the name was free then), and the 0-byte sentinel step 5
    /// wrote for that copy is removed. Folders the move created are removed when empty.
    /// False (nothing changed) when the moved file is no longer in the plugins folder.
    /// </summary>
    internal static bool UndoDxvkCoexistMoveFiles(DxvkCoexistMove m)
    {
        if (!File.Exists(m.PluginPath)) return false;
        File.Move(m.PluginPath, m.RootPath, overwrite: true);
        var sentinel = m.RootPath + ".original";
        if (!m.OriginalExisted && File.Exists(sentinel) && new FileInfo(sentinel).Length == 0)
            File.Delete(sentinel);
        var pluginsFolder = Path.GetDirectoryName(m.PluginPath)!;
        if (m.CreatedPluginsDir && Directory.Exists(pluginsFolder) && !Directory.EnumerateFileSystemEntries(pluginsFolder).Any())
            Directory.Delete(pluginsFolder);
        var osDir = Path.GetDirectoryName(pluginsFolder)!;
        if (m.CreatedOptiScalerDir && Directory.Exists(osDir) && !Directory.EnumerateFileSystemEntries(osDir).Any())
            Directory.Delete(osDir);
        return true;
    }

    /// <summary>Failure path of <see cref="InstallAsync"/>: puts DXVK's DLL back and, when step 4b saved it, its record.</summary>
    private void UndoDxvkCoexistMove(GameCardViewModel card, DxvkCoexistMove move, bool recordChanged)
    {
        try
        {
            if (!UndoDxvkCoexistMoveFiles(move))
            {
                CrashReporter.Log($"[OptiScalerService.UndoDxvkCoexistMove] {card.GameName}: DXVK '{move.DllName}' is no longer in '{move.PluginPath}' — nothing to move back");
                return;
            }
            CrashReporter.Log($"[OptiScalerService.UndoDxvkCoexistMove] {card.GameName}: moved DXVK '{move.DllName}' back to the game folder (install failed)");
            if (!recordChanged) return;
            var dxvkService = _dxvkServiceLazy.Value;
            var dxvkRecord = dxvkService.FindRecord(card.GameName, card.InstallPath);
            if (dxvkRecord == null) return;
            dxvkRecord.PluginFolderDlls.RemoveAll(d => d.Equals(move.DllName, StringComparison.OrdinalIgnoreCase));
            if (!dxvkRecord.InstalledDlls.Contains(move.DllName, StringComparer.OrdinalIgnoreCase))
                dxvkRecord.InstalledDlls.Add(move.DllName);
            dxvkRecord.InOptiScalerPlugins = dxvkRecord.PluginFolderDlls.Count > 0;
            if (dxvkService is DxvkService dxvkSvc)
                dxvkSvc.SaveRecordPublic(dxvkRecord);
            if (card.DxvkRecord != null) card.DxvkRecord = dxvkRecord;
            CrashReporter.Log($"[OptiScalerService.UndoDxvkCoexistMove] {card.GameName}: DXVK record restored");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.UndoDxvkCoexistMove] {card.GameName}: couldn't move DXVK '{move.DllName}' back — {ex.Message}");
        }
    }

    /// <inheritdoc />
    public bool Uninstall(GameCardViewModel card) => Uninstall(card, out _);

    /// <inheritdoc />
    public bool Uninstall(GameCardViewModel card, out IReadOnlyList<string> leftBehind)
    {
        var leftover = new List<string>();
        leftBehind = leftover;
        try
        {
            var gameDir = card.InstallPath; // files that can't be removed (leftover) stay in rhi_install.txt

            // An ini another program holds would be left behind and mark the game as having OptiScaler:
            // stop before anything is changed
            if (!CanReplaceFile(Path.Combine(gameDir, IniFileName)))
            {
                CrashReporter.Log($"[OptiScalerService.Uninstall] {card.GameName}: {IniFileName} is in use — nothing was removed");
                return false;
            }

            // ── 1. Delete all OptiScaler files and restore originals ─────────
            // Prefer rhi_install.txt (game-folder manifest) for the file/folder list —
            // it records exactly what was deployed at install time, independent of whether
            // the staging folder is present or has since been updated to a different version.
            // Fall back to scanning the staging folder if no manifest exists (legacy installs).
            var record0 = _auxInstaller.FindRecord(card.GameName, gameDir, AddonType);
            var installedVariant = record0?.OsVariant ?? "Stable";

            var gameManifest = RhiInstallManifest.Read(gameDir, out var manifestStatus);
            if (manifestStatus is RhiInstallManifest.ReadStatus.Unreadable or RhiInstallManifest.ReadStatus.Corrupt)
                CrashReporter.Log($"[OptiScalerService.Uninstall] rhi_install.txt is {manifestStatus} for {card.GameName} — only files with a .original backup are removed, shared DLSS files are kept");
            var deployedFileNames  = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var deployedFolderNames = new List<string>();

            // A manifest without OptiScaler's file list (only shared-file owners, e.g. an install that failed
            // before writing it) would delete nothing: use the staging scan instead.
            bool hasFileList = HasOptiScalerFileList(gameManifest);
            if (gameManifest != null && hasFileList)
            {
                // ── Manifest path (preferred) ────────────────────────────────
                // Remove the main DLL and INI from the file list — they are handled
                // explicitly in the steps below, not through the generic file loop.
                foreach (var fn in gameManifest.Files)
                {
                    if (fn.Equals(IniFileName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (fn.Equals(gameManifest.InstalledAs, StringComparison.OrdinalIgnoreCase)) continue;
                    deployedFileNames.Add(fn);
                }
                foreach (var dn in gameManifest.Folders)
                    deployedFolderNames.Add(dn);
                CrashReporter.Log($"[OptiScalerService.Uninstall] Using rhi_install.txt manifest for {card.GameName} (v{gameManifest.Version} {gameManifest.Variant})");
            }
            else
            {
                // ── Staging-scan fallback (legacy installs without manifest) ─
                CrashReporter.Log($"[OptiScalerService.Uninstall] No OptiScaler file list in rhi_install.txt for {card.GameName} — falling back to staging dir scan");
                var effectiveStagingDir = (installedVariant == "F5"     && IsStagingReadyF5)     ? F5StagingDir
                    : (installedVariant == "DlssNr"  && IsStagingReadyDlssNr)  ? DlssNrStagingDir
                    : (installedVariant == "Nightly" && IsStagingReadyNightly) ? NightlyStagingDir
                    : (IsStagingReady ? StagingDir : null);

                if (effectiveStagingDir != null)
                {
                    foreach (var stagingFile in Directory.GetFiles(effectiveStagingDir, "*", SearchOption.TopDirectoryOnly))
                    {
                        var fileName = Path.GetFileName(stagingFile);
                        if (fileName.Equals("version.txt", StringComparison.OrdinalIgnoreCase)) continue;
                        if (fileName.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase)) continue;
                        if (fileName.Equals(IniFileName, StringComparison.OrdinalIgnoreCase)) continue;
                        if (fileName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                            || fileName.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)
                            || fileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                            || fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                            || fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                            || fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            || fileName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                            || fileName.Equals("LICENSE", StringComparison.OrdinalIgnoreCase)
                            || fileName.StartsWith("!!", StringComparison.OrdinalIgnoreCase))
                            continue;
                        deployedFileNames.Add(fileName);
                    }
                    foreach (var stagingSubDir in Directory.GetDirectories(effectiveStagingDir))
                    {
                        var dn = Path.GetFileName(stagingSubDir);
                        if (dn.Equals("Licenses", StringComparison.OrdinalIgnoreCase)) continue;
                        if (dn.Equals("redist",   StringComparison.OrdinalIgnoreCase)) continue;
                        if (dn.Equals("docs",     StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsRhiStagingDataDir(dn)) continue; // RHI data in the stable staging folder
                        deployedFolderNames.Add(dn);
                    }
                }
                // Always clean up plugins/ regardless — OptiPatcher lives there
                if (!deployedFolderNames.Contains("plugins", StringComparer.OrdinalIgnoreCase))
                    deployedFolderNames.Add("plugins");
            }

            // Delete the renamed OptiScaler DLL
            // Priority: card VM state → game manifest → aux_installed.json record
            var installedDll = card.OsInstalledFile;
            if (string.IsNullOrEmpty(installedDll))
                installedDll = gameManifest?.InstalledAs;
            if (string.IsNullOrEmpty(installedDll))
            {
                var record = _auxInstaller.FindRecord(card.GameName, gameDir, AddonType);
                installedDll = record?.InstalledAs;
            }

            // Determine if ReShade will be renamed to the same filename as the OptiScaler DLL.
            // If so, skip restoring the .original for that filename — ReShade will claim it.
            string? rsRestoreTarget = null;
            var rsCoexistCheck = Path.Combine(gameDir, ReShadeCoexistName);
            if (File.Exists(rsCoexistCheck))
            {
                rsRestoreTarget = ResolveReShadeFilename(card);
            }

            // DXVK moved its DLL of this name into OptiScaler's plugins folder (OptiScaler\plugins on 10
            // builds, <game>\plugins on 0.9) when OptiScaler was installed (coexistence); step 4c moves it
            // back into the root, so the name must be left free for it.
            bool dxvkReclaims = false;
            bool keepOriginalForDxvk = false;
            if (!string.IsNullOrEmpty(installedDll))
            {
                try
                {
                    var dxvkRec = _dxvkServiceLazy.Value.FindRecord(card.GameName, gameDir);
                    dxvkReclaims = dxvkRec != null
                        && dxvkRec.PluginFolderDlls.Contains(installedDll, StringComparer.OrdinalIgnoreCase)
                        && DxvkService.FindPluginCopy(gameDir, installedDll) != null;
                }
                catch (Exception dxvkEx)
                {
                    CrashReporter.Log($"[OptiScalerService.Uninstall] DXVK record check failed — {dxvkEx.Message}");
                }
            }

            if (!string.IsNullOrEmpty(installedDll))
            {
                var dllPath = Path.Combine(gameDir, installedDll);
                if (File.Exists(dllPath))
                {
                    try
                    {
                        ClearReadOnly(dllPath);
                        File.Delete(dllPath);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Usually the game is running. Nothing has been removed yet, so OptiScaler stays installed.
                        CrashReporter.Log($"[OptiScalerService.Uninstall] {card.GameName}: '{installedDll}' couldn't be deleted — nothing was removed — {ex.Message}");
                        return false;
                    }
                    CrashReporter.Log($"[OptiScalerService.Uninstall] Deleted OptiScaler DLL: {dllPath}");

                    bool rsReclaims = rsRestoreTarget != null
                        && installedDll.Equals(rsRestoreTarget, StringComparison.OrdinalIgnoreCase);
                    if (!rsReclaims && !dxvkReclaims)
                    {
                        RestoreOriginalIfExists(dllPath);
                    }
                    else
                    {
                        // ReShade (step 5) or DXVK (step 4c) takes this name back, so the backup isn't
                        // restored now. A 0-byte sentinel is OptiScaler's own ("nothing was here") and
                        // goes. A real backup (e.g. Special K / ENB, or the game's DLL that DXVK backed
                        // up) stays for ReShade's / DXVK's uninstall to restore.
                        var claimer = rsReclaims ? "ReShade" : "DXVK";
                        var originalPath = dllPath + ".original";
                        if (File.Exists(originalPath))
                        {
                            if (KeepsBackupForReclaim(new FileInfo(originalPath).Length))
                            {
                                keepOriginalForDxvk = !rsReclaims;
                                CrashReporter.Log($"[OptiScalerService.Uninstall] Kept backup '{Path.GetFileName(originalPath)}' — {claimer} will claim '{installedDll}' and restores it on its uninstall");
                            }
                            else
                            {
                                try
                                {
                                    File.Delete(originalPath);
                                    CrashReporter.Log($"[OptiScalerService.Uninstall] Deleted sentinel '{Path.GetFileName(originalPath)}' — {claimer} will claim '{installedDll}'");
                                }
                                catch (Exception delEx) when (delEx is IOException or UnauthorizedAccessException)
                                {
                                    CrashReporter.Log($"[OptiScalerService.Uninstall] Failed to delete sentinel — {delEx.Message}");
                                }
                            }
                        }
                        CrashReporter.Log($"[OptiScalerService.Uninstall] Skipping .original restore for '{installedDll}' — {claimer} will claim this filename");
                    }
                }
            }

            // ── 2. Delete OptiScaler.ini from game folder ────────────────────
            var iniPath = Path.Combine(gameDir, IniFileName);
            if (File.Exists(iniPath))
            {
                try
                {
                    File.Delete(iniPath);
                    CrashReporter.Log($"[OptiScalerService.Uninstall] Deleted {IniFileName}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[OptiScalerService.Uninstall] {IniFileName} not deleted — {ex.Message}");
                }
            }

            // ── 2b–2d. nvngx_dlss / dlssd / dlssg: release only the copies OptiScaler placed ──
            // The game's own DLSS DLLs (no .original, or owned by another component) are left alone.
            bool manifestTrusted = manifestStatus is RhiInstallManifest.ReadStatus.Ok or RhiInstallManifest.ReadStatus.Missing;
            if (!ReleaseSharedDll(gameDir, DlssDllFileName,  gameManifest, manifestTrusted)) leftover.Add(DlssDllFileName);
            if (!ReleaseSharedDll(gameDir, DlssdDllFileName, gameManifest, manifestTrusted)) leftover.Add(DlssdDllFileName);
            if (!ReleaseSharedDll(gameDir, DlssgDllFileName, gameManifest, manifestTrusted)) leftover.Add(DlssgDllFileName);

            // ── 2e. DlssNr/F5 variant: delete nvngx_dlssnr.dll + forwarder, restore originals ──
            // Only run for DlssNr/F5 variants — for Stable/Nightly, nvngx_dlssnr.dll was not
            // deployed by OptiScaler and may belong to the NR section (ShortFuse/DLSS5 Tool).
            // Also skip if NR section currently owns the file (nrMethod set in manifest).
            bool isDlssNrOrF5Uninstall = installedVariant.Equals("DlssNr", StringComparison.OrdinalIgnoreCase)
                                       || installedVariant.Equals("F5", StringComparison.OrdinalIgnoreCase)
                                       // A custom build that needed the NR DLL lists it in rhi_install.txt
                                       || ((OsVariants.IsCustom(installedVariant) || OsVariants.IsFork(installedVariant))
                                           && gameManifest?.Files?.Contains("nvngx_dlssnr.dll", StringComparer.OrdinalIgnoreCase) == true);
            if (isDlssNrOrF5Uninstall && string.IsNullOrEmpty(gameManifest?.NrMethod))
            {
                if (!ReleaseSharedDll(gameDir, "nvngx_dlssnr.dll", gameManifest, manifestTrusted)) leftover.Add("nvngx_dlssnr.dll");
                // F5 also deploys the forwarder — clean it up
                if (installedVariant.Equals("F5", StringComparison.OrdinalIgnoreCase))
                {
                    var gameForwarderPath = Path.Combine(gameDir, DlssNrForwarderName);
                    if (File.Exists(gameForwarderPath) || File.Exists(gameForwarderPath + ".original"))
                    {
                        try
                        {
                            ClearReadOnly(gameForwarderPath);
                            if (File.Exists(gameForwarderPath)) File.Delete(gameForwarderPath);
                            CrashReporter.Log("[OptiScalerService.Uninstall] Deleted nvngx.dll_dlssnr.dll (F5 variant)");
                            RestoreOriginalIfExists(gameForwarderPath);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            CrashReporter.Log($"[OptiScalerService.Uninstall] {DlssNrForwarderName} not deleted — {ex.Message}");
                            leftover.Add(DlssNrForwarderName);
                        }
                    }
                    deployedFileNames.Remove(DlssNrForwarderName); // done here: step 3 would delete a restored original
                }
            }
            else if (isDlssNrOrF5Uninstall && !string.IsNullOrEmpty(gameManifest?.NrMethod))
            {
                CrashReporter.Log($"[OptiScalerService.Uninstall] Skipping nvngx_dlssnr.dll — NR section owns it (nrMethod={gameManifest!.NrMethod})");
            }

            // ── 3. Delete all other deployed files ───────────────────────────
            // When using the manifest's file list, trust it — those files were recorded at install time. When falling back to staging scan, only delete
            // files that have a .original sentinel (i.e. RHI placed them), to avoid deleting
            // game-original files that happen to share a name with a staging file.
            // A manifest without a file list (it only names other components) is a staging scan too.
            bool requireSentinelForDelete = !hasFileList;
            // If NR section owns nvngx_dlssnr.dll (nrMethod is set), skip it here — step 2e
            // already handles the DlssNr case, and non-DlssNr variants must never touch it.
            bool nrOwnesDlssNr = !string.IsNullOrEmpty(gameManifest?.NrMethod);
            // These files are handled explicitly in steps 2b–2e — skip them in the generic loop
            // to avoid double-deletion (restore then immediately re-delete).
            var explicitlyHandled = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                DlssDllFileName,   // nvngx_dlss.dll  — step 2b
                DlssdDllFileName,  // nvngx_dlssd.dll — step 2c
                DlssgDllFileName,  // nvngx_dlssg.dll — step 2d
                "nvngx_dlssnr.dll" // step 2e or NR-owned
            };
            var lumaFiles = LumaService.FilesListedIn(gameDir);
            var notOurs = UnmarkedFiles(gameDir, deployedFileNames.Where(f => !explicitlyHandled.Contains(f)));
            foreach (var fileName in deployedFileNames)
            {
                // Skip files handled by dedicated steps above
                if (explicitlyHandled.Contains(fileName)) continue;
                // Luma installed this file too: it still needs it, and its uninstall puts the game's own back
                if (lumaFiles.Contains(fileName))
                {
                    CrashReporter.Log($"[OptiScalerService.Uninstall] Keeping {fileName} — Luma uses it too");
                    continue;
                }

                var filePath = Path.Combine(gameDir, fileName);
                if (!File.Exists(filePath)) continue;
                if (notOurs.Contains(fileName))
                {
                    CrashReporter.Log($"[OptiScalerService.Uninstall] Keeping {fileName} — it has no .original, so it isn't OptiScaler's any more");
                    continue;
                }

                // Staging-scan fallback: only delete if RHI placed it (sentinel exists)
                if (requireSentinelForDelete && !File.Exists(filePath + ".original"))
                {
                    CrashReporter.Log($"[OptiScalerService.Uninstall] Skipping '{fileName}' — no sentinel, not placed by RHI (staging scan fallback)");
                    continue;
                }

                try
                {
                    ClearReadOnly(filePath);
                    File.Delete(filePath);
                    CrashReporter.Log($"[OptiScalerService.Uninstall] Deleted {fileName}");
                    RestoreOriginalIfExists(filePath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The rest still has to go: stopping here left the record behind, and the next uninstall
                    // then deleted the game files this one had already restored
                    CrashReporter.Log($"[OptiScalerService.Uninstall] {fileName} not deleted — {ex.Message}");
                    leftover.Add(fileName);
                }
            }

            // ── 3b. Clean up deployed subdirectories ─────────────────────────
            foreach (var dirName in deployedFolderNames)
            {
                if (dirName.Equals("Licenses", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (dirName.Equals("docs", StringComparison.OrdinalIgnoreCase))
                    continue;
                // saved-inis / ini-reference listed in rhi_install.txt are copies older versions put in the
                // game folder from RHI's staging folder, so they go too (the staging scan above skips them)
                // Skip the root plugins\ folder — it's a well-known game-owned directory
                // (e.g. Cyberpunk 2077 uses plugins\ for CET, RED4ext, etc.).
                // OptiPatcher.asi in plugins\ is handled safely by step 4b instead.
                if (dirName.Equals("plugins", StringComparison.OrdinalIgnoreCase))
                    continue;

                var gameSubDir = Path.Combine(gameDir, dirName);
                if (!Directory.Exists(gameSubDir)) continue;

                // OptiScaler\plugins is cleaned up in steps 4b–4d, after DXVK DLLs are moved back out
                var osPluginsPrefix = Path.Combine(gameDir, "OptiScaler", "plugins") + Path.DirectorySeparatorChar;
                string[] subFiles;
                try { subFiles = Directory.GetFiles(gameSubDir, "*", SearchOption.AllDirectories); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[OptiScalerService.Uninstall] Couldn't read {gameSubDir} — {ex.Message}");
                    continue;
                }
                foreach (var subFile in subFiles)
                {
                    if (subFile.StartsWith(osPluginsPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        File.Delete(subFile);
                        RestoreOriginalIfExists(subFile);
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[OptiScalerService.Uninstall] Failed to delete {subFile} — {ex.Message}");
                    }
                }

                // Remove the subdirectory if empty
                try
                {
                    if (Directory.Exists(gameSubDir) && !Directory.EnumerateFileSystemEntries(gameSubDir).Any())
                        Directory.Delete(gameSubDir, recursive: true);
                }
                catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.Uninstall] Failed to remove empty game subfolder — {ex.Message}"); }
            }

            var existingRecord = _auxInstaller.FindRecord(card.GameName, gameDir, AddonType);
            if (existingRecord != null)
            {
                _auxInstaller.RemoveRecord(existingRecord);
                CrashReporter.Log($"[OptiScalerService.Uninstall] Removed tracking record for {card.GameName}");
            }

            // Unity Upscaler Bridge: set aside for the next OptiScaler install (its plugins folder goes in step 4d)
            try { UnityBridgeService.TakeOut(gameDir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[OptiScalerService.Uninstall] Unity Upscaler Bridge not set aside — {ex.Message}"); }

            // ── 4b. Clean up OptiPatcher ─────────────────────────────────────
            try
            {
                // OptiScaler\plugins (OptiScaler 10 builds) and plugins\ (0.9 stable, or older RHI)
                foreach (var dir in new[] { Path.Combine(gameDir, "OptiScaler", "plugins"), Path.Combine(gameDir, "plugins") })
                {
                    var optiPatcherPath = Path.Combine(dir, OptiPatcherFileName);
                    if (File.Exists(optiPatcherPath))
                    {
                        File.Delete(optiPatcherPath);
                        CrashReporter.Log($"[OptiScalerService.Uninstall] Deleted OptiPatcher.asi from '{Path.GetRelativePath(gameDir, dir)}'");
                    }
                }

                var pluginsDir = Path.Combine(gameDir, "plugins");
                if (Directory.Exists(pluginsDir) && !Directory.EnumerateFileSystemEntries(pluginsDir).Any())
                {
                    Directory.Delete(pluginsDir);
                    CrashReporter.Log("[OptiScalerService.Uninstall] Removed empty plugins folder");
                }
            }
            catch (Exception opEx)
            {
                CrashReporter.Log($"[OptiScalerService.Uninstall] OptiPatcher cleanup failed — {opEx.Message}");
            }

            // ── 4c. DXVK coexistence — move DXVK DLLs back from plugins folder to game root ──
            try
            {
                var dxvkService = _dxvkServiceLazy.Value;
                var dxvkRecord = dxvkService.FindRecord(card.GameName, gameDir);
                if (dxvkRecord != null && dxvkRecord.PluginFolderDlls.Count > 0)
                {
                    var dllsToMove = new List<string>(dxvkRecord.PluginFolderDlls);

                    foreach (var dll in dllsToMove)
                    {
                        // OptiScaler\plugins (10 builds) or <game>\plugins (0.9; only a DXVK file there)
                        var srcPath = DxvkService.FindPluginCopy(gameDir, dll);
                        var destPath = FileHelper.SafeCombine(gameDir, dll);

                        if (srcPath != null && destPath != null)
                        {
                            File.Move(srcPath, destPath, overwrite: true);
                            CrashReporter.Log($"[OptiScalerService.Uninstall] Moved DXVK '{dll}' back to game root from {Path.GetRelativePath(gameDir, Path.GetDirectoryName(srcPath)!)} (OptiScaler removed)");
                            DxvkService.RemoveEmptyRootPlugins(gameDir, srcPath);

                            // Update the DxvkInstalledRecord
                            dxvkRecord.PluginFolderDlls.Remove(dll);
                            if (!dxvkRecord.InstalledDlls.Contains(dll))
                                dxvkRecord.InstalledDlls.Add(dll);
                            // A real .original under this name (kept in step 1) is now DXVK's to restore
                            if (keepOriginalForDxvk
                                && dll.Equals(installedDll, StringComparison.OrdinalIgnoreCase)
                                && !dxvkRecord.BackedUpFiles.Contains(dll, StringComparer.OrdinalIgnoreCase))
                                dxvkRecord.BackedUpFiles.Add(dll);
                        }
                    }

                    dxvkRecord.InOptiScalerPlugins = dxvkRecord.PluginFolderDlls.Count > 0;
                    if (dxvkService is DxvkService dxvkSvc)
                        dxvkSvc.SaveRecordPublic(dxvkRecord);
                }
            }
            catch (Exception dxvkEx)
            {
                CrashReporter.Log($"[OptiScalerService.Uninstall] DXVK coexistence restore failed — {dxvkEx.Message}");
            }

            // ── 4d. Always remove OptiScaler/ subfolder if present ────────────
            // Done after DXVK restore so any DLLs in OptiScaler/plugins/ are
            // moved back to the game root before the folder is deleted.
            var optiScalerSubDir = Path.Combine(gameDir, "OptiScaler");

            // Components loaded as OptiScaler plugins (Universal MFG Unlocker) move back out first
            if (Directory.Exists(Path.Combine(optiScalerSubDir, "plugins")))
            {
                try { BeforeOptiScalerFolderRemovedHook?.Invoke(card); }
                catch (Exception hookEx) { CrashReporter.Log($"[OptiScalerService.Uninstall] Plugin move-out hook failed — {hookEx.Message}"); }
            }

            if (Directory.Exists(optiScalerSubDir))
            {
                try
                {
                    Directory.Delete(optiScalerSubDir, recursive: true);
                    CrashReporter.Log("[OptiScalerService.Uninstall] Removed OptiScaler/ subfolder");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[OptiScalerService.Uninstall] Failed to remove OptiScaler/ subfolder — {ex.Message}");
                }
            }

            // ── 5. ReShade coexistence — restore ReShade64.dll to correct name ──
            try
            {
                var rsCoexistPath = Path.Combine(gameDir, ReShadeCoexistName);
                if (File.Exists(rsCoexistPath))
                {
                    var resolvedName = ResolveReShadeFilename(card);
                    var resolvedPath = Path.Combine(gameDir, resolvedName);

                    if (!resolvedName.Equals(ReShadeCoexistName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (File.Exists(resolvedPath))
                        {
                            // Target filename is occupied — keep as ReShade64.dll
                            CrashReporter.Log($"[OptiScalerService.Uninstall] Target '{resolvedName}' occupied — keeping ReShade as '{ReShadeCoexistName}'");
                        }
                        else
                        {
                            File.Move(rsCoexistPath, resolvedPath);
                            CrashReporter.Log($"[OptiScalerService.Uninstall] Renamed ReShade '{ReShadeCoexistName}' → '{resolvedName}'");
                        }
                    }

                    // Update ReShade tracking record
                    var rsRecord = _auxInstaller.FindRecord(card.GameName, gameDir, AuxInstallService.TypeReShade)
                                ?? _auxInstaller.FindRecord(card.GameName, gameDir, AuxInstallService.TypeReShadeNormal);
                    if (rsRecord != null)
                    {
                        var actualName = File.Exists(resolvedPath) ? resolvedName : ReShadeCoexistName;
                        rsRecord.InstalledAs = actualName;
                        _auxInstaller.SaveAuxRecord(rsRecord);
                        CrashReporter.Log($"[OptiScalerService.Uninstall] Updated ReShade record InstalledAs → '{actualName}'");

                        // Also update the card's RsRecord reference so UninstallReShade finds the correct file
                        if (card.RsRecord != null)
                        {
                            card.RsRecord.InstalledAs = actualName;
                        }
                    }

                    // Update card RS state
                    card.RsInstalledFile = File.Exists(resolvedPath) ? resolvedName : ReShadeCoexistName;
                }
            }
            catch (Exception rsEx)
            {
                CrashReporter.Log($"[OptiScalerService.Uninstall] ReShade restore failed — {rsEx.Message}");
            }

            // ── 6. Update card VM ────────────────────────────────────────────
            // Engine.ini cleanup and per-game cog settings reset are handled in
            // MainViewModel.Install.cs after Uninstall() returns (post-uninstall hook).

            card.OsStatus = GameStatus.NotInstalled;
            card.OsInstalledFile = null;
            card.OsInstalledVersion = null;

            // ── 7. Clear OptiScaler's part of rhi_install.txt ────────────────
            // Other components' data stays; the file goes only when nothing is left in it.
            // Files that couldn't be deleted stay listed, so the next install or uninstall still knows them.
            RhiInstallManifest.Update(gameDir, m =>
                {
                    if (m == null) return null;
                    ClearOptiScalerFields(m);
                    m.Files = leftover;
                    return m;
                },
                "OptiScalerService.Uninstall", deleteIfEmpty: true);

            CrashReporter.Log($"[OptiScalerService.Uninstall] Uninstall complete for {card.GameName}" +
                (leftover.Count > 0 ? $" — left behind: {string.Join(", ", leftover)}" : ""));
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.Uninstall] {card.GameName} — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// The game's chosen DLSS NR runtime (OptiScaler ⚙ › NR Runtime), set by MainViewModel.
    /// Returns "" for "newest". Without it, the newest runtime is used.
    /// </summary>
    public static Func<GameCardViewModel, string>? NrRuntimeProvider { get; set; }

    /// <summary>The cached nvngx_dlssnr.dll to deploy for this game: its chosen runtime, else the newest.</summary>
    private async Task<string?> GetNrRuntimeForAsync(GameCardViewModel card)
    {
        var svc = _dlssStreamlineServiceLazy.Value;
        var chosen = NrRuntimeProvider?.Invoke(card);
        if (!string.IsNullOrEmpty(chosen))
        {
            var specific = await svc.EnsureSpecificDlssnrCachedAsync(chosen).ConfigureAwait(false);
            if (specific != null) return specific;
            CrashReporter.Log($"[OptiScalerService.GetNrRuntimeForAsync] {card.GameName}: runtime {chosen} not available — using newest");
        }
        return await svc.EnsureNewestDlssnrCachedAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateAsync(
        GameCardViewModel card,
        IProgress<(string message, double percent)>? progress = null,
        string? variantHint = null,
        string? nightlyBuildHint = null)
    {
        try
        {
            progress?.Report((L("Preparing OptiScaler update..."), 5));

            // ── Read variant from tracking record ─────────────────────────
            var record = _auxInstaller.FindRecord(card.GameName, card.InstallPath, AddonType);
            var variant = record?.OsVariant ?? variantHint ?? "Stable";
            CrashReporter.Log($"[OptiScalerService.UpdateAsync] {card.GameName}: record.OsVariant={record?.OsVariant ?? "(null)"}, variantHint={variantHint ?? "(null)"}, effective={variant}");
            bool isNightly = variant.Equals("Nightly", StringComparison.OrdinalIgnoreCase);
            bool isDlssNr  = variant.Equals("DlssNr",  StringComparison.OrdinalIgnoreCase);
            bool isF5      = variant.Equals("F5",      StringComparison.OrdinalIgnoreCase);
            bool isDlssNrOrF5 = isDlssNr || isF5;
            // Custom build (OsCustomBuildService): a fixed copy, never updated, staged in its own folder
            bool isCustom = OsVariants.IsCustom(variant);
            var customBuild = isCustom ? OsCustomBuildService.Get(variant) : null;
            if (isCustom && customBuild == null)
            {
                CrashReporter.Log($"[OptiScalerService] {card.GameName}: custom build {variant} no longer exists — aborting");
                progress?.Report((L("This custom OptiScaler build was removed. Pick another version in the OptiScaler settings."), 0));
                return false;
            }
            // Recommended fork (manifest osForks, OsForkService): downloaded / updated from its GitHub releases
            bool isFork = OsVariants.IsFork(variant);
            var fork = isFork ? OsForkService.Get(variant) : null;
            if (isFork && fork == null)
            {
                CrashReporter.Log($"[OptiScalerService] {card.GameName}: fork {variant} is no longer listed — aborting");
                progress?.Report((L("This OptiScaler fork is no longer available. Pick another version in the OptiScaler settings."), 0));
                return false;
            }
            // A game pinned to a release of Stable / DLSS NR / F5 / a fork (OptiScaler ⚙ › Release). The pin
            // shares the per-game OsNightlyBuild value; an 8-digit nightly date left from an old Nightly pin isn't one.
            bool isPinned = !isNightly && !string.IsNullOrEmpty(nightlyBuildHint)
                && !(nightlyBuildHint!.Length == 8 && nightlyBuildHint.All(char.IsDigit))
                && OsReleaseService.SupportsPinning(variant);
            bool isFixedDir = isCustom || isFork || isPinned; // staged in its own folder, no built-in update flags
            bool isOs10Build = isNightly || isDlssNrOrF5 || customBuild?.IsOs10 == true || fork?.IsOs10 == true;
            bool needsNrDll  = isDlssNrOrF5 || customBuild?.NeedsNrDll == true || fork?.NeedsNrDll == true;

            // For nightly: use the pinned build dir if specified, otherwise the latest staged build
            string effectiveStagingDir;
            string? effectiveNightlyBuild = null;
            if (isNightly)
            {
                effectiveNightlyBuild = !string.IsNullOrEmpty(nightlyBuildHint) ? nightlyBuildHint : GetLatestStagedNightlyBuild();
                effectiveStagingDir = effectiveNightlyBuild != null
                    ? GetNightlyBuildDir(effectiveNightlyBuild)
                    : NightlyStagingDir; // fallback (triggers re-download below)
            }
            else if (isPinned)
            {
                effectiveStagingDir = await OsReleaseService.EnsurePinnedAsync(variant, nightlyBuildHint!, progress, CancellationToken.None) ?? "";
                if (effectiveStagingDir.Length == 0)
                {
                    CrashReporter.Log($"[OptiScalerService] {card.GameName}: pinned release {nightlyBuildHint} of {variant} unavailable — aborting");
                    progress?.Report((L("Release {0} couldn't be downloaded. Pick another in the OptiScaler settings (Release), or Latest.", nightlyBuildHint), 0));
                    return false;
                }
                isOs10Build = Directory.Exists(Path.Combine(effectiveStagingDir, "OptiScaler"));
            }
            else if (customBuild != null)
            {
                effectiveStagingDir = customBuild.Dir;
            }
            else if (fork != null)
            {
                // Downloads the fork's newest release when it isn't staged or is out of date
                effectiveStagingDir = await OsForkService.EnsureStagedAsync(variant, progress, CancellationToken.None) ?? fork.Dir;
                fork = OsForkService.Get(variant) ?? fork;
                isOs10Build = Directory.Exists(Path.Combine(effectiveStagingDir, "OptiScaler"));
            }
            else
            {
                effectiveStagingDir = isDlssNrOrF5 ? (isF5 ? F5StagingDir : DlssNrStagingDir) : StagingDir;
            }

            // ── 1. Force re-download staging to get the latest version ────
            bool hasUpdate = !isFixedDir && (isF5 ? HasUpdateF5 : isDlssNr ? HasUpdateDlssNr : isNightly ? HasUpdateNightly : HasUpdate);
            if (hasUpdate && isNightly && effectiveNightlyBuild == null)
            {
                // Nothing staged yet: the "staging not ready" step below downloads the latest
                CrashReporter.Log("[OptiScalerService.UpdateAsync] Nightly update available — will fetch latest");
            }
            else if (hasUpdate && isNightly && string.IsNullOrEmpty(nightlyBuildHint))
            {
                // Not pinned to a nightly date: stage the newest build before deploying. Before this the
                // latest *staged* build (an older one) was deployed and the flag cleared, so the update
                // was offered again on every check and the new nightly never downloaded.
                var before = effectiveNightlyBuild;
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] Nightly update available (staged {before}) — downloading");
                await EnsureNightlyStagingAsync(progress);
                var after = GetLatestStagedNightlyBuild();
                if (after == null || string.Equals(before, after, StringComparison.Ordinal))
                {
                    CrashReporter.Log($"[OptiScalerService.UpdateAsync] Nightly update couldn't be downloaded — '{card.GameName}' left on {before}");
                    progress?.Report((L("OptiScaler Nightly update couldn't be downloaded"), 0));
                    return false;
                }
                effectiveNightlyBuild = after;
                effectiveStagingDir = GetNightlyBuildDir(after);
            }
            else if (hasUpdate && !isNightly)
            {
                // The staged build is kept until the new one has downloaded and extracted: the Ensure*
                // methods download because HasUpdate* is set, and replace staging only on success
                var before = isF5 ? StagedVersionF5 : isDlssNr ? StagedVersionDlssNr : StagedVersion;
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] Update available ({variant}) — downloading");
                if (isF5) await EnsureF5StagingAsync(progress);
                else if (isDlssNr) await EnsureDlssNrStagingAsync(progress);
                else await EnsureStagingAsync(progress);
                var after = isF5 ? StagedVersionF5 : isDlssNr ? StagedVersionDlssNr : StagedVersion;
                bool ready = isF5 ? IsStagingReadyF5 : isDlssNr ? IsStagingReadyDlssNr : IsStagingReady;
                // Still flagged = the newer build wasn't staged (Ensure* clears the flag when staging is the latest)
                bool stillFlagged = isF5 ? HasUpdateF5 : isDlssNr ? HasUpdateDlssNr : HasUpdate;
                if (ready && stillFlagged && before != null && string.Equals(before, after, StringComparison.Ordinal))
                {
                    // Nothing new to put in the game: leave it as it is
                    CrashReporter.Log($"[OptiScalerService.UpdateAsync] {variant} update couldn't be downloaded — '{card.GameName}' left on {before}");
                    progress?.Report((L("OptiScaler {0} update couldn't be downloaded", variant), 0));
                    return false;
                }
            }

            bool stagingReady = isFixedDir ? File.Exists(Path.Combine(effectiveStagingDir, "OptiScaler.dll"))
                : isF5 ? IsStagingReadyF5
                : isDlssNr ? IsStagingReadyDlssNr
                : isNightly ? (effectiveNightlyBuild != null ? IsNightlyBuildStaged(effectiveNightlyBuild) : IsStagingReadyNightly)
                : IsStagingReady;
            if (isFixedDir && !stagingReady)
            {
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] {variant} has no OptiScaler.dll — aborting");
                progress?.Report((isFork
                    ? L("This OptiScaler fork couldn't be downloaded. Check your connection (or GitHub token) and try again.")
                    : L("This custom OptiScaler build is missing its files. Re-import it in Settings."), 0));
                return false;
            }
            if (!stagingReady)
            {
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] {variant} staging not ready — downloading");
                if (isF5) await EnsureF5StagingAsync(progress);
                else if (isDlssNr) await EnsureDlssNrStagingAsync(progress);
                else if (isNightly)
                {
                    if (effectiveNightlyBuild != null)
                        await EnsureNightlyBuildStagingAsync(effectiveNightlyBuild, progress);
                    else
                        await EnsureNightlyStagingAsync(progress);
                    // Re-resolve the effective build and dir after download
                    effectiveNightlyBuild = GetLatestStagedNightlyBuild();
                    if (effectiveNightlyBuild != null)
                        effectiveStagingDir = GetNightlyBuildDir(effectiveNightlyBuild);
                }
                else await EnsureStagingAsync(progress);
                stagingReady = isF5 ? IsStagingReadyF5
                    : isDlssNr ? IsStagingReadyDlssNr
                    : isNightly ? (effectiveNightlyBuild != null ? IsNightlyBuildStaged(effectiveNightlyBuild) : IsStagingReadyNightly)
                    : IsStagingReady;
                if (!stagingReady)
                {
                    CrashReporter.Log($"[OptiScalerService.UpdateAsync] {variant} staging still not ready after download attempt — aborting");
                    progress?.Report((L("OptiScaler {0} staging not available", variant), 0));
                    return false;
                }
            }

            var gameDir = card.InstallPath;

            // ── 2. Get the installed DLL filename from tracking record ───────
            var installedDll = record?.InstalledAs ?? card.OsInstalledFile;
            if (string.IsNullOrEmpty(installedDll))
            {
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] No installed DLL filename found for {card.GameName} — aborting");
                progress?.Report((L("Update failed: no installed DLL found"), 0));
                return false;
            }

            progress?.Report((L("Updating OptiScaler files..."), 20));

            // Files OptiScaler put in the game folder last time (rhi_install.txt), so a file this build
            // adds that the game also ships gets a .original backup. Null = unknown (very old install).
            var prevOsFiles = GetPreviousOsFiles(gameDir);

            // ── 3. Clean up old deployed files before deploying new ones ────
            // Delete all previously deployed companion files and subdirectories
            // so removed/renamed files from the new version don't linger.
            // OptiScaler.ini is intentionally preserved for merging below.
            // The installed DLL (.original backups) are left alone — they belong to the game.
            var newStagingFileNames = new HashSet<string>(
                Directory.GetFiles(effectiveStagingDir, "*", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName)
                    .Where(f => f != null)
                    .Select(f => f!),
                StringComparer.OrdinalIgnoreCase);

            // Delete companion files in game root that are not in the new staging
            var lumaFiles = LumaService.FilesListedIn(gameDir);
            foreach (var filePath in Directory.GetFiles(gameDir, "*.dll", SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(gameDir, "*.ini", SearchOption.TopDirectoryOnly))
                .Where(fp => !Path.GetFileName(fp).Equals(IniFileName, StringComparison.OrdinalIgnoreCase)))
            {
                var fileName = Path.GetFileName(filePath);
                // Only delete files that were OptiScaler-deployed companions (not game files, not ReShade, not the installed DLL)
                bool isCompanion = CompanionFiles.Any(cf => cf.Equals(fileName, StringComparison.OrdinalIgnoreCase));
                bool isOldStagingFile = !newStagingFileNames.Contains(fileName)
                    && !SupportedDllNames.Any(dn => dn.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    && !fileName.Equals(installedDll, StringComparison.OrdinalIgnoreCase);

                if (isCompanion && isOldStagingFile && !lumaFiles.Contains(fileName))
                {
                    // With a known file list: one with a .original is handled after the new files are in place
                    // (RemoveDroppedFiles), and one that isn't on the list isn't OptiScaler's
                    if (prevOsFiles != null && (File.Exists(filePath + ".original") || !prevOsFiles.Contains(fileName))) continue;
                    try { File.Delete(filePath); RestoreOriginalIfExists(filePath); CrashReporter.Log($"[OptiScalerService.UpdateAsync] Removed stale companion: {fileName}"); }
                    catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.UpdateAsync] Failed to remove {fileName} — {ex.Message}"); }
                }
            }

            // Clean up old staging subdirectories entirely, then redeploy fresh
            foreach (var stagingSubDirPath in Directory.GetDirectories(effectiveStagingDir))
            {
                var dirName = Path.GetFileName(stagingSubDirPath);
                if (dirName.Equals("Licenses", StringComparison.OrdinalIgnoreCase)) continue;
                if (dirName.Equals("redist",   StringComparison.OrdinalIgnoreCase)) continue;
                if (dirName.Equals("docs",     StringComparison.OrdinalIgnoreCase)) continue;
                if (IsRhiStagingDataDir(dirName)) continue; // RHI data in the stable staging folder
                var gameSubDir = Path.Combine(gameDir, dirName);
                if (Directory.Exists(gameSubDir))
                {
                    // Keep OptiScaler\plugins (OptiPatcher, DXVK coexistence DLLs, other plugins) and
                    // OptiScaler\custom (custom upscaler / frame generation providers such as ANR FG)
                    try { DeleteDirKeepingPlugins(gameSubDir); CrashReporter.Log($"[OptiScalerService.UpdateAsync] Cleared old subdir (plugins and custom kept): {dirName}"); }
                    catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.UpdateAsync] Failed to remove subdir {dirName} — {ex.Message}"); }
                }
            }

            // ── 4. Deploy all files from staging, overwriting OptiScaler files ──
            // Originals were already backed up during initial install.
            var stagingFiles = Directory.GetFiles(effectiveStagingDir, "*", SearchOption.TopDirectoryOnly);
            foreach (var stagingFile in stagingFiles)
            {
                var fileName = Path.GetFileName(stagingFile);

                if (fileName.Equals("version.txt", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (fileName.Equals("available_builds.json", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Skip non-game files: scripts, docs, executables, licence files
                if (fileName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("LICENSE", StringComparison.OrdinalIgnoreCase)
                    || fileName.StartsWith("!!", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (fileName.Equals(IniFileName, StringComparison.OrdinalIgnoreCase))
                    continue; // INI is preserved — do not overwrite

                string destPath;
                if (fileName.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase))
                    destPath = FileHelper.SafeCombine(gameDir, installedDll) ?? throw new InvalidDataException(installedDll);
                else
                    destPath = Path.Combine(gameDir, fileName);

                // Files from the previous OptiScaler version are overwritten as they are; a file this
                // build adds that the game ships is backed up first (restored on uninstall).
                PrepareUpdateTarget(destPath, fileName.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase) ? installedDll : fileName, prevOsFiles,
                    isOsDll: fileName.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase));
                File.Copy(stagingFile, destPath, overwrite: true);
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] Replaced {fileName}");
            }

            // ── Deploy subdirectories from staging (e.g. D3D12_Optiscaler) ──
            RemoveCopiedRhiDataDirs(card.InstallPath); // rhi_install.txt is rewritten below without them
            foreach (var stagingSubDir in Directory.GetDirectories(effectiveStagingDir))
            {
                var dirName = Path.GetFileName(stagingSubDir);

                // Skip Licenses folder — not needed in game folder
                if (dirName.Equals("Licenses", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (dirName.Equals("redist", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (dirName.Equals("docs", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsRhiStagingDataDir(dirName)) // RHI data in the stable staging folder (saved-inis, ini-reference)
                    continue;
                // Skip dated nightly build subfolders (8-digit names) — staging-only, not game content
                if (string.IsNullOrEmpty(dirName) || (dirName.Length == 8 && dirName.All(char.IsDigit)))
                    continue;

                var destSubDir = Path.Combine(gameDir, dirName);
                Directory.CreateDirectory(destSubDir);

                foreach (var subFile in Directory.GetFiles(stagingSubDir, "*", SearchOption.AllDirectories))
                {
                    var relativePath = Path.GetRelativePath(stagingSubDir, subFile);
                    var destPath = Path.Combine(destSubDir, relativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    // Don't backup OptiScaler subdirectory files during update
                    File.Copy(subFile, destPath, overwrite: true);
                    CrashReporter.Log($"[OptiScalerService.UpdateAsync] Deployed {dirName}/{relativePath}");
                }
            }

            // ── 5. Do NOT overwrite OptiScaler.ini — merge user settings into new staging INI ──
            // Read existing user INI keys, deploy the fresh staging INI, then re-apply user's
            // non-default values so new nightly defaults are picked up while user changes are kept.
            var gameIniPath = Path.Combine(gameDir, IniFileName);
            var stagedIniPath = Path.Combine(effectiveStagingDir, IniFileName);
            ClearReadOnly(gameIniPath);

            if (File.Exists(gameIniPath) && File.Exists(stagedIniPath))
            {
                // Parse existing user INI into section→key→value
                var userValues = ParseIniSections(gameIniPath);
                // Parse staged (template) INI defaults
                var stagedValues = ParseIniSections(stagedIniPath);

                // Deploy fresh staging INI
                File.Copy(stagedIniPath, gameIniPath, overwrite: true);
                CrashReporter.Log("[OptiScalerService.UpdateAsync] Deployed fresh OptiScaler.ini from staging");

                // Merge user values that differ from the staged defaults back in
                foreach (var (section, keys) in userValues)
                {
                    foreach (var (key, value) in keys)
                    {
                        // Skip if staged template has the same value (user didn't change it)
                        if (stagedValues.TryGetValue(section, out var stagedKeys)
                            && stagedKeys.TryGetValue(key, out var stagedVal)
                            && string.Equals(value, stagedVal, StringComparison.OrdinalIgnoreCase))
                            continue;

                        // User had a different value — write it back
                        SetOptiScalerIniValue(gameDir, section, key, value);
                        CrashReporter.Log($"[OptiScalerService.UpdateAsync] Merged user setting [{section}] {key}={value}");
                    }
                }
            }
            else if (!File.Exists(gameIniPath) && File.Exists(stagedIniPath))
            {
                // No existing INI — just deploy the staged one fresh
                File.Copy(stagedIniPath, gameIniPath, overwrite: true);
                CrashReporter.Log("[OptiScalerService.UpdateAsync] Deployed fresh OptiScaler.ini (no existing INI)");
            }
            else
            {
                CrashReporter.Log("[OptiScalerService.UpdateAsync] Preserved existing OptiScaler.ini (no staged INI available)");
            }
            OsIniEditor.SaveReferenceIni(gameDir, stagedIniPath);

            // ── 4b. Update nvngx_dlss.dll in game folder if staged ──────────
            var stagedDlssUpdate = GetStagedDlssPath();
            if (stagedDlssUpdate != null)
            {
                var gameDlssUpdate = Path.Combine(gameDir, DlssDllFileName);
                PrepareUpdateTarget(gameDlssUpdate, DlssDllFileName, prevOsFiles);
                File.Copy(stagedDlssUpdate, gameDlssUpdate, overwrite: true);
                RhiInstallManifest.AddSharedFileOwner(gameDir, DlssDllFileName, AddonType);
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] Updated {DlssDllFileName} in game folder");
            }

            // ── 4c. Update nvngx_dlssd.dll in game folder if staged ─────────
            var stagedDlssdUpdate = GetStagedDlssdPath();
            if (stagedDlssdUpdate != null)
            {
                var gameDlssdUpdate = Path.Combine(gameDir, DlssdDllFileName);
                PrepareUpdateTarget(gameDlssdUpdate, DlssdDllFileName, prevOsFiles);
                File.Copy(stagedDlssdUpdate, gameDlssdUpdate, overwrite: true);
                RhiInstallManifest.AddSharedFileOwner(gameDir, DlssdDllFileName, AddonType);
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] Updated {DlssdDllFileName} in game folder");
            }

            // ── 4d. Update nvngx_dlssg.dll in game folder if staged ─────────
            var stagedDlssgUpdate = GetStagedDlssgPath();
            if (stagedDlssgUpdate != null)
            {
                var gameDlssgUpdate = Path.Combine(gameDir, DlssgDllFileName);
                PrepareUpdateTarget(gameDlssgUpdate, DlssgDllFileName, prevOsFiles);
                File.Copy(stagedDlssgUpdate, gameDlssgUpdate, overwrite: true);
                RhiInstallManifest.AddSharedFileOwner(gameDir, DlssgDllFileName, AddonType);
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] Updated {DlssgDllFileName} in game folder");
            }

            // ── 4e. DlssNr / F5: re-deploy nvngx_dlssnr.dll (the runtime picked in the ⚙, else newest).
            // Left alone when the Neural Rendering section owns it (rhi_install.txt NrMethod).
            if (needsNrDll && string.IsNullOrEmpty(RhiInstallManifest.Read(gameDir)?.NrMethod))
            {
                try
                {
                    var cachedNrDll = await GetNrRuntimeForAsync(card);
                    if (cachedNrDll != null)
                    {
                        var gameNrPath = Path.Combine(gameDir, "nvngx_dlssnr.dll");
                        PrepareUpdateTarget(gameNrPath, "nvngx_dlssnr.dll", prevOsFiles);
                        File.Copy(cachedNrDll, gameNrPath, overwrite: true);
                        RhiInstallManifest.AddSharedFileOwner(gameDir, "nvngx_dlssnr.dll", AddonType);
                        CrashReporter.Log($"[OptiScalerService.UpdateAsync] Updated nvngx_dlssnr.dll in game folder");
                    }
                }
                catch (Exception nrEx)
                {
                    CrashReporter.Log($"[OptiScalerService.UpdateAsync] NR runtime update failed — {nrEx.Message}");
                }
            }

            progress?.Report((L("Updating tracking record..."), 80));

            // ── 5. Update tracking record with new version ───────────────────
            if (record != null)
            {
                record.InstalledAt = DateTime.UtcNow;
                // Same rule as InstallAsync: Stable is stored as null, every other variant by name
                record.OsVariant = variant.Equals("Stable", StringComparison.OrdinalIgnoreCase) ? null : variant;
                record.OsNightlyBuild = isNightly ? effectiveNightlyBuild : isPinned ? nightlyBuildHint : null;
                _auxInstaller.SaveAuxRecord(record);
                CrashReporter.Log($"[OptiScalerService.UpdateAsync] Updated tracking record for {card.GameName}");
            }

            var newOsVersion = isPinned ? nightlyBuildHint! : customBuild != null ? customBuild.Name : fork != null ? (fork.StagedTag ?? fork.Label) : isF5 ? StagedVersionF5 : isDlssNr ? StagedVersionDlssNr : isNightly ? (effectiveNightlyBuild ?? StagedVersionNightly) : StagedVersion;
            // ── 6. Rewrite rhi_install.txt with the new version ───────────────
            // Manifest is rebuilt from the new staging dir so the file list is current.
            {
                var manifestFiles = new List<string>();
                var manifestFolders = new List<string>();

                foreach (var stagingFile in Directory.GetFiles(effectiveStagingDir, "*", SearchOption.TopDirectoryOnly))
                {
                    var fn = Path.GetFileName(stagingFile);
                    if (fn.Equals("version.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    if (fn.Equals("available_builds.json", StringComparison.OrdinalIgnoreCase)) continue;
                    if (fn.Equals(RhiInstallManifest.FileName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (fn.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        || fn.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                        || fn.Equals("LICENSE", StringComparison.OrdinalIgnoreCase)
                        || fn.StartsWith("!!", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (fn.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase))
                        manifestFiles.Add(installedDll); // record actual filename on disk
                    else if (!fn.Equals(IniFileName, StringComparison.OrdinalIgnoreCase))
                        manifestFiles.Add(fn);
                }
                manifestFiles.Add(IniFileName);
                if (GetStagedDlssPath()  != null) manifestFiles.Add(DlssDllFileName);
                if (GetStagedDlssdPath() != null) manifestFiles.Add(DlssdDllFileName);
                if (GetStagedDlssgPath() != null) manifestFiles.Add(DlssgDllFileName);
                if (needsNrDll) manifestFiles.Add("nvngx_dlssnr.dll");
                if (isF5 && File.Exists(Path.Combine(effectiveStagingDir, DlssNrForwarderName)))
                    manifestFiles.Add(DlssNrForwarderName);

                foreach (var stagingSubDir in Directory.GetDirectories(effectiveStagingDir))
                {
                    var dn = Path.GetFileName(stagingSubDir);
                    if (dn.Equals("Licenses", StringComparison.OrdinalIgnoreCase)) continue;
                    if (dn.Equals("redist",   StringComparison.OrdinalIgnoreCase)) continue;
                    if (dn.Equals("docs",     StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsRhiStagingDataDir(dn)) continue; // RHI data in the stable staging folder
                    manifestFolders.Add(dn);
                }
                manifestFolders.Add("plugins");

                // Files the previous build had and this one doesn't
                var previousManifest = RhiInstallManifest.Read(gameDir);
                manifestFiles.AddRange(RemoveDroppedFiles(gameDir, previousManifest, manifestFiles));
                manifestFolders.AddRange(RemoveDroppedFolders(gameDir, previousManifest, manifestFolders));

                // Only OptiScaler's fields change (see InstallAsync)
                if (!RhiInstallManifest.Update(gameDir,
                        m => SetOptiScalerFields(m, variant, newOsVersion ?? "", installedDll, manifestFiles, manifestFolders),
                        "OptiScalerService.UpdateAsync"))
                    throw new IOException(RhiInstallManifest.FileName);
            }

            // ── 7. Update card VM properties ─────────────────────────────────
            // The silent auto-updater runs this off the UI thread; card properties are bound to the
            // UI, so set them on the UI thread (a wrong-thread COMException here used to abort the
            // update before rhi_install.txt was rewritten, leaving the old version shown).
            RunOnCardThread(card, () =>
            {
                card.OsInstalledVersion = newOsVersion;
                card.OsStatus = GameStatus.Installed;
            }, "UpdateAsync");
            if (isFixedDir) { /* custom builds have no update flag; forks clear theirs when staged */ }
            else if (isF5) HasUpdateF5 = false;
            else if (isDlssNr) HasUpdateDlssNr = false;
            else if (isNightly) HasUpdateNightly = false;
            else HasUpdate = false;

            progress?.Report((L("OptiScaler updated!"), 100));
            CrashReporter.Log($"[OptiScalerService.UpdateAsync] Update complete for {card.GameName}");
            return true;
        }
        catch (Exception ex)
        {
            // Type + stack included: some failures here (e.g. WinUI COM errors) have an empty Message
            CrashReporter.Log($"[OptiScalerService.UpdateAsync] {card.GameName} — {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}\n{ex.StackTrace}");
            progress?.Report((L("Update failed: {0}", ex.Message), 0));
            return false;
        }
    }

    /// <summary>
    /// Runs <paramref name="set"/> on the card's UI thread: directly when already there (or when the card
    /// has no dispatcher), otherwise queued. Card properties are bound to the UI and throw a wrong-thread
    /// COMException if set from a background thread (silent auto-update).
    /// </summary>
    private static void RunOnCardThread(GameCardViewModel card, Action set, string caller)
    {
        var dq = card.DispatcherQueue;
        if (dq == null || dq.HasThreadAccess) { set(); return; }
        bool queued = dq.TryEnqueue(() =>
        {
            try { set(); }
            catch (Exception ex) { CrashReporter.Log($"[OptiScalerService.{caller}] Card update failed for {card.GameName} — {ex.Message}"); }
        });
        if (!queued) CrashReporter.Log($"[OptiScalerService.{caller}] Could not queue card update for {card.GameName} (UI shutting down)");
    }

    // ── INI management ────────────────────────────────────────────────────────

    public void SeedUserInis()
    {
        Directory.CreateDirectory(AuxInstallService.InisDir);
        var configs = new[]
        {
            ("NVIDIA", true,  "Stable"),
            ("AMD",    true,  "Stable"),
            ("AMD",    false, "Stable"),
            ("NVIDIA", true,  "Nightly"),
            ("AMD",    true,  "Nightly"),
            ("AMD",    false, "Nightly"),
            ("NVIDIA", true,  "DlssNr"),
            ("AMD",    true,  "DlssNr"),
            ("AMD",    false, "DlssNr"),
            ("NVIDIA", true,  "F5"),
            ("AMD",    true,  "F5"),
            ("AMD",    false, "F5"),
        };
        foreach (var (gpu, dlss, variant) in configs)
        {
            var userPath = GetUserIniPath(gpu, dlss, variant);
            var bundledPath = GetBundledIniPath(gpu, dlss, variant);
            if (!File.Exists(userPath) && File.Exists(bundledPath))
            {
                try
                {
                    File.Copy(bundledPath, userPath, overwrite: false);
                    CrashReporter.Log($"[OptiScalerService.SeedUserInis] Seeded {Path.GetFileName(userPath)}");
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[OptiScalerService.SeedUserInis] Failed to seed {Path.GetFileName(userPath)} — {ex.Message}");
                }
            }
        }
    }

    /// <inheritdoc />
    public void CopyIniToGame(GameCardViewModel card, string? hotkey = null, string gpuType = "NVIDIA", bool dlssInputs = true)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;

        // Variant from the tracking record ("Nightly", "DlssNr", "F5"; null = Stable)
        var record = _auxInstaller.FindRecord(card.GameName, card.InstallPath, AddonType);
        var variant = record?.OsVariant ?? "Stable";

        // Same template the install uses (GPU type + DLSS inputs + variant), then the
        // variant's NVIDIA template, then the legacy single OptiScaler.ini.
        var sourceIni = GetUserIniPath(gpuType, dlssInputs, variant);
        if (!File.Exists(sourceIni))
            sourceIni = GetUserIniPath("NVIDIA", true, variant);
        if (!File.Exists(sourceIni))
            sourceIni = OsIniPath;

        if (!File.Exists(sourceIni))
        {
            CrashReporter.Log("[OptiScalerService.CopyIniToGame] No matching INI in INIs folder — aborting copy.");
            return;
        }

        var destIni = Path.Combine(card.InstallPath, IniFileName);
        ClearReadOnly(destIni);
        File.Copy(sourceIni, destIni, overwrite: true);
        EnforceLoadReshade(destIni);
        EnforceLoadAsiPlugins(destIni);
        if (!string.IsNullOrEmpty(hotkey))
            WriteShortcutKey(destIni, hotkey);
        CrashReporter.Log($"[OptiScalerService.CopyIniToGame] Copied {Path.GetFileName(sourceIni)} → OptiScaler.ini in '{card.InstallPath}' with LoadReshade=true, LoadAsiPlugins=true enforced.");
    }

    /// <summary>
    /// Before copying an OptiScaler file to the game folder, checks if a game-owned
    /// original already exists at the destination. If so, renames it to
    /// &lt;filename&gt;.original so it can be restored on uninstall.
    /// Skips backup if a .original already exists (from a previous install). Luma's copy, in a game that has no such
    /// file, gets the 0-byte sentinel: it mustn't come back as the game's.
    /// </summary>
    private static void BackupOriginalIfExists(string destPath)
    {
        AuxInstallService.SentinelBackupReplacingOwn(destPath,
            LumaService.IsLumaCopy(Path.GetDirectoryName(destPath)!, Path.GetFileName(destPath)));
    }

    /// <summary>
    /// After removing an OptiScaler file from the game folder, checks if a
    /// &lt;filename&gt;.original backup exists. If so, restores it to the original name.
    /// </summary>
    private static void RestoreOriginalIfExists(string filePath)
    {
        AuxInstallService.SentinelRestore(filePath);
    }

    /// <summary>
    /// Uninstall: removes or restores a shared DLSS DLL (nvngx_dlss / dlssd / dlssg / dlssnr) only when
    /// OptiScaler placed it (see <see cref="CanReleaseSharedDll"/>). Goes through the .original sentinel:
    /// 0-byte = OptiScaler added the file, delete it; non-empty = restore the game's copy.
    /// OptiScaler's owner entry is cleared when rhi_install.txt is updated at the end of uninstall.
    /// False when it was OptiScaler's but couldn't be removed (in use): its .original is still there.
    /// </summary>
    private static bool ReleaseSharedDll(string gameDir, string fileName, RhiInstallManifest? manifest, bool manifestTrusted)
    {
        var path = Path.Combine(gameDir, fileName);
        bool originalExists = File.Exists(path + ".original");
        if (!File.Exists(path) && !originalExists) return true;
        if (LumaService.FilesListedIn(gameDir).Contains(fileName))
        {
            CrashReporter.Log($"[OptiScalerService.Uninstall] Keeping {fileName} — Luma uses it too");
            return true;
        }

        if (!manifestTrusted)
        {
            CrashReporter.Log($"[OptiScalerService.Uninstall] Keeping {fileName} — rhi_install.txt couldn't be read");
            return true;
        }
        if (!CanReleaseSharedDll(manifest, fileName, originalExists))
        {
            CrashReporter.Log($"[OptiScalerService.Uninstall] Keeping {fileName} — " +
                (originalExists ? "another component owns it, or OptiScaler didn't deploy it" : "no .original backup (the game's own file, or nothing to restore)"));
            return true;
        }
        ClearReadOnly(path);
        RestoreOriginalIfExists(path);
        if (File.Exists(path + ".original")) return false;
        CrashReporter.Log($"[OptiScalerService.Uninstall] Released {fileName}");
        return true;
    }

    /// <summary>
    /// True when OptiScaler placed <paramref name="fileName"/> and may remove it on uninstall:
    /// a <c>.original</c> backup/sentinel must exist, and rhi_install.txt must list OptiScaler as its only
    /// owner. Installs from before owner tracking (no owner entry) count when OptiScaler's file list has
    /// the file; installs from before rhi_install.txt (<paramref name="manifest"/> null) rely on the
    /// .original alone. Without a .original, the file is the game's own (OptiScaler never copied it).
    /// </summary>
    internal static bool CanReleaseSharedDll(RhiInstallManifest? manifest, string fileName, bool originalExists)
    {
        if (!originalExists) return false;
        if (manifest == null) return true;
        if (manifest.SharedFiles.TryGetValue(fileName, out var owners) && owners.Count > 0)
            return owners.All(o => o.Equals(AddonType, StringComparison.OrdinalIgnoreCase));
        return manifest.Files.Contains(fileName, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when rhi_install.txt lists the files OptiScaler deployed. Otherwise uninstall guesses them from the
    /// staging folder, and may only delete those with a <c>.original</c> beside them: the rest are the game's own.
    /// </summary>
    internal static bool HasOptiScalerFileList(RhiInstallManifest? manifest) => manifest is { Files.Count: > 0 };

    /// <summary>
    /// The root files RHI's OptiScaler install in this folder uses; empty when it isn't installed (files an uninstall
    /// couldn't remove don't count, nor does an OptiScaler whose DLL was deleted by hand).
    /// </summary>
    internal static HashSet<string> FilesListedIn(string gameDir)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var m = RhiInstallManifest.Read(gameDir);
        if (m == null || !m.Component.Equals(AddonType, StringComparison.OrdinalIgnoreCase)) return files;
        if (!string.IsNullOrEmpty(m.InstalledAs) && FileHelper.SafeCombine(gameDir, m.InstalledAs) is { } dll
            && !SafeModeService.ExistsOrAside(dll)) return files;
        files.UnionWith(m.Files);
        files.UnionWith(m.SharedFiles.Where(s => s.Value.Contains(AddonType, StringComparer.OrdinalIgnoreCase)).Select(s => s.Key));
        return files;
    }

    /// <summary>
    /// The root files OptiScaler deployed by its last install / update: rhi_install.txt's file list plus
    /// the shared files it owns. Null when that can't be known (no OptiScaler entry, or the file can't be read).
    /// </summary>
    private static HashSet<string>? GetPreviousOsFiles(string gameDir)
    {
        var m = RhiInstallManifest.Read(gameDir, out var status);
        if (status != RhiInstallManifest.ReadStatus.Ok || m == null
            || !m.Component.Equals(AddonType, StringComparison.OrdinalIgnoreCase) || m.Files.Count == 0)
        {
            CrashReporter.Log($"[OptiScalerService.UpdateAsync] No OptiScaler file list in rhi_install.txt ({status}) — existing files are overwritten without backup");
            return null;
        }
        var set = new HashSet<string>(m.Files, StringComparer.OrdinalIgnoreCase);
        foreach (var (file, owners) in m.SharedFiles)
            if (owners.Contains(AddonType, StringComparer.OrdinalIgnoreCase)) set.Add(file);
        // The game's own file came back at one of these names: back it up again instead of overwriting it
        set.ExceptWith(UnmarkedFiles(gameDir, set.Where(f => !f.Equals(m.InstalledAs, StringComparison.OrdinalIgnoreCase)
                                                             && !f.Equals(IniFileName, StringComparison.OrdinalIgnoreCase)).ToList()));
        return set;
    }

    /// <summary>
    /// The files among <paramref name="listed"/> (OptiScaler's list in rhi_install.txt) that are in the folder without a
    /// <c>.original</c>, while others have one. RHI marks every root file it deploys, so such a file is the game's own,
    /// put back by another component's uninstall (Luma ships some of the same DLLs), or one that was never replaced.
    /// Empty when none has one: an install from before the markers (Sept 2026), where nothing can be told. The companions
    /// only OptiScaler ships are never the game's.
    /// </summary>
    internal static HashSet<string> UnmarkedFiles(string gameDir, IEnumerable<string> listed)
    {
        var unmarked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool anyMarked = false;
        foreach (var name in listed)
        {
            if (FileHelper.SafeCombine(gameDir, name) is not { } path) continue;
            if (File.Exists(path + ".original")) anyMarked = true;
            else if (File.Exists(path) && !CompanionFiles.Contains(name, StringComparer.OrdinalIgnoreCase)) unmarked.Add(name);
        }
        if (!anyMarked) unmarked.Clear();
        return unmarked;
    }

    /// <summary>
    /// UpdateAsync, before copying over <paramref name="destPath"/>: decides whether the file there needs a
    /// .original backup (see <see cref="UpdateNeedsBackup"/>) and makes it. An absent file gets the 0-byte
    /// sentinel, so uninstall deletes OptiScaler's copy.
    /// </summary>
    private static void PrepareUpdateTarget(string destPath, string fileName, HashSet<string>? prevOsFiles, bool isOsDll = false)
    {
        if (!UpdateNeedsBackup(File.Exists(destPath), fileName, prevOsFiles, isOsDll)) return;
        BackupOriginalIfExists(destPath);
        if (File.Exists(destPath + ".original") && new FileInfo(destPath + ".original").Length > 0)
            CrashReporter.Log($"[OptiScalerService.UpdateAsync] Backed up the game's {fileName} before updating");
    }

    /// <summary>
    /// True when UpdateAsync must run the sentinel backup before overwriting <paramref name="fileName"/>:
    /// the file is absent (write the 0-byte sentinel), or it exists and OptiScaler didn't deploy it last
    /// time (the game's file). Files OptiScaler deployed before, the OptiScaler DLL itself, and files of an
    /// install with no known file list (<paramref name="prevOsFiles"/> null) are overwritten as they are,
    /// so OptiScaler's own old copy is never saved as the game's "original".
    /// </summary>
    internal static bool UpdateNeedsBackup(bool fileExists, string fileName, HashSet<string>? prevOsFiles, bool isOsDll)
    {
        if (!fileExists) return true;
        if (isOsDll || prevOsFiles == null) return false;
        return !prevOsFiles.Contains(fileName);
    }

    /// <summary>
    /// Uninstall, when ReShade or DXVK takes the OptiScaler DLL's name back: keep a non-empty
    /// <c>.original</c> (a real backup, restored by that component's uninstall); a 0-byte one is
    /// OptiScaler's sentinel and is deleted.
    /// </summary>
    internal static bool KeepsBackupForReclaim(long originalLength) => originalLength > 0;

    /// <summary>
    /// Writes OptiScaler's install into <paramref name="m"/> (a new manifest when null), keeping every
    /// other component's data. OptiScaler stays an owner of the shared files it already owned.
    /// </summary>
    internal static RhiInstallManifest SetOptiScalerFields(RhiInstallManifest? m, string variant, string version,
        string installedAs, List<string> files, List<string> folders)
    {
        m ??= new RhiInstallManifest();
        m.Component   = AddonType;
        m.Variant     = variant;
        m.Version     = version;
        m.InstalledAs = installedAs;
        m.InstalledAt = DateTime.UtcNow;
        m.Files       = files;
        m.Folders     = folders;
        return m;
    }

    /// <summary>
    /// Removes OptiScaler's install from <paramref name="m"/>: its version / file / folder fields and its
    /// entries in the shared-file owner lists. NR method, other components and the DLSS5 Tool build stay.
    /// </summary>
    internal static RhiInstallManifest ClearOptiScalerFields(RhiInstallManifest m)
    {
        m.Component   = "RHI";
        m.Variant     = "Stable";
        m.Version     = "";
        m.InstalledAs = "";
        m.Files       = [];
        m.Folders     = [];
        foreach (var key in m.SharedFiles.Keys.ToList())
        {
            var owners = m.SharedFiles[key];
            owners.RemoveAll(o => o.Equals(AddonType, StringComparison.OrdinalIgnoreCase));
            if (owners.Count == 0) m.SharedFiles.Remove(key);
        }
        return m;
    }

    /// <summary>
    /// Parses an INI file into a nested dict: section → key → value.
    /// Handles duplicate sections by merging keys (last value wins).
    /// </summary>
    private static Dictionary<string, Dictionary<string, string>> ParseIniSections(string iniPath)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var currentSection = "";
        foreach (var rawLine in File.ReadAllLines(iniPath))
        {
            var line = rawLine.Trim();
            if (line.StartsWith(";") || line.StartsWith("#") || string.IsNullOrWhiteSpace(line)) continue;
            if (line.StartsWith("[") && line.EndsWith("]"))
            {
                currentSection = line[1..^1].Trim();
                if (!result.ContainsKey(currentSection))
                    result[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                var eqIdx = line.IndexOf('=');
                if (eqIdx <= 0) continue;
                var key = line[..eqIdx].Trim();
                var value = line[(eqIdx + 1)..].Trim();
                if (!result.ContainsKey(currentSection))
                    result[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                result[currentSection][key] = value;
            }
        }
        return result;
    }

    /// <summary>
    /// Reads the INI file at <paramref name="iniPath"/>, finds the <c>LoadReshade=</c> line
    /// (case-insensitive), replaces it with <c>LoadReshade=true</c>, or appends the line
    /// if it is missing. Writes the result back to the file.
    /// </summary>
    public static void EnforceLoadReshade(string iniPath)
    {
        var lines = File.ReadAllLines(iniPath).ToList();
        bool found = false;
        for (int i = 0; i < lines.Count; /* manual increment */)
        {
            if (lines[i].TrimStart().StartsWith("LoadReshade=", StringComparison.OrdinalIgnoreCase))
            {
                if (!found)
                {
                    // First occurrence — replace with enforced value
                    lines[i] = "LoadReshade=true";
                    found = true;
                    i++;
                }
                else
                {
                    // Duplicate — remove it
                    lines.RemoveAt(i);
                }
            }
            else
            {
                i++;
            }
        }
        if (!found)
            lines.Add("LoadReshade=true");
        File.WriteAllLines(iniPath, lines);
    }

    // ── Plugins folder ────────────────────────────────────────────────────────

    /// <summary>
    /// Folder OptiScaler loads plugins (*.asi, same-name DLLs) from. OptiScaler 10 builds
    /// (nightly, F5, DLSS NR) install an OptiScaler\ subfolder and look in OptiScaler\plugins;
    /// the 0.9 stable build has no subfolder and looks in &lt;game&gt;\plugins.
    /// </summary>
    public static string GetPluginsDir(string gameDir) =>
        Directory.Exists(Path.Combine(gameDir, "OptiScaler"))
            ? Path.Combine(gameDir, "OptiScaler", "plugins")
            : Path.Combine(gameDir, "plugins");

    /// <summary>
    /// Older versions copied RHI's own saved-inis / ini-reference folders from the stable staging folder into
    /// the game and listed them in rhi_install.txt. Removes those copies, only when rhi_install.txt lists them.
    /// </summary>
    internal static void RemoveCopiedRhiDataDirs(string gameDir)
    {
        var manifest = RhiInstallManifest.Read(gameDir);
        if (manifest?.Folders == null) return;
        foreach (var name in RhiStagingDataDirs)
        {
            if (!manifest.Folders.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            var dir = Path.Combine(gameDir, name);
            if (!Directory.Exists(dir)) continue;
            try
            {
                Directory.Delete(dir, recursive: true);
                CrashReporter.Log($"[OptiScalerService.RemoveCopiedRhiDataDirs] Removed '{name}' copied into '{gameDir}' by an older version");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[OptiScalerService.RemoveCopiedRhiDataDirs] Couldn't remove '{name}' in '{gameDir}' — {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Before this fix RHI always put OptiPatcher.asi in &lt;game&gt;\plugins, which OptiScaler 10
    /// builds never read. Moves it into OptiScaler\plugins and removes the old root plugins
    /// folder if that leaves it empty (the root folder can belong to the game, so never forced).
    /// </summary>
    public static void MoveOptiPatcherToPluginsDir(string gameDir)
    {
        if (string.IsNullOrEmpty(gameDir)) return;
        var rootPlugins = Path.Combine(gameDir, "plugins");
        var target      = GetPluginsDir(gameDir);
        if (target.Equals(rootPlugins, StringComparison.OrdinalIgnoreCase)) return; // 0.9 layout — already right
        var oldAsi = Path.Combine(rootPlugins, OptiPatcherFileName);
        if (!File.Exists(oldAsi)) return;
        try
        {
            Directory.CreateDirectory(target);
            File.Move(oldAsi, Path.Combine(target, OptiPatcherFileName), overwrite: true);
            CrashReporter.Log($"[OptiScalerService.MoveOptiPatcherToPluginsDir] Moved OptiPatcher.asi to OptiScaler\\plugins in '{gameDir}'");
            if (!Directory.EnumerateFileSystemEntries(rootPlugins).Any())
                Directory.Delete(rootPlugins);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.MoveOptiPatcherToPluginsDir] Failed for '{gameDir}' — {ex.Message}");
        }
    }

    /// <inheritdoc />
    public void MoveOptiPatcherForAllGames()
    {
        foreach (var rec in LoadAllRecords().Where(r => !string.IsNullOrEmpty(r.InstallPath)))
            MoveOptiPatcherToPluginsDir(rec.InstallPath);
    }

    /// <summary>
    /// Empties <paramref name="dir"/> except its plugins and custom subfolders, which hold things other
    /// components put there (OptiPatcher, DXVK coexistence DLLs, Universal MFG Unlocker; custom
    /// upscaler and frame generation providers such as ANR FG).
    /// </summary>
    internal static void DeleteDirKeepingPlugins(string dir)
    {
        foreach (var file in Directory.GetFiles(dir))
            File.Delete(file);
        foreach (var sub in Directory.GetDirectories(dir))
        {
            var name = Path.GetFileName(sub);
            if (name.Equals("plugins", StringComparison.OrdinalIgnoreCase)
                || name.Equals(CustomProvidersFolder, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.Delete(sub, recursive: true);
        }
    }

    /// <summary>
    /// Reads the INI file at <paramref name="iniPath"/>, finds the <c>LoadAsiPlugins=</c> line
    /// (case-insensitive), replaces it with <c>LoadAsiPlugins=true</c>, or appends the line
    /// if it is missing. Writes the result back to the file.
    /// </summary>
    public static void EnforceLoadAsiPlugins(string iniPath)
    {
        var lines = File.ReadAllLines(iniPath).ToList();
        bool found = false;
        for (int i = 0; i < lines.Count; /* manual increment */)
        {
            if (lines[i].TrimStart().StartsWith("LoadAsiPlugins=", StringComparison.OrdinalIgnoreCase))
            {
                if (!found)
                {
                    lines[i] = "LoadAsiPlugins=true";
                    found = true;
                    i++;
                }
                else
                {
                    // Duplicate — remove it
                    lines.RemoveAt(i);
                }
            }
            else
            {
                i++;
            }
        }
        if (!found)
            lines.Add("LoadAsiPlugins=true");
        File.WriteAllLines(iniPath, lines);
    }

    // ── Detection ─────────────────────────────────────────────────────────────

    /// <inheritdoc />
    public string? DetectInstallation(string installPath)
    {
        try
        {
            if (!Directory.Exists(installPath)) return null;
            // Custom DLLs the user installed through RHI are never OptiScaler (even a custom OptiScaler build)
            var customDlls = CustomDllService.OwnersInFolder(installPath);

            // Fast path: only check the known DLL names that OptiScaler can be installed as (plus
            // OptiScaler.asi, "Load OptiScaler as ASI"). This avoids scanning every DLL in large game
            // folders (e.g. Alan Wake 2 has hundreds).
            foreach (var dllName in SupportedDllNames.Append(AsiName))
            {
                if (customDlls.ContainsKey(dllName)) continue;
                var candidatePath = Path.Combine(installPath, dllName);
                if (File.Exists(candidatePath) && IsOptiScalerFile(candidatePath))
                    return dllName;
            }

            // Secondary marker: check for OptiScaler.ini presence
            var iniPath = Path.Combine(installPath, IniFileName);
            if (File.Exists(iniPath))
            {
                // DLSS Enabler 4.x has OptiScaler built in and writes its own OptiScaler.ini: that ini isn't
                // OptiScaler's. Taking it as a marker recorded ReShade's dxgi.dll as OptiScaler (Townfall, Nov 2026).
                var deDll = SupportedDllNames.FirstOrDefault(n => DlssEnablerService.IsDlssEnablerDll(Path.Combine(installPath, n)));
                if (deDll != null)
                {
                    CrashReporter.Log($"[OptiScalerService.DetectInstallation] OptiScaler.ini in '{installPath}' belongs to DLSS Enabler ('{deDll}') — not OptiScaler");
                    return null;
                }

                // INI exists but no supported DLL matched — check supported DLL names
                // by existence only (in case the binary signature scan missed it), skipping
                // DLLs that say they are another mod (ReShade, ASI Loader, RTX Encore, ...)
                foreach (var dllName in SupportedDllNames)
                {
                    if (customDlls.ContainsKey(dllName)) continue;
                    var candidatePath = Path.Combine(installPath, dllName);
                    if (!File.Exists(candidatePath)) continue;
                    var other = OtherProxyProduct(candidatePath);
                    if (other != null)
                    {
                        CrashReporter.Log($"[OptiScalerService.DetectInstallation] OptiScaler.ini found, but '{dllName}' is {other} — skipped");
                        continue;
                    }
                    CrashReporter.Log($"[OptiScalerService.DetectInstallation] OptiScaler.ini found with candidate DLL '{dllName}' in '{installPath}'");
                    return dllName;
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.DetectInstallation] Error scanning '{installPath}' — {ex.Message}");
        }
        return null;
    }

    /// <summary>Product names (or parts of them) of other mods that use the same proxy DLL names as OptiScaler.</summary>
    private static readonly string[] OtherProxyProducts =
    {
        "ReShade", "DLSS Enabler", "ASI Loader", "ASI-Loader", "RTX Encore", "UE4SS", "Special K",
        "DXVK", "dgVoodoo", "MFG Unlocker", "MFGUnlocker", "Display Commander", "ENBSeries",
    };

    /// <summary>
    /// The product name a DLL reports when it is a known other mod (ReShade, DLSS Enabler, Ultimate ASI Loader,
    /// RTX Encore, ...), or null (OptiScaler, a custom OptiScaler build, unknown, or unreadable).
    /// </summary>
    public static string? OtherProxyProduct(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            foreach (var s in new[] { fvi.ProductName, fvi.FileDescription })
            {
                if (string.IsNullOrWhiteSpace(s)) continue;
                if (s.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase)) return null;
                if (OtherProxyProducts.Any(p => s.Contains(p, StringComparison.OrdinalIgnoreCase))) return s.Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.OtherProxyProduct] Couldn't read '{path}' — {ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// True when an OptiScaler record points at a DLL that is really another mod and RHI never installed OptiScaler
    /// there (rhi_install.txt has no OptiScaler install). Such records came from the old OptiScaler.ini fallback
    /// in <see cref="DetectInstallation"/> (DLSS Enabler's ini + ReShade's dxgi.dll). <paramref name="product"/> = what the DLL is.
    /// </summary>
    public static bool IsMisdetectedRecord(string installPath, string installedAs, out string? product)
    {
        product = null;
        var m = RhiInstallManifest.Read(installPath);
        if (m != null && string.Equals(m.Component, AddonType, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(m.InstalledAs))
            return false; // RHI installed OptiScaler here
        product = OtherProxyProduct(Path.Combine(installPath, installedAs));
        return product != null;
    }

    /// <inheritdoc />
    public bool IsOptiScalerFile(string filePath)
    {
        return IsOptiScalerFileStatic(filePath);
    }

    /// <summary>
    /// Static version of <see cref="IsOptiScalerFile"/> for use by the foreign DLL
    /// protection system (<see cref="AuxInstallService.IdentifyDxgiFile"/>).
    /// Uses FileVersionInfo.FileDescription (PE version resource) for a fast, reliable check.
    /// OptiScaler always has FileDescription = "OptiScaler" and CompanyName = "nitec".
    /// Falls back to binary signature scan if the version resource is absent or unreadable.
    /// </summary>
    public static bool IsOptiScalerFileStatic(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return false;

            // Fast path: check PE version resource — OptiScaler always reports
            // FileDescription = "OptiScaler" and CompanyName = "nitec".
            // This avoids reading 32 MB of binary and is unambiguous.
            bool versionResourceReadable = false;
            try
            {
                var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(filePath);
                versionResourceReadable = true;
                if (string.Equals(fvi.FileDescription, "OptiScaler", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(fvi.CompanyName, "nitec", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch
            {
                // Version resource unreadable — fall through to binary scan
            }

            // Binary scan fallback: only run when the version resource was unreadable.
            // If FileVersionInfo returned a description for a different tool (e.g. SCSKiller),
            // that's a definitive "not OptiScaler" — no need to scan.
            if (versionResourceReadable) return false;

            // Fallback: streamed binary scan for unique internal strings (zero 32 MB LOH allocation).
            // OptiScaler's string data lives near the END of its ~24 MB binary,
            // so the cap must be at least 32 MB to reach it.
            if (FileHelper.FileContainsAnySequence(filePath, OptiScalerSignatures, maxBytes: 32 * 1024 * 1024))
                return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.IsOptiScalerFile] Error scanning '{filePath}' — {ex.Message}");
        }
        return false;
    }

    // ── Tracking records ──────────────────────────────────────────────────────

    /// <inheritdoc />
    public List<AuxInstalledRecord> LoadAllRecords()
    {
        try
        {
            return _auxInstaller.LoadAll()
                .Where(r => r.AddonType.Equals(AddonType, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.LoadAllRecords] Failed to load records — {ex.Message}");
            return new List<AuxInstalledRecord>();
        }
    }

    /// <inheritdoc />
    public AuxInstalledRecord? FindRecord(string gameName, string installPath)
    {
        try
        {
            return _auxInstaller.FindRecord(gameName, installPath, AddonType);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.FindRecord] Failed to find record for '{gameName}' — {ex.Message}");
            return null;
        }
    }

    // ── DLL naming ────────────────────────────────────────────────────────────

    // ── Hotkey ────────────────────────────────────────────────────────────────

    /// <inheritdoc />
    public void SetHotkey(string hotkeyValue)
    {
        try
        {
            Directory.CreateDirectory(AuxInstallService.InisDir);
            // Write hotkey to all existing user INI files (all variants + GPU configs)
            foreach (var iniPath in AllUserIniPaths())
            {
                if (File.Exists(iniPath))
                {
                    WriteShortcutKey(iniPath, hotkeyValue);
                    CrashReporter.Log($"[OptiScalerService.SetHotkey] Wrote ShortcutKey={hotkeyValue} to {Path.GetFileName(iniPath)}");
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.SetHotkey] Failed — {ex.Message}");
        }
    }

    /// <summary>
    /// Reads the INI file at <paramref name="iniPath"/>, finds the <c>ShortcutKey=</c> line
    /// (case-insensitive), replaces it with <c>ShortcutKey=&lt;value&gt;</c>, or appends the line
    /// if it is missing. Writes the result back to the file. If the file does not exist,
    /// creates it with just the ShortcutKey line.
    /// </summary>
    public static void WriteShortcutKey(string iniPath, string hotkeyValue)
    {
        // Convert friendly name (e.g. "Delete") to VK code (e.g. "0x2E") for OptiScaler
        var vkValue = ResolveHotkeyToVkCode(hotkeyValue);

        var lines = File.Exists(iniPath)
            ? File.ReadAllLines(iniPath).ToList()
            : new List<string>();

        bool found = false;
        for (int i = 0; i < lines.Count; /* manual increment */)
        {
            if (lines[i].TrimStart().StartsWith("ShortcutKey=", StringComparison.OrdinalIgnoreCase))
            {
                if (!found)
                {
                    lines[i] = $"ShortcutKey={vkValue}";
                    found = true;
                    i++;
                }
                else
                {
                    // Duplicate — remove it
                    lines.RemoveAt(i);
                }
            }
            else
            {
                i++;
            }
        }
        if (!found)
            lines.Add($"ShortcutKey={vkValue}");
        File.WriteAllLines(iniPath, lines);
    }

    /// <summary>
    /// Writes a specific key=value in the specified INI section of the game's OptiScaler.ini.
    /// Creates the section if missing. Removes read-only before writing, restores after.
    /// </summary>
    public static void SetOptiScalerIniValue(string gameInstallPath, string section, string key, string value)
    {
        var iniPath = Path.Combine(gameInstallPath, IniFileName);
        if (!File.Exists(iniPath)) return;

        try
        {
            var lines = File.ReadAllLines(iniPath).ToList();
            bool inSection = false;
            bool keyWritten = false;

            for (int i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.StartsWith("["))
                {
                    if (inSection && !keyWritten)
                    {
                        // Insert key before the next section starts
                        lines.Insert(i, $"{key}={value}");
                        keyWritten = true;
                        break;
                    }
                    inSection = string.Equals(trimmed, $"[{section}]", StringComparison.OrdinalIgnoreCase);
                }
                else if (inSection && (trimmed.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)
                         || trimmed.StartsWith(key + " =", StringComparison.OrdinalIgnoreCase))
                         && !trimmed.StartsWith(";"))
                {
                    lines[i] = $"{key}={value}";
                    keyWritten = true;
                    break;
                }
            }

            if (!keyWritten)
            {
                // Section not found or key not found at end of file — append section if missing
                if (!lines.Any(l => l.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase)))
                    lines.Add($"[{section}]");
                lines.Add($"{key}={value}");
            }

            File.WriteAllLines(iniPath, lines);
            CrashReporter.Log($"[OptiScalerService] Set {section}.{key}={value} in {iniPath}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[OptiScalerService.SetOptiScalerIniValue] Failed — {ex.Message}");
        }
    }

    /// <summary>
    /// Applies all persisted FG settings to the game's OptiScaler.ini in one pass.
    /// FGNvngxReplacement is only written when OptiScaler uses it (see <see cref="UsesNvngxReplacement"/>).
    /// </summary>
    public static void ApplyFgSettings(string gameInstallPath, string fgInput, string fgOutput, string fgNvngxReplacement)
    {
        if (!File.Exists(Path.Combine(gameInstallPath, IniFileName))) return;
        SetOptiScalerIniValue(gameInstallPath, "FrameGen", "FGInput", fgInput);
        SetOptiScalerIniValue(gameInstallPath, "FrameGen", "FGOutput", fgOutput);
        if (UsesNvngxReplacement(fgInput, fgOutput))
        {
            // Migrate legacy pre-0.2.0 ANR FG provider name if the new "Apex Neural Rendering" folder is installed
            if (string.Equals(fgNvngxReplacement, AnrFgService.LegacyProviderName, StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(AnrFgService.GetInstallDir(gameInstallPath)))
                fgNvngxReplacement = AnrFgService.ProviderName;
            SetOptiScalerIniValue(gameInstallPath, "FrameGen", "FGNvngxReplacement", fgNvngxReplacement);
        }
    }

    /// <summary>
    /// True when OptiScaler reads FGNvngxReplacement: with FG Output DLSSG, or with FG Input
    /// "DLSSG via Nvngx" (nvngxfg), where the replacement stands in for the game's own DLSSG.
    /// </summary>
    public static bool UsesNvngxReplacement(string? fgInput, string? fgOutput) =>
        string.Equals(fgOutput, "dlssg", StringComparison.OrdinalIgnoreCase)
        || string.Equals(fgInput, "nvngxfg", StringComparison.OrdinalIgnoreCase);

    /// <summary>OptiScaler's folder for custom providers: custom\&lt;name&gt;\&lt;kind&gt; next to its DLL.</summary>
    public const string CustomProvidersFolder = "custom";

    /// <summary>
    /// The folder OptiScaler loads custom providers from: OptiScaler\custom on OptiScaler 10 builds
    /// (they have the OptiScaler\ subfolder), else custom\ next to the game's exe.
    /// </summary>
    public static string GetCustomProvidersDir(string gameInstallPath)
    {
        var osSub = Path.Combine(gameInstallPath, "OptiScaler");
        return Path.Combine(Directory.Exists(osSub) ? osSub : gameInstallPath, CustomProvidersFolder);
    }

    /// <summary>
    /// True when the OptiScaler DLL at <paramref name="dllPath"/> can load custom frame generation
    /// providers (custom\&lt;name&gt;\dlssg, upstream since Nightly 29 Oct 2026). Looks for the build's
    /// own log text for them, so forks and custom builds based on a recent Nightly count too.
    /// </summary>
    public static bool SupportsCustomFgProviders(string dllPath)
    {
        try
        {
            if (!File.Exists(dllPath)) return false;
            var bytes = File.ReadAllBytes(dllPath);
            return bytes.AsSpan().IndexOf("Custom DLSSG"u8) >= 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.SupportsCustomFgProviders] {dllPath} — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Names of the custom frame generation providers in the game (folders in OptiScaler's custom
    /// folder that have a dlssg folder with a DLL). These are valid FGNvngxReplacement values.
    /// </summary>
    public static List<string> FindCustomFgProviders(string? gameInstallPath)
    {
        var names = new List<string>();
        if (string.IsNullOrEmpty(gameInstallPath)) return names;
        try
        {
            var root = GetCustomProvidersDir(gameInstallPath);
            if (!Directory.Exists(root)) return names;
            foreach (var dir in Directory.GetDirectories(root))
            {
                var dlssg = Path.Combine(dir, "dlssg");
                if (Directory.Exists(dlssg) && Directory.EnumerateFiles(dlssg, "*.dll").Any())
                    names.Add(Path.GetFileName(dir));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.FindCustomFgProviders] {gameInstallPath} — {ex.Message}");
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }
}
