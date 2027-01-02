#pragma once
#include "gpu.h"
#include <wincodec.h>
#include <shlwapi.h>

namespace cap {
struct ScreenshotResult {
    int width = 0, height = 0;
    uint64_t bytes = 0;
    bool hdr = false;
};

struct FrozenMonitor {
    int width = 0, height = 0;
    UINT rowPitch = 0;
    DXGI_FORMAT format = DXGI_FORMAT_B8G8R8A8_UNORM;
    bool gpuHdr = false;
    vector<uint8_t> pixels;
};

inline float halfToFloat(uint16_t h) {
    uint32_t s = (h >> 15) & 1u;
    uint32_t e = (h >> 10) & 0x1Fu;
    uint32_t m = h & 0x3FFu;
    float v = 0.f;
    if (e == 0) {
        v = ldexpf(float(m), -24);
    } else if (e == 31) {
        v = (m == 0) ? 65504.f : 0.f;
    } else {
        v = ldexpf(float(m | 0x400u), int(e) - 25);
    }
    return s ? -v : v;
}

inline uint32_t pngCrc32(const uint8_t *data, size_t len) {
    uint32_t crc = 0xFFFFFFFFu;
    for (size_t i = 0; i < len; ++i) {
        crc ^= data[i];
        for (int b = 0; b < 8; ++b)
            crc = (crc & 1u) ? ((crc >> 1) ^ 0xEDB88320u) : (crc >> 1);
    }
    return ~crc;
}

inline float pqEncode(float linear01) {
    float x = clamp(linear01, 0.f, 1.f);
    float y = powf(x, 0.1593017578125f);
    return powf((0.8359375f + 18.8515625f * y) / (1.f + 18.6875f * y), 78.84375f);
}

inline uint8_t srgbByte(float linear) {
    float x = clamp(linear, 0.f, 1.f);
    float s = (x <= 0.0031308f) ? (x * 12.92f) : (1.055f * powf(x, 1.f / 2.4f) - 0.055f);
    return uint8_t(roundf(clamp(s, 0.f, 1.f) * 255.f));
}

inline ScreenshotResult encodeRegionToPng(
    const uint8_t *baseData, UINT rowPitch, DXGI_FORMAT format, bool gpuHdr,
    int x, int y, int w, int h, const wstring &hdrMode, const wstring &path) {
    bool isFloat16 = format == DXGI_FORMAT_R16G16B16A16_FLOAT;
    bool writeHdrPng = isFloat16 && gpuHdr && hdrMode == L"auto";
    bool tonemap = isFloat16 && !writeHdrPng && hdrMode == L"tonemap";
    size_t bpp = isFloat16 ? 8 : 4;

    com_ptr<IWICImagingFactory> wic;
    check(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(wic.put())),
          L"WIC factory");

    com_ptr<IStream> memStream;
    check(CreateStreamOnHGlobal(nullptr, TRUE, memStream.put()), L"Create memory stream");

    com_ptr<IWICBitmapEncoder> encoder;
    check(wic->CreateEncoder(GUID_ContainerFormatPng, nullptr, encoder.put()), L"Create PNG encoder");
    check(encoder->Initialize(memStream.get(), WICBitmapEncoderNoCache), L"Init PNG encoder");

    com_ptr<IWICBitmapFrameEncode> frame;
    check(encoder->CreateNewFrame(frame.put(), nullptr), L"Create PNG frame");
    check(frame->Initialize(nullptr), L"Init PNG frame");
    check(frame->SetSize(UINT(w), UINT(h)), L"Set PNG size");

