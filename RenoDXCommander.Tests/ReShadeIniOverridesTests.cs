using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class ReShadeIniOverridesTests
{
    private static Dictionary<string, Dictionary<string, string>> One(string section, string key, string value) =>
        new() { [section] = new() { [key] = value } };

    [Fact]
    public void MissingSection_IsAddedAtEnd_KeepingCrlf()
    {
        var text = "[GENERAL]\r\nPerformanceMode=1\r\n";
        var result = AuxInstallService.SetIniValuesInText(text, One("INSTALL", "PreventUnloading", "1"));
        Assert.Equal("[GENERAL]\r\nPerformanceMode=1\r\n\r\n[INSTALL]\r\nPreventUnloading=1\r\n", result);
    }

    [Fact]
    public void MissingKey_GoesAfterSectionsLastLine()
    {
        var text = "[INSTALL]\nBasePath=C:\\Game\n\n[GENERAL]\nA=1\n";
        var result = AuxInstallService.SetIniValuesInText(text, One("INSTALL", "PreventUnloading", "1"));
        Assert.Equal("[INSTALL]\nBasePath=C:\\Game\nPreventUnloading=1\n\n[GENERAL]\nA=1\n", result);
    }

    [Fact]
    public void ExistingKey_IsReplacedInPlace_IgnoringCase()
    {
        var text = "[install]\npreventunloading=0\nOther=2\n";
        var result = AuxInstallService.SetIniValuesInText(text, One("INSTALL", "PreventUnloading", "1"));
        Assert.Equal("[install]\npreventunloading=1\nOther=2\n", result);
    }

    [Fact]
    public void AlreadySet_ReturnsSameInstance()
    {
        var text = "[INSTALL]\r\nPreventUnloading=1\r\n";
        Assert.Same(text, AuxInstallService.SetIniValuesInText(text, One("INSTALL", "PreventUnloading", "1")));
    }

    [Fact]
    public void DuplicateKeysInOtherSections_AreLeftAlone()
    {
        var text = "[A]\nKey=1\nKey=1\n[B]\nKey=5\n";
        var result = AuxInstallService.SetIniValuesInText(text, One("B", "Key", "6"));
        Assert.Equal("[A]\nKey=1\nKey=1\n[B]\nKey=6\n", result);
    }

    [Fact]
    public void CommentedKey_IsNotTreatedAsTheKey()
    {
        var text = "[INSTALL]\n;PreventUnloading=0\n";
        var result = AuxInstallService.SetIniValuesInText(text, One("INSTALL", "PreventUnloading", "1"));
        Assert.Equal("[INSTALL]\n;PreventUnloading=0\nPreventUnloading=1\n", result);
    }

    [Fact]
    public void InvalidNames_AreSkipped()
    {
        var text = "[A]\nB=1\n";
        var overrides = new Dictionary<string, Dictionary<string, string>>
        {
            ["Bad]\n[Section"] = new() { ["K"] = "1" },
            ["A"] = new() { ["x=y"] = "1", ["Line\nBreak"] = "1", ["C"] = "va\nlue" },
        };
        Assert.Equal("[A]\nB=1\nC=value\n", AuxInstallService.SetIniValuesInText(text, overrides));
    }

    [Fact]
    public void SeveralKeysInNewSection_AllLandInIt()
    {
        var overrides = new Dictionary<string, Dictionary<string, string>>
        {
            ["INSTALL"] = new() { ["PreventUnloading"] = "1", ["Other"] = "0" },
        };
        var result = AuxInstallService.SetIniValuesInText("[GENERAL]\nA=1", overrides);
        Assert.Equal("[GENERAL]\nA=1\n\n[INSTALL]\nPreventUnloading=1\nOther=0", result);
    }
}
