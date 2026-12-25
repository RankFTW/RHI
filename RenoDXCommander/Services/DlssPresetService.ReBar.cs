using System.Diagnostics;
using System.Runtime.InteropServices;
using NvAPIWrapper;
using NvAPIWrapper.DRS;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class DlssPresetService
{
    // ── Get render scale ──────────────────────────────────────────────────────

    /// <summary>Returns the current SR render scale percentage (0 = Off/Default, 33-100 = active).</summary>
    public uint GetSrRenderScale(string gameName, string installPath)
    {
        var mode = GetPreset(gameName, installPath, NGX_DLSS_SR_RENDER_SCALE_ID);
        if (mode != RENDER_SCALE_CUSTOM) return 0;
        return GetPreset(gameName, installPath, NGX_DLSS_SR_RENDER_SCALE_CUSTOM_ID);
    }

    /// <summary>Returns the current RR render scale percentage (0 = Off/Default, 33-100 = active).</summary>
    public uint GetRrRenderScale(string gameName, string installPath)
    {
        var mode = GetPreset(gameName, installPath, NGX_DLSS_RR_RENDER_SCALE_ID);
        if (mode != RENDER_SCALE_CUSTOM) return 0;
        return GetPreset(gameName, installPath, NGX_DLSS_RR_RENDER_SCALE_CUSTOM_ID);
    }

    // ── Set render scale ──────────────────────────────────────────────────────

    /// <summary>Sets the SR render scale. 0 = reset to Default (delete from profile). 33-100 = set custom percentage.</summary>
    public bool SetSrRenderScale(string gameName, string installPath, uint percentage)
    {
        if (percentage == 0)
        {
            DeletePreset(gameName, installPath, NGX_DLSS_SR_RENDER_SCALE_ID);
            DeletePreset(gameName, installPath, NGX_DLSS_SR_RENDER_SCALE_CUSTOM_ID);
            return true;
        }
        SetPreset(gameName, installPath, NGX_DLSS_SR_RENDER_SCALE_ID, RENDER_SCALE_CUSTOM);
        return SetPreset(gameName, installPath, NGX_DLSS_SR_RENDER_SCALE_CUSTOM_ID, percentage);
    }

    /// <summary>Sets the RR render scale. 0 = reset to Default (delete from profile). 33-100 = set custom percentage.</summary>
    public bool SetRrRenderScale(string gameName, string installPath, uint percentage)
    {
        if (percentage == 0)
        {
            DeletePreset(gameName, installPath, NGX_DLSS_RR_RENDER_SCALE_ID);
            DeletePreset(gameName, installPath, NGX_DLSS_RR_RENDER_SCALE_CUSTOM_ID);
            return true;
        }
        SetPreset(gameName, installPath, NGX_DLSS_RR_RENDER_SCALE_ID, RENDER_SCALE_CUSTOM);
        return SetPreset(gameName, installPath, NGX_DLSS_RR_RENDER_SCALE_CUSTOM_ID, percentage);
    }

    // ── ReBAR (Resizable BAR) ─────────────────────────────────────────────────

    private const uint REBAR_ENABLE_ID    = 0x000BFA21;  // 0=Off, 1=Auto (default), 2=On
    private const uint REBAR_FEATURE_ID   = 0x000F00BA;
    private const uint REBAR_EXPR_MODES_ID = 0x00C09D09;
    private const uint REBAR_SIZE_LIMIT_ID = 0x000F00FF;

    /// <summary>ReBAR mode options. Standard = Mode 0, Optimized = Mode 2.</summary>
    public static readonly (string Name, uint Value)[] ReBarModes =
    [
        (N("Standard"), 0x00000000),
        (N("Optimized"), 0x00000002),
    ];

    /// <summary>ReBAR size limit options. Value is the size in bytes as a 64-bit integer.</summary>
    public static readonly (string Name, ulong Value)[] ReBarSizeLimits =
    [
        ("512MB", 0x0000000020000000),
        (N("1GB (Default)"), 0x0000000040000000),
        ("1.5GB", 0x0000000060000000),
        ("2GB", 0x0000000080000000),
        ("4GB", 0x0000000100000000),
    ];

    /// <summary>Returns the ReBAR Expr Mode value (0 = Standard, 2 = Optimized).</summary>
    public uint GetReBarMode(string gameName, string installPath)
        => GetPreset(gameName, installPath, REBAR_EXPR_MODES_ID);

    /// <summary>
    /// Returns the ReBAR Enable mode for a game profile (0x000BFA21).
    /// 0 = Off, 1 = Auto (driver default), 2 = On. Returns 1 (Auto) if not set in profile.
    /// </summary>
    public uint GetReBarEnableMode(string gameName, string installPath)
        => WithSessionLock("GetReBarEnableMode", 1u, () =>
        {
            var session = _session!;
            try
            {
                var profile = FindProfile(gameName, installPath);
                if (profile == null) return 1u;
                var sessionHandle = GetHandlePtr(session.Handle);
                var profileHandle = GetHandlePtr(profile.Handle);
                if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                {
                    var raw = GetSettingRawNvApi(sessionHandle, profileHandle, REBAR_ENABLE_ID);
                    // null = not in profile = Auto; 0 = Off, 1 = Auto explicit, 2 = On
                    if (raw.HasValue) return raw.Value;
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.GetReBarEnableMode] Read failed for '{gameName}', using Auto — {ex.Message}"); }
            return 1u; // Not set = Auto
        });

    /// <summary>
    /// Sets the ReBAR Enable mode for a game profile (0x000BFA21).
    /// 0 = Off, 1 = Auto (driver default), 2 = On.
    /// Also syncs REBAR_FEATURE_ID for backwards compatibility.
    /// </summary>
    public bool SetReBarEnableMode(string gameName, string installPath, uint mode)
    {
        CrashReporter.Log($"[DlssPresetService.SetReBarEnableMode] gameName='{gameName}', mode={mode}");
        // Write the new Enable ID via raw NVAPI — non-deletable, always write explicit value.
        // Off=0, Auto=1, On=2
        var ok = SetRtxHdrRaw(gameName, installPath, REBAR_ENABLE_ID, mode);
        // Sync legacy REBAR_FEATURE_ID: On=1, Off=0, Auto=delete (let driver decide)
        try
        {
            if (mode is 0 or 1) // Auto or Off — remove legacy override entirely under _sessionLock
            {
                WithSessionLock("SetReBarEnableMode", false, () =>
                {
                    var session = _session!;
                    var profile = FindProfile(gameName, installPath);
                    if (profile != null)
                    {
                        try { profile.DeleteSetting(REBAR_FEATURE_ID); profile.DeleteSetting(REBAR_EXPR_MODES_ID); profile.DeleteSetting(REBAR_SIZE_LIMIT_ID); session.Save(); }
                        catch (Exception) { /* DeleteSetting throws when the setting isn't in the profile; nothing to remove */ }
                    }
                    return true;
                });
            }
            else // On
                SetReBarEnabled(gameName, installPath, true, 2u);
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.SetReBarEnableMode] Legacy ReBAR setting sync failed for '{gameName}' — {ex.Message}"); }
        return ok;
    }

    /// <summary>
    /// Returns the global (base profile) ReBAR Enable mode (0x000BFA21).
    /// 0 = Off, 1 = Auto, 2 = On. Returns 1 if not set.
    /// </summary>
    public uint GetGlobalReBarEnableMode()
        => WithSessionLock("GetGlobalReBarEnableMode", 1u, GetGlobalReBarEnableModeLocked);

    private uint GetGlobalReBarEnableModeLocked()
    {
        var session = _session;
        if (session == null) return 1;
        try
        {
            var sessionHandle = GetHandlePtr(session.Handle);
            var profileHandle = GetHandlePtr(session.BaseProfile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                var raw = GetSettingRawNvApi(sessionHandle, profileHandle, REBAR_ENABLE_ID);
                CrashReporter.Log($"[DlssPresetService.GetGlobalReBarEnableMode] raw={raw?.ToString() ?? "null (not in profile → Auto)"}");
                if (raw.HasValue) return raw.Value;
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.GetGlobalReBarEnableMode] Read failed, using Auto — {ex.Message}"); }
        return 1; // Not set = Auto
    }

    /// <summary>
    /// Sets the global (base profile) ReBAR Enable mode (0x000BFA21) via raw NVAPI.
    /// Also syncs REBAR_FEATURE_ID on the base profile via PS helper (requires elevation).
    /// </summary>
    public bool SetGlobalReBarEnableMode(uint mode)
    {
        if (!_isSupported || _session == null) return false;
        try
        {
            // Write 0x000BFA21 directly via raw NVAPI under _sessionLock, then release before UAC helper.
            // Off=0, Auto=1 (driver default), On=2
            bool enableSaved = WithSessionLock("SetGlobalReBarEnableMode", false, () =>
            {
                var session = _session!;
                var sessionHandle = GetHandlePtr(session.Handle);
                var baseHandle = GetHandlePtr(session.BaseProfile.Handle);
                return sessionHandle != IntPtr.Zero && baseHandle != IntPtr.Zero
                    && SetSettingRawNvApi(sessionHandle, baseHandle, REBAR_ENABLE_ID, mode);
            });

            // Sync legacy REBAR_FEATURE_ID + REBAR_EXPR_MODES_ID + REBAR_SIZE_LIMIT_ID via PS helper
            // (base profile writes for these require elevation on most systems)
            string featureBlock = mode == 2
                ? "$base.SetSetting([uint32]0x000F00BA, [uint32]1)"
                : "try { $base.DeleteSetting([uint32]0x000F00BA) } catch {}";
            string exprBlock = mode == 2
                ? "$base.SetSetting([uint32]0x00C09D09, [uint32]0)"
                : "try { $base.DeleteSetting([uint32]0x00C09D09) } catch {}";
            var nvApi = ElevatedScript.Quote(AppPaths.InExeDir("NvAPIWrapper.dll"));
            bool helperSaved = ElevatedScript.Run($@"
Add-Type -Path {nvApi}
[NvAPIWrapper.NVIDIA]::Initialize()
$session = [NvAPIWrapper.DRS.DriverSettingsSession]::CreateAndLoad()
$base = $session.BaseProfile
{featureBlock}
{exprBlock}
$session.Save()
", "DlssPresetService.SetGlobalReBarEnableMode");
            // Reload session under _sessionLock
            ReloadSession();
            CrashReporter.Log($"[DlssPresetService.SetGlobalReBarEnableMode] mode={mode}: enable {(enableSaved ? "saved" : "FAILED")}, legacy settings {(helperSaved ? "saved" : "FAILED")}");
            return enableSaved && helperSaved;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetGlobalReBarEnableMode] Error — {ex.Message}");
            return false;
        }
    }

    /// <summary>Returns the ReBAR Size Limit in bytes (0 = not set / use driver default).</summary>
    public ulong GetReBarSizeLimit(string gameName, string installPath)
    {
        if (_cachedProfiles == null) return 0;
        return WithSessionLock("GetReBarSizeLimit", 0UL, () => GetReBarSizeLimitLocked(gameName, installPath));
    }

    private ulong GetReBarSizeLimitLocked(string gameName, string installPath)
    {
        var session = _session;
        if (session == null || _cachedProfiles == null)
            return 0;

        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null) { CrashReporter.Log($"[DlssPresetService.GetReBarSizeLimit] No profile for '{gameName}'"); return 0; }

            // Try raw NVAPI first — handles BINARY type correctly on all drivers
            try
            {
                EnsureNativeFunctions();
                if (_nativeGetSettingPtr != null)
                {
                    const int STRUCT_SIZE = 12320;
                    var ptr = Marshal.AllocHGlobal(STRUCT_SIZE);
                    try
                    {
                        unsafe { new Span<byte>((void*)ptr, STRUCT_SIZE).Clear(); }
                        Marshal.WriteInt32(ptr, 0, STRUCT_SIZE | (1 << 16));

                        uint extraParam = 0;
                        var sessionH = GetHandlePtr(session.Handle);
                        var profileH = GetHandlePtr(profile.Handle);

                        if (sessionH != IntPtr.Zero && profileH != IntPtr.Zero)
                        {
                            int result = _nativeGetSettingPtr(sessionH, profileH, REBAR_SIZE_LIMIT_ID, ptr, ref extraParam);
                            if (result == 0)
                            {
                                // Check setting type: offset 4104 (0=DWORD, 1=BINARY)
                                var settingType = Marshal.ReadInt32(ptr, 4104);
                                if (settingType == 1) // BINARY — length at 8216, data at 8220
                                {
                                    var binLen = Marshal.ReadInt32(ptr, 8216);
                                    if (binLen >= 8)
                                    {
                                        var val = (ulong)Marshal.ReadInt64(ptr, 8220);
                                        return val;
                                    }
                                }
                                else if (settingType == 4) // QWORD — 64-bit integer directly at 8220
                                {
                                    var val = (ulong)Marshal.ReadInt64(ptr, 8220);
                                    return val;
                                }
                                else // DWORD
                                {
                                    var dword = (uint)Marshal.ReadInt32(ptr, 8220);
                                    if (dword != 0) return dword;
                                }
                            }
                            // result != 0 means setting not found on this profile
                        }
                    }
                    finally { Marshal.FreeHGlobal(ptr); }
                }
            }
            catch (Exception rawEx)
            {
                CrashReporter.Log($"[DlssPresetService.GetReBarSizeLimit] Raw read failed for '{gameName}' — {rawEx.Message}");
            }

            // Fallback: try NvAPIWrapper (works on older drivers)
            try
            {
                var setting = profile.GetSetting(REBAR_SIZE_LIMIT_ID);
                if (setting != null)
                {
                    if (setting.CurrentValue is byte[] bytes && bytes.Length >= 8)
                        return BitConverter.ToUInt64(bytes, 0);
                    if (setting.CurrentValue is uint dwordVal && dwordVal != 0)
                        return dwordVal;
                }
            }
            catch { /* NvAPIWrapper can't handle BINARY on newer drivers */ }

            return 0;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetReBarSizeLimit] Error for '{gameName}' — {ex.Message}");
            return 0;
        }
    }

    /// <summary>Enables or disables ReBAR for a game. When enabling, also sets Mode to the specified value.</summary>
    public bool SetReBarEnabled(string gameName, string installPath, bool enabled, uint mode = 0x00000000)
    {
        CrashReporter.Log($"[DlssPresetService.SetReBarEnabled] gameName='{gameName}', enabled={enabled}, mode=0x{mode:X8}");
        if (!_isSupported || _session == null || _cachedProfiles == null)
            return false;

        bool needsElevation = false;
        bool ok = WithSessionLock("SetReBarEnabled", false, () =>
        {
            var session = _session;
            if (session == null || _cachedProfiles == null) return false;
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

                uint featureVal = enabled ? 1u : 0u;

                // Set Feature flag, Expr Modes, and Size Limit (default 1GB)
                profile.SetSetting(REBAR_FEATURE_ID, featureVal);
                if (enabled)
                {
                    profile.SetSetting(REBAR_EXPR_MODES_ID, mode);
                    // Also set Size Limit to 1GB default if not already set
                    var existingSize = GetReBarSizeLimitLocked(gameName, installPath);
                    if (existingSize == 0)
                    {
                        var sH2 = GetHandlePtr(session.Handle);
                        var pH2 = GetHandlePtr(profile.Handle);
                        if (sH2 != IntPtr.Zero && pH2 != IntPtr.Zero)
                            SetQwordSettingRawNvApi(sH2, pH2, REBAR_SIZE_LIMIT_ID, 0x0000000040000000UL);
                    }
                }
                else
                {
                    profile.SetSetting(REBAR_EXPR_MODES_ID, 0u);
                }
                session.Save();

                CrashReporter.Log($"[DlssPresetService.SetReBarEnabled] Set ReBAR Feature=0x{featureVal:X8}, Mode=0x{mode:X8} for '{gameName}'");
                return true;
            }
            catch (Exception ex)
            {
                if (ex.Message.Contains("INVALID_USER_PRIVILEGE"))
                {
                    needsElevation = true;
                    return false;
                }
                CrashReporter.Log($"[DlssPresetService.SetReBarEnabled] Error for '{gameName}' — {ex.Message}");
                return false;
            }
        });

        if (needsElevation)
        {
            // Requires elevation — run helper strictly outside _sessionLock
            CrashReporter.Log($"[DlssPresetService.SetReBarEnabled] Requires elevation, launching elevated helper...");
            return SetReBarElevated(gameName, installPath, enabled, mode);
        }
        return ok;
    }

    /// <summary>Sets ReBAR via an elevated process that re-invokes NVAPI with admin rights.</summary>
    private bool SetReBarElevated(string gameName, string installPath, bool enabled, uint mode)
    {
        try
        {
            // Resolve the actual NVIDIA profile name under _sessionLock, then release before UAC helper
            var profileName = WithSessionLock("SetReBarElevated.Lookup", gameName,
                () => FindProfile(gameName, installPath)?.Name ?? gameName);

            // Build command: use PowerShell to load NVAPI and set the settings with admin
            var featureVal = enabled ? 1u : 0u;
            var modeVal = enabled ? mode : 0u;

            bool saved = ElevatedScript.Run(BuildReBarScript(AppPaths.InExeDir("NvAPIWrapper.dll"), profileName, featureVal, modeVal),
                "DlssPresetService.SetReBarElevated");

            // Reload session and set default Size Limit under _sessionLock
            WithSessionLock("SetReBarElevated.Reload", false, () =>
            {
                ReloadSessionLocked();
                var session = _session;
                if (saved && enabled && session != null)
                {
                    var existingSize = GetReBarSizeLimitLocked(gameName, installPath);
                    if (existingSize == 0)
                    {
                        var freshProfile = FindProfile(gameName, installPath);
                        if (freshProfile != null)
                        {
                            var sH3 = GetHandlePtr(session.Handle);
                            var pH3 = GetHandlePtr(freshProfile.Handle);
                            if (sH3 != IntPtr.Zero && pH3 != IntPtr.Zero)
                                SetQwordSettingRawNvApi(sH3, pH3, REBAR_SIZE_LIMIT_ID, 0x0000000040000000UL);
                        }
                    }
                }
                return true;
            });

            CrashReporter.Log($"[DlssPresetService.SetReBarElevated] '{gameName}' (profile '{profileName}'): {(saved ? "saved" : "FAILED")}");
            return saved;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetReBarElevated] Failed — {ex.Message}");
            return false;
        }
    }

    internal static string BuildReBarScript(string nvApiPath, string profileName, uint featureVal, uint modeVal) => $@"
