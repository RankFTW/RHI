using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Covers DRS export/import/reset ID completeness and special export key handling.</summary>
public class DrsExportResetTests
{
    [Theory]
    [InlineData(0x10E41E01u)] // DLSS SR latest DLL
    [InlineData(0x10E41E02u)] // DLSS RR latest DLL
    [InlineData(0x10E41E03u)] // DLSS FG latest DLL
    [InlineData(0x10E41E04u)] // DLSS NR latest DLL
    [InlineData(0x10E41E05u)] // DLSS NR Streamline override
    [InlineData(0x10E41E06u)] // DLSS Streamline override
    [InlineData(0x10835002u)] // FPS Limiter V3
    [InlineData(0x10835005u)] // Background FPS Limiter
    [InlineData(0x20324987u)] // Vulkan/DXVK present flags
    public void ManagedSettingIds_contains_expected_ids(uint id)
        => Assert.Contains(id, DlssPresetService.ManagedSettingIds);

    [Fact]
    public void ManagedSettingIds_has_no_duplicates()
        => Assert.Equal(DlssPresetService.ManagedSettingIds.Length, DlssPresetService.ManagedSettingIds.Distinct().Count());

    [Theory]
    [InlineData(0x00AC8497u)] // Shader cache size
    [InlineData(0x00EAD189u)] // Shader pre-compile
    [InlineData(0x1194F158u)] // G-SYNC app mode
    [InlineData(0x1094F1F7u)] // G-SYNC global mode
    [InlineData(0x1094F157u)] // G-SYNC global feature
    [InlineData(0x10A879ACu)] // G-SYNC requested state
    [InlineData(0x10A879CFu)] // G-SYNC state
    [InlineData(0x10029538u)] // G-SYNC indicator
    [InlineData(0x0064B541u)] // Preferred refresh rate
    [InlineData(0x10835002u)] // FPS Limiter V3
    [InlineData(0x10835005u)] // Background FPS Limiter
    [InlineData(0x10562D0Fu)] // DMFG max frame count
    [InlineData(0x10CF4125u)] // DMFG target FPS
    [InlineData(0x00A879CFu)] // VSync mode
    [InlineData(0x1057EB71u)] // Power management mode
    [InlineData(0x000BFA21u)] // ReBAR enable mode
    [InlineData(0x000F00BAu)] // ReBAR feature
    [InlineData(0x00C09D09u)] // ReBAR expr modes
    [InlineData(0x20D690F8u)] // Vulkan present method
    [InlineData(0x20324987u)] // Vulkan present flags
    public void GlobalExportSettingIds_contains_expected_ids(uint id)
        => Assert.Contains(id, DlssPresetService.GlobalExportSettingIds);

    [Fact]
    public void GlobalExportSettingIds_has_no_duplicates()
        => Assert.Equal(DlssPresetService.GlobalExportSettingIds.Length, DlssPresetService.GlobalExportSettingIds.Distinct().Count());

    [Fact]
    public void GlobalResetSettingIds_covers_overrides_and_globals_without_duplicates()
    {
        Assert.Equal(DlssPresetService.GlobalResetSettingIds.Length, DlssPresetService.GlobalResetSettingIds.Distinct().Count());
        foreach (var id in DlssPresetService.DlssOverrideSettingIds)
            Assert.Contains(id, DlssPresetService.GlobalResetSettingIds);
        foreach (var id in DlssPresetService.GlobalExportSettingIds)
        {
            if (id == 0x00EAD189u) // SHADER_PRECOMPILE_ID is explicitly reset to Low (0x01)
                Assert.DoesNotContain(id, DlssPresetService.GlobalResetSettingIds);
            else
                Assert.Contains(id, DlssPresetService.GlobalResetSettingIds);
        }
        Assert.Contains(0x000F00FFu, DlssPresetService.GlobalResetSettingIds); // REBAR_SIZE_LIMIT_ID
    }

    [Theory]
    [InlineData("__global__", true)]
    [InlineData("__displayColor__", true)]
    [InlineData("Cyberpunk 2077", false)]
    [InlineData("global", false)]
    public void IsSpecialProfileExportKey_classifies_metadata_keys(string key, bool expected)
        => Assert.Equal(expected, DlssPresetService.IsSpecialProfileExportKey(key));
}
