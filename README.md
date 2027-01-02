# RHI — ReShade HDR Installer

**HDR, ReShade, DLSS and NVIDIA driver settings for your whole PC game library, from one window.**

RHI finds your games on eight storefronts, then installs, updates and removes the mods that make them look and run better. One click per game, with everything backed up and reversible.

**[Download & Patch Notes](https://rankftw.github.io/RHI/download/)** · **[Detailed Guide](docs/DETAILED_GUIDE.md)** · **[Discord](https://discord.gg/ultraplace)** · **[Translate RHI](#translations)**

![RHI showcase cycling through the Spotlight, Tabs (Overview, Extras, Driver Settings) and Classic+ layouts](docs/images/rhi_showcase.gif)

> **Single-player only.** ReShade with addon support, OptiScaler, frame generation mods and DLSS/Streamline changes can trigger anti-cheat in online games. Uninstall them before playing multiplayer.

## Why RHI

- **HDR in a minute.** Pick a game and click Install on its HDR mod. RHI finds the right RenoDX or Luma mod, installs ReShade first under the right name and keeps both updated.
- **One-click Tune.** The **Tune** button sets a game up from a preset (ReShade, HDR mod, frame limiter, newest DLSS and its presets, driver settings) and **Untune** takes back only what it added.
- **No more tool juggling.** It replaces the ReShade installer, NVIDIA App / ShadowPlay, ShareX / Snipping Tool, DLSS Swapper, NVIDIA Profile Inspector and a folder of downloaded mods.
- **Safe to try.** RHI backs up what it replaces, warns before touching another tool's files, and removes cleanly. **Safe mode** starts a game without its mods, to see if one of them is causing a problem.
- **Per-game control.** Every setting can be set once for all games and changed for any one of them.
- **Always current.** New game support and fixes arrive through a remote manifest, without waiting for an app update.

---

## What it does

### HDR for every game

- **[RenoDX](https://github.com/clshortfuse/renodx)**: hundreds of game-specific HDR mods, matched automatically. Unreal Engine, Unity and Source engine games without their own mod get a generic one, set up for you.
- **[Luma Framework](https://github.com/Filoppi/Luma-Framework)**: named Luma mods (including ones shared on Discord), plus generic Luma for every Unreal Engine 4 game and other DX11 Unreal Engine games. Luma installs ReShade itself, and you can switch between the **Official (Filoppi)** and **Izueh (experimental)** repositories in Settings.
- **Nexus Mods downloads**: add your own Nexus Mods API key and Premium accounts can install RenoDX, Luma and supported Recommended Mods from Nexus inside RHI. Free accounts go straight to the file's download page.
- **RTX HDR and Windows Auto HDR**: switch either on per game and tune it without opening the NVIDIA App.
- **[DXVK + Lilium HDR](https://github.com/EndlesslyFlowering/dxvk)**: scRGB HDR for DX8 to DX11 games.
- **Available Mods**: one searchable list of every game with a RenoDX, Luma or Ultra+ mod.

### Gameplay recording, Instant Replay, RHI Pictures & HDR snipping

- **Replaces NVIDIA ShadowPlay / NVIDIA App, ShareX & Windows Snipping Tool** with zero game DLL injection (100% anti-cheat safe) and zero-copy GPU hardware encoding on **NVIDIA (NVENC)**, **AMD (AMF)** and **Intel (QSV)**.
- **Full game & desktop recording (`Alt + F9`)**: capture gameplay or your entire desktop to MP4 with native **10-bit HDR10 (HEVC / AV1)**, tonemapped SDR or SDR-only, **Limited / Full** colour range, **AAC (128 / 192 kbps)** or **Lossless FLAC** audio, **Stereo downmix** or native **5.1 / 7.1 surround**, an optional separate microphone track, and a **Max file size** cap (presets like 99 MB for Discord, or any **Custom** MB limit).
- **Instant Replay & `Alt + Z` in-game menu**: keep the last 15 s – 5 min rolling in RAM (zero SSD wear), save highlights with `Alt + F10`, toggle Replay on/off with `Shift + Alt + F10`, auto-arm only in games (including games launched outside RHI), open the live **Recording** flyout with **`Alt + Z`**, and show optional ShadowPlay-style corner status dots.
- **RHI Pictures & Main Screenshot Tool (`Alt + F1`)**: snap instant full-window or full-monitor **16-bit HDR PNG** (or SDR) screenshots straight to `Pictures\RHI Pictures\<Game Name>\` and your clipboard. Switch **Main screenshot tool** to **RHI** to unbind ReShade's screenshot key across your games (with an option to move existing ReShade screenshots into RHI Pictures), bind single keys like `Print Screen`, and view RHI Pictures + ReShade shots merged newest-first in Spotlight and the in-game Overlay.
- **ShareX-style region recording & frozen 16-bit HDR PNG snips**: hover any window, panel or monitor and click — or drag any custom box — to **Snip image** (`Shift + Alt + S`, freezes the screen instantly, true 16-bit HDR PNG straight to clipboard with an optional clipboard-only mode) or **Record region** (`Shift + Alt + F9`). Browse saved clips in Spotlight's **Clips** card.

### ReShade, fully managed

- The right DLL name for every game's graphics API, or your own.
- Stable, Nightly, **Async** ([MohannedElfatih/reshade](https://github.com/MohannedElfatih/reshade/releases), auto-updating), Legacy, No Addons or your own build, per game. Vulkan games handled too.
- **Over 80 shader packs**, each with a **Details** link to its source, an addon manager and ReShade presets: the same for all games, extras for one game, or a different set. Save shader selections as profiles and share them.
- Your hotkeys, screenshot folder and peak brightness written to every game, or your own ready-made ReShade.ini put in with a click.

### DLSS, Streamline and Neural Rendering

- Swap **Super Resolution, Ray Reconstruction, Frame Generation and Streamline** versions per game. Originals are always restorable.
- Set **presets** (including the DLSS 4.5 presets L and M) and **render scale** straight in the driver profile.
- **Quick Apply** your favourite setup to a game in one click, or **Batch deploy** it to many.
- **Neural Rendering (DLSS 5)** on almost any game, with five methods: GITC Uplift (the default for every game), NR Nexus (multi-pass DLSS 5, DLSS SR/DLAA, Auto HDR, multi-frame generation up to 8× and Reflex, covering almost all Windows game graphics APIs in 32/64-bit games, with no native DLSS required, per-game SR DLL version picker and HDR peak brightness), ShortFuse DLSS Tool, DLSS5 Tool (with optional foveated rendering) and DLSS5 Feeder.
- **[DLSS 5 Neural Sliders](https://github.com/speedlemur/dlss5-neural-sliders)**: six live in-game DLSS 5 sliders and quick presets, on top of any 64-bit Neural Rendering method.

### Frame generation for any card

- **Multi Frame Generation** (2x to 6x, fixed or dynamic) on RTX 50.
- **HSF**, **RTX Encore** and **ANR (Standalone)**: frame generation on RTX cards in games that don't have it. HSF supports DLSS-G, Intel XeMFG, optional Apex Neural Rendering 0.2.0 (up to 6x) and optional NVIDIA Reflex 2 Frame Warp; **ANR (Standalone)** drops ANR 0.2.0 (`_nvngx.dll` + `anr\`) straight into 64-bit DX12/Vulkan DLSS games with no OptiScaler needed.
- **Universal MFG Unlocker, MFG Unlock, DLSSG for SM86 and DLSS Enabler**: multi frame generation on RTX 20, 30 and 40, and on AMD and Intel cards. MFG Unlock works as a ReShade add-on or standalone DLL (no ReShade needed), with experimental Add frame generation and 32-bit DX9/DX11 support.
- **[OptiScaler](https://github.com/optiscaler/OptiScaler)**: Stable, Nightly, Neural Rendering forks and your own builds, with ready-made presets, every ini setting in a searchable menu, and an option to load it as an ASI plugin.

### NVIDIA driver settings, without the NVIDIA App

- **Per game**: VSync, Low Latency, Smooth Motion, G-Sync, FPS limit, ReBAR, LOD bias and texture filtering.
- **Global**: shader cache and **Compile shaders now**, G-SYNC on each monitor, DLDSR setups, digital vibrance, output colour depth, and RTX Video Super Resolution and HDR (including stripped / NVCleanstall drivers without the NVIDIA App or Control Panel).
- **Monitors & Windows HDR desktop controls**: resolution, refresh rate, HDR and colour profile for every connected display, Windows HDR Calibration in one click, plus **Desktop EOTF Boost** (experimental), **SDR gamma correction** (experimental) and **SDR paper white** in nits (80–480 nits).
- **Driver updates**: RHI tells you when a new Game Ready or Studio driver is out and installs it for you: just the driver (no NVIDIA App or telemetry), the parts you pick, or NVIDIA's full installer. Your profile settings are backed up and put back.
- Back up and restore your profiles after a driver reinstall.

### Frame limiters and smoother motion

- **[ReLimiter](https://github.com/RankFTW/ReLimiter)** or **[Display Commander](https://github.com/pmnoxx/display-commander)**: one per game, with VRR-aware caps.
- **BFI Presenter**: black frame insertion for sharper motion.
- **Experimental**: FrameWarp reprojection, Reflex2Warp (NVIDIA Reflex 2 Frame Warp) and URTI ray-traced reflections.

### More for your games

- **[Unity Upscaler Bridge](https://github.com/cdozdil/UnityUpscalerBridge)**: DLSS, FSR and XeSS through OptiScaler in Unity games that only have TAA, or no TAA at all.
- **[HDR Bridge](https://github.com/danyalziakhan/hdrbridge)**: HDR games on an SDR monitor. The game turns on its HDR output and HDR Bridge tone maps it back to SDR (DirectX 11 and 12).
- **Anti-Deadzone** in Extras → Controller (and Tune Presets, with global defaults in Settings → Miscellaneous) adjusts each stick separately, with live tuning in the RHI Overlay — supporting XInput, DirectInput 8 (`dinput8.dll`), Windows.Gaming.Input, and native **DualSense / DualShock 4** (USB & Bluetooth via `version.dll`).
- **[Gyro4All](https://github.com/gfgerard/Gyro4All)**: aim with your controller's gyro in single-player games, managed from Extras → Controller.
- **Custom DLLs**: put your own DLLs (Special K and others) into games under any name. RHI backs up the game's file and updates your DLL everywhere when you drop in a newer one.
- **[ZeroHook](https://github.com/GS-ZeroHook/ZeroHook)**, **[Ultra+ Mod Manager](https://theultraplace.com)** and **[Starlit Observatory](https://github.com/Kronir10/Starlit-Observatory)** (by Kronir — drive writes, per-app VRAM, SSD health and desktop widget), one click away in the top bar.
- **In-game Ultra+ Settings Overlay (`Alt + U`)**: tweak [Ultra+](https://theultraplace.com) ray tracing, path tracing, lighting and presets live over your game with search, category filters, performance cost hints, custom presets and undo — accessible directly via `Alt + U` (even when the main RHI Overlay is off) or from the RHI Overlay top bar.
- **VAC warning**: RHI spots Steam games protected by Valve Anti-Cheat and asks before installing anything into them.

### A launcher you'll want to use

- **Three layouts**: **Tabs** (the default), Classic+, and **Spotlight** with cover art, banners and full controller support (Xbox, PlayStation and Steam controllers).
- **Make Spotlight yours**: drag the sections of the game page where you want them, put your games on any side or in a box you can move and resize, choose **Background bleed**, **Fullscreen background** or a **Custom image** (with drag-and-zoom **Move background** in Edit layout, artwork brightness, card opacity and translucent bars/panels), toggle **Show buttons** / **Compact view** and **Hide scrollbars**, save layouts to switch between, and keep cards on show for achievements, play activity, time to beat, news, recent changes, screenshots, **clips**, notes and the **Console**.
- **Clean, organised Settings**: grouped sidebar (**App**, **Gaming**, **Display & GPU**, **Mods**, **System**) with 16 focused pages, a **Quick Settings** home page, collapsible cards, and instant `Ctrl + F` search across every setting.
- **Suspend & Resume (Quick Switch)**: pause a running single-player game at 0% CPU and GPU, free its VRAM with RHI's bundled Quick Switch ReShade add-on, and jump straight back in — up to 2 suspended games and 1 active (3 total). Switch with a global hotkey or right from the **RHI Overlay** (which makes Suspend & Resume a much smoother, console-like experience).
- **RHI overlay**: press Alt + ` in a game for your achievements, screenshots, playtime, controller battery level, notes, mod setup, one-click **Quick switch**, and your 5 **Recently played** games (with a full-screen artwork loading splash so you never drop back to the desktop).
- **Built-in Console**: press **Ctrl + `** (or click **Console** in the status bar) to search the last 2,000 log lines and run `RHI.Cli` commands directly or from dropdowns.
- **Display modes**: save a Monitor setup and a TV setup, and switch a game (or every game) between them in one click.
- **HDR, resolution and display layout switching** when a game starts (for example from Duplicate to just your HDR display, or temporarily making a specific monitor the Windows **Main display**), and back when it closes.
- **Collections**, Steam-style search (type `OptiScaler` or `ReLimiter` to list the games that have it), sorting by name, last played or store, mouse Back / Forward navigation, Steam and Xbox achievements (newer Xbox games through your own free OpenXBL key), saved colour themes, and sizes from 50% to 200% for all of RHI or each part of it.
- **Uninstall games from RHI**: RHI takes its mods out and moves what's left of the game folder to the Recycle Bin.
- **Update All** (point at it to see what it will update), optional automatic updates, and **backup and restore** that carries your whole setup to a new PC.
- **Keep everything in one folder**: store RHI's settings, logs and downloads in AppData or in a `Data` folder next to `RHI.exe`.

### Scripts and AI assistants

- **RHI.Cli** (next to `RHI.exe`): list games, install or remove components across your library, swap DLSS, change driver settings, tune games, set up display modes and more, from a terminal or a script.
- **Built-in MCP server**: `.\RHI.Cli mcp --start` connects RHI to Claude Desktop, Cursor, VS Code or Antigravity. Off by default (Settings › General › RHI.Cli), and only your Windows account can use it. Full reference: [docs/rhi-cli-commands.md](docs/rhi-cli-commands.md).

Everything is covered step by step in the **[Detailed Guide](docs/DETAILED_GUIDE.md)**, also available in **[French](docs/guide/fr.md)** (by Ilithy).

---

## Supported stores

Steam · Epic Games · GOG · EA App · Ubisoft Connect · Xbox / Game Pass · Battle.net · Rockstar

Game not detected? Add its folder in Settings, click **+** next to the search box, or drag the game's `.exe` onto the window.

## Requirements

- Windows 10 or 11 (64-bit) and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (the installer checks and opens the download page if it's missing). If the Windows App Runtime 2.5 is missing, RHI says so and offers the download.
- An NVIDIA card for DLSS presets, driver settings and Neural Rendering. ReShade, RenoDX, Luma and OptiScaler work on any card.
- **Recommended: a free GitHub token** (no permissions needed). Without one GitHub allows 60 requests an hour, which can make downloads and update checks fail. Add it in Settings → Accounts & Artwork.

## Translations

RHI can be shown in other languages, and **every translation comes from volunteers**. If you speak another language, you can help people use RHI in theirs, even if you only translate part of it.

**Available now**

| Language | Status |
|---|---|
| English | Built in |
| Deutsch (German) | Complete, machine-translated: corrections from German speakers are very welcome |
| العربية (Arabic) | Partial (~38%, core UI), by ds1s1s1 |
| Español (Spanish) | Nearly complete, by Chace2005 |
| Français (French) | Nearly complete, by Ilithy, who also translated the [Detailed Guide](docs/guide/fr.md) |
| Malti (Maltese) | Complete, machine-translated: corrections from Maltese speakers are very welcome |
| Polski (Polish) | Complete, by GS |
| Português (Brasil) (Brazilian Portuguese) | Nearly complete, by Lagarto |
| Русский (Russian) | Nearly complete, by evstouq |
| Scots | Complete |
| 简体中文 (Simplified Chinese) | Nearly complete, by HuaHua-Technophile and Juij |

Live progress for every language: [Languages/STATUS.md](RenoDXCommander/Languages/STATUS.md). Pick a language in **Settings → Appearance & Theme** or on the first-run screen; if you've never picked one, RHI follows your Windows language.

**Help translate**

No programming, no tools and no building: a language is one text file, and you can do everything in your web browser.

1. Read the short guide: **[docs/translating.md](docs/translating.md)** (the rules fit on one screen).
2. Copy [`en.json`](RenoDXCommander/Languages/en.json) to a file named after your language code (`fr.json`, `zh-CN.json`, `pt-BR.json`...), or open your language's file if it already exists.
3. Translate the text on the right of each line. Keep `{0}`, `{1}` and names like ReShade, RenoDX and DLSS as they are.
4. Try it: put the file in `%LocalAppData%\RHI\Languages`, pick it in Settings › General › Language and restart RHI.
5. Send it as a pull request with just that file. A check runs automatically and points out mistakes.

Partial translations are welcome: anything not translated yet shows in English, so nothing breaks. When RHI adds new text, it appears in `en.json` and STATUS.md shows what's left for your language. Translators are credited on RHI's About page.

**Translate the Detailed Guide**

The [Detailed Guide](docs/DETAILED_GUIDE.md) can be translated too: one Markdown file per language, in your web browser.

1. Read **[Translating the Detailed Guide](docs/translating.md#translating-the-detailed-guide)**.
2. Copy [`DETAILED_GUIDE.md`](docs/DETAILED_GUIDE.md) to [`docs/guide/`](docs/guide), named after your language code (`de.md`, `zh-CN.md`, `pt-BR.md`...), or open your language's file if it already exists.
3. Translate it, keeping the same structure and content. Names in the [glossary](RenoDXCommander/Languages/glossary.txt), file names, paths and code stay as they are.
4. Update the links and check that each one works.
5. Send it as a pull request with only your `docs/guide/<code>.md` file.

Questions, or want to claim a language so two people don't do the same one? Say so in [issue #68](https://github.com/RankFTW/RHI/issues/68).

---

## Credits

RHI installs other people's work. All credit goes to their authors.

<details>
<summary>Third-party components</summary>

| Component | Author |
|---|---|
| [ReShade](https://reshade.me) | crosire |
| [ReShade Async](https://github.com/MohannedElfatih/reshade) | MohannedElfatih |
| [RenoDX](https://github.com/clshortfuse/renodx) | clshortfuse & contributors |
| [RenoDX UE-Extended](https://github.com/marat569/renodx) | Marat |
| [RenoDX Unity](https://github.com/NotVoosh/renodx-unity) | NotVoosh |
| [Luma Framework](https://github.com/Filoppi/Luma-Framework) | Pumbo (Filoppi) & contributors |
| [ReLimiter](https://github.com/RankFTW/ReLimiter) | RankFTW |
| [Display Commander](https://github.com/pmnoxx/display-commander) | pmnoxx |
| [RE Framework](https://github.com/praydog/REFramework-nightly) | praydog |
| [OptiScaler](https://github.com/optiscaler/OptiScaler) | OptiScaler contributors |
| [OptiScaler DLSS NR fork](https://github.com/wilsjo2/OptiScaler-DLSSNR-PreSR-Multipass) | wilsjo2 |
| [OptiScaler F5 DLSSNR fork](https://github.com/janblade/OptiScaler-F5-DLSSNR-Multipass) | janblade |
| [OptiScaler Feeder NR fork](https://github.com/jlrouzies-fr/OptiScaler-DLSSNR-PreSR-Multipass) | jlrouzies-fr |
| [OptiScaler Venom](https://github.com/LorenzoKy/Optiscaler-Venom) | LorenzoKy |
| [OptiScaler NR PreSR MFG](https://github.com/ShyVortex/OptiScaler-NR-PreSR-MFG) | ShyVortex |
| [OpenNR OptiScaler](https://github.com/MatheusFerreiraS/OpenNR-OptiScaler) | MatheusFerreiraS |
| [Apex Neural Rendering (ANR)](https://github.com/apex-compute/ANR) | Apex Compute |
| [DXVK](https://github.com/doitsujin/dxvk) | doitsujin & contributors |
| [DXVK HDR-mod](https://github.com/EndlesslyFlowering/dxvk) | EndlesslyFlowering (Lilium) |
| [dgVoodoo2](https://github.com/dege-diosg/dgVoodoo2) | Dege |
| [Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader) | ThirteenAG |
| [GITC Uplift](https://github.com/ghostinthecamera/GITC-Uplift) | ghostinthecamera |
| [NR Nexus](https://github.com/williamstosh/DLSS5-NR-Nexus) | williamstosh |
| [DLSS5 Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder) | jlrouzies-fr |
| [DLSS5 DX11 Bridge](https://github.com/NIGos/dlss5-bridge) | NIGos |
| [DLSS 5 Neural Sliders](https://github.com/speedlemur/dlss5-neural-sliders) | speedlemur |
| [FoveatedDLSS5](https://github.com/maximedgoulet/FoveatedDLSS5) | maximedgoulet |
| [DLSSNR Cost Scaler](https://github.com/xenmods/DLSSNR-Cost-Scaler) | xenmods |
| [HSF](https://github.com/Capt-Hunter/HSF) | Capt-Hunter |
| [RTX Encore](https://github.com/SilyNoMeta/rtx-encore) | SilyNoMeta |
| [Universal MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker) | dashdogy |
| [MFG Unlock](https://github.com/mavismmg/MFGAdaUnlock-RenoDx) | mavismmg |
| [DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86) | sdli1995 |
| [BFI Presenter](https://github.com/artzox/BFI-Presenter) | artzox |
| [HDR Bridge](https://github.com/danyalziakhan/hdrbridge) | Danyal Zia Khan |
| [Unity Upscaler Bridge](https://github.com/cdozdil/UnityUpscalerBridge) | cdozdil |
| [URTI](https://github.com/Skynizz/URTI) | Skynizz |
| [CRCGI](https://github.com/FlibbertigibbetLollygagger/CRCGI-Compensated-Radiance-Cascade-SSGI) | FlibbertigibbetLollygagger |
| [FrameWarp (XPAR)](https://github.com/xPoiler/Reshade-Asynchronous-Reprojection) | xPoiler |
| [Reflex2Warp](https://github.com/JeanueOW/reflex2warp) | JeanueOW |
| [Anti-Deadzone Manager](https://github.com/RicardoMercy/Anti-Deadzone-Manager) | RicardoMercy |
| [Gyro4All](https://github.com/gfgerard/Gyro4All) | gfgerard |
| [ZeroHook](https://github.com/GS-ZeroHook/ZeroHook) | GS |
| [Starlit Observatory](https://github.com/Kronir10/Starlit-Observatory) | Kronir (Kronir10) |
| Ultra+ Mod Manager | The Ultra+ team |
| [iMMERSE](https://github.com/martymcmodding/iMMERSE) | Marty McFly |
| [7-Zip](https://www.7-zip.org/) | Igor Pavlov |

</details>

Shader packs are the work of their respective authors; each pack links to its source in the shader picker. RHI's database of RenoDX mods was made by Scrungus. Game data comes from [PCGamingWiki](https://www.pcgamingwiki.com) and the [HDR Gaming Database](https://github.com/KoKlusz/HDR-Gaming-Database), time to beat from [IGDB](https://www.igdb.com), and extra artwork from [SteamGridDB](https://www.steamgriddb.com).
