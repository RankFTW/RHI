# RHI code audit • 30 December 2026

**RHI 2.9.7.7** · [2273182ceb28c266180433353af0e43e5d542c9d](https://github.com/RankFTW/RHI/tree/2273182ceb28c266180433353af0e43e5d542c9d) · Windows x64

## Decision summary

Prioritize protection of existing files and a reliable way back after failed operations. Two tests demonstrated irreversible loss **within the disposable fixture**. Installing a RenoDX package over an existing helper and removing it left no helper at all. Restoring a backup replaced newer settings even though the safety copy could not be made. No real game files were used.

**24 findings** across the application and helpers. 11 reproduced in isolated tests, 3 partially reproduced and 10 established by source tracing. Three additional timing risks are listed separately. Severity reflects potential impact. It does not estimate how often a condition occurs in the field. Related failures share fixes, so these counts should not be read as independent incidents.

| Priority | Findings | Why it matters |
|---|---|---|
| Critical | 01–05 | Possible permanent loss of files, including changes to the wrong installation |
| High | 06–16 | Missing recovery data, incomplete installation or removal, incorrect success, or modification despite intended safeguards |
| Medium | 17–23 | Unexpected updates, misleading state, broken startup, retention and retry failures |
| Low | 24 | Incorrect automation diagnostics |

**Suggested release decision** — Address 01–05 first and require the failed-backup and rollback tests in 06–10 before relying on these workflows for recovery. A green test run alone did not catch the cases below. The Windows startup report is covered in [RHI-19](#rhi-19). The logs do not prove its root cause.

## Finding index

| ID | Impact | Evidence | Finding |
|---|---|---|---|
| [RHI-01](#rhi-01) | Critical | Reproduced | RenoDX ZIP install can permanently replace a game file |
| [RHI-02](#rhi-02) | Critical | Reproduced | Restore proceeds when the safety copy fails |
| [RHI-03](#rhi-03) | Critical | Source trace | A re-added manual game can uninstall ReShade from the previous folder |
| [RHI-04](#rhi-04) | Critical | Partial reproduction | DXVK preflight accepts a replacement DLL that uninstall will delete |
| [RHI-05](#rhi-05) | Critical | Partial reproduction | Later Streamline swaps can overwrite files absent from the original backup |
| [RHI-06](#rhi-06) | High | Reproduced | A successful backup can omit settings entirely |
| [RHI-07](#rhi-07) | High | Reproduced | A failed restore leaves a mixture of old and new data |
| [RHI-08](#rhi-08) | High | Reproduced | A late ZIP failure strands partially installed runtime files |
| [RHI-09](#rhi-09) | High | Reproduced | Failed package removal discards the list needed for retry |
| [RHI-10](#rhi-10) | High | Reproduced | DLSS restore reports success although the custom DLL remains active |
| [RHI-11](#rhi-11) | High | Source trace | Streamline restore can stop after restoring only part of a set |
| [RHI-12](#rhi-12) | High | Source trace | Remove Game can discard the card after incomplete cleanup |
| [RHI-13](#rhi-13) | High | Source trace | Switching away from No Addons can remove ReShade before the new build is ready |
| [RHI-14](#rhi-14) | High | Source trace | OptiScaler failure is counted as success and can trigger extra writes |
| [RHI-15](#rhi-15) | High | Source trace | Manual additions initially ignore saved update exclusions and No Addons |
| [RHI-16](#rhi-16) | High | Source trace | Desktop Update All lacks the running-game check for shared Vulkan ReShade |
| [RHI-17](#rhi-17) | Medium | Source trace | Hidden emulator bundles bypass the desktop update list |
| [RHI-18](#rhi-18) | Medium | Source trace | Reset can announce completion despite failed or unfinished work |
| [RHI-19](#rhi-19) | Medium | Source trace | Start with Windows can stay On without a working startup entry |
| [RHI-20](#rhi-20) | Medium | Reproduced | Backup bookkeeping invalidates the next change check |
| [RHI-21](#rhi-21) | Medium | Partial reproduction | Two manual backups in the same minute target the same file |
| [RHI-22](#rhi-22) | Medium | Reproduced | Older file timestamps abort backup creation |
| [RHI-23](#rhi-23) | Medium | Reproduced | Anti-Deadzone removal can leave an orphan marker that blocks reinstall |
| [RHI-24](#rhi-24) | Low | Reproduced | MCP reports an expired request as an internal error |

## Method and boundaries

The working tree was clean at the start. The source revision stayed fixed. The review used tracked-source inventory, text and structural comparisons, manual caller-to-callee review, the project checks, and isolated probes against the built .NET 10 assemblies. The report is the only repository addition. No fixes, publishing, release changes or commits were performed.

| Tracked scope | Files | Lines | Work performed |
|---|---:|---:|---|
| RenoDXCommander C# and XAML | 870 | 267,497 | Repository-wide searches and focused review of lifecycle, settings, library, updates, installs, ownership, backup and recovery |
| RHI.Cli and RHI.DropHelper | 9 | 2,376 | Command routing, MCP deadline handling, drop and duplicate handling |
| Capture, AntiDeadzone and QuickSwitch native sources | 18 | 4,539 | Targeted review of recording lifecycle, controller proxy handling and worker shutdown |
| RenoDXCommander.Tests C# | 255 | 38,722 | x64 suite and targeted comparisons with existing tests |

The 897 application and helper files comprise 274,412 lines including comments, XAML and native test sources. Text searches found 863 file copy, move, delete or replace expressions across 174 files, 158 directory deletes across 69 files and 1,329 ConfigureAwait(false) expressions across 194 files. These counts guided review and are not bug counts. This is a broad risk-based audit. Individual manual inspection did not cover every line or every write site.

Deepest review covered file replacement, backups, manual card construction, ReShade, DXVK, RenoDX packages, Streamline, DLSS restore and OptiScaler. Store-specific detection, per-title integrations, display and HDR hardware, NVIDIA profile writes, overlay, Quick Resume, native capture, controller behavior, installer upgrades, network outages and all combinations of language and layout remain incompletely exercised. The audit does not certify third-party binaries, the website, developer tools or remote services. No fresh Windows sign-in, real game, UAC prompt, hardware session or production restore was used.

### Verification ledger

| Check | Observed result |
|---|---|
| `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 -v q` | 3,691 passed, 0 failed, 7 skipped, 3,698 total. Test execution took 62 seconds. Debug x64, .NET 10. |
| `python tools/check-manifest.py` | Passed for manifest.json, manifest-v2.json, dlss_manifest.json and optiscaler_presets.json |
| `python tools/i18n.py check` | 0 errors and 1,018 warnings. Output included unused translation keys. The warnings were not individually classified. |
| Isolated filesystem and command probes | PowerShell 7 with the x64 test build of RHI.dll and RHI.Cli.dll. Temporary folders, placeholder data, exclusive file locks, read-only attributes and a canceled sender. No real game DLLs were executed. |

**Reproduced** means the described method-level failure was observed. **Partial reproduction** means the key precondition was observed and the subsequent effect was traced in source. **Source trace** means the branch and outcome were identified in code. Its scenario is a proposed regression test. Source links use the checkout path and line ranges at the revision above. Paths are relative to RenoDXCommander unless explicitly prefixed with a sibling project.

## Detailed findings

<a id="rhi-01"></a>

### RHI-01 · RenoDX ZIP install can permanently replace a game file

**Critical · Reproduced**

Extraction moves each temporary file over its destination with overwrite enabled. It never captures an existing extra. Removal deletes the listed path before asking SentinelRestore for an original that this installer never created.

**Observed behavior** — I put different bytes in an existing helper.dll, extracted a synthetic package containing that name and ran RemoveFiles. The package overwrote the helper without creating a backup. Removal left neither version. The fixture used harmless text files. No claim is made about a specific published ZIP.

**Correction and acceptance test** — Preflight all collisions. Preserve recognized originals before replacement and refuse ambiguous ownership. Require byte-for-byte restoration after install, update and uninstall, including existing edited INIs.

[Services/RenoDxZipPackage.cs 44–71](../RenoDXCommander/Services/RenoDxZipPackage.cs#L44-L71) · [Services/RenoDxZipPackage.cs 99–118](../RenoDXCommander/Services/RenoDxZipPackage.cs#L99-L118) · [Services/ModInstallService.cs 336–360](../RenoDXCommander/Services/ModInstallService.cs#L336-L360)

<a id="rhi-02"></a>

### RHI-02 · Restore proceeds when the safety copy fails

**Critical · Reproduced**

KeepCurrent logs an I/O or permission failure and returns normally. ApplyData then replaces the current file. A user could lose the only copy of a newer configuration.

**Observed behavior** — I created a valid backup, changed settings.json, then created a regular file named Backups in the disposable data directory. The recovery directory could not be created. ApplyData completed and the newer settings were gone.

**Correction and acceptance test** — Create and verify the complete recovery set before the first live write. Abort with the affected path if any required copy fails. Assert that every current file remains unchanged and that no successful restore plan exists.

[Services/BackupArchive.cs 281–309](../RenoDXCommander/Services/BackupArchive.cs#L281-L309) · [Services/BackupArchive.cs 454–468](../RenoDXCommander/Services/BackupArchive.cs#L454-L468)

<a id="rhi-03"></a>

### RHI-03 · A re-added manual game can uninstall ReShade from the previous folder

**Critical · Source trace**

Removing a manual card permits leaving its mods installed. A new card looks up ReShade by name and store first and checks existence in the record’s old folder. The new card displays the new path while its RsRecord still points to the old one. Uninstall uses both folders for different steps.

**Regression scenario** — Add a non-Vulkan manual title in A, install add-on ReShade, remove the card while keeping files, then add the same name in B while A still exists. Inspect RsRecord.InstallPath before invoking removal. The old name/store record wins even if B has a path match. The RenoDX lookup at MainViewModel.Install.cs lines 521–539 deserves the same test.

**Correction and acceptance test** — Resolve by normalized physical path for manual additions. Require explicit migration for a move. Assert that B starts uninstalled and installing or removing B leaves every file in A unchanged.

[MainWindow.Events.Install.cs 1188–1201](../RenoDXCommander/MainWindow.Events.Install.cs#L1188-L1201) · [ViewModels/MainViewModel.Install.cs 436–461](../RenoDXCommander/ViewModels/MainViewModel.Install.cs#L436-L461) · [ViewModels/MainViewModel.Install.cs 677–692](../RenoDXCommander/ViewModels/MainViewModel.Install.cs#L677-L692) · [ViewModels/MainViewModel.Install.cs 703–704](../RenoDXCommander/ViewModels/MainViewModel.Install.cs#L703-L704) · [ViewModels/MainViewModel.Install.cs 758–761](../RenoDXCommander/ViewModels/MainViewModel.Install.cs#L758-L761) · [ViewModels/MainViewModel.Install.Luma.cs 580–598](../RenoDXCommander/ViewModels/MainViewModel.Install.Luma.cs#L580-L598) · [Services/AuxInstallService.Install.cs 573–609](../RenoDXCommander/Services/AuxInstallService.Install.cs#L573-L609)

<a id="rhi-04"></a>

### RHI-04 · DXVK preflight accepts a replacement DLL that uninstall will delete

**Critical · Partial reproduction**

The standard non-DX8 removal path trusts InstalledDlls. The preflight checks whether each file opens exclusively, then the root loop deletes whatever currently occupies that name. A game repair or another tool can replace that DLL after install.

**Observed behavior** — I supplied a record listing dxgi.dll and a writable placeholder containing unrelated bytes. IsDxvkFileStatic returned false and UninstallPreflight returned null, meaning no objection. I traced the subsequent delete in source and did not invoke the tracked uninstall against any real installation.

**Correction and acceptance test** — Record the deployed file identity. Require an ownership match before removing it, preserve an unexpected replacement and any backup, and report a conflict. Include changed and legitimately upgraded DXVK files in tests.

[Services/DxvkService.Tracking.cs 35–47](../RenoDXCommander/Services/DxvkService.Tracking.cs#L35-L47) · [Services/DxvkService.Install.cs 509–549](../RenoDXCommander/Services/DxvkService.Install.cs#L509-L549) · [Services/DxvkService.Install.cs 785–812](../RenoDXCommander/Services/DxvkService.Install.cs#L785-L812) · [Services/DxvkService.cs 625–637](../RenoDXCommander/Services/DxvkService.cs#L625-L637)

<a id="rhi-05"></a>

### RHI-05 · Later Streamline swaps can overwrite files absent from the original backup

**Critical · Partial reproduction**

An existing readable ZIP with any entry makes backup return success. A newly installed or formerly inaccessible plugin can subsequently pass the copy checks even though its original is absent from that ZIP. Both downloaded and custom swaps use plain overwrites.

**Observed behavior** — I backed up sl.common.dll alone, added sl.deepdvc.dll and repeated BackupStreamlineToZip. Both calls returned true. The ZIP still contained only sl.common.dll. The subsequent overwrite requires a matching replacement in the selected build and was verified by inspection.

**Correction and acceptance test** — Before copying, compare the exact replacement set against recoverable entries. Add missing originals atomically without replacing older originals, or skip those files. Test a game update adding a plugin between swaps and a plugin becoming readable again.

[Services/DlssStreamlineService.Swap.cs 212–244](../RenoDXCommander/Services/DlssStreamlineService.Swap.cs#L212-L244) · [Services/DlssStreamlineService.Swap.cs 310–336](../RenoDXCommander/Services/DlssStreamlineService.Swap.cs#L310-L336) · [Services/DlssStreamlineService.Swap.cs 633–679](../RenoDXCommander/Services/DlssStreamlineService.Swap.cs#L633-L679) · [Services/DlssStreamlineService.Swap.cs 708–717](../RenoDXCommander/Services/DlssStreamlineService.Swap.cs#L708-L717)

<a id="rhi-06"></a>

### RHI-06 · A successful backup can omit settings entirely

**High · Reproduced**

AddFile catches read and copy failures without returning a result. Write publishes the ZIP and the caller records success and may prune older backups. The same helper copies game configs after the manifest has already listed them.

**Observed behavior** — I held settings.json with FileShare.None and called Write. It returned normally. The ZIP contained only backup.json. A failure during copying also needs testing because the entry is created before the copy completes.

**Correction and acceptance test** — Fail closed for required files. Report optional omissions explicitly and derive the inventory from completed writes. Preserve the previous known-good backup and retention state on failure. Test locked files and interrupted reads.

[Services/BackupArchive.cs 175–198](../RenoDXCommander/Services/BackupArchive.cs#L175-L198) · [Services/BackupArchive.cs 431–446](../RenoDXCommander/Services/BackupArchive.cs#L431-L446) · [ViewModels/MainViewModel.Backup.cs 118–157](../RenoDXCommander/ViewModels/MainViewModel.Backup.cs#L118-L157)

<a id="rhi-07"></a>

### RHI-07 · A failed restore leaves a mixture of old and new data

**High · Reproduced**

Restore clears the prior working directory, extracts into live paths one at a time and saves the plan last. A late failure has no rollback. The startup handler deletes the staged ZIP in finally even after failure. The original user-selected backup can still exist elsewhere.

**Observed behavior** — I backed up settings and a journal, changed both, locked the journal, then restored. Settings reverted, the journal retained its newer content and restore/plan.json was absent. ApplyData threw an I/O exception.

**Correction and acceptance test** — Validate and stage every entry before committing. Keep a recovery journal across process exit. Roll back on failure or resume explicitly on restart. Test a lock on each destination in turn, including the last plan write.

[Services/BackupArchive.cs 281–331](../RenoDXCommander/Services/BackupArchive.cs#L281-L331) · [Services/BackupArchive.cs 448–452](../RenoDXCommander/Services/BackupArchive.cs#L448-L452) · [BackupRestoreHelper.cs 62–99](../RenoDXCommander/BackupRestoreHelper.cs#L62-L99)

<a id="rhi-08"></a>

### RHI-08 · A late ZIP failure strands partially installed runtime files

**High · Reproduced**

The installer commits files individually and writes the ownership list only after the loop. The tracking record comes later still. AddToList also logs and suppresses failure to write the inventory.

**Observed behavior** — I placed a directory named late.ini at the final destination. Extraction threw after installing the add-on and helper, leaving late.ini.rhi-tmp and no package list. In a separate run a directory at the list path allowed extraction to return successfully without a usable list.

**Correction and acceptance test** — Stage and validate the entire package and inventory, then commit with rollback. Treat an unwritable inventory as an install failure. Assert a clean destination and intact previous version after a failure at every step.

[Services/RenoDxZipPackage.cs 54–88](../RenoDXCommander/Services/RenoDxZipPackage.cs#L54-L88) · [Services/ModInstallService.cs 334–362](../RenoDXCommander/Services/ModInstallService.cs#L334-L362)

<a id="rhi-09"></a>

### RHI-09 · Failed package removal discards the list needed for retry

**High · Reproduced**

Removal catches each failure and then deletes the whole package list. The caller removes the installation record. Subsequent cleanup cannot discover the helper through the original inventory.

**Observed behavior** — I locked the extracted helper.dll exclusively and called RemoveFiles. The helper remained and the list disappeared. The primary add-on is managed by the caller and was deliberately outside this helper test.

**Correction and acceptance test** — Retain unresolved paths and a retryable record. Return partial failure to the caller. Verify that after releasing the lock a second removal cleans the helper and only then deletes the inventory.

[Services/RenoDxZipPackage.cs 99–118](../RenoDXCommander/Services/RenoDxZipPackage.cs#L99-L118) · [Services/ModInstallService.cs 782–801](../RenoDXCommander/Services/ModInstallService.cs#L782-L801)

<a id="rhi-10"></a>

### RHI-10 · DLSS restore reports success although the custom DLL remains active

**High · Reproduced**

SentinelRestore logs failures and returns void. Restore then deletes the custom marker and returns true. Mass restore counts that result as a successful restoration.

**Observed behavior** — I created a placeholder nvngx_dlss.dll, a nonempty .original and a .rhi_custom marker. With the active DLL locked, Restore returned true, the custom bytes and original were still present, and the marker was gone.

**Correction and acceptance test** — Return a distinct result for restored, unchanged, owned elsewhere and failed. Retain the marker on failure. Release the lock and verify that retry restores stock bytes and counts a single success.

[Services/DlssStreamlineService.Swap.cs 360–381](../RenoDXCommander/Services/DlssStreamlineService.Swap.cs#L360-L381) · [Services/AuxInstallService.cs 663–695](../RenoDXCommander/Services/AuxInstallService.cs#L663-L695) · [MassDlssDeployDialog.cs 350–355](../RenoDXCommander/MassDlssDeployDialog.cs#L350-L355)

<a id="rhi-11"></a>

### RHI-11 · Streamline restore can stop after restoring only part of a set

**High · Source trace**

The ZIP fallback runs only when the total number restored from local backups is zero. One successful local restore suppresses ZIP recovery for every other DLL. The method can log completion with a mix of original and swapped versions.

**Regression scenario** — Use two swapped files. Give one a valid local .original and keep both originals in the ZIP. Expect the local original to win for that file and the ZIP to supply the other. Inspect both bytes after one restore.

**Correction and acceptance test** — Track restoration and ownership per filename. Fill only missing, unprotected names from the ZIP. Retain the ZIP until every recoverable file has a known outcome.

[Services/DlssStreamlineService.Swap.cs 511–562](../RenoDXCommander/Services/DlssStreamlineService.Swap.cs#L511-L562) · [Services/DlssStreamlineService.Swap.cs 573–585](../RenoDXCommander/Services/DlssStreamlineService.Swap.cs#L573-L585)

<a id="rhi-12"></a>

### RHI-12 · Remove Game can discard the card after incomplete cleanup

**High · Source trace**

The UI promises to uninstall all managed components. Its inventory and cleanup omit DOF Fix and Anti-Deadzone. With only one of those installed the checkbox is absent. A thrown error in an earlier uninstall also stops the rest, gets logged, and still permits card removal. The control path checks some remaining components.

**Regression scenario** — Test a manual game with only DOF Fix, then one with Anti-Deadzone plus ReShade. Separately make the first selected uninstall fail. Compare the dialog, files left on disk and whether the card remains available for retry.

**Correction and acceptance test** — Share inventory and removal outcomes between UI and control. Keep the card on incomplete cleanup unless the user explicitly chooses to leave files. Distinguish shared global resources from per-game files.

[MainWindow.Events.Install.cs 1156–1168](../RenoDXCommander/MainWindow.Events.Install.cs#L1156-L1168) · [MainWindow.Events.Install.cs 1190–1201](../RenoDXCommander/MainWindow.Events.Install.cs#L1190-L1201) · [MainWindow.Events.Install.cs 1237–1275](../RenoDXCommander/MainWindow.Events.Install.cs#L1237-L1275) · [MainWindow.Control.Library.cs 191–206](../RenoDXCommander/MainWindow.Control.Library.cs#L191-L206) · [ViewModels/MainViewModel.AntiDeadzone.cs 12–23](../RenoDXCommander/ViewModels/MainViewModel.AntiDeadzone.cs#L12-L23) · [MainWindow.Events.Install.cs 405–419](../RenoDXCommander/MainWindow.Events.Install.cs#L405-L419)

<a id="rhi-13"></a>

### RHI-13 · Switching away from No Addons can remove ReShade before the new build is ready

**High · Source trace**

For a standard non-Luma installation, disabling No Addons removes the current DLL and shaders and sets NotInstalled. Async staging is checked afterwards. If it fails the method returns false although the old installation is already gone. Even on success automatic reinstall tests the new IsRsInstalled value. Reset also disables No Addons before checking the channel override, which is normally null for No Addons.

**Regression scenario** — Start with installed No Addons. Select Async with empty staging and no network, then repeat online with Stable and through Reset. Check the DLL, shaders, channel and status after each attempt.

**Correction and acceptance test** — Stage first and capture whether ReShade was installed before changing flags. Replace transactionally and restore the prior files on failure. Test previously installed and previously absent cases.

[DetailPanelBuilder.Overrides.RsShared.cs 224–262](../RenoDXCommander/DetailPanelBuilder.Overrides.RsShared.cs#L224-L262) · [DetailPanelBuilder.Overrides.RsShared.cs 296–305](../RenoDXCommander/DetailPanelBuilder.Overrides.RsShared.cs#L296-L305) · [ViewModels/MainViewModel.Install.Luma.cs 1921–1955](../RenoDXCommander/ViewModels/MainViewModel.Install.Luma.cs#L1921-L1955) · [ViewModels/GameCardViewModel.ReShade.cs 112–113](../RenoDXCommander/ViewModels/GameCardViewModel.ReShade.cs#L112-L113) · [DetailPanelBuilder.Overrides.GameShared.cs 256–274](../RenoDXCommander/DetailPanelBuilder.Overrides.GameShared.cs#L256-L274)

<a id="rhi-14"></a>

### RHI-14 · OptiScaler failure is counted as success and can trigger extra writes

**High · Source trace**

UpdateAsync returns a plain Task. Multiple abort paths return normally and the top-level catch suppresses exceptions. Custom redeploy increments its success count on any normal return. For qualifying variants, Update All can continue with Streamline and DLSS Enabler after the main update aborted.

**Regression scenario** — Force unavailable staging or omit the installed DLL filename. In custom redeploy inspect the success count. In Update All enable both secondary deployments and assert neither runs after main failure.

**Correction and acceptance test** — Return a structured outcome with the installed version and failure reason. Count success and run follow-up deployments only after the main write commits. Show the per-game reason.

[Services/OptiScalerService.Install.cs 1567–1578](../RenoDXCommander/Services/OptiScalerService.Install.cs#L1567-L1578) · [Services/OptiScalerService.Install.cs 1636–1653](../RenoDXCommander/Services/OptiScalerService.Install.cs#L1636-L1653) · [Services/OptiScalerService.Install.cs 1981–1987](../RenoDXCommander/Services/OptiScalerService.Install.cs#L1981-L1987) · [SettingsHandler.OsCustomBuilds.cs 339–354](../RenoDXCommander/SettingsHandler.OsCustomBuilds.cs#L339-L354) · [ViewModels/MainViewModel.Update.All.cs 211–237](../RenoDXCommander/ViewModels/MainViewModel.Update.All.cs#L211-L237)

<a id="rhi-15"></a>

### RHI-15 · Manual additions initially ignore saved update exclusions and No Addons

**High · Source trace**

The immediate card omits Display Commander and OptiScaler exclusions and UseNormalReShade. Its auxiliary scan fills component state without initializing these flags. The full and cached constructors do initialize them. Update selection reads the card flags.

**Regression scenario** — Keep saved Manual overrides, remove the card without uninstalling, then re-add it. Compare the immediate card against a fresh full scan. With an available update, compare the eligible set before and after refresh.

**Correction and acceptance test** — Use one shared settings initializer for manual, full and cached cards. Compare all settings in a table-driven test, including stored false values and same-name titles on different stores.

[ViewModels/MainViewModel.Install.cs 747–764](../RenoDXCommander/ViewModels/MainViewModel.Install.cs#L747-L764) · [ViewModels/MainViewModel.Install.cs 861–864](../RenoDXCommander/ViewModels/MainViewModel.Install.cs#L861-L864) · [ViewModels/MainViewModel.Install.Components.cs 26–145](../RenoDXCommander/ViewModels/MainViewModel.Install.Components.cs#L26-L145) · [ViewModels/MainViewModel.BuildCards.cs 882–889](../RenoDXCommander/ViewModels/MainViewModel.BuildCards.cs#L882-L889) · [ViewModels/MainViewModel.CacheLoad.cs 732–739](../RenoDXCommander/ViewModels/MainViewModel.CacheLoad.cs#L732-L739) · [ViewModels/MainViewModel.Update.All.cs 95–99](../RenoDXCommander/ViewModels/MainViewModel.Update.All.cs#L95-L99) · [ViewModels/MainViewModel.Update.All.cs 160–164](../RenoDXCommander/ViewModels/MainViewModel.Update.All.cs#L160-L164)

<a id="rhi-16"></a>

### RHI-16 · Desktop Update All lacks the running-game check for shared Vulkan ReShade

**High · Source trace**

Safe Mode is checked at the button. A normal running game need not be in Safe Mode. The shared layer path selects installed Vulkan cards and can attempt a layer sync and INI merge while a game is running. The control and automatic paths have explicit checks. Actual DLL replacement can be blocked by Windows.

**Regression scenario** — Use two installed Vulkan cards and mark one running outside Safe Mode. Trigger a desktop Update All for another component. Observe calls to layer sync and INI merge with test doubles. Compare the control path.

**Correction and acceptance test** — Centralize the shared-layer running check before any write. Pass the whole relevant group, defer the layer and explain which game blocked it. Keep unrelated updates available.

[MainWindow.Events.Install.cs 20–23](../RenoDXCommander/MainWindow.Events.Install.cs#L20-L23) · [MainWindow.Events.Install.cs 55–61](../RenoDXCommander/MainWindow.Events.Install.cs#L55-L61) · [MainWindow.SafeMode.cs 243–248](../RenoDXCommander/MainWindow.SafeMode.cs#L243-L248) · [ViewModels/MainViewModel.Update.All.cs 47–55](../RenoDXCommander/ViewModels/MainViewModel.Update.All.cs#L47-L55) · [Services/UpdateOrchestrationService.cs 309–347](../RenoDXCommander/Services/UpdateOrchestrationService.cs#L309-L347) · [Services/ControlCommands.cs 19–28](../RenoDXCommander/Services/ControlCommands.cs#L19-L28) · [Services/AutoUpdateService.cs 127–139](../RenoDXCommander/Services/AutoUpdateService.cs#L127-L139)

<a id="rhi-17"></a>

### RHI-17 · Hidden emulator bundles bypass the desktop update list

**Medium · Source trace**

The update list skips hidden cards. The separate emulator pass uses the full card list and filters only on emulator status, availability and exclusion. The bundle installer does not recheck visibility.

**Regression scenario** — Give an emulator a pending update, hide it and run Update All for a visible title. Assert zero download and deploy calls for the hidden emulator.

**Correction and acceptance test** — Apply the shared eligibility rule to the emulator pass. Test hiding after an update check and explicitly excluding a visible emulator.

[Services/UpdateAllList.cs 22–28](../RenoDXCommander/Services/UpdateAllList.cs#L22-L28) · [ViewModels/MainViewModel.Update.Check.cs 662–665](../RenoDXCommander/ViewModels/MainViewModel.Update.Check.cs#L662-L665) · [ViewModels/MainViewModel.Update.All.cs 15–20](../RenoDXCommander/ViewModels/MainViewModel.Update.All.cs#L15-L20) · [ViewModels/MainViewModel.Update.All.cs 38–44](../RenoDXCommander/ViewModels/MainViewModel.Update.All.cs#L38-L44) · [ViewModels/MainViewModel.Install.Components.cs 154–171](../RenoDXCommander/ViewModels/MainViewModel.Install.Components.cs#L154-L171)

<a id="rhi-18"></a>

### RHI-18 · Reset can announce completion despite failed or unfinished work

**Medium · Source trace**

The reset method logs several failures and returns null, the UI success signal. The add-on deployment is launched without awaiting completion. Logging that a DXVK variant was intentionally retained is useful, but the user sees Reset done even when that setting remains.

**Regression scenario** — Simulate blocked DXVK removal and delayed add-on deployment. Observe the completion label and retained variant. Repeat with a failed channel change.

**Correction and acceptance test** — Collect per-step results, await file operations and show a partial result listing retained settings. Keep the existing protection that prevents changing the variant beneath installed DXVK.

[DetailPanelBuilder.Overrides.GameShared.cs 165–188](../RenoDXCommander/DetailPanelBuilder.Overrides.GameShared.cs#L165-L188) · [DetailPanelBuilder.Overrides.GameShared.cs 212–223](../RenoDXCommander/DetailPanelBuilder.Overrides.GameShared.cs#L212-L223) · [DetailPanelBuilder.Overrides.GameShared.cs 248–274](../RenoDXCommander/DetailPanelBuilder.Overrides.GameShared.cs#L248-L274) · [DetailPanelBuilder.Overrides.GameShared.cs 317–322](../RenoDXCommander/DetailPanelBuilder.Overrides.GameShared.cs#L317-L322) · [DetailLayoutHost.GameSettings.Identity.cs 159–179](../RenoDXCommander/DetailLayoutHost.GameSettings.Identity.cs#L159-L179)

<a id="rhi-19"></a>

### RHI-19 · Start with Windows can stay On without a working startup entry

**Medium · Source trace**

The handler saves the preference before opening the current-user Run key. A missing key causes a silent return. A failed write is logged without reverting the preference. The settings panel reads the preference and the equality guard skips an unchanged selection. Moving the executable or restoring settings can also leave a stale command.

**Regression scenario** — In an isolated Windows account test a missing Run key, a denied write, a moved executable, settings restored on a second PC and an entry disabled in Startup Apps. Test both Admin Mode states and check the tray after sign-in. The supplied logs cannot identify which case occurred.

**Correction and acceptance test** — Read back the command and show registration status separately from preference. Offer repair for missing or stale entries. Respect a user-disabled Windows startup item. Surface write failures and log handoff outcomes.

[MainWindow.Events.Settings.cs 1451–1484](../RenoDXCommander/MainWindow.Events.Settings.cs#L1451-L1484) · [SettingsHandler.cs 274](../RenoDXCommander/SettingsHandler.cs#L274) · [ViewModels/SettingsViewModel.cs 882](../RenoDXCommander/ViewModels/SettingsViewModel.cs#L882) · [ViewModels/SettingsViewModel.cs 1189](../RenoDXCommander/ViewModels/SettingsViewModel.cs#L1189) · [Program.cs 102–112](../RenoDXCommander/Program.cs#L102-L112) · [App.xaml.cs 241–242](../RenoDXCommander/App.xaml.cs#L241-L242) · [App.xaml.cs 293–299](../RenoDXCommander/App.xaml.cs#L293-L299)

<a id="rhi-20"></a>

### RHI-20 · Backup bookkeeping invalidates the next change check

**Medium · Reproduced**

Fingerprint includes settings.json length and modification time. After computing the hash, a successful backup persists LastBackupHash and LastBackupUtc in that file. The next eligible check sees a difference even when users changed nothing. Five-file retention can rotate out useful history.

**Observed behavior** — I fingerprinted a fixture, wrote only those two bookkeeping fields and fingerprinted again. The hashes differed. This tests the change detector directly, without waiting for the scheduling interval.

**Correction and acceptance test** — Hash normalized substantive settings with volatile backup metadata excluded. Verify that two eligible runs with no user change produce one archive and that a real setting change produces another.

[Services/BackupArchive.cs 27–38](../RenoDXCommander/Services/BackupArchive.cs#L27-L38) · [Services/BackupArchive.cs 211–234](../RenoDXCommander/Services/BackupArchive.cs#L211-L234) · [ViewModels/MainViewModel.Backup.cs 118–125](../RenoDXCommander/ViewModels/MainViewModel.Backup.cs#L118-L125) · [ViewModels/MainViewModel.Backup.cs 151–155](../RenoDXCommander/ViewModels/MainViewModel.Backup.cs#L151-L155) · [ViewModels/MainViewModel.Backup.cs 173–205](../RenoDXCommander/ViewModels/MainViewModel.Backup.cs#L173-L205) · [ViewModels/SettingsViewModel.cs 1110–1112](../RenoDXCommander/ViewModels/SettingsViewModel.cs#L1110-L1112) · [Services/SettingsFile.cs 9–11](../RenoDXCommander/Services/SettingsFile.cs#L9-L11)

<a id="rhi-21"></a>

### RHI-21 · Two manual backups in the same minute target the same file

**Medium · Partial reproduction**

Manual backups have minute-resolution names. The lock prevents overlapping work but permits consecutive saves. Write deletes an existing destination before moving the new file, so a second manual backup can replace the first recovery point or lose it if the move fails.

**Observed behavior** — I called Write twice with the same path and different settings. Only one archive remained and it held the second value. The minute-resolution path collision follows from the view model. Repeat through the UI within one minute and simulate failure committing the second file.

**Correction and acceptance test** — Use a unique destination per manual snapshot with collision-safe creation. Keep the previous archive until the replacement has been finalized and checked.

[ViewModels/MainViewModel.Backup.cs 110–114](../RenoDXCommander/ViewModels/MainViewModel.Backup.cs#L110-L114) · [ViewModels/MainViewModel.Backup.cs 139–142](../RenoDXCommander/ViewModels/MainViewModel.Backup.cs#L139-L142) · [Services/BackupArchive.cs 165–175](../RenoDXCommander/Services/BackupArchive.cs#L165-L175) · [Services/BackupArchive.cs 197–203](../RenoDXCommander/Services/BackupArchive.cs#L197-L203)

<a id="rhi-22"></a>

### RHI-22 · Older file timestamps abort backup creation

**Medium · Reproduced**

The ZIP entry receives the source timestamp directly. An out-of-range timestamp throws ArgumentOutOfRangeException outside the file helper and view-model catch filters. The outer UI handler logs the exception.

**Observed behavior** — I set the fixture settings file date to 1 January 1975. Write raised ArgumentOutOfRangeException. Imported custom files can also carry unusual dates.

**Correction and acceptance test** — Normalize entry timestamps to the writable ZIP range. Test both bounds, preserve file bytes and surface any remaining failure in the dialog.

[Services/BackupArchive.cs 431–445](../RenoDXCommander/Services/BackupArchive.cs#L431-L445) · [ViewModels/MainViewModel.Backup.cs 159–164](../RenoDXCommander/ViewModels/MainViewModel.Backup.cs#L159-L164) · [SettingsHandler.Backup.cs 112–119](../RenoDXCommander/SettingsHandler.Backup.cs#L112-L119)

<a id="rhi-23"></a>

### RHI-23 · Anti-Deadzone removal can leave an orphan marker that blocks reinstall

**Medium · Reproduced**

Removal deletes the proxy, then the profile, then the ownership marker. If the last delete fails, another removal returns early because the profile is gone. Installation refuses any existing marker.

**Observed behavior** — I installed into a temporary directory using the embedded x64 proxy without loading it, made xinput1_4.dll.original read-only and removed the component. After clearing read-only and retrying, the marker remained. Reinstall refused the conflict.

**Correction and acceptance test** — Keep recoverable ownership information until cleanup commits. Test a failure at each deletion and ensure retry succeeds without adopting an unrelated marker.

[Services/AntiDeadzoneService.cs 116–128](../RenoDXCommander/Services/AntiDeadzoneService.cs#L116-L128) · [Services/AntiDeadzoneService.cs 171–187](../RenoDXCommander/Services/AntiDeadzoneService.cs#L171-L187)

<a id="rhi-24"></a>

### RHI-24 · MCP reports an expired request as an internal error

**Low · Reproduced**

Pipe exchange uses a cancellation token for its reply deadline. The CLI maps cancellation to timeout. MCP handles TimeoutException as not_running and sends cancellation to the generic internal-error branch. Automation loses the distinction between a slow operation and a server fault.

**Observed behavior** — I invoked HandleMessageAsync with an rhi_ping tool call and a sender returning a canceled Task<ControlReply>. The result was isError=true, code internal and message “A task was canceled.” No live pipe was used.

**Correction and acceptance test** — Handle deadline cancellation explicitly, distinguish connection timeout from reply timeout and indicate that a timed-out write may still complete. Test success, absent server, timeout and caller cancellation separately.

[RHI.Cli/McpServer.cs 37–43](../RHI.Cli/McpServer.cs#L37-L43) · [RHI.Cli/McpServer.cs 100–126](../RHI.Cli/McpServer.cs#L100-L126) · [RHI.Cli/Program.cs 283–286](../RHI.Cli/Program.cs#L283-L286) · [RHI.Cli/Program.cs 400–408](../RHI.Cli/Program.cs#L400-L408)

## Three timing risks to test separately

These are plausible failure schedules. None was observed in a live session. They are excluded from the 24 findings.

**A. Bound card changes off the UI thread.** [UpdateOrchestrationService.cs](../RenoDXCommander/Services/UpdateOrchestrationService.cs#L254-L306) sets busy state directly before awaiting installation with ConfigureAwait(false). A later loop iteration can run on a worker. [The Vulkan branch](../RenoDXCommander/Services/UpdateOrchestrationService.cs#L334-L359) directly sets RsIsInstalling and RsActionMessage after two such awaits, before entering the per-card try. [GameCardViewModel.ReShade.cs](../RenoDXCommander/ViewModels/GameCardViewModel.ReShade.cs#L219) raises dependent changes. A bound UI subscriber could throw or leave busy state stuck. Run two delayed proxy updates and one Vulkan update with a live selected card, record thread access for each setter and inject failure on the second update. Dispatch the whole state transition, including cleanup.

**B. QuickSwitch shutdown can overlap a new worker.** [QuickSwitch.cpp](../RHI.QuickSwitch/QuickSwitch.cpp#L73-L101) clears global handles before signaling and ignores the result of the 1.5-second wait. The [worker](../RHI.QuickSwitch/QuickSwitch.cpp#L448-L495) reads the same event without that mutex and can construct a wait without a stop event. A later start clears shared shutdown state. Exercise repeated last-device destruction and immediate recreation while the worker is connecting or waiting for input. Verify exactly one live worker and a bounded shutdown. Give each worker stable stop state and keep its lifetime distinct until termination is acknowledged. Confirm that the packaged binary matches the source before attributing a field incident.

**C. An existing download can be left under a temporary name.** [DropFiles.cs](../RHI.DropHelper/DropFiles.cs#L13-L58) renames a file already in the watched folder to .rhidrop and then moves it back. The second move retries I/O errors for roughly two seconds. A prolonged lock, a conflicting new file or process exit between moves can leave the original under the temporary name. Test contention during the second move and a restart. Prefer an explicit watcher notification. If renaming remains necessary, recover stranded files without overwriting a new arrival.

## Additional coverage notes

- **Startup incident.** All 10 session logs supplied for 28–29 December show startMinimized=False and elevated=True. The newest was 29 December at 21:04:00 on 2.9.7.7 beta 4. No registration write or failure was present. The audited code is the 2.9.7.7 release checkout. Elevated execution alone does not establish that Admin Mode caused this report. The app supports forwarding the minimized request. The archive cannot show the affected user’s Run value, Startup Apps state, executable compatibility flags or an attempt that failed before logging. Capture those facts and the first post-sign-in session before attributing the incident.
- **Package completeness.** The synthetic ZIP also contained runtime.dat, which the [extension allowlist](../RenoDXCommander/Services/RenoDxZipPackage.cs#L19-L21) ignored. There is no evidence here that a current published package needs this file. Validate runtime inventories against each supported package before expanding support. The existing [package removal test](../RenoDXCommander.Tests/RenoDxZipPackageTests.cs#L100-L119) creates its own backups after extraction. This explains why that test can pass alongside RHI-01.
- **Test gaps.** The existing [backup fingerprint test](../RenoDXCommander.Tests/BackupTests.cs#L226-L234) checks a changed install. Add a second check after persisting backup metadata. The [locked Streamline test](../RenoDXCommander.Tests/BugHuntDlssNvidiaTests.cs#L262-L276) covers a separate API from single-DLL Restore. A passing Streamline test does not validate RHI-10.
- **Controls and persistence.** The [game-add handler](../RenoDXCommander/MainWindow.Control.Expanded.cs#L1519-L1536) accepts a requested store, but the immediate card and [saved manual game](../RenoDXCommander/ViewModels/MainViewModel.CacheLoad.cs#L378-L381) use Manual. Confirm whether the store is intended as a lookup hint or a persisted identity before changing that contract. Include both in the wrong-folder regression test.

## Reproducing the filesystem evidence

Use the x64 test output from the command above. Create a unique scratch directory per case. Never point these tests at a library or live RHI data directory. The probes were run interactively and are not committed test cases.

1. **Package fixture.** Create a ZIP in this order with plain text payloads in example.addon64, helper.dll, runtime.dat and late.ini. Call RenoDxZipPackage.Extract(zip, game) and RemoveFiles(game, "example.addon64", null) as appropriate. Vary only the pre-existing file, lock or directory collision described in 01, 08 and 09. Compare file names and contents after each step.
2. **Backup fixture.** Use a default BackupManifest, empty Dictionary<int,string> and settings.json in a temporary data root. Pass a separate archive filename to BackupArchive.Write with no NVIDIA JSON. Change the current settings after writing. For 07 also include game_journal.json before backup and hold it exclusively during ApplyData. Inspect both files and restore/plan.json after the call. For 20 change only the bookkeeping fields between Fingerprint calls.
3. **DLL fixture.** Use text payloads with the indicated filenames. For 10 the instance was allocated without running the service constructor, isolating the Restore method from service startup and external state. Test a real .original and a custom marker with the active file held by FileShare.None. For 05 call the two-argument BackupStreamlineToZip with an explicit temporary output and inspect the entry list after each call.
4. **Controller and MCP fixtures.** Use default StickSettings and the embedded x64 xinput1_4.dll resource in an empty temporary game directory. Clear the read-only attribute before retry. For MCP use the injected sender overload of HandleMessageAsync and an already canceled reply task. These cases need neither a running game nor an RHI pipe.

## Repair order and sign-off

1. **Protect existing files.** Start with 01–05, 08 and 09. Require exact bytes after a round trip, no change outside the chosen installation, and retryable ownership records after failure. Include duplicate store names, same-name manual folders and changed files.
2. **Make recovery dependable.** Cover 02, 06, 07 and 20–22 with a test that fails each operation in turn. No incomplete archive should count toward retention. After interruption the user must have either the previous consistent data or an explicit recovery path.
3. **Make completion truthful.** Cover 10–14, 18, 23 and 24. Check disk state, persisted records, visible status and control replies together. A blocked operation must remain visible and retryable.
4. **Align entry points.** Compare desktop, automatic, CLI and MCP eligibility for 15–17. Include hidden, running, pinned, normal, Safe Mode and shared Vulkan cases. Exercise 19 in an isolated Windows account with both Admin Mode states.
5. **Verify the built application after fixes.** Run the new focused tests followed by the complete x64 suite, manifest validation and localization checks. Follow the repository publish and reopen procedure for code changes. Repeat the relevant scenarios in the published build. Record any remaining skips and hardware-dependent gaps separately.

## Follow-up for 2.9.7.9, first local fixes

The audit above describes the original revision. These local changes are based on the subsequent 2.9.7.8 release (f4b503e0). They have not been released.

| Findings | Local result | Remaining boundary |
|---|---|---|
| 01, 08, 09 | ZIP extraction preserves existing files, keeps the first backup through updates and reverses writes when the package list cannot commit. Failed package cleanup keeps the inventory for retry. | Rollback handles file-operation exceptions. It cannot recover originals lost before this change or guarantee recovery after a process crash. The installation database is saved separately. |
| 02, 07 | A blocked safety folder or locked later file aborts before live files or the previous plan change. | 07 remains open for failure during the subsequent extraction or plan write. |
| 06, 22 | A failed read of a file selected for copying aborts the archive write. Pre-1980 timestamps no longer break ZIP creation. | Optional exports and files skipped before copying are separate. The same-minute naming issue in 21 remains open. |

Ten regression tests were added in [RenoDxZipPackageTests](../RenoDXCommander.Tests/RenoDxZipPackageTests.cs) and [BackupTests](../RenoDXCommander.Tests/BackupTests.cs). The x64 suite passed 3,701 tests with 7 asset-dependent skips and no failures. Two further focused runs each passed 37 tests. The next critical items are 03, 04 and 05. No change to the startup setting is included in this batch.

## Second local verification for 2.9.7.9

| Findings | Change | Verification and limits |
|---|---|---|
| 03 | Manual game records require a matching installation folder, including during cached startup and refresh. | ManualRecordMatchingTests covers same-name installs and storefront reconciliation. |
| 04 | DXVK checks for replacements before removal, update and reinstall. | DxvkFileSafetyTests covers changed files and plugin moves. Older installs without recorded hashes can only be checked for DXVK identification. |
| 05, 11 | Streamline extends backup coverage for new plugins and selects local or ZIP originals per file. | DlssRestoreSafetyTests checks locked sources and mixed backups. Earlier originals already lost cannot be reconstructed. |
| 07 | Restore stages the data and plan, then reverses completed changes on failure. | BackupTests blocks a late replacement and verifies the prior data and plan. Rollback requires writable destinations and does not cover process termination. |
| 10 | DLSS restore propagates write failures and preserves the custom marker and backup for retry. | DlssRestoreSafetyTests verifies a locked DLL followed by a successful retry. |
| 14 | OptiScaler returns an explicit update result. Callers count completed updates and skip follow-up deployment on failure. | BugHuntOptiScalerTests covers an unavailable build and a locked proxy followed by retry. This does not make every OptiScaler write transactional. |

The x64 suite passed 3,717 tests with 7 skips and no failures. A separate focused rerun passed all 126 tests. The local publish was verified by timestamp and startup. The executable still reports 2.9.7.8 pending release.
