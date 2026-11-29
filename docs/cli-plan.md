# Command line for scripts and agents (plan, 28 Nov 2026)

Lets scripts and AI agents (Claude Code, Copilot) drive a running RHI: list
games, read one game's state, and install or remove components the way their
buttons do. Feature request: RankFTW/RHI#187.

Decisions (uvw, 28 Nov 2026):

- **Remote control of the running app.** RHI answers requests on a named pipe
  and runs them through its own code. Considered and left for later: a
  windowless mode (RHI.exe runs one request without a window; slow start,
  startup side effects, two writers if the window is open) and a desired-state
  file (good for a new PC, poor for an agent that checks and reacts). Rejected:
  a CLI that calls the installer services directly (it would copy the safety
  checks the UI wraps around them, and drift).
- **No copied install logic.** Requests use the helpers backup restore and Tune
  already use to install / remove a component the way its button does.
- **First version:** `ping`, `describe`, `list`, `status <game>`, `install` /
  `uninstall` for everything Tune can both install and remove: six components
  and every Extra in `TuneExtraIds.All`.
- **Names come from RHI's own lists and labels**, in kebab case, with any
  spelling accepted; RHI.Cli and the skill hold no list of names.
- **Separate small client, `RHI.Cli.exe`**, built and copied by `publish.bat`
  like `RHI.DropHelper.exe`. RHI.exe is a single-file GUI exe: slow to start for
  every call, and in a cmd window the prompt comes back before its output.
- **On by default, with a Settings switch to turn it off.**
- **The agent skill ships inside RHI.Cli** (`RHI.Cli skill --install`), in the
  standard `~/.agents/skills` folder plus the agents' own folders, stamped with
  RHI.Cli's version and path so an agent notices a stale skill.

---

## 1. Files

- `Services/ControlPipe.cs`: request / reply records, error codes, pipe name,
  JSON settings. BCL types only; `RHI.Cli` links this file, so both sides share
  one definition.
- `Services/ControlPipeServer.cs`: the listener (security, one request line in,
  one reply line out). Static, like `SingleInstanceService`.
- `Services/ControlGameMatch.cs`: finds the game a request names.
- `Services/ControlTargets.cs`: what a request can name, built from RHI's lists
  (see section 4).
- `Services/ControlCommands.cs`: what a request may do (game lookup, component,
  refusals) and the JSON replies; `ControlErrors` holds every error, one named
  method each. No UI, so it's unit-tested.
- `MainWindow.Control.cs`: only the UI-thread part: route the request, call the
  existing install / uninstall helpers, flush, reply. `SetControlPipeEnabled`
  starts or stops the pipe.
- `SettingsHandler.ControlPipe.cs`: the Off / On row "RHI.Cli (scripts and
  agents)" in Settings › General › Windows and Admin Mode, under Controller
  support (`Settings.ControlPipeEnabled`, default on, saved both ways). Off
  stops the pipe at once; RHI.Cli then reports `not_running` with a hint naming
  the setting.
- `RHI.Cli/`: the console client (`Program.cs` routing and output,
  `PipeCommand.cs` argument parsing, `Skill.cs` the agent skill).
- `skills/rhi-cli/SKILL.md`: the agent skill, embedded in RHI.Cli.
- Existing code touched: `MainWindow.xaml.cs` (start the server in the
  constructor when the setting is on, stop it as a shutdown step),
  `SettingsViewModel.cs` (the setting, loaded and saved),
  `SettingsHandler.Navigation.cs` (one call adding the row), `publish.bat`
  (build, copy, check the three files), `.gitignore`, the solution, the tests
  project (aliased RHI.Cli reference), `.claude/CLAUDE.md` (two pointers), the
  patch notes.
- Tests: `ControlPipeTests` (parsing, reply format, game matching, a real pipe
  round trip on a private pipe name, a second client while the first waits, an
  oversized request), `ControlCommandsTests` (refusals, game lookup, components,
  replies) and `CliTests` (argument parsing, the skill's version and path stamp,
  install through a junction). The tests reference RHI.Cli with `Aliases="cli"`,
  since both assemblies compile `ControlPipe.cs`.
- Rules for agents working on this code: `.claude/rules/rhi-control.md` (and its
  Kiro copy in `.kiro/steering/`).

## 2. Protocol

- Pipe `RHI_Control_<user SID>`, one per Windows account. Up to 4 connections at
  once.
- Each connection: one JSON line in, one JSON line out, then the client
  disconnects. Requests up to 64 KB, sent within 5 s.
- Request:
  `{"v":1,"command":"install","game":"Cyberpunk 2077","store":"Steam","component":"reshade"}`.
  `store` only when the name is in two stores.
- Reply: `{"v":1,"ok":true,"result":{...}}` or
  `{"v":1,"ok":false,"error":{"code","message","hint"}}`. Empty fields are left
  out.
