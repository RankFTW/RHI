using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class GameFolderSizeTests
{
    [Fact]
    public void Measure_AddsUpEveryFile_HiddenOnesToo_AndRemembersIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi-size-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "a", "b"));
        try
        {
            Assert.Null(GameFolderSize.Measure(root, default)); // empty
            File.WriteAllBytes(Path.Combine(root, "game.exe"), new byte[1000]);
            var hidden = Path.Combine(root, "a", "b", "data.pak");
            File.WriteAllBytes(hidden, new byte[2500]);
            File.SetAttributes(hidden, FileAttributes.Hidden);

            Assert.Null(GameFolderSize.Known(root, out _));
            Assert.Equal(3500, GameFolderSize.Measure(root, default));
            Assert.Equal(3500, GameFolderSize.Known(root, out var fresh));
            Assert.True(fresh);
            Assert.Throws<OperationCanceledException>(() => GameFolderSize.Measure(root, new CancellationToken(true)));
        }
        finally { Directory.Delete(root, recursive: true); }
        Assert.Null(GameFolderSize.Measure(root, default)); // gone
    }
}
