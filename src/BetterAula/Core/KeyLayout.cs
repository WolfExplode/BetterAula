namespace BetterAula.Core;

/// <summary>A physical key: the keyboard's position number for it, its label, its place on the board in key units, and its factory code.</summary>
internal sealed record BoardKey(int Position, string Label, double X, int Row, double Width, uint FactoryCode);

/// <summary>The 84 keys of the HERO 84 HE (ANSI).</summary>
internal static class KeyLayout
{
    public const double Columns = 16;
    public const int Rows = 6;

    public static readonly IReadOnlyList<BoardKey> Keys = Build(
        [(1, "Esc", 1, 0x29), (2, "F1", 1, 0x3A), (3, "F2", 1, 0x3B), (4, "F3", 1, 0x3C), (5, "F4", 1, 0x3D), (6, "F5", 1, 0x3E), (7, "F6", 1, 0x3F), (8, "F7", 1, 0x40),
            (9, "F8", 1, 0x41), (10, "F9", 1, 0x42), (11, "F10", 1, 0x43), (12, "F11", 1, 0x44), (13, "F12", 1, 0x45), (95, "PrtSc", 1, 0x46), (98, "Ins", 1, 0x49), (99, "Del", 1, 0x4C)],
        [(14, "`", 1, 0x35), (15, "1", 1, 0x1E), (16, "2", 1, 0x1F), (17, "3", 1, 0x20), (18, "4", 1, 0x21), (19, "5", 1, 0x22), (20, "6", 1, 0x23), (21, "7", 1, 0x24),
            (22, "8", 1, 0x25), (23, "9", 1, 0x26), (24, "0", 1, 0x27), (25, "-", 1, 0x2D), (26, "=", 1, 0x2E), (27, "Backspace", 2, 0x2A), (100, "Home", 1, 0x4A)],
        [(28, "Tab", 1.5, 0x2B), (29, "Q", 1, 0x14), (30, "W", 1, 0x1A), (31, "E", 1, 0x08), (32, "R", 1, 0x15), (33, "T", 1, 0x17), (34, "Y", 1, 0x1C), (35, "U", 1, 0x18),
            (36, "I", 1, 0x0C), (37, "O", 1, 0x12), (38, "P", 1, 0x13), (39, "[", 1, 0x2F), (40, "]", 1, 0x30), (41, "\\", 1.5, 0x31), (101, "End", 1, 0x4D)],
        [(42, "Caps", 1.75, 0x39), (43, "A", 1, 0x04), (44, "S", 1, 0x16), (45, "D", 1, 0x07), (46, "F", 1, 0x09), (47, "G", 1, 0x0A), (48, "H", 1, 0x0B), (49, "J", 1, 0x0D),
            (50, "K", 1, 0x0E), (51, "L", 1, 0x0F), (52, ";", 1, 0x33), (53, "'", 1, 0x34), (54, "Enter", 2.25, 0x28), (102, "PgUp", 1, 0x4B)],
        [(55, "Shift", 2.25, 0x20000), (56, "Z", 1, 0x1D), (57, "X", 1, 0x1B), (58, "C", 1, 0x06), (59, "V", 1, 0x19), (60, "B", 1, 0x05), (61, "N", 1, 0x11), (62, "M", 1, 0x10),
            (63, ",", 1, 0x36), (64, ".", 1, 0x37), (65, "/", 1, 0x38), (66, "Shift", 1.75, 0x200000), (74, "↑", 1, 0x52), (103, "PgDn", 1, 0x4E)],
        [(67, "Ctrl", 1.25, 0x10000), (68, "Win", 1.25, 0x80000), (69, "Alt", 1.25, 0x40000), (70, "Space", 6.25, 0x2C), (71, "Alt", 1, 0x400000), (72, "Fn", 1, 0xD000000),
            (73, "Ctrl", 1, 0x100000), (76, "←", 1, 0x50), (75, "↓", 1, 0x51), (77, "→", 1, 0x4F)]);

    public static readonly int[] Positions = Keys.Select(k => k.Position).ToArray();
    private static readonly Dictionary<int, BoardKey> ByPosition = Keys.ToDictionary(k => k.Position);

    // What the keyboard's three slots all held on Fn and Fn1 before the app changed anything. Other keys send their own key there.
    private static readonly Dictionary<int, uint> FnDefaults = new()
    {
        [2] = 0x2000194, [3] = 0x2000223, [4] = 0x200018A, [5] = 0x2000183, [6] = 0x20000B6, [7] = 0x20000B5, [8] = 0x20000CD, [9] = 0x20000B7,
        [10] = 0x20000E9, [11] = 0x20000EA, [12] = 0x20000E2, [13] = 0x2000192, [98] = 0x700000B, [99] = 0x8020000, [102] = 0x8000000,
        [43] = 0x700000E, [44] = 0x700000F, [52] = 0x47, [53] = 0x48, [56] = 0x8040001, [57] = 0x8020001, [58] = 0x8030001,
        [59] = 0x9000000, [60] = 0x9000001, [61] = 0x9000002, [68] = 0x7000001, [70] = 0x7000004, [71] = 0x8000001,
        [74] = 0x8030100, [75] = 0x8030200, [76] = 0x8040200, [77] = 0x8040100
    };
    private static readonly Dictionary<int, uint> Fn1Defaults = new()
    {
        [2] = 0x2000194, [3] = 0x2000223, [4] = 0x200018A, [5] = 0x2000183, [6] = 0x20000B6, [7] = 0x20000B5, [8] = 0x20000CD, [9] = 0x20000B7,
        [10] = 0x20000EA, [11] = 0x20000E9, [12] = 0x20000E2, [13] = 0x2000192, [73] = 0xD010000
    };

    /// <summary>What a key sends on a layer (0 main, 1 Fn, 2 Fn1) from the factory.</summary>
    public static uint DefaultCode(int layer, int position)
    {
        Dictionary<int, uint>? own = layer switch { 1 => FnDefaults, 2 => Fn1Defaults, _ => null };
        return own is not null && own.TryGetValue(position, out uint code) ? code : At(position).FactoryCode;
    }

    public static BoardKey At(int position) => ByPosition[position];
    public static bool Has(int position) => ByPosition.ContainsKey(position);

    private static List<BoardKey> Build(params (int Position, string Label, double Width, uint Code)[][] rows)
    {
        List<BoardKey> keys = [];
        for (int row = 0; row < rows.Length; row++)
        {
            double x = 0;
            foreach ((int position, string label, double width, uint code) in rows[row])
            {
                keys.Add(new BoardKey(position, label, x, row, width, code));
                x += width;
            }
        }
        return keys;
    }
}
