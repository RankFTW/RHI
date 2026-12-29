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

    internal bool CaptureRecordHotkeyActive => _overlayHotkey?.IsCaptureRecordRegistered == true;
    internal bool CaptureReplaySaveHotkeyActive => _overlayHotkey?.IsCaptureReplaySaveRegistered == true;

    internal CaptureStartOptions BuildCaptureStartOptions(long hwnd = 0)
    {
        var st = ViewModel.Settings;
        int estMb = CaptureProtocol.EstimateReplayRamMb(st.CaptureReplaySeconds, st.CaptureBitrateMbps);
        return new CaptureStartOptions(
            Hwnd: hwnd,
            MonitorIndex: 0,
            Codec: st.CaptureCodec,
            HdrMode: st.CaptureHdrMode,
            Fps: st.CaptureFps,
            MaxHeight: st.CaptureMaxHeight,
            BitrateMbps: st.CaptureBitrateMbps,
            IncludeCursor: st.CaptureIncludeCursor,
            CaptureAudio: st.CaptureAudioEnabled,
            CaptureMic: st.CaptureMicEnabled,
            MicDeviceId: st.CaptureMicDeviceId,
            SeparateMicTrack: st.CaptureSeparateMicTrack,
            ReplaySeconds: st.CaptureReplaySeconds,
            MaxMemoryMb: Math.Clamp(Math.Max(estMb + 128, 512), 256, 4096));
    }

    /// <summary>Registers/unregisters global capture hotkeys and arms/disarms Instant Replay when always-on.</summary>
    internal void ApplyCaptureSettings()
    {
        if (_overlayHotkey == null || IsShuttingDown) return;
        var st = ViewModel.Settings;
        if (!st.CaptureEnabled)
        {
            _overlayHotkey.UnregisterCaptureRecord();
            _overlayHotkey.UnregisterCaptureReplaySave();
            var cap = App.Services.GetRequiredService<ICaptureService>();
            if (cap.IsHelperRunning)
                _ = cap.ShutdownAsync();
            return;
        }

        _overlayHotkey.RegisterCaptureRecord(st.CaptureRecordHotkey, () =>
            ToggleCaptureRecordingAsync().SafeFireAndForget("MainWindow.CaptureRecordHotkey"));
        _overlayHotkey.RegisterCaptureReplaySave(st.CaptureReplaySaveHotkey, () =>
            SaveCaptureReplayAsync().SafeFireAndForget("MainWindow.CaptureReplayHotkey"));

        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (st.CaptureReplayEnabled && !st.CaptureReplayOnlyInGame && svc.IsHelperAvailable && !svc.LastStatus.ReplayArmed)
        {
            _ = Task.Run(async () =>
            {
                var res = await svc.StartReplayAsync(BuildCaptureStartOptions()).ConfigureAwait(false);
                if (!res.Ok) CrashReporter.Log($"[MainWindow.ApplyCaptureSettings] StartReplay failed — {res.Error}");
            });
        }
        else if (!st.CaptureReplayEnabled && svc.LastStatus.ReplayArmed)
        {
            _ = svc.StopReplayAsync();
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
                var stopped = await svc.StopRecordingAsync();
                ViewModel.StatusText = stopped.Ok
                    ? L("Saved recording ({0:0.0}s) → {1}", stopped.DurationSec, Path.GetFileName(stopped.OutputPath ?? ""))
                    : stopped.Error ?? L("Couldn't stop recording.");
                if (stopped.Ok) _detailPanelBuilder.Layout.RefreshClipsCard();
                return stopped;
            }

            var (gameName, hwnd) = ResolveCaptureTarget();
            var outPath = CaptureProtocol.BuildOutputPath(ViewModel.Settings.CaptureOutputFolder, gameName, isReplay: false);
            var started = await svc.StartRecordingAsync(outPath, BuildCaptureStartOptions(hwnd));
            ViewModel.StatusText = started.Ok
                ? L("Recording {0}...", gameName)
                : started.Error ?? L("Couldn't start recording.");
            return started;
        }
        finally { _captureBusy = false; }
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
                var stopped = await svc.StopReplayAsync();
                ViewModel.StatusText = stopped.Ok ? L("Instant Replay stopped.") : stopped.Error ?? L("Couldn't stop replay.");
                return stopped;
            }
            var started = await svc.StartReplayAsync(BuildCaptureStartOptions());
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
            ViewModel.StatusText = saved.Ok
                ? L("Saved replay ({0:0.0}s) → {1}", saved.DurationSec, Path.GetFileName(saved.OutputPath ?? ""))
                : saved.Error ?? L("Couldn't save replay.");
            if (saved.Ok) _detailPanelBuilder.Layout.RefreshClipsCard();
            return saved;
        }
        finally { _captureBusy = false; }
    }

    private (string GameName, long Hwnd) ResolveCaptureTarget()
    {
        var fg = ForegroundGameResolver.Resolve(ViewModel.AllCards);
        if (fg?.Card != null) return (fg.Card.GameName, fg.Hwnd.ToInt64());
        if (ViewModel.SelectedGame is { IsRunning: true } running)
            return (running.GameName, 0);
        return ("Desktop", 0);
    }

    internal void OnGameRunningStateChanged()
    {
        var st = ViewModel.Settings;
        if (!st.CaptureEnabled || !st.CaptureReplayEnabled || !st.CaptureReplayOnlyInGame) return;
        var svc = App.Services.GetRequiredService<ICaptureService>();
        if (!svc.IsHelperAvailable) return;
        bool anyRunning = ViewModel.AllCards.Any(c => c.IsRunning && !c.IsSuspended);
        if (anyRunning && !svc.LastStatus.ReplayArmed)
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

    private void ShutdownCapture()
    {
        try
        {
            var svc = App.Services.GetRequiredService<ICaptureService>();
            if (svc.IsHelperRunning) svc.Dispose();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[MainWindow.ShutdownCapture] {ex.Message}");
        }
    }
}
