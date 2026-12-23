using System.Collections.Immutable;
using BetterAula.Device;

namespace BetterAula.Core;

internal enum AdvancedType : byte { None = 0, Toggle = 1, ModTap = 2, DynamicKeystroke = 3, SnapTap = 4, MultiPoint = 5, EndKey = 6 }

/// <summary>What happens when both keys of a snap tap pair are held. The values are the keyboard's.</summary>
internal enum SnapTapMode : byte { BothCancel = 0, LastWins = 1, FirstKeyWins = 3, SecondKeyWins = 4 }

/// <summary>
/// A key's special behaviour, held as the keyboard's own bytes (in hex) so kinds the app can't edit are still kept, compared and copied exactly.
/// </summary>
internal readonly record struct AdvancedKey(AdvancedType Type, string Payload)
{
    public static readonly AdvancedKey None = new(AdvancedType.None, "");

    private static AdvancedKey Of(AdvancedType type, List<byte> data) => new(type, Convert.ToHexString(data.ToArray()));
    [System.Text.Json.Serialization.JsonIgnore] public byte[] Bytes => Convert.FromHexString(Payload);

    /// <summary>Tap to switch <paramref name="code"/> on or off; holding longer than the delay works like a normal key.</summary>
    public static AdvancedKey Toggle(int key, uint code, int delayMs)
    {
        List<byte> data = [];
        HeroPacket.Put16(data, key); HeroPacket.Put32(data, code); HeroPacket.Put16(data, delayMs);
        return Of(AdvancedType.Toggle, data);
    }

    public static AdvancedKey ModTap(int key, uint tap, uint hold, int delayMs)
    {
        List<byte> data = [];
        HeroPacket.Put16(data, key); HeroPacket.Put32(data, hold); HeroPacket.Put32(data, tap); HeroPacket.Put16(data, delayMs);
        return Of(AdvancedType.ModTap, data);
    }

    /// <summary>Snap tap (SOCD). The same value belongs on both keys.</summary>
    public static AdvancedKey SnapTap(int first, int second, SnapTapMode mode)
    {
        List<byte> data = [2];
        HeroPacket.Put16(data, first); HeroPacket.Put16(data, second); data.Add((byte)mode);
        return Of(AdvancedType.SnapTap, data);
    }

    public (uint Code, int DelayMs) AsToggle() => (HeroPacket.U32(Bytes, 2), HeroPacket.U16(Bytes, 6));
    public (uint Tap, uint Hold, int DelayMs) AsModTap() => (HeroPacket.U32(Bytes, 6), HeroPacket.U32(Bytes, 2), HeroPacket.U16(Bytes, 10));
    public (int First, int Second, SnapTapMode Mode) AsSnapTap() => (HeroPacket.U16(Bytes, 1), HeroPacket.U16(Bytes, 3), (SnapTapMode)Bytes[5]);

    /// <summary>Reads a reply's type and data, keeping only the bytes that type uses. Unknown types keep everything.</summary>
    public static AdvancedKey Parse(byte type, ReadOnlySpan<byte> data)
    {
        if (type == 0) return None;
        int length = (AdvancedType)type switch
        {
            AdvancedType.Toggle => 8,
            AdvancedType.ModTap => 12,
            AdvancedType.DynamicKeystroke => 42,
            AdvancedType.SnapTap => 2 + 2 * data[0],
            AdvancedType.MultiPoint => 3 + 6 * data[2],
            AdvancedType.EndKey => 6,
            _ => data.Length
        };
        return new((AdvancedType)type, Convert.ToHexString(data[..Math.Min(length, data.Length)]));
    }

    /// <summary>Whether this is well formed and belongs on <paramref name="key"/>, so it is safe to send.</summary>
    public bool IsValidFor(int key)
    {
        if (Type == AdvancedType.None) return Payload == "";
        if (Payload is null || Type > AdvancedType.EndKey) return false;
        byte[] data;
        try { data = Bytes; } catch (FormatException) { return false; }
        if (data.Length is < 6 or > HeroPacket.MaxData || Parse((byte)Type, data).Payload != Payload) return false;
        if (Type != AdvancedType.SnapTap)
            return HeroPacket.U16(data, 0) == key && data.Length == Type switch
            {
                AdvancedType.Toggle => 8, AdvancedType.ModTap => 12, AdvancedType.DynamicKeystroke => 42, AdvancedType.EndKey => 6, _ => 3 + 6 * data[2]
            };
        if (data[0] != 2 || data.Length != 6) return false;
        (int first, int second, _) = AsSnapTap();
        return first != second && (key == first || key == second) && KeyLayout.Positions.Contains(first) && KeyLayout.Positions.Contains(second);
    }

    /// <summary>Puts <paramref name="value"/> on its keys, first clearing what was there. Clearing half of a snap tap pair clears the other half too.</summary>
    public static ImmutableDictionary<int, AdvancedKey> Set(ImmutableDictionary<int, AdvancedKey> map, int key, AdvancedKey value)
    {
        int[] targets = value.Type == AdvancedType.SnapTap ? [value.AsSnapTap().First, value.AsSnapTap().Second] : [key];
        foreach (int target in targets)
        {
            AdvancedKey old = map[target];
            if (old.Type == AdvancedType.SnapTap && old.IsValidFor(target))
                map = map.SetItem(old.AsSnapTap().First, None).SetItem(old.AsSnapTap().Second, None);
            map = map.SetItem(target, None);
        }
        return map.SetItems(targets.Select(t => KeyValuePair.Create(t, value)));
    }
}
