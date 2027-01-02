#pragma once
#include "video.h"
#include "gpu_usage.h"
#include "audio.h"
#include "mp4.h"

namespace cap {
// Cover 25 ms of encoder backpressure at 120 fps. The third slot is
// allocated on demand and still counts against the shared surface limit.
constexpr size_t pendingLimit(int fps) {
    return fps >= 120 ? 3u : 2u;
}
static_assert(pendingLimit(60) == 2 && pendingLimit(119) == 2 && pendingLimit(120) == 3 &&
              pendingLimit(240) == 3);

struct Summary {
    Tick duration = 0;
    uint64_t bytes = 0;
    Tick maxWrite = 0;
};
struct Snapshot {
    Format fmt;
    Config config;
    vector<Packet> packets;
    Summary save(const wstring &path) {
        if (packets.empty())
            fail(L"not_active", L"No replay keyframe buffered yet");
        Movie m(path, fmt);
        for (auto &p : packets)
            m.push(p, config);
        m.finish();
        return {m.end - m.origin, m.bytes, m.maxWrite};
    }
};
struct Ring {
    deque<Packet> packets;
    size_t bytes = 0;
    Tick newest = 0;
    array<Tick, 3> through{};
    void push(const Packet &p, const Options &o) {
        if (packets.empty() && (p.track || !p.key))
            return;
        through[p.track] = p.time + p.duration;
        if (!p.track)
            newest = through[0];
        packets.push_back(p);
        bytes += p.data->size();
        size_t limit = size_t(o.memory) * 1024 * 1024;
        if (o.maxFileSizeMb > 0) {
            size_t fileCap = size_t(double(o.maxFileSizeMb) * 1024.0 * 1024.0 * 0.985);
            if (fileCap > 0 && fileCap < limit)
                limit = fileCap;
        }
        // Keep 2s of GOP headroom so popping the oldest keyframe doesn't trim a 30s clip down to 28s
        while (!packets.empty() &&
               (bytes > limit || newest - packets.front().time > (o.seconds + 2) * second ||
                packets.front().track || !packets.front().key)) {
            bytes -= packets.front().data->size();
            packets.pop_front();
        }
    }
    Tick duration() const { return packets.empty() ? 0 : newest - packets.front().time; }
};
// A recording owns its file until the writer has drained. Replay snapshots
// already write on a separate worker and do not need another queue.
struct RecordingWriter {
    Movie movie;
    Config config;
    const size_t frameLimit;
    static constexpr size_t byteLimit = 96 * 1024 * 1024;
    const uint64_t cap;
    atomic<bool> full{false};
    mutex guard;
    condition_variable changed;
    array<deque<Packet>, 3> tracks;
    size_t bytes = 0, frames = 0, peak = 0;
    bool started = false, closing = false, pressure = false;
    exception_ptr error;
    jthread worker;

    RecordingWriter(const Options &o, const Format &fmt)
        : movie(o.path, fmt), frameLimit(2 * o.fps),
          cap(uint64_t(o.maxFileSizeMb) * 1024 * 1024), worker([this] { run(); }) {}
    ~RecordingWriter() { close(); }

