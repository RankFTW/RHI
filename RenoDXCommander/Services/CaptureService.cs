// CaptureService.cs — lifecycle and named-pipe JSON client for RHI.Capture.exe.
// Launches the native C++ helper on demand, passes --pipe and --parent-pid, serializes pipe
// requests, and cleanly shuts down the helper when RHI exits.

using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public sealed class CaptureService : ICaptureService
{
    private const int ConnectTimeoutMs = 3000;
    private const int StartupWaitMs = 5000;

    private readonly SemaphoreSlim _pipeLock = new(1, 1);
    private readonly string _pipeName;
    private readonly string _helperPath;
    private Process? _helperProcess;
    private bool _disposed;

    public CaptureCapabilities? Capabilities { get; private set; }
    public CaptureStatus LastStatus { get; private set; } = new(false, false, null, 0, 0, 0, false, null, 0, 0);
    public event Action<CaptureStatus>? StateChanged;

    public CaptureService()
        : this(
            Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, CaptureProtocol.HelperExeName),
            CaptureProtocol.PipeNameForCurrentUser())
    { }

    internal CaptureService(string helperPath, string pipeName)
    {
        _helperPath = helperPath;
        _pipeName = pipeName;
    }

    public bool IsHelperAvailable => File.Exists(_helperPath);

    public bool IsHelperRunning
    {
        get
        {
            var p = _helperProcess;
            if (p == null) return false;
            try { return !p.HasExited; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public async Task<CaptureCapabilities?> ProbeCapabilitiesAsync(CancellationToken ct = default)
    {
        var reply = await SendCommandAsync("capabilities", null, autoLaunch: true, ct).ConfigureAwait(false);
        if (reply == null || !IsOk(reply)) return Capabilities;

        var codecs = new List<string>();
        if (reply["codecs"] is JsonArray arr)
            foreach (var item in arr)
                if (item?.GetValue<string>() is { Length: > 0 } c) codecs.Add(c);

        Capabilities = new CaptureCapabilities(
            GpuVendor: reply["gpuVendor"]?.GetValue<string>() ?? "Unknown",
            GpuName: reply["gpuName"]?.GetValue<string>() ?? "",
            Codecs: codecs,
            Hdr10Supported: reply["hdr10Supported"]?.GetValue<bool>() ?? false,
            Av1Hdr10Supported: reply["av1Hdr10Supported"]?.GetValue<bool>() ?? false,
            WgcBorderlessSupported: reply["wgcBorderlessSupported"]?.GetValue<bool>() ?? false);
        return Capabilities;
    }

    public async Task<IReadOnlyList<CaptureAudioDevice>> GetMicrophonesAsync(CancellationToken ct = default)
    {
        var reply = await SendCommandAsync("audio-devices", null, autoLaunch: true, ct).ConfigureAwait(false);
        var result = new List<CaptureAudioDevice>();
        if (reply == null || !IsOk(reply) || reply["microphones"] is not JsonArray arr) return result;
        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var id = obj["id"]?.GetValue<string>() ?? "";
            var name = obj["name"]?.GetValue<string>() ?? "";
            bool isDef = obj["isDefault"]?.GetValue<bool>() ?? false;
            if (id.Length > 0 && name.Length > 0)
                result.Add(new CaptureAudioDevice(id, name, isDef));
        }
        return result;
    }

    public async Task<CaptureStatus?> RefreshStatusAsync(CancellationToken ct = default)
    {
        if (!IsHelperRunning)
        {
            UpdateStatus(new CaptureStatus(false, false, null, 0, 0, 0, false, null, 0, 0));
            return LastStatus;
        }
        var reply = await SendCommandAsync("status", null, autoLaunch: false, ct).ConfigureAwait(false);
        if (reply == null || !IsOk(reply)) return null;
        var st = ParseStatus(reply);
        UpdateStatus(st);
        return st;
    }

    private async Task<CaptureStartOptions> ResolvePresetAsync(CaptureStartOptions options, CancellationToken ct)
    {
        if (options.Preset == CapturePresets.Custom) return options;
        var caps = Capabilities ?? await ProbeCapabilitiesAsync(ct).ConfigureAwait(false);
        var resolved = CapturePresets.ResolveEncoder(options, caps);
        if (resolved != options)
            CrashReporter.Log($"[CaptureService.ResolvePreset] {options.Preset} using {resolved.Codec}/{resolved.HdrMode} on {caps?.GpuName}");
        return resolved;
    }

    public async Task<CaptureSaveResult> StartRecordingAsync(string outputPath, CaptureStartOptions options, CancellationToken ct = default)
    {
        if (!IsHelperAvailable)
            return Fail("helper_missing", L("RHI.Capture.exe isn't installed next to RHI.exe yet."));

        try
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[CaptureService.StartRecording] Folder error for '{outputPath}' — {ex.Message}");
            return Fail("io_error", FormatFolderAccessError(outputPath, ex.Message, isScreenshot: false));
        }

        options = await ResolvePresetAsync(options, ct).ConfigureAwait(false);
        var reply = await SendCommandAsync("start-record", obj =>
        {
            obj["outputPath"] = outputPath;
            WriteStartOptions(obj, options);
        }, autoLaunch: true, ct).ConfigureAwait(false);

        if (reply == null) return Fail("pipe_error", L("Couldn't connect to RHI.Capture."));
        if (!IsOk(reply))
        {
            var err = FailFromReply(reply);
            CrashReporter.Log($"[CaptureService.StartRecording] Failed ({err.ErrorCode}) — {err.Error} (codec={options.Codec}, hdr={options.HdrMode})");
            return err;
        }

        var st = LastStatus with
        {
            Recording = true,
            RecordingPath = reply["outputPath"]?.GetValue<string>() ?? outputPath,
            RecordingSeconds = 0,
            HdrActive = reply["hdrActive"]?.GetValue<bool>() ?? false,
            ActiveCodec = reply["activeCodec"]?.GetValue<string>() ?? options.Codec,
        };
        UpdateStatus(st);
        var source = ParseCaptureSource(reply);
        CrashReporter.Log($"[CaptureService.StartRecording] Recording → '{st.RecordingPath}' (codec={st.ActiveCodec}, hdr={st.HdrActive}, {FormatCaptureSource(options, source)})");
        return new CaptureSaveResult(true, st.RecordingPath, 0, 0, st.HdrActive, 0, null, null)
        {
            Performance = source.Count == 0 ? null : source,
        };
    }

    public async Task<CaptureSaveResult> StopRecordingAsync(CancellationToken ct = default)
    {
        if (!IsHelperRunning) return Fail("not_active", L("Not currently recording."));
        var reply = await SendCommandAsync("stop-record", null, autoLaunch: false, ct).ConfigureAwait(false);
        if (reply == null) return Fail("pipe_error", L("Couldn't reach RHI.Capture."));
        if (!IsOk(reply)) return FailFromReply(reply);

        var res = ParseSaveResult(reply);
        UpdateStatus(LastStatus with { Recording = false, RecordingPath = null, RecordingSeconds = 0 });
        CrashReporter.Log($"[CaptureService.StopRecording] Saved '{res.OutputPath}' ({res.DurationSec:F1}s, {res.SizeBytes / (1024.0 * 1024.0):F1} MB, hdr={res.Hdr}){FormatPerformance(res)}");
        return res;
    }

    public async Task<CaptureSaveResult> StartReplayAsync(CaptureStartOptions options, CancellationToken ct = default)
    {
        if (!IsHelperAvailable)
            return Fail("helper_missing", L("RHI.Capture.exe isn't installed next to RHI.exe yet."));

        options = await ResolvePresetAsync(options, ct).ConfigureAwait(false);
        var reply = await SendCommandAsync("start-replay", obj =>
        {
            WriteStartOptions(obj, options);
            obj["replaySeconds"] = Math.Clamp(options.ReplaySeconds, 15, 300);
            obj["maxMemoryMb"] = Math.Clamp(options.MaxMemoryMb, 128, 4096);
        }, autoLaunch: true, ct).ConfigureAwait(false);

        if (reply == null) return Fail("pipe_error", L("Couldn't connect to RHI.Capture."));
        if (!IsOk(reply))
        {
            var err = FailFromReply(reply);
            CrashReporter.Log($"[CaptureService.StartReplay] Failed ({err.ErrorCode}) — {err.Error} (codec={options.Codec}, hdr={options.HdrMode})");
            return err;
        }

        var st = LastStatus with
        {
            ReplayArmed = true,
            HdrActive = reply["hdrActive"]?.GetValue<bool>() ?? false,
            ActiveCodec = reply["activeCodec"]?.GetValue<string>() ?? options.Codec,
        };
        UpdateStatus(st);
        var source = ParseCaptureSource(reply);
        CrashReporter.Log($"[CaptureService.StartReplay] Instant Replay armed ({options.ReplaySeconds}s, codec={st.ActiveCodec}, hdr={st.HdrActive}, {FormatCaptureSource(options, source)})");
        return new CaptureSaveResult(true, null, 0, 0, st.HdrActive, 0, null, null)
        {
            Performance = source.Count == 0 ? null : source,
        };
    }

    public async Task<CaptureSaveResult> StopReplayAsync(CancellationToken ct = default)
    {
        if (!IsHelperRunning) return Fail("not_active", L("Instant Replay isn't running."));
        var reply = await SendCommandAsync("stop-replay", null, autoLaunch: false, ct).ConfigureAwait(false);
        if (reply == null) return Fail("pipe_error", L("Couldn't reach RHI.Capture."));
        if (!IsOk(reply)) return FailFromReply(reply);

        UpdateStatus(LastStatus with { ReplayArmed = false, ReplayBufferedSeconds = 0, ReplayMemoryBytes = 0 });
        var res = ParseSaveResult(reply);
        CrashReporter.Log($"[CaptureService.StopReplay] Instant Replay stopped{FormatPerformance(res)}");
        return res;
    }

    public async Task<CaptureSaveResult> SaveReplayAsync(string outputPath, CancellationToken ct = default)
    {
        if (!IsHelperRunning || !LastStatus.ReplayArmed)
        {
            CrashReporter.Log("[CaptureService.SaveReplay] Ignored — Instant Replay isn't armed");
            return Fail("not_active", L("Instant Replay isn't running."));
        }
        try
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[CaptureService.SaveReplay] Folder error for '{outputPath}' — {ex.Message}");
            return Fail("io_error", FormatFolderAccessError(outputPath, ex.Message, isScreenshot: false));
        }

        var reply = await SendCommandAsync("save-replay", obj => obj["outputPath"] = outputPath, autoLaunch: false, ct).ConfigureAwait(false);
        if (reply == null) return Fail("pipe_error", L("Couldn't reach RHI.Capture."));
        if (!IsOk(reply))
        {
            var err = FailFromReply(reply);
            CrashReporter.Log($"[CaptureService.SaveReplay] Failed ({err.ErrorCode}) — {err.Error}");
            return err;
        }

        var res = ParseSaveResult(reply);
        CrashReporter.Log($"[CaptureService.SaveReplay] Saved '{res.OutputPath}' ({res.DurationSec:F1}s, {res.SizeBytes / (1024.0 * 1024.0):F1} MB, hdr={res.Hdr}){FormatPerformance(res)}");
        return res;
    }

    public async Task<CaptureScreenshotResult> TakeScreenshotAsync(string outputPath, CaptureStartOptions options, CancellationToken ct = default)
    {
        if (!IsHelperAvailable)
            return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "helper_missing", L("RHI.Capture.exe isn't installed next to RHI.exe yet."));

        try
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[CaptureService.TakeScreenshot] Folder error for '{outputPath}' — {ex.Message}");
            return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "io_error", FormatFolderAccessError(outputPath, ex.Message, isScreenshot: true));
        }

        var reply = await SendCommandAsync("screenshot", obj =>
        {
            obj["outputPath"] = outputPath;
            obj["hwnd"] = options.Hwnd;
            obj["monitorIndex"] = options.MonitorIndex;
            obj["hdrMode"] = CaptureProtocol.NormalizeHdrMode(options.HdrMode);
            obj["includeCursor"] = options.IncludeCursor;
            if (options.CropW > 0 && options.CropH > 0)
            {
                obj["cropX"] = options.CropX;
                obj["cropY"] = options.CropY;
                obj["cropW"] = options.CropW;
                obj["cropH"] = options.CropH;
            }
        }, autoLaunch: true, ct).ConfigureAwait(false);

        if (reply == null)
            return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "pipe_error", L("Couldn't connect to RHI.Capture."));
        if (!IsOk(reply))
        {
            var code = reply["code"]?.GetValue<string>() ?? "internal_error";
            var msg = reply["error"]?.GetValue<string>() ?? L("Screenshot failed.");
            CrashReporter.Log($"[CaptureService.TakeScreenshot] Failed ({code}) — {msg}");
            return new CaptureScreenshotResult(false, null, 0, 0, 0, false, code, msg);
        }

        var res = new CaptureScreenshotResult(
            Ok: true,
            OutputPath: reply["outputPath"]?.GetValue<string>() ?? outputPath,
            Width: reply["width"]?.GetValue<int>() ?? 0,
            Height: reply["height"]?.GetValue<int>() ?? 0,
            SizeBytes: reply["sizeBytes"]?.GetValue<long>() ?? 0,
            Hdr: reply["hdr"]?.GetValue<bool>() ?? false,
            ErrorCode: null,
            Error: null);
        CrashReporter.Log($"[CaptureService.TakeScreenshot] Saved '{res.OutputPath}' ({res.Width}x{res.Height}, {res.SizeBytes / 1024.0:F0} KB, hdr={res.Hdr})");
        return res;
    }

    public async Task<bool> FreezeScreenAsync(bool includeCursor = false, CancellationToken ct = default)
    {
        if (!IsHelperAvailable) return false;
        var reply = await SendCommandAsync("freeze-screen", obj => obj["includeCursor"] = includeCursor, autoLaunch: true, ct).ConfigureAwait(false);
        return reply != null && IsOk(reply);
    }

    public async Task<CaptureScreenshotResult> SaveFrozenScreenshotAsync(string outputPath, CaptureStartOptions options, CancellationToken ct = default)
    {
        if (!IsHelperAvailable)
            return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "helper_missing", L("RHI.Capture.exe isn't installed next to RHI.exe yet."));

        try
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[CaptureService.SaveFrozenScreenshot] Folder error for '{outputPath}' — {ex.Message}");
            return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "io_error", FormatFolderAccessError(outputPath, ex.Message, isScreenshot: true));
        }

        var reply = await SendCommandAsync("save-frozen", obj =>
        {
            obj["outputPath"] = outputPath;
            obj["monitorIndex"] = options.MonitorIndex;
            obj["hdrMode"] = CaptureProtocol.NormalizeHdrMode(options.HdrMode);
            if (options.CropW > 0 && options.CropH > 0)
            {
                obj["cropX"] = options.CropX;
                obj["cropY"] = options.CropY;
                obj["cropW"] = options.CropW;
                obj["cropH"] = options.CropH;
            }
        }, autoLaunch: false, ct).ConfigureAwait(false);

        if (reply == null)
            return new CaptureScreenshotResult(false, null, 0, 0, 0, false, "pipe_error", L("Couldn't connect to RHI.Capture."));
        if (!IsOk(reply))
            return new CaptureScreenshotResult(false, null, 0, 0, 0, false,
                reply["code"]?.GetValue<string>() ?? "internal_error",
                reply["error"]?.GetValue<string>() ?? L("Screenshot failed."));

        var res = new CaptureScreenshotResult(
            Ok: true,
            OutputPath: reply["outputPath"]?.GetValue<string>() ?? outputPath,
            Width: reply["width"]?.GetValue<int>() ?? 0,
            Height: reply["height"]?.GetValue<int>() ?? 0,
            SizeBytes: reply["sizeBytes"]?.GetValue<long>() ?? 0,
            Hdr: reply["hdr"]?.GetValue<bool>() ?? false,
            ErrorCode: null,
            Error: null);
        CrashReporter.Log($"[CaptureService.SaveFrozenScreenshot] Saved '{res.OutputPath}' ({res.Width}x{res.Height}, {res.SizeBytes / 1024.0:F0} KB, hdr={res.Hdr})");
        return res;
    }

    public async Task ClearFrozenScreenAsync(CancellationToken ct = default)
    {
        if (!IsHelperRunning) return;
        await SendCommandAsync("clear-frozen", null, autoLaunch: false, ct).ConfigureAwait(false);
    }

    public async Task ShutdownAsync()
    {
        if (!IsHelperRunning) return;
        try
        {
            using var cts = new CancellationTokenSource(2000);
            await SendCommandAsync("quit", null, autoLaunch: false, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) { CrashReporter.Log($"[CaptureService.Shutdown] quit failed — {ex.Message}"); }

        var proc = _helperProcess;
        _helperProcess = null;
        if (proc != null)
        {
            try
            {
                if (!proc.HasExited && !proc.WaitForExit(1500))
                    proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex) { CrashReporter.Log($"[CaptureService.Shutdown] process stop — {ex.Message}"); }
            finally { proc.Dispose(); }
        }
        UpdateStatus(new CaptureStatus(false, false, null, 0, 0, 0, false, null, 0, 0));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { ShutdownAsync().GetAwaiter().GetResult(); }
        catch { /* shutting down */ }
        _pipeLock.Dispose();
    }

    // ── Pipe transport ────────────────────────────────────────────────────────

    private async Task<JsonObject?> SendCommandAsync(string cmd, Action<JsonObject>? populate, bool autoLaunch, CancellationToken ct)
    {
        await _pipeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (autoLaunch && !await EnsureHelperRunningAsync(ct).ConfigureAwait(false))
                return null;

            var payload = CaptureProtocol.SerializeRequest(cmd, populate);
            using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(ConnectTimeoutMs);
            await pipe.ConnectAsync(connectCts.Token).ConfigureAwait(false);

            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            using var writer = new StreamWriter(pipe, utf8NoBom, 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            using var reader = new StreamReader(pipe, utf8NoBom, false, 4096, leaveOpen: true);

            await writer.WriteLineAsync(payload.AsMemory(), ct).ConfigureAwait(false);
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(line)) return null;
            return JsonNode.Parse(line) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or JsonException)
        {
            CrashReporter.Log($"[CaptureService.SendCommand] '{cmd}' failed — {ex.Message}");
            return null;
        }
        finally
        {
            _pipeLock.Release();
        }
    }

    private async Task<bool> EnsureHelperRunningAsync(CancellationToken ct)
    {
        if (IsHelperRunning) return true;
        if (!IsHelperAvailable) return false;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _helperPath,
                Arguments = $"--pipe \"{_pipeName}\" --parent-pid {Environment.ProcessId}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(_helperPath) ?? "",
            };
            _helperProcess?.Dispose();
            _helperProcess = Process.Start(psi);
            if (_helperProcess == null) return false;
            CrashReporter.Log($"[CaptureService] Launched '{_helperPath}' (PID {_helperProcess.Id})");
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[CaptureService] Failed to launch '{_helperPath}' — {ex.Message}");
            return false;
        }

        // Wait until the pipe accepts connections
        var deadline = Environment.TickCount64 + StartupWaitMs;
        while (Environment.TickCount64 < deadline && !ct.IsCancellationRequested)
        {
            if (!IsHelperRunning) return false;
            try
            {
                using var probe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await probe.ConnectAsync(250, ct).ConfigureAwait(false);
                return true;
            }
            catch (TimeoutException) { }
            catch (IOException) { await Task.Delay(100, ct).ConfigureAwait(false); }
        }
        return false;
    }

    internal static void WriteStartOptions(JsonObject obj, CaptureStartOptions o)
    {
        obj["hwnd"] = o.Hwnd;
        obj["monitorIndex"] = o.MonitorIndex;
        obj["codec"] = CaptureProtocol.NormalizeCodec(o.Codec);
        obj["captureMethod"] = CaptureProtocol.NormalizeMethod(o.CaptureMethod);
        obj["hdrMode"] = CaptureProtocol.NormalizeHdrMode(o.HdrMode);
        obj["fullRange"] = o.FullRange;
        obj["fps"] = o.Fps;
        obj["maxHeight"] = o.MaxHeight;
        obj["bitrateMbps"] = Math.Clamp(o.BitrateMbps, 2, 200);
        obj["includeCursor"] = o.IncludeCursor;
        obj["captureAudio"] = o.CaptureAudio;
        obj["audioCodec"] = string.IsNullOrWhiteSpace(o.AudioCodec) ? "aac" : o.AudioCodec;
        obj["audioBitrateKbps"] = Math.Clamp(o.AudioBitrateKbps, 96, 192);
        obj["surround"] = o.SurroundAudio;
        obj["captureMic"] = o.CaptureMic;
        obj["micDeviceId"] = o.MicDeviceId ?? "";
        obj["separateMicTrack"] = o.SeparateMicTrack;
        obj["maxFileSizeMb"] = Math.Clamp(o.MaxFileSizeMb, 0, 102400);
        if (o.CropW > 0 && o.CropH > 0)
        {
            obj["cropX"] = o.CropX;
            obj["cropY"] = o.CropY;
            obj["cropW"] = o.CropW;
            obj["cropH"] = o.CropH;
        }
    }

    private static string FormatFolderAccessError(string outputPath, string detail, bool isScreenshot)
    {
        var folder = Path.GetDirectoryName(outputPath) ?? outputPath;
        return isScreenshot
            ? L("Couldn't save screenshot to {0} ({1}). Windows Controlled folder access may be blocking RHI — allow RHI.exe and RHI.Capture.exe in Windows Security (Ransomware protection), or choose a different folder in Settings → Capture & Replay.", folder, detail)
            : L("Couldn't save recording to {0} ({1}). Windows Controlled folder access may be blocking RHI — allow RHI.exe and RHI.Capture.exe in Windows Security (Ransomware protection), or choose a different folder in Settings → Capture & Replay.", folder, detail);
    }

    private static bool IsOk(JsonObject reply) => reply["ok"]?.GetValue<bool>() == true;

    private static CaptureStatus ParseStatus(JsonObject reply) => new(
        Recording: reply["recording"]?.GetValue<bool>() ?? false,
        ReplayArmed: reply["replayArmed"]?.GetValue<bool>() ?? false,
        RecordingPath: reply["recordingPath"]?.GetValue<string>(),
        RecordingSeconds: reply["recordingSeconds"]?.GetValue<double>() ?? 0,
        ReplayBufferedSeconds: reply["replayBufferedSeconds"]?.GetValue<double>() ?? 0,
        ReplayMemoryBytes: reply["replayMemoryBytes"]?.GetValue<long>() ?? 0,
        HdrActive: reply["hdrActive"]?.GetValue<bool>() ?? false,
        ActiveCodec: reply["activeCodec"]?.GetValue<string>(),
        Fps: reply["fps"]?.GetValue<double>() ?? 0,
        DroppedFrames: reply["droppedFrames"]?.GetValue<long>() ?? 0);

    private static string FormatCaptureSource(CaptureStartOptions options, JsonObject source) =>
        $"requested={options.CaptureMethod}, actual={source["captureMethod"]?.GetValue<string>() ?? "unknown"}, " +
        $"requestedTarget={source["requestedTarget"]?.GetValue<string>() ?? "unknown"}, " +
        $"captureTarget={source["captureTarget"]?.GetValue<string>() ?? "unknown"}";

    // Start replies report the source at the top level. Stop and save include it in performance.
    internal static JsonObject ParseCaptureSource(JsonObject stats)
    {
        var source = new JsonObject();
        if (stats["captureMethod"] is JsonValue backend && backend.TryGetValue<string>(out var method)
            && method is CaptureProtocol.MethodWgc or CaptureProtocol.MethodDxgi)
            source["captureMethod"] = method;
        foreach (var key in new[] { "requestedTarget", "captureTarget" })
        {
            if (stats[key] is JsonValue value && value.TryGetValue<string>(out var target)
                && target is "window" or CaptureProtocol.TargetDesktop or "region")
                source[key] = target;
        }
        return source;
    }

    // Older helpers omit diagnostics. Only include known sources and numeric session counters.
    private static JsonObject? ParsePerformance(JsonObject reply)
    {
        if (reply["performance"] is not JsonObject stats) return null;

        string[] fields = ["sourceFps", "dxgiCombinedFrames", "wgcBatchedFrames", "wgcEqualTimestamps", "wgcRejectedFrames",
                           "wgcSupersededFrames", "wgcRetryHits", "wgcRetries", "wgcLongIntervals", "wgcMaxIntervalMs",
                           "captureFps", "encodedFps", "missedFrames", "repeatedFrames",
                           "encoderStalls", "maxWriteMs", "queuePeakPercent", "worstFrameMs",
                           "maxArrivalGapMs", "maxPumpGapMs", "maxEncoderWaitMs", "longestHoldMs", "holdStartSec",
                           "holdPumpGapMs", "holdEncoderWaitMs", "gpuSamples", "gpuBusyAvgPct", "gpuBusyPeakPct",
                           "gpuEncodeAvgPct", "gpuEncodePeakPct", "helperGpuAvgPct", "helperGpuPeakPct",
                           "gpu3DAvgPct", "gpu3DPeakPct", "helper3DAvgPct", "helper3DPeakPct", "holdGpu3DPct", "holdHelper3DPct",
                           "holdGpuBusyPct", "holdGpuEncodePct", "holdHelperGpuPct"];
        var metrics = ParseCaptureSource(stats);
        foreach (var field in fields)
        {
            if (stats[field] is JsonValue value && value.GetValueKind() == JsonValueKind.Number)
                metrics[field] = value.DeepClone();
        }
        return metrics.Count == 0 ? null : metrics;
    }

    internal static string FormatPerformance(CaptureSaveResult result) =>
        result.Performance is { } metrics ? $" (session {metrics.ToJsonString()})" : string.Empty;

    internal static CaptureSaveResult ParseSaveResult(JsonObject reply) => new(
        Ok: true,
        OutputPath: reply["outputPath"]?.GetValue<string>(),
        DurationSec: reply["durationSec"]?.GetValue<double>() ?? 0,
        SizeBytes: reply["sizeBytes"]?.GetValue<long>() ?? 0,
        Hdr: reply["hdr"]?.GetValue<bool>() ?? false,
        DroppedFrames: reply["droppedFrames"]?.GetValue<long>() ?? 0,
        ErrorCode: null,
        Error: null)
    {
        Performance = ParsePerformance(reply),
    };

    private static CaptureSaveResult Fail(string code, string message) =>
        new(false, null, 0, 0, false, 0, code, message);

    private static CaptureSaveResult FailFromReply(JsonObject reply) =>
        Fail(reply["code"]?.GetValue<string>() ?? "internal_error",
             reply["error"]?.GetValue<string>() ?? L("Capture failed."));

    private void UpdateStatus(CaptureStatus st)
    {
        LastStatus = st;
        StateChanged?.Invoke(st);
    }
}
