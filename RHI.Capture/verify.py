"""Local integration checks. Run from Windows with python verify.py [--long]."""

import ctypes
import json
import os
import pathlib
import subprocess
import sys
import time
import uuid
from ctypes import wintypes

base = pathlib.Path(__file__).resolve().parent / "bin"
exe = base / "RHI.Capture.exe"


class Helper:
    def __init__(self, parent=None):
        self.name = "RHI_Capture_Test_" + uuid.uuid4().hex
        self.p = subprocess.Popen(
            [exe, "--pipe", self.name, "--parent-pid", str(parent or os.getpid())]
        )
        self.conn = self.connect()

    def connect(self):
        for _ in range(100):
            try:
                return open(r"\\.\pipe" + "\\" + self.name, "r+b", buffering=0)
            except OSError:
                if self.p.poll() is not None:
                    raise
                time.sleep(0.04)
        raise TimeoutError("pipe")

    def send(self, cmd, conn=None, error=None, **kwargs):
        pipe = conn or self.conn
        raw = (
            cmd
            if isinstance(cmd, bytes)
            else json.dumps(dict(v=1, cmd=cmd, **kwargs)).encode()
        )
        pipe.write(raw + b"\n")
        data = json.loads(pipe.readline())
        assert (
            data["v"] == 1
            and data["ok"] == (error is None)
            and data.get("code") == error
        ), data
        return data

    def close(self):
        if self.p.poll() is None:
            try:
                self.send("quit")
            finally:
                self.conn.close()
        assert self.p.wait(timeout=8) == 0


def memory(p):
    counters = (ctypes.c_size_t * 12)()
    assert ctypes.windll.psapi.GetProcessMemoryInfo(
        wintypes.HANDLE(p._handle), ctypes.byref(counters), ctypes.sizeof(counters)
    )
    return round(counters[9] / 1048576, 1)


def long_test():
    usage = []
    paths = []
    h = Helper()
    try:
        print(
            h.send(
                "start-replay",
                codec="hevc",
                hdrMode="sdr",
                fps=60,
                maxHeight=1080,
                bitrateMbps=40,
                replaySeconds=60,
                maxMemoryMb=64,
            )
        )
        t = time.monotonic()
        for i in range(61):
            time.sleep(max(0, t + i * 10 - time.monotonic()))
            status = h.send("status")
            mib = memory(h.p)
            if i >= 12:
                usage.append(mib)
            print(i * 10, mib, status, flush=True)
            assert status["replayArmed"] and status["replayMemoryBytes"] <= 64 * 1048576
            if i in (7, 30, 60):
                path = base / ("long-" + h.name[-6:] + "-" + str(i) + ".mp4")
                start = time.monotonic()
                data = h.send("save-replay", outputPath=str(path))
                elapsed = time.monotonic() - start
                print("save", round(elapsed, 3), data, flush=True)
                assert 0 < data["durationSec"] <= 60 and elapsed < 1.0
                paths.append(path)
        print(h.send("stop-replay"))
    finally:
        h.close()
    print("Private MiB after warm-up", min(usage), max(usage))
    for path in paths:
        inspect(path)


def inspect(path, tracks=1, codec="hevc", hdr=False):
    info = json.loads(
        subprocess.check_output(
            ["ffprobe", "-v", "error", "-show_streams", "-of", "json", path]
        )
    )
    v, *audio = info["streams"]
    assert v["codec_name"] == codec and len(audio) == tracks, (
        v["codec_name"],
        len(audio),
    )
    assert v["pix_fmt"] == ("yuv420p10le" if hdr else "yuv420p"), v["pix_fmt"]
    assert v.get("color_primaries") == ("bt2020" if hdr else "bt709"), v.get(
        "color_primaries"
    )
    assert v.get("color_transfer") == ("smpte2084" if hdr else "bt709"), v.get(
        "color_transfer"
    )
    for a in audio:
        assert (a["codec_name"], a["sample_rate"], a["channels"]) == ("aac", "48000", 2)
        assert abs(float(a["duration"]) - float(v["duration"])) < 0.10
    flags = subprocess.check_output(
        [
            "ffprobe",
            "-v",
            "error",
            "-select_streams",
            "v:0",
            "-read_intervals",
            "%+#1",
            "-show_entries",
            "packet=flags",
            "-of",
            "csv=p=0",
            path,
        ]
    )
    assert flags.startswith(b"K"), flags
    subprocess.run(
        [
            "ffmpeg",
            "-nostdin",
            "-v",
            "error",
            "-xerror",
            "-i",
            path,
            "-map",
            "0",
            "-f",
            "null",
            "-",
        ],
        check=True,
    )
    print(
        path.name,
        codec,
        v["width"],
        v["height"],
        v["duration"],
        [a["duration"] for a in audio],
    )
    return v


