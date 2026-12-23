using System.Collections.Immutable;
using System.Text.Json;
using BetterAula.Device;

namespace BetterAula.Core;

/// <summary>
/// Everything the app edits in the keyboard's active profile, as one immutable value. Editing, undo, reset and restoring a
/// backup all work the same way: build the state you want and <see cref="Write"/> the differences.
/// </summary>
internal sealed record BoardState
{
    public const int LayerCount = 3;
    /// <summary>Limits in millimetres. The board's switches travel 3.4 mm.</summary>
    public const double MinActuation = 0.1, MaxTravel = 3.4, MaxSensitivity = 2.0, MaxDeadZone = 0.5;

    public required int UnitMicrometres { get; init; }
    public required ImmutableDictionary<int, Actuation> Actuation { get; init; }
    public required ImmutableDictionary<int, RapidTrigger> RapidTrigger { get; init; }
    public required ImmutableDictionary<int, DeadZone> DeadZones { get; init; }
    public required ImmutableDictionary<int, Rgb> Colors { get; init; }
    public required ImmutableArray<ImmutableDictionary<int, uint>> Keymaps { get; init; }
    public required Light MainLight { get; init; }
    public required Light SideLight { get; init; }
    public required bool WinLock { get; init; }
    public required bool MacMode { get; init; }
    public required bool Debounce { get; init; }
    public required bool AutoCalibration { get; init; }

    public double ToMm(int units) => units * UnitMicrometres / 1000.0;
    public int ToUnits(double mm) => (int)Math.Round(mm * 1000 / UnitMicrometres);

    public static BoardState Read(IKeyboard keyboard)
    {
        int[] keys = KeyLayout.Positions;
        return new BoardState
        {
            UnitMicrometres = keyboard.UnitMicrometres,
            Actuation = keyboard.ReadActuation(keys).ToImmutableDictionary(),
            RapidTrigger = keyboard.ReadRapidTrigger(keys).ToImmutableDictionary(),
            DeadZones = keyboard.ReadDeadZones(keys).ToImmutableDictionary(),
            Colors = keyboard.ReadColors(keys).ToImmutableDictionary(),
            Keymaps = [.. Enumerable.Range(0, LayerCount).Select(layer => keyboard.ReadKeymap((byte)layer, keys).ToImmutableDictionary())],
            MainLight = keyboard.ReadLight(HeroKeyboard.MainLight),
            SideLight = keyboard.ReadLight(HeroKeyboard.SideLight),
            WinLock = keyboard.ReadSetting(HeroKeyboard.WinLock) == 1,
            MacMode = keyboard.ReadSetting(HeroKeyboard.MacMode) == 1,
            Debounce = keyboard.ReadSetting(HeroKeyboard.Debounce) == 1,
            AutoCalibration = keyboard.ReadSetting(HeroKeyboard.AutoCalibration) == 1
        };
    }

    /// <summary>Writes what differs between <paramref name="current"/> and this state, reading each part back. Throws if the keyboard kept something else.</summary>
    public void Write(IKeyboard keyboard, BoardState current)
    {
        Validate(current);
        Sync(current.Actuation, Actuation, keyboard.WriteActuation, keyboard.ReadActuation, "actuation");
        Sync(current.RapidTrigger, RapidTrigger, keyboard.WriteRapidTrigger, keyboard.ReadRapidTrigger, "Rapid Trigger");
        Sync(current.DeadZones, DeadZones, keyboard.WriteDeadZones, keyboard.ReadDeadZones, "dead zone");
        Sync(current.Colors, Colors, _ => keyboard.WriteColors(Colors), keyboard.ReadColors, "key colour");
        for (int i = 0; i < LayerCount; i++)
        {
            byte layer = (byte)i;
            Sync(current.Keymaps[i], Keymaps[i], v => keyboard.WriteKeymap(layer, v), k => keyboard.ReadKeymap(layer, k), "key assignment");
        }
        SyncLight(HeroKeyboard.MainLight, current.MainLight, MainLight);
        SyncLight(HeroKeyboard.SideLight, current.SideLight, SideLight);
        SyncSwitch(HeroKeyboard.WinLock, current.WinLock, WinLock);
        SyncSwitch(HeroKeyboard.MacMode, current.MacMode, MacMode);
        SyncSwitch(HeroKeyboard.Debounce, current.Debounce, Debounce);
        SyncSwitch(HeroKeyboard.AutoCalibration, current.AutoCalibration, AutoCalibration);

        void SyncLight(byte zone, Light from, Light to)
        {
            if (from == to) return;
            keyboard.WriteLight(zone, to);
            if (keyboard.ReadLight(zone) != to) throw NotKept("lighting");
        }
        void SyncSwitch(byte zone, bool from, bool to)
        {
            if (from == to) return;
            keyboard.WriteSwitch(zone, to);
            if (keyboard.ReadSetting(zone) != (to ? 1 : 0)) throw NotKept("setting");
        }
    }

    private static void Sync<T>(ImmutableDictionary<int, T> from, ImmutableDictionary<int, T> to,
        Action<IReadOnlyDictionary<int, T>> write, Func<IEnumerable<int>, Dictionary<int, T>> read, string what) where T : struct
    {
        Dictionary<int, T> changed = to.Where(v => !from[v.Key].Equals(v.Value)).ToDictionary();
        if (changed.Count == 0) return;
        write(changed);
        Dictionary<int, T> kept = read(changed.Keys);
        if (changed.Any(v => !kept[v.Key].Equals(v.Value))) throw NotKept(what);
    }

