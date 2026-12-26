using System.Runtime.InteropServices;
using NvAPIWrapper;
using NvAPIWrapper.DRS;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Manages DLSS preset overrides via the NVIDIA Driver Settings (NvDRS) API.
/// Presets are per-game settings stored in the NVIDIA driver profile.
/// Silently no-ops on AMD/Intel systems where NVAPI is unavailable.
/// </summary>
public partial class DlssPresetService : IDisposable
{
    // ── Session serialization lock ─────────────────────────────────────────────
    // All _session access (reads AND writes) must be serialized — NvAPIWrapper's
    // DriverSettingsSession is a COM wrapper and is not thread-safe for concurrent
    // access from multiple thread-pool threads. Without this lock, concurrent panel
    // reads and user-triggered writes can corrupt the internal COM object state,
    // causing the UI thread's dispatcher to deadlock waiting for work that will
    // never complete (observed as a permanent 12-second UI freeze).
    //
    // Safe to use blocking Wait() because every caller is already on a Task.Run
    // background thread — the UI thread never acquires this lock directly.
    private static readonly SemaphoreSlim _sessionLock = new SemaphoreSlim(1, 1);
    internal static int SessionLockCurrentCount => _sessionLock.CurrentCount;

    // ── Raw NVAPI P/Invoke for settings that NvAPIWrapper doesn't recognize ───
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr NvAPI_QueryInterface(uint id);

    private const uint NVAPI_DRS_SET_SETTING_ID = 0x8A2CF5F5;
    private const uint NVAPI_DRS_GET_SETTING_ID = 0xEA99498D;
    private const uint NVAPI_DRS_SAVE_SETTINGS_ID = 0xFCBC7E14;
    // The newer DeleteProfileSetting. The public one (0xE4A26362, also what NvAPIWrapper calls) answers SETTING_NOT_FOUND
    // for settings the driver hides, such as 0x00634291 and Smooth Motion, and leaves them in the profile.
    private const uint NVAPI_DRS_DELETE_PROFILE_SETTING_ID = 0xD20D29DF;
    private const uint NVAPI_DRS_DELETE_PROFILE_SETTING_LEGACY_ID = 0xE4A26362;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_DRS_SetSettingPtr_t(IntPtr hSession, IntPtr hProfile, IntPtr pSetting, uint x, uint y);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_DRS_GetSettingPtr_t(IntPtr hSession, IntPtr hProfile, uint settingId, IntPtr pSetting, ref uint x);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_DRS_SaveSettings_t(IntPtr hSession);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvAPI_DRS_DeleteProfileSetting_t(IntPtr hSession, IntPtr hProfile, uint settingId);

    private static readonly object _nativeInitLock = new();
    private static volatile bool _nativeInitAttempted;
    private static NvAPI_DRS_SetSettingPtr_t? _nativeSetSettingPtr;
    private static NvAPI_DRS_GetSettingPtr_t? _nativeGetSettingPtr;
    private static NvAPI_DRS_SaveSettings_t? _nativeSaveSettings;
    private static NvAPI_DRS_DeleteProfileSetting_t? _nativeDeleteProfileSetting;

    private static void EnsureNativeFunctions()
    {
        if (_nativeInitAttempted) return;
        lock (_nativeInitLock)
        {
            if (_nativeInitAttempted) return;
            var setPtr = NvAPI_QueryInterface(NVAPI_DRS_SET_SETTING_ID);
            var getPtr = NvAPI_QueryInterface(NVAPI_DRS_GET_SETTING_ID);
            var savePtr = NvAPI_QueryInterface(NVAPI_DRS_SAVE_SETTINGS_ID);
            var deletePtr = NvAPI_QueryInterface(NVAPI_DRS_DELETE_PROFILE_SETTING_ID);
            if (deletePtr == IntPtr.Zero)
                deletePtr = NvAPI_QueryInterface(NVAPI_DRS_DELETE_PROFILE_SETTING_LEGACY_ID);
            if (getPtr != IntPtr.Zero)
                _nativeGetSettingPtr = Marshal.GetDelegateForFunctionPointer<NvAPI_DRS_GetSettingPtr_t>(getPtr);
            if (savePtr != IntPtr.Zero)
                _nativeSaveSettings = Marshal.GetDelegateForFunctionPointer<NvAPI_DRS_SaveSettings_t>(savePtr);
            if (deletePtr != IntPtr.Zero)
                _nativeDeleteProfileSetting = Marshal.GetDelegateForFunctionPointer<NvAPI_DRS_DeleteProfileSetting_t>(deletePtr);
            if (setPtr != IntPtr.Zero)
                _nativeSetSettingPtr = Marshal.GetDelegateForFunctionPointer<NvAPI_DRS_SetSettingPtr_t>(setPtr);
            _nativeInitAttempted = true;
        }
    }

