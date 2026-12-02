// NvidiaDriverUpdateService.cs -- asks NVIDIA's GeForce Experience lookup for the newest driver for this card.
// Download / extract / run: NvidiaDriverUpdateService.Install.cs. Plan: docs/nvidia-driver-updates-plan.md.

using System.Management;
using System.Net.Http;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

public sealed partial class NvidiaDriverUpdateService : INvidiaDriverUpdateService
{
    private static readonly TimeSpan CacheAge = TimeSpan.FromHours(6);

    private readonly HttpClient _http;
    private readonly DlssPresetService _dlss;
    private readonly SettingsViewModel _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _dida;
    private bool _laptop;
    private bool _adapterRead;
    private NvidiaDriverInfo? _latest;

    public event Action? Changed;

    public NvidiaDriverUpdateService(HttpClient http, DlssPresetService dlss, SettingsViewModel settings)
    {
        _http = http;
        _dlss = dlss;
        _settings = settings;
    }

    public static string RhiDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RHI");
    private static string CachePath => Path.Combine(RhiDir, "driver_update.json");
    private static string PendingPath => Path.Combine(RhiDir, "driver_install_pending.json");
    private static string DevVersionPath => Path.Combine(RhiDir, "dev_driver_version.txt");
    internal static string DownloadsDir => Path.Combine(RhiDir, "DriverDownloads");

    public NvidiaDriverInfo? Latest => _latest;
    public bool IsLaptop => _laptop;
    public bool IsApplicable => !string.IsNullOrEmpty(InstalledVersion) && _dida != null;
    public bool UpdateAvailable => _latest != null && NvidiaDriverHelpers.IsNewer(_latest.Version, InstalledVersion);

    public string InstalledVersion
    {
        get
        {
            if (DevUnlockService.IsUnlocked)
            {
                try
                {
                    if (File.Exists(DevVersionPath))
                    {
                        var v = File.ReadAllText(DevVersionPath).Trim();
                        if (NvidiaDriverHelpers.TryParseVersion(v, out _, out _)) return v;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[NvidiaDriverUpdateService.InstalledVersion] Couldn't read dev_driver_version.txt — {ex.Message}");
                }
            }
            return _dlss.DriverVersionString;
        }
    }

    private sealed class CacheFile
    {
        public DateTime CheckedUtc { get; set; }
        public string Branch { get; set; } = "";
        public string Dida { get; set; } = "";
        public string? Version { get; set; }
        public DateTimeOffset? Released { get; set; }
        public string DownloadUrl { get; set; } = "";
        public string DetailsUrl { get; set; } = "";
        public long SizeBytes { get; set; }
        public bool IsBeta { get; set; }
        public bool IsWhql { get; set; }
    }

    public async Task<NvidiaDriverInfo?> CheckAsync(bool force, CancellationToken ct)
    {
        try
        {
            // NVAPI starts on a background task after launch; the version string is set early in it
            for (int i = 0; i < 30 && string.IsNullOrEmpty(InstalledVersion) && !ct.IsCancellationRequested; i++)
            {
                if (File.Exists(Path.Combine(Environment.SystemDirectory, "nvapi64.dll")) == false && i >= 2) break;
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }
            if (string.IsNullOrEmpty(InstalledVersion))
            {
                CrashReporter.Log("[NvidiaDriverUpdateService.CheckAsync] No NVIDIA driver version (no NVIDIA GPU or NVAPI) — skipped");
                return null;
            }

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!_adapterRead) await Task.Run(ReadAdapter, ct).ConfigureAwait(false);
                if (_dida == null)
                {
                    CrashReporter.Log("[NvidiaDriverUpdateService.CheckAsync] No NVIDIA adapter id found — skipped");
                    return null;
                }

                var branch = string.Equals(_settings.DriverUpdateBranch, "Studio", StringComparison.OrdinalIgnoreCase) ? "Studio" : "GameReady";
                var cache = SafeJsonFile.Read<CacheFile>(CachePath, out _);
                bool cacheUsable = cache != null && cache.Branch == branch && cache.Dida == _dida && cache.CheckedUtc > DateTime.UtcNow - CacheAge
                                   && cache.CheckedUtc <= DateTime.UtcNow.AddMinutes(5);
                if (!force && cacheUsable)
                {
                    var cached = FromCache(cache!);
                    if (!ReferenceEquals(cached, _latest)) { _latest = cached; Changed?.Invoke(); }
                    return _latest;
                }

                var info = await QueryAsync(branch, ct).ConfigureAwait(false);
                if (info == null) return _latest; // failure already logged; keep what we had
                _latest = info;
                SafeJsonFile.Write(CachePath, new CacheFile
                {
                    CheckedUtc = DateTime.UtcNow, Branch = branch, Dida = _dida, Version = info.Version, Released = info.Released,
                    DownloadUrl = info.DownloadUrl, DetailsUrl = info.DetailsUrl, SizeBytes = info.SizeBytes, IsBeta = info.IsBeta, IsWhql = info.IsWhql,
                }, "NvidiaDriverUpdateService.CheckAsync");
                CrashReporter.Log($"[NvidiaDriverUpdateService.CheckAsync] Installed {InstalledVersion}, newest {info.Version} ({branch}); update available: {UpdateAvailable}");
                Changed?.Invoke();
                return info;
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) { return _latest; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or ManagementException or UnauthorizedAccessException or InvalidOperationException)
        {
            CrashReporter.Log($"[NvidiaDriverUpdateService.CheckAsync] Failed — {ex.GetType().Name}: {ex.Message}");
            return _latest;
        }
    }

