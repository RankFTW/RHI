using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>
/// Shared hotkey parsing, formatting, and building utilities.
/// Extracted from SettingsHandler — all methods are pure/static.
/// </summary>
public static class HotkeyManager
{
    // ── Hotkey helper methods ──────────────────────────────────────────

    private static readonly Dictionary<int, string> VkNames = new()
    {
        [8] = N("Backspace"), [9] = N("Tab"), [13] = N("Enter"), [19] = N("Pause"), [20] = N("Caps Lock"),
        [27] = N("Escape"), [32] = N("Space"), [33] = N("Page Up"), [34] = N("Page Down"),
        [35] = N("End"), [36] = N("Home"), [37] = N("Left"), [38] = N("Up"), [39] = N("Right"), [40] = N("Down"),
        [44] = N("Print Screen"), [45] = N("Insert"), [46] = N("Delete"),
        [48] = "0", [49] = "1", [50] = "2", [51] = "3", [52] = "4",
        [53] = "5", [54] = "6", [55] = "7", [56] = "8", [57] = "9",
        [65] = "A", [66] = "B", [67] = "C", [68] = "D", [69] = "E", [70] = "F",
        [71] = "G", [72] = "H", [73] = "I", [74] = "J", [75] = "K", [76] = "L",
        [77] = "M", [78] = "N", [79] = "O", [80] = "P", [81] = "Q", [82] = "R",
        [83] = "S", [84] = "T", [85] = "U", [86] = "V", [87] = "W", [88] = "X",
        [89] = "Y", [90] = "Z",
        [96] = "Num 0", [97] = "Num 1", [98] = "Num 2", [99] = "Num 3", [100] = "Num 4",
        [101] = "Num 5", [102] = "Num 6", [103] = "Num 7", [104] = "Num 8", [105] = "Num 9",
        [106] = "Num *", [107] = "Num +", [109] = "Num -", [110] = "Num .", [111] = "Num /",
        [112] = "F1", [113] = "F2", [114] = "F3", [115] = "F4", [116] = "F5", [117] = "F6",
        [118] = "F7", [119] = "F8", [120] = "F9", [121] = "F10", [122] = "F11", [123] = "F12",
        [124] = "F13", [125] = "F14", [126] = "F15", [127] = "F16", [128] = "F17", [129] = "F18",
        [130] = "F19", [131] = "F20", [132] = "F21", [133] = "F22", [134] = "F23", [135] = "F24",
        [144] = N("Num Lock"), [145] = N("Scroll Lock"),
        [186] = ";", [187] = "=", [188] = ",", [189] = "-", [190] = ".", [191] = "/",
        [192] = "`", [219] = "[", [220] = "\\", [221] = "]", [222] = "'",
    };

    /// <summary>
    /// Parses a KeyOverlay format string "vk,ctrl,shift,alt" into its components.
    /// Returns (vkCode, shift, ctrl, alt). Returns default (36, false, false, false) on invalid input.
    /// </summary>
    public static (int vk, bool shift, bool ctrl, bool alt) ParseHotkeyString(string value)
    {
        try
        {
            var parts = value.Split(',');
            if (parts.Length != 4) return (36, false, false, false);
            return (int.Parse(parts[0]), parts[2] != "0", parts[1] != "0", parts[3] != "0");
        }
        catch
        {
            return (36, false, false, false);
        }
    }

    /// <summary>
    /// Builds a KeyOverlay format string from components.
    /// ReShade format: "vk,ctrl,shift,alt"
    /// </summary>
    public static string BuildHotkeyString(int vk, bool shift, bool ctrl, bool alt)
    {
        return $"{vk},{(ctrl ? 1 : 0)},{(shift ? 1 : 0)},{(alt ? 1 : 0)}";
    }

    /// <summary>Builds a ReShade screenshot shortcut, using Backspace to clear it.</summary>
    public static string BuildScreenshotHotkeyString(int vk, bool shift, bool ctrl, bool alt)
    {
        return vk == 8 ? "0,0,0,0" : BuildHotkeyString(vk, shift, ctrl, alt);
    }

