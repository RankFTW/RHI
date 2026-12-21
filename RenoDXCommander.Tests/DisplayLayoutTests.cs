using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Display layout on launch: choice values, labels, summaries and saved layouts (no Windows calls).</summary>
public class DisplayLayoutTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rhi-layout-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private static readonly List<DisplayLayoutMonitor> TwoDisplays = new()
    {
        new(@"\?\DISPLAY#GSM5B09#tv", "LG TV", true),
        new(@"\?\DISPLAY#DEL41A8#mon", "DELL U2720Q", true),
    };

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("Off", false)]
    [InlineData("off", false)]
    [InlineData("Extend", true)]
    [InlineData("Only|x", true)]
    public void IsActive(string? value, bool expected) => Assert.Equal(expected, DisplayLayoutService.IsActive(value));

    [Fact]
    public void Interop_StructsHaveWindowsSizes()
    {
        // DISPLAYCONFIG_PATH_INFO 72 bytes, DISPLAYCONFIG_MODE_INFO 64: saved layouts are these raw bytes
        Assert.Equal(72, System.Runtime.CompilerServices.Unsafe.SizeOf<DisplayLayoutService.PATH_INFO>());
        Assert.Equal(64, System.Runtime.CompilerServices.Unsafe.SizeOf<DisplayLayoutService.MODE_INFO>());
    }

    [Fact]
    public void Describe_NamesTheLayout()
    {
        Assert.Equal("LG TV only", DisplayLayoutService.Describe(new() { new() { "LG TV" } }));
        Assert.Equal("Duplicate: LG TV + DELL", DisplayLayoutService.Describe(new() { new() { "LG TV", "DELL" } }));
        Assert.Equal("Extend: LG TV, DELL", DisplayLayoutService.Describe(new() { new() { "LG TV" }, new() { "DELL" } }));
        Assert.Equal("Extend: A + B, C", DisplayLayoutService.Describe(new() { new() { "A", "B" }, new() { "C" } }));
    }

    [Fact]
    public void Signature_IgnoresOrderAndCase()
    {
        var a = DisplayLayoutService.SignatureOf(new[] { new[] { "B", "a" }, new[] { "C" } });
        var b = DisplayLayoutService.SignatureOf(new[] { new[] { "c" }, new[] { "A", "b" } });
        Assert.Equal(a, b);
        Assert.NotEqual(a, DisplayLayoutService.SignatureOf(new[] { new[] { "a" }, new[] { "b" }, new[] { "c" } }));
    }

    [Fact]
    public void Choices_ListEveryPermutationKind()
    {
        var saved = new List<SavedDisplayLayout> { new() { Id = "abc", Name = "TV only" } };
        var choices = DisplayLayoutService.Choices(TwoDisplays, saved);
        Assert.Equal(new[] { "Extend all displays", "Duplicate all displays", "Only LG TV", "Only DELL U2720Q",
                "Main display: LG TV", "Main display: DELL U2720Q", "Saved: TV only" },
            choices.Select(c => c.Label));
        Assert.Equal("Only|" + TwoDisplays[0].DevicePath, choices[2].Value);
        Assert.Equal("Primary|" + TwoDisplays[0].DevicePath, choices[4].Value);
        Assert.Equal("Saved|abc", choices[6].Value);
    }

    [Fact]
    public void Choices_OneDisplay_HasNoExtendOrDuplicate()
    {
        var choices = DisplayLayoutService.Choices(TwoDisplays.Take(1).ToList(), Array.Empty<SavedDisplayLayout>());
        Assert.Equal(new[] { "Only LG TV" }, choices.Select(c => c.Label));
    }

    [Fact]
    public void Label_UnknownDisplayOrDeletedLayout_SaysSo()
    {
        var none = Array.Empty<SavedDisplayLayout>();
        Assert.Equal("Don't change", DisplayLayoutService.Label("Off", TwoDisplays, none));
        Assert.Equal("Only DELL U2720Q", DisplayLayoutService.Label("Only|" + TwoDisplays[1].DevicePath.ToUpperInvariant(), TwoDisplays, none));
        Assert.Equal("Only a display that isn't connected", DisplayLayoutService.Label(@"Only|\?\DISPLAY#GONE", TwoDisplays, none));
        Assert.Equal("A saved layout that was deleted", DisplayLayoutService.Label("Saved|zzz", TwoDisplays, none));
        Assert.Equal("Main display: DELL U2720Q", DisplayLayoutService.Label("Primary|" + TwoDisplays[1].DevicePath, TwoDisplays, none));
        Assert.Equal("Main display: a display that isn't connected", DisplayLayoutService.Label(@"Primary|\?\DISPLAY#GONE", TwoDisplays, none));
    }

    [Fact]
    public void MoveToOrigin_ShiftsEveryDisplayWithTheMainOne()
    {
        // Monitor (2560 wide) at 0,0 with the TV to its right, a little lower: the TV becomes the main display
        var moved = DisplayLayoutService.MoveToOrigin(new List<(int, int)> { (0, 0), (2560, 200) }, 1);
        Assert.Equal(new List<(int, int)> { (-2560, -200), (0, 0) }, moved);
        // Already the main display: nothing to do
        Assert.Null(DisplayLayoutService.MoveToOrigin(new List<(int, int)> { (0, 0), (2560, 0) }, 0));
        Assert.Null(DisplayLayoutService.MoveToOrigin(new List<(int, int)> { (0, 0) }, 3));
    }

    [Fact]
    public void Kind_LeavesOutTheDevicePath()
    {
        Assert.Equal("Only", DisplayLayoutService.Kind(@"Only|\?\DISPLAY#GSM5B09#tv"));
        Assert.Equal("Clone", DisplayLayoutService.Kind("Clone"));
        Assert.Equal("Primary", DisplayLayoutService.Kind(@"Primary|\?\DISPLAY#GSM5B09#tv"));
        Assert.Equal("Off", DisplayLayoutService.Kind(null));
    }

    [Fact]
    public void Store_SavesRenamesAndDeletes()
    {
        var path = Path.Combine(_dir, "display_layouts.json");
        var store = new DisplayLayoutStore(path);
        var added = store.Add("  TV only ", new DisplayLayoutSnapshot { Summary = "LG TV only", Paths = "AA==" });
        Assert.Equal("TV only", added.Name);

        var reread = new DisplayLayoutStore(path);
        var got = Assert.Single(reread.GetAll());
        Assert.Equal("LG TV only", got.Layout.Summary);

        reread.Rename(added.Id, "Couch");
        Assert.Equal("Couch", new DisplayLayoutStore(path).Get(added.Id)?.Name);
        reread.Delete(added.Id);
        Assert.Empty(new DisplayLayoutStore(path).GetAll());
    }
}
