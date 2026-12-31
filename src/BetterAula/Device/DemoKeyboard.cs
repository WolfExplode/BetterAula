using BetterAula.Core;

namespace BetterAula.Device;

/// <summary>An in-memory keyboard for <c>--demo</c>, screenshots and tests. Each profile slot has its own settings.</summary>
internal sealed class DemoKeyboard : IKeyboard
{
    private sealed class Slot
    {
        public readonly Dictionary<int, Actuation> Actuation = KeyLayout.Positions.ToDictionary(p => p, _ => new Actuation(100, 0));
        public readonly Dictionary<int, RapidTrigger> RapidTrigger = KeyLayout.Positions.ToDictionary(p => p, _ => default(RapidTrigger));
        public readonly Dictionary<int, DeadZone> DeadZones = KeyLayout.Positions.ToDictionary(p => p, _ => new DeadZone(26, 25, 0, 0));
        public readonly Dictionary<int, Rgb> Colors = KeyLayout.Positions.ToDictionary(p => p, _ => default(Rgb));
        public readonly Dictionary<int, AdvancedKey> Advanced = KeyLayout.Positions.ToDictionary(p => p, _ => AdvancedKey.None);
        public readonly Dictionary<int, uint>[] Keymaps = Enumerable.Range(0, 3).Select(layer => KeyLayout.Positions.ToDictionary(p => p, p => KeyLayout.DefaultCode(layer, p))).ToArray();
        public readonly Dictionary<byte, Light> Lights = new()
        {
            [HeroKeyboard.MainLight] = new Light(11, 7, new Rgb(255, 255, 0), 12, 2),
            [HeroKeyboard.SideLight] = new Light(3, 0, new Rgb(0, 160, 255), 2, 1)
        };
    }

    private readonly Slot[] slots = [new(), new(), new()];
    private readonly Dictionary<byte, byte> settings = new()
    {
        [HeroKeyboard.MacMode] = 0, [HeroKeyboard.WinLock] = 0, [HeroKeyboard.Polling] = 0, [HeroKeyboard.Debounce] = 1, [HeroKeyboard.AutoCalibration] = 1
    };
    private int active;

    public int Writes { get; private set; }
    /// <summary>Accepts writes but changes nothing, to exercise the read-back check.</summary>
    public bool IgnoreWrites { get; set; }
    /// <summary>Throws on every call, like an unplugged keyboard.</summary>
    public bool Unplugged { get; set; }

    /// <summary>How far down each key is, from 0 to 1; others are up. Null acts like a keyboard without calibration, which can't show depth.</summary>
    public Dictionary<int, double>? Depths { get; set; }

    public string Firmware => "demo";
    public int UnitMicrometres => 10;
    private Slot Now => Unplugged ? throw new IOException("Unplugged") : slots[active];

    private static Dictionary<int, T> Pick<T>(Dictionary<int, T> source, IEnumerable<int> keys) => keys.ToDictionary(k => k, k => source[k]);
    private void Put<T>(Dictionary<int, T> target, IReadOnlyDictionary<int, T> values)
    {
        Writes++;
        if (IgnoreWrites) return;
        foreach ((int key, T value) in values) target[key] = value;
    }

    public Dictionary<int, Actuation> ReadActuation(IEnumerable<int> keys) => Pick(Now.Actuation, keys);
    public void WriteActuation(IReadOnlyDictionary<int, Actuation> values) => Put(Now.Actuation, values);
    public Dictionary<int, RapidTrigger> ReadRapidTrigger(IEnumerable<int> keys) => Pick(Now.RapidTrigger, keys);
    public void WriteRapidTrigger(IReadOnlyDictionary<int, RapidTrigger> values) => Put(Now.RapidTrigger, values);
    public Dictionary<int, DeadZone> ReadDeadZones(IEnumerable<int> keys) => Pick(Now.DeadZones, keys);
    public void WriteDeadZones(IReadOnlyDictionary<int, DeadZone> values) => Put(Now.DeadZones, values);
    public Dictionary<int, uint> ReadKeymap(byte layer, IEnumerable<int> keys) => Pick(Now.Keymaps[layer], keys);
    public void WriteKeymap(byte layer, IReadOnlyDictionary<int, uint> values) => Put(Now.Keymaps[layer], values);
    public Dictionary<int, Rgb> ReadColors(IEnumerable<int> keys) => Pick(Now.Colors, keys);
    public void WriteColors(IReadOnlyDictionary<int, Rgb> values) => Put(Now.Colors, values);
    public Dictionary<int, AdvancedKey> ReadAdvanced(IEnumerable<int> keys) => Pick(Now.Advanced, keys);
    public void WriteAdvanced(IReadOnlyDictionary<int, AdvancedKey> values) => Put(Now.Advanced, values);
    public int ReadProfile() { _ = Now; return active; }
    public void WriteProfile(int slot) { _ = Now; active = slot; }
    public byte ReadSetting(byte zone) { _ = Now; return settings[zone]; }
    public void WriteSwitch(byte zone, bool on) { _ = Now; Writes++; if (!IgnoreWrites) settings[zone] = on ? (byte)1 : (byte)0; }
    public Light ReadLight(byte zone) => Now.Lights[zone];
    public void WriteLight(byte zone, Light value) { Slot now = Now; Writes++; if (!IgnoreWrites) now.Lights[zone] = value; }
    public Dictionary<int, SensorRange> ReadSensorRanges(IEnumerable<int> keys)
    {
        _ = Now;
        return keys.ToDictionary(k => k, _ => Depths is null ? default : new SensorRange(10000, 5000));
    }
    public Dictionary<int, int> ReadSensors(IEnumerable<int> keys)
    {
        _ = Now;
        return keys.ToDictionary(k => k, k => 10000 - (int)(5000 * (Depths?.GetValueOrDefault(k) ?? 0)));
    }
    public void Dispose() { }
}
