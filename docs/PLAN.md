# RHI Master Plan & Maintenance Backlog

Single source of truth for all planned features, maintenance, refactors, manifest cleanup, and tooling work.
Tick items off as they land (`[x]` with commit hash).

---

## 1. Planned Features
- [ ] **Full Portable Drop-In Mode:** Make dropping RHI onto a secondary drive (e.g. `D:\RHI\`) default to self-contained `Data\` mode automatically so OS reinstalls on `C:\` never wipe RHI settings or caches (ship a `portable.mode` marker in portable zips and/or default first-run `SetupWindow` to self-contained outside `Program Files`).
- [ ] **One-click updates with Velopack (optional future idea):** Replace the Inno Setup download-and-run updater with Velopack delta/in-place updates if ever worth the migration.
- [ ] **Translated Detailed Guides (start once 2.9.7.1 is out):** Translators asked for this in [issue #68](https://github.com/RankFTW/RHI/issues/68) (reply posted 19 Dec 2026). Ilithy is translating the guide to French from the `RHI-2.9.7` tag and will send `docs/guide/fr.md` as a PR, possibly in parts.
  - [ ] Tracking script: one file per language (`docs/guide/<code>.md`), same sections in the same order as `docs/DETAILED_GUIDE.md`; each section records the English version it was translated from, and the script lists missing and out-of-date sections. Those get a note linking to the English section.
  - [ ] In RHI: the guide link (`MainWindow.Events.Components.cs`) opens the user's language when that guide exists, otherwise English. Ships in the version after 2.9.7.1; link the French guide from the README as soon as it's merged.
  - [ ] `docs/translating.md`: how to translate the guide and keep it current; remove "The FAQ and help pages (English for now)" as far as it covers the guide.
  - [ ] When the French PR arrives: check sections, links and product names, ask the user before merging, then give them the list of sections changed since 2.9.7 to send to Ilithy. Re-run the list after each release.

---

## 2. Quick Wins & Small Bugs
- [x] **Register `AddonPackService` in DI:** (2c9d1081) `IAddonPackService` is registered and injected into `MainViewModel`; `ApplyManifestOverrides` is on the interface. Switching an installed Feeder to Latest resolved it from DI and failed; `ServiceRegistrationTests` guards this for every service.
- [x] **Unify excluded non-game exe lists:** (db1cf477) every automatic exe pick uses `CustomGameExeScorer.IsNeverGameExe` / `FindLargestGameExe` (shared list, plain `launcher.exe`, RHI's own helpers): NVIDIA profiles, Auto HDR, shortcuts, Launch and the Unreal version check. The manifest's `profileExeExclusions` still add to it; the `ShadersAddons` copy no longer existed.
- [x] **Clone shared mod objects before mutating `SnapshotUrl`:** (37ffd42c) every card gets its own copy (`GameMod.Copy`) in `BuildCards`, `ReResolveCardMod` and `AddManualGame`; that also covers the 32-bit swap during installs and external-only games.
- [x] **Rename gaps (`GameNameService.RenameGame`):** (b236856e) folder override looked up by `"Name|Store"`; records of every component already followed (`RenameRecords`); a rename only touches the selected store's copy (`GameRename`); and it's saved under the store's folder, so it survives a scan when the exe is in a subfolder.
- [x] **Reset Overrides gaps (`DetailPanelBuilder.ResetGameSettingsAsync`):** (fe2d754c) clears the HDR / RES toggles, RE Framework's Update All exclusion and the NR preset; NVIDIA writes run off the UI thread; steps run in order (DXVK first, rename last); the channel goes through `ApplyRsChannelAsync`, so Vulkan games change together.
- [x] **Source engine half-done install:** (94711a73) `StageSourceSetupAsync` gets DXVK, the second addon and ReShade before the addon goes in; a first install whose files can't be copied is undone (`UndoSourceInstall`).
- [x] **DXVK variant shared mutable state:** (482f5780) `DxvkService` has no current variant or preset any more, every call takes them; `HasUpdate` is per variant and cleared only by staging; one download at a time; `UpdateAsync` returns false when it failed.
- [x] **Self-update safety (`UpdateService.Installer.cs`):** (d8d22aa7) `RHI-Setup.exe` goes to a new random folder under `<data folder>\app-update` and must match GitHub's SHA-256 (API, else the release page) before it runs.
- [x] **Concurrency in card building:** (4f75c8df) `BuildCards`' parallel loop collects its setting writes and applies them afterwards; a scan leaves components alone that were installed, updated or removed since it read the records (`CardInstallSnapshot`, `MergeFreshCard`, `KeepCardsInUse` on Refresh); `_allCards` is replaced, never edited; the auto-update retry queue holds `GameKey` and checks the update is still wanted.
- [x] **Cache / normal-launch parity:** (41a730d0) the cache phase uses `cachedManifest` for API overrides and card flags; ReShade isn't renamed while a game's API is unknown; DLL names are applied after the merge (`ApplyDllNaming`); steps both scan paths need live in `MainViewModel.StartupSteps.cs`; PCGW links go to the card in the list. `CleanOrphanedOptiScalerSentinels` removed: it deleted other components' `.original` files on every Refresh.
- [x] **Remove `lumaRenodxCompat`:** (915a146f) manifest list, model field, `LumaRenodxCompatible` and its checks removed; RenoDX and Luma always coexist.
- [x] **Overlay & UI polish:** (9e155ee0)
  - Controllers are searched for on `WM_DEVICECHANGE` (`PadScanSchedule`, slow search as a safety net); device ids cached by path.
  - 82 async UI handlers without a full try/catch go through `UIFactory.Safe`.
  - The "Pause the game" tooltip says what happens when RHI is ended in Task Manager.
  - `SanitisePath` covers profiles in any folder, `/` and `\\` paths, computer names in network paths and account ids; crash reports go through it too and no longer name the computer.

---

## 3. Manifest Cleanup & Reducing Manifest Dependence

*Audit baseline (8 Dec 2026): **1,047 entries across 85 fields** — ~500+ entries can be retired via dead-weight removal and targeted detection/code improvements.*

### Recommended order (safest → biggest payoff)
1. **Immediate dead weight (~145 entries, zero risk):**
   - [x] Delete unread `_engineOverrides` (120 entries) + `_engineOverrides_disabled` (1). `ResolveEngineOverride` stays: it still reads `engineOverrides`, so an engine can be corrected remotely without an app update.
   - [x] Delete already-covered duplicates (38 entries, 13 Dec 2026): 11 `Battle.net.*` and 8 `permanentExclusions` names in `blacklist`, 12 `nativeHdrGames` (10 hardcoded, 2 via `ueExtendedCompatibility`), all of `wikiStatusOverrides` and `authorDisplayNames`, `launchExeOverrides."Skyrim Creation Kit"`, `dofFixForceGames."Avowed"`. Kept: Clair Obscur in `dofFixForceGames` (no engine hint covers it) and `donationUrls` (Pumbo's differs from the code).
   - [x] Fix wrong entries: `wikiNameOverrides."Assassin's Creed"`, check `snapshotOverrides."Days Gone"` and `"CODE VEIN II"`, check `optiScalerWikiNames."CODE VEIN II"`. Done in `manifest-v2.json` (15 Dec 2026): the AC1 mapping lacked the wiki's " (DX10)", so a game detected as "Assassin's Creed" matched Assassin's Creed Rogue (fixed); `snapshotOverrides."Days Gone"` removed (the wiki now links the same file, byte-identical); `snapshotOverrides."CODE VEIN II"` kept (the wiki row only links a discussion, so RHI finds no download without it; URL live); `optiScalerWikiNames."CODE VEIN II"` removed (the OptiScaler wiki lists "CODE VEIN II", so "Code Vein 2" hid its compatibility info). `snapshotOverrides."Assassin's Creed"` kept as a safety net (same URL as the wiki).
2. **Low-risk code wins (~60–70 entries):**
   - [x] **Split off `manifest-v2.json` for RHI 2.9.7+:** `ManifestService`, `XboxPaths`, `check-manifest.py`, `.github/workflows/manifest-check.yml`, `RealManifestTests`, and `RHI-ManifestEditor` now target `manifest-v2.json` while keeping `manifest.json` untouched for 2.9.6.x users.
   - [x] **Derive boilerplate notes & warnings (`installWarnings` 21 WIP Luma, `gameNotes` 9 UE-Extended + 4 RE Framework):** derived in `MainViewModel.CheckInstallWarningAsync` and `AddonInfoResolver.Resolve` (34 entries pruned from `manifest-v2.json`). Remaining optional: `lumaRequiresDgVoodoo` (5), `forceExternalOnly` (3).
   - [x] **One normalised lookup helper for every per-game manifest field:** `ManifestService.ManifestKeyComparer` strips `™®©`, folds apostrophes/dashes/whitespace/case across all per-game dictionaries and `MainViewModel` manifest sets (20 duplicate entries pruned from `manifest-v2.json`).
3. **Detection improvements (~100–130 entries):**
   - [x] **Score-based exe & UE folder picker (`sixtyFourBitGames`, `thirtyTwoBitGames`, `installPathOverrides`):** switched `PeHeaderService.FindGameExe` to `CustomGameExeScorer`, skipped `BonusApp`/`Artbook`/`Soundtrack` folders in `GameDetectionService.IsSkippedFolderName`, and ranked `FindUEBinariesFolder` candidates by largest Shipping exe.
   - [x] **Bounded DLSS scan + deeper `Plugins` recursion:** `DlssStreamlineService.SearchDirectory` now bounds visited directories (`MaxVisitedDirs = 1500`), skips mod/cache folders, and recurses to depth 10; cleared `dlssSkipGames` (10 entries) from `manifest-v2.json`.
   - [x] **PCGW single-API auto-detect & mojibake check:** `MainViewModel.DetectGraphicsApi` now trusts unambiguous single-API PCGW entries (for WindowsApps and PE-scan fallbacks); verified `database/pcgw_data.json` has 0 mojibake entries.
4. **Biggest long-term maintenance killers (~120–160 entries):**
   - [x] **Read Steam `appinfo.vdf` `common/type` + Xbox `Package.IsOptional`:** `SteamAppInfoReader` now reads `appinfo/common/type` and `EnrichFromAppInfo` auto-skips Steam Tools/Apps/Drivers/DLC/Music/Video; `FindXboxGames` now skips `package.IsOptional` DLC/skin packs.
   - [x] **Stricter shared mod matcher:** fixed `dx10`/`dx11`/`dx12` being treated as Roman numerals (`IsSequelSuffix`), added word-boundary + length >= 5 prefix checks (stopping *"Journey"* and *"KIN"* false positives), added detected-name-only edition stripping, diagnostic non-exact match logging, and table-driven `MatchGameTests`.
5. **Manifest safety net & automation:**
   - [x] Add a unit test that parses the real repo-root `manifest.json`, `manifest-v2.json`, and `dlss_manifest.json` through `ManifestService.Normalize`.
   - [x] Add `tools/audit-manifest.py` and extend `.github/workflows/manifest-check.yml` to cover `manifest-v2.json` and `optiscaler_presets.json`.
   - [x] Log one line per non-exact match in `MatchGame` for diagnostics.
   - [ ] Optional GitHub Actions: scheduled PRs for `dgVoodooVersions` / `legacyReShadeAvailable` and daily PCGW fetch; update `tools/upload-dlss-releases.ps1` to write `dlss_manifest.json` lines.

*Keep in `manifest.json`: `featureFlags`, `componentUrls`, `osForks`, `languages`, `shaderPacks` / `addonPacks` hotfixes, `donationUrls` / `patreonUrls` / `authorRoles`, `dgVoodooVersions`, `renodxIniOverrides` / `reshadeIniOverrides`, `splitGames`, `emulatorGames`, and genuinely game-specific warnings.*

---

## 4. Build, CI, Tests & Hygiene
- [x] **ClrMD `PackageDownload` + GitHub Actions CI:** Replace the hard-coded NuGet path for `Microsoft.Diagnostics.Runtime` in `.csproj` and `publish.bat` with `<PackageDownload>` + `$(NuGetPackageRoot)`, then add a `windows-latest` CI workflow running `dotnet build` and `dotnet test` (x64). Done: the csproj resolves the DLL from `$(NuGetPackageRoot)` (fallback `%USERPROFILE%\.nuget\packages`) and publishes it; publish.bat's copy is gone. `ci.yml` (windows-latest, build + test x64, existed since 3c6eb940) now also builds RHI.DropHelper, runs on `manifest-v2.json` / `publish.bat` / DropHelper changes, and does a Release publish that fails if any loose file is missing.
- [x] **Move loose `publish.bat` copies into `.csproj`:** Declare the ~25 manually copied files as `<Content CopyToPublishDirectory="PreserveNewest">` so new files ship automatically. Done: root `*.ini` and `Assets\icons\*` are globbed (templates stay `None` items: as `Content` they trigger PRI249 warnings); `reshade.rdr2.ini` was the one file only publish.bat copied. Publish output is otherwise file-for-file identical. publish.bat keeps the `MISSING` check.
- [x] **Installer (`RHI Setup.iss`):** Exclude `*.pdb` and any stale `.old` files; verify `.NET 10` runtime check/install behaviour and `[UninstallDelete]` scope. Done: excludes `*.pdb` (RHI.pdb was shipping), `*.old/*.tmp/*.bak` anywhere, and a portable `\Data` folder / `portable.mode` in the publish folder. Runtime check now also finds x64 .NET on Windows on ARM (`dotnet\x64\`) and reads the registry (32-bit view). `[UninstallDelete]` left as is pending a decision: it wipes all of `%LocalAppData%\RHI`, including install records and the NVIDIA profile backup, so an uninstall + reinstall forgets which mods are installed.
- [x] **High-value unit tests:**
  - ~~Real `manifest.json` / `dlss_manifest.json` deserialisation + `Normalize` case-collision test.~~ Done (`RealManifestTests`).
  - ~~`RenameGame` reflection test over all per-game collections in `GameNameService`.~~ Done (`RenameGameCoverageTests`: every `HashSet<string>` / `Dictionary<string,…>` field must move, except a short commented list of fields not keyed by game).
  - ~~Settings save/load round-trip (clearing last entry, legacy `Name` → `Name|` migration, corrupt-file recovery).~~ Done (`SettingsRoundTripTests`: also legacy `UpdateAllExcluded`, `.bak` recovery, locked file blocks saves). Tests now run against a per-run temp data folder (`RHI_DATA_DIR` in `TestEnvironment`), never `%LocalAppData%\RHI`.
  - ~~`.original` sentinel install/uninstall + `OptiScalerService.BackupOriginalIfExists`.~~ Done (`SentinelLifecycleTests`, incl. `ReleaseSharedDll`).
  - ~~Delete obsolete `NextViewLayout_*` tests for the removed Compact layout.~~ Already gone (removed with the stale-test cleanup, 9dea7a5f).
- [ ] **Doc & repo hygiene:**
  - ~~Remove stale `lumaDefaultGames` / `optiScalerDllOverrides` mentions from `.claude/rules/`, `.kiro/steering/`, and `docs/manifest-field-reference.md`; add missing fields to `manifest-field-reference.md`.~~ Done, plus a "Manifest files" section on `manifest-v2.json` vs `manifest.json` (also in `rhi-manifest.md`).
  - ~~Sync `.claude/rules/` and `.kiro/steering/` minor diffs.~~ Done (bodies identical; only the frontmatter differs).
  - ~~Clean up remaining 19 empty `catch` blocks in excluded utility files.~~ Done (CrashReporter, heartbeat / native stack, DropHelper, GameDetectionService, RtxVideoService). Typed `catch (OperationCanceledException) { }` style blocks remain where swallowing is the intent.
  - Optional: centralize package versions with `Directory.Packages.props` and watch `MarkdownTextBlock` for stable release.

---

## 5. Larger Architectural Refactors (One per Release)
- [x] **`GitHubReleaseClient`:** One shared client for "fetch latest release → pick asset → ETag cache → rate limit" replacing per-service copies. Done 15 Dec 2026: `IGitHubReleaseClient` (`Services/GitHubReleaseClient.cs`, tests `GitHubReleaseClientTests`); 36 release readers moved, URLs and ETag keys unchanged. Still on `GitHubETagCache` on purpose: `UpdateService` (own User-Agent), `ManifestService`, `RenoDXDbService` (not releases).
- [ ] **`StagedComponent` base class + `GameFileDeployer`:** Consolidate the ~17 components duplicating fetch → stage → `version.txt` → update check → deploy → record (start with `Rtx40Mfg` + `DlssNrCostScaler`).
- [ ] **Per-game settings registry (`PerGameSetting<T>`):** Replace `GameNameService`'s 71 manual collection fields and 10-step override recipe while keeping `settings.json` format unchanged.
- [ ] **`ComponentInstallStore` + Update All registry:** Replace scattered `XxxInstalledAs` maps and hard-coded Update All loops; add per-game operation lock (`IsInstalling` guard) and one unified owned-file API.
- [ ] **Persistence layout:** Move toward `preferences.json` / `games.json` / `installs.json` via `JsonStore<T>`, and store Hidden & Favourite in one place instead of merging two stores.
- [ ] **UI helpers & large-file splits:** Grow `UIFactory` (`RunRowActionAsync`, `BuildSectionHeader`, shared `ScreenshotGrid` & achievement rows) and split oversized files (`DetailPanelBuilder.NeuralRendering.SectionUi.cs`, `MainWindow.Events.Components.OptiScaler.cs`, `MainWindow.Events.Components.Rdx.cs`, `MainWindow.Events.Settings.cs`).
- [ ] **Reduce `GetRequiredService` (209 calls) & introduce `CardFactory`:** Inject dependencies in new code and replace the ~48 duplicated card property assignments across `BuildCards` / `CacheLoad` / `BackgroundScan`.
- [ ] **Replace abandoned `NvAPIWrapper`** (vendor or swap to direct NVAPI P/Invoke).
