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
    com_ptr<IDXGIOutput5> output;
    shared_ptr<mutex> dispatch = make_shared<mutex>();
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
                output = out.try_as<IDXGIOutput5>();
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
// Sample one short interval behind the clock so a pair can bracket the
// target. Pick the closest unused timestamp, breaking ties towards freshness.
constexpr bool useEarlier(Tick older, Tick newer, Tick used, Tick deadline, Tick period) {
    Tick window = min(period, second / 120);
    Tick target = deadline - window;
    return older > used && older >= target - window / 2 && target - older < newer - target;
}
static_assert(useEarlier(92, 99, 85, 100, 10));
static_assert(!useEarlier(86, 91, 85, 100, 10));
static_assert(!useEarlier(88, 92, 85, 100, 10));
static_assert(!useEarlier(92, 99, 92, 100, 10));
static_assert(!useEarlier(70, 99, 60, 100, 10));
static_assert(!useEarlier(80, 88, 70, 100, 10));

// Windows permits a single duplication per process and output. Recording
// and replay share acquisition, but keep separate encoders and timelines.
class DesktopFeed {
    com_ptr<IDXGIOutputDuplication> duplication;
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> ctx;
    shared_ptr<mutex> dispatch;
    struct Sample {
        com_ptr<ID3D11Texture2D> image;
        com_ptr<ID3D11ShaderResourceView> view;
        Tick stamp = -1;
    };
    Sample older, newest;
    bool acquire(UINT timeout) {
        DXGI_OUTDUPL_FRAME_INFO info{};
        com_ptr<IDXGIResource> resource;
        auto hr = duplication->AcquireNextFrame(timeout, &info, resource.put());
        if (hr == DXGI_ERROR_WAIT_TIMEOUT)
            return false;
        check(hr, L"DXGI acquire");
        struct Release {
            IDXGIOutputDuplication *source;
            ~Release() { source->ReleaseFrame(); }
        } release{duplication.get()};
        // A separate hardware pointer can move without a new desktop frame.
        Tick stamp = fromQpc(info.LastPresentTime.QuadPart);
        if (stamp <= newest.stamp || (!stamp && newest.image))
            return false;
        auto src = resource.as<ID3D11Texture2D>();
        // Never wait on the desktop while holding the conversion lock.
        lock_guard lock(*dispatch);
        swap(older, newest);
        if (!newest.image) {
            D3D11_TEXTURE2D_DESC d{};
            src->GetDesc(&d);
            linear = d.Format == DXGI_FORMAT_R16G16B16A16_FLOAT;
            if (!linear && (hdr || d.Format != DXGI_FORMAT_B8G8R8A8_UNORM))
                fail(L"capture_failed", L"Unsupported DXGI texture format " + to_wstring(d.Format));
            size = {int(d.Width), int(d.Height)};
            d.BindFlags = D3D11_BIND_SHADER_RESOURCE;
            d.MiscFlags = 0;
            d.Usage = D3D11_USAGE_DEFAULT;
            d.CPUAccessFlags = 0;
            for (Sample *slot : {&older, &newest}) {
                check(device->CreateTexture2D(&d, nullptr, slot->image.put()), L"DXGI texture");
                check(device->CreateShaderResourceView(slot->image.get(), nullptr, slot->view.put()), L"DXGI view");
            }
        }
        ctx->CopyResource(newest.image.get(), src.get());
        newest.stamp = stamp;
        if (info.AccumulatedFrames > 1)
            combined += info.AccumulatedFrames - 1;
        ++received;
        return true;
    }
    explicit DesktopFeed(GPU &g) : device(g.device), ctx(g.ctx), dispatch(g.dispatch), hdr(g.hdr) {
        if (!g.output)
            fail(L"capture_failed", L"DXGI output duplication unavailable");
        DXGI_FORMAT formats[] = {DXGI_FORMAT_R16G16B16A16_FLOAT, DXGI_FORMAT_B8G8R8A8_UNORM};
        check(g.output->DuplicateOutput1(device.get(), 0, 2, formats,
                                         duplication.put()), L"DXGI duplication");
        DXGI_OUTDUPL_DESC desc{};
        duplication->GetDesc(&desc);
        if (desc.Rotation != DXGI_MODE_ROTATION_IDENTITY && desc.Rotation != DXGI_MODE_ROTATION_UNSPECIFIED)
            fail(L"capture_failed", L"Rotated DXGI display requires WGC");
        if (!acquire(750))
            fail(L"capture_failed", L"DXGI did not deliver a frame");
        reader = jthread([this](stop_token stop) {
            try {
                Apartment apartment;
                // A blocking AcquireNextFrame can hold the driver's device
                // lock even when no desktop updates arrive. Wait off-device.
                Handle timer{CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
                                                    TIMER_ALL_ACCESS)};
                LARGE_INTEGER delay;
                Tick activeUntil = 0;
                while (!stop.stop_requested()) {
                    // Include the cost of acquisition in the interval. Ease
                    // off after a quiet stretch on a static desktop.
                    Tick q = now();
                    delay.QuadPart = q < activeUntil ? -second / 2000 : -second / 500;
                    bool armed = timer.h && SetWaitableTimer(timer, &delay, 0, nullptr, nullptr, FALSE);
                    if (acquire(0))
                        activeUntil = q + second / 10;
                    if (armed)
                        WaitForSingleObject(timer.h, 10);
                    else
                        Sleep(1);
                }
            } catch (...) {
                logError(caught());
                lost = true;
            }
        });
    }
  public:
    bool hdr, linear = false;
    atomic<bool> lost{false};
    atomic<Tick> received{0}, combined{0};
    winrt::Windows::Graphics::SizeInt32 size{};
    // Called under the device dispatch lock. Each recording/replay has its
    // own last-used timestamp and can sample the pair at a different rate.
    bool select(Tick deadline, Tick period, Tick &used, com_ptr<ID3D11ShaderResourceView> &view) const {
        if (newest.stamp <= used)
            return false;
        const auto &sample = useEarlier(older.stamp, newest.stamp, used, deadline, period) ? older : newest;
        view = sample.view;
        used = sample.stamp;
        return true;
    }
    static shared_ptr<DesktopFeed> attach(GPU &g) {
        static mutex guard;
        static map<HMONITOR, weak_ptr<DesktopFeed>> feeds;
        lock_guard lock(guard);
        auto &entry = feeds[g.monitor];
        auto feed = entry.lock();
        if (!feed) {
            feed.reset(new DesktopFeed(g));
            entry = feed;
        } else {
            if (feed->lost || feed->hdr != g.hdr)
                fail(L"capture_failed", L"DXGI display changed");
            g.device = feed->device;
            g.ctx = feed->ctx;
            g.dispatch = feed->dispatch;
            UINT token;
            g.manager = nullptr;
            check_hresult(MFCreateDXGIDeviceManager(&token, g.manager.put()));
            check_hresult(g.manager->ResetDevice(g.device.get(), token));
        }
        return feed;
    }
  private:
    // Destroy first so the reader joins before releasing duplication or textures.
    jthread reader;
};

