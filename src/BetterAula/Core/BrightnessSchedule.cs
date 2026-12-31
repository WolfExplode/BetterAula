using System.Globalization;
using System.Text.Json;

namespace BetterAula.Core;

/// <summary>Twinkle Tray's time-of-day brightness, worked out the way its own adjustmentTimes.js does. Values run from -100 to 100; below 0 is its extra software dimming.</summary>
internal sealed class BrightnessSchedule
{
    /// <param name="Minute">Minute of the day, or the offset from <paramref name="Sun"/> when that is set.</param>
    private sealed record Point(double Minute, string? Sun, double Value);

    private readonly List<Point> points = [];
    private double latitude, longitude;
    private bool gradual;

    /// <summary>False while the schedule is paused in Twinkle Tray, or empty.</summary>
    public bool Active { get; private init; }

    /// <summary>Reads Twinkle Tray's settings.json. Throws a <see cref="JsonException"/> when it isn't whole.</summary>
    public static BrightnessSchedule Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Not a settings file");
        List<Point> found = [];
        if (root.TryGetProperty("adjustmentTimes", out JsonElement events) && events.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in events.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                double value = Math.Clamp(Number(item, "brightness") - Number(item, "softwareDim"), -100, 100);
                if (IsTrue(item, "useSunCalc", false)) found.Add(new Point(Math.Round(Number(item, "sunCalcOffsetMinutes")), Text(item, "sunCalc") ?? "solarNoon", value));
                else if (TimeSpan.TryParseExact(Text(item, "time"), @"h\:m", CultureInfo.InvariantCulture, out TimeSpan time)) found.Add(new Point(time.TotalMinutes, null, value));
            }
        BrightnessSchedule schedule = new()
        {
            Active = found.Count > 0 && IsTrue(root, "adjustmentTimesActive", true),
            latitude = Number(root, "adjustmentTimeLatitude"), longitude = Number(root, "adjustmentTimeLongitude"),
            gradual = IsTrue(root, "adjustmentTimeAnimate", false) && Text(root, "adjustmentTimeSpeed") == "linear"
        };
        schedule.points.AddRange(found);
        return schedule;

        static double Number(JsonElement from, string name) => from.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
        static string? Text(JsonElement from, string name) => from.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        static bool IsTrue(JsonElement from, string name, bool missing) => from.TryGetProperty(name, out JsonElement value) ? value.ValueKind == JsonValueKind.True : missing;
    }

    /// <summary>The brightness at a local time, or null without a usable point.</summary>
    public double? At(DateTime now)
    {
        List<(double Minute, double Value)> day = [];
        foreach (Point point in points)
        {
            double minute = point.Minute;
            if (point.Sun is string sun)
            {
                if (SunMinute(now, sun) is not double at) continue; // Such as sunset in a polar summer.
                minute = ((at + minute) % 1440 + 1440) % 1440;
            }
            day.Add((minute, point.Value));
        }
        if (day.Count == 0) return null;
        day = [.. day.OrderBy(p => p.Minute)]; // Stable: of two points at the same time, the later one in the list counts.
        double time = now.TimeOfDay.TotalMinutes;
        int index = day.FindLastIndex(p => p.Minute <= time);
        // Before the first point, yesterday's last one still applies.
        (double Minute, double Value) current = index >= 0 ? day[index] : (day[^1].Minute - 1440, day[^1].Value);
        if (!gradual) return current.Value;
        (double Minute, double Value) next = index + 1 < day.Count ? day[index + 1] : (day[0].Minute + 1440, day[0].Value);
        return current.Value + (next.Value - current.Value) * (time - current.Minute) / (next.Minute - current.Minute);
    }

    /// <summary>Local minute of the day of a sun event, by the formulas of SunCalc, which Twinkle Tray uses.</summary>
    private double? SunMinute(DateTime now, string name)
    {
        const double rad = Math.PI / 180, j2000 = 2451545, unixEpoch = 2440587.5;
        (double Angle, bool Rise)? wanted = name switch
        {
            "sunrise" => (-0.833, true), "sunset" => (-0.833, false), "sunriseEnd" => (-0.3, true), "sunsetStart" => (-0.3, false),
            "dawn" => (-6, true), "dusk" => (-6, false), "nauticalDawn" => (-12, true), "nauticalDusk" => (-12, false),
            "nightEnd" => (-18, true), "night" => (-18, false), "goldenHourEnd" => (6, true), "goldenHour" => (6, false),
            _ => null
        };
        double lw = -longitude * rad, phi = latitude * rad;
        double days = (now.ToUniversalTime() - DateTime.UnixEpoch).TotalDays + unixEpoch - j2000;
        double cycle = Math.Round(days - 0.0009 - lw / (2 * Math.PI));
        double Transit(double angle) => 0.0009 + (angle + lw) / (2 * Math.PI) + cycle;
        double anomaly = rad * (357.5291 + 0.98560028 * Transit(0));
        double ecliptic = anomaly + rad * (1.9148 * Math.Sin(anomaly) + 0.02 * Math.Sin(2 * anomaly) + 0.0003 * Math.Sin(3 * anomaly)) + rad * 102.9372 + Math.PI;
        double declination = Math.Asin(Math.Sin(ecliptic) * Math.Sin(rad * 23.4397));
        double Julian(double transit) => j2000 + transit + 0.0053 * Math.Sin(anomaly) - 0.0069 * Math.Sin(2 * ecliptic);
        double noon = Julian(Transit(0)), at = noon;
        if (wanted is (double angle, bool rise))
        {
            double set = Julian(Transit(Math.Acos((Math.Sin(angle * rad) - Math.Sin(phi) * Math.Sin(declination)) / (Math.Cos(phi) * Math.Cos(declination)))));
            at = rise ? noon - (set - noon) : set;
        }
        else if (name == "nadir") at = noon - 0.5;
        if (!double.IsFinite(at)) return null;
        return Math.Floor(DateTime.UnixEpoch.AddDays(at - unixEpoch).ToLocalTime().TimeOfDay.TotalMinutes);
    }
}
