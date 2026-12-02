# Localization plan (issue #68)

Status: **steps 1-3 done** (foundation, wrapping, docs; 2 Dec 2026). **Next: step 4, invite translators.** Decisions 1 Dec 2026, RankFTW.

## Step 2 progress (handover)

**Where we stopped (2 Dec 2026, steps 1-3 finished):** everything RHI writes itself goes through `L()`; drop-downs whose text is a saved value show `L(value)` and pick by index (ReShade ⚙ via `MakeSharedOverrideCombo`, game settings Graphics API / bitness, DXVK variant, OptiScaler ⚙ via `OsComboCell` + `OsValue(combo)` for preset capture, DLSS version / preset / render scale, Driver Settings options, the index-only XAML combos via `LocalizationXaml.IndexOnlyCombos`); the offline-mode line is recognised by `MainViewModel.IsOfflineStatus`; README section, `docs/translating.md` update and `.github/PULL_REQUEST_TEMPLATE/translation.md` are in. A `qps` pass (Spotlight, Tabs, Settings, ReShade and OptiScaler ⚙) found no plain English outside names, data and the deliberate English list. **Next: step 4**: invite translators in #68 (zh-CN, French) and on Discord; German (`de.json`, translated by Claude, credited as such) ships from 2.9.6.4 Beta 2: corrections from German speakers come in as normal translation PRs. New UI text after this: write it inside `L()`; a drop-down whose item text is saved or compared shows `L(value)` and picks by index (never `SelectedItem as string`).

How it's done: sub-agents, **one at a time** (user is watching usage; was three), each given `docs/localization-wrap-brief.md` (the rules + every text-compared-as-value spot found so far) and a list of files. Agents don't build (parallel builds clash); the lead builds, runs tests, `python tools/i18n.py extract` + `check`, publishes, checks a screenshot, then commits per area. `python tools/i18n-count.py` gives a rough per-area count of literals not wrapped yet (finished areas keep some on purpose: values, names, logs). Run it from a fresh session: this kind of work is cheap per agent but expensive in a very long conversation.