def tone():
    import array
    import io
    import math
    import wave
    import winsound

    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setparams((1, 2, 48000, 0, "NONE", ""))
        w.writeframes(
            array.array(
                "h",
                (
                    int(
                        800
                        * math.sin(i * math.pi / 48)
                        * math.sin(i * math.pi / 9600) ** 2
                    )
                    for i in range(9600)
                ),
            ).tobytes()
        )
    winsound.PlaySound(buf.getvalue(), winsound.SND_MEMORY)


def test():
    h = Helper()

    def path(label):
        return base / (h.name[-6:] + "-" + label + ".mp4")

    def fields(obj, keys):
        if "performance" in keys.split():
            perf = obj["performance"]
            optional = {
                "gpuBusyAvgPct", "gpuBusyPeakPct", "gpuEncodeAvgPct", "gpuEncodePeakPct",
                "helperGpuAvgPct", "helperGpuPeakPct", "gpu3DAvgPct", "gpu3DPeakPct",
                "helper3DAvgPct", "helper3DPeakPct", "holdGpu3DPct", "holdHelper3DPct",
                "holdGpuBusyPct", "holdGpuEncodePct", "holdHelperGpuPct",
            }
            assert all(0 <= perf[k] <= 100 for k in optional & perf.keys())
            assert bool(perf["gpuSamples"]) == ("gpuBusyAvgPct" in perf)
            assert set(perf) - optional == {
                "requestedTarget", "captureTarget", "gpuSamples",
                "captureMethod", "sourceFps", "dxgiCombinedFrames", "wgcBatchedFrames", "wgcEqualTimestamps", "wgcRejectedFrames",
                "wgcSupersededFrames", "wgcRetryHits", "wgcRetries", "wgcLongIntervals", "wgcMaxIntervalMs",
                "captureFps", "encodedFps", "missedFrames", "repeatedFrames",
                "encoderStalls", "maxWriteMs", "queuePeakPercent", "worstFrameMs",
                "maxArrivalGapMs", "maxPumpGapMs", "maxEncoderWaitMs", "longestHoldMs", "holdStartSec",
                "holdPumpGapMs", "holdEncoderWaitMs",
            }, perf
            assert perf["captureMethod"] in ("wgc", "dxgi")
            assert all(isinstance(n, (float, int)) and n >= 0
                       for k, n in perf.items() if k not in ("captureMethod", "requestedTarget", "captureTarget"))
            assert perf["encodedFps"] > 0 and perf["worstFrameMs"] > 0
            assert perf["holdPumpGapMs"] <= perf["maxPumpGapMs"]
            assert perf["wgcRetryHits"] <= perf["wgcRetries"]
            assert perf["queuePeakPercent"] <= 100
            if "droppedFrames" in obj:
                assert perf["missedFrames"] == obj["droppedFrames"]
                assert perf["queuePeakPercent"] > 0
        assert set(obj) == {"ok", "v", *keys.split()}, obj
        return obj

    try:
        ping = fields(h.send("ping"), "pid protocolVersion")
        assert ping["pid"] == h.p.pid and ping["protocolVersion"] == 1
        print(ping)
        others = [h.connect() for _ in range(3)]
        for conn in others:
            assert h.send("ping", conn) == ping
            conn.close()
        caps = fields(
            h.send("capabilities"),
            "gpuVendor gpuName codecs hdr10Supported av1Hdr10Supported wgcBorderlessSupported",
        )
        print(caps)
        mics = fields(h.send("audio-devices"), "microphones")["microphones"]
        for m in mics:
            assert set(m) == {"id", "name", "isDefault"}
        print([m["name"] for m in mics])
        statusKeys = "recording replayArmed recordingPath recordingSeconds replayBufferedSeconds replayMemoryBytes hdrActive activeCodec fps droppedFrames"
        assert fields(h.send("status"), statusKeys)["recordingPath"] is None
        for bad in [
            b"{",
            b'{"v":2,"cmd":"ping"}',
            b'{"v":1,"cmd":"status","bad":1}',
            b'{"v":1,"cmd":"bad"}',
        ]:
            h.send(bad, error="bad_request")
        for cmd in ["stop-record", "save-replay", "stop-replay"]:
            h.send(cmd, error="not_active")
        h.send("start-replay", replaySeconds=14, error="bad_request")
        h.send(
            "start-record",
            outputPath=str(base / "missing-dir" / "test.mp4"),
            error="io_error",
            hdrMode="sdr",
        )
        replay = fields(
            h.send(
                "start-replay",
                hdrMode="tonemap",
                codec="h264",
                maxHeight=1080,
                replaySeconds=15,
                maxMemoryMb=32,
                includeCursor=True,
                bitrateMbps=12,
                hwnd=1,
            ),
            "replayArmed hdrActive activeCodec captureMethod requestedTarget captureTarget",
        )
        assert replay["requestedTarget"] == "window" and replay["captureTarget"] == "desktop"
        assert replay["replayArmed"]
        h.send("start-replay", error="busy")
        rec = path("separate")
        mic = next((m["id"] for m in mics if m["isDefault"]), "")
        start = fields(
            h.send(
                "start-record",
                outputPath=str(rec),
                captureMic=bool(mic),
                micDeviceId=mic,
                captureAudio=True,
                separateMicTrack=True,
                codec="hevc",
                hdrMode="sdr",
                maxHeight=1080,
                monitorIndex=0,
                fps=60,
                bitrateMbps=40,
                hwnd=0,
                includeCursor=False,
            ),
            "recording outputPath hdrActive activeCodec width height captureMethod requestedTarget captureTarget",
        )
        print(start)
        assert start["requestedTarget"] == start["captureTarget"] == "desktop"
        assert start["height"] <= 1080 and start["width"] % 2 == 0
        h.send("start-record", error="busy")
        time.sleep(0.65)
        if "--tone" in sys.argv:
            tone()
        time.sleep(1.7)
        status = fields(h.send("status"), statusKeys)
        assert (
            status["recording"]
            and status["replayArmed"]
            and status["replayMemoryBytes"] > 0
        ), status
        print(status)
        saved = path("replay")
        result = fields(
            h.send("save-replay", outputPath=str(saved)),
            "outputPath durationSec sizeBytes hdr performance",
        )
        print(result)
        assert saved.stat().st_size == result["sizeBytes"]
        result = fields(
            h.send("stop-record"), "outputPath durationSec sizeBytes hdr droppedFrames performance"
        )
        print(result)
        assert rec.stat().st_size == result["sizeBytes"]
        assert not fields(h.send("stop-replay"), "replayArmed performance")["replayArmed"]
        inspect(rec, 2 if mic else 1)
        inspect(saved, 1, "h264")
        h.send("start-record", outputPath=str(rec), error="io_error", hdrMode="sdr")
        if "av1" in caps["codecs"]:
            mixed = path("mixed")
            h.send(
                "start-record",
                outputPath=str(mixed),
                codec="av1",
                hdrMode="sdr",
                fps=30,
                maxHeight=1440,
                captureMic=bool(mic),
                separateMicTrack=False,
            )
            time.sleep(2)
            h.send("stop-record")
            inspect(mixed, 1, "av1")
        quitfile = path("quit")
        h.send(
            "start-record", outputPath=str(quitfile), captureAudio=False, hdrMode="sdr"
        )
        time.sleep(1)
    finally:
        h.close()
    inspect(quitfile, 0)
    parent = subprocess.Popen([sys.executable, "-c", "import time;time.sleep(25)"])
    watchdog = Helper(parent.pid)
    dest = path("parent")
    try:
        watchdog.send("start-record", outputPath=str(dest), hdrMode="sdr")
        time.sleep(1.2)
    finally:
        parent.terminate()
        parent.wait()
    assert watchdog.p.wait(timeout=5) == 0
    watchdog.conn.close()
    inspect(dest)
    print("All pipe checks passed.")


