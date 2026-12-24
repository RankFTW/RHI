using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public sealed class GamepadBatteryTests
{
    [Fact]
    public void PlayStationReport_DualSense_UsbAndBluetooth()
    {
        // USB report 0x01: byte 53 = (state << 4) | level
        var usb = new byte[64];
        usb[0] = 0x01;
        usb[53] = 0x07; // discharging, level 7 → 75%
        var info = PlayStationReport.ParseBattery(PlayStationModel.DualSense, usb: true, usb);
        Assert.NotNull(info);
        Assert.Equal(75, info!.Value.Percent);
        Assert.Equal(GamepadBatteryStatus.Discharging, info.Value.Status);

        // Bluetooth extended report 0x31: byte 54
        var bt = new byte[78];
        bt[0] = 0x31;
        bt[54] = 0x14; // charging, level 4 → 45%
        var charging = PlayStationReport.ParseBattery(PlayStationModel.DualSense, usb: false, bt);
        Assert.NotNull(charging);
        Assert.Equal(45, charging!.Value.Percent);
        Assert.Equal(GamepadBatteryStatus.Charging, charging.Value.Status);

        bt[54] = 0x20; // full
        var full = PlayStationReport.ParseBattery(PlayStationModel.DualSense, usb: false, bt);
        Assert.NotNull(full);
        Assert.Equal(100, full!.Value.Percent);
        Assert.Equal(GamepadBatteryStatus.Full, full.Value.Status);
    }

    [Fact]
    public void PlayStationReport_DualShock4_UsbAndBluetooth()
    {
        var usb = new byte[64];
        usb[0] = 0x01;
        usb[30] = 0x16; // cable connected (0x10) + level 6 → 60% charging
        var info = PlayStationReport.ParseBattery(PlayStationModel.DualShock4, usb: true, usb);
        Assert.NotNull(info);
        Assert.Equal(60, info!.Value.Percent);
        Assert.Equal(GamepadBatteryStatus.Charging, info.Value.Status);

        var bt = new byte[78];
        bt[0] = 0x11;
        bt[32] = 0x02; // discharging, level 2 → 20%
        var low = PlayStationReport.ParseBattery(PlayStationModel.DualShock4, usb: false, bt);
        Assert.NotNull(low);
        Assert.Equal(20, low!.Value.Percent);
        Assert.True(GamepadBatteryService.IsLow(low.Value));
    }

    [Fact]
    public void XInputBattery_ParsesAllTiersAndWired()
    {
        Assert.Null(GamepadBatteryService.ParseXInputBattery(0x00, 0x00));

        var wired = GamepadBatteryService.ParseXInputBattery(0x01, 0x03);
        Assert.NotNull(wired);
        Assert.Equal(GamepadBatteryStatus.Wired, wired!.Value.Status);
        Assert.False(GamepadBatteryService.IsLow(wired.Value));

        var low = GamepadBatteryService.ParseXInputBattery(0x02, 0x01);
        Assert.NotNull(low);
        Assert.Equal(GamepadBatteryTier.Low, low!.Value.Tier);
        Assert.True(GamepadBatteryService.IsLow(low.Value));

        var full = GamepadBatteryService.ParseXInputBattery(0x03, 0x03);
        Assert.NotNull(full);
        Assert.Equal(GamepadBatteryStatus.Full, full!.Value.Status);
        Assert.Equal(1.0, GamepadBatteryService.FillFraction(full.Value));
    }
}
