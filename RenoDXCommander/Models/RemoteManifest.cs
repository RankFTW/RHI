using System.Text.Json.Serialization;

namespace RenoDXCommander.Models;

public class RemoteManifest
{
    [JsonPropertyName("version")]
    public int Version { get; set; }

    [JsonPropertyName("wikiNameOverrides")]
    public Dictionary<string, string>? WikiNameOverrides { get; set; }

    [JsonPropertyName("lumaNameOverrides")]
    public Dictionary<string, string>? LumaNameOverrides { get; set; }

    [JsonPropertyName("ueExtendedGames")]
    public List<string>? UeExtendedGames { get; set; }

    [JsonPropertyName("nativeHdrGames")]
    public List<string>? NativeHdrGames { get; set; }

    /// <summary>
    /// Games that should NOT default to UE-Extended (opt-out from the new default).
    /// Useful for games where the standard generic UE addon works better.
    /// Key = game name. Presence in this list forces the standard generic addon.
    /// </summary>
    [JsonPropertyName("noUeExtendedGames")]
    public List<string>? NoUeExtendedGames { get; set; }

    [JsonPropertyName("engineIniPathOverrides")]
    public Dictionary<string, string>? EngineIniPathOverrides { get; set; }

    [JsonPropertyName("engineHintOverrides")]
    public Dictionary<string, string>? EngineHintOverrides { get; set; }

    [JsonPropertyName("emulatorGames")]
    public Dictionary<string, EmulatorConfig>? EmulatorGames { get; set; }

    [JsonPropertyName("blacklist")]
    public List<string>? Blacklist { get; set; }

    /// <summary>
    /// Prefix-based blacklist. Any game whose name starts with one of these strings
    /// (case-insensitive) is excluded. Avoids needing individual entries for things like
    /// "Battle.net.12345", "Battle.net.67890", etc. — just add "Battle.net." here.
    /// </summary>
    [JsonPropertyName("blacklistPrefixes")]
    public List<string>? BlacklistPrefixes { get; set; }

    [JsonPropertyName("thirtyTwoBitGames")]
    public List<string>? ThirtyTwoBitGames { get; set; }

    [JsonPropertyName("sixtyFourBitGames")]
    public List<string>? SixtyFourBitGames { get; set; }

    [JsonPropertyName("gameNotes")]
    public Dictionary<string, GameNoteEntry>? GameNotes { get; set; }

    [JsonPropertyName("forceExternalOnly")]
    public Dictionary<string, ForceExternalEntry>? ForceExternalOnly { get; set; }

    [JsonPropertyName("installPathOverrides")]
    public Dictionary<string, string>? InstallPathOverrides { get; set; }

    /// <summary>
    /// Same format as <see cref="InstallPathOverrides"/> (game → subpath, pipe-separated candidates),
    /// for games whose install folder RHI moves: an entry here wins over installPathOverrides, and RHI
    /// moves the game's existing installs from the old folder to the new one. Older app versions
    /// ignore this field, so they keep using the old folder instead of switching without moving.
    /// </summary>
    [JsonPropertyName("installPathMigrations")]
    public Dictionary<string, string>? InstallPathMigrations { get; set; }

    [JsonPropertyName("wikiStatusOverrides")]
    public Dictionary<string, string>? WikiStatusOverrides { get; set; }

    /// <summary>
    /// Per-game snapshot URL overrides. When a game's matched mod has no SnapshotUrl
    /// (or the wiki parser fails to capture it), this provides a direct download URL.
    /// Key = game name, Value = direct addon download URL.
    /// </summary>
    [JsonPropertyName("snapshotOverrides")]
    public Dictionary<string, string>? SnapshotOverrides { get; set; }


    /// <summary>
    /// Games that require dgVoodoo2 for Luma installation (DX9 games needing a DX11 translation layer).
    /// When a game is in this list, RHI deploys D3D9.dll + dgVoodoo.conf alongside Luma.
    /// </summary>
    [JsonPropertyName("lumaRequiresDgVoodoo")]
    public List<string>? LumaRequiresDgVoodoo { get; set; }

    /// <summary>
    /// dgVoodoo2 version → download URL mapping. First entry = default version to use.
    /// Keyed by version string (e.g. "2.87.3").
    /// </summary>
    [JsonPropertyName("dgVoodooVersions")]
    public Dictionary<string, string>? DgVoodooVersions { get; set; }

    /// <summary>
    /// Custom notes for games in Luma mode (shown in the info dialog when Luma is active).
    /// Supplements or replaces wiki-provided LumaMod notes.
    /// </summary>
    [JsonPropertyName("lumaGameNotes")]
    public Dictionary<string, GameNoteEntry>? LumaGameNotes { get; set; }

