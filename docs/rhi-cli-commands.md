# RHI.Cli — Command & MCP Reference

`RHI.Cli.exe` ships next to `RHI.exe` and lets scripts, terminal users, and AI assistants control a running RHI instance over its local named pipe, or connect directly as a native stdio **MCP server**.

> **Setup:** Turn on **Settings › General › RHI.Cli (scripts and agents)** in RHI.
> In PowerShell, prefix with `.\` (e.g. `.\RHI.Cli --help`). When RHI runs in Admin Mode, run `RHI.Cli` from an elevated terminal.

---

## Global Options

| Option | Description |
|---|---|
| `--store <store>` | Disambiguate games owned on multiple stores (`Steam`, `GOG`, `Epic`, `Xbox`, `Manual`, etc.) |
| `--timeout <seconds>` | Override the default request timeout |
| `--start` | Start `RHI.exe --minimized` automatically and wait until ready if RHI is not running |

Component and Extra names come from the running RHI (`.\RHI.Cli describe`). Matching ignores case, spaces, dashes, underscores, and slashes.

---

## CLI Commands

### Library & Status

| Command | Description |
|---|---|
| `.\RHI.Cli ping` | Check if RHI is running, its version, and detected game count |
| `.\RHI.Cli list` | List every detected game (name, store, folder, installed components) |
| `.\RHI.Cli status <game>` | Show one game's folder, graphics API, engine, and every component |
| `.\RHI.Cli report <game>` | Return RHI's full diagnostic support report JSON |
| `.\RHI.Cli refresh [<game>] [--full]` | Rescan for games and components without restarting RHI (`--full` drops every cache first; with a game, only that game's, and clears components whose files are gone) |
| `.\RHI.Cli launch <game>` | Launch a game through RHI (applies Display Mode, launch args, and session tracking) |

### Install, Uninstall & Updates

| Command | Description |
|---|---|
| `.\RHI.Cli install <component> <game> [--force]` | Install or update a component or Extra (`--force` bypasses confirmation prompts such as VAC, DMFG, or FrameWarp conflict) |
| `.\RHI.Cli uninstall <component> <game>` | Remove a component or Extra |
| `.\RHI.Cli install neural-rendering <game> [--method gitc-uplift] [--addon-version <v>] [--nr-dll-version <v>]` | Install or switch the Neural Rendering method |
| `.\RHI.Cli install neural-sliders <game>` | Install DLSS 5 Neural Sliders (needs a Neural Rendering method in the game) |
| `.\RHI.Cli install reflex2warp <game> [--force]` | Install Reflex2Warp, NVIDIA Reflex 2 Frame Warp (Experimental; DirectX 12 games with DLSS, single player only) |
| `.\RHI.Cli custom-dll list [<game>]` | List the DLLs in RHI's custom DLL folder, and the ones installed in a game |
| `.\RHI.Cli custom-dll install <dll> <game> [--as dxgi.dll] [--force]` | Install one of your own DLLs under a proxy name, or rename an installed one |
| `.\RHI.Cli custom-dll uninstall <dll>\|all <game>` | Remove a custom DLL and put the game's own file back |
| `.\RHI.Cli bulk-install <component> (--all \| --games "A;B") [--store <store>] [--force] [--reinstall]` | Install, update, or reinstall a component/Extra across multiple or all games in one batch |
| `.\RHI.Cli bulk-uninstall <component> (--all \| --games "A;B") [--store <store>]` | Uninstall a component/Extra across multiple or all games in one batch |
| `.\RHI.Cli check-updates` | Check for component and mod updates across the library. Always does a real check, so don't run it in a tight loop (GitHub's hourly limit) |
| `.\RHI.Cli update <game>` | Update all outdated components on one game. Vulkan games share one ReShade, so it is only updated when none of them is excluded from ReShade updates |
| `.\RHI.Cli update --all` | Update all outdated components across the entire library |

### DLSS & NVIDIA Driver

| Command | Description |
|---|---|
| `.\RHI.Cli dlss versions` | List available DLSS / Streamline DLL versions from RHI's manifest |
| `.\RHI.Cli dlss status <game>` | Show detected DLSS SR/RR/FG/NR DLL versions and NVAPI presets |
| `.\RHI.Cli dlss swap <game> [--sr 310.9.16\|latest] [--rr ...] [--fg ...] [--nr ...] [--streamline latest]` | Swap individual DLSS and Streamline DLL versions in a game |
| `.\RHI.Cli dlss batch-deploy (--all \| --games "A;B") [--sr latest] [--rr ...] [--fg ...] [--nr ...] [--streamline latest] [--sr-preset K] [--defaults]` | Batch deploy DLSS/Streamline DLLs and presets across multiple or all games |
| `.\RHI.Cli dlss quick-apply <game>` | Apply RHI's default DLSS DLLs, presets, and render scales |
| `.\RHI.Cli dlss restore <game>` | Restore backed-up DLSS DLLs and reset NVAPI presets to Default |
| `.\RHI.Cli dlss preset <game> [--sr K] [--rr E] [--fg ...] [--nr ...] [--sr-scale 67] [--rr-scale 67]` | Set per-game NVIDIA DLSS presets and custom render scales (`0` for default, or `33–100`) |
| `.\RHI.Cli driver status` | Show installed vs. latest NVIDIA driver version |
| `.\RHI.Cli driver check` | Force a fresh NVIDIA driver update check |
| `.\RHI.Cli driver-settings <game> [--fps 120\|off] [--vsync ...] [--low-latency Ultra] [--power ...] [--smooth-motion On\|Off] [--fg-mode Default\|Fixed\|Dynamic] [--fg-count 2x..6x\|app] [--fg-max 3x..6x\|global] [--fg-target max\|120\|global] [--bg-fps global\|off\|30]` | Read or set per-game NVIDIA Driver Settings and Multi Frame Generation (`--fg-count` needs FG Mode Fixed, `--fg-max` and `--fg-target` need Dynamic) |
| `.\RHI.Cli driver-settings <game> --reset [--force]` | Reset a game's NVIDIA profile to NVIDIA's defaults (needs RHI in Admin Mode) |

### Tune

| Command | Description |
|---|---|
| `.\RHI.Cli tune list` | List the Tune presets with their settings, and the tuned games |
| `.\RHI.Cli tune options` | List every setting a preset can have, with its values (FPS limit and Dynamic Target Frame Rate also take any number from 20 to 1000) |
| `.\RHI.Cli tune game <game> [--preset "RHI Tuned"] [--dry-run] [--force]` | Set a game up with a preset (`--dry-run` only shows the plan) |
| `.\RHI.Cli tune game <game> --update [--dry-run] [--force]` | Bring a tuned game up to date with its edited preset |
| `.\RHI.Cli untune <game> [--dry-run]` | Undo exactly what Tune changed |
| `.\RHI.Cli tune preset add <name> [--copy-from <preset>\|empty] [--set Name=Value]... [--unset "A;B"]` | Create a preset (starts as a copy of RHI Tuned) |
| `.\RHI.Cli tune preset edit <name> [--set Name=Value]... [--unset "A;B"]` | Change a preset |
| `.\RHI.Cli tune preset rename <name> <new name>` / `move <name> up\|down` / `hide\|show\|reset\|delete <name> [--force]` | Manage presets |

### ReShade, OptiScaler & Component Settings

Without options these only read, and list what's available. Every option is checked before anything is changed.

| Command | Description |
|---|---|
| `.\RHI.Cli reshade-settings <game> [--channel stable\|nightly\|async\|no-addons\|legacy\|legacy-no-addons\|custom\|6.3.3] [--legacy-version 6.3.3] [--custom-file <dll>] [--dll-name d3d11.dll\|default] [--shaders global\|custom\|off\|id1,id2] [--presets "A.ini;B.ini" [--preset-shaders]] [--ini <file>] [--force]` | Read or set a game's ReShade channel, DLL name, shaders and presets; `--ini` replaces its ReShade.ini with one from `inis\reshade-inis` |
| `.\RHI.Cli reshade-write-all` | Write RHI's saved ReShade settings to every game's `reshade.ini` (**Write these to all games**) |
| `.\RHI.Cli addons <game> [--mode global\|select\|off] [--select "A;B"] [--force]` | Read or set which ReShade add-ons a game gets |
| `.\RHI.Cli optiscaler-settings <game> [--channel Nightly] [--release latest\|<tag>\|yyyymmdd] [--dll-name <dll>\|default] [--reinstall] [--force]` | Read or set a game's OptiScaler channel, release and DLL name (a version change uninstalls OptiScaler; `--reinstall` puts the new one in) |
| `.\RHI.Cli component-config <component> <game> [--filter <text>] [--set Section.Key=Value]... [--dll-name <dll>] [--force]` | Read or change the settings file of `relimiter`, `display-commander`, `optiscaler`, `bfi-presenter`, `dlssg-for-sm86` or `hsf` (`--dll-name`: Display Commander only) |

### Shaders & Display Modes

| Command | Description |
|---|---|
| `.\RHI.Cli shaders list` | List all ReShade shader packs (cached, selected, repo URL) |
| `.\RHI.Cli shaders select [--add id1,id2] [--remove id3]` | Enable or disable global ReShade shader packs |
| `.\RHI.Cli shaders deploy <game>` | Download (if needed) and deploy selected shader packs to a game |
| `.\RHI.Cli shaders remove <game>` | Remove RHI's shader packs from a game and set its Shaders to Off |
| `.\RHI.Cli display-mode list` | List all defined RHI Display Modes |
| `.\RHI.Cli display-mode set <mode> [<game>]` | Switch all games or one game to `<mode>` (or `"Off"`) |
| `.\RHI.Cli display-mode enable\|disable` | Turn Display Modes on or off |
| `.\RHI.Cli display-mode options` | List what a mode can change, with the values |
| `.\RHI.Cli display-mode add\|edit <mode> [--set Name=Value]... [--unset "A;B"]` | Create or change a Display Mode |
| `.\RHI.Cli display-mode rename <mode> <new name>` / `move <mode> up\|down` / `delete <mode> [--force]` | Manage Display Modes |
| `.\RHI.Cli display-mode custom <game> [--set Name=Value]... [--unset "A;B"] [--delete [--force]]` | Read, change or delete one game's Custom mode |
| `.\RHI.Cli display-layout [list]` | Show which displays are on while a game runs, and the saved layouts |
| `.\RHI.Cli display-layout default <layout>` | Set RHI's default: `off`, `extend`, `duplicate`, `"only <monitor>"` or a saved layout's name |
| `.\RHI.Cli display-layout game <game> [<layout>\|settings]` | Read or set it for one game (`settings` follows the default) |
| `.\RHI.Cli display-layout save <name>` / `rename <name> <new name>` / `delete <name> [--force]` | Save the current Windows layout, or rename / delete a saved one |
| `.\RHI.Cli monitor list` | List monitors with HDR state and colour profiles |
| `.\RHI.Cli monitor color-profile <monitor> [<profile>]` | Read or switch a monitor's colour profile |
| `.\RHI.Cli monitor gamma <monitor> [--sdr-gamma on\|off] [--gamma 2.2\|2.4] [--black-floor 0..1] [--pause-for-hdr on\|off] [--restore-on-exit on\|off] [--eotf-boost on\|off] [--boost-strength 0..100] [--boost-peak 0\|80..10000] [--boost-roll-off on\|off] [--paper-white 80..480] [--follow-windows on\|off]` | Read or adjust SDR paper white, gamma and static desktop EOTF boost on one HDR monitor. Set paper white in whole nits to select manual brightness without an ICC profile. Use `--follow-windows on` to return to Windows brightness or `--follow-windows off` to reuse the saved target. Boost strength is a whole percentage. Peak 0 uses the profile peak in nits. Boost pauses for detected foreground games and restores the original calibration on exit, even with `--restore-on-exit off`. Disable both effects to restore calibration. |

### Game Management & Settings

| Command | Description |
|---|---|
| `.\RHI.Cli game add <name> <path>` | Manually add a game by folder or `.exe` path (optional `--store <store>`) |
| `.\RHI.Cli game remove <game> [--uninstall-components] [--force]` | Remove a game from RHI (`--force` leaves installed components in its folder) |
| `.\RHI.Cli game uninstall <game> [--keep-folder] [--ask-in-steam] [--force]` | Uninstall the game itself. Steam games are uninstalled by RHI (Steam closes and opens again; `--ask-in-steam` lets Steam do it and ask), others by their store or uninstaller. Once it's gone, RHI uninstalls its components, takes it off the list and moves what's left in its folder to the Recycle Bin (`--keep-folder` leaves it). Nothing happens without `--force`; RHI must stay open until it's done |
| `.\RHI.Cli game set-folder <game> <path> [--move-mods] [--force]` | Change a game's install folder; `--move-mods` takes the installed mods along |
| `.\RHI.Cli game reset-folder <game> [--move-mods] [--force]` | Go back to the detected install folder |
| `.\RHI.Cli game overrides <game> [--exe <path>\|auto] [--api dx8..dx12\|vulkan\|opengl\|auto] [--bitness 32\|64\|auto] [--gamma-override auto\|always\|never] [--exclude-updates dxvk,luma] [--include-updates ...] [--force]` | Read or set the launch executable, graphics API, bitness, SDR gamma override and which components Update All leaves alone |
| `.\RHI.Cli game size <game>` | Size on disk of the whole game folder, mods included |
| `.\RHI.Cli game times <game>` | How long it takes to beat (main story, with extras, 100%; averages from IGDB) and how long you've played it |
| `.\RHI.Cli game activity <game>` | When you played it: minutes per day for the last 30 days, and the last sessions |
| `.\RHI.Cli game changes <game>` | Components installed, updated or removed, and updates of the game itself |
| `.\RHI.Cli game news <game>` | The game's news from Steam (games from other stores too, if they're on Steam) |
| `.\RHI.Cli game about <game>` | Description, release date, developer, genres and reviews from Steam |
| `.\RHI.Cli game notes <game> [--set "<text>" \| --clear]` | Read, replace or remove your notes for a game |
| `.\RHI.Cli game hide <game>` | Hide a game from the library |
| `.\RHI.Cli game unhide <game>` | Unhide a hidden game |
| `.\RHI.Cli game pin <game>` | Pin (favourite) a game |
| `.\RHI.Cli game unpin <game>` | Unpin a game |
| `.\RHI.Cli game launch-args <game> [--set "<args>" \| --clear]` | Read, set, or clear per-game launch arguments |
| `.\RHI.Cli settings` | Show RHI's current global settings snapshot |
| `.\RHI.Cli settings set [--language en\|ar\|de\|es\|fr\|mt\|pl\|pt-BR\|ru\|sco\|zh-CN] [--beta on\|off] [--driver-branch GameReady\|Studio] [--default-* ...] [--restart]` | Change global RHI settings (pass `--restart` to apply language changes) |

### Anti-Deadzone

For offline games, `RHI.Cli anti-deadzone install <game> --left 10 --left-buffer 2` installs a proxy. Use `--dll-name` to select xinput1_4.dll, xinput1_3.dll, xinput9_1_0.dll, dinput8.dll (DirectInput) or version.dll (Windows.Gaming.Input / native DualSense & DualShock 4). Close the game for install and uninstall.

Use `status`, `set`, `reset` or `uninstall` in place of `install`. Both install and set accept `--enabled on|off`, `--shape circle|square|cross` and percentages (0–100) for `--left`, `--left-buffer`, `--right`, `--right-buffer`. Set changes only the options you provide. The MCP tool is `rhi_anti_deadzone`.

### Gyro4All, Updates & Tools

| Command | Description |
|---|---|
| `.\RHI.Cli gyro4all status <game>` | Show Gyro4All's state in a game and the author's compatibility notes |
| `.\RHI.Cli gyro4all install <game> [--dll-name winmm.dll\|version.dll\|gyro4all.asi] [--force]` | Install or update it, or move an installed copy to another name |
| `.\RHI.Cli gyro4all adopt <game>` | Let RHI manage a copy installed by hand |
| `.\RHI.Cli gyro4all uninstall <game>` | Remove it |
| `.\RHI.Cli gyro4all fix-runtimes <game>` | Rename a game's old Visual C++ files, which turn gyro off |
| `.\RHI.Cli app-update [check\|install\|stable] [--force]` | Check for or install a new RHI, or go from a beta back to the stable version (RHI closes and reopens) |
| `.\RHI.Cli cache clear staging\|nvidia-shaders [--force]` | Delete RHI's downloaded files, or NVIDIA's shader caches |
| `.\RHI.Cli zerohook [status\|open\|update\|remove] [--force]` | Open, update or remove ZeroHook |
| `.\RHI.Cli ultraplus-manager [status\|open\|install] [--force]` | Open Ultra+ Mod Manager, or download it and start its installer |

### MCP, Agent Skill & Meta

| Command | Description |
|---|---|
| `.\RHI.Cli mcp [--start]` | Run as a native stdio MCP server for AI clients (Claude Desktop, Cursor, VS Code, Antigravity) |
| `.\RHI.Cli skill [--install\|--uninstall] [--dir <dir>]` | Print or install/remove the bundled agent `SKILL.md` |
| `.\RHI.Cli describe` | Print commands, exit codes, and every component/Extra name and alias |
| `.\RHI.Cli --version` | Print `RHI.Cli`'s version (always matches `RHI.exe`) |

---

## MCP Tools (`RHI.Cli mcp --start`)

Configure your MCP client with `"command": "<path-to>\\RHI.Cli.exe"` and `"args": ["mcp", "--start"]`.

| Tool | Description |
|---|---|
| `rhi_ping` | Check whether RHI is running, its version, and library count |
| `rhi_describe` | List every component and Extra name/alias RHI can install |
| `rhi_list_games` | List every detected game with store, folder, and installed components |
| `rhi_game_status` | Inspect one game's folder, API, engine, components, and Extras |
| `rhi_add_game` | Manually add a game by name and folder (or `.exe`) path |
| `rhi_refresh` | Rescan for games and components without restarting RHI, or one game from scratch |
| `rhi_edit_game` | Remove a game, or change / reset its install folder |
| `rhi_game_overrides` | Read or set a game's launch executable, graphics API and bitness |
| `rhi_game_size` | Size on disk of the whole game folder |
| `rhi_game_times` | How long a game takes to beat, and how long you've played it |
| `rhi_game_info` | When you played a game, what changed in it, its news, or what it is |
| `rhi_game_notes` | Read or replace your notes for a game |
| `rhi_game_config` | Hide/unhide, pin/unpin, or read/set/clear launch arguments for a game |
| `rhi_game_report` | Generate RHI's full diagnostic support report JSON for a game |
| `rhi_launch_game` | Launch a game through RHI |
| `rhi_install` | Install or update a component or Extra on a game (non-blocking confirmations; `force: true` to bypass) |
| `rhi_uninstall` | Uninstall a component or Extra from a game |
| `rhi_bulk_install` | Batch install, update, or reinstall a component or Extra across multiple or all games |
| `rhi_bulk_uninstall` | Batch uninstall a component or Extra across multiple or all games |
| `rhi_custom_dlls` | List, install or uninstall your own DLLs in a game under a proxy name |
| `rhi_reshade_settings` | Read or set a game's ReShade channel, DLL name, shaders and presets |
| `rhi_reshade_write_all` | Write RHI's saved ReShade settings to every game |
| `rhi_addons` | Read or set which ReShade add-ons a game gets |
| `rhi_optiscaler_settings` | Read or set a game's OptiScaler channel, release and DLL name |
| `rhi_component_config` | Read or change a component's settings file in a game (ReLimiter, Display Commander, OptiScaler, BFI Presenter, DLSSG for SM86, HSF, Reflex2Warp) |
| `rhi_check_updates` | Check for component and mod updates across the library. Always does a real check, so don't run it in a tight loop (GitHub's hourly limit) |
| `rhi_update` | Update outdated components on one game or the entire library |
| `rhi_dlss_versions` | List available DLSS SR/RR/FG/NR and Streamline versions in RHI's manifest |
| `rhi_dlss_status` | Show detected DLSS DLL versions, NVAPI presets, and FG Mode for a game |
| `rhi_dlss_swap` | Swap individual DLSS and Streamline DLLs (`sr`, `rr`, `fg`, `nr`, `streamline`) in a game |
| `rhi_dlss_batch_deploy` | Batch deploy DLSS/Streamline DLLs and/or presets across multiple or all games in one call |
| `rhi_dlss_quick_apply` | Apply RHI's default DLSS versions, presets, and render scales |
| `rhi_dlss_restore` | Restore backed-up DLSS DLLs and reset NVAPI presets |
| `rhi_dlss_preset` | Set per-game DLSS presets and custom render scales |
| `rhi_shaders_list` | List all ReShade shader packs |
| `rhi_shaders_select` | Enable or disable global ReShade shader packs |
| `rhi_shaders_deploy` | Download and deploy selected ReShade shader packs to a game |
| `rhi_display_mode_list` | List all configured RHI Display Modes |
| `rhi_shaders_remove` | Remove RHI's shader packs from a game |
| `rhi_tune_presets` | List, create, edit, rename, move, hide, reset or delete Tune presets |
| `rhi_tune_game` | Tune or untune a game (`dry-run` only shows the plan) |
| `rhi_display_mode_edit` | Create and edit Display Modes, or a game's Custom mode |
| `rhi_display_layout` | Set which displays are on while a game runs, and manage saved layouts |
| `rhi_monitors` | List monitors, or switch a monitor's colour profile |
| `rhi_gyro4all` | Install, adopt, uninstall or check Gyro4All in a game |
| `rhi_app_update` | Check for or install a new RHI, or go back to stable |
| `rhi_cache_clear` | Delete RHI's downloaded files or NVIDIA's shader caches |
| `rhi_zerohook` | Open, update or remove ZeroHook |
| `rhi_ultraplus_manager` | Open or install Ultra+ Mod Manager |
| `rhi_display_mode_set` | Switch all games or one game to a Display Mode (or `'Off'`) |
| `rhi_driver_status` | Show installed vs. latest NVIDIA driver version |
| `rhi_driver_settings` | Read or set per-game NVIDIA Driver Settings & Multi Frame Gen, or reset the game's NVIDIA profile |
| `rhi_settings_get` | Return RHI's current global settings snapshot |
| `rhi_settings_set` | Change global RHI settings (with optional restart) |
