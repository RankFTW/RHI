using System.Collections.Concurrent;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// Owns card building, game detection orchestration, and manifest application.
/// Extracted from MainViewModel per Requirement 1.6.
/// </summary>
public class GameInitializationService : IGameInitializationService
{
    private readonly IGameDetectionService _gameDetectionService;

    public GameInitializationService(IGameDetectionService gameDetectionService)
    {
        _gameDetectionService = gameDetectionService;
    }

    /// <summary>
    /// Detects games from all supported stores and deduplicates by name and install path.
    /// </summary>
    public async Task<List<DetectedGame>> DetectAllGamesDedupedAsync()
    {
        // Wrap each platform scan so that a failure in one does not abort others (Requirement 7.3).
        Task<List<DetectedGame>> SafeScan(Func<List<DetectedGame>> scan, string platform) =>
            Task.Run(() =>
            {
                try { return scan(); }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[GameInitializationService.DetectAllGamesDedupedAsync] {platform} scan failed — {ex.Message}");
                    return new List<DetectedGame>();
                }
            });

        var tasks = new[]
        {
            SafeScan(_gameDetectionService.FindSteamGames, "Steam"),
            SafeScan(_gameDetectionService.FindGogGames, "GOG"),
            SafeScan(_gameDetectionService.FindEpicGames, "Epic"),
            SafeScan(_gameDetectionService.FindEaGames, "EA"),
            SafeScan(_gameDetectionService.FindXboxGames, "Xbox"),
            SafeScan(_gameDetectionService.FindUbisoftGames, "Ubisoft"),
            SafeScan(_gameDetectionService.FindBattleNetGames, "Battle.net"),
            SafeScan(_gameDetectionService.FindRockstarGames, "Rockstar"),
        };
        var results = await Task.WhenAll(tasks);

        var all = results.SelectMany(r => r).ToList();

        // Step 1: deduplicate by normalized name + source (store).
        // Each store can only contribute one entry per game name. The same game
        // on different stores (Steam vs Xbox) has different Source values and
        // will appear separately — the platform icon distinguishes them.
        var deduped = all
            .GroupBy(g => (
                Name: _gameDetectionService.NormalizeName(g.Name),
                Source: (g.Source ?? "").ToLowerInvariant()))
            .Select(grp => grp.First())
            .ToList();

        // Step 2: deduplicate by install path alone.
        // DLC and expansions (e.g. X4 DLC, DOOM DLC) share the base game's install
        // folder but have different names. Collapse them to the shortest name, which
        // is typically the base game. Cross-platform installs survive because they
        // have different paths. Step 3, in the same pass: games in Steam folders
        // detected by other stores count as Steam's.
        var byPath = CollapseByFolder(deduped);