// WGC can deliver different pictures with the same SystemRelativeTime.
// Compare raw timestamps for regressions. Break ties by one 100 ns tick
// only for selection, never for source statistics or MP4 timestamps.
struct WgcTimeline {
    Tick raw = -1, older = -1, newest = -1;
    bool tied = false;

    constexpr bool accept(Tick stamp) {
        if (stamp < raw)
            return false;
        tied = stamp == raw;
        raw = stamp;
        older = newest;
        newest = max(stamp, newest + 1);
        return true;
    }

    constexpr bool preferOlder(Tick used, Tick deadline, Tick period) const {
        if (!tied)
            return useEarlier(older, newest, used, deadline, period);
        // Keep a fresh pair in delivery order even if both arrived late.
        Tick window = min(period, second / 120);
        return older > used && older >= deadline - window - window / 2;
    }
};

static_assert([] {
    WgcTimeline t;
    return t.accept(90) && t.accept(90) && t.newest == 91 && t.preferOlder(89, 100, 10) &&
           !t.preferOlder(90, 100, 10) && !t.preferOlder(89, 106, 10) &&
           !t.accept(89) && t.raw == 90 && t.newest == 91 &&
           t.accept(90) && t.newest == 92 && t.accept(91) && !t.tied && t.newest == 93 &&
           t.accept(110) && t.newest == 110;
}());