    private static InvalidDataException NotKept(string what) => new($"The keyboard did not keep the new {what} value");

    /// <summary>
    /// Rejects values the keyboard shouldn't be sent, such as those in a damaged backup. Values it already holds are let through,
    /// so an unexpected one never blocks editing the rest.
    /// </summary>
    public void Validate(BoardState current)
    {
        if (UnitMicrometres != current.UnitMicrometres) throw new InvalidDataException("These settings use a different distance scale");
        HashSet<int> keys = [.. KeyLayout.Positions];
        if (Keymaps.IsDefault || Keymaps.Length != LayerCount || Keymaps.Any(m => m is null || !keys.SetEquals(m.Keys))
            || Actuation is null || !keys.SetEquals(Actuation.Keys) || RapidTrigger is null || !keys.SetEquals(RapidTrigger.Keys)
            || DeadZones is null || !keys.SetEquals(DeadZones.Keys) || Colors is null || !keys.SetEquals(Colors.Keys))
            throw new InvalidDataException("These settings don't cover the 84 keys of this keyboard");
        int max = ToUnits(4.0);
        bool Bad(int distance) => distance < 0 || distance > max;
        if (Actuation.Any(v => v.Value != current.Actuation[v.Key] && (Bad(v.Value.Distance) || v.Value.Distance == 0))
            || RapidTrigger.Any(v => v.Value != current.RapidTrigger[v.Key]
                && (Bad(v.Value.Press) || Bad(v.Value.Release) || v.Value.Mode != 0 && (v.Value.Press == 0 || v.Value.Release == 0)))
            || DeadZones.Any(v => v.Value != current.DeadZones[v.Key] && (Bad(v.Value.Top) || Bad(v.Value.Bottom))))
            throw new InvalidDataException("These settings contain a distance outside the key's travel");
        static bool BadLight(Light light, Light old, int effects, byte brightness) =>
            light != old && (light.Mode >= effects || light.Brightness > brightness || light.Speed > LightEffects.Speed);
        if (BadLight(MainLight, current.MainLight, LightEffects.Main.Length, LightEffects.MainBrightness)
            || BadLight(SideLight, current.SideLight, LightEffects.Side.Length, LightEffects.SideBrightness))
            throw new InvalidDataException("These settings contain an unknown lighting value");
    }

    // ── Edits ─────────────────────────────────────────────────────────────────
    // The flag byte marks a key as having its own value; it is cleared again when all keys are set together.

    private static byte Flag(IReadOnlyCollection<int> keys) => keys.Count == KeyLayout.Keys.Count ? (byte)0 : (byte)1;

    private static ImmutableDictionary<int, T> Edit<T>(ImmutableDictionary<int, T> map, IEnumerable<int> keys, Func<T, T> change) =>
        map.SetItems(keys.Select(k => KeyValuePair.Create(k, change(map[k]))));

    public BoardState WithActuation(IReadOnlyCollection<int> keys, double mm) => this with
    {
        Actuation = Edit(Actuation, keys, _ => new Actuation(ToUnits(Math.Clamp(mm, MinActuation, MaxTravel)), Flag(keys)))
    };

    /// <summary>Null leaves that part as it is. Turning Rapid Trigger on fills in 0.30 mm where the keyboard has no distance yet.</summary>
    public BoardState WithRapidTrigger(IReadOnlyCollection<int> keys, bool? on = null, double? press = null, double? release = null) => this with
    {
        RapidTrigger = Edit(RapidTrigger, keys, v =>
        {
            int Units(double? mm, int old) => mm is double value ? Math.Max(1, ToUnits(Math.Clamp(value, 0, MaxSensitivity))) : old;
            v = v with { Press = Units(press, v.Press), Release = Units(release, v.Release), Flag = Flag(keys) };
            if (on is bool enabled) v = v with { Mode = enabled ? (byte)1 : (byte)0 };
            if (v.Mode != 0) v = v with { Press = v.Press == 0 ? ToUnits(0.3) : v.Press, Release = v.Release == 0 ? ToUnits(0.3) : v.Release };
            return v;
        })
    };

    public BoardState WithDeadZones(IReadOnlyCollection<int> keys, bool? on = null, double? top = null, double? bottom = null) => this with
    {
        DeadZones = Edit(DeadZones, keys, v => new DeadZone(
            top is double t ? ToUnits(Math.Clamp(t, 0, MaxDeadZone)) : v.Top,
            bottom is double b ? ToUnits(Math.Clamp(b, 0, MaxDeadZone)) : v.Bottom,
            Flag(keys), on is bool enabled ? (enabled ? (byte)1 : (byte)0) : v.Enabled))
    };

    public BoardState WithColor(IEnumerable<int> keys, Rgb color) => this with { Colors = Edit(Colors, keys, _ => color) };

    public BoardState WithKey(int layer, IEnumerable<int> keys, Func<int, uint> code) => this with
    {
        Keymaps = Keymaps.SetItem(layer, Keymaps[layer].SetItems(keys.Select(k => KeyValuePair.Create(k, code(k)))))
    };

    // ── Files ─────────────────────────────────────────────────────────────────

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static BoardState FromJson(string json) => JsonSerializer.Deserialize<BoardState>(json, Json) ?? throw new InvalidDataException("The file is empty");
}
