# RHI.Capture

Native x64 Windows Graphics Capture helper. The [v1 handoff](../docs/specs/rhi-capture/protocol-and-handoff.md) defines the protocol. The helper does not inject a DLL into the game.

## Build

Run `& .\RHI.Capture\build.ps1` from the repository root on Windows with MSVC x64, C++/WinRT and the Windows SDK including `fxc.exe`. The script compiles the shader into a generated header, builds with the static CRT and copies the executable to RenoDXCommander and the local Publish folder when present. Only `RHI.Capture.exe` is needed at runtime, along with the Windows graphics and media components and a compatible GPU driver.

## Operating notes

- Run `RHI.Capture.exe --capabilities` to probe the primary adapter. The helper submits a GPU sample to each hardware MFT. A particular resolution, frame rate, concurrent encoder load or different display adapter can still fail at session start.
- A window request falls back to its monitor if capture cannot start. A closed target ends the session. The output size stays fixed while resizing. A static desktop repeats its last texture at the requested rate.
- HDR displays use FP16 scRGB. Auto encodes PQ through a 10-bit profile. For H.264 on an HDR desktop choose SDR or tonemapping. The Windows SDK exposes mastering luminance as separate minimum and maximum attributes. The display luminance values are estimates for the MP4 metadata, not measured per-frame light levels.
- Windows controls the capture indicator. The helper requests borderless capture where the property exists. The capability flag indicates API availability.
- Recording and replay can operate independently. Each session owns its encoder and audio inputs. WGC sessions own their frame pool and D3D11 device. DXGI sessions on the same monitor share a duplication object, device and two GPU textures. A replay snapshot shares immutable compressed packets until its worker finishes writing. The memory limit applies to encoded bytes in the rolling buffer. GPU resources, the driver, audio queues, packet metadata and in-progress saves have separate costs.
- The helper writes fragmented MP4 directly. It requires an existing output directory and a new filename. Completed fragments survive an abrupt exit. The active fragment and queued packets may be lost. Use stop or quit for a clean flush.
- The client should keep sending its parent PID. The pipe accepts four clients and restricts connections to the local user. A save returns after disk flush, while capture continues in the background.

## Audio timing

Each WASAPI input anchors its first packet to the video clock. Subsequent packets share a fractional resampling position, including interpolation across the packet boundary. Rounding every packet separately can introduce one-sample holes in otherwise continuous audio. Keep timestamps with small errors out of the sample placement path. Larger drift is corrected gradually, up to 0.1%. A device discontinuity with more than 2 ms of timing error or a reliable clock jump over 20 ms reanchors the stream. Idle loopback gaps still produce silence.

The native build runs `audio_test.cpp` before deploying the helper. It covers packet jitter, timestamp errors, genuine gaps and simulated device drift at 44.1, 48 and 96 kHz.

## Frame pacing and diagnostics

The optional `captureMethod` field on `start-record` and `start-replay` accepts `auto` (default), `wgc` or `dxgi`. The start reply reports the method actually used. For standalone tests use `--capture-method` with `--test-record`.

Auto and WGC use Windows Graphics Capture. On supported Windows builds, video requests a minimum update interval of 40% of the output period (3.33 ms at 120 fps). This bounds excess source updates while leaving room for two candidate frames and timing jitter. Screenshots still request 1 ms. Frame arrival events wake a dedicated reader that drains the pool independently of encoding. The video pool has four slots for two unused candidates, one selected frame and the next arrival. RHI samples compatible WGC textures directly and retains the selected frame for repeats. Surfaces without shader access use a private GPU copy. Screenshots keep their own copy.

DXGI uses DuplicateOutput1 for monitors and regions, with one reader per monitor waiting for desktop images outside the GPU conversion lock. HDR requires a linear FP16 texture. Window capture, cursor inclusion, unsupported configurations and duplication loss fall back to WGC. Screenshots always use WGC.

