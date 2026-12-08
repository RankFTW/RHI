# Future Features & Enhancements Plan

Planned enhancements queued from user feedback (Recoincidence, Dec 2026):

## 1. Full Portable Drop-In Mode (Pending)
- Make dropping RHI onto a secondary drive (e.g. `D:\RHI\`) default to self-contained `Data\` mode automatically so OS reinstalls on `C:\` never wipe RHI settings or caches.
- Consider shipping a `portable.mode` marker in the portable release zip (and/or defaulting first-run SetupWindow to self-contained when running outside `Program Files`).

## Completed
- **Tune Presets — Auto-Install DOF Fix** (done): added `DofFix` to `TunePreset`, `TunePlanner`, `MainViewModel.Tune.cs`, `MainWindow.Tune.cs`, and `SettingsHandler.TunePresets.cs`.
- **Tune Presets — MFG FG Mode & Frame Count** (done): added `FG Mode`, `Frame Count (Fixed)`, `Dynamic Max Frame Count`, and `Dynamic Target Frame Rate` to `TuneItems` with rollback on Untune.
- **Search by Installed Component** (done): added installed-component matching directly in universal search (`FilterViewModel.cs`) so typing component names like `OptiScaler` or `ReLimiter` in the search box filters to games with that component installed.
