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
RHI.Cli install neural-rendering "<game>" [--method gitc-uplift] [--addon-version <v>] [--nr-dll-version <v>] [--graphics-route <route>]
RHI.Cli uninstall neural-rendering "<game>"  # remove whichever method is installed
RHI.Cli launch "<game>"                      # launch through RHI (display mode + args + tracking)
RHI.Cli launch "<game>" --safe-mode          # without the mods RHI installed; they come back when the game closes
RHI.Cli game mods-back "<game>"              # end safe mode by hand, e.g. when the game never started
RHI.Cli game suspend "<game>"                # freeze a running single-player game (0% CPU/GPU, flush RAM to pagefile, hide window)
RHI.Cli game resume "<game>"                 # unfreeze a suspended game and restore its window
RHI.Cli check-updates                        # check for updates across the library (always a real check: not in a tight loop, GitHub limits requests per hour)
RHI.Cli update "<game>"                      # update all outdated components on one game
RHI.Cli update --all                         # update all outdated components across the library; "notUpdated" lists what's left and why. Components turned off in Settings (Components to check) are skipped
RHI.Cli dlss versions                        # list available DLSS/Streamline versions in manifest
RHI.Cli dlss status "<game>"                 # detected DLSS DLLs and NVAPI presets
RHI.Cli dlss swap "<game>" --sr latest       # swap individual DLSS DLLs (--sr/--rr/--fg/--nr)
RHI.Cli dlss quick-apply "<game>" [--force]  # apply RHI's default DLSS / Streamline DLLs, NVIDIA Override, presets, and scales, by the button's rules (--force: past the VAC question, only with the user's OK)
RHI.Cli dlss restore "<game>"                # restore backed-up DLSS DLLs; presets, scale, FG and driver overrides back to global
RHI.Cli dlss preset "<game>" --sr K --rr E   # set NVAPI presets (--sr/--rr/--fg/--nr/--sr-scale/--rr-scale)
RHI.Cli shaders list                         # list available ReShade shader packs
RHI.Cli shaders select --add id1 --remove id2 # enable/disable global ReShade shader packs
RHI.Cli shaders deploy "<game>"              # download (if needed) and deploy selected shader packs
RHI.Cli display-mode list                    # list defined RHI Display Modes
RHI.Cli display-mode set "<mode>" ["<game>"] # switch all games or one game to <mode> (or "Off")
RHI.Cli display-mode options                 # what a mode can change, with the values
RHI.Cli display-mode add|edit "<mode>" [--set Name=Value]... [--unset "A;B"]   # also rename|move|delete|enable|disable
RHI.Cli display-mode custom "<game>" [--set Name=Value]... [--delete]          # one game's own mode
RHI.Cli display-mode custom "<game>" --set NexusPeakNits=0  # NR Nexus Auto; 400-4000 for an explicit peak
RHI.Cli display-layout [list]                # which displays are on while a game runs
RHI.Cli display-layout default extend        # or game "<game>" "only LG TV" / "main LG TV" (all on, TV the main display); save|rename|delete "<name>"
RHI.Cli monitor list                         # monitors, HDR state, colour profiles
RHI.Cli monitor color-profile "<monitor>" "<profile>"
RHI.Cli monitor gamma <monitor> [--sdr-gamma on|off] [--gamma 2.2|2.4] [--black-floor 0..1] [--pause-for-hdr on|off] [--restore-on-exit on|off] [--eotf-boost on|off] [--boost-strength 0..100] [--boost-peak 0|80..10000] [--boost-roll-off on|off] [--paper-white 80..480] [--follow-windows on|off]
# --paper-white sets manual SDR brightness in whole nits, independent of gamma or boost. No ICC profile required.
# --follow-windows on restores Windows brightness. Omit --paper-white with on. Use off to reuse the last target.
# sdrGamma.paperWhite is the target. windowsWhiteNits is the Windows readback (0 when unavailable).
# Read sdrGamma.state, whiteNits and eotfBoost in the reply. Both effects affect the entire HDR monitor.
# Desktop boost is static. Strength is a whole percentage. Peak 0 uses the profile peak in nits.
# Boost always pauses for detected foreground games (GammaOnly if SDR gamma remains active) and forces original calibration on exit.
# Use --sdr-gamma off --eotf-boost off to restore the original profile.
RHI.Cli tune list | tune options             # Tune presets and tuned games | every setting a preset can have ("20-1000" = any number)
RHI.Cli tune game "<game>" [--preset "RHI Tuned"] [--dry-run]   # one-step setup; always show the dry run first
RHI.Cli tune game "<game>" --update [--dry-run]   # after editing a preset: apply what changed to a game tuned with it
RHI.Cli untune "<game>" [--dry-run]          # undo what Tune changed
RHI.Cli tune preset add|edit "<name>" [--copy-from "<preset>"|empty] [--set Name=Value]... [--unset "A;B"]
RHI.Cli anti-deadzone status|install|set|reset|uninstall "<game>" [--dll-name xinput1_3.dll] [--enabled on|off] [--shape circle|square|cross] [--left 12] [--left-buffer 2] [--right 8] [--right-buffer 1]
RHI.Cli gyro4all status|install|adopt|uninstall|fix-runtimes "<game>" [--dll-name version.dll]
RHI.Cli shaders remove "<game>"              # take RHI's shader packs out, Shaders = Off
RHI.Cli report "<game>"                      # full diagnostic support report JSON
RHI.Cli driver status | driver check         # installed vs. latest NVIDIA driver
RHI.Cli driver-settings "<game>" [--fps 120|off] [--vsync ...|global] [--low-latency Ultra] [--power ...] [--smooth-motion On|Off] [--fg-mode Default|Fixed|Dynamic] [--fg-count 3x] [--fg-max 4x] [--fg-target max|120] [--bg-fps global|off|30] [--present-method auto|native|dxgi|global]
RHI.Cli driver-settings "<game>" --reset     # the game's NVIDIA profile back to defaults (needs Admin Mode)
RHI.Cli settings                             # show RHI's global settings snapshot
RHI.Cli settings set --language es --restart # change global settings (--language/--beta/--driver-branch/--default-*/--global-bg-fps/--global-present-method/--global-dxvk-as-native/--reshade-banner/--check-dxvk/--check-luma/--restart)
RHI.Cli game hide|unhide|pin|unpin "<game>"  # hide/unhide or pin/unpin a game
RHI.Cli game launch-args "<game>" [--set "<args>" | --clear]
RHI.Cli game remove "<game>" [--uninstall-components]      # take a game out of RHI
RHI.Cli game uninstall "<game>" [--keep-folder] [--ask-in-steam] --force    # uninstall the game itself, often with no further question (only when the user asked for it)
RHI.Cli game set-folder "<game>" "<path>" [--move-mods]    # change its install folder
RHI.Cli game reset-folder "<game>" [--move-mods]           # back to the detected folder
RHI.Cli game overrides "<game>" [--exe <path>|auto] [--api ddraw|glide|dx8..dx12|vulkan|opengl|auto] [--bitness 32|64|auto] [--gamma-override auto|always|never]
RHI.Cli game overrides "<game>" --exclude-updates dxvk,luma # Update All leaves these alone in this game; --include-updates undoes it
RHI.Cli game graphics "<game>"                              # Inspect converter receipts, files, executables and NR Nexus Bridge
RHI.Cli game graphics "<game>" --action preview --route dxvk --api dx8 --exe Game.exe --variant stable
RHI.Cli game graphics "<game>" --action pipeline --route dxvk --api dx8 --exe Game.exe --pipeline reduce-stutter
RHI.Cli game graphics "<game>" --action pipeline --route dxvk --api dx8 --exe Game.exe --pipeline auto
RHI.Cli game graphics "<game>" --action preview --route dgvoodoo12 --api dx9 --exe Game.exe --borderless on
RHI.Cli game graphics "<game>" --action uninstall --route d3d8to9
RHI.Cli game size "<game>"    # size on disk of the whole game folder
RHI.Cli game times "<game>"   # minutes to beat it (main / extras / complete, averages from IGDB) and minutes played
RHI.Cli game activity "<game>" # when the user played it: per day, and the last sessions (UTC)
RHI.Cli game changes "<game>"  # components installed / updated / removed and game updates, newest first. Look here first when a game broke recently
RHI.Cli game news "<game>"     # its latest Steam posts, "gameUpdate": true = patch notes (any store, if it's on Steam)
RHI.Cli game about "<game>"    # description, release date, developer, genres, reviews
RHI.Cli game notes "<game>" [--set "<text>" | --clear]   # the user's own notes; --set replaces them all, so read them first
RHI.Cli refresh ["<game>"] [--full]          # rescan for games and components without a restart
                                              # "<game>" --full: only that game from scratch, when it shows the wrong components as installed
