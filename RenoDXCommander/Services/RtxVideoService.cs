// RtxVideoService.cs -- RTX Video Enhancements (RTX Video Super Resolution + RTX Video HDR): the global
// video settings in NVIDIA App › System › Video. They apply to video in browsers and players, not games.
//
// How the NVIDIA App does it (found by decompiling NvCplDisplayPlugin.dll, Nov 2026): it loads the NVIDIA
// App's own NvCpl\NvCpl.dll and calls NvCplApiGetSetting / NvCplApiSetSetting with the setting ids below,
// then NvCplApiExecute(0x10000, 0, -1) to apply. The driver applies the change at once (no restart) and
// saves it itself under HKLM\...\Class\{4d36e968-...}\NNNN (_User_Global_VAL_SuperResolution, _TrueHDR*,
// _RTXVideoFlags). Writing those registry values directly does nothing: the driver only reads them at load.
// No admin needed. Only the ids and sizes the NVIDIA App uses are touched: an unknown id crashed the test process.
//
// Without the NVIDIA App (Dec 2026): the driver's own System32\nvcpl.dll refuses the ids above (error 7; its id table
// ends at 0x313), but it has the two settings the classic NVIDIA Control Panel shows (Video › Adjust video image
// settings) as global 4-byte ids: 0x308 Super Resolution (same values: 0 off, 1-4 quality, 5 auto) and 0x309 Video
// HDR (0 off, 5 on, as the Control Panel writes it). Same calls (flags 1, target 0, Execute 0x10000). Found by
// diffing every readable id before / after unticking both in the Control Panel; writes checked against the
// registry and the Control Panel. 0x30C / 0x30D read 1 on an RTX card: taken as the SR / HDR "supported" flags
// (which is which not verified). Live status (what the Control Panel shows as Active / Inactive): 0x30A = SR quality
// level in use (0 inactive, 1-4), 0x30B = Video HDR in use (0 / 1); found by diffing with a video playing and stopped.
// Reading 0x27A crashed while a video played: never read other ids. GPU priority and the HDR sliders are App-only.
//
// Status indicators without the NVIDIA App (Dec 2026): the driver's nvcpl.dll has no id for them, but nvlddmkm.sys
// reads _User_Global_VAL_RTXVideoFlags (0x100 VSR label, 0x001 HDR label) + _User_Global_XEN_RTXVideoFlags
// (0x80000001, like the SR / HDR values) from the adapter's Class key when the driver starts. Writing it needs admin;
// an "apply" through nvcpl.dll didn't pick it up, a GPU restart (pnputil /restart-device) did. After a GPU restart
// browsers lose hardware video decoding until they're reopened, so neither status nor label shows until then.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RenoDXCommander.Services;

public sealed record RtxVideoState(
    bool SrSupported,
    int SrMode,          // 0 off, 1-4 manual quality (very low .. high), 5 auto
    int SrGpuPriority,   // auto mode only: 0 low, 1 medium, 2 high
    int SrStatus,        // 0 inactive, 1-4 = the quality level in use right now
    bool HdrSupported,
    bool HdrOn,
    int HdrPeak,         // nits
    int HdrMiddleGrey,   // nits, 10-100
    int HdrContrast,     // -100..100
    int HdrSaturation,   // -100..100
    int HdrPeakMin,      // the display's slider range for peak
    int HdrPeakMax,
    bool SrIndicator,
    bool HdrIndicator,
    bool Basic = false,  // true = the driver's nvcpl.dll: only SrMode, HdrOn, SrStatus and HdrStatus are real
    int HdrStatus = -1,  // 0 inactive, 1 in use right now, -1 unknown (the NVIDIA App's DLL has no HDR status)
    bool RegistryOnly = false); // true = stripped driver (e.g. NVCleanstall): no NvCpl.dll, read/written via driver registry + GPU restart

