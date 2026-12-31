// UltraPlusManagerLauncher.cs — finds, downloads and opens Ultra+ Manager (UPM, the Ultra+ team's mod manager,
// gitlab.com/ultra-plus/ultraplus-manager) for the top bar's UPM item (MainWindow.Upm.cs).
// UPM installs with Inno Setup (AppName "UltraPlus Manager", no AppId, so the uninstall key is "UltraPlus Manager_is1"),
// default folder {autopf}\UltraPlus Manager, exe UltraPlusManager.exe. Its own update check reads version.json from
// its CloudFront host (installerUrl, installerSize, sha256); RHI uses the same file and checks the hash before running it.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace RenoDXCommander.Services;

public static class UltraPlusManagerLauncher
{
    private const string VersionUrl = "https://d25cpafae92g0h.cloudfront.net/version.json";
    private const string InstallerHost = "d25cpafae92g0h.cloudfront.net";
    /// <summary>Always the latest installer (from the Ultra+ team); used when version.json can't be read (no hash then).</summary>
    public const string StableInstallerUrl = "https://d25cpafae92g0h.cloudfront.net/installers/UltraPlusManager-Setup.exe";
    private const string ExeName = "UltraPlusManager.exe";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\UltraPlus Manager_is1";

    /// <summary>UPM's exe when it's installed (uninstall entry first, then the default folder), else null.</summary>
    public static string? FindInstalledExe()
    {
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(UninstallKey);
                if (key?.GetValue("InstallLocation") is string dir && !string.IsNullOrWhiteSpace(dir))
                {
                    var exe = Path.Combine(dir.Trim().Trim('"'), ExeName);
                    if (File.Exists(exe)) return exe;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
            {
                CrashReporter.Log($"[UltraPlusManagerLauncher.FindInstalledExe] {hive}/{view}: {ex.Message}");
            }
        }
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "UltraPlus Manager", ExeName);
        return File.Exists(fallback) ? fallback : null;
    }

    // The installed app's Windows.Storage pickers fail when it inherits Admin Mode.
    // Leave setup on its normal shell launch so Windows can request elevation.
    internal static ProcessStartInfo StartInfo(string exe, bool elevated)
    {
        if (elevated && string.Equals(Path.GetFileName(exe), ExeName, StringComparison.OrdinalIgnoreCase))
            return new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            {
                UseShellExecute = false,
                ArgumentList = { exe }
            };

        return new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
    }

    /// <summary>Starts UPM. Null = started, else the error to show.</summary>
    public static string? Launch(string exe)
    {
        try
        {
            var start = StartInfo(exe, VulkanLayerService.IsRunningAsAdmin());
            Process.Start(start)?.Dispose();
            CrashReporter.Log($"[UltraPlusManagerLauncher.Launch] Requested {exe} via {start.FileName}");
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            CrashReporter.Log($"[UltraPlusManagerLauncher.Launch] Failed — {ex.Message}");
            return ex.Message;
        }
    }

    /// <summary>The latest installer: URL, size in bytes (0 = unknown), SHA-256 (lower case hex, "" = not known) and version.</summary>
    public sealed record InstallerInfo(string Url, long Size, string Sha256, string Version);

    /// <summary>The stable link, for when version.json can't be read.</summary>
    public static InstallerInfo StableInstaller => new(StableInstallerUrl, 0, "", "latest");

    /// <summary>Reads UPM's version.json. Null when it can't be read or doesn't point at UPM's own host over https.</summary>
    public static async Task<InstallerInfo?> GetInstallerInfoAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            var json = await http.GetStringAsync($"{VersionUrl}?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string url = root.TryGetProperty("installerUrl", out var u) ? u.GetString() ?? "" : "";
            string sha = root.TryGetProperty("sha256", out var s) ? (s.GetString() ?? "").Trim().ToLowerInvariant() : "";
            string ver = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            long size = root.TryGetProperty("installerSize", out var z) && z.TryGetInt64(out var n) ? n : 0;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || !string.Equals(uri.Host, InstallerHost, StringComparison.OrdinalIgnoreCase)
                || !uri.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || sha.Length != 64)
            {
                CrashReporter.Log($"[UltraPlusManagerLauncher.GetInstallerInfoAsync] Unexpected version.json (url '{url}', sha length {sha.Length})");
                return null;
            }
            return new InstallerInfo(url, size, sha, ver);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            CrashReporter.Log($"[UltraPlusManagerLauncher.GetInstallerInfoAsync] Failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>Downloads the installer to %LocalAppData%\RHI\upm and checks its SHA-256. Returns the path, or null
    /// (a file that fails the check is deleted).</summary>
    public static async Task<string?> DownloadInstallerAsync(HttpClient http, InstallerInfo info, IProgress<double>? progress, CancellationToken ct)
    {
        var dir = RhiPaths.Combine("upm");
        var name = Path.GetFileName(new Uri(info.Url).AbsolutePath);
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) name = "UltraPlusManager-Setup.exe";
        var path = Path.Combine(dir, name);
        var tmp = path + ".part";
        try
        {
            Directory.CreateDirectory(dir);
            bool hasHash = info.Sha256.Length == 64;
            // Already downloaded and still good: reuse it (only when the hash is known)
            if (hasHash && File.Exists(path) && await HashMatchesAsync(path, info.Sha256, ct).ConfigureAwait(false)) return path;

            using (var resp = await http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? info.Size;
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                var buf = new byte[81920];
                long done = 0;
                int read;
                while ((read = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
                }
            }
            bool ok = hasHash ? await HashMatchesAsync(tmp, info.Sha256, ct).ConfigureAwait(false) : LooksLikeExe(tmp);
            if (!ok)
            {
                CrashReporter.Log($"[UltraPlusManagerLauncher.DownloadInstallerAsync] {(hasHash ? "SHA-256 mismatch" : "Not an exe")}, installer deleted");
                File.Delete(tmp);
                return null;
            }
            File.Move(tmp, path, overwrite: true);
            CrashReporter.Log($"[UltraPlusManagerLauncher.DownloadInstallerAsync] Downloaded UPM {info.Version} to {path}");
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[UltraPlusManagerLauncher.DownloadInstallerAsync] Failed — {ex.Message}");
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[UltraPlusManagerLauncher.DownloadInstallerAsync] Couldn't delete {tmp} — {cleanup.Message}"); }
            return null;
        }
    }

    /// <summary>Without a hash (stable link): at least a Windows program (MZ header) of a plausible size.</summary>
    private static bool LooksLikeExe(string path)
    {
        if (new FileInfo(path).Length < 1_000_000) return false;
        using var fs = File.OpenRead(path);
        return fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
    }

    private static async Task<bool> HashMatchesAsync(string path, string sha256, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
        return string.Equals(hash, sha256, StringComparison.OrdinalIgnoreCase);
    }
}
