// AuxInstallService.DllIdentification.cs — DLL type identification, foreign DLL backup/restore, ReShade detection
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public partial class AuxInstallService
{
    /// <summary>
    /// Classifies what a dxgi.dll file is based on its content.
    /// </summary>
    public enum DxgiFileType { Unknown, ReShade, OptiScaler, Dxvk }

    /// <summary>
    /// Identifies what type of dxgi.dll is at the given path.
    /// Uses strict checks: exact size match against known staged binaries,
    /// and binary string scanning for definitive markers.
    /// Returns Unknown unless there is positive evidence — never guesses based on size alone.
    /// </summary>
    public static DxgiFileType IdentifyDxgiFile(string filePath)
    {
        if (!File.Exists(filePath)) return DxgiFileType.Unknown;

        if (IsReShadeFileStrict(filePath)) return DxgiFileType.ReShade;

        // Check for OptiScaler binary signatures
        if (OptiScalerService.IsOptiScalerFileStatic(filePath)) return DxgiFileType.OptiScaler;

        // Check for DXVK binary signatures
        if (DxvkService.IsDxvkFileStatic(filePath)) return DxgiFileType.Dxvk;

        return DxgiFileType.Unknown;
    }

    // ── Foreign DLL backup / restore ──────────────────────────────────────────

    /// <summary>Outcome of <see cref="BackupForeignDllChecked"/>.</summary>
    public enum ForeignBackupResult
    {
        /// <summary>No file there, or it's ReShade / a file ReShade may replace (DXVK, OptiScaler as dxgi.dll).</summary>
        NotNeeded,
        /// <summary>The foreign file was moved to .original.</summary>
        BackedUp,
        /// <summary>A non-empty .original already holds an earlier file; nothing was moved.</summary>
        Blocked,
        /// <summary>The move failed; the foreign file is still there.</summary>
        Failed,
    }

    /// <summary>
    /// True when <paramref name="dllPath"/> exists and is a file ReShade must not overwrite without
    /// keeping a backup: for dxgi.dll anything not identified as ReShade / OptiScaler / DXVK; for
    /// DXVK's names (d3d8/9/10core/11) anything not DXVK or ReShade; for every other name
    /// (opengl32, d3d12, version, winmm, dinput8, the .asi, ...) anything that isn't ReShade.
    /// </summary>
    public static bool IsForeignForReShade(string dllPath)
    {
        if (!File.Exists(dllPath)) return false;
        var name = Path.GetFileName(dllPath);
        if (name.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase))
            return IdentifyDxgiFile(dllPath) == DxgiFileType.Unknown;
        if (IsDxvkManagedDllName(name))
            // ReShade can be installed as d3d9.dll for DX9 games — don't back that up.
            return !DxvkService.IsDxvkFileStatic(dllPath) && !IsReShadeFile(dllPath);
        return !IsReShadeFile(dllPath);
    }

    /// <summary>True when <c>dllPath.original</c> exists and is not empty (a real backup).</summary>
    public static bool HasRealBackup(string dllPath)
    {
        var backupPath = dllPath + ".original";
        try { return File.Exists(backupPath) && new FileInfo(backupPath).Length > 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AuxInstallService.HasRealBackup] Can't read '{backupPath}' — {ex.Message}");
            return true; // can't tell: treat as a real backup so it's never replaced
        }
    }

    /// <summary>
    /// If <paramref name="dllPath"/> holds a foreign DLL (<see cref="IsForeignForReShade"/>), moves it
    /// to <c>dllPath + ".original"</c> so ReShade's uninstall can put it back. A non-empty
    /// .original is never replaced (it's the game's first file): the result is then
    /// <see cref="ForeignBackupResult.Blocked"/> and the foreign file stays where it is.
    /// A 0-byte .original (another component's "nothing was here" sentinel) is replaced.
    /// </summary>
    public static ForeignBackupResult BackupForeignDllChecked(string dllPath)
    {
        if (!IsForeignForReShade(dllPath)) return ForeignBackupResult.NotNeeded;

        var name = Path.GetFileName(dllPath);
        var backupPath = dllPath + ".original";
        if (HasRealBackup(dllPath))
        {
            CrashReporter.Log($"[AuxInstallService.BackupForeignDll] {name} isn't ReShade and {name}.original already holds a backup in {Path.GetDirectoryName(dllPath)}; not replacing either");
            return ForeignBackupResult.Blocked;
        }
        try
        {
            if (File.Exists(backupPath)) File.Delete(backupPath); // 0-byte sentinel only (checked above)
            File.Move(dllPath, backupPath);
            CrashReporter.Log($"[AuxInstallService.BackupForeignDll] {name} → {name}.original in {Path.GetDirectoryName(dllPath)}");
            return ForeignBackupResult.BackedUp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AuxInstallService.BackupForeignDll] Failed for '{dllPath}' — {ex.Message}");
            return ForeignBackupResult.Failed;
        }
    }

    /// <summary>
    /// <see cref="BackupForeignDllChecked"/> as a bool: true if a backup was made.
    /// </summary>
    public static bool BackupForeignDll(string dllPath) =>
        BackupForeignDllChecked(dllPath) == ForeignBackupResult.BackedUp;

    /// <summary>
    /// Returns true if the given DLL filename is one that DXVK may deploy
    /// (d3d8.dll, d3d9.dll, d3d10core.dll, d3d11.dll). dxgi.dll is handled
    /// separately by <see cref="IdentifyDxgiFile"/>.
    /// </summary>
    private static bool IsDxvkManagedDllName(string fileName) =>
        fileName.Equals("d3d8.dll", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("d3d10core.dll", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// If a non-empty <c>.original</c> backup exists for <paramref name="dllPath"/> and the
    /// slot is now vacant, restores the backup to its original name. A 0-byte .original is
    /// another component's sentinel, not a DLL, and is left alone.
    /// </summary>
    public static void RestoreForeignDll(string dllPath)
    {
        var backupPath = dllPath + ".original";
        if (!File.Exists(backupPath)) return;
        if (File.Exists(dllPath)) return;   // slot still occupied — don't overwrite
        if (!HasRealBackup(dllPath))
        {
            CrashReporter.Log($"[AuxInstallService.RestoreForeignDll] {Path.GetFileName(backupPath)} is empty (a sentinel); not restoring it");
            return;
        }

        try
        {
            File.Move(backupPath, dllPath);
            var name = Path.GetFileName(dllPath);
            CrashReporter.Log($"[AuxInstallService.RestoreForeignDll] {name}.original → {name} in {Path.GetDirectoryName(dllPath)}");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[AuxInstallService.RestoreForeignDll] Failed for '{dllPath}' — {ex.Message}");
        }
    }

    // A manually installed converter can own a legacy graphics proxy even
    // when no RHI receipt exists. Match known converter identities rather
    // than blocking every unknown DLL merely because of its filename.
    internal static bool IsLegacyProxy(string folder, string name)
    {
        if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(name)) return false;
        bool dx8 = name.Equals("d3d8.dll", StringComparison.OrdinalIgnoreCase);
        if (!dx8 && !name.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase)) return false;
        var path = Path.Combine(folder, name);
        if (!File.Exists(path) || IsReShadeFileStrict(path)) return false;
        if (DgVoodooService.IsDgVoodooDll(path) || DxvkService.IsDxvkFileStatic(path)) return true;
        if (!dx8) return false;
        if (GraphicsApiDetector.ImportsDx9AsDll(path)) return true;
        try
        {
            var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            return string.Equals(version.FileDescription, "d3d8to9", StringComparison.OrdinalIgnoreCase)
                && string.Equals(version.OriginalFilename, "d3d8.dll", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CrashReporter.Log($"[AuxInstallService.IsLegacyProxy] Couldn't identify '{path}': {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Renames the installed ReShade DLL from <paramref name="current"/> to <paramref name="target"/>. A game or
    /// mod file at the target is kept as .original, and a backup at the old name goes back. Refused, with nothing
    /// changed, when another RHI component holds the target name or its file can't be backed up. Doesn't touch records.
    /// Renamed = false with no error: same name, or no file at the old one.
    /// </summary>
    public static (bool Renamed, string? Error) RenameReShadeDll(string gameName, string installPath, string? current, string target)
    {
        if (string.IsNullOrEmpty(current) || current.Equals(target, StringComparison.OrdinalIgnoreCase))
            return (false, null);
        if (HasBridgeReShade(installPath)) return (false, BridgeReShadeMessage);

        // Another RHI component's proxy (ASI Loader, RE Framework, 20/30 FG, Universal MFG Unlocker,
        // RTX Encore, ...): moving it aside would break that component and delete its sentinel.
        var owner = OtherDllOwnerResolver?.Invoke(gameName, installPath, target);
        if (owner != null)
        {
            CrashReporter.Log($"[AuxInstallService.RenameReShadeDll] '{target}' is used by {owner} in '{installPath}' — not renaming ReShade");
            return (false, L("{0} is used by {1} in this game. Choose another DLL name for ReShade, or remove {1} first.", target, owner));
        }

        if (IsLegacyProxy(installPath, current) || IsLegacyProxy(installPath, target))
            return (false, L("Choose another DLL name for ReShade."));

        var src  = Path.Combine(installPath, current);
        var dest = Path.Combine(installPath, target);
        if (!File.Exists(src))
        {
            // Nothing on disk to rename; the next install or update uses the new name
            CrashReporter.Log($"[AuxInstallService.RenameReShadeDll] '{current}' not found in '{installPath}' — nothing to rename");
            return (false, null);
        }

        bool backedUp = false;
        try
        {
            if (File.Exists(dest))
            {
                backedUp = BackupForeignDll(dest); // only moves recognised game/foreign DLLs aside
                if (File.Exists(dest))
                    return (false, L("{0} already exists in the game folder. Remove it or choose another DLL name, then try again.", target));
            }
            File.Move(src, dest);
            RestoreForeignDll(src);
            CrashReporter.Log($"[AuxInstallService.RenameReShadeDll] '{current}' → '{target}' in '{installPath}'");
            return (true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AuxInstallService.RenameReShadeDll] Failed '{current}' → '{target}' — {ex.Message}");
            if (backedUp) RestoreForeignDll(dest); // the other file goes back where it was
            return (false, L("Couldn't rename ReShade: {0}", ex.Message));
        }
    }

    /// <summary>
    /// Strict ReShade check: exact size match against staged ReShade DLLs,
    /// OR binary scan for ReShade-specific strings. Never falls back to a size threshold.
    /// </summary>
    public static bool IsReShadeFileStrict(string filePath)
    {
        if (!File.Exists(filePath)) return false;
        var fileSize = new FileInfo(filePath).Length;

        // ReShade DLLs are typically 4-8 MB. Files over 15 MB are almost certainly
        // something else (e.g. OptiScaler at ~28 MB) that may contain "ReShade"
        // in config comments but are not actually ReShade.
        if (fileSize > 15 * 1024 * 1024) return false;

        // Exact size match against the staged ReShade DLLs (cached briefly so scanning 50+ games
        // doesn't re-stat all staged files on every proxy DLL candidate).
        var stagedSizes = GetStagedReShadeSizes();
        if (stagedSizes.S64 == fileSize || stagedSizes.S32 == fileSize
            || stagedSizes.N64 == fileSize || stagedSizes.N32 == fileSize
            || stagedSizes.A64 == fileSize || stagedSizes.A32 == fileSize)
            return true;

        // Binary string scan for ReShade markers (streamed in 64 KB pooled chunks — zero LOH allocation).
        // Only match on strings unique to the actual ReShade binary — "reshade.me" (the URL
        // embedded in the PE resources) and "crosire" (the author name). Do NOT match on
        // generic phrases like "ReShade DLL" which appear in config comments of tools like
        // OptiScaler that load ReShade externally.
        try
        {
            if (FileHelper.FileContainsAsciiMarkers(filePath, s_reshadeMarker, s_reshadeSecondaryMarkers))
                return true;
        }
        catch (Exception ex) { CrashReporter.Log($"[AuxInstallService.IsReShadeFileStrict] Binary scan failed for '{filePath}' — {ex.Message}"); }

        return false;
    }

    private sealed record StagedReShadeSizes(long Tick, long S64, long S32, long N64, long N32, long A64, long A32);
    private static StagedReShadeSizes? s_stagedSizesCache;

    private static StagedReShadeSizes GetStagedReShadeSizes()
    {
        long now = Environment.TickCount64;
        var cached = Volatile.Read(ref s_stagedSizesCache);
        if (cached != null && now - cached.Tick < 5000)
            return cached;

        static long LenOrNeg(string p)
        {
            var fi = new FileInfo(p);
            return fi.Exists ? fi.Length : -1;
        }

        var fresh = new StagedReShadeSizes(
            now,
            LenOrNeg(RsStagedPath64),
            LenOrNeg(RsStagedPath32),
            LenOrNeg(RsNightlyStagedPath64),
            LenOrNeg(RsNightlyStagedPath32),
            LenOrNeg(RsAsyncStagedPath64),
            LenOrNeg(RsAsyncStagedPath32));
        Volatile.Write(ref s_stagedSizesCache, fresh);
        return fresh;
    }

    private static readonly byte[] s_reshadeMarker = System.Text.Encoding.ASCII.GetBytes("ReShade");
    private static readonly byte[][] s_reshadeSecondaryMarkers =
    {
        System.Text.Encoding.ASCII.GetBytes("reshade.me"),
        System.Text.Encoding.ASCII.GetBytes("crosire"),
    };

    /// <summary>
    /// Returns true if the file at <paramref name="filePath"/> is a ReShade DLL.
    /// Uses exact size match against staged copies first, then binary string scan.
    /// Falls back to a 2 MB size threshold ONLY if neither staged copies nor
    /// binary markers are available — this is the legacy heuristic and is less reliable.
    /// </summary>
    public static bool IsReShadeFile(string filePath)
    {
        if (!File.Exists(filePath)) return false;

        // Prefer the strict check which requires positive evidence
        if (IsReShadeFileStrict(filePath)) return true;

        // Legacy fallback: if no staged copies exist AND binary scan didn't find markers,
        // use the size heuristic. This only triggers on first run before staging.
        var fileSize = new FileInfo(filePath).Length;
        bool hasStagedCopies = File.Exists(RsStagedPath64) || File.Exists(RsStagedPath32)
            || File.Exists(RsNightlyStagedPath64) || File.Exists(RsNightlyStagedPath32)
            || File.Exists(RsAsyncStagedPath64) || File.Exists(RsAsyncStagedPath32);
        if (!hasStagedCopies && fileSize > 2 * 1024 * 1024)
            return true;

        return false;
    }
}
