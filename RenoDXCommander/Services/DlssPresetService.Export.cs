using System.Runtime.InteropServices;
using System.Text.Json;
using NvAPIWrapper;
using NvAPIWrapper.DRS;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public partial class DlssPresetService
{
    // ── Profile Export/Import ──────────────────────────────────────────────────

    /// <summary>All RHI-managed per-game setting IDs for export/import.</summary>
    internal static readonly uint[] ManagedSettingIds =
    [
        VSYNC_MODE_ID, VSYNC_TEAR_CONTROL_ID,
        POWER_MANAGEMENT_MODE_ID, CPU_EXPR_MODES_ID,
        LATENCY_ULL_ENABLE_ID, LATENCY_ULL_MODE_ID, LATENCY_MAX_PRE_RENDERED_FRAMES_ID,
        SMOOTH_MOTION_ENABLE_ID, SMOOTH_MOTION_APIS_ID, SMOOTH_MOTION_FLIP_PACING_FS_ID, SMOOTH_MOTION_FLIP_PACING_WIN_ID,
        REBAR_ENABLE_ID, REBAR_FEATURE_ID, REBAR_EXPR_MODES_ID,
        GSYNC_GLOBAL_FEATURE_ID, GSYNC_REQUESTED_STATE_ID, GSYNC_STATE_ID, GSYNC_APP_MODE_ID, GSYNC_GLOBAL_MODE_ID,
        NGX_DLSS_SR_OVERRIDE_RENDER_PRESET_SELECTION_ID, NGX_DLSS_RR_OVERRIDE_RENDER_PRESET_SELECTION_ID, NGX_DLSS_FG_OVERRIDE_RENDER_PRESET_SELECTION_ID, NGX_DLSS_NR_OVERRIDE_RENDER_PRESET_SELECTION_ID,
        DLSS_SR_PRESET_OVERRIDE_ID,
        DLSS_SR_LATEST_DLL_ID, DLSS_RR_LATEST_DLL_ID, DLSS_FG_LATEST_DLL_ID, DLSS_NR_LATEST_DLL_ID,
        DLSS_NR_STREAMLINE_OVERRIDE_ID, DLSS_STREAMLINE_OVERRIDE_ID,
        NGX_DLSS_SR_RENDER_SCALE_ID, NGX_DLSS_SR_RENDER_SCALE_CUSTOM_ID, NGX_DLSS_RR_RENDER_SCALE_ID, NGX_DLSS_RR_RENDER_SCALE_CUSTOM_ID,
        MFG_MODE_OVERRIDE_ID, MFG_GENERATION_FACTOR_ID, MFG_DYNAMIC_MAX_COUNT_ID, MFG_DYNAMIC_TARGET_FPS_ID,
        FPS_LIMITER_V3_ID, BACKGROUND_FPS_LIMITER_ID,
        // RTX HDR settings — written via raw NVAPI, must also be read/restored via raw NVAPI
        RTX_HDR_ENABLE_ID,
        RTX_HDR_PEAK_BRIGHTNESS_ID, RTX_HDR_MIDDLE_GREY_ID,
        RTX_HDR_CONTRAST_ID, RTX_HDR_SATURATION_ID,
        RTX_HDR_DEBANDING_ID,
        // Vulkan/OpenGL present method + DXVK flags — per-game DXVK settings
        VULKAN_PRESENT_METHOD_ID, VULKAN_PRESENT_FLAGS_ID,
        // Texture filtering (LOD bias + its transparency supersampling, anisotropic filtering, quality)
        LOD_BIAS_DX_ID, TRANSPARENCY_SS_ID, LOD_BIAS_NEGATIVE_ID, LOD_BIAS_AUTO_ID,
        ANISO_MODE_ID, ANISO_LEVEL_ID, TEXTURE_QUALITY_ID, TRILINEAR_OPT_ID,
    ];

    /// <summary>All RHI-managed global/base-profile DWORD setting IDs for export.</summary>
    internal static readonly uint[] GlobalExportSettingIds =
    [
        SHADER_CACHE_SIZE_ID, SHADER_PRECOMPILE_ID,
        GSYNC_APP_MODE_ID, GSYNC_GLOBAL_MODE_ID,
        GSYNC_GLOBAL_FEATURE_ID, GSYNC_REQUESTED_STATE_ID, GSYNC_STATE_ID, GSYNC_INDICATOR_ID,
        PREFERRED_REFRESH_RATE_ID,
        FPS_LIMITER_V3_ID, BACKGROUND_FPS_LIMITER_ID,
        MFG_DYNAMIC_MAX_COUNT_ID, MFG_DYNAMIC_TARGET_FPS_ID,
        VSYNC_MODE_ID, POWER_MANAGEMENT_MODE_ID,
        REBAR_ENABLE_ID, REBAR_FEATURE_ID, REBAR_EXPR_MODES_ID,
        VULKAN_PRESENT_METHOD_ID, VULKAN_PRESENT_FLAGS_ID,
    ];

    internal static bool IsSpecialProfileExportKey(string key)
        => string.Equals(key, "__global__", StringComparison.Ordinal)
        || string.Equals(key, "__displayColor__", StringComparison.Ordinal);

    /// <summary>Exports all RHI-managed NVIDIA profile settings to a dictionary for serialization.</summary>
    public Dictionary<string, object> ExportProfiles(IEnumerable<(string GameName, string InstallPath)> games)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (!_isSupported || _session == null || _cachedProfiles == null) return result;

        var managedSet = new HashSet<uint>(ManagedSettingIds);
        // Hold _sessionLock only for DRS reads — release strictly before NvColorService calls
        WithSessionLock("ExportProfiles", false, () =>
        {
            var session = _session;
            if (session == null || _cachedProfiles == null) return false;
            var sessionHandle = GetHandlePtr(session.Handle);

            foreach (var (gameName, installPath) in games)
            {
                try
                {
                    var profile = FindProfile(gameName, installPath);
                    if (profile == null) continue;

                    // Skip if already exported under a different game name (same profile)
                    if (result.ContainsKey(profile.Name)) continue;

                    var profileData = new Dictionary<string, object>();

                    // Get applications
                    try
                    {
                        var apps = profile.Applications.Select(a => a.ApplicationName).ToList();
                        if (apps.Count > 0) profileData["applications"] = apps;
                    }
                    catch { /* Some profiles throw on Applications access */ }

                    // Get managed settings — first pass via NvAPIWrapper (fast)
                    var settings = new Dictionary<string, uint>();
                    try
                    {
                        foreach (var setting in profile.Settings)
                        {
                            if (managedSet.Contains(setting.SettingId) && setting.CurrentValue is uint v)
                                settings[$"0x{setting.SettingId:X8}"] = v;
                        }
                    }
                    catch { /* Some profiles throw on Settings access */ }

                    // Second pass: raw API for ALL managed settings not yet found
                    // (needed for newer settings written via raw API that NvAPIWrapper can't enumerate)
                    if (sessionHandle != IntPtr.Zero)
                    {
                        var profileHandle = GetHandlePtr(profile.Handle);
                        if (profileHandle != IntPtr.Zero)
                        {
                            foreach (var settingId in ManagedSettingIds)
                            {
                                if (settings.ContainsKey($"0x{settingId:X8}")) continue;
                                try
                                {
                                    // Only read values owned by this profile so base-profile globals aren't copied into every game
                                    var rawVal = GetOwnSettingRawNvApi(sessionHandle, profileHandle, settingId);
                                    if (rawVal.HasValue)
                                        settings[$"0x{settingId:X8}"] = rawVal.Value;
                                }
                                catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.ExportProfiles] Unreadable setting 0x{settingId:X8} on '{profile.Name}': {ex.Message}"); }
                            }
                        }
                    }

                    if (settings.Count > 0)
                    {
                        profileData["settings"] = settings;
                        result[profile.Name] = profileData;
                        CrashReporter.Log($"[DlssPresetService.ExportProfiles] '{gameName}' → profile '{profile.Name}': {settings.Count} settings");
                    }
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[DlssPresetService.ExportProfiles] Skipping '{gameName}': {ex.Message}");
                }
            }

            // Export global/base profile settings (Shader Cache, G-Sync, ReBAR, etc.)
            try
            {
                var globalSettings = new Dictionary<string, object>();
                var globalDword = new Dictionary<string, uint>();

                // Read global DWORD settings
                var baseProfile = session.BaseProfile;
                var baseHandle = GetHandlePtr(baseProfile.Handle);
                if (sessionHandle != IntPtr.Zero && baseHandle != IntPtr.Zero)
                {
                    foreach (var id in GlobalExportSettingIds)
                    {
                        try
                        {
                            var rawVal = GetSettingRawNvApi(sessionHandle, baseHandle, id);
                            if (rawVal.HasValue)
                                globalDword[$"0x{id:X8}"] = rawVal.Value;
                        }
                        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.ExportProfiles] Global setting 0x{id:X8} unreadable: {ex.Message}"); }
                    }
                }

                // Read global ReBAR Size Limit (binary) using locked helper
                var rebarSize = GetGlobalReBarSizeLimitLocked();
                if (rebarSize != 0)
                    globalSettings["rebarSizeLimit"] = rebarSize;

                if (globalDword.Count > 0)
                    globalSettings["settings"] = globalDword;

                if (globalSettings.Count > 0)
                {
                    result["__global__"] = globalSettings;
                    CrashReporter.Log($"[DlssPresetService.ExportProfiles] Exported global profile: {globalDword.Count} DWORD settings");
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DlssPresetService.ExportProfiles] Global profile export failed: {ex.Message}");
            }
            return true;
        });

        CrashReporter.Log($"[DlssPresetService.ExportProfiles] Exported {result.Count} profiles with custom settings");

        // Export display colour settings (Output Colour Depth + Dynamic Range)
        try
        {
            var displays = NvColorService.GetDisplays();
            if (displays.Count > 0)
            {
                var colorExport = new Dictionary<string, object>();
                foreach (var display in displays)
                {
                    var colorData = NvColorService.GetColorData(display.DisplayId);
                    if (colorData != null)
                        colorExport[display.Name] = new { displayId = display.DisplayId, bpc = colorData.Bpc, dynamicRange = colorData.DynamicRange };
                }
                if (colorExport.Count > 0)
                {
                    result["__displayColor__"] = colorExport;
                    CrashReporter.Log($"[DlssPresetService.ExportProfiles] Exported colour data for {colorExport.Count} display(s)");
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.ExportProfiles] Display colour export failed: {ex.Message}");
        }

        return result;
    }

    /// <summary>Imports NVIDIA profile settings from a previously exported dictionary.</summary>
    public int ImportProfiles(Dictionary<string, object> data)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null) return 0;
        int importedCount = 0;
        bool hasReBarFeature = false;
        uint rebarFeatureVal = 0;
        bool hasReBarMode = false;
        uint rebarModeVal = 0;
        ulong rebarSizeVal = 0;
        bool globalImported = false;

        // Phase 1: global base profile DWORDs (under _sessionLock, save before releasing for elevated ReBAR helpers)
        if (data.TryGetValue("__global__", out var globalObj)
            && globalObj is System.Text.Json.JsonElement globalElem)
        {
            globalImported = WithSessionLock("ImportProfiles.Global", false, () =>
            {
                var session = _session;
                if (session == null) return false;
                try
                {
                    var baseProfile = session.BaseProfile;
                    var sessionHandle = GetHandlePtr(session.Handle);
                    var baseHandle = GetHandlePtr(baseProfile.Handle);

                    if (globalElem.TryGetProperty("settings", out var globalSettingsElem) && globalSettingsElem.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        foreach (var prop in globalSettingsElem.EnumerateObject())
                        {
                            if (uint.TryParse(prop.Name.Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out var settingId))
                            {
                                var value = prop.Value.GetUInt32();
                                if (settingId == REBAR_FEATURE_ID) { hasReBarFeature = true; rebarFeatureVal = value; continue; }
                                if (settingId == REBAR_EXPR_MODES_ID) { hasReBarMode = true; rebarModeVal = value; continue; }
                                // Always use raw API for base profile — NvAPIWrapper's SetSetting silently fails for many settings
                                bool written = false;
                                if (sessionHandle != IntPtr.Zero && baseHandle != IntPtr.Zero)
                                    written = SetSettingRawNvApi(sessionHandle, baseHandle, settingId, value, save: false);
                                if (!written)
                                {
                                    try { baseProfile.SetSetting(settingId, value); }
                                    catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.ImportProfiles] Global fallback write failed for 0x{settingId:X8}: {ex.Message}"); }
                                }
                            }
                        }
                    }

                    if (globalElem.TryGetProperty("rebarSizeLimit", out var rebarSizeElem))
                        rebarSizeVal = rebarSizeElem.GetUInt64();

                    session.Save();
                    CrashReporter.Log("[DlssPresetService.ImportProfiles] Restored global profile settings");
                    return true;
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[DlssPresetService.ImportProfiles] Global profile import failed — {ex.Message}");
                    return false;
                }
            });

            if (globalImported)
            {
                InvalidateGlobalSettingsCache();
                // Run elevated/reloading ReBAR helpers strictly outside _sessionLock
                if (hasReBarFeature && rebarFeatureVal != 0)
                {
                    SetGlobalReBarEnabled(true);
                    if (hasReBarMode && rebarModeVal != 0)
                    {
                        WithSessionLock("ImportProfiles.GlobalReBarMode", false, () =>
                        {
                            if (_session is not { } reloadedSession) return false;
                            var reloadedBase = reloadedSession.BaseProfile;
                            var reloadedSessionHandle = GetHandlePtr(reloadedSession.Handle);
                            var reloadedBaseHandle = GetHandlePtr(reloadedBase.Handle);
                            bool modeWritten = reloadedSessionHandle != IntPtr.Zero && reloadedBaseHandle != IntPtr.Zero
                                && SetSettingRawNvApi(reloadedSessionHandle, reloadedBaseHandle, REBAR_EXPR_MODES_ID, rebarModeVal, save: true);
                            if (!modeWritten)
                            {
                                try { reloadedBase.SetSetting(REBAR_EXPR_MODES_ID, rebarModeVal); reloadedSession.Save(); }
                                catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.ImportProfiles] Global ReBAR mode 0x{rebarModeVal:X8} write failed (may require elevation): {ex.Message}"); }
                            }
                            return true;
                        });
                    }
                }
                else if (hasReBarFeature)
                {
                    SetGlobalReBarEnabled(false);
                }
                if (rebarSizeVal != 0)
                    SetGlobalReBarSizeLimit(rebarSizeVal);
                importedCount++;
            }
        }

        // Phase 2: per-game profiles (under _sessionLock, single save)
        int gameImported = WithSessionLock("ImportProfiles.Games", 0, () =>
        {
            var session = _session;
            if (session == null || _cachedProfiles == null) return 0;
            int count = 0;

            foreach (var kvp in data)
            {
                try
                {
                    var profileName = kvp.Key;
                    if (IsSpecialProfileExportKey(profileName)) continue;
                    if (kvp.Value is not System.Text.Json.JsonElement elem) continue;

                    // Find or create profile (exact case first: NVIDIA ships some names twice, differing only in case)
                    var profile = ProfileByName(profileName);
                    if (profile == null)
                    {
                        // Create profile
                        profile = DriverSettingsProfile.CreateProfile(session, profileName, null);
                        _cachedProfiles.TryAdd(profileName, profile);
                        CrashReporter.Log($"[DlssPresetService.ImportProfiles] Created profile '{profileName}'");
                    }

                    // Register applications
                    if (elem.TryGetProperty("applications", out var appsElem) && appsElem.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        HashSet<string> existingApps;
                        try
                        {
                            existingApps = profile.Applications.Select(a => a.ApplicationName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        }
                        catch (Exception ex)
                        {
                            CrashReporter.Log($"[DlssPresetService.ImportProfiles] Failed to read existing apps on '{profileName}' — {ex.Message}");
                            existingApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        }
                        foreach (var appElem in appsElem.EnumerateArray())
                        {
                            var appName = appElem.GetString();
                            if (!string.IsNullOrEmpty(appName) && !existingApps.Contains(appName))
                            {
                                try
                                {
                                    ProfileApplication.CreateApplication(profile, appName, profileName, "", Array.Empty<string>(), false, "");
                                    CrashReporter.Log($"[DlssPresetService.ImportProfiles] Registered '{appName}' on '{profileName}'");
                                }
                                catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.ImportProfiles] Failed to register '{appName}' on '{profileName}' — {ex.Message}"); }
                            }
                        }
                    }

                    // Apply settings
                    if (elem.TryGetProperty("settings", out var settingsElem) && settingsElem.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        // RTX HDR IDs silently fail via NvAPIWrapper — always use raw NVAPI for them
                        var rawOnlyIds = new HashSet<uint>
                        {
                            RTX_HDR_ENABLE_ID,
                            RTX_HDR_PEAK_BRIGHTNESS_ID, RTX_HDR_MIDDLE_GREY_ID,
                            RTX_HDR_CONTRAST_ID, RTX_HDR_SATURATION_ID,
                            RTX_HDR_DEBANDING_ID,
                        };
                        var sHImport = GetHandlePtr(session.Handle);
                        var pHImport = GetHandlePtr(profile.Handle);

                        foreach (var prop in settingsElem.EnumerateObject())
                        {
                            if (uint.TryParse(prop.Name.Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out var settingId))
                            {
                                var value = prop.Value.GetUInt32();
                                try
                                {
                                    if (rawOnlyIds.Contains(settingId))
                                    {
                                        // Always use raw NVAPI — NvAPIWrapper silently ignores these newer IDs
                                        if (sHImport != IntPtr.Zero && pHImport != IntPtr.Zero)
                                            SetSettingRawNvApi(sHImport, pHImport, settingId, value, save: false);
                                    }
                                    else
                                    {
                                        profile.SetSetting(settingId, value);
                                    }
                                }
                                catch
                                {
                                    // Fallback to raw API for settings NvAPIWrapper doesn't know
                                    if (sHImport != IntPtr.Zero && pHImport != IntPtr.Zero)
                                        SetSettingRawNvApi(sHImport, pHImport, settingId, value, save: false);
                                }
                            }
                        }
                    }

                    count++;
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[DlssPresetService.ImportProfiles] Error importing '{kvp.Key}' — {ex.Message}");
                }
            }

            if (count > 0)
                session.Save();
            return count;
        });

        importedCount += gameImported;
        CrashReporter.Log($"[DlssPresetService.ImportProfiles] Imported {importedCount} profiles");

        // Restore display colour settings
        try
        {
            if (data.TryGetValue("__displayColor__", out var colorObj)
                && colorObj is System.Text.Json.JsonElement colorElem
                && colorElem.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var colorKvp in colorElem.EnumerateObject())
                {
                    try
                    {
                        if (colorKvp.Value.TryGetProperty("bpc", out var bpcElem)
                            && colorKvp.Value.TryGetProperty("dynamicRange", out var drElem)
                            && colorKvp.Value.TryGetProperty("displayId", out var idElem))
                        {
                            byte bpc = (byte)bpcElem.GetInt32();
                            byte dr  = (byte)drElem.GetInt32();
                            uint id  = idElem.GetUInt32();
                            bool ok  = NvColorService.SetColorData(id, bpc, dr);
                            CrashReporter.Log($"[DlssPresetService.ImportProfiles] Colour restore '{colorKvp.Name}' bpc={bpc} dr={dr} → {(ok ? "OK" : "FAIL")}");
                        }
                    }
                    catch (Exception ex)
                    {
                        CrashReporter.Log($"[DlssPresetService.ImportProfiles] Colour restore failed for '{colorKvp.Name}': {ex.Message}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.ImportProfiles] Display colour import failed: {ex.Message}");
        }

        return importedCount;
    }

}
