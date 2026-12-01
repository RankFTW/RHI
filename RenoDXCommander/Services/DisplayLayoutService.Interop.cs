// DisplayLayoutService.Interop.cs -- Windows CCD (QueryDisplayConfig / SetDisplayConfig) declarations for display
// layouts. Blittable structs with the native sizes (path 72 bytes, mode 64 bytes), so a layout can be saved as raw
// bytes and handed back to SetDisplayConfig unchanged. HdrToggleService has its own (read-only) copies.

using System.Runtime.InteropServices;

namespace RenoDXCommander.Services;

public static partial class DisplayLayoutService
{
    private const uint QDC_ALL_PATHS = 0x1;
    private const uint QDC_ONLY_ACTIVE_PATHS = 0x2;

    private const uint SDC_TOPOLOGY_CLONE = 0x2;
    private const uint SDC_TOPOLOGY_EXTEND = 0x4;
    private const uint SDC_TOPOLOGY_SUPPLIED = 0x10;
    private const uint SDC_ALLOW_PATH_ORDER_CHANGES = 0x2000;
    private const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20;
    private const uint SDC_VALIDATE = 0x40;
    private const uint SDC_APPLY = 0x80;
    private const uint SDC_SAVE_TO_DATABASE = 0x200;
    private const uint SDC_ALLOW_CHANGES = 0x400;

    private const uint DISPLAYCONFIG_PATH_ACTIVE = 0x1;
    private const uint DISPLAYCONFIG_PATH_MODE_IDX_INVALID = 0xFFFFFFFF;

    private const uint MODE_SOURCE = 1;
    private const uint MODE_TARGET = 2;

    private const uint DEVICE_INFO_GET_TARGET_NAME = 2;
    private const uint DEVICE_INFO_GET_ADAPTER_NAME = 4;

    [StructLayout(LayoutKind.Sequential)]
    internal struct LUID
    {
        public uint LowPart;
        public int HighPart;
        public readonly long Value => ((long)HighPart << 32) | LowPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PATH_SOURCE_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public uint refreshNumerator;
        public uint refreshDenominator;
        public uint scanLineOrdering;
        public int targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PATH_INFO
    {
        public PATH_SOURCE_INFO sourceInfo;
        public PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    /// <summary>DISPLAYCONFIG_MODE_INFO: the union is 48 bytes at offset 16. Source modes keep their position at 28 / 32.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    internal struct MODE_INFO
    {
        [FieldOffset(0)] public uint infoType;
        [FieldOffset(4)] public uint id;
        [FieldOffset(8)] public LUID adapterId;
        [FieldOffset(16)] public uint sourceWidth;
        [FieldOffset(20)] public uint sourceHeight;
        [FieldOffset(28)] public int sourceX;
        [FieldOffset(32)] public int sourceY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_INFO_HEADER
    {
        public uint type;
        public uint size;
        public LUID adapterId;
        public uint id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TARGET_DEVICE_NAME
    {
        public DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ADAPTER_NAME
    {
        public DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string adapterDevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] PATH_INFO[] pathArray,
        ref uint numModeInfoArrayElements, [Out] MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint numPathArrayElements, [In] PATH_INFO[]? pathArray,
        uint numModeInfoArrayElements, [In] MODE_INFO[]? modeInfoArray, uint flags);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetTargetName(ref TARGET_DEVICE_NAME requestPacket);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetAdapterName(ref ADAPTER_NAME requestPacket);

    /// <summary>The current paths and modes (active only, or every possible path). Null on failure.</summary>
    private static (PATH_INFO[] Paths, MODE_INFO[] Modes)? Query(uint flags)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int rc = GetDisplayConfigBufferSizes(flags, out uint pathCount, out uint modeCount);
            if (rc != 0) { CrashReporter.Log($"[DisplayLayoutService.Query] GetDisplayConfigBufferSizes rc={rc}"); return null; }
            var paths = new PATH_INFO[pathCount];
            var modes = new MODE_INFO[modeCount];
            rc = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (rc == 122) continue; // ERROR_INSUFFICIENT_BUFFER: the layout changed in between
            if (rc != 0) { CrashReporter.Log($"[DisplayLayoutService.Query] QueryDisplayConfig rc={rc}"); return null; }
            return (paths[..(int)pathCount], modes[..(int)modeCount]);
        }
        return null;
    }

    private static (string DevicePath, string Name) TargetName(LUID adapter, uint targetId)
    {
        var info = new TARGET_DEVICE_NAME();
        info.header.type = DEVICE_INFO_GET_TARGET_NAME;
        info.header.size = (uint)Marshal.SizeOf<TARGET_DEVICE_NAME>();
        info.header.adapterId = adapter;
        info.header.id = targetId;
        if (GetTargetName(ref info) != 0) return ("", "");
        return ((info.monitorDevicePath ?? "").TrimEnd('\0').Trim(), (info.monitorFriendlyDeviceName ?? "").TrimEnd('\0').Trim());
    }

    private static string AdapterPath(LUID adapter, Dictionary<long, string> cache)
    {
        if (cache.TryGetValue(adapter.Value, out var p)) return p;
        var info = new ADAPTER_NAME();
        info.header.type = DEVICE_INFO_GET_ADAPTER_NAME;
        info.header.size = (uint)Marshal.SizeOf<ADAPTER_NAME>();
        info.header.adapterId = adapter;
        p = GetAdapterName(ref info) == 0 ? (info.adapterDevicePath ?? "").TrimEnd('\0').Trim() : "";
        cache[adapter.Value] = p;
        return p;
    }

    private static string ErrorText(int rc) => rc switch
    {
        0 => "OK",
        5 => "access denied",
        31 => "the display driver refused it",
        50 => "not supported by the display driver",
        87 => "Windows rejected the layout (invalid parameter)",
        1610 => "Windows can't use that layout with these displays",
        _ => $"Windows error {rc}",
    };

    private static byte[] ToBytes<T>(T[] items) where T : struct => MemoryMarshal.AsBytes(items.AsSpan()).ToArray();

    private static T[] FromBytes<T>(byte[] bytes) where T : struct => MemoryMarshal.Cast<byte, T>(bytes).ToArray();
}
