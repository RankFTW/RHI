#pragma once
#include "common.h"
namespace cap {
bool property(const wchar_t *name) {
    return ApiInformation::IsPropertyPresent(L"Windows.Graphics.Capture.GraphicsCaptureSession", name);
}
struct GPU {
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> ctx;
    com_ptr<IMFDXGIDeviceManager> manager;
    DXGI_ADAPTER_DESC1 adapter{};
    DXGI_OUTPUT_DESC1 display{};
    HMONITOR monitor{};
    bool hdr = false;
    GPU(const Options &o) {
        monitor = MonitorFromWindow(o.hwnd, MONITOR_DEFAULTTOPRIMARY);
        vector<HMONITOR> monitors;
        EnumDisplayMonitors(
            nullptr, nullptr,
            [](HMONITOR m, HDC, LPRECT, LPARAM p) -> BOOL {
                auto &list = *reinterpret_cast<vector<HMONITOR> *>(p);
                MONITORINFO info{sizeof(info)};
                GetMonitorInfoW(m, &info);
                if (info.dwFlags & MONITORINFOF_PRIMARY)
                    list.insert(list.begin(), m);
                else
                    list.push_back(m);
                return TRUE;
            },
            reinterpret_cast<LPARAM>(&monitors));
        if (!o.hwnd || !IsWindow(o.hwnd) || !monitor) {
            if (size_t(o.monitor) >= monitors.size())
                fail(L"bad_request", L"Unknown monitorIndex");
            monitor = monitors[o.monitor];
        }
        com_ptr<IDXGIFactory1> factory;
        check_hresult(CreateDXGIFactory1(IID_PPV_ARGS(factory.put())));
        com_ptr<IDXGIAdapter1> chosen;
        for (UINT a = 0; !chosen; ++a) {
            com_ptr<IDXGIAdapter1> ad;
            if (FAILED(factory->EnumAdapters1(a, ad.put())))
                break;
            for (UINT b = 0;; ++b) {
                com_ptr<IDXGIOutput> out;
                if (FAILED(ad->EnumOutputs(b, out.put())))
                    break;
                DXGI_OUTPUT_DESC desc{};
                out->GetDesc(&desc);
                if (desc.Monitor != monitor)
                    continue;
                chosen = ad;
                if (auto v = out.try_as<IDXGIOutput6>())
                    v->GetDesc1(&display);
                hdr = display.ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020;
                break;
            }
        }
        if (!chosen)
            fail(L"capture_failed", L"No adapter for the target display");
        chosen->GetDesc1(&adapter);
        check(D3D11CreateDevice(chosen.get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr,
                                D3D11_CREATE_DEVICE_VIDEO_SUPPORT | D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0,
                                D3D11_SDK_VERSION, device.put(), nullptr, ctx.put()),
              L"D3D11 device");
        ctx.as<ID3D10Multithread>()->SetMultithreadProtected(TRUE);
        UINT token;
        check_hresult(MFCreateDXGIDeviceManager(&token, manager.put()));
        check_hresult(manager->ResetDevice(device.get(), token));
    }
    wstring vendor() const {
        switch (adapter.VendorId) {
        case 0x10de:
            return L"NVIDIA";
        case 0x1002:
            return L"AMD";
        case 0x8086:
            return L"Intel";
        default:
            return L"Unknown";
        }
    }
};
class Screen {
    GraphicsCaptureItem item{nullptr};
    Direct3D11CaptureFramePool pool{nullptr};
    GraphicsCaptureSession session{nullptr};
    Direct3D11::IDirect3DDevice wrapped{nullptr};
    DirectXPixelFormat pixel{};
    winrt::Windows::Graphics::SizeInt32 size{};
    GPU &gpu;
    shared_ptr<atomic<bool>> closed = make_shared<atomic<bool>>(false);
    com_ptr<ID3D11Texture2D> image;
    void close() {
        if (session)
            session.Close();
        if (pool)
            pool.Close();
        session = nullptr;
        pool = nullptr;
        item = nullptr;
    }
    void open(HWND hwnd, const Options &o) {
        auto factory = winrt::get_activation_factory<GraphicsCaptureItem, IGraphicsCaptureItemInterop>();
        auto id = winrt::guid_of<GraphicsCaptureItem>();
        if (hwnd)
            check(factory->CreateForWindow(hwnd, id, winrt::put_abi(item)), L"WGC window");
        else
            check(factory->CreateForMonitor(gpu.monitor, id, winrt::put_abi(item)), L"WGC monitor");
        closed = make_shared<atomic<bool>>(false);
        item.Closed([state = closed](auto &&, auto &&) { *state = true; });
        size = item.Size();
        if (size.Width < 2 || size.Height < 2)
            fail(L"capture_failed", L"Empty capture target");
        pool = Direct3D11CaptureFramePool::CreateFreeThreaded(wrapped, pixel, 3, size);
        session = pool.CreateCaptureSession(item);
        if (property(L"IsCursorCaptureEnabled"))
            session.IsCursorCaptureEnabled(o.cursor);
        if (property(L"IsBorderRequired")) {
            try {
                session.IsBorderRequired(false);
            } catch (const winrt::hresult_error &e) {
                cerr << "Border opt-out unavailable: " << winrt::to_string(e.message()) << endl;
            }
        }
        session.StartCapture();
        Tick end = now() + second * 2;
        while (!image && now() < end) {
            update();
            if (!image)
                Sleep(3);
        }
        if (!image)
            fail(L"capture_failed", L"WGC did not deliver a frame");
    }

