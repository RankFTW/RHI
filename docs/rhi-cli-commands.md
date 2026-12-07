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
| `.\RHI.Cli launch <game>` | Launch a game through RHI (applies Display Mode, launch args, and session tracking) |

### Install, Uninstall & Updates

| Command | Description |
|---|---|
| `.\RHI.Cli install <component> <game> [--force]` | Install or update a component or Extra (`--force` bypasses confirmation prompts such as VAC, DMFG, or FrameWarp conflict) |
| `.\RHI.Cli uninstall <component> <game>` | Remove a component or Extra |
| `.\RHI.Cli bulk-install <component> (--all \| --games "A;B") [--store <store>] [--force] [--reinstall]` | Install, update, or reinstall a component/Extra across multiple or all games in one batch |
| `.\RHI.Cli bulk-uninstall <component> (--all \| --games "A;B") [--store <store>]` | Uninstall a component/Extra across multiple or all games in one batch |
| `.\RHI.Cli check-updates` | Check for component and mod updates across the library |
| `.\RHI.Cli update <game>` | Update all outdated components on one game |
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
| `.\RHI.Cli driver-settings <game> [--fps 120\|off] [--vsync ...] [--low-latency Ultra] [--power ...] [--smooth-motion On\|Off] [--fg-mode Default\|Fixed\|Dynamic]` | Read or set per-game NVIDIA Driver Settings and Multi Frame Generation FG Mode |

### Shaders & Display Modes

| Command | Description |
|---|---|
| `.\RHI.Cli shaders list` | List all ReShade shader packs (cached, selected, repo URL) |
| `.\RHI.Cli shaders select [--add id1,id2] [--remove id3]` | Enable or disable global ReShade shader packs |
| `.\RHI.Cli shaders deploy <game>` | Download (if needed) and deploy selected shader packs to a game |
| `.\RHI.Cli display-mode list` | List all defined RHI Display Modes |
| `.\RHI.Cli display-mode set <mode> [<game>]` | Switch all games or one game to `<mode>` (or `"Off"`) |

### Game Management & Settings

| Command | Description |
|---|---|
| `.\RHI.Cli game add <name> <path>` | Manually add a game by folder or `.exe` path (optional `--store <store>`) |
| `.\RHI.Cli game hide <game>` | Hide a game from the library |
| `.\RHI.Cli game unhide <game>` | Unhide a hidden game |
| `.\RHI.Cli game pin <game>` | Pin (favourite) a game |
| `.\RHI.Cli game unpin <game>` | Unpin a game |
| `.\RHI.Cli game launch-args <game> [--set "<args>" \| --clear]` | Read, set, or clear per-game launch arguments |
| `.\RHI.Cli settings` | Show RHI's current global settings snapshot |
| `.\RHI.Cli settings set [--language en\|de\|fr\|sco\|zh-CN] [--beta on\|off] [--driver-branch GameReady\|Studio] [--default-* ...] [--restart]` | Change global RHI settings (pass `--restart` to apply language changes) |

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
| `rhi_game_config` | Hide/unhide, pin/unpin, or read/set/clear launch arguments for a game |
| `rhi_game_report` | Generate RHI's full diagnostic support report JSON for a game |
| `rhi_launch_game` | Launch a game through RHI |
| `rhi_install` | Install or update a component or Extra on a game (non-blocking confirmations; `force: true` to bypass) |
| `rhi_uninstall` | Uninstall a component or Extra from a game |
| `rhi_bulk_install` | Batch install, update, or reinstall a component or Extra across multiple or all games |
| `rhi_bulk_uninstall` | Batch uninstall a component or Extra across multiple or all games |
| `rhi_check_updates` | Check for component and mod updates across the library |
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
| `rhi_display_mode_set` | Switch all games or one game to a Display Mode (or `'Off'`) |
| `rhi_driver_status` | Show installed vs. latest NVIDIA driver version |
| `rhi_driver_settings` | Read or set per-game NVIDIA Driver Settings & Multi Frame Gen FG Mode |
| `rhi_settings_get` | Return RHI's current global settings snapshot |
| `rhi_settings_set` | Change global RHI settings (with optional restart) |
