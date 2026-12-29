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
            "replayArmed hdrActive activeCodec",
        )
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
            "recording outputPath hdrActive activeCodec width height",
        )
        print(start)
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
            "outputPath durationSec sizeBytes hdr",
        )
        print(result)
        assert saved.stat().st_size == result["sizeBytes"]
        result = fields(
            h.send("stop-record"), "outputPath durationSec sizeBytes hdr droppedFrames"
        )
        print(result)
        assert rec.stat().st_size == result["sizeBytes"]
        assert not fields(h.send("stop-replay"), "replayArmed")["replayArmed"]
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
    elif "--clips" in sys.argv:
        clips()
    else:
        test()
