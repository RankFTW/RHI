using System.Diagnostics;
using System.Runtime.InteropServices;
using NvAPIWrapper;
using NvAPIWrapper.DRS;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class DlssPresetService
{
    // ── Nvidia Profile Overrides ─────────────────────────────────────────────

    // VSync settings
    private const uint VSYNC_MODE_ID = 0x00A879CF;
    private const uint VSYNC_TEAR_CONTROL_ID = 0x005A375C;

    // Power / CPU settings
    private const uint POWER_MANAGEMENT_MODE_ID = 0x1057EB71;
    private const uint CPU_EXPR_MODES_ID = 0x105E2A1D;

    // Latency settings
    private const uint LATENCY_ULL_ENABLE_ID = 0x10835000;
    private const uint LATENCY_ULL_MODE_ID = 0x0005F543;
    private const uint LATENCY_MAX_PRE_RENDERED_FRAMES_ID = 0x007BA09E;

    // Smooth Motion settings
    private const uint SMOOTH_MOTION_ENABLE_ID = 0xB0D384C0;
    private const uint SMOOTH_MOTION_APIS_ID = 0xB0CC0875;
    private const uint SMOOTH_MOTION_FLIP_PACING_FS_ID = 0xB03A4546;
    private const uint SMOOTH_MOTION_FLIP_PACING_WIN_ID = 0xB03A4547;

    // Shader Cache settings (global profile)
    private const uint SHADER_CACHE_SIZE_ID = 0x00AC8497;
    private const uint SHADER_PRECOMPILE_ID = 0x00EAD189;

    // G-Sync settings (global profile)
    private const uint GSYNC_APP_MODE_ID = 0x1194F158;
    private const uint GSYNC_GLOBAL_MODE_ID = 0x1094F1F7;
    private const uint PREFERRED_REFRESH_RATE_ID = 0x0064B541;

    // G-Sync per-game disable settings
    private const uint GSYNC_GLOBAL_FEATURE_ID = 0x1094F157;      // On=0x01, Off=0x00
    private const uint GSYNC_REQUESTED_STATE_ID = 0x10A879AC;     // Allow=0x00, Force Off=0x01
    private const uint GSYNC_STATE_ID = 0x10A879CF;               // Allow=0x00, Force Off=0x01
    private const uint GSYNC_INDICATOR_ID = 0x10029538;           // Off=0x00, On=0x01 (global)

    // FPS Limiter V3 (global)
    private const uint FPS_LIMITER_V3_ID = 0x10835002;        // Off=0x00, value=FPS cap as uint
    private const uint BACKGROUND_FPS_LIMITER_ID = 0x10835005; // Background Application Max Frame Rate (Off=0x00, value=FPS cap as uint)

    // ── VSync option arrays ───────────────────────────────────────────────────

    public static readonly (string Name, uint Value)[] VSyncModeOptions =
    [
        (N("App Controlled"), 0x60925292),
        (N("Force Off"), 0x08416747),
        (N("Force On"), 0x47814940),
        (N("Fast Sync"), 0x18888888),
    ];

    public static readonly (string Name, uint Value)[] VSyncTearControlOptions =
    [
        (N("Standard"), 0x96861077),
        (N("Adaptive"), 0x99941284),
    ];

    // ── Power / CPU option arrays ─────────────────────────────────────────────

    public static readonly (string Name, uint Value)[] PowerManagementOptions =
    [
        (N("Optimal Performance"), 0x00000005),
        (N("Adaptive"), 0x00000000),
        (N("Maximum Performance"), 0x00000001),
    ];

    public static readonly (string Name, uint Value)[] VulkanPresentMethodOptions =
    [
        (N("Auto"), 0x00000002),
        (N("Prefer native"), 0x00000000),
        (N("Prefer layered on DXGI Swapchain"), 0x00000001),
    ];

    /// <summary>Global/per-game Present Method (OpenGL/DX) DXVK flags (0x20324987).</summary>
    public static readonly (string Name, uint Value)[] DxvkAsNativeOptions =
    [
        (N("Off"), 0x00000000),
        (N("Standard"), 0x000802A5),
        (N("Alternative"), 0x00080004),
    ];

    // ── Latency option arrays ─────────────────────────────────────────────────

    /// <summary>Combined Low Latency Mode options matching NVIDIA App behavior.</summary>
    public static readonly (string Name, uint Value)[] LowLatencyModeOptions =
    [
        (N("Off"), 0x00000000),
        ("On", 0x00000001),
        (N("Ultra"), 0x00000002),
    ];

    // ── Smooth Motion option arrays ───────────────────────────────────────────

    public static readonly (string Name, uint Value)[] SmoothMotionEnableOptions =
    [
        (N("Off"), 0x00000000),
        (N("On [40 Series+]"), 0x00000001),
    ];

    public static readonly (string Name, uint Value)[] SmoothMotionApisOptions =
    [
        (N("None"), 0x00000000),
        ("DX12", 0x00000001),
        ("DX11", 0x00000002),
        ("DX11/12", 0x00000003),
        ("VK", 0x00000004),
        ("DX12, VK", 0x00000005),
        ("DX11, VK", 0x00000006),
        (N("All [DX11/12, VK]"), 0x00000007),
    ];

    public static readonly (string Name, uint Value)[] SmoothMotionFlipPacingFsOptions =
    [
        (N("Off [Latency]"), 0x00000000),
        (N("On [Pacing]"), 0xFFFFFFFF),
    ];

    // ── Shader Cache option arrays ────────────────────────────────────────────

    public static readonly (string Name, uint Value)[] ShaderCacheSizeOptions =
    [
        (N("Disabled"), 0x00000000),
        ("512MB", 0x00000200),
        ("1GB", 0x00000400),
        ("4GB", 0x00001000),
        ("5GB", 0x00001400),
        ("10GB", 0x00002800),
        ("12GB", 0x00003000),
        (N("16GB (Default)"), 0x00004000),
        ("24GB", 0x00006000),
        ("32GB", 0x00008000),
        ("48GB", 0x0000C000),
        ("64GB", 0x00010000),
        ("100GB", 0x00019000),
        (N("Unlimited"), 0xFFFFFFFF),
    ];

    public static readonly (string Name, uint Value)[] ShaderPrecompileOptions =
    [
        (N("Off"), 0x00000000),
        (N("Low (Default)"), 0x00000001),
        (N("Medium"), 0x00000002),
        (N("High"), 0x00000003),
    ];

    // ── G-Sync / Refresh Rate option arrays ───────────────────────────────────

    public static readonly (string Name, uint Value)[] GSyncModeOptions =
    [
        (N("Off"), 0x00000000),
        (N("Fullscreen only"), 0x00000001),
        (N("Fullscreen/Windowed"), 0x00000002),
    ];

    public static readonly (string Name, uint Value)[] PreferredRefreshRateOptions =
    [
        (N("App Setting"), 0x00000000),
        (N("Highest available"), 0x00000001),
    ];

    public static readonly (string Name, uint Value)[] GSyncEnableOptions =
    [
        (N("Enabled"), 0x00000001),
        (N("Disabled"), 0x00000000),
    ];

    public static readonly (string Name, uint Value)[] FpsLimiterPresets =
    [
        (N("Off"), 0),
        (N("59 FPS (60Hz VRR Cap)"), 59),
        (N("73 FPS (75Hz VRR Cap)"), 73),
        (N("97 FPS (100Hz VRR Cap)"), 97),
        (N("116 FPS (120Hz VRR Cap)"), 116),
        (N("138 FPS (144Hz VRR Cap)"), 138),
        (N("157 FPS (165Hz VRR Cap)"), 157),
        (N("171 FPS (180Hz VRR Cap)"), 171),
        (N("189 FPS (200Hz VRR Cap)"), 189),
        (N("224 FPS (240Hz VRR Cap)"), 224),
        (N("258 FPS (280Hz VRR Cap)"), 258),
        (N("275 FPS (300Hz VRR Cap)"), 275),
        (N("324 FPS (360Hz VRR Cap)"), 324),
        (N("416 FPS (480Hz VRR Cap)"), 416),
        (N("Custom..."), uint.MaxValue),
    ];

    public static readonly (string Name, uint Value)[] BackgroundFpsLimiterPresets =
    [
        (N("Off"), 0),
        (N("5 FPS"), 5),
        (N("10 FPS"), 10),
        (N("15 FPS"), 15),
        (N("20 FPS"), 20),
        (N("30 FPS"), 30),
        (N("40 FPS"), 40),
        (N("60 FPS"), 60),
        (N("Custom..."), uint.MaxValue),
    ];

    // ── DMFG option arrays (global defaults) ──────────────────────────────────

    public static readonly (string Name, uint Value)[] DmfgFrameCountOptions =
    [
        (N("Off"), 0x00000000),
        (N("3x [50 Series+]"), 0x00000002),
        (N("4x [50 Series+]"), 0x00000003),
        (N("5x [50 Series+]"), 0x00000004),
        (N("6x [50 Series+]"), 0x00000005),
    ];

    public static readonly (string Name, uint Value)[] DmfgTargetFpsOptions =
    [
        (N("Off"), 0x00000000),
        (N("Max Refresh Rate"), 0x01000000),
        (N("59 FPS (60Hz VRR Cap)"), 59),
        (N("73 FPS (75Hz VRR Cap)"), 73),
        (N("97 FPS (100Hz VRR Cap)"), 97),
        (N("116 FPS (120Hz VRR Cap)"), 116),
        (N("138 FPS (144Hz VRR Cap)"), 138),
        (N("157 FPS (165Hz VRR Cap)"), 157),
        (N("171 FPS (180Hz VRR Cap)"), 171),
        (N("189 FPS (200Hz VRR Cap)"), 189),
        (N("224 FPS (240Hz VRR Cap)"), 224),
        (N("258 FPS (280Hz VRR Cap)"), 258),
        (N("275 FPS (300Hz VRR Cap)"), 275),
        (N("324 FPS (360Hz VRR Cap)"), 324),
        (N("416 FPS (480Hz VRR Cap)"), 416),
        (N("Custom..."), uint.MaxValue),
    ];

    /// <summary>VRR caps for a game's Dynamic MFG target: the game page's dialog and Tune presets.</summary>
    public static readonly (uint Fps, string Label)[] MfgTargetFpsCaps =
    [
        (59,  N("59 FPS (60Hz VRR Cap)")),
        (73,  N("73 FPS (75Hz VRR Cap)")),
        (97,  N("97 FPS (100Hz VRR Cap)")),
        (116, N("116 FPS (120Hz VRR Cap)")),
        (138, N("138 FPS (144Hz VRR Cap)")),
        (157, N("157 FPS (165Hz VRR Cap)")),
        (171, N("171 FPS (180Hz VRR Cap)")),
        (189, N("189 FPS (200Hz VRR Cap)")),
        (224, N("224 FPS (240Hz VRR Cap)")),
        (258, N("258 FPS (280Hz VRR Cap)")),
        (275, N("275 FPS (300Hz VRR Cap)")),
        (324, N("324 FPS (360Hz VRR Cap)")),
        (416, N("416 FPS (480Hz VRR Cap)")),
        (431, N("431 FPS (500Hz VRR Cap)")),
    ];

    /// <summary>The range "Custom..." accepts for an FPS limit or MFG target.</summary>
    public const uint MinCustomFps = 20, MaxCustomFps = 1000;

    // ── Own values (Tune undo) ────────────────────────────────────────────────

    /// <summary>
    /// The profile settings behind per-game driver settings. The first id tells whether the game has a value of its
    /// own; clearing removes all of them so the game follows the global profile again.
    /// </summary>
    public static class OwnSettingIds
    {
        public static readonly uint[] VSync = [VSYNC_MODE_ID];
        public static readonly uint[] TearControl = [VSYNC_TEAR_CONTROL_ID];
        public static readonly uint[] LowLatency = [LATENCY_ULL_MODE_ID, LATENCY_ULL_ENABLE_ID, LATENCY_MAX_PRE_RENDERED_FRAMES_ID];
        public static readonly uint[] SmoothMotion = [SMOOTH_MOTION_ENABLE_ID, SMOOTH_MOTION_APIS_ID];
        public static readonly uint[] SmoothMotionApis = [SMOOTH_MOTION_APIS_ID];
        public static readonly uint[] FlipPacing = [SMOOTH_MOTION_FLIP_PACING_FS_ID, SMOOTH_MOTION_FLIP_PACING_WIN_ID];
        public static readonly uint[] PowerMode = [POWER_MANAGEMENT_MODE_ID];
        public static readonly uint[] VulkanPresentMethod = [VULKAN_PRESENT_METHOD_ID];
    }

    /// <summary>True when the game's own profile has a value for the setting (false = it inherits the global one).</summary>
    public bool HasOwnSetting(string gameName, string installPath, uint settingId)
        => GetOwnPreset(gameName, installPath, settingId) != null;

    /// <summary>Removes the game's own values for these settings so it follows the global profile again.</summary>
    public bool ClearOwnSettings(string gameName, string installPath, IReadOnlyList<uint> settingIds)
    {
        bool ok = true;
        foreach (var id in settingIds)
            if (GetOwnPreset(gameName, installPath, id) != null && !DeletePreset(gameName, installPath, id)) ok = false;
        return ok;
    }

    // ── VSync get/set ─────────────────────────────────────────────────────────

    public uint GetVSyncMode(string gameName, string installPath)
        => GetPreset(gameName, installPath, VSYNC_MODE_ID);

    /// <summary>
    /// Sets the game's own VSync mode. App Controlled is written too, so it wins over a global Force On / Off;
    /// ClearOwnSettings(OwnSettingIds.VSync) makes the game follow the global setting again.
    /// </summary>
    public bool SetVSyncMode(string gameName, string installPath, uint value)
        => SetPreset(gameName, installPath, VSYNC_MODE_ID, value);

    public uint GetVSyncTearControl(string gameName, string installPath)
        => GetPreset(gameName, installPath, VSYNC_TEAR_CONTROL_ID);

    public bool SetVSyncTearControl(string gameName, string installPath, uint value)
    {
        if (value == VSyncTearControlOptions[0].Value) return DeletePreset(gameName, installPath, VSYNC_TEAR_CONTROL_ID);
        return SetPreset(gameName, installPath, VSYNC_TEAR_CONTROL_ID, value);
    }

    // ── Session lock helper (non-reentrant, depth <= 1) ───────────────────────

    private T WithSessionLock<T>(string caller, T fallback, Func<T> action)
    {
        if (!_isSupported || _session == null) return fallback;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.{caller}] Lock timeout — NVAPI may be hung.");
            return fallback;
        }
        try
        {
            if (_session == null) return fallback;
            return action();
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    // ── Global VSync (base profile) ──────────────────────────────────────────

    /// <summary>Gets the global VSync mode from the base profile. Returns null if not explicitly set.</summary>
    public uint? GetGlobalVSyncMode()
        => WithSessionLock<uint?>("GetGlobalVSyncMode", null, GetGlobalVSyncModeLocked);

    private uint? GetGlobalVSyncModeLocked()
    {
        var session = _session;
        if (session == null) return null;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                return GetSettingRawNvApi(sessionHandle, profileHandle, VSYNC_MODE_ID);
            return null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetGlobalVSyncMode] Error — {ex.Message}");
            return null;
        }
    }

    /// <summary>Sets the global VSync mode on the base profile.</summary>
    public bool SetGlobalVSyncMode(uint value) => WithSessionLock("SetGlobalVSyncMode", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(VSYNC_MODE_ID, value);
            session.Save();
            InvalidateGlobalSettingsCache();
            CrashReporter.Log($"[DlssPresetService.SetGlobalVSyncMode] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            // Try raw API fallback
            try
            {
                var sessionHandle = GetHandlePtr(session.Handle);
                var profileHandle = GetHandlePtr(session.BaseProfile.Handle);
                if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                {
                    if (SetSettingRawNvApi(sessionHandle, profileHandle, VSYNC_MODE_ID, value))
                    {
                        InvalidateGlobalSettingsCache();
                        return true;
                    }
                }
            }
            catch (Exception ex2) { CrashReporter.Log($"[DlssPresetService.SetGlobalVSyncMode] Raw NvAPI fallback failed — {ex2.Message}"); }
            CrashReporter.Log($"[DlssPresetService.SetGlobalVSyncMode] Error — {ex.Message}");
            return false;
        }
    });

    // ── Power / CPU get/set ───────────────────────────────────────────────────

    /// <summary>Gets the global power management mode from the base profile. Returns null if not explicitly set (default = Optimal Performance 0x05).</summary>
    public uint? GetGlobalPowerMode()
        => WithSessionLock<uint?>("GetGlobalPowerMode", null, GetGlobalPowerModeLocked);

    private uint? GetGlobalPowerModeLocked()
    {
        var session = _session;
        if (session == null) return null;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                return GetSettingRawNvApi(sessionHandle, profileHandle, POWER_MANAGEMENT_MODE_ID);
            return null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetGlobalPowerMode] Error — {ex.Message}");
            return null;
        }
    }

    /// <summary>Sets the global power management mode on the base profile.</summary>
    public bool SetGlobalPowerMode(uint value) => WithSessionLock("SetGlobalPowerMode", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(POWER_MANAGEMENT_MODE_ID, value);
            session.Save();
            InvalidateGlobalSettingsCache();
            CrashReporter.Log($"[DlssPresetService.SetGlobalPowerMode] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            try
            {
                var sessionHandle = GetHandlePtr(session.Handle);
                var profileHandle = GetHandlePtr(session.BaseProfile.Handle);
                if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                {
                    if (SetSettingRawNvApi(sessionHandle, profileHandle, POWER_MANAGEMENT_MODE_ID, value))
                    {
                        InvalidateGlobalSettingsCache();
                        return true;
                    }
                }
            }
            catch (Exception ex2) { CrashReporter.Log($"[DlssPresetService.SetGlobalPowerMode] Raw NvAPI fallback failed — {ex2.Message}"); }
            CrashReporter.Log($"[DlssPresetService.SetGlobalPowerMode] Error — {ex.Message}");
            return false;
        }
    });

    public uint GetPowerManagementMode(string gameName, string installPath)
    {
        // Power Management: 0 is a valid value ("Adaptive"), but when the setting
        // doesn't exist at all, the effective default is Optimal (0x05).
        // Use raw API to distinguish "setting absent" (null) from "explicitly 0".
        if (_cachedProfiles == null) return 0x00000005;
        return WithSessionLock("GetPowerManagementMode", 0x00000005u, () =>
        {
            var session = _session!;
            try
            {
                var profile = FindProfile(gameName, installPath);
                if (profile == null) return 0x00000005u;

                // Try raw API first (avoids NvAPIWrapper crashing on profiles with BINARY settings)
                var sessionHandle = GetHandlePtr(session.Handle);
                var profileHandle = GetHandlePtr(profile.Handle);
                if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                {
                    EnsureNativeFunctions();
                    if (_nativeGetSettingPtr != null)
                    {
                        var rawValue = GetSettingRawNvApi(sessionHandle, profileHandle, POWER_MANAGEMENT_MODE_ID);
                        return rawValue ?? 0x00000005u; // 0 = Adaptive, null = absent (Optimal Performance)
                    }
                }

                // Fallback to NvAPIWrapper when raw API is unavailable
                var setting = profile.Settings.FirstOrDefault(s => s.SettingId == POWER_MANAGEMENT_MODE_ID);
                if (setting?.CurrentValue is uint value)
                    return value;

                // Setting truly doesn't exist — return NVIDIA default
                return 0x00000005u; // Optimal Performance
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DlssPresetService.GetPowerManagementMode] Error — {ex.Message}");
                return 0x00000005u;
            }
        });
    }

    public bool SetPowerManagementMode(string gameName, string installPath, uint value)
    {
        // Optimal is NVIDIA's default, so the game's own value is removed. When the game would then get another mode
        // (a global Maximum Performance), Optimal is written instead.
        if (value == PowerManagementOptions[0].Value
            && DeletePreset(gameName, installPath, POWER_MANAGEMENT_MODE_ID)
            && (GetOwnPreset(gameName, installPath, POWER_MANAGEMENT_MODE_ID) ?? GetGlobalPowerMode() ?? value) == value)
            return true;
        return SetPreset(gameName, installPath, POWER_MANAGEMENT_MODE_ID, value);
    }

    // ── Latency get/set ───────────────────────────────────────────────────────

    /// <summary>Gets the Low Latency Mode state by reading ULL Mode (0=Off, 1=On, 2=Ultra).</summary>
    public uint GetLowLatencyMode(string gameName, string installPath)
        => GetPreset(gameName, installPath, LATENCY_ULL_MODE_ID);

    /// <summary>
    /// Sets Low Latency Mode as a single control matching NVIDIA App behavior.
    /// Off: Pre-Rendered=0, Enable=0, Mode=0
    /// On: Pre-Rendered=1, Enable=0, Mode=1
    /// Ultra: Pre-Rendered=1, Enable=1, Mode=2
    /// </summary>
    /// <summary>
    /// Sets Low Latency Mode per-game. Uses elevated process for ULL Enable/Mode (requires admin).
    /// Off: Pre-Rendered=0, Enable=0, Mode=0
    /// On: Pre-Rendered=1, Enable=0, Mode=1
    /// Ultra: Pre-Rendered=1, Enable=1, Mode=2
    /// </summary>
    public bool SetLowLatencyMode(string gameName, string installPath, uint mode)
    {
        CrashReporter.Log($"[DlssPresetService.SetLowLatencyMode] gameName='{gameName}', mode={mode}");

        // Write Pre-Rendered Frames + ULL Mode + ULL Enable in a single session save when in-process works
        uint preRendered = mode >= 1 ? 1u : 0u;
        uint ullEnable = mode == 2 ? 1u : 0u;
        uint ullMode = mode;
        if (SetPresetsBatch(gameName, installPath,
            stackalloc (uint, uint)[]
            {
                (LATENCY_MAX_PRE_RENDERED_FRAMES_ID, preRendered),
                (LATENCY_ULL_MODE_ID, ullMode),
                (LATENCY_ULL_ENABLE_ID, ullEnable),
            }))
            return true;

        // If in-process failed (ULL requires admin when not elevated), try elevated helper
        CrashReporter.Log($"[DlssPresetService.SetLowLatencyMode] In-process failed, trying elevated helper");
        return SetLowLatencyElevated(gameName, installPath, ullEnable, ullMode);
    }

    /// <summary>Sets ULL Enable and Mode via the elevated helper (these settings require admin).</summary>
    private bool SetLowLatencyElevated(string gameName, string installPath, uint ullEnable, uint ullMode) =>
        SetDwordsElevated(gameName, installPath, "SetLowLatencyElevated",
            (LATENCY_ULL_MODE_ID, ullMode), (LATENCY_ULL_ENABLE_ID, ullEnable));

    // ── Smooth Motion get/set ─────────────────────────────────────────────────

    public uint GetSmoothMotionEnable(string gameName, string installPath)
        => GetPreset(gameName, installPath, SMOOTH_MOTION_ENABLE_ID);

    public bool SetSmoothMotionEnable(string gameName, string installPath, uint value)
        => SetPreset(gameName, installPath, SMOOTH_MOTION_ENABLE_ID, value);

    public uint GetSmoothMotionApis(string gameName, string installPath)
        => GetPreset(gameName, installPath, SMOOTH_MOTION_APIS_ID);

    public bool SetSmoothMotionApis(string gameName, string installPath, uint value)
        => SetPreset(gameName, installPath, SMOOTH_MOTION_APIS_ID, value);

    public uint GetSmoothMotionFlipPacingFs(string gameName, string installPath)
        => GetPreset(gameName, installPath, SMOOTH_MOTION_FLIP_PACING_FS_ID);

    public bool SetSmoothMotionFlipPacingFs(string gameName, string installPath, uint value)
        => SetPreset(gameName, installPath, SMOOTH_MOTION_FLIP_PACING_FS_ID, value);

    public bool SetSmoothMotionFlipPacingWin(string gameName, string installPath, uint value)
        => SetPreset(gameName, installPath, SMOOTH_MOTION_FLIP_PACING_WIN_ID, value);

    // ── Shader Cache (global profile) get/set ─────────────────────────────────

    /// <summary>Gets the global shader cache size setting. Returns 0x00004000 (16GB) as default if not explicitly set.</summary>
    public uint GetShaderCacheSize()
        => WithSessionLock("GetShaderCacheSize", 0x00004000u, GetShaderCacheSizeLocked);

    private uint GetShaderCacheSizeLocked()
    {
        var session = _session;
        if (session == null) return 0x00004000;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                var rawVal = GetSettingRawNvApi(sessionHandle, profileHandle, SHADER_CACHE_SIZE_ID);
                if (rawVal.HasValue) return rawVal.Value; // 0 = Disabled (explicitly set), null = not set
            }

            // Fallback to NvAPIWrapper
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == SHADER_CACHE_SIZE_ID);
            if (setting?.CurrentValue is uint val) return val;
            return 0x00004000; // 16GB default
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetShaderCacheSize] Error — {ex.Message}");
            return 0x00004000;
        }
    }

    /// <summary>Sets the global shader cache size.</summary>
    public bool SetShaderCacheSize(uint value) => WithSessionLock("SetShaderCacheSize", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(SHADER_CACHE_SIZE_ID, value);
            session.Save();
            CrashReporter.Log($"[DlssPresetService.SetShaderCacheSize] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetShaderCacheSize] Error — {ex.Message}");
            return false;
        }
    });

    /// <summary>Gets the global shader pre-compile setting. Returns 0x00000001 (Low) as default if not explicitly set.</summary>
    public uint GetShaderPrecompile()
        => WithSessionLock("GetShaderPrecompile", 0x00000001u, GetShaderPrecompileLocked);

    private uint GetShaderPrecompileLocked()
    {
        var session = _session;
        if (session == null) return 0x00000001;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                var rawVal = GetSettingRawNvApi(sessionHandle, profileHandle, SHADER_PRECOMPILE_ID);
                if (rawVal.HasValue) return rawVal.Value; // 0 = Off (explicitly set), null = not set
            }

            // Fallback to NvAPIWrapper
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == SHADER_PRECOMPILE_ID);
            if (setting?.CurrentValue is uint val) return val;
            return 0x00000001; // Low default (when setting doesn't exist at all)
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetShaderPrecompile] Error — {ex.Message}");
            return 0x00000001;
        }
    }

    /// <summary>Sets the global shader pre-compile setting.</summary>
    public bool SetShaderPrecompile(uint value) => WithSessionLock("SetShaderPrecompile", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            try
            {
                baseProfile.SetSetting(SHADER_PRECOMPILE_ID, value);
                session.Save();
                CrashReporter.Log($"[DlssPresetService.SetShaderPrecompile] Set to 0x{value:X8}");
                return true;
            }
            catch
            {
                // Fallback to raw API if NvAPIWrapper doesn't recognize the setting
                var sH = GetHandlePtr(session.Handle);
                var pH = GetHandlePtr(baseProfile.Handle);
                if (sH != IntPtr.Zero && pH != IntPtr.Zero && SetSettingRawNvApi(sH, pH, SHADER_PRECOMPILE_ID, value))
                    return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetShaderPrecompile] Error — {ex.Message}");
            return false;
        }
    });

    // ── G-Sync / Refresh Rate (global profile) get/set ────────────────────────

    /// <summary>Gets the G-Sync mode (reads App mode — both should be in sync).</summary>
    public uint GetGSyncMode()
        => WithSessionLock("GetGSyncMode", 0x00000001u, GetGSyncModeLocked);

    private uint GetGSyncModeLocked()
    {
        var session = _session;
        if (session == null) return 0x00000001;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                    return GetSettingRawNvApi(sessionHandle, profileHandle, GSYNC_APP_MODE_ID) ?? 0x00000001;
            }

            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == GSYNC_APP_MODE_ID);
            if (setting?.CurrentValue is uint val) return val;
            return 0x00000001; // Default: Fullscreen only
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetGSyncMode] Error — {ex.Message}");
            return 0x00000001;
        }
    }

    /// <summary>Sets both G-Sync App Mode and Global Mode together.</summary>
    public bool SetGSyncMode(uint value) => WithSessionLock("SetGSyncMode", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(GSYNC_APP_MODE_ID, value);
            baseProfile.SetSetting(GSYNC_GLOBAL_MODE_ID, value);
            session.Save();
            CrashReporter.Log($"[DlssPresetService.SetGSyncMode] Set both App+Global to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetGSyncMode] Error — {ex.Message}");
            return false;
        }
    });

    /// <summary>Gets the global G-Sync Feature enable state. Returns 1 (On) by default.</summary>
    public uint GetGlobalGSyncEnabled()
        => WithSessionLock("GetGlobalGSyncEnabled", 0x00000001u, GetGlobalGSyncEnabledLocked);

    private uint GetGlobalGSyncEnabledLocked()
    {
        var session = _session;
        if (session == null) return 0x00000001;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                    return GetSettingRawNvApi(sessionHandle, profileHandle, GSYNC_GLOBAL_FEATURE_ID) ?? 0x00000001;
            }
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == GSYNC_GLOBAL_FEATURE_ID);
            if (setting?.CurrentValue is uint val) return val;
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.GetGlobalGSyncEnabled] Read failed, using default — {ex.Message}"); }
        return 0x00000001;
    }

    /// <summary>Sets the global G-Sync Feature enable state on the base profile.</summary>
    public bool SetGlobalGSyncEnabled(uint value) => WithSessionLock("SetGlobalGSyncEnabled", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(GSYNC_GLOBAL_FEATURE_ID, value);

            // When disabling, also force off Requested State and State (same as per-game disable)
            if (value == 0x00000000)
            {
                baseProfile.SetSetting(GSYNC_REQUESTED_STATE_ID, 0x00000001); // Force Off
                baseProfile.SetSetting(GSYNC_STATE_ID, 0x00000001);           // Force Off
            }
            else
            {
                // When enabling, set Requested State and State back to Allow
                baseProfile.SetSetting(GSYNC_REQUESTED_STATE_ID, 0x00000000); // Allow
                baseProfile.SetSetting(GSYNC_STATE_ID, 0x00000000);           // Allow
            }

            session.Save();
            CrashReporter.Log($"[DlssPresetService.SetGlobalGSyncEnabled] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetGlobalGSyncEnabled] Error — {ex.Message}");
            return false;
        }
    });

    /// <summary>Gets the global FPS Limiter V3 value. Returns 0 (Off) by default.</summary>
    public uint GetGlobalFpsLimit()
        => WithSessionLock("GetGlobalFpsLimit", 0u, GetGlobalFpsLimitLocked);

    private uint GetGlobalFpsLimitLocked()
    {
        var session = _session;
        if (session == null) return 0;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                    return GetSettingRawNvApi(sessionHandle, profileHandle, FPS_LIMITER_V3_ID) ?? 0;
            }
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == FPS_LIMITER_V3_ID);
            if (setting?.CurrentValue is uint val) return val;
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.GetGlobalFpsLimit] Read failed, using default — {ex.Message}"); }
        return 0;
    }

    /// <summary>Sets the global FPS Limiter V3 value on the base profile. 0 = Off.</summary>
    public bool SetGlobalFpsLimit(uint fps) => WithSessionLock("SetGlobalFpsLimit", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(FPS_LIMITER_V3_ID, fps);
            session.Save();
            InvalidateGlobalSettingsCache();
            CrashReporter.Log($"[DlssPresetService.SetGlobalFpsLimit] Set to {fps}");
            return true;
        }
        catch (Exception ex)
        {
            // Try raw API fallback
            var sH = GetHandlePtr(session.Handle);
            var pH = GetHandlePtr(session.BaseProfile.Handle);
            if (sH != IntPtr.Zero && pH != IntPtr.Zero && SetSettingRawNvApi(sH, pH, FPS_LIMITER_V3_ID, fps))
            {
                InvalidateGlobalSettingsCache();
                return true;
            }
            CrashReporter.Log($"[DlssPresetService.SetGlobalFpsLimit] Error — {ex.Message}");
            return false;
        }
    });

    /// <summary>Gets the global Background Application Max Frame Rate (0x10835005). Returns 0 (Off) by default.</summary>
    public uint GetGlobalBackgroundFpsLimit()
        => WithSessionLock("GetGlobalBackgroundFpsLimit", 0u, GetGlobalBackgroundFpsLimitLocked);

    private uint GetGlobalBackgroundFpsLimitLocked()
    {
        var session = _session;
        if (session == null) return 0;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                    return GetSettingRawNvApi(sessionHandle, profileHandle, BACKGROUND_FPS_LIMITER_ID) ?? 0;
            }
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == BACKGROUND_FPS_LIMITER_ID);
            if (setting?.CurrentValue is uint val) return val;
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.GetGlobalBackgroundFpsLimit] Read failed, using default — {ex.Message}"); }
        return 0;
    }

    /// <summary>Sets the global Background Application Max Frame Rate (0x10835005) on the base profile. 0 = Off.</summary>
    public bool SetGlobalBackgroundFpsLimit(uint fps) => WithSessionLock("SetGlobalBackgroundFpsLimit", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(BACKGROUND_FPS_LIMITER_ID, fps);
            session.Save();
            InvalidateGlobalSettingsCache();
            CrashReporter.Log($"[DlssPresetService.SetGlobalBackgroundFpsLimit] Set to {fps}");
            return true;
        }
        catch (Exception ex)
        {
            var sH = GetHandlePtr(session.Handle);
            var pH = GetHandlePtr(session.BaseProfile.Handle);
            if (sH != IntPtr.Zero && pH != IntPtr.Zero && SetSettingRawNvApi(sH, pH, BACKGROUND_FPS_LIMITER_ID, fps))
            {
                InvalidateGlobalSettingsCache();
                return true;
            }
            CrashReporter.Log($"[DlssPresetService.SetGlobalBackgroundFpsLimit] Error — {ex.Message}");
            return false;
        }
    });

    // ── Global DMFG Defaults (base profile) ───────────────────────────────────

    /// <summary>Gets the global DMFG Dynamic Max Frame Count. Returns 0 (Off) by default.</summary>
    public uint GetGlobalDmfgFrameCount()
        => WithSessionLock("GetGlobalDmfgFrameCount", 0u, GetGlobalDmfgFrameCountLocked);

    private uint GetGlobalDmfgFrameCountLocked()
    {
        var session = _session;
        if (session == null) return 0;
        try
        {
            var baseProfile = session.BaseProfile;
            var sH = GetHandlePtr(session.Handle);
            var pH = GetHandlePtr(baseProfile.Handle);
            if (sH != IntPtr.Zero && pH != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                    return GetSettingRawNvApi(sH, pH, MFG_DYNAMIC_MAX_COUNT_ID) ?? 0;
            }
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == MFG_DYNAMIC_MAX_COUNT_ID);
            if (setting?.CurrentValue is uint val) return val;
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.GetGlobalDmfgFrameCount] Read failed, using default — {ex.Message}"); }
        return 0;
    }

    /// <summary>Sets the global DMFG Dynamic Max Frame Count on the base profile.</summary>
    public bool SetGlobalDmfgFrameCount(uint value) => WithSessionLock("SetGlobalDmfgFrameCount", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(MFG_DYNAMIC_MAX_COUNT_ID, value);
            session.Save();
            CrashReporter.Log($"[DlssPresetService.SetGlobalDmfgFrameCount] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            var sH = GetHandlePtr(session.Handle);
            var pH = GetHandlePtr(session.BaseProfile.Handle);
            if (sH != IntPtr.Zero && pH != IntPtr.Zero && SetSettingRawNvApi(sH, pH, MFG_DYNAMIC_MAX_COUNT_ID, value))
                return true;
            CrashReporter.Log($"[DlssPresetService.SetGlobalDmfgFrameCount] Error — {ex.Message}");
            return false;
        }
    });

    /// <summary>Gets the global DMFG Dynamic Target FPS. Returns 0 (Off) by default.</summary>
    public uint GetGlobalDmfgTargetFps()
        => WithSessionLock("GetGlobalDmfgTargetFps", 0u, GetGlobalDmfgTargetFpsLocked);

    private uint GetGlobalDmfgTargetFpsLocked()
    {
        var session = _session;
        if (session == null) return 0;
        try
        {
            var baseProfile = session.BaseProfile;
            var sH = GetHandlePtr(session.Handle);
            var pH = GetHandlePtr(baseProfile.Handle);
            if (sH != IntPtr.Zero && pH != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                    return GetSettingRawNvApi(sH, pH, MFG_DYNAMIC_TARGET_FPS_ID) ?? 0;
            }
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == MFG_DYNAMIC_TARGET_FPS_ID);
            if (setting?.CurrentValue is uint val) return val;
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.GetGlobalDmfgTargetFps] Read failed, using default — {ex.Message}"); }
        return 0;
    }

    /// <summary>Sets the global DMFG Dynamic Target FPS on the base profile. 0 = Off, 0x01000000 = Max Refresh Rate, or FPS value.</summary>
    public bool SetGlobalDmfgTargetFps(uint value) => WithSessionLock("SetGlobalDmfgTargetFps", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(MFG_DYNAMIC_TARGET_FPS_ID, value);
            session.Save();
            CrashReporter.Log($"[DlssPresetService.SetGlobalDmfgTargetFps] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            var sH = GetHandlePtr(session.Handle);
            var pH = GetHandlePtr(session.BaseProfile.Handle);
            if (sH != IntPtr.Zero && pH != IntPtr.Zero && SetSettingRawNvApi(sH, pH, MFG_DYNAMIC_TARGET_FPS_ID, value))
                return true;
            CrashReporter.Log($"[DlssPresetService.SetGlobalDmfgTargetFps] Error — {ex.Message}");
            return false;
        }
    });

    /// <summary>
    /// Gets whether G-Sync is disabled for a specific game. Returns true if G-Sync is enabled, false if disabled:
    /// Requested State Force Off AND the game's own Application Mode Off. Games RHI turned off before the mode settings
    /// were added (only the three state settings) still had G-SYNC working, so they read as enabled and turning it
    /// off again writes the rest.
    /// </summary>
    public bool GetPerGameGSyncEnabled(string gameName, string installPath)
    {
        if (GetPreset(gameName, installPath, GSYNC_REQUESTED_STATE_ID) != 0x01) return true; // Allow or not set
        return GetOwnPreset(gameName, installPath, GSYNC_APP_MODE_ID) != 0x00;               // own Off = disabled
    }

    /// <summary>
    /// Sets per-game G-Sync state. Disabled writes all five settings NVIDIA Profile Inspector shows for it in the game's
    /// profile: Global Feature Off, Application Requested State and Application State Force Off, and Application Mode
    /// (0x1194F158) and Global Mode (0x1094F1F7) Off. Without the two modes G-SYNC stayed on. Enabled deletes all five
    /// (the game follows the global settings).
    /// </summary>
    public bool SetPerGameGSyncEnabled(string gameName, string installPath, bool enabled)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null)
            return false;

        try
        {
            if (enabled)
            {
                DeletePreset(gameName, installPath, GSYNC_GLOBAL_FEATURE_ID);
                DeletePreset(gameName, installPath, GSYNC_REQUESTED_STATE_ID);
                DeletePreset(gameName, installPath, GSYNC_STATE_ID);
                DeletePreset(gameName, installPath, GSYNC_APP_MODE_ID);
                DeletePreset(gameName, installPath, GSYNC_GLOBAL_MODE_ID);
            }
            else
            {
                SetPreset(gameName, installPath, GSYNC_GLOBAL_FEATURE_ID, 0x00);
                SetPreset(gameName, installPath, GSYNC_REQUESTED_STATE_ID, 0x01);
                SetPreset(gameName, installPath, GSYNC_STATE_ID, 0x01);
                SetPreset(gameName, installPath, GSYNC_APP_MODE_ID, 0x00);
                SetPreset(gameName, installPath, GSYNC_GLOBAL_MODE_ID, 0x00);
            }

            CrashReporter.Log($"[DlssPresetService.SetPerGameGSyncEnabled] Set G-Sync {(enabled ? "Enabled" : "Disabled")} for '{gameName}'");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetPerGameGSyncEnabled] Error for '{gameName}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Gets the global G-Sync indicator overlay state. Returns true if enabled.</summary>
    public bool GetGSyncIndicator()
        => WithSessionLock("GetGSyncIndicator", false, GetGSyncIndicatorLocked);

    private bool GetGSyncIndicatorLocked()
    {
        var session = _session;
        if (session == null) return false;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                    return (GetSettingRawNvApi(sessionHandle, profileHandle, GSYNC_INDICATOR_ID) ?? 0) == 0x01;
            }
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == GSYNC_INDICATOR_ID);
            if (setting?.CurrentValue is uint val) return val == 0x01;
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.GetGlobalGSyncIndicator] Read failed, using default — {ex.Message}"); }
        return false;
    }

    /// <summary>Sets the global G-Sync indicator overlay (On/Off). Global setting on base profile.</summary>
    public bool SetGSyncIndicator(bool enabled) => WithSessionLock("SetGSyncIndicator", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(GSYNC_INDICATOR_ID, enabled ? 1u : 0u);
            session.Save();
            CrashReporter.Log($"[DlssPresetService.SetGSyncIndicator] Set to {(enabled ? "On" : "Off")}");
            return true;
        }
        catch (Exception ex)
        {
            // Try raw API fallback
            var sessionH = GetHandlePtr(session.Handle);
            var baseH = GetHandlePtr(session.BaseProfile.Handle);
            if (sessionH != IntPtr.Zero && baseH != IntPtr.Zero)
            {
                if (SetSettingRawNvApi(sessionH, baseH, GSYNC_INDICATOR_ID, enabled ? 1u : 0u))
                    return true;
            }
            CrashReporter.Log($"[DlssPresetService.SetGSyncIndicator] Error — {ex.Message}");
            return false;
        }
    });

    /// <summary>Gets the preferred refresh rate setting.</summary>
    public uint GetPreferredRefreshRate()
        => WithSessionLock("GetPreferredRefreshRate", 0x00000000u, GetPreferredRefreshRateLocked);

    private uint GetPreferredRefreshRateLocked()
    {
        var session = _session;
        if (session == null) return 0x00000000;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                    return GetSettingRawNvApi(sessionHandle, profileHandle, PREFERRED_REFRESH_RATE_ID) ?? 0x00000000;
            }
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == PREFERRED_REFRESH_RATE_ID);
            if (setting?.CurrentValue is uint val) return val;
            // Not set — NVIDIA default is "App Setting" (0x00)
            return 0x00000000;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetPreferredRefreshRate] Error — {ex.Message}");
            return 0x00000000;
        }
    }

    /// <summary>Sets the preferred refresh rate.</summary>
    public bool SetPreferredRefreshRate(uint value) => WithSessionLock("SetPreferredRefreshRate", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            baseProfile.SetSetting(PREFERRED_REFRESH_RATE_ID, value);
            session.Save();
            CrashReporter.Log($"[DlssPresetService.SetPreferredRefreshRate] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetPreferredRefreshRate] Error — {ex.Message}");
            return false;
        }
    });

    // ── Global ReBAR ──────────────────────────────────────────────────────────

    /// <summary>Sets global ReBAR enable on the base profile (in-process first; falls back to elevated helper if privilege denied).</summary>
    public bool SetGlobalReBarEnabled(bool enabled)
    {
        if (!_isSupported || _session == null) return false;
        try
        {
            // Try direct in-process write first (avoids spawning powershell.exe + reloading 4,000+ profiles)
            bool directOk = false;
            bool needsElevation = false;
            if (_sessionLock.Wait(millisecondsTimeout: 5_000))
            {
                try
                {
                    var baseProfile = _session.BaseProfile;
                    if (enabled)
                    {
                        baseProfile.SetSetting(REBAR_FEATURE_ID, 1u);
                        baseProfile.SetSetting(REBAR_EXPR_MODES_ID, 0u);
                    }
                    else
                    {
                        try { baseProfile.DeleteSetting(REBAR_FEATURE_ID); } catch (Exception) { /* not set */ }
                        try { baseProfile.DeleteSetting(REBAR_EXPR_MODES_ID); } catch (Exception) { /* not set */ }
                        try { baseProfile.DeleteSetting(REBAR_SIZE_LIMIT_ID); } catch (Exception) { /* not set */ }
                    }
                    _session.Save();
                    InvalidateGlobalSettingsCache();
                    directOk = true;
                }
                catch (Exception ex) when (ex.Message.Contains("INVALID_USER_PRIVILEGE"))
                {
                    needsElevation = true;
                }
                finally
                {
                    _sessionLock.Release();
                }
            }

            if (directOk)
            {
                if (enabled)
                {
                    var currentSize = GetGlobalReBarSizeLimit();
                    if (currentSize == 0)
                        SetGlobalReBarSizeLimit(0x0000000040000000); // 1GB default
                }
                CrashReporter.Log($"[DlssPresetService.SetGlobalReBarEnabled] Set to {enabled} (in-process)");
                return true;
            }

            if (!needsElevation) return false;

            // Elevation required — use elevated PowerShell helper
            var changes = enabled
                ? @"
$baseProfile.SetSetting([uint32]0x000F00BA, [uint32]1)
$baseProfile.SetSetting([uint32]0x00C09D09, [uint32]0)
"
                : @"
try { $baseProfile.DeleteSetting([uint32]0x000F00BA) } catch {}
try { $baseProfile.DeleteSetting([uint32]0x00C09D09) } catch {}
try { $baseProfile.DeleteSetting([uint32]0x000F00FF) } catch {}
";
            var nvApi = ElevatedScript.Quote(AppPaths.InExeDir("NvAPIWrapper.dll"));
            bool saved = ElevatedScript.Run($@"
Add-Type -Path {nvApi}
[NvAPIWrapper.NVIDIA]::Initialize()
$session = [NvAPIWrapper.DRS.DriverSettingsSession]::CreateAndLoad()
$baseProfile = $session.BaseProfile
{changes}
$session.Save()
", "DlssPresetService.SetGlobalReBarEnabled");

            // Reload session under _sessionLock
            ReloadSession();

            // After the reload, so an old session isn't saved over what the helper wrote
            if (saved && enabled && GetGlobalReBarSizeLimit() == 0)
                SetGlobalReBarSizeLimit(0x0000000040000000); // 1GB default

            CrashReporter.Log($"[DlssPresetService.SetGlobalReBarEnabled] Set to {enabled} (elevated): {(saved ? "saved" : "FAILED")}");
            return saved;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetGlobalReBarEnabled] Error — {ex.Message}");
            return false;
        }
    }

    /// <summary>Gets the global ReBAR size limit from the base profile. Returns 0 if not set.</summary>
    public ulong GetGlobalReBarSizeLimit()
        => WithSessionLock("GetGlobalReBarSizeLimit", 0UL, GetGlobalReBarSizeLimitLocked);

    private ulong GetGlobalReBarSizeLimitLocked()
    {
        var session = _session;
        if (session == null) return 0;
        try
        {
            var sessionH = GetHandlePtr(session.Handle);
            var baseH = GetHandlePtr(session.BaseProfile.Handle);
            if (sessionH != IntPtr.Zero && baseH != IntPtr.Zero)
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                {
                    var ptr = AcquireSettingBufferLocked();
                    uint extraParam = 0;
                    int result = _nativeGetSettingPtr(sessionH, baseH, REBAR_SIZE_LIMIT_ID, ptr, ref extraParam);
                    if (result == 0)
                        return ReadNumericSettingFromNvDrsBuffer(ptr);
                }
            }
            return 0;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetGlobalReBarSizeLimit] Error — {ex.Message}");
            return 0;
        }
    }

    /// <summary>Sets the global ReBAR size limit on the base profile.</summary>
    public bool SetGlobalReBarSizeLimit(ulong sizeBytes)
        => WithSessionLock("SetGlobalReBarSizeLimit", false, () => SetGlobalReBarSizeLimitLocked(sizeBytes));

    private bool SetGlobalReBarSizeLimitLocked(ulong sizeBytes)
    {
        var session = _session;
        if (session == null) return false;
        var sessionH = GetHandlePtr(session.Handle);
        var baseH = GetHandlePtr(session.BaseProfile.Handle);
        if (sessionH == IntPtr.Zero || baseH == IntPtr.Zero) return false;

        CrashReporter.Log($"[DlssPresetService.SetGlobalReBarSizeLimit] Writing 0x{sizeBytes:X16} via QWORD raw NVAPI");
        bool ok = SetQwordSettingRawNvApi(sessionH, baseH, REBAR_SIZE_LIMIT_ID, sizeBytes);
        if (ok) InvalidateGlobalSettingsCache();
        return ok;
    }

    // ── RTX HDR settings ──────────────────────────────────────────────────────

    private const uint RTX_HDR_ENABLE_ID = 0x00DD48FB;           // Off=0x00, On=0x01
    private const uint RTX_HDR_CONTRAST_ID = 0x00DD48FE;         // stored = 100 + display (-100 to +100)
    private const uint RTX_HDR_SATURATION_ID = 0x00DD48FF;       // stored = 100 + display (-100 to +100)
    private const uint RTX_HDR_PEAK_BRIGHTNESS_ID = 0x00DD48FC;  // 400-2000 nits
    private const uint RTX_HDR_MIDDLE_GREY_ID = 0x00DD48FD;      // 10-100, default 50

    // ── Vulkan/OpenGL Present Method ─────────────────────────────────────────
    // Per-game setting for how DXVK/Vulkan games present frames.
    // 0x00000000 = Native, 0x00000001 = Preferred layered on DXGI Swapchain, 0x00000002 = Auto (default)

    private const uint VULKAN_PRESENT_METHOD_ID = 0x20D690F8;

    public uint GetVulkanPresentMethod(string gameName, string installPath)
        => GetPerGameVulkanPresentMethod(gameName, installPath) ?? GetGlobalVulkanPresentMethod() ?? 0x00000002;

    /// <summary>Per-game Vulkan/OpenGL present method override, or null when the game inherits the global setting.</summary>
    public uint? GetPerGameVulkanPresentMethod(string gameName, string installPath)
        => GetOwnPreset(gameName, installPath, VULKAN_PRESENT_METHOD_ID);

    public bool SetVulkanPresentMethod(string gameName, string installPath, uint value)
        => SetRtxHdrRaw(gameName, installPath, VULKAN_PRESENT_METHOD_ID, value);

    public bool ClearPerGameVulkanPresentMethod(string gameName, string installPath)
        => ClearOwnSettings(gameName, installPath, OwnSettingIds.VulkanPresentMethod);

    /// <summary>Gets the global Vulkan/OpenGL present method from the base profile. Null = not explicitly set (Auto, 0x02).</summary>
    public uint? GetGlobalVulkanPresentMethod()
        => WithSessionLock<uint?>("GetGlobalVulkanPresentMethod", null, GetGlobalVulkanPresentMethodLocked);

    private uint? GetGlobalVulkanPresentMethodLocked()
    {
        var session = _session;
        if (session == null) return null;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                return GetSettingRawNvApi(sessionHandle, profileHandle, VULKAN_PRESENT_METHOD_ID);
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == VULKAN_PRESENT_METHOD_ID);
            return setting?.CurrentValue is uint v ? v : null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetGlobalVulkanPresentMethod] Error — {ex.Message}");
            return null;
        }
    }

    /// <summary>Sets the global Vulkan/OpenGL present method on the base profile (0=Native, 1=DXGI Swapchain, 2=Auto deletes the override).</summary>
    public bool SetGlobalVulkanPresentMethod(uint value) => WithSessionLock("SetGlobalVulkanPresentMethod", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (value == 0x00000002)
            {
                if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                {
                    if (GetOwnSettingRawNvApi(sessionHandle, profileHandle, VULKAN_PRESENT_METHOD_ID) == null)
                        return true;
                    if (DeleteSettingRawNvApi(sessionHandle, profileHandle, VULKAN_PRESENT_METHOD_ID))
                    {
                        InvalidateGlobalSettingsCache();
                        CrashReporter.Log("[DlssPresetService.SetGlobalVulkanPresentMethod] Deleted override (Auto)");
                        return true;
                    }
                }
                try { baseProfile.DeleteSetting(VULKAN_PRESENT_METHOD_ID); session.Save(); InvalidateGlobalSettingsCache(); }
                catch (Exception) { /* Already absent */ }
                CrashReporter.Log("[DlssPresetService.SetGlobalVulkanPresentMethod] Deleted override (Auto)");
                return true;
            }
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero
                && SetSettingRawNvApi(sessionHandle, profileHandle, VULKAN_PRESENT_METHOD_ID, value))
            {
                InvalidateGlobalSettingsCache();
                CrashReporter.Log($"[DlssPresetService.SetGlobalVulkanPresentMethod] Set to 0x{value:X8} (raw)");
                return true;
            }
            baseProfile.SetSetting(VULKAN_PRESENT_METHOD_ID, value);
            session.Save();
            InvalidateGlobalSettingsCache();
            CrashReporter.Log($"[DlssPresetService.SetGlobalVulkanPresentMethod] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetGlobalVulkanPresentMethod] Failed — {ex.Message}");
            return false;
        }
    });

    // ── Vulkan/OpenGL Present Method — Flags (companion setting) ─────────────
    // ID 0x20324987 — controls DXVK promotion and present behaviour flags
    private const uint VULKAN_PRESENT_FLAGS_ID = 0x20324987;

    public uint GetVulkanPresentMethodFlags(string gameName, string installPath)
        => GetOwnPreset(gameName, installPath, VULKAN_PRESENT_FLAGS_ID) ?? GetGlobalVulkanPresentMethodFlags() ?? 0;

    public bool SetVulkanPresentMethodFlags(string gameName, string installPath, uint value)
        => SetRtxHdrRaw(gameName, installPath, VULKAN_PRESENT_FLAGS_ID, value);

    /// <summary>Gets the global Present Method (OpenGL/DX) DXVK flags from the base profile. Null = not set (Off, 0x00).</summary>
    public uint? GetGlobalVulkanPresentMethodFlags()
        => WithSessionLock<uint?>("GetGlobalVulkanPresentMethodFlags", null, GetGlobalVulkanPresentMethodFlagsLocked);

    private uint? GetGlobalVulkanPresentMethodFlagsLocked()
    {
        var session = _session;
        if (session == null) return null;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                return GetSettingRawNvApi(sessionHandle, profileHandle, VULKAN_PRESENT_FLAGS_ID);
            var setting = baseProfile.Settings.FirstOrDefault(s => s.SettingId == VULKAN_PRESENT_FLAGS_ID);
            return setting?.CurrentValue is uint v ? v : null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetGlobalVulkanPresentMethodFlags] Error — {ex.Message}");
            return null;
        }
    }

    /// <summary>Sets the global Present Method (OpenGL/DX) DXVK flags on the base profile (0=Off deletes the override, 0x000802A5=Standard, 0x00080004=Alternative).</summary>
    public bool SetGlobalVulkanPresentMethodFlags(uint value) => WithSessionLock("SetGlobalVulkanPresentMethodFlags", false, () =>
    {
        var session = _session!;
        try
        {
            var baseProfile = session.BaseProfile;
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(baseProfile.Handle);
            if (value == 0)
            {
                if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                {
                    if (GetOwnSettingRawNvApi(sessionHandle, profileHandle, VULKAN_PRESENT_FLAGS_ID) == null)
                        return true;
                    if (DeleteSettingRawNvApi(sessionHandle, profileHandle, VULKAN_PRESENT_FLAGS_ID))
                    {
                        CrashReporter.Log("[DlssPresetService.SetGlobalVulkanPresentMethodFlags] Deleted override (Off)");
                        return true;
                    }
                }
                try { baseProfile.DeleteSetting(VULKAN_PRESENT_FLAGS_ID); session.Save(); }
                catch (Exception) { /* Already absent */ }
                CrashReporter.Log("[DlssPresetService.SetGlobalVulkanPresentMethodFlags] Deleted override (Off)");
                return true;
            }
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero
                && SetSettingRawNvApi(sessionHandle, profileHandle, VULKAN_PRESENT_FLAGS_ID, value))
            {
                CrashReporter.Log($"[DlssPresetService.SetGlobalVulkanPresentMethodFlags] Set to 0x{value:X8} (raw)");
                return true;
            }
            baseProfile.SetSetting(VULKAN_PRESENT_FLAGS_ID, value);
            session.Save();
            CrashReporter.Log($"[DlssPresetService.SetGlobalVulkanPresentMethodFlags] Set to 0x{value:X8}");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetGlobalVulkanPresentMethodFlags] Failed — {ex.Message}");
            return false;
        }
    });
    private const uint RTX_HDR_DEBANDING_ID = 0x00432F84;        // No=0x06, Low=0x0A, High=0x02

    // ── RTX HDR get/set ───────────────────────────────────────────────────────

    public uint GetRtxHdrEnable(string gameName, string installPath) => GetPreset(gameName, installPath, RTX_HDR_ENABLE_ID);
    public uint GetRtxHdrContrast(string gameName, string installPath) => GetPreset(gameName, installPath, RTX_HDR_CONTRAST_ID);
    public uint GetRtxHdrSaturation(string gameName, string installPath) => GetPreset(gameName, installPath, RTX_HDR_SATURATION_ID);
    public uint GetRtxHdrPeakBrightness(string gameName, string installPath) => GetPreset(gameName, installPath, RTX_HDR_PEAK_BRIGHTNESS_ID);
    public uint GetRtxHdrMiddleGrey(string gameName, string installPath) => GetPreset(gameName, installPath, RTX_HDR_MIDDLE_GREY_ID);
    public uint GetRtxHdrDebanding(string gameName, string installPath) => GetPreset(gameName, installPath, RTX_HDR_DEBANDING_ID);

    /// <summary>
    /// Sets an RTX HDR setting using raw NVAPI (NvAPIWrapper silently ignores newer setting IDs).
    /// </summary>
    private bool SetRtxHdrRaw(string gameName, string installPath, uint settingId, uint value)
    {
        if (!_isSupported || _session == null) return false;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.SetRtxHdrRaw] Lock timeout for '{gameName}' — NVAPI may be hung. Skipping.");
            return false;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null)
            {
                if (!AutoCreateProfiles) return false;
                profile = CreateProfileForGame(gameName, installPath);
                if (profile == null) return false;
            }
            else if (AutoCreateProfiles && !string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                EnsureExeRegistered(profile, gameName, installPath);
            }

            var sH = GetHandlePtr(_session.Handle);
            var pH = GetHandlePtr(profile.Handle);
            if (sH != IntPtr.Zero && pH != IntPtr.Zero)
            {
                if (SetSettingRawNvApi(sH, pH, settingId, value))
                    return true;
            }

            CrashReporter.Log($"[DlssPresetService.SetRtxHdrRaw] Failed to write 0x{settingId:X8}={value} for '{gameName}'");
            return false;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetRtxHdrRaw] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    public bool SetRtxHdrEnable(string gameName, string installPath, uint value) => SetRtxHdrRaw(gameName, installPath, RTX_HDR_ENABLE_ID, value);
    public bool SetRtxHdrContrast(string gameName, string installPath, uint value) => SetRtxHdrRaw(gameName, installPath, RTX_HDR_CONTRAST_ID, value);
    public bool SetRtxHdrSaturation(string gameName, string installPath, uint value) => SetRtxHdrRaw(gameName, installPath, RTX_HDR_SATURATION_ID, value);
    public bool SetRtxHdrPeakBrightness(string gameName, string installPath, uint value) => SetRtxHdrRaw(gameName, installPath, RTX_HDR_PEAK_BRIGHTNESS_ID, value);
    public bool SetRtxHdrMiddleGrey(string gameName, string installPath, uint value) => SetRtxHdrRaw(gameName, installPath, RTX_HDR_MIDDLE_GREY_ID, value);
    public bool SetRtxHdrDebanding(string gameName, string installPath, uint value) => SetRtxHdrRaw(gameName, installPath, RTX_HDR_DEBANDING_ID, value);

    // ── Bulk fetch for Settings page ──────────────────────────────────────────

    /// <summary>
    /// Fetches all global NVAPI settings on a background thread with a timeout.
    /// Returns <see cref="NvApiSettingsSnapshot.Default"/> if the fetch times out or fails.
    /// This prevents the UI from freezing if NVAPI becomes unresponsive after GPU sleep/wake.
    /// </summary>
    /// <param name="timeoutMs">Timeout in milliseconds (default 5 seconds).</param>
    public async Task<NvApiSettingsSnapshot> FetchNvApiSettingsAsync(int timeoutMs = 5000)
    {
        if (!_isSupported)
        {
            CrashReporter.Log("[DlssPresetService.FetchNvApiSettingsAsync] NVAPI not supported, returning defaults");
            return NvApiSettingsSnapshot.Default;
        }

        try
        {
            var fetchTask = Task.Run(() =>
            {
                if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
                {
                    CrashReporter.Log("[DlssPresetService.FetchNvApiSettingsAsync] Lock timeout — NVAPI may be hung.");
                    return NvApiSettingsSnapshot.Default;
                }
                try
                {
                    CrashReporter.Log("[DlssPresetService.FetchNvApiSettingsAsync] Starting NVAPI reads on background thread");
                    var sw = Stopwatch.StartNew();

                    var snapshot = new NvApiSettingsSnapshot
                    {
                        ShaderCacheSize = GetShaderCacheSizeLocked(),
                        ShaderPrecompile = GetShaderPrecompileLocked(),
                        GSyncMode = GetGSyncModeLocked(),
                        GSyncEnabled = GetGlobalGSyncEnabledLocked(),
                        GSyncIndicator = GetGSyncIndicatorLocked(),
                        FpsLimit = GetGlobalFpsLimitLocked(),
                        BackgroundFpsLimit = GetGlobalBackgroundFpsLimitLocked(),
                        PreferredRefreshRate = GetPreferredRefreshRateLocked(),
                        DmfgFrameCount = GetGlobalDmfgFrameCountLocked(),
                        DmfgTargetFps = GetGlobalDmfgTargetFpsLocked(),
                        ReBarEnableMode = GetGlobalReBarEnableModeLocked(),
                        ReBarSizeLimit = GetGlobalReBarSizeLimitLocked(),
                        VSyncMode = GetGlobalVSyncModeLocked(),
                        PowerMode = GetGlobalPowerModeLocked(),
                        VulkanPresentMethod = GetGlobalVulkanPresentMethodLocked(),
                        VulkanPresentMethodFlags = GetGlobalVulkanPresentMethodFlagsLocked()
                    };

                    sw.Stop();
                    Volatile.Write(ref _globalSettingsCache, new GlobalSettingsCache(
                        VSyncMode: snapshot.VSyncMode,
                        PowerMode: snapshot.PowerMode,
                        ReBarSizeLimit: snapshot.ReBarSizeLimit ?? 0,
                        ReBarEnableMode: snapshot.ReBarEnableMode ?? 1u,
                        FpsLimit: snapshot.FpsLimit ?? 0,
                        BackgroundFpsLimit: snapshot.BackgroundFpsLimit ?? 0,
                        VulkanPresentMethod: snapshot.VulkanPresentMethod,
                        LodBias: GetGlobalRawLocked(LOD_BIAS_DX_ID) is uint lb ? unchecked((int)lb) : null,
                        AnisoLevel: GetGlobalRawLocked(ANISO_MODE_ID) == 1 ? GetGlobalRawLocked(ANISO_LEVEL_ID) ?? 0 : 0,
                        TextureQuality: GetGlobalRawLocked(TEXTURE_QUALITY_ID)));
                    CrashReporter.Log($"[DlssPresetService.FetchNvApiSettingsAsync] NVAPI reads completed in {sw.ElapsedMilliseconds}ms");
                    return snapshot;
                }
                finally
                {
                    _sessionLock.Release();
                }
            });

            var completedTask = await Task.WhenAny(fetchTask, Task.Delay(timeoutMs));

            if (completedTask == fetchTask)
            {
                return await fetchTask;
            }
            else
            {
                CrashReporter.Log($"[DlssPresetService.FetchNvApiSettingsAsync] NVAPI reads timed out after {timeoutMs}ms — returning defaults");
                return NvApiSettingsSnapshot.Default;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.FetchNvApiSettingsAsync] Exception: {ex.Message}");
            return NvApiSettingsSnapshot.Default;
        }
    }

}
