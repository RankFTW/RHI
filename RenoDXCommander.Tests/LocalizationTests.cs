using System.Globalization;
using RenoDXCommander.Services;
using Xunit;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Tests;

/// <summary>The active language is static: these tests run on their own (after the parallel ones) and put English back.</summary>
[CollectionDefinition(nameof(LocalizationCollection), DisableParallelization = true)]
public class LocalizationCollection { }

/// <summary>UI translations (Services/Localization.cs): English as the key, per-string fallback, placeholders.</summary>
[Collection(nameof(LocalizationCollection))]
public class LocalizationTests : IDisposable
{
    public void Dispose() => Use(English);

    [Theory]
    [InlineData("de", true)]
    [InlineData("fr", true)]
    [InlineData("zh-CN", true)]
    [InlineData("pt-BR", true)]
    [InlineData("sr-Latn", true)]
    [InlineData("de.backup-2026-12-02", false)]
    [InlineData("de (old)", false)]
    [InlineData("german", false)]
    [InlineData("de_DE", false)]
    [InlineData("", false)]
    public void IsLanguageCode_AcceptsCodesOnly(string name, bool expected) =>
        Assert.Equal(expected, IsLanguageCode(name));

    private static void UseJson(string code, string json) =>
        UseForTests(code, Parse(json, "test") ?? throw new InvalidOperationException("bad test json"));

    [Fact]
    public void English_ReturnsTheKey()
    {
        Use(English);
        Assert.Equal("Updates", L("Updates"));
        Assert.Equal("Installed ReShade in Hades", L("Installed ReShade in {0}", "Hades"));
        Assert.False(IsTranslated);
    }

    [Fact]
    public void Translation_IsUsed_AndMissingOrEmptyFallBackToEnglish()
    {
        UseJson("fr", """{ "_language": "Français", "Updates": "Mises à jour", "Install": "" }""");
        Assert.Equal("Mises à jour", L("Updates"));
        Assert.Equal("Install", L("Install"));        // empty = not translated yet
        Assert.Equal("Remove", L("Remove"));          // not in the file
        Assert.True(IsTranslated);
    }

    [Fact]
    public void Placeholders_AreFilled_InTheTranslation()
    {
        UseJson("fr", """{ "Installed {0} in {1}": "{1} : {0} installé" }""");
        Assert.Equal("Hades : ReShade installé", L("Installed {0} in {1}", "ReShade", "Hades"));
    }

    [Fact]
    public void BrokenTranslationPlaceholders_FallBackToEnglish()
    {
        UseJson("fr", """{ "Installed {0}": "{0} installé {1}", "Saved {0}": "Enregistré {0" }""");
        Assert.Equal("Installed ReShade", L("Installed {0}", "ReShade"));
        Assert.Equal("Saved x", L("Saved {0}", "x"));
    }

    [Fact]
    public void NoArgs_LeavesBracesAlone()
    {
        UseJson("fr", """{ "Use {braces}": "Utiliser {accolades}" }""");
        Assert.Equal("Utiliser {accolades}", L("Use {braces}"));
    }

    [Fact]
    public void Context_UsesItsOwnKey_ElseEnglish()
    {
        UseJson("de", """{ "Off": "Aus", "shader mode|Off": "Deaktiviert" }""");
        Assert.Equal("Deaktiviert", Lc("shader mode", "Off"));
        Assert.Equal("On", Lc("shader mode", "On"));
        Assert.Equal("Aus", L("Off"));
    }

    [Fact]
    public void Plural_PicksTheForm_AndTranslatesIt()
    {
        UseJson("fr", """{ "1 game": "1 jeu", "{0} games": "{0} jeux" }""");
        Assert.Equal("1 jeu", Plural(1, "1 game", "{0} games"));
        Assert.Equal("3 jeux", Plural(3, "1 game", "{0} games"));
        Use(English);
        Assert.Equal("0 games", Plural(0, "1 game", "{0} games"));
    }

    [Fact]
    public void Parse_ReadsInfoKeys_AndIgnoresNonText()
    {
        var f = Parse("""
            { "_language": " Français ", "_translators": ["Ilithy", "", 3], "_storage_ folder deleted.": "x",
              "A": "a", "B": 5, "C": null, }
            """, "test");
        Assert.NotNull(f);
        Assert.Equal("Français", f!.Name);
        Assert.Equal(new[] { "Ilithy" }, f.Translators);
        // Only _language / _translators are file info: UI text can start with "_" (issue #68)
        Assert.Equal(new[] { "A", "_storage_ folder deleted." }, f.Strings.Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void Overlay_DownloadedWins_EmbeddedFillsGaps()
    {
        var embedded = Parse("""{ "_language": "Deutsch", "_translators": ["A"], "Old": "alt", "Both": "eingebaut", "Kept": "bleibt" }""", "e")!;
        var downloaded = Parse("""{ "_language": "Deutsch", "Both": "neu", "Kept": "", "New": "neu2" }""", "d")!;
        var f = Localization.Overlay(embedded, downloaded)!;
        Assert.Equal("neu", f.Strings["Both"]);      // downloaded fix wins
        Assert.Equal("bleibt", f.Strings["Kept"]);   // empty download doesn't wipe a translation
        Assert.Equal("alt", f.Strings["Old"]);       // dropped on main, still used by this version
        Assert.Equal("neu2", f.Strings["New"]);
        Assert.Equal(new[] { "A" }, f.Translators);  // downloaded file named nobody
        Assert.Same(embedded, Localization.Overlay(embedded, null));
        Assert.Same(downloaded, Localization.Overlay(null, downloaded));
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("{ not json")]
    public void Parse_RejectsWhatIsNotAnObject(string json) => Assert.Null(Parse(json, "test"));

    [Theory]
    [InlineData("fr-FR", "fr")]
    [InlineData("fr-CA", "fr")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData("zh-Hans-CN", "zh-CN")]
    [InlineData("zh-TW", "zh-TW")]
    [InlineData("zh-HK", "zh-TW")]
    [InlineData("en-GB", null)]
    [InlineData("de-DE", null)]
    public void MatchCulture_FindsTheBestFile(string culture, string? expected)
    {
        var codes = new[] { "fr", "pt-BR", "zh-CN", "zh-TW" };
        Assert.Equal(expected, MatchCulture(new CultureInfo(culture), codes));
    }

    [Fact]
    public void Pseudo_IsLonger_Accented_AndKeepsPlaceholders()
    {
        var p = PseudoText("Install {0} now");
        Assert.StartsWith("[", p);
        Assert.Contains("{0}", p);
        Assert.Contains("Îñštáll", p);
        Assert.True(p.Length > "Install {0} now".Length * 1.3);
    }
}
