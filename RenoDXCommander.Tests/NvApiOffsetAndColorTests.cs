using System.Buffers.Binary;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Covers NVDRS_SETTING_V1 BINARY/QWORD/DWORD offsets, NV_BPC constants, and snapshot defaults.</summary>
public class NvApiOffsetAndColorTests
{
    private static byte[] MakeBuffer() => new byte[12320];

    [Fact]
    public void ReadNumericSetting_ReadsBinaryLengthAt8220AndDataAt8224()
    {
        var buf = MakeBuffer();
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4104, 4), 1); // BINARY
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(8216, 4), 0x7FFF); // garbage at old wrong length offset
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(8220, 4), 8); // real valueLength
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(8224, 8), 0x0000000080000000UL); // 2 GB

        Assert.Equal(0x0000000080000000UL, DlssPresetService.ReadNumericSettingFromNvDrsBuffer(buf));
    }

    [Fact]
    public void ReadNumericSetting_BinaryTooShort_ReturnsZero()
    {
        var buf = MakeBuffer();
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4104, 4), 1); // BINARY
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(8216, 4), 16); // old wrong offset must be ignored
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(8220, 4), 4); // < 8 bytes
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(8224, 8), 0x0000000040000000UL);

        Assert.Equal(0UL, DlssPresetService.ReadNumericSettingFromNvDrsBuffer(buf));
    }

    [Fact]
    public void ReadNumericSetting_ReadsQwordAt8220()
    {
        var buf = MakeBuffer();
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4104, 4), 4); // QWORD
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(8220, 8), 0x0000000100000000UL); // 4 GB

        Assert.Equal(0x0000000100000000UL, DlssPresetService.ReadNumericSettingFromNvDrsBuffer(buf));
    }

    [Fact]
    public void ReadNumericSetting_ReadsDwordAt8220()
    {
        var buf = MakeBuffer();
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4104, 4), 0); // DWORD
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8220, 4), 0x12345678u);

        Assert.Equal(0x12345678UL, DlssPresetService.ReadNumericSettingFromNvDrsBuffer(buf));
    }

    [Theory]
    [InlineData(NvColorService.BPC_6, "6 bpc")]
    [InlineData(NvColorService.BPC_8, "8 bpc")]
    [InlineData(NvColorService.BPC_10, "10 bpc")]
    [InlineData(NvColorService.BPC_12, "12 bpc")]
    [InlineData(NvColorService.BPC_16, "16 bpc")]
    public void NvColorService_BpcConstantsRoundTripWithLabels(byte value, string label)
    {
        Assert.Equal(label, NvColorService.BpcToLabel(value));
        Assert.Equal(value, NvColorService.LabelToBpc(label));
    }

    [Fact]
    public void NvApiSettingsSnapshot_DefaultUsesValidDriverDefaults()
    {
        var def = NvApiSettingsSnapshot.Default;
        Assert.Equal(0x00004000u, def.ShaderCacheSize);
        Assert.Equal(0x00000001u, def.ShaderPrecompile);
        Assert.Equal(0x00000001u, def.GSyncMode);
        Assert.Equal(0x00000001u, def.GSyncEnabled);
    }

    [Fact]
    public void ShaderCacheSizeOptions_IncludesDisabledZero()
        => Assert.Equal(0x00000000u, DlssPresetService.ShaderCacheSizeOptions[0].Value);
}
