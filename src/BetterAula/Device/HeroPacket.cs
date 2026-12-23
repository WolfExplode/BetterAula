namespace BetterAula.Device;

/// <summary>
/// Framing for the HERO wired protocol. A 64-byte report: id 9, then a 63-byte payload of
/// [0] command, [1] zone or layer, [2] advanced key type or 0, [3] packet count, [4] packet index, [5] data length, [6..61] data, [62] checksum.
/// Reads set the command's high bit. Replies echo the command.
/// </summary>
internal static class HeroPacket
{
    public const byte ReportId = 9;
    public const int Length = 64, DataOffset = 7, MaxData = 56;

    public static byte[] Build(byte command, byte zone = 0, ReadOnlySpan<byte> data = default, int count = 1, int index = 0, byte type = 0)
    {
        if (data.Length > MaxData) throw new ArgumentException($"A packet holds at most {MaxData} data bytes", nameof(data));
        byte[] report = new byte[Length];
        report[0] = ReportId;
        report[1] = command;
        report[2] = zone;
        report[3] = type;
        report[4] = checked((byte)count);
        report[5] = checked((byte)index);
        report[6] = (byte)data.Length;
        data.CopyTo(report.AsSpan(DataOffset));
        report[^1] = Checksum(report);
        return report;
    }

    /// <summary>Makes all 64 bytes add up to 0xFF.</summary>
    public static byte Checksum(ReadOnlySpan<byte> report)
    {
        int sum = 0;
        foreach (byte value in report[..(Length - 1)]) sum += value;
        return (byte)(0xFF - (sum & 0xFF));
    }

    public static bool IsValid(ReadOnlySpan<byte> report) =>
        report.Length == Length && report[0] == ReportId && report[^1] == Checksum(report);

    public static int U16(ReadOnlySpan<byte> data, int at) => data[at] << 8 | data[at + 1];
    public static uint U32(ReadOnlySpan<byte> data, int at) => (uint)(data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3]);

    public static void Put16(List<byte> data, int value)
    {
        data.Add(checked((byte)(value >> 8)));
        data.Add((byte)value);
    }

    public static void Put32(List<byte> data, uint value)
    {
        for (int shift = 24; shift >= 0; shift -= 8) data.Add((byte)(value >> shift));
    }
}
