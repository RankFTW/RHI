#pragma once
#include "common.h"
#include <pdh.h>
#include <pdhmsg.h>
#include <condition_variable>
#pragma comment(lib, "pdh.lib")

namespace cap {
// A PDH instance is one process on one physical engine. Sum processes
// per engine before taking the maximum. Parallel engines must not be added.
struct EngineUsage {
    double busy = -1, encode = -1, helper = -1, render = -1, helperRender = -1;
};
inline EngineUsage engineUsage(span<const PDH_FMT_COUNTERVALUE_ITEM_W> items, LUID adapter, DWORD pid) {
    struct Engine {
        double total = 0, helper = -1;
        bool encode = false, render = false;
    };
    map<pair<unsigned, unsigned>, Engine> engines;
    for (const auto &item : items) {
        const auto &v = item.FmtValue;
        if (!item.szName || (v.CStatus != PDH_CSTATUS_VALID_DATA && v.CStatus != PDH_CSTATUS_NEW_DATA) ||
            !isfinite(v.doubleValue) || v.doubleValue < 0)
            continue;
        unsigned process, hi, lo, physical, index;
        wchar_t type[64]{};
        if (swscanf_s(item.szName, L"pid_%u_luid_0x%x_0x%x_phys_%u_eng_%u_engtype_%63ls",
                      &process, &hi, &lo, &physical, &index, type, unsigned(size(type))) != 6 ||
            hi != unsigned(adapter.HighPart) || lo != adapter.LowPart)
            continue;
        auto &e = engines[{physical, index}];
        e.total += v.doubleValue;
        if (process == pid)
            e.helper = max(0., e.helper) + v.doubleValue;
        e.render |= _wcsicmp(type, L"3D") == 0;
        e.encode |= _wcsicmp(type, L"VideoEncode") == 0;
    }
    EngineUsage result;
    for (const auto &[key, e] : engines) {
        result.busy = max(result.busy, min(100., e.total));
        if (e.encode)
            result.encode = max(result.encode, min(100., e.total));
        if (e.render) {
            result.render = max(result.render, min(100., e.total));
            result.helperRender = max(result.helperRender, min(100., e.helper));
        }
        result.helper = max(result.helper, min(100., e.helper));
    }
    return result;
}

struct GpuUsage {
    struct Metric {
        double sum = 0, peak = 0;
        uint64_t samples = 0;
        void add(double value) {
            if (value < 0)
                return;
            ++samples;
            sum += value;
            peak = max(peak, value);
        }
    };
    struct Stats {
        Metric busy, encode, helper, render, helperRender;
        EngineUsage hold;
    };
    mutable mutex guard;
    Stats stats;
    Tick holdBegin = 0, holdEnd = 0, lastBegin = 0, lastEnd = 0;
    EngineUsage last;

    void noteHold(Tick start, Tick end) {
        lock_guard lock(guard);
        if (start != holdBegin)
            stats.hold = {};
        holdBegin = start;
        holdEnd = end;
        matchHold();
    }
    void matchHold() {
        if (lastBegin < holdEnd && lastEnd > holdBegin && stats.hold.busy < 0)
            stats.hold = last;
    }
    void add(Tick begin, Tick end, EngineUsage current) {
        lock_guard lock(guard);
        stats.busy.add(current.busy);
        stats.encode.add(current.encode);
        stats.helper.add(current.helper);
        stats.render.add(current.render);
        stats.helperRender.add(current.helperRender);
        lastBegin = begin;
        lastEnd = end;
        last = current;
        matchHold();
    }
    Stats snapshot(Tick duration) const {
        lock_guard lock(guard);
        auto copy = stats;
        // A live replay can advance between the hold and usage snapshots.
        if (holdEnd - holdBegin != duration)
            copy.hold = {};
        return copy;
    }

    // No polling on capture, encoder or UI threads. A short session or
    // unavailable counter produces absent metrics, never invented zeroes.
    void collect(stop_token stop, LUID adapter) {
        struct Query {
            PDH_HQUERY h{};
            ~Query() { if (h) PdhCloseQuery(h); }
        } query;
        PDH_HCOUNTER counter{};
        if (PdhOpenQueryW(nullptr, 0, &query.h) ||
            PdhAddEnglishCounterW(query.h, L"\\GPU Engine(*)\\Utilization Percentage", 0, &counter) ||
            PdhCollectQueryData(query.h))
            return;
        Tick begin = now();
        vector<BYTE> buffer;
        condition_variable_any wake;
        mutex waitGuard;
        unique_lock waitLock(waitGuard);
        while (!stop.stop_requested()) {
            wake.wait_for(waitLock, stop, 1s, [] { return false; });
            if ((stop.stop_requested() && now() - begin < second / 4) || PdhCollectQueryData(query.h))
                break;
            Tick end = now();
            for (int attempt = 0; attempt < 3; ++attempt) {
                DWORD bytes = DWORD(buffer.size()), count = 0;
                auto items = reinterpret_cast<PDH_FMT_COUNTERVALUE_ITEM_W *>(buffer.data());
                auto status = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, &bytes, &count, items);
                if (status == PDH_MORE_DATA) {
                    // A nonempty but undersized buffer can return an unreliable size.
                    if (!buffer.empty())
                        vector<BYTE>().swap(buffer);
                    else
                        buffer.resize(bytes);
                    continue;
                }
                if (!status)
                    add(begin, end, engineUsage({items, count}, adapter, GetCurrentProcessId()));
                break;
            }
            begin = end;
        }
    }
    jthread start(LUID adapter) {
        try {
            return jthread([this, adapter](stop_token stop) {
                try {
                    collect(stop, adapter);
                } catch (const exception &e) {
                    cerr << "GPU sampling stopped: " << e.what() << endl;
                }
            });
        } catch (const system_error &e) {
            cerr << "GPU sampling unavailable: " << e.what() << endl;
            return {};
        }
    }
};
} // namespace cap
