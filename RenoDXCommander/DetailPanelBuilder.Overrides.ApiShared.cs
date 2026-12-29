// DetailPanelBuilder.Overrides.ApiShared.cs — the Graphics API override, shared by the game settings ⚙ and the ReShade ⚙
// (two-places rule, like DetailPanelBuilder.Overrides.RsShared.cs): both read the saved value with GetApiDisplay and
// change it with ApplyApiOverride, so a change in one shows in the other.

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    internal static readonly string[] ApiItems = { N("Auto"), "DirectDraw", "Glide", "DirectX8", "DirectX9", "DirectX10", "DirectX11", "DirectX12", "Vulkan", "OpenGL" };

    /// <summary>The saved override as a dropdown item ("Auto" when none).</summary>
    internal string GetApiDisplay(GameCardViewModel card)
    {
        var saved = _window.ViewModel.GetApiOverride(card.GameName, card.Source);
        if (saved == null || saved.Count == 0) return "Auto";
        // Several saved APIs (older data): the most specific / newest wins, as before
        foreach (var api in new[] { "DirectX12", "DirectX11", "Vulkan", "OpenGL", "DirectX10", "DirectX9", "DirectX8", "DirectDraw", "Glide" })
            if (saved.Contains(api, StringComparer.OrdinalIgnoreCase)) return api;
        return "Auto";
    }

    /// <summary>Both API pickers report a refusal separately from a successful change that kept ReShade.</summary>
    internal async Task<(bool Removed, string? Error)> PickApiOverrideAsync(GameCardViewModel card, string capturedName, string selected)
    {
        var change = await CheckGraphicsOverridesAsync(card.InstallPath, selected, GetApiDisplay(card));
        if (change.Blocked) return (false, AuxInstallService.BridgeReShadeMessage);
        if (change.Api == null) return (false, null);
        return (await ApplyApiOverrideAsync(card, capturedName, change.Api, rebuildNow: false), null);
    }

    /// <summary>
    /// Saves the override ("Auto" clears it), updates the card's APIs and, when the game moves between DirectX and
    /// Vulkan, removes the ReShade install of the other kind. <paramref name="rebuildNow"/>: rebuild the detail panel
    /// straight away (Reset); the cogs pass false and refreshes its rows instead, so the open ⚙ stays.
    /// Returns true when ReShade was removed because of the switch.
    /// </summary>
    internal async Task<bool> ApplyApiOverrideAsync(GameCardViewModel card, string capturedName, string selected, bool rebuildNow)
    {
        List<string>? apiEnumNames = selected is "DirectDraw" or "Glide" or "DirectX8" or "DirectX9" or "DirectX10" or "DirectX11" or "DirectX12" or "Vulkan" or "OpenGL"
            ? new() { selected }
            : null; // "Auto" clears the override

        _window.ViewModel.SetApiOverride(capturedName, apiEnumNames, card.Source);

        var targetCard = FindCard(card, capturedName);
        if (targetCard == null) return false;

        bool wasVulkan = targetCard.RequiresVulkanInstall;
        if (apiEnumNames != null)
        {
            var newApis = new HashSet<GraphicsApiType>();
            foreach (var name in apiEnumNames)
                if (Enum.TryParse<GraphicsApiType>(name, out var apiType)) newApis.Add(apiType);
            targetCard.DetectedApis = newApis;
            targetCard.IsDualApiGame = GraphicsApiDetector.IsDualApi(targetCard.DetectedApis);
            targetCard.GraphicsApi = _window.ViewModel.DetectGraphicsApi(
                targetCard.InstallPath, EngineType.Unknown, capturedName, targetCard.Source, targetCard.DetectedGame?.SteamAppId);
        }
        else
        {
            // "Auto": re-detect from scanning
            await _window.ViewModel.RedetectGameApisAsync(targetCard);
            if (_window.ViewModel.HasApiOverride(capturedName, targetCard.Source)) return false; // another API was picked meanwhile
        }

        // Now that GraphicsApi is resolved, check if Vulkan state changed
        bool willBeVulkan = targetCard.GraphicsApi == GraphicsApiType.Vulkan && !targetCard.IsDualApiGame;
        bool removedReShade = false;

        // Changing the detected API does not transfer ownership of a Bridge frontend.
        bool removeProxy = !wasVulkan && willBeVulkan && targetCard.IsRsInstalled;
        bool removeLayer = wasVulkan && !willBeVulkan && targetCard.VulkanRsIniExists;
        if ((removeProxy || removeLayer) && await Task.Run(() => AuxInstallService.HasBridgeReShade(targetCard.InstallPath)))
        {
            _window.ShowStatusBarMessage(AuxInstallService.BridgeReShadeMessage, TimeSpan.FromSeconds(10));
        }
        else if (removeProxy)
        {
            CrashReporter.Log($"[ApiOverride] Switching '{capturedName}' to Vulkan — uninstalling DX ReShade ({targetCard.RsInstalledFile})");
            _window.ViewModel.UninstallReShade(targetCard);
            removedReShade = true;
        }
        // Switching FROM Vulkan: remove the Vulkan ReShade footprint
        else if (removeLayer)
        {
            CrashReporter.Log($"[ApiOverride] Switching '{capturedName}' from Vulkan — uninstalling Vulkan ReShade");
            _window.ViewModel.UninstallVulkanReShadeCommand.Execute(targetCard);
            removedReShade = true;
        }

        // Re-evaluate Luma injection inline (synchronous) so LumaMod is updated before the panel rebuilds
        _window.ViewModel.ReevaluateLumaForCard(targetCard);
        targetCard.NotifyAll();
        CrashReporter.Log($"[ApiOverride] '{capturedName}' Graphics API = {selected}");

        if (!ReferenceEquals(_window.ViewModel.SelectedGame, targetCard)) return removedReShade; // another game is shown by now
        if (rebuildNow)
        {
            // RequestReselect is a no-op when the game is already selected: rebuild directly
            _window.PopulateDetailPanel(targetCard);
            _window.RequestReselect(capturedName);
        }
        else
        {
            UpdateDetailComponentRows(targetCard);
            QueueOverridesRebuild(capturedName);
        }
        return removedReShade;
    }
}
