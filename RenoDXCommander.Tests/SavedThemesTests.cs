using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Saved themes (Settings › Appearance › Saved themes): named copies of Custom colours.</summary>
public class SavedThemesTests
{
    private const string Code = "RHI-THEME:180213-23141B-9BE1F2-C5ACE6-D2ACDD-3CCB85-B898E8-D4A856-E07070";

    private static ThemePalette Imported()
    {
        Assert.True(ThemePalette.TryParseShareCode(Code, out var p));
        return p;
    }

    [Fact]
    public void SerializeThenParse_KeepsNamesOrderAndColours()
    {
        var list = new List<SavedTheme>();
        SavedThemes.AddOrReplace(list, "Pink", Imported());
        SavedThemes.AddOrReplace(list, "Plain", ThemePalette.Default);

        var back = SavedThemes.Parse(SavedThemes.Serialize(list));

        Assert.Equal(new[] { "Pink", "Plain" }, back.Select(t => t.Name));
        Assert.Equal(Imported().ToShareCode(), SavedThemes.PaletteOf(back[0]).ToShareCode());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"Name\":\"x\"}")]
    public void Parse_BadInput_GivesEmptyList(string? json) => Assert.Empty(SavedThemes.Parse(json));

    [Fact]
    public void Parse_DropsNamelessAndDuplicateNames()
    {
        var json = "[{\"Name\":\"A\",\"Colors\":\"Background=#000000\"},{\"Name\":\" \",\"Colors\":\"Background=#000000\"},"
                 + "{\"Name\":\"a\",\"Colors\":\"Background=#111111\"},{\"Name\":\"B\",\"Colors\":\"\"}]";
        var list = SavedThemes.Parse(json);
        Assert.Single(list);
        Assert.Equal("A", list[0].Name);
    }

    [Fact]
    public void AddOrReplace_SameNameReplacesColoursInPlace()
    {
        var list = new List<SavedTheme>();
        SavedThemes.AddOrReplace(list, "Mine", ThemePalette.Default);
        SavedThemes.AddOrReplace(list, "Other", ThemePalette.Default);
        SavedThemes.AddOrReplace(list, "  mine ", Imported());

        Assert.Equal(2, list.Count);
        Assert.Equal("Mine", list[0].Name);
        Assert.True(SavedThemes.Matches(list[0], Imported().ToCustomString()));
    }

    [Fact]
    public void UniqueName_AddsNumberWhenTaken()
    {
        var list = new List<SavedTheme>();
        Assert.Equal("Imported theme", SavedThemes.UniqueName(list, "Imported theme"));
        SavedThemes.AddOrReplace(list, "Imported theme", ThemePalette.Default);
        Assert.Equal("imported THEME 2", SavedThemes.UniqueName(list, "imported THEME"));
        SavedThemes.AddOrReplace(list, "Imported theme 2", ThemePalette.Default);
        Assert.Equal("Imported theme 3", SavedThemes.UniqueName(list, "Imported theme"));
    }

    [Fact]
    public void UniqueName_StaysWithinMaxLength()
    {
        var list = new List<SavedTheme>();
        var longName = new string('x', SavedThemes.MaxNameLength);
        SavedThemes.AddOrReplace(list, longName, ThemePalette.Default);
        var unique = SavedThemes.UniqueName(list, longName);
        Assert.True(unique.Length <= SavedThemes.MaxNameLength);
        Assert.EndsWith(" 2", unique);
    }

    [Fact]
    public void TryRename_RefusesTakenOrEmptyName_AllowsCaseChange()
    {
        var list = new List<SavedTheme>();
        var a = SavedThemes.AddOrReplace(list, "Alpha", ThemePalette.Default);
        SavedThemes.AddOrReplace(list, "Beta", ThemePalette.Default);

        Assert.False(SavedThemes.TryRename(list, a, "beta"));
        Assert.False(SavedThemes.TryRename(list, a, "   "));
        Assert.True(SavedThemes.TryRename(list, a, "ALPHA"));
        Assert.Equal("ALPHA", a.Name);
        Assert.True(SavedThemes.TryRename(list, a, "  Gamma   ray "));
        Assert.Equal("Gamma ray", a.Name);
    }

    [Fact]
    public void Matches_IgnoresKeyOrderAndCase()
    {
        var t = new SavedTheme { Name = "T", Colors = ThemePalette.Default.ToCustomString() };
        var reordered = string.Join(";", ThemePalette.Default.ToCustomString().Split(';').Reverse()).ToLowerInvariant();
        Assert.True(SavedThemes.Matches(t, reordered));
        Assert.False(SavedThemes.Matches(t, Imported().ToCustomString()));
        Assert.False(SavedThemes.Matches(t, ""));
    }
}
