// OptiScalerService.FileSafety.cs — helpers that keep the game's files safe when an OptiScaler install,
// update, rename or uninstall fails or replaces another build.

using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

public partial class OptiScalerService
{
    /// <summary>The FSR frame generation folder 0.9 builds put in the game's root. Only OptiScaler ships it.</summary>
    private const string D3D12FolderName = "D3D12_Optiscaler";

    // ── Read-only / locked files ──────────────────────────────────────────────

    /// <summary>
    /// Clears the read-only flag (older RHI versions and some users set it on OptiScaler.ini): deleting or
    /// overwriting a read-only file throws and stopped install, update and uninstall halfway.
    /// </summary>
    internal static void ClearReadOnly(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var attrs = File.GetAttributes(path);
            if (!attrs.HasFlag(FileAttributes.ReadOnly)) return;
            File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            CrashReporter.Log($"[OptiScalerService.ClearReadOnly] '{path}' was read-only");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.ClearReadOnly] '{path}' — {ex.Message}");
        }
    }

    /// <summary>True when the file is absent or can be opened for writing (a DLL a running game has loaded can't).</summary>
    internal static bool CanReplaceFile(string path)
    {
        if (!File.Exists(path)) return true;
        ClearReadOnly(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.CanReplaceFile] '{path}' can't be changed — {ex.Message}");
            return false;
        }
    }

    // ── Install: undo after a failure ─────────────────────────────────────────

    /// <summary>A root file an install copied, and what was there before it.</summary>
    internal sealed record DeployedFile(string Path, bool HadFile, bool HadOriginal, bool ReplacedOwn);

    /// <summary>
    /// Backs up what is at <paramref name="dest"/> (.original sentinel pattern) and copies <paramref name="source"/>
    /// over it. <paramref name="existingIsOwn"/>: the file there is OptiScaler's own older copy, never the game's.
    /// Added to <paramref name="deployed"/> once the backup is in place, so a failed copy can be undone.
    /// </summary>
    internal static void DeployFile(string source, string dest, List<DeployedFile> deployed, bool existingIsOwn = false)
    {
        bool hadFile = File.Exists(dest);
        bool hadOriginal = File.Exists(dest + ".original");
        AuxInstallService.SentinelBackupReplacingOwn(dest, existingIsOwn);
        deployed.Add(new DeployedFile(dest, hadFile, hadOriginal, hadFile && existingIsOwn));
        File.Copy(source, dest, overwrite: true);
    }

    /// <summary>
    /// Failed install: takes out the root files this install added and puts back the game files it backed up.
    /// Files of an OptiScaler that was already there (reinstall) stay, and so do backups from before this install.
    /// </summary>
    internal static void UndoDeployedFiles(List<DeployedFile> deployed)
    {
        foreach (var f in Enumerable.Reverse(deployed))
        {
            try
            {
                if (!f.HadOriginal && !f.ReplacedOwn)
                {
                    AuxInstallService.SentinelRestore(f.Path);
                    RhiInstallManifest.RemoveSharedFileOwner(Path.GetDirectoryName(f.Path)!, Path.GetFileName(f.Path), AddonType);
                }
                if (!f.HadFile && File.Exists(f.Path)) File.Delete(f.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[OptiScalerService.UndoDeployedFiles] '{f.Path}' — {ex.Message}");
            }
        }
        if (deployed.Count > 0)
            CrashReporter.Log($"[OptiScalerService.UndoDeployedFiles] Install failed: undid {deployed.Count} root file(s)");
    }

    /// <summary>
    /// Failed install: gives ReShade its name back after install step 4 renamed it to ReShade64.dll. Left alone when
    /// another file has that name (OptiScaler's DLL couldn't be removed).
    /// </summary>
    private void UndoReShadeCoexistRename(GameCardViewModel card, string oldName, string? cardFileBefore)
    {
        try
        {
            var coexistPath = Path.Combine(card.InstallPath, ReShadeCoexistName);
            var oldPath = Path.Combine(card.InstallPath, oldName);
            if (!File.Exists(coexistPath) || File.Exists(oldPath))
            {
                CrashReporter.Log($"[OptiScalerService.UndoReShadeCoexistRename] {card.GameName}: ReShade not renamed back to '{oldName}' (name in use, or {ReShadeCoexistName} is gone)");
                return;
            }
            File.Move(coexistPath, oldPath);
            var rsRecord = _auxInstaller.FindRecord(card.GameName, card.InstallPath, AuxInstallService.TypeReShade)
                        ?? _auxInstaller.FindRecord(card.GameName, card.InstallPath, AuxInstallService.TypeReShadeNormal);
            if (rsRecord != null)
            {
                rsRecord.InstalledAs = oldName;
                _auxInstaller.SaveAuxRecord(rsRecord);
            }
            card.RsInstalledFile = cardFileBefore;
            if (card.RsRecord != null) card.RsRecord.InstalledAs = oldName;
            CrashReporter.Log($"[OptiScalerService.UndoReShadeCoexistRename] {card.GameName}: ReShade is '{oldName}' again (install failed)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.UndoReShadeCoexistRename] {card.GameName}: {ex.Message}");
        }
    }

    // ── Install over an OptiScaler with another DLL name ──────────────────────

    /// <summary>
    /// True when <paramref name="dllName"/> is there and is OptiScaler: rhi_install.txt says RHI installed it under that
    /// name (forks and custom builds can carry other version info), or the file itself says so.
    /// </summary>
    internal static bool IsInstalledOsDll(string gameDir, string dllName, RhiInstallManifest? manifest)
    {
        var path = FileHelper.SafeCombine(gameDir, dllName);
        if (path == null || !File.Exists(path)) return false;
        return (manifest != null && manifest.Component.Equals(AddonType, StringComparison.OrdinalIgnoreCase)
                && manifest.InstalledAs.Equals(dllName, StringComparison.OrdinalIgnoreCase)
                && OtherProxyProduct(path) == null)
            || IsOptiScalerFileStatic(path);
    }

    /// <summary>
    /// Installing over an OptiScaler that has another DLL name than <paramref name="wantedName"/>: true = keep the
    /// installed name (nothing asks for another one), false = the old DLL is replaced by one with the wanted name.
    /// Vulkan games always need the wanted name (dxgi.dll doesn't load there).
    /// </summary>
    internal static bool KeepsInstalledDllName(string gameName, string installedName, bool hasNameOverride, GraphicsApiType api) =>
        !hasNameOverride && api != GraphicsApiType.Vulkan && !ReservedDllNames.IsReserved(gameName, installedName);

    /// <summary>Deletes the DLL an install replaced under another name, and puts the game's own file back at that name.</summary>
    private static void RemoveReplacedDll(string gameDir, string oldName)
    {
        var path = Path.Combine(gameDir, oldName);
        try
        {
            File.Delete(path);
            RestoreOriginalIfExists(path);
            CrashReporter.Log($"[OptiScalerService.RemoveReplacedDll] Removed the old OptiScaler '{oldName}' in '{gameDir}'");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.RemoveReplacedDll] '{path}' — {ex.Message}");
        }
    }

    // ── Rename ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Renames OptiScaler's installed DLL. A file already at <paramref name="dest"/> is kept as its .original (absent =
    /// 0-byte sentinel), and the game's own file at the old name comes back. False (nothing changed) when the file at
    /// the new name can't be backed up because it already has a .original. Throws, with the new name put back as it
    /// was, when the DLL can't be moved.
    /// </summary>
    internal static bool RenameDeployedDll(string source, string dest)
    {
        bool hadOriginal = File.Exists(dest + ".original");
        AuxInstallService.SentinelBackup(dest);
        if (File.Exists(dest)) return false;
        try { File.Move(source, dest); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!hadOriginal) AuxInstallService.SentinelRestore(dest);
            throw;
        }
        AuxInstallService.SentinelRestore(source);
        return true;
    }

    // ── Files a new build no longer has ───────────────────────────────────────

    /// <summary>
    /// After an install / update copied the new build: removes the root files the previous build put there and the new
    /// one doesn't have, and restores the game's own copies. Only files with a .original are touched (the others can't
    /// be told from the game's), never the main DLL, the ini, the shared DLSS DLLs or another component's files.
    /// Returns the names that couldn't be removed, to be kept in rhi_install.txt for the next uninstall.
    /// </summary>
    internal static List<string> RemoveDroppedFiles(string gameDir, RhiInstallManifest? previous, IReadOnlyCollection<string> newFiles)
    {
        var kept = new List<string>();
        if (previous == null || !HasOptiScalerFileList(previous)) return kept;
        var skip = new HashSet<string>(newFiles, StringComparer.OrdinalIgnoreCase)
        {
            previous.InstalledAs, IniFileName, DlssDllFileName, DlssdDllFileName, DlssgDllFileName, "nvngx_dlssnr.dll",
        };
        skip.UnionWith(LumaService.FilesListedIn(gameDir)); // Luma still needs them; its uninstall restores the game's
        foreach (var name in previous.Files)
        {
            if (!skip.Add(name)) continue;
            var path = FileHelper.SafeCombine(gameDir, name);
            if (path == null || !File.Exists(path + ".original")) continue;
            if (CustomDllService.IsCustomDllFile(gameDir, name)
                || previous.Components.Values.Any(c => c.Files.Contains(name, StringComparer.OrdinalIgnoreCase))
                || (previous.SharedFiles.TryGetValue(name, out var owners)
                    && owners.Any(o => !o.Equals(AddonType, StringComparison.OrdinalIgnoreCase))))
                continue;
            ClearReadOnly(path);
            RestoreOriginalIfExists(path); // deletes OptiScaler's copy; a real backup goes back in its place
            if (File.Exists(path + ".original")) kept.Add(name);
            else CrashReporter.Log($"[OptiScalerService.RemoveDroppedFiles] '{name}' isn't in the new build — removed");
        }
        return kept;
    }

    /// <summary>
    /// Same for folders: only D3D12_Optiscaler, which is always OptiScaler's own. Returns it when it couldn't be removed.
    /// </summary>
    internal static List<string> RemoveDroppedFolders(string gameDir, RhiInstallManifest? previous, IReadOnlyCollection<string> newFolders)
    {
        if (previous == null || !previous.Folders.Contains(D3D12FolderName, StringComparer.OrdinalIgnoreCase)
            || newFolders.Contains(D3D12FolderName, StringComparer.OrdinalIgnoreCase)) return [];
        var dir = Path.Combine(gameDir, D3D12FolderName);
        if (!Directory.Exists(dir)) return [];
        try
        {
            Directory.Delete(dir, recursive: true);
            CrashReporter.Log($"[OptiScalerService.RemoveDroppedFolders] Removed '{D3D12FolderName}' in '{gameDir}'");
            return [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[OptiScalerService.RemoveDroppedFolders] '{dir}' — {ex.Message}");
            return [D3D12FolderName];
        }
    }
}
