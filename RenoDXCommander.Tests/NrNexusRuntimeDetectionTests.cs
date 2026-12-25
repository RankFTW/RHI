using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>NR Nexus's private runtimes must never be treated as a game's own DLSS or Streamline.</summary>
public class NrNexusRuntimeDetectionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-nexus-detect-" + Guid.NewGuid().ToString("N"));

    private string Put(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, new byte[] { 1 });
        return path;
    }

    private void PutNexusRuntimes()
    {
        var nexus = Path.Combine(_root, "NR-Nexus");
        Put(nexus, "nvngx_dlss.dll");
        Put(nexus, "nvngx_dlssnr.dll");
        var streamline = Path.Combine(nexus, "streamline");
        Put(streamline, "nvngx_dlssg.dll");
        Put(streamline, "sl.interposer.dll");
        Put(streamline, "sl.common.dll");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public void Detect_NexusOnly_DoesNotReportGameDlssOrStreamline()
    {
        PutNexusRuntimes();
        var result = new DlssStreamlineService(new HttpClient()).Detect(_root);

        Assert.Null(result.DlssPath);
        Assert.Null(result.DlssnrPath);
        Assert.Null(result.DlssgPath);
        Assert.Null(result.StreamlineFolder);
        Assert.Empty(result.StreamlineFiles);
    }

    [Fact]
    public void Detect_NexusAndNativeRuntimes_FindsOnlyGameCopies()
    {
        PutNexusRuntimes();
        var gameFolder = Path.Combine(_root, "Engine", "Plugins", "Runtime", "Nvidia", "Binaries", "ThirdParty", "Win64");
        var dlss = Put(gameFolder, "nvngx_dlss.dll");
        var dlssg = Put(gameFolder, "nvngx_dlssg.dll");
        Put(gameFolder, "sl.common.dll");
        Put(gameFolder, "sl.interposer.dll");
        var result = new DlssStreamlineService(new HttpClient()).Detect(_root);

        Assert.Equal(dlss, result.DlssPath);
        Assert.Equal(dlssg, result.DlssgPath);
        Assert.Equal(gameFolder, result.StreamlineFolder);
        Assert.Null(result.DlssnrPath); // Only Nexus has NR
    }

    [Fact]
    public void TryFastDetect_InvalidatesLegacyNexusPaths_ThenKeepsNativePaths()
    {
        PutNexusRuntimes();
        var nexus = Path.Combine(_root, "NR-Nexus");
        var gameFolder = Path.Combine(_root, "Engine", "Plugins", "Runtime", "Nvidia", "Binaries", "Win64");
        var native = Put(gameFolder, "nvngx_dlssg.dll");
        Put(gameFolder, "sl.interposer.dll");
        var service = new DlssStreamlineService(new HttpClient());
        var game = Guid.NewGuid().ToString("N");
        service.RecordTrustedPath(game, new DlssDetectionResult
        {
            DlssPath = Path.Combine(nexus, "nvngx_dlss.dll"),
            DlssnrPath = Path.Combine(nexus, "nvngx_dlssnr.dll"),
            DlssgPath = native,
            StreamlineFolder = Path.Combine(nexus, "streamline")
        });

        Assert.Null(service.TryFastDetect(game, _root, anyConfirmCount: true));
        var rescanned = service.Detect(_root);
        Assert.Equal(native, rescanned.DlssgPath);
        Assert.Equal(gameFolder, rescanned.StreamlineFolder);
        service.RecordTrustedPath(game, rescanned);

        var cached = service.TryFastDetect(game, _root, anyConfirmCount: true);
        Assert.NotNull(cached);
        Assert.Equal(native, cached.DlssgPath);
        Assert.Equal(gameFolder, cached.StreamlineFolder);
        Assert.Null(cached.DlssPath);
        Assert.Null(cached.DlssnrPath);
    }
}
