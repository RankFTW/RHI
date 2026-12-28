---
paths:
  - "**/*ReShade*"
  - "**/*AuxInstall*"
  - "**/*Vulkan*"
  - "**/*reshade*"
---

<!-- Shared by Claude and Gemini: see AGENTS.md. Claude auto-loads this file for the paths above; Gemini reads it by topic. -->

# ReShade Knowledge

## Channels & Staging
- 3 staging folders: `reshade/` (stable addon), `reshade-nightly/`, `reshade-normal/`
- Per-game channel override: "Stable" or "Nightly" (null = defaults to Stable)
- Global channel always resolves to "Stable" (global selector removed from Settings page)
- `AddonType` field: "ReShade" (addon) or "ReShadeNormal" (non-addon)

## Vulkan Games
- Share global layer in `C:\ProgramData\ReShade\` — requires `CopyFileWithElevation()`
- Vulkan ReShade update exclusion is all-or-nothing (shared DLL)
- `RequiresVulkanInstall` drives Vulkan-specific UI and install paths
- **One layer, one channel**: `VulkanLayerService.SyncLayerToChannel` copies the staged build over `ReShade64.dll` (and `ReShade32.dll` if present) when the contents differ (SHA-256, never size: Stable and Nightly 6.8.0 are both 5,592,064 bytes). The channel comes from `MainViewModel.ResolveVulkanLayerChannel` / `VulkanLayerService.ResolveLayerChannel` (first non-Stable override among Vulkan games). Every channel change on a Vulkan game (Stable, Nightly, Legacy, Custom) is applied to ALL Vulkan games.
- Both install paths (`InstallReShadeVulkanAsync`, layer present or not) call `SyncVulkanLayerAsync`: before Nov 2026 the light path only wrote reshade.ini, so the layer kept whatever version was first installed (users stuck on 6.7.3).
- **Off-switch renamed** (Nov 2026): the loader requires every implicit layer to name a `disable_environment` variable. ReShade's installer uses `DISABLE_VK_LAYER_reshade_1`, and DOOM Eternal sets exactly that to block ReShade. RHI's bundled `ReShade64.json` and `GenerateManifestJson` use `DISABLE_VK_LAYER_reshade_2` (`VulkanLayerService.OffSwitch`, crosire's workaround, reshade.me forum thread 9638), and `SyncLayerToChannel` first calls `EnsureOffSwitchRenamed` (rewrites only that name in an installed manifest, elevated). Don't list both names: the game sets `_1`, so keeping it brings the block back. No game needs the variable for ReShade to load; only programs that set `_1` to keep ReShade out are affected. Reported in DOOM after the rename (forum): DLSS greyed out on ReShade 6.8.0 (6.6.2 fine), overlay gone at the menu for one user. ReShade's own installer writes `_1` again; RHI fixes it on the next Vulkan install / sync / Update All. Tests: `VulkanLayerOffSwitchTests`.
- Update check: `CheckForUpdatesAsync` flags installed Vulkan cards `UpdateAvailable` when the layer differs from staged Stable/Nightly (`IsLayerOutdated`); legacy/Custom are never flagged. Vulkan cards count in `IsUpdateAllCandidate`.

## Nightly
- Update detection uses Content-Length comparison (Last-Modified unreliable from nightly.link)
- One-time Nightly migration: `__nightly_migration_pending` flag → all games without override get "Nightly"

## Legacy ReShade
- RS Channel dropdown: Stable, Nightly, Custom, No Addons, Legacy... (opens version picker), Legacy No Addons... (same picker, builds without add-on support)
- Version list from manifest `legacyReShadeAvailable` array (zero app maintenance)
- URL pattern: `https://reshade.me/downloads/ReShade_Setup_X.Y.Z_Addon.exe`
- Game excluded from RS update checks when on legacy version
- Staging: `%LocalAppData%\RHI\LegacyReshade\{version}\` (on-demand download)
- Manifest `legacyReShadeVersions` supplies defaults through `MainViewModel.ReShadeChannels` on cached startup and full scans. Resolve the exact store first, then legacy empty-store and bare keys, then the manifest. Stable shadows an inherited channel. An inherited legacy build defaults to excluded from Update All. Pass the selected card to `DeployShadersForCardAsync` and await it.
- Manifest `noAddonReShadeGames` (2.9.6.2): No Addons by default, once per game, user's choice sticks; see rhi-manifest.md
- Addon compatibility warning shown for legacy versions
- `InstallReShadeAsync` must download on-demand if staged DLLs don't exist
- **Legacy No Addons** (2.9.6.3, user request): dropdown item "Legacy No Addons..." (`RsChannelLegacyNoAddonItem`, not offered for Vulkan games) opens the same version picker and saves the channel value `"<version> (No Addons)"` (`AuxInstallService.LegacyNoAddonSuffix`, `MakeLegacyNoAddonChannel` / `IsLegacyNoAddonChannel` / `LegacyVersionNumber`) **together with** the game's No Addons flag (`UseNormalReShade`, set through `SetUseNormalReShade`, which removes RenoDX / ReLimiter / Display Commander). It is a legacy version in every other way: `IsLegacyVersion` is true (so it is left out of ReShade updates), staged in `LegacyReshade\<version> (No Addons)\`, downloaded from `ReShade_Setup_X.Y.Z.exe` (no `_Addon`; `LegacyDownloadUrl`), record `AddonType` = `ReShadeNormal` with `Channel` set. **Callers that install ReShade must pass the channel even when `UseNormalReShade` is on**: use `MainViewModel.ReShadeInstallChannel(card)` (null = latest No Addons build), never `card.UseNormalReShade ? null : ResolveReShadeChannel(...)`. Picking No Addons from it keeps the flag and clears the channel; Stable / Nightly / Custom / Legacy clear the flag as before. Tests: `LegacyNoAddonChannelTests`.

## Custom ReShade
- Folder: `%LocalAppData%\RHI\Custom\ReShade\` — user places any `.dll` files
- Per-game selection: `GameNameService.CustomReShadeSelection` dictionary
- RS Channel "Custom": picker dialog with radio-button checkboxes, then deploys selected DLL
- `IsLegacyVersion()` excludes "Custom" (returns false)
- **The Vulkan layer is 64-bit: a 32-bit Custom DLL never goes into it** (Dec 2026; `VulkanLayerService.Is32BitDll`, checked in `CopyCustomToLayer`, `CustomLayerDiffers`, `VulkanCustomDllPath` and the picker). A 32-bit DirectX game keeps its Custom pick when DXVK makes it a Vulkan game, and that DLL replaced the shared layer, so ReShade stopped loading in every Vulkan game. A layer that is already 32-bit goes back to Stable at the next sync.
- Vulkan: shows "Apply to All Vulkan Games", propagates to all, copies to ProgramData with elevation

## INI Template Selection
- `IsRdr2(gameName)` selects template (includes RDR2 AND Max Payne 3)
- RDR2 template: special depth buffer settings, END key for overlay. Both INI merge paths suppress the global overlay key when this template is selected. Bulk, cog and card redeploy use `RedeployReShadeIni` with the game name.
- Bulk presets use `PresetPopupHelper.CopyPresets` destination paths per card. Only successful copies feed shader selection. Check `RsStatus` for Installed or UpdateAvailable directly because `IsRsInstalled` also covers standalone Luma.
- DX games with RDR2 template: `StripPreprocessorDefinitions` removes Vulkan-only line
- Hotkey deployment skips these games when hotkey is default (Home)

- **Built-in add-ons** (Settings › ReShade › Keys and screenshots, `Settings.RsShippedAddonsEnabled`, default false): the templates disable Generic Depth + Effect Runtime Sync (`[ADDON] DisabledAddons`), and template keys always win in `MergeRsIni` / `MergeRsVulkanIni` / `CopyRsIni`. With the setting on, those three call `ApplyShippedAddonsSettingToGame` afterwards (`AuxInstallService.ShippedAddons.cs`, resolver wired in Init), which removes just those two names (other disabled add-ons and `name@file` entries kept) from reshade.ini and ReShadeN.ini, never ReShadePreset.ini. "Write these to all games" writes it both ways (`WriteShippedAddonsSetting`). Pure edit `SetShippedAddonsInText`, tests `ShippedAddonsTests`.

- **Startup banner** (Settings › ReShade › Keys and screenshots, `Settings.RsHideStartupBanner`, default false; row `SettingsHandler.StartupBanner.cs` under ReShade menu position; 13 Dec 2026): ReShade 6.9 hides its startup text with reshade.ini `[OVERLAY] TutorialProgress=5` (`runtime_gui.cpp`: `_tutorial_index >= 5` draws only a spinner while loading). 4 = tutorial finished, what RHI's templates write; 0-3 = tutorial steps, left alone when the banner is shown. `Services/ReShadeStartupBanner.cs` (pure edit + `AuxInstallService.WriteStartupBanner`, tests `ReShadeStartupBannerTests`), applied after each template write when hidden, and both ways by "Write these to all games". RHI.Cli `settings set --reshade-banner shown|hidden`.
- **ReShade menu position** (Settings › ReShade › Keys and screenshots, `Settings.RsOverlaySide` = `Default` | `Left` | `Right`, user request Nov 2026; row `SettingsHandler.OverlaySide.cs` under Built-in add-ons): which side ReShade's menu is docked on in every game. ReShade keeps the layout in reshade.ini `[OVERLAY]` as two ImGui lists (items joined by `,`, a real comma written `,,`): `Docking=[Docking][Data],DockSpace ID=0xB0DF600F ... Split=X,DockNode ID=0x00000001 Parent=0xB0DF600F ...,DockNode ID=0x00000002 Parent=0xB0DF600F ... CentralNode=1` and `Window=[Window][###home],...,DockId=0x00000001,,0,...`. The first child of the split is the left half; the half without `CentralNode=1` holds the menu's windows. `ReShadeOverlayDock.SetSideInText` (pure, tests `ReShadeOverlayDockTests`, layouts taken from real files) swaps the two halves of a plain left / right split and leaves every other layout alone (menu undocked into a loose window, top / bottom split). ReShade only builds its default (left) layout when the file has no dock space, and docks the windows in that same step (`runtime_gui.cpp`, `init_window_layout`), so for a file with no layout Right writes the layout itself plus `DockId` entries for ReShade's six windows, the shader editor and the add-on windows RHI installs (`AddonWindows`: add a new add-on's window title there, or it opens as a loose window in fresh right-docked games); Left writes nothing there. A root `DockSpace` line needs `Pos` and `Size` or ImGui drops it. The dock space id is the same in every game (checked in ~60 files). Applied by `AuxInstallService.ApplyOverlaySideToGame` after `MergeRsIni` / `MergeRsVulkanIni` / `CopyRsIni` and by "Write these to all games" (`WriteOverlaySide`; reshade.ini + ReShadeN.ini, never the preset). Default never touches a file. A running game overwrites it on exit (ReShade saves its own layout). **Not yet confirmed in a game** (26 Nov 2026): the written fresh layout follows saved files but nobody has opened ReShade on one.

## ReShade Hotkey Format
- KeyOverlay INI format: `vk,ctrl,shift,alt` (NOT `vk,shift,ctrl,alt`)
- Second position is Ctrl, third is Shift

## Shader Packs
- 46 packs in `ShaderPackService.cs` `DefaultPacks` (hardcoded fallback)
- Manifest-driven: `shaderPacks` field can add/override/disable without app updates
- Merge: `disabled: true` removes, matching ID overrides, new ID adds
- Categories: Essential, Recommended, Extra. Source: `GhRelease` or `DirectUrl`
- Extraction expects `Shaders/` or `Textures/` subdirs. Fallback: root `.fx`/`.fxh` treated as shaders.
- Direct `.fx`/`.fxh` file support: copied to `Shaders/{packId}/` directly (no archive open)
- Pack update cleanup: after a complete extraction, `RemoveFilesNoLongerInPack` deletes files in `Shaders\{packId}` / `Textures\{packId}` that the new version didn't write (renamed/removed shaders). Never before extraction, and never with an empty keep-set. Game folders are already cleaned by the mirror, which deploys only recorded files.
- Deploy-time dependency expansion: `ExpandDependencies` (BFS) transitively resolves `Requires`
- **Component shaders never change a game's shader mode** (issue #182): a component's effects (Uplift, HSF, URTI, FrameWarp, DLSS5 Feeder `FeederShaders`) go through `ShaderPackService.ExtraGameFiles`, added to every sync on top of the game's selection. Feeder used to force Select with only its packs, wiping Global games' shaders.
- Three expansion points: (1) UI picker, (2) deploy-time, (3) `ApplyPresetShadersAsync`
- `Blending.fxh` cross-pack: `CrosireLegacy` requires `CrosireMaster`

## Luma Framework
- Toggle per game — swaps between RenoDX/standard ReShade and Luma mode
- Uninstall must remove `Luma/` folder from game directories
- Game names with special chars (®) need both variants in manifest lists

### Luma Drag-Drop / File Watcher
- Detection: `DragDropHandler.IsLumaArchive(path)` — peeks for `Luma/d3dcompiler_47.dll`
- Drag-drop runs BEFORE generic addon handler. File watcher fuzzy-matches filename.
- `LumaService.InstallFromArchiveAsync` handles zip (native) and 7z (bundled exe)
- Multi-folder archives: folders starting with `(` filtered out. Multiple valid → folder picker dialog.
- The archive's ReShade DLLs are skipped; ReShade is installed afterwards by `ApplyLumaPostInstallAsync` (guarded install path), never copied over `dxgi.dll` by the archive install (add-on format only: in the standalone format the root dxgi.dll is Luma, see below)
- `AddonFileWatcher` only triggers for archives with "renodx" or "luma" in filename
- Post-install: enable Luma mode, `ApplyLumaPostInstallAsync` (its ReShade install sets `RsStatus`), save settings, delete source from watch folder

### Standalone Luma (Luma 2 builds, Nov 2026; plan `docs/luma-standalone-plan.md`)
- Two release formats, read from **each archive's contents** (`Services/LumaPackage.cs`, tests `LumaPackageTests`), never from a date / flag: a root `*.addon*` or a root `dxgi.dll` that is ReShade (`IsReShadeFileStrict`) = the add-on format (as before); a root `dxgi.dll` that isn't ReShade = **standalone**: `dxgi.dll` is Luma itself and loads `ReShade64.dll` / `ReShade32.dll` from beside it (`[ReShade] Load` / `Bridge` in Luma.toml, default true). Luma's dll has no version resource and no "reshade.me" / "crosire" strings, so the strict check says not-ReShade; the lenient `IsReShadeFile` (any > 2 MB DLL before ReShade is staged) must not be used for it.
- `LumaService` calls `beforeExtract(format)` after reading the archive (all three paths: GitHub zip, archive zip, 7z) → `MainViewModel.LumaBeforeExtract` / `PrepareStandaloneLumaAsync` (UI thread via `OnUiThreadAsync`): refuses when another RHI component holds dxgi.dll (`GetRhiDllOwners`), asks for a foreign dxgi.dll (`ConfirmForeignDxgiOverwrite`), then adds the folder to `_lumaStandalonePending` and installs / moves RHI's ReShade (`InstallReShadeInternalAsync`; `Settings.LumaInstallsReShade`, default on; an installed ReShade always moves). A refusal throws `LumaInstallRefusedException` (message on the Luma row, nothing changed). Root dxgi.dll is extracted after `SentinelBackup` (`SentinelBackupReplacingOwn` over RHI's own earlier standalone Luma). Record `LumaInstalledRecord.Standalone`. `EndLumaInstall` (finally) clears the pending flag and moves ReShade back if the install failed after moving it.
- **ReShade's name**: `AuxInstallService.LumaHostsReShadeResolver` (= pending or `LumaService.HasStandaloneLuma(path)`, records cached by file time) makes `ResolveReShadeDestName` return ReShade64/32.dll before ASI / overrides / OptiScaler / DC, so every install, update and Update All keeps it there. `ApplyManifestDllRenames` / `ReconcileDefaultNaming` skip ReShade there, the ReShade ⚙ DLL name refuses changes, and the ReShade install's old-name cleanup only deletes a file that is ReShade (strict).
- **dxgi.dll owned by Luma**: `FixedRhiDllOwners` lists it first ("Luma"); OptiScaler and DXVK installs refuse it, Display Commander refuses a dxgi.dll name.
- **Format switch on update**: `RemoveFilesOfOtherFormat` deletes the previous record's `.addon*` files the new package lacks, or (back to the add-on format) the standalone dxgi.dll (`RemoveStandaloneDll`: never a ReShade one, `.original` restored); ReShade then follows the resolver.
- Post-install (standalone): `ApplyStandaloneLumaSettings` writes Luma.toml `[Luma] DisplayMode = 1` (+ `OverlayKey` = `Settings.LumaMenuKey` when set) instead of reshade.ini `[Luma]`, and no second ReShade install. Luma.toml edits: `LumaToml` (line edits; `Luma\Luma.toml` if it exists, Luma 2's planned place, else beside the dll). The Luma ⚙ HDR on First Boot uses Luma.toml for standalone records in every game.
- Uninstall (standalone): dxgi.dll removed + `.original` restored, then ReShade reinstalled so it moves back to its normal name. Luma.toml / Luma.log kept.
- Luma no longer needs ReShade first (the "ReShade required" gate is gone; the add-on format still installs ReShade in post-install).
- **Peak brightness is shared with RenoDX** (user decision 30 Nov 2026): Settings' Peak brightness (`PeakNits` / `PeakNitsEnabled`) goes to Luma's `[Luma] ScenePeakWhite` (Luma reads it at start; 0 or less = the display's own peak; same key in Luma.toml and, for the add-on format, reshade.ini `[Luma]`). Written at Luma install (`ApplyStandaloneLumaSettings` / the add-on post-install) and by Write peak brightness to all games (`MainViewModel.WriteLumaPeakNits`: skips running games, and add-on-format games that keep their own reshade.ini; display-mode games skipped as before).
- **RenoDX with standalone Luma**: Luma 2 does the HDR itself, so the RenoDX add-on alongside it broke the picture (Queen's Domain, 30 Nov 2026). User decision: warn, don't remove or hide: amber RenoDX label + tooltip (`DetailPanelBuilder.RdxWithLuma2Warning`) while the record is standalone, and a 12 s Luma message after a standalone install with RenoDX present.
- Settings › ReShade, RenoDX & Luma › Luma card (`SettingsHandler.Luma.cs`, end of `Section:ReShade`; was Components until 30 Nov 2026): Install ReShade with Luma, Luma menu key + Write key to all Luma games. Shown with `FeatureFlags.LumaStandalone` (unlock.txt or manifest `featureFlags.lumaStandalone`) or once any record is standalone.
- **Testing a fork**: with unlock.txt, `%LocalAppData%\RHI\luma_repo.txt` (`owner/name`) makes `LumaSource` read releases from that repo and rewrite Filoppi release download URLs to its `releases/latest/download/<asset>`; the download guard allows that repo then.

### Luma + RenoDX Coexistence
- RenoDX and Luma always coexist: the RenoDX row and its install / reinstall buttons never depend on `EffectiveLumaMode`. (The `lumaRenodxCompat` manifest list and `LumaRenodxCompatible` flag were removed in Dec 2026.)

### Luma Uninstall Order
- `RemoveFromGameFolder` BEFORE deleting individual tracked files (marker check)
- Never delete `reshade-shaders-original` (the user's own shaders, moved aside when RHI first deployed): after removing the managed folder, uninstall restores it with `RestoreOriginalIfPresent`, as ReShade uninstall does. (Until Nov 2026 Luma uninstall deleted it, a leftover from before Luma shaders were managed, `cda50d4`.)

### Luma Install reshade.ini Ordering
- Skip extracting `reshade.ini` from zip. Pass screenshot/hotkey/game params to `MergeRsIni`.
- Cannot move `MergeRsIni` after extraction — `AddonPath` must be present before extraction.

## Load ReShade as ASI (per game)
- ReShade ⚙ › Loading › "Load ReShade as ASI" (Off/On). Stored in `GameNameService.RsAsiGames` (composite key, saved as `RsAsiGames`). `MainViewModel.ReShadeAsi.cs`: `GetRsAsiMode` / `SetRsAsiModeAsync` (renames the installed file; returns an error message and leaves the setting unchanged if it can't).
- Name: `AuxInstallService.RsAsiName(is32Bit)` = `ReShade64.asi` / `ReShade32.asi`. RHI only renames; it does NOT install an ASI loader (user's choice).
- `AuxInstallService.RsAsiModeResolver` (wired in `MainViewModel.Init`) makes `InstallReShadeAsync` deploy as the .asi for every install/update/Update All path, ahead of DLL overrides.
- While on: ReShade's DLL name dropdown (ReShade ⚙ › Setup) is disabled (reason on the "ReShade" label), and `ApplyManifestDllRenames` / `ReconcileDefaultNaming` skip the ReShade rename. Off: name = user DLL override → manifest name → API default; `ReShade64.dll` if OptiScaler holds that name.
- Hidden for Vulkan games (global layer). Separate from the ShortFuse auto-config, which renames to `Reshade64.asi` on its own.

## GAC Symlink Games (XNA Framework)
- **Terraria recovery** (27 Dec 2026). Verify both GAC targets before changing either, including dangling and relative links. `.rhi-gac.json` in the game folder records the installed DLL and INI hashes and any pre-merge INI bytes. Preserve edited or locked INIs. Legacy DLLs require a matching link and ReShade markers. Update All requires both links and reuses them. Keep the file transaction open through shader sync and avoid a second generic uninstall.
- Games load DLLs from GAC (`C:\Windows\Microsoft.NET\assembly\GAC_32\...`)
- Manifest field `gacSymlinkGames`: game name → GAC directory path
- Install creates symlinks from GAC to staged files. Both install AND uninstall require admin.
- No RsRecord created — uninstall checks `GetGacSymlinkPath` instead.

## ReShadePreset.ini Convention
- ONLY called from dedicated "Deploy ReShadePreset.ini" button in RS cog dialog
- Full `File.Copy(..., overwrite: true)` — no merge
- NOT called during install, Update All, Mass INI Deploy, or other paths

## Addon Manager
- Deploy name priority: `DeployFileName` → `OriginalName` (from zip) → URL filename → sanitized name
- Staging always uses sanitized name. Original name only for deployment.
- Stale removal must track ALL naming variants.
- `addon_deployments.json` tracker: only deletes tracked files; user-placed untouched.
- Auto-backfill migration: re-downloads zip addons with missing `OriginalName` on startup.
- `FileSystemWatcher` only fires `Created` — overwrites require delete-then-create pattern.

## Peak Nits (ToneMapPeakNits)
- Global setting in `[renodx-preset*]` sections. Static cache on `AuxInstallService`.
- Preset filter: only checked preset numbers receive the value.
- Auto-creates missing `[renodx-preset{N}]` sections for checked presets not in INI.
- **Key spelling depends on the mod**: Unity / generic RenoDX mods save `toneMapPeakNits` / `toneMapGameNits` / `toneMapUINits`, others (e.g. UE-Extended, Lies of P) `ToneMapPeakNits`. ReShade's ini is case-sensitive. `ParseIni` is case-insensitive and merges the two (keeps the first spelling, last value), so **never use ParseIni/WriteIni for preset keys**. All preset-key reads/writes go through `Services/RenoDxPresetIni.cs` (`Read` / `Write(path, key, value, presets?)`, line by line): read the lower-case spelling first when both exist; the mod's spelling comes from its addon (`SpellingsForMod`: renodx-*.addon* beside reshade.ini / in AddonPath contain the key as ASCII, e.g. renodx-unityengine only `toneMapPeakNits`, renodx-ue-extended only `ToneMapPeakNits`; cached by size + date; the Unity addon is 155 MB, so call it off the UI thread); known = write only that spelling and remove the other from written sections, unknown (no addon / both / neither) = write every spelling present and both where neither exists; `presets` = only those numbers, missing ones created. Used by `ApplyPeakNits` (global, preset filter), the RenoDX ⚙ nits row and Display modes (`DisplayModeItems.ReadRdx` / `WriteRdx`). Before Nov 2026 the first two wrote only capital-T via ParseIni: Unity mods (AI Limit, reported by a user) ignored RHI's value and a hand-added `toneMapPeakNits` line got merged away. Tests in `CoreLogicTests` (ApplyPeakNits_*).
- **`ParseIni` keeps `[renodx-preset*]` keys case-sensitive** (30 Nov 2026): those sections parse into an `OrderedDict(StringComparer.Ordinal)` (`AuxInstallService.IsCaseSensitiveSection`), and the `OrderedDict` copy constructor keeps the source's comparer. Before, every ParseIni / WriteIni rewrite of reshade.ini (Unity / UE placeholders, hotkeys, template merge...) merged `toneMapGameNits` into `ToneMapGameNits`, so a user template with both spellings lost one on RenoDX install. Every other section stays case-insensitive. Tests `RenoDxPresetCaseTests`.

## Shader / add-on modes have one resolver (Dec 2026)
- `Services/ReShadeModes.cs` (pure, tests `ReShadeModesTests`) decides what a game gets from its mode: Global, Custom (shaders), Select, `GlobalSelect` (shown "Global + Select": the global set plus the game's own), Off. Everything that deploys goes through `MainViewModel.ResolveShaderSelection` / `ResolveAddonSelection(card)`; never work the mode out again. The start / Refresh sync once did, and gave games with add-ons Off the global ones back.
- In Global + Select the pickers show the global items locked (dimmed, left out of the result), so only the extra ones are saved and later changes to the global set reach the game. `GlobalAddonsBeside`: DLSS5 Tool and DLSS Tool (ShortFuse) can't be together, the game's own pick wins.

## Vulkan layer without administrator rights (Dec 2026)
- **A timer never shows an administrator prompt.** `AutoUpdateService.MayUpdateVulkanLayer`: the periodic and retry passes leave the layer alone; start and Refresh ask once per staged build (`vulkan_layer_tried.json`). The update mark stays and Update All still asks. `CustomReShadeHashService.CheckAndRedeploy(userStarted:)` follows the same rule for a changed Custom DLL.
- `SyncVulkanLayerAsync` returns whether the layer matches now; a false must not end as "Up to date".

## Luma and ReShade
- Luma's first settings (HDR on, peak brightness) are written on the first install, a change of format, or when reshade.ini / its `[Luma]` section / Luma.toml is gone. Updates and reinstalls keep the user's.
- One Luma record per game folder. Files of the game's own at a Luma path are kept as `.original`.

## Shader deployment and cache discovery (27 December 2026)

- Both Vulkan install routes capture card settings before dispatching file work through MainViewModel.DeployVulkanFilesAsync. Keep the per-folder gate through awaited shader deployment and pass InstallLifetime for shutdown.
- Use one PresetShaderBatch per sequential mass deployment. Read successful destination files for each game. Matching names can have different techniques. Catalogue and inventory changes invalidate cached requirements. Resolve each card's own selection separately.
- Use GetAllPackCacheStatesAsync for a catalogue-wide query. A single archive listing still requires checking every recorded staged file.

## DirectX install and shader recovery (28 December 2026)

- Keep the shader folder gate through the final DirectX proxy, INI and record write. Only commit the mirror after persistence succeeds. Do not delete a managed shader marker until its contents have been removed. An early recursive delete can strand a locked effect and block restoration of the user's original folder.
- Check ShaderSyncResult.Completed at on-demand call sites. Problems includes blocked folders, unavailable content and removal failures. Only busy skips justify waiting on pack locks. Normalize selected IDs case-insensitively before constructing exclusion dictionaries.
