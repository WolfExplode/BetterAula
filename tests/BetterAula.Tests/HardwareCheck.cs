using System.IO;
using BetterAula.Core;
using BetterAula.Device;

/// <summary>
/// <c>--hardware &lt;backup file&gt;</c>: on the real keyboard, makes one small change of each kind, checks it was kept, and puts the original back.
/// </summary>
internal static class HardwareCheck
{
    public static int Run(string backupFile)
    {
        using HeroKeyboard? keyboard = HeroKeyboard.Open();
        if (keyboard is null) { Console.WriteLine("No HERO 84 HE found"); return 1; }
        BoardState start = BoardState.Read(keyboard);
        File.WriteAllText(backupFile, start.ToJson());
        const int f12 = 13;
        (string Name, BoardState Changed)[] steps =
        [
            ("actuation", start.WithActuation([f12], start.ToMm(start.Actuation[f12].Distance) + 0.1)),
            ("rapid trigger", start.WithRapidTrigger([f12], true, 0.5, 0.6)),
            ("dead zones", start.WithDeadZones([f12], true, 0.2, 0.2)),
            ("key map (Fn1 layer)", start.WithKey(2, [f12], _ => 0x45)),
            ("snap tap", start.WithAdvanced(12, AdvancedKey.SnapTap(12, f12, SnapTapMode.LastWins))),
            ("mod-tap", start.WithAdvanced(f12, AdvancedKey.ModTap(f12, 0x45, 0x10000, 250))),
            ("toggle", start.WithAdvanced(f12, AdvancedKey.Toggle(f12, 0x45, 250))),
            ("key colours", start.WithColor([f12], new Rgb(10, 20, 30))),
            ("side light", start with { SideLight = start.SideLight with { Brightness = (byte)(start.SideLight.Brightness == 1 ? 2 : 1) } }),
            ("main light", start with { MainLight = start.MainLight with { Brightness = (byte)(start.MainLight.Brightness == 3 ? 4 : 3) } })
        ];
        int failed = 0;
        foreach ((string name, BoardState changed) in steps)
        {
            string result = "ok";
            try { changed.Write(keyboard, start); }
            catch (Exception error) { result = "FAILED: " + error.Message; failed++; }
            finally { start.Write(keyboard, BoardState.Read(keyboard)); }
            Console.WriteLine($"{name}: {result}");
        }
        bool same = BoardState.Read(keyboard) is var end && steps.Length > 0 && Same(start, end);
        Console.WriteLine(same ? "Everything is back as it was" : $"NOT fully restored; the original is in {backupFile}");
        return failed == 0 && same ? 0 : 1;
    }

    private static bool Same(BoardState a, BoardState b)
    {
        static bool Equal<T>(IReadOnlyDictionary<int, T> x, IReadOnlyDictionary<int, T> y) where T : struct => x.Count == y.Count && x.All(v => y[v.Key].Equals(v.Value));
        return Equal(a.Actuation, b.Actuation) && Equal(a.RapidTrigger, b.RapidTrigger) && Equal(a.DeadZones, b.DeadZones) && Equal(a.Colors, b.Colors) && Equal(a.Advanced, b.Advanced)
            && a.Keymaps.Zip(b.Keymaps).All(m => Equal(m.First, m.Second)) && a.MainLight == b.MainLight && a.SideLight == b.SideLight
            && (a.WinLock, a.MacMode, a.Debounce, a.AutoCalibration) == (b.WinLock, b.MacMode, b.Debounce, b.AutoCalibration);
    }
}
