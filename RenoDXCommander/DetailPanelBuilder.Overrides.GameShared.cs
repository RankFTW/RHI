// DetailPanelBuilder.Overrides.GameShared.cs — game-wide per-game settings (they were in Game Overrides until 2.9.6.3).
// Game name, bitness, Graphics API (ApiShared) and Reset → the game settings ⚙ (DetailLayoutHost.GameSettings.cs);
// wiki mod name and wiki lookup → the RenoDX ⚙.

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    internal static readonly string[] BitnessItems = { N("Auto"), "32-bit", "64-bit" };

    // Compare the saved choices, not a detected renderer (a converter may use another API).
    // Do this before saving anything, including other options in the same control request.
    internal static async Task<(string? Api, string? Bitness, bool Blocked)> CheckGraphicsOverridesAsync(
        string? folder, string? api = null, string? savedApi = null, string? bitness = null, string? savedBitness = null)
    {
        if (api == savedApi) api = null;
        if (bitness == savedBitness) bitness = null;
        bool blocked = (api != null || bitness != null) && await Task.Run(() => AuxInstallService.HasBridgeReShade(folder));
        return (api, bitness, blocked);
    }

    // ── Bitness ─────────────────────────────────────────────────────────────────

    internal string GetBitnessDisplay(GameCardViewModel card) => _window.ViewModel.GetBitnessOverride(card.GameName, card.Source) switch
    {
        "32" => "32-bit",
        "64" => "64-bit",
        _ => "Auto",
    };

    /// <summary>
    /// Saves the bitness override ("Auto" clears it). When the game's effective bitness changes, every component is
    /// uninstalled first (their files are named by bitness), except in Vulkan games (the global layer has both).
    /// <paramref name="rebuildNow"/>: rebuild the detail panel straight away. Returns true when components were removed.
    /// <paramref name="error"/> is set, and the bitness stays as it was, when OptiScaler couldn't be removed.
    /// </summary>
    internal bool ApplyBitnessOverride(GameCardViewModel card, string capturedName, string selected, bool rebuildNow, out string? error)
    {
        error = null;
        string? overrideValue = selected switch { "32-bit" => "32", "64-bit" => "64", _ => null };
        var previousOverride = _window.ViewModel.GetBitnessOverride(capturedName, card.Source);
        _window.ViewModel.SetBitnessOverride(capturedName, overrideValue, card.Source);

        var targetCard = FindCard(card, capturedName);
        if (targetCard == null) return false;

        var previousIs32Bit = targetCard.Is32Bit;
        bool newIs32Bit = overrideValue switch
        {
            "32" => true,
            "64" => false,
            // "Auto": re-resolve from auto-detection
            _ => _window.ViewModel.ResolveIs32Bit(capturedName, _peHeaderService.DetectGameArchitecture(targetCard.InstallPath), targetCard.Source ?? ""),
        };

        // If bitness actually changed, uninstall all components BEFORE updating card.Is32Bit
        // (uninstall methods use card.Is32Bit to resolve filenames of deployed DLLs)
        bool removed = false;
        if (previousIs32Bit != newIs32Bit && !targetCard.RequiresVulkanInstall)
        {
            // OptiScaler first: it's the one that can refuse (game running), and then nothing else may change
            if (targetCard.IsOsInstalled && !_optiScalerService.Uninstall(targetCard))
            {
                _window.ViewModel.SetBitnessOverride(capturedName, previousOverride, card.Source);
                error = L("Couldn't remove {0} (is the game running?). Nothing was changed.", "OptiScaler");
                targetCard.OsActionMessage = L("❌ Uninstall failed: {0}", error);
                CrashReporter.Log($"[BitnessOverride] '{capturedName}': not set to {selected}, OptiScaler couldn't be removed");
                return false;
            }
            removed = true;
            if (targetCard.IsRsInstalled) _window.ViewModel.UninstallReShade(targetCard);
            if (targetCard.IsDcInstalled) _window.ViewModel.UninstallDc(targetCard);
            if (targetCard.InstalledRecord != null) _window.ViewModel.UninstallMod(targetCard);
            if (targetCard.IsUlInstalled) _window.ViewModel.UninstallUl(targetCard);
            if (targetCard.IsDxvkInstalled) _window.ViewModel.UninstallDxvk(targetCard);
            if (targetCard.IsRefInstalled) _window.ViewModel.UninstallREFramework(targetCard);
            if (targetCard.IsLumaInstalled) _window.ViewModel.UninstallLuma(targetCard);
        }

        targetCard.Is32Bit = newIs32Bit;
        targetCard.NotifyAll();
        CrashReporter.Log($"[BitnessOverride] '{capturedName}' = {selected}{(removed ? " (bitness changed: components uninstalled)" : "")}");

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
        return removed;
    }

    // ── Game name and wiki name ─────────────────────────────────────────────────

    /// <summary>The auto-detected store name to go back to (the current name when it was never renamed).</summary>
    internal string GetOriginalGameName(string gameName) => (_window.ViewModel.GetOriginalStoreName(gameName) ?? gameName).Trim();

    /// <summary>Renames this store's copy of the game (its per-game settings follow). False when the name is empty or unchanged.</summary>
    internal bool RenameGameTo(string currentName, string newName, string store)
    {
        newName = newName.Trim();
        if (string.IsNullOrWhiteSpace(newName) || newName.Equals(currentName, StringComparison.OrdinalIgnoreCase)) return false;
        var renamed = _window.ViewModel.RenameGame(currentName, newName, store);
        _window.RequestReselect(newName, renamed);
        return true;
    }

    internal string GetWikiName(string gameName) => _window.ViewModel.GetUserNameMapping(gameName) ?? "";

    /// <summary>Saves the wiki mod name the game is looked up by ("" removes it, so the game name is used).</summary>
    internal void SetWikiName(string gameName, string wikiName)
    {
        wikiName = wikiName.Trim();
        var existing = _window.ViewModel.GetNameMapping(gameName);
        if (wikiName.Length > 0)
        {
            if (!wikiName.Equals(existing, StringComparison.OrdinalIgnoreCase))
                _window.ViewModel.AddNameMapping(gameName, wikiName);
        }
        else if (existing != null)
            _window.ViewModel.RemoveNameMapping(gameName);
    }

    internal string GetWikiLookupDisplay(string gameName) =>
        _window.ViewModel.IsWikiExcluded(gameName) ? WikiExcludedItem : WikiIncludedItem;

    internal void SetWikiLookup(string gameName, string choice)
    {
        bool exclude = choice == WikiExcludedItem;
        if (exclude != _window.ViewModel.IsWikiExcluded(gameName))
            _window.ViewModel.ToggleWikiExclusion(gameName);
    }

    // ── Reset ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Resets this game's per-game settings to their defaults (the game settings ⚙'s Reset; it was Game Overrides'
    /// Reset Overrides until 2.9.6.3): name, wiki name and lookup, shaders, addons, DLL names, update inclusion,
    /// No Addons ReShade, DXVK, bitness, Graphics API, ReShade channel, launch options, HDR and RES toggles, DLSS
    /// presets, display modes and the RHI overlay. The steps that change files run one after another: DXVK's uninstall
    /// puts ReShade back as a DirectX DLL, so it has to be done before ReShade is reinstalled.
    /// </summary>
    internal async Task<string?> ResetGameSettingsAsync(GameCardViewModel card)
    {
        var vm = _window.ViewModel;
        var name = card.GameName;
        // Reset also removes converters and re-detects bitness when both selectors already say Auto.
        var folder = card.InstallPath;
        if (await Task.Run(() => AuxInstallService.HasBridgeReShade(folder))) return AuxInstallService.BridgeReShadeMessage;
        if (await vm.LaunchExeOverrideErrorAsync(card, "") is { } error) return error;
        var store = card.Source ?? "";
        // Read now: a library refresh while this runs empties the list of detected names
        var detectedName = GetOriginalGameName(name);

        // DXVK first: uninstall if active. The variant and Lilium preset describe the installed DXVK: clear them only
        // once it's gone, or Update would deploy another variant's DLLs over a kept (game running) install.
        try
        {
            if (card.DxvkEnabled || card.DxvkStatus is GameStatus.Installed or GameStatus.UpdateAvailable)
                await vm.HandleDxvkToggleAsync(card, false, _window.Content.XamlRoot);
            if (card.DxvkStatus is GameStatus.Installed or GameStatus.UpdateAvailable)
                CrashReporter.Log($"[DetailPanelBuilder.ResetGameSettings] '{name}': DXVK not uninstalled — variant and Lilium preset kept");
            else
            {
                vm.SetDxvkVariantOverride(name, null, store);
                vm.SetLiliumPreset(name, 0, store);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DetailPanelBuilder.ResetGameSettings] '{name}': DXVK reset failed — {ex.Message}");
        }

        // Bitness and Graphics API go through the shared methods first when they are overridden: a change of
        // bitness uninstalls the components, and a switch between DirectX and Vulkan removes the other ReShade.
        string? bitnessError = null;
        if (GetBitnessDisplay(card) != "Auto") ApplyBitnessOverride(card, name, "Auto", rebuildNow: true, out bitnessError);
        if (GetApiDisplay(card) != "Auto") await ApplyApiOverrideAsync(card, name, "Auto", rebuildNow: true);

        // Wiki mod name and lookup
        if (vm.GetNameMapping(name) != null) vm.RemoveNameMapping(name);
        if (vm.IsWikiExcluded(name)) vm.ToggleWikiExclusion(name);

        // Shader mode → Global
        if (vm.GetPerGameShaderMode(name, store) != "Global")
        {
            vm.SetPerGameShaderMode(name, "Global", store);
            card.ShaderModeOverride = null; // update card in-memory so DeployShadersForCard uses global
            _gameNameService.PerGameShaderSelection.Remove(GameKey.FromCard(name, store).ToKey());
            _gameNameService.PerGameShaderSelection.Remove(name); // legacy fallback
            await vm.DeployShadersForCardAsync(card);
        }

        // VRAM Evict add-on override → Global
        if (vm.GetVramEvictAddonOverride(name, store) != null)
        {
            vm.SetVramEvictAddonOverride(name, null, store);
            if (card.RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable)
                VramEvictClient.SyncSingleFolder(card.InstallPath, !card.UseNormalReShade && vm.ResolveVramEvictAddon(name, store), card.Is32Bit, card.RequiresVulkanInstall);
        }

        // Addon mode → Global
        if (vm.GetPerGameAddonMode(name, store) != "Global")
        {
            vm.SetPerGameAddonMode(name, "Global", store);
            _ = vm.DeployAddonsForCardAsync(card);
        }

        // DLL names back to the defaults (Load OptiScaler as ASI off first, so an installed OptiScaler.asi is renamed back)
        if (vm.GetOsAsiMode(name) && vm.SetOsAsiMode(card, false) is { } osAsiError)
            CrashReporter.Log($"[DetailPanelBuilder.ResetGameSettings] '{name}': OptiScaler stays OptiScaler.asi — {osAsiError}");
        _dllOverrideService.SetOsDllOverride(name, "");
        vm.DisableDllOverride(card);
        card.NotifyAll();

        // Include everything in Update All
        if (vm.IsUpdateAllExcludedReShade(name, store)) vm.ToggleUpdateAllExclusionReShade(name, store);
        if (vm.IsUpdateAllExcludedRenoDx(name, store)) vm.ToggleUpdateAllExclusionRenoDx(name, store);
        if (vm.IsUpdateAllExcludedUl(name, store)) vm.ToggleUpdateAllExclusionUl(name, store);
        if (vm.IsUpdateAllExcludedDc(name, store)) vm.ToggleUpdateAllExclusionDc(name, store);
        if (vm.IsUpdateAllExcludedOs(name, store)) vm.ToggleUpdateAllExclusionOs(name, store);
        if (vm.IsUpdateAllExcludedRef(name, store)) vm.ToggleUpdateAllExclusionRef(name, store);
        if (vm.IsUpdateAllExcludedDxvk(name, store)) vm.ToggleUpdateAllExclusionDxvk(name, store);
        if (vm.IsUpdateAllExcludedLuma(name, store)) vm.ToggleUpdateAllExclusionLuma(name, store);

        // RTX Encore's Intel files back to the default (replace, or keep for games in the manifest list)
        if (vm.GetRtxEncoreKeepGameIntelChoice(name, store) is bool keptChoice)
        {
            vm.SetRtxEncoreKeepGameIntel(name, null, store);
            if (keptChoice != vm.GetRtxEncoreKeepGameIntel(name, store) && !card.IsRunning)
            {
                try { await vm.ApplyRtxEncoreIntelFilesAsync(card); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
                { CrashReporter.Log($"[DetailPanelBuilder.ResetGameSettings] '{name}': RTX Encore Intel files not changed — {ex.Message}"); }
            }
        }

        // NR Nexus private SR: reset the actual DLL to the bundled version before clearing the choice.
        if (!string.IsNullOrEmpty(vm.GetNrNexusSrVersion(name, store)))
        {
            try { await vm.ApplyNrNexusSrSelectionAsync(card, ""); }
            catch (Exception ex)
            { CrashReporter.Log($"[DetailPanelBuilder.ResetGameSettings] '{name}': NR Nexus SR reset failed — {ex.Message}"); }
        }

        // ReShade without add-ons → with add-ons
        if (card.UseNormalReShade) vm.SetUseNormalReShade(card, false);

        // Bitness and Graphics API overrides (cleared above when they were set; this covers every stored form)
        bool hadApiOverride = vm.HasApiOverride(name, store);
        if (bitnessError == null) vm.SetBitnessOverride(name, null, store);
        vm.SetApiOverride(name, null, store);

        // Custom ReShade DLL selection (composite key + legacy fallback)
        _gameNameService.CustomReShadeSelection.Remove(GameKey.FromCard(name, store).ToKey());
        _gameNameService.CustomReShadeSelection.Remove(name);

        // ReShade channel → Stable, the way the ReShade ⚙ does it: an installed ReShade is reinstalled, and a Vulkan
        // game's channel changes for every Vulkan game, because they share one layer
        if (!string.IsNullOrEmpty(vm.GetReShadeChannelOverride(name, store)))
        {
            try { await ApplyRsChannelAsync(card, name, "Stable", new RsChannelPick()); }
            catch (Exception ex) { CrashReporter.Log($"[DetailPanelBuilder.ResetGameSettings] '{name}': ReShade channel reset failed — {ex.Message}"); }
        }

        // Launch executable and arguments
        _gameNameService.LaunchExeOverrides.Remove(name);
        _gameNameService.LaunchArgsOverrides.Remove(name);
        _gameNameService.DisplayLayoutOverrides.Remove(name);

        // HDR and RES buttons follow Settings again
        _gameNameService.HdrToggleOverrides.Remove(name);
        _gameNameService.ResToggleOverrides.Remove(name);
        vm.SaveSettingsPublic();

        // Card back to the auto-detected bitness and APIs (the overrides are cleared now)
        card.Is32Bit = vm.ResolveIs32Bit(name, _peHeaderService.DetectGameArchitecture(card.InstallPath), card.Source ?? "");
        if (hadApiOverride) await vm.RedetectGameApisAsync(card); // without one the card already has what was detected
        card.NotifyAll();

        // DLSS presets → Default
        if (_dlssPresetService.IsSupported)
        {
            var path = card.InstallPath;
            bool resetNr = FeatureFlags.DlssNr && card.HasDlssnr;
            await Task.Run(() => // NVIDIA profile writes are slow: not on the UI thread
            {
                _dlssPresetService.SetSrPreset(name, path, 0);
                _dlssPresetService.SetRrPreset(name, path, 0);
                _dlssPresetService.SetFgPreset(name, path, 0);
                if (resetNr) _dlssPresetService.SetNrPreset(name, path, 0);
            });
        }

        // Forget the game's display mode state (what it swaps and its values per mode; files are left alone)
        vm.SetGammaOverride(name, "Auto", store);
        vm.ResetDisplayModeState(card);
        _window.RefreshDisplayModeUi(card);

        // Turn the RHI overlay back on
        if (vm.IsOverlayDisabled(name, store))
        {
            vm.SetOverlayDisabled(name, false, store);
            _window.RefreshOverlayPassthrough();
        }

        CrashReporter.Log($"[DetailPanelBuilder.ResetGameSettings] Settings reset for: {name}");

        // Name back to the detected one, last: a rename reloads the library, which must not happen in the middle of this
        if (!RenameGameTo(name, detectedName, store))
            QueueOverridesRebuild(name); // the sections and the override notes show the defaults again
        return null;
    }
}
