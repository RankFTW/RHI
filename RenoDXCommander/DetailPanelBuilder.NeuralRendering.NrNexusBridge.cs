using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public partial class DetailPanelBuilder
{
    private sealed record NexusTarget(string? Exe, GraphicsApiType Api, bool Is32Bit, DxvkInstalledRecord? Dxvk, bool Bridge,
        string? NativeHost = null, GraphicsDependencyPlan? Dependencies = null);

    internal static void CheckNexusDx8Pair(GameCardViewModel card, string folder, DxvkInstalledRecord? dxvk)
    {
        if (dxvk != null && DxvkService.InstallApi(card, dxvk) == GraphicsApiType.DirectX8
            && DxvkService.DetectDx8Pair(folder, dxvk) == null)
            throw new InvalidOperationException(L("Repair the matching DXVK d3d8.dll and d3d9.dll pair before installing NR Nexus."));
    }

    internal static bool NexusApiConflict(GraphicsApiType api, IReadOnlySet<GraphicsApiType> imports) =>
        api != GraphicsApiType.Unknown && imports.Count != 0 && !imports.Contains(api);

    internal static GraphicsApiType NexusRenderer(GameCardViewModel card)
    {
        if (card.DxvkRecord != null) return GraphicsApiType.Vulkan;
        if (!card.IsDualApiGame) return card.GraphicsApi;
        if (card.VulkanRenderingPath == "Vulkan") return GraphicsApiType.Vulkan;
        if (card.GraphicsApi is not (GraphicsApiType.Vulkan or GraphicsApiType.Unknown)) return card.GraphicsApi;
        return GraphicsApiDetector.PreferredApi(card.DetectedApis
            .Where(api => api is GraphicsApiType.DirectX8 or GraphicsApiType.DirectX9 or GraphicsApiType.DirectX10
                or GraphicsApiType.DirectX11 or GraphicsApiType.DirectX12).ToHashSet());
    }

    internal static (GraphicsApiType Api, GraphicsApiDetector.SourceRenderer? Route) NexusSourceRoute(
        string exe, GraphicsApiType api, bool is32, bool manualApi, string? manifestApi, string? args)
    {
        // A multi-API manifest prefers DirectX for the badge but still offers Vulkan.
        var allowed = GraphicsApiDetector.ParseApiStrings(manifestApi);
        var route = !manualApi && is32 && NrNexusBridgeLaunch.RequestsVulkan(args)
            && (allowed.Count == 0 || (allowed.Count > 1 && allowed.Contains(GraphicsApiType.Vulkan)))
            ? GraphicsApiDetector.SourceRoute(exe, GraphicsApiType.Vulkan) : null;
        if (route != null) api = GraphicsApiType.Vulkan;
        else route = GraphicsApiDetector.SourceRoute(exe, api);
        if (route != null && NrNexusService.ShouldUseBridge(api, is32))
        {
            var root = Path.GetDirectoryName(exe)!;
            NrNexusBridgeLaunch.CheckSourceArguments(api, args, Path.Combine(root, route.Module), root);
        }
        return (api, route);
    }

    internal static string? NativeSourceHost(string root, string installPath, GraphicsApiType api,
        GraphicsApiDetector.SourceRenderer? route, bool automatic)
    {
        if (!automatic || api != GraphicsApiType.DirectX11 || route?.Proxy == null) return null;
        string folder = route.DirectoryIn(root);
        if (!InstallFolderMover.SamePath(folder, installPath))
            throw new InvalidOperationException(L("Change the install folder for this game. Use when auto-detection picked the wrong directory.")
                + Environment.NewLine + folder);
        return Path.GetFileName(route.Proxy);
    }

    private Task<NexusTarget> ResolveNexusTargetAsync(GameCardViewModel card, string? selectedExe = null, string? converterChoice = null)
    {
        var preferred = selectedExe ?? _window.ViewModel.PreferredNexusExe(card);
        var folder = MainViewModel.NexusFolder(card, preferred);
        var manualApi = _window.ViewModel.HasApiOverride(card.GameName, card.Source);
        var autoHostName = _window.ViewModel.AutoNexusHostName(card);
        var manifestApi = _window.ViewModel.Manifest?.GraphicsApiOverrides?.GetValueOrDefault(card.GameName);
        var dxvk = card.DxvkRecord;
        var api = NexusRenderer(card);
        var args = _window.ViewModel.DisplayModeLaunchValue(card, DisplayModeItemKeys.LaunchArgs)
            ?? _window.ViewModel.GetLaunchArgsOverride(card.GameName);
        var cardIs32 = card.Is32Bit;
        var vulkan = card.RequiresVulkanInstall;
        return Task.Run(() =>
        {
            CheckNexusDx8Pair(card, folder, dxvk);
            if (NrNexusBridgeInstall.HasLayout(folder))
            {
                _window.ViewModel.RequireNexusCard(card, selectedExe);
                var bound = NrNexusBridgeInstall.InstalledTarget(folder);
                if (converterChoice != null)
                {
                    var current = GraphicsDependencyLinks.Read(folder).FirstOrDefault(link => link.Plugin == GraphicsDependencyPlanner.Nexus.Id);
                    string boundRoute = current?.Route ?? (bound.Converters.Count == 0 ? "native" : "");
                    if (!string.Equals(converterChoice, boundRoute, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Remove the existing graphics wrapper before changing routes.");
                }
                return new NexusTarget(Path.Combine(folder, bound.Executable), bound.Original, bound.Bits == 32, dxvk, true);
            }

            var is32 = cardIs32;
            var legacy = DgVoodooService.VerifiedLegacy(folder);
            if (legacy != null) api = legacy.Value.Install.OriginalApi;
            bool source = legacy == null && dxvk == null && GraphicsApiDetector.HasSourceRenderers(folder);
            var automatic = source ? GraphicsApiDetector.UniqueSourceExecutable(folder, card.InstallPath) : _peHeaderService.FindGameExe(folder);
            var exe = legacy?.ExePath ?? preferred ?? automatic;
            if (source && (exe == null || !GraphicsApiDetector.IsSourceGameExe(exe)))
                throw new InvalidOperationException(L("Choose the game executable in the installation folder."));
            if (source) folder = MainViewModel.NexusFolder(card, exe);
            if (exe != null)
            {
                if (!string.Equals(Path.GetDirectoryName(exe), Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),
                        StringComparison.OrdinalIgnoreCase) || CustomGameExeScorer.IsNeverGameExe(Path.GetFileName(exe))
                    || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(L("Choose the game executable in the installation folder."));
                is32 = _peHeaderService.DetectArchitecture(exe) switch
                {
                    MachineType.I386 => true,
                    MachineType.x64 => false,
                    _ => throw new InvalidOperationException(L("Choose a readable x86 or x64 game executable.")),
                };
            }
            GraphicsApiDetector.SourceRenderer? route = null;
            if (source) (api, route) = NexusSourceRoute(exe!, api, is32, manualApi, manifestApi, args);
            if (!manualApi && legacy == null && route == null && exe != null && !string.Equals(exe, automatic, StringComparison.OrdinalIgnoreCase))
            {
                var imports = GraphicsApiDetector.DetectAllApis(exe);
                var expected = dxvk == null ? api : DxvkService.InstallApi(card, dxvk);
                if (NexusApiConflict(expected, imports))
                    throw new InvalidOperationException(L("The selected executable imports a different graphics API. Choose the game's original API in Game Settings or select another executable."));
                if (api == GraphicsApiType.Unknown && imports.Count == 1) api = imports.Single();
            }
            // Use the current actual EXE when its import identifies a legacy API;
            // do not conflate the original API with an installed converter's output.
            if (exe != null && legacy == null && dxvk == null && route == null && !manualApi
                && api == GraphicsApiType.Unknown)
            {
                var imports = GraphicsApiDetector.DetectAllApis(exe);
                if (imports.Count == 1) api = imports.Single();
            }
            GraphicsDependencyPlan? dependencies = null;
            if (exe != null)
            {
                var bits = is32 ? 32 : 64;
                var borrowed = legacy?.Install ?? (dxvk == null ? DgVoodooService.VerifiedBorrowedLegacy(exe, api) : null);
                var original = dxvk == null ? api : DxvkService.InstallApi(card, dxvk);
                var existing = borrowed == null ? null : GraphicsDependencyPlanner.FindLegacy(original, borrowed.Route, bits);
                if (dxvk != null && original == GraphicsApiType.DirectX8)
                    existing = GraphicsDependencyPlanner.Routes.Single(r => r.Id == "dxvk-dx8");
                dependencies = GraphicsDependencyPlanner.Plan(GraphicsDependencyPlanner.Nexus, exe, original, bits,
                    existing, converterChoice, dxvk != null ? GraphicsApiType.Vulkan : null);
            }
            var bridge = dependencies?.Bridge ?? NrNexusService.ShouldUseBridge(api, is32);
            if (bridge && (exe == null || (!InstallFolderMover.SamePath(folder, card.InstallPath!)
                && route?.MatchesFolder(folder, card.InstallPath!) != true)))
                throw new InvalidOperationException(L("Choose the game executable in the installation folder."));
            if (bridge) _window.ViewModel.RequireNexusCard(card, exe);
            if (!bridge && is32 != cardIs32)
                throw new InvalidOperationException(L("Set this executable as the launch executable and refresh the game's architecture first."));
            if (!bridge && dxvk != null && !vulkan)
                throw new InvalidOperationException(L("Refresh the game so ReShade uses DXVK's Vulkan output."));
            return new NexusTarget(exe, api, is32, dxvk, bridge,
                bridge ? null : NativeSourceHost(folder, card.InstallPath!, api, route, autoHostName), dependencies);
        }, _window.LifetimeToken);
    }

    private static Task DeployNexusAsync(NrNexusService service, string folder, NexusTarget target, string? nr,
        string source, string? pin, string? sr, IProgress<(string message, double percent)>? progress) =>
        target.Bridge
            ? Task.Run(() => service.InstallBridgeAsync(Path.GetDirectoryName(target.Exe!)!, target.Exe, target.Api, target.Is32Bit, target.Dxvk, nr, source, pin, sr, progress))
            : Task.Run(() => service.Install(folder, nr, source, pin, sr));

    private async Task RemoveNexusAsync(NrNexusService service, string folder, string gameName, bool bridge)
    {
        await service.UninstallAsync(folder).ConfigureAwait(false);
        if (!bridge)
            _window.DispatcherQueue?.TryEnqueue(() => _window.ViewModel.DeployShadersForCard(gameName));
    }

    private async Task FillNexusExecutablesAsync(GameCardViewModel card, ComboBox picker)
    {
        var preferred = _window.ViewModel.PreferredNexusExe(card) ?? "";
        var folder = MainViewModel.NexusFolder(card);
        try
        {
            var (targets, source) = await Task.Run(() =>
            {
                if (DgVoodooService.HasLegacyInstall(folder)) return (Array.Empty<LegacyTarget>(), false);
                if (card.DxvkRecord != null || !GraphicsApiDetector.HasSourceRenderers(folder))
                    return (LegacyTargets(folder, preferred), false);
                var candidates = GraphicsApiDetector.SourceExecutables(folder, card.InstallPath)
                    .OrderByDescending(path => string.Equals(path, preferred, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .Select(path => new LegacyTarget(path, _peHeaderService.DetectArchitecture(path))).ToArray();
                return (candidates, true);
            }, _window.LifetimeToken);
            if (_window.IsShuttingDown || card != _nrPanelCard || targets.Length < 2) return;
            foreach (var target in targets)
                picker.Items.Add(new ComboBoxItem
                {
                    Content = source && !InstallFolderMover.SamePath(folder, Path.GetDirectoryName(target.Exe)!)
                        ? Path.Combine(Path.GetRelativePath(folder, Path.GetDirectoryName(target.Exe)!), target.Label) : target.Label,
                    Tag = target,
                });
            picker.SelectedIndex = source && !string.Equals(targets[0].Exe, preferred, StringComparison.OrdinalIgnoreCase) ? -1 : 0;
            picker.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) when (_window.IsShuttingDown) { }
        catch (Exception ex)
        {
            CrashReporter.Log($"[NeuralRendering.Nexus] Executable scan failed: {ex.Message}");
        }
    }
}
