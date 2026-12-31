// OverlayHotkeyService.cs -- the RHI overlay's system-wide hotkey. RegisterHotKey on RHI's main window (which
// keeps receiving messages while hidden in the tray) and a window subclass that catches WM_HOTKEY.
// WM_HOTKEY lets RHI take the foreground, so the overlay can come to the front over a game.
using RenoDXCommander.Services;

namespace RenoDXCommander.Overlay;

internal sealed class OverlayHotkeyService : IDisposable
{
    private const int HotkeyId = 0x5248;            // "RH" — RHI Overlay
    private const int QuickSwitchHotkeyId = 0x5249; // "RI" — Quick Switch
    private const int CaptureRecordHotkeyId = 0x524A;       // "RJ" — Capture Start/Stop
    private const int CaptureReplaySaveHotkeyId = 0x524B;   // "RK" — Capture Save Replay
    private const int CaptureOverlayHotkeyId = 0x524C;      // "RL" — Capture Recording Flyout
    private const int CaptureRegionRecordHotkeyId = 0x524D; // "RM" — Capture Region Record
    private const int CaptureSnipImageHotkeyId = 0x524E;    // "RN" — Capture Snip Image
    private const int UltraPlusOverlayHotkeyId = 0x524F;    // "RO" — Ultra+ Settings Flyout
    private const int CaptureToggleReplayHotkeyId = 0x5250; // "RP" — Capture Toggle Instant Replay
    private const int CaptureScreenshotHotkeyId = 0x5251;   // "RQ" — Capture Instant Screenshot
    private static readonly UIntPtr SubclassId = new(2); // 1 = ForegroundActivationTarget

    private readonly IntPtr _hwnd;
    private readonly Func<Action, bool> _enqueue;
    private readonly Action _pressed;
    private readonly Action? _quickSwitchPressed;
    private Action? _captureRecordPressed;
    private Action? _captureReplaySavePressed;
    private Action? _captureOverlayPressed;
    private Action? _captureRegionRecordPressed;
    private Action? _captureSnipImagePressed;
    private Action? _ultraPlusOverlayPressed;
    private Action? _captureToggleReplayPressed;
    private Action? _captureScreenshotPressed;
    private readonly NativeInterop.SubclassProc _procedure; // keep the native callback alive
    private bool _subclassed;
    private bool _disposed;

    /// <summary>True while the overlay hotkey is registered.</summary>
    internal bool IsRegistered { get; private set; }

    /// <summary>True while the Quick Switch hotkey is registered.</summary>
    internal bool IsQuickSwitchRegistered { get; private set; }

    /// <summary>True while the Capture Start/Stop hotkey is registered.</summary>
    internal bool IsCaptureRecordRegistered { get; private set; }

    /// <summary>True while the Capture Save Replay hotkey is registered.</summary>
    internal bool IsCaptureReplaySaveRegistered { get; private set; }

    /// <summary>True while the Capture Recording Flyout hotkey is registered.</summary>
    internal bool IsCaptureOverlayRegistered { get; private set; }

    /// <summary>True while the Capture Region Record hotkey is registered.</summary>
    internal bool IsCaptureRegionRecordRegistered { get; private set; }

    /// <summary>True while the Capture Snip Image hotkey is registered.</summary>
    internal bool IsCaptureSnipImageRegistered { get; private set; }

    /// <summary>True while the direct Ultra+ settings flyout hotkey is registered.</summary>
    internal bool IsUltraPlusOverlayRegistered { get; private set; }

    /// <summary>True while the Capture Toggle Instant Replay hotkey is registered.</summary>
    internal bool IsCaptureToggleReplayRegistered { get; private set; }

    /// <summary>True while the Capture Instant Screenshot hotkey is registered.</summary>
    internal bool IsCaptureScreenshotRegistered { get; private set; }

