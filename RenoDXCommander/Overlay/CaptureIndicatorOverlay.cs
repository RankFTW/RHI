// CaptureIndicatorOverlay.cs — ShadowPlay-style corner status indicator (green dot when Instant Replay is armed,
// red dot when recording). Click-through, non-activating (never steals game focus), and excluded from WGC
// capture (WDA_EXCLUDEFROMCAPTURE) so it never appears in recorded videos or screenshots.

using System.Runtime.InteropServices;
using RenoDXCommander.Services;

namespace RenoDXCommander.Overlay;

internal sealed class CaptureIndicatorOverlay : IDisposable
{
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const int SW_SHOWNOACTIVATE = 4;
    private const int SW_HIDE = 0;

    private const uint WM_NCHITTEST = 0x0084;
    private const uint WM_MOUSEACTIVATE = 0x0021;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_APP_UPDATE = 0x8001;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_DESTROY = 0x0002;
    private const int HTTRANSPARENT = -1;
    private const int MA_NOACTIVATE = 3;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static readonly UIntPtr TopmostTimerId = new(1);
    private const uint TopmostTimerMs = 1500;

    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const uint ULW_ALPHA = 0x00000002;
    private const byte AC_SRC_OVER = 0x00;
    private const byte AC_SRC_ALPHA = 0x01;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    private const int MarginPx = 18;
    private const int PillHeight = 26;
    private const int SingleWidth = 26;
    private const int DualWidth = 44;

    private const string ClassName = "RHI_CaptureIndicatorOverlay";
    private static readonly WndProcDelegate _wndProc = WndProc;
    private static bool _classRegistered;
    private static readonly object _stateLock = new();
    private static CaptureIndicatorOverlay? _activeInstance;

    private IntPtr _hwnd;
    private readonly ManualResetEventSlim _ready = new(false);
    private bool _showGreen;
    private bool _showRed;
    private string _corner = CaptureProtocol.CornerBottomRight;
    private IntPtr _targetHwnd;
    private bool _disposed;

    public CaptureIndicatorOverlay()
    {
        _activeInstance = this;
        var thread = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "RHI.CaptureIndicator",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _ready.Wait(1000);
    }

    public void Update(bool showGreen, bool showRed, string corner, IntPtr targetHwnd = default)
    {
        if (_disposed) return;
        lock (_stateLock)
        {
            _showGreen = showGreen;
            _showRed = showRed;
            _corner = CaptureProtocol.NormalizeCorner(corner);
            _targetHwnd = targetHwnd;
        }
        var hwnd = _hwnd;
        if (hwnd != IntPtr.Zero)
            PostMessageW(hwnd, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero);
    }

    private void RunLoop()
    {
        try
        {
            var hInst = GetModuleHandleW(null);
            if (!_classRegistered)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                    lpfnWndProc = _wndProc,
                    hInstance = hInst,
                    lpszClassName = ClassName,
                };
                if (RegisterClassExW(ref wc) != 0 || Marshal.GetLastWin32Error() == 1410)
                    _classRegistered = true;
            }

            var hwnd = CreateWindowExW(
                WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE,
                ClassName,
                "RHI Capture Indicator",
                WS_POPUP,
                0, 0, SingleWidth, PillHeight,
                IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);

            _hwnd = hwnd;
            _ready.Set();
            if (hwnd == IntPtr.Zero) return;

            SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);

            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[CaptureIndicatorOverlay] {ex.Message}");
            _ready.Set();
        }
    }

    private void ApplyUpdate(IntPtr hwnd)
    {
        bool green, red;
        string corner;
        IntPtr target;
        lock (_stateLock)
        {
            green = _showGreen;
            red = _showRed;
            corner = _corner;
            target = _targetHwnd;
        }

        if (!green && !red)
        {
            KillTimer(hwnd, TopmostTimerId);
            ShowWindow(hwnd, SW_HIDE);
            return;
        }

        int w = (green && red) ? DualWidth : SingleWidth;
        int h = PillHeight;

        // Position on the target window's monitor (or primary monitor)
        var hMon = MonitorFromWindow(target != IntPtr.Zero ? target : hwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (hMon == IntPtr.Zero || !GetMonitorInfoW(hMon, ref mi))
            return;

        var r = mi.rcMonitor;
        int x = corner is CaptureProtocol.CornerTopLeft or CaptureProtocol.CornerBottomLeft
            ? r.Left + MarginPx
            : r.Right - w - MarginPx;
        int y = corner is CaptureProtocol.CornerTopLeft or CaptureProtocol.CornerTopRight
            ? r.Top + MarginPx
            : r.Bottom - h - MarginPx;

        RenderPill(hwnd, x, y, w, h, green, red);
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        SetTimer(hwnd, TopmostTimerId, TopmostTimerMs, IntPtr.Zero);
        CrashReporter.Log($"[CaptureIndicatorOverlay] Shown (green={green}, red={red}, corner={corner}, rect={x},{y} {w}x{h})");
    }

    private static unsafe void RenderPill(IntPtr hwnd, int x, int y, int w, int h, bool green, bool red)
    {
        var screenDc = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            }
        };

        var hBmp = CreateDIBSection(memDc, ref bmi, 0, out var bitsPtr, IntPtr.Zero, 0);
        if (hBmp == IntPtr.Zero || bitsPtr == IntPtr.Zero)
        {
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
            return;
        }

        var oldBmp = SelectObject(memDc, hBmp);
        try
        {
            uint* px = (uint*)bitsPtr;
            new Span<uint>(px, w * h).Clear();

            // 1. Subtle dark translucent rounded pill backdrop (so dots stay visible over bright HDR scenes)
            float rad = h * 0.5f;
            float leftCx = rad;
            float rightCx = w - rad;
            float cy = h * 0.5f;
            for (int py = 0; py < h; py++)
            {
                for (int pxX = 0; pxX < w; pxX++)
                {
                    float fx = pxX + 0.5f;
                    float fy = py + 0.5f;
                    float cx = Math.Clamp(fx, leftCx, rightCx);
                    float dist = MathF.Sqrt((fx - cx) * (fx - cx) + (fy - cy) * (fy - cy));
                    float cov = Math.Clamp(rad - dist + 0.5f, 0f, 1f);
                    if (cov > 0f)
                    {
                        byte a = (byte)MathF.Round(cov * 155f);
                        byte bgR = (byte)((12 * a) / 255);
                        byte bgG = (byte)((16 * a) / 255);
                        byte bgB = (byte)((24 * a) / 255);
                        px[py * w + pxX] = ((uint)a << 24) | ((uint)bgR << 16) | ((uint)bgG << 8) | bgB;
                    }
                }
            }

            // 2. Draw crisp anti-aliased dot(s): red (#EF4444) for recording, green (#22C55E) for Instant Replay
            if (red && green)
            {
                DrawDot(px, w, h, 13f, cy, 5.5f, 239, 68, 68);
                DrawDot(px, w, h, w - 13f, cy, 5.5f, 34, 197, 94);
            }
            else if (red)
            {
                DrawDot(px, w, h, w * 0.5f, cy, 6.0f, 239, 68, 68);
            }
            else if (green)
            {
                DrawDot(px, w, h, w * 0.5f, cy, 6.0f, 34, 197, 94);
            }

            var ptSrc = new POINT { X = 0, Y = 0 };
            var ptDst = new POINT { X = x, Y = y };
            var sz = new SIZE { cx = w, cy = h };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AC_SRC_ALPHA,
            };
            UpdateLayeredWindow(hwnd, screenDc, ref ptDst, ref sz, memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memDc, oldBmp);
            DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static unsafe void DrawDot(uint* px, int w, int h, float cx, float cy, float radius, byte r, byte g, byte b)
    {
        for (int py = 0; py < h; py++)
        {
            for (int pxX = 0; pxX < w; pxX++)
            {
                float dx = (pxX + 0.5f) - cx;
                float dy = (py + 0.5f) - cy;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float cov = Math.Clamp(radius - dist + 0.5f, 0f, 1f);
                if (cov <= 0f) continue;

                // Alpha-composite premultiplied foreground dot over pill background
                uint dst = px[py * w + pxX];
                float dstA = ((dst >> 24) & 0xFF) / 255f;
                float dstR = ((dst >> 16) & 0xFF) / 255f;
                float dstG = ((dst >> 8) & 0xFF) / 255f;
                float dstB = (dst & 0xFF) / 255f;

                float srcA = cov;
                float srcR = (r / 255f) * srcA;
                float srcG = (g / 255f) * srcA;
                float srcB = (b / 255f) * srcA;

                float inv = 1f - srcA;
                byte outA = (byte)Math.Clamp((int)MathF.Round((srcA + dstA * inv) * 255f), 0, 255);
                byte outR = (byte)Math.Clamp((int)MathF.Round((srcR + dstR * inv) * 255f), 0, 255);
                byte outG = (byte)Math.Clamp((int)MathF.Round((srcG + dstG * inv) * 255f), 0, 255);
                byte outB = (byte)Math.Clamp((int)MathF.Round((srcB + dstB * inv) * 255f), 0, 255);
                px[py * w + pxX] = ((uint)outA << 24) | ((uint)outR << 16) | ((uint)outG << 8) | outB;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var hwnd = Interlocked.Exchange(ref _hwnd, IntPtr.Zero);
        if (hwnd != IntPtr.Zero)
            PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        if (ReferenceEquals(_activeInstance, this))
            _activeInstance = null;
        _ready.Dispose();
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_NCHITTEST: return (IntPtr)HTTRANSPARENT;
            case WM_MOUSEACTIVATE: return (IntPtr)MA_NOACTIVATE;
            case WM_APP_UPDATE:
                _activeInstance?.ApplyUpdate(hwnd);
                return IntPtr.Zero;
            case WM_TIMER:
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                return IntPtr.Zero;
            case WM_CLOSE:
                KillTimer(hwnd, TopmostTimerId);
                DestroyWindow(hwnd);
                return IntPtr.Zero;
            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName, lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }
    [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hwnd, UIntPtr uIDEvent);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int nExitCode);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr ho);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? lpModuleName);
}
