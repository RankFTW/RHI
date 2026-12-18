// MainWindow.MinimiseForGame.cs -- Settings › General › "Minimise while a game runs": RHI minimises
// when it launches a game and comes back (normal or maximised, as it was) when the last game it
// launched closes. Left alone when the user had RHI hidden in the tray / minimised already, or
// brought it back themselves while the game was running.
namespace RenoDXCommander;

public sealed partial class MainWindow
{
    // UI thread only
    private int _gamesKeepingRhiMinimised;
    private bool _minimisedForGame;

    /// <summary>
    /// Called on the UI thread when a launch from RHI starts being watched. True = this launch
    /// counts towards the minimise, so <see cref="RestoreAfterGameLaunch"/> must be called once it ends.
    /// </summary>
    private bool MinimiseForGameLaunch(string gameName)
    {
        try
        {
            if (IsShuttingDown || !ViewModel.Settings.MinimiseWhileGameRuns) return false;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (_gamesKeepingRhiMinimised == 0)
            {
                // Hidden in the tray or already minimised: the user put RHI away, leave it as it is.
                if (!AppWindow.IsVisible || NativeInterop.IsIconic(hwnd)) return false;
                NativeInterop.ShowWindow(hwnd, NativeInterop.SW_MINIMIZE);
                _minimisedForGame = true;
                _crashReporter.Log($"[MainWindow.MinimiseForGameLaunch] '{gameName}' launched — RHI minimised");
            }
            _gamesKeepingRhiMinimised++;
            return true;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.MinimiseForGameLaunch] Failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>UI thread: a launch that counted has ended (game closed, or never found).</summary>
    private void RestoreAfterGameLaunch(string gameName)
    {
        try
        {
            if (_gamesKeepingRhiMinimised > 0) _gamesKeepingRhiMinimised--;
            if (_gamesKeepingRhiMinimised > 0 || !_minimisedForGame) return;
            _minimisedForGame = false;
            if (IsShuttingDown) return;
            if (GameSuspend.GetAll().Count > 0 || ViewModel.AllCards.Any(c => c.IsRunning) || _quickSwitchInProgress)
            {
                _crashReporter.Log($"[MainWindow.RestoreAfterGameLaunch] '{gameName}' closed — skipped (another game is running or suspended)");
                return;
            }

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            // Restored or closed to the tray by the user meanwhile: their choice wins.
            if (!AppWindow.IsVisible || !NativeInterop.IsIconic(hwnd))
            {
                _crashReporter.Log($"[MainWindow.RestoreAfterGameLaunch] '{gameName}' closed — RHI no longer minimised, left as it is");
                return;
            }
            // SW_RESTORE goes back to maximised when RHI was maximised before.
            NativeInterop.ShowWindow(hwnd, NativeInterop.SW_RESTORE);
            NativeInterop.ForceToForeground(hwnd);
            _crashReporter.Log($"[MainWindow.RestoreAfterGameLaunch] '{gameName}' closed — RHI restored");
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[MainWindow.RestoreAfterGameLaunch] Failed — {ex.Message}");
        }
    }
}
