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
                var profile = await Task.Run(() => AntiDeadzoneService.Install(dir, dll, x86, settings ?? Settings.GetDefaultAntiDeadzoneSettings()));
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

    /// <summary>
    /// Writes the global default Anti-Deadzone stick settings into RHI.AntiDeadzone.ini for every non-hidden,
    /// non-running game that already has Anti-Deadzone installed (preserving each game's DLL and Enabled state).
    /// </summary>
    internal async Task<(int Written, int Skipped)> WriteAntiDeadzoneDefaultsToAllAsync()
    {
        var defaults = Settings.GetDefaultAntiDeadzoneSettings();
        var targets = _allCards
            .Where(c => !c.IsHidden && !string.IsNullOrWhiteSpace(c.InstallPath))
            .Select(c => (c.GameName, Dir: c.InstallPath!, c.IsRunning, HasCached: c.AntiDeadzoneDll != null))
            .ToList();

        return await Task.Run(() =>
        {
            int written = 0, skipped = 0;
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (gameName, dir, isRunning, hasCached) in targets)
            {
                var normDir = dir.Replace('/', '\\').TrimEnd('\\');
                if (!seenDirs.Add(normDir)) continue;
                if (!hasCached && AntiDeadzoneService.Detect(dir) == null) continue;
                if (isRunning || SafeModeService.Default.IsActive(dir))
                {
                    skipped++;
                    continue;
                }
                try
                {
                    AntiDeadzoneService.Save(dir, cur => cur with
                    {
                        Shape = defaults.Shape,
                        Left = defaults.Left,
                        LeftBuffer = defaults.LeftBuffer,
                        Right = defaults.Right,
                        RightBuffer = defaults.RightBuffer,
                    });
                    written++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    _crashReporter.Log($"[MainViewModel.WriteAntiDeadzoneDefaultsToAll] {gameName}: {ex.Message}");
                    skipped++;
                }
            }
            _crashReporter.Log($"[MainViewModel.WriteAntiDeadzoneDefaultsToAll] written={written}, skipped={skipped}");
            return (written, skipped);
        });
    }
}
