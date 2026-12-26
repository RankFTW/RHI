using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// ReShade's backup of a foreign DLL at its deploy name covers every name, never replaces a
/// real .original, and never restores a 0-byte sentinel as a DLL (review item 2.11).
/// </summary>
public class ReShadeForeignDllTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-rsforeign-" + Guid.NewGuid().ToString("N"));

    public ReShadeForeignDllTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* temp folder; ignore */ }
    }

    private string Write(string name, string content)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllText(p, content);
        return p;
    }

    [Theory]
    [InlineData("version.dll")]
    [InlineData("winmm.dll")]
    [InlineData("opengl32.dll")]
    [InlineData("d3d12.dll")]
    [InlineData("ReShade64.asi")]
    public void ForeignFile_AtAnyName_IsBackedUp(string name)
    {
        var p = Write(name, "some other mod");
        Assert.True(AuxInstallService.IsForeignForReShade(p));
        Assert.Equal(AuxInstallService.ForeignBackupResult.BackedUp, AuxInstallService.BackupForeignDllChecked(p));
        Assert.False(File.Exists(p));
        Assert.Equal("some other mod", File.ReadAllText(p + ".original"));
    }

    [Fact]
    public void MissingFile_NeedsNoBackup()
    {
        Assert.Equal(AuxInstallService.ForeignBackupResult.NotNeeded,
            AuxInstallService.BackupForeignDllChecked(Path.Combine(_dir, "version.dll")));
    }

    [Fact]
    public void RealOriginal_IsNeverReplaced()
    {
        var p = Write("version.dll", "second mod");
        Write("version.dll.original", "game's own file");
        Assert.Equal(AuxInstallService.ForeignBackupResult.Blocked, AuxInstallService.BackupForeignDllChecked(p));
        Assert.Equal("second mod", File.ReadAllText(p));
        Assert.Equal("game's own file", File.ReadAllText(p + ".original"));
        Assert.False(AuxInstallService.BackupForeignDll(p));
    }

    [Fact]
    public void EmptySentinel_IsReplacedByTheForeignFile()
    {
        var p = Write("winmm.dll", "asi loader");
        Write("winmm.dll.original", "");
        Assert.Equal(AuxInstallService.ForeignBackupResult.BackedUp, AuxInstallService.BackupForeignDllChecked(p));
        Assert.Equal("asi loader", File.ReadAllText(p + ".original"));
    }

    [Fact]
    public void Restore_PutsRealBackupBack()
    {
        var p = Path.Combine(_dir, "dxgi.dll");
        Write("dxgi.dll.original", "special k");
        AuxInstallService.RestoreForeignDll(p);
        Assert.Equal("special k", File.ReadAllText(p));
        Assert.False(File.Exists(p + ".original"));
    }

    [Fact]
    public void TargetBlocked_ForeignWithRealBackup_ChangesNothing()
    {
        var p = Write("d3d11.dll", "special k");
        Write("d3d11.dll.original", "game's own file");
        Assert.NotNull(AuxInstallService.ReShadeTargetBlockedReason("G", _dir, "d3d11.dll"));
        Assert.Equal("special k", File.ReadAllText(p));
        Assert.Equal("game's own file", File.ReadAllText(p + ".original"));
    }

    [Fact]
    public void TargetBlocked_ForeignWithoutBackup_OrMissing_IsAllowed()
    {
        Write("version.dll", "some other mod");
        Assert.Null(AuxInstallService.ReShadeTargetBlockedReason("G", _dir, "version.dll"));
        Assert.Null(AuxInstallService.ReShadeTargetBlockedReason("G", _dir, "dinput8.dll"));
    }

    [Fact]
    public void TargetBlocked_NameHeldByAnotherComponent()
    {
        var prev = AuxInstallService.OtherDllOwnerResolver;
        try
        {
            AuxInstallService.OtherDllOwnerResolver = (game, path, dll) =>
                path == _dir && dll.Equals("winmm.dll", StringComparison.OrdinalIgnoreCase) ? "Universal MFG Unlocker" : null;
            var p = Write("winmm.dll", "mfg proxy");
            Write("winmm.dll.original", "");
            var reason = AuxInstallService.ReShadeTargetBlockedReason("G", _dir, "winmm.dll");
            Assert.NotNull(reason);
            Assert.Contains("Universal MFG Unlocker", reason);
            Assert.Null(AuxInstallService.ReShadeTargetBlockedReason("G", _dir, "dxgi.dll"));
            // Nothing moved: the proxy and its 0-byte sentinel are untouched
            Assert.Equal("mfg proxy", File.ReadAllText(p));
            Assert.Equal(0, new FileInfo(p + ".original").Length);
        }
        finally { AuxInstallService.OtherDllOwnerResolver = prev; }
    }

    [Fact]
    public void UnknownLegacyProxyIsNotBlockedJustBecauseOfItsName()
    {
        Write("d3d8.dll", "unknown third-party DLL");
        Assert.Null(AuxInstallService.ReShadeTargetBlockedReason("G", _dir, "d3d8.dll"));
    }

    [Fact]
    public void KnownDxvkProxyAndBackupSurviveReShadeRenameAndStaleUninstall()
    {
        // DXVK identity marker, as in the existing install-record regression fixtures.
        var proxy = Write("d3d9.dll", "... DXVK_HUD ...");
        Write("d3d9.dll.original", "game's own file");
        Assert.NotNull(AuxInstallService.ReShadeTargetBlockedReason("G", _dir, "d3d9.dll"));
        Assert.False(AuxInstallService.RenameReShadeDll("G", _dir, "d3d9.dll", "dxgi.dll").Renamed);
        using var http = new HttpClient();
        var aux = new AuxInstallService(http, null!);
        var stale = new RenoDXCommander.Models.AuxInstalledRecord { GameName = "Marker fixture", InstallPath = _dir, InstalledAs = "d3d9.dll", AddonType = AuxInstallService.TypeReShade };
        aux.SaveAuxRecord(stale);
        Assert.NotNull(aux.FindRecord(stale.GameName, _dir, stale.AddonType));
        aux.Uninstall(stale);
        Assert.Null(aux.FindRecord(stale.GameName, _dir, stale.AddonType));
        Assert.Equal("... DXVK_HUD ...", File.ReadAllText(proxy));
        Assert.Equal("game's own file", File.ReadAllText(proxy + ".original"));
    }

    public sealed class ActualLegacyConverterFactAttribute : FactAttribute
    {
        public ActualLegacyConverterFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RHI_LEGACY_CONVERTER_TEST_ASSETS")))
                Skip = "Set RHI_LEGACY_CONVERTER_TEST_ASSETS to original dgVoodoo2 2.87.8, d3d8to9 1.17.0 and DXVK 3.2.1 assets.";
        }
    }

    [ActualLegacyConverterFact]
    public async Task RecognisedConvertersArePreservedDuringReShadeInstallRenameAndStaleUninstall()
    {
        string assets = Environment.GetEnvironmentVariable("RHI_LEGACY_CONVERTER_TEST_ASSETS")!;
        string dg = Path.Combine(assets, "dg/dgVoodoo2_87_8.zip");
        string d8 = Path.Combine(assets, "89/d3d8.dll");
        string vk = Path.Combine(assets, "vk/dxvk-3.2.1.tar.gz");
        static string Hash(string p) { using var stream=File.OpenRead(p); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)); }
        var before = new[]{dg,d8,vk}.ToDictionary(p=>p,Hash);
        using var http = new HttpClient();
        var aux = new AuxInstallService(http,null!);
        foreach (var (kind,name) in new[]{("dg","d3d9.dll"),("d8","d3d8.dll"),("vk","d3d9.dll")})
        {
            string dir = Directory.CreateDirectory(Path.Combine(_dir,kind)).FullName;
            string proxy = Path.Combine(dir,name);
            if(kind=="dg")
            {
                using var archive=System.IO.Compression.ZipFile.OpenRead(dg);
                using var entry=archive.GetEntry("MS/x86/D3D9.dll")!.Open();
                using var output=File.Create(proxy);entry.CopyTo(output);
            }
            else if(kind=="d8")File.Copy(d8,proxy);
            else
            {
                using var original=File.OpenRead(vk);
                using var gzip=new System.IO.Compression.GZipStream(original,System.IO.Compression.CompressionMode.Decompress);
                using var reader=new System.Formats.Tar.TarReader(gzip);
                while(reader.GetNextEntry() is {} entry)
                    if(entry.Name=="dxvk-3.2.1/x32/d3d9.dll"){using var output=File.Create(proxy);entry.DataStream!.CopyTo(output);break;}
            }
            string hash=Hash(proxy);
            Assert.NotNull(AuxInstallService.ReShadeTargetBlockedReason("G",dir,name));
            await Assert.ThrowsAsync<ReShadeInstallRefusedException>(()=>aux.InstallReShadeAsync("G",dir,use32Bit:true,filenameOverride:name,mergeIni:false));
            Assert.False(File.Exists(proxy+".original"));
            Assert.False(AuxInstallService.RenameReShadeDll("G",dir,name,"dxgi.dll").Renamed);
            File.WriteAllText(Path.Combine(dir,"dxgi.dll"),"existing ReShade proxy fixture");
            Assert.False(AuxInstallService.RenameReShadeDll("G",dir,"dxgi.dll",name).Renamed);
            File.WriteAllText(proxy+".original","previous real backup");
            var stale=new RenoDXCommander.Models.AuxInstalledRecord{
                GameName="Stale "+kind,InstallPath=dir,InstalledAs=name,AddonType=AuxInstallService.TypeReShade};
            aux.SaveAuxRecord(stale);
            Assert.NotNull(aux.FindRecord(stale.GameName,dir,stale.AddonType));
            aux.Uninstall(stale);
            Assert.Null(aux.FindRecord(stale.GameName,dir,stale.AddonType));
            Assert.Equal(hash,Hash(proxy));
            Assert.Equal("previous real backup",File.ReadAllText(proxy+".original"));
            Assert.True(File.Exists(Path.Combine(dir,"dxgi.dll")));
        }
        Assert.All(before,p=>Assert.Equal(p.Value,Hash(p.Key)));
    }

    [Fact]
    public void Restore_LeavesEmptySentinelAlone()
    {
        var p = Path.Combine(_dir, "dxgi.dll");
        Write("dxgi.dll.original", "");
        AuxInstallService.RestoreForeignDll(p);
        Assert.False(File.Exists(p));
        Assert.True(File.Exists(p + ".original"));
    }

    [Fact]
    public void IsLegacyProxy_HandlesEmptyInputs()
    {
        Assert.False(AuxInstallService.IsLegacyProxy("", "d3d9.dll"));
        Assert.False(AuxInstallService.IsLegacyProxy(_dir, ""));
    }

    [Fact]
    public void ReShadeTargetBlockedReason_PrefersOtherDllOwnerOverLegacyProxy()
    {
        Write("d3d9.dll", "... DXVK_HUD ...");
        var previous = AuxInstallService.OtherDllOwnerResolver;
        try
        {
            AuxInstallService.OtherDllOwnerResolver = (_, _, name) =>
                name.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase) ? "dgVoodoo2" : null;
            var reason = AuxInstallService.ReShadeTargetBlockedReason("Game", _dir, "d3d9.dll");
            Assert.NotNull(reason);
            Assert.Contains("dgVoodoo2", reason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            AuxInstallService.OtherDllOwnerResolver = previous;
        }
    }

    [Fact]
    public void StaleReShadeUninstall_WithLegacyProxy_PreservesConverterAndCleansReshadeIni()
    {
        var proxy = Write("d3d9.dll", "... DXVK_HUD ...");
        Write("d3d9.dll.original", "game's own file");
        var ini = Write("reshade.ini", "[GENERAL]");
        using var http = new HttpClient();
        var aux = new AuxInstallService(http, null!);
        var stale = new RenoDXCommander.Models.AuxInstalledRecord
        {
            GameName = "Stale Ini Cleanup",
            InstallPath = _dir,
            InstalledAs = "d3d9.dll",
            AddonType = AuxInstallService.TypeReShade,
        };
        aux.SaveAuxRecord(stale);
        aux.Uninstall(stale);
        Assert.Null(aux.FindRecord(stale.GameName, _dir, stale.AddonType));
        Assert.Equal("... DXVK_HUD ...", File.ReadAllText(proxy));
        Assert.Equal("game's own file", File.ReadAllText(proxy + ".original"));
        Assert.False(File.Exists(ini));
    }
}

