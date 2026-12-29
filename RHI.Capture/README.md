# RHI.Capture

Native x64 Windows Graphics Capture helper. The [v1 handoff](../docs/specs/rhi-capture/protocol-and-handoff.md) defines the protocol. The helper does not inject a DLL into the game.

## Build

Run `& .\RHI.Capture\build.ps1` from the repository root on Windows with MSVC x64, C++/WinRT and the Windows SDK including `fxc.exe`. The script compiles the shader into a generated header, builds with the static CRT and copies the executable to RenoDXCommander and the local Publish folder when present. Only `RHI.Capture.exe` is needed at runtime, along with the Windows graphics and media components and a compatible GPU driver.

## Operating notes

- Run `RHI.Capture.exe --capabilities` to probe the primary adapter. The helper submits a GPU sample to each hardware MFT. A particular resolution, frame rate, concurrent encoder load or different display adapter can still fail at session start.
- A window request falls back to its monitor if capture cannot start. A closed target ends the session. The output size stays fixed while resizing. A static desktop repeats its last texture at the requested rate.
- HDR displays use FP16 scRGB. Auto encodes PQ through a 10-bit profile. For H.264 on an HDR desktop choose SDR or tonemapping. The Windows SDK exposes mastering luminance as separate minimum and maximum attributes. The display luminance values are estimates for the MP4 metadata, not measured per-frame light levels.
- Windows controls the capture indicator. The helper requests borderless capture where the property exists. The capability flag indicates API availability.
- Recording and replay can operate independently. Each active session owns a WGC pool, one D3D11 device, one hardware encoder and its audio inputs. A replay snapshot shares immutable compressed packets until its worker finishes writing. The memory limit applies to encoded bytes in the rolling buffer. GPU resources, the driver, audio queues, packet metadata and in-progress saves have separate costs.
- The helper writes fragmented MP4 directly. It requires an existing output directory and a new filename. Completed fragments survive an abrupt exit. The active fragment may be lost. Use stop or quit for a clean flush.
- The client should keep sending its parent PID. The pipe accepts four clients and restricts connections to the local user. A save returns after disk flush, while capture continues in the background.

## Verification

Run these from the repository root. Python, FFmpeg and FFprobe are only needed for verification. These tests record the desktop and system sound. The pipe test also opens the default recording endpoint when available. Keep private material off screen. Test clips are written under the ignored `RHI.Capture\bin` directory.

```powershell
python RHI.Capture\verify.py
python RHI.Capture\verify.py --clips
python RHI.Capture\verify.py --long
```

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
