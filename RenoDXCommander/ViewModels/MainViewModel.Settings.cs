// MainViewModel.Settings.cs -- Settings persistence, name mappings, overrides, and per-game configuration.

using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>Sets the per-game Vulkan rendering path preference. "DirectX" removes the override (default).</summary>
    public void SetVulkanRenderingPath(string gameName, string renderingPath, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (renderingPath == "DirectX")
            _vulkanRenderingPaths.Remove(key);
        else
            _vulkanRenderingPaths[key] = renderingPath;
        SaveNameMappings();
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null)
        {
            card.VulkanRenderingPath = renderingPath;
            card.NotifyAll();
        }
    }

    /// <summary>Returns the persisted bitness override for a game, or null if no override set.</summary>
    public string? GetBitnessOverride(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _bitnessOverrides.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>Sets the per-game bitness override. Null or "Auto" removes the override; "32" or "64" sets it.</summary>
    public void SetBitnessOverride(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value == null || value.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            _bitnessOverrides.Remove(key);
        else
            _bitnessOverrides[key] = value;
        SaveNameMappings();
    }

    // ── API Override ─────────────────────────────────────────────────────────────

    /// <summary>Returns the persisted API override for a game, or null if no override set.</summary>
    public List<string>? GetApiOverride(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _apiOverrides.TryGetValue(key, out var apis) ? apis : null;
    }

    /// <summary>Sets the per-game API override. Null removes the override; otherwise stores the list of enabled API names.</summary>
    public void SetApiOverride(string gameName, List<string>? apis, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (apis == null)
            _apiOverrides.Remove(key);
        else
            _apiOverrides[key] = apis;
        SaveNameMappings();
    }

    // ── ReShade Channel Override ──────────────────────────────────────────────────

    /// <summary>Returns the persisted ReShade channel override for a game, or null if no override set (uses global default).</summary>
    public string? GetReShadeChannelOverride(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_reShadeChannelOverrides.TryGetValue(key, out var value)) return value;
        // Fallback to name-only for legacy entries
        return _reShadeChannelOverrides.TryGetValue(gameName, out value) ? value : null;
    }

    /// <summary>Sets the per-game ReShade channel override. Null removes the override (use global); "Stable" or "Nightly" sets it. "Custom" uses user-supplied DLLs. Any other value is a legacy version string.</summary>
    public void SetReShadeChannelOverride(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        // Also check name-only key for legacy entries set before composite key migration
        var previousValue = _reShadeChannelOverrides.TryGetValue(key, out var prev) ? prev
            : (_reShadeChannelOverrides.TryGetValue(gameName, out prev) ? prev : null);

        if (value == null)
        {
            _reShadeChannelOverrides.Remove(key);
            _reShadeChannelOverrides.Remove(gameName); // clear legacy name-only entry too
        }
        else
            _reShadeChannelOverrides[key] = value;
        SaveNameMappings();

        // Auto-manage update exclusion for legacy and custom versions
        bool wasExcluded = IsLegacyVersion(previousValue) || string.Equals(previousValue, "Custom", StringComparison.OrdinalIgnoreCase);
        bool isExcluded = IsLegacyVersion(value) || string.Equals(value, "Custom", StringComparison.OrdinalIgnoreCase);

        if (isExcluded && !wasExcluded)
        {
            // Entering legacy/custom — exclude from ReShade updates
            if (!_updateAllExcludedReShade.Contains(key))
            {
                _updateAllExcludedReShade.Add(key);
                var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(store) || c.Source == store));
                if (card != null) card.ExcludeFromUpdateAllReShade = true;
            }
        }
        else if (!isExcluded && wasExcluded)
        {
            // Leaving legacy/custom — re-include in ReShade updates
            _updateAllExcludedReShade.Remove(key);
            var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(store) || c.Source == store));
            if (card != null) card.ExcludeFromUpdateAllReShade = false;
        }
    }

    /// <summary>Returns true if the channel value is a legacy version string (not null, not "Stable", not "Nightly", not "Custom").</summary>
    public static bool IsLegacyVersion(string? channel) => AuxInstallService.IsLegacyVersion(channel);

    /// <summary>
    /// The channel to install ReShade from for this game: null for No Addons (the latest build without add-on
    /// support), except a legacy version without add-on support, which is passed on with the No Addons flag.
    /// </summary>
    internal string? ReShadeInstallChannel(GameCardViewModel card)
    {
        var channel = ResolveReShadeChannel(card.GameName, card.Source ?? "");
        if (!card.UseNormalReShade) return channel;
        return AuxInstallService.IsLegacyNoAddonChannel(channel) ? channel : null;
    }

    /// <summary>
    /// Resolves the effective ReShade channel for a game.
    /// Returns the per-game override if set, otherwise defaults to Stable.
    /// </summary>
    public string ResolveReShadeChannel(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_reShadeChannelOverrides.TryGetValue(key, out var perGame))
            return perGame;
        return "Stable";
    }

    // ── DXVK Variant Override ─────────────────────────────────────────────────

    /// <summary>Returns the persisted DXVK variant override for a game, or null if no override set (uses global default).</summary>
    public string? GetDxvkVariantOverride(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _dxvkVariantOverrides.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>Sets the per-game DXVK variant override. Null removes the override (use global); "Development", "Stable", or "LiliumHdr" sets it.</summary>
    public void SetDxvkVariantOverride(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value == null)
            _dxvkVariantOverrides.Remove(key);
        else
            _dxvkVariantOverrides[key] = value;
        SaveNameMappings();
    }

    /// <summary>Returns the per-game Lilium HDR DXVK conf preset index (0=Safest, 5=Experimental). Returns 0 if not set.</summary>
    public int GetLiliumPreset(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.LiliumPresetOverrides.TryGetValue(key, out var idx) ? idx : 0;
    }

    /// <summary>Sets the per-game Lilium HDR DXVK conf preset. 0 removes the override (default = Safest).</summary>
    public void SetLiliumPreset(string gameName, int presetIndex, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (presetIndex <= 0)
            _gameNameService.LiliumPresetOverrides.Remove(key);
        else
            _gameNameService.LiliumPresetOverrides[key] = presetIndex;
        SaveNameMappings();
    }

    /// <summary>
    /// Resolves the effective DXVK variant for a game.
    /// Returns the per-game override if set, otherwise the global setting.
    /// </summary>
    public DxvkVariant ResolveDxvkVariant(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_dxvkVariantOverrides.TryGetValue(key, out var perGame))
        {
            return perGame switch
            {
                "Stable" => DxvkVariant.Stable,
                "LiliumHdr" => DxvkVariant.LiliumHdr,
                _ => DxvkVariant.Development,
            };
        }
        return GlobalDxvkVariant();
    }

    /// <summary>The global DXVK variant saved in settings (Lilium HDR when nothing is saved).</summary>
    public DxvkVariant GlobalDxvkVariant() => _settingsViewModel.DxvkVariant switch
    {
        "Stable" => DxvkVariant.Stable,
        "Development" => DxvkVariant.Development,
        _ => DxvkVariant.LiliumHdr,
    };

    // ── OptiScaler Variant Override ───────────────────────────────────────────

    /// <summary>
    /// Returns the OptiScaler variant for a game: "Stable", "Nightly", "DlssNr", "F5" or a custom
    /// build ("Custom:&lt;slug&gt;", see <see cref="OsVariants"/>). A game
    /// without its own choice uses the Settings default (<see cref="SettingsViewModel.OsDefaultVariant"/>).
    /// </summary>
    public string GetOsVariant(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.OsVariantOverrides.TryGetValue(key, out var v)) return v;
        // name-only fallback for legacy
        if (_gameNameService.OsVariantOverrides.TryGetValue(gameName, out var v2)) return v2;
        // A default that points at a custom build the user has since removed falls back to Stable
        return string.IsNullOrEmpty(Settings.OsDefaultVariant) || !OsVariants.IsKnown(Settings.OsDefaultVariant)
            ? "Stable" : Settings.OsDefaultVariant;
    }

    /// <summary>Sets the OptiScaler variant for a game ("Stable" is kept as an explicit choice). Null removes it, so the game follows the Settings default.</summary>
    public void SetOsVariant(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value == null)
            _gameNameService.OsVariantOverrides.Remove(key);
        else
            _gameNameService.OsVariantOverrides[key] = value;
        SaveNameMappings();
    }

    /// <summary>
    /// Changes the default OptiScaler version for new installs. Games that already have OptiScaler
    /// keep the version they have: theirs is saved as their own choice first, so the new default
    /// only applies to games without OptiScaler.
    /// </summary>
    public void SetOsDefaultVariant(string value)
    {
        if (!OsVariants.IsKnown(value) || value == Settings.OsDefaultVariant) return;
        int pinned = 0;
        foreach (var card in _allCards.ToList())
        {
            if (!card.IsOsInstalled) continue;
            var key = GameKey.From(card.GameName, card.Source ?? "").ToKey();
            if (_gameNameService.OsVariantOverrides.ContainsKey(key) || _gameNameService.OsVariantOverrides.ContainsKey(card.GameName)) continue;
            _gameNameService.OsVariantOverrides[key] = GetOsVariant(card.GameName, card.Source ?? "");
            pinned++;
        }
        CrashReporter.Log($"[MainViewModel.SetOsDefaultVariant] {Settings.OsDefaultVariant} -> {value}; kept the current version for {pinned} installed game(s)");
        Settings.OsDefaultVariant = value;
        SaveSettingsPublic();
        SaveNameMappings();
    }

    // ── OptiScaler Nightly cleanup ────────────────────────────────────────────

    /// <summary>Install folders of hidden games (background syncs leave them alone). Snapshot; safe off the UI thread.</summary>
    internal IReadOnlyCollection<string>? HiddenInstallPaths()
    {
        try
        {
            return _allCards.ToArray()
                .Where(c => c.IsHidden && !string.IsNullOrEmpty(c.InstallPath))
                .Select(c => c.InstallPath!)
                .ToList();
        }
        catch (InvalidOperationException ex) // list changed while copying
        {
            _crashReporter.Log($"[MainViewModel.HiddenInstallPaths] {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// The nightly builds to keep when old ones are removed: every build a game is pinned to (its
    /// OptiScaler ⚙, Control's UE fix). Null when Settings › Remove old Nightly builds is off.
    /// </summary>
    internal IReadOnlyCollection<string>? NightlyBuildsToKeep()
    {
        if (!Settings.OsNightlyCleanup) return null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return _gameNameService.OsNightlyBuild.Values
                    .Where(v => !string.IsNullOrEmpty(v))
                    .ToHashSet(StringComparer.Ordinal);
            }
            catch (InvalidOperationException) { } // the pins changed while copying: try again
        }
        CrashReporter.Log("[MainViewModel.NightlyBuildsToKeep] Pins kept changing — skipping cleanup");
        return null;
    }

    /// <summary>
    /// Removes old nightly builds now when the setting is on (background thread). Returns what was
    /// removed, or (0, 0).
    /// </summary>
    internal (int Removed, long Bytes) CleanUpOldNightlyBuilds()
    {
        if (NightlyBuildsToKeep() is not { } keep) return (0, 0);
        return _optiScalerService.RemoveOldNightlyBuilds(keep);
    }

    // ── OptiScaler Nightly Build ──────────────────────────────────────────────

    /// <summary>Returns the pinned nightly build date for a game. Empty string = "Latest" (auto-update).</summary>
    public string GetOsNightlyBuild(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.OsNightlyBuild.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.OsNightlyBuild.TryGetValue(gameName, out var v2) && !string.IsNullOrEmpty(v2)) return v2;
        return ""; // absent = Latest
    }

    /// <summary>
    /// The release a game is pinned to for a Stable / DLSS NR / F5 / fork install (OptiScaler ⚙ › Release),
    /// or null. Shares the per-game pin value with Nightly; an 8-digit nightly date isn't a release pin.
    /// </summary>
    public string? GetOsPinnedRelease(string gameName, string store = "")
    {
        var variant = GetOsVariant(gameName, store);
        if (!OsReleaseService.SupportsPinning(variant)) return null;
        var pin = GetOsNightlyBuild(gameName, store);
        if (string.IsNullOrEmpty(pin) || (pin.Length == 8 && pin.All(char.IsDigit))) return null;
        return pin;
    }

    /// <summary>Sets the pinned nightly build date for a game. Null or empty = Latest (removes pin and auto-update exemption).</summary>
    public void SetOsNightlyBuild(string gameName, string? buildDate, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        ApplyOsPin(_gameNameService.OsNightlyBuild, _gameNameService.UpdateAllExcludedOs, key, gameName, buildDate);
        SaveNameMappings();
        var card = _allCards.ToArray().FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null) card.ExcludeFromUpdateAllOs = _gameNameService.UpdateAllExcludedOs.Contains(key);
    }

    /// <summary>
    /// Pinning exempts the game from OptiScaler auto-updates; removing a pin ends that. With no pin to remove the
    /// exclusion is the user's own choice (Update All in the ⚙) and stays.
    /// </summary>
    internal static void ApplyOsPin(IDictionary<string, string> pins, ISet<string> excluded, string key, string gameName, string? build)
    {
        if (!string.IsNullOrEmpty(build))
        {
            pins[key] = build;
            excluded.Add(key);
            return;
        }
        bool hadPin = pins.Remove(key);
        hadPin |= pins.Remove(gameName);
        if (!hadPin) return;
        excluded.Remove(key);
        excluded.Remove(gameName);
    }

    // ── ReLimiter version pin ─────────────────────────────────────────────────

    /// <summary>The ReLimiter release a game is pinned to (e.g. "v3.3.4"), or null = Latest (auto-update).</summary>
    public string? GetUlPinnedVersion(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.UlPinnedVersion.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        return null;
    }

    /// <summary>Pins a game to a ReLimiter release. Null or empty = Latest. Pinned games are skipped by updates.</summary>
    public void SetUlPinnedVersion(string gameName, string? tag, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(tag)) _gameNameService.UlPinnedVersion.Remove(key);
        else _gameNameService.UlPinnedVersion[key] = tag;
        CrashReporter.Log($"[MainViewModel.SetUlPinnedVersion] '{key}' → {(string.IsNullOrEmpty(tag) ? "Latest" : tag)}");
        SaveNameMappings();
    }

    // ── Custom screenshot folder ──────────────────────────────────────────────

    /// <summary>The folder the user chose for a game's screenshots (Steam, NVIDIA App…), or null = ReShade's folder.</summary>
    public string? GetScreenshotFolder(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.ScreenshotFolderOverrides.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        return null;
    }

    /// <summary>Sets a game's screenshot folder. Null or empty = back to ReShade's folder.</summary>
    public void SetScreenshotFolder(string gameName, string? folder, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(folder)) _gameNameService.ScreenshotFolderOverrides.Remove(key);
        else _gameNameService.ScreenshotFolderOverrides[key] = folder;
        CrashReporter.Log($"[MainViewModel.SetScreenshotFolder] '{key}' → {(string.IsNullOrEmpty(folder) ? "Default" : folder)}");
        SaveNameMappings();
    }

    /// <summary>
    /// Version shown on a card with ReLimiter installed: the game's own addon file version, else the pinned release,
    /// else the global installed version (old builds without a version resource).
    /// </summary>
    private string? UlVersionForCard(string gameName, string? store, bool is32Bit, string? installPath) =>
        ReadUlAddonVersion(FindUlAddon(installPath, is32Bit)) is { } fileVer ? UlV4Rules.DisplayVersion(fileVer)
        : GetUlPinnedVersion(gameName, store ?? "")?.TrimStart('v', 'V') ?? ReadUlInstalledVersion(is32Bit);

    // ── NR Runtime ────────────────────────────────────────────────────────────

    /// <summary>Returns the NR runtime version for a game. Empty string = use newest from manifest.</summary>
    public string GetOsNrRuntime(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.OsNrRuntime.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.OsNrRuntime.TryGetValue(gameName, out var vL) && !string.IsNullOrEmpty(vL)) return vL;
        return ""; // absent = use newest from manifest
    }

    /// <summary>Sets the NR runtime version for a game. Null or empty clears the override (use newest).</summary>
    public void SetOsNrRuntime(string gameName, string? version, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(version))
        {
            _gameNameService.OsNrRuntime.Remove(key);
            _gameNameService.OsNrRuntime.Remove(gameName);
        }
        else
            _gameNameService.OsNrRuntime[key] = version;
        SaveNameMappings();
    }

    // ── Deploy Streamline ─────────────────────────────────────────────────────

    // ── Neural Rendering Method ───────────────────────────────────────────────    /// <summary>Returns the persisted NR method for a game. Null = not set (auto-detect from game state).</summary>
    public string? GetNrMethodOverride(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.NrMethodOverrides.TryGetValue(key, out var v)) return v;
        if (_gameNameService.NrMethodOverrides.TryGetValue(gameName, out var v2)) return v2;
        return null;
    }

    /// <summary>Sets the persisted NR method for a game. Null clears the override.</summary>
    public void SetNrMethodOverride(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(value))
        {
            _gameNameService.NrMethodOverrides.Remove(key);
            _gameNameService.NrMethodOverrides.Remove(gameName);
        }
        else
            _gameNameService.NrMethodOverrides[key] = value;
        SaveNameMappings();
    }

    // ── NR Addon Version ──────────────────────────────────────────────────────

    /// <summary>Returns the persisted NR addon version for a game. Empty string = use latest.</summary>
    public string GetNrAddonVersion(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.NrAddonVersion.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.NrAddonVersion.TryGetValue(gameName, out var vL) && !string.IsNullOrEmpty(vL)) return vL;
        return ""; // absent = use latest
    }

    /// <summary>Sets the persisted NR addon version for a game. Null or empty clears the override (use latest).</summary>
    public void SetNrAddonVersion(string gameName, string? version, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(version))
        {
            _gameNameService.NrAddonVersion.Remove(key);
            _gameNameService.NrAddonVersion.Remove(gameName);
        }
        else
            _gameNameService.NrAddonVersion[key] = version;
        SaveNameMappings();
    }

    /// <summary>Returns the persisted NR DLL version for a game. Empty string = use latest.</summary>
    public string GetNrDllVersion(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.NrDllVersion.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.NrDllVersion.TryGetValue(gameName, out var vL) && !string.IsNullOrEmpty(vL)) return vL;
        return "";
    }

    /// <summary>Sets the persisted NR DLL version for a game. Null or empty clears the override (use latest).</summary>
    public void SetNrDllVersion(string gameName, string? version, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(version))
        {
            _gameNameService.NrDllVersion.Remove(key);
            _gameNameService.NrDllVersion.Remove(gameName);
        }
        else
            _gameNameService.NrDllVersion[key] = version;
        SaveNameMappings();
    }

    /// <summary>NR Nexus private SR choice for this game: empty = bundled with Nexus.</summary>
    public string GetNrNexusSrVersion(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.NrNexusSrVersion.TryGetValue(key, out var version) ? version : "";
    }

    public void SetNrNexusSrVersion(string gameName, string? version, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(version)) _gameNameService.NrNexusSrVersion.Remove(key);
        else _gameNameService.NrNexusSrVersion[key] = version;
        SaveNameMappings();
    }

    /// <summary>Returns the persisted NR pack version (Feeder or Bridge) for a game. Empty string = use latest.</summary>
    public string GetNrPackVersion(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.NrPackVersion.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.NrPackVersion.TryGetValue(gameName, out var vL) && !string.IsNullOrEmpty(vL)) return vL;
        return "";
    }

    /// <summary>Sets the persisted NR pack version (Feeder or Bridge) for a game. Null or empty clears the override (use latest).</summary>
    public void SetNrPackVersion(string gameName, string? version, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(version))
        {
            _gameNameService.NrPackVersion.Remove(key);
            _gameNameService.NrPackVersion.Remove(gameName);
        }
        else
            _gameNameService.NrPackVersion[key] = version;
        CrashReporter.Log($"[MainViewModel.SetNrPackVersion] {gameName}|{store} = '{version ?? "(cleared)"}', dict count={_gameNameService.NrPackVersion.Count}");
        SaveNameMappings();
    }

    // ── Deploy Streamline (original) ──────────────────────────────────────────

    /// <summary>Returns whether Deploy Streamline is enabled for a game.</summary>
    public bool GetOsDeployStreamline(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.OsDeployStreamline.Contains(key)
            || _gameNameService.OsDeployStreamline.Contains(gameName);
    }

    /// <summary>Sets whether Deploy Streamline is enabled for a game.</summary>
    public void SetOsDeployStreamline(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value)
            _gameNameService.OsDeployStreamline.Add(key);
        else
        {
            _gameNameService.OsDeployStreamline.Remove(key);
            _gameNameService.OsDeployStreamline.Remove(gameName);
        }
        SaveNameMappings();
    }

    // ── Keep ReShade.ini Updated ──────────────────────────────────────────────

    /// <summary>Returns true if RHI should automatically re-merge reshade.ini for this game (default).</summary>
    public bool GetKeepRsIniUpdated(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        // Absent = Yes (keep updated). Present = No (locked).
        return !_gameNameService.RsIniLockedGames.Contains(key)
            && !_gameNameService.RsIniLockedGames.Contains(gameName);
    }

    /// <summary>Sets whether RHI should automatically re-merge reshade.ini for this game.</summary>
    public void SetKeepRsIniUpdated(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (!value) // No = locked = add to set
        {
            _gameNameService.RsIniLockedGames.Add(key);
        }
        else // Yes = keep updated = remove from set
        {
            _gameNameService.RsIniLockedGames.Remove(key);
            _gameNameService.RsIniLockedGames.Remove(gameName); // clear any legacy key
        }
        CrashReporter.Log($"[MainViewModel.SetKeepRsIniUpdated] {gameName}|{store} = {(value ? "Yes" : "No")}");
        SaveNameMappings();
    }

    // ── Deploy DLSS Enabler ───────────────────────────────────────────────────

    /// <summary>Returns whether Deploy DLSS Enabler is enabled for a game.</summary>
    public bool GetOsDeployDlssEnabler(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.OsDeployDlssEnabler.Contains(key)
            || _gameNameService.OsDeployDlssEnabler.Contains(gameName);
    }

    /// <summary>Sets whether Deploy DLSS Enabler is enabled for a game.</summary>
    public void SetOsDeployDlssEnabler(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value)
            _gameNameService.OsDeployDlssEnabler.Add(key);
        else
        {
            _gameNameService.OsDeployDlssEnabler.Remove(key);
            _gameNameService.OsDeployDlssEnabler.Remove(gameName);
        }
        SaveNameMappings();
    }

    // ── dgVoodoo2 Standalone ─────────────────────────────────────────────────

    /// <summary>Returns whether dgVoodoo2 has been standalone-installed for this game via the Extras panel.</summary>
    public bool GetDgVoodooStandalone(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.DgVoodooStandaloneGames.Contains(key)
            || _gameNameService.DgVoodooStandaloneGames.Contains(gameName);
    }

    /// <summary>Sets whether dgVoodoo2 has been standalone-installed for this game.</summary>
    public void SetDgVoodooStandalone(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value)
            _gameNameService.DgVoodooStandaloneGames.Add(key);
        else
        {
            _gameNameService.DgVoodooStandaloneGames.Remove(key);
            _gameNameService.DgVoodooStandaloneGames.Remove(gameName);
        }
        SaveNameMappings();
    }

    /// <summary>Returns the per-game dgVoodoo2 version override, or null if using the latest.</summary>
    public string? GetDgVoodooVersion(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.DgVoodooVersionOverride.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.DgVoodooVersionOverride.TryGetValue(gameName, out var v2) && !string.IsNullOrEmpty(v2)) return v2;
        return null;
    }

    /// <summary>Sets the per-game dgVoodoo2 version override. Null or empty clears it (use latest).</summary>
    public void SetDgVoodooVersion(string gameName, string? version, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(version))
        {
            _gameNameService.DgVoodooVersionOverride.Remove(key);
            _gameNameService.DgVoodooVersionOverride.Remove(gameName);
        }
        else
            _gameNameService.DgVoodooVersionOverride[key] = version;
        SaveNameMappings();
    }

    // ── Dilated Motion Vectors ────────────────────────────────────────────────

    /// <summary>Returns whether Dilated Motion Vectors is set to Off for a game.</summary>
    public bool GetOsDilatedMotionVectorsOff(string gameName, string store = "")    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.OsDilatedMotionVectorsOff.Contains(key)
            || _gameNameService.OsDilatedMotionVectorsOff.Contains(gameName);
    }

    /// <summary>Sets whether Dilated Motion Vectors is Off for a game.</summary>
    public void SetOsDilatedMotionVectorsOff(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value)
            _gameNameService.OsDilatedMotionVectorsOff.Add(key);
        else
        {
            _gameNameService.OsDilatedMotionVectorsOff.Remove(key);
            _gameNameService.OsDilatedMotionVectorsOff.Remove(gameName);
        }
        SaveNameMappings();
    }

    // ── FSR Crash Fix ─────────────────────────────────────────────────────────

    public string GetOsFsrCrashFix(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.OsFsrCrashFix.TryGetValue(key, out var v)) return v;
        if (_gameNameService.OsFsrCrashFix.TryGetValue(gameName, out var v2)) return v2;
        return "None";
    }

    public void SetOsFsrCrashFix(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value == null || value == "None")
        {
            _gameNameService.OsFsrCrashFix.Remove(key);
            _gameNameService.OsFsrCrashFix.Remove(gameName);
        }
        else
            _gameNameService.OsFsrCrashFix[key] = value;
        SaveNameMappings();
    }

    // ── OptiScaler.ini edits (cog › All Settings) ─────────────────────────────

    /// <summary>A copy of the game's saved OptiScaler.ini edits ("Section|Key" → value).</summary>
    public Dictionary<string, string> GetOsIniEdits(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.OsIniEdits.TryGetValue(key, out var v)
            ? new Dictionary<string, string>(v, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Replaces the game's saved OptiScaler.ini edits. Null or empty clears them.</summary>
    public void SetOsIniEdits(string gameName, IDictionary<string, string>? edits, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (edits == null || edits.Count == 0) _gameNameService.OsIniEdits.Remove(key);
        else _gameNameService.OsIniEdits[key] = new Dictionary<string, string>(edits, StringComparer.OrdinalIgnoreCase);
        SaveNameMappings();
    }

    /// <summary>The saved OptiScaler.ini (OsIniLibrary name) this game uses, or null for RHI's template.</summary>
    public string? GetOsIniProfile(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.OsIniProfile.TryGetValue(key, out var v) ? v : null;
    }

    public void SetOsIniProfile(string gameName, string? name, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(name)) _gameNameService.OsIniProfile.Remove(key);
        else _gameNameService.OsIniProfile[key] = name;
        SaveNameMappings();
    }

    // ── FG Input ──────────────────────────────────────────────────────────────

    public string GetOsFgInput(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.OsFgInput.TryGetValue(key, out var v)) return v;
        if (_gameNameService.OsFgInput.TryGetValue(gameName, out var v2)) return v2;
        return "auto";
    }

    public void SetOsFgInput(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(value) || value == "auto") { _gameNameService.OsFgInput.Remove(key); _gameNameService.OsFgInput.Remove(gameName); }
        else _gameNameService.OsFgInput[key] = value;
        SaveNameMappings();
    }

    // ── FG Output ─────────────────────────────────────────────────────────────

    public string GetOsFgOutput(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.OsFgOutput.TryGetValue(key, out var v)) return v;
        if (_gameNameService.OsFgOutput.TryGetValue(gameName, out var v2)) return v2;
        return "auto";
    }

    public void SetOsFgOutput(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(value) || value == "auto") { _gameNameService.OsFgOutput.Remove(key); _gameNameService.OsFgOutput.Remove(gameName); }
        else _gameNameService.OsFgOutput[key] = value;
        SaveNameMappings();
    }

    // ── FG Nvngx Replacement ──────────────────────────────────────────────────

    public string GetOsFgNvngxReplacement(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.OsFgNvngxReplacement.TryGetValue(key, out var v)) return v;
        if (_gameNameService.OsFgNvngxReplacement.TryGetValue(gameName, out var v2)) return v2;
        return "None";
    }

    public void SetOsFgNvngxReplacement(string gameName, string? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(value) || value == "None") { _gameNameService.OsFgNvngxReplacement.Remove(key); _gameNameService.OsFgNvngxReplacement.Remove(gameName); }
        else _gameNameService.OsFgNvngxReplacement[key] = value;
        SaveNameMappings();
    }

    // ── FSR-FG Swapchain ──────────────────────────────────────────────────────

    public bool GetOsFsrFgSwapchain(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.OsFsrFgSwapchain.Contains(key)
            || _gameNameService.OsFsrFgSwapchain.Contains(gameName);
    }

    public void SetOsFsrFgSwapchain(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value) _gameNameService.OsFsrFgSwapchain.Add(key);
        else { _gameNameService.OsFsrFgSwapchain.Remove(key); _gameNameService.OsFsrFgSwapchain.Remove(gameName); }
        SaveNameMappings();
    }

    // ── Upscaler Plugin ───────────────────────────────────────────────────────

    public bool GetOsUpscalerPlugin(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.OsUpscalerPlugin.Contains(key)
            || _gameNameService.OsUpscalerPlugin.Contains(gameName);
    }

    public void SetOsUpscalerPlugin(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value) _gameNameService.OsUpscalerPlugin.Add(key);
        else { _gameNameService.OsUpscalerPlugin.Remove(key); _gameNameService.OsUpscalerPlugin.Remove(gameName); }
        SaveNameMappings();
    }

    // ── Streamline Version ────────────────────────────────────────────────────

    public string GetOsStreamlineVersion(string gameName, string store)
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.OsStreamlineVersion.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.OsStreamlineVersion.TryGetValue(gameName, out var vLegacy) && !string.IsNullOrEmpty(vLegacy)) return vLegacy;
        return "";
    }

    public void SetOsStreamlineVersion(string gameName, string? version, string store)
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(version))
            _gameNameService.OsStreamlineVersion.Remove(key);
        else
            _gameNameService.OsStreamlineVersion[key] = version;
        SaveNameMappings();
    }

    // ── Ultimate ASI Loader ───────────────────────────────────────────────────

    public string? GetUalInstalledAs(string gameName, string store)
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.UalInstalledAs.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.UalInstalledAs.TryGetValue(gameName, out var vLegacy) && !string.IsNullOrEmpty(vLegacy)) return vLegacy;
        return null;
    }

    public void SetUalInstalledAs(string gameName, string? dllName, string store)
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(dllName))
        {
            _gameNameService.UalInstalledAs.Remove(key);
            _gameNameService.UalInstalledAs.Remove(gameName);
        }
        else
            _gameNameService.UalInstalledAs[key] = dllName;
        SaveNameMappings();
    }

    // ── Standalone DLSS Enabler ───────────────────────────────────────────────

    public string? GetDeInstalledAs(string gameName, string store)
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.DeInstalledAs.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.DeInstalledAs.TryGetValue(gameName, out var vLegacy) && !string.IsNullOrEmpty(vLegacy)) return vLegacy;
        return null;
    }

    public void SetDeInstalledAs(string gameName, string? dllName, string store)
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (string.IsNullOrEmpty(dllName))
        {
            _gameNameService.DeInstalledAs.Remove(key);
            _gameNameService.DeInstalledAs.Remove(gameName);
        }
        else
            _gameNameService.DeInstalledAs[key] = dllName;
        SaveNameMappings();
    }

    // ── ShortFuse Auto-Config ─────────────────────────────────────────────────

    /// <summary>Returns true when ShortFuse auto-config is enabled for this game (default: disabled when absent).</summary>
    public bool GetSfAutoConfigEnabled(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        // Absent = disabled by default. Use SfAutoConfigEnabled (opt-in set) instead.
        return _gameNameService.SfAutoConfigEnabled.Contains(key)
            || _gameNameService.SfAutoConfigEnabled.Contains(gameName);
    }

    public void SetSfAutoConfigEnabled(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value) // enabled → add to opt-in set
            _gameNameService.SfAutoConfigEnabled.Add(key);
        else // disabled → remove from opt-in set
        {
            _gameNameService.SfAutoConfigEnabled.Remove(key);
            _gameNameService.SfAutoConfigEnabled.Remove(gameName);
        }
        SaveNameMappings();
    }

    public bool GetNrCostScalerEnabled(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.DlssNrCostScalerEnabled.Contains(key)
            || _gameNameService.DlssNrCostScalerEnabled.Contains(gameName);
    }

    public void SetNrCostScalerEnabled(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value) _gameNameService.DlssNrCostScalerEnabled.Add(key);
        else
        {
            _gameNameService.DlssNrCostScalerEnabled.Remove(key);
            _gameNameService.DlssNrCostScalerEnabled.Remove(gameName);
        }
        SaveNameMappings();
    }

    // ── GITC Uplift: iMMERSE Launchpad motion ─────────────────────────────────

    /// <summary>
    /// Whether GITC Uplift gets iMMERSE Launchpad (motion vectors from ReShade) in this game: the
    /// user's choice, else on in games without DLSS (no motion vectors of their own).
    /// </summary>
    public bool GetUpliftLaunchpad(string gameName, bool hasDlss, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.UpliftLaunchpad.TryGetValue(key, out var v)) return v;
        if (_gameNameService.UpliftLaunchpad.TryGetValue(gameName, out var v2)) return v2;
        return !hasDlss;
    }

    public void SetUpliftLaunchpad(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        _gameNameService.UpliftLaunchpad.Remove(gameName);
        _gameNameService.UpliftLaunchpad[key] = value;
        SaveNameMappings();
    }

    // ── VRAM Evict add-on (Game Suspend) per-game opt-in / opt-out ────────────

    /// <summary>Returns the per-game override (true = On, false = Off, null = Global).</summary>
    public bool? GetVramEvictAddonOverride(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.VramEvictAddonOverrides.TryGetValue(key, out var v)) return v;
        if (_gameNameService.VramEvictAddonOverrides.TryGetValue(gameName, out var v2)) return v2;
        return null;
    }

    /// <summary>Effective VRAM Evict add-on state for a game: per-game override if set, else global setting.</summary>
    public bool ResolveVramEvictAddon(string gameName, string store = "")
        => GetVramEvictAddonOverride(gameName, store) ?? Settings.QuickSwitchVramAddon;

    /// <summary>Sets the per-game override (null = back to Global) and persists settings.</summary>
    public void SetVramEvictAddonOverride(string gameName, bool? value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        _gameNameService.VramEvictAddonOverrides.Remove(gameName);
        if (value.HasValue)
            _gameNameService.VramEvictAddonOverrides[key] = value.Value;
        else
            _gameNameService.VramEvictAddonOverrides.Remove(key);
        SaveNameMappings();
    }

    /// <summary>
    /// Synchronises <c>RHI.QuickSwitch.addon64</c> / <c>.addon32</c> across all ReShade games
    /// (cleaning up legacy or wrong-arch copies and keeping binaries up to date on startup / refresh).
    /// </summary>
    internal void SyncQuickSwitchAddonsForAllCards()
    {
        var rsCards = _allCards
            .Where(c => !c.IsHidden && !string.IsNullOrWhiteSpace(c.InstallPath)
                        && (c.RequiresVulkanInstall
                            ? VulkanFootprintService.Exists(c.InstallPath)
                            : c.RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable))
            .ToList();

        var toEnable = rsCards
            .Where(c => !c.UseNormalReShade && ResolveVramEvictAddon(c.GameName, c.Source ?? ""))
            .Select(c => (c.InstallPath, c.Is32Bit, c.RequiresVulkanInstall))
            .ToList();
        var toDisable = rsCards
            .Where(c => c.UseNormalReShade || !ResolveVramEvictAddon(c.GameName, c.Source ?? ""))
            .Select(c => (c.InstallPath, c.Is32Bit, c.RequiresVulkanInstall))
            .ToList();

        VramEvictClient.SyncAddonToTargets(toEnable, enable: true);
        VramEvictClient.SyncAddonToTargets(toDisable, enable: false);
    }

    // ── ShortFuse ZZZ Mode (load order rename) ────────────────────────────────

    /// <summary>Returns true when the ShortFuse addon should be deployed as zzz_renodx-dlss.addon64.</summary>
    public bool GetSfZzzMode(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.SfZzzMode.Contains(key)
            || _gameNameService.SfZzzMode.Contains(gameName);
    }

    /// <summary>Sets whether the ShortFuse addon should be deployed as zzz_renodx-dlss.addon64.</summary>
    public void SetSfZzzMode(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value) _gameNameService.SfZzzMode.Add(key);
        else
        {
            _gameNameService.SfZzzMode.Remove(key);
            _gameNameService.SfZzzMode.Remove(gameName);
        }
        SaveNameMappings();
    }

    // ── DLSS5 Tool Foveated build ─────────────────────────────────────────────

    /// <summary>True when the DLSS5 Tool methods should use the Foveated build (maximedgoulet/FoveatedDLSS5).</summary>
    public bool GetNrFoveated(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.NrFoveated.Contains(key)
            || _gameNameService.NrFoveated.Contains(gameName);
    }

    /// <summary>Sets whether the DLSS5 Tool methods use the Foveated build.</summary>
    public void SetNrFoveated(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value) _gameNameService.NrFoveated.Add(key);
        else
        {
            _gameNameService.NrFoveated.Remove(key);
            _gameNameService.NrFoveated.Remove(gameName);
        }
        SaveNameMappings();
    }

    // ── RHI overlay per game ──────────────────────────────────────────────────

    /// <summary>True when the RHI overlay is switched off for this game (Spotlight's Game settings panel).</summary>
    public bool IsOverlayDisabled(string gameName, string store = "") =>
        _overlayDisabledGames.Contains(GameKey.From(gameName, store).ToKey());

    /// <summary>True when any game has the RHI overlay switched off.</summary>
    public bool AnyOverlayDisabled => _overlayDisabledGames.Count > 0;

    /// <summary>Switches the RHI overlay off (or back on) for this game.</summary>
    public void SetOverlayDisabled(string gameName, bool disabled, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        bool changed = disabled ? _overlayDisabledGames.Add(key) : _overlayDisabledGames.Remove(key);
        if (!changed) return;
        CrashReporter.Log($"[MainViewModel.SetOverlayDisabled] RHI overlay {(disabled ? "off" : "on")} for '{key}'");
        SaveNameMappings();
    }

    // ── RTX 40 MFG Unlock ─────────────────────────────────────────────────────

    public bool GetRtx40MfgInstalled(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.Rtx40MfgInstalledAs.ContainsKey(key)
            || _gameNameService.Rtx40MfgInstalledAs.ContainsKey(gameName);
    }

    public string? GetRtx40MfgInstalledAs(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.Rtx40MfgInstalledAs.TryGetValue(key, out var v)) return v;
        if (_gameNameService.Rtx40MfgInstalledAs.TryGetValue(gameName, out var v2)) return v2;
        return null;
    }

    /// <summary>(InstallPath, InstalledAs) for every game card with RTX 40 MFG installed.</summary>
    /// <summary>MFG Ada Unlock: give games with the mod Intel's XeSS files, take RHI's copies back where it was removed.</summary>
    private void ReconcileMfgAdaXessFiles()
    {
        var games = _allCards.ToList()
            .Where(c => !c.IsHidden && !string.IsNullOrEmpty(c.InstallPath)) // hidden games are left alone
            // Before taking files back, check the disk too, in case the card's flag is out of date
            .Select(c => (c.InstallPath!, c.MfgAdaInstalled
                || (Rtx40MfgService.HasAdaXessMarker(c.InstallPath!) && MfgAdaAddonPresent(c.InstallPath!))))
            .ToList();
        _rtx40MfgService.ReconcileAdaXessFiles(games);
    }

    /// <summary>
    /// RTX Encore catch-up for games that already have it: Intel's XeSS SDK files are set up (or brought up to
    /// what RHI now does: libxess.dll, the licence, the game's own copies replaced in place) and refreshed when a
    /// game update put old copies back; RHI-deployed NR DLLs older than 310.9.16 are moved to it, and moved beside
    /// the mod for .asi installs. The NVIDIA files for games without DLSS (RtxEncoreService.NoDlssRuntimes) are
    /// installed or removed to match the game. Hidden games are left alone.
    /// </summary>
    private void ReconcileRtxEncoreFiles()
    {
        var svc = App.Services.GetRequiredService<RtxEncoreService>();
        var games = new List<(string InstallPath, string InstalledAs, string ModDir, bool NrDeployed, bool Is32Bit, bool OsInstalled, bool KeepGameIntel)>();
        foreach (var c in _allCards.ToList())
        {
            if (c.IsHidden || string.IsNullOrEmpty(c.InstallPath)) continue;
            var installedAs = GetRtxEncoreInstalledAs(c.GameName, c.Source ?? "");
            if (string.IsNullOrEmpty(installedAs) || !svc.IsInstalledIn(c.InstallPath, installedAs)) continue;
            games.Add((c.InstallPath, installedAs, svc.ModDir(c.InstallPath, installedAs), GetRtxEncoreNrDllDeployed(c.GameName, c.Source ?? ""), c.Is32Bit, c.IsOsInstalled,
                GetRtxEncoreKeepGameIntel(c.GameName, c.Source ?? "")));
        }
        if (games.Count == 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var needXess = games.Where(g => Rtx40MfgService.NeedsEncoreIntelFiles(g.InstallPath, g.ModDir, g.KeepGameIntel)).ToList();
                if (needXess.Count > 0 && await _rtx40MfgService.EnsureEncoreIntelStagingAsync().ConfigureAwait(false))
                {
                    foreach (var g in needXess)
                        if (_rtx40MfgService.DeployEncoreIntelFiles(g.InstallPath, g.ModDir, g.KeepGameIntel))
                            _crashReporter.Log($"[MainViewModel.ReconcileRtxEncoreFiles] Set up Intel XeSS files for RTX Encore in '{g.InstallPath}'");
                }

                var nrGames = games.Where(g => g.NrDeployed).ToList();
                if (nrGames.Count > 0 && await svc.EnsureNrDllCachedAsync(_dlssStreamlineService).ConfigureAwait(false) != null)
                    foreach (var g in nrGames)
                    {
                        svc.MoveNrDllBesideMod(g.InstallPath, g.InstalledAs);
                        svc.UpgradeNrDllIfOlder(g.InstallPath, g.InstalledAs);
                    }

                // NVIDIA files for games without DLSS: installed where the game has none of its own (existing installs,
                // or OptiScaler / HSF removed since), removed where it now has its own or OptiScaler / HSF came in
                foreach (var g in games)
                {
                    try
                    {
                        await svc.ReconcileNoDlssRuntimesAsync(g.InstallPath, g.Is32Bit, g.OsInstalled, _dlssStreamlineService).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
                    {
                        _crashReporter.Log($"[MainViewModel.ReconcileRtxEncoreFiles] NVIDIA files for '{g.InstallPath}' — {ex.Message}");
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
            {
                _crashReporter.Log($"[MainViewModel.ReconcileRtxEncoreFiles] Failed — {ex.Message}");
            }
        });
    }

    private static bool MfgAdaAddonPresent(string installPath) =>
        MfgUnlockService.IsAnyInstalledIn(installPath);

    private List<(string InstallPath, string InstalledAs)> GetRtx40MfgInstalls()
    {
        var installs = new List<(string, string)>();
        foreach (var c in _allCards.ToList())
        {
            if (string.IsNullOrEmpty(c.InstallPath)) continue;
            if (c.IsHidden) continue; // hidden games are left alone
            var installedAs = GetRtx40MfgInstalledAs(c.GameName, c.Source ?? "");
            if (!string.IsNullOrEmpty(installedAs)) installs.Add((c.InstallPath, installedAs));
        }
        return installs;
    }

    public void SetRtx40MfgInstalledAs(string gameName, string? dllName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (!string.IsNullOrEmpty(dllName))
            _gameNameService.Rtx40MfgInstalledAs[key] = dllName;
        else
        {
            _gameNameService.Rtx40MfgInstalledAs.Remove(key);
            _gameNameService.Rtx40MfgInstalledAs.Remove(gameName);
        }
        SaveNameMappings();
    }

    // ── 20/30 FG Unlock ───────────────────────────────────────────────────────

    public bool GetDlssg2030Installed(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.Dlssg2030InstalledAs.ContainsKey(key)
            || _gameNameService.Dlssg2030InstalledAs.ContainsKey(gameName);
    }

    public string? GetDlssg2030InstalledAs(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.Dlssg2030InstalledAs.TryGetValue(key, out var v)) return v;
        if (_gameNameService.Dlssg2030InstalledAs.TryGetValue(gameName, out var v2)) return v2;
        return null;
    }

    public void SetDlssg2030InstalledAs(string gameName, string? dllName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (!string.IsNullOrEmpty(dllName))
            _gameNameService.Dlssg2030InstalledAs[key] = dllName;
        else
        {
            _gameNameService.Dlssg2030InstalledAs.Remove(key);
            _gameNameService.Dlssg2030InstalledAs.Remove(gameName);
        }
        SaveNameMappings();
    }

    /// <summary>
    /// Brings every game with 20/30 FG Unlock up to the staged package. Compares files rather
    /// than relying on "an update was just downloaded", so installs from before the 0.4.0
    /// package layout and games that were running during an update are fixed too.
    /// Safe to call from a background thread.
    /// </summary>
    internal void UpdateDlssg2030Installs()
    {
        if (!_dlssg2030Service.IsStagingReady) return;
        foreach (var c in _allCards.ToList())
        {
            if (string.IsNullOrEmpty(c.InstallPath)) continue;
            if (c.IsHidden) continue; // hidden games are left alone
            var installedAs = GetDlssg2030InstalledAs(c.GameName, c.Source ?? "");
            if (string.IsNullOrEmpty(installedAs) || !_dlssg2030Service.IsInstalledIn(c.InstallPath, installedAs)) continue;
            if (!_dlssg2030Service.NeedsUpdate(c.InstallPath, installedAs)) continue;

            var nowAs = _dlssg2030Service.Update(c.InstallPath, installedAs, c.GameName);
            if (nowAs != null && !nowAs.Equals(installedAs, StringComparison.OrdinalIgnoreCase))
            {
                var game = c.GameName; var store = c.Source ?? "";
                DispatcherQueue?.TryEnqueue(() => SetDlssg2030InstalledAs(game, nowAs, store));
            }
        }
    }

    // ── RTX Encore ────────────────────────────────────────────────────────────

    public string? GetRtxEncoreInstalledAs(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.RtxEncoreInstalledAs.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        if (_gameNameService.RtxEncoreInstalledAs.TryGetValue(gameName, out var v2) && !string.IsNullOrEmpty(v2)) return v2;
        return null;
    }

    public void SetRtxEncoreInstalledAs(string gameName, string? dllName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (!string.IsNullOrEmpty(dllName))
            _gameNameService.RtxEncoreInstalledAs[key] = dllName;
        else
        {
            _gameNameService.RtxEncoreInstalledAs.Remove(key);
            _gameNameService.RtxEncoreInstalledAs.Remove(gameName);
        }
        SaveNameMappings();
    }

    public bool GetRtxEncoreNrDllDeployed(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        return _gameNameService.RtxEncoreNrDllDeployed.Contains(key)
            || _gameNameService.RtxEncoreNrDllDeployed.Contains(gameName);
    }

    public void SetRtxEncoreNrDllDeployed(string gameName, bool value, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (value)
            _gameNameService.RtxEncoreNrDllDeployed.Add(key);
        else
        {
            _gameNameService.RtxEncoreNrDllDeployed.Remove(key);
            _gameNameService.RtxEncoreNrDllDeployed.Remove(gameName);
        }
        SaveNameMappings();
    }

    /// <summary>
    /// Post-ShortFuse-install auto-config: renames ReShade → Reshade64.asi,
    /// installs UAL (winmm → version → dinput8 priority), writes [INSTALL] keys to reshade.ini.
    /// Respects GetSfAutoConfigEnabled and GetKeepRsIniUpdated per-game settings.
    /// </summary>
    public async Task ApplySfAutoConfigAsync(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;
        var installPath = card.InstallPath;
        var gameName    = card.GameName;
        var store       = card.Source ?? "";

        // ── Step 1: Rename ReShade DLL to Reshade64.asi ───────────────────────
        const string asiName = "Reshade64.asi";
        var rsRecord = card.RsRecord;
        if (rsRecord != null && !string.IsNullOrEmpty(rsRecord.InstalledAs)
            && !rsRecord.InstalledAs.Equals(asiName, StringComparison.OrdinalIgnoreCase))
        {
            var currentPath = System.IO.Path.Combine(installPath, rsRecord.InstalledAs);
            var asiPath     = System.IO.Path.Combine(installPath, asiName);
            try
            {
                if (System.IO.File.Exists(currentPath))
                {
                    if (System.IO.File.Exists(asiPath)) System.IO.File.Delete(asiPath);
                    System.IO.File.Move(currentPath, asiPath);
                    rsRecord.InstalledAs = asiName;
                    if (card.RsRecord != null) card.RsRecord.InstalledAs = asiName;
                    _auxInstaller.SaveAuxRecord(rsRecord);
                    _crashReporter.Log($"[SfAutoConfig] Renamed ReShade to '{asiName}' for '{gameName}'");
                }
            }
            catch (Exception ex) { _crashReporter.Log($"[SfAutoConfig] ReShade rename failed — {ex.Message}"); }
        }

        // ── Step 2: Auto-install ASI Loader (winmm → version → dinput8) ───────
        var ualSvc = App.Services.GetRequiredService<UltimateAsiLoaderService>();
        bool ualAlreadyInstalled = !string.IsNullOrEmpty(GetUalInstalledAs(gameName, store));

        if (!ualAlreadyInstalled)
        {
            string[] preferenceOrder = { "winmm.dll", "version.dll", "dinput8.dll" };
            string? chosenName = null;
            foreach (var candidate in preferenceOrder)
            {
                var candidatePath = System.IO.Path.Combine(installPath, candidate);
                // A name another RHI component holds (RE Framework's dinput8.dll, ...) is never used;
                // ASI Loader would refuse it anyway
                if (UltimateAsiLoaderService.FixedRhiDllOwner(card, candidate) != null) continue;
                if (ReservedDllNames.IsReserved(card.GameName, candidate)) continue; // CET / RED4ext in Cyberpunk 2077
                bool takenByOther = System.IO.File.Exists(candidatePath);
                if (!takenByOther) { chosenName = candidate; break; }
            }

            if (chosenName != null)
            {
                try
                {
                    var (success, hookedOriginal) = await ualSvc.InstallAsync(card, chosenName).ConfigureAwait(false);
                    if (success)
                    {
                        SetUalInstalledAs(gameName, chosenName, store);
                        // RevertSfAutoConfig only removes an ASI Loader installed here, never the user's own
                        var ualRecord = _auxInstaller.FindRecord(gameName, installPath, UltimateAsiLoaderService.AddonType);
                        if (ualRecord != null)
                        {
                            ualRecord.AutoInstalled = true;
                            _auxInstaller.SaveAuxRecord(ualRecord);
                        }
                        if (hookedOriginal != null) OnUalChainedFile(card, chosenName, hookedOriginal);
                        _crashReporter.Log($"[SfAutoConfig] Installed UAL as '{chosenName}' for '{gameName}'" +
                            (hookedOriginal != null ? $" (chained '{hookedOriginal}')" : ""));
                    }
                }
                catch (Exception ex) { _crashReporter.Log($"[SfAutoConfig] UAL install failed — {ex.Message}"); }
            }
            else
                _crashReporter.Log($"[SfAutoConfig] No suitable UAL name available for '{gameName}'");
        }
        else
            _crashReporter.Log($"[SfAutoConfig] UAL already installed for '{gameName}' — skipping");

        // ── Step 3: Write [INSTALL] HookStreamline=1 + HookDirectX=1 ─────────
        if (GetKeepRsIniUpdated(gameName, store))
        {
            var iniPath = System.IO.Path.Combine(installPath, "reshade.ini");
            if (System.IO.File.Exists(iniPath))
            {
                try
                {
                    var ini = AuxInstallService.ParseIni(System.IO.File.ReadAllLines(iniPath));
                    if (!ini.ContainsKey("INSTALL"))
                        ini["INSTALL"] = new AuxInstallService.OrderedDict();
                    ini["INSTALL"]["HookStreamline"] = "1";
                    ini["INSTALL"]["HookDirectX"]    = "1";
                    AuxInstallService.WriteIni(iniPath, ini);
                    _crashReporter.Log($"[SfAutoConfig] Wrote [INSTALL] keys to reshade.ini for '{gameName}'");
                }
                catch (Exception ex) { _crashReporter.Log($"[SfAutoConfig] reshade.ini write failed — {ex.Message}"); }
            }
        }
    }

    /// <summary>
    /// True when ReShade can go back to <paramref name="destPath"/>: the name is free or holds an older ReShade copy.
    /// Anything else there is another component's or the game's file.
    /// </summary>
    internal static bool IsReShadeRevertTargetUsable(string destPath)
        => !System.IO.File.Exists(destPath) || AuxInstallService.IsReShadeFileStrict(destPath);

    /// <summary>
    /// True when ReShade that can't go back to its DLL name is switched to "Load ReShade as ASI": ASI Loader is there to
    /// load it. The ShortFuse setup's Reshade64.asi is that setting's name in 64-bit games only.
    /// </summary>
    internal static bool KeepReShadeAsAsi(string? asiLoaderName, bool is32Bit)
        => !is32Bit && !string.IsNullOrEmpty(asiLoaderName);

    /// <summary>
    /// Reverts the ShortFuse auto-config applied during install:
    /// renames Reshade64.asi back to the DLL name a normal install uses, and
    /// uninstalls ASI Loader if the auto-config installed it. ReShade stays an .asi (and ASI Loader with it) when
    /// "Load ReShade as ASI" is on or another component uses the DLL name.
    /// Called from the Neural Rendering Remove button for the ShortFuse method.
    /// </summary>
    public void RevertSfAutoConfig(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;
        var installPath = card.InstallPath;
        var gameName    = card.GameName;
        var store       = card.Source ?? "";

        // ── Revert ReShade rename ─────────────────────────────────────────────
        const string asiName = "Reshade64.asi";
        var rsRecord = card.RsRecord;
        bool reShadeIsAsi = rsRecord != null
            && rsRecord.InstalledAs.Equals(asiName, StringComparison.OrdinalIgnoreCase);
        if (reShadeIsAsi && !GetRsAsiMode(gameName, store) && !AuxInstallService.HasBridgeReShade(installPath)
            && ResolveRsDllNameForAsiOff(card) is { } nativeName)
        {
            // ReShade64.dll beside OptiScaler or Display Commander, as an install would pick
            var defaultName = _auxInstaller.ResolveReShadeDestName(gameName, installPath,
                nativeName, card.Is32Bit, store);
            var asiPath     = System.IO.Path.Combine(installPath, asiName);
            var defaultPath = System.IO.Path.Combine(installPath, defaultName);
            try
            {
                var owner = OtherReShadeDllOwner(gameName, installPath, defaultName);
                if (!System.IO.File.Exists(asiPath)) reShadeIsAsi = false; // nothing left to load
                else if (owner != null || !IsReShadeRevertTargetUsable(defaultPath))
                {
                    _crashReporter.Log($"[SfAutoConfig.Revert] '{defaultName}' is used by {owner ?? "another file"} — ReShade stays '{asiName}' for '{gameName}'");
                    // Without this, the next start or update would give it a DLL name nothing loads (ReconcileDefaultNaming)
                    if (KeepReShadeAsAsi(GetUalInstalledAs(gameName, store), card.Is32Bit))
                    {
                        _gameNameService.RsAsiGames.Add(GameKey.From(gameName, store).ToKey());
                        SaveNameMappings();
                        _crashReporter.Log($"[SfAutoConfig.Revert] Turned on Load ReShade as ASI for '{gameName}'");
                    }
                }
                else
                {
                    if (System.IO.File.Exists(defaultPath)) System.IO.File.Delete(defaultPath); // an older ReShade copy
                    System.IO.File.Move(asiPath, defaultPath);
                    reShadeIsAsi = false;
                    rsRecord!.InstalledAs = defaultName;
                    if (card.RsRecord != null) card.RsRecord.InstalledAs = defaultName;
                    _auxInstaller.SaveAuxRecord(rsRecord);
                    _crashReporter.Log($"[SfAutoConfig.Revert] Renamed '{asiName}' → '{defaultName}' for '{gameName}'");
                }
            }
            catch (Exception ex) { _crashReporter.Log($"[SfAutoConfig.Revert] ReShade rename failed — {ex.Message}"); }
        }

        // ── Remove UAL if the auto-config installed it ────────────────────────
        var ualInstalled = GetUalInstalledAs(gameName, store);
        var ualInstallRecord = _auxInstaller.FindRecord(gameName, installPath, UltimateAsiLoaderService.AddonType);
        if (!string.IsNullOrEmpty(ualInstalled) && (reShadeIsAsi || ualInstallRecord?.AutoInstalled != true))
            _crashReporter.Log($"[SfAutoConfig.Revert] Kept UAL ('{ualInstalled}') for '{gameName}' — {(reShadeIsAsi ? "ReShade still loads through it" : "not installed by the auto-config")}");
        else if (!string.IsNullOrEmpty(ualInstalled))
        {
            var ualSvc = App.Services.GetRequiredService<UltimateAsiLoaderService>();
            if (ualSvc.Uninstall(card))
            {
                SetUalInstalledAs(gameName, null, store);
                OnUalReleasedName(card, ualInstalled);
                _crashReporter.Log($"[SfAutoConfig.Revert] Removed UAL ('{ualInstalled}') for '{gameName}'");
            }
        }

        // ── Remove [INSTALL] keys from reshade.ini ────────────────────────────
        var iniPath = System.IO.Path.Combine(installPath, "reshade.ini");
        if (System.IO.File.Exists(iniPath))
        {
            try
            {
                var ini = AuxInstallService.ParseIni(System.IO.File.ReadAllLines(iniPath));
                if (ini.TryGetValue("INSTALL", out var installSection))
                {
                    installSection.Remove("HookStreamline");
                    installSection.Remove("HookDirectX");
                    // Remove the section entirely if now empty
                    if (installSection.Count == 0)
                        ini.Remove("INSTALL");
                    AuxInstallService.WriteIni(iniPath, ini);
                    _crashReporter.Log($"[SfAutoConfig.Revert] Removed [INSTALL] keys from reshade.ini for '{gameName}'");
                }
            }
            catch (Exception ex) { _crashReporter.Log($"[SfAutoConfig.Revert] reshade.ini cleanup failed — {ex.Message}"); }
        }
    }

    /// <summary>Per-game DLL naming overrides — delegated to DllOverrideService.</summary>
    private Dictionary<string, DllOverrideConfig> _dllOverrides => _dllOverrideService.GetAllOverrides();

    /// <summary>
    /// Tracks games whose DLL override was injected from the remote manifest rather than set by the user.
    /// These entries are shown in the UI like user overrides but are NOT persisted to settings.json —
    /// they are re-applied from the manifest on every launch/refresh.
    /// </summary>
    private HashSet<string> _manifestDllOverrideGames => _dllOverrideService.ManifestDllOverrideGames;

    /// <summary>
    /// Games where the user has explicitly disabled a manifest-driven DLL override.
    /// These are persisted to settings.json so the opt-out survives refreshes.
    /// </summary>
    private HashSet<string> _manifestDllOverrideOptOuts => _dllOverrideService.ManifestDllOverrideOptOuts;

    // ── Folder Override ──────────────────────────────────────────────────────────

    /// <summary>Per-game install folder overrides. Key = game name, Value = "overridePath|originalPath".</summary>
    private Dictionary<string, string> _folderOverrides => _gameNameService.FolderOverrides;

    /// <param name="originalPath">
    /// The folder RHI detected, captured by the caller before it changed the card (used on the first
    /// override). Without it the card's current folder is used, which is wrong once the card points at
    /// the picked folder: Reset install folder then went back to the picked folder.
    /// </param>
    public void SetFolderOverride(string gameName, string folderPath, string store = "", string? originalPath = null)
    {
        var key = GameKey.From(gameName, store).ToKey();
        // Preserve the original path if this is the first override
        string original = "";
        if (_folderOverrides.TryGetValue(key, out var existing))
        {
            var parts = existing.Split('|');
            original = parts.Length > 1 ? parts[1] : parts[0];
        }
        else if (!string.IsNullOrEmpty(originalPath))
        {
            original = originalPath;
        }
        else
        {
            // First time — find the current card's path as original
            var card = _allCards.FirstOrDefault(c =>
                c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
            original = card?.DetectedGame?.InstallPath ?? card?.InstallPath ?? "";
        }
        _folderOverrides[key] = $"{folderPath}|{original}";
        // Scans of the old folder mustn't keep the game on the DLSS skip list.
        _dlssStreamlineService.RecordDlssFound(gameName);
        SaveNameMappings();
        SaveLibrary();
    }

    /// <summary>
    /// Resets the folder for an auto-detected game back to its original detected path.
    /// For manual games, removes the game entirely.
    /// Returns the detected game folder it went back to (null when none was stored).
    /// </summary>
    public string? ResetFolderOverride(GameCardViewModel card)
    {
        if (card.IsManuallyAdded)
        {
            RemoveManualGameCommand.Execute(card);
            return null;
        }

        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        // Retrieve original path
        var originalPath = "";
        if (_folderOverrides.TryGetValue(key, out var stored))
        {
            var parts = stored.Split('|');
            originalPath = parts.Length > 1 ? parts[1] : "";
        }

        _folderOverrides.Remove(key);
        _dlssStreamlineService.RecordDlssFound(card.GameName);

        if (!string.IsNullOrEmpty(originalPath))
        {
            card.InstallPath = originalPath;
            if (card.DetectedGame != null)
                card.DetectedGame.InstallPath = originalPath;
        }

        SaveNameMappings();
        SaveLibrary();
        card.NotifyAll();
        return string.IsNullOrEmpty(originalPath) ? null : originalPath;
    }

    public bool HasDllOverride(string gameName) => _dllOverrideService.HasDllOverride(gameName);

    public DllOverrideConfig? GetDllOverride(string gameName)
        => _dllOverrideService.GetDllOverride(gameName);

    /// <summary>True when <paramref name="fileName"/> is this game's manifest-driven ReShade DLL override.</summary>
    public bool IsManifestReShadeDll(string gameName, string? fileName)
        => !string.IsNullOrEmpty(fileName)
            && GetManifestDllNames(gameName)?.ReShade is { Length: > 0 } manifestRs
            && manifestRs.Equals(fileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="fileName"/> is this game's manifest-driven Display Commander DLL override.</summary>
    public bool IsManifestDcDll(string gameName, string? fileName)
        => !string.IsNullOrEmpty(fileName)
            && GetManifestDllNames(gameName)?.Dc is { Length: > 0 } manifestDc
            && manifestDc.Equals(fileName, StringComparison.OrdinalIgnoreCase);

    public void SetDllOverride(string gameName, string reshadeFileName, string dcFileName)
        => _dllOverrideService.SetDllOverride(gameName, reshadeFileName, dcFileName);

    public void RemoveDllOverride(string gameName)
        => _dllOverrideService.RemoveDllOverride(gameName);

    /// <summary>
    /// Called when DLL override is toggled ON — renames existing ReShade and DC
    /// files in the game folder to the custom filenames so they stay installed.
    /// </summary>
    public string? EnableDllOverride(GameCardViewModel card, string reshadeFileName, string dcFileName)
        => _dllOverrideService.EnableDllOverride(card, reshadeFileName, dcFileName);

    /// <summary>Updates the persisted RS and DC filenames without doing any file renames.</summary>
    public void SetDllOverrideNames(string gameName, string rsFileName, string dcFileName)
        => _dllOverrideService.SetDllOverride(gameName, rsFileName, dcFileName);

    /// <summary>
    /// Called when DLL override is already ON and the filenames are updated —
    /// renames existing files on disk to the new custom names.
    /// </summary>
    public string? UpdateDllOverrideNames(GameCardViewModel card, string newRsName, string newDcName)
        => _dllOverrideService.UpdateDllOverrideNames(card, newRsName, newDcName);

    /// <summary>
    /// Called when DLL override is toggled OFF — removes the custom-named DLL files from the game folder.
    /// </summary>
    public DllDisableResult DisableDllOverride(GameCardViewModel card)
        => DefaultRsDllNameFor(card, resetting: true) is { } name
            ? _dllOverrideService.DisableDllOverride(card, name) : new(false, false);

    /// <summary>
    /// Puts an installed ReShade back under its default DLL name for this game. Returns why it couldn't, or null.
    /// </summary>
    public string? RevertReShadeName(GameCardViewModel card)
        => DefaultRsDllNameFor(card, resetting: false) is { } name
            ? _dllOverrideService.RevertReShadeName(card, name) : L("Choose another DLL name for ReShade.");

    /// <summary>Returns the per-game shader mode override, or "Global" if no override set.</summary>
    public string GetPerGameShaderMode(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_perGameShaderMode.TryGetValue(key, out var mode)) return mode;
        // Fallback to name-only for legacy entries
        return _perGameShaderMode.TryGetValue(gameName, out mode) ? mode : "Global";
    }

    /// <summary>Sets the per-game shader mode override. "Global" removes the override.</summary>
    public void SetPerGameShaderMode(string gameName, string mode, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (mode == "Global")
        {
            _perGameShaderMode.Remove(key);
            _perGameShaderMode.Remove(gameName); // clear legacy name-only entry too
            // Discard per-game shader selection when reverting to global
            _gameNameService.PerGameShaderSelection.Remove(key);
            _gameNameService.PerGameShaderSelection.Remove(gameName); // clear legacy name-only entry too
        }
        else
            _perGameShaderMode[key] = mode;
        SaveNameMappings();
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null)
        {
            card.ShaderModeOverride = mode == "Global" ? null : mode;
        }
    }

    /// <summary>Returns the per-game addon mode override, or "Global" if no override set.</summary>
    public string GetPerGameAddonMode(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (_gameNameService.PerGameAddonMode.TryGetValue(key, out var mode)) return mode;
        // Fallback to name-only for legacy entries
        return _gameNameService.PerGameAddonMode.TryGetValue(gameName, out mode) ? mode : "Global";
    }

    /// <summary>Sets the per-game addon mode override. "Global" removes the override and clears per-game selection.</summary>
    public void SetPerGameAddonMode(string gameName, string mode, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        if (mode == "Global")
        {
            _gameNameService.PerGameAddonMode.Remove(key);
            _gameNameService.PerGameAddonMode.Remove(gameName); // clear legacy name-only entry too
            // Do NOT wipe PerGameAddonSelection here — preserve it so switching back to Select
            // restores the previous selection. Selection is only cleared explicitly by the user
            // through the addon picker.
        }
        else
            _gameNameService.PerGameAddonMode[key] = mode;
        SaveNameMappings();
    }

    /// <summary>
    /// Deploys add-ons for this copy of the game (a name alone can match another store's copy).
    /// Called after a ReShade install and after add-on selection changes.
    /// </summary>
    public Task DeployAddonsForCardAsync(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return Task.CompletedTask;
        var gameName = card.GameName;

        return Task.Run(() =>
        {
            try
            {
                bool rsInstalled = card.RequiresVulkanInstall
                    ? VulkanFootprintService.Exists(card.InstallPath)
                    : card.RsStatus == GameStatus.Installed || card.RsStatus == GameStatus.UpdateAvailable;

                if (!rsInstalled) return;

                bool is32Bit = card.Is32Bit;

                // Capture SF installed state NOW before DeployAddonsForGame removes the addon file as stale
                var rdx5SvcRef = App.Services.GetRequiredService<Renodx5AddonService>();
                bool sfWasInstalled = rdx5SvcRef.IsSfInstalledIn(card.InstallPath);

                // Every managed add-on for this game's mode (empty for Off and for ReShade without add-on support)
                var selection = ResolveAddonSelection(card);
                _addonPackService.DeployAddonsForGame(gameName, card.InstallPath, is32Bit, useGlobalSet: true, perGameSelection: selection);

                if (card.UseNormalReShade || GetPerGameAddonMode(gameName, card.Source ?? "") == "Off")
                {
                    // Remove DLSS Fix INI settings since no addons are active
                    ApplyOrRemoveDlssFixIni(card, selection);
                    return;
                }

                // If renodx-dlss5 is in the active selection, ensure nvngx_dlssnr.dll is also present
                bool rdx5Active = selection.Contains("DLSS5 Tool", StringComparer.OrdinalIgnoreCase)
                               || selection.Contains("RenoDX DLSS5", StringComparer.OrdinalIgnoreCase);
                if (rdx5Active && !File.Exists(Path.Combine(card.InstallPath, "nvngx_dlssnr.dll")))
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var rdx5Svc = App.Services.GetRequiredService<Renodx5AddonService>();
                            await rdx5Svc.DeployNrDllIfAbsentAsync(card.InstallPath).ConfigureAwait(false);

                            // Refresh the card's DLSS detection so the NR column shows immediately
                            var detection = _dlssStreamlineService.Detect(card.InstallPath);
                            if (detection.HasAny)
                            {
                                _dlssStreamlineService.RecordDlssFound(card.GameName);
                                _dlssStreamlineService.RecordTrustedPath(card.GameName, detection);
                            }
                            DispatcherQueue?.TryEnqueue(() =>
                            {
                                card.ApplyDlssDetection(detection);
                                card.RefreshDlssVersions(_dlssStreamlineService);
                                RequestOverridesPanelRebuild?.Invoke(card);
                            });
                        }
                        catch (Exception nrEx)
                        {
                            _crashReporter.Log($"[MainViewModel.DeployAddonsForCard] NR DLL deploy failed for '{gameName}' — {nrEx.Message}");
                        }
                    });
                }

                // If SF variant is in the active selection, co-deploy full DLSS+Streamline stack
                // If it's NOT active but was previously installed, uninstall to restore .original files
                bool sfActive = selection.Contains("DLSS Tool (ShortFuse)", StringComparer.OrdinalIgnoreCase);
                bool sfInstalled = sfWasInstalled;
                if (sfActive)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var rdx5Svc = App.Services.GetRequiredService<Renodx5AddonService>();
                            var detection = _dlssStreamlineService.Detect(card.InstallPath);
                            await rdx5Svc.InstallSfAsync(card.InstallPath, detection).ConfigureAwait(false);

                            // Apply SF auto-config (rename ReShade, install UAL, write [INSTALL] keys)
                            if (GetSfAutoConfigEnabled(card.GameName, card.Source ?? ""))
                            {
                                try { await ApplySfAutoConfigAsync(card).ConfigureAwait(false); }
                                catch (Exception acEx) { _crashReporter.Log($"[MainViewModel.DeployAddonsForCard] SfAutoConfig failed — {acEx.Message}"); }
                            }

                            // Refresh card DLSS state
                            var freshDetection = _dlssStreamlineService.Detect(card.InstallPath);
                            if (freshDetection.HasAny)
                            {
                                _dlssStreamlineService.RecordDlssFound(card.GameName);
                                _dlssStreamlineService.RecordTrustedPath(card.GameName, freshDetection);
                            }
                            DispatcherQueue?.TryEnqueue(() =>
                            {
                                card.ApplyDlssDetection(freshDetection);
                                card.RefreshDlssVersions(_dlssStreamlineService);
                                // Full detail panel rebuild so Nvidia Profile section appears
                                RequestCardRebuild?.Invoke(card);
                            });
                        }
                        catch (Exception sfEx)
                        {
                            _crashReporter.Log($"[MainViewModel.DeployAddonsForCard] SF co-deploy failed for '{gameName}' — {sfEx.Message}");
                        }
                    });
                }
                else if (sfInstalled)
                {
                    // SF was installed but is no longer selected — restore .original files and clean up
                    // EXCEPT: when the NR section owns this ShortFuse install, leave it alone
                    var nrMethod = GetNrMethodOverride(gameName, card.Source ?? "");
                    bool nrOwnsShortFuse = string.Equals(nrMethod, "ShortFuse", StringComparison.OrdinalIgnoreCase);
                    if (nrOwnsShortFuse)
                    {
                        // NR section manages this — do not uninstall
                    }
                    else
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            var rdx5Svc = App.Services.GetRequiredService<Renodx5AddonService>();
                            var detection = _dlssStreamlineService.Detect(card.InstallPath);
                            rdx5Svc.UninstallSf(card.InstallPath, detection);

                            var freshDetection = _dlssStreamlineService.Detect(card.InstallPath);
                            if (freshDetection.HasAny)
                                _dlssStreamlineService.RecordTrustedPath(card.GameName, freshDetection);
                            else
                                _dlssStreamlineService.RecordNoDlssFound(card.GameName);
                            DispatcherQueue?.TryEnqueue(() =>
                            {
                                card.ApplyDlssDetection(freshDetection);
                                card.RefreshDlssVersions(_dlssStreamlineService);
                                RequestCardRebuild?.Invoke(card);
                            });
                        }
                        catch (Exception sfEx)
                        {
                            _crashReporter.Log($"[MainViewModel.DeployAddonsForCard] SF uninstall failed for '{gameName}' — {sfEx.Message}");
                        }
                    });
                }

                // Apply/remove DLSS Fix INI settings based on whether DLSS Fix is now deployed
                ApplyOrRemoveDlssFixIni(card, selection);
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.DeployAddonsForCard] Failed for '{gameName}' — {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Writes or removes [RENODX-DLSSFIX] section and [ADDON] LoadFromDllMain in reshade.ini
    /// based on whether DLSS Fix is deployed and the game has DLSS/Streamline paths detected.
    /// </summary>
    private void ApplyOrRemoveDlssFixIni(GameCardViewModel card, List<string> selection)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;

        var iniPath = Path.Combine(card.InstallPath, "reshade.ini");
        if (!File.Exists(iniPath)) return;

        // Determine if DLSS Fix is in the active addon selection
        bool dlssFixActive = selection.Any(n => n.Contains("DLSS Fix", StringComparison.OrdinalIgnoreCase));

        try
        {
            var ini = AuxInstallService.ParseIni(File.ReadAllLines(iniPath));

            // Resolve DLSS detection — use card's cached result, fall back to trusted path cache,
            // then fall back to a full scan (covers cases where Streamline was added after BuildCards ran).
            var detection = card.DlssDetection;
            if (detection == null && !string.IsNullOrEmpty(card.InstallPath))
            {
                try { detection = _dlssStreamlineService.TryFastDetect(card.GameName, card.InstallPath); }
                catch { /* non-critical fallback */ }
            }
            if ((detection == null || !detection.HasAny) && !string.IsNullOrEmpty(card.InstallPath))
            {
                try { detection = _dlssStreamlineService.Detect(card.InstallPath); }
                catch { /* non-critical fallback */ }
            }

            bool hasStreamline = card.HasStreamline || !string.IsNullOrEmpty(detection?.StreamlineInterposerPath);

            if (dlssFixActive && hasStreamline && detection != null)
            {
                // Add DLSS Fix to [ADDON] LoadFromDllMain, keeping other add-ons listed there
                // (MFG Unlock adds itself for RTX 20/30 and Add frame generation)
                if (!ini.ContainsKey("ADDON"))
                    ini["ADDON"] = new AuxInstallService.OrderedDict();
                ini["ADDON"].TryGetValue("LoadFromDllMain", out var earlyLoad);
                ini["ADDON"]["LoadFromDllMain"] = ReShadeEarlyLoad.Add(earlyLoad, "renodx-dlssfix.addon64");

                // Add [RENODX-DLSSFIX] section with paths
                if (!ini.ContainsKey("RENODX-DLSSFIX"))
                    ini["RENODX-DLSSFIX"] = new AuxInstallService.OrderedDict();

                if (!string.IsNullOrEmpty(detection.DlssPath))
                    ini["RENODX-DLSSFIX"]["DLSSPath"] = detection.DlssPath;

                // StreamlinePath must point to sl.interposer.dll specifically — that is the DLL the
                // DLSS Fix addon needs to hook into. detection.StreamlineInterposerPath actually holds
                // sl.common.dll (the version-source DLL) despite the misleading field name, so we
                // resolve the real interposer path from StreamlineFolder directly.
                // Fall back to StreamlineInterposerPath if sl.interposer.dll is absent (EA builds etc.)
                string? slInterposerPath = null;
                if (!string.IsNullOrEmpty(detection.StreamlineFolder))
                {
                    var slExplicitPath = Path.Combine(detection.StreamlineFolder, "sl.interposer.dll");
                    slInterposerPath = File.Exists(slExplicitPath) ? slExplicitPath : detection.StreamlineInterposerPath;
                }
                else
                {
                    slInterposerPath = detection.StreamlineInterposerPath;
                }
                if (!string.IsNullOrEmpty(slInterposerPath))
                    ini["RENODX-DLSSFIX"]["StreamlinePath"] = slInterposerPath;

                AuxInstallService.WriteIni(iniPath, ini);
                _crashReporter.Log($"[ApplyOrRemoveDlssFixIni] Applied DLSS Fix INI settings for '{card.GameName}' — StreamlinePath={slInterposerPath ?? "(none)"}");
            }
            else
            {
                // Remove DLSS Fix sections if present
                bool changed = false;
                if (ini.Remove("RENODX-DLSSFIX")) changed = true;
                if (ini.TryGetValue("ADDON", out var addonSection) && addonSection.ContainsKey("LoadFromDllMain"))
                {
                    // Remove only DLSS Fix's entry; other add-ons keep early loading
                    var val = addonSection["LoadFromDllMain"];
                    var rest = ReShadeEarlyLoad.Remove(val, n => n.Contains("dlssfix", StringComparison.OrdinalIgnoreCase));
                    if (rest == null) { addonSection.Remove("LoadFromDllMain"); changed = true; }
                    else if (!string.Equals(rest, val, StringComparison.Ordinal)) { addonSection["LoadFromDllMain"] = rest; changed = true; }
                }
                if (changed) AuxInstallService.WriteIni(iniPath, ini);
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[ApplyOrRemoveDlssFixIni] Failed for '{card.GameName}' — {ex.Message}");
        }
    }

    /// <summary>
    /// Deploys addons to all installed game locations.
    /// Mirrors DeployAllShaders — runs on a background thread.
    /// </summary>
    public void DeployAllAddons()
    {
        _ = Task.Run(() =>
        {
            try
            {
                var cards = _allCards.ToList(); // Snapshot to avoid collection modification during enumeration
                foreach (var card in cards)
                {
                    if (string.IsNullOrEmpty(card.InstallPath)) continue;
                    if (card.IsHidden) continue; // hidden games are left alone

                    bool rsInstalled = card.RequiresVulkanInstall
                        ? VulkanFootprintService.Exists(card.InstallPath)
                        : card.RsStatus == GameStatus.Installed || card.RsStatus == GameStatus.UpdateAvailable;

                    if (!rsInstalled) continue;

                    bool is32Bit = card.Is32Bit;

                    _addonPackService.DeployAddonsForGame(card.GameName, card.InstallPath, is32Bit,
                        useGlobalSet: true, perGameSelection: ResolveAddonSelection(card));
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[MainViewModel.DeployAllAddons] Failed — {ex.Message}");
            }
        });
    }

    public bool AnyUpdateAvailable => UpdateAllItems().Any();

    /// <summary>
    /// Everything Update All would update, per game and component (button colour, count and tooltip, and the
    /// list of what's left after a run). Flags first: the folder is only checked for games with an update.
    /// </summary>
    internal IEnumerable<UpdateAllItem> UpdateAllItems()
    {
        var s = _settingsViewModel;
        var skips = new UpdateAllSkips(s.GlobalSkipRdxUpdates, s.GlobalSkipRsUpdates, s.GlobalSkipUlUpdates,
            s.GlobalSkipDcUpdates, s.GlobalSkipOsUpdates, s.GlobalSkipRefUpdates, IsUlPinned,
            s.GlobalSkipDxvkUpdates, s.GlobalSkipLumaUpdates);
        foreach (var card in _allCards)
        {
            bool? folderExists = null;
            foreach (var item in UpdateAllList.For(card, skips))
            {
                folderExists ??= Directory.Exists(card.InstallPath);
                if (folderExists == false) break;
                yield return item;
            }
        }
    }

    // Button colours — purple when updates available, dim when idle (reuses HasUpdatesAvailable computed by NotifyUpdateButtonChanged)
    public string UpdateAllBtnBackground => HasUpdatesAvailable ? "#201838" : "#1E242C";
    public string UpdateAllBtnForeground  => HasUpdatesAvailable ? "#B898E8" : "#6B7A8E";
    public string UpdateAllBtnBorder      => HasUpdatesAvailable ? "#3A2860" : "#283240";

    public bool IsUpdateAllExcludedReShade(string gameName, string store = "") => 
        _updateAllExcludedReShade.Contains(GameKey.From(gameName, store).ToKey());
    public bool IsUpdateAllExcludedRenoDx(string gameName, string store = "") => 
        _updateAllExcludedRenoDx.Contains(GameKey.From(gameName, store).ToKey());
    public bool IsUpdateAllExcludedUl(string gameName, string store = "") => 
        _updateAllExcludedUl.Contains(GameKey.From(gameName, store).ToKey());
    public bool IsUpdateAllExcludedDc(string gameName, string store = "") => 
        _updateAllExcludedDc.Contains(GameKey.From(gameName, store).ToKey());
    public bool IsUpdateAllExcludedOs(string gameName, string store = "") => 
        _updateAllExcludedOs.Contains(GameKey.From(gameName, store).ToKey());
    public bool IsUpdateAllExcludedRef(string gameName, string store = "") => 
        _updateAllExcludedRef.Contains(GameKey.From(gameName, store).ToKey());

    public void ToggleUpdateAllExclusionReShade(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        var set = _gameNameService.UpdateAllExcludedReShade;
        if (!set.Remove(key)) set.Add(key);
        bool isExcluded = set.Contains(key);

        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null) card.ExcludeFromUpdateAllReShade = isExcluded;

        // Vulkan games share a global layer — propagate exclusion to ALL Vulkan games
        if (card?.RequiresVulkanInstall == true)
        {
            foreach (var vCard in _allCards.Where(c => c.RequiresVulkanInstall && !c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)))
            {
                var vKey = GameKey.FromCard(vCard.GameName, vCard.Source).ToKey();
                if (isExcluded)
                    set.Add(vKey);
                else
                    set.Remove(vKey);
                vCard.ExcludeFromUpdateAllReShade = isExcluded;
            }
        }

        SaveNameMappings();
        NotifyUpdateButtonChanged();
    }

    public void ToggleUpdateAllExclusionRenoDx(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        var set = _gameNameService.UpdateAllExcludedRenoDx;
        if (!set.Remove(key)) set.Add(key);
        SaveNameMappings();
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null) card.ExcludeFromUpdateAllRenoDx = set.Contains(key);
        NotifyUpdateButtonChanged();
    }

    public void ToggleUpdateAllExclusionUl(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        var set = _gameNameService.UpdateAllExcludedUl;
        if (!set.Remove(key)) set.Add(key);
        SaveNameMappings();
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null) card.ExcludeFromUpdateAllUl = set.Contains(key);
        NotifyUpdateButtonChanged();
    }

    public void ToggleUpdateAllExclusionDc(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        var set = _gameNameService.UpdateAllExcludedDc;
        if (!set.Remove(key)) set.Add(key);
        SaveNameMappings();
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null) card.ExcludeFromUpdateAllDc = set.Contains(key);
        NotifyUpdateButtonChanged();
    }

    public void ToggleUpdateAllExclusionOs(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        var set = _gameNameService.UpdateAllExcludedOs;
        if (!set.Remove(key)) set.Add(key);
        SaveNameMappings();
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null) card.ExcludeFromUpdateAllOs = set.Contains(key);
        NotifyUpdateButtonChanged();
    }

    public void ToggleUpdateAllExclusionRef(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        var set = _gameNameService.UpdateAllExcludedRef;
        if (!set.Remove(key)) set.Add(key);
        SaveNameMappings();
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null) card.ExcludeFromUpdateAllRef = set.Contains(key);
        NotifyUpdateButtonChanged();
    }

    public bool IsUpdateAllExcludedLuma(string gameName, string store = "") =>
        _gameNameService.UpdateAllExcludedLuma.Contains(GameKey.From(gameName, store).ToKey());

    public void ToggleUpdateAllExclusionLuma(string gameName, string store = "")
    {
        var key = GameKey.From(gameName, store).ToKey();
        var set = _gameNameService.UpdateAllExcludedLuma;
        if (!set.Remove(key)) set.Add(key);
        SaveNameMappings();
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null) card.ExcludeFromUpdateAllLuma = set.Contains(key);
        NotifyUpdateButtonChanged();
    }

    public bool IsUpdateAllExcludedDxvk(string gameName, string store = "")
    {
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        return card?.ExcludeFromUpdateAllDxvk ?? false;
    }

    public void ToggleUpdateAllExclusionDxvk(string gameName, string store = "")
    {
        var card = _allCards.FirstOrDefault(c => c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
            && (c.Source ?? "").Equals(store ?? "", StringComparison.OrdinalIgnoreCase));
        if (card != null)
        {
            card.ExcludeFromUpdateAllDxvk = !card.ExcludeFromUpdateAllDxvk;
            SaveLibrary();
            NotifyUpdateButtonChanged();
        }
    }

    private void LoadNameMappings()
    {
        _isLoadingSettings = true;
        try
        {
            _gameNameService.LoadNameMappings(
                _dllOverrideService,
                _settingsViewModel,
                val => _filterViewModel.RestoreFilterMode(val),
                filters =>
                {
                    _filterViewModel.CustomFilters.Clear();
                    foreach (var f in filters)
                        _filterViewModel.CustomFilters.Add(f);
                });
            RestoreActiveCollection();
            _crashReporter.Log("[MainViewModel.LoadNameMappings] Delegated to GameNameService");
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    /// <summary>
    /// Renames a game everywhere: card, detected game, all settings HashSets/Dicts,
    /// persisted install records (RenoDX, DC, ReShade, Luma), and library file.
    /// Call from the UI thread. Triggers a non-destructive rescan so wiki matching
    /// picks up the corrected name. <paramref name="store"/> says which copy when the game is owned in two stores.
    /// Returns the renamed card, or null when there is none.
    /// </summary>
    public GameCardViewModel? RenameGame(string oldName, string newName, string store)
    {
        var renamed = GameNameService.FindCardToRename(_allCards, oldName, store);
        bool otherCopy = renamed != null && _allCards.Count(c => c.GameName.Equals(oldName, StringComparison.OrdinalIgnoreCase)) > 1;
        var pendingRename = new GameRename(oldName, newName, renamed == null ? store : renamed.Source ?? "", otherCopy,
            SameStoreCopy: renamed != null && _allCards.Any(c => !ReferenceEquals(c, renamed)
                && c.GameName.Equals(oldName, StringComparison.OrdinalIgnoreCase)
                && (c.Source ?? "").Equals(renamed.Source ?? "", StringComparison.OrdinalIgnoreCase)));
        _gameNameService.RenameGame(oldName, newName, _allCards, _manualGames, _dllOverrideService, store);
        if (!oldName.Equals(newName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(newName))
        {
            // A failed DLSS / Streamline auto-update waiting for its retry
            _settingsViewModel.DlssPendingAutoUpdates = DlssPendingUpdates.Renamed(_settingsViewModel.DlssPendingAutoUpdates, pendingRename);
            // DXVK, RE Framework and custom DLL records are looked up by name too: move them, or the game loses them
            string? recordPath = otherCopy ? renamed?.InstallPath : null;
            _dxvkService.RenameRecords(oldName, newName, recordPath);
            _refService.RenameRecords(oldName, newName, recordPath);
            Gyro4AllSvc.RenameRecords(oldName, newName, recordPath);
            CustomDlls.RenameRecords(oldName, newName, recordPath);
            if (renamed?.Gyro4AllRecord != null) renamed.Gyro4AllRecord.GameName = newName;
            if (renamed?.DxvkRecord != null) renamed.DxvkRecord.GameName = newName;
            if (renamed?.RefRecord != null) renamed.RefRecord.GameName = newName;
        }
        SaveNameMappings();
        SaveLibrary();
        renamed?.NotifyAll();
        DispatcherQueue?.TryEnqueue(() => { _ = InitializeAsync(forceRescan: false); });
        return renamed;
    }

    /// <summary>
    /// Returns the original store-detected name for a game, before any user rename.
    /// If the game was never renamed, returns null.
    /// </summary>
    public string? GetOriginalStoreName(string currentName)
        => _gameNameService.GetOriginalStoreName(currentName);

    /// <summary>
    /// Removes any persisted rename for the given game, restoring it to its
    /// store-detected name on the next refresh.
    /// </summary>
    public void RemoveGameRename(string gameName)
    {
        _gameNameService.RemoveGameRename(gameName, _allCards);
        SaveNameMappings();
    }

    /// <param name="fromStoreScan">True for lists from a store scan: a renamed game the store moved keeps its name.</param>
    private void ApplyGameRenames(List<DetectedGame> games, bool fromStoreScan = false)
    {
        if (_gameNameService.ApplyGameRenames(games, fromStoreScan) > 0)
            SaveNameMappings();
    }

    /// <param name="fromStoreScan">True for lists from a store scan (Refresh / background scan), which still hold
    /// each game's detected folder; corrected Reset targets are saved.</param>
    private void ApplyFolderOverrides(List<DetectedGame> games, bool fromStoreScan = false)
    {
        if (_gameNameService.ApplyFolderOverrides(games, fromStoreScan) > 0)
            SaveNameMappings();
    }

    public void AddNameMapping(string detectedName, string wikiKey)
    {
        _gameNameService.AddNameMapping(detectedName, wikiKey);
        SaveNameMappings();
        DispatcherQueue?.TryEnqueue(() => { _ = InitializeAsync(forceRescan: false); });
    }

    public string? GetNameMapping(string detectedName)
        => _gameNameService.GetNameMapping(detectedName);

    public string? GetUserNameMapping(string detectedName)
        => _gameNameService.GetUserNameMapping(detectedName);

    public void RemoveNameMapping(string detectedName)
    {
        _gameNameService.RemoveNameMapping(detectedName);
        SaveNameMappings();
        DispatcherQueue?.TryEnqueue(() => { _ = InitializeAsync(forceRescan: false); });
    }

    public bool IsWikiExcluded(string gameName) =>
        _wikiExclusions.Contains(gameName);

    // ── Preset Shader Resolution ─────────────────────────────────────────────

    /// <summary>
    /// Builds a dictionary mapping each available shader pack ID to its recorded
    /// file list, read from the ShaderPackService settings JSON file.
    /// This is the input format <see cref="ShaderResolver.Resolve"/> expects.
    /// </summary>
    internal Dictionary<string, IReadOnlyList<string>> BuildPackFileLists()
    {
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        var settings = SettingsFile.Snapshot();

        foreach (var (packId, _, _) in _shaderPackService.AvailablePacks)
        {
            var key = $"ShaderPack_{packId}_Files";
            if (settings.TryGetValue(key, out var json) && !string.IsNullOrEmpty(json))
            {
                try
                {
                    var files = JsonSerializer.Deserialize<List<string>>(json);
                    if (files is not null)
                        result[packId] = files;
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[MainViewModel.BuildPackFileLists] Failed to parse file list for '{packId}' — {ex.Message}");
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Reads techniques from the given preset file paths, resolves required shader packs,
    /// switches the game to Per_Game_Shader_Mode "Select", merges resolved packs with
    /// existing selection (union), persists, and calls SyncGameFolder.
    /// </summary>
    public async Task ApplyPresetShadersAsync(string gameName, IEnumerable<string> presetFilePaths, string store = "")
    {
        try
        {
            // 1. Collect all required .fx files from all presets
            var allFxFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var presetPath in presetFilePaths)
            {
                try
                {
                    var content = File.ReadAllText(presetPath);
                    foreach (var line in content.Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.StartsWith("Techniques=", StringComparison.OrdinalIgnoreCase) ||
                            trimmed.StartsWith("Techniques =", StringComparison.OrdinalIgnoreCase))
                        {
                            var eqIndex = trimmed.IndexOf('=');
                            if (eqIndex >= 0)
                            {
                                var value = trimmed[(eqIndex + 1)..];
                                var fxFiles = TechniquesParser.ExtractFxFiles(value);
                                allFxFiles.UnionWith(fxFiles);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _crashReporter.Log($"[MainViewModel.ApplyPresetShaders] Failed to read preset '{presetPath}' — {ex.Message}");
                }
            }

            if (allFxFiles.Count == 0)
            {
                _crashReporter.Log("[MainViewModel.ApplyPresetShaders] No .fx files found in presets");
                return;
            }

            // 2. Ensure packs with missing file lists are downloaded so the resolver
            //    can match .fx files to packs. Only downloads packs that don't already
            //    have a file list entry in settings.json — avoids re-downloading everything.
            var existingFileLists = BuildPackFileLists();
            var missingPacks = _shaderPackService.AvailablePacks
                .Where(p => !existingFileLists.ContainsKey(p.Id))
                .Select(p => p.Id)
                .ToList();
            if (missingPacks.Count > 0)
            {
                _crashReporter.Log($"[MainViewModel.ApplyPresetShaders] Downloading {missingPacks.Count} pack(s) missing file lists: {string.Join(", ", missingPacks)}");
                await _shaderPackService.EnsurePacksAsync(missingPacks);
            }

            // 3. Build pack file lists and resolve
            var packFileLists = BuildPackFileLists();
            var (matchedPackIds, unresolvedFiles) = ShaderResolver.Resolve(allFxFiles, packFileLists);

            // 3b. Expand dependencies — if a matched pack requires another, include it
            var expandedPackIds = _shaderPackService.ExpandPackDependencies(matchedPackIds).ToList();

            // 4. Log unresolved files
            foreach (var unresolved in unresolvedFiles)
                _crashReporter.Log($"[MainViewModel.ApplyPresetShaders] Unresolved shader: {unresolved}");

            if (matchedPackIds.Count == 0)
            {
                _crashReporter.Log("[MainViewModel.ApplyPresetShaders] No matching shader packs found");
                return;
            }

            // 5. Set per-game mode to "Select" ("Global + Select" stays: the packs join the game's extras)
            bool keepGlobal = ReShadeModes.IsGlobalSelect(GetPerGameShaderMode(gameName, store));
            if (!keepGlobal) SetPerGameShaderMode(gameName, "Select", store);
            else expandedPackIds = ReShadeModes.Extras(expandedPackIds, _settingsViewModel.GlobalShadersOff || _settingsViewModel.UseCustomShaders
                ? Array.Empty<string>() : _settingsViewModel.SelectedShaderPacks);

            // 6. Merge resolved pack IDs with existing selection (union) — use composite key
            var shaderKey = GameKey.From(gameName, store).ToKey();
            if (_gameNameService.PerGameShaderSelection.TryGetValue(shaderKey, out var existing)
                || _gameNameService.PerGameShaderSelection.TryGetValue(gameName, out existing))
            {
                var merged = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
                merged.UnionWith(expandedPackIds);
                _gameNameService.PerGameShaderSelection[shaderKey] = merged.ToList();
            }
            else
            {
                _gameNameService.PerGameShaderSelection[shaderKey] = expandedPackIds;
            }

            // 7. Persist
            SaveNameMappings();

            // 8. Deploy
            DeployShadersForCard(gameName);

            _crashReporter.Log($"[MainViewModel.ApplyPresetShaders] Applied {matchedPackIds.Count} shader pack(s) for '{gameName}'");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainViewModel.ApplyPresetShaders] Failed for '{gameName}' — {ex.Message}");
        }
    }

    /// <summary>Public entry point to persist all settings to disk.</summary>
    public void SaveSettingsPublic() => SaveNameMappings();

    /// <summary>Flush any pending debounced saves. Call on app shutdown.</summary>
    public void FlushPendingSaves() => _gameNameService.FlushPendingSave();

    private void SaveNameMappings()
    {
        _gameNameService.SaveNameMappings(
            _dllOverrideService,
            _settingsViewModel,
            _isLoadingSettings,
            _filterViewModel.FilterMode,
            _filterViewModel.CustomFilters.ToList());
    }

    private void LoadThemeAndDensity()
    {
        _settingsViewModel.LoadThemeAndDensity();
    }

    // ── DLSS / Streamline Auto-Update ─────────────────────────────────────────

    /// <summary>
    /// Checks if the DLSS/Streamline manifest has a newer version than what was
    /// previously the latest. If so, auto-swaps games that are on the previous
    /// latest to the new latest. Games on older manual versions are left alone.
    /// </summary>
    public async Task RunDlssAutoUpdateAsync()
    {
        var dlssVersions = _dlssStreamlineService.DlssVersions;
        var slVersions = _dlssStreamlineService.StreamlineVersions;

        if (dlssVersions.Count == 0 && slVersions.Count == 0) return;

        var newestDlss = dlssVersions.Count > 0 ? dlssVersions[0] : "";
        var newestSl = slVersions.Count > 0 ? slVersions[0] : "";

        var previousDlss = _settingsViewModel.LastKnownNewestDlss;
        var previousSl = _settingsViewModel.LastKnownNewestStreamline;

        // First run: seed the baseline without updating anything
        if (string.IsNullOrEmpty(previousDlss) && !string.IsNullOrEmpty(newestDlss))
        {
            _settingsViewModel.LastKnownNewestDlss = newestDlss;
            SaveSettingsPublic();
        }
        if (string.IsNullOrEmpty(previousSl) && !string.IsNullOrEmpty(newestSl))
        {
            _settingsViewModel.LastKnownNewestStreamline = newestSl;
            SaveSettingsPublic();
            return; // First run — no updates to apply
        }

        bool dlssHasNewVersion = !string.IsNullOrEmpty(previousDlss)
            && !string.Equals(newestDlss, previousDlss, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(newestDlss);

        bool slHasNewVersion = !string.IsNullOrEmpty(previousSl)
            && !string.Equals(newestSl, previousSl, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(newestSl);

        // Games whose update failed before (DLL locked, download failed) are tried again. A copy: the setting is saved
        // from another thread. Turning an auto-update off drops its waiting games.
        bool dlssOn = _settingsViewModel.AutoUpdateDlss, slOn = _settingsViewModel.AutoUpdateStreamline;
        var pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, oldVersion) in _settingsViewModel.DlssPendingAutoUpdates)
            if (DlssPendingUpdates.IsStreamline(key) ? slOn : dlssOn) pending[key] = oldVersion;

        if (!dlssHasNewVersion && !slHasNewVersion && pending.Count == 0)
        {
            if (_settingsViewModel.DlssPendingAutoUpdates.Count > 0)
            {
                _settingsViewModel.DlssPendingAutoUpdates = pending;
                SaveSettingsPublic();
            }
            return;
        }

        bool dlssWork = dlssOn && (dlssHasNewVersion || pending.Keys.Any(k => !DlssPendingUpdates.IsStreamline(k)));
        bool slWork = slOn && (slHasNewVersion || pending.Keys.Any(DlssPendingUpdates.IsStreamline));

        int dlssUpdated = 0, slUpdated = 0;
        string? updatedFrom = null; // the version the last successful swap replaced

        // Swaps one file set when it's due. True only when the files were replaced; anything else waits for the next start.
        async Task<bool> UpdateOneAsync(GameCardViewModel card, string slot, string? path, string? installed,
            Func<string, Task<bool>> swap, Func<string, string?> readVersion)
        {
            var key = DlssPendingUpdates.Key(card.GameName, card.Source, slot);
            pending.TryGetValue(key, out var pendingFrom);
            bool sl = slot == DlssPendingUpdates.Streamline;
            if (string.IsNullOrEmpty(path) || !DlssPendingUpdates.IsKnown(installed)) return false;
            if (!DlssPendingUpdates.IsDue(installed, sl ? newestSl : newestDlss,
                    (sl ? slHasNewVersion : dlssHasNewVersion) ? (sl ? previousSl : previousDlss) : null, pendingFrom))
            {
                pending.Remove(key); // updated meanwhile, or the user picked another version
                return false;
            }
            using var activity = BeginActivity(sl
                ? L("Updating Streamline to {0}...", newestSl)
                : L("Updating DLSS to {0}...", newestDlss));
            try
            {
                // Not judged by the version: a repackaged release has the same one
                bool replaced = await swap(path);
                readVersion(path);
                if (replaced)
                {
                    pending.Remove(key);
                    updatedFrom = installed;
                    return true;
                }
                _crashReporter.Log($"[RunDlssAutoUpdateAsync] {slot} of '{card.GameName}' is still on {installed}, tried again at the next start");
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[RunDlssAutoUpdateAsync] {slot} auto-update failed for '{card.GameName}', tried again at the next start — {ex.Message}");
            }
            pending[key] = installed!;
            return false;
        }

        string ReadVersion(string path) => DlssStreamlineService.FormatVersion(_dlssStreamlineService.GetFileVersion(path));

        foreach (var card in _allCards)
        {
            if (card.DlssDetection == null || !card.HasAnyDlssStreamline) continue;
            if (card.IsHidden) continue; // hidden games are left alone
            var det = card.DlssDetection;

            // ── DLSS Auto-Update (SR, RR, FG all use the same version set) ──
            if (dlssWork)
            {
                bool gameUpdated = await UpdateOneAsync(card, DlssPendingUpdates.Sr, det.DlssPath, card.DlssInstalledVersion,
                    p => _dlssStreamlineService.SwapDlssAsync(p, newestDlss), p => card.DlssInstalledVersion = ReadVersion(p));
                if (await UpdateOneAsync(card, DlssPendingUpdates.Rr, det.DlssdPath, card.DlssdInstalledVersion,
                    p => _dlssStreamlineService.SwapDlssdAsync(p, newestDlss), p => card.DlssdInstalledVersion = ReadVersion(p)))
                    gameUpdated = true;
                if (await UpdateOneAsync(card, DlssPendingUpdates.Fg, det.DlssgPath, card.DlssgInstalledVersion,
                    p => _dlssStreamlineService.SwapDlssgAsync(p, newestDlss), p => card.DlssgInstalledVersion = ReadVersion(p)))
                    gameUpdated = true;
                if (FeatureFlags.DlssNr
                    && await UpdateOneAsync(card, DlssPendingUpdates.Nr, det.DlssnrPath, card.DlssnrInstalledVersion,
                        p => _dlssStreamlineService.SwapDlssnrAsync(p, newestDlss),
                        p => card.DlssnrInstalledVersion = ReadVersion(DlssNrCostScalerService.ResolveRealNrDllPath(p))))
                    gameUpdated = true;
                if (gameUpdated)
                {
                    dlssUpdated++;
                    UpdateHistory.Record("DLSS", $"{card.GameName} (DLSS)", updatedFrom, newestDlss);
                }
            }

            // ── Streamline Auto-Update ──
            if (slWork)
            {
                if (await UpdateOneAsync(card, DlssPendingUpdates.Streamline, det.StreamlineFolder, card.StreamlineInstalledVersion,
                    p => _dlssStreamlineService.SwapStreamlineAsync(p, newestSl),
                    p => card.StreamlineInstalledVersion = ReadVersion(det.StreamlineInterposerPath ?? Path.Combine(p, "sl.common.dll"))))
                {
                    slUpdated++;
                    UpdateHistory.Record("DLSS", $"{card.GameName} (Streamline)", updatedFrom, newestSl);
                }
            }
        }

        DlssPendingUpdates.RemoveGone(pending, _allCards.Select(c => GameKey.FromCard(c.GameName, c.Source)));
        _settingsViewModel.DlssPendingAutoUpdates = pending;

        // Update the baseline
        if (dlssHasNewVersion)
            _settingsViewModel.LastKnownNewestDlss = newestDlss;
        if (slHasNewVersion)
            _settingsViewModel.LastKnownNewestStreamline = newestSl;
        SaveSettingsPublic();

        if (dlssUpdated > 0 || slUpdated > 0)
            _crashReporter.Log($"[RunDlssAutoUpdateAsync] Auto-updated {dlssUpdated} game(s) DLSS → {newestDlss}, {slUpdated} game(s) Streamline → {newestSl}");
    }
}
