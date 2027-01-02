// MainWindow.Capture.cs — wires ICaptureService (RHI.Capture.exe) into MainWindow:
// global hotkeys (Alt+F9 Record, Alt+F10 Save Replay), active game detection for output
// folder naming, Instant Replay arm/disarm, and clean shutdown on exit.

using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Overlay;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    private bool _captureBusy;
    private CancellationTokenSource? _replayRestartCts;
    private RegionBorderOverlay? _regionBorderOverlay;
    private CaptureIndicatorOverlay? _captureIndicator;
    private bool _captureStateHooked;
    private bool _activeRecordingIsRegion;
    private bool _legacyScreenshotsMigrated;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _captureAutoArmTimer;
    private int _autoArmedGamePid;
    private string? _autoArmedGameName;
    private bool _replayManuallyPaused;

    internal bool CaptureRecordHotkeyActive => _overlayHotkey?.IsCaptureRecordRegistered == true;
    internal bool CaptureReplaySaveHotkeyActive => _overlayHotkey?.IsCaptureReplaySaveRegistered == true;

    internal CaptureStartOptions BuildCaptureStartOptions(long hwnd = 0, RegionSelection? region = null)
    {
        var st = ViewModel.Settings;
        int bitrateMbps = st.CaptureBitrateMbps;
        if (region != null)
        {
            // Scale target bitrate proportionally to the cropped area so small snips don't burn full-screen 4K bitrate
            double areaRatio = Math.Clamp((double)(region.CropW * region.CropH) / Math.Max(1.0, region.MonitorW * region.MonitorH), 0.05, 1.0);
            bitrateMbps = Math.Clamp((int)Math.Round(st.CaptureBitrateMbps * areaRatio), 3, st.CaptureBitrateMbps);
        }
        int estMb = CaptureProtocol.EstimateReplayRamMb(st.CaptureReplaySeconds, bitrateMbps, st.CaptureMaxFileSizeMb);
        var (audioCodec, audioBitrateKbps) = CaptureProtocol.ResolveAudioEncoding(st.CaptureAudioQuality);
        return new CaptureStartOptions(
            Hwnd: region != null ? 0 : hwnd,
            MonitorIndex: region?.MonitorIndex ?? 0,
            Preset: st.CapturePreset,
            Codec: st.CaptureCodec,
            CaptureMethod: st.CaptureMethod,
            HdrMode: st.CaptureHdrMode,
            FullRange: string.Equals(st.CaptureColorRange, CaptureProtocol.RangeFull, StringComparison.OrdinalIgnoreCase),
            Fps: st.CaptureFps,
            MaxHeight: region != null ? 0 : st.CaptureMaxHeight,
            BitrateMbps: bitrateMbps,
            IncludeCursor: st.CaptureIncludeCursor,
            CaptureAudio: st.CaptureAudioEnabled,
            AudioCodec: audioCodec,
            AudioBitrateKbps: audioBitrateKbps,
            SurroundAudio: string.Equals(st.CaptureAudioChannels, CaptureProtocol.AudioChannelsSurround, StringComparison.OrdinalIgnoreCase),
            CaptureMic: st.CaptureMicEnabled,
            MicDeviceId: st.CaptureMicDeviceId,
            SeparateMicTrack: st.CaptureSeparateMicTrack,
            ReplaySeconds: st.CaptureReplaySeconds,
            MaxMemoryMb: Math.Clamp(Math.Max(estMb + 128, 512), 256, 4096),
            MaxFileSizeMb: st.CaptureMaxFileSizeMb,
            CropX: region?.CropX ?? 0,
            CropY: region?.CropY ?? 0,
            CropW: region?.CropW ?? 0,
            CropH: region?.CropH ?? 0);
    }

    /// <summary>Registers/unregisters global capture hotkeys and arms/disarms Instant Replay when always-on.</summary>
    internal void ApplyCaptureSettings()
    {
        if (_overlayHotkey == null || IsShuttingDown) return;
        var st = ViewModel.Settings;
        if (!st.CaptureEnabled)
        {
            _captureAutoArmTimer?.Stop();
            _autoArmedGamePid = 0;
            _autoArmedGameName = null;
            _overlayHotkey.UnregisterCaptureRecord();
            _overlayHotkey.UnregisterCaptureReplaySave();
            _overlayHotkey.UnregisterCaptureToggleReplay();
            _overlayHotkey.UnregisterCaptureOverlay();
            _overlayHotkey.UnregisterCaptureRegionRecord();
            _overlayHotkey.UnregisterCaptureSnipImage();
            _overlayHotkey.UnregisterCaptureScreenshot();
            DismissRegionBorder();
            _captureIndicator?.Update(false, false, st.CaptureIndicatorCorner);
            var cap = App.Services.GetRequiredService<ICaptureService>();
            if (cap.IsHelperRunning)
                _ = cap.ShutdownAsync();
            return;
        }

        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (!_legacyScreenshotsMigrated)
        {
            _legacyScreenshotsMigrated = true;
            var vidFolder = st.CaptureOutputFolder;
            var picFolder = st.CapturePicturesFolder;
            var perGame = st.CapturePerGamePicturesFolders;
            _ = Task.Run(() => CaptureProtocol.MigrateLegacyScreenshots(vidFolder, picFolder, perGame));
        }
        if (!_captureStateHooked)
        {
            _captureStateHooked = true;
            svc.StateChanged += OnCaptureStateChanged;
        }

        _overlayHotkey.RegisterCaptureRecord(st.CaptureRecordHotkey, () =>
            ToggleCaptureRecordingAsync().SafeFireAndForget("MainWindow.CaptureRecordHotkey"));
        _overlayHotkey.RegisterCaptureReplaySave(st.CaptureReplaySaveHotkey, () =>
            SaveCaptureReplayAsync().SafeFireAndForget("MainWindow.CaptureReplayHotkey"));
        _overlayHotkey.RegisterCaptureToggleReplay(st.CaptureToggleReplayHotkey, () =>
            ToggleCaptureReplayAsync().SafeFireAndForget("MainWindow.CaptureToggleReplayHotkey"));
        _overlayHotkey.RegisterCaptureOverlay(st.CaptureOverlayHotkey, ToggleCaptureFlyout);
        _overlayHotkey.RegisterCaptureRegionRecord(st.CaptureRegionRecordHotkey, () =>
            StartRegionRecordingAsync().SafeFireAndForget("MainWindow.CaptureRegionRecordHotkey"));
        _overlayHotkey.RegisterCaptureSnipImage(st.CaptureSnipImageHotkey, () =>
            SnipScreenshotAsync().SafeFireAndForget("MainWindow.CaptureSnipImageHotkey"));
        _overlayHotkey.RegisterCaptureScreenshot(st.CaptureScreenshotHotkey, () =>
            TakeInstantScreenshotAsync().SafeFireAndForget("MainWindow.CaptureScreenshotHotkey"));

        UpdateCaptureIndicator(svc.LastStatus);
        UpdateCaptureAutoArmTimer();

        if (st.CaptureReplayEnabled && !st.CaptureReplayOnlyInGame && svc.IsHelperAvailable && !svc.LastStatus.ReplayArmed)
        {
            _ = Task.Run(async () =>
            {
                var res = await svc.StartReplayAsync(BuildCaptureStartOptions()).ConfigureAwait(false);
                if (!res.Ok) CrashReporter.Log($"[MainWindow.ApplyCaptureSettings] StartReplay failed — {res.Error}");
            });
        }
        else if (st.CaptureReplayEnabled && st.CaptureReplayOnlyInGame)
        {
            OnGameRunningStateChanged();
        }
        else if (!st.CaptureReplayEnabled && svc.LastStatus.ReplayArmed)
        {
            _ = svc.StopReplayAsync();
        }
    }

    /// <summary>
    /// Dedicated Recording menu hotkey (default Alt+Z): opens the right-side Recording &amp; Instant Replay
    /// flyout directly over the active game/monitor, bypassing the full RHI Overlay. Pressing it again closes it.
    /// </summary>
    private void ToggleCaptureFlyout()
    {
        if (IsShuttingDown || !ViewModel.Settings.CaptureEnabled) return;
        var cap = App.Services.GetRequiredService<ICaptureService>();
        if (!cap.IsHelperAvailable) return;
        try
        {
            if (_overlayWindow?.IsCaptureFlyoutOpen == true)
            {
                _overlayWindow.Close(returnToGame: true);
                return;
            }
            if (_overlayWindow?.IsOpen == true)
            {
                _overlayWindow.EnterCaptureFlyout();
                return;
            }
            var fgHwnd = OverlayNative.GetForegroundWindow();
            var fgGame = ForegroundGameResolver.Resolve(ViewModel.AllCards);
            EnsureOverlayWindow().OpenCaptureFlyoutDirect(fgGame, fgHwnd);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ToggleCaptureFlyout] {ex.Message}");
        }
    }

    internal async Task<CaptureSaveResult> ToggleCaptureRecordingAsync()
    {
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (_captureBusy) return new CaptureSaveResult(false, null, 0, 0, false, 0, "busy", L("Capture is busy."));
        _captureBusy = true;
        try
        {
            if (svc.LastStatus.Recording)
            {
                bool wasRegion = _activeRecordingIsRegion;
                _activeRecordingIsRegion = false;
                DismissRegionBorder();
                var stopped = await svc.StopRecordingAsync();
                bool copiedRegion = false;
                if (stopped.Ok && wasRegion && !string.IsNullOrEmpty(stopped.OutputPath))
                {
                    copiedRegion = await CaptureClipboardHelper.CopyFileToClipboardAsync(
                        WinRT.Interop.WindowNative.GetWindowHandle(this), stopped.OutputPath);
                    if (copiedRegion && ViewModel.Settings.CaptureSoundEnabled)
                        CaptureSoundHelper.PlayDing();
                }
                if (stopped.Ok && !wasRegion && ViewModel.Settings.CaptureSoundEnabled)
                    CaptureSoundHelper.PlayRecordingStopped();
                ViewModel.StatusText = stopped.Ok
                    ? (copiedRegion
                        ? L("Saved snipped video ({0:0.0}s) & copied to clipboard → {1}", stopped.DurationSec, Path.GetFileName(stopped.OutputPath ?? ""))
                        : L("Saved recording ({0:0.0}s) → {1}", stopped.DurationSec, Path.GetFileName(stopped.OutputPath ?? "")))
                    : stopped.Error ?? L("Couldn't stop recording.");
                if (stopped.Ok) _detailPanelBuilder.Layout.RefreshClipsCard();
                return stopped;
            }

            _activeRecordingIsRegion = false;
            DismissRegionBorder();
            var (gameName, hwnd) = ResolveCaptureTarget();
            var outPath = CaptureProtocol.BuildOutputPath(ViewModel.Settings.CaptureOutputFolder, gameName, isReplay: false);
            var started = await svc.StartRecordingAsync(outPath, BuildCaptureStartOptions(hwnd));
            if (started.Ok && ViewModel.Settings.CaptureSoundEnabled)
                CaptureSoundHelper.PlayRecordingStarted();
            if (started.Ok)
                ViewModel.StatusText = L("Recording {0}...", gameName);
            else
                NotifyCaptureFailure(started.ErrorCode, started.Error, L("Couldn't start recording."), outPath);
            return started;
        }
        finally { _captureBusy = false; }
    }

    /// <summary>
    /// Opens the ShareX-style drag-box selector and starts recording that exact region (works on Desktop and
    /// over game windows, in SDR or 10-bit HDR10). Pressing again while recording stops and copies the MP4 to clipboard.
    /// </summary>
    internal async Task<CaptureSaveResult> StartRegionRecordingAsync()
    {
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (svc.LastStatus.Recording)
            return await ToggleCaptureRecordingAsync();

        if (_captureBusy) return new CaptureSaveResult(false, null, 0, 0, false, 0, "busy", L("Capture is busy."));
        _captureBusy = true;
        try
        {
            if (_overlayWindow?.IsOpen == true)
                _overlayWindow.Close(returnToGame: false);

            var (gameName, _) = ResolveCaptureTarget();
            var selection = await RegionSelectorOverlay.SelectAsync();
            if (selection == null)
                return new CaptureSaveResult(false, null, 0, 0, false, 0, "cancelled", L("Selection cancelled."));

            // Let DWM finish removing the selector window before capturing the first frame
            await Task.Delay(40);

            var outPath = CaptureProtocol.BuildOutputPath(ViewModel.Settings.CaptureOutputFolder, gameName, isReplay: false, isSnip: true);
            var started = await svc.StartRecordingAsync(outPath, BuildCaptureStartOptions(0, selection));
            if (started.Ok)
            {
                _activeRecordingIsRegion = true;
                DismissRegionBorder();
                _regionBorderOverlay = RegionBorderOverlay.Show(selection.ScreenX, selection.ScreenY, selection.ScreenW, selection.ScreenH);
                ViewModel.StatusText = L("Recording region ({0}×{1}) — press {2} to stop...",
                    selection.CropW, selection.CropH, HotkeyManager.FormatHotkeyDisplay(ViewModel.Settings.CaptureRecordHotkey));
            }
            else
            {
                NotifyCaptureFailure(started.ErrorCode, started.Error, L("Couldn't start region recording."), outPath);
            }
            return started;
        }
        finally { _captureBusy = false; }
    }

    /// <summary>
    /// Freezes the screen immediately (capturing fleeting tooltips/menus/frames in full 16-bit HDR), opens the
    /// ShareX-style region selector on the frozen backdrop, and saves the chosen region as an HDR PNG (or SDR PNG)
    /// to the Screenshots folder + Windows clipboard.
    /// </summary>
    internal async Task<CaptureScreenshotResult> SnipScreenshotAsync(bool closeOverlayFirst = false)
    {
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (_captureBusy) return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "busy", L("Capture is busy."));
        _captureBusy = true;
        bool frozen = false;
        try
        {
            if (closeOverlayFirst && _overlayWindow?.IsOpen == true)
            {
                _overlayWindow.Close(returnToGame: false);
                await Task.Delay(35);
            }

            var (gameName, _) = ResolveCaptureTarget();

            // Freeze all monitors in RHI.Capture BEFORE showing the selector so transient popups/tooltips are preserved
            frozen = await svc.FreezeScreenAsync(ViewModel.Settings.CaptureIncludeCursor);

            var selection = await RegionSelectorOverlay.SelectAsync(freezeScreen: true);
            if (selection == null)
            {
                if (frozen) _ = svc.ClearFrozenScreenAsync();
                return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "cancelled", L("Selection cancelled."));
            }

            bool saveToDisk = ViewModel.Settings.CaptureSaveSnipToDisk;
            var outPath = saveToDisk
                ? CaptureProtocol.BuildScreenshotPath(ViewModel.Settings.CapturePicturesFolder, gameName, ViewModel.Settings.CapturePerGamePicturesFolders, isSnip: true)
                : Path.Combine(Path.GetTempPath(), $"rhi_snip_{Guid.NewGuid():N}.png");
            CaptureScreenshotResult res;
            if (frozen)
            {
                res = await svc.SaveFrozenScreenshotAsync(outPath, BuildCaptureStartOptions(0, selection));
            }
            else
            {
                await Task.Delay(50);
                res = await svc.TakeScreenshotAsync(outPath, BuildCaptureStartOptions(0, selection));
            }
            if (res.Ok && !string.IsNullOrEmpty(res.OutputPath))
            {
                bool copied = await CaptureClipboardHelper.CopyFileToClipboardAsync(
                    WinRT.Interop.WindowNative.GetWindowHandle(this), res.OutputPath, alsoCopyPngBytes: true, includeFileDrop: saveToDisk);
                if (!saveToDisk)
                {
                    try { File.Delete(res.OutputPath); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        CrashReporter.Log($"[MainWindow.Capture] Temporary snip cleanup failed — {ex.Message}");
                    }
                }
                if (!copied)
                {
                    if (saveToDisk) _detailPanelBuilder.Layout.RefreshScreenshotsCard(force: true);
                    ViewModel.StatusText = L("Couldn't copy the screenshot");
                    return res with { Ok = false, ErrorCode = "clipboard_failed", Error = ViewModel.StatusText };
                }
                if (ViewModel.Settings.CaptureSoundEnabled)
                    CaptureSoundHelper.PlayDing();
                if (saveToDisk)
                    _detailPanelBuilder.Layout.RefreshScreenshotsCard(force: true);
                ViewModel.StatusText = saveToDisk
                    ? (res.Hdr
                        ? L("Saved HDR PNG ({0}×{1}) & copied to clipboard → {2}", res.Width, res.Height, Path.GetFileName(res.OutputPath))
                        : L("Saved screenshot ({0}×{1}) & copied to clipboard → {2}", res.Width, res.Height, Path.GetFileName(res.OutputPath)))
                    : (res.Hdr
                        ? L("Copied HDR PNG ({0}×{1}) to clipboard", res.Width, res.Height)
                        : L("Copied screenshot ({0}×{1}) to clipboard", res.Width, res.Height));
            }
            else
            {
                NotifyCaptureFailure(res.ErrorCode, res.Error, L("Couldn't capture screenshot."), outPath);
            }
            return res;
        }
        finally { _captureBusy = false; }
    }

    /// <summary>
    /// Takes an instant full-window (or full-monitor) HDR/SDR PNG screenshot without region selection,
    /// saves it to the Screenshots folder, copies it to the clipboard, and chimes if sound is enabled.
    /// </summary>
    internal async Task<CaptureScreenshotResult> TakeInstantScreenshotAsync()
    {
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (_captureBusy) return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "busy", L("Capture is busy."));
        _captureBusy = true;
        try
        {
            var (gameName, hwnd) = ResolveCaptureTarget();
            var outPath = CaptureProtocol.BuildScreenshotPath(ViewModel.Settings.CapturePicturesFolder, gameName, ViewModel.Settings.CapturePerGamePicturesFolders, isSnip: false);
            var res = await svc.TakeScreenshotAsync(outPath, BuildCaptureStartOptions(hwnd));
            if (res.Ok && !string.IsNullOrEmpty(res.OutputPath))
            {
                if (!await CaptureClipboardHelper.CopyFileToClipboardAsync(
                    WinRT.Interop.WindowNative.GetWindowHandle(this), res.OutputPath, alsoCopyPngBytes: true))
                {
                    _detailPanelBuilder.Layout.RefreshScreenshotsCard(force: true);
                    ViewModel.StatusText = L("Couldn't copy the screenshot");
                    return res with { Ok = false, ErrorCode = "clipboard_failed", Error = ViewModel.StatusText };
                }
                if (ViewModel.Settings.CaptureSoundEnabled)
                    CaptureSoundHelper.PlayDing();
                _detailPanelBuilder.Layout.RefreshScreenshotsCard(force: true);
                ViewModel.StatusText = res.Hdr
                    ? L("Saved HDR PNG ({0}×{1}) & copied to clipboard → {2}", res.Width, res.Height, Path.GetFileName(res.OutputPath))
                    : L("Saved screenshot ({0}×{1}) & copied to clipboard → {2}", res.Width, res.Height, Path.GetFileName(res.OutputPath));
            }
            else
            {
                NotifyCaptureFailure(res.ErrorCode, res.Error, L("Couldn't capture screenshot."), outPath);
            }
            return res;
        }
        finally { _captureBusy = false; }
    }

    private void DismissRegionBorder()
    {
        var b = Interlocked.Exchange(ref _regionBorderOverlay, null);
        b?.Dispose();
    }

    internal async Task<CaptureSaveResult> ToggleCaptureReplayAsync()
    {
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (_captureBusy) return new CaptureSaveResult(false, null, 0, 0, false, 0, "busy", L("Capture is busy."));
        _captureBusy = true;
        try
        {
            if (svc.LastStatus.ReplayArmed)
            {
                _replayManuallyPaused = true;
                var stopped = await svc.StopReplayAsync();
                if (stopped.Ok && ViewModel.Settings.CaptureSoundEnabled)
                    CaptureSoundHelper.PlayOff();
                ViewModel.StatusText = stopped.Ok ? L("Instant Replay stopped.") : stopped.Error ?? L("Couldn't stop replay.");
                return stopped;
            }
            _replayManuallyPaused = false;
            var started = await svc.StartReplayAsync(BuildCaptureStartOptions());
            if (started.Ok && ViewModel.Settings.CaptureSoundEnabled)
                CaptureSoundHelper.PlayDing();
            ViewModel.StatusText = started.Ok ? L("Instant Replay armed.") : started.Error ?? L("Couldn't start replay.");
            return started;
        }
        finally { _captureBusy = false; }
    }

    internal async Task<CaptureSaveResult> SaveCaptureReplayAsync()
    {
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (_captureBusy) return new CaptureSaveResult(false, null, 0, 0, false, 0, "busy", L("Capture is busy."));
        _captureBusy = true;
        try
        {
            var (gameName, _) = ResolveCaptureTarget();
            var outPath = CaptureProtocol.BuildOutputPath(ViewModel.Settings.CaptureOutputFolder, gameName, isReplay: true);
            var saved = await svc.SaveReplayAsync(outPath);
            if (saved.Ok && ViewModel.Settings.CaptureSoundEnabled)
                CaptureSoundHelper.PlayDing();
            if (saved.Ok)
            {
                ViewModel.StatusText = L("Saved replay ({0:0.0}s) → {1}", saved.DurationSec, Path.GetFileName(saved.OutputPath ?? ""));
                _detailPanelBuilder.Layout.RefreshClipsCard();
            }
            else
            {
                NotifyCaptureFailure(saved.ErrorCode, saved.Error, L("Couldn't save replay."), outPath);
            }
            return saved;
        }
        finally { _captureBusy = false; }
    }

    /// <summary>
    /// Surfaces capture failures (especially folder-access / Controlled folder access errors) on screen so
    /// recording or screenshot failures never go unnoticed when triggered by hotkeys or the region selector.
    /// </summary>
    private void NotifyCaptureFailure(string? errorCode, string? error, string fallback, string? outputPath = null)
    {
        var msg = string.IsNullOrWhiteSpace(error) ? fallback : error;
        bool isIo = string.Equals(errorCode, "io_error", StringComparison.OrdinalIgnoreCase);
        if (isIo && !string.IsNullOrEmpty(outputPath) && !msg.Contains("Controlled folder access", StringComparison.OrdinalIgnoreCase))
        {
            var folder = Path.GetDirectoryName(outputPath) ?? outputPath;
            msg = L("Couldn't save to {0} ({1}). Windows Controlled folder access may be blocking RHI — allow RHI.exe and RHI.Capture.exe in Windows Security (Ransomware protection), or choose a different folder in Settings → Capture & Replay.", folder, msg);
        }

        ViewModel.StatusText = msg;
        ShowStatusBarMessage(msg, TimeSpan.FromSeconds(12));

        if (!isIo) return;

        var title = L("Couldn't save capture");
        TrayIconService.ShowNotification(title, msg, isWarning: true);

        // If RHI is currently visible (not hidden in tray or behind a fullscreen game), also show a dialog
        // with a quick jump to Capture Settings so the user can pick another folder right away.
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        bool isForeground = hwnd != IntPtr.Zero && OverlayNative.GetForegroundWindow() == hwnd;
        if (isForeground && Content?.XamlRoot != null)
        {
            ShowCaptureIoErrorDialogAsync(title, msg).SafeFireAndForget("MainWindow.Capture.IoErrorDialog");
        }
    }

    private async Task ShowCaptureIoErrorDialogAsync(string title, string message)
    {
        if (Content?.XamlRoot is not { } xamlRoot) return;
        var dlg = new Microsoft.UI.Xaml.Controls.ContentDialog
        {
            Title = title,
            Content = new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = message,
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                MaxWidth = 460,
            },
            PrimaryButtonText = L("Open Capture Settings"),
            CloseButtonText = L("OK"),
            DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
            RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Dark,
        };
        if (await DialogService.ShowSafeAsync(dlg) == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary)
            OpenSettingsSection("Capture");
    }

    private (string GameName, long Hwnd) ResolveCaptureTarget()
    {
        var target = ViewModel.Settings.CaptureTarget;
        var fg = ForegroundGameResolver.Resolve(ViewModel.AllCards);
        var game = fg?.Card?.GameName;
        if (game == null && ViewModel.SelectedGame is { IsRunning: true, IsSuspended: false } selected)
            game = selected.GameName;
        if (game == null)
        {
            // The capture flyout can take focus. Only infer a game when unambiguous.
            var running = ViewModel.AllCards.Where(c => c.IsRunning && !c.IsSuspended).Take(2).ToArray();
            if (running.Length == 1) game = running[0].GameName;
        }
        return CaptureProtocol.ResolveTarget(target, game, fg?.Card != null ? fg.Hwnd.ToInt64() : 0);
    }

    private void UpdateCaptureAutoArmTimer()
    {
        var st = ViewModel.Settings;
        bool need = st.CaptureEnabled && st.CaptureReplayEnabled && st.CaptureReplayOnlyInGame && !IsShuttingDown;
        if (!need)
        {
            _captureAutoArmTimer?.Stop();
            _autoArmedGamePid = 0;
            _autoArmedGameName = null;
            _replayManuallyPaused = false;
            return;
        }
        if (_captureAutoArmTimer == null && DispatcherQueue != null)
        {
            _captureAutoArmTimer = DispatcherQueue.CreateTimer();
            _captureAutoArmTimer.Interval = TimeSpan.FromSeconds(3);
            _captureAutoArmTimer.IsRepeating = true;
            _captureAutoArmTimer.Tick += (_, _) => OnGameRunningStateChanged();
        }
        if (_captureAutoArmTimer != null && !_captureAutoArmTimer.IsRunning)
            _captureAutoArmTimer.Start();
    }

    private static bool IsPidRunning(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    internal void OnGameRunningStateChanged()
    {
        var st = ViewModel.Settings;
        if (!st.CaptureEnabled || !st.CaptureReplayEnabled || !st.CaptureReplayOnlyInGame) return;
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (!svc.IsHelperAvailable) return;

        bool rhiRunning = ViewModel.AllCards.Any(c => c.IsRunning && !c.IsSuspended);
        if (_autoArmedGamePid > 0 && !IsPidRunning(_autoArmedGamePid))
        {
            CrashReporter.Log($"[MainWindow.Capture] Detected game '{_autoArmedGameName}' (PID {_autoArmedGamePid}) exited");
            _autoArmedGamePid = 0;
            _autoArmedGameName = null;
        }
        if (!rhiRunning && _autoArmedGamePid == 0)
        {
            var fg = ForegroundGameResolver.Resolve(ViewModel.AllCards);
            if (fg?.Card != null && fg.ProcessId > 0)
            {
                _autoArmedGamePid = fg.ProcessId;
                _autoArmedGameName = fg.Card.GameName;
                CrashReporter.Log($"[MainWindow.Capture] Detected foreground library game '{_autoArmedGameName}' (PID {_autoArmedGamePid})");
            }
        }

        bool anyRunning = rhiRunning || _autoArmedGamePid > 0;
        if (!anyRunning)
            _replayManuallyPaused = false;
        if (anyRunning && !svc.LastStatus.ReplayArmed && !_replayManuallyPaused)
        {
            _ = Task.Run(async () =>
            {
                var res = await svc.StartReplayAsync(BuildCaptureStartOptions()).ConfigureAwait(false);
                if (!res.Ok) CrashReporter.Log($"[MainWindow.Capture] Auto-arm Replay failed — {res.Error}");
            });
        }
        else if (!anyRunning && svc.LastStatus.ReplayArmed)
        {
            _ = svc.StopReplayAsync();
        }
    }

    /// <summary>
    /// Debounced restart of an already-armed Instant Replay after capture settings change (in Settings or the
    /// in-game Recording flyout). Coalesces rapid dropdown changes into a single Stop → Start.
    /// </summary>
    internal void ScheduleCaptureReplayRestart()
    {
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (!svc.LastStatus.ReplayArmed || svc.LastStatus.Recording || !ViewModel.Settings.CaptureEnabled) return;

        _replayRestartCts?.Cancel();
        _replayRestartCts?.Dispose();
        var cts = new CancellationTokenSource();
        _replayRestartCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500, token).ConfigureAwait(false);
                if (token.IsCancellationRequested || IsShuttingDown) return;
                if (!svc.LastStatus.ReplayArmed || svc.LastStatus.Recording) return;
                CrashReporter.Log("[MainWindow.Capture] Restarting Instant Replay to apply updated settings");
                await svc.StopReplayAsync(token).ConfigureAwait(false);
                if (token.IsCancellationRequested || IsShuttingDown) return;
                var res = await svc.StartReplayAsync(BuildCaptureStartOptions(), token).ConfigureAwait(false);
                if (!res.Ok) CrashReporter.Log($"[MainWindow.Capture] Replay restart failed — {res.Error}");
                DispatcherQueue?.TryEnqueue(() => _overlayWindow?.RefreshCaptureStatus());
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { CrashReporter.Log($"[MainWindow.Capture] Replay restart error — {ex.Message}"); }
        }, token);
    }

    private void OnCaptureStateChanged(CaptureStatus status)
    {
        if (IsShuttingDown) return;
        UpdateCaptureIndicator(status);
    }

    private readonly object _captureIndicatorLock = new();

    internal void UpdateCaptureIndicator(CaptureStatus? status = null)
    {
        if (IsShuttingDown) return;
        var st = ViewModel.Settings;
        var s = status ?? App.Services.GetRequiredService<ICaptureService>().LastStatus;
        bool showGreen = st.CaptureEnabled && st.CaptureReplayIndicator && s.ReplayArmed;
        bool showRed = st.CaptureEnabled && st.CaptureRecordIndicator && s.Recording;
        if (!showGreen && !showRed)
        {
            _captureIndicator?.Update(false, false, st.CaptureIndicatorCorner);
            return;
        }
        CaptureIndicatorOverlay ind;
        lock (_captureIndicatorLock)
            ind = _captureIndicator ??= new CaptureIndicatorOverlay();
        var fg = ForegroundGameResolver.Resolve(ViewModel.AllCards);
        var targetHwnd = fg?.Hwnd ?? OverlayNative.GetForegroundWindow();
        ind.Update(showGreen, showRed, st.CaptureIndicatorCorner, targetHwnd);
    }

    private void ShutdownCapture()
    {
        DismissRegionBorder();
        var ind = Interlocked.Exchange(ref _captureIndicator, null);
        ind?.Dispose();
        try
        {
            var svc = App.Services.GetRequiredService<ICaptureService>();
            if (_captureStateHooked)
            {
                _captureStateHooked = false;
                svc.StateChanged -= OnCaptureStateChanged;
            }
            if (svc.IsHelperRunning) svc.Dispose();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ShutdownCapture] {ex.Message}");
        }
    }
}
