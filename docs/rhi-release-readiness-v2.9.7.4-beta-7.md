# RHI 2.9.7.4 Beta 7 release-readiness review

28 December 2026 · Candidate source `ee1233e8` · Released Beta 6 source `aaf9e7d4` · [Eight-phase audit](rhi-audit-v2.9.7.4-beta-5.md)

**Original recommendation — hold Beta 7 pending fixes.** A failed DirectX install can leave the active DLL and tracking record inconsistent. Turning shaders Off can strand the user's original folder even after the lock clears. Both failures reproduced on Beta 6 and the candidate. Neither test showed permanent loss of the original backup. The earlier phase sign-offs did not exercise these combinations.

## Verification after fixes

28 December 2026 · Working tree over `ee1233e8` · Published locally at 06:10:28 · RHI.dll SHA-256 `854ED7E4F873E8EBDF81F4A80E785D957CB91696E6E33325BB8FA005B5A1BDDB`

All five findings have code changes and passing regression coverage. Both high-priority failures stopped reproducing in isolated service tests. The original evidence below describes the pre-fix builds.

| Check | Fixed build |
| --- | --- |
| DirectX shader file locked | Fresh install left no DLL or partial effects. Rename kept dxgi.dll and its matching record. The foreign destination remained byte-identical with no replacement or new backup. |
| DirectX record write blocked | Injected a save failure after INI merge. The proxy, INI, shaders and tracking matched the prior state. Retry and uninstall restored the foreign original. |
| Off with a locked effect | First attempt returned incomplete and retained the marker. Retry after unlocking removed the managed effect and restored the user's folder. |
| Blocked deployment and failed pruning | Existing user folders, missing destination, unknown pack and locked stale file reported incomplete. The blocked DirectX install saved no record. Retry removed the stale file. |
| Duplicates | A repeated ID deployed 24 effects once. Two distinct packs deployed 48. Mixed-case duplicates passed the automated test. |
| Recovered OptiScaler records | Matching receipts recovered Stable, Nightly, F5 and DlssNr versions. Mismatched DLLs were rejected. The recovered variant survived auxiliary record serialization. |

- [x] Full x64 test run and rerun against the published DLL each passed 3,195 cases with one optional converter test skipped. Added 11 cases. Isolated the shared auxiliary database fault injection from parallel tests.
- [x] Repeated the original failure probes using temporary games and isolated data. Checked the updated control and bulk result handling in source. The preset command now resolves only the actual copied paths.
- [x] Publish succeeded with zero warnings and errors. RHI reopened. All four manifest checks passed. Localization reported zero errors and 838 warnings. German, Scots and Maltese have no missing entries.
- [ ] Verify the rendered window and CLI/MCP responses during live operation. The automated and temporary-folder checks did not drive those interfaces or a real game.
- [ ] Record the commit after approval. The beta number is unchanged.

## Decision checklist

- [x] **1. DirectX rollback** — Protect the existing installation through failed shader sync and verify the resulting files and saved record together.
- [x] **2. Shader removal and restoration** — Keep ownership recoverable across a failed Off operation and surface unsuccessful removals.
- [x] **3. Deployment results** — Distinguish a blocked or incomplete deployment from success and carry the result to callers.
- [x] **4. Additional cases** — Test duplicate pack IDs and recovered OptiScaler records. Fix or document the remaining limitations before tagging.
- [ ] **5. Verify** — Rerun the matrix below, the full x64 suite and the published-build checks. Confirm the same results from the app and control pipe. Record the tested commit and DLL hash.
- [ ] **6. Package only after approval** — Set the beta number and patch-note heading in the normal release workflow. The candidate still identifies as Beta 6.

## 1. High · DirectX installation leaves live files outside the saved record

