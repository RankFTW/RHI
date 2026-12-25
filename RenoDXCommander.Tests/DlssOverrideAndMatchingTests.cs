using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Covers path-normalized DRS exe matching, safe BFS walking, and custom render scale parsing.</summary>
public class DlssOverrideAndMatchingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rhi-match-tests-" + Guid.NewGuid().ToString("N"));

    public DlssOverrideAndMatchingTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* temp cleanup */ }
    }

    [Theory]
    [InlineData("ff7rebirth_.exe", "ff7rebirth_.exe", true)]
    [InlineData("end/binaries/win64/ff7rebirth_.exe", "ff7rebirth_.exe", true)]
    [InlineData(@"END\Binaries\Win64\FF7Rebirth_.exe", "ff7rebirth_.exe", true)]
    [InlineData("end/binaries/win64/other.exe", "ff7rebirth_.exe", false)]
    [InlineData("", "ff7rebirth_.exe", false)]
    public void ProfileContainsExe_NormalizesQualifiedPathsAndCase(string registered, string exeName, bool expected)
        => Assert.Equal(expected, DlssPresetService.ProfileContainsExe(new[] { registered }, exeName));

    [Fact]
    public void EnumerateFilesSafe_FindsNestedFilesAcrossSubdirectories()
    {
        var nested = Path.Combine(_root, "Binaries", "Win64");
        Directory.CreateDirectory(nested);
        var topExe = Path.Combine(_root, "launcher.exe");
        var gameExe = Path.Combine(nested, "game.exe");
        File.WriteAllText(topExe, "");
        File.WriteAllText(gameExe, "");
        File.WriteAllText(Path.Combine(nested, "readme.txt"), "");

        var found = DlssPresetService.EnumerateFilesSafe(_root, "*.exe", CancellationToken.None).ToList();

        Assert.Contains(topExe, found);
        Assert.Contains(gameExe, found);
        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void EnumerateFilesSafe_RespectsCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => DlssPresetService.EnumerateFilesSafe(_root, "*.exe", cts.Token).ToList());
    }

    [Theory]
    [InlineData("33", 33u)]
    [InlineData("67", 67u)]
    [InlineData("100", 100u)]
    [InlineData("32", null)]
    [InlineData("101", null)]
    [InlineData("", null)]
    public void ParseCustomRenderScale_RemainsUnchanged(string? input, uint? expected)
        => Assert.Equal(expected, DetailPanelBuilder.ParseCustomRenderScale(input));
}