RHI.Cli recommended list "<game>"            # game-specific recommendations, links, installed and available versions
RHI.Cli recommended install "<id>" "<game>"  # also update or uninstall, optional --store
# MCP rhi_recommended_mods takes action, game, optional store and id. Manual entries open in a browser.
# Nexus entries use the saved personal key. Check canInstall before install/update. Free accounts use downloadUrl.
# installedFileId and availableFileId track Nexus reuploads even when the displayed version is unchanged.
# GitHubNightly checks published nightly-* prereleases, excluding debug assets. GameRoot installs the complete ZIP in the detected game root.
# Retired entries are uninstall-only. Keep the original install folder selected.
# Review warnings with the user before passing --force (MCP force=true).
RHI.Cli custom-dll list ["<game>"]           # DLLs in RHI's custom DLL folder, and the ones in a game
RHI.Cli custom-dll install SpecialK64.dll "<game>" --as dxgi.dll
RHI.Cli custom-dll uninstall <dll>|all "<game>"
RHI.Cli reshade-settings "<game>" [--channel ...] [--dll-name ...] [--shaders ...] [--presets "A.ini;B.ini"]
RHI.Cli reshade-settings "<game>" --crcgi-cascades 6 --crcgi-probe-density 125
RHI.Cli settings set --reshade-banner hidden # hide ReShade's startup banner (ReShade 6.9+); reshade-write-all applies it now
RHI.Cli settings set --check-dxvk off       # leave DXVK (or --check-luma: Luma) out of update checks, Update All and automatic updates in every game
RHI.Cli settings set --luma-repo izueh      # switch Luma repo between official (Filoppi/Luma-Framework) and izueh (Izueh/Luma-Framework, experimental)
RHI.Cli settings set --ad-shape circle --ad-left 10 --ad-right 10 # default Anti-Deadzone stick settings for new installs (also --ad-left-buffer, --ad-right-buffer)
RHI.Cli settings set --screenshot-provider rhi --pictures-folder default # use RHI as main screenshot tool (unbinds ReShade's KeyScreenshot) and save in Pictures\RHI Pictures
RHI.Cli settings set --capture-preset Sharing                         # Performance, Balanced, HighQuality, Ultra, Sharing or Custom
# Sharing uses H.264, SDR and AAC for compatibility. Custom keeps current settings. Run RHI.Cli settings to read capturePreset.
RHI.Cli settings set --capture-method dxgi                            # auto (default), wgc or dxgi for recording and replay
# DXGI Desktop Duplication uses Windows Graphics Capture for windows, cursor capture and unsupported HDR formats.
RHI.Cli settings set --capture-audio-channels surround                  # keep native 5.1 (AAC/FLAC) or 7.1 (FLAC) surround audio in recordings & replays
RHI.Cli reshade-write-all                    # write RHI's saved ReShade settings to every game's reshade.ini
RHI.Cli optiscaler-settings "<game>" [--channel ...] [--release ...] [--dll-name ...] [--reinstall]
RHI.Cli addons "<game>" [--mode global|select|global+select|off] [--select "A;B"]   # ReShade add-ons
RHI.Cli component-config <component> "<game>" [--filter <text>] [--set Section.Key=Value]...
RHI.Cli component-config nr-nexus "<game>" --sr-version Bundled|Latest|<version> # only Nexus private SR, separate from --set
RHI.Cli component-config hsf "<game>" --anr install|remove [--force]             # HSF 0.14+ ANR FG files in HSF_anr, separate from --set
RHI.Cli app-update [check|install|stable]    # RHI itself; installing closes and reopens it
RHI.Cli cache clear staging|nvidia-shaders   # RHI's downloads, or NVIDIA's shader caches
RHI.Cli zerohook [status|open|update|remove]
RHI.Cli ultraplus-manager [status|open|install]
RHI.Cli starlit-observatory [status|open|update|remove]
RHI.Cli capture [status|capabilities|record-start|record-stop|replay-start|replay-stop|replay-save]
# Start, stop and replay-save report performance.requestedTarget and performance.captureTarget when available.
# Values are window, desktop or region. A window request can fall back to desktop.
# Stop and replay-save include session timing and optional GPU percentages based on gpuSamples.
# gpuBusyAvgPct / gpuBusyPeakPct measure the busiest engine on the capture adapter.
# gpuEncodeAvgPct / gpuEncodePeakPct measure its busiest video encoder.
# helperGpuAvgPct / helperGpuPeakPct cover the helper's busiest engine across recording and replay.
# gpu3DAvgPct / gpu3DPeakPct and helper3DAvgPct / helper3DPeakPct isolate the 3D engine.
# holdGpuBusyPct, holdGpuEncodePct, holdHelperGpuPct, holdGpu3DPct and holdHelper3DPct describe a sample overlapping
# the longest held frame. Missing GPU measurements mean unavailable.
# WGC reports accepted timestamp ties (wgcEqualTimestamps), backwards timestamps (wgcRejectedFrames),
# batched and superseded frames, late frame checks (wgcRetries and wgcRetryHits),
# long source intervals and the longest interval in ms.
# dxgiCombinedFrames counts extra desktop updates combined before DXGI acquisition. WGC contributes zero.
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
`rhi.neuralRenderingMethods` (GITC Uplift is RHI's default for every game; `nr-nexus` installs NR Nexus).
Without `--method` RHI installs the method its section shows for the game
(`status` › `neuralRendering.selectedMethod`); a different installed method is
removed first (`replaced` in the reply). Versions default to the latest.
Installing the method that's already there with no version asked for does
nothing (`changed: false`). It also installs ReShade first when the game has
none, as the section does. Not available in `bulk-install` / `bulk-uninstall`.
`neural-sliders` (DLSS 5 Neural Sliders) is a target of its own: it needs a
64-bit game with a method installed, and goes when the method is uninstalled.
`reflex2warp` (Experimental: NVIDIA Reflex 2 Frame Warp) needs a 64-bit DirectX
12 game with DLSS, ReShade 6.8+ with add-on support and a GeForce RTX card. It's
for single-player games only. With FrameWarp in the game it replies
`needs_confirmation`. Not available in the bulk commands.

`re-framework` only goes into RE Engine games and `dof-fix` only into games it
was made for; RHI refuses the rest.

### Legacy graphics converters

Start with `game graphics` or MCP `rhi_game_graphics`. The default status checks
installation files. A verified receipt does not show which DLLs the running game
loaded. A `component-record` refers to the regular DXVK component, outside the
managed DX8 pair. Leave unowned or modified files in place.

Install a compatible NR Nexus Bridge with `install neural-rendering "<game>" --method nr-nexus`.
RHI automatically checks the game's original API, executable and architecture.
Where supported, it reuses an exact official ReShade 6.9.1 full add-on proxy
already in the game. It checks the local official cache before falling back to
the package's host. No change to the shared ReShade channel is needed.

In the `bridge` status object, `gameHost` and `carrierHost` report
`existing-official`, `official` or `bundled`. RHI leaves `existing-official`
in place on removal. `frontend`, `proxyLibrary` and `earlyLoad` identify
the selected game files. Keep the game's relative `AddonPath` and existing
add-on entries. A different proxy already in use needs review before installing.
For `vulkanWsi: true`, launch the selected EXE directly through RHI without
elevation. RHI adds the explicit WSI layer and implicit ReShade layer to that
process only and checks both loaded paths. Store shortcuts do not inherit these
settings. The status command verifies the deployment on disk.

Use `--action preview` with the original API and an executable **filename** from
that game's folder. Use `dgvoodoo11` or `dgvoodoo12` for supported `ddraw`,
`glide`, `dx8` and `dx9` games. Only these routes take `--borderless on|off`.
For DX8, `d3d8to9` requires x86 and `dxvk` installs a matching pair of D3D8 and
D3D9 DLLs. DXVK takes an optional `--variant stable|development|liliumhdr`.
Use the existing DXVK component for DX9 through DX11.

For a verified DirectX 8 pair on DXVK Stable 3.2.1, check `dxvk.pipeline` in
status. `auto` follows DXVK. On supported GPUs, `reduce-stutter` can reduce
first-use stutter but may lower sustained frame rates. Close the game before
changing this setting. The `pipeline` action edits only the game's managed
`dxvk.conf` and takes effect on the next launch. It keeps the installed DXVK
version and works with a matching NR Nexus Bridge. Return to `auto` before
switching to an unsupported version. If the setting is unavailable, check
`dxvk.pipelineError` and leave custom files in place.

To apply the preview, repeat it with `--action install`. Present all warnings
before using `--force` with the user's consent. To remove a converter use
`--action uninstall --route <route>`. Only an interrupted transaction accepts
`--action recover-uninstall`, which recovers and then removes the converter.
Remove a dependent NR Nexus Bridge through `uninstall neural-rendering` before
changing its converter. Refer incomplete layouts to RHI for repair.

### A game's settings

`reshade-settings`, `optiscaler-settings`, `addons`, `component-config` and
`game overrides` only read when given no options. Read first: the reply has the
current values and what's `available` (channels, versions, DLL names, presets,
add-ons). Several options in one command are all checked before any is applied.