def methods():
    import tempfile

    h = Helper()
    try:
        h.send("start-replay", captureMethod="invalid", error="bad_request")
        opts = dict(captureAudio=False, fps=120, hdrMode="sdr", codec="hevc")
        for method, cursor in [("auto", False), ("wgc", False), ("dxgi", True)]:
            result = h.send("start-replay", captureMethod=method, includeCursor=cursor, **opts)
            assert result["captureMethod"] == "wgc", result
            h.send("stop-replay")
        with tempfile.TemporaryDirectory() as directory:
            rec = pathlib.Path(directory) / "record.mp4"
            clip = pathlib.Path(directory) / "replay.mp4"
            result = h.send("start-replay", captureMethod="dxgi", **opts)
            assert result["captureMethod"] == "dxgi", result
            result = h.send("start-record", captureMethod="dxgi", outputPath=str(rec),
                            cropW=640, cropH=352, **opts)
            assert result["captureMethod"] == "dxgi", result
            time.sleep(2.5)
            saved = h.send("save-replay", outputPath=str(clip))
            stopped = h.send("stop-record")
            assert stopped["performance"]["captureTarget"] == "region"
            assert saved["performance"]["captureTarget"] == "desktop"
            for r in [saved, stopped, h.send("stop-replay")]:
                print(r["performance"])
                assert r["performance"]["captureMethod"] == "dxgi", r
                assert all(v == 0 for k, v in r["performance"].items() if k.startswith("wgc")), r
                assert r["performance"]["sourceFps"] > 0, r
            video = inspect(rec, 0)
            assert (video["width"], video["height"]) == (640, 352)
            inspect(clip, 0)
    finally:
        h.close()


