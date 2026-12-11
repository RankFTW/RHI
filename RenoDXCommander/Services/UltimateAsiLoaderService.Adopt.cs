// UltimateAsiLoaderService.Adopt.cs — taking over an Ultimate ASI Loader that came bundled with a mod.
//
// Many mods ship their own copy of Ultimate ASI Loader (as winmm.dll, version.dll, dinput8.dll, ...). When RHI finds
// one in a game where it hasn't installed ASI Loader itself, it takes it over:
//   - the mod's copy is kept as <name>.original (copied first, so the game is never left without a loader),
//   - RHI's staged build is copied over it, and a record with AdoptedFromMod = true is saved,
//   - from then on it updates like an RHI install, and uninstalling puts the mod's copy back (the mod's
//     <name>.ini and its plugins are left alone).
// Skipped: hidden games, names another RHI component holds, a bundled build newer than RHI's staged one,
// and a name that already has a .original (someone else's backup / sentinel). A copy that fails (game running)
// is undone and retried at the next launch.

using System.Diagnostics;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

public partial class UltimateAsiLoaderService
{
    /// <summary>A game where RHI took over a bundled ASI Loader: the card and the DLL name it sits under.</summary>
    public readonly record struct AdoptedLoader(GameCardViewModel Card, string DllName);