    private static NvidiaDriverInfo? FromCache(CacheFile c)
        => string.IsNullOrEmpty(c.Version) || string.IsNullOrEmpty(c.DownloadUrl) ? null
            : new NvidiaDriverInfo(c.Version, c.Released, c.DownloadUrl, c.DetailsUrl, c.SizeBytes, c.IsBeta, c.IsWhql);

    private async Task<NvidiaDriverInfo?> QueryAsync(string branch, CancellationToken ct)
    {
        var url = NvidiaDriverHelpers.BuildLookupUrl(_dida!, _laptop, branch == "Studio", Environment.OSVersion.Version.Build);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var resp = await _http.GetAsync(url, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                CrashReporter.Log($"[NvidiaDriverUpdateService.QueryAsync] Lookup answered {(int)resp.StatusCode}");
                return null;
            }
            var body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            var info = NvidiaDriverHelpers.ParseAnswer(body);
            if (info == null) CrashReporter.Log($"[NvidiaDriverUpdateService.QueryAsync] No driver in the answer ({body.Length} chars)");
            return info;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            CrashReporter.Log("[NvidiaDriverUpdateService.QueryAsync] Lookup timed out");
            return null;
        }
        catch (HttpRequestException ex)
        {
            CrashReporter.Log($"[NvidiaDriverUpdateService.QueryAsync] Lookup failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>NVIDIA adapter id from WMI, and whether this is a laptop (chassis type; battery as a fallback).</summary>
    private void ReadAdapter()
    {
        try
        {
            using (var searcher = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_VideoController WHERE PNPDeviceID LIKE 'PCI\\\\VEN_10DE%'"))
            {
                foreach (var obj in searcher.Get())
                {
                    using (obj)
                    {
                        _dida ??= NvidiaDriverHelpers.BuildDida(obj["PNPDeviceID"] as string);
                    }
                }
            }
            // A card with no driver (failed install, error 28) isn't a Win32_VideoController: find it among PnP devices
            // by its PCI display class (CC_03xx), not its HD Audio function on the same card
            if (_dida == null)
            {
                using var pnp = new ManagementObjectSearcher("SELECT PNPDeviceID, CompatibleID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'PCI\\\\VEN_10DE%'");
                foreach (var obj in pnp.Get())
                {
                    using (obj)
                    {
                        if (obj["CompatibleID"] is string[] ids && ids.Any(id => id.Contains("CC_03", StringComparison.OrdinalIgnoreCase)))
                        {
                            _dida ??= NvidiaDriverHelpers.BuildDida(obj["PNPDeviceID"] as string);
                            CrashReporter.Log($"[NvidiaDriverUpdateService.ReadAdapter] NVIDIA card found without a working driver ({obj["PNPDeviceID"]})");
                        }
                    }
                }
            }
            bool? byChassis = null;
            using (var searcher = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
            {
                foreach (var obj in searcher.Get())
                {
                    using (obj)
                    {
                        if (obj["ChassisTypes"] is ushort[] types && types.Length > 0)
                            byChassis = types.Any(t => t is 8 or 9 or 10 or 11 or 12 or 14 or 18 or 21 or 30 or 31 or 32);
                    }
                }
            }
            if (byChassis != null) _laptop = byChassis.Value;
            else
            {
                using var battery = new ManagementObjectSearcher("SELECT Name FROM Win32_Battery");
                _laptop = battery.Get().Count > 0;
            }
            _adapterRead = true;
            CrashReporter.Log($"[NvidiaDriverUpdateService.ReadAdapter] dIDa={_dida ?? "none"}, laptop={_laptop} ({(byChassis != null ? "chassis type" : "battery")})");
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or TypeInitializationException)
        {
            _adapterRead = true;
            CrashReporter.Log($"[NvidiaDriverUpdateService.ReadAdapter] WMI failed — {ex.Message}");
        }
    }

    // ── Pending install / clean-up ───────────────────────────────────────────────

    /// <summary>
    /// Drops dev_driver_version.txt once an installer has started: the next start must see the real driver, or the
    /// restore question would compare against the pretend version and be skipped.
    /// </summary>
    public void ClearDevVersion()
    {
        try
        {
            if (!File.Exists(DevVersionPath)) return;
            File.Delete(DevVersionPath);
            CrashReporter.Log("[NvidiaDriverUpdateService.ClearDevVersion] Removed dev_driver_version.txt after starting the installer");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[NvidiaDriverUpdateService.ClearDevVersion] {ex.Message}");
        }
    }

    public DriverInstallPending? ReadPending() => SafeJsonFile.Read<DriverInstallPending>(PendingPath, out _);

    public void WritePending(DriverInstallPending pending)
        => SafeJsonFile.Write(PendingPath, pending, "NvidiaDriverUpdateService.WritePending");

    public void DeletePending()
    {
        try
        {
            if (File.Exists(PendingPath)) File.Delete(PendingPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[NvidiaDriverUpdateService.DeletePending] {ex.Message}");
        }
    }

    public void CleanDownloads(bool all)
    {
        try
        {
            if (!Directory.Exists(DownloadsDir)) return;
            foreach (var dir in Directory.GetDirectories(DownloadsDir))
            {
                if (!all && Directory.GetLastWriteTimeUtc(dir) > DateTime.UtcNow.AddDays(-7)) continue;
                try
                {
                    Directory.Delete(dir, true);
                    CrashReporter.Log($"[NvidiaDriverUpdateService.CleanDownloads] Deleted {Path.GetFileName(dir)}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[NvidiaDriverUpdateService.CleanDownloads] Couldn't delete {dir} — {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[NvidiaDriverUpdateService.CleanDownloads] {ex.Message}");
        }
    }
}
