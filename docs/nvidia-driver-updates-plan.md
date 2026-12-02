# NVIDIA driver updates — plan (2 Dec 2026)

User decisions (2 Dec 2026): tell people when a new NVIDIA driver is out, download it on request, install it
the "driver only" way (NVCleanstall-style component choice), back up driver profiles first, offer to restore
them once the new driver is running. NVIDIA GPUs only.

## Where the data comes from

NVIDIA's GeForce Experience driver lookup (no key, not GitHub, so no rate limit concerns). Tested 2 Dec 2026:

```
GET https://gfwsl.geforce.com/nvidia_web_services/controller.gfeclientcontent.NG.php/
    com.nvidia.services.GFEClientContent_NG.getDispDrvrByDevid/<url-encoded JSON>
JSON: {"dIDa":["2B85_10DE_416F_1458"],"osC":"10.0","osB":"26200","is6":"1","lg":"1033","iLp":"0",
       "prvMd":"0","gcV":"3.28.0.417","gIsB":"0","dch":"1","upCRD":"0","isCRD":"0"}
```

- `dIDa` = `DEV_VEN_SUBSYS-low_SUBSYS-high` from the NVIDIA adapter's PNP id
  (`PCI\VEN_10DE&DEV_2B85&SUBSYS_416F1458` → `2B85_10DE_416F_1458`).
- `iLp` 1 = laptop. `upCRD` / `isCRD` 1 = Studio driver, 0 = Game Ready.
- Answer (JSON): `IDS[0].downloadInfo` has `Version` ("621.47"), `ReleaseDateTime`, `DownloadURL`
  (international-gfe…-g.exe), `DownloadURLFileSize`, `DetailsURL`, `ReleaseNotes` (URL-encoded HTML), `IsBeta`, `IsWHQL`.
- Fallback: nvidia.com `AjaxDriverService.php?func=DriverManualLookup&psid=&pfid=` needs a GPU table: not used.
- Undocumented, stable for years. Any failure = one log line, nothing shown.

## Check

- `NvidiaDriverUpdateService` (Services, interface + DI). Only when NVAPI loaded (`DlssPresetService.DriverVersionString`
  not empty) and an NVIDIA adapter (VEN_10DE) exists.
- Startup (after the first scan) and in the periodic check; result cached in `%LocalAppData%\RHI\driver_update.json`
  for 6 hours.
- Driver type: setting `DriverUpdateBranch` ("GameReady" | "Studio", default GameReady).
- Newer = numeric compare of "major.minor" (621.47 > 621.14). Never offer older or equal.

## Telling the user

- Pop-up (once per version, setting `DriverUpdateSeenVersion`): "NVIDIA driver 621.47 is available (you have 621.14).
  Released 1 Dec 2026." + Release notes link. Buttons **Download and install** / **OK**. OK = seen.
- Setting `DriverUpdateNotify` (On/Off, default On) turns the pop-up off; the section / card still show it.
- Game page › Driver Settings section: "621.47 available" with Release notes and Download and install;
  collapsed summary "Driver 621.14 (update available)".
- Settings › Driver Settings: card "Driver updates": installed / latest, Check now, Download and install,
  Release notes, Driver type, Notify, Install type default.

## Download and install (one flow, from every button)

1. Ask: **Back up and install** / **Install without backup** / **Cancel**. Backup = the Settings › Profiles
   Backup code (shared method) → `nvidia_profiles_backup.json`.
2. Install type: **Driver only (recommended)** / **Full NVIDIA installer** / **Choose components...**, plus
   **Clean install** (NVIDIA's own `-clean`). Last choice remembered (`DriverInstallMode`, `DriverInstallComponents`).
3. Download to `%LocalAppData%\RHI\DriverDownloads\<version>\` (`.part` then rename), progress dialog with Cancel,
   size checked against the answer when given.
4. Check Authenticode signature (WinVerifyTrust) and signer "NVIDIA Corporation". Fail = delete, stop.
5. Full: run the exe (ShellExecute, NVIDIA's UAC prompt and screens).
   Driver only / components: extract with RHI's `7z.exe` (`x -y "<exe>" -o"<folder>"`), keep chosen component
   folders + `NVI2`, `EULA.txt`, `license.txt`, `ListDevices.txt`, `setup.cfg`, `setup.exe`. Edit `setup.cfg`
   (remove `/setup/manifest/file` nodes named `${{EulaHtmlFile}}`, `${{FunctionalConsentFile}}`,
   `${{PrivacyPolicyFile}}`) and `NVI2\presentations.cfg` (empty `ProgressPresentationUrl`,
   `ProgressPresentationSelectedPackageUrl`). Run `setup.exe` (with `-clean` when ticked), window shown.
   Missing `setup.exe` / `setup.cfg` / `Display.Driver` = fall back to the full installer (ask).
6. Save the pending install (`driver_install_pending.json`: from, to, backup made + time, started UTC),
   then RHI closes itself (driver install restarts the GPU; NVAPI right after a GPU restart blanked RHI once).
7. Downloads / extracted folders deleted after a successful update or after 7 days.

Components (read from `setup.cfg` / the folder list, never hard-coded only; labels from a small table):

| Component | Default | Note |
|---|---|---|
| Display.Driver | always, can't untick | |
| HDAudio | off (user decision 2 Dec 2026: Driver only = driver + Control Panel) | HDMI / DisplayPort sound (TVs) |
| NvCpl | on | NVIDIA Control Panel |
| PhysX | off | older games |
| NvApp (+ whatever its .nvi requires: in 621.47 that includes NvTelemetry, ShadowPlay, NvDLISR) | off | RTX Video in Settings needs it |
| NVPCF, PPC | on, laptops only, can't untick | power management |
| NvTelemetry | never shown | |

Method from TinyNvidiaUpdateChecker (GPL-3.0, github.com/ElPumpo/TinyNvidiaUpdateChecker): written from
scratch, not copied. NVCleanstall itself can't be used (closed, no CLI, no redistribution terms).

## After the update

- `LastSeenDriverVersion` saved each start. When it changed and `driver_install_pending.json` says RHI started
  this install with a backup: "Driver updated 621.14 → 621.47. Restore your driver profile settings from the
  backup made on <date>?" **Restore** / **Not now** (import code shared with Settings › Restore; same admin note).
  Updates done outside RHI don't ask. The pending file is deleted after the question.

## Testing

- Dev (`unlock.txt`): `%LocalAppData%\RHI\dev_driver_version.txt` = pretend installed version.
- Unit tests: version compare, answer parsing, dIDa building, setup.cfg / presentations.cfg edits, component list.
