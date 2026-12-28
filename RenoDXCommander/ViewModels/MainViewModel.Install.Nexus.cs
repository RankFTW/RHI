// MainViewModel.Install.Nexus.cs — Nexus Mods direct download and install logic.
// Gated behind DevUnlockService.IsUnlocked. Premium users get silent CDN downloads.
// Free users with a registered nxm:// handler get one-click download via the NXM key path.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    // ── Public entry points ───────────────────────────────────────────────────

    /// <summary>
    /// Downloads and installs a specific Nexus file for a card (premium path).
    /// Resolves the latest MAIN file automatically.
    /// Returns <c>true</c> if handled in-app (installed or failed with a user-facing message);
    /// returns <c>false</c> when the caller should fall back to opening Nexus in the browser
    /// (e.g. Premium CDN link was rejected).
    /// </summary>
    public async Task<bool> InstallNexusModAsync(GameCardViewModel card, string? overrideNexusUrl = null, bool offerDlssFix = true)
    {
        if (!FeatureFlags.NexusMods) return false;

        var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();
        if (!nexusDl.IsApiKeyConfigured || !nexusDl.IsPremium) return false;

        var nexusUrl = overrideNexusUrl ?? (card.IsExternalOnly ? card.ExternalUrl : card.NexusUrl);
        var parsed = NexusUpdateService.ParseNexusUrl(nexusUrl);
        if (parsed == null)
        {
            _crashReporter.Log($"[MainViewModel.InstallNexusModAsync] Cannot parse NexusUrl for '{card.GameName}'");
            return false;
        }

        if (!await CheckInstallWarningAsync(card, "renodx")) return true;

        card.IsInstalling = true;
        card.ActionMessage = L("Fetching mod info...");

        try
        {
            var latestFile = await nexusDl.GetLatestMainFileAsync(parsed.Value.Domain, parsed.Value.ModId).ConfigureAwait(false);
            if (latestFile == null)
            {
                _crashReporter.Log($"[MainViewModel.InstallNexusModAsync] No MAIN file found for '{card.GameName}'");
                DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("No downloadable file found."); card.IsInstalling = false; });
                return true;
            }

            return await InstallNexusFileAsync(card, parsed.Value.Domain, parsed.Value.ModId, latestFile, offerDlssFix).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainViewModel.InstallNexusModAsync] '{card.GameName}' — {ex.Message}");
            DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("Install failed: {0}", ex.Message); card.IsInstalling = false; });
            return true;
        }
    }

    /// <summary>
    /// The card whose RenoDX mod an nxm link is for (NexusUrl with the same domain and mod ID), or null. A game owned in
    /// several stores has one card per copy: the selected one, else the first.
    /// </summary>
    internal GameCardViewModel? FindNxmCard(NxmLink link) => FindNxmCard(AllCards, SelectedGame, link);

    internal static GameCardViewModel? FindNxmCard(IEnumerable<GameCardViewModel> cards, GameCardViewModel? selected, NxmLink link)
    {
        var matches = cards.Where(c =>
        {
            var parsed = NexusUpdateService.ParseNexusUrl(c.NexusUrl);
            return parsed.HasValue
                && string.Equals(parsed.Value.Domain, link.Domain, StringComparison.OrdinalIgnoreCase)
                && parsed.Value.ModId == link.ModId;
        }).ToList();
        return matches.FirstOrDefault(c => ReferenceEquals(c, selected)) ?? matches.FirstOrDefault();
    }

    /// <summary>
    /// Handles an incoming NXM link — finds the matching card by domain+modId and installs.
    /// Works for both premium (CDN) and free (NXM key) users.
    /// </summary>
    public async Task HandleNxmLinkAsync(NxmLink link)
    {
        if (!FeatureFlags.NexusMods) return;

        _crashReporter.Log($"[MainViewModel.HandleNxmLinkAsync] NXM: {link.Domain}/mods/{link.ModId}/files/{link.FileId}");

        var card = FindNxmCard(link);

        if (card == null)
        {
            _crashReporter.Log($"[MainViewModel.HandleNxmLinkAsync] No card found for {link.Domain}/mods/{link.ModId}");
            return;
        }

        if (!await CheckInstallWarningAsync(card, "renodx")) return;

        card.IsInstalling = true;
        card.ActionMessage = L("Resolving download link...");

        try
        {
            var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();

            // Resolve the download URI — try NXM key path first (works for both premium and free)
            string? uri = null;
            if (!string.IsNullOrEmpty(link.Key) && !string.IsNullOrEmpty(link.Expires))
            {
                uri = await nexusDl.GetDownloadUriWithNxmKeyAsync(
                    link.Domain, link.ModId, link.FileId,
                    link.Key, link.Expires, link.UserId).ConfigureAwait(false);
            }

            // Fall back to premium direct download if NXM key failed/absent
            if (uri == null && nexusDl.IsPremium)
            {
                uri = await nexusDl.GetDownloadUriAsync(
                    link.Domain, link.ModId, link.FileId).ConfigureAwait(false);
            }

            if (uri == null)
            {
                _crashReporter.Log($"[MainViewModel.HandleNxmLinkAsync] Could not resolve download URI for '{card.GameName}'");
                DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("Could not resolve download link."); card.IsInstalling = false; });
                return;
            }

            // Build a synthetic NexusModFile from what we know (NXM doesn't include filename/version)
            var fileInfo = new NexusModFile
            {
                FileId    = link.FileId,
                FileName  = $"nexus_{link.Domain}_{link.ModId}_{link.FileId}.zip",
                CategoryName = "MAIN",
            };

            // Try to enrich with actual file info (best-effort, won't fail the install)
            try
            {
                var files = await nexusDl.GetModFilesAsync(link.Domain, link.ModId).ConfigureAwait(false);
                var match = files.FirstOrDefault(f => f.FileId == link.FileId);
                if (match != null) fileInfo = match;
            }
            catch { /* non-fatal */ }

            await DownloadAndDeployNexusFileAsync(card, uri, fileInfo).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainViewModel.HandleNxmLinkAsync] '{card.GameName}' — {ex.Message}");
            DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("Install failed: {0}", ex.Message); card.IsInstalling = false; });
        }
    }

    /// <summary>
    /// Checks for an update to a Nexus mod and installs the latest MAIN file (premium path).
    /// Called by AutoUpdateService for silent background updates.
    /// </summary>
    public async Task UpdateNexusModAsync(GameCardViewModel card)
    {
        if (!FeatureFlags.NexusMods) return;
        var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();
        if (!nexusDl.IsApiKeyConfigured || !nexusDl.IsPremium) return;

        // Re-use install path — it fetches latest MAIN file
        await InstallNexusModAsync(card, offerDlssFix: false).ConfigureAwait(false);
    }

    // ── Internal helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// Resolves a CDN URI for a specific file and deploys it. Premium only.
    /// Returns <c>false</c> when the CDN link couldn't be resolved (e.g. Premium expired),
    /// so the caller can fall back to opening the file page in the browser.
    /// </summary>
    private async Task<bool> InstallNexusFileAsync(GameCardViewModel card, string domain, int modId, NexusModFile file, bool offerDlssFix)
    {
        var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();

        DispatcherQueue?.TryEnqueue(() => card.ActionMessage = L("Resolving download link..."));

        var uri = await nexusDl.GetDownloadUriAsync(domain, modId, file.FileId).ConfigureAwait(false);
        if (uri == null)
        {
            _crashReporter.Log($"[MainViewModel.InstallNexusFileAsync] Could not get CDN URI for '{card.GameName}' file {file.FileId} — falling back to browser");
            DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = ""; card.IsInstalling = false; });
            return false;
        }

        await DownloadAndDeployNexusFileAsync(card, uri, file, offerDlssFix).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Shown after an install or update whose previous add-on is still there or was kept as a backup
    /// (ModInstallService.RemoveReplacedAddon). Null when there's nothing to say.
    /// </summary>
    internal static string? ReplacedAddonMessage(InstalledModRecord record) =>
        record.LeftoverAddon != null
            ? L("Installed, but the old {0} is in use and couldn't be deleted. Close the game and delete it from the game folder, or ReShade loads both.", record.LeftoverAddon)
        : record.KeptAddon != null
            ? L("Installed. RHI didn't download the add-on it replaced, so that file was kept as {0}. ReShade doesn't load it.", record.KeptAddon)
        : null;

    /// <summary>
    /// Picks the best RenoDX addon file from an extracted Nexus archive, matching the game's
    /// bitness (<c>.addon32</c> vs <c>.addon64</c>) and preferring <c>renodx-</c> filenames.
    /// </summary>
    internal static string? SelectNexusRenoDxAddon(IEnumerable<string> candidateFiles, bool is32Bit)
    {
        var preferredExt = is32Bit ? ".addon32" : ".addon64";
        var all = candidateFiles
            .Where(f => f.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (all.Count == 0) return null;

        var renodx = all.Where(f => Path.GetFileName(f).StartsWith("renodx-", StringComparison.OrdinalIgnoreCase)).ToList();
        var pool = renodx.Count > 0 ? renodx : all;
        return pool.FirstOrDefault(f => f.EndsWith(preferredExt, StringComparison.OrdinalIgnoreCase))
            ?? pool[0];
    }

    /// <summary>
    /// Downloads a file from <paramref name="uri"/>, extracts the addon, deploys it,
    /// saves the tracking record, and updates the card state. Shared by all download paths.
    /// </summary>
    private async Task DownloadAndDeployNexusFileAsync(GameCardViewModel card, string uri, NexusModFile file, bool offerDlssFix = true)
    {
        if (string.IsNullOrEmpty(card.InstallPath))
        {
            DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("No install path set."); card.IsInstalling = false; });
            return;
        }

        var nexusDl = App.Services.GetRequiredService<NexusDownloadService>();

        var progress = new Progress<(string msg, double pct)>(p =>
            DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = p.msg; card.InstallProgress = p.pct; }));

        // ── Download to temp ──────────────────────────────────────────────────
        var tempPath = await nexusDl.DownloadToTempAsync(uri, progress).ConfigureAwait(false);
        if (tempPath == null)
        {
            DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("Download failed."); card.IsInstalling = false; });
            return;
        }

        try
        {
            DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("Extracting..."); card.InstallProgress = 50; });

            // ── Extract to a temp dir ─────────────────────────────────────────
            var tempExtractDir = Path.Combine(Path.GetTempPath(), $"nexus_extract_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempExtractDir);

            try
            {
                string? addonPath;
                if (tempPath.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)
                    || tempPath.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase))
                {
                    // Raw addon file downloaded directly (not wrapped in an archive)
                    addonPath = tempPath;
                }
                else
                {
                    // Use 7-Zip for extraction (same as the rest of RHI)
                    var sevenZip = App.Services.GetRequiredService<ISevenZipExtractor>();
                    var sevenZipExe = await sevenZip.Find7ZipExeAsync();
                    if (!string.IsNullOrEmpty(sevenZipExe))
                    {
                        var psi = new System.Diagnostics.ProcessStartInfo(sevenZipExe,
                            $"x \"{tempPath}\" -o\"{tempExtractDir}\" -y")
                        {
                            UseShellExecute = false,
                            CreateNoWindow  = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError  = true,
                        };
                        using var proc = System.Diagnostics.Process.Start(psi)!;
                        // Drain the redirected output so 7z can't block on a full pipe
                        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                        var stderrTask = proc.StandardError.ReadToEndAsync();
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                        bool timedOut = false;
                        try { await proc.WaitForExitAsync(cts.Token); }
                        catch (OperationCanceledException)
                        {
                            timedOut = true;
                            try { proc.Kill(entireProcessTree: true); proc.WaitForExit(5000); }
                            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                            { CrashReporter.Log($"[MainViewModel.DownloadAndDeployNexusFileAsync] Failed to kill timed-out 7z process — {ex.Message}"); }
                        }

                        // A timed-out or failed extraction may have left a partial addon: never deploy it
                        if (timedOut || proc.ExitCode >= 2) // 7z: 1 = warnings only, 2+ = error
                        {
                            var err = timedOut ? "" : (await stderrTask).Trim();
                            _crashReporter.Log($"[MainViewModel.DownloadAndDeployNexusFileAsync] 7z extraction {(timedOut ? "timed out" : $"failed (exit {proc.ExitCode})")} for '{card.GameName}' — not deploying. {err}");
                            DispatcherQueue?.TryEnqueue(() =>
                            {
                                card.ActionMessage = timedOut ? L("Extraction timed out. Nothing was installed.") : L("Extraction failed. Nothing was installed.");
                                card.IsInstalling = false;
                            });
                            return;
                        }
                    }
                    else
                    {
                        // Fall back to built-in ZipFile
                        System.IO.Compression.ZipFile.ExtractToDirectory(tempPath, tempExtractDir, overwriteFiles: true);
                    }

                    // ── Find the addon file (matching bitness) ────────────────
                    var extractedAddons = Directory.GetFiles(tempExtractDir, "*.addon64", SearchOption.AllDirectories)
                        .Concat(Directory.GetFiles(tempExtractDir, "*.addon32", SearchOption.AllDirectories));
                    addonPath = SelectNexusRenoDxAddon(extractedAddons, card.Is32Bit);
                }

                if (string.IsNullOrEmpty(addonPath))
                {
                    _crashReporter.Log($"[MainViewModel.DownloadAndDeployNexusFileAsync] No .addon64/.addon32 found in download for '{card.GameName}'");
                    DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("No addon file found in archive."); card.IsInstalling = false; });
                    return;
                }

                var addonFileName = Path.GetFileName(addonPath);

                // Ensure ReShade is installed first (unless excluded), mirroring InstallModAsync
                // On the UI thread: it may ask about a DLL that isn't RHI's.
                if (!await OnUiThreadAsync(() => EnsureReShadePrerequisiteAsync(card, m => card.ActionMessage = m)).ConfigureAwait(false))
                {
                    _crashReporter.Log($"[MainViewModel.DownloadAndDeployNexusFileAsync] '{card.GameName}': ReShade wasn't installed ({card.RsActionMessage}) — not deploying '{addonFileName}'");
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        card.ActionMessage = L("Not installed: the mod needs ReShade, which wasn't installed.");
                        card.IsInstalling = false;
                    });
                    return;
                }

                DispatcherQueue?.TryEnqueue(() => { card.ActionMessage = L("Deploying..."); card.InstallProgress = 75; });

                // ── Deploy to game folder ─────────────────────────────────────
                var deployDir = ModInstallService.GetAddonDeployPath(card.InstallPath);
                Directory.CreateDirectory(deployDir);
                // Version of the addon being replaced, for Update History (null on a first install)
                var oldAddonName = card.InstalledRecord?.AddonFileName;
                string? oldAddonVersion = !string.IsNullOrEmpty(oldAddonName) && File.Exists(Path.Combine(deployDir, oldAddonName))
                    ? AuxInstallService.ReadInstalledVersion(deployDir, oldAddonName)
                    : null;
                File.Copy(addonPath, Path.Combine(deployDir, addonFileName), overwrite: true);
                // The mod's author renamed the add-on (or it replaces another mod): ReShade would load both
                var leftoverAddon = ModInstallService.RemoveReplacedAddon(card.InstallPath, card.InstalledRecord, addonFileName, out var keptAddon);
                UpdateHistory.Record("Nexus", card.GameName, oldAddonVersion,
                    AuxInstallService.ReadInstalledVersion(deployDir, addonFileName));

                _crashReporter.Log($"[MainViewModel.DownloadAndDeployNexusFileAsync] Deployed '{addonFileName}' to '{deployDir}' for '{card.GameName}'");

                // ── Post-install steps (mirror InstallModAsync) ───────────────
                var record = new InstalledModRecord
                {
                    GameName      = card.GameName,
                    Store         = card.Source ?? "",
                    InstallPath   = card.InstallPath,
                    AddonFileName = addonFileName,
                    InstalledAt   = DateTime.UtcNow,
                    NexusFileId   = file.FileId,
                    LeftoverAddon = leftoverAddon,
                    KeptAddon     = keptAddon,
                };

                // Preserve Engine.ini toggle state from existing record
                if (card.InstalledRecord != null)
                {
                    record.EngineIniHdr = card.InstalledRecord.EngineIniHdr;
                    record.EngineIniLut = card.InstalledRecord.EngineIniLut;
                }

                _installer.SaveRecordPublic(record);

                // Apply INI overrides and Engine.ini settings (same as InstallModAsync)
                if (card.UseUeExtended)
                {
                    bool isUe4 = card.EngineHint?.Contains("Unreal Engine 4") == true;
                    AuxInstallService.ApplyRenoDxNativeHdrSettings(card.InstallPath, usesSdrPath: isUe4);
                }

                if (_manifest?.RenodxIniOverrides != null
                    && _manifest.RenodxIniOverrides.TryGetValue(card.GameName, out var iniOverrides))
                    AuxInstallService.ApplyRenodxIniOverrides(card.InstallPath, iniOverrides, forceOverwrite: true);

                bool isUe4Game  = card.EngineHint?.Contains("Unreal Engine 4") == true;
                var compatEntry = _manifestUeExtendedCompat.TryGetValue(card.GameName, out var ce) ? ce : null;
                bool deployHdr  = compatEntry?.Hdr ?? !isUe4Game;
                bool deployLut  = compatEntry?.Lut ?? true;

                string? engineIniFilename = null;
                _manifest?.EngineIniFiles?.TryGetValue(card.GameName, out engineIniFilename);

                if (card.UseUeExtended && !string.IsNullOrEmpty(engineIniFilename))
                {
                    await AuxInstallService.ApplyEngineIniFromFileAsync(_http, engineIniFilename, card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source).ConfigureAwait(false);
                    record.EngineIniHdr = false;
                    record.EngineIniLut = false;
                    App.Services.GetRequiredService<IModInstallService>().SaveRecordPublic(record);
                }
                else if (card.UseUeExtended && record.EngineIniHdr != false && deployHdr)
                    AuxInstallService.ApplyEngineIniHdrSettings(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);

                if (card.EngineHint?.Contains("Unreal") == true && card.InstalledRecord?.EngineIniLut != false && deployLut
                    && string.IsNullOrEmpty(engineIniFilename))
                    AuxInstallService.ApplyEngineIniLutSetting(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);

                // Update Nexus baseline so update indicator clears
                _nexusUpdateService.ResetBaseline(NexusUpdateService.Key(card));

                // Update baseline FileId so future update checks can compare file_id
                // (ResetBaseline only clears hasUpdate — we also need to store the new fileId)
                // Access the baselines via SaveBaselines (baselines are internal to NexusUpdateService)
                // We rely on the next CheckForUpdatesAsync call to update the InstalledVersion.

                var dlssFixWarning = offerDlssFix ? await EnsureAtomicHeartDlssFixAsync(card) : null;

                // ── Update card state on UI thread ────────────────────────────
                DispatcherQueue?.TryEnqueue(() =>
                {
                    card.InstalledRecord        = record;
                    card.InstalledAddonFileName = addonFileName;
                    card.RdxInstalledVersion    = AuxInstallService.ReadInstalledVersion(record.InstallPath, record.AddonFileName);
                    card.Status                 = GameStatus.Installed;
                    card.IsInstalling           = false;
                    card.InstallProgress        = 0;
                    if (dlssFixWarning != null)
                        card.FadeMessage(m => card.ActionMessage = m, dlssFixWarning, 12000);
                    else if (ReplacedAddonMessage(record) is { } replacedNote)
                        card.FadeMessage(m => card.ActionMessage = m, replacedNote, 12000);
                    else
                        card.FadeMessage(m => card.ActionMessage = m, L("✅ Installed!"));
                    _crashReporter.Log($"[MainViewModel.DownloadAndDeployNexusFileAsync] Complete: '{card.GameName}' — {addonFileName}");

                    if (!string.IsNullOrEmpty(card.InstallPath))
                        _addonFileCache[card.InstallPath.ToLowerInvariant()] = addonFileName;

                    card.NotifyAll();
                });
                _ = Task.Run(() => SaveLibrary());
            }
            finally
            {
                // Clean up temp extract dir
                try { Directory.Delete(tempExtractDir, recursive: true); } catch (Exception ex) { CrashReporter.Log($"[MainViewModel.DownloadAndDeployNexusFileAsync] Temp extract dir cleanup failed — {ex.Message}"); }
            }
        }
        finally
        {
            // Clean up downloaded temp file
            try { File.Delete(tempPath); } catch (Exception ex) { CrashReporter.Log($"[MainViewModel.DownloadAndDeployNexusFileAsync] Temp file cleanup failed — {ex.Message}"); }
        }
    }
}
