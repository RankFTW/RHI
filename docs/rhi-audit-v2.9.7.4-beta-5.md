# RHI independent code audit

**ReShade HDR Installer v2.9.7.4 Beta 5** · 27 December 2026 · [Reviewed commit 789eb1c3](https://github.com/RankFTW/RHI/tree/789eb1c343305433917aaf99e580159514388172)

[Implementation checklist and phase progress](#shared-implementation-checklist) · [Verification notes](#follow-up-review) · [Audit scope](#scope-and-evidence)

## Executive summary

The first issue to address is **shader synchronisation deleting working files after an incomplete staging operation**. One staging directory feeds multiple games, so a single missing source file can affect several installations during a routine background scan. The next priorities are preserving journal notes and display-mode originals, then making DLL changes recoverable when an operation fails.

The review found a recurring pattern. RHI has safeguards for many operations, but a second route to the same operation sometimes skips a safeguard. Examples include GAC installation branching before the standard foreign-DLL check, FG Unlock checking ownership on update but skipping it on removal, and preset deployment losing the store identity after saving it correctly.

| Section | Count | Recommended use |
| --- | ---: | --- |
| [High priority](#high-priority) | 6 | Verify first in isolated folders. Prioritise loss of user data and working installations. |
| [Medium priority](#medium-priority) | 12 | Findings 7–16 plus [correctness issues in #17 and #22](#follow-up-review). |
| [Performance](#performance-opportunities) | 6 | Includes #17 and #22, also counted under correctness. Measure before changing behaviour. |
| [Architecture](#longer-term-recommendations) | 4 | Consolidate repeated logic as affected components change. |

> **Verification summary (notes for Astra, verified against `789eb1c3`):** All 22 concrete findings (#1–#22) are **Confirmed** against the live codebase — zero false positives. Several are slightly broader than originally noted (#7 also breaks `GetReShadeChannelOverride` and Update All exclusions; #12 also hits single-game DOF Fix installs in `MainWindow.Events.Install.cs`; #13/#14 have sibling omissions in `MassDeployHandler` and `MainWindow.Events*`; #22 is a correctness bug, not just perf). Inline verification notes below flag what works, what doesn't, existing helpers to reuse (`NewestOnlyWriter`, `SentinelBackupReplacingOwn`, `ShaderPackService.Deploy.cs` extras preservation), and pitfalls to avoid when implementing fixes.

## Shared implementation checklist

**All eight phases have been evaluated.** See [Phase 8](#phase-8) for outstanding coverage and deferred migrations. Phases 1–6 cover correctness. Phase 7 measures performance against the corrected behaviour. Phase 8 covers longer-term consolidation. Add regression tests with each fix, then use #26 to close gaps across entry points.

**Current team · 27 December 2026** — Mark requested solo delivery for Phases 5–8 while Neon usage is low. Astra handled implementation, self-review and published-build verification. This is a solo sign-off. The earlier independent reviews remain unchanged. Later assignments are provisional.

### How to sign off

1. Work down the list, one focused change at a time. Check the current branch, working tree and relevant [repository instructions](../AGENTS.md) before editing. The source links below describe Beta 5. Recheck the live code first.
2. The implementer ticks an item after recording the change and its test result. Use the linked finding and [follow-up review](#follow-up-review) for the full scenario. For code changes, follow the repository’s x64 publish, restart and patch-note workflow. Record an existing commit if available or identify the exact files and diff reviewed.
3. The reviewer checks the actual diff and surrounding callers, then independently exercises the failure and success cases on the identified build. Tick each sign-off only after recording its own evidence. For partial handoffs, list the completed item IDs beside the relevant box.
4. If a check fails, reopen that item and the affected sign-offs. Record what failed and what remains. Leave untested work open. A decision to defer a fix stays visible with a reason. Performance and design evaluations can conclude with no code change when the evidence supports it.
5. Tick the phase in the progress list once its items and both sign-offs are complete. Record Mark’s confirmation separately when he tests a build. The original review notes establish the starting point and do not count as approval of later changes.

### Phase progress

- [x] [1. Protect working shaders](#phase-1) — Neon
- [x] [2. Protect notes and settings](#phase-2) — Astra
- [x] [3. Make DLL changes recoverable](#phase-3) — Astra
- [x] [4. Keep the selected store throughout](#phase-4) — Astra
- [x] [5. Correct bulk deployment](#phase-5) — Astra (solo)
- [x] [6. Make update results reliable](#phase-6) — Astra (solo)
- [x] [7. Measure and optimise](#phase-7) — Astra (solo)
- [x] [8. Consolidate proven patterns](#phase-8) — Astra (solo)

**Handoff record format** — `Item ID | date | assistant | build or diff | test and result | remaining issue`. Append records below the relevant phase. Use the same item ID in review comments. The suffixes on #17 and #22 separate correctness (a) from performance (b).

### Phase 1

**Protect working shaders** — Neon implements, Astra reviews and Opus 5.6 verifies.

- [x] [#1](#finding-1) Preserve deployed shaders, textures and headers when staging is incomplete or busy. Repair missing sources and verify deliberate removals still work.
- [x] [#17a](#finding-17) Fix the picker’s staging root and incomplete cache checks. Compare the picker and CLI with a missing timestamp, a texture first and a later file missing.
- [x] **Diff review · Astra** — #1 and #17a approved on the sixth follow-up revision. See seventh review for copy failure and recovery results. Published-build verification remains open.
- [x] **Verification · Opus 5.6** — Run startup, Refresh and manual sync against two disposable installations. Compare file contents before and after a failed pack check. Passed on the 06:26 build. See the third verification for results and limits.

**Handoff records**

- `#1` | 2026-12-27 | Neon | Uncommitted working tree on `789eb1c3` (`ShaderPackService.Download.cs`, `ShaderPackService.Mirror.cs`, `ShaderPackService.Deploy.cs`, `ShaderStagingCompletenessTests.cs`, `RHI_PatchNotes.md`, `docs/release-notes/v2.9.7.4-beta-6.md`); published `RHI.exe` `2026-12-27 00:47` (0 warnings, 0 errors) | `dotnet test` full suite: 3,070 passed, 0 failed, 1 skipped (includes 5 new `#1` tests covering missing extracted effect + intact archive/timestamp local repair across 2 games, missing sources/headers without archive preservation, malformed & missing metadata pruning deferral, busy pack lock pruning deferral, and deliberate exclusions/pack deselection/explicit Off removal) | Pending Astra diff review and Opus 5.6 verification.
- `#17a` | 2026-12-27 | Neon | Uncommitted working tree on `789eb1c3` (`ShaderPackService.Download.cs`, `ShaderStagingCompletenessTests.cs`); published `RHI.exe` `2026-12-27 00:47` (0 warnings, 0 errors) | `dotnet test` full suite: 3,070 passed, 0 failed, 1 skipped (includes `PickerAndCli_Agree_WhenTimestampMissing_ShaderFirst_TextureFirst_And_LaterFileMissing` verifying `GetAllPackCacheStatesAsync` vs `IsPackCached` parity across `RsStagingDir` for shader-first, texture-first, missing timestamp, and missing later file with matching timestamp) | Pending Astra diff review and Opus 5.6 verification.

**Astra review · 27 December 2026 · Changes requested**

- **#17a passed its stated scenarios.** Reviewed the uncommitted diff on `789eb1c3` (Deploy `6b0514ad`, Download `50502a31`, Mirror `0db42d33`, tests `e5c45101`) and both patch notes. Ran `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter FullyQualifiedName~ShaderStagingCompletenessTests` against the existing x64 Debug build. All six passed. Picker and CLI now use the same recorded-file check.
- **#1 reopened.** Four additional service-level probes reproduced the outcomes below using the same compiled test fixture, temporary data and disposable game folders. These probes were run independently of the six test cases in the working tree. Full startup, Refresh and the published UI remain for Opus after re-review.

**Neon follow-up for #1** — Start each case with two deployed effects A and B. Add regression tests for each and check file contents as well as existence.

- [x] **Busy pack with valid metadata.** Hold the pack lock, leave the previous file list intact, replace staged A with partial text and sync. The game copy changed from `good A` to `partial`. The busy flag suppresses deletion but copies still run (`ShaderPackService.Mirror.cs` lines 73–99, 166 and 259). Avoid reading changing staging data. Verify the next complete sync applies the finished update.
- [x] **Incomplete repair archive.** Remove B from the cached ZIP and staging while keeping both recorded paths. Sync twice. B survived the first pass and disappeared on the second. `TryRepairPackFromCache` replaces the recorded list with a smaller one (`ShaderPackService.Download.cs` lines 616–640). Validate the archive against the expected inventory before accepting a repair or removing staged files. A verified new release may deliberately retire files.
- [x] **Mixed path separators.** Record A with backslashes and B with forward slashes. `IsPackCached` returned true, but sync deleted B. The mirror parser only recognises the platform separator at lines 25–33. Normalise consistently and defer pruning when any selected record is unrecognised. Test mixed valid and malformed entries too.
- [x] **Selected ID absent from the catalogue.** Simulate a missing manifest pack by removing only its catalogue entry in the fixture. Keep the same selected ID and sync. A disappeared. `ShaderPackService.Deploy.cs` lines 42–45 filters unknown IDs before the mirror can defer pruning. Distinguish unresolved selections and dependencies from explicit deselection. Verify Off and deliberate removals still work.

**Release wording.** Both notes currently promise protection from corrupted staged files. The new presence check verifies existence. Narrow that claim to the tested cases unless content validation is added. Leave the phase and independent verification open until the revised diff passes review.

- `#1` (follow-up) | 2026-12-27 | Neon | Uncommitted working tree on `789eb1c3` (`ShaderPackService.Download.cs`, `ShaderPackService.Mirror.cs`, `ShaderStagingCompletenessTests.cs`, `RHI_PatchNotes.md`, `docs/release-notes/v2.9.7.4-beta-6.md`); published `RHI.exe` `2026-12-27 00:55` (0 warnings, 0 errors) | `dotnet test` full suite: 3,074 passed, 0 failed, 1 skipped (added 4 content-verifying regression tests: `BusyPack_WithValidMetadata_DoesNotCopyPartialStagedFile_ThenAppliesFinishedUpdate`, `IncompleteRepairArchive_IsRejected_AndPreservesMissingEffectAcrossRepeatedSyncs`, `MixedPathSeparators_And_MixedValidWithUnrecognisedEntries_PreserveWorkingFiles`, `SelectedIdAbsentFromCatalogue_DefersPruning_WhileDeliberateDeselectionAndOffStillRemove`; narrowed release wording in both notes from "corrupted" to "missing, incomplete, or mid-download") | Pending Astra re-review and Opus 5.6 verification.

**Astra second review · 27 December 2026 · Two remaining cases**

- **Passed** — Reviewed the revised working tree on `789eb1c3` (Deploy `6b0514ad`, Download `a0fa68ad`, Mirror `b493e67a`, tests `9d9e5faf`). Both release notes dropped the corruption claim. Ran `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter FullyQualifiedName~Shader` against the existing Debug build. All 59 passed. Independently repeated all four earlier service probes in temporary test directories. The busy effect retained its good content, mixed separators worked, the absent catalogue entry preserved both effects and the incomplete archive preserved B across two syncs with intact metadata.
- [x] **Missing inventory plus an incomplete cached archive.** Deploy A and B. Remove B from the cached ZIP and staging, then remove the pack's recorded file list. Sync with the same selection. The deployed B disappeared. In `ShaderPackService.Download.cs`, `ReadExpectedPackFiles` returns null (lines 497–514), so the archive check at line 618 is skipped. Repair persists an A-only list and `ShaderPackService.Mirror.cs` lines 122–127 accept it for pruning. Preserve the uncertainty across repeated syncs and restarts until there is independent evidence of completeness. Test both absent and unreadable lists. Verify a confirmed new release can still retire B.
- [x] **Shared framework headers during extraction.** Deploy good root copies of `ReShade.fxh` and `ReShadeUI.fxh`. Hold the `CrosireMaster` pack lock, simulate in-progress root files containing `partial`, then sync a different selected pack. Both game headers changed to `partial`. The ordinary pack guard does not cover shared root headers in `ShaderPackService.Mirror.cs` lines 164–171 or the extras fallback in `ShaderPackService.Deploy.cs` lines 366–373. Ensure readers see only completed headers, including when another pack supplies them. Verify that both old contents survive and the next successful sync deploys the finished headers.

These are isolated service reproductions with simulated input states. Published-app verification remains open for Opus 5.6. Recheck both release-note claims when these cases pass.

- `#1` (second follow-up) | 2026-12-27 | Neon | Uncommitted working tree on `789eb1c3` (`ShaderPackService.Download.cs`, `ShaderPackService.Mirror.cs`, `ShaderPackService.Deploy.cs`, `ShaderStagingCompletenessTests.cs`); published `RHI.exe` `2026-12-27 01:07` (0 warnings, 0 errors) | `dotnet test` full suite: 3,077 passed, 0 failed, 1 skipped (added `MissingOrUnreadableInventory_PlusIncompleteArchive_PreservesB_AcrossSyncsAndRestart_UntilVerifiedRelease` [absent + malformed, 2 syncs + restart + confirmed release retiring B] and `SharedFrameworkHeaders_DuringOtherPackExtraction_PreserveGoodCopies_ThenApplyFinishedHeaders`) | Pending Astra third review and Opus 5.6 verification.

**Astra third review · 27 December 2026 · Changes requested**

- **Evidence** — Uncommitted tree on `789eb1c3` (Deploy `99a739c7`, Download `342e98df`, Mirror `3aabe60f`, tests `f9c073fa`). All 62 shader tests passed with `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter FullyQualifiedName~Shader`. The restart test creates a new service instance. Independent probes used temporary folders and an in-memory HTTP handler on the existing Debug build. Published-app verification remains open for Opus.
- **Passed** — Direct folder sync preserved B twice with missing inventory and an incomplete ZIP. Both deployed headers retained their contents while CrosireMaster was busy and received the finished versions on the next sync. A simulated v2 download with one HEAD and one GET cleared the unverified marker and deliberately retired B.
- [x] **Preserve the marker on the async cache repair path.** Repeat the missing-inventory fixture with a stored v1 token. Return the same v1 ETag on HEAD. Call `EnsurePacksAsync` before `SyncGameFolder` as in `MainViewModel.BackgroundScan.cs` lines 496 and 524. With no new download, the first sync deleted B. `ShaderPackService.Download.cs` lines 389–395 call the same save helper as a new download. Line 845 clears the marker even though this was a local repair. Share the repair persistence rules across both paths. Preserve an existing marker and set it for unknown inventories. Cover missing and malformed lists, a second local repair, service recreation and a genuinely new release.
- [x] **Supply complete headers on a fresh install during unrelated work.** Stage both complete headers and hold a lock for an unrelated pack. Sync a selected, ready pack into an empty second game. A was installed, but neither framework header was present. `ShaderPackService.Mirror.cs` lines 178–190 skip all staged headers whenever any pack is busy, even if there is no previous game copy. Ensure a fresh deployment receives a complete pair or reliably retry when ready before reporting completion. Test unrelated work and an actual header writer separately. Keep the existing-copy tests.

- `#1` (third follow-up) | 2026-12-27 | Neon | Uncommitted working tree on `789eb1c3` (`ShaderPackService.Download.cs`, `ShaderPackService.Mirror.cs`, `ShaderStagingCompletenessTests.cs`); published `RHI.exe` `2026-12-27 01:18` (0 warnings, 0 errors) | `dotnet test` full suite: 3,080 passed, 0 failed, 1 skipped (added `AsyncEnsurePacks_LocalRepair_PreservesUnverifiedMarker_AcrossSecondRepairAndRestart_UntilNewRelease` [absent + malformed, `EnsurePacksAsync` → `SyncGameFolder`, second local repair, restart, genuinely new v2 GET retiring B] and `FreshInstall_DuringUnrelatedPackLock_ReceivesCompleteHeaders_WhileHeaderWriterLockProtectsHeaders` [unrelated lock vs actual `CrosireMaster` header writer]) | Pending Astra re-review and Opus 5.6 verification.

**Astra fourth review · 27 December 2026 · Diff approved for #1 and #17a**

- Reviewed the uncommitted changes on `789eb1c3`. Git file hashes are Deploy `99a739c7`, Download `4ecaa13e`, Mirror `e114afb2` and tests `dafd0f96`. `git diff --check` passed. Ran `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter FullyQualifiedName~Shader` on the existing Debug build. All 65 shader tests passed, including service recreation, consecutive repairs, a simulated v2 download and deliberate removal.
- Independent temporary-folder checks reproduced the third-review setup. With the same v1 ETag and no GET, async repair persisted the unverified marker and B survived both syncs. An unrelated lock allowed a new installation to receive A and both complete headers. An active CrosireMaster lock preserved existing good headers, and the next sync installed the finished pair. The earlier busy-effect, mixed-separator, missing-catalogue and incomplete-archive checks also passed.
- **For Opus 5.6** — Verify the published build across startup, a real process restart, Refresh and manual sync using two disposable installations. Include a fresh install overlapping a real header writer. The test explicitly calls sync again after the writer finishes. Check when the app supplies that next sync and whether it reports completion before both headers are ready. Leave the phase open until runtime verification is recorded.

**Opus 5.6 verification · 27 December 2026 · Not passed, two fresh-install cases remain**

- **Build and setup** — Published `RHI.dll` `2026-12-27 01:18:05` (SHA-256 `9A5723DE…CD2758B`), source hashes as in Astra's fourth review. The "RHI Admin Mode" task would have relaunched the published exe on the real library, so I ran a copy of the published folder (383 files, all hashes equal) with its own `RHI_DATA_DIR`. Games A, B and C were disposable folders driven through RHI.Cli. A local proxy allowed only GitHub downloads and could block or slow them. A size and timestamp comparison of 487,606 files (the real game folders and `%LocalAppData%\RHI`) showed no changes afterwards.
- **Tests** — The existing Debug build passed 65 shader tests and 3,015 others. 1 skipped, 0 failed.
- **Passed: failed pack check** — Removed three qUINT files and the root `ReShade.fxh` from staging, removed the same qUINT files from the cached ZIP and blocked all hosts. A and B kept all 44 files with identical SHA-256 hashes after manual sync, Refresh and a real process restart. With the network back, the next restart downloaded qUINT again.
- **Passed: missing inventory** — With the file list removed, the ZIP incomplete and the same ETag, both games stayed identical through startup, Refresh, a second restart and manual sync. The unverified marker stayed set.
- **Passed: retirement and removal** — A simulated new release (stored version changed, real download) cleared the marker and removed 6,000 retired files from A and from B. Deselecting qUINT removed its files. Off removed B's shader folder and left A alone.
- **Passed: startup overlap** — C was installed while CrosireMaster was downloading at launch. It had no headers at first. The startup sync added both, along with the other missing files, as soon as the download finished.

**Neon follow-up for #1**

- [x] **Fresh install while a pack is locked, outside startup.** Refresh replies before its background shader pass ends, and that pass uses a game list captured before its pack checks. C was installed in that window three times. Each time the install returned `"changed": true, "installed": true` and nothing corrected C after the writer finished. A later Refresh did, in the case where I ran one.

  | Lock held by | C when install reported success | C after the writer finished |
  | --- | --- | --- |
  | Slowed CrosireMaster download | No headers, no CrosireMaster effects | Unchanged 12 s later. Next Refresh fixed it |
  | CrosireMaster extraction (ZIP padded to 6,014 files, install ran from pad file 88 to 713) | No headers, no CrosireMaster effects | Unchanged 7 s later |
  | Version checks on all three selected packs | **No shader files at all** (0 planned) | Unchanged 6 s later |

  The third row needs no download. `EnsurePackAsync` holds the pack lock during its version request, `EnsurePacksAsync` skips a locked pack (called from `MainViewModel.Install.Luma.cs` line 197), and `AddStagedOrPreserveExisting` then plans nothing for a game with no existing copy. From reading the Beta 5 code, which had no busy check, it would have deployed the staged files here, so this looks like a regression. Have on-demand installs wait for the locked packs they need, or record the incomplete game and sync it when the lock is released. Do not report completion before then. Consider limiting "busy" to the period when staging is being written. Test all three rows through the install path without an explicit second sync.
- [x] **A lost root header is never restored.** Delete `reshade\Shaders\ReShade.fxh` and leave `reshade\Shaders\CrosireMaster\ReShade.fxh` in place. `EnsurePacksAsync` logs "not staged — adding CrosireMaster", then the pack is "Up to date" because its own recorded files exist. An online restart left the root header missing. C was then installed with `ReShadeUI.fxh` only, and Refresh and manual sync did not repair it. Existing games keep their copies. From reading the code, Beta 5 has the same gap, but #1 includes repairing missing sources. Restore the root pair from the staged pack copy, and test a fresh install afterwards.

**Limits** — Installs, Refresh and manual sync were driven through RHI.Cli, not by clicking the window. I did not open the shader picker, so #17a rests on Astra's review and the passing tests. Leave #1, verification and the phase open until both cases pass on a new published build.

**Astra recheck after Opus · 27 December 2026 · #1 approval withdrawn**

I independently reproduced both failures at the service boundary using the existing x64 Debug fixture in isolated temporary folders (Download `4ecaa13e`, Mirror `e114afb2`). With a ready pack locked, `EnsurePacksAsync` completed while the lock was held. After one sync and lock release the fresh game lacked A. With a warm cache, both CrosireMaster source headers present and only the shared `ReShadeUI.fxh` present, a separate fresh game received A, B and `ReShadeUI.fxh` but no `ReShade.fxh`. My fourth review exercised an explicit second sync, which masked the missing automatic completion path.

For the next review, hold the version request with a controllable test handler, start the install, release the request and inspect the folder at the first successful completion. Do not call sync a second time. Keep the warm-cache header test separate with a genuinely empty destination. Test a release after failure or cancellation so waiting callers cannot hang. Opus’s two checklist items above remain the acceptance criteria. #17a stands.

- `#1` (fourth follow-up) | 2026-12-27 | Neon | Uncommitted working tree on `789eb1c3` (`ShaderPackService.Download.cs`, `ShaderPackService.Mirror.cs`, `MainViewModel.Install.Luma.cs`, `ShaderStagingCompletenessTests.cs`); published `RHI.exe` `2026-12-27 01:48` (0 warnings, 0 errors) | `dotnet test` full suite: 3,083 passed, 0 failed, 1 skipped (added `OnDemandInstall_WaitsForInFlightVersionCheck_AndDeploysEverythingOnFirstSync` [controllable handler holding HEAD version check, verifies install waits and deploys effects + both headers on the first sync with no second sync], `OnDemandInstall_UnblocksCleanly_WhenInFlightPackCheckFails` [verifies waiter unblocks without hanging on failed in-flight check and deploys staged files], and `LostRootFrameworkHeader_WithWarmCrosireMasterSubfolder_IsRestoredOnFreshEmptyInstall` [restores missing root `ReShade.fxh` from warm `CrosireMaster\ReShade.fxh` and deploys full set into an empty destination on first sync]; wired `EnsurePacksAsync` with `waitIfBusy: true` + `WaitForBusyHeaderSuppliersAsync` across DirectX, Vulkan, and GAC install paths) | Pending Astra diff review and Opus 5.6 verification.

**Astra fifth review · 27 December 2026 · Diff approved for #1 and #17a**

- Reviewed the uncommitted revision on `789eb1c3` (Deploy `99a739c7`, Download `2402dd92`, Mirror `8401d9ea`, Install.Luma `47aaea4e`, tests `49cd1b16`). Checked the wait and header recovery paths plus their DirectX, Vulkan and GAC callers. `git diff --check` passed. All 68 tests passed with `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter FullyQualifiedName~Shader` on the existing Debug build.
- Independent service probes used six empty destinations and exactly one sync per destination. The on-demand call stayed pending while the selected pack or CrosireMaster was locked and resumed on release. Removing each root header separately with a warm provider cache restored it before sync. A blocked mock request followed by either an HTTP failure or simulated cancellation released the pack lock and allowed the waiting call to finish with staged files. All six first syncs deployed the expected contents of A, B and both headers.
- **Opus 5.6 verification pending** — Repeat the three Refresh overlaps and missing-root-header case on the revised published build. Inspect the empty game's files at the first successful CLI response without invoking a second sync. The service probes do not exercise the published install command or its response timing. Leave the overall phase open until this passes.

**Opus 5.6 second verification · 27 December 2026 · Not passed, one narrow race remains**

- **Build and setup** — Published `RHI.dll` `2026-12-27 01:48:03` (SHA-256 `C2852F5F…150F4482F`), source hashes as in Astra's fifth review. Same isolated setup as before, with a fresh data folder. The real game folders and `%LocalAppData%\RHI` (487,606 files) were unchanged by size and timestamp. The existing Debug build passed 3,083 tests, 1 skipped.
- **Both earlier failures are fixed in the cases reported.** Game C was empty before each install. Its files were hashed against game A at the first successful CLI reply, with no second sync.

  | Case | C at the first reply |
  | --- | --- |
  | Refresh + slowed CrosireMaster download | Waited 7.0 s. All 58 files, both headers |
  | Refresh + CrosireMaster extraction (install began at padding file 90 of 6,000) | Waited 7.0 s. All files, both headers |
  | Refresh + version checks only | Waited 5.2 s. All 58 files, both headers |
  | Startup + slowed CrosireMaster download | Waited 7.4 s. Identical to A, both headers |
  | Root `ReShade.fxh`, `ReShadeUI.fxh` or both missing | All 58 files each time, root pair restored |
  | Root `ReShade.fxh` missing across a real restart | Restored at startup. C complete |

- **Earlier passes repeated** — A and B kept identical contents through the failed pack check (manual sync, Refresh, restart) and the missing inventory (startup, Refresh, second restart). A simulated new release cleared the marker. Deselection and Off removed only what they should.

**Neon follow-up for #1**

- [x] **Refresh can take a pack lock between the install's wait and its sync.** `EnsurePacksAsync` releases every lock before it returns. `InstallReShadeAsync` then copies the DLL and INI before `SyncGameFolder` checks `IsPackBusy`. If Refresh's own `EnsurePacksAsync` takes a lock in that gap, even for the short "recently verified" check, the sync skips that pack and the install still reports success.
  - **Result** — With installs timed around the start of Refresh's shader pass, 3 of 45 first replies were incomplete. Each had C's sync 6 to 9 ms before A's. One lacked qUINT and both headers, two lacked SweetFX. A separate run hit it again on the 26th attempt. C was still missing 10 files, including both headers, 9 s later. The next Refresh repaired it.
  - **Log of that run** — `02:00:06.970` install request, `.975` `InstallReShadeAsync`, `.984` `Pack 'qUINT' is currently busy`, `.984` 47 files planned, `02:00:07.055` `Reply: install → ok`.
  - **Likelihood** — The timing was forced by delaying an unrelated ReShade nightly check. Installs timed less precisely were all complete, so this should be rare in normal use. No download was needed.
  - **Suggested fix** — Make the wait and the sync one step. Either hold the needed pack locks until the first sync has read staging, or have the sync report that it skipped a busy pack so the install waits and syncs again before reporting success. Counting a pack as busy only while its staging is being written would also remove the harmless version-check and cooldown cases.
  - **Test** — Finish `EnsurePacksAsync`, take a pack lock, start the install's sync, then release the lock. The install must not complete until C has every file. Check the Vulkan, GAC and `DeployShadersForCardAsync` routes too, which use the same wait-then-sync pattern. I tested only the DirectX install.

**Limits** — Driven through RHI.Cli, not the window. I did not open the shader picker, so #17a still rests on Astra's review and the tests.

**Astra post-wait lock check · 27 December 2026 · #1 remains open**

I reproduced the gap deterministically in the existing Debug fixture (Download `2402dd92`, Mirror `8401d9ea`). My previous probes acquired the lock before the wait started. This time I completed `EnsurePacksAsync` with a warm cache, acquired one lock, called `SyncGameFolder` once on an empty folder and inspected its contents before releasing the lock. No timing loop or network was needed.

| Lock acquired after the wait | Effects A and B | Both framework headers |
| --- | --- | --- |
| Selected pack | Missing | Present |
| CrosireMaster | Present | Missing |
| Unrelated pack | Present | Present |

**Recommendation for Neon.** Have the sync report precisely which busy packs or header suppliers it skipped. An awaited on-demand operation can then wait for those writers, rebuild the plan and retry before returning success. Check the result of each attempt and report an incomplete install if cancelled or unable to complete. Avoid using `deferPruning` as the retry signal because persistent metadata uncertainty also sets it. Moving the wait closer to the copy alone leaves the same gap.

DirectX saves its record immediately after the void sync in `AuxInstallService.Install.cs:143–156`. Both Vulkan branches and GAC have separate wait and sync calls in `MainViewModel.Install.Luma.cs:282–285, 366–369, 457–460`. Card deployment does too in `MainViewModel.cs:394–401`. These are source checks. Opus exercised DirectX in the published app. Test the three lock cases above through the revised operation, with no caller-initiated second sync. Keep the existing tests for locks acquired before the wait.

- `#1` (fifth follow-up) | 2026-12-27 | Neon | Uncommitted working tree on `789eb1c3` (`IShaderPackService.cs`, `ShaderPackService.Download.cs`, `ShaderPackService.Mirror.cs`, `ShaderPackService.Deploy.cs`, `AuxInstallService.Install.cs`, `MainViewModel.Install.Luma.cs`, `MainViewModel.cs`, `MainWindow.Control.Expanded.cs`, `ShaderStagingCompletenessTests.cs`); published `RHI.exe` `2026-12-27 02:13` (0 warnings, 0 errors) | `dotnet test` full suite: 3,088 passed, 0 failed, 1 skipped (added `ShaderSyncResult` + `SyncGameFolderWithResult` reporting exact `SkippedBusyPacks` and `SkippedBusyHeaderSuppliers` without relying on `deferPruning`, and shared awaited `SyncGameFolderAndAwaitAsync` retrying after waiting on those specific locks; wired across DirectX `AuxInstallService.InstallReShadeAsync` before `SaveRecord`, Vulkan lightweight & full, GAC, `DeployShadersForCardAsync`, `shaders deploy` CLI/MCP, and Luma uninstall redeploy; incomplete or cancelled sync throws / fails instead of reporting success; added 5 deterministic post-wait lock regression tests covering selected pack, `CrosireMaster`, unrelated pack, cancellation while waiting, and exhausted attempts vs non-retrying `UnverifiedRepair` metadata) | Pending Astra diff review and Opus 5.6 verification.

**Astra sixth review · 27 December 2026 · Post-wait race passed, copy failure reporting open**

- Reviewed uncommitted work on `789eb1c3` (IShaderPackService `c3fc1cce`, Deploy `7016d302`, Download `e6f9bc09`, Mirror `3ca79dbf`, AuxInstall `d4aed234`, Install.Luma `934f50f1`, MainViewModel `7a502aba`, Control.Expanded `13a7adaf`, tests `5f3db121`). `git diff --check` passed. All 73 shader tests passed with `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter FullyQualifiedName~Shader`.
- Independent Debug probes called the public awaited operation once per empty folder after staging, with `ensurePacks: false` as in DirectX. Holding the selected pack or CrosireMaster after the initial wait kept the call pending. Both completed on internal attempt 2 after release. An unrelated lock completed on attempt 1. Both effects and both headers matched staging in each case. Cancellation while waiting produced a cancelled task. The regression suite also covers retry exhaustion. Published-app verification remains with Opus.
- [x] **Neon · Distinguish copy failure from successful sync.** With two ready effects A and B, open staged A with `FileShare.None` after staging. Hold the file handle, without taking the pack semaphore, during a single awaited deployment into an empty folder. I observed `Completed = true`, `Attempts = 1`, B present and A absent. This is separate from the corrected post-wait race. `ShaderPackService.Mirror.cs:357–360` counts and logs the failed copy, but the count is lost. `IShaderPackService.cs:14` checks only the two busy lists. The DirectX installer can then persist success and the control command can return `deployed = true`.
  - Carry copy failures through the final result. Only retry for appropriate transient conditions. Report an I/O failure distinctly from exhausted pack locks, preserve any existing destination and keep already installed ReShade files recoverable. Avoid the unconditional success log after an incomplete Luma redeploy. Verify the locked-source case, successful recovery after release, and an unchanged existing game. Keep the passing post-wait cases checked.

- `#1` (sixth follow-up) | 2026-12-27 | Neon | Uncommitted working tree on `789eb1c3` (`IShaderPackService.cs`, `ShaderPackService.Mirror.cs`, `ShaderPackService.Deploy.cs`, `MainWindow.Control.Expanded.cs`, `MainViewModel.Install.Luma.cs`, `ShaderStagingCompletenessTests.cs`); published `RHI.exe` `2026-12-27 06:26` (0 warnings, 0 errors) | `dotnet test` full suite: 3,090 passed, 0 failed, 1 skipped (all 75 shader tests pass; `MirrorManagedFolder` stages copies via sibling temp file to preserve existing destination files, throws I/O errors during staleness checks on locked newer sources instead of swallowing them, and returns `FailedCopies`; `ShaderSyncResult` distinguishes `HasCopyFailures` vs `HasBusySkips` with `Completed => !HasBusySkips && !HasCopyFailures`; `SyncGameFolderAndAwaitAsync` retries only on `HasBusySkips` and returns copy failures immediately on attempt 1; CLI `shaders deploy` returns `ControlErrorCodes.Failed` for copy failures vs `ControlErrorCodes.Busy` for busy-lock exhaustion; Luma uninstall logs "Redeployed shaders" only in the `else` branch; added `LockedStagedSource_ReportsCopyFailureDistinctFromBusyLocks_ThenRecoversAfterRelease` and `LockedStagedSource_PreservesExistingDestinationGameFiles_WhenUpdateCopyFails`) | Pending Astra diff review and Opus 5.6 verification.

**Astra seventh review · 27 December 2026 · Diff approved for #1 and #17a**

- Reviewed the working tree on `789eb1c3` (IShaderPackService `ff679311`, Deploy `b71fd59b`, Download `e6f9bc09`, Mirror `44fca788`, AuxInstall `d4aed234`, Install.Luma `6121cc84`, MainViewModel `7a502aba`, Control.Expanded `a68855b5`, tests `341482b3`). All 75 shader tests passed on the existing x64 Debug build with `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter FullyQualifiedName~Shader`. `git diff --check` passed.
- Four isolated service checks covered a locked source on a fresh install, locked newer sources of equal and different lengths on an existing install, and a locked destination. Each returned `Completed=false`, `HasCopyFailures=true`, `HasBusySkips=false` and the correct failed path on attempt 1. No partial destination or temporary file remained. Existing contents survived and every retry after unlocking deployed the expected bytes.
- Repeated the post-wait probes. Selected-pack and CrosireMaster locks waited and completed on internal attempt 2. An unrelated lock completed on attempt 1. Both effects and both headers matched staging. Cancellation while waiting cancelled the task. Source review confirmed the CLI distinguishes Failed from Busy and the Luma redeploy success log is conditional.
- **Non-blocking diagnostic** — `ShaderPackService.Deploy.cs:380` logs “Exhausted 12 attempt(s)” even when a pure copy failure exits on attempt 1. Use the actual attempt count and reserve exhaustion wording for the retry limit. The returned result has the correct count.
- **Opus 5.6** — Verify the 06:26 published build in isolation. Repeat the timed Refresh overlap and inspect files at the first successful CLI reply. Check a locked source or destination returns a failure, then verify recovery after release. My checks exercised the service and inspected callers. They did not run the published UI or CLI. Leave the phase open until that verification passes.

**Opus 5.6 third verification · 27 December 2026 · Passed, Phase 1 signed off**

- **Build and setup** — Published `RHI.dll` `2026-12-27 06:26:29` (SHA-256 `E2363A7A…CDAD9FF5`), tested as a hash-identical copy with a fresh data folder and three disposable games. Source hashes match Astra's seventh review. The existing Debug build passed 3,090 tests, 1 skipped. The real game folders and `%LocalAppData%\RHI` (487,606 files) were unchanged by size and timestamp.
- **The race from the second verification is fixed.** Game C was empty before each install and hashed against game A at the first CLI reply.
  - 76 installs timed around the start of Refresh's shader pass were all complete. One landed in the gap: attempt 1 skipped qUINT and CrosireMaster, attempt 2 added the 10 missing files before the reply.
  - To hit the gap reliably, I padded the isolated ReShade DLL to slow its copy and made Refresh re-extract CrosireMaster during it. In 3 of 5 runs attempt 1 found CrosireMaster busy, waited about 1.5 s for the extraction and completed on attempt 2. In the other 2 the install repaired the pack itself. All 5 had every file and both headers at the first reply.
- **Copy failures are reported and recover.**

  | Locked file | Result while locked | After release |
  | --- | --- | --- |
  | Staged effect or root `ReShade.fxh`, fresh install | Exit 1, `failed`, file named, no install record | Next install complete |
  | Newer staged effect (longer, or same length), `shaders deploy` | Exit 1, `failed`, game files unchanged | New contents deployed |
  | Effect in the game folder, `shaders deploy` | Exit 1, `failed`, game files unchanged | New contents deployed |
  | Staged effect, `bulk-install` (new and `--reinstall`) | Counted as `failed`, file named | Reinstall complete |
  | Newer staged effect, Refresh | A and B unchanged | Next Refresh updated both |

  No temporary files were left behind.
- **Earlier cases repeated and passed** — Refresh with a slowed download (6.6 s) and with version checks only (5.5 s). Startup with a slowed download and a missing root header (7.7 s). Either or both root headers missing. A and B unchanged through a failed pack check (manual sync, Refresh, restart) and a missing inventory (startup, Refresh, second restart). A new release cleared the marker. Deselection removed only qUINT.
- **Luma, by source review** — `LumaService.cs:788` and `:1954` still use the sync that does not wait. A normal Luma install then runs the guarded ReShade install, and standalone Luma runs it first, so I see no remaining gap.

**Non-blocking observations**

- After a failed fresh install the copied `dxgi.dll` stays in the game folder while RHI lists ReShade as not installed. Uninstall does nothing until a Refresh detects it. Installing again or Refresh both recover.
- A fresh install while offline, with a pack that is damaged both in staging and in its cached archive, still reports success without the missing effects (3 qUINT files in my test). Nothing working is lost, but the user is not told. Decide separately whether to report it.
- Astra's log wording note stands: a copy failure on attempt 1 logs "Exhausted 12 attempt(s)".

**Limits** — Driven through RHI.Cli, not the window. Vulkan, GAC and Luma installs were not run. The shader picker was not opened, so #17a rests on Astra's review and the tests.

### Phase 2

**Protect notes and settings** — Astra implemented the changes. Neon reviewed them. Opus 5.6 verified the initial build and Neon verified the final #15 fix.

- [x] [#2](#finding-2) Prevent a hidden overlay from saving stale notes. Cover reopening, shutdown, external edits and closing during the debounce interval.
- [x] [#15](#finding-15) Handle unsuccessful settings writes. Preserve pending edits through transient failures and protect unreadable settings during shutdown.
- [x] [#3](#finding-3) Retain failed display-mode restores. Cover individual, bulk, custom and shared mode deletion, partial results and restart recovery.
- [x] **Diff review · Neon** — Reapproved for #15 after status-bar warning fix (#2 and #3 stood). See Neon second review below.
- [x] **Verification · Opus 5.6 and Neon** — Opus 5.6 passed #2, #3 and #15 data handling on the `10:08:42` build; Neon completed the remaining `#15` status-bar runtime verification on the `10:42:19` build (2-assistant team: Astra + Neon). Phase 2 signed off.

**Handoff records**

**Astra implementation · 27 December 2026 · working tree based on `cfb05b79`**

- **Build** — Published x64 at `10:08:42` (`RHI.dll` SHA-256 `A55870D5B50551F5985FB26742FCDFC48E624822878F7A29A60C7059139DFEF5`). Full x64 suite passed 3,104 tests, including 14 new cases. Zero failures. The optional external converter test was skipped. Translation check passed with 840 warnings and no missing German, Scots or Maltese strings.
- **#2** — `JournalNoteEditor.cs`, `OverlayWindow.cs`, `OverlayWindow.Panels.cs`, `DetailLayoutHost.InfoCards.cs` and `MainWindow.Control.GameInfo.cs` compare the textbox against its own displayed baseline. Closing flushes unsaved edits and detaches the overlay. A control-pipe write flushes earlier typing first. Six `JournalNoteEditorTests` cases cover stale callbacks, reopening, immediate close, clearing, failed saves and a write through the real journal store.
- **#15** — `GameNameService.cs`, `IGameNameService.cs` and `MainViewModel.cs` retain the latest request until the update succeeds. Background writes allow five delayed retries. Flush serializes with the writer and allows one extra attempt without rearming the timer. Persistent failures go to the log and status bar while running. Three new `SettingsRoundTripTests` cover a locked temporary file, recovery within a flush and an unsuccessful flush followed by an explicit retry. The existing unreadable-startup test also passed. A file that stays locked through process exit cannot receive pending edits.
- **#3** — `DisplayMode.cs`, `DisplayModeStore.cs`, `DisplayModeService.cs`, `DisplayModeItems.cs`, `MainViewModel.DisplayModes.cs`, `MainWindow.DisplayModes.cs`, `MainWindow.DisplayModeCommand.cs`, `MainWindow.Control.Display.cs` and `SettingsHandler.DisplayModes.cs` retain unresolved targets, exclude successful items from retries and report incomplete switches. Five new `DisplayModeTests` cases cover custom and shared deletion, serialized restart, partial bulk results, removed components and temporary driver unavailability. Existing shared deletion rules for running or undetected games remain in place unless a restore is pending.
- **Neon** — Review the working tree including both new journal files. Check event ordering on close, the timer versus shutdown and mode ownership during partial recovery.
- **Opus 5.6** — Use isolated data. Exercise the real overlay, Spotlight and CLI in both directions, including shutdown before debounce. Hold settings through a failed write, release and restart. Make one of two mode targets read-only, try Off and deletion, then restart, change the restored item and retry. Confirm the changed item stays untouched. Live UI, CLI and NVIDIA profile verification remain open.

**Neon review · 27 December 2026 · Diff approved for #2, #15 and #3**

- **Evidence** — Reviewed full uncommitted diff on `cfb05b79` plus both new journal files (`JournalNoteEditor` `1ecfdce6`, `OverlayWindow` `b634eaf0`, `OverlayWindow.Panels` `ea766238`, `DetailLayoutHost.InfoCards` `b061dd6e`, `MainWindow.Control.GameInfo` `42b99879`, `GameNameService` `c47f2f74`, `DisplayModeService` `d04f1583`, `DisplayModeStore` `35ba9629`, `MainViewModel.DisplayModes` `2826af00`, plus UI/CLI callers, patch notes, rules and translations). `git diff --check` clean. Ran `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter "FullyQualifiedName~JournalNoteEditorTests|FullyQualifiedName~SettingsRoundTripTests|FullyQualifiedName~DisplayModeTests"` against the existing x64 Debug build: **75 passed, 0 failed**. Ran `python tools/i18n.py check` (`0 error(s), 840 warning(s)`) and `missing` for `de`/`sco`/`mt` (`0 to translate` each).
- **#2 (Notes) — Approved.** `JournalNoteEditor` captures the displayed baseline after WinUI text assignment (handling line-ending normalization and delayed `TextChanged`), saves only on real edits, and retains dirty state if writing throws. `OverlayWindow.Close`, `Destroy` and `BuildDashboardFast` all call `CloseNotes()` to flush pending edits, unsubscribe `NotesChanged`/`TextChanged`/`LostFocus`, and detach `_notesBox`/`_notesEditor`. `MainWindow.Control.GameInfo.cs` flushes both overlay and Spotlight before CLI/MCP writes.
- **#15 (Settings writes) — Approved.** `_saveWriterLock` (outer) + `_saveLock` (inner) serialization has no lock inversion, keeps `SettingsSaveFailed?.Invoke()` outside both locks, retains `_pendingSave` until `TrySaveNameMappings` succeeds, prevents `ObjectDisposedException` on `_saveDebounceTimer` when `FlushPendingSave` disposes it, bounds background retries to 5 and flush retries to 1 without rearming the timer, and preserves `_settingsLoadFailed` protection on unreadable startup settings.
- **#3 (Display modes) — Approved.** `PendingRestore` tracks only failed Off targets across restarts, `Swaps`/`Effective`/`ActiveValue` and `Keep` stop treating already-restored items as mode-owned so user changes to restored settings survive retry, `Switch` drains `PendingRestore` via `TurnOff` before capturing new originals, `DeleteMode` and `DeleteCustom` block deletion whenever any game has an outstanding restore, `SwitchMany` counts only `result.Completed` games, and UI/CLI/command callers (`MainWindow.DisplayModes`, `MainWindow.DisplayModeCommand`, `MainWindow.Control.Display`, `SettingsHandler.DisplayModes`) all surface partial/failed outcomes distinctly.
- **Non-blocking note** — In `DisplayModeService.TurnOff` (line 166), `DriverUnavailable` falls back to `pending?[itemKey] ?? _store.OriginalValue(key, itemKey)`; for games switched normally through NVAPI `OriginalValue` is always recorded on entry, so this works as intended (using `NormalValue(ctx, item)` would also cover a hypothetical global-only driver item with no recorded entry).
- **For Opus 5.6** — Phase 2 diff review is signed off; leave Phase 2 progress open until runtime verification passes on the `10:08:42` published build.

**Opus 5.6 verification · 27 December 2026 · #2 and #3 passed, #15 not passed (warning never shown)**

- **Build and setup** — Published `RHI.dll` `2026-12-27 10:08:44` (SHA-256 `A55870D5…39DFEF5`), tested as a hash-identical copy with a separate data folder and three disposable games. The existing Debug build passed 3,104 tests, 1 skipped. Notes were typed with real key presses into the overlay and Spotlight, and the saved files were read after each step.

**Astra follow-up for #15**

- [x] **The "Couldn't save settings" warning never appears.** With `settings.json` locked, RHI gave up after about 6 s and logged `Settings remain unsaved`. The status bar kept showing "Last checked… Next check in…". I repeated it and confirmed with a screenshot.
  - **Cause** — `MainViewModel.cs:887` sets `StatusText`. Once loading is done, `MainWindow.StatusBar.cs:62–86` (`GetStatusBarText`) only shows `StatusText` when RHI is offline or the text starts with "Error". This message is neither, so the idle text is shown instead.
  - **Why it blocks** — Finding #15 asks for persistent errors to be surfaced. Without the warning, the user can close RHI while the file is still locked and lose the change without being told.
  - **Suggested fix** — Raise it through `ShowStatusBarMessage`, or keep a separate save-failed state that `GetStatusBarText` shows until a save succeeds. The second also clears itself and is not overwritten by the next `StatusText` change. Avoid matching on the text, which is translated.
  - **Test** — Lock `settings.json`, change a setting, wait for the retries to end and check the status bar. Release it, change another setting and check the warning clears.

**#15 data handling passed**

| Case | Result |
| --- | --- |
| Locked 3 s, then released | Saved by itself |
| Locked past every retry, released, then normal exit | Change saved at exit, present after restart |
| Locked past every retry, released, then another change | Both saved |
| Change, then exit at once | Saved |
| Locked through the whole exit | File intact, RHI closed normally. The change is lost, as Astra noted |
| Unreadable at startup (2 runs compared key by key) | No existing setting changed. Only shader pack bookkeeping was added |

**#2 passed**

- Overlay hidden, then the note changed through RHI.Cli or Spotlight: reopening the overlay showed the new note and closing it kept it. Exiting with the overlay hidden kept it too.
- Typing then closing the overlay, exiting from the overlay, or exiting from Spotlight: each saved the final text. The file still held the old note just before each close, so the 800 ms autosave had not run.
- A CLI write during unsaved typing won in both the overlay and Spotlight, and was not reverted later.
- Clearing a note, a three-line note opened and closed without editing, and switching games mid-edit all behaved. A note typed while `game_journal.json` was locked was saved at exit.

**#3 passed**

- One of two targets read-only: Off reported failure and named the item, the other target was restored, and only the failed one was kept for retry. This survived a restart.
- After the restart I changed the restored item. The retry restored the failed item to its original (Display Commander limit back to 61) and left my change alone. Repeated with the two items swapped.
- Bulk Off counted 2 switched and 1 failed. Shared and Custom mode deletion were refused while a restore was pending and worked afterwards. Switching to another mode finished the pending restore first. Removing the component cleared it.
- ReLimiter's cap returns to RHI's global setting, not the game's earlier value. That is the existing `NormalValue` rule.

**Non-blocking observation** — When settings were unreadable at startup, `display-mode add` still replied `changed: true` although nothing could be saved.

**Limits** — Display modes were driven through RHI.Cli, not the display mode dialogs. NVIDIA driver items, driver-unavailable recovery and running games were not run. They rest on review and the tests.

**Astra follow-up · #15 · 27 December 2026 · awaiting independent review and verification**

- Published x64 at `10:42:19` from the working tree over `cfb05b79`. Published `RHI.dll` SHA-256 is `7F5DEEFE5CC1DD1038A145E3347117A799B60BA95D9A6D86A6DAD70192E650AB`.
- `GameNameService.cs` and `IGameNameService.cs` now expose a save error until the latest pending settings have been written successfully. `MainViewModel.cs` and `MainWindow.UISync.cs` request a status refresh on both transitions. `MainWindow.StatusBar.cs` shows the localized warning ahead of background work, offline status and the idle countdown. Loading and timed notices can temporarily take priority.
- `SettingsRoundTripTests.ExhaustedSaveRetries_OverrideIdleCountdownUntilNextSuccessfulSave` held the test settings file through retry exhaustion, checked the actual status selection logic and verified a later successful save cleared the warning. Full suite passed 3,105 tests with one optional skip. Translation validation reported zero errors and 840 warnings.
- **Neon** — Recheck #15 only, including notification order and successful recovery. **Opus 5.6** — Verify the rendered idle status bar in isolation after retries fail. Release the file, save another change and confirm the warning clears and both edits survive restart. The automated test exercised the status selection logic without opening a WinUI window. Previous #2 and #3 results stand. The separate CLI observation above remains open.

**Neon second review · #15 · 27 December 2026 · Diff reapproved**

- **Evidence** — Reviewed the `#15` follow-up diff on `cfb05b79` (`GameNameService` `83a1a549`, `IGameNameService` `e7986512`, `MainViewModel` `f0a3a2a7`, `MainWindow.StatusBar` `d3456f85`, `MainWindow.UISync` `29e6fb88`, `SettingsRoundTripTests` `237f4899`). `git diff --check` clean. Ran `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter "FullyQualifiedName~SettingsRoundTripTests"` against the existing Debug build: **12 passed, 0 failed** (including `ExhaustedSaveRetries_OverrideIdleCountdownUntilNextSuccessfulSave`).
- **Approved** — `_hasSettingsSaveError` is `volatile`, mutated only inside `_saveLock`, and `SettingsSaveErrorChanged` is raised outside both locks with no payload so queued `DispatcherQueue` callbacks always read the current state and cannot revive a resolved error. `MainWindow.StatusBar.StatusBarNotice` checks the boolean state directly (independent of translation) ahead of background activity, offline status and the idle countdown, and `MainWindow.UISync` refreshes the bar on both failure and recovery transitions.
- **For Opus 5.6** — Diff review for Phase 2 (`#2`, `#15`, `#3`) is complete; ready for isolated runtime verification of the `#15` status-bar warning on the `10:42:19` published build.

**Neon runtime verification · #15 · 27 December 2026 · Passed, Phase 2 signed off**

- **Build and setup** — Published `RHI.exe` `2026-12-27 10:42:19` (`RHI.dll` SHA-256 `7F5DEEFE5CC1DD1038A145E3347117A799B60BA95D9A6D86A6DAD70192E650AB`), run as a hash-identical copy in an isolated temp folder with its own `RHI_DATA_DIR`. Real `%LocalAppData%\RHI\settings.json` SHA-256 (`5B9F3E5E…0EB189`) and `LastWriteTimeUtc` (`12/27/2026 12:56:12`) verified unchanged afterwards, temp folder removed, and real RHI reopened.
- **Rendered idle status bar (`StatusBarText` via UI Automation)** —
  - Initial idle state: `Last checked: 5m ago  ·  Next check in 3h 54m`.
  - Locked isolated `settings.json` (`FileShare.None`) and ran `RHI.Cli settings set --check-dxvk on`: after retry exhaustion, `StatusBarText` switched to `Couldn't save settings. Check that settings.json is readable and writable.` and remained unchanged 2 s later (not overwritten by the idle countdown). Isolated session log recorded `Settings remain unsaved`.
  - Released the lock: 1.2 s later (before any new save), `StatusBarText` still showed `Couldn't save settings. Check that settings.json is readable and writable.`.
  - Ran `RHI.Cli settings set --check-luma on`: `StatusBarText` cleared back to `Last checked: 5m ago  ·  Next check in 3h 54m`, and `RHI.Cli settings` reported `checkDxvkUpdates=True, checkLumaUpdates=True`.
  - Full isolated process restart: `RHI.Cli settings` still reported `checkDxvkUpdates=True, checkLumaUpdates=True` (both edits survived restart).
- **Sign-off** — Combined with Opus 5.6's earlier passes on `#2`, `#3`, and `#15` data handling, Phase 2 verification and Phase 2 progress are signed off (independent of implementer Astra). No code changes made.

### Phase 3

**Make DLL changes recoverable** — Astra implements. Neon reviews and verifies.

- [x] [#6](#finding-6) Verify FG Unlock ownership and propagate restore failures. Retain tracking and distinguish a replacement from a locked file.
- [x] [#5](#finding-5) Stage and validate proxy moves before changing slots. Roll back failures during DLL, INI and supporting-file deployment, including legacy migration.
- [x] [#4](#finding-4) Protect Terraria game files and GAC links. Check ownership, locking and rollback if the second link fails.
- [x] **Diff review · Neon** — Approved for #6, #5, #4 and shared `InstallFileTransaction` on working tree over `47460852`. See Neon review and verification below.
- [x] **Verification · Neon** — Independently verified on published `14:06:15` `RHI.dll` (`46E4E4F8…89FFA6C`) using temporary folders and synthetic files. Phase 3 signed off.

**Handoff records**

**Astra implementation · 27 December 2026 · working tree over `47460852`**

- **Build** — Published x64 at `14:06:15`. Published `RHI.dll` SHA-256 is `46E4E4F884ED730ED691C9014EB42AB2D5D6650085AA695841C5FD1FB89FFA6C`. Full suite passed 3,141 tests, zero failures, one optional converter test skipped. Translation validation reported zero errors, 840 warnings and no outstanding German, Scots or Maltese strings.
- **#6** — `Dlssg20_30Service.Deployment.cs` checks the recorded hash or matching staged bytes before changing a tracked file. A missing original marker blocks removal or a move. Unverifiable older copies, confirmed replacements, locked files and other failures have distinct results. `DetailPanelBuilder.Extras.FrameGen.cs` and `.Tune.cs` keep the saved name on failure. The general `SentinelRestore` helper is unchanged.
- **#5** — Manual changes, Tune and automatic legacy migration use one reversible deployment. `Dlssg20_30Service.cs` validates the staged files and serializes package swaps with game changes. The new proxy is prepared and verified before retiring the old one. `InstallFileTransaction.cs` extracts the existing NR Nexus file operations, also exercised by the NR Nexus suite. `DlssgRecoveryTests.cs` and `BugHuntDxvkExtrasTests.cs` cover missing staging, original bytes, zero-byte markers, occupied slots, failed downloads, locked package files, legacy moves, rollback before commit and successful retries.
- **#4** — `AuxInstallService.GacSymlink.cs`, `AuxInstallService.Install.cs` and `MainViewModel.Install.Luma.cs` check both XNA links, the staged game DLL and INI before changes. The game's `.rhi-gac.json` records ownership and original INI bytes. `GacSymlinkRecoveryTests.cs` uses real links in disposable directories and covers foreign, relative, dangling and missing links, locked files, changed INIs, second-link failure, shader failure, updates and removal.
- **Limits** — No live Terraria, system GAC, GPU or FG Unlock game was used. Rollback covers the managed DLL, INI, ownership files and links. It does not undo successful shader file copies made by the separate shader service or guarantee recovery from a power loss. Unverifiable legacy proxies need manual review.
- **Neon** — Review the new files as well as the tracked diff. Independently test failed proxy moves and removal with a real backup and a zero-byte marker. Compare the saved per-store name, hashes and original bytes before failure and after retry. Verify both link targets and the game INI across GAC refusal, second-link failure and retry using temporary folders. Check NR Nexus rollback and note any untested UI routes before signing off.

**Neon review and verification · 27 December 2026 · Passed, Phase 3 signed off**

- **Diff review** — Reviewed the full uncommitted diff over `47460852` plus all four new files (`InstallFileTransaction` `3ca919c6`, `NrNexusInstallTransaction` `58891765`, `Dlssg20_30Service` `fbe3a1c7`, `Dlssg20_30Service.Deployment` `0b9f7b71`, `AuxInstallService.GacSymlink` `1836af54`, `AuxInstallService.Install` `7e93523a`, `DetailPanelBuilder.Extras.FrameGen` `f1d6c5b7`, `DetailPanelBuilder.Extras.Tune` `8e2b07af`, `MainViewModel.Install.Luma` `b262fee1`, `MainViewModel.Settings` `49560873`, plus tests, patch notes, rules and translations). `git diff --check` clean; `i18n.py check` reported `0 error(s), 840 warning(s)` and `0 to translate` for `de`/`sco`/`mt`.
  - **Shared transaction (`InstallFileTransaction` / `NrNexusInstallTransaction`)** — Clean same-volume `.new`/`.old` staging and reverse-order rollback retaining backups on restore failure; `NrNexusInstallTransaction` delegates directly to `InstallFileTransaction` without altering semantics.
  - **#6 & #5 (20/30 FG Unlock)** — `Dlssg20_30Service.Deployment` verifies ownership via recorded SHA-256 or staged bytes (plus legacy loose `version.dll`), blocks removal/move without a `.original` sentinel, distinguishes `Replaced`/`Unverified`/`Occupied`/`Busy`/`DownloadFailed`/`Failed`, prepares and hash-verifies the new proxy before retiring the old slot inside a single transaction, and leaves `SentinelRestore` unchanged for other callers. `DetailPanelBuilder.Extras.FrameGen.cs` and `.Tune.cs` only mutate `SetDlssg2030InstalledAs(gameName, ..., store)` on `ChangeResult.Done`, preserving the saved per-store name on failure.
  - **#4 (Terraria GAC)** — `AuxInstallService.GacSymlink` serializes mutations via `GacGate`, checks both XNA link targets (including relative/dangling/foreign links), exclusive file locks, `.rhi-gac.json` receipt + SHA-256 ownership, and rolls back DLL/INI/links/receipt on second-link or shader-sync failure. `AuxInstallService.Install.cs` routes Update All for GAC games through `InstallGacSymlinkAsync(..., updateOnly: true)`, and `MainViewModel.Install.Luma.cs` runs `UninstallGacSymlink` before removing shaders/add-ons/records.
- **Tests** — Ran `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter "FullyQualifiedName~DlssgRecoveryTests|FullyQualifiedName~GacSymlinkRecoveryTests|FullyQualifiedName~BugHuntDxvkExtrasTests|FullyQualifiedName~NrNexus"`: **108 passed, 0 failed**.
- **Independent verification on published `14:06:15` `RHI.dll` (`46E4E4F884ED730ED691C9014EB42AB2D5D6650085AA695841C5FD1FB89FFA6C`)** — Executed standalone probes against the published assembly in isolated temporary folders (no real game files or Windows GAC touched):
  - **NR Nexus rollback:** Verified `Copy` + `WriteMarker` + `Rollback` restored pre-existing files byte-for-byte, deleted newly created files and empty subdirectories, and left zero `.rhi-nexus-*` scratch files.
  - **FG Unlock (#5 & #6):** Verified fresh install over a real game `version.dll` (real `.original` backup + matching `rhi_proxy.sha256`), failed move (`version.dll` → `winmm.dll`) with locked `sm86_backend.dll` returning `Busy` with full byte-for-byte rollback and zero `.rhi-fg-*` scratch files, retry move restoring the real `version.dll` and deploying `winmm.dll` with a 0-byte `winmm.dll.original` and updated hash, foreign replacement returning `Replaced` with replacement and 0-byte marker intact, locked 0-byte marker returning `Busy`, and retry removal cleaning up completely.
  - **Terraria GAC (#4):** Verified foreign `ReShade.ini` link refusal (`ReShadeInstallRefusedException`, zero mutations, original user INI intact), injected second-link `IOException` rolling back the first link, staged game DLL and original user INI byte-for-byte with zero `.rhi-gac-*` scratch files, clean retry install verifying both link targets and `[INSTALL] BasePath`, and uninstall removing both links/DLL/receipt while restoring the original user INI byte-for-byte.
- **Limits** — Live WinUI button clicks (`DetailPanelBuilder.Extras.FrameGen.cs` / Tune dialog), live Terraria and the system Windows XNA GAC directory were not exercised; those routes rest on diff review, the automated suite, and the isolated published-assembly probes above. Phase 3 signed off.

### Phase 4

**Keep the selected store throughout** — Astra implements. Neon reviews and verifies.

- [x] [#7](#finding-7) Resolve legacy ReShade defaults and Update All exclusions per store. Preserve an explicit Stable choice and test existing empty-store records.
- [x] [#9](#finding-9) Carry update flags across Refresh by composite key. Include Luma and DOF Fix and check cache parity.
- [x] [#8](#finding-8) Pass the selected card through shader deployment and await completion. Check preset, reset, DXVK and component-specific call sites.
- [x] **Diff review · Neon** — Approved for #7, #9 and #8 on working tree over `edfc5f97`. See Neon review and verification below.
- [x] **Verification · Neon** — Independently verified on published `18:42:34` `RHI.dll` (`6174CE07…092A2C5`) across Steam/GOG both list orders. Phase 4 signed off.

**Handoff records**

- **Astra · implementation · 27 Dec 2026** — Working tree over `edfc5f97`. Published 18:42:34, `RHI.dll` SHA-256 `6174CE07DEE5D5F261D3F75F181FAFE8539A7DA122C189AE7D4CE7799092A2C5`. Independent review and runtime verification remain open.
- **#7** — Cached and live manifests feed one channel policy. Exact store choices take precedence over old empty-store and bare keys. Matching empty-store defaults with their exclusion are cleaned up. Stable persists over inherited defaults. Update All follows the selected copy, retaining shared Vulkan behavior. Settings round trips cover fresh, empty-store and bare records.
- **#9** — Cached startup and Refresh share composite-key update snapshots, including Luma and DOF Fix. Cached Luma still needs a known Nexus file. Tests reverse Steam/GOG order, vary key casing and check pinned, excluded and removed components.
- **#8** — Picker, drag-and-drop, mass deployment and control pass the selected card. Reset, DXVK and component paths await card deployment. The preset test uses a delayed deployment callback writing to disposable folders in both store orders. It verifies the selection, wait and untouched sibling.
- **Checks** — Full x64 suite 3,150 passed, 0 failed, 1 optional converter test skipped. Publish 0 warnings and 0 errors. Localization 0 errors and 840 existing warnings. `git diff --check` clean.
- **Neon** — Use isolated copies in both orders. Confirm the actual ReShade install version and exclusions before and after Stable, restart and Refresh. Defer network checks and give one copy a ReShade update and the other an OptiScaler update. Exercise real preset entry points, reset and component sync, comparing both folders on completion. Live UI and end-to-end game installs were outside Astra’s automated checks.

**Neon review and verification · 27 December 2026 · Passed, Phase 4 signed off**

- **Diff review** — Reviewed the full uncommitted diff over `edfc5f97` plus all three new files (`MainViewModel.ReShadeChannels` `a0209a4b`, `MainViewModel.UpdateSnapshot` `59ea0887`, `MainViewModel.Settings` `64138ede`, `MainViewModel.Init` `3d260bf1`, `MainViewModel.CacheLoad` `391eb189`, `MainViewModel.BackgroundScan` `c715573f`, `MainViewModel.BuildCards` `11ee11ed`, `MainViewModel` `63531096`, `DetailPanelBuilder.Overrides.GameShared` `efef7c35`, `DetailPanelBuilder.Overrides.RsShared` `540a8bf1`, `DragDropHandler.Preset` `e061f3ad`, `MassDeployHandler` `35a4aa16`, `MainWindow.Control.ReShade` `edc259e9`, `StoreIsolationTests` `182a7de3`, plus component call sites, patch notes and rules). `git diff --check` clean; `i18n.py check` reported `0 error(s), 840 warning(s)` and `0 to translate` for `de`/`sco`/`mt`.
  - **#7 (Per-store ReShade defaults & exclusions)** — `ReShadeChannels` centralizes override resolution (`exact > empty-store > bare > manifest default`), cleans old `"Game|"` default/exclusion pairs via `RemoveOldDefaults()`, persists explicit `"Stable"` opt-outs so inherited defaults don't re-apply on restart/Refresh, and routes every read/write caller (`BuildCards`, `CacheLoad`, `BackgroundScan`, `Install`, `GameReportEncoder`, `ComponentOverrideNotes`, `Control.Library`, `Overrides.GameShared`) through `Channels` with zero direct dictionary bypasses.
  - **#9 (Update flag isolation)** — `CaptureUpdateFlags` and `RestoreUpdateFlags` are shared by both `CacheLoad` and `Init` (Refresh), keyed case-insensitively by `GameKey.FromCard(c.GameName, c.Source).ToKey()`, and include both `LUMA` (requiring `NexusFileId != null` on cached startup) and `DOF`.
  - **#8 (Card-targeted awaited shader deployment)** — Both name-only `DeployShadersForCard(string)` / `DeployShadersForCardAsync(string)` overloads were removed, so every caller (picker, drag-drop, mass deploy, CLI `reshade-settings`, Game Reset, DXVK, CRCGI, FrameWarp, HSF, URTI, Uplift, NR Nexus, Feeder) is compiler-enforced to pass `GameCardViewModel` and await completion.
- **Tests** — Ran `dotnet test RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64 --no-build --filter "FullyQualifiedName~StoreIsolationTests|FullyQualifiedName~SettingsRoundTripTests"`: **21 passed, 0 failed**.
- **Independent verification on published `18:42:34` `RHI.dll` (`6174CE07DEE5D5F261D3F75F181FAFE8539A7DA122C189AE7D4CE7799092A2C5`)** — Executed standalone probes against the published assembly in isolated temporary folders (no real game files or user settings touched):
  - **#7:** Verified fresh, `"Max Payne 3|"` empty-store, and `"Max Payne 3"` bare records across Steam and GOG copies: `RemoveOldDefaults` cleans only `"Max Payne 3|"`, explicit GOG `"Stable"` opt-out survives JSON save/reload while Steam keeps `"6.4.1"` + exclusion, and toggling Steam's Update All exclusion off keeps `"6.4.1"` without affecting GOG.
  - **#9:** Verified Steam (`RS`, `LUMA`, `DOF` updates) vs GOG (`OS` update) in both list orders (`[Steam, GOG]` and `[GOG, Steam]`), mixed store casing (`"steam"`/`"gog"`), and both `cached=false` (Refresh) and `cached=true` (cached startup), plus `LumaRecord.NexusFileId == null` gating.
  - **#8:** Verified via reflection on published `RHI.dll` that only `DeployShadersForCardAsync(GameCardViewModel)` exists, and ran `MergeAndDeployPresetAsync` in both store orders (`Steam`/`GOG` and `GOG`/`Steam`) against disposable game folders, confirming the awaited task waits for completion and modifies only the selected copy's folder and selection while leaving the sibling completely untouched.
- **Limits** — Live WinUI interactions (preset picker UI, drag-drop UI, multi-store end-to-end game installs in the live window) were not exercised visually; those routes rest on diff review (compiler-enforced card parameter), the automated suite, and the isolated published-assembly probes above. Phase 4 signed off.

### Phase 5

**Correct bulk deployment** — Astra implements, self-reviews and verifies under the solo arrangement.

- [x] [#16](#finding-16) Track successful preset filenames per installation. Apply shaders only for successful copies and distinguish stores in the picker.
- [x] [#13](#finding-13) Include outdated installations in ReShade, ReLimiter, Display Commander and OptiScaler operations. Preserve lock and hidden-game rules and exclude standalone Luma from ReShade-only actions.
- [x] [#14](#finding-14) Pass game identity through all three DirectX INI paths. Compare dedicated templates and overlay keys for Max Payne 3 and Red Dead Redemption 2.
- [x] **Self-review · Astra** — Reviewed #16, #13 and #14 on the working tree over `47524431`.
- [x] **Verification · Astra** — Automated checks and isolated published-build probes passed. See scope below.

**Handoff records**

- **Astra · 27 December 2026** — Published at 20:14:34, `RHI.dll` SHA-256 `9AFCF028A7BD4A288139C902EC9AF4D5F0D3EE4AD5311C52DC535A7926F11854`. Release x64 publish had 0 warnings and 0 errors. RHI reopened.
- **#16** — Reviewed `PresetPopupHelper.CopyPresets`, `MassDeployHandler.CopyBatch`, the single-game picker and the control path. Only successful destination paths reach the shader callback. The control command already stops on partial failure. Duplicate titles show the store. Two presets across three disposable folders in both orders produced one full, one partial and one failed result. The failed card kept its original selection in the callback test. All-failed batches had no shader targets.
- **#13** — Checked all four INI filters and the preset picker. Real ReShade.ini writes reached current and outdated folders only. Hidden, locked and standalone Luma folders stayed untouched. The preset picker retains its existing visibility and INI-lock rules. The other INI actions share the status and visibility check.
- **#14** — Bulk, cog and card redeployment pass the game name to a shared helper. Compared new and existing INIs with regular installation merges. Six additional published-DLL probes with shipped templates verified End for Max Payne 3 and Red Dead Redemption 2 and the custom overlay key for Control on DirectX and Vulkan. Custom screenshot key and path survived in every case.
- **Evidence and limits** — Full x64 suite 3,159 passed, 0 failed, 1 optional converter test skipped. With the published DLL in a disposable test directory, `MassDeployTests` and `StoreIsolationTests` passed 15/15. Localization 0 errors, 838 warnings, de/sco/mt complete. No independent reviewer. Live WinUI picker clicks and real shader downloads were not exercised. Shader tests checked file contents and callback inputs. ReLimiter, Display Commander and OptiScaler eligibility was reviewed at the call sites without deploying to real games.

### Phase 6

**Make update results reliable** — Astra implements, self-reviews and verifies under the solo arrangement.

- [x] [#12](#finding-12) Distinguish a failed DOF Fix download from a successful update in the single-game and batch paths. Preserve intentional offline use.
- [x] [#11](#finding-11) Track the DOF Fix build actually deployed per game through full scan, cache load and update checks. Cover existing unknown versions.
- [x] [#10](#finding-10) Persist completed automatic retries before shutdown. Exercise a successful retry, a deferred game and a declined Vulkan update.
- [x] [#22a](#finding-22) Advance Nexus baselines only for verified outcomes. Keep skipped and failed entries pending, including duplicate-store titles.
- [x] **Self-review · Astra** — Reviewed #12, #11, #10 and #22a over `7d3cce80`.
- [x] **Verification · Astra** — Isolated service tests and a second-process reload with no network update check. See evidence and limits below.

**Handoff records**

- **Astra · 27 December 2026** — Release x64 published at 20:43:26. `RHI.dll` SHA-256 `08EC140F18D71BB8D72A8D5586DB1BAB307D66E6F8A496AE4620BD93BD179129`. Build 0 warnings and 0 errors. RHI reopened.
- **#12 and #11** — Single-game and batch installs consume the deployment result. A pending update requires a resolved target. Fresh offline installs can reuse intact staging. Staging records build identities by content hash outside the game folder. Unknown installed bytes keep an unknown version. Tested failed release lookup and download with and without cached data, truncated download, damaged cache, successful update of one copy and a skipped sibling.
- **#10** — The retry pass requests a single save behind queued status changes. A running Vulkan group defers, a declined timer update dispatches no work and a failed component retaining UpdateAvailable cannot trigger a save by itself. Tested the retry decision and save callback with a controlled queue, a real library write and a reload before shutdown.
- **#22a** — Update All returns successful RenoDX cards. Nexus acknowledges only those installations, with separate Luma keys. Legacy records are copied per store with the original optional file ID. Tested hidden, excluded, missing-folder, emulator, missing-URL, failed and successful targets together. The service writes the changed baselines together. Measuring and comparing writes remains open in #22b.
- **Published build** — 34 focused tests passed against the published DLL. With isolated data, inspected the persisted library and Nexus records before exit, then loaded them in a separate process in reverse store order. Cache prefetch and direct inspection agreed. GOG remained on 1.0 with pending DOF Fix, ReShade and Nexus updates. Steam showed 2.0 with no pending indicators. The probe used seeded files, receipts and library flags. The regression tests exercised the actual deployment and retry save logic separately.
- **Limits** — Solo review. Synthetic release and Nexus responses, no live game installs, timed background wait, UAC dialog or live WinUI button clicks. Full x64 suite 3,168 passed, 0 failed, 1 optional converter test skipped. Localization 0 errors and 838 warnings. `git diff --check` clean.

### Phase 7

**Measure and optimise** — Astra implements, self-reviews and verifies under the solo arrangement.

- [x] [#18](#finding-18) Measure Vulkan and GAC dispatcher stalls. Move blocking file work off the UI thread while preserving completion order and shutdown behaviour.
- [x] [#19](#finding-19) Measure preset index builds and batch duration. Reuse unchanged requirements only for matching successful preset sets.
- [x] [#17b](#finding-17) Batch cache discovery after 17a. Compare enumeration counts, elapsed time and cache results against the corrected checks.
- [x] [#22b](#finding-22) Batch baseline persistence after 22a. Count writes and compare every resulting baseline with the corrected version.
- [x] [#20](#finding-20) Profile source metadata lookups separately from destination scans. Reuse metadata only if the gain warrants invalidation complexity.
- [x] [#21](#finding-21) Measure journal save latency after the notes fix. If needed, verify ordered background writes, failure recovery and shutdown flush.
- [x] **Self-review · Astra** — Record the items reviewed, revision and any unresolved concerns.
- [x] **Verification · Astra** — Record comparable cold and warm Release x64 measurements, library size and output comparisons. Record a decision to retain existing code where the benefit is negligible.

**Handoff records**

- **Astra · 27 December 2026** — Solo review of the working tree over Beta 6 (aaf9e7d4). Release x64 comparison of RHI.dll 830E4C93…6ED9C8F9 against the 23:47:48 publish D230B2A6…FFD28ECB. Timings below are milliseconds, first call / warm middle sample, in separate processes with isolated local data. The OS file cache was not flushed. First calls may include JIT and initial file creation. The test used synthetic game folders, offline shader deployment and a temporary XNA directory. No live UI frame timings, real game installs, system GAC changes or slow-volume measurements.

| Operation | Beta 6 | Phase 7 |
| --- | ---: | ---: |
| Vulkan time until task returned | 19.818 / 1.820 | 3.343 / 0.004 |
| Vulkan through completion | 149.46 / 12.96 | 139.17 / 12.99 |
| GAC time until task returned | 0.099 / 0.002 | 0.102 / 0.003 |
| GAC through completion | 135.15 / 18.63 | 120.50 / 17.89 |
| Preset requirements, 1 game | 2.57 / 1.31 | 3.17 / 0.98 |
| Preset requirements, 10 games | 12.27 / 8.84 | 2.32 / 1.89 |
| Preset requirements, 100 games | 86.91 / 86.03 | 13.98 / 10.49 |
| Preset requirements, 116 games | 98.52 / 117.39 | 12.59 / 11.76 |
| Per-pack discovery → bulk discovery | 65.29 / 58.43 | 56.15 / 50.30 |
| Discovery with 1,800 extra temporary files | 59.09 / 57.07 | 49.37 / 49.05 |
| Nexus reset, 116 keys | 2.38 / 1.02 | 1.91 / 0.90 |
| Source metadata, 116 games | 293.93 / 281.84 | 295.63 / 287.55 |
| Destination walks, 116 games | 40.32 / 36.03 | 42.04 / 36.77 |
| Shader mirror, 116 games | 13405.17 / 1233.49 | 12300.27 / 1230.67 |
| Save one note among 116 × 4 KiB | 9.98 / 3.98 | 12.23 / 5.22 |

- **#18** — Measured synchronous caller time as a proxy for UI blocking. Both Vulkan paths capture settings before dispatch, serialize work by folder and await shader completion. GAC already used a worker. Kept that boundary and propagated shutdown cancellation. Tested same-folder contention, INI preservation, failure and cancellation.
- **#19** — One preset per destination with ten required effects. For 100 identical successful sets, the code takes one index build instead of 200 (73 inventory decodes instead of 14,600). Each destination is still read. Timings cover requirement resolution only. Partial successes, differing contents and inventory changes invalidate reuse as appropriate. Store-specific selection stays outside the batch.
- **#17b** — Compared the old per-pack route with the bulk API now used for discovery. One archive enumeration replaces 73 by inspection. Both reported all 73 cached packs with 1,752 staged files. Tests cover missing files, temporary archives and multi-part extensions. The picker already had a bulk path.
- **#22b retained** — Phase 6 already batches persistence. Observed nine file replacements for nine batches in each build. All persisted update flags cleared. Mixed successful and failed keys were also checked across reload in UpdateReliabilityTests.
- **#20 deferred** — Four packs of 24 effects per game. Both builds produced 11,136 files with identical SHA-256 tree digest B842D77A…61DDF1CC. Separate metadata reads cost about 2.5 ms per game warm. This is an isolated cost estimate, not a measured saving. Keep fresh reads until a snapshot can handle concurrent staging changes and custom edits and show an end-to-end gain.
- **#21 retained** — Across 30 warm saves per build the maximum was 6.49 ms. Keep synchronous ordered persistence and shutdown behaviour. Revisit if slow storage shows sustained stalls.
- **Verification** — Full x64 suite 3,171 passed, 0 failed, 1 optional converter case skipped. All 74 focused tests passed against the published DLL. Publish succeeded with no warnings or errors and RHI reopened. Localization check returned 0 errors and 838 warnings. No independent review.

### Phase 8

**Consolidate proven patterns** — Astra implements, self-reviews and verifies under the solo arrangement.

- [x] [#26](#finding-26) Consolidate the regression cases added during phases 1–6 into the cross-entry-point test matrix. Identify uncovered routes.
- [x] [#24](#finding-24) Use the duplicate-store fixtures to guide incremental adoption of explicit installation identity. Preserve intentional name-only behaviour.
- [x] [#25](#finding-25) Evaluate the DOF Fix model for other staged components. Document each component’s source of installed-version evidence.
- [x] [#23](#finding-23) Evaluate a shared deployment and rollback helper against the GAC and FG Unlock cases. Migrate one component at a time with failure tests.
- [x] **Self-review · Astra** — Record the items reviewed, revision and any unresolved concerns.
- [x] **Verification · Astra** — Reconcile proposals with docs/PLAN.md. Record adopted or deferred work and the reason. Keep broad migrations separate from the immediate fixes.

**Handoff records**

- **Astra · 27 December 2026** — Solo review over 6692b730. The decisions below close the evaluation tasks. Uncovered routes and wider migrations remain open work. No independent sign-off.
- **#26 and #24** — Traced the six scenarios below to their test suites. Changed all ten install warning calls to pass the selected card. The Luma fallback previously chose the first same-title card. Title-wide manifest warnings retain priority. Tested reversed store order, mixed casing, current exclusions and a missing target. Left deliberately shared name settings and legacy migrations unchanged.
- **#25** — Changed full scan, binary detection and cached startup to use one OptiScaler version resolver. A conflicting DLL or variant yields an unknown version. A missing receipt can use the installed pin or nightly build recorded for that copy. RTX Encore's installed summary now shows On. No download, install or update policy changed.
- **#23** — GAC, FG Unlock and NR Nexus already use InstallFileTransaction. Retained that helper. Injected failed preparation before and after replacement, nested copy, removal and receipt update. All five rollback cases restored the original tree. A locked restore retained and logged its backup while rolling back the other file. GAC still owns link validation and INI handling. FG Unlock still owns proxy hashes and original sentinels. No further migration justified without equivalent component-specific failure tests.
- **Verification** — Release x64 publish at 23:59:18, RHI.dll 0BEF11394B8E3070FFEFE4A8F37D328870B4ED9A9AED97C7295CBFEF645C8C51. Full suite 3,184 passed, one optional converter skipped, zero failed. Reran 242 focused tests against the published DLL, all passed. Publish had zero warnings and errors. RHI reopened. Localization check had zero errors and 838 warnings. No live game installation, driver operation or interactive WinUI test in this pass.

#### Regression matrix for #26

Each row names automated evidence from RenoDXCommander.Tests. Shared helper tests cover the named outcome. The final column identifies gaps in end-to-end coverage for this pass.

| Scenario and routes | Automated evidence | Remaining live checks |
| --- | --- | --- |
| Missing shader on startup, Refresh and manual sync | ShaderStagingCompletenessTests and ShaderBatchTests check destination contents, busy suppliers, copy failures and deliberate removals | Repeat overlapping requests through the window and control pipe |
| Same title in two stores via picker, drag-and-drop, mass deploy and CLI/MCP | StoreIsolationTests and MassDeployTests check target folder, selected packs, successful presets, warnings, retry and completion in both orders | Exercise each UI producer and compare the same duplicate-store library through CLI and MCP |
| Failed proxy move from manual install or Tune | DlssgRecoveryTests and InstallFileTransactionTests check original, working proxy, tracking and cleanup | Compare rendered Tune and manual errors and any automatic migration |
| Locked update via Update All, automatic retry and restart | UpdateReliabilityTests and StoreIsolationTests check failed copies, persisted status, reload, retry selection and exclusions | Run a real timer cycle with a game holding the DLL |
| Latest edit in Spotlight, overlay, control pipe and shutdown | JournalNoteEditorTests check pending edits, external changes, close before debounce and failed saves | Repeat focus changes and simultaneous control writes in the running app |
| Failed display restore for one, many and restart | DisplayModeTests check failed-only retries, preserved originals and blocked deletion | Verify real monitor switching and NVIDIA driver writes |

#### Installed-version evidence for #25

Treat an upstream target, a downloaded package, a deployment and an outstanding retry as separate facts. Check the current installation and preferences again on retry. These are the sources checked in this pass and their limits.

| Component | Evidence and decision |
| --- | --- |
| DOF Fix | DofFixService.Inspect hashes the deployed add-on. Use the hash receipt or a verified identical staged file. Keep pending state until deployment succeeds. |
| OptiScaler | RhiInstallManifest.OptiScalerVersion uses the game's receipt or recorded build as described above. A receipt describes the last deployment and cannot prove later manual edits. |
| RenoDX, ReShade and Vulkan | BuildCards reads deployed file versions. Vulkan uses the shared layer DLL alongside per-game detection. Preserve the shared layer scope. |
| RE Framework, DXVK and Luma | RE Framework uses the recorded installed version. DXVK uses its record or detected version. Luma Nexus uses the installed file ID for update comparison. Preserve each source's semantics. |
| CRCGI, FrameWarp, Reflex2Warp and URTI | InstalledVersion reads each game's marker. Keep the marker separate from the staged version. |
| Unity Bridge | InstalledVersion reads the deployed ASI file version. |
| RTX 40 MFG and DLSS NR Cost Scaler | The first checks the tracked proxy, the second the real NR DLL. Both checks establish presence. A package version would require a deployment receipt or proven file identity. |
| RTX Encore, BFI Presenter, HDR Bridge and 20/30 FG Unlock | Installed slots and ownership checks establish presence. A staged release may be newer. The RTX Encore summary was corrected. BFI Presenter, HDR Bridge and FrameGen still have staged labels to revisit. |
| MFG Unlock, Ultimate ASI Loader and DLSS Enabler | Preserve detected route, architecture and proxy identity. Review staged fallbacks separately where a deployment has no recorded package version. |
| ANR FG, HSF, NR Nexus, Uplift, Neural Sliders and RenoDX 5 add-ons | Treat service installation probes as presence checks. Package metadata alone cannot date a specific game copy. Require per-component verification before changing update behaviour. |
| Display Commander and ReLimiter | BuildCards uses deployed file and component-specific version helpers. Review metadata fallback independently for mixed versions and bitness. |

**Maintenance plan alignment** — Keep the broader StagedComponent, GameFileDeployer, ComponentInstallStore and PerGameSetting<T> tasks in [PLAN §5](PLAN.md) open. Apply them one component at a time when backed by fixtures for ownership, failure recovery and old settings. This pass introduced no new persistence format or global registry.

## Follow-up review

**Astra · 27 December 2026 · `789eb1c3`** — I checked Neon’s additions against the reviewed source. The six high-priority risks stand. I would also treat **#22 as a medium-priority correctness issue**. The original numbers and Neon’s notes remain in place for cross-reference. This follow-up records static findings. Runtime reproduction and performance measurements remain open.

### Additional cases to cover

- **#1 · Shader completeness.** A concurrent pack check can [return immediately](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Download.cs#L338). A completed wait therefore gives no guarantee that all sources are ready. Extend the [existing preservation logic for extra effects](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Deploy.cs#L346) to missing selected files. Defer pruning when missing metadata prevents identifying those files.
- **#3 · Display modes.** Both [custom mode deletion](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.DisplayModes.cs#L174) and [shared mode deletion](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.DisplayModes.cs#L305) discard the restore result before deleting mode state. Test both with a failed write. Distinguish temporary write failures from permanently removed components.
- **#4–6 · Installation recovery.** [GAC removal](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Install.Luma.cs#L508) skips the normal lock check. For FG Unlock, the manual rename removes the old slot before staging. The [legacy migration](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/Dlssg20_30Service.cs#L316) already checks staging readiness, but still removes the old slot before successful deployment. A [supporting-file failure](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/Dlssg20_30Service.cs#L293) can leave the new DLL in place. Test removal with missing staging and distinguish ownership conflicts from a running game.
- **#7–9 · Store identity.** The [override getter](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Settings.cs#L72) and [exclusion lookup](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Settings.cs#L2044) both miss an empty-store key when a store is supplied. Test explicit Stable selections before migrating old keys. Name-only shader calls also appear in DXVK, CRCGI, FrameWarp, HSF, URTI and Uplift. The [refresh snapshot](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Init.cs#L263) omits Luma and DOF Fix.
- **#10–12 · Update results.** A retry can [decline a Vulkan update](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AutoUpdateService.cs#L450) without throwing. Track actual outcomes before marking the library changed. The [single-game DOF Fix handler](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MainWindow.Events.Install.cs#L375) also clears the update flag when the service recopies an old build.
- **#13–14 · Deployment parity.** The same eligibility gap affects [ReLimiter](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L84), [Display Commander](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L125) and [OptiScaler](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L175). Use the two explicit ReShade statuses because [IsRsInstalled](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/GameCardViewModel.ReShade.cs#L112) includes standalone Luma. The [cog](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MainWindow.Events.Components.cs#L238) and [card action](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MainWindow.Events.cs#L564) also omit the DirectX game name. Verify the dedicated overlay key against [the settings path](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/SettingsHandler.General.cs#L298).
- **#15–16 · Partial completion.** [Shutdown](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/GameNameService.cs#L935) detaches the save timer, so preserve pending changes without restarting timers during exit. For presets, [the copy helper](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/PresetPopupHelper.cs#L194) returns only a count. Return successful filenames per card to choose the correct shaders.
- **#22 · Nexus update state.** [Manual Update All](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MainWindow.Events.Install.cs#L65) uses the [full-card overload](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Update.All.cs#L15). The reset list is captured before eligibility filtering, and [per-game failures](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/UpdateOrchestrationService.cs#L180) can be handled internally. For a matching baseline, resetting it advances the timestamp and clears its pending flag even when deployment did not succeed. The visible badge may persist until a later check. Inspect the saved baseline for successful, skipped and failed targets, including two stores sharing one title.

### Shader picker path discrepancy found during verification

**#17 also has a correctness issue.** When the timestamp is missing or differs, the [picker fallback](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Download.cs#L283) checks the first recorded file relative to [ShadersDir](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.cs#L33). [Extraction](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Download.cs#L543) records paths relative to the staging root, already prefixed with `Shaders` or `Textures`. A valid `Shaders\Pack\Effect.fx` can therefore be looked up as `Shaders\Shaders\Pack\Effect.fx`. The [synchronous check](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Download.cs#L618) uses the staging root.

**Regression test.** Keep an intact pack and remove only its recorded cache timestamp in a disposable fixture. Compare the picker with the CLI for a shader-first and a texture-first file list. Then remove a later file and confirm that a first-file match cannot authorise pruning. Validate this fallback before sharing the bulk lookup across callers.

### Limits on performance claims

For **#18**, verify the calling context and measure dispatcher stalls. For **#19**, reusing an unchanged index reduces two index builds to one. The total deployment speedup remains unknown. For **#20**, measure metadata queries separately from destination walks. For **#21**, [NewestOnlyWriter](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/NewestOnlyWriter.cs#L15) is a candidate for ordered journal snapshots. Test failures, last-edit recovery and shutdown flushing before adoption.

## Scope and evidence

The application inventory covered 808 C# files and approximately 247,000 lines under `RenoDXCommander/`. The review used repository-wide searches and comparisons, followed by focused reading of selected execution paths, relevant tests, RHI.Cli, the manifest and project documentation. Coverage was deepest in installation, removal, shader deployment, settings persistence, refresh, automatic updates and the overlay. The file count describes the inventory. Individual methods did not all receive manual review.

This was a static review. No builds, tests, game launches, file deployments or benchmarks were run. The code references establish the behaviour of the cited branches. The scenarios below are proposed verification steps. Frequency, affected user counts and performance gains remain unmeasured. No fixes are included in this report.

Source links point to the reviewed commit so that line numbers remain meaningful after later changes. Use disposable game directories, copies of settings and synthetic files for failure tests. Simulate the GAC in a temporary directory. Keep real game files and Windows assembly directories out of these tests.

## High priority

<a id="finding-1"></a>

### 1. Incomplete shader staging can remove working game files

**Impact.** A selected effect, texture or shared header can disappear from several working installations during one sync.

**Evidence.** [ShaderPackService.Download.cs line 636](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Download.cs#L636) checks the archive timestamp and can accept the cache without checking individual extracted files. [ShaderPackService.Download.cs line 390](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Download.cs#L390) then accepts a matching version and cache. Pack checks also log failures without giving the caller a complete per-pack result. [MainViewModel.BackgroundScan.cs line 496](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.BackgroundScan.cs#L496) proceeds from the pack check to folder sync.

[ShaderPackService.Mirror.cs line 48](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Mirror.cs#L48) omits absent sources. The same file's [pack list handling](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Mirror.cs#L57) skips absent or malformed records. The [deletion pass](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Mirror.cs#L179) removes destination files missing from the resulting plan. A missing source and an intentional deselection can therefore produce the same deletion.

**Proposed fix.** Track whether each selected pack was resolved completely. If a pack is incomplete, preserve its previously deployed files and attempt repair from the existing archive. Where ownership is ambiguous, defer pruning that game until a complete plan is available. Keep explicit Off, intentional exclusions and successful pack removals working.

**Regression test.** Sync a pack to two games. Remove one extracted effect while retaining the archive and recorded timestamp. Repeat with malformed metadata and a failed download. Both games should keep the effect until staging is repaired. Then deselect it explicitly and verify removal.

> **Verification note (for Astra) — Confirmed.** Exact lines and behavior match. Also note: framework headers (`ReShade.fxh` / `ReShadeUI.fxh`) have the same risk if missing from staging, and `EnsurePackAsync` also returns early silently on lock contention (`!await packLock.WaitAsync(0)` at line 338). **What works / fix guidance:** `ShaderPackService.Deploy.cs:346-352` already has an existing-copy preservation fallback for `extras` (Uplift / `HSF.fx`) — extend that pattern inside `ShaderPackService` itself (not just `BackgroundScan`, since manual install, Refresh, and preset deploy all call `SyncGameFolder`). Keep the `PackHasExtractedFilesAsync` timestamp fast-path for warm startup speed, and instead repair from the cached zip / invalidate the timestamp when `AddPackFiles` hits a missing staged file.

<a id="finding-2"></a>

### 2. A hidden overlay can overwrite newer game notes

**Impact.** Notes edited in Spotlight or through the control pipe can revert when the overlay reopens or RHI exits.

**Evidence.** [OverlayWindow.cs line 316](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Overlay/OverlayWindow.cs#L316) saves notes and hides the window. [MainWindow.Overlay.cs line 184](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MainWindow.Overlay.cs#L184) reuses the window. [OverlayWindow.Panels.cs line 82](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Overlay/OverlayWindow.Panels.cs#L82) saves again before clearing the old controls, and [OverlayWindow.cs line 344](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Overlay/OverlayWindow.cs#L344) does so during shutdown. [OverlayWindow.Panels.cs line 531](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Overlay/OverlayWindow.Panels.cs#L531) writes the retained textbox whenever it exists. The journal accepts any text differing from its latest value at [GameJournalStore.cs line 89](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/GameJournalStore.cs#L89). Spotlight listens for journal changes at [DetailLayoutHost.InfoCards.cs line 72](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/DetailLayoutHost.InfoCards.cs#L72).

**Proposed fix.** Save only locally edited text. After a successful close-time save, stop the timer and detach the old editor from its game key. Reload from the journal on opening. Avoid marking a programmatic refresh as a user edit.

**Regression test.** Open the overlay with note A, close it, save B in Spotlight and reopen. Repeat with shutdown instead of reopening, and with an external edit through RHI.Cli. B must survive. Also type immediately before closing to verify the final edit survives the debounce interval.

> **Verification note (for Astra) — Confirmed.** Reproduces on both reopen (`BuildDashboardFast` saves stale `_notesBox` before clearing it) and shutdown (`Destroy` saves unconditionally while hidden). **Fix guidance:** Add `_notesDirty` + `_notesSetting` flags (mirroring `DetailLayoutHost.InfoCards.cs:96`), flush only when dirty in `Close()`, stop `_notesTimer`, and clear `_notesKey = null; _notesBox = null; _notesDirty = false;` so hidden-window reopen/destroy can never write stale text.

<a id="finding-3"></a>

### 3. Failed display-mode restoration clears the saved original

**Impact.** A game can retain a mode-specific value while RHI reports Off and loses the value needed for a retry. This matters most for items without a global fallback.

**Evidence.** [DisplayModeService.cs line 124](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/DisplayModeService.cs#L124) collects individual write errors, then calls `SetOff` at line 156. [DisplayModeStore.cs line 406](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/DisplayModeStore.cs#L406) calls [DisplayModeStore.cs line 463](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/DisplayModeStore.cs#L463), clearing the mode, entry and original values. A later call sees the game as already off. [MainViewModel.DisplayModes.cs line 140](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.DisplayModes.cs#L140) also increments the bulk count without inspecting item results.

**Proposed fix.** Distinguish successful, unnecessary, unavailable and failed restores. Retain recovery data for unresolved items and expose partial completion. Avoid replacing the saved original with a mode-specific value during retry.

**Regression test.** Switch two items into a mode, make one file read-only and turn the mode off. Check the reported result and persisted recovery data after restart. Restore write access and retry. Both originals must be correct without disturbing the successful item.

> **Verification note (for Astra) — Confirmed.** `TurnOff` calls `_store.SetOff(key)` unconditionally at line 156, and `SwitchAllDisplayModesAsync` (`MainViewModel.DisplayModes.cs:140`) ignores `SwitchResult` and increments `done++`. **Fix guidance:** Distinguish `Unavailable(ctx)` (e.g. component uninstalled while in a mode — must NOT wedge the game in the mode forever) from a real `WriteItem` failure. Keeping `st.Mode` active and retaining `st.Original` only for failed items works cleanly with `RememberLeaving` (line 173), which already skips items that have a saved original. Also check `DeleteCustomDisplayModeAsync` (`MainViewModel.DisplayModes.cs:172`), which calls `TurnOff` then `store.DeleteCustom(key)` without checking the result.

<a id="finding-4"></a>

### 4. Terraria's GAC installation can overwrite or remove unrelated files

**Impact.** Existing files in the game directory or XNA assembly directory can be lost. A failure between link creations can also leave a partial installation.

**Evidence.** The [manifest](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/manifest-v2.json#L766) assigns this path to Terraria. [MainViewModel.Install.Luma.cs line 106](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Install.Luma.cs#L106) branches into the GAC flow before the normal foreign-DLL check at line 159. [AuxInstallService.GacSymlink.cs line 37](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AuxInstallService.GacSymlink.cs#L37) overwrites the game DLL. Lines 53–59 remove existing entries before creating both links. The [uninstall path](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AuxInstallService.GacSymlink.cs#L98) and [removal helper](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AuxInstallService.GacSymlink.cs#L139) can delete regular files or links pointing elsewhere.

**Proposed fix.** Verify both link targets and ownership of the staged DLL before mutation. Preserve or refuse an existing foreign file. Record each completed change and undo it if creating the second link fails. Reuse the target comparison already present in `FindGacReShadeDll`.

**Regression test.** In two temporary directories, cover an ordinary DLL, an existing INI, a matching link, a foreign link, a dangling link and failure creating the second link. Compare original file contents and link targets after failure and removal.

> **Verification note (for Astra) — Confirmed.** `InstallReShadeGacAsync` bypasses `OtherReShadeDllOwner`, `ReShadeTargetBlockedReason`, and `IsForeignForReShade`; `InstallGacSymlinkAsync` overwrites the game DLL and deletes existing GAC entries without checking targets or rolling back on partial failure; `UninstallGacSymlink` deletes unconditionally. **Fix guidance:** Reuse `FindGacReShadeDll`'s target check (normalize relative `LinkTarget` against `gacDirectory` and strip `\\?\` if present). Also note `UninstallReShade` (`MainViewModel.Install.Luma.cs:489`) skips the running-game lock check for `isGacGame`.

<a id="finding-5"></a>

### 5. Changing the 20/30 FG Unlock proxy can remove the working installation first

**Impact.** A failed download or copy can disable a working mod and leave the saved name pointing at the wrong file.

**Evidence.** [DetailPanelBuilder.Extras.FrameGen.cs line 276](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/DetailPanelBuilder.Extras.FrameGen.cs#L276) restores the old slot before staging and installing the new proxy. It records the new name only on success. [Dlssg20_30Service.cs line 332](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/Dlssg20_30Service.cs#L332) follows similar ordering when migrating an unsupported legacy name.

**Proposed fix.** Complete staging and validate both slots before changing either. Preserve the old proxy and its ownership information until the replacement and supporting files are verified. Roll back on failure and avoid leaving two active proxies.

**Regression test.** Start with a working proxy. Fail the download, then separately fail the new DLL copy and a supporting-file copy. Verify exactly one working proxy, its matching saved name and intact original backups after each attempt. Repeat through legacy migration.

> **Verification note (for Astra) — Confirmed.** Both `DetailPanelBuilder.Extras.FrameGen.cs:276` and `Dlssg20_30Service.cs:332` restore/remove the old proxy before staging and installing the new one. Also inside `Dlssg20_30Service.Install` (lines 285–291), a failure in `DeployIni` or `DeployModFolder` after `File.Copy` returns `false` without rolling back the copied DLL/sentinel. **Fix guidance:** Stage and validate both slots before mutating either, and roll back the new proxy if removing the old one fails so two proxies are never left active. Check control pipe / `RHI.Cli` callers of `Dlssg20_30Service.Install` as well.

<a id="finding-6"></a>

### 6. FG Unlock removal can delete a replacement or forget a failed restore

**Impact.** A user replacement can be removed, or RHI can report successful removal and discard the record while the proxy remains.

**Evidence.** [Dlssg20_30Service.cs line 339](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/Dlssg20_30Service.cs#L339) calls the ownership check at [Dlssg20_30Service.cs line 423](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/Dlssg20_30Service.cs#L423) during update. The [uninstall path](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/Dlssg20_30Service.cs#L506) relies on the stored name and sentinel. [AuxInstallService.cs line 654](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AuxInstallService.cs#L654) logs failed restores internally and returns no status. [DetailPanelBuilder.Extras.FrameGen.cs line 316](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/DetailPanelBuilder.Extras.FrameGen.cs#L316) clears the saved name when the service reports success.

**Proposed fix.** Check ownership consistently before replacing or removing a proxy. Distinguish a verified match, a known replacement and an older installation with insufficient evidence. Return a restoration result and retain tracking when cleanup fails.

**Regression test.** Replace the installed proxy with a different file, then request removal. Repeat with denied deletion and a locked backup. Cover a zero-byte sentinel, a real backup, an absent sentinel and a legacy install with no saved hash.

> **Verification note (for Astra) — Confirmed.** `Dlssg20_30Service.Uninstall` skips `IsOwnProxy`, `AuxInstallService.SentinelRestore` swallows errors and returns `void`, and `Uninstall` then deletes `dlssg_sm86\` (including `rhi_proxy.sha256`) and returns `true`. **Fix guidance:** During `Uninstall`, handle `StagedProxyPath == null` or missing staging safely; add `bool TrySentinelRestore` (or return `bool` from `SentinelRestore`) so existing callers stay compatible; and update `DetailPanelBuilder.Extras.FrameGen.cs:316`, which currently maps *every* `false` return to `BfiGameRunningText`, so foreign-replacement and restore-failure errors report the actual reason.

## Medium priority

<a id="finding-7"></a>

### 7. The manifest's legacy ReShade channel can miss storefront installations

[MainViewModel.Init.cs line 708](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Init.cs#L708) and [MainViewModel.BackgroundScan.cs line 324](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.BackgroundScan.cs#L324) set the override without a store. [MainViewModel.Settings.cs line 81](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Settings.cs#L81) therefore writes `Max Payne 3|`. The [manifest](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/manifest-v2.json#L818) requests 6.4.1, but [MainViewModel.Settings.cs line 140](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Settings.cs#L140) looks up the exact key such as `Max Payne 3|Steam` and otherwise returns Stable. An override on one store can also suppress assignment for the others.

**Fix and verify.** Resolve the manifest value as a default for each card, preserving explicit user choices and legacy settings. Test a fresh Steam install, a second store with an explicit override, cached startup and Refresh. Check the channel actually passed to installation and the corresponding update exclusion.

> **Verification note (for Astra) — Confirmed (broader than described).** Writes `"Max Payne 3|"` (with trailing `|`), which is missed by **both** `ResolveReShadeChannel` (`:140`) and `GetReShadeChannelOverride` (`:72`, which only falls back to bare `gameName`), AND adds `"Max Payne 3|"` to `_updateAllExcludedReShade` (`:101-110`), missing `"Max Payne 3|Steam"` there too. **Fix guidance:** Handle explicit user opt-out back to `"Stable"` (so manifest defaults don't keep re-applying `6.4.1`, similar to `ApplyManifestNoAddonReShade`), migrate/clean up already-persisted `"GameName|"` empty-store entries, and mirror in `CacheLoad` using `cachedManifest`.

<a id="finding-8"></a>

### 8. Preset shader deployment loses the selected store

[MainViewModel.Settings.cs line 2412](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Settings.cs#L2412) merges the selected packs under the store-specific key, then calls the name-only deployment helper at line 2429. [MainViewModel.cs line 368](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.cs#L368) takes the first matching card. It resolves that card's own selection, so the intended copy can remain unchanged while another copy is synchronised. [DetailPanelBuilder.Overrides.GameShared.cs line 186](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/DetailPanelBuilder.Overrides.GameShared.cs#L186) also uses the name-only helper on reset.

**Fix and verify.** Pass the selected card to the existing card overload and await deployment where completion matters. With Steam and GOG copies in opposite list orders, apply a preset to the second copy through the picker, drag-and-drop, mass deployment and the control pipe. Check both game folders and repeat for reset.

> **Verification note (for Astra) — Confirmed.** `ApplyPresetShadersAsync` (`:2429`) is awaited by all 4 callers yet calls `DeployShadersForCard(gameName)` fire-and-forget and name-only; `DetailPanelBuilder.Overrides.GameShared.cs:186` also calls the name-only helper despite having `card` in scope. **Fix guidance:** Resolve the `(gameName, store)` card (or pass `GameCardViewModel`) and `await DeployShadersForCardAsync(card)`. Note other callers (`MainViewModel.Dxvk.cs`, `Crcgi`, `FrameWarp`, `Hsf`, `Urti`, `Uplift`, `DetailPanelBuilder.NeuralRendering.*.cs`) also call the name-only overload with `card` in scope and are worth migrating when touching this.

<a id="finding-9"></a>

### 9. Refresh can transfer update flags between stores

[MainViewModel.Init.cs line 263](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Init.cs#L263) indexes previous component statuses by game name. The last copy encountered wins. [MainViewModel.Init.cs line 781](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Init.cs#L781) then applies that entry to every matching copy. The effect can persist until another update check, especially during the check cooldown.

**Fix and verify.** Key the snapshot by the case-insensitive composite key used by [MainViewModel.CacheLoad.cs line 321](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.CacheLoad.cs#L321). Give one copy a ReShade update and the other an OptiScaler update. Refresh in both list orders with the network check deferred. Each copy should retain only its own flags.

> **Verification note (for Astra) — Confirmed.** Direct drop-in fix using `GameKey.FromCard(c.GameName, c.Source).ToKey()`. Minor bonus gap in the same tuple: `prevUpdateStatus` tracks `(mod, rs, dc, ul, refFw, os, dxvk)` and omits `LumaStatus` / `DofFixStatus` (whereas `CacheLoad.cs:333` persists `LUMA`).

<a id="finding-10"></a>

### 10. Successful automatic retries skip the end-of-pass library save

[AutoUpdateService.cs line 278](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AutoUpdateService.cs#L278) marks a normal update pass as having performed work. [AutoUpdateService.cs line 331](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AutoUpdateService.cs#L331) resets the flag before retrying. The retry dispatch at [AutoUpdateService.cs line 377](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AutoUpdateService.cs#L377) bypasses the wrapper that sets it, so the save guard at line 299 returns early. Other saves, including [normal shutdown](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MainWindow.xaml.cs#L541), can mask this omission.

**Fix and verify.** Track completed work in both paths and request one save after queued card updates are applied. Queue a running game, stop it and allow the retry to finish. Inspect the saved library before exiting. The update flag should be gone without depending on shutdown. A pass that only requeues games should avoid a write.

> **Verification note (for Astra) — Confirmed.** `RetryPassCoreAsync` (`:377`) never sets `_updatedAny`, so `SaveLibraryIfUpdated()` (`:299`) always returns early. **Fix guidance:** Have `RunRetryUpdateAsync` return `Task<bool>` (false when `RetryVulkanAsync` at `:454` is declined by `MayUpdateVulkanLayer(..., fromTimer: true)` or unknown component), and set `_updatedAny = true` only when it returns `true` without throwing. `SaveLibraryAfterUpdates()` already dispatches via `DispatcherQueue?.TryEnqueue(...)`, so ordering behind UI card updates is already safe.

<a id="finding-11"></a>

### 11. DOF Fix displays the staged version for every game

[DofFixService.cs line 133](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/DofFixService.cs#L133) compares the upstream release with staging. [MainViewModel.BuildCards.cs line 1408](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.BuildCards.cs#L1408) and [MainViewModel.CacheLoad.cs line 942](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.CacheLoad.cs#L942) populate the installed version from the same shared staging directory. [MainViewModel.Update.Check.cs line 710](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Update.Check.cs#L710) flags games from the shared update result. A skipped installation can appear current after another game updates.

**Fix and verify.** Track the deployed version per installation or compare the installed file against a verified staged copy. Support existing installs with unknown versions. Update one of two games, leave the second on the earlier build and restart. The second must still show a pending update after both cached and full scans.

> **Verification note (for Astra) — Confirmed.** Both `BuildCards.cs:1408` and `CacheLoad.cs:942` read `_dofFixService.StagedVersion` directly, and `CheckDofFixAsync` (`MainViewModel.Update.Check.cs:710`) flags cards strictly from shared `_dofFixService.HasUpdate`. **Fix guidance:** Wire per-game version/hash tracking in all three places (`BuildCards`, `CacheLoad` via `CacheFilePrefetch` so no UI-thread disk I/O is added, and `CheckDofFixAsync`).

<a id="finding-12"></a>

### 12. DOF Fix can report success after an update download fails

[DofFixService.cs line 81](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/DofFixService.cs#L81) returns without a result when release resolution fails and catches download failures at line 111. [DofFixService.cs line 146](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/DofFixService.cs#L146) checks staging readiness afterwards. An old staged file can still satisfy that check, be copied again and produce a successful result. [UpdateOrchestrationService.cs line 479](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/UpdateOrchestrationService.cs#L479) then marks the game installed.

**Fix and verify.** Return the outcome and verified staged version to the caller. Distinguish using a cached build for an offline installation from completing an update. Simulate a failed download with an older build staged, then repeat without a cache. Neither should clear a pending update for the newer build.

> **Verification note (for Astra) — Confirmed (also affects single-game Install/Update).** In addition to `UpdateOrchestrationService.cs:479`, the single-game button handler at `MainWindow.Events.Install.cs:375-383` has the exact same bug — it sees `InstallAsync == true` (re-copied old staged file), clears `UpdateAvailable`, and shows `"✅ DOF Fix installed!"`. Fix both callers together.

<a id="finding-13"></a>

### 13. Mass ReShade operations omit installed games with pending updates

[MassDeployHandler.cs line 32](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L32) and [MassDeployHandler.cs line 238](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L238) require exactly `GameStatus.Installed`. Games showing `UpdateAvailable` still have ReShade and can disappear from the INI deployment count and preset picker.

**Fix and verify.** Accept both installed states while retaining each operation's existing hidden-game, folder and INI-lock rules. Test one current, one outdated, one locked and one uninstalled game. Confirm both eligibility and the actual files touched.

> **Verification note (for Astra) — Confirmed (plus 3 sibling omissions).** `MassDeployUlIni_Click` (`:84`), `MassDeployDcIni_Click` (`:125`), and `MassDeployOsIni_Click` (`:167`) in `MassDeployHandler.cs` have the exact same `== GameStatus.Installed` check. **Important caveat:** Use `c.RsStatus is GameStatus.Installed or GameStatus.UpdateAvailable` explicitly — do **not** use `card.IsRsInstalled` (`GameCardViewModel.ReShade.cs:112`), which also returns `true` for standalone Luma games where `RsStatus == NotInstalled`.

<a id="finding-14"></a>

### 14. Mass DirectX INI deployment skips the game-specific template

[MassDeployHandler.cs line 62](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L62) omits the game name on the DirectX branch. [AuxInstallService.Ini.cs line 30](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/AuxInstallService.Ini.cs#L30) needs that name to select the dedicated template for Red Dead Redemption 2 and Max Payne 3. A bulk operation can consequently produce different settings from a normal installation.

**Fix and verify.** Supply the card's game name. Compare the relevant merged sections after individual and bulk deployment for both named games and a control game. Include DirectX and Vulkan, custom hotkeys, screenshot paths and the INI lock.

> **Verification note (for Astra) — Confirmed (plus 2 sibling omissions).** The exact same missing `gameName` on the DirectX branch exists in `MainWindow.Events.Components.cs:238` (ReShade cog "Deploy ReShade.ini") and `MainWindow.Events.cs:564` (`CardCopyRsIni_Click`). Also check whether `overlayHotkey` should be nulled for `IsRdr2(gameName)` (as `SettingsHandler.General.cs:298` does) to avoid overwriting `reshade.rdr2.ini`'s `KeyOverlay=35,0,0,0` (End).

<a id="finding-15"></a>

### 15. Failed settings writes can be mistaken for successful saves

[GameNameService.cs line 991](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/GameNameService.cs#L991) ignores the boolean returned by the settings update and resets the failure counter at line 1134. [SafeJsonFile.cs line 248](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/SafeJsonFile.cs#L248) can return false after a failed read or write. The existing collection-modification retry path does not handle that result. A later save can mask a transient failure.

**Fix and verify.** Keep unsaved state pending on failure. Retry transient write errors with a bound and surface persistent errors. Preserve the existing refusal to overwrite unreadable settings. Simulate a locked settings file beyond the low-level retries, release it and verify the most recent change persists. Repeat during shutdown and with unreadable input.

> **Verification note (for Astra) — Confirmed.** `GameNameService.cs:991` discards `bool` from `UpdateSettingsFile` and resets `_failedSaves = 0` at `:1134`. **What works:** Startup unreadable protection (`_settingsLoadFailed`) and `SafeJsonFile.Read` clearing `st.ReadFailed = false` on recovery both work cleanly. **Caveat:** `FlushPendingSave()` (`:935-950`) sets `_saveDebounceTimer = null`, so bounded retry must track dirty/pending state explicitly without respawning timers during shutdown.

<a id="finding-16"></a>

### 16. Partial mass preset deployment can change settings for failed targets

[MassDeployHandler.cs line 332](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L332) tracks a total copy count. Once any copy succeeds, the prompt reports the selected game count and the shader loop at [MassDeployHandler.cs line 365](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L365) processes every selected game with every requested preset. The picker at [MassDeployHandler.cs line 283](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L283) also labels duplicate titles by name alone.

**Fix and verify.** Keep the successful presets per card and show full, partial and failed counts. Resolve shaders only for presets actually copied to that installation. Include the store for duplicate titles. Test two presets across three folders with full success, partial success and complete failure. The failed game's shader selection must remain unchanged.

> **Verification note (for Astra) — Confirmed.** `PresetPopupHelper.DeployPresets` (`:193-214`) catches per-file copy errors and returns only `int`, so `MassDeployHandler` mutates shader settings for every selected game whenever `totalDeployed > 0`. Pair with #8 (card-based `DeployShadersForCardAsync`) and update `MassDeployHandler.cs:379` to match by card/key instead of name-only.

## Performance opportunities

These are measurement candidates. No speedup or absence of regressions has been established. Compare the same Release x64 build configuration and library before and after each isolated change. Record cold and warm runs separately, including elapsed time, UI stalls, file operations and output differences.

<a id="finding-17"></a>

### 17. Batch shader cache discovery

[ShaderPackService.Download.cs line 166](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Download.cs#L166) calls `IsPackCached` for every pack. The implementation at line 190 searches the collection and lists matching files repeatedly. [MainWindow.Control.Expanded.cs line 428](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MainWindow.Control.Expanded.cs#L428) does similar work for the control pipe. The [shader picker bulk implementation](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Download.cs#L237) provides an existing pattern.

**Measure** directory enumerations and elapsed time with Download all shaders disabled and with a large cache. Share a directory listing and settings snapshot per pass. Preserve extracted-file checks, custom packs and temporary-file filtering. Include the missing-source case from finding 1.

> **Verification note (for Astra) — Confirmed.** `IsPackCached` (`:190`) runs a directory scan + `PackHasExtractedFilesSync` (which stats every extracted file under `_settingsLock` — it does not use the timestamp fast-path) per pack. Worth batching, especially for `BuildShadersListReply` (`MainWindow.Control.Expanded.cs:428`). **Caveat:** `GetAllPackCacheStatesAsync` (`:237`) uses the timestamp fast-path + `files[0]` only, so coordinate with #1 before reusing it directly.

<a id="finding-18"></a>

### 18. Keep Vulkan and GAC shader file operations off the UI thread

[MainViewModel.Install.Luma.cs line 283](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Install.Luma.cs#L283), [line 365](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Install.Luma.cs#L365) and [line 454](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Install.Luma.cs#L454) offload exclusion lookup, then call synchronous folder sync after awaiting it. When entered through the UI, the continuation can perform recursive enumeration and file copies on the dispatcher.

**Measure** the longest dispatcher stall during a large initial install and an unchanged reinstall. Capture selection and UI state before offloading the file work. Await completion before reporting success and verify cancellation, shutdown and same-folder concurrency.

> **Verification note (for Astra) — Confirmed (clear, low-risk win).** All three lines resume on the UI `DispatcherQueue` (no `ConfigureAwait(false)`) and run `SyncGameFolder` synchronously on the UI thread, along with adjacent `MergeRsVulkanIni`, `VulkanFootprintService.Create`, `EnsureReShadeStaging`, and `ReadInstalledVersion` calls. Offload all of them together in `Task.Run`.

<a id="finding-19"></a>

### 19. Resolve shared preset requirements once per batch

[MassDeployHandler.cs line 370](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/MassDeployHandler.cs#L370) calls [MainViewModel.Settings.cs line 2335](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Settings.cs#L2335) for each selected game. It rereads the same presets and builds pack lists twice, including when no download intervenes. A 100-game batch reaching both calls can build the index 200 times.

**Measure** preset reads, JSON deserialisations and batch duration for 1, 10 and 100 targets. Reuse the resolved dependencies for each distinct set of successfully copied presets. Rebuild after a download changes metadata. Keep Global + Select, exclusions and per-store merging independent.

> **Verification note (for Astra) — Confirmed.** `ApplyPresetShadersAsync` calls `BuildPackFileLists()` twice even when `missingPacks.Count == 0` (`:2378` and `:2390`). Pairs naturally with #8 and #16; skipping the second `BuildPackFileLists()` when nothing was downloaded is an instant 2× win even on single-game deploys.

<a id="finding-20"></a>

### 20. Reuse staged shader metadata within a sync pass

[ShaderPackService.Mirror.cs line 48](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/ShaderPackService.Mirror.cs#L48) reads source metadata while constructing each game's plan. [MainViewModel.BackgroundScan.cs line 503](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.BackgroundScan.cs#L503) processes many games against common staging with bounded concurrency.

**Measure** source metadata queries for many games sharing the same packs. Consider a pass-scoped snapshot once staging is stable. Keep destination checks per game and invalidate the snapshot if staging changes. Compare resulting trees with the baseline, including missing files, custom overrides and overlapping packs.

> **Verification note (for Astra) — Confirmed (modest standalone payoff).** JSON pack file lists are already cached in `s_packFileListCache` (`:15`), and warm NTFS `FileInfo` stats are relatively cheap compared to per-game destination walks. Only worth doing if bundled with a pass-scoped completeness snapshot for #1.

<a id="finding-21"></a>

### 21. Reduce UI stalls from journal persistence

[GameJournalStore.cs line 89](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/GameJournalStore.cs#L89) calls the synchronous save after a note change. [SafeJsonFile.cs line 184](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/SafeJsonFile.cs#L184) flushes the temporary file to disk. The UI debounce limits frequency, but focus changes and closing can still trigger a synchronous write.

**Measure** focus-change and close latency with a large journal on slower storage. If material, serialise immutable snapshots through one ordered writer and flush the latest revision on shutdown. Preserve durability, playtime updates and the note-edit scenarios from finding 2.

> **Verification note (for Astra) — Confirmed (easy win using existing `NewestOnlyWriter<T>`).** `Services/NewestOnlyWriter.cs` already exists in the repo (used for `game_library.json`) and gives ordered background writes + `Flush(TimeSpan)` on shutdown. Snapshot `Data` under `Gate` before queuing, preserve the unreadable-file guard, and flush in `MainWindow.Overlay.cs:366`. (Playtime/control-pipe callers already use `Task.Run`.)

<a id="finding-22"></a>

### 22. Preserve outstanding Nexus updates and batch baseline writes

[MainViewModel.Update.All.cs line 21](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/ViewModels/MainViewModel.Update.All.cs#L21) collects flagged names before the update and resets them individually at line 40. [NexusUpdateService.cs line 92](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/NexusUpdateService.cs#L92) saves the whole baseline dictionary for each existing entry. The initial name list can include games outside the [actual update targets](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Services/UpdateOrchestrationService.cs#L76).

**Measure** baseline serialisations and writes during a large Update All. Apply verified outcomes in one batch, preserving intentional handling of Nexus page edits. Check that failures, exclusions and skipped games retain outstanding indicators and that successful entries survive restart.

> **Verification note (for Astra) — Confirmed, and this is a real correctness bug too (not just perf).** `nexusFlaggedGames` (`MainViewModel.Update.All.cs:21-24`) does not filter by `UpdateAllEligible`, `!ExcludeFromUpdateAllRenoDx`, `Mod?.SnapshotUrl != null`, or `!IsEmulator`, and `UpdateAllRenoDxAsync` swallows per-card exceptions (`:186`). Calling `ResetBaseline` on that unfiltered list silently clears Nexus update indicators for hidden, excluded, missing-folder, emulator, and failed updates. Prioritize alongside Medium correctness fixes and add a batched `ResetBaselines(...)`.

## Longer-term recommendations

<a id="finding-23"></a>

### 23. Share the installation and rollback sequence

Start with the GAC and FG Unlock cases. A common deployment helper could validate staging, check ownership, preserve originals, apply changes, verify files and commit tracking in order. Keep component-specific rules explicit, including Bink proxy handling, shared files and INI preservation. Test failure after each file operation before migrating another component.

<a id="finding-24"></a>

### 24. Carry installation identity through every operation

Use a card or an explicit [GameKey](https://github.com/RankFTW/RHI/blob/789eb1c343305433917aaf99e580159514388172/RenoDXCommander/Models/GameKey.cs) for operations targeting one installation. Preserve intentionally shared name-only settings and legacy migrations. Add duplicate-store fixtures with different versions, settings and folder contents. Run each fixture in reversed card order.

<a id="finding-25"></a>

### 25. Keep available, staged, installed and pending versions distinct

| State | Scope | Evidence |
| --- | --- | --- |
| Available | Component and variant | Latest accepted upstream release |
| Staged | Local component and variant | Verified source files and metadata |
| Installed | One game installation | Verified deployment record or observed file |
| Pending | One installation and component | Outstanding target and reason for deferral |

Use DOF Fix as the first case. A successful download should update staging. Only a successful deployment should advance that game's installed version. Recheck an outstanding target against current user preferences before retrying.

<a id="finding-26"></a>

### 26. Compare outcomes across entry points

For each supported route, compare the final files, original backups, install records, settings and visible status. Begin with the highest-risk combinations below.

| Scenario | Routes to compare | Required outcome |
| --- | --- | --- |
| Missing selected shader | Startup, Refresh, manual sync | Working game copies survive incomplete staging |
| Duplicate game title | Picker, drag-and-drop, mass deployment, CLI/MCP | Only the chosen installation changes |
| Proxy rename failure | Manual install, Tune, automatic migration where applicable | One functional proxy, recoverable original, accurate tracking |
| Locked installation | Update All, automatic update, retry, restart | Outstanding work survives until verified completion |
| Edited note | Spotlight, overlay, control pipe, shutdown | Last intentional edit survives |
| Failed display restore | Single game, switch all, restart | Unresolved originals remain available |

[Return to phase progress](#phase-progress)

The existing atomic JSON writer, composite game keys, shader mirror, bounded background concurrency and card-based deployment overloads provide useful starting points. The immediate fixes can be made independently of the broader refactors in [the maintenance plan](PLAN.md).

> **Verification note on #23–#26 (for Astra):** All four recommendations align well with `docs/PLAN.md` §5 (`StagedComponent`, `GameFileDeployer`, `ComponentInstallStore`, `PerGameSetting<T>`) and existing repo helpers (`AuxInstallService.SentinelBackupReplacingOwn`, `Models/GameKey.cs`, `Services/NewestOnlyWriter.cs`, and `TestEnvironment` in `RenoDXCommander.Tests`). Best tackled incrementally as the High/Medium fixes above land, rather than as a big-bang refactor.
