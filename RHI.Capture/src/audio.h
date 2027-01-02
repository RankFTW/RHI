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
using Frame = array<float, 8>;
inline array<float, 2> downmixToStereo(const Frame &s, int ch) {
    if (ch <= 1)
        return {s[0], s[0]};
    if (ch == 2)
        return {s[0], s[1]};
    if (ch >= 6) {
        float sl = ch >= 8 ? s[6] : 0.f;
        float sr = ch >= 8 ? s[7] : 0.f;
        float l = (s[0] + 0.7071f * s[2] + 0.5f * s[3] + 0.7071f * s[4] + 0.7071f * sl) * 0.7071f;
        float r = (s[1] + 0.7071f * s[2] + 0.5f * s[3] + 0.7071f * s[5] + 0.7071f * sr) * 0.7071f;
        return {l, r};
    }
    if (ch >= 4)
        return {(s[0] + 0.7071f * s[2]) * 0.85f, (s[1] + 0.7071f * s[3]) * 0.85f};
    return {s[0], s[1]};
}
// QPC anchors the stream to video. Rounding each WASAPI packet independently
// inserts single-sample holes (audible clicks) even with contiguous device positions.
struct AudioTimeline {
    Tick next = 0;
    UINT64 deviceEnd = 0;
    double phase = 0;
    Frame previous{};
    bool started = false;