- Another `v` gets `version_mismatch` before anything runs.
- Error codes: `usage`, `not_found` (hint lists close names), `ambiguous` (hint
  lists stores), `loading` (game list still building), `busy`, `refused`,
  `failed` (the action ran and didn't take; message is the card's own action
  message), `version_mismatch`, `internal`.

## 3. Security

- The pipe's DACL allows only this account (`ReadWrite`, plus
  `CreateNewInstance`, which RHI needs to open the second and later instances)
  and denies the NETWORK SID, so other users and remote machines can't connect.
- **Admin Mode:** when RHI runs elevated only `BUILTIN\Administrators` may
  connect, so only an elevated terminal can drive it. A normal program must not
  be able to make elevated RHI write into protected game folders. Any elevated
  admin account on the PC passes too; tying it to one account needs a mandatory
  integrity label, which `PipeSecurity` can't set.
- The owner is the token's default owner (`WindowsIdentity.Owner`): the user, or
  the Administrators group when elevated. `RHI.Cli` connects with
  `PipeOptions.CurrentUserOnly`, and .NET compares the pipe owner with the
  client's default owner, so the two must match. An elevated pipe owned by the
  group also can't have its DACL rewritten by a normal process.
- RHI never joins a pipe someone else created: with no instance open it creates
  the pipe with `PipeOptions.FirstPipeInstance`, and it checks every instance's
  owner. Otherwise a process that took the name first would set the DACL RHI's
  instances get.
- Each reply is written under a 5 s timeout of its own (the pipe has no write
  buffer), so clients that connect and never read can't hold every instance.
  Requests must arrive within 5 s.
- The existing single-instance hand-off pipe (`RenoDXCommander_AddonPipe`) still
  allows Everyone. It isn't changed here.

## 4. Commands

- `ping`: app, version, pid, whether the list is still loading, game count, and
  `busyWith` while a change runs. Works while loading. Loading means
  `IsLoading || IsBackgroundScanning`, as for backup restore: the cached cards
  show before the store scan finds every game.
- `describe`: every target with its name, label, kind and spellings, plus the
  status-only components. Works while loading. RHI.Cli's `describe` adds its
  commands and exit codes, and says "start RHI" when nothing answers.
- `list`: every card (hidden ones too, flagged): name, store, install folder,
  names of installed components and extras.
- `status <game>`: folder (and whether it exists), bitness, graphics API,
  engine, running, hidden, whether a RenoDX mod is available / external / none,
  every component with installed, update available, version and file
  (`changeable: false` on RE Framework and DOF Fix), and every extra with
  installed and, when it can't go in, `blocked`.
- `install <component> <game>`: `InstallForTuneAsync` (the button flow; for
  ReShade and RenoDX that's `InstallForRestoreAsync`, the same calls as the
  buttons), then `FlushDispatcherAsync` (card statuses land one dispatcher pass
  later), then `IsComponentInstalled` decides the reply. `RefreshAfterTune`
  saves the library and redraws the page if the game is shown. A component
  that's installed and current isn't reinstalled: the reply says
  `changed: false`. With an update available it runs, and replies `failed` when
  status, version and file didn't change (a cancelled warning returns quietly).
- `uninstall <component> <game>`: `UninstallForTune` (Vulkan ReShade:
  `UninstallVulkanReShadeCommand`, per-game files only, as the remove button
  does), then the same flush and check. Already removed = `changed: false`.
- Folder checks run in `Task.Run`, and a card replaced by a Refresh during the
  request is looked up again before the reply.
- **What can be named** (`ControlTargets`): the six components
  `UninstallForTune` can remove (ReShade, RenoDX, Luma, ReLimiter, Display
  Commander, OptiScaler; `InstallForTuneAsync` installs all of them) and every
  Extra in `TuneExtraIds.All`. That component list is the one list RHI didn't
  have; it names existing `BackupComponents` constants. DXVK is reached as an
  Extra (its row can remove it). RE Framework and DOF Fix have no remove path
  there, so they're status-only. A new Extra is reachable with no change here.
- **Names:** the reply name is the label in kebab case
  (`BackupComponents.Label`, `DetailPanelBuilder.TuneExtraLabel`): `reshade`,
  `display-commander`, `universal-mfg-unlocker`, `20-30-fg-unlock`. A name
  matches the label or RHI's id once case and everything but letters and digits
  are dropped, so `UniversalMfg`, `universal_mfg` and `universal-mfg-unlocker`
  are the same. A unit test fails if two targets ever share an alias.
- Extras go through Tune's Extras API: `TuneExtraBlocked` for why one can't go
  in (refused with that reason), `TuneExtraResolveOption` for the row's default
  DLL name, then `InstallExtraForTuneAsync` / `UninstallExtraForTuneAsync`, the
  Extras rows' own code with their prompts and without the name pickers.
  Installed state is a file check, read in `Task.Run`. Extras have no update
  flag, so installing one that's in the game reinstalls RHI's newest staged
  build and replies `reinstalled: true`.
