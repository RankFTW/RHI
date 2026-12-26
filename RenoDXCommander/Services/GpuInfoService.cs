// GpuInfoService.cs — which NVIDIA graphics card(s) the PC has, read once from Windows (WMI
// Win32_VideoController: only devices that are present, no admin needed) and cached.
// Used to tell whether DLSS multi frame generation needs Universal MFG Unlocker (RTX 20 / 30 / 40)
// or works on its own (RTX 50 and newer). The name parsing is pure (GpuFamily.FromName) and tested.

using System.Management;
using System.Text.RegularExpressions;

namespace RenoDXCommander.Services;

/// <summary>NVIDIA GPU generations, as far as DLSS frame generation is concerned.</summary>
public enum GpuFamily
{
    /// <summary>Not an RTX card (GTX, Quadro without RTX, or unrecognised): no DLSS frame generation.</summary>
    NotRtx,
    Rtx20,
    Rtx30,
    Rtx40,
    Rtx50,
    /// <summary>A generation newer than RTX 50: assumed to have multi frame generation of its own.</summary>
    Newer,
}

/// <summary>One NVIDIA card Windows reports.</summary>
public sealed record NvidiaGpu(string Name, GpuFamily Family)
{
    /// <summary>Short label for the UI, e.g. "RTX 40".</summary>
    public string FamilyLabel => GpuInfoService.FamilyLabel(Family);
}

/// <summary>Raw WMI Win32_VideoController record for an NVIDIA adapter (shared across services to avoid repeated WMI queries).</summary>
public sealed record NvidiaAdapterInfo(string Name, GpuFamily Family, string? PnpDeviceId, string? DriverVersion);

public static class GpuInfoService
{
    private static readonly SemaphoreSlim Lock = new(1, 1);
    private static readonly object AdapterLock = new();
    private static readonly TimeSpan EmptyRetryInterval = TimeSpan.FromSeconds(60);
    private static IReadOnlyList<NvidiaGpu>? _cached;
    private static IReadOnlyList<NvidiaAdapterInfo>? _cachedAdapters;
    private static long _emptyCachedAtTicks;
    private static volatile bool _queryFailed;

    /// <summary>
    /// True when Windows couldn't be asked for the graphics cards (WMI broken, disabled or blocked), so an empty
    /// list means "unknown", not "no NVIDIA card". Valid once <see cref="Cached"/> is set.
    /// </summary>
    public static bool QueryFailed => _queryFailed;

    // Desktop and laptop GeForce: "RTX 4070", "RTX 4070 Laptop GPU", "RTX 5090 D", "RTX 3050 Ti"
    private static readonly Regex GeForceNumber = new(@"\bRTX\s*(\d{2})(\d{2})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The generation for a card name from Windows. Workstation names say their architecture
    /// ("RTX 6000 Ada Generation", "RTX PRO 6000 Blackwell", "RTX A4000" = Ampere, "Quadro RTX 5000" /
    /// "TITAN RTX" = Turing), GeForce names their series number.
    /// </summary>
    public static GpuFamily FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return GpuFamily.NotRtx;
        var n = name.Trim();
        bool Has(string s) => n.Contains(s, StringComparison.OrdinalIgnoreCase);

        if (!Has("RTX")) return GpuFamily.NotRtx;              // GTX, MX, older Quadro, other brands
        if (Has("Blackwell")) return GpuFamily.Rtx50;
        if (Has(" Ada")) return GpuFamily.Rtx40;               // "RTX 2000 Ada Generation"
        if (Regex.IsMatch(n, @"\bRTX\s*A\d{3,4}\b", RegexOptions.IgnoreCase)) return GpuFamily.Rtx30; // Ampere workstation
        if (Has("Quadro RTX") || Has("TITAN RTX")) return GpuFamily.Rtx20;

        var m = GeForceNumber.Match(n);
        if (!m.Success) return GpuFamily.NotRtx;
        return int.Parse(m.Groups[1].Value) switch
        {
            20 => GpuFamily.Rtx20,
            30 => GpuFamily.Rtx30,
            40 => GpuFamily.Rtx40,
            50 => GpuFamily.Rtx50,
            > 50 and < 100 => GpuFamily.Newer,
            _ => GpuFamily.NotRtx,
        };
    }

    public static string FamilyLabel(GpuFamily f) => f switch
    {
        GpuFamily.Rtx20 => "RTX 20",
        GpuFamily.Rtx30 => "RTX 30",
        GpuFamily.Rtx40 => "RTX 40",
        GpuFamily.Rtx50 => "RTX 50",
        GpuFamily.Newer => "newer than RTX 50",
        _ => "not RTX",
    };

    /// <summary>
    /// The card that matters when there are several (the newest RTX), or null when no NVIDIA card was found.
    /// </summary>
    public static NvidiaGpu? Primary(IReadOnlyList<NvidiaGpu> gpus) =>
        gpus.OrderByDescending(g => g.Family).FirstOrDefault();

