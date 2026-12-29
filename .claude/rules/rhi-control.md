---
paths:
  - "**/*ControlPipe*"
  - "**/*ControlCommands*"
  - "**/*ControlGameMatch*"
  - "**/MainWindow.Control*.cs"
  - "RHI.Cli/**"
  - "skills/rhi-cli/**"
---

<!-- Shared by Claude and Gemini: see AGENTS.md. Claude auto-loads this file for the paths above; Gemini reads it by topic. -->

# Control pipe & RHI.Cli

Scripts and AI agents drive a running RHI with `RHI.Cli.exe` (Nov 2026, issue
#187, plan `docs/cli-plan.md`).

## How it fits

- **Pipe** `RHI_Control_<user SID>` (`Services/ControlPipeServer.cs`, started in
  the MainWindow constructor when `Settings.ControlPipeEnabled` (default on;
  Settings › General › RHI.Cli (scripts and agents),
  `SettingsHandler.ControlPipe.cs`, under Controller support) is on, started /
  stopped by that row through `MainWindow.SetControlPipeEnabled`, stopped by the
  `control pipe` shutdown step): one JSON request line in, one reply line out,
  up to 4 connections. Format in `Services/ControlPipe.cs`, which RHI.Cli links:
  BCL types only, never app types.
- Keep the pipe name, handler and open instance count local to each listener. `Stop()` lets pending replies finish. Sharing a count across restarts can skip `FirstPipeInstance` on the next listener (PR #301 CI failure).
- **Requests run on the UI thread** (`MainWindow.Control.cs`,
  `UiDispatch.InvokeAsync`) through the helpers backup restore and Tune use:
  `InstallForTuneAsync`, `UninstallForTune`, `IsComponentInstalled`,
  `FlushDispatcherAsync`, `RefreshAfterTune`. **Never copy install logic into
  the control code**: the pipe follows the buttons because it calls the same
  code.
- **Rules and replies** in `Services/ControlCommands.cs` (`FindGame`,
  `ParseComponent`, `Refusal`, `*Result`) and `ControlErrors` (one method per
  error). No UI there, so it's unit-tested (`ControlCommandsTests`,
  `ControlPipeTests`, `CliTests`, `ControlSettingsTests`).
- **What requests can name** comes from RHI's own lists
  (`Services/ControlTargets.cs`): the components `UninstallForTune` can
  remove (ReShade, RenoDX, Luma, ReLimiter, Display Commander, OptiScaler, RE
  Framework, DOF Fix) and
  every `TuneExtraIds.All` Extra. Reply names are the labels in kebab case
  (`BackupComponents.Label`, `DetailPanelBuilder.TuneExtraLabel`); a name
  matches the label or RHI's id after dropping case and anything that isn't a
  letter or digit, so `universal-mfg-unlocker`, `UniversalMfg` and
  `universal_mfg` are the same. A test fails if two targets share an alias.
  `describe` returns the list, so RHI.Cli and the skill hold no names. DXVK is
  an Extra (its row can remove it); RE Framework / DOF Fix installs are refused
  for games they aren't for (`Refusal`). A new Extra in `TuneExtraIds.All` is reachable with no
  change here; a new component needs a remove path in `UninstallForTune` first.
- **Neural Rendering** (issue #215, Dec 2026) is target `neural-rendering`
  (`ControlTargets.Kind.NeuralRendering`): `status` has a `neuralRendering`
  block (`ControlCommands.NrState` / `NrResult`, built by
  `MainWindow.NrStateAsync`: `DetectInstalledNrMethod`, Uplift's marker
  version and its own `GITC-Uplift
vngx_dlssnr.dll` version, `NrMethodBlocked`
  per method), `list` adds the name to `installed`. Install / uninstall go
  through Tune's `InstallNrForTuneAsync` / `RemoveNrForTuneAsync`; options
  `method` (default = the section's shown method), `addon-version`,
  `nr-dll-version`; a different installed method is removed first (`replaced`).
  Method names = `NrMethodLabel` in kebab case (`describe` ›
  `neuralRenderingMethods`). Refused in bulk commands. Neural Sliders is its own
  target (`Kind.NeuralSliders`, also not in bulk): needs an installed method,
  `NeuralSlidersService` install / uninstall.
- **Experimental items** (19 Dec 2026): `Kind.Experimental`, so far only `reflex2warp`
  (`MainWindow.Control.Experimental.cs`, over the row's own view model methods);
  `status` lists them in `experimental[]`, its ini is in `component-config`.
  Refused in bulk commands. URTI and FrameWarp aren't reachable yet.
- **Game setup commands** (Dec 2026), all per game unless noted, routed by
  `RunSettingsGameControlRequestAsync` (`MainWindow.Control.Library.cs`, which
  also has the shared `FindControlGameAsync` / `RunGatedControlChangeAsync`):
  `refresh` (`--full` with a game = Shift + Refresh, that game only),
  `game-remove`, `game-uninstall` (replies once the store's uninstall
  has started; always needs `force`), `game-set-folder`, `game-reset-folder`,
  `game-overrides`, `game-size`, `game-times` (Library); `game-notes`,
  `game-info` (`what` = activity / changes / news / about, what Spotlight's
  cards show; `.Control.GameInfo.cs`); `custom-dll-*`, `component-config`
  (`.Control.Files.cs`); `optiscaler-settings` (`.Control.OptiScaler.cs`);
  `reshade-settings`, `reshade-write-all` (all games), `addons`
  (`.Control.ReShade.cs`). No options = read only. Parsing in
  `ControlCommands.Settings.cs`; MCP tools in `McpServer.GameSetup.cs`. They
  validate every option first, and a question the ⚙ would ask comes back as
  `needs_confirmation`: pass answers into the shared methods
  (`RsChannelPick`, `InstallDofFixAsync(confirmVac: false)`), never let them
  open a dialog.
- **Tune, displays and tools** (Dec 2026), same routing: `tune-list`,
  `tune-options`, `tune-preset`, `tune`, `untune` (`.Control.Tune.cs`, over
  `PlanTuneAsync` / `RunTunePlanAsync(ask: false)` / `RunUntuneAsync` in
  `MainWindow.Tune.cs`, which hold no dialogs; an Extra's own install prompt can
  still show); `display-mode-edit` / `-custom` / `-options`, `display-layout`,
  `monitors` (`.Control.Display.cs`); `gyro4all`, `shaders-remove`,
  `app-update`, `cache-clear`, `zerohook`, `ultraplus-manager`
  (`.Control.Tools.cs`); MFG count / max / target and the profile reset of
  `driver-settings` (`.Control.Driver.cs`). Rules in
  `ControlCommands.Presets.cs`; RHI.Cli in `PipeCommand.Tools.cs` /
  `McpServer.Tools.cs`. Purging files = `Services/StagingCleanup.cs`, shared
  with the Settings buttons.
- **DLL renames** (OptiScaler `ApplyOsDllName`, ReShade `ApplyRsDllName`): since
  2.9.7.2 a file at the new name is backed up as `.original` and a name another
  RHI component uses is refused with a message. The control code still refuses
  any name that's already in the folder, because it can't ask.
- **`check-updates` always checks** (no cooldown), so a script polling it can use
  up GitHub's 60 requests an hour without a token. `update` for one Vulkan game
  follows every Vulkan game's exclusions and channel (shared layer).
- **Per-game changes act on the request's card**: `FindCard(card, name)` in the
  `*Shared.cs` partials, never a lookup by name alone (with the same game in two
  stores it changed the other copy; fixed Dec 2026).
- **Extras** go through Tune's Extras API: `TuneExtraBlocked` (UI thread),
  `TuneExtraInstalled` (file checks, in `Task.Run`), `TuneExtraResolveOption`
  (the row's default DLL name), `InstallExtraForTuneAsync` /
  `UninstallExtraForTuneAsync` (the rows' own code, prompts included, name
  pickers left out). Extras have no update flag: installing one that's in the
  game reinstalls RHI's newest staged build (`reinstalled: true`).
- Card statuses land one dispatcher pass after an install's await:
  `FlushDispatcherAsync` before `IsComponentInstalled` (same as Tune).
- One change at a time (`_controlGate`, a second gets `busy`; `ping` shows
  `busyWith`); refused while Tune runs for the game or the card is installing.
  `_tuneBusyGames` holds `MainViewModel.DisplayModeKey(card)` ("Name|Store"),
  not the bare name: a name lookup never matched (found by review, Nov 2026).
- **Loading** = `IsLoading || IsBackgroundScanning`, like backup restore:
  `IsLoading` turns false after the cache phase, before the store scan, so
  `list` would miss games.
- **Install of an installed, current component runs nothing**
  (`changed: false`): a reinstall whose warning dialog was cancelled would
  otherwise read as success. With an update available it runs, and `failed` if
  status / version / file didn't change. Folder checks run in `Task.Run` (a
  sleeping drive must not freeze the window).
- Refusals mirror what the button guards with its own dialog: missing folder,
  RTX HDR / Auto HDR, the Luma + RenoDX warning (unless dismissed in RHI), no
  downloadable mod; ReShade that came with Luma isn't removed on its own. Vulkan
  ReShade removal goes through `UninstallVulkanReShadeCommand` (per-game files
  only, like the remove button).
- Dialogs the install flows show appear in the window while the request waits;
  the request never answers them.

## Pipe security

- DACL: the user (`BUILTIN\Administrators` when RHI is elevated, so only
  elevated clients reach Admin Mode RHI) gets `ReadWrite | CreateNewInstance`;
  NETWORK is denied.
- **Owner = `WindowsIdentity.GetCurrent().Owner`** (the token's default owner),
  not `.User`: RHI.Cli connects with `PipeOptions.CurrentUserOnly`, and the .NET
  runtime compares the pipe owner with the client's `.Owner`, which is
  BUILTIN\Administrators for an elevated admin. With the user as owner, Admin
  Mode could never be driven (found by review, Nov 2026). It also means a
  non-elevated process can't rewrite the elevated pipe's DACL.
- **Never join someone else's pipe**: with no instance open, RHI creates the
  pipe with `PipeOptions.FirstPipeInstance` (a process that created
  `RHI_Control_<SID>` first would otherwise set the DACL RHI's instances get),
  and every instance's owner is checked.
- **Reply writes have their own timeout** (the pipe has no write buffer): a
  client that connects and never reads can't hold an instance, and replies still
  go out while RHI closes.
- **`CreateNewInstance` is required**: without it every pipe instance after the
  first throws "Access to the path is denied" and requests are served one at a
  time (found Nov 2026). Don't copy the hand-off pipe's WorldSid rule: this pipe
  installs DLLs.

- **DLSS Quick Apply** has one implementation, `Services/DlssQuickApply.cs`, for the
  buttons and `dlss-quick-apply` (Dec 2026: the control code had its own copy, which
  overwrote DLSS 1.x and skipped Custom, Streamline and NVIDIA Override). A new
  default goes there.

## Changing it

- **Every new feature or setting gets CLI / MCP support in the same change**
  (user rule, 10 Dec 2026; Background FPS shipped in 2.9.6.8 without it).
  Usually that's options on an existing command: a per-game driver setting goes
  on `driver-settings`, a global setting on `settings-set` (and shows in
  `settings-get`). Touch all of these: parsing in `ControlCommands` (`TryParse*`,
  unit-tested), the handler in `MainWindow.Control*.cs` (NVAPI / file work in
  `Task.Run`, never on the UI thread; validate everything before changing
  anything), the flag in `PipeCommand.cs`'s option list, the key list and tool
  schema in `McpServer.cs`, `Program.cs` help, `SKILL.md`, tests in
  `CliExpandedTests`, and the patch note. New options on an existing command
  don't bump `ProtocolVersion`.
- **Another component**: give it a remove path in `UninstallForTune`, add its id
  to `ControlTargets`' `RemovableComponents`, and add any button-only checks to
  `ControlCommands.Refusal` with tests.
- **Another command**: route it in `RunControlRequestAsync`, rules and JSON in
  `ControlCommands`, arguments in `RHI.Cli/PipeCommand.cs`, then the skill. A
  change to the request / reply shape bumps `ControlPipe.ProtocolVersion`.
- **Version**: RHI.Cli's csproj reads `AssemblyVersion` and `RhiBeta` from
  `RenoDXCommander.csproj`; never set a version in `RHI.Cli.csproj`. `ping`
  warns when RHI.Cli and RHI differ.
- **Skill**: `skills/rhi-cli/SKILL.md` is embedded in RHI.Cli (`LogicalName`
  `SKILL.md`). `RHI.Cli skill --install` writes it to `~/.agents/skills` plus
  Claude Code / Copilot / Cursor and stamps `metadata.rhi-version` /
  `metadata.rhi-cli` (version, full path): keep both keys in its front matter.
  `skill --uninstall` removes only files whose front matter says
  `name: rhi-cli`. Commands or exit codes changed = update the skill.
- **Shipping**: `publish.bat` builds RHI.Cli and copies + checks `RHI.Cli.exe`,
  `.dll`, `.runtimeconfig.json`.
- **Tests**: the test project references RHI.Cli with `Aliases="cli"` (both
  assemblies compile `ControlPipe.cs`): `extern alias cli;` in test files that
  use it.

## Safe mode (Dec 2026)
- `launch "<game>" --safe-mode` (MCP `rhi_launch_game` `safe_mode`), `game mods-back "<game>"` (`rhi_game_config` action `mods-back`), `safeMode` in `status`. While a game is in safe mode, only commands in `ControlCommands.WorksInSafeMode` run for it or for every game; requests for another game go ahead. A new read-only command belongs in that list.
