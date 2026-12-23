using BetterAula.Core;
using static BetterAula.Device.HeroPacket;

namespace BetterAula.Device;

/// <summary>Distances are in device units; see <see cref="HeroKeyboard.UnitMicrometres"/>. Flags the app does not interpret are kept as read.</summary>
internal readonly record struct Actuation(int Distance, byte Flag);
internal readonly record struct RapidTrigger(byte Mode, int Release, int Press, byte Flag);
internal readonly record struct DeadZone(int Top, int Bottom, byte Flag, byte Enabled);
internal readonly record struct Rgb(byte R, byte G, byte B);
internal readonly record struct Light(byte Mode, byte ColorByte, Rgb Color, byte Brightness, byte Speed);

/// <summary>What the app needs from a keyboard; implemented by the real one and by <see cref="DemoKeyboard"/>.</summary>
internal interface IKeyboard : IDisposable
{
    string Firmware { get; }
    int UnitMicrometres { get; }
    Dictionary<int, Actuation> ReadActuation(IEnumerable<int> keys);
    void WriteActuation(IReadOnlyDictionary<int, Actuation> values);
    Dictionary<int, RapidTrigger> ReadRapidTrigger(IEnumerable<int> keys);
    void WriteRapidTrigger(IReadOnlyDictionary<int, RapidTrigger> values);
    Dictionary<int, DeadZone> ReadDeadZones(IEnumerable<int> keys);
    void WriteDeadZones(IReadOnlyDictionary<int, DeadZone> values);
    Dictionary<int, uint> ReadKeymap(byte layer, IEnumerable<int> keys);
    void WriteKeymap(byte layer, IReadOnlyDictionary<int, uint> values);
    Dictionary<int, Rgb> ReadColors(IEnumerable<int> keys);
    void WriteColors(IReadOnlyDictionary<int, Rgb> values);
    Dictionary<int, AdvancedKey> ReadAdvanced(IEnumerable<int> keys);
    void WriteAdvanced(IReadOnlyDictionary<int, AdvancedKey> values);
    int ReadProfile();
    void WriteProfile(int slot);
    byte ReadSetting(byte zone);
    void WriteSwitch(byte zone, bool on);
    Light ReadLight(byte zone);
    void WriteLight(byte zone, Light value);
    /// <summary>The saved calibration of each key's sensor.</summary>
    Dictionary<int, SensorRange> ReadSensorRanges(IEnumerable<int> keys);
    /// <summary>What each key's sensor reads right now.</summary>
    Dictionary<int, int> ReadSensors(IEnumerable<int> keys);
}

/// <summary>
/// One open HERO 84 HE. Every call blocks and is serialized, so use it off the UI thread.
/// There are deliberately no firmware, factory reset, calibration or polling-rate writes here.
/// </summary>
internal sealed class HeroKeyboard : IKeyboard
{
    public const ushort VendorId = 0x372E, ProductId = 0x103E;
    public const ulong ModelUuid = 0x110000000005; // Other HERO boards share the USB id; this tells them apart.
    public const byte MainLight = 1, SideLight = 6, MacMode = 17, WinLock = 21, Polling = 23, Debounce = 24, AutoCalibration = 25;
    public static readonly int[] PollingHz = [1000, 500, 250, 125, 8000, 4000, 2000];

    private readonly HidDevice device;
    private readonly object gate = new();

    public ulong Uuid { get; }
    public string Firmware { get; }
    public int UnitMicrometres { get; }

    private HeroKeyboard(HidDevice device)
    {
        this.device = device;
        byte[] uuid = Ask(0x82, 1, new byte[6]);
        for (int i = 0; i < 6; i++) Uuid = Uuid << 8 | uuid[i];
        byte[] version = Ask(0x82, 2, new byte[1]);
        Firmware = $"{version[1]:x}.{version[0]:x2}";
        UnitMicrometres = Ask(0x82, 8)[0] is byte unit and > 0 ? unit : 10;
    }

    public static string? FindPath() =>
        HidDevice.Enumerate(VendorId, ProductId).FirstOrDefault(i => i.UsagePage == 0xFF60 && i.Usage == 0x61)?.Path;

