using System.Runtime.InteropServices;
using NvAPIWrapper;
using NvAPIWrapper.DRS;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public partial class DlssPresetService
{
    /// <summary>
    /// Global/base-profile settings removed by <see cref="ResetGlobalProfile"/>.
    /// Excludes <c>SHADER_PRECOMPILE_ID</c>, which is explicitly reset to <c>0x01</c> (Low).
    /// </summary>
    internal static readonly uint[] GlobalResetSettingIds =
    [
        .. DlssOverrideSettingIds,      // global overrides from the NVIDIA App (incl. DMFG)
        SHADER_CACHE_SIZE_ID,           // 0x00AC8497
        GSYNC_APP_MODE_ID,              // 0x1194F158
        GSYNC_GLOBAL_MODE_ID,           // 0x1094F1F7
        GSYNC_GLOBAL_FEATURE_ID,        // 0x1094F157
        GSYNC_REQUESTED_STATE_ID,       // 0x10A879AC
        GSYNC_STATE_ID,                 // 0x10A879CF
        GSYNC_INDICATOR_ID,             // 0x10029538
        PREFERRED_REFRESH_RATE_ID,      // 0x0064B541
        FPS_LIMITER_V3_ID,              // 0x10835002
        BACKGROUND_FPS_LIMITER_ID,      // 0x10835005
        VSYNC_MODE_ID,                  // 0x00A879CF
        POWER_MANAGEMENT_MODE_ID,       // 0x1057EB71
        REBAR_ENABLE_ID,                // 0x000BFA21
        REBAR_FEATURE_ID,               // 0x000F00BA
        REBAR_EXPR_MODES_ID,            // 0x00C09D09
        REBAR_SIZE_LIMIT_ID,            // 0x000F00FF
        VULKAN_PRESENT_METHOD_ID,       // 0x20D690F8
        VULKAN_PRESENT_FLAGS_ID,        // 0x20324987
    ];

    /// <summary>
    /// Restores a game's NVIDIA driver profile to factory defaults.
    /// All user-modified settings are removed; the profile and its applications are kept. Reloads the session afterward to update cached profiles.
    /// </summary>
    /// <returns>True if restore succeeded, false on failure or if no profile found.</returns>
    public bool RestoreProfileDefaults(string gameName, string installPath)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null)
            return false;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.RestoreProfileDefaults] Lock timeout for '{gameName}' — NVAPI may be hung.");
            return false;
        }
        try
        {
            if (_session == null || _cachedProfiles == null) return false;
            var profile = FindProfile(gameName, installPath);
            if (profile == null)
            {
                CrashReporter.Log($"[DlssPresetService.RestoreProfileDefaults] No profile found for '{gameName}'");
                return false;
            }

            EnsureNativeFunctions();

            var sessionHandle = GetHandlePtr(_session.Handle);
            var profileHandle = GetHandlePtr(profile.Handle);

            if (sessionHandle == IntPtr.Zero || profileHandle == IntPtr.Zero)
            {
                CrashReporter.Log("[DlssPresetService.RestoreProfileDefaults] Could not resolve handles");
                return false;
            }

            // Delete the settings one by one: keeps the profile and the exes registered in it, removes the overrides
            try
            {
                var settingsToDelete = new List<uint>();
                try
                {
                    foreach (var setting in profile.Settings)
                    {
                        settingsToDelete.Add(setting.SettingId);
                    }
                }
                catch (Exception enumEx)
                {
                    CrashReporter.Log($"[DlssPresetService.RestoreProfileDefaults] Settings enumeration failed (binary settings?) — {enumEx.Message}");
                    // If enumeration fails, delete all our managed setting IDs as a best effort
                    settingsToDelete.AddRange(ManagedSettingIds);
                    settingsToDelete.AddRange(DlssOverrideSettingIds);
                    settingsToDelete.Add(REBAR_SIZE_LIMIT_ID);
                }

                int deleted = 0;
                foreach (var settingId in settingsToDelete)
                {
                    try { profile.DeleteSetting(settingId); deleted++; } catch (Exception) { /* DeleteSetting throws when the setting isn't in the profile; nothing to reset */ }
                }

                // Settings the driver hides aren't enumerated and NvAPIWrapper can't delete them (Smooth Motion, ULL,
                // 0x00634291). Delete them raw; writing 0 instead would stop the game following the global profile.
                foreach (var settingId in ManagedSettingIds.Union(DlssOverrideSettingIds))
                {
                    if (GetOwnSettingRawNvApi(sessionHandle, profileHandle, settingId) == null) continue;
                    if (DeleteSettingRawNvApi(sessionHandle, profileHandle, settingId, save: false)) deleted++;
                }

                // ReBAR Size Limit (0x000F00FF) is BINARY/QWORD, so don't gate it behind DWORD-only GetOwnSettingRawNvApi
                if (DeleteSettingRawNvApi(sessionHandle, profileHandle, REBAR_SIZE_LIMIT_ID, save: false))
                    deleted++;

                _session.Save();
                ReloadSessionLocked();
                CrashReporter.Log($"[DlssPresetService.RestoreProfileDefaults] Deleted {deleted} settings for '{gameName}'");
                return true;
            }
            catch (Exception delEx)
            {
                CrashReporter.Log($"[DlssPresetService.RestoreProfileDefaults] Setting deletion failed — {delEx.Message}");
            }

            return false;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.RestoreProfileDefaults] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// Resets ALL per-game NVIDIA profiles to factory defaults AND clears global base profile overrides.
    /// Iterates all games in RHI and calls RestoreProfileDefaults on each, then resets the base profile.
    /// Returns the count of profiles successfully reset.
    /// </summary>
    public int ResetAllProfiles(IEnumerable<(string GameName, string InstallPath)> games)
    {
        if (!_isSupported || _session == null) return 0;
        int count = 0;
        foreach (var (gameName, installPath) in games)
        {
            try
            {
                if (RestoreProfileDefaults(gameName, installPath))
                    count++;
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DlssPresetService.ResetAllProfiles] Failed for '{gameName}' — {ex.Message}");
            }
        }

        ResetGlobalProfile();
        return count;
    }

    /// <summary>
    /// Resets the global/base NVIDIA profile settings to factory defaults.
    /// Clears Shader Cache, G-Sync, Refresh Rate, ReBAR, DLSS overrides from the base profile.
    /// </summary>
    public void ResetGlobalProfile()
    {
        if (!_isSupported || _session == null) return;
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log("[DlssPresetService.ResetGlobalProfile] Lock timeout — NVAPI may be hung.");
            return;
        }
        try
        {
            if (_session == null) return;
            var baseProfile = _session.BaseProfile;
            // Delete all known managed global settings from the base profile
            int globalDeleted = 0;
            foreach (var id in GlobalResetSettingIds)
            {
                try { baseProfile.DeleteSetting(id); globalDeleted++; }
                catch (Exception)
                {
                    // Not in the base profile (nothing to reset), or hidden from NvAPIWrapper
                    if (!IsNotSetOnProfile(baseProfile, id) && DeleteHiddenSetting(baseProfile, id)) globalDeleted++;
                }
            }

            // Shader Pre-Compile needs raw API (DeleteSetting can't reach it on the base profile)
            // Write the default value (0x01 = Low) explicitly
            var sessionHandle = GetHandlePtr(_session.Handle);
            var baseHandle = GetHandlePtr(baseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && baseHandle != IntPtr.Zero)
            {
                SetSettingRawNvApi(sessionHandle, baseHandle, SHADER_PRECOMPILE_ID, 0x00000001, save: false); // Low (default)
            }

            _session.Save();
            ReloadSessionLocked();
            CrashReporter.Log($"[DlssPresetService.ResetGlobalProfile] Cleared {globalDeleted} global base profile settings + reset Shader Pre-Compile");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.ResetGlobalProfile] Global profile reset failed — {ex.Message}");
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>Reloads the DRS session and profile caches. Caller must already hold <c>_sessionLock</c>.</summary>
    private void ReloadSessionLocked()
    {
        try
        {
            SwapSession(DriverSettingsSession.CreateAndLoad());
            InvalidateGlobalSettingsCache();
            PopulateProfileCachesFromSession();
        }
        catch (Exception reloadEx)
        {
            CrashReporter.Log($"[DlssPresetService.ReloadSessionLocked] Session reload failed — {reloadEx.Message}");
        }
    }

    private void ReloadSession()
    {
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log("[DlssPresetService.ReloadSession] Lock timeout — NVAPI may be hung. Skipping reload.");
            return;
        }
        try
        {
            ReloadSessionLocked();
        }
        finally
        {
            _sessionLock.Release();
        }
    }

}
