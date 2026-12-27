// DetailPanelBuilder.NeuralRendering.cs — Self-contained Neural Rendering section.
// Shown above the DLSS / Streamline section by default.
// Handles DLSS5 Tool, DLSS5 Tool + DX11 Bridge, ShortFuse DLSS Tool, DLSS5 Feeder and GITC Uplift.
// All files are deployed automatically — no addon picker required.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    // ── Section IDs for the Bridge and Feeder addons (from manifest addonPacks) ──
    private const string BridgePackageName  = "DLSS5 DX11 Bridge";
    private const string FeederPackageName  = "DLSS5 Feeder";
    private const string BridgeDeployFile   = "dlss5-bridge.addon64";
    private const string FeederDeployFile64 = "dlss5-feed.addon64";
    private const string FeederDeployFile32 = "dlss5-feed.addon32";

    /// <summary>
    /// Resolves the cached nvngx_dlssnr.dll for exactly this manifest version, or null when it
    /// isn't cached (callers then download it with EnsureSpecificDlssnrCachedAsync).
    /// Looks in the folder DlssStreamlineService caches into ("310.8.2 (20-30-40-50)": the full
    /// version, '/' and '\' as '-'), then the nested folders older builds made from the slashes
    /// ("310.8.2 (20\30\40\50)\"). Never matches by prefix: "310.9.16" (NVIDIA's) and
    /// "310.9.16 (20/30/40/50)" are different DLLs, and a prefix match returned one for the other.
    /// </summary>
    internal static string? ResolveCachedNrDllPath(string versionString)
    {
        var nrBase = RhiPaths.Combine("DLSS-NR");
        if (!Directory.Exists(nrBase)) return null;

        var sanitized = versionString.Replace('/', '-').Replace('\\', '-');
        foreach (var rel in new[] { sanitized, versionString.Replace('/', '\\') })
        {
            var dir = FileHelper.SafeCombine(nrBase, rel);
            if (dir == null) continue;
            var dll = System.IO.Path.Combine(dir, "nvngx_dlssnr.dll");
            if (File.Exists(dll)) return dll;
        }
        return null;
    }

    /// <summary>
    /// Replaces the game folder's nvngx_dlssnr.dll with <paramref name="src"/>. With the NR Cost Scaler installed the
    /// real DLL behind its proxy is replaced. Otherwise a DLL with no <c>.original</c> is backed up first.
    /// Throws when it can't be written; the DLL that was there is then put back.
    /// </summary>
    internal static void ReplaceInstalledNrDll(string src, string dest)
    {
        if (DlssNrCostScalerService.ReplaceRealNrDll(dest, src)) return;

        var backup = dest + ".original";
        bool madeBackup = !File.Exists(backup) && File.Exists(dest);
        if (madeBackup) AuxInstallService.SentinelBackup(dest); // moves it; throws when it can't
        try
        {
            File.Copy(src, dest, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (madeBackup)
            {
                try { File.Move(backup, dest, overwrite: true); }
                catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[DetailPanelBuilder.ReplaceInstalledNrDll] Couldn't put '{dest}' back — {ex2.Message}"); }
            }
            throw;
        }
    }

    // ── Method constants ──────────────────────────────────────────────────────
    private const string NrMethodDlss5Tool        = "DLSS5Tool";
    private const string NrMethodDlss5ToolBridge  = "DLSS5ToolBridge";
    private const string NrMethodShortFuse         = "ShortFuse";
    private const string NrMethodFeeder            = "Feeder";
    internal const string NrMethodUplift            = "Uplift";  // GITC Uplift (UpliftService)
    internal const string NrMethodNrNexus           = "NrNexus"; // NR Nexus (NrNexusService)

    /// <summary>The card the Neural Rendering panel was last built for.</summary>
    private GameCardViewModel? _nrPanelCard;
    private volatile bool _nrRebuildPending;

    public void BuildNeuralRenderingSection(GameCardViewModel card)
    {
        // Clear only when the panel shows another game. A refresh of the same game (a ⚙ setting changed,
        // QueueOverridesRebuild) keeps the current content: the rebuild below is skipped while a dialog is
        // open, and clearing first left the section empty until RHI restarted (Uplift + RenoDX ⚙ Update All, Dec 2026).
        if (!ReferenceEquals(_nrPanelCard, card) || _window.NeuralRenderingPanel.Children.Count == 0)
        {
            _window.NeuralRenderingPanel.Children.Clear();
            _nrPanelCard = null;
        }

        if (string.IsNullOrEmpty(card.InstallPath)) return;

        var installPath = card.InstallPath;
        var gameName    = card.GameName;
        var store       = card.Source ?? "";

        var rdx5Svc     = App.Services.GetRequiredService<Renodx5AddonService>();
        var addonSvc    = _window.ViewModel.AddonPackServiceInstance;
        var dlssSvc     = _dlssStreamlineService;

        // ── Detect current install state (off the UI thread — all File.Exists calls) ──
        var scanToken = _panelScanCts.Token;  // capture BEFORE Task.Run — CTS may be replaced by the time lambda executes
        _ = Task.Run(async () =>
        {
            CrashReporter.Log($"[BuildNeuralRenderingSection] Waiting for semaphore: '{card.GameName}'");
            try { await _panelScanSemaphore.WaitAsync(scanToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { CrashReporter.Log($"[BuildNeuralRenderingSection] Semaphore cancelled: '{card.GameName}'"); return; }
            CrashReporter.Log($"[BuildNeuralRenderingSection] Semaphore acquired, scanning files: '{card.GameName}'");

            bool dlss5Installed, sfInstalled, nrDllPresent, nrDllOwnedByRhi, bridgePresent, feederPresent, upliftPresent, nrNexusPresent, neuralSlidersPresent;
            string? nrDllVersion;
            try
            {
                nrNexusPresent       = NrNexusService.IsInstalledIn(installPath);
                dlss5Installed       = !nrNexusPresent && rdx5Svc.IsInstalledIn(installPath);
                sfInstalled          = rdx5Svc.IsSfInstalledIn(installPath);
                nrDllPresent         = File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll"));
                nrDllOwnedByRhi      = File.Exists(Path.Combine(installPath, "nvngx_dlssnr.dll.original"));
                nrDllVersion         = null;
                if (nrDllPresent)
                    nrDllVersion     = DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(Path.Combine(installPath, "nvngx_dlssnr.dll")));
                bridgePresent        = File.Exists(Path.Combine(installPath, BridgeDeployFile));
                feederPresent        = File.Exists(Path.Combine(installPath, card.Is32Bit ? FeederDeployFile32 : FeederDeployFile64));
                upliftPresent        = UpliftService.IsInstalledIn(installPath, card.Is32Bit);
                neuralSlidersPresent = NeuralSlidersService.IsInstalled(installPath);
                // Uplift and NR Nexus keep their NR DLL in their own subfolder: show that version in the summary
                if (upliftPresent && !nrDllPresent && File.Exists(UpliftService.NrDllPath(installPath)))
                {
                    nrDllPresent = true;
                    nrDllVersion = DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(UpliftService.NrDllPath(installPath)));
                }
                else if (nrNexusPresent && !nrDllPresent && File.Exists(NrNexusService.NrDllPath(installPath)))
                {
                    nrDllPresent = true;
                    nrDllVersion = DlssStreamlineService.FormatVersion(dlssSvc.GetFileVersion(NrNexusService.NrDllPath(installPath)));
                }
            }
            finally
            {
                // Release the semaphore immediately after file scans — before TryEnqueue.
                // Holding it across the TryEnqueue causes a dispatcher deadlock when the UI thread
                // is busy running BuildNvidiaProfileBody (which calls BuildDriverProfileSection,
                // which waits on this semaphore via Task.Run, starving the dispatcher).
                _panelScanSemaphore.Release();
                CrashReporter.Log($"[BuildNeuralRenderingSection] Semaphore released: '{card.GameName}'");
            }

            _window.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                // Guard: stale scan (game navigated away while scan was in flight)
                if (scanToken.IsCancellationRequested) return;
                // Guard: Settings panel open or dialog showing — don't touch the live tree while it's hidden
                if (_window.SettingsPanel.Visibility == Microsoft.UI.Xaml.Visibility.Visible)
                {
                    _window.MarkLayoutRebuildPending();
                    return;
                }
                if (DialogService.IsDialogOpen)
                {
                    RebuildNeuralRenderingAfterDialog(card, scanToken);
                    return;
                }
                // Guard: user navigated to a different game before this callback fired.
                // Without this, rapid A→B→A navigation queues two callbacks for A; both pass
                // a name check but the first one clears + rebuilds the NR panel just as the
                // second is about to do the same, producing cascading WinUI layout hangs.
                if (_window.ViewModel.SelectedGame != card) return;

                _window.ViewModel.SetLastUiAction($"BuildNeuralRenderingSectionWithData({card.GameName})");
                var __sw = System.Diagnostics.Stopwatch.StartNew();
                var nrContainerWidth = _window.NeuralRenderingContainer.ActualWidth;
                BuildNeuralRenderingSectionWithData(card, dlss5Installed, sfInstalled,
                    nrDllPresent, nrDllOwnedByRhi, nrDllVersion, bridgePresent, feederPresent, upliftPresent, nrNexusPresent, neuralSlidersPresent, nrContainerWidth);
                Layout.SummaryChanged(); // Tabs / Spotlight: refresh the section's tile
                __sw.Stop();
                if (__sw.ElapsedMilliseconds > 30)
                    CrashReporter.Log($"[BuildNeuralRenderingSectionWithData] SLOW: '{card.GameName}' took {__sw.ElapsedMilliseconds}ms on UI thread");
                else
                    CrashReporter.Log($"[BuildNeuralRenderingSectionWithData] done: '{card.GameName}' in {__sw.ElapsedMilliseconds}ms");
            });
        });
    }

    /// <summary>
    /// The rebuild was skipped because a dialog (e.g. a component ⚙) is open: try again once it has closed,
    /// if the same game is still shown and no newer build was started.
    /// </summary>
    private void RebuildNeuralRenderingAfterDialog(GameCardViewModel card, CancellationToken scanToken)
    {
        if (_nrRebuildPending) return; // one waiter per open dialog
        _nrRebuildPending = true;
        var lifetime = _window.LifetimeToken;
        _ = Task.Run(async () =>
        {
            try
            {
                while (DialogService.IsDialogOpen && !lifetime.IsCancellationRequested)
                    await Task.Delay(300, scanToken).ConfigureAwait(false);
                await Task.Delay(150, scanToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { _nrRebuildPending = false; return; }
            if (lifetime.IsCancellationRequested || scanToken.IsCancellationRequested) { _nrRebuildPending = false; return; }
            _window.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _nrRebuildPending = false;
                if (scanToken.IsCancellationRequested || DialogService.IsDialogOpen) return;
                if (!ReferenceEquals(_window.ViewModel.SelectedGame, card)) return;
                CrashReporter.Log($"[DetailPanelBuilder.RebuildNeuralRenderingAfterDialog] Rebuilding for '{card.GameName}'");
                BuildNeuralRenderingSection(card);
            });
        });
    }

    // ── Utility helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Puts the selected NR DLL in <paramref name="installPath"/> (sentinel pattern):
    /// missing → copied (a 0-byte <c>.original</c> marks it RHI's, a non-empty one keeps the game's backup);
    /// RHI's copy (a <c>.original</c> beside it) that differs → replaced, behind the NR Cost Scaler's proxy when
    /// that's installed; the game's own DLL (no <c>.original</c>) → left alone.
    /// It used to return as soon as a <c>.original</c> existed, so a DLL deleted since (antivirus, another
    /// component's uninstall) was never put back and a newly picked version never replaced it (issue #133).
    /// </summary>
    private static void DeployNrDllSentinel(string installPath, string cachedNrPath)
    {
        var dest     = Path.Combine(installPath, "nvngx_dlssnr.dll");
        var sentinel = dest + ".original";
        if (!File.Exists(dest))
        {
            File.Copy(cachedNrPath, dest, overwrite: false);
            if (!File.Exists(sentinel)) File.WriteAllBytes(sentinel, Array.Empty<byte>());
            CrashReporter.Log($"[NeuralRendering] Deployed nvngx_dlssnr.dll to '{installPath}' (sentinel {(new FileInfo(sentinel).Length == 0 ? "RHI-owned" : "keeps the game's backup")})");
            return;
        }
        if (!File.Exists(sentinel))
        {
            CrashReporter.Log($"[NeuralRendering] nvngx_dlssnr.dll in '{installPath}' is the game's own — left as is");
            return;
        }
        var real = DlssNrCostScalerService.ResolveRealNrDllPath(dest);
        if (VulkanLayerService.FilesIdentical(cachedNrPath, real))
        {
            CrashReporter.Log($"[NeuralRendering] nvngx_dlssnr.dll in '{installPath}' already the selected version");
            return;
        }
        if (!DlssNrCostScalerService.ReplaceRealNrDll(dest, cachedNrPath))
            File.Copy(cachedNrPath, dest, overwrite: true);
        CrashReporter.Log($"[NeuralRendering] Replaced RHI's nvngx_dlssnr.dll in '{installPath}' with the selected version");
    }

    private static string? FindStagedAddon(string packageName, string extension)
    {
        var stagingDir = AddonPackService.GetStagingDir();
        // Try sanitized package name first (AddonPackService.SanitizeFileName pattern)
        var safeName = new string(packageName.Select(c =>
            Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
        var candidate = Path.Combine(stagingDir, safeName + extension);
        if (File.Exists(candidate)) return candidate;
        // Also check versions.json OriginalName entries via directory scan
        foreach (var f in Directory.EnumerateFiles(stagingDir, $"*{extension}"))
        {
            var fn = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
            if (packageName.ToLowerInvariant().Contains(fn) || fn.Contains("bridge") || fn.Contains("feed"))
                return f;
        }
        return null;
    }

    private async Task RemoveFeederShadersAsync(string installPath, string gameName, string store, GameCardViewModel card)
    {
        try
        {
            var gameKey     = Models.GameKey.FromCard(gameName, store).ToKey();
            var shadersDir  = Path.Combine(installPath, ShaderPackService.GameReShadeShaders, "Shaders");
            var texturesDir = Path.Combine(installPath, ShaderPackService.GameReShadeShaders, "Textures");

            // Delete specific pack files
            foreach (var packId in new[] { "DLSS5Feeder", "LumeniteFX" })
            {
                foreach (var f in _shaderPackService.GetPackShaderFiles(new[] { packId }))
                    try { if (File.Exists(Path.Combine(shadersDir, f))) File.Delete(Path.Combine(shadersDir, f)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[DetailPanelBuilder.RemoveFeederShaders] Shader '{f}' not removed — {ex.Message}"); }
            }
            // Lumenite textures
            if (Directory.Exists(texturesDir))
                foreach (var f in Directory.GetFiles(texturesDir, "lumenite_*"))
                    try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { CrashReporter.Log($"[DetailPanelBuilder.RemoveFeederShaders] Texture '{Path.GetFileName(f)}' not removed — {ex.Message}"); }
            // Subfolders + loose files we deployed
            try { if (Directory.Exists(Path.Combine(shadersDir, "DLSS5Feeder")))  Directory.Delete(Path.Combine(shadersDir, "DLSS5Feeder"),  true); } catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.RemoveFeederShaders] Failed to delete DLSS5Feeder folder — {ex.Message}"); }
            try { if (Directory.Exists(Path.Combine(shadersDir, "LumeniteFX")))   Directory.Delete(Path.Combine(shadersDir, "LumeniteFX"),   true); } catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.RemoveFeederShaders] Failed to delete LumeniteFX folder — {ex.Message}"); }
            try { if (File.Exists(Path.Combine(shadersDir, "DLSS5_Feed.fx")))     File.Delete(Path.Combine(shadersDir, "DLSS5_Feed.fx")); }     catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.RemoveFeederShaders] Failed to delete DLSS5_Feed.fx — {ex.Message}"); }
            try { if (File.Exists(Path.Combine(shadersDir, "lumenite_Kernel.fx"))) File.Delete(Path.Combine(shadersDir, "lumenite_Kernel.fx")); } catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.RemoveFeederShaders] Failed to delete lumenite_Kernel.fx — {ex.Message}"); }
            try { if (Directory.Exists(Path.Combine(shadersDir, "include")))      Directory.Delete(Path.Combine(shadersDir, "include"),       true); } catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.RemoveFeederShaders] Failed to delete include folder — {ex.Message}"); }

            await DispatchAsync(_window.DispatcherQueue, () =>
            {
                // Update persisted shader selection — remove our packs, keep others
                var current = _gameNameService.PerGameShaderSelection.TryGetValue(gameKey, out var sel)
                    ? sel.ToList() : new List<string>();
                var remaining = current
                    .Where(p => !p.Equals("DLSS5Feeder", StringComparison.OrdinalIgnoreCase)
                             && !p.Equals("LumeniteFX",  StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (remaining.Count > 0)
                    _gameNameService.PerGameShaderSelection[gameKey] = remaining;
                else
                {
                    _gameNameService.PerGameShaderSelection.Remove(gameKey);
                    _window.ViewModel.SetPerGameShaderMode(gameName, "Global", store);
                    card.ShaderModeOverride = null;
                }
                _window.ViewModel.SaveSettingsPublic();
                return _window.ViewModel.DeployShadersForCardAsync(card);
            }).Unwrap().ConfigureAwait(false);
        }
        catch (Exception ex) { CrashReporter.Log($"[NeuralRendering.RemoveFeederShaders] Failed for '{gameName}' — {ex.Message}"); }
    }

    private void RemoveNrConflictingAddonsFromPerGameSelection(string gameName, string store, string[] conflicting)
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (!_gameNameService.PerGameAddonSelection.TryGetValue(key, out var perGame) || perGame == null) return;
        bool changed = false;
        foreach (var c in conflicting)
            if (perGame.RemoveAll(a => a.Equals(c, StringComparison.OrdinalIgnoreCase)) > 0)
                changed = true;
        if (changed)
        {
            _window.ViewModel.SaveSettingsPublic();
            CrashReporter.Log($"[NeuralRendering] Removed conflicting addons (DLSS5 Tool / ShortFuse) from per-game selection for '{gameName}'");
        }
    }

    private static void RemoveAddonFile(string installPath, string fileName, string logCtx)
    {
        var path = Path.Combine(installPath, fileName);
        try
        {
            if (File.Exists(path)) { File.Delete(path); CrashReporter.Log($"[{logCtx}] Deleted '{path}'"); }
        }
        catch (Exception ex) { CrashReporter.Log($"[{logCtx}] Delete failed '{path}' — {ex.Message}"); }
    }

    private Task<T> DispatchAsync<T>(Microsoft.UI.Dispatching.DispatcherQueue dispatcher, Func<T> func)
    {
        return UiDispatch.InvokeAsync(action => dispatcher.TryEnqueue(() => action()), func, _window.LifetimeToken);
    }
}