    /// <summary>Opens the keyboard, or returns null when none is plugged in.</summary>
    public static HeroKeyboard? Open()
    {
        if (FindPath() is not string path) return null;
        HidDevice device = HidDevice.Open(path);
        try
        {
            HeroKeyboard keyboard = new(device);
            if (keyboard.Uuid != ModelUuid) throw new NotSupportedException($"This AULA keyboard (model {keyboard.Uuid:x12}) is not a HERO 84 HE");
            return keyboard;
        }
        catch { device.Dispose(); throw; }
    }

    // ── Transport ─────────────────────────────────────────────────────────────

    /// <summary>Sends one request and returns the 56 data bytes of its reply. Lengths in replies are unreliable, so callers use fixed offsets.</summary>
    private byte[] Ask(byte command, byte zone = 0, ReadOnlySpan<byte> data = default, int count = 1, int index = 0) =>
        Exchange(Build(command, zone, data, count, index))[DataOffset..^1];

    private byte[] Exchange(byte[] request)
    {
        byte command = request[1], zone = request[2];
        lock (gate)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                device.Flush(); // Drop late replies and key-press notifications.
                device.Write(request);
                long deadline = Environment.TickCount64 + 500;
                while (deadline - Environment.TickCount64 is long left and > 0)
                {
                    if (device.Read((int)left) is not byte[] reply) break;
                    if (IsValid(reply) && reply[1] == command && reply[2] == zone) return reply;
                }
            }
        }
        throw new TimeoutException($"The keyboard did not answer command {command:x2} {zone:x2}");
    }

    /// <summary>Asks for one record per key and checks that every record is for the key that was asked for.</summary>
    private Dictionary<int, T> ReadKeys<T>(byte command, byte zone, IEnumerable<int> positions, int size, int perPacket, Func<byte[], int, T> parse)
    {
        Dictionary<int, T> result = [];
        foreach (int[] part in positions.Chunk(perPacket))
        {
            List<byte> request = [];
            foreach (int position in part) Put16(request, position);
            byte[] reply = Ask(command, zone, request.ToArray());
            for (int i = 0; i < part.Length; i++)
            {
                if (U16(reply, i * size) != part[i]) throw new IOException($"Command {command:x2}: expected key {part[i]}, got {U16(reply, i * size)}");
                result[part[i]] = parse(reply, i * size + 2);
            }
        }
        return result;
    }

    private void WriteKeys<T>(byte command, byte zone, IReadOnlyDictionary<int, T> values, int perPacket, Action<List<byte>, T> encode)
    {
        foreach (KeyValuePair<int, T>[] part in values.Chunk(perPacket))
        {
            List<byte> data = [];
            foreach ((int position, T value) in part) { Put16(data, position); encode(data, value); }
            Ask(command, zone, data.ToArray());
        }
    }

    // ── Per-key settings (active profile) ─────────────────────────────────────

    public Dictionary<int, Actuation> ReadActuation(IEnumerable<int> keys) =>
        ReadKeys(0x93, 0, keys, 5, 11, (d, i) => new Actuation(U16(d, i), d[i + 2]));
    public void WriteActuation(IReadOnlyDictionary<int, Actuation> values) =>
        WriteKeys(0x13, 0, values, 11, (d, v) => { Put16(d, v.Distance); d.Add(v.Flag); });

    public Dictionary<int, RapidTrigger> ReadRapidTrigger(IEnumerable<int> keys) =>
        ReadKeys(0x99, 0, keys, 8, 6, (d, i) => new RapidTrigger(d[i], U16(d, i + 1), U16(d, i + 3), d[i + 5]));
    public void WriteRapidTrigger(IReadOnlyDictionary<int, RapidTrigger> values) =>
        WriteKeys(0x19, 0, values, 6, (d, v) => { d.Add(v.Mode); Put16(d, v.Release); Put16(d, v.Press); d.Add(v.Flag); });

    public Dictionary<int, DeadZone> ReadDeadZones(IEnumerable<int> keys) =>
        ReadKeys(0x96, 0, keys, 8, 6, (d, i) => new DeadZone(U16(d, i), U16(d, i + 2), d[i + 4], d[i + 5]));
    public void WriteDeadZones(IReadOnlyDictionary<int, DeadZone> values) =>
        WriteKeys(0x16, 0, values, 6, (d, v) => { Put16(d, v.Top); Put16(d, v.Bottom); d.Add(v.Flag); d.Add(v.Enabled); });

    public Dictionary<int, uint> ReadKeymap(byte layer, IEnumerable<int> keys) => ReadKeys(0x83, layer, keys, 6, 9, U32At);
    public void WriteKeymap(byte layer, IReadOnlyDictionary<int, uint> values) => WriteKeys(0x03, layer, values, 9, Put32);
    private static uint U32At(byte[] data, int at) => U32(data, at);

    public Dictionary<int, Rgb> ReadColors(IEnumerable<int> keys) =>
        ReadKeys(0x86, 0, keys, 5, 11, (d, i) => new Rgb(d[i], d[i + 1], d[i + 2]));

    /// <summary>Colours go as one numbered multi-packet table, so always pass every key.</summary>
    public void WriteColors(IReadOnlyDictionary<int, Rgb> values)
    {
        KeyValuePair<int, Rgb>[][] parts = values.Chunk(11).ToArray();
        for (int n = 0; n < parts.Length; n++)
        {
            List<byte> data = [];
            foreach ((int position, Rgb c) in parts[n]) { Put16(data, position); data.AddRange([c.R, c.G, c.B]); }
            Ask(0x06, 0, data.ToArray(), parts.Length, n);
        }
    }

    // ── Live key depth ────────────────────────────────────────────────────────
    // Only 94 02 and 94 05 are safe here: 94 00 and 94 04 start and stop calibration, and 94 03 saves to the keyboard.

    public Dictionary<int, SensorRange> ReadSensorRanges(IEnumerable<int> keys) =>
        ReadKeys(0x94, 5, keys, 6, 9, (d, i) => new SensorRange(U16(d, i), U16(d, i + 2)));
    /// <summary>The top bit is the scanner's own busy flag, not part of the reading.</summary>
    public Dictionary<int, int> ReadSensors(IEnumerable<int> keys) => ReadKeys(0x94, 2, keys, 6, 9, (d, i) => U16(d, i) & 0x7FFF);

    // ── Advanced keys (main layer) ────────────────────────────────────────────
    // These packets carry the kind of key in the byte that is 0 everywhere else.

    public Dictionary<int, AdvancedKey> ReadAdvanced(IEnumerable<int> keys) => keys.ToDictionary(key => key, key =>
    {
        byte[] reply = Exchange(Build(0x92, 0, [(byte)(key >> 8), (byte)key]));
        return AdvancedKey.Parse(reply[3], reply.AsSpan(DataOffset, MaxData - 1));
    });

    public void WriteAdvanced(IReadOnlyDictionary<int, AdvancedKey> values)
    {
        if (values.Any(v => !v.Value.IsValidFor(v.Key))) throw new InvalidDataException("That kind of advanced key can't be written");
        foreach (int key in values.Keys) Exchange(Build(0x12, 0, [(byte)(key >> 8), (byte)key, 0]));
        // A snap tap pair is one record shared by both keys, so Distinct sends it once.
        foreach (AdvancedKey value in values.Values.Where(v => v.Type != AdvancedType.None).Distinct())
            Exchange(Build(0x12, 0, value.Bytes, type: (byte)value.Type));
    }

    // ── Board settings ────────────────────────────────────────────────────────

    public int ReadProfile() => Ask(0x90, 0, new byte[1])[0];
    public void WriteProfile(int slot) => Ask(0x10, 0, [checked((byte)slot)]);

    public byte ReadSetting(byte zone) => Ask(0x84, zone, new byte[1])[0];

    public void WriteSwitch(byte zone, bool on)
    {
        if (zone is not (WinLock or MacMode or Debounce or AutoCalibration)) throw new ArgumentOutOfRangeException(nameof(zone));
        Ask(0x04, zone, [on ? (byte)1 : (byte)0]);
    }

    public Light ReadLight(byte zone)
    {
        byte[] d = Ask(0x84, zone);
        return new Light(d[0], d[1], new Rgb(d[2], d[3], d[4]), d[5], d[6]);
    }

    public void WriteLight(byte zone, Light value)
    {
        if (zone is not (MainLight or SideLight)) throw new ArgumentOutOfRangeException(nameof(zone));
        Ask(0x04, zone, [value.Mode, value.ColorByte, value.Color.R, value.Color.G, value.Color.B, value.Brightness, value.Speed]);
    }

    public void Dispose() { lock (gate) device.Dispose(); }
}