- **ReShade channel**: `stable`, `nightly`, `async`, `no-addons`, `legacy`,
  `legacy-no-addons` (both with `--legacy-version`; a bare version such as
  `6.3.3` means legacy), or `custom` (`--custom-file`). The No Addons builds
  remove RenoDX, ReLimiter and Display Commander. Vulkan games share one
  ReShade, so a change there affects all of them.
- **Shaders**: `global`, `custom`, `off`, pack ids from `shaders list` (only those packs), or `global+id1,id2` (the global packs plus those).
- **Add-ons**: `--mode global+select --select "A;B"` keeps the global add-ons and adds A and B for this game; `--select` alone replaces them.
  `--preset-shaders` also installs the packs the presets need.
- **CRCGI v5** — Read `reshade-settings "<game>"` for the installed effect's
  `crcgi` overrides. With the game closed, use `--crcgi-cascades` (4–8) or
  `--crcgi-probe-density` (100, 125, 150, 200) together or individually,
  separately from other changes. Use `default` to clear either override.
  The MCP tool `rhi_reshade_settings` takes the same keys without `--`.
- **Own ReShade.ini**: `reshade-settings "<game>" --ini <file>` replaces the
  game's ReShade.ini with a file from RHI's `inis\reshade-inis` folder (listed
  as `available.inis`). The old one is kept as `ReShade.ini.rhi-backup`.