// Single writer under Screen::frames. The pipe reads live replay counters.
struct WgcStats {
    atomic<Tick> batched{0}, equalTimestamps{0}, rejected{0}, superseded{0}, longIntervals{0}, maxInterval{0};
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
    shared_ptr<DesktopFeed> feed;
    Tick feedStart = 0, combinedStart = 0, priorCombined = 0;
    atomic<Tick> wgcFrames{0};
    WgcStats *stats = nullptr;
    WgcTimeline timeline;
    Tick previousStamp = -1, longInterval = 0;
    mutex frames;
    exception_ptr readerError;
    const Tick updateInterval;
    Handle retryReady;
    bool waitingForFrame = false;
    jthread reader;
    shared_ptr<Handle> arrived;
    Direct3D11CaptureFrame before{nullptr}, after{nullptr}, selected{nullptr};
    // Video can borrow one WGC texture instead of allocating a private copy.
    // Leave two slots for selection and one for the next arrival.
    int poolSize = 3;
    bool direct = false;
    void releaseSelected() {
        if (selected) {
            view = nullptr;
            image = nullptr;
            selected = nullptr;
        }
    }
    Tick lastSource = -1;
    void close() {
        if (reader.joinable()) {
            reader.request_stop();
            SetEvent(arrived->h);
            reader.join();
        }
        releaseSelected();
        before = after = nullptr;
        timeline = {};
        lastSource = -1;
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
        pool = Direct3D11CaptureFramePool::CreateFreeThreaded(wrapped, pixel, poolSize, size);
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
        if (updateInterval > 0 && property(L"MinUpdateInterval")) {
            try {
                // Avoid asking WGC for hundreds of full-size GPU copies per
                // second for a 30/60 fps recording. Leave more than two
                // source opportunities per slot for frame selection and jitter.
                session.MinUpdateInterval(winrt::Windows::Foundation::TimeSpan{updateInterval});
            } catch (const winrt::hresult_error &e) {
                cerr << "WGC update interval unavailable: " << winrt::to_string(e.message()) << endl;
            }
        }
        arrived = make_shared<Handle>(CreateEventW(nullptr, FALSE, FALSE, nullptr));
        // The event callback can outlive Screen. Only capture its signal.
        if (arrived->h)
            pool.FrameArrived([signal = arrived](auto &&, auto &&) { SetEvent(signal->h); });
        session.StartCapture();
        windowCapture = hwnd != nullptr;
        Tick end = now() + second * 2;
        while (!image && now() < end) {
            update();
            if (!image)
                Sleep(3);
        }
        if (!image)
            fail(L"capture_failed", L"WGC did not deliver a frame");
    }

    void openWindows(const Options &o) {
        auto &g = gpu;
        if (!GraphicsCaptureSession::IsSupported())
            fail(L"capture_failed", L"Windows Graphics Capture unavailable");
        com_ptr<IInspectable> inspect;
        check_hresult(CreateDirect3D11DeviceFromDXGIDevice(g.device.as<IDXGIDevice>().get(), inspect.put()));
        wrapped = inspect.as<Direct3D11::IDirect3DDevice>();
        pixel = linearInput ? DirectXPixelFormat::R16G16B16A16Float : DirectXPixelFormat::B8G8R8A8UIntNormalized;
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
    }