def capped():
    # Exercise delayed AAC output at the limit, including the final fragment.
    h = Helper()
    path = base / (h.name[-6:] + "-cap.mp4")
    try:
        h.send("start-record", outputPath=str(path), codec="h264", fps=120,
               hdrMode="sdr", maxFileSizeMb=1, captureAudio=True)
        deadline = time.monotonic() + 75
        while h.send("status")["recording"]:
            if time.monotonic() > deadline:
                raise TimeoutError("Recording did not stop at the size cap")
            time.sleep(0.1)
        result = h.send("stop-record")
        assert 0 < path.stat().st_size == result["sizeBytes"] <= 1048576, result
        inspect(path, 1, "h264")
    finally:
        h.close()


def clips():
    # HDR must already be active on the primary output.
    directory = base / ("clips-" + uuid.uuid4().hex[:6])
    directory.mkdir()
    for mode in ("sdr", "auto"):
        path = directory / ("test_hdr.mp4" if mode == "auto" else "test_sdr.mp4")
        data = json.loads(
            subprocess.check_output(
                [exe, "--test-record", "5", path, "--hdr", mode, "--codec", "hevc"]
            )
        )
        print(data)
        assert data["ok"] and data["hdr"] == (mode == "auto"), (
            "Enable HDR on the primary monitor before running --clips"
        )
        assert (
            abs(data["durationSec"] - 5) < 0.05
            and path.stat().st_size == data["sizeBytes"]
        )
        inspect(path, 1, "hevc", mode == "auto")


if __name__ == "__main__":
    if "--long" in sys.argv:
        long_test()
    elif "--methods" in sys.argv:
        methods()
    elif "--cap" in sys.argv:
        capped()
    elif "--clips" in sys.argv:
        clips()
    else:
        test()
