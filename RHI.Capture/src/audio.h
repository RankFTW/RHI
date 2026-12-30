#pragma once
#include "common.h"
namespace cap {
com_ptr<IMMDeviceEnumerator> devices() {
    com_ptr<IMMDeviceEnumerator> d;
    check(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, IID_PPV_ARGS(d.put())),
          L"Audio endpoints");
    return d;
}
wstring endpointId(IMMDevice *dev) {
    LPWSTR id = nullptr;
    check_hresult(dev->GetId(&id));
    wstring result = id;
    CoTaskMemFree(id);
    return result;
}
struct Microphone {
    wstring id, name;
    bool primary;
};
vector<Microphone> microphones() {
    vector<Microphone> result;
    auto d = devices();
    com_ptr<IMMDevice> primary;
    d->GetDefaultAudioEndpoint(eCapture, eConsole, primary.put());
    wstring def = primary ? endpointId(primary.get()) : L"";
    com_ptr<IMMDeviceCollection> list;
    check_hresult(d->EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, list.put()));
    UINT n = 0;
    list->GetCount(&n);
    for (UINT i = 0; i < n; ++i) {
        com_ptr<IMMDevice> dev;
        check_hresult(list->Item(i, dev.put()));
        auto id = endpointId(dev.get());
        com_ptr<IPropertyStore> props;
        check_hresult(dev->OpenPropertyStore(STGM_READ, props.put()));
        PROPVARIANT v{};
        static constexpr PROPERTYKEY friendly = {
            {0xa45c254e, 0xdf1c, 0x4efd, {0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0}}, 14};
        props->GetValue(friendly, &v);
        result.push_back({id, v.vt == VT_LPWSTR ? wstring(v.pwszVal) : id, id == def});
        PropVariantClear(&v);
    }
    return result;
}
constexpr int rate = 48000, block = 1024;
using Stereo = array<float, 2>;
struct Input {
    com_ptr<IAudioClient> client;
    com_ptr<IAudioCaptureClient> capture;
    deque<Stereo> queue;
    Tick first = 0;
    int inputRate = 0, channels = 0, stride = 0, bits = 0;
    bool floating = false;
    Input(bool mic, const wstring &id) {
        auto d = devices();
        com_ptr<IMMDevice> dev;
        if (mic && !id.empty()) {
            check(d->GetDevice(id.c_str(), dev.put()), L"Selected microphone");
            com_ptr<IMMEndpoint> endpoint = dev.as<IMMEndpoint>();
            EDataFlow flow;
            check_hresult(endpoint->GetDataFlow(&flow));
            if (flow != eCapture)
                fail(L"bad_request", L"Expected microphone endpoint");
        } else
            check(d->GetDefaultAudioEndpoint(mic ? eCapture : eRender, eConsole, dev.put()),
                  mic ? L"Default microphone" : L"Default output");
        check(dev->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, client.put_void()),
              L"WASAPI activation");
        WAVEFORMATEX *mix = nullptr;
        check_hresult(client->GetMixFormat(&mix));
        inputRate = mix->nSamplesPerSec;
        channels = mix->nChannels;
        stride = mix->nBlockAlign;
        bits = mix->wBitsPerSample;
        floating = mix->wFormatTag == WAVE_FORMAT_IEEE_FLOAT ||
                   (mix->wFormatTag == WAVE_FORMAT_EXTENSIBLE &&
                    reinterpret_cast<WAVEFORMATEXTENSIBLE *>(mix)->SubFormat == MFAudioFormat_Float);
        HRESULT hr = client->Initialize(AUDCLNT_SHAREMODE_SHARED, mic ? 0 : AUDCLNT_STREAMFLAGS_LOOPBACK,
                                        second / 4, 0, mix, nullptr);
        CoTaskMemFree(mix);
        check(hr, L"WASAPI initialization");
        if ((floating && bits != 32) || (bits != 16 && bits != 24 && bits != 32) || channels < 1 || !inputRate)
            fail(L"capture_failed", L"Unsupported WASAPI sample format");
        check_hresult(client->GetService(IID_PPV_ARGS(capture.put())));
        check(client->Start(), mic ? L"Microphone access" : L"Loopback capture");
    }
    ~Input() {
        if (client)
            client->Stop();
    }
    float value(BYTE *p) const {
        if (floating) {
            float v;
            memcpy(&v, p, 4);
            return isfinite(v) ? v : 0.f;
        }
        int32_t x = 0;
        memcpy(reinterpret_cast<BYTE *>(&x) + 4 - bits / 8, p, bits / 8);
        return x / 2147483648.f;
    }
    // WASAPI timestamps use the same 100 ns QPC domain as the video clock.
    // Place packets on the 48 kHz timeline, filling real gaps (including idle loopback) with silence.
    void poll(Tick epoch) {
        for (;;) {
            BYTE *data;
            UINT frames;
            DWORD flags;
            UINT64 pos, qpc;
            HRESULT hr = capture->GetBuffer(&data, &frames, &flags, &pos, &qpc);
            if (hr == AUDCLNT_S_BUFFER_EMPTY)
                break;
            check(hr, L"WASAPI read");
            Tick t = (flags & AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR) ? now() - Tick(frames) * second / inputRate
                                                                   : Tick(qpc);
            Tick start = (t - epoch) * rate / second;
            Tick count = ((t - epoch + Tick(frames) * second / inputRate) * rate / second) - start;
            auto read = [&](int i, int channel) {
                if (flags & AUDCLNT_BUFFERFLAGS_SILENT)
                    return 0.f;
                return value(data + i * stride + min(channel, channels - 1) * bits / 8);
            };
            auto readStereo = [&](int i) -> Stereo {
                if (flags & AUDCLNT_BUFFERFLAGS_SILENT)
                    return {0.f, 0.f};
                if (channels == 1) {
                    float m = read(i, 0);
                    return {m, m};
                }
                if (channels == 2)
                    return {read(i, 0), read(i, 1)};
                // Proper surround-to-stereo downmix (FL=0, FR=1, FC=2, LFE=3, BL=4, BR=5, SL=6, SR=7)
                float fl = read(i, 0), fr = read(i, 1);
                if (channels >= 6) {
                    float fc = read(i, 2), lfe = read(i, 3), bl = read(i, 4), br = read(i, 5);
                    float sl = channels >= 8 ? read(i, 6) : 0.f;
                    float sr = channels >= 8 ? read(i, 7) : 0.f;
                    float l = (fl + 0.7071f * fc + 0.5f * lfe + 0.7071f * bl + 0.7071f * sl) * 0.7071f;
                    float r = (fr + 0.7071f * fc + 0.5f * lfe + 0.7071f * br + 0.7071f * sr) * 0.7071f;
                    return {l, r};
                }
                if (channels >= 4) {
                    float bl = read(i, 2), br = read(i, 3);
                    return {(fl + 0.7071f * bl) * 0.85f, (fr + 0.7071f * br) * 0.85f};
                }
                return {fl, fr};
            };
            if (start > first + rate * 2) {
                queue.clear();
                first = start;
            }
            if (start > first + Tick(queue.size()))
                queue.resize(size_t(start - first));
            for (Tick i = max<Tick>(0, first + Tick(queue.size()) - start); i < count; ++i) {
                double x = double(i) * inputRate / rate;
                int a = min(int(frames) - 1, int(x)), b = min(a + 1, int(frames) - 1);
                auto sa = readStereo(a), sb = readStereo(b);
                float frac = float(x - a);
                queue.push_back({lerp(sa[0], sb[0], frac), lerp(sa[1], sb[1], frac)});
            }
            check_hresult(capture->ReleaseBuffer(frames));
        }
    }
    Stereo take(Tick index) {
        if (index < first)
            return {};
        while (first < index && !queue.empty()) {
            queue.pop_front();
            ++first;
        }
        first = index + 1;
        if (queue.empty())
            return {};
        Stereo v = queue.front();
        queue.pop_front();
        return v;
    }
};
struct Aac {
    com_ptr<IMFTransform> mft;
    DWORD capacity = 0;
    Tick produced = 0;
    int track;
    bool isFlac = false;
    Bytes *flacStreamInfo = nullptr;
    Aac(int id, const wstring &audioCodec, int bitrateKbps, Bytes *streamInfoOut = nullptr)
        : track(id), isFlac(audioCodec == L"flac"), flacStreamInfo(streamInfoOut) {
        if (isFlac && tryInitFlac())
            return;
        isFlac = false;
        initAac(bitrateKbps);
    }
    bool tryInitFlac() {
        try {
            Activations a;
            MFT_REGISTER_TYPE_INFO type{MFMediaType_Audio, MFAudioFormat_FLAC};
            if (FAILED(MFTEnumEx(MFT_CATEGORY_AUDIO_ENCODER, MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER,
                                 nullptr, &type, &a.list, &a.count)) || !a.count)
                return false;
            if (FAILED(a.list[0]->ActivateObject(IID_PPV_ARGS(mft.put()))))
                return false;
            auto inMt = media(MFMediaType_Audio, MFAudioFormat_PCM);
            inMt->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, 2);
            inMt->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, rate);
            inMt->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            inMt->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, 4);
            inMt->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, rate * 4);
            if (FAILED(mft->SetInputType(0, inMt.get(), 0)))
                return false;
            auto outMt = media(MFMediaType_Audio, MFAudioFormat_FLAC);
            outMt->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, 2);
            outMt->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, rate);
            outMt->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            if (FAILED(mft->SetOutputType(0, outMt.get(), 0)))
                return false;
            MFT_OUTPUT_STREAM_INFO info{};
            check_hresult(mft->GetOutputStreamInfo(0, &info));
            capacity = (info.dwFlags & (MFT_OUTPUT_STREAM_PROVIDES_SAMPLES | MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES))
                ? 0
                : max<DWORD>(info.cbSize, 65536);
            check_hresult(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0));
            check_hresult(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0));
            // Capture STREAMINFO from output media type if already populated
            com_ptr<IMFMediaType> curMt;
            if (flacStreamInfo && flacStreamInfo->empty() && SUCCEEDED(mft->GetOutputCurrentType(0, curMt.put())))
                captureFlacStreamInfo(curMt.get());
            return true;
        } catch (...) {
            mft = nullptr;
            return false;
        }
    }
    void initAac(int bitrateKbps) {
        Activations a;
        MFT_REGISTER_TYPE_INFO type{MFMediaType_Audio, MFAudioFormat_AAC};
        check_hresult(MFTEnumEx(MFT_CATEGORY_AUDIO_ENCODER, MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER,
                                nullptr, &type, &a.list, &a.count));
        if (!a.count)
            fail(L"no_encoder", L"Media Foundation AAC encoder unavailable");
        check_hresult(a.list[0]->ActivateObject(IID_PPV_ARGS(mft.put())));
        UINT bytesPerSec = bitrateKbps <= 128 ? 16000u : bitrateKbps <= 160 ? 20000u : 24000u;
        for (bool compressed : {false, true}) {
            auto mt = media(MFMediaType_Audio, compressed ? MFAudioFormat_AAC : MFAudioFormat_PCM);
            mt->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, 2);
            mt->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, rate);
            mt->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            mt->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, compressed ? bytesPerSec : rate * 4);
            if (compressed) {
                mt->SetUINT32(MF_MT_AAC_PAYLOAD_TYPE, 0);
                mt->SetUINT32(MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION, 0x29);
                check(mft->SetOutputType(0, mt.get(), 0), L"AAC output", L"no_encoder");
            } else {
                mt->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, 4);
                check(mft->SetInputType(0, mt.get(), 0), L"AAC input", L"no_encoder");
            }
        }
        MFT_OUTPUT_STREAM_INFO info{};
        check_hresult(mft->GetOutputStreamInfo(0, &info));
        capacity = info.cbSize;
        check_hresult(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0));
        check_hresult(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0));
    }
    void captureFlacStreamInfo(IMFMediaType *mt) {
        if (!mt || !flacStreamInfo || !flacStreamInfo->empty())
            return;
        UINT32 ulen = 0;
        if (FAILED(mt->GetBlobSize(MF_MT_USER_DATA, &ulen)) || ulen < 34)
            return;
        Bytes udata(ulen);
        if (FAILED(mt->GetBlob(MF_MT_USER_DATA, udata.data(), ulen, nullptr)))
            return;
        if (ulen >= 42 && memcmp(udata.data(), "fLaC", 4) == 0)
            flacStreamInfo->assign(udata.begin() + 8, udata.begin() + 42);
        else if (ulen >= 38 && (udata[0] & 0x7f) == 0 && udata[3] == 34)
            flacStreamInfo->assign(udata.begin() + 4, udata.begin() + 38);
        else
            flacStreamInfo->assign(udata.begin(), udata.begin() + 34);
    }
    void pull(const Emit &emit) {
        for (;;) {
            bool changed = false;
            auto s = output(mft.get(), capacity, changed);
            if (changed) {
                com_ptr<IMFMediaType> mt;
                if (SUCCEEDED(mft->GetOutputAvailableType(0, 0, mt.put())) &&
                    SUCCEEDED(mft->SetOutputType(0, mt.get(), 0))) {
                    if (isFlac)
                        captureFlacStreamInfo(mt.get());
                    MFT_OUTPUT_STREAM_INFO info{};
                    if (SUCCEEDED(mft->GetOutputStreamInfo(0, &info)))
                        capacity = (info.dwFlags & (MFT_OUTPUT_STREAM_PROVIDES_SAMPLES | MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES))
                            ? 0
                            : max<DWORD>(info.cbSize, 65536);
                    continue;
                }
                break;
            }
            if (!s)
                break;
            auto bytes = encoded(s.get());
            if (!bytes || bytes->empty())
                continue;
            if (isFlac) {
                // MSFlacEnc emits "fLaC", STREAMINFO (00 00 00 22 + 34B), and VORBIS_COMMENT as separate
                // metadata samples before audio frames (and may re-emit STREAMINFO on drain).
                // Capture STREAMINFO for the MP4 dfLa box and only emit real FLAC audio frames (sync 0xFFF8/0xFFF9).
                if (bytes->size() >= 4 && memcmp(bytes->data(), "fLaC", 4) == 0) {
                    size_t pos = 4;
                    while (pos + 4 <= bytes->size()) {
                        uint8_t hdr = (*bytes)[pos];
                        bool last = (hdr & 0x80) != 0;
                        uint8_t btype = hdr & 0x7f;
                        size_t blen = (size_t((*bytes)[pos + 1]) << 16) | (size_t((*bytes)[pos + 2]) << 8) | (*bytes)[pos + 3];
                        pos += 4;
                        if (btype == 0 && blen == 34 && pos + 34 <= bytes->size() && flacStreamInfo && flacStreamInfo->empty())
                            flacStreamInfo->assign(bytes->begin() + pos, bytes->begin() + pos + 34);
                        pos += blen;
                        if (last)
                            break;
                    }
                    if (pos >= bytes->size())
                        continue;
                    bytes = make_shared<Bytes>(bytes->begin() + pos, bytes->end());
                }
                if (bytes->size() == 38 && ((*bytes)[0] & 0x7f) == 0 && (*bytes)[1] == 0 && (*bytes)[2] == 0 && (*bytes)[3] == 34) {
                    if (flacStreamInfo && flacStreamInfo->empty())
                        flacStreamInfo->assign(bytes->begin() + 4, bytes->begin() + 38);
                    continue;
                }
                if (bytes->size() < 2 || (*bytes)[0] != 0xFF || ((*bytes)[1] & 0xFC) != 0xF8)
                    continue;
            }
            LONGLONG sampleDur = 0;
            if (isFlac && SUCCEEDED(s->GetSampleDuration(&sampleDur)) && sampleDur > 0) {
                Tick t = produced;
                produced += sampleDur;
                emit({track, t, sampleDur, true, move(bytes)});
            } else {
                Tick t = produced * second / rate;
                produced += block;
                emit({track, t, produced * second / rate - t, true, move(bytes)});
            }
        }
    }
    void feed(const array<int16_t, block * 2> &pcm, Tick offset, const Emit &emit) {
        auto s = sample(sizeof(pcm));
        com_ptr<IMFMediaBuffer> b;
        check_hresult(s->GetBufferByIndex(0, b.put()));
        BYTE *p;
        check_hresult(b->Lock(&p, nullptr, nullptr));
        memcpy(p, pcm.data(), sizeof(pcm));
        b->Unlock();
        b->SetCurrentLength(sizeof(pcm));
        s->SetSampleTime(offset * second / rate);
        s->SetSampleDuration(block * second / rate);
        check(mft->ProcessInput(0, s.get(), 0), isFlac ? L"FLAC encode" : L"AAC encode");
        pull(emit);
    }
    void finish(const Emit &emit) {
        mft->ProcessMessage(MFT_MESSAGE_NOTIFY_END_OF_STREAM, 0);
        mft->ProcessMessage(MFT_MESSAGE_COMMAND_DRAIN, 0);
        try {
            pull(emit);
        } catch (...) {
            if (!isFlac)
                throw;
        }
    }
};
struct Audio {
    unique_ptr<Input> system, mic;
    vector<unique_ptr<Aac>> enc;
    Tick offset = 0;
    Audio(const Options &o, Format &f) {
        if (o.audio)
            system = make_unique<Input>(false, L"");
        if (o.microphone)
            mic = make_unique<Input>(true, o.mic);
        f.audios = (system || mic) ? (system && mic && o.separate ? 2 : 1) : 0;
        f.audioCodec = o.audioCodec;
        f.audioBitrateKbps = o.audioBitrateKbps;
        for (int i = 1; i <= f.audios; i++) {
            auto e = make_unique<Aac>(i, o.audioCodec, o.audioBitrateKbps, &f.flacStreamInfo);
            if (!e->isFlac)
                f.audioCodec = L"aac";
            enc.push_back(move(e));
        }
    }
    void pump(Tick epoch, Tick until, const Emit &emit, bool end = false) {
        if (enc.empty())
            return;
        if (system)
            system->poll(epoch);
        if (mic)
            mic->poll(epoch);
        Tick limit = until * rate / second;
        while (offset + (end ? 0 : block) <= limit && offset < limit) {
            array<int16_t, block * 2> a{}, b{};
            auto pcm = [](float x) { return int16_t(clamp(x, -1.f, 1.f) * 32767.f); };
            for (int i = 0; i < block; i++) {
                auto x = system ? system->take(offset + i) : Stereo{};
                auto y = mic ? mic->take(offset + i) : Stereo{};
                for (int j = 0; j < 2; j++) {
                    a[i * 2 + j] = pcm(x[j] + (enc.size() == 1 ? y[j] : 0.f));
                    b[i * 2 + j] = pcm(y[j]);
                }
            }
            enc[0]->feed(a, offset, emit);
            if (enc.size() == 2)
                enc[1]->feed(b, offset, emit);
            offset += block;
        }
        if (end)
            for (auto &e : enc)
                e->finish(emit);
    }
};
} // namespace cap
