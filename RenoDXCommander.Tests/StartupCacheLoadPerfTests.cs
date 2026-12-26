using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class StartupCacheLoadPerfTests : IDisposable
{
    private readonly string _tempDir;

    public StartupCacheLoadPerfTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"rhi_pr1_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
        DlssStreamlineService.ClearFileVersionCache();
    }

    [Fact]
    public void GetFileVersion_StatCache_HitsRefreshesAndHandlesMissingAndEmpty()
    {
        DlssStreamlineService.ClearFileVersionCache();
        using var http = new HttpClient();
        var svc = new DlssStreamlineService(http);

        var missing = Path.Combine(_tempDir, "missing.dll");
        Assert.Null(svc.GetFileVersion(missing));

        var empty = Path.Combine(_tempDir, "empty.dll");
        File.WriteAllBytes(empty, Array.Empty<byte>());
        Assert.Equal("0.0.0.0", svc.GetFileVersion(empty));

        // Real system DLL for version check + cache seed/export round-trip
        var sysDll = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        Assert.True(File.Exists(sysDll));
        var ver1 = svc.GetFileVersion(sysDll);
        Assert.False(string.IsNullOrEmpty(ver1));

        var exported = DlssStreamlineService.ExportFileVersionCache();
        Assert.True(exported.TryGetValue(sysDll, out var entry));
        Assert.NotNull(entry);
        Assert.Equal(ver1, entry!.Version);

        // Tamper seeded cache entry with matching mtime+length to prove cache hit,
        // then change length to prove automatic invalidation.
        DlssStreamlineService.ClearFileVersionCache();
        DlssStreamlineService.SeedFileVersionCache(new Dictionary<string, CachedFileVersion>
        {
            [sysDll] = new CachedFileVersion { Length = entry.Length, LastWriteTicksUtc = entry.LastWriteTicksUtc, Version = "9.8.7.6" }
        });
        Assert.Equal("9.8.7.6", svc.GetFileVersion(sysDll));

        DlssStreamlineService.ClearFileVersionCache();
        DlssStreamlineService.SeedFileVersionCache(new Dictionary<string, CachedFileVersion>
        {
            [sysDll] = new CachedFileVersion { Length = entry.Length + 1, LastWriteTicksUtc = entry.LastWriteTicksUtc, Version = "9.8.7.6" }
        });
        Assert.Equal(ver1, svc.GetFileVersion(sysDll));
    }

    [Fact]
    public void ResolveAddonSearchPathReadOnly_DoesNotCreateMissingAddonDirectory()
    {
        var gameDir = Path.Combine(_tempDir, "game");
        Directory.CreateDirectory(gameDir);
        var missingAddonDir = Path.Combine(gameDir, "custom-addons");
        File.WriteAllText(Path.Combine(gameDir, "reshade.ini"), "[ADDON]\r\nAddonPath=.\\custom-addons\r\n");

        var (iniExists, resolved) = ModInstallService.ResolveAddonSearchPathReadOnly(gameDir);
        Assert.True(iniExists);
        Assert.Equal(Path.GetFullPath(missingAddonDir), resolved);
        Assert.False(Directory.Exists(missingAddonDir));
    }

    [Fact]
    public void SavedGameLibrary_AdditiveFields_DeserializeCleanlyWhenMissing()
    {
        const string legacyJson = """{"LastScanned":"2026-01-01T00:00:00Z","Games":[],"ManualGames":[]}""";
        var lib = JsonSerializer.Deserialize<SavedGameLibrary>(legacyJson);
        Assert.NotNull(lib);
        Assert.Null(lib!.FileVersionCache);
        Assert.Null(lib.GameConfigRoots);
    }

    [Fact]
    public void ShouldRunImmediateSelection_MatchesIdleAndRapidBurstCases()
    {
        Assert.True(MainWindow.ShouldRunImmediateSelection(nowTick: 1000, lastBuildTick: 0, alreadyQueued: false));
        Assert.True(MainWindow.ShouldRunImmediateSelection(nowTick: 1180, lastBuildTick: 1000, alreadyQueued: false));
        Assert.False(MainWindow.ShouldRunImmediateSelection(nowTick: 1179, lastBuildTick: 1000, alreadyQueued: false));
        Assert.False(MainWindow.ShouldRunImmediateSelection(nowTick: 2000, lastBuildTick: 1000, alreadyQueued: true));
    }
}
