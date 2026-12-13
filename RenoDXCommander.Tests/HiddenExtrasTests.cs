using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Extras components the user hid from every game's list.</summary>
public class HiddenExtrasTests
{
    [Theory]
    [InlineData(false, false, false, "Shown")]
    [InlineData(true, false, false, "Hidden")]
    [InlineData(true, true, false, "Shown")] // installed in this game: still there to update and remove
    [InlineData(true, false, true, "ShownAsHidden")]
    [InlineData(true, true, true, "Shown")]
    public void RowState(bool hidden, bool installed, bool showHidden, string expected)
        => Assert.Equal(expected, DetailPanelBuilder.RowStateOf(hidden, installed, showHidden).ToString());

    [Fact]
    public void Setting_IsSavedAndRead()
    {
        var saved = new Dictionary<string, string>();
        var vm = new SettingsViewModel();
        vm.HiddenExtras.Add(ExtraIds.OptiScaler);
        vm.HiddenExtras.Add(ExtraIds.Dxvk);
        vm.SaveSettingsToDict(saved);
        var read = new SettingsViewModel();
        read.LoadSettingsFromDict(saved);
        Assert.Equal(new[] { "DXVK", "OptiScaler" }, read.HiddenExtras.OrderBy(x => x));
        read.LoadSettingsFromDict(new Dictionary<string, string>());
        Assert.Empty(read.HiddenExtras);
    }
}
