// GAC link names are shared by XNA games. A path or a saved card alone never grants ownership.
using System.Security.Cryptography;
using System.Text.Json;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class AuxInstallService
{
    private static readonly SemaphoreSlim GacGate = new(1, 1);

    private static ReShadeInstallRefusedException GacConflict(string path) =>
        new(L("RHI couldn't verify the GAC ReShade file or link at {0}. Check the file before retrying.", path));

    private static string GacDllPath(string folder, string name)
    {
        if (!Directory.Exists(folder) || !DllOverrideConstants.CommonDllNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            throw GacConflict(Path.Combine(folder, name));
        return FileHelper.SafeCombine(folder, name) ?? throw GacConflict(name);
    }

    private static bool TargetsGacFile(string link, string target, string expected)
    {
        static string Normal(string path)
        {
            path = path.Replace('/', '\\');
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path[8..];
            return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        }
        var parent = Path.GetDirectoryName(Path.GetFullPath(link))!;
        return Path.GetFullPath(Normal(target), parent)
            .Equals(Path.GetFullPath(Normal(expected)), StringComparison.OrdinalIgnoreCase);
    }

    // File.Exists hides access failures and cannot reliably distinguish a dangling link from an empty slot.
    private static FileAttributes? GacAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
    }

    private static bool CheckGacLink(string path, string expected)
    {
        if (new FileInfo(path).LinkTarget is { } target)
        {
            if (!TargetsGacFile(path, target, expected) || Directory.Exists(path)) throw GacConflict(path);
            return true;
        }
        if (GacAttributes(path) != null) throw GacConflict(path);
        return false;
    }

    private static bool CheckGacFile(string path, bool changing = true)
    {
        if (new FileInfo(path).LinkTarget != null) throw GacConflict(path);
        if (GacAttributes(path) is not { } attrs) return false;
        if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) throw GacConflict(path);
        if (changing)
        {
            using var probe = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        return true;
    }

    private static string GacHash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    // ReShade modifies INIs itself. Keep a changed INI on removal. Only revert our exact output.
    private sealed record GacReceipt(string Dll, string DllHash, string? IniHash, byte[]? OriginalIni);

    private sealed class GacFiles
    {
        internal readonly string Dll, Ini, DllLink, IniLink, Receipt;
        internal readonly bool LinkedDll, LinkedIni, HasDll, HasIni;
        internal readonly GacReceipt? Saved;

        internal GacFiles(string game, string gac, string name, bool changeIni)
        {
            Dll = GacDllPath(game, name);
            DllLink = GacDllPath(gac, name);
            Ini = Path.Combine(game, "ReShade.ini");
            IniLink = Path.Combine(gac, "ReShade.ini");
            Receipt = Path.Combine(game, ".rhi-gac.json");

            LinkedDll = CheckGacLink(DllLink, Dll);
            LinkedIni = CheckGacLink(IniLink, Ini);
            HasDll = CheckGacFile(Dll);
            HasIni = CheckGacFile(Ini, changeIni);
            if (CheckGacFile(Receipt))
            {
                try { Saved = JsonSerializer.Deserialize<GacReceipt>(File.ReadAllText(Receipt)); }
                catch (JsonException) { throw GacConflict(Receipt); }
                if (Saved == null || !name.Equals(Saved.Dll, StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrEmpty(Saved.DllHash)) throw GacConflict(Receipt);
            }
            if (HasDll)
            {
                // A size match alone is not evidence on a destructive path. Legacy installs have
                // no receipt, so require a matching link and ReShade-specific content markers.
                if ((!LinkedDll && Saved == null) || CustomDllService.IsCustomDllFile(game, name) ||
                    (Saved != null ? GacHash(Dll) != Saved.DllHash
                        : !FileHelper.FileContainsAsciiMarkers(Dll, s_reshadeMarker, s_reshadeSecondaryMarkers)))
                    throw GacConflict(Dll);
            }
        }
    }

    // Keep originals beside their destinations until the last required operation succeeds,
    // including the awaited shader sync. Renaming a link preserves its exact relative target.
    private sealed class GacChange : IDisposable
    {
        internal readonly InstallFileTransaction Files = new(CrashReporter.Log, "gac");
        private bool _committed;

        internal GacChange()
        {
            if (!GacGate.Wait(0))
                throw new ReShadeInstallRefusedException(L("GAC ReShade is busy. Try again when the current operation finishes."));
        }

        internal void Commit()
        {
            _committed = true;
            Files.Commit();
        }

        public void Dispose()
        {
            try
            {
                if (!_committed) Files.Rollback();
            }
            finally { GacGate.Release(); }
        }
    }

    internal static async Task InstallGacSymlinkAsync(
        string gameName, string gameInstallPath, string gacDirectory, string dllFileName, string source,
        Func<Task> finish, string? screenshotSavePath = null, string? overlayHotkey = null,
        string? screenshotHotkey = null, bool mergeIni = true, bool updateOnly = false,
        Action<string, string>? createLink = null)
    {
        if (HasBridgeReShade(gameInstallPath)) throw new ReShadeInstallRefusedException(BridgeReShadeMessage);
        using var change = new GacChange();
        var f = new GacFiles(gameInstallPath, gacDirectory, dllFileName, mergeIni);
        if (updateOnly && (!f.LinkedDll || !f.LinkedIni)) throw GacConflict(gacDirectory);
        if (!f.LinkedDll && FindGacReShadeDll(gameInstallPath, gacDirectory) is { } other)
            throw GacConflict(other);
        if (ReShadeTargetBlockedReason(gameName, gameInstallPath, dllFileName) is { } reason)
            throw new ReShadeInstallRefusedException(reason);
        if (!CheckGacFile(source, false) || new FileInfo(source).Length == 0) throw GacConflict(source);

        var iniHash = f.Saved?.IniHash;
        var original = f.Saved?.OriginalIni;
        if (mergeIni || !f.HasIni)
        {
            var previous = f.HasIni ? File.ReadAllBytes(f.Ini) : null;
            if (f.HasIni)
            {
                if (iniHash == null || GacHash(f.Ini) != iniHash) original = previous;
                change.Files.TakeExisting(f.Ini);
            }
            using (var output = File.Open(f.Ini, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                change.Files.Created(f.Ini);
                if (previous != null) output.Write(previous);
            }
            if (mergeIni && File.Exists(RsIniPath))
                MergeRsIni(gameInstallPath, screenshotSavePath, overlayHotkey, screenshotHotkey, gameName);
            ApplyIniBasePath(f.Ini, gameInstallPath);
            iniHash = GacHash(f.Ini);
        }

        change.Files.Copy(source, f.Dll);

        void Link(string path, string target)
        {
            if (createLink == null) File.CreateSymbolicLink(path, target);
            else createLink(path, target);
            change.Files.Created(path);
            if (!CheckGacLink(path, target)) throw GacConflict(path);
        }

        if (!f.LinkedDll) Link(f.DllLink, f.Dll);
        if (!f.LinkedIni) Link(f.IniLink, f.Ini);
        var receipt = new GacReceipt(dllFileName, GacHash(f.Dll), iniHash, original);
        change.Files.Replace(f.Receipt, tmp => File.WriteAllText(tmp, JsonSerializer.Serialize(receipt)));
        await finish().ConfigureAwait(false);
        change.Commit();
        CrashReporter.Log($"[AuxInstallService.InstallGacSymlink] Installed '{f.DllLink}' and '{f.IniLink}' for '{gameInstallPath}'");
    }

    public static void UninstallGacSymlink(string gameInstallPath, string gacDirectory, string dllFileName,
        bool removeIni = true)
    {
        if (HasBridgeReShade(gameInstallPath)) throw new ReShadeInstallRefusedException(BridgeReShadeMessage);
        using var change = new GacChange();
        var f = new GacFiles(gameInstallPath, gacDirectory, dllFileName, removeIni);
        if (!f.LinkedDll) throw GacConflict(f.DllLink);

        change.Files.TakeExisting(f.DllLink);
        if (f.LinkedIni) change.Files.TakeExisting(f.IniLink);
        if (f.HasDll) change.Files.TakeExisting(f.Dll);
        if (removeIni && f.LinkedIni && f.HasIni && f.Saved?.IniHash is { } hash && GacHash(f.Ini) == hash)
        {
            change.Files.TakeExisting(f.Ini);
            if (f.Saved.OriginalIni is { } original)
            {
                using var output = File.Open(f.Ini, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                change.Files.Created(f.Ini);
                output.Write(original);
            }
        }
        if (f.Saved != null) change.Files.TakeExisting(f.Receipt);
        change.Commit();
        CrashReporter.Log($"[AuxInstallService.UninstallGacSymlink] Removed '{f.DllLink}' for '{gameInstallPath}'");
    }

    /// <summary>
    /// The ReShade DLL a GAC symlink install really uses: the name in <paramref name="gacDirectory"/> that
    /// links to the same name in the game folder, where that file is ReShade. Null when there's none.
    /// Another ReShade file in the game folder (an old dxgi.dll) isn't loaded by the game.
    /// </summary>
    public static string? FindGacReShadeDll(string gameInstallPath, string gacDirectory) =>
        FindGacReShadeDll(gameInstallPath, gacDirectory, p => new FileInfo(p).LinkTarget, IsReShadeFileStrict);

    internal static string? FindGacReShadeDll(string gameInstallPath, string gacDirectory,
        Func<string, string?> linkTarget, Func<string, bool> isReShade)
    {
        foreach (var name in DllOverrideConstants.CommonDllNames)
        {
            try
            {
                var gameFile = Path.Combine(gameInstallPath, name);
                var link = Path.Combine(gacDirectory, name);
                if (linkTarget(link) is { } target
                    && TargetsGacFile(link, target, gameFile)
                    && isReShade(gameFile))
                    return name;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                CrashReporter.Log($"[AuxInstallService.FindGacReShadeDll] Couldn't read '{name}' in '{gacDirectory}' — {ex.Message}");
            }
        }
        return null;
    }

    /// <summary>
    /// Writes or updates the [INSTALL] section in the given reshade.ini file,
    /// setting BasePath to the specified game directory.
    /// </summary>
    private static void ApplyIniBasePath(string iniFilePath, string basePath)
    {
        var ini = File.Exists(iniFilePath)
            ? ParseIni(File.ReadAllLines(iniFilePath))
            : new Dictionary<string, OrderedDict>(StringComparer.OrdinalIgnoreCase);

        const string section = "INSTALL";

        if (!ini.ContainsKey(section))
            ini[section] = new OrderedDict();

        ini[section]["BasePath"] = basePath;

        WriteIni(iniFilePath, ini);
    }
}