public static class RtxVideoService
{
    // ── Setting ids and sizes (from the NVIDIA App's plugin) ──────────────────
    private const uint SR_INFO = 0x315;          // 20 bytes: +0 supported, +4 mode
    private const uint SR_STATUS = 0x316;        // 4
    private const uint SR_VALUE = 0x317;         // 4, set
    private const uint SR_GPU_PRIORITY = 0x32F;  // 4
    private const uint HDR_INFO = 0x318;         // 48, get + set (sliders)
    private const uint HDR_ENABLE = 0x31A;       // 4, set
    private const uint VIDEO_FLAGS = 0x330;      // 4: 0x100 SR indicator, 0x001 HDR indicator
    private const int SR_INFO_SIZE = 0x14;
    private const int HDR_INFO_SIZE = 0x30;
    private const uint EXECUTE_APPLY = 0x10000;

    // Driver nvcpl.dll ids (no NVIDIA App), 4 bytes each
    private const uint DRV_SR_MODE = 0x308;
    private const uint DRV_HDR = 0x309;
    private const uint DRV_SR_SUPPORTED = 0x30C;
    private const uint DRV_HDR_SUPPORTED = 0x30D;
    private const uint DRV_SR_STATUS = 0x30A;
    private const uint DRV_HDR_STATUS = 0x30B;
    private const int DRV_HDR_ON_VALUE = 5;

    public const int FlagSrIndicator = 0x100;
    public const int FlagHdrIndicator = 0x001;

    // HDR struct offsets
    private const int HDR_SUPPORTED = 0x00, HDR_ON = 0x04, HDR_PEAK = 0x10, HDR_MID = 0x14,
        HDR_CONTRAST = 0x18, HDR_SATURATION = 0x1C, HDR_PEAK_MAX = 0x20, HDR_PEAK_MIN = 0x24;

