// GamepadBatteryService.cs -- reads battery status for connected gamepads (PlayStation HID reports,
// Windows.Gaming.Input battery reports, and XInputGetBatteryInformation fallback) for the RHI Overlay.
// Always called off the UI thread; never installs drivers or opens exclusive handles.

using System.Runtime.InteropServices;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

public enum GamepadBatteryStatus { Discharging, Charging, Full, Wired, Unknown }
public enum GamepadBatteryTier { Empty, Low, Medium, Full }

public readonly record struct GamepadBatteryInfo(
    string Name,
    int? Percent,
    GamepadBatteryTier? Tier,
    GamepadBatteryStatus Status);

public static class GamepadBatteryService
{
    private const byte BatteryDevTypeGamepad = 0x00;
    private const byte BatteryTypeDisconnected = 0x00;
    private const byte BatteryTypeWired = 0x01;
    private const byte BatteryTypeAlkaline = 0x02;
    private const byte BatteryTypeNimh = 0x03;

    private const byte BatteryLevelEmpty = 0x00;
    private const byte BatteryLevelLow = 0x01;
    private const byte BatteryLevelMedium = 0x02;
    private const byte BatteryLevelFull = 0x03;

    private const uint ErrorSuccess = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputBatteryInformation
    {
        public byte BatteryType;
        public byte BatteryLevel;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
    private static extern uint XInputGetBatteryInformation(uint userIndex, byte devType, out XInputBatteryInformation info);

    /// <summary>
    /// Reads the battery of the first connected controller with battery telemetry.
    /// Safe to call on a background thread; returns null when no controller is connected.
    /// </summary>
    internal static GamepadBatteryInfo? Read(PlayStationPadReader? psPad)
    {
        // 1. Native PlayStation pad (DualShock 4 / DualSense / DualSense Edge) — exact 10% steps + charging from HID report
        if (psPad != null && psPad.TryGetBattery(out var psBattery))
            return psBattery;

        // 2. Windows.Gaming.Input — gives exact mWh percentage on Xbox Series / One over Bluetooth & Xbox Wireless
        if (TryReadWinRtBattery() is { } winRt)
            return winRt;

        // 3. XInput fallback — works for Xbox Wireless / wired / virtual XInput pads
        return TryReadXInputBattery();
    }

    private static GamepadBatteryInfo? TryReadWinRtBattery()
    {
        try
        {
            var pads = Windows.Gaming.Input.Gamepad.Gamepads;
            if (pads == null || pads.Count == 0) return null;
            for (int i = 0; i < pads.Count; i++)
            {
                var report = pads[i].TryGetBatteryReport();
                if (report == null) continue;
                var status = report.Status;
                if (status == Windows.System.Power.BatteryStatus.NotPresent) continue;

                int? pct = null;
                if (report.FullChargeCapacityInMilliwattHours is > 0 and int full
                    && report.RemainingCapacityInMilliwattHours is >= 0 and int rem)
                {
                    pct = Math.Clamp((int)Math.Round(rem * 100.0 / full), 0, 100);
                }

                if (pct == null) continue;

                var mappedStatus = status switch
                {
                    Windows.System.Power.BatteryStatus.Charging => GamepadBatteryStatus.Charging,
                    Windows.System.Power.BatteryStatus.Idle when pct >= 98 => GamepadBatteryStatus.Full,
                    Windows.System.Power.BatteryStatus.Discharging => GamepadBatteryStatus.Discharging,
                    _ => GamepadBatteryStatus.Discharging,
                };
                return new GamepadBatteryInfo("Gamepad", pct, TierFromPercent(pct.Value), mappedStatus);
            }
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[GamepadBatteryService.TryReadWinRtBattery] {ex.Message}");
        }
        return null;
    }

    private static GamepadBatteryInfo? TryReadXInputBattery()
    {
        for (int slot = 0; slot < 4; slot++)
        {
            if (!XInput.TryGetState(slot, out _)) continue;
            if (XInputGetBatteryInformation((uint)slot, BatteryDevTypeGamepad, out var info) != ErrorSuccess)
                continue;
            if (ParseXInputBattery(info.BatteryType, info.BatteryLevel) is { } parsed)
                return parsed;
        }
        return null;
    }

    /// <summary>Pure parser for XInputGetBatteryInformation bytes (unit-tested).</summary>
    public static GamepadBatteryInfo? ParseXInputBattery(byte batteryType, byte batteryLevel)
    {
        if (batteryType == BatteryTypeDisconnected) return null;
        if (batteryType == BatteryTypeWired)
            return new GamepadBatteryInfo("Gamepad", null, null, GamepadBatteryStatus.Wired);
        if (batteryType is not (BatteryTypeAlkaline or BatteryTypeNimh))
            return null;

        var tier = batteryLevel switch
        {
            BatteryLevelEmpty  => GamepadBatteryTier.Empty,
            BatteryLevelLow    => GamepadBatteryTier.Low,
            BatteryLevelMedium => GamepadBatteryTier.Medium,
            BatteryLevelFull   => GamepadBatteryTier.Full,
            _                  => GamepadBatteryTier.Medium,
        };
        var status = tier == GamepadBatteryTier.Full ? GamepadBatteryStatus.Full : GamepadBatteryStatus.Discharging;
        return new GamepadBatteryInfo("Gamepad", null, tier, status);
    }

    public static GamepadBatteryTier TierFromPercent(int percent) => percent switch
    {
        <= 10 => GamepadBatteryTier.Empty,
        <= 25 => GamepadBatteryTier.Low,
        <= 65 => GamepadBatteryTier.Medium,
        _     => GamepadBatteryTier.Full,
    };

    /// <summary>Fill fraction (0.0–1.0) for the mini battery bar.</summary>
    public static double FillFraction(GamepadBatteryInfo info)
    {
        if (info.Status == GamepadBatteryStatus.Wired) return 1.0;
        if (info.Percent is { } pct) return Math.Clamp(pct / 100.0, 0.0, 1.0);
        return info.Tier switch
        {
            GamepadBatteryTier.Empty  => 0.08,
            GamepadBatteryTier.Low    => 0.25,
            GamepadBatteryTier.Medium => 0.60,
            GamepadBatteryTier.Full   => 1.00,
            _                         => 0.50,
        };
    }

    /// <summary>True when the battery is low enough to highlight in red.</summary>
    public static bool IsLow(GamepadBatteryInfo info) =>
        info.Status is GamepadBatteryStatus.Discharging
        && (info.Percent is <= 20 || info.Tier is GamepadBatteryTier.Empty or GamepadBatteryTier.Low);

    /// <summary>True when the battery is in the mid/amber range.</summary>
    public static bool IsMedium(GamepadBatteryInfo info) =>
        info.Status is GamepadBatteryStatus.Discharging
        && ((info.Percent is > 20 and < 50) || (info.Percent == null && info.Tier == GamepadBatteryTier.Medium));

    /// <summary>Short localized label for the RHI Overlay top bar.</summary>
    public static string FormatLabel(GamepadBatteryInfo info)
    {
        if (info.Status == GamepadBatteryStatus.Wired)
            return L("Gamepad: Wired");

        if (info.Percent is { } pct)
        {
            return info.Status switch
            {
                GamepadBatteryStatus.Charging => L("Gamepad {0}% (Charging)", pct),
                GamepadBatteryStatus.Full     => L("Gamepad {0}%", pct),
                _                             => L("Gamepad {0}%", pct),
            };
        }

        return info.Tier switch
        {
            GamepadBatteryTier.Empty  => L("Gamepad: Empty"),
            GamepadBatteryTier.Low    => L("Gamepad: Low"),
            GamepadBatteryTier.Medium => L("Gamepad: Medium"),
            GamepadBatteryTier.Full   => L("Gamepad: Full"),
            _                         => L("Gamepad"),
        };
    }
}
