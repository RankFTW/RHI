// ICaptureService.cs — manages RHI.Capture.exe for SDR / 10-bit HDR10 gameplay recording and Instant Replay.

namespace RenoDXCommander.Services;

public interface ICaptureService : IDisposable
{
    /// <summary>True when RHI.Capture.exe is present beside RHI.exe.</summary>
    bool IsHelperAvailable { get; }

    /// <summary>True while a live RHI.Capture.exe process is running.</summary>
    bool IsHelperRunning { get; }

    /// <summary>Cached capabilities from the last successful probe (null until probed).</summary>
    CaptureCapabilities? Capabilities { get; }

    /// <summary>Last known capture status.</summary>
    CaptureStatus LastStatus { get; }

    /// <summary>Raised whenever recording or Instant Replay state changes.</summary>
    event Action<CaptureStatus>? StateChanged;

    Task<CaptureCapabilities?> ProbeCapabilitiesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CaptureAudioDevice>> GetMicrophonesAsync(CancellationToken ct = default);
    Task<CaptureStatus?> RefreshStatusAsync(CancellationToken ct = default);

    Task<CaptureSaveResult> StartRecordingAsync(string outputPath, CaptureStartOptions options, CancellationToken ct = default);
    Task<CaptureSaveResult> StopRecordingAsync(CancellationToken ct = default);

    Task<CaptureSaveResult> StartReplayAsync(CaptureStartOptions options, CancellationToken ct = default);
    Task<CaptureSaveResult> StopReplayAsync(CancellationToken ct = default);
    Task<CaptureSaveResult> SaveReplayAsync(string outputPath, CancellationToken ct = default);

    Task<CaptureScreenshotResult> TakeScreenshotAsync(string outputPath, CaptureStartOptions options, CancellationToken ct = default);
    Task<bool> FreezeScreenAsync(bool includeCursor = false, CancellationToken ct = default);
    Task<CaptureScreenshotResult> SaveFrozenScreenshotAsync(string outputPath, CaptureStartOptions options, CancellationToken ct = default);
    Task ClearFrozenScreenAsync(CancellationToken ct = default);

    Task ShutdownAsync();
}