    /// <summary>
    /// Extra Luma mods not yet listed on the Luma Framework wiki (e.g. third-party Nexus Mods
    /// releases). Merged after wiki and GitHub release mods — wiki/release entries always win
    /// on conflict so a game transitions cleanly once added to the wiki.
    /// Key = game name.
    /// </summary>
    [JsonPropertyName("lumaExtraMods")]
    public Dictionary<string, LumaExtraModEntry>? LumaExtraMods { get; set; }

    /// <summary>
    /// Games in this list are unlinked from any fuzzy wiki match.
    /// They will fall through to the generic engine addon (Unreal or Unity)
    /// instead of being incorrectly associated with a named wiki mod.
    /// </summary>
    [JsonPropertyName("wikiUnlinks")]
    public List<string>? WikiUnlinks { get; set; }

    /// <summary>
    /// Games whose launcher checks file hashes (Wuthering Waves): RTX Encore installs keep the game's own
    /// Intel XeSS / XeLL DLLs instead of replacing them with XeSS SDK 3.0.2. The user's ⚙ choice wins.
    /// </summary>
    [JsonPropertyName("encoreKeepGameIntelFiles")]
    public List<string>? EncoreKeepGameIntelFiles { get; set; }

    /// <summary>
    /// Per-game engine overrides. Allows the manifest to force a specific engine label
    /// for a game, overriding auto-detection.
    /// 
    /// Special values that affect filtering and mod behaviour:
    ///   "Unreal"         → treated as Unreal Engine 4/5 (filters into Unreal, eligible for UE-Extended)
    ///   "Unreal (Legacy)"→ treated as Unreal Engine 3 (filters into Unreal)
    ///   "Unity"          → treated as Unity (filters into Unity, eligible for generic Unity addon)
    /// 
    /// Any other string (e.g. "Silk", "Source 2", "Creation Engine") is stored as-is and
    /// displayed in the engine badge. The game filters into Other, not Unreal or Unity.
    /// Key = game name, Value = engine label string.
    /// </summary>
    [JsonPropertyName("engineOverrides")]
    public Dictionary<string, string>? EngineOverrides { get; set; }

    /// <summary>
    /// Per-game DLL filename overrides. Allows the manifest to remotely set the filename
    /// that ReShade and Display Commander are installed as for specific games.
    /// Key = game name, Value = object with "reshade" and/or "dc" filename strings.
    /// Either field may be empty/null — an empty string means that file keeps its default name.
    /// Example: "Mirror's Edge": { "reshade": "d3d9.dll", "dc": "winmm.dll" }
    /// </summary>
    [JsonPropertyName("dllNameOverrides")]
    public Dictionary<string, ManifestDllNames>? DllNameOverrides { get; set; }

    /// <summary>
    /// Per-game RTX Encore DLL name to recommend in its name picker (e.g. "Euro Truck Simulator 2": "winmm.dll").
    /// Only a recommendation: nothing is renamed. Kept out of <see cref="DllNameOverrides"/>, which also turns on
    /// the game's DLL override and locks ReShade's name. Values not in RtxEncoreService.KnownProxyNames are ignored.
    /// </summary>
    [JsonPropertyName("rtxEncoreDllNames")]
    public Dictionary<string, string>? RtxEncoreDllNames { get; set; }

    /// <summary>
    /// Per-game graphics API overrides. Allows the manifest to force a specific
    /// graphics API badge for games where auto-detection fails (e.g. games that
    /// load DirectX entirely at runtime with no static PE imports).
    /// Key = game name, Value = API string or comma-separated list.
    /// Single: "DX12", "Vulkan", "OpenGL"
    /// Multi:  "DX12, VLK" (marks the game as dual-API)
    /// Valid tokens: DirectDraw (DDraw, D3DIM, D3DIMM, D3DIM700 or DX/D3D 1–3, 5–7),
    /// Glide (Glide2x, Glide3x), DX8 (D3D8), DX9–DX12, Vulkan (VLK), OpenGL (OGL).
    /// </summary>
    [JsonPropertyName("graphicsApiOverrides")]
    public Dictionary<string, string>? GraphicsApiOverrides { get; set; }

    /// <summary>
    /// Maps game name → relative path (from game root) containing DLSS/Streamline DLLs.
    /// Used when DLLs are buried in a non-standard location that the recursive scan
    /// would either miss or be too slow to reach.
    /// Example: "The Sinking City 2": "Engine\\Plugins\\FrogwaresPlugins\\...\\Win64"
    /// The path is combined with game.InstallPath to get the absolute search folder.
    /// </summary>
    [JsonPropertyName("dlssPathOverrides")]
    public Dictionary<string, string>? DlssPathOverrides { get; set; }

