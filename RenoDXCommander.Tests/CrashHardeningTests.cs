using System.Buffers.Binary;
using System.Diagnostics;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

/// <summary>Covers NativeStack x64 CONTEXT/SYMBOL_INFO constants and safe PE/ReadProcessMemory parsing.</summary>
public class CrashHardeningTests
{
    private static byte[] MakeValidPe64(int lfanew = 0x80, uint timeDateStamp = 0x67001234u, uint sizeOfImage = 0x00120000u, uint expRva = 0x00010000u, uint expSize = 0x400u)
    {
        var buf = new byte[lfanew + 0x90];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), 0x5A4D); // MZ
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0x3C, 4), lfanew);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(lfanew, 4), 0x00004550u); // PE\0\0
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(lfanew + 0x08, 4), timeDateStamp);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(lfanew + 0x18, 2), 0x020B); // PE32+
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(lfanew + 0x50, 4), sizeOfImage);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(lfanew + 0x88, 4), expRva);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(lfanew + 0x8C, 4), expSize);
        return buf;
    }

    [Fact]
    public void TryParsePeHeaders_ParsesValidPe64()
    {
        var pe = MakeValidPe64();
        Assert.True(MainViewModel.TryParsePeHeaders(pe, out uint ts, out uint soi, out uint expRva, out uint expSize));
        Assert.Equal(0x67001234u, ts);
        Assert.Equal(0x00120000u, soi);
        Assert.Equal(0x00010000u, expRva);
        Assert.Equal(0x400u, expSize);
    }

    [Fact]
    public void TryParsePeHeaders_RejectsBadMzMagic()
    {
        var pe = MakeValidPe64();
        pe[0] = 0x00;
        Assert.False(MainViewModel.TryParsePeHeaders(pe, out _, out _, out _, out _));
    }

    [Fact]
    public void TryParsePeHeaders_RejectsBadPeSignature()
    {
        var pe = MakeValidPe64();
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(0x80, 4), 0xDEADBEEFu);
        Assert.False(MainViewModel.TryParsePeHeaders(pe, out _, out _, out _, out _));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0x20)]
    [InlineData(0x20000)]
    [InlineData(0x400)] // beyond buffer length
    public void TryParsePeHeaders_RejectsOutOfBoundsLfanew(int badLfanew)
    {
        var buf = new byte[0x200];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), 0x5A4D);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0x3C, 4), badLfanew);
        Assert.False(MainViewModel.TryParsePeHeaders(buf, out _, out _, out _, out _));
    }

    [Fact]
    public void TryParsePeHeaders_RejectsTruncatedBuffer()
    {
        var buf = new byte[0x20];
        Assert.False(MainViewModel.TryParsePeHeaders(buf, out _, out _, out _, out _));
    }

    [Fact]
    public void TryReadSafeBytes_InvalidAddressReturnsFalseWithoutCrash()
    {
        var buf = new byte[16];
        using var proc = Process.GetCurrentProcess();
        Assert.False(MainViewModel.TryReadSafeBytes(proc.Handle, 0x1000UL, buf));
    }

    [Fact]
    public void NativeStackConstants_MatchWin32Amd64Definitions()
    {
        Assert.Equal(88u, MainViewModel.SymbolInfoHeaderSize);
        Assert.True((NativeInterop.CONTEXT_ALL_FLAGS & 0x00100000u) != 0); // CONTEXT_AMD64
    }
}
