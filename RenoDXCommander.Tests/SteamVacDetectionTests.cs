using System.Text;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class SteamVacDetectionTests
{
    private static byte[] BuildKv(string name, bool includeVac, bool vacAsInt32 = false, string? appType = null)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8);

        void WriteStr(string s) { bw.Write(Encoding.UTF8.GetBytes(s)); bw.Write((byte)0); }

        bw.Write((byte)0); WriteStr("appinfo");
        bw.Write((byte)0); WriteStr("common");
        bw.Write((byte)1); WriteStr("name"); WriteStr(name);
        if (appType != null)
        {
            bw.Write((byte)1); WriteStr("type"); WriteStr(appType);
        }
        if (includeVac)
        {
            bw.Write((byte)0); WriteStr("category");
            if (vacAsInt32)
            {
                bw.Write((byte)2); WriteStr("category_8"); bw.Write(1);
            }
            else
            {
                bw.Write((byte)1); WriteStr("category_8"); WriteStr("1");
            }
            bw.Write((byte)8); // end category
        }
        bw.Write((byte)8); // end common
        bw.Write((byte)8); // end appinfo
        return ms.ToArray();
    }

    [Fact]
    public void FindMetadata_DetectsVacCategory8_AsString()
    {
        var kv = BuildKv("Counter-Strike 2", includeVac: true, vacAsInt32: false);
        var (name, isVac, _) = SteamAppInfoReader.FindMetadata(kv, null);
        Assert.Equal("Counter-Strike 2", name);
        Assert.True(isVac);
    }

    [Fact]
    public void FindMetadata_DetectsVacCategory8_AsInt32()
    {
        var kv = BuildKv("Team Fortress 2", includeVac: true, vacAsInt32: true);
        var (name, isVac, _) = SteamAppInfoReader.FindMetadata(kv, null);
        Assert.Equal("Team Fortress 2", name);
        Assert.True(isVac);
    }

    [Fact]
    public void FindMetadata_NonVacGame_ReturnsFalse()
    {
        var kv = BuildKv("Hollow Knight", includeVac: false);
        var (name, isVac, _) = SteamAppInfoReader.FindMetadata(kv, null);
        Assert.Equal("Hollow Knight", name);
        Assert.False(isVac);
    }

    [Theory]
    [InlineData("Tool", true)]
    [InlineData("Application", true)]
    [InlineData("Driver", true)]
    [InlineData("DLC", true)]
    [InlineData("Music", true)]
    [InlineData("Video", true)]
    [InlineData("Game", false)]
    [InlineData("Demo", false)]
    [InlineData("Beta", false)]
    [InlineData(null, false)]
    public void FindMetadata_ReadsAppType_AndClassifiesNonGames(string? appType, bool expectedNonGame)
    {
        var kv = BuildKv("Test App", includeVac: false, appType: appType);
        var (_, _, readType) = SteamAppInfoReader.FindMetadata(kv, null);
        Assert.Equal(appType, readType);
        Assert.Equal(expectedNonGame, SteamAppInfoReader.IsNonGameAppType(readType));
    }
}
