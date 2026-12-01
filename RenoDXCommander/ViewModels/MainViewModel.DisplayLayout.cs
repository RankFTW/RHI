// MainViewModel.DisplayLayout.cs -- "Display layout on launch": the game's own choice (game ⚙), its display mode's,
// or the Settings default. Values are DisplayLayoutService's ("Off", "Extend", "Clone", "Only|<display>", "Saved|<id>").

using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>The game's own layout choice, or null (follows Settings).</summary>
    internal string? GetDisplayLayoutOverride(string gameName) =>
        _gameNameService.DisplayLayoutOverrides.TryGetValue(gameName, out var v) ? v : null;

    /// <summary>Sets the game's layout choice (null = follow Settings). Saves only when it changed.</summary>
    internal void SetDisplayLayoutOverride(string gameName, string? value)
    {
        value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (value == GetDisplayLayoutOverride(gameName)) return;
        if (value == null) _gameNameService.DisplayLayoutOverrides.Remove(gameName);
        else _gameNameService.DisplayLayoutOverrides[gameName] = value;
        CrashReporter.Log($"[MainViewModel.SetDisplayLayoutOverride] '{gameName}' → {value ?? "follow Settings"}");
        SaveSettingsPublic();
    }

    /// <summary>Sets the Settings default ("Off" = don't change).</summary>
    internal void SetDisplayLayoutDefault(string? value)
    {
        value = string.IsNullOrWhiteSpace(value) ? DisplayLayoutService.Off : value.Trim();
        if (value == Settings.DisplayLayoutDefault) return;
        Settings.DisplayLayoutDefault = value;
        CrashReporter.Log($"[MainViewModel.SetDisplayLayoutDefault] → {value}");
        SaveSettingsPublic();
    }

    /// <summary>The layout to use when RHI launches the game and where it comes from: display mode > game > Settings.</summary>
    internal (string? Value, string Source) ResolveDisplayLayout(GameCardViewModel card)
    {
        if (DisplayModeLaunchValue(card, DisplayModeItemKeys.DisplayLayout) is { } modeValue)
            return (modeValue, $"display mode {ActiveDisplayModeName(card)}");
        if (GetDisplayLayoutOverride(card.GameName) is { } own)
            return (own, "set for this game");
        return (Settings.DisplayLayoutDefault, "Settings");
    }

    /// <summary>Saved layouts that are gone are dropped from games and Settings (called after a delete).</summary>
    internal void ForgetSavedDisplayLayout(string id)
    {
        var value = DisplayLayoutService.SavedPrefix + id;
        bool changed = false;
        foreach (var key in _gameNameService.DisplayLayoutOverrides.Where(kv => kv.Value.Equals(value, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList())
        {
            _gameNameService.DisplayLayoutOverrides.Remove(key);
            changed = true;
        }
        if (Settings.DisplayLayoutDefault.Equals(value, StringComparison.OrdinalIgnoreCase))
        {
            Settings.DisplayLayoutDefault = DisplayLayoutService.Off;
            changed = true;
        }
        if (changed) SaveSettingsPublic();
    }
}
