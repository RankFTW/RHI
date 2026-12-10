// DlssPresetService.RtxHdrFlags.cs -- RTX HDR "Driver Flags" (0x00432F84, Profile Inspector's name; RHI's "Debanding").
// A non-zero value makes the driver itself apply RTX HDR to the game ("Enabled via driver"), so RTX HDR works without
// the NVIDIA App (its overlay used to be required; tested Dec 2026). Values: 0x06 no debanding, 0x0A medium (RHI
// "Low"), 0x02 very high (RHI "High"), 0x03 + indicator, 0x23 + indicator + debug; 0 / not set = off.
// Writing or deleting this id needs admin (the other RTX HDR ids don't): in-process first, then one elevated
// PowerShell that writes it through raw NVAPI (UAC prompt), like SetLowLatencyElevated.

using System.Diagnostics;
using NvAPIWrapper.DRS;

namespace RenoDXCommander.Services;

public partial class DlssPresetService
{
    /// <summary>"Enabled via driver" without debanding: what turning RTX HDR on writes when the flag isn't set yet.</summary>
    public const uint RtxHdrDriverFlagsDefault = 0x06;

    /// <summary>Writes the RTX HDR Driver Flags; asks for admin rights (UAC) when RHI isn't elevated. Background thread.</summary>
    public bool SetRtxHdrDriverFlags(string gameName, string installPath, uint value)
    {
        if (SetRtxHdrRaw(gameName, installPath, RTX_HDR_DEBANDING_ID, value)) return true;
        if (VulkanLayerService.IsRunningAsAdmin()) return false;
        CrashReporter.Log($"[DlssPresetService.SetRtxHdrDriverFlags] In-process write failed for '{gameName}', trying elevated helper");
        return SetDwordsElevated(gameName, installPath, "SetRtxHdrDriverFlags", (RTX_HDR_DEBANDING_ID, value));
    }

    /// <summary>
    /// Turns the RTX HDR Driver Flags off: deletes the setting (admin), or, when RHI isn't elevated, writes 0 through
    /// the elevated helper (UAC). Nothing to do when it isn't set. Background thread.
    /// </summary>
    public bool ClearRtxHdrDriverFlags(string gameName, string installPath)
    {
        if (GetRtxHdrDebanding(gameName, installPath) == 0) return true;
        if (DeleteSettingRaw(gameName, installPath, RTX_HDR_DEBANDING_ID)) return true;
        if (SetRtxHdrRaw(gameName, installPath, RTX_HDR_DEBANDING_ID, 0)) return true;
        if (VulkanLayerService.IsRunningAsAdmin()) return false;
        CrashReporter.Log($"[DlssPresetService.ClearRtxHdrDriverFlags] In-process delete failed for '{gameName}', trying elevated helper");
        return SetDwordsElevated(gameName, installPath, "ClearRtxHdrDriverFlags", (RTX_HDR_DEBANDING_ID, 0u));
    }

