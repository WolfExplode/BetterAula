using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using BetterAula.Device;

namespace BetterAula.Core;

/// <summary>
/// Everything the app edits in the keyboard's active profile, as one immutable value. Editing, undo, copying
/// and linking all work the same way: build the state you want and <see cref="Write"/> the differences.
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
    /// <summary>Main layer only.</summary>
    public required ImmutableDictionary<int, AdvancedKey> Advanced { get; init; }
    public required Light MainLight { get; init; }
    public required Light SideLight { get; init; }
    /// <summary>
    /// How far the colours are dimmed, from 0 to 1, for brightness between the keyboard's whole steps. The colours here are the chosen
    /// ones and only the dimmed ones are written, so a state read from the keyboard has 1 and the dimmed colours.
    /// </summary>
    public double MainLevel { get; init; } = 1;
    public double SideLevel { get; init; } = 1;
    /// <summary>
    /// How much of the chosen brightness is sent, from 0 to 1, for <see cref="Services.ScheduledBrightness"/>. It says what the keyboard
    /// was sent and isn't a setting, so it is never saved, copied or compared.
    /// </summary>
    [JsonIgnore] public double Dimming { get; init; } = 1;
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
            Advanced = keyboard.ReadAdvanced(keys).ToImmutableDictionary(),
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
        BoardState sent = Dimmed(), held = current.Dimmed();
        Sync(current.Actuation, Actuation, keyboard.WriteActuation, keyboard.ReadActuation, "actuation");
        Sync(current.RapidTrigger, RapidTrigger, keyboard.WriteRapidTrigger, keyboard.ReadRapidTrigger, "Rapid Trigger");
        Sync(current.DeadZones, DeadZones, keyboard.WriteDeadZones, keyboard.ReadDeadZones, "dead zone");
        ImmutableDictionary<int, Rgb> colors = sent.SentColors();
        Sync(held.SentColors(), colors, _ => keyboard.WriteColors(colors), keyboard.ReadColors, "key colour");
        for (int i = 0; i < LayerCount; i++)
        {
            byte layer = (byte)i;
            Sync(current.Keymaps[i], Keymaps[i], v => keyboard.WriteKeymap(layer, v), k => keyboard.ReadKeymap(layer, k), "key assignment");
        }
        Sync(current.Advanced, Advanced, keyboard.WriteAdvanced, keyboard.ReadAdvanced, "advanced key");
        SyncLight(HeroKeyboard.MainLight, held.SentLight(side: false), sent.SentLight(side: false));
        SyncLight(HeroKeyboard.SideLight, held.SentLight(side: true), sent.SentLight(side: true));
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

    private static Rgb Dim(Rgb color, double level)
    {
        byte Part(byte value) => (byte)Math.Round(value * level);
        return new Rgb(Part(color.R), Part(color.G), Part(color.B));
    }

    private BoardState Dimmed() => Dimming == 1 ? this
        : WithBrightness(false, Brightness(false) * Dimming).WithBrightness(true, Brightness(true) * Dimming);

    private Light SentLight(bool side)
    {
        Light light = side ? SideLight : MainLight;
        return LightEffects.CanDim(light, side) ? light with { Color = Dim(light.Color, side ? SideLevel : MainLevel) } : light;
    }

    /// <summary>Dimmed only while the per-key effect shows them, so other brightness changes don't rewrite the whole table.</summary>
    private ImmutableDictionary<int, Rgb> SentColors() =>
        MainLight.Mode != LightEffects.PerKey || MainLevel == 1 ? Colors : Colors.ToImmutableDictionary(c => c.Key, c => Dim(c.Value, MainLevel));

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
    /// Rejects values the keyboard shouldn't be sent, such as those in a damaged file. Values it already holds are let through,
    /// so an unexpected one never blocks editing the rest.
    /// </summary>
    public void Validate(BoardState current)
    {
        if (UnitMicrometres != current.UnitMicrometres) throw new InvalidDataException("These settings use a different distance scale");
        HashSet<int> keys = [.. KeyLayout.Positions];
        if (Keymaps.IsDefault || Keymaps.Length != LayerCount || Keymaps.Any(m => m is null || !keys.SetEquals(m.Keys))
            || Actuation is null || !keys.SetEquals(Actuation.Keys) || RapidTrigger is null || !keys.SetEquals(RapidTrigger.Keys)
            || DeadZones is null || !keys.SetEquals(DeadZones.Keys) || Colors is null || !keys.SetEquals(Colors.Keys)
            || Advanced is null || !keys.SetEquals(Advanced.Keys))
            throw new InvalidDataException("These settings don't cover the 84 keys of this keyboard");
        int max = ToUnits(4.0);
        bool Bad(int distance) => distance < 0 || distance > max;
        if (Actuation.Any(v => v.Value != current.Actuation[v.Key] && (Bad(v.Value.Distance) || v.Value.Distance == 0))
            || RapidTrigger.Any(v => v.Value != current.RapidTrigger[v.Key]
                && (Bad(v.Value.Press) || Bad(v.Value.Release) || v.Value.Mode != 0 && (v.Value.Press == 0 || v.Value.Release == 0)))
            || DeadZones.Any(v => v.Value != current.DeadZones[v.Key] && (Bad(v.Value.Top) || Bad(v.Value.Bottom))))
            throw new InvalidDataException("These settings contain a distance outside the key's travel");
        if (Advanced.Any(v => v.Value != current.Advanced[v.Key] && (!v.Value.IsValidFor(v.Key)
            || v.Value.Type == AdvancedType.SnapTap && Advanced[v.Value.AsSnapTap().First] != Advanced[v.Value.AsSnapTap().Second])))
            throw new InvalidDataException("These settings contain an advanced key that can't be written");
        static bool BadLight(Light light, Light old, int effects, byte brightness) =>
            light != old && (light.Mode >= effects || light.Brightness > brightness || light.Speed > LightEffects.Speed);
        if (BadLight(MainLight, current.MainLight, LightEffects.Main.Length, LightEffects.MainBrightness)
            || BadLight(SideLight, current.SideLight, LightEffects.Side.Length, LightEffects.SideBrightness))
            throw new InvalidDataException("These settings contain an unknown lighting value");
        if (MainLevel is not (>= 0 and <= 1) || SideLevel is not (>= 0 and <= 1) || Dimming is not (>= 0 and <= 1)) throw new InvalidDataException("These settings contain an impossible brightness");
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

    /// <summary>Brightness in the keyboard's steps, with a fraction where the colour is dimmed.</summary>
    public double Brightness(bool side)
    {
        Light light = side ? SideLight : MainLight;
        return LightEffects.CanDim(light, side) ? light.Brightness * (side ? SideLevel : MainLevel) : light.Brightness;
    }

    /// <summary>Uses the next whole step up and dims the colour for the rest, or the nearest step for effects that make their own colours.</summary>
    public BoardState WithBrightness(bool side, double value)
    {
        Light light = side ? SideLight : MainLight;
        value = Math.Clamp(value, 0, side ? LightEffects.SideBrightness : LightEffects.MainBrightness);
        bool dim = LightEffects.CanDim(light, side);
        light = light with { Brightness = (byte)(dim ? Math.Ceiling(value) : Math.Round(value)) };
        double level = dim && light.Brightness > 0 ? value / light.Brightness : 1;
        return side ? this with { SideLight = light, SideLevel = level } : this with { MainLight = light, MainLevel = level };
    }

    public BoardState WithKey(int layer, IEnumerable<int> keys, Func<int, uint> code) => this with
    {
        Keymaps = Keymaps.SetItem(layer, Keymaps[layer].SetItems(keys.Select(k => KeyValuePair.Create(k, code(k)))))
    };

    public BoardState WithAdvanced(int key, AdvancedKey value) => this with { Advanced = AdvancedKey.Set(Advanced, key, value) };

    // ── Copying and linking ───────────────────────────────────────────────────
    // WinLock, MacMode, Debounce and AutoCalibration are left out: they belong to the keyboard, not to a profile.

    public BoardState WithSettingsOf(BoardState other) => this with
    {
        Actuation = other.Actuation, RapidTrigger = other.RapidTrigger, DeadZones = other.DeadZones, Colors = other.Colors, Keymaps = other.Keymaps,
        Advanced = other.Advanced, MainLight = other.MainLight, SideLight = other.SideLight, MainLevel = other.MainLevel, SideLevel = other.SideLevel
    };

    /// <summary>
    /// Follows a parent profile that changed from <paramref name="before"/> to <paramref name="now"/>: what this state still has in
    /// common with the old parent takes the new value, and what differs is its own and stays.
    /// </summary>
    public BoardState Merge(BoardState before, BoardState now)
    {
        static ImmutableDictionary<int, T> Follow<T>(ImmutableDictionary<int, T> own, ImmutableDictionary<int, T> before, ImmutableDictionary<int, T> now) where T : struct =>
            own.SetItems(now.Where(v => own[v.Key].Equals(before[v.Key])));
        ImmutableDictionary<int, AdvancedKey> advanced = Follow(Advanced, before.Advanced, now.Advanced);
        // Snap tap is one setting on two keys. If only one of them followed the parent, go back to what this state had, or to nothing.
        while (advanced.FirstOrDefault(v => v.Value.Type == AdvancedType.SnapTap && v.Value.IsValidFor(v.Key)
            && advanced[v.Value.AsSnapTap().First] != advanced[v.Value.AsSnapTap().Second]) is { Key: not 0 } half)
            advanced = advanced.SetItem(half.Key, Advanced[half.Key] != half.Value ? Advanced[half.Key] : AdvancedKey.None);
        // A light and its dimming are one setting.
        bool followMain = (MainLight, MainLevel) == (before.MainLight, before.MainLevel), followSide = (SideLight, SideLevel) == (before.SideLight, before.SideLevel);
        return this with
        {
            Actuation = Follow(Actuation, before.Actuation, now.Actuation),
            RapidTrigger = Follow(RapidTrigger, before.RapidTrigger, now.RapidTrigger),
            DeadZones = Follow(DeadZones, before.DeadZones, now.DeadZones),
            Colors = Follow(Colors, before.Colors, now.Colors),
            Keymaps = [.. Keymaps.Select((map, layer) => Follow(map, before.Keymaps[layer], now.Keymaps[layer]))],
            Advanced = advanced,
            MainLight = followMain ? now.MainLight : MainLight,
            MainLevel = followMain ? now.MainLevel : MainLevel,
            SideLight = followSide ? now.SideLight : SideLight,
            SideLevel = followSide ? now.SideLevel : SideLevel
        };
    }

    /// <summary>How many keys have different settings, and whether the lighting effects do.</summary>
    public (int Keys, bool Lighting) DifferencesFrom(BoardState other) =>
        (KeyLayout.Positions.Count(k => Actuation[k] != other.Actuation[k] || RapidTrigger[k] != other.RapidTrigger[k] || DeadZones[k] != other.DeadZones[k]
            || Colors[k] != other.Colors[k] || Advanced[k] != other.Advanced[k] || Keymaps.Where((map, layer) => map[k] != other.Keymaps[layer][k]).Any()),
        (MainLight, SideLight, MainLevel, SideLevel) != (other.MainLight, other.SideLight, other.MainLevel, other.SideLevel));

    /// <summary>Whether writing one over the other would change nothing.</summary>
    public bool SameAs(BoardState other) => DifferencesFrom(other) == default
        && (WinLock, MacMode, Debounce, AutoCalibration) == (other.WinLock, other.MacMode, other.Debounce, other.AutoCalibration);

    // ── Files ─────────────────────────────────────────────────────────────────

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
}
