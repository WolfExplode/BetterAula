using System.Text;
using BetterAula.Core;

namespace BetterAula.Device;

/// <summary><c>BetterAula.exe --probe &lt;file&gt;</c>: read-only report of everything the app reads from the keyboard.</summary>
internal static class Probe
{
    public static string Run()
    {
        StringBuilder text = new();
        text.AppendLine($"Gamepad driver: {VirtualPad.DriverStatus()}");
        using HeroKeyboard? keyboard = HeroKeyboard.Open();
        if (keyboard is null) return text + "No HERO keyboard found.";
        text.AppendLine($"Model {keyboard.Uuid:x12}, firmware {keyboard.Firmware}, unit {keyboard.UnitMicrometres} um");
        void Line(string name, Func<object> read)
        {
            try { text.AppendLine($"{name}: {read()}"); }
            catch (Exception error) { text.AppendLine($"{name}: FAILED {error.Message}"); }
        }
        void Table<T>(string name, Func<Dictionary<int, T>> read) where T : notnull => Line(name, () =>
        {
            Dictionary<int, T> values = read();
            return $"{values.Count} keys" + string.Concat(values.GroupBy(v => v.Value).OrderByDescending(g => g.Count())
                .Select(g => $"\n    {g.Key} x{g.Count()}: {string.Join(' ', g.Take(12).Select(v => v.Key))}"));
        });
        Line("Profile", () => keyboard.ReadProfile());
        Line("Main light", () => keyboard.ReadLight(HeroKeyboard.MainLight));
        Line("Side light", () => keyboard.ReadLight(HeroKeyboard.SideLight));
        Line("Mac mode", () => keyboard.ReadSetting(HeroKeyboard.MacMode));
        Line("Win lock", () => keyboard.ReadSetting(HeroKeyboard.WinLock));
        Line("Polling level", () => keyboard.ReadSetting(HeroKeyboard.Polling));
        Line("Debounce", () => keyboard.ReadSetting(HeroKeyboard.Debounce));
        Line("Auto calibration", () => keyboard.ReadSetting(HeroKeyboard.AutoCalibration));
        Table("Actuation", () => keyboard.ReadActuation(KeyLayout.Positions));
        Table("Rapid trigger", () => keyboard.ReadRapidTrigger(KeyLayout.Positions));
        Table("Dead zones", () => keyboard.ReadDeadZones(KeyLayout.Positions));
        Table("Advanced keys", () => keyboard.ReadAdvanced(KeyLayout.Positions));
        Table("Colours", () => keyboard.ReadColors(KeyLayout.Positions));
        Line("Sensors (key:released/bottom/now)", () =>
        {
            Dictionary<int, SensorRange> ranges = keyboard.ReadSensorRanges(KeyLayout.Positions);
            System.Diagnostics.Stopwatch time = System.Diagnostics.Stopwatch.StartNew();
            Dictionary<int, int> now = keyboard.ReadSensors(KeyLayout.Positions);
            return $"{ranges.Count(r => r.Value.Usable)} usable, read in {time.ElapsedMilliseconds} ms\n    "
                + string.Join(' ', ranges.Select(r => $"{r.Key}:{r.Value.Released}/{r.Value.Bottom}/{now[r.Key]}"));
        });
        for (byte layer = 0; layer < 3; layer++)
        {
            byte current = layer;
            Line($"Keymap {layer}, not factory", () =>
            {
                Dictionary<int, uint> map = keyboard.ReadKeymap(current, KeyLayout.Positions);
                return string.Join(", ", KeyLayout.Keys.Where(k => map[k.Position] != k.FactoryCode).Select(k => $"{k.Label}={map[k.Position]:x8}"));
            });
        }
        return text.ToString();
    }
}
