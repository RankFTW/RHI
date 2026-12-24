// MainViewModel.MfgPlacement.cs — keeps Universal MFG Unlocker in the right place:
// a proxy DLL next to the exe normally, or MFGUnlocker.asi in OptiScaler\plugins when the game
// has an OptiScaler 10 build (nightly, F5, DLSS NR) installed by RHI. Stable 0.9.x is left alone.

using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using Directory = System.IO.Directory;
using File = System.IO.File;
using Path = System.IO.Path;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>Hooks OptiScaler install/uninstall so the mod moves with it. Called once at startup.</summary>
    private void WireMfgPluginHooks()
    {
        OptiScalerService.BeforeV10DeployHook               = card => MoveMfgIntoOptiScaler(card);
        OptiScalerService.V10InstallFailedHook              = card => MoveMfgOutOfOptiScaler(card);
        OptiScalerService.BeforeOptiScalerFolderRemovedHook = card => MoveMfgOutOfOptiScaler(card);
        // RTX Hair files (dxcompiler.dll / dxil.dll) are only for DirectX 12 games
        _rtx40MfgService.RunsDx12Provider = installPath => CardsIn(installPath).Any(UmfgRunsDx12);
        // RTXMFG-Streamline is only for games without DLSS Frame Generation
        _rtx40MfgService.FitsGamesWithoutDlssProvider = installPath => CardsIn(installPath).Any(UmfgFitsWithoutDlss);
        // ... and gets RHI's newest DLSS and DLSS Frame Generation files
        _rtx40MfgService.DlssFilesProvider = async () =>
        {
            if (_dlssStreamlineService.DlssVersions.Count == 0) await _dlssStreamlineService.FetchManifestAsync().ConfigureAwait(false);
            var files = await Task.WhenAll(_dlssStreamlineService.EnsureNewestDlssCachedAsync(),
                _dlssStreamlineService.EnsureNewestDlssgCachedAsync()).ConfigureAwait(false);
            return files.OfType<string>().ToList();
        };

        IEnumerable<GameCardViewModel> CardsIn(string installPath) => _allCards.ToList().Where(c => !string.IsNullOrEmpty(c.InstallPath)
            && string.Equals(c.InstallPath.Replace('/', '\\').TrimEnd('\\'), installPath.Replace('/', '\\').TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Universal MFG Unlocker (1.8.1+) adds DLSS and frame generation itself in this game: 64-bit, DirectX 11, DirectX 12
    /// or Vulkan, and no DLSS Frame Generation of its own. A game with no DLSS result on its card (nothing found, or not
    /// scanned yet) is searched here, so don't call it on the UI thread.
    /// </summary>
    public bool UmfgFitsWithoutDlss(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath) || card.HasDlssg) return false;
        if (!UmfgSceneFeedApi(card.Is32Bit, card.RequiresVulkanInstall,
                GetApiOverride(card.GameName, card.Source ?? ""), card.GraphicsApi, card.DetectedApis)) return false;
        return card.DlssDetection != null || _dlssStreamlineService.Detect(card.InstallPath).DlssgPath == null;
    }

    /// <summary>64-bit DirectX 11, DirectX 12 or Vulkan, by the user's Rendering API override when set, else the detected APIs (1.8.1+).</summary>
    internal static bool UmfgSceneFeedApi(bool is32Bit, bool vulkan, IReadOnlyCollection<string>? apiOverride,
        Models.GraphicsApiType api, IEnumerable<Models.GraphicsApiType> detected)
    {
        if (is32Bit) return false;
        if (apiOverride is { Count: > 0 })
            return apiOverride.Contains(nameof(Models.GraphicsApiType.DirectX11), StringComparer.OrdinalIgnoreCase)
                || apiOverride.Contains(nameof(Models.GraphicsApiType.DirectX12), StringComparer.OrdinalIgnoreCase)
                || apiOverride.Contains(nameof(Models.GraphicsApiType.Vulkan), StringComparer.OrdinalIgnoreCase);
        if (vulkan) return true;
        return detected.Append(api).Any(a => a is Models.GraphicsApiType.DirectX11 or Models.GraphicsApiType.DirectX12 or Models.GraphicsApiType.Vulkan);
    }

    /// <summary>
    /// The game runs DirectX 12 as far as RHI knows (for Universal MFG Unlocker's RTX Hair files): the user's
    /// Rendering API override when set, else DirectX 12 among the detected APIs. Not when it runs through Vulkan
    /// (Vulkan games need no extra files) or the API is unknown.
    /// </summary>
    public bool UmfgRunsDx12(GameCardViewModel card)
    {
        if (card.RequiresVulkanInstall) return false;
        if (GetApiOverride(card.GameName, card.Source ?? "") is { Count: > 0 } apis)
            return apis.Contains(nameof(Models.GraphicsApiType.DirectX12), StringComparer.OrdinalIgnoreCase);
        return card.GraphicsApi == Models.GraphicsApiType.DirectX12 || card.DetectedApis.Contains(Models.GraphicsApiType.DirectX12);
    }

    /// <summary>
    /// True when the mod should be installed as an OptiScaler plugin for this game: RHI installed
    /// OptiScaler here and it is an OptiScaler 10 build (it has the OptiScaler\ subfolder).
    /// </summary>
    public bool IsOptiScalerPluginHost(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return false;
        if (!Directory.Exists(Path.Combine(card.InstallPath, "OptiScaler"))) return false;
        return _auxInstaller.FindRecord(card.GameName, card.InstallPath, OptiScalerService.AddonType) != null;
    }

    /// <summary>Moves a proxy-DLL install of the mod into OptiScaler\plugins. No-op when not installed or already there.</summary>
    internal void MoveMfgIntoOptiScaler(GameCardViewModel card)
    {
        var store   = card.Source ?? "";
        var current = GetRtx40MfgInstalledAs(card.GameName, store);
        if (string.IsNullOrEmpty(current) || Rtx40MfgService.IsPluginInstall(current)) return;

        var moved = _rtx40MfgService.MoveToOptiScalerPlugin(card.InstallPath, current);
        if (moved != null) RecordMfgLocation(card, moved);
    }

    /// <summary>Moves the mod out of OptiScaler\plugins back to a proxy DLL. No-op when it isn't a plugin install.</summary>
    internal void MoveMfgOutOfOptiScaler(GameCardViewModel card)
    {
        var store   = card.Source ?? "";
        var current = GetRtx40MfgInstalledAs(card.GameName, store);
        if (!Rtx40MfgService.IsPluginInstall(current)) return;

        var moved = _rtx40MfgService.MoveOutOfOptiScalerPlugin(card.InstallPath, card.GameName);
        if (moved != null) RecordMfgLocation(card, moved);
    }

    /// <summary>
    /// Makes sure Universal MFG Unlocker is installed for an OptiScaler preset that needs it (UMFG XeFG).
    /// With an OptiScaler 10 build it goes in OptiScaler\plugins (a proxy install is moved there); otherwise
    /// it goes in as a proxy under the first free name. Returns an error message, or null when it's in place.
    /// </summary>
    public async Task<string?> EnsureUniversalMfgForPresetAsync(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return L("This game has no install folder.");
        if (card.MfgAdaInstalled) return L("MFG Unlock is installed, which conflicts with Universal MFG Unlocker. Remove it from the Extras section first.");

        var installPath = card.InstallPath;
        var store       = card.Source ?? "";
        var current     = GetRtx40MfgInstalledAs(card.GameName, store);
        bool installed  = !string.IsNullOrEmpty(current) && _rtx40MfgService.IsInstalledIn(installPath, current);
        bool asPlugin   = await Task.Run(() => IsOptiScalerPluginHost(card));

        try
        {
            if (installed)
            {
                if (asPlugin && !Rtx40MfgService.IsPluginInstall(current)) MoveMfgIntoOptiScaler(card);
                return null;
            }

            // Proxy names, in order of preference; one already in the folder belongs to something else.
            string target = asPlugin
                ? Rtx40MfgService.PluginRelPath
                : ReservedDllNames.Allowed(card.GameName, new[] { "version.dll", "winmm.dll", "dinput8.dll" })
                    .FirstOrDefault(n => !File.Exists(Path.Combine(installPath, n))) ?? "";
            if (target.Length == 0)
                return ReservedDllNames.For(card.GameName).Count > 0
                    ? L("Couldn't install Universal MFG Unlocker: dinput8.dll is taken in this game, and version.dll / winmm.dll are kept free for {0}. Install it from Extras and pick a name.",
                      string.Join(" / ", ReservedDllNames.For(card.GameName).Values))
                    : L("Couldn't install Universal MFG Unlocker: version.dll, winmm.dll and dinput8.dll are all taken in this game. Install it from Extras and pick a name.");

            bool ok = await Task.Run(async () =>
            {
                if (!_rtx40MfgService.IsStagingReady || _rtx40MfgService.HasUpdate)
                    await _rtx40MfgService.EnsureStagingAsync().ConfigureAwait(false);
                if (!asPlugin)
                    await _rtx40MfgService.EnsureXessStagingAsync().ConfigureAwait(false);
                await _rtx40MfgService.PrepareRtxHairStagingAsync(installPath, target).ConfigureAwait(false);
                await _rtx40MfgService.PrepareStreamlineFilesAsync(installPath, target).ConfigureAwait(false);
                return _rtx40MfgService.Install(installPath, target);
            });
            if (!ok) return L("Couldn't download Universal MFG Unlocker. Try again, or install it from Extras.");

            RecordMfgLocation(card, target);
            _crashReporter.Log($"[MainViewModel.EnsureUniversalMfgForPreset] Installed for '{card.GameName}' as {target}");
            return null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
        {
            _crashReporter.Log($"[MainViewModel.EnsureUniversalMfgForPreset] '{card.GameName}' — {ex.Message}");
            return L("Couldn't install Universal MFG Unlocker: {0}", ex.Message);
        }
    }

    /// <summary>
    /// Saves the mod's new location. Done straight away on the UI thread so a following step in
    /// the same handler sees it; queued to the UI thread otherwise (settings are UI-thread state).
    /// </summary>
    private void RecordMfgLocation(GameCardViewModel card, string installedAs)
    {
        void Apply()
        {
            SetRtx40MfgInstalledAs(card.GameName, installedAs, card.Source ?? "");
            card.SetMfgState(mfgAdaInstalled: card.MfgAdaInstalled, mfgAdaRtx40Conflict: card.MfgAdaInstalled, rtx40MfgInstalled: true);
        }
        if (DispatcherQueue == null || DispatcherQueue.HasThreadAccess) Apply();
        else DispatcherQueue.TryEnqueue(Apply);
    }

    /// <summary>
    /// Startup pass: games that have both OptiScaler 10 and the mod as a proxy DLL get the mod
    /// moved into OptiScaler\plugins; plugin installs whose OptiScaler is gone (or is now 0.9)
    /// move back out. Hidden games are left alone.
    /// </summary>
    private void ReconcileMfgPlacementForAllGames()
    {
        foreach (var card in _allCards.ToList())
        {
            if (card.IsHidden || string.IsNullOrEmpty(card.InstallPath)) continue;
            var current = GetRtx40MfgInstalledAs(card.GameName, card.Source ?? "");
            if (string.IsNullOrEmpty(current)) continue;
            try
            {
                bool host = IsOptiScalerPluginHost(card);
                if (host && !Rtx40MfgService.IsPluginInstall(current)) MoveMfgIntoOptiScaler(card);
                else if (!host && Rtx40MfgService.IsPluginInstall(current)) MoveMfgOutOfOptiScaler(card);
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.ReconcileMfgPlacement] '{card.GameName}' — {ex.Message}");
            }
        }
    }
}
