using System.Collections.Concurrent;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    internal CancellationToken InstallLifetime { get; set; }

    // A second install of the same copy must not merge its INI during the first install.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> VulkanFolders = new(StringComparer.OrdinalIgnoreCase);

    private Task<string?> DeployVulkanGameFilesAsync(GameCardViewModel card)
    {
        var name = card.GameName;
        var store = card.Source ?? "";
        var selection = ResolveShaderSelection(name, card.ShaderModeOverride, store)?.ToArray();
        return DeployVulkanFilesAsync(card.InstallPath, name, GetKeepRsIniUpdated(name, store),
            BuildScreenshotSavePath(name), _settingsViewModel.OverlayHotkey, _settingsViewModel.EffectiveReShadeScreenshotHotkey,
            selection, _shaderPackService, InstallLifetime);
    }

    internal static Task<string?> DeployVulkanFilesAsync(string folder, string name, bool keepUpdated,
        string? screenshots, string? overlayKey, string? screenshotKey, string[]? selection,
        IShaderPackService shaders, CancellationToken lifetime) => Task.Run(async () =>
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var gate = VulkanFolders.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(lifetime).ConfigureAwait(false);
        try
        {
            if (keepUpdated || !File.Exists(Path.Combine(folder, "ReShade.ini")))
                AuxInstallService.MergeRsVulkanIni(folder, name, screenshots, overlayKey, screenshotKey);
            VulkanFootprintService.Create(folder);
            var result = await shaders.SyncGameFolderAndAwaitAsync(folder, selection, cancellationToken: lifetime)
                .ConfigureAwait(false);
            if (!result.Completed) throw new IOException(result.FormatIncompleteReason());
            lifetime.ThrowIfCancellationRequested();
            return AuxInstallService.ReadInstalledVersion(VulkanLayerService.LayerDirectory, VulkanLayerService.LayerDllName);
        }
        finally { gate.Release(); }
    }, lifetime);
}
