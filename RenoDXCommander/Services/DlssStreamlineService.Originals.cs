using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace RenoDXCommander.Services;

public partial class DlssStreamlineService
{
    private const int MaxStreamlineZipEntryBytes = 16 * 1024 * 1024;
    private const uint RtVersionResourceType = 16;
    private const uint VsFixedFileInfoSignature = 0xFEEF04BDu;

    private static readonly ConcurrentDictionary<string, (DateTime LastWriteUtc, long Length, string? Version)>
        s_slBackupZipVersionCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True when <paramref name="version"/> is a real, non-placeholder file version.
    /// <see cref="GetFileVersion"/> returns "0.0.0.0" for 0-byte sentinels and files without version resources.
    /// </summary>
    internal static bool IsUsableFileVersion(string? version)
        => !string.IsNullOrWhiteSpace(version)
           && !string.Equals(version, "Unknown", StringComparison.OrdinalIgnoreCase)
           && !string.Equals(version, "0.0.0.0", StringComparison.Ordinal);

    /// <summary>
    /// Reads the version of a backup file only when it exists and is non-empty (skipping 0-byte component sentinels).
    /// Returns null on missing, empty, unreadable, or "0.0.0.0" files; never throws.
    /// </summary>
    internal string? TryReadNonEmptyBackupVersion(string backupPath)
    {
        try
        {
            if (!File.Exists(backupPath)) return null;
            if (new FileInfo(backupPath).Length <= 0) return null;
            var v = GetFileVersion(backupPath);
            return IsUsableFileVersion(v) ? v : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DlssStreamlineService.TryReadNonEmptyBackupVersion] Failed for '{backupPath}' — {ex.Message}");
            return null;
        }
    }

    /// <inheritdoc />
    public string? ResolveOriginalDllVersion(string? dllPath, string? currentVersion)
    {
        if (string.IsNullOrEmpty(dllPath)) return null;
        var backup = dllPath + BackupExtension;
        try
        {
            if (File.Exists(backup))
            {
                // 0-byte .original is a component-ownership sentinel (OptiScaler / ShortFuse / DLSS5 Tool),
                // not a saved original DLL — fall back to the active file's version.
                if (new FileInfo(backup).Length == 0)
                    return IsUsableFileVersion(currentVersion) ? currentVersion : null;

                // Non-empty backup exists: return its version, or null if unreadable so the UI shows
                // "Default" instead of falsely labeling a swapped DLL as the game's original.
                return TryReadNonEmptyBackupVersion(backup);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DlssStreamlineService.ResolveOriginalDllVersion] Failed for '{backup}' — {ex.Message}");
            return null;
        }

        return IsUsableFileVersion(currentVersion) ? currentVersion : null;
    }

    /// <summary>
    /// Picks the single canonical Streamline DLL version source in <paramref name="folder"/>:
    /// <c>sl.common.dll</c> first, then the highest usable version among other <see cref="KnownStreamlineDlls"/>
    /// (ties keep <c>sl.common.dll</c>). Used identically by <see cref="Detect"/>, <see cref="DetectFromExactPath"/>,
    /// <see cref="TryFastDetect"/>, prefetch, and <c>RefreshDlssVersions</c>.
    /// </summary>
    internal static (string? Path, string? Version) PickBestStreamlineDll(
        string folder,
        Func<string, string?> getFileVersion,
        Dictionary<string, List<RtxEncoreNvidiaMarker.Entry>>? encoreMarkers = null)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return (null, null);

        string? bestPath = null;
        string? bestVersion = null;

        var commonPath = Path.Combine(folder, StreamlineIndicator);
        if (File.Exists(commonPath) && (encoreMarkers == null || !RtxEncoreNvidiaMarker.IsOwnedFile(commonPath, encoreMarkers)))
        {
            bestPath = commonPath;
            bestVersion = getFileVersion(commonPath);
        }

        foreach (var dll in KnownStreamlineDlls)
        {
            if (string.Equals(dll, StreamlineIndicator, StringComparison.OrdinalIgnoreCase)) continue;
            var candidatePath = Path.Combine(folder, dll);
            if (!File.Exists(candidatePath)) continue;
            if (encoreMarkers != null && RtxEncoreNvidiaMarker.IsOwnedFile(candidatePath, encoreMarkers)) continue;

            var candidateVersion = getFileVersion(candidatePath);
            if (bestPath == null)
            {
                bestPath = candidatePath;
                bestVersion = candidateVersion;
            }
            else if (IsUsableFileVersion(candidateVersion)
                     && (!IsUsableFileVersion(bestVersion) || IsHigherVersion(candidateVersion, bestVersion)))
            {
                bestPath = candidatePath;
                bestVersion = candidateVersion;
            }
        }

        return (bestPath, bestVersion);
    }

    /// <summary>Populates <see cref="DlssDetectionResult.StreamlineFiles"/> with present known Streamline DLLs.</summary>
    internal static void PopulateStreamlineFiles(DlssDetectionResult result)
    {
        result.StreamlineFiles.Clear();
        if (string.IsNullOrEmpty(result.StreamlineFolder)) return;
        foreach (var slDll in KnownStreamlineDlls)
        {
            if (File.Exists(Path.Combine(result.StreamlineFolder, slDll)))
                result.StreamlineFiles.Add(slDll);
        }
    }

    /// <inheritdoc />
    public string? ResolveOriginalStreamlineVersion(string? streamlineFolder, string? interposerPath, string? currentVersion, string? installPath = null)
    {
        if (string.IsNullOrEmpty(streamlineFolder) && string.IsNullOrEmpty(interposerPath))
            return null;

        var folder = !string.IsNullOrEmpty(streamlineFolder)
            ? streamlineFolder
            : Path.GetDirectoryName(interposerPath);

        if (!string.IsNullOrEmpty(folder))
        {
            // Match RestoreStreamline precedence: non-empty, non-ShortFuse in-game .original backups first.
            var owned = ComponentOwnedStreamlineFiles(installPath);
            bool hasInGameBackup = false;
            string? bestInGameVersion = null;

            foreach (var dll in OrderedStreamlineDllNames())
            {
                if (owned.Contains(dll)) continue;
                var backupPath = Path.Combine(folder, dll + BackupExtension);
                try
                {
                    if (!File.Exists(backupPath)) continue;
                    if (new FileInfo(backupPath).Length == 0) continue; // component sentinel
                    hasInGameBackup = true;
                    var v = TryReadNonEmptyBackupVersion(backupPath);
                    if (IsUsableFileVersion(v) && (!IsUsableFileVersion(bestInGameVersion) || IsHigherVersion(v, bestInGameVersion)))
                        bestInGameVersion = v;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    hasInGameBackup = true;
                }
            }

            if (hasInGameBackup)
                return bestInGameVersion; // null if unreadable, never masquerade swapped currentVersion as original

            // Streamline swaps normally back up exclusively to %LocalAppData%\RHI\StreamlineBackups\<md5>.zip.
            var zipPath = GetStreamlineAppDataBackupPath(folder);
            if (zipPath != null && File.Exists(zipPath))
                return TryReadStreamlineBackupZipVersion(zipPath); // null if unreadable, never swapped currentVersion
        }

        return IsUsableFileVersion(currentVersion) ? currentVersion : null;
    }

    private static IEnumerable<string> OrderedStreamlineDllNames()
    {
        yield return StreamlineIndicator;
        foreach (var dll in KnownStreamlineDlls)
            if (!string.Equals(dll, StreamlineIndicator, StringComparison.OrdinalIgnoreCase))
                yield return dll;
    }

    /// <summary>
    /// Reads the highest usable Streamline DLL FileVersion directly from a Streamline backup zip in memory
    /// (zero temp files, no zip format changes). Opens with <c>FileShare.ReadWrite | FileShare.Delete</c>
    /// so concurrent restore cleanup can delete the zip without a sharing violation.
    /// Does not cache null results caused by transient I/O errors.
    /// </summary>
    internal static string? TryReadStreamlineBackupZipVersion(string? zipPath)
    {
        if (string.IsNullOrEmpty(zipPath)) return null;

        DateTime lastWriteUtc;
        long length;
        try
        {
            var fi = new FileInfo(zipPath);
            if (!fi.Exists) return null;
            lastWriteUtc = fi.LastWriteTimeUtc;
            length = fi.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (s_slBackupZipVersionCache.TryGetValue(zipPath, out var cached)
            && cached.LastWriteUtc == lastWriteUtc
            && cached.Length == length)
            return cached.Version;

        string? bestVersion = null;
        bool parsedCleanly = false;
        try
        {
            using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                if (!string.IsNullOrEmpty(entry.Name) && !byName.ContainsKey(entry.Name))
                    byName[entry.Name] = entry;
            }

            foreach (var dll in OrderedStreamlineDllNames())
            {
                if (!byName.TryGetValue(dll, out var entry)) continue;
                if (entry.Length <= 0 || entry.Length > MaxStreamlineZipEntryBytes) continue;

                var bytes = ReadEntryBytes(entry, MaxStreamlineZipEntryBytes);
                if (bytes == null) continue;

                var v = TryReadPeFileVersion(bytes);
                if (IsUsableFileVersion(v) && (!IsUsableFileVersion(bestVersion) || IsHigherVersion(v, bestVersion)))
                    bestVersion = v;
            }

            parsedCleanly = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DlssStreamlineService.TryReadStreamlineBackupZipVersion] Transient read error for '{zipPath}' — {ex.Message}");
            return null;
        }
        catch (InvalidDataException ex)
        {
            CrashReporter.Log($"[DlssStreamlineService.TryReadStreamlineBackupZipVersion] Corrupt zip '{zipPath}' — {ex.Message}");
            parsedCleanly = true;
        }

        if (parsedCleanly)
            s_slBackupZipVersionCache[zipPath] = (lastWriteUtc, length, bestVersion);

        return bestVersion;
    }

    private static byte[]? ReadEntryBytes(ZipArchiveEntry entry, int maxBytes)
    {
        using var stream = entry.Open();
        using var ms = new MemoryStream(Math.Min((int)entry.Length, maxBytes));
        var buffer = new byte[16384];
        int total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes) return null;
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Walks the PE <c>ResourceTableDirectory</c> (<c>RT_VERSION</c> -> first name -> first language)
    /// to read <c>VS_FIXEDFILEINFO</c> file version without writing a temp file.
    /// Returns <c>"major.minor.build.rev"</c> or null if missing, malformed, or <c>0.0.0.0</c>.
    /// </summary>
    internal static string? TryReadPeFileVersion(byte[] peBytes)
    {
        if (peBytes == null || peBytes.Length < 64) return null;
        try
        {
            using var peReader = new PEReader(new MemoryStream(peBytes, writable: false));
            var header = peReader.PEHeaders.PEHeader;
            if (header == null) return null;

            var rsrcDir = header.ResourceTableDirectory;
            if (rsrcDir.RelativeVirtualAddress <= 0 || rsrcDir.Size < 16) return null;

            var rsrcBlock = peReader.GetSectionData(rsrcDir.RelativeVirtualAddress);
            int rsrcLen = Math.Min(rsrcDir.Size, rsrcBlock.Length);
            if (rsrcLen < 16) return null;

            // Level 1: Type directory -> RT_VERSION (integer ID 16)
            int? nameDirOff = FindResourceSubdirectory(rsrcBlock, rsrcLen, 0, RtVersionResourceType);
            if (nameDirOff == null) return null;

            // Level 2: Name directory -> first subdirectory
            int? langDirOff = FindFirstResourceEntry(rsrcBlock, rsrcLen, nameDirOff.Value, wantSubdir: true);
            if (langDirOff == null) return null;

            // Level 3: Language directory -> first data entry leaf
            int? dataEntryOff = FindFirstResourceEntry(rsrcBlock, rsrcLen, langDirOff.Value, wantSubdir: false);
            if (dataEntryOff == null || dataEntryOff.Value + 16 > rsrcLen) return null;

            var entryReader = rsrcBlock.GetReader(dataEntryOff.Value, 16);
            int dataRva = entryReader.ReadInt32();
            int dataSize = entryReader.ReadInt32();
            if (dataRva <= 0 || dataSize < 92) return null;

            // IMAGE_RESOURCE_DATA_ENTRY.OffsetToData is an RVA and must be mapped again via PEReader.
            var dataBlock = peReader.GetSectionData(dataRva);
            if (dataBlock.Length < 92 || dataBlock.Length < Math.Min(dataSize, 92)) return null;

            var leafReader = dataBlock.GetReader(0, Math.Min(dataSize, 92));
            _ = leafReader.ReadUInt16(); // wLength
            ushort wValueLength = leafReader.ReadUInt16();
            if (wValueLength < 52) return null;
            _ = leafReader.ReadUInt16(); // wType

            // "VS_VERSION_INFO\0" in UTF-16LE occupies bytes 6..38, padded to 4-byte boundary -> offset 40.
            const string expectedKey = "VS_VERSION_INFO\0";
            for (int i = 0; i < expectedKey.Length; i++)
            {
                if (leafReader.ReadUInt16() != expectedKey[i]) return null;
            }

            leafReader.Offset = 40;
            uint signature = leafReader.ReadUInt32();
            if (signature != VsFixedFileInfoSignature) return null;

            _ = leafReader.ReadUInt32(); // dwStrucVersion
            uint fileVersionMs = leafReader.ReadUInt32();
            uint fileVersionLs = leafReader.ReadUInt32();

            var version = $"{fileVersionMs >> 16}.{fileVersionMs & 0xFFFF}.{fileVersionLs >> 16}.{fileVersionLs & 0xFFFF}";
            return IsUsableFileVersion(version) ? version : null;
        }
        catch (Exception ex) when (ex is BadImageFormatException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            return null;
        }
    }

    private static int? FindResourceSubdirectory(PEMemoryBlock rsrcBlock, int rsrcLen, int dirOffset, uint targetId)
    {
        if (dirOffset < 0 || dirOffset + 16 > rsrcLen) return null;
        var r = rsrcBlock.GetReader(dirOffset, 16);
        r.Offset = 12;
        ushort numNamed = r.ReadUInt16();
        ushort numId = r.ReadUInt16();
        int entriesStart = dirOffset + 16 + numNamed * 8;
        if (entriesStart < 0 || entriesStart + numId * 8 > rsrcLen) return null;

        var entries = rsrcBlock.GetReader(entriesStart, numId * 8);
        for (int i = 0; i < numId; i++)
        {
            uint nameOrId = entries.ReadUInt32();
            uint offsetOrData = entries.ReadUInt32();
            if ((nameOrId & 0x80000000u) == 0 && nameOrId == targetId && (offsetOrData & 0x80000000u) != 0)
            {
                int subOff = (int)(offsetOrData & 0x7FFFFFFFu);
                return subOff >= 0 && subOff + 16 <= rsrcLen ? subOff : null;
            }
        }
        return null;
    }

    private static int? FindFirstResourceEntry(PEMemoryBlock rsrcBlock, int rsrcLen, int dirOffset, bool wantSubdir)
    {
        if (dirOffset < 0 || dirOffset + 16 > rsrcLen) return null;
        var r = rsrcBlock.GetReader(dirOffset, 16);
        r.Offset = 12;
        ushort numNamed = r.ReadUInt16();
        ushort numId = r.ReadUInt16();
        int total = numNamed + numId;
        int entriesStart = dirOffset + 16;
        if (total <= 0 || entriesStart + total * 8 > rsrcLen) return null;

        var entries = rsrcBlock.GetReader(entriesStart, total * 8);
        for (int i = 0; i < total; i++)
        {
            _ = entries.ReadUInt32();
            uint offsetOrData = entries.ReadUInt32();
            bool isSubdir = (offsetOrData & 0x80000000u) != 0;
            if (isSubdir == wantSubdir)
            {
                int off = (int)(offsetOrData & 0x7FFFFFFFu);
                return off >= 0 && off + 16 <= rsrcLen ? off : null;
            }
        }
        return null;
    }
}
