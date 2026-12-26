using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public enum LegacyGraphicsRoute { DgVoodoo11, DgVoodoo12, D3D8To9 }

public sealed record LegacyGraphicsInstall(
    GraphicsApiType OriginalApi, LegacyGraphicsRoute Route, string Version,
    bool Is64Bit, bool ForceBorderless, string[] Files);

public partial class DgVoodooService
{
    private const string CurrentDg = "2.87.8";
    private const string D3D8To9Version = "1.17.0";
    private const int PackageLimit = 32 * 1024 * 1024;

    // SHA-256 digests published on the respective GitHub release pages.
    // Newer releases for the standalone D3D9 installer require a GitHub asset digest.
    private sealed record Package(string Version, string Url, string Digest);
    private static Package DgPackage(string tag, string digest) =>
        new(tag.TrimStart('v'), $"https://github.com/dege-diosg/dgVoodoo2/releases/download/{tag}/dgVoodoo{tag.TrimStart('v').Replace('.', '_')}.zip", digest);

    private static readonly Package[] DgPackages =
    [
        DgPackage("v2.87.8", "8f711a0cadd8d9b74a5092c2cc2805a07c5ace9940d5acd5e2eaf8007c979b9f"),
        DgPackage("2.87.6",  "9afa493396feec7108f42a2d97661eef96bbaac5addf0dfb5cfbc3001cd76a0a"),
        DgPackage("v2.87.5", "5ffde6927f7355ca3fdd5d785b581256a8e6539fa13e395a891ade6ba1040850"),
        DgPackage("v2.87.4", "74aeb464d829db80e3f4aa8fae235e6e3b38fc01188776c5c2376bb0dea0956e"),
    ];

    private static readonly Package D3D8To9 = new(D3D8To9Version,
        "https://github.com/crosire/d3d8to9/releases/download/v1.17.0/d3d8.dll",
        "900b33cd1cca7b0eefbc5915c3a7c5561946d5e087a5825263a8990e4f3cd706");

    // Bind ownership to the exact checked runtime, including the Glide ABI
    // and architecture. The Napalm and debug variants are distinct files.
    private static readonly Dictionary<string, string> DgFiles = new(StringComparer.Ordinal)
    {
        ["MS/x86/D3D8.dll"] = "B146E52AB045CE870174CA888A14C3E40B43CF3C7F3C4321737066B63DB5FF93",
        ["MS/x86/D3D9.dll"] = "3E536F76B998388D5BDFC977B7FB7182BD8B8FA788BAF52931986E18EA8402A8",
        ["MS/x64/D3D9.dll"] = "6AD141222A4C372E2A7E9ADD677253BBD5A1DA276C1674AF2056F9AD70B5CABC",
        ["MS/x86/DDraw.dll"] = "3CA5E2EA7CBCB9565D9D6A4BB4030C83C06170052A9B4F3552274C5360024AB7",
        ["MS/x86/D3DImm.dll"] = "930E9061F3A476B9A7B33ED80DF44AE8A9A9A712D05A3E3E2F07A4B22E9C8B74",
        ["3Dfx/x86/Glide.dll"] = "F8ECBDA3C174D8D569544F3E58E8FF9A12F3F48E77FE21514F9175CAB6261058",
        ["3Dfx/x86/Glide2x.dll"] = "D34AD00B7290CF6FEC8EE81A0FEDD0EE761A223B922D0DBF973DD8F472DDE9A6",
        ["3Dfx/x86/Glide3x.dll"] = "0062101F92B954ACACAD976EFA7D302FCC908CD879EBAE6AACFFF83FD26B2970",
        ["3Dfx/x64/Glide.dll"] = "0A2E80C57925E85445B5DA2B120529D80CE34A406546CF2287302B5308928C9E",
        ["3Dfx/x64/Glide2x.dll"] = "C1482DEB644C0B46833D668304DD41ECB26BE86849562BEA8DA12E2DD29912F1",
        ["3Dfx/x64/Glide3x.dll"] = "D7A3E1092AEB8C377DCA88041D5338ED02D72B3916F9A3DA342757DCABB54500",
    };

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static void Verify(byte[] bytes, string expected, string name)
    {
        if (!Digest(bytes).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"SHA-256 mismatch for {name}. The original file is required.");
    }

    private static bool Is64BitImage(Stream stream, bool dll)
    {
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        var headers = pe.PEHeaders;
        if (headers.IsDll != dll || headers.PEHeader is null || !headers.IsExe && !dll)
            throw new InvalidOperationException("Expected a native game executable or wrapper DLL.");
        return (headers.CoffHeader.Machine, headers.PEHeader.Magic) switch
        {
            (Machine.I386, PEMagic.PE32) => false,
            (Machine.Amd64, PEMagic.PE32Plus) => true,
            _ => throw new InvalidOperationException("Expected an x86 or x64 game or wrapper."),
        };
    }