    /// <summary>
    /// Maps game name → relative path (from game root) containing Streamline DLLs (sl.common.dll etc.).
    /// Companion to <see cref="DlssPathOverrides"/> for games where Streamline lives in a separate deep path.
    /// </summary>
    [JsonPropertyName("streamlinePathOverrides")]
    public Dictionary<string, string>? StreamlinePathOverrides { get; set; }

    /// <summary>
    /// Author donation URLs keyed by display name.
    /// Merged into the hardcoded dictionary at startup — manifest entries
    /// take priority so links can be added/updated without a new build.
    /// </summary>
    [JsonPropertyName("donationUrls")]
    public Dictionary<string, string>? DonationUrls { get; set; }

    /// <summary>
    /// Author Patreon URLs keyed by display name, shown beside the Ko-fi link from
    /// <see cref="DonationUrls"/> (a separate field so older versions still read donationUrls).
    /// </summary>
    [JsonPropertyName("patreonUrls")]
    public Dictionary<string, string>? PatreonUrls { get; set; }

    /// <summary>
    /// What each author is known for, keyed by display name.
    /// Shown in the Donate dialog alongside the author name and Ko-fi link.
    /// Can be updated from the manifest without a new build.
    /// Example: { "ShortFuse": "RenoDX, RenoDX mods" }
    /// </summary>
    [JsonPropertyName("authorRoles")]
    public Dictionary<string, string>? AuthorRoles { get; set; }

    /// <summary>
    /// Games that require ReShade to be symlinked into a GAC (Global Assembly Cache)
    /// directory instead of the game folder. Used for XNA Framework games like Terraria
    /// where the graphics DLL is loaded from a system directory.
    /// Key = game name, Value = the GAC directory path where symlinks should be created.
    /// The reshade.ini will have [INSTALL] BasePath set to the game's install directory.
    /// Requires admin privileges for symlink creation.
    /// </summary>
    [JsonPropertyName("gacSymlinkGames")]
    public Dictionary<string, string>? GacSymlinkGames { get; set; }

    /// <summary>
    /// Author display-name overrides keyed by wiki maintainer handle.
    /// Merged into the hardcoded dictionary at startup.
    /// Example: { "oopydoopy": "Jon" }
    /// </summary>
    [JsonPropertyName("authorDisplayNames")]
    public Dictionary<string, string>? AuthorDisplayNames { get; set; }

    /// <summary>
    /// Per-game Nexus Mods URL overrides. When automatic name matching fails,
    /// this provides a direct mapping from game name to Nexus Mods page URL.
    /// Key = game name, Value = Nexus Mods URL string.
    /// </summary>
    [JsonPropertyName("nexusUrlOverrides")]
    public Dictionary<string, string>? NexusUrlOverrides { get; set; }

    /// <summary>
    /// Per-game Steam AppID overrides. When automatic AppID resolution fails,
    /// this provides a direct mapping from game name to Steam AppID.
    /// Key = game name, Value = integer Steam AppID.
    /// </summary>
    [JsonPropertyName("steamAppIdOverrides")]
    public Dictionary<string, int>? SteamAppIdOverrides { get; set; }

    /// <summary>
    /// Per-game PCGW URL overrides. When automatic PCGW resolution fails or
    /// resolves incorrectly, this provides a direct mapping from game name to
    /// the correct PCGamingWiki page URL.
    /// Key = game name, Value = PCGW URL string.
    /// </summary>
    [JsonPropertyName("pcgwUrlOverrides")]
    public Dictionary<string, string>? PcgwUrlOverrides { get; set; }

    /// <summary>
    /// When true, PCGW links resolve via the appid.php redirect instead of OpenSearch.
    /// Flip to true in the manifest once PCGamingWiki's appid.php endpoint is restored.
    /// </summary>
    [JsonPropertyName("pcgwUseAppId")]
    public bool PcgwUseAppId { get; set; }

    /// <summary>
    /// Cache version for PCGW URL resolution. When bumped in the manifest, all clients
    /// wipe their local pcgw_url_cache.json on next launch and re-resolve from scratch.
    /// Increment this alongside pcgwUseAppId changes to force a clean re-resolve.
    /// </summary>
    [JsonPropertyName("pcgwUrlCacheVersion")]
    public int PcgwUrlCacheVersion { get; set; }

    /// <summary>
    /// Per-game ultrawide fix URL overrides. Highest priority in the UW Fix resolution chain.
    /// Key = game name, Value = URL to the ultrawide fix page.
    /// </summary>
    [JsonPropertyName("uwFixUrlOverrides")]
    public Dictionary<string, string>? UwFixUrlOverrides { get; set; }

