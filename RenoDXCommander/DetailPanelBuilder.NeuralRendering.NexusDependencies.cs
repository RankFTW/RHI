using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private static string DependencyLabel(GraphicsConverterCapability route) =>
        route.LegacyRoute is { } legacy ? LegacyRouteLabel(legacy) : "DXVK → Vulkan";

    private static string DependencySummary(GraphicsDependencyPlan plan, string? requestedVersion = null) =>
        L("Install {0} for {1} ({2}-bit). The game will use {3}.", DependencyLabel(plan.Converter!),
            GraphicsApiDetector.GetLabel(plan.Original), plan.Bits, GraphicsApiDetector.GetLabel(plan.Effective))
        + Environment.NewLine + (plan.Effective == GraphicsApiType.Vulkan
            ? L("Launch this game through RHI to use the local Vulkan layers.")
            : L("Launch the game normally after installing."))
        + Environment.NewLine + L("NR Nexus and the matching Bridge will be installed together. Matching cached files are reused.")
        + Environment.NewLine + (App.Services.GetRequiredService<NrNexusService>().KnownBridgePackageBytes(requestedVersion) is { } bytes
            ? L("Base and Bridge packages: up to {0} MB before cache reuse (converter separate).", (bytes + 999999) / 1000000)
            : L("Download size will be determined from the required assets and cache."));

    internal async Task<string?> NexusControlConfirmationAsync(GameCardViewModel card, string? converter, string? requestedVersion = null)
    {
        string folder = MainViewModel.NexusFolder(card);
        if (NrNexusBridgeRecovery.HasPending(folder) || GraphicsDependencyLinks.Read(folder).Any(link => link.Pending))
            return L("Recover the interrupted graphics installation and retry NR Nexus.");
        var target = await ResolveNexusTargetAsync(card, converterChoice: converter);
        return target.Dependencies is { Action: GraphicsDependencyAction.Install } plan ? DependencySummary(plan, requestedVersion) : null;
    }

    private async Task<NexusTarget?> ConfirmNexusTargetAsync(GameCardViewModel card, NexusTarget target, string? requestedVersion)
    {
        if (target.Dependencies is not { Action: GraphicsDependencyAction.Install } plan) return target;
        var choices = plan.Alternatives;
        var body = new StackPanel { Spacing = 8 };
        var note = new TextBlock { Text = DependencySummary(plan, requestedVersion), TextWrapping = TextWrapping.Wrap };
        body.Children.Add(note);
        var picker = new ComboBox { ItemsSource = choices.Select(DependencyLabel).ToArray(), SelectedIndex = choices.ToList().IndexOf(plan.Converter!), IsEnabled = choices.Count > 1 };
        body.Children.Add(picker);
        var dialog = new ContentDialog
        {
            XamlRoot = _window.Content.XamlRoot, Title = L("Install graphics converter"), Content = body,
            PrimaryButtonText = L("Install"), CloseButtonText = L("Cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        var choice = plan.Converter!.Id;
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            choice = choices[picker.SelectedIndex].Id;
            note.Text = DependencySummary(GraphicsDependencyPlanner.Plan(GraphicsDependencyPlanner.Nexus,
                plan.Exe, plan.Original, plan.Bits, choice: choice), requestedVersion);
        };
        if (await DialogService.ShowSafeAsync(dialog) != ContentDialogResult.Primary) return null;
        return await ResolveNexusTargetAsync(card, target.Exe, choice);
    }

    private async Task<string?> PrepareNexusConverterAsync(NexusTarget target, IProgress<(string message, double percent)>? progress)
    {
        if (target.Dependencies is not { Action: GraphicsDependencyAction.Install } plan) return null;
        if (plan.Converter!.LegacyRoute is { } legacy)
            return await App.Services.GetRequiredService<DgVoodooService>().PrepareLegacyArchiveAsync(plan.Exe, plan.Original, legacy,
                _window.LifetimeToken).ConfigureAwait(false);
        var dxvk = (DxvkService)App.Services.GetRequiredService<IDxvkService>();
        await dxvk.PrepareDependencyDx8Async(plan.Bits == 32, progress).ConfigureAwait(false);
        return null;
    }

    private async Task<NexusTarget> InstallNexusConverterAsync(GameCardViewModel card, NexusTarget target, string? archive,
        IProgress<(string message, double percent)>? progress)
    {
        if (target.Dependencies is not { Action: GraphicsDependencyAction.Install } plan) return target;
        await GraphicsDependencyPlanner.ExecuteAsync(plan, async route =>
        {
            progress?.Report((L("Installing graphics converter"), -1));
            if (route.LegacyRoute is { } legacy)
            {
                await App.Services.GetRequiredService<DgVoodooService>().InstallLegacyAsync(plan.Exe, plan.Original, legacy,
                    archivePath: archive, cancellationToken: _window.LifetimeToken, dependencyInstall: true).ConfigureAwait(false);
            }
            else
            {
                var dxvk = (DxvkService)App.Services.GetRequiredService<IDxvkService>();
                bool ok = await DispatchAsync(_window.DispatcherQueue!, () => dxvk.InstallDependencyAsync(card, DxvkVariant.Stable, 0, progress)).Unwrap().ConfigureAwait(false);
                if (!ok) throw new IOException("DXVK did not install.");
            }
        }).ConfigureAwait(false);
        // Resolve the actual installed converter, not just the requested output API.
        if (plan.Converter!.LegacyRoute != null)
        {
            var observed = DgVoodooService.VerifiedLegacy(Path.GetDirectoryName(plan.Exe)!);
            if (observed?.Install.Route != plan.Converter.LegacyRoute) throw new IOException("The requested converter was not installed.");
            return target with { Api = plan.Original, Bridge = true };
        }
        if (!DxvkService.VerifiedDx8Pair(card.InstallPath, card.DxvkRecord, plan.Bits == 32))
            throw new IOException("The matching DXVK pair was not installed.");
        return target with { Api = plan.Original, Dxvk = card.DxvkRecord, Bridge = true };
    }

    private async Task ReleaseNexusConverterAsync(GameCardViewModel card, string folder, bool rollback = false)
    {
        var link = GraphicsDependencyLinks.Read(folder).FirstOrDefault(row => row.Plugin == GraphicsDependencyPlanner.Nexus.Id);
        if (link == null) return;
        if (NrNexusBridgeInstall.HasLayout(folder)) throw new IOException("Remove NR Nexus Bridge before changing the graphics converter.");
        if (link.Created && (rollback || GraphicsDependencyLinks.Matches(folder, link)) && GraphicsDependencyLinks.MayRemove(folder, link)
            && !_window.ViewModel.GetDgVoodooStandalone(card.GameName, card.Source ?? "") && card.LumaStatus != GameStatus.Installed)
        {
            var route = GraphicsDependencyPlanner.Routes.Single(r => r.Id == link.Route);
            if (route.LegacyRoute is { } legacy)
            {
                var service = App.Services.GetRequiredService<DgVoodooService>();
                if (DgVoodooService.HasPendingLegacy(folder))
                    await service.RemoveLegacyAsync(folder, _window.LifetimeToken, null, true, dependencyInstall: true).ConfigureAwait(false);
                var current = DgVoodooService.VerifiedLegacy(folder);
                if (current != null && (!string.Equals(Path.GetFileName(current.Value.ExePath), link.Executable, StringComparison.OrdinalIgnoreCase)
                    || current.Value.Install.Route != legacy))
                    throw new IOException("The graphics converter no longer matches the NR Nexus dependency record.");
                if (current != null) await service.RemoveLegacyAsync(folder, _window.LifetimeToken, legacy, false, dependencyInstall: true).ConfigureAwait(false);
            }
            else
            {
                var dxvk = (DxvkService)App.Services.GetRequiredService<IDxvkService>();
                if (dxvk.FindRecord(card.GameName, folder) != null)
                {
                    var error = await DispatchAsync(_window.DispatcherQueue!, () => dxvk.UninstallDependencyAsync(card)).Unwrap().ConfigureAwait(false);
                    if (error != null) throw new IOException(error);
                }
            }
        }
        GraphicsDependencyLinks.Forget(folder, link.Plugin);
    }

    private async Task RecoverNexusDependenciesAsync(GameCardViewModel card, string folder)
    {
        await Task.Run(() => NrNexusBridgeInstall.RecoverPending(folder)).ConfigureAwait(false);
        var link = GraphicsDependencyLinks.Read(folder).FirstOrDefault(row => row.Plugin == GraphicsDependencyPlanner.Nexus.Id && row.Pending);
        var backup = NrReplacementBackup.Open(card.InstallPath!);
        if (link == null && backup == null) return;
        if (NrNexusService.IsInstalledIn(card.InstallPath!))
        {
            if (link != null) GraphicsDependencyLinks.Put(folder, link with { Pending = false, Files = NrNexusBridgeInstall.InstalledTarget(folder).Converters });
            backup?.Complete();
        }
        else
        {
            if (NrNexusBridgeInstall.HasLayout(folder))
                throw new IOException("An interrupted NR Nexus Bridge installation needs repair before changing its graphics converter.");
            backup?.ValidateBackups();
            if (link != null) await ReleaseNexusConverterAsync(card, folder, rollback: true).ConfigureAwait(false);
            if (backup != null) RestorePreviousNr(card, backup);
        }
    }

    private void RestorePreviousNr(GameCardViewModel card, NrReplacementBackup backup)
    {
        backup.Restore();
        var vm = _window.ViewModel;
        var old = backup.Previous;
        string store = card.Source ?? "";
        vm.SetNrMethodOverride(card.GameName, old.Method, store);
        vm.SetNrAddonVersion(card.GameName, old.Addon, store);
        vm.SetNrDllVersion(card.GameName, old.Nr, store);
        vm.SetNrCostScalerEnabled(card.GameName, old.Cost, store);
        backup.Complete();
    }

    private async Task ExecuteNexusInstallAsync(GameCardViewModel card, NrNexusService service, NexusTarget target,
        string? nr, string source, string? pin, string? sr, IProgress<(string message, double percent)>? progress)
    {
        string installPath = card.InstallPath!;
        string folder = target.Bridge ? Path.GetDirectoryName(target.Exe!)! : installPath;
        var plan = target.Dependencies;
        if (target.Bridge)
            await service.PrepareInstallBridgeAsync(source, pin, progress).ConfigureAwait(false);
        string? archive = await PrepareNexusConverterAsync(target, progress).ConfigureAwait(false);
        // Acquiring all packages can fail without losing the old NR installation.
        string? previous = await Task.Run(() => DetectInstalledNrMethod(installPath, card.Is32Bit)).ConfigureAwait(false);
        string store = card.Source ?? "";
        var vm = _window.ViewModel;
        NrReplacementBackup? backup = null;
        string? oldAddon = vm.GetNrAddonVersion(card.GameName, store);
        string? oldNr = vm.GetNrDllVersion(card.GameName, store);
        bool oldCost = vm.GetNrCostScalerEnabled(card.GameName, store);
        bool changedDependency = false;
        try
        {
            if (previous != null && previous != NrMethodNrNexus)
            {
                string addon = ModInstallService.GetAddonDeployPath(installPath);
                var paths = new[] { "nvngx_dlssnr.dll", "nvngx_dlssnr_real.dll", "nvngx_dlssnr.ini", "nvngx_dlss.dll",
                    "nvngx_dlssd.dll", "nvngx_dlssg.dll", "reshade.ini", "d3d9.dll", "dgVoodoo.conf" }
                    .Select(file => Path.Combine(installPath, file))
                    .Concat(new[] { "renodx-dlss5.addon64", "renodx-dlss.addon64", "zzz_renodx-dlss.addon64",
                        NeuralSlidersService.AddonFileName, BridgeDeployFile, FeederDeployFile32, FeederDeployFile64 }
                    .Select(file => Path.Combine(addon, file)))
                    .Append(UpliftService.PresetPath(installPath)).ToArray();
                if (previous == NrMethodUplift)
                {
                    // Uplift's effect/Launchpad files are owned by shader sync, not its addon manifest.
                    var shaders = App.Services.GetRequiredService<UpliftService>().ShaderFilesFor(installPath);
                    paths = paths.Concat(shaders.Select(f => FileHelper.SafeCombine(Path.Combine(installPath, "reshade-shaders"), f.Rel))
                        .OfType<string>()).ToArray();
                }
                backup = await Task.Run(() => NrReplacementBackup.Capture(installPath, new(previous, oldAddon, oldNr, oldCost), addon,
                    paths.Concat(paths.Select(file => file + ".original")))).ConfigureAwait(false);
                await RemoveNrMethodCoreAsync(card, previous).ConfigureAwait(false);
                backup.MarkRemoved();
                if (await Task.Run(() => DetectInstalledNrMethod(installPath, card.Is32Bit)).ConfigureAwait(false) != null)
                    throw new IOException("The previous NR installation could not be removed.");
            }
            if (plan?.Converter != null && GraphicsDependencyLinks.Read(folder).All(row => row.Plugin != plan.Plugin))
            {
                GraphicsDependencyLinks.Put(folder, new(plan.Plugin, Path.GetFileName(plan.Exe), plan.Original, plan.Route, plan.Bits,
                    plan.Action == GraphicsDependencyAction.Install, true));
                changedDependency = true;
            }
            target = await InstallNexusConverterAsync(card, target, archive, progress).ConfigureAwait(false);
            await DeployNexusAsync(service, installPath, target, nr, source, pin, sr, progress).ConfigureAwait(false);
            if (changedDependency)
            {
                var link = GraphicsDependencyLinks.Read(folder).Single(row => row.Plugin == plan!.Plugin);
                GraphicsDependencyLinks.Put(folder, link with { Pending = false, Files = NrNexusBridgeInstall.InstalledTarget(folder).Converters });
            }
        }
        catch (Exception failure)
        {
            try
            {
                backup?.ValidateBackups();
                if (changedDependency)
                {
                    if (NrNexusBridgeInstall.HasLayout(folder)) await service.UninstallAsync(folder).ConfigureAwait(false);
                    await ReleaseNexusConverterAsync(card, folder, rollback: true).ConfigureAwait(false);
                }
                if (backup != null) RestorePreviousNr(card, backup);
            }
            catch (Exception restore)
            {
                throw new AggregateException("NR Nexus installation failed; the recovery record was preserved.", failure, restore);
            }
            throw;
        }
        // The install and dependency record have committed; cleanup cannot undo them.
        backup?.Complete();
    }

}