    if (writeHdrPng) {
        WICPixelFormatGUID pf = GUID_WICPixelFormat48bppRGB;
        check(frame->SetPixelFormat(&pf), L"Set HDR PNG format");
        size_t stride = size_t(w) * 6;
        vector<uint8_t> buf(stride * size_t(h));
        for (int row = 0; row < h; ++row) {
            const uint16_t *src = reinterpret_cast<const uint16_t *>(
                baseData + size_t(y + row) * rowPitch + size_t(x) * bpp);
            uint16_t *dst = reinterpret_cast<uint16_t *>(buf.data() + size_t(row) * stride);
            for (int col = 0; col < w; ++col) {
                float r = halfToFloat(src[col * 4 + 0]);
                float g = halfToFloat(src[col * 4 + 1]);
                float b = halfToFloat(src[col * 4 + 2]);
                float r2020 = 0.6274040f * r + 0.3292820f * g + 0.0433136f * b;
                float g2020 = 0.0690970f * r + 0.9195400f * g + 0.0113612f * b;
                float b2020 = 0.0163916f * r + 0.0880132f * g + 0.8955950f * b;
                dst[col * 3 + 0] = uint16_t(roundf(pqEncode(r2020 * 0.008f) * 65535.f));
                dst[col * 3 + 1] = uint16_t(roundf(pqEncode(g2020 * 0.008f) * 65535.f));
                dst[col * 3 + 2] = uint16_t(roundf(pqEncode(b2020 * 0.008f) * 65535.f));
            }
        }
        check(frame->WritePixels(UINT(h), UINT(stride), UINT(buf.size()), buf.data()), L"Write HDR PNG pixels");
    } else if (isFloat16) {
        // WIC's PNG encoder does not support 24bppRGB (it silently negotiates it to 24bppBGR);
        // request 24bppBGR explicitly and write B, G, R so red and blue are never swapped.
        WICPixelFormatGUID pf = GUID_WICPixelFormat24bppBGR;
        check(frame->SetPixelFormat(&pf), L"Set SDR PNG format");
        size_t stride = size_t(w) * 3;
        vector<uint8_t> buf(stride * size_t(h));
        for (int row = 0; row < h; ++row) {
            const uint16_t *src = reinterpret_cast<const uint16_t *>(
                baseData + size_t(y + row) * rowPitch + size_t(x) * bpp);
            uint8_t *dst = buf.data() + size_t(row) * stride;
            for (int col = 0; col < w; ++col) {
                float rgb[3] = {
                    halfToFloat(src[col * 4 + 0]),
                    halfToFloat(src[col * 4 + 1]),
                    halfToFloat(src[col * 4 + 2]),
                };
                uint8_t out[3];
                for (int c = 0; c < 3; ++c) {
                    float v = rgb[c];
                    if (tonemap) {
                        float t = max(v, 0.f) * 0.4f;
                        v = (t * (2.51f * t + 0.03f)) / (t * (2.43f * t + 0.59f) + 0.14f);
                    }
                    out[c] = srgbByte(v);
                }
                dst[col * 3 + 0] = out[2]; // B
                dst[col * 3 + 1] = out[1]; // G
                dst[col * 3 + 2] = out[0]; // R
            }
        }
        check(frame->WritePixels(UINT(h), UINT(stride), UINT(buf.size()), buf.data()), L"Write tonemapped PNG pixels");
    } else {
        WICPixelFormatGUID pf = GUID_WICPixelFormat24bppBGR;
        check(frame->SetPixelFormat(&pf), L"Set BGR PNG format");
        size_t stride = size_t(w) * 3;
        vector<uint8_t> buf(stride * size_t(h));
        for (int row = 0; row < h; ++row) {
            const uint8_t *src = baseData + size_t(y + row) * rowPitch + size_t(x) * bpp;
            uint8_t *dst = buf.data() + size_t(row) * stride;
            for (int col = 0; col < w; ++col) {
                dst[col * 3 + 0] = src[col * 4 + 0];
                dst[col * 3 + 1] = src[col * 4 + 1];
                dst[col * 3 + 2] = src[col * 4 + 2];
            }
        }
        check(frame->WritePixels(UINT(h), UINT(stride), UINT(buf.size()), buf.data()), L"Write SDR PNG pixels");
    }

    check(frame->Commit(), L"Commit PNG frame");
    check(encoder->Commit(), L"Commit PNG encoder");