    internal OverlayHotkeyService(IntPtr hwnd, Func<Action, bool> enqueue, Action pressed, Action? quickSwitchPressed = null)
    {
        _hwnd = hwnd;
        _enqueue = enqueue;
        _pressed = pressed;
        _quickSwitchPressed = quickSwitchPressed;
        _procedure = WindowProcedure;
        _subclassed = NativeInterop.SetWindowSubclass(hwnd, _procedure, SubclassId, UIntPtr.Zero);
        if (!_subclassed) CrashReporter.Log("[OverlayHotkeyService] Could not hook the main window — hotkey unavailable");
    }

    /// <summary>
    /// Registers <paramref name="hotkey"/> ("vk,ctrl,shift,alt"), replacing any earlier one. Returns false when
    /// Windows refuses it (usually another program has the same key). Must run on the UI thread.
    /// </summary>
    internal bool Register(string hotkey)
    {
        Unregister();
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsRegistered = OverlayNative.RegisterHotKey(_hwnd, HotkeyId, mods, (uint)vk);
        if (IsRegistered)
            CrashReporter.Log($"[OverlayHotkeyService.Register] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered");
        else
            CrashReporter.Log($"[OverlayHotkeyService.Register] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}) — likely used by another program");
        return IsRegistered;
    }

    internal void Unregister()
    {
        if (!IsRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, HotkeyId);
        IsRegistered = false;
    }

    /// <summary>Registers the global Quick Switch hotkey, replacing any earlier one. Must run on the UI thread.</summary>
    internal bool RegisterQuickSwitch(string hotkey)
    {
        UnregisterQuickSwitch();
        if (_disposed || !_subclassed || _quickSwitchPressed == null) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsQuickSwitchRegistered = OverlayNative.RegisterHotKey(_hwnd, QuickSwitchHotkeyId, mods, (uint)vk);
        if (IsQuickSwitchRegistered)
            CrashReporter.Log($"[OverlayHotkeyService.RegisterQuickSwitch] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered");
        else
            CrashReporter.Log($"[OverlayHotkeyService.RegisterQuickSwitch] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}) — likely used by another program");
        return IsQuickSwitchRegistered;
    }

    internal void UnregisterQuickSwitch()
    {
        if (!IsQuickSwitchRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, QuickSwitchHotkeyId);
        IsQuickSwitchRegistered = false;
    }

