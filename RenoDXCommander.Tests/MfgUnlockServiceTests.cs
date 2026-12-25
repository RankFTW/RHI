using System.IO.Compression;
using System.Security.Cryptography;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class MfgUnlockServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-mfgunlock-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private string MakeGameDir(string name)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private string MakeHelper32Zip(string name, string vulkanContent = "VULKAN", string exeContent = "EXE", string winmmContent = "WINMM")
    {
        Directory.CreateDirectory(_root);
        var zipPath = Path.Combine(_root, name);
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        void Add(string entry, string content)
        {
            var e = archive.CreateEntry(entry);
            using var w = new StreamWriter(e.Open());
            w.Write(content);
        }
        Add("vulkan-1.dll", vulkanContent);
        Add("MFGUnlock-Helper64/MFGUnlockHelper64.exe", exeContent);
        Add("MFGUnlock-Helper64/winmm.dll", winmmContent);
        Add("README.txt", "readme");
        Add("LICENSES.txt", "license");
        return zipPath;
    }

    private static (long Size, string Sha256) Info(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return (bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    [Fact]
    public void PickBestStandaloneProxy_RespectsVulkanAndOccupiedSlots()
    {
        var game = MakeGameDir("g-proxy");
        Assert.Equal("dxgi.dll", MfgUnlockService.PickBestStandaloneProxy(game, isVulkan: false));
        Assert.Equal("winmm.dll", MfgUnlockService.PickBestStandaloneProxy(game, isVulkan: true));

        File.WriteAllText(Path.Combine(game, "dxgi.dll"), "other-mod");
        Assert.Equal("winmm.dll", MfgUnlockService.PickBestStandaloneProxy(game, isVulkan: false));

        var rhiOwned = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "winmm.dll" };
        Assert.Equal("version.dll", MfgUnlockService.PickBestStandaloneProxy(game, isVulkan: true, rhiOwned));
    }

    [Fact]
    public void Standalone_Install_Rename_And_Uninstall_RestoresOriginalGameDll()
    {
        var staging = Path.Combine(_root, "staging");
        var svc = new MfgUnlockService(null, null, staging);
        Directory.CreateDirectory(svc.StandaloneStagingDir);
        File.WriteAllText(svc.StandaloneStagedDll, "MFG-STANDALONE-2.1.1");
        File.WriteAllText(Path.Combine(svc.StandaloneStagingDir, "version.txt"), "2.1.1");

        var game = MakeGameDir("g-standalone");
        var origDxgi = Path.Combine(game, "dxgi.dll");
        File.WriteAllText(origDxgi, "ORIGINAL-GAME-DXGI");

        Assert.True(svc.InstallStandalone(game, "dxgi.dll"));
        var info = MfgUnlockService.DetectInstall(game);
        Assert.Equal(MfgUnlockInstallKind.Standalone, info.Kind);
        Assert.Equal("dxgi.dll", info.DeployedDllName);
        Assert.Equal("2.1.1", info.Version);
        Assert.Equal("MFG-STANDALONE-2.1.1", File.ReadAllText(origDxgi));

        // Rename to winmm.dll: restores original dxgi.dll and moves standalone to winmm.dll
        Assert.True(svc.RenameStandaloneProxy(game, "winmm.dll"));
        Assert.Equal("ORIGINAL-GAME-DXGI", File.ReadAllText(origDxgi));
        Assert.Equal("MFG-STANDALONE-2.1.1", File.ReadAllText(Path.Combine(game, "winmm.dll")));
        Assert.Equal("winmm.dll", MfgUnlockService.DetectInstall(game).DeployedDllName);

        // Uninstall: removes winmm.dll and marker
        svc.UninstallStandalone(game);
        Assert.Equal(MfgUnlockInstallKind.None, MfgUnlockService.DetectInstall(game).Kind);
        Assert.False(File.Exists(Path.Combine(game, "winmm.dll")));
        Assert.False(File.Exists(Path.Combine(game, MfgUnlockService.StandaloneMarkerFile)));
    }

    [Fact]
    public void Helper32_Stage_Install_PreservesIni_And_UninstallRestoresVulkan()
    {
        var staging = Path.Combine(_root, "staging32");
        var svc = new MfgUnlockService(null, null, staging);
        var zip = MakeHelper32Zip("mfgunlock-32bit.zip", "VULKAN-211", "EXE-211", "WINMM-211");
        var (size, sha) = Info(zip);

        Assert.True(svc.StageVerifiedHelper32Zip(zip, size, sha, "2.1.1"));
        Assert.True(svc.IsHelper32Staged);
        Assert.Equal("2.1.1", svc.Helper32StagedVersion);

        var game = MakeGameDir("g-32bit");
        var origVulkan = Path.Combine(game, "vulkan-1.dll");
        File.WriteAllText(origVulkan, "ORIGINAL-VULKAN");

        Assert.True(svc.InstallHelper32(game));
        var info = MfgUnlockService.DetectInstall(game);
        Assert.Equal(MfgUnlockInstallKind.Helper32, info.Kind);
        Assert.Equal("2.1.1", info.Version);
        Assert.Equal("VULKAN-211", File.ReadAllText(origVulkan));
        Assert.True(File.Exists(Path.Combine(game, MfgUnlockService.Helper32Folder, MfgUnlockService.Helper32ExeName)));
        Assert.Equal(Path.Combine(game, MfgUnlockService.Helper32Folder, MfgUnlockLatewarp.IniName),
            MfgUnlockService.GetIniPath(game, is32Bit: true));

        // User's INI inside MFGUnlock-Helper64 survives reinstall
        var userIni = MfgUnlockService.GetIniPath(game, is32Bit: true);
        File.WriteAllText(userIni, "[SceneFeed]\r\nJitter=0\r\n");
        Assert.True(svc.InstallHelper32(game));
        Assert.Contains("Jitter=0", File.ReadAllText(userIni));

        // Uninstall restores original vulkan-1.dll and removes helper files
        svc.UninstallHelper32(game);
        Assert.Equal(MfgUnlockInstallKind.None, MfgUnlockService.DetectInstall(game).Kind);
        Assert.Equal("ORIGINAL-VULKAN", File.ReadAllText(origVulkan));
        Assert.False(File.Exists(Path.Combine(game, MfgUnlockService.Helper32Folder, MfgUnlockService.Helper32ExeName)));
    }
}
