// MainWindow.Overlay.cs -- wires the RHI overlay (Overlay/) into the main window: the system-wide hotkey,
// the controller (hold View + Menu to open or close; navigation while it's open), finding the game in front,
// and RHI's own playtime count. See docs/rhi-overlay-plan.md.
using Microsoft.UI.Dispatching;

using RenoDXCommander.Models;
using RenoDXCommander.Overlay;
using RenoDXCommander.Services;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private OverlayHotkeyService? _overlayHotkey;
    private OverlayWindow? _overlayWindow;

    // Controller: read on its own timer, separate from the Spotlight controller code (which only runs while
    // RHI's main window is in front). Holding View + Menu toggles the overlay; while it's open the pad drives it.
    private DispatcherQueueTimer? _overlayPadTimer;
    private readonly ControllerPoller _overlayPoller = new();
    private bool _overlayPadActive;
    private int _overlayPadSlot = -1;
    private readonly PadScanSchedule _overlayPadScan = new(burstMs: 1000, idleMs: 15000);
    private long _overlayComboSince = -1;
    private bool _overlayComboUsed;
    private const ushort OverlayCombo = ControllerPoller.Start | ControllerPoller.BackBtn;
    private const long OverlayComboHoldMs = 500;
    private const int OverlayPadIdleMs = 100, OverlayPadFastMs = 16, OverlayPadNoneMs = 500;

    // Playtime: once a minute, the game in front gets a minute
    private DispatcherQueueTimer? _playtimeTimer;
    private int _playtimeTicks;

    /// <summary>Starts the overlay (once, after startup). Runs whether RHI starts shown or in the tray.</summary>
    private void InitRhiOverlay()
    {
        if (IsShuttingDown || _overlayHotkey != null) return;
        try
        {
            _overlayHotkey = new OverlayHotkeyService(_windowStateManager.Hwnd,
                action => DispatcherQueue.TryEnqueue(() => action()), ToggleRhiOverlay, TriggerQuickSwitchHotkey);
            ApplyRhiOverlaySetting();
            ApplyCaptureSettings();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.InitRhiOverlay] Failed — {ex.Message}");
        }
    }

    /// <summary>
    /// Registers or removes the hotkey (and starts / stops the controller and playtime timers) to match
    /// Settings. Returns false when the overlay is on but Windows refused the key (another program has it).
    /// </summary>
    internal bool ApplyRhiOverlaySetting()
    {
        if (_overlayHotkey == null) return true;
        UpdateOverlayTimers();
        _hotkeyPassthrough = false;
        _passthroughPid = 0;
        if (!ViewModel.Settings.RhiOverlayEnabled)
        {
            _overlayHotkey.Unregister();
            _overlayHotkeyRefused = false;
            _overlayWindow?.Close(returnToGame: true);
            CrashReporter.Log("[MainWindow.ApplyRhiOverlaySetting] Overlay off");
            RefreshOverlayPassthrough();
            _overlayHotkey.RegisterQuickSwitch(ViewModel.Settings.EffectiveQuickSwitchHotkey);
            _overlayHotkey.RegisterUltraPlusOverlay(ViewModel.Settings.UltraPlusOverlayHotkey, ToggleUltraPlusFlyout);
            return true;
        }
        bool registered = _overlayHotkey.Register(ViewModel.Settings.RhiOverlayHotkey);
        _overlayHotkeyRefused = !registered;
        _overlayHotkey.RegisterQuickSwitch(ViewModel.Settings.EffectiveQuickSwitchHotkey);
        _overlayHotkey.RegisterUltraPlusOverlay(ViewModel.Settings.UltraPlusOverlayHotkey, ToggleUltraPlusFlyout);
        RefreshOverlayPassthrough();
        return registered;
    }

    /// <summary>
    /// True when the overlay is on and its hotkey is registered (or only let go for now because a game with the
    /// overlay switched off is in front).
    /// </summary>
    internal bool RhiOverlayHotkeyActive => _overlayHotkey?.IsRegistered == true || _hotkeyPassthrough;

    /// <summary>True while the global Quick Switch hotkey is registered with Windows.</summary>
    internal bool QuickSwitchHotkeyActive => _overlayHotkey?.IsQuickSwitchRegistered == true;

    /// <summary>True while the direct Ultra+ settings flyout hotkey is registered with Windows.</summary>
    internal bool UltraPlusOverlayHotkeyActive => _overlayHotkey?.IsUltraPlusOverlayRegistered == true;

    /// <summary>
    /// Dedicated Ultra+ settings hotkey (default Alt+U): opens the right-side Ultra+ settings flyout directly
    /// over a running Ultra+ game without opening the full RHI Overlay. Pressing it again closes the flyout.
    /// </summary>
    private void ToggleUltraPlusFlyout()
    {
        if (IsShuttingDown) return;
        try
        {
            if (_overlayWindow?.IsUltraPlusOpen == true)
            {
                _overlayWindow.Close(returnToGame: true);
                return;
            }
            if (_overlayWindow?.IsOpen == true)
            {
                _overlayWindow.EnterUltraPlusFromOverlay();
                return;
            }
            var fgGame = ForegroundGameResolver.Resolve(ViewModel.AllCards);
            if (fgGame?.Card?.InstallPath is not { Length: > 0 } dir ||
                Services.UltraPlus.UltraPlusFiles.Find(dir) == null)
            {
                CrashReporter.Log("[MainWindow.ToggleUltraPlusFlyout] Foreground window is not an Ultra+ game");
                return;
            }
            EnsureOverlayWindow().OpenUltraPlusDirectAsync(fgGame).SafeFireAndForget("MainWindow.ToggleUltraPlusFlyout");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ToggleUltraPlusFlyout] {ex.Message}");
        }
    }

    private bool _quickSwitchInProgress;

    private void TriggerQuickSwitchHotkey()
    {
        if (IsShuttingDown || _quickSwitchInProgress) return;
        TriggerQuickSwitchHotkeyAsync().SafeFireAndForget("MainWindow.QuickSwitchHotkey");
    }

    private async Task TriggerQuickSwitchHotkeyAsync()
    {
        if (_quickSwitchInProgress) return;
        var suspended = GameSuspend.GetAll();
        if (suspended.Count == 0)
        {
            CrashReporter.Log("[MainWindow.QuickSwitchHotkey] No suspended game to switch to");
            return;
        }

        _quickSwitchInProgress = true;
        try
        {
            if (_overlayWindow?.IsOpen == true)
                _overlayWindow.Close(returnToGame: false);

            var fg = ForegroundGameResolver.Resolve(ViewModel.AllCards);
            var outgoingCard = fg?.Card;
            int outgoingPid = fg?.ProcessId ?? 0;

            // Rapid-tap guard: if the foreground window still belongs to a game that is already suspended
            // (before the newly resumed game finishes taking focus), fall back to the active non-suspended card.
            if (outgoingCard != null && GameSuspend.IsSuspended(GameKey.FromCard(outgoingCard.GameName, outgoingCard.Source).ToKey()))
            {
                outgoingCard = ViewModel.AllCards.FirstOrDefault(c => c.IsRunning && !c.IsSuspended);
                outgoingPid = 0;
            }

            if (outgoingCard != null)
            {
                var fgKey = GameKey.FromCard(outgoingCard.GameName, outgoingCard.Source).ToKey();
                // FIFO round-robin (oldest-suspended first): each press cycles cleanly through all suspended games
                var target = suspended
                    .Where(e => !e.GameKey.Equals(fgKey, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.SuspendedUtc)
                    .FirstOrDefault();
                if (target != null)
                {
                    CrashReporter.Log($"[MainWindow.QuickSwitchHotkey] Cycling '{outgoingCard.GameName}' → '{target.GameName}'");
                    await SwitchToSuspendedGameCoreAsync(outgoingCard, outgoingPid, target.GameKey);
                    return;
                }
            }

            // Not currently in another game (e.g. on desktop or in RHI) — resume the most recently suspended game
            var first = suspended.OrderByDescending(e => e.SuspendedUtc).First();
            var targetCard = ViewModel.AllCards.FirstOrDefault(c =>
                GameKey.FromCard(c.GameName, c.Source).ToKey().Equals(first.GameKey, StringComparison.OrdinalIgnoreCase));
            CrashReporter.Log($"[MainWindow.QuickSwitchHotkey] Resuming '{first.GameName}'");
            if (targetCard != null)
                await ResumeGameAsync(targetCard);
            else
                await Task.Run(() => GameSuspend.Resume(first.GameKey));
        }
        finally
        {
            _quickSwitchInProgress = false;
        }
    }

    private string RhiOverlayHotkeyText() => HotkeyManager.FormatHotkeyDisplay(ViewModel.Settings.RhiOverlayHotkey);

    private void ToggleRhiOverlay()
    {
        if (IsShuttingDown || !ViewModel.Settings.RhiOverlayEnabled) return;
        try
        {
            if (_overlayWindow?.IsOpen == true)
            {
                _overlayWindow.Close(returnToGame: true);
                return;
            }
            var game = ForegroundGameResolver.Resolve(ViewModel.AllCards);
            if (game == null)
            {
                CrashReporter.Log("[MainWindow.ToggleRhiOverlay] RHI (or nothing) in front — not opened");
                return;
            }
            // Only over a game in RHI's library, never over other apps (Discord, Explorer, Afterburner...)
            if (game.Card == null)
            {
                CrashReporter.Log($"[MainWindow.ToggleRhiOverlay] '{(game.ExePath != null ? Path.GetFileName(game.ExePath) : $"PID {game.ProcessId}")}' in front isn't a game in RHI's library — not opened");
                return;
            }
            // Switched off for this game (Spotlight › Game settings)
            if (ViewModel.IsOverlayDisabled(game.Card.GameName, game.Card.Source ?? ""))
            {
                CrashReporter.Log($"[MainWindow.ToggleRhiOverlay] Overlay off for '{game.Card.GameName}' — not opened");
                return;
            }
            EnsureOverlayWindow().Open(game);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ToggleRhiOverlay] Failed — {ex}");
        }
    }

    internal OverlayWindow EnsureOverlayWindow()
    {
        if (_overlayWindow == null)
        {
            _overlayWindow = new OverlayWindow(RhiOverlayHotkeyText, () => ViewModel.Manifest,
                () => ViewModel.Settings, ViewModel.SaveSettingsPublic, BuildScreenshotSavePath,
                (name, store) => ViewModel.GetScreenshotFolder(name, store),
                SuspendGameFromOverlay,
                () => GameSuspend.GetAll(),
                () => GameSuspend.GetGpuTotalVramBytes(),
                SwitchToSuspendedGameFromOverlay,
                GetRecentlyPlayedGamesForOverlay,
                LaunchRecentGameFromOverlay,
                () => GamepadBatteryService.Read(_psPad),
                ViewModel.StoreFolderOf);
            _overlayWindow.OnToggleCaptureRecord = ToggleCaptureRecordingAsync;
            _overlayWindow.OnSaveCaptureReplay = SaveCaptureReplayAsync;
            _overlayWindow.OnToggleCaptureReplay = ToggleCaptureReplayAsync;
            _overlayWindow.OnRecordRegion = StartRegionRecordingAsync;
            _overlayWindow.OnSnipImage = () => SnipScreenshotAsync(closeOverlayFirst: true);
            _overlayWindow.OnCaptureSettingsChanged = () => { ApplyCaptureSettings(); ScheduleCaptureReplayRestart(); };
        }
        return _overlayWindow;
    }

    private void UpdateOverlayTimers()
    {
        bool on = ViewModel.Settings.RhiOverlayEnabled && !IsShuttingDown;

        bool pad = on && ViewModel.Settings.RhiOverlayController;
        if (pad && _overlayPadTimer == null)
        {
            _overlayPadTimer = DispatcherQueue.CreateTimer();
            _overlayPadTimer.Interval = TimeSpan.FromMilliseconds(OverlayPadIdleMs);
            _overlayPadTimer.Tick += (_, _) => OverlayPadTick();
        }
        if (pad) _overlayPadTimer!.Start();
        else _overlayPadTimer?.Stop();

        // Also with the overlay off: Play activity and Recent changes need it
        if (!IsShuttingDown && _playtimeTimer == null)
        {
            _playtimeTimer = DispatcherQueue.CreateTimer();
            _playtimeTimer.Interval = TimeSpan.FromMinutes(1);
            _playtimeTimer.Tick += (_, _) => PlaytimeTick();
        }
        if (IsShuttingDown) _playtimeTimer?.Stop();
        else _playtimeTimer!.Start();
    }

    // ── Controller ────────────────────────────────────────────────────────────

    private void OverlayPadTick()
    {
        try
        {
            if (IsShuttingDown) { _overlayPadTimer?.Stop(); return; }
            bool open = _overlayWindow?.IsOpen == true;
            // RHI's own window in front: the Spotlight controller code has the pad
            if (!open && NativeInterop.GetForegroundWindow() == _windowStateManager.Hwnd)
            {
                ResetOverlayCombo();
                SetOverlayPadInterval(OverlayPadIdleMs);
                return;
            }

            long now = Environment.TickCount64;
            if (ReadOverlayPad(now) is not { } g)
            {
                ResetOverlayCombo();
                SetOverlayPadInterval(OverlayPadNoneMs);
                return;
            }
            ushort buttons = ControllerPoller.WithTriggers(g.Buttons, g.LeftTrigger, g.RightTrigger);

            // Hold View + Menu: open / close
            if ((buttons & OverlayCombo) == OverlayCombo)
            {
                if (_overlayComboSince < 0) _overlayComboSince = now;
                else if (!_overlayComboUsed && now - _overlayComboSince >= OverlayComboHoldMs)
                {
                    _overlayComboUsed = true;
                    _overlayPadActive = false; // ignore what's held when the overlay appears
                    ToggleRhiOverlay();
                    open = _overlayWindow?.IsOpen == true;
                }
            }
            else ResetOverlayCombo();

            if (!open)
            {
                _overlayPadActive = false;
                SetOverlayPadInterval(OverlayPadIdleMs);
                return;
            }
            SetOverlayPadInterval(OverlayPadFastMs);
            if (!_overlayPadActive)
            {
                _overlayPadActive = true;
                _overlayPoller.Reset(buttons, g.LX, g.LY);
                return;
            }
            var actions = _overlayPoller.Update(buttons, g.LX, g.LY, g.RY, now, out var scroll);
            foreach (var a in actions)
                if (a is not (PadAction.Settings or PadAction.Filters)) // Menu / View are the close combo
                    _overlayWindow!.HandlePad(a);
            if (scroll != 0) _overlayWindow!.PadScroll(scroll);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _overlayPadTimer?.Stop();
            CrashReporter.Log($"[MainWindow.OverlayPadTick] XInput not available — {ex.Message}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.OverlayPadTick] {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void ResetOverlayCombo()
    {
        _overlayComboSince = -1;
        _overlayComboUsed = false;
    }

    private void SetOverlayPadInterval(int ms)
    {
        if (_overlayPadTimer != null && _overlayPadTimer.Interval.TotalMilliseconds != ms)
            _overlayPadTimer.Interval = TimeSpan.FromMilliseconds(ms);
    }

    /// <summary>An Xbox-style pad first, else a PlayStation pad or Steam Controller (shared readers). Null when none.</summary>
    private PadState? ReadOverlayPad(long now)
    {
        if (_overlayPadSlot >= 0)
        {
            if (XInput.TryGetState(_overlayPadSlot, out var x)) return FromXInput(x);
            _overlayPadSlot = -1;
            _overlayPadScan.DevicesChanged(now);
        }
        if (_overlayPadScan.Due(now))
            for (int i = 0; i < 4; i++)
                if (XInput.TryGetState(i, out var x)) { _overlayPadSlot = i; return FromXInput(x); }
        if (_psPad.TryGetState(out var ps)) return ps;
        if (_steamPad.TryGetState(out var sc)) return sc;
        if (!_psPad.Connected || !_steamPad.Connected) StartNativePadScan(now);
        return null;
    }

    // ── Playtime ──────────────────────────────────────────────────────────────

    private void PlaytimeTick()
    {
        try
        {
            if (IsShuttingDown) return;
            var card = _overlayWindow?.CurrentCard ?? ForegroundGameResolver.Resolve(ViewModel.AllCards)?.Card;
            if (card != null)
            {
                var key = GameKey.FromCard(card.GameName, card.Source).ToKey();
                GameJournalStore.AddPlaytime(key, TimeSpan.FromMinutes(1));
                PlaySessionStore.Add(key, TimeSpan.FromMinutes(1));
                if (ReferenceEquals(card, ViewModel.SelectedGame)) _detailPanelBuilder.Layout.RefreshActivityCard(force: true);
            }
            if (++_playtimeTicks % 5 == 0)
                _ = Task.Run(() => { GameJournalStore.Save(); PlaySessionStore.Save(); });
            ScanGameChanges();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.PlaytimeTick] {ex.Message}");
        }
    }

    // ── Shutdown ──────────────────────────────────────────────────────────────

    private void DisposeRhiOverlay()
    {
        try
        {
            _overlayPadTimer?.Stop();
            _playtimeTimer?.Stop();
            RemoveForegroundHook();
            _overlayHotkey?.Dispose();
            ShutdownCapture();
            _overlayHotkey = null;
            _overlayWindow?.Destroy(); // saves the notes being typed into the journal
            DestroySwitchTransition();
            _detailPanelBuilder?.Layout.SaveNotesCard();
            GameJournalStore.Save();
            PlaySessionStore.Save();
            _overlayWindow = null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.DisposeRhiOverlay] {ex.Message}");
        }
    }
}
