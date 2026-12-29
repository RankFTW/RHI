using System.Security;

namespace RenoDXCommander.Services;

/// <summary>PE machine architecture values from the COFF header.</summary>
public enum MachineType : ushort
{
    Native  = 0x0000,
    I386    = 0x014C,
    Itanium = 0x0200,
    x64     = 0x8664,
}

public class PeHeaderService : IPeHeaderService
{
    private const int PeHeaderBufferSize = 4096;

    /// <summary>
    /// Reads the PE header of the given file and returns its MachineType.
    /// Returns MachineType.Native on any error (missing file, invalid PE, I/O).
    /// Reads at most 4096 bytes.
    /// </summary>
    public MachineType DetectArchitecture(string exePath)
    {
        try
        {
            using var stream = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[PeHeaderBufferSize];
            int bytesRead = stream.Read(buffer, 0, buffer.Length);

            // Validate MZ signature at offset 0
            if (bytesRead < 2 || buffer[0] != (byte)'M' || buffer[1] != (byte)'Z')
            {
                CrashReporter.Log($"[PeHeaderService] Invalid MZ signature in '{exePath}'");
                return MachineType.Native;
            }

            // Read e_lfanew at offset 0x3C (Int32 — offset to PE header)
            if (bytesRead < 0x3C + 4)
            {
                CrashReporter.Log($"[PeHeaderService] File too small to contain e_lfanew: '{exePath}'");
                return MachineType.Native;
            }

            int peOffset = BitConverter.ToInt32(buffer, 0x3C);

            // Validate PE signature at peOffset (bytes 'P','E',0,0)
            if (peOffset < 0 || peOffset + 6 > bytesRead)
            {
                CrashReporter.Log($"[PeHeaderService] PE offset out of range ({peOffset}) in '{exePath}'");
                return MachineType.Native;
            }

            if (buffer[peOffset] != (byte)'P' || buffer[peOffset + 1] != (byte)'E' ||
                buffer[peOffset + 2] != 0 || buffer[peOffset + 3] != 0)
            {
                CrashReporter.Log($"[PeHeaderService] Invalid PE signature in '{exePath}'");
                return MachineType.Native;
            }

            // Read Machine field at PE offset + 4 (UInt16)
            ushort machineValue = BitConverter.ToUInt16(buffer, peOffset + 4);
            var machineType = (MachineType)machineValue;

            CrashReporter.Log($"[PeHeaderService] Detected {machineType} (0x{machineValue:X4}) for '{exePath}'");
            return machineType;
        }
        catch (FileNotFoundException)
        {
            CrashReporter.Log($"[PeHeaderService] File not found: '{exePath}'");
            return MachineType.Native;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            CrashReporter.Log($"[PeHeaderService] I/O error reading '{exePath}': {ex.Message}");
            return MachineType.Native;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PeHeaderService] Unexpected error reading '{exePath}': {ex.Message}");
            return MachineType.Native;
        }
    }

    /// <summary>
    /// Helper exes RHI itself puts in game folders. They're never the game: counting them made a
    /// folder look like another API (GITC Uplift's DX12 helper turned OpenMW, an OpenGL game,
    /// into "DX12") or picked them as the game exe in small folders.
    /// </summary>
    private static readonly HashSet<string> RhiToolExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "gitc-uplift-helper64.exe",  // GITC Uplift (Neural Rendering)
        "dlss5-feed-host64.exe",     // DLSS5 Feeder's 64-bit host (host64\)
        "nexus-carrier.exe",         // NR Nexus' separate presentation and processing host
        "renodx-batmanac-dlaa-host64.exe", // Batman: Arkham City RenoDX mod's DLAA / FSR helper (BatmanAcSetup)
    };

    public static bool IsRhiToolExe(string fileName) => RhiToolExes.Contains(Path.GetFileName(fileName));

    internal static bool IsNexusCarrierFolder(string path) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(path)).Equals("NR-Nexus-Carrier", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Searches the given directory (non-recursive) for .exe files and returns
    /// the path of the largest one by file size. RHI's own helper exes and uninstallers / crash handlers /
    /// redists don't count: GOG's 32-bit unins000.exe (~3 MB) is bigger than a Unity game's exe (~650 KB),
    /// which flagged 64-bit Unity games such as Ghost Song as 32-bit. Returns null if none found or the
    /// directory is inaccessible.
    /// </summary>
    public string? FindGameExe(string installPath)
    {
        try
        {
            if (IsNexusCarrierFolder(installPath)) return null;
            var dir = new DirectoryInfo(installPath);
            if (!dir.Exists)
            {
                CrashReporter.Log($"[PeHeaderService] Install directory does not exist: '{installPath}'");
                return null;
            }

            var exeFiles = dir.GetFiles("*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !CustomGameExeScorer.IsNeverGameExe(f.Name)).ToArray();
            if (exeFiles.Length == 0)
            {
                CrashReporter.Log($"[PeHeaderService] No game .exe files found in '{installPath}'");
                return null;
            }

            if (exeFiles.Length == 1)
                return exeFiles[0].FullName;

            // Multiple exes: score with CustomGameExeScorer so graphics-importing / Unity / Shipping
            // game binaries beat launchers, configs, and console helpers regardless of file size.
            bool hasUnityPlayer = File.Exists(Path.Combine(installPath, "UnityPlayer.dll"));
            FileInfo best = exeFiles[0];
            int bestScore = int.MinValue;
            foreach (var f in exeFiles)
            {
                var probe = CustomGameExeScorer.ProbeExe(f.FullName);
                var (score, _) = CustomGameExeScorer.Score(new ExeFacts(
                    FileName: f.Name,
                    RelativePath: f.Name,
                    SizeBytes: f.Length,
                    NextToUnityPlayer: hasUnityPlayer,
                    HasGraphicsImports: probe.HasGraphicsImports,
                    IsConsole: probe.IsConsole,
                    FolderName: dir.Name));
                if (score > bestScore || (score == bestScore && f.Length > best.Length))
                {
                    bestScore = score;
                    best = f;
                }
            }

            return best.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            CrashReporter.Log($"[PeHeaderService] Error accessing directory '{installPath}': {ex.Message}");
            return null;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[PeHeaderService] Unexpected error scanning '{installPath}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Convenience: finds the game exe and detects its architecture.
    /// Returns MachineType.Native if no exe is found.
    /// </summary>
    public MachineType DetectGameArchitecture(string installPath)
    {
        string? exePath = FindGameExe(installPath);
        if (exePath is null)
        {
            CrashReporter.Log($"[PeHeaderService] No game executable found in '{installPath}', defaulting to Native");
            return MachineType.Native;
        }

        return DetectArchitecture(exePath);
    }
}
