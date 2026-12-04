using System.Text;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// Regression tests for startup, binary-scan, matching, and deduplication optimizations.
/// </summary>
public class PerformanceOptimizationsTests
{
    private sealed record Rec(string Key, string Path);

    [Fact]
    public void StaleRecords_SingleRecordGroups_NeverTouchFilesystem()
    {
        int calls = 0;
        var list = new List<Rec>
        {
            new("GameA|RS", @"C:\Missing\A"),
            new("GameB|RS", @"C:\Missing\B"),
            new("GameC|DC", @"C:\Missing\C"),
        };

        var kept = StaleRecords.WithoutStaleDuplicates(
            list, r => r.Key, r => r.Path, _ => { calls++; return false; }, out var removed);

        Assert.Equal(0, calls);
        Assert.Empty(removed);
        Assert.Equal(3, kept.Count);
    }

    [Fact]
    public void FileHelper_FilesAreEqual_HandlesChunkBoundariesAndDiffs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-perf-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var a = Path.Combine(dir, "a.bin");
            var b = Path.Combine(dir, "b.bin");
            var c = Path.Combine(dir, "c.bin");

            // > 128 KB to span multiple 64 KB pooled chunks
            var data = new byte[140_000];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 31 + 7);
            File.WriteAllBytes(a, data);
            File.WriteAllBytes(b, data);

            Assert.True(FileHelper.FilesAreEqual(a, b));

            // Flip a single byte in the 3rd chunk (past 128 KB)
            data[135_000] ^= 0xFF;
            File.WriteAllBytes(c, data);
            Assert.False(FileHelper.FilesAreEqual(a, c));
            Assert.False(FileHelper.FilesAreEqual(a, Path.Combine(dir, "missing.bin")));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void FileHelper_FileContainsAnySequence_MatchesAcross64KBoundaryAndRespectsCap()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-perf-seq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "blob.bin");
            var data = new byte[140_000];
            var sig = Encoding.ASCII.GetBytes("DXVK_CROSS_CHUNK_MARKER");
            // Place signature straddling the 64 KB (65536) boundary
            Array.Copy(sig, 0, data, 65536 - 5, sig.Length);
            File.WriteAllBytes(path, data);

            Assert.True(FileHelper.FileContainsAnySequence(path, new[] { sig }));
            // Cap before the signature -> must not match
            Assert.False(FileHelper.FileContainsAnySequence(path, new[] { sig }, maxBytes: 65536));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void FileHelper_FileContainsAsciiMarkers_MatchesCaseRulesAcrossBoundary()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rhi-perf-ascii-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var required = Encoding.ASCII.GetBytes("ReShade");
            var secondary = new[] { Encoding.ASCII.GetBytes("reshade.me"), Encoding.ASCII.GetBytes("crosire") };

            var validPath = Path.Combine(dir, "valid.dll");
            var data = new byte[140_000];
            // Put "ReShade" straddling 64 KB boundary and uppercase "RESHADE.ME" in chunk 2
            var reqBytes = Encoding.ASCII.GetBytes("ReShade");
            var secBytes = Encoding.ASCII.GetBytes("https://RESHADE.ME/");
            Array.Copy(reqBytes, 0, data, 65536 - 3, reqBytes.Length);
            Array.Copy(secBytes, 0, data, 130_000, secBytes.Length);
            File.WriteAllBytes(validPath, data);

            Assert.True(FileHelper.FileContainsAsciiMarkers(validPath, required, secondary));

            // Wrong case on required ("reshade" instead of "ReShade") must fail
            var wrongCasePath = Path.Combine(dir, "wrongcase.dll");
            Array.Copy(Encoding.ASCII.GetBytes("reshade"), 0, data, 65536 - 3, 7);
            File.WriteAllBytes(wrongCasePath, data);
            Assert.False(FileHelper.FileContainsAsciiMarkers(wrongCasePath, required, secondary));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("God of War Ragnarök", "godofwarragnarok")]
    [InlineData("STAR WARS™ Jedi: Fallen Order®", "starwarsjedifallenorder")]
    [InlineData("NieR:Automata™", "nierautomata")]
    [InlineData("Cyberpunk 2077", "cyberpunk2077")]
    [InlineData("Café Racer © 2025", "caferacer2025")]
    [InlineData("", "")]
    public void GameDetectionService_NormalizeName_AsciiAndUnicodeParity(string input, string expected)
    {
        var svc = new GameDetectionService();
        Assert.Equal(expected, svc.NormalizeName(input));
    }

    [Fact]
    public void GameDetectionService_MatchGame_UsesCachedIndexAndHandlesMutations()
    {
        var svc = new GameDetectionService();
        var mods = new List<GameMod>
        {
            new() { Name = "Code Vein" },
            new() { Name = "Doom" },
            new() { Name = "Doom Eternal" },
            new() { Name = "Doom 2" },
        };

        var g1 = new DetectedGame { Name = "Code Vein GOTY", InstallPath = @"C:\G1", Source = "Steam" };
        var g2 = new DetectedGame { Name = "Doom", InstallPath = @"C:\G2", Source = "Steam" };
        var g3 = new DetectedGame { Name = "Half-Life", InstallPath = @"C:\G3", Source = "Steam" };

        Assert.Equal("Code Vein", svc.MatchGame(g1, mods)?.Name);
        Assert.Equal("Doom", svc.MatchGame(g2, mods)?.Name);
        Assert.Null(svc.MatchGame(g3, mods));

        // Mutating the list in place invalidates the count-guarded index
        mods.Add(new GameMod { Name = "Half-Life" });
        Assert.Equal("Half-Life", svc.MatchGame(g3, mods)?.Name);
    }

    [Theory]
    [InlineData("Resident Evil 3 (2020)", "Resident Evil 3")]
    [InlineData("Prey (2017)", "Prey")]
    [InlineData("Dishonored", null)]
    [InlineData("Game (PC)", null)]
    [InlineData("Short", null)]
    public void StoreNameSuffix_BaseOfYearTitle_FastRejectAndMatch(string title, string? expected)
    {
        Assert.Equal(expected, StoreNameSuffix.BaseOfYearTitle(title));
    }
}
