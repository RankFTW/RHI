# New RHI.Cli commands in v2.9.6.10

`RHI.Cli.exe` sits next to `RHI.exe`. Open a terminal in that folder and put `.\RHI.Cli` in front of each command, for example:

```powershell
.\RHI.Cli tune game "Cyberpunk 2077" --preset "RHI Tuned" --dry-run
```

- RHI must be running, with **Settings › General › RHI.Cli (scripts and agents)** on. If RHI runs in Admin Mode, open the terminal as administrator.
- Put names with spaces in quotes. `.\RHI.Cli list` shows the exact game names.
- Parts in `[ ]` are optional. Settings commands show the current values when you give them no options.
- If you own a game in more than one store, add `--store <store>`.
- When RHI would normally ask first, the command stops and tells you why. Add `--force` to go ahead.

The full list, including older commands and the MCP tools, is in the [command reference](rhi-cli-commands.md).

## Tune

| Command | What it does |
|---|---|
| `tune list` | Show the Tune presets and the tuned games |
| `tune options` | Show every setting a preset can have, with its values |
| `tune game <game> [--preset <name>] [--dry-run] [--force]` | Set a game up with a preset. `--dry-run` only shows the plan. `--preset` is needed when more than one preset is showing |
| `untune <game> [--dry-run]` | Undo what Tune changed |
| `tune preset add <name> [--copy-from <preset>\|empty] [--set Name=Value]... [--unset "A;B"]` | Create a preset (starts as a copy of RHI Tuned) |
| `tune preset edit <name> [--set Name=Value]... [--unset "A;B"]` | Change a preset |
| `tune preset rename <name> <new name>` | Rename a preset |
| `tune preset move <name> up\|down` | Change its place in the list |
| `tune preset hide\|show <name>` | Hide it from game pages, or show it again |
| `tune preset reset "RHI Tuned" [--force]` | Put RHI's own preset back to its defaults |
| `tune preset delete <name> [--force]` | Delete one of your presets |

## Display modes

| Command | What it does |
|---|---|
| `display-mode enable\|disable` | Turn display modes on or off |
| `display-mode options` | Show what a mode can change, with the values |
| `display-mode add\|edit <mode> [--set Name=Value]... [--unset "A;B"]` | Create or change a mode |
| `display-mode rename <mode> <new name>` | Rename a mode |
| `display-mode move <mode> up\|down` | Change its place in the list |
| `display-mode delete <mode> [--force]` | Delete a mode |
| `display-mode custom <game> [--set Name=Value]... [--unset "A;B"]` | Show or change a game's own Custom mode |
| `display-mode custom <game> --delete [--force]` | Delete a game's Custom mode |

## Display layouts and monitors

A layout is `off`, `extend`, `duplicate`, `"only <monitor>"` or the name of a saved layout.

| Command | What it does |
|---|---|
| `display-layout list` | Show the current setting and the saved layouts |
| `display-layout default <layout>` | Choose which displays are on while any game runs |
| `display-layout game <game> [<layout>\|settings]` | Show or set it for one game (`settings` follows the default) |
| `display-layout save <name>` | Save the current Windows layout |
| `display-layout rename <name> <new name>` | Rename a saved layout |
| `display-layout delete <name> [--force]` | Delete a saved layout |
| `monitor list` | Show your monitors, their HDR state and colour profiles |
| `monitor color-profile <monitor> [<profile>]` | Show or switch a monitor's colour profile |

## NVIDIA driver

| Command | What it does |
|---|---|
| `driver-settings <game> --fg-mode Fixed --fg-count 2x..6x\|app` | Set a fixed Multi Frame Gen frame count |
| `driver-settings <game> --fg-mode Dynamic [--fg-max 3x..6x\|global] [--fg-target max\|20-1000\|global]` | Set the highest frame count and target frame rate for Dynamic |
| `driver-settings <game> --reset [--force]` | Put the game's NVIDIA profile back to NVIDIA's defaults (needs RHI in Admin Mode) |

## ReShade, OptiScaler and settings files

