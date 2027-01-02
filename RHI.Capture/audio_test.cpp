// Packet timing regression checks. No sound device or microphone required.
#include "src/video.h"
#include "src/audio.h"
#include <cassert>

using namespace cap;

int main() {
    // A packet can straddle an integer sample boundary in QPC while its
    // device position remains exact. Never add a zero or skip a sample.
    AudioTimeline t;
    Tick expected = 0;
    for (int n = 0; n < 1000; ++n) {
        auto read = [n](int i) {
            assert(i >= 0 && i < 480);
            return Frame{float(n * 480 + i)};
        };
        t.append(n * 100000LL + (n % 2 ? -45 : 45), n * 480, 480, rate, 0, read,
                 [&](Tick index, Frame f) {
                     assert(index == expected && f[0] == float(expected));
                     ++expected;
                 });
    }
    assert(expected == 480000);
    auto constant = [](int) { return Frame{1.f}; };
    auto check = [&](Tick i, Frame f) { assert(i == expected++ && f[0] == 1.f); };
    t.append(999 * second, 480000, 480, rate, AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR, constant, check);
    expected = 12 * rate;
    t.append(12 * second, 12 * rate, 480, rate, AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY, constant, check);
    assert(expected == 12 * rate + 480);

    // Fractional resampling must interpolate across packet boundaries.
    // Exercise both clock drift directions over ten minutes per endpoint.
    for (int hz : {44100, 48000, 96000}) {
        AudioTimeline clock;
        int frames = hz / 100;
        Tick count = 0;
        Tick period = hz == 44100 ? 99990 : 100010;
        for (int n = 0; n < 60000; ++n) {
            auto read = [frames](int i) {
                assert(i >= 0 && i < frames);
                return Frame{1.f};
            };
            clock.append(n * period, n * frames, frames, hz, 0, read, [&](Tick i, Frame f) {
                assert(i == count++ && f[0] == 1.f);
            });
        }
        assert(abs(count - 60000 * period * rate / second) < 10);
    }

    // Verify 5.1 AAC (6-channel) initializes and encodes without falling back to stereo.
    winrt::init_apartment(winrt::apartment_type::multi_threaded);
    check_hresult(MFStartup(MF_VERSION));
    for (int kbps : {128, 192}) {
        Aac enc(1, L"aac", kbps, 6);
        assert(!enc.isFlac);
        assert(enc.channels == 6);
        vector<int16_t> pcm(block * 6, 0);
        int emitted = 0;
        auto emit = [&](Packet &&) { ++emitted; };
        for (int b = 0; b < 4; ++b)
            enc.feed(pcm.data(), pcm.size(), b * block, emit);
        enc.finish(emit);
        assert(emitted > 0);
    }
    MFShutdown();
}
