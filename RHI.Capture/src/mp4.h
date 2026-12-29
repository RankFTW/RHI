#pragma once
#include "common.h"

namespace cap {
// ISO BMFF with independent moof/mdat pairs. Only the fragment currently being
// written can be lost on termination. No seek or final moov rewrite is needed.
struct Boxes : Bytes {
    void u8(uint64_t x) { push_back(uint8_t(x)); }
    void u16(uint64_t x) {
        u8(x >> 8);
        u8(x);
    }
    void u32(uint64_t x) {
        u16(x >> 16);
        u16(x);
    }
    void u64(uint64_t x) {
        u32(x >> 32);
        u32(x);
    }
    void zero(size_t n) { resize(size() + n); }
    void text(string_view s) { insert(end(), s.begin(), s.end()); }
    void add(span<const uint8_t> s) { insert(end(), s.begin(), s.end()); }
    void patch(size_t pos, size_t n) {
        for (int i = 3; i >= 0; --i) {
            at(pos + i) = uint8_t(n);
            n >>= 8;
        }
    }
    template <class F> void box(string_view id, F fn) {
        size_t begin = size();
        u32(0);
        text(id);
        fn();
        patch(begin, size() - begin);
    }
    void matrix() {
        u32(65536);
        zero(12);
        u32(65536);
        zero(12);
        u32(0x40000000);
    }
};
struct Config {
    map<int, Bytes> headers;
    // Convert Annex B start codes to four-byte lengths. Keep the parameter
    // sets in-band as well as in the init segment, including on replay seeks.
    void prepare(Packet &p, const Format &f) {
        if (p.track)
            return;
        auto &b = *p.data;
        if (f.codec == L"av1") {
            if (p.key || headers.empty()) {
                size_t i = 0;
                while (i < b.size()) {
                    auto begin = i;
                    uint8_t h = b[i++];
                    if (h & 4)
                        ++i;
                    if (!(h & 2))
                        break;
                    size_t len = 0;
                    for (unsigned shift = 0; shift < 56 && i < b.size(); shift += 7) {
                        auto x = b[i++];
                        len |= size_t(x & 127) << shift;
                        if (!(x & 128))
                            break;
                    }
                    if (i > b.size() || len > b.size() - i)
                        break;
                    if (((h >> 3) & 15) == 1) {
                        headers[1] = Bytes(b.begin() + begin, b.begin() + i + len);
                        p.key = true;
                        break;
                    }
                    i += len;
                }
            }
            return;
        }
        bool hevc = f.codec == L"hevc";
        Boxes data;
        data.reserve(b.size() + 32);
        auto nal = [&](size_t first, size_t last) {
            if (first >= last)
                return;
            int kind = hevc ? (b[first] >> 1) & 63 : b[first] & 31;
            if (hevc ? (kind >= 32 && kind <= 34) : (kind == 7 || kind == 8))
                headers[kind] = Bytes(b.begin() + first, b.begin() + last);
            if (hevc ? (kind == 19 || kind == 20) : kind == 5)
                p.key = true;
            data.u32(last - first);
            data.add(span(b).subspan(first, last - first));
        };
        size_t start = 0;
        for (size_t i = 2; i < b.size(); ++i) {
            if (b[i] != 1 || b[i - 1] || b[i - 2])
                continue;
            size_t end = i - 2;
            if (end && !b[end - 1])
                --end;
            if (start)
                nal(start, end);
            start = i + 1;
        }
        if (!start)
            fail(L"no_encoder", L"Expected Annex B hardware video output");
        nal(start, b.size());
        b.swap(data);
    }
    void write(Boxes &b, const Format &f) const {
        auto get = [&](int k) -> const Bytes & {
            auto it = headers.find(k);
            if (it == headers.end() || it->second.size() < 4)
                fail(L"no_encoder", L"Missing encoder sequence header");
            return it->second;
        };
        if (f.codec == L"av1") {
            b.box("av1C", [&] {
                auto &seq = get(1);
                // Hardware MFTs emit single operating point, main profile, 4:2:0.
                b.u8(0x81);
                b.u8(seq.size() > 5 ? seq[5] >> 3 : 0);
                b.u8((f.hdr ? 0x40 : 0) | 0x0c);
                b.u8(0);
                b.add(seq);
            });
        } else if (f.codec == L"h264") {
            b.box("avcC", [&] {
                auto &s = get(7);
                b.u8(1);
                b.u8(s[1]);
                b.u8(s[2]);
                b.u8(s[3]);
                b.u8(255);
                b.u8(225);
                b.u16(s.size());
                b.add(s);
                b.u8(1);
                b.u16(get(8).size());
                b.add(get(8));
            });
        } else {
            b.box("hvcC", [&] {
                auto &s = get(33);
                Bytes rbsp;
                for (size_t i = 2; i < s.size(); ++i) {
                    if (s[i] == 3 && !s[i - 1] && !s[i - 2])
                        continue;
                    rbsp.push_back(s[i]);
                }
                if (rbsp.size() < 13)
                    fail(L"no_encoder", L"Truncated HEVC SPS");
                b.u8(1);
                b.add(span(rbsp).subspan(1, 12));
                b.u16(0xf000);
                b.u8(0xfc);
                b.u8(0xfd);
                b.u8(f.hdr ? 0xfa : 0xf8);
                b.u8(f.hdr ? 0xfa : 0xf8);
                b.u16(0);
                b.u8(15);
                b.u8(3);
                for (int k : {32, 33, 34}) {
                    b.u8(k);
                    b.u16(1);
                    b.u16(get(k).size());
                    b.add(get(k));
                }
            });
        }
        b.box("colr", [&] {
            b.text("nclx");
            b.u16(f.hdr ? 9 : 1);
            b.u16(f.hdr ? 16 : 1);
            b.u16(f.hdr ? 9 : 1);
            b.u8(0);
        });
        if (f.hdr) {
            b.box("clli", [&] {
                b.u16(UINT(f.peak));
                b.u16(UINT(f.average));
            });
            b.box("mdcv", [&] {
                for (auto n : {8500, 39850, 6550, 2300, 35400, 14600, 15635, 16450})
                    b.u16(n);
                b.u32(UINT(f.peak * 10000));
                b.u32(UINT(f.black * 10000));
            });
        }
    }
};
void trackBox(Boxes &b, const Format &f, const Config &config, int track) {
    bool audio = track != 0;
    b.box("trak", [&] {
        b.box("tkhd", [&] {
            b.u32(7);
            b.zero(8);
            b.u32(track + 1);
            b.zero(20);
            b.u16(audio ? 256 : 0);
            b.u16(0);
            b.matrix();
            b.u32(audio ? 0 : f.w * 65536u);
            b.u32(audio ? 0 : f.h * 65536u);
        });
        b.box("mdia", [&] {
            b.box("mdhd", [&] {
                b.zero(12);
                b.u32(audio ? 48000 : second);
                b.u32(0);
                b.u16(0x55c4);
                b.u16(0);
            });
            b.box("hdlr", [&] {
                b.zero(8);
                b.text(audio ? "soun" : "vide");
                b.zero(12);
                b.text(track == 2 ? "Microphone" : audio ? "Audio" : "Video");
                b.u8(0);
            });
            b.box("minf", [&] {
                if (audio)
                    b.box("smhd", [&] { b.zero(8); });
                else
                    b.box("vmhd", [&] {
                        b.u32(1);
                        b.zero(8);
                    });
                b.box("dinf", [&] {
                    b.box("dref", [&] {
                        b.u32(0);
                        b.u32(1);
                        b.box("url ", [&] { b.u32(1); });
                    });
                });
                b.box("stbl", [&] {
                    b.box("stsd", [&] {
                        b.u32(0);
                        b.u32(1);
                        if (audio)
                            b.box("mp4a", [&] {
                                b.zero(6);
                                b.u16(1);
                                b.zero(8);
                                b.u16(2);
                                b.u16(16);
                                b.u32(0);
                                b.u32(48000u << 16);
                                b.box("esds", [&] {
                                    b.u32(0);
                                    b.u8(3);
                                    b.u8(25);
                                    b.u16(track + 1);
                                    b.u8(0);
                                    b.u8(4);
                                    b.u8(17);
                                    b.u8(0x40);
                                    b.u8(0x15);
                                    b.zero(3);
                                    b.u32(192000);
                                    b.u32(192000);
                                    b.u8(5);
                                    b.u8(2);
                                    b.u16(0x1190);
                                    b.u8(6);
                                    b.u8(1);
                                    b.u8(2);
                                });
                            });
                        else
                            b.box(f.codec == L"av1"    ? "av01"
                                  : f.codec == L"h264" ? "avc3"
                                                       : "hev1",
                                  [&] {
                                      b.zero(6);
                                      b.u16(1);
                                      b.zero(16);
                                      b.u16(f.w);
                                      b.u16(f.h);
                                      b.u32(72 << 16);
                                      b.u32(72 << 16);
                                      b.u32(0);
                                      b.u16(1);
                                      b.zero(32);
                                      b.u16(24);
                                      b.u16(0xffff);
                                      config.write(b, f);
                                  });
                    });
                    for (auto id : {"stts", "stsc", "stsz", "stco"})
                        b.box(id, [&] { b.zero(string_view(id) == "stsz" ? 12 : 8); });
                });
            });
        });
    });
}
struct Movie {
    Handle file;
    Tick origin = -1, end = 0;
    uint64_t bytes = 0;
    unsigned sequence = 0;
    vector<Packet> pending;
    Format fmt;
    Movie(const wstring &path, const Format &f) : fmt(f) {
        file.h = CreateFileW(path.c_str(), GENERIC_WRITE | DELETE, FILE_SHARE_READ, nullptr, CREATE_NEW,
                             FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file.h == INVALID_HANDLE_VALUE)
            check(HRESULT_FROM_WIN32(GetLastError()), L"Create MP4", L"io_error");
    }
    ~Movie() {
        if (!bytes && file.h != INVALID_HANDLE_VALUE) {
            // An empty file is never a valid recording. Only remove our own newly created file.
            FILE_DISPOSITION_INFO info{TRUE};
            SetFileInformationByHandle(file, FileDispositionInfo, &info, sizeof(info));
        }
    }
    void write(const Bytes &b) {
        DWORD n = 0;
        if (!WriteFile(file, b.data(), DWORD(b.size()), &n, nullptr) || n != b.size())
            fail(L"io_error", L"Cannot write MP4 fragment");
        bytes += n;
    }
    void init(const Config &config) {
        Boxes b;
        b.box("ftyp", [&] {
            b.text("iso6");
            b.u32(1);
            b.text("iso6isommp41");
        });
        b.box("moov", [&] {
            b.box("mvhd", [&] {
                b.zero(12);
                b.u32(1000);
                b.u32(0);
                b.u32(65536);
                b.u16(256);
                b.zero(10);
                b.matrix();
                b.zero(24);
                b.u32(fmt.audios + 2);
            });
            for (int t = 0; t <= fmt.audios; t++)
                trackBox(b, fmt, config, t);
            b.box("mvex", [&] {
                for (int t = 0; t <= fmt.audios; t++)
                    b.box("trex", [&] {
                        b.u32(0);
                        b.u32(t + 1);
                        b.u32(1);
                        b.zero(12);
                    });
            });
        });
        write(b);
    }
    void flush() {
        if (pending.empty())
            return;
        Boxes b;
        vector<pair<size_t, size_t>> offsets;
        size_t total = 0;
        b.box("moof", [&] {
            b.box("mfhd", [&] {
                b.u32(0);
                b.u32(++sequence);
            });
            for (int t = 0; t <= fmt.audios; t++) {
                auto first = find_if(pending.begin(), pending.end(), [&](auto &p) { return p.track == t; });
                if (first == pending.end())
                    continue;
                b.box("traf", [&] {
                    b.box("tfhd", [&] {
                        b.u32(0x20000);
                        b.u32(t + 1);
                    });
                    b.box("tfdt", [&] {
                        b.u32(1 << 24);
                        Tick dt = first->time - origin;
                        b.u64(t ? (dt * 48000 + second / 2) / second : dt);
                    });
                    b.box("trun", [&] {
                        b.u32(0x701);
                        size_t count = b.size();
                        b.u32(0);
                        offsets.emplace_back(b.size(), total);
                        b.u32(0);
                        int n = 0;
                        for (auto &p : pending)
                            if (p.track == t) {
                                b.u32(t ? 1024 : p.duration);
                                b.u32(p.data->size());
                                b.u32(p.key ? 0x2000000 : 0x1010000);
                                total += p.data->size();
                                ++n;
                            }
                        b.patch(count, n);
                    });
                });
            }
        });
        for (auto [pos, off] : offsets)
            b.patch(pos, b.size() + 8 + off);
        b.u32(total + 8);
        b.text("mdat");
        write(b);
        for (int t = 0; t <= fmt.audios; t++)
            for (auto &p : pending)
                if (p.track == t)
                    write(*p.data);
        pending.clear();
    }
    void push(const Packet &p, const Config &c) {
        if (origin < 0) {
            if (p.track || !p.key)
                return;
            origin = p.time;
            init(c);
        }
        if (p.time < origin)
            return;
        if (!p.track) {
            // trun derives decode timestamps by summing durations. Stretch the
            // preceding frame across any missed capture deadlines.
            auto previous = find_if(pending.rbegin(), pending.rend(), [](const Packet &q) { return !q.track; });
            if (previous != pending.rend())
                previous->duration = p.time - previous->time;
            if (!pending.empty() && (p.key || p.time - pending.front().time >= second))
                flush();
            end = p.time + p.duration;
        }
        pending.push_back(p);
    }
    void finish() {
        if (origin < 0)
            fail(L"capture_failed", L"No video keyframe received");
        flush();
        if (!FlushFileBuffers(file))
            fail(L"io_error", L"MP4 flush failed");
    }
};
} // namespace cap
