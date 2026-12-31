// MainViewModel.AnrStandalone.cs — install / uninstall Standalone ANR (_nvngx.dll + anr\).

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    public async Task<string?> InstallAnrStandaloneAsync(GameCardViewModel card)
    {
        if (card.IsRunning) return L("Close the game first: its files are in use.");
        if (card.InstallingParts != 0) return L("Another installation is in progress.");
        if (card.IsDxvkBlacklisted) return L("Anti-cheat game");
        if (card.Is32Bit) return L("ANR (Standalone) requires a 64-bit DirectX 12 or Vulkan game.");
        var dir = card.InstallPath ?? "";
        if (string.IsNullOrEmpty(dir)) return L("This game has no install folder.");
        if (XboxPaths.IsWindowsApps(dir)) return L("Cannot install into a protected WindowsApps folder.");
        if (SafeModeService.Default.IsActive(dir))
            return L("{0} is in safe mode. Close the game first, so its mods are back.", card.GameName);

        var svc = App.Services.GetRequiredService<AnrStandaloneService>();
        try
        {
            var err = await Task.Run(async () =>
            {
                if (!await svc.EnsureStagingAsync().ConfigureAwait(false))
                    return L("Couldn't download ANR (Standalone). Try again later.");
                return svc.Install(dir);
            });
            if (err == null)
                _crashReporter.Log($"[MainViewModel.InstallAnrStandalone] {svc.StagedVersion} installed in '{card.GameName}'");
            return err;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
        {
            _crashReporter.Log($"[MainViewModel.InstallAnrStandalone] '{card.GameName}' — {ex.Message}");
            return L("Couldn't install ANR: {0}", ex.Message);
        }
    }

    public async Task<string?> UninstallAnrStandaloneAsync(GameCardViewModel card)
    {
        if (card.IsRunning) return L("Close the game first: its files are in use.");
        if (card.InstallingParts != 0) return L("Another installation is in progress.");
        var dir = card.InstallPath ?? "";
        if (string.IsNullOrEmpty(dir)) return null;
        if (SafeModeService.Default.IsActive(dir))
            return L("{0} is in safe mode. Close the game first, so its mods are back.", card.GameName);

        var svc = App.Services.GetRequiredService<AnrStandaloneService>();
        try
        {
            return await Task.Run(() => svc.Uninstall(dir));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[MainViewModel.UninstallAnrStandalone] '{card.GameName}' — {ex.Message}");
            return L("Couldn't remove ANR: {0}", ex.Message);
        }
    }
}
