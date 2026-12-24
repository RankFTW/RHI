using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class ConsoleCommandParserTests
{
    [Fact]
    public void Tokenize_HandlesQuotedGameNamesAndFlags()
    {
        var tokens = ConsoleCommandParser.Tokenize("install reshade \"Alan Wake 2\" --store Epic --force");
        Assert.Equal(new[] { "install", "reshade", "Alan Wake 2", "--store", "Epic", "--force" }, tokens);
    }

    [Fact]
    public void Parse_BuiltInsAndOptionalPrefix()
    {
        Assert.Equal(ConsoleBuiltIn.Help, ConsoleCommandParser.Parse("help").BuiltIn);
        Assert.Equal(ConsoleBuiltIn.Help, ConsoleCommandParser.Parse("rhi help").BuiltIn);
        Assert.Equal(ConsoleBuiltIn.Clear, ConsoleCommandParser.Parse("clear").BuiltIn);
        Assert.Equal(ConsoleBuiltIn.Clear, ConsoleCommandParser.Parse("cls").BuiltIn);
    }

    [Fact]
    public void Parse_InstallAndDriverSettingsAndSubcommands()
    {
        var inst = ConsoleCommandParser.Parse("rhi.cli install reshade \"Alan Wake 2\" --store Epic --force");
        Assert.Null(inst.Error);
        Assert.NotNull(inst.Request);
        Assert.Equal("install", inst.Request!.Command);
        Assert.Equal("reshade", inst.Request.Component);
        Assert.Equal("Alan Wake 2", inst.Request.Game);
        Assert.Equal("Epic", inst.Request.Store);
        Assert.Equal("true", inst.Request.Options?["force"]);

        var drv = ConsoleCommandParser.Parse("driver-settings \"Cyberpunk 2077\" --fps 120 --present-method dxgi");
        Assert.Null(drv.Error);
        Assert.Equal("driver-settings", drv.Request!.Command);
        Assert.Equal("Cyberpunk 2077", drv.Request.Game);
        Assert.Equal("120", drv.Request.Options?["fps"]);
        Assert.Equal("dxgi", drv.Request.Options?["present-method"]);

        var set = ConsoleCommandParser.Parse("settings set --global-present-method dxgi");
        Assert.Null(set.Error);
        Assert.Equal("settings-set", set.Request!.Command);
        Assert.Equal("dxgi", set.Request.Options?["global-present-method"]);

        var dlss = ConsoleCommandParser.Parse("dlss status \"Alan Wake 2\"");
        Assert.Null(dlss.Error);
        Assert.Equal("dlss-status", dlss.Request!.Command);
        Assert.Equal("Alan Wake 2", dlss.Request.Game);
    }

    [Fact]
    public void Parse_BulkAndReplaceCommands()
    {
        var bulkUn = ConsoleCommandParser.Parse("bulk-uninstall relimiter --all");
        Assert.Null(bulkUn.Error);
        Assert.Equal("bulk-uninstall", bulkUn.Request!.Command);
        Assert.Equal("relimiter", bulkUn.Request.Component);
        Assert.Equal("true", bulkUn.Request.Options?["all"]);

        var shortBulk = ConsoleCommandParser.Parse("uninstall relimiter --all");
        Assert.Null(shortBulk.Error);
        Assert.Equal("bulk-uninstall", shortBulk.Request!.Command);
        Assert.Equal("relimiter", shortBulk.Request.Component);

        var rep = ConsoleCommandParser.Parse("replace relimiter display-commander");
        Assert.Equal(ConsoleBuiltIn.Replace, rep.BuiltIn);
        Assert.Equal("relimiter", rep.ReplaceFrom);
        Assert.Equal("display-commander", rep.ReplaceTo);
    }

    [Fact]
    public void Parse_MissingRequiredArgsReturnsUsageError()
    {
        var bad = ConsoleCommandParser.Parse("install reshade");
        Assert.Null(bad.Request);
        Assert.NotNull(bad.Error);
    }
}
