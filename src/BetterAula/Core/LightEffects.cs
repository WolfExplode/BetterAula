using BetterAula.Device;

namespace BetterAula.Core;

/// <summary>Lighting effects by the keyboard's effect number.</summary>
internal static class LightEffects
{
    public sealed record Effect(string Name, bool HasColor = true, bool HasSpeed = true);

    public const byte MainBrightness = 20, SideBrightness = 4, Speed = 4;
    public const byte PerKey = 19;
    /// <summary>Low half of the colour byte: 0 uses the chosen colour and 7 is multicolour. The high half is the direction, which is kept.</summary>
    public const byte SingleColor = 0, Multicolor = 7;

    /// <summary>
    /// Whether dimming the colour dims the light, which gives brightness between the keyboard's steps.
    /// Effects that make their own colours ignore the chosen one.
    /// </summary>
    public static bool CanDim(Light light, bool side)
    {
        if (!side && light.Mode == PerKey) return true;
        Effect[] all = side ? Side : Main;
        return light.Mode < all.Length && all[light.Mode].HasColor && (light.ColorByte & 0x0F) == SingleColor;
    }

    public static readonly Effect[] Main =
    [
        new("Off", false, false), new("Static", true, false), new("Breathing"), new("Rainbow", false), new("Reactive"), new("Starry"), new("Ripple"),
        new("Key ripples"), new("Raindrops"), new("Snowflakes"), new("Continuous flow"), new("Windmill"), new("Follow shadow"), new("Light wave"), new("Scan"),
        new("Rotating circle", false), new("Waterfall", false), new("Bloom"), new("Spinning storm"), new("Per-key colours", false, false)
    ];

    public static readonly Effect[] Side =
        [new("Off", false, false), new("Flowing stream"), new("Colour cycle", false), new("Static", true, false), new("Breathing"), new("Bounce")];
}