    STATSTG st{};
    check(memStream->Stat(&st, STATFLAG_NONAME), L"Stat PNG stream");
    size_t pngSize = size_t(st.cbSize.QuadPart);
    HGLOBAL hMem = nullptr;
    check(GetHGlobalFromStream(memStream.get(), &hMem), L"Get PNG memory");
    const uint8_t *pngBytes = static_cast<const uint8_t *>(GlobalLock(hMem));
    if (!pngBytes)
        fail(L"io_error", L"Failed to lock PNG memory");
    struct UnlockGlobal {
        HGLOBAL h;
        ~UnlockGlobal() { GlobalUnlock(h); }
    } unlockG{hMem};

    filesystem::path outPath(path);
    if (outPath.has_parent_path())
        filesystem::create_directories(outPath.parent_path());

    ofstream out(outPath, ios::binary | ios::trunc);
    if (!out)
        fail(L"io_error", L"Could not open screenshot output file");

    uint64_t written = 0;
    if (writeHdrPng && pngSize >= 33) {
        // Insert PNG 3rd Edition cICP chunk immediately after IHDR (byte offset 33):
        // Primaries = 9 (BT.2020), Transfer = 16 (ST.2084 PQ), Matrix = 0 (RGB), FullRange = 1.
        static const uint8_t cicpTypeAndData[8] = {'c', 'I', 'C', 'P', 9, 16, 0, 1};
        uint32_t crc = pngCrc32(cicpTypeAndData, sizeof(cicpTypeAndData));
        uint8_t chunk[16] = {
            0, 0, 0, 4,
            'c', 'I', 'C', 'P',
            9, 16, 0, 1,
            uint8_t((crc >> 24) & 0xFF),
            uint8_t((crc >> 16) & 0xFF),
            uint8_t((crc >> 8) & 0xFF),
            uint8_t(crc & 0xFF),
        };
        out.write(reinterpret_cast<const char *>(pngBytes), 33);
        out.write(reinterpret_cast<const char *>(chunk), sizeof(chunk));
        out.write(reinterpret_cast<const char *>(pngBytes + 33), pngSize - 33);
        written = pngSize + sizeof(chunk);
    } else {
        out.write(reinterpret_cast<const char *>(pngBytes), pngSize);
        written = pngSize;
    }
    out.flush();
    if (!out)
        fail(L"io_error", L"Failed to write screenshot PNG");

    return {w, h, written, writeHdrPng};
}

inline vector<FrozenMonitor> freezeAllMonitors(bool includeCursor) {
    int count = 0;
    EnumDisplayMonitors(
        nullptr, nullptr,
        [](HMONITOR, HDC, LPRECT, LPARAM p) -> BOOL {
            ++(*reinterpret_cast<int *>(p));
            return TRUE;
        },
        reinterpret_cast<LPARAM>(&count));

    vector<FrozenMonitor> frozen;
    frozen.reserve(max(1, count));
    for (int i = 0; i < count; ++i) {
        Options o;
        o.monitor = i;
        o.cursor = includeCursor;
        GPU gpu(o);
        Format fmt{};
        Screen screen(gpu, o, fmt);
        ID3D11Texture2D *srcTex = screen.texture();
        if (!srcTex)
            fail(L"capture_failed", L"No frame captured for monitor freeze");

        D3D11_TEXTURE2D_DESC srcDesc{};
        srcTex->GetDesc(&srcDesc);

        D3D11_TEXTURE2D_DESC stageDesc{};
        stageDesc.Width = srcDesc.Width;
        stageDesc.Height = srcDesc.Height;
        stageDesc.MipLevels = 1;
        stageDesc.ArraySize = 1;
        stageDesc.Format = srcDesc.Format;
        stageDesc.SampleDesc = {1, 0};
        stageDesc.Usage = D3D11_USAGE_STAGING;
        stageDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;

        com_ptr<ID3D11Texture2D> staging;
        check(gpu.device->CreateTexture2D(&stageDesc, nullptr, staging.put()), L"Create freeze staging texture");
        gpu.ctx->CopyResource(staging.get(), srcTex);

        D3D11_MAPPED_SUBRESOURCE mapped{};
        check(gpu.ctx->Map(staging.get(), 0, D3D11_MAP_READ, 0, &mapped), L"Map freeze staging texture");
        struct UnmapGuard {
            ID3D11DeviceContext *ctx;
            ID3D11Resource *res;
            ~UnmapGuard() { ctx->Unmap(res, 0); }
        } unmap{gpu.ctx.get(), staging.get()};

        FrozenMonitor fm;
        fm.width = int(srcDesc.Width);
        fm.height = int(srcDesc.Height);
        fm.rowPitch = mapped.RowPitch;
        fm.format = srcDesc.Format;
        fm.gpuHdr = gpu.hdr;
        fm.pixels.resize(size_t(mapped.RowPitch) * size_t(srcDesc.Height));
        memcpy(fm.pixels.data(), mapped.pData, fm.pixels.size());
        frozen.push_back(move(fm));
    }
    return frozen;
}

