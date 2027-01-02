# RHI — Detailed Guide

This guide covers every feature in RHI (ReShade HDR Installer) as of version 2.9.7.9. For a short overview, see the [README](../README.md). For help, join the [Discord](https://discord.gg/ultraplace).

Also available in [Français](guide/fr.md) (translated by Ilithy).

> **Single-player only.** ReShade with addon support, OptiScaler, frame generation mods and DLSS/Streamline changes can trigger anti-cheat in online games. Uninstall them before playing multiplayer.

**New to RHI?** Read [Part 1](#part-1-getting-started), then come back to the rest when you need it. Each part stands on its own.

---

## Contents

**[Part 1: Getting started](#part-1-getting-started)**
- [Requirements](#requirements) · [Installing RHI](#installing-rhi) · [First launch](#first-launch) · [Add a GitHub token](#add-a-github-token-recommended) · [Your first game, step by step](#your-first-game-step-by-step)

**[Part 2: Finding your way around](#part-2-finding-your-way-around)**
- [Layouts](#layouts) · [Top bar](#top-bar) · [Game list and search](#game-list-and-search) · [The game page](#the-game-page) · [Game settings ⚙](#game-settings-) · [Spotlight](#spotlight-layout) · [Edit the layout](#edit-the-layout) · [Collections](#game-collections) · [Controller](#controller-support) · [Colours and sizes](#colours-and-sizes) · [Language](#language) · [Status bar](#status-bar) · [Back, Forward and keyboard](#back-forward-and-keyboard)

**[Part 3: Your game library](#part-3-your-game-library)**
- [Supported stores](#supported-stores) · [Engine and graphics API detection](#engine-detection) · [Adding games](#adding-a-game-manually) · [Custom game folders](#custom-game-folders) · [Removing a game from RHI](#removing-a-game-from-rhi) · [Uninstalling a game](#uninstalling-a-game) · [Renaming and hiding](#renaming-hiding-and-favourites) · [Moving a game](#when-a-game-moves) · [Fully refresh one game](#fully-refresh-one-game)

**[Part 4: ReShade and HDR mods](#part-4-reshade-and-hdr-mods)**
- [Tune presets](#tune-presets) · [Components](#components) · [Anti-cheat and VAC](#anti-cheat-and-vac-warnings) · [ReShade](#reshade) · [RenoDX](#renodx) · [RTX HDR and Auto HDR](#rtx-hdr-and-auto-hdr) · [Luma Framework](#luma-framework) · [RE Framework](#re-framework) · [DOF Fix](#dof-fix) · [Frame limiters](#frame-limiters)

**[Part 5: Shaders, addons and presets](#part-5-shaders-addons-and-presets)**
- [Shader packs](#shader-packs) · [ReShade addons](#reshade-addons) · [ReShade presets](#reshade-presets) · [Your own ReShade.ini files](#your-own-reshadeini-files)

**[Part 6: DLSS and NVIDIA settings](#part-6-dlss-and-nvidia-settings)**
- [DLSS / Streamline](#dlss--streamline) · [Neural Rendering (DLSS 5)](#neural-rendering-dlss-5) · [Driver Settings](#driver-settings) · [Driver updates](#nvidia-driver-updates) · [Multi Frame Generation](#multi-frame-generation-rtx-50-series)

**[Part 7: Extras](#part-7-extras)**
- [What's in Extras](#whats-in-extras) · [OptiScaler](#optiscaler) · [Unity Upscaler Bridge](#unity-upscaler-bridge) · [Frame generation tools](#frame-generation-tools) · [BFI Presenter](#bfi-presenter) · [HDR Bridge](#hdr-bridge) · [DXVK and dgVoodoo2](#dxvk-and-dgvoodoo2) · [Custom DLLs](#custom-dlls) · [Anti-Deadzone](#anti-deadzone) · [Gyro4All](#gyro4all-controller-gyro-aiming)

**[Part 8: Experimental](#part-8-experimental)**
- [URTI](#urti-ray-traced-reflections) · [FrameWarp](#framewarp-reprojection) · [Reflex2Warp](#reflex2warp-nvidia-reflex-2-frame-warp) · [CRCGI](#crcgi-global-illumination)

**[Part 9: Playing your games](#part-9-playing-your-games)**
- [Launching](#launching-games) · [Safe mode](#safe-mode-no-mods) · [HDR and resolution switching](#hdr-auto-toggle) · [Display layout](#display-layout-on-launch) · [Display modes](#display-modes-monitor--tv) · [RHI overlay](#rhi-overlay) · [Suspend & Resume (Quick Switch)](#suspend--resume-quick-switch) · [Gameplay recording, Instant Replay, RHI Pictures & HDR snipping](#gameplay-recording-instant-replay-rhi-pictures--hdr-snipping) · [Screenshots](#screenshots) · [Achievements](#achievements) · [Tray and jump list](#system-tray-and-jump-list)

**[Part 10: The Settings page](#part-10-the-settings-page)**

**[Part 11: Updates, backups and maintenance](#part-11-updates-backups-and-maintenance)**
- [Update All](#update-all) · [Automatic checks](#automatic-and-background-checks) · [App and beta updates](#app-updates) · [Backup and restore](#backup-and-restore) · [Where Game Overrides went, and Management](#where-game-overrides-went)

**[Part 12: More ways to install](#part-12-more-ways-to-install)**
- [Drag and drop](#drag-and-drop) · [Addon watch folder](#addon-watch-folder) · [Vulkan games](#vulkan-games) · [Ryubing](#ryubing-nintendo-switch-emulator) · [Game links](#links-nexus-pcgamingwiki-uw-fix-ultra) · [ZeroHook, Starlit Observatory and Ultra+ Mod Manager](#zerohook-starlit-observatory-and-ultra-mod-manager) · [RHI.Cli and MCP](#rhicli-scripts-and-ai-assistants)

**[Part 13: Reference](#part-13-reference)**
- [Remote data](#remote-data) · [Where RHI keeps its files](#data-storage-and-logs) · [Data location](#data-location) · [Troubleshooting](#troubleshooting) · [Third-party components](#third-party-components)

---

# Part 1: Getting started

## Requirements

- Windows 10 (version 1809 or later) or Windows 11, 64-bit.
- The [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). The installer checks for it and opens Microsoft's download page if it's missing.
- The Windows App Runtime 2.5. If it's missing or damaged, RHI says so when it starts and offers to open the [download](https://aka.ms/windowsappsdk/2.5/latest/windowsappruntimeinstall-x64.exe).
- An NVIDIA graphics card for DLSS presets, driver settings and Neural Rendering. ReShade, RenoDX, Luma and OptiScaler work on any card.

## Installing RHI

1. Download the installer from the [latest release](https://github.com/RankFTW/RHI/releases/latest) and run it.
2. Choose the install folder (`C:\Program Files\RHI` by default). The setup wizard always asks, so you can move RHI later by reinstalling.
3. Start RHI from the Start menu (or the desktop icon, if you ticked it).

RHI's updates install into the folder you run RHI from.

Uninstalling RHI from Windows also removes Admin Mode and deletes RHI's data (`%LOCALAPPDATA%\RHI\`, or the `Data` folder next to `RHI.exe` if you keep it there), including your settings. Mods already in your games stay there. If you plan to reinstall, make a [backup](#backup-and-restore) first.

## First launch

The first time RHI starts, a **Welcome to RHI** window (you can resize it) asks a few things:

1. **Language**: the language RHI is shown in. See [Language](#language).
2. **Where should RHI store its data?**
   - **AppData folder**: `%LOCALAPPDATA%\RHI`, as before.
   - **Installation folder**: a `Data` folder next to `RHI.exe`. Settings, logs, caches and downloaded mods are all kept there, which suits a portable setup. It works with Admin Mode in Program Files too.
   You can move between the two later; see [Data location](#data-location).
3. **How should RHI handle ReShade?**
   - **Manage it for me** (recommended): RHI installs and updates ReShade in each game with the right DLL name, and keeps your shader packs in every game. Shaders already in a game folder are backed up first.
   - **I'll manage it myself**: for a hand-tuned ReShade setup. RHI won't install, update or change ReShade or shaders in your games.
4. **Add a GitHub token** (recommended, optional): see [below](#add-a-github-token-recommended). Paste it and click **Check and save**.
5. **Coming from another PC, or a reformat?** Click **Choose a backup...** to restore an RHI backup, or **Don't restore**. See [Backup and restore](#backup-and-restore).

Click **Get started**. RHI then scans your library. Later launches show your library straight away and rescan in the background. You can change all of these later in Settings.

## Add a GitHub token (recommended)

Most of what RHI downloads comes from GitHub. Without a token, GitHub allows 60 requests an hour, and once they're used up, downloads and update checks fail until the hour resets. A token raises the limit to 5,000.

1. Go to [github.com/settings/tokens](https://github.com/settings/tokens) and choose **Generate new token (classic)**. Any name and expiry will do. Leave every box unticked; the token needs no permissions.
2. Copy the token (it starts with `ghp_` or `github_pat_`).
3. In RHI, open **Settings → Accounts & Data → GitHub token**, paste it into **Token** and click **Save**.

RHI checks the token, stores it in `%LOCALAPPDATA%\RHI\github_api.txt` and uses it straight away. **Remove** deletes it. The token is only ever sent to `api.github.com`, and it isn't included in backups. If GitHub stops accepting it (it expired or was revoked), RHI tells you in a pop-up with a link to make a new one.

## Your first game, step by step

This sets up HDR in one game. It takes about a minute.

1. **Pick the game** in the list on the left (or its cover in Spotlight). Type in the search box to find it.
2. **Install the HDR mod.** In **Components**, click **Install** on the **RenoDX HDR** row (or **Luma**, if the game has a Luma mod). RHI installs ReShade first, under the right file name for the game (and RE Framework before it on RE Engine games). If the install button shows **◄**, click **Info** first: it has notes for this game.
3. **Optional: add a frame limiter.** Click **Install** on **ReLimiter** or **Display Commander**.
4. **Launch the game** with **▶ Launch**. Turn HDR on in the game's settings if it has an HDR option. Press **Home** in the game to open ReShade and adjust the mod.

Things to know:

- A purple **Update** label means a newer version is available. **Update All** on the top bar updates everything at once.
- Each row's **✕** removes that component, and RHI puts back anything it replaced.
- **Help → Quick Start** shows a short walkthrough inside RHI.
- **In a hurry?** Click **Tune** beside the game's name instead. It does all of the above, plus the newest DLSS and its presets, in one click. See [Tune presets](#tune-presets).

---

# Part 2: Finding your way around

![The RHI main window](images/game_view.png)

## Layouts

RHI has three layouts. Switch with the layout button on the top bar (it shows the current one, for example **Spotlight ▾**). Every setting is available in every layout, and RHI remembers the one you used last.

| Layout | What it looks like |
|---|---|
| **Tabs** (default for new installs) | The game list on the left, with the game page shown as an Overview and one tab per section. |
| **Classic+** | The same game list, with the selected game's page as one long page of collapsible sections. |
| **Spotlight** | Game artwork across the top, your games as a shelf of covers, and sections that slide in from the side. Works with a controller. See [Spotlight layout](#spotlight-layout). |

Settings, About and Quick Start open as full pages. Click the **Settings** cog again, or the RHI logo, to go back to your games. The window remembers its size, position and maximised state. Its minimum size is 1220 × 800.

## Top bar

| Item | What it does |
|---|---|
| **RHI** logo | Goes back to your games from Settings, About or Quick Start. |
| **Available Mods** | A searchable list of every supported game with **RenoDX**, **Luma** and **Ultra+** columns. ✓ = complete, 🔨 = in progress, ✗ = none. Click a tick to download that mod's file, or open its page when there's no direct download. The **RenoDX Mods**, **Luma Mods** and **Ultra+ Mods** counts at the top open each list's web page. Type `RenoDX`, `Luma` or `Ultra+` at the start of the search to show only that type (for example `luma dead`). A green **New** badge appears when new mods have arrived since you last looked. |
| **Shaders & Addons** | **Global Shaders** (the shader pack picker) and **Global Addons** (the addon picker). |
| **ZeroHook** | Opens [ZeroHook](#zerohook-starlit-observatory-and-ultra-mod-manager), downloading it first if needed. Hide it in Settings → Tools & Maintenance → **ZeroHook**. |
| **Starlit Observatory** | Opens [Starlit Observatory](#zerohook-starlit-observatory-and-ultra-mod-manager) (by Kronir — per-app VRAM, drive writes / Write Trails, SSD health and the Stargazer widget), downloading it first if needed. Manage it in Settings → Tools & Maintenance → **Starlit Observatory**. |
| **Ultra+ Mod Manager** | Opens the Ultra+ team's own mod manager, or offers to download and install it. |
| **Checked … ago** | When RHI last checked for updates. |
| Refresh button | Rescans your library, fully rescans the selected game, fetches the latest mod information and checks for component updates. Shift + click it to [fully refresh only the selected game](#fully-refresh-one-game). |
| **Update All** | Updates installed components across your library, with a count of the games that have updates. Point at it to see each game and its updates. Shows **All up to date** when there's nothing to do. See [Update All](#update-all). |
| **Classic+ \| Tabs \| Spotlight** | Switches layout. |
| **Help** | Quick Start, Guide, Discord · RenoDX Wiki, Luma Wiki, RHI GitHub, ReLimiter GitHub · Patch notes, Message of the day, Update log, About, Donate ("Support the Mod Authors": the authors whose work RHI installs, with Ko-fi and Patreon buttons). |
| Settings cog | Opens the [Settings page](#part-10-the-settings-page). Click it again to go back. |

In a narrow window the top bar hides the last-checked time and the RHI subtitle, then moves its links into a **More** menu.

**Patch notes (What's New)** list every version down the left; click one to read its notes. After an update, the notes start with what changed since the version you had. The search box finds a word across every version. The arrow hides the version list, and **+** / **−** change the text size.

## Game list and search

The list on the left is used by Classic+ and Tabs. Spotlight shows the same games as covers.

- **Search box**: filters as you type, by game name, store, engine, graphics API, bitness, and mod name or author. Name search works much like Steam's:
  - Punctuation and spaces are ignored: `fear` finds F.E.A.R., `spiderman` finds Marvel's Spider-Man.
  - Words in any order: `batman lego` finds LEGO Batman.
  - Initials: `gta`, `rdr2`, `ff7`, `hl2`; `mw3` finds Call of Duty: Modern Warfare III.
  - Roman numerals as numbers: `gta 3` finds Grand Theft Auto III.
  - Small typos are fine: `resident eviaa` still finds Resident Evil.
  - Stores, engines and APIs match whole words only: type `steam`, `unreal`, `dx12` or `vulkan` to list those games. Keywords such as `DLSS`, `Frame Generation`, `32-bit`, `UW Fix` and `Ultra+` work too. If RHI is in another language, features are also found by their translated names.
  - **Installed components and extras**: type `OptiScaler`, `ReLimiter`, `RenoDX`, `Luma`, `DOF Fix`, `ReShade`, `Display Commander`, `RE Framework`, `DXVK`, `Gyro4All`, `Neural Rendering` (or `DLSS 5`), `MFG Unlock`, `Universal MFG`, `BFI`, `RTX Encore`, `DLSS Enabler`, `dgVoodoo2`, `DLSSG for SM86` (or `20/30 FG`), `ASI Loader` or `Tuned` to list the games that have it installed. Save it as a filter (below) if you use it often.
- **Sort** (the button beside the search box, in every layout): **A-Z**, **Last played** (when you last played the game from Steam, launched it from RHI, or RHI counted its playtime) or **Platform** (grouped by store). A search still shows the best match first. In Spotlight, **Last played** adds headings: **Played today**, **this week** (the last 7 days), **this month** (the last 30 days), **earlier** and **Never played**. Games from other stores that you haven't launched from RHI can show as never played, because only Steam tells RHI when you played.
- **+** buttons next to the search box:
  - The green **+** adds a game by hand (see [Adding a game manually](#adding-a-game-manually)).
  - A second **+** appears while you're searching: it saves the search as a named chip under Filters. Click the chip to toggle it; right-click it to delete it.
- **Collections**: your [game collections](#game-collections) as buttons above the list.
- **All | Installed | Favourites | Hidden**: picks one view. Installed means games with ReShade installed. Hidden games only appear under Hidden.
- **Filters**: the **Unreal**, **Unity**, **Other**, **RenoDX** and **Luma** filters and your saved searches. Shows **Filters (N)** while any are on.
- A count line: games shown, games with ReShade, and hidden games.
- Each row shows the store icon and name, a **green dot** when a component has an update, and turns **green** while a game launched through RHI is running.
- **Double-click** a game to launch it.
- **Right-click** a game for its menu:
  - **Open Folder**, **Favourite**, **Hide** / **Show**
  - **Add to collection**
  - **Display mode** (when [display modes](#display-modes-monitor--tv) are on)
  - **Game notes…**
  - **Artwork** (Spotlight only)
  - **Discussion / Instructions** and **View Notes** (when the mod has them)
  - **Create Desktop Shortcut**
  - **Launch in safe mode (no mods)** ([what it does](#safe-mode-no-mods))
  - **Uninstall game…** ([what it does](#uninstalling-a-game))
- **Select several games** with Ctrl or Shift click (Classic+ and Tabs), then right-click to add them all to a collection or remove them from one.

## The game page

### Header

- In Tabs and Spotlight, line by line: the name with the **Favourite** star and **Game settings** cog, the tags, **Tune game** / **Screenshots** (Screenshots in Spotlight only), the install path with the size of the whole game folder, **Open game folder** / **Open config folder**, then the links. Hide a game from its right-click menu.
- The game's name, with the **Game settings** cog right after it (see [below](#game-settings-)) and the **Tune** button (**Tuned** once a game is tuned; see [Tune presets](#tune-presets)).
- Install path, store and engine tags, graphics API and 32/64-bit tags, and mod author badges (click one to open the author's Ko-fi page where known). A controller icon beside 32-bit / 64-bit means [Gyro4All](#gyro4all-controller-gyro-aiming) is installed. A Graphics API you set yourself shows as **(override)**, and a **Launch args** tag appears when launch arguments are set.
- **▶ Launch**, then the **HDR** and **RES** buttons (labelled **HDR on launch** and **Resolution switch** in Tabs and Spotlight). Purple means on. See [HDR auto-toggle](#hdr-auto-toggle).
- The [display mode](#display-modes-monitor--tv) switch, when display modes are on.
- Link buttons, shown when a page exists for the game: Nexus Mods, PCGamingWiki, ultrawide fix and Ultra+.
- In Classic+: **Hide/Show**, **Favourite**, **Config** (opens the game's config folder, where RHI can find it) and **Browse** (opens the game folder).
- Click the engine tag on a game whose Unreal version is unclear to switch between "Unreal Engine" and "Unreal Engine 5" (this controls [DOF Fix](#dof-fix)).

### Sections

In Classic+ the page has seven sections:

| Section | What's in it | Covered in |
|---|---|---|
| **Components** | ReShade, HDR mods, DOF Fix and frame limiters | [Part 4](#part-4-reshade-and-hdr-mods) |
| **Neural Rendering** | DLSS 5 tools | [Part 6](#neural-rendering-dlss-5) |
| **DLSS / Streamline** | DLSS versions, presets and render scale | [Part 6](#dlss--streamline) |
| **Driver Settings** | Per-game NVIDIA driver settings | [Part 6](#driver-settings) |
| **Experimental** | New features still being tested | [Part 8](#part-8-experimental) |
| **Management** | Remove and report tools | [Part 11](#management) |
| **Extras** | ASI Loader, OptiScaler, frame generation tools, BFI Presenter, HDR Bridge, DXVK and dgVoodoo2 | [Part 7](#part-7-extras) |

- Click a heading to collapse or expand its section.
- Drag the **≡** handle to reorder sections.
- A collapsed section shows a one-line summary, such as installed versions.

**Tabs** shows the same content as tabs, always in this order: **Overview**, Extras, DLSS / Streamline, Driver Settings, Neural Rendering, Experimental, Management. The Overview has a card for each component and an **At a glance** tile for every other tab. RHI remembers the tab you were on.

**Extras** has a **Detailed | Compact** switch in Tabs and Spotlight. Compact shows just each item's name, status and buttons; hover a name for its details.

### Component ⚙ menus

Every component row has a **⚙** with that component's settings for this game. In Classic+ it opens as a dialog, in Tabs right under the row, and in Spotlight in the side panel. Press **Esc** to step back out of it. Each ⚙ ends with an **Update All** row (**Include** / **Exclude**) that decides whether Update All touches that component in this game.

## Game settings ⚙

The cog beside a game's name, in every layout. It holds settings that apply to this game only.

| Group | Setting | What it does |
|---|---|---|
| **Game** | **Game name** | Type a new name and press Enter. **Reset** goes back to the detected name. Your settings move with the game. |
| | **Bitness** | Auto, 32-bit or 64-bit. Changing it uninstalls the game's components first, so they can be reinstalled with the right files. |
| | **Graphics API** | Auto, DirectX8 to DirectX12, Vulkan or OpenGL. Use it when a game supports more than one API or RHI detected the wrong one. Switching between DirectX and Vulkan changes how ReShade is installed. |
| **Launching** | **Launch executable** | The exe to start instead of the detected one. **Browse** to pick it. **Reset launch options** clears it and the arguments. |
| | **Launch arguments** | Command-line arguments used when you launch from RHI. Saves when you press Enter. |
| | **Install folder** | Shows the game's folder. **Change** points RHI at a different one, **Reset** goes back to the one RHI detected. See [When a game moves](#when-a-game-moves). |
| | **Display layout on launch** | Which displays are on while this game runs, or **Follow Settings**. See [Display layout on launch](#display-layout-on-launch). |
| | **Block Steam updates** | Steam games only. Makes the game's Steam app manifest read-only so Steam can't update the game, which keeps mods working until they're updated. Turn it off to let Steam update again. |
| **Overlay and display** | **RHI overlay** | Turns the [RHI overlay](#rhi-overlay) off for this game. Its hotkey then goes to the game. |
| | **Display modes** | **Choose...** opens this game's [display mode](#display-modes-monitor--tv) settings. |
| **Reset** | **Reset this game's settings** | Click **Reset** twice. Resets the name, bitness, Graphics API, ReShade channel, shaders and addons, DLL names, launch options, Update All choices, DXVK, DLSS and Neural Rendering presets and display mode, sets the HDR and RES buttons back to what Settings says, and turns the overlay back on. Vulkan games share one ReShade, so resetting the ReShade channel of one changes it for all of them. Your screenshot folder isn't affected. |

## Spotlight layout

Spotlight is built around the game you've picked.

- **Banner**: the game's artwork across the top, with its name, tags, links, Launch button and the HDR / Resolution toggles. With [achievements](#achievements) turned on, your progress and recent unlocks show under the Launch button. The pin there moves them into a [card of their own](#achievements).
- **Buttons beside the game's name**: the picture button opens the game's [screenshots](#screenshots), and the cog opens [Game settings](#game-settings-).
- **Cover shelf**: your games as a row of covers (or a grid, with the list at the side), with the search box, your collections, the filter button and the All / Installed / Favourites / Hidden switch. Scroll with the mouse wheel, or hold the left button and drag. Click a cover to select the game, double-click to launch it, right-click for the game menu. A game with an update shows a purple **Update** label.
- **Filters**: the button beside the view switch opens the engine, mod and saved-search filters in a small pop-up. Tick **Always show filters** there to keep the filter chips on the page instead.
- **Game list options** (the cog by the game counts):
  - **Games list**: above, below, left or right of the game page. The search box, filters and collections move with it. **On the page (movable)** turns the list into a box on the page like the cards: move and size it in [Edit layout](#edit-the-layout), for example under a banner that spans the whole window.
  - **Game page**: centred, on the left or on the right. Shown when the list is on the left or right.
  - **Cover size**: Small, Medium or Large.
  - **Slide-out panel**: comes in from the left or from the right.
  - **Cards**: keep something on show on the game page all the time (Time to beat, Play activity, Screenshots, News, Notes, Recent changes, About the game, Achievements, Console).
  - **Background & transparency** (via **Spotlight settings**): choose **Background bleed** (extends the game's banner artwork behind the window), **Fullscreen background** (one continuous image with no hero outline), or **Custom image** (any JPG, PNG, WebP or BMP from your PC, with an option to hide the hero banner art). Tune **Artwork brightness** and **Card opacity**, make the top/bottom bars or slide-over side panels translucent, or toggle **Hide scrollbars**.
  - **Edit layout**: move, size and hide the sections of the page, or choose **Move background** to drag and scroll-zoom each game's background artwork (double-click to reset). See [Edit the layout](#edit-the-layout).
  - **No background**: gives the list the page colour instead of its own panel.
  - **Saved layouts**: **Save current layout...** keeps the whole arrangement under a name. Pick a saved layout to switch back to it, or remove one with **Delete layout**.
- **What's installed**: a tile for ReShade, the HDR mod, RE Framework, DOF Fix and the frame limiter, with versions. Click **Show buttons** (or **Compact view** to switch back) right in the section header to toggle full component cards with Install, Info and ⚙ buttons directly on the page.
- **Tune this game**: six tiles, three per row (Extras, DLSS / Streamline and Driver Settings, then Neural Rendering, Experimental and Management), each with its summary. Click one and it slides in from the side.
- **Side panel**: the arrows at the top (or the **Left** / **Right** arrow keys) move to the previous or next section without closing it. **Esc** steps back out of it. Drag the panel's edge to make it wider or narrower (double-click to reset). A component's ⚙ opens in the same panel, with a back button. Click outside it or ✕ to close.
- **Resizing**: drag the banner's bottom edge, or the edge of the cover strip, to change their size. With the list on the left or right, dragging its edge shows more or fewer games side by side instead, and the covers keep their size. In a narrow window RHI shows fewer, so the game page keeps enough room. Double-click an edge to reset it. **Ctrl** + mouse wheel makes the part under the mouse larger or smaller: see [Sizes](#sizes).
- **Cards**: a card stays open on the game page, with its own scrolling and size. New ones start in a column on the right; with [Edit layout](#edit-the-layout) you can put them anywhere and change their width and height. In a narrow window they move under the Tune tiles.
  - **Time to beat**: how long the main story, the story with extras, and 100% take, and how far your own playtime gets you towards the next one. The times are averages of what players entered on IGDB; the card says how many players, and a game with only a few can be off. RHI downloads the list once a day while the card is on. Your playtime is Steam's, or RHI's own count for other stores. **Look up on HowLongToBeat** opens a search in your browser.
  - **Play activity**: when you last played, for how long in total, a chart of the last 30 days or 12 months, and your last ten sessions with their times. Hover over a bar for the exact time. RHI counts while the game is in front and RHI is open or in the tray; a break of more than 15 minutes starts a new session. Steam games played while RHI wasn't running show up as **From Steam**: the length comes from Steam's total, so the clock times aren't known. Nothing from before this version can be shown.
  - **Recent changes**: components installed, updated or removed for this game, changed DLSS and Streamline files, and updates of the game itself, with the old and new version. RHI looks once a minute, so it doesn't matter how something changed. Updates of the game are seen for Steam, Epic, GOG and Xbox games.
  - **News**: the game's last 20 posts from Steam. Click one to read it in your browser; posts with patch notes are marked **Game update**. For a game from another store RHI looks up the same name on Steam, so a game that isn't on Steam has no news.
  - **Notes**: your own notes for the game, the same ones as in the RHI overlay and **Game notes…** in the game menu. They save as you type.
  - **About the game**: description, release date, developer, publisher, genres, Steam reviews and Metacritic score, with links to the Steam page and the game's website. From Steam, in RHI's language where Steam has it.
  - **Screenshots**: the game's newest screenshots, with their number. Click one to open it, or right-click to set it as the banner, copy, show in its folder or delete it. New ones appear by themselves. It shows a row or two of the newest; as the last card in a narrow column, or with a height you set, it shows more and scrolls. **Show all** opens the **Screenshots** panel, where you can also choose another folder for the game.

### Edit the layout

Choose **Edit layout** in the games list's cog. Every section of the page gets an outline: the banner, **What's installed**, **Tune this game** and the cards you've turned on.

- **Move**: drag a section anywhere on its outline, the banner included. A line or a shaded area shows where it will go.
  - **Above or below** another section: drop it on that one's upper or lower half. It gets the same width.
  - **Beside one section**: drop it on that one's left or right part. Only that section makes room.
  - **A column of its own**, from the top of the page to the bottom: drop it right at the left or right edge of a column, or past the edge of the page. Everything else makes room. This is how you get cards on both sides with the page in the middle.
  - **In free space**: it gets that space, and nothing else changes.
- **Size**: drag the line beside a section to change its width. With free space beside it only that section changes, so you can also stretch it under a shorter column. Between two columns the whole line moves; hold **Shift** to move only the part beside that section. The line under the banner or a card changes the height (**Time to beat** is as tall as what's in it), and the line outside the page changes the page's width. Double-click a height or page line for automatic.
  - A height snaps to the bottom of the window and to the end of the sections beside it, so it's easy to fill the window without a scroll bar.
  - Without a height of their own, long lists such as Achievements and News use the space that's left.
- **Hide**: ✕ on a section. **Add section** in the bar at the bottom brings it back. While it's hidden, the sections beside it use its space. The banner can't be hidden, because it has the Launch button.
- **Undo** takes back one change at a time, **Reset layout** puts everything back where it started, and **Done** (or **Esc**) finishes. Changes are saved as you make them. If the bar is in the way, drag it somewhere else.
- **Controller**: the D-pad goes from section to section. **A** picks one up, the D-pad goes through the places and **A** puts it down (**B** cancels). **LB** / **RB** change the width, **LT** / **RT** the height, **X** hides, **Y** undoes and **B** finishes.
- **Keyboard**: arrow keys, **Enter** to pick up and put down, **Delete** to hide, **Ctrl + Z** to undo.

The layout is used for every game. When the window is too narrow for sections side by side, they're shown under each other, the banner's column first, until there's room again. Until then you can only move sections above or below each other.

### Artwork

RHI picks the first of these that exists for each game:

1. An image you chose yourself.
2. The cover and banner you set for the game in your Steam library (including non-Steam games you added to Steam).
3. Steam's store artwork.
4. The top-rated image on SteamGridDB (needs your own free API key).

To choose your own:

1. Right-click a cover or the banner and open **Artwork**.
2. Pick **Set custom cover...** or **Set custom banner...** to use an image file, or **Browse covers...** / **Browse banners...** to pick one from SteamGridDB.
3. **Use Steam cover** / **Use Steam banner** puts Steam's back.

For SteamGridDB, get a free key and paste it into Settings → Accounts & Data → **Artwork** → **SteamGridDB API key**. The two artwork sources can be turned off in the same card.

## Game collections

Collections are your own lists of games, like Racing or Souls-likes. They work in every layout, and a game can be in as many as you like.

**Add a game to a collection**

1. Right-click the game (X on a controller) and choose **Add to collection**.
2. Tick a collection, or pick **New collection…**.

**Show a collection**: your collections are buttons above the game list (beside the search box in Spotlight). Click one to show only its games; click it again to show everything.

**Manage collections**: click **Manage** (after **+ Collection**), or right-click a collection. In the window:

- On the left: **New**, **Rename**, **Move up**, **Move down** and **Delete**. Deleting a collection never removes any games.
- On the right: tick games in or out, with a search box and an **In collection** / **All games** switch. **Add all** and **Remove all** apply to everything the search finds.
- Games RHI no longer finds are listed so you can tidy them away.

**Several games at once** (Classic+ and Tabs): select them with Ctrl or Shift click, right-click one, then **Add to collection** or **Remove from collection**.

## Controller support

In Spotlight you can use an Xbox, PlayStation or Steam controller. PlayStation controllers (DualShock 4, DualSense and DualSense Edge, over USB or Bluetooth) work with nothing extra to install. Steam Controllers work by USB or wireless dongle; this is still a work in progress.

| Button | What it does |
|---|---|
| D-pad / left stick | Move around |
| A (✕) | Select. On a cover, moves to its Launch button |
| B (○) | Back: closes a menu, dropdown, dialog, the side panel or Settings |
| Y (△) | Launch the game |
| X (□) | Open the game menu (on a collection button: the collection's menu) |
| LB / RB (L1 / R1) | Previous / next game. In the side panel or Settings, previous / next section |
| LT / RT (L2 / R2) | Skip 10 games back / on (hold to keep going) |
| View (Share / Create) | Open or close Filters |
| Menu (Options) | Open or close Settings |
| Right stick | Scroll |
| Left stick click | Switch between All, Installed and Favourites |
| Right stick click | On the game list with collections: the next collection. Otherwise: back to the game's cover |

- The focused item gets a blue outline, and button hints in the bottom bar show what each button does where you are.
- Dropdowns open on the current choice; A picks, B closes without changing anything. Left and Right change a slider. Text boxes can't be typed into with the controller.
- When a game you started from RHI closes, RHI comes back to the front with the game's cover selected.
- The controller only works while RHI is the active window, so it never does anything in RHI while you're playing.
- Turn it off in Settings → General → Windows and Admin Mode → **Controller support**.

## Colours and sizes

All in Settings → General → **Language and appearance**.

**Colour theme**: pick **Default**, **OLED Black**, **Midnight Blue**, **Ember**, **Forest**, **Kiro**, **Slate**, **High Contrast** or **Colour-blind Friendly**. RHI changes colour straight away. Colour-blind Friendly swaps the green, purple, amber and red status colours for blue, pink, yellow and orange.

**Your own colours**:

1. Set **Theme** to **Custom**.
2. Click **Start from a theme...** to begin from a built-in one.
3. Change the colours under **Look** (background, panels, text, accent, buttons) and **Status colours** (installed, update available, warning, error). A small preview of a game page shows the result, and RHI warns you if text would be hard to read.
4. **Share theme** copies your theme as a line of text (`RHI-THEME:...`). **Import theme...** applies a code someone shared. **Reset to default** undoes your changes.
5. **Save theme...** keeps your colours under a name. Imported codes are saved too (name them in **Import theme...**, or untick **Add to saved themes**). Saved themes appear in the **Theme** list after the built-in ones and in **Start from a theme...**, and the **Saved themes** list under the buttons lets you use, rename or delete each one.

### Sizes

Each from 50% to 200% in 5% steps:

- **Interface size**: makes everything in RHI smaller or larger without changing Windows' scaling, for TVs and high-DPI screens. You can also hold **Ctrl + Shift** and turn the mouse wheel.
- **Top bar size**: the top bar on its own. You can also drag its bottom edge.
- **Top bar in title bar**: puts the top bar where the Windows title bar was, so the window gains a row of height. Windows' minimise, maximise and close buttons stay at the top right; drag the bar's empty space to move the window. Off by default.
- **Game list size** (Classic+ and Tabs): the list's text, rows and width together. You can also drag its right edge.

Double-click an edge to reset its size.

You can also size each part on its own with the mouse: hold **Ctrl** and turn the mouse wheel over the games list, the game page, Spotlight's slide-out panel, a card, the top bar, the bottom bar or Settings. Only that part changes, and RHI remembers it. The game page has its own size in each layout. **Ctrl + 0** puts the part under the mouse back to 100%, and **Reset all sizes** (Settings → General → **Language and appearance**) puts everything back.

## Language

RHI can be shown in **English**, **العربية** (Arabic), **Deutsch** (German), **Español** (Spanish), **Français** (French), **Malti** (Maltese), **Polski** (Polish), **Português (Brasil)** (Brazilian Portuguese), **Русский** (Russian), **Scots** and **简体中文** (Simplified Chinese). Pick one in Settings → General → **Language and appearance**, or on the first-run screen; RHI restarts once. If you've never picked one, RHI follows your Windows language.

- Switching language never changes how your games are set up.
- Game and mod names, the FAQ, logs, Copy Report and text from RHI's online data stay in English, and anything not translated yet shows in English.
- Languages update by themselves: new languages and fixes download from GitHub without an RHI update. A new language shows in the list straight away; changes to the one you use show from the next start.
- **Help → Guide** opens this guide in French when RHI is in French, and in English otherwise.
- **Translate RHI**: a language is one text file, made in your web browser on GitHub. Put your file in RHI's `Languages` folder (`%LOCALAPPDATA%\RHI\Languages`) to try it first. See [docs/translating.md](translating.md). Translators are credited on the About page.

## Status bar

- **Left**: what RHI is doing, or when it last checked for updates and when the next check runs.
- **Centre**: an anti-cheat reminder (controller hints take its place while you use a controller).
- **Right**:
  - **N new games found in your custom folders · Review**, when RHI has found games in your [custom game folders](#custom-game-folders).
  - **Console**: opens the built-in Console (**Ctrl + `**), where you can filter and search the last 2,000 log lines (or **Errors & warnings**) and run `RHI.Cli` commands directly or from dropdowns.
  - The **version number**. Click it to check for an app update.
  - **Patch Notes**, **MOTD** (shows the message of the day again) and **Updates** (a dated history of every component update, with old → new versions, and any [pulled releases](#when-an-author-pulls-a-release)).

## Back, Forward and keyboard

- **Back / Forward**: your mouse's Back and Forward buttons, or **Alt+Left** / **Alt+Right**, move through pages, games, Tabs sections, Spotlight panels and Settings sections, like a web browser.
- **Esc** steps back out of ⚙ settings panels and Spotlight's side panel.
- **Left** / **Right** step between Spotlight sections.
- Click outside any dialog that can be closed (or press mouse Back) to close it.

---

# Part 3: Your game library

## Supported stores

| Store | How it's detected |
|---|---|
| Steam | `libraryfolders.vdf` and the app manifests in every library folder |
| Epic Games | The launcher's manifests and install list |
| GOG | Registry |
| EA App | Install records |
| Ubisoft Connect | Registry and install folders. Ubisoft games use their folder name (for example `Watch_Dogs2`) |
| Xbox / Game Pass | The games the Xbox app lists |
| Battle.net | Install records |
| Rockstar | Install records |

Steam tools, soundtracks and DLC, and optional Xbox packages, aren't listed as games.

Every launch shows your saved library first, then rescans the stores and merges in new games. Games that disappear from a scan (for example on a disconnected drive) stay in the list. If one store fails, the others are still scanned.

## Engine detection

RHI identifies the engine from the game's files:

- **Unreal Engine**: UE4/UE5 folder layout, with the version read from the game's files where possible. UE1 to UE3 games show as **Unreal (Legacy)**.
- **Unity**: `UnityPlayer.dll` and Unity data folders.
- **RE Engine**: RE Engine data files.
- **Other**: anything else. RHI then uses PCGamingWiki data or its remote manifest to label the engine where it can (Frostbite, REDengine, Source and so on).

## Graphics API detection

RHI reads each game's executable to find its graphics API and bitness. Tags: **DX8**, **DX9**, **DX10**, **DX11**, **DX12**, **VLK** (Vulkan) and **OGL** (OpenGL), combined when a game uses more than one (`DX11/12`). Unity games are read from their `boot.config`. When the executable can't be read, RHI uses PCGamingWiki data, and when PCGamingWiki lists only Vulkan or only OpenGL for a game, that wins over what the files say (a helper program can make a Vulkan game look like DirectX 12).

The API decides the ReShade file name, whether DXVK and generic Luma are offered, and which Neural Rendering methods suit the game. If it's wrong, set **Graphics API** in the [Game settings ⚙](#game-settings-).

## Adding a game manually

1. Click the green **+** next to the search box and choose the game's `.exe`. Or drag the `.exe` onto the window.
2. Give it a name and click **Add Game**.

Manually added games show the store **Manual**. The new game opens straight away.

## Custom game folders

For DRM-free and other non-store games, tell RHI where you keep them.

1. Open Settings → Tools & Maintenance → **Game library**.
2. Click **Add folder** and pick the folder you keep games in. Each folder inside it is treated as a game. You can also add a single game's folder.
3. When RHI finds new games, **N new games found in your custom folders · Review** appears in the status bar. Click **Review**.
4. Tick the games to add, fix any names and check the exe. RHI picks the most likely exe and says **Check the exe** when more than one looks like the game.
5. Click **Add selected**. **Ignore selected** stops those games being offered again; **Not now** closes the list.

RHI checks the folders when it starts, on Refresh and when you click **Scan now**. Games are never added without asking. **Forget ignored games** lets ignored games be offered again.

## Removing a game from RHI

**Management → Remove from RHI** takes a game out of every list, including Hidden, and it doesn't come back when RHI scans your games.

- If components are installed, tick **Also uninstall all RHI-managed components from game folder** to remove them. Otherwise they stay in the game folder and RHI stops updating them.
- To bring a game back: Settings → Tools & Maintenance → **Game library** → **Removed games**, then **Restore**.
- A game you added yourself is deleted instead; add it again to get it back.

## Uninstalling a game

Right-click a game and choose **Uninstall game…** to uninstall the game itself.

**Steam games**: RHI does everything. It closes Steam if it's open, uninstalls the game's components, moves the whole game folder (with any mods, screenshots and saves in it) to the Recycle Bin and opens Steam again. Empty the bin to free the space; Windows asks first if the folder is too big for it. Tick **Let Steam uninstall it instead** to use Steam's own uninstall. RHI also leaves it to Steam while a Steam game is running, or when two games share a folder.

**Other stores**:

1. RHI shows what will happen. **Delete what's left in the game folder** is ticked; untick it to keep mods, screenshots and saves that are stored there.
2. GOG and Xbox games are uninstalled straight away. For Epic, EA app, Ubisoft Connect, Battle.net and Rockstar, the store or the game's uninstaller opens and asks you to confirm. If you cancel there, nothing changes in RHI.
3. Once the game is gone, RHI uninstalls its components, takes the game off the list and moves what's left of the folder to the Recycle Bin.

- Keep RHI open until it's done. RHI waits up to 30 minutes; right-click the game and choose **Stop waiting for the uninstall** to end that sooner.
- The folder is kept if another game uses it, or if the game's files are still there.
- Your RHI settings and notes for the game are kept in case you install it again.

## Renaming, hiding and favourites

- **Rename**: [Game settings ⚙](#game-settings-) → **Game name**, then press Enter. Your settings move with the game.
- **Hide** and **Favourite**: the right-click menu, or the header buttons (Hide: Classic+ only). Saved per game and store.
- Some multi-game folders are split into separate entries by RHI's remote manifest.

## When a game moves

- **Install folder** in the game's settings (⚙ next to its name) points RHI at the right folder with **Change**. **Reset** goes back to the one RHI detected.
- After either, RHI offers to move the game's mods, settings and presets to the new folder. When RHI corrects a folder itself, it moves them automatically. Nothing is moved while the game is running.
- **Game Pass games** installed to an Xbox games folder (the Xbox app's default) use that folder, which doesn't change when the game updates, so installed mods stay recognised. RHI can't write inside `C:\Program Files\WindowsApps\`.

## Fully refresh one game

When only one game looks wrong (a component shown as installed that isn't, or the wrong engine, graphics API or DLSS files), select it, hold **Shift** and click the Refresh button. After you confirm, RHI:

- forgets everything it remembers about the game's folder and looks for the folder again,
- detects its engine, graphics API and DLSS / Streamline files again,
- checks each component shown as installed, and clears the ones whose files are gone,
- puts back any of the game's shaders and addons that are missing.

Nothing is uninstalled, the game's settings and mods are kept, and your other games aren't touched. The bottom bar then says what changed. Close the game first if it's running.

---

# Part 4: ReShade and HDR mods

## Tune presets

**Tune** sets a game up in one click. It's the button beside the game's name, in every layout.

1. Click **Tune**. With several presets shown, it opens a menu to pick one.
2. RHI shows what the preset will do in this game, and what it skips and why (no RenoDX mod for the game, no DLSS file, already installed...).
3. Confirm, and RHI installs and applies everything in the preset. The button now reads **Tuned**.

**Update it**: after you edit a preset, click **Tuned** on a game tuned with it. When the game no longer matches the preset, RHI lists the differences and offers **Update**, which applies only those. It also offers newer DLSS files when the preset uses Newest.

**Undo it**: click **Tuned** and choose **Remove tuning**. RHI takes out only what Tune added and puts back the DLSS files and NVIDIA settings it changed. Anything you installed yourself stays.

**RHI Tuned**, the preset RHI comes with: ReShade, RenoDX, ReLimiter, the newest DLSS (Super Resolution, Ray Reconstruction, Frame Generation) and Streamline files, DLSS presets M (Super Resolution), F (Ray Reconstruction) and B (Frame Generation), and DOF Fix on eligible Unreal Engine games.

**Your own presets**: Settings → Launch & presets → **Tune presets**. A preset can include:

- ReShade, an HDR mod (RenoDX, Luma, or RenoDX with Luma for games without a RenoDX mod) and a frame limiter (ReLimiter or Display Commander);
- **DOF Fix** on eligible Unreal Engine games;
- any of the Extras, with the DLL name, DXVK variant or dgVoodoo2 version to use;
- a Neural Rendering method, or **Auto** (GITC Uplift);
- DLSS and Streamline versions (or your own files from RHI's Custom folder, or the NVIDIA Override for DLSS), DLSS presets and render scale;
- every driver setting from a game's Driver Settings section, including **Multi Frame Generation (RTX 50)**: FG Mode, Frame Count (Fixed), Dynamic Max Frame Count and Dynamic Target Frame Rate. FPS limit and Dynamic Target Frame Rate have the same VRR caps as the game page, plus **Custom...** (20-1000).

Presets are edited with **Edit...**, and the **⋯** menu renames, moves, hides and deletes them (RHI Tuned can be reset instead). The same card can turn the Tune button off. Type `Tuned` in the search box to list the games you've tuned.

## Components

The **Components** section lists, in order:

- **RE Framework** (RE Engine games only)
- **ReShade**
- **HDR Mods**: **RenoDX HDR** and **Luma** (when a Luma mod exists)
- **Recommended**: **DOF Fix** (eligible Unreal Engine 5 games)
- **Frame limiters — Choose one**: **ReLimiter** and **Display Commander**

### Row controls

Each row has a status label, **Info**, an install button, **⚙** (settings) and **✕** (uninstall).

- **Status**: the installed version in green (click it to open the release page), a purple **Update** when one is available, or **Ready** when not installed. Choices you've made for the component (a ReShade channel, a DLL name, left out of Update All) show beside it.
- **Install button**: **Install**, **Reinstall**, **Update** (purple) or **Installing...**.
- **Info**: blue when there's information for this game. A **◄** on the install button means Info has notes worth reading first.

### What needs what

- RenoDX, ReLimiter, Display Commander, DOF Fix and MFG Unlock need ReShade. Click **Install** on any of them and RHI installs ReShade first if it isn't there (and RE Framework before ReShade on RE Engine games).
- Luma adds ReShade itself as part of its install.
- ReLimiter and Display Commander can't both be installed in one game.
- On ReShade's **No Addons** channel, RenoDX, ReLimiter and Display Commander aren't available.

## Anti-cheat and VAC warnings

Mods are for single-player games. RHI helps you avoid trouble in three ways:

- **Hidden games**: games whose publisher bans ReShade are hidden from RHI entirely, so neither RHI nor Tune offers to install anything there (currently Wargaming's games: World of Tanks, World of Tanks Blitz, World of Tanks: HEAT, World of Warships, World of Warships: Legends and World of Warplanes).
- **Anti-cheat list**: games on RHI's anti-cheat list get a warning before installing, and some tools (HSF, DXVK, the Experimental tools) are blocked in them.
- **Valve Anti-Cheat (VAC)**: RHI reads Steam's local cache to spot Steam games protected by VAC. Before installing anything into one, it shows a **Continue / Cancel** warning, once per game. Tick **Don't show this again** to skip it for that game.

## ReShade

RHI replaces the ReShade installer. It downloads ReShade with addon support from reshade.me, and the Nightly build from ReShade's GitHub builds.

### File name

RHI names the ReShade DLL from the game's API and bitness:

| Game API | ReShade file |
|---|---|
| DX10 / DX11 / DX12 | `dxgi.dll` |
| DX9 | `d3d9.dll` |
| DX8 | `d3d8.dll` |
| OpenGL | `opengl32.dll` |
| Vulkan | ReShade's shared Vulkan layer (see [Vulkan games](#vulkan-games)) |

- Some games get a different name from RHI's manifest when their mod needs it (for example `dinput8.dll` in 007 First Light).
- To choose your own, use ReShade ⚙ → **Setup** → **ReShade DLL name**.
- If OptiScaler or Display Commander already uses ReShade's name, RHI installs ReShade as `ReShade64.dll` / `ReShade32.dll` so they can load it.
- If the game folder already has a file with that name that isn't ReShade (DXVK, Special K, ENB, another mod), RHI warns you and asks before replacing it. Anything it replaces is backed up and put back on uninstall.

### ReShade ⚙

| Group | Setting | What it does |
|---|---|---|
| **Setup** | **Graphics API** | The same setting as in Game settings ⚙. |
| | **ReShade channel** | See the table below. |
| | **ReShade DLL name** | The file name ReShade uses in this game. Not for Vulkan games. |
| | **Load ReShade as ASI** | Renames ReShade to `ReShade64.asi` / `ReShade32.asi` so an ASI loader loads it. The `.asi` name then shows next to ReShade's version. RHI doesn't install an ASI loader for you; add one from [Extras](#part-7-extras). Not for Vulkan games. |
| **Shaders and addons** | **Shaders** | Global, Custom, Select, Global + Select or Off. See [Per-game shaders](#per-game-shaders). |
| | **Addons** | Global, Select, Global + Select or Off. See [Per-game addons](#per-game-addons). |
| | **Select ReShade Preset** | Copies preset files to the game. See [ReShade presets](#reshade-presets). |
| **Hotkeys** | **Overlay Key**, **Screenshot Key** | This game's keys. Click **Apply** after setting each. |
| **Updates** | **Update All** | Include or Exclude this game's ReShade. |
| | **Keep ReShade.ini updated** | **No** means RHI never changes this game's `reshade.ini`, on install, update or any "write to all games" button. |
| **Files** | **Deploy ReShade.ini** | Merges RHI's template into the game's ini, with your hotkeys, screenshot folder and peak brightness. Settings only in the game's ini are kept. |
| | **Select ReShade.ini** | Replaces the game's ini with one of your own. See [Your own ReShade.ini files](#your-own-reshadeini-files). |
| | **Deploy ReShadePreset.ini** | Copies `%LOCALAPPDATA%\RHI\inis\ReShadePreset.ini` to the game. |
| | **Open ReShade.ini**, **Open ReShade.log**, **Copy ReShade.log** | |

### ReShade channel

| Channel | What it does |
|---|---|
| **Stable** (default) | The latest release with addon support. |
| **Nightly** | The latest development build. Only downloaded again when it changes. |
| **Async** | [MohannedElfatih's ReShade Async](https://github.com/MohannedElfatih/reshade/releases) builds, downloaded on demand and automatically checked for updates whenever new releases are posted (works for both DirectX and Vulkan games). |
| **Custom** | Your own ReShade DLL. Put it in `%LOCALAPPDATA%\RHI\Custom\ReShade\` and choose it in the dialog. If you replace the file, RHI redeploys it on the next refresh or update check. |
| **No Addons** | Standard ReShade without addon support. Switching removes addon ReShade, RenoDX, ReLimiter and Display Commander. Shaders still work. |
| **Legacy...** | Pick an older version. Legacy games are left out of ReShade updates. |
| **Legacy No Addons...** | Pick an older version without add-on support. Like No Addons, it removes RenoDX, ReLimiter and Display Commander from the game; like Legacy, the game is left out of ReShade updates. Not offered for Vulkan games. |

Games whose anti-cheat blocks addon ReShade get **No Addons** automatically, once (currently HELLDIVERS 2). If you switch such a game back, your choice stays.

### Settings for every game

In **Settings → ReShade, RenoDX & Luma → Keys, screenshots and brightness**:

- **Overlay key** (Home by default) and **Screenshot key** (Print Screen).
- **Screenshot folder**, and **Folder per game** to give each game its own subfolder.
- **Effect list style**: Tabs or Tree.
- **Built-in add-ons**: RHI turns ReShade's own Generic Depth and Effect Runtime Sync add-ons off by default. **Enabled** keeps them on (depth-based shaders need Generic Depth).
- **ReShade menu position**: **Left** or **Right** docks ReShade's menu on that side of the screen in every game; **ReShade default** leaves each game's layout alone. A game where you undocked the menu or arranged it another way keeps your layout.
- **Startup banner**: **Hidden** removes the text ReShade shows at the top of the screen when a game starts. Needs ReShade 6.9 or newer; a small spinner can still appear while effects load.
- **Write these to all games** applies the above everywhere now.
- **Peak brightness**: your display's peak in nits (type it or click **Auto**). RHI writes it to RenoDX's presets on install, update and ini deploy, and to Luma when it installs Luma. The ⚙ chooses whether that happens automatically and which presets (1, 2, 3) get it. **Write peak brightness to all games** writes it everywhere now, including every game where RHI installed Luma (running games are skipped). With NR Nexus 2.2.0+, choose **Auto** and apply to follow the display the game actually uses, or enter a numeric override. An explicit Display Mode takes priority over the global value; **Custom** peak set within NR Nexus always takes priority. Running Nexus games are skipped.

The "write to all games" buttons skip hidden games and games with **Keep ReShade.ini updated** set to No. The `reshade.ini` template lives in `%LOCALAPPDATA%\RHI\inis\`; you can edit it and RHI won't overwrite your changes.

## RenoDX

[RenoDX](https://github.com/clshortfuse/renodx) mods replace a game's tonemapping to give true HDR output. They load as ReShade addons.

### How a game gets its mod

RHI matches each game by name against its database of RenoDX mods (the **RHI Database**; you can switch to the **RenoDX Wiki** in Settings → Accounts & Data → **Mod data source**).

When a game has no mod of its own:

| Game | Fallback |
|---|---|
| Unreal Engine 4/5 | **UE Extended** (Marat's addon). Games with native HDR get **UE Extended Native HDR**. |
| Unity | **Generic Unity** (NotVoosh's addon). RHI also writes per-game settings from the database. |
| Source engine (games in the Source list) | **Generic Source Engine**. See [Source engine games](#source-engine-games). |

- Some mods are hosted outside GitHub. For these the button reads **Download from Nexus Mods** (or **Download from Discord**) and opens the page. After downloading, drop the file on RHI.
- **With a Nexus Mods API key** (Settings → Accounts & Data → [Nexus Mods](#accounts--data)): a Premium account downloads and installs the mod right inside RHI. A free account opens the exact file's download page, so you only have to click Download once.
- The ✓ or 🔨 next to the installed addon name shows whether the mod is complete or still in progress.
- **Wrong mod, or none?** Open RenoDX ⚙ → **Mod matching** and type the exact mod name in **Wiki mod name**. To stop a game matching at all, set **Wiki lookup** to **Ignore wiki**.

### RenoDX ⚙

Rows appear only when they apply to the game.

| Group | Setting | What it does |
|---|---|---|
| (top) | **UE-Extended** | Switches between UE-Extended and the generic Unreal addon. |
| | **Max Nits** (with **Auto**) | Peak brightness for this game only, written to every RenoDX preset in its `reshade.ini`. |
| | **Engine.ini HDR** | Writes Engine.ini HDR settings for Unreal games without an in-game HDR option. Turn it off for SDR. |
| | **LUT Update Every Frame** | |
| | **Upgrade Path** | HDR / Off or SDR / On, for mods that have it. |
| **Compatibility** | The mod's compatibility settings | Dropdowns for the RenoDX compatibility keys in this game's `reshade.ini` (swapchain proxy, encoding, format and so on). Run the game once with RenoDX installed to generate them. |
| **Presets** | **Export Presets**, **Import Presets** | Saves this game's RenoDX presets to `RHI-RenoDX-Preset.txt` in the game folder and copies them to the clipboard, or restores them. |
| **RTX HDR**, **Auto HDR** | **Enable RTX HDR**, **Enable Auto HDR** | See [RTX HDR and Auto HDR](#rtx-hdr-and-auto-hdr). |
| **Mod matching** | **Wiki mod name**, **Wiki lookup** | See above. |
| **Updates** | **Update All** | Include or Exclude this game's RenoDX. |

### UE-Extended setup

When UE-Extended is installed, RHI:

- adds the `[renodx]` keys it needs to `reshade.ini` (only missing keys; yours are kept);
- writes the HDR keys to the game's `Engine.ini` and makes the file read-only so the game doesn't overwrite it.

Turning UE-Extended off removes these changes.

### Source engine games

RenoDX's Source engine mod installs in one click for the games in the Source list (Half-Life 2, Portal, Portal 2, Left 4 Dead 2, Team Fortress 2, Garry's Mod and more). These games show a **Source Engine** tag.

1. Click **Install** on the RenoDX row. A dialog explains the setup first.
2. RHI installs ReShade as `d3d9.dll`, DXVK loaded through ReShade, and the `reshade.ini` and `dxvk.conf` settings, in the right folder (`bin` for 32-bit games, the main folder for 64-bit; Garry's Mod gets both).
3. RHI adds `-insecure` to the game's launch arguments in RHI. **This turns VAC off, so don't join VAC-secured servers while the mod is installed.** If you start the game from Steam, add `-insecure` to its launch options there too.
4. In the game, set **High Dynamic Range** to **Full** in the advanced video settings.

Uninstalling removes all of it. While the mod is installed, the separate [DXVK](#dxvk) row isn't offered, since the mod brings its own.

### Batman: Arkham City

boostedwarr's RenoDX mod, with DLAA and FSR anti-aliasing, installs from the RenoDX row. RHI adds the DLSS and FSR files it needs and sets the game's launcher options for it (DirectX 11, MSAA and FXAA off, Depth of Field on). A pop-up before the install explains what to do in the game. Uninstalling removes everything RHI added; the launcher options stay as they are.

## RTX HDR and Auto HDR

Both are alternatives to a RenoDX mod, so turning either on **uninstalls RenoDX** for that game. Only one of the two can be on at a time. Both are in the RenoDX ⚙.

### RTX HDR

NVIDIA's driver-level SDR-to-HDR conversion. It needs an NVIDIA RTX card. The NVIDIA App isn't needed: RHI turns RTX HDR on in the driver itself (the profile's Driver Flags). Writing that needs admin rights, so Windows asks for them unless Admin Mode is on.

1. Open RenoDX ⚙ and set **Enable RTX HDR** to **On**. RHI writes starting values to the game's NVIDIA profile, using your global peak brightness, and turns it on in the driver (no debanding).
2. The install button becomes **Configure RTX HDR**. Click it for the settings:
   - **Peak Brightness**: 400 to 2000 nits.
   - **Contrast**: −100 to +100, with Gamma 2.0 / 2.2 / 2.4 shortcuts.
   - **Middle Grey**: 10 to 100, or **Auto**.
   - **Saturation**: −100 to +100.
   - **Debanding**: none, low or high, plus indicator modes. Without Admin Mode, Windows asks for admin rights when it changes.
   - **Save as Default** / **Set Default** keep and reuse your preferred values.

Turning RTX HDR off removes its settings from the profile.

### Auto HDR

Windows 11 Auto HDR, forced on for this game. It works on any graphics card, even with Windows' global Auto HDR setting off.

1. Open RenoDX ⚙ and set **Enable Auto HDR** to **On**.
2. The install button becomes **Configure Auto HDR**, with a **Brightness** slider from 0 (no boost) to 100.

Changes take effect the next time the game starts.

## Luma Framework

[Luma](https://github.com/Filoppi/Luma-Framework) mods rebuild a game's rendering for HDR, often with DLSS support added.

**Which games get Luma**

- **Named mods** from the Luma wiki, GitHub releases and Nexus Mods. Nexus-only mods show **Get on Nexus Mods**; with a [Nexus Mods API key](#accounts--data), Premium accounts download and install them inside RHI, and RHI compares the files on Nexus with the one you have, so an edit to the mod's page doesn't show as an update. Mods shared on Discord (such as *Resident Evil 4 (2005)*) show **Get on Discord**, which opens the Discord app if it's installed, or your browser otherwise.
- A wiki entry with a year in its name only matches the game from that year, so *Resident Evil 4 (2005)* doesn't match *Resident Evil 4 (2023)*.
- **Generic Luma** for every Unreal Engine 4 game (they all include a DirectX 11 renderer) and other DX11 Unreal Engine games, including Legacy Unreal. UE5 games only get it if you set their Graphics API to DirectX11. Games the Luma wiki marks as incompatible are skipped.

**Installing**: click **Install Luma**. ReShade doesn't need to be installed first. RHI:

1. Extracts the mod into the game folder. If that would replace OptiScaler, DXVK, Special K or ENB, it asks first and keeps a backup.
2. Deploys its newest `nvngx_dlss.dll`, backing up the game's own.
3. Installs or sets up ReShade and `reshade.ini` for Luma, with your peak brightness.
4. Installs dgVoodoo2 on DX9 games that need it.
5. For generic Luma: applies the Engine.ini keys and launch arguments from the Luma wiki, plus TAA settings.

The version shows as **Build N**. A Luma mod installed by dropping an archive can't be reinstalled automatically: drop the archive onto the window again.

**Luma ⚙**: **Update All** (Include or Exclude). Unreal Engine games also have **HDR on First Boot** (Default / Off / On) and **TAA Settings** (Off / On).

**Luma's standalone builds**: Luma's newer builds are the game's `dxgi.dll` themselves and load ReShade from beside them. RHI recognises them by itself (from the Luma row or a dropped archive), keeps the game's own `dxgi.dll` as a backup, and puts ReShade beside it as `ReShade64.dll` (`ReShade32.dll` in 32-bit games). In those games OptiScaler, DXVK, Display Commander, the Extras and Custom DLLs don't take `dxgi.dll`. RenoDX may not work alongside them, because Luma does the HDR itself: RHI leaves RenoDX installed but turns its row amber and says why.

**Luma with RenoDX**: RHI lets you install both in the same game. Most games only need one of them; check the mod's **Info** if you're not sure.

**Luma repository**: in **Settings → ReShade & Luma**, you can switch between **Official (Filoppi)** (`Filoppi/Luma-Framework`) and **Izueh (experimental)** (`Izueh/Luma-Framework`).

**Uninstalling** removes Luma's files, restores the original `nvngx_dlss.dll`, and removes the launch argument and Engine.ini keys it added. ReShade and your own shaders stay.

## RE Framework

For RE Engine games (Resident Evil, Monster Hunter, Devil May Cry, Street Fighter 6 and others), [RE Framework](https://github.com/praydog/REFramework-nightly) is installed as `dinput8.dll` and must be installed before ReShade. RHI downloads the nightly build and keeps it updated.

- If another mod already uses `dinput8.dll` in the game, RHI tells you instead of overwriting it.
- On some games with OptiScaler installed, RHI switches RE Framework to the PD-Upscaler build.
- **⚙ → Files → Delete _storage_ folder** clears RE Framework's saved data for the game.

## DOF Fix

A fix for the depth of field in Unreal Engine 5.0 to 5.6 games. It appears under **Recommended** for 64-bit UE 5.0 to 5.6 games and any game RHI's manifest adds. It needs ReShade and is included in Update All. **Info** shows its release notes.

If a game's engine tag just says "Unreal Engine", click the tag to mark it as Unreal Engine 5 and make DOF Fix available.

## Frame limiters

Two ReShade-addon frame limiters sit under **Frame limiters — Choose one**. Both:

- need ReShade with addon support;
- support 32-bit and 64-bit games;
- are kept updated and included in Update All;
- turn off the NVIDIA driver frame limit for that game when installed (uninstalling restores the global setting). To keep each game's own NVIDIA limit instead, set **Driver FPS limit on install** to **Leave alone** in Settings → Components → ReLimiter.

Installing ReLimiter also turns NVIDIA **Low Latency Mode** off for the game, because it conflicts with ReLimiter's frame pacing and can cause stutter.

### ReLimiter

[ReLimiter](https://github.com/RankFTW/ReLimiter) is a frame pacing limiter with an on-screen display.

**v3 and v4**

- On an NVIDIA card, every game gets **ReLimiter v4**. v4 is only tested in 64-bit DirectX 12 games, so the ⚙ says when it's untested in a game; pick v3 there if it doesn't work well.
- PCs without an NVIDIA card stay on the last v3 release.
- When a game moves between v3 and v4, it gets a fresh `relimiter.ini` from your template, and the old file is kept as a backup beside it.
- Installing v4 warns you first when Dynamic Multi Frame Generation is on in the game's driver settings, and shows one notice when a frame generation mod from Extras is installed (they aren't guaranteed to work together).

**ReLimiter ⚙**

| Group | Setting | What it does |
|---|---|---|
| **Version** | **Version** | **Automatic** (recommended), **v4 (latest)**, **v3 (final)** or any release. A game on a picked release is left out of updates until you choose Automatic again. Your settings are kept. |
| **Frame Limiter** | **Target FPS** | **Auto VRR** (follows your display's VRR range), a VRR cap for a common refresh rate, or **Custom...** (20 to 1000). |
| **Compatibility** | **DLSS Hooks** | Shows DLSS information on the on-screen display. Turn it off if a game crashes. |
| **Updates** | **Update All** | Include or Exclude. |
| **Files** | **Deploy relimiter.ini**, **Open relimiter.ini**, **Open ReLimiter log**, **Copy ReLimiter log** | |

**Settings for every game** (Settings → Components → ReLimiter):

- **Overlay key** (F12 by default), plus keys for **Previous OSD preset**, **Next OSD preset**, **Move OSD**, **Blackout other monitors** and **OLED Care**.
- **Target FPS**, **Shared presets** (all games share one on-screen display presets file) and **DLSS hooks**.
- **Pacing preference (v4)**: Lower latency, Balanced or Smoother. The same setting as in ReLimiter v4's own overlay.
- **PC Latency (PCL)**: v4 can show NVIDIA PC Latency on its overlay. Click **Allow PCL...**, accept the administrator prompt, then sign out of Windows and back in. It's done once for your Windows account.
- **Write to all ReLimiter games** puts these settings in every game with ReLimiter now.
- **Save to global relimiter.ini** saves them for new installs only, leaving games that already have ReLimiter as they are.

### Display Commander

[Display Commander](https://github.com/pmnoxx/display-commander) is an alternative limiter with display tools. It installs as `zzz_display_commander.addon64` / `.addon32` with `DisplayCommander.ini`.

**Display Commander ⚙** (change these with the game closed):

| Group | Settings |
|---|---|
| **Setup** | **DLL name** |
| **Frame Rate** | **FPS Limit**, **FPS Limiter Mode** (Display Commander's own limiter or NVIDIA Reflex), **Inject Reflex**, **Window Mode** |
| **Reflex** | **Auto Configure Reflex**, **Enable Reflex Sleep Mode**, **Use Reflex Markers**, **Generate Reflex Markers** |
| **Other** | **Win+Up grace time** |
| **Updates** | **Update All** |
| **Files** | **Deploy DisplayCommander.ini**, **Open DisplayCommander.ini** |

---

# Part 5: Shaders, addons and presets

## Shader packs

RHI manages 80 ReShade shader packs: every pack in the official ReShade installer plus popular community packs. Most are built in, and RHI's remote manifest adds more without an app update. Every pack has a **Details** link to its repository page.

| Category | Packs |
|---|---|
| **Essential** | Lilium HDR Shaders (needed for most HDR tools) |
| **Recommended** | crosire reshade-shaders, PumboAutoHDR, MaxG2D Simple HDR Shaders, clshortfuse ReShade shaders, RenoFX HDR Toolkit, UltraShade, QD-OLED APL Fixer, SD Shaders |
| **Extra** | Everything else, including iMMERSE, qUINT, METEOR, SweetFX, OtisFX, prod80, CorgiFX, ZenteonFX, Zenteon+, BaBa Shaders, CShade, CRT-Royale, VRToolkit, GShade-Shaders, LumaBoost, Glamarye Fast Effects, potatoFX, Shades by JakobPCoder, verfx, UniqFX, NiceGuy-Shaders, MLUT, ZN_FX, QuarkFX, Hybred-Shaders, Occult-Box, LXAA, RCAS, PSMAA, CRT-Standalone, Sony Megatron CRT, CRT-Dusha, Bandither, Authentic GBC, reshade-xhair, BurnInDim, Accessibility Shaders and more |

### Choose which shaders every game gets

1. First decide how RHI handles shaders, in **Settings → ReShade, RenoDX & Luma → Shaders and addons → Shaders**:
   - **RHI Managed**: RHI deploys your selected packs to every game.
   - **Custom**: RHI deploys only your own shaders.
   - **Off**: RHI doesn't deploy shaders unless a game has its own setting.
2. Click **Shaders & Addons → Global Shaders** on the top bar.
3. Tick the packs you want. Packs are cards with their full description; a selected pack is highlighted, and the card says **Downloaded** or **Downloads on deploy**.
4. To pick single effects, click **Show N shaders** on a card and tick individual `.fx` files. Packs a shader depends on are selected automatically.
5. Click **Deploy**. Only new or changed files are copied to your games.

**Download all shaders** (Settings, On by default) downloads every pack at startup so installs are instant. Turn it off to download packs only when needed.

### Shader profiles

The **Profiles** panel in the picker saves named selections:

- **New**, **Save**, rename and delete.
- **Export** zips the profile and copies it to the clipboard, ready to paste into Discord. **Import** loads one.
- **Open Custom Folder** opens your own shaders folder.

### Per-game shaders

ReShade ⚙ → **Shaders and addons** → **Shaders**:

| Mode | Effect |
|---|---|
| **Global** | Follows the setting for every game. |
| **Custom** | Only your own shaders. |
| **Select** | Opens the picker for this game only. You can load a profile here. |
| **Global + Select** | The global shaders plus the packs you pick for this game. The global ones are greyed out in the picker, and the game follows later changes to them. If global shaders are Off, only your picks are used; if they are set to Custom, your own shaders are used with your picks. |
| **Off** | No shaders for this game. |

Per-game **Custom**, **Select** and **Global + Select** still work when the global setting is Off. Shaders that a component needs (GITC Uplift, HSF, URTI, CRCGI, FrameWarp, DLSS5 Feeder) are added on top of your choice and never change it.

### Your own shaders

Put shaders in `%LOCALAPPDATA%\RHI\reshade\Custom\Shaders\` and textures in `%LOCALAPPDATA%\RHI\reshade\Custom\Textures\`. Subfolders are kept. They show under **Custom Shaders** in the picker.

## ReShade addons

### Choose addons for every game

1. Click **Shaders & Addons → Global Addons** on the top bar.
2. Tick the addons you want. The list is the official ReShade addon list plus extras added by RHI: RenoDX DevKit, DLSS Fix, ReShade HDR Metadata, RenoDX Upgrade, Depth3D Cursor Add-on, ReShade Screenshot Discord Fix and REST (ReshadeEffectShaderToggler). Each entry links to its page.
3. Click **Deploy**.

Addons that can't be used together are blocked with a message telling you which one to turn off first. Tools RHI manages elsewhere (Neural Rendering methods, MFG Unlock, BFI Presenter) aren't in this list.

### Per-game addons

ReShade ⚙ → **Shaders and addons** → **Addons**: **Global**, **Select** (pick addons for this game only), **Global + Select** (the global addons plus the ones you pick for this game) or **Off**. With **Global + Select**, the global addons are greyed out in the picker, and the game follows later changes to them. Not available on the No Addons channel.

### Your own addons

Put `.addon64` / `.addon32` files in `%LOCALAPPDATA%\RHI\Custom\Addons\`. They appear under **Custom Addons** in both pickers.

### Where addons go

Addons are copied to the game folder, or to the folder set as `AddonPath` in the game's `reshade.ini`. RHI only removes files it installed. Updated addons are refreshed in your games at startup.

## ReShade presets

1. Put preset `.ini` files in `%LOCALAPPDATA%\RHI\inis\reshade-presets\`. Or just drop a preset onto the RHI window: RHI checks it's a ReShade preset, saves it and asks which game gets it.
2. For one game: ReShade ⚙ → **Shaders and addons** → **Select ReShade Preset**. Tick presets and click **Deploy**.
3. RHI then offers to install the shaders and textures the preset needs.

For many games at once: Settings → Tools & Maintenance → **Deploy to many games** → **ReShade preset**.

## Your own ReShade.ini files

1. Put your files in `%LOCALAPPDATA%\RHI\inis\reshade-inis\`. They can have any name, such as `HDR TV.ini`.
2. ReShade ⚙ → **Files** → **Select ReShade.ini**. Tick one and click **Deploy**.

RHI copies it into the game's folder as `ReShade.ini`, replacing the whole file there. The old one is kept as `ReShade.ini.rhi-backup`. Close the game first, as ReShade saves its settings when the game closes.

Installing or updating ReShade still merges RHI's own template into the game's ini. To keep your file exactly as it is, set **Keep ReShade.ini updated** to **No** in the same ⚙.

---

# Part 6: DLSS and NVIDIA settings

## DLSS / Streamline

The **DLSS / Streamline** section manages a game's DLSS and Streamline files and its DLSS driver settings. It shows content once RHI has found DLSS or Streamline files in the game.

RHI scans the game folder in the background and remembers the result. If you've added DLSS to a game or the section is missing, select the game and click the Refresh button, which rescans that game fully. If it still isn't right, [fully refresh that game](#fully-refresh-one-game).

### Columns

| Column | File | Controls |
|---|---|---|
| **DLSS Super Resolution** | `nvngx_dlss.dll` | Version, Preset, Render Scale |
| **Ray Reconstruction** | `nvngx_dlssd.dll` | Version, Preset, Render Scale |
| **Frame Generation** | `nvngx_dlssg.dll` | Version, Preset, **Multi Frame Gen** |
| **Neural Rendering** | `nvngx_dlssnr.dll` | Version, Preset |
| **Streamline** | `sl.*.dll` | Version, **Quick Apply**, **Restore DLSS/SL** |

A component the game doesn't have shows **None**.

### Change a DLSS version

1. Open the **Version** dropdown in the column you want.
2. Pick one of:
   - **Default (x.x.x)**: the version the game shipped with. Choosing it restores the original file.
   - Any listed version, newest first. It downloads when you pick it.
   - **Custom**: your own DLL from `%LOCALAPPDATA%\RHI\Custom\DLSS\` (or `Custom\Streamline\`).
   - **NVIDIA Override** (Super Resolution, Ray Reconstruction, Frame Generation): tells the driver to load its own newest DLL. This is the same as the DLSS override in the NVIDIA App.

Good to know:

- The first time RHI replaces a file, it keeps the original. Streamline originals are zipped to `%LOCALAPPDATA%\RHI\StreamlineBackups\`; if that backup can't be made, the swap is refused.
- Streamline is swapped as a set: only the `sl.*.dll` files the game already has are replaced.
- DLSS 1.x Super Resolution and Streamline can't be swapped (they're incompatible with newer versions).
- Files another RHI component installed or still uses (OptiScaler, RTX Encore, a Neural Rendering method) are left alone by Default and Restore.
- If RHI can't write to the folder (the game is running, or access is denied), it shows **Couldn't change DLSS files** and puts things back as they were.

### Presets

Written to the game's NVIDIA driver profile. They work without other tools and don't need admin.

| Component | Options |
|---|---|
| Super Resolution | Default, E and F (CNN), J and K (first-generation transformer, DLSS 4), L and M (second-generation transformer, DLSS 4.5), NVIDIA Recommended |
| Ray Reconstruction | Default, D and E (first-generation transformer), F (second-generation transformer), NVIDIA Recommended |
| Frame Generation | Default, A, B, C, NVIDIA Recommended |
| Neural Rendering | Default, A, B, NVIDIA Recommended |

**Default** removes the override, so the game uses the driver's default. New presets can arrive through RHI's remote manifest without an app update.

### Render Scale

Super Resolution and Ray Reconstruction: **Off** (the game decides), 100% DLAA, 99% DLAA Alt, 88% DLAA Lite, 77% Ultra Quality, 75% Quality+, 67% Quality, 58% Balanced, 50% Performance, 45% Performance−, 33% Ultra Perf, or **Custom** (type 33 to 100 and press Enter).

### Quick Apply and Restore

- **Quick Apply** applies your DLSS defaults to this game in one click. Set them first in Settings → DLSS / Streamline → **Configure defaults**. It skips components the game doesn't have.
- **Restore DLSS/SL** puts back every original DLL, resets presets and render scales to Default, clears Multi Frame Generation settings and turns off NVIDIA Override.

### NVIDIA profiles

RHI finds the game's NVIDIA driver profile by name, then by its executables. Where NVIDIA has two profiles with nearly the same name, RHI asks the driver which one the game uses. If there's no profile, RHI creates one the first time you change a setting.

## Neural Rendering (DLSS 5)

The **Neural Rendering** section installs DLSS 5 neural rendering tools. Installing any method also installs ReShade if it isn't there.

### Install a method

1. Open the game's **Neural Rendering** section. RHI has already picked GITC Uplift; methods that can't work in the game are greyed out. In Tabs and Spotlight the methods are shown as cards, and the installed one has an **Installed** badge.
2. Change **Method** if you want a different one.
3. Set the options you want (versions, NR Cost Scaler, Foveated; in Tabs and Spotlight they're in the **Add-ons & Options** card).
4. Click **Install Neural Rendering** (or **Install Feeder Addon**).

**✕** removes the method. Switching methods removes the old one first.

### Methods

| Method | For | What it installs |
|---|---|---|
| **[GITC Uplift](https://github.com/ghostinthecamera/GITC-Uplift)** | Almost any game on an RTX card, with or without DLSS: DX9 to DX12, Vulkan and OpenGL, 64-bit and 32-bit | The Uplift addon, its 64-bit helper, the NR DLL (in its own `GITC-Uplift` folder) and its shaders |
| **[NR Nexus](https://github.com/williamstosh/DLSS5-NR-Nexus)** | Supported RTX games with or without native DLSS: 64-bit DirectX 11/12 and Vulkan, plus 32-bit and older APIs via [Bridge and compatible converters](#using-nr-nexus) (RHI 2.9.7.7+) | The NR Nexus add-on and its companion files (RTX 20-50 NR runtime, DLSS SR/DLAA on applicable native, discovered and presentation paths, Foveated NR, and multi-frame generation: NVIDIA VFG, XeSS-FG, DLSS-G, FSR FG and Frayxel-FG). Bridge installs include the 64-bit Carrier. |
| **ShortFuse DLSS Tool** | Most games with native DLSS (DX9, DX11, DX12, Vulkan; 64-bit) | ShortFuse's DLSS addon plus the full DLSS and Streamline set |
| **DLSS5 Tool** | DX12 games with native DLSS (64-bit) | The DLSS5 Tool addon; upgrades DLSS to the newest version and adds the NR DLL |
| **DLSS5 Feeder** | Games without DLSS, including OpenGL, DX9 and 32-bit games | The Feeder addon (and its 64-bit host for 32-bit games), DLSS5 Tool, the NR and DLSS DLLs and Feeder's shader. Feeder is added to the game's ReShade preset alongside your other effects. DX9 games also get dgVoodoo2 |

**Which one RHI picks**: GITC Uplift, in every game it can run in (it's first in the **Method** list). A game where you've already picked or installed a method keeps it, and Tune presets set to the automatic method install Uplift.

**DLSS5 Tool + DX11 Bridge** is no longer offered: GITC Uplift does the same in DX11 and Vulkan games with DLSS, with one install. Games that already have the Bridge still show it, so you can remove it or switch method; removing it also takes out DLSS5 Tool and puts back the game's DLSS files.

### Using GITC Uplift

1. Install it, then start the game.
2. Open ReShade (Home) and go to the **GITC Uplift** tab.
3. Turn Neural Rendering on. **From Uplift 2.0 it starts off every time the game starts.** You can set an on/off key instead: Settings → Components → **GITC Uplift** → **NR on/off key**, then **Write key to all Uplift games**.
4. Choose a **Look**, use **Keep faces** to keep characters' faces true to the original, and lower **Resolution** for more speed.

In games without DLSS, Uplift gets its motion vectors from iMMERSE Launchpad, which RHI installs and turns on. In games with DLSS it uses the game's own; turn on the **iMMERSE Launchpad** toggle in the Neural Rendering section if those look wrong.

### Using NR Nexus

NR Nexus downloads on demand (~470 MB) the first time you install it, tracks all companion files for clean removal, supports version pinning, and auto-updates when set to **Latest**.

- Click the **⚙** button beside **Install** to pre-configure NR Nexus's Frame Generation settings in `reshade.ini` before launching (handy since changing FG mode requires a game restart): the algorithm, the output, and the multiplier, including **Dynamic** with NVIDIA Streamline output in NR Nexus 2.0 and newer, plus **Peak brightness (NR Nexus)** (**Auto** to follow the game's display, global peak, or Display Modes override; a manual value set inside NR Nexus takes priority).
- To choose where NR runs among your ReShade effects, drag **NR Nexus (Drag to Set NR Position)** to that place in ReShade's list and tick it. RHI adds it to the game's shaders with NR Nexus 1.9 and newer, unless the game has a `reshade-shaders` folder of its own.
- Also available in Tune presets, `RHI.Cli`, and MCP as `nr-nexus`.
- The NR Nexus 3.0.0 cog uses the installed version’s settings: Auto fullscreen, Auto FG input, On/Off FG and Scene Feed. Frayxel-FG (2.2+) uses NVIDIA Streamline and has its own quality and HUD protection. Existing saved settings are preserved. In the game, **Ctrl+F12** or controller **Menu+View** opens/closes the Nexus floating window; **Home → Add-ons → NR Nexus** opens the embedded ReShade panel.

**Bridge (RHI 2.9.7.7 or newer).** For supported 32-bit games and older graphics APIs, select the actual game EXE and install NR Nexus from the Neural Rendering section. RHI matches the Bridge package to the selected release, offers a required compatible converter in the same installation flow, and reuses compatible installed components. RHI installs the add-on matching the game and puts the 64-bit processing program and its files in `NR-Nexus-Carrier`.

- Check **Game** and **Carrier** separately in the ReShade status. With compatible packages, **Existing official** means RHI verified the game's ReShade 6.9.1 full add-on DLL and will leave it in place on removal. **Official** uses a verified official copy. **Bundled** uses the copy from the selected package. RHI keeps game-local add-on folders and stops if another proxy already uses the required setting.
- In **Source** games with multiple renderers, set **Graphics API** to match the renderer you play. For example, select DirectX 9 for the normal DirectX 9 launch, or select Vulkan and add `-vulkan` if the game includes that renderer. Keep the game's own graphics modules in place.
- For Vulkan or DXVK with Bridge, select the game EXE as **Launch executable**. RHI passes the active display mode's arguments or the game's launch arguments unchanged. Start the game directly from RHI without administrator privileges. RHI sets up the local ReShade layer for that game only, along with the Vulkan WSI layer if the package includes it. Store launchers may lose these settings.
- Open **⚙ → Display → Fullscreen mode** to keep **Follow the game** or choose **Force borderless fullscreen**. NR Nexus 3.0.0 also offers **Auto**, which converts detected exclusive fullscreen where supported and leaves ordinary windows unchanged. Set resolution and refresh rate separately.
- Remove Bridge before changing the converter or reinstalling ReShade.

### Using DLSS5 Feeder

Press **Alt+C** in the game for Feeder's menu. New installs use the motion vectors built into Feeder; a game that already used LumeniteFX keeps it.

### DLSS 5 Neural Sliders

[DLSS 5 Neural Sliders](https://github.com/speedlemur/dlss5-neural-sliders) by speedlemur (`renodx-dlss5sliders.addon64`) adds six live DLSS 5 sliders and quick presets to ReShade's overlay, at no extra GPU cost.

1. Install a 64-bit Neural Rendering method (GITC Uplift, NR Nexus, ShortFuse DLSS Tool, DLSS5 Tool or DLSS5 Feeder).
2. Turn **Neural Sliders** on in the Neural Rendering section (the **Add-ons & Options** card in Tabs and Spotlight).

RHI keeps it updated, and removes it when you turn it off or remove the method.

### Versions

- **Uplift Version**, **NR Nexus Version**, **SF Version**, **DLSS5 Tool Version** and **Feeder Version** (as relevant): **Latest** (kept updated) or a pinned release.
- **NR DLL Version**: Latest or a specific `nvngx_dlssnr.dll` build. The list has NVIDIA's original 310.9.16 and the modified "310.9.16 (20/30/40/50)" build, which is the default.

- **SR DLL Version** (NR Nexus only): **Bundled** (default) uses the private SR DLL from the chosen NR Nexus release; **Latest** follows the newest stable SR releases; pick a specific version to keep it pinned per game. Switching it while installed replaces only `NR-Nexus/nvngx_dlss.dll`. Switching back to **Bundled** restores the DLL from the currently installed NR Nexus release. The game's own DLSS is unchanged. For a manual installation or an older release without a managed SR DLL, install NR Nexus with SR through RHI first.

Changing a DLL version while installed swaps just that file.

### Options

- **NR Cost Scaler** (Off by default): also installs a proxy that runs the neural model at reduced cost (75% by default). Set it before installing; it's locked while a method is installed. ShortFuse DLSS Tool has this built in, and it isn't offered with GITC Uplift.
- **ZZZ Load Order** (ShortFuse only): renames the addon so it loads last.
- **Foveated** (DLSS5 Tool, Off by default): installs [FoveatedDLSS5](https://github.com/maximedgoulet/FoveatedDLSS5) instead of the stock addon. Neural Rendering runs at full resolution in the centre of the screen, at lower resolution around it, and not at all at the edges. The author measured about 65% more fps, most on ultrawide screens. It's a pre-release built on an older DLSS5 Tool. Turn on foveation and set the zones in the addon's settings in the ReShade overlay.
- **ShortFuse ⚙ → Auto-configure ReShade for FrameGen** (Off by default): sets ReShade up to load through ASI Loader with Streamline hooks. Not needed on ShortFuse v0.54 or later.

RHI tracks shared files such as `nvngx_dlssnr.dll`, so removing one tool doesn't delete a file another tool still uses.

## Driver Settings

The **Driver Settings** section changes this game's NVIDIA profile. Changes apply as soon as you pick them. **It needs [Admin Mode](#windows-and-admin-mode)**: without it, the section is dimmed and says so.

| Group | Settings |
|---|---|
| **VSync and latency** | **Mode** (the global value, App Controlled, Force Off, Force On, Fast Sync), **Tear Control** (Standard / Adaptive), **Low Latency** (Off / On / Ultra) |
| **ReBAR** | **Enable** (Auto / Off / On), **Mode** (Standard / Optimized), **Size Limit** (512MB to 4GB). Mode and size need Enable = On |
| **Smooth Motion** (RTX 40 and newer) | **Enable**, **Allowed APIs**, **Flip Pacing**. Turning it on sets Allowed APIs to All and locks Low Latency to Ultra; turning it off restores your previous Low Latency |
| **Power, G-Sync and FPS** | **Power Mode**, **G-Sync** (Enabled / Disabled), **FPS Limit** (the global limit, Off, a VRR cap or Custom) |
| **Texture Filtering** | **LOD Bias**, **Anisotropic Filtering** (App Controlled, 2x to 16x), **Quality** (Default, High Quality, Quality, Performance, High Performance) |

- **LOD Bias**: a negative bias sharpens the blurry textures some games' DLSS leaves behind. The list marks a starting value for each DLSS mode (for example −0.625 for DLSS Quality). RHI also turns on the driver setting that DirectX 10, 11 and 12 games need for the bias to work.
- **Restore Defaults** resets this game's whole NVIDIA profile (presets, render scale, MFG, overrides and driver settings) and restores its original DLSS/Streamline files. It asks first and can't be undone.

Defaults for every game are in [Settings → Driver Settings](#driver-settings-for-every-game).

## NVIDIA driver updates

On NVIDIA cards RHI checks for new drivers, **Game Ready** or **Studio** (your choice), and tells you when one is out, with a link to NVIDIA's release notes. Click **OK** to dismiss it, or **Download and install**. The same button is in each game's Driver Settings section and in Settings → Driver Settings → **Driver updates**, which also has **Check now** and the options.

**What gets installed**

| Choice | What it does |
|---|---|
| **Driver only** (default) | Just the display driver, without the NVIDIA App, telemetry and other extras (like NVCleanstall). |
| **Choose components...** | Tick what you want: HD Audio (sound over HDMI / DisplayPort), PhysX, the NVIDIA App and more. The NVIDIA App brings NVIDIA's telemetry with it. |
| **Full NVIDIA installer** | NVIDIA's normal setup. |

**Clean install** is a tick box. Laptops always keep their power management parts.

**How it works**

1. RHI offers to back up your driver profile settings.
2. It downloads the driver from NVIDIA, checks that it's signed by NVIDIA, and runs NVIDIA's own installer.
3. RHI closes while the driver is replaced and opens again once NVIDIA's installer closes.
4. Once the new driver is running, RHI offers to restore your profile settings (the last backup, if there was nothing to back up because the card had no working driver).

RHI won't start while another NVIDIA installer is open, and still offers the driver when the card has no working driver (for example after a failed install).

## Multi Frame Generation (RTX 50 Series)

1. In the game's DLSS / Streamline section, click **Multi Frame Gen** at the bottom of the Frame Generation column. (The game needs a DLSS Frame Generation DLL.)
2. A notice explains that MFG needs an RTX 50 Series card, with driver 572.16 or newer for Fixed and 595.97 or newer for Dynamic. Tick **Don't show this warning again** to skip it next time.
3. Set **FG Mode**: Default, **Fixed** or **Dynamic**.
4. Set **Frame Count**: 2x to 6x (Fixed), or up to 2x to 6x (Dynamic).
5. For Dynamic, set **Target Frame Rate**: Off, Max Refresh Rate, a VRR cap or Custom (20 to 1000).

Changes apply as you make them. Defaults for Dynamic MFG are in Settings → DLSS / Streamline → **Multi frame generation (RTX 50)**.

For RTX 20, 30 and 40 Series cards, see the [frame generation tools](#frame-generation-tools) in Extras.

---

# Part 7: Extras

## What's in Extras

| Group | Tools |
|---|---|
| (top) | **ASI Loader**, **OptiScaler**, **Unity Bridge** (Unity games) |
| **Frame Gen for Any Game** | **HSF**, **RTX Encore** |
| **Games With DLSS Frame Gen** | **ANR (Standalone)**, **DLSS Enabler**, **Universal MFG Unlocker**, **MFG Unlock**, **DLSSG for SM86** |
| **Motion Clarity** | **BFI Presenter** |
| **HDR on SDR Monitors** | **HDR Bridge** |
| **API Upgrades** | **DXVK**, **dgVoodoo2** |
| | **Custom DLLs**: your own DLLs. See [Custom DLLs](#custom-dlls) |

Hover a row's name for what it does and which graphics cards, games and APIs it supports. When something can't be installed, its button says why.

**Hide what you don't use.** Right-click a component and choose **Hide this component**, or turn that on in its ⚙. It's then left out of Extras for every game, except where it's installed. **Show hidden**, at the top of Extras, lists the hidden ones with a **Show again** button. Hiding only changes the list: updates and Tune presets work as before.

**File names.** Several of these load by taking a system DLL's name. When you install one, RHI asks which name to use. Names already used by ReShade, OptiScaler, Display Commander, ASI Loader or another extra are greyed out, with what's using them. If the game already has a file with that name, RHI backs it up and restores it on uninstall.

In **Cyberpunk 2077**, `version.dll` and `winmm.dll` are always kept free (Cyber Engine Tweaks and RED4ext use them, even when Mod Organizer 2 keeps them out of the game folder).

**Running alongside ASI Loader.** When ASI Loader is installed, the name lists also offer a **Hooked** version of its name (for example `versionHooked.dll` when ASI Loader is `version.dll`). ASI Loader loads that file, so both run.

**Tools that don't work together** can't be installed in the same game. The install button reads **Remove X first**:

- OptiScaler with DLSS Enabler or RTX Encore.
- Only one of DLSS Enabler, Universal MFG Unlocker, MFG Unlock and DLSSG for SM86.
- RTX Encore with any of those four.
- HSF with DLSS Enabler or DLSSG for SM86.

**Warnings before installing**

- **Anti-cheat**: Universal MFG Unlocker, MFG Unlock and DLSSG for SM86 warn first in a game on RHI's anti-cheat list. HSF and DXVK are blocked in those games.
- **Closed source**: RTX Encore, DLSSG for SM86 and ANR tell you first that their authors publish only the DLL, not the code. You decide whether to go ahead.

**ANR (Standalone)** installs [Apex Neural Rendering (ANR 0.2.0)](https://github.com/apex-compute/ANR)'s unified drop-in (`_nvngx.dll` + `anr\`) directly into 64-bit DirectX 12 and Vulkan DLSS games with no OptiScaler required (also available in Tune Presets). Use its ⚙ to configure Super Resolution, Ray Reconstruction, Frame Generation, Status HUD (`F11`), max frame multiplier, HUD input, and fallback; uninstalling restores any `.original` backup cleanly.

**ASI Loader** ([Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader)) loads `.asi` plugins. Click **Install ASI Loader** and pick a name; recommended names are marked. If the chosen name already exists in the game, the existing file is kept as `<name>Hooked.dll` and still loaded.

## OptiScaler

[OptiScaler](https://github.com/optiscaler/OptiScaler) lets a game's DLSS, FSR or XeSS inputs drive a different upscaler (FSR 3/4, XeSS, DLSS), and can add or replace frame generation. It's for 64-bit games only.

### Before your first install

Set these once in **Settings → Components → OptiScaler**:

- **GPU type**: NVIDIA, AMD or Intel.
- **DLSS inputs** (AMD and Intel): whether the game's DLSS inputs should be used.
- **Overlay key** for OptiScaler's menu (Insert by default).
- **Default version**: used when you install OptiScaler in a game you haven't picked a version for.

GPU type and DLSS inputs choose which ini template new installs get.

### Install OptiScaler in a game

1. Click **⚙** on the OptiScaler row and pick **OptiScaler Version** (see the table below). Skip this to use your default.
2. Optionally set **DLL name** in the ⚙ (`dxgi.dll` by default, `winmm.dll` in Vulkan games).
3. Click **Install**. RHI:
   - copies OptiScaler into the game, backing up any file it replaces;
   - writes `OptiScaler.ini` from your template, with ReShade and ASI plugin loading on and your overlay key;
   - copies RHI's newest DLSS, Ray Reconstruction and Frame Generation DLLs into the game (originals backed up);
   - installs **OptiPatcher**, which is kept updated.
4. Open the ⚙ again to set the upscaler and frame generation, or pick a preset.

The OptiScaler ⚙ also has **Install** (**Reinstall** when installed) and **Uninstall** buttons at the top, next to **Check now**, so you can pick a version and install it without leaving the ⚙. It opens again when it's done.

If ReShade uses the same file name, RHI renames ReShade to `ReShade64.dll` and OptiScaler loads it. Uninstalling OptiScaler gives ReShade its normal name back.

### Versions

| Version | What it is |
|---|---|
| **Stable** | The official release. |
| **Nightly** | The daily build. **Nightly Build** picks "Latest (auto-update)" or pins a recent build. |
| **DLSS NR** | Community fork with DLSS Neural Rendering. Also installs `nvngx_dlssnr.dll`. |
| **F5 DLSSNR** | janblade's multi-pass Neural Rendering fork. |
| **Feeder NR**, **NR PreSR MFG**, **OpenNR**, **Venom** | Community forks. RHI keeps them updated like the others; more can arrive through the remote manifest. |
| **Custom builds** | Builds you add yourself. See [below](#custom-optiscaler-builds). |

- Changing the version uninstalls the current one; click Install for the new one.
- **Release**: keep a game on an older release, or leave it on **Latest (auto-update)**. Pinned games aren't updated.
- **Version line**: shows the installed and latest versions. **Check now** asks GitHub straight away, and **Update** installs it, keeping your settings.
- **Remove old Nightly builds** (Settings → Components → OptiScaler, Off by default): each Nightly build takes 200 to 300 MB. Turn this on to delete old ones automatically.

### OptiScaler ⚙

Settings are written straight into the game's `OptiScaler.ini`. Until OptiScaler is installed, only the version and DLL name can be changed.

| Part | What's there |
|---|---|
| **Presets** | Ready-made setups: **Real DLSS FG**, **DLSS Enabler FG**, **UMFG XeFG** (XeSS frame generation up to 6x through Universal MFG Unlocker; DirectX 12, not on Stable) and **ANR FG** (Apex Neural Rendering frame generation, beta; needs Nightly or a build based on it, and a game with DLSS frame generation). Plus four slots of your own: **Save** stores the current settings, and a slot applies them to any game. |
| Main settings | **OptiScaler Version**, **Upscaler API**, **Upscaler**, **Framerate Limit**, **DXGI Spoofing** (Auto, True or False; try False if a game misbehaves) and **DLL name**. |
| **Load as ASI** | Renames OptiScaler to `OptiScaler.asi` so an ASI loader (such as ASI Loader in Extras) loads it, leaving names like `dxgi.dll` free for ReShade or other mods. Installs and updates keep the name, and the DLL name is greyed out while it's on. RHI warns you when the game has no ASI loader yet. |
| **Frame Generation** | FG Enabled, Streamline/DLSS Enabler and its version, FG Input, FG Output, FG Nvngx Override (also lists custom providers such as ANR FG), HUD Fix and Reflex options. Nightly, DLSS NR, F5 and builds based on them. |
| **Additional Settings** | DLSS SR Preset, DLSS RR Preset, Render Scale, Disable Flip Metering. |
| **Engine.ini** (Unreal games) | Dilated Motion Vectors, FSR Crash Fix, FSR-FG Swapchain, Upscaler Plugin. |
| **Neural Rendering** (NR builds) | NR Runtime version, NR Enabled, Run Before SR, Passes, Working Scale, Apply to Finished Picture. |
| **Update All** | Include or Exclude. |
| **All Settings** | Every setting in the game's `OptiScaler.ini`, with the options that build lists. Pick a section or search; hover a setting for its description. Nothing is written until you press **Apply**, and the old ini is backed up first. |
| **Save ini...** / **Load saved ini...** | Save the game's ini under any name, then load it into any game. The game keeps using it after a reinstall or update. |
| **Replace with a fresh copy...** | Replaces the game's ini with a fresh copy of your template (asks first). |

Changes you apply are saved for the game and written again when OptiScaler is reinstalled, updated or switched to another version.

### Custom OptiScaler builds

1. Open **Settings → Components → Custom OptiScaler builds**.
2. Add the build:
   - **Add link**: paste a direct download link (a GitHub release file, a Discord attachment via right-click › Copy Link, or anywhere else).
   - **Add file**: a zip, 7z or rar with a build in it, or just an `OptiScaler.dll`.
   - **Add folder**: a folder with an unpacked build.
   - Or drag the file onto RHI.
3. Tick **DLSS NR DLL** if it's a Neural Rendering fork, so RHI also installs NVIDIA's NR DLL and shows the Neural Rendering settings.
4. Pick the build as the version in a game's OptiScaler ⚙, or as your Default version.

RHI never updates custom builds. When a new version comes out, use **Replace** on the build and RHI offers to update the games that use it. Only add builds from people you trust.

### Templates and uninstalling

RHI ships 12 ini templates (NVIDIA, AMD/Intel with DLSS inputs, and AMD/Intel without, for Stable, Nightly, DLSS NR and F5) in `%LOCALAPPDATA%\RHI\inis\`. Edit them freely; RHI never overwrites them.

Uninstalling removes everything OptiScaler installed and restores the originals, including DLSS files. Other mods' files in its `plugins` folder are left alone.

## Unity Upscaler Bridge

[Unity Upscaler Bridge](https://github.com/cdozdil/UnityUpscalerBridge) by cdozdil is a plugin for OptiScaler. OptiScaler can only swap an upscaler a game already has, and many Unity games only have TAA, or no TAA at all. The bridge hands the game's anti-aliasing to OptiScaler, so you can use DLSS, FSR or XeSS there. Its row, **Unity Bridge**, is under OptiScaler in Extras and only shows in Unity games.

- **Needs**: a 64-bit game made with Unity 2019 or newer, with OptiScaler installed. DirectX 11, DirectX 12 and Vulkan.
- **What to expect**: many games get DLAA (better anti-aliasing at native resolution) rather than more FPS. Click **Info** for the list of tested games and the setting each one needs.
- **Online games**: don't use it in games with anti-cheat.

1. Install **OptiScaler**, then click **Install** on **Unity Bridge**.
2. Start the game and choose **TAA** in its graphics settings (or DLSS / FSR if it has them). If it has no TAA, set **Force TAA** to **On** in the **⚙**.
3. Open OptiScaler's menu and pick the upscaler. The **Unity Bridge** tab there shows what it found and whether it's running. OptiScaler Stable 0.9.5 and older don't have that tab: use the ⚙ instead.

**Unity Bridge ⚙**: **Force TAA**, **Render scale** (more FPS, some games only), **Object motion** (for smearing), **Smooth transparents**, **Reflex** and **Hudless**. **Auto** uses what the author set up for the game. Settings are saved in `UnityUpscalerBridge.ini` beside the plugin.

RHI keeps the plugin updated and never replaces your settings. They're also kept when you switch OptiScaler versions. Removing OptiScaler removes the bridge too.

## Frame generation tools

### Which one do I need?

| Your situation | Use |
|---|---|
| RTX 50 and the game has DLSS Frame Generation | Nothing from Extras: use [Multi Frame Gen](#multi-frame-generation-rtx-50-series) |
| The game has **no** frame generation | **HSF** (RTX cards) or **RTX Encore** |
| RTX 40 and you want 3x or more | **Universal MFG Unlocker** or **MFG Unlock** |
| RTX 20 or 30 and the game's DLSS Frame Generation is greyed out | **DLSSG for SM86**, **Universal MFG Unlocker** or **MFG Unlock** |
| AMD, Intel or GTX card, DirectX 12 game with DLSS Frame Generation | **DLSS Enabler**, or OptiScaler |

### HSF

[HSF](https://github.com/Capt-Hunter/HSF) (Hunter's Sloppy Frames, by Capt-Hunter) is a ReShade addon that adds frame generation, up to 6x, to games that don't have it — supporting NVIDIA **DLSS-G**, Intel **XeMFG**, and optional Apex Compute **ANR**.

- **Needs**: an RTX 20 or newer card (HSF unlocks RTX 20, 30 and 40 by itself, which is experimental; if you add Universal MFG Unlocker, HSF leaves it to that), ReShade with addon support, and a DirectX 9, 11, 12 or Vulkan game (Vulkan: 64-bit only). OpenGL games work too, 32-bit and 64-bit, with an HSF release newer than 0.12: this is experimental, and the game must run windowed or borderless. Not for games with DXVK installed, or games with online anti-cheat.

**Install and use**

1. Click **Install** on the HSF row.
2. RHI installs the addon, HSF's Streamline and frame generation files, `HSF.ini`, its shader and iMMERSE LaunchPad, and turns ReShade's Generic Depth add-on on for the game. DirectX 12 games are set up before the first launch, so there's no restart.
3. If a DirectX 12 game has its own DLSS Frame Generation, leave it on and turn the game's FPS limit off (HSF still sets the multiplier). In the game, open ReShade (Home), go to the **HSF** tab, turn **FRAME GEN** on and pick the multiplier.

**HSF ⚙**: the installed version, **Frame generation engine** (**DLSS-G**, **XeMFG**, or **ANR** once installed; HSF 0.14+ switches engines live in its in-game menu without a restart in most games), opt-in **ANR files** (downloads Apex Compute's closed-source ANR FG into `HSF_anr` next to `HSF.ini`, keeps RHI-installed copies updated while preserving `nr_fg.ini`, and leaves manual `HSF_anr` copies alone on updates and uninstalls), the DirectX 12 setup, in-game **Keys** (frame gen on/off, multiplier, overlay on/off, and overlay corner, which moves HSF's overlay to the next corner of the screen) and **iMMERSE LaunchPad** on or off. Keys for every game are in Settings → Components → **HSF**. Also configurable in `RHI.Cli` / MCP (`component-config hsf <game> --anr install|remove`).

**HSF Monitor**: HSF's stats window, opened from HSF's menu in the game. RHI can't remove HSF from a game while that game's copy of the window is open; close it first. Your recorded sessions are kept when HSF is removed.

**Test builds**: drop an HSF build's zip on RHI and pick the game. RHI installs it like a release, keeps your settings, and leaves it in place until the next HSF release.

**Reflex 2** (HSF 0.13+, beta): in DirectX 12 games with DLSS, HSF can turn each picture to your newest mouse or controller input right before it's shown (works with DLSS-G, XeMFG and ANR in 0.14+). It needs NVIDIA's `nvngx_latewarp.dll`, which HSF doesn't include, so RHI puts it where the game reads it (the game's Streamline folder if it holds DLSS, otherwise the game's DLSS folder). A copy the game already has is never replaced. Turn on **REFLEX 2 BETA** in HSF's menu. The HSF ⚙ shows where the file is. When using ReLimiter together with Reflex 2, make sure ReLimiter is 4.1.17 or newer.

RHI keeps HSF updated in the games it installed it in, carrying your settings over.

### RTX Encore

[RTX Encore](https://github.com/SilyNoMeta/rtx-encore) adds frame generation (2x to 6x), Smooth Motion and Neural Rendering on RTX 20, 30 and 40 cards, in DirectX 11, 12 and Vulkan games with or without DLSS. No ReShade needed. It's closed source.

1. Click **Install** and pick a DLL name. RHI lists the recommended name for the game first.
2. In games without DLSS, RHI adds the NVIDIA files RTX Encore needs (never over the game's own), and removes them with it.
3. Set it up in its ⚙ before launching, or in its in-game menu (Insert).

**RTX Encore ⚙**: six named **preset** slots shared by all games (**Save current**, **Apply**), then Frame generation, XeFG, **Games without DLSS**, Upscaling, Smooth Motion, Neural Rendering and Compatibility. Settings are saved to the game's `rtx-encore.jsonc`.

**Game's Intel files** (in the ⚙): **Replace** puts Intel's newer XeSS files (`libxess.dll`, `libxess_fg.dll`, `libxell.dll`) in the game, which RTX Encore's XeSS upscaler and XeFG need. **Keep** puts the game's own files back and leaves them alone, for games whose launcher checks its files. Wuthering Waves uses Keep by default.

RTX Encore warns when ReShade is installed as `dxgi.dll`, where its in-game menu may not open.

### DLSS Enabler

Multi frame generation (2x to 6x) on any DirectX 12 graphics card (NVIDIA GTX and RTX, AMD, Intel Arc) in DirectX 12 games that have DLSS Frame Generation. OptiScaler includes it, so it isn't offered while OptiScaler is installed.

- In game: **~** opens its menu, **Insert** the OptiScaler menu built into it, **Ctrl+1** to **Ctrl+6** switch the multiplier.
- **⚙**: its frame generation and overlay settings, saved to `dlss-enabler.ini`. Change them with the game closed.

### Universal MFG Unlocker

[Universal MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker) (formerly RTX 40 MFG Unlock) gives DLSS Multi Frame Generation, up to 6x, to RTX 20, 30 and 40 cards in games with DLSS Frame Generation, plus XeSS frame generation (XeMFG). DirectX 12 and Vulkan.

- With OptiScaler Nightly, F5 or DLSS NR installed, it goes in as an OptiScaler plugin with no name to pick. Stable OptiScaler isn't supported by the mod.
- Press **Backspace** in the game for its menu.
- **Games without DLSS**: in 64-bit DirectX 11 and 12 games without DLSS Frame Generation, the mod adds DLSS upscaling, DLAA and frame generation itself (RTX cards; other cards get XeMFG). RHI adds the NVIDIA files it needs, including the newest DLSS and DLSS Frame Generation. Pick **DLAA** in the mod's menu before you remove it, as some games otherwise stay at the lower resolution.
- **⚙**: XeSS frame generation, **RTX Hair** (RTX 30 and 40) and **DLSS 5**.

### MFG Unlock

[MFG Unlock](https://github.com/mavismmg/MFGAdaUnlock-RenoDx) (formerly MFG Ada Unlock) brings DLSS multi frame generation (3x to 6x) to RTX 40, DLSS frame generation to RTX 20 and 30 (experimental), and XeSS multi frame generation to RTX 20 to 50. In 64-bit DirectX 11, DirectX 12 and Vulkan games, RHI installs it as a ReShade addon when ReShade is present or as a **standalone DLL** (no ReShade needed) when it isn't; 32-bit DirectX 9 and 11 games have experimental helper support (with DXVK).

- **⚙ → Install method**: switch between ReShade add-on and Standalone DLL, rename the standalone DLL (`winmm.dll` or `version.dll` on Vulkan), or adjust **Sub-pixel jitter**.
- **⚙ → Frame generation**: the method (DLSS-G or the XeMFG modes) and **Add frame generation** (experimental), which adds frame generation to games without built-in DLSS Frame Generation (RHI deploys the NVIDIA Streamline and DLSS files automatically).
- **⚙ → DLSS 5**: runs NVIDIA's DLSS 5 neural rendering in 64-bit DirectX 12 and Vulkan games. RHI puts `nvngx_dlssnr.dll` beside the game's exe for it. Restart the game once after turning it on; **Ctrl+F8** then turns it on and off in the game.
- **⚙ → Frame Warp** (experimental): NVIDIA Reflex 2 Frame Warp turns each frame to your latest mouse movement just before it's shown. For DirectX 12 games with DLSS on RTX cards. RHI puts `nvngx_latewarp.dll` next to the mod for it. Edges can smear in quick turns, and not every game works.

### DLSSG for SM86

Previously called **20/30 FG Unlock**. In **Extras → Games With DLSS Frame Gen**, choose **DLSSG for SM86**. Its settings offer DLSS up to 6X or XeSS running on CUDA up to 4X, subject to the game's limit. RHI checks for a supported RTX GPU, the driver version and Windows GPU scheduling before installation. You can continue after a warning.

RHI saves the configuration when you uninstall. Reinstalling in the same game folder restores supported settings onto the latest defaults. An existing game INI takes priority.

[DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86) turns on a game's greyed-out DLSS Frame Generation on RTX 20 and 30 (RTX 40 and 50 work too). DirectX 12 only. It needs NVIDIA driver R580 or newer and Hardware-accelerated GPU scheduling turned on in Windows. It's closed source.

- Start with `version.dll`; if frame generation doesn't appear in the game, try the next name.
- **⚙**: Frame Generation on/off, Engine (DLSS or XeSS), Max Frames (2X to 6X), Preset, Speed Tier, **Super Resolution** (including Auto Performance, Auto Precision, M-PERF and L-PERF), **Ray Reconstruction** (Off, Performance, Mixed) and Log detail. Settings are kept when the mod updates.

## BFI Presenter

[BFI Presenter](https://github.com/artzox/BFI-Presenter) by artzox adds black frame insertion for sharper motion on fixed-refresh displays. It flickers by design. It installs per game, from **Extras → Motion Clarity**.

- **Needs**: a fixed refresh rate (G-SYNC / VRR off) and no frame limiter. DirectX 9, 11 and 12 and OpenGL games use a ReShade addon; Vulkan and DXVK games use a Vulkan layer.

1. Click **Install**. RHI picks the right version for the game.
2. Open its **⚙**. **This game's setup** lists anything in the way, each with a one-click **Fix** (G-SYNC off, vertical sync on, no frame rate limit, maximum performance).
3. Set **Strobe** and the other options in the ⚙.

**GPU priority**: giving the presenter realtime GPU priority stops flicker in GPU-heavy moments. Click **Allow for my account** (one administrator prompt, then sign out of Windows and back in), then set **Presenter GPU priority**.

## HDR Bridge

[HDR Bridge](https://github.com/danyalziakhan/hdrbridge) by Danyal Zia Khan is for **SDR monitors**. It tells the game an HDR display is connected, so the game turns on its HDR output, then tone maps the picture back to SDR with its own adjustable curve. It installs per game, from **Extras → HDR on SDR Monitors**. It isn't meant for monitors that show HDR themselves.

- **Needs**: a 64-bit DirectX 11 or 12 game with ReShade (not the **No Addons** channel). Not for Vulkan, OpenGL or DXVK games.

1. Click **Install**. RHI puts the add-on next to ReShade and adds it to `LoadFromDllMain` in the game's `ReShade.ini`, which HDR Bridge needs.
2. Start the game, use fullscreen, and turn on HDR in the game's display settings.
3. Pick a look in the **⚙** (**Preset**), or in the **HDR Bridge** tab of the ReShade overlay, which has every setting.

**HDR Bridge ⚙**: **Tone mapping** (on or off), **Preset** (Standard, Vivid, Contrast, Cinematic, Bright, Soft, Reference) and **Borderless fullscreen**. Settings are saved in `hdrbridge.cfg` next to the add-on. In games that use an HDR10 swap chain the ReShade overlay looks washed out: in ReShade's Settings tab set **Overlay color space** to **SDR**.

RHI builds HDR Bridge from its source code and keeps it updated. **✕** removes the add-on, its `hdrbridge.cfg` and its `ReShade.ini` entry.

## DXVK and dgVoodoo2

### DXVK

[DXVK](https://github.com/doitsujin/dxvk) runs DX8 to DX11 games through Vulkan. Combined with Lilium's HDR fork, it gives older games scRGB HDR output.

- Offered under **Extras → API Upgrades** on DX8, DX9, DX10 and DX11 games that don't also use DX12 or Vulkan.
- Blocked in games on RHI's anti-cheat list.
- Not offered while RenoDX's [Source engine mod](#source-engine-games) is installed.

**DXVK ⚙**:

- **Variant**: **Lilium HDR** (default), **Development** or **Stable**.
- **Lilium Preset**: from **Safest** (very compatible) to **Experimental** (better HDR, more likely to cause issues).
- **Deploy dxvk.conf**.
- **DirectX 8 pipelines** (unreleased, DXVK Stable 3.2.1). Leave **Follow DXVK** selected or try **Reduce first-use stutter** if the game pauses when an effect first appears. This may lower sustained frame rates. The change applies on the next launch of this game. RHI leaves custom `dxvk.conf` files and the installed DXVK version unchanged.
- **Prefer DXGI Swapchain** and **DXVK as Native**: NVIDIA present-method settings.

When DXVK is installed, ReShade moves to the Vulkan layer and the game's API tag changes (for example `DX9 / VLK`). **✕** restores ReShade and the original API. Close the game before uninstalling.

### dgVoodoo2

[dgVoodoo2](https://github.com/dege-diosg/dgVoodoo2) runs DX9 games through DX11. It's offered on DX9 games and installed automatically by Luma and DLSS5 Feeder where needed. Its ⚙ has a **Version** picker.

**Older games.** Under **Extras → API Upgrades → API conversion**, choose the game EXE and its original graphics API. For supported DirectDraw, early Direct3D, DirectX 8 and Glide games, choose dgVoodoo2 with DirectX 11 or 12 output. DirectX 8 games can also use d3d8to9 for DirectX 9 output or the separate **DXVK** option for Vulkan. Install one converter at a time.

Review the file list, then choose **Download and install** or **Use local file...** for an original dgVoodoo2 ZIP or d3d8to9 DLL. For [NR Nexus](#using-nr-nexus), RHI 2.9.7.7 or newer can offer the compatible converter as part of its installation instead. To change or remove the converter, uninstall Bridge if present and open **Manage** on the same row.

## Custom DLLs

Put your own DLLs (mods RHI doesn't install, such as Special K) into games through RHI.

1. Drop the DLLs into RHI's custom DLL folder: Settings → Tools & Maintenance → **Custom DLLs**, or the ⚙ on the **Custom DLLs** row in a game's Extras.
2. In the game's **Extras → Custom DLLs**, pick which ones go in and the name each is installed as (for example `SpecialK64.dll` as `dxgi.dll`). Several can go into one game.

- RHI keeps the game's own file and puts it back when you remove one, and no other component overwrites a custom DLL.
- Drop a newer file with the same name into the folder and RHI updates it in every game it's in. Copies you replaced or deleted by hand are left alone.
- Single DLL files only.

## Anti-Deadzone

Use **Extras → Controller → Anti-Deadzone** when small stick movements do nothing in an offline game. This component adapts [RicardoMercy's Anti-Deadzone Manager](https://github.com/RicardoMercy/Anti-Deadzone-Manager) for RHI. You can close RHI after setup. Avoid games with anti-cheat.

1. Close the game. Select **Install Anti-Deadzone**. RHI inspects the game executable and suggests the matching DLL: `xinput1_4.dll` / `xinput1_3.dll` / `xinput9_1_0.dll` for XInput games, `dinput8.dll` for DirectInput 8 games (supports both Sony DualSense/DualShock 4 and Xbox/generic DirectInput layouts while leaving keyboards and mice untouched), or `version.dll` for Windows.Gaming.Input and native **DualSense / DualSense Edge / DualShock 4** (USB & Bluetooth, Raw Input & HID). A DLL name already in use is left alone.
2. Increase anti-deadzone gradually for the stick you want to adjust. At zero the stick is unchanged. If the camera or character starts moving by itself, increase that stick's buffer. Circle uses the distance from the centre. Cross and Square use the same per-axis calculation in this version.
3. Confirm the install, launch the game, then adjust live from the cog or the **RHI Overlay**. Switch off processing to compare. Reset restores zero adjustment on both sticks.
4. Set your preferred global defaults (shape, left/right anti-deadzone, and buffer) in **Settings → Miscellaneous** (under **Mods**), with an **Apply to all installed games** button to update existing installs. Anti-Deadzone can also be added to **Tune Presets**.
5. To change the DLL, close the game, uninstall and install again. Uninstall removes the proxy and its local profile. If another mod replaced the DLL, RHI leaves it alone.

## Gyro4All (controller gyro aiming)

[Gyro4All](https://github.com/gfgerard/Gyro4All) by gfgerard lets your controller's gyro aim the camera alongside the sticks. It's for **offline single-player games only**.

1. Open **Extras → Controller → Gyro4All** and select its settings cog.
2. Pick the DLL name: `winmm.dll`, `version.dll`, or `gyro4all.asi` (needs an ASI loader).
3. Click **Install**. **Supported games** opens Gyro4All's list of games.

- A controller icon appears next to the game's 32-bit / 64-bit tag.
- Your Gyro4All settings are kept when it updates, including through Update All.
- Already have a copy in the game? **Manage with RHI** adopts it.
- Some games ship an older Visual C++ runtime that stops Gyro4All loading (for example *Alan Wake 2*). RHI offers to rename those files (**Rename them**) and puts them back when you uninstall.

---

# Part 8: Experimental

The **Experimental** section holds features that are new and not fully tested. Expect rough edges, and remove an item if a game misbehaves. Each one says what it needs before you install it, and removes cleanly. They're **single player only** and are blocked in games on RHI's anti-cheat list. Close the game before installing or removing one.

## URTI (ray-traced reflections)

[URTI](https://github.com/Skynizz/URTI) by Skynizz adds reflections to DirectX 12 games that don't have them: puddles, wet streets, windows and polished floors. It comes in two versions, and RHI picks the one for the game (change it in the **⚙** under **Version**):

- **Unreal Engine** (v109): ambient occlusion and reflections, drawn just before the game's upscaler. Works best with DLSS on. Its author tested Stellar Blade and The Blood of Dawnwalker.
- **Other games** (v108): ray-traced reflections, made for Red Dead Redemption 2.

What to know:

- **Needs**: a 64-bit DirectX 12 game and ReShade 6.8 or newer with addon support. The version for other games also needs a ray tracing card (NVIDIA RTX 20 or newer, AMD RX 6000 or newer).
- **It's a work in progress**: in other games it may only partly work or show nothing. It doesn't draw while HSF is in the same game; RHI warns you.

1. Open **Experimental → Ray Tracing** and click **Install** on URTI. RHI installs it and switches it on.
2. Start the game. **Ctrl+F7** (Unreal Engine) or **F7** (other games) turns it on and off.
3. In Unreal Engine games, URTI's settings are in its own window in ReShade's menu. In other games they're in the **⚙**, with **Use RHI's profile** to go back to the recommended values.

## FrameWarp (reprojection)

[FrameWarp](https://github.com/xPoiler/Reshade-Asynchronous-Reprojection) (XPAR) by xPoiler makes turning and moving feel as smooth as your display's refresh rate, whatever frame rate the game runs at. On every refresh it re-projects the game's newest frame to where the camera is now, and its own frame generation keeps moving characters smooth too.

- **Needs**: a 64-bit DirectX 11, DirectX 12 or Vulkan game and ReShade with addon support. Uses the game's DLSS or FSR when it has them.
- **In its way**: any frame rate limiter (ReLimiter, Display Commander or the NVIDIA limit), GPU scheduling being off, or a missing Visual C++ runtime. RHI warns you about each before installing, and can turn the NVIDIA limit off for the game.

1. Open **Experimental → Reprojection** and click **Install** on FrameWarp.
2. Read the warnings, then **Install anyway**.
3. For Unreal Engine games with DLSS, RHI adds two launch options to the game's launch arguments in RHI. If you start the game from Steam, copy them into Steam's launch options too (the ⚙ has **Copy launch options**).
4. Run the game in a **borderless window** and use the **XPAR** tab in ReShade's overlay.

On NVIDIA cards its ⚙ can also add **NVIDIA Latewarp** (Reflex 2 Frame Warp).

## Reflex2Warp (NVIDIA Reflex 2 Frame Warp)

[Reflex2Warp](https://github.com/JeanueOW/reflex2warp) by JeanueOW brings NVIDIA's Reflex 2 Frame Warp to games that use DLSS but never shipped with it. Between the game's frames the camera follows your mouse, gamepad and movement at your display's refresh rate, so turning looks smooth even at 30 fps. It works with DLSS Frame Generation and keeps the HUD still where it can.

- **Needs**: a 64-bit DirectX 12 game with DLSS, a GeForce RTX card, and ReShade 6.8 or newer with addon support.
- **Single player only.** It hooks the game's NVIDIA libraries, which can get an online account banned.
- **FrameWarp or Reflex2Warp, not both**: they do the same job. RHI warns you if the other one is installed.

1. Open **Experimental → Reprojection** and click **Install** on Reflex2Warp. RHI adds the addon, its mouse helper and NVIDIA's Frame Warp file (`nvngx_latewarp.dll`), which goes next to the game's DLSS.
2. In the game, turn **DLSS** on and use a **borderless window**.
3. Turn the camera with the mouse a few times so it can measure your sensitivity. If turning feels off, press **F9**, turn exactly 360 degrees and press **F9** again.

**F8** turns it on and off. The **⚙** has the main settings; the rest are in ReShade's overlay under **Add-ons → Reflex2Warp**. With DLSS Frame Generation, try **Presentation → In the game's frames**.

## CRCGI (global illumination)

[CRCGI](https://github.com/FlibbertigibbetLollygagger/CRCGI-Compensated-Radiance-Cascade-SSGI) by FlibbertigibbetLollygagger adds bounced light and soft contact shadows: light from lit surfaces spills onto everything around them. It's a ReShade effect in two builds: **compute** (faster) and **pixel shader** (works everywhere). RHI picks one per game; change it in the **⚙**.

- **Needs**: ReShade 6.9 or newer, and a DirectX 10, 11 or 12, Vulkan or OpenGL game, 32 or 64-bit. DirectX 9 games need DXVK installed first.

1. Open **Experimental → Global Illumination** and click **Install** on CRCGI. RHI sets it up and turns it on.
2. Its **⚙** has the main settings: **Light** (strength, occlusion, bounce, sky light) and **Quality and speed**. **Reset to CRCGI's defaults** undoes your changes.
3. Everything else is in ReShade's overlay, under **CRCGI**. With addon support, its addon is under **Add-ons**, where you can also keep the effect off the game's interface.

In [CRCGI v5](https://github.com/FlibbertigibbetLollygagger/CRCGI-Compensated-Radiance-Cascade-SSGI/releases/tag/v5), **Cascades** defaults to 6 and accepts 4–8. **Probe density** defaults to 100%. Higher settings cost more GPU time and memory. The compute build uses **CRCGI_Compute.fx** and the pixel build uses **CRCGI_Pixel.fx**. Enable only one. Keep the standalone CTAO and tonemapper effects off when using CRCGI.

Click the installed version for its release notes. If v5 shows blocky patches, the author suggests switching to Advanced controls and turning off **Fog Fallback**.

---

# Part 9: Playing your games

## Launching games

**Ways to launch**: **▶ Launch**, double-clicking a game, **Y** on a controller, the tray menu, the taskbar jump list, or a desktop shortcut made with **Create Desktop Shortcut** (right-click a game). Shortcuts launch through RHI, so HDR and resolution switching still happen.

**How RHI starts a game.** It uses the first of these that applies:

1. Your **Launch executable** from [Game settings ⚙](#game-settings-).
2. An exe set by RHI's remote manifest.
3. **Steam**: through Steam, so its overlay and playtime tracking work.
4. **Epic**: through the Epic Games Launcher. When you've set launch arguments or a launch exe, RHI starts the launcher in the background first, then the game's exe.
5. **Xbox / Game Pass**: through the app's Windows entry.
6. Otherwise, the largest `.exe` in the game folder (ignoring uninstallers, anti-cheat installers, crash reporters, launchers and other helper programs).

While the game is running, its row is green.

**Minimise while a game runs** (Settings → Launch & presets → When a game starts): RHI minimises when you launch a game from it and comes back the way it was when the game closes. If you bring RHI back yourself or close it to the tray meanwhile, it's left as you put it.

### Safe mode (no mods)

Use it when a game crashes or looks wrong and you want to know whether a mod is the cause. Open the drop-down beside **▶ Launch** (Tabs and Spotlight) or right-click the game, then choose **Launch in safe mode (no mods)**.

1. RHI sets aside the files its components load through, by adding `.safemode` to their names. That covers ReShade, RenoDX, Luma, addons, OptiScaler, DXVK, RE Framework, the Extras and swapped DLSS / Streamline DLLs.
2. Where a mod had replaced one of the game's own files, the game's file goes back in its place.
3. The game starts. HDR, resolution, display layout and launch arguments work as usual.
4. When the game closes, everything goes back as it was.

Good to know:

- A bar at the bottom of the window names the game in safe mode. If the game never started, click **Put mods back**, or wait: RHI does it by itself after five minutes.
- While a game is in safe mode its sections are locked, and Refresh and Update All wait until its mods are back.
- If you close RHI while the game runs, the mods come back the next time RHI starts.
- Mods you installed yourself stay active. RHI names them when the game starts.
- NVIDIA driver settings, `Engine.ini` changes and other config edits are not undone.
- It doesn't work for games in protected `WindowsApps` folders, because RHI can't change files there.

## HDR auto-toggle

Turns Windows HDR on when a game starts and off when it closes.

- **For every game**: Settings → Launch & presets → When a game starts → **Windows HDR**. The ⚙ beside it chooses which monitors switch; with none ticked, only the primary monitor does.
- **For one game**: the **HDR** button next to Launch (purple = on). It overrides the global setting.

RHI remembers the games it started, so if you refresh or restart RHI while one is running, HDR and resolution still go back when it closes. If a game closed while RHI wasn't open, RHI switches them back the next time it starts. With more than one game running, they go back only when the last one closes.

## Resolution auto-toggle

Switches to a target resolution when a game starts and back when it closes.

- **For every game**: Settings → Launch & presets → When a game starts → **Change resolution** (⚙ for monitors) and **Resolution**.
- **For one game**: the **RES** button next to HDR.

Don't use the buttons? Hide them with **HDR button on game pages** and **Resolution button on game pages** in the same Settings card. A game's own choice still applies when you launch it.

## Display layout on launch

RHI can change which displays are on when it launches a game, and put your layout back when the game closes. For example, Windows can't turn HDR on while displays are duplicated, so you can go from Duplicate to just your HDR display for a game.

1. Open Settings → Launch & presets → When a game starts → **Display layout**.
2. Choose **Extend all displays**, **Duplicate all displays**, **Only one display**, **Main display** (every display stays on and the one you pick becomes the Windows main display, for games that always open on the main display), or a layout of your own. To save one, set Windows up the way you want it (Win+P or Windows display settings), then click **Save current layout**.
3. That's the default for every game. A game can have its own choice in its settings (⚙ beside its name) → Launching → **Display layout on launch**, and [display modes](#display-modes-monitor--tv) can set it too (for example, the TV as the main display in TV mode).

The layout changes before HDR and resolution on launch, and goes back after them. It only applies when you launch the game from RHI.

## Display modes (Monitor / TV)

A display mode is a saved set of the settings RHI applies to a game. Switch between them to move a game from your monitor to your TV, or to try different setups. Modes don't change your display themselves.

### Set it up

1. Open Settings → Launch & presets → **Display modes** and set **Show on game pages** to **On**.
2. RHI starts with two modes, **Monitor** and **TV**. Use **Add mode** for more (up to 6); a mode's **⋯** menu renames, moves or deletes it.
3. Click **Edit...** on a mode and set its values, for example DLDSR on, DLSS preset M at 50% and HDR on. A mode only needs the values that differ; anything it has no value for uses the game's normal value.

### Use it

- The mode switch appears on each game's page, and in the game's right-click menu under **Display mode**.
- Click a mode to switch the game to it. Click the active mode again (or pick **Off**) to go back to your global settings.
- **Switch all games** (in the Settings card) puts every game in one mode at once, or turns every game's mode off.
- **Custom mode for one game**: click the ⚙ beside a game's mode switch, then **Create custom mode**. Tick the settings it changes and set their values.

### What a mode can change

- RenoDX peak, game and UI brightness, RTX HDR peak brightness, and NR Nexus peak brightness (0 for Auto, or 400–4000 nits).
- ReLimiter, Display Commander and NVIDIA driver frame rate caps.
- DLSS frame generation (off, 2x to 6x or dynamic), and DLSS Super Resolution and Ray Reconstruction presets and render scales.
- The ReShade preset, the ReShade overlay and screenshot keys, and the ReLimiter OSD key.
- When you launch from RHI: the display layout, Windows HDR, which display gets HDR, the resolution and the launch arguments.

Values stored in the game's files are written as soon as you switch, so they also apply when you start the game from Steam. A game's mode can't be switched while the game is running.

### Switch modes from a script

A script, a shortcut or a tool that moves your desktop to the TV can switch every game (or one game) to a mode without you opening RHI. The **i** button beside the Display modes title has ready-to-copy PowerShell lines with your own mode names. If RHI isn't open it starts first, and the command reports whether it worked (add `--quiet` to keep its result line out of your script's output). [RHI.Cli](#rhicli-scripts-and-ai-assistants) can do the same.

## RHI overlay

The RHI overlay is a full-screen RHI page you open over a game, like the Steam overlay. Nothing is installed into the game: it's a window of RHI's own, so it works with any game and any graphics API. RHI has to be running (the tray is fine).

### Turn it on

It's off by default. Open Settings → **Overlay, Quick Switch & Achievements** → **RHI overlay** and set **RHI overlay** to **On**. The same card changes the hotkey and the controller shortcut.

### Open and close

- **Keyboard**: press **Alt + `** in the game. Press it again, or **Esc**, to go back.
- **Controller**: hold **View + Menu** (Share + Options on PlayStation) for half a second. Inside: D-pad to move, **A** to select, **B** to go back, **LB / RB** to jump between columns, right stick to scroll.
- It only opens over games in your RHI library, and closes by itself if you Alt+Tab away or the game exits.
- It works in borderless and windowed games and games using Windows' fullscreen optimisations. It can't show over true exclusive fullscreen; switch the game to borderless if nothing appears.
- To turn it off for one game, use [Game settings ⚙](#game-settings-) → **RHI overlay**.

### What it shows

| Section | What it shows |
|---|---|
| **Quick switch & Recently played** | When Quick Switch is enabled, suspend the current game right beside **Back to game**, swap straight to a suspended game in one click from **Quick switch**, or launch one of your 5 **Recently played** games behind a full-screen artwork loading splash so you never drop back to the desktop. |
| **Session and playtime** | How long you've been playing, your total playtime, whether Windows HDR is on for the game's monitor (with its peak brightness), your **controller battery** level and charging status (beside the clock, turning colour when low) and, on handhelds and laptops, the PC battery. Total playtime is Steam's own count for Steam games; for other games RHI counts the time the game is in front. |
| **Achievements** | Your Steam or Xbox achievements for the game, with search, unlock dates and rarity. Locked ones are sorted most-earned first. |
| **Screenshots** | The game's screenshots, newest first. Click one for a large view with **Previous** / **Next**, **Copy**, **Delete** (to the Recycle Bin), **Open** and **Show in folder**. New screenshots appear while the page is open. |
| **This game** | What RHI has installed in the game, with versions and any updates waiting, plus its DLSS and Streamline versions and the presets and render scale in its NVIDIA profile. |
| **Your notes** | Your notes for the game, saved as you type. |
| **Mod notes** | The RenoDX and Luma notes for the game. |
| **Links** | PCGamingWiki, Nexus Mods and Steam Community first, then the game's mod pages (ultrawide fix, Ultra+, Discord). |

On wide screens there are three columns (game info, screenshots, achievements); narrower windows get two or one.

**Ultra+ Settings Overlay (`Alt + U`)**: in any game using [Ultra+](https://theultraplace.com), press **Alt + U** to slide RHI's native **Ultra+ settings** flyout straight in over the right side of the game while watching the game update live on the left — with search, category filtering, performance cost hints, custom presets, and one-click undo. Works even when the main RHI Overlay is off (customise the keybind in **Settings → Overlay & Quick Switch**), and is also available from the **Ultra+ settings** button at the top of the RHI Overlay.

**Pause the game while open** (Settings, off by default, experimental): Windows can't stop a game reading the controller in the background, so the game also reacts to the buttons you press in the overlay. This option freezes the game until you go back. Use it with single-player games only.

**Game notes** can also be edited in RHI: right-click a game → **Game notes…**.

## Suspend & Resume (Quick Switch)

Pause a running single-player game at 0% CPU and GPU, free its memory, and jump straight back in whenever you're ready — up to **2 suspended games and 1 active** (3 games total).

> **Best experienced with the RHI Overlay.** Turn on the [RHI overlay](#rhi-overlay) for the smoothest Quick Resume experience: suspend your current game right beside **Back to game**, switch straight to any suspended game in one click from **Quick switch**, or launch one of your 5 **Recently played** games behind a full-screen artwork loading splash so you never drop back to the desktop.

### Turn it on

**Quick Switch** is off by default.

- **Globally**: open Settings → **Overlay, Quick Switch & Achievements** → **Quick Switch** and turn **Quick Switch** on.
- **Per game**: opt individual games in or out under each game's **ReShade ⚙ → Shaders and addons**.

When Quick Switch is enabled for a game, RHI installs its bundled Quick Switch ReShade add-on (`RHI.QuickSwitch.addon64` / `.addon32`, including `C:\ProgramData\ReShade\` for Vulkan games). This lets DirectX 12 games release their VRAM when suspended and restore residency on resume, DirectX 10/11 games trim GPU memory, and DirectX 9, OpenGL, and Vulkan games park cleanly.

### Ways to suspend and switch

- **RHI Overlay**: click **Suspend game** beside **Back to game**, or pick a suspended game from the **Quick switch** card.
- **Global Quick Switch hotkey**: press `Ctrl` + your overlay hotkey (default `Ctrl + Alt + \``, configurable under Settings → **Overlay, Quick Switch & Achievements** → **Quick Switch**) in a game to cycle straight through your suspended games behind a smooth full-screen artwork transition.
- **From RHI**: use the **Launch** button menu or right-click menu (**Suspend** / **Resume**). Launching a new game while one is running also offers to suspend the running game.
- **RHI.Cli and MCP**: `game suspend` / `game resume` and `rhi_suspend_game` / `rhi_resume_game`.

### Good to know

- **Auto-resume on exit**: closing a running game while another is suspended automatically resumes the suspended game instead of dropping you back to the desktop, and RHI won't steal focus while a game is running or suspended.
- **Display settings**: suspending back to the desktop restores your display layout, HDR, and resolution; resuming re-applies them.
- **Spotlight status**: suspended games show an amber **Suspended** badge on Spotlight covers along with their parked VRAM usage.
- **Safe across restarts**: suspended games stay safely parked if you restart or update RHI, and re-attach automatically when RHI opens again.
- **Single-player only**: don't use Quick Switch with online or anti-cheat games.

## Gameplay recording, Instant Replay, RHI Pictures & HDR snipping

RHI includes a built-in, zero-bloat capture suite (`RHI.Capture.exe`) that replaces **NVIDIA ShadowPlay / NVIDIA App**, **Windows Snipping Tool**, and **ShareX** in one place — with **zero game DLL injection** (100% anti-cheat safe) and zero-copy GPU hardware encoding on **NVIDIA (NVENC)**, **AMD (AMF)**, and **Intel (QSV)**.

Configure everything in **Settings → Capture & Replay**:

- **Full game & desktop recording (`Alt + F9`):** Capture gameplay or your entire desktop to MP4 with **Auto (10-bit HDR10)** (native BT.2020 PQ HDR10 when Windows HDR is active, SDR otherwise), **Tonemap to SDR**, or **SDR only**, using **HEVC (H.265)**, **AV1**, or **H.264**, **Limited (standard)** or **Full** colour range, **128 kbps AAC**, **192 kbps AAC**, or **Lossless (FLAC)** audio, **Stereo (downmix)** or **Surround (keep 5.1 / 7.1)** (native 5.1 on AAC/FLAC and native 7.1 on Lossless FLAC), an optional separate microphone audio track, and a **Max file size** cap (presets like 99 MB for Discord, or any **Custom** MB limit).
- **Instant Replay (`Alt + F10`), Toggle Replay (`Shift + Alt + F10`) & in-game Recording flyout (`Alt + Z`):** Keep the last 15 s – 5 min rolling in RAM (zero SSD wear) and save clips on demand. Enable **Arm replay only in games** so RHI automatically arms Replay whenever any game in your library is running (including games launched directly from Steam, Epic, or the desktop) and keeps your GPU idle on the desktop. Toggle Replay on/off anytime with `Shift + Alt + F10` (with distinct on/off chimes), or press **`Alt + Z`** in any game to open the right-side **Recording** flyout. Capture hotkeys also accept standalone keys (`Print Screen`, `F1–F24`, `Page Up`/`Page Down`, etc.), `Esc` to unbind, and `Backspace` to reset to default.
- **Instant Screenshot (`Alt + F1`) & RHI Pictures:** Press `Alt + F1` (or bind `Print Screen`) to snap a full-window or full-monitor **16-bit HDR PNG** (or SDR PNG) straight to `Pictures\RHI Pictures\<Game Name>\` and your clipboard with a gentle ding.
- **ShareX-style region recording & frozen 16-bit HDR PNG snips:** Hover any open window, panel, or monitor and click once — or drag any custom box — on the desktop or over a game window:
  - **Snip image (`Shift + Alt + S`):** Freezes the screen instantly (so tooltips and menus stay put), captures a true **16-bit HDR PNG** (or SDR PNG) into `RHI Pictures`, and copies it straight to your clipboard — with an option to keep snips **clipboard-only** without writing to disk.
  - **Record region (`Shift + Alt + F9`):** Records just that box with an unobtrusive outline (excluded from the video), saves the clip and copies it straight to your clipboard, with an optional gentle completion ding.
- **Clips card:** Browse your saved `.mp4` recordings right inside Spotlight's **Clips** card.

## Screenshots

In Spotlight, the picture button beside the game's name opens the game's screenshots in the side panel, newest first.

- Click a screenshot to open it. Right-click it to set it as the game's banner, copy it, show it in its folder or delete it (to the Recycle Bin).
- **Merged RHI Pictures & ReShade gallery:** By default, Spotlight's **Screenshots** card and the in-game Overlay gallery automatically merge your **RHI Pictures** (`Pictures\RHI Pictures\<Game Name>\`) and **ReShade** screenshots newest-first, using identical per-game folder names and refreshing immediately after every shot or snip.
- **Choose RHI or ReShade as your main screenshot tool:** In **Settings → Capture & Replay**, set **Main screenshot tool** to **RHI** to automatically unbind ReShade's screenshot key (`KeyScreenshot`) across non-locked games and optionally move your existing ReShade screenshots into RHI Pictures — so you can bind `Print Screen` or any key to RHI with no duplicate screenshots. Toggle **Per-game picture folders** or pick a custom pictures folder (with a move-files prompt) in the same section.

**Show screenshots from Steam, the NVIDIA App, Game Bar or another tool**

1. Open the game's Screenshots panel in Spotlight.
2. Click **Choose folder…** and pick the folder that tool saves this game's screenshots to.
3. RHI now shows every picture in that folder, here and in the RHI overlay.

Each game keeps its own folder. **Use default** goes back to ReShade's folder. HDR `.jxr` screenshots may not show a preview; use **Open**.

## Achievements

Spotlight and the RHI overlay can show your Steam and Xbox achievements for the selected game. Turn each store on in Settings → **Overlay & Achievements** → **Achievements**; both are off by default.

- In Spotlight, your progress, latest unlock and recent unlocks show under the Launch button. Click it for the full list, with unlock dates, rarity and search.
- In Spotlight, the pin in the corner of the banner's achievements moves them into their own card beside the game page, always on show. The pin on the card puts them back.
- **Show hidden** beside the search shows the name and description of hidden achievements you haven't unlocked yet (they may spoil the story).
- **Steam**: read from Steam's files on your PC, so no sign-in, API key or public profile is needed. A game shows its achievements once you've run it on this PC.
- **Xbox and Game Pass**: read from the Xbox app's data on your PC. If a game shows nothing, open its page in the Xbox app once.
- **Newer Xbox games**: the Xbox app no longer keeps achievements on your PC for them. Add your own free **OpenXBL API key** (under the Xbox switch in Settings → Overlay & Achievements → Achievements; **Get a free API key** opens xbl.io, where you sign in with your Xbox account and copy your key; paste it and click **Save**) and RHI reads your achievements from your Xbox account instead, with unlock dates, rarity and Gamerscore. Keep the key to yourself.

## System tray and jump list

Settings → General → **Windows and Admin Mode**:

- **Close to tray**: closing the window hides RHI to the tray. Double-click the tray icon to reopen it.
- **Recent games in tray menu**: your last five launched games in the tray menu and the taskbar jump list.
- **Start with Windows**: starts RHI minimised to the tray when you sign in. Works with Admin Mode.

Starting RHI again while it's running brings the existing window to the front.

---

# Part 10: The Settings page

The Settings page is one scrolling page with ten sections: General, Accounts & Data, ReShade, RenoDX & Luma, Displays, Launch & presets, DLSS / Streamline, Driver Settings, Components, Overlay & Achievements, and Tools & Maintenance.

- **Find a setting (`Ctrl + F` / `Ctrl + K`)** at the top of the sidebar searches every label, description and tooltip across all 16 pages (including collapsed cards). Click a result to jump straight to that page, expand the card and highlight the exact setting.
- **Grouped sidebar:** Settings is organised into **Quick Settings** (home page with your most-used toggles and quick-jump tiles) plus 5 clean groups — **App**, **Gaming**, **Display & GPU**, **Mods**, and **System** — each opening a focused single-category page (including a dedicated **Capture & Replay** page). On narrow windows the sidebar automatically becomes a compact top category dropdown.
- **Collapsible cards:** Multi-card pages let you click any card header (`▾` / `▸`) to collapse or expand it.
- Each card has a short description; longer explanations are behind its **More** link (Settings search still finds them).
- Lists (display modes, Tune presets, custom OptiScaler builds) have **Edit...** and a **⋯** menu to rename, move, hide, delete or replace an entry.

## General

**Updates**

| Setting | What it does |
|---|---|
| **Check for updates** | Checks every component and the app straight away. The panel above it shows when the next automatic check runs and when the last one ran. |
| **Background checks** | **On** (default): checks after startup, then every hour with a [GitHub token](#add-a-github-token-recommended), or every 4 hours without one. **Minimal**: only refreshes RHI's data automatically; components are checked when you click Refresh, Update All or Check for updates. |
| **Get beta updates** | Off by default. Gets test builds of the next version early. You move to the full release when it's out, and turning it off never downgrades you. While you're on a beta, **Back to stable** below it downloads and installs the latest stable release. |
| **Components to check** | **Choose** picks which components Update All and update checks cover for every game: ReShade, RenoDX, ReLimiter, Display Commander, OptiScaler, RE Framework, DXVK, Luma. |
| **Automatic updates → Components** | Off by default. On: component updates are installed in the background. Games that are running are updated after they close. |

RHI's own updates are never installed without asking.

### Windows and Admin Mode

| Setting | What it does |
|---|---|
| **Close to tray**, **Recent games in tray menu**, **Start with Windows** | See [System tray and jump list](#system-tray-and-jump-list). |
| **Admin Mode** | RHI starts as administrator without a prompt each time (through a scheduled task called "RHI Admin Mode"). Needed for per-game Driver Settings, ReBAR, the DLSS indicator, DLDSR and restarting the driver (RTX HDR and the RTX Video indicators ask for admin rights each time without it). Turning it on or off asks for permission once and takes effect after RHI restarts. If Admin Mode didn't work on battery power (handhelds and laptops) before 2.9.6.6, turn it off and on again to fix it. |
| **RHI.Cli (scripts and agents)** | Off by default. Lets [RHI.Cli](#rhicli-scripts-and-ai-assistants) and AI assistants control RHI. |
| **Drop Helper** | On by default; only used in Admin Mode. Lets you drag files from Discord and browsers onto RHI while it runs as administrator. Needs a restart to take effect. |
| **Controller support** | On by default. See [Controller support](#controller-support). |

**Language and appearance**: language, colour theme, saved themes and sizes. See [Language](#language) and [Colours and sizes](#colours-and-sizes).

## Accounts & Data

- **GitHub token**: see [Add a GitHub token](#add-a-github-token-recommended).
- **Mod data source**: **RHI Database** (default) or **RenoDX Wiki**. Changing it refreshes the library.
- **Nexus Mods**: **Add key** asks for your personal API key (from the bottom of your Nexus Mods API Keys page; the link is in the dialog). The status shows your name and whether the account is Premium or Free. With a key, Premium accounts download RenoDX, Luma and supported Recommended Mods inside RHI. Free accounts go straight to the file's download page. Recommended Mods marked as manual always open in your browser. **Disconnect** removes the key. See [RenoDX](#how-a-game-gets-its-mod) and [Luma Framework](#luma-framework).
- **Artwork**: **Use my Steam library artwork**, **Fill in missing artwork from SteamGridDB** and your **SteamGridDB API key** (with a link to get a free one). See [Artwork](#artwork).

## ReShade, RenoDX & Luma

Defaults for every game using ReShade. Each game can still change these in its own ReShade ⚙.

- **Keys, screenshots and brightness**: see [Settings for every game](#settings-for-every-game).
- **Shaders and addons**: **Shaders** (see [Shader packs](#choose-which-shaders-every-game-gets)), **Download all shaders** and **Addon watch folder** (see [Addon watch folder](#addon-watch-folder)).

## Displays

**Monitors**: every connected monitor, with its **Resolution**, **Refresh rate**, **HDR** switch and **Colour profile** (like Windows Settings › Display › Colour profile: HDR profiles when HDR is on, including the ones Windows HDR Calibration makes, SDR profiles when it's off). Changes apply straight away. After a resolution or refresh rate change, click **Keep** within 15 seconds or it goes back by itself, so a monitor that goes blank fixes itself. **Windows HDR Calibration** opens Microsoft's app (or its Microsoft Store page), and **Display colour calibration** opens Windows' SDR calibration.

- **Windows HDR desktop controls** (per HDR monitor, under **Monitors**):
  - **Desktop EOTF Boost (experimental)**: brightens a dim HDR desktop with a fixed curve and optional **Highlight roll-off** near peak brightness. Pauses automatically for detected games (including SDR games) and restores your original profile on exit. Needs a compatible per-user Windows HDR Calibration profile.
  - **SDR gamma correction (experimental)**: deepens washed-out SDR shadows in Windows HDR (gamma 2.2 or 2.4, with a **Black floor** adjustment). Pauses for detected HDR games by default (overridable per game in **Game settings**) and restores your original calibration on exit. Needs a compatible per-user Windows HDR Calibration profile.
  - **SDR paper white (nits)**: set SDR white brightness directly in nits (80–480 nits, no calibration profile needed) instead of following Windows' slider. Exiting RHI restores the previous level; moving Windows' own slider hands control back to Windows.
  - All three are also controllable from `RHI.Cli` / MCP (`monitor gamma`).

**Colour** (NVIDIA displays), side by side:

- **Output colour**: pick a monitor, set **Colour depth** (8, 10 or 12 bpc) and **Dynamic range** (Full or Limited), then click **Apply**.
- **Digital vibrance** (**Adjust**): per-monitor saturation, reapplied every time RHI starts.

**DLDSR**: switch NVIDIA DLDSR setups without opening NVIDIA Control Panel. Needs Admin Mode. The current state is on the left and your saved states on the right.

1. In NVIDIA Control Panel, set the DSR factors you want (Manage 3D Settings → DSR – Factors).
2. In RHI, click **Capture current** and name the state (for example "2.25x only").
3. Repeat for each setup you want, including one with DLDSR off.
4. Later, pick a state under **Saved state** and click **Apply**. **Smoothness** has its own slider and **Set** button.

Applying restarts the graphics driver: the screen goes black for about 15 seconds, and GPU overclocks and undervolts (MSI Afterburner, the NVIDIA App's tuning) are reset, so reapply them afterwards. The **i** button has step-by-step help.

**RTX Video**: RTX Video Super Resolution and RTX Video HDR, for videos in browsers and video players (not games). Needs an RTX card. Shows live whether each is active on a video. Without the NVIDIA App you get Super Resolution, HDR on/off and the status indicators (changing an indicator then needs admin rights and a graphics driver restart, and browsers need reopening afterwards); on stripped / NVCleanstall drivers with neither the NVIDIA App nor Control Panel installed, RHI saves settings directly to the driver's registry via an **Apply** button with an optional graphics driver restart. GPU priority and the HDR sliders need the NVIDIA App.

- **Super Resolution**: Off, Auto or a fixed quality.
- **HDR**: on or off, with peak brightness, middle grey, contrast and saturation. Needs Windows HDR on.

## Launch & presets

What RHI does when it launches a game.

- **When a game starts**: **Windows HDR**, **Change resolution** and the target **Resolution** (see [HDR auto-toggle](#hdr-auto-toggle)), **Minimise while a game runs** (see [Launching games](#launching-games)), **Display layout** (see [Display layout on launch](#display-layout-on-launch)), and the two options that hide the HDR and Resolution buttons on game pages.
- **Display modes**: see [Display modes](#display-modes-monitor--tv).
- **Tune presets**: see [Tune presets](#tune-presets).

## DLSS / Streamline settings

- **Defaults → Configure defaults**: your preferred version, preset and render scale for Super Resolution, Ray Reconstruction, Frame Generation and Neural Rendering, plus the Streamline version. Leave a column on **Default** to leave it unchanged. Used by Quick Apply and Batch deploy.
- **Updates and options**: **Automatic updates** for **DLSS** and **Streamline** (Off by default). When a new version is released, games on the previous newest version are moved to it; games where you chose an older version are left alone.
- **DLSS indicator**: shows DLSS information in games. Needs Admin Mode.
- **Multi frame generation (RTX 50)**: default **Max frames** and **Target FPS** for Dynamic Multi Frame Generation.
- **Batch deploy**: push versions and presets to many games at once.
  1. Click **Batch deploy** and tick the games.
  2. Choose the versions and presets.
  3. Click **Deploy**. Games already on the chosen version are skipped. **Restore** puts back the originals for the ticked games.

## Driver Settings (for every game)

NVIDIA driver defaults for every game. A game's own [Driver Settings](#driver-settings) section overrides these.

**Driver updates**: the installed and latest driver, **Check now**, Game Ready or Studio, and how drivers are installed. See [NVIDIA driver updates](#nvidia-driver-updates).

**Driver defaults**

- **VSync**, **Frame rate limit** (Off, a VRR cap or Custom; games with ReLimiter or Display Commander are set to Off so the limiters don't fight), **Preferred refresh rate** and **Power mode**.
- **G-Sync**, **G-Sync mode** (Off, Fullscreen only, Fullscreen/Windowed) and the **G-Sync indicator**.
- **G-SYNC on each monitor** (the ⚙ beside G-Sync): the same switch as in the NVIDIA App, which G-SYNC Compatible monitors that NVIDIA hasn't validated need before G-SYNC works on them.
  1. Click the ⚙ and set each monitor to **Allowed** or **Off**.
  2. Restart Windows, or click **Restart driver now** (needs Admin Mode; screens go black for a few seconds, and GPU overclocks are reset).
- **Shader cache size** (512MB up to Unlimited; default 16GB) and **Shader pre-compile**.
- **Compile shaders now**: runs NVIDIA's shader compiler straight away instead of waiting for your PC to be idle, so games stutter less the first time you play them after a driver update. It shows progress, takes a few minutes, and the same button stops it.
- **ReBAR** and **ReBAR size limit** (need Admin Mode).

**Profiles**

- **Create missing profiles**: creates NVIDIA profiles for library games that don't have one, so global settings apply to them.
- **Back up profiles** / **Restore profiles**: saves and restores your library games' NVIDIA settings (driver settings, DLSS presets, render scales, MFG, RTX HDR), for example after a driver reinstall.
- **Remove NVIDIA App override limits...**: stops the NVIDIA App resetting DLSS presets and versions on games it doesn't support. Run it again after a driver or NVIDIA App update.
- **Reset all game profiles** removes every per-game override and resets the global settings. **Clear shader cache** deletes NVIDIA's shader caches. Both ask first and can't be undone.

## Components

Defaults for each component. Each game's ⚙ overrides these.

- **ReLimiter**: see [ReLimiter](#relimiter). Also **Driver FPS limit on install**: **Turn off** (default) sets a game's NVIDIA FPS limit to Off when you install ReLimiter or Display Commander; **Leave alone** keeps each game's own limit when you install or remove them and when you choose a global FPS limit.
- **OptiScaler**: see [Before your first install](#before-your-first-install), with **Custom OptiScaler builds** under it (see [Custom OptiScaler builds](#custom-optiscaler-builds)).
- **GITC Uplift and HSF keys** (one card): Uplift's **NR on/off key** with **Write key to all Uplift games**, and HSF's in-game keys (including **Overlay corner**) with **Write keys to all HSF games**.

## Overlay, Quick Switch & Achievements

- **RHI overlay**: **RHI overlay** (off by default), **Controller (hold View + Menu)**, **Hotkey** (click the box and press a key with Ctrl or Alt; Backspace puts back Alt + `) and **Pause the game while open**. The line under the card says when another program already uses the key. See [RHI overlay](#rhi-overlay).
- **Quick Switch**: **Quick Switch** (off by default, up to 2 suspended / 3 games total; per-game opt-in/out under each game's ReShade ⚙) and **Quick switch hotkey** (default `Ctrl + Alt + \``). See [Suspend & Resume (Quick Switch)](#suspend--resume-quick-switch).
- **Achievements**: **Steam** and **Xbox**, both off by default, and an optional **OpenXBL API key** under the Xbox switch for newer Xbox games. See [Achievements](#achievements).

## Tools & Maintenance

- **Game library**: your [custom game folders](#custom-game-folders), and **Removed games** with **Restore** for each.
- **ZeroHook**: the installed version, **Show in top bar**, **Automatic updates**, **Open**, **Update now**, **GitHub page** and **Remove**. See [ZeroHook](#zerohook-starlit-observatory-and-ultra-mod-manager).
- **Starlit Observatory**: the installed version, **Show in top bar**, **Automatic updates**, **Open**, **Update now**, **GitHub page** and **Remove**. See [Starlit Observatory](#zerohook-starlit-observatory-and-ultra-mod-manager).
- **Data location**: move RHI's data between AppData and RHI's installation folder. See [Data location](#data-location).
- **Custom DLLs**: opens your custom DLL folder. See [Custom DLLs](#custom-dlls).
- **Backup and restore**: see [Backup and restore](#backup-and-restore).
- **Deploy to many games**: deploy `ReShade.ini`, `relimiter.ini`, `DisplayCommander.ini` or `OptiScaler.ini` to many games at once, or a **ReShade preset**.
- **Folders and logs**: **RHI data**, **Downloads**, **Custom**, **Logs**, **Copy logs** (zips your logs and copies them to the clipboard to paste into Discord; logs and crash reports hide your Windows user name and account IDs) and **Export game data** (zips your library's detection data for sharing).
- **Troubleshooting**:
  - **Full refresh**: clears RHI's caches and rescans everything from scratch. Use it when something looks out of date. If it's only one game, [refresh just that one](#fully-refresh-one-game) instead.
  - **Purge staging files**: deletes cached downloads to free space. They download again when needed.

---

# Part 11: Updates, backups and maintenance

## Update All

**Update All** on the top bar updates installed components across your library, in this order: ReShade, RenoDX, ReLimiter, Display Commander, OptiScaler, RE Framework, DXVK, Luma and DOF Fix.

**See what it will do**: point at the button to see each game and its updates. If some updates can't be installed, RHI lists them when it's done, with the reason when it knows it.

**Leave something out**

- For every game: Settings → General → **Components to check** → **Choose**. RHI then stops checking that component too, and automatic updates leave it alone.
- For one game: the component's ⚙ → **Update All** → **Exclude**.

**Always skipped**: hidden games, Legacy and Custom ReShade, a ReLimiter version you picked, pinned OptiScaler builds and releases, custom OptiScaler builds, and files that belong to another tool.

Good to know:

- ReShade is reinstalled in every ReShade game. The other components are only updated where there's an update.
- Vulkan games share one ReShade; if one Vulkan game is excluded, the shared copy isn't updated.

## Automatic and background checks

- With **Background checks** on, RHI checks a few minutes after startup and then every hour with a GitHub token (every 4 hours without one).
- Shader packs, addons, and the Extras and Experimental tools (HSF, GITC Uplift, the MFG unlockers, RTX Encore, BFI Presenter, HDR Bridge, Unity Upscaler Bridge, URTI, CRCGI, FrameWarp, Reflex2Warp) aren't part of Update All. RHI downloads their new versions at startup and at each check, and puts them into your games when **Automatic updates → Components** is on. With it off, RHI doesn't change files in your games on its own.
- With **Automatic updates → Components** on, component updates are installed without asking. Games that are running are updated after they close.
- Every component update is listed in the **Updates** window (status bar, or Help → Update log).

### When an author pulls a release

Sometimes an author withdraws a release (for example by turning it into a pre-release). RHI never goes back to an older release on its own: it keeps the version you have and says so in the status bar. **Component Updates** (Updates, bottom right) lists the pulled release with two buttons: **Roll back** to the author's latest, or **Keep** the one you have.

DXVK and Universal MFG Unlocker download only when a game uses them or you install them, since antivirus programs often flag them as false positives. If an antivirus deletes a file straight after RHI downloads it, RHI tells you and explains how to add an exclusion.

## App updates

RHI checks for a new version at startup, at each background check, on **Check for updates**, and when you click the version number.

1. When an update is found, click **Update Now** (or **Later**).
2. RHI downloads it and checks that it's exactly the file published on GitHub (SHA-256). If it isn't, or that can't be checked, nothing is installed and RHI tells you why.
3. A small progress window shows while it installs. Windows asks for permission unless Admin Mode is on.
4. RHI reopens and shows What's New. Your install folder and shortcuts stay as they were.

**Beta updates**: turn on **Get beta updates** in Settings → General → Updates to get test builds early. **Back to stable** (shown while you're on a beta) installs the latest stable release.

## GitHub rate limit

Without a token, GitHub allows 60 requests an hour. When that runs out, downloads and checks fail for the rest of the hour. RHI saves requests by remembering what it has already checked, but adding a [GitHub token](#add-a-github-token-recommended) is the fix.

## Backup and restore

Reformatting or moving to a new PC? RHI can bring everything with it.

### Set up backups

1. Open Settings → Tools & Maintenance → **Backup and restore**.
2. Click **Choose folder...** and pick a folder that survives a reformat: another drive, OneDrive or a USB stick.
3. Set **Automatic backups** to **On**. RHI then backs up at most once a day, only when something changed, and keeps the newest 5. **Back up now** makes one straight away; RHI never deletes backups you make yourself.

### Restore

1. On a fresh install, click **Choose a backup...** on the welcome window. On an existing install, use **Restore from a backup...** in the same Settings card.
2. RHI restarts and scans your games.
3. A **Restore your games** list shows what was installed in each game, all ticked. Untick anything you don't want, then click **Restore**. RHI reinstalls it all with your settings.

### What's in a backup

| Included | Not included |
|---|---|
| RHI's settings and every per-game choice | Your GitHub token and API keys |
| Your presets, saved inis, custom builds, custom shaders and addons, and custom artwork | Downloads RHI can get again |
| Which components were installed in each game: ReShade, DXVK, RE Framework, RenoDX, Luma, ReLimiter, Display Commander, DOF Fix, OptiScaler | Extras such as HSF, RTX Encore and the MFG unlockers, and DLSS / Streamline swaps: set them up again from each game's page (their settings are kept) |
| Each game's settings files (ReShade, ReLimiter, Display Commander, OptiScaler, HSF, DXVK) and its ReShade preset | |
| Your NVIDIA driver settings | |
| Game notes, playtime, play activity and collections | The **Recent changes** history |

Settings replaced by a restore are kept in `%LOCALAPPDATA%\RHI\Backups\`.

## Where Game Overrides went

The **Game Overrides** section was removed in RHI 2.9.6.3. Every setting it had is in one of these places:

| Setting | Where it is |
|---|---|
| Game name, Bitness, Graphics API, Launch executable and arguments, Reset | [Game settings ⚙](#game-settings-) |
| Wiki mod name, Wiki lookup | RenoDX ⚙ → **Mod matching** |
| ReShade channel, ReShade DLL name, Shaders, Addons, Select ReShade Preset | [ReShade ⚙](#reshade-) |
| Display Commander and OptiScaler DLL names | Their own ⚙ |
| Update inclusion | The **Update All** row in each component's ⚙ |

## Management

| Button | What it does |
|---|---|
| **Remove from RHI** | Removes the game from every list. See [Removing a game from RHI](#removing-a-game-from-rhi). |
| **Copy Report** | Builds a report of this game's detection and install state for bug reports. RHI asks you to correct any wrong values first, lets you add a description, then copies the report to the clipboard. |

**Install folder** (Change and Reset) is in the game's settings (⚙ beside its name) → Launching. See [When a game moves](#when-a-game-moves).

---

# Part 12: More ways to install

## Drag and drop

Drop any of these onto the RHI window:

| You drop | RHI does |
|---|---|
| A game `.exe` | Asks for a name and adds the game |
| `.addon64` / `.addon32` / `.addon` | Asks which game, confirms, then installs it. Luma addons go through the Luma install |
| A Luma `.zip` / `.7z` | Installs the Luma mod |
| An HSF build's zip | Asks which game and installs it as a test build |
| An archive with an `OptiScaler.dll` in it | Offers to add it as a custom OptiScaler build |
| Another archive (`.zip`, `.7z`, `.rar`, `.tar`, `.gz` and more) | Extracts it and installs the RenoDX or Luma addons inside |
| A ReShade preset `.ini` | Saves it, deploys it to a game and offers to install its shaders |
| A link from a browser or Discord | Downloads the addon or archive it points to, then handles the file. RHI shows that it's downloading, and says why if it fails (for example an expired Discord link) |

When RHI runs as administrator, Windows blocks drops from apps such as Discord; the **Drop Helper** setting works around this.

## Addon watch folder

RHI watches a folder (your **Downloads** folder by default; change it in Settings → ReShade, RenoDX & Luma → Shaders and addons) for new RenoDX addons (`renodx-*.addon64` / `.addon32`) and archives with "renodx" or "luma" in the name, and offers to install them. Addon files and Luma archives are removed after a successful install; other archives are left where they are.

Double-clicking a `renodx-*.addon64` or `.addon32` file in Explorer opens it in RHI and starts the install.

## Vulkan games

Vulkan games use ReShade's Vulkan layer, installed once in `C:\ProgramData\ReShade\` (this needs administrator permission; RHI asks). After that, each Vulkan game gets its own `reshade.ini` and shaders, and its status shows **(Vulkan)**.

- All Vulkan games share the one layer, so changing the ReShade channel on one Vulkan game applies to all of them, after you confirm.
- Vulkan games show when a ReShade update is available, and Update All updates them.
- For games that support both DirectX and Vulkan, set **Graphics API** in [Game settings ⚙](#game-settings-) to the one you play with.

## Ryubing (Nintendo Switch emulator)

Drag `Ryujinx.exe` onto the window to add Ryubing. It's treated as a Vulkan game. Installing RenoDX on it installs the RenoDX addons for every supported Switch game at once (shown as "Ryubing (9 games)").

## Links: Nexus, PCGamingWiki, UW Fix, Ultra+

Buttons in the game header, shown when a page exists:

- **Nexus Mods**: the game's Nexus Mods page.
- **PCGamingWiki**: the game's page. RHI's PCGamingWiki data also fills in engine, API and config folder information when it can't detect them.
- **Ultrawide fix**: a fix from Lyall, RoseTheFlower or p1xel8ted.
- **Ultra+**: the game's page on The Ultra Place.

Search `UW Fix` or `Ultra+` to list games that have one.

## ZeroHook, Starlit Observatory and Ultra+ Mod Manager

Three separate tools that work on your whole PC rather than one game. All three are on the top bar.

**[ZeroHook](https://github.com/GS-ZeroHook/ZeroHook)** by GS blocks overlay hooks (Steam, Discord, NVIDIA and AMD capture, RTSS and others) and background bloat across the system, and shows which DLLs are loaded in a running game.

- Click **ZeroHook** on the top bar. The first time, RHI introduces what it does, then downloads the official `ZeroHook.exe` from GitHub (checked by size and SHA-256) and opens it.
- ZeroHook updates itself. To have RHI update it too, turn on **Automatic updates** in Settings → Tools & Maintenance → **ZeroHook**, which also has **Show in top bar**, **Open**, **Update now**, **GitHub page** and **Remove**.
- Its changes apply to every game and are undone with ZeroHook's own **Restore** buttons. Blocking NVIDIA's capture DLL also turns off NVIDIA's overlay and most likely RTX HDR.

**[Starlit Observatory](https://github.com/Kronir10/Starlit-Observatory)** by Kronir (Kronir10) monitors per-app VRAM usage, drive writes (**Write Trails**), SSD/drive health, and offers an optional **Stargazer** desktop widget.

- Click **Starlit Observatory** on the top bar to download (if needed) and open it. Manage automatic updates, visibility in the top bar, or removal under Settings → Tools & Maintenance → **Starlit Observatory** (or via `RHI.Cli starlit-observatory`). Write Trails and SATA drive health ask for administrator permission when enabled.

**Ultra+ Mod Manager** is the Ultra+ team's own mod manager. Click it on the top bar to open it; if it isn't installed, RHI offers to download the latest version and starts its installer.

## RHI.Cli (scripts and AI assistants)

`RHI.Cli.exe`, next to `RHI.exe`, lets scripts, terminal users and AI assistants control RHI.

1. Turn on Settings → General → **RHI.Cli (scripts and agents)**.
2. Open a terminal in RHI's folder and run, for example, `.\RHI.Cli list` or `.\RHI.Cli status "Cyberpunk 2077"`. In Admin Mode, use an elevated terminal.
3. Add `--start` to start RHI minimised if it isn't running.

It can list, inspect or add games; install, update or remove components and Extras (in one game or in bulk across your library); launch games; swap DLSS versions and presets; change NVIDIA driver settings; manage shader packs and per-game shaders and addons; tune games; create and switch display modes; launch a game in safe mode; uninstall games; read a game's play activity, news and recent changes; make diagnostic reports; and change settings. Only your Windows account (and elevated terminals in Admin Mode) can use it.

**MCP server**: run `.\RHI.Cli mcp --start` to connect RHI as a native MCP server in Claude Desktop, Cursor, VS Code or Antigravity, so an AI assistant can set up your games for you.

Every command and MCP tool is listed in [docs/rhi-cli-commands.md](rhi-cli-commands.md).

---

# Part 13: Reference

## Remote data

RHI downloads a few files from its GitHub repository so fixes reach everyone without an app update:

- **Manifest**: game name fixes, install path and engine/API overrides, notes and install warnings, launch fixes, Engine.ini settings, extra shader and addon packs, OptiScaler forks, NVIDIA profile fixes, the anti-cheat list and feature switches. If it can't be downloaded, RHI uses the last copy.
- **DLSS manifest**: the DLSS and Streamline versions offered in the dropdowns.
- **OptiScaler presets**: the ready-made presets in the OptiScaler ⚙.
- **PCGamingWiki data**: engine, API and config information for more than 55,000 games.
- **Message of the day**: shown once per new message, and again from the **MOTD** button or Help → Message of the day.
- **Time to beat**: how long games take, for Spotlight's Time to beat card. Only downloaded while the card is on.
- **Languages**: new translations and fixes to existing ones.

## Data storage and logs

Everything RHI stores is in `%LOCALAPPDATA%\RHI\`, or in the `Data` folder next to `RHI.exe` if you [keep it there](#data-location). Wherever this guide says `%LOCALAPPDATA%\RHI\`, read the `Data` folder in that case.

| Path | Contents |
|---|---|
| `settings.json` | All settings and per-game choices, including collections, display modes and themes |
| `game_library.json` | Detected, manual, hidden and favourite games |
| `installed.json`, `aux_installed.json`, `luma_installed.json`, `reframework_installed.json`, `dxvk_installed.json` | What RHI installed where |
| `game_journal.json` | Your game notes and RHI's playtime count |
| `play_sessions.json` | Your play sessions, for the Play activity card |
| `game_changes.json` | What changed in each game, for the Recent changes card |
| `update_log.json` | The Updates history |
| `shader_profiles.json`, `os_presets.json`, `rtx_encore_presets.json` | Your shader profiles, OptiScaler preset slots and RTX Encore presets |
| `nvidia_profiles_backup.json` | NVIDIA profile backup |
| `github_api.txt`, `steamgriddb_api.txt` | Your GitHub token and SteamGridDB key |
| `artwork\` | Spotlight artwork, and your custom covers and banners (`artwork\custom\`) |
| `inis\` | ini templates (reshade.ini, relimiter.ini, OptiScaler templates and so on), `reshade-presets\` and `reshade-inis\` |
| `Custom\` | Your own ReShade DLLs, DLSS/Streamline DLLs and addons |
| `reshade\Custom\` | Your own shaders and textures |
| `optiscaler-custom\`, `optiscaler\saved-inis\` | Your custom OptiScaler builds and saved inis |
| `Backups\`, `StreamlineBackups\` | Settings replaced by a restore, and original Streamline files |
| `Languages\` | Downloaded languages, and your own language file while you test it |
| `logs\` | Session logs and crash reports (the last 10 of each) |
| `downloads\` and staging folders | Cached downloads (safe to delete with Purge staging files) |

Settings and install records keep a `.bak` copy and are recovered automatically if a file is damaged.

If RHI's window ever stops responding, RHI restarts itself and reopens the game you had selected. If it fails to start, it shows an error dialog instead of staying stuck in the background.

## Data location

RHI keeps its settings, logs, caches and downloaded mods in one of two places:

- **AppData** (`%LOCALAPPDATA%\RHI`), the default.
- **Installation folder**: a `Data` folder next to `RHI.exe`, for a self-contained setup. This works with Admin Mode in Program Files too.

New installs choose on the first-run screen. To move an existing install, open Settings → Tools & Maintenance → **Data location** and move it either way. RHI copies everything, restarts, and offers to delete the old folder.

## Troubleshooting

| Problem | Fix |
|---|---|
| Downloads or update checks failing | Add a [GitHub token](#add-a-github-token-recommended). |
| Game not detected | Add its folder under Settings → Tools & Maintenance → **Game library**, click the green **+** next to the search box, or drag the game's exe onto the window. |
| Antivirus deleted a download | RHI tells you when this happens. Add an exclusion for RHI's data folder (`%LOCALAPPDATA%\RHI\`, or `Data` next to `RHI.exe`) in your antivirus, then install again. |
| Admin Mode opens without admin rights on battery power | Turn Admin Mode off and on again in Settings → General (fixed in 2.9.6.6 for new setups). |
| A VAC warning appears when installing | The game is protected by Valve Anti-Cheat. Only continue if you play offline. See [Anti-cheat and VAC warnings](#anti-cheat-and-vac-warnings). |
| "Game folder not found" when installing | The game was moved or reinstalled. Click the Refresh button to find the new folder, or use **Install folder › Change** in the game's settings (⚙ next to its name). |
| Wrong RenoDX mod matched | RenoDX ⚙ → **Mod matching** → **Wiki mod name**. |
| A game crashes or looks wrong and you don't know why | Right-click it and choose **Launch in safe mode (no mods)**. If it works then, one of its mods is the cause. See [Safe mode](#safe-mode-no-mods). |
| ReShade doesn't load | Check the install folder is the one with the game's exe. Check **Graphics API** in Game settings ⚙. Try a different **ReShade DLL name** in ReShade ⚙ → Setup. |
| Game crashes with OptiScaler and ReShade | Give ReShade a different name (for example `d3d12.dll`) in ReShade ⚙ → Setup. |
| UE-Extended shows no HDR | Turn HDR on in the game's own settings, or turn on **Engine.ini HDR** in the RenoDX ⚙ for games without an HDR option. |
| Driver Settings or DLDSR greyed out | Turn on **Admin Mode** in Settings → General. |
| DLSS section missing or out of date | Select the game and click the Refresh button. If that doesn't help: Settings → Tools & Maintenance → **Full refresh**. |
| A game shows a component as installed that isn't, or the wrong engine or API | Select the game and Shift + click the Refresh button. See [Fully refresh one game](#fully-refresh-one-game). |
| "Couldn't change DLSS files" | Close the game and try again. |
| RHI overlay doesn't open | Turn it on in Settings → Overlay & Achievements. Check the game isn't in exclusive fullscreen, and that the overlay isn't off for that game in Game settings ⚙. |
| G-SYNC not working on a G-SYNC Compatible monitor | Settings → Driver Settings → the ⚙ beside **G-Sync**, allow it on the monitor, then restart Windows. |
| Need disk space | Settings → Tools & Maintenance → **Purge staging files**. |
| Reporting a problem | **Copy logs** (Settings → Tools & Maintenance) and **Copy Report** (Management), then paste into [Discord](https://discord.gg/ultraplace). |

## Third-Party Components

RHI downloads these from their official sources. All credit goes to their authors.

| Component | Author | Licence |
|---|---|---|
| [ReShade](https://reshade.me) | crosire | [BSD 3-Clause](https://github.com/crosire/reshade/blob/main/LICENSE.md) |
| [ReShade Async](https://github.com/MohannedElfatih/reshade) | MohannedElfatih | [BSD 3-Clause](https://github.com/MohannedElfatih/reshade) |
| [RenoDX](https://github.com/clshortfuse/renodx) | clshortfuse & contributors | [MIT](https://github.com/clshortfuse/renodx/blob/main/LICENSE) |
| [RenoDX UE-Extended](https://github.com/marat569/renodx) | Marat | See repository |
| [RenoDX Unity](https://github.com/NotVoosh/renodx-unity) | NotVoosh | See repository |
| [Luma Framework](https://github.com/Filoppi/Luma-Framework) | Pumbo (Filoppi) & contributors | Source-available |
| [ReLimiter](https://github.com/RankFTW/ReLimiter) | RankFTW | Source-available |
| [Display Commander](https://github.com/pmnoxx/display-commander) | pmnoxx | [GPL-3](https://github.com/pmnoxx/display-commander/blob/main/LICENSE) |
| [RE Framework](https://github.com/praydog/REFramework-nightly) | praydog | [MIT](https://github.com/praydog/REFramework/blob/master/LICENSE) |
| [OptiScaler](https://github.com/optiscaler/OptiScaler) and [OptiPatcher](https://github.com/optiscaler/OptiPatcher) | OptiScaler contributors | See repository |
| [OptiScaler DLSS NR fork](https://github.com/wilsjo2/OptiScaler-DLSSNR-PreSR-Multipass) | wilsjo2 | See repository |
| [OptiScaler F5 DLSSNR fork](https://github.com/janblade/OptiScaler-F5-DLSSNR-Multipass) | janblade | See repository |
| [OptiScaler Feeder NR fork](https://github.com/jlrouzies-fr/OptiScaler-DLSSNR-PreSR-Multipass) | jlrouzies-fr | See repository |
| [OptiScaler Venom](https://github.com/LorenzoKy/Optiscaler-Venom) | LorenzoKy | See repository |
| [OptiScaler NR PreSR MFG](https://github.com/ShyVortex/OptiScaler-NR-PreSR-MFG) | ShyVortex | See repository |
| [OpenNR OptiScaler](https://github.com/MatheusFerreiraS/OpenNR-OptiScaler) | MatheusFerreiraS | See repository |
| [ANR FG](https://github.com/apex-compute/ANR) | Apex Compute | Closed source |
| [DXVK](https://github.com/doitsujin/dxvk) | doitsujin & contributors | [Zlib](https://github.com/doitsujin/dxvk/blob/master/LICENSE) |
| [DXVK HDR-mod](https://github.com/EndlesslyFlowering/dxvk) | EndlesslyFlowering (Lilium) | [Zlib](https://github.com/EndlesslyFlowering/dxvk/blob/HDR-mod/LICENSE) |
| [dgVoodoo2](https://github.com/dege-diosg/dgVoodoo2) | Dege | Freeware |
| [Ultimate ASI Loader](https://github.com/ThirteenAG/Ultimate-ASI-Loader) | ThirteenAG | See repository |
| [GITC Uplift](https://github.com/ghostinthecamera/GITC-Uplift) | ghostinthecamera | See repository |
| [NR Nexus](https://github.com/williamstosh/DLSS5-NR-Nexus) | williamstosh | See repository |
| [DLSS5 Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder) | jlrouzies-fr | See repository |
| [DLSS5 DX11 Bridge](https://github.com/NIGos/dlss5-bridge) | NIGos | See repository |
| [DLSS 5 Neural Sliders](https://github.com/speedlemur/dlss5-neural-sliders) | speedlemur | See repository |
| [FoveatedDLSS5](https://github.com/maximedgoulet/FoveatedDLSS5) | maximedgoulet | See repository |
| [DLSSNR Cost Scaler](https://github.com/xenmods/DLSSNR-Cost-Scaler) | xenmods | See repository |
| [HSF](https://github.com/Capt-Hunter/HSF) | Capt-Hunter | See repository |
| [RTX Encore](https://github.com/SilyNoMeta/rtx-encore) | SilyNoMeta | Closed source |
| [Universal MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker) | dashdogy | See repository |
| [MFG Unlock](https://github.com/mavismmg/MFGAdaUnlock-RenoDx) | mavismmg | See repository |
| [DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86) | sdli1995 | Closed source |
| [BFI Presenter](https://github.com/artzox/BFI-Presenter) | artzox | See repository |
| [HDR Bridge](https://github.com/danyalziakhan/hdrbridge) | Danyal Zia Khan | MIT |
| [Unity Upscaler Bridge](https://github.com/cdozdil/UnityUpscalerBridge) | cdozdil | GPL-3.0 |
| [URTI](https://github.com/Skynizz/URTI) | Skynizz | See repository |
| [CRCGI](https://github.com/FlibbertigibbetLollygagger/CRCGI-Compensated-Radiance-Cascade-SSGI) | FlibbertigibbetLollygagger | See repository |
| [FrameWarp (XPAR)](https://github.com/xPoiler/Reshade-Asynchronous-Reprojection) | xPoiler | See repository |
| [Reflex2Warp](https://github.com/JeanueOW/reflex2warp) | JeanueOW | MIT |
| [Anti-Deadzone Manager](https://github.com/RicardoMercy/Anti-Deadzone-Manager) | RicardoMercy | MIT |
| [Gyro4All](https://github.com/gfgerard/Gyro4All) | gfgerard | See repository |
| [ZeroHook](https://github.com/GS-ZeroHook/ZeroHook) | GS | See repository |
| [Starlit Observatory](https://github.com/Kronir10/Starlit-Observatory) | Kronir (Kronir10) | See repository |
| Ultra+ Mod Manager | The Ultra+ team | See its site |
| [iMMERSE](https://github.com/martymcmodding/iMMERSE) (Launchpad) | Marty McFly | See repository |
| [7-Zip](https://www.7-zip.org/) | Igor Pavlov | [LGPL-2.1 / BSD-3-Clause](https://www.7-zip.org/license.txt) |

NVIDIA DLSS and Streamline files are NVIDIA's. Shader packs are the work of their authors; each pack links to its source in the shader picker. RHI's database of RenoDX mods was made by Scrungus. Game data comes from [PCGamingWiki](https://www.pcgamingwiki.com) and the [HDR Gaming Database](https://github.com/KoKlusz/HDR-Gaming-Database), time to beat from [IGDB](https://www.igdb.com), and extra artwork from [SteamGridDB](https://www.steamgriddb.com).