| Command | What it does |
|---|---|
| `reshade-settings <game> [--channel stable\|nightly\|no-addons\|legacy\|legacy-no-addons\|custom] [--legacy-version 6.3.3] [--custom-file <dll>] [--dll-name <dll>\|default] [--shaders global\|custom\|off\|id1,id2] [--presets "A.ini;B.ini"] [--preset-shaders] [--ini <file>] [--force]` | Show or change a game's ReShade settings |
| `reshade-write-all` | Write RHI's saved ReShade settings to every game, straight away |
| `shaders remove <game>` | Remove RHI's shaders from a game and set its Shaders to Off, straight away |
| `addons <game> [--mode global\|select\|off] [--select "A;B"] [--force]` | Show or choose a game's ReShade add-ons |
| `optiscaler-settings <game> [--channel <name>] [--release latest\|<tag>\|yyyymmdd] [--dll-name <dll>\|default] [--reinstall] [--force]` | Show or change a game's OptiScaler version and DLL name |
| `component-config <component> <game> [--filter <text>] [--set Section.Key=Value]... [--dll-name <dll>] [--force]` | Show or change the settings file of `relimiter`, `display-commander`, `optiscaler`, `bfi-presenter`, `20-30-fg-unlock` or `hsf` (`--dll-name` is for Display Commander only) |

## Games

| Command | What it does |
|---|---|
| `refresh [<game>] [--full]` | Look for new games and components without restarting RHI. With a game and `--full`, only that game is refreshed from scratch |
| `game remove <game> [--uninstall-components] [--force]` | Remove a game from RHI |
| `game uninstall <game> [--keep-folder] [--ask-in-steam] [--force]` | Uninstall the game itself, then clean up after it |
| `game set-folder <game> <path> [--move-mods] [--force]` | Change a game's folder, and move its mods along |
| `game reset-folder <game> [--move-mods] [--force]` | Go back to the detected folder |
| `game overrides <game> [--exe <path>\|auto] [--api dx8..dx12\|vulkan\|opengl\|auto] [--bitness 32\|64\|auto] [--force]` | Show or set the executable, graphics API and bitness |
| `game size <game>` | Show how big the game's folder is |
| `game times <game>` | Show how long the game takes to beat, and how long you've played it |
| `game activity <game>` | Show when you played it |
| `game changes <game>` | Show what was installed, updated or removed, and when the game was updated |
| `game news <game>` | Show the game's news from Steam |
| `game about <game>` | Show its description, release date, developer, genres and reviews |
| `game notes <game>` | Show your notes; `--set "<text>"` replaces them, `--clear` removes them |

## Components, custom DLLs and Gyro4All

| Command | What it does |
|---|---|
| `install\|uninstall re-framework <game>` | RE Framework (RE Engine games) |
| `install\|uninstall dof-fix <game>` | DOF Fix (games it was made for) |
| `install\|uninstall neural-sliders <game>` | DLSS 5 Neural Sliders (needs a Neural Rendering method in the game) |
| `custom-dll list [<game>]` | Show the DLLs in RHI's custom DLL folder, and the ones in a game |
| `custom-dll install <dll> <game> [--as dxgi.dll] [--force]` | Install one of your own DLLs under the name you choose |
| `custom-dll uninstall <dll>\|all <game>` | Remove custom DLLs from a game |
| `gyro4all status <game>` | Show whether it's installed, and how well the game works with it |
| `gyro4all install <game> [--dll-name winmm.dll\|version.dll\|gyro4all.asi] [--force]` | Install or update it, or change its DLL name |
| `gyro4all adopt <game>` | Let RHI manage a copy you installed yourself |
| `gyro4all uninstall <game>` | Remove it |
| `gyro4all fix-runtimes <game>` | Rename old Visual C++ files in the game that turn gyro off |

## RHI and tools

| Command | What it does |
|---|---|
| `app-update [check]` | Check for a new RHI |
| `app-update install [--force]` | Install it (RHI closes and reopens) |
| `app-update stable [--force]` | Go from a beta back to the stable version |
| `cache clear staging [--force]` | Delete RHI's downloaded files; it downloads them again when needed |
| `cache clear nvidia-shaders [--force]` | Delete NVIDIA's shader caches; games rebuild them on the next launch |
| `zerohook [status\|open\|update\|remove] [--force]` | Open, update or remove ZeroHook |
| `ultraplus-manager [status\|open\|install] [--force]` | Open Ultra+ Mod Manager, or download and install it |