Recording and replay allocate the first GPU input and wait for the first encoder input request before starting the shared audio and video timeline. The first picture is selected after that wait. Both methods sample against a fixed output timeline. If two fresh frames arrive close together, the recorder can use the earlier frame now and keep the latest one for the following slot. The earlier sample must be within one and a half output periods of the deadline, capped at 12.5 ms. When both are available, selection favors the timestamp closest to one interval before the deadline (at most 8.33 ms behind). At 120 fps and above, up to three converted samples can wait for encoder input (25 ms at 120 fps). Lower rates keep two slots. Surfaces are allocated on demand within the same 16-surface limit. A static or slower source can legitimately repeat. When the encoder has returned all submitted surfaces and no input is pending, a repeat reuses the last converted surface with a new timestamp. Missed deadlines extend the preceding frame to preserve audio sync.

A separate recording worker converts encoded packets to MP4 and writes them in order. It accepts up to two seconds of video or 96 MiB of encoded payload, whichever comes first. If the queue fills, capture waits for space. Stop drains the queue and reports write failures. Replay saves use their existing snapshot worker.

The helper includes session-wide `performance` statistics on `stop-record`, `save-replay` and `stop-replay`. RHI logs them and forwards them through the capture control command, CLI and MCP. Replay counters cover the time since arming, including earlier saves.

- `captureMethod` identifies the last active backend. `sourceFps` counts incoming samples acquired per second before selection. A new sample can contain unchanged pixels. These counters cannot identify DLSS-generated frames.
- Start and session diagnostics include requestedTarget and captureTarget (window, desktop or region). A failed window request falls back to desktop. These describe the request sent to the helper after Auto resolves the foreground game.
- A background worker samples Windows GPU Engine counters about once a second on the capture adapter. gpuSamples counts valid samples. Average and peak percentages cover the busiest engine, 3D and video encoding. Helper values cover the capture process across recording and replay. They exclude work charged to Windows or other processes. Percentages overlap and cannot be added. Hold values describe a sample overlapping the longest held picture. They cannot establish the cause of a short hitch. A final partial interval of at least 250 ms can be included. Unavailable readings are omitted.
- `dxgiCombinedFrames` counts extra desktop updates reported in DXGI batches during the session. A high count indicates that multiple updates arrived between acquisitions. WGC has no such counter and contributes zero.
- `wgcBatchedFrames` counts accepted frames after the first item in a single pool drain. `wgcEqualTimestamps` counts accepted arrivals sharing the previous WGC timestamp. These can contain different pictures. Selection orders ties by arrival, with one internal tick between them. Statistics use the original timestamps and output timing stays fixed. `wgcRejectedFrames` counts timestamps that went backwards. `wgcSupersededFrames` counts unused candidates replaced or passed over for a newer frame. A source faster than the output normally produces superseded frames.
- `wgcRetries` counts occasions when an idle encoder allowed one more check for a late WGC frame following a fresh sample. The reader signals the retry as soon as a candidate is queued. The timer targets at most 1.5 ms past the original deadline, without moving later deadlines. `wgcRetryHits` counts fresh samples selected on that check. Some would otherwise have appeared in a later slot, so hits alone do not measure the net gain in distinct frames.
- `wgcLongIntervals` counts gaps exceeding 1.5 output periods between successive accepted WGC timestamps. `wgcMaxIntervalMs` gives the longest gap. These describe samples available to RHI, including still scenes. They cannot distinguish game stalls from Windows coalescing updates. All WGC counters exclude encoder startup and are zero for DXGI-only sessions.
- `captureFps` counts distinct selected source samples per second. `encodedFps` counts encoded frames per second, including repeats.
- `missedFrames` counts skipped output slots. `repeatedFrames` counts slots filled from the previous source sample. `worstFrameMs` measures the longest gap on the output timeline.
- `maxArrivalGapMs` measures the longest observed interval without a new source sample. `maxPumpGapMs` measures the longest gap between capture loop checks. `maxEncoderWaitMs` measures the longest continuous wait for encoder input at a deadline.
- `longestHoldMs` and `holdStartSec` locate the longest stretch using one source sample on the session timeline. `holdPumpGapMs` gives the longest capture loop interval during that hold and `holdEncoderWaitMs` gives cumulative encoder wait during it. A still desktop can produce long holds. Distinct source samples can also contain identical images.
- `encoderStalls` counts occasions when video input was blocked at a deadline. `maxWriteMs` measures the slowest file write. `queuePeakPercent` measures the larger of peak video slot and payload use, rounded up. Replay has no recording queue.

