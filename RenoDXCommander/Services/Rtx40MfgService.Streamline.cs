// Rtx40MfgService.Streamline.cs — Universal MFG Unlocker 1.8.0+ in games without DLSS ("scene feed", docs/scene-feed.md).
//
// In 64-bit DirectX 11 / 12 games without DLSS Frame Generation the mod adds DLSS, DLAA and frame generation itself.
// On RTX cards it needs NVIDIA's sl.interposer.dll in a folder named RTXMFG-Streamline beside the mod. The mod's zip
// has that folder (with NVIDIA's licences) under "Only for games without DLSS". RHI stages it with the mod's DLL and
// copies it to the games that need it. What RHI copied is listed (name|sha256) in rhi_installed.txt in the folder;
// removal deletes only files that still match.
//
// RHI adds its own nvngx_dlss.dll and nvngx_dlssg.dll (newest in dlss_manifest.json) to the folder too. The mod expects
// NVIDIA's NGX to take the driver's downloaded models, but NGX can ignore them: DLSS is then "Unavailable
// dlss_unsupported_0x20" and frame generation runs on the driver's old 310.2.1, limited to 2x (Zero Parades, RTX 5090,
// driver 621.47). NGX searches the plug-in folder as well, so with the files there it finds both.
//
// Not for OptiScaler plugin installs: there the file belongs in OptiScaler\Streamline, where RHI's own
// "Streamline/DLSS Enabler" option already puts it, and it needs the mod author's OptiScaler build.

using System.IO;
using System.IO.Compression;
using System.Net.Http;

namespace RenoDXCommander.Services;

public partial class Rtx40MfgService
{
    /// <summary>Folder (beside the mod's DLL) with NVIDIA's sl.interposer.dll for games without DLSS.</summary>
    public const string StreamlineFolderName = "RTXMFG-Streamline";

    /// <summary>The file in <see cref="StreamlineFolderName"/> the mod starts DLSS with.</summary>
    public const string StreamlineInterposerName = "sl.interposer.dll";

    /// <summary>The mod's own settings and logs folder beside the game's exe (1.8.0+). Kept when the mod is removed.</summary>
    public const string SettingsFolderName = "MFG-Unlocker";

    private const string StreamlineMarkerFile = "rhi_installed.txt";

    private string StreamlineStagingDir => Path.Combine(_stagingDir, "streamline");

    /// <summary>
    /// Set by MainViewModel: true when the game in this install folder is a 64-bit DirectX 11 / 12 game without DLSS
    /// Frame Generation. May search the game folder, so never call it on the UI thread.
    /// </summary>
    public Func<string, bool>? FitsGamesWithoutDlssProvider { get; set; }

    public bool IsStreamlineStagingReady => File.Exists(Path.Combine(StreamlineStagingDir, StreamlineInterposerName));

    /// <summary>True when the mod's sl.interposer.dll is in the game's RTXMFG-Streamline folder.</summary>
    public static bool HasStreamlineFiles(string installPath) =>
        !string.IsNullOrEmpty(installPath)
        && File.Exists(Path.Combine(installPath, StreamlineFolderName, StreamlineInterposerName));

    /// <summary>
    /// True when a card on this PC needs NVIDIA's file (any RTX card). Null list = not read yet, or the query failed:
    /// true, the file does no harm. AMD and Intel cards use XeMFG, which doesn't need it.
    /// </summary>
    internal static bool StreamlineCardWanted(IReadOnlyList<NvidiaGpu>? gpus, bool queryFailed)
        => gpus == null || queryFailed || gpus.Any(g => g.Family != GpuFamily.NotRtx);

    public static bool HasRtxCard => StreamlineCardWanted(GpuInfoService.Cached, GpuInfoService.QueryFailed);

    /// <summary>NVIDIA's DLSS and DLSS Frame Generation DLLs, copied to <see cref="StreamlineFolderName"/> by RHI.</summary>
    internal static readonly string[] StreamlineDlssFiles = { "nvngx_dlss.dll", "nvngx_dlssg.dll" };

    /// <summary>Returns the paths of the newest <see cref="StreamlineDlssFiles"/> in RHI's DLSS cache, downloading them when needed.</summary>
    public Func<Task<IReadOnlyList<string>>>? DlssFilesProvider { get; set; }

    private volatile IReadOnlyList<string> _dlssFiles = Array.Empty<string>();

    /// <summary>The files an RTX card needs that aren't in the game's RTXMFG-Streamline folder.</summary>
    public static List<string> MissingStreamlineFiles(string installPath) =>
        StreamlineDlssFiles.Prepend(StreamlineInterposerName)
            .Where(f => !File.Exists(Path.Combine(installPath, StreamlineFolderName, f))).ToList();

