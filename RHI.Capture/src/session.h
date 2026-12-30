#pragma once
#include "video.h"
#include "audio.h"
#include "mp4.h"

namespace cap {
struct Summary {
    Tick duration = 0;
    uint64_t bytes = 0;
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
        return {m.end - m.origin, m.bytes};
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
struct Session {
    Options o;
    bool replay;
    Format fmt;
    Summary summary;
    mutex guard;
    Ring ring;
    Config config;
    atomic<Tick> elapsed{0}, dropped{0};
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
        Screen screen(gpu, o, fmt);
        // HDR capture always uses scRGB. Force-SDR clips to the reference range,
        // whereas explicit tonemapping rolls highlights into that range.
        Converter convert(gpu, fmt, gpu.hdr && !fmt.hdr ? (o.hdrMode == L"tonemap" ? 1 : 2) : 0, screen.uvRect);
        Video video(gpu, o, fmt);
        Audio sound(o, fmt);
        unique_ptr<Movie> movie;
        if (!replay)
            movie = make_unique<Movie>(o.path, fmt);
        vector<Surface> surfaces;
        deque<size_t> busy, available;
        auto emit = [&](Packet p) {
            if (!p.track) {
                available.push_back(busy.front());
                busy.pop_front();
            }
            if (replay) {
                lock_guard lock(guard);
                config.prepare(p, fmt);
                ring.push(p, o);
            } else {
                config.prepare(p, fmt);
                movie->push(p, config);
            }
            if (!p.track && !running && p.key) {
                running = true;
                ready.set_value();
            }
        };
        Tick epoch = now(), lastOutput = epoch, frame = 0, nextKey = 0;
        Tick cutoff = testSeconds * second;
        uint64_t recordCap = (!replay && o.maxFileSizeMb > 0)
            ? uint64_t(double(o.maxFileSizeMb) * 1024.0 * 1024.0 * 0.985)
            : 0;
        Tick period = second / o.fps;
        auto pts = [&](Tick n) { return n * second / o.fps; };
        // No GPU readback. Recycle a surface only after the MFT has emitted its picture.
        while (!stop.stop_requested() && !screen.ended()) {
            auto count = busy.size();
            video.pump(emit);
            if (recordCap && movie && movie->bytes >= recordCap)
                break;
            Tick q = now(), delta = q - epoch;
            if (count > busy.size())
                lastOutput = q;
            if (q - lastOutput > 5 * second)
                fail(L"no_encoder", L"Hardware encoder timed out");
            if (cutoff && delta >= cutoff)
                break;
            elapsed = delta;
            sound.pump(epoch, delta - second / 20, emit);
            if (delta >= pts(frame) && video.credits && busy.size() < 16) {
                Tick due = delta * o.fps / second;
                if (due > frame) {
                    dropped += due - frame;
                    frame = due;
                }
                screen.update();
                if (available.empty()) {
                    available.push_back(surfaces.size());
                    surfaces.push_back(convert.create());
                }
                size_t i = available.front();
                available.pop_front();
                Tick time = pts(frame), dur = pts(frame + 1) - time;
                auto s = convert.run(surfaces[i], screen, time, dur);
                video.send(s.get(), time, dur, time >= nextKey);
                busy.push_back(i);
                if (time >= nextKey)
                    nextKey = time + second * 2;
                ++frame;
            } else {
                Tick wait = clamp<Tick>(pts(frame) - delta, 1000, period);
                LARGE_INTEGER delay;
                delay.QuadPart = -min<Tick>(wait, 30000);
                if (timer.h && SetWaitableTimer(timer, &delay, 0, nullptr, nullptr, FALSE))
                    WaitForSingleObject(timer, 10);
                else
                    Sleep(1);
            }
        }
        Tick duration = cutoff ? min(now() - epoch, cutoff) : now() - epoch;
        video.finish(emit);
        sound.pump(epoch, duration, emit, true);
        if (movie) {
            movie->finish();
            summary = {movie->end - movie->origin, movie->bytes};
        }
        if (!running)
            fail(L"no_encoder", L"No keyframe from hardware encoder");
    }
    Handle timer{
        CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS)};
};
} // namespace cap