        // Permanently exclude specific non-game entries
        var permanentExclusions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Steamworks Common Redistributables",
            "QuickPasta",
            "Apple Music",
            "DSX",
            "PlayStation®VR2 App",
            "SteamVR",
            "Telegram Desktop",
            "Windows",
        };
        byPath = byPath.Where(g => !permanentExclusions.Contains(g.Name)).ToList();

        // Exclude system/OS paths
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows)
                         .TrimEnd('\\', '/').ToLowerInvariant();
        var sysRoot = (Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\WINDOWS")
                         .TrimEnd('\\', '/').ToLowerInvariant();
        byPath = byPath.Where(g =>
        {
            var p = g.InstallPath.TrimEnd('\\', '/').ToLowerInvariant();
            return p != winDir && p != sysRoot && !p.StartsWith(winDir + "\\");
        }).ToList();

        return byPath;
    }

    /// <summary>A folder as a comparison key: Ubisoft's registry has forward slashes ("C:/Games/X").</summary>
    private static string FolderKey(string? path) => (path ?? "").Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();

    private static bool IsSteamFolder(string folderKey) => folderKey.Contains(@"steamapps\common", StringComparison.Ordinal);

    private static bool IsSteamGame(DetectedGame g) => string.Equals(g.Source, "Steam", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// One game per install folder (the shortest name). Some EA/Ubisoft-published games have registry entries that
    /// cause them to be detected by those stores even when installed via Steam: a game in a Steam folder counts as
    /// Steam's, and takes the AppID and VAC flag from Steam's own entry when the other store's name won. An entry written
    /// with forward slashes never wins from Steam's: it used to be a game of its own, so the settings are saved under
    /// Steam's name.
    /// </summary>
    internal static List<DetectedGame> CollapseByFolder(IEnumerable<DetectedGame> games)
    {
        var result = new List<DetectedGame>();
        foreach (var grp in games.GroupBy(g => FolderKey(g.InstallPath)))
        {
            bool steamFolder = IsSteamFolder(grp.Key);
            bool hasSteamEntry = steamFolder && grp.Any(IsSteamGame);
            var winner = grp.Where(g => !hasSteamEntry || IsSteamGame(g) || !g.InstallPath.Contains('/'))
                .OrderBy(g => g.Name.Length).First();
            // Without an entry from Steam itself a forward-slash one keeps its store, and with it its settings
            if (steamFolder && !IsSteamGame(winner) && (hasSteamEntry || !winner.InstallPath.Contains('/')))
            {
                winner.Source = "Steam";
                var steam = grp.Where(g => g.SteamAppId != null).OrderBy(g => g.Name.Length).FirstOrDefault();
                if (winner.SteamAppId == null && steam != null)
                {
                    winner.SteamAppId = steam.SteamAppId;
                    winner.IsVacProtected = steam.IsVacProtected;
                }
            }
            result.Add(winner);
        }
        return result;
    }

    /// <summary>
    /// The startup merge: the store scan's games plus the saved ones it didn't find (a disconnected drive). A saved
    /// game is dropped when the scan has the same name from the same store, or the same folder from the same store
    /// (the store renamed it). Another store's saved entry for a game Steam lists in its own folder is dropped too:
    /// RHI used to list those twice. <paramref name="splitNames"/>: games the manifest makes out of one install, which share its folder.
    /// </summary>
    internal static List<DetectedGame> MergeSavedGames(List<DetectedGame> fresh, List<DetectedGame> saved,
        Func<string, string> normalizeName, IReadOnlySet<string> splitNames)
    {
        var found = fresh.Where(g => !string.IsNullOrEmpty(g.InstallPath)).ToList();
        var names = found.Select(g => (normalizeName(g.Name), (g.Source ?? "").ToLowerInvariant())).ToHashSet();
        var folders = found.Select(g => (FolderKey(g.InstallPath), (g.Source ?? "").ToLowerInvariant())).ToHashSet();
        return fresh.Concat(saved.Where(g =>
        {
            if (string.IsNullOrEmpty(g.InstallPath)) return true;
            var store = (g.Source ?? "").ToLowerInvariant();
            if (names.Contains((normalizeName(g.Name), store))) return false;
            var folder = FolderKey(g.InstallPath);
            bool listed = folders.Contains((folder, store)) || (IsSteamFolder(folder) && folders.Contains((folder, "steam")));
            if (splitNames.Contains(g.Name) || !listed) return true;
            CrashReporter.Log($"[GameInitializationService.MergeSavedGames] Saved game '{g.Name}' ({g.Source}) dropped: its folder is listed under another name or store now");
            return false;
        })).ToList();
    }

    // ── Manifest application ──────────────────────────────────────────────────

    /// <summary>
    /// Seeds the working sets with values from the remote manifest.
    /// Local user overrides always take priority.
    /// Must be called BEFORE BuildCards.
    /// </summary>
    public void ApplyManifest(
        RemoteManifest? manifest,
        IGameNameService gameNameService,
        IDllOverrideService dllOverrideService,
        HashSet<string> manifestNativeHdrGames,
        HashSet<string> manifestNoUeExtendedGames,
        HashSet<string> manifestBlacklist,
        List<string> manifestBlacklistPrefixes,
        HashSet<string> manifest32BitGames,
        HashSet<string> manifest64BitGames,
        Dictionary<string, string> manifestEngineOverrides,
        Dictionary<string, ManifestDllNames> manifestDllNameOverrides,
        HashSet<string> manifestWikiUnlinks,
        Dictionary<string, string> installPathOverrides,
        Func<string, string> normalizeForLookup,
        Dictionary<string, UeExtendedCompatEntry>? manifestUeExtendedCompat = null)
    {
        manifestNativeHdrGames.Clear();
        manifestNoUeExtendedGames.Clear();
        manifestWikiUnlinks.Clear();
        manifest32BitGames.Clear();
        manifest64BitGames.Clear();
        manifestEngineOverrides.Clear();
        manifestDllNameOverrides.Clear();

        dllOverrideService.ClearManifestOverrides();
        if (manifest == null) return;

        if (manifest.WikiNameOverrides != null)
        {
            foreach (var (key, value) in manifest.WikiNameOverrides)
            {
                // Always mark as manifest-origin so the UI hides it and saves exclude it
                gameNameService.MarkManifestNameMapping(key);
                if (!gameNameService.NameMappings.ContainsKey(key))
                    gameNameService.NameMappings[key] = value;
            }
        }

        if (manifest.UeExtendedGames != null)
            foreach (var game in manifest.UeExtendedGames)
                gameNameService.UeExtendedGames.Add(game);

        if (manifest.NativeHdrGames != null)
            foreach (var game in manifest.NativeHdrGames)
                manifestNativeHdrGames.Add(game);

        // ueExtendedCompatibility — highest priority UE-Extended config.
        // Entries also get added to manifestNativeHdrGames so isNativeHdr=true fires correctly
        // (toggle hidden, correct label, hasNamedMod bypass).
        if (manifest.UeExtendedCompatibility != null && manifestUeExtendedCompat != null)
        {
            manifestUeExtendedCompat.Clear();
            foreach (var (game, entry) in manifest.UeExtendedCompatibility)
            {
                manifestUeExtendedCompat[game] = entry;
                manifestNativeHdrGames.Add(game); // ensures isNativeHdr=true
            }
        }

        if (manifest.NoUeExtendedGames != null)
            foreach (var g in manifest.NoUeExtendedGames)
                manifestNoUeExtendedGames.Add(g);

        if (manifest.ThirtyTwoBitGames != null)
            foreach (var game in manifest.ThirtyTwoBitGames)
                manifest32BitGames.Add(game);

        if (manifest.SixtyFourBitGames != null)
            foreach (var game in manifest.SixtyFourBitGames)
                manifest64BitGames.Add(game);

        manifestBlacklist.Clear();
        if (manifest.Blacklist != null)
            foreach (var game in manifest.Blacklist)
                manifestBlacklist.Add(game);

        manifestBlacklistPrefixes.Clear();
        if (manifest.BlacklistPrefixes != null)
            foreach (var prefix in manifest.BlacklistPrefixes)
                manifestBlacklistPrefixes.Add(prefix);

        if (manifest.InstallPathOverrides != null)
            foreach (var (key, value) in manifest.InstallPathOverrides)
                installPathOverrides.TryAdd(key, value);

        // installPathMigrations wins over installPathOverrides for the same game (indexer, not
        // TryAdd, so the order the two fields are applied in doesn't matter).
        if (manifest.InstallPathMigrations != null)
            foreach (var (key, value) in manifest.InstallPathMigrations)
                installPathOverrides[key] = value;

        if (manifest.WikiUnlinks != null)
            foreach (var game in manifest.WikiUnlinks)
                manifestWikiUnlinks.Add(game);

        if (manifest.EngineOverrides != null)
            foreach (var (key, value) in manifest.EngineOverrides)
                manifestEngineOverrides[key] = value;

        if (manifest.DllNameOverrides != null)
            foreach (var (key, value) in manifest.DllNameOverrides)
                manifestDllNameOverrides[key] = value;

        if (manifest.DllNameOverrides != null)
        {
            var manifestKeys = new HashSet<string>(
                manifest.DllNameOverrides.Keys, StringComparer.OrdinalIgnoreCase);
            dllOverrideService.PruneOptOuts(manifestKeys, normalizeForLookup);
        }

        CrashReporter.Log($"[GameInitializationService.ApplyManifest] v{manifest.Version}, " +
            $"+{manifest.WikiNameOverrides?.Count ?? 0} name overrides, " +
            $"+{manifest.UeExtendedGames?.Count ?? 0} UE-Ext, " +
            $"+{manifest.NativeHdrGames?.Count ?? 0} NativeHDR, " +
            $"+{manifest.UeExtendedCompatibility?.Count ?? 0} UE-Compat, " +
            $"+{manifest.ThirtyTwoBitGames?.Count ?? 0} 32-bit, " +
            $"+{manifest.SixtyFourBitGames?.Count ?? 0} 64-bit, " +
            $"+{manifest.Blacklist?.Count ?? 0} blacklisted, " +
            $"+{manifest.InstallPathOverrides?.Count ?? 0} path overrides, " +
            $"+{manifest.InstallPathMigrations?.Count ?? 0} path migrations, " +
            $"+{manifest.WikiStatusOverrides?.Count ?? 0} status overrides, " +
            $"+{manifest.SnapshotOverrides?.Count ?? 0} snapshot overrides, " +
            $"+{manifest.WikiUnlinks?.Count ?? 0} wiki unlinks, " +
            $"+{manifest.EngineOverrides?.Count ?? 0} engine overrides, " +
            $"+{manifest.DllNameOverrides?.Count ?? 0} DLL name overrides");
    }

    /// <summary>
    /// Applies wiki status overrides from the remote manifest to the fetched mod list.
    /// </summary>
    public void ApplyManifestStatusOverrides(RemoteManifest? manifest, List<GameMod> allMods)
    {
        var overrides = manifest?.WikiStatusOverrides;
        if (overrides == null || overrides.Count == 0) return;

        foreach (var mod in allMods)
        {
            if (overrides.TryGetValue(mod.Name, out var status))
                mod.Status = status;
        }
    }

    /// <summary>
    /// Applies manifest-driven card overrides AFTER the hardcoded ApplyCardOverrides pass.
    /// </summary>
    public static void ApplyManifestCardOverrides(RemoteManifest? manifest, List<GameCardViewModel> cards)
    {
        if (manifest == null) return;

        if (manifest.GameNotes != null)
        {
            foreach (var card in cards)
            {
                if (!manifest.GameNotes.TryGetValue(card.GameName, out var noteEntry)) continue;
                if (!string.IsNullOrWhiteSpace(noteEntry.Notes))
                    card.Notes = noteEntry.Notes;
                if (!string.IsNullOrEmpty(noteEntry.NotesUrl) && string.IsNullOrEmpty(card.NotesUrl))
                {
                    card.NotesUrl      = noteEntry.NotesUrl;
                    card.NotesUrlLabel = noteEntry.NotesUrlLabel;
                }
            }
        }

        if (manifest.ForceExternalOnly != null)
        {
            foreach (var card in cards)
            {
                if (!manifest.ForceExternalOnly.TryGetValue(card.GameName, out var ext)) continue;
                // Always apply manifest URL/label — even if already external-only from wiki matching,
                // the manifest entry should override the default Discord fallback.
                if (card.Mod != null)
                    card.Mod.SnapshotUrl = null;
                card.IsExternalOnly = true;
                card.ExternalUrl    = ext.Url ?? "https://discord.gg/gF4GRJWZ2A";
                card.ExternalLabel  = ext.Label ?? "Download from Discord";
                // Set WikiStatus based on the actual download source
                bool isNexus = ext.Url != null && ext.Url.Contains("nexusmods", StringComparison.OrdinalIgnoreCase);
                card.WikiStatus     = isNexus ? "🌐" : "💬";
                // Clear DiscordUrl if the manifest points to a non-Discord source,
                // so the Discord badge doesn't show when the download is from Nexus etc.
                if (ext.Url != null && !ext.Url.Contains("discord", StringComparison.OrdinalIgnoreCase))
                    card.DiscordUrl = null;
            }
        }

        if (manifest.LumaGameNotes != null)
        {
            foreach (var card in cards)
            {
                if (!manifest.LumaGameNotes.TryGetValue(card.GameName, out var lumaNote)) continue;
                if (!string.IsNullOrWhiteSpace(lumaNote.Notes))
                    card.LumaNotes = lumaNote.Notes;
                if (!string.IsNullOrEmpty(lumaNote.NotesUrl))
                {
                    card.LumaNotesUrl      = lumaNote.NotesUrl;
                    card.LumaNotesUrlLabel = lumaNote.NotesUrlLabel;
                }
            }
        }

        if (manifest.AuthorOverrides != null)
        {
            foreach (var card in cards)
            {
                if (!manifest.AuthorOverrides.TryGetValue(card.GameName, out var author)) continue;
                if (string.IsNullOrWhiteSpace(card.Maintainer))
                    card.Maintainer = author;
            }
        }

        // ── DXVK blacklist and API override flags ────────────────────────────
        if (manifest.DxvkBlacklist != null && manifest.DxvkBlacklist.Count > 0)
        {
            var blacklistSet = new HashSet<string>(manifest.DxvkBlacklist, StringComparer.OrdinalIgnoreCase);
            foreach (var card in cards)
            {
                card.IsDxvkBlacklisted = blacklistSet.Contains(card.GameName);
            }
        }

        if (manifest.DxvkApiOverrides != null && manifest.DxvkApiOverrides.Count > 0)
        {
            foreach (var card in cards)
            {
                card.HasDxvkApiOverride = manifest.DxvkApiOverrides.ContainsKey(card.GameName);
            }
        }
    }

    /// <summary>
    /// Applies hardcoded per-game card overrides after BuildCards completes.
    /// </summary>
    public static void ApplyCardOverrides(List<GameCardViewModel> cards)
    {
        var overrides = new Dictionary<string, CardOverride>(StringComparer.OrdinalIgnoreCase)
        {
            ["Dishonored"] = new CardOverride(
                Notes: "ℹ️ This game has both 32-bit and 64-bit RenoDX builds.\n\n" +
                       "• 64-bit (default) — for the Microsoft Store and Epic Games Store versions.\n" +
                       "• 32-bit — for the Steam version. Enable 32-bit mode in 🎯 Overrides to use this.",
                DiscordUrl: null, ForceDiscord: false),
        };

        foreach (var card in cards)
        {
            if (!overrides.TryGetValue(card.GameName, out var ov)) continue;

            if (ov.ForceDiscord)
            {
                if (card.Mod != null)
                    card.Mod.SnapshotUrl = null;
                card.IsExternalOnly  = true;
                card.ExternalUrl     = ov.DiscordUrl ?? "https://discord.gg/gF4GRJWZ2A";
                card.ExternalLabel   = "Download from Discord";
                card.DiscordUrl      = ov.DiscordUrl ?? "https://discord.gg/gF4GRJWZ2A";
                card.WikiStatus      = "💬";
            }

            if (!string.IsNullOrEmpty(ov.Notes))
                card.Notes = ov.Notes;

            if (!string.IsNullOrEmpty(ov.NameUrl))
                card.NameUrl = ov.NameUrl;

            if (!string.IsNullOrEmpty(ov.NotesUrl))
            {
                card.NotesUrl      = ov.NotesUrl;
                card.NotesUrlLabel = ov.NotesUrlLabel;
            }
        }
    }

    private record CardOverride(
        string? Notes,
        string? DiscordUrl,
        bool ForceDiscord,
        string? NameUrl       = null,
        string? NotesUrl      = null,
        string? NotesUrlLabel = null);
}