    /// <summary>
    /// Per-game Ultra+ URL overrides. Highest priority in the Ultra+ resolution chain.
    /// Key = game name, Value = URL to the Ultra+ page.
    /// </summary>
    [JsonPropertyName("ultraPlusUrlOverrides")]
    public Dictionary<string, string>? UltraPlusUrlOverrides { get; set; }

    /// <summary>
    /// Per-game author overrides. Sets the mod author for games that have no wiki entry
    /// but have a known mod author (e.g. mods distributed via Discord or Nexus only).
    /// The author name is displayed as a badge with a donation link if available.
    /// Key = game name, Value = author display name (or "&amp;"-separated for multiple).
    /// </summary>
    [JsonPropertyName("authorOverrides")]
    public Dictionary<string, string>? AuthorOverrides { get; set; }

    /// <summary>
    /// RE Engine games that require the pd-upscaler branch of REFramework when
    /// OptiScaler is installed. The pd-upscaler build resolves compatibility
    /// issues between standard REFramework and OptiScaler on these titles.
    /// Key = game name (as detected by RHI), Value = nightly.link artifact name
    /// (e.g. "RE2", "RE3", "RE4", "RE7", "RE8").
    /// </summary>
    [JsonPropertyName("pdUpscalerGames")]
    public Dictionary<string, string>? PdUpscalerGames { get; set; }

    /// <summary>
    /// Per-game info entries for ReShade addon. Uses the same schema as GameNoteEntry.
    /// Key = game name, Value = GameNoteEntry with notes, notesUrl, notesUrlLabel.
    /// </summary>
    [JsonPropertyName("reshadeGameInfo")]
    public Dictionary<string, GameNoteEntry>? ReshadeGameInfo { get; set; }

    /// <summary>
    /// Per-game info entries for ReLimiter addon.
    /// Key = game name, Value = GameNoteEntry with notes, notesUrl, notesUrlLabel.
    /// </summary>
    [JsonPropertyName("relimiterGameInfo")]
    public Dictionary<string, GameNoteEntry>? RelimiterGameInfo { get; set; }

    /// <summary>
    /// Per-game info entries for Display Commander addon.
    /// Key = game name, Value = GameNoteEntry with notes, notesUrl, notesUrlLabel.
    /// </summary>
    [JsonPropertyName("displayCommanderGameInfo")]
    public Dictionary<string, GameNoteEntry>? DisplayCommanderGameInfo { get; set; }

    /// <summary>
    /// Per-game info entries for RE Framework addon.
    /// Key = game name, Value = GameNoteEntry with notes, notesUrl, notesUrlLabel.
    /// </summary>
    [JsonPropertyName("reframeworkGameInfo")]
    public Dictionary<string, GameNoteEntry>? ReframeworkGameInfo { get; set; }

    /// <summary>
    /// Per-game info entries for OptiScaler addon.
    /// Key = game name, Value = GameNoteEntry with notes, notesUrl, notesUrlLabel.
    /// </summary>
    [JsonPropertyName("optiScalerGameInfo")]
    public Dictionary<string, GameNoteEntry>? OptiScalerGameInfo { get; set; }

    /// <summary>
    /// Per-game info entries for Luma addon.
    /// Key = game name, Value = GameNoteEntry with notes, notesUrl, notesUrlLabel.
    /// </summary>
    [JsonPropertyName("lumaGameInfo")]
    public Dictionary<string, GameNoteEntry>? LumaGameInfo { get; set; }

    /// <summary>
    /// Maps game names (as detected by RHI) to the corresponding game name used
    /// in the OptiScaler wiki compatibility list. Used when the wiki uses a different
    /// name than what RHI detects.
    /// Key = game name (RHI), Value = wiki game name.
    /// </summary>
    [JsonPropertyName("optiScalerWikiNames")]
    public Dictionary<string, string>? OptiScalerWikiNames { get; set; }

    /// <summary>
    /// Games where the DXVK toggle is blocked (anti-cheat, known incompatible).
    /// </summary>
    [JsonPropertyName("dxvkBlacklist")]
    public List<string>? DxvkBlacklist { get; set; }

    /// <summary>
    /// Per-game DXVK notes displayed in the DXVK Info dialog.
    /// </summary>
    [JsonPropertyName("dxvkGameNotes")]
    public Dictionary<string, GameNoteEntry>? DxvkGameNotes { get; set; }

    /// <summary>
    /// Per-game DirectX API overrides for DXVK DLL selection.
    /// Key = game name, Value = "DX8", "DX9", "DX10", or "DX11".
    /// </summary>
    [JsonPropertyName("dxvkApiOverrides")]
    public Dictionary<string, string>? DxvkApiOverrides { get; set; }