    void close() {
        if (!worker.joinable())
            return;
        {
            lock_guard lock(guard);
            closing = true;
        }
        changed.notify_all();
        worker.join();
    }
    void finish() {
        close();
        if (error)
            rethrow_exception(error);
    }
    bool push(Packet p) {
        // Verify the first keyframe before reporting success to the caller.
        // After this handoff the writer alone owns the codec configuration.
        if (!started) {
            if (p.track)
                return false;
            config.prepare(p, movie.fmt);
            if (!p.key)
                return false;
            started = true;
        }
        size_t n = p.data->size();
        if (n > byteLimit)
            fail(L"io_error", L"Encoded sample exceeds recording buffer");
        unique_lock lock(guard);
        while (!error && !full && (bytes + n > byteLimit || (!p.track && frames >= frameLimit))) {
            // The producer may hold the very packet needed to interleave audio.
            // Allow the writer to make progress even with a missing track.
            pressure = true;
            changed.notify_one();
            changed.wait(lock);
        }
        pressure = false;
        if (error)
            rethrow_exception(error);
        if (full)
            return false;
        bytes += n;
        frames += !p.track;
        peak = max({peak, (bytes * 100 + byteLimit - 1) / byteLimit,
                    (frames * 100 + frameLimit - 1) / frameLimit});
        tracks[cap ? p.track : 0].push_back(move(p));
        lock.unlock();
        changed.notify_one();
        return true;
    }
    // AAC/FLAC can arrive well after video. With a size cap, merge the
    // tracks by presentation time so the final fragment ends in sync.
    int nextTrack() const {
        if (movie.origin < 0 && !tracks[0].empty())
            return 0; // The first keyframe sets the origin for all tracks.
        int best = -1;
        for (int i = 0; i <= (cap ? movie.fmt.audios : 0); ++i) {
            if (tracks[i].empty()) {
                if (!closing && !pressure)
                    return -1;
            } else if (best < 0 || tracks[i].front().time < tracks[best].front().time)
                best = i;
        }
        return best;
    }
    void run() noexcept {
        try {
            for (;;) {
                unique_lock lock(guard);
                changed.wait(lock, [&] { return closing || nextTrack() >= 0; });
                int track = nextTrack();
                if (track < 0)
                    break;
                Packet p = move(tracks[track].front());
                tracks[track].pop_front();
                auto n = p.data->size();
                lock.unlock();
                if (movie.origin >= 0)
                    config.prepare(p, movie.fmt);
                // Include queued fragment payload and sample headers, leaving room
                // for the final moof. Never use lagging on-disk size as a stop signal.
                if (cap && movie.bytes + movie.pendingBytes + p.data->size() + 4096 > cap) {
                    lock.lock();
                    full = true;
                    changed.notify_all();
                    break;
                }
                movie.push(p, config);
                lock.lock();
                bytes -= n;
                frames -= !p.track;
                lock.unlock();
                changed.notify_one();
            }
            movie.finish();
        } catch (...) {
            lock_guard lock(guard);
            error = current_exception();
            changed.notify_all();
        }
    }
};
struct Session {
    Options o;
    bool replay;
    Format fmt;
    Summary summary;
    mutex guard;
    Ring ring;
    Config config;
    atomic<Tick> elapsed{0}, dropped{0};
    // The pipe can sample these counters while a replay is still running.
    WgcStats wgc;
    GpuUsage usage;
    bool windowCapture = false;
    atomic<Tick> wgcRetries{0}, wgcRetryHits{0};
    atomic<bool> usingDxgi{false};
    atomic<Tick> combined{0}, incoming{0}, captured{0}, encodedFrames{0}, repeats{0}, stalls{0}, worstFrame{0};
    atomic<Tick> maxWrite{0}, peakPercent{0};
    atomic<Tick> maxArrivalGap{0}, maxPumpGap{0}, maxEncoderWait{0};
    struct Hold {
        Tick duration = 0, start = 0, pumpGap = 0, encoderWait = 0;
    };
    mutable mutex holdGuard;
    Hold longestHold;
    Hold peakHold() const {
        lock_guard lock(holdGuard);
        return longestHold;
    }
    atomic<bool> done{false};
    Error error{};
    promise<void> ready;
    jthread worker;
    Session(Options opts, bool replayMode, int testSeconds = 0) : o(move(opts)), replay(replayMode) {
        auto start = ready.get_future();
        worker = jthread([this, testSeconds](stop_token stop) {
            bool running = false;
            try {
                Apartment apartment;
                run(stop, running, testSeconds);
            } catch (...) {
                error = caught();
                logError(error);
                if (!running)
                    ready.set_exception(current_exception());
            }
            done = true;
        });
        start.get();
    }
    ~Session() { stop(); }
    void stop() {
        worker.request_stop();
        if (worker.joinable())
            worker.join();
    }
    void verify() const {
        if (done && !error.code.empty())
            throw error;
    }
    Snapshot snapshot() {
        lock_guard lock(guard);
        // AAC buffers a few frames internally. End at the last timestamp common
        // to all tracks, so the saved clip has no silent tail or partial audio block.
        Tick end = *min_element(ring.through.begin(), ring.through.begin() + fmt.audios + 1);
        Snapshot result{fmt, config, {}};
        for (const auto &p : ring.packets)
            if (p.time < end)
                result.packets.push_back(p);
        return result;
    }
    void run(stop_token stop, bool &running, int testSeconds) {
        GPU gpu(o);
        Screen screen(gpu, o, fmt, true);
        windowCapture = screen.windowCapture;
        screen.startReader();
        // HDR capture always uses scRGB. Force-SDR clips to the reference range,
        // whereas explicit tonemapping rolls highlights into that range.
        Converter convert(gpu, fmt, screen.linearInput && !fmt.hdr ? (gpu.hdr && o.hdrMode == L"tonemap" ? 1 : 2) : 0, screen.uvRect);
        Video video(gpu, o, fmt);
        // Allocate and wrap the first input before starting either media clock.
        // The reader keeps collecting pictures while the encoder initializes.
        vector<Surface> surfaces;
        surfaces.push_back(convert.create());
        deque<size_t> busy, available{0};
        auto firstSample = convert.wrap(surfaces.front(), 0, second / o.fps);
        Audio sound(o, fmt);
        unique_ptr<RecordingWriter> writer;
        if (!replay)
            writer = make_unique<RecordingWriter>(o, fmt);
        auto emit = [&](Packet p) {
            if (!p.track) {
                ++encodedFrames;
                available.push_back(busy.front());
                busy.pop_front();
            }
            if (replay) {
                lock_guard lock(guard);
                config.prepare(p, fmt);
                ring.push(p, o);
            } else if (!writer->push(move(p))) {
                return;
            }
            if (!running && (!replay || (!p.track && p.key))) {
                running = true;
                ready.set_value();
            }
        };
        // Wait for the first hardware input request before selecting frame
        // zero. Setup latency must not count as missed video or recorded audio.
        Tick startupDeadline = now() + 5 * second;
        while (!video.credits) {
            video.pump(emit);
            if (video.credits)
                break;
            if (stop.stop_requested() || screen.ended() || now() >= startupDeadline)
                fail(L"no_encoder", L"Hardware encoder did not request input");
            Sleep(1);
        }
        video.set(CODECAPI_AVEncVideoForceKeyFrame, 1);
        Tick frame = 0, nextKey = 2 * second;
        const size_t maxPending = pendingLimit(o.fps);
        // Pending and submitted samples share the same 16-surface budget.
        struct Prepared {
            com_ptr<IMFSample> sample;
            size_t surface;
            Tick time, duration;
        };
        deque<Prepared> pending;
        auto submit = [&] {
            while (video.credits && !pending.empty()) {
                auto &p = pending.front();
                video.send(p.sample.get(), p.time, p.duration, p.time >= nextKey);
                busy.push_back(p.surface);
                if (p.time >= nextKey)
                    nextKey = p.time + second * 2;
                pending.pop_front();
            }
        };
        bool blocked = false, switched = false;
        auto sampler = usage.start(gpu.adapter.AdapterLuid);
        Tick initialFrames = screen.beginMeasurement(wgc, o.fps);
        Tick epoch = now(), lastOutput = epoch;
        Tick previousPts = -1, selectedAt = -1, blockedAt = 0;
        Tick lastPump = epoch, lastArrival = epoch, lastCount = initialFrames;
        Tick peak = 0, pumpGap = 0, encoderWait = 0;
        // Track source activity independently of MP4 timestamps. Repeated samples
        // still advance output time, even during a prolonged capture interruption.
        auto measureHold = [&](Tick end) {
            if (selectedAt >= 0 && end - selectedAt > peak) {
                peak = end - selectedAt;
                lock_guard lock(holdGuard);
                longestHold = {peak, selectedAt, pumpGap, encoderWait};
                usage.noteHold(epoch + selectedAt, epoch + end);
            }
        };
        Tick cutoff = testSeconds * second;
        Tick period = second / o.fps;
        auto pts = [&](Tick n) { return n * second / o.fps; };
        // No GPU readback. Recycle a surface only after the MFT has emitted its picture.
        while (!stop.stop_requested() && !screen.ended()) {
            screen.pump(o);
            combined = screen.combined();
            Tick pumped = now();
            pumpGap = max(pumpGap, pumped - lastPump);
            if (pumpGap > maxPumpGap.load())
                maxPumpGap = pumpGap;
            lastPump = pumped;
            switched |= usingDxgi.load() && !screen.dxgi();
            usingDxgi = screen.dxgi();
            auto observed = screen.incoming();
            if (observed != lastCount) {
                maxArrivalGap = max(maxArrivalGap.load(), pumped - lastArrival);
                lastArrival = pumped;
                lastCount = observed;
                incoming = observed - initialFrames;
            }
            auto count = busy.size();
            video.pump(emit);
            if (writer && writer->full)
                break;
            Tick q = now(), delta = q - epoch;
            if (count > busy.size())
                lastOutput = q;
            if (q - lastOutput > 5 * second)
                fail(L"no_encoder", L"Hardware encoder timed out");
            if (cutoff && delta >= cutoff)
                break;
            elapsed = delta;
            // Prioritise video at its deadline, including when the audio
            // encoder has packets to drain on this iteration.
            if (blocked && video.credits && busy.size() < 16) {
                encoderWait += q - blockedAt;
                maxEncoderWait = max(maxEncoderWait.load(), q - blockedAt);
                blocked = false;
            }
            submit();
            if (!blocked && delta >= pts(frame) && (!video.credits || busy.size() >= 16)) {
                ++stalls;
                blockedAt = q;
                blocked = true;
            }
            if (delta >= pts(frame) && pending.size() < maxPending && busy.size() + pending.size() < 16) {
                // Invert floor(n * second / fps) exactly at fractional boundaries.
                Tick due = ((delta + 1) * o.fps - 1) / second;
                if (due > frame) {
                    dropped += due - frame;
                    frame = due;
                }
                Tick time = pts(frame), dur = pts(frame + 1) - time;
                bool justChanged = previousPts >= 0 && selectedAt == previousPts;
                if (previousPts >= 0)
                    worstFrame = max(worstFrame.load(), time - previousPts);
                previousPts = time;
                measureHold(time);
                unique_lock dispatch(*gpu.dispatch);
                bool fresh = screen.update(epoch + time, period) || !captured.load() || switched;
                switched = false;
                // A WGC delivery can just miss its slot. Retry once after a
                // fresh picture, only while the encoder is idle. Anchor the
                // cutoff to the original deadline so lateness cannot accrue.
                if (!fresh && justChanged && !screen.dxgi() && !blocked && busy.empty() &&
                    pending.empty() && video.credits && timer.h) {
                    Tick grace = min<Tick>(period / 5, 15000);
                    Tick remaining = epoch + time + grace - now();
                    if (remaining > 0) {
                        dispatch.unlock();
                        LARGE_INTEGER delay;
                        delay.QuadPart = -remaining;
                        bool armed = SetWaitableTimer(timer, &delay, 0, nullptr, nullptr, FALSE);
                        if (armed) {
                            ++wgcRetries;
                            screen.waitForFrame(timer.h);
                        }
                        dispatch.lock();
                        if (armed && screen.update(epoch + time, period)) {
                            ++wgcRetryHits;
                            fresh = true;
                        }
                    }
                }
                if (fresh) {
                    selectedAt = time;
                    pumpGap = encoderWait = 0;
                    ++captured;
                } else {
                    ++repeats;
                }
                if (available.empty()) {
                    available.push_back(surfaces.size());
                    surfaces.push_back(convert.create());
                }
                // With no outstanding samples the last returned surface
                // still contains the previous picture. Only retimestamp it.
                bool reuse = !fresh && busy.empty() && pending.empty();
                size_t i = available.back();
                available.pop_back();
                if (!reuse)
                    convert.convert(surfaces[i], screen);
                dispatch.unlock();
                auto s = time == 0 ? move(firstSample) : convert.wrap(surfaces[i], time, dur);
                pending.push_back({move(s), i, time, dur});
                submit();
                ++frame;
                sound.pump(epoch, now() - epoch - second / 20, emit);
            } else {
                sound.pump(epoch, delta - second / 20, emit);
                // Audio work may have consumed the remaining time budget.
                Tick remaining = pts(frame) - (now() - epoch);
                if (remaining <= 0 && !blocked && pending.empty())
                    continue;
                Tick wait = clamp<Tick>(remaining, 1000, period);
                if (!pending.empty())
                    wait = min<Tick>(wait, second / 2000);
                LARGE_INTEGER delay;
                // Independent readers keep collecting while the encoder is idle.
                Tick poll = busy.empty() && pending.empty() ? 50000 : (screen.dxgi() ? 20000 : 30000);
                delay.QuadPart = -min(wait, poll);
                if (timer.h && SetWaitableTimer(timer, &delay, 0, nullptr, nullptr, FALSE)) {
                    WaitForSingleObject(timer.h, 10);
                } else
                    Sleep(1);
            }
        }
        screen.endMeasurement();
        Tick duration = cutoff ? min(now() - epoch, cutoff) : now() - epoch;
        maxArrivalGap = max(maxArrivalGap.load(), epoch + duration - lastArrival);
        if (blocked) {
            encoderWait += epoch + duration - blockedAt;
            maxEncoderWait = max(maxEncoderWait.load(), epoch + duration - blockedAt);
        }
        measureHold(duration);
        sampler.request_stop();
        elapsed = duration;
        // Submit already timed frames before signalling end of stream.
        Tick flushUntil = now() + 3 * second;
        while (!pending.empty() && !(writer && writer->full)) {
            video.pump(emit);
            submit();
            if (!pending.empty()) {
                if (now() >= flushUntil)
                    fail(L"no_encoder", L"Hardware encoder timed out");
                Sleep(1);
            }
        }
        video.finish(emit);
        sound.pump(epoch, duration, emit, true);
        if (writer) {
            writer->finish();
            auto &movie = writer->movie;
            maxWrite = movie.maxWrite;
            peakPercent = writer->peak;
            summary = {movie.end - movie.origin, movie.bytes, movie.maxWrite};
        }
        if (!running)
            fail(L"no_encoder", L"No keyframe from hardware encoder");
    }
    Handle timer{
        CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS)};
};
} // namespace cap