inline ScreenshotResult saveFrozenScreenshot(const vector<FrozenMonitor> &frozen, const Options &o, const wstring &path) {
    if (o.monitor < 0 || size_t(o.monitor) >= frozen.size())
        fail(L"not_active", L"No frozen screen available for that monitor");
    const auto &fm = frozen[o.monitor];
    int x = 0, y = 0, w = fm.width, h = fm.height;
    if (o.cropW > 0 && o.cropH > 0) {
        x = clamp(o.cropX, 0, max(0, fm.width - 1));
        y = clamp(o.cropY, 0, max(0, fm.height - 1));
        w = clamp(o.cropW, 1, fm.width - x);
        h = clamp(o.cropH, 1, fm.height - y);
    }
    return encodeRegionToPng(fm.pixels.data(), fm.rowPitch, fm.format, fm.gpuHdr, x, y, w, h, o.hdrMode, path);
}

inline ScreenshotResult takeScreenshot(const Options &o, const wstring &path) {
    GPU gpu(o);
    Format fmt{};
    Screen screen(gpu, o, fmt);
    ID3D11Texture2D *srcTex = screen.texture();
    if (!srcTex)
        fail(L"capture_failed", L"No frame captured for screenshot");

    D3D11_TEXTURE2D_DESC srcDesc{};
    srcTex->GetDesc(&srcDesc);

    int x = clamp(screen.cropX, 0, max(0, int(srcDesc.Width) - 1));
    int y = clamp(screen.cropY, 0, max(0, int(srcDesc.Height) - 1));
    int w = clamp(screen.cropW, 1, int(srcDesc.Width) - x);
    int h = clamp(screen.cropH, 1, int(srcDesc.Height) - y);

    D3D11_TEXTURE2D_DESC stageDesc{};
    stageDesc.Width = UINT(w);
    stageDesc.Height = UINT(h);
    stageDesc.MipLevels = 1;
    stageDesc.ArraySize = 1;
    stageDesc.Format = srcDesc.Format;
    stageDesc.SampleDesc = {1, 0};
    stageDesc.Usage = D3D11_USAGE_STAGING;
    stageDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;

    com_ptr<ID3D11Texture2D> staging;
    check(gpu.device->CreateTexture2D(&stageDesc, nullptr, staging.put()), L"Create staging texture");

    D3D11_BOX box{UINT(x), UINT(y), 0, UINT(x + w), UINT(y + h), 1};
    gpu.ctx->CopySubresourceRegion(staging.get(), 0, 0, 0, 0, srcTex, 0, &box);

    D3D11_MAPPED_SUBRESOURCE mapped{};
    check(gpu.ctx->Map(staging.get(), 0, D3D11_MAP_READ, 0, &mapped), L"Map staging texture");
    struct UnmapGuard {
        ID3D11DeviceContext *ctx;
        ID3D11Resource *res;
        ~UnmapGuard() { ctx->Unmap(res, 0); }
    } unmap{gpu.ctx.get(), staging.get()};

    return encodeRegionToPng(static_cast<const uint8_t *>(mapped.pData), mapped.RowPitch, srcDesc.Format,
                             gpu.hdr, 0, 0, w, h, o.hdrMode, path);
}
} // namespace cap
