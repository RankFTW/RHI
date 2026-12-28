// ColorProfileService.cs -- the colour profiles (ICC) Windows has for each monitor, and which one is in use, like
// Settings › System › Display › Colour profile. Used by Settings › Display › Monitors.
//
// Windows keeps two lists per monitor: ICMProfile (SDR) and ICMProfileAC (advanced colour: HDR or Auto Colour
// Management; Windows HDR Calibration profiles go here). The registry key is the monitor's driver key under
// ICM\ProfileAssociations\Display (HKCU when the monitor uses per-user profiles, else HKLM). mscms' ColorProfileGetDisplayList
// only returns the SDR list, so both lists are read from the registry. The profile in use is read and set with
// ColorProfileGetDisplayDefault / ColorProfileSetDisplayDefaultAssociation, which also tell the compositor.

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RenoDXCommander.Services;

public static partial class ColorProfileService
{
    /// <summary>The profiles Windows lists for a monitor in its current mode, and the one in use (file names).</summary>
    public sealed record MonitorProfiles(List<string> Profiles, string? Current, bool AdvancedColor);

    private const int WCS_PROFILE_MANAGEMENT_SCOPE_SYSTEM_WIDE = 0;
    private const int WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER = 1;
    private const int CPT_ICC = 0;
    private const int CPST_STANDARD_DISPLAY_COLOR_MODE = 7;
    private const int CPST_EXTENDED_DISPLAY_COLOR_MODE = 8;
    private const string AssocPath = @"Software\Microsoft\Windows NT\CurrentVersion\ICM\ProfileAssociations\Display\";

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    private static extern int ColorProfileGetDisplayUserScope(LUID targetAdapterID, uint sourceID, out int scope);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    private static extern int ColorProfileGetDisplayDefault(int scope, LUID targetAdapterID, uint sourceID,
        int profileType, int profileSubType, out IntPtr profileName);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    private static extern int ColorProfileSetDisplayDefaultAssociation(int scope, string profileName,
        int profileType, int profileSubType, LUID targetAdapterID, uint sourceID);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    /// <summary>The monitor's profiles for its current mode (HDR / ACM or SDR). Empty list when there are none or on failure.</summary>
    public static MonitorProfiles GetProfiles(HdrToggleService.MonitorTarget m, bool includeGenerated = false)
    {
        bool ac = m.AdvancedColor || m.HdrOn;
        var list = new List<string>();
        string? current = null;
        try
        {
            var luid = new LUID { LowPart = m.AdapterLow, HighPart = m.AdapterHigh };
            int scope = ColorProfileGetDisplayUserScope(luid, m.SourceId, out int s) == 0 ? s : WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER;

            string? driverKey = GetDriverKey(m.DevicePath);
            if (driverKey != null)
            {
                var root = scope == WCS_PROFILE_MANAGEMENT_SCOPE_SYSTEM_WIDE ? Registry.LocalMachine : Registry.CurrentUser;
                using var key = root.OpenSubKey(AssocPath + driverKey);
                if (key?.GetValue(ac ? "ICMProfileAC" : "ICMProfile") is string[] names)
                    foreach (var n in names)
                        if (!string.IsNullOrWhiteSpace(n) && !list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n.Trim());
            }

            int hr = ColorProfileGetDisplayDefault(scope, luid, m.SourceId, CPT_ICC,
                ac ? CPST_EXTENDED_DISPLAY_COLOR_MODE : CPST_STANDARD_DISPLAY_COLOR_MODE, out IntPtr p);
            if (hr == 0 && p != IntPtr.Zero)
            {
                current = Marshal.PtrToStringUni(p);
                LocalFree(p);
            }
            // Windows uses the last profile in the list when it doesn't report one
            if (string.IsNullOrEmpty(current) && list.Count > 0) current = list[^1];
            if (!string.IsNullOrEmpty(current) && !list.Contains(current, StringComparer.OrdinalIgnoreCase)) list.Add(current);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or System.Security.SecurityException
                                       or UnauthorizedAccessException or IOException)
        {
            CrashReporter.Log($"[ColorProfileService.GetProfiles] '{m.Name}' failed — {ex.Message}");
        }
        if (!includeGenerated)
        {
            list.RemoveAll(Generated);
            if (current != null && Generated(current)) current = GammaService.Original(m.DevicePath);
        }
        return new MonitorProfiles(list, current, ac);
    }

    /// <summary>Makes <paramref name="profile"/> the monitor's colour profile for its current mode. True when Windows accepted it.</summary>
    public static bool SetProfile(HdrToggleService.MonitorTarget m, string profile)
    {
        try
        {
            bool ac = m.AdvancedColor || m.HdrOn;
            var luid = new LUID { LowPart = m.AdapterLow, HighPart = m.AdapterHigh };
            int scope = ColorProfileGetDisplayUserScope(luid, m.SourceId, out int s) == 0 ? s : WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER;
            int hr = ColorProfileSetDisplayDefaultAssociation(scope, profile, CPT_ICC,
                ac ? CPST_EXTENDED_DISPLAY_COLOR_MODE : CPST_STANDARD_DISPLAY_COLOR_MODE, luid, m.SourceId);
            CrashReporter.Log($"[ColorProfileService.SetProfile] '{m.Name}' ({(ac ? "advanced colour" : "SDR")}, scope {scope}) → '{profile}' hr=0x{hr:X8}");
            return hr == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            CrashReporter.Log($"[ColorProfileService.SetProfile] '{m.Name}' failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// The monitor's driver key ("{4d36e96e-...}\0003") from its device path
    /// (\\?\DISPLAY#CND3DE2#5&amp;bdeebb&amp;1&amp;UID4355#{e6f07b5f-...}). Null when it can't be found.
    /// </summary>
    private static string? GetDriverKey(string devicePath)
    {
        if (string.IsNullOrEmpty(devicePath)) return null;
        string id = devicePath.StartsWith(@"\\?\", StringComparison.Ordinal) ? devicePath[4..] : devicePath;
        int guid = id.LastIndexOf("#{", StringComparison.Ordinal);
        if (guid > 0) id = id[..guid];
        id = id.Replace('#', '\\');
        if (id.Contains("..", StringComparison.Ordinal)) return null;
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + id);
        var driver = key?.GetValue("Driver") as string;
        return string.IsNullOrEmpty(driver) ? null : driver;
    }
}
