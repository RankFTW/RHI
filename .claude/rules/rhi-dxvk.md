---
paths:
  - "**/*Dxvk*"
  - "**/*dxvk*"
---

<!-- Shared by Claude and Gemini: see AGENTS.md. Claude auto-loads this file for the paths above; Gemini reads it by topic. -->

# DXVK Knowledge

## Variants & Staging
- 3 variants: Development (nightly.link), Stable (GitHub releases), LiliumHdr (EndlesslyFlowering/dxvk)
- 3 staging folders: `dxvk-development/`, `dxvk-stable/`, `dxvk-lilium/`
- `DxvkService` holds no current variant or preset: every staging, check, install, update and conf call takes a `DxvkVariant` (and the Lilium preset). Folders come from `GetStagingDirForVariant(variant)`
- `EnsureStagingAsync` runs one download at a time (`_stagingGate`): all variants extract through the same temp folder
- Temp extraction uses fixed path `%TEMP%\RHI_dxvk_extract` (not random GUID) — prevents Windows Defender re-flagging
- Lilium archive structure: `normal/x64/*.dll` and `normal/x32/*.dll`
- `FormatVersionForDisplay()` trims Lilium tags to just the mod version (e.g. "0.3.3")

- **Startup staging only when used** (Nov 2026): `ShouldAutoStageDxvk` (`MainViewModel.AutoStaging.cs`) skips the startup/background `EnsureStagingAsync` when `dxvk_installed.json` has no records or `AntivirusGuard` has DXVK blocked; installs still stage on demand. Same for Universal MFG Unlocker (`ShouldAutoStageRtx40Mfg`, `Rtx40MfgInstalledAs` empty). Antivirus was flagging the 32-bit DLLs for users who never used DXVK.
- `IsStagingReadyForVariant` checks all 5 DLLs (d3d8, d3d9, d3d10core, d3d11, dxgi) in both x64 and x32. A completed download is re-checked after 3 s (`AntivirusGuard.VerifyStagedAsync`); missing files = antivirus, recorded in `%LocalAppData%\RHI\av_blocked.json`, the user is told once (`MainWindow.AntivirusNotice.cs`), and automatic downloads pause until a user install succeeds (or, for MFG, a new version).

## Direct Mode (All Variants, DX8/DX9)
- ALL variants use direct mode: DXVK deployed as `d3d9.dll` directly, ReShade uses Vulkan implicit layer
- Proxy mode (`dxgi_dxvk.dll` + `[PROXY]` section) eliminated for new installs
- DX10/DX11: standard mode, DXVK as `dxgi.dll`, ReShade switches to Vulkan layer
- Legacy `IsProxyMode = true` records still handled on uninstall (cleanup of proxy DLL + `[PROXY]` section)

### Install Flow (DX8/DX9)
1. Remove existing legacy proxy + `[PROXY]` section if present (migration)
2. Clear `d3d9.dll` with `PrepareDx9Target`: DXVK's own (reinstall; "own" = the DXVK record lists `d3d9.dll`, `RecordOwnsD3d9`; a hand-installed or other mod's DXVK is a foreign file) = replaced, backups kept; ReShade = moved to `.reshade_backup` (an existing one is never replaced); anything else = `.original` + `BackedUpFiles` (refused when `.original` already exists). Reinstalls merge the old record's `BackedUpFiles` (`MergeBackedUpFiles`, standard mode too). Before Nov 2026 a reinstall copied DXVK over `.reshade_backup`. A failure before the record is saved puts the moved file back (`UndoDx9Target`)
3. Deploy DXVK as `d3d9.dll`
4. Deploy `dxvk.conf` (Lilium: HDR preset content, Dev/Stable: `DefaultDxvkConfContent`)
5. Ensure Vulkan layer ReShade installed (`VulkanLayerService.InstallLayer()`)
6. Deploy `reshade.ini` (Vulkan variant, NO `[PROXY]` section) + Vulkan footprint
7. Deploy shaders
8. Lilium only: Set NVIDIA profile settings (Present Method + DirectFlip)

