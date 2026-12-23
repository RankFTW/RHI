using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Restore / reset must cover every DLSS override, including ones only the NVIDIA App sets.</summary>
public class DlssOverrideResetTests
{
    [Theory]
    [InlineData(0x10E41E06u)] // Enable Streamline Override
    [InlineData(0x00634291u)] // Forced Model Preset Profile
    [InlineData(0x104D6667u)] // Fixed Frame Generation Count
    [InlineData(0x10308298u)] // Frame generation mode
    [InlineData(0x10E41E01u)] // DLSS latest DLL
    public void Reset_covers_the_setting(uint id) => Assert.Contains(id, DlssPresetService.DlssOverrideSettingIds);

    [Fact]
    public void Reset_list_has_no_duplicates()
        => Assert.Equal(DlssPresetService.DlssOverrideSettingIds.Length, DlssPresetService.DlssOverrideSettingIds.Distinct().Count());
}
