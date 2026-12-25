using System.Globalization;

namespace VpxStudio.Core.Controls;

/// <summary>Names for keys by the number they have on every USB keyboard, which is what Visual Pinball keeps.</summary>
public static class KeyNames
{
    private static readonly Dictionary<int, string> Named = new()
    {
        [40] = "Enter", [41] = "Esc", [42] = "Backspace", [43] = "Tab", [44] = "Space", [45] = "-", [46] = "=", [47] = "[", [48] = "]", [49] = "\\",
        [51] = ";", [52] = "'", [53] = "`", [54] = ",", [55] = ".", [56] = "/", [57] = "Caps Lock", [70] = "Print Screen", [71] = "Scroll Lock", [72] = "Pause",
        [73] = "Insert", [74] = "Home", [75] = "Page Up", [76] = "Delete", [77] = "End", [78] = "Page Down", [79] = "Right", [80] = "Left", [81] = "Down", [82] = "Up",
        [83] = "Num Lock", [84] = "Keypad /", [85] = "Keypad *", [86] = "Keypad -", [87] = "Keypad +", [88] = "Keypad Enter", [98] = "Keypad 0", [99] = "Keypad .",
        [224] = "Left Ctrl", [225] = "Left Shift", [226] = "Left Alt", [227] = "Left Super", [228] = "Right Ctrl", [229] = "Right Shift", [230] = "Right Alt", [231] = "Right Super",
    };

    public static string Of(int number) => number switch
    {
        >= 4 and <= 29 => ((char)('A' + number - 4)).ToString(),
        >= 30 and <= 38 => ((char)('1' + number - 30)).ToString(),
        39 => "0",
        >= 58 and <= 69 => "F" + (number - 57).ToString(CultureInfo.InvariantCulture),
        >= 89 and <= 97 => "Keypad " + (number - 88).ToString(CultureInfo.InvariantCulture),
        _ => Named.TryGetValue(number, out var name) ? name : "Key " + number.ToString(CultureInfo.InvariantCulture),
    };
}
