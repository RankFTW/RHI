using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class NvidiaDriverUpdateTests
{
    [Theory]
    [InlineData("621.47", "621.14", true)]
    [InlineData("621.14", "621.14", false)]
    [InlineData("621.05", "621.14", false)]
    [InlineData("622.00", "621.99", true)]
    [InlineData("621.5", "621.47", false)]   // minor is a number: 5, not 50
    [InlineData("1000.01", "999.99", true)]
    public void IsNewer_compares_numbers(string latest, string installed, bool expected)
        => Assert.Equal(expected, NvidiaDriverHelpers.IsNewer(latest, installed));

    [Theory]
    [InlineData("", "621.14")]
    [InlineData("abc", "621.14")]
    [InlineData("621.47", "")]
    public void IsNewer_false_for_unparsable(string latest, string installed)
        => Assert.False(NvidiaDriverHelpers.IsNewer(latest, installed));

    [Fact]
    public void BuildDida_from_pnp_id()
    {
        Assert.Equal("2B85_10DE_416F_1458", NvidiaDriverHelpers.BuildDida(@"PCI\VEN_10DE&DEV_2B85&SUBSYS_416F1458&REV_A1\4&1234&0&0008"));
        Assert.Null(NvidiaDriverHelpers.BuildDida(@"PCI\VEN_1002&DEV_744C&SUBSYS_0E391002&REV_C8\4&1"));
        Assert.Null(NvidiaDriverHelpers.BuildDida(null));
    }

    [Fact]
    public void BuildLookupUrl_has_encoded_json()
    {
        var url = NvidiaDriverHelpers.BuildLookupUrl("2B85_10DE_416F_1458", false, false, 26200);
        Assert.StartsWith(NvidiaDriverHelpers.LookupBase, url);
        var json = Uri.UnescapeDataString(url[NvidiaDriverHelpers.LookupBase.Length..]);
        Assert.Contains("\"dIDa\":[\"2B85_10DE_416F_1458\"]", json);
        Assert.Contains("\"iLp\":\"0\"", json);
        Assert.Contains("\"upCRD\":\"0\"", json);
        Assert.Contains("\"osB\":\"26200\"", json);
        var studio = Uri.UnescapeDataString(NvidiaDriverHelpers.BuildLookupUrl("A_B_C_D", true, true, 1)[NvidiaDriverHelpers.LookupBase.Length..]);
        Assert.Contains("\"iLp\":\"1\"", studio);
        Assert.Contains("\"upCRD\":\"1\"", studio);
    }

    private const string Sample = "{\"IDS\":[{\"downloadInfo\":{\"Version\":\"621.47\",\"ReleaseDateTime\":\"2026-12-01T00:00:00+0000\"," +
        "\"DownloadURL\":\"https:\\/\\/international-gfe.download.nvidia.com\\/Windows\\/621.47\\/621.47-desktop-win10-win11-64bit-international-dch-whql-g.exe\"," +
        "\"DetailsURL\":\"https:\\/\\/www.nvidia.com\\/en-us\\/drivers\\/details\\/288950\\/\",\"IsBeta\":0,\"IsWHQL\":1,\"DownloadURLFileSize\":\"1.04 GB\"}}]}";

    [Fact]
    public void ParseAnswer_reads_the_real_excerpt()
    {
        var info = NvidiaDriverHelpers.ParseAnswer(Sample);
        Assert.NotNull(info);
        Assert.Equal("621.47", info!.Version);
        Assert.EndsWith("621.47-desktop-win10-win11-64bit-international-dch-whql-g.exe", info.DownloadUrl);
        Assert.Equal("https://www.nvidia.com/en-us/drivers/details/288950/", info.DetailsUrl);
        Assert.False(info.IsBeta);
        Assert.True(info.IsWhql);
        Assert.Equal(2026, info.Released!.Value.Year);
        Assert.Equal(12, info.Released.Value.Month);
        Assert.InRange(info.SizeBytes, 1_100_000_000L, 1_130_000_000L);
    }

    [Fact]
    public void ParseAnswer_handles_numbers_instead_of_strings()
    {
        var json = "{\"IDS\":[{\"downloadInfo\":{\"Version\":621.47,\"DownloadURL\":\"https://x.nvidia.com/a.exe\",\"IsBeta\":\"0\",\"IsWHQL\":\"1\",\"DownloadURLFileSize\":1234}}]}";
        // 621.47 as a JSON number reads as "621.47"
        var info = NvidiaDriverHelpers.ParseAnswer(json);
        Assert.NotNull(info);
        Assert.Equal("621.47", info!.Version);
        Assert.True(info.IsWhql);
        Assert.Equal(1234, info.SizeBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"IDS\":[]}")]
    [InlineData("{\"IDS\":[{\"downloadInfo\":{\"Version\":\"621.47\",\"DownloadURL\":\"http://insecure/a.exe\"}}]}")]
    public void ParseAnswer_null_when_unusable(string json) => Assert.Null(NvidiaDriverHelpers.ParseAnswer(json));

    private const string SetupCfg =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<setup>\n  <manifest>\n" +
        "    <file name=\"${{EulaHtmlFile}}\" source=\"x\"/>\n" +
        "    <file name=\"${{FunctionalConsentFile}}\" source=\"y\"/>\n" +
        "    <file name=\"${{PrivacyPolicyFile}}\" source=\"z\"/>\n" +
        "    <file name=\"keep.dll\" source=\"k\"/>\n  </manifest>\n</setup>";

    [Fact]
    public void EditSetupCfg_removes_the_three_nodes_only()
    {
        var result = NvidiaDriverHelpers.EditSetupCfg(SetupCfg, out var removed);
        Assert.Equal(3, removed);
        Assert.NotNull(result);
        Assert.DoesNotContain("EulaHtmlFile", result);
        Assert.DoesNotContain("FunctionalConsentFile", result);
        Assert.DoesNotContain("PrivacyPolicyFile", result);
        Assert.Contains("keep.dll", result);
    }

    [Fact]
    public void EditSetupCfg_null_for_non_xml() => Assert.Null(NvidiaDriverHelpers.EditSetupCfg("<<<", out _));

    [Fact]
    public void EditPresentationsCfg_empties_the_two_urls()
    {
        var cfg = "<presentations>\n<string name=\"ProgressPresentationUrl\" value=\"${{ProgressPresentationUrl}}\"/>\n" +
                  "<string name=\"ProgressPresentationSelectedPackageUrl\" value=\"abc\"/>\n<string name=\"Other\" value=\"keep\"/>\n</presentations>";
        var result = NvidiaDriverHelpers.EditPresentationsCfg(cfg, out var changed);
        Assert.Equal(2, changed);
        Assert.Contains("name=\"ProgressPresentationUrl\" value=\"\"", result);
        Assert.Contains("name=\"ProgressPresentationSelectedPackageUrl\" value=\"\"", result);
        Assert.Contains("value=\"keep\"", result);
    }

    [Fact]
    public void PlanPrune_keeps_chosen_components_and_required_files()
    {
        var folders = new[] { "Display.Driver", "HDAudio", "NvCpl", "PhysX", "NvApp", "NvBackend", "NvTelemetry", "NVI2", "NVPCF", "PPC", "Unknown" };
        var files = new[] { "setup.exe", "setup.cfg", "EULA.txt", "license.txt", "ListDevices.txt", "junk.bin" };
        var (df, dfi) = NvidiaDriverHelpers.PlanPrune(folders, files, NvidiaDriverHelpers.DefaultComponentIds(false), laptop: false);
        Assert.Contains("PhysX", df);
        Assert.Contains("NvApp", df);
        Assert.Contains("NvBackend", df);
        Assert.Contains("NvTelemetry", df);
        Assert.Contains("Unknown", df);
        Assert.Contains("NVPCF", df); // desktop: not kept
        Assert.DoesNotContain("Display.Driver", df);
        Assert.Contains("HDAudio", df); // Driver only: no HD Audio (user decision 2 Dec 2026)
        Assert.Contains("NvCpl", df); // not offered: current drivers don't bundle the Control Panel
        Assert.DoesNotContain("NVI2", df);
        Assert.Equal(new[] { "junk.bin" }, dfi);

        var (dfLaptop, _) = NvidiaDriverHelpers.PlanPrune(folders, files, new[] { "Display.Driver", "NvApp" }, laptop: true);
        Assert.DoesNotContain("NVPCF", dfLaptop);
        Assert.DoesNotContain("PPC", dfLaptop);
        Assert.DoesNotContain("NvBackend", dfLaptop);
        Assert.Contains("HDAudio", dfLaptop);
    }

    [Fact]
    public void Component_defaults()
    {
        var desktop = NvidiaDriverHelpers.DefaultComponentIds(false);
        Assert.Contains("Display.Driver", desktop);
        Assert.DoesNotContain("HDAudio", desktop);
        Assert.DoesNotContain("NvCpl", desktop);
        Assert.DoesNotContain("PhysX", desktop);
        Assert.DoesNotContain("NvApp", desktop);
        Assert.DoesNotContain("NVPCF", desktop);
        Assert.Contains("NVPCF", NvidiaDriverHelpers.DefaultComponentIds(true));
        Assert.Contains("Display.Driver", NvidiaDriverHelpers.EffectiveComponents(Array.Empty<string>(), false));
        Assert.Equal(new[] { "PhysX" }, NvidiaDriverHelpers.ComponentIdsFromSetting("NvCpl,Bogus,PhysX", false));
    }
    [Fact]
    public void ParseAnswer_reads_getDispDrvrByDevid_DriverAttributes()
    {
        // Shape of the real getDispDrvrByDevid answer (2 Dec 2026), trimmed
        var json = "{\"MethodCalled\":\"x\",\"criteria\":{\"overallState\":\"true\"},\"DriverAttributes\":{\"ID\":\"288950\","
                 + "\"ReleaseDateTime\":\"2026-12-01T00:00:00+0000\",\"Version\":\"621.47\",\"IsBeta\":0,\"IsWHQL\":1,"
                 + "\"DetailsURL\":\"https:\\/\\/www.nvidia.com\\/en-us\\/drivers\\/details\\/288950\\/\","
                 + "\"DownloadURL\":\"https:\\/\\/international-gfe.download.nvidia.com\\/Windows\\/621.47\\/621.47-desktop-win10-win11-64bit-international-dch-whql-g.exe\","
                 + "\"DownloadURLAdmin\":\"https:\\/\\/us.download.nvidia.com\\/Windows\\/621.47\\/621.47-desktop-win10-win11-64bit-international-dch-whql.exe\"},"
                 + "\"DriverAttributesBeta\":null}";
        var info = NvidiaDriverHelpers.ParseAnswer(json);
        Assert.NotNull(info);
        Assert.Equal("621.47", info!.Version);
        Assert.Equal("https://us.download.nvidia.com/Windows/621.47/621.47-desktop-win10-win11-64bit-international-dch-whql.exe", info.DownloadUrl);
        Assert.Equal("https://www.nvidia.com/en-us/drivers/details/288950/", info.DetailsUrl);
        Assert.True(info.IsWhql);
        Assert.False(info.IsBeta);
    }

    [Fact]
    public void ReadNviRequires_maps_package_names_to_folders()
    {
        var nvi = "<nvi name=\"NvApp\"><dependencies><package type=\"requires\" package=\"Display.NvApp.NvBackend\"/>"
                + "<package type=\"requires\" package=\"NvContainer.LocalSystem\"/><package type=\"optional\" package=\"PhysX\"/>"
                + "<package type=\"requires\" package=\"NvAbHub\"/></dependencies></nvi>";
        Assert.Equal(new[] { "NvBackend", "NvContainer", "NvAbHub" }, NvidiaDriverHelpers.ReadNviRequires(nvi));
        Assert.Empty(NvidiaDriverHelpers.ReadNviRequires("not xml"));
    }

    [Fact]
    public void PlanPrune_keeps_required_folders_transitively()
    {
        var folders = new[] { "Display.Driver", "NVI2", "NvApp", "NvBackend", "NvContainer", "NvAbHub", "PhysX", "NvTelemetry" };
        var requires = new Dictionary<string, List<string>>
        {
            ["NvApp"] = new() { "NvBackend" },
            ["NvBackend"] = new() { "NvContainer" },
            ["NvContainer"] = new() { "NvAbHub" },
        };
        var (withApp, _) = NvidiaDriverHelpers.PlanPrune(folders, Array.Empty<string>(), new[] { "NvApp" }, false, requires);
        Assert.DoesNotContain("NvAbHub", withApp);
        Assert.DoesNotContain("NvBackend", withApp);
        Assert.Contains("PhysX", withApp);
        Assert.Contains("NvTelemetry", withApp);
        var (driverOnly, _) = NvidiaDriverHelpers.PlanPrune(folders, Array.Empty<string>(), Array.Empty<string>(), false, requires);
        Assert.Contains("NvAbHub", driverOnly);
        Assert.Contains("NvApp", driverOnly);
    }
}
