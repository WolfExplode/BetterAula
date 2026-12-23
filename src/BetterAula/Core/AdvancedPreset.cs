namespace BetterAula.Core;

/// <summary>A ready-made set of advanced keys, for the factory positions of the keys it names.</summary>
internal sealed record AdvancedPreset(string Name, string Help, params (int Key, AdvancedKey Value)[] Keys)
{
    private const int W = 30, A = 43, S = 44, D = 45, Caps = 42, Shift = 55, Ctrl = 67;
    private const string Rules = " Some online games and tournaments ban this, so check the rules first.";

    public static readonly IReadOnlyList<AdvancedPreset> All =
    [
        new("Snap tap A/D", "The last pressed of A and D wins, for quick changes of direction." + Rules, (A, AdvancedKey.SnapTap(A, D, SnapTapMode.LastWins))),
        new("Snap tap WASD", "The last pressed wins, for A and D and also for W and S." + Rules,
            (A, AdvancedKey.SnapTap(A, D, SnapTapMode.LastWins)), (W, AdvancedKey.SnapTap(W, S, SnapTapMode.LastWins))),
        new("Auto-run", "Tap W to keep walking, tap it again to stop. Holding W works normally.", (W, AdvancedKey.Toggle(W, 0x1A, 200))),
        new("Toggle sprint", "Tap left Shift to keep it held, tap it again to let go. Holding it works normally.", (Shift, AdvancedKey.Toggle(Shift, 0x20000, 200))),
        new("Toggle crouch", "Tap left Ctrl to keep it held, tap it again to let go. Holding it works normally.", (Ctrl, AdvancedKey.Toggle(Ctrl, 0x10000, 200))),
        new("Caps Lock as Esc and Ctrl", "Caps Lock sends Esc when tapped and left Ctrl when held.", (Caps, AdvancedKey.ModTap(Caps, 0x29, 0x10000, 200)))
    ];

    public bool IsOn(BoardState board) => Keys.All(k => board.Advanced[k.Key] == k.Value);

    /// <summary>Replaces what its keys had.</summary>
    public BoardState Apply(BoardState board) => Keys.Aggregate(board, (b, k) => b.WithAdvanced(k.Key, k.Value));

    public BoardState Remove(BoardState board) => Keys.Aggregate(board, (b, k) => b.WithAdvanced(k.Key, AdvancedKey.None));
}