    internal bool RegisterCaptureRecord(string hotkey, Action onPressed)
    {
        UnregisterCaptureRecord();
        _captureRecordPressed = onPressed;
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsCaptureRecordRegistered = OverlayNative.RegisterHotKey(_hwnd, CaptureRecordHotkeyId, mods, (uint)vk);
        CrashReporter.Log(IsCaptureRecordRegistered
            ? $"[OverlayHotkeyService.RegisterCaptureRecord] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered"
            : $"[OverlayHotkeyService.RegisterCaptureRecord] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        return IsCaptureRecordRegistered;
    }

    internal void UnregisterCaptureRecord()
    {
        if (!IsCaptureRecordRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, CaptureRecordHotkeyId);
        IsCaptureRecordRegistered = false;
    }

    internal bool RegisterCaptureReplaySave(string hotkey, Action onPressed)
    {
        UnregisterCaptureReplaySave();
        _captureReplaySavePressed = onPressed;
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsCaptureReplaySaveRegistered = OverlayNative.RegisterHotKey(_hwnd, CaptureReplaySaveHotkeyId, mods, (uint)vk);
        CrashReporter.Log(IsCaptureReplaySaveRegistered
            ? $"[OverlayHotkeyService.RegisterCaptureReplaySave] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered"
            : $"[OverlayHotkeyService.RegisterCaptureReplaySave] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        return IsCaptureReplaySaveRegistered;
    }

    internal void UnregisterCaptureReplaySave()
    {
        if (!IsCaptureReplaySaveRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, CaptureReplaySaveHotkeyId);
        IsCaptureReplaySaveRegistered = false;
    }

    internal bool RegisterCaptureOverlay(string hotkey, Action onPressed)
    {
        UnregisterCaptureOverlay();
        _captureOverlayPressed = onPressed;
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsCaptureOverlayRegistered = OverlayNative.RegisterHotKey(_hwnd, CaptureOverlayHotkeyId, mods, (uint)vk);
        CrashReporter.Log(IsCaptureOverlayRegistered
            ? $"[OverlayHotkeyService.RegisterCaptureOverlay] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered"
            : $"[OverlayHotkeyService.RegisterCaptureOverlay] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        return IsCaptureOverlayRegistered;
    }

    internal void UnregisterCaptureOverlay()
    {
        if (!IsCaptureOverlayRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, CaptureOverlayHotkeyId);
        IsCaptureOverlayRegistered = false;
    }

    internal bool RegisterCaptureRegionRecord(string hotkey, Action onPressed)
    {
        UnregisterCaptureRegionRecord();
        _captureRegionRecordPressed = onPressed;
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsCaptureRegionRecordRegistered = OverlayNative.RegisterHotKey(_hwnd, CaptureRegionRecordHotkeyId, mods, (uint)vk);
        CrashReporter.Log(IsCaptureRegionRecordRegistered
            ? $"[OverlayHotkeyService.RegisterCaptureRegionRecord] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered"
            : $"[OverlayHotkeyService.RegisterCaptureRegionRecord] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        return IsCaptureRegionRecordRegistered;
    }

    internal void UnregisterCaptureRegionRecord()
    {
        if (!IsCaptureRegionRecordRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, CaptureRegionRecordHotkeyId);
        IsCaptureRegionRecordRegistered = false;
    }

    internal bool RegisterCaptureSnipImage(string hotkey, Action onPressed)
    {
        UnregisterCaptureSnipImage();
        _captureSnipImagePressed = onPressed;
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsCaptureSnipImageRegistered = OverlayNative.RegisterHotKey(_hwnd, CaptureSnipImageHotkeyId, mods, (uint)vk);
        CrashReporter.Log(IsCaptureSnipImageRegistered
            ? $"[OverlayHotkeyService.RegisterCaptureSnipImage] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered"
            : $"[OverlayHotkeyService.RegisterCaptureSnipImage] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        return IsCaptureSnipImageRegistered;
    }

    internal void UnregisterCaptureSnipImage()
    {
        if (!IsCaptureSnipImageRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, CaptureSnipImageHotkeyId);
        IsCaptureSnipImageRegistered = false;
    }

    internal bool RegisterUltraPlusOverlay(string hotkey, Action onPressed)
    {
        UnregisterUltraPlusOverlay();
        _ultraPlusOverlayPressed = onPressed;
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsUltraPlusOverlayRegistered = OverlayNative.RegisterHotKey(_hwnd, UltraPlusOverlayHotkeyId, mods, (uint)vk);
        CrashReporter.Log(IsUltraPlusOverlayRegistered
            ? $"[OverlayHotkeyService.RegisterUltraPlusOverlay] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered"
            : $"[OverlayHotkeyService.RegisterUltraPlusOverlay] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        return IsUltraPlusOverlayRegistered;
    }

    internal void UnregisterUltraPlusOverlay()
    {
        if (!IsUltraPlusOverlayRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, UltraPlusOverlayHotkeyId);
        IsUltraPlusOverlayRegistered = false;
    }

    internal bool RegisterCaptureToggleReplay(string hotkey, Action onPressed)
    {
        UnregisterCaptureToggleReplay();
        _captureToggleReplayPressed = onPressed;
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsCaptureToggleReplayRegistered = OverlayNative.RegisterHotKey(_hwnd, CaptureToggleReplayHotkeyId, mods, (uint)vk);
        CrashReporter.Log(IsCaptureToggleReplayRegistered
            ? $"[OverlayHotkeyService.RegisterCaptureToggleReplay] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered"
            : $"[OverlayHotkeyService.RegisterCaptureToggleReplay] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        return IsCaptureToggleReplayRegistered;
    }

    internal void UnregisterCaptureToggleReplay()
    {
        if (!IsCaptureToggleReplayRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, CaptureToggleReplayHotkeyId);
        IsCaptureToggleReplayRegistered = false;
    }

    internal bool RegisterCaptureScreenshot(string hotkey, Action onPressed)
    {
        UnregisterCaptureScreenshot();
        _captureScreenshotPressed = onPressed;
        if (_disposed || !_subclassed) return false;
        var (vk, shift, ctrl, alt) = HotkeyManager.ParseHotkeyString(hotkey);
        if (vk <= 0) return false;
        uint mods = OverlayNative.MOD_NOREPEAT
                  | (alt ? OverlayNative.MOD_ALT : 0)
                  | (ctrl ? OverlayNative.MOD_CONTROL : 0)
                  | (shift ? OverlayNative.MOD_SHIFT : 0);
        IsCaptureScreenshotRegistered = OverlayNative.RegisterHotKey(_hwnd, CaptureScreenshotHotkeyId, mods, (uint)vk);
        CrashReporter.Log(IsCaptureScreenshotRegistered
            ? $"[OverlayHotkeyService.RegisterCaptureScreenshot] {HotkeyManager.FormatHotkeyDisplay(hotkey)} registered"
            : $"[OverlayHotkeyService.RegisterCaptureScreenshot] {HotkeyManager.FormatHotkeyDisplay(hotkey)} refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        return IsCaptureScreenshotRegistered;
    }

    internal void UnregisterCaptureScreenshot()
    {
        if (!IsCaptureScreenshotRegistered) return;
        OverlayNative.UnregisterHotKey(_hwnd, CaptureScreenshotHotkeyId);
        IsCaptureScreenshotRegistered = false;
    }

    private IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        UIntPtr subclassId, UIntPtr referenceData)
    {
        if (message == 0x0082) // WM_NCDESTROY
            Dispose();
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == HotkeyId)
        {
            // Leave the native callback before touching WinUI
            try { _enqueue(() => { if (!_disposed) _pressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == QuickSwitchHotkeyId && _quickSwitchPressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _quickSwitchPressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the quick switch hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == CaptureRecordHotkeyId && _captureRecordPressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _captureRecordPressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the capture record hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == CaptureReplaySaveHotkeyId && _captureReplaySavePressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _captureReplaySavePressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the capture replay hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == CaptureOverlayHotkeyId && _captureOverlayPressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _captureOverlayPressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the capture overlay hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == CaptureRegionRecordHotkeyId && _captureRegionRecordPressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _captureRegionRecordPressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the capture region record hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == CaptureSnipImageHotkeyId && _captureSnipImagePressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _captureSnipImagePressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the capture snip image hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == UltraPlusOverlayHotkeyId && _ultraPlusOverlayPressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _ultraPlusOverlayPressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the Ultra+ overlay hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == CaptureToggleReplayHotkeyId && _captureToggleReplayPressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _captureToggleReplayPressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the capture toggle replay hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        else if (message == OverlayNative.WM_HOTKEY && wParam.ToInt64() == CaptureScreenshotHotkeyId && _captureScreenshotPressed != null)
        {
            try { _enqueue(() => { if (!_disposed) _captureScreenshotPressed(); }); }
            catch (Exception ex) { CrashReporter.Log($"[OverlayHotkeyService] Could not queue the capture screenshot hotkey — {ex.Message}"); }
            return IntPtr.Zero;
        }
        return NativeInterop.DefSubclassProc(window, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Unregister();
        UnregisterQuickSwitch();
        UnregisterCaptureRecord();
        UnregisterCaptureReplaySave();
        UnregisterCaptureOverlay();
        UnregisterCaptureRegionRecord();
        UnregisterCaptureSnipImage();
        UnregisterUltraPlusOverlay();
        UnregisterCaptureToggleReplay();
        UnregisterCaptureScreenshot();
        _disposed = true;
        if (_subclassed) NativeInterop.RemoveWindowSubclass(_hwnd, _procedure, SubclassId);
        _subclassed = false;
    }
}