- **OptiScaler version**: changing the channel or release uninstalls the old
  version; add `--reinstall` to put the new one in.
- **Settings files**: `component-config` covers `relimiter`,
  `display-commander` (also `--dll-name`), `optiscaler`, `bfi-presenter`,
  `hdr-bridge` (hdrbridge.cfg has no sections: use `cfg.Enabled=0`, `cfg.Preset=Vivid`),
  `anr-standalone` (anr\anr.ini has no sections: use `cfg.sr=1`, `cfg.rr=1`, `cfg.fg=1`, `cfg.overlay=0`), `unity-upscaler-bridge` (`Plugin.UnityUpscalerBridge.ForceTaa=true`), `dlssg-for-sm86` (formerly `20-30-fg-unlock`, still accepted). Use `FrameGeneration.Engine=XeSS` for CUDA XeSS or `DLSS` for DLSS. Installation can show an RTX, driver or GPU scheduling warning in RHI. Removing and reinstalling in the same folder restores supported settings. Also supported are `mfg-unlock` (`FrameWarp.Enabled=1` also adds NVIDIA's
  `nvngx_latewarp.dll`), `hsf`, `reflex2warp` and `nr-nexus`
  (its frame generation settings: `RenoDX.DLSS5.NRIndependentFG=1` turns it on;
  `RenoDX.DLSS5.NRDLSSMFGDynamic=1` is Dynamic with NVIDIA Streamline output, NR Nexus 2.0 and newer). NR Nexus 3.0.0 supports `NRFullscreenMode=2` (Auto), `NRFrameGenerationInput=5` (Auto), and `NRSceneFeed=0|1`; FG is On/Off in the cog. Frayxel-FG (2.2+) uses backend 3, model 3, with `NRIndependentFGFrayxelQuality=0|1|2` and `NRIndependentFGFrayxelHudProtection=0|1`. The installed version determines supported choices; legacy keys and unrelated values are retained. `--filter` narrows the list, and for `optiscaler`
  adds each setting's options, default and help: look a setting up there before
  changing it. A name the file doesn't have is `needs_confirmation`, usually a
  typo. For NR Nexus, the read also returns `srSelection`, `srInstalledVersion`, `srLatestStableVersion` and `srVersions`.
  Use `--sr-version` (MCP `rhi_component_config` with `sr-version`) to choose Bundled, Latest or an exact version.
  Only the private SR DLL of an RHI-managed Nexus is swapped; if not installed, the choice is saved for the next install.