    /// <summary>True when the DLL's version info says it's Ultimate ASI Loader (ProductName "Ultimate-ASI-Loader").</summary>
    public static bool IsUltimateAsiLoaderFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var info = FileVersionInfo.GetVersionInfo(path);
            return IsUltimateAsiLoaderInfo(info.ProductName, info.FileDescription);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            CrashReporter.Log($"[UltimateAsiLoaderService.IsUltimateAsiLoaderFile] '{path}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>Pure part of <see cref="IsUltimateAsiLoaderFile"/> (tests).</summary>
    public static bool IsUltimateAsiLoaderInfo(string? productName, string? fileDescription)
        => (productName ?? "").Contains("Ultimate-ASI-Loader", StringComparison.OrdinalIgnoreCase)
           || (productName ?? "").Contains("Ultimate ASI Loader", StringComparison.OrdinalIgnoreCase)
           || (fileDescription ?? "").Contains("Ultimate ASI Loader", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The name of an Ultimate ASI Loader in the game folder that RHI doesn't manage yet, or null.
    /// Names held by another RHI component (<see cref="FixedRhiDllOwners"/>) are never taken.
    /// </summary>
    public string? FindUnmanagedLoader(GameCardViewModel card)
    {
        var dir = card.InstallPath;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
        if (_auxInstaller.FindRecord(card.GameName, dir, AddonType) != null) return null;

        var names = card.Is32Bit ? Win32Names : Win64Names;
        Dictionary<string, string>? owners = null;
        foreach (var name in names)
        {
            var path = FileHelper.SafeCombine(dir, name);
            if (path == null || !File.Exists(path)) continue;
            // Kept free for another mod (Cyberpunk 2077: CET's version.dll is its own ASI Loader build)
            if (ReservedDllNames.IsReserved(card.GameName, name)) continue;
            if (!IsUltimateAsiLoaderFile(path)) continue;
            owners ??= FixedRhiDllOwners(card);
            if (owners.ContainsKey(name)) continue;
            return name;
        }
        return null;
    }

    /// <summary>
    /// Finds bundled ASI Loaders in the library and takes them over (see the file header). Stages RHI's build for
    /// a bitness only when a game needs it. Returns the games taken over, so the caller can update the UI state.
    /// </summary>
    public async Task<List<AdoptedLoader>> AdoptBundledLoadersAsync(IReadOnlyList<GameCardViewModel> cards)
    {
        var adopted = new List<AdoptedLoader>();
        var found = new List<AdoptedLoader>();
        foreach (var card in cards.ToList())
        {
            if (card.IsHidden || string.IsNullOrEmpty(card.InstallPath)) continue;
            try
            {
                var name = FindUnmanagedLoader(card);
                if (name != null) found.Add(new AdoptedLoader(card, name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.AdoptBundledLoaders] Scan of '{card.GameName}' failed — {ex.Message}");
            }
        }
        if (found.Count == 0) return adopted;
        HashSet<string> declined;
        lock (DeclinedLock) declined = LoadDeclined();
        found.RemoveAll(f => declined.Contains(NormalizePath(Path.Combine(f.Card.InstallPath!, f.DllName))));
        if (found.Count == 0) return adopted;

        foreach (var is32 in found.Select(f => f.Card.Is32Bit).Distinct().ToList())
        {
            if (is32 ? IsStagingReady32 : IsStagingReady64) continue;
            try { await EnsureStagingAsync(is32).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.AdoptBundledLoaders] Staging ({(is32 ? "32" : "64")}-bit) failed — {ex.Message}");
            }
        }

        foreach (var f in found)
            if (TryAdopt(f.Card, f.DllName)) adopted.Add(f);
        return adopted;
    }

    /// <summary>
    /// Undoes takeovers of a name that's kept free for another mod (<see cref="ReservedDllNames"/>; 2.9.6.8 took over
    /// Cyber Engine Tweaks' version.dll in Cyberpunk 2077): the mod's own copy goes back, the record is removed and the
    /// file is remembered so it isn't taken over again. Returns the cards given back, so the caller can update the UI.
    /// </summary>
    public List<GameCardViewModel> ReleaseReservedAdoptions(IReadOnlyList<GameCardViewModel> cards)
    {
        var released = new List<GameCardViewModel>();
        foreach (var card in cards.ToList())
        {
            if (string.IsNullOrEmpty(card.InstallPath) || ReservedDllNames.For(card.GameName).Count == 0) continue;
            var record = _auxInstaller.FindRecord(card.GameName, card.InstallPath, AddonType);
            if (record is not { AdoptedFromMod: true } || !ReservedDllNames.IsReserved(card.GameName, record.InstalledAs)) continue;
            var dllPath = FileHelper.SafeCombine(record.InstallPath, record.InstalledAs);
            if (dllPath == null) continue;
            try
            {
                if (!TryRestoreAdopted(record, dllPath))
                {
                    _crashReporter.Log($"[UltimateAsiLoaderService.ReleaseReservedAdoptions] '{card.GameName}': no '{record.InstalledAs}.original' to put back — leaving the file, dropping the record");
                    RememberDeclined(dllPath);
                }
                _auxInstaller.RemoveRecord(record);
                released.Add(card);
                _crashReporter.Log($"[UltimateAsiLoaderService.ReleaseReservedAdoptions] '{card.GameName}': gave '{record.InstalledAs}' back — {ReservedDllNames.Explain(card.GameName, record.InstalledAs)}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Usually the game is running: try again next launch
                _crashReporter.Log($"[UltimateAsiLoaderService.ReleaseReservedAdoptions] '{card.GameName}': couldn't put '{record.InstalledAs}' back (game running?) — {ex.Message}");
            }
        }
        return released;
    }

    private bool TryAdopt(GameCardViewModel card, string dllName)
    {
        var dir = card.InstallPath!;
        var src = Path.Combine(card.Is32Bit ? _stagingDir32 : _stagingDir64, DefaultDllName);
        var dest = FileHelper.SafeCombine(dir, dllName);
        if (dest == null || !File.Exists(src) || !File.Exists(dest)) return false;
        var backup = dest + ".original";
        if (File.Exists(backup))
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.Adopt] '{card.GameName}': '{dllName}.original' already exists — leaving the bundled ASI Loader alone");
            return false;
        }

        var bundled = ParseLoaderVersion(dest);
        var staged = ParseLoaderVersion(src);
        if (bundled != null && staged != null && bundled > staged)
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.Adopt] '{card.GameName}': bundled ASI Loader {bundled} is newer than RHI's {staged} — not taking it over yet");
            return false;
        }

