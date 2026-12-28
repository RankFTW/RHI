using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

// Fault injection deliberately blocks the test process's shared aux_installed.json.tmp.
[CollectionDefinition("ReShade staging and auxiliary records", DisableParallelization = true)]
public sealed class ReShadeStagingCollection { }

public partial class ShaderStagingCompletenessTests
{
    [Fact]
    public async Task LockedRemovalAndOffAreRetryableWithoutLosingOwnership()
    {
        CreatePackArchiveAndSeedStaging(_packId, [("Shaders/A.fx", "A")]);
        var root = Directory.CreateDirectory(Path.Combine(_game1, ShaderPackService.GameReShadeShaders)).FullName;
        var user = Path.Combine(root, "user.fx");
        File.WriteAllText(user, "mine");
        Task<ShaderSyncResult> Sync() => _svc.SyncGameFolderAndAwaitAsync(_game1,
            [_packId, _packId, _packId.ToUpperInvariant()], ensurePacks: false);
        Assert.True((await Sync()).Completed);
        var obsolete = Path.Combine(root, "stale.fx");
        File.WriteAllText(obsolete, "old");
        using (File.Open(obsolete, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = await Sync();
            Assert.False(result.Completed);
            Assert.Contains("stale.fx", result.FormatIncompleteReason());
        }
        Assert.True((await Sync()).Completed);
        Assert.False(File.Exists(obsolete));
        var effect = Path.Combine(root, "Shaders", _packId, "A.fx");
        using (File.Open(effect, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = await _svc.SyncGameFolderAndAwaitAsync(_game1, null);
            Assert.False(result.Completed);
            Assert.True(_svc.IsManagedByRdxc(_game1));
        }
        Assert.True((await _svc.SyncGameFolderAndAwaitAsync(_game1, null)).Completed);
        Assert.False(File.Exists(effect));
        Assert.Equal("mine", File.ReadAllText(user));
        Assert.False(_svc.IsManagedByRdxc(_game1));
    }

    [Theory]
    [InlineData("fresh", false)]
    [InlineData("foreign", false)]
    [InlineData("rename", false)]
    [InlineData("foreign", true)]
    [InlineData("rename", true)]
    public async Task DirectXFailureRestoresGameAndRecordThenRetries(string scenario, bool recordFailure)
    {
        CreatePackArchiveAndSeedStaging(_packId, [("Shaders/A.fx", "A"), ("Shaders/B.fx", "B")]);
        var source = AuxInstallService.RsStagedPath64;
        var ini = AuxInstallService.RsIniPath;
        var db = RhiPaths.Combine("aux_installed.json");
        var saved = new[] { source, ini, db, db + ".bak" }.ToDictionary(path => path,
            path => File.Exists(path) ? File.ReadAllBytes(path) : null);
        var game = "Recovery" + _packId;
        var aux = new AuxInstallService(new HttpClient(), _svc);
        string At(string name) => Path.Combine(_game1, name);
        string? Slot() => aux.FindRecord(game, _game1, AuxInstallService.TypeReShade)?.InstalledAs;
        Task Install() => aux.InstallReShadeAsync(game, _game1, filenameOverride: "d3d11.dll",
            selectedPackIds: [_packId, _packId], mergeIni: recordFailure);
        try
        {
            Directory.CreateDirectory(AuxInstallService.InisDir);
            var staged = new byte[4200000];
            "ReShade from crosire"u8.CopyTo(staged);
            File.WriteAllBytes(source, staged);
            File.WriteAllText(ini, "[GENERAL]\nExample=1");
            if (scenario == "rename")
                await aux.InstallReShadeAsync(game, _game1, filenameOverride: "dxgi.dll", selectedPackIds: [], mergeIni: false);
            if (scenario == "foreign") File.WriteAllText(At("d3d11.dll"), "foreign");
            File.WriteAllText(At("ReShade.ini"), "[GENERAL]\nUser=original");
            var before = Directory.GetFiles(_game1).ToDictionary(f => f, File.ReadAllBytes);
            if (recordFailure)
            {
                Directory.CreateDirectory(db + ".tmp");
                try
                {
                    var error = await Assert.ThrowsAnyAsync<IOException>(Install);
                    Assert.Contains("installation record", error.Message);
                }
                finally { Directory.Delete(db + ".tmp"); }
            }
            else
            {
                using var locked = File.Open(Path.Combine(ShaderPackService.ShadersDir, _packId, "B.fx"),
                    FileMode.Open, FileAccess.Read, FileShare.None);
                await Assert.ThrowsAnyAsync<IOException>(Install);
            }
            Assert.Equal(scenario == "rename" ? "dxgi.dll" : null, Slot());
            Assert.Equal(before.Count, Directory.GetFiles(_game1, "*", SearchOption.AllDirectories).Length);
            foreach (var (path, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(path));

            await Install();
            Assert.Equal("d3d11.dll", Slot());
            Assert.False(File.Exists(At("dxgi.dll")));
            Assert.Equal(2, Directory.GetFiles(_game1, "*.fx", SearchOption.AllDirectories).Length);
            if (scenario == "foreign") Assert.Equal("foreign", File.ReadAllText(At("d3d11.dll.original")));
            aux.Uninstall(aux.FindRecord(game, _game1, AuxInstallService.TypeReShade)!);
            Assert.Null(Slot());
            if (scenario == "foreign") Assert.Equal("foreign", File.ReadAllText(At("d3d11.dll")));
            else Assert.False(File.Exists(At("d3d11.dll")));
        }
        finally
        {
            foreach (var (path, bytes) in saved)
                if (bytes == null) File.Delete(path); else File.WriteAllBytes(path, bytes);
        }
    }
}