    template<class Read, class Write>
    void append(Tick stamp, UINT64 position, UINT frames, int hz, DWORD flags, Read read, Write write) {
        if (!frames)
            return;
        const double ratio = double(hz) / rate;
        const double observed = double(stamp) * rate / second;
        // phase is the next output sample's fractional position in this packet.
        double error = observed - (double(next) - phase / ratio);
        bool reliable = !(flags & AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR);
        bool gap = position != deviceEnd || (flags & AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY);
        if (!started || (reliable && abs(error) > (gap ? rate / 500 : rate / 50))) {
            next = llround(observed);
            phase = 0;
            error = 0;
            started = true;
        }
        deviceEnd = position + frames;
        // Track slow device drift over ~1 s, bounded to 0.1%. Leave ordinary
        // timestamp jitter alone so 48 kHz input stays sample-exact.
        double correction = reliable && abs(error) > 2 ? clamp(error / rate, -0.001, 0.001) : 0;
        double step = ratio / (1 + correction);
        for (; phase <= frames - 1; phase += step) {
            int a = int(floor(phase));
            Frame sample = a < 0 ? previous : read(a);
            float fraction = float(phase - a);
            if (fraction > 0) {
                auto b = read(a + 1);
                for (size_t c = 0; c < sample.size(); ++c)
                    sample[c] = lerp(sample[c], b[c], fraction);
            }
            write(next++, sample);
        }
        phase -= frames;
        previous = read(int(frames) - 1);
    }
};
struct ProcessLoopbackActivator
    : winrt::implements<ProcessLoopbackActivator, IActivateAudioInterfaceCompletionHandler, IAgileObject> {
    HANDLE ready = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    HRESULT result = E_FAIL;
    com_ptr<IAudioClient> client;
    ~ProcessLoopbackActivator() {
        if (ready)
            CloseHandle(ready);
    }
    IFACEMETHODIMP ActivateCompleted(IActivateAudioInterfaceAsyncOperation *op) noexcept override {
        com_ptr<IUnknown> unk;
        HRESULT hr = op->GetActivateResult(&result, unk.put());
        if (SUCCEEDED(hr) && SUCCEEDED(result) && unk)
            unk.try_as(client);
        else if (FAILED(hr))
            result = hr;
        SetEvent(ready);
        return S_OK;
    }
};
inline bool isSpatialSoundActive(IMMDevice *dev) {
    com_ptr<ISpatialAudioClient> spatial;
    if (FAILED(dev->Activate(__uuidof(ISpatialAudioClient), CLSCTX_INPROC_SERVER, nullptr, spatial.put_void())) ||
        !spatial)
        return false;
    UINT32 maxDyn = 0;
    return SUCCEEDED(spatial->GetMaxDynamicObjectCount(&maxDyn)) && maxDyn > 0;
}
inline DWORD speakerMaskForChannels(int ch) {
    if (ch == 8) return 0x63Fu; // FL|FR|FC|LFE|BL|BR|SL|SR
    if (ch == 6) return 0x3Fu;  // FL|FR|FC|LFE|BL|BR
    return 0x3u;                // FL|FR
}
struct Input {
    AudioTimeline timeline;
    com_ptr<IAudioClient> client;
    com_ptr<IAudioCaptureClient> capture;
    deque<Frame> queue;
    Tick first = 0;
    int inputRate = 0, channels = 0, outChannels = 2, stride = 0, bits = 0;
    bool floating = false;
    bool tryInitProcessLoopback(bool preserveSurround, int preferredChannels) {
        AUDIOCLIENT_ACTIVATION_PARAMS params{};
        params.ActivationType = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
        params.ProcessLoopbackParams.ProcessLoopbackMode = PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE;
        params.ProcessLoopbackParams.TargetProcessId = GetCurrentProcessId();
        PROPVARIANT ap{};
        ap.vt = VT_BLOB;
        ap.blob.cbSize = sizeof(params);
        ap.blob.pBlobData = reinterpret_cast<BYTE *>(&params);

        vector<int> candidates;
        if (preserveSurround) {
            if (preferredChannels >= 8) candidates.push_back(8);
            if (preferredChannels >= 6) candidates.push_back(6);
            if (candidates.empty()) { candidates.push_back(8); candidates.push_back(6); }
        }
        candidates.push_back(2);

        for (int ch : candidates) {
            auto handler = winrt::make_self<ProcessLoopbackActivator>();
            com_ptr<IActivateAudioInterfaceAsyncOperation> op;
            HRESULT hr = ActivateAudioInterfaceAsync(
                VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, __uuidof(IAudioClient), &ap, handler.get(), op.put());
            if (FAILED(hr))
                return false;
            if (WaitForSingleObject(handler->ready, 3000) != WAIT_OBJECT_0 ||
                FAILED(handler->result) || !handler->client)
                return false;

            WAVEFORMATEXTENSIBLE wfx{};
            wfx.Format.wFormatTag = WAVE_FORMAT_EXTENSIBLE;
            wfx.Format.nChannels = WORD(ch);
            wfx.Format.nSamplesPerSec = rate;
            wfx.Format.wBitsPerSample = 32;
            wfx.Format.nBlockAlign = WORD(ch * 4);
            wfx.Format.nAvgBytesPerSec = rate * ch * 4;
            wfx.Format.cbSize = sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX);
            wfx.Samples.wValidBitsPerSample = 32;
            wfx.dwChannelMask = speakerMaskForChannels(ch);
            wfx.SubFormat = MFAudioFormat_Float;

            hr = handler->client->Initialize(
                AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK, second / 4, 0, &wfx.Format, nullptr);
            if (SUCCEEDED(hr)) {
                client = handler->client;
                inputRate = rate;
                channels = ch;
                outChannels = preserveSurround ? ch : 2;
                stride = ch * 4;
                bits = 32;
                floating = true;
                return true;
            }
        }
        return false;
    }
    Input(bool mic, const wstring &id, bool preserveSurround = false) {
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
        outChannels = (!mic && preserveSurround && channels >= 8) ? 8
                    : (!mic && preserveSurround && channels >= 6) ? 6
                                                                  : 2;
        stride = mix->nBlockAlign;
        bits = mix->wBitsPerSample;
        floating = mix->wFormatTag == WAVE_FORMAT_IEEE_FLOAT ||
                   (mix->wFormatTag == WAVE_FORMAT_EXTENSIBLE &&
                    reinterpret_cast<WAVEFORMATEXTENSIBLE *>(mix)->SubFormat == MFAudioFormat_Float);

        // Device-level WASAPI loopback returns silence when Windows Spatial Sound (e.g. Dolby Atmos
        // for Home Theater / DTS:X) is active, and fails on non-PCM spatial endpoints. Use Process
        // Loopback (tapping all audio pre-spatializer) in those cases.
        bool usedProcessLoopback = false;
        if (!mic && isSpatialSoundActive(dev.get())) {
            CoTaskMemFree(mix);
            mix = nullptr;
            client = nullptr;
            usedProcessLoopback = tryInitProcessLoopback(preserveSurround, channels);
            if (!usedProcessLoopback) {
                // Re-activate device loopback as fallback if Process Loopback is unavailable (e.g. older Windows 10)
                check(dev->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, client.put_void()),
                      L"WASAPI activation");
                check_hresult(client->GetMixFormat(&mix));
            }
        }
        if (!usedProcessLoopback) {
            bool validFormat = !((floating && bits != 32) || (bits != 16 && bits != 24 && bits != 32) || channels < 1 || !inputRate);
            HRESULT hr = validFormat
                ? client->Initialize(AUDCLNT_SHAREMODE_SHARED, mic ? 0 : AUDCLNT_STREAMFLAGS_LOOPBACK,
                                     second / 4, 0, mix, nullptr)
                : AUDCLNT_E_UNSUPPORTED_FORMAT;
            CoTaskMemFree(mix);
            if (FAILED(hr) && !mic) {
                client = nullptr;
                usedProcessLoopback = tryInitProcessLoopback(preserveSurround, channels);
                if (!usedProcessLoopback)
                    check(hr, L"WASAPI initialization");
            } else {
                check(hr, L"WASAPI initialization");
            }
        }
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
            auto read = [&](int i, int channel) {
                if (flags & AUDCLNT_BUFFERFLAGS_SILENT)
                    return 0.f;
                return value(data + i * stride + min(channel, channels - 1) * bits / 8);
            };
            auto readFrame = [&](int i) -> Frame {
                Frame f{};
                if (flags & AUDCLNT_BUFFERFLAGS_SILENT)
                    return f;
                if (outChannels > 2) {
                    for (int c = 0; c < outChannels; ++c)
                        f[c] = read(i, c);
                    return f;
                }
                int n = min(channels, 8);
                for (int c = 0; c < n; ++c)
                    f[c] = read(i, c);
                auto st = downmixToStereo(f, channels);
                return {st[0], st[1], 0.f, 0.f, 0.f, 0.f, 0.f, 0.f};
            };
            timeline.append(t - epoch, pos, frames, inputRate, flags, readFrame, [&](Tick index, const Frame &out) {
                if (index < first + Tick(queue.size()))
                    return; // pre-roll, overlap, or already encoded
                if (index > first + rate * 2) {
                    queue.clear();
                    first = index;
                }
                if (index > first + Tick(queue.size()))
                    queue.resize(size_t(index - first));
                queue.push_back(out);
            });
            check_hresult(capture->ReleaseBuffer(frames));
        }
    }
    Frame take(Tick index) {
        if (index < first)
            return {};
        while (first < index && !queue.empty()) {
            queue.pop_front();
            ++first;
        }
        first = index + 1;
        if (queue.empty())
            return {};
        Frame v = queue.front();
        queue.pop_front();
        return v;
    }
};
struct Aac {
    com_ptr<IMFTransform> mft;
    DWORD capacity = 0;
    Tick produced = 0;
    int track;
    int channels = 2;
    bool isFlac = false;
    Bytes *flacStreamInfo = nullptr;
    Aac(int id, const wstring &audioCodec, int bitrateKbps, int requestedChannels = 2, Bytes *streamInfoOut = nullptr)
        : track(id), isFlac(audioCodec == L"flac"), flacStreamInfo(streamInfoOut) {
        if (isFlac) {
            for (int ch : {requestedChannels, requestedChannels > 6 ? 6 : 2, 2}) {
                if (tryInitFlac(ch)) {
                    channels = ch;
                    return;
                }
            }
        }
        isFlac = false;
        int aacCh = requestedChannels >= 6 ? 6 : 2;
        if (aacCh == 6 && tryInitAac(bitrateKbps, 6)) {
            channels = 6;
            return;
        }
        channels = 2;
        initAac(bitrateKbps, 2);
    }
    static UINT32 channelMask(int ch) {
        if (ch == 8) return 0x63Fu; // FL|FR|FC|LFE|BL|BR|SL|SR
        if (ch == 6) return 0x3Fu;  // FL|FR|FC|LFE|BL|BR
        return 0x3u;                // FL|FR
    }
    bool tryInitFlac(int ch) {
        try {
            mft = nullptr;
            Activations a;
            MFT_REGISTER_TYPE_INFO type{MFMediaType_Audio, MFAudioFormat_FLAC};
            if (FAILED(MFTEnumEx(MFT_CATEGORY_AUDIO_ENCODER, MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER,
                                 nullptr, &type, &a.list, &a.count)) || !a.count)
                return false;
            if (FAILED(a.list[0]->ActivateObject(IID_PPV_ARGS(mft.put()))))
                return false;
            auto inMt = media(MFMediaType_Audio, MFAudioFormat_PCM);
            inMt->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, ch);
            inMt->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, rate);
            inMt->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            inMt->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, ch * 2);
            inMt->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, rate * ch * 2);
            if (ch > 2)
                inMt->SetUINT32(MF_MT_AUDIO_CHANNEL_MASK, channelMask(ch));
            if (FAILED(mft->SetInputType(0, inMt.get(), 0)))
                return false;
            auto outMt = media(MFMediaType_Audio, MFAudioFormat_FLAC);
            outMt->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, ch);
            outMt->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, rate);
            outMt->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            if (ch > 2)
                outMt->SetUINT32(MF_MT_AUDIO_CHANNEL_MASK, channelMask(ch));
            if (FAILED(mft->SetOutputType(0, outMt.get(), 0)))
                return false;
            MFT_OUTPUT_STREAM_INFO info{};
            check_hresult(mft->GetOutputStreamInfo(0, &info));
            capacity = (info.dwFlags & (MFT_OUTPUT_STREAM_PROVIDES_SAMPLES | MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES))
                ? 0
                : max<DWORD>(info.cbSize, 65536);
            check_hresult(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0));
            check_hresult(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0));
            com_ptr<IMFMediaType> curMt;
            if (flacStreamInfo && flacStreamInfo->empty() && SUCCEEDED(mft->GetOutputCurrentType(0, curMt.put())))
                captureFlacStreamInfo(curMt.get());
            return true;
        } catch (...) {
            mft = nullptr;
            return false;
        }
    }
    bool tryInitAac(int bitrateKbps, int ch) {
        try {
            initAac(bitrateKbps, ch);
            return true;
        } catch (...) {
            mft = nullptr;
            return false;
        }
    }
    void initAac(int bitrateKbps, int ch) {
        mft = nullptr;
        Activations a;
        MFT_REGISTER_TYPE_INFO type{MFMediaType_Audio, MFAudioFormat_AAC};
        check_hresult(MFTEnumEx(MFT_CATEGORY_AUDIO_ENCODER, MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER,
                                nullptr, &type, &a.list, &a.count));
        if (!a.count)
            fail(L"no_encoder", L"Media Foundation AAC encoder unavailable");
        check_hresult(a.list[0]->ActivateObject(IID_PPV_ARGS(mft.put())));
        UINT bytesPerSec = ch >= 6
            ? (bitrateKbps <= 128 ? 40000u : 60000u)
            : (bitrateKbps <= 128 ? 16000u : bitrateKbps <= 160 ? 20000u : 24000u);
        for (bool compressed : {false, true}) {
            auto mt = media(MFMediaType_Audio, compressed ? MFAudioFormat_AAC : MFAudioFormat_PCM);
            mt->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, ch);
            mt->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, rate);
            mt->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            mt->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, compressed ? bytesPerSec : UINT(rate * ch * 2));
            if (compressed) {
                mt->SetUINT32(MF_MT_AAC_PAYLOAD_TYPE, 0);
                mt->SetUINT32(MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION, ch >= 6 ? 0x2Au : 0x29u);
                check(mft->SetOutputType(0, mt.get(), 0), L"AAC output", L"no_encoder");
            } else {
                if (ch > 2)
                    mt->SetUINT32(MF_MT_AUDIO_CHANNEL_MASK, channelMask(ch));
                mt->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, ch * 2);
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
    void feed(const int16_t *pcm, size_t sampleCount, Tick offset, const Emit &emit) {
        size_t bytes = sampleCount * sizeof(int16_t);
        auto s = sample(DWORD(bytes));
        com_ptr<IMFMediaBuffer> b;
        check_hresult(s->GetBufferByIndex(0, b.put()));
        BYTE *p;
        check_hresult(b->Lock(&p, nullptr, nullptr));
        memcpy(p, pcm, bytes);
        b->Unlock();
        b->SetCurrentLength(DWORD(bytes));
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
            system = make_unique<Input>(false, L"", o.surround);
        if (o.microphone)
            mic = make_unique<Input>(true, o.mic, false);
        f.audios = (system || mic) ? (system && mic && o.separate ? 2 : 1) : 0;
        f.audioCodec = o.audioCodec;
        f.audioBitrateKbps = o.audioBitrateKbps;
        int sysCh = (system && o.surround) ? system->outChannels : 2;
        for (int i = 1; i <= f.audios; i++) {
            int reqCh = (i == 1) ? sysCh : 2;
            Bytes *siOut = (i == 1) ? &f.flacStreamInfo : &f.micFlacStreamInfo;
            auto e = make_unique<Aac>(i, o.audioCodec, o.audioBitrateKbps, reqCh, siOut);
            if (!e->isFlac)
                f.audioCodec = L"aac";
            if (i == 1)
                f.audioChannels = e->channels;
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
        int ch0 = enc[0]->channels;
        int sysOutCh = system ? system->outChannels : 2;
        Tick limit = until * rate / second;
        while (offset + (end ? 0 : block) <= limit && offset < limit) {
            array<int16_t, block * 8> a{};
            array<int16_t, block * 2> b{};
            auto pcm = [](float x) { return int16_t(clamp(x, -1.f, 1.f) * 32767.f); };
            for (int i = 0; i < block; i++) {
                auto x = system ? system->take(offset + i) : Frame{};
                auto y = mic ? mic->take(offset + i) : Frame{};
                if (ch0 == 2 && sysOutCh > 2) {
                    auto st = downmixToStereo(x, sysOutCh);
                    x[0] = st[0];
                    x[1] = st[1];
                } else if (ch0 == 6 && sysOutCh == 8) {
                    // Fold 7.1 side channels into 5.1 back channels when encoder maxes out at 6ch (e.g. Windows MF AAC)
                    x[4] = (x[4] + 0.7071f * x[6]) * 0.85f;
                    x[5] = (x[5] + 0.7071f * x[7]) * 0.85f;
                }
                for (int j = 0; j < ch0; j++) {
                    float mixMic = (enc.size() == 1 && j < 2) ? y[j] : 0.f;
                    a[i * ch0 + j] = pcm(x[j] + mixMic);
                }
                if (enc.size() == 2) {
                    b[i * 2 + 0] = pcm(y[0]);
                    b[i * 2 + 1] = pcm(y[1]);
                }
            }
            enc[0]->feed(a.data(), size_t(block * ch0), offset, emit);
            if (enc.size() == 2)
                enc[1]->feed(b.data(), size_t(block * 2), offset, emit);
            offset += block;
        }
        if (end)
            for (auto &e : enc)
                e->finish(emit);
    }
};
} // namespace cap
