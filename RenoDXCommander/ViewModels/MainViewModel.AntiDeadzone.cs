using System.IO;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    internal async Task<string?> ChangeAntiDeadzoneAsync(GameCardViewModel card, string? dll = null,
        StickSettings? settings = null, bool remove = false)
    {
        if (card.IsRunning) return L("Close the game first: its files are in use.");
        if (card.InstallingParts != 0) return L("Another installation is in progress.");
        if (!remove && card.IsDxvkBlacklisted) return L("Anti-cheat game");
        var dir = card.InstallPath ?? "";
        if (SafeModeService.Default.IsActive(dir))
            return L("{0} is in safe mode. Close the game first, so its mods are back.", card.GameName);
        card.AntiDeadzoneBusy = true;
        try
        {
            if (remove)
            {
                await Task.Run(() => AntiDeadzoneService.Remove(dir));
                card.AntiDeadzoneDll = null;
            }
            else
            {
                dll ??= await Task.Run(() => AntiDeadzoneService.Suggest(dir));
                if (GetRhiDllOwners(card).TryGetValue(dll, out var owner))
                    return L("{0} is used by {1}. Choose another DLL name.", dll, owner);
                bool x86 = card.Is32Bit;
                var profile = await Task.Run(() => AntiDeadzoneService.Install(dir, dll, x86, settings ?? new()));
                card.AntiDeadzoneDll = profile.Dll;
            }
            _crashReporter.Log($"[MainViewModel.ChangeAntiDeadzone] {card.GameName}: {card.AntiDeadzoneDll ?? "removed"}");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _crashReporter.Log($"[MainViewModel.ChangeAntiDeadzone] {card.GameName}: {ex.Message}");
            return ex.Message;
        }
        finally { card.AntiDeadzoneBusy = false; }
    }
}
