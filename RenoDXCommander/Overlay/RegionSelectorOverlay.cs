// RegionSelectorOverlay.cs — ShareX-style fullscreen region selector for region recording and HDR snips.
// Hovering automatically highlights windows and sub-regions (panels/controls) in Z-order — click once to
// capture the highlighted region, or click-and-drag (>6 px) to draw any custom rectangle.
// Pure Win32 layered window spanning the virtual desktop; excluded from WGC via WDA_EXCLUDEFROMCAPTURE.

using System.Runtime.InteropServices;
using RenoDXCommander.Services;

namespace RenoDXCommander.Overlay;

public sealed record RegionSelection(
    int MonitorIndex,
    int CropX,
    int CropY,
    int CropW,
    int CropH,
    int ScreenX,
    int ScreenY,
    int ScreenW,
    int ScreenH,
    int MonitorW,
    int MonitorH);

internal static class RegionSelectorOverlay
{
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_LAYERED = 0x00080000;

    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_SETCURSOR = 0x0020;

    private const int VK_ESCAPE = 0x1B;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const uint ULW_ALPHA = 0x00000002;
    private const byte AC_SRC_OVER = 0x00;
    private const byte AC_SRC_ALPHA = 0x01;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint MONITORINFOF_PRIMARY = 1;
    private const int IDC_CROSS = 32515;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT_STYLE = 0x00000020L;
    private const long WS_EX_NOACTIVATE_STYLE = 0x08000000L;
    private const uint SRCCOPY = 0x00CC0020;
    private const uint CAPTUREBLT = 0x40000000;
    private const int DragThresholdPx = 6;

    private sealed class WindowSnapshot
    {
        public RECT Bounds;
        public List<RECT> Children = new();
    }

    private static int _active;
    private static readonly WndProcDelegate _wndProc = WndProc;
    private static bool _classRegistered;
    private const string ClassName = "RHI_RegionSelectorOverlay";

    // Per-session state (only one selector can be active at a time)
    private static int _vx, _vy, _vw, _vh;
    private static bool _mouseDown;
    private static bool _dragging;
    private static int _startX, _startY, _curX, _curY;
    private static bool _hasHover;
    private static RECT _hoverRect; // in virtual-overlay local coordinates (0.._vw, 0.._vh)
    private static List<WindowSnapshot> _windows = new();
    private static List<(IntPtr Handle, RECT Bounds, bool IsPrimary)> _monitors = new();
    private static RegionSelection? _result;
    private static IntPtr _hCrossCursor;
    // Reusable DIB surface for fast, flicker-free rendering even across dual ultrawide monitors
    private static IntPtr _memDc;
    private static IntPtr _hBmp;
    private static IntPtr _oldBmp;
    private static IntPtr _bitsPtr;
    // Frozen screen pixels (bright + dimmed) when freezeScreen=true so disappearing tooltips/menus stay visible
    private static uint[]? _frozenBright;
    private static uint[]? _frozenDim;

    /// <summary>
    /// Opens the fullscreen region selector and awaits the user's click (detected window/section)
    /// or drag (custom box), or null if cancelled with Esc / right-click.
    /// When <paramref name="freezeScreen"/> is true, freezes the screen immediately before showing the overlay.
    /// </summary>
    public static Task<RegionSelection?> SelectAsync(bool freezeScreen = false)
    {
        if (Interlocked.CompareExchange(ref _active, 1, 0) != 0)
            return Task.FromResult<RegionSelection?>(null);

        var tcs = new TaskCompletionSource<RegionSelection?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                _result = null;
                _mouseDown = false;
                _dragging = false;
                _hasHover = false;
                _vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
                _vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
                _vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
                _vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
                if (_vw <= 0 || _vh <= 0)
                {
                    tcs.TrySetResult(null);
                    return;
                }

                // Snapshot visible windows & child regions in Z-order BEFORE creating our overlay
                _monitors = EnumerateMonitorsPrimaryFirst();
                _windows = SnapshotWindows();
                if (freezeScreen)
                    CaptureFrozenBackdrop();

                _hCrossCursor = LoadCursorW(IntPtr.Zero, (IntPtr)IDC_CROSS);
                var hInst = GetModuleHandleW(null);
                if (!_classRegistered)
                {
                    var wc = new WNDCLASSEXW
                    {
                        cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                        lpfnWndProc = _wndProc,
                        hInstance = hInst,
                        hCursor = _hCrossCursor,
                        lpszClassName = ClassName,
                    };
                    if (RegisterClassExW(ref wc) != 0 || Marshal.GetLastWin32Error() == 1410)
                        _classRegistered = true;
                }

                var hwnd = CreateWindowExW(
                    WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED,
                    ClassName,
                    "RHI Region Selector",
                    WS_POPUP | WS_VISIBLE,
                    _vx, _vy, _vw, _vh,
                    IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);

                if (hwnd == IntPtr.Zero)
                {
                    tcs.TrySetResult(null);
                    return;
                }

                SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);

