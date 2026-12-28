using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Monitor = RenoDXCommander.Services.HdrToggleService.MonitorTarget;

namespace RenoDXCommander.Services;

public static partial class ColorProfileService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WhiteLevel
    {
        public uint Type, Size;
        public LUID Adapter;
        public uint Id, Level;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WhiteRequest
    {
        public WhiteLevel HeaderAndLevel;
        public uint Final;
    }

    [DllImport("user32.dll")]
    private static extern int DisplayConfigSetDeviceInfo(ref WhiteRequest request);

    [StructLayout(LayoutKind.Sequential)]
    private struct MhcCapabilities { public uint Size, Supported, Samples, Rows, Columns; }

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref WhiteLevel request);

    [DllImport("mscms.dll")]
    private static extern int ColorProfileGetDeviceCapabilities(int scope, LUID adapter, uint source, int type, ref MhcCapabilities caps);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ColorProfileAddDisplayAssociation(int scope, string profile, LUID adapter, uint source, bool makeDefault, bool advanced);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ColorProfileRemoveDisplayAssociation(int scope, string profile, LUID adapter, uint source, bool advanced);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool InstallColorProfileW(string? machine, string file);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UninstallColorProfileW(string? machine, string file, bool delete);

    internal static bool Generated(string name) =>
        Path.GetFileName(name).StartsWith("RHI-Gamma-", StringComparison.OrdinalIgnoreCase);

    internal static double ReadWhiteNits(Monitor target)
    {
        if (!target.HdrOn) return 0;
        try { return new WindowsGamma(target).White(); }
        catch (Exception ex) when (ex is Win32Exception or EntryPointNotFoundException or DllNotFoundException)
        {
            CrashReporter.Log($"[ColorProfileService.ReadWhiteNits] {ex.Message}");
            return 0;
        }
    }

    internal sealed class WindowsGamma(Monitor target) : IGammaDisplay, IWhiteDisplay
    {
        private readonly LUID _adapter = new() { LowPart = target.AdapterLow, HighPart = target.AdapterHigh };
        private const int User = WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER;

        private static string ProfilePath(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name ||
                !(name.EndsWith(".icc", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".icm", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Invalid profile name");
            return FileHelper.SafeCombine(Path.Combine(Environment.SystemDirectory, @"spool\drivers\color"), name)
                ?? throw new InvalidDataException("Invalid profile path");
        }

        public double White() => ReadLevel() * 0.08;

        public uint ReadLevel()
        {
            var request = new WhiteLevel { Type = 11, Size = (uint)Marshal.SizeOf<WhiteLevel>(), Adapter = _adapter, Id = target.TargetId };
            int result = DisplayConfigGetDeviceInfo(ref request);
            if (result != 0 || request.Level == 0) throw new Win32Exception(result);
            return request.Level;
        }

        public void WriteLevel(uint expected, uint desired)
        {
            // Private DisplayConfig request (-18), unlike the documented type 11 getter.
            // Use the same 1/1000 of 80-nit units and check the result in PaperWhiteEngine.
            if (!target.HdrOn || desired is < 1000 or > 6000) throw new InvalidOperationException();
            CheckTarget();
            if (ReadLevel() != expected) throw new IOException("Windows SDR brightness changed");
            var request = new WhiteRequest
            {
                HeaderAndLevel = new WhiteLevel
                {
                    Type = unchecked((uint)-18), Size = (uint)Marshal.SizeOf<WhiteRequest>(),
                    Adapter = _adapter, Id = target.TargetId, Level = desired
                },
                Final = 1
            };
            int result = DisplayConfigSetDeviceInfo(ref request);
            if (result != 0) throw new Win32Exception(result);
        }

        public string Current()
        {
            // Never guess a default from registry ordering or change the machine-wide association.
            Marshal.ThrowExceptionForHR(ColorProfileGetDisplayUserScope(_adapter, target.SourceId, out int scope));
            if (scope != User) throw new NotSupportedException("Per-user colour profiles required");
            int hr = ColorProfileGetDisplayDefault(User, _adapter, target.SourceId, CPT_ICC, CPST_EXTENDED_DISPLAY_COLOR_MODE, out var ptr);
            if (hr != 0 || ptr == IntPtr.Zero) throw new InvalidDataException($"No default HDR profile ({hr:X8})");
            try { return Path.GetFileName(Marshal.PtrToStringUni(ptr)) ?? ""; }
            finally { LocalFree(ptr); }
        }

        public byte[] Read(string name)
        {
            var caps = new MhcCapabilities { Size = (uint)Marshal.SizeOf<MhcCapabilities>() };
            Marshal.ThrowExceptionForHR(ColorProfileGetDeviceCapabilities(User, _adapter, target.SourceId, 2, ref caps));
            if (caps.Supported == 0 || caps.Samples < 2) throw new NotSupportedException("MHC2 unavailable");
            string path = ProfilePath(name);
            if (new FileInfo(path).Length > 4194304) throw new InvalidDataException("Oversized profile");
            return File.ReadAllBytes(path);
        }

        private void CheckTarget()
        {
            var monitors = HdrToggleService.GetMonitors();
            if (!monitors.Any(m => m.AdapterLow == target.AdapterLow && m.AdapterHigh == target.AdapterHigh &&
                m.TargetId == target.TargetId && m.SourceId == target.SourceId &&
                string.Equals(m.DevicePath, target.DevicePath, StringComparison.OrdinalIgnoreCase) &&
                ControlCommands.CanAdjustGamma(m, monitors) && m.HdrOn == target.HdrOn))
                throw new IOException("Monitor changed");
        }

        public void Install(GammaLease lease, byte[] bytes)
        {
            if (File.Exists(ProfilePath(lease.Name))) throw new IOException("Profile already exists");
            string temp = Path.Combine(Path.GetTempPath(), lease.Name);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) stream.Write(bytes);
            try
            {
                if (!InstallColorProfileW(null, temp)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { File.Delete(temp); }
            Verify(lease);
            CheckTarget();
            if (!GammaEngine.Same(Current(), lease.Original)) throw new IOException("Default profile changed");
            Marshal.ThrowExceptionForHR(ColorProfileAddDisplayAssociation(User, lease.Name, _adapter, target.SourceId, true, true));
        }

        public void Select(string expected, string next, GammaLease? resume = null)
        {
            if (resume != null) Verify(resume);
            CheckTarget();
            if (!File.Exists(ProfilePath(next)) || !GammaEngine.Same(Current(), expected))
                throw new IOException("Profile changed");
            Marshal.ThrowExceptionForHR(ColorProfileSetDisplayDefaultAssociation(User, next, CPT_ICC,
                CPST_EXTENDED_DISPLAY_COLOR_MODE, _adapter, target.SourceId));
        }

        private static void Verify(GammaLease lease)
        {
            string path = ProfilePath(lease.Name);
            if (!Generated(lease.Name) || new FileInfo(path).Length > 4400000 ||
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) != lease.Hash)
                throw new IOException("Generated profile changed");
        }

        public void Remove(GammaLease lease)
        {
            string path = ProfilePath(lease.Name);
            if (!File.Exists(path)) return;
            Verify(lease);
            CheckTarget();
            if (GammaEngine.Same(Current(), lease.Name)) throw new IOException("Profile still active");
            int hr = ColorProfileRemoveDisplayAssociation(User, lease.Name, _adapter, target.SourceId, true);
            if (hr != 0 && GetProfiles(target with { AdvancedColor = true }, includeGenerated: true)
                .Profiles.Contains(lease.Name, StringComparer.OrdinalIgnoreCase)) Marshal.ThrowExceptionForHR(hr);
            if (!UninstallColorProfileW(null, lease.Name, true) && File.Exists(path))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }
}
