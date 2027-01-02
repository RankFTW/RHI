#pragma once
#include "session.h"
#include "screenshot.h"

namespace cap {
void put(JsonObject const &j, const wchar_t *name, bool v) {
    j.Insert(name, JsonValue::CreateBooleanValue(v));
}
template <class T>
    requires is_arithmetic_v<T>
void put(JsonObject const &j, const wchar_t *name, T v) {
    j.Insert(name, JsonValue::CreateNumberValue(double(v)));
}
void put(JsonObject const &j, const wchar_t *name, const wstring &v) {
    j.Insert(name, JsonValue::CreateStringValue(v));
}
void put(JsonObject const &j, const wchar_t *name, const wchar_t *v) {
    put(j, name, wstring(v));
}
JsonObject reply(bool ok = true) {
    JsonObject j;
    put(j, L"v", 1);
    put(j, L"ok", ok);
    return j;
}
JsonObject failure(const Error &e) {
    auto j = reply(false);
    put(j, L"code", e.code);
    put(j, L"error", e.message);
    return j;
}
string line(JsonObject const &j) {
    return winrt::to_string(j.Stringify()) + "\n";
}
bool probe(GPU &g, const wchar_t *codec, bool hdr) {
    try {
        Options o;
        Format f{codec, 1920, 1080, 60, 0, hdr};
        Video v(g, o, f);
        Converter convert(g, f);
        auto surface = convert.create();
        Tick deadline = now() + second;
        bool received = false;
        auto checkPacket = [&](Packet) { received = true; };
        while (!v.credits && now() < deadline) {
            v.pump(checkPacket);
            Sleep(1);
        }
        if (!v.credits)
            return false;
        auto s = sample();
        com_ptr<IMFMediaBuffer> buffer;
        check_hresult(
            MFCreateDXGISurfaceBuffer(__uuidof(ID3D11Texture2D), surface.tex.get(), 0, FALSE, buffer.put()));
        check_hresult(s->AddBuffer(buffer.get()));
        s->SetSampleTime(0);
        s->SetSampleDuration(second / 60);
        v.send(s.get(), 0, second / 60, true);
        v.finish(checkPacket);
        return received;
    } catch (...) {
        return false;
    }
}
JsonObject capabilities() {
    Options o;
    GPU g(o);
    auto j = reply();
    put(j, L"gpuVendor", g.vendor());
    put(j, L"gpuName", g.adapter.Description);
    JsonArray codecs;
    for (auto name : {L"hevc", L"av1", L"h264"})
        if (probe(g, name, false))
            codecs.Append(JsonValue::CreateStringValue(name));
    j.Insert(L"codecs", codecs);
    put(j, L"hdr10Supported", probe(g, L"hevc", true));
    put(j, L"av1Hdr10Supported", probe(g, L"av1", true));
    put(j, L"wgcBorderlessSupported", property(L"IsBorderRequired"));
    return j;
}
JsonObject audioDevices() {
    auto j = reply();
    JsonArray list;
    for (auto &m : microphones()) {
        JsonObject item;
        put(item, L"id", m.id);
        put(item, L"name", m.name);
        put(item, L"isDefault", m.primary);
        list.Append(item);
    }
    j.Insert(L"microphones", list);
    return j;
}
void require(bool valid, const wchar_t *msg = L"Invalid command parameter") {
    if (!valid)
        fail(L"bad_request", msg);
}
wstring str(JsonObject const &r, const wchar_t *key, const wchar_t *fallback = L"") {
    if (!r.HasKey(key))
        return fallback;
    require(r.Lookup(key).ValueType() == JsonValueType::String);
    auto h = r.GetNamedString(key);
    require(h.size() == wcslen(h.c_str()));
    return h.c_str();
}
Tick number(JsonObject const &r, const wchar_t *key, Tick fallback, Tick lo, Tick hi) {
    if (!r.HasKey(key))
        return fallback;
    require(r.Lookup(key).ValueType() == JsonValueType::Number);
    double n = r.GetNamedNumber(key);
    require(n >= double(lo) && n <= double(hi) && floor(n) == n);
    return Tick(n);
}
bool flag(JsonObject const &r, const wchar_t *key, bool fallback) {
    if (!r.HasKey(key))
        return fallback;
    require(r.Lookup(key).ValueType() == JsonValueType::Boolean);
    return r.GetNamedBoolean(key);
}
wstring outputPath(JsonObject const &r, const wchar_t *ext = L".mp4", const wchar_t *msg = L"Expected an MP4 output path") {
    auto path = str(r, L"outputPath");
    size_t elen = wcslen(ext);
    require(path.size() > elen && !_wcsicmp(path.c_str() + path.size() - elen, ext), msg);
    return path;
}
Options options(JsonObject const &r, bool replay, bool isScreenshot = false) {
    Options o;
    o.captureMethod = str(r, L"captureMethod", L"auto");
    require(o.captureMethod == L"auto" || o.captureMethod == L"wgc" || o.captureMethod == L"dxgi",
            L"Unknown capture method");
    o.codec = str(r, L"codec", L"hevc");
    o.hdrMode = str(r, L"hdrMode", L"auto");
    require(o.codec == L"hevc" || o.codec == L"av1" || o.codec == L"h264", L"Unknown codec");
    require(o.hdrMode == L"auto" || o.hdrMode == L"sdr" || o.hdrMode == L"tonemap", L"Unknown HDR mode");
    o.hwnd = reinterpret_cast<HWND>(number(r, L"hwnd", 0, 0, 0x1fffffffffffff));
    o.monitor = int(number(r, L"monitorIndex", 0, 0, 1024));
    o.fps = int(number(r, L"fps", 60, 1, 240));
    o.mbps = int(number(r, L"bitrateMbps", 40, 1, 200));
    o.height = int(number(r, L"maxHeight", 0, 0, 1440));
    require(!o.height || o.height == 1080 || o.height == 1440);
    o.audio = flag(r, L"captureAudio", true);
    o.audioCodec = str(r, L"audioCodec", L"aac");
    require(o.audioCodec == L"aac" || o.audioCodec == L"flac", L"Unknown audioCodec");
    o.audioBitrateKbps = int(number(r, L"audioBitrateKbps", 192, 96, 192));
    o.surround = flag(r, L"surround", false);
    o.fullRange = flag(r, L"fullRange", false);
    o.cursor = flag(r, L"includeCursor", false);
    o.microphone = flag(r, L"captureMic", false);
    o.mic = str(r, L"micDeviceId");
    o.separate = flag(r, L"separateMicTrack", true);
    o.maxFileSizeMb = int(number(r, L"maxFileSizeMb", 0, 0, 102400));
    o.cropX = int(number(r, L"cropX", 0, 0, 32768));
    o.cropY = int(number(r, L"cropY", 0, 0, 32768));
    o.cropW = int(number(r, L"cropW", 0, 0, 32768));
    o.cropH = int(number(r, L"cropH", 0, 0, 32768));
    if (isScreenshot) {
        o.path = outputPath(r, L".png", L"Expected a PNG output path");
    } else if (replay) {
        o.seconds = int(number(r, L"replaySeconds", 60, 15, 300));
        o.memory = int(number(r, L"maxMemoryMb", 1024, 1, 4096));
    } else
        o.path = outputPath(r);
    return o;
}
JsonObject summary(const wstring &path, Summary s, bool hdr, Tick dropped = -1) {
    auto j = reply();
    put(j, L"outputPath", path);
    put(j, L"durationSec", double(s.duration) / second);
    put(j, L"sizeBytes", s.bytes);
    put(j, L"hdr", hdr);
    if (dropped >= 0)
        put(j, L"droppedFrames", dropped);
    return j;
}
void putTargets(JsonObject j, const Session &s) {
    bool region = s.o.cropW > 0 && s.o.cropH > 0;
    put(j, L"requestedTarget", region ? L"region" : s.o.hwnd ? L"window" : L"desktop");
    put(j, L"captureTarget", region ? L"region" : s.windowCapture ? L"window" : L"desktop");
}
JsonObject withPerformance(JsonObject j, const Session &s) {
    JsonObject p;
    auto elapsed = max<Tick>(1, s.elapsed.load());
    auto rate = [elapsed](Tick n) { return round(double(n) * second * 100 / elapsed) / 100; };
    put(p, L"sourceFps", rate(s.incoming.load()));
    put(p, L"dxgiCombinedFrames", s.combined.load());
    put(p, L"wgcBatchedFrames", s.wgc.batched.load());
    put(p, L"wgcEqualTimestamps", s.wgc.equalTimestamps.load());
    put(p, L"wgcRejectedFrames", s.wgc.rejected.load());
    put(p, L"wgcSupersededFrames", s.wgc.superseded.load());
    put(p, L"wgcRetryHits", s.wgcRetryHits.load());
    put(p, L"wgcRetries", s.wgcRetries.load());
    put(p, L"wgcLongIntervals", s.wgc.longIntervals.load());
    put(p, L"wgcMaxIntervalMs", s.wgc.maxInterval.load() / 10000.0);
    put(p, L"captureMethod", s.usingDxgi.load() ? L"dxgi" : L"wgc");
    put(p, L"captureFps", rate(s.captured.load()));
    put(p, L"encodedFps", rate(s.encodedFrames.load()));
    put(p, L"missedFrames", s.dropped.load());
    put(p, L"repeatedFrames", s.repeats.load());
    put(p, L"encoderStalls", s.stalls.load());
    put(p, L"maxWriteMs", s.maxWrite.load() / 10000.0);
    put(p, L"queuePeakPercent", s.peakPercent.load());
    put(p, L"worstFrameMs", s.worstFrame.load() / 10000.0);
    put(p, L"maxArrivalGapMs", s.maxArrivalGap.load() / 10000.0);
    put(p, L"maxPumpGapMs", s.maxPumpGap.load() / 10000.0);
    put(p, L"maxEncoderWaitMs", s.maxEncoderWait.load() / 10000.0);
    auto hold = s.peakHold();
    put(p, L"longestHoldMs", hold.duration / 10000.0);
    put(p, L"holdStartSec", double(hold.start) / second);
    put(p, L"holdPumpGapMs", hold.pumpGap / 10000.0);
    put(p, L"holdEncoderWaitMs", hold.encoderWait / 10000.0);
    putTargets(p, s);
    auto usage = s.usage.snapshot(hold.duration);
    auto percent = [&](const wchar_t *key, double value) {
        if (value >= 0)
            put(p, key, round(value * 100) / 100);
    };
    auto metric = [&](const GpuUsage::Metric &m, const wchar_t *avg, const wchar_t *peak) {
        if (m.samples) {
            percent(avg, m.sum / m.samples);
            percent(peak, m.peak);
        }
    };
    put(p, L"gpuSamples", usage.busy.samples);
    metric(usage.busy, L"gpuBusyAvgPct", L"gpuBusyPeakPct");
    metric(usage.encode, L"gpuEncodeAvgPct", L"gpuEncodePeakPct");
    metric(usage.helper, L"helperGpuAvgPct", L"helperGpuPeakPct");
    metric(usage.render, L"gpu3DAvgPct", L"gpu3DPeakPct");
    metric(usage.helperRender, L"helper3DAvgPct", L"helper3DPeakPct");
    percent(L"holdGpu3DPct", usage.hold.render);
    percent(L"holdHelper3DPct", usage.hold.helperRender);
    percent(L"holdGpuBusyPct", usage.hold.busy);
    percent(L"holdGpuEncodePct", usage.hold.encode);
    percent(L"holdHelperGpuPct", usage.hold.helper);
    j.Insert(L"performance", p);
    return j;
}
struct Commands {
    unique_ptr<Session> record, replay;
    vector<FrozenMonitor> frozen;
    mutex serial;
    atomic<bool> quitting = false;
    void shutdown() {
        if (record)
            record->stop();
        if (replay)
            replay->stop();
        frozen.clear();
    }
    JsonObject status() {
        auto j = reply();
        bool rec = record && !record->done, armed = replay && !replay->done;
        put(j, L"recording", rec);
        put(j, L"replayArmed", armed);
        if (rec)
            put(j, L"recordingPath", record->o.path);
        else
            j.Insert(L"recordingPath", JsonValue::CreateNullValue());
        put(j, L"recordingSeconds", rec ? double(record->elapsed.load()) / second : 0.);
        Tick duration = 0;
        size_t bytes = 0;
        if (armed) {
            lock_guard lock(replay->guard);
            duration = replay->ring.duration();
            bytes = replay->ring.bytes;
        }
        put(j, L"replayBufferedSeconds", double(duration) / second);
        put(j, L"replayMemoryBytes", bytes);
        Session *active = rec ? record.get() : armed ? replay.get() : nullptr;
        put(j, L"hdrActive", active && active->fmt.hdr);
        if (active)
            put(j, L"activeCodec", active->fmt.codec);
        else
            j.Insert(L"activeCodec", JsonValue::CreateNullValue());
        put(j, L"fps", active ? active->fmt.fps : 0);
        put(j, L"droppedFrames", active ? active->dropped.load() : 0);
        return j;
    }
    JsonObject dispatch(JsonObject const &r) {
        lock_guard lock(serial);
        require(!quitting, L"Helper is shutting down");
        require(number(r, L"v", 0, 1, 1) == 1, L"Expected protocol version 1");
        auto cmd = str(r, L"cmd");
        bool start = cmd == L"start-record" || cmd == L"start-replay";
        bool ring = cmd == L"start-replay";
        bool shot = cmd == L"screenshot" || cmd == L"save-frozen";
        bool freeze = cmd == L"freeze-screen";
        for (auto pair : r) {
            auto key = pair.Key();
            wstring_view k = key;
            if (k == L"cmd" || k == L"v")
                continue;
            if (k == L"outputPath" && (cmd == L"start-record" || cmd == L"save-replay" || shot))
                continue;
            if (ring && (k == L"replaySeconds" || k == L"maxMemoryMb"))
                continue;
            if (freeze && k == L"includeCursor")
                continue;
            if ((start || shot) &&
                (k == L"hwnd" || k == L"monitorIndex" || k == L"hdrMode" || k == L"includeCursor" ||
                 k == L"cropX" || k == L"cropY" || k == L"cropW" || k == L"cropH"))
                continue;
            if (start &&
                (k == L"captureMethod" || k == L"codec" || k == L"fps" || k == L"maxHeight" || k == L"bitrateMbps" ||
                 k == L"captureAudio" || k == L"audioCodec" || k == L"audioBitrateKbps" ||
                 k == L"surround" || k == L"fullRange" ||
                 k == L"captureMic" || k == L"micDeviceId" ||
                 k == L"separateMicTrack" || k == L"maxFileSizeMb"))
                continue;
            fail(L"bad_request", L"Unknown parameter");
        }
        auto j = reply();
        if (cmd == L"ping") {
            put(j, L"pid", GetCurrentProcessId());
            put(j, L"protocolVersion", 1);
        } else if (cmd == L"capabilities")
            return capabilities();
        else if (cmd == L"audio-devices")
            return audioDevices();
        else if (cmd == L"status")
            return status();
        else if (freeze) {
            frozen = freezeAllMonitors(flag(r, L"includeCursor", false));
            put(j, L"monitors", int(frozen.size()));
        } else if (cmd == L"clear-frozen") {
            frozen.clear();
        } else if (shot) {
            auto opts = options(r, false, true);
            auto res = (cmd == L"save-frozen")
                ? saveFrozenScreenshot(frozen, opts, opts.path)
                : takeScreenshot(opts, opts.path);
            if (cmd == L"save-frozen")
                frozen.clear();
            put(j, L"outputPath", opts.path);
            put(j, L"width", res.width);
            put(j, L"height", res.height);
            put(j, L"sizeBytes", res.bytes);
            put(j, L"hdr", res.hdr);
        } else if (start) {
            auto &s = ring ? replay : record;
            if (s && !s->done)
                fail(L"busy", L"Session already active");
            s = make_unique<Session>(options(r, ring), ring);
            put(j, L"hdrActive", s->fmt.hdr);
            put(j, L"activeCodec", s->fmt.codec);
            putTargets(j, *s);
            put(j, L"captureMethod", s->usingDxgi.load() ? L"dxgi" : L"wgc");
            if (ring)
                put(j, L"replayArmed", true);
            else {
                put(j, L"recording", true);
                put(j, L"outputPath", s->o.path);
                put(j, L"width", s->fmt.w);
                put(j, L"height", s->fmt.h);
            }
        } else if (cmd == L"stop-record" || cmd == L"stop-replay") {
            bool isReplay = cmd == L"stop-replay";
            auto s = move(isReplay ? replay : record);
            if (!s)
                fail(L"not_active", L"No active session");
            s->stop();
            s->verify();
            if (!isReplay)
                return withPerformance(summary(s->o.path, s->summary, s->fmt.hdr, s->dropped.load()), *s);
            put(j, L"replayArmed", false);
            return withPerformance(j, *s);
        } else if (cmd == L"save-replay") {
            if (!replay)
                fail(L"not_active", L"Replay is not armed");
            replay->verify();
            auto path = outputPath(r);
            auto result = async(launch::async, [snap = replay->snapshot(), path]() mutable {
                              return snap.save(path);
                          }).get();
            replay->maxWrite = max(replay->maxWrite.load(), result.maxWrite);
            return withPerformance(summary(path, result, replay->fmt.hdr), *replay);
        } else if (cmd == L"quit") {
            shutdown();
            quitting = true;
            if (record)
                record->verify();
            if (replay)
                replay->verify();
        } else
            fail(L"bad_request", L"Unknown command");
        return j;
    }
};
} // namespace cap
