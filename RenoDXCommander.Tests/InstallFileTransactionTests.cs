using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class InstallFileTransactionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void FailureAtEachPackageStepRestoresExactTree(int failAfter)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string At(string file) => Path.Combine(root.FullName, file);
            var tx = new InstallFileTransaction(_ => { }, "test");
            File.WriteAllText(At("proxy.dll"), "previous");
            File.WriteAllText(At("retired.dll"), "retired");
            File.WriteAllText(At("receipt"), "old record");
            File.WriteAllText(At("user.ini"), "untouched");
            var before = root.GetFiles().ToDictionary(f => f.Name, f => File.ReadAllBytes(f.FullName));
            Action[] steps =
            [
                () => tx.Replace(At("proxy.dll"), p => File.WriteAllText(p, "new")),
                () => tx.Copy(At("proxy.dll"), At(@"runtime\extra.dll")),
                () => tx.Remove(At("retired.dll")),
                () => tx.Replace(At("receipt"), p => File.WriteAllText(p, "new record"))
            ];
            foreach (var step in steps.Take(failAfter)) step();
            Assert.Throws<IOException>(() => tx.Replace(At("user.ini"), p =>
            {
                File.WriteAllText(p, "partial");
                throw new IOException("injected preparation failure");
            }));
            tx.Rollback();
            Assert.Equal(before.Count, root.GetFileSystemInfos().Length);
            foreach (var (name, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(At(name)));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void FailedRestoreRetainsOriginalAndContinuesRollingBackOtherFiles()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var log = new List<string>();
            var tx = new InstallFileTransaction(log.Add, "test");
            var file = Path.Combine(root.FullName, "proxy.dll");
            var created = Path.Combine(root.FullName, "other.dll");
            File.WriteAllText(file, "original");
            tx.Copy(file, created);
            tx.Replace(file, p => File.WriteAllText(p, "new"));
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<AggregateException>(tx.Rollback);
            Assert.False(File.Exists(created));
            var backup = Assert.Single(root.GetFiles("*.old"));
            Assert.Equal("original", File.ReadAllText(backup.FullName));
            Assert.Contains(log, line => line.Contains(backup.FullName));
        }
        finally { root.Delete(true); }
    }
}