    /// <summary>
    /// Games known to not have DLSS/Streamline DLLs. Skips the expensive recursive
    /// directory scan during BuildCards for these games.
    /// </summary>
    [JsonPropertyName("dlssSkipGames")]
    public List<string>? DlssSkipGames { get; set; }

    /// <summary>Games to exclude from DOF Fix eligibility (e.g. games that don't have the DOF issue).</summary>
    [JsonPropertyName("dofFixSkipGames")]
    public List<string>? DofFixSkipGames { get; set; }

    /// <summary>Games to force-enable DOF Fix regardless of engine detection (still requires 64-bit).</summary>
    [JsonPropertyName("dofFixForceGames")]
    public List<string>? DofFixForceGames { get; set; }

    /// <summary>
    /// Per-game, per-component install warnings shown as a dialog before install proceeds.
    /// Key = game name, Value = dictionary of component → warning message.
    /// Components: reshade, renodx, relimiter, dc, optiscaler, luma, reframework, dxvk.
    /// If the user clicks Cancel, install is aborted.
    /// </summary>
    [JsonPropertyName("installWarnings")]
    public Dictionary<string, Dictionary<string, string>>? InstallWarnings { get; set; }

    /// <summary>
    /// Per-game [renodx] INI keys written to reshade.ini when RenoDX is installed/updated.
    /// Key = game name, Value = dict of INI keys to set in the [renodx] section.
    /// Only adds/updates keys — never removes existing user-set values.
    /// </summary>
    [JsonPropertyName("renodxIniOverrides")]
    public Dictionary<string, Dictionary<string, string>>? RenodxIniOverrides { get; set; }

    /// <summary>
    /// Per-game reshade.ini keys in any section: game name → section → key → value
    /// (e.g. "Arknights: Endfield": { "INSTALL": { "PreventUnloading": "1" } }).
    /// Written after every reshade.ini template write (install, update, Update All, Deploy reshade.ini),
    /// replacing the key's value. Games whose reshade.ini is locked are left alone. Game names match exactly.
    /// </summary>
    [JsonPropertyName("reshadeIniOverrides")]
    public Dictionary<string, Dictionary<string, Dictionary<string, string>>>? ReshadeIniOverrides { get; set; }

    /// <summary>
    /// Maps game name → filename of a custom Engine.ini file hosted in the rhi-repo engine-files/ folder.
    /// When present, the file is fetched and merged into the game's Engine.ini instead of the standard HDR keys.
    /// Multiple games can point to the same filename. Any valid Engine.ini key/section content is supported.
    /// </summary>
    [JsonPropertyName("engineIniFiles")]
    public Dictionary<string, string>? EngineIniFiles { get; set; }

    /// <summary>
    /// Extra [renodx] INI toggles to show in the RenoDX cog Compatibility Settings UI.
    /// Each entry defines a key name, display label, and default value.
    /// Added dynamically without client updates.
    /// </summary>
    [JsonPropertyName("renodxExtraSettings")]
    public List<RenodxExtraSetting>? RenodxExtraSettings { get; set; }

    // ── Feature Flags ─────────────────────────────────────────────────────────
    /// <summary>
    /// Manifest-driven feature flags. When a flag is true, the feature is visible
    /// to all users regardless of unlock.txt. This allows releasing dev-gated features
    /// remotely without an app update.
    /// </summary>
    [JsonPropertyName("featureFlags")]
    public ManifestFeatureFlags? FeatureFlags { get; set; }

    /// <summary>
    /// Language codes ("de", "zh-CN") whose RenoDXCommander/Languages/&lt;code&gt;.json RHI downloads from GitHub main
    /// (<see cref="Services.LanguageUpdateService"/>): fixes to bundled languages and new languages without a new
    /// build. Absent = none. A code taken off the list has its downloaded copy deleted (the bundled copy stays).
    /// </summary>
    [JsonPropertyName("languages")]
    public List<string>? Languages { get; set; }

    /// <summary>
    /// List of legacy ReShade versions available in the per-game version picker.
    /// Managed server-side — when a new stable releases, the old version is added here.
    /// </summary>
    [JsonPropertyName("legacyReShadeAvailable")]
    public List<string>? LegacyReShadeAvailable { get; set; }

    /// <summary>
    /// Per-game forced legacy ReShade versions.
    /// Key = game name, Value = version string (e.g. "6.4.1").
    /// User can override to Global/Stable/Nightly.
    /// </summary>
    [JsonPropertyName("legacyReShadeVersions")]
    public Dictionary<string, string>? LegacyReShadeVersions { get; set; }

    /// <summary>
    /// Games that get ReShade without add-on support (the No Addons channel) by default, e.g. anti-cheat that blocks
    /// add-on ReShade. Applied once per game (MainViewModel.ApplyManifestNoAddonReShade); the user's later choice sticks.
    /// </summary>
    [JsonPropertyName("noAddonReShadeGames")]
    public List<string>? NoAddonReShadeGames { get; set; }

