using System.Text;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Tests safe patching, encoding handling, backups, and service restart logic for NvAppOverrideLimitService.</summary>
public class NvAppOverrideLimitServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-nvapp-tests-" + Guid.NewGuid().ToString("N"));
    private string Backend => Path.Combine(_root, "NvBackend");
    private string Backups => Path.Combine(_root, "NvAppBackup");

    public NvAppOverrideLimitServiceTests() => Directory.CreateDirectory(Backend);

    public void Dispose()
    {
        ClearReadOnlyRecursive(_root);
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* temp cleanup */ }
    }

    private static void ClearReadOnlyRecursive(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var attrs = File.GetAttributes(file);
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
        }
    }

    [Fact]
    public void ClearsJsonAndXmlFlags_AndLocksMatchingFingerprintDb()
    {
        var jsonPath = Path.Combine(Backend, "ApplicationStorage.json");
        var sub = Path.Combine(Backend, "ApplicationOntology");
        Directory.CreateDirectory(sub);
        var dbPath = Path.Combine(sub, "fingerprint.db");

        File.WriteAllText(jsonPath, "{\"Disable_SR_Override\":true,\"Disable_FG_Override\":false}", new UTF8Encoding(false));
        File.WriteAllText(dbPath, "<Game><Disable_RR_Override>1</Disable_RR_Override></Game>", new UTF8Encoding(false));

        bool restarted = false;
        var res = NvAppOverrideLimitService.RemoveLimitsCore(Backend, Backups, () => { restarted = true; return null; });

        Assert.True(res.Success);
        Assert.True(restarted);
        Assert.Contains("\"Disable_SR_Override\":false", File.ReadAllText(jsonPath));
        Assert.Contains("<Disable_RR_Override>0</Disable_RR_Override>", File.ReadAllText(dbPath));
        Assert.True((File.GetAttributes(dbPath) & FileAttributes.ReadOnly) != 0);
        Assert.True(Directory.Exists(Path.Combine(Backups, "original")));
        Assert.Contains("true", File.ReadAllText(Path.Combine(Backups, "original", "ApplicationStorage.json")));
    }

    [Fact]
    public void PreservesUtf8Bom_AndUtf16LeBom()
    {
        var jsonPath = Path.Combine(Backend, "ApplicationStorage.json");
        var dbPath = Path.Combine(Backend, "fingerprint.db");

        File.WriteAllText(jsonPath, "{\"Disable_SR_Override\": true}", new UTF8Encoding(true));
        File.WriteAllText(dbPath, "<G><Disable_SR_Model_Override>1</Disable_SR_Model_Override></G>", new UnicodeEncoding(false, true));

        var res = NvAppOverrideLimitService.RemoveLimitsCore(Backend, Backups, () => null);
        Assert.True(res.Success);

        var jsonBytes = File.ReadAllBytes(jsonPath);
        Assert.True(jsonBytes.Length >= 3 && jsonBytes[0] == 0xEF && jsonBytes[1] == 0xBB && jsonBytes[2] == 0xBF);
        Assert.Contains("false", new UTF8Encoding(false).GetString(jsonBytes, 3, jsonBytes.Length - 3));

        var dbBytes = File.ReadAllBytes(dbPath);
        Assert.True(dbBytes.Length >= 2 && dbBytes[0] == 0xFF && dbBytes[1] == 0xFE);
        Assert.Contains("<Disable_SR_Model_Override>0</Disable_SR_Model_Override>", new UnicodeEncoding(false, false).GetString(dbBytes, 2, dbBytes.Length - 2));
    }

    [Fact]
    public void FlaglessFingerprintDb_IsNotLockedAndReportsUnrecognisedFormat()
    {
        var dbPath = Path.Combine(Backend, "fingerprint.db");
        File.WriteAllText(dbPath, "<NewSchema><SomeOtherFlag>1</SomeOtherFlag></NewSchema>", new UTF8Encoding(false));

        var res = NvAppOverrideLimitService.RemoveLimitsCore(Backend, Backups, () => null);

        Assert.False(res.Success);
        Assert.Contains("doesn't recognise", res.Message);
        Assert.True((File.GetAttributes(dbPath) & FileAttributes.ReadOnly) == 0);
    }

    [Fact]
    public void AlreadyClearedFlags_ReturnsSuccessAlreadyRemoved()
    {
        var dbPath = Path.Combine(Backend, "fingerprint.db");
        File.WriteAllText(dbPath, "<Game><Disable_SR_Override>0</Disable_SR_Override></Game>", new UTF8Encoding(false));

        var res = NvAppOverrideLimitService.RemoveLimitsCore(Backend, Backups, () => null);

        Assert.True(res.Success);
        Assert.Contains("already removed", res.Message);
        Assert.True((File.GetAttributes(dbPath) & FileAttributes.ReadOnly) != 0);
    }

    [Fact]
    public void BinaryFile_IsSkippedWithoutCrashOrLock()
    {
        var dbPath = Path.Combine(Backend, "fingerprint.db");
        File.WriteAllBytes(dbPath, new byte[] { 0x53, 0x51, 0x4C, 0x69, 0x74, 0x65, 0x00, 0x01, 0x02 });

        var res = NvAppOverrideLimitService.RemoveLimitsCore(Backend, Backups, () => null);

        Assert.False(res.Success);
        Assert.Contains("doesn't recognise", res.Message);
        Assert.True((File.GetAttributes(dbPath) & FileAttributes.ReadOnly) == 0);
    }

    [Fact]
    public void OriginalBackupIsPinned_AndSameSecondRunsDoNotCollide()
    {
        var jsonPath = Path.Combine(Backend, "ApplicationStorage.json");
        for (int i = 0; i < 7; i++)
        {
            File.WriteAllText(jsonPath, $"{{\"Disable_SR_Override\":true,\"run\":{i}}}", new UTF8Encoding(false));
            var res = NvAppOverrideLimitService.RemoveLimitsCore(Backend, Backups, () => null);
            Assert.True(res.Success);
        }

        var dirs = Directory.GetDirectories(Backups).Select(Path.GetFileName).ToList();
        Assert.Contains("original", dirs);
        Assert.Equal(6, dirs.Count); // 1 pinned "original" + 5 newest timestamped backups
        Assert.Contains("\"run\":0", File.ReadAllText(Path.Combine(Backups, "original", "ApplicationStorage.json")));
    }

    [Fact]
    public void RestartScript_ChecksRunningStatusBeforeRestart()
    {
        var script = NvAppOverrideLimitService.BuildRestartServicesScript();
        Assert.Contains("Status -eq 'Running'", script);
        Assert.Contains("NVDisplay.ContainerLocalSystem", script);
        Assert.Contains("NvContainerLocalSystem", script);
    }
}