**Reproduced on both builds.** In [AuxInstallService.Install.cs, lines 125–176](../RenoDXCommander/Services/AuxInstallService.Install.cs#L125), the normal DirectX route backs up the destination, retires the old DLL, copies the new one and optionally merges the INI before checking shader completion. Phase 1 correctly made a failed shader copy throw before saving the new record. Those preceding mutations survive the exception. [Update All](../RenoDXCommander/Services/UpdateOrchestrationService.cs#L268) also calls this service. GAC has a separate transaction.

In a temporary game directory, stage a valid pack inventory of 24 effects. Hold one staged effect open with FileShare.None. Call InstallReShadeAsync with that pack, d3d11.dll as the destination and INI merging disabled. Each failed run produced an IOException naming the affected shader. In each case the other 23 effects were deployed.

| Starting state | Observed immediately after the exception |
| --- | --- |
| Empty game | d3d11.dll exists with no installation record |
| First successfully install dxgi.dll, then rename | dxgi.dll is gone, d3d11.dll is present, the saved record still names dxgi.dll |
| Unrelated file at d3d11.dll | The unrelated file is backed up as .original, the replacement is active, no installation record exists |

**Why this matters.** A game can load a replacement after RHI reports failure. A record-based retry or uninstall can target the wrong slot. The earlier Phase 1 note covered the fresh-install symptom. The rename and foreign-file cases increase its impact.

**Acceptance test.** Exercise all three cases with INI merging both on and off. On failure, restore the prior proxy, user files, original backups and matching record. Verify the exact pre-existing INI contents and handle partial shader copies explicitly. Release the lock and retry, then uninstall and compare originals byte for byte. Inject failure during record persistence too. Reuse the existing transaction helper where its single-mutation rule fits. Do not delete a foreign file to resolve a failed install.

## 2. High · Off loses ownership during a partial deletion

**Reproduced on both builds.** Start with a user-owned reshade-shaders folder containing user.fx. Deploy a pack successfully so the original moves to reshade-shaders-original. Lock a file inside the new managed folder, then sync with an empty selection. This test locked a managed effect, leaving the user's backup untouched.

| Check | Observed |
| --- | --- |
| First Off request | Completed was true. The locked effect remained and IsManagedByRdxc became false. |
| Repeat Off after unlocking | The effect was still present. The original remained in backup and user.fx had not returned to its active location. |

[RemoveFromGameFolder](../RenoDXCommander/Services/ShaderPackService.Deploy.cs#L226) recursively deletes the folder and logs exceptions. A partial deletion can remove the ownership marker before it reaches the locked file. [The Off branch](../RenoDXCommander/Services/ShaderPackService.Deploy.cs#L396) returns an empty successful result. On retry it will no longer remove the unmarked folder. RestoreOriginalIfPresent requires the active path to be vacant.

A related test with two selected packs and one locked obsolete effect returned success with 49 effects where the clean result had 48. [MirrorManagedFolder](../RenoDXCommander/Services/ShaderPackService.Mirror.cs#L379) increments the failed count when removal fails but only returns failed copies.

**Acceptance test.** Preserve ownership until cleanup is complete or record a recoverable pending removal. Return a distinct failure on an unsuccessful delete or restore. After unlocking, one retry must remove only RHI-owned remnants and restore the original folder. Repeat without a backup and with a locked stale effect during normal sync. Never infer ownership of an arbitrary unmarked folder.

## 3. Medium · A skipped deployment can look successful

**Reproduced on both builds.** Place a user effect in reshade-shaders and create reshade-shaders-original before deployment. The service correctly preserved both folders. Sync reported Completed with only the user effect present. A separate DirectX install returned success and saved d3d11.dll despite deploying none of the requested 24 effects. A missing destination and an unknown-only pack selection also returned Completed with zero effects in isolated service calls. The unknown ID case used disabled downloads and does not simulate a network outage.

- [SyncGameFolderWithResult](../RenoDXCommander/Services/ShaderPackService.Deploy.cs#L387) returns an empty result on early exits including a missing folder and a refused unmanaged-folder move. [ShaderSyncResult](../RenoDXCommander/Services/IShaderPackService.cs#L9) treats absence of busy skips and copy failures as completion.
- [The explicit shaders deploy command](../RenoDXCommander/MainWindow.Control.Expanded.cs#L463) consequently has a path to deployed=true. This conclusion comes from source inspection.
- [Card deployment](../RenoDXCommander/ViewModels/MainViewModel.cs#L382) logs even an explicit copy failure and returns normally. [Preset resolution](../RenoDXCommander/ViewModels/MainViewModel.Settings.cs#L2277) can subsequently log that packs were applied. [The ReShade settings command](../RenoDXCommander/MainWindow.Control.ReShade.cs#L200) awaits these operations and can return success. A saved selection and a completed file deployment need separate outcomes.

**Acceptance test.** Keep both user folders intact and surface the blocked reason. Distinguish an intentional no-op, safe-mode deferral, unavailable requested content and a failed write. Test the explicit deploy command, settings with shaders, preset shaders and bulk selection. Existing working copies should survive an offline refresh. A fresh install missing required content should identify it.

## 4. Lower-priority cases

- **Duplicate selections, reproduced on both builds.** Passing the same valid pack ID twice threw ArgumentException before sync. [Exclusion construction](../RenoDXCommander/Services/ShaderPackService.Deploy.cs#L332) builds a case-insensitive dictionary directly from the list. The normal picker was not shown to generate duplicates. Test imported or legacy selections, including mixed casing, and deduplicate before the first mutation.
- **OptiScaler version recovery, candidate only.** [Binary detection](../RenoDXCommander/ViewModels/MainViewModel.BuildCards.cs#L1219) creates a record with no variant. [The new resolver](../RenoDXCommander/Models/RhiInstallManifest.cs#L18) interprets that as Stable. With matching component and DLL, a written and reloaded Stable receipt returned its version. Nightly, F5 and DlssNr returned unknown. This was a resolver probe using the same record shape, not a full library scan. Beta 6's detection path guessed the staged version, so restoring that fallback would be misleading. Keep unknown unless the detected file and receipt provide sufficient evidence to recover the variant. Add a lost-auxiliary-record fixture and check the next cached startup too.

## Scope and verification

The review compared the eight-phase work since `789eb1c3`, concentrating on the 28 files changed since Beta 6. It sampled high-risk paths and reran the suites. It did not manually re-review every line or reproduce every route.

| Phases | Review focus and outcome |
| --- | --- |
| 1 | Shader preservation, sync results and DirectX install ordering. Findings 1–3 reopen coverage gaps. |
| 2 | Notes, settings retry and display restoration. Existing automated checks passed. No fresh driver or live editor test. |
| 3 | GAC and FG Unlock ownership and transaction boundaries. Existing recovery tests passed. The normal DirectX path is separate. |
| 4–5 | Store identity, preset completion and bulk results. The selected card is passed through. Failure propagation remains incomplete. |
| 6 | DOF receipt checks, update dispatch, retry and Nexus status persistence. Existing tests passed. No live timer or release-server exercise. |
| 7–8 | Vulkan worker ordering, cache enumeration, preset reuse, Luma warning identity and version evidence. No new high-severity regression isolated to these two phases. See the OptiScaler recovery case. |

- Full x64 project test run and a separate run of the same suite against the published candidate DLL each passed 3,184 tests with zero failures. One optional converter test was skipped in each run. These are the same tests, not two independent sets.
- Local Release x64 DLL SHA-256 was `0BEF11394B8E3070FFEFE4A8F37D328870B4ED9A9AED97C7295CBFEF645C8C51`. The saved Beta 6 comparison DLL was `830E4C93069E9498C771DEF0B4CDBD3F1618848DE5BEC3037A5F375A6ED9C8F9`.
- Temporary harness with isolated RHI_DATA_DIR and RHI_LOG_DIR, synthetic staged DLLs, 73 packs × 24 generated effects, no game launch or network download. The clean two-pack control deployed 48 effects. Runtime claims above refer to service calls. No live UI, CLI or MCP session was driven.
- Both Git diff whitespace checks passed. All four manifests passed validation. Localization reported zero errors and 838 warnings. The draft Beta 7 notes cover the candidate changes. Revisit the notes when fixes are made.
- The original review was read-only. The subsequent remediation and its limits are recorded above.