### Tune, display modes and tools

- **Tune** sets a game up with a preset (components, DLSS files, NVIDIA
  settings, Extras) and records exactly what it changed; `untune` puts that
  back. Run `--dry-run` first and show the user the `plan` and what's
  `skipped`. After a real run, report `done` and `failed`. Some Extras still
  show their own warning in RHI's window: that answer is the user's.
- **Presets and display modes** take `--set Name=Value`, once per setting. Get
  the names and values from `tune options` / `display-mode options`; one wrong
  value changes nothing. `--unset` makes the preset or mode leave a setting
  alone.
- **MFG**: `--fg-count` needs FG Mode Fixed; `--fg-max` and `--fg-target` need
  Dynamic. Changing the mode clears the other mode's values.
- **Anti-Deadzone** (`rhi_anti_deadzone`) in Extras → Controller is per game and offline only. Install with the game closed. RHI checks executable imports and falls back to xinput1_4.dll. Override with xinput1_3.dll, xinput9_1_0.dll or version.dll for Windows.Gaming.Input. Set percentages from 0 to 100 live with install or set. Reset restores zero adjustment. Uninstall with the game closed.
- **Gyro4All** is for offline single-player games. `status` shows the author's
  compatibility notes. A copy installed by hand has to be adopted before RHI
  can update or uninstall it.