  public:
    com_ptr<ID3D11ShaderResourceView> view;
    ID3D11Texture2D *texture() const { return image.get(); }
    winrt::Windows::Graphics::SizeInt32 sourceSize() const { return size; }
    int cropX = 0, cropY = 0, cropW = 0, cropH = 0;
    float uvRect[4] = {0.f, 0.f, 1.f, 1.f};
    Screen(GPU &g, const Options &o, Format &f) : gpu(g) {
        if (!GraphicsCaptureSession::IsSupported())
            fail(L"capture_failed", L"Windows Graphics Capture unavailable");
        com_ptr<IInspectable> inspect;
        check_hresult(CreateDirect3D11DeviceFromDXGIDevice(g.device.as<IDXGIDevice>().get(), inspect.put()));
        wrapped = inspect.as<Direct3D11::IDirect3DDevice>();
        pixel = g.hdr ? DirectXPixelFormat::R16G16B16A16Float : DirectXPixelFormat::B8G8R8A8UIntNormalized;
        try {
            open(IsWindow(o.hwnd) ? o.hwnd : nullptr, o);
        } catch (...) {
            if (!o.hwnd) {
                close();
                throw;
            }
            logError(caught());
            close();
            image = nullptr;
            view = nullptr;
            open(nullptr, o);
        }
        int sx = 0, sy = 0, sw = size.Width, sh = size.Height;
        bool isRegion = o.cropW > 0 && o.cropH > 0;
        if (isRegion) {
            // Hardware AV1/HEVC encoders (NVENC/AMF/QSV) and mobile hardware decoders (e.g. Android Pixel)
            // require 16-pixel aligned dimensions; unaligned widths produce green right-edge padding and
            // broken playback on hardware decoders. Snap the crop itself to 16px for 1:1 sharpness.
            int maxW = max(16, size.Width & ~15);
            int maxH = max(16, size.Height & ~15);
            sw = clamp((o.cropW + 8) & ~15, 16, maxW);
            sh = clamp((o.cropH + 8) & ~15, 16, maxH);
            sx = clamp(o.cropX, 0, max(0, size.Width - sw));
            sy = clamp(o.cropY, 0, max(0, size.Height - sh));
        }
        cropX = sx;
        cropY = sy;
        cropW = sw;
        cropH = sh;
        uvRect[0] = float(sx) / float(size.Width);
        uvRect[1] = float(sy) / float(size.Height);
        uvRect[2] = float(sw) / float(size.Width);
        uvRect[3] = float(sh) / float(size.Height);
        if (isRegion) {
            f.h = max(16, (o.height ? min(sh, o.height) : sh) & ~15);
            f.w = max(16, (int(round(double(sw) * f.h / sh)) + 8) & ~15);
        } else {
            // Keep standard 1080p exact (1080 % 8 == 0) while ensuring width is always 16px-aligned
            f.h = max(16, (o.height ? min(sh, o.height) : sh) & ~7);
            f.w = max(16, (int(round(double(sw) * f.h / sh)) + 8) & ~15);
        }
        f.hdr = g.hdr && o.hdrMode == L"auto";
        f.fullRange = o.fullRange;
        f.fps = o.fps;
        f.codec = o.codec;
        if (g.display.MaxLuminance > 0)
            f.peak = g.display.MaxLuminance;
        if (g.display.MaxFullFrameLuminance > 0)
            f.average = g.display.MaxFullFrameLuminance;
        f.black = g.display.MinLuminance;
    }
    ~Screen() {
        try {
            close();
        } catch (...) {
            logError(caught());
        }
    }
    bool ended() const { return closed->load(); }
    void update() {
        auto frame = pool.TryGetNextFrame();
        if (!frame)
            return; // Repeat the last texture on a static desktop.
        for (int i = 0; i < 2; i++) {
            auto next = pool.TryGetNextFrame();
            if (!next)
                break;
            frame = next;
        }
        auto s = frame.ContentSize();
        if (s.Width < 2 || s.Height < 2)
            return;
        if (s.Width != size.Width || s.Height != size.Height) {
            frame.Close();
            size = s;
            pool.Recreate(wrapped, pixel, 3, size);
            return;
        }
        com_ptr<ID3D11Texture2D> src;
        check_hresult(frame.Surface()
                          .as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>()
                          ->GetInterface(IID_PPV_ARGS(src.put())));
        D3D11_TEXTURE2D_DESC d{}, prev{};
        src->GetDesc(&d);
        if (image)
            image->GetDesc(&prev);
        if (prev.Width != d.Width || prev.Height != d.Height) {
            image = nullptr;
            view = nullptr;
            d.BindFlags = D3D11_BIND_SHADER_RESOURCE;
            d.MiscFlags = 0;
            check_hresult(gpu.device->CreateTexture2D(&d, nullptr, image.put()));
            check_hresult(gpu.device->CreateShaderResourceView(image.get(), nullptr, view.put()));
        }
        gpu.ctx->CopyResource(image.get(), src.get());
    }
};
struct Surface {
    com_ptr<ID3D11Texture2D> tex;
    com_ptr<ID3D11UnorderedAccessView> y, uv;
};
struct Converter {
    GPU &gpu;
    Format fmt;
    com_ptr<ID3D11ComputeShader> shader;
    com_ptr<ID3D11SamplerState> sampler;
    com_ptr<ID3D11Buffer> config;
    Converter(GPU &g, const Format &f, int tone = 0, const float *uv = nullptr) : gpu(g), fmt(f) {
        check_hresult(g.device->CreateComputeShader(ConvertCS, sizeof(ConvertCS), nullptr, shader.put()));
        D3D11_SAMPLER_DESC sd{};
        sd.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
        sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        sd.ComparisonFunc = D3D11_COMPARISON_NEVER;
        sd.MaxLOD = D3D11_FLOAT32_MAX;
        check_hresult(g.device->CreateSamplerState(&sd, sampler.put()));
        struct {
            uint32_t w, h, hdr, tone;
            float u0, v0, us, vs;
            uint32_t fullRange, pad0, pad1, pad2;
        } args{
            uint32_t(f.w), uint32_t(f.h), uint32_t(f.hdr ? 1 : 0), uint32_t(tone),
            uv ? uv[0] : 0.f, uv ? uv[1] : 0.f, uv ? uv[2] : 1.f, uv ? uv[3] : 1.f,
            uint32_t(f.fullRange ? 1 : 0), 0, 0, 0,
        };
        D3D11_BUFFER_DESC bd{sizeof(args), D3D11_USAGE_IMMUTABLE, D3D11_BIND_CONSTANT_BUFFER};
        D3D11_SUBRESOURCE_DATA data{&args};
        check_hresult(g.device->CreateBuffer(&bd, &data, config.put()));
    }
    Surface create() {
        Surface t;
        D3D11_TEXTURE2D_DESC d{UINT(fmt.w),
                               UINT(fmt.h),
                               1,
                               1,
                               fmt.hdr ? DXGI_FORMAT_P010 : DXGI_FORMAT_NV12,
                               {1, 0},
                               D3D11_USAGE_DEFAULT,
                               D3D11_BIND_UNORDERED_ACCESS | D3D11_BIND_SHADER_RESOURCE};
        check(gpu.device->CreateTexture2D(&d, nullptr, t.tex.put()), L"YUV texture");
        D3D11_UNORDERED_ACCESS_VIEW_DESC v{};
        v.ViewDimension = D3D11_UAV_DIMENSION_TEXTURE2D;
        v.Format = fmt.hdr ? DXGI_FORMAT_R16_UINT : DXGI_FORMAT_R8_UINT;
        check(gpu.device->CreateUnorderedAccessView(t.tex.get(), &v, t.y.put()), L"Y plane");
        v.Format = fmt.hdr ? DXGI_FORMAT_R16G16_UINT : DXGI_FORMAT_R8G8_UINT;
        check(gpu.device->CreateUnorderedAccessView(t.tex.get(), &v, t.uv.put()), L"UV plane");
        return t;
    }
    com_ptr<IMFSample> run(Surface &t, Screen &screen, Tick pts, Tick dur) {
        auto c = gpu.ctx.get();
        auto srv = screen.view.get();
        auto samp = sampler.get();
        auto cb = config.get();
        ID3D11UnorderedAccessView *views[] = {t.y.get(), t.uv.get()};
        c->CSSetShader(shader.get(), nullptr, 0);
        c->CSSetSamplers(0, 1, &samp);
        c->CSSetConstantBuffers(0, 1, &cb);
        c->CSSetShaderResources(0, 1, &srv);
        c->CSSetUnorderedAccessViews(0, 2, views, nullptr);
        c->Dispatch((fmt.w + 15) / 16, (fmt.h + 15) / 16, 1);
        views[0] = views[1] = nullptr;
        srv = nullptr;
        c->CSSetUnorderedAccessViews(0, 2, views, nullptr);
        c->CSSetShaderResources(0, 1, &srv);
        auto s = sample();
        com_ptr<IMFMediaBuffer> b;
        check_hresult(MFCreateDXGISurfaceBuffer(__uuidof(ID3D11Texture2D), t.tex.get(), 0, FALSE, b.put()));
        check_hresult(s->AddBuffer(b.get()));
        s->SetSampleTime(pts);
        s->SetSampleDuration(dur);
        return s;
    }
};
} // namespace cap