public class ReShadeUninstallCleanupTests
{
    [Fact]
    public void Preset_IsNeverInTheCleanupList()
    {
        Assert.DoesNotContain("ReShadePreset.ini", AuxInstallService.ReShadeUninstallCleanupFiles(iniLocked: false), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("ReShadePreset.ini", AuxInstallService.ReShadeUninstallCleanupFiles(iniLocked: true), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void LockedIni_IsKept_UnlockedIni_IsDeleted()
    {
        Assert.Contains("reshade.ini", AuxInstallService.ReShadeUninstallCleanupFiles(iniLocked: false), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("reshade.ini", AuxInstallService.ReShadeUninstallCleanupFiles(iniLocked: true), StringComparer.OrdinalIgnoreCase);
        // The second runtime's config (Source engine games) follows reshade.ini
        Assert.Contains("ReShade2.ini", AuxInstallService.ReShadeUninstallCleanupFiles(iniLocked: false), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("ReShade2.ini", AuxInstallService.ReShadeUninstallCleanupFiles(iniLocked: true), StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("https://example.com/a/renodx-ryubing.addon64", "renodx-ryubing.addon64")]
    [InlineData("https://example.com/a/renodx-x.addon64?raw=1", "renodx-x.addon64")]
    [InlineData("https://example.com/", null)]
    [InlineData("https://example.com/a/renodx-x%20y.addon64", "renodx-x%20y.addon64")] // not decoded (old installs)
    [InlineData("https://example.com/a/renodx-x.addon64#frag", "renodx-x.addon64")]
    public void EmulatorAddonFileName_TakesTheUrlFileName(string url, string? expected)
    {
        Assert.Equal(expected, RenoDXCommander.ViewModels.MainViewModel.EmulatorAddonFileName(url));
    }
}
