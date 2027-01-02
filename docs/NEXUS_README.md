[center][size=6][b]RHI — ReShade HDR Installer[/b][/size]

[i]HDR, ReShade, DLSS and NVIDIA driver settings for your whole PC game library, from one window.[/i][/center]

RHI finds your games on Steam, Epic, GOG, EA App, Ubisoft Connect, Xbox / Game Pass, Battle.net and Rockstar, then installs, updates and removes the mods that make them look and run better. One click per game, with everything backed up and reversible.

[center][img]https://raw.githubusercontent.com/RankFTW/RHI/main/docs/images/rhi_showcase.gif[/img][/center]

[color=#FF6600][b]Single-player only.[/b][/color] ReShade with addon support, OptiScaler, frame generation mods and DLSS/Streamline changes can trigger anti-cheat in online games. Uninstall them before playing multiplayer.

[b]Links:[/b] [url=https://github.com/RankFTW/RHI/blob/main/docs/DETAILED_GUIDE.md]Detailed Guide[/url] · [url=https://github.com/RankFTW/RHI]GitHub[/url] · [url=https://discord.gg/ultraplace]Discord[/url]

[line]

[size=5][b]Why RHI[/b][/size]

[list]
[*][b]HDR in a minute.[/b] Pick a game and click Install on its HDR mod. RHI finds the right RenoDX or Luma mod, installs ReShade first under the right name and keeps both updated
[*][b]One-click Tune.[/b] The Tune button sets a game up from a preset (ReShade, HDR mod, frame limiter, newest DLSS and its presets, driver settings), and Untune takes back only what it added
[*][b]No more tool juggling.[/b] It replaces the ReShade installer, NVIDIA App / ShadowPlay, ShareX / Snipping Tool, DLSS Swapper, NVIDIA Profile Inspector and a folder of downloaded mods
[*][b]Safe to try.[/b] RHI backs up what it replaces, warns before touching another tool's files, and removes cleanly. [b]Safe mode[/b] starts a game without its mods, to see if one of them is causing a problem
[*][b]Per-game control.[/b] Every setting can be set once for all games and changed for any one of them
[*][b]Always current.[/b] New game support and fixes arrive without waiting for an app update
[/list]

[line]

[size=5][b]HDR for Every Game[/b][/size]

[list]
[*][b]RenoDX[/b]: hundreds of game-specific HDR mods, matched automatically. Unreal Engine, Unity and Source engine games without their own mod get a generic one, set up for you
[*][b]Luma Framework[/b]: named Luma mods (including ones shared on Discord), plus generic Luma for every Unreal Engine 4 game and other DX11 Unreal Engine games. Luma installs ReShade itself
[*][b]Nexus Mods downloads[/b]: add your own Nexus Mods API key and Premium accounts can install RenoDX, Luma and supported Recommended Mods from Nexus inside RHI. Free accounts go straight to the file's download page
[*][b]RTX HDR and Windows Auto HDR[/b]: switch either on per game and tune it without opening the NVIDIA App
[*][b]DXVK + Lilium HDR[/b]: scRGB HDR for DX8 to DX11 games
[*][b]Available Mods[/b]: one searchable list of every game with a RenoDX, Luma or Ultra+ mod
[/list]

[line]

[size=5][b]Gameplay Recording, Instant Replay & HDR Snipping[/b][/size]

[list]
[*][b]Replaces NVIDIA ShadowPlay / NVIDIA App, ShareX & Windows Snipping Tool[/b]: zero game DLL injection (100% anti-cheat safe) and zero-copy GPU hardware encoding on [b]NVIDIA (NVENC)[/b], [b]AMD (AMF)[/b] and [b]Intel (QSV)[/b]
[*][b]Full game & desktop recording (Alt + F9)[/b]: capture gameplay or your entire desktop to MP4 with native [b]10-bit HDR10 (HEVC / AV1)[/b] or SDR, system audio, optional separate microphone track, and a [b]Max file size[/b] cap (presets like 99 MB for Discord, or any Custom MB limit)
[*][b]Instant Replay & Alt + Z in-game menu[/b]: keep the last 15 s – 5 min rolling in RAM (zero SSD wear), save highlights with Alt + F10, auto-arm only in games, open the live [b]Recording[/b] flyout with [b]Alt + Z[/b], and show optional ShadowPlay-style corner status dots
[*][b]ShareX-style region recording & frozen 16-bit HDR PNG snips[/b]: hover any window, panel or monitor and click — or drag any custom box — to [b]Snip image[/b] (Shift + Alt + S, freezes the screen instantly, true 16-bit HDR PNG straight to clipboard with an optional clipboard-only mode) or [b]Record region[/b] (Shift + Alt + F9). Browse saved clips in Spotlight's [b]Clips[/b] card
[/list]

[line]

[size=5][b]ReShade, Fully Managed[/b][/size]

[list]
[*]The right DLL name for every game's graphics API, or your own
[*]Stable, Nightly, [b]Async[/b] (MohannedElfatih's auto-updating ReShade Async builds), Legacy, No Addons or your own build, per game. Vulkan games handled too
[*][b]Over 80 shader packs[/b], each with a Details link to its source, an addon manager and ReShade presets: the same for all games, extras for one game, or a different set. Save shader selections as profiles and share them
[*]Your hotkeys, screenshot folder and peak brightness written to every game, or your own ready-made ReShade.ini put in with a click
[/list]

[line]

[size=5][b]DLSS, Streamline and Neural Rendering[/b][/size]

[list]
[*]Swap [b]Super Resolution, Ray Reconstruction, Frame Generation and Streamline[/b] versions per game. Originals are always restorable
[*]Set [b]presets[/b] (including the DLSS 4.5 presets L and M) and [b]render scale[/b] straight in the driver profile
[*][b]Quick Apply[/b] your favourite setup to a game in one click, or [b]Batch deploy[/b] it to many
[*][b]Neural Rendering (DLSS 5)[/b] on almost any game, with five methods: GITC Uplift (the default for every game), NR Nexus (multi-pass DLSS 5, DLSS SR/DLAA, Auto HDR, multi-frame generation up to 8× and Reflex, covering almost all Windows game graphics APIs in 32/64-bit games, with no native DLSS required), ShortFuse DLSS Tool, DLSS5 Tool (with optional foveated rendering) and DLSS5 Feeder
[*][b]DLSS 5 Neural Sliders[/b]: six live in-game DLSS 5 sliders and quick presets, on top of any 64-bit Neural Rendering method
[/list]

[line]

[size=5][b]Frame Generation for Any Card[/b][/size]

[list]
[*][b]Multi Frame Generation[/b] (2x to 6x, fixed or dynamic) on RTX 50
[*][b]HSF[/b] and [b]RTX Encore[/b]: frame generation on RTX cards in games that don't have it
[*][b]Universal MFG Unlocker, MFG Unlock, DLSSG for SM86 and DLSS Enabler[/b]: multi frame generation on RTX 20, 30 and 40, and on AMD and Intel cards
[*][b]OptiScaler[/b]: Stable, Nightly, Neural Rendering forks and your own builds, with ready-made presets, every ini setting in a searchable menu, and an option to load it as an ASI plugin
[/list]

[line]

[size=5][b]NVIDIA Driver Settings, Without the NVIDIA App[/b][/size]

[list]
[*][b]Per game[/b]: VSync, Low Latency, Smooth Motion, G-Sync, FPS limit, ReBAR, LOD bias and texture filtering
[*][b]Global[/b]: shader cache and Compile shaders now, G-SYNC on each monitor, DLDSR setups, digital vibrance, output colour depth, and RTX Video Super Resolution and HDR
[*][b]Monitors[/b]: resolution, refresh rate, HDR and colour profile for every connected display, plus Windows HDR Calibration in one click
[*][b]Driver updates[/b]: RHI tells you when a new Game Ready or Studio driver is out and installs it for you: just the driver (no NVIDIA App or telemetry), the parts you pick, or NVIDIA's full installer. Your profile settings are backed up and put back
[*]Back up and restore your profiles after a driver reinstall
[/list]

[line]

[size=5][b]Frame Limiters and Smoother Motion[/b][/size]

[list]
[*][b]ReLimiter[/b] or [b]Display Commander[/b]: one per game, with VRR-aware caps
[*][b]BFI Presenter[/b]: black frame insertion for sharper motion
[*][b]Experimental[/b]: FrameWarp reprojection, Reflex2Warp (NVIDIA Reflex 2 Frame Warp) and URTI ray-traced reflections
[/list]

[line]

[size=5][b]More for Your Games[/b][/size]

[list]
[*][b]Unity Upscaler Bridge[/b]: DLSS, FSR and XeSS through OptiScaler in Unity games that only have TAA, or no TAA at all
[*][b]HDR Bridge[/b]: HDR games on an SDR monitor. The game turns on its HDR output and HDR Bridge tone maps it back to SDR (DirectX 11 and 12)
[*][b]Anti-Deadzone[/b] in Extras → Controller adjusts each stick separately, with live tuning in the RHI Overlay — supporting XInput, DirectInput 8 (dinput8.dll), Windows.Gaming.Input, and native [b]DualSense / DualShock 4[/b] (USB & Bluetooth via version.dll)
[*][b]Gyro4All[/b]: aim with your controller's gyro in single-player games, managed from Extras → Controller
[*][b]Custom DLLs[/b]: put your own DLLs (Special K and others) into games under any name. RHI backs up the game's file and updates your DLL everywhere when you drop in a newer one
[*][b]ZeroHook[/b], [b]Ultra+ Mod Manager[/b] and [b]Starlit Observatory[/b], one click away in the top bar
[*][b]VAC warning[/b]: RHI spots Steam games protected by Valve Anti-Cheat and asks before installing anything into them
[/list]

[line]

[size=5][b]A Launcher You'll Want to Use[/b][/size]

[list]
[*][b]Three layouts[/b]: Tabs (the default), Classic+, and Spotlight with cover art, banners and full controller support (Xbox, PlayStation and Steam controllers)
[*][b]Make Spotlight yours[/b]: drag the sections of the game page where you want them, put your games on any side or in a box you can move and resize, save layouts to switch between, and keep cards on show for achievements, play activity, time to beat, news, recent changes, screenshots, [b]clips[/b], notes and the [b]Console[/b]
[*][b]Clean, organised Settings[/b]: grouped sidebar (App, Gaming, Display & GPU, Mods, System) with 16 focused pages, a [b]Quick Settings[/b] home page, collapsible cards, and instant Ctrl + F search across every setting
[*][b]Suspend & Resume (Quick Switch)[/b]: pause a running single-player game at 0% CPU and GPU, free its VRAM with RHI's bundled Quick Switch ReShade add-on, and jump straight back in — up to 2 suspended games and 1 active (3 total). Switch with a global hotkey or right from the [b]RHI Overlay[/b] (which makes Suspend & Resume a much smoother, console-like experience)
[*][b]RHI overlay[/b]: press Alt + ` in a game for your achievements, screenshots, playtime, notes, mod setup, one-click [b]Quick switch[/b], and your 5 [b]Recently played[/b] games (with a full-screen artwork loading splash so you never drop back to the desktop)
[*][b]Display modes[/b]: save a Monitor setup and a TV setup, and switch a game (or every game) between them in one click
[*][b]HDR, resolution and display layout switching[/b] when a game starts (for example from Duplicate to just your HDR display, or temporarily making a specific monitor the Windows [b]Main display[/b]), and back when it closes
[*][b]Collections[/b], Steam-style search (type OptiScaler or ReLimiter to list the games that have it), sorting by name, last played or store, mouse Back / Forward navigation, Steam and Xbox achievements (newer Xbox games through your own free OpenXBL key), saved colour themes, and sizes from 50% to 200% for all of RHI or each part of it
[*][b]Uninstall games from RHI[/b]: RHI takes its mods out and moves what's left of the game folder to the Recycle Bin
[*][b]Update All[/b] (point at it to see what it will update), optional automatic updates, and [b]backup and restore[/b] that carries your whole setup to a new PC
[*][b]Keep everything in one folder[/b]: store RHI's settings, logs and downloads in AppData or in a Data folder next to RHI.exe
[*][b]Languages[/b]: English, Arabic, German, French, Maltese, Polish, Brazilian Portuguese, Russian, Scots, Simplified Chinese and Spanish, with more translated by the community
[/list]

[line]

[size=5][b]Scripts and AI Assistants[/b][/size]

[list]
[*][b]RHI.Cli[/b] (next to RHI.exe): list games, install or remove components across your library, swap DLSS, change driver settings, tune games, set up display modes and more, from a terminal or a script
[*][b]Built-in MCP server[/b]: [font=Courier New].\RHI.Cli mcp --start[/font] connects RHI to Claude Desktop, Cursor, VS Code or Antigravity. Off by default (Settings › General › RHI.Cli), and only your Windows account can use it. Full reference: [url=https://github.com/RankFTW/RHI/blob/main/docs/rhi-cli-commands.md]RHI.Cli commands[/url]
[/list]

Everything is covered step by step in the [url=https://github.com/RankFTW/RHI/blob/main/docs/DETAILED_GUIDE.md]Detailed Guide[/url].

[line]

[size=5][b]Requirements[/b][/size]

[list]
[*]Windows 10 or 11 (64-bit) and the [url=https://dotnet.microsoft.com/download/dotnet/10.0].NET 10 Desktop Runtime[/url] (the installer checks and opens the download page if it's missing). If the Windows App Runtime 2.5 is missing, RHI says so and offers the download
[*]An NVIDIA card for DLSS presets, driver settings and Neural Rendering. ReShade, RenoDX, Luma and OptiScaler work on any card
[*][b]Recommended:[/b] a free GitHub token with no permissions (Settings → Accounts & Artwork → GitHub token). Without one, GitHub allows only 60 requests an hour, which can make downloads and update checks fail
[/list]

[line]

[i]RHI is free. ReShade, RenoDX, Luma, OptiScaler, DXVK, HSF, RTX Encore, Gyro4All, ZeroHook, the shader packs and every other third-party component are the work of their respective authors. Full credits are in the Detailed Guide.[/i]
