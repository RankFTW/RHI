using System.Reflection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>
/// The .original sentinel pattern across a whole install → uninstall cycle, through both
/// AuxInstallService.SentinelBackup / SentinelRestore and OptiScalerService's BackupOriginalIfExists /
/// RestoreOriginalIfExists (which every OptiScaler root-file copy goes through).
/// Non-empty .original = the game's file, restored on uninstall; 0-byte = RHI added the file, deleted;
/// absent = not RHI's, left alone.
/// </summary>
public class SentinelLifecycleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-sentinel-" + Guid.NewGuid().ToString("N"));

    public SentinelLifecycleTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { System.Diagnostics.Trace.WriteLine($"[SentinelLifecycleTests] cleanup — {ex.Message}"); }
    }

    private static readonly byte[] GameFile = { 9, 9, 9 };
    private static readonly byte[] ModV1 = { 1 };
    private static readonly byte[] ModV2 = { 2, 2 };

    private string PathOf(string name) => Path.Combine(_dir, name);

    // OptiScalerService's helpers are private static; reach them by name so a rename fails loudly here.
    private static void OsBackup(string path) => InvokeOs("BackupOriginalIfExists", path);
    private static void OsRestore(string path) => InvokeOs("RestoreOriginalIfExists", path);

    private static void InvokeOs(string method, string path)
    {
        var m = typeof(OptiScalerService).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(m);
        try { m!.Invoke(null, new object[] { path }); }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    /// <summary>What an installer does: back up (sentinel), then copy the mod over the target.</summary>
    private static void Install(Action<string> backup, string path, byte[] mod)
    {
        backup(path);
        File.WriteAllBytes(path, mod);
    }

    public static IEnumerable<object[]> Helpers() => new[]
    {
        new object[] { "AuxInstallService" },
        new object[] { "OptiScalerService" },
    };

    private static (Action<string> backup, Action<string> restore) Pick(string which) =>
        which == "OptiScalerService"
            ? (OsBackup, OsRestore)
            : (AuxInstallService.SentinelBackup, AuxInstallService.SentinelRestore);

    [Theory, MemberData(nameof(Helpers))]
    public void OverGameFile_UninstallRestoresGameFile(string which)
    {
        var (backup, restore) = Pick(which);
        var dll = PathOf("dxgi.dll");
        File.WriteAllBytes(dll, GameFile);

        Install(backup, dll, ModV1);
        Assert.Equal(ModV1, File.ReadAllBytes(dll));
        Assert.Equal(GameFile, File.ReadAllBytes(dll + ".original"));

        restore(dll);
        Assert.Equal(GameFile, File.ReadAllBytes(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    [Theory, MemberData(nameof(Helpers))]
    public void NoGameFile_UninstallDeletesModAndSentinel(string which)
    {
        var (backup, restore) = Pick(which);
        var dll = PathOf("nvngx.dll");

        Install(backup, dll, ModV1);
        Assert.Empty(File.ReadAllBytes(dll + ".original")); // 0-byte sentinel

        restore(dll);
        Assert.False(File.Exists(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    [Theory, MemberData(nameof(Helpers))]
    public void Reinstall_KeepsTheFirstBackup_NotTheModsOwnCopy(string which)
    {
        var (backup, restore) = Pick(which);
        var dll = PathOf("winmm.dll");
        File.WriteAllBytes(dll, GameFile);

        Install(backup, dll, ModV1);
        Install(backup, dll, ModV2); // update over RHI's own copy: .original already there, untouched
        Assert.Equal(GameFile, File.ReadAllBytes(dll + ".original"));
        Assert.Equal(ModV2, File.ReadAllBytes(dll));

        restore(dll);
        Assert.Equal(GameFile, File.ReadAllBytes(dll));
    }

    [Theory, MemberData(nameof(Helpers))]
    public void Reinstall_OverSentinel_KeepsSentinel(string which)
    {
        var (backup, restore) = Pick(which);
        var dll = PathOf("version.dll");

        Install(backup, dll, ModV1);
        Install(backup, dll, ModV2);
        Assert.Empty(File.ReadAllBytes(dll + ".original"));

        restore(dll);
        Assert.False(File.Exists(dll));
    }

    [Theory, MemberData(nameof(Helpers))]
    public void Uninstall_WithoutOriginal_LeavesTheFileAlone(string which)
    {
        var (_, restore) = Pick(which);
        var dll = PathOf("d3d12.dll");
        File.WriteAllBytes(dll, GameFile); // the game's own file; RHI never touched it

        restore(dll);
        Assert.Equal(GameFile, File.ReadAllBytes(dll));
    }

    [Fact]
    public void Uninstall_SentinelFileLocked_KeepsSentinelForNextTime()
    {
        var dll = PathOf("dxgi.dll");
        Install(AuxInstallService.SentinelBackup, dll, ModV1);

        using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.None)) // game still running
            AuxInstallService.SentinelRestore(dll);

        Assert.True(File.Exists(dll));
        Assert.True(File.Exists(dll + ".original")); // still marks the file as RHI's

        AuxInstallService.SentinelRestore(dll); // next uninstall attempt, game closed
        Assert.False(File.Exists(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    [Fact]
    public void Backup_GameFileLocked_ThrowsSoTheCopyNeverRuns()
    {
        var dll = PathOf("dxgi.dll");
        File.WriteAllBytes(dll, GameFile);

        using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => OsBackup(dll));

        Assert.Equal(GameFile, File.ReadAllBytes(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    // ── OptiScaler's shared DLSS DLLs (nvngx_dlss.dll etc.) on uninstall ─────────────────────

    private static void ReleaseShared(string gameDir, string fileName, RhiInstallManifest? manifest, bool trusted)
    {
        var m = typeof(OptiScalerService).GetMethod("ReleaseSharedDll", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(m);
        m!.Invoke(null, new object?[] { gameDir, fileName, manifest, trusted });
    }

    [Fact]
    public void SharedDll_PlacedByOptiScaler_IsRestored()
    {
        var dll = PathOf("nvngx_dlss.dll");
        File.WriteAllBytes(dll, GameFile);
        Install(OsBackup, dll, ModV1);

        ReleaseShared(_dir, "nvngx_dlss.dll", manifest: null, trusted: true); // pre-rhi_install.txt install
        Assert.Equal(GameFile, File.ReadAllBytes(dll));
        Assert.False(File.Exists(dll + ".original"));
    }

    [Fact]
    public void SharedDll_ManifestUnreadable_IsKept()
    {
        var dll = PathOf("nvngx_dlss.dll");
        Install(OsBackup, dll, ModV1);

        ReleaseShared(_dir, "nvngx_dlss.dll", manifest: null, trusted: false);
        Assert.Equal(ModV1, File.ReadAllBytes(dll));
        Assert.True(File.Exists(dll + ".original"));
    }

    [Fact]
    public void SharedDll_OwnedByAnotherComponent_IsKept()
    {
        var dll = PathOf("nvngx_dlss.dll");
        Install(OsBackup, dll, ModV1);
        var manifest = new RhiInstallManifest { Component = "OptiScaler" };
        manifest.SharedFiles["nvngx_dlss.dll"] = new List<string> { "OptiScaler", "DLSS" };

        ReleaseShared(_dir, "nvngx_dlss.dll", manifest, trusted: true);
        Assert.Equal(ModV1, File.ReadAllBytes(dll));
    }
}