    /// <summary>Gets the DLSS files ready before an install, when this game needs them. Not fatal when it fails.</summary>
    public async Task PrepareStreamlineFilesAsync(string installPath, string? installedAs)
    {
        await GpuInfoService.GetNvidiaGpusAsync().ConfigureAwait(false);
        if (WantsStreamlineFiles(installPath, installedAs)) await EnsureStreamlineDlssFilesAsync().ConfigureAwait(false);
    }

    internal async Task EnsureStreamlineDlssFilesAsync()
    {
        if (DlssFilesProvider == null) return;
        try
        {
            var files = (await DlssFilesProvider().ConfigureAwait(false)).Where(File.Exists).ToList();
            if (files.Count > 0) _dlssFiles = files; // offline: keep what an earlier call found
            if (files.Count < StreamlineDlssFiles.Length)
                _crashReporter.Log($"[Rtx40MfgService.EnsureStreamlineDlssFiles] Only {files.Count} of {StreamlineDlssFiles.Length} DLSS files available");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            _crashReporter.Log($"[Rtx40MfgService.EnsureStreamlineDlssFiles] Failed — {ex.Message}");
        }
    }

    /// <summary>True when this install should have RHI's RTXMFG-Streamline folder. Not on the UI thread.</summary>
    public bool WantsStreamlineFiles(string installPath, string? installedAs)
    {
        if (string.IsNullOrEmpty(installPath) || !IsInstalledIn(installPath, installedAs)) return false;
        // OptiScaler plugin, or HSF (which brings its own Streamline): the same installs that get no XeSS folder
        if (SkipsXessFiles(installPath, installedAs) || !HasRtxCard) return false;
        try { return FitsGamesWithoutDlssProvider?.Invoke(installPath) == true; }
        catch (InvalidOperationException ex) // the card list changed while it was read
        {
            _crashReporter.Log($"[Rtx40MfgService.WantsStreamlineFiles] '{installPath}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Stages every file of the release zip's RTXMFG-Streamline folder, replacing the staged set only once all of it is
    /// written. A zip without the folder (older releases) keeps what's staged.
    /// </summary>
    internal async Task StageStreamlineFilesAsync(ZipArchive zip)
    {
        const string folder = StreamlineFolderName + "/";
        var entries = zip.Entries
            .Select(e => (Entry: e, Path: "/" + e.FullName.Replace('\\', '/')))
            .Select(x => (x.Entry, At: x.Path.IndexOf("/" + folder, StringComparison.OrdinalIgnoreCase), x.Path))
            .Where(x => x.At >= 0 && x.Entry.Name.Length > 0)
            .Select(x => (x.Entry, Rel: x.Path[(x.At + 1 + folder.Length)..]))
            .Where(x => !x.Rel.Contains('/')) // the folder is flat; anything deeper isn't something RHI knows
            .ToList();
        if (!entries.Any(x => x.Rel.Equals(StreamlineInterposerName, StringComparison.OrdinalIgnoreCase)))
        {
            _crashReporter.Log("[Rtx40MfgService.StageStreamlineFiles] This release has no RTXMFG-Streamline folder");
            return;
        }

        var temp = StreamlineStagingDir + ".new";
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        foreach (var (entry, rel) in entries)
        {
            var dest = FileHelper.SafeCombine(temp, rel);
            if (dest == null || rel.Equals(StreamlineMarkerFile, StringComparison.OrdinalIgnoreCase)) continue;
            using var src = entry.Open();
            using var dst = File.Create(dest);
            await src.CopyToAsync(dst).ConfigureAwait(false);
        }
        if (!LooksLikeDll(Path.Combine(temp, StreamlineInterposerName)))
        {
            _crashReporter.Log("[Rtx40MfgService.StageStreamlineFiles] sl.interposer.dll in the release isn't a DLL — skipped");
            Directory.Delete(temp, recursive: true);
            return;
        }
        if (Directory.Exists(StreamlineStagingDir)) Directory.Delete(StreamlineStagingDir, recursive: true);
        Directory.Move(temp, StreamlineStagingDir);
        _crashReporter.Log($"[Rtx40MfgService.StageStreamlineFiles] Staged {entries.Count} file(s) for games without DLSS");
    }

    private static Dictionary<string, string> ReadStreamlineMarker(string marker)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(marker)) return map;
        foreach (var raw in File.ReadAllLines(marker))
        {
            var parts = raw.Trim().Split('|');
            if (parts.Length >= 2 && parts[0].Length > 0) map[parts[0]] = parts[1];
        }
        return map;
    }

    /// <summary>
    /// Copies the staged RTXMFG-Streamline files and the DLSS files into the game. Files the user put there themselves are left alone;
    /// RHI's copies are refreshed when the staged ones changed. <paramref name="recreateRemoved"/>: put back a file RHI
    /// copied before that is now missing (explicit installs only).
    /// </summary>
    public bool DeployStreamlineFiles(string installPath, bool recreateRemoved)
    {
        if (string.IsNullOrEmpty(installPath) || !IsStreamlineStagingReady || !Directory.Exists(installPath)) return false;
        var dir = Path.Combine(installPath, StreamlineFolderName);
        var marker = Path.Combine(dir, StreamlineMarkerFile);
        try
        {
            Directory.CreateDirectory(dir);
            var owned = ReadStreamlineMarker(marker);
            bool changed = false;
            foreach (var staged in Directory.GetFiles(StreamlineStagingDir).Concat(_dlssFiles))
            {
                var file = Path.GetFileName(staged);
                var dest = Path.Combine(dir, file);
                if (File.Exists(dest))
                {
                    if (!owned.TryGetValue(file, out var recorded))
                    {
                        _crashReporter.Log($"[Rtx40MfgService.DeployStreamlineFiles] Keeping the user's own '{file}' in '{dir}'");
                        continue;
                    }
                    if (SameContent(dest, staged)) continue;
                    if (!Sha256Of(dest).Equals(recorded, StringComparison.OrdinalIgnoreCase))
                    {
                        owned.Remove(file); // replaced since RHI copied it: the user's now
                        changed = true;
                        _crashReporter.Log($"[Rtx40MfgService.DeployStreamlineFiles] '{file}' in '{dir}' was replaced after RHI copied it — left alone");
                        continue;
                    }
                }
                else if (owned.ContainsKey(file) && !recreateRemoved) continue; // removed by the user

                // Through a temp name: a half-written copy (disk full) must not pass for the user's own file later
                var temp = dest + ".rhi-new";
                try
                {
                    File.Copy(staged, temp, overwrite: true);
                    File.Move(temp, dest, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                owned[file] = Sha256Of(dest);
                changed = true;
                // Recorded straight away: a copy that fails half-way still leaves RHI's files removable
                File.WriteAllLines(marker, owned.Select(kv => $"{kv.Key}|{kv.Value}"));
            }
            if (changed)
            {
                if (owned.Count > 0) File.WriteAllLines(marker, owned.Select(kv => $"{kv.Key}|{kv.Value}"));
                else if (File.Exists(marker)) File.Delete(marker);
                _crashReporter.Log($"[Rtx40MfgService.DeployStreamlineFiles] Files for games without DLSS in '{dir}'");
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[Rtx40MfgService.DeployStreamlineFiles] Failed for '{installPath}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Deletes the RTXMFG-Streamline files RHI copied (only those still unchanged), and the folder when it's empty.</summary>
    public void RemoveStreamlineFiles(string installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return;
        var dir = Path.Combine(installPath, StreamlineFolderName);
        var marker = Path.Combine(dir, StreamlineMarkerFile);
        if (!File.Exists(marker)) return; // RHI didn't create it
        try
        {
            foreach (var (file, recorded) in ReadStreamlineMarker(marker))
            {
                var p = FileHelper.SafeCombine(dir, file);
                if (p == null || !File.Exists(p)) continue;
                if (!Sha256Of(p).Equals(recorded, StringComparison.OrdinalIgnoreCase))
                {
                    _crashReporter.Log($"[Rtx40MfgService.RemoveStreamlineFiles] Keeping '{p}': it was replaced after RHI copied it");
                    continue;
                }
                File.Delete(p);
            }
            File.Delete(marker);
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            _crashReporter.Log($"[Rtx40MfgService.RemoveStreamlineFiles] Removed RHI's files from '{dir}'");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[Rtx40MfgService.RemoveStreamlineFiles] Failed for '{dir}' — {ex.Message}");
        }
    }

    /// <summary>
    /// Launch / periodic pass: games that need the folder get it, games that no longer do (DLSS Frame Generation added
    /// by an update, another API or card) lose RHI's copy. Runs in the background.
    /// </summary>
    private void ReconcileStreamlineFiles(IReadOnlyList<(string InstallPath, string InstalledAs)> installs)
    {
        if (installs.Count == 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await GpuInfoService.GetNvidiaGpusAsync().ConfigureAwait(false);
                bool dlssReady = false;
                foreach (var (path, installedAs) in installs)
                {
                    bool wanted = WantsStreamlineFiles(path, installedAs);
                    if (wanted && !dlssReady)
                    {
                        await EnsureStreamlineDlssFilesAsync().ConfigureAwait(false); // only downloaded when a game needs them
                        dlssReady = true;
                    }
                    if (wanted) DeployStreamlineFiles(path, recreateRemoved: false);
                    else RemoveStreamlineFiles(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _crashReporter.Log($"[Rtx40MfgService.ReconcileStreamlineFiles] Failed — {ex.Message}");
            }
        });
    }
}
