using RenoDXCommander.Services;

namespace RenoDXCommander.Models;

// Game-name-keyed collections use composite key format: "GameName|Store"
// Legacy entries without "|" are migrated to "GameName|" (empty store) on load
// This enables multi-store support where the same game can exist on different storefronts.

public class SavedGameLibrary
{
    public DateTime LastScanned { get; set; }
    public List<SavedGame> Games { get; set; } = new();
    public Dictionary<string, bool> AddonScanCache { get; set; } = new();
    public HashSet<string> HiddenGames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> FavouriteGames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<SavedGame> ManualGames { get; set; } = new();
    /// <summary>Maps rootPath (lower) → engine type name ("Unreal", "Unity", etc.).</summary>
    public Dictionary<string, string> EngineTypeCache { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Maps rootPath (lower) → resolved install path after engine detection.</summary>
    public Dictionary<string, string> ResolvedPathCache { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Schema version for <see cref="ResolvedPathCache"/>; bumped when path-selection rules improve so stale paths re-scan once.</summary>
    public const int CurrentResolvedPathCacheVersion = 2;
    public int ResolvedPathCacheVersion { get; set; }
    /// <summary>Maps resolvedPath (lower) → addon filename on disk (empty string = none found).</summary>
    public Dictionary<string, string> AddonFileCache { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Maps resolvedPath (lower) → detected PE MachineType. Populated during game library scan, cleared on rescan.</summary>
    public Dictionary<string, MachineType> BitnessCache { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The game name that was selected when the app last closed, used to restore selection on next launch.</summary>
    public string? LastSelectedGame { get; set; }

    /// <summary>Game names that have DXVK enabled (per-game override toggle).</summary>
    public HashSet<string> DxvkEnabledGames { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Maps game name → installed DXVK version string (e.g. "v2.7.1"). Only present for games with DXVK installed.</summary>
    public Dictionary<string, string> DxvkInstalledVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Game names excluded from the DXVK portion of Update All.</summary>
    public HashSet<string> ExcludeFromUpdateAllDxvk { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Snapshot of per-game update-available statuses from the last session.
    /// Maps game name → component flags (e.g. "RS,UL" means ReShade and ReLimiter have updates).
    /// Restored during cache phase so update badges persist across restarts without re-checking.
    /// </summary>
    public Dictionary<string, string> UpdateAvailableSnapshot { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Cached DLSS/Streamline DLL paths per game. Maps game name → serialized detection paths.
    /// Avoids expensive recursive directory scans on subsequent launches.
    /// </summary>
    public Dictionary<string, DlssPathCache> DlssPathsCache { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Maps game name → installed ReShade version string. Cached from PE header reads to avoid repeat scanning on startup.</summary>
    public Dictionary<string, string>? RsInstalledVersions { get; set; }

    /// <summary>Maps game name → installed RenoDX version string. Cached from PE header reads to avoid repeat scanning on startup.</summary>
    public Dictionary<string, string>? RdxInstalledVersions { get; set; }

    /// <summary>
    /// Maps rootPath (lower) → folder fingerprint, for games whose engine was detected as Unknown.
    /// While the fingerprint matches, the Unknown result is reused instead of re-scanning the folder.
    /// </summary>
    public Dictionary<string, string> EngineFolderStamps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Stat-validated PE file version cache (path → length, mtime UTC ticks, version string).
    /// Avoids cold FileVersionInfo mappings on launch when DLLs haven't changed on disk.
    /// </summary>
    public Dictionary<string, CachedFileVersion>? FileVersionCache { get; set; }

    /// <summary>
    /// Maps game config lookup key → resolved AppData/Documents config root path (or null when absent).
    /// Reused during Phase 1 startup for non-selected games; Phase 2 refreshes any changed folders.
    /// </summary>
    public Dictionary<string, string?>? GameConfigRoots { get; set; }
}

/// <summary>Stat-validated cached PE file version entry.</summary>
public class CachedFileVersion
{
    public long Length { get; set; }
    public long LastWriteTicksUtc { get; set; }
    public string? Version { get; set; }
}

/// <summary>
/// Cached DLSS/Streamline DLL paths for a single game.
/// </summary>
public class DlssPathCache
{
    public string? DlssPath { get; set; }
    public string? DlssdPath { get; set; }
    public string? DlssgPath { get; set; }
    public string? DlssnrPath { get; set; }
    public string? StreamlineFolder { get; set; }
    public List<string>? StreamlineFiles { get; set; }

    // Original/default versions (from .original backup or initial detection)
    public string? OriginalDlssVersion { get; set; }
    public string? OriginalDlssdVersion { get; set; }
    public string? OriginalDlssgVersion { get; set; }
    public string? OriginalDlssnrVersion { get; set; }
    public string? OriginalStreamlineVersion { get; set; }
}
