// HsfService.Anr.cs — ANR (Apex Compute's neural frame generation, EXPERIMENTAL, HSF 0.14+).
// HSF never ships ANR's files. Its installer guide (docs/installers.md › ANR) and anr_files.h:
//   - Folder `HSF_anr` next to `HSF.ini` (AddonDir), for 32-bit games too.
//   - Never put ANR's nvngx_dlssg.dll inside HSF_streamline\ (same name as NVIDIA's).
//   - HSF searches HSF_anr recursively (up to depth 7) for nvngx_dlssg.dll with a `programs` folder beside it.
//   - Off by default: leave FgEngine=dlssg; HSF detects new files in HSF_anr within seconds without a restart.
//   - HSF updates leave HSF_anr alone. ANR updates delete HSF_anr and unpack/copy cleanly so two versions never mix.
//   - HSF uninstall removes HSF_anr only if RHI put it there (tracked via HSF_anr\rhi-hsf-anr.txt); a player's own copy stays.

using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class HsfService
{
    public const string AnrFolder = "HSF_anr";
    private const string AnrMarkerName = "rhi-hsf-anr.txt";
    private const string AnrDllName = "nvngx_dlssg.dll";
    private const int AnrSearchMaxDepth = 7;

    private static readonly byte[] s_anrMarker = System.Text.Encoding.ASCII.GetBytes("FgEngine=anr");

    /// <summary>The game's HSF add-on (or 64-bit helper for 32-bit games) knows ANR (HSF 0.14+). Cached by size + date.</summary>
    public static bool SupportsAnr(string installPath, bool is32Bit)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        var dir = AddonDir(installPath);
        return AddonContains(Path.Combine(dir, AddonFileFor(is32Bit)), s_anrMarker)
            || AddonContains(Path.Combine(dir, StreamlineFolder, HelperExe), s_anrMarker);
    }

    /// <summary>HSF_anr folder next to HSF.ini.</summary>
    public static string AnrDir(string installPath) => Path.Combine(AddonDir(installPath), AnrFolder);

    private static string AnrMarkerPath(string installPath) => Path.Combine(AnrDir(installPath), AnrMarkerName);

    /// <summary>
    /// True when HSF_anr holds ANR's nvngx_dlssg.dll with a <c>programs</c> folder beside it (matching HSF's anr_files.h
    /// search, up to depth 7). True for both RHI-installed and manual copies.
    /// </summary>
    public static bool HasAnrFiles(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        var root = AnrDir(installPath);
        return Directory.Exists(root) && FindAnrDll(root, AnrSearchMaxDepth) != null;
    }

    private static string? FindAnrDll(string dir, int depth)
    {
        try
        {
            var dll = Path.Combine(dir, AnrDllName);
            if (File.Exists(dll) && Directory.Exists(Path.Combine(dir, "programs")))
                return dll;
            if (depth <= 0) return null;
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                if (FindAnrDll(sub, depth - 1) is { } found) return found;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>True when RHI installed HSF_anr here (marker present and ANR files intact).</summary>
    public static bool IsRhiAnrInstalled(string installPath) =>
        !string.IsNullOrEmpty(installPath) && File.Exists(AnrMarkerPath(installPath)) && HasAnrFiles(installPath);

    /// <summary>Version RHI wrote into HSF_anr\rhi-hsf-anr.txt, or null if manual / not installed.</summary>
    public static string? ReadAnrVersion(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return null;
        var path = AnrMarkerPath(installPath);
        try
        {
            if (!File.Exists(path)) return null;
            foreach (var line in File.ReadAllLines(path))
            {
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                if (line[..i].Trim().Equals("version", StringComparison.OrdinalIgnoreCase))
                {
                    var val = line[(i + 1)..].Trim();
                    return val.Length > 0 ? val : null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>
    /// Installs or cleanly updates ANR FG into <c>HSF_anr\Apex Neural Rendering\</c> next to <c>HSF.ini</c>
    /// (matching HSF's <c>docs/installers.md</c> layout: <c>HSF_anr\Apex Neural Rendering\dlssg\nvngx_dlssg.dll</c>).
    /// Removes any existing <c>HSF_anr</c> first so two ANR versions never mix (preserving <c>nr_fg.ini</c>),
    /// writes the RHI ownership marker, and leaves <c>FgEngine</c> untouched (off by default).
    /// Returns an error message, or null on success.
    /// </summary>
    public string? InstallAnr(string installPath, AnrFgService anr)
    {
        if (string.IsNullOrEmpty(installPath)) return L("This game has no install folder.");
        if (!anr.IsStagingReady) return L("ANR FG isn't downloaded yet.");
        var anrRoot = AnrDir(installPath);
        var providerDest = Path.Combine(anrRoot, AnrFgService.ProviderName);

        try
        {
            // Preserve any existing nr_fg.ini before deleting HSF_anr so two versions never mix
            string? savedIni = null;
            if (Directory.Exists(anrRoot))
            {
                var existingIni = Directory.EnumerateFiles(anrRoot, "nr_fg.ini", SearchOption.AllDirectories).FirstOrDefault();
                if (existingIni != null) savedIni = File.ReadAllText(existingIni);
                Directory.Delete(anrRoot, recursive: true);
            }

            Directory.CreateDirectory(anrRoot);
            if (anr.InstallToDirectory(providerDest, cleanReplace: false) is { } err)
                return err;

            if (savedIni != null)
            {
                var iniDest = Path.Combine(providerDest, "dlssg", "nr_fg.ini");
                Directory.CreateDirectory(Path.GetDirectoryName(iniDest)!);
                File.WriteAllText(iniDest, savedIni);
            }

            File.WriteAllLines(AnrMarkerPath(installPath), new[] { $"version={anr.StagedVersion ?? ""}" });
            _crashReporter.Log($"[HsfService.InstallAnr] {anr.StagedVersion} → '{anrRoot}'");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[HsfService.InstallAnr] '{anrRoot}' — {ex.Message}");
            return ex is UnauthorizedAccessException
                ? L("Couldn't write ANR files (access denied). Close the game, or try Admin Mode.")
                : L("Couldn't install ANR files: {0}", ex.Message);
        }
    }

    /// <summary>
    /// Removes <c>HSF_anr</c>. When <paramref name="onlyIfRhiOwned"/> is true (HSF uninstall), a manual copy
    /// without RHI's marker is left alone. If HSF.ini was set to <c>FgEngine=anr</c>, resets it to <c>dlssg</c>.
    /// Returns an error message, or null on success / nothing to remove.
    /// </summary>
    public string? RemoveAnr(string installPath, bool onlyIfRhiOwned)
    {
        if (string.IsNullOrEmpty(installPath)) return null;
        var anrRoot = AnrDir(installPath);
        if (!Directory.Exists(anrRoot)) return null;
        if (onlyIfRhiOwned && !File.Exists(AnrMarkerPath(installPath)))
        {
            _crashReporter.Log($"[HsfService.RemoveAnr] Manual HSF_anr left alone in '{anrRoot}'");
            return null;
        }
        try
        {
            Directory.Delete(anrRoot, recursive: true);
            if (ReadFgEngine(installPath) == EngineAnr)
                WriteFgEngine(installPath, EngineDlssg);
            _crashReporter.Log($"[HsfService.RemoveAnr] Removed '{anrRoot}'");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[HsfService.RemoveAnr] '{anrRoot}' — {ex.Message}");
            return L("Couldn't remove ANR files. Close the game and try again. ({0})", ex.Message);
        }
    }
}
