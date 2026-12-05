# How RHI finds games

This describes how RHI (ReShade HDR Installer) builds its game list: where it looks for each store, how it merges and filters the results, what it blocks, and how it gets from a store's install folder to the folder that holds the game's exe. It reflects RHI 2.9.6.4 (December 2026).

RHI is open source (GPL-3.0): <https://github.com/RankFTW/RHI>. File references below are paths in that repo, so you can read the exact code.

## 1. The pipeline at a glance

1. **Scan every store in parallel** (Steam, GOG, Epic, EA App, Xbox / Game Pass, Ubisoft Connect, Battle.net, Rockstar). A store that throws returns an empty list and the others carry on. Each result is a name, a root install folder and a store label.
2. **De-duplicate**: same normalised name + same store → keep one; same install folder → keep the shortest name (collapses DLC that shares the base game's folder).
3. **Fix the store label**: anything inside a `steamapps\common` folder is labelled Steam, whichever store reported it.
4. **Drop non-games**: a short hard-coded list, the Windows folder, and the remote blocklist (exact names and name prefixes).
5. **Merge with the previous scan**: games that were found last time but not this time (for example on an unplugged drive) are kept.
6. **Resolve the exe folder** for each game: engine detection walks the root folder to find where the game's exe is, then per-game overrides from the remote manifest win.

Code: `RenoDXCommander/Services/GameInitializationService.cs` (`DetectAllGamesDedupedAsync`), `RenoDXCommander/Services/GameDetectionService*.cs` (the stores, engine detection, name matching), `RenoDXCommander/ViewModels/MainViewModel.BuildCards.cs` (exe folder and overrides).

## 2. Where each store keeps its installs

Every method below checks that the folder exists before adding a game. Registry reads try HKCU then HKLM unless stated otherwise.

### Steam (`GameDetectionService.Steam.cs`)

- Steam folder: `HKCU\SOFTWARE\Valve\Steam` value `SteamPath` (falls back to `SOFTWARE\WOW6432Node\Valve\Steam`). Convert `/` to `\`.
- Libraries: the Steam folder itself plus every `"path"` in `<Steam>\steamapps\libraryfolders.vdf`.
- Games: each `<library>\steamapps\appmanifest_<appid>.acf`. Read `"name"` and `"installdir"`. The root folder is `<library>\steamapps\common\<installdir>`. The App ID comes from the file name.
- **Placeholder names**: Steam sometimes writes `"name" "appid_<id>"` (or no name) when it installs a game before it has the app's details, and keeps it until the game updates. RHI reads the real name from `<Steam>\appcache\appinfo.vdf` (binary format; versions 39, 40 and 41, see `Services/SteamAppInfoReader.cs`). If that fails, it keeps the placeholder, or uses the install folder's name when there's no name at all.

### GOG (`GameDetectionService.Platform.cs`)

- `HKLM\SOFTWARE\GOG.com\Games\<id>` (or `WOW6432Node`). Name = `GAMENAME` (or `GameName`), folder = `PATH` (or `path`).

### Epic Games (`GameDetectionService.Epic.cs`)

Epic now has two launchers and RHI reads both, de-duplicated by folder.

- **Classic launcher**: one JSON file per install, `C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests\*.item`. Use `DisplayName` and `InstallLocation` (also `CatalogNamespace`, `CatalogItemId`, `AppName` for launching).
- **New launcher ("eglv2", from October 2026)**: moving to it **deletes the classic `.item` files**, so a tool that only reads those loses every Epic game.
  - Data folder: `HKCU\Software\Epic Games\EpicGamesLauncher` value `AppDataPath`, default `%LOCALAPPDATA%\com.epicgames.eglv2`.
  - Installs: `installations.jsonl` in that folder. It's an append log: a header line, then one JSON object per change. The last entry for each `installationId` wins, and only entries with `"complete": true` count. Fields: `dir`, `namespace`, `itemId`, `artifactId`. Open it with shared read/write access because the launcher may be writing it, and skip lines that don't parse (a half-written last line).
  - **The log has no game names.** Name lookup order:
    1. Per-user uninstall key `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\EpicGames-<artifactId>`: `DisplayName` (also `InstallLocation`; `UninstallString` contains `apps/<namespace>:<itemId>:<artifactId>`, where `:` may be `%3A`).
    2. Games migrated from the classic launcher: `<dataDir>\import-scan\v1-items\<installationId>.item`, `DisplayName`.
    3. The launcher's catalog cache `<dataDir>\cache\prod\catalog-cache.json`: `items.<itemId>.item.title`. If the item has `mainGameItem.id` it's an add-on (DLC) sharing the game's folder: use the **main game's** title, never the DLC's.
    4. Still no name: skip the install.
  - Uninstall keys whose `artifactId` the log doesn't mention are added too (a safety net in case the log format changes).

### EA App / Origin (`GameDetectionService.Platform.cs`)

EA has no single reliable source, so RHI tries six, de-duplicated by folder:

1. `C:\ProgramData\EA\content\<id>\__Installer\installerdata.xml`: `<gameName>` and `<defaultInstallPath>`.
2. `HKLM\SOFTWARE\Wow6432Node\Origin Games\<contentId>`: `InstallDir`, `DisplayName` (folder name if empty).
3. Publisher keys under `HKLM\SOFTWARE\` and `WOW6432Node`: `EA Games`, `Electronic Arts`, `Criterion Games`, `Respawn`, `BioWare`, `DICE`, `PopCap`, `Ghost Games`. Each subkey is a game (the subkey name is the name); the folder is `Install Dir`, `InstallDir` or `Install Directory`.
4. Subfolders of `Program Files\EA Games` and `Program Files (x86)\EA Games` that contain an exe directly.
5. Drive paths found in the `.ini` / `.json` files under `%LOCALAPPDATA%\Electronic Arts\EA Desktop`. Each subfolder of such a path that has `__Installer\installerdata.xml` is a game.
6. Drive paths found in files under `C:\ProgramData\EA Desktop\<sub>\`. A path with `__Installer\installerdata.xml` is a game; one without it counts only if it has an exe directly inside.

EA-published games bought on Steam often appear here too, which is why step 3 of the pipeline relabels anything in `steamapps\common` as Steam.

### Xbox / Game Pass (`GameDetectionService.Xbox.cs`, `Services/XboxPaths.cs`)

- Enumerate packages with `Windows.Management.Deployment.PackageManager.FindPackagesForUser("")`.
- Skip frameworks, resource packages and bundles, and anything whose `SignatureKind` isn't `Store`.
- **Games vs apps**: keep a package only if Xbox Gaming Services has registered it, or its folder contains `MicrosoftGame.config` (GDK games). Gaming Services keeps its list in `HKLM\SOFTWARE\Microsoft\GamingServices\PackageRepository\Root\<GUID>\<entry>`, read with the 64-bit registry view. Each entry has string values `Package` (package full name) and `Root` (install folder, `\\?\`-prefixed). Only games are registered there. An earlier heuristic (publisher blocklist + "has an exe over 10 MB") let apps like WhatsApp and Spotify through; the registration check replaced it. The trade-off: very old UWP games with neither are missed.
- **Real folder, not the WindowsApps path**: `package.InstalledLocation` is `C:\Program Files\WindowsApps\<package full name>`. For games installed to an Xbox games folder (the Xbox app default since 2021) that is a **junction** to the real folder, for example `D:\XboxGames\<Game>\Content`, which is readable, writable, and keeps its path across game updates. RHI resolves it with `CreateFileW` (access 0, `FILE_FLAG_BACKUP_SEMANTICS`) + `GetFinalPathNameByHandleW` (no admin needed) and uses the result when it's outside WindowsApps. Only old-style Store installs really live inside WindowsApps, which is access-denied and whose folder name changes with every update. Running game processes also report the real path, so process matching only works against the real folder.
- Game root: `<folder>\Content` when that exists (GDK layout), otherwise the folder itself. Don't take "the first subfolder": in GDK games that is usually `Engine`.
- Name: `package.DisplayName` (falls back to `Id.Name`). Launch id: the AUMID from `package.GetAppListEntries()`. Game Pass games must be started through `shell:AppsFolder\<AUMID>`, not their exe.
- If the package API throws, RHI falls back to folders: the Gaming Services list above, the paths in each fixed drive's `.GamingRoot` file (`RGBX` header, int32 count, UTF-16LE null-terminated relative paths), `XboxGames` / `Xbox Games` on each fixed drive, and `Program Files\ModifiableWindowsApps`. Name and AUMID then come from `MicrosoftGame.config` (`ShellVisuals DefaultDisplayName`; `Identity Name` + publisher id + `!` + `Executable Id`).

### Ubisoft Connect (`GameDetectionService.Platform.cs`)

1. `HKLM\SOFTWARE\Ubisoft\Launcher\Installs\<id>` (or `WOW6432Node`): `InstallDir`.
2. `%LOCALAPPDATA%\Ubisoft Game Launcher\settings.yml`: `game_installation_path`; each subfolder with an exe within two levels is a game.
3. Subfolders of `Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games` (and `Program Files`) with an exe within two levels.

**Ubisoft keys are numeric with no display name, so the name is the install folder's name.** That is often not the real title (Watch Dogs 2 is `Watch_Dogs2`), so any per-game list has to use the folder spelling.

### Battle.net (`GameDetectionService.Platform.cs`)

1. Uninstall keys (`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall` and `WOW6432Node`) whose `Publisher` is exactly one of `Blizzard Entertainment`, `Blizzard Entertainment, Inc.`, `Activision`, `Activision Blizzard`. Name = `DisplayName`, folder = `InstallLocation`. Skipped: entries containing "Battle.net" without "game" (the launcher).
2. `%APPDATA%\Battle.net\Battle.net.config`: `Client.Install.DefaultInstallPath`; each subfolder with an exe within two levels.
3. Subfolders of `Program Files (x86)` / `Program Files` `\Battle.net` and `\Blizzard Entertainment` with an exe within two levels. Skipped: folders named `Battle.net…` (the launcher and its version folders such as `Battle.net.17438`) and `Agent`.

### Rockstar Games Launcher (`GameDetectionService.Platform.cs`)

1. Uninstall keys whose `Publisher` contains "Rockstar". Skipped: names containing both "Rockstar" and "Launcher" but not "Grand" (the launcher itself).
2. `titles.dat` in the launcher folder (`HKLM\SOFTWARE\WOW6432Node\Rockstar Games\Launcher` value `InstallFolder`): every `"InstallFolder"` value. Name = folder name.
3. Subfolders of `Program Files` / `Program Files (x86)` `\Rockstar Games` with an exe within two levels. Skipped: `Launcher`, `Social Club`.

### Games RHI doesn't find on its own

Users can add a game by hand (drag an exe onto RHI), or list their own folders for DRM-free games; RHI then offers what it finds there for the user to confirm. Neither is automatic, so they aren't covered here. The folder scan's exe picker (`Services/CustomGameExeScorer.cs`) is a good reference if you need to choose the main exe in an unknown folder.

## 3. Merging and de-duplication

From `GameInitializationService.DetectAllGamesDedupedAsync`:

1. **Name + store**: group by (normalised name, store) and keep the first. The same game on two stores stays as two entries.
2. **Folder**: group by install folder (trailing slashes trimmed, case-insensitive) and keep the entry with the **shortest name**. DLC and expansions often register their own entries pointing at the base game's folder (X4 and DOOM DLC, for example); this keeps the base game.
3. **Store label**: an entry from a non-Steam store whose folder contains `steamapps\common` becomes Steam.

**Name normalisation** (used for de-duplication and for matching names against lists): lower case, accents removed (`ö` → `o`), then everything except `a-z` and `0-9` dropped. "God of War Ragnarök" and "God of War Ragnarok" both become `godofwarragnarok`; "STAR WARS™ Jedi: Fallen Order" becomes `starwarsjedifallenorder`.

## 4. What RHI blocks

### Hard-coded (always)

- **Names**: `Steamworks Common Redistributables`, `QuickPasta`, `Apple Music`, `DSX`, `PlayStation®VR2 App`, `SteamVR`, `Telegram Desktop`, `Windows`.
- **Folders**: anything whose install folder is the Windows folder (`%SystemRoot%`) or inside it.
- **Launcher folders**: the store-specific skips listed in section 2 (Battle.net launcher and version folders, `Agent`, Rockstar `Launcher` / `Social Club`, entries that are the launcher itself).

### Remote blocklist (updated without an RHI release)

RHI reads `manifest.json` from the repo's `main` branch at every start: <https://raw.githubusercontent.com/RankFTW/RHI/main/manifest.json>.

- `blacklist`: exact detected names, case-insensitive (about 70 entries today). They fall into four groups:
  - Apps that stores report as games: 1Password, 3DMark, Blender, iTunes, Wallpaper Engine, Soundpad, OCCT, Borderless Gaming, Minecraft Launcher, Unreal Engine, Quixel Bridge.
  - DLC, skin and pack entries that have their own store entry: DOOM: The Dark Ages Campaign DLC, Forza Horizon 5: Hot Wheels, MWII: Campaign Pack.
  - Tools and servers: Skyrim Creation Kit, Call of Duty: Modern Warfare 3 - Dedicated Server.
  - Games kept out of the list entirely: Sea of Thieves.
- `blacklistPrefixes`: names starting with these are dropped (case-insensitive). Today: `Battle.net.` (the launcher creates `Battle.net.<build>` entries that change with every launcher update), and Wargaming's titles (`World of Tanks`, `World of Warships`, `World of Warplanes`, plus the `World_of_…` folder spellings from Wargaming Game Center), because Wargaming bans ReShade.

Both lists match the **detected** name, so entries must be spelled as the store reports them (folder names for Ubisoft, `Watch_Dogs2` style).

### Per user (not needed for your tool)

Users can Hide a game (kept under a Hidden filter) or Remove it from RHI. Both are stored by `Name|Store` and only affect that user's list.

## 5. From the store folder to the exe folder

The store gives a root folder; injectors need the folder with the game's exe (where a proxy DLL such as `dxgi.dll` goes). RHI's search, in order (`GameDetectionService.DetectEngineAndPathCore`):

1. **Unreal Engine 4 / 5**: walk the tree for a `Binaries\Win64`, `Binaries\WinGDK` or `Binaries\Win32` folder that contains an exe, **never inside a folder named `Engine`** (that one holds the engine's tools, not the game). If several qualify, prefer one with a `*Shipping*.exe`. Search depth is limited to about 5 levels, and the walk doesn't go deeper into `Binaries`.
2. **Unreal Engine 3 and older** (`EngineType.UnrealLegacy`): a `TAGame` folder (Rocket League), or `Engine\Config\BaseEngine.ini` with a `Binaries` folder but no Shipping exe, or `.u` / `.upk` files within 3 levels. The exe folder is the first folder with an exe (breadth-first).
3. **Unity**: the folder holding `UnityPlayer.dll` (within 2 levels). Without it (IL2CPP builds), a `Mono`, `MonoBleedingEdge` or `il2cpp` folder at the root, a `GameAssembly.dll` within 2 levels, or the same markers or `Resources\unity_builtin_extra` inside a `<Name>_Data` folder; the exe folder is then the first folder with an exe.
4. **RE Engine** (Capcom): `re_chunk_000.pak` within 2 levels; first folder with an exe.
5. **Anything else**: the first folder with an exe, breadth-first, up to 4 levels deep.

All of these skip bonus-content folders, which often hold their own exes and engine DLLs: `artbook`, `art book`, `artbooks`, `digitalartbook`, `soundtrack`, `ost`, `music`, `manual`, `manuals`, `docs`, `documentation`, `bonus`, `bonuscontent`, `bonus content`, `extras`, `wallpapers`, `wallpaper`.

### Manifest overrides that change the folder

These come from the same `manifest.json` and are keyed by the detected game name:

- `installPathOverrides` (about 70 entries): the exe folder relative to the store's root folder, for games the heuristics get wrong. Examples: `Cyberpunk 2077` → `bin\x64`, `Baldur's Gate 3` → `bin`, `ELDEN RING` → `Game`, `Warhammer 40,000: Space Marine 2` → `client_pc\root\bin\pc`, `Mount & Blade II: Bannerlord` → `bin\Win64_Shipping_Client`.
  - `|` separates alternatives; the first that exists wins. `Halo: Campaign Evolved` → `Meteorite\Binaries\Win64|Meteorite\Binaries\WinGDK` covers its Steam and Xbox layouts.
  - A path starting with `..` is used even if it can't be checked.
  - The same game often appears under two spellings (`Borderlands 4` and `Borderlands® 4`), because stores differ.
- `installPathMigrations`: same format, and wins over `installPathOverrides`. Today: `Phantom Blade Zero` → `platform\steam`.
- `splitGames`: one install that holds several games, each in its own subfolder. Examples: `Mass Effect Legendary Edition` → ME1, ME2 and ME3 under `Game\MEn\Binaries\Win64`; `Diablo` → `Diablo` plus `Diablo (DX)` in `dx`.

**Treat these paths as untrusted input.** RHI refuses a `splitGames` sub-path that resolves outside the game's folder (`FileHelper.SafeCombine`). `installPathOverrides` may go up on purpose (`Hades II` uses `Ship|..\..`), so accept `..` only if you mean to support it.

### Other details worth copying

- **Source engine (Valve)**: 32-bit Source games put the renderer in `bin\`, and Garry's Mod 64-bit uses `bin\win64\`; RHI moves those games' install folder there (`Services/SourceEngineSetup.cs`).
- **Bitness**: RHI reads the PE header of the main exe in the folder. Older versions read a 32-bit GOG uninstaller (`unins000.exe`) by mistake, so skip uninstallers and crash reporters when picking "the" exe. RHI's fallback is the largest exe in the folder that doesn't start with `Crash` or `Unins` and isn't `UnityCrashHandler`.
- **Unreal version**: from `Engine\Binaries\Win64\CrashReportClient.exe` (or `CrashReportClient-Win64-Shipping.exe`) file version, then `Engine\Build\Build.version`, then the Shipping exe's file version. Only major versions 4 to 6 are accepted.

## 6. Pitfalls we hit

- **Epic's new launcher deletes the classic manifests.** Read `installations.jsonl` too, or Epic games vanish.
- **Some Epic installs have no uninstall key and no migrated item** (seen with Cyberpunk 2077 and Alan Wake 2); only the catalog cache names them, and DLC in it must be named after the main game.
- **Steam placeholder names** (`appid_244160`) can't be fixed from PCGamingWiki, because one App ID can map to several pages. Use `appinfo.vdf`.
- **Store labels lie**: EA and Ubisoft registry entries exist for games bought on Steam. Decide the store by the folder.
- **WindowsApps paths change with every update** and are access-denied. Resolve the junction to the real folder, and don't store WindowsApps paths. If you have older saved ones, look them up again rather than trusting them.
- **Don't take the first subfolder of an Xbox `Content` folder**; it's usually `Engine`.
- **Ubisoft names are folder names**, so a lookup by title fails. Match the folder spelling, or normalise both sides.
- **DLC entries point at the base game's folder.** De-duplicate by folder and keep the shortest name.
- **Bonus folders contain exes and engine DLLs** (artbook viewers built in Unity, for example) and send a naive exe search into the wrong folder.
- **The engine folder in Unreal games has its own `Binaries\Win64`**, with tools such as `CrashReportClient.exe`. Exclude it.

## 7. Reusing RHI's data

`manifest.json` is public and served from GitHub with no token needed. The fields that matter for detection are `blacklist`, `blacklistPrefixes`, `installPathOverrides`, `installPathMigrations` and `splitGames`. It also has `wikiNameOverrides` (detected name → canonical title) if you match names against your own list. Field reference: `docs/manifest-field-reference.md` in the repo.

Keys are detected names exactly as the stores report them. RHI's manifest checker rejects duplicate keys and some case-only duplicates, but the folder overrides are looked up by exact name, which is why some games appear under two spellings.
