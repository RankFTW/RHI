---
name: rhi-cli
description: >-
  Installs, removes and checks what RHI (ReShade HDR Installer) manages in the
  user's PC games (ReShade, RenoDX and Luma HDR mods, frame limiters,
  OptiScaler, frame generation unlocks and RHI's other Extras) using RHI.Cli.exe
  to drive the running RHI app. Use it whenever the user wants HDR, ReShade, a
  RenoDX mod, MFG or another RHI component set up, updated, removed or checked
  for one game or many ("make Cyberpunk HDR", "is ReShade in Elden Ring?",
  "update RenoDX and MFG in all my games", "what does RHI have installed"), even
  if they don't mention RHI.Cli, as long as RHI manages their games.
metadata:
  rhi-version: source
  rhi-cli: source
---

# rhi-cli

RHI.Cli sends one request to the running RHI app, which does the work through
the same code as its buttons, and prints JSON. `RHI.Cli describe` lists every
command and exit code, and asks the running RHI what it can install: each
component and extra with its name, label and the spellings that match.

## Finding RHI.Cli

RHI.Cli.exe sits next to RHI.exe, and it isn't on PATH. `rhi-cli` in this
skill's front matter is its full path when the skill was installed by
`RHI.Cli skill --install`; use it. When it says `source`, find the folder:

```powershell
(Get-Process RHI -ErrorAction SilentlyContinue).Path  # the running RHI.exe
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*',
  'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' |
  Where-Object DisplayName -like 'RHI*' | Select-Object InstallLocation
```

The folder differs between machines (`C:\Program Files\RHI`, or
`C:\Program Files\ReShade HDR Installer` on older installs). Examples below
write `RHI.Cli`; use the full path.

## Rules

1. **Check this skill's version once per session.** Run `RHI.Cli --version`. If
   it differs from `rhi-version` in the front matter, the skill is older or
   newer than the RHI.Cli it describes: tell the user, offer to run
   `RHI.Cli skill --install`, and follow `RHI.Cli skill`'s text for this
   session.
2. **Start with `ping`.** RHI.Cli only talks to the open app. If it isn't
   running, ask the user to start it (minimized is fine) rather than starting or
   closing it yourself: RHI may be in the middle of something, or set to start
   as administrator. While `loading` is true RHI is still finding games, so wait
   before `list` or `status`.
