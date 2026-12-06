using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

[CollectionDefinition("SingleInstanceService", DisableParallelization = true)]
public sealed class SingleInstanceServiceCollection { }

[Collection("SingleInstanceService")]
public class PostUpdateRelaunchTests
{
    [Theory]
    [InlineData(@"D:\Apps\RHI\RHI.exe", "/SILENT /SUPPRESSMSGBOXES /NORESTART /NOREDIRECTIONGUARD /DIR=\"D:\\Apps\\RHI\"")]
    [InlineData(@"C:\Program Files\RHI\RHI.exe", "/SILENT /SUPPRESSMSGBOXES /NORESTART /NOREDIRECTIONGUARD /DIR=\"C:\\Program Files\\RHI\"")]
    [InlineData(null, "/SILENT /SUPPRESSMSGBOXES /NORESTART /NOREDIRECTIONGUARD")]
    [InlineData("", "/SILENT /SUPPRESSMSGBOXES /NORESTART /NOREDIRECTIONGUARD")]
    [InlineData(@"C:\RHI.exe", "/SILENT /SUPPRESSMSGBOXES /NORESTART /NOREDIRECTIONGUARD")]
    [InlineData(@"D:\Apps\Bad""Dir\RHI.exe", "/SILENT /SUPPRESSMSGBOXES /NORESTART /NOREDIRECTIONGUARD")]
    public void BuildInstallerArguments_IncludesNoRedirectionGuardAndValidDir(string? processPath, string expected)
    {
        Assert.Equal(expected, UpdateService.BuildInstallerArguments(processPath));
    }

    [Fact]
    public void SingleInstance_TryAcquireCore_UnauthorizedAccess_ReturnsFalseAndLeavesMutexUnowned()
    {
        SingleInstanceService.Stop();
        var uniqueName = "RHI_Test_Mutex_" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.False(SingleInstanceService.TryAcquireCore(() => throw new UnauthorizedAccessException("Access denied")));
            Assert.True(SingleInstanceService.TryAcquireCore(() => new Mutex(false, uniqueName)));
        }
        finally
        {
            SingleInstanceService.Stop();
        }
    }

    [Fact]
    public void SingleInstance_TryAcquireCore_HeldByAnotherThread_ReturnsFalse()
    {
        SingleInstanceService.Stop();
        var uniqueName = "RHI_Test_Mutex_" + Guid.NewGuid().ToString("N");
        using var acquiredEvent = new ManualResetEventSlim(false);
        using var releaseEvent = new ManualResetEventSlim(false);
        var holder = new Thread(() =>
        {
            using var other = new Mutex(initiallyOwned: true, uniqueName);
            acquiredEvent.Set();
            releaseEvent.Wait(TimeSpan.FromSeconds(5));
            other.ReleaseMutex();
        });
        holder.Start();
        try
        {
            Assert.True(acquiredEvent.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(SingleInstanceService.TryAcquireCore(() => new Mutex(false, uniqueName)));
        }
        finally
        {
            releaseEvent.Set();
            holder.Join(TimeSpan.FromSeconds(5));
            SingleInstanceService.Stop();
        }
    }

    [Fact]
    public void SingleInstance_StopFromDifferentThread_DoesNotThrowAndAllowsReacquire()
    {
        SingleInstanceService.Stop();
        var firstName = "RHI_Test_Mutex_" + Guid.NewGuid().ToString("N");
        var secondName = "RHI_Test_Mutex_" + Guid.NewGuid().ToString("N");
        using var acquiredEvent = new ManualResetEventSlim(false);
        using var exitEvent = new ManualResetEventSlim(false);
        bool acquiredOnWorker = false;
        var owner = new Thread(() =>
        {
            acquiredOnWorker = SingleInstanceService.TryAcquireCore(() => new Mutex(false, firstName));
            acquiredEvent.Set();
            exitEvent.Wait(TimeSpan.FromSeconds(5));
        });
        owner.Start();
        try
        {
            Assert.True(acquiredEvent.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(acquiredOnWorker);
            SingleInstanceService.Stop();
            Assert.True(SingleInstanceService.TryAcquireCore(() => new Mutex(false, secondName)));
        }
        finally
        {
            exitEvent.Set();
            owner.Join(TimeSpan.FromSeconds(5));
            SingleInstanceService.Stop();
        }
    }
}
