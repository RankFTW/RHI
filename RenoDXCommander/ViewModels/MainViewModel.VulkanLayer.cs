// MainViewModel.VulkanLayer.cs — keeps the shared Vulkan ReShade layer DLL on the chosen channel.

using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    private static bool UsesSharedVulkanLayer(GameCardViewModel card) =>
        card.RequiresVulkanInstall && !AuxInstallService.HasBridgeReShade(card.InstallPath);

    /// <summary>
    /// The channel the shared Vulkan layer should run. <paramref name="preferred"/>'s own override
    /// wins, then any other Vulkan game's (they're kept the same), else Stable.
    /// </summary>
    public string ResolveVulkanLayerChannel(GameCardViewModel? preferred = null)
    {
        var overrides = new List<string?>();
        if (preferred != null && !AuxInstallService.HasBridgeReShade(preferred.InstallPath))
            overrides.Add(GetReShadeChannelOverride(preferred.GameName, preferred.Source ?? ""));
        overrides.AddRange(_allCards
            .Where(UsesSharedVulkanLayer)
            .Select(c => GetReShadeChannelOverride(c.GameName, c.Source ?? "")));
        return VulkanLayerService.ResolveLayerChannel(overrides);
    }

    /// <summary>
    /// Copies the build for the Vulkan channel into C:\ProgramData\ReShade\ when it differs
    /// (downloads a legacy version first if needed), then refreshes every Vulkan card's version.
    /// Returns false when the layer couldn't be replaced (a Vulkan game is running, administrator prompt declined).
    /// </summary>
    public async Task<bool> SyncVulkanLayerAsync(GameCardViewModel? preferred = null)
    {
        if (preferred != null && RefuseBridgeReShadeChange(preferred)) return false;
        var channel = ResolveVulkanLayerChannel(preferred);
        try
        {
            if (string.Equals(channel, AuxInstallService.ChannelAsync, StringComparison.OrdinalIgnoreCase)
                && !ReShadeAsyncService.IsStaged)
            {
                var asyncSvc = App.Services?.GetService(typeof(ReShadeAsyncService)) as ReShadeAsyncService;
                if (asyncSvc != null)
                    await asyncSvc.EnsureLatestAsync();
                if (!ReShadeAsyncService.IsStaged)
                {
                    CrashReporter.Log("[MainViewModel.SyncVulkanLayerAsync] ReShade Async download failed — layer left unchanged");
                    return true;
                }
            }

            if (IsLegacyVersion(channel) && !AuxInstallService.IsLegacyVersionCached(channel))
            {
                if (!await AuxInstallService.DownloadLegacyReShadeAsync(channel, _http))
                {
                    CrashReporter.Log($"[MainViewModel.SyncVulkanLayerAsync] Legacy {channel} download failed — layer left unchanged");
                    return true; // not a locked or refused layer; the log says why
                }
            }

            bool isCustom = string.Equals(channel, AuxInstallService.ChannelCustom, StringComparison.OrdinalIgnoreCase);
            var customDll = isCustom ? VulkanCustomDllPath(preferred) : null;
            var (changed, current) = await Task.Run(() =>
            {
                // No 64-bit Custom DLL to use, and the layer holds a 32-bit one: only Stable makes it work again
                bool repair = isCustom && customDll == null && VulkanLayerService.LayerIs32Bit;
                bool copied = VulkanLayerService.SyncLayerToChannel(repair ? "Stable" : channel);
                if (customDll == null) return (copied, !VulkanLayerService.IsLayerOutdated(channel));
                // A fresh layer holds Stable: put the picked DLL there
                try { return (VulkanLayerService.CopyCustomToLayer(customDll), true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    CrashReporter.Log($"[MainViewModel.SyncVulkanLayerAsync] Couldn't copy '{customDll}' to the layer — {ex.Message}");
                    return (false, false);
                }
            });
            var version = await Task.Run(() => AuxInstallService.ReadInstalledVersion(
                VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName));
            CrashReporter.Log($"[MainViewModel.SyncVulkanLayerAsync] channel={channel}, changed={changed}, current={current}, layer version={version ?? "?"}");

            void Apply()
            {
                foreach (var vCard in _allCards.Where(c => c.IsRsInstalled && UsesSharedVulkanLayer(c)))
                {
                    vCard.RsInstalledVersion = version;
                    vCard.SetVulkanLayerInstalledVersion(version); // the Components row reads this one
                    if (current && vCard.RsStatus == GameStatus.UpdateAvailable) vCard.RsStatus = GameStatus.Installed;
                    if (current && vCard.RsActionMessage == VulkanLayerService.CustomDllWaitingMessage) vCard.RsActionMessage = "";
                    vCard.NotifyAll();
                }
                NotifyUpdateButtonChanged();
            }
            if (DispatchUiAction != null) DispatchUiAction(Apply);
            else DispatcherQueue?.TryEnqueue(Apply);
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            CrashReporter.Log($"[MainViewModel.SyncVulkanLayerAsync] Failed for {channel} — {ex.Message}");
            return false;
        }
    }

    /// <summary>Says on the Vulkan games that their changed Custom ReShade DLL isn't in the layer yet. Any thread.</summary>
    private void ShowCustomLayerWaiting(IReadOnlyList<GameCardViewModel> cards)
    {
        void Apply()
        {
            foreach (var card in cards.Where(c => !c.RsIsInstalling)) card.RsActionMessage = VulkanLayerService.CustomDllWaitingMessage;
        }
        if (DispatchUiAction != null) DispatchUiAction(Apply);
        else DispatcherQueue?.TryEnqueue(Apply);
    }

    /// <summary>
    /// The Custom ReShade DLL picked for the Vulkan games (<paramref name="preferred"/>'s pick first), or null. 32-bit picks
    /// don't count: a 32-bit DirectX game keeps its own when DXVK makes it a Vulkan game, and the layer is 64-bit.
    /// </summary>
    private string? VulkanCustomDllPath(GameCardViewModel? preferred)
    {
        var cards = _allCards.Where(UsesSharedVulkanLayer).ToList();
        if (preferred != null) cards.Insert(0, preferred);
        return cards
            .Where(c => string.Equals(GetReShadeChannelOverride(c.GameName, c.Source ?? ""), AuxInstallService.ChannelCustom, StringComparison.OrdinalIgnoreCase))
            .Select(c => AuxInstallService.CustomReShadeSelectionResolver?.Invoke(c.GameName, c.Source ?? ""))
            .Where(f => !string.IsNullOrEmpty(f))
            .Select(f => AuxInstallService.GetCustomReShadePathForFile(f!))
            .FirstOrDefault(p => !VulkanLayerService.Is32BitDll(p));
    }
}
