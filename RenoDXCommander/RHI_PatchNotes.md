**Essential: add a GitHub token.** Without one, RHI can only ask GitHub for 60 things an hour, which isn't always enough for installs and update checks. A free token raises that to 5,000.

1. Go to [github.com/settings/tokens](https://github.com/settings/tokens) and choose **Generate new token (classic)**. Any name and expiry will do; leave every box unticked.
2. In RHI open **Settings → Accounts & Artwork → GitHub token**, paste it and click **Save**.

**A note on supported mods:** From v2.9.6.5, RHI focuses on mods that are actively developed or finished. Mods that are no longer supported by their authors may be retired from RHI over time, so RHI can keep up with the ones that are. (And, as always, the developer reserves the right to be a little fickle.)

## v2.9.7.11 Beta

### New

- **Recommended Mods.** Games with hand-picked mods now have a Recommended Mods tile under Tune this game in Spotlight, a tab in Tabs and a section in Classic+. Read the author’s instructions, open the mod page or install supported ZIP packages (with a confirmation prompt if unmanaged files already exist in the game folder). Connect a Nexus Mods Premium account to install and update supported Nexus mods inside RHI. Free accounts open the download page. RHI also checks installed GitHub releases and versioned direct downloads for updates. The Manifest Editor manages the separate catalogue. RHI.Cli and MCP can list, install, update and remove recommendations.

### Changes

- **Spotlight.** Management now sits beside the Tune this game heading. Recommended Mods appears last in the grid when available.

### Bug Fixes

- **Fixed 5.1 surround AAC recordings falling back to stereo (#311).** Windows' Media Foundation AAC encoder requires profile level `0x2A`, no channel mask on the compressed output type, and valid 6-channel bitrates (320 / 480 kbps). 5.1 AAC now encodes in true 5.1 instead of silently dropping back to stereo.
- **Fixed silent recordings when Dolby Atmos for Home Theater / Windows Spatial Sound is active (#311).** Standard device-level WASAPI loopback outputs silence when Spatial Sound is active; RHI now detects active Spatial Sound (or loopback init failures) and switches to Windows Process Loopback so games still record with audio while keeping Atmos enabled.
- **Fixed swapped red and blue colours in SDR-tonemapped HDR screenshots (#322).** When taking an RHI screenshot on an HDR display with HDR recording set to **Tonemap to SDR** (or **Off**), WIC's PNG encoder silently negotiated `24bppRGB` to `24bppBGR`, swapping red and blue channels (turning skies orange and red objects blue). RHI now writes `24bppBGR` explicitly.

### Maintenance

- **Manifest-defined extra Luma mods (`lumaExtraMods`).** `manifest-v2.json` can now register third-party Luma mods (e.g. Nexus Mods releases) before they appear on the Luma Framework wiki. Once a game is added to the Luma wiki, the wiki entry takes over automatically without duplicates.

### Manifest Updates

- **Atomfall.** Recommended Mods now offers starinite’s Atomfall DLAA - FSR with in-app Nexus Premium downloads and DirectX 12 setup instructions.
- **The Chronicles of Myrtana: Archolos.** Recommended Mods now offers GD3D11 nightly builds, the DirectX 11 renderer required by RenoDX. RHI checks for newer nightlies and offers an Update button for managed installations.

## v2.9.7.10

**Help improve RHI Recording — share your logs!** Recording has had a big overhaul in this update, and seeing real session logs from different GPUs (NVIDIA, AMD, Intel) and games makes a huge difference to tuning it further. After you make a recording or save an Instant Replay, please grab your latest `session_*.txt` from **Settings → Backup, Data & Tools → Open logs folder** and drop it in Discord or GitHub — even if everything worked great!

### Recording

- **Recording presets.** Choose Performance, Balanced, High Quality, Ultra or Sharing at the top of Capture & Replay or in the Alt+Z flyout. Each shows estimated storage per minute. Sharing makes smaller 1080p60 clips and converts HDR to SDR. New installations start on Balanced. Existing settings are preserved as Custom, which is also selected when you adjust quality manually. Presets apply to recording and Instant Replay and are available through RHI.Cli and MCP.
- **Smoother recording and Instant Replay.** RHI prepares the first frame buffer and waits for the hardware encoder to be ready before recording starts. It collects frames while the encoder is busy and writes recordings to disk in the background. At 120 fps, RHI can now hold three frames during a brief encoder stall to avoid skipping motion. Windows Graphics Capture keeps frames that share a timestamp in arrival order and briefly checks for a late frame before repeating the last picture. On supported versions of Windows, RHI limits excess capture updates and resumes as soon as a late frame arrives. It also avoids unnecessary GPU copies and color conversions.
- **Fixed crackling in recordings and Instant Replay.** RHI keeps consecutive audio samples together when Windows reports slight timing differences between packets.
- **Distinct Alt+F9 recording sounds.** Two rising notes confirm recording has started. Two falling notes confirm the clip has been saved. Turn off **Snip / clip sound** in Capture & Replay to mute them.
- **Desktop capture now uses the game's name for screenshots, snips, recordings and replays.** RHI still captures the selected area and falls back to Desktop when it can't identify a game.
- **One-time warning when selecting Full colour range in Capture.** Selecting **Full** under **Settings → Capture & Replay → Colour range** now shows a one-time warning explaining that **Limited (standard)** is the official SDR/HDR10 spec and that hardware encoders can tag Full streams as Limited (crushing dark greys in most players).
- **Recording diagnostics.** The session log, RHI.Cli and MCP show whether RHI captured a window, the desktop or a region. They report frame rates, missed and repeated frames, capture timing, encoder stalls, disk write timing and GPU usage where available.

### Changes

- **Configurable ANR Status HUD hotkey and corner.** You can now change the ANR (Standalone) Status HUD toggle key (`overlay_key`, `F11` by default — useful when a game binds `F11` to fullscreen/windowed) and corner position (`overlay_corner`) directly in the ANR cog.
- **CRCGI v5.** RHI now keeps CRCGI's add-on and shaders on the same release even when updates reuse filenames. Upgrading carries your settings into the new effect unless you already have a v5 preset section. The settings cog, RHI.Cli and MCP support up to eight cascades and the new probe density control. Click the installed version to read the author's release notes.
- **Shorter Display Commander release notes.** **Info** on Display Commander now shows its short release notes, written for users, instead of its full changelog.

### Bug Fixes

- **Visible error when Windows blocks the capture save folder (#320).** Recording, Instant Replay, and screenshot saves no longer fail silently if Windows Controlled folder access (Ransomware protection) blocks writing to the save folder — RHI now shows a clear notification / dialog explaining the cause and suggesting allowing `RHI.exe` and `RHI.Capture.exe` or picking another folder in **Settings → Capture & Replay**.
- **Fixed NR Nexus Bridge installation with Nexus 3.0.0 (#321).** RHI now validates both the 32-bit and 64-bit GameInput files included in the same package.
- **Clipboard-only snips paste into more apps.** With saving to disk turned off, RHI now copies both the original PNG and a standard Windows bitmap. A failed copy no longer plays the success chime.
- **No more duplicate shader packs when importing a ReShade preset.** Applying a ReShade preset now picks the minimal set of shader packs needed instead of installing every pack that shares a shader name (for example, `XenonBloom.fx` in both `ZenteonFX` and `ZenteonPlus`), preventing duplicate effects from loading twice in ReShade.
- **Shaders set to Off no longer replaces your reshade-shaders folder (#316).** When **Shaders** is set to **Off** (globally or per game) and a component such as GITC Uplift, HSF, or URTI needs its own shader files, RHI now copies only those component files into `reshade-shaders` instead of moving your existing `reshade-shaders` folder to `reshade-shaders-original` on every launch.

- **Ultra+ Manager can browse for games in Admin Mode.** RHI now opens the installed manager with normal user permissions so **Select Folder** and **Select Executable** work when adding a game manually.

### Manifest Updates

- **Gothic II: Gold Classic & The Chronicles of Myrtana: Archolos.** Added RenoDX install warnings noting that the GD3D11 (DirectX 11 Renderer) mod is required.

## v2.9.7.9

### New

- **Upgraded In-Game Ultra+ Settings Overlay (Alt + U)!**
  If you run [Ultra+](https://theultraplace.com) mods in your games, tweaking them in-game just got a massive upgrade. RHI now features a sleek, native **Ultra+ settings** flyout built right over your game — adjust ray tracing, path tracing, lighting, performance, and presets live while watching the game update in real time on the left side of your screen.
  - **Built for effortless live tweaking:** Includes instant search, category filtering, performance cost hints, custom presets, and one-click undo so you can dial in the exact look and framerate you want without leaving the game.
  - **Direct access with Alt + U:** Hit **Alt + U** in any Ultra+ game to slide the Ultra+ panel straight in without opening the full RHI Overlay — works even if the main RHI Overlay is turned off (customise the keybind in **Settings → Overlay & Quick Switch**).
  - **Also in the RHI Overlay top bar:** Click **Ultra+ settings** right next to the Recording controls whenever you're playing an Ultra+ game.
  - **New to Ultra+?** Visit [theultraplace.com](https://theultraplace.com) to see what it can do for your games, and open **Ultra+ Manager (UPM)** straight from RHI's top bar to install and manage Ultra+ mods with ease — RHI automatically detects supported games and shows an **Ultra+** badge right on the game page.

- **RHI Pictures — Your Complete HDR & SDR Screenshot Suite (RHI or ReShade)!**
  RHI can now replace ReShade's screenshot hotkey, Snipping Tool, and ShareX as your all-in-one screenshot tool for both games and the desktop — with true **16-bit HDR PNG** support and the exact same clean per-game organisation you're used to.
  - **Instant Screenshot hotkey (Alt + F1):** Snap a full-window or full-monitor **16-bit HDR PNG** (or SDR) screenshot in a single keypress without dragging a box — saved straight to disk, copied to your clipboard ready to paste anywhere, and confirmed with a gentle ding.
  - **Dedicated RHI Pictures folder:** Screenshots and frozen image snips now save neatly into `Pictures\RHI Pictures\<Game Name>\` with clean `<Game>_<timestamp>.png` naming instead of cluttering your Videos folder — complete with a custom folder picker (with move-files prompt), a **Per-game picture folders** toggle, and automatic migration of any older snips from `Videos\RHI\Screenshots\`.
  - **Choose RHI or ReShade as your main screenshot tool:** Switch **Main screenshot tool** to **RHI** in **Settings → Capture & Replay** to automatically unbind ReShade's screenshot key across your games and optionally move your existing ReShade screenshots into RHI Pictures — so you can bind `Print Screen` or any single key to RHI with zero duplicate screenshots.
  - **Unified Screenshots gallery:** Spotlight's **Screenshots** card and the in-game Overlay gallery automatically merge your RHI Pictures and ReShade screenshots newest-first, refreshing the moment you take a shot or snip.

- **Apex Neural Rendering (ANR 0.2.0) — Standalone, OptiScaler & HSF.**
  - **ANR (Standalone) in Extras & Tune Presets:** Install ANR 0.2.0's unified drop-in (`_nvngx.dll` + `anr\`) directly into 64-bit DX12/Vulkan DLSS games with no OptiScaler required. Toggle Super Resolution, Ray Reconstruction, Frame Generation, Status HUD (`F11`), frame multiplier, HUD input, and fallback right from its cog, and uninstall cleanly with automatic backup restoration.
  - **OptiScaler & HSF updated for ANR 0.2.0:** Automatically downloads ANR 0.2.0's renamed `Apex Neural Rendering` add-on (SR, RR & FG), migrates older OptiScaler installs cleanly, and follows HSF's updated `HSF_anr` layout.

- **Anti-Deadzone Defaults & Tune Presets.** Set your preferred default deadzone shape, left/right anti-deadzone, and buffer in the new **Settings → Miscellaneous** section under **Mods** — applied automatically whenever you install Anti-Deadzone into a game, with an **Apply to all installed games** button to update existing installs. Anti-Deadzone can also now be included in **Tune Presets**.

- **Luma Repository Selector (Official / Izueh).** Switch between **Official (Filoppi)** and **Izueh (experimental)** in **Settings → ReShade & Luma**.

- **Capture Colour Range (Limited / Full) & Native 5.1 / 7.1 Surround Audio (#311).** Choose between **Limited (standard)** (default, best compatibility with YouTube, Discord, browsers, and TVs) and **Full** (full 10-bit precision for DaVinci Resolve, Premiere, mpv, and madVR), and pick **Stereo (downmix)** or **Surround (keep 5.1 / 7.1)** in **Settings → Capture & Replay** and the `Alt + Z` Recording flyout — preserving native 5.1 on AAC/FLAC and full native 7.1 on Lossless FLAC.

### Changes

- **More flexible capture hotkeys & Instant Replay toggle.**
  - **Toggle Instant Replay hotkey (Shift + Alt + F10):** Arm or stop Instant Replay on the fly without opening a menu — plays a chime for both on and off, and keeps Replay paused for the current game session when manually stopped.
  - **Single-key bindings & Esc to unbind:** Capture hotkeys now accept standalone keys (`Print Screen`, `Page Up`, `Page Down`, `Home`, `End`, `Insert`, `Delete`, `F1–F24`, and Numpad keys) without needing `Ctrl` or `Alt`. Press `Esc` in any capture hotkey box to unbind it (`None`), or `Backspace` to reset it to default.
  - **Max file size trim hint:** The Capture status bar now lets you know when your **Max file size** cap will shorten your chosen replay duration at the current bitrate.
- **NR Nexus 3.0 settings.** The NR Nexus cog and CLI config now support NR Nexus 3.0's Auto fullscreen, automatic FG input, Scene Feed, and Frayxel-FG options without overwriting your other choices (older NR Nexus versions keep their own options).
- **RHI.Cli & MCP updates.** Added `--luma-repo`, `--ad-shape`/`--ad-left`/`--ad-right`, `--screenshot-provider`, `--pictures-folder`, and `--capture-audio-channels` to `settings set` / `rhi_settings_set`, plus `anr-standalone` in `install`, `uninstall`, `tune`, and `component-config`.

### Bug Fixes

- **Capture & Instant Replay fixes.**
  - **Auto-enables Gameplay capture with Instant Replay:** Turning **Instant Replay** on (in Capture & Replay or Quick Settings) now automatically enables **Gameplay capture** too so capture hotkeys and Replay start working right away.
  - **Auto-arms for games launched outside RHI:** **Arm replay only in games** now detects any game in your library even when launched directly from Steam, Epic, or the desktop, stays armed across Alt+Tab until the game closes, and no longer creates empty game folders if Save Replay is pressed while Replay isn't armed.
  - **Smoother gameplay without stutter:** Removed periodic focus/topmost refreshes from the corner status dots and defaulted both corner indicators to **Off**, keeping games in Hardware Independent Flip without compositor stutter.
  - **Full-length, clean replay clips & working FLAC audio:** Added extra buffer headroom and strict keyframe cut points so saved replays consistently match your chosen duration without visual glitches, and fixed **Lossless (FLAC)** recordings saving with a silent audio track.
  - **Consistent per-game folder names & clip file sizes:** Capture clips and RHI Pictures now strip invalid characters like colons instead of replacing them with underscores (matching ReShade's folder naming and automatically merging any older underscore folders), and fixed Spotlight's **Clips** card showing a stray `1` in file sizes while formatting clips over 1 GB cleanly in GB.
- **Individual custom shader folder selection & file exclusions (#312).** Selecting individual folders inside your Custom shaders folder now deploys only the chosen folders and remembers per-folder file exclusions reliably (thanks to Starodubysko).
- **RTX Video on stripped / NVCleanstall drivers (#310).** When neither the NVIDIA App nor NVIDIA Control Panel is installed on an RTX GPU, **Settings → Monitors & Display → RTX Video** now works directly through the driver's registry with an **Apply** button (and optional graphics driver restart).
- **Readable inline code in Patch Notes on Windows Light Mode.** Fixed inline code pills in Patch Notes, MOTD, and release notes rendering with a white background behind white text on PCs using Windows Light Mode.
- **HSF ANR no longer detected as DLSS-G.** Excluded HSF's `HSF_anr` folder from DLSS scanning so ANR's DLL is never shown as `FG 0.0.0` or overwritten by DLSS Quick Apply.
- **Driver Settings staying blank after closing a dialog.** Driver Settings now refreshes automatically as soon as an install/remove dialog closes instead of waiting until you switch games.
- **Controller Info buttons.** The Anti-Deadzone and Gyro4All Info buttons now match the size of the other Info buttons in Extras.
- **Safer mod installs, updates, backups & restores.**
  - RenoDX ZIP packages back up replaced files and roll back cleanly if a file is locked.
  - Two manually added games with the same name no longer cross-link each other's mods after a refresh or restart.
  - DXVK checks for replaced DLLs before updating or removing, and Streamline backs up newly added plugins when a game updates.
  - Backups stop and report unreadable/locked files (and support files dated before 1980), while restores roll back safely if a file is locked.
  - DLSS restore reports locked files without losing originals, and failed/cancelled OptiScaler updates no longer count as successful in Update All.

## v2.9.7.8

*Includes all v2.9.7.7 patch notes merged below so nothing is missed, plus new Capture audio quality (AAC / Lossless FLAC), custom recording folder selection, 5.1/7.1 surround downmix, and region-recording AV1/VLC playback fixes.*

### New

- **Built-in Gameplay Recording, Instant Replay & HDR Snipping — Goodbye ShadowPlay, Goodbye ShareX & Snipping Tool!**
  This is one of the biggest updates RHI has ever shipped. RHI now includes a complete, zero-bloat capture suite built directly into the app — letting you ditch **NVIDIA App / ShadowPlay**, **Windows Snipping Tool**, and **ShareX** in one go. Everything runs with **zero game DLL injection** (100% anti-cheat safe), **zero-copy GPU hardware encoding** on **NVIDIA (NVENC)**, **AMD (AMF)**, and **Intel (QSV)**, and native **10-bit HDR10 (HEVC / AV1)** video plus true **16-bit HDR PNG** screenshots.
  - **Replaces ShadowPlay — full game & desktop recording (`Alt + F9`):** Record any game or your entire desktop to crisp MP4 with system audio (automatic **5.1 / 7.1 surround-to-stereo downmix**) and an optional separate microphone track. Pick your codec (HEVC, AV1, H.264), HDR mode (native 10-bit HDR10, tonemapped SDR, or SDR-only), frame rate, resolution, bitrate, **Audio quality** (**128 kbps AAC**, **192 kbps AAC**, or **Lossless FLAC**), and a **Max file size** cap (built-in presets like 99 MB for Discord, or any **Custom** MB limit so clips always fit where you want to share them).
  - **Replaces ShadowPlay Instant Replay + `Alt + Z` in-game menu:** Keep the last 15 s – 5 min of gameplay rolling in RAM (zero SSD wear!) and save highlights on demand with `Alt + F10`. Auto-arms only when a game is running so your GPU stays completely idle on the desktop. Hit **`Alt + Z`** in any game to open the right-side **Recording** flyout to record, save replays, or tweak settings live (Instant Replay restarts automatically with your changes). Optional ShadowPlay-style corner status dots (green for Replay, red for Recording — automatically excluded from recordings) can be placed in any corner.
  - **Replaces ShareX & Windows Snipping Tool — HDR region recording & frozen snips:** Hover any open window, panel, or monitor and click once — or drag any custom box — on the desktop or right over a game window.
    - **Snip image** (`Shift + Alt + S`) freezes the screen instantly (so hover tooltips, popups, and fast moments never disappear), captures a true **16-bit HDR PNG** (or SDR PNG), and copies it straight to your clipboard — with an optional **clipboard-only** mode if you don't want files saved to disk.
    - **Record region** (`Shift + Alt + F9`) records just that selected area with an unobtrusive outline (excluded from the video), saves the clip and copies it straight to your clipboard, with an optional gentle completion ding.
  - **Custom recording folder & clip browser:** Choose where RHI saves clips, Instant Replays, and HDR snips in **Settings → Capture & Replay** (with an option to automatically move your existing recordings and screenshots to the new folder), browse your saved clips right inside Spotlight's new **Clips** card, and customise every option and hotkey in one place.

- **ReShade Async build channel.** Select **Async** in ReShade's ⚙ under **Channel** (DirectX or Vulkan) to download and install [MohannedElfatih's ReShade Async](https://github.com/MohannedElfatih/reshade/releases) builds on demand, with automatic update detection and updates whenever new releases are posted.

- **NR Nexus Bridge & Legacy API Upgrades.** Play 32-bit and older games (DirectDraw, early Direct3D, DirectX 8, DirectX 9, DirectX 10, OpenGL, and Glide) with NR Nexus Bridge directly from Neural Rendering.
  - RHI automatically selects the matching Bridge and offers to install the required graphics converter in the same step, reusing compatible existing converters and official ReShade 6.9.1 installs while keeping the 64-bit Carrier separate.
  - Manage converters individually under **Extras → API Upgrades** (dgVoodoo2, d3d8to9, and DXVK D3D8/D3D9), choose **Follow the game** or **Force borderless fullscreen** under **Display → Fullscreen mode**, and optionally reduce first-use DirectX 8 stutter on DXVK Stable 3.2.1 in DXVK's ⚙.
  - Bridge installs follow the selected Source engine renderer (such as Portal 2's DirectX or Vulkan path) and load local Vulkan layers cleanly on direct launch without touching other games.

- **Controller tools in Extras: Anti-Deadzone & Gyro4All.** Fine-tune left and right analog sticks separately with **Anti-Deadzone** — add a drift buffer, choose the response shape, and tweak or toggle it live from the RHI Overlay. Supports offline games using XInput, DirectInput 8, Windows.Gaming.Input, and native **DualSense / DualShock 4** over USB & Bluetooth (based on [RicardoMercy's Anti-Deadzone Manager](https://github.com/RicardoMercy/Anti-Deadzone-Manager)). **Gyro4All** has moved from Game Settings to **Extras → Controller** (existing installs keep their settings).

- **Spanish translation & translation updates.** You can now select Español in **Settings → Appearance & Theme** (thanks to Chace2005), alongside updated Russian translations (evstouq) and the French Detailed Guide (Ilithy).

- **RHI.Cli and MCP.** Added `capture` / `rhi_capture`, `anti-deadzone` / `rhi_anti_deadzone`, `game-graphics` / `rhi_game_graphics` (plus `--graphics-route` on `install neural-rendering`), and `--channel async` on `reshade-settings`.

### Changes

- **Redesigned Settings page.** Replaced the long scrolling Settings wall with a clean, centered grouped sidebar (**App**, **Gaming**, **Display & GPU**, **Mods**, **System**) and 16 focused single-category pages — including a dedicated **Capture & Replay** page, a **Quick Settings** home page with your most-used toggles and quick-jump tiles, collapsible cards on multi-card pages, a compact category picker on narrow windows, and instant `Ctrl + F` / `Ctrl + K` search across every page (including collapsed cards) with auto-expand.
- **NR Nexus descriptions updated.** The Neural Rendering method card, tooltip, and setup text now describe the current feature set (DLSS SR/DLAA/RTX VSR, Auto HDR, multi-algorithm frame generation, and Reflex), 32/64-bit support, and first full download vs. incremental updates.
- **Source engine renderer detection.** Multi-renderer Source games (such as Portal 2) now list the DirectX or Vulkan paths matching the game executable, and an uninstalled recommended Source mod no longer hides Vulkan.

### Bug Fixes

- **Region recording playback (VLC & Android/Pixel AV1).** Snapped region-recorded video dimensions to 16-pixel alignment, patched AV1 sequence headers so NVENC's padded `1920×1080` max frame size matches the actual cropped dimensions (fixing tiny-corner playback in VLC and green stride corruption on Android/Pixel hardware AV1 decoders), and stripped forbidden AV1 temporal delimiter OBUs from MP4 samples.
- **5.1 / 7.1 surround audio capture.** Properly downmixes multi-channel Windows audio outputs (5.1, 7.1, quad) to stereo instead of dropping centre and surround channels.
- **Quick Switch & Resume.** Fixed a resumed game sometimes staying hidden behind the desktop (such as DX11 games like *Archolos*) by ensuring the window becomes visible and focused after switching. Resuming a suspended game from RHI now also suspends (or prompts for) any other currently running game first so two games don't run at the same time.
- **DXVK defaults & Extras status.** New DXVK installs now always default to **Lilium HDR** instead of falling back to an old saved setting from earlier versions (per-game choices in DXVK's ⚙ still apply). Also fixed the DXVK row in Extras getting stuck on **Installing...** or not refreshing immediately after installing or uninstalling.
- **NVIDIA profile executable collisions.** When two games share the same executable filename (such as *Tales from the Borderlands*' `Borderlands.exe` colliding with *Borderlands*), RHI now falls back to registering a folder-qualified path so NVIDIA applies the right profile.
- **SDR paper white.** Fixed RHI switching back to Windows brightness after an interrupted shutdown. RHI now resumes your manual setting if Windows restores the previous brightness or keeps the level you chose.
- **Classic+ scrolling.** You can scroll the game page again with the mouse over the empty space on either side of the cards.
- **Back to Games after a language change.** Fixed a crash when returning to Games after RHI restarted in Settings with screenshots ready to display in Spotlight.
- **RHI.Cli.** Fixed a race when turning the control pipe off and back on while a previous request was still finishing. RHI now verifies pipe ownership on every restart.

### Manifest Updates

- **Resident Evil 4.** RHI no longer offers the 2005 game's Luma mod for the 2023 remake.

## v2.9.7.6

### Changes

- **HSF 0.14: ANR frame generation engine and updated guidance.** Install or remove Apex Compute's ANR FG files (`HSF_anr`) from HSF's ⚙ under **Frame generation engine**, and pick **DLSS-G**, **XeMFG**, or **ANR** right there. RHI keeps RHI-installed `HSF_anr` folders up to date (preserving `nr_fg.ini`) and leaves manual copies alone on updates and uninstalls. Updated HSF's ReLimiter + Reflex 2 warning for ReLimiter 4.1.17+ and in-game DLSS Frame Generation guidance. Also supported in RHI.Cli and MCP (`component-config hsf <game> --anr install|remove`).

## v2.9.7.5

### Changes

- **20/30 FG Unlock is now DLSSG for SM86.** Find it in Extras → Games With DLSS Frame Gen on RTX 20, 30, 40 and 50 cards. Choose DLSS up to 6X or XeSS on CUDA up to 4X where the game supports it. RHI checks the GPU, NVIDIA driver and Windows GPU scheduling before installation. Reinstalling in the same game folder restores your supported settings. RHI.Cli and MCP accept both `dlssg-for-sm86` and the old name.

### Bug Fixes

- **Experimental buttons update immediately after installing ReShade.** URTI, CRCGI, FrameWarp and Reflex2Warp no longer show “Install ReShade first” until you refresh.

## v2.9.7.4

### Special Announcement — Starlit Observatory

- **See which apps are using your VRAM and drives.** Open [Starlit Observatory](https://github.com/Kronir10/Starlit-Observatory) by Kronir (Kronir10) from RHI’s top bar. Check SSD health, track drive writes with **Write Trails** or add the **Stargazer** widget to your desktop.
  - RHI downloads Starlit Observatory when you open it if needed. Manage automatic updates under **Settings → Tools & Maintenance**. Write Trails and SATA drive health ask for administrator permission.

### New — Windows HDR desktop controls

**Keep Windows HDR on and tune the desktop to suit each monitor.** If your desktop looks dim or SDR apps look washed out, open **Settings → Display → Monitors** to adjust brightness and contrast for each display.

- **Desktop EOTF Boost (experimental).** Brighten the desktop and use **Highlight roll-off** to ease the boost near peak brightness. Adjust the strength and use the peak brightness from your profile or enter your own. Boost pauses for detected games, including SDR games, and restores your original profile on exit.
- **SDR gamma correction (experimental).** Give washed-out shadows more depth. Choose gamma 2.2 or 2.4 and adjust the black floor. By default, RHI pauses correction for detected HDR games and restores your original calibration on exit. You can change when correction pauses in **Game settings**.
- **SDR paper white in nits.** Set how bright white looks in SDR apps. RHI follows Windows by default. On supported systems you can choose 80–480 nits without a calibration profile. Exiting RHI restores the previous level. Moving the Windows slider hands control back to Windows.

**Before you enable Boost or gamma correction**, select a compatible Windows HDR Calibration profile for your user account. Both options are off by default and affect the whole display, including HDR video.

### New

#### Games and graphics

- **MFG Unlock without ReShade.** In supported 64-bit games, RHI installs the standalone DLL if ReShade is absent and the add-on if ReShade is already installed. In MFG Unlock’s settings, you can switch between them, rename the standalone DLL or adjust **Sub-pixel jitter**.
  - **Add frame generation** is experimental in games without built-in DLSS Frame Generation. RHI sets up the required NVIDIA Streamline and DLSS files for you.
  - **32-bit DirectX 9 and 11 support** is also experimental. The one-click setup includes DXVK, Streamline and XeSS. Avoid using MFG Unlock in games with anti-cheat.
- **Choose the DLSS Super Resolution version for NR Nexus.** Under **Neural Rendering → SR DLL Version**, use the bundled version, choose **Latest** or pin a version for each game. This changes only NR Nexus’s copy of the DLL. Thanks to williamstosh.

#### Spotlight, overlay and Console

- **Custom Spotlight backgrounds.** Open **Spotlight settings** from the layout menu. Choose **Background bleed** to extend the game’s artwork behind the window, **Fullscreen background** for one continuous image, or **Custom image** to use a JPG, PNG, WebP or BMP from your PC.
  - In **Edit layout**, choose **Move background**. Drag to reposition the image, scroll to zoom and double-click to reset. You can adjust each game’s artwork separately.
  - Adjust **Artwork brightness** and **Card opacity** as you go. You can also make the top and bottom bars or side panels transparent, or hide the banner artwork when using a custom image. Thanks to Ilithy.
- **Controller battery in the RHI Overlay.** See battery level and charging status beside the clock, with a colour change when the battery runs low. Depending on the controller and connection, RHI shows a percentage, a battery level or wired status.
- **Built-in Console.** Click **Console** in the status bar, press **Ctrl + backtick** or add the **Console** card in Spotlight. Search the last 2,000 log lines or select **Errors & warnings** to narrow the list.
  - Build commands from dropdowns or type `RHI.Cli` commands directly. Use the Up and Down arrow keys to recall previous commands. You can install, remove or replace mods across multiple games.

### Changes

#### Speed and responsiveness

- **Faster startup and game switching.** RHI makes fewer network requests and makes fewer NVIDIA profile checks at startup. Selecting a game in the sidebar opens its details sooner. It also limits the screenshot thumbnail cache to 48 MB. Thanks to GS.
- **Smoother Vulkan installs.** RHI prepares ReShade files in the background and waits for shader deployment to finish before reporting success.
- **Faster shader checks and preset installs.** RHI scans the shader download folder once per batch and reuses shader pack lookups when games share presets. Each game keeps its own shader selection.

#### Games and graphics

- **NR Nexus HDR brightness.** Choose **Auto** to follow the display the game is running on. Set a global peak brightness or use **Display Modes** to override it per game. A value set directly in NR Nexus takes priority. RenoDX and Luma continue to use RHI’s detected peak. Thanks to williamstosh.
- **Optional DLSS Fix for Atomic Heart.** After you install RenoDX from the game card, RHI offers DLSS Fix if ReShade supports add-ons and RHI can manage `ReShade.ini`. Choose **Yes** to switch this game’s add-ons to **Global + Select**, install DLSS Fix and configure `ReShade.ini`. **DLSS Fix only works with FG Preset A.** RHI leaves your FG preset unchanged.
- **Better detection for older games.** RHI recognises DirectDraw, Glide and DirectX 10 more reliably. For Unreal Engine 1 and 2 games, it checks which renderer the game is configured to use. Thanks to williamstosh.
- **Clearer NR Nexus installs and updates.** Follow the download, file checks, extraction and installation as they happen. The status bar also shows automatic downloads. **NR Nexus guide →** opens the player wiki with setup help, compatibility tables and troubleshooting. Thanks to williamstosh.

#### Appearance and languages

- **Spotlight component controls.** Choose **Show buttons** to put Install, Info and Settings directly on the page. Choose **Compact view** to return to the smaller tiles.
- **Hide scrollbars.** Turn this on under **Settings → General → Appearance** or **Spotlight settings**. Mouse-wheel and touch scrolling still work, and Settings keeps its scrollbar. Thanks to Ilithy.
- **Recommended DLL names.** The **(Manifest)** label on ReShade and Display Commander cards and in their settings tells you when RHI’s game-specific recommendations supplied the filename.
- **New and updated translations.** Added Polish by GS and a partial Arabic translation by ds1s1s1. Ilithy updated the French translation, glossary and Detailed Guide. Thanks to juij-fun for updating Simplified Chinese.

### Bug Fixes

#### Game files and installations

- **DLSS Quick Apply.** Fixed a mix-up that could replace Ray Reconstruction with the Super Resolution DLL. Quick Apply now installs the correct file and keeps the window responsive, including in Spotlight.
- **ReShade shaders and textures.** Missing or incomplete shader packs could remove working effects from your games. RHI now preserves working copies, repairs missing files from a complete cached download when possible and checks every listed file before showing a pack as downloaded.
- **DirectX ReShade installs.** RHI restores the previous DLL if a shader fails to copy. If saving the installation record fails, RHI rolls back changes to the DLL, settings and shaders.
- **Luma and custom DLLs.** RHI checks whether another mod or a game update has changed a DLL before replacing or removing it. Thanks to williamstosh.
- **NR Nexus runtime files.** Updating a game’s DLSS or Streamline files no longer changes the copies bundled with NR Nexus. Thanks to williamstosh.
- **20/30 FG Unlock.** Failed downloads and DLL changes now leave the previous installation usable. If a file is locked or has been replaced, RHI keeps the installation record so you can retry removal.
- **Terraria.** ReShade checks the game files and both XNA links before installation. A failed link setup rolls back the changes. Uninstalling preserves your edits or restores your original INI if you haven’t changed the installed copy.
- **Older graphics converters.** ReShade changes now preserve recognised copies of dgVoodoo2, DXVK and d3d8to9 installed by hand, along with their backups. Thanks to williamstosh.
- **Removing shaders.** If a file is in use when you turn shaders off, close the game and select **Off** again. RHI can finish removing its files and restore your original shader folder. It also reports failed copies and removals.

#### Settings, notes and stability

- **Unsaved settings.** If another program locks the settings file, RHI retries your latest changes and tries again when you close it. If saving still fails, a warning stays in the status bar until the next successful save.
- **Game notes.** Closing the overlay immediately after typing now keeps your last edit. Opening the overlay or closing RHI no longer replaces a newer note from Spotlight with an older copy.
- **Display Modes.** If some settings fail to restore, RHI remembers them across restarts. Turn the mode off again to retry just those settings. RHI prevents deletion while a restore is pending and lists failures separately when you switch all games.
- **Quick Switch and overlay pause.** If suspending a game fails partway through, RHI restores its video memory so the game can resume. RHI also blocks suspension when it detects Easy Anti-Cheat, BattlEye, VAC or another anti-cheat flag. Thanks to GS.
- **Closing RHI.** Fixed a hang while saving the game library on exit and a crash when quitting from the system tray. Thanks to GS.
- **Refresh and crash reports.** Fixed a pause during NVIDIA profile checks on Refresh and crashes involving the taskbar’s Recent games list and diagnostic logging. RHI is less likely to report a freeze after the PC wakes up. Thanks to GS.

#### Updates and multiple installations

- **Games owned on multiple stores.** Presets, shaders, recommended ReShade versions and **Update All** exclusions now apply to the selected copy. Choosing **Stable** sticks after a restart or Refresh. Update indicators and warnings about unreleased Luma mods also stay with the right copy.
- **Update indicators.** **Update All** clears Nexus alerts only for successful installations. When an automatic update succeeds after you close a game, its update alert stays cleared after restarting RHI.
- **DOF Fix.** RHI checks the build installed in each game. Updating one copy leaves the others marked for update. A failed download keeps the working file and the pending update. You can still install a cached build offline.
- **Bulk presets and INI files.** Installed games stay selectable while updates are pending. The preset picker identifies duplicate titles by store and reports how many installs succeeded, partially succeeded or failed. It offers shaders only for presets that copied successfully.
- **Installed versions.** OptiScaler now shows the version installed in each game, including recovered Nightly, F5 and DLSS NR installations. The RTX Encore summary no longer shows a downloaded version as installed.
- **Red Dead Redemption 2 and Max Payne 3.** Reapplying ReShade settings uses the correct template and keeps **End** as the overlay key, even if you set a different global shortcut.
- **ReShade DLL names after Refresh.** Games that require a specific filename, such as `dinput8.dll` for 007 First Light, keep it during installs and updates.

#### NVIDIA driver settings and DLSS

- **NVIDIA profile backups.** Exports include DLSS and Streamline overrides and FPS caps without copying global settings into each game. Importing no longer creates an extra display-colour profile. Restored or reset global settings now survive a Resizable BAR reload. Thanks to GS.
- **NVIDIA Override and frame generation.** RHI waits for the driver to save your override and restores the previous setting if a DLL swap fails. Setting **MFG Dynamic Target FPS** to **Off** uses your global setting. Thanks to GS.
- **NVIDIA game profiles.** RHI now finds the correct driver profile for games with executables in subfolders, including Final Fantasy VII Rebirth. Thanks to GS.
- **Remove NVIDIA App override limits.** RHI leaves unrecognised databases alone, keeps your original backup and respects NVIDIA services you had stopped. Thanks to GS.
- **Original DLSS and Streamline versions.** The first game you open now shows the correct **Default** version, including when RHI stored the original files in a backup archive. Thanks to GS.
- **Custom DLSS render scale.** You can change the value repeatedly without switching games.
- **Driver settings and updates.** Fixed incorrect readings for Resizable BAR limits, shader cache when disabled and output colour depth. The driver update banner now appears on the first game as soon as the check finishes. Thanks to GS.

#### Interface and Spotlight

- **Manually added games.** ReShade, ReLimiter and Display Commander settings are available immediately when you add a game without DLSS.
- **Spotlight screenshots.** If the folder in `ReShade.ini` is empty, Spotlight checks the game’s RHI screenshot folder. The card also refreshes after installs and updates.
- **Changing languages.** RHI downloads the latest translation before restarting. Returning to Games after a restart into Settings no longer leaves the list stuck on loading placeholders. Thanks to GS.

### Manifest Updates

- **DOOM Eternal.** Steam copies now launch through Steam by default. The Sandbox launch option is unchanged.

### RHI.Cli and MCP

- **New commands.** Use `monitor gamma` for SDR gamma, Desktop EOTF Boost and SDR paper white. Use `component-config nr-nexus` with `--sr-version` for NR Nexus and `starlit-observatory` to manage Starlit Observatory. These controls are also available through MCP.
- **DLSS commands.** `dlss quick-apply` uses the same defaults and safety checks as the button in RHI, reports failures and requires `--force` for VAC games. Quick Apply skips DLSS 1.x. For those games, `dlss batch-deploy` also leaves Ray Reconstruction and Streamline alone.
- **Suspend and resume.** `game suspend` and `game resume` now work from the command line and MCP.

## v2.9.7.3

### Bug Fixes
- **Unity Upscaler Bridge allowed on OptiScaler 0.9 Stable.** Unity Upscaler Bridge now requires an OptiScaler Nightly (0.10) build and is blocked with a clear message when OptiScaler 0.9 Stable is installed. Switching OptiScaler from Nightly back to 0.9 Stable also no longer copies Unity Bridge back into the game.

## v2.9.7.2

### New
- **DLSS, FSR, and XeSS in more Unity games.** [Unity Upscaler Bridge](https://github.com/cdozdil/UnityUpscalerBridge) by cdozdil is now in **Extras**, under OptiScaler, for Unity games that only have TAA or no TAA at all. Install OptiScaler, then Unity Bridge, and pick the upscaler in OptiScaler's menu.
  - Many games get DLAA (better anti-aliasing at native resolution) rather than more FPS. Click **Info** on its row for the list of tested games.
  - Force TAA, render scale, Reflex, and more are in its ⚙. RHI keeps it updated and keeps your settings, also when you switch OptiScaler versions.
  - RHI.Cli and the MCP tools can install, remove, and configure it (`unity-upscaler-bridge`), and Tune presets can include it.

### Changes

#### Spotlight & Controller
- **Big Picture-style controller navigation in Spotlight.** Navigating custom Spotlight layouts with a controller now works smoothly across any arrangement, including the movable Games list box. Press **LB / RB** to jump straight between visible sections (with a section name pill), move cleanly across staggered sections with the D-pad with no dead ends, and easily spot where you are with an accent border glow and a bolder focus ring.
- **Quick Apply right on the DLSS / Streamline tile.** Games with DLSS or Streamline now show a compact **Quick Apply** button on the top line of the **DLSS / Streamline** tile in Spotlight, so you can apply your defaults in one click without opening the panel.

#### Frame Generation & Neural Rendering
- **Universal MFG Unlocker 1.8.1 & MFG Unlock 2.0: DLSS and frame generation in games without DLSS.** Both mods can now add DLSS/DLAA and frame generation to 64-bit DirectX 11, DirectX 12, and Vulkan games that don't have DLSS (including 2D games), and now sit under **Frame Gen for Any Game** in Extras alongside HSF and RTX Encore. RHI installs Universal MFG Unlocker's NVIDIA Streamline files for Vulkan games without DLSS, and updates MFG Unlock's ⚙ for DirectX 11 and 2.0's Add frame generation.
- **NR Nexus 2.0.** NR Nexus's ⚙ now matches the new version: pick the frame generation algorithm first, then how frames are output.
  - **Dynamic** is a new choice for the Streamline multiplier, with its own maximum and target frame rate (requires NR Nexus 2.0+ and a supported GPU and driver).
  - Higher multipliers: NVIDIA VFG up to 8x with Nexus output, and XeSS-FG up to 6x with Intel SDK or Nexus output.
  - RHI also installs NR Nexus's ReShade effect so you can drag and tick it in ReShade's effect list to choose where Neural Rendering runs.
  - Also supported in RHI.Cli and the MCP tools (`component-config nr-nexus`).
- **Smaller, safer NR Nexus updates.** For releases that offer a Core package, RHI reuses matching runtime files across games and versions instead of re-downloading the full package every time (a first install still uses the full package once). If an update fails, the previous game install and its selected NR DLL stay safely in place (thanks to williamstosh).
- **MFG Unlock: NVIDIA Reflex 2 Frame Warp.** A new switch in MFG Unlock's ⚙ turns on NVIDIA Reflex 2 Frame Warp for quicker-feeling aim and adds the NVIDIA file it needs (64-bit DirectX 12 games with DLSS on RTX cards; marked work-in-progress by the author). Also available in RHI.Cli and the MCP tools (`component-config mfg-unlock`).
- **RTX Encore: faster Ray Reconstruction on RTX 30.** Its ⚙ now has an **RR Performance** switch for faster Ray Reconstruction on RTX 30 cards.

#### Driver Settings & Safety
- **NVIDIA Vulkan/OpenGL Present Method & DXVK as Native.** Set **Vulkan/OpenGL Present Method** (Auto, Prefer native, Prefer layered on DXGI Swapchain) globally in **Settings → Driver Settings** or per game in **Driver Settings** (shown on Vulkan, OpenGL, and DXVK games), plus global **DXVK as Native** (Off, Standard, Alternative) in **Settings → Driver Settings**. Lets you enable DXGI swapchain layering for Windows HDR and overlays without opening NVIDIA Control Panel, and cleanly removes the override when set back to default. Also available in RHI.Cli and the MCP tools (`driver-settings --present-method`, `settings set --global-present-method`, `--global-dxvk-as-native`).
- **Clearer anti-cheat warning at the bottom of the window.** Now covers every kind of mod and tells you when the open game uses Valve Anti-Cheat (VAC), ships with Easy Anti-Cheat or BattlEye, or is on RHI's anti-cheat list. Also shown in game status in RHI.Cli and the MCP tools.

#### Experimental Mods
- **URTI for Unreal Engine games.** URTI now comes in two builds and RHI picks the right one automatically: v109 for Unreal Engine games (ambient occlusion and reflections that work with DLSS) and v108 for Red Dead Redemption 2 and other games. You can switch builds in its ⚙.
- **CRCGI 4 settings.** CRCGI's ⚙ now matches version 4 (Shadow Amount is now Occlusion Amount, with updated defaults), and the pixel shader build also gets CRCGI's add-on for keeping the effect off the game's interface.

#### Translations
- **French and Russian translations** brought up to date (thanks to Ilithy and evstouq).

### Bug Fixes
A full check of RHI turned up around 90 bugs, most of them small or rare. These are the fixes you may notice.

#### Your files and other mods
- **Dropping a file from Downloads onto RHI could delete it.** In Admin Mode, dragging a mod onto RHI from your Downloads folder (or your chosen watch folder) deleted the file instead of installing it. Dropped files are now always kept, and a drop never replaces another file with the same name.
- **Changing a DLL name could delete another file.** Giving ReShade or OptiScaler a DLL name that was already in use deleted that file, even if it belonged to the game or another mod. RHI now backs it up and puts it back later, or tells you which component is using the name.
- **Components overwriting or deleting each other's DLLs.** Installing or removing DXVK, dgVoodoo2, ASI Loader, or the ShortFuse Neural Rendering method could replace or delete a DLL that belonged to another mod. RHI now leaves those files alone and tells you if something has to be removed first.
- **Luma replacing a game's own files.** Installing a Luma mod could overwrite files such as the game's XeSS or FSR DLLs, and uninstalling Luma then deleted them. RHI now backs them up and puts them back, also when OptiScaler is installed in the same game.
- **Uninstalling OptiScaler could remove a game's own files.** When RHI had no record of which files OptiScaler added (for example after an install that failed part-way), it could delete the game's own copy of a file with the same name, such as `libxess.dll`. RHI now only deletes files it knows it added, and keeps the game's file if removing Luma had already put it back.
- **MFG Unlock or DLSS 5 shown as the RenoDX HDR mod.** Games with only one of these add-ons could show RenoDX HDR as installed, and removing it there deleted the add-on. RHI now tells them apart and corrects affected games when it starts.
- **Dropped add-ons getting deleted or mixed up.** Dropping an add-on that was already in the game folder deleted it, and dropping any other add-on on a game made RHI treat it as the game's RenoDX mod. Both now work as you'd expect.
- **Luma downloads deleted before they were installed.** A Luma archive in your watch folder was deleted even if you cancelled the install or it failed. It's now only deleted once it's installed.
- **Your own backups deleted by automatic backups.** Automatic backups keep the newest 5, but backups you made yourself counted too and could be deleted. RHI now only cleans up automatic ones. Backups made before this version are all kept.
- **Automatic updates overwriting your DLL.** Updates to Universal MFG Unlocker and 20/30 FG Unlock could overwrite a different DLL you had put in their place.

#### Your settings
- **Settings coming back after you cleared them.** Default DLSS and Streamline versions and presets, HDR monitors, the target resolution, the add-on watch folder, and a few others returned after restarting RHI.
- **Luma updates turning HDR back on.** Updating or reinstalling a Luma mod also reset the game's peak brightness. Your settings are now kept.
- **ReLimiter updates replacing a game's own target FPS** with the one from Settings.
- **"Keep ReShade.ini updated" ignored in some games.** Set to No, it's now respected in Vulkan games, in Terraria, with Luma, and when you install or remove DXVK.
- **OptiScaler version changes turning Update All back on** for games you had left out of it.
- **Renamed games losing their name and settings** when the store moved them to another folder or drive. Games you renamed before this version need renaming once more for this to work.
- **Settings changes occasionally not being saved** when several things changed at once.

#### DLSS, Neural Rendering, and NVIDIA
- **Restore leaving some NVIDIA driver settings behind.** **Restore DLSS/SL**, restoring driver settings, and resetting all profiles now also put Enable Streamline Override, Forced Model Preset Profile, and Fixed Frame Generation Count back to your global settings. `dlss restore` in RHI.Cli and the MCP tools now also resets frame generation and driver overrides.
- **DLSS not found in games with very many folders**, such as DCS World. Since v2.9.7, RHI could stop searching before it reached the folder with the game's DLSS files. Affected games are scanned again automatically.
- **NR Nexus: XeSS-FG Tensor Core turning itself back on.** NR Nexus 2.0 turned it on again the first time a game started, even if you had set it to Off in the ⚙. Your choice now stays.
- **Automatic DLSS updates giving up on a game** after one failed update, for example because the game was running. RHI now tries again at the next start.
- **Restore not available when only Streamline was changed**, and undoing Tune bringing back the wrong Streamline version.
- **Resets blocking your global NVIDIA settings.** Restoring a game's DLSS settings could write "off" into its NVIDIA profile, so your global setting no longer applied.
- **VSync "App Controlled" and power mode "Optimal Performance" having no effect** when a global setting was forced.
- **Saved DLDSR states changing other monitor settings**, such as digital vibrance.
- **Neural Rendering DLL versions.** NR Nexus updates no longer replace the version you picked, and changing the version no longer breaks the NR Cost Scaler.
- **Removing DLSS5 Feeder or DLSS5 Tool.** Removing Feeder no longer deletes the DLSS file OptiScaler uses or a dgVoodoo2 you installed yourself, and DLSS5 Tool no longer leaves its DLLs behind.
- **NVIDIA settings not saving for some games.** ReBAR, Low Latency, and RTX HDR changes that need administrator rights now work for games with characters such as ™, ®, or ö in their name, and for Windows user names with an apostrophe.
- **ReBAR changes shown as saved when they weren't.** RHI now checks whether the NVIDIA driver accepted the change.

#### OptiScaler
- **OptiScaler NR PreSR MFG not updating past v0.10.0.** RHI downloaded the optional RTX 20/30 add-on instead of OptiScaler itself, so newer versions failed to install.
- **OptiScaler shown as removed when it wasn't.** Uninstalling it while the game was running cleared its settings but removed nothing. RHI now tells you to close the game and keeps the settings.
- **Failed installs breaking ReShade.** If installing OptiScaler fails, or a Nightly build you picked can't be downloaded, RHI now leaves ReShade and the game's files as they were.
- **Two OptiScalers in one game.** Reinstalling one that you had installed by hand, or that had another DLL name, could leave a second copy or bring the old one back on uninstall.
- **A read-only `OptiScaler.ini` stopping installs and updates halfway.**
- **Old files left behind** when a new OptiScaler build had fewer files than the one before.

#### ReShade and mods
- **Custom ReShade in Vulkan games.** Replacing the DLL in your Custom folder now updates Vulkan games too, and choosing Custom before the Vulkan layer is installed now uses your DLL instead of Stable.
- **ReShade not loading after going back to its default DLL name** in DirectX 9 and OpenGL games.
- **Administrator prompts in the background.** Without Admin Mode, a new ReShade build for Vulkan games could bring up a prompt while you were doing something else, or at every start. RHI now asks once per build, when it starts or you refresh.
- **Missed ReShade updates.** A new build with the same file size is now found, and Update All no longer says "Up to date" when the Vulkan layer couldn't be replaced.
- **Add-ons changed in hidden games** when RHI started or refreshed.
- **Two RenoDX add-ons loading at once** after an update changed the file name, or after switching UE-Extended.
- **Nexus downloads failing quietly.** Mod Manager links for Luma mods now open the normal download page, and RHI tells you if it can't install a link or if ReShade is missing.

#### DXVK and Extras
- **CRCGI 4 not working with the pixel shader build.** RHI left out most of the effect's files, so ReShade couldn't load it. Games that have it are repaired at the next update check.
- **CRCGI 4 in games with an older ReShade.** CRCGI 4 needs ReShade 6.9 and can crash the game without it. RHI now asks you to update ReShade first, and games with an older ReShade keep the CRCGI they have.
- **URTI not installing.** Since its new version for Unreal Engine games came out, RHI couldn't find URTI's download any more.
- **RTX Hair setting ignored by Universal MFG Unlocker 1.8.** The mod moved its settings into a folder of its own; RHI now reads and writes them there.
- **Failed DXVK installs leaving a game half-changed.** If installing DXVK in a DirectX 10 or 11 game fails, RHI now puts the game's files and ReShade back as they were. Files backed up by an earlier failed install are restored on uninstall again.
- **DXVK replacing an existing `dxvk.conf`.** RHI now backs up a `dxvk.conf` that was already in the game folder and restores it when you uninstall DXVK.
- **Reinstalling DXVK always failing** in DirectX 8 and 9 games.
- **Removing DXVK changing ReShade.** It could install ReShade in a game that never had it, or bring back a different version.
- **Frame generation mods and RTX Encore shown as removed** when the game was running and their DLL was still there.
- **Downloads that could hang while unpacking** ReShade, Lilium's DXVK, or OptiScaler nightly builds.

#### Launching, controller, and display settings
- **2026 Steam Controller over Bluetooth** not responding cleanly or fighting the mouse cursor. RHI now suppresses hardware Lizard Mode while in focus (automatically restored when you switch away) and detects Bluetooth connections even when a wireless dongle is also plugged in.
- **HDR, resolution, and display layout staying changed after a failed launch.** If a game doesn't start, for example because you cancel its administrator prompt, RHI now switches your display settings back. The same goes for launches you cancel in Steam, Epic, or Xbox.
- **Launch doing nothing when the store runs as administrator.** RHI now tells you why the game can't start.
- **Display settings wrong after switching games.** Quick switching, resuming a game that wasn't started from RHI, or starting a game just after closing another could leave the wrong HDR, resolution, or display layout on.
- **Games stuck on Running or Suspended.** This happened with games started outside RHI once they'd been suspended, and with some older Unreal games in a custom library folder.
- **A suspended game coming back over the one you're playing.** It now waits until no other game is running.
- **Suspended games getting stuck.** If RHI isn't allowed to resume a game that runs as administrator, the game now stays in the suspended list so you can turn on Admin Mode and try again.
- **Shortcuts and jump list entries doing nothing** when your library took more than two seconds to load.
- **"Minimise while a game runs" no longer working** after a game closed while another was suspended.
- **Safe mode losing track of your mods.** If RHI's list of set-aside mods can't be read for a moment or gets damaged, RHI no longer overwrites it and can restore it from a backup. Saved display layouts are protected in the same way. Automatic updates also wait until safe mode ends.

#### The same game from two stores
- **Changes going to the wrong copy.** If you own a game in two stores, DLSS and Streamline changes, ReShade add-ons, and dropped mods could go to the other copy, and Refresh could switch pages. Everything now applies to the copy you have open, and the list for dropped mods shows each copy's store.

#### Game library
- **Refresh not really rescanning a game.** A wrong folder, engine, or 32/64-bit result could stay. Full Refresh now takes a little longer because it checks every game properly.
- **Graphics API not going back to Auto.** RHI kept the one you had picked, even after a restart.
- **Games listed twice** after their store changed their name.
- **Steam games losing Steam launch and last played** when EA or Ubisoft also listed them.

#### RHI.Cli
- **More accurate results.** `check-updates` now always checks, `update` no longer changes the ReShade shared by your other Vulkan games against their settings, and `launch` and `dlss-batch-deploy` report failures correctly. `--vsync global` is new.

### Maintenance
- **Safer Admin Mode.** Other programs can no longer swap the files RHI runs as administrator while the Windows prompt is open, and RHI only accepts requests from your own Windows session.

## v2.9.7.1

### New
- **Suspend & Resume games (Quick Resume style).** Pause a running single-player game at 0% CPU and GPU, free its memory, and jump straight back in whenever you're ready — up to 2 suspended games and 1 active (3 games total).
  - **Best experienced with the RHI Overlay.** Using the **RHI Overlay** makes Suspend & Resume feel seamless: suspend your current game right beside **Back to game**, swap straight to a suspended game in one click from **Quick switch**, or launch one of your 5 **Recently played** games behind a full-screen artwork loading splash so you never drop back to the desktop.
  - **Switch without opening the overlay.** Press the global **Quick Switch hotkey** (default `Ctrl` + your overlay hotkey, e.g. `Ctrl + Alt + \``, configurable under **Settings → Overlay, Quick Switch & Achievements**) to cycle through your suspended games behind a smooth full-screen artwork transition. You can also suspend and resume from the **Launch** menu, right-click menu, `RHI.Cli` (`game suspend` / `game resume`), and MCP (`rhi_suspend_game` / `rhi_resume_game`).
  - **How to turn it on.** **Quick Switch** is off by default — turn it on globally under **Settings → Overlay, Quick Switch & Achievements**, or opt individual games in or out under each game's **ReShade ⚙ → Shaders and addons**. RHI automatically installs its bundled Quick Switch ReShade add-on so DirectX 12 games release their VRAM when suspended, DirectX 10/11 games trim GPU memory, and DirectX 9, OpenGL, and Vulkan games pause and resume cleanly.
  - **Automatic handoffs and safety.** Closing a running game while another is suspended automatically resumes the suspended game instead of returning to the desktop (and RHI won't steal focus while a game is running or suspended). Launching a new game while one is running offers to suspend the current game, Spotlight covers show an amber **Suspended** badge with parked VRAM usage, your display layout / HDR / resolution are restored on suspend and re-applied on resume, and suspended games stay safely parked across RHI restarts and updates.
- **NR Nexus in Neural Rendering.** [NR Nexus](https://github.com/williamstosh/DLSS5-NR-Nexus) by williamstosh is now available under **Neural Rendering** (and in Tune presets, `RHI.Cli`, and MCP as `nr-nexus`). Works in 64-bit DirectX 11, DirectX 12, and Vulkan games with no native DLSS required, bringing multi-pass DLSS 5 Neural Rendering (with RTX 20–50 runtime bundled), Foveated NR, DLSS SR / Optical-flow DLAA, and Multi-Frame Generation (NVIDIA VFG, XeSS-FG, DLSS-G, FSR FG). Includes a **⚙** button beside Install to pre-configure Frame Generation before launching, downloads on demand (~445 MB), supports version pinning and auto-updates, and removes all companion files cleanly on uninstall.
- **Reflex2Warp: NVIDIA Reflex 2 Frame Warp in DLSS games (Experimental).** Turning the camera feels as smooth as your display's refresh rate, even when the game runs at 30 fps: between frames, Reflex2Warp by JeanueOW shifts the image to match your mouse, gamepad, or movement input while keeping the HUD still where it can. Works with DLSS Frame Generation. Find it under **Experimental → Reprojection**: RHI installs the add-on and NVIDIA's Frame Warp file next to the game's DLSS, keeps it updated, and puts the main settings in its ⚙. For 64-bit DirectX 12 games with DLSS, a GeForce RTX card, and ReShade 6.8 or newer (single-player only). Also in `RHI.Cli` and MCP as `reflex2warp`.
- **HDR Bridge: HDR games on an SDR monitor.** [HDR Bridge](https://github.com/danyalziakhan/hdrbridge) by Danyal Zia Khan lets a game enable its HDR output on a monitor without HDR, then tone maps the picture back to SDR with an adjustable curve. Find it under **Extras → HDR on SDR Monitors**: RHI installs the add-on next to ReShade, adds it to `ReShade.ini`, and keeps it updated. Its ⚙ includes tone mapping on/off, preset, and borderless fullscreen. For 64-bit DirectX 11 and 12 games with ReShade. Also in Tune presets, `RHI.Cli`, and MCP as `hdr-bridge` (thanks to sterno900).

### Changes
- **HSF 0.13: Reflex 2 ready to use.** HSF 0.13 adds NVIDIA Reflex 2 Frame Warp (beta) for DirectX 12 games with DLSS, but doesn't include NVIDIA's `nvngx_latewarp.dll`. RHI now places that file where each game expects it (its Streamline folder if it holds DLSS, otherwise its DLSS folder), saving an extra restart and delivering it automatically with the 0.13 update. Copies shipped by the game are never replaced, and uninstalling HSF only removes copies RHI or HSF added. Turn on **REFLEX 2 BETA** in HSF's menu — the HSF ⚙ shows the file location and notes that ReLimiter isn't supported with Reflex 2 yet.
- **Main display on launch.** **Display layout on launch** has a new **Main display** choice for each of your displays. All displays stay on while the one you pick becomes Windows' main display for the game — handy for games that always open on the primary monitor. Set it globally, per game, or per display mode (such as your TV in TV mode). RHI restores your original main display when the game closes, even after a crash. Also in `RHI.Cli` and MCP as `main <monitor>` (thanks to Kamareka).
- **Update a tuned game after editing its preset.** Clicking **Tuned** on a game that no longer matches its Tune preset now shows what changed and offers **Update** (applying only the differences) or **Remove tuning**. Removing tuning later still restores the game to how it was before you first tuned it. Also in `RHI.Cli` (`tune game "<game>" --update`) and MCP (thanks to Recoincidence).
- **VRR and custom frame rates in Tune presets.** **Dynamic Target Frame Rate** and **FPS limit** in the Tune preset editor now offer the same VRR caps (such as 138 FPS for a 144Hz display) and **Custom…** (20–1000 FPS) as the game page, also in `RHI.Cli` and MCP. Previously saved values are kept (thanks to Recoincidence).
- **Faster RHI Overlay opening and screenshot loading.** The overlay now opens and focuses immediately (loading the Home, Quick switch, and Recently played controls first and heavier panels right after), decodes 8 screenshot thumbnails per page with faster scaling, cancels pending decodes when closed, and caches thumbnails in memory so reopening the overlay shows screenshots instantly.
- **Faster Shaders & Addons dialogs.** Opening **Shaders** or **ReShade Addons** from the top bar no longer stalls for several seconds: ReShade Addons opens immediately from the already-loaded list, and Shader Packs checks pack status in the background and builds per-file checkboxes only when you expand a pack.
- **Top bar in the title bar.** A new option under **Settings → General → Appearance → Top bar in title bar** merges RHI's top bar into the Windows title bar for an extra row of vertical space. Windows' minimise, maximise, and close buttons stay at the top right, and dragging empty space moves the window. Off by default (thanks to Ilithy).
- **Layout switch is now one button.** The Classic+ / Tabs / Spotlight switcher in the top bar is now a single button showing the current layout with a drop-down menu, freeing up space in the top bar (thanks to Ilithy).

#### Translations
- **Help → Guide opens in French.** When RHI is set to French, **Help → Guide** now opens the French Detailed Guide, translated by Ilithy. Other languages continue to open the English guide.
- **French, Russian, and Simplified Chinese translations** brought up to date, including Quick Switch, OpenXBL, and the Nexus Mods key (thanks to Ilithy, evstouq, and juij-fun).

### Bug Fixes
- **Remakes mixed up with the original game.** Steam games that share a name with an older release now match their own PCGamingWiki page instead of picking up the original's link, config folder, engine, or graphics API (for example Dead Space (2023), Resident Evil 4 (2023), and Prey (2017)) (thanks to Recoincidence).
- **Engine.ini HDR and Config folder using the wrong Documents path.** Games whose config folder lives in Documents (such as Octopath Traveler, Final Fantasy VII Remake/Rebirth, Dragon Quest XI S, and Borderlands 3) now resolve your real Windows Documents folder when it has been moved, localized, or redirected by OneDrive instead of writing to `%USERPROFILE%\Documents` (thanks to fernandofreije).
- **RenoDX's UE and Unity add-ons re-downloading on update checks.** GitHub can attach several version tags to the same file, and RHI previously remembered only the last one. It now remembers every tag seen for your installed build so unchanged add-ons aren't re-downloaded, while real updates are still detected by comparing the file itself (thanks to S1l3ntSN00P).
- **Display Commander asking for an update when already up to date.** Display Commander's update check now compares each game's installed DLL version individually against GitHub and clears stale update badges when current (thanks to PYRO).
- **dgVoodoo2 not picking up the latest GitHub release.** Standalone **Extras → dgVoodoo2** installs and the dgVoodoo2 ⚙ version picker now fetch live releases from GitHub (such as v2.87.8) instead of only reading the manifest list (thanks to PYRO).
- **GTA Definitive Edition and other dashed titles missing their RenoDX settings.** Games whose database entry uses an en-dash, em-dash, or curly apostrophe (such as Grand Theft Auto III / Vice City / San Andreas – The Definitive Edition) now match store titles that use regular hyphens or straight quotes, so their SDR/HDR Upgrade Path and INI overrides apply properly on install.
- **Wrong Luma mod offered for Dead Space (2023).** Dead Space Remake (64-bit) is no longer matched to the 32-bit 2008–2013 Dead Space Trilogy Luma mod (thanks to grigger74).
- **ZeroHook blocked by antivirus showing the wrong message.** When antivirus software blocks ZeroHook, RHI now tells you clearly and explains how to allow it instead of reporting a download mismatch, and stops automatically re-downloading the blocked version (thanks to DiegoBishamon).
- **Classic+ not showing that a game is running.** The **Launch** button in Classic+ now switches to **Running** while a game launched from RHI is active and **Resume** while it's suspended, matching Tabs and Spotlight, and returns to **Launch** when the game closes (thanks to Recoincidence).
- **ReBAR always showing Auto as the default on a game's page.** "(Default)" under **Driver Settings → ReBAR → Enable** now reflects the default you chose in **Settings → Driver Defaults** (thanks to Recoincidence).
- **Search only finding features by their English names.** When RHI is set to another language, the search box now also matches localized feature names (for example `Optimisé` or `Rendu Neural` in French, with or without accents), while English terms continue to work (thanks to Ilithy).
- **"Changed since …" missing on beta updates.** Beta patch-notes headings with or without `.0` (such as `v2.9.7.0 Beta 3`) now match reliably when building the **Changed since** summary at the top of What's New.

### Manifest Updates
- **Sea of Thieves** is shown in RHI again so you can manage its driver settings, with a warning before installing ReShade or Luma that using ReShade there can result in an account ban (thanks to Recoincidence).
- **Fall Guys** is now detected as 64-bit.

## v2.9.7

### New
- **Download RenoDX and Luma mods from Nexus Mods inside RHI.** Add your personal Nexus Mods API key under **Settings → Accounts & Data → Nexus Mods**. With Nexus Premium, RHI downloads and installs RenoDX and Luma mods for you without leaving the app. With a free account, RHI opens the exact file's download page, so you only have to click Download once.
- **Xbox achievements for newer games.** The Xbox app no longer keeps achievements on your PC for newer games (The Precinct showed none). Add your own free OpenXBL key from xbl.io under **Settings → Overlay & Achievements → Achievements** (under the Xbox switch) and RHI reads your achievements from your Xbox account instead, with unlock dates, rarity and Gamerscore. Without a key, RHI works as before.
- **New language: Maltese.** Pick **Malti** under **Settings → General → Language**. It downloads by itself, so you don't need an RHI update to get it. It's machine-translated, so corrections from Maltese speakers are very welcome.

### Spotlight
- **Move and resize the games list.** In the games list ⚙, choose **Games list → On the page (movable)**. The list becomes a box you can drag anywhere and resize in **Edit layout**, so you can, for example, stretch the banner across the full window above it (thanks to Mohadib).
- **Saved layouts.** Save, load and delete your own Spotlight layouts under **Saved layouts** in the games list ⚙.
- **Always show filters.** Tick **Always show filters** in the Filters button to keep the filter chips on the page.
- **Component buttons on the page.** Tick **Show buttons on page** in the Components slide-out to show the full component cards on the page instead of in the slide-out.

### Changes
- **Better game and mod detection.** RHI picks the right game executable and Unreal Engine folder more often, no longer lists Steam tools, soundtracks, DLC or optional Xbox packages as games, and matches games to mods more strictly (it now knows "II" and "2" are the same, and tells remakes apart by year), so games aren't linked to the wrong mod. dgVoodoo2 now downloads straight from its GitHub releases.
- **More thorough DLSS scanning.** RHI now finds DLSS and Streamline files deeper inside Unreal Engine plugin folders, while skipping mod and cache folders so scanning stays quick.

#### Translations
- **Russian translation** brought up to date (thanks to evstouq).
- **French translation** brought up to date, with clearer wording in many places (thanks to Ilithy).

### Bug Fixes
- **HDR turning off when a game starts through a launcher.** Games that restart themselves through Ubisoft Connect, the EA app, Rockstar Launcher or Steam no longer turn HDR off (or undo display settings and safe mode) before the real game opens. RHI now waits for the launcher to hand over to the game, and still undoes them quickly when a game really closes (thanks to DiegoBishamon).
- **Files updated even with automatic updates off.** With **Settings → General → Automatic component updates** off, RHI no longer updates components on startup or in the background, and no longer takes over the ASI Loader that some mods ship (`winmm.dll`, `version.dll` and others) (thanks to Erik).
- **Wrong game shown after automatic updates.** When automatic updates or Update All updated other games, the game page could jump to the last game updated while the list still showed the game you had selected. The page now stays on your game.
- **BFI Presenter not installing or updating from 1.0.72.** BFI Presenter renamed its downloads in 1.0.72, so RHI couldn't find them. RHI now recognises both the old and new names (thanks to FPChaim).
- **Luma update that kept coming back.** Luma mods that are only on Nexus Mods (such as Mass Effect: Andromeda) showed an update whenever their Nexus page changed, even after you installed the newest file. With a Nexus Mods API key, RHI now compares the actual files, and a Luma archive you drop on the game is recognised as the file it came from. Without a key, installing or clicking Update clears it until the page changes again.
- **RTX Video showing "Unsupported".** Without the NVIDIA App, turning RTX Video Super Resolution or RTX Video HDR off could make RHI show it as unsupported until you turned it back on in NVIDIA Control Panel. Both now stay available on RTX graphics cards (thanks to DiegoBishamon).
- **Generic Unreal Luma missing for some games.** The generic Unreal Engine Luma mod is now offered for every Unreal Engine 4 game. Games that only list DirectX 12 (such as BLACKTAIL) didn't get it before.
- **ReShade install stopping with "file already exists".** This could happen when two shader updates ran on the same game at once. RHI now keeps the file and carries on.
- **Shader pre-compile stopping after an NVIDIA driver update.** After an Express driver install, NVIDIA's background shader compiling kept using the old driver and stopped working once Windows removed it. RHI now points it at the current driver when it starts, and **Compile now** finds NVIDIA's compiler on more PCs.
- **Wrong graphics API for some games.** When PCGamingWiki lists only Vulkan or only OpenGL for a game, RHI now uses that instead of guessing from the game's files (Enshrouded showed DirectX 12 instead of Vulkan). Your own Graphics API choice in the game's settings still comes first.
- **Games pointing at the wrong folder.** Games where RHI had remembered a bonus-content or secondary folder (such as SILENT HILL: Townfall's `BonusApp`) now switch to the main game folder by themselves. A pinned Streamline version that was later renamed now falls back to the matching version.
- **ASI Loader missing from the Extras summary.** On some games, the Extras summary (and the Tune this game tile in Spotlight and Tabs) left out an installed ASI Loader.
- **Installer on Windows on ARM.** RHI Setup no longer says the .NET 10 Desktop Runtime is missing on ARM PCs that have the x64 runtime installed.

### Maintenance
- **Smaller installer.** RHI Setup no longer includes a debugging file RHI doesn't need (about 2 MB).
- **New manifest file.** RHI now reads its game fixes and settings from a new file that matches game names regardless of ™ symbols and punctuation. Older RHI versions keep using the old file.
- **Fewer silent errors.** A few failures RHI used to ignore without a trace now show in the session log, so problems are easier to track down.

### Manifest Updates
- **Acuity shader pack:** Acuity by Marshallv423-ss is now in the shader pack list (Extra). It sharpens soft images without halos or colour fringes, and is tuned for DLSS, XeSS and FSR.
- **Assassin's Creed (Director's Cut):** now gets its own RenoDX mod. When detected as "Assassin's Creed" (for example on Ubisoft Connect), it was given Assassin's Creed Rogue's mod.
- **CODE VEIN II:** OptiScaler compatibility info from the OptiScaler wiki now shows.
- **The Precinct:** DLSS swaps now go to the file the game actually uses (`Precinct_Data\Plugins\x86_64`).

## v2.9.6.10

### New
- **Uninstall games from RHI.** Right-click a game and choose **Uninstall game…**. RHI uninstalls it, removes its mods and moves the game folder to the Recycle Bin.
  - **Your mods, screenshots and any saves in the game folder go to the Recycle Bin with it.** Empty the bin to free the space.
  - **Steam, GOG and Xbox** games are uninstalled without another question from the store. Steam closes while RHI does it and then opens again. Tick **Let Steam uninstall it instead** if you'd rather have Steam do it.
  - **Epic, EA app, Ubisoft Connect, Battle.net and Rockstar** open their own uninstaller. If you cancel there, nothing changes. Games you added yourself work too if they have an uninstaller.
  - Keep RHI open until it's done. Your RHI settings and notes for the game are kept in case you install it again.
- **Launch a game without its mods (safe mode).** Find out whether a mod is causing a problem without uninstalling anything. Open the drop-down beside **Launch**, or right-click the game, and choose **Launch in safe mode (no mods)**. The mods RHI installed come back by themselves when you close the game. If it doesn't start, click **Put mods back** in the bar at the bottom. Mods you installed yourself stay active, and RHI tells you which ones.
- **Fully refresh one game.** Use it when a game shows the wrong mods, engine, graphics API or DLSS files. Select the game, hold **Shift** and click the Refresh button. RHI looks at that game from scratch, and leaves its settings and your other games alone.
- **Global shaders and addons, plus extras for one game.** Choose **Global + Select** in the game's ReShade cog, under **Shaders and addons**, then tick the extras for that game. The global ones show greyed out, and the game still follows any change you make to them later.
- **Use your own ReShade.ini files.** Put as many as you like in `%LOCALAPPDATA%\RHI\inis\reshade-inis\`, under any name. Then pick one with **Select ReShade.ini** in a game's ReShade cog, under **Files**. The game's old one is kept beside it as `ReShade.ini.rhi-backup`.
- **Hide ReShade's startup banner.** ReShade 6.9 can start without the text at the top of the screen. Set **Startup banner** to **Hidden** in Settings → ReShade, RenoDX & Luma, then click **Write these to all games**. Close your games first.
- **Hide the Extras you don't use.** Right-click a component in **Extras**, or open its cog, and choose **Hide this component**. It's then gone from the list in every game, except where it's installed. **Show hidden**, at the top of Extras, lets you bring it back.

### Spotlight
- **Arrange the game page your way.** Choose **Edit layout** in the games list's cog, then drag the banner, **What's installed**, **Tune this game** and any card to where you want them. Your layout is used for every game.
  - Put sections above, below or beside each other, or give one a column of its own. RHI shows where it will go before you drop it.
  - Drag the lines between sections to change their size. Double-click a height or page line to go back to automatic.
  - Hide what you don't need and bring it back with **Add section**. **Undo** takes back one change, and **Reset layout** starts over.
  - It works with a controller and the keyboard too.
- **Games list on any side.** Use the cog by the game counts to put it above, below, left or right of the game page. On the left or right, drag the list's edge to show more or fewer games side by side.
- **Headings in Last played order.** Sort the games list by **Last played** and it's split into **Played today**, **Played this week**, **Played this month**, **Played earlier** and **Never played**.
- **Cover size.** Choose Small, Medium or Large covers in the games list's cog.
- **Slide-out panel on the left or right.** Pick the side under **Slide-out panel** in the games list's cog.
- **Achievements card.** Keeps your progress and the full list on show on the game page, and you can search it. Turn it on with the pin on the banner's achievements. This card and the ones below are also in the games list's cog, under **Cards**.
- **Play activity card.** Shows how long you played each day or month, and your last sessions. RHI records this from now on, while it's open or in the tray.
- **Time to beat card.** Shows how long the main story, extras and 100% take, next to your own playtime. The times are averages from [IGDB](https://www.igdb.com)'s players.
- **Recent changes card.** Shows when mods and the game itself were installed, updated or removed. Handy when a game worked yesterday and doesn't today.
- **Screenshots card.** Shows the game's newest screenshots. Click one to open it, or right-click to copy it, delete it or use it as the banner.
- **News card.** Shows the game's latest posts from Steam. It works for games from other stores too, if they're also on Steam.
- **Notes card.** Your own notes for the game, saved as you type.
- **About the game card.** Shows the description, release date, developer, genres and Steam reviews.

### Changes
#### Updates
- **See what Update All will update.** Point at the button to see each game and its updates. If some can't be installed, RHI now lists them afterwards and tells you why when it can.
- **Leave DXVK or Luma out of updates.** Settings → General → **Components to check** now lists both. Turn one off and RHI stops checking it and updating it, in every game. For one game, use **Update All** in the Luma or DXVK cog.
- **Safer RHI updates.** RHI now checks each update against the checksum on GitHub before installing it, so a damaged or altered download is never installed. If it doesn't match, or the checksum can't be read, RHI tells you why.

#### Frame generation with HSF
- **HSF 0.12 no longer needs Universal MFG Unlocker.** HSF now unlocks RTX 20, 30 and 40 cards by itself (experimental), with 2x to 6x frame generation. You can still add the unlocker from **Extras**, and HSF then leaves the job to it.
- **HSF works in OpenGL games (experimental).** Add frame generation to 32-bit and 64-bit OpenGL games, such as *OpenMW* and *Doom 3 BFG Edition*. This needs the next HSF release, newer than 0.12. The **Install HSF** button turns on by itself once it's out. Play in a window or borderless.

#### Look and layout
- **Size each part of RHI on its own.** Hold **Ctrl** and turn the mouse wheel over the games list, the game page, a card or another part, and only that part gets larger or smaller.
  - **Ctrl + 0** puts the part under the mouse back to 100%.
  - **Ctrl + Shift + mouse wheel** sizes everything at once, as Ctrl + mouse wheel did before.
  - **Reset all sizes** is under Settings → General → **Language and appearance**.
- **Tidier game header in Tabs and Spotlight.** The name, tags, buttons, path and links each have their own line. The **Hide** button is gone from there: right-click the game to hide it.
- **Game folder size.** Tabs and Spotlight show how big the whole game folder is, after its path.
- **Component Updates follows your colour theme.** The window used to be black in every theme.

#### Available Mods and links
- **Direct downloads in Available Mods.** Clicking a tick now downloads the mod file directly instead of opening the wiki. Mods without a direct download still open their page.
- **Multi-game mods in Available Mods.** Mods listed for several games at once, such as *Metro Redux*, now show under each game (thanks to S1l3ntSN00P).
- **Open the mod lists' web pages.** Click the **RenoDX Mods**, **Luma Mods** or **Ultra+ Mods** count at the top of Available Mods.
- **Discord links open in the Discord app.** This includes the links to RenoDX mods that are shared on Discord. If you don't have the app, they open in your browser as before.

#### Translations
- **French translation** brought up to date (thanks to Ilithy).

### Bug Fixes
#### Updates
- Fixed **Update All** showing the same updates over and over in games where `dxgi.dll` is Luma or ASI Loader. It skipped their ReShade update without telling you.
- Fixed **Automatic updates** still installing an update for a component you had just turned off under **Components to check**.
- Fixed updates that wait for a game to close. If you refreshed in the meantime, they could wait forever, or bring back a mod you had removed. ReShade updates for Vulkan games are now tried again too if they can't be installed the first time.
- Fixed RHI not checking for updates at all if a game was running when you started RHI.
- Fixed RHI skipping some startup steps, such as automatic updates, the first time you open it.
- Fixed Terraria's ReShade update never clearing when an older ReShade `dxgi.dll` was also in the game folder.

#### Finding and launching games
- Fixed the search hiding games while you type. Typing "star" showed *Star Wars Outlaws* but not *Starfield*.
- Fixed 32-bit games staying marked as 64-bit if RHI first saw them while they were still downloading. They then got the wrong version of ReShade and other mods.
- Fixed RHI sometimes mistaking an uninstaller, anti-cheat installer or other helper program for the game. This affected **Launch**, desktop shortcuts, **Auto HDR** and NVIDIA profiles. If **Auto HDR** now shows as off in such a game, turn it on again.
- Fixed Epic games not launching from RHI, with no message, when the Epic launcher was running as administrator. RHI in Admin Mode no longer starts it that way.
- Fixed games showing the wrong install status if you installed, updated or removed something while RHI was scanning or refreshing.
- Fixed a rare error that could stop a library scan before it was done.

#### Game names and settings
- Fixed some settings being applied to the wrong copy when you own the same game in two stores. This affected the ReShade channel, shaders, addons, presets, graphics API and bitness.
- Fixed renaming one copy of a game you own in two stores also changing the other copy.
- Fixed renamed games going back to the store's name after a refresh or restart. This affected most Unreal games, and games whose install folder you picked yourself. If a game lost its name this way, rename it once more.
- Fixed **Reset this game's settings** leaving some settings as they were: the **HDR** and **RES** buttons, RE Framework's **Update All** choice and the Neural Rendering preset. It also puts ReShade back to Stable in Vulkan games now. They share one ReShade, so that changes it for all of them.

#### ReShade
- Fixed ReShade sometimes getting the wrong file name when RHI starts, so it didn't load in the game.
- Fixed games with **Addons** set to **Off** getting your global addons back every time RHI started or refreshed.
- Fixed the **DLL naming** switch showing as off at startup in games where RHI picks ReShade's file name for you, such as *007 First Light*.

#### Mods
- Fixed **Refresh** deleting RHI's backups of game files in games that have OptiScaler. Without them, removing a mod couldn't put the game's own files back. RHI can't bring back backups that are already gone, so if a game has problems after you remove a mod, verify its files in the store.
- Fixed games that share a RenoDX mod, such as the generic Unity one, sometimes getting each other's download link. A game could get the wrong file or the 32-bit version, or lose its **Install** button.
- Fixed the RenoDX Source engine mod showing as installed when its DXVK files couldn't be downloaded or copied. If a Source game has the mod but it doesn't work, click **Reinstall** on its RenoDX row.
- Fixed Luma mods that include dgVoodoo2, such as *Tales from the Borderlands*, not installing properly when dropped onto RHI.
- Fixed HSF failing to reinstall, or only partly updating, while its **HSF Monitor** window was open.
- Fixed DLSS5 and Neural Rendering addons you picked in an older RHI version coming back in games after you removed them. RHI also cleans up the leftover copies (thanks to temporo).
- Fixed switching DLSS5 Feeder back to **Latest** sometimes doing nothing.
- Fixed **Untune** leaving the NVIDIA Override on when the Tune preset had turned it on for DLSS files.

#### DXVK
- Fixed games sometimes getting the wrong DXVK variant when two were installed or updated at the same time. If a game has the wrong one, click **Reinstall** on its DXVK row.
- Fixed a failed DXVK update showing as done. RHI now tells you why it failed.
- Fixed DXVK updates changing the **Lilium Preset** of DirectX 8 and 9 games, and **Deploy dxvk.conf** ignoring it in DirectX 10 and 11 games.

#### Other
- Fixed crash reports containing your computer's name and Windows user name. Logs now hide them in more places too. If you've shared a crash report publicly before, you may want to delete it.
- Fixed **RTX Video** in Settings saying your graphics card isn't supported after you uninstalled the NVIDIA App.
- Fixed the **DOF Fix** tile and the **Open config folder** link sometimes missing from a game's page in Spotlight and Tabs.
- Fixed the **PCGamingWiki** button missing until the next start or refresh for some new games.
- Fixed RHI searching for controllers every few seconds, even with none connected. It now searches when you plug one in or turn it on.

### Manifest Updates
- **BioShock: Legacy Edition** and **BioShock 2: Legacy Edition** now use the Luma mods for *BioShock Remastered* and *BioShock 2 Remastered*.
- **Path of Exile 2** now warns you before installing ReShade, because it will probably get you banned.
- **Path of Exile 2** now links to its RenoDX mod on Discord and is set to Vulkan.
- **Far Cry 3 Blood Dragon** now installs mods in the right folder, for DirectX 11.
- **Mirror's Edge** is now set to DirectX 9.
- **EXODUS Demo**: **Open config folder** now opens the right folder.
- **ReShade 6.8.0** can be picked as a **Legacy** version.

### RHI.Cli & MCP Server
For scripts and AI agents. All commands are in `RHI.Cli --help`. Run `RHI.Cli skill --install` again to update the agent skill.

- **This version's new features.** Uninstalling a game, Global + Select, full refresh, your own ReShade.ini files, safe mode, game folder size, and the play activity, time to beat, recent changes, news, notes and About information.
- **Games.** Refresh the library, remove a game, change its folder, and set its executable, graphics API or bitness.
- **Mods.** Install and uninstall custom DLLs, RE Framework, DOF Fix, DLSS 5 Neural Sliders and Gyro4All.
- **ReShade and OptiScaler per game.** Set the ReShade channel, DLL name, shaders, addons and presets, and the OptiScaler channel, release and DLL name.
- **Settings files.** Read and change the settings of ReLimiter, Display Commander, OptiScaler, BFI Presenter, 20/30 FG Unlock and HSF.
- **Tune presets.** Tune or untune a game, look at the plan first, and create or edit presets.
- **Displays.** Create and edit display modes, choose which displays are on while a game runs, and switch a monitor's colour profile.
- **NVIDIA driver.** Set the Multi Frame Gen options and reset a game's NVIDIA profile.
- **Tools.** Clear shaders and caches, update RHI, and open ZeroHook or Ultra+ Mod Manager.
- **DXVK and Luma update checks.** `settings set --check-dxvk off` and `--check-luma off` leave them out of updates in every game. For one game: `game overrides "<game>" --exclude-updates dxvk,luma`, which works for the other components too.
- **ReShade's startup banner.** `settings set --reshade-banner hidden`, then `reshade-write-all`.
- **Updates that weren't installed.** `update` now lists them under `notUpdated`, with the reason when there is one.
- Fixed `update` ignoring **Components to check**. It now skips the components you turned off there, like the Update All button does.

### Maintenance
- **For mod database maintainers:** `RenoDXdb-unreal.json` entries and the RHIDB Editor can now set `Proxy_Revert_State` and several `[renodx]` keys per Unreal Engine game. RHI applies them when it installs UE-Extended.

## v2.9.6.9

### Changes
- **Background FPS limit in RHI.Cli and the MCP server.** Scripts and AI agents can now read and set it: per game with `driver-settings "<game>" --bg-fps 30` (`global` to follow the global limit, `off` to turn it off), and for every game with `settings set --global-bg-fps 30`. The MCP tools `rhi_driver_settings` and `rhi_settings_set` take the same options, and `rhi_settings_get` shows the global limit.

### Bug Fixes
- Fixed RHI taking over Cyber Engine Tweaks' version.dll in Cyberpunk 2077 as a bundled ASI Loader, which could break CET. RHI leaves version.dll (CET) and winmm.dll (RED4ext) alone there now, and games it already took over get CET's own version.dll back at the next start.

### Manifest Updates
- **CRCGI is back in the Experimental section.** It can be installed on any game again, now as v3.

## v2.9.6.8

### New
- **Background FPS limit.** NVIDIA's **Background Application Max Frame Rate** caps a game's frame rate while you're in another window, which saves power and keeps the PC cooler. Set it for every game with the **⚙** beside **FPS Limit** in **Settings › Driver Settings** (Off, 5–60 FPS presets or your own value up to 1000), or per game with the **⚙** beside **FPS Limit** in the game's **Driver Settings** section.
- **New language: Russian.** Pick **Русский** under **Settings › General › Language** (thanks to evstouq). It downloads by itself, so you don't need an RHI update to get it.

### Changes
- **RTX HDR works without the NVIDIA App.** Turning on **Enable RTX HDR** in the RenoDX ⚙ now switches it on in the NVIDIA driver itself, so you no longer need the NVIDIA App, its overlay or Game Filters. Windows asks for admin rights when you turn it on, unless Admin Mode is on. Games you turned RTX HDR on for earlier pick this up the next time you turn it off and on again.
- **RTX Video works without the NVIDIA App.** In **Settings › Displays › RTX Video** you can now set RTX Video Super Resolution and RTX Video HDR with only the NVIDIA driver installed, and see whether each one is working on the video you're watching right now. The on-screen RTX VSR / RTX HDR indicators work too; changing them without the NVIDIA App needs admin rights and a graphics driver restart, which RHI offers to do for you. GPU priority and the HDR sliders still need the NVIDIA App.
- **RTX HDR and Auto HDR settings apply as you change them.** **Configure RTX HDR** and **Configure Auto HDR** no longer have an Apply button. A slider is saved when you let go of it; Debanding and the preset buttons are saved as soon as you click them.
- **CRCGI v3.** Games with CRCGI get v3 at the next update check. RHI picks the right build for each game: **compute** (faster) for 64-bit DirectX 11, 12, Vulkan and DXVK games, and the **pixel shader** build for everything else. You can switch it under **Build** in CRCGI's ⚙. Settings that v3 no longer has (the add-on's Level, the author's presets, **Far cascades at half rate**) are gone from the ⚙, and **Effect resolution** now offers Full, Half and Quarter.
- **New look for the ReShade add-on lists.** The Addon Manager and each game's add-on picker now match the Shader Picker: a wider two-column card grid, a search bar that stays at the top, category filters (Enabled, HDR & Display, Capture & Screenshots and more), a count of enabled add-ons, version badges and an **Open Custom Folder** button.
- **RHI manages ASI Loaders that come with mods.** When a mod brings its own Ultimate ASI Loader (as `winmm.dll`, `version.dll`, `dinput8.dll` and so on), RHI now shows it as installed in **Extras › ASI Loader** and keeps it up to date, instead of loading a second ASI Loader behind it. The mod's copy is kept as a backup, and removing ASI Loader in RHI puts it back.
- **ZeroHook stays up to date by itself.** If ZeroHook is set to update itself (**Check for updates on start** and **Install updates automatically**), it does; otherwise RHI downloads each new release for you. **Settings › Tools & Maintenance › ZeroHook** shows which one is doing it, so there's no switch to set any more.

### Manifest Updates
- **Added ReshadeEffectShaderToggler (REST Enhanced) by Pav-Osmolski** to the ReShade add-on list.

## v2.9.6.7

### New
- **Defer update checks while gaming.** Under **Settings › General › Updates** (**Automatic updates**), turn on **Defer while gaming** to pause all background update checks (manifests, mods, components, drivers and RHI updates) while a game launched through RHI is running, and run them automatically once the game closes (thanks to Nereus).
- **New language: Brazilian Portuguese.** RHI can now be displayed in **Português (Brasil)** under **Settings › General › Language** (thanks to Lagarto). It downloads by itself, so it's in the list without an RHI update.

### Changes
- **RHI.Cli shows and manages Neural Rendering.** `status` now reports the game's Neural Rendering method (such as GITC Uplift), its versions and which methods the game can use, `list` includes it, and `install` / `uninstall neural-rendering` work like the section's buttons, with `--method`, `--addon-version` and `--nr-dll-version` (issue #215, thanks to Mertuen).

### Bug Fixes
- **The Neural Rendering section no longer disappears after changing a setting in a component's ⚙.** With GITC Uplift installed, changing a setting such as **Update All** in the RenoDX ⚙ emptied the Neural Rendering section, and it stayed empty until RHI was restarted. It now keeps its content and refreshes once the ⚙ closes (thanks to Dennis).
- **Display Commander no longer comes back after you remove it from a game you moved to another drive.** When a game changed folders, RHI kept a record for the old folder as well. Every launch, it then copied Display Commander (or ReShade / OptiScaler) back from the files left in the old folder. RHI now moves the record to the new folder, and clears old-folder records that earlier versions left behind.

## v2.9.6.6

### New
- **Store RHI's data in its installation folder (self-contained mode).** Choose whether RHI keeps its settings, logs, caches and downloaded mods in Windows AppData (`%LocalAppData%\RHI`) or in a `Data` folder next to `RHI.exe` (including with Admin Mode in Program Files, thanks to sparecrow). New installs can pick on the first-run setup screen (now resizable); existing installs can move in either direction under **Settings › Tools & Maintenance › Data location**, with an option to delete the old folder afterwards.
- **Command line & built-in MCP server (RHI.Cli).** `RHI.Cli.exe` (next to `RHI.exe`) lets scripts, terminal users and AI assistants control RHI — list, inspect or manually add games, install, update or remove components and Extras (individually or in bulk across your library), launch games, swap DLSS versions and presets, adjust NVIDIA Driver Settings, manage shader packs, switch Display Modes, generate diagnostic reports, and change settings. Pass `--start` to launch RHI minimised automatically, or run `.\RHI.Cli mcp --start` to connect RHI as a native MCP server in Claude Desktop, Cursor, VS Code or Antigravity. Restricted to your Windows account (and elevated terminals in Admin Mode) and toggleable under **Settings › General › RHI.Cli (scripts and agents)** (thanks to uvw).
- **DLSS 5 Neural Sliders & revamped Neural Rendering panel.** RHI now manages [DLSS 5 Neural Sliders](https://github.com/speedlemur/dlss5-neural-sliders) (`renodx-dlss5sliders.addon64`, by speedlemur) across every 64-bit Neural Rendering method (GITC Uplift, ShortFuse DLSS Tool, DLSS5 Tool and DLSS5 Feeder). Once a Neural Rendering method is installed, toggle Neural Sliders on or off for 6 live in-game DLSS 5 sliders and quick presets at 0 ms GPU overhead, with automatic updates and clean removal. The Neural Rendering panel in Tabs & Spotlight has also been redesigned with 2×2 method cards (showing an **Installed** badge on the active method), rounded status pills, an accented guide callout, a cleaner Setup card, and a dedicated **Add-ons & Options** card.
- **Gyro4All.** The game settings ⚙ now includes a Controller section to install and manage [Gyro4All](https://github.com/gfgerard/Gyro4All) by gfgerard, letting a controller's gyro aim the camera alongside the sticks (offline single-player games only). Supports `winmm.dll`, `version.dll`, or `gyro4all.asi` (with an ASI loader), preserves your settings across updates (including Update All), shows a controller icon next to 32-bit / 64-bit, lets you adopt an existing copy with **Manage with RHI**, and offers to rename conflicting older Visual C++ runtimes (e.g. *Alan Wake 2*) and restore them on uninstall.
- **23 new ReShade shader packs & Details links.** Added the remaining official ReShade installer packs (*potatoFX (PotatoFury)*, *Shades by JakobPCoder*, *verfx Shaders*, *UniqFX*) plus 19 popular community packs including *NiceGuy-Shaders*, *MLUT*, *ZN_FX*, *QuarkFX*, *Hybred-Shaders*, *Occult-Box*, *LXAA*, *RCAS*, *PSMAA*, *CRT-Standalone*, *Sony Megatron CRT*, *CRT-Dusha*, *Bandither*, *Authentic GBC*, *reshade-xhair*, *BurnInDim*, and *Accessibility Shaders*. Every pack in the Shader Picker also has a **Details** link to its repository page.
- **Valve Anti-Cheat (VAC) warning.** RHI automatically detects Steam games protected by Valve Anti-Cheat offline from Steam's local cache and shows a one-time **Continue / Cancel** warning (with a per-game *"Don't show this again"* option) before installing into a VAC-protected game.
- **New languages: French and Scots.** RHI can now be displayed in **Français** (French, thanks to Ilithy) and **Scots** under **Settings › General › Language**.

### Performance & Improvements
- **Upgraded to .NET 10 — lower memory usage, faster startup, and instant game switching.**
  - RHI now runs on **.NET 10** (the installer checks for the .NET 10 Desktop Runtime and opens Microsoft's download page if you don't have it yet).
  - **Faster game switching in Spotlight & Tabs:** hidden sections are only built when you open them, while your Tune and Overview tiles update straight away.
  - **Lower RAM & disk footprint:** compressed RHI's GitHub cache on disk (~14.7 MB down to ~700 KB), freed the large PCGamingWiki database from memory after startup matching, trimmed cover artwork memory when idle or minimised to the tray, and removed unnecessary background polling and duplicate panel rebuilds.

### Navigation & Usability
- **Search by installed component or extra.** Type any installed component or extra directly into the search box (such as `OptiScaler`, `ReLimiter`, `RenoDX`, `Luma`, `DOF Fix`, `ReShade`, `Display Commander`, `RE Framework`, `DXVK`, `Gyro4All`, `Neural Rendering` / `DLSS 5`, `MFG Unlock`, `Universal MFG`, `BFI`, `RTX Encore`, `DLSS Enabler`, `dgVoodoo2`, `20/30 FG`, `ASI Loader`, or `Tuned`) to filter to games that have it installed — and save it as a custom filter if you use it often (thanks to Recoincidence).
- **Tune presets: DOF Fix & RTX 50 Multi Frame Generation.** Tune presets can now automatically install **DOF Fix** on eligible Unreal Engine games (and remove it on Untune), and configure NVIDIA **Multi Frame Generation (RTX 50)** settings (**FG Mode**, **Frame Count (Fixed)**, **Dynamic Max Frame Count**, and **Dynamic Target Frame Rate**) with full rollback on Untune (thanks to Recoincidence).
- **Tabs is now the default view for new users.** Fresh installs start in the **Tabs** layout (existing installs keep whichever layout they already picked — switch any time from the top bar).
- **Automatic prerequisite installs.** Clicking Install on **RenoDX HDR**, **ReLimiter**, **Display Commander**, **DOF Fix**, or **MFG Unlock** no longer blocks with *"ReShade required"* — RHI installs **ReShade** automatically first (and **RE Framework** before ReShade on RE Engine games).
- **Browser-style Back and Forward navigation.** Your mouse's Back / Forward buttons (and `Alt+Left` / `Alt+Right`) now move through pages, games, Tabs sections, Spotlight panels and Settings sections.
- **Easier closing & keyboard navigation.** Press `Esc` to step back out of ⚙ settings panels and Spotlight side panels, use `Left` / `Right` arrow keys to step between Spotlight sections, and click outside any closeable dialog (or press mouse Back) to dismiss it.
- **Luma wiki Discord links.** Luma mods hosted on Discord (such as *Resident Evil 4 (2005)*) now show **Get on Discord** and open directly in the Discord desktop app when installed, or in your browser otherwise (thanks to DristoforColumb).
- **ZeroHook now uses ZeroHook.exe.** RHI now downloads and launches the official `ZeroHook.exe` from GitHub releases (verified by size and SHA-256 checksum) instead of running the PowerShell script, automatically migrating existing users and cleaning up the old script.

### Bug Fixes
- Fixed manual Refresh in Spotlight view jumping the selected game to the right edge of the top cover bar instead of keeping its scroll position (thanks to Recoincidence).
- Fixed Admin Mode not working on battery power (Legion Go, ROG Ally and laptops): RHI waited 8 seconds on every start and then opened without admin rights. Turn Admin Mode off and on again in **Settings › General** to fix an existing setup.
- Fixed RHI getting stuck in the background after an update when `%LocalAppData%\RHI` uses a Windows folder junction, and added a clean error dialog if startup ever fails (thanks to Starodubysko).
- Fixed RE Framework not appearing on RE Engine games that also had a Luma match, and prevented year-qualified Luma wiki entries like *Resident Evil 4 (2005)* from matching remakes with a different release year (such as *Resident Evil 4 (2023)*).
- Fixed OptiScaler uninstall leaving stale entries behind in per-game Frame Generation settings.
- Fixed overlapping text in the Batch DLSS & Streamline Deploy dialog when switching DLSS or Streamline versions.
- Fixed several labels staying in English when using another language.

### Manifest Updates
- **Blacklist:** hid *fpsVR*, *Steam Frame Wireless Adapter Driver*, and *Skyrim Special Edition Creation Kit* from the game list (thanks to Recoincidence).
- **Dying Light 2:** unlinked the broken RenoDX builds across all store name variants and updated the game note to warn against DLSS FG Preset B (upgraded Streamline DLL works fine, Preset B causes issues; thanks to Recoincidence).
- **Shader Picker:** moved *QD-OLED APL Fixer by mspeedo* and *SD Shaders by Starodubysko* from Extra to Recommended.
- **Arknights: Endfield:** the RenoDX mod is back on GitHub, so RHI installs it directly again (the Discord-only warning is gone). ReShade now installs as the Vulkan layer (which the game also loads in DirectX 11) with `PreventUnloading=1` set automatically.
- **Donate:** added Rat (RenoDX mods, Enhancer mods) with a Ko-fi link.

## v2.9.6.5

### New
- **Ultra+ Mod Manager in the top bar.** A new Ultra+ Mod Manager button next to ZeroHook opens Ultra+ Manager, the Ultra+ team's own mod manager. If it isn't installed yet, RHI offers to download the latest version and starts its installer.
- **Sort the game list.** A new button beside the search box switches the game list between A-Z, Last played and Platform, in every layout. Last played uses when you last played each game from Steam, launched it from RHI, or RHI counted its playtime; Platform groups games by store. A search still shows the best match first.

### Changes
- **Colour profiles in Settings › Displays › Monitors.** Each monitor now has a Colour profile choice next to Resolution, Refresh rate and HDR, like Windows Settings › System › Display › Colour profile. It lists the HDR profiles when HDR is on (including the ones Windows HDR Calibration makes) and the SDR profiles when it's off, and switching applies straight away.
- The Monitors card also has **Windows HDR Calibration** (opens Microsoft's app, or its Microsoft Store page if it isn't installed) and **Display colour calibration** (Windows' SDR calibration) buttons.
- **20/30 FG Unlock settings for version 0.4.3.** The ⚙ has the mod's new Super Resolution modes (Auto Performance, Auto Precision, M-PERF, L-PERF) and a new Ray Reconstruction setting (Off, Performance, Mixed). These choices are now also kept when the mod updates, instead of going back to Off.
- **RHI overlay: Links card.** The overlay's game links now have their own card, with PCGamingWiki, Nexus Mods and Steam Community first, then the game's mod pages (Ultrawide fix, Ultra+, mod notes, Discord). Mod notes have their own card above it.
- **Simplified Chinese (简体中文) now covers nearly all of RHI's text**, thanks to HuaHua-Technophile and Juij.
- The top bar has a divider between RHI's own items (Available Mods, Shaders & Addons) and the separate tools (ZeroHook, Ultra+ Mod Manager).

### Bug Fixes
- Fixed RHI's update installing into the folder RHI was first installed to (usually C:\Program Files\RHI) instead of the folder you run RHI from. The setup wizard also now always lets you choose the install folder, instead of skipping that page once RHI has been installed before.
- Fixed RHI re-creating a game's folder and putting ReShade add-ons and shaders back in it after the game was deleted (most often a manually added game).

### Manifest Updates
- Hela (Xbox) now shows its Steam cover and banner art.
- Hela now shows Unreal Engine 5.6.1 as its engine.
- Ryubing is now set up as a Vulkan game.

## v2.9.6.4

### New
- **NVIDIA driver updates.** On NVIDIA cards, RHI now checks for new drivers (Game Ready or Studio, whichever you choose) and tells you when one is out, with a link to NVIDIA's release notes. Click OK to dismiss it, or Download and install. The same button is in each game's Driver Settings section and in the new Driver updates card in Settings › Driver Settings, which also has Check now and the options.
  - **Driver only** (the default) installs just the display driver, without the NVIDIA App, telemetry and other extras, like NVCleanstall. **Choose components...** lets you tick what you want (HD Audio for sound over HDMI / DisplayPort, PhysX, the NVIDIA App and more; the NVIDIA App brings NVIDIA's telemetry with it). **Full NVIDIA installer** runs NVIDIA's normal setup. Clean install is a tick box. Laptops always keep their power management parts.
  - Before installing, RHI offers to back up your driver profile settings. Once the new driver is running, it offers to restore them (the last backup, if there was nothing to back up because the card had no working driver).
  - RHI downloads the driver from NVIDIA, checks that it's signed by NVIDIA, then runs NVIDIA's own installer. RHI closes while the driver is replaced and opens again once NVIDIA's installer closes. It won't start while another NVIDIA installer is open, and it still offers the driver when the card has no working driver (for example after a failed install).
- **RHI can now be translated, and speaks German.** All of RHI's own text (Settings, the game page, every ⚙ window, dialogs, status messages, the top bar and game list, controller hints and the RHI overlay) can now be shown in other languages. Pick one in Settings › General › Language and appearance (RHI restarts once) or on the first-run screen. If you've never picked one, RHI follows your Windows language. Switching language never changes how your games are set up. Game and mod names, the FAQ, logs, Copy Report and text from RHI's online data stay in English, and anything not translated yet shows in English.
  - **German (Deutsch)** is the first language, covering all of RHI's text.
  - **Simplified Chinese (简体中文)**, translated by HuaHua-Technophile, covers more than half of RHI's text so far, including first-run setup, Settings, the component ⚙ windows and dialogs, Tune presets, the RHI overlay and controller use. The rest shows in English.
  - **Languages update by themselves**: new languages and fixes to existing ones download from GitHub, so they arrive without waiting for an RHI update. A new language shows in the list straight away, and changes to the language you use show from the next start.
  - **Translate RHI into your language**: a language is one text file, made and sent from your web browser on GitHub, no programming needed. Put your file in `%LocalAppData%\RHI\Languages` to try it in RHI before sending it. A check on GitHub catches mistakes such as a missing `{0}` or a translated product name, and translators are credited on RHI's About page. How to start: docs/translating.md on GitHub.
- **Display layout on launch.** RHI can now switch which displays are on when it launches a game, and put your layout back when the game closes. Windows can't turn HDR on while displays are duplicated, so this lets you go from Duplicate to just your HDR display for a game.
  - Choose Extend all displays, Duplicate all displays, Only one display, or a layout you saved yourself. To save one, set Windows up the way you want it (Win+P or Windows display settings), then use Save current layout in Settings › Launch & presets › When a game starts › Display layout, which also sets the default for all games.
  - Each game can have its own choice in its ⚙ (Launching), and display modes can set it too (for example, only the TV in TV mode).
  - The layout changes before HDR and resolution on launch, and is put back after them. It only applies when you launch the game from RHI.
- **Support for Luma's upcoming standalone builds.** Luma's next builds, not released yet, will be the game's dxgi.dll themselves and load ReShade from beside them. Once they're out, RHI recognises them by itself, whether you install from the Luma row or drop the archive onto RHI. Today's Luma builds install as before.
  - RHI installs Luma's dxgi.dll (keeping the game's own file as a backup) and puts ReShade beside it as ReShade64.dll (ReShade32.dll in 32-bit games), so ReShade effects and add-ons such as RenoDX and ReLimiter still work. Luma's HDR setting is kept in Luma.toml (the Luma ⚙'s HDR on First Boot sets it there, in every game).
  - Updating moves a game between the current and new kind of Luma build, and removing Luma puts ReShade back under its usual name.
  - In games with the new builds, OptiScaler, DXVK, Display Commander, the Extras and Custom DLLs don't take dxgi.dll, and ReShade's DLL name stays ReShade64.dll.
  - RenoDX may not work alongside the new builds, because Luma does the HDR itself. RHI leaves RenoDX installed but says so when Luma is installed, and the RenoDX row turns amber with a tooltip explaining why.
  - When the new builds are released, Settings › ReShade, RenoDX & Luma gets a Luma card: Install ReShade with Luma (on by default) chooses whether ReShade goes in with them, and Luma menu key sets the key that opens Luma's menu in game, with Write key to all Luma games.

### Changes

**ZeroHook**
- **ZeroHook is out of Experimental and now in the top bar**, after Shaders & Addons. It works on the whole PC rather than one game, so clicking **ZeroHook** in the top bar opens it (downloading it first if needed). ZeroHook is made by GS and has been supported by RHI from the start. The first time you click it, RHI gives a short introduction to what it does.
- A new **ZeroHook** card in Settings › Tools & Maintenance shows the installed version and has Show in top bar (to hide it from the top bar), Automatic updates, Open, Update now, GitHub page and Remove.
- ZeroHook now updates itself, so RHI no longer updates it automatically, which could get in the way of ZeroHook's own updates. Turn Automatic updates on in its Settings card to have RHI update it too.

**Settings**
- Settings is reorganised so things are easier to find and take less scrolling, with nothing removed:
  - A new **Launch & presets** section holds what RHI does when it launches a game: the When a game starts card (HDR, resolution, Minimise while a game runs and Display layout), plus Display modes and Tune presets.
  - **Display & HDR** is now **Displays**: Monitors first, then Colour (output colour and digital vibrance side by side), DLDSR (current state on the left, saved states on the right) and RTX Video.
  - **ReShade & RenoDX** is now **ReShade, RenoDX & Luma**.
  - Language moved into General's Appearance card, now **Language and appearance**.
  - DLSS and Streamline automatic updates moved from General › Updates to the DLSS / Streamline section's **Updates and options** card.
  - OptiScaler custom builds are under OptiScaler's defaults in Components, and the GITC Uplift and HSF keys share one card.
  - Long explanations are folded behind a **More** link under each card's short description (Settings search still finds them), and most cards use two columns.
  - Lists of display modes, Tune presets and OptiScaler custom builds show Edit... and a **⋯** menu (rename, move, hide, delete, replace) instead of a row of buttons.
  - The GitHub token card no longer repeats that the token is in use on a second line.
- Change install folder and Reset install folder moved from a game's Management section to its settings (⚙ next to its name), as Install folder in the Launching group, next to Launch executable. The current folder is shown there too.

**Neural Rendering**
- GITC Uplift is now the Neural Rendering section's default method for every game and is first in the Method list, including games with DLSS and 32-bit, DirectX 9 and OpenGL games, where RHI used to pick ShortFuse's DLSS Tool, DLSS5 Tool + DX11 Bridge or DLSS5 Feeder. Games with a method already chosen or installed keep it, and Tune presets set to the automatic method now install Uplift.
- DLSS5 Tool + DX11 Bridge is no longer offered: GITC Uplift does the same in DirectX 11 and Vulkan games with DLSS, with one install, and the Bridge is no longer being updated. Games that already have the Bridge still show it, so you can remove it or switch to another method as before (removing it also takes out the DLSS5 Tool and puts back the game's DLSS files). Tune presets that used it skip Neural Rendering and say why.

**ReShade, RenoDX and Luma**
- Luma no longer needs ReShade installed first: Luma's install adds ReShade itself.
- Peak brightness in Settings › ReShade, RenoDX & Luma now applies to Luma as well as RenoDX. Luma installs get it, and Write peak brightness to all games also writes it into every game where RHI installed Luma (running games are skipped).
- With Load ReShade as ASI on, ReShade's name (ReShade64.asi or ReShade32.asi) now shows next to its version, like OptiScaler's DLL name: in brackets in What's installed and the Components summary, and on the Overview cards. What's installed also puts a component's other settings, such as not in Update All, in brackets after the version instead of after dots.

**OptiScaler**
- The OptiScaler ⚙ has Install (Reinstall when installed) and Uninstall buttons at the top, next to Check now, so you can pick a version and install it without leaving the ⚙. The ⚙ opens again when it's done.
- The OptiScaler ⚙ has a new Load as ASI setting, like ReShade's. On renames OptiScaler to OptiScaler.asi so an ASI loader (such as ASI Loader in Extras) loads it, which leaves names like dxgi.dll free for ReShade or other mods. Installs and updates keep the name, the DLL name is greyed out while it's on, and RHI warns you when the game has no ASI loader yet. Off goes back to the default DLL name.

**Other**
- HSF's keys (Settings › Components › GITC Uplift and HSF keys, and the HSF ⚙ in each game) have a new Overlay corner key, which moves HSF's on-screen overlay to the next corner of the screen. Write keys to all HSF games writes it too.
- Available Mods, Shaders & Addons and ZeroHook in the top bar now have a frame like the buttons beside them, so it's clearer they can be clicked.

**Faster and smoother** (*thanks to Lazorr for researching and contributing these speed-ups*)
- **Faster start**: RHI no longer unpacks itself into a temporary folder before it starts, which could take several seconds the first time after an install or update. It's now installed as a normal folder of files, compiled ahead of time, so every start is quicker.
- Your game list appears sooner: what it needs to know about each game (DLSS files, ReLimiter, DOF Fix, config folders and more) is read in the background first.
- The window opens without waiting for GitHub to confirm a saved sign-in, the Admin Mode check takes a few milliseconds instead of about a second, and one-time clean-ups no longer run again at every start.
- Mod, PCGamingWiki, Nexus Mods, Ultrawide Fix and Ultra+ data that was loaded twice at every start is now loaded once. PCGamingWiki data loads from disk straight away, and a newer copy downloads compressed in the background.
- The search box waits until you pause typing instead of filtering on every key, and the selected game's page no longer rebuilds while you type. The shader picker's search does the same.
- Clicking a game does less work: Extras checks for conflicting mods once instead of seven times, store and engine icons are kept instead of loaded again, and a burst of changes to the page is drawn once.
- Settings › Displays reads your monitors, colour settings and DLDSR state in the background, so Settings opens without a pause.
- The OptiScaler ⚙ reads OptiScaler.ini once instead of up to 25 times, and the Display Commander ⚙ reads its ini in the background.
- Spotlight's covers load in the background while you scroll, and RHI keeps up to 120 of them in memory instead of every cover it has shown.
- NVIDIA profile matching asks the driver for the game's exe directly instead of looking through all of its 8,000 or so profiles, which could take seconds for a game without an exact profile name. Changing several driver settings at once now saves them together.
- DLSS scans skip folders that never hold DLLs (game archives, movies, audio, shader caches and saves) and save their results once per scan instead of once per game.
- Update checks, shader and add-on syncing, and the GITC Uplift, HSF, URTI, CRCGI and FrameWarp update checks run several at a time, with a limit so your disk isn't swamped.
- Checking whether a DLL is ReShade, DXVK or OptiScaler no longer loads the whole file into memory.

### Bug Fixes

**Installs and updates**
- Fixed RHI putting an older version of a component into your games as an "update" when its author pulled a release (FrameWarp went from 2.5.0 back to 2.4.0 when 2.5.0 was turned into a pre-release). RHI now never goes back to an older release on its own. It keeps the version you have, says so in the status bar, and Component Updates (Updates, bottom right) lists the pulled release with two buttons: Roll back to the author's latest, or Keep the one you have.
- Fixed reinstalling ReShade under a new DLL name deleting whatever file had since taken its old name, when that file wasn't ReShade.
- Fixed Nexus Mods downloads trusting the file name the server sends (each download now goes into its own new folder under just its file name), and a download cut short being installed. Nexus download keys are no longer written to RHI's log.
- Fixed a security issue in the library RHI uses to open shader and add-on pack archives (SharpCompress, updated to 1.0).
- Fixed installing RenoDX (and other changes RHI makes to reshade.ini, such as hotkeys) merging RenoDX preset settings that differ only in upper and lower case, such as toneMapPeakNits and ToneMapPeakNits. A reshade.ini template that sets both spellings (Unity mods read one, Unreal mods the other) lost one of them in every game.
- Fixed DXVK games without their own DXVK choice using Lilium HDR on a normal start when Settings had Development or Stable picked. Update All and automatic updates could then install Lilium HDR's DLLs in them. Only starting with Refresh read the setting.
- Fixed changing a game's Streamline version failing with "RHI couldn't back up this game's Streamline files" when ZeroHook had turned off DeepDVC (sl.deepdvc.dll) in that game. RHI now leaves that file as it is and updates the rest of Streamline.
- Fixed OptiScaler nightly builds older than the newest 30 not downloading when a game is pinned to one (Control Ultimate Edition's frame generation option uses the 4 October 2026 build), and the OptiScaler ⚙ showing such a pin as Latest.

**Games and detection**
- Fixed Control from the Epic Games Store not getting the Control Ultimate Edition RenoDX mod and its setup unless you renamed the game. It now gets the same as the Steam copy: the mod, the install dialog with the OptiScaler frame generation option, and the DLSS and renderer.ini steps.
- Fixed the ultrawide fixes list missing about 26 of Lyall's fixes: only the first 50 of his repositories were read.
- Fixed a game that became an RE Engine game after an update not getting its RE Framework row until the next start, and update checks for the Ryubing emulator's RenoDX mods finding nothing, when RHI started from its saved game list.
- Fixed the Battle.net launcher's own version folders (such as Battle.net.17438) showing up as games.

**Launching and driver settings**
- Fixed RHI putting back the wrong resolution when two games launched from RHI with Change resolution on were running at the same time: closing the second game set the first game's resolution instead of your desktop's.
- Fixed picking your own FPS limit again in Settings › Driver Settings (the "FPS (Custom)" entry, after choosing another limit in between) setting a broken limit instead of keeping yours. The same applies to DLSS Multi Frame Generation's target FPS.
- Fixed a failed attempt to create a game's NVIDIA profile leaving an empty profile behind, which made every later attempt for that game fail.
- Fixed DLSS / Streamline and Driver Settings for the game RHI opens on sometimes showing no settings (only the driver version and admin line) until you went to another game and back.
- Fixed RHI keeping an extra copy of NVIDIA's profile database (about 16 MB) in memory each time it reloaded the driver settings, for example after resetting a game's profile or changing ReBAR.

**RHI overlay**
- Fixed RHI using several hundred MB more memory after the RHI overlay was first opened, until RHI closed: the overlay kept every screenshot it showed at its full file size (about 15 MB each for 4K or ultrawide PNGs), not just the small picture. The Spotlight Screenshots panel did the same.
- Fixed the RHI overlay reading the game's screenshot folder while it opens (and every time a screenshot is added), which could make it stutter with large folders. It now reads the folder in the background.
- Fixed notes typed in the RHI overlay just before RHI closed not being saved.
- Fixed punctuation keys showing as a number (such as "Alt + Key 223" for Alt + ` on UK keyboards) in the RHI overlay and RHI's key settings. They now show the character your keyboard layout types.
- Fixed the RHI overlay's This game card cutting off DLSS preset names (such as NVIDIA recommended preset) at its right edge. Long values now wrap onto a second line.

**Interface and other**
- Fixed the top bar and Spotlight's search row overlapping in a narrow window (the right-hand buttons were drawn over Shaders & Addons, and the collection chips over All / Installed / Favourites). As the window gets narrower, the top bar now hides the last-checked time and the RHI subtitle, then moves its links into a More menu. Spotlight's search row shortens the search box, wraps the collection chips, and then moves Filters, the chips and the game counts onto their own line.
- Fixed the OptiScaler ⚙ in the Tabs layout reopening over another game when you switched games while it was installing or switching versions.
- Fixed Copy Report always showing the overridden Graphics API as the detected one, and added the game's DXVK version choice to it.

### Manifest Updates
- Wargaming's games (World of Tanks, World of Tanks Blitz, World of Tanks: HEAT, World of Warships, World of Warships: Legends and World of Warplanes) are now hidden from RHI. Wargaming bans ReShade in its games and using it can get your account penalised, so RHI, and Tune, no longer offer to install anything there.
- Tom Clancy's Rainbow Six Siege is now on the anti-cheat list under the name RHI detects (it was listed as Rainbow Six Siege only, so the anti-cheat warnings didn't apply).
- Far Cry 5 now installs into the game's bin folder with ReShade set up for DirectX 11, RenoDX and Luma can be installed together, and launching it from RHI starts FarCry5.exe.
- Far Cry 3 now gets its RenoDX mod (the Dunia Engine mod it shares with Far Cry 2), installed into the game's bin folder as a 32-bit DirectX 11 game, with a note that the game must run in DirectX 11 for it to work.
- WILD HEARTS now installs mods into the game's own folder (00_game\target_origin\ex) instead of the EA app's __Installer folder.
- ZERO PARADES: Director's Cut gets the same settings as before the game was renamed (64-bit, DirectX 12, RenoDX upgrade setting).

## v2.9.6.3

### New
- **Tune presets.** A Tune button next to the game's name (in every layout) sets a game up in one click: it installs and applies everything in a preset, and clicking the game's Tuned button later removes it again.
  - RHI comes with one preset, RHI Tuned: ReShade, RenoDX, ReLimiter, the newest DLSS (Super Resolution, Ray Reconstruction, Frame Generation) and Streamline files, and DLSS presets M (Super Resolution), F (Ray Reconstruction) and B (Frame Generation).
  - Before anything changes you see what Tune will do in that game and what it skips and why (no RenoDX mod for the game, no DLSS file, already installed...).
  - Removing tuning only takes out what Tune added and puts back the DLSS files and NVIDIA settings it changed; anything you installed yourself stays.
  - Make your own presets in Settings › Tune presets. A preset can include ReShade, an HDR mod (RenoDX, Luma, or RenoDX with Luma for games without a RenoDX mod), a frame limiter (ReLimiter or Display Commander), any of the Extras (with the DLL name, DXVK variant or dgVoodoo2 version to use), a Neural Rendering method (or Auto, the method RHI picks for the game), DLSS and Streamline versions (or your own files from RHI's Custom folder, or the NVIDIA Override for DLSS), DLSS presets and render scale, and every driver setting from a game's Driver Settings section.
  - Presets can be edited, renamed, reordered, hidden and deleted (RHI Tuned can be reset instead), and the Tune button can be turned off there. With several presets shown, the Tune button opens a menu to pick one.
- **Custom DLLs.** Put your own DLLs (mods RHI doesn't install, such as Special K) into games through RHI. Drop them into the custom DLL folder (Settings › Tools › Custom DLLs, or the Custom DLLs row's ⚙ in Extras), then in a game's Extras › Custom DLLs pick which ones go in and the name each is installed as (for example SpecialK64.dll as dxgi.dll). Several can go into one game.
  - RHI keeps the game's own file and puts it back when you remove one, and no other component overwrites a custom DLL.
  - Drop a newer file with the same name into the folder and RHI updates it in every game it's in (copies you replaced or deleted by hand are left alone). Single DLL files only for now.
- **ZeroHook (Experimental).** The Experimental section now starts with ZeroHook, a third-party tool by GS that blocks overlay hooks (Steam, Discord, NVIDIA and AMD capture, RTSS and others) and background bloat system-wide, and shows which DLLs are loaded in a running game. Download and open it from the row; RHI downloads ZeroHook's script, checks it against GitHub's checksum, runs it in Windows PowerShell as administrator and keeps it up to date. Its changes apply to every game and are undone with ZeroHook's own Restore buttons, and blocking NVIDIA's capture DLL also turns off NVIDIA's overlay and most likely RTX HDR.
- **Switch display modes from a script.** RHI can switch display modes without you opening it, so a script, a shortcut or a tool that moves your desktop to the TV can switch every game (or one game) at once. The new i button beside the Display modes title in Settings › Display explains how and has ready-to-copy PowerShell lines with your own mode names. If RHI isn't open it starts first, and the command reports whether it worked, so a script can check (add --quiet to keep its result line out of your script's console output).
- **ReShade menu position.** Settings › ReShade › Keys and screenshots has a new ReShade menu position setting: ReShade default, Left or Right. Left or Right docks ReShade's menu on that side of the screen in every game, for example on the right so it doesn't cover a frame rate display on the left. It applies whenever RHI writes a game's reshade.ini, or to every game at once with Write these to all games (close the games first). A game where you undocked the menu or arranged it another way keeps your layout.
- **Minimise while a game runs.** Settings › General › Windows has a new Minimise while a game runs setting. When it's on, RHI minimises when you launch a game from it and comes back the way it was (normal or maximised) when the game closes. If you bring RHI back yourself or close it to the tray while the game runs, it's left as you put it.
- **Leave the driver FPS limit alone.** Settings › Components › ReLimiter has a new Driver FPS limit on install setting. Turn off (as before) sets a game's NVIDIA FPS limit to Off when you install ReLimiter or Display Commander. Leave alone keeps each game's own NVIDIA FPS limit as it is when you install or remove them, and when you choose a global FPS limit.
- **Legacy No Addons ReShade channel.** The ReShade ⚙ › ReShade channel list has a new choice, Legacy No Addons..., for an older ReShade version without add-on support (for games whose anti-cheat blocks add-ons and that need an older ReShade). Pick a version and RHI downloads it, installs it and keeps the game on it: it is left out of ReShade updates, like the other legacy versions. As with the No Addons channel, RenoDX, ReLimiter and Display Commander need add-ons and are removed from the game. Not available for Vulkan games.
- **Back to stable.** A "Back to stable" button appears below the Get beta updates toggle in Settings when beta updates are on and you are on a beta. Clicking it downloads and installs the latest stable release.
- **Saved themes.** Save your custom colours under a name with the new Save theme... button in Settings › General › Appearance (Custom), and theme codes you import are saved too (give one a name in Import theme..., or untick Add to saved themes). Saved themes appear in the Theme list after the built-in ones and in Start from a theme..., and the new Saved themes list under the buttons lets you use, rename or delete each one.

### Changes
- **Game Overrides is gone.** Its settings have been in their new places since 2.9.6, and those are now the only places:
  - Game name, Bitness, Graphics API, Launch executable and arguments, and Reset: the game's ⚙ beside its name.
  - Wiki mod name and wiki lookup: the RenoDX ⚙ (Mod matching).
  - ReShade channel, ReShade DLL name, Shaders, Addons and Select ReShade Preset: the ReShade ⚙.
  - Display Commander and OptiScaler DLL names: their own ⚙.
  - Update inclusion: the Update All row in each component's ⚙.
  - The Launch button's menu (Executable, Launch arguments) now opens the game's settings, where those two are set.
- **Faster and smaller.**
  - RHI is about a quarter smaller (128 MB instead of 175 MB), so the installer and every update download faster. Windows machine-learning files that RHI never used are no longer included.
  - RHI's game list is up to date about two seconds sooner after launch: add-on update checks now run together and alongside the game scan instead of holding it up, the ReShade and Luma pages are each downloaded once instead of twice, and install records are read once instead of once per game.
  - RHI no longer hitches for about half a second when the scan at launch finishes: DLSS files are now read in the background instead of while the window is being updated.
  - The selected game's page now redraws its component rows once after a change instead of hundreds of times, which makes startup and the moment after an install or uninstall smoother.
- **Update checks.**
  - Update checks are several seconds quicker, both the background ones and Check for updates: checks that don't depend on each other now run at the same time, and each shader pack is checked once per pass rather than once for every game that uses it.
  - Update checks download less from GitHub and finish about a second sooner: GitHub's answers now come compressed, Luma's release list is fetched for its newest release only (240 KB instead of 1.2 MB), and the DLSS5 add-on version lists are fetched together.
  - Add-on update checks use fewer of GitHub's hourly requests (an unchanged release costs none) and keep working from the last answer while GitHub's limit is used up.
  - Only one update check runs at a time. Clicking Check for updates while one is running now says so instead of starting a second check that downloaded the same add-ons again, and the hourly check waits its turn.
  - The status bar now says what a slow update check is waiting for, for example "Checking for updates: downloading renodx-ue-extended.addon64 (12 of 65 MB)", instead of showing only "Checking for updates..." for minutes on a slow connection.
- ReLimiter install now automatically disables NVIDIA Low Latency Mode in the driver profile for the game. Low Latency conflicts with ReLimiter's frame pacing and can cause stutters; RHI was already doing this for the driver FPS limiter.
- Driver Settings now shows its five groups side by side (VSync and latency, ReBAR, Smooth Motion, Texture Filtering, and Power, G-Sync and FPS), like DLSS / Streamline, instead of putting Texture Filtering on a second row. Classic+ uses the same group names as Tabs and Spotlight.
- Spotlight: Tune this game now has six tiles, three per row: Extras, DLSS / Streamline and Driver Settings, then Neural Rendering, Experimental and Management.

### Bug Fixes

**Installs and game files**
- Fixed a game's own file being lost when RHI couldn't back it up before replacing it (for example while antivirus briefly held it): the install now stops with a message and leaves the game's file alone.
- Fixed RTX Encore replacing the game's own Intel XeSS files (libxess.dll, libxess_fg.dll, libxell.dll) every time RHI started, even after you put the originals back. In games whose launcher checks its files, such as Wuthering Waves, that made the launcher ask for a repair. The RTX Encore ⚙ has a new Game's Intel files setting: Replace (as before; RTX Encore's XeSS upscaler and XeFG need Intel's newer files) or Keep, which puts the game's own files back and leaves them alone. Wuthering Waves uses Keep by default.
- Fixed removing ReShade while the game was running taking out its shaders and add-ons and then failing. RHI now says the game is running and changes nothing.
- Fixed removing a Neural Rendering method (DLSS5 Tool, ShortFuse...) while the game was running leaving its DLSS files in the game for good: RHI lost track of them. It now removes them the next time.
- Fixed removing Ultimate ASI Loader deleting the settings file of the mod it was chained to (for example Special K's dxgi.ini).
- Fixed a crash or power cut leaving files cut off: an OptiPatcher, DLSS Enabler or DOF Fix download that later installs copied into games, and several of RHI's saved files (add-on versions, Nexus update baselines, new-mod markers, chosen artwork, window position and others). Both are now written in one step, so they're either complete or not there.
- Fixed renaming a game losing track of its DXVK, RE Framework, OptiScaler, Display Commander and ASI Loader installs, so they could no longer be updated or removed properly.
- Fixed RHI offering version.dll and winmm.dll as DLL names in Cyberpunk 2077 when Cyber Engine Tweaks and RED4ext were installed through Mod Organizer 2, which keeps them out of the game folder so RHI couldn't see them. Those two names are now kept free in Cyberpunk 2077 for every component that lets you pick a DLL name (ReShade, Display Commander, OptiScaler, ASI Loader, Universal MFG Unlocker, 20/30 FG Unlock, RTX Encore, DLSS Enabler, Custom DLLs) and whenever RHI picks a name itself.
- Fixed a RenoDX install record staying behind when the game's name or folder differed from the record only in upper and lower case.

**ReShade and shaders**
- Fixed DLSS5 Feeder (and other shaders) not working when you had never downloaded the standard ReShade shaders: every shader failed to compile with "could not open included file 'ReShade.fxh'", so the DLSS 5 tab never appeared. RHI now downloads the standard shaders too when it needs their ReShade.fxh.
- Fixed Write these to all games, Write peak brightness to all games, the ReShade ⚙ hotkey Apply and Display modes also writing into ReShadePreset.ini, which put your screenshot folder (with your Windows user name) into presets you might share.
- Fixed a new Custom ReShade build never reaching a game that was running when it was copied, and Custom ReShade putting back a ReShade DLL you had deleted from a game.

**Downloads and updates**
- Fixed RHI taking about two minutes to finish checking for games and mods at every launch when a game used OptiScaler DLSS NR: since DLSS NR v0.10.0 it downloaded the wrong 1 GB file from the release (a display filter preview, not OptiScaler), found no OptiScaler in it and tried again next time. It now picks the OptiScaler build, and the game list no longer waits for a DLSS NR or F5 DLSSNR download at launch.
- Fixed reinstalling ReLimiter or Display Commander while offline (or with GitHub's hourly limit used up) failing, and every later install failing too: the downloaded copy was deleted before the new download.
- Fixed installing or updating OptiScaler DLSS NR or F5 DLSSNR (or pressing Refresh) while RHI was already downloading it failing with "file in use": it now waits for that download and uses it.
- Fixed an OptiPatcher update never reaching a game that was running at the time, and OptiPatcher updates being copied into hidden games.
- Fixed new RE Framework versions not being noticed until RHI was restarted, which mattered when RHI sat in the tray for days.
- Fixed Luma mods that are only on Luma's releases page (not its wiki) no longer matching their games after the first background update check, until the next Refresh.
- Fixed RHI sometimes losing track of an add-on it put in a game when several games changed in the same pass, which could leave an old add-on file behind in that game.
- Fixed FrameWarp, URTI and CRCGI updates not appearing in the Component Updates window.

**Interface**
- Fixed a game owned on two stores jumping to the other store's copy when you filtered or searched the game list, and Spotlight keeping the first copy's banner when you switched between the two copies.
- Fixed every Settings visit adding another copy of the DLDSR smoothness slider's update, which piled up while RHI sat in the tray for days.
- Fixed a quick double-click on ReLimiter's Install starting two installs.
- Fixed the selected game's page being built twice at every launch.
- Fixed the corners of game covers in Spotlight showing square past the covers' rounded frames.
- Fixed searching the patch notes in What's New sometimes showing one version's full notes instead of the search results.
- Fixed session logs missing their first lines when RHI was started with Admin Mode on.

### Maintenance
- Launching RHI no longer rewrites files that haven't changed: OptiScaler's Streamline files in game folders, HSF's list of installed files and RHI's add-on record are only written when something is different.
- RHI's saved GitHub answers (several MB) are loaded in the background at launch and only saved again when something changed.
- Folder paths that come from the online manifest (DLSS and Streamline locations, games split into several entries) are checked to stay inside the game's folder.
- DLSS detection's saved paths are now safe to use from several scans at once.
- Startup logs are about 40% smaller: the per-game add-on and wiki-match lines are only written with verbose logging on, replaced by one summary line each.
- Session logs are about 20% smaller: large diagnostic dumps are only written with verbose logging on.
- The installer and app folder are about 370 KB smaller: a duplicate copy of RHI's icon is no longer included.
- The installer no longer picks up leftover .old, .tmp or .bak files.

### Manifest Updates
- CRCGI is no longer offered in Experimental for now. Games that already have it keep it and can still remove it.

## v2.9.6.2

### New
- **RTX Video in Settings.** Settings › Display & HDR now has the NVIDIA App's video settings, for videos in browsers and video players: RTX Video Super Resolution (Off, Auto or a fixed quality) and RTX Video HDR (with peak brightness, middle grey, contrast and saturation). Changes apply straight away, without opening the NVIDIA App. Needs the NVIDIA App and an RTX graphics card; Video HDR also needs Windows HDR on.
- **Monitors in Settings.** Settings › Display & HDR now lists every monitor you have connected: change its resolution and refresh rate, and turn Windows HDR on or off for that monitor alone. It also shows the exact refresh rate in use. A resolution or refresh rate you don't keep within 15 seconds goes back by itself, so a monitor that goes blank fixes itself.
- **CRCGI global illumination (Experimental).** Adds bounced light and soft contact shadows to your games: light from lit surfaces spills onto everything around them. CRCGI is a ReShade effect by FlibbertigibbetLollygagger, with an add-on that hands it the game's own buffers so it can leave the UI and fog alone. Install it from Experimental › Global Illumination and RHI sets it up, turns it on and keeps it updated. Its ⚙ has the main settings (strength, shadows, quality and more), the author's own preset for games that have one (Batman: Arkham Knight, The Witcher 3) and a reset; everything else is in ReShade's overlay. Works in DirectX 10, 11 and 12, Vulkan and OpenGL games (DirectX 9 through DXVK), 32 and 64-bit. Single player only.

### Changes

**HSF**
- Ready for HSF 0.10 and its new XeMFG engine (Intel's frame generation). Installing HSF now asks whether to add Universal MFG Unlocker too, on every RTX card including RTX 50, because XeMFG needs it for 3x to 6x. Picking XeMFG in HSF's ⚙ also offers it if the game doesn't have it yet. In 64-bit DirectX 12 games it goes in as version.dll, the only name HSF loads it under there.

**ReShade**
- Games whose anti-cheat blocks ReShade's add-on support now get ReShade without add-ons automatically, starting with HELLDIVERS 2. It happens once per game: an add-on ReShade already there is swapped (along with RenoDX, ReLimiter and Display Commander, which need add-ons), and if you switch the game back in ReShade's ⚙, your choice stays.

**ReLimiter**
- New **Pacing preference** in Settings › Components › ReLimiter (Lower latency, Balanced or Smoother), the same setting as in ReLimiter v4's overlay. New ReLimiter v4 installs get it, and Write to all ReLimiter games puts it in every game with ReLimiter v4.
- New **Save to global relimiter.ini** button: saves your ReLimiter settings for new installs only, leaving games that already have ReLimiter as they are. The settings there now show what that file holds. Write to all ReLimiter games works as before.
- The frame rate cap now shows **Auto VRR** instead of Off, as ReLimiter itself does since 4.0.4: it follows your display's VRR range.

**BFI Presenter**
- BFI Presenter's ⚙ can now give its presenter realtime GPU priority, which stops flicker in GPU-heavy moments, without needing BFI Presenter's Manager. Choose Allow for my account (one administrator prompt, then sign out of Windows and back in). Presenter GPU priority (Normal, High or Realtime) sets it per game.

**General**
- Screenshots from Steam, the NVIDIA App, Game Bar or any other tool can now show in a game's Screenshots panel and in the RHI overlay: press **Choose folder…** in the Screenshots panel and pick the folder that tool saves to. Each game keeps its own folder; Use default goes back to ReShade's.
- Game Overrides now goes away in RHI 2.9.6.3 (it said 2.9.8). Its settings are already in their new places.
- Scrungus, who made RHI's database of RenoDX mods, is now in the About page's credits.

### Bug Fixes

**General**
- Fixed OptiScaler Nightly never updating: RHI reinstalled the build it already had and offered the same update again on every check. It now downloads the new nightly first.
- Fixed games given a ReShade file name by RHI, such as 007 First Light (dinput8.dll), having ReShade renamed to dxgi.dll on every start and back a few seconds later. A game started in those seconds could load ReShade under the wrong name.
- Fixed a file RHI couldn't delete while removing a mod (usually because the game was still running) being left behind as if it were the game's own, so RHI never removed it later.
- Fixed games on RHI's anti-cheat list not being treated as such until you pressed Refresh: DXVK wasn't blocked in them and the anti-cheat warnings didn't show.
- Fixed HDR switching on Windows 11 24H2 and later: RHI saw HDR as on whenever Auto Colour Management was on, and switched Auto Colour Management instead of HDR. Turning HDR on for a game, and off again afterwards, now works as it should.
- Fixed the DXVK update badge disappearing shortly after start, and DOF Fix sometimes showing the wrong status until Refresh.

**NVIDIA settings**
- Fixed driver settings and DLSS presets from RHI not reaching some games, such as FINAL FANTASY VII REBIRTH. NVIDIA has two profiles for these games with nearly the same name, and RHI was changing the one the game doesn't use.
- Fixed a game's Driver Settings not showing the FPS limit change after installing or removing ReLimiter or Display Commander, until you picked another game and came back.
- Fixed the Neural Rendering column in DLSS / Streamline staying greyed out after adding the NR DLL from Universal MFG Unlocker's, MFG Unlock's or RTX Encore's ⚙, until you picked another game.

**ReShade and mods**
- Fixed installing DLSS5 Feeder from Neural Rendering removing the game's other ReShade shaders. Feeder's shader is now added alongside them. If Feeder already did this in a game, set its shaders back to Global in ReShade's ⚙ › Shaders.
- Fixed HSF 0.10 showing PROBLEM: "ReShade's Generic Depth add-on is off". Generic Depth now stays on in every game with HSF, and goes back off when HSF is removed.
- Fixed iMMERSE LaunchPad sometimes sitting below HSF's effects after a new HSF install. It now goes to the top straight away.
- Fixed removing HSF leaving HSF_safe_try.ini behind (HSF's logs are kept on purpose).

### Manifest Updates
- HELLDIVERS 2 now gets ReShade without add-on support by default, because its anti-cheat blocks add-on ReShade.
- Fixed PCGamingWiki info (engine, graphics API, config folders) missing for about 970 games with accents, ™ / ® or Japanese / Chinese characters in their names, such as Sekiro™: Shadows Die Twice, Stellar Blade™ and games made with LÖVE.

## v2.9.6.1

### Changes
- **One notice for ReLimiter v4 with frame generation mods.** Installing ReLimiter v4 in a game with Universal MFG Unlocker, MFG Ada Unlock, 20/30 FG Unlock or DLSS Enabler no longer says it won't work. Instead you get one notice: they aren't guaranteed to work together, but work on making them compatible is ongoing. Choose Continue or Cancel, or tick Don't show this again. The Dynamic MFG warning hasn't changed.

## v2.9.6

### New
- **Experimental section.** A new section for features that are new and still being tested, in Classic+, Tabs and Spotlight (between Neural Rendering and Management). Each item says what it needs before you install it, and removes cleanly.
- **FrameWarp (Experimental).** Turning and moving feel as smooth as your display's refresh rate, whatever frame rate the game runs at: on every refresh, FrameWarp (XPAR) by xPoiler re-projects the game's newest frame to where the camera is now, and its own frame generation keeps moving characters smooth too. Works in 64-bit DirectX 12, DirectX 11 and Vulkan games, and uses the game's DLSS or FSR when it has them. RHI installs and updates it and sets up Unreal Engine games for it; for Unreal Engine games with DLSS it also adds the launch options -slforcetagging -slviewextension to RHI's launch arguments (add them to Steam's launch options too if you start the game there). Before installing, it warns you about anything in FrameWarp's way: a frame rate limiter (ReLimiter, Display Commander, or the NVIDIA limit, which it can turn off for the game), GPU scheduling being off, or a missing Visual C++ runtime. On NVIDIA cards its ⚙ can also add NVIDIA Latewarp (Reflex 2 Frame Warp). Run the game in a borderless window and use the XPAR tab in ReShade's overlay. Single player only.
- **URTI (Experimental).** URTI by Skynizz adds ray-traced reflections to DirectX 12 games that don't have them: puddles, wet streets, windows and polished floors. RHI installs, updates and switches it on, so it works as soon as the game starts; F7 turns it on and off in the game. Its ⚙ has URTI's settings, with a button to go back to the recommended profile. Needs a 64-bit DirectX 12 game, ReShade 6.8 or newer with add-on support, and a ray tracing graphics card (NVIDIA RTX 20 or newer, AMD RX 6000 or newer). Only tested in Red Dead Redemption 2 so far, and it doesn't draw while HSF is in the same game (RHI warns you). Single player only.
- **G-SYNC on each monitor.** A new ⚙ beside Settings › Driver Settings › G-Sync lists your monitors and lets you allow G-SYNC on each one. It's the same switch as in the NVIDIA app (System › Displays), which G-SYNC Compatible monitors that NVIDIA hasn't validated need before G-SYNC works on them; RHI's G-Sync setting couldn't turn it on for those monitors. Changes save straight away and apply when the graphics driver next starts: restart Windows, or use Restart driver now (screens go black for a few seconds; needs Admin Mode). A driver restart resets GPU overclocks and undervolts (MSI Afterburner, the NVIDIA app's Performance tuning), so reapply them afterwards.
- **DLSS 5 with MFG Unlock.** MFG Unlock 1.12.0 can run NVIDIA's DLSS 5 neural rendering in DirectX 12 and Vulkan games, and its ⚙ has a new DLSS 5 section to turn it on. RHI puts NVIDIA's nvngx_dlssnr.dll beside the game's exe for it (MFG Unlock doesn't include it) and takes it out again when you turn DLSS 5 off or remove MFG Unlock, unless something else still uses it. Restart the game once after turning it on; Ctrl+F8 then turns it on and off in the game. The ⚙ warns when another DLSS 5 add-on is installed, because MFG Unlock's DLSS 5 stands aside while one is loaded.
- **Texture Filtering in Driver Settings.** Three new per-game NVIDIA settings from Profile Inspector: LOD Bias, Anisotropic Filtering and texture filtering Quality. A negative LOD bias sharpens the blurry textures some games' DLSS leaves behind (Dead Space Remake, the RE4 DLSS mod), and the list marks a starting value for each DLSS mode. RHI also turns on the transparency supersampling setting DirectX 10, 11 and 12 games need for the bias to work. Anisotropic Filtering forces 2x to 16x, and High Quality turns off the driver's texture filtering shortcuts.
- **HSF frame generation engine.** HSF builds with XeMFG (Intel's XeSS frame generation, run inside DLSS-G) get an Engine choice in HSF's ⚙: DLSS-G or XeMFG. It applies the next time the game starts. XeMFG needs Universal MFG Unlocker for 3x to 6x on every RTX card, RTX 50 included; without it XeMFG stays at 2x, and the ⚙ says so.
- **HSF test builds by drag and drop.** Drop an HSF build's zip on RHI, straight from Discord or as a saved file, and pick the game. RHI installs it like a release, keeps your HSF settings, and leaves it in place until the next HSF release instead of putting the current release back over it. A build set to XeMFG offers Universal MFG Unlocker too.
- **Your Steam library artwork in Spotlight.** The covers and banners you've set for your games in Steam now show in Spotlight, including games from other stores that you've added to Steam as non-Steam games. Art you pick in RHI still comes first. Turn it off in Settings › Accounts & Data › Artwork.
- **Missing artwork filled in from SteamGridDB.** With a SteamGridDB API key added, games Steam has no cover or banner for get the top-rated one from SteamGridDB. Turn it off in Settings › Accounts & Data › Artwork.

### Changes

**ReLimiter**
- ReLimiter v4 is now the default for every game on an NVIDIA card, whatever its graphics API: 32-bit, Vulkan, DXVK, OpenGL and DirectX 9, 10 and 11 games move to v4 on their next update, like DirectX 12 games. v4 is only tested in 64-bit DirectX 12, so ReLimiter's ⚙ › Version says when it's untested in a game; pick v3 there if it doesn't work well. PCs without an NVIDIA card stay on v3.
- Games moving between v3 and v4, and new v4 installs, get your relimiter.ini template instead of a file with only RHI's settings, without the settings only the other version uses. Deploy relimiter.ini does the same for the version installed in the game.
- Installing ReLimiter v4 warns first in games where it won't work as intended: when Dynamic Multi Frame Generation (DMFG) is on in the game's NVIDIA driver settings (turn it off in DLSS / Streamline › Multi Frame Gen), or when Universal MFG Unlocker, MFG Ada Unlock, 20/30 FG Unlock or DLSS Enabler is installed from Extras. Choose Install anyway to go ahead. ReLimiter's ⚙ › Version shows the same warnings.
- Allowing or removing PC Latency in Settings › Components › ReLimiter now turns it on or off straight away in every game that has ReLimiter v4, instead of at each game's next ReLimiter update. Games running at the time keep their setting until ReLimiter next updates in them.
- Settings › Components › ReLimiter has keys for Previous / Next OSD preset, Move OSD, Blackout other monitors and OLED Care. They show what's in ReLimiter's shared presets file and save there straight away; Write to all ReLimiter games also puts them in every game's relimiter.ini.

**Game Overrides is moving**
- Game Overrides goes away in RHI 2.9.8. Each of its settings is already where you'd look for it, and until then a change in either place shows in both:
- The game's settings ⚙ (next to its name) has Game name, Bitness, Graphics API, Launch executable and arguments, and Reset this game's settings (the same as Reset Overrides), in four groups: Game, Launching, Overlay and display, and Reset. Launch options also save when you press Enter.
- Every component's ⚙ (ReShade, RenoDX, ReLimiter, Display Commander, OptiScaler, RE Framework, DXVK) has an Update All row, Include or Exclude, in place of Game Overrides › Update inclusion.
- ReShade's ⚙ is reorganised into Setup (Graphics API, ReShade channel, ReShade DLL name, Load ReShade as ASI), Shaders and addons (Shaders, Addons, Select ReShade Preset), Hotkeys, Updates (Update All, Keep ReShade.ini updated) and Files.
- The RenoDX ⚙ has a Mod matching section with the wiki mod name and wiki lookup.
- Display Commander's ⚙ and OptiScaler's ⚙ have their DLL name.
- What Game Overrides' summary used to list now shows where it belongs, in every layout: a component's overrides (ReShade channel, shaders and addons, DLL names, left out of Update All) on its card in Overview and Spotlight's What's installed, in brackets after its version in the Components summary, and on OptiScaler's row in Extras. A Graphics API override shows as the API tag in the game's header, marked (override), and a Launch args tag appears when launch arguments are set (hover it to see them).

**General**
- What's New now starts with what changed since the version you had, so after a beta update you can see what's different without checking GitHub. The full notes for the version follow underneath as before.
- When GitHub stops accepting your GitHub token (it expired or was revoked), RHI tells you in a pop-up instead of only a line in the status bar, with a link to make a new token and a button to Settings. It shows once per token.
- DLDSR's Apply warns that the graphics driver restart resets GPU overclocks and undervolts (MSI Afterburner, the NVIDIA app's Performance tuning), so you can reapply them afterwards. Applying DLDSR smoothness, which restarts the driver too, now asks first with the same warning.

**Spotlight**
- The side panel has previous and next arrows at the top, so you can move between Components and the Tune this game sections without closing it. Hover an arrow to see which section it opens.
- Drag the side panel's left edge to make it wider or narrower (double-click the edge to go back to the automatic width). Only the width changes; text and controls stay the same size.
- The Filters button opens the engine, mod and saved-search filters in a small pop-up beside it, so the window's layout no longer changes when you open them.
- What's installed shows each component's version and overrides in green, like the Tune this game tiles.

**Extras**
- Extras has a Detailed / Compact switch at the top (Tabs and Spotlight). Compact shows just each item's name, status and buttons, so the list takes far less room; hover a name for its details.

### Bug Fixes

**Components**
- Fixed RHI's peak brightness not applying to Unity RenoDX mods, and RHI removing a toneMapPeakNits line you added to reshade.ini yourself. Unity mods spell the setting toneMapPeakNits while other mods use ToneMapPeakNits, and RHI only wrote the second. RHI now writes the spelling the installed mod uses (from Settings, the RenoDX ⚙ and Deploy ReShade.ini) and removes the other spelling older versions added.
- Fixed switching or removing a Neural Rendering method deleting nvngx_dlssnr.dll even when the NR Cost Scaler wasn't installed, which took the DLL away from other components still using it (such as MFG Unlock's DLSS 5).
- Fixed RHI's VRR frame rate caps for ReLimiter (its ⚙ and Settings) and Display Commander sometimes being one higher than ReLimiter's own VRR Cap, so picking it in one showed as Custom in the other. RHI now works the caps out from your display's exact refresh rate as ReLimiter does: a 240Hz display running at 239.96Hz gives 223, not 224. The 200Hz and 500Hz caps are now 188 and 430, ReLimiter's numbers too.
- Fixed ReLimiter's overlay key not working when set to a numpad, arrow or punctuation key (RHI wrote names like Num2 that ReLimiter doesn't recognise).
- Fixed choosing -------- for Display Commander's DLL name not clearing the saved name when Display Commander wasn't installed.

**General**
- Fixed the Refresh button not checking for component updates when Settings › General › Background checks is Minimal (and, with it On, until the hourly check was due), so new versions such as a ReLimiter release didn't show and the last check time didn't move. Refresh now always checks, like Check for updates in Settings.
- Fixed dropping an archive link (for example from Discord) doing nothing when it couldn't be downloaded, such as an expired Discord link. RHI now shows that it's downloading, and says why when it fails.
- Fixed Spotlight artwork, the Steam Community link and PCGamingWiki details missing for games whose store name leaves out punctuation from the official title, such as Assassin's Creed Black Flag Resynced on Ubisoft Connect.
- Fixed the DLSS / Streamline and Driver Settings summaries (Spotlight's Tune this game tiles, the Tabs layout's At a glance tiles and collapsed section headers) showing old values after changing a DLSS preset or render scale, VSync, FPS Limit or Smooth Motion, until you moved to another game.
- Fixed the mouse wheel not scrolling Settings while the pointer was over the section list on the left or the space beside it.

### Manifest Updates
- Updated the description of SD Shaders by Starodubysko in Shaders & Addons to cover the whole pack.
- Added an install warning for The Ascent: it now has native HDR, made by Pumbo of The HDR Den, so RenoDX shouldn't be used in it.
- Support the Mod Authors: added Ostad (RenoDX and Luma mods) with a Ko-fi link.

## v2.9.5

### New
- **ReLimiter v4 support.** ReLimiter v4 needs an NVIDIA graphics card and is built for DirectX 12, so once it's released RHI moves only DirectX 12 games on NVIDIA cards to it and keeps every other game on the last v3 release. DirectX 9, 10 and 11 games can opt in from ReLimiter's ⚙ › Version. 32-bit, Vulkan, DXVK and OpenGL games, and PCs without an NVIDIA card, stay on v3. A game moving between v3 and v4 gets a fresh relimiter.ini with RHI's settings (on-screen display key, shared presets, DLSS info, frame rate cap), and your old file is kept as a backup beside it. v4 can also show NVIDIA PC Latency (PCL) on its overlay. The new PC Latency (PCL) button in Settings › Components › ReLimiter gives Windows the permission it needs (once for your whole Windows account; sign out and back in afterwards), and from then on RHI turns PCL on in each game it installs v4 in.
- **Backup and restore.** Reformatting or moving to a new PC? RHI can now bring everything with it: its settings, every per-game choice, your presets, custom builds and artwork, what's installed in each game, the games' settings files (ReShade, ReLimiter, OptiScaler and others) and your NVIDIA driver settings. Choose a backup folder that survives a reformat (another drive, OneDrive, a USB stick) in Settings › Tools & Maintenance › Backup and restore, and RHI backs up on its own, at most once a day and only when something changed, keeping the newest 5. To restore, use Restore from a backup in Settings, or the option on the welcome screen of a fresh install. Once your games are found, RHI shows what was installed in each one, all ticked, and puts it all back with your settings. Not included: your GitHub token and API keys, and Extras such as HSF or RTX Encore, which you install again yourself (their settings are kept).
- **Choose your ReLimiter version.** ReLimiter's ⚙ has a new Version section: pick any release for a game, or Latest. A game on a picked version is left out of update checks and Update All until you choose Latest again. Your relimiter.ini settings are kept when the version changes.
- **BFI Presenter now installs per game,** from Extras › Motion Clarity. Before, turning it on for all games in the add-on list made every ReShade game flicker. RHI picks the right version for each game (the ReShade add-on for DirectX 9, 11, 12 and OpenGL games, the Vulkan layer for Vulkan and DXVK games) and can set the game's NVIDIA settings the way BFI Presenter needs them (G-SYNC off, vertical sync on, no frame rate limit, maximum performance). Its ⚙ checks the game's setup with one-click Fix buttons, shows the game's notes from BFI Presenter's tested-games list and has its main settings. Games that already had it keep it.
- **Beta updates.** Turn on "Get beta updates" in Settings › General › Updates to try test builds of the next version early. RHI moves you to the full release when it's out, and turning it off never downgrades you.
- **Batman: Arkham City RenoDX mod.** boostedwarr's mod, with DLAA and FSR anti-aliasing, installs straight from RHI. RHI adds the DLSS and FSR files it needs and sets the game's launcher options for it (DirectX 11, MSAA and FXAA off, Depth of Field on). A pop-up before the install explains the few things to do in the game, and uninstalling removes everything RHI added. RenoDX mods that come as a .zip now install like any other.
- **RTX Encore presets.** Save a game's RTX Encore settings into one of six named slots at the top of its ⚙, then apply them to any other game.
- **SteamGridDB artwork.** In Spotlight, right-click a game › Artwork to browse covers and banners from SteamGridDB. Needs your own free SteamGridDB API key (Settings › Accounts & Data).
- **Keep ReShade's built-in add-ons on.** RHI turns ReShade's Generic Depth and Effect Runtime Sync add-ons off by default; the new Built-in add-ons option in Settings › ReShade keeps them on. "Write these to all games" applies it straight away.

### Changes

**General**
- The welcome screen for new installs is redesigned: one page with the ReShade choice, an optional GitHub token (with a link to make one, so RHI starts with 5,000 GitHub requests an hour instead of 60) and Restore from a backup.
- Updating RHI from inside the app no longer walks you through the installer. A small progress window shows, then RHI reopens and tells you it was updated. Your install folder and shortcuts stay as they were. Windows still asks for permission unless Admin Mode is on.

**Collections**
- New Manage collections window (the Manage button beside "+ Collection", or right-click a collection or a game). Create, rename, reorder and delete collections, and tick games in or out from your whole library with a search. Add all / Remove all apply to everything the search finds, and games RHI no longer finds are listed so you can tidy them away. Works with a controller too.
- Select several games with Ctrl or Shift click (Classic and Tabs), then right-click to add them all to a collection, start a new collection with them, or remove them from one.

**Look and Settings**
- The Game settings ⚙ beside a game's name (RHI overlay, display modes, Block Steam updates) is now in every layout, not just Spotlight.
- Settings are tidier: interface, top bar and game list sizes sit with the colour theme in a new Appearance card (General), Removed games sits with Custom game folders in a Game library card (Tools & Maintenance), and Achievements and RHI overlay are one section, Overlay & Achievements.
- Custom colour themes have two new colours, Button text and Footer text (left unset, they look as before; share codes include them). Picking a colour now shows a small live preview of a game page beside the colour picker.

**Extras**
- Frame generation tools are grouped by what the game needs: "Frame Gen for Any Game" and "Games With DLSS Frame Gen". Each one lists the graphics cards, games and graphics APIs it supports.
- Extras that don't work together can no longer be installed in the same game (for example OptiScaler and DLSS Enabler, or two MFG unlocks). The install button tells you what to remove first.
- Installing Universal MFG Unlocker, MFG Unlock or 20/30 FG Unlock in a game with anti-cheat now warns you first. Their authors say they aren't supported with anti-cheat and could get you banned.
- RTX Encore can now add DLSS upscaling and DLSS Frame Generation to games that don't have them: RHI supplies NVIDIA's files (never over the game's own), and you turn them on in the ⚙'s new Games without DLSS section. RTX Encore also warns when ReShade is installed as dxgi.dll, where its in-game menu may not open and DLSS Frame Generation can crash games that have their own FSR frame generation.
- Universal MFG Unlocker is updated for version 1.7.1, including XeMFG in games without frame generation of their own, Vulkan and DirectX 11 support, and its tab in OptiScaler's menu. On RTX 30 and 40 cards in DirectX 12 games, RHI now adds the two Microsoft files the mod needs for RTX Hair (and removes them with the mod). Its ⚙ has new RTX Hair and DLSS 5 sections, and warns when stable OptiScaler is installed.
- MFG Unlock is updated for version 1.10, with its new method names and the new Add frame generation option (experimental), which adds frame generation to games that have DLSS upscaling but none of their own. It can no longer be installed in 32-bit games, which it doesn't support.
- DLSS Enabler's ⚙ now has its frame generation settings, so you can set them before starting the game. Its description now makes clear it needs a DirectX 12 game with DLSS Frame Generation; OptiScaler is the other way to use it.
- HSF's in-game keys (frame gen on/off, multiplier, overlay on/off) can be set in Settings › Components › HSF and written into every game with HSF, or changed for one game in HSF's ⚙. The frame gen and overlay keys need an HSF version newer than 0.9.8.6.
- 20/30 FG Unlock is updated for version 0.4.2 (RTX 40 and 50 support, 6X and more) and has a new Log detail option. It can no longer be installed alongside HSF, and reminds you to turn OptiScaler's frame generation off where OptiScaler is installed.
- The UMFG XeFG OptiScaler preset now says it's for DirectX 12 games with OptiScaler nightly, F5 or DLSS NR, and tells you why when a game can't use it.

**RenoDX**
- The generic Unity RenoDX mod now downloads a newer build from its new home (64-bit for now). Installed copies show an update.

### Bug Fixes

**General**
- Fixed RHI not opening at all with Admin Mode on after RHI was reinstalled in another folder, or with the portable version. RHI now opens without admin rights and explains how to set Admin Mode up again. Uninstalling RHI also removes Admin Mode.
- Fixed an interrupted download leaving a broken file that RHI then installed into games.
- Fixed RHI losing track of what it installed in a game when two installs ran at once.
- Fixed overlay notes, playtime, saved shader profiles and OptiScaler preset slots being wiped when their file couldn't be read.
- Fixed update checks stopping until RHI was restarted after reaching GitHub's hourly limit.
- Fixed RHI offering updates that had been withdrawn.
- Fixed automatic updates installing the same updates again when RHI was restarted soon after.
- Fixed ReShade add-ons you'd picked, and OptiScaler's Streamline files, never coming back after Purge staging files.
- Fixed GITC Uplift's and HSF's shaders being removed from games on the first launch after Purge staging files or a fresh RHI folder. They came back on the next launch.
- Fixed very high CPU and memory use after launching some Unreal Engine 3 games, such as Remember Me.
- Fixed Microsoft Store apps that aren't games showing up as Xbox games. RHI now lists the same games the Xbox app does. Thanks to the Special K team, whose SKIF launcher showed how.
- Fixed some Steam games showing a number ("appid_244160") instead of their name.
- Fixed Epic games not launching from RHI in Admin Mode while the Epic launcher was running as administrator.
- Fixed DLDSR errors only saying "check logs". When RHI isn't running as administrator, which DLDSR changes need, the message now says so and how to fix it.
- Fixed a repeating error filling the logs folder with crash reports.
- Fixed Discord links: Help › Discord now opens an invite (it showed an empty server if you weren't already in The Ultra Place), the FAQ's Ultra+ invite works again, and the old HDR Den link is gone (HDR Den is now part of the RenoDX Discord).

**ReShade and shaders**
- Fixed RHI sometimes deleting your own reshade-shaders folder.
- Fixed uninstalling ReShade deleting ReShadePreset.ini, and reshade.ini in games where you'd locked it.
- Fixed installing ReShade under another name (opengl32, d3d12, version, winmm or .asi) replacing another mod's file without asking. RHI now asks and keeps a backup.
- Fixed "Deploy ReShade.ini" to all games changing locked and hidden games.
- Fixed ReShade not loading in DOOM Eternal (Vulkan).
- Fixed renaming ReShade to dxgi.dll in Game Overrides not renaming the file.
- Fixed the Overlay Key and Screenshot Key boxes in ReShade's ⚙ ignoring Insert, Delete, Home and End. Backspace now only clears the screenshot key, as in Settings.

**OptiScaler**
- Fixed OptiScaler deleting or replacing the game's own DLSS files without a backup.
- Fixed OptiScaler updates deleting ini files you'd saved with Save ini.
- Fixed OptiScaler and DXVK overwriting or deleting each other's files.
- Fixed uninstalling OptiScaler deleting the backup of a Special K or ENB file.
- Fixed installing OptiScaler making RHI forget other mods in the same game (DLSS5 Tool Foveated, Neural Rendering, RTX Encore, HSF).
- Fixed installing OptiScaler failing when a newer release couldn't be downloaded.
- Fixed OptiScaler sometimes installing an older DLSS version instead of the newest.
- Fixed uninstalling OptiScaler leaving files behind, mostly after switching versions.
- Fixed games with DLSS Enabler showing OptiScaler as installed. Affected games are corrected automatically.

**DLSS, Streamline and Neural Rendering**
- Fixed "Restore" / "Default" in DLSS & Streamline deleting DLSS files that other mods installed.
- Fixed Streamline version changes going ahead without a backup, and "Default" putting back outdated files after a game update.
- Fixed DLSS version changes and auto-updates replacing the NR Cost Scaler. Cost Scaler updates also keep your settings now.
- Fixed the Neural Rendering file not coming back after it went missing (for example removed by an antivirus), and not changing when you picked a different NR version.
- Fixed picking NR 310.9.16 (NVIDIA's original) installing the 310.9.16 (20/30/40/50) build instead when that one was already downloaded.
- Fixed ReShade not starting in some DirectX 9 games with the DLSS5 Feeder method. If it happened to you, reinstall the Feeder add-on in that game.
- Fixed some DLSS files from Luma or RTX Encore not showing until the next full scan.

**Luma**
- Fixed uninstalling or turning off Luma deleting your own shaders, or reshade.ini while ReShade was still installed.
- Fixed installing a Luma mod replacing OptiScaler, DXVK, Special K or ENB without a warning or backup.
- Fixed half-extracted Nexus or Luma downloads being installed.

**DXVK and dgVoodoo2**
- Fixed a failed DXVK install showing as installed.
- Fixed uninstalling DXVK while the game was running leaving it half-removed. RHI now asks you to close the game first.
- Fixed DXVK in DirectX 9 games overwriting RHI's backup of ReShade or the game's own d3d9.dll. Uninstalling repairs affected backups.
- Fixed reinstalling DXVK in DirectX 10 and 11 games forgetting the game's own backed-up file.
- Fixed DXVK with stable OptiScaler going in a folder OptiScaler doesn't read.
- Fixed dgVoodoo2 showing as installed in some DirectX 9 games, and removing it deleting ReShade's or DXVK's file.

**NVIDIA Driver Settings**
- Fixed turning G-SYNC off for a game (Driver Settings, BFI Presenter) leaving it on. Games you turned it off for before now show G-SYNC as Enabled; turn it off once more to finish the job.

**RenoDX and UE-Extended**
- Fixed Unreal Engine games played from both Steam and Game Pass getting UE-Extended's settings in the other store's folder, where they had no effect.

**Other mods**
- Fixed RE Framework, ASI Loader and other mods that use dinput8.dll overwriting each other. File name pickers now show which names are taken.
- Fixed RTX Encore's Neural Rendering not working with RHI's NR file. RTX Encore now gets NVIDIA's original 310.9.16, and older copies are replaced automatically. Thanks to TheSuppaOnion for the report.
- Fixed DLSS Enabler replacing a game file without a backup and deleting it on uninstall.
- Fixed installing Universal MFG Unlocker as binkw64.dll or bink2w64.dll replacing the game's own video file. The game's file is now kept beside it, as the mod needs, and existing installs are repaired automatically. Those names are greyed out in games without that file.
- Fixed 20/30 FG Unlock losing your XeSS and log settings when the mod updated, its ⚙ showing the wrong Speed Tier, and a failed install saying "Download failed".
- Fixed the 20/30 FG Unlock update for installs older than 0.4.0 replacing another mod's version.dll.
- Fixed uninstalling Universal MFG Unlocker, RTX Encore or 20/30 FG Unlock leaving the mod behind on installs from older RHI versions.
- Fixed installing RTX Encore sometimes leaving a game without its own XeSS files.
- Fixed DLSS Fix removing other add-ons from ReShade's early-load list, which MFG Unlock needs on RTX 20 and 30 cards.
- Fixed 32-bit games getting 64-bit add-ons when DLSS5 Tool or DLSS Tool (ShortFuse) was selected.
- Fixed uninstalling the Ryubing emulator add-ons leaving some behind, and its update check reading the wrong file.

### Manifest Updates
- Added the BaBa Shaders pack by Barbatos (global illumination, ambient occlusion, reflections, sharpening, debanding, anti-aliasing and more).
- 007 First Light: ReShade now installs as dinput8.dll, as the RenoDX mod's instructions say (with dxgi.dll the game may not start). Already installed? Reinstall ReShade.
- Batman: Arkham City GOTY: ReShade now installs as dxgi.dll, which its RenoDX mod needs. Already installed? Reinstall ReShade.
- Death Stranding Director's Cut now finds its RenoDX mod, and the original Death Stranding no longer shows the Director's Cut mod.
- NieR Replicant ver.1.22474487139... now finds its Luma mod.
- Added NVIDIA's original Neural Rendering 310.9.16 to the NR version lists, as "310.9.16". The modified "310.9.16 (20/30/40/50)" build stays the default.
- Updated MFG Unlock's description for its new method names.

## v2.9.4

### New
- Added "Block Steam updates" to the Game settings cog (beside a Steam game's title). It makes the game's Steam app manifest read-only so Steam can't update the game, which keeps mods working until they're updated for the new version. Turn it off to let Steam update again.

### Bug Fixes
- Fixed RHI saying it's up to date when a newer version is out, after GitHub's hourly request limit was reached (automatic and manual update checks).
- Fixed an expired or revoked GitHub token silently stopping RHI from getting new data and updates (game fixes, newly unlocked features such as HSF, component and shader updates). RHI now stops using a token GitHub rejects, carries on without it, and asks you to add a new one in Settings › Accounts & Data.
- Fixed shader packs added through the online manifest (such as SD Shaders by Starodubysko, Zenteon+ and UltrawideSideGlass) never updating after their first download.

## v2.9.3

### New

**RHI overlay**
- Press Alt + ` in a game, or hold View + Menu on a controller, and RHI opens full screen over it, like the Steam overlay. Press it again, or Esc (B on a controller), to go back to the game. RHI must be running, but the tray is fine. It only opens over games in your RHI library, not over other apps.
- Everything is on one screen, laid out to fit it: three columns on wide and ultrawide screens (your game info, screenshots, achievements), two or one on narrower ones. Each column scrolls on its own.
- Session and playtime: how long you've been playing, your total playtime (Steam's own count for Steam games; for other games RHI counts the time the game is in front), whether Windows HDR is on for the game's monitor (with its peak brightness) and, on handhelds and laptops, the battery.
- Achievements: your Steam or Xbox achievements for the game, with search, unlock dates and rarity. Locked ones are sorted most-earned first, so the easiest next ones are at the top. Uses the switches in Settings › Achievements.
- Screenshots: your ReShade screenshots of the game, newest first. Open one large and step through them, copy, delete (to the Recycle Bin) or open it. New screenshots show up straight away.
- This game: what RHI has installed in the game, with versions and any updates waiting, plus its DLSS and Streamline versions and the DLSS presets and render scale set in its NVIDIA profile.
- Info and links: your own notes for the game (also under Game notes… when you right-click a game in RHI), the RenoDX and Luma notes, and the game's Nexus, PCGamingWiki, ultrawide fix, Ultra+ and Discord links.
- Nothing is installed into the game, so it works with any game RHI knows, including games started from Steam or a shortcut. It works in borderless and windowed games and games using Windows' fullscreen optimisations, but can't show over true exclusive fullscreen.
- It's off by default: turn it on in Settings › RHI overlay, where you can also change the key or turn off the controller shortcut.
- Turn it off for one game with the new cog button beside the game's name in Spotlight (Game settings › RHI overlay). Its key then goes to that game instead.
- Games can still see your controller while the overlay is open. To stop that, turn on Pause the game while open in Settings › RHI overlay: RHI freezes the game until you go back to it. It's experimental and off by default; single-player games only.

**HSF frame generation**
- New HSF row in Extras › MFG Unlocks. HSF (Hunter's Sloppy Frames, by Capt-Hunter) is a ReShade add-on that adds DLSS frame generation, up to 6x, to DirectX 9, 11, 12 and Vulkan games that don't have it, 32-bit games included (Vulkan: 64-bit games).
- One click installs everything it needs: the add-on, HSF's Streamline and frame generation files, HSF.ini, HSF.fx and iMMERSE LaunchPad for optical flow, with HSF's licence files in its own folder. Set the multiplier and turn FRAME GEN on in HSF's tab in the ReShade overlay.
- DirectX 12 games work from the first launch: RHI sets up HSF's DirectX 12 mode before the game starts, so there's no restart. It follows your Rendering API override, and the ⚙ can set it up for a game RHI doesn't know runs DirectX 12.
- RHI keeps HSF up to date in the games it installed it in. Each update brings HSF's clean HSF.ini, as HSF asks, with your HSF settings carried over. The ⚙ shows the installed version and DirectX 12 mode, and turns LaunchPad off if you use LumeniteFX or the game's own motion instead.
- RTX 20, 30 and 40 cards: installing HSF offers Universal MFG Unlocker too, which those cards need for HSF's frame generation (RTX 40 for more than 2x). RHI detects your graphics card and doesn't ask on RTX 50. 64-bit games get the usual DLL name choice next to the game's exe; 32-bit games get it in HSF's own folder, where HSF loads it. It comes without the RTXMFG-XeSS folder, which HSF doesn't use.
- Vulkan games use ReShade's Vulkan layer. RHI tells you when a DirectX copy of ReShade (dxgi.dll) in the game's folder would keep HSF out.
- Needs ReShade with add-on support and an RTX 40 or newer GPU (RTX 20 and 30 through Universal MFG Unlocker). Never use it in games with online anti-cheat.

**Display modes (Monitor / TV)**
- Save sets of the settings RHI applies to a game and switch between them from its page, e.g. one for your monitor and one for your TV, or for trying different setups. Modes don't change your display themselves.
- Turn it on in Settings › Display › Display modes. The switch then appears beside the HDR and resolution buttons in Classic+, Tabs and Spotlight, and in the game menu (right-click a game).
- It starts with Monitor and TV. Add up to 6 modes (e.g. Handheld), rename and reorder them, and set each mode's values with Edit... (e.g. DLDSR on, DLSS preset M at 50% and HDR on). Every game you switch to that mode gets them.
- What a mode can swap: RenoDX peak, game and UI brightness; RTX HDR peak brightness; ReLimiter, Display Commander and NVIDIA driver frame rate caps; DLSS frame generation (off, 2x to 6x or dynamic); DLSS Super Resolution and Ray Reconstruction presets and render scales; the ReShade preset; ReShade overlay and screenshot keys, ReShade controller navigation and the ReLimiter OSD key; and, when you launch from RHI, Windows HDR, which display gets HDR, the resolution and the launch arguments.
- Custom mode for one game: the ⚙ beside a game's mode switch can make a Custom mode just for that game. Tick the settings it changes and set their values right there. It shows as Custom beside your other modes only for that game; settings it doesn't tick get the game's normal values while it's picked. Delete it from the same ⚙.
- Games start with their mode off and use your global settings. Click a game's active mode again (or pick Off in the ⚙ or the game menu) to turn its mode off: it goes back to your global settings (peak brightness, ReShade keys, ReLimiter frame rate cap and OSD key; the NVIDIA frame rate cap follows the global one), and settings with no global value go back to what the game had before you first switched it. HDR and resolution go back to the game's HDR and Resolution buttons.
- A mode only needs the values that differ: anything a mode has no value for uses the game's normal value (your global setting, or what the game had before modes).
- Values stored in the game's files are written as soon as you switch, so they also apply when you start the game from Steam or a shortcut. HDR, resolution and launch arguments apply when you launch from RHI.
- Switch all games: put every game in one mode at once, e.g. for an evening on the TV, or turn every game's mode off. Deleting a mode turns off the games in it.
- ReShade and ReLimiter installs and updates, and the Settings buttons that write peak brightness, keys or ReLimiter settings to all games, keep a game's display mode values while it's in a mode. Settings › Display modes says so at the top.

**Source engine games**
- RenoDX's Source engine mod now installs from RHI in one click for the games in the Source list (Half-Life 2, Portal, Portal 2, Left 4 Dead 2, Team Fortress 2, Garry's Mod and more), with a Source Engine badge on the game.
- RHI does the whole setup from the RenoDX instructions: ReShade as d3d9.dll in the right folder, DXVK (stable) loaded through ReShade, and the reshade.ini and dxvk.conf settings. 32-bit games use the bin folder and 64-bit games the main folder. Garry's Mod gets both versions set up (bin for 32-bit, bin\win64 for 64-bit), sharing one set of shaders. Updating the mod keeps it all up to date, and uninstalling removes it again.
- -insecure is added to the game's launch options in RHI. It turns VAC off, so don't join VAC-secured servers while the mod is installed. If you start the game from Steam, add -insecure to its launch options there too.
- In the game, set High Dynamic Range to Full in the advanced video settings.
- If RHI already installed ReShade in a 32-bit Source game's main folder, it's moved to bin.

**Colour themes**
- New Colour theme setting in Settings › General. Pick Default, OLED Black, Midnight Blue, Ember, Forest, Kiro, Slate, High Contrast or Colour-blind Friendly and RHI changes colour straight away, no restart needed.
- Custom lets you choose your own colours: background, panels, text, accent, buttons and the status colours (installed, update available, warning, error). Start from any built-in theme and adjust it from there. RHI warns you if text would be hard to read.
- Share a custom theme as a line of text: Share theme copies a code (RHI-THEME:...), and Import theme takes a code someone shared, pasted in, and applies their colours. No files needed.
- Colour-blind Friendly swaps the green, purple, amber and red status colours for blue, pink, yellow and orange, which stay distinct with red-green colour blindness.

**All OptiScaler settings**
- New All Settings section in the OptiScaler ⚙: every setting in the game's OptiScaler.ini, with the options the installed OptiScaler build lists in its own ini. Custom builds and forks show their own settings and values (like F5's FG outputs) without waiting for an RHI update.
- Pick a section or search all settings; hover one for its description. Nothing is written until you press Apply, and the old ini is backed up first.
- Applied changes are saved for that game and written again when OptiScaler is reinstalled, updated or switched to another version.
- New Save ini and Load saved ini buttons at the bottom of the OptiScaler ⚙. Save a game's OptiScaler.ini under any name (as many as you like), or add one from a file, then load it into any game. The game keeps using it after a reinstall or update.

**Foveated DLSS5 Tool**
- New Foveated switch in Neural Rendering for the DLSS5 Tool and DLSS5 Tool + DX11 Bridge methods. It installs FoveatedDLSS5 (by maximedgoulet) instead of the stock add-on: Neural Rendering runs at full resolution in the centre of the screen, at lower resolution around it, and not at all at the edges. The author measured about 65% more fps, and the gain is biggest on ultrawide screens.
- With the switch on, the version list shows Foveated releases. Latest keeps it up to date on its own, and RHI's stock DLSS5 Tool updates no longer replace it. Switching while installed swaps the add-on in place.
- Each download is checked against the hash published with the release.
- It's a pre-release built on an older DLSS5 Tool (7.5.0-rc5). Turn on foveation and set the zones in the add-on's own settings in the ReShade overlay.

**ANR FG preset**
- New ANR FG preset in the OptiScaler ⚙. It installs ANR FG (Apex Neural Rendering frame generation, beta) and sets OptiScaler up to run it in place of the game's DLSS frame generation. Turn on DLSS frame generation in the game to use it.
- Needs OptiScaler Nightly, or a fork or custom build based on a recent Nightly (RHI checks the installed build), and a game with DLSS frame generation. Works on NVIDIA RTX 20 and newer and GTX 16, AMD RX 5000 and newer, and Intel Arc.
- RHI downloads the newest ANR FG release from Apex Compute's GitHub and checks it against the release's published hashes. Applying the preset again updates it, and your ANR settings (nr_fg.ini) are kept.
- Warning: ANR FG is closed source. Apex Compute publishes only the DLL, not its code, so nobody outside Apex Compute can check what it does. RHI tells you this before the first install, and you decide whether to go ahead.

**Screenshots in Spotlight**
- New picture button beside the game's name in Spotlight: opens your ReShade screenshots of the game in the side panel, newest first.
- Click a screenshot to open it. Right-click it to set it as the game's banner, copy it, show it in its folder or delete it (to the Recycle Bin).

**Compile shaders now**
- New Compile shaders now button in Settings › Driver Settings, under Shader pre-compile. It runs NVIDIA's shader compiler straight away (the NVIDIA App's Compile now) instead of waiting for your PC to be idle, so games stutter less the first time you play them after a driver update. It rebuilds the shaders your games have already saved, so it has nothing to do right after Clear shader cache. It uses your Shader pre-compile level, takes a few minutes, and the same button stops it.
- Shows a progress bar and which app it's compiling, for example "Compiling pbz.exe (3 of 12)".

### Changes

**Game search**
Search now works much like Steam's:
- Punctuation and spaces are ignored: fear finds F.E.A.R., half life finds Half-Life 2, spiderman finds Marvel's Spider-Man.
- Words in any order: batman lego finds LEGO Batman.
- Initials, or part of them: gta, rdr2, ff7, hl2, and mw3 finds Call of Duty: Modern Warfare III.
- Roman numerals as numbers: gta 3 finds Grand Theft Auto III, final fantasy 7 finds Final Fantasy VII.
- Small typos are fine: resident eviaa still finds Resident Evil. Longer words allow up to two letters off, short words fewer.
- When a game's full name or whole words match, near misses are hidden: sifu shows only Sifu, clone shows only games with Clone in the name.
- Best match first: the game whose name is what you typed, then names starting with it, then whole words, then the rest. resident evil 4 puts Resident Evil 4 at the top.
- Stores, engines, graphics APIs and mod authors only match whole words: st no longer brings up every Steam game while you type Stellar Blade, and un no longer every Unity and Unreal game. Type steam, unreal, dx12 or vulkan to list those games.


**Game Pass games**
- Game Pass games installed to an Xbox games folder (the Xbox app's default) now use that folder instead of the protected WindowsApps one. The folder no longer changes when the game updates, so installed mods stay recognised, and RHI can read the game's files to detect its graphics API and DLSS like any other game.
- Existing installs carry over on their own: nothing is moved or reinstalled.

**GITC Uplift**
- GITC Uplift 2.0 starts every game session with NR off. Turn it on in game with Uplift's NR on/off key (below) or in its tab in the ReShade overlay.
- New GITC Uplift card in Settings › Components with an NR on/off key: the key that turns Uplift's NR on and off in game. RHI writes it into games when it installs Uplift, and Write key to all Uplift games writes it to every game with Uplift.
- GITC Uplift now installs iMMERSE Launchpad, which gives it motion vectors in games without DLSS, and turns it on above the Uplift effect in ReShade. It's on by default in games without DLSS, including existing installs. Games with DLSS use their own motion vectors: turn on the new iMMERSE Launchpad toggle under the Neural Rendering section if those look wrong in a game.
- iMMERSE Launchpad is kept at the top of the game's ReShade effects, above GITC Uplift and HSF, which use its motion in the same frame. HSF switched it on at the bottom of the list. RHI moves it when the game isn't running and changes nothing else.
- Neural Rendering: added a GITC Uplift link to the links at the bottom of the section.

**DLSS5 Feeder 2.0**
- New Feeder installs use the motion vectors built into Feeder 2.0.0, so LumeniteFX is no longer downloaded for it. Games that already use LumeniteFX keep it, and Feeder's own menu can switch them over.
- Installing Feeder now adds it to the game's ReShade preset instead of replacing the preset, so your other effects and their settings stay.
- The Neural Rendering status shows Built-in motion vectors instead of LumeniteFX for those games, and the Feeder description mentions its new in-game menu (Alt+C).

**Top bar and game list sizes**
- Resize the top bar in every layout: drag its bottom edge, or pick a size in Settings › General › Top bar size. It changes size on its own, on top of the interface size.
- Resize the game list in Classic+ and Tabs: drag its right edge, or pick a size in Settings › General › Game list size. Its text, rows and width change together.
- RHI remembers the sizes. Double-click an edge to reset it.

**Shader picker**
- Bigger, and uses the space: packs are cards in two columns, highlighted when selected, with a green tick when downloaded and their full description.
- Show shaders opens a pack's shader list inside its card.
- Each category, and the top of the list, shows how many packs are selected.

**Refresh**
- Refresh now fully rescans the selected game, as Full Refresh does for every game: DLSS that a game update added or removed shows straight away, with no Full Refresh needed.

**Settings**
- New Tabs button beside Find a setting: shows one section at a time as tabs, like the Tabs layout. Search still finds settings in every section and opens the right tab. Click it again for the full list.
- New options in Settings › Display & HDR hide the HDR or Resolution button on game pages. A game's own HDR and resolution choice still applies when you launch it from RHI.

**Achievements**
- New Show hidden button beside the achievement search, in Spotlight and in the RHI overlay. It shows the name and description of hidden achievements you haven't unlocked yet, which may spoil the story. Off by default.

**Spotlight**
- The Covers at bottom / top button is now a cog by the game counts. It has Covers below the game page and a new No background option, which gives the search, filters and covers the page colour instead of their own panel colour.
- The covers are centred whenever they all fit on screen, with any filter. Before, only Favourites and collections were centred.
- Removed the Manage components button from What's installed. Click any component tile to open the components.

**Extras and OptiScaler**
- Installing RTX Encore, 20/30 FG Unlock or ANR FG (through its OptiScaler preset) now first tells you the mod is closed source (its author publishes only the DLL, not the code), with Install, Cancel and Don't show this again. The row's Info button opens its GitHub page.
- RTX Encore's DLL name picker can recommend a different name for a game when it needs one, and lists the recommended name first. Thanks emptyes for the first version of this.
- OptiScaler ⚙: FG Nvngx Override now lists custom frame generation providers found in OptiScaler's custom folder (such as ANR FG) by name.

**Other**
- The ReShade Addon Manager (global and per game) is wider, so addon descriptions are easier to read.

### Bug Fixes

**HDR and resolution when a game closes**
- Fixed HDR and resolution not going back after you refreshed or restarted RHI while a game it started was running. RHI now remembers the games it started (Launch button or an RHI shortcut): they still show as running, and HDR and resolution go back when they close. If a game closed while RHI wasn't open, RHI switches them back the next time it starts.
- Fixed HDR and resolution never going back for games started through a launch exe from RHI's game data, and staying changed when RHI couldn't find a way to start the game.
- Fixed one game turning HDR off or changing the resolution back while another game started from RHI was still running.

**Game Pass games**
- Fixed Game Pass games installed to an Xbox games folder never showing as running when launched from RHI, so HDR and resolution weren't switched back when they closed.
- Fixed Game Pass games with GITC Uplift showing an unknown graphics API after every launch.
- Fixed Game Pass games getting the wrong game folder, a folder-style name (Halo- Campaign Evolved) and not launching when Windows couldn't list installed apps.

**Settings not saved**
- Fixed ReBAR changes (turning ReBAR on or off globally, the ReBAR mode and per-game ReBAR) not being saved since v2.8.9. RHI reported them as done, but the helper that writes them couldn't find a file it needs.
- Fixed a fresh Display Commander install getting no DisplayCommander.ini since v2.8.9.
- Fixed Low Latency Mode sometimes not being saved to the game's NVIDIA profile when RHI had to ask for admin to change it.

**Vulkan ReShade**
- Fixed Vulkan games keeping an old ReShade version (for example 6.7.3 after 6.8.0 came out). Installing ReShade on a Vulkan game now also brings the shared Vulkan ReShade up to the chosen channel, and Vulkan games now show when a ReShade update is available, so Update All updates them.
- Fixed choosing Nightly or Stable on a Vulkan game sometimes not switching the ReShade build.
- Fixed choosing a Legacy version on a Vulkan game doing nothing. It now asks to apply the version to all Vulkan games, like the other channels, and switches it.

**RenoDX**
- Fixed a RenoDX addon saved as a second download (for example renodx-ue-extended (1).addon64) not being recognised, so the game showed Download from Discord. Installing or updating now also removes such copies, so the game no longer loads the mod twice, and dropping one onto RHI installs it under its proper name.
- Fixed Download from Discord staying on a game after uninstalling an unrecognised RenoDX addon, until RHI was restarted.
- Fixed the HDR Gaming Database link (KoKlusz's HDR analysis of the game) missing from every game's RenoDX and Luma Info: the database changed its game list to a table, which RHI couldn't read.

**Neural Rendering**
- Fixed a GITC Uplift update while a game was running leaving its add-on and helper on different versions. From Uplift 2.0 the two must match, so RHI now updates both together or waits for the next check.
- Fixed removing DLSS5 Feeder deleting the game's ReShade preset when the preset was there before Feeder.
- Fixed DLSS5 Feeder's motion vector choice being written to reshade.ini, where Feeder doesn't read it. It's now set in the preset, as Feeder's own installer does.
- Fixed a 32-bit DLSS5 Feeder install possibly pairing the add-on with a host64 helper from another Feeder release after a 64-bit game was set to an older Feeder version. Feeder 2.0.0 refuses a mismatched pair, so RHI now downloads a matching pair if needed.

**OptiScaler**
- Fixed OptiScaler updates deleting custom upscalers and frame generation providers in OptiScaler's custom folder.
- Fixed OptiPatcher never updating: a change in its release notes stopped RHI reading its version, so it always showed as up to date and new game patches never arrived.
- Fixed the OptiScaler ⚙'s FG Nvngx Override being greyed out and not saved when FG Input was DLSSG via Nvngx, where OptiScaler uses it.

**Game info and artwork**
- Fixed Spotlight showing no cover or banner, and no Steam page, PCGamingWiki info or achievements, for games whose store adds the platform to the name, such as Microsoft Store games ending in - Windows, (Windows 10), (Windows PC), (PC), for Windows, or just Windows or PC (Goat Simulator 3 PC). Store names with an edition (Dishonored Definitive Edition, NBA 2K26 Standard Edition) use the main game's page, and remakes PCGamingWiki lists with a year (Resident Evil 3 (2020)) are found too. Demos and playtests without artwork of their own now use the full game's.
- Fixed achievement pictures missing for older Steam games such as Half-Life 2.

**Other**
- Fixed some GOG games (Ghost Song and other Unity games) showing as 32-bit, so ReShade and RenoDX installed the 32-bit files. RHI was reading GOG's uninstaller instead of the game. Affected games correct themselves on the next launch.
- Fixed RTX Encore missing from the Extras summary (the collapsed section header and Spotlight's Extras tile) in games where it is installed.
- Fixed buttons briefly flashing bright when the pointer moved over or off them with Windows animation effects on. Thanks Hyydro for finding the cause.
- Fixed Update History missing updates for GITC Uplift, Universal MFG Unlocker, DLSS Enabler, DLSSNR Cost Scaler, Ultimate ASI Loader, DXVK, RE Framework, UE DOF Fix, ReShade Nightly, DLSS and Streamline files and Nexus mods, and listing DLSS5 Feeder and DX11 Bridge updates as RenoDX DLSS5.
- Fixed Reset install folder going back to a folder you had picked earlier instead of the one RHI detected, after changing and resetting a game's folder more than once. Refresh corrects games this already happened to.
- Fixed a game's install folder showing a folder that doesn't exist while RHI starts, for games with a changed install folder.

### Manifest Updates

- Phantom Blade Zero: mods now go in the game's exe folder (platform\steam), where the ASI Loader and OptiScaler need to be. RHI moves existing installs there on its own.
- PD-Upscaler REFramework (Resident Evil 2, 3, 4, 7 and Village) installs again. Its per-game downloads were removed, so it now uses the universal PD-Upscaler build.
- Ghost Song is always treated as a 64-bit game.
- Dead Space 2 and Dead Space 3 are no longer matched to a RenoDX mod from the wiki.
- RTX Encore recommends winmm.dll in Euro Truck Simulator 2, which RTX Encore 1.0.0-rc.3 needs there. Already installed under another name? Reinstall it and pick winmm.dll.
- DLSS5 Feeder's description now says it has its own motion vectors and an in-game menu (Alt+C).
- New recommended OptiScaler version: Feeder NR, the DLSS5 Feeder author's Neural Rendering fork. From v0.8.93, Feeder's menu changes its settings while the game runs.

## v2.9.2

### New

**GITC Uplift**
- New Neural Rendering method: GITC Uplift by ghostinthecamera. It brings NVIDIA's DLSS Neural Rendering to almost any game on an RTX card, even games that don't support DLSS at all: DirectX 9 to 12, Vulkan and OpenGL, 64-bit and 32-bit.
- Built for performance and ease of use: drop it in, switch it on. Choose a Look, keep characters' faces true to the original with Keep faces, and lower the Resolution to trade a little detail for more speed and less video memory. A status card in ReShade tells you whether it's working and, if not, what to fix.
- It now replaces DLSS5 Feeder as the default method for 64-bit DX11, DX12 and Vulkan games without DLSS. Games that already have a method keep theirs.
- Install it from the Neural Rendering section, then in game open ReShade (Home), go to the GITC Uplift tab and tick Enable. For single-player games only.
- Uplift Version lets you follow the latest release or stay on one. RHI keeps it up to date, and only removes its own files when you uninstall or switch method.
- OpenGL games such as OpenMW are set up for it automatically, so it works with anti-aliasing on.

**Steam and Xbox achievements (Spotlight)**
- Turn them on in Settings › Achievements. The Spotlight page then shows your progress, latest unlock and recent unlocks under the Launch button. Click it for the full list with unlock dates, rarity and search. Hidden achievements stay hidden until you unlock them.
- Steam: read from Steam's files on your PC, so no sign-in or public profile is needed. A game shows its achievements once you've run it on this PC.
- Xbox and Game Pass: read from the Xbox app, with Gamerscore and progress too. If a game shows nothing or misses recent unlocks, open its page in the Xbox app once.

**Game collections**
- Make your own lists of games, like Racing or Souls-likes: right-click a game (X on a controller) and choose Add to collection. A game can be in as many collections as you like.
- Your collections show as buttons above the game list (beside the search box in Spotlight). Click one to show only its games, and click it again to show everything. Right-click one to rename, move or delete it. Deleting a collection never removes any games.
- On a controller, click the right stick to switch between your collections.

**Custom OptiScaler builds**
- Use any OptiScaler build you like. Add one in Settings › Components › Custom OptiScaler builds from a download link (GitHub, Discord or anywhere else), a zip, 7z or rar file, a folder, or just an OptiScaler.dll. You can also drag the file onto RHI.
- Then pick it as the Version in a game's OptiScaler ⚙, or as your Default version. It installs and uninstalls like the built-in versions and keeps your OptiScaler settings.
- RHI never updates custom builds. When a new version comes out, use Replace and RHI offers to update the games that use it.
- Adding a Neural Rendering fork? Tick DLSS NR DLL on it so RHI adds NVIDIA's Neural Rendering file too.
- Only add builds from people you trust.

**More OptiScaler versions**
- Popular OptiScaler forks now sit alongside Stable, Nightly, DLSS NR and F5 DLSSNR: Venom, NR PreSR MFG and OpenNR to start with. RHI downloads them and keeps them up to date like the others, and more can be added without an RHI update.

### Changes

**OptiScaler**
- The OptiScaler ⚙ shows the version you have and the latest one, with Check now to look for an update straight away and Update to install it.
- New Release setting in the OptiScaler ⚙: keep a game on an older release of Stable, DLSS NR, F5 DLSSNR or a fork. Pinned games aren't updated.
- New Remove old Nightly builds option (Settings › Components › OptiScaler, off by default). Every Nightly build RHI downloads takes 200-300 MB, so turn this on to delete old ones automatically. The newest build and any build a game is pinned to are kept.

**Moving games**
- After Change install folder or Reset install folder, RHI offers to move the game's mods, settings and presets to the new folder. When RHI corrects a folder itself, it moves them automatically. Nothing is moved while the game is running.

**Spotlight**
- New Covers at bottom button (right of the search box) moves the game covers, search and filters below the game page. Click Covers at top to undo. The controller follows the layout.
- The Filters button is now a small filter icon to the left of All / Installed / Favourites / Hidden.
- The game banner gets taller on wide windows (ultrawide screens, or a small interface size), so its artwork is no longer cropped to a thin, zoomed-in strip.
- Resize the banner and the game covers with the mouse: drag the banner's bottom edge, or the edge of the cover strip facing the game page, and they change size as you drag. RHI remembers the sizes. Double-click an edge to reset it.
- Hold the left mouse button on the game covers and drag left or right to scroll through them. A click still selects a game.

**Controller**
- Steam Controllers now work with no setup: the new one and the original, by USB or wireless dongle. This is still a work in progress.
- Button hints now sit in the bottom bar instead of floating over the page.

**Interface size**
- Interface size (Settings › General, or Ctrl + mouse wheel) now changes in smaller 5% steps and goes up to 200%.

**Other**
- What's New: the search box is now a small box above the version list, so the notes are taller. The arrow on the left hides the versions and search to widen the notes, and + and − change the text size. RHI remembers both.
- With a GitHub token (Settings › Accounts & Data), RHI now checks for updates every hour while it's open instead of every 4 hours. Without a token it stays at every 4 hours, because GitHub allows far fewer requests without one.
- MFG Ada Unlock is now called MFG Unlock, to match the mod. It brings DLSS frame generation to RTX 20 and 30 Series cards (experimental). Your installs and settings carry over.
- Support the Mod Authors (Help › Donate) can show both Ko-fi and Patreon buttons for an author.

### Bug Fixes

**Performance**
- Fixed RHI showing "Not Responding" for a minute or more, and sometimes restarting itself, while a demanding game was running.

**OptiScaler**
- Fixed F5 DLSSNR, DLSS NR and Nightly installing an old downloaded copy when a newer release was out (for example F5 0.1.29 instead of 0.1.37), even after reinstalling.
- Fixed a fresh F5 DLSSNR install skipping your Streamline, DLSS Enabler and frame generation settings.
- Fixed updating F5 DLSSNR not updating its Neural Rendering file, and updating DLSS NR replacing the NR Runtime you picked.
- Fixed F5 DLSSNR showing the Stable version number on some games, and not being downloaded at startup like the other versions.

**Running games**
- Fixed RHI tracking a game's crash reporter instead of the game itself (Phantom Blade Zero and other Unreal Engine games from Steam or Epic). The game could show as running after it closed, and HDR and resolution could switch back at the wrong time.

**Game detection**
- Fixed some games from the new Epic Games launcher not being found (for example Cyberpunk 2077 and Alan Wake 2).
- Fixed Launch doing nothing for some Epic games (for example Alan Wake 2): RHI now starts them the same way Epic's own desktop shortcuts do.
- Fixed some games being detected as DirectX 12 when they aren't (for example OpenMW, which uses OpenGL), so the wrong ReShade setup was offered.

**Install folders and DLSS**
- Fixed Reset install folder going back to the folder you picked instead of the one RHI found.
- Fixed the game header still showing the old folder after you changed it.
- Fixed DLSS / Streamline finding no files for some Unreal Engine games (for example Phantom Blade Zero), including after their install folder was changed.

**Updates**
- Fixed RE Framework getting stuck on an older version once GitHub's hourly limit was reached (without a GitHub token).
- Fixed Check for updates spinning forever when GitHub's website was slow to respond. RHI now stops waiting for GitHub's pages after 30 seconds and carries on without them, and the check tells you when it's waiting for RHI's game scan to finish.

**Game Overrides**
- Fixed changing the ReShade DLL name renaming Display Commander's file to "--------" (or the other way round). Games this happened to are fixed the next time you open them.

**Display**
- Fixed games using RTX HDR or Auto HDR showing "—" instead of RTX HDR or Auto HDR on the RenoDX row, the Overview card and Spotlight.
- Fixed hard-to-read headings in What's New, the message of the day and mod release notes when Windows is in Light mode.
- Fixed the Luma filter chip being cut off when Filters is open.
- Fixed dropping a ReShade preset onto RHI failing with "Storage Error ... being used by another process" when the preset came from RHI's own presets folder.
- Fixed the version numbers on the Tabs and Spotlight component cards not opening the mod's page when clicked, and not showing the hand cursor.

### Manifest Updates

- Support the Mod Authors: Ko-fi links for Kronir and Vaxis (Ultra+), and Patreon links for Lazorr and SammiLucia.

## v2.9.1

### Bug Fixes

- Fixed installing or updating OptiScaler F5 DLSSNR failing with "OptiScaler F5 staging not available". The F5 release renamed its download, and RHI no longer recognised it.
- Fixed some Unreal Engine games (for example Phantom Blade Zero) showing "No RenoDX mod available" even though the game page said Unreal Engine. This happened when RHI's scan of the game folder didn't recognise the engine, for example if it was scanned while still downloading. Games RHI knows are Unreal Engine 4 or 5 now always get the Unreal Engine mod.

## v2.9.0

### New

**Tabs layout**
- A new layout switch on the top bar (Classic+ | Tabs | Spotlight). Tabs is a redesigned RHI window that shows the game page one tab at a time instead of one long page. Classic+, the layout you know with the new top bar, stays the default, and every setting is available in every layout.
- **Game header:** the game's name in large type with a Favourite star and Hide, tags for the store, engine, graphics API, 32/64-bit and mod author, the install path with Open folder and Config folder, and links to Nexus Mods, PCGamingWiki, ultrawide fixes and Ultra+. A large Launch button has a menu for the executable, launch arguments and a desktop shortcut, and HDR on launch and Resolution switch are labelled toggles.
- **Overview tab:** a card for each component (ReShade, RenoDX or Luma, RE Framework, DOF Fix and the frame limiter) with its version, a short description, the main button and Info, ⚙ and remove. ReLimiter and Display Commander share one card with a switch between them. Below, an At a glance tile for every other section shows its summary; click one to open that tab.
- **Section tabs:**
  - Game Overrides is grouped into four cards: Names and matching, ReShade, DLL names, and Updates and launch.
  - DLSS / Streamline has a column each for Super Resolution, Ray Reconstruction, Frame Generation and Neural Rendering, with Streamline underneath. Driver Settings keeps Classic+'s groups (VSync and latency, ReBAR, Smooth Motion, and Power, G-Sync and FPS).
  - Neural Rendering has a card for each method, with the setup underneath.
  - Extras is grouped into Loaders and upscalers, MFG unlocks and API upgrades, with a description for each component. When something can't be installed, the row says why (for example, DLSS Enabler is already provided by OptiScaler).
  - Management is a row of large buttons: Change install folder, Reset Overrides, Copy Report, Reset install folder and Remove from RHI.
- **Sidebar:** All, Installed, Favourites and Hidden as one switch, with the engine and mod filters (and your saved search filters) behind a Filters button.
- The tabs are always in the same order (Overview, Game Overrides, Extras, DLSS / Streamline, Driver Settings, Neural Rendering, Management), and RHI remembers which tab you were on.
- A component's ⚙ settings open right under it on the page instead of in a pop-up. Click ⚙ again, or ✕, to close them.

**Spotlight layout**
- A third layout on the top bar switch, built around the game you've picked.
- **Hero banner:** the game's Steam artwork across the top (for any store, when the game is also on Steam), with the same name, tags, path, links, Launch button and HDR / Resolution toggles as Tabs.
- **Cover shelf:** your games as a row of cover tiles instead of the sidebar list, with the search box, the All / Installed / Favourites / Hidden switch and Filters above it. Scroll it with the mouse wheel; right-click a cover for the usual game menu. A game with an update shows a purple Update label and outline on its cover.
- **What's installed:** a tile for ReShade, RenoDX or Luma, RE Framework, DOF Fix and the frame limiter showing what's installed, plus Manage components, which opens the component cards.
- **Tune this game:** a tile for every section with its summary. Click one and that section slides in from the right, laid out as in Tabs; click outside it or ✕ to close.
- A component's ⚙ settings open in the side panel, with a back button to the section you came from.
- Artwork is downloaded from Steam only while Spotlight is in use, and saved so it's downloaded once.
- **Your own artwork:** right-click a cover or the banner and choose Artwork › Set custom cover or Set custom banner to use any image. Use Steam cover / Use Steam banner puts Steam's back. Handy for games that aren't on Steam.

**Controller support (Spotlight)**
- Use an Xbox or PlayStation controller in the Spotlight layout. D-pad or left stick moves around, A selects, B goes back (closes a menu, the side panel or Settings), Y launches the game, X opens the game menu, LB / RB switch to the previous / next game, LT / RT skip 10 games back / on (hold them to keep going), View opens and closes Filters, Menu opens and closes Settings and the right stick scrolls. Click the left stick to switch between All, Installed and Favourites, and the right stick to go straight back to the game's cover from anywhere.
- Up and Down move a row at a time (top bar, filters, covers, the game's buttons, each line of tiles) and Left and Right stay in the row; Up and Down go to whatever is straight above or below. From the cover shelf, Down goes to Launch; left and right on the shelf pick the next game, and the row scrolls to keep the selected cover in the middle (it moves towards the edge only near the start or end of the list). Up goes to the All / Installed / Favourites / Hidden switch and search box, then to Available Mods, Shaders & Addons and the rest of the top bar; Down comes back to the selected game. A tile opens its section in the side panel with the first setting selected; LB / RB move to the previous / next section, and B returns to the tile. On Settings, LB / RB jump between sections, and opening Settings with the controller starts on the section list on the left.
- Dropdowns open on the current choice; A picks, B closes without changing the setting. Menus and submenus open and close with the D-pad, A and B, and B closes dialogs. In What's New, the D-pad moves through the versions (each one shows as you reach it) and the right stick scrolls the notes.
- Y shows a "Launching …" message and ignores a second press for the same game for a few seconds. When you come back to RHI afterwards, the game's cover is selected again.
- When a game you started from RHI closes, RHI comes back to the front on its own, so the controller works straight away without clicking the window. It stays in the tray if you'd put it there.
- The focused button or tile gets a blue outline, like the selected cover. A bar of button hints shows only what each button does where you are; it appears once you use the controller and hides when you move or click the mouse. While you use the controller, a mouse pointer resting on the window no longer highlights buttons or pops up tooltips as things move under it; move the mouse to use it again.
- The controller only works while RHI is the active window, so it never does anything in RHI while you're playing. Buttons held when you switch back to RHI are ignored until you let go.
- PlayStation controllers work too, with nothing extra to install: DualShock 4, DualSense and DualSense Edge, over USB or Bluetooth. The button hints then show PlayStation buttons (✕ ○ □ △, L1 / R1, Options). If DS4Windows or Steam also shows the controller as an Xbox pad, RHI uses that one, so presses never count twice.
- Turn it off in Settings › General › Windows and Admin Mode › Controller support.

**Remove a game from RHI**
- Management has a new Remove from RHI button. Unlike Hide, the game is gone from every list, including Hidden, and doesn't come back when RHI scans your games. You can uninstall its components at the same time.
- Changed your mind? Settings › Tools & Maintenance › Troubleshooting › Removed games lists every game you've removed, with Restore to put it back. A game you added yourself is deleted instead; add it again to get it back.
- In Management, Reset install folder is now its own button next to Remove from RHI.

**Custom game folders**
- Settings › Tools & Maintenance › Custom game folders: add folders where you keep DRM-free or other non-store games. Each folder inside one is treated as a game (or add a single game's folder).
- RHI checks them when it starts, on Refresh and when you click Scan now. Games it finds are never added on their own: a "new games found in your custom folders" link appears in the status bar, and Review lets you pick which to add.
- For each game you can fix the name and choose the exe. RHI picks the most likely one (skipping installers, redistributables and crash reporters, and ranking launchers lower) and says "Check the exe" when two look alike. The chosen exe is used to launch the game and decides where components are installed.
- Ignore selected stops a game being offered again, and so does removing a game you added this way. Forget ignored games in the same card undoes that.

### Changes

**Top bar**
- A new top bar, the same in all three layouts (the usual RHI window is now called Classic+): Available Mods and Shaders & Addons, when RHI last checked for updates, refresh, Update All with how many games have updates (or All up to date), the layout switch, a Help menu (Quick Start, Guide, Discord, wiki and GitHub links, patch notes, message of the day, update log, About and Donate) and Settings.
- The Settings button stays lit while Settings is open; click it again, or the RHI logo, to go back to your games.
- The game list in Classic+ is the same as in Tabs: dark navy colours, All / Installed / Favourites / Hidden under the search box, and a Filters button next to the counts for the engine and mod filters and your saved search filters.
- Tooltips everywhere use the same dark navy look.
- Patch notes, Message from RHI, Support the Mod Authors and Multi Frame Generation are restyled to match; mod authors are shown as cards, two across.
- Every other pop-up (Update Inclusion, ReShade presets, confirmations and the rest) uses the same dark navy look.
- Patch notes list every version down the left; click one to read its notes. A search box finds a word across every version and shows each matching line.

**Component settings (⚙)**
- Restyled to match the new layouts: settings are grouped into cards, in the same dark navy colours.

**DLSS / Streamline**
- Removed the Deploy DLL button and the ✕ next to it under Neural Rendering. The Neural Rendering section installs the DLL when you pick a method; the version dropdown still changes the DLL a game already has, and its Default choice puts the game's own DLL back.

**Driver Settings**
- The Driver Settings summary (the collapsed header, and the Driver Settings tile in Tabs and Spotlight) now shows G-Sync Off when G-Sync is disabled for the game. It updates as soon as you change it.

**OptiScaler**
- New Default version setting (Settings → Components → OptiScaler): Stable, Nightly, DLSS NR or F5 DLSSNR. It's used when OptiScaler is installed in a game you haven't picked a version for in its ⚙. Games that already have OptiScaler keep the version they have.
- New DXGI Spoofing setting in OptiScaler's ⚙ on every version: Auto, True or False. True makes the game see an NVIDIA GPU so it offers DLSS options. Auto turns it on for AMD and Intel and off for NVIDIA. Set it to False if a game crashes or misbehaves with spoofing on. Presets save it too.

**Interface size**
- New Interface size setting (Settings → General → Windows and Admin Mode), from 50% to 150%. It makes RHI's window smaller or larger without changing Windows' scaling, for TVs and high-DPI screens set to 200% or more. Pop-ups, dropdown lists and tooltips keep the Windows size.
- Hold Ctrl and turn the mouse wheel anywhere in RHI to change the interface size, like zooming in a browser. The new size shows in the status bar and is remembered.

**Adding games**
- A game you add yourself (Add Game, or dropping its exe on RHI) now opens straight away, so you don't have to find it in the list. If your search or filter would hide it, they're cleared.

**Message of the day**
- Links in the message can now be clicked.

**GitHub**
- The Sign in with GitHub option has been removed. A token (Settings → Accounts & Data → GitHub token) is the way to raise the GitHub limit. If you're already signed in, it keeps working until you sign out.

**RTX Encore**
- Intel's XeSS files are now installed the way RTX Encore Hub installs them. If the game already has its own copies (Unreal games often keep them under Engine\Plugins), RHI replaces them where they are with the version RTX Encore needs, and puts the game's copies back when you remove RTX Encore. Files the game doesn't have, and Intel's licence, go in RTX Encore's own folder. Games that already have RTX Encore are updated on the next launch.
- The ⚙ tooltips have been brought up to date with RTX Encore 1.6.0, and XeSS on Tensor Cores is greyed out unless Upscaler is XeSS.

**ASI Loader**
- When ASI Loader is installed in a game, the DLL name lists for 20/30 FG Unlock, Universal MFG Unlocker, RTX Encore and DLSS Enabler offer a Hooked version of ASI Loader's name (for example versionHooked.dll when ASI Loader is version.dll). ASI Loader loads that file as the real DLL, so the extra runs alongside it. If ASI Loader is later removed, RHI renames the extra back to the normal name so it keeps working.

### Bug Fixes

**Launching games**
- Fixed Epic games failing to start from RHI unless the Epic Games Launcher was already running. Games launched right after RHI opens now go through Epic like they should. When RHI has to start the game's exe directly (launch arguments set, or a chosen launch exe), it starts the Epic Games Launcher in the background first and waits for it.
- Fixed Steam and Game Pass games launched in the first moments after RHI opens (or from the tray, jump list or a desktop shortcut) skipping Steam or failing to start. RHI now remembers each game's store launch details between sessions.

**Installer**
- Fixed the installer downloading and installing the Windows App Runtime 2.5.1 on every update for some people, even when it was already installed. The installer no longer installs it. If RHI can't start because the runtime is missing, it now says so and offers to open the download.
- Fixed every RHI update leaving about 160 MB of old files in your Temp folder (`%TEMP%\.net\RHI`). RHI now removes the old copies a short while after it starts.

**ASI Loader**
- Fixed the DLL name lists for 20/30 FG Unlock, Universal MFG Unlocker and DLSS Enabler letting you pick the name ASI Loader or another extra was already using, which replaced it. Those names are now greyed out with what's using them.
- Fixed installing ASI Loader over the name an extra was using: the extra was renamed so ASI Loader loads it, but RHI kept looking for it under the old name, so removing the extra later could delete ASI Loader. RHI now follows the rename and says which extra was moved.
- Fixed reinstalling ASI Loader under the same name renaming its own old copy to a Hooked file, so it was loaded twice.
- Fixed installing ASI Loader replacing a Hooked file that was already there (for example versionHooked.dll). RHI now stops and says so instead.

**Antivirus**
- Fixed RHI downloading DXVK and Universal MFG Unlocker even when no game uses them (and again on every launch when an antivirus deleted them). Antivirus programs often flag these as false positives, so many people saw warnings for files they never installed. They now download only when a game uses them, or when you install them.
- When an antivirus deletes one of these files straight after RHI downloads it, RHI now says so and explains how to add an exclusion, instead of downloading it again on every launch.
- Fixed DXVK installs failing with "try clearing the DXVK cache" when an antivirus had removed only its 32-bit files. RHI now checks every DXVK file and downloads it again when one is missing.

**Display**
- Fixed Output colour settings saying RHI needs to run as administrator when the monitor doesn't support the chosen colour depth (for example 12 bpc on a 10-bit monitor). It now says the monitor doesn't support it, and only mentions admin when that's the actual problem.

**RTX Encore**
- Fixed the XeSS upscaler not working: RHI didn't install Intel's libxess.dll, which it needs.
- Fixed games breaking when RTX Encore was installed as binkw64.dll or bink2w64.dll. The game's own Bink file is now kept beside it as binkw64Hooked.dll (or bink2w64Hooked.dll), as RTX Encore requires.
- Fixed the rtx-encore.asi option installing the wrong file. It now uses the separate ASI build in RTX Encore's release.
- Fixed Neural Rendering not finding its DLL when RTX Encore was installed as rtx-encore.asi. The DLL now goes in the plugins folder beside it; existing installs are moved on the next launch.
- Fixed the FAQ still calling RTX Encore a beta.

**Admin Mode**
- Fixed the hand cursor over links and badges switching back to the normal pointer after a moment when Drop Helper is on.
- Fixed desktop shortcuts and jump list entries only opening RHI, without starting the game (or switching HDR on), when RHI wasn't already running.

**Game page**
- Fixed some Steam games showing their install path with a lowercase drive letter (c:\steam\...).

**Game Pass and moved games**
- Fixed installing or updating a component opening a folder browser when the game had been updated or moved since RHI last scanned it. Game Pass games get a new folder with every update. RHI now explains what happened and offers to refresh the game list to find the new folder, with the folder browser still available as an option.

### Manifest Updates
- Support the Mod Authors now includes Kronir and Vaxis from the Ultra+ team, and Patreon links for Lazorr and SammiLucia.
- Baldur's Gate 3: ReShade now installs as the Vulkan layer, since the game's default exe (bg3.exe) uses Vulkan. Before, it was installed as dxgi.dll, which bg3.exe never loads. ReShade's Info explains how to switch to DX11 for bg3_dx11.exe, and to reinstall ReShade if an older install is still there.
- New addon in Shaders & Addons: BFI Presenter by artzox, black frame insertion without the usual brightness loss for clearer motion on 120 Hz+ OLEDs and other fixed-refresh displays (DX9, DX11, DX12 and OpenGL games). Its description lists what it needs (G-Sync off, no frame limiter) and links to the setup guide.
- Support the Mod Authors now includes the ultrawide fix authors RHI links to (Lyall, p1xel8ted and RoseTheFlower) and the Ultra+ team (Lazorr, SammiLucia and mmike0913). Authors who use Patreon get a Patreon button.
- Mafia: The Old Country: DLSS and Streamline are now found in the game's plugins folder, so the DLSS / Streamline section is no longer empty.
- DLSS Neural Rendering presets A and B are now in the NR preset list.
- Lords of the Fallen: engine (Unreal Engine 5.1.1), graphics API (DX12) and 64-bit are now set, so the right mods and options are offered.
- Wuthering Waves: Unreal Engine version set to 4.26.2.
- Silly Polly Beast is now detected as 64-bit.
- Control Ultimate Edition: the Nexus Mods link now opens the game's Nexus page.
- Warframe is no longer shown in the game list.

## v2.8.9

### New

**OptiScaler presets**
- OptiScaler's ⚙ now opens with a Presets panel, on every OptiScaler version including Stable. Pick a recommended preset in one click:
  - **Real DLSS FG**: NVIDIA's own DLSS frame generation, with Reflex forced on.
  - **DLSS Enabler FG**: DLSS frame generation through DLSS Enabler, for cards without it.
  - **UMFG XeFG**: XeSS frame generation with Universal MFG Unlocker (installed for you if the game doesn't have it yet).
- Each preset turns frame generation on and installs the latest Streamline and DLSS Enabler. The preset that matches the game's current settings is ticked, and hovering one explains what it does.
- New recommended presets can arrive without an app update.
- Your own four preset slots are now one dropdown with Apply, Save current (Overwrite for a slot that's in use) and a ... button to rename or clear a slot.
- "Deploy OptiScaler.ini" is now "Replace with a fresh copy..." at the bottom of the ⚙, and asks before replacing the file.

**Stop the NVIDIA App resetting your DLSS settings**
- The NVIDIA App resets the DLSS presets and versions you set with RHI on any game NVIDIA hasn't approved for overrides. Settings › Driver Settings › Profiles has a new **Remove NVIDIA App override limits...** button that turns this off.
- It asks first and keeps a backup of the NVIDIA App's files. It restarts two NVIDIA services, so Windows asks for admin permission and the screen may go black for a second or two.
- Driver and NVIDIA App updates can bring the limit back, so run it again after updating. Based on JPersson77's nVAppAppApp script.

**Per-game FPS limit**
- Driver Settings on each game's page has a new FPS Limit option, so you can cap one game without capping them all. Global follows the limit in Settings, Off turns the driver limit off for that game, and Custom... takes any value from 20 to 1000.
- Restore Defaults has moved to the bottom row of Driver Settings to make room.

**Find a setting**
- Settings has a search box. Type part of a setting's name or description to see every match, then click one to jump straight to it. It's briefly outlined in blue so you can spot it.

**Status bar**
- The bottom-left of the window shows what RHI is doing in the background, such as checking for new games, checking for updates or updating DLSS. When it's idle, it shows when RHI last checked for updates and when the next check is due.

**Load ReShade as ASI**
- ReShade's ⚙ has a new Load ReShade as ASI option, for use with an ASI loader. It renames ReShade to `ReShade64.asi` (`ReShade32.asi` for 32-bit games), and installs and updates keep that name. Turn it off to go back to the normal DLL name.
- RHI doesn't install an ASI loader for you: use ASI Loader in Extras or your own. Not available for Vulkan games.

### Changes

**Settings page**
- Settings is now organised into 8 sections: General, Accounts & Data, ReShade & RenoDX, Display & HDR, DLSS / Streamline, Driver Settings, Components, and Tools & Maintenance. Related settings sit together (for example every update setting is in General › Updates). Nothing was removed.
- A list of the sections stays on the left as you scroll. Click one to jump to it. Settings reopens where you left it.
- Every setting has the same layout: its name on the left, its option on the right, short help underneath where it's needed, and the full explanation when you hover it.
- General › Updates shows when RHI last checked for updates and counts down to the next check. Pressing "Check for updates" restarts the countdown.
- Clearer names:
  - Update Inclusion is now Components to check › Choose.
  - Cache All Shaders is now Download all shaders.
  - HDR Auto-Toggle is now Windows HDR, and Resolution Auto-Toggle is now Change resolution.
  - Mass Preset Install is now ReShade preset.
  - "Subfolders" is now "Folder per game".
  - The folder buttons are RHI data, Downloads, Custom and Logs.
  - The "DC.ini" button is now "DisplayCommander.ini".
  - The GitHub sign-in button is now "Sign in with GitHub instead", because a token is the recommended option.
- The "Apply to All Games" buttons now say what they write, such as "Write peak brightness to all games" and "Write to all ReLimiter games".
- Buttons that delete or reset things are now red, and their confirmation windows default to Cancel. Changing Shaders, Create missing profiles and applying a DLDSR state now ask first too.
- Digital vibrance has moved to Display & HDR › Output colour, next to the other screen colour settings.
- The DLSS On-Screen Indicator and Drop Helper are marked as needing Admin Mode, like ReBAR.

**Component settings (⚙)**
- Every component's ⚙ window now looks the same: setting names on the left with the option beside them, a short explanation under each setting, and a scroll bar when there's a lot to show. OptiScaler and RenoDX's compatibility settings keep their compact two-per-row layout; hover a setting for its explanation.
- Messages such as "Deployed ReShade.ini" or an error now appear inside the ⚙ window, instead of on the game page behind it.
- Settings save as soon as you change them, including dgVoodoo2, RTX Encore and ShortFuse DLSS Tool, which used to need an Apply or Save button. RTX HDR and Auto HDR keep their Apply button because they use sliders.
- New buttons to open relimiter.ini, DisplayCommander.ini and OptiScaler.ini.
- Components with nothing to set (DOF Fix, ASI Loader, DLSS Enabler, and Luma on non-Unreal games) now say so, instead of showing an empty window.

**Display Commander**
- Its ⚙ now has Display Commander's main settings, so you can set them before you play: FPS Limit (VRR presets or your own value), FPS Limiter Mode, Inject Reflex, Window Mode, the four Reflex options and Win+Up grace time. They use the same names as Display Commander's in-game menu.

**RTX Encore**
- RTX Encore is no longer labelled Beta.
- Its ⚙ now has RTX Encore's settings, so you can set them before you play: frame generation, the XeFG engine, generated frame quality, HUD and UI, upscaling, Smooth Motion, Neural Rendering and compatibility. Changes go straight into the game's `rtx-encore.jsonc` and keep the file's comments. The overlay, shortcuts and diagnostics stay in RTX Encore's in-game menu (Insert). There's also an Open rtx-encore.jsonc button.
- Installing RTX Encore now also installs the Intel XeSS files its XeFG engine needs, in RTX Encore's own folder, so the game's own files are never touched. Games that already have RTX Encore get them on the next launch.
- The Neural Rendering DLL RHI installs for RTX Encore is now 310.9.16. Games with RHI's older 310.8.0 copy are moved over on the next launch.

**20/30 FG Unlock**
- Its ⚙ now has the mod's main settings. Each one is a dropdown, so you can't enter a value that would switch frame generation off:
  - Frame Generation on/off
  - Engine: DLSS or Intel XeSS
  - Max Frames: 2X up to 6X
  - Preset, including C, FG Lite (much cheaper to run)
  - Speed Tier
  - Super Resolution: DLSS preset M or L, using the mod's faster kernels on RTX 20 and 30 cards
- Your settings are kept when the mod updates, and there are buttons to open the mod's ini and its log.
- The GPU generation setting is gone: the mod now detects RTX 20 and 30 cards by itself.

**MFG Ada Unlock**
- Its ⚙ has a Frame generation method setting: NVIDIA DLSS-G, Intel XeMFG (CUDA) or XeMFG via DLSS-G (XMX). It's the same setting as in the mod's ReShade panel. With XeMFG (CUDA) you can also turn on DLSS-SR input (experimental), for games that have DLSS Super Resolution but no DLSS frame generation. There's also an Open MFGAdaUnlock.ini button.
- Installing it now also installs the Intel XeSS files its XeMFG modes need, so you no longer have to click "Install / update files" in the mod's panel. If the game ships its own older copies (for example Of Ash and Steel), RHI backs them up and puts them back when you remove the mod. Games that already have the mod get the files on the next launch, and the ⚙ shows whether the right files are there.
- The ⚙ warns when a game can't use it: as of the mod's version 1.8.0 it works in DirectX 12 games, experimentally in Vulkan games, and not in DirectX 11 or older.

**Universal MFG Unlocker (formerly RTX 40 MFG)**
- Renamed to match the mod. It now also supports RTX 30 cards (RTX 20 is experimental) and XeSS frame generation on any GPU. Its links point to the mod's new GitHub page. Existing installs keep working, with nothing to reinstall.
- RHI now installs the two Intel files the mod's "XeMFG standalone" mode needs, which the mod used to report as missing. Games that already have the mod get them on the next launch. If you put your own copies there, RHI leaves them alone.
- With OptiScaler nightly, F5 or DLSS NR in the same game, the mod is now installed as an OptiScaler plugin, as its author recommends. Games that already have both are moved over on the next launch, and removing OptiScaler moves the mod back. Choose DLSS multi frame generation or XeMFG with FG Output in OptiScaler's ⚙. Stable OptiScaler isn't supported by the mod, so nothing changes there.
- Installing it in a game that has ReShade now warns that XeMFG standalone doesn't start while ReShade is loaded, and points to OptiScaler as the way to use XeMFG with ReShade. DLSS multi frame generation isn't affected. Tick "Don't show this again" to stop the warning.
- The ⚙ explains XeMFG and shows whether its files are installed. It also warns when ReShade is installed as dxgi.dll, which can stop some frames at 5x and 6x from reaching the screen.

**Updates**
- Automatic update checks now run at least every 4 hours, even if you restart RHI. Before, a restart could push the next check out to nearly 8 hours.
- Refresh now always fetches the latest Ultra+ and ultrawide fix lists, and RHI checks them every 4 hours instead of once a day, so new mods show up much sooner.

**Game list and game page**
- Clicking the store badge at the top of a game's page (Steam, Epic, GOG and so on) opens the game's Steam Community page. This works for games from any store, as long as the game is also on Steam.
- Greyed-out game names in the list now mean ReShade isn't installed for that game. Before, a game was only greyed out when nothing at all was installed.
- The mod author badge now says which mod it's for, for example "RenoDX: Marat".
- Hovering the HDR and RES buttons now tells you whether they're on for that game, and whether that's set for the game itself or comes from Settings.
- The Favourite button is quieter once a game is favourited: it reads "Favourited" in amber, without the bright outline.
- The Driver Settings heading now matches the other sections, and the driver version is the first item in its summary when the section is collapsed.
- Game Overrides tidy-up:
  - Each reset button says what it resets: Reset name, Reset DLL names and Reset launch options. Reset launch options now clears the launch arguments as well as the executable.
  - The wiki dropdown reads "Use wiki" / "Ignore wiki" instead of "Included" / "Excluded".
  - The Update inclusion button says "Choose components...", and "Game name (editable)" is now just "Game name".
- Deleting a shader profile and clearing the update history now ask you to confirm first.
- The Info window for generic Unreal Engine games no longer shows the outdated "Common Unreal Engine mod warnings" block. Game-specific notes are still shown.

**Quick Start**
- The Quick Start guide has been rewritten to match the current app. It now covers Neural Rendering, the Extras section, OptiScaler's versions, RTX HDR and Auto HDR, the HDR and RES buttons, and adding a GitHub token.

**Tooltips**
- Many more things now explain themselves when you hover them, including the game list filters, store icons and update dots, the Components version numbers, section headings and drag handles, the graphics API and 32/64-bit badges, and the shader, addon, Available Mods and DLSS windows.
- Greyed-out settings now say why they're unavailable. For example: Low Latency while Smooth Motion is on, ReBAR Mode until ReBAR is enabled, and OptiScaler on 32-bit games.
- The summaries on collapsed sections explain their abbreviations, such as SR, RR and FG in DLSS / Streamline.
- The FPS Limit tooltip in Settings explains that choosing a cap turns off the per-game FPS limit in ReLimiter and Display Commander games.

### Bug Fixes

**20/30 FG Unlock**
- Fixed 20/30 FG Unlock not working since the mod's 0.4.0 release. The mod now comes as a package, but RHI was only copying part of it, so frame generation never started. RHI now installs the whole package, and games that already have it are repaired automatically.
- Fixed choosing a DLL name other than version.dll installing the wrong file. Each name now uses the mod's matching build, listed in the mod's recommended order. winhttp.dll is no longer offered, and games using it are moved to version.dll.

**OptiScaler**
- Fixed OptiPatcher never loading with the nightly, F5 and DLSS NR builds of OptiScaler. RHI put it in a folder only the stable build reads. It's now in the right place, and games that already have it are fixed on the next launch.
- Fixed OptiScaler updates deleting its plugins folder, including OptiPatcher and the DXVK files RHI keeps there so DXVK and OptiScaler can work together.
- Fixed automatic OptiScaler updates still showing the old version afterwards (for example 0.1.34 after updating to 0.1.35.1). The new files were installed. On games that still show the old number, reinstall OptiScaler once.
- Fixed replacing a game's OptiScaler.ini (and the mass OptiScaler.ini deploy) always using the NVIDIA template. It now uses the same one as a fresh install: the one for your GPU, your DLSS Inputs setting and the game's OptiScaler version.
- Fixed applying an OptiScaler preset saved on F5 DLSSNR not switching the game to F5.
- Fixed changing OptiScaler's Upscaler API also changing the game's upscaler choice.
- Fixed resetting the OptiScaler DLL name on a Vulkan game renaming it to dxgi.dll, which doesn't load there. It now goes back to winmm.dll.

**Unreal Engine games**
- Fixed the Config button missing, and UE-Extended's Engine.ini settings not being written, for games where PCGamingWiki lists more than one config location (such as Phantom Blade Zero and A Way Out).

**RenoDX**
- Fixed RenoDX mods hosted on a modder's own site (such as UE-Extended) failing to install when that site can't be reached from your network. RHI now falls back to the same file on the modder's GitHub.

**Installer**
- Fixed the installer downloading and reinstalling the Windows App Runtime on some PCs that already have it, which made every update slow.

**Launch**
- Fixed the Launch button starting the wrong game after you right-clicked another game in the list. It now always starts the game shown on the right.

**Shader packs**
- Fixed shader packs never updating when "Download all shaders" is off and none of your ReShade games use them. Packs you've downloaded are now checked for updates on every launch; packs you haven't used are still only downloaded when needed.
- Fixed shaders that a pack has removed or renamed staying behind after the pack updates (such as the old RenoFXHAnS.fx after the RenoFX overhaul).

**Hidden games**
- Fixed hidden games still being changed in the background. Update All already skipped them, and now automatic DLSS / Streamline and component updates and the "apply to all" settings buttons skip them too. To update a hidden game, show it again or use its own buttons.

**Settings**
- Fixed the ReShade overlay key, screenshot key and ReLimiter OSD key being lost if you left Settings without pressing Apply. They now save as soon as you press the key.
- Fixed a typed screenshot folder, addon watch folder or peak brightness being lost unless you pressed Enter. They now also save when you click away. If a typed addon watch folder doesn't exist, RHI tells you and doesn't save it.
- Fixed opening Settings for the first time redeploying shaders to every game.
- Fixed out-of-date text in Settings, such as the Nexus Mods description.

**DLSS / Streamline auto-update**
- Fixed a game that had just been auto-updated being skipped by the next auto-update until RHI rescanned it.
- Fixed the auto-update log only counting Super Resolution updates. It now also counts games where only Ray Reconstruction or Frame Generation was updated.

**ReLimiter**
- Fixed the ReLimiter ⚙ Target FPS and DLSS Hooks settings staying greyed out (or not applying) in games that keep ReShade addons in a separate folder.
- Fixed an invalid ReLimiter custom FPS being ignored without a message.

**Luma**
- Fixed some Luma mods being listed twice in Available Mods, such as "Metro Redux" and "Metro Redux (2033 and Last Light)".

**Other components**
- Fixed a ⚙ setting that failed to save still showing the new value. It now goes back to the saved value and shows why.
- Fixed "Deploy dxvk.conf" reporting success when the copy failed.
- Fixed Addon Manager switching an addon back off with no message when its download failed. It now says the download failed.
- Fixed RTX Encore staying set to deploy the Neural Rendering DLL after the DLL failed to download.
- Fixed the RE Framework "Delete _storage_ folder" button getting stuck on "Deleting...".
- Fixed applying a ReShade hotkey saying "Applied!" when the game had no reshade.ini to change.

**Game page**
- Fixed the Update inclusion line in Game Overrides showing a component as "On" when that component is switched off in Settings. Its heading is now "Update inclusion" instead of "Global update inclusion", because it only affects that game.
- Fixed the ReShade version looking like a link but doing nothing when clicked, when an update was available or on Vulkan games. It now opens reshade.me.
- Fixed two RenoDX compatibility settings both being called "Proxy Revert State". The second one is now "Advanced Settings".
- Fixed out-of-date tooltips on Update All, the Neural Rendering "Deploy DLL" button and Universal MFG Unlocker.
- Fixed small layout issues: the Hide button's tooltip, missing hand cursors and off-centre dividers in Extras, the Components section being slightly out of line, and a section's ≡ handle staying highlighted after dragging.

### Manifest Updates
- Added dgVoodoo2 v2.87.6, now the default version for new installs.
- Added the Zenteon+ Shaders pack by Zenteon (free on Patreon): screen-space reflections, ZenRT path tracing, TurboGI, two bloom shaders, ZXpose and more. It includes everything in ZenteonFX, so choose one or the other.
- Added BadassBaboon's updated fork of REST (ReshadeEffectShaderToggler) to the Addon Manager. It adds auto scene colour for DLSS and dynamic resolution games, Vulkan shader hunting, technique routing, HUD suppression and controller shortcuts, and needs ReShade 6.8 or newer. Choose it or the original REST, not both.
- Fixed the Unreal Engine version not showing for FINAL FANTASY RESONANCE (5.6) and Kaku Ancient Seal (4.27).
- Installing RenoDX on Cyberpunk 2077 now warns that the GitHub version is out of date for game version 2.5, and points to the pinned messages in the Cyberpunk channel on the RenoDX Discord.

## v2.8.8

### Changes

**Available Mods**
- "Available HDR Mods" is now "Available Mods" and also lists Ultra+ mods, in a new Ultra+ column.
- Source engine games supported by RenoDX's Source addon are now listed. Installing the Source addon from RHI will come in a future update.
- The Download column is gone: click any tick to open that mod's page.
- The top of the window shows how many RenoDX, Luma and Ultra+ mods are available.
- Type RenoDX, Luma or Ultra+ in the search box to show only games with that mod. Add a game name after it to narrow it down, e.g. "luma dead".

**Other changes**
- Epic games are now detected if you use the new Epic Games Launcher (preview). Before, they disappeared from RHI after switching to it.
- Faster startup. Games on engines RHI has no special handling for (such as Frostbite, RAGE or Northlight) are no longer fully scanned on every launch. RHI uses the engine listed on PCGamingWiki, and otherwise only scans a game again when its folder changes (for example after a game update) or when you use Full Refresh.
- Update checks use far less data. RHI used to download every installed RenoDX addon in full on each check just to see whether it had changed (several hundred MB with the generic Unity or UE-Extended addons installed). Now only addons that have actually changed are downloaded.

### Bug Fixes

**NVIDIA profile**
- Fixed DLSS presets and other driver settings going to the wrong NVIDIA profile for some games (for example Metro 2033 Redux going to the Metro: Last Light Redux profile). Profile fixes now take effect straight away, with no Full Refresh needed.

**Shaders**
- Fixed RHI deleting and re-copying every ReShade game's shaders on each launch and Refresh, even when nothing had changed. Only new or changed shaders are copied now, so running games keep their shaders.

**Downloads and GitHub requests**
- Fixed the ReShade nightly build being downloaded again on every launch even when it hadn't changed.
- Fixed RHI using far more GitHub requests than needed, which made it easy to hit GitHub's hourly limit (when that happens, downloads and update checks stop working for a while). RHI now remembers what it has already checked, even after a restart, and the addon update check no longer runs twice at startup.
- Fixed a slow GitHub request being able to hold up the startup update checks for minutes. Requests now give up after 30 seconds.
- Fixed hitting GitHub's request limit also stopping RHI's game database from updating.

**DLSS / Streamline**
- Fixed swapping to an older DLSS or Streamline version still showing the newer version number. RHI now always shows the version that's actually in the game folder.
- Fixed the version dropdown sometimes showing the wrong version when two versions start the same way (for example 310.9.1 shown as 310.9.16).
- Fixed a crash report appearing when a DLSS or Streamline version couldn't be changed (for example on a Game Pass game after it updated, while the game is running, or when Windows blocks access to the folder). RHI now explains what went wrong and sets the dropdown back to the installed version.
- Fixed a failed DLSS swap sometimes leaving the game without its DLSS file. The original file is now put back.
- Fixed Batch Deploy stopping when one game failed. It now carries on and lists any failed games, with the reason, in the summary.

**OptiScaler F5 DLSSNR**
- Fixed F5 updates failing on the first attempt with a "Could not find a part of the path" error.
- Fixed F5 games showing the old version number after updating, which also stopped the update badge appearing for later releases.
- Fixed updating an F5 or DLSS NR install forgetting which OptiScaler variant the game uses.

**RTX 40 MFG Unlock**
- Fixed RTX 40 MFG updates showing the new version in RHI while games kept the old file. Since v1.5 the mod's file is called `MFGUnlocker.dll`, which RHI wasn't picking up. Every game with RTX 40 MFG installed is now updated automatically, with no reinstall needed.
- Games that miss an update (for example because the game was running) are now updated the next time RHI starts.

**MFG Ada Unlock and other addons**
- Fixed addon updates (such as MFG Ada Unlock) not reaching a game that was running when the update downloaded. Outdated copies are now refreshed every time RHI starts.
- Fixed MFG Ada Unlock installed from the Extras section sometimes not receiving updates.
- Fixed MFG Ada Unlock coming back into a game after you removed it, the next time it updated.
- Fixed some addons (such as ReShade Screenshot Discord Fix) being copied into games again on every launch even when they hadn't changed.
- Fixed addons going into the game folder when the game's `reshade.ini` has an `AddonPath` set, so ReShade didn't load them (or kept loading an older copy). RHI now installs them into the `AddonPath` folder and removes the copy it had put in the game folder.

**Luma**
- Fixed Luma mods that are now only on Nexus Mods (such as Mass Effect: Andromeda) showing an update that Update All couldn't install, leaving the buttons purple. These mods are now checked against Nexus Mods, and the Update button opens the Nexus download page.

**Update History**
- Fixed Luma updates not appearing in Update History.
- Fixed OptiScaler Stable, DLSS NR and F5 DLSSNR updates not appearing in Update History (only Nightly was shown).

**NR Cost Scaler / DLSS FG 20/30**
- Fixed updates to NR Cost Scaler and DLSS FG for RTX 20/30 not being copied into game folders when found at startup.

**Automatic Updates and Update All**
- Fixed Automatic Updates repeating the same work once for every game with an update, and reinstalling ReShade into every game instead of only the outdated ones.
- Fixed Automatic Updates updating games that were running, which could fail and show a crash report. Running games are now updated once they close.
- Fixed Update All showing a crash report for a game on the Custom ReShade channel whose ReShade DLL had been removed from the Custom folder. The game is now skipped and its card shows why.

**Ultimate ASI Loader**
- Fixed ASI Loader updates never reaching games: RHI downloaded new versions but didn't copy them into game folders. Games with the ASI Loader are now brought up to date automatically at startup.
- Fixed the 64-bit ASI Loader being downloaded again on every launch, and the 32-bit copy never updating.

**Settings and install records**
- Fixed all settings being reset (and the first-time setup shown again) if the settings file was damaged, for example by a crash or power cut while saving. RHI now keeps a backup and restores it automatically. The damaged file is kept as `settings.json.corrupt-…`.
- Fixed settings sometimes being lost when saved at the same moment as a shader pack update, or while a setting was being changed.
- Fixed RHI losing track of installed mods (no update badges, and uninstall unable to restore original files) if an install record file was damaged. Records for RenoDX, ReShade and other addons, Luma, RE Framework and DXVK now keep a backup and recover from it.
- Fixed two installs or uninstalls finishing at the same time sometimes forgetting one of them.
- Fixed renaming a game losing its Luma TAA setting.
- Fixed a cleared OptiScaler Streamline version, OptiScaler NR runtime or ASI Loader install name coming back the next time RHI started.

**Security**
- Fixed your GitHub token being sent with downloads from other sites (such as ReShade, Nexus Mods and PCGamingWiki). It is now only ever sent to GitHub. Tokens made the recommended way (no scopes ticked) can't access your account, so no action is needed. If you pasted a token with extra permissions, consider replacing it with a new one.
- Fixed some shader packs failing to download or update ("Not Found") when a GitHub token or sign-in was set up.
- Fixed a specially made Luma, shader pack or shader profile archive being able to place files outside the game or shader folder. Luma uninstall also no longer deletes anything outside the game folder.

### Maintenance

- Fixed many errors being silently ignored instead of written to the log, so problems are easier to diagnose from session logs.
- Fixed some unexpected errors in buttons and settings showing a crash report instead of being logged and recovered from.
- Fixed session logs filling up with a "UI responsive" line every second.
- Fixed the automatic restart after a UI freeze being able to open more than one copy of RHI.
- Removed about 3,000 lines of unused code.

### Manifest Updates

- Added DLSS SR / RR / FG / NR 310.9.16.
- Added Streamline 2.14.16.0 (NVIDIA's updated v2 build).
- Added ShortFuse DLSS Tool 26.1016.1304.
- Added DLSS FG Preset C.
- Added the Depth3D Cursor Add-on to the addon list.
- Added SD Shaders by Starodubysko to the shader packs (Extra): colour grading shaders for SDR and HDR.
- Added engine versions for Valor Mortis (Unreal Engine 5.7.3), DAEMON X MACHINA (Unreal Engine 4.20.3) and Phantom Blade Zero (Unreal Engine 5.7.4).
- Fixed Metro 2033 Redux not matching its NVIDIA driver profile (Metro Redux).
- Fixed Portal installing mods to the wrong folder. They now go into the game's `bin` folder.

---

## v2.8.7

### New

**OptiScaler F5 DLSSNR**
- Added F5 DLSSNR as a new OptiScaler variant, available in the OptiScaler ⚙ cog version selector alongside Stable, Nightly, and DLSS NR.
- Based on janblade's fork with multi-pass Neural Rendering support and a bundled NR forwarder (`nvngx.dll_dlssnr.dll`). Requires a separately staged `nvngx_dlssnr.dll` runtime (same as the DLSS NR variant).
- Auto-updates alongside other OptiScaler variants and appears in the update history.

### Changes

**OptiScaler Settings**
- Added a note in the OptiScaler ⚙ cog above the Deploy OptiScaler.ini button clarifying that settings in the cog apply in real time and the deploy button is only for seeding a fresh ini — it does not write the configured settings.

### Bug Fixes

**OptiScaler Nightly**
- Fixed nightly builds not auto-updating to newer builds when the update check cooldown was active. The available builds list is now checked at startup and on every refresh, and update detection no longer depends on the update check running first.
- Fixed clicking Update on a nightly game installing the old build instead of downloading the new one. The install flow now always downloads the latest nightly when an update is flagged, and re-resolves the staging directory after download.
- The Info button and version number on the OptiScaler row now link to the nightly GitHub page and releases when the Nightly variant is active.

**RTX Encore**
- Fixed RTX Encore not auto-updating when a new beta release was available. The update check is now wired into the standard component update flow and the update appears in the update history.

**ReShade Screenshot Discord Fix**
- Fixed the 32-bit addon not being deployed to 32-bit games. When downloading from GitHub releases, RHI now stages both the `.addon32` and `.addon64` files when both are available as release assets.

**OptiScaler Detection**
- Fixed tools that reference OptiScaler internally (e.g. SCSKiller) being incorrectly detected as an OptiScaler installation. The binary signature scan now only runs when the file has no version resource — if the file clearly identifies itself as a different tool, it is no longer flagged as OptiScaler.

---

## v2.8.6

### Important
- **Windows App Runtime 2.5.1 is required for this update.** The installer downloads and installs it automatically if not already present. The runtime update includes reliability fixes for WinUI 3 that may reduce the frequency of the UI freeze.

### New

**DLDSR Control**
- Enable or disable DLDSR (Deep Learning Dynamic Super Resolution) factors directly from RHI without opening NVIDIA Control Panel.
- **DSR Smoothness slider** — adjust smoothness (0–100%) without recapturing. 100 = no sharpening, lower values add sharpening. Recommended range for DLDSR is 55–80 (DLDSR is naturally much sharper than standard DSR, so it needs higher values than you'd expect). Applying smoothness causes the same ~15 second display blackout as applying a full state.
- **Info button** — click ⓘ next to the header for step-by-step instructions on capturing and applying DLDSR states.
- **How to use:**
  1. Open **NVIDIA Control Panel → Manage 3D Settings → DSR – Factors**
  2. Enable the DLDSR factors you want (e.g. 1.78x DL, 2.25x DL)
  3. In RHI Settings, scroll to **DLDSR Control** and click **Capture Current** — give it a name like "1.78x + 2.25x"
  4. Now you can disable DLDSR in NVIDIA Control Panel
  5. Whenever you want those factors back, select your saved state and click **Apply** — the screen goes black for ~15 seconds while the GPU restarts, then DLDSR is active
  6. Use the **DSR Smoothness** slider and click **Set** to adjust sharpness/smoothness. This also causes a brief blackout — set it before clicking Apply if you want to apply both in one restart.
- Useful for toggling DLDSR on/off without navigating NVIDIA Control Panel each time
- Multiple configurations can be saved (e.g. "Off", "1.78x only", "1.78x + 2.25x")
- Requires Admin Mode or running RHI as Administrator to read/write the driver registry keys

**Auto HDR (per-game)**
- Force Windows Auto HDR on a per-game basis from the RenoDX ⚙ cog, directly below the RTX HDR section.
- Works on any GPU — no NVIDIA App required. Does not require the global Auto HDR toggle in Windows Settings — the per-exe registry entry is sufficient on its own.
- Writes to two registry locations: a `D3DBehaviors` subkey under `HKCU\Software\Microsoft\Direct3D` to force the game into the Auto HDR pipeline, and `AutoHDRStrength` under `HKCU\Software\Microsoft\DirectX\UserGpuPreferences` to control brightness — exactly the same mechanism as ledoge's autohdr_force tool.
- Click **Configure Auto HDR** on the RenoDX row to open the settings dialog and adjust brightness (0–100). 0 = no boost, 50 = default, 100 = maximum (~1000 nits peak).
- Mutual exclusivity with RTX HDR — enabling one disables the other, and enabling either uninstalls any active RenoDX mod.
- Changes take effect on the next game launch.

**OptiScaler Nightly Build Selection**
- You can now pin a game to a specific nightly build instead of always using the latest. Open the OptiScaler ⚙ cog and use the new "Nightly Build" dropdown — it lists the last 30 daily builds (about 2 months of history).
- "Latest (auto-update)" is unchanged — the game tracks the newest nightly and auto-updates as normal.
- Pinning a build freezes that game at that version and excludes it from auto-updates. Useful when a newer nightly breaks something.
- Pinned builds download on demand the first time and cache locally for future installs.

**Desktop Shortcuts** *(WIP)*
- Right-click any game in your library and choose **Create Desktop Shortcut** to place a shortcut on your Desktop.
- Launching the game through the shortcut goes via RHI — HDR Auto-Toggle and Resolution Auto-Toggle fire exactly as they would from clicking Launch inside the app.
- Shortcut icons use the game's own icon: pulled from the game executable for Steam, GOG, EA, Epic, and manually added games. Xbox/Game Pass games pull cover art from the Steam or Microsoft Store since the game executables are not directly accessible — icon quality and visibility for Xbox games is a work in progress and will be improved in a future update.
- The context menu also includes **Favourite** and **Hide/Show** alongside the existing Open Folder and View Notes items.

**RTX Encore**
- RTX Encore (SilyNoMeta) is now available as a new Extras row, between OptiScaler and DLSS Enabler.
- Provides frame generation X2–X6, Smooth Motion on RTX 30, and Neural Rendering for RTX 20/30/40, in games that support DLSS Frame Generation.
- Click Install to choose a proxy DLL name (version.dll, dinput8.dll, winmm.dll, dxgi.dll, d3d9/10/11/12.dll, and more — or rtx-encore.asi for ASI-loader games). Names in use by other RHI components are disabled. Names with an existing file on disk are shown in amber — RTX Encore backs them up and restores them on uninstall.
- The ⚙ cog lets you deploy `nvngx_dlssnr.dll` version 310.8.0 for Neural Rendering — RTX Encore requires exactly this version and refuses any other. The file is shared with other NR components and only removed when no other component still needs it.
- Auto-updates alongside other components.

**RE Framework**
- Added a ⚙ cog button to the RE Framework row with a "Delete _storage_ folder" button — RE Framework uses this folder as a cache and rebuilds it on each launch, so deleting it is always safe.

### Changes

**Control Ultimate Edition — OptiScaler FG**
- When installing OptiScaler FG via the Control install dialog, RHI now automatically pins the game to OptiScaler nightly build 2026-10-04. Newer nightly builds break DLSS Frame Generation compatibility with Control — this ensures it works correctly out of the box.

**GitHub Personal Access Token**
- Added a PAT input field in Settings → GitHub API as an alternative to the OAuth sign-in flow.
- Paste any classic PAT (no scopes needed — RHI only reads public repos). The token is saved locally and never expires unless you revoke it on GitHub.
- Useful if you prefer not to use OAuth, or if your OAuth session keeps expiring.

### Bug Fixes

**UI Freeze**
- RHI now detects and recovers from the UI freeze in about 5 seconds, down from up to 60 seconds.
- Fixed the auto-restart incorrectly firing after waking from sleep. A 30-second grace period now suppresses the restart check after a system resume.
- Fixed the auto-restart firing while an install was in progress. The restart is now deferred up to 30 seconds if any component is mid-install.
- Fixed a recurring freeze after switching between games quickly. Rapid navigation could queue two back-to-back panel rebuilds, causing the UI thread to hang.
- Fixed a freeze that could occur when opening the Settings panel while a game was selected. Changing certain global driver settings (VSync, ReBAR) was triggering a panel rebuild that conflicted with the Settings page opening.
- Fixed RHI silently swallowing internal framework messages (WM_APP/0x8000) that were intended for WinUI rather than the system tray icon. These are now forwarded correctly.
- Fixed several places where NVIDIA driver settings were read on the UI thread before opening a dialog. Opening Configure RTX HDR, Multi Frame Gen, or DXVK settings could block the UI for up to 25 seconds if NVAPI was slow. Values are now fetched in the background first.
- Fixed DLSS version information refreshing on the UI thread after swapping a DLSS DLL, which could stall the UI on slow disks or with antivirus active.
- Fixed settings, game library, and addon records being left corrupt if RHI was killed mid-write. These files are now written atomically.
- After an auto-restart, RHI reselects the game that was open before the freeze and shows a brief status bar notice.

**DLSS/Streamline Detection**
- Added `dlssPathOverrides` and `streamlinePathOverrides` manifest fields — allows RHI to find DLSS and Streamline DLLs in games that store them in non-standard deep subdirectories that the recursive scanner doesn't reach. The Sinking City 2 is the first game to use this.

**DLSS/Streamline — The Sinking City 2**
- Fixed the DLSS/Streamline section showing empty for The Sinking City 2. The game stores its DLLs 8 levels deep inside the Engine plugins folder rather than alongside the executable.

**Output Colour Settings**
- Fixed the Colour Depth and Dynamic Range dropdowns being empty and unclickable. The NVAPI display enumeration was returning "device not found" for all monitors.

**OptiScaler Detection**
- Fixed RTX Encore's `winmm.dll` being incorrectly detected as an OptiScaler installation. The binary signature scan used the generic string "OptiScaler" which RTX Encore also contains as a reference. Detection now uses file description metadata (`FileDescription = "OptiScaler"`, `CompanyName = "nitec"`) as the primary check, with a secondary binary scan using more specific internal strings.

**Cyberpunk 2077**
- Fixed the install button showing "Download from Discord" instead of using the normal wiki/database mod download. The game now installs RenoDX like any other mod.

**Start with Windows**
- Fixed "Start with Windows" disabling itself on every launch. The settings panel was removing the startup entry during initialisation.

**GitHub API**
- Fixed RenoDX mods not appearing for users whose GitHub session had expired. Previously RHI would keep using a stale login token without realising it had stopped working, causing mods, updates, and downloads to silently fail while the settings page still showed "Connected". RHI now checks the token is valid at startup and clears it immediately if not, showing a notice in the status bar so you know to sign in again.

**Process Doesn't Close**
- Fixed RHI staying open and using CPU after closing the window. Background tasks now stop on close, with a hard exit fallback to ensure the process always terminates.

**Appearance**
- Fixed all dialogs rendering in light theme on systems with Windows set to light mode. RHI now forces dark theme on every dialog.

**DLDSR Control**
- The Current State display now shows your monitor's friendly name (e.g. "LG ULTRAGEAR", "MSI MPG343CQR") instead of a raw hex identifier.

**Refresh**
- Fixed the game detail panel going blank after pressing Refresh.

**RenoDX**
- Fixed the installed mod version not appearing after a fresh install until you navigate away and back to the game. The detail panel now updates immediately.
- Fixed game-specific notes from the RHI database not appearing in the RenoDX info dialog for UE-Extended games.

**MFG Ada Unlock**
- Fixed the update check skipping MFG Ada Unlock for users whose staging file was deleted or missing.

**Drag-Drop RenoDX Mods**
- Fixed RHI incorrectly offering to delete an existing RenoDX mod when a `.addon64` file with a non-standard name was dropped onto a game.

**Engine.ini**
- Fixed Engine.ini not being written on install for games that have never been launched when the config path comes from the PCGW database.

**DLSS Fix**
- Fixed DLSS Fix downloading as an update multiple times per day. A transient network failure during the version check was returning an unknown result, which RHI was incorrectly treating as a new version. The update is now skipped when the version check can't be resolved.

### Manifest Updates
- Added `installPathOverrides` for Baldur's Gate 3 (`bin` subfolder)
- Added `dlssPathOverrides` for The Sinking City 2 — DLSS DLLs are in a non-standard deep subdirectory that the recursive scanner doesn't reach
- STAR WARS: Galactic Racer — Engine.ini path added for UE-Extended HDR support.
- The Witcher 3: Wild Hunt - Game of the Year Edition now installs the same RenoDX mod as the standard edition.
- Mirror's Edge Catalyst — wiki-unlinked.

---

## v2.8.5

*Thanks to Lazorr for researching and contributing the fixes in this release.*

### Bug Fixes

**Available HDR Mods**
- Fixed column headers and ✗ marks being too faint to read.

**Crashes & Freezes on Close**
- Fixed an incomplete shutdown sequence — timers and panel scans are now stopped, pending UI requests cancelled, the update log window closed, OLE drag-drop cleaned up, and settings flushed in the correct order.
- Fixed progress dialogs sometimes getting permanently stuck. Dialogs now retain ownership of their modal slot until WinUI fully finishes closing them, including on error paths. Startup dialogs (patch notes, MOTD, update check) now run one at a time instead of racing each other.
- Fixed the app not exiting cleanly when closed to tray during an installer handoff — it now exits explicitly rather than relying on "close to tray" behaviour.

**Library & Refresh**
- Fixed a race condition where starting a Refresh while the initial scan was still running could corrupt the game library. Initialisation and Refresh are now serialised, the previous library is retained while the new one is being built, and the UI merge waits for the background scan to finish before proceeding.

**Single Instance & Admin Mode**
- Hardened single-instance ownership and made the admin task query async with a timeout. The shutdown signal file is now cleaned up so a freshly launched instance doesn't accidentally consume it.

**Installer**
- Removed the use of `AttachThreadInput` for bringing RHI to the foreground after an update — this could tie RHI's responsiveness to the installer or any other foreground app. Replaced with a safe message-based handoff.

**Downloads**
- Added cancellation and a 10-minute timeout to installer downloads, plus partial file cleanup if the download fails or is cancelled.

---

## v2.8.4

### Bug Fixes

**GitHub Sign-In**
- Fixed a startup race where all network requests fired before the stored GitHub token was applied, burning through the unauthenticated 60 req/hour limit instantly. The token is now applied before any requests go out. If the token turns out to be revoked, it's stripped mid-session and cleared from settings for the next launch.

**Other**
- Fixed the Available HDR Mods count being lower than expected on some launches. Luma release mods were being merged before the GitHub fetch completed, so however many had loaded by that point was what you got. The count is now always stable.

---

## v2.8.3

### Bug Fixes

**Freezes**
- Fixed the most common cause of persistent UI freezes after selecting games with DLSS installed. An internal scan lock was not being released if a game folder was deleted or had a permission error, causing every subsequent DLSS and Driver Settings panel to hang indefinitely.

**Shader Packs**
- Fixed most shader packs not downloading when the shader cache was cleared. Two download tasks were racing at startup, causing packs to be skipped mid-download and never extracted.

**GitHub Sign-In**
- Fixed a revoked GitHub sign-in token causing 401 errors on every request. RHI now detects the revoked token on startup and clears it automatically, falling back to unauthenticated access.

**Other**
- Fixed ReShade not downloading when reshade.me returns a server error. Their server intermittently returns HTTP 500 even when the page loads correctly. RHI now reads the page regardless of the error code.
- Fixed OptiScaler presets not saving 6 settings: OptiScaler Version, Upscaler API, Upscaler, FG Enabled, Force Reflex, and Use Games Reflex Markers.
- Fixed a second older RenoDX addon reappearing in The Witcher 3: Wild Hunt — Remastered (and potentially other games) after every restart.
- Fixed the Available HDR Mods button showing inconsistent counts depending on when it was clicked. The button is now disabled until the scan completes.

### Maintenance
- Added detailed diagnostic logging to help investigate remaining UI freeze reports.

---

## v2.8.2

### New
- **Donate button** — new button in the toolbar between Help and Settings. Opens a dialog listing all mod authors with what they make and a direct link to their Ko-fi page. Authors are sorted alphabetically and updated via the manifest, so new entries show up without an app update.

### Bug Fixes

**Freezes**
- Fixed a UI freeze that occurred when selecting certain games (particularly those with a full DLSS profile — SR, RR, FG, and Streamline all installed). The freeze could last indefinitely and required killing the app. A 5-second safety timeout now prevents this from ever blocking permanently.
- Fixed Quick Apply doing nothing on games where SR, RR, or FG version is set to NVIDIA Override. It now correctly disables the override and deploys the chosen version, the same as changing the combo manually.

**Addons**
- Fixed Unity addon (and any other dual-bitness addon) being silently swapped from 64-bit to 32-bit between sessions. RHI was removing the 64-bit file and replacing it with the 32-bit one whenever the background scan detected a different bitness. Both versions are now kept independently.
- Fixed MFG Ada Unlock being removed from game folders after restarting the app or installing a mod. RHI was incorrectly treating it as an unmanaged addon and cleaning it up.
- Fixed addon updates not being deployed to game folders. When a new version downloaded (e.g. MFG Ada Unlock), it would update in staging but the files in your game folders would remain at the old version until you manually reinstalled.

**Other**
- Fixed OptiScaler Nightly install leaving behind Streamline and DLSS Enabler files in the game folder when the install itself failed (e.g. due to GitHub rate limiting). These files are now cleaned up properly if the install can't complete.
- Fixed ultrawide fix links from Lyall not loading when a GitHub API token was configured. The token was being sent to the wrong server, which rejected it.

---

## v2.8.1

### New
- **Control Ultimate Edition — OptiScaler FG** — the install dialog has two new options: "Install OptiScaler FG" sets up OptiScaler Nightly for Frame Generation in one click (Streamline, DLL renames, and INI settings all handled), and "Using HDR?" toggles the FgSlHdr10 flag in the RenoDX preset.
- **dgVoodoo2** — standalone install now available in the Extras section for any DX9 game. Deploys the DX9→DX11 translation layer to the game folder, enabling ReShade compute shaders and DLSS5 Feeder on older titles. Coexists safely with Luma and Feeder. The ⚙ cog lets you pick which version to deploy.
- **Luma mod info on game card** — when Luma is installed, the installed addon filename (e.g. `Luma-Prey.addon`) now appears in the badge row alongside any RenoDX addon. Both the RenoDX and Luma mod authors are shown as separate badges (e.g. RenoDX: Marat · Luma: Pumbo). The card updates immediately after install without needing a refresh.
- **Card layout** — store and engine badges are now right-aligned on the same row as the Launch button. Graphics API and bitness badges are right-aligned on the same row as the installed mod names.
- **GitHub API** — new section in Settings. Sign in with GitHub to raise the API rate limit from 60 to 5,000 requests per hour. Improves reliability of update checks, manifest fetches, and DLSS version lookups. Token is stored and applied automatically on launch.
- **Background Update Checks** — new setting in the Updates section. "On" (default) keeps the current behaviour. "Minimal" stops all background component checks — only manifests, PCGW data, and DLSS versions fetch automatically. Useful if you prefer to check for updates manually.

### Changes
- **Game Overrides collapsed summary** now shows RS Channel, per-game Shaders/Addons mode, and any Update All exclusions at a glance.
- **DLSS / Streamline collapsed summary** now shows the active preset letter and render scale when non-default.
- **Shader pack update log** now shows real version numbers for packs that have GitHub releases (Lilium HDR Shaders, PumboAutoHDR, UltrawideSideGlass).
- **Streamline deployment** now includes nvngx_dlssg.dll in the OptiScaler/Streamline subfolder for FG support.
- **OptiScaler Nightly FG cog** — three new settings: FG Enabled, Force Reflex, and Use Games Reflex Markers.

### Bug Fixes

**Freezes**
- Fixed a UI freeze that has affected games with a full NVIDIA driver profile (DLSS + Streamline + ReBAR) across multiple versions. The root cause was unsynchronised concurrent access to the NVIDIA driver session object from multiple background tasks — panel reads and user-triggered writes would race each other and corrupt the driver state, permanently stalling the UI. All NVAPI session access is now serialised through a single lock.
- Fixed a second freeze path where the Settings panel was writing NVIDIA driver values back during initialisation before it had finished loading, colliding with the game panel reading those same values.
- Fixed a freeze when selecting games with Neural Rendering installed (e.g. Control, The Witcher 3).
- Fixed the Extras and Neural Rendering sections overflowing their containers and pushing buttons off-screen.

**dgVoodoo2 + ReShade coexistence**
- Fixed coexistence failing when installing dgVoodoo2 on a game that already had ReShade at d3d9.dll. ReShade is now correctly moved to dxgi.dll so it hooks dgVoodoo2's DX11 output. Uninstall cleans up without a full ReShade reinstall. Deployed file is now lowercase `d3d9.dll` matching the original.

**Other**
- Fixed the DXVK "Deploy dxvk.conf" button always deploying a generic config. For Lilium HDR it now deploys the correct preset-specific content.
- Session logs now mask usernames, Steam user IDs, and Xbox package names before writing to disk.
- Fixed UE4/5 config paths in PCGW data pointing to specific filenames instead of folders, which caused Engine.ini deployment to fail silently on several hundred games.

### Manifest Updates
- Fixed Saints Row 2, Bye Sweet Carole using wrong ReShade bitness.
- Fixed Assassin's Creed Unity using 32-bit ReShade.
- Fixed ReShade not loading on NTE: Neverness To Everness — added d3d12.dll name override.
- Added install warning for The Witcher 3: Wild Hunt — Remastered (the available RenoDX mod targets the original version).

---

## v2.8.0

### New
- **NVIDIA panel split** — the "Nvidia Profile Overrides" section is now two independent panels: **DLSS / Streamline** (SR, RR, FG, SL versions and presets) and **Driver Settings** (VSync, Low Latency, Smooth Motion, Power/G-Sync, ReBAR). Each has its own collapse/expand, drag handle for reordering, and collapsed summary line. Each remembers its own collapsed state. Users who had the old section's position saved will see both new sections in that location automatically.
- **Component update history now includes RenoDX mod updates** — installs and updates applied via Update All, the downloads watcher, and drag-drop are now captured in the Updates log. Each entry shows the version that was replaced and the version that replaced it.

### Changes
- Minimum window width set to 1220px.
- Status badges (Working / May Work / WIP) removed from the RenoDX Info dialog — the same information is shown on the game card itself and the duplication was unnecessary.
- Install warning dialogs now render URLs as clickable links that open in the browser.

### Bug Fixes

**Update All**
- Fixed Update All re-downloading and reinstalling every RenoDX mod on every run, even mods that were already at the latest version. It now only installs mods that have been flagged with an actual update.

**OptiScaler**
- Fixed OptiScaler uninstall deleting the game's `plugins\` folder — wiping Cyber Engine Tweaks, RED4ext, and other game mods on Cyberpunk 2077. The uninstall now skips the root `plugins\` folder entirely; `OptiPatcher.asi` is still removed correctly via a dedicated step that only deletes that specific file and only removes the folder if it is empty after.

**File Watcher**
- Fixed RenoDX and Luma archives being deleted from the Downloads folder when clicking Cancel on the game selection dialog. Archives are no longer auto-deleted — only direct `.addon` files are removed after a successful install.

**DXVK**
- Fixed DXVK not registering DX10/DX11 games as using Vulkan ReShade after install. The game card now correctly switches to Vulkan mode, the badge updates, shaders are deployed, and the state persists across restarts — matching the existing DX9 behaviour. Uninstall now correctly restores ReShade as a DX proxy and deploys shaders back.

**UI**
- Fixed the UI freezing for 30–60 seconds after clicking Check for Updates when a game with a large NVIDIA driver profile (e.g. Mass Effect Andromeda) was selected. The NVIDIA profile panel now skips its rebuild while the Settings panel is open, since it isn't visible and the expensive layout work is pointless.
- Fixed the UI freezing during the app update download when a game with DLSS SR+FG+Streamline (e.g. God of War Ragnarök) was selected. The NVIDIA profile and Neural Rendering panels now skip their rebuild while any dialog is open — the user is looking at the dialog, not the game panel.
- Fixed a permanent UI freeze (requiring task manager to kill) when clicking on games with a full DLSS install (SR+RR+FG+Streamline, e.g. Control, Resident Evil 4, God of War Ragnarök). Root cause: WinUI 3 enters an infinite layout loop when a `Grid` with star columns is nested inside a `StackPanel` inside a `ScrollViewer` — a known engine bug. Fixed by replacing all star column definitions in the NVIDIA Profile and DLSS grids with calculated fixed-pixel widths.

### Manifest Updates
- Added install warning for The Witcher 3: Wild Hunt — Remastered — the RenoDX mod available in RHI is for the original version; the warning links to the Discord thread for the Remastered-specific mod.
- Fixed Bye Sweet Carole installing 32-bit ReShade — added to the 64-bit override list.
- Fixed ReShade not installing correctly on NTE: Neverness To Everness — added DLL name override (`d3d12.dll`).
- Fixed Saints Row 2 installing 64-bit ReShade — added to the 32-bit override list.
- Fixed Assassin's Creed Unity installing 32-bit ReShade — added to the 64-bit override list.

---

## v2.7.9

### New
- **Component update history** — a new "Updates" button in the bottom bar opens a dated log of everything RHI has downloaded: ReShade, RenoDX addons, shader packs, OptiScaler, ReLimiter, Display Commander, and more. Entries are grouped by date (Today / Yesterday / full date) and each shows the old and new version. History persists across sessions and can be cleared at any time.
- **Unity game-specific settings** — RHI now writes the correct per-game INI settings when you install a RenoDX mod for a Unity engine game. Render target upgrades, swapchain format, and other compatibility keys are applied automatically based on the RHI database, with no manual configuration needed.
- **DLSS Tool ZZZ Load Order** — a new toggle in the Neural Rendering section (DLSS Tool method only) lets you deploy the DLSS Tool addon as `zzz_renodx-dlss.addon64` so it loads last in the ReShade addon order. Toggling On or Off renames the file on disk immediately. RHI recognises both filenames as the same addon — tracking, auto-update, and version swapping all work seamlessly with either name.
- **Control Ultimate Edition** — installing the Control RR mod now handles everything automatically. RHI upgrades DLSS, deploys the Ray Reconstruction runtime, corrects the HDR preset in renderer.ini, and clears the DLSS SR preset set in the NVIDIA driver profile for the game. A description of what will happen (and a note that this is not an HDR mod) is shown before you confirm.

### Changes
- Unity games now show the ✓ or 🔨 status icon next to the installed addon, matching the behaviour for UE-Extended and named mod games.
- Changing the global shader setting (Off / RHI Managed / Custom) in Settings now takes effect immediately across all games — no manual refresh needed.
- The RenoDX ⚙ cog Compatibility Settings now show correct named options for every key — Blit Copy Hack, Copy Destinations, Swapchain Format, Tonemap/Scaling Offset, Proxy Revert State, and Swapchain Compat. Upgrade Path and Engine.ini HDR/LUT settings have moved into the UE-Extended Settings section alongside nits, with a vertical divider between the two columns.

### Bug Fixes

**Shaders**
- Fixed the global shader "Off" setting overriding per-game shader overrides. Games with a per-game Custom or Select override now receive their configured shaders even when the global setting is Off. Games with no override continue to inherit the Off setting as before.
- Fixed custom shader files being auto-ticked when selecting built-in shader packs. The dependency scanner was matching standard ReShade headers against copies in the user's custom folder.

**DXVK**
- Fixed DXVK updating to the wrong variant when a game had Lilium HDR installed but no variant had been explicitly stored. The installed variant is now always saved per-game after install or update. Existing Lilium HDR installs are corrected automatically on first launch.
- Fixed the reshade.ini written during a DXVK install being missing the overlay, screenshot, and hotkey sections. Screenshot save path and hotkeys were not being carried through from Settings.

**Neural Rendering**
- Fixed the NR addon version dropdown not showing new releases until the 1-hour cache expired. Full Refresh now bypasses the cache and fetches the current version list immediately.
- Fixed the DLSS Tool not auto-updating in game folders when "Latest" is selected and a new version is released. The auto-redeploy pass was skipping NR-managed files because they are intentionally untracked by the standard addon deployment system.
- Fixed rc10 sorting below rc5 in the NR addon version dropdown.

**ReShade**
- Fixed games with a Custom ReShade channel showing a false update notification on every launch. The update check now always uses the current per-game channel rather than what was recorded at install time.

**Unity**
- Fixed game-specific comments from the RenoDX database not appearing in the Info dialog for Unity engine games.

**Other**
- Fixed games launched via a custom exe override (or the auto-detected exe fallback) failing to start with a "data directory missing" or similar error. The working directory was not being set to the game folder.
- Improved stability when selecting games with a full DLSS install (SR, RR, FG, NR, and Streamline — e.g. S.T.A.L.K.E.R. 2, Assassin's Creed Shadows). The NVIDIA Profile panel now pre-measures its layout before committing to the visual tree, reducing the chance of a UI freeze.

### Manifest Updates
- Added Nexus Mods link and install path for The Witcher 3: Wild Hunt — Remastered.

## v2.7.8

### New
- DXVK can now be installed on DirectX 11 games. All three variants (Development, Stable, Lilium HDR) fully support DX11 — the DX11 deploy path was already in place but the toggle was hidden. Lilium HDR uses its DX11-specific preset system (swapchain and render target upgrades). Games where DX12 or Vulkan is also detected are still excluded.
- To use DXVK on a DX11 game where DX12 is also detected (common with Unreal Engine titles whose PE imports include both), set the Graphics API override to DirectX 11 in Game Overrides — this tells RHI to treat the game as DX11-only and makes the DXVK toggle available.

### Bug Fixes

**OptiScaler**
- Fixed OptiScaler auto-update using the wrong variant (Stable instead of Nightly) when a game's tracking record was created before the variant field was added. The update now cross-references the per-game variant setting when the record has no stored variant, so Nightly games always update from Nightly staging.

**Other**
- Fixed RHI closing instead of restoring when double-clicking the desktop shortcut while minimised to the system tray. Caused by a wrong DLL name in a Windows API declaration (`GetCurrentThreadId` was imported from `user32.dll` instead of `kernel32.dll`), which threw an exception and crashed the running instance on some systems.
- Fixed ASI Loader showing as installed in the Extras header when it wasn't — the tracked DLL name was persisted but the install record was gone. The stale entry is now cleared automatically.

## v2.7.7

### Changes
- Named mods from the RHI database now show a green ✓ or 🔨 status icon in the game header, the same as UE-Extended games.
- Unity engine compatibility settings (Swapchain Proxy, Swapchain Encoding, Force Pipeline Cloning, Force Borderless etc.) now appear in the RenoDX ⚙ cog Compatibility Settings section for games that use them.

### Bug Fixes

**Freezes & window behaviour**
- Fixed random UI freezes when navigating between games. A background scan was holding a lock that blocked the NVIDIA profile section from loading.
- Fixed UI freezing when rapidly scrolling through games with NVIDIA driver profiles.
- Fixed RHI opening behind other windows on launch.
- Fixed RHI not coming to the front when restored from the system tray or opened by a second instance.
- Fixed a maximised window not restoring as maximised on relaunch — it would appear borderless but wasn't actually maximised.

**PCGW links & engine badges**
- Fixed PCGW link and engine badge not showing for games with trademark symbols (™, ®, ©) in their detected name that the PCGamingWiki database omits — e.g. Deus Ex: Mankind Divided™.
- Fixed PCGW link and engine badge not showing for games where Steam uses a straight apostrophe but the PCGamingWiki database uses a curly one — e.g. Assassin's Creed titles.
- Fixed PCGW link and engine badge not showing for EA App games where the folder name omits the subtitle colon — Dragon Age Inquisition and Mass Effect Andromeda now resolve correctly.
- Fixed engine badge not showing for DX9 false-positive games (e.g. CrossCode) — NW.js and Electron games that import legacy D3D shims were being flagged as DX9. PCGW data now corrects this.

**DXVK**
- Fixed DXVK defaulting to Development variant instead of Lilium HDR.
- Fixed DX9 games with DXVK installed not appearing in DX9 searches. The card now correctly shows "DX9 / VLK".
- Fixed ReShade showing as not installed after installing DXVK on a DX9 game (e.g. Mass Effect, Diablo).
- Fixed the ReShade uninstall button doing nothing after uninstalling DXVK without refreshing.
- Fixed a VLK badge persisting after DXVK was uninstalled.
- Fixed shaders not deploying when DXVK was installed without ReShade already present.

**ReShade**
- Fixed switching a game's Graphics API override to Vulkan not removing the DX ReShade DLL. The DLL is now uninstalled automatically on the transition, and vice versa.
- Fixed Vulkan ReShade install/uninstall status not updating the panel immediately.
- Fixed the ReShade install count in the status bar not updating immediately after install or uninstall.
- Fixed the ReShade ⚙ cog being greyed out on Vulkan and Unity games.

**OptiScaler**
- Fixed the DLSS NR and Nightly variant selections being silently reset to Stable every time the OptiScaler ⚙ cog was opened, causing installs and updates to use the wrong version.

**Neural Rendering**
- Fixed the DLSS5 Tool and ShortFuse DLSS Tool not redeploying to game folders when a new "Latest" version was released. The deployment tracker cache was never refreshed after install.
- Fixed new DLSS5 Tool versions not staging automatically when "Latest" is selected. The file wasn't downloaded until the 4-hour update check ran.
- Fixed Feeder install failing on first launch with a "directory not found" error.

**Other**
- Fixed MFG Ada Unlock being removed when a RenoDX addon was drag-dropped onto the same game.
- Fixed the ✓/🔨 status icon not appearing for named mods on games detected by folder name (e.g. Avatar: Frontiers of Pandora detected as "AFOP").
- Fixed a multi-second delay when clicking a game whose NVIDIA driver profile had never been scanned before.
- Fixed the Shaders dropdown in Game Overrides being disabled when ReShade Channel was set to "No Addons".
- Fixed the Swapchain Encoding label showing "Gamma" instead of "Linear".

### Maintenance
- Engine names from PCGamingWiki are now included in the centralized `pcgw_data.json` database. When PE scan can't identify an engine (common for Game Pass and EA App installs), the engine badge is now filled from PCGW data for all 55,000+ games in the database.

### Manifest Updates
- Fixed Mount & Blade II: Bannerlord install path — RHI was detecting the wrong subfolder.
- Fixed Sekiro™: Shadows Die Twice not showing its Luma mod.
- Fixed Arma Reforger NVIDIA profile pointing to the wrong exe.
- Added Nexus Mods links for CONTROL Resonant and FINAL FANTASY XV WINDOWS EDITION.
- Added UltrawideSideGlass shader pack — fills ultrawide pillarboxes with zoom/mirror/frosted glass effects.

## v2.7.6

### New

- **Available HDR Mods** — new button next to Quick Start. Opens a searchable list of every supported game, showing which of RenoDX and Luma are available, with direct download links.
- **DLL naming overrides redesigned** — the old enable/disable toggle is gone. ReShade, Display Commander, and OptiScaler each have their own dropdown in the Game Overrides panel. Selecting a name renames the file immediately; selecting `--------` reverts it. A Reset button reverts all three at once.
- **Collapsed sections now show a live summary** — when a detail panel section is collapsed, key info is shown inline: installed component versions (Components), active DLSS/Streamline versions (NVIDIA Profile), active NR method (Neural Rendering), installed extras (Extras), and any active overrides (Game Overrides).
- **Luma mods from GitHub release assets** — mods that have been released as a build but not yet published on the Luma wiki now appear automatically in RHI.
- **PCGamingWiki data now loaded as a single file** — replaces per-game requests. Covers 55,000+ games. PCGW links, API detection, and Engine.ini paths all work as before, just faster.

### Neural Rendering

- **Swap addon version while installed** — changing the version dropdown while Neural Rendering is installed now swaps the addon file in-place. No need to uninstall first. Only the addon file is replaced — DLSS DLLs, configs, and shaders are left alone.
  - DLSS5 Tool / DLSS5 Tool + Bridge: swaps `renodx-dlss5.addon64`
  - ShortFuse DLSS Tool: swaps `renodx-dlss.addon64`
  - Feeder: swaps the neural consumer (`renodx-dlss5.addon64`) and/or the Feeder addon itself (`dlss5-feed.addon64`) independently
  - Bridge: swaps `dlss5-bridge.addon64`
- **NR DLL version selection** — the NR DLL Version dropdown is now active for all four NR methods (previously only DLSS5 Tool, Bridge, and Feeder). ShortFuse DLSS Tool can now target a specific NR DLL version before or during install. Changing the version while NR is installed swaps the DLL in-place for all methods.
- **Version dropdowns show latest version number** — "Latest" now shows the actual version in brackets, e.g. `Latest (310.8.2 (20/30/40/50))`.

### Changes

- Simple View removed — the app is always in Detail View.
- DLSS5 Tool, ShortFuse DLSS Tool, DLSS5 Feeder, DX11 Bridge, and MFG Ada Unlock removed from the addon picker — use the Neural Rendering and Extras sections instead. Existing per-game selections are cleaned up silently; nothing is uninstalled.
- "HDR Mods" separator added to the Components section.
- "Combo" added to the OptiScaler FG Nvngx Override dropdown.
- Preset F added to the OptiScaler DLSS RR preset dropdown.
- Available HDR Mods dialog is now a fixed width — previously the dialog would shift width slightly while scrolling through the list.

### Bug Fixes

**UI responsiveness**
- Fixed UI freezing during navigation, installs, uninstalls, and menu interactions. Moved 20+ blocking operations off the UI thread: async logging, cached filesystem state on game cards, debounced settings saves, async 7-Zip extraction, async mass-deploy loops, async cog dialog reads, async auto-update pass, async Settings page init, and more.
- Fixed UI freezing when selecting certain games with Neural Rendering installed — the NR status panel was doing multiple filesystem reads (File.Exists, GetFileVersion per DLL) on the UI thread. These are now pre-computed on a background thread before the UI is updated.
- Fixed window size and position not being restored when RHI starts minimized to tray (e.g. on Windows startup). The window now opens at the correct size and position when shown from the tray.

**PCGW reliability** (thanks kaeldrin-gh)
- Fixed PCGamingWiki lookups permanently failing for the rest of a session after a single timeout or rate limit error. The service now pauses temporarily and retries automatically after recovery. Respects the `Retry-After` header on 429 responses.
- Fixed transient PCGW failures being persisted as permanent "no result" cache entries, which would suppress a game's PCGW link even after the service recovered.

**Neural Rendering**
- Fixed `DLSS5_Feed.fx` and `lumenite_Kernel.fx` not deploying on games with no prior shader selection (e.g. Dragon Age Inquisition on a fresh install). The shader selection is now written before the ReShade install step runs.
- Fixed `renodx-mfgunlock.addon64` being detected as a RenoDX HDR mod — it is now correctly excluded from the game-specific addon scan.

**Startup hang**
- Fixed RHI hanging indefinitely on "Building cards..." for users with RTX Remix installed on a game (e.g. Fallout New Vegas). RTX Remix creates circular directory symlinks that the DLSS scanner would follow forever. The scanner now stops at depth 8 and bails on paths over 300 characters.

**Sleep/wake freeze**
- Fixed the app freezing after waking from sleep when a game with DLSS or driver profile settings was selected. NVAPI reads now run with a 5-second timeout.

**Other**
- Fixed the "New Mods" notification not showing for Nexus-only mods.
- Fixed leftover `renodx-dlss5.addon64` files in game folders after clearing the global addon picker on ShortFuse DLSS Tool or Feeder games.
- Fixed the OptiScaler version/Info button opening the wrong releases page when the DLSS NR variant was installed.
- Fixed RTX 40 MFG Unlock and MFG Ada Unlock not updating their row status immediately after install or uninstall — a refresh was previously required.
- Fixed Unity addon games (AI Limit, Death's Door, Outer Wilds, etc.) re-downloading the addon on every install instead of using the cached file. The addon URL is now resolved to GitHub Releases (which returns a reliable file size) regardless of what URL the wiki or manifest provided.

### Manifest Updates

- Added dgVoodoo2 v2.87.5 (released by the author specifically to avoid false-positive Defender detections of D3D9.dll).
- Added install warnings for 21 Luma mods available as release builds but not yet on the wiki.
- Added `L.A. Noire` name mapping for Luma release asset matching.
- Added Overwatch install subpath (`_retail_`).
- Added SILENT HILL: Townfall engine hint (UE 5.6.1) and install subpath.
- Added engine hint for CONTROL Resonant (Northlight Engine).

## v2.7.5

### Bug Fixes

**Settings**
- Fixed the app freezing when opening Settings after the PC had been idle or the GPU woke from sleep. NVAPI reads now run on a background thread with a 5-second timeout, so the Settings page always opens immediately.

**DLSS5 Feeder**
- Fixed dgVoodoo2 not being deployed for DX9 games (Gothic II, Diablo, etc.) where the API scan returned an empty result set. DX9 detection now falls back to the primary detected API, so dgVoodoo2 installs correctly on all DX9 games.
- Fixed the host64\\ folder not being deployed on 32-bit games that aren't detected as DX9 (e.g. Diablo GOG). The host64\\ folder is required for all 32-bit Feeder installs — it no longer depends on DX9 being detected.
- Fixed LumeniteFX and DLSS5_Feed.fx disappearing from the game folder after restarting RHI. The shader selection was being saved on the UI thread and could be overwritten by a concurrent settings save — it's now written synchronously during the install.
- Fixed the 64-bit Feeder addon being copied to the game folder on 32-bit games when a specific Feeder version was pinned. Versioned staging only stores `.addon64`, so 32-bit games now always use the AddonPackService which has the correct `.addon32`.

**Luma**
- Fixed a crash when clicking "Install Luma" on a game where Luma was originally installed via drag-drop. These games have no download URL, so RHI now shows "Drop a Luma archive onto the card to reinstall." instead of crashing.

### Manifest Updates

- Fixed Engine.ini being written to the wrong folder for Clive Barker's Hellraiser: Revival Demo (`Hellraiser` instead of `Hellraiser_Demo`).

## v2.7.4

### Bug Fixes

- Fixed `DLSS5_Feed.fx` not deploying when the shader staging file had been deleted — RHI now re-extracts it from the cached Feeder zip automatically. Stale registration entries that were blocking re-extraction are also cleared on startup.

### Manifest Updates

- Added engine hint for Mount & Blade II: Bannerlord (Daroya Engine).

## v2.7.3

### New

- UE-Extended games now show a status icon next to the addon name — a green ✓ for mods marked complete, and 🔨 for mods still in progress.
- You can now select individual files from your Custom Shaders folder in the shader picker. Files from `%LocalAppData%\RHI\reshade\Custom\Shaders\` and `\Textures\` appear as a "Custom Shaders" section between Recommended and Extra packs, grouped by subfolder. Tick or untick individual files to control exactly what gets deployed. An "Open Custom Folder" button in the Profiles panel opens the folder directly.
- DXVK has moved to the Extras section, under a new "API Upgrades" sub-header. The install button is always available on eligible games (DX8/9/10). Variant selection (Lilium HDR by default, Development, Stable) and the Lilium preset are now in the DXVK cog alongside the existing present method settings.

### Neural Rendering

- Feeder and Bridge version selection — you can now pin a specific release version of the Feeder or Bridge addon instead of always using the latest. The dropdown shows the full release history (28+ versions including betas).
- ShortFuse (DLSS Tool) is now available on all 64-bit games except OpenGL — previously it only showed on games with native DLSS.
- Fixed Feeder installing the wrong dgVoodoo2 file on 64-bit DX9 games — the 32-bit version was always used, so dgVoodoo2 did nothing and the shader failed to compile. Reinstall Feeder on any affected game to fix it.
- Fixed global shaders not being removed from the game folder immediately when Feeder is installed.
- Fixed `DLSS5_Feed.fx` not deploying to the game folder on install.
- Fixed the Neural Rendering panel not building on some sessions.

### Game Detection

- Unity games now correctly report their API based on Unity's own configuration file, rather than PE import scanning (which reads the Unity player DLL and sees every API). This fixes games like Caves of Qud showing DX12 instead of their actual runtime API.
- Games with a trademark symbol in their name (®, ™) now correctly match against RHI database entries — Borderlands® 4 and similar were not being found.
- Unreal Legacy (UE1/2/3) games that have a DX11 compatibility shim in their imports now correctly show DX9 as their primary API.
- PCGamingWiki API detection now reads DX9, DX10, Vulkan, and OpenGL in addition to DX11/DX12. Games where PE scanning returns no result will now use PCGW data as the source of truth.

### Bug Fixes

**Crashes and freezes**
- Fixed intermittent UI freezes affecting installs, Nexus sign-in, drag-drop, Update All, Luma installs, and app launch with `--launch`.
- Fixed a slow memory and connection leak that built up over a long session.
- Fixed a leak where event handlers accumulated every time a game card was opened.

**Luma**
- Fixed Luma uninstall removing the shader folder even when ReShade was still installed — shaders are now kept and redeployed.
- Fixed Luma uninstall leaving a `reshade-shaders-original` folder behind.
- Fixed Luma uninstall leaving `reshade.ini` in a Luma-configured state — a fresh copy is now deployed with your hotkeys and settings intact.
- Fixed Luma uninstall leaving `nvngx_dlss.dll` behind.
- Fixed Luma mods on Nexus showing "Update Available" repeatedly — this was a false positive from comparing page edit timestamps rather than actual file releases.

**Game Pass**
- Fixed ReShade being lost after a Game Pass game updates — Windows replaces the install folder with a new versioned path on update. RHI now detects this and reinstalls ReShade automatically on the next launch.

**Other**
- Fixed PCGamingWiki links never appearing on game cards.
- Fixed the render scale input box keeping keyboard focus after pressing Enter.
- Fixed occasional incorrect DLSS scan counts when multiple games were scanned at the same time.
- Fixed file cleanup silently stopping partway through if a file was locked by another process.
- Window position and size are now saved whenever you finish moving or resizing the window, not only on a clean close — so your layout is preserved even if RHI is force-closed or restarted by an update.
- The version number in the status bar is now clickable and checks for app updates.

### Manifest Updates

- Added "Banishers: Ghosts of New Eden - The Wanderer Set DLC" to blacklist — was being incorrectly detected as a game.
- Removed Elden Ring and Elden Ring: Nightreign from the external-only list — both mods now have direct download links in RHI.
- Added engine hint for Insurgency: Sandstorm.
- Added DX9 API override for Outlast and Outlast 2 — both were showing DX11 due to a Unreal Legacy PE import shim.
- Updated engine hint for MGS4 and Peace Walker (Master Collection) to KojiPro Engine.

### Diagnostic Logging

This build includes enhanced session logging to help track down a UI freeze that occurs intermittently. Every major UI rendering operation logs timing and state to the session log. If the app freezes, close it and share the log from `%LocalAppData%\RHI\Logs\` — it will help narrow down the cause.

## v2.7.2

### New

- **RHI Database is now the default mod data source** — RHI now uses its own community database instead of scraping the RenoDX wiki. The database is easier to maintain, more reliable, and gives RHI full control over the data without depending on third-party infrastructure. There is also a security benefit: the RenoDX wiki is publicly editable, and with RenoDX's growing userbase and by extension RHI's there is a real risk that someone could upload a malicious file disguised as a legitimate HDR mod — RHI would have no way to prevent it from being delivered to users. The RHI database is controlled and reviewed before any changes go live. Big thanks to Scrungus for the work transferring all wiki mods and details across to the new database. You can still switch back to the RenoDX Wiki scraper in Settings if needed.

### Bug Fixes

- Fixed UI freezing when navigating between games — RHI was doing filesystem I/O (directory scans for the AppData button) on the UI thread on every card selection. This is now pre-computed in the background at startup and cached per game.
- Fixed UI becoming permanently unresponsive after clicking Install on Luma (and potentially other components) — shader pack settings read/write operations were using a synchronous lock that could block the UI thread when background download tasks held the lock concurrently.
- Fixed DXVK uninstall blocking the UI thread during the ReShade mode switch that follows it.
- Fixed the shader pack picker briefly freezing the UI when opened during an active shader pack download.
- Fixed Settings page driver combo changes (Shader Cache, G-Sync, FPS Limit, ReBAR, VSync, Power Mode, etc.) causing brief UI hitches — all NVAPI profile writes are now dispatched to a background thread.
- Fixed per-game NVIDIA driver setting combos (VSync, Low Latency, Smooth Motion, Power Mode, G-Sync, ReBAR) in the Game Overrides panel causing brief UI hitches on every change.
- Fixed DLSS preset combos, render scale, and driver override toggles in the NVIDIA Profile section causing brief UI hitches on every change.
- Fixed RTX HDR toggle and Configure RTX HDR apply button blocking the UI thread on NVAPI writes.
- Fixed MFG dialog (FG Mode, Generation Factor, Target FPS) blocking the UI thread on NVAPI writes.
- Fixed drag-dropping a `.addon` file (some Luma mods use this extension) showing "No Addon Found" — `.addon` files are now accepted alongside `.addon64` and `.addon32`. Luma-named addon files are now correctly routed through the Luma install flow (with ReShade deploy, dgVoodoo2, shaders, etc.) instead of the RenoDX addon flow. The install picker now shows "🌙 Install Luma Addon" and uses fuzzy filename matching to pre-select the correct game.
- Fixed ReShade installing as `dxgi.dll` on Borderlands 2 and Borderlands: The Pre-Sequel — these are DX9 games that should use `d3d9.dll`. The `dxgi.dll` override was intended for Luma+dgVoodoo installs but was incorrectly applied to plain ReShade installs as well.
- Fixed ReShade remaining as `dxgi.dll` after uninstalling Luma on DX9+dgVoodoo games — it now reinstalls automatically with the correct `d3d9.dll` filename.
- Fixed dgVoodoo2 not deploying for DX9 games when installing DLSS5 Feeder — it was incorrectly gated on the Luma dgVoodoo manifest list, which only covers Luma-specific games. dgVoodoo2 is now deployed for all DX9 Feeder installs.
- Fixed DLSS5 Feeder installing ReShade as `d3d9.dll` on DX9 games — dgVoodoo2 owns `d3d9.dll` on those games, so ReShade must be `dxgi.dll`. Existing wrong installs are corrected automatically on re-install.
- Fixed background scan renaming ReShade from `dxgi.dll` back to `ReShade32.dll` on DX9+dgVoodoo Feeder games — the reconciliation logic now correctly skips games where dgVoodoo2 is active.
- Fixed auto-update installing ReShade as `d3d9.dll` on DX9+dgVoodoo Feeder games — same fix as above applied to the Update All ReShade path.

### Manifest Updates

- Updated UltraShade (formerly Ultra ReShade by Ultra+) to the new repo URL and display name.

## v2.7.1

### New

- **Export Game Data** — new button in Settings next to Copy Logs. Gathers your game library data (graphics API, exe paths, engine, store IDs) and copies a zip to clipboard. Paste into Discord to share with the community — submissions help RHI detect APIs and install paths correctly for more games.
- **GitHub API token support** — if you're hitting rate limits (OptiScaler NR staging not available, version checks not completing), create `%LocalAppData%\RHI\github_api.txt` and paste a GitHub personal access token on a single line. No scopes needed — a free token for public repos takes about 30 seconds to generate at github.com/settings/tokens. Raises the limit from 60 to 5000 API calls per hour.
- **Nexus Mods support for Luma** — Luma mods hosted on Nexus Mods (e.g. Mass Effect, Medal of Honor: Airborne, Borderlands 2) now show a "Get on Nexus Mods" button that takes you directly to the download page. Mods with both a GitHub and Nexus link (e.g. Prey, BioShock Remastered) now show both options. Full one-click Nexus install is wired but pending Nexus API approval.
- **dgVoodoo2 auto-detection** — RHI now automatically detects when a Luma mod requires dgVoodoo2 (for DX9 games like Mass Effect, Borderlands 2, Medal of Honor: Airborne) by reading the Luma wiki's Special Notes column, including which specific dgVoodoo2 version the mod recommends. No longer relies on a hardcoded list.

### Changes

- **PCGamingWiki API detection** — RHI now uses PCGamingWiki in the background to verify DirectX versions for games it can't scan directly (Xbox/Game Pass titles, access-denied paths). Halo Infinite, Resonance, and similar titles that previously showed no API badge now correctly show DX12.
- **PCGamingWiki config path detection** — RHI now scrapes the config file location from PCGamingWiki and uses it to place Engine.ini in the correct folder. Fixes UE-Extended installs for games that haven't been launched yet, where the config folder doesn't exist yet and RHI previously had to guess the project name.
- **Neural Rendering: Feeder and Bridge now support addon version pinning** — the Addon Version dropdown is now active for all four NR methods.
- **OptiScaler cog Upscaler API defaults to the game's detected API** — opens on DX12 for DX12 games instead of always defaulting to DX11.
- **More reliable OptiScaler and Neural Rendering install records** — RHI now writes a `rhi_install.txt` file to the game folder on every OptiScaler and Neural Rendering install, recording the exact version, variant, and file list that was deployed. This is used on the next launch to show the correct version (fixes nightly builds reverting to stable version numbers on restart), and on uninstall to know exactly which files to clean up regardless of whether the staging folder has since been updated.

### Bug Fixes

- Fixed OptiScaler uninstall leaving DLSS files behind when a NR method (DLSS5 Tool, ShortFuse, Feeder) was also installed — RHI now tracks which component owns each shared file and only removes a file when the last component that deployed it is uninstalled.
- Fixed `nvngx_dlss*.dll` files left in the game root (e.g. Mortal Shell II) after uninstalling DLSS5 Tool, when the game's actual DLSS lived in a plugin subfolder.
- Fixed OptiScaler DLL naming override not correctly tracking the renamed DLL, causing uninstall to leave files behind.
- Fixed MFG Ada Unlock being reinstalled on every Refresh after removing it via the Extras section.
- Fixed batch DLSS/Streamline deploy getting stuck when a game's install folder no longer exists.
- Fixed DLSS5 DX11 Bridge and MFG Ada Unlock re-downloading on every launch.
- Fixed shader pack folder occasionally being renamed to `reshade-shaders-original` during Refresh.
- Fixed `renodx-dlss5.addon64` reappearing in the addon picker after removing Neural Rendering.
- Fixed RHI database (rhi-repo) changes not picking up after a standard Refresh — previously required a full restart.
- Fixed the detail panel not refreshing for the currently selected game after a Refresh.
- Fixed UE-Extended game notes from the rhi-repo database not appearing in the RenoDX info dialog.
- Fixed pressing Backspace in the ReShade screenshot hotkey box being recorded as a hotkey — Backspace now clears the shortcut instead (matching ReShade's own behaviour). Thanks to @tzachbon for the contribution.
- Fixed "Apply to All Games" in Screenshots & Hotkeys doing nothing when the screenshot path is blank — hotkeys and effect list style now apply regardless. Thanks to @tzachbon for the contribution.
- Fixed UI freezing for a few seconds during OptiScaler downloads — progress and status message updates no longer trigger a full detail panel rebuild. Thanks to @Nypheena for the contribution.
- Fixed an empty `reshade-shaders-original` folder being created on clean ReShade installs — on a fresh game folder with no prior `reshade-shaders`, RHI was accidentally creating the folder and immediately renaming it as a backup. On uninstall this empty folder would be restored as `reshade-shaders`, leaving just the management marker with no shaders.
- Fixed Luma installs via drag-drop or the downloads watcher missing several post-install steps — ReShade, DLSS, dgVoodoo2, Engine.ini keys, and launch arguments are now all applied correctly regardless of how the Luma archive is installed.
- Fixed ReShade being deployed as `d3d9.dll` on DX9 games when dgVoodoo2 is also being installed — dgVoodoo2 needs `d3d9.dll` to intercept the game's DX9 calls, so ReShade now correctly installs as `dxgi.dll` instead, hooking dgVoodoo2's DX11 output.

### Manifest Updates

- Fixed Engine.ini being written to the wrong AppData folder for **Solasta 2** (was using the `Brimstone` exe subfolder name instead of the game name).
- Added **ReShade Screenshot Discord Fix** to the addon picker — strips the cICP colour chunk from HDR screenshots so Discord previews them correctly instead of showing washed-out colours.
- Kingdom Come: Deliverance II added to the 64-bit override list.
- Added **Ultra ReShade by Ultra+** to the shader picker — a single-shader "poor man's DLSS5" effect with bloom, contrast, haze/dehaze and saturation.
- Five Hearts Under One Roof added to the 64-bit override list.
- Mass Effect (2007) install path corrected to the `Binaries` subfolder.
- 007 First Light install path corrected to the `Retail` subfolder.

---

## v2.7.0

### New

- **OptiScaler DLSS NR variant** — new third option in the OptiScaler version picker alongside Stable and Nightly. Uses a community fork with DLSS 5 Neural Rendering built in. Same features as Nightly (Streamline, FG settings, presets, etc.) plus a new Neural Rendering Settings section in the cog to tune NR behaviour without touching config files. Switch between variants in the OptiScaler cog in the Extras section.
- **DLSS5 Feeder on 32-bit DX9 games** — the DLSS5 Feeder method in Neural Rendering now fully supports 32-bit DX9 games (Borderlands 2, The Witcher 2, and much more). RHI handles all the setup automatically — still one click.
- **Luma support for DX9 games** — Borderlands 2, Borderlands: The Pre-Sequel, The Witcher 2, Medal of Honor: Airborne, and Vanquish now work with Luma. RHI automatically handles the DX9 compatibility layer alongside the Luma install. Still one click.
- **Neural Rendering addon version picker** — the Neural Rendering section now has an Addon Version dropdown. You can pin a game to a specific version of DLSS5 Tool or DLSS Tool (ShortFuse) before installing — useful if a newer release causes issues with a particular game. Defaults to Latest and auto-updates as normal. The picker greys out when Neural Rendering is already installed; uninstall first to switch.
- **ReShade HDR Metadata** — new addon in the picker. Writes HDR metadata into the swapchain alongside ReShade, fixing washed-out or badly tone-mapped HDR output on TVs and monitors that rely on it to calibrate their HDR pipeline. Works with any DX11/DX12 game running ReShade. No configuration needed.

### Bug Fixes

- Fixed Lilium HDR Shaders (and other shader packs) not picking up new releases — updates were silently skipped if the pack was already on disk, even when a newer version was available.
- Fixed MFG Ada Unlock install button being permanently greyed out on fresh installs — it now downloads on demand when you click Install.
- Fixed games with manifest install path overrides (e.g. The Witcher 2) showing the wrong install path and missing mod status on first launch.
- Fixed ReBAR Size Limit writing and reading incorrect values — values set in RHI now show correctly in NVPI, and values set in NVPI are correctly read back by RHI.
- Fixed Output Colour Settings applying to the wrong monitor on multi-monitor setups.

---

## v2.6.9

### New

- **RTX 40 MFG Unlock v1.3** — updated to the new standalone format. No longer requires ASI Loader — it's a single DLL that you deploy under any proxy name the game loads (version.dll, dinput8.dll, etc.). RHI shows a name picker on install, and automatically cleans up any old ASI-based install on first launch.
- **20/30 FG Unlock** — new entry in the MFG Unlocks section. Brings DLSS Frame Generation to RTX 20 and 30 series GPUs (D3D12 games only, no ReShade or ASI Loader required). Pick your GPU generation (RTX 30 or RTX 20) in the cog before installing — RHI handles the rest and keeps it updated automatically.
- **Resolution & Colour Control** — automatically switch to a target resolution when a game launches and restore it on exit. Also includes Output Colour Settings to control colour depth and HDR dynamic range per-display, without touching NVIDIA Control Panel.
- **Standalone DLSS Enabler** — new row in the Extras section. Installs DLSS Enabler as a proxy DLL directly into any game folder, independent of OptiScaler. Updates automatically.
- **MFG Ada Unlock** — new row in the Extras section. Unlocks DLSS Multi Frame Generation (3x/4x+) on RTX 40-series GPUs. Requires ReShade. Mutually exclusive with RTX 40 MFG Unlock.

### Changes

- Changing a DLSS preset, render scale, or driver override in the NVIDIA Profile Overrides section no longer flashes or rebuilds the panel — the value is written immediately and the combo stays exactly as you set it.
- Extras section install buttons (ASI Loader, RTX 40 MFG, DLSS Enabler) now show the same blue installed style as the Components section when installed.
- Extras section is now split into groups with separators: ASI Loader at the top, MFG Unlocks (RTX 40 MFG, MFG Ada Unlock, 20/30 FG Unlock), and Other (OptiScaler, DLSS Enabler).
- Neural Rendering: added a note below the NR Cost Scaler toggle when the ShortFuse method is selected, explaining that Cost Scaler is now built into the addon.

### Maintenance

- RHI now tracks every DLL it deploys into game folders using a sentinel file. If the game already had a file at that location, the original is backed up and restored on uninstall. If there was nothing there, a 0-byte marker is written so RHI knows to clean up cleanly. This prevents game-original DLLs from being lost after uninstall, and fixes orphaned leftover files. Covers OptiScaler, DLSS version swaps, RE Framework, and Luma.
- Added internal RenoDX database service that fetches mod and UE-Extended configuration data from the RHI repository. Includes a dev-only "RenoDX Data Source" setting (Wiki Only / DB Only / Hybrid) for testing and validation ahead of a full transition away from wiki scraping.

### Bug Fixes

- Fixed DLSS Fix writing the wrong Streamline path in `reshade.ini` — it was pointing to the wrong file, which caused DLSS Fix to fail to hook Streamline correctly.
- Fixed DLSS Fix config not being written at all when Streamline files were added to a game after RHI had already scanned it (e.g. from a game update or another component install in the same session).
- Fixed the NR Cost Scaler toggle staying greyed out for an entire session after a fresh RHI install — it downloads in the background at startup but the toggle wasn't updating to reflect it, requiring an install+uninstall workaround to un-grey it.
- Fixed ASI Loader leaving its INI file behind on uninstall (e.g. uninstalling `winmm.dll` now also removes `winmm.ini`).
- Fixed a crash when clicking "Apply Peak Nits to All" or "Apply to All Games" in Settings when a game's folder no longer exists on disk.
- Fixed Admin Mode not being detected on certain system configurations — RHI now uses a more reliable check that correctly handles accounts with full admin rights even when the standard elevation check returns false.
- Fixed the Neural Rendering section showing ReShade as not installed immediately after installing it — you had to navigate away and back to see the correct status.
- Fixed RE Framework showing a stale build number on the card after an update — the version now syncs correctly on the next update check.
- Fixed NVIDIA Profile Overrides showing Default/Off on every launch until a manual Refresh — caused by a startup timing issue where profile reads would fail silently before NVAPI finished initialising.

### Manifest Updates

- Onimusha: Way of the Sword: added ultrawide fix link.
- Red Dead Redemption 2: matched to the RenoDX wiki entry (Vulkan mod).

---

## v2.6.8

### Bug Fixes

- Fixed the NVIDIA Profile Overrides section not applying preset and render scale changes — a stale background scan callback was overwriting the panel after a user change, discarding the new values.
- Fixed the driver settings section (VSync, ReBAR, Smooth Motion, etc.) not appearing after a Refresh.
- Fixed DLSS presets and render scale showing Default/Off instead of the actual driver values — reads now go directly to the live driver state instead of a stale in-memory cache.

### Manifest Updates

- Added DLSS SR, RR, and FG version 310.9.1.
- Added Streamline 2.14.1.

---

## v2.6.7

### Changes

- ReShade uninstall now preserves `reshade.log` in the game folder.
- ReShade config files are now deployed to game folders as `ReShade.ini` instead of `reshade.ini`.
- Neural Rendering DLL selection simplified to 310.8.2 — ShortFuse's modified build with support for all RTX GPUs (20/30/40/50 series).
- Added tooltips to the DLSS SR, RR, FG, and Streamline version dropdowns explaining that selecting a version copies it into the game folder, what Default and Custom do, and how NVIDIA Override works.

### Bug Fixes

- Fixed Custom render scale in DLSS & Streamline Defaults — selecting "Custom" now shows a text box so you can type in a specific percentage (33–100%).
- Fixed an intermittent UI freeze where the window would stay active (moveable, minimisable) but all buttons and controls stopped responding. This could happen when opening cogs, install dialogs, or other popups while a background dialog was already showing. Affects the Luma Settings cog, ASI Loader cog, ShortFuse settings, RTX 40 MFG cog, and install warning prompts.
- Fixed a freeze that could occur when an app update was found while the "Checking for updates…" progress dialog was open — the update dialog would silently block for up to 10 seconds.
- Fixed a brief freeze when RHI updated the taskbar jump list after launching a game or changing the Recent Games setting — the update now runs in the background.
- Fixed the Batch Deploy DLSS dialog occasionally leaving a ghost overlay that blocked all input after finishing quickly.
- Fixed a flicker where the entire Overrides panel disappeared and rebuilt itself when changing a DLSS version, preset, render scale, or driver override — now only the NVIDIA Profile section refreshes.
- Fixed a freeze that could occur when changing a DLSS version and clicking a section header at the same time.
- Fixed the NVIDIA Profile Overrides section briefly going blank when selecting a game or installing OptiScaler — the section now shows immediately using cached values and updates silently in the background.
- Fixed changing the Vulkan ReShade channel (Stable/Nightly/Custom) blocking the UI for up to 10 seconds while copying files to `C:\ProgramData\ReShade\`.
- Fixed the OptiScaler cog potentially rebuilding off the UI thread when switching between Stable and Nightly variants, or after applying a preset — could cause a freeze in certain timing conditions.
- Fixed OptiScaler install and uninstall progress not showing in the Extras section — the progress bar and status message now appear directly below the OptiScaler row where they belong. *(Thanks Sapphire)*
- Fixed installing or removing ASI Loader and RTX 40 MFG Unlock resetting the Extras panel scroll position.
- Fixed the drop helper window appearing as a separate entry in the taskbar and Alt+Tab switcher. *(Thanks Owen)*
- Fixed an intermittent UI freeze when rapidly clicking through games — the NVIDIA Profile section's background scans now run at low priority so they can't block pointer input, and the DLSS/driver rows are rebuilt atomically instead of element-by-element.

### Manifest Updates

- Grand Theft Auto V Enhanced: added a ReShade install warning about the DirectStorage incompatibility that causes "Unable to save configuration" errors, with a link to the DirectStorageFix and a note to use an older ReShade version as an alternative.
- Satisfactory: added Frame Generation setup instructions — the Engine.ini keys needed to enable DLSS FG in Satisfactory are now shown in the ReShade info button.

---

## v2.6.6

### Bug Fixes

- Fixed DLL naming override toggle becoming unresponsive after being toggled — any in-progress drag state is now cleared when the overrides panel rebuilds, and the toggle is always re-enabled via a `finally` block even if file operations throw.
- Fixed Recent Games Off setting not hiding games from the system tray right-click menu — all call sites now pass an empty list when the setting is off.
- Fixed Recent Games Off setting not clearing the taskbar jump list — jump list now uses `ICustomDestinationList` instead of `SHAddToRecentDocs`, giving RHI full control to clear it when the setting is toggled off.
- Fixed reinstalling ASI Loader with a different DLL name leaving the old DLL behind — the previous install is now cleaned up (and any Hooked backup restored) before deploying under the new name.
- Fixed ShortFuse DLSS Tool download failing with "file in use" when both DLSS5 variants download concurrently — each variant now uses its own temp filename.
- Fixed ShortFuse DLSS Tool zip extraction failing when the addon file inside the zip doesn't match the expected exact filename — falls back to any `.addon64` entry in the zip.
- Fixed OptiScaler install/uninstall status messages appearing in the Components section — suppressed there since OptiScaler is in the Extras section.

---

## v2.6.5

### Bug Fixes

- Fixed OptiScaler install and uninstall not refreshing the Extras section — the installed/uninstalled state now updates immediately without needing a manual refresh.
- Fixed DLL naming override toggle requiring a refresh to interact with after enabling or disabling — the overrides panel now rebuilds immediately after the toggle operation completes.
- Fixed RTX 40 MFG Unlock not writing the UAL ini file (`version.ini`, `dinput8.ini`, etc.) on install — without it, UAL didn't know to load `RTX40MFG.asi` and ReShade would stop working. RHI now writes the required `[GlobalSets]` keys to the matching UAL proxy ini file automatically.

---

## v2.6.4

### Changes

- DLSS Super Resolution, Ray Reconstruction, and Frame Generation version combos now include **NVIDIA Override** as a selectable option. Choosing it writes the driver's "Latest DLL" flag to the game's NVIDIA profile, equivalent to enabling "DLSS — Enable DLL Override" in Profile Inspector. Selecting any other version or clicking Restore DLSS/SL clears the override. NVIDIA Override is also available as a default in Configure Defaults (applies via Quick Apply) and as a selectable option in Batch Deploy.
- Added support for per-game custom Engine.ini files, hosted in the rhi-repo `engine-files/` folder and referenced by game name in the manifest. When set, RHI fetches and merges only the keys in that file instead of the standard HDR key set — allowing precise control over what gets written for games where the full set causes issues.

### Bug Fixes

- Fixed NR Cost Scaler and RTX 40 MFG Unlock not detecting new releases mid-session — Check for Update and the 4-hour timer now bypass the ETag cache and always fetch fresh release data.
- Fixed NR Cost Scaler and RTX 40 MFG Unlock not auto-deploying updated files to game folders after a new version is staged.

### Manifest Updates

- Black Myth: Wukong — custom Engine.ini file applied on UE-Extended install/update (writes only `r.HDR.EnableHDROutput=1` instead of the standard key set). Standard HDR and LUT controls in the UE-Extended cog are disabled for this game.

---

## v2.6.3

### New

- RTX 40 MFG Unlock added to the Extras section — enables DLSS Multi Frame Generation multipliers beyond 2x (up to 6x) on RTX 40 Series GPUs for games with Streamline FG support. Requires ASI Loader and ReShade installed first.
- DLSS NR Cost Scaler added to the Neural Rendering section — proxy for nvngx_dlssnr.dll that runs the neural model at reduced resolution (default 75%) for significant GPU savings while preserving native-resolution detail. Toggle on before installing an NR method to deploy it in one click.

### Changes

- OptiScaler moved from the Components section to the Extras section, alongside ASI Loader.
- RenoDX cog Compatibility Settings: Upgrade_ prefix stripped from format labels for readability (e.g. `R10G10B10A2_UNORM` instead of `Upgrade_R10G10B10A2_UNORM`).
- RenoDX cog dialog widened so Compatibility Settings labels no longer truncate.
- Installing a Neural Rendering method now automatically removes conflicting global addons (DLSS5 Tool, DLSS Tool (ShortFuse)) from the global set and cleans up their files immediately.
- Neural Rendering auto-select now defaults to ShortFuse (was DLSS5 Tool) for DX12 games with native DLSS.
- RTX 40 MFG Unlock and MFG Ada Unlock are mutually exclusive — installing one blocks the other.
- DLSS/Streamline version combo now shows `Default (x.x.x)` as a separate top entry rather than marking a version in the list — you can now select any version including the original without triggering a restore.
- Streamline version is now read from `sl.common.dll` instead of `sl.interposer.dll`.
- "ReShade Addons" renamed to "Global Addons" in the Shaders/Addons dropdown.
- Clicking "Select" in the per-game shader picker while already on Select now re-opens the picker (same behaviour as the addon picker).

### Bug Fixes

- Fixed NR Cost Scaler and RTX 40 MFG Unlock services not respecting the session-wide GitHub API rate limit flag — they now go through the shared ETag cache.
- Fixed RenoDX update check HEAD requests hanging the UI for up to 100 seconds when offline or rate-limited — now times out after 10 seconds.
- Fixed `renodx-dlss.addon64` not being removed when switching per-game addons to Off on games that ship with `nvngx_dlssnr.dll` natively (e.g. Cyberpunk 2077) — the stale-removal guard now correctly distinguishes RHI-placed NR DLLs from game-native ones.
- Fixed Neural Rendering method auto-select inferring DLSS5 Tool for games that have a backed-up NR DLL but no active install.

### Known Limitations

- DLSS5 Feeder: 32-bit game support not yet implemented.

### Manifest Updates

- METAL GEAR SOLID 4: Guns of the Patriots - Master Collection Version linked to Luma wiki entry.
- METAL GEAR SOLID 4: Guns of the Patriots — install warning added: switch to DX11 before installing Luma.
- Eternal Strands — UE-Extended compat entry added (HDR keys skipped, LUT only) + INI overrides.

---

## v2.6.2

### Changes

- Switching the Neural Rendering method now automatically removes any components installed by the previous method, giving a clean slate before installing the new one.
- ShortFuse ASI auto-config (ReShade rename + UAL install) is now opt-in rather than enabled by default.
- Detail view is now the default layout. All users are switched to it once on first launch of this version.

### Bug Fixes

- Fixed switching away from DLSS5 Feeder not removing the shaders it deployed (DLSS5_Feed.fx, lumenite_Kernel.fx).

---

## v2.6.1

### Changes

- Neural Rendering auto-select now defaults to ShortFuse (was DLSS5 Tool) for DX12 games with native DLSS.
- ReShade Settings cog: Overlay Key and Screenshot Key fields are now side by side.

### Bug Fixes

- Fixed UI hang when rapidly clicking through the game list — all synchronous NVAPI driver profile reads (DLSS presets, driver overrides, VSync/ReBAR/Smooth Motion) are now fetched off the UI thread.
- Fixed UI hang when rapidly changing DLSS/Streamline version dropdowns.
- Fixed toggling the DLL naming overrides switch hanging the UI.
- Fixed games using the D3D12 Agility SDK (e.g. Onimusha: Way of the Sword) being detected as DX11.
- Fixed Neural Rendering method incorrectly defaulting to DLSS5 Tool for games that have a backed-up NR DLL but nothing actively installed.
- Fixed DLSS5 Feeder deploying a 0-byte nvngx_dlss.dll when the cached file was unavailable.

### Manifest Updates

- Onimusha: Way of the Sword and PRAGMATA forced to DX12 detection.
- RoboCop: Rogue City — Unfinished Business Engine.ini config path corrected.

---

## v2.6.0

### New

- Detail view sections (Components, Game Overrides, Neural Rendering, Nvidia Profile Overrides, Management) are now collapsible. Click the section heading to toggle it open or closed. Collapsed state persists across restarts.
- Detail view sections can be reordered by dragging the ≡ handle on the left of each section header. Order persists across restarts.
- New Extras section in detail view. Contains Ultimate ASI Loader — install the UAL proxy DLL into any game folder to enable .asi plugin loading. Choose from the full list of supported DLL names (bitness-filtered, with Recommended badges and conflict warnings). Keeps itself up to date automatically. Hooked chaining handled automatically when the chosen DLL name is already in use by a game file.
- ShortFuse DLSS Tool now auto-configures ReShade for FrameGen on install: renames ReShade to Reshade64.asi, installs ASI Loader automatically (winmm → version → dinput8 priority), and writes HookStreamline=1 and HookDirectX=1 to reshade.ini. Controlled via the ⚙ cog next to the Neural Rendering install button — enabled by default, can be turned off per-game.

### Changes

- RenoDX renamed to RenoDX HDR in the detail view component list.
- Version number now shown next to MFG Ada Unlock, DLSS5 Feeder, and DX11 Bridge in the addon panel (same as DLSS5 Tool).
- ASI Loader status now appears in the ShortFuse Neural Rendering status line alongside ReShade and DLSS versions.

### Bug Fixes

- Fixed ShortFuse DLSS Tool addon (renodx-dlss.addon64) being removed as stale on every launch and Refresh for games where it was installed via the Neural Rendering section.
- Fixed Nvidia Profile Overrides section showing stale DLSS versions after removing a Neural Rendering method — now refreshes immediately without needing a manual Refresh.

### Manifest Updates

- Baldur's Gate 3 forced to 64-bit detection.
- Hogwarts Legacy linked to Marat's UE-Extended addon.

---

## v2.5.9

### Bug Fixes

- Fixed DLSS5 Feeder refresh wiping lumenite shader files — `SyncGameFolder` was deleting all managed shaders then only redeploying DLSS5_Feed.fx, losing lumenite_Kernel.fx. Fixed by persisting pack-level exclusions via SetExcludedFiles so refresh correctly deploys only the two needed files.
- Fixed MFG Ada Unlock, DLSS5 Feeder, and DX11 Bridge missing from the per-game addon picker.

---

## v2.5.8

### Changes

- Clicking the installed version number on a UE-Extended game now opens Marat's commit history for the UE-Extended addon.

### Bug Fixes

- Fixed OptiPatcher not deploying for NVIDIA users — it was incorrectly gated to AMD/Intel only.
- Fixed MFG Ada Unlock, DLSS5 Feeder, and DX11 Bridge disappearing from the global addon manager after being switched to API-based auto-updating.
- Fixed MFG Ada Unlock, DLSS5 Feeder, and DX11 Bridge not auto-updating — these addons use dynamic release filenames so RHI now resolves the download URL from the GitHub releases API rather than a hardcoded URL.
- Fixed addon update check running before the manifest was applied, causing manifest-driven addons to be silently skipped on every startup.
- Fixed normal Refresh not re-checking games previously confirmed as "no DLSS" — newly installed DLSS (e.g. a game update that adds frame generation) now shows up on a standard Refresh instead of requiring a Full Refresh., causing manifest-driven addons to be silently skipped on every startup.

---

## v2.5.7

### Bug Fixes

- Fixed DLSS5 Feeder failing to download for some users — the zip filename changes with each release so the hardcoded URL broke on updates. RHI now resolves the download URL dynamically from the GitHub releases API so Feeder auto-updates correctly going forward.
- Fixed DOF Fix install failing — the releases API was returning only the first 30 results by default, pushing DOF Fix releases off the page as the repo grew. Now uses per_page=100.

---

## v2.5.6

### Bug Fixes

- Fixed `renodx-dlss5.addon64` deployed by the Neural Rendering section being removed on the next Refresh — the addon cleanup pass was treating it as stale since it wasn't deployed through the standard addon system.

---

## v2.5.5


### New

- **Neural Rendering section** — a dedicated self-contained section in the game detail panel (between Game Overrides and NVIDIA Profile Overrides) for installing DLSS 5 Neural Rendering. No addon picker required. Method combo with four options:
  - **DLSS5 Tool** — for native DLSS games. Deploys `renodx-dlss5.addon64`, upgrades DLSS SR/RR/FG to latest, and deploys `nvngx_dlssnr.dll`.
  - **DLSS5 Tool + DX11 Bridge** — for DX11/Vulkan native-DLSS games. Same as above plus `dlss5-bridge.addon64` (always downloads latest).
  - **DLSS Tool (ShortFuse)** — alternative for any 64-bit native-DLSS game. Deploys the full DLSS SR/RR/FG/NR stack and Streamline via the sentinel pattern.
  - **DLSS5 Feeder** — default for games with no native DLSS (DX11, DX12, Vulkan, OpenGL, 32-bit). Deploys the Feeder addon, DLSS5 Tool as neural consumer, `nvngx_dlss.dll`, `nvngx_dlssnr.dll`, and the required shaders (`DLSS5_Feed.fx` + LumeniteFX motion vectors) automatically. Writes a `ReShadePreset.ini` with both techniques pre-enabled in the correct render order.
  - ReShade is installed automatically if not already present.
  - NR DLL version picker, per-file status indicators with versions, Install/Reinstall/Remove buttons, automatic method detection for existing installs, and descriptions with links for each method.

### Manifest Updates

- Added a note to Ori and the Blind Forest: Definitive Edition warning that the generic Unity mod may have visual issues and the named mod is deprecated.
- Added install path override for The Witcher 3: Wild Hunt - Complete Edition (`bin\x64_dx12`), engine hint (REDengine), and graphics API override (DX12).
- Fixed Outlast detecting as 32-bit and resolving to the wrong path — now forced 64-bit with `Binaries\Win64` path override and engine hint set to Unreal (Legacy).
- Fixed DLSS5 DX11 Bridge download URL — old repo was deleted; updated to `NIGos/dlss5-bridge` with correct filename `dlss5-bridge.addon64`.

---

## v2.5.4

### Changes

- Clicking "Check For Updates" now also triggers a silent auto-install pass immediately after the check completes, so any updates found are installed without needing a separate "Update All" click (when Automatic Updates is enabled).
- Renamed "Export Profiles" / "Import Profiles" buttons in Settings to "Backup Profiles" / "Restore Profiles" for clarity.
- ReBAR Enable now has three options: Auto (Default), Off, and On — reflecting the new driver setting (0x000BFA21). Previously only Off and On were available. Both the global Settings page and per-game overrides panel are updated.

### Bug Fixes

- Fixed `nvngx_dlssnr.dll` not being removed from the game folder when uninstalling DLSS5 Tool. RHI now uses a sentinel file to track whether it placed the DLL, so it only removes what it deployed.
- Fixed Automatic Updates setting reverting to Yes on restart when set to No.
- Fixed addon downloads aborting entirely when one URL (e.g. the 32-bit variant) returns a 404 — remaining URLs now continue independently.
- Fixed per-game addon selection being lost when switching the addon mode to Global and back.
- Fixed pre-selected addons not re-downloading on launch if their staging files were missing.

---

## v2.5.3

### Bug Fixes

- Fixed `RenoDX DLSS5.addon64` still being deployed to game folders after v2.5.2. Per-game addon selections stored in `settings.json` still referenced the old name (`RenoDX DLSS5`) — these are now migrated to `DLSS5 Tool` on load. This is separate from the global addon list and stale file fixes in v2.5.2.

---

## v2.5.2

### Bug Fixes

- Fixed `RenoDX DLSS5.addon64` being deployed to game folders on every launch due to a stale file left over from renaming the addon to DLSS5 Tool. RHI now removes it automatically on startup and cleans it up from all affected game folders, including per-game addon selections that still referenced the old name.
- Fixed DLSS5 Tool and DLSS Tool (ShortFuse) being deployed as `.addon32` on 32-bit games, causing a ReShade load error. Both addons now always deploy as `.addon64`.

---

## v2.5.1

### Bug Fixes

- Fixed DLSS5 Tool addon not deploying to game folders after being selected. The internal package name change from "RenoDX DLSS5" to "DLSS5 Tool" was not reflected in all deploy paths.
- Fixed stale `RenoDX DLSS5.addon64` file from the pre-rename version being re-deployed to games on every startup. RHI now removes it automatically on launch.
- Fixed co-deployed DLSS and Streamline files not being cleaned up when switching away from DLSS Tool (ShortFuse). Files RHI placed are now fully restored or removed on deselect.
- Fixed mutual exclusivity between DLSS5 Tool and DLSS Tool (ShortFuse) — selecting one now greys out the other in the addon picker.

---

## v2.5.0

### New

- Added a search bar to the shader pack picker — filter by pack name or individual shader filename.
- **DLSS Tool (ShortFuse)** — ShortFuse's DLSS5 addon is now in the addon picker as a second option alongside DLSS5 Tool. Supports DX12, DX11 and DX9 with HDR scaling. On install, RHI automatically downloads and deploys the newest DLSS SR, RR, FG, NR and Streamline files to the game folder. Supports RTX 20-50 Series. Still WIP — fall back to DLSS5 Tool if you have issues.
- **Updated nvngx_dlssnr.dll** to ShortFuse's latest build, now supporting RTX 20, 30, 40 and 50 Series GPUs with identical performance to the original NVIDIA build on RTX 50 Series.

### Changes

- Moved the Neural Rendering column to the far right of the Nvidia Profile section, after Streamline.
- Renamed RenoDX DLSS5 addon to DLSS5 Tool. The current version is now shown next to the name in the addon picker.

---

## v2.4.9

### New

- **nvngx_dlssnr.dll 310.8.SF** — a modified Neural Rendering DLL by ShortFuse that extends support to RTX 20, 30, 40 and 50 Series GPUs. This is now the default version RHI deploys. Shown as `310.8.1` in Windows Explorer, `310.8.SF` in RHI.

### Changes

- The Neural Rendering Deploy DLL button now also deploys `nvngx_dlss.dll` to the game folder alongside `nvngx_dlssnr.dll`. Any existing `nvngx_dlss.dll` is backed up as `.original` first.
- Added an MOTD button to the status bar next to Patch Notes — click it to re-read the current message at any time.

### Manifest Updates

- Added Reshade Motion Estimation by JakobPCoder to the shader pack library — dense real-time optical flow motion estimation.

---

## v2.4.8

### Bug Fixes

- Fixed "How to use" link not appearing in the per-game addon picker.
- Fixed `renodx-dlss5.addon64` triggering an install prompt when double-clicked or drag-dropped. It is managed by RHI internally and should only be installed via the addon picker or placed in the Custom Addons folder.

### Manifest Updates

- Added DLSS5 DX11 Bridge and DLSS5 Feeder to the addon picker — both enable DLSS 5 Neural Rendering in D3D11 games. Additional setup steps are required; the How To Use button on each addon links to the repo for instructions.
- Added DLSS5 Feeder companion shader to the shader pack library.
- Fixed Metal Gear Solid 4 (Master Collection) showing as Unreal Engine — now correctly shows MGS4 Engine.

---

## v2.4.7

### Bug Fixes

- Fixed the Neural Rendering column not showing `nvngx_dlssnr.dll` as installed after deploying it. It now updates immediately without needing a Refresh.
- The Neural Rendering column now clearly shows "Custom" when a custom DLL is active.

---

## v2.4.6

### Bug Fixes

- Fixed RenoDX DLSS5 not auto-updating to games when a new version is released. The addon now deploys the updated file directly from its own staging folder and no longer creates a redundant copy in the addons folder.

### Manifest Updates

- Added CubeLUT3Ddith by aron7awol to the shader pack library — Cube 3D LUT shader with dithering to reduce banding.

---

## v2.4.5

### Bug Fixes

- Fixed RenoDX DLSS5 not deploying to game folders after the addons staging folder was deleted. The addon now deploys directly from its own staging location.

---

## v2.4.4

### New

- **RenoDX DLSS5 addon** — `renodx-dlss5.addon64` is now a first-class addon in the per-game addon picker, listed above RenoDX Upgrade. Enable it per game from the Addons combo → Select. RHI downloads it automatically, keeps it updated silently alongside other components, and deploys `nvngx_dlssnr.dll` to the game folder alongside it if not already present. For 50 Series GPUs only.