    /// <summary>
    /// Writes DWORD settings to the game's profile from an elevated PowerShell through raw NVAPI (newer SetSetting
    /// 0x8A2CF5F5, legacy fallback). One UAC prompt; false when it was refused or a write / the save failed.
    /// Reloads RHI's session afterwards so reads see the new values.
    /// </summary>
    private bool SetDwordsElevated(string gameName, string installPath, string caller, params (uint Id, uint Value)[] settings)
    {
        string? profileName = null;
        if (_sessionLock.Wait(5_000))
        {
            try { profileName = FindProfile(gameName, installPath)?.Name; }
            catch (Exception ex) when (ex is InvalidOperationException or NvAPIWrapper.Native.Exceptions.NVIDIAApiException)
            {
                CrashReporter.Log($"[DlssPresetService.{caller}] Profile lookup failed — {ex.Message}");
            }
            finally { _sessionLock.Release(); }
        }
        if (string.IsNullOrEmpty(profileName))
        {
            CrashReporter.Log($"[DlssPresetService.{caller}] No NVIDIA profile for '{gameName}' — elevated write skipped");
            return false;
        }

        var stamp = Guid.NewGuid().ToString("N")[..8];
        var scriptPath = Path.Combine(Path.GetTempPath(), $"rhi_drs_set_{stamp}.ps1");
        var logPath = Path.Combine(Path.GetTempPath(), $"rhi_drs_set_{stamp}.txt");
        var writes = string.Join("\n", settings.Select(s => $"Set-DwordSetting $hSession $hProfile {s.Id} {s.Value}"));
        var script = $@"
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class NvApi {{
    [DllImport(""nvapi64.dll"", EntryPoint = ""nvapi_QueryInterface"", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr QueryInterface(uint id);
    public delegate int NvAPI_Initialize();
    public delegate int DRS_CreateSession(out IntPtr hSession);
    public delegate int DRS_LoadSettings(IntPtr hSession);
    public delegate int DRS_FindProfileByName(IntPtr hSession, [MarshalAs(UnmanagedType.LPWStr)] string profileName, out IntPtr hProfile);
    public delegate int DRS_SetSetting(IntPtr hSession, IntPtr hProfile, IntPtr pSetting, uint x, uint y);
    public delegate int DRS_SaveSettings(IntPtr hSession);
    public delegate int DRS_DestroySession(IntPtr hSession);
}}
'@ -Language CSharp
function Fn($id, $type) {{ [System.Runtime.InteropServices.Marshal]::GetDelegateForFunctionPointer([NvApi]::QueryInterface([uint32]$id), $type) }}
(Fn 0x0150E828 ([NvApi+NvAPI_Initialize])).Invoke() | Out-Null
$pSet = [NvApi]::QueryInterface([uint32]2318202357)
if ($pSet -eq [IntPtr]::Zero) {{ $pSet = [NvApi]::QueryInterface([uint32]0x577DD202) }}
$setDel = [System.Runtime.InteropServices.Marshal]::GetDelegateForFunctionPointer($pSet, [NvApi+DRS_SetSetting])
$hSession = [IntPtr]::Zero
(Fn 0x0694D52E ([NvApi+DRS_CreateSession])).Invoke([ref]$hSession) | Out-Null
(Fn 0x375DBD6B ([NvApi+DRS_LoadSettings])).Invoke($hSession) | Out-Null
$hProfile = [IntPtr]::Zero
$find = (Fn 0x7E4A9A0B ([NvApi+DRS_FindProfileByName])).Invoke($hSession, '{profileName.Replace("'", "''")}', [ref]$hProfile)
if ($find -ne 0) {{ Write-Host ""PROFILE_NOT_FOUND:$find""; exit 1 }}
function Set-DwordSetting($session, $profile, $settingId, $value) {{
    $size = 12320
    $ptr = [System.Runtime.InteropServices.Marshal]::AllocHGlobal($size)
    try {{
        [System.Runtime.InteropServices.Marshal]::Copy((New-Object byte[] $size), 0, $ptr, $size)
        [System.Runtime.InteropServices.Marshal]::WriteInt32($ptr, 0, ($size -bor (1 -shl 16)))
        [System.Runtime.InteropServices.Marshal]::WriteInt32($ptr, 4100, [int][uint32]$settingId)
        [System.Runtime.InteropServices.Marshal]::WriteInt32($ptr, 4104, 0)
        [System.Runtime.InteropServices.Marshal]::WriteInt32($ptr, 8220, [int][uint32]$value)
        $r = $setDel.Invoke($session, $profile, $ptr, [uint32]0, [uint32]0)
        Write-Host ""SetSetting $settingId=$value result=$r""
    }} finally {{ [System.Runtime.InteropServices.Marshal]::FreeHGlobal($ptr) }}
}}
{writes}
$save = (Fn 4240211476 ([NvApi+DRS_SaveSettings])).Invoke($hSession)
Write-Host ""SaveSettings result=$save""
(Fn 3671707640 ([NvApi+DRS_DestroySession])).Invoke($hSession) | Out-Null
";
        bool succeeded = false;
        try
        {
            File.WriteAllText(scriptPath, script);
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"& '{scriptPath}' *> '{logPath}'\"",
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var process = Process.Start(psi);
            if (process == null) return false;
            process.WaitForExit(20000);
            if (File.Exists(logPath))
            {
                var output = File.ReadAllText(logPath).Trim();
                CrashReporter.Log($"[DlssPresetService.{caller}] Elevated output: {output}");
                succeeded = output.Contains("SaveSettings result=0", StringComparison.Ordinal)
                    && System.Text.RegularExpressions.Regex.Matches(output, @"SetSetting \d+=\d+ result=0\b").Count == settings.Length;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DlssPresetService.{caller}] Elevated helper not run — {ex.Message}");
            return false;
        }
        finally
        {
            try { File.Delete(scriptPath); } catch (IOException) { /* temp file; a leftover is harmless */ }
            try { File.Delete(logPath); } catch (IOException) { /* temp file; a leftover is harmless */ }
        }

        SwapSession(DriverSettingsSession.CreateAndLoad());
        PopulateProfileCachesFromSession();
        CrashReporter.Log($"[DlssPresetService.{caller}] Elevated write {(succeeded ? "saved" : "FAILED")} for '{gameName}' (profile '{profileName}')");
        return succeeded;
    }
}