- Game names must match the name RHI shows (case aside). A partial name never
  acts; it only comes back in the hint.

Refused before anything runs:

- Busy: a request is already changing a game, Tune is running for this game, or
  the card is installing.
- The game's folder is missing (the button would offer Refresh or a folder
  picker).
- Removing ReShade that came with Luma (RHI removes it with Luma).
- RenoDX: external download only, RTX HDR or Auto HDR on (the button opens their
  settings instead), no mod RHI can download, or Luma installed while the Luma +
  RenoDX warning hasn't been dismissed in RHI (the button shows that warning).
- Luma while RenoDX is installed, under the same warning rule.
- An extra RHI blocks in this game (`TuneExtraBlocked`'s reason). The other
  components rely on their Tune install flows, which carry their own warnings
  (ReLimiter v4 / FrameWarp notices, OptiScaler's setup).

## 5. Dialogs

- Dialogs the install flows show (install warnings, ReLimiter / DC notices,
  foreign DLL prompts) appear in RHI's window as when clicking; the request
  waits. `RHI.Cli` waits 10 minutes for install / uninstall, 30 s otherwise
  (`--timeout`).
- Differences from clicking the button: no "folder not found" dialog and no
  Luma + RenoDX warning; both are refused instead. Nobody answers a dialog when
  no one is at the PC: the request then holds the one-change slot until someone
  does, and other change requests get `busy` (with `busyWith` in the reply).

## 6. RHI.Cli

- `RHI.Cli <command> [args] [--store <store>] [--timeout <seconds>]`; `describe`
  prints commands and codes plus what the running RHI can install; `--help` the
  usage, which names no components.
- Result JSON on stdout. Errors on stderr as
  `{"error":{"code","message","hint"}}`.
- Exit codes: 0 ok, 1 error, 2 usage, 3 not running, 4 timeout (an install may
  still be running), 5 busy or loading (nothing was done).
- Client-side codes: `not_running`, `busy` (the pipe exists but every instance
  is taken), `timeout`, `access_denied` (RHI is elevated, the terminal isn't).
  `--timeout` is capped at a day.
- Output: UTF-8 when redirected (agents read through a pipe). A console keeps
  its code page; setting `Console.OutputEncoding` would change the parent
  shell's and throws when there's no console.
- RHI.Cli carries RHI's version: its csproj reads `AssemblyVersion` and
  `RhiBeta` from `RenoDXCommander.csproj`, so the release step doesn't change.
  `RHI.Cli --version` prints it, and `ping` adds `cliVersion` plus a `warning`
  when the running RHI is a different version.

## 7. Agent skill

- `RHI.Cli skill` prints the skill; `RHI.Cli skill --install` writes
  `rhi-cli/SKILL.md` into `~/.agents/skills` (the shared folder `npx skills`
  uses for Codex and others) and, when their folders exist, Claude Code's
  (`$CLAUDE_CONFIG_DIR` or `~/.claude`), GitHub Copilot's (`~/.copilot`) and
  Cursor's (`~/.cursor`) `skills` folders. `--dir <folder>` (repeatable) writes
  there instead. Copies, not symlinks (Windows symlinks need admin or Developer
  Mode); targets that resolve to the same real folder are written once.
- The written copy is stamped: `metadata.rhi-version` = RHI.Cli's version,
  `metadata.rhi-cli` = RHI.Cli's full path (RHI's folder differs between
  installs: `C:\Program Files\RHI`, or `ReShade HDR Installer` on installs from
  before the rename, and it isn't on PATH). The skill tells the agent to compare
  `rhi-version` with `RHI.Cli --version` and offer a reinstall when they differ.
- The repository copy says `source` in both fields, so `npx skills add` also
  works; the skill then tells the agent how to find RHI.Cli.
- Writes go through a temp file (a hard-linked `SKILL.md` is replaced, not
  written through). `RHI.Cli skill --uninstall` removes the files, only where
  the front matter says `name: rhi-cli`. RHI's uninstaller doesn't remove
  installed skills yet.

## 8. Later

- RE Framework and DOF Fix: a remove path in `UninstallForTune`, then add them
  to `ControlTargets`.
- A way to pass a DLL name or variant where an Extras row has a picker (`--as`).
- RHI's uninstaller running `RHI.Cli skill --uninstall`, and a README section.
- `tune <game> [preset]` / `untune` (Tune's confirm dialog would need a
  request-side answer).
- DLSS / Streamline swaps, NVIDIA driver profile writes.
- `--start`: launch RHI minimized when it isn't running.
- Shell completions (a hidden `__complete` command asking the pipe for game
  names, plus a PowerShell `Register-ArgumentCompleter` script). Left out of the
  first version: agents don't use them.
- A no-prompt mode that answers dialogs "no" and reports what was asked.
- A windowless mode reusing `MainWindow.Control.cs`'s mapping; a Linux port
  speaking the same protocol.
