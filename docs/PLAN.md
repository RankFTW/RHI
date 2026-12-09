# RHI Master Plan & Maintenance Backlog

Single source of truth for all planned features, maintenance, refactors, manifest cleanup, and tooling work.
Tick items off as they land (`[x]` with commit hash).

---

## 1. Planned Features
- [ ] **Full Portable Drop-In Mode:** Make dropping RHI onto a secondary drive (e.g. `D:\RHI\`) default to self-contained `Data\` mode automatically so OS reinstalls on `C:\` never wipe RHI settings or caches (ship a `portable.mode` marker in portable zips and/or default first-run `SetupWindow` to self-contained outside `Program Files`).
- [ ] **One-click updates with Velopack (optional future idea):** Replace the Inno Setup download-and-run updater with Velopack delta/in-place updates if ever worth the migration.

---

## 2. Quick Wins & Small Bugs
- [ ] **Unify excluded non-game exe lists:** Point the ~7 hard-coded non-game exe lists (`DlssPresetService`, `DlssPresetService.ProfileMatching` ×2, `AutoHdrService`, `ShortcutService`, `MainWindow.Events.Install`, `DetailPanelBuilder.Overrides.ShadersAddons`) at `CustomGameExeScorer.IsExcludedExeName` (keeping intentional `launcher` exclusions).
- [ ] **Register `AddonPackService` in DI:** Currently `new`-ed inside `MainViewModel` instead of registered in `App.xaml.cs`.
- [ ] **Clone shared mod objects before mutating `SnapshotUrl`:** `MainViewModel.BuildCards.cs` (`Parallel.ForEach`) and `MainViewModel.Install.cs` mutate `effectiveMod.SnapshotUrl` on shared `genericUnreal` / `genericUnity` or database rows — clone first.
- [ ] **Rename gaps (`GameNameService.RenameGame`):**
  - `_folderOverrides` lookup uses plain name instead of composite `"Name|Store"` key.
  - Re-key RE Framework, DXVK, ReLimiter, Display Commander, and OptiScaler records on rename (currently only `InstalledRecord`, `RsRecord`, `LumaRecord` are re-keyed).
  - Scope rename to the selected store when the same game exists on two stores.
- [ ] **Reset Overrides gaps (`DetailPanelBuilder.ResetGameSettings`):**
  - Clear `_hdrToggleOverrides`, `_resToggleOverrides`, and `_updateAllExcludedRef`.
  - Move `SetSrPreset` / `SetRrPreset` / `SetFgPreset(..., 0)` off the UI thread (`await Task.Run`).
  - Await DXVK uninstall before ReShade reinstall, and propagate Vulkan channel reset to other Vulkan games.
- [ ] **Source engine half-done install:** Stage DXVK and the extra addon before `ModInstallService.InstallAsync` (or roll back on failure) so a failed download doesn't leave RenoDX marked installed without DXVK/`-insecure`.
- [ ] **DXVK variant shared mutable state:** Pass variant as a parameter instead of swapping `_dxvkService.SelectedVariant` across awaits, and track `HasUpdate` per variant.
- [ ] **Self-update safety (`UpdateService`):** Download `RHI-Setup.exe` to a fresh random folder under `%LocalAppData%\RHI` (not `%TEMP%`) and verify SHA-256 before launching elevated.
- [ ] **Concurrency in card building:**
  - Collect `_ueExtendedGames`, `SetDxvkVariantOverride` writes in `BuildCards`' `Parallel.ForEach` into a `ConcurrentBag` and apply after the loop; snapshot `_allCards` for `IsUe5OrHigher`.
  - Skip merging status/record assignments over a card whose `*IsInstalling` flag is active.
  - Queue `GameKey` instead of card object references in `AutoUpdateService` retry queue.
- [ ] **Cache / normal-launch parity:**
  - Pass `cachedManifest` in `CacheLoad` API override checks and skip `ReconcileDefaultNaming` when `DetectedApis` is empty.
  - Run `ApplyManifestDllRenames` and `ReconcileDefaultNaming` after `MergeCardsAsync` instead of before.
  - Ensure one-sided init steps (staging tasks, migrations, heartbeat, `UpdateFoveatedGamesAsync`) run in both background-scan and full-scan paths.
  - Fix `PcgwUrl` assignment on discarded fresh cards and decide whether to wire in or remove `lumaRenodxCompat`.
- [ ] **Overlay & UI polish:**
  - Replace periodic HID/XInput controller polling with `WM_DEVICECHANGE` arrival notifications + cached VID/PID.
  - Wrap remaining unguarded `+= async (s, e) =>` UI lambdas (~45) with a small `UIFactory.Safe(Func<Task>)` helper.
  - Mention in the "Pause the game" tooltip that killing RHI leaves the game frozen.
  - Check `SanitisePath` in `CrashReporter.cs` for non-`C:\Users\` profiles and machine names.

---

## 3. Manifest Cleanup & Reducing Manifest Dependence

*Audit baseline (8 Dec 2026): **1,047 entries across 85 fields** — ~500+ entries can be retired via dead-weight removal and targeted detection/code improvements.*

### Recommended order (safest → biggest payoff)
1. **Immediate dead weight (~145 entries, zero risk):**
   - [ ] Delete unread `_engineOverrides` (120 entries) + `_engineOverrides_disabled` (1) and unused `ResolveEngineOverride` / `_manifestEngineOverrides`.
   - [ ] Delete already-covered duplicates (~25 entries): `blacklist` entries caught by `Battle.net.` prefix or `permanentExclusions`, blacklisted `"Skyrim Creation Kit"` in `launchExeOverrides`, `nativeHdrGames` hardcoded in `GameMatching.cs`, `wikiStatusOverrides` (4 no-ops under `DbOnly`), `authorDisplayNames`, `dofFixForceGames` (`Avowed`), etc.
   - [ ] Fix wrong entries: `wikiNameOverrides."Assassin's Creed"`, check `snapshotOverrides."Days Gone"` and `"CODE VEIN II"`, check `optiScalerWikiNames."CODE VEIN II"`.
2. **Low-risk code wins (~60–70 entries):**
   - [ ] **Derive boilerplate notes & warnings (`installWarnings` 35, `gameNotes` 48, `lumaRequiresDgVoodoo` 5, `forceExternalOnly` 2):** derive the 21 identical *"unreleased WIP Luma mod"* warnings from releases-feed vs Completed table, 13 *"Uses UE-Extended"* and 4 *"RE Framework required"* notes from card flags, `lumaRequiresDgVoodoo` from Luma wiki Special Notes, and `forceExternalOnly` from `nexusUrl` with no `snapshotUrl` (~40+ entries retired).
   - [ ] **One normalised lookup helper for every per-game manifest field:** strip `™®©`, fold apostrophes/colons/case across all fields; ends the *"add both spellings"* rule (~20–30 duplicate entries retired).
3. **Detection improvements (~100–130 entries):**
   - [ ] **Score-based exe & UE folder picker (`sixtyFourBitGames` 31, `thirtyTwoBitGames` 10, `installPathOverrides` 68):** switch `PeHeaderService.FindGameExe` from largest-exe to `CustomGameExeScorer` and skip `BonusApp`-style folders in `FindUEBinariesFolder`.
   - [ ] **Bounded DLSS scan + deeper `Plugins` recursion:** retires `dlssSkipGames` (10), `dlssPathOverrides` (2), and `streamlinePathOverrides` (2).
   - [ ] **PCGW by Steam AppID first + single-API auto-detect (`graphicsApiOverrides` 53, `engineHintOverrides` 31, `pcgwUrlOverrides` 18, `engineIniPathOverrides` 15):** handle shared AppIDs, trust PCGW when it lists a single API, fill UE major version from PCGW (~50–65 entries retired).
   - [ ] **Fix `pcgw_data.json` UTF-8 mojibake** in `tools/pcgw-fetch` (repairs ~388 broken titles / 7 `name_overrides` keys like `BatmanÔäó`).
4. **Biggest long-term maintenance killers (~120–160 entries):**
   - [ ] **Read Steam `appinfo.vdf` (`blacklist` 73, `installPathOverrides` 68, `launchExeOverrides` 14):** `common/type` auto-hides Steam Tools/Apps/DLC (`fpsVR`, `Creation Kit`, `SteamVR`, etc.); `config/launch/*/executable` gives exact launch exe & subfolder (~40–55 entries). Also check Xbox `Package.IsOptional` to auto-skip ~28 Xbox DLC/skin packs.
   - [ ] **Stricter shared mod matcher (`wikiNameOverrides` 58, `wikiUnlinks` 41, `optiScalerWikiNames` 30, `nexusUrlOverrides` 27, `lumaNameOverrides` 21 — 177 entries total):** fix `dx10`/`dx11`/`dx12` being treated as Roman numerals, stop substring false matches (*"Journey"* → 131 games, *"KIN"* → *KCD2*), strip edition suffixes from detected name only, ship with table-driven tests (~60–80+ entries retired). Add `aliases` to `RenoDXdb.json` (rhi-repo).
5. **Manifest safety net & automation:**
   - [ ] Add a unit test that parses the real repo-root `manifest.json` and `dlss_manifest.json` through `ManifestService.Normalize`.
   - [ ] Add `tools/audit-manifest.py` and extend `.github/workflows/manifest-check.yml` to trigger on `optiscaler_presets.json`.
   - [ ] Log one line per non-exact match in `MatchGame` for diagnostics.
   - [ ] Optional GitHub Actions: scheduled PRs for `dgVoodooVersions` / `legacyReShadeAvailable` and daily PCGW fetch; update `tools/upload-dlss-releases.ps1` to write `dlss_manifest.json` lines.

*Keep in `manifest.json`: `featureFlags`, `componentUrls`, `osForks`, `languages`, `shaderPacks` / `addonPacks` hotfixes, `donationUrls` / `patreonUrls` / `authorRoles`, `dgVoodooVersions`, `renodxIniOverrides` / `reshadeIniOverrides`, `splitGames`, `emulatorGames`, and genuinely game-specific warnings.*

---

## 4. Build, CI, Tests & Hygiene
- [ ] **ClrMD `PackageDownload` + GitHub Actions CI:** Replace the hard-coded NuGet path for `Microsoft.Diagnostics.Runtime` in `.csproj` and `publish.bat` with `<PackageDownload>` + `$(NuGetPackageRoot)`, then add a `windows-latest` CI workflow running `dotnet build` and `dotnet test` (x64).
- [ ] **Move loose `publish.bat` copies into `.csproj`:** Declare the ~25 manually copied files as `<Content CopyToPublishDirectory="PreserveNewest">` so new files ship automatically.
- [ ] **Installer (`RHI Setup.iss`):** Exclude `*.pdb` and any stale `.old` files; verify `.NET 10` runtime check/install behaviour and `[UninstallDelete]` scope.
- [ ] **High-value unit tests:**
  - Real `manifest.json` / `dlss_manifest.json` deserialisation + `Normalize` case-collision test.
  - `RenameGame` reflection test over all per-game collections in `GameNameService`.
  - Settings save/load round-trip (clearing last entry, legacy `Name` → `Name|` migration, corrupt-file recovery).
  - `.original` sentinel install/uninstall + `OptiScalerService.BackupOriginalIfExists`.
  - Delete obsolete `NextViewLayout_*` tests for the removed Compact layout.
- [ ] **Doc & repo hygiene:**
  - Remove stale `lumaDefaultGames` / `optiScalerDllOverrides` mentions from `.claude/rules/`, `.kiro/steering/`, and `docs/manifest-field-reference.md`; add missing fields to `manifest-field-reference.md`.
  - Sync `.claude/rules/` and `.kiro/steering/` minor diffs.
  - Clean up remaining 19 empty `catch` blocks in excluded utility files.
  - Optional: centralize package versions with `Directory.Packages.props` and watch `MarkdownTextBlock` for stable release.

---

## 5. Larger Architectural Refactors (One per Release)
- [ ] **`GitHubReleaseClient`:** One shared client for "fetch latest release → pick asset → ETag cache → rate limit" replacing per-service copies.
- [ ] **`StagedComponent` base class + `GameFileDeployer`:** Consolidate the ~17 components duplicating fetch → stage → `version.txt` → update check → deploy → record (start with `Rtx40Mfg` + `DlssNrCostScaler`).
- [ ] **Per-game settings registry (`PerGameSetting<T>`):** Replace `GameNameService`'s 71 manual collection fields and 10-step override recipe while keeping `settings.json` format unchanged.
- [ ] **`ComponentInstallStore` + Update All registry:** Replace scattered `XxxInstalledAs` maps and hard-coded Update All loops; add per-game operation lock (`IsInstalling` guard) and one unified owned-file API.
- [ ] **Persistence layout:** Move toward `preferences.json` / `games.json` / `installs.json` via `JsonStore<T>`, and store Hidden & Favourite in one place instead of merging two stores.
- [ ] **UI helpers & large-file splits:** Grow `UIFactory` (`RunRowActionAsync`, `BuildSectionHeader`, shared `ScreenshotGrid` & achievement rows) and split oversized files (`DetailPanelBuilder.NeuralRendering.SectionUi.cs`, `MainWindow.Events.Components.OptiScaler.cs`, `MainWindow.Events.Components.Rdx.cs`, `MainWindow.Events.Settings.cs`).
- [ ] **Reduce `GetRequiredService` (209 calls) & introduce `CardFactory`:** Inject dependencies in new code and replace the ~48 duplicated card property assignments across `BuildCards` / `CacheLoad` / `BackgroundScan`.
- [ ] **Replace abandoned `NvAPIWrapper`** (vendor or swap to direct NVAPI P/Invoke).
