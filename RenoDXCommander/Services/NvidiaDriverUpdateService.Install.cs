// NvidiaDriverUpdateService.Install.cs -- download, signature check, extract / trim and start of the driver installer.
// Method after TinyNvidiaUpdateChecker (GPL-3.0), written from scratch. Plan: docs/nvidia-driver-updates-plan.md.

using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public sealed partial class NvidiaDriverUpdateService
{
    private string _lastError = "";
    public string LastError => _lastError;

    // ── Download ─────────────────────────────────────────────────────────────────

    public async Task<string?> DownloadAsync(NvidiaDriverInfo info, IProgress<(long Done, long Total)> progress, CancellationToken ct)
    {
        _lastError = "";
        string? part = null;
        try
        {
            // The link comes from NVIDIA's answer: only https downloads from nvidia.com
            if (!Uri.TryCreate(info.DownloadUrl, UriKind.Absolute, out var dlUri) || dlUri.Scheme != Uri.UriSchemeHttps
                || !(dlUri.Host.Equals("nvidia.com", StringComparison.OrdinalIgnoreCase) || dlUri.Host.EndsWith(".nvidia.com", StringComparison.OrdinalIgnoreCase)))
            {
                _lastError = N("The download link isn't an NVIDIA link, so it wasn't used.");
                CrashReporter.Log($"[NvidiaDriverUpdateService.DownloadAsync] Refused link {info.DownloadUrl}");
                return null;
            }
            var dir = Path.Combine(DownloadsDir, SafeName(info.Version));
            Directory.CreateDirectory(dir);
            var name = SafeName(Path.GetFileName(new Uri(info.DownloadUrl).LocalPath));
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = $"nvidia-driver-{SafeName(info.Version)}.exe";
            var final = Path.Combine(dir, name);
            part = final + ".part";

            // A finished download from an earlier try: reuse it when it still verifies
            if (File.Exists(final))
            {
                if (VerifySignature(final, out var oldDetail)) { CrashReporter.Log("[NvidiaDriverUpdateService.DownloadAsync] Reusing the earlier download"); return final; }
                CrashReporter.Log($"[NvidiaDriverUpdateService.DownloadAsync] Earlier download failed the check ({oldDetail}) — downloading again");
                File.Delete(final);
            }

            using var resp = await _http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                _lastError = $"HTTP {(int)resp.StatusCode}";
                CrashReporter.Log($"[NvidiaDriverUpdateService.DownloadAsync] {info.DownloadUrl} answered {(int)resp.StatusCode}");
                return null;
            }
            long total = resp.Content.Headers.ContentLength ?? info.SizeBytes;
            long written = 0;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
            {
                var buf = new byte[1 << 17];
                int n;
                var lastReport = Environment.TickCount64;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    written += n;
                    if (Environment.TickCount64 - lastReport > 150) { progress.Report((written, total)); lastReport = Environment.TickCount64; }
                }
            }
            progress.Report((written, total));

            long? headerLen = resp.Content.Headers.ContentLength;
            if (headerLen != null && written != headerLen)
            {
                _lastError = N("The download was cut short.");
                CrashReporter.Log($"[NvidiaDriverUpdateService.DownloadAsync] Got {written} of {headerLen} bytes");
                TryDelete(part);
                return null;
            }
            // The answer's size is rounded ("1.04 GB"): only a big gap means a wrong file
            if (info.SizeBytes > 0 && Math.Abs(written - info.SizeBytes) > info.SizeBytes * 0.08)
            {
                _lastError = N("The downloaded file's size isn't what NVIDIA announced.");
                CrashReporter.Log($"[NvidiaDriverUpdateService.DownloadAsync] Size {written} vs announced {info.SizeBytes}");
                TryDelete(part);
                return null;
            }

            File.Move(part, final, true);
            if (!VerifySignature(final, out var detail))
            {
                _lastError = N("The download isn't signed by NVIDIA, so it was deleted.");
                CrashReporter.Log($"[NvidiaDriverUpdateService.DownloadAsync] Signature check failed ({detail}) — file deleted");
                TryDelete(final);
                return null;
            }
            CrashReporter.Log($"[NvidiaDriverUpdateService.DownloadAsync] Downloaded {info.Version} ({written} bytes), signature OK ({detail})");
            return final;
        }
        catch (OperationCanceledException)
        {
            _lastError = "";
            if (part != null) TryDelete(part);
            CrashReporter.Log("[NvidiaDriverUpdateService.DownloadAsync] Cancelled");
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or UriFormatException)
        {
            _lastError = ex.Message;
            CrashReporter.Log($"[NvidiaDriverUpdateService.DownloadAsync] Failed — {ex.GetType().Name}: {ex.Message}");
            if (part != null) TryDelete(part);
            return null;
        }
    }

    private static string SafeName(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string(s.Select(c => bad.Contains(c) ? '_' : c).ToArray());
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[NvidiaDriverUpdateService.TryDelete] {path} — {ex.Message}");
        }
    }

    // ── Signature: Authenticode (WinVerifyTrust) + signer NVIDIA Corporation ─────

    public static bool VerifySignature(string path, out string detail)
    {
        detail = "";
        try
        {
            int rc = WinVerifyTrustFile(path);
            if (rc != 0) { detail = $"WinVerifyTrust 0x{rc:X8}"; return false; }
            // X509CertificateLoader does not support Authenticode PE files; CreateFromSignedFile
            // remains the supported API for reading embedded file signatures on Windows.
#pragma warning disable SYSLIB0057
            using var signedCert = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            using var cert = X509CertificateLoader.LoadCertificate(signedCert.GetRawCertData());
            detail = cert.Subject;
            var signer = cert.GetNameInfo(X509NameType.SimpleName, false);
            return string.Equals(signer, "NVIDIA Corporation", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or ArgumentException)
        {
            detail = ex.Message;
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

    private static int WinVerifyTrustFile(string path)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var fileInfo = new WinTrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = path };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        var pData = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE (offline machines)
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 0,         // WTD_STATEACTION_IGNORE
                dwProvFlags = 0x00000010,  // WTD_REVOCATION_CHECK_NONE
            };
            pData = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
            Marshal.StructureToPtr(data, pData, false);
            return WinVerifyTrust(new IntPtr(-1), action, pData);
        }
        finally
        {
            if (pData != IntPtr.Zero) { Marshal.DestroyStructure<WinTrustData>(pData); Marshal.FreeHGlobal(pData); }
            Marshal.DestroyStructure<WinTrustFileInfo>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }

    // ── Extract and trim (driver only / components) ──────────────────────────────

    public async Task<DriverPrepareResult> PrepareComponentInstallAsync(string installerExe, string version, IReadOnlyCollection<string> components, CancellationToken ct)
    {
        try
        {
            var sevenZip = AppPaths.Find7Zip();
            if (sevenZip == null) return new DriverPrepareResult(false, null, null, N("7-Zip isn't available to unpack the driver."), true);

            // A fresh folder every time: an earlier installer may still be running from the last one (two installers
            // at once, the second deleting the first one's files, failed an install on 2 Dec 2026). Old folders that
            // nothing uses any more are removed; one still in use is left for CleanDownloads.
            var versionDir = Path.Combine(DownloadsDir, SafeName(version));
            Directory.CreateDirectory(versionDir);
            foreach (var old in Directory.GetDirectories(versionDir, "extracted*"))
            {
                try { Directory.Delete(old, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[NvidiaDriverUpdateService.Prepare] Left {Path.GetFileName(old)} (in use?) — {ex.Message}");
                }
            }
            var target = Path.Combine(versionDir, "extracted-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(target);

            var psi = new ProcessStartInfo
            {
                FileName = sevenZip,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("x");
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add(installerExe);
            psi.ArgumentList.Add("-o" + target);
            using var proc = Process.Start(psi);
            if (proc == null) return new DriverPrepareResult(false, null, null, N("7-Zip didn't start."), true);
            var stdout = proc.StandardOutput.ReadToEndAsync(ct);
            var stderr = proc.StandardError.ReadToEndAsync(ct);
            try { await proc.WaitForExitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { proc.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { CrashReporter.Log($"[NvidiaDriverUpdateService.Prepare] Couldn't stop 7z — {ex.Message}"); }
                throw;
            }
            if (proc.ExitCode != 0 && proc.ExitCode != 1)
            {
                CrashReporter.Log($"[NvidiaDriverUpdateService.Prepare] 7z exit {proc.ExitCode}: {(await stderr.ConfigureAwait(false)).Trim()}");
                return new DriverPrepareResult(false, null, null, N("The driver package couldn't be unpacked."), true);
            }
            _ = await stdout.ConfigureAwait(false);

            var setupExe = Path.Combine(target, "setup.exe");
            var setupCfg = Path.Combine(target, "setup.cfg");
            if (!File.Exists(setupExe) || !File.Exists(setupCfg) || !Directory.Exists(Path.Combine(target, NvidiaDriverHelpers.DisplayDriverId)))
            {
                CrashReporter.Log("[NvidiaDriverUpdateService.Prepare] setup.exe / setup.cfg / Display.Driver missing after extraction — package layout changed");
                return new DriverPrepareResult(false, null, null, N("This driver package has a layout RHI doesn't know."), true);
            }

            var folders = Directory.GetDirectories(target).Select(Path.GetFileName).Where(n => n != null).Select(n => n!).ToList();
            var files = Directory.GetFiles(target).Select(Path.GetFileName).Where(n => n != null).Select(n => n!).ToList();
            // Each component folder's .nvi lists the packages it requires: keep those as well
            var requires = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders)
                foreach (var nvi in Directory.GetFiles(Path.Combine(target, folder), "*.nvi"))
                {
                    var deps = NvidiaDriverHelpers.ReadNviRequires(File.ReadAllText(nvi));
                    if (deps.Count == 0) continue;
                    if (!requires.TryGetValue(folder, out var list)) requires[folder] = list = new List<string>();
                    foreach (var d in deps) if (!list.Contains(d, StringComparer.OrdinalIgnoreCase)) list.Add(d);
                }
            var (delFolders, delFiles) = NvidiaDriverHelpers.PlanPrune(folders, files, components, _laptop, requires);
            CrashReporter.Log($"[NvidiaDriverUpdateService.Prepare] Requires: {string.Join("; ", requires.Select(kv => kv.Key + " → " + string.Join(",", kv.Value)))}");
            foreach (var f in delFolders) Directory.Delete(Path.Combine(target, f), true);
            foreach (var f in delFiles) File.Delete(Path.Combine(target, f));
            CrashReporter.Log($"[NvidiaDriverUpdateService.Prepare] Kept {string.Join(", ", folders.Except(delFolders))}; removed {string.Join(", ", delFolders)}");

            var cfg = File.ReadAllText(setupCfg);
            var edited = NvidiaDriverHelpers.EditSetupCfg(cfg, out var removed);
            if (edited == null)
            {
                CrashReporter.Log("[NvidiaDriverUpdateService.Prepare] setup.cfg isn't valid XML");
                return new DriverPrepareResult(false, null, null, N("This driver package's setup file isn't what RHI expects."), true);
            }
            File.WriteAllText(setupCfg, edited);
            CrashReporter.Log($"[NvidiaDriverUpdateService.Prepare] setup.cfg: {removed} node(s) removed");

            var presentations = Path.Combine(target, "NVI2", "presentations.cfg");
            if (File.Exists(presentations))
            {
                var p = NvidiaDriverHelpers.EditPresentationsCfg(File.ReadAllText(presentations), out var changed);
                File.WriteAllText(presentations, p);
                CrashReporter.Log($"[NvidiaDriverUpdateService.Prepare] presentations.cfg: {changed} value(s) emptied");
            }
            return new DriverPrepareResult(true, setupExe, target, "", false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            CrashReporter.Log($"[NvidiaDriverUpdateService.Prepare] Failed — {ex.GetType().Name}: {ex.Message}");
            return new DriverPrepareResult(false, null, null, ex.Message, true);
        }
    }

    // ── Run ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Reopens RHI once the installer has closed: a hidden PowerShell waits for the installer's process (Get-Process by id
    /// works on the elevated installer), then starts RHI through explorer.exe (normal rights; Admin Mode re-elevates
    /// through its task as usual). If Windows restarts first, the watcher simply goes with it.
    /// </summary>
    private static void StartReopenWatcher(int installerPid)
    {
        var rhi = Environment.ProcessPath;
        if (string.IsNullOrEmpty(rhi)) return;
        try
        {
            var script = "$id = " + installerPid + "; "
                + "while (Get-Process -Id $id -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 2 }; "
                + "Start-Sleep -Seconds 3; "
                + "Start-Process -FilePath 'explorer.exe' -ArgumentList ('\"' + '" + rhi.Replace("'", "''") + "' + '\"')";
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            using var watcher = Process.Start(new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encoded)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            CrashReporter.Log($"[NvidiaDriverUpdateService.StartReopenWatcher] Watching installer pid {installerPid} (watcher pid {watcher?.Id})");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            CrashReporter.Log($"[NvidiaDriverUpdateService.StartReopenWatcher] Couldn't start — {ex.Message}");
        }
    }

    /// <summary>
    /// True while an NVIDIA driver installer is open (a window titled "NVIDIA Installer", or setup.exe running from
    /// RHI's DriverDownloads). Window titles can be read across elevation, unlike the elevated installer's path.
    /// </summary>
    public bool IsNvidiaInstallerRunning()
    {
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.MainWindowTitle.StartsWith("NVIDIA Installer", StringComparison.OrdinalIgnoreCase)) return true;
                    if (p.ProcessName.Equals("setup", StringComparison.OrdinalIgnoreCase)
                        && p.MainModule?.FileName is { } path
                        && path.StartsWith(DownloadsDir, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // exited, or elevated (path unreadable): the title check above covers the elevated installer
                }
            }
        }
        return false;
    }

    public bool LaunchInstaller(string exePath, string? workDir, bool clean, out string error, out bool cancelled)
    {
        error = "";
        cancelled = false;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = workDir ?? Path.GetDirectoryName(exePath) ?? "",
                UseShellExecute = true, // NVIDIA's own UAC prompt and screens
            };
            if (clean) psi.Arguments = "-clean";
            CrashReporter.Log($"[NvidiaDriverUpdateService.LaunchInstaller] Starting {exePath} {psi.Arguments}");
            using var p = Process.Start(psi);
            if (p != null) StartReopenWatcher(p.Id);
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            cancelled = ex.NativeErrorCode == 1223;
            error = ex.Message;
            CrashReporter.Log($"[NvidiaDriverUpdateService.LaunchInstaller] {(cancelled ? "UAC cancelled" : "Failed")} — {ex.Message}");
            return false;
        }
    }
}
