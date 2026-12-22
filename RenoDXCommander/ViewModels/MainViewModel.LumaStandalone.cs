// MainViewModel.LumaStandalone.cs -- standalone Luma (docs/luma-standalone-plan.md): Luma is dxgi.dll and loads
// ReShade64.dll / ReShade32.dll from beside itself. LumaService reads each archive's format and calls
// LumaBeforeExtract before extracting; for the standalone format that checks dxgi.dll is free (or a foreign file
// the user agrees to replace) and moves RHI's ReShade to ReShade64.dll / ReShade32.dll (or installs it there, with
// Settings › Luma › Install ReShade with Luma). AuxInstallService.LumaHostsReShadeResolver keeps ReShade on that
// name while the install runs and while the game has standalone Luma.

using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    private readonly HashSet<string> _lumaStandalonePending = new(StringComparer.OrdinalIgnoreCase);

    private static string NormDir(string path) => path.Replace('/', '\\').TrimEnd('\\');

    /// <summary>True while a standalone Luma install runs in the folder, or once the folder has one.</summary>
    internal bool LumaHostsReShade(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        lock (_lumaStandalonePending)
            if (_lumaStandalonePending.Contains(NormDir(installPath))) return true;
        return LumaService.HasStandaloneLuma(installPath);
    }

    /// <summary>The callback LumaService calls once it knows the archive's format, before extracting anything.</summary>
    internal Func<LumaFormat, Task<string?>> LumaBeforeExtract(GameCardViewModel card) =>
        format => format == LumaFormat.Standalone
            ? OnUiThreadAsync(() => PrepareStandaloneLumaAsync(card))
            : Task.FromResult<string?>(null);

    /// <summary>
    /// Readies the game folder for standalone Luma. Returns why the install can't go ahead, or null.
    /// Nothing is changed when it refuses.
    /// </summary>
    private async Task<string?> PrepareStandaloneLumaAsync(GameCardViewModel card)
    {
        var dir = card.InstallPath;
        var dll = LumaPackage.StandaloneDll;
        var dllPath = Path.Combine(dir, dll);

        // Another RHI component holds dxgi.dll (OptiScaler, Display Commander, DXVK, an Extra, a custom DLL...)
        if (GetRhiDllOwners(card).TryGetValue(dll, out var owner)
            && !owner.Equals("ReShade", StringComparison.OrdinalIgnoreCase)
            && !owner.Equals("Luma", StringComparison.OrdinalIgnoreCase))
        {
            _crashReporter.Log($"[MainViewModel.PrepareStandaloneLuma] '{card.GameName}': {dll} is used by {owner} — not installing");
            return L("This Luma build is {0}, which {1} uses in this game. Remove {1} (or give it another DLL name) first.", dll, owner);
        }

        // A file RHI doesn't know: ask, as the ReShade install does
        bool ownLuma = card.LumaRecord?.Standalone == true || LumaService.HasStandaloneLuma(dir);
        bool rhiReShade = card.RsRecord?.InstalledAs?.Equals(dll, StringComparison.OrdinalIgnoreCase) == true;
        if (File.Exists(dllPath) && !ownLuma && !rhiReShade && !AuxInstallService.IsReShadeFileStrict(dllPath))
        {
            if (AuxInstallService.HasRealBackup(dllPath))
                return L("{0} in the game folder isn't from RHI, and {0}.original already holds a backup. Move one of them out of the game folder.", dll);
            if (ConfirmForeignDxgiOverwrite == null || !await ConfirmForeignDxgiOverwrite(card, dllPath))
                return L("Skipped: the game folder has a {0} that isn't from RHI.", dll);
        }

        lock (_lumaStandalonePending) _lumaStandalonePending.Add(NormDir(dir));

        // RHI's ReShade moves to ReShade64.dll / ReShade32.dll (the resolver now says so), or goes in there
        bool rsInstalled = card.IsRsInstalled && !card.RequiresVulkanInstall;
        bool wantReShade = rsInstalled || (_settingsViewModel.LumaInstallsReShade && !card.RequiresVulkanInstall);
        if (wantReShade)
        {
            card.LumaActionMessage = rsInstalled ? L("Moving ReShade beside Luma...") : L("Installing ReShade...");
            await InstallReShadeInternalAsync(card, null);
        }

        // ReShade still at dxgi.dll (its install stopped) would be replaced by Luma: stop instead
        var rsAt = card.RsRecord?.InstalledAs;
        if (rsAt != null && rsAt.Equals(dll, StringComparison.OrdinalIgnoreCase) && File.Exists(dllPath)
            && AuxInstallService.IsReShadeFileStrict(dllPath))
        {
            lock (_lumaStandalonePending) _lumaStandalonePending.Remove(NormDir(dir));
            return L("ReShade couldn't be moved out of {0} for Luma: {1}", dll, card.RsActionMessage);
        }
        _crashReporter.Log($"[MainViewModel.PrepareStandaloneLuma] '{card.GameName}': ready for standalone Luma (ReShade: {card.RsRecord?.InstalledAs ?? "none"})");
        return null;
    }

    /// <summary>
    /// After a Luma install finished or failed. A failed standalone install that already moved ReShade to
    /// ReShade64.dll moves it back (nothing loads that name without Luma).
    /// </summary>
    internal void EndLumaInstall(GameCardViewModel card)
    {
        if (string.IsNullOrEmpty(card.InstallPath)) return;
        bool wasPending;
        lock (_lumaStandalonePending) wasPending = _lumaStandalonePending.Remove(NormDir(card.InstallPath));
        if (!wasPending || LumaService.HasStandaloneLuma(card.InstallPath)) return;
        var rsAt = card.RsRecord?.InstalledAs;
        if (rsAt != null && (rsAt.Equals(AuxInstallService.RsStaged64, StringComparison.OrdinalIgnoreCase)
                          || rsAt.Equals(AuxInstallService.RsStaged32, StringComparison.OrdinalIgnoreCase)))
        {
            _crashReporter.Log($"[MainViewModel.EndLumaInstall] '{card.GameName}': standalone Luma didn't install — moving ReShade back from {rsAt}");
            _ = InstallReShadeInternalAsync(card, null);
        }
    }

    /// <summary>
    /// Luma.toml settings of a standalone install: the menu key from Settings when set, and on a first install
    /// (<paramref name="freshSettings"/>) HDR on and Settings' peak brightness. An update keeps the user's own.
    /// </summary>
    private void ApplyStandaloneLumaSettings(GameCardViewModel card, bool freshSettings)
    {
        // Luma.toml deleted since the install: there are no choices to keep
        freshSettings |= !File.Exists(LumaToml.PathFor(card.InstallPath));
        if (freshSettings) LumaToml.Set(card.InstallPath, LumaToml.LumaSection, LumaToml.DisplayModeKey, "1");
        int key = _settingsViewModel.LumaMenuKey;
        if (key > 0)
            LumaToml.Set(card.InstallPath, LumaToml.LumaSection, LumaToml.OverlayKeyKey,
                key.ToString(System.Globalization.CultureInfo.InvariantCulture));
        int nits = freshSettings ? GlobalLumaPeakNits : 0;
        if (nits > 0)
            LumaToml.Set(card.InstallPath, LumaToml.LumaSection, LumaToml.ScenePeakWhiteKey,
                nits.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _crashReporter.Log($"[MainViewModel.ApplyStandaloneLumaSettings] '{card.GameName}': Luma.toml {(freshSettings ? "DisplayMode=1" : "display settings kept")}"
            + (key > 0 ? $", OverlayKey={key}" : "") + (nits > 0 ? $", ScenePeakWhite={nits}" : ""));
    }

    /// <summary>Settings' peak brightness when it's set and on (the same value RenoDX gets), else 0.</summary>
    private int GlobalLumaPeakNits =>
        _settingsViewModel.PeakNitsEnabled && _settingsViewModel.PeakNits > 0 ? _settingsViewModel.PeakNits : 0;

    /// <summary>
    /// Writes peak brightness into a game's Luma settings: Luma.toml for standalone Luma, reshade.ini [Luma] for the
    /// add-on format (skipped when the game keeps its own reshade.ini). Running games are skipped (Luma saves its
    /// settings on exit). Returns true when written. Safe off the UI thread.
    /// </summary>
    internal bool WriteLumaPeakNits(GameCardViewModel card, int nits)
    {
        var record = card.LumaRecord;
        if (record == null || nits <= 0 || string.IsNullOrEmpty(card.InstallPath) || !Directory.Exists(card.InstallPath)) return false;
        if (InstallFolderMigrationService.FindRunningProcess(new[] { card.InstallPath }) != null) return false;
        var value = nits.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (record.Standalone)
            return LumaToml.Set(card.InstallPath, LumaToml.LumaSection, LumaToml.ScenePeakWhiteKey, value);
        if (!GetKeepRsIniUpdated(card.GameName, card.Source ?? "")) return false;
        if (!File.Exists(Path.Combine(card.InstallPath, "reshade.ini"))) return false;
        AuxInstallService.SetLumaReshadeIniValue(card.InstallPath, LumaToml.ScenePeakWhiteKey, value);
        return true;
    }

    /// <summary>
    /// Writes the Luma menu key (Settings › Luma) into every game with standalone Luma. 0 = Luma's default (the key
    /// is removed). Skips hidden games and games that are running. Returns (written, skipped).
    /// </summary>
    public (int Written, int Skipped) WriteLumaMenuKeyToAll()
    {
        int key = _settingsViewModel.LumaMenuKey, written = 0, skipped = 0;
        foreach (var card in _allCards.ToList())
        {
            if (card.IsHidden || string.IsNullOrEmpty(card.InstallPath)) continue;
            if (!LumaService.HasStandaloneLuma(card.InstallPath)) continue;
            if (InstallFolderMigrationService.FindRunningProcess(new[] { card.InstallPath }) != null) { skipped++; continue; }
            bool ok = key > 0
                ? LumaToml.Set(card.InstallPath, LumaToml.LumaSection, LumaToml.OverlayKeyKey,
                    key.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : LumaToml.Remove(card.InstallPath, LumaToml.LumaSection, LumaToml.OverlayKeyKey);
            if (ok) written++; else skipped++;
        }
        _crashReporter.Log($"[MainViewModel.WriteLumaMenuKeyToAll] key={key}: {written} written, {skipped} skipped");
        return (written, skipped);
    }

    /// <summary>Runs <paramref name="work"/> on the UI thread (dialogs and card properties need it).</summary>
    private Task<T> OnUiThreadAsync<T>(Func<Task<T>> work)
    {
        var dq = DispatcherQueue;
        if (dq == null || dq.HasThreadAccess) return work();
        var tcs = new TaskCompletionSource<T>();
        if (!dq.TryEnqueue(async () =>
            {
                try { tcs.TrySetResult(await work()); }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }))
            tcs.TrySetException(new InvalidOperationException("The window is closing."));
        return tcs.Task;
    }
}