## Verification

Run these from the repository root. Python, FFmpeg and FFprobe are only needed for verification. These tests record the desktop and system sound. The pipe test also opens the default recording endpoint when available. Keep private material off screen. Test clips are written under the ignored `RHI.Capture\bin` directory.

```powershell
python RHI.Capture\verify.py
python RHI.Capture\verify.py --clips
python RHI.Capture\verify.py --long
python RHI.Capture\verify.py --cap
python RHI.Capture\verify.py --methods
```

The `--methods` check requires a display that supports DXGI duplication and verifies concurrent recording and replay, the actual backend, region capture and cursor fallback.

The `--cap` check records H.264 with AAC to a 1 MiB limit and verifies automatic stop, file size, decoding and audio sync.

The first command checks the protocol, error replies, concurrent clients, simultaneous recording and replay, optional input tracks, HEVC, H.264, available AV1, quit and the parent watchdog. Add `--tone` to play a short quiet loopback test tone. The second needs HDR already enabled on the primary display. It verifies five-second SDR and HDR10 clips. The last runs for ten minutes with a 60-second replay window and a 64 MiB encoded-data limit, measures private memory and three save times, and decodes the snapshots. A valid save starts on a keyframe, so its duration can be shorter than the window. The AAC and video streams end at their last common interval.

## Local acceptance results, 29 December 2026

Tested on Windows 11, RTX 5090, driver 621.47, HDR primary display. MSVC x64 and fxc built with warnings treated as errors. The executable was 468,480 bytes in all three locations, SHA-256 `89D9766BB1E3A74C77266AA676EBE52BE96D89A064E4BB682F0BAC9848C89668`. The import table contained only Windows components.

| Check | Observed result |
| --- | --- |
| Hardware profiles | HEVC Main and Main 10, AV1 8-bit and 10-bit, H.264 High. Capability probes submitted real GPU samples. |
| Monitor and window | 3440×1440 primary display, 802×512 test window, invalid HWND fallback, 2580×1080 downscale, cursor and tonemap options exercised. |
| Five-second clips | 300 frames each at 60 fps, zero drops. FFprobe reported BT.709 8-bit SDR and HEVC Main 10 BT.2020 NCL with SMPTE 2084, mastering display and content light metadata. AAC stereo at 48 kHz and 192 kbps, 5.013 s. Both decoded in full. AV1 HDR also decoded. |
| v1 | Tested every command, default SID and custom pipe names, Unicode path, four concurrent clients, connection reuse, malformed requests, duplicate starts, invalid and existing destinations, simultaneous recording and replay. All five existing CaptureService tests passed separately. |
| Shutdown | Active recordings were playable after quit and parent exit. The parent watchdog exited with code 0. Forced termination after 3.45 s yielded 3 s of decodable video. |
| Audio | Tested default Line-In and explicit Sound Blaster What U Hear endpoint. Loopback and capture tracks had an 8 ms difference in tone onset. Separate and mixed AAC paths also passed with distinct 440/880 Hz inputs. No physical microphone was listed. |
| Replay | Ten minutes at 2580×1080 HEVC 60 fps with system sound, 60 s window, 64 MiB limit. Peak encoded bytes 67,052,920. Process private memory fluctuated between 222.2 and 241.0 MiB after two minutes. 77 missed frame deadlines out of 36,000 during concurrent local builds and tests. |
| Saves | At 70, 300 and 600 s the measured request times including disk flush were 167, 173 and 171 ms. Durations were 57.917, 59.917 and 57.900 s. Each began on a keyframe, decoded completely and had a track duration difference below 14 ms. |

AMD, Intel and Windows 10 were not available for hardware verification. Packaging and UI integration remain with the managed project owner.