- **`app-update install` / `stable`, `cache clear`, `--reset` and deleting**
  always reply `needs_confirmation` first. `app-update` closes RHI: wait, then
  `ping` until it's back.

`needs_confirmation` (exit 1) means RHI would have asked first: anti-cheat,
components that would be removed or left behind, something that can't be undone. Tell the user its message and
repeat with the option the `hint` names only after they agree.

## Reading replies

- `ping`: `version` (RHI), `cliVersion`, `loading`, `games`, and `busyWith` when
  a change is running ("install reshade Cloudpunk"). A `warning` means RHI.Cli
  and RHI come from different builds: tell the user.
- `list`: `games[]` with `name`, `store`, `installPath`, `hidden` and
  `installed` (names of installed components and extras).
- `status`: `folderFound`, `bitness`, `graphicsApi`, `engine`, `running`,
  `antiCheat[]` (VAC, Easy Anti-Cheat, BattlEye found for the game) and
  `antiCheatListed` (on RHI's anti-cheat list): warn the user before
  installing mods when either says so,
  `renodxMod` (`available`; `external`, a manual download RHI can't install; or
  `none`), `components[]` with `id`, `installed`, `updateAvailable`, `version`
  and `file` (`changeable: false` on the ones RHI.Cli can only report), and
  `extras[]` with `id`, `installed` and, when one can't go in, `blocked` (RHI's
  reason), and `neuralRendering` with `installed`, `method` / `methodLabel`
  (null when none), `version` (the add-on, when RHI can read it),
  `nrDllVersion`, `selectedMethod`, `autoMethod`, `methods[]` (`name`,
  `label`, `available`, `blocked`) and `sliders` (Neural Sliders), and
  `experimental[]` (like `extras[]`, plus `version`). `list` names `neural-rendering` in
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
   `needs_confirmation`: nothing was done; ask the user (see above).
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
