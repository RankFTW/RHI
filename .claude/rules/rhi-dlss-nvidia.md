---
paths:
  - "**/*Dlss*"
  - "**/*Streamline*"
  - "**/*DlssPreset*"
  - "**/*NvidiaProfile*"
  - "**/*Nvidia*"
---

<!-- Shared by Claude and Gemini: see AGENTS.md. Claude auto-loads this file for the paths above; Gemini reads it by topic. -->

# DLSS, Streamline & NVIDIA Profile Knowledge

## DLSS & Streamline Management
- **Components**: DLSS SR (`nvngx_dlss.dll`), DLSS RR (`nvngx_dlssd.dll`), DLSS FG (`nvngx_dlssg.dll`), Streamline (`sl.*.dll`)
- **Detection**: Recursive scan of game folders during `BuildCards` (background thread only). Results cached in `dlss_trusted_paths.json`.
- **Storage**: `%LocalAppData%\RHI\DLSS\{version}\`, `DLSS-D\{version}\`, `DLSS-G\{version}\`, `Streamline\{version}\`
- **Manifest**: `dlss_manifest.json` (separate from main manifest). Fetched with ETag caching.
- **Backup**: `.original` extension per game. Never overwrite existing `.original` — first backup is always the true game original.
- **"Default" / Restore vs shared-file owners** (`DlssStreamlineService.RestoreBlockedReason`): a bare file name in `rhi_install.txt` means the file in that manifest's own folder, except for ShortFuse and DLSS5 Tool (`DetectedPathOwners`), which deploy over the detected DLL in any subfolder but record it by bare name. Relative keys (RTX Encore `plugins
vngx_dlssnr.dll`) match by relative path. Treating every bare name as "any folder" made OptiScaler's root `nvngx_dlss.dll` block Default for a UE game's own DLSS in `Engine\Plugins`. `Restore` returns false when refused, `RestoreStreamline` / `RestoreAll` return how many files were kept; callers show a message and must not clear the user's version choice on a refusal. `RestoreStreamline` still restores the rest from the AppData zip when some sl.*.dll are kept, skipping the kept ones.
- **NR Cost Scaler**: every read of the NR version (detection, trusted cache, cache load, card refresh, auto-update) goes through `DlssNrCostScalerService.ResolveRealNrDllPath`, or the proxy's version shows and auto-update compares against it.
- **Cost Scaler uninstall runs before every NR method switch / removal**, installed or not. Without `nvngx_dlssnr_real.dll` it deletes `nvngx_dlssnr.dll` only when it's the proxy (`IsProxy`: `nvngx_dlssnr.ini` beside it, or identical to the staged proxy). It used to delete it unconditionally, so removing ShortFuse took the real NR DLL that MFG Unlock's DLSS 5 still owned (Nov 2026).
- **Streamline deployment rule**: Only replace `sl.*.dll` files that already exist in the game folder.
- **NR DLL cache lookup is exact** (`DetailPanelBuilder.ResolveCachedNrDllPath`): `DLSS-NR\<full version, / and \ as ->\` (what `EnsureSpecificDlssnrCachedAsync` writes), then the legacy nested-slash folder. Never strip the "(...)" label or match by prefix: the manifest has "310.9.16" (NVIDIA's) and "310.9.16 (20/30/40/50)", and a prefix match returned the cached one for the other, so NVIDIA's never downloaded (Nov 2026). Not cached = null, and callers download.

### Service & ViewModel
- `DlssStreamlineService` (partial class: `.cs`, `.Detection.cs`, `.Swap.cs`). Singleton DI.
- `GameCardViewModel.DlssStreamline.cs` — stores `DlssDetectionResult`, version strings, computed properties.
- Detection NOT in `LoadCacheAndBuildCardsAsync` — only background scan.

### DLL Location & Scanning
- DLLs can be anywhere in game install tree. Detection recursively searches.
- WindowsApps: manual per-directory walk with try/catch (AllDirectories throws on first restricted folder).
- `ResolveSearchRoot()`: `Binaries` → grandparent (UE), `Bin` → parent (CryEngine). Guard: don't go to grandparent if parent is known store folder.
- No `Binaries`/`Bin` in the path → `FindUnrealGameRootAbove` climbs up to 2 levels to a folder with `Engine\Plugins` or `Engine\Binaries` (PBZ manual/override at `platform\steam`, DLLs in `{root}\Engine\Plugins`). Never climbs into a store library folder or a drive root.
- **Folder limit** (`MaxVisitedDirs` = 1500 per search, since 2.9.7): the search is depth-first and alphabetical, so a huge folder can use it up before the exe's folder is reached (DCS World: `Bazar` before `bin`, issue #257). `Detect` then searches the install folder separately and logs "search stopped early". DLLs outside the install folder can still be missed that way: use `dlssPathOverrides`.
- OptiScaler detection: skip DLLs in directories containing `OptiScaler.ini`.

### Mod-owned DLSS copies
- **Per-file exclusion**: DLLs listed in `rtx-encore-runtimes\nvidia\rhi_installed.txt` in their own folder (RTX Encore's NVIDIA files for games without DLSS, `RtxEncoreNvidiaMarker`) with a matching size are never counted (`SearchDirectory`, `DetectFromExactPath`; `TryFastDetect` rescans if a cached path is one). They sit beside the exe, so a folder exclusion can't be used. RTX Encore pins them by hash: a swap or auto-update would break it.
- `SearchDirectory` skips folders in `DlssStreamlineService.ModOwnedFolderNames` (`HSF_streamline`, `RTXMFG-Streamline`, `NR-Nexus`, `MFGUnlock-Helper64`, `MFGUnlock-Streamline`): mod-owned Streamline / DLSS runtimes aren't the game's. Counting them showed DLSS-G for games without it and let swaps / auto-update replace mod files. `PathsAreWithin` rejects trusted-cache entries inside such a folder (forces a rescan). Add other mods' private DLSS folders to that list.

### Caching
- **Scan skip cache** (`dlss_scan_cache_v2.json`): Games scanned 3× with no DLSS → auto-exempted. A detection bug that misses DLLs also skip-lists the game, and startup doesn't recheck it (only Refresh does): rename the file when fixing one, so users recover without a Refresh.
- **Trusted path cache** (`dlss_trusted_paths.json`): Games found at same paths 3× → fast `File.Exists` + `FileVersionInfo` (~1ms).
- `TryFastDetect` validates paths within resolved search root via `PathsAreWithin`.
- Full Refresh selectively invalidates trusted entries with null components.
- **Refresh rescans the selected game** (`RefreshAsync(selectedCard)` from `RefreshWithScrollRestore`): `ForgetGameScans` drops its engine / resolved-path / stamp / bitness / addon cache entries and `DlssStreamlineService.ForgetGame` its skip-cache and trusted-path entries, so BuildCards does a full scan of that game. The Check for updates button's Refresh doesn't.
- `dlssSkipGames` manifest field skips expensive scans immediately.

### Version Display Rules
- "None": component absent, ComboBox disabled
- v1.x SR/RR/SL: greyed out, disabled (incompatible with v2.x+)
- v1.x FG: enabled (can upgrade)
- `(D)` suffix = original/default version. Selecting it restores `.original` file.
- "Custom" deploys from custom folder. Marker file `_rhi_custom_streamline`.

### Download Timeouts
- 120-second `CancellationTokenSource` timeout on all swap downloads.

## DLSS Presets (NVIDIA Driver Profile)
- **Setting IDs**: SR `0x10E41DF3`, RR `0x10E41DF7`, FG `0x10E41DF1`
- **Values**: 0x00=Default, 0x06=F, 0x0A=J, 0x0B=K, 0x0C=L, 0x0D=M, 0x00FFFFFF=Latest Recommended
- SR Preset Override companion (`0x00634291`): N/A=0x00, Latest=0x01, Custom=0x02. Only for SR.
- "Default" must DELETE settings, not write zero (blocks inheritance). Use `DeletePreset`.
- **`profile.DeleteSetting` can't delete settings the driver hides** (`0x00634291`, Smooth Motion, RTX HDR `0x00DD48F*`): NvAPIWrapper calls the public DeleteProfileSetting (`0xE4A26362`), which answers -160 and leaves the value. `DeleteSettingRawNvApi` uses the newer one (`0xD20D29DF`), which deletes both kinds (measured on driver 621.47, Dec 2026); `DeletePreset` / `DeletePresetsBatch` fall back to it and only write a default if that fails too. EnumSettings doesn't list hidden settings either.
- **Restore / reset delete `DlssOverrideSettingIds`** (`ResetDlssOverrides`, `RestoreProfileDefaults`, `ResetGlobalProfile`): add every new DLSS / Streamline / MFG setting ID there, including ones only the NVIDIA App sets (Streamline override `0x10E41E06`, NR `0x10E41E05`).

- **Session reloads go through `SwapSession`** (Dec 2026): each `DriverSettingsSession` holds a copy of the whole profile database (~16 MB native, measured) until disposed; reloads used to drop the old one for the finalizer. `SwapSession` disposes it a minute later under `_sessionLock` (a caller may still hold one of its profiles). Never assign `_session` directly.

### Profile Matching (`FindProfile`)
1. Exact title match
2. Fuzzy title (strip ™, ®, colons)
3. Manifest `launchExeOverrides` exe match
4. Recursive exe scan → profile Applications match
5. Profile NAME == exe filename
- **Cache**: `_profileLookupCache` per session. Invalidated on session reload + `ApplyManifestProfileConfig`.
- **Changing the profile caches from outside** goes through `ChangeProfileCaches` (Dec 2026): it never waits for `_sessionLock` (callers are on the UI thread); the change is queued and the next `FindProfile` applies it first. Folder scans for a lookup run outside the lock (`ListExesIfNeeded`): holding it for a scan made other driver reads time out and show defaults.
- **Auto-create**: `CreateProfileForGame` if all passes fail. Commas stripped from name.
- **Profiles whose names differ only in case** (issue #180): NVIDIA ships some games twice (`Final Fantasy VII Rebirth` app `ff7rebirth_.exe` + `FINAL FANTASY VII REBIRTH` app `end/binaries/win64/ff7rebirth_.exe`). `_cachedProfiles` is case-insensitive and keeps the first, which the driver doesn't use (it prefers the path-qualified app). Name lookups go through `ProfileByName` (exact case first, `_exactProfiles` built from the session), and a match with a twin goes through `ResolveCaseTwin`: `_session.FindApplicationProfile(<full exe path>)` = the profile the driver really uses. A persisted cache entry naming a twin is matched again. A manifest `profileNameOverrides` entry still wins and is taken as written.
- **`EnsureExeRegistered`**: adds exe to existing profile's Applications list (only when `AutoCreateProfiles`).

### Manifest-Driven Presets
- `dlssPresets` field with `sr`, `rr`, `fg` arrays. `ApplyManifestPresets(manifest)` merges entries.
- `disabled: true` removes by name (except "Default").
- Called after manifest fetch in both init paths. `Initialize()` must run in BOTH cached and non-cached paths.

## DLSS Render Scale Override
- SR mode: `0x10AFB768`, SR custom: `0x10E41DF5`
- RR mode: `0x10BD9423`, RR custom: `0x10C7D4A2`
- Mode values: 0x03=Default, 0x04=DLAA, 0x02=Quality, 0x01=Balanced, 0x00=Performance, 0x05=UltraPerf, 0x06=Custom
- Custom values: percentage as uint DWORD (33=0x21, 50=0x32, 67=0x43, 100=0x64). 0x00=Off.
- Reset: mode to 0x03, custom to 0x00.
- **DeletePreset fallback**: render scale mode default is `0x03` (NOT 0x00 which = Performance).

## DLSS "Latest DLL" Driver Override
- SR: `0x10E41E01`, RR: `0x10E41E02`, FG: `0x10E41E03` — Off(0)/On(1)
- When On, driver injects its own DLSS DLL. UI greys out version ComboBox.
- Quick Apply skips components with driver override active.

## Multi Frame Generation (MFG)
- FG Mode Override (`0x10308298`): Off=0x00, Fixed=0x02, Dynamic=0x04
- MFG Generation Factor (`0x104D6667`): App-controlled=0x00, 2x=0x01, 3x=0x02, 4x=0x03, 5x=0x04, 6x=0x05
- MFG Dynamic Max Frame Count (`0x10562D0F`): Off=0x00, 3x=0x02 through 6x=0x05
- MFG Dynamic Target FPS (`0x10CF4125`): Off=0x00, Max Refresh=0x01000000, or FPS as uint
- FG Prioritization (`0x10E41DF6`): Quality=0x00, Smoothness=0x01, Unspecified=0x02
- Writing 0 to MFG Dynamic Max/Target blocks global inheritance — use `DeletePreset` instead.

## FPS Limiter V3
- Setting ID: `0x10835002`. Value: 0=Off, any uint=FPS cap.
- Background variant: `0x10835005`.
- RL/DC auto-disable driver FPS cap on install, delete on uninstall.
- Per-game UI: Driver Settings › Other › FPS Limit. "Global" = no value on the game profile (`ClearPerGameFpsLimit`, raw delete); "Off" writes 0 (overrides a global cap).
- `GetPerGameFpsLimit` uses `GetOwnSettingRawNvApi`: NvAPI_DRS_GetSetting also returns values inherited from the base profile, so check settingLocation (offset 4108, 0 = this profile) to tell "own value" from "inherited".

## Driver Profile Settings (VSync, Latency, Smooth Motion, Power, ReBAR)

### Setting IDs
- VSync Mode: `0x00A879CF`, Tear Control: `0x005A375C`
- Power Management: `0x1057EB71`
- Latency ULL Enable: `0x10835000`, ULL Mode: `0x0005F543`, Pre-Rendered Frames: `0x007BA09E`
- Smooth Motion Enable: `0xB0D384C0`, APIs: `0xB0CC0875`, Flip Pacing FS: `0xB03A4546`, Win: `0xB03A4547`
- ReBAR Feature: `0x000F00BA`, Expr Modes: `0x00C09D09`, Size Limit: `0x000F00FF` (BINARY/QWORD)
- G-Sync Mode: `0x1194F158` (App) + `0x1094F1F7` (Global)
- **Per-game G-SYNC off** (`SetPerGameGSyncEnabled`): writes all five settings Profile Inspector shows for the game: Global Feature `0x1094F157`=0, Requested State `0x10A879AC`=1, Application State `0x10A879CF`=1, **Application Mode `0x1194F158`=0 and Global Mode `0x1094F1F7`=0** (without the two modes G-SYNC stayed on, Nov 2026). On deletes all five. `GetPerGameGSyncEnabled` = disabled only when Requested State is Force Off AND the game's OWN Application Mode is 0 (`GetOwnPreset`, settingLocation check: `GetPreset` returns 0 for "not set"), so games turned off with only the three state settings read as enabled. Per-game export includes the two modes.
- **Per-monitor "Allow G-SYNC"** (NVIDIA app System › Displays › G-SYNC switch, needed for unvalidated G-SYNC Compatible monitors; the global / per-game G-Sync settings can't do it): ⚙ beside Settings › Driver Settings › G-Sync (`SettingsHandler.GSyncMonitors.cs`). **It's a DRS profile per monitor** named `0x<EDID bytes 8-9 LE>:0x<bytes 10-11 LE>` (MSI MPG343CQR = `0x6936:0x3DB2`; `GSyncMonitorService.ProfileNameFromEdid`, tests `GSyncMonitorProfileTests`) with `0x1194F158` = 1 allowed / 0 off (`DlssPresetService.MonitorGSync.cs`). Validated monitors have predefined profiles (~970, also `0x106D5CFF`=1); for others the NVIDIA app creates the profile on first use, so RHI creates it when missing. Writing needs no admin. **The driver reads it only when it starts**: a GPU restart (`pnputil /restart-device`, admin) or a Windows restart applies it; a refresh-rate change doesn't. Found by dumping all ~8,100 DRS profiles with the switch on and off (Nov 2026; the save went to `nvdrsdb1.bin`: the driver alternates `nvdrsdb0/1.bin`, so diff the newer one). Live state = `NvAPI_DISP_GetAdaptiveSyncData` (`0xB73D1EE9`, flags bit 0 = disabled; no admin). **Dead ends**: `NvAPI_DISP_SetAdaptiveSyncData` disable doesn't persist (reverted within seconds); `nvlddmkm\State\DisplayDatabase\<monitor>\MonitorDataRegistryKey` (20 bytes, allow flag at offset 12, byte-sum checksum; SYSTEM-only, and non-elevated `reg export` silently skips it) is only the driver's copy, rebuilt from the profile at every start, even when written with the GPU disabled; `Nv_MultimonState` changes too but is a multi-monitor log.
- **GPU restarts from RHI** (G-SYNC ⚙ `GSyncMonitorService.RestartGpuAsync`, DLDSR Apply / smoothness `DldsrService.RestartGpuAdapterAsync`): **never call NVAPI display functions (NvAPI_Initialize, EnumNvidiaDisplayHandle, GetAdaptiveSyncData) in RHI's process in the seconds after the restart**: reading the monitors 6-12 s after it left the whole window without text or images (empty boxes only; Nov 2026). Tested with screen captures: an outside restart with RHI open (main page or Settings), a real G-SYNC change and the ⚙'s NVAPI calls before the restart were all fine. Follow DLDSR's flow: close any dialog first, restart, wait ~12 s, touch nothing NVAPI; show the result in the status bar and let the user reopen the ⚙ to see the live state. Every restart path shows `GSyncMonitorService.OverclockResetNote` (a driver restart resets GPU overclocks / undervolts: reapply them).
- Preferred Refresh Rate: `0x0064B541`

### Elevation Requirements
- **Requires admin**: ReBAR (Feature, Mode, Size), CPU Expr Modes, Smooth Motion APIs/Flip Pacing
- **Does NOT require admin**: VSync, Power Management, Smooth Motion Enable, Pre-Rendered Frames, DLSS presets/render scale

### ReBAR
- Feature+Mode use `SetReBarElevated` fallback. Size Limit is BINARY type — use PS helper.
- `NvAPIWrapper` crashes on BINARY settings during enumeration. Never enumerate `profile.Settings` on profiles with binary settings.
- Size limit reads go through raw NVAPI (`DlssPresetService.ReBar.cs`; newer drivers throw on GetSetting for BINARY). The old in-memory `_rebarSizeLimitCache` is gone.
- Global+Per-Game pattern: "Global (On/Off)" only on Enable dropdown.

### Low Latency
- Off: PreRendered=0, Enable=0, Mode=0. On: PreRendered=1, Enable=0, Mode=1. Ultra: PreRendered=1, Enable=1, Mode=2.
- Newer function ID `0x8A2CF5F5` needed for ULL Enable/Mode (legacy `0x577DD202` returns SETTING_NOT_FOUND).

### Raw NVAPI
- SetSetting primary: `0x8A2CF5F5` (5 params), legacy: `0x577DD202` (3 params)
- GetSetting primary: `0xEA99498D`, legacy: `0x73BF8338`
- NVDRS_SETTING struct: 12320 bytes, Pack=8. settingType at offset 4104, currentValue union at offset 8220.
- BINARY type: settingType=1, data at union offset = `[int32 length][data bytes]`
- `QueryInterface` requires `NvAPI_Initialize` (`0x0150E828`) first.

### PowerShell Helpers
- Hex values > `0x7FFFFFFF` must use unsigned decimal equivalents.
- `GetDelegateForFunctionPointer` requires non-generic delegate types (define in `Add-Type`).
- PS helper for BINARY writes uses `$profile.SetSetting([uint32]0x000F00FF, $bytes)` — works in fresh process.
- `SetReBarSizeLimitViaPs`: pass actual NVIDIA profile name (from `FindProfile`), not RHI game name.

### Export/Import
- Export only checks profiles for games in RHI (~80), not all ~7800 cached profiles.
- Do NOT filter by `!= 0` — many settings use 0 as meaningful value.
- Base profile import must use raw API FIRST (NvAPIWrapper `SetSetting` silently fails for many settings).
- `profile.Applications` and `profile.Settings` can throw — wrap in try-catch.

### Profile Restore to Defaults
- `profile.DeleteSetting(settingId)` per setting — removes user overrides while keeping profile intact.
- Hidden settings need `DeleteSettingRawNvApi`. Never write 0: that stops the game following the global profile.
- `NvAPI_DRS_RestoreProfileDefault` is not used. RHI used to look it up with a wrong ID (`0xFA5B6166`; the real one is `0xFA5F6134`), so it never ran and the per-setting delete has always been the real path.
- Warning before restore (irreversible).

### Shader Cache Global Settings
- Cache Size: `0x00AC8497`, Pre-Compile: `0x00EAD189` — set on `_session.BaseProfile`.
- Base profile reads: raw API first, NvAPIWrapper fallback. Global defaults when at 0: Cache=16GB, PreCompile=Low.
- **Compile now** (`NvShaderCompilerService`, Settings row from `SettingsHandler.ShaderCompile.cs`): runs the driver's `NvOSC.exe -runTool -resUtil=MIN|MED|MAX` (no `-resUtil` = the Pre-Compile DRS level), found via the NVIDIA display adapter's `UserModeDriverName` folder in the display Class registry key. **Working folder must be the driver folder** (it loads `nvgpucomp64.dll` / `NvMemMapStoragex.dll` by relative name; otherwise exit 3). No admin needed; compiles the user's DXCache (Local + LocalLow). Stop = kill NvOSC.exe (the NVIDIA App does `taskkill /F`). The idle task is `NVIDIA Shader Compiler` (`NvOSC -register` / `-deregister`).
- **Idle task repair** (`NvShaderCompilerService.IdleTask.cs`, Dec 2026, reported by SiriusBlack1971): NvOSC.exe registers the idle task `NVIDIA Shader Compiler` itself (`-register` / `-deregister`, built-in XML: idle 1 min, stop when idle ends, InteractiveToken, per-user) with its own DriverStore path. An **Express** driver install keeps pre-compile On, so nothing re-registers it: the task keeps running the old driver's NvOSC.exe until Windows purges that package, then nothing runs (a Clean Install resets pre-compile to Off, which removes the task). On every start (`DriverCheckAfterScanAsync`, background) RHI finds the task in any Task Scheduler folder via COM and, if its `<Command>` isn't the current driver's NvOSC.exe, runs the current one with `-deregister` then `-register` (working folder = driver folder) and logs the result. Skipped while NvOSC is running. NvOSC crashes (`c000000d` in `TpReleasePool`, ~5 s after start, in pairs) seen by the same user are NVIDIA's bug, likely when the task is stopped as the PC leaves idle; the 48 GB cache size theory is unproven. The fallback driver-folder search must match `nv*.inf_amd64_*`: some systems use `nvmdi.inf`, not `nv_dispi.inf`.
- **NvOSC logging** (found by disassembly, tested on driver 621.02): off by default and controlled by two DRS settings on the **Base Profile** (read with `NvAPI_DRS_GetSetting`, not the registry): `0x00EAD177` (DWORD, `1` = on; anything else or missing = off) and `0x00B7B8AC` (**BINARY**: length at offset 8220, ANSI folder path at 8224; default `c:`, i.e. the C:\ root, which a normal user can't write to). **Writing either needs admin** (`-137` INVALID_USER_PRIVILEGE otherwise); NvOSC itself still runs unelevated. Log file = `<folder>\logs_<NvOSC pid>.txt`, written live, one set of lines per app: `<id> proccessing started.` / `<id> cache exe: pbz.exe` / `<id> proccessing completed.`, then `Summary (local dir): applications=N`, done for Local then LocalLow, ending `OscTool ran successfully`. No percent or time estimate. The source caches look like the `0002*.nvph` files in each DXCache folder (4 files = `applications=4` in one test), so N can probably be counted before the run starts. It prints nothing to stdout/stderr or OutputDebugString. **NvOSC locks its log (no read sharing) until it exits, so it can't be used for live progress.** Compile now gets progress another way, no admin needed (`NvShaderCompilerService.Progress.cs`): NvOSC processes the `0002<id>.nvph` files (Local DXCache, then LocalLow; folder order) one at a time and keeps the current one open; Restart Manager (`RmGetList`) tells which one, everything before it is done. Each cache file's header = `nvph` magic, exe name (ASCII, null-terminated) at byte 17. Each Restart Manager check takes ~50 ms, so only the current file and up to 8 after it are checked, about once a second.

### Quick Apply v1.x Guard
- SR/RR: skip if `StartsWith("1.")`. FG: NO guard (can upgrade). Streamline: skip if v1.x.
- Also skips components with driver override active.

## Texture Filtering (Driver Settings, v2.9.6)
- `DlssPresetService.TextureFiltering.cs`; UI `DetailPanelBuilder.Overrides.DriverSettings.Texture.cs`, second row of the Driver grid (row 1, col 0). Tabs `ReadColumns` orders by row then column.
- **LOD bias (DX)** `0x00738E8F` = bias x 8 as signed int (-1.0 = 0xFFFFFFF8). DX10+ games ignore it unless **Transparency Supersampling** `0x10D48A85` = `0x08` (replay mode all; NVPI-R "Full Transparency AA (DLSS Mods)"). `SetLodBias` also writes Negative LOD bias `0x0019BB68`=0 (Allow) and Auto LOD bias `0x00638E8F`=0. Default deletes them; the transparency value only when it's ours (0x08), and a user's own non-zero transparency value is never overwritten.
- **AF**: mode `0x10D2BB16` (0 app / 1 override) + level `0x101E61A9` (2/4/8/16). **Quality** `0x00CE2691`: High Quality 0xFFFFFFF6 (+ trilinear opt `0x002ECAF2`=1 Off), Quality 0, Performance 0x0A, High Performance 0x14.
- Reads use `GetOwnPreset` (0 is a real value). Deletes go through `DeleteOwn`: `DeletePreset` writes 0 when DeleteSetting fails, which it does for a setting that isn't there, so deleting an unset LOD bias would create +0.000.

## DLSS/Streamline Defaults (Quick Apply)
- 9 settings on `SettingsViewModel`. Empty/"Default" = don't change.
- `DlssDefaultsDialog.cs` for configuration. Quick Apply column in panel.

## DLSS/Streamline Auto-Update
- Compares manifest newest against `LastKnownNewest*`. Games at old baseline → swapped to new.
- First run seeds baseline without applying. Runs after `CheckForUpdatesAsync`.

## Batch Deploy
- `MassDlssDeployDialog.cs`. Eligible: `card.HasAnyDlssStreamline`. v1.x games greyed out.
- Skips games already at selected version. Downloads on-demand.
- Presets deployed independently of DLL versions.
- Panel rebuild needed after batch (code-behind, not data-bound).

## Digital Vibrance
- Service: `DigitalVibranceService.cs` — raw NVAPI P/Invoke.
- Function IDs: EnumDisplayHandle `0x9ABDD40D`, GetDVCInfoEx `0x0E45002D`, SetDVCLevelEx `0x4A82C2B1`
- Non-Ex fallbacks: Get `0x4085DE45`, Set `0x172409B4`
- Persistence: `DigitalVibrance` key in settings.json, restored on startup.

## profileNameOverrides
- Manifest field forces `FindProfile` to use specific NVIDIA profile name.
- Checked FIRST in `FindProfile`, before the persistent `nvidia_profile_cache.json` (and again in `FindProfileUncached`). Previously the cache won, so an override added after a game was first matched was ignored until Full Refresh (Metro 2033 Redux stuck on "Metro: Last Light Redux" via shared `metro.exe`).

## NVIDIA App override limits
- The NVIDIA App marks games it hasn't approved with `Disable_{FG,RR,SR,RR_Model,SR_Model}_Override` flags (`ApplicationStorage.json` as JSON bools, every `fingerprint.db` under `%LOCALAPPDATA%\NVIDIA Corporation\NVIDIA app\NvBackend\` as XML-ish `<...>1</...>` text) and undoes driver-profile DLSS overrides (RHI, Profile Inspector) on them. `NvAppOverrideLimitService.RemoveLimits` (Settings › Driver Settings › Profiles button, `SettingsHandler.NvAppLimits.cs`) clears them like JPersson77's nVAppAppApp.ps1: backup to `%LOCALAPPDATA%\RHI\NvAppBackup\<timestamp>\` (last 5 kept), regex replace (non-text files skipped), `fingerprint.db` set read-only, then restarts `NVDisplay.ContainerLocalSystem` + `NvContainerLocalSystem` via an elevated (`runas`) PowerShell. Driver / NVIDIA App updates can restore the flags; users re-run it.

## DLSS5 Feeder (Neural Rendering method, 2.0.0+)
- Install: `DetailPanelBuilder.NeuralRendering.Feeder.cs`. Add-on + `DLSS5_Feed.fx` from the Feeder zip; 32-bit games also get `host64\` (`dlss5-feed-host64.exe`, 64-bit ReShade, consumer, NR / SR DLLs).
- **Motion vectors / preset** (`Services/FeederPreset.cs`, tests `FeederPresetTests`; mirrors Feeder's `Install-DLSS5Feeder.ps1`): `DLSS5_MV_PROVIDER` is a per-effect key in the preset's `[DLSS5_Feed.fx] PreprocessorDefinitions` (ReShade.ini's global list is ignored for it; RHI's old global `=3` is removed). New install = 5 (built-in estimator, detected by `float4 BaseLevel(` in the .fx), else 3 for an older shader; a preset that already names a provider keeps it. LumeniteFX is only downloaded / deployed / selected for 3 or 4. The preset is **merged** (Techniques / TechniqueSorting + that one definition), never overwritten; it's only in the Feeder install record (removed on uninstall) when RHI created it. Status tag: Built-in motion vectors vs LumeniteFX via `FeederPreset.ReadGameProvider`.
- **NR DLL deploy** (`DeployNrDllSentinel`, DLSS5 Tool + Feeder host64, issue #133): missing → copy (0-byte `.original` only if none); RHI's copy (`.original` present) that differs from the picked version → replace (behind the Cost Scaler proxy via `ReplaceRealNrDll`); no `.original` = the game's own → leave. It used to return whenever `.original` existed, so a DLL removed later (Defender) was never restored and version changes never applied, while the owner was still recorded.
- **DX9 games** (`DetailPanelBuilder.IsDx9FeederGame`, issue #135): main API DX9, or DX9 detected without DX11 / DX12 (UE4 games list DX9 for a legacy shim). Every Feeder check uses it: ReShade forced to `dxgi.dll` on a fresh install, an existing `d3d9.dll` ReShade reinstalled as `dxgi.dll`, the dgVoodoo2 `D3D9.dll` deploy and its record, the checklist. They used to mix main-API and any-API checks, so a DX9 game whose main API came out as something else (AC Brotherhood: PCGW also lists OpenGL) got ReShade as d3d9.dll and then dgVoodoo2 over it. Tests: `FeederDx9RuleTests`.
- **Add-on and host must be from the same release** (2.0.0 IPC v12; they refuse each other otherwise). The shared `DLSS5 Feeder_host64.exe` in addon staging is written only by `AddonPackService` together with `.addon32`; versioned staging (`Renodx5AddonService.EnsureVersionStagedAsync`) keeps its host in its own folder. `FeederHostMatchesAddon32` re-downloads when the two staged files are >5 min apart.
- Feeder in a game is not auto-updated (not tracked by `AddonPackService` deployments); it changes on reinstall or the version combo. The author's NR fork is manifest `osForks.feeder-nr` (live menu changes from v0.8.93).

## RTX Video (VSR + Video HDR), Settings › Display & HDR (v2.9.7)
- Global video settings from NVIDIA App › System › Video (browsers / players, not games; game RTX HDR is the per-game profile setting above). `Services/RtxVideoService.cs`, card `SettingsHandler.RtxVideo.cs` (inserted after `DldsrControlCard`, re-read on every Settings open).
- **How the NVIDIA App does it** (decompiled `NVIDIA App\CEF\plugins\Base\NvCplDisplayPlugin.dll`, Nov 2026): loads `NVIDIA App\NvCpl\NvCpl.dll`, `NvCplApiInit(0,0)` (0 = ok), then `NvCplApiGetSetting` / `NvCplApiSetSetting(1, &ulong target = 0, id, buffer, size)` (0 = ok), then `NvCplApiExecute(0x10000, 0, -1)` to apply. Applies at once, **no admin**. The driver's own `System32\nvcpl.dll` exports the same API but returns 7 for these ids (its table ends at 0x313).
- **Without the NVIDIA App** (Dec 2026, `RtxVideoState.Basic`): the driver's `System32\nvcpl.dll`, same calls (flags 1, target 0, Execute 0x10000), global 4-byte ids `0x308` SR mode (same values as 0x317) and `0x309` Video HDR (0 off, **5 on** = what the classic NVIDIA Control Panel writes; 1 is also accepted). `0x30C` / `0x30D` read 1 on RTX = taken as SR / HDR supported (order unverified). Live status (the Control Panel's Active / Inactive): `0x30A` = SR quality level in use (0 inactive), `0x30B` = HDR in use (0/1) (`RtxVideoState.HdrStatus`; the App's DLL has no HDR status, -1). The card polls `RtxVideoService.ReadStatus` every 2 s (status lines only, not the combos) while the card is on screen; stops when Settings is left.
- **Indicators without the App**: no nvcpl id; `nvlddmkm.sys` reads `_User_Global_VAL_RTXVideoFlags` (0x100 VSR, 0x001 HDR) + `_User_Global_XEN_RTXVideoFlags` = 0x80000001 from the adapter's Class key (`ProviderName` NVIDIA) **only when the driver starts**: an nvcpl Execute didn't apply it, a GPU restart did (tested Dec 2026). `RtxVideoService.SaveDriverIndicatorsAsync` writes both (+ optional `pnputil /restart-device`) in one elevated PowerShell (`-EncodedCommand`); the card's dialog offers restart now / Save only (next Windows restart). No driver calls for 15 s after the restart (`_rvRestarting`). **After a GPU restart browsers lose hardware video decoding** (status and label stay inactive) until reopened. **Reading `0x27A` crashes while a video plays.** Found by diffing all readable ids before / after unticking both in the Control Panel (Video › Adjust video image settings; `nvcplui.exe` loads `NVCPL.DLL` at runtime, page in `nvxdapix.dll`). GPU priority, HDR sliders, indicators and live status are App-only (hidden). Unknown driver ids crash too (0x9, 0x273, 0x2BA, 0x2D8). ~100 driver ids return 1 / 5 with target 0 (probably per-display; target format unknown).
- Ids: `0x315` SR info (20 bytes: +0 supported, +4 mode), `0x316` SR live status (0 inactive, 1-4 level in use), `0x317` SR set (0 off, 1-4 manual Very low..High, 5 Auto), `0x32F` GPU priority for Auto (0 low, 1 medium, 2 high), `0x318` HDR block (48 bytes: +0 supported, +4 on, +10 peak nits, +14 middle grey nits 10-100, +18 contrast = 100 + %, +1C saturation = 100 + %, +20 / +24 display's peak slider max / min), `0x31A` HDR on/off set, `0x330` flags (0x100 SR indicator, 0x001 HDR indicator). Sliders: Get 0x318, change fields, Set 0x318.
- **Only use these ids with these sizes**: reading unknown id 0x31B crashed the test process. Buffers are 1024 bytes regardless of the size passed.
- The driver saves the values itself under `HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-...}\NNNN` (`_User_Global_VAL_SuperResolution`, `_SuperResolution_Auto`, `_TrueHDR`, `_TrueHDR_P/M/S/C` + per-display `_User_SUB0_DFPn_VAL_TrueHDR_*`, `_RTXVideoFlags`). **Writing the registry does nothing** (tested: the driver and NVIDIA App kept Off); the driver only reads it at load.
- Same plugin also wraps (not used yet): G-SYNC global / per display + indicator, Pulsar, output colour depth / format / dynamic range, digital vibrance / hue, colour accuracy mode, scaling, custom resolutions, GPU utilization preference (`NVCPLAPI_SETTING_*` names in its log strings; ids from its disassembly).
- The driver saves the values itself under `HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-...}\NNNN` (`_User_Global_VAL_SuperResolution`, `_SuperResolution_Auto`, `_TrueHDR`, `_TrueHDR_P/M/S/C` + per-display `_User_SUB0_DFPn_VAL_TrueHDR_*`, `_RTXVideoFlags`). **Writing the registry does nothing** (tested: the driver and NVIDIA App kept Off); the driver only reads it at load.
- Same plugin also wraps (not used yet): G-SYNC global / per display + indicator, Pulsar, output colour depth / format / dynamic range, digital vibrance / hue, colour accuracy mode, scaling, custom resolutions, GPU utilization preference (`NVCPLAPI_SETTING_*` names in its log strings; ids from its disassembly).

## NVIDIA driver updates (v2.9.6.4 Beta 3, plan `docs/nvidia-driver-updates-plan.md`)
- Check: `NvidiaDriverUpdateService` (+ `.Install.cs`, pure helpers `NvidiaDriverHelpers`, tests `NvidiaDriverUpdateTests`) asks GeForce Experience's `getDispDrvrByDevid` (gfwsl.geforce.com, no key) with `dIDa` = DEV_VEN_SUBSYS-lo_SUBSYS-hi from the VEN_10DE PNP id; `iLp` laptop, `upCRD`/`isCRD` Studio. Cached 6 h (`driver_update.json`). Installed version = `DlssPresetService.DriverVersionString`; dev `dev_driver_version.txt` (unlock.txt) fakes it.
- UI: pop-up once per version (`DriverUpdateSeenVersion`; OK / Download and install) from `AfterScanAsync` → `MainWindow.DriverUpdate.cs`; game page row `DetailPanelBuilder.Overrides.DriverUpdate.cs`; Settings card `SettingsHandler.DriverUpdates.cs`. Backup / restore use the shared `BackupNvidiaProfilesAsync` / `RestoreNvidiaProfilesAsync` (Settings › Profiles buttons call them too).
- Install: download (https *.nvidia.com only) → WinVerifyTrust + signer CN exactly "NVIDIA Corporation" → Full = run the exe; Driver only / components = RHI's 7z extracts, keeps chosen folders + `NVI2` + setup files + every folder a kept component's `.nvi` `requires` (transitively, `ReadNviRequires`; names like `Display.NvApp.NvBackend` map to folders), removes the EULA / consent / privacy nodes from `setup.cfg`, empties the presentation URLs in `NVI2\presentations.cfg`, runs `setup.exe` (`-clean` optional). Method after TinyNvidiaUpdateChecker (GPL-3.0, written from scratch); NVCleanstall can't be integrated (closed, no CLI, no redistribution terms; its INF tweaks break NVIDIA's signature).
- RHI writes `driver_install_pending.json` and closes after starting the installer (GPU restart vs NVAPI, see "GPU restarts from RHI"). Next start: version changed + pending with a backup = restore question; updates done outside RHI never ask.
- **Never two NVIDIA installers at once** (2 Dec 2026): a second attempt deleted and re-extracted the folder the first (still open) installer ran from; with Clean install on, setup removed the old driver and failed at ShadowPlay's AfterInstall (0xE0E00000), leaving the card with no driver (error 28) and the DRS profile database wiped. Now: `IsNvidiaInstallerRunning` (window title "NVIDIA Installer", readable across elevation) is checked at the start of the flow and before launch, and every attempt extracts into a new `extracted-<time>` folder. Driver only + Clean install then worked on the same PC (621.47). A card with no driver isn't a Win32_VideoController: `ReadAdapter` falls back to Win32_PnPEntity with a `CC_03` compatible id. NVIDIA's installer log: `%TEMP%\NvidiaLogging\Log.<pid>setup.exe.log`.
- Reopen + restore (2 Dec 2026): `LaunchInstaller` starts a hidden PowerShell watcher (`StartReopenWatcher`: polls Get-Process -Id of the installer, then explorer.exe RHI.exe). The restore question is asked when the pending record has `BackupMade` or `BackupRequested` (Back up picked but nothing to back up, e.g. no working driver) and nvidia_profiles_backup.json exists; its date is the file's.

## Admin helpers (Dec 2026 code review)
- Run elevated PowerShell only through `ElevatedScript.Run` (body in, true only when it really succeeded): it writes UTF-8 **with a BOM** (Windows PowerShell 5.1 reads a file without one as ANSI, so ™ / ö names never matched), turns errors into exit codes, and holds the script open so nothing can swap it during the UAC prompt. Quote names with `ElevatedScript.Quote`. Return its result; never report success without it.
- DWORD profile writes: `SetDwordsElevated` (raw NVAPI). Any other file an elevated program reads (task XML, a file to copy) goes through `GuardedTempFile`, or is held open with `FileShare.Read`; never a fixed name in %TEMP%.
- `tools/i18n.py` can't parse `$"""` raw strings; use `$@"` in files that also hold UI text.

## Automatic DLSS / Streamline updates that failed (Dec 2026)
- `Services/DlssPendingUpdates.cs`, setting `DlssPendingAutoUpdates` (`Game|Store|Slot` = version it was left on): a swap that failed is tried again at the next start. The `Swap*Async` methods return whether files were replaced; never compare versions for that (repackaged builds report the same one). Renames and removed games are handled.
- `RestoreStreamline(..., out bool failed)`: use it wherever the result is shown.
- NR Nexus updates keep the NR DLL version the user picked; if that explicit version is unavailable the install waits rather than overwriting it with the bundled DLL (`ResolveNrDllForUpdateAsync`).
- **NR Nexus frame generation keys** (`[RenoDX.DLSS5]` in reshade.ini) live in `NrNexusFg`; the ⚙ and `component-config nr-nexus` both write through `NrNexusFg.Complete`. NR Nexus 2.0 (23 Dec 2026) turns Tensor Core on once per game unless `NRXeFGTensorCoreConfigVersion=1` is there, so that marker is always written with the user's choice. It also converts 1.x's `NRIndependentXeFGStreamline=1` to the Streamline output at launch, overwriting the multiplier, so RHI finishes that conversion with the first change. Streamline Dynamic (`NRDLSSMFGDynamic*`) doesn't exist in 1.x; hide it there.
- **`NR Nexus.fx`** (1.9+) only marks where NR runs in ReShade's effect order; unticked = default order. It goes in through `ShaderPackService.ExtraGameFiles` (`NrNexusService.ShaderFilesFor`), so every NR Nexus install, version swap, update and uninstall must be followed by a shader sync. It's left out when the game has an unmanaged `reshade-shaders` folder.
- VSync "App Controlled" and power "Optimal" are written as the game's own value, so they win over a forced global setting; "Global" removes the value.

Streamline backup coverage is per DLL. Extend an existing ZIP when a game adds plugins, preserving earlier originals. On restore, a local nonempty .original takes priority for that DLL only. Keep component-owned files and zero-byte sentinels out of ZIP restore.
