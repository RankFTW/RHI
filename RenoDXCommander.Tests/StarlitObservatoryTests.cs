using System.IO.Compression;
using System.Security.Cryptography;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class StarlitObservatoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-starlit-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private string MakeZip(string name, params (string Entry, string Content)[] entries)
    {
        Directory.CreateDirectory(_root);
        var zipPath = Path.Combine(_root, name);
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (entryName, content) in entries)
        {
            var e = archive.CreateEntry(entryName);
            using var w = new StreamWriter(e.Open());
            w.Write(content);
        }
        return zipPath;
    }

    private static (long Size, string Sha256) Info(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return (bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    [Fact]
    public void PickReleaseAsset_PrefersStarlitZip()
    {
        var assets = new[]
        {
            new GitHubAsset("notes.txt", "https://example.com/notes.txt", 10, null),
            new GitHubAsset("Starlit-Observatory-1.2.zip", "https://example.com/so.zip", 190961, null),
        };
        var picked = StarlitObservatoryService.PickReleaseAsset(assets);
        Assert.NotNull(picked);
        Assert.Equal("Starlit-Observatory-1.2.zip", picked!.Name);
    }

    [Fact]
    public void TryInstallVerifiedZip_ExtractsRuntimeFiles_SkipsDocs_AndTracksFiles()
    {
        var folder = Path.Combine(_root, "app");
        var svc = new StarlitObservatoryService(folder, isRunning: () => false);
        var zip = MakeZip("Starlit-Observatory-1.2.zip",
            ("Starlit Observatory/Starlit Observatory.exe", "MZ-fake-v12"),
            ("Starlit Observatory/README.txt", "readme"),
            ("Starlit Observatory/LICENSE.txt", "mit"));
        var (size, sha) = Info(zip);

        Assert.True(svc.TryInstallVerifiedZip(zip, size, sha, "1.2"));
        Assert.True(svc.IsDownloaded);
        Assert.Equal("1.2", svc.InstalledVersion);
        Assert.True(File.Exists(svc.ExePath));
        Assert.False(File.Exists(Path.Combine(folder, "README.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "LICENSE.txt")));
        Assert.False(File.Exists(zip));
    }

    [Fact]
    public void TryInstallVerifiedZip_RejectsBadHash_KeepsExistingCopy()
    {
        var folder = Path.Combine(_root, "app");
        var svc = new StarlitObservatoryService(folder, isRunning: () => false);
        var zip1 = MakeZip("v1.zip", ("Starlit Observatory/Starlit Observatory.exe", "MZ-v1"));
        var (s1, h1) = Info(zip1);
        Assert.True(svc.TryInstallVerifiedZip(zip1, s1, h1, "1.1"));

        var zip2 = MakeZip("v2.zip", ("Starlit Observatory/Starlit Observatory.exe", "MZ-v2"));
        var (s2, _) = Info(zip2);
        Assert.False(svc.TryInstallVerifiedZip(zip2, s2, new string('0', 64), "1.2"));
        Assert.Equal("1.1", svc.InstalledVersion);
        Assert.Equal("MZ-v1", File.ReadAllText(svc.ExePath));
    }

    [Fact]
    public void Remove_RefusesWhileRunning_AndDeletesWhenStopped()
    {
        bool running = true;
        var folder = Path.Combine(_root, "app");
        var svc = new StarlitObservatoryService(folder, isRunning: () => running);
        var zip = MakeZip("v1.zip", ("Starlit Observatory/Starlit Observatory.exe", "MZ-v1"));
        var (size, sha) = Info(zip);
        Assert.True(svc.TryInstallVerifiedZip(zip, size, sha, "1.2"));

        Assert.NotNull(svc.Remove());
        Assert.True(svc.IsDownloaded);

        running = false;
        Assert.Null(svc.Remove());
        Assert.False(svc.IsDownloaded);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void TryInstallVerifiedZip_WhenRunning_StopsUpdatesAndReopens()
    {
        bool running = false;
        bool stopped = false;
        bool reopened = false;
        var folder = Path.Combine(_root, "app");
        var svc = new StarlitObservatoryService(
            folder,
            isRunning: () => running,
            stopRunning: () => { stopped = true; running = false; return true; },
            relaunch: () => { reopened = true; running = true; });

        var zip1 = MakeZip("v1.zip", ("Starlit Observatory/Starlit Observatory.exe", "MZ-v1"));
        var (s1, h1) = Info(zip1);
        Assert.True(svc.TryInstallVerifiedZip(zip1, s1, h1, "1.1"));
        Assert.False(stopped);
        Assert.False(reopened);

        // Simulate app running in the tray during an update
        running = true;
        var zip2 = MakeZip("v2.zip", ("Starlit Observatory/Starlit Observatory.exe", "MZ-v2"));
        var (s2, h2) = Info(zip2);
        Assert.True(svc.TryInstallVerifiedZip(zip2, s2, h2, "1.2"));
        Assert.True(stopped);
        Assert.True(reopened);
        Assert.Equal("1.2", svc.InstalledVersion);
        Assert.Equal("MZ-v2", File.ReadAllText(svc.ExePath));
    }
}