                // Initialize hover highlight at the current cursor position immediately
                if (GetCursorPos(out var pt))
                    UpdateHover(pt.X - _vx, pt.Y - _vy);

                RenderOverlay(hwnd);
                SetForegroundWindow(hwnd);
                SetFocus(hwnd);
                SetCursor(_hCrossCursor);

                while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }

                tcs.TrySetResult(_result);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[RegionSelectorOverlay] {ex.Message}");
                tcs.TrySetResult(null);
            }
            finally
            {
                FreeSurface();
                _frozenBright = null;
                _frozenDim = null;
                _windows.Clear();
                Interlocked.Exchange(ref _active, 0);
            }
        })
        {
            IsBackground = true,
            Name = "RHI.RegionSelector",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_SETCURSOR:
                SetCursor(_hCrossCursor);
                return (IntPtr)1;

            case WM_LBUTTONDOWN:
                _mouseDown = true;
                _dragging = false;
                _startX = _curX = (short)(lParam.ToInt64() & 0xFFFF);
                _startY = _curY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                SetCapture(hwnd);
                return IntPtr.Zero;

            case WM_MOUSEMOVE:
            {
                int mx = (short)(lParam.ToInt64() & 0xFFFF);
                int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                if (_mouseDown)
                {
                    _curX = mx;
                    _curY = my;
                    if (!_dragging && (Math.Abs(_curX - _startX) > DragThresholdPx || Math.Abs(_curY - _startY) > DragThresholdPx))
                        _dragging = true;
                    if (_dragging)
                        RenderOverlay(hwnd);
                }
                else
                {
                    if (UpdateHover(mx, my))
                        RenderOverlay(hwnd);
                }
                return IntPtr.Zero;
            }

            case WM_LBUTTONUP:
                if (_mouseDown)
                {
                    _mouseDown = false;
                    ReleaseCapture();
                    _curX = (short)(lParam.ToInt64() & 0xFFFF);
                    _curY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);

                    if (_dragging)
                    {
                        _dragging = false;
                        int rx = Math.Min(_startX, _curX);
                        int ry = Math.Min(_startY, _curY);
                        int rw = Math.Abs(_curX - _startX);
                        int rh = Math.Abs(_curY - _startY);
                        if (rw >= 16 && rh >= 16)
                            _result = BuildSelection(_vx + rx, _vy + ry, rw, rh);
                    }
                    else if (_hasHover)
                    {
                        int rw = _hoverRect.Right - _hoverRect.Left;
                        int rh = _hoverRect.Bottom - _hoverRect.Top;
                        if (rw >= 16 && rh >= 16)
                            _result = BuildSelection(_vx + _hoverRect.Left, _vy + _hoverRect.Top, rw, rh);
                    }
                    DestroyWindow(hwnd);
                }
                return IntPtr.Zero;

            case WM_RBUTTONDOWN:
                if (_mouseDown) ReleaseCapture();
                _mouseDown = false;
                _dragging = false;
                _result = null;
                DestroyWindow(hwnd);
                return IntPtr.Zero;

            case WM_KEYDOWN:
                if ((int)wParam == VK_ESCAPE)
                {
                    if (_mouseDown) ReleaseCapture();
                    _mouseDown = false;
                    _dragging = false;
                    _result = null;
                    DestroyWindow(hwnd);
                }
                return IntPtr.Zero;

            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static bool UpdateHover(int localX, int localY)
    {
        int sx = _vx + localX;
        int sy = _vy + localY;
        RECT found = default;
        bool has = false;

        // 1. Hit-test visible top-level windows in Z-order (front-to-back)
        foreach (var win in _windows)
        {
            if (!Contains(win.Bounds, sx, sy)) continue;

            // Check if a distinct smaller child section/panel inside this window contains the cursor
            RECT best = win.Bounds;
            long bestArea = (long)(best.Right - best.Left) * (best.Bottom - best.Top);
            foreach (var child in win.Children)
            {
                if (!Contains(child, sx, sy)) continue;
                long area = (long)(child.Right - child.Left) * (child.Bottom - child.Top);
                if (area > 0 && area < bestArea)
                {
                    best = child;
                    bestArea = area;
                }
            }
            found = best;
            has = true;
            break;
        }

        // 2. Fallback to the monitor containing the cursor (bare desktop)
        if (!has)
        {
            foreach (var mon in _monitors)
            {
                if (Contains(mon.Bounds, sx, sy))
                {
                    found = mon.Bounds;
                    has = true;
                    break;
                }
            }
        }

        if (!has)
        {
            if (!_hasHover) return false;
            _hasHover = false;
            return true;
        }

        var local = new RECT
        {
            Left = Math.Clamp(found.Left - _vx, 0, _vw - 1),
            Top = Math.Clamp(found.Top - _vy, 0, _vh - 1),
            Right = Math.Clamp(found.Right - _vx, 1, _vw),
            Bottom = Math.Clamp(found.Bottom - _vy, 1, _vh),
        };

        if (_hasHover &&
            _hoverRect.Left == local.Left && _hoverRect.Top == local.Top &&
            _hoverRect.Right == local.Right && _hoverRect.Bottom == local.Bottom)
            return false;

        _hasHover = true;
        _hoverRect = local;
        return true;
    }

    private static List<WindowSnapshot> SnapshotWindows()
    {
        var result = new List<WindowSnapshot>();
        var clsBuf = new char[128];

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;

            // Skip cloaked UWP/shell windows
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            // Skip click-through overlays and non-activating tool overlays (e.g. RHI.DropHelper, HUD widgets)
            long exStyle = GetWindowLongPtrW(hwnd, GWL_EXSTYLE).ToInt64();
            if ((exStyle & WS_EX_TRANSPARENT_STYLE) != 0)
                return true;
            if ((exStyle & WS_EX_NOACTIVATE_STYLE) != 0 && (exStyle & WS_EX_TOOLWINDOW) != 0)
                return true;

            // Skip desktop shell background windows and our own helper windows
            int clsLen = GetClassNameW(hwnd, clsBuf, clsBuf.Length);
            if (clsLen > 0)
            {
                var cls = new string(clsBuf, 0, clsLen);
                if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                    or ClassName or "RHI_RegionBorderOverlay")
                    return true;
            }
            var titleBuf = new char[64];
            int titleLen = GetWindowTextW(hwnd, titleBuf, titleBuf.Length);
            if (titleLen > 0 && new string(titleBuf, 0, titleLen) == "RHI.DropHelper")
                return true;

            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT rect, Marshal.SizeOf<RECT>()) != 0)
            {
                if (!GetWindowRect(hwnd, out rect)) return true;
            }
            int w = rect.Right - rect.Left;
            int h = rect.Bottom - rect.Top;
            if (w < 32 || h < 32) return true;

            var snap = new WindowSnapshot { Bounds = rect };
            long parentArea = (long)w * h;

            // Collect visible child panels/regions inside this window
            EnumChildWindows(hwnd, (child, _) =>
            {
                if (!IsWindowVisible(child)) return true;
                if (!GetWindowRect(child, out var cr)) return true;
                // Clip child to parent bounds
                var clipped = new RECT
                {
                    Left = Math.Max(cr.Left, rect.Left),
                    Top = Math.Max(cr.Top, rect.Top),
                    Right = Math.Min(cr.Right, rect.Right),
                    Bottom = Math.Min(cr.Bottom, rect.Bottom),
                };
                int cw = clipped.Right - clipped.Left;
                int ch = clipped.Bottom - clipped.Top;
                long area = (long)cw * ch;
                if (cw >= 40 && ch >= 40 && area < (long)(parentArea * 0.96))
                    snap.Children.Add(clipped);
                return true;
            }, IntPtr.Zero);

            result.Add(snap);
            return true;
        }, IntPtr.Zero);

        return result;
    }

    private static bool Contains(RECT r, int x, int y) =>
        x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;

    private static RegionSelection? BuildSelection(int screenX, int screenY, int screenW, int screenH)
    {
        var center = new POINT { X = screenX + screenW / 2, Y = screenY + screenH / 2 };
        var hMon = MonitorFromPoint(center, MONITOR_DEFAULTTONEAREST);
        var monitors = _monitors.Count > 0 ? _monitors : EnumerateMonitorsPrimaryFirst();
        int monIndex = monitors.FindIndex(m => m.Handle == hMon);
        if (monIndex < 0) monIndex = 0;
        if (monitors.Count == 0) return null;

        var mon = monitors[monIndex];
        int monLeft = mon.Bounds.Left;
        int monTop = mon.Bounds.Top;
        int monW = mon.Bounds.Right - mon.Bounds.Left;
        int monH = mon.Bounds.Bottom - mon.Bounds.Top;

        int x0 = Math.Clamp(screenX - monLeft, 0, Math.Max(0, monW - 2));
        int y0 = Math.Clamp(screenY - monTop, 0, Math.Max(0, monH - 2));
        int x1 = Math.Clamp((screenX + screenW) - monLeft, x0 + 2, monW);
        int y1 = Math.Clamp((screenY + screenH) - monTop, y0 + 2, monH);

        // Snap to even dimensions for video encoders
        int cw = Math.Max(2, (x1 - x0) & ~1);
        int ch = Math.Max(2, (y1 - y0) & ~1);
        return new RegionSelection(monIndex, x0, y0, cw, ch, monLeft + x0, monTop + y0, cw, ch, monW, monH);
    }

    /// <summary>Matches RHI.Capture's exact monitor ordering: primary monitor at index 0, then remaining monitors.</summary>
    internal static List<(IntPtr Handle, RECT Bounds, bool IsPrimary)> EnumerateMonitorsPrimaryFirst()
    {
        var list = new List<(IntPtr Handle, RECT Bounds, bool IsPrimary)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
        {
            var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(hMon, ref mi))
            {
                bool primary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
                if (primary) list.Insert(0, (hMon, mi.rcMonitor, true));
                else list.Add((hMon, mi.rcMonitor, false));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static bool EnsureSurface(IntPtr screenDc)
    {
        if (_bitsPtr != IntPtr.Zero) return true;
        _memDc = CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = _vw,
                biHeight = -_vh,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            }
        };
        _hBmp = CreateDIBSection(_memDc, ref bmi, 0, out _bitsPtr, IntPtr.Zero, 0);
        if (_hBmp == IntPtr.Zero || _bitsPtr == IntPtr.Zero)
        {
            FreeSurface();
            return false;
        }
        _oldBmp = SelectObject(_memDc, _hBmp);
        return true;
    }

    private static void FreeSurface()
    {
        if (_memDc != IntPtr.Zero && _oldBmp != IntPtr.Zero) SelectObject(_memDc, _oldBmp);
        if (_hBmp != IntPtr.Zero) DeleteObject(_hBmp);
        if (_memDc != IntPtr.Zero) DeleteDC(_memDc);
        _oldBmp = IntPtr.Zero;
        _hBmp = IntPtr.Zero;
        _memDc = IntPtr.Zero;
        _bitsPtr = IntPtr.Zero;
    }

    private static unsafe void CaptureFrozenBackdrop()
    {
        var screenDc = GetDC(IntPtr.Zero);
        var capDc = CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = _vw,
                biHeight = -_vh,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            }
        };
        var hBmp = CreateDIBSection(capDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        if (hBmp == IntPtr.Zero || bits == IntPtr.Zero)
        {
            DeleteDC(capDc);
            ReleaseDC(IntPtr.Zero, screenDc);
            return;
        }
        var old = SelectObject(capDc, hBmp);
        try
        {
            BitBlt(capDc, 0, 0, _vw, _vh, screenDc, _vx, _vy, SRCCOPY | CAPTUREBLT);
            int total = _vw * _vh;
            var bright = new uint[total];
            var dim = new uint[total];
            uint* src = (uint*)bits;
            for (int i = 0; i < total; i++)
            {
                uint c = src[i];
                uint b = c & 0xFFu;
                uint g = (c >> 8) & 0xFFu;
                uint r = (c >> 16) & 0xFFu;
                bright[i] = 0xFF000000u | (r << 16) | (g << 8) | b;
                dim[i] = 0xFF000000u | (((r * 120u) >> 8) << 16) | (((g * 120u) >> 8) << 8) | ((b * 120u) >> 8);
            }
            _frozenBright = bright;
            _frozenDim = dim;
        }
        finally
        {
            SelectObject(capDc, old);
            DeleteObject(hBmp);
            DeleteDC(capDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static unsafe void RenderOverlay(IntPtr hwnd)
    {
        var screenDc = GetDC(IntPtr.Zero);
        try
        {
            if (!EnsureSurface(screenDc)) return;

            uint* px = (uint*)_bitsPtr;
            int total = _vw * _vh;
            bool hasFrozen = _frozenBright != null && _frozenDim != null && _frozenDim.Length == total;
            if (hasFrozen)
            {
                _frozenDim!.AsSpan().CopyTo(new Span<uint>(px, total));
            }
            else
            {
                // Fill entire overlay with subtle dark dim (premultiplied BGRA: alpha=105)
                uint dimPixel = (105u << 24) | (4u << 16) | (6u << 8) | 10u;
                new Span<uint>(px, total).Fill(dimPixel);
            }

            bool showBox = false;
            int rx0 = 0, ry0 = 0, rx1 = 0, ry1 = 0;
            uint borderPixel = 0xFF60A5FAu; // bright accent blue

            if (_dragging)
            {
                rx0 = Math.Clamp(Math.Min(_startX, _curX), 0, _vw - 1);
                ry0 = Math.Clamp(Math.Min(_startY, _curY), 0, _vh - 1);
                rx1 = Math.Clamp(Math.Max(_startX, _curX), 0, _vw - 1);
                ry1 = Math.Clamp(Math.Max(_startY, _curY), 0, _vh - 1);
                showBox = true;
            }
            else if (_hasHover)
            {
                rx0 = Math.Clamp(_hoverRect.Left, 0, _vw - 1);
                ry0 = Math.Clamp(_hoverRect.Top, 0, _vh - 1);
                rx1 = Math.Clamp(_hoverRect.Right - 1, 0, _vw - 1);
                ry1 = Math.Clamp(_hoverRect.Bottom - 1, 0, _vh - 1);
                showBox = rx1 > rx0 && ry1 > ry0;
            }

            if (showBox)
            {
                int spanW = rx1 - rx0 + 1;
                if (hasFrozen)
                {
                    var brightSpan = _frozenBright!.AsSpan();
                    for (int y = ry0; y <= ry1; y++)
                    {
                        int off = y * _vw + rx0;
                        brightSpan.Slice(off, spanW).CopyTo(new Span<uint>(px + off, spanW));
                    }
                }
                else
                {
                    // Alpha = 1 (0x01000000): visually invisible, but solid for Win32 mouse hit-testing!
                    const uint clearHitPixel = 0x01000000u;
                    for (int y = ry0; y <= ry1; y++)
                        new Span<uint>(px + y * _vw + rx0, spanW).Fill(clearHitPixel);
                }
                DrawRectBorder(px, _vw, _vh, rx0, ry0, rx1, ry1, 2, borderPixel);
            }

            var ptSrc = new POINT { X = 0, Y = 0 };
            var ptDst = new POINT { X = _vx, Y = _vy };
            var sz = new SIZE { cx = _vw, cy = _vh };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AC_SRC_ALPHA,
            };
            UpdateLayeredWindow(hwnd, screenDc, ref ptDst, ref sz, _memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static unsafe void DrawRectBorder(uint* px, int w, int h, int x0, int y0, int x1, int y1, int thickness, uint color)
    {
        for (int t = 0; t < thickness; t++)
        {
            int top = Math.Clamp(y0 + t, 0, h - 1);
            int bot = Math.Clamp(y1 - t, 0, h - 1);
            int left = Math.Clamp(x0 + t, 0, w - 1);
            int right = Math.Clamp(x1 - t, 0, w - 1);
            for (int x = left; x <= right; x++)
            {
                px[top * w + x] = color;
                px[bot * w + x] = color;
            }
            for (int y = top; y <= bot; y++)
            {
                px[y * w + left] = color;
                px[y * w + right] = color;
            }
        }
    }

    // ── Win32 interop ────────────────────────────────────────────────────────────

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lprcMonitor, IntPtr dwData);
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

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

    [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }
    [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int nExitCode);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursorW(IntPtr hInstance, IntPtr lpCursorName);
    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr hCursor);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hWnd, [Out] char[] lpClassName, int nMaxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hWnd, [Out] char[] lpString, int nMaxCount);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr ho);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? lpModuleName);
}