    /// <summary>
    /// Per-game launch executable overrides. When auto-detection picks the wrong exe
    /// or the game needs a specific executable, this provides a direct mapping.
    /// Key = game name, Value = relative exe path from InstallPath.
    /// </summary>
    [JsonPropertyName("launchExeOverrides")]
    public Dictionary<string, string>? LaunchExeOverrides { get; set; }

    /// <summary>
    /// Games that should be split into multiple entries (e.g. collections with multiple games in one folder).
    /// Key = detected game name, Value = list of sub-games with their own name and relative sub-path.
    /// The original detected entry is suppressed and replaced by the split entries.
    /// </summary>
    [JsonPropertyName("splitGames")]
    public Dictionary<string, List<SplitGameEntry>>? SplitGames { get; set; }

    /// <summary>
    /// Remote overrides for shader packs. Allows adding, modifying, or disabling
    /// shader packs without an app update.
    /// Key = pack Id (matches ShaderPack.Id), Value = override definition.
    /// </summary>
    [JsonPropertyName("shaderPacks")]
    public Dictionary<string, ManifestShaderPack>? ShaderPacks { get; set; }

    /// <summary>
    /// Manifest-driven addon pack overrides. Keyed by SectionId (e.g. "03", "renodx-devkit").
    /// Can add new addons, override fields on existing ones, or disable addons entirely.
    /// </summary>
    [JsonPropertyName("addonPacks")]
    public Dictionary<string, ManifestAddonPack>? AddonPacks { get; set; }

    /// <summary>
    /// Recommended OptiScaler forks, keyed by id (lower-case letters, digits, dashes). Each appears as an
    /// OptiScaler version ("Fork:&lt;id&gt;") with update checks from its GitHub releases (OsForkService).
    /// </summary>
    [JsonPropertyName("osForks")]
    public Dictionary<string, ManifestOsFork>? OsForks { get; set; }

    /// <summary>
    /// Component URL overrides — allows changing base download URLs for components
    /// without an app update (e.g. if a repo moves or a maintainer changes hosting).
    /// </summary>
    [JsonPropertyName("componentUrls")]
    public Dictionary<string, string>? ComponentUrls { get; set; }

    /// <summary>
    /// Additional generic exe names to exclude from NVIDIA profile matching.
    /// Merged with the hardcoded exclusion list at runtime.
    /// </summary>
    [JsonPropertyName("profileExeExclusions")]
    public List<string>? ProfileExeExclusions { get; set; }

    /// <summary>
    /// Maps RHI game name → exact NVIDIA driver profile name.
    /// Used when automatic profile matching picks the wrong profile (e.g. original vs remake).
    /// </summary>
    [JsonPropertyName("profileNameOverrides")]
    public Dictionary<string, string>? ProfileNameOverrides { get; set; }

    /// <summary>
    /// DLSS preset overrides — allows adding new presets (e.g. Preset N, Preset F)
    /// without an app update when NVIDIA introduces them.
    /// </summary>
    [JsonPropertyName("dlssPresets")]
    public ManifestDlssPresets? DlssPresets { get; set; }

    /// <summary>
    /// Dev-only DLSS preset overrides — merged into the preset lists only when unlock.txt is present.
    /// Same structure as dlssPresets. Invisible to regular users.
    /// </summary>
    [JsonPropertyName("dlssPresetsDev")]
    public ManifestDlssPresets? DlssPresetsDev { get; set; }

    /// <summary>
    /// URL for the RTX HDR info button when RTX HDR is enabled.
    /// Displayed as a clickable link in the RenoDX Info dialog.
    /// </summary>
    [JsonPropertyName("rtxHdrInfoUrl")]
    public string? RtxHdrInfoUrl { get; set; }

    /// <summary>
    /// Per-game UE-Extended compatibility config. Takes highest priority over
    /// nativeHdrGames and ueExtendedGames. Presence = forced UE-Extended.
    /// Optional hdr/lut booleans control Engine.ini deployment on fresh install.
    /// Defaults: hdr=true for UE5 (false for UE4 per existing logic), lut=true always.
    /// Old clients ignore this field entirely.
    /// </summary>
    [JsonPropertyName("ueExtendedCompatibility")]
    public Dictionary<string, UeExtendedCompatEntry>? UeExtendedCompatibility { get; set; }
}

/// <summary>
/// Represents a sub-game within a split game collection.
/// </summary>
public class SplitGameEntry
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("subPath")]
    public string SubPath { get; set; } = "";
}