    private static async Task<byte[]> ReadPackageAsync(Package package, Stream source, CancellationToken token)
    {
        using var output = new MemoryStream();
        byte[] chunk = new byte[81920];
        int count;
        while ((count = await source.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
        {
            if (output.Length + count > PackageLimit)
                throw new InvalidDataException("Graphics wrapper package exceeds its size limit.");
            output.Write(chunk, 0, count);
        }
        byte[] bytes = output.ToArray();
        Verify(bytes, package.Digest, Path.GetFileName(package.Url));
        return bytes;
    }

    private async Task<byte[]> PackageBytesAsync(Package package, string? original, CancellationToken token)
    {
        if (original != null)
        {
            using var source = File.OpenRead(original);
            return await ReadPackageAsync(package, source, token).ConfigureAwait(false);
        }
        using var response = await _http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var download = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        return await ReadPackageAsync(package, download, token).ConfigureAwait(false);
    }

    private static byte[] ExtractRuntime(ZipArchive archive, string member, bool is64Bit)
    {
        var entry = archive.GetEntry(member) ?? throw new InvalidDataException($"Missing {member}.");
        if (entry.Length <= 0 || entry.Length > PackageLimit) throw new InvalidDataException($"Invalid {member}.");
        using var source = entry.Open();
        var bytes = new byte[checked((int)entry.Length)];
        source.ReadExactly(bytes);
        using var pe = new MemoryStream(bytes, writable: false);
        if (Is64BitImage(pe, dll: true) != is64Bit)
            throw new InvalidDataException($"Wrong architecture for {member}.");
        return bytes;
    }

    private static string Member(LegacyGraphicsInstall install, string name) =>
        $"{(install.OriginalApi == GraphicsApiType.Glide ? "3Dfx" : "MS")}/{(install.Is64Bit ? "x64" : "x86")}/{name}";

    private static byte[] Configuration(LegacyGraphicsInstall install)
    {
        string api = install.Route == LegacyGraphicsRoute.DgVoodoo11 ? "d3d11_fl11_0" : "d3d12_fl11_0";
        // Fake fullscreen alone still lets DirectDraw switch the desktop mode.
        // Let the wrapper fit the original image to the monitor before Bridge
        // captures it. A fixed-size window can oscillate on every Glide reset.
        bool force = install.ForceBorderless;
        string window = force ? "FullScreenMode = false\r\nScalingMode = stretched_ar\r\n" : "";
        string attributes = force ? "\r\n[GeneralExt]\r\nWindowedAttributes = borderless,fullscreensize\r\nFullscreenAttributes = fake\r\n" : "";
        string directX = force ? "AppControlledScreenMode = false\r\n" : "";
        return Encoding.ASCII.GetBytes(
            $"; Managed by RHI\r\n[General]\r\n{window}OutputAPI = {api}\r\n{attributes}" +
            "\r\n[Glide]\r\n3DfxWatermark = false\r\n" +
            $"\r\n[DirectX]\r\n{directX}DisableAndPassThru = false\r\ndgVoodooWatermark = false\r\n" +
            (force ? "\r\n" : ""));
    }

    private static string ExpectedHash(LegacyGraphicsInstall install, string name)
    {
        if (install.Route == LegacyGraphicsRoute.D3D8To9) return D3D8To9.Digest;
        return name == ConfFile ? Digest(Configuration(install)) : DgFiles[Member(install, name)];
    }

    private static bool KnownHash(LegacyGraphicsInstall install, string name, string digest)
    {
        if (digest == ExpectedHash(install, name)) return true;
        // Accept only the original fake-only and fixed-window recipes on upgrade.
        // CheckFiles still verifies the bytes against the recorded hash.
        if (name != ConfFile || !install.ForceBorderless) return false;
        return install.Route switch
        {
            LegacyGraphicsRoute.DgVoodoo11 => digest is "CE9677780FE075FBD25AA28EE9CFAFD4CDD020E16BEB43F417F773BAA6471D9E"
                or "19AA83B8CC8A8CD9D4C5C97F9EDB1B41B07DBCA1EF39658FB4E2ADAA61E3663C",
            LegacyGraphicsRoute.DgVoodoo12 => digest is "06A20B2743C3104AF58CD00C29D001EA3DC28D73EB0CD98E65C56F8765E4F871"
                or "A57BCBEC6D5A1A74B9A996342E2A120723747AD11DDC87A4BFB878CFF3A51EEB",
            _ => false,
        };
    }

    private static Dictionary<string, byte[]> Payload(LegacyGraphicsInstall install, byte[] package)
    {
        var payload = new Dictionary<string, byte[]>();
        if (install.Route == LegacyGraphicsRoute.D3D8To9)
        {
            using var pe = new MemoryStream(package, writable: false);
            if (Is64BitImage(pe, dll: true)) throw new InvalidDataException("Expected an x86 d3d8to9 DLL.");
            payload.Add("D3D8.dll", package);
        }
        else
        {
            using var archive = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
            foreach (var file in install.Files)
                payload.Add(file, file == ConfFile ? Configuration(install) : ExtractRuntime(archive, Member(install, file), install.Is64Bit));
        }
        foreach (var (name, bytes) in payload) Verify(bytes, ExpectedHash(install, name), name);
        return payload;
    }
}