  public:
    com_ptr<ID3D11ShaderResourceView> view;
    ID3D11Texture2D *texture() const { return image.get(); }
    winrt::Windows::Graphics::SizeInt32 sourceSize() const { return size; }
    bool linearInput = false;
    int cropX = 0, cropY = 0, cropW = 0, cropH = 0;
    float uvRect[4] = {0.f, 0.f, 1.f, 1.f};
    Screen(GPU &g, const Options &o, Format &f, bool video = false)
        : gpu(g), updateInterval(video ? max<Tick>(10000, 2 * second / (5 * o.fps)) : 10000),
          retryReady(video ? CreateEventW(nullptr, FALSE, FALSE, nullptr) : nullptr),
          poolSize(video ? (o.fps >= 120 ? 5 : 4) : 3), direct(video) {
        linearInput = g.hdr;
        if (o.captureMethod == L"dxgi" && !o.hwnd && !o.cursor) {
            try {
                feed = DesktopFeed::attach(g);
                linearInput = feed->linear;
                size = feed->size;
                // Select the texture under the dispatch lock on the first frame.
                feedStart = feed->received.load() - 1;
                combinedStart = feed->combined.load();
            } catch (...) {
                logError(caught());
            }
        }
        if (!feed)
            openWindows(o);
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
    bool windowCapture = false;
    bool ended() const { return closed->load(); }
    bool dxgi() const { return bool(feed); }
    Tick incoming() const { return wgcFrames.load() + (feed ? feed->received.load() - feedStart : 0); }
    Tick combined() const { return feed ? feed->combined.load() - combinedStart : priorCombined; }
    Tick beginMeasurement(WgcStats &counters, int fps) {
        lock_guard lock(frames);
        // Exclude encoder setup. Carry one current frame into the first slot.
        before = nullptr;
        stats = &counters;
        longInterval = 3 * second / (2 * fps);
        return incoming() - 1;
    }
    void endMeasurement() {
        lock_guard lock(frames);
        stats = nullptr;
    }
    void startReader() {
        if (feed || !arrived->h)
            return;
        reader = jthread([this](stop_token stop) {
            try {
                Apartment apartment;
                while (!stop.stop_requested()) {
                    check_hresult(WaitForSingleObject(arrived->h, INFINITE) == WAIT_OBJECT_0 ? S_OK : E_FAIL);
                    if (stop.stop_requested())
                        break;
                    lock_guard lock(frames);
                    drain();
                    if (waitingForFrame && after)
                        SetEvent(retryReady.h);
                }
            } catch (...) {
                lock_guard lock(frames);
                readerError = current_exception();
            }
        });
    }
    // The reader owns the arrival event. Wake a late-frame retry as soon
    // as a frame is queued, with the original high-resolution timer as a cap.
    void waitForFrame(HANDLE timer) {
        if (!reader.joinable() || !retryReady.h) {
            WaitForSingleObject(timer, 2);
            return;
        }
        {
            lock_guard lock(frames);
            if (after)
                return;
            ResetEvent(retryReady.h);
            waitingForFrame = true;
        }
        HANDLE signals[] = {timer, retryReady.h};
        WaitForMultipleObjects(2, signals, FALSE, 2);
        lock_guard lock(frames);
        waitingForFrame = false;
    }
    void pump(const Options &o) {
        if (feed && feed->lost) {
            // A mode switch can invalidate duplication. Keep the output timeline
            // and encoder alive and reacquire the same monitor through WGC.
            wgcFrames = incoming();
            priorCombined = combined();
            feed.reset();
            view = nullptr;
            lastSource = -1;
            openWindows(o);
            startReader();
        }
    }
    // Keep only the newest two unused samples, including late arrivals.
    void drain() {
        for (int i = 0;; ++i) {
            auto next = pool.TryGetNextFrame();
            if (!next)
                break;
            Tick stamp = next.SystemRelativeTime().count();
            if (!timeline.accept(stamp)) {
                if (stats)
                    ++stats->rejected;
                continue;
            }
            if (stats) {
                if (timeline.tied)
                    ++stats->equalTimestamps;
                if (i)
                    ++stats->batched;
                if (before)
                    ++stats->superseded;
                if (previousStamp >= 0) {
                    Tick interval = stamp - previousStamp;
                    if (interval > longInterval)
                        ++stats->longIntervals;
                    if (interval > stats->maxInterval.load())
                        stats->maxInterval = interval;
                }
                previousStamp = stamp;
            }
            ++wgcFrames;
            before = move(after);
            after = move(next);
        }
    }
    bool update(Tick deadline = 0, Tick period = 0) {
        if (feed)
            return feed->select(deadline, period, lastSource, view);
        // Serialize pool recreation with the reader. Collect any arrival
        // that raced the deadline before comparing the two timestamps.
        unique_lock lock(frames);
        if (readerError)
            rethrow_exception(readerError);
        drain();
        if (!after)
            return false;
        bool keep = period && before && timeline.preferOlder(lastSource, deadline, period);
        if (stats && before && !keep)
            ++stats->superseded;
        auto frame = keep ? exchange(before, nullptr) : exchange(after, nullptr);
        before = nullptr;
        Tick chosen = keep ? timeline.older : timeline.newest;
        auto s = frame.ContentSize();
        if (s.Width < 2 || s.Height < 2)
            return false;
        if (s.Width != size.Width || s.Height != size.Height) {
            after = nullptr;
            frame.Close();
            size = s;
            // Release every borrowed frame before recreating the pool.
            // Preserve the previous picture until the resized one arrives.
            if (selected) {
                auto previous = move(image);
                view = nullptr;
                copyImage(previous.get());
                previous = nullptr;
                selected = nullptr;
            }
            pool.Recreate(wrapped, pixel, poolSize, size);
            return false;
        }
        // The local frame keeps the texture alive during setup. Release the old
        // borrowed frame and publish the timestamp before letting the reader run.
        lastSource = chosen;
        releaseSelected();
        lock.unlock();
        com_ptr<ID3D11Texture2D> src;
        check_hresult(frame.Surface()
                          .as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>()
                          ->GetInterface(IID_PPV_ARGS(src.put())));
        if (direct) {
            com_ptr<ID3D11ShaderResourceView> srv;
            if (SUCCEEDED(gpu.device->CreateShaderResourceView(src.get(), nullptr, srv.put()))) {
                selected = move(frame);
                image = move(src);
                view = move(srv);
                return true;
            }
            // Some capture surfaces cannot be bound as shader inputs.
            direct = false;
        }
        copyImage(src.get());
        return true;
    }
  private:
    void copyImage(ID3D11Texture2D *src) {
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
        gpu.ctx->CopyResource(image.get(), src);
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
    void convert(Surface &t, Screen &screen) {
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
    }
    com_ptr<IMFSample> wrap(Surface &t, Tick pts, Tick dur) {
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