/// <summary>
/// Configuration for an emulator in the manifest (e.g. Ryubing).
/// Contains the list of wiki game names whose addons should be bundled.
/// </summary>
public class EmulatorConfig
{
    [JsonPropertyName("addons")]
    public List<string> Addons { get; set; } = new();

    /// <summary>
    /// Optional direct download URLs for addons that aren't on the wiki.
    /// Key = addon/game name (matches entry in Addons list), Value = direct .addon64 URL.
    /// Falls back to wiki-scraped URL when not present.
    /// </summary>
    [JsonPropertyName("addonUrls")]
    public Dictionary<string, string>? AddonUrls { get; set; }
}

/// <summary>
/// Manifest-driven shader pack override entry. Allows the remote manifest to
/// add new packs, modify existing pack fields, or disable packs entirely.
/// </summary>
public class ManifestShaderPack
{
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    /// <summary>"GhRelease" or "DirectUrl"</summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("isMinimum")]
    public bool? IsMinimum { get; set; }

    [JsonPropertyName("assetExt")]
    public string? AssetExt { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    /// <summary>"Essential", "Recommended", or "Extra"</summary>
    [JsonPropertyName("category")]
    public string? Category { get; set; }

    [JsonPropertyName("requires")]
    public string[]? Requires { get; set; }

    /// <summary>When true, the pack is removed from the active list.</summary>
    [JsonPropertyName("disabled")]
    public bool? Disabled { get; set; }
}

/// <summary>A recommended OptiScaler fork (manifest <c>osForks</c>). See OsForkService.</summary>
public class ManifestOsFork
{
    /// <summary>Name shown in the version lists, e.g. "Venom".</summary>
    [JsonPropertyName("label")] public string? Label { get; set; }
    /// <summary>GitHub "owner/name".</summary>
    [JsonPropertyName("repo")] public string? Repo { get; set; }
    /// <summary>Optional regex for the release asset to use. Default: the best .7z / .zip with "optiscaler" in its name.</summary>
    [JsonPropertyName("assetPattern")] public string? AssetPattern { get; set; }
    /// <summary>Use prereleases too (most forks only publish prereleases). Default true.</summary>
    [JsonPropertyName("includePrereleases")] public bool? IncludePrereleases { get; set; }
    /// <summary>Install NVIDIA's nvngx_dlssnr.dll with it (Neural Rendering forks). Default false.</summary>
    [JsonPropertyName("needsNrDll")] public bool? NeedsNrDll { get; set; }
    /// <summary>One line for the version tooltip.</summary>
    [JsonPropertyName("description")] public string? Description { get; set; }
    /// <summary>Hide it from the lists (installed games keep working). Default false.</summary>
    [JsonPropertyName("disabled")] public bool? Disabled { get; set; }
}


/// <summary>
/// Manifest-driven addon pack override entry. Allows adding, modifying, or disabling
/// addon entries without an app update. Keyed by SectionId in the manifest dict.
/// </summary>
public class ManifestAddonPack
{
    [JsonPropertyName("packageName")]
    public string? PackageName { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; set; }

    [JsonPropertyName("downloadUrl32")]
    public string? DownloadUrl32 { get; set; }

    [JsonPropertyName("downloadUrl64")]
    public string? DownloadUrl64 { get; set; }

    [JsonPropertyName("repositoryUrl")]
    public string? RepositoryUrl { get; set; }

    [JsonPropertyName("effectInstallPath")]
    public string? EffectInstallPath { get; set; }

    [JsonPropertyName("deployFileName")]
    public string? DeployFileName { get; set; }

    /// <summary>
    /// GitHub releases API URL (e.g. https://api.github.com/repos/owner/repo/releases/latest).
    /// When set, RHI resolves the actual asset download URL at runtime so the addon
    /// auto-updates even when the release zip filename changes between versions.
    /// Overrides downloadUrl/downloadUrl64/downloadUrl32 for download purposes.
    /// </summary>
    [JsonPropertyName("releaseApiUrl")]
    public string? ReleaseApiUrl { get; set; }

    /// <summary>When true, the addon is removed from the active list.</summary>
    [JsonPropertyName("disabled")]
    public bool? Disabled { get; set; }
}

/// <summary>
/// Manifest-driven DLSS preset additions. Allows new presets to be added
/// (e.g. when NVIDIA introduces Preset N) without an app update.
/// </summary>
public class ManifestDlssPresets
{
    [JsonPropertyName("sr")]
    public List<ManifestPresetEntry>? Sr { get; set; }

    [JsonPropertyName("rr")]
    public List<ManifestPresetEntry>? Rr { get; set; }

    [JsonPropertyName("fg")]
    public List<ManifestPresetEntry>? Fg { get; set; }