    /// <summary>
    /// Formats a hotkey into a human-readable display string.
    /// Modifier order: Ctrl, Shift, Alt, then the main key name.
    /// </summary>
    public static string FormatHotkeyDisplay(int vk, bool shift, bool ctrl, bool alt)
    {
        if (vk == 0) return L("None");

        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (shift) parts.Add("Shift");
        if (alt) parts.Add("Alt");
        parts.Add(LayoutKeyName(vk) ?? (VkNames.TryGetValue(vk, out var name) ? L(name) : L("Key {0}", vk)));
        return string.Join(" + ", parts);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint code, uint mapType);

    /// <summary>
    /// The character a punctuation key (VK_OEM_*, 186-226) types on the user's keyboard layout. These keys move
    /// between layouts (the ` key is 192 on US keyboards, 223 on UK ones, which showed as "Key 223"). Null for
    /// other keys or when Windows has no character for it.
    /// </summary>
    private static string? LayoutKeyName(int vk)
    {
        if (vk < 186 || vk > 226) return null;
        try
        {
            uint ch = MapVirtualKeyW((uint)vk, 2) & 0x7FFFFFFF; // MAPVK_VK_TO_CHAR; top bit = dead key
            return ch > 32 ? ((char)ch).ToString() : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Formats a KeyOverlay string "vk,shift,ctrl,alt" into a human-readable display string.
    /// </summary>
    public static string FormatHotkeyDisplay(string keyOverlayValue)
    {
        var (vk, shift, ctrl, alt) = ParseHotkeyString(keyOverlayValue);
        return FormatHotkeyDisplay(vk, shift, ctrl, alt);
    }

    /// <summary>
    /// Returns true if the given KeyOverlay string represents the default Home key (36,0,0,0).
    /// </summary>
    public static bool IsDefaultHotkey(string keyOverlayValue)
    {
        return keyOverlayValue == "36,0,0,0";
    }

    /// <summary>
    /// Builds a ReLimiter-format hotkey string from VK code and modifiers.
    /// Format: [Ctrl+][Alt+][Shift+]KeyName (e.g. "Ctrl+F12", "Alt+P", "F1")
    /// </summary>
    public static string BuildUlHotkeyString(int vk, bool shift, bool ctrl, bool alt)
    {
        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        parts.Add(UlKeyName(vk));
        return string.Join("+", parts);
    }

    /// <summary>
    /// The key name ReLimiter reads (its KeyNameToVK in osd.cpp: ImGui names such as "PageUp", "Keypad2",
    /// "Semicolon", "UpArrow"). Keys it has no name for use the hex form ("0x6A"), which it also reads.
    /// </summary>
    public static string UlKeyName(int vk)
    {
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();   // 0-9
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();   // A-Z
        if (vk >= 0x60 && vk <= 0x69) return $"Keypad{vk - 0x60}";     // numpad 0-9
        if (vk >= 0x70 && vk <= 0x87) return $"F{vk - 0x70 + 1}";     // F1-F24
        return vk switch
        {
            0x08 => "Backspace", 0x09 => "Tab", 0x0D => "Enter", 0x13 => "Pause", 0x14 => "CapsLock",
            0x1B => "Escape", 0x20 => "Space", 0x21 => "PageUp", 0x22 => "PageDown", 0x23 => "End",
            0x24 => "Home", 0x25 => "LeftArrow", 0x26 => "UpArrow", 0x27 => "RightArrow", 0x28 => "DownArrow",
            0x2C => "PrintScreen", 0x2D => "Insert", 0x2E => "Delete", 0x90 => "NumLock", 0x91 => "ScrollLock",
            0xBA => "Semicolon", 0xBB => "Equal", 0xBC => "Comma", 0xBD => "Minus", 0xBE => "Period",
            0xBF => "Slash", 0xC0 => "GraveAccent", 0xDB => "LeftBracket", 0xDC => "Backslash",
            0xDD => "RightBracket", 0xDE => "Apostrophe",
            _ => $"0x{vk:X2}",
        };
    }
}