    /// <summary>The NVIDIA cards Windows reports (cached after the first call). Empty when there are none or WMI fails.</summary>
    public static async Task<IReadOnlyList<NvidiaGpu>> GetNvidiaGpusAsync()
    {
        if (_cached != null) return _cached;
        await Lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_cached != null) return _cached;
            _cached = DevOverride() ?? await Task.Run(Query).ConfigureAwait(false);
            CrashReporter.Log(_cached.Count == 0
                ? "[GpuInfoService] No NVIDIA graphics card found"
                : "[GpuInfoService] NVIDIA: " + string.Join(", ", _cached.Select(g => $"{g.Name} ({g.FamilyLabel})")));
            return _cached;
        }
        finally { Lock.Release(); }
    }

    /// <summary>The cached result, or null before <see cref="GetNvidiaGpusAsync"/> has finished once.</summary>
    public static IReadOnlyList<NvidiaGpu>? Cached => _cached;

    /// <summary>
    /// Developer testing only (needs unlock.txt): %LocalAppData%\RHI\gpu_override.txt, one card name per line
    /// (e.g. "NVIDIA GeForce RTX 4090"), is used instead of the real cards. Read once per launch. Null when absent.
    /// </summary>
    private static IReadOnlyList<NvidiaGpu>? DevOverride()
    {
        if (!DevUnlockService.IsUnlocked) return null;
        var path = RhiPaths.Combine("gpu_override.txt");
        try
        {
            if (!File.Exists(path)) return null;
            var names = File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
            if (names.Count == 0) return null;
            CrashReporter.Log($"[GpuInfoService] Dev override from gpu_override.txt: {string.Join(", ", names)}");
            return names.Select(n => new NvidiaGpu(n, FromName(n))).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[GpuInfoService.DevOverride] Couldn't read '{path}' — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Cached raw WMI NVIDIA adapter details (Name, Family, PNPDeviceID, DriverVersion).
    /// Queries Win32_VideoController at most once per process when an NVIDIA adapter is found.
    /// Empty results (AMD/Intel PCs or transient WMI/driver-load delays) are cached for 60 s so
    /// callers don't hammer WMI repeatedly while still retrying later if a driver finishes loading.
    /// </summary>
    public static IReadOnlyList<NvidiaAdapterInfo> GetNvidiaAdapters()
    {
        var cached = _cachedAdapters;
        if (cached != null) return cached;
        lock (AdapterLock)
        {
            if (_cachedAdapters != null) return _cachedAdapters;
            var nowTicks = DateTime.UtcNow.Ticks;
            var emptyAt = _emptyCachedAtTicks;
            if (ShouldReuseEmptyAdapterCache(emptyAt, nowTicks))
                return Array.Empty<NvidiaAdapterInfo>();
            var adapters = QueryAdapters();
            if (adapters.Count > 0)
            {
                _cachedAdapters = adapters;
                _emptyCachedAtTicks = 0;
            }
            else
            {
                _emptyCachedAtTicks = nowTicks;
            }
            return adapters;
        }
    }

    internal static bool ShouldReuseEmptyAdapterCache(long emptyCachedAtTicks, long nowUtcTicks)
        => emptyCachedAtTicks > 0 && nowUtcTicks >= emptyCachedAtTicks && (nowUtcTicks - emptyCachedAtTicks) < EmptyRetryInterval.Ticks;

    private static IReadOnlyList<NvidiaGpu> Query()
    {
        var adapters = GetNvidiaAdapters();
        var list = new List<NvidiaGpu>(adapters.Count);
        foreach (var a in adapters)
            list.Add(new NvidiaGpu(a.Name, a.Family));
        return list;
    }

    private static IReadOnlyList<NvidiaAdapterInfo> QueryAdapters()
    {
        var list = new List<NvidiaAdapterInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility, PNPDeviceID, DriverVersion FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                using (obj)
                {
                    var name = obj["Name"] as string;
                    var vendor = obj["AdapterCompatibility"] as string;
                    var pnp = obj["PNPDeviceID"] as string;
                    var driverVer = obj["DriverVersion"] as string;
                    // NVIDIA's PCI vendor id is 10DE; the vendor string is the fallback
                    bool nvidia = (pnp?.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) ?? false)
                               || (vendor?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ?? false);
                    if (!nvidia || string.IsNullOrWhiteSpace(name)) continue;
                    list.Add(new NvidiaAdapterInfo(name.Trim(), FromName(name), pnp, driverVer));
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException
                                      or UnauthorizedAccessException or TypeInitializationException)
        {
            CrashReporter.Log($"[GpuInfoService.Query] WMI failed — {ex.Message}");
            _queryFailed = list.Count == 0;
        }
        return list;
    }
}
