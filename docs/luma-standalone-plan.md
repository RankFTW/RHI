# Luma standalone builds: plan

Status: being built (started 30 Nov 2026). Facts gathered from Izueh/Luma-Framework `latest-128` (28 Nov 2026), its source (`Source/Core`, `Luma2/`) and the user's working Final Fantasy XV folder.

## What changes in Luma

| | Today (Filoppi, e.g. `latest-840`) | Standalone (Izueh fork, to be merged into Filoppi) |
|---|---|---|
| `dxgi.dll` in the zip | ReShade 6.8.0 (ProductName `ReShade`) | Luma itself (no version resource) |
| `Luma-<Game>.addon` | yes (Luma is a ReShade add-on) | none |
| `Luma\` folder | Global, Includes, game folder, d3dcompiler | same |
| Settings | reshade.ini `[Luma]` (`EnableHDR`, `DisplayMode`) | `Luma.toml` beside Luma's dll: `[Luma] DisplayMode` (0 SDR, 1 HDR), `[Luma] OverlayKey` (Win32 VK code, default Insert) |
| Menu | ReShade's overlay | Luma's own (OverlayKey; F9 toggles Luma) |

- Luma loads `ReShade64.dll` / `ReShade32.dll` from beside itself (`[ReShade] Load = true` default) and registers as a ReShade add-on (`[ReShade] Bridge`). ReShade then loads add-ons (RenoDX, ReLimiter) as usual. ReShade is optional.
- Luma 2's design moves `Luma.toml` into `Luma\`; current builds keep it beside the dll. RHI writes to `Luma\Luma.toml` when that exists, else the root one.
- Luma 2 also supports DX12. Out of scope for now (user decision): no change to which games get Luma.

## Decisions (user, 30 Nov 2026)

1. RHI installs ReShade with standalone Luma by default, as `ReShade64.dll` / `ReShade32.dll`. Settings › ReShade, RenoDX & Luma › Luma has "Install ReShade with Luma" (On / Off).
2. Testing before the merge: with `unlock.txt`, `%LocalAppData%\RHI\luma_repo.txt` (one line, e.g. `Izueh/Luma-Framework`) points RHI's Luma downloads and update checks at that repo.
3. A Luma section in Settings for Luma settings: Install ReShade with Luma, Luma menu key (+ write to all Luma games).
4. DX12 Luma games: later.

## How it works

**Automatic, by archive contents** (`Services/LumaPackage.cs`, pure, tested): a root `*.addon*` or a root `dxgi.dll` that is ReShade = today's format; a root `dxgi.dll` that isn't ReShade = standalone. No date, flag or setting decides it, so the day Filoppi's releases switch RHI follows without an update. Same for GitHub, Nexus and dropped archives.

**Install (standalone)**, after the download and before extraction (`beforeExtract` callback from `LumaService` to `MainViewModel.PrepareStandaloneLumaAsync`):
- `dxgi.dll` held by another RHI component (OptiScaler, Display Commander, DXVK, a custom DLL...) = refused with a message.
- A foreign `dxgi.dll` (not ReShade, not Luma) = the usual Continue / Cancel prompt, then kept as `dxgi.dll.original`.
- RHI's ReShade is moved to (or installed as) `ReShade64.dll` / `ReShade32.dll` first: `AuxInstallService.LumaHostsReShadeResolver` makes `ResolveReShadeDestName` pick that name for the folder while the install runs and while a standalone Luma record exists, so every later ReShade install / update / Update All keeps it there.
- Then the archive is extracted with its root `dxgi.dll` (`SentinelBackup`, or `SentinelBackupReplacingOwn` over RHI's own earlier Luma), record `Standalone = true`.
- Post-install writes `Luma.toml` (`DisplayMode = 1`, `OverlayKey` when set) instead of reshade.ini `[Luma]`, and doesn't install ReShade again.

**Switching formats on update**: going to standalone removes the old `Luma-*.addon*` files the previous record lists; going back removes the standalone `dxgi.dll` (restoring its `.original`), and ReShade moves back to its normal name with the post-install ReShade install.

**Uninstall (standalone)**: Luma's `dxgi.dll` deleted (only while it isn't ReShade) and its `.original` restored; then, if RHI's ReShade is installed, it's reinstalled so it moves back to its normal name (nothing loads `ReShade64.dll` without Luma). `Luma.toml` / `Luma.log` are left (user settings), like HSF's logs.

**Other components leave Luma's `dxgi.dll` alone**: `FixedRhiDllOwners` lists it (Extras pickers, ASI Loader, Custom DLLs), OptiScaler and DXVK installs refuse that name, `ApplyManifestDllRenames` / `ReconcileDefaultNaming` don't move ReShade in these games, and the ReShade install never deletes an old-name file that isn't ReShade.

**ReShade no longer required first**: the Luma install button isn't greyed without ReShade (today's format installs ReShade itself after Luma, as before).

**Settings visibility**: the Luma card shows with `unlock.txt`, manifest `featureFlags.lumaStandalone`, or once any game has standalone Luma.

## Not done

- Detecting a standalone Luma installed by hand (RHI only knows its own installs).
- DX12 Luma games; Luma 2's `Luma\Luma.toml` path beyond "use it if it's there".
- Luma's `[ReShade] Bridge` / `Load` switches in the UI.
