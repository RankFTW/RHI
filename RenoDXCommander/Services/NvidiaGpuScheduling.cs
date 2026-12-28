using System.Runtime.InteropServices;

namespace RenoDXCommander.Services;

// Read the live WDDM state. The HwSchMode registry override can be absent on
// machines where scheduling is enabled by default, or pending a restart.
internal static unsafe class NvidiaGpuScheduling
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Adapter
    {
        public uint Handle, LuidLow, LuidHigh, Sources, PrecisePresentRegions;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterList
    {
        public uint Count;
        public Adapter* Items;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Query
    {
        public uint Handle, Type;
        public void* Data;
        public uint Size;
    }

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTEnumAdapters2(ref AdapterList list);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTQueryAdapterInfo(ref Query query);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTCloseAdapter(ref uint handle);

    public static bool? IsEnabled()
    {
        const uint PhysicalAdapterDeviceIds = 31, Wddm27Caps = 70, HwSchEnabled = 1u << 1;
        Adapter* items = stackalloc Adapter[16];
        var list = new AdapterList { Count = 16, Items = items };
        if (D3DKMTEnumAdapters2(ref list) != 0) return null;
        try
        {
            bool? enabled = null;
            // D3DKMT_QUERY_DEVICE_IDS holds the physical index followed by six device ID fields.
            uint* ids = stackalloc uint[7];
            for (int i = 0; i < list.Count; i++)
            {
                ids[0] = 0;
                var query = new Query { Handle = items[i].Handle, Type = PhysicalAdapterDeviceIds, Data = ids, Size = 7 * sizeof(uint) };
                if (D3DKMTQueryAdapterInfo(ref query) != 0 || ids[1] != 0x10DE) continue;

                uint caps = 0;
                query = new Query { Handle = items[i].Handle, Type = Wddm27Caps, Data = &caps, Size = sizeof(uint) };
                if (D3DKMTQueryAdapterInfo(ref query) != 0) continue;
                if ((caps & HwSchEnabled) != 0) return true;
                enabled = false;
            }
            return enabled;
        }
        finally
        {
            for (int i = 0; i < list.Count; i++)
                D3DKMTCloseAdapter(ref items[i].Handle);
        }
    }
}
