#pragma once
#include "gpu.h"
namespace cap {
struct Activations {
    IMFActivate **list = nullptr;
    UINT32 count = 0;
    ~Activations() {
        for (UINT32 i = 0; i < count; i++)
            list[i]->Release();
        CoTaskMemFree(list);
    }
};
struct Video {
    com_ptr<IMFActivate> activation;
    com_ptr<IMFTransform> mft;
    com_ptr<IMFMediaEventGenerator> events;
    com_ptr<ICodecAPI> api;
    DWORD size = 0;
    int credits = 0;
    bool drained = false;
    deque<pair<Tick, Tick>> times;
    Format fmt;
    void set(const GUID &id, ULONG n, VARTYPE t = VT_UI4) {
        if (!api)
            return;
        VARIANT v{};
        v.vt = t;
        if (t == VT_BOOL)
            v.boolVal = n ? VARIANT_TRUE : VARIANT_FALSE;
        else
            v.ulVal = n;
        api->SetValue(&id, &v);
    }
    void configure(GPU &gpu, const Options &o, const GUID &codec) {
        constexpr auto code = L"no_encoder";
        check(activation->ActivateObject(IID_PPV_ARGS(mft.put())), L"Hardware encoder activation", code);
        com_ptr<IMFAttributes> attrs;
        check(mft->GetAttributes(attrs.put()), L"MFT attributes", code);
        check_hresult(attrs->SetUINT32(MF_TRANSFORM_ASYNC_UNLOCK, TRUE));
        events = mft.as<IMFMediaEventGenerator>();
        api = mft.try_as<ICodecAPI>();
        check(mft->ProcessMessage(MFT_MESSAGE_SET_D3D_MANAGER, ULONG_PTR(gpu.manager.get())),
              L"Encoder D3D manager", code);
        auto type = [&](GUID sub) {
            auto mt = media(MFMediaType_Video, sub);
            MFSetAttributeSize(mt.get(), MF_MT_FRAME_SIZE, fmt.w, fmt.h);
            MFSetAttributeRatio(mt.get(), MF_MT_FRAME_RATE, fmt.fps, 1);
            MFSetAttributeRatio(mt.get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
            mt->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
            mt->SetUINT32(MF_MT_VIDEO_NOMINAL_RANGE, fmt.fullRange ? MFNominalRange_0_255 : MFNominalRange_16_235);
            mt->SetUINT32(MF_MT_VIDEO_PRIMARIES, fmt.hdr ? MFVideoPrimaries_BT2020 : MFVideoPrimaries_BT709);
            mt->SetUINT32(MF_MT_TRANSFER_FUNCTION, fmt.hdr ? MFVideoTransFunc_2084 : MFVideoTransFunc_709);
            mt->SetUINT32(MF_MT_YUV_MATRIX,
                          fmt.hdr ? MFVideoTransferMatrix_BT2020_10 : MFVideoTransferMatrix_BT709);
            if (fmt.hdr) {
                mt->SetUINT32(MF_MT_MAX_MASTERING_LUMINANCE, UINT(fmt.peak));
                mt->SetUINT32(MF_MT_MIN_MASTERING_LUMINANCE, UINT(fmt.black * 10000));
                mt->SetUINT32(MF_MT_MAX_LUMINANCE_LEVEL, UINT(fmt.peak));
                mt->SetUINT32(MF_MT_MAX_FRAME_AVERAGE_LUMINANCE_LEVEL, UINT(fmt.average));
            }
            return mt;
        };
        bool isRegion = o.cropW > 0 && o.cropH > 0;
        set(CODECAPI_AVEncCommonRateControlMode,
            isRegion ? eAVEncCommonRateControlMode_UnconstrainedVBR : eAVEncCommonRateControlMode_CBR);
        set(CODECAPI_AVEncCommonMeanBitRate, UINT(o.mbps) * 1000000u);
        if (isRegion)
            set(CODECAPI_AVEncCommonMaxBitRate, UINT(max(o.mbps * 2, 10)) * 1000000u);
        set(CODECAPI_AVLowLatencyMode, 1, VT_BOOL);
        set(CODECAPI_AVEncMPVDefaultBPictureCount, 0);
        set(CODECAPI_AVEncMPVGOPSize, fmt.fps * 2);
        auto out = type(codec);
        out->SetUINT32(MF_MT_AVG_BITRATE, o.mbps * 1000000);
        if (codec == MFVideoFormat_HEVC)
            out->SetUINT32(MF_MT_MPEG2_PROFILE, fmt.hdr ? 2 : 1);
        if (codec == MFVideoFormat_AV1)
            out->SetUINT32(MF_MT_MPEG2_PROFILE,
                           fmt.hdr ? eAVEncAV1VProfile_Main_420_10 : eAVEncAV1VProfile_Main_420_8);
        if (codec == MFVideoFormat_H264)
            out->SetUINT32(MF_MT_MPEG2_PROFILE, eAVEncH264VProfile_High);
        check(mft->SetOutputType(0, out.get(), 0), L"Encoder output profile", code);
        auto in = type(fmt.hdr ? MFVideoFormat_P010 : MFVideoFormat_NV12);
        check(mft->SetInputType(0, in.get(), 0), L"Encoder input profile", code);
        set(CODECAPI_AVEncMPVGOPSize, fmt.fps * 2);
        MFT_OUTPUT_STREAM_INFO info{};
        check_hresult(mft->GetOutputStreamInfo(0, &info));
        size = (info.dwFlags & MFT_OUTPUT_STREAM_PROVIDES_SAMPLES) ? 0 : info.cbSize;
        check(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0), L"Encoder begin", code);
        check(mft->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0), L"Encoder start", code);
    }
    Video(GPU &g, const Options &o, const Format &f) : fmt(f) {
        if (f.hdr && f.codec == L"h264")
            fail(L"no_encoder", L"Use HEVC or AV1 for HDR10, or select SDR");
        MFT_REGISTER_TYPE_INFO target{MFMediaType_Video, f.codec == L"av1"    ? MFVideoFormat_AV1
                                                         : f.codec == L"h264" ? MFVideoFormat_H264
                                                                              : MFVideoFormat_HEVC};
        Activations a;
        check(MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER, MFT_ENUM_FLAG_HARDWARE | MFT_ENUM_FLAG_SORTANDFILTER, nullptr,
                        &target, &a.list, &a.count),
              L"MFT enumeration", L"no_encoder");
        Error last{L"no_encoder", L"No hardware MFT for " + f.codec};
        for (UINT i = 0; i < a.count; i++) {
            activation.copy_from(a.list[i]);
            try {
                configure(g, o, target.guidSubtype);
                return;
            } catch (...) {
                last = caught();
                activation->ShutdownObject();
                api = nullptr;
                events = nullptr;
                mft = nullptr;
                activation = nullptr;
            }
        }
        fail(L"no_encoder", last.message);
    }
    ~Video() {
        if (activation)
            activation->ShutdownObject();
    }
    void pump(const Emit &emit) {
        for (;;) {
            com_ptr<IMFMediaEvent> event;
            HRESULT hr = events->GetEvent(MF_EVENT_FLAG_NO_WAIT, event.put());
            if (hr == MF_E_NO_EVENTS_AVAILABLE)
                return;
            check(hr, L"MFT events");
            MediaEventType type;
            check_hresult(event->GetType(&type));
            HRESULT result;
            check_hresult(event->GetStatus(&result));
            check(result, L"Hardware encoder", L"no_encoder");
            if (type == METransformNeedInput)
                ++credits;
            if (type == METransformDrainComplete) {
                drained = true;
                return;
            }
            if (type != METransformHaveOutput)
                continue;
            bool change = false;
            auto s = output(mft.get(), size, change);
            if (change) {
                com_ptr<IMFMediaType> mt;
                check_hresult(mft->GetOutputAvailableType(0, 0, mt.put()));
                check_hresult(mft->SetOutputType(0, mt.get(), 0));
                continue;
            }
            if (!s || times.empty())
                continue;
            auto [pts, dur] = times.front();
            times.pop_front();
            auto data = encoded(s.get());
            if (!data->empty())
                emit(
                    {0, pts, dur, MFGetAttributeUINT32(s.get(), MFSampleExtension_CleanPoint, FALSE) != 0, data});
        }
    }
    void send(IMFSample *s, Tick pts, Tick dur, bool key) {
        if (key)
            set(CODECAPI_AVEncVideoForceKeyFrame, 1);
        check(mft->ProcessInput(0, s, 0), L"Encoder input", L"no_encoder");
        --credits;
        times.emplace_back(pts, dur);
    }
    void finish(const Emit &emit) {
        mft->ProcessMessage(MFT_MESSAGE_NOTIFY_END_OF_STREAM, 0);
        check_hresult(mft->ProcessMessage(MFT_MESSAGE_COMMAND_DRAIN, 0));
        Tick end = now() + second * 3;
        while (!drained && now() < end) {
            pump(emit);
            if (!drained)
                Sleep(1);
        }
        if (!times.empty())
            fail(L"no_encoder", L"Encoder failed to drain");
        mft->ProcessMessage(MFT_MESSAGE_NOTIFY_END_STREAMING, 0);
    }
};
} // namespace cap
