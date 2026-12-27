// MainWindow.DisplayModeCommand.cs -- the running RHI's side of `RHI.exe --display-mode "<mode>" [--game "<name>"]`
// (DisplayModeCommand.cs is the command's side). Same switch as Settings › Display modes › Switch all games, or one
// game with --game. The reply is "<exit code>\t<message>" (codes in DisplayModeCommand).

using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private static readonly TimeSpan DisplayModeCommandLoadWait = TimeSpan.FromMinutes(3);

    /// <summary>UI thread. Switches every game (or the games called <paramref name="game"/>) to <paramref name="mode"/> ("Off" turns them off).</summary>
    internal async Task<string> RunDisplayModeCommandAsync(string mode, string? game)
    {
        CrashReporter.Log($"[MainWindow.RunDisplayModeCommand] mode='{mode}' game='{game ?? "(all)"}'");
        string Reply(int code, string message)
        {
            CrashReporter.Log($"[MainWindow.RunDisplayModeCommand] {code}: {message}");
            if (code is DisplayModeCommand.Ok or DisplayModeCommand.SomeRunning) ShowStatusBarMessage(message, TimeSpan.FromSeconds(10));
            return $"{code}\t{message}";
        }

        if (!ViewModel.DisplayModesOn)
            return Reply(DisplayModeCommand.ModesOff, "Display modes are turned off in RHI. Turn them on in Settings › Display › Display modes.");

        // Started by the command (or just opened): wait for the game list
        var deadline = DateTime.UtcNow + DisplayModeCommandLoadWait;
        while (ViewModel.IsLoading)
        {
            if (IsShuttingDown) return Reply(DisplayModeCommand.Failed, "RHI is closing.");
            if (DateTime.UtcNow > deadline) return Reply(DisplayModeCommand.Failed, "RHI is still loading its game list. Try again in a moment.");
            await Task.Delay(500, LifetimeToken);
        }

        var store = ViewModel.DisplayModeStore;
        bool off = mode.Equals("Off", StringComparison.OrdinalIgnoreCase);
        string ModeList(IEnumerable<Models.DisplayModeDefinition> modes) => string.Join(", ", modes.Select(m => $"\"{m.Name}\"").Append("\"Off\""));
        var selected = ViewModel.SelectedGame;

        if (string.IsNullOrWhiteSpace(game))
        {
            string? modeId = null;
            if (!off)
            {
                var def = store.Modes.FirstOrDefault(m => m.Name.Equals(mode, StringComparison.OrdinalIgnoreCase));
                if (def == null)
                    return Reply(DisplayModeCommand.NoSuchMode, $"There's no display mode called \"{mode}\". Modes: {ModeList(store.Modes)}.");
                modeId = def.Id;
            }
            var runningNames = ViewModel.AllCards.Where(c => c.IsRunning && !c.IsHidden).Select(c => c.GameName).Distinct().ToList();
            var (switched, running, failed) = await ViewModel.SwitchAllDisplayModesAsync(modeId, null, LifetimeToken);
            if (selected != null && !selected.IsRunning) RefreshAfterDisplayModeCommand(selected);
            var msg = off
                ? $"Turned display modes off in {switched} game{(switched == 1 ? "" : "s")}."
                : $"Switched {switched} game{(switched == 1 ? "" : "s")} to {store.NameOf(modeId) ?? mode}.";
            if (failed > 0) return Reply(DisplayModeCommand.Failed, $"{msg} Failed in {failed} game(s). Skipped {running} running game(s).");
            return running > 0
                ? Reply(DisplayModeCommand.SomeRunning, $"{msg} Skipped because they're running: {string.Join(", ", runningNames)}.")
                : Reply(DisplayModeCommand.Ok, msg);
        }

        // One game (every store's copy of it)
        var cards = ViewModel.AllCards.Where(c => c.GameName.Equals(game.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (cards.Count == 0)
            return Reply(DisplayModeCommand.NoSuchGame, $"There's no game called \"{game}\" in RHI (use the name shown in RHI's game list).");

        bool failedSwitch = false;
        var refused = new List<string>();
        foreach (var card in cards)
        {
            string? modeId = null;
            if (!off)
            {
                var modes = store.ModesFor(MainViewModel.DisplayModeKey(card));
                var def = modes.FirstOrDefault(m => m.Name.Equals(mode, StringComparison.OrdinalIgnoreCase));
                if (def == null)
                    return Reply(DisplayModeCommand.NoSuchMode, $"There's no display mode called \"{mode}\" for {card.GameName}. Modes: {ModeList(modes)}.");
                modeId = def.Id;
            }
            string? refusal = null;
            try
            {
                var result = await ViewModel.SwitchDisplayModeAsync(card, modeId, r => refusal = r);
                if (result == null) { refused.Add(refusal ?? $"{card.GameName} couldn't be switched."); continue; }
                if (!result.Completed)
                {
                    failedSwitch = true;
                    refused.Add(result.Summary);
                }
                if (ReferenceEquals(card, selected)) RefreshAfterDisplayModeCommand(card);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                CrashReporter.Log($"[MainWindow.RunDisplayModeCommand] '{card.GameName}' — {ex.Message}");
                failedSwitch = true;
                refused.Add($"{card.GameName}: {ex.Message}");
            }
        }

        if (refused.Count == 0)
            return Reply(DisplayModeCommand.Ok, off ? $"Turned the display mode off in {game}." : $"Switched {game} to {store.NameOf(StoreModeId(cards[0], mode)) ?? mode}.");
        bool onlyRunning = !failedSwitch && cards.Count(c => c.IsRunning) == refused.Count;
        return Reply(onlyRunning ? DisplayModeCommand.SomeRunning : DisplayModeCommand.Failed, string.Join(" ", refused));
    }

    private string? StoreModeId(GameCardViewModel card, string modeName)
        => ViewModel.DisplayModeStore.ModesFor(MainViewModel.DisplayModeKey(card))
            .FirstOrDefault(m => m.Name.Equals(modeName, StringComparison.OrdinalIgnoreCase))?.Id;

    /// <summary>The shown game's mode buttons, and its DLSS / Driver sections (they show the values a mode writes).</summary>
    private void RefreshAfterDisplayModeCommand(GameCardViewModel card)
    {
        try
        {
            RefreshDisplayModeUi(card);
            if (ReferenceEquals(ViewModel.SelectedGame, card)) _detailPanelBuilder.BuildOverridesPanel(card);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashReporter.Log($"[MainWindow.RefreshAfterDisplayModeCommand] '{card.GameName}' — {ex.Message}");
        }
    }
}