3. **Take names from RHI.** Use game names exactly as `list` or `status` show
   them (case doesn't matter). A partial name is never acted on, so a typo can't
   change the wrong game; the error's `hint` lists close names. Names with
   apostrophes or ™ (`Baldur's Gate 3`, `Sekiro™: Shadows Die Twice`) go in
   double quotes in bash, single or double in PowerShell. In PowerShell, run
   `[Console]::OutputEncoding = [Text.Encoding]::UTF8` first: in a console not
   set to UTF-8 (Windows PowerShell 5.1 usually isn't), names with ™ or — come
   back garbled and match no game.
4. **Change only what the user asked for.** Installs write DLLs and ini files
   into game folders. Install or remove only the components the user named, in
   the games they named, and report what changed from RHI's reply, not from your
   request.
5. **Leave RHI's dialogs to the user.** Some installs show a warning in RHI's
   window (anti-cheat, a file RHI doesn't recognise) and wait for an answer.
   That choice is the user's: say a dialog may be waiting in RHI, and never
   click it for them.
6. **Many games: confirm, then one at a time.** Before changing more than one
   game, show the user the list of games and components and wait for a yes. RHI
   runs one change at a time and answers a second with `busy`. Go through the
   games in order, keep going after one is `refused`, and finish with a short
   list: changed, skipped and why.
7. **Running games.** Skip a game whose `status` says `running: true` and tell
   the user: its files are locked, so changes fail until it's closed.

## Commands

```sh
RHI.Cli ping                                 # running? versions, games
RHI.Cli list                                 # every game and what's installed
RHI.Cli status "<game>"                      # one game: folder, API, engine, components, extras, neural rendering
RHI.Cli install <component> "<game>"         # install or update a component / extra
RHI.Cli uninstall <component> "<game>"       # remove a component / extra
RHI.Cli install neural-rendering "<game>" [--method gitc-uplift] [--addon-version <v>] [--nr-dll-version <v>]
RHI.Cli uninstall neural-rendering "<game>"  # remove whichever method is installed
RHI.Cli launch "<game>"                      # launch through RHI (display mode + args + tracking)
RHI.Cli check-updates                        # check for updates across the library
RHI.Cli update "<game>"                      # update all outdated components on one game
RHI.Cli update --all                         # update all outdated components across the library
RHI.Cli dlss versions                        # list available DLSS/Streamline versions in manifest
RHI.Cli dlss status "<game>"                 # detected DLSS DLLs and NVAPI presets
RHI.Cli dlss swap "<game>" --sr latest       # swap individual DLSS DLLs (--sr/--rr/--fg/--nr)
RHI.Cli dlss quick-apply "<game>"            # apply RHI's default DLSS DLLs, presets, and scales
RHI.Cli dlss restore "<game>"                # restore backed-up DLSS DLLs and reset NVAPI presets
RHI.Cli dlss preset "<game>" --sr K --rr E   # set NVAPI presets (--sr/--rr/--fg/--nr/--sr-scale/--rr-scale)
RHI.Cli shaders list                         # list available ReShade shader packs
RHI.Cli shaders select --add id1 --remove id2 # enable/disable global ReShade shader packs
RHI.Cli shaders deploy "<game>"              # download (if needed) and deploy selected shader packs
RHI.Cli display-mode list                    # list defined RHI Display Modes
RHI.Cli display-mode set "<mode>" ["<game>"] # switch all games or one game to <mode> (or "Off")
RHI.Cli report "<game>"                      # full diagnostic support report JSON
RHI.Cli driver status | driver check         # installed vs. latest NVIDIA driver
RHI.Cli driver-settings "<game>" [--fps 120|off] [--vsync ...] [--low-latency Ultra] [--power ...] [--smooth-motion On|Off] [--fg-mode Default|Fixed|Dynamic] [--bg-fps global|off|30]
RHI.Cli settings                             # show RHI's global settings snapshot
RHI.Cli settings set --language fr --restart # change global settings (--language/--beta/--driver-branch/--default-*/--global-bg-fps/--restart)
RHI.Cli game hide|unhide|pin|unpin "<game>"  # hide/unhide or pin/unpin a game
RHI.Cli game launch-args "<game>" [--set "<args>" | --clear]
RHI.Cli mcp [--start]                        # run as a native stdio MCP server for AI clients
```

Pass `--start` on any command to start `RHI.exe --minimized` automatically and wait until its game list is ready if RHI isn't running yet.

### Using RHI as an MCP server
MCP-native clients (Claude Desktop, Cursor, VS Code, Antigravity) can register `RHI.Cli.exe` directly:
```json
{
  "mcpServers": {
    "rhi": {
      "command": "C:\\Program Files\\RHI\\RHI.Cli.exe",
      "args": ["mcp", "--start"]
    }
  }
}
```
RHI.Cli list                                 # every game, installed ids
RHI.Cli status "Cyberpunk 2077"              # one game, every component
RHI.Cli install reshade "Cyberpunk 2077"     # as the ReShade button
RHI.Cli install renodx "Cyberpunk 2077"      # as the RenoDX button
RHI.Cli uninstall renodx "Cyberpunk 2077"    # as the remove button
RHI.Cli status "Cyberpunk 2077" --store GOG  # the GOG copy
```

What can be installed comes from RHI: run `RHI.Cli describe` and use a `name`
from its `rhi.targets`. Any spelling matches (case, spaces, dashes and
underscores are ignored), so a label the user says works too. Components report
`changed`; extras (the Extras rows, such as frame generation unlocks) have no
update flag, so installing one that's already in the game reinstalls RHI's
newest build of it (`reinstalled: true`). RHI also updates extras by itself at
launch and every few hours. `status` explains an extra that can't go in with
`blocked`.

Install an extra only when the user names it: frame generation unlocks clash
with each other and with some games' anti-cheat, and RHI shows its warnings in
its window. When their words fit several extras ("MFG" or "frame generation"
fits every unlock), show the ones `status` doesn't block, with their labels, and
ask which; never pick one for them.

Neural Rendering (the game page's Neural Rendering section) is the target
`neural-rendering`. A game has one method at a time; `describe` lists them in
`rhi.neuralRenderingMethods` (GITC Uplift is RHI's default for every game).
Without `--method` RHI installs the method its section shows for the game
(`status` › `neuralRendering.selectedMethod`); a different installed method is
removed first (`replaced` in the reply). Versions default to the latest.
Installing the method that's already there with no version asked for does
nothing (`changed: false`). It also installs ReShade first when the game has
none, as the section does. Not available in `bulk-install` / `bulk-uninstall`.

## Reading replies

- `ping`: `version` (RHI), `cliVersion`, `loading`, `games`, and `busyWith` when
  a change is running ("install reshade Cloudpunk"). A `warning` means RHI.Cli
  and RHI come from different builds: tell the user.
- `list`: `games[]` with `name`, `store`, `installPath`, `hidden` and
  `installed` (names of installed components and extras).
- `status`: `folderFound`, `bitness`, `graphicsApi`, `engine`, `running`,
  `renodxMod` (`available`; `external`, a manual download RHI can't install; or
  `none`), `components[]` with `id`, `installed`, `updateAvailable`, `version`
  and `file` (`changeable: false` on the ones RHI.Cli can only report), and
  `extras[]` with `id`, `installed` and, when one can't go in, `blocked` (RHI's
  reason), and `neuralRendering` with `installed`, `method` / `methodLabel`
  (null when none), `version` (the add-on, when RHI can read it),
  `nrDllVersion`, `selectedMethod`, `autoMethod` and `methods[]` (`name`,
  `label`, `available`, `blocked`). `list` names `neural-rendering` in
  `installed` when a method is in the game.
- `install` and `uninstall`: that component's entry after the request, with
  `changed` (for `neural-rendering`, the `neuralRendering` block). Installing a component that's installed and current does nothing
  (`changed: false`); with `updateAvailable` it updates. Removing one that isn't
  installed also replies `changed: false`.

## Example: "make Cloudpunk HDR"

1. `RHI.Cli status "Cloudpunk"`: the folder is found, `renodxMod` is
   `available`, nothing installed.
2. `RHI.Cli install reshade "Cloudpunk"`: ReShade 6.8.0 as `dxgi.dll`.
3. `RHI.Cli install renodx "Cloudpunk"`: `renodx-unityengine.addon64`.
4. Tell the user both are in, with the versions from the replies.

ReShade goes first: RenoDX is a ReShade add-on. When `renodxMod` is `external`
or `none`, say so instead of installing.

## Errors

Errors go to stderr as `{"error":{"code","message","hint"}}`.

1. Exit 1, `not_found`: use a name from `list`, or one the hint suggests.
2. Exit 1, `ambiguous`: the game is in two stores; add `--store` with one from
   the hint.
3. Exit 1, `refused`: RHI won't do it for this game (no mod, external download,
   RTX HDR on, folder missing, Luma and RenoDX together, an extra RHI blocks in
   this game). Tell the user the message.
4. Exit 1, `failed`: it ran and didn't take, or an update didn't change the
   version (a dialog was cancelled, the game is running). Tell the user the
   message.
5. Exit 1, `access_denied`: RHI runs as administrator (Admin Mode), so the
   terminal must be elevated too.
6. Exit 1, `version_mismatch`: use the RHI.Cli.exe next to this RHI.exe.
7. Exit 2, `usage`: fix the command.
8. Exit 3, `not_running`: ask the user to start RHI, or, if it's open, to turn
   on Settings › General › RHI.Cli (scripts and agents).
9. Exit 4, `timeout`: RHI may still be working, often on a dialog. Run `status`
   before retrying, or raise `--timeout <seconds>`.
10. Exit 5, `busy` or `loading`: nothing was done; wait a few seconds and retry.
    A long `busy` usually means a dialog is waiting in RHI's window; `ping`'s
    `busyWith` says which change.

## Installing this skill

`RHI.Cli skill --install` writes this skill, stamped with its version and path,
to `~/.agents/skills/rhi-cli/` and to Claude Code's, GitHub Copilot's and
Cursor's skill folders when those agents are installed. Run it again after RHI
updates; it replaces the files it wrote. `RHI.Cli skill --uninstall` removes
them again. `--dir <skills folder>` targets that folder instead, and
`RHI.Cli skill` prints the skill.
