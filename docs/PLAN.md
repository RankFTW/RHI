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

## 3. Manifest Cleanup & Automation
- [ ] **Delete dead / redundant manifest entries** (confirm against current data & older app versions before removing):
  - `_engineOverrides` and `_engineOverrides_disabled` (~120 unread entries) + unused `ResolveEngineOverride` / `_manifestEngineOverrides`.
  - Redundant `blacklist` entries covered by `Battle.net.` prefix or hardcoded `permanentExclusions`, plus blacklisted `"Skyrim Creation Kit"` in `launchExeOverrides`.
  - Redundant `nativeHdrGames`, `wikiNameOverrides`, `lumaNameOverrides`, `wikiStatusOverrides`, `snapshotOverrides`, `nexusUrlOverrides`, `pcgwUrlOverrides`, `authorDisplayNames`, `authorOverrides`, `dofFixForceGames`, `dllNameOverrides`, `sixtyFourBitGames`.
  - Fix wrong entries: `wikiNameOverrides."Assassin's Creed"`, check `snapshotOverrides."Days Gone"` and `"CODE VEIN II"`, check `optiScalerWikiNames."CODE VEIN II"`.
- [ ] **Fix `pcgw_data.json` encoding corruption** in `tools/pcgw-fetch` (388 titles / 7 `name_overrides` keys with mojibake like `BatmanÔäó`).
- [ ] **Code changes that retire classes of manifest entries (one at a time):**
  - One normalised lookup helper (™®© stripped, apostrophe/colon/case-folded) for every per-game manifest field.
  - Derive boilerplate text (WIP Luma `installWarnings`, UE-Extended `gameNotes`, `lumaRequiresDgVoodoo`, `forceExternalOnly`).
  - Pick game exe by `CustomGameExeScorer` instead of largest file size; skip `BonusApp`-style folders in `FindUEBinariesFolder`.
  - PCGW lookup by Steam AppID first (handling shared AppIDs) + single-API auto-detection.
  - Stricter mod matcher (fix `dx10`/`dx11`/`dx12` sequel regex, stop substring false matches like `"Journey"` / `"KIN"`, ship with table-driven tests).
  - Read Steam `appinfo.vdf` (`common/type` to skip Tools/Applications, `config/launch` for install folders).
  - Bound DLSS scan with deeper `Plugins` recursion; add `aliases` to `RenoDXdb.json` (rhi-repo).
- [ ] **Manifest safety net & automation:**
  - Add a unit test that parses the real repo-root `manifest.json` and `dlss_manifest.json` through `ManifestService.Normalize`.
  - Add `tools/audit-manifest.py` and extend `.github/workflows/manifest-check.yml` to trigger on `optiscaler_presets.json`.
  - Log one line per non-exact match in `MatchGame` for diagnostics.
  - Optional GitHub Actions: scheduled PRs for `dgVoodooVersions` / `legacyReShadeAvailable` and daily PCGW fetch; update `tools/upload-dlss-releases.ps1` to write `dlss_manifest.json` lines.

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