    // Buffers are much bigger than the size passed, so a DLL that writes past the size can't corrupt memory.
    private const int BufferSize = 1024;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int InitFn(IntPtr a, IntPtr b);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CloseFn();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SettingFn(uint flags, ref ulong target, uint id, byte[] buffer, ulong size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ExecuteFn(uint command, IntPtr arg, int arg2);

    private static readonly object Gate = new();
    private static bool _loadTried;
    private static bool _appDllFailed; // true when NVIDIA App's NvCpl.dll failed to load/init/read (e.g. leftover after uninstall)
    private static IntPtr _loadedHandle;
    private static InitFn? _init;
    private static CloseFn? _close;
    private static SettingFn? _get;
    private static SettingFn? _set;
    private static ExecuteFn? _execute;
    private static bool _driverDll; // loaded the driver's System32\nvcpl.dll (no NVIDIA App)

    /// <summary>The NVIDIA App's NvCpl.dll, or null when the NVIDIA App isn't installed.</summary>
    public static string? FindNvCplDll()
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"C:\Program Files" })
        {
            if (string.IsNullOrEmpty(root)) continue;
            var path = Path.Combine(root, "NVIDIA Corporation", "NVIDIA App", "NvCpl", "NvCpl.dll");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>The driver's own nvcpl.dll (System32, or DriverStore fallback on DCH installs), or null.</summary>
    private static string? FindDriverNvCplDll()
    {
        var path = Path.Combine(Environment.SystemDirectory, "nvcpl.dll");
        if (File.Exists(path)) return path;
        try
        {
            var repo = Path.Combine(Environment.SystemDirectory, "DriverStore", "FileRepository");
            if (Directory.Exists(repo))
            {
                string? best = null;
                DateTime bestTime = DateTime.MinValue;
                foreach (var dir in Directory.EnumerateDirectories(repo, "nv*"))
                {
                    var candidate = Path.Combine(dir, "nvcpl.dll");
                    if (!File.Exists(candidate)) continue;
                    var wt = File.GetLastWriteTimeUtc(candidate);
                    if (wt > bestTime) { bestTime = wt; best = candidate; }
                }
                if (best != null) return best;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[RtxVideoService.FindDriverNvCplDll] DriverStore scan failed — {ex.Message}");
        }
        return null;
    }

    private static void UnloadCurrent()
    {
        _init = null;
        _close = null;
        _get = null;
        _set = null;
        _execute = null;
        _driverDll = false;
        if (_loadedHandle != IntPtr.Zero)
        {
            try { NativeLibrary.Free(_loadedHandle); }
            catch (Exception ex) { CrashReporter.Log($"[RtxVideoService.UnloadCurrent] Free failed — {ex.Message}"); }
            _loadedHandle = IntPtr.Zero;
        }
    }

    private static bool TryLoadDll(string path, bool isDriverDll)
    {
        IntPtr lib = IntPtr.Zero;
        try
        {
            lib = NativeLibrary.Load(path);
            _init = Marshal.GetDelegateForFunctionPointer<InitFn>(NativeLibrary.GetExport(lib, "NvCplApiInit"));
            _close = Marshal.GetDelegateForFunctionPointer<CloseFn>(NativeLibrary.GetExport(lib, "NvCplApiClose"));
            _get = Marshal.GetDelegateForFunctionPointer<SettingFn>(NativeLibrary.GetExport(lib, "NvCplApiGetSetting"));
            _set = Marshal.GetDelegateForFunctionPointer<SettingFn>(NativeLibrary.GetExport(lib, "NvCplApiSetSetting"));
            _execute = Marshal.GetDelegateForFunctionPointer<ExecuteFn>(NativeLibrary.GetExport(lib, "NvCplApiExecute"));
            _loadedHandle = lib;
            _driverDll = isDriverDll;
            CrashReporter.Log($"[RtxVideoService.EnsureLoaded] Loaded {path} (driverDll={isDriverDll})");
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or ArgumentException)
        {
            if (lib != IntPtr.Zero)
            {
                try { NativeLibrary.Free(lib); }
                catch (Exception freeEx) { CrashReporter.Log($"[RtxVideoService.TryLoadDll] Couldn't free {path} — {freeEx.Message}"); }
            }
            UnloadCurrent();
            CrashReporter.Log($"[RtxVideoService.EnsureLoaded] Failed to load {path} — {ex.Message}");
            return false;
        }
    }

    private static bool EnsureLoaded()
    {
        var appPath = FindNvCplDll();

        // If the NVIDIA App was uninstalled while RHI was running, unload its DLL and fall back to the driver's nvcpl.dll
        if (_get != null && !_driverDll && appPath == null)
        {
            CrashReporter.Log("[RtxVideoService.EnsureLoaded] NVIDIA App removed — falling back to driver's nvcpl.dll");
            UnloadCurrent();
            _loadTried = false;
            _appDllFailed = false;
        }
        // If the NVIDIA App was installed while RHI was running, upgrade from the driver's nvcpl.dll
        else if (_get != null && _driverDll && appPath != null && !_appDllFailed)
        {
            CrashReporter.Log("[RtxVideoService.EnsureLoaded] NVIDIA App detected — switching to NVIDIA App NvCpl.dll");
            UnloadCurrent();
            _loadTried = false;
        }
        // If the NVIDIA App was completely removed after a previous App DLL failure, clear the failure flag
        if (appPath == null) _appDllFailed = false;

        if (_loadTried && _get != null) return true;
        _loadTried = true;

        if (appPath != null && !_appDllFailed)
        {
            if (TryLoadDll(appPath, isDriverDll: false)) return true;
            _appDllFailed = true;
            CrashReporter.Log("[RtxVideoService.EnsureLoaded] NVIDIA App NvCpl.dll unusable — falling back to driver's nvcpl.dll");
        }

        var drvPath = FindDriverNvCplDll();
        if (drvPath == null)
        {
            CrashReporter.Log("[RtxVideoService.EnsureLoaded] Neither the NVIDIA App's NvCpl.dll nor the driver's nvcpl.dll found");
            return false;
        }
        CrashReporter.Log("[RtxVideoService.EnsureLoaded] Using the driver's nvcpl.dll (Super Resolution + HDR on/off only)");
        return TryLoadDll(drvPath, isDriverDll: true);
    }

    /// <summary>Runs <paramref name="body"/> inside NvCplApiInit / NvCplApiClose. Call from a background thread.</summary>
    private static T? Session<T>(string caller, Func<T?> body) where T : class
    {
        lock (Gate)
        {
            if (!EnsureLoaded()) return null;
            int rc = _init!(IntPtr.Zero, IntPtr.Zero);
            if (rc != 0)
            {
                CrashReporter.Log($"[RtxVideoService.{caller}] NvCplApiInit failed ({rc}, driverDll={_driverDll})");
                // If the NVIDIA App's DLL failed to initialize (e.g. leftover after uninstall), fall back to the driver's nvcpl.dll
                if (!_driverDll)
                {
                    _appDllFailed = true;
                    UnloadCurrent();
                    _loadTried = false;
                    if (!EnsureLoaded()) return null;
                    rc = _init!(IntPtr.Zero, IntPtr.Zero);
                    if (rc != 0)
                    {
                        CrashReporter.Log($"[RtxVideoService.{caller}] Fallback driver NvCplApiInit failed ({rc})");
                        return null;
                    }
                }
                else
                {
                    return null;
                }
            }
            try { return body(); }
            finally { _close!(); }
        }
    }

    private static int Get(uint id, byte[] buffer, int size)
    {
        ulong target = 0;
        return _get!(1, ref target, id, buffer, (ulong)size);
    }

    private static int Set(uint id, byte[] buffer, int size)
    {
        ulong target = 0;
        return _set!(1, ref target, id, buffer, (ulong)size);
    }

    private static int GetInt(uint id, out int value)
    {
        var b = new byte[BufferSize];
        int rc = Get(id, b, 4);
        value = BitConverter.ToInt32(b, 0);
        return rc;
    }

    private static int SetInt(uint id, int value)
    {
        var b = new byte[BufferSize];
        BitConverter.GetBytes(value).CopyTo(b, 0);
        return Set(id, b, 4);
    }

    private static int Apply() => _execute!(EXECUTE_APPLY, IntPtr.Zero, -1);

    /// <summary>Reads every setting (only SR mode + HDR on/off without the NVIDIA App). Null when the driver refuses.</summary>
    public static RtxVideoState? Read()
    {
        var state = Session("Read", () => _driverDll ? ReadDriver() : ReadApp());
        // If the NVIDIA App's DLL returned unavailable or unsupported (e.g. leftover DLL after uninstalling
        // the NVIDIA App), fall back to the driver's own nvcpl.dll and re-read.
        if ((state == null || (!state.SrSupported && !state.HdrSupported)) && !_driverDll)
        {
            lock (Gate)
            {
                if (!_driverDll)
                {
                    CrashReporter.Log("[RtxVideoService.Read] NVIDIA App NvCpl.dll returned unavailable/unsupported — falling back to driver's nvcpl.dll");
                    _appDllFailed = true;
                    UnloadCurrent();
                    _loadTried = false;
                }
            }
            var fallback = Session("ReadFallback", ReadDriver);
            if (fallback != null && (fallback.SrSupported || fallback.HdrSupported))
                return fallback;
        }
        if (state == null || (!state.SrSupported && !state.HdrSupported))
        {
            var reg = ReadRegistryFallback();
            if (reg != null) return reg;
        }
        return state;
    }

    private static RtxVideoState? ReadApp()
    {
        var sr = new byte[BufferSize];
        int rcSr = Get(SR_INFO, sr, SR_INFO_SIZE);
        var hdr = new byte[BufferSize];
        int rcHdr = Get(HDR_INFO, hdr, HDR_INFO_SIZE);
        if (rcSr != 0 && rcHdr != 0)
        {
            CrashReporter.Log($"[RtxVideoService.ReadApp] Not available (sr={rcSr}, hdr={rcHdr})");
            return null;
        }
        GetInt(SR_STATUS, out int status);
        GetInt(SR_GPU_PRIORITY, out int priority);
        GetInt(VIDEO_FLAGS, out int flags);
        int I(byte[] b, int o) => BitConverter.ToInt32(b, o);
        return new RtxVideoState(
            SrSupported: rcSr == 0 && I(sr, 0) != 0,
            SrMode: I(sr, 4),
            SrGpuPriority: Math.Clamp(priority, 0, 2),
            SrStatus: status,
            HdrSupported: rcHdr == 0 && I(hdr, HDR_SUPPORTED) != 0,
            HdrOn: I(hdr, HDR_ON) != 0,
            HdrPeak: I(hdr, HDR_PEAK),
            HdrMiddleGrey: I(hdr, HDR_MID),
            HdrContrast: I(hdr, HDR_CONTRAST) - 100,
            HdrSaturation: I(hdr, HDR_SATURATION) - 100,
            HdrPeakMin: I(hdr, HDR_PEAK_MIN),
            HdrPeakMax: I(hdr, HDR_PEAK_MAX),
            SrIndicator: (flags & FlagSrIndicator) != 0,
            HdrIndicator: (flags & FlagHdrIndicator) != 0);
    }

    private static bool HasRtxGpu() =>
        GpuInfoService.GetNvidiaAdapters().Any(a => a.Family != GpuFamily.NotRtx);

    private static RtxVideoState? ReadDriver()
    {
        int rcSr = GetInt(DRV_SR_MODE, out int mode);
        int rcHdr = GetInt(DRV_HDR, out int hdr);
        if (rcSr != 0 && rcHdr != 0)
        {
            CrashReporter.Log($"[RtxVideoService.ReadDriver] Not available (sr={rcSr}, hdr={rcHdr})");
            return null;
        }
        int rcSrSup = GetInt(DRV_SR_SUPPORTED, out int a);
        int rcHdrSup = GetInt(DRV_HDR_SUPPORTED, out int b);
        // 0x30C / 0x30D can drop back to 0 on some drivers as soon as VSR / Video HDR is switched off,
        // which made the UI flip to "Unsupported" until re-enabled in NVIDIA Control Panel.
        // If nvcpl.dll accepted the setting query (rc == 0) on an RTX GPU, the feature is supported.
        bool isRtxGpu = HasRtxGpu();
        bool srSup = rcSr == 0 && ((rcSrSup == 0 && a != 0) || mode != 0 || isRtxGpu);
        bool hdrSup = rcHdr == 0 && ((rcHdrSup == 0 && b != 0) || hdr != 0 || isRtxGpu);
        if (!srSup || !hdrSup)
            CrashReporter.Log($"[RtxVideoService.ReadDriver] Support flags: sr=(rc={rcSr}, mode={mode}, supRc={rcSrSup}, sup={a}), hdr=(rc={rcHdr}, val={hdr}, supRc={rcHdrSup}, sup={b}), rtx={isRtxGpu}");
        int srStatus = GetInt(DRV_SR_STATUS, out int ss) == 0 ? ss : 0;
        int hdrStatus = GetInt(DRV_HDR_STATUS, out int hs) == 0 ? (hs != 0 ? 1 : 0) : -1;
        int flags = ReadDriverIndicatorFlags();
        return new RtxVideoState(srSup, mode, 0, srStatus, hdrSup, hdr != 0, 0, 0, 0, 0, 0, 0,
            (flags & FlagSrIndicator) != 0, (flags & FlagHdrIndicator) != 0, Basic: true, HdrStatus: hdrStatus);
    }

    /// <summary>Settings that only the NVIDIA App's DLL has: refused (logged) with the driver's DLL.</summary>
    private static bool AppOnly(string caller)
    {
        if (!_driverDll) return false;
        CrashReporter.Log($"[RtxVideoService.{caller}] Needs the NVIDIA App — skipped");
        return true;
    }

    private const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const string SuperResValue = "_User_Global_VAL_SuperResolution";
    private const string SuperResXenValue = "_User_Global_XEN_SuperResolution";
    private const string TrueHdrValue = "_User_Global_VAL_TrueHDR";
    private const string TrueHdrXenValue = "_User_Global_XEN_TrueHDR";
    private const string FlagsValue = "_User_Global_VAL_RTXVideoFlags";
    private const string FlagsXenValue = "_User_Global_XEN_RTXVideoFlags";

    private static int ReadDriverRegistryDword(string valueName, int defaultValue = 0)
    {
        foreach (var key in NvidiaAdapterKeys())
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(key);
                if (k?.GetValue(valueName) is int v) return v;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                CrashReporter.Log($"[RtxVideoService.ReadDriverRegistryDword] {valueName}: {ex.Message}");
            }
        }
        return defaultValue;
    }

    /// <summary>
    /// Stripped-driver fallback (e.g. NVCleanstall without NVIDIA containers/Control Panel):
    /// nvlddmkm.sys still reads _User_Global_VAL_SuperResolution, _User_Global_VAL_TrueHDR and
    /// _User_Global_VAL_RTXVideoFlags from the adapter's Class key on driver start.
    /// </summary>
    private static RtxVideoState? ReadRegistryFallback()
    {
        if (!HasRtxGpu() || NvidiaAdapterKeys().Count == 0) return null;
        int srMode = Math.Clamp(ReadDriverRegistryDword(SuperResValue, 0), 0, 5);
        bool hdrOn = ReadDriverRegistryDword(TrueHdrValue, 0) != 0;
        int flags = ReadDriverRegistryDword(FlagsValue, 0);
        CrashReporter.Log($"[RtxVideoService.ReadRegistryFallback] Stripped driver detected (no NvCpl) — sr={srMode}, hdr={hdrOn}, flags=0x{flags:X}");
        return new RtxVideoState(
            SrSupported: true,
            SrMode: srMode,
            SrGpuPriority: 0,
            SrStatus: 0,
            HdrSupported: true,
            HdrOn: hdrOn,
            HdrPeak: 0,
            HdrMiddleGrey: 0,
            HdrContrast: 0,
            HdrSaturation: 0,
            HdrPeakMin: 0,
            HdrPeakMax: 0,
            SrIndicator: (flags & FlagSrIndicator) != 0,
            HdrIndicator: (flags & FlagHdrIndicator) != 0,
            Basic: true,
            HdrStatus: -1,
            RegistryOnly: true);
    }

    /// <summary>
    /// Stripped-driver mode: writes Super Resolution, Video HDR, and status indicator flags directly
    /// to every NVIDIA adapter's Class registry key in one elevated PowerShell call, and optionally
    /// restarts the GPU via pnputil so nvlddmkm.sys picks them up immediately.
    /// </summary>
    public static async Task<bool> SaveDriverRegistrySettingsAsync(int srMode, bool hdrOn, int flags, bool restartGpu)
    {
        srMode = Math.Clamp(srMode, 0, 5);
        int hdrVal = hdrOn ? DRV_HDR_ON_VALUE : 0;
        var keys = NvidiaAdapterKeys();
        if (keys.Count == 0)
        {
            CrashReporter.Log("[RtxVideoService.SaveDriverRegistrySettingsAsync] No NVIDIA adapter key found");
            return false;
        }
        var sb = new StringBuilder("$ErrorActionPreference = 'Stop'\n");
        foreach (var key in keys)
        {
            string path = "HKLM:\\" + key.Replace("'", "''");
            sb.Append($"New-ItemProperty -Path '{path}' -Name '{SuperResValue}' -PropertyType DWord -Value {srMode} -Force | Out-Null\n");
            sb.Append($"New-ItemProperty -Path '{path}' -Name '{SuperResXenValue}' -PropertyType DWord -Value ([int]-2147483647) -Force | Out-Null\n");
            sb.Append($"New-ItemProperty -Path '{path}' -Name '{TrueHdrValue}' -PropertyType DWord -Value {hdrVal} -Force | Out-Null\n");
            sb.Append($"New-ItemProperty -Path '{path}' -Name '{TrueHdrXenValue}' -PropertyType DWord -Value ([int]-2147483647) -Force | Out-Null\n");
            sb.Append($"New-ItemProperty -Path '{path}' -Name '{FlagsValue}' -PropertyType DWord -Value {flags} -Force | Out-Null\n");
            sb.Append($"New-ItemProperty -Path '{path}' -Name '{FlagsXenValue}' -PropertyType DWord -Value ([int]-2147483647) -Force | Out-Null\n");
        }
        string? deviceId = restartGpu
            ? GpuInfoService.GetNvidiaAdapters().FirstOrDefault(a => !string.IsNullOrEmpty(a.PnpDeviceId))?.PnpDeviceId
            : null;
        if (deviceId != null)
            sb.Append($"& pnputil.exe /restart-device '{deviceId.Replace("'", "''")}' | Out-Null\nexit $LASTEXITCODE\n");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand "
                    + Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString())),
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            await p.WaitForExitAsync().ConfigureAwait(false);
            CrashReporter.Log($"[RtxVideoService.SaveDriverRegistrySettingsAsync] sr={srMode}, hdr={hdrOn}, flags=0x{flags:X}, restart={deviceId != null}, exit={p.ExitCode}");
            return ReadDriverRegistryDword(SuperResValue, -1) == srMode
                && (ReadDriverRegistryDword(TrueHdrValue, 0) != 0) == hdrOn
                && ReadDriverRegistryDword(FlagsValue, -1) == flags;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            CrashReporter.Log($"[RtxVideoService.SaveDriverRegistrySettingsAsync] Not elevated / failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>The NVIDIA adapters' driver keys (relative to HKLM), e.g. SYSTEM\...\Class\{4d36e968-...}\0000.</summary>
    private static List<string> NvidiaAdapterKeys()
    {
        var keys = new List<string>();
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
            if (cls == null) return keys;
            foreach (var sub in cls.GetSubKeyNames())
            {
                if (sub.Length != 4 || !sub.All(char.IsDigit)) continue;
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    if (k?.GetValue("ProviderName") is string prov && prov.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                        keys.Add($@"{DisplayClassKey}\{sub}");
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
                {
                    CrashReporter.Log($"[RtxVideoService.NvidiaAdapterKeys] {sub}: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            CrashReporter.Log($"[RtxVideoService.NvidiaAdapterKeys] {ex.Message}");
        }
        return keys;
    }

    /// <summary>The indicator flags saved for the driver (what it uses after its next start). 0 when not set.</summary>
    public static int ReadDriverIndicatorFlags()
    {
        foreach (var key in NvidiaAdapterKeys())
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(key);
                if (k?.GetValue(FlagsValue) is int v) return v;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                CrashReporter.Log($"[RtxVideoService.ReadDriverIndicatorFlags] {ex.Message}");
            }
        }
        return 0;
    }

    /// <summary>
    /// Without the NVIDIA App: saves the indicator flags for the driver (every NVIDIA adapter key) in one elevated
    /// PowerShell (UAC prompt), and optionally restarts the GPU in the same step so it applies now. False when the
    /// user declined UAC or the script failed.
    /// </summary>
    public static async Task<bool> SaveDriverIndicatorsAsync(int flags, bool restartGpu)
    {
        var keys = NvidiaAdapterKeys();
        if (keys.Count == 0)
        {
            CrashReporter.Log("[RtxVideoService.SaveDriverIndicatorsAsync] No NVIDIA adapter key found");
            return false;
        }
        var sb = new StringBuilder("$ErrorActionPreference = 'Stop'\n");
        foreach (var key in keys)
        {
            string path = "HKLM:\\" + key.Replace("'", "''");
            sb.Append($"New-ItemProperty -Path '{path}' -Name '{FlagsValue}' -PropertyType DWord -Value {flags} -Force | Out-Null\n");
            sb.Append($"New-ItemProperty -Path '{path}' -Name '{FlagsXenValue}' -PropertyType DWord -Value ([int]-2147483647) -Force | Out-Null\n");
        }
        string? deviceId = restartGpu
            ? GpuInfoService.GetNvidiaAdapters().FirstOrDefault(a => !string.IsNullOrEmpty(a.PnpDeviceId))?.PnpDeviceId
            : null;
        if (deviceId != null)
            sb.Append($"& pnputil.exe /restart-device '{deviceId.Replace("'", "''")}' | Out-Null\nexit $LASTEXITCODE\n");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand "
                    + Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString())),
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            await p.WaitForExitAsync().ConfigureAwait(false);
            CrashReporter.Log($"[RtxVideoService.SaveDriverIndicatorsAsync] flags=0x{flags:X}, restart={deviceId != null}, exit={p.ExitCode}");
            return ReadDriverIndicatorFlags() == flags; // saved; a pnputil code (e.g. reboot needed) is only logged
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            CrashReporter.Log($"[RtxVideoService.SaveDriverIndicatorsAsync] Not elevated / failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>True when indicators go through the driver's registry (the NVIDIA App's DLL isn't used).</summary>
    public static bool IndicatorsNeedDriverRestart => _driverDll;

    /// <summary>Live status only, for the card's poll: [SR quality level in use (0 inactive), HDR in use (0/1, -1 unknown)].
    /// Null when unavailable.</summary>
    public static int[]? ReadStatus() => Session("ReadStatus", () =>
    {
        if (_driverDll)
        {
            int rcSr = GetInt(DRV_SR_STATUS, out int sr);
            int rcHdr = GetInt(DRV_HDR_STATUS, out int hdr);
            if (rcSr != 0 && rcHdr != 0) return null;
            return new[] { rcSr == 0 ? sr : 0, rcHdr == 0 ? (hdr != 0 ? 1 : 0) : -1 };
        }
        return GetInt(SR_STATUS, out int status) == 0 ? new[] { status, -1 } : null;
    });

    private static bool Write(string caller, string what, Func<int> body)
    {
        var ok = Session(caller, () =>
        {
            int rc = body();
            int rcApply = rc == 0 ? Apply() : -1;
            CrashReporter.Log($"[RtxVideoService.{caller}] {what}: set={rc}, apply={rcApply}");
            return (object)(rc == 0 && rcApply == 0);
        });
        return ok is true;
    }

    /// <summary>Super Resolution: 0 off, 1-4 manual quality, 5 auto.</summary>
    public static bool SetSuperResolution(int mode) =>
        Write("SetSuperResolution", $"mode={mode}", () => SetInt(_driverDll ? DRV_SR_MODE : SR_VALUE, Math.Clamp(mode, 0, 5)));

    /// <summary>Super Resolution GPU priority (auto mode): 0 low, 1 medium, 2 high.</summary>
    public static bool SetGpuPriority(int priority) => !AppOnly("SetGpuPriority") &&
        Write("SetGpuPriority", $"priority={priority}", () => SetInt(SR_GPU_PRIORITY, Math.Clamp(priority, 0, 2)));

    public static bool SetHdrEnabled(bool on) =>
        Write("SetHdrEnabled", $"on={on}", () => _driverDll
            ? SetInt(DRV_HDR, on ? DRV_HDR_ON_VALUE : 0)
            : SetInt(HDR_ENABLE, on ? 1 : 0));

    /// <summary>Video HDR sliders. Reads the current block first and changes only the four values.</summary>
    public static bool SetHdrValues(int peak, int middleGrey, int contrast, int saturation) => !AppOnly("SetHdrValues") &&
        Write("SetHdrValues", $"peak={peak}, mid={middleGrey}, contrast={contrast}, saturation={saturation}", () =>
        {
            var b = new byte[BufferSize];
            int rc = Get(HDR_INFO, b, HDR_INFO_SIZE);
            if (rc != 0) return rc;
            int min = BitConverter.ToInt32(b, HDR_PEAK_MIN), max = BitConverter.ToInt32(b, HDR_PEAK_MAX);
            if (max > 0 && min > 0 && min <= max) peak = Math.Clamp(peak, min, max);
            BitConverter.GetBytes(peak).CopyTo(b, HDR_PEAK);
            BitConverter.GetBytes(Math.Clamp(middleGrey, 10, 100)).CopyTo(b, HDR_MID);
            BitConverter.GetBytes(Math.Clamp(contrast, -100, 100) + 100).CopyTo(b, HDR_CONTRAST);
            BitConverter.GetBytes(Math.Clamp(saturation, -100, 100) + 100).CopyTo(b, HDR_SATURATION);
            return Set(HDR_INFO, b, HDR_INFO_SIZE);
        });

    /// <summary>Turns one status indicator bit (<see cref="FlagSrIndicator"/> / <see cref="FlagHdrIndicator"/>) on or off.</summary>
    public static bool SetIndicator(int flag, bool on) => !AppOnly("SetIndicator") &&
        Write("SetIndicator", $"flag=0x{flag:X}, on={on}", () =>
        {
            int rc = GetInt(VIDEO_FLAGS, out int flags);
            if (rc != 0) return rc;
            flags = on ? flags | flag : flags & ~flag;
            return SetInt(VIDEO_FLAGS, flags);
        });
}