### Uninstall Flow (DX9)
1. Delete DXVK `d3d9.dll` + `dxvk.conf`
0. `UninstallPreflight` first: any record file a running game holds = nothing changed, record kept, `UninstallAsync` returns the reason (null = done)
2. Reinstall ReShade as local `d3d9.dll` (from `.reshade_backup` or staging; a `.reshade_backup` that is DXVK is deleted, not restored). An RsRecord is only made when `d3d9.dll` is ReShade (step 3 may have put the game's own file back)
3. Delete reshade.ini entirely, then recreate via `MergeRsIni` (standard DX mode) only when `d3d9.dll` is ReShade; when the game's own `d3d9.dll` came back, no reshade.ini is written and saved ReShade records for `d3d9.dll` are removed
4. Remove Vulkan footprint
5. Lilium only: Clear NVIDIA profile settings
6. Re-resolve `GraphicsApi` back to DirectX9

## Persistence on Restart
- Uses `dxvkRec.InstalledDlls.Contains("d3d9.dll")` to force `GraphicsApi = Vulkan` and `VulkanRenderingPath = "Vulkan"` for ALL DX9 DXVK installs
- `IsDxvkToggleVisible` uses `DxvkRecord?.InstalledDlls.Contains("d3d9.dll")` to stay visible
- DxvkRecord IS persisted (`dxvk_installed.json`) — source of truth for Lilium HDR mode across restarts
- `RsStatus` must be derived from `reshade.ini` presence when `RequiresVulkanInstall` is true and no aux RS record exists

## Lilium HDR Conf Tiers
- 6 presets for DX9 (0=safest → 5=experimental), 7 for DX10/DX11 (0=safest → 6=fully experimental)
- DX9 uses `d3d9.*` prefix + `enforceWindowModeInternally = disabled`
- DX10/DX11 uses `d3d11.*` prefix, includes `_SRGB` and `_TYPELESS` render target variants
- RHI deploys Level 0 (safest) by default. Per-game via `LiliumPresetOverrides`
- Pass `GetLiliumPreset(name, store)` to `InstallAsync`, `UpdateAsync` and `CopyConfToGame`
- Lilium presets are the COMPLETE dxvk.conf — `DefaultDxvkConfContent` is NOT prepended

## Per-Game Variant Override
- Pass `ResolveDxvkVariant(name, store)` to the service. Never add a shared "current variant" again: until Dec 2026 it was swapped around awaits, so two games working at once could get each other's DXVK
- UI: Single ComboBox (Off, Development, Stable, Lilium HDR). "Off" = `HandleDxvkToggleAsync(false)`
- Global DXVK Variant selector removed from Settings page — variant selected per-game directly

## Pitfalls

### card.GraphicsApi = Vulkan breaks API checks
Any code checking `card.GraphicsApi` for DX9 vs DX11 on a Lilium HDR game must use the DLL-based check instead: `DxvkRecord.InstalledDlls.Contains("d3d9.dll")` → DX9, else DX10/DX11.

### BuildCards ordering
Vulkan RS detection runs BEFORE the DXVK block. Fix: second RS Vulkan check immediately AFTER the DXVK block.

### Update fails with "does not support Vulkan"
`UpdateAsync` uses `existingRecord.IsLiliumHdrMode ? GraphicsApiType.DirectX9 : card.GraphicsApi` for staging folder resolution.

### UpdateAsync must rewrite dxvk.conf
If `existingRecord.IsLiliumHdrMode`, rewrite `dxvk.conf` with current preset after updating DLLs.

### Standard DX10/DX11 uninstall leaves Vulkan footprint
Delete `RDXC_VULKAN_FOOTPRINT` unconditionally BEFORE calling `SwitchReShadeForDxvkAsync`.

### Lilium HDR uninstall must re-resolve GraphicsApi
`HandleDxvkToggleAsync` must re-resolve API after uninstall using `_DetectAllApisForCard` + `DetectGraphicsApi`.

### Default variant
`MainViewModel.GlobalDxvkVariant()` always returns `DxvkVariant.LiliumHdr` (the old global `DxvkVariant` setting is ignored since its Settings dropdown was removed); `ResolveDxvkVariant` checks `DxvkVariantOverrides` first and falls back to `LiliumHdr`.

### EnsureStagingAsync skip guard
Guard must be `if (IsStagingReadyForVariant(variant) && !HasUpdate(variant)) return;` — allows re-staging when an update is detected. `HasUpdate` is per variant and only staging clears it (downloaded, already current, or held by `PulledReleases`), never an install. The old version stays staged until the new one is extracted; `UpdateAsync` returns false when the download failed.

### Update All per-game variant
`UpdateAllDxvkAsync` passes each game's own variant and Lilium preset to `UpdateAsync`, which stages what it needs.

### Update check ignores per-game variants
Must discover all distinct variants in use, check each independently, flag only matching cards.

### CheckForUpdateGitHubAsync wrong repo
Uses `LiliumGitHubApi` when `variant == LiliumHdr`, not always `StandardGitHubApi`.

## Lilium HDR Required NVIDIA Profile Settings
- "Present Method - (Vulkan/OpenGL)" (`0x20D690F8`) → `0x00000001`
- "Present Method - (OpenGL/DX)" (`0x20324987`) → `0x00080004`
- Set on install, cleared on uninstall

## Lilium HDR Shaders Limitation
Most Lilium HDR shaders don't work on DX9 (require SM4+, DX9 ReShade compiles SM3). Only `lilium__sdr_trc_fix.fx`, `lilium__cas_hdr.fx`, `lilium__filmgrain.fx`, `lilium__rcas_hdr.fx` work. Use PumboAutoHDR for DX9 HDR shaders.

## OptiScaler Coexistence (DX10/DX11)
- When OptiScaler uses one of DXVK's names (usually `dxgi.dll`), that DLL goes in OptiScaler's plugins folder, which OptiScaler then loads: `OptiScaler\plugins` on OptiScaler 10 builds, `<game>\plugins` on 0.9 Stable (`OptiScalerService.GetPluginsDir`; never create `OptiScaler\` for 0.9). Listed in `DxvkInstalledRecord.PluginFolderDlls`; found with `DxvkService.FindPluginCopy` (installed build's folder first, then the other; a root `plugins\` copy only counts when it's a DXVK file, because that folder can be the game's). Install refuses, and update skips, when a same-name file there isn't DXVK (`CanWritePluginCopy`). Install, update, uninstall, preflight (checks both folders), detection and the folder mover (Inventory: root copy only; `OptiScaler\` moves whole) all go through these helpers. Details: OptiScaler "DXVK coexistence" in `rhi-install.md`.

## Failed installs and dxvk.conf (Dec 2026)
- A first DX10/DX11 install that fails before its record is saved is undone (`StandardInstallUndo`, `UndoStandardFiles`): only files whose name was free are deleted, backups go back, ReShade returns to the local DLL. A reinstall isn't undone (its record still stands). DX9 has its own undo (`UndoDx9Target`).
- A `dxvk.conf` RHI didn't write goes to `dxvk.conf.original` and into `BackedUpFiles`; uninstall deletes RHI's conf **before** restoring backups.

DX9-11 records use DllHashes for deployed files, including copies moved between OptiScaler plugin folders. Legacy records lack hashes and require DXVK identification. Check ownership before the first mutation. DX8 has its own paired inventory.
