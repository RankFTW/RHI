// DetailPanelBuilder.NeuralRendering.NrNexus.cs — installs and swaps versions for the NR Nexus
// Neural Rendering method (williamstosh/DLSS5-NR-Nexus; NrNexusService does the file work).

using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private static async Task<string> GetSelectedNexusNrAsync(string selected, IDlssStreamlineService dlss)
    {
        var file = ResolveCachedNrDllPath(selected)
            ?? await NrNexusService.ResolveSavedNrDllAsync(selected, dlss).ConfigureAwait(false);
        return file != null && File.Exists(file) ? file : throw new FileNotFoundException($"Selected NR DLL not available: {selected}");
    }

    /// <summary>Addon type for the middle version combo: NR Nexus's own GitHub releases.</summary>
    private const string NrNexusAddonType = "nrnexus";

    /// <summary>
    /// Downloads NR Nexus (the version picked in the NR Nexus Version combo, or Latest) and deploys
    /// <c>renodx-dlss5.addon64</c> + the <c>NR-Nexus\</c> companion folder. If the user explicitly
    /// picked a non-Latest NR DLL version, copies it into <c>NR-Nexus\nvngx_dlssnr.dll</c>; otherwise
    /// keeps the RTX 20–50 runtime bundled inside the NR Nexus archive.
    /// </summary>
    private async Task InstallNrNexusAsync(GameCardViewModel card, Button statusBtn, ComboBox addonVersionCombo,
        ComboBox nrVersionCombo, IDlssStreamlineService dlssSvc, NrNexusService nrNexusSvc, NexusTarget target,
        IProgress<(string message, double percent)>? progress = null)
    {
        var installPath = card.InstallPath!;
        var gameName    = card.GameName;
        var store       = card.Source ?? "";

        var verItem = await DispatchAsync<string?>(_window.DispatcherQueue!, () => addonVersionCombo.SelectedItem as string).ConfigureAwait(false);
        var wanted = PinnedFromCombo(verItem);
        progress ??= new Progress<(string message, double percent)>(p =>
            _window.DispatcherQueue?.TryEnqueue(() => statusBtn.Content = p.message));
        _window.DispatcherQueue?.TryEnqueue(() => statusBtn.Content = wanted == null
            ? L("Installing NR Nexus...")
            : L("Downloading NR Nexus v{0}...", wanted));

        await nrNexusSvc.SelectionLock.WaitAsync().ConfigureAwait(false);
        string? pinned;
        try
        {
            var source = await nrNexusSvc.EnsureSourceAsync(wanted, progress).ConfigureAwait(false);
            var sourceDir = source.SourceDir;
            pinned = source.Pinned;
            if (sourceDir == null)
                throw new InvalidOperationException("NR Nexus couldn't be downloaded");

            // Only override the bundled NR-Nexus\nvngx_dlssnr.dll when the user explicitly chose a specific version
            var nrSel = await DispatchAsync<string?>(_window.DispatcherQueue!, () => nrVersionCombo.SelectedItem as string).ConfigureAwait(false);
            string? nrSrc = null;
            if (!string.IsNullOrEmpty(nrSel) && !nrSel.StartsWith("Latest", StringComparison.Ordinal))
            {
                progress.Report((L("Getting the NR DLL..."), -1));
                _window.DispatcherQueue?.TryEnqueue(() => statusBtn.Content = L("Getting the NR DLL..."));
                nrSrc = await GetSelectedNexusNrAsync(nrSel, dlssSvc).ConfigureAwait(false);
            }

            _window.DispatcherQueue?.TryEnqueue(() => statusBtn.Content = L("Installing NR Nexus..."));
            progress.Report((L("Installing NR Nexus..."), -1));
            var srSelection = _window.ViewModel.GetNrNexusSrVersion(gameName, store);
            var srSrc = await NrNexusService.ResolveSrDllAsync(srSelection, dlssSvc).ConfigureAwait(false);
            // Complete package verification and resolve chosen runtimes before the first game-folder write.
            if (!target.Bridge && !card.IsRsInstalled)
            {
                await Task.Run(() => NrNexusPackage.ReadVerifiedReceipt(sourceDir, pinned)).ConfigureAwait(false);
                _window.DispatcherQueue?.TryEnqueue(() => statusBtn.Content = L("Installing ReShade..."));
                if (target.NativeHost is { } host)
                    await _window.ViewModel.InstallReShadeInternalAsync(card, host).ConfigureAwait(false);
                else
                    await _window.ViewModel.InstallReShadeCommand.ExecuteAsync(card).ConfigureAwait(false);
                await _window.ViewModel.FlushUiQueueAsync().ConfigureAwait(false);
                if (!card.IsRsInstalled)
                    throw new InvalidOperationException(card.RsActionMessage ?? L("Install ReShade first"));
            }
            await ExecuteNexusInstallAsync(card, nrNexusSvc, target, nrSrc, sourceDir, pinned, srSrc, progress).ConfigureAwait(false);
            _window.ViewModel.SyncNrNexusPeakNits(card);
            _window.ViewModel.SetNrAddonVersion(gameName, pinned, store);
        }
        finally { nrNexusSvc.SelectionLock.Release(); }
        if (!target.Bridge)
        {
            await nrNexusSvc.EnsureEffectAsync(installPath).ConfigureAwait(false);
            await _window.ViewModel.DeployShadersForCardAsync(card).ConfigureAwait(false); // NR Nexus.fx
        }
        CrashReporter.Log($"[NeuralRendering.NrNexus] Installed {(pinned != null ? $"v{pinned} (pinned)" : "latest")} for '{gameName}'");
    }

    /// <summary>
    /// Version picked while NR Nexus is installed: swaps the add-on and companion folder in place
    /// and saves the pin. "Latest" goes back to auto-updating.
    /// </summary>
    private async Task SwapNrNexusVersionAsync(GameCardViewModel card, string? wanted, NrNexusService nrNexusSvc,
        IProgress<(string message, double percent)>? progress = null)
    {
        var installPath = card.InstallPath!;
        var target = await ResolveNexusTargetAsync(card).ConfigureAwait(false);
        await nrNexusSvc.SelectionLock.WaitAsync().ConfigureAwait(false);
        string? pinned;
        try
        {
            if (!NrNexusService.IsInstalledIn(installPath)) throw new IOException("NR Nexus is no longer installed.");
            var savedNr = _window.ViewModel.GetNrDllVersion(card.GameName, card.Source ?? "");
            var source = await nrNexusSvc.EnsureSourceAsync(wanted, progress).ConfigureAwait(false);
            var sourceDir = source.SourceDir;
            pinned = source.Pinned;
            if (sourceDir == null)
                throw new InvalidOperationException($"NR Nexus v{wanted ?? "latest"} not available");
            // The release brings its own NR DLL: put the version picked in NR DLL Version back over it
            string? nrSrc = null;
            if (!string.IsNullOrEmpty(savedNr))
            {
                progress?.Report((L("Getting the NR DLL..."), -1));
                nrSrc = await GetSelectedNexusNrAsync(savedNr, _dlssStreamlineService).ConfigureAwait(false);
            }
            progress?.Report((L("Installing NR Nexus..."), -1));
            var srSelection = _window.ViewModel.GetNrNexusSrVersion(card.GameName, card.Source ?? "");
            var srSrc = await NrNexusService.ResolveSrDllAsync(srSelection, _dlssStreamlineService).ConfigureAwait(false);
            await DeployNexusAsync(nrNexusSvc, installPath, target, nrSrc, sourceDir, pinned, srSrc, progress).ConfigureAwait(false);
            _window.ViewModel.SyncNrNexusPeakNits(card);
            _window.ViewModel.SetNrAddonVersion(card.GameName, pinned, card.Source ?? "");
        }
        finally { nrNexusSvc.SelectionLock.Release(); }
        if (!target.Bridge)
        {
            await nrNexusSvc.EnsureEffectAsync(installPath).ConfigureAwait(false);
            await _window.ViewModel.DeployShadersForCardAsync(card).ConfigureAwait(false); // NR Nexus.fx
        }
        CrashReporter.Log($"[NeuralRendering.NrNexus] Swapped to {(pinned != null ? $"v{pinned} (pinned)" : "latest")} for '{card.GameName}'");
    }
}