    /// <summary>
    /// Reads a numeric value from a raw <c>NVDRS_SETTING_V1</c> buffer (12320 bytes).
    /// <c>settingType</c> is at offset 4104; <c>currentValue</c> starts at offset 8220
    /// (for BINARY, <c>valueLength</c> is at 8220 and <c>valueData</c> starts at 8224).
    /// </summary>
    internal static ulong ReadNumericSettingFromNvDrsBuffer(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 8228) return 0;
        var settingType = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(4104, 4));
        if (settingType == 4) // QWORD — 64-bit integer directly at 8220
            return System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(buffer.Slice(8220, 8));
        if (settingType == 1) // BINARY — DWORD valueLength at 8220, BYTE valueData[4096] at 8224
        {
            var binLen = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(8220, 4));
            if (binLen >= 8 && buffer.Length >= 8232)
                return System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(buffer.Slice(8224, 8));
            return 0;
        }
        if (settingType == 0) // DWORD
            return System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(8220, 4));
        return 0;
    }

    private static unsafe ulong ReadNumericSettingFromNvDrsBuffer(IntPtr ptr, int size = 12320)
        => ReadNumericSettingFromNvDrsBuffer(new ReadOnlySpan<byte>((void*)ptr, size));

    /// <summary>
    /// Sets a DWORD setting directly via raw NVAPI, bypassing NvAPIWrapper.
    /// Used for settings that NvAPIWrapper doesn't recognize (SETTING_NOT_FOUND).
    /// Uses unmanaged memory with the exact struct size (12320 bytes) matching the driver's expectation.
    /// </summary>
    private const int NvDrsSettingStructSize = 12320;
    private IntPtr _nvdrsSettingBuffer;
    private GlobalSettingsCache? _globalSettingsCache;

    internal sealed record GlobalSettingsCache(
        uint? VSyncMode,
        uint? PowerMode,
        ulong ReBarSizeLimit,
        uint ReBarEnableMode,
        uint FpsLimit,
        uint BackgroundFpsLimit,
        uint? VulkanPresentMethod,
        int? LodBias,
        uint AnisoLevel,
        uint? TextureQuality);

    internal sealed record GameDlssProfileBatch(
        bool SrDriverOverride,
        bool RrDriverOverride,
        bool FgDriverOverride,
        bool NrDriverOverride,
        uint SrPreset,
        uint RrPreset,
        uint FgPreset,
        uint NrPreset,
        uint SrRenderScale,
        uint RrRenderScale,
        uint MfgMode);

    internal sealed record GameDriverProfileBatch(
        uint VSyncMode,
        uint? GlobalVSyncMode,
        uint VSyncTearControl,
        uint LowLatencyMode,
        uint SmoothMotionEnable,
        uint SmoothMotionApis,
        uint SmoothMotionFlipPacingFs,
        uint PowerManagementMode,
        bool PerGameGSyncEnabled,
        ulong ReBarSizeLimit,
        uint ReBarEnableMode,
        uint ReBarMode,
        ulong GlobalReBarSizeLimit,
        uint GlobalReBarEnableMode,
        uint? PerGameFpsLimit,
        uint GlobalFpsLimit,
        int? LodBias,
        uint AnisoLevel,
        uint? TextureQuality,
        int? GlobalLodBias,
        uint GlobalAnisoLevel,
        uint? GlobalTextureQuality,
        uint? PerGameBackgroundFpsLimit,
        uint GlobalBackgroundFpsLimit,
        uint? PerGameVulkanPresentMethod,
        uint GlobalVulkanPresentMethod);

    /// <summary>
    /// Reusable zeroed 12,320-byte scratch buffer for NVDRS_SETTING_V1 calls.
    /// Caller MUST hold <c>_sessionLock</c>.
    /// </summary>
    private unsafe IntPtr AcquireSettingBufferLocked()
    {
        if (_nvdrsSettingBuffer == IntPtr.Zero)
            _nvdrsSettingBuffer = Marshal.AllocHGlobal(NvDrsSettingStructSize);
        new Span<byte>((void*)_nvdrsSettingBuffer, NvDrsSettingStructSize).Clear();
        Marshal.WriteInt32(_nvdrsSettingBuffer, 0, NvDrsSettingStructSize | (1 << 16));
        return _nvdrsSettingBuffer;
    }

    internal void InvalidateGlobalSettingsCache() => Volatile.Write(ref _globalSettingsCache, null);

    internal bool HasCachedGlobalSettingsForTests => Volatile.Read(ref _globalSettingsCache) != null;

    internal void SeedGlobalSettingsCacheForTests(GlobalSettingsCache cache) => Volatile.Write(ref _globalSettingsCache, cache);

    private GlobalSettingsCache GetGlobalSettingsCacheLocked()
    {
        var cached = Volatile.Read(ref _globalSettingsCache);
        if (cached != null) return cached;

        var built = new GlobalSettingsCache(
            VSyncMode: GetGlobalVSyncModeLocked(),
            PowerMode: GetGlobalPowerModeLocked(),
            ReBarSizeLimit: GetGlobalReBarSizeLimitLocked(),
            ReBarEnableMode: GetGlobalReBarEnableModeLocked(),
            FpsLimit: GetGlobalFpsLimitLocked(),
            BackgroundFpsLimit: GetGlobalBackgroundFpsLimitLocked(),
            VulkanPresentMethod: GetGlobalVulkanPresentMethodLocked(),
            LodBias: GetGlobalRawLocked(LOD_BIAS_DX_ID) is uint lb ? unchecked((int)lb) : null,
            AnisoLevel: GetGlobalRawLocked(ANISO_MODE_ID) == 1 ? GetGlobalRawLocked(ANISO_LEVEL_ID) ?? 0 : 0,
            TextureQuality: GetGlobalRawLocked(TEXTURE_QUALITY_ID));
        Volatile.Write(ref _globalSettingsCache, built);
        return built;
    }

    public void Dispose()
    {
        if (_sessionLock.Wait(millisecondsTimeout: 1_000))
        {
            try
            {
                var buf = _nvdrsSettingBuffer;
                _nvdrsSettingBuffer = IntPtr.Zero;
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
            finally { _sessionLock.Release(); }
        }
        // If _sessionLock timed out (e.g. hung native NVAPI call at shutdown), do NOT free
        // _nvdrsSettingBuffer while another thread may still be using it — OS reclaims on exit.
    }

    /// <summary>
    /// Reads all per-game DLSS / Streamline / MFG settings under a single <c>_sessionLock</c>
    /// and a single <c>FindProfile</c> lookup.
    /// </summary>
    internal GameDlssProfileBatch ReadGameDlssProfileBatch(
        string gameName,
        string installPath,
        bool hasDlss,
        bool hasDlssd,
        bool hasDlssg,
        bool hasDlssnr)
    {
        var empty = new GameDlssProfileBatch(false, false, false, false, 0, 0, 0, 0, 0, 0, 0);
        if (!_isSupported || _session == null || _cachedProfiles == null) return empty;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.ReadGameDlssProfileBatch] Lock timeout for '{gameName}' — NVAPI may be hung.");
            return empty;
        }
        try
        {
            if (_session == null) return empty;
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return empty;

            var sH = GetHandlePtr(_session.Handle);
            var pH = GetHandlePtr(profile.Handle);
            if (sH == IntPtr.Zero || pH == IntPtr.Zero) return empty;

            uint Read(uint id) => GetSettingRawNvApi(sH, pH, id) ?? 0u;
            uint srScale = 0;
            if (hasDlss && Read(NGX_DLSS_SR_RENDER_SCALE_ID) == RENDER_SCALE_CUSTOM)
                srScale = Read(NGX_DLSS_SR_RENDER_SCALE_CUSTOM_ID);
            uint rrScale = 0;
            if (hasDlssd && Read(NGX_DLSS_RR_RENDER_SCALE_ID) == RENDER_SCALE_CUSTOM)
                rrScale = Read(NGX_DLSS_RR_RENDER_SCALE_CUSTOM_ID);

            return new GameDlssProfileBatch(
                SrDriverOverride: Read(DLSS_SR_LATEST_DLL_ID) == 1,
                RrDriverOverride: Read(DLSS_RR_LATEST_DLL_ID) == 1,
                FgDriverOverride: Read(DLSS_FG_LATEST_DLL_ID) == 1,
                NrDriverOverride: FeatureFlags.DlssNr && Read(DLSS_NR_LATEST_DLL_ID) == 1,
                SrPreset: hasDlss ? Read(NGX_DLSS_SR_OVERRIDE_RENDER_PRESET_SELECTION_ID) : 0u,
                RrPreset: hasDlssd ? Read(NGX_DLSS_RR_OVERRIDE_RENDER_PRESET_SELECTION_ID) : 0u,
                FgPreset: hasDlssg ? Read(NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID) : 0u,
                NrPreset: hasDlssnr && FeatureFlags.DlssNr ? Read(NGX_DLSS_NR_OVERRIDE_RENDER_PRESET_SELECTION_ID) : 0u,
                SrRenderScale: srScale,
                RrRenderScale: rrScale,
                MfgMode: hasDlssg ? Read(MFG_MODE_OVERRIDE_ID) : 0u);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.ReadGameDlssProfileBatch] Error for '{gameName}' — {ex.Message}");
            return empty;
        }
        finally { _sessionLock.Release(); }
    }

    /// <summary>
    /// Reads all per-game and cached global driver settings under a single <c>_sessionLock</c>
    /// and a single <c>FindProfile</c> lookup.
    /// </summary>
    internal GameDriverProfileBatch ReadGameDriverProfileBatch(string gameName, string installPath)
    {
        var fallback = new GameDriverProfileBatch(
            0, null, 0, 0, 0, 0, 0, 0x00000005u, true,
            0, 1u, 0, 0, 1u, null, 0,
            null, 0, null, null, 0, null,
            null, 0, null, 0x00000002u);
        if (!_isSupported || _session == null) return fallback;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.ReadGameDriverProfileBatch] Lock timeout for '{gameName}' — NVAPI may be hung.");
            return fallback;
        }
        try
        {
            if (_session == null) return fallback;
            var globals = GetGlobalSettingsCacheLocked();
            var profile = _cachedProfiles != null ? FindProfile(gameName, installPath) : null;
            if (profile == null)
            {
                return fallback with
                {
                    GlobalVSyncMode = globals.VSyncMode,
                    GlobalReBarSizeLimit = globals.ReBarSizeLimit,
                    GlobalReBarEnableMode = globals.ReBarEnableMode,
                    GlobalFpsLimit = globals.FpsLimit,
                    GlobalLodBias = globals.LodBias,
                    GlobalAnisoLevel = globals.AnisoLevel,
                    GlobalTextureQuality = globals.TextureQuality,
                    GlobalBackgroundFpsLimit = globals.BackgroundFpsLimit,
                    GlobalVulkanPresentMethod = globals.VulkanPresentMethod ?? 0x00000002u,
                };
            }

            var sH = GetHandlePtr(_session.Handle);
            var pH = GetHandlePtr(profile.Handle);
            if (sH == IntPtr.Zero || pH == IntPtr.Zero)
            {
                return fallback with
                {
                    GlobalVSyncMode = globals.VSyncMode,
                    GlobalReBarSizeLimit = globals.ReBarSizeLimit,
                    GlobalReBarEnableMode = globals.ReBarEnableMode,
                    GlobalFpsLimit = globals.FpsLimit,
                    GlobalLodBias = globals.LodBias,
                    GlobalAnisoLevel = globals.AnisoLevel,
                    GlobalTextureQuality = globals.TextureQuality,
                    GlobalBackgroundFpsLimit = globals.BackgroundFpsLimit,
                    GlobalVulkanPresentMethod = globals.VulkanPresentMethod ?? 0x00000002u,
                };
            }

            uint? Raw(uint id) => GetSettingRawNvApi(sH, pH, id);
            uint? Own(uint id) => GetOwnSettingRawNvApi(sH, pH, id);

            bool perGameGSyncEnabled = Raw(GSYNC_REQUESTED_STATE_ID) != 0x01 || Own(GSYNC_APP_MODE_ID) != 0x00;
            uint anisoLevel = Own(ANISO_MODE_ID) == 1 ? Own(ANISO_LEVEL_ID) ?? 0 : 0;
            int? lodBias = Own(LOD_BIAS_DX_ID) is uint lb ? unchecked((int)lb) : null;

            return new GameDriverProfileBatch(
                VSyncMode: Raw(VSYNC_MODE_ID) ?? 0u,
                GlobalVSyncMode: globals.VSyncMode,
                VSyncTearControl: Raw(VSYNC_TEAR_CONTROL_ID) ?? 0u,
                LowLatencyMode: Raw(LATENCY_ULL_MODE_ID) ?? 0u,
                SmoothMotionEnable: Raw(SMOOTH_MOTION_ENABLE_ID) ?? 0u,
                SmoothMotionApis: Raw(SMOOTH_MOTION_APIS_ID) ?? 0u,
                SmoothMotionFlipPacingFs: Raw(SMOOTH_MOTION_FLIP_PACING_FS_ID) ?? 0u,
                PowerManagementMode: Raw(POWER_MANAGEMENT_MODE_ID) ?? 0x00000005u,
                PerGameGSyncEnabled: perGameGSyncEnabled,
                ReBarSizeLimit: GetReBarSizeLimitFromHandleLocked(profile, sH, pH),
                ReBarEnableMode: Raw(REBAR_ENABLE_ID) ?? 1u,
                ReBarMode: Raw(REBAR_EXPR_MODES_ID) ?? 0u,
                GlobalReBarSizeLimit: globals.ReBarSizeLimit,
                GlobalReBarEnableMode: globals.ReBarEnableMode,
                PerGameFpsLimit: Own(FPS_LIMITER_V3_ID),
                GlobalFpsLimit: globals.FpsLimit,
                LodBias: lodBias,
                AnisoLevel: anisoLevel,
                TextureQuality: Own(TEXTURE_QUALITY_ID),
                GlobalLodBias: globals.LodBias,
                GlobalAnisoLevel: globals.AnisoLevel,
                GlobalTextureQuality: globals.TextureQuality,
                PerGameBackgroundFpsLimit: Own(BACKGROUND_FPS_LIMITER_ID),
                GlobalBackgroundFpsLimit: globals.BackgroundFpsLimit,
                PerGameVulkanPresentMethod: Own(VULKAN_PRESENT_METHOD_ID),
                GlobalVulkanPresentMethod: globals.VulkanPresentMethod ?? 0x00000002u);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.ReadGameDriverProfileBatch] Error for '{gameName}' — {ex.Message}");
            return fallback;
        }
        finally { _sessionLock.Release(); }
    }

    private bool SetSettingRawNvApi(IntPtr sessionHandle, IntPtr profileHandle, uint settingId, uint value, bool save = true)
    {
        EnsureNativeFunctions();
        if (_nativeSetSettingPtr == null || (save && _nativeSaveSettings == null)) return false;

        var ptr = AcquireSettingBufferLocked();
        // settingName at offset 4: leave zeroed (empty string)
        // settingId at offset 4 + 4096 = 4100
        Marshal.WriteInt32(ptr, 4100, (int)settingId);
        // settingType at offset 4104: 0 = DWORD
        Marshal.WriteInt32(ptr, 4104, 0);
        // settingLocation at offset 4108: 0
        Marshal.WriteInt32(ptr, 4108, 0);
        // isCurrentPredefined at offset 4112: 0
        Marshal.WriteInt32(ptr, 4112, 0);
        // isPredefinedValid at offset 4116: 0
        Marshal.WriteInt32(ptr, 4116, 0);
        // predefinedValue union at offset 4120: leave zeroed (4100 bytes — NVDRS_BINARY_SETTING)
        // currentValue union at offset 4120 + 4100 = 8220: write the DWORD value
        Marshal.WriteInt32(ptr, 8220, (int)value);

        int result = _nativeSetSettingPtr(sessionHandle, profileHandle, ptr, 0, 0);
        if (result != 0)
        {
            CrashReporter.Log($"[DlssPresetService.SetSettingRawNvApi] NvAPI_DRS_SetSetting returned {result} for 0x{settingId:X8}={value}");
            return false;
        }

        if (save)
        {
            int saveResult = _nativeSaveSettings!(sessionHandle);
            if (saveResult != 0)
            {
                CrashReporter.Log($"[DlssPresetService.SetSettingRawNvApi] NvAPI_DRS_SaveSettings returned {saveResult}");
                return false;
            }
        }

        CrashReporter.Log($"[DlssPresetService.SetSettingRawNvApi] Set 0x{settingId:X8}={value} via raw NVAPI");
        return true;
    }

    /// <summary>
    /// Sets a QWORD (64-bit integer) setting directly via raw NVAPI (settingType=4 / DRS_DWORD64).
    /// Used for ReBAR Size Limit (0x000F00FF) which the driver stores as a 64-bit integer.
    /// NvAPIWrapper has no UInt64 overload and incorrectly encodes it as Binary — use this instead.
    /// </summary>
    private bool SetQwordSettingRawNvApi(IntPtr sessionHandle, IntPtr profileHandle, uint settingId, ulong value)
    {
        EnsureNativeFunctions();
        if (_nativeSetSettingPtr == null || _nativeSaveSettings == null) return false;

        var ptr = AcquireSettingBufferLocked();
        Marshal.WriteInt32(ptr, 4100, (int)settingId);        // settingId
        Marshal.WriteInt32(ptr, 4104, 4);                     // settingType = 4 (DRS_DWORD64)
        Marshal.WriteInt32(ptr, 4108, 0);                     // settingLocation = CURRENT_PROFILE
        Marshal.WriteInt64(ptr, 8220, (long)value);           // 64-bit value at same offset as DWORD

        int result = _nativeSetSettingPtr(sessionHandle, profileHandle, ptr, 0, 0);
        if (result != 0)
        {
            CrashReporter.Log($"[DlssPresetService.SetQwordSettingRawNvApi] NvAPI_DRS_SetSetting returned {result} for 0x{settingId:X8}");
            return false;
        }
        int saveResult = _nativeSaveSettings(sessionHandle);
        if (saveResult != 0)
        {
            CrashReporter.Log($"[DlssPresetService.SetQwordSettingRawNvApi] NvAPI_DRS_SaveSettings returned {saveResult}");
            return false;
        }
        CrashReporter.Log($"[DlssPresetService.SetQwordSettingRawNvApi] Set QWORD 0x{settingId:X8} = 0x{value:X16}");
        return true;
    }

    /// <summary>
    /// Deletes a setting from a profile via raw NVAPI (NvAPI_DRS_DeleteProfileSetting).
    /// Used when NvAPIWrapper's profile.DeleteSetting() silently fails for newer setting IDs.
    /// </summary>
    private bool DeleteSettingRawNvApi(IntPtr sessionHandle, IntPtr profileHandle, uint settingId, bool save = true)
    {
        EnsureNativeFunctions();
        if (_nativeDeleteProfileSetting == null || (save && _nativeSaveSettings == null)) return false;

        try
        {
            int result = _nativeDeleteProfileSetting(sessionHandle, profileHandle, settingId);
            if (result != 0)
            {
                CrashReporter.Log($"[DlssPresetService.DeleteSettingRawNvApi] NvAPI_DRS_DeleteProfileSetting returned {result} for 0x{settingId:X8}");
                return false;
            }

            if (save)
            {
                int saveResult = _nativeSaveSettings!(sessionHandle);
                if (saveResult != 0)
                {
                    CrashReporter.Log($"[DlssPresetService.DeleteSettingRawNvApi] NvAPI_DRS_SaveSettings returned {saveResult}");
                    return false;
                }
            }

            CrashReporter.Log($"[DlssPresetService.DeleteSettingRawNvApi] Deleted 0x{settingId:X8} via raw NVAPI");
            return true;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.DeleteSettingRawNvApi] Exception — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Deletes a setting from a game's profile using raw NVAPI.
    /// Falls back to NvAPIWrapper's DeleteSetting if raw NVAPI is unavailable.
    /// </summary>
    public bool DeleteSettingRaw(string gameName, string installPath, uint settingId)
    {
        if (!_isSupported || _session == null) return false;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.DeleteSettingRaw] Lock timeout for '{gameName}' — NVAPI may be hung.");
            return false;
        }
        try
        {
            if (_session == null) return false;
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return false;

            var sH = GetHandlePtr(_session.Handle);
            var pH = GetHandlePtr(profile.Handle);
            if (sH != IntPtr.Zero && pH != IntPtr.Zero)
            {
                return DeleteSettingRawNvApi(sH, pH, settingId);
            }

            // Fallback
            try { profile.DeleteSetting(settingId); _session.Save(); return true; }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DlssPresetService.DeleteSettingRaw] Fallback failed for '{gameName}' 0x{settingId:X8} — {ex.Message}");
                return false;
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.DeleteSettingRaw] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// Gets a DWORD setting directly via raw NVAPI, bypassing NvAPIWrapper.
    /// Used for settings that NvAPIWrapper can't read (newer setting IDs).
    /// </summary>
    private uint? GetSettingRawNvApi(IntPtr sessionHandle, IntPtr profileHandle, uint settingId)
    {
        EnsureNativeFunctions();
        if (_nativeGetSettingPtr == null) return null;

        var ptr = AcquireSettingBufferLocked();
        uint extraParam = 0;
        int result = _nativeGetSettingPtr(sessionHandle, profileHandle, settingId, ptr, ref extraParam);
        if (result != 0)
            return null;

        // Ensure settingType (offset 4104) is DWORD (0) so BINARY/QWORD/STRING values aren't misread
        if (Marshal.ReadInt32(ptr, 4104) != 0)
            return null;

        // Read DWORD value from currentValue at offset 8220
        return (uint)Marshal.ReadInt32(ptr, 8220);
    }

    /// <summary>
    /// Like <see cref="GetSettingRawNvApi"/>, but returns null unless the setting is stored on
    /// this profile itself. NvAPI_DRS_GetSetting also returns values inherited from the
    /// global/base profile; settingLocation (offset 4108) is 0 only for the profile's own value.
    /// </summary>
    private uint? GetOwnSettingRawNvApi(IntPtr sessionHandle, IntPtr profileHandle, uint settingId)
    {
        EnsureNativeFunctions();
        if (_nativeGetSettingPtr == null) return null;

        var ptr = AcquireSettingBufferLocked();
        uint extraParam = 0;
        int result = _nativeGetSettingPtr(sessionHandle, profileHandle, settingId, ptr, ref extraParam);
        if (result != 0)
            return null;

        const int NVDRS_CURRENT_PROFILE_LOCATION = 0;
        if (Marshal.ReadInt32(ptr, 4108) != NVDRS_CURRENT_PROFILE_LOCATION)
            return null;

        if (Marshal.ReadInt32(ptr, 4104) != 0)
            return null;

        return (uint)Marshal.ReadInt32(ptr, 8220);
    }

    // ── Setting IDs ───────────────────────────────────────────────────────────
    private const uint NGX_DLSS_SR_OVERRIDE_RENDER_PRESET_SELECTION_ID = 0x10E41DF3;
    private const uint NGX_DLSS_RR_OVERRIDE_RENDER_PRESET_SELECTION_ID = 0x10E41DF7;
    private const uint NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID = 0x10E41DF1;
    private const uint NGX_DLSS_SR_RENDER_SCALE_ID = 0x10AFB768; // SR Render Scale mode (Default=3, Custom=6)
    private const uint NGX_DLSS_SR_RENDER_SCALE_CUSTOM_ID = 0x10E41DF5; // SR Render Scale custom value (percentage as uint)
    private const uint NGX_DLSS_RR_RENDER_SCALE_ID = 0x10BD9423; // RR Render Scale mode
    private const uint NGX_DLSS_RR_RENDER_SCALE_CUSTOM_ID = 0x10C7D4A2; // RR Render Scale custom value

    // DLSS Preset Override mode (tells driver how to interpret preset selection)
    // N/A=0x00 (no override), NVIDIA Recommended=0x01, Custom=0x02
    private const uint DLSS_SR_PRESET_OVERRIDE_ID = 0x00634291;

    // DLSS Latest DLL driver override (tells driver to inject its own bundled DLL)
    private const uint DLSS_SR_LATEST_DLL_ID = 0x10E41E01;
    private const uint DLSS_RR_LATEST_DLL_ID = 0x10E41E02;
    private const uint DLSS_FG_LATEST_DLL_ID = 0x10E41E03;
    private const uint NGX_DLSS_NR_OVERRIDE_RENDER_PRESET_SELECTION_ID = 0x10E41DF8;
    private const uint DLSS_NR_LATEST_DLL_ID = 0x10E41E04;
    // Driver's own Streamline (set by the NVIDIA App or Profile Inspector; RHI never sets these, only clears them)
    private const uint DLSS_NR_STREAMLINE_OVERRIDE_ID = 0x10E41E05;
    private const uint DLSS_STREAMLINE_OVERRIDE_ID = 0x10E41E06;

    // Multi Frame Generation (MFG) settings
    private const uint MFG_MODE_OVERRIDE_ID = 0x10308298;       // Off=0, Fixed=2, Dynamic=4
    private const uint MFG_GENERATION_FACTOR_ID = 0x104D6667;   // App-controlled=0, 2x=1, 3x=2, 4x=3, 5x=4, 6x=5
    private const uint MFG_DYNAMIC_MAX_COUNT_ID = 0x10562D0F;   // Off=0, 3x=2, 4x=3, 5x=4, 6x=5
    private const uint MFG_DYNAMIC_TARGET_FPS_ID = 0x10CF4125;  // Off=0, MaxRefresh=0x01000000, or FPS value directly

    /// <summary>Every DLSS / Streamline / frame generation override. Restore and reset delete them all, so the game follows the global profile.</summary>
    internal static readonly uint[] DlssOverrideSettingIds =
    [
        NGX_DLSS_SR_OVERRIDE_RENDER_PRESET_SELECTION_ID, NGX_DLSS_RR_OVERRIDE_RENDER_PRESET_SELECTION_ID,
        NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID, NGX_DLSS_NR_OVERRIDE_RENDER_PRESET_SELECTION_ID,
        DLSS_SR_PRESET_OVERRIDE_ID,
        NGX_DLSS_SR_RENDER_SCALE_ID, NGX_DLSS_SR_RENDER_SCALE_CUSTOM_ID,
        NGX_DLSS_RR_RENDER_SCALE_ID, NGX_DLSS_RR_RENDER_SCALE_CUSTOM_ID,
        DLSS_SR_LATEST_DLL_ID, DLSS_RR_LATEST_DLL_ID, DLSS_FG_LATEST_DLL_ID, DLSS_NR_LATEST_DLL_ID,
        DLSS_STREAMLINE_OVERRIDE_ID, DLSS_NR_STREAMLINE_OVERRIDE_ID,
        MFG_MODE_OVERRIDE_ID, MFG_GENERATION_FACTOR_ID, MFG_DYNAMIC_MAX_COUNT_ID, MFG_DYNAMIC_TARGET_FPS_ID,
    ];

    private const uint RENDER_SCALE_CUSTOM = 0x06;

    // ── Preset values ─────────────────────────────────────────────────────────
    public static (string Name, uint Value)[] SrPresets =
    [
        (N("Default"), 0x00000000),
        ("J - TF1", 0x0000000A),
        ("K - TF1", 0x0000000B),
        ("L - TF2", 0x0000000C),
        ("M - TF2", 0x0000000D),
        (N("NVIDIA Recommended"), 0x00FFFFFF),
    ];

    public static (string Name, uint Value)[] RrPresets =
    [
        (N("Default"), 0x00000000),
        ("D - TF1", 0x00000004),
        ("E - TF1", 0x00000005),
        (N("NVIDIA Recommended"), 0x00FFFFFF),
    ];

    public static (string Name, uint Value)[] FgPresets =
    [
        (N("Default"), 0x00000000),
        ("A", 0x00000001),
        ("B", 0x00000002),
        (N("NVIDIA Recommended"), 0x00FFFFFE),
    ];

    /// <summary>Neural Rendering (DLSS NR) presets. A–O are dev-only; merged via dlssPresetsDev.nr in manifest.</summary>
    public static (string Name, uint Value)[] NrPresets =
    [
        (N("Default"), 0x00000000),
        (N("NVIDIA Recommended"), 0x00FFFFFF),
    ];

    /// <summary>Multi Frame Generation (MFG) mode options for NVIDIA driver profiles (0x10308298).</summary>
    public static readonly (string Name, uint Value)[] MfgModeOptions =
    [
        (N("Default"), 0u),
        (N("Fixed"), 2u),
        (N("Dynamic"), 4u),
    ];

    /// <summary>Named render scale options for SR and RR. "Custom" is handled separately via a TextBox.</summary>
    public static readonly (string Name, uint Value)[] RenderScaleOptions =
    [
        (N("Off"), 0),
        ("100% DLAA", 100),
        (N("99% DLAA Alt"), 99),
        (N("88% DLAA Lite"), 88),
        (N("77% Ultra Quality"), 77),
        (N("75% Quality+"), 75),
        (N("67% Quality"), 67),
        (N("58% Balanced"), 58),
        (N("50% Performance"), 50),
        (N("45% Performance-"), 45),
        (N("33% Ultra Perf"), 33),
        (N("Custom"), 0xFFFFFFFF), // Sentinel — actual value comes from TextBox
    ];

    // ── State ─────────────────────────────────────────────────────────────────
    private volatile DriverSettingsSession? _session;
    private Dictionary<string, DriverSettingsProfile>? _cachedProfiles;
    private bool _isSupported;

    /// <summary>
    /// Per-game profile lookup cache. Avoids repeated expensive FindProfile calls
    /// (recursive exe scanning, profile iteration) for the same game within a session.
    /// Key = gameName, Value = matched profile (or null sentinel via _profileCacheMisses).
    /// </summary>
    private readonly Dictionary<string, DriverSettingsProfile?> _profileLookupCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Invalidates the per-game profile lookup cache. Call after session reload.</summary>
    private void InvalidateProfileLookupCache() => _profileLookupCache.Clear();

    /// <summary>
    /// Makes <paramref name="fresh"/> the session and closes the one it replaces. Each session holds a copy of the
    /// driver's whole profile database (~16 MB native) until it's closed, and reloads used to just drop the old one.
    /// Closed a minute later, not at once, because a caller may still be using one of its profiles.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_session))]
    private void SwapSession(DriverSettingsSession fresh)
    {
        var old = _session;
        _session = fresh;
        if (old == null || ReferenceEquals(old, fresh)) return;
        _ = Task.Delay(TimeSpan.FromMinutes(1)).ContinueWith(_ =>
        {
            if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
            {
                CrashReporter.Log("[DlssPresetService.SwapSession] Lock busy; the previous session is left to the garbage collector");
                return;
            }
            try { old.Dispose(); }
            catch (Exception ex) when (ex is NvAPIWrapper.Native.Exceptions.NVIDIAApiException or InvalidOperationException or ObjectDisposedException)
            {
                CrashReporter.Log($"[DlssPresetService.SwapSession] Closing the previous session failed — {ex.Message}");
            }
            finally { _sessionLock.Release(); }
        }, TaskScheduler.Default);
    }

    /// <summary>Exe names the manifest adds to the ones excluded from profile matching (profileExeExclusions).</summary>
    private HashSet<string> _manifestExcludedExeNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Generic exes (launchers, crash handlers, redists) appear in many games and cause false matches
    /// against unrelated NVIDIA profiles.
    /// </summary>
    private bool IsExcludedFromProfileMatch(string exeName)
        => CustomGameExeScorer.IsNeverGameExe(exeName) || _manifestExcludedExeNames.Contains(exeName);

    private Dictionary<string, string>? _launchExeOverrides;
    private Dictionary<string, string>? _profileNameOverrides;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadLibrary(string dllToLoad);

    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(IntPtr hModule);

    public bool IsSupported => _isSupported;

    /// <summary>
    /// Raised (on a background thread) once NVAPI is ready. The game page shown at startup can be built
    /// before then, which leaves DLSS / Driver Settings in their "no NVIDIA driver" state until rebuilt.
    /// </summary>
    public event Action? Initialized;

    /// <summary>The NVIDIA driver version string (e.g. "572.16") or empty if not available.</summary>
    public string DriverVersionString { get; private set; } = "";

    /// <summary>When true, SetPreset will auto-create NVIDIA profiles for games that don't have one.</summary>
    public bool AutoCreateProfiles { get; set; } = true;

    /// <summary>Counter for profiles created during the current batch operation. Reset before use.</summary>
    public int ProfilesCreatedCount { get; set; }

    /// <summary>
    /// Initializes NVAPI. Call once during app startup.
    /// No-op if NVIDIA drivers are not installed.
    /// </summary>
    public void Initialize()
    {
        bool initialized = false;
        try
        {
            var handle = LoadLibrary("nvapi64.dll");
            if (handle == IntPtr.Zero)
            {
                CrashReporter.Log("[DlssPresetService.Initialize] nvapi64.dll not found — NVIDIA drivers not installed, presets disabled");
                return;
            }
            FreeLibrary(handle);

            if (!_sessionLock.Wait(millisecondsTimeout: 10_000))
            {
                CrashReporter.Log("[DlssPresetService.Initialize] Lock timeout while initializing NVAPI");
                return;
            }
            try
            {
                NVIDIA.Initialize();

                // Capture driver version
                try
                {
                    var driverVer = NVIDIA.DriverVersion;
                    DriverVersionString = $"{driverVer / 100}.{driverVer % 100:D2}";
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[DlssPresetService.Initialize] DriverVersion read failed — {ex.Message}");
                    DriverVersionString = "";
                }

                SwapSession(DriverSettingsSession.CreateAndLoad());
                InvalidateGlobalSettingsCache();
                // Build all profile maps (case-insensitive, exact, case-twin set, normalized fuzzy index)
                // in a single pass over _session.Profiles and assign atomically.
                PopulateProfileCachesFromSession();
                _isSupported = true;
                initialized = true;

                CrashReporter.Log($"[DlssPresetService.Initialize] NVAPI initialized, {_cachedProfiles?.Count ?? 0} profiles cached");
            }
            finally
            {
                _sessionLock.Release();
            }

            // Always invoke subscribers outside _sessionLock so handlers can call back freely
            if (initialized)
                Initialized?.Invoke();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.Initialize] Failed — {ex.Message}");
            _isSupported = false;
        }
    }

    // ── Manifest-driven preset overrides ─────────────────────────────────────

    /// <summary>
    /// Applies manifest-defined DLSS preset overrides. Appends new presets to
    /// the existing arrays (after "Default", before any duplicates).
    /// </summary>
    public static void ApplyManifestPresets(RemoteManifest? manifest)
    {
        if (manifest?.DlssPresets == null && manifest?.DlssPresetsDev == null) return;

        if (manifest?.DlssPresets?.Sr is { Count: > 0 } sr)
            SrPresets = MergePresets(SrPresets, sr);
        if (manifest?.DlssPresets?.Rr is { Count: > 0 } rr)
            RrPresets = MergePresets(RrPresets, rr);
        if (manifest?.DlssPresets?.Fg is { Count: > 0 } fg)
            FgPresets = MergePresets(FgPresets, fg);
        if (manifest?.DlssPresets?.Nr is { Count: > 0 } nr)
            NrPresets = MergePresets(NrPresets, nr);

        // Dev-only presets — only merged when unlock.txt is present
        if (DevUnlockService.IsUnlocked && manifest?.DlssPresetsDev != null)
        {
            if (manifest.DlssPresetsDev.Sr is { Count: > 0 } srDev)
                SrPresets = MergePresets(SrPresets, srDev);
            if (manifest.DlssPresetsDev.Rr is { Count: > 0 } rrDev)
                RrPresets = MergePresets(RrPresets, rrDev);
            if (manifest.DlssPresetsDev.Fg is { Count: > 0 } fgDev)
                FgPresets = MergePresets(FgPresets, fgDev);
            if (manifest.DlssPresetsDev.Nr is { Count: > 0 } nrDev)
                NrPresets = MergePresets(NrPresets, nrDev);
        }

        CrashReporter.Log($"[DlssPresetService.ApplyManifestPresets] SR={SrPresets.Length}, RR={RrPresets.Length}, FG={FgPresets.Length}, NR={NrPresets.Length}");
    }

    /// <summary>
    /// Applies manifest-driven profile matching config: additional exe exclusions
    /// and launch exe overrides for direct profile matching.
    /// </summary>
    public void ApplyManifestProfileConfig(RemoteManifest? manifest)
    {
        if (manifest == null) return;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log("[DlssPresetService.ApplyManifestProfileConfig] Lock timeout — skipping config update");
            return;
        }
        try
        {
            // On top of the built-in ones (CustomGameExeScorer.IsNeverGameExe)
            _manifestExcludedExeNames = new HashSet<string>(manifest.ProfileExeExclusions ?? [], StringComparer.OrdinalIgnoreCase);

            // Store launch exe overrides for direct profile matching
            _launchExeOverrides = manifest.LaunchExeOverrides;
            _profileNameOverrides = manifest.ProfileNameOverrides;

            // Invalidate the lookup cache since overrides may now route games to different profiles
            InvalidateProfileLookupCache();
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private static (string Name, uint Value)[] MergePresets(
        (string Name, uint Value)[] existing,
        List<ManifestPresetEntry> entries)
    {
        var merged = new List<(string Name, uint Value)>(existing);

        foreach (var entry in entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;

            if (entry.Disabled == true)
            {
                // Remove by name (case-insensitive), but never remove "Default"
                if (!entry.Name.Equals("Default", StringComparison.OrdinalIgnoreCase))
                    merged.RemoveAll(p => p.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase));
                continue;
            }

            // Add if not already present — insert alphabetically between Default (first) and NVIDIA Recommended (last)
            if (merged.Any(p => p.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase))) continue;

            // Find insertion point: after Default, before NVIDIA Recommended, alphabetical among the rest
            int insertIdx = merged.Count; // default: end
            for (int i = 1; i < merged.Count; i++) // skip index 0 (Default)
            {
                if (merged[i].Name.Equals("NVIDIA Recommended", StringComparison.OrdinalIgnoreCase))
                {
                    insertIdx = i; // insert before NVIDIA Recommended
                    break;
                }
                if (string.Compare(entry.Name, merged[i].Name, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    insertIdx = i;
                    break;
                }
            }
            merged.Insert(insertIdx, (entry.Name, (uint)entry.Value));
        }
        return merged.ToArray();
    }

    // ── Get presets ───────────────────────────────────────────────────────────

    public uint GetSrPreset(string gameName, string installPath)
        => GetPreset(gameName, installPath, NGX_DLSS_SR_OVERRIDE_RENDER_PRESET_SELECTION_ID);

    public uint GetRrPreset(string gameName, string installPath)
        => GetPreset(gameName, installPath, NGX_DLSS_RR_OVERRIDE_RENDER_PRESET_SELECTION_ID);

    public uint GetFgPreset(string gameName, string installPath)
        => GetPreset(gameName, installPath, NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID);

    public uint GetNrPreset(string gameName, string installPath)
        => GetPreset(gameName, installPath, NGX_DLSS_NR_OVERRIDE_RENDER_PRESET_SELECTION_ID);

    // ── DLSS Latest DLL driver override detection ─────────────────────────────

    /// <summary>Returns true if the NVIDIA driver is overriding the game's DLSS SR DLL with its own latest version.</summary>
    public bool IsSrDriverOverrideActive(string gameName, string installPath)
        => GetPreset(gameName, installPath, DLSS_SR_LATEST_DLL_ID) == 1;

    /// <summary>Returns true if the NVIDIA driver is overriding the game's DLSS RR DLL.</summary>
    public bool IsRrDriverOverrideActive(string gameName, string installPath)
        => GetPreset(gameName, installPath, DLSS_RR_LATEST_DLL_ID) == 1;

    /// <summary>Returns true if the NVIDIA driver is overriding the game's DLSS FG DLL.</summary>
    public bool IsFgDriverOverrideActive(string gameName, string installPath)
        => GetPreset(gameName, installPath, DLSS_FG_LATEST_DLL_ID) == 1;

    /// <summary>Returns true if the NVIDIA driver is overriding the game's DLSS NR DLL.</summary>
    public bool IsNrDriverOverrideActive(string gameName, string installPath)
        => GetPreset(gameName, installPath, DLSS_NR_LATEST_DLL_ID) == 1;

    // ── Enable / disable the driver "Latest DLL" overrides ────────────────────

    /// <summary>Writes 1 to DLSS_SR_LATEST_DLL_ID so the driver injects its own SR DLL for this game.</summary>
    public bool SetSrDriverOverride(string gameName, string installPath, bool enable)
    {
        if (!enable) return DeletePreset(gameName, installPath, DLSS_SR_LATEST_DLL_ID);
        return SetPreset(gameName, installPath, DLSS_SR_LATEST_DLL_ID, 1u);
    }

    /// <summary>Writes 1 to DLSS_RR_LATEST_DLL_ID so the driver injects its own RR DLL for this game.</summary>
    public bool SetRrDriverOverride(string gameName, string installPath, bool enable)
    {
        if (!enable) return DeletePreset(gameName, installPath, DLSS_RR_LATEST_DLL_ID);
        return SetPreset(gameName, installPath, DLSS_RR_LATEST_DLL_ID, 1u);
    }

    /// <summary>Writes 1 to DLSS_FG_LATEST_DLL_ID so the driver injects its own FG DLL for this game.</summary>
    public bool SetFgDriverOverride(string gameName, string installPath, bool enable)
    {
        if (!enable) return DeletePreset(gameName, installPath, DLSS_FG_LATEST_DLL_ID);
        return SetPreset(gameName, installPath, DLSS_FG_LATEST_DLL_ID, 1u);
    }

    /// <summary>Removes every DLSS / Streamline / frame generation override from a game's profile, so it follows the global one.</summary>
    public bool ResetDlssOverrides(string gameName, string installPath)
    {
        bool ok = DeletePresetsBatch(gameName, installPath, DlssOverrideSettingIds);
        CrashReporter.Log($"[DlssPresetService.ResetDlssOverrides] '{gameName}' → global ({(ok ? "ok" : "no profile or failed")})");
        return ok;
    }

    // ── Set presets ───────────────────────────────────────────────────────────

    public bool SetSrPreset(string gameName, string installPath, uint preset)
    {
        if (preset == 0x00000000u)
        {
            // Delete both settings in one session save so they inherit from global/base profile
            DeletePresetsBatch(gameName, installPath,
                stackalloc uint[] { NGX_DLSS_SR_OVERRIDE_RENDER_PRESET_SELECTION_ID, DLSS_SR_PRESET_OVERRIDE_ID });
            return true;
        }

        uint overrideMode = preset == 0x00FFFFFFu ? 0x00000001u  // NVIDIA Recommended
                          : 0x00000002u;                         // Custom (any specific preset)
        return SetPresetsBatch(gameName, installPath,
            stackalloc (uint, uint)[]
            {
                (NGX_DLSS_SR_OVERRIDE_RENDER_PRESET_SELECTION_ID, preset),
                (DLSS_SR_PRESET_OVERRIDE_ID, overrideMode),
            });
    }

    public bool SetRrPreset(string gameName, string installPath, uint preset)
    {
        if (preset == 0x00000000u)
        {
            DeletePreset(gameName, installPath, NGX_DLSS_RR_OVERRIDE_RENDER_PRESET_SELECTION_ID);
            return true;
        }
        return SetPreset(gameName, installPath, NGX_DLSS_RR_OVERRIDE_RENDER_PRESET_SELECTION_ID, preset);
    }

    public bool SetFgPreset(string gameName, string installPath, uint preset)
    {
        if (preset == 0x00000000u)
        {
            DeletePreset(gameName, installPath, NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID);
            return true;
        }
        return SetPreset(gameName, installPath, NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID, preset);
    }

    public bool SetNrPreset(string gameName, string installPath, uint preset)
    {
        if (preset == 0x00000000u)
        {
            DeletePreset(gameName, installPath, NGX_DLSS_NR_OVERRIDE_RENDER_PRESET_SELECTION_ID);
            return true;
        }
        return SetPreset(gameName, installPath, NGX_DLSS_NR_OVERRIDE_RENDER_PRESET_SELECTION_ID, preset);
    }

    // ── Multi Frame Generation (MFG) ─────────────────────────────────────────

    public uint GetMfgMode(string gameName, string installPath)
        => GetPreset(gameName, installPath, MFG_MODE_OVERRIDE_ID);

    public bool SetMfgMode(string gameName, string installPath, uint value)
        => SetPreset(gameName, installPath, MFG_MODE_OVERRIDE_ID, value);

    public uint GetMfgGenerationFactor(string gameName, string installPath)
        => GetPreset(gameName, installPath, MFG_GENERATION_FACTOR_ID);

    /// <summary>Sets the fixed multiplier. 0 (app-controlled) removes the game's own value: a written 0 would block the global one.</summary>
    public bool SetMfgGenerationFactor(string gameName, string installPath, uint value)
        => value == 0
            ? ClearOwnSettings(gameName, installPath, [MFG_GENERATION_FACTOR_ID])
            : SetPreset(gameName, installPath, MFG_GENERATION_FACTOR_ID, value);

    public uint GetMfgDynamicMaxCount(string gameName, string installPath)
        => GetPreset(gameName, installPath, MFG_DYNAMIC_MAX_COUNT_ID);

    public bool SetMfgDynamicMaxCount(string gameName, string installPath, uint value)
        => SetPreset(gameName, installPath, MFG_DYNAMIC_MAX_COUNT_ID, value);

    /// <summary>Deletes the per-game Dynamic Max Frame Count so it inherits from global.</summary>
    public bool DeleteMfgDynamicMaxCount(string gameName, string installPath)
        => DeletePreset(gameName, installPath, MFG_DYNAMIC_MAX_COUNT_ID);

    public uint GetMfgDynamicTargetFps(string gameName, string installPath)
        => GetPreset(gameName, installPath, MFG_DYNAMIC_TARGET_FPS_ID);

    public bool SetMfgDynamicTargetFps(string gameName, string installPath, uint value)
        => SetPreset(gameName, installPath, MFG_DYNAMIC_TARGET_FPS_ID, value);

    /// <summary>Deletes the per-game Dynamic Target FPS so it inherits from global.</summary>
    public bool DeleteMfgDynamicTargetFps(string gameName, string installPath)
        => DeletePreset(gameName, installPath, MFG_DYNAMIC_TARGET_FPS_ID);

    /// <summary>Sets the per-game FPS Limiter V3 value. Used to disable the driver cap when a software limiter is installed.</summary>
    public bool SetPerGameFpsLimit(string gameName, string installPath, uint fps)
        => SetPreset(gameName, installPath, FPS_LIMITER_V3_ID, fps);

    /// <summary>
    /// Gets the FPS Limiter V3 value set on this game's own profile.
    /// Returns null when the game has no value of its own (it follows the global limit).
    /// </summary>
    public uint? GetPerGameFpsLimit(string gameName, string installPath)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null) return null;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.GetPerGameFpsLimit] Lock timeout for '{gameName}' — NVAPI may be hung.");
            return null;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return null;
            var sH = GetHandlePtr(_session.Handle);
            var pH = GetHandlePtr(profile.Handle);
            if (sH == IntPtr.Zero || pH == IntPtr.Zero) return null;
            return GetOwnSettingRawNvApi(sH, pH, FPS_LIMITER_V3_ID);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetPerGameFpsLimit] Error for '{gameName}' — {ex.Message}");
            return null;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// A setting's value in the game's own profile, or null when the game has none of its own (it inherits).
    /// Unlike GetPreset, which returns 0 for "not set" and so can't tell that apart from a real 0 / Off.
    /// </summary>
    private uint? GetOwnPreset(string gameName, string installPath, uint settingId)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null) return null;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.GetOwnPreset] Lock timeout for '{gameName}' — NVAPI may be hung.");
            return null;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return null;
            var sH = GetHandlePtr(_session.Handle);
            var pH = GetHandlePtr(profile.Handle);
            if (sH == IntPtr.Zero || pH == IntPtr.Zero) return null;
            return GetOwnSettingRawNvApi(sH, pH, settingId);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetOwnPreset] Error for '{gameName}' 0x{settingId:X8} — {ex.Message}");
            return null;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>Removes the game's own FPS Limiter V3 value so it follows the global limit again.</summary>
    public bool ClearPerGameFpsLimit(string gameName, string installPath)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null) return false;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.ClearPerGameFpsLimit] Lock timeout for '{gameName}' — NVAPI may be hung. Skipping.");
            return false;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return true; // no profile = nothing to clear
            var sH = GetHandlePtr(_session.Handle);
            var pH = GetHandlePtr(profile.Handle);
            if (sH == IntPtr.Zero || pH == IntPtr.Zero) return false;
            if (GetOwnSettingRawNvApi(sH, pH, FPS_LIMITER_V3_ID) == null) return true; // already following global
            bool ok = DeleteSettingRawNvApi(sH, pH, FPS_LIMITER_V3_ID);
            CrashReporter.Log($"[DlssPresetService.ClearPerGameFpsLimit] '{gameName}' → global ({(ok ? "ok" : "failed")})");
            return ok;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.ClearPerGameFpsLimit] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>Sets the per-game Background Application Max Frame Rate (0x10835005). 0 = Off.</summary>
    public bool SetPerGameBackgroundFpsLimit(string gameName, string installPath, uint fps)
        => SetPreset(gameName, installPath, BACKGROUND_FPS_LIMITER_ID, fps);

    /// <summary>
    /// Gets the Background Application Max Frame Rate (0x10835005) set on this game's own profile.
    /// Returns null when the game has no value of its own (it follows the global limit).
    /// </summary>
    public uint? GetPerGameBackgroundFpsLimit(string gameName, string installPath)
        => GetOwnPreset(gameName, installPath, BACKGROUND_FPS_LIMITER_ID);

    /// <summary>Removes the game's own Background Application Max Frame Rate value so it follows the global limit again.</summary>
    public bool ClearPerGameBackgroundFpsLimit(string gameName, string installPath)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null) return false;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.ClearPerGameBackgroundFpsLimit] Lock timeout for '{gameName}' — NVAPI may be hung. Skipping.");
            return false;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return true;
            var sH = GetHandlePtr(_session.Handle);
            var pH = GetHandlePtr(profile.Handle);
            if (sH == IntPtr.Zero || pH == IntPtr.Zero) return false;
            if (GetOwnSettingRawNvApi(sH, pH, BACKGROUND_FPS_LIMITER_ID) == null) return true;
            bool ok = DeleteSettingRawNvApi(sH, pH, BACKGROUND_FPS_LIMITER_ID);
            CrashReporter.Log($"[DlssPresetService.ClearPerGameBackgroundFpsLimit] '{gameName}' → global ({(ok ? "ok" : "failed")})");
            return ok;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.ClearPerGameBackgroundFpsLimit] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    // ── Lilium HDR DXVK Present Method ────────────────────────────────────────

    private const uint VULKAN_OGL_PRESENT_METHOD_ID = 0x20D690F8; // Present Method (Vulkan/OpenGL)
    private const uint OGL_DX_PRESENT_METHOD_ID = 0x20324987;     // Present Method (OpenGL/DX) — includes DXVK promotion flags

    /// <summary>
    /// Sets the NVIDIA profile settings required for Lilium HDR DXVK to output HDR correctly.
    /// Sets Vulkan present method to "layered on DXGI Swapchain" and enables DXVK promotion.
    /// </summary>
    public void SetLiliumPresentMethod(string gameName, string installPath)
    {
        SetPreset(gameName, installPath, VULKAN_OGL_PRESENT_METHOD_ID, 0x00000001); // Prefer layered on DXGI Swapchain
        SetPreset(gameName, installPath, OGL_DX_PRESENT_METHOD_ID, 0x000802A5);     // Treat DXVK as Native
    }

    /// <summary>
    /// Clears the Lilium HDR present method settings (restores to Auto / default).
    /// </summary>
    public void ClearLiliumPresentMethod(string gameName, string installPath)
    {
        SetPreset(gameName, installPath, VULKAN_OGL_PRESENT_METHOD_ID, 0x00000002); // Auto (default)
        SetPreset(gameName, installPath, OGL_DX_PRESENT_METHOD_ID, 0x00000000);     // Default (no flags)
    }

}
