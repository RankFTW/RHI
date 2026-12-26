using System.Diagnostics;
using System.IO.Compression;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class DlssOriginalVersionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-dlss-orig-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _gamesToForget = new();
    private readonly List<string> _zipsToDelete = new();

    private static string? FindRealDll(string directory)
    {
        if (!Directory.Exists(directory)) return null;
        foreach (var candidate in new[] { "ucrtbase.dll", "vcruntime140.dll", "msvcp140.dll", "dbghelp.dll", "version.dll" })
        {
            var path = Path.Combine(directory, candidate);
            if (!File.Exists(path)) continue;
            var info = FileVersionInfo.GetVersionInfo(path);
            var ver = $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
            if (DlssStreamlineService.IsUsableFileVersion(ver))
                return path;
        }
        return null;
    }

    private static string FormatInfoVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
    }

    private static string CreateZipWithDll(string zipPath, string entryName, string sourceDllPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        zip.CreateEntryFromFile(sourceDllPath, entryName, CompressionLevel.Fastest);
        return zipPath;
    }

    public void Dispose()
    {
        var svc = new DlssStreamlineService(new HttpClient());
        foreach (var g in _gamesToForget)
            svc.ForgetGame(g);
        foreach (var z in _zipsToDelete)
        {
            try { if (File.Exists(z)) File.Delete(z); }
            catch (IOException) { }
        }
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public void TryReadPeFileVersion_MatchesFileVersionInfo_ForRealX64AndX86Dlls()
    {
        var x64Dll = FindRealDll(Environment.SystemDirectory);
        Assert.NotNull(x64Dll);
        Assert.Equal(FormatInfoVersion(x64Dll!), DlssStreamlineService.TryReadPeFileVersion(File.ReadAllBytes(x64Dll!)));

        var sysWow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64");
        var x86Dll = FindRealDll(sysWow);
        if (x86Dll != null)
            Assert.Equal(FormatInfoVersion(x86Dll), DlssStreamlineService.TryReadPeFileVersion(File.ReadAllBytes(x86Dll)));
    }

    [Fact]
    public void TryReadPeFileVersion_ReturnsNull_ForMalformedAndEmptyBytes()
    {
        Assert.Null(DlssStreamlineService.TryReadPeFileVersion(Array.Empty<byte>()));
        Assert.Null(DlssStreamlineService.TryReadPeFileVersion(new byte[32]));
        Assert.Null(DlssStreamlineService.TryReadPeFileVersion("not a PE file at all — just dummy text padding bytes"u8.ToArray()));
    }

    [Fact]
    public void TryReadStreamlineBackupZipVersion_ReadsCachesInvalidatesAndAllowsDelete()
    {
        var dll1 = FindRealDll(Environment.SystemDirectory)!;
        var dll2 = Path.Combine(Environment.SystemDirectory, "version.dll");
        if (!File.Exists(dll2) || string.Equals(dll1, dll2, StringComparison.OrdinalIgnoreCase))
            dll2 = Path.Combine(Environment.SystemDirectory, "dbghelp.dll");

        var zipPath = Path.Combine(_root, "backups", "test.zip");
        CreateZipWithDll(zipPath, "sl.common.dll", dll1);

        var expected1 = FormatInfoVersion(dll1);
        Assert.Equal(expected1, DlssStreamlineService.TryReadStreamlineBackupZipVersion(zipPath));
        // Second call hits cache with no lock
        Assert.Equal(expected1, DlssStreamlineService.TryReadStreamlineBackupZipVersion(zipPath));

        // Rewrite zip with a different DLL and later timestamp — cache must invalidate
        if (File.Exists(dll2) && !string.Equals(dll1, dll2, StringComparison.OrdinalIgnoreCase))
        {
            CreateZipWithDll(zipPath, "sl.common.dll", dll2);
            File.SetLastWriteTimeUtc(zipPath, DateTime.UtcNow.AddSeconds(5));
            Assert.Equal(FormatInfoVersion(dll2), DlssStreamlineService.TryReadStreamlineBackupZipVersion(zipPath));
        }

        // Must never leave an open handle preventing deletion
        File.Delete(zipPath);
        Assert.False(File.Exists(zipPath));
    }

    [Fact]
    public void ResolveOriginalDllVersion_HandlesBackupSentinelMissingAndCorrupt()
    {
        Directory.CreateDirectory(_root);
        var svc = new DlssStreamlineService(new HttpClient());
        var active = Path.Combine(_root, "nvngx_dlss.dll");
        var backup = active + ".original";
        var realDll = FindRealDll(Environment.SystemDirectory)!;
        var realVer = FormatInfoVersion(realDll);

        // No backup -> current version
        File.Copy(realDll, active);
        Assert.Equal("310.9.16.0", svc.ResolveOriginalDllVersion(active, "310.9.16.0"));

        // 0-byte sentinel -> current version (never "0.0.0.0")
        File.WriteAllBytes(backup, Array.Empty<byte>());
        Assert.Equal("310.9.16.0", svc.ResolveOriginalDllVersion(active, "310.9.16.0"));

        // Non-empty valid backup -> backup version
        File.Copy(realDll, backup, overwrite: true);
        Assert.Equal(realVer, svc.ResolveOriginalDllVersion(active, "310.9.16.0"));

        // Non-empty corrupt backup -> null (not swapped currentVersion)
        File.WriteAllText(backup, "corrupt backup payload");
        Assert.Null(svc.ResolveOriginalDllVersion(active, "310.9.16.0"));
    }

    [Fact]
    public void ResolveOriginalStreamlineVersion_PrefersInGameBackupOverZipAndZipOverCurrent()
    {
        var slFolder = Path.Combine(_root, "sl-game");
        Directory.CreateDirectory(slFolder);
        var svc = new DlssStreamlineService(new HttpClient());

        var dll1 = FindRealDll(Environment.SystemDirectory)!;
        var dll2 = Path.Combine(Environment.SystemDirectory, "version.dll");
        if (!File.Exists(dll2) || string.Equals(dll1, dll2, StringComparison.OrdinalIgnoreCase))
            dll2 = Path.Combine(Environment.SystemDirectory, "dbghelp.dll");

        var active = Path.Combine(slFolder, "sl.common.dll");
        File.Copy(dll1, active);

        // 1. No backup anywhere -> currentVersion
        Assert.Equal("2.14.16.0", svc.ResolveOriginalStreamlineVersion(slFolder, active, "2.14.16.0"));

        // 2. AppData zip backup -> reads original from zip, NOT swapped currentVersion
        var zipPath = DlssStreamlineService.GetStreamlineAppDataBackupPath(slFolder)!;
        _zipsToDelete.Add(zipPath);
        CreateZipWithDll(zipPath, "sl.common.dll", dll1);
        Assert.Equal(FormatInfoVersion(dll1), svc.ResolveOriginalStreamlineVersion(slFolder, active, "2.14.16.0"));

        // 3. In-game non-empty .original wins over AppData zip
        var inGameBackup = active + ".original";
        File.Copy(dll2, inGameBackup, overwrite: true);
        Assert.Equal(FormatInfoVersion(dll2), svc.ResolveOriginalStreamlineVersion(slFolder, active, "2.14.16.0"));
    }

    [Fact]
    public void DetectFromExactPath_PopulatesOriginalsStreamlineFilesAndSkipsEncore()
    {
        var dlssDir = Path.Combine(_root, "dlss");
        var slDir = Path.Combine(_root, "sl");
        Directory.CreateDirectory(dlssDir);
        Directory.CreateDirectory(slDir);

        var realDll = FindRealDll(Environment.SystemDirectory)!;
        var realVer = FormatInfoVersion(realDll);

        File.Copy(realDll, Path.Combine(dlssDir, "nvngx_dlss.dll"));
        File.Copy(realDll, Path.Combine(dlssDir, "nvngx_dlss.dll.original"));
        File.Copy(realDll, Path.Combine(slDir, "sl.common.dll"));
        File.Copy(realDll, Path.Combine(slDir, "sl.dlss.dll"));
        // Mark sl.dlss.dll as owned by RTX Encore — must be excluded from version pick
        var markerPath = RtxEncoreNvidiaMarker.MarkerPath(slDir);
        Directory.CreateDirectory(Path.GetDirectoryName(markerPath)!);
        File.WriteAllText(markerPath, RtxEncoreNvidiaMarker.Format(new[]
        {
            new RtxEncoreNvidiaMarker.Entry("sl.dlss.dll", new FileInfo(realDll).Length, new string('0', 64)),
        }));

        var svc = new DlssStreamlineService(new HttpClient());
        var det = svc.DetectFromExactPath(dlssDir, slDir);

        Assert.Equal(realVer, det.OriginalDlssVersion);
        Assert.Equal(realVer, det.OriginalStreamlineVersion);
        Assert.Contains("sl.common.dll", det.StreamlineFiles);
        Assert.Equal(Path.Combine(slDir, "sl.common.dll"), det.StreamlineInterposerPath);
    }

    [Fact]
    public void TryFastDetect_HealsPoisonedStreamlineOriginal_AndRecordTrustedPathUpdatesPerComponent()
    {
        var gameDir = Path.Combine(_root, "game");
        var slDir = Path.Combine(gameDir, "Bin");
        Directory.CreateDirectory(slDir);

        var realDll = FindRealDll(Environment.SystemDirectory)!;
        var realVer = FormatInfoVersion(realDll);
        var dlssPath = Path.Combine(slDir, "nvngx_dlss.dll");
        var slPath = Path.Combine(slDir, "sl.common.dll");
        File.Copy(realDll, dlssPath);
        File.Copy(realDll, slPath);

        var zipPath = DlssStreamlineService.GetStreamlineAppDataBackupPath(slDir)!;
        _zipsToDelete.Add(zipPath);
        CreateZipWithDll(zipPath, "sl.common.dll", realDll);

        var svc = new DlssStreamlineService(new HttpClient());
        var gameName = "rhi-test-" + Guid.NewGuid().ToString("N");
        _gamesToForget.Add(gameName);

        // Seed poisoned trusted cache entry (fake swapped OriginalStreamlineVersion + fake stale OriginalDlssVersion)
        svc.RecordTrustedPath(gameName, new DlssDetectionResult
        {
            DlssPath = dlssPath,
            StreamlineFolder = slDir,
            OriginalDlssVersion = "9.9.9.9",
            OriginalStreamlineVersion = "2.14.16.0",
        });

        // TryFastDetect must self-heal both from disk (no .original for DLSS -> current; zip for Streamline -> realVer)
        var fast = svc.TryFastDetect(gameName, gameDir, anyConfirmCount: true);
        Assert.NotNull(fast);
        Assert.Equal(realVer, fast!.OriginalDlssVersion);
        Assert.Equal(realVer, fast.OriginalStreamlineVersion);

        // Adding a new DlssnrPath must NOT overwrite existing Streamline original with null
        var nrPath = Path.Combine(slDir, "nvngx_dlssnr.dll");
        File.Copy(realDll, nrPath);
        svc.RecordTrustedPath(gameName, new DlssDetectionResult
        {
            DlssPath = dlssPath,
            DlssnrPath = nrPath,
            StreamlineFolder = slDir,
            OriginalDlssVersion = realVer,
            OriginalDlssnrVersion = realVer,
            OriginalStreamlineVersion = null,
        });

        var afterNr = svc.TryFastDetect(gameName, gameDir, anyConfirmCount: true);
        Assert.NotNull(afterNr);
        Assert.Equal(realVer, afterNr!.OriginalStreamlineVersion);
        Assert.Equal(realVer, afterNr.OriginalDlssnrVersion);
    }

    [Fact]
    public void BuildDlssComboModel_HandlesSwappedUnswappedAndUnreadableBackup()
    {
        var manifest = new[] { "310.9.16", "310.7.128" };

        // Swapped game: original differs from installed -> shows bare installed version
        var swapped = DetailPanelBuilder.BuildDlssComboModel(
            isPresent: true, availableVersions: manifest,
            installedVersion: "310.9.16", originalVersion: "310.7.128.0",
            driverOverrideActive: false, supportsDriverOverride: true);
        Assert.Equal("Default (310.7.128)", swapped.Items[0]);
        Assert.Equal("310.9.16", swapped.Items[swapped.SelectedIndex]);

        // Unswapped game: original equals installed -> keeps "Default (310.9.16)"
        var unswapped = DetailPanelBuilder.BuildDlssComboModel(
            isPresent: true, availableVersions: manifest,
            installedVersion: "310.9.16", originalVersion: "310.9.16.0",
            driverOverrideActive: false, supportsDriverOverride: true);
        Assert.Equal("Default (310.9.16)", unswapped.Items[0]);
        Assert.Equal(0, unswapped.SelectedIndex);

        // Unreadable backup: original is null -> plain "Default", selects installed version
        var unreadable = DetailPanelBuilder.BuildDlssComboModel(
            isPresent: true, availableVersions: manifest,
            installedVersion: "310.9.16", originalVersion: null,
            driverOverrideActive: false, supportsDriverOverride: true);
        Assert.Equal("Default", unreadable.Items[0]);
        Assert.Equal("310.9.16", unreadable.Items[unreadable.SelectedIndex]);
    }

    [Fact]
    public void RefreshDlssVersions_UpdatesBackupFlags_AndIgnoresUnrelatedOriginalsForStreamline()
    {
        var folder = Path.Combine(_root, "card-test");
        Directory.CreateDirectory(folder);
        var realDll = FindRealDll(Environment.SystemDirectory)!;
        var dlssPath = Path.Combine(folder, "nvngx_dlss.dll");
        var slPath = Path.Combine(folder, "sl.common.dll");
        File.Copy(realDll, dlssPath);
        File.Copy(realDll, slPath);

        var card = new GameCardViewModel
        {
            GameName = "Test",
            InstallPath = folder,
            DlssDetection = new DlssDetectionResult
            {
                DlssPath = dlssPath,
                StreamlineFolder = folder,
                StreamlineInterposerPath = slPath,
            },
        };
        var svc = new DlssStreamlineService(new HttpClient());

        card.RefreshDlssVersions(svc);
        Assert.False(card.DlssHasBackup);
        Assert.False(card.StreamlineHasBackup);

        // Add nvngx_dlss.dll.original — DLSS has backup, Streamline must STILL report false
        File.Copy(realDll, dlssPath + ".original");
        card.RefreshDlssVersions(svc);
        Assert.True(card.DlssHasBackup);
        Assert.True(card.HasAnyDlssBackup);
        Assert.False(card.StreamlineHasBackup);

        var sigBefore = DetailPanelBuilder.ComputeDlssUiSignature(card);
        card.DlssDetection!.OriginalDlssVersion = "310.7.128.0";
        var sigAfter = DetailPanelBuilder.ComputeDlssUiSignature(card);
        Assert.NotEqual(sigBefore, sigAfter);
    }
}