        try
        {
            File.Copy(dest, backup, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[UltimateAsiLoaderService.Adopt] '{card.GameName}': couldn't back up '{dllName}' — {ex.Message}");
            return false;
        }

        try
        {
            File.Copy(src, dest, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Usually the game is running: drop the backup and try again next launch
            _crashReporter.Log($"[UltimateAsiLoaderService.Adopt] '{card.GameName}': couldn't replace '{dllName}' (game running?) — {ex.Message}");
            try { File.Delete(backup); }
            catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException)
            {
                _crashReporter.Log($"[UltimateAsiLoaderService.Adopt] '{card.GameName}': couldn't remove '{dllName}.original' — {ex2.Message}");
            }
            return false;
        }

        _auxInstaller.SaveAuxRecord(new AuxInstalledRecord
        {
            GameName       = card.GameName,
            InstallPath    = dir,
            Store          = card.Source ?? "",
            AddonType      = AddonType,
            InstalledAs    = dllName,
            InstalledAt    = DateTime.UtcNow,
            SourceUrl      = GitHubApiUrl,
            AdoptedFromMod = true,
        });
        _crashReporter.Log($"[UltimateAsiLoaderService.Adopt] '{card.GameName}': took over bundled ASI Loader '{dllName}' ({bundled?.ToString() ?? "unknown version"} → {staged?.ToString() ?? "staged"}), mod's copy kept as '{dllName}.original'");
        return true;
    }

    private static Version? ParseLoaderVersion(string path)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path).FileVersion?.Split(' ', '+')[0].Trim();
            return Version.TryParse(v, out var ver) ? ver : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Uninstall of a taken-over loader: RHI's copy is replaced by the mod's own (&lt;name&gt;.original), and the
    /// mod's &lt;name&gt;.ini stays. Returns false when the backup is missing (caller falls back to a normal uninstall).
    /// </summary>
    private bool TryRestoreAdopted(AuxInstalledRecord record, string dllPath)
    {
        var backup = dllPath + ".original";
        if (!File.Exists(backup) || new FileInfo(backup).Length == 0) return false;
        File.Move(backup, dllPath, overwrite: true);
        RememberDeclined(dllPath);
        _crashReporter.Log($"[UltimateAsiLoaderService.Uninstall] Put the mod's own ASI Loader back as '{record.InstalledAs}' in '{record.InstallPath}'");
        return true;
    }

    // ── Loaders the user gave back to their mod (never taken over again) ─────

    private static readonly object DeclinedLock = new();
    private static string DeclinedFile => RhiPaths.Combine("ual_adopt_declined.txt");

    private static string NormalizePath(string path) => path.Replace('/', '\\').TrimEnd('\\');

    private static HashSet<string> LoadDeclined()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(DeclinedFile))
                foreach (var line in File.ReadAllLines(DeclinedFile))
                    if (!string.IsNullOrWhiteSpace(line)) set.Add(NormalizePath(line.Trim()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[UltimateAsiLoaderService.LoadDeclined] {ex.Message}");
        }
        return set;
    }

    private static void RememberDeclined(string dllPath)
    {
        lock (DeclinedLock)
        {
            var set = LoadDeclined();
            if (!set.Add(NormalizePath(dllPath))) return;
            try { File.WriteAllLines(DeclinedFile, set); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[UltimateAsiLoaderService.RememberDeclined] {ex.Message}");
            }
        }
    }

    /// <summary>Installing ASI Loader by hand in a game clears its "given back to the mod" mark.</summary>
    private static void ForgetDeclined(string installPath)
    {
        lock (DeclinedLock)
        {
            var set = LoadDeclined();
            var prefix = NormalizePath(installPath) + "\\";
            if (set.RemoveWhere(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) == 0) return;
            try { File.WriteAllLines(DeclinedFile, set); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[UltimateAsiLoaderService.ForgetDeclined] {ex.Message}");
            }
        }
    }
}
