# RHI.Capture — Locked Protocol & Astra 6.3 Handoff Spec (Phases 1 & 2)

This document is the **single source of truth** for the `RHI.Capture.exe` native C++20 helper and its named-pipe JSON protocol with `RHI.exe` (`CaptureService`).

- **Owner for Phases 1 & 2 (Native C++ `RHI.Capture/`):** Astra 6.3
- **Owner for Phases 3–5 (C# `CaptureService`, Settings, Overlay, Spotlight Clips, `RHI.Cli`/MCP):** Gemini
- **Rule:** Both sides code against the exact JSON protocol below. Do not rename fields or change types without updating this file first.

---

## 1. Build & Output Contract

- **Folder:** `g:\RDXC\RHI.Capture\`
- **Build script:** `g:\RDXC\RHI.Capture\build.ps1` (mirror `g:\RDXC\RHI.QuickSwitch\build.ps1` using `vswhere.exe` → `VC\Auxiliary\Build\vcvars64.bat`, `/O2 /MT /EHsc /std:c++20`, x64 Release).
- **HLSL shaders:** Compile with `fxc.exe` during `build.ps1` into C++ header byte arrays (e.g. `src/generated/color_convert_cs.h`) so **zero loose `.cso` files** are needed at runtime.
- **Output binary:** `RHI.Capture\bin\RHI.Capture.exe`, copied by `build.ps1` to:
  1. `g:\RDXC\RenoDXCommander\RHI.Capture.exe`
  2. `C:\Users\Mark\OneDrive\Documents\RDXC\Publish\RHI\RHI.Capture.exe` (when folder exists)
- **Zero external DLL dependencies:** Link only standard Windows SDK libraries (`d3d11.lib`, `dxgi.lib`, `mfplat.lib`, `mfreadwrite.lib`, `mfuuid.lib`, `mf.lib`, `ole32.lib`, `avrt.lib`, `windowsapp.lib`, `advapi32.lib`, `user32.lib`, `kernel32.lib`). Static CRT (`/MT`).
- **Zero game DLL injection:** Never inject into or hook the game process. Capture via `Windows.Graphics.Capture` (WGC) only so it is 100% anti-cheat safe.

---

## 2. Command-Line Arguments

`RHI.Capture.exe` supports:

| Flag | Purpose |
|---|---|
| `--pipe <name>` | Named pipe short name (default: `RHI_Capture_<CurrentUserSID>`, full path `\\.\pipe\<name>`). |
| `--parent-pid <pid>` | Watchdog: wait on `OpenProcess(SYNCHRONIZE, FALSE, pid)` on a background thread; if the parent exits, stop any active recording/replay cleanly (flushing active MP4) and exit `0`. |
| `--test-record <sec> <out.mp4>` | Standalone smoke test (no pipe required): captures the primary monitor for `<sec>` seconds into `<out.mp4>`, prints JSON summary to stdout, exits `0` on success. Optional flags: `--codec hevc\|av1\|h264`, `--hdr auto\|sdr\|tonemap`, `--fps 60`, `--bitrate 40`, `--no-audio`. |
| `--capabilities` | Prints the JSON capabilities object to stdout and exits `0` (for quick CLI inspection). |

---

## 3. Named-Pipe Protocol (`v1`)

- **Pipe path:** `\\.\pipe\RHI_Capture_<UserSID>` (DACL restricted to current user SID, matching `ControlPipeServer.cs`).
- **Framing:** UTF-8 JSON, **one single-line JSON object per message terminated by `\n`**.
- **Pattern:** Client connects (or reuses connection), sends one request line, reads one reply line. Server handles up to 4 concurrent connections (serialized on an internal command mutex).
- **Version field:** Every request includes `"v": 1`; every reply includes `"v": 1` and `"ok": true|false`. On error, `"ok": false`, `"code": "<string>"`, `"error": "<human-readable message>"`.

### Error Codes
- `bad_request` — malformed JSON or unknown command/parameter
- `busy` — e.g. `start-record` while already recording
- `not_active` — e.g. `stop-record` when not recording, or `save-replay` when replay isn't armed
- `no_encoder` — requested codec/profile not supported by hardware MFT
- `capture_failed` — WGC / D3D11 / DXGI initialization failed
- `io_error` — couldn't create or write output MP4
- `internal_error` — unexpected error

### Commands & Replies

#### 3.1 `ping`
Request:
```json
{"v":1,"cmd":"ping"}
```
Reply:
```json
{"v":1,"ok":true,"pid":12345,"protocolVersion":1}
```

#### 3.2 `capabilities`
Probes hardware Media Foundation encoder MFTs and monitors/HDR state.
Request:
```json
{"v":1,"cmd":"capabilities"}
```
Reply:
```json
{
  "v": 1,
  "ok": true,
  "gpuVendor": "NVIDIA",
  "gpuName": "NVIDIA GeForce RTX 5090",
  "codecs": ["hevc", "av1", "h264"],
  "hdr10Supported": true,
  "av1Hdr10Supported": true,
  "wgcBorderlessSupported": true
}
```
(`gpuVendor`: `"NVIDIA"`, `"AMD"`, `"Intel"`, or `"Unknown"`.)

#### 3.3 `audio-devices`
Lists active WASAPI capture (microphone) endpoints.
Request:
```json
{"v":1,"cmd":"audio-devices"}
```
Reply:
```json
{
  "v": 1,
  "ok": true,
  "microphones": [
    {"id": "{0.0.1.00000000}.{...}", "name": "Microphone (Shure MV7)", "isDefault": true}
  ]
}
```

#### 3.4 `status`
Request:
```json
{"v":1,"cmd":"status"}
```
Reply:
```json
{
  "v": 1,
  "ok": true,
  "recording": false,
  "replayArmed": true,
  "recordingPath": null,
  "recordingSeconds": 0.0,
  "replayBufferedSeconds": 48.2,
  "replayMemoryBytes": 241172480,
  "hdrActive": true,
  "activeCodec": "hevc",
  "fps": 60.0,
  "droppedFrames": 0
}
```

#### 3.5 `start-record` (Phase 1)
Request:
```json
{
  "v": 1,
  "cmd": "start-record",
  "outputPath": "C:\\Users\\Mark\\Videos\\RHI\\Control\\Control_2026-12-29_10-00-00.mp4",
  "hwnd": 0,
  "monitorIndex": 0,
  "codec": "hevc",
  "hdrMode": "auto",
  "fps": 60,
  "maxHeight": 0,
  "bitrateMbps": 40,
  "includeCursor": false,
  "captureAudio": true,
  "captureMic": false,
  "micDeviceId": "",
  "separateMicTrack": true
}
```
- `hwnd`: target game window handle (`0` = capture monitor `monitorIndex`, or primary monitor if `0`). If `hwnd != 0` fails (e.g. exclusive fullscreen), automatically fall back to the monitor containing `hwnd`.
- `codec`: `"hevc"` | `"av1"` | `"h264"`.
- `hdrMode`: `"auto"` (record 10-bit HDR10 PQ when source monitor is in HDR, else SDR), `"tonemap"` (tonemap HDR to SDR NV12), `"sdr"` (force SDR capture).
- `maxHeight`: `0` = native resolution, `1440` = downscale if taller than 1440p (preserving aspect ratio, even dimensions), `1080` = downscale to 1080p.

Reply:
```json
{"v":1,"ok":true,"recording":true,"outputPath":"...","hdrActive":true,"activeCodec":"hevc","width":3840,"height":2160}
```

#### 3.6 `stop-record` (Phase 1)
Request:
```json
{"v":1,"cmd":"stop-record"}
```
Reply:
```json
{"v":1,"ok":true,"outputPath":"...","durationSec":12.4,"sizeBytes":64201984,"hdr":true,"droppedFrames":0}
```

#### 3.7 `start-replay` (Phase 2)
Same capture/encoding options as `start-record` (minus `outputPath`), plus `"replaySeconds": 60` (15–300) and `"maxMemoryMb": 1024`.
Reply:
```json
{"v":1,"ok":true,"replayArmed":true,"hdrActive":true,"activeCodec":"hevc"}
```

#### 3.8 `save-replay` (Phase 2)
Snapshots the rolling ring buffer from the oldest IDR keyframe within the window and muxes to `outputPath` on a worker thread without interrupting buffering.
Request:
```json
{"v":1,"cmd":"save-replay","outputPath":"C:\\Users\\Mark\\Videos\\RHI\\Control\\Control_Replay_2026-12-29_10-05-00.mp4"}
```
Reply:
```json
{"v":1,"ok":true,"outputPath":"...","durationSec":58.6,"sizeBytes":298123456,"hdr":true}
```

#### 3.9 `stop-replay` (Phase 2)
Request:
```json
{"v":1,"cmd":"stop-replay"}
```
Reply:
```json
{"v":1,"ok":true,"replayArmed":false}
```

#### 3.10 `quit` (Phase 1)
Gracefully flushes/closes any active recording, releases D3D11/WGC/WASAPI, and exits `0`.
Request:
```json
{"v":1,"cmd":"quit"}
```
Reply:
```json
{"v":1,"ok":true}
```

---

## 4. Technical Requirements for Native Pipeline (Phases 1 & 2)

1. **Zero-copy GPU path:**
   - Create a single `ID3D11Device` with `D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT`, multithread-protected (`ID3D10Multithread::SetMultithreadProtected(TRUE)`), wrapped in `IMFDXGIDeviceManager`.
   - WGC `Direct3D11CaptureFramePool::CreateFreeThreaded` with `DirectXPixelFormat::R16G16B16A16Float` (when HDR is active on the target monitor) or `B8G8R8A8UIntNormalized` (SDR).
   - Suppress the yellow capture border via `GraphicsCaptureSession::IsBorderRequired(false)` (guarded by API presence check for Win10 compatibility).
2. **HLSL Compute Shader (`color_convert.hlsl`):**
   - **SDR (`BGRA8 → NV12`):** BT.709 limited-range Y + subsampled UV planes into `DXGI_FORMAT_NV12`.
   - **HDR10 (`FP16 scRGB → P010`):**
     - Linear scRGB (`1.0 == 80 nits`) → linear BT.2020 matrix:
       - `R2020 = 0.6274040 * R + 0.3292820 * G + 0.0433136 * B`
       - `G2020 = 0.0690970 * R + 0.9195400 * G + 0.0113612 * B`
       - `B2020 = 0.0163916 * R + 0.0880132 * G + 0.8955950 * B`
     - Scale by `80.0 / 10000.0` (`0.008`), clamp `[0, 1]`, apply ST.2084 PQ EOTF⁻¹:
       - `m1 = 0.1593017578125`, `m2 = 78.84375`, `c1 = 0.8359375`, `c2 = 18.8515625`, `c3 = 18.6875`
       - `Y = pow(max(L, 0), m1); PQ = pow((c1 + c2 * Y) / (1 + c3 * Y), m2);`
     - Convert PQ RGB → BT.2020 NCL YCbCr (10-bit limited range) packed into `DXGI_FORMAT_P010` (high 10 bits of 16-bit unsigned).
   - **HDR → SDR tonemap (`hdrMode == "tonemap"`):** Reinhard/ACES filmic tonemap from scRGB → BT.709 sRGB → NV12.
3. **Media Foundation Hardware Encoder:**
   - Enumerate with `MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER, MFT_ENUM_FLAG_HARDWARE | MFT_ENUM_FLAG_SORTANDFILTER, ...)`.
   - Pass `IMFDXGIDeviceManager` via `MFT_MESSAGE_SET_D3D_MANAGER`.
   - Set 2-second GOP (`CODECAPI_AVEncMPVGOPSize = fps * 2`), `eAVEncCommonRateControlMode_Quality` / `CBR` / `PeakConstrainedVBR`, and for HDR10 set `MF_MT_VIDEO_PRIMARIES = MFVideoPrimaries_BT2020`, `MF_MT_TRANSFER_FUNCTION = MFVideoTransFunc_2084`, `MF_MT_YUV_MATRIX = MFVideoTransferMatrix_BT2020_10`, plus `MF_MT_MASTERING_DISPLAY_LUMINANCE` and `MF_MT_MAX_LUMINANCE_LEVEL` / `MF_MT_MAX_FRAME_AVERAGE_LUMINANCE_LEVEL`.
4. **WASAPI Audio:**
   - Loopback capture on default render endpoint (`eRender`, `eConsole`, `AUDCLNT_STREAMFLAGS_LOOPBACK`), resampled if needed to 48 kHz stereo 16-bit PCM → Media Foundation AAC encoder (`MFAudioFormat_AAC`, 192 kbps).
   - Feed silence when loopback returns `AUDCLNT_BUFFERFLAGS_SILENT` or no packets so audio timestamps stay locked to QPC video timestamps.
5. **MP4 Output:**
   - Prefer fragmented MP4 (`MFTranscodeContainerType_FMPEG4` or `MF_SINK_WRITER_DISABLE_THROTTLING` + `MPEG4`) so crashes don't corrupt long recordings.
   - Always close cleanly on `stop-record`, `quit`, and parent-PID exit.

---

## 5. Acceptance Checklist for Astra 6.3

### Phase 1
- [ ] `RHI.Capture/build.ps1` compiles cleanly with 0 warnings/errors and copies `RHI.Capture.exe` to `RenoDXCommander/` and Publish dir.
- [ ] `RHI.Capture.exe --capabilities` reports GPU vendor, GPU name, supported codecs (`hevc`, `av1`, `h264`), and `hdr10Supported`.
- [ ] `RHI.Capture.exe --test-record 5 test_sdr.mp4 --hdr sdr` produces a valid, playable 5s SDR MP4 with synced system audio.
- [ ] `RHI.Capture.exe --test-record 5 test_hdr.mp4 --hdr auto --codec hevc` on an HDR monitor produces a valid 10-bit BT.2020 PQ HDR10 MP4 (verified via `ffprobe` / Media Foundation properties).
- [ ] Named pipe `ping`, `capabilities`, `audio-devices`, `status`, `start-record`, `stop-record`, `quit` all match Section 3 JSON schemas exactly.
- [ ] Parent-PID watchdog exits cleanly when parent terminates.

### Phase 2
- [ ] `start-replay` / `save-replay` / `stop-replay` implemented with keyframe-aligned circular RAM buffer.
- [ ] 10-minute continuous replay test shows flat RAM usage and `< 1 s` save latency.
- [ ] Optional WASAPI microphone capture (`captureMic`, `micDeviceId`, `separateMicTrack`) works cleanly alongside system audio.