Add-Type -Path {ElevatedScript.Quote(nvApiPath)}
[NvAPIWrapper.NVIDIA]::Initialize()
$session = [NvAPIWrapper.DRS.DriverSettingsSession]::CreateAndLoad()
$profile = $null
foreach ($p in $session.Profiles) {{
if ($p.Name -eq {ElevatedScript.Quote(profileName)}) {{ $profile = $p; break }}
}}
if ($null -eq $profile) {{ exit {ElevatedScript.ProfileNotFound} }}
$profile.SetSetting([uint32]0x000F00BA, [uint32]{featureVal})
$profile.SetSetting([uint32]0x00C09D09, [uint32]{modeVal})
$session.Save()
";

    /// <summary>Sets the ReBAR Expr Mode (0 = Standard, 2 = Optimized). Only meaningful when ReBAR is enabled.</summary>
    public bool SetReBarMode(string gameName, string installPath, uint mode)
    {
        var result = SetPreset(gameName, installPath, REBAR_EXPR_MODES_ID, mode);
        if (!result)
        {
            // Likely privilege error — try elevated
            CrashReporter.Log($"[DlssPresetService.SetReBarMode] Direct set failed, trying elevated for '{gameName}'");
            return SetReBarElevated(gameName, installPath, true, mode);
        }
        return result;
    }

    /// <summary>Sets the ReBAR Size Limit. Pass 0 to clear (revert to driver default). Value is size in bytes.</summary>
    public bool SetReBarSizeLimit(string gameName, string installPath, ulong sizeBytes)
    {
        if (_cachedProfiles == null) return false;
        return WithSessionLock("SetReBarSizeLimit", false, () =>
        {
            var session = _session;
            if (session == null || _cachedProfiles == null) return false;
            var profile = FindProfile(gameName, installPath);
            if (profile == null)
            {
                if (!AutoCreateProfiles) return false;
                profile = CreateProfileForGame(gameName, installPath);
                if (profile == null) return false;
            }

            // ReBAR Size Limit is stored as QWORD (type 4 / DRS_DWORD64) by the driver.
            // NvAPIWrapper encodes it as Binary (type 1) which writes garbage — use raw NVAPI QWORD write.
            CrashReporter.Log($"[DlssPresetService.SetReBarSizeLimit] Writing 0x{sizeBytes:X16} for '{gameName}' via QWORD raw NVAPI");
            var sessionH = GetHandlePtr(session.Handle);
            var profileH = GetHandlePtr(profile.Handle);
            if (sessionH == IntPtr.Zero || profileH == IntPtr.Zero)
            {
                CrashReporter.Log($"[DlssPresetService.SetReBarSizeLimit] Failed to get handles for '{gameName}'");
                return false;
            }
            return SetQwordSettingRawNvApi(sessionH, profileH, REBAR_SIZE_LIMIT_ID, sizeBytes);
        });
    }

}
