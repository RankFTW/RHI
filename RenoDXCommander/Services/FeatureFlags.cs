// FeatureFlags.cs — Manifest-driven feature flag system.
// Each flag is enabled when either:
//   (a) DevUnlockService.IsUnlocked (local unlock.txt for dev preview), OR
//   (b) The manifest sets the flag to true (remote release without an app update).
//
// Usage:  if (FeatureFlags.DlssNr)  { ... }
// To ungate a feature globally: set the corresponding field in manifest.json featureFlags.

using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public static class FeatureFlags
{
    private static ManifestFeatureFlags? _manifestFlags;

    /// <summary>
    /// Called once when the manifest is fetched. Stores the manifest feature flags
    /// so they can supplement DevUnlockService.IsUnlocked checks at runtime.
    /// Safe to call multiple times (latest manifest always wins).
    /// </summary>
    public static void ApplyManifest(ManifestFeatureFlags? flags)
    {
        _manifestFlags = flags;
    }

    // ── Per-feature properties ────────────────────────────────────────────────

    /// <summary>DLSS Neural Rendering column and preset support.</summary>
    public static bool DlssNr
        => DevUnlockService.IsUnlocked || _manifestFlags?.DlssNr == true;

    /// <summary>Nexus Mods personal API key integration (RenoDX, Luma and Recommended Mods direct downloads). On by default unless explicitly disabled in manifest.</summary>
    public static bool NexusMods
        => DevUnlockService.IsUnlocked || _manifestFlags?.NexusMods != false;

    /// <summary>Resolution auto-toggle feature (Settings card + per-game toggle).</summary>
    public static bool ResolutionControl => true;

    /// <summary>
    /// HSF row in Extras › MFG Unlocks. Off for users until HSF's GitHub repo is public (the download
    /// needs repo access until then); turned on for everyone with "hsf": true in the manifest.
    /// </summary>
    public static bool Hsf
        => DevUnlockService.IsUnlocked || _manifestFlags?.Hsf == true;

    /// <summary>ANR FG preset in the OptiScaler ⚙. Turned on for everyone with "anrFg": true in the manifest.</summary>
    public static bool AnrFg
        => DevUnlockService.IsUnlocked || _manifestFlags?.AnrFg == true;

    /// <summary>
    /// Settings › Components › Luma (standalone Luma: Install ReShade with Luma, Luma menu key). Turned on for everyone
    /// with "lumaStandalone": true once Luma's releases are standalone. Installs follow each archive's format regardless.
    /// </summary>
    public static bool LumaStandalone
        => DevUnlockService.IsUnlocked || _manifestFlags?.LumaStandalone == true;

    /// <summary>
    /// Neural Rendering method "DLSS5 Tool + DX11 Bridge". Retired 1 Dec 2026 (GITC Uplift does the same in DX11 / Vulkan
    /// games with DLSS, and the Bridge stopped getting releases); "dx11Bridge": true in the manifest brings it back for
    /// new installs. Games that have it always see it, so it can be removed. Not affected by unlock.txt.
    /// </summary>
    public static bool Dx11Bridge => _manifestFlags?.Dx11Bridge == true;

    /// <summary>Experimental section item ids ("urti").</summary>
    public const string ExperimentalUrti = "urti";
    public const string ExperimentalCrcgi = "crcgi";
    public const string ExperimentalFrameWarp = "framewarp";
    public const string ExperimentalReflex2Warp = "reflex2warp";
    public const string ExperimentalZeroHook = "zerohook";
    /// <summary>Top bar UPM (Ultra+ Manager) item (MainWindow.Upm.cs).</summary>
    public const string ExperimentalUpm = "upm";
    /// <summary>Top bar Starlit Observatory item (MainWindow.StarlitObservatory.cs).</summary>
    public const string ExperimentalStarlitObservatory = "starlit-observatory";

    /// <summary>
    /// An Experimental item the manifest took out ("experimentalHidden": ["urti"]): not offered for new installs, but
    /// still shown where it's installed so it can be removed. unlock.txt shows hidden items (for testing before release).
    /// </summary>
    public static bool IsExperimentalHidden(string id)
        => !DevUnlockService.IsUnlocked && _manifestFlags?.ExperimentalHidden?.Any(x => string.Equals(x?.Trim(), id, StringComparison.OrdinalIgnoreCase)) == true;
}
