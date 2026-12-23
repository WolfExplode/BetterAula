using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterAula.Core;

/// <summary>What a key can drive on the virtual controller. The first ten follow the key's depth; the rest are on or off.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PadInput>))] // Saved by name.
internal enum PadInput
{
    LeftUp, LeftDown, LeftLeft, LeftRight, RightUp, RightDown, RightLeft, RightRight, LeftTrigger, RightTrigger,
    A, B, X, Y, LeftBumper, RightBumper, Back, Start, LeftStick, RightStick, PadUp, PadDown, PadLeft, PadRight
}

/// <summary>The bits are the ones Xbox controllers use.</summary>
[Flags]
internal enum PadButtons : ushort
{
    None = 0, PadUp = 0x1, PadDown = 0x2, PadLeft = 0x4, PadRight = 0x8, Start = 0x10, Back = 0x20, LeftStick = 0x40, RightStick = 0x80,
    LeftBumper = 0x100, RightBumper = 0x200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000
}

/// <summary>Everything a controller reports. Sticks are -32767 to 32767 with up and right positive.</summary>
internal readonly record struct PadState(short LeftX, short LeftY, short RightX, short RightY, byte LeftTrigger, byte RightTrigger, PadButtons Buttons);

/// <summary>A profile's gamepad settings: which keys drive which controller input, and how their depth is turned into output. Depths are shares of the sensor's range, 0 to 1.</summary>
internal sealed record GamepadMap
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static readonly ImmutableDictionary<int, PadInput> Movement = Map((30, PadInput.LeftUp), (44, PadInput.LeftDown), (43, PadInput.LeftLeft), (45, PadInput.LeftRight));
    public static readonly ImmutableDictionary<int, PadInput> Driving = Map((30, PadInput.RightTrigger), (44, PadInput.LeftTrigger), (43, PadInput.LeftLeft), (45, PadInput.LeftRight));

    public ImmutableDictionary<int, PadInput> Keys { get; init; } = Movement;
    /// <summary>Sticks and triggers start moving at this depth.</summary>
    public double Start { get; init; } = 0.05;
    /// <summary>And reach their full output here.</summary>
    public double Full { get; init; } = 0.9;
    /// <summary>1 is even; higher gives finer control near the top.</summary>
    public double Curve { get; init; } = 1;
    /// <summary>Buttons are pressed from this depth on.</summary>
    public double ButtonPoint { get; init; } = 0.3;
    /// <summary>Plug the controller in while this profile is used.</summary>
    public bool On { get; init; }
    /// <summary>Keep the assigned keys from typing while the controller is on.</summary>
    public bool BlockKeys { get; init; }

    public bool Equals(GamepadMap? other) => other is not null
        && (Start, Full, Curve, ButtonPoint, On, BlockKeys) == (other.Start, other.Full, other.Curve, other.ButtonPoint, other.On, other.BlockKeys)
        && Keys.Count == other.Keys.Count && Keys.All(k => other.Keys.TryGetValue(k.Key, out PadInput input) && input == k.Value);
    public override int GetHashCode() => HashCode.Combine(Keys.Count, Start, Full, Curve, ButtonPoint, On, BlockKeys);

    /// <summary>Follows a parent profile, like <see cref="BoardState.Merge"/>: what is still the same as before takes the new value.</summary>
    public GamepadMap Merge(GamepadMap before, GamepadMap now)
    {
        static T Follow<T>(T own, T before, T now) => EqualityComparer<T>.Default.Equals(own, before) ? now : own;
        static PadInput? Input(GamepadMap map, int key) => map.Keys.TryGetValue(key, out PadInput input) ? input : null;
        GamepadMap merged = this with
        {
            Start = Follow(Start, before.Start, now.Start), Full = Follow(Full, before.Full, now.Full), Curve = Follow(Curve, before.Curve, now.Curve),
            ButtonPoint = Follow(ButtonPoint, before.ButtonPoint, now.ButtonPoint), On = Follow(On, before.On, now.On), BlockKeys = Follow(BlockKeys, before.BlockKeys, now.BlockKeys)
        };
        foreach (int key in KeyLayout.Positions) merged = merged.With([key], Follow(Input(this, key), Input(before, key), Input(now, key)));
        return merged;
    }

    /// <summary>What the assigned keys type, as key map codes.</summary>
    public HashSet<uint> TypedCodes(BoardState board)
    {
        HashSet<uint> codes = [];
        foreach (int key in Keys.Keys)
        {
            codes.Add(board.Keymaps[0][key]);
            AdvancedKey special = board.Advanced[key];
            if (!special.IsValidFor(key)) continue;
            if (special.Type == AdvancedType.Toggle) codes.Add(special.AsToggle().Code);
            if (special.Type == AdvancedType.ModTap) codes.UnionWith([special.AsModTap().Tap, special.AsModTap().Hold]);
        }
        return codes;
    }

    private static ImmutableDictionary<int, PadInput> Map(params (int Key, PadInput Input)[] keys) => keys.ToImmutableDictionary(k => k.Key, k => k.Input);

    public GamepadMap With(IEnumerable<int> keys, PadInput? input) =>
        this with { Keys = input is PadInput value ? Keys.SetItems(keys.Select(k => KeyValuePair.Create(k, value))) : Keys.RemoveRange(keys) };

    private static readonly PadButtons[] Bits = [.. Enum.GetValues<PadInput>().Select(i => Enum.TryParse(i.ToString(), out PadButtons bit) ? bit : PadButtons.None)];

    /// <summary>The controller's bit for a button, or none for a stick direction or trigger.</summary>
    public static PadButtons Bit(PadInput input) => Bits[(int)input];

    /// <summary>When several keys drive the same input the deepest one counts. Opposite directions cancel out.</summary>
    public PadState Compute(IReadOnlyDictionary<int, double> depths)
    {
        Span<double> down = stackalloc double[Bits.Length];
        down.Clear();
        foreach ((int key, PadInput input) in Keys)
            if (depths.TryGetValue(key, out double depth)) down[(int)input] = Math.Max(down[(int)input], depth);

        double Output(double depth) => depth <= Start ? 0 : Math.Pow(Math.Min((depth - Start) / (Full - Start), 1), Curve);
        (short, short) Stick(double up, double low, double left, double right)
        {
            double x = Output(right) - Output(left), y = Output(up) - Output(low);
            // A real stick moves in a circle, so two keys together must not reach further than one.
            double reach = Math.Max(1, Math.Sqrt(x * x + y * y));
            return ((short)Math.Round(x / reach * short.MaxValue), (short)Math.Round(y / reach * short.MaxValue));
        }
        (short leftX, short leftY) = Stick(down[(int)PadInput.LeftUp], down[(int)PadInput.LeftDown], down[(int)PadInput.LeftLeft], down[(int)PadInput.LeftRight]);
        (short rightX, short rightY) = Stick(down[(int)PadInput.RightUp], down[(int)PadInput.RightDown], down[(int)PadInput.RightLeft], down[(int)PadInput.RightRight]);
        byte Trigger(double depth) => (byte)Math.Round(Output(depth) * 255);
        PadButtons buttons = PadButtons.None;
        for (PadInput input = PadInput.A; input <= PadInput.PadRight; input++)
            if (down[(int)input] >= ButtonPoint) buttons |= Bit(input);
        return new PadState(leftX, leftY, rightX, rightY, Trigger(down[(int)PadInput.LeftTrigger]), Trigger(down[(int)PadInput.RightTrigger]), buttons);
    }

    [JsonIgnore] public bool IsValid => Keys is not null && Keys.All(k => KeyLayout.Has(k.Key) && Enum.IsDefined(k.Value))
        && Start is >= 0 and <= 0.4 && Full is >= 0.5 and <= 1 && Curve is >= 0.5 and <= 3 && ButtonPoint is >= 0.05 and <= 0.95;

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static GamepadMap FromJson(string json) =>
        JsonSerializer.Deserialize<GamepadMap>(json, Json) is { IsValid: true } map ? map : throw new InvalidDataException("Those gamepad settings are not valid");

    public static string Name(PadInput input) => input switch
    {
        PadInput.LeftUp => "Left stick ↑", PadInput.LeftDown => "Left stick ↓", PadInput.LeftLeft => "Left stick ←", PadInput.LeftRight => "Left stick →",
        PadInput.RightUp => "Right stick ↑", PadInput.RightDown => "Right stick ↓", PadInput.RightLeft => "Right stick ←", PadInput.RightRight => "Right stick →",
        PadInput.LeftTrigger => "Left trigger", PadInput.RightTrigger => "Right trigger", PadInput.LeftBumper => "Left bumper", PadInput.RightBumper => "Right bumper",
        PadInput.LeftStick => "Left stick click", PadInput.RightStick => "Right stick click",
        PadInput.PadUp => "D-pad ↑", PadInput.PadDown => "D-pad ↓", PadInput.PadLeft => "D-pad ←", PadInput.PadRight => "D-pad →",
        _ => input.ToString()
    };

    /// <summary>Short enough for a key.</summary>
    public static string ShortName(PadInput input) => input switch
    {
        <= PadInput.LeftRight => "LS " + Name(input)[^1], <= PadInput.RightRight => "RS " + Name(input)[^1],
        PadInput.LeftTrigger => "LT", PadInput.RightTrigger => "RT", PadInput.LeftBumper => "LB", PadInput.RightBumper => "RB",
        PadInput.LeftStick => "L3", PadInput.RightStick => "R3", >= PadInput.PadUp => "Pad " + Name(input)[^1],
        _ => input.ToString()
    };
}
