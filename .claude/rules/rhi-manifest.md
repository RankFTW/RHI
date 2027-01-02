---
paths:
  - "**/*manifest*"
  - "**/*Manifest*"
  - "**/*RemoteManifest*"
---

<!-- Shared by Claude and Gemini: see AGENTS.md. Claude auto-loads this file for the paths above; Gemini reads it by topic. -->

# Manifest Knowledge (manifest-v2.json / manifest.json)

## Which file
- **`manifest-v2.json`** is what RHI 2.9.7+ reads (`ManifestService`: GitHub API with ETag, raw.githubusercontent.com fallback, cached as `manifest-v2.json` in the data folder; an old cached `manifest.json` is used until the first v2 download). Edit this one for current users.
- **`manifest.json`** is frozen for 2.9.6.x and older, which still fetch it. Change it only for something those users still need (blacklist entry, language code, hotfix flag), and then usually in both files.
- **Don't prune `graphicsApiOverrides` as "covered by PCGW"** (16 Dec 2026): the PCGW data only fills gaps (DX11/Unknown → DX12, Unknown → any, DX9 → newer); since 2.9.7 Beta 3 it overrules the scan only when PCGW lists exactly one API and that API is Vulkan or OpenGL (`TryGetSinglePcgwApi` in `DetectGraphicsApi` / `_DetectAllApisForCard`). Never for a lone DirectX listing: PCGW often lists only DX12 for Unreal games that also run DX11, and dropping DX11 hid the generic Unreal Luma (BLACKTAIL, 17 Dec 2026). A game PCGW lists with several APIs, or with DirectX only, still needs the entry. 42 entries pruned from v2 in 4dafe33a made Enshrouded (Vulkan) show DX12 and were restored. An entry is redundant only if the exe scan alone already gives that API.
- **PCGW lookups need the Steam AppID** (20 Dec 2026): remakes share their Steam name with the original (Dead Space, Prey, Resident Evil 4), so `PcgwCentralData.TryLookup` lets the page with the game's AppID beat a same-named page with another one. Always pass `SteamAppId` to `GetCachedApiInfo`, `TryResolveUrlFromCache`, `DetectGraphicsApi` and `_DetectAllApisForCard`; by name alone Prey (2017) read as OpenGL.
- **Don't prune `engineHintOverrides` either** (16 Dec 2026): the UE version decides UE4/UE5 UE-Extended setup (Set_Path, Engine.ini HDR keys), DOF Fix eligibility (5.0-5.6) and the Game Pass UE5 DX12 fallback, and the file scan can't read it for most of these (Xbox exes stamp 0.0.0, others stamp the game's own version). 4dafe33a had pruned 25 from v2; restored.
- **Test before pruning any v2 entry** (16 Dec 2026 audit of the 222-entry prune): run the real code on the removed entries (`GameDetectionService.MatchGame`, `MatchLumaGame`, `DetectEngineAndPath`, `PeHeaderService`) against the live wiki lists and real installs. The audit found broken: 4 `lumaNameOverrides` (FFXV Windows Edition, MGS4, Nioh Complete, Deus Ex HR DC: `NormalizeForLookup` keeps "Windows"/"Director's Cut"), 2 of 5 checkable `installPathOverrides` (Gothic II, Project Motor Racing), Gothic 1 Remake's extra note; `dgVoodooVersions` is the fallback when GitHub is unreachable. Those plus the unverifiable install paths, 32/64-bit lists and blacklist were restored. Really covered: `optiScalerWikiNames` (lookup normalises + picks newest year), `engineIniPathOverrides` (PCGW `config_path`), `snapshotOverrides` (wiki links the same files), UE-Extended / RE Framework notes and WIP Luma warnings (derived), most `wikiNameOverrides`, `dlssSkipGames` (bounded scan). A lookup collection RHI copies manifest entries into must use `ManifestKeyComparer` (`_installPathOverrides` and `_manifestWikiUnlinks` were OrdinalIgnoreCase, so the ™-less spelling missed "WILD HEARTS™" / "Mirror's Edge™ Catalyst").
- Same schema (`RemoteManifest`). v2 leaves out what RHI now works out itself (normalised name lookups, built-in UE-Extended / RE Framework notes and WIP-Luma warnings, deeper DLSS scan). `check-manifest.py`, `audit-manifest.py` (redundant entries), CI, `RealManifestTests` and the Manifest Editor cover v2. Field reference: `docs/manifest-field-reference.md`.

## Fetching & Caching
- Fetched from GitHub on every launch (with ETag caching)
- Per-game lookups go through `ManifestService.ManifestKeyComparer`: case, ™ ® ©, curly apostrophes, dashes and whitespace are ignored, so one spelling per game is enough (2.9.7+). For `manifest.json` (older builds) names must match exactly; add both variants for names with ® / ™
- **No duplicate JSON keys** — parser only sees the last one, silently ignoring earlier entries

## Manifest Editor (tools/RHI-ManifestEditor)
- Manifest views: Fields (default; pick a field, see and edit every game in it), Games (every field for one game, names from the local RHI library) and Global (non-game fields, with Raw JSON as a fallback for anything else).
- Saves are text-preserving (`Json/JsonDoc.cs` splices only the edited characters; CRLF, escapes and order untouched), so diffs stay small. Never reintroduce whole-file re-serialisation.
- **New manifest field: add it to `Catalog.cs`** (per-game: a `GameField` in the right group, plus `ListKeys` if it's a list of game names) or a section in `UI/GlobalEditor.cs`. Otherwise it's only editable through Raw JSON.
- **`RealManifestTests`** loads the repo's `manifest-v2.json` / `manifest.json` / `dlss_manifest.json` with RHI's own JSON options + `Normalize`, and fails on wrong value types, case collisions and fields RHI doesn't know (a typo, or a new field before its `RemoteManifest` property exists). Field names starting with `_` are comments. CI runs it on manifest-only pushes too.
- Recommended Mods edits the sibling `recommended-mods.json` independently. The editor links the app model `RecommendedMod.cs` for validation. Keep stable IDs per game. RHI checks GitHub releases, GitHubNightly (nightly-* prereleases excluding debug ZIPs) or a supplied Direct version. Use installBase GameRoot for archives containing paths from the store root, e.g. GD3D11 nightlies include both System and Data while Archolos selects System. Use source Nexus for verified Nexus packages (latest MAIN file, Premium CDN download, free browser fallback). Keep Manual for browser-only links. See `tools/RHI-ManifestEditor/README.md`.
- Manifest views edit `manifest-v2.json` only (a saved `manifest.json` path opens its v2 sibling). Built-in checks mirror `tools/check-manifest.py`: the field list is read from `ManifestService.Normalize()` (`ToNormalizedDict(` calls; the fallback list in `Checks.cs` must follow it) and names are grouped with a copy of `ManifestKeyComparer.NormalizeKey`. Feature flags: only bool members get a switch (`experimentalHidden` is a list, edited as "Pulled items"; a switch would overwrite it). Publish: `tools/RHI-ManifestEditor/publish.bat` (to `OneDrive\Documents\RDXC\Publish\ManifestEditor`).
- "Push to GitHub..." does the push-manifest workflow from the editor: checks + `check-manifest.py`, commit message, optional patch note line (added to the newest version's `### Manifest Updates`), commit of only those files via a temporary git index (other local work untouched), push, rebase-and-retry if main moved.

## Core Fields

| Field | Purpose |
|-------|---------|
| `blacklist` | Removes non-game apps from detection |
| `wikiNameOverrides` | Maps detected name → RenoDX wiki name |
| `lumaNameOverrides` | Maps detected name → Luma wiki name (checked before wikiNameOverrides) |
| `lumaExtraMods` | Dict game → `{ author, downloadUrl, nexusUrl, discordUrl, status, specialNotes, featureNotes, requiresDgVoodoo, dgVoodooVersion }` — injects Luma mods not yet on the Luma wiki; wiki/release entries always win on conflict |
| `forceExternalOnly` | Redirects install to external URL (Nexus, Discord) |
| `authorOverrides` | Forces mod author display name |
| `donationUrls` | Maps author names → Ko-fi links |
| `patreonUrls` | Maps author names → Patreon links (Donate dialog shows Ko-fi and Patreon buttons). Never put a list into `donationUrls`: older versions would fail to read the manifest |
| `pcgwUrlOverrides` | Game name → direct PCGW wiki URL |
| `componentUrls` | Base URL overrides (`ueExtended`, `ueDofFix`, `dc`, `unity64` / `unity32` = generic Unity addon; Unity links resolve by file name, so they also replace older links in records and `snapshotOverrides`) |
| `dlssPresets` | SR/RR/FG preset arrays for manifest-driven presets |
| `shaderPacks` | Dict keyed by pack ID — add/override/disable packs |
| `addonPacks` | Dict keyed by SectionId — add/override/disable addons |
| `osForks` | Dict keyed by fork id — recommended OptiScaler forks shown as versions, updated from GitHub releases (`OsForkService`); never rename an id games use |
| `languages` | List of language codes RHI downloads from main (`RenoDXCommander/Languages/<code>.json`, `LanguageUpdateService`), laid over the built-in copy; only list files that are on main. **A new language merged to main stays invisible to existing installs until its code is added here** (pt-BR, 8 Dec 2026: merged, not listed, never downloaded). The file must be named `<code>.json`. Manifest Editor: Global › Languages |

## Per-Game Fields

| Field | Purpose |
|-------|---------|
| `legacyReShadeVersions` | Game → forced RS version string |
| `legacyReShadeAvailable` | Array of picker versions |
| `noAddonReShadeGames` | Array — ReShade without add-on support (No Addons) by default; applied once per game (`ManifestNoAddonApplied`), an installed add-on ReShade is swapped, the user's later choice sticks (`MainViewModel.NoAddonReShade.cs`) |
| `nativeHdrGames` | Array — UE-Extended with Set_Path=0 (supersedes `ueExtendedGames`) |
| `ueExtendedGames` | Array — UE-Extended for SDR→HDR upgrade |
| `thirtyTwoBitGames` | Array — force 32-bit detection |
| `sixtyFourBitGames` | Array — force 64-bit detection |
| `dofFixSkipGames` | Array — exclude from DOF Fix eligibility |
| `dofFixForceGames` | Array — force-enable DOF Fix (bypasses version check) |
| `dlssSkipGames` | Array — skip expensive DLSS recursive scan |
| `gacSymlinkGames` | Dict — game → GAC directory path |
| `rtxEncoreDllNames` | Dict — game → RTX Encore DLL name recommended (and listed first) in its picker. Recommendation only; separate from `dllNameOverrides`, which also locks ReShade's name |
| `installWarnings` | Dict — game → { component: warning message } |
| `launchExeOverrides` | Game → relative exe path (also used for profile matching) |
| `engineIniPathOverrides` | Game → project name or absolute path |
| `engineHintOverrides` | Game → full engine hint string (e.g. "Unreal Engine 4.27.2") |
| `profileExeExclusions` | Array — generic exe names to skip in profile matching |
| `profileNameOverrides` | Game → exact NVIDIA profile name |
| `renodxIniOverrides` | Game → { key: value } for `[renodx]` section |
| `reshadeIniOverrides` | Game → { section: { key: value } } for any reshade.ini section (e.g. Endfield `[INSTALL] PreventUnloading=1`); written after every template write, value replaced, locked inis skipped; exact game names (not in `Normalize`) |
| `renodxExtraSettings` | Array of dynamic cog dialog toggles |

## Info Button Content Fields

| Field | Component Button |
|-------|-----------------|
| `gameNotes` | RenoDX (this IS the RenoDX info field — there is no separate `renodxGameInfo`) |
| `reshadeGameInfo` | ReShade |
| `reframeworkGameInfo` | RE Framework |
| `relimiterGameInfo` | ReLimiter |
| `displayCommanderGameInfo` | Display Commander |
| `optiScalerGameInfo` | OptiScaler |
| `lumaGameInfo` | Luma (Tier 1 primary) |
| `lumaGameNotes` | Luma (Tier 2 supplementary) |
| `dxvkGameNotes` | DXVK |

All resolved via `AddonInfoResolver.cs` — routes by `AddonType` enum to the correct manifest dict. All use `GameNoteEntry` structure: `{ notes, notesUrl, notesUrlLabel }`.

## installPathOverrides
- Structure: `{ "Game Name": "relative\\subpath" }` — appends to the detected game root
- Pipe-separated for multiple candidates: `"Game": "path1|path2"` — tries each in order, uses first that exists
- Supports `..` for navigating UP from a wrongly-detected subfolder (e.g. Game Pass games where `ResolveXboxGameRoot` picks the wrong inner folder)
- Example: `"Hades II": "Ship|.."` — Steam uses `Ship` subfolder; Game Pass detection lands in `Content\Audio`, `..` navigates back up to `Content\`
- `ResolveXboxGameRoot` logic: checks `Content\` subfolder, picks `innerDirs[0]` (alphabetical). If a game puts its exe directly in `Content\` alongside subfolders (no inner project folder), detection picks the wrong subfolder (e.g. `Audio`). Fix via `..` in the override rather than changing detection code.

## installPathMigrations
- Same format as `installPathOverrides` (game → subpath, `|` candidates). Wins over `installPathOverrides` for the same game (indexer merge in `ApplyManifest` + `CacheLoad`).
- Means "this game's mod folder moved": on the next launch / Refresh RHI moves the game's installs from the old folder (install records elsewhere inside the game root, or the folder detection picked before the override) to the new one, then shows a status bar notice. See "Install folder migration" in `rhi-knowledge.md`.
- Use it instead of `installPathOverrides` whenever users may already have installs in the old folder: old app versions ignore this field, so they don't switch folders without moving anything. Only add an entry once a version with the mover has shipped.

## splitGames
- Structure: `{ "Detected Name": [ { "name": "Sub-Game", "subPath": "relative\\path" } ] }`
- Applied at TOP of `BuildCards`, BEFORE engine detection. Original entry suppressed.
- Each split inherits `Source`, `SteamAppId`, `EpicAppName` from parent.
- Wiki matching: each split needs `wikiNameOverrides` to the shared wiki name.
- `subPath: ""` valid — creates card pointing to same root (used for ACF hijack workaround).
- First-run may produce temporary duplicates (self-resolves after library save).

## forceExternalOnly Pitfalls
- Uses `card.GameName` (detected name), NOT wiki-mapped name
- When game has `wikiNameOverrides`, need BOTH detected AND mapped name as entries
- `ExternalUrl` can be lost after install — use `gameNotes` for reliable info content

## wikiUnlinks
- Blocks BOTH specific wiki match AND generic fallback (code sets `fallback = null`)
- For deprecated mods: combine `wikiUnlinks` + `snapshotOverrides` (point to generic URL)

## encoreKeepGameIntelFiles
- List of game names whose launcher checks file hashes: RTX Encore keeps the game's own Intel XeSS / XeLL DLLs there (default of the ⚙'s "Game's Intel files"; the user's choice wins). Add a game when users report its launcher asking for a repair after RTX Encore.

## emulatorGames
- Structure: `{ "Ryubing": { "addons": ["wiki game name 1", ...] } }`
- Addon names are wiki game names, URLs resolved from scraped wiki data at runtime.

## Nexus Update Check
- `POST https://api.nexusmods.com/v2/graphql` — no API key required
- Baselines in `nexus_baselines.json`. First launch seeds baseline.
- `updatedAt` changes for ANY page edit (description, metadata) — not just version updates
- External-only Nexus updates do NOT contribute to Update All button
- Rate-limited path must still run Nexus check (different API from GitHub)

## Manifest-Driven Addon Packs
- Merge after `EnsureLatestAsync` (Addons.ini parse). Re-apply after every `EnsureLatestAsync()` call.
- Fields: `packageName`, `description`, `downloadUrl`, `downloadUrl32`, `downloadUrl64`, `repositoryUrl`, `effectInstallPath`, `deployFileName`, `disabled`

## Cache Phase Manifest Timing
- `LoadCacheAndBuildCardsAsync` runs BEFORE manifest fetch. `_manifest` (instance field) is null.
- The cache phase loads `cachedManifest` as a LOCAL variable via `_manifestService.LoadCached()`. Use THIS variable for all manifest lookups during the cache phase — NOT `_manifest`.
- After loading cached manifest: populate bitness overrides, blacklist, engineHintOverrides BEFORE building cards.
- Any manifest field affecting card properties for install decisions must apply in BOTH phases.

## dgVoodoo2 versions
- **`dgVoodooVersions`**: added by hand for each dgVoodoo2 release (RHI doesn't check GitHub for new ones). Newest goes first; the first entry is the default for new installs and Luma's auto-install. Copy the asset URL from the release (`gh release view <tag> -R dege-diosg/dgVoodoo2`): the tag prefix isn't consistent (`v2.87.5` but `2.87.6`), so building the URL from the version gives 404s. Compare the zip's file list with the previous version before adding.
- **`featureFlags.dx11Bridge`** (bool, absent = off): brings back "DLSS5 Tool + DX11 Bridge" in the Neural Rendering section for new installs (retired 1 Dec 2026; GITC Uplift does the same). Games with `dlss5-bridge.addon64` on disk always show it, for removal / switching. Not affected by `unlock.txt`.
- **`featureFlags.experimentalHidden`** (`["urti"]`): pulls an Experimental section item for everyone (not offered for new installs; still shown where installed, for removal). Ids in `FeatureFlags` (`ExperimentalUrti` "urti", `ExperimentalFrameWarp` "framewarp", `ExperimentalReflex2Warp` "reflex2warp"). `componentUrls.latewarp` + `latewarpSha256` move FrameWarp's NVIDIA Latewarp download (both needed); `reflex2Latewarp` + `reflex2LatewarpSha256` do the same for Reflex2Warp's (another build). Field reference: `docs/manifest-field-reference.md` › featureFlags.
