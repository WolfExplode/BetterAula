namespace BetterAula.Core;

/// <summary>A key's saved calibration: its sensor reading when released and when fully down. Readings fall as the key goes down.</summary>
internal readonly record struct SensorRange(int Released, int Bottom)
{
    public bool Usable => Bottom > 0 && Released > Bottom + 32;
}

/// <summary>
/// Turns sensor readings into how far down each key is, from 0 to 1. This is a share of the sensor's range, not of the distance in
/// millimetres: the sensor doesn't respond evenly along the travel. Nothing is smoothed over time.
/// </summary>
internal sealed class DepthMeter(IReadOnlyDictionary<int, SensorRange> ranges)
{
    // A resting sensor wavers a little, so a key starts to show at 1.2% and stops at 0.8%.
    private const double Start = 0.012, Stop = 0.008;
    private readonly Dictionary<int, double> depths = ranges.Where(r => r.Value.Usable).ToDictionary(r => r.Key, _ => 0.0);

    /// <summary>The keys that can be measured. Keys without a usable calibration are left out.</summary>
    public IReadOnlyDictionary<int, double> Update(IReadOnlyDictionary<int, int> readings)
    {
        foreach ((int key, int reading) in readings)
        {
            if (reading == 0 || !depths.TryGetValue(key, out double last)) continue; // 0 means the sensor had no reading yet.
            SensorRange range = ranges[key];
            double depth = Math.Clamp((double)(range.Released - reading) / (range.Released - range.Bottom), 0, 1);
            depths[key] = depth <= (last > 0 ? Stop : Start) ? 0 : depth;
        }
        return new Dictionary<int, double>(depths);
    }
}
