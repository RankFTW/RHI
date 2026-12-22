# RHI — ReShade HDR Installer: shared instructions for AI assistants

**This is the single source of truth for every AI assistant working in this repo (Claude Code and Gemini).** `.claude/CLAUDE.md` and `GEMINI.md` only import this file and add notes about their own tool. Put shared rules, knowledge and decisions here or in the files listed under "Where knowledge lives", never only in one tool's private memory, so both assistants work from the same facts.

WinUI 3 desktop app (.NET 10, C#, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection) that detects a user's game library across 8 storefronts and installs/manages ReShade, RenoDX/Luma HDR mods, DLSS/Streamline DLLs, OptiScaler, ReLimiter/Display Commander, RE Framework, DXVK and NVIDIA driver profiles. Single developer (RankFTW), frequent releases, large Discord/Nexus user base. The project folder is still named `RenoDXCommander` (old name); the shipped exe is `RHI.exe`.

## Where knowledge lives

| File | What | When to read |
|---|---|---|
| `AGENTS.md` (this file) | Core rules, workflow, user's working preferences | Always |
| `docs/agents/decisions.md` | The user's standing decisions on features and plans (what was decided, why, what not to re-propose) | Before working on a feature listed there; add to it when the user decides something durable |
| `.claude/rules/rhi-*.md` | Topic knowledge (table below). Claude Code auto-loads them by file path; **Gemini must read the matching one itself** before working in that area. The `paths:` front matter is Claude-only; ignore it | Before changing code in that area |
| `docs/agents/rhi-knowledge.md` | Large (~280 KB) history of architecture decisions, past bugs and fixes, pitfalls. Too big to load whole | **Before changing a feature, grep it for the feature/class name** (`grep -n "^##" docs/agents/rhi-knowledge.md` lists sections). Many bugs there were already fixed once; don't reintroduce them. Where it conflicts with this file, this file wins |
| `docs/specs/<feature>/` | Requirements/design/tasks of past features | When reworking that feature |
| `docs/PLAN.md` | The master plan and maintenance backlog | Tick items off as they're done |

Topic files in `.claude/rules/`:

| File | Area |
|---|---|
| `rhi-ui.md` | Detail panel, MainWindow, builders, flyouts, dialogs, cogs, layouts, Tune presets |
| `rhi-install.md` | Install / update / orchestration, Update All, folder migration, mod packages |
| `rhi-reshade.md` | ReShade, AuxInstall, Vulkan layer, shaders, add-ons |
| `rhi-dlss-nvidia.md` | DLSS, Streamline, DLSS presets, NVIDIA profiles |
| `rhi-dxvk.md` | DXVK variants and installs |
| `rhi-manifest.md` | `manifest-v2.json` (live) / `manifest.json` (frozen) |
| `rhi-control.md` | Control pipe, RHI.Cli, MCP tools |

When you learn something durable (a pitfall, a pattern, a root cause), add it to the matching topic file or the knowledge doc; a user decision goes in `docs/agents/decisions.md`; a new core rule goes here. Keep CRLF line endings in all of these.

## Build & publish rule

**After every code change, run `publish.bat`.** That is the build the user actually runs (`C:\Users\Mark\OneDrive\Documents\RDXC\Publish\RHI\RHI.exe`); plain `dotnet build` output is not the running app.

```
& "g:\RDXC\publish.bat"                                                          # build + deploy (Release, win-x64, single file)
dotnet build RenoDXCommander/RenoDXCommander.csproj -p:Platform=x64 -v q         # quick compile check
dotnet test  RenoDXCommander.Tests/RenoDXCommander.Tests.csproj -p:Platform=x64  # tests (xUnit + FsCheck)
```

- **Close RHI yourself first; never ask the user to.** `publish.bat` force-closes RHI, but not when RHI runs as admin (the publish then fails with `UnauthorizedAccessException ... RHI.exe is denied`, or prints nothing while "Build succeeded" still appears). Before publishing: if `Get-Process RHI` finds it, create `%LocalAppData%\RHI\rhi_shutdown_requested` (RHI polls it every 2 s and closes itself, even elevated) and wait for the process to exit. After publishing, confirm the published `RHI.exe` has a new LastWriteTime, then **reopen RHI** (`Start-Process` on that exe; Admin Mode relaunches itself elevated).
- Run `publish.bat` from `g:\RDXC` (relative paths; from `RenoDXCommander\` it fails with MSB1009). It exits with code 1 when the build fails.
- Always use platform x64. Never add `--no-restore` to the publish step.
- Loose files next to the exe (ini templates, 7z, icons, patch notes, ClrMD DLL) are published by `RenoDXCommander.csproj`: every root `*.ini` and `Assets\icons\*.ico/*.png` is picked up automatically. **Any other new file the app reads from its install folder must be added to the csproj** (ini/conf/json templates as `None`, not `Content`: the WinAppSDK PRI step chokes on names like `OptiScaler.amd-dlss.ini`), and to the `MISSING` check list in `publish.bat` and CI's publish check. `publish.bat` itself only builds, adds RHI.DropHelper / RHI.Cli and checks.
- `"RHI Setup.iss"` is the Inno Setup installer script.
- **XAML constraint**: don't add new named elements (`x:Name`) or new controls to `MainWindow.xaml` unless unavoidable. The publish pipeline has generated duplicate `MainWindow.g.i.cs` (CS0102). Build new UI in C# (see `SettingsHandler.cs`). Adding `x:Name` to an existing element is safe.
- The test project's `Microsoft.WindowsAppSDK` version must match the app's (currently 2.5.1), or restore fails with NU1605.
- The app has about 40 build warnings (39 nullable, 27 Nov 2026). Don't add new ones.

## Git, versions, releases, patch notes

- Single developer, pushes straight to `main`. **Always ask before committing or pushing** (exception: when the user asks for a release, pushing is part of it).
- **Never bump the version on your own initiative** (`AssemblyVersion`/`FileVersion` in `RenoDXCommander.csproj`; `RhiBeta` = beta number, empty = a release). **But when the user asks for a beta or release, do every step yourself**: bump the version, set `RhiBeta`, rename the patch-notes heading, run `tools/release-beta.ps1`, commit and push. Don't hand the user a to-do list ("I don't do anything myself, you do it all").
- **VirusTotal link = check it, not approval.** When the user sends a VirusTotal link for a build, read the results (or ask which engines flagged it) first. Wait for an explicit "release it" (v2.9.6.5 had failed on Kaspersky).
- **Betas** go to the release-only repo RankFTW/rhi-beta via `tools/release-beta.ps1`; a beta keeps the release's number (2.9.5.0 + `RhiBeta` 1 = "2.9.5 beta 1"), and a 4th number is a real hotfix version. See `docs/beta-channel.md`.
- Commit subjects: short, prefixed: `Fix:`, `Feat:`, `Changes:`, `Manifest:`, `DLSS manifest:`, `MOTD:`, `Release vX.Y.Z`.
- Remotes: `origin` = RankFTW/RHI (formerly RankFTW/RenoDXChecker). `lazorr410` is a contributor fork; never push there. RankFTW/ReLimiter is handled by Lazorr: changes go in as a PR from a branch only when the user asks; never push to its `main`, bump its version or merge (the local copy `G:\ReLimiter\ReLimiter` may be changed and built freely).
- **Never `git stash`, `git checkout -- <file>` or anything else that rewrites the working tree while another agent (a sub-agent or the other assistant) may be editing files.** To push only some files, commit just those and push. Changes in the tree you didn't make may be someone else's work in progress: leave them alone and don't commit them.

**Patch notes (`RenoDXCommander/RHI_PatchNotes.md`) are updated in the same turn as the change, without being asked**, for every bug fix, feature, UI change and manifest change.
- **Check the newest version hasn't shipped yet** (once per session, before the first edit): `gh release list -R RankFTW/RHI --limit 3`. If it shipped, add a new `## vX.Y.Z Beta` section above it; a released section stays exactly as shipped.
- **During a numbered beta series** ("## v2.9.2 Beta 3"), `RHI_PatchNotes.md` holds the whole beta's notes and `docs/release-notes/vX.Y.Z-beta-N.md` lists only the changes since the previous beta: add every new note to both. **Fixes to features new in this version go only in the beta-N file**, not in `RHI_PatchNotes.md`.
- Sections: `### New` (genuinely new features; drop the section if nothing qualifies), `### Changes` (improvements to existing features), `### Bug Fixes`, `### Maintenance` (internal/infrastructure), `### Manifest Updates`; topic headings (e.g. Spotlight) where earlier versions used them.
- **One bold-titled entry per feature or change**, ordered by importance to users (not by what was built last); RHI.Cli and maintenance go last. Look at earlier versions for the style.
- Don't list fixes for features introduced in the same version.
- No teaser language ("groundwork for…", "prepares for…").
- Internal changes are framed as bug fixes ("Fixed X showing incorrectly") unless users will notice and appreciate them.

## Live data files — pushing to `main` is a deploy

The running app fetches these from GitHub `main` for every user:

| File | Purpose |
|---|---|
| `manifest-v2.json` | **The one RHI 2.9.7+ reads; every manifest fix goes here.** Blacklist, name mappings, per-game overrides, install warnings, addon packs, feature flags. Field reference: `docs/manifest-field-reference.md` and `.claude/rules/rhi-manifest.md` |
| `manifest.json` | The same for 2.9.6 and older. Frozen: no new entries (a fix put only here never reaches current users, issue #251) |
| `dlss_manifest.json` | DLSS / DLSSD / DLSSG / Streamline / NR versions and download URLs |
| `optiscaler_presets.json` | Recommended presets in the OptiScaler cog. Built-in copies in `OsPresetService.BuiltInPresets`: keep them in sync |
| `motd.md` | Message of the day |
| `database/pcgw_data.json` | PCGamingWiki data (~5 MB). Regenerated by `tools/PCGW-Editor`; never hand-edit |
| `database/time_to_beat.json` | Spotlight's Time to beat card (IGDB). Rewritten weekly by the `time-to-beat.yml` workflow; never hand-edit |

- Before committing, run `python tools/check-manifest.py` (valid JSON, duplicate keys, case collisions). A GitHub Action runs it on push too. Make targeted edits; never reformat or re-sort. Keep CRLF line endings (`sed -i` strips them; check `git diff --stat` shows only your lines).
- No duplicate keys, and **no keys that differ only by case in the fields `ManifestService.Normalize()` makes case-insensitive**: it throws and the app silently falls back to the stale cached manifest. Other fields (e.g. `engineHintOverrides`, `pdUpscalerGames`) are looked up exactly, so they may need both spellings of a name.
- Game names must match the detected name exactly (Ubisoft uses folder names, e.g. `Watch_Dogs2`).

**"Push manifest" workflow**: (0) `python tools/check-manifest.py`; (1) `git diff manifest-v2.json`; (2) pick out user-facing changes; (3) add them to the current version's `### Manifest Updates` in `RHI_PatchNotes.md` (skip housekeeping like re-ordering or trailing commas); (4) commit and push `manifest-v2.json` and `RHI_PatchNotes.md` together (still ask first).

Other databases (`RenoDXdb*.json`, `engine-files/`) live in the separate `RankFTW/rhi-repo` repository.

## Debugging approach

- **Logs first.** When asked to check logs: copy them into the workspace, find the newest session log, and search it for the thing the user is reporting before reading any code:
  ```powershell
  Copy-Item "$env:LOCALAPPDATA\RHI\Logs\*" "g:\RDXC\Logs\" -Force
  Get-ChildItem "g:\RDXC\Logs\session_*.txt" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
  ```
  A 404, permission error or "Failed"/"Skipping" line is often the whole answer. Crash reports (`crash_*.txt`) include a stack trace plus recent activity. `Logs/<username>/` folders are logs sent by users.
- Don't assume the root cause; gather evidence. **Ask clarifying questions before extensive debugging changes.** One change at a time; ask the user to test and share logs.
- UI freeze investigation: see the "UI Freeze Investigation" section of `docs/agents/rhi-knowledge.md` before touching locks, layouts, panel code or NVAPI reads.

## Code layout (`RenoDXCommander/`)

- `Services/`: all real work. Big services are partial classes (`OptiScalerService.Install.cs`, `.Staging.cs`, …). Most have an `I*` interface registered in DI in `App.xaml.cs`. A service resolved with `App.Services.GetRequiredService` must be registered there (`ServiceRegistrationTests` checks it).
- `ViewModels/`: `MainViewModel.*.cs` (Init, Install, Update, Settings, Dxvk, GameMatching, BuildCards, CacheLoad, BackgroundScan…) and `GameCardViewModel.*.cs` (one per feature).
- `Models/`: data records/enums, including persisted install records (`*InstalledRecord.cs`) and `GameKey`.
- `MainWindow.xaml` + `MainWindow.*.cs`: window and event handlers.
- `DetailPanelBuilder.*.cs`, `*PopupHelper.cs`, `*Dialog.cs`: **UI is built in C# code, not XAML templates.** There's one overrides builder (`DetailPanelBuilder`). There is one layout (Detail; Compact view was removed): game list + detail panel with 7 collapsible, reorderable sections (see `.claude/rules/rhi-ui.md`).
- Root `.ini` files: templates shipped beside the exe.

Other: `RenoDXCommander.Tests/` (xUnit + FsCheck; main file `CoreLogicTests.cs`), `RHI.DropHelper/` (non-elevated drag-drop helper for admin mode), `RHI.Cli/` (command-line client for scripts and agents; see `.claude/rules/rhi-control.md`), `skills/rhi-cli/` (skill describing RHI.Cli for agents), `tools/` (ManifestEditor, PCGW-Editor, RenoDXdb-Editor, RHI-Stats, scripts; `tools/game-db/` = community DB + merge scripts), `docs/` (guides, research, handovers, `agents/`, `specs/`). Gitignored reference copies: `Luma/`, `OptiScaler-DLSSNR-v*/`, `nvidiaProfileInspector-master/`.

## Conventions

**Code style**
- Log significant operations with `CrashReporter.Log("[ClassName.MethodName] …")`.
- `StringComparison.OrdinalIgnoreCase` for all game-name and path comparisons. Normalize `/` to `\` before comparing paths.
- UI updates via `DispatcherQueue?.TryEnqueue(() => …)`. Never block the UI thread on NVAPI or file/HTTP work; use `await Task.Run(...)`.
- Settings persist via `SaveNameMappings()` after every change (it debounces 250 ms so bursts of changes write once; don't add other deferred or batched saves). Boolean settings persist both states explicitly.
- Use the shared DI `HttpClient`. Use `Path.GetDirectoryName(Environment.ProcessPath)`, not `AppContext.BaseDirectory` (wrong for single-file publish).
- Background work respects `_window.LifetimeToken` / `IsShuttingDown`. Progress dialogs use `DialogCoordinator` (`ShowProgressAsync` + `await using`).
- Don't add empty `catch {}`. Catch specific exceptions and log them. Avoid new `async void` except UI event handlers, and wrap those in try/catch.
- File splits: `FileName.SectionName.cs` partials; target no source file over 50 KB.

**Naming**: internal string values are PascalCase without spaces (`"LiliumHdr"`); display labels are human-readable (`"Lilium HDR"`); fields `_camelCase`.

**UI look and feel (user preferences)**
- No new emojis in UI text (existing ⚙ 📋 ⚡ stay). Plain text for new UI.
- **No decorative icons**: no icon tiles beside dialog titles, no glyphs on buttons or callouts unless the user asks or the existing UI already had one. Restyling changes colours, layout, spacing and cards only.
- **Keep rich UI when restyling**: summary grids, sliders, multi-line status and info buttons are carried over (restyled to match), never flattened into "label | value" rows. Check every control off a list before and after a reorganisation so nothing is dropped.
- **Dense cog sections stay compact**: normal settings use `CogDialog.AddRow`/`AddCombo` (one per row with help text), but dense toggle lists (RenoDX Compatibility, the OptiScaler cog) keep a two-per-row grid with tooltips (`AddRdxCompactGrid` in `MainWindow.Events.Components.Rdx.cs`). Ask before converting another dense section to one-per-row.

**Localization**
- **UI text goes through `L()`** (translations, `Services/Localization.cs`; translator guide `docs/translating.md`): `L("Install")`, values as placeholders `L("Installed {0} in {1}", name, game)` (never `L($"...")` or `L("a" + x)`), `Plural(n, "1 game", "{0} games")`, `Lc("context", "Off")` for a word that needs two translations. Logs, Copy Report, settings keys, internal values, game / mod names and manifest text are never wrapped. A shown string that's also compared as a value keeps its English value and is translated only where displayed. `using static RenoDXCommander.Services.Localization;` at the top of the file. `tools/i18n.py check` runs in CI.
- **Translations stay current in the same turn, without being asked**: whenever UI text is added or changed, `en.json` / `STATUS.md` are regenerated (`publish.bat` runs `python tools/i18n.py extract` first and prints the German count) and every string `python tools/i18n.py missing <code>` lists is translated for the three languages we maintain ourselves: `de.json` (informal "du"), `sco.json` (light Scots on English: "cuidnae", "isnae", "didnae", "disnae", "wi'", "ye", "noo", "sae", "tae", "fae", "ain", "aw", "ither") and `mt.json` (Maltese; style and word list in `docs/translation-style-mt.md`, add recurring words there). Product and setting names stay unchanged (`Languages/glossary.txt`), then `tools/i18n.py check` passes. Add new keys at the end of each file, keeping CRLF; never use `i18n.py sync` on them (re-sorts the whole file). Commit `en.json`, `STATUS.md` and the three files with the code change. The other languages (fr, ru, zh-CN, pt-BR, …) are community translations: leave them to their translators. If people contribute to Maltese, keep their wording and still fill in what's missing.
- **Adding a new language** (a translator's PR or a new file): the file must be `Languages/<code>.json` (rename it if the PR left off `.json`), **and its code must be added to `"languages"` in `manifest.json`**. RHI only downloads listed codes, so a file that's on main but not listed never reaches existing installs (pt-BR, 8 Dec 2026). Then run `tools/i18n.py extract` + `check`, add it to the README translations table, the Detailed Guide's Language section and the Nexus readme, and add a patch note. A translated Detailed Guide goes in `docs/guide/<code>.md` and its code in `GuideLinks.Translated` (Help → Guide opens it). After pushing, confirm with `curl` that raw.githubusercontent.com serves the manifest with the code and the `.json` file (HTTP 200). A new language shows in RHI after two restarts: one to download, one to list it.

**New features reach RHI.Cli and MCP in the same turn, without being asked**: when a feature, setting or option is added or changed (per game or global), also add it to the control pipe, RHI.Cli and the MCP tools, plus the help text, `skills/rhi-cli/SKILL.md`, tests and the patch note. Skip only UI-only things (layout, looks) and say so. How: "Changing it" in `.claude/rules/rhi-control.md`. Example: Background FPS shipped in 2.9.6.8 without it and had to be added afterwards.

**Per-game override (all 10 steps)**: (1) field in `GameNameService.cs`; (2) public accessor; (3) `LoadNameMappings()`/`SaveNameMappings()`; (4) `RenameGame()` migration (`rename.MoveKeys` for composite keys, `rename.MoveName` for name-only); (5) `IGameNameService.cs`; (6) expose in `MainViewModel.cs`; (7) Get/Set/Resolve in `MainViewModel.Settings.cs`; (8) UI in the matching ⚙ (game settings ⚙ or the component's ⚙; logic in a `DetailPanelBuilder.Overrides.*Shared.cs` partial; the Game Overrides section was removed in 2.9.6.3); (9) `DetailPanelBuilder.ResetGameSettingsAsync`; (10) `GameReportEncoder.cs`.

**Composite keys**: per-store settings use `"GameName|Store"` via `GameKey.FromCard(name, source).ToKey()` / `GameKey.From(name, store).ToKey()`, with an optional `string store = ""` parameter on Get/Set methods. Legacy keys migrate by appending `|`. Name-only exceptions: wiki exclusions, UE-Extended opt-in/out, RTX HDR.

**Staging new downloadable variants**: separate staging folder and `version.txt` per variant; only the globally selected variant downloads at startup; others on demand; `EnsureStagingAsync()` is a no-op when valid and no update.

**Shader/addon modes**: shader `"Global"|"Custom"|"Select"|"Off"`; addon `"Global"|"Select"|"Off"`; both disabled under the "No Addons" RS channel (`card.UseNormalReShade`).

**Dual init paths**: logic that must run on launch and on Refresh goes in both `RunBackgroundScanAndMergeAsync` and the full-scan path of `InitializeAsync` (Refresh uses `InitializeAsync(forceRescan: true)`). Anything `BuildCards` sets from the manifest must also be set in `CacheLoad` (using `cachedManifest`, not `_manifest`).

## Safety rules for writing into game folders

This app writes DLLs and ini files into users' game installs; mistakes break games.
- Back up before overwriting. For components that may or may not replace an existing file, use the **`.original` sentinel pattern** (non-empty = restore on uninstall; 0-byte = RHI-owned, delete; absent = leave alone). See `docs/agents/rhi-knowledge.md`.
- OptiScaler: `BackupOriginalIfExists` before every root-file copy in `InstallAsync`.
- Never write into `C:\Program Files\WindowsApps\...` (Game Pass, access-denied). Detect and tell the user. WindowsApps paths change version segments on game update; don't rely on exact stored paths.
- `C:\ProgramData\ReShade\` needs admin: use `CopyFileWithElevation()`.
- Check folder exists/writable before copying; surface failures instead of throwing. Expect `UnauthorizedAccessException` on restrictive ACLs.
- Respect the foreign-DLL warning (DXVK, Special K, ENB) and `RsIniLockedGames` (any new "apply to all" reshade.ini loop must check `GetKeepRsIniUpdated`).
- Never overwrite user-edited ini templates. Update All must not override a user's explicit per-game toggles.
- After deploying DLSS/Streamline files, call `_dlssStreamlineService.RecordDlssFound(gameName)` so the skip cache doesn't hide them.
- Any relative path that comes from an archive entry, a saved record or remote data (manifest, wiki) must go through `FileHelper.SafeCombine(baseDir, rel)` (returns null if it escapes `baseDir`), never plain `Path.Combine`. `ZipFile.ExtractToDirectory` is already safe.
- Never put the GitHub token in `HttpClient.DefaultRequestHeaders` or add it per request: `GitHubTokenHandler` (wrapping the shared client) attaches it to `api.github.com` only (download hosts return 404 for a token they don't accept). Set it via `GitHubAuthService.ApplyTokenToHttpClient`.
- **Install full mod packages**: when RHI installs a third-party mod, deploy every runtime file the archive ships (skip only readmes, docs and build metadata) and track all of it for uninstall/updates. Follow the mod's install docs exactly; if a part seems optional, say so and ask; never drop it by default ("it is there for a reason").

## Common pitfalls (more in `.claude/rules/` and `docs/agents/rhi-knowledge.md`)

- GitHub API limit 60 req/hour: minimize calls, use ETag caching. `nightly.link` HEAD is unreliable; compare Content-Length.
- Vulkan games share global ReShade state: per-game overrides must propagate to all Vulkan games.
- `[RelayCommand]` doesn't support optional parameters.
- WinUI 3: an element can have only one parent (`COMException: No installed components were detected`); no nested ContentDialogs; `Button` has no `ToolTip` property (use `ToolTipService.SetToolTip`); use Win32 `GetOpenFileName`, not `FileOpenPicker`; use `Opacity` instead of `Visibility.Collapsed` to avoid layout jumps in fixed dialogs.
- To disable a row, dim only the install button and cog, never the row Grid (keeps Info clickable).
- `RequestReselect` is a no-op if the game is already selected: call `PopulateDetailPanel(card)` directly.
- `FindRecord()` returns a fresh object, not `card.*Record`: update both.
- On fresh installs `card.InstalledRecord` is null during post-install; use the local `record`.
- In static helpers, get hwnd from `xamlRoot`, never `GetRequiredService<MainWindow>()` (creates a new window).

## Working on plans and reviews

- When working through `docs/PLAN.md` (it absorbed the older review and code-health plans): re-verify an item against the code before fixing it; after the user confirms the test, tick it off (`[x]` + the fix commit's hash + a one-line note, or `[-]` + the reason) and commit the plan update with the work.
- Don't re-propose things the user declined; they're listed in `docs/agents/decisions.md`.

## Delegating to sub-agents

Delegate file splits, multi-file refactors (4+ files), and features touching model + service + UI + persistence. Don't delegate single-file edits, manifest changes or small bug fixes. Sub-agent prompts must include the goal, file paths, build command, these rules, and relevant code snippets. The lead session reviews each sub-agent's report and diff before building, testing and committing, and fixes the risky spots (text compared as values, logic changes) itself. One agent at a time unless the user asks for more. (Tool-specific details: `.claude/CLAUDE.md`, `GEMINI.md`.)

## Two assistants, one repo

- Claude Code and Gemini both work here, sometimes on the same day. Before starting, run `git status`: uncommitted changes you didn't make may be the other assistant's unfinished work. Don't revert, reformat or commit them; ask the user if they're in your way.
- Anything the other assistant needs to know goes in the shared files above, not in your own memory or chat.
- When rules change, edit this file (not `.claude/CLAUDE.md` or `GEMINI.md`, which only hold tool-specific notes).
