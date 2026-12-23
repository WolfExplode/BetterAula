namespace BetterAula.Core;

/// <summary>Names for the 32-bit codes a key can be assigned.</summary>
internal static class KeyCodes
{
    public sealed record Entry(uint Code, string Name, string Group);

    [Flags] public enum Modifiers { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Win = 8 }

    public static readonly IReadOnlyList<Entry> All = Build();
    private static readonly Dictionary<uint, string> Names = All.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.First().Name);

    public static bool IsPlainKey(uint code) => code is > 0 and <= 0xFF;

    /// <summary>A shortcut the keyboard sends by itself, such as Ctrl+C.</summary>
    public static uint Combo(Modifiers modifiers, uint key)
    {
        if (!IsPlainKey(key)) throw new ArgumentException("Shortcuts need an ordinary key", nameof(key));
        return modifiers == Modifiers.None ? key : (uint)modifiers << 16 | key << 8;
    }

    public static string Name(uint code)
    {
        if (Names.TryGetValue(code, out string? name)) return name;
        uint key = code >> 8 & 0xFF, held = code >> 16 & 0xFF;
        if (code >> 24 == 0 && (code & 0xFF) == 0 && key != 0 && held is > 0 and < 16)
            return $"{((Modifiers)held).ToString().Replace(", ", "+")}+{Name(key)}";
        return (code >> 24) switch
        {
            3 => "Macro",
            7 => "Keyboard function",
            8 => "Lighting control",
            9 => $"Profile {(code & 0xFF) + 1}",
            _ => $"Code {code:X8}"
        };
    }

    private static List<Entry> Build()
    {
        List<Entry> list = [];
        void Add(string group, params (uint Code, string Name)[] items) => list.AddRange(items.Select(i => new Entry(i.Code, i.Name, group)));

        for (uint i = 0; i < 26; i++) Add("Letters", (0x04 + i, ((char)('A' + i)).ToString()));
        for (uint i = 0; i < 10; i++) Add("Numbers and symbols", (0x1E + i, ((i + 1) % 10).ToString()));
        Add("Numbers and symbols", (0x35, "`"), (0x2D, "-"), (0x2E, "="), (0x2F, "["), (0x30, "]"), (0x31, "\\"), (0x33, ";"), (0x34, "'"), (0x36, ","), (0x37, "."), (0x38, "/"));
        for (uint i = 0; i < 12; i++) Add("Function keys", (0x3A + i, $"F{i + 1}"));
        Add("Editing and navigation", (0x29, "Esc"), (0x2B, "Tab"), (0x39, "Caps Lock"), (0x2C, "Space"), (0x28, "Enter"), (0x2A, "Backspace"), (0x49, "Insert"), (0x4C, "Delete"),
            (0x4A, "Home"), (0x4D, "End"), (0x4B, "Page Up"), (0x4E, "Page Down"), (0x52, "Up"), (0x51, "Down"), (0x50, "Left"), (0x4F, "Right"),
            (0x46, "Print Screen"), (0x47, "Scroll Lock"), (0x48, "Pause"), (0x65, "Menu"));
        Add("Modifiers", (0x10000, "Left Ctrl"), (0x20000, "Left Shift"), (0x40000, "Left Alt"), (0x80000, "Left Win"),
            (0x100000, "Right Ctrl"), (0x200000, "Right Shift"), (0x400000, "Right Alt"), (0x800000, "Right Win"), (0xD000000, "Fn"), (0xD010000, "Fn1"));
        Add("Number pad", (0x53, "Num Lock"), (0x54, "Num /"), (0x55, "Num *"), (0x56, "Num -"), (0x57, "Num +"), (0x58, "Num Enter"), (0x63, "Num ."), (0x62, "Num 0"));
        for (uint i = 1; i < 10; i++) Add("Number pad", (0x58 + i, $"Num {i}"));
        Add("Media", (0x20000CD, "Play / pause"), (0x20000B5, "Next track"), (0x20000B6, "Previous track"), (0x20000B7, "Stop"), (0x20000E2, "Mute"),
            (0x20000E9, "Volume up"), (0x20000EA, "Volume down"), (0x200006F, "Screen brighter"), (0x2000070, "Screen dimmer"));
        Add("Open", (0x2000194, "This PC"), (0x2000223, "Browser"), (0x200018A, "Mail"), (0x2000183, "Media player"), (0x2000192, "Calculator"));
        Add("Mouse", (0x1010100, "Left click"), (0x1020100, "Right click"), (0x1030100, "Middle click"), (0x1040100, "Mouse back"), (0x1050100, "Mouse forward"));
        Add("Keyboard", (0x9000000, "Profile 1"), (0x9000001, "Profile 2"), (0x9000002, "Profile 3"), (0x700000E, "Windows mode"), (0x700000F, "Mac mode"));
        Add("Other", (0, "Nothing"));
        return list;
    }
}
