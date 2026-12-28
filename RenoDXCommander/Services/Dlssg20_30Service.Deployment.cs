using System.Security.Cryptography;
using System.Text;

namespace RenoDXCommander.Services;

public partial class Dlssg20_30Service
{
    internal enum ChangeResult { Done, DownloadFailed, Replaced, Unverified, Occupied, Busy, Failed }

    private readonly object _deployLock = new();
    private readonly SemaphoreSlim _stageLock = new(1, 1);

    // Keep the last removed INI outside the download cache. Two stores can have
    // different settings for the same game, and a reinstall may change proxy names.
    private string SavedIniPath(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder.Replace('/', Path.DirectorySeparatorChar))).ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        return Path.Combine(Path.GetDirectoryName(_stagingDir)!, "dlssg2030-settings", id + ".ini");
    }

    private static string? SlotPath(string folder, string name) =>
        Path.GetFileName(name) == name && name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? FileHelper.SafeCombine(folder, name) : null;

    // The recorded name and sentinel describe the slot, not the bytes currently occupying it.
    internal static bool IsOwnProxy(string folder, string proxy, string? staged)
    {
        if (!File.Exists(proxy) || new FileInfo(proxy).Length == 0) return false;
        var hash = Path.Combine(folder, ModFolderName, ProxyHashFile);
        if (File.Exists(hash) && HashOf(proxy).Equals(File.ReadAllText(hash).Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        return staged != null && File.Exists(staged) && FileHelper.FilesAreEqual(proxy, staged);
    }

    private static void CheckSlot(string path)
    {
        foreach (var file in new[] { path, path + ".original" })
        {
            if (Directory.Exists(file) || new FileInfo(file).LinkTarget != null)
                throw new IOException($"Unexpected directory or link at '{file}'");
            if (!File.Exists(file)) continue;
            if (new FileInfo(file).IsReadOnly) throw new UnauthorizedAccessException(file);
            if (InstallFolderMover.TryOpenExclusiveError(file) is { } error) throw error;
        }
    }

    private bool OwnsSlot(string folder, string name, string slot)
    {
        if (!File.Exists(slot)) return File.Exists(slot + ".original");
        if (IsOwnProxy(folder, slot, StagedProxyPath(name))) return true;
        // Before 0.4 the same loose version.dll was deployed under several names.
        var legacy = Path.Combine(_stagingDir, "version.dll");
        return !File.Exists(Path.Combine(folder, ModFolderName, ProxyHashFile))
            && File.Exists(legacy) && new FileInfo(legacy).Length > 0 && FileHelper.FilesAreEqual(slot, legacy);
    }

    private static void RestoreSlot(InstallFileTransaction tx, string slot)
    {
        var backup = slot + ".original";
        if (new FileInfo(backup).Length == 0) tx.Remove(slot);
        else tx.Copy(backup, slot);
        tx.Remove(backup);
    }

    internal async Task<ChangeResult> InstallSelectedAsync(string folder, string name, string? previous)
    {
        if (!IsStagingReady || HasUpdate) await EnsureStagingAsync().ConfigureAwait(false);
        return Deploy(folder, name, previous);
    }

    public bool Install(string installPath, string dllName, bool replacesOwnCopy = false) =>
        Deploy(installPath, dllName, replacesOwnCopy ? dllName : null) == ChangeResult.Done;

    public string? Update(string installPath, string installedAs, string? gameName = null)
    {
        if (string.IsNullOrEmpty(installPath) || string.IsNullOrEmpty(installedAs)) return null;
        lock (_deployLock)
        {
            var name = IsSupportedProxyName(installedAs) ? installedAs : PickFreeProxyName(installPath, gameName);
            return name != null && Deploy(installPath, name, installedAs) == ChangeResult.Done ? name : null;
        }
    }

    internal ChangeResult Deploy(string folder, string name, string? previous)
    {
        lock (_deployLock)
            return Change(folder, previous, name);
    }

    public bool Uninstall(string installPath, string? installedAs) =>
        Remove(installPath, installedAs) == ChangeResult.Done;

    internal ChangeResult Remove(string folder, string? previous)
    {
        lock (_deployLock)
            return Change(folder, previous, null);
    }

    private ChangeResult Change(string folder, string? previous, string? name)
    {
        var tx = new InstallFileTransaction(message => _crashReporter.Log(message), "fg");
        try
        {
            var result = Apply(tx, folder, previous, name);
            if (result != ChangeResult.Done)
            {
                _crashReporter.Log($"[Dlssg20_30Service.Change] '{folder}' {previous} -> {name}: {result}");
                return result; // all refusals precede the first mutation
            }
            tx.Commit();
            if (name == null) RemoveEmptyFolders(Path.Combine(folder, ModFolderName));
            _crashReporter.Log($"[Dlssg20_30Service.Change] '{folder}' {previous} -> {name ?? "removed"}");
            return ChangeResult.Done;
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[Dlssg20_30Service.Change] '{folder}' — {ex.Message}");
            try { tx.Rollback(); }
            catch (AggregateException rollback)
            {
                _crashReporter.Log($"[Dlssg20_30Service.Change] Rollback incomplete — {rollback.Message}");
                return ChangeResult.Failed;
            }
            return ex is IOException && (ex.HResult & 0xffff) is 32 or 33 ? ChangeResult.Busy : ChangeResult.Failed;
        }
    }

    internal ChangeResult Apply(InstallFileTransaction tx, string folder, string? previous, string? name)
    {
        if (!Directory.Exists(folder)) return ChangeResult.Failed;
        var mod = Path.Combine(folder, ModFolderName);
        var ini = Path.Combine(folder, IniFileName);
        if (new DirectoryInfo(mod).LinkTarget != null || File.Exists(mod)
            || new FileInfo(ini).LinkTarget != null || Directory.Exists(ini)) return ChangeResult.Occupied;

        // Never traverse a directory link during package replacement or cleanup.
        var files = PackageFiles(mod).ToArray();
        if (files.Any(f => new FileInfo(f).IsReadOnly) || (File.Exists(ini) && new FileInfo(ini).IsReadOnly))
            throw new UnauthorizedAccessException($"Read-only FG Unlock files in '{folder}'");
        string? old = null;
        bool same = name != null && name.Equals(previous, StringComparison.OrdinalIgnoreCase);
        if (previous != null)
        {
            old = SlotPath(folder, previous);
            if (old == null) return ChangeResult.Unverified;
            CheckSlot(old);
            if (!OwnsSlot(folder, previous, old))
            {
                var hashPath = Path.Combine(mod, ProxyHashFile);
                if (File.Exists(old) && File.Exists(hashPath))
                {
                    var recorded = File.ReadAllText(hashPath).Trim();
                    if (recorded.Length == 64 && recorded.All(Uri.IsHexDigit)) return ChangeResult.Replaced;
                }
                return ChangeResult.Unverified;
            }
            if (!same && !File.Exists(old + ".original")) return ChangeResult.Unverified;
        }

        if (name == null)
        {
            if (old == null) return ChangeResult.Unverified;
            if (File.Exists(ini)) tx.Copy(ini, SavedIniPath(folder));
            RestoreSlot(tx, old);
            tx.Remove(ini);
            foreach (var file in files) tx.Remove(file);
            return ChangeResult.Done;
        }

        if (!IsStagingReady || HasUpdate || StagedProxyPath(name) is not { } source
            || !File.Exists(source) || new FileInfo(source).Length == 0) return ChangeResult.DownloadFailed;
        if (SlotPath(folder, name) is not { } target) return ChangeResult.Failed;
        CheckSlot(target);
        if (!same && File.Exists(target + ".original")) return ChangeResult.Occupied;
        bool hadTarget = File.Exists(target);
        // An empty pre-existing file cannot be represented by a zero-byte ownership marker.
        if (!same && hadTarget && (old != null || new FileInfo(target).Length == 0)) return ChangeResult.Occupied;
        var oldHash = old != null && File.Exists(old) ? HashOf(old) : null;

        // Keep all replacements reversible until the last move. Prepare the proxy before
        // restoring the old slot so neither a failed copy nor a locked backup loses it.
        var backup = target + ".original";
        if (!File.Exists(backup))
        {
            if (!same && File.Exists(target) && !FileHelper.FilesAreEqual(target, source))
                tx.Copy(target, backup);
            else tx.Replace(backup, tmp => File.WriteAllBytes(tmp, []));
        }
        // Restore only valid managed settings, using the current release for new keys and runtime paths.
        var settings = previous == null && !File.Exists(ini) ? SavedIniPath(folder) : ini;
        tx.Replace(ini, tmp => DeployIniFrom(Path.Combine(_pkgDir, IniFileName), tmp, settings));
        DeployModFolder(folder, tx);
        var hash = HashOf(source);
        tx.Replace(Path.Combine(mod, ProxyHashFile), tmp => File.WriteAllText(tmp, hash));
        tx.Replace(target, tmp =>
        {
            File.Copy(source, tmp);
            if (HashOf(tmp) != hash) throw new IOException($"Failed to verify '{target}'");
            // A large runtime package may take a while to copy. Recheck both slots
            // before retiring the original proxy or installing over an occupied path.
            if (old != null)
            {
                CheckSlot(old);
                if ((File.Exists(old) ? HashOf(old) : null) != oldHash)
                    throw new IOException($"Proxy changed during installation: {old}");
            }
            if (!same && (File.Exists(target) != hadTarget || (hadTarget &&
                !FileHelper.FilesAreEqual(target, new FileInfo(backup).Length == 0 ? source : backup))))
                throw new IOException($"Destination changed during installation: {target}");
            if (old != null && !same) RestoreSlot(tx, old);
        });
        return ChangeResult.Done;
    }

    private void RemoveEmptyFolders(string path)
    {
        try
        {
            if (!Directory.Exists(path) || new DirectoryInfo(path).LinkTarget != null) return;
            foreach (var child in Directory.EnumerateDirectories(path)) RemoveEmptyFolders(child);
            if (!Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _crashReporter.Log($"[Dlssg20_30Service.RemoveEmptyFolders] {ex.Message}"); }
    }

    private static IEnumerable<string> PackageFiles(string folder)
    {
        if (!Directory.Exists(folder)) yield break;
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException(entry.FullName);
            if (entry is DirectoryInfo)
            {
                foreach (var file in PackageFiles(entry.FullName)) yield return file;
            }
            else yield return entry.FullName;
        }
    }
}
