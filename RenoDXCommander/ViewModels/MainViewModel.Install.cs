// MainViewModel.Install.cs -- Install/uninstall commands for RenoDX, ReShade, ReLimiter, RE Framework, and Luma.

using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>
    /// Toggles wiki exclusion for a game and updates its card in-place — no full rescan.
    /// Excluded games show a Discord link instead of the install button.
    /// </summary>
    /// <summary>
    /// Toggles wiki exclusion for a game and updates its card synchronously in-place.
    /// This is always called from the UI thread (via dialog ContinueWith on the
    /// synchronisation context), so we update card properties directly — no
    /// DispatcherQueue.TryEnqueue needed, and the UI reflects the change immediately
    /// when the dialog closes without requiring a manual refresh.
    /// </summary>
    public void ToggleWikiExclusion(string gameName)
    {
        if (string.IsNullOrWhiteSpace(gameName)) return;

        bool nowExcluded;
        if (_wikiExclusions.Contains(gameName))
        {
            _wikiExclusions.Remove(gameName);
            nowExcluded = false;
        }
        else
        {
            _wikiExclusions.Add(gameName);
            nowExcluded = true;
        }
        SaveNameMappings();

        var card = _allCards.FirstOrDefault(c =>
            c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase));
        if (card == null)
        {
            DispatcherQueue?.TryEnqueue(() => { _ = InitializeAsync(forceRescan: false); });
            return;
        }

        if (nowExcluded)
        {
            // Exclude: strip wiki mod — "No RenoDX mod available"
            card.Mod           = null;
            card.IsExternalOnly = false;
            card.ExternalUrl   = "";
            card.ExternalLabel = "";
            card.DiscordUrl    = null;
            card.WikiStatus    = "—";
            card.Notes         = "";
            card.IsGenericMod  = false;
            if (card.Status != GameStatus.Installed)
                card.Status = GameStatus.Available;
        }
        else
        {
            // Un-exclude: re-run wiki match in-place and restore the card
            if (!ReResolveCardMod(card, applyUeExtended: false))
            {
                DispatcherQueue?.TryEnqueue(() => { _ = InitializeAsync(forceRescan: false); });
                return;
            }
        }

        card.NotifyAll();
    }

    /// <summary>
    /// Date for a record made for an addon found on disk. The addon may sit in ReShade's AddonPath folder
    /// rather than the game folder, and Windows reports the year 1601 for a file that isn't there.
    /// </summary>
    private static DateTime FoundAddonWriteTimeUtc(string installPath, string addonOnDisk)
    {
        var addonFull = Path.Combine(ModInstallService.GetAddonDeployPath(installPath), addonOnDisk);
        if (!File.Exists(addonFull)) addonFull = Path.Combine(installPath, addonOnDisk);
        return File.Exists(addonFull) ? File.GetLastWriteTimeUtc(addonFull) : DateTime.UtcNow;
    }

    /// <summary>
    /// The saved record names an addon that is gone, but the scan found a copy of it under another name
    /// ("renodx-x (1).addon64"): point the record at the file on disk so the version, filename badge and
    /// uninstall use the real file.
    /// </summary>
    private void FollowRenamedAddon(InstalledModRecord record, string addonOnDisk)
    {
        if (string.Equals(record.AddonFileName, addonOnDisk, StringComparison.OrdinalIgnoreCase)) return;
        if (string.IsNullOrEmpty(record.AddonFileName) || !AddonFileNames.SameAddon(record.AddonFileName, addonOnDisk)) return;
        if (!File.Exists(Path.Combine(record.InstallPath, addonOnDisk))) return;
        _crashReporter.Log($"[MainViewModel.FollowRenamedAddon] '{record.GameName}': record '{record.AddonFileName}' → '{addonOnDisk}' (file on disk)");
        record.AddonFileName = addonOnDisk;
        _installer.SaveRecordPublic(record);
    }

    /// <summary>
    /// Works out the card's mod again in place: wiki match, generic engine fallback, manifest snapshot override,
    /// and with <paramref name="applyUeExtended"/> the UE-Extended choice. Used when the wiki exclusion is lifted and
    /// after uninstalling an addon that made the card show "Download from Discord" (so it no longer needs a restart).
    /// False when the card has no detected game to match.
    /// </summary>
    private bool ReResolveCardMod(GameCardViewModel card, bool applyUeExtended)
    {
        var game = card.DetectedGame;
        if (game == null) return false;
        var (_, engine) = _gameDetectionService.DetectEngineAndPath(game.InstallPath);
        // Apply manifest engine override (takes priority over auto-detection)
        var engineOverrideLabel = ResolveEngineOverride(game.Name, out var engineOverride);
        if (engineOverrideLabel != null) engine = engineOverride;
        var mod         = _gameDetectionService.MatchGame(game, _allMods, _nameMappings);
        // Wiki unlink: completely disconnect the game from wiki — no mod, no generic fallback
        bool isWikiUnlinked1 = _manifestWikiUnlinks.Contains(game.Name);
        if (isWikiUnlinked1) mod = null;
        if (mod == null && !isWikiUnlinked1) mod = MakeGenericSourceFor(game.Name);
        var fallback    =(mod == null && !isWikiUnlinked1) ? (engine == EngineType.Unreal ? MakeGenericUnreal()
                                        : engine == EngineType.Unity  ? MakeGenericUnity()
                                        : null) : null;

        // Wiki mod matched but has no download URL — inject generic engine addon URL
        if (mod != null && mod.SnapshotUrl == null && mod.NexusUrl == null && mod.DiscordUrl == null)
        {
            var engineFallback = engine == EngineType.Unreal ? MakeGenericUnreal()
                               : engine == EngineType.Unity  ? MakeGenericUnity() : null;
            if (engineFallback != null)
            {
                mod = new GameMod
                {
                    Name            = mod.Name,
                    Maintainer      = engineFallback.Maintainer,
                    SnapshotUrl     = engineFallback.SnapshotUrl,
                    SnapshotUrl32   = engineFallback.SnapshotUrl32,
                    Status          = mod.Status,
                    Notes           = mod.Notes,
                    NameUrl         = mod.NameUrl,
                    IsGenericUnreal = engineFallback.IsGenericUnreal,
                    IsGenericUnity  = engineFallback.IsGenericUnity,
                };
                fallback = engineFallback;
            }
        }

        var effectiveMod = (mod ?? fallback)?.Copy(); // this card's own: it's changed below

        // Apply manifest snapshot override
        if (_manifest?.SnapshotOverrides != null
            && _manifest.SnapshotOverrides.TryGetValue(game.Name, out var snapshotOvUrl)
            && !string.IsNullOrEmpty(snapshotOvUrl))
        {
            if (effectiveMod != null)
                effectiveMod.SnapshotUrl = snapshotOvUrl;
            else
                effectiveMod = new GameMod { Name = game.Name, SnapshotUrl = snapshotOvUrl, Status = "✅" };
        }

        // Same UE-Extended choice as BuildCards (no addon on disk any more): generic Unreal games use UE-Extended
        if (applyUeExtended)
        {
            bool isNativeHdr = IsNativeHdrGameMatch(game.Name);
            bool noUeExtended = _manifestNoUeExtendedGames.Contains(game.Name)
                             || _gameNameService.UeExtendedOptOutGames.Contains(game.Name);
            bool hasNamedMod = effectiveMod != null && !effectiveMod.IsGenericUnreal && !effectiveMod.IsGenericUnity
                             && effectiveMod.SnapshotUrl != null;
            bool userExplicitUeExt = IsUeExtendedGameMatch(game.Name);
            bool useUeExt = !noUeExtended && (!hasNamedMod || isNativeHdr || userExplicitUeExt)
                         && (userExplicitUeExt || isNativeHdr || effectiveMod?.IsGenericUnreal == true);
            if (useUeExt)
            {
                effectiveMod = new GameMod
                {
                    Name            = effectiveMod?.Name ?? "Generic Unreal Engine",
                    Maintainer      = effectiveMod?.Maintainer ?? "ShortFuse",
                    SnapshotUrl     = UeExtendedUrl,
                    Status          = effectiveMod?.Status ?? "✅",
                    Notes           = effectiveMod?.Notes,
                    IsGenericUnreal = true,
                };
                fallback ??= effectiveMod;
            }
            card.UseUeExtended = useUeExt;
        }

        card.Mod            = effectiveMod;
        card.IsExternalOnly = effectiveMod?.SnapshotUrl == null &&
                              (effectiveMod?.NexusUrl != null || effectiveMod?.DiscordUrl != null);
        card.ExternalUrl    = effectiveMod?.NexusUrl ?? effectiveMod?.DiscordUrl ?? "";
        card.ExternalLabel  = effectiveMod?.NexusUrl != null ? "Download from Nexus Mods" : "Download from Discord";
        card.NexusUrl       = effectiveMod?.NexusUrl;
        card.DiscordUrl     = effectiveMod?.DiscordUrl;
        card.WikiStatus     = (mod == null && fallback != null && !card.UseUeExtended && !card.IsNativeHdrGame)
                              ? "?"
                              : effectiveMod?.Status ?? "—";
        card.Notes          = effectiveMod != null
                              ? BuildNotes(game.Name, effectiveMod, fallback, _genericNotes, card.IsNativeHdrGame)
                              : "";
        card.IsGenericMod   = card.UseUeExtended || (fallback != null && mod == null);
        if (card.Status != GameStatus.Installed)
            card.Status = effectiveMod != null ? GameStatus.Available : GameStatus.Available;
        return true;
    }


    public const string DefaultUeExtendedUrl = "https://marat569.github.io/renodx/renodx-ue-extended.addon64";
    public string UeExtendedUrl => _manifest?.ComponentUrls?.TryGetValue("ueExtended", out var url) == true && !string.IsNullOrEmpty(url) ? url : DefaultUeExtendedUrl;
    public const string UeExtendedFile   = "renodx-ue-extended.addon64";
    public const string GenericUnrealFile = "renodx-unrealengine.addon64";
    /// <summary>Discord link a card gets when an addon RHI doesn't know is on disk (no wiki mod for the game).</summary>
    internal const string DiskAddonDiscordUrl = "https://discord.gg/gF4GRJWZ2A";

    /// <summary>
    /// Public method to remove a game from the UE-Extended set and persist the change.
    /// Called by DragDropHandler when installing a named mod over UE-Extended.
    /// </summary>
    public void RemoveFromUeExtendedGames(string gameName)
    {
        _ueExtendedGames.Remove(gameName);
        SaveNameMappings();
    }

    /// <summary>Stores the original named mod SnapshotUrl per game when UE-Extended is toggled ON, so it can be restored when toggled OFF.</summary>
    private readonly Dictionary<string, string> _ueExtendedOriginalUrls = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Toggles the UE-Extended mode for a Generic UE card.
    /// When ON: Mod.SnapshotUrl → marat569 URL; if the standard generic file is on disk it is deleted.
    /// When OFF: Mod.SnapshotUrl → standard WikiService.GenericUnrealUrl; the extended file is deleted.
    /// Card updates synchronously — no refresh needed.
    /// </summary>
    public void ToggleUeExtended(GameCardViewModel card)
    {
        if (card == null) return;
        // Allow toggle for any UE card that shows the button
        if (card.UeExtendedToggleVisibility != Microsoft.UI.Xaml.Visibility.Visible) return;

        bool nowExtended = !card.UseUeExtended;

        // Delete the opposing addon first, from the add-on folder and the game folder: ON = the installed mod and the
        // generic UE file, OFF = the UE-Extended file. When it's in use nothing is switched, or both would load later.
        if (!string.IsNullOrEmpty(card.InstallPath) && Directory.Exists(card.InstallPath))
        {
            var dirs = new[] { ModInstallService.GetAddonDeployPath(card.InstallPath), card.InstallPath };
            var error = nowExtended
                ? AddonFileNames.DeleteAll(dirs, card.InstalledAddonFileName, GenericUnrealFile)
                : AddonFileNames.DeleteAll(dirs, UeExtendedFile);
            if (error != null)
            {
                _crashReporter.Log($"[MainViewModel.ToggleUeExtended] '{card.GameName}': not switched, the old add-on couldn't be deleted — {error.Message}");
                card.FadeMessage(m => card.ActionMessage = m, error is UnauthorizedAccessException
                    ? L("Couldn't write into the game folder (access denied). Close the game, or try Admin Mode.")
                    : L("Close the game first: its files are in use."), 8000);
                return;
            }
        }

        if (nowExtended)
        {
            _ueExtendedGames.Add(card.GameName);
            _gameNameService.UeExtendedOptOutGames.Remove(card.GameName);
        }
        else
        {
            _ueExtendedGames.Remove(card.GameName);
            // Only persist opt-out if the game would default to UE-Extended (IsGenericUnreal)
            // so we can restore standard generic on next BuildCards
            if (card.Mod?.IsGenericUnreal == true || card.IsGenericMod)
                _gameNameService.UeExtendedOptOutGames.Add(card.GameName);
        }
        SaveNameMappings();

        // Store the original named mod URL before swapping (for restoring later)
        string? originalModUrl = card.Mod?.SnapshotUrl;

        // Swap the SnapshotUrl on the card's Mod in-place
        if (nowExtended)
        {
            // Store original URL for restoration (may be null for Nexus-only games)
            _ueExtendedOriginalUrls[card.GameName] = originalModUrl ?? "";

            if (card.Mod != null)
                card.Mod.SnapshotUrl = UeExtendedUrl;
            else
                card.Mod = new GameMod
                {
                    Name = "Generic Unreal Engine",
                    Maintainer = "ShortFuse",
                    SnapshotUrl = UeExtendedUrl,
                    Status = "✅",
                    IsGenericUnreal = true,
                };
        }
        else
        {
            // Restore original named mod URL
            if (card.Mod != null)
            {
                if (_ueExtendedOriginalUrls.TryGetValue(card.GameName, out var savedUrl))
                {
                    card.Mod.SnapshotUrl = string.IsNullOrEmpty(savedUrl) ? null : savedUrl;
                    _ueExtendedOriginalUrls.Remove(card.GameName);
                }
                else
                {
                    // No saved URL — try to recover from wiki data
                    var wikiMod = _gameDetectionService.MatchGame(
                        new DetectedGame { Name = card.GameName, InstallPath = card.InstallPath ?? "" },
                        _allMods, _nameMappings);
                    if (wikiMod?.SnapshotUrl != null)
                    {
                        card.Mod.SnapshotUrl = wikiMod.SnapshotUrl;
                    }
                    else if (card.EngineHint?.Contains("Unreal") == true)
                    {
                        // Generic UE fallback — same URL the card would get during normal build
                        card.Mod.SnapshotUrl = WikiService.GenericUnrealUrl;
                        card.Mod.IsGenericUnreal = true;
                    }
                }
            }
        }

        // Check if mod was installed before we clear the record
        bool wasInstalled = card.InstalledRecord != null;

        // Clean up UE-Extended auto-configured settings when toggling OFF
        if (!nowExtended && wasInstalled && !string.IsNullOrEmpty(card.InstallPath))
        {
            AuxInstallService.RemoveRenoDxNativeHdrSettings(card.InstallPath);

            string? engineIniFilenameToggle = null;
            _manifest?.EngineIniFiles?.TryGetValue(card.GameName, out engineIniFilenameToggle);
            if (!string.IsNullOrEmpty(engineIniFilenameToggle))
            {
                var cacheDir = RhiPaths.Combine("engine-files");
                var cachePath = Path.Combine(cacheDir, engineIniFilenameToggle);
                if (File.Exists(cachePath))
                {
                    var entries = AuxInstallService.ParseEngineIniEntries(File.ReadAllText(cachePath));
                    if (entries.Count > 0)
                        AuxInstallService.RemoveEngineIniCustomKeys(card.InstallPath,
                            entries.Select(e => e.Key), card.EngineIniProjectOverride, card.GameName, card.Source);
                }
            }

            AuxInstallService.RemoveEngineIniHdrSettings(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);
            AuxInstallService.RemoveEngineIniLutSetting(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);
        }

        // Clear the install record — the old addon was deleted
        if (card.InstalledRecord != null)
        {
            _installer.RemoveRecord(card.InstalledRecord);
            card.InstalledRecord        = null;
            card.InstalledAddonFileName = null;
            card.RdxInstalledVersion    = null;
            card.Status                 = GameStatus.Available;
        }

        card.UseUeExtended = nowExtended;
        if (nowExtended)
        {
            card.IsGenericMod = true;
            card.IsExternalOnly = false; // UE-Extended has a direct download URL
        }
        else
        {
            // Restore IsGenericMod — it's a named mod if the URL isn't the generic UE one
            bool hasNamedMod = card.Mod?.SnapshotUrl != null
                && card.Mod.SnapshotUrl != WikiService.GenericUnrealUrl
                && card.Mod.SnapshotUrl != UeExtendedUrl;
            bool isNexusOnly = card.Mod?.SnapshotUrl == null
                && (card.NexusUrl != null || card.DiscordUrl != null);
            card.IsGenericMod = !hasNamedMod && !isNexusOnly;
            card.IsExternalOnly = isNexusOnly;
        }
        card.NotifyAll();

        // Auto-install if the previous addon was installed AND the new target has a direct download
        // REMOVED: No auto-install on toggle. User must click Install manually.
    }

    [RelayCommand] public void SetFilter(string filter) => _filterViewModel.SetFilter(filter);

    [RelayCommand]
    public void NavigateToSettings() => CurrentPage = AppPage.Settings;

    [RelayCommand]
    public void NavigateToGameView() => CurrentPage = AppPage.GameView;

    [RelayCommand]
    public void NavigateToAbout() => CurrentPage = AppPage.About;

    [RelayCommand]
    public void NavigateToFaq() => CurrentPage = AppPage.Faq;

    [RelayCommand]
    public void ToggleHideGame(GameCardViewModel? card)
    {
        if (card == null) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        _crashReporter.Log($"[MainViewModel.ToggleHide] {key} (currently hidden={card.IsHidden})");
        if (_hiddenGames.Contains(key))
            _hiddenGames.Remove(key);
        else
            _hiddenGames.Add(key);

        card.IsHidden = _hiddenGames.Contains(key);
        SaveLibrary();
        _filterViewModel.ApplyFilter();
        _filterViewModel.UpdateCounts();
    }

    [RelayCommand]
    public void ToggleFavourite(GameCardViewModel? card)
    {
        if (card == null) return;
        var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
        if (_favouriteGames.Contains(key))
            _favouriteGames.Remove(key);
        else
            _favouriteGames.Add(key);

        card.IsFavourite = _favouriteGames.Contains(key);
        SaveLibrary();
        // Only re-filter if on the Favourites tab (unfavouriting removes the card from view)
        if (_filterViewModel.ActiveFilters.Contains("Favourites"))
            _filterViewModel.ApplyFilter();
        _filterViewModel.UpdateCounts();
    }

    [RelayCommand]
    public void RemoveManualGame(GameCardViewModel? card)
    {
        if (card == null) return;
        if (!card.IsManuallyAdded)
            return;

        // A game from a custom game folder isn't offered again by the folder scan
        IgnoreCustomFolderGameOnRemove(card);

        // Remove manual entries and the corresponding card
        _manualGames.RemoveAll(g => g.Name.Equals(card.GameName, StringComparison.OrdinalIgnoreCase));
        _allCards = _allCards.Where(c => !(c.IsManuallyAdded && c.GameName.Equals(card.GameName, StringComparison.OrdinalIgnoreCase))).ToList();
        SaveLibrary();
        _filterViewModel.SetAllCards(_allCards);
        _filterViewModel.ApplyFilter();
        _filterViewModel.UpdateCounts();
    }

    /// <summary>Raised on the UI thread after a manually added game's card is in the list.</summary>
    public event Action<GameCardViewModel>? ManualGameAdded;

    [RelayCommand]
    public void AddManualGame(DetectedGame game)
    {
        if (_manualGames.Any(g => g.Name.Equals(game.Name, StringComparison.OrdinalIgnoreCase))) return;
        _manualGames.Add(game);

        // Build card for this game immediately
        var (installPath, engine) = _gameDetectionService.DetectEngineAndPath(game.InstallPath);
        // Apply manifest engine override (takes priority over auto-detection)
        var engineOverrideLabel = ResolveEngineOverride(game.Name, out var engineOverride);
        if (engineOverrideLabel != null) engine = engineOverride;

        // Apply per-game install path overrides (e.g. Cyberpunk 2077 → bin\x64)
        // Supports pipe-separated paths (try each, use first that exists)
        if (_installPathOverrides.TryGetValue(game.Name, out var manualSubPath))
        {
            var candidates = manualSubPath.Split('|');
            foreach (var candidate in candidates)
            {
                var trimmed = candidate.Trim();
                var overridePath = Path.GetFullPath(Path.Combine(game.InstallPath, trimmed));
                if (trimmed.StartsWith("..") || Directory.Exists(overridePath))
                {
                    installPath = overridePath;
                    break;
                }
            }
        }

        var mod = _gameDetectionService.MatchGame(game, _allMods, _nameMappings);
        // Wiki unlink: completely disconnect the game from wiki — no mod, no generic fallback
        bool isWikiUnlinked2 = _manifestWikiUnlinks.Contains(game.Name);
        if (isWikiUnlinked2) mod = null;
        if (mod == null && !isWikiUnlinked2) mod = MakeGenericSourceFor(game.Name);
        var genericUnreal = MakeGenericUnreal();
        var genericUnity  = MakeGenericUnity();
        var fallback = (mod == null && !isWikiUnlinked2) ? (engine == EngineType.Unreal      ? genericUnreal
                                   : engine == EngineType.Unity       ? genericUnity : null) : null;

        // Wiki mod matched but has no download URL — inject generic engine addon URL
        if (mod != null && mod.SnapshotUrl == null && mod.NexusUrl == null && mod.DiscordUrl == null)
        {
            var engineFallback = engine == EngineType.Unreal ? genericUnreal
                               : engine == EngineType.Unity  ? genericUnity : null;
            if (engineFallback != null)
            {
                mod = new GameMod
                {
                    Name            = mod.Name,
                    Maintainer      = engineFallback.Maintainer,
                    SnapshotUrl     = engineFallback.SnapshotUrl,
                    SnapshotUrl32   = engineFallback.SnapshotUrl32,
                    Status          = mod.Status,
                    Notes           = mod.Notes,
                    NameUrl         = mod.NameUrl,
                    IsGenericUnreal = engineFallback.IsGenericUnreal,
                    IsGenericUnity  = engineFallback.IsGenericUnity,
                };
                fallback = engineFallback;
            }
        }

        var effectiveMod = (mod ?? fallback)?.Copy(); // this card's own; null for unknown-engine / legacy games not on wiki

        var records = _installer.LoadAll();
        var scanPath = installPath.Length > 0 ? installPath : game.InstallPath;
        var record  = records.FirstOrDefault(r =>
            r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
            r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase))
            ?? records.FirstOrDefault(r =>
                r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                r.InstallPath.Equals(scanPath, StringComparison.OrdinalIgnoreCase));

        // Fallback: match by InstallPath for records saved with mod name instead of game name
        if (record == null)
        {
            record = records.FirstOrDefault(r =>
                r.InstallPath.Equals(scanPath, StringComparison.OrdinalIgnoreCase));
            if (record != null)
            {
                record.GameName = game.Name;
                _installer.SaveRecordPublic(record);
            }
        }

        // Scan disk for any renodx-* addon file already installed (skip for emulator cards)
        var addonOnDisk = game.Name.Equals("Ryubing", StringComparison.OrdinalIgnoreCase)
            ? null
            : ScanForInstalledAddon(scanPath, effectiveMod);
        // The addon's real name ("renodx-x (1).addon64" is renodx-x.addon64); the record keeps the name on disk
        string? addonName = addonOnDisk == null ? null : AddonFileNames.Canonical(addonOnDisk);
        if (addonOnDisk != null && record == null)
        {
            record = new InstalledModRecord
            {
                GameName      = game.Name,
                InstallPath   = scanPath,
                Store         = game.Source ?? "",
                AddonFileName = addonOnDisk,
                InstalledAt   = FoundAddonWriteTimeUtc(scanPath, addonOnDisk),
                SnapshotUrl   = ResolveAddonUrl(addonName!),
            };
            _installer.SaveRecordPublic(record);
        }
        else if (addonOnDisk != null && record != null)
            FollowRenamedAddon(record, addonOnDisk);

        // Patch effectiveMod SnapshotUrl if installed addon has an override URL
        if (addonOnDisk != null && effectiveMod?.SnapshotUrl != null
            && _addonFileUrlOverrides.TryGetValue(addonName!, out var addonOverrideUrlM))
        {
            effectiveMod = new GameMod
            {
                Name        = effectiveMod.Name,
                Maintainer  = effectiveMod.Maintainer,
                SnapshotUrl = addonOverrideUrlM,
                Status      = effectiveMod.Status,
                Notes       = effectiveMod.Notes,
                NexusUrl    = effectiveMod.NexusUrl,
                DiscordUrl  = effectiveMod.DiscordUrl,
                NameUrl     = effectiveMod.NameUrl,
                IsGenericUnreal = effectiveMod.IsGenericUnreal,
                IsGenericUnity  = effectiveMod.IsGenericUnity,
                IsGenericSource = effectiveMod.IsGenericSource,
            };
        }

        // Named addon found on disk but no wiki entry → show Discord link
        if (addonOnDisk != null && effectiveMod == null)
        {
            effectiveMod = new GameMod
            {
                Name       = game.Name,
                Status     = "💬",
                DiscordUrl = "https://discord.gg/gF4GRJWZ2A",
            };
        }

        // ── Manifest snapshot override (same logic as BuildCards) ─────────────
        if (_manifest?.SnapshotOverrides != null
            && _manifest.SnapshotOverrides.TryGetValue(game.Name, out var snapshotOverrideUrlM)
            && !string.IsNullOrEmpty(snapshotOverrideUrlM))
        {
            if (effectiveMod != null)
            {
                effectiveMod.SnapshotUrl = snapshotOverrideUrlM;
            }
            else
            {
                effectiveMod = new GameMod
                {
                    Name        = game.Name,
                    SnapshotUrl = snapshotOverrideUrlM,
                    Status      = "✅",
                };
            }
        }

        // ── Apply NativeHdr / UE-Extended whitelist (same logic as BuildCards) ────
        bool isNativeHdr = IsNativeHdrGameMatch(game.Name);
        bool noUeExtended = (_manifestNoUeExtendedGames.Contains(game.Name))
                         || (_gameNameService.UeExtendedOptOutGames.Contains(game.Name));
        bool hasNamedModM = effectiveMod != null && !effectiveMod.IsGenericUnreal && !effectiveMod.IsGenericUnity
                          && effectiveMod.SnapshotUrl != null;
        bool hasNamedAddonOnDiskM = addonName != null
                                 && !addonName.Equals(UeExtendedFile, StringComparison.OrdinalIgnoreCase)
                                 && !addonName.Equals(GenericUnrealFile, StringComparison.OrdinalIgnoreCase);
        // When a named addon is on disk but no wiki mod exists, replace the generic
        // engine fallback with a Discord link so the button shows "Download from Discord"
        // instead of "Reinstall RenoDX/UE-Extended".
        if (hasNamedAddonOnDiskM && effectiveMod?.IsGenericUnreal == true)
        {
            effectiveMod = new GameMod
            {
                Name       = game.Name,
                Status     = "💬",
                DiscordUrl = "https://discord.gg/gF4GRJWZ2A",
            };
        }
        bool useUeExt = !noUeExtended && !hasNamedModM && !hasNamedAddonOnDiskM
                     && ((UeExtendedFile.Equals(addonName, StringComparison.OrdinalIgnoreCase))
                         || IsUeExtendedGameMatch(game.Name)
                         || isNativeHdr
                         || (effectiveMod?.IsGenericUnreal == true));
        if (useUeExt && effectiveMod != null)
        {
            effectiveMod = new GameMod
            {
                Name            = effectiveMod?.Name ?? "Generic Unreal Engine",
                Maintainer      = effectiveMod?.Maintainer ?? "ShortFuse",
                SnapshotUrl     = UeExtendedUrl,
                Status          = effectiveMod?.Status ?? "✅",
                Notes           = effectiveMod?.Notes,
                IsGenericUnreal = true,
            };
            if (UeExtendedFile.Equals(addonName, StringComparison.OrdinalIgnoreCase) || isNativeHdr)
                _ueExtendedGames.Add(game.Name);
        }
        else if (useUeExt && effectiveMod == null)
        {
            effectiveMod = new GameMod
            {
                Name            = "Generic Unreal Engine",
                Maintainer      = "ShortFuse",
                SnapshotUrl     = UeExtendedUrl,
                Status          = "✅",
                IsGenericUnreal = true,
            };
            fallback = effectiveMod;
            if (isNativeHdr)
                _ueExtendedGames.Add(game.Name);
        }

        // UE-Extended whitelist supersedes Nexus/Discord external links
        if (useUeExt && effectiveMod != null)
        {
            effectiveMod.NexusUrl   = null;
            effectiveMod.DiscordUrl = null;
        }

        var auxRecordsManual = _auxInstaller.LoadAll();
        var rsRecManual = auxRecordsManual.FirstOrDefault(r =>
            r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
            r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase) &&
            r.AddonType == AuxInstallService.TypeReShade)
            ?? auxRecordsManual.FirstOrDefault(r =>
                r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                r.InstallPath.Equals(scanPath, StringComparison.OrdinalIgnoreCase) &&
                r.AddonType == AuxInstallService.TypeReShade);

        // Drop stale records whose files no longer exist on disk
        if (rsRecManual != null && !File.Exists(Path.Combine(rsRecManual.InstallPath, rsRecManual.InstalledAs)))
        {
            _auxInstaller.RemoveRecord(rsRecManual);
            rsRecManual = null;
        }

        // Detect bitness for the manually added game
        var manualMachine = _peHeaderService.DetectGameArchitecture(scanPath);
        _bitnessCache[scanPath.ToLowerInvariant()] = manualMachine;

        var card = new GameCardViewModel
        {
            GameName       = game.Name,
            Mod            = effectiveMod,
            DetectedGame   = game,
            InstallPath    = scanPath,
            Source         = "Manual",
            InstalledRecord = record,
            Status         = record != null ? GameStatus.Installed : GameStatus.Available,
            WikiStatus     = _wikiExclusions.Contains(game.Name)
                              ? "—"
                              : (effectiveMod?.SnapshotUrl == null && effectiveMod?.DiscordUrl != null && effectiveMod?.NexusUrl == null)
                              ? "💬"
                              : (mod == null && fallback != null && !useUeExt && !isNativeHdr)
                                ? "?"
                                : effectiveMod?.Status ?? "—",
            Maintainer     = effectiveMod?.Maintainer ?? "",
            IsGenericMod   = useUeExt || (fallback != null && mod == null),
            EngineHint     = engineOverrideLabel != null
                           ? (useUeExt && engine == EngineType.Unknown ? FormatEngineHint(EngineType.Unreal, scanPath) : engineOverrideLabel)
                           : (useUeExt && engine == EngineType.Unknown) ? FormatEngineHint(EngineType.Unreal, scanPath)
                           : engine == EngineType.Unreal       ? FormatEngineHint(EngineType.Unreal, scanPath)
                           : engine == EngineType.UnrealLegacy ? "Unreal (Legacy)"
                           : engine == EngineType.Unity        ? "Unity"
                           : engine == EngineType.REEngine     ? "RE Engine" : "",
            Notes          = effectiveMod != null ? BuildNotes(game.Name, effectiveMod, fallback, _genericNotes, isNativeHdr) : "",
            InstalledAddonFileName = record?.AddonFileName,
            RdxInstalledVersion = record != null ? AuxInstallService.ReadInstalledVersion(record.InstallPath, record.AddonFileName) : null,
            IsExternalOnly  = _wikiExclusions.Contains(game.Name)
                              ? false
                              : effectiveMod?.SnapshotUrl == null &&
                                (effectiveMod?.NexusUrl != null || effectiveMod?.DiscordUrl != null),
            ExternalUrl     = _wikiExclusions.Contains(game.Name)
                              ? ""
                              : effectiveMod?.NexusUrl ?? effectiveMod?.DiscordUrl ?? "",
            ExternalLabel   = _wikiExclusions.Contains(game.Name)
                              ? ""
                              : effectiveMod?.NexusUrl != null ? "Download from Nexus Mods" : "Download from Discord",
            NexusUrl        = effectiveMod?.NexusUrl,
            DiscordUrl      = _wikiExclusions.Contains(game.Name)
                              ? null
                              : effectiveMod?.DiscordUrl,
            NameUrl         = effectiveMod?.NameUrl,
            IsManuallyAdded = true,
            IsFavourite            = _favouriteGames.Contains(GameKey.FromCard(game.Name, "Manual").ToKey()),
            UseUeExtended          = useUeExt,
            IsNativeHdrGame        = isNativeHdr,
            IsManifestUeExtended   = useUeExt && !isNativeHdr,
            EngineIniProjectOverride = _manifest?.EngineIniPathOverrides?.TryGetValue(game.Name, out var eiOverride2) == true ? eiOverride2 : null,
            ExcludeFromUpdateAllReShade = IsUpdateAllExcludedReShade(game.Name, "Manual"),
            ExcludeFromUpdateAllRenoDx  = _gameNameService.UpdateAllExcludedRenoDx.Contains(GameKey.FromCard(game.Name, "Manual").ToKey()),
            ExcludeFromUpdateAllUl      = _gameNameService.UpdateAllExcludedUl.Contains(GameKey.FromCard(game.Name, "Manual").ToKey()),
            ExcludeFromUpdateAllRef     = _gameNameService.UpdateAllExcludedRef.Contains(GameKey.FromCard(game.Name, "Manual").ToKey()),
            ExcludeFromUpdateAllLuma    = _gameNameService.UpdateAllExcludedLuma.Contains(GameKey.FromCard(game.Name, "Manual").ToKey()),
            ShaderModeOverride     = _perGameShaderMode.TryGetValue(GameKey.FromCard(game.Name, "Manual").ToKey(), out var smO) ? smO : null,
            Is32Bit                = ResolveIs32Bit(game.Name, manualMachine, "Manual"),
            GraphicsApi            = DetectGraphicsApi(scanPath, engine, game.Name, "Manual"),
            DetectedApis           = _DetectAllApisForCard(scanPath, game.Name, "Manual"),
            VulkanRenderingPath    = _vulkanRenderingPaths.TryGetValue(GameKey.FromCard(game.Name, "Manual").ToKey(), out var vrpManual) ? vrpManual : "DirectX",
            LumaFeatureEnabled     = LumaFeatureEnabled,
            RsRecord        = rsRecManual,
            RsStatus        = rsRecManual != null ? GameStatus.Installed : GameStatus.NotInstalled,
            RsInstalledFile = rsRecManual?.InstalledAs,
            RsInstalledVersion = rsRecManual != null ? AuxInstallService.ReadInstalledVersion(rsRecManual.InstallPath, rsRecManual.InstalledAs) : null,
            IsREEngineGame     = engine == EngineType.REEngine,
        };

        card.IsDualApiGame = GraphicsApiDetector.IsDualApi(card.DetectedApis);

        // ── Emulator setup ────────────────────────────────────────────────────
        if (game.Name.Equals("Ryubing", StringComparison.OrdinalIgnoreCase))
        {
            card.IsEmulator = true;
            card.VulkanRenderingPath = "Vulkan"; // Force Vulkan ReShade
            if (_manifest?.EmulatorGames?.TryGetValue("Ryubing", out var emuConfig) == true)
            {
                card.EmulatorAddonNames = emuConfig.Addons;
                // Set up a synthetic Mod so the RenoDX row shows an install button
                card.Mod = new GameMod
                {
                    Name = "Ryubing (9 games)",
                    Maintainer = "Souperman9",
                    SnapshotUrl = "emulator-bundle", // Sentinel — triggers bundle install
                    Status = "✅",
                };

                // Detect if addons are already installed
                var deployPath = ModInstallService.GetAddonDeployPath(card.InstallPath);
                int foundCount = 0;
                foreach (var wikiName in emuConfig.Addons)
                {
                    var emuMod = _allMods.FirstOrDefault(m => m.Name.Equals(wikiName, StringComparison.OrdinalIgnoreCase));
                    if (emuMod?.SnapshotUrl == null) continue;
                    var fileName = Path.GetFileName(emuMod.SnapshotUrl);
                    if (File.Exists(Path.Combine(deployPath, fileName)) || File.Exists(Path.Combine(card.InstallPath, fileName)))
                        foundCount++;
                }
                if (foundCount > 0)
                {
                    card.Status = GameStatus.Installed;
                    card.InstalledAddonFileName = $"{foundCount} addons";
                }
            }
        }

        // For Vulkan games, RS is installed when reshade.ini exists in the game folder.
        if (card.RequiresVulkanInstall)
        {
            bool rsIniExists = File.Exists(Path.Combine(card.InstallPath, "reshade.ini"));
            card.RsStatus = rsIniExists ? GameStatus.Installed : GameStatus.NotInstalled;
            card.RsInstalledVersion = rsIniExists
                ? AuxInstallService.ReadInstalledVersion(VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName)
                : null;
        }

        // ReLimiter detection for manually added game
        if (!string.IsNullOrEmpty(card.InstallPath) && Directory.Exists(card.InstallPath))
        {
            var ulDeployPath = ModInstallService.GetAddonDeployPath(card.InstallPath);
            var ulFileName = GetUlFileName(card.Is32Bit);
            var legacyUlFileName = card.Is32Bit ? LegacyUltraLimiterFileName32 : LegacyUltraLimiterFileName;
            if (File.Exists(Path.Combine(ulDeployPath, ulFileName))
                || File.Exists(Path.Combine(card.InstallPath, ulFileName))
                || File.Exists(Path.Combine(ulDeployPath, legacyUlFileName))
                || File.Exists(Path.Combine(card.InstallPath, legacyUlFileName)))
            {
                card.UlStatus = GameStatus.Installed;
                card.UlInstalledFile = ulFileName;
                card.UlInstalledVersion = UlVersionForCard(card.GameName, card.Source, card.Is32Bit, card.InstallPath);
            }
        }

        // RE Framework record matching for manually added game
        if (card.IsREEngineGame)
        {
            var refRecords = _refService.GetRecords();
            var refRec = refRecords.FirstOrDefault(r =>
                r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                r.Store.Equals(game.Source ?? "", StringComparison.OrdinalIgnoreCase))
                ?? refRecords.FirstOrDefault(r =>
                    r.GameName.Equals(game.Name, StringComparison.OrdinalIgnoreCase) &&
                    r.InstallPath.Equals(scanPath, StringComparison.OrdinalIgnoreCase));
            if (refRec != null)
            {
                card.RefRecord = refRec;
                card.RefStatus = GameStatus.Installed;
                card.RefInstalledVersion = refRec.InstalledVersion;
            }
        }

        ApplyGyro4AllRecord(card, Gyro4AllSvc.GetRecords());
        card.AntiDeadzoneDll = Services.AntiDeadzoneService.Detect(card.InstallPath)?.Dll;

        // The ReShade, ReLimiter and Display Commander ⚙ buttons are greyed out until this ran. As in BuildCards: games
        // without DLSS never get it from ApplyDlssDetection. A few file checks, done before the game's page opens.
        card.RefreshBackupState();

        card.DispatcherQueue = DispatcherQueue;  // Set dispatcher for newly added card
        _allCards = _allCards.Append(card).OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase).ToList();
        SaveLibrary();
        _filterViewModel.SetAllCards(_allCards);
        _filterViewModel.ApplyFilter();
        _filterViewModel.UpdateCounts();
        ManualGameAdded?.Invoke(card); // the window opens the new game's page

        // Background scan for components not detected synchronously (DC, OptiScaler, DXVK, DLSS/Streamline)
        _ = Task.Run(() => ScanManualGameComponentsAsync(card));
    }

    [RelayCommand]
    public Task InstallModAsync(GameCardViewModel? card) => InstallModCoreAsync(card, offerDlssFix: true);

    internal async Task InstallModCoreAsync(GameCardViewModel? card, bool offerDlssFix)
    {
        // ── Emulator bundle install ───────────────────────────────────────────
        if (card != null && card.IsEmulator)
        {
            // Resolve addon names from manifest if not already set on the card
            if (card.EmulatorAddonNames == null || card.EmulatorAddonNames.Count == 0)
            {
                if (_manifest?.EmulatorGames?.TryGetValue("Ryubing", out var emuCfg) == true)
                    card.EmulatorAddonNames = emuCfg.Addons;
            }
            if (card.EmulatorAddonNames?.Count > 0)
            {
                await InstallEmulatorAddonsAsync(card);
                return;
            }
        }

        // Install invoked
        if (card?.Mod?.SnapshotUrl == null) return;

        // 32-bit toggle: swap URL before install, restore after
        string? originalSnapshotUrl = card.Mod.SnapshotUrl;
        bool swappedTo32 = card.Is32Bit && card.Mod.SnapshotUrl32 != null;
        if (swappedTo32)
            card.Mod.SnapshotUrl = card.Mod.SnapshotUrl32;
        if (string.IsNullOrEmpty(card.InstallPath))
        {
            card.ActionMessage = L("No install path — use 📁 to pick the game folder.");
            return;
        }

        // Check for manifest-driven install warning
        if (!await CheckInstallWarningAsync(card, "renodx"))
        {
            if (swappedTo32 && originalSnapshotUrl != null) card.Mod.SnapshotUrl = originalSnapshotUrl;
            return;
        }

        // Source engine mod: install dialog, no RHI DXVK, ReShade as d3d9.dll first
        if (card.Mod.IsGenericSource)
        {
            if (!await PrepareSourceInstallAsync(card))
            {
                if (swappedTo32 && originalSnapshotUrl != null) card.Mod.SnapshotUrl = originalSnapshotUrl;
                return;
            }
        }
        else if (!await EnsureReShadePrerequisiteAsync(card, m => card.ActionMessage = m))
        {
            if (swappedTo32 && originalSnapshotUrl != null) card.Mod.SnapshotUrl = originalSnapshotUrl;
            return;
        }

        // Bespoke pre-install dialog for Control Ultimate Edition. Keyed on the mod's addon, not the game
        // name, so every store's copy gets it (Epic detects the game as "Control").
        if (ControlUePostInstallService.IsControlAddon(card.Mod.AddonFileName ?? "")
            || string.Equals(card.GameName, ControlUePostInstallService.GameName, StringComparison.OrdinalIgnoreCase))
        {
            var controlOpts = await ControlUePostInstallService.ShowInstallDialogAsync(card.InstallPath);
            if (!controlOpts.Proceed)
            {
                if (swappedTo32 && originalSnapshotUrl != null) card.Mod.SnapshotUrl = originalSnapshotUrl;
                return;
            }
            // Store options so they can be passed to RunAsync after the mod installs
            _controlUeInstallOptions = controlOpts;
        }

        // Pre-install pop-up for Batman: Arkham City (boostedwarr's zip: helper, DLSS / FSR files, launcher settings)
        if (BatmanAcSetup.IsBatmanAcAddon(card.Mod.AddonFileName) && !await BatmanAcSetup.ShowInstallDialogAsync())
        {
            if (swappedTo32 && originalSnapshotUrl != null) card.Mod.SnapshotUrl = originalSnapshotUrl;
            return;
        }

        card.IsInstalling = true;
        card.ActionMessage = L("Starting download...");
        _crashReporter.Log($"[MainViewModel.InstallModAsync] Install started: {card.GameName} → {card.InstallPath}");
        try
        {
            var progress = new Progress<(string msg, double pct)>(p =>
            {
                card.ActionMessage   = p.msg;
                card.InstallProgress = p.pct;
            });
            // Source engine mod: get DXVK first, so a failed download stops here with nothing installed
            bool isSourceInstall = card.Mod.IsGenericSource;
            SourceSetupFiles? sourceFiles = null;
            if (isSourceInstall)
            {
                card.ActionMessage = L("Setting up DXVK...");
                sourceFiles = await StageSourceSetupAsync(card);
            }

            var record = await _installer.InstallAsync(card.Mod, card.InstallPath, progress, card.GameName, card.Source);

            // Source engine mod: DXVK proxy, reshade.ini lines, dxvk.conf, -insecure
            if (sourceFiles != null)
            {
                card.ActionMessage = L("Setting up DXVK...");
                try { await DeploySourceSetupAsync(card, sourceFiles); }
                catch when (card.InstalledRecord == null) // a reinstall keeps what was there
                {
                    UndoSourceInstall(card, record);
                    throw;
                }
                AddSourceLaunchArg(card);
            }

            // Preserve per-game Engine.ini toggle state from the previous record
            if (card.InstalledRecord != null)
            {
                record.EngineIniHdr = card.InstalledRecord.EngineIniHdr;
                record.EngineIniLut = card.InstalledRecord.EngineIniLut;
                _installer.SaveRecordPublic(record);
            }

            // Apply [renodx] Native HDR settings for UE-Extended games
            // Priority: DB entry (Method field) > manifest ueExtendedCompatibility > UE4/UE5 detection
            if (card.UseUeExtended)
            {
                bool isUe4 = card.EngineHint?.Contains("Unreal Engine 4") == true;

                // DB-driven configuration — only when dev-unlocked and source is not WikiOnly
                var dbEntry = !string.Equals(_settingsViewModel.RenoDxDbSource, "WikiOnly", StringComparison.OrdinalIgnoreCase)
                    ? GetDbUnrealEntry(card.GameName)
                    : null;

                if (dbEntry != null)
                {
                    // DB Method takes priority over engine-hint detection
                    (string Key, string Value)? upgradeOverride = null;
                    if (dbEntry.UpgradeIniKey != null && dbEntry.UpgradeIniValue != null)
                        upgradeOverride = (dbEntry.UpgradeIniKey, dbEntry.UpgradeIniValue);

                    AuxInstallService.ApplyRenoDxNativeHdrSettings(
                        card.InstallPath,
                        usesSdrPath: dbEntry.UsesSdrPath,
                        upgradeOverride: upgradeOverride);

                    // Apply all parsed DB upgrade / INI entries (including Proxy_Revert_State, Upgrade_UseSCRGB, etc.)
                    var parsedUpgrades = dbEntry.ParsedUpgrades;
                    if (parsedUpgrades.Count > 0)
                    {
                        var extraOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var (k, v) in parsedUpgrades)
                            extraOverrides[k] = v;
                        AuxInstallService.ApplyRenodxIniOverrides(card.InstallPath, extraOverrides, forceOverwrite: true);
                    }

                    _crashReporter.Log($"[MainViewModel.InstallModAsync] DB UEE config for '{card.GameName}': Method={dbEntry.Method}, SdrPath={dbEntry.UsesSdrPath}, Upgrades={parsedUpgrades.Count}");
                }
                else
                {
                    // Fallback: engine-hint detection (UE4 → SDR, UE5 → HDR)
                    AuxInstallService.ApplyRenoDxNativeHdrSettings(card.InstallPath, usesSdrPath: isUe4);
                }
            }

            // Pre-populate [renodx] key placeholders for generic UE/Unity addons (addon fills values on first launch)
            if (!card.UseUeExtended && card.EngineHint?.Contains("Unreal") == true)
                AuxInstallService.ApplyRenodxKeyPlaceholders(card.InstallPath, "Unreal");
            else if (!card.UseUeExtended && card.EngineHint?.Contains("Unity") == true)
            {
                AuxInstallService.ApplyRenodxKeyPlaceholders(card.InstallPath, "Unity");

                // Apply per-game DB upgrades on top of the placeholders
                {
                    var unityEntry = GetDbUnityEntry(card.GameName);
                    var upgrades   = unityEntry?.ParsedUpgrades;
                    if (upgrades?.Count > 0)
                    {
                        AuxInstallService.ApplyUnityRenodxUpgrades(card.InstallPath, upgrades);
                        _crashReporter.Log($"[MainViewModel.InstallModAsync] Unity DB upgrades applied for '{card.GameName}': {upgrades.Count} key(s)");
                    }
                }
            }

            // Apply per-game [renodx] INI overrides from manifest
            if (_manifest?.RenodxIniOverrides != null
                && _manifest.RenodxIniOverrides.TryGetValue(card.GameName, out var iniOverrides))
                AuxInstallService.ApplyRenodxIniOverrides(card.InstallPath, iniOverrides, forceOverwrite: true);

            // Deploy Engine.ini HDR settings for UE-Extended games
            // Priority: DB entry > manifest ueExtendedCompatibility > UE4/UE5 detection
            bool isUe4Game = card.EngineHint?.Contains("Unreal Engine 4") == true;
            var compatEntry = _manifestUeExtendedCompat.TryGetValue(card.GameName, out var ce) ? ce : null;

            // Resolve db entry once more (already looked up above, re-use for Engine.ini decision)
            var dbEntryForEngineIni = !string.Equals(_settingsViewModel.RenoDxDbSource, "WikiOnly", StringComparison.OrdinalIgnoreCase)
                ? GetDbUnrealEntry(card.GameName)
                : null;

            bool deployHdr;
            bool deployLut = compatEntry?.Lut ?? true; // compat overrides; else always true
            if (dbEntryForEngineIni != null)
                deployHdr = dbEntryForEngineIni.DeployEngineIniHdr; // DB Method="ini" → true, others → false
            else
                deployHdr = compatEntry?.Hdr ?? !isUe4Game;         // compat overrides; else UE4=false, UE5=true

            // Custom Engine.ini file overrides the standard HDR keys entirely — applied regardless of deployHdr
            string? engineIniFilename = null;
            _manifest?.EngineIniFiles?.TryGetValue(card.GameName, out engineIniFilename);

            if (card.UseUeExtended && !string.IsNullOrEmpty(engineIniFilename))
            {
                await AuxInstallService.ApplyEngineIniFromFileAsync(_http, engineIniFilename, card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source).ConfigureAwait(false);
                // Custom file manages Engine.ini — mark standard HDR/LUT as off so cog reflects reality
                record.EngineIniHdr = false;
                record.EngineIniLut = false;
                _installer.SaveRecordPublic(record);
            }
            else if (card.UseUeExtended && record.EngineIniHdr != false && deployHdr)
            {
                AuxInstallService.ApplyEngineIniHdrSettings(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);
            }
            else if (card.UseUeExtended && !deployHdr)
            {
                // HDR intentionally not deployed — record Off so cog dialog shows correctly
                record.EngineIniHdr = false;
                _installer.SaveRecordPublic(record);
            }

            // Deploy r.LUT.UpdateEveryFrame=1 (skip if user disabled, compat entry says no, or custom Engine.ini file is in use)
            if (card.EngineHint?.Contains("Unreal") == true && card.InstalledRecord?.EngineIniLut != false && deployLut
                && string.IsNullOrEmpty(engineIniFilename))
                AuxInstallService.ApplyEngineIniLutSetting(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);

            // ── Control Ultimate Edition special post-install ──────────────────
            if (ControlUePostInstallService.IsControlAddon(record.AddonFileName))
            {
                var controlOpts = _controlUeInstallOptions;
                _controlUeInstallOptions = null; // clear after use
                await ControlUePostInstallService.RunAsync(card.GameName, card.InstallPath, controlOpts).ConfigureAwait(false);

                // Rescan DLSS — nvngx_dlss.dll and nvngx_dlssd.dll were just deployed.
                // Update the card's detection result and rebuild the overrides panel so
                // the NVIDIA Profile section reflects the new DLLs immediately.
                try
                {
                    var dlssSvc = App.Services.GetRequiredService<IDlssStreamlineService>();
                    var detection = dlssSvc.Detect(card.InstallPath);
                    if (detection.HasAny)
                    {
                        dlssSvc.RecordDlssFound(card.GameName);
                        dlssSvc.RecordTrustedPath(card.GameName, detection);
                    }
                    // Apply detection to the live card on the UI thread, then rebuild the panel
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        var live = _allCards.FirstOrDefault(c =>
                            c.GameName.Equals(card.GameName, StringComparison.OrdinalIgnoreCase)
                            && c.Source == card.Source) ?? card;
                        live.DlssDetection = detection;
                        live.ApplyDlssDetection(detection);
                        live.RefreshDlssVersions(dlssSvc);
                        // PopulateDetailPanel updates the components panel (badges, mod rows).
                        // RequestOverridesPanelRebuild rebuilds the overrides panel which contains
                        // the NVIDIA Profile section (DLSS columns + driver settings).
                        RequestDetailPanelRebuild?.Invoke(live);
                        RequestOverridesPanelRebuild?.Invoke(live);
                    });
                }
                catch (Exception dlssEx)
                {
                    _crashReporter.Log($"[InstallModAsync] Control UE DLSS rescan failed — {dlssEx.Message}");
                }
            }

            // ── Batman: Arkham City (boostedwarr's zip): DLSS + AMD FSR files next to the mod's 64-bit helper ──
            if (BatmanAcSetup.IsBatmanAcAddon(record.AddonFileName))
            {
                var batStatus = await BatmanAcSetup.RunAsync(card.GameName, card.InstallPath).ConfigureAwait(false);
                try
                {
                    var dlssSvc = App.Services.GetRequiredService<IDlssStreamlineService>();
                    var detection = dlssSvc.Detect(card.InstallPath);
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        var live = _allCards.FirstOrDefault(c =>
                            c.GameName.Equals(card.GameName, StringComparison.OrdinalIgnoreCase)
                            && c.Source == card.Source) ?? card;
                        live.DlssDetection = detection;
                        live.ApplyDlssDetection(detection);
                        live.RefreshDlssVersions(dlssSvc);
                        RequestDetailPanelRebuild?.Invoke(live);
                        RequestOverridesPanelRebuild?.Invoke(live);
                    });
                }
                catch (Exception dlssEx)
                {
                    _crashReporter.Log($"[InstallModAsync] Batman: Arkham City DLSS rescan failed — {dlssEx.Message} ({batStatus})");
                }
            }

            var dlssFixWarning = offerDlssFix ? await EnsureAtomicHeartDlssFixAsync(card) : null;

            // Update only this card's observable properties in-place.
            // The card is already in DisplayedGames — WinUI bindings update the
            // card visually the moment each property changes. No collection
            // manipulation (Clear/Add) is needed, so the rest of the UI is untouched.
            DispatcherQueue?.TryEnqueue(() =>
            {
                card.InstalledRecord        = record;
                card.InstalledAddonFileName = record.AddonFileName;
                card.RdxInstalledVersion    = AuxInstallService.ReadInstalledVersion(record.InstallPath, record.AddonFileName);
                card.Status                 = GameStatus.Installed;
                if (dlssFixWarning != null)
                    card.FadeMessage(m => card.ActionMessage = m, dlssFixWarning, 12000);
                else if (ReplacedAddonMessage(record) is { } replacedNote)
                    card.FadeMessage(m => card.ActionMessage = m, replacedNote, 12000);
                else card.FadeMessage(m => card.ActionMessage = m, isSourceInstall
                    ? L("✅ Installed! Set High Dynamic Range to Full in the game's video settings.")
                    : L("✅ Installed! Press Home in-game to open ReShade."));
                _crashReporter.Log($"[MainViewModel.InstallModAsync] Install complete: {card.GameName} — {record.AddonFileName}");
                // Reset Nexus baseline so update indicator clears after install
                _nexusUpdateService.ResetBaseline(NexusUpdateService.Key(card));
                // Update the addon file cache so the next Refresh finds the installed file
                // instead of using the stale "no addon" entry from before the install.
                if (!string.IsNullOrEmpty(card.InstallPath))
                    _addonFileCache[card.InstallPath.ToLowerInvariant()] = record.AddonFileName;
                card.NotifyAll();
                SaveLibrary();
                // Recalculate counts only — do NOT call ApplyFilter() which
                // would Clear() + re-add every card and flash the whole UI.
                _filterViewModel.UpdateCounts();
                // Rebuild the detail panel directly — the game is already selected so
                // SelectionChanged won't fire, and NotifyAll() doesn't re-run the
                // imperative panel builders.
                RequestCardRebuild?.Invoke(card);
            });
        }
        catch (Exception ex)
        {
            DispatcherQueue?.TryEnqueue(() => card.ActionMessage = L("❌ Failed: {0}", ex.Message));
            _crashReporter.WriteCrashReport("InstallModAsync", ex, note: $"Game: {card.GameName}, Path: {card.InstallPath}");
        }
        finally
        {
            DispatcherQueue?.TryEnqueue(() =>
            {
                card.IsInstalling = false;
                // Restore original URL if we swapped to 32-bit for the install
                if (swappedTo32 && card.Mod != null && originalSnapshotUrl != null)
                    card.Mod.SnapshotUrl = originalSnapshotUrl;
            });
        }
    }

    [RelayCommand]
    public void UninstallMod(GameCardViewModel? card)
    {
        // ── Emulator bundle uninstall ─────────────────────────────────────────
        if (card != null && card.IsEmulator && card.EmulatorAddonNames?.Count > 0)
        {
            UninstallEmulatorAddons(card);
            return;
        }

        if (card?.InstalledRecord == null) return;
        _crashReporter.Log($"[MainViewModel.UninstallMod] Uninstalling: {card.GameName}");
        // "Download from Discord" that only came from the addon on disk (no wiki mod): work the mod out again after
        // removing it, instead of keeping the Discord button until RHI restarts
        bool discordOnlyFromDisk = card.Mod is { SnapshotUrl: null, NexusUrl: null } m
            && m.DiscordUrl == DiskAddonDiscordUrl && m.Status == "💬";
        // Source engine mod: the DXVK proxy setup goes with it (before the record's folder is forgotten)
        if (card.Mod?.IsGenericSource == true
            || AddonFileNames.SameAddon(card.InstalledRecord.AddonFileName, SourceEngineSetup.AddonName64)
            || AddonFileNames.SameAddon(card.InstalledRecord.AddonFileName, SourceEngineSetup.AddonName32))
            RemoveSourceSetup(card);
        _installer.Uninstall(card.InstalledRecord);
        card.InstalledRecord        = null;
        card.InstalledAddonFileName = null;
        card.RdxInstalledVersion    = null;
        card.Status                 = GameStatus.Available;
        card.ActionMessage          = L("✖ Mod removed.");
        card.FadeMessage(m => card.ActionMessage = m, card.ActionMessage);
        // Clear the addon file cache so the next Refresh doesn't think a file is still there.
        if (!string.IsNullOrEmpty(card.InstallPath))
            _addonFileCache[card.InstallPath.ToLowerInvariant()] = "";

        // Clean up UE-Extended auto-configured settings when uninstalling
        if (card.UseUeExtended && !string.IsNullOrEmpty(card.InstallPath))
        {
            AuxInstallService.RemoveRenoDxNativeHdrSettings(card.InstallPath);

            // If a custom Engine.ini file was used, remove its keys from the cached file
            string? engineIniFilename = null;
            _manifest?.EngineIniFiles?.TryGetValue(card.GameName, out engineIniFilename);
            if (!string.IsNullOrEmpty(engineIniFilename))
            {
                var cacheDir = RhiPaths.Combine("engine-files");
                var cachePath = Path.Combine(cacheDir, engineIniFilename);
                if (File.Exists(cachePath))
                {
                    var content = File.ReadAllText(cachePath);
                    var entries = AuxInstallService.ParseEngineIniEntries(content);
                    if (entries.Count > 0)
                        AuxInstallService.RemoveEngineIniCustomKeys(card.InstallPath,
                            entries.Select(e => e.Key), card.EngineIniProjectOverride, card.GameName, card.Source);
                }
            }

            AuxInstallService.RemoveEngineIniHdrSettings(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);
            AuxInstallService.RemoveEngineIniLutSetting(card.InstallPath, card.EngineIniProjectOverride, card.GameName, card.Source);
        }
        // Clean up [renodx] section for generic UE/Unity games to avoid stale values conflicting with a different addon
        else if (!string.IsNullOrEmpty(card.InstallPath)
                 && (card.EngineHint?.Contains("Unreal") == true || card.EngineHint?.Contains("Unity") == true))
        {
            AuxInstallService.RemoveRenoDxNativeHdrSettings(card.InstallPath);
        }

        if (discordOnlyFromDisk)
        {
            if (_wikiExclusions.Contains(card.GameName))
            {
                card.Mod            = null;
                card.IsExternalOnly = false;
                card.ExternalUrl    = "";
                card.ExternalLabel  = "";
                card.DiscordUrl     = null;
            }
            else ReResolveCardMod(card, applyUeExtended: true);
            card.NotifyAll();
            _crashReporter.Log($"[MainViewModel.UninstallMod] '{card.GameName}': worked out the mod again (was the Discord link for an unknown addon)");
        }

        SaveLibrary();
        _filterViewModel.UpdateCounts();
        RequestCardRebuild?.Invoke(card);
    }

    // ── ReLimiter commands ────────────────────────────────────────────────────
}