    [JsonPropertyName("nr")]
    public List<ManifestPresetEntry>? Nr { get; set; }
}

public class ManifestPresetEntry
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("value")]
    public int Value { get; set; }

    [JsonPropertyName("disabled")]
    public bool? Disabled { get; set; }
}

public class RenodxExtraSetting
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = "";

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("default")]
    public string Default { get; set; } = "0";

    /// <summary>
    /// ComboBox options mapping value to display label.
    /// E.g. [{"value":"0","name":"Off"},{"value":"1","name":"On"},{"value":"2","name":"Gamma"}]
    /// If null/empty, defaults to Off(0)/On(1).
    /// </summary>
    [JsonPropertyName("options")]
    public List<RenodxExtraOption>? Options { get; set; }
}

public class RenodxExtraOption
{
    [JsonPropertyName("value")]
    public string Value { get; set; } = "0";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
}

/// <summary>
/// Per-game UE-Extended compatibility entry. Controls Engine.ini deployment on install/update.
/// Presence in the ueExtendedCompatibility dict forces UE-Extended for the game.
/// null values mean "use default behavior".
/// </summary>
public class UeExtendedCompatEntry
{
    /// <summary>
    /// Whether to deploy HDR keys to Engine.ini on install.
    /// null = default (true for UE5, false for UE4).
    /// false = skip HDR keys (e.g. game has its own in-engine HDR toggle).
    /// </summary>
    [JsonPropertyName("hdr")]
    public bool? Hdr { get; set; }

    /// <summary>
    /// Whether to deploy r.LUT.UpdateEveryFrame=1 to Engine.ini on install.
    /// null/true = deploy (default). false = skip.
    /// </summary>
    [JsonPropertyName("lut")]
    public bool? Lut { get; set; }
}

/// <summary>
/// Manifest-driven feature flags. Each flag enables a feature for all users when true,
/// regardless of whether unlock.txt is present. When false or absent, the feature is
/// only visible to users with unlock.txt (dev preview mode).
/// </summary>
public class ManifestFeatureFlags
{
    /// <summary>DLSS Neural Rendering column and preset support.</summary>
    [JsonPropertyName("dlssNr")]
    public bool? DlssNr { get; set; }

    /// <summary>Nexus Mods direct download / NXM protocol integration.</summary>
    [JsonPropertyName("nexusMods")]
    public bool? NexusMods { get; set; }

    /// <summary>Resolution auto-toggle feature (Settings card + per-game toggle).</summary>
    [JsonPropertyName("resolutionControl")]
    public bool? ResolutionControl { get; set; }

    /// <summary>HSF row in Extras › MFG Unlocks (off until HSF's repo is public).</summary>
    [JsonPropertyName("hsf")]
    public bool? Hsf { get; set; }

    /// <summary>ANR FG preset in the OptiScaler ⚙.</summary>
    [JsonPropertyName("anrFg")]
    public bool? AnrFg { get; set; }

    /// <summary>
    /// Offers "DLSS5 Tool + DX11 Bridge" in the Neural Rendering section again (retired 1 Dec 2026 in favour of GITC
    /// Uplift). Absent / false = hidden for new installs, still shown where it's installed so it can be removed.
    /// </summary>
    [JsonPropertyName("dx11Bridge")]
    public bool? Dx11Bridge { get; set; }

    /// <summary>Settings › Components › Luma card (standalone Luma builds). Shown anyway once a game has standalone Luma.</summary>
    [JsonPropertyName("lumaStandalone")]
    public bool? LumaStandalone { get; set; }

    /// <summary>
    /// Items to take out of the Experimental section by id (e.g. "urti"), when one misbehaves. Hidden for new installs;
    /// still shown in games that have it, so it can be removed.
    /// </summary>
    [JsonPropertyName("experimentalHidden")]
    public List<string>? ExperimentalHidden { get; set; }
}

/// <summary>
/// Manifest-defined Luma mod entry for games not yet listed on the Luma Framework wiki
/// (e.g. Nexus Mods or direct GitHub releases).
/// </summary>
public class LumaExtraModEntry
{
    [JsonPropertyName("author")]
    public string? Author { get; set; }

    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; set; }

    [JsonPropertyName("nexusUrl")]
    public string? NexusUrl { get; set; }

    [JsonPropertyName("discordUrl")]
    public string? DiscordUrl { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("specialNotes")]
    public string? SpecialNotes { get; set; }

    [JsonPropertyName("featureNotes")]
    public string? FeatureNotes { get; set; }

    [JsonPropertyName("requiresDgVoodoo")]
    public bool? RequiresDgVoodoo { get; set; }

    [JsonPropertyName("dgVoodooVersion")]
    public string? DgVoodooVersion { get; set; }
}
