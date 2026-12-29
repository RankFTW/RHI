// AuxInstallService.Install.cs — ReShade install/uninstall, update detection, and DB persistence
using System.Text.Json;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class AuxInstallService
{
    // ── Install — ReShade ─────────────────────────────────────────────────────────

    // Bridge owns both the game-facing host and its local ReShade configuration.
    // An unreadable receipt may still have a tracked renderer in the game's bin.
    internal static bool HasBridgeReShade(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        if (NrNexusBridgeInstall.HasLayout(folder)) return true;
        string path = Path.TrimEndingDirectorySeparator(folder);
        var name = Path.GetFileName(path);
        if (Path.GetDirectoryName(path) is not { Length: > 0 } parent) return false;
        if (name.Equals(NrNexusBridgeInstall.Carrier, StringComparison.OrdinalIgnoreCase))
            return NrNexusBridgeInstall.HasLayout(parent);
        if (GraphicsApiDetector.SourceParent(path) is not { Length: > 0 } root || !NrNexusBridgeInstall.HasLayout(root)) return false;
        var subfolder = Path.GetRelativePath(root, path);
        return RhiInstallManifest.GetComponentFiles(root, NrNexusService.Component)
            .Concat(NrNexusBridgeInstall.ManualSourceProxies(root)).Any(file =>
                GraphicsApiDetector.SourceProxyPath(file)
                && subfolder.Equals(Path.GetDirectoryName(file), StringComparison.OrdinalIgnoreCase));
    }

    internal static string BridgeReShadeMessage => L("Remove NR Nexus Bridge before changing ReShade for this game.");

    public async Task<AuxInstalledRecord> InstallReShadeAsync(
        string gameName,
        string installPath,
        string? shaderModeOverride = null,
        bool use32Bit = false,
        string? filenameOverride = null,
        IEnumerable<string>? selectedPackIds = null,
        IProgress<(string message, double percent)>? progress = null,
        string? screenshotSavePath = null,
        bool useNormalReShade = false,
        string? overlayHotkey = null,
        string? screenshotHotkey = null,
        string? channel = null,
        string? store = null,
        bool mergeIni = true)
    {
        if (HasBridgeReShade(installPath)) throw new ReShadeInstallRefusedException(BridgeReShadeMessage);
        Directory.CreateDirectory(DownloadPaths.Misc);

        var destName = ResolveReShadeDestName(gameName, installPath, filenameOverride, use32Bit, store, log: true);
        var destPath = Path.Combine(installPath, destName);

        var addonType = useNormalReShade ? TypeReShadeNormal : TypeReShade;

        // Refuse before anything changes: a name another RHI component holds, or a foreign file
        // whose .original already holds a backup. (The old ReShade is only removed further down,
        // once the new name is known to be usable, so a refusal never leaves the game without it.)
        var refusal = ReShadeTargetBlockedReason(gameName, installPath, destName);
        if (refusal != null)
        {
            CrashReporter.Log($"[AuxInstallService.InstallReShadeAsync] '{gameName}': not installing as '{destName}' — {refusal}");
            throw new ReShadeInstallRefusedException(refusal);
        }

        // ── Ensure staged DLLs exist (downloaded from reshade.me) ────────────────
        progress?.Report((L("Preparing ReShade files..."), 10));
        EnsureReShadeStaging();

        var effectiveChannel = channel ?? ChannelStable;
        // No Addons = the latest build without add-on support, unless the channel is a legacy version
        // without add-on support ("6.3.3 (No Addons)"), which has its own staged files.
        bool legacyNoAddon = useNormalReShade && IsLegacyNoAddonChannel(effectiveChannel);
        var rsStagedPath = useNormalReShade && !legacyNoAddon
            ? (use32Bit ? RsNormalStagedPath32 : RsNormalStagedPath64)
            : GetStagedPathForChannel(effectiveChannel, use32Bit);

        // If this is a Custom channel with a per-game file selection, use that specific file
        if (!useNormalReShade && string.Equals(effectiveChannel, ChannelCustom, StringComparison.OrdinalIgnoreCase))
        {
            // Look up per-game custom selection via static accessor (set by the caller/DI)
            var customSelection = CustomReShadeSelectionResolver?.Invoke(gameName, store ?? "");
            if (!string.IsNullOrEmpty(customSelection))
            {
                var customFilePath = GetCustomReShadePathForFile(customSelection);
                if (File.Exists(customFilePath))
                    rsStagedPath = customFilePath;
            }
        }

        // If this is the Async channel and not staged yet, download it on-demand
        if (!File.Exists(rsStagedPath) && !useNormalReShade
            && string.Equals(effectiveChannel, ChannelAsync, StringComparison.OrdinalIgnoreCase))
        {
            var asyncSvc = App.Services?.GetService(typeof(ReShadeAsyncService)) as ReShadeAsyncService;
            if (asyncSvc != null)
            {
                await asyncSvc.EnsureLatestAsync(progress);
                rsStagedPath = GetStagedPathForChannel(effectiveChannel, use32Bit);
            }
        }

        // If this is a legacy version and not cached, download it on-demand
        if (!File.Exists(rsStagedPath) && (!useNormalReShade || legacyNoAddon) && IsLegacyVersion(effectiveChannel))
        {
            progress?.Report((L("Downloading ReShade {0}...", effectiveChannel), 15));
            var downloaded = await DownloadLegacyReShadeAsync(effectiveChannel, _http, progress);
            if (downloaded)
                rsStagedPath = GetStagedPathForChannel(effectiveChannel, use32Bit);
        }

        if (!File.Exists(rsStagedPath))
        {
            if (string.Equals(effectiveChannel, ChannelCustom, StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException(
                    $"Custom ReShade DLL not found.\n" +
                    $"Expected: {rsStagedPath}\n" +
                    $"Place your {(use32Bit ? "ReShade32.dll" : "ReShade64.dll")} in:\n" +
                    $"{DlssStreamlineService.RsCustomDir}");

            throw new FileNotFoundException(
                $"ReShade DLLs not found in staging directory.\n" +
                $"Expected: {rsStagedPath}\n" +
                $"Please restart RHI to download ReShade from reshade.me.");
        }

        var record = new AuxInstalledRecord
        {
            GameName       = gameName,
            InstallPath    = installPath,
            Store          = store ?? "",
            AddonType      = addonType,
            InstalledAs    = destName,
            SourceUrl      = null,       // bundled — no remote URL
            RemoteFileSize = null,       // no remote size to track
            InstalledAt    = DateTime.UtcNow,
            Channel        = useNormalReShade && !legacyNoAddon ? null : effectiveChannel, // a legacy channel = pinned, never "update available"
        };

        // Update All reaches this route for XNA games. Existing matching links can be
        // reused without writing to the GAC or requiring admin. Never rename or take
        // over an unrelated game DLL through the normal DirectX upgrade path.
        if (GlobalManifest?.GacSymlinkGames?.TryGetValue(gameName, out var gac) == true)
        {
            await InstallGacSymlinkAsync(gameName, installPath, gac, destName, rsStagedPath,
                async () =>
                {
                    var sync = await _shaderPackService.SyncGameFolderAndAwaitAsync(
                        installPath, selectedPackIds, ensurePacks: false).ConfigureAwait(false);
                    if (!sync.Completed) throw new IOException(sync.FormatIncompleteReason());
                    SaveRecord(record);
                }, screenshotSavePath, overlayHotkey, screenshotHotkey,
                mergeIni && !IsRsIniMergeLocked(gameName, store, installPath), updateOnly: true).ConfigureAwait(false);
            progress?.Report((L("ReShade installed!"), 100));
            return record;
        }

        // ── Back up foreign DLL at destination ──────────────────────────────────
        // Keep the proxy and INI untouched until the shader pass succeeds. The real mirror
        // holds its undo files until the installation record has been persisted.
        void Finish()
        {
            var tx = new InstallFileTransaction(CrashReporter.Log, "reshade");
            try
            {
                var blocked = ReShadeTargetBlockedReason(gameName, installPath, destName);
                if (blocked != null) throw new ReShadeInstallRefusedException(blocked);
                if (IsForeignForReShade(destPath))
                {
                    if (HasRealBackup(destPath)) throw new IOException($"Backup already exists for {destName}");
                    tx.Copy(destPath, destPath + ".original");
                }

                var previous = FindRecord(gameName, installPath, TypeReShade)
                            ?? FindRecord(gameName, installPath, TypeReShadeNormal);
                tx.Copy(rsStagedPath, destPath);
                if (previous != null && !string.Equals(previous.InstalledAs, destName, StringComparison.OrdinalIgnoreCase))
                {
                    var old = FileHelper.SafeCombine(installPath, previous.InstalledAs)
                        ?? throw new IOException("Invalid previous ReShade path.");
                    if (string.Equals(old, Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Conflicting ReShade paths.");
                    if (!File.Exists(old) || (!IsLegacyProxy(installPath, previous.InstalledAs) && IsReShadeFileStrict(old)))
                    {
                        if (HasRealBackup(old))
                        {
                            tx.Copy(old + ".original", old);
                            tx.Remove(old + ".original");
                        }
                        else tx.Remove(old);
                    }
                }
                if (mergeIni && File.Exists(RsIniPath))
                {
                    tx.ProtectInPlace(Path.Combine(installPath, "ReShade.ini"));
                    MergeRsIni(installPath, screenshotSavePath, overlayHotkey, screenshotHotkey, gameName);
                }
                SaveRecord(record, requireWrite: true);
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        progress?.Report((L("Installing ReShade..."), 80));
        var selected = selectedPackIds?.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var syncResult = _shaderPackService is ShaderPackService mirror
            ? await mirror.SyncGameFolderAndAwaitCoreAsync(installPath, selected, null, false, null,
                ShaderPackService.DefaultMaxBusySyncAttempts, null, default, Finish).ConfigureAwait(false)
            : await _shaderPackService.SyncGameFolderAndAwaitAsync(installPath, selected, ensurePacks: false).ConfigureAwait(false);
        if (!syncResult.Completed) throw new IOException(syncResult.FormatIncompleteReason());
        if (_shaderPackService is not ShaderPackService) Finish();
        progress?.Report((L("ReShade installed!"), 100));
        return record;
    }

    /// <summary>
    /// Why ReShade can't be installed as <paramref name="destName"/> in <paramref name="installPath"/>,
    /// or null when it can. Changes nothing. Refused: a name another RHI component holds
    /// (<see cref="OtherDllOwnerResolver"/>: ASI Loader, RE Framework, 20/30 FG, Universal MFG
    /// Unlocker, RTX Encore, ...), or a foreign file there whose <c>.original</c> already holds a backup.
    /// </summary>
    public static string? ReShadeTargetBlockedReason(string gameName, string installPath, string destName)
    {
        if (HasBridgeReShade(installPath)) return BridgeReShadeMessage;
        if (ReservedDllNames.IsReserved(gameName, destName))
            return ReservedDllNames.Explain(gameName, destName) + " " + L("Choose another DLL name for ReShade.");

        string? owner = null;
        try { owner = OtherDllOwnerResolver?.Invoke(gameName, installPath, destName); }
        catch (InvalidOperationException ex) // card list changed while it was read
        { CrashReporter.Log($"[AuxInstallService.ReShadeTargetBlockedReason] Owner lookup failed for '{gameName}' — {ex.Message}"); }
        if (owner != null)
            return L("{0} is used by {1} in this game. RHI won't install ReShade over it. " +
                   "Choose another DLL name for ReShade, or remove {1} first.", destName, owner);

        if (IsLegacyProxy(installPath, destName)) return L("Choose another DLL name for ReShade.");

        var destPath = Path.Combine(installPath, destName);
        if (IsForeignForReShade(destPath) && HasRealBackup(destPath))
            return L("{0} in the game folder isn't ReShade, and {0}.original already holds a backup of an earlier file. " +
                   "RHI won't overwrite either. Move one of them out of the game folder and try again.", destName);
        return null;
    }

    /// <summary>
    /// The file name ReShade will be deployed as: <paramref name="filenameOverride"/> (or dxgi.dll),
    /// then "Load ReShade as ASI", then ReShade64.dll / ReShade32.dll when OptiScaler or Display
    /// Commander already holds that name. Used by the install and by the foreign-DLL check before it.
    /// </summary>
    public string ResolveReShadeDestName(string gameName, string installPath, string? filenameOverride,
        bool use32Bit, string? store, bool log = false)
    {
        var destName = !string.IsNullOrWhiteSpace(filenameOverride)
            ? filenameOverride
            : RsNormalName;

        // Standalone Luma is dxgi.dll and loads ReShade64.dll / ReShade32.dll from beside itself: that name, always
        if (LumaHostsReShadeResolver?.Invoke(installPath) == true)
        {
            destName = use32Bit ? RsStaged32 : RsStaged64;
            if (log) CrashReporter.Log($"[AuxInstallService.InstallReShadeAsync] '{gameName}' has standalone Luma — deploying ReShade as '{destName}' (Luma loads it)");
            return destName;
        }

        // "Load ReShade as ASI" wins over any DLL name (the DLL name dropdown is greyed out while it's on)
        if (RsAsiModeResolver?.Invoke(gameName, store ?? "") == true)
        {
            destName = RsAsiName(use32Bit);
            if (log) CrashReporter.Log($"[AuxInstallService.InstallReShadeAsync] '{gameName}' loads ReShade as ASI — deploying as '{destName}'");
        }

        // ── OptiScaler coexistence: deploy as ReShade64.dll only when filenames actually conflict ──
        // Only rename when RS and OS would use the same DLL name (e.g. both want dxgi.dll).
        // If they use different names (e.g. OS=d3d12.dll, RS=dxgi.dll), no rename is needed.
        var osRecord = FindRecord(gameName, installPath, OptiScalerService.AddonType);
        if (osRecord != null && string.Equals(osRecord.InstalledAs, destName, StringComparison.OrdinalIgnoreCase))
        {
            if (log) CrashReporter.Log($"[AuxInstallService.InstallReShadeAsync] OptiScaler occupies '{destName}' — deploying ReShade as '{OptiScalerService.ReShadeCoexistName}'");
            destName = OptiScalerService.ReShadeCoexistName;
        }

        // ── DC occupancy check: avoid overwriting a DC file at the target name ──
        var dcRecord = FindRecord(gameName, installPath, "DisplayCommander");
        if (dcRecord != null &&
            string.Equals(dcRecord.InstalledAs, destName, StringComparison.OrdinalIgnoreCase))
        {
            destName = use32Bit ? RsStaged32 : RsStaged64;
            if (log) CrashReporter.Log($"[AuxInstallService.InstallReShadeAsync] Target '{dcRecord.InstalledAs}' occupied by DC — falling back to '{destName}'");
        }
        return destName;
    }

    // ── Update detection ──────────────────────────────────────────────────────────

    /// <summary>
    /// Checks if an installed ReShade file is outdated by comparing it (size, then contents)
    /// with the staged DLLs. Reads files: call it off the UI thread. Returns true if an update is available.
    /// </summary>
    public static bool CheckReShadeUpdateLocal(AuxInstalledRecord record)
    {
        if ((record.AddonType != TypeReShade && record.AddonType != TypeReShadeNormal) || HasBridgeReShade(record.InstallPath))
            return false;

        // Legacy versions are pinned — never show update available
        if (!string.IsNullOrEmpty(record.Channel)
            && !string.Equals(record.Channel, ChannelStable, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(record.Channel, ChannelNightly, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(record.Channel, ChannelAsync, StringComparison.OrdinalIgnoreCase))
            return false;

        var localFile = Path.Combine(record.InstallPath, record.InstalledAs);
        if (!File.Exists(localFile)) return false;

        var localSize = new FileInfo(localFile).Length;

        // Pick the correct staging paths based on the installed variant.
        string staged64, staged32;
        if (record.AddonType == TypeReShadeNormal)
        {
            staged64 = RsNormalStagedPath64;
            staged32 = RsNormalStagedPath32;
        }
        else if (string.Equals(record.Channel, ChannelNightly, StringComparison.OrdinalIgnoreCase))
        {
            staged64 = RsNightlyStagedPath64;
            staged32 = RsNightlyStagedPath32;
        }
        else if (string.Equals(record.Channel, ChannelAsync, StringComparison.OrdinalIgnoreCase))
        {
            staged64 = RsAsyncStagedPath64;
            staged32 = RsAsyncStagedPath32;
        }
        else
        {
            staged64 = RsStagedPath64;
            staged32 = RsStagedPath32;
        }

        // If neither staged DLL exists, we can't compare — assume no update
        // to avoid false positives (e.g. normal RS staging not downloaded yet).
        if (!File.Exists(staged64) && !File.Exists(staged32))
        {
            CrashReporter.Log($"[AuxInstallService.CheckReShadeUpdateLocal] [{record.AddonType}] {record.GameName}: no staged DLLs found — skipping");
            return false;
        }

        // Defensive: skip update check if staged DLLs are suspiciously small (corrupted/truncated)
        // ReShade DLLs are always 4-5MB+, so anything under 1MB is invalid.
        if (File.Exists(staged64) && new FileInfo(staged64).Length < 1_000_000)
        {
            CrashReporter.Log($"[AuxInstallService.CheckReShadeUpdateLocal] [{record.AddonType}] {record.GameName}: staged64 too small ({new FileInfo(staged64).Length} bytes) — skipping update check");
            return false;
        }
        if (File.Exists(staged32) && new FileInfo(staged32).Length < 1_000_000)
        {
            CrashReporter.Log($"[AuxInstallService.CheckReShadeUpdateLocal] [{record.AddonType}] {record.GameName}: staged32 too small ({new FileInfo(staged32).Length} bytes) — skipping update check");
            return false;
        }

        var staged64Size = File.Exists(staged64) ? new FileInfo(staged64).Length : -1;
        var staged32Size = File.Exists(staged32) ? new FileInfo(staged32).Length : -1;

        // Check against the primary staged DLLs for this record's channel
        if (IsSameReShadeBuild(staged64, localFile))
            return false; // matches current 64-bit — no update
        if (IsSameReShadeBuild(staged32, localFile))
            return false; // matches current 32-bit — no update

        // Also check against ALL other variant staging DLLs to avoid false update badges
        // when the user has switched channels but not yet reinstalled.
        var altPaths = new List<string>();
        if (record.AddonType == TypeReShadeNormal)
        {
            altPaths.AddRange(new[] { RsStagedPath64, RsStagedPath32, RsNightlyStagedPath64, RsNightlyStagedPath32, RsAsyncStagedPath64, RsAsyncStagedPath32 });
        }
        else
        {
            // Check all other addon channels and normal staging
            if (!string.Equals(record.Channel, ChannelStable, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(record.Channel))
                altPaths.AddRange(new[] { RsStagedPath64, RsStagedPath32 });
            if (!string.Equals(record.Channel, ChannelNightly, StringComparison.OrdinalIgnoreCase))
                altPaths.AddRange(new[] { RsNightlyStagedPath64, RsNightlyStagedPath32 });
            if (!string.Equals(record.Channel, ChannelAsync, StringComparison.OrdinalIgnoreCase))
                altPaths.AddRange(new[] { RsAsyncStagedPath64, RsAsyncStagedPath32 });
            altPaths.AddRange(new[] { RsNormalStagedPath64, RsNormalStagedPath32 });
        }

        foreach (var altPath in altPaths)
        {
            if (IsSameReShadeBuild(altPath, localFile))
                return false; // matches an alternate variant — no update
        }

        // No staged DLL is the same build — update available
        CrashReporter.Log($"[AuxInstallService.CheckReShadeUpdateLocal] [{record.AddonType}] {record.GameName}: differs from every staged build — local={localSize}, staged64={staged64Size}, staged32={staged32Size} → update flagged");
        return true;
    }

    /// <summary>
    /// True when the installed ReShade is the staged build. Different builds can have the same size (Stable and
    /// Nightly 6.8.0 did). A copy RHI made keeps the staged file's date, so contents are only read when the date differs.
    /// </summary>
    internal static bool IsSameReShadeBuild(string staged, string installed)
    {
        var s = new FileInfo(staged);
        var i = new FileInfo(installed);
        return s.Exists && i.Exists && s.Length == i.Length
            && (s.LastWriteTimeUtc == i.LastWriteTimeUtc || VulkanLayerService.FilesIdentical(staged, installed));
    }

    public async Task<bool> CheckForUpdateAsync(AuxInstalledRecord record)
    {
        if (record.SourceUrl == null)
        {
            CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: no SourceUrl — skipping");
            return false;
        }

        // Resolve addon search path for .addon64/.addon32 files
        var ext = Path.GetExtension(record.InstalledAs);
        var isAddon = ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase);
        var deployDir = isAddon
            ? ModInstallService.GetAddonDeployPath(record.InstallPath)
            : record.InstallPath;
        var localFile = Path.Combine(deployDir, record.InstalledAs);
        if (!File.Exists(localFile))
        {
            // Fallback: file may be in the base install path (pre-AddonPath)
            localFile = Path.Combine(record.InstallPath, record.InstalledAs);
        }
        if (!File.Exists(localFile))
        {
            CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: local file missing — update needed");
            return true;
        }

        var localSize = new FileInfo(localFile).Length;
        CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: local={localSize}, stored={record.RemoteFileSize}");

        try
        {
            // ── Strategy 1: HEAD for Content-Length ─────────────────────────────
            long? remoteSize = null;
            try
            {
                using var headResp = await _http.SendAsync(new HttpRequestMessage(HttpMethod.Head, record.SourceUrl));
                if (headResp.IsSuccessStatusCode)
                    remoteSize = headResp.Content.Headers.ContentLength;
                CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: HEAD status={headResp.StatusCode}, CL={remoteSize}");
            }
            catch (Exception ex) { CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] HEAD failed — {ex.Message}"); }

            // ── Strategy 2: Range GET for Content-Range total ──────────────────
            if (!remoteSize.HasValue)
            {
                try
                {
                    using var rangeReq = new HttpRequestMessage(HttpMethod.Get, record.SourceUrl);
                    rangeReq.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
                    using var rangeResp = await _http.SendAsync(rangeReq, HttpCompletionOption.ResponseHeadersRead);
                    if (rangeResp.Content.Headers.ContentRange?.Length is long totalLen)
                        remoteSize = totalLen;
                    else if (rangeResp.IsSuccessStatusCode)
                        remoteSize = rangeResp.Content.Headers.ContentLength;
                    CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: Range GET size={remoteSize}");
                }
                catch (Exception ex) { CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] Range failed — {ex.Message}"); }
            }

            // ── Strategy 3: Full download comparison ───────────────────────────
            // If we still have no remote size, or if sizes match (could be a same-size
            // different-content update), download the file and compare bytes.
            if (!remoteSize.HasValue || remoteSize.Value == localSize)
            {
                CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: falling back to download comparison (remoteSize={remoteSize}, localSize={localSize})");
                try
                {
                    var cacheName = record.InstalledAs;
                    var tempPath = Path.Combine(DownloadPaths.Misc, cacheName + $".update-check-{Guid.NewGuid():N}");
                    Directory.CreateDirectory(DownloadPaths.Misc);

                    using var response = await _http.GetAsync(record.SourceUrl);
                    if (response.IsSuccessStatusCode)
                    {
                        var bytes = await response.Content.ReadAsByteArrayAsync();
                        await File.WriteAllBytesAsync(tempPath, bytes);
                        var downloadedSize = bytes.Length;

                        CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: downloaded {downloadedSize} bytes, local {localSize} bytes");

                        if (downloadedSize != localSize)
                        {
                            // Size differs — definite update. Move downloaded file to cache
                            // so the next install picks it up without re-downloading.
                            var cachePath = Path.Combine(DownloadPaths.Misc, cacheName);
                            if (File.Exists(cachePath)) File.Delete(cachePath);
                            File.Move(tempPath, cachePath);
                            return true;
                        }

                        // Same size — compare bytes directly
                        var localBytes = await File.ReadAllBytesAsync(localFile);
                        bool contentDiffers = !bytes.AsSpan().SequenceEqual(localBytes.AsSpan());
                        CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: same size, content differs={contentDiffers}");

                        if (contentDiffers)
                        {
                            var cachePath = Path.Combine(DownloadPaths.Misc, cacheName);
                            if (File.Exists(cachePath)) File.Delete(cachePath);
                            File.Move(tempPath, cachePath);
                            return true;
                        }

                        // Identical — clean up temp
                        try { File.Delete(tempPath); } catch (Exception cleanupEx) { CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] Failed to clean up temp file '{tempPath}' — {cleanupEx.Message}"); }
                        return false;
                    }
                }
                catch (Exception ex) { CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] Download compare failed — {ex.Message}"); }

                return false;
            }

            // Size-based comparison
            bool update = remoteSize.Value != localSize;
            CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName}: remote={remoteSize}, local={localSize} → update={update}");
            return update;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AuxInstallService.CheckForUpdateAsync] [{record.AddonType}] {record.GameName} exception — {ex.Message}");
            return false;
        }
    }

    // ── Uninstall ─────────────────────────────────────────────────────────────────

    public void Uninstall(AuxInstalledRecord record)
    {
        if ((record.AddonType is TypeReShade or TypeReShadeNormal) && HasBridgeReShade(record.InstallPath))
            throw new ReShadeInstallRefusedException(BridgeReShadeMessage);
        // A stale record can point to a converter installed after ReShade.
        // Remove only the stale record and ReShade's own files/shaders, not the converter or its backup.
        if ((record.AddonType is TypeReShade or TypeReShadeNormal)
            && IsLegacyProxy(record.InstallPath, record.InstalledAs))
        {
            RemoveRecord(record);
            if (!string.IsNullOrEmpty(record.InstallPath))
            {
                _shaderPackService?.RestoreOriginalIfPresent(record.InstallPath);
                bool iniLocked = RsIniLockedResolver?.Invoke(record.GameName, record.Store ?? "") == true;
                foreach (var file in ReShadeUninstallCleanupFiles(iniLocked))
                {
                    var filePath = Path.Combine(record.InstallPath, file);
                    if (!File.Exists(filePath)) continue;
                    try { File.Delete(filePath); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { CrashReporter.Log($"[AuxInstallService.Uninstall] Couldn't delete '{filePath}' — {ex.Message}"); }
                }
            }
            CrashReporter.Log($"[AuxInstallService.Uninstall] Preserved legacy converter '{record.InstalledAs}' in '{record.InstallPath}' and cleared stale ReShade record.");
            return;
        }
        // Resolve addon search path for .addon64/.addon32 files
        var ext = Path.GetExtension(record.InstalledAs);
        var isAddon = ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase);
        var deployDir = isAddon
            ? ModInstallService.GetAddonDeployPath(record.InstallPath)
            : record.InstallPath;
        var path = Path.Combine(deployDir, record.InstalledAs);
        if (File.Exists(path))
            File.Delete(path);
        else
        {
            // Fallback: file may be in the base install path (pre-AddonPath)
            var fallback = Path.Combine(record.InstallPath, record.InstalledAs);
            if (File.Exists(fallback)) File.Delete(fallback);
        }
        RemoveRecord(record);

        // Restore any foreign DLL that was backed up when RDXC took over this slot.
        RestoreForeignDll(path);

        // If a user-owned reshade-shaders folder was renamed to reshade-shaders-original
        // when we deployed ours, restore it now that RS has been uninstalled.
        if (!string.IsNullOrEmpty(record.InstallPath))
            _shaderPackService.RestoreOriginalIfPresent(record.InstallPath);

        // ── ReShade cleanup: remove associated INI files ──────────────────────
        if (!string.IsNullOrEmpty(record.InstallPath)
            && (record.AddonType == TypeReShade || record.AddonType == TypeReShadeNormal))
        {
            bool iniLocked = RsIniLockedResolver?.Invoke(record.GameName, record.Store ?? "") == true;
            foreach (var file in ReShadeUninstallCleanupFiles(iniLocked))
            {
                var filePath = Path.Combine(record.InstallPath, file);
                if (!File.Exists(filePath)) continue;
                try { File.Delete(filePath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[AuxInstallService.Uninstall] Couldn't delete '{filePath}' — {ex.Message}"); }
            }
            CrashReporter.Log($"[AuxInstallService.Uninstall] '{record.GameName}': kept ReShadePreset.ini{(iniLocked ? ", reshade.ini and ReShade2.ini (locked)" : "")}");
        }
    }

    /// <summary>
    /// Config files ReShade uninstall deletes from the game folder. ReShadePreset.ini is never
    /// deleted: RHI doesn't record whether it put it there (the ⚙ button, a dropped preset) or the
    /// user made it, so it's kept. reshade.ini and ReShade2.ini (the second runtime's config, Source
    /// engine games) are kept when the game's ini is locked.
    /// </summary>
    internal static IReadOnlyList<string> ReShadeUninstallCleanupFiles(bool iniLocked) =>
        iniLocked ? Array.Empty<string>() : new[] { "reshade.ini", "ReShade2.ini" };

    // ── DB ────────────────────────────────────────────────────────────────────────

    public List<AuxInstalledRecord> LoadAll() => LoadDb();

    public AuxInstalledRecord? FindRecord(string gameName, string installPath, string addonType)
    {
        return LoadDb().FirstOrDefault(r =>
            r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
            r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase) &&
            r.AddonType.Equals(addonType, StringComparison.OrdinalIgnoreCase));
    }

    private void SaveRecord(AuxInstalledRecord record, bool requireWrite = false)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            var i  = db.FindIndex(r =>
                r.GameName.Equals(record.GameName, StringComparison.OrdinalIgnoreCase) &&
                r.InstallPath.Equals(record.InstallPath, StringComparison.OrdinalIgnoreCase) &&
                r.AddonType.Equals(record.AddonType, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) db[i] = record; else db.Add(record);
            if (!SaveDb(db) && requireWrite)
                throw new IOException($"Could not save the installation record for {record.GameName}.");
        }
    }

    public void SaveAuxRecord(AuxInstalledRecord record) => SaveRecord(record);

    public void RemoveRecord(AuxInstalledRecord record)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            db.RemoveAll(r =>
                r.GameName.Equals(record.GameName, StringComparison.OrdinalIgnoreCase) &&
                r.InstallPath.Equals(record.InstallPath, StringComparison.OrdinalIgnoreCase) &&
                r.AddonType.Equals(record.AddonType, StringComparison.OrdinalIgnoreCase));
            SaveDb(db);
        }
    }

    /// <inheritdoc/>
    public void MoveRecordPath(AuxInstalledRecord record, string newPath)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            var oldPath = record.InstallPath;
            // Drop the old-path entry and any entry already at the new path (same game + type)
            db.RemoveAll(r =>
                r.GameName.Equals(record.GameName, StringComparison.OrdinalIgnoreCase) &&
                r.AddonType.Equals(record.AddonType, StringComparison.OrdinalIgnoreCase) &&
                (r.InstallPath.Equals(oldPath, StringComparison.OrdinalIgnoreCase) ||
                 r.InstallPath.Equals(newPath, StringComparison.OrdinalIgnoreCase)));
            record.InstallPath = newPath;
            db.Add(record);
            SaveDb(db);
        }
    }

    /// <inheritdoc/>
    public int RemoveOtherPathRecords(string gameName, string store, string addonType, string keepPath)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            int n = db.RemoveAll(r =>
                r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) &&
                r.Store.Equals(store ?? "", StringComparison.OrdinalIgnoreCase) &&
                r.AddonType.Equals(addonType, StringComparison.OrdinalIgnoreCase) &&
                !r.InstallPath.Equals(keepPath, StringComparison.OrdinalIgnoreCase));
            if (n > 0)
            {
                SaveDb(db);
                CrashReporter.Log($"[AuxInstallService.RemoveOtherPathRecords] '{gameName}' ({addonType}): removed {n} stale record(s) for other paths");
            }
            return n;
        }
    }

    /// <inheritdoc/>
    public int RenameRecords(string oldName, string newName, string? installPath = null)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            int n = RecordRename.Apply(db, oldName, newName, installPath, r => r.GameName, (r, v) => r.GameName = v, r => r.InstallPath,
                (a, b) => RecordRename.SamePath(a.InstallPath, b.InstallPath) && a.AddonType.Equals(b.AddonType, StringComparison.OrdinalIgnoreCase));
            if (n > 0) { SaveDb(db); CrashReporter.Log($"[AuxInstallService.RenameRecords] '{oldName}' → '{newName}': {n} record(s)"); }
            return n;
        }
    }

    /// <inheritdoc/>
    public int RepointRecords(string gameName, string oldPath, string newPath, Func<AuxInstalledRecord, bool>? include = null)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadDb();
            int changed = 0;
            foreach (var r in db.Where(r => r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                                         && r.InstallPath.Equals(oldPath, StringComparison.OrdinalIgnoreCase)
                                         && (include == null || include(r))).ToList())
            {
                bool newExists = db.Any(o => o != r && o.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase) && o.InstallPath.Equals(newPath, StringComparison.OrdinalIgnoreCase) && o.AddonType.Equals(r.AddonType, StringComparison.OrdinalIgnoreCase));
                if (newExists) db.Remove(r); else r.InstallPath = newPath;
                changed++;
                CrashReporter.Log($"[AuxInstallService.RepointRecords] '{gameName}': {(newExists ? "dropped old record (new folder has one)" : "moved")} '{oldPath}' → '{newPath}'");
            }
            if (changed > 0) SaveDb(db);
            return changed;
        }
    }

    /// <summary>Drops records left in an old folder of a game that has the same component recorded in its current one (see StaleRecords).</summary>
    public static void RemoveStaleDuplicateRecords()
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            if (!File.Exists(DbPath)) return;
            var db = SafeJsonFile.ReadList<AuxInstalledRecord>(DbPath);
            var kept = StaleRecords.WithoutStaleDuplicates(db, r => $"{r.GameName}|{r.Store}|{r.AddonType}", r => r.InstallPath,
                Directory.Exists, out var removed);
            if (removed.Count == 0) return;
            foreach (var r in removed)
                CrashReporter.Log($"[AuxInstallService.RemoveStaleDuplicateRecords] '{r.GameName}' {r.AddonType}: dropped old record for '{r.InstallPath}' (folder gone; current folder has one)");
            SafeJsonFile.Write(DbPath, kept, "AuxInstallService.RemoveStaleDuplicateRecords", SafeJsonFile.Indented);
        }
    }

    // SafeJsonFile: atomic write + .bak, corrupt-file recovery, no save over an unreadable file.
    private List<AuxInstalledRecord> LoadDb() => SafeJsonFile.ReadList<AuxInstalledRecord>(DbPath);

    private bool SaveDb(List<AuxInstalledRecord> db) =>
        SafeJsonFile.Write(DbPath, db, "AuxInstallService.SaveDb", SafeJsonFile.Indented);
}

/// <summary>
/// ReShade wasn't installed and nothing in the game folder was changed: the DLL name is held by
/// another RHI component, or a foreign file there can't be backed up safely. The message is for the user.
/// </summary>
public sealed class ReShadeInstallRefusedException : IOException
{
    public ReShadeInstallRefusedException(string message) : base(message) { }
}