Done (committed and pushed):
- Foundation + first-run window (`59efc629`).
- Settings page, all `SettingsHandler.*.cs` (`1a75af42`).
- Component rows, every component ⚙ (`MainWindow.Events.Components*.cs`), install flow (`MainWindow.Events.cs`, `.Events.Install.cs`, `InstallEventHandler.cs`), `MainWindow.ComponentRows.cs`, `ComponentOverrideNotes.cs`, `MainWindow.UISync.cs`, `CogDialog.cs` (`ee5ac133`).
- Game page sections: all `DetailPanelBuilder*.cs` except `Overrides.DllShared.cs`, all `DetailLayoutHost*.cs` except `.Controller.cs`, `MfgDialog.cs` (`c1bd402f`). `DetailLayoutHost.Sections.cs` / `.Spotlight.cs` compare captions / statuses / requirement lines in both English and `L()` form (`TextIs`, `StartsWithText`, `EndsWithText`); requirement lines are built `L("GPU") + ": " + L("...")`.
- ViewModels: all 55 files. Card `*StatusText` stay English in the VM (Copy Report reads them, `Overlay/OverlayWindow.Panels.cs` ~282 compares `"Installed" or "Update" or "Ready"`); "Ready" / "Installed" / "Update" / "Installing..." are marked `N()` and the Components rows show `L(card.XxxStatusText)`. `UlDmfgWarning` / `UlMfgModsNotice` / `UpdateCheckIdleText` are `static string => L()` now. `MainViewModel.ShowsGameCount` accepts the English or translated "{0} games detected · {1} ReShade installs"; `MainWindow.StatusBar.cs` also keeps `L("Error loading")` sticky.
- Services batch 1 (labels defined in Services): `DisplayModeItems`, `TuneItems`, `TunePlanner`, `ThemePalette`, `DisplayLayoutService`, `UlV4Rules`, `ReLimiterPresetKeys`, `HsfService*`, `CustomDllService*`, `OsCustomBuildService`, `BackupRestoreHelper`. Item labels / help / groups and logged reasons are `N()` (shown with `L(x)`); Choice labels, Tune reasons, theme names, layout choices are `L()` at the source (lists became `=>` properties so they're built after the language loads).
- Services batch 2: `DlssPresetService*`, `OptiScalerService*`, `DxvkService*`, `DldsrService`, `LumaService`, `ControlUePostInstallService` (its Yes/No combos now use SelectedIndex). Progress / refusal messages `L()`; every DLSS / driver / texture / ReBAR option name and the Lilium preset names are `N()` and translated only where matched by value or index (DisplayModeItems / TuneItems Choice lists, the DXVK ⚙ Lilium combo).
- Services batch 3: `AuxInstallService*`, `Renodx5AddonService`, `AddonPackService`, `AddonInfoResolver` (UE-Extended note strip accepts English and `L()`), `InstallFolderMigrationService*`, `GameInitializationService`, `Dlssg20_30Service`, `NvAppOverrideLimitService`, `ReShadeOverlayDock`, `UpliftService`, `ZeroHookService` (Refuse* texts are `=> L()`), `BatmanAcSetup*`, `FrameWarpService`, `REFrameworkService`. Exception messages stay English everywhere.
- Services batch 4: `UpdateOrchestrationService`, `DlssEnablerService`, `UltimateAsiLoaderService`, `DofFixService`, `ShaderPackService.Download`, `CustomFolderScanService`, `GameCollectionStore` (validation messages), `UltraPlusFiles`, `DlssSwapException` / `DlssStreamlineService.Swap` / `InstallFolderMover` (`N()`, shown with `L(message)` in the DLSS swap error dialog and Tune). The other ShaderPack / GameDetection / Pcgw / DlssStreamline / OsPreset / UltraPlus files are values or remote data.
- Root files batch 1: `MainWindow.DisplayModes.cs`, `DisplayModeEditor.cs`, `MainWindow.LaunchSessions.cs`, `MainWindow.FolderMigration.cs`, `MassDlssDeployDialog.cs` (None / Default (Restore) / Custom / NVIDIA Override items `=> L()`, compared only in that file; saved English "Custom" mapped), `AddonManagerDialog.cs`, `AddonPopupHelper.cs`, `MainWindow.Tune.cs` (`err == DetailPanelBuilder.TuneCancelled`), `DialogService.Game.cs` / `.Update.cs` / `.GitHubToken.cs`, `UpdateLogWindow.cs` (stored "Updated" compared in English, shown `L()`). Most batch 1-4 display follow-ups are done here.
- Root files batch 2: `MainWindow.Events.Settings.cs` (the FPS limit / DMFG target `"Custom..."` checks use the last index; an inserted "<n> FPS (Custom)" item is ignored on re-pick, it used to write `uint.MaxValue`; Available Mods headers wrapped, Ultra+ tooltip keyed by a flag; colour depth / range and DLDSR state labels stay values), `DlssDefaultsDialog.cs` (version combo shows `L()` Default / Custom / NVIDIA Override, English values kept in `combo.Tag` and read by index; render-scale Custom = last index; preset names `L(p.Name)`), `SettingsHandler.cs` driver-default combos show `L(o.Name)` (all read by index), `CollectionManagerDialog.cs` (suggested name `L("Collection {0}")`), `MainWindow.Collections.cs` + `.Collections.Bulk.cs`, `MainWindow.CustomGames.cs`, `MainWindow.Restore.cs`.
- Root files batch 3: `DragDropHandler*.cs` (game-picker combos hold game names, left raw; `ExternalLabel` "Download from Nexus Mods / Discord" stays English), `PresetPopupHelper.cs`, `MassDeployHandler.cs`, `ShaderPopupHelper*.cs` (pack data, "General" custom folder id and stored profile names stay English), `HotkeyManager.cs` (only `FormatHotkeyDisplay` translates: word key names `N()` in `VkNames`, shown `L(name)`; every ReShade / ReLimiter string stays English), `MainWindow.TabsChrome.cs` (`MainFilters` tags stay keys, labels `N()` shown `L()`; layout names stay), `MainWindow.SpotlightChrome.cs`, `MainWindow.Controller.cs` (filter cycle keys English, toast label mapped to `L()`, count `Plural`), `MainWindow.Controller.Hints.cs` (button names stay). Controller `.Popups` / `.Rows` / `.Pointer` have no UI text.
- Root leftovers: `MainWindow.GameNotes.cs`, `.AntivirusNotice.cs`, `.Events.SettingsInputs.cs`, `.ChromeSizes.cs` wrapped. Left English on purpose: `DisplayModeCommand.cs` + `MainWindow.DisplayModeCommand.cs` (command-line replies for scripts, "Off" is a keyword), `Program.cs`, `WindowStateManager.cs` (settings keys), `MainWindow.Overlay.Passthrough.cs` (log reasons), `DetailPanelBuilder.NeuralRendering.cs` (method ids, package / file names), `DetailPanelBuilder.Overrides.ApiShared.cs` / `.GameShared.cs` `ApiItems` / `BitnessItems` and `Overrides.cs` "Use wiki" / "Ignore wiki" (stored / compared: part of the drop-down display / value split follow-up), `UIFactory.cs`, `MainWindow.GameProcess.cs`, `.Restart.cs`, `.MinimiseForGame.cs`, `.Overlay.cs`, `DllShared.cs` (no UI text).
- `Overlay/`: all six `OverlayWindow*.cs` (the other five files are logs only). Ultra+ row state: set and checked as `L("Applied")` (`ClearAppliedLater`); the This game panel compares card statuses in English and shows `L(text)`; Ultra+ names / categories / presets / ini values are data (`ShortCategory`'s own "Upscaling and FG" is `L()`); cost labels are `L()` around the data value; "RHI OVERLAY" header left as a name.
- Services long tail: part 1 (feature services) `RtxEncoreService` (+ `.NoDlssRuntimes` `Reason*` are `=> L()` properties now; also logged translated), `CrcgiService` (+ `.Settings`), `UrtiService` (`LastError`), `BfiPresenterService.VulkanLayer`, `AnrFgService`, `RealtimeGpuPriorityService`, `PclPermissionService`, `GSyncMonitorService.OverclockResetNote` (`=> L()`). Part 2 (install / update / infra) progress text in `ModInstallService` ("✅ Installed from cache!" keeps its ✅: Tune checks `StartsWith("✅")`; the Components row checks `Installing` in English or `L()`), `UlReleaseService`, `NormalReShadeUpdateService`, `ReShadeUpdateService`, `ReShadeNightlyService`, `UpdateService`, `NexusDownloadService`, `OsReleaseService`, `OsForkService`; `DisplayModeService.SwitchResult.Summary` (`L()` at source, logged translated); `DisplayModeStore` / `TunePresetStore` `ValidateName`; `GitHubTokenSetup`, `SteamGridDbService`, `OsIniEditor`, `OsIniLibrary` errors; `TrayIconService` menu (`L()` at the call). Left English: `GameInitializationService` "Download from Discord" (`ExternalLabel`, see follow-ups), `OsVariants` labels (`FromLabel` maps them back: display / value split), `ShortcutService` .lnk description, `CustomGameExeScorer` reasons (logs), `BackupArchive` exceptions (`StartsWith("This ")`), `BatmanAcSetup` notes (logged only), `GpuInfoService.FamilyLabel` (names; two prose fallbacks at ~82-83 unlikely to show), `BfiPresenterService.TestedGames` (wiki data). Every other remaining Services literal is a value, log, path or remote data.

Left (rough literal counts from i18n-count, many not UI):
- `Services/` (~1,900 candidates, 168 files, maybe half UI): user-facing messages and labels defined there (theme preset names, `DisplayModeItems` labels / help, `DisplayLayoutService.Choices`/`Label`, `TuneItems` labels / `TunePlanner` reasons, `HsfService.Keybinds` / `ReLimiterPresetKeys` labels, `UlV4Rules` reasons, `BackupRestoreHelper.Describe`, `CustomDllService` messages, `OsCustomBuildService` progress, `DxvkService` preset names...). Settings / cogs already call `L(variable)` on many of these, so marking the source literals with `N("...")` (or wrapping where they're built) is often all that's needed. Batches 1-4 done (see above); the rest is the long tail (Rtx40MfgService.*, RtxEncoreService.*, HdrToggleService, GpuInfoService, Crcgi / Bfi / AnrFg / Urti services, CustomGame*, ...): `python tools/i18n-count.py <out.json>` lists per-file counts; most remaining hits in finished files are values.
- Remaining root files (~1,000): `MainWindow.Events.Settings.cs` (has two `"Custom..."` SelectedItem checks), other `MainWindow.*.cs` (TabsChrome, SpotlightChrome, Collections, Tune: `err == "Cancelled"` is a value, CustomGames, Restore, DisplayModes: hdrSource/resSource words, Controller.Hints, StatusBar: `StartsWith("Error")`), `DialogService*.cs`, `DragDropHandler*.cs`, `*PopupHelper.cs`, `*Dialog.cs` (CollectionManager, DlssDefaults, MassDlssDeploy, AddonManager, OsCustomBuild), `UpdateLogWindow.cs` (compares "Updated"), `HotkeyManager.cs` (key names = values), `DisplayModeEditor.cs`, `MassDeployHandler.cs`, `MainWindow.AntivirusNotice.cs`. Skip `MainWindow.FaqBuilder.cs` (FAQ stays English) and `GameReportEncoder.cs` (Copy Report stays English). Batch 1 done (see above). Root files: all done (see Root leftovers above for the files left English on purpose).
- `Overlay/`: done (see above).

Follow-ups (drop-downs still English because their text is also the stored / compared value; each needs a display / value split):
- ReShade ⚙ choices (`DetailPanelBuilder.Overrides.RsShared.cs` / `ApiShared.cs` Get*Choices, `apply(sel)`), ReShade channel / DXVK variant `x:String` items in MainWindow.xaml (`SettingsHandler.Channels.cs` uses `Contains("Stable")`).
- OptiScaler ⚙ items read back by `CaptureOsPreset` (`MainWindow.Events.Components.OptiScaler.Footer.cs`).
- DLSS version items ("Default", "NVIDIA Override", "Custom"), Neural Rendering "Latest" items, `DlssPresetService` option names (also behind the `"Custom..."` checks in `MainWindow.Events.Settings.cs`).
- Tidy: a few sentences are split into fragments (some keys start or end with a space); `DetailLayoutHost.Sections.cs` `BlockedSentence` doesn't recognise translated whole captions like `L("ReShade required")` (falls back to caption + "."); `MainWindow.Tune.cs` `why.Contains("ReShade")` relies on the glossary name.
- ViewModels leftovers: "{n} games detected · offline mode…" (`MainViewModel.Init.cs` ~1003, `.BackgroundScan.cs` ~598) stay English because `MainWindow.StatusBar.cs` ~79 checks `Contains("offline mode")` and `MainViewModel.cs` ~240 rebuilds the line (needs a state flag); `ExternalLabel` "Download from Nexus Mods / Discord" (`GameCardViewModel.RenoDX.cs` ~165 does `Replace("Download", "Redownload")`, also manifest data); `"{HdrToggleName} on"` / `"Build {n}"` statuses; UE-Extended note stripped by `AddonInfoResolver.cs` ~87/134; the Overlay This game panel shows raw status text. Some error strings returned to callers are now logged translated (Tune, MFG for HSF, `SetOsAsiMode`, Luma refusals).
- Services batch 1 leftovers: `N()`-marked text still shown raw in unwrapped root files: `MainWindow.DisplayModes.cs` (~251, ~448/481, ~486, ~501), `DisplayModeEditor.cs` (31, 36, 62, 94, 110, 121), `DisplayModeService` Summary (44/46), `MainWindow.LaunchSessions.cs` 161/164 (`DisplayLayoutResult.Error`), `SettingsHandler.DisplayLayouts.cs` 170/210 shows `DisplayLayoutService.Describe` (stored + logged, stays English). `CustomDllService` ~388 "Note: ..." stays English (`DetailPanelBuilder.Extras.CustomDlls.cs` ~428 `StartsWith("Note:")`); `OwnerLabel` is a value. Tune plan reasons are now logged translated (`MainWindow.Tune.cs` 178/236).
- Services batch 2 leftovers: the DLSS / driver option names (`N()`) are still shown raw by the Settings and Driver Settings combos (`SettingsHandler.cs` 295/309/319/342/377, `DetailPanelBuilder.Overrides.DriverSettings.cs` 292/381/483/750, `MainWindow.Events.Settings.cs` 467/557, plus the SR/RR/FG preset and render-scale combos): part of the drop-down display / value split above ("Default", "NVIDIA Recommended" are merged with manifest names in `DlssPresetService.cs` ~564/576). DXVK "Detected (unmanaged)" is a stored version value. Exception texts in Luma / DLDSR stay English. DXVK uninstall / preflight messages are now logged translated.
- Services batch 3 leftovers (unwrapped root files, do with that batch): `MainWindow.FolderMigration.cs` ~151 should show `L(outcome.Reason)` (+ "unknown error"); add-on `PackageDescription` (built-ins `N()`, manifest ones data) shown raw at `AddonManagerDialog.cs` ~203 and `AddonPopupHelper.cs` ~143 / ~351: `L()` there is safe. ZeroHook / FrameWarp `LastError`, NVIDIA app limit results and ReShade refusals are now logged translated.
- Services batch 4 leftovers: `MassDlssDeployDialog.cs` ~466 / ~500 show swap errors and "Failed: … game(s)" raw (`L(ex.Message)` there); `MainWindow.FolderMigration.cs` ~151 `L(outcome.Reason)` also covers `InstallFolderMover`'s two `N()` reasons; `Overlay/OverlayWindow.UltraPlus.cs` ~865 "Saved your preset" raw. OptiScaler built-in preset names stay English because the manifest's are shown raw. Custom folder / collection validation errors are logged translated.
- Root batch 1 leftovers: `Services/DisplayModeService.cs` `SwitchResult.Summary` (~44/46) shown raw (status bar / `cog.SetSuccess` from `MainWindow.DisplayModes.cs` ~288 / ~414); `Services/PatchNotesChanges.cs` ~111 "### Changed since …" heading English; UpdateLogWindow category badge ("Addon", "Shader Pack") raw; Mass DLSS deploy preset names stay English (`GetPresetValue` matches by name). Tune done / failed lists are logged translated.

What exists: `Services/Localization.cs` (`L` / `Lc` / `Plural` / `N`, files, fallback, pseudo-language `qps`), `LocalizationXaml.cs` (MainWindow.xaml pass + About credits), `SettingsHandler.Language.cs` (Settings › General card, hidden until a language exists), `MainWindow.Restart.cs` (`RestartRhi`, `--restarting`, hand-off `rhi_restart_open_settings`), first-run picker in `SetupWindow.xaml.cs` (its text is wrapped), `Settings.UiLanguage`, `Languages/` (`en.json`, `STATUS.md`, `glossary.txt`), `tools/i18n.py`, `.github/workflows/translations.yml`, `docs/translating.md`, tests `LocalizationTests`. Differences from the plan below: the first-run picker isn't a controller start target (the setup window has no controller support); a language is looked at through `dev_language.txt` (unlock.txt; overrides the saved language for each start while it exists) plus the screenshot hook, not a `lang=` hook option (the UI is built once per start). Goal: translators add a language with one pull request of one file, and RHI's day-to-day development stays almost unchanged for the maintainer.

## The idea in one paragraph

The English text in the code **is** the key. UI text is written exactly as today, wrapped in `L("...")`. A language is one JSON file, `Languages/fr.json`, mapping English text to the translation. A string with no translation (new, changed or just missed) shows in English, so nothing ever breaks and nothing has to be updated in lockstep. A script reads the code and writes `Languages/en.json` (the list of everything to translate) and a coverage report, so translators always know what's new.

```csharp
// before
cog.AddSection("Updates");
ShowStatusBarMessage($"Installed ReShade in {card.GameName}", 5);

// after
cog.AddSection(L("Updates"));
ShowStatusBarMessage(L("Installed ReShade in {0}", card.GameName), 5);
```

```json
// Languages/fr.json
{
  "_language": "Français",
  "_translators": ["Ilithy"],
  "Updates": "Mises à jour",
  "Installed ReShade in {0}": "ReShade installé dans {0}"
}
```

## Why this and not .resw / .resx

| | `.resw` (WinUI) / `.resx` (.NET) | English-as-key JSON (this plan) |
|---|---|---|
| New UI text | invent a key, add it to the English file, then use the key | write the English as now, inside `L()` |
| Reading the code | `GetString("Settings_Updates_Card_Title")` | `L("Updates")` |
| A string changes | edit the resource file; old translations silently keep the old meaning | new English = new key: translations fall back to English until updated (never wrong, only untranslated) |
| Translator PR | XML with ids, needs a build to test | one JSON file, testable without building (drop-in folder, below) |
| Unpackaged single-file app | PRI / satellite assemblies need checking in publish; WinUI can't switch language in unpackaged apps (PR #53 hit this) | embedded resource in RHI.exe, nothing to add to `publish.bat` |
| 6,000+ strings built in C# | each one needs a key name | each one just gets wrapped |

`.resw` only shines for XAML, and RHI's UI is almost all C# (`DetailPanelBuilder`, `CogDialog`, `SettingsHandler.*`). Counted 1 Dec 2026: about 830 `Text = "…"`, 480 tooltips, 270 `Content = "…"`, 180 dialog titles, 600+ CogDialog calls, ~500 literals in `MainWindow.xaml`, plus many `$"…"` messages.

## Decisions (proposed answers to the questions in #68)

1. **Scope**: RHI.exe only. The installer is separate and small (Inno Setup ships its own translations; do it later if asked).
2. **Language picked on the first-run screen applies at once** (the setup window is shown before the main window exists, see below). **Changing it later in Settings = one-click restart**: a Language row in Settings › General; picking a language shows "Restart now", RHI closes and reopens by itself on Settings › General (cards come from the cache, so it's a few seconds). Why not live switching: the game page and Settings rebuild anyway, but the top bar, sidebar, footer, tray menu, jump list, Settings cards and the XAML window are built once; switching live means every built-once piece (now and in every future feature) needs a "re-translate me" hook, and a missed one leaves the window half in each language. That's a permanent maintenance cost for a setting people change once.
3. **English stays the fallback**, per string. FAQ and help text stay English at first.
4. **Not translated**: game, mod and component names; anything from remote data (manifest notes and install warnings (decided: stays English), wiki text, MOTD, patch notes, PCGamingWiki); log lines (`CrashReporter.Log` stays English so user logs stay readable); Copy Report; internal values and settings keys; file names; ReShade's own UI.
5. **Culture is not changed.** RHI sets the UI language only, never `CurrentCulture`, so ini / number / date handling can't change behaviour in, say, French (`1,5` vs `1.5`). Dates shown to users can opt in later.
6. **Translators are credited in About** (from each file's `_translators`).
7. **Everything is set up internally first**: all UI wrapped, `en.json` complete, the guide written, then translators are invited (zh-CN and French have volunteers in #68) and send PRs that we assess (below).

## How it works

### Runtime (`Services/Localization.cs`, ~150 lines)
- `L(string english, params object[] args)`: look up `english` in the active language, fall back to English, then `string.Format` the args. If a translation's format fails (a broken `{0}`), log it once and use English.
- `L(string context, string english)` overload for the rare word that needs two translations (`"Off"` as a toggle vs a mode). Key in the file: `"context|English"`.
- `Plural(n, "1 game", "{0} games")`: two forms (plus a `"_plural"` rule in the file for languages that need more, e.g. Polish). Most UI text can avoid plurals.
- A `using static RenoDXCommander.Services.Localization;` makes `L()` short everywhere.
- Language files are **embedded in RHI.exe** (`<EmbeddedResource Include="Languages\*.json" />`), so single-file publish and the installer need no changes.
- **Drop-in override**: a file in `%LocalAppData%\RHI\Languages\<code>.json` wins over the embedded one. Translators edit, restart RHI, see the result: no build, no Visual Studio.
- Language choice: `Settings.UiLanguage` ("" = follow Windows if a file exists for it, else English).
- Language list = English + every embedded / drop-in file, shown by its `_language` name (its own spelling: "Français", "简体中文"), with the translated % from the file vs `en.json` ("Deutsch (64%)") so users know a partial one is partial.

### First-run screen (`SetupWindow.xaml.cs`)
- A **Language** picker at the top of the setup window, above the ReShade choice tiles (C#, TabsTheme look like the rest of it). Default = Windows' language if RHI has it, else English.
- Picking one sets the language and re-runs `BuildContent()`, so the setup window itself switches immediately (it's small and already rebuilds its tiles on change). Typed GitHub token and the ReShade choice are kept across the rebuild.
- `OnComplete` / `OnRestore` save `UiLanguage` with `FirstLaunchSetupDone`; `App.OnLaunched` creates `MainWindow` only after setup, so the main window is built in the chosen language with no restart. A restore from backup keeps the language picked on this screen (it was the user's last choice), not the backup's.
- Controller: the picker is the first focus target (`PadStart`) only when Windows' language isn't English.

### Restart for a later change
- "Restart now" writes a hand-off file (`rhi_restart_settings`, like `rhi_start_minimized`) and starts a new RHI through the normal start path (Admin Mode task included, see Admin Mode in `.claude/rules/rhi-ui.md`), then closes with `_forceClose`. The new one waits for the single-instance mutex to be free (up to 10 s) instead of handing over to the old one, then opens Settings › General.

### XAML (`MainWindow.xaml`, ~500 literals)
No XAML edits (the `MainWindow.g.i.cs` duplication risk): at startup, after `InitializeComponent`, one pass walks the window's XAML tree and runs static `Text` / `Content` / `Header` / `PlaceholderText` / tooltip strings through `L()`. ComboBox items are skipped (some are compared as values; see below).

### Strings that are also values
Some combo items are both shown and compared (`"Global"`, `"Stable"`, `"Nightly"`, shader / addon modes). Those keep their English value and get a display label: `DisplayLabel(value)` → `L(value)` at the point of display only. This is the existing rule (PascalCase internal value, human label) applied consistently; tests cover that saved settings round-trip the same in every language.

### Tooling (`tools/i18n.py`)
- `extract`: finds every `L("…")` / `L("ctx", "…")` / `Plural(…)` in `RenoDXCommander/**/*.cs` plus the XAML literals, writes `Languages/en.json` (sorted, every key with its English value) and `Languages/STATUS.md` (per language: translated %, missing, unused).
- `check`: every language file is valid JSON, no keys that aren't in `en.json` (stale ones are reported, not failures), placeholders `{0}` `{1}` match the English, no unescaped braces. Run in the same GitHub Action as `check-manifest.py`.
- `prune <code>`: removes keys no longer used (maintainer runs it now and then, or a translator does in their PR).
- A GitHub Action re-runs `extract` on push to `main` and commits `en.json` + `STATUS.md` if they changed (like the PCGW-Editor commits), so the maintainer never has to.

### Assessing translation PRs
We can't read every language, so a PR is judged on things we can check:
- **CI** (`tools/i18n.py check`): valid JSON, keys exist in `en.json`, placeholders match, no product names translated (from `Languages/glossary.md`: ReShade, RenoDX, DLSS, OptiScaler, Luma, HDR, … stay as is).
- **Claude review**: read the translation against the English for meaning, placeholder order, tone and consistency (same English term → same translation throughout), and list doubtful lines in the PR. Works for the big languages; for small ones, ask a second speaker from Discord.
- **Pseudo-length check**: the PR's longest strings vs English; anything over ~1.6x goes in the review for a look in the tight spots below.
- **Screenshots**: with unlock.txt, put the language code in `%LocalAppData%\RHI\dev_language.txt` (e.g. `de`, `qps`) and restart RHI: it starts in that language without changing the saved setting; then use the dev screenshot hook. Delete the file to go back.
- Merge = it ships in the next release; a bad line is just fixed in a follow-up PR (English fallback means nothing breaks).

### Testing layouts
- **Pseudo-language** `qps` (built in, dev hook / `unlock.txt` only): every translated string becomes `[Ŝéţţîñĝš ~~~~]`, ~35% longer, accented. Anything still plain English wasn't wrapped; anything clipped needs room. Use it through `dev_language.txt` (above) with the dev screenshot hook (`MainWindow.DevScreenshot.cs`).
- Known tight spots to check: CogDialog's 170 px label column, the Settings nav (244 px), Spotlight tiles, footer hints, compact two-per-row OptiScaler grid.
- CJK text: WinUI falls back to Microsoft YaHei / JhengHei automatically; no font work expected.

## Maintainer workflow after it's in

- New UI text: write it in English inside `L()`. That's the whole change. (A line in `CLAUDE.md` under Conventions so Claude does it too: "UI text goes through `L()`; logs, values and names don't.")
- Changed wording: just change it. Translations of the old wording drop to English until a translator updates them; `STATUS.md` lists them.
- Release: nothing extra. Translations merged before a release ship in it.
- Reviewing a translation PR: CI says whether it's valid; you can't judge the language, so trust the volunteer (and the `_translators` list credits them in About).

## Contributor workflow (goes in `docs/translating.md` / the README)

1. Copy `Languages/en.json` to `Languages/<code>.json` (`fr`, `de`, `zh-CN`, `zh-TW`, …), or open the existing file for your language.
2. Translate the values, never the keys. Keep `{0}`, `{1}` and product names (ReShade, RenoDX, DLSS, OptiScaler…) as they are.
3. To see it in RHI: put the file in `%LocalAppData%\RHI\Languages\`, pick the language in Settings › General › Language, restart RHI.
4. Open a pull request with just that file. CI checks it. Partial translations are welcome: untranslated text stays English.
5. When `STATUS.md` shows new strings for your language, update the file in another PR.

## Rollout

All internal before anyone is invited:
1. **Foundation**: `Localization.cs`, embedded files, drop-in folder, Language row + restart, first-run picker, pseudo-language, `tools/i18n.py`, CI check, glossary, XAML pass, About credits. The Language row stays hidden while there are no translations (only English); pseudo-language behind `unlock.txt`. Tests: fallback, format errors, context keys, value / label round-trip.
2. **Wrap the whole UI by area**, one commit each (ships unnoticed, it's still English): first-run screen → Settings → Components rows and cogs → game page sections → dialogs and status messages → Spotlight / Tabs chrome / overlay. Mechanical work (sub-agents, one area each). Done = the pseudo-language shows no plain English outside names, FAQ and remote text.
3. **Docs**: `docs/translating.md` (the contributor steps below), README section, PR template for translations.
4. **Invite translators** in #68 (zh-CN, French) and Discord; PRs assessed as above. The Language row appears with the first merged language.

Rough size: foundation 1-2 days; wrapping a few thousand call sites is the bulk, spread over several releases.

## Open questions for RankFTW

- None left from the first round (restart only for a later change in Settings; manifest text English; FAQ English at first; credits in About).
