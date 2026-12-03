using System.Diagnostics;
using System.IO.Compression;
using SharpCompress.Archives;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// The SharpCompress calls RHI makes (shader packs, add-on packs): ArchiveFactory.Open, Entries,
/// IsDirectory, Key, Size and OpenEntryStream, on zip and 7z archives. Guards package upgrades.
/// </summary>
public class SharpCompressArchiveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "RHI_sc_test_" + Guid.NewGuid().ToString("N"));

    private static readonly (string Name, string Text)[] Files =
    {
        ("Shaders/Test.fx", "float4 main() : SV_Target { return 1; }"),
        ("Textures/sub/readme.txt", "texture notes"),
        ("renodx-test.addon64", new string('x', 70_000)),
    };

    public SharpCompressArchiveTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "src"));
        foreach (var (name, text) in Files)
        {
            var p = Path.Combine(_dir, "src", name.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, text);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void AssertReads(string archivePath)
    {
        using var archive = ArchiveFactory.Open(archivePath);
        var read = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            if (entry.IsDirectory) continue;
            var key = entry.Key?.Replace('\\', '/') ?? "";
            using var s = entry.OpenEntryStream();
            using var r = new StreamReader(s);
            var text = r.ReadToEnd();
            Assert.Equal(entry.Size, System.Text.Encoding.UTF8.GetByteCount(text));
            read[key] = text;
        }
        foreach (var (name, text) in Files)
            Assert.Equal(text, read[name]);
    }

    [Fact]
    public void ReadsZip()
    {
        var zip = Path.Combine(_dir, "pack.zip");
        ZipFile.CreateFromDirectory(Path.Combine(_dir, "src"), zip);
        AssertReads(zip);
    }

    [Fact]
    public void Reads7z()
    {
        // 7z.exe ships next to RHI (repo: RenoDXCommander\7z.exe)
        var sevenZip = FindSevenZip();
        Assert.True(sevenZip != null, "7z.exe not found");
        var archive = Path.Combine(_dir, "pack.7z");
        var psi = new ProcessStartInfo(sevenZip!, $"a -t7z \"{archive}\" *")
        {
            WorkingDirectory = Path.Combine(_dir, "src"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        using (var p = Process.Start(psi)!)
        {
            p.StandardOutput.ReadToEnd();
            Assert.True(p.WaitForExit(60_000));
            Assert.Equal(0, p.ExitCode);
        }
        AssertReads(archive);
    }

    private static string? FindSevenZip()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "RenoDXCommander", "7z.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
