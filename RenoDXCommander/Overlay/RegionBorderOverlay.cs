// RegionBorderOverlay.cs — thin, click-through, non-activating Win32 outline drawn just outside an active
// region recording rectangle. Never steals game focus (WS_EX_NOACTIVATE | WS_EX_TRANSPARENT) and is excluded
// from WGC capture (WDA_EXCLUDEFROMCAPTURE) so it never appears in the recorded video.

using System.Runtime.InteropServices;
using RenoDXCommander.Services;

namespace RenoDXCommander.Overlay;

internal sealed class RegionBorderOverlay : IDisposable
{
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const int SW_SHOWNOACTIVATE = 4;

    private const uint WM_NCHITTEST = 0x0084;
    private const uint WM_MOUSEACTIVATE = 0x0021;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_DESTROY = 0x0002;
    private const int HTTRANSPARENT = -1;
    private const int MA_NOACTIVATE = 3;

    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const uint ULW_ALPHA = 0x00000002;
    private const byte AC_SRC_OVER = 0x00;
    private const byte AC_SRC_ALPHA = 0x01;
    private const int BorderThickness = 2;

    private const string ClassName = "RHI_RegionBorderOverlay";
    private static readonly WndProcDelegate _wndProc = WndProc;
    private static bool _classRegistered;

    private IntPtr _hwnd;
    private readonly ManualResetEventSlim _ready = new(false);

    public static RegionBorderOverlay Show(int screenX, int screenY, int screenW, int screenH)
    {
        var overlay = new RegionBorderOverlay();
        overlay.Start(screenX - BorderThickness, screenY - BorderThickness,
            screenW + BorderThickness * 2, screenH + BorderThickness * 2);
        return overlay;
    }

    private void Start(int x, int y, int w, int h)
    {
        var thread = new Thread(() =>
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
                    "RHI Recording Region",
                    WS_POPUP,
                    x, y, w, h,
                    IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);

                _hwnd = hwnd;
                _ready.Set();
                if (hwnd == IntPtr.Zero) return;

                SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
                RenderBorder(hwnd, x, y, w, h);
                ShowWindow(hwnd, SW_SHOWNOACTIVATE);

                while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[RegionBorderOverlay] {ex.Message}");
                _ready.Set();
            }
        })
        {
            IsBackground = true,
            Name = "RHI.RegionBorder",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _ready.Wait(1000);
    }

    private static unsafe void RenderBorder(IntPtr hwnd, int x, int y, int w, int h)
    {
        if (w <= 0 || h <= 0) return;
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
            int total = w * h;
            for (int i = 0; i < total; i++) px[i] = 0; // fully transparent interior

            // Crisp red recording border (#EF4444, premultiplied BGRA with alpha=230)
            // R=239*230/255=215, G=68*230/255=61, B=68*230/255=61 -> 0xE6D73D3D
            uint red = 0xE6D73D3Du;
            for (int t = 0; t < BorderThickness; t++)
            {
                int top = t;
                int bot = h - 1 - t;
                for (int cx = 0; cx < w; cx++)
                {
                    if (top < h) px[top * w + cx] = red;
                    if (bot >= 0) px[bot * w + cx] = red;
                }
                int left = t;
                int right = w - 1 - t;
                for (int cy = 0; cy < h; cy++)
                {
                    if (left < w) px[cy * w + left] = red;
                    if (right >= 0) px[cy * w + right] = red;
                }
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

    public void Dispose()
    {
        var hwnd = Interlocked.Exchange(ref _hwnd, IntPtr.Zero);
        if (hwnd != IntPtr.Zero)
            PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        _ready.Dispose();
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) => msg switch
    {
        WM_NCHITTEST => (IntPtr)HTTRANSPARENT,
        WM_MOUSEACTIVATE => (IntPtr)MA_NOACTIVATE,
        WM_CLOSE => DestroyAndZero(hwnd),
        WM_DESTROY => QuitAndZero(),
        _ => DefWindowProcW(hwnd, msg, wParam, lParam),
    };

    private static IntPtr DestroyAndZero(IntPtr hwnd) { DestroyWindow(hwnd); return IntPtr.Zero; }
    private static IntPtr QuitAndZero() { PostQuitMessage(0); return IntPtr.Zero; }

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

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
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
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr ho);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? lpModuleName);
}
