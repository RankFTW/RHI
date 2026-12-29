using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using FileEntry = RenoDXCommander.Services.NrNexusBridgePackage.FileEntry;

namespace RenoDXCommander.Services;

/// <summary>Exact identities from Nexus host/reshade-official.lock.json. A Stable
/// channel marker, a file size and a ReShade version are not edition checks.</summary>
internal static class NrNexusBridgeHosts
{
    private const string LockSha = "D0F6D32FB73F1D1570F05266A44B51AC4CFF06DCF63649C87D6537B1409200C9";
    private const string SetupSha = "BBC176D567B1C4F68B91F1362FB24F3F607104A494F431D99427C2D819551F5A";
    private const int SetupBytes = 4426008, ZipOffset = 156160;
    internal const string Setup = "ReShade_Setup_6.9.1_Addon.exe";
    private static (int Bytes, string Sha) Identity(int bits, bool json) => (bits, json) switch
    {
        (32, false) => (4495360, "7010EA5137DC50973E03D355D201D02562A3CE07B9B09FA2A495203EB4F426A8"),
        (64, false) => (5757440, "DF86E94E6ED75C8CC19866A33064CA6467E6122F8BCDB595F8D234241540852B"),
        (32, true) => (526, "DBFDBADB8C64B398B2F8BF30469841AB8C35E10C9DA40BA69B966559D5FA15F6"),
        (64, true) => (526, "AA21713718843E531DA396E2BFC80772C9CB3C369D6C30B836BE6B0AE812D503"),
        _ => throw new InvalidDataException("Unsupported ReShade architecture."),
    };

    internal static void CheckLock(FileEntry file)
    {
        if (file.Bytes > 2048) throw new InvalidDataException("Oversized ReShade compatibility list.");
        var canonical = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(File.ReadAllBytes(file.FullPath)).Replace("\r\n", "\n"));
        if (Convert.ToHexString(SHA256.HashData(canonical)) != LockSha)
            throw new InvalidDataException("Unknown official ReShade compatibility list.");
    }

    internal static bool Official(string hash, int bits) =>
        string.Equals(hash, Identity(bits, false).Sha, StringComparison.OrdinalIgnoreCase);

    internal static FileEntry? Existing(string path, int bits)
    {
        var (size, sha) = Identity(bits, false);
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != size || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        using var stream = file.OpenRead();
        return Convert.ToHexString(SHA256.HashData(stream)) == sha ? new(path, size, sha) : null;
    }

    // Read only RHI's full add-on caches. No installer execution, network access,
    // settings changes, shared layer writes or changes to the current Stable build.
    internal static FileEntry? Cached(int bits, bool json = false)
    {
        if (!json)
        {
            foreach (string path in new[] { bits == 32 ? AuxInstallService.RsStagedPath32 : AuxInstallService.RsStagedPath64,
                         AuxInstallService.GetLegacyStagedPath("6.9.1", bits == 32) })
            {
                try { if (Existing(path, bits) is { } file) return file; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[NrNexusBridgeHosts] {ex.Message}"); }
            }
        }
        return FromSetup(Path.Combine(AuxInstallService.RsStagingDir, Setup), bits, json);
    }

    internal static FileEntry? FromSetup(string path, int bits, bool json = false)
    {
        try
        {
            var setup = new FileInfo(path);
            if (!setup.Exists || setup.Length != SetupBytes || setup.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            using var input = setup.OpenRead();
            var bytes = new byte[SetupBytes];
            input.ReadExactly(bytes);
            if (input.Length != bytes.Length || Convert.ToHexString(SHA256.HashData(bytes)) != SetupSha) return null;
            using var data = new MemoryStream(bytes, ZipOffset, bytes.Length - ZipOffset, writable: false);
            using var archive = new ZipArchive(data, ZipArchiveMode.Read);
            var name = $"ReShade{bits}." + (json ? "json" : "dll");
            var (size, sha) = Identity(bits, json);
            if (archive.GetEntry(name) is not { } entry || entry.Length != size) return null;
            using var member = entry.Open();
            var payload = new byte[size];
            member.ReadExactly(payload);
            if (member.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(payload)) != sha) return null;
            return new(setup.FullName, size, sha, payload);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            CrashReporter.Log($"[NrNexusBridgeHosts] {ex.Message}");
            return null;
        }
    }
}
