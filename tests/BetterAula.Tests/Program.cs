using System.IO;
using BetterAula.Core;
using BetterAula.Device;
using BetterAula.Input;
using BetterAula.Services;

if (args is ["--hardware", var backupFile]) return HardwareCheck.Run(backupFile);

int failed = 0, passed = 0;
string data = Path.Combine(Path.GetTempPath(), "BetterAula-tests-" + Guid.NewGuid().ToString("N"));

void Check(bool ok, string what)
{
    if (ok) { passed++; return; }
    failed++;
    Console.WriteLine("FAILED: " + what);
}
bool Throws(Action action) { try { action(); return false; } catch (InvalidDataException) { return true; } }

async Task<(KeyboardService Service, DemoKeyboard Board, List<string> Notices)> Connected(string name)
{
    DemoKeyboard board = new();
    KeyboardService service = new(() => board, Path.Combine(data, name));
    List<string> notices = [];
    service.Notice += notices.Add;
    await service.Tick();
    return (service, board, notices);
}

try
{
    // Packets
    byte[] packet = HeroPacket.Build(0x93, 0, [0, 30]);
    Check(packet.Length == 64 && packet[0] == 9 && packet[1] == 0x93 && packet[4] == 1 && packet[6] == 2 && packet[8] == 30, "packet layout");
    Check((packet.Sum(b => b) & 0xFF) == 0xFF && HeroPacket.IsValid(packet), "packet checksum");
    packet[8] ^= 1;
    Check(!HeroPacket.IsValid(packet), "damaged packet is rejected");

    // Layout
    Check(KeyLayout.Keys.Count == 84 && KeyLayout.Positions.Distinct().Count() == 84, "84 distinct keys");
    Check(KeyLayout.Keys.GroupBy(k => k.Row).All(r => r.Max(k => k.X + k.Width) == KeyLayout.Columns), "rows fill the board");
    Check(KeyLayout.Keys.All(k => !KeyCodes.Name(k.FactoryCode).StartsWith("Code")), "every factory code has a name");

    // Key codes
    Check(KeyCodes.Combo(KeyCodes.Modifiers.Ctrl, 0x06) == 0x00010600, "Ctrl+C code");
    Check(KeyCodes.Name(0x00032900) == "Ctrl+Shift+Esc", "combo name");

    // Key presses
    KeyPresses presses = new(anyKeyboard: true);
    Check(presses.Update(0x1E, 0) && presses.Held.SetEquals([0x04u]), "A goes down");
    Check(!presses.Update(0x1E, 0), "key repeat is not a change");
    Check(presses.Update(0x48, 2) && presses.Held.Contains(0x52u), "extended keys are told apart from the number pad");
    Check(!presses.Update(0x2A, 2) && !presses.Update(0x1D, 4), "filler codes are ignored");
    Check(presses.Update(0x1E, 1) && presses.Held.SetEquals([0x52u]), "A goes up");
    HashSet<uint> reachable = [.. from extended in new[] { false, true } from scan in Enumerable.Range(0, 128) let code = ScanCodes.ToKeyCode(scan, extended) where code is not null select code.Value];
    Check(KeyLayout.Keys.Where(k => k.Label != "Fn").All(k => reachable.Contains(k.FactoryCode)), "every key except Fn can light up");
    BoardState remapped = BoardState.Read(new DemoKeyboard()).WithKey(0, [42], _ => 0x68).WithKey(0, [43], _ => 0x05);
    Check(BetterAula.Views.MainWindow.KeysSending(remapped, new HashSet<uint> { 0x05 }).Order().SequenceEqual([43, 60]), "a remapped key lights up where it is");

    // Key depth
    DepthMeter meter = new(new Dictionary<int, SensorRange> { [30] = new(10000, 5000), [31] = new(0, 0), [32] = new(5000, 5000) });
    double Depth(int reading) => meter.Update(new Dictionary<int, int> { [30] = reading, [31] = 7000, [32] = 4000 })[30];
    Check(Depth(10000) == 0 && Depth(7500) == 0.5 && Depth(5000) == 1, "depth follows the sensor");
    Check(Depth(4000) == 1 && Depth(11000) == 0, "depth stays between up and fully down");
    Check(Depth(9945) == 0 && Depth(9930) > 0 && Depth(9945) > 0 && Depth(9965) == 0, "a resting key doesn't flicker");
    Check(Depth(7500) == 0.5 && Depth(0) == 0.5, "a missing reading isn't a full press");
    Check(meter.Update(new Dictionary<int, int>()).Keys.SequenceEqual([30]), "uncalibrated keys aren't measured");

    // Gamepad mapping
    {
        GamepadMap even = new() { Start = 0, Full = 1 };
        PadState Pad(GamepadMap map, params (int Key, double Depth)[] down) => map.Compute(down.ToDictionary(d => d.Key, d => d.Depth));
        Check(Pad(even) == default, "nothing pressed is a resting controller");
        Check(Pad(even, (30, 1)).LeftY == 32767 && Pad(even, (44, 1)).LeftY == -32767 && Pad(even, (43, 1)).LeftX == -32767 && Pad(even, (45, 0.5)).LeftX == 16384, "a stick follows depth");
        Check(Pad(even, (43, 1), (45, 1)) == default, "opposite keys cancel out");
        PadState diagonal = Pad(even, (30, 1), (45, 1));
        Check(Math.Abs(Math.Sqrt(Math.Pow(diagonal.LeftX, 2) + Math.Pow(diagonal.LeftY, 2)) - 32767) < 2, "diagonals stay in the circle");
        GamepadMap driving = new() { Keys = GamepadMap.Driving, Start = 0.1, Full = 0.9 };
        Check(Pad(driving, (30, 0.1)).RightTrigger == 0 && Pad(driving, (30, 0.5)).RightTrigger == 128 && Pad(driving, (30, 0.9)).RightTrigger == 255, "output runs from start to full");
        Check(Pad(driving with { Curve = 2 }, (30, 0.5)).RightTrigger == 64, "curve");
        GamepadMap buttons = even.With([70, 72], PadInput.A).With([1], PadInput.PadLeft).With([30], null);
        Check(Pad(buttons, (70, 0.29)).Buttons == 0 && Pad(buttons, (72, 0.3), (1, 1), (30, 1)) == new PadState(0, 0, 0, 0, 0, 0, PadButtons.A | PadButtons.PadLeft), "buttons press at their point");
        Check(Enum.GetValues<PadInput>().Where(i => i >= PadInput.A).All(i => Enum.IsDefined(Enum.Parse<PadButtons>(i.ToString()))), "every button has a bit");
        GamepadMap read = GamepadMap.FromJson(buttons.ToJson());
        Check(read.Keys.Count == buttons.Keys.Count && read.Keys[72] == PadInput.A && read == buttons, "gamepad settings survive saving");
        Check(Throws(() => GamepadMap.FromJson("{\"Full\":0.01}")), "bad gamepad settings are refused");
        Check(even == new GamepadMap { Start = 0, Full = 1, Keys = GamepadMap.Movement.SetItem(30, PadInput.A).SetItem(30, PadInput.LeftUp) } && even != even.With([30], PadInput.A) && even != even with { On = true }, "equal settings are recognised");
        GamepadMap mine = even.With([30], PadInput.A) with { Curve = 2 }, now = even.With([30, 31], PadInput.B).With([44], null) with { Curve = 3, BlockKeys = true };
        GamepadMap merged = mine.Merge(even, now);
        Check(merged.Keys[30] == PadInput.A && merged.Keys[31] == PadInput.B && !merged.Keys.ContainsKey(44) && merged is { Curve: 2, BlockKeys: true }, "a linked gamepad follows its parent but keeps its own changes");
        BoardState typing = BoardState.Read(new DemoKeyboard()).WithKey(0, [30], _ => 0x05).WithAdvanced(43, AdvancedKey.ModTap(43, 0x29, 0x10000, 200));
        Check((even with { Keys = GamepadMap.Movement.RemoveRange([44, 45]) }).TypedCodes(typing).SetEquals([0x05u, 0x04u, 0x29u, 0x10000u]), "knows what the assigned keys type");
    }

    // Blocking keys and the shortcut
    {
        bool Blocked(int scan, bool extended, bool down, params uint[] codes) => KeyBlocker.Blocks(new KeyPress(0, scan, extended, down), codes.Contains);
        Check(Blocked(0x11, false, true, 0x1A) && !Blocked(0x1E, false, true, 0x1A), "only the chosen keys are blocked");
        Check(!Blocked(0x11, false, false, 0x1A), "releases always go through");
        Check(Blocked(0x36, true, true, 0x200000) && Blocked(0x48, true, true, 0x52) && !Blocked(0x48, false, true, 0x52), "right Shift and the arrows are recognised");
        Check(Blocked(0x45, true, true, 0x53) && !Blocked(0x20, true, true, 0x07) && !Blocked(0x30, true, true, 0x05), "media keys aren't mistaken for the letters that share their scan codes");
        Hotkey shortcut = new(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt, System.Windows.Input.Key.G);
        Check(shortcut.IsUsable && shortcut.Name == "Ctrl+Alt+G" && shortcut.Codes.SetEquals([0x0Au, 0x10000u, 0x100000u, 0x40000u, 0x400000u]), "shortcut name and keys");
        Check(!new Hotkey(System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.G).IsUsable && new Hotkey(0, System.Windows.Input.Key.F8).IsUsable, "a shortcut can't take a typing key");
        using (new KeyBlocker(_ => false)) { } // The real hook, blocking nothing; throws if Windows refuses it.
        Hotkey unlikely = new(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.F23);
        GlobalHotkey one = new(0), other = new(0);
        Check(one.Set(unlikely) && !other.Set(unlikely) && one.Set(null) && other.Set(null) && one.Set(unlikely) && one.Set(null), "a shortcut in use is reported, and freed when cleared");
        string folder = Path.Combine(data, "hotkey");
        new AppSettings(folder).Edit(o => o with { GamepadHotkey = shortcut });
        Check(new AppSettings(folder).Options.GamepadHotkey == shortcut, "the shortcut is remembered");
    }

    // Edits
    BoardState start = BoardState.Read(new DemoKeyboard());
    Check(start.WithActuation([30], 1.25).Actuation[30] == new Actuation(125, 1), "one key gets its own value");
    Check(start.WithActuation(KeyLayout.Positions, 1.25).Actuation[30] == new Actuation(125, 0), "all keys together are not marked custom");
    Check(start.WithActuation([30], 99).Actuation[30].Distance == 340 && start.WithActuation([30], 0).Actuation[30].Distance == 10, "actuation is limited to the travel");
    Check(start.WithRapidTrigger([30], true).RapidTrigger[30] == new RapidTrigger(1, 30, 30, 1), "Rapid Trigger never turns on with zero distances");
    Check(start.WithRapidTrigger([30], press: 0.1).RapidTrigger[30].Mode == 0, "distance change doesn't turn Rapid Trigger on");

    // Advanced keys
    AdvancedKey modTap = AdvancedKey.ModTap(42, 0x29, 0x10000, 250), snap = AdvancedKey.SnapTap(43, 45, SnapTapMode.LastWins);
    Check(modTap.AsModTap() == (0x29u, 0x10000u, 250) && modTap.Payload == "002A000100000000002900FA", "mod-tap bytes: key, hold, tap, delay");
    Check(AdvancedKey.Toggle(42, 0x04, 300).AsToggle() == (0x04u, 300), "toggle round trip");
    Check(snap.Payload == "02002B002D01" && snap.AsSnapTap() == (43, 45, SnapTapMode.LastWins), "snap tap bytes");
    Check(AdvancedKey.Parse(4, [.. snap.Bytes, 0, 0, 0]) == snap && AdvancedKey.Parse(0, [0, 42, 0]) == AdvancedKey.None, "replies are trimmed to what the kind uses");
    Check(snap.IsValidFor(45) && !snap.IsValidFor(44) && !modTap.IsValidFor(43) && !new AdvancedKey(AdvancedType.ModTap, "zz").IsValidFor(42), "advanced keys are checked before sending");
    BoardState paired = start.WithAdvanced(43, snap);
    Check(paired.Advanced[43] == snap && paired.Advanced[45] == snap, "snap tap goes on both keys");
    Check(paired.WithAdvanced(45, AdvancedKey.None).Advanced[43] == AdvancedKey.None, "removing one half removes the pair");
    BoardState moved = paired.WithAdvanced(45, AdvancedKey.SnapTap(45, 46, SnapTapMode.BothCancel));
    Check(moved.Advanced[43] == AdvancedKey.None && moved.Advanced[46].Type == AdvancedType.SnapTap, "re-pairing frees the old partner");
    Check(Throws(() => (start with { Advanced = start.Advanced.SetItem(43, snap) }).Validate(start)), "half a snap tap pair is rejected");
    BoardState foreign = start with { Advanced = start.Advanced.SetItem(5, new AdvancedKey((AdvancedType)7, "0102")) };
    Check(!Throws(() => foreign.WithActuation([30], 1.5).Validate(foreign)), "an unknown kind already on the board doesn't block other edits");
    Check(System.Text.Json.JsonSerializer.Deserialize<BoardState>(paired.ToJson())!.Advanced[45] == snap, "advanced keys are saved");

    foreach (AdvancedPreset preset in AdvancedPreset.All)
    {
        BoardState set = preset.Apply(start);
        set.Validate(start);
        Check(!preset.IsOn(start) && preset.IsOn(set) && preset.Remove(set).DifferencesFrom(start) == default, $"preset {preset.Name} goes on and off");
    }
    BoardState wasd = AdvancedPreset.All.First(p => p.Name == "Snap tap WASD").Apply(start.WithAdvanced(43, AdvancedKey.SnapTap(43, 46, SnapTapMode.BothCancel)));
    Check(wasd.Advanced[46] == AdvancedKey.None && new[] { 30, 43, 44, 45 }.All(k => wasd.Advanced[k].Type == AdvancedType.SnapTap), "a preset replaces what its keys had");

    // Files
    BoardState edited = start.WithActuation([30], 0.5).WithKey(1, [43], _ => 0x00010600).WithColor([30], new Rgb(1, 2, 3)).WithDeadZones([5], true, 0.1);
    string json = edited.ToJson();
    BoardState loaded = System.Text.Json.JsonSerializer.Deserialize<BoardState>(json)!;
    Check(loaded.ToJson() == json && loaded.Actuation[30].Distance == 50 && loaded.Keymaps[1][43] == 0x00010600 && loaded.Colors[30] == new Rgb(1, 2, 3), "settings survive saving");
    Check(Throws(() => (start with { Actuation = start.Actuation.Remove(30) }).Validate(start)), "missing key is rejected");
    Check(Throws(() => (start with { Actuation = start.Actuation.SetItem(30, new Actuation(5000, 0)) }).Validate(start)), "impossible distance is rejected");
    Check(Throws(() => (start with { MainLight = start.MainLight with { Mode = 200 } }).Validate(start)), "unknown effect is rejected");
    BoardState odd = start with { MainLight = start.MainLight with { Mode = 25 } };
    Check(!Throws(() => odd.WithActuation([30], 1.5).Validate(odd)), "an unexpected value already on the board doesn't block other edits");

    // Launching programs
    {
        string folder = Path.Combine(data, "launch");
        HashSet<uint> none = [];
        List<string> notices = [];
        Launcher launcher = new(new AppSettings(folder), _ => throw new FileNotFoundException("gone"));
        launcher.Notice += notices.Add;
        Check(Launcher.Triggers.Distinct().Count() == 22 && KeyCodes.Name(Launcher.Triggers[0]) == "Ctrl+Shift+Alt+F1" && KeyCodes.Name(Launcher.Triggers[^1]) == "Ctrl+Shift+Alt+0", "launch shortcuts");
        uint first = launcher.Add(@"C:\a.exe", none)!.Value;
        Check(launcher.Add(@"c:\A.EXE", none) == first && launcher.Programs.Count == 1, "a program is listed once");
        Check(launcher.Add(@"C:\b.exe", new HashSet<uint> { Launcher.Triggers[1] }) == Launcher.Triggers[2], "a shortcut some key already sends is skipped");
        launcher.Pressed(100);
        Check(notices.Count == 1 && notices[0].Contains("Could not open a"), "a program that can't be opened is reported");
        launcher.Dispose();
        Launcher again = new(new AppSettings(folder));
        Check(again.Programs.Count == 2 && again.Programs[first] == @"C:\a.exe", "programs are remembered");
        again.Remove(first);
        Check(!again.Programs.ContainsKey(first), "programs can be removed");
        again.Dispose();
    }
    // Brightness between steps
    {
        DemoKeyboard lamp = new();
        BoardState lit = start with { SideLight = new Light(3, 0, new Rgb(0, 160, 255), 2, 1), MainLight = new Light(1, 0, new Rgb(200, 100, 0), 12, 2) };
        lit.Write(lamp, BoardState.Read(lamp));
        BoardState half = lit.WithBrightness(true, 0.5);
        half.Write(lamp, lit);
        Check(lamp.ReadLight(6) == new Light(3, 0, new Rgb(0, 80, 128), 1, 1) && half.SideLight.Color == new Rgb(0, 160, 255) && half.Brightness(true) == 0.5, "half a step dims the colour and keeps the chosen one");
        BoardState full = half.WithBrightness(true, 3);
        full.Write(lamp, half);
        Check(lamp.ReadLight(6) == new Light(3, 0, new Rgb(0, 160, 255), 3, 1), "a whole step sends the chosen colour again");
        Check(Math.Abs(lit.WithBrightness(false, 7.35).Brightness(false) - 7.35) < 1e-9 && lit.WithBrightness(false, 7.35).MainLight.Brightness == 8, "between steps the higher one is used");
        Check(lit.WithBrightness(false, 0) is { MainLight.Brightness: 0, MainLevel: 1 }, "zero is off");
        BoardState rainbow = lit with { MainLight = lit.MainLight with { Mode = 3 } };
        Check(rainbow.WithBrightness(false, 7.4) is { MainLight.Brightness: 7, MainLevel: 1 }, "effects with their own colours keep whole steps");
        BoardState painted = (lit with { MainLight = lit.MainLight with { Mode = LightEffects.PerKey } }).WithColor([30], new Rgb(200, 100, 50));
        painted.WithBrightness(false, 0.5).Write(lamp, full);
        Check(lamp.ReadColors([30])[30] == new Rgb(100, 50, 25), "per-key colours are dimmed too");
        Check(half.Merge(lit, lit.WithBrightness(true, 4)).Brightness(true) == 0.5 && lit.Merge(lit, half).Brightness(true) == 0.5, "dimming is inherited with its light");
        Check(half.DifferencesFrom(lit) == (0, true) && lit.WithSettingsOf(half).Brightness(true) == 0.5, "dimming counts as a lighting setting");
        Check(System.Text.Json.JsonSerializer.Deserialize<BoardState>(half.ToJson())!.Brightness(true) == 0.5, "dimming survives saving");
        System.Text.Json.Nodes.JsonObject old = System.Text.Json.Nodes.JsonNode.Parse(lit.ToJson())!.AsObject();
        Check(old.Remove("MainLevel") && old.Remove("SideLevel") && System.Text.Json.JsonSerializer.Deserialize<BoardState>(old.ToJsonString())!.SideLevel == 1, "older files aren't dimmed");
        Check(Throws(() => (lit with { SideLevel = double.NaN }).Validate(lit)) && Throws(() => (lit with { MainLevel = 2 }).Validate(lit)), "an impossible brightness is rejected");
    }
    // Service: a dimmed colour is remembered over a reconnect
    {
        (KeyboardService service, DemoKeyboard board, _) = await Connected("dimmed");
        Rgb chosen = service.Board!.SideLight.Color;
        await service.Edit(b => b.WithBrightness(true, 0.3));
        service.Dispose();
        KeyboardService again = new(() => board, Path.Combine(data, "dimmed"));
        int writes = board.Writes;
        await again.Tick();
        Check(again.Board!.SideLight.Color == chosen && Math.Abs(again.Board.Brightness(true) - 0.3) < 1e-9 && board.Writes == writes, "the chosen colour comes back without writing anything");
        await again.Edit(b => b.WithBrightness(true, 1));
        Check(board.ReadLight(6).Color == chosen, "and undimming restores it");
        again.Dispose();
    }

    // Twinkle Tray's schedule
    {
        const string points = """[{"time":"07:00","brightness":0,"softwareDim":30},{"time":"07:30","brightness":80,"softwareDim":0},{"time":"21:00","brightness":70},{"time":"23:00","brightness":0,"softwareDim":30}]""";
        string Settings(string times, string rest = "") => $$"""{"adjustmentTimes":{{times}},"adjustmentTimeAnimate":true,"adjustmentTimeSpeed":"linear"{{rest}}}""";
        DateTime Time(int hour, int minute = 0) => new(2026, 6, 21, hour, minute, 0, DateTimeKind.Local);
        bool Near(double? value, double wanted, double within = 1e-6) => value is double v && Math.Abs(v - wanted) < within;
        BrightnessSchedule linear = BrightnessSchedule.Parse(Settings(points));
        Check(linear.Active && Near(linear.At(Time(7, 30)), 80) && Near(linear.At(Time(22)), 20) && Near(linear.At(Time(7, 15)), 25), "the schedule fades between its points");
        Check(Near(linear.At(Time(23, 30)), -30) && Near(linear.At(Time(3)), -30), "and carries on past midnight");
        BrightnessSchedule stepped = BrightnessSchedule.Parse($$"""{"adjustmentTimes":{{points}},"adjustmentTimeAnimate":true,"adjustmentTimeSpeed":"normal"}""");
        Check(Near(stepped.At(Time(22)), 70) && Near(stepped.At(Time(3)), -30), "other speeds hold each point until the next");
        Check(!BrightnessSchedule.Parse(Settings(points, ",\"adjustmentTimesActive\":false")).Active && !BrightnessSchedule.Parse("{}").Active, "a paused or missing schedule isn't active");
        Check(Near(BrightnessSchedule.Parse(Settings("""[{"time":"12:00","brightness":40}]""")).At(Time(5)), 40), "one point applies all day");
        Check(BrightnessSchedule.Parse(Settings("""[{"time":"soon","brightness":40},{"time":null},7]""")).At(Time(5)) is null, "damaged points are skipped");

        // Sun times against SunCalc's own published test values, for 2013-03-05 at 50.5 N, 30.5 E.
        DateTime day = new DateTime(2013, 3, 5, 0, 0, 0, DateTimeKind.Utc).ToLocalTime();
        bool SunAt(string name, int offset, DateTime utc)
        {
            string times = $$"""[{"useSunCalc":true,"sunCalc":"{{name}}","sunCalcOffsetMinutes":{{offset}},"brightness":100},{"useSunCalc":true,"sunCalc":"{{name}}","sunCalcOffsetMinutes":{{offset - 1}},"brightness":0}]""";
            BrightnessSchedule sun = BrightnessSchedule.Parse($$"""{"adjustmentTimes":{{times}},"adjustmentTimeLatitude":50.5,"adjustmentTimeLongitude":30.5}""");
            DateTime local = day.Date + utc.ToLocalTime().TimeOfDay;
            // The formulas depend a little on the time of day they are asked at, and by time zone that can be the day before, so allow three minutes either side.
            return Enumerable.Range(-3, 7).Any(m => Near(sun.At(local.AddMinutes(offset + m)), 100) && Near(sun.At(local.AddMinutes(offset + m - 1)), 0));
        }
        Check(SunAt("sunrise", 0, new(2013, 3, 5, 4, 34, 0, DateTimeKind.Utc)) && SunAt("sunset", 0, new(2013, 3, 5, 15, 46, 0, DateTimeKind.Utc))
            && SunAt("solarNoon", 0, new(2013, 3, 5, 10, 10, 0, DateTimeKind.Utc)) && SunAt("dusk", 30, new(2013, 3, 5, 16, 19, 0, DateTimeKind.Utc)), "sun times and offsets");
        Check(BrightnessSchedule.Parse("""{"adjustmentTimes":[{"useSunCalc":true,"sunCalc":"sunset","brightness":5}],"adjustmentTimeLatitude":80}""").At(Time(12)) is null, "no sunset in a polar summer");

        string folder = Path.Combine(data, "schedule"), file = Path.Combine(folder, "twinkle.json");
        (KeyboardService service, DemoKeyboard board, List<string> notices) = await Connected("schedule");
        await service.Edit(b => (b with { MainLight = new Light(1, 0, new Rgb(200, 100, 0), 20, 2), SideLight = new Light(3, 0, new Rgb(0, 160, 255), 4, 1) }).WithBrightness(false, 10));
        AppSettings settings = new(folder);
        DateTime now = Time(12);
        ScheduledBrightness schedule = new(service, settings, file, () => now);
        File.WriteAllText(file, Settings("""[{"time":"07:00","brightness":50},{"time":"22:00","brightness":0,"softwareDim":30}]""").Replace("linear", "normal"));
        int writes = board.Writes;
        await schedule.Check();
        Check(board.Writes == writes, "nothing happens unless it is on");
        settings.Edit(o => o with { FollowTwinkleTray = true });
        await schedule.Check();
        Check(board.ReadLight(HeroKeyboard.MainLight).Brightness == 5 && board.ReadLight(HeroKeyboard.SideLight).Brightness == 2, "the schedule dims both lights");
        Check(service.Board!.Brightness(false) == 10 && service.Profiles.Active!.Settings.Brightness(false) == 10, "and leaves the chosen brightness alone");
        writes = board.Writes;
        await schedule.Check();
        Check(board.Writes == writes, "an unchanged level writes nothing");
        now = Time(23);
        await schedule.Check();
        Check(board.ReadLight(HeroKeyboard.MainLight) is { Brightness: 1, Color: { R: 200 } }, "at night the minimum is kept");
        await service.Edit(b => b.WithBrightness(false, 20));
        Check(board.ReadLight(HeroKeyboard.MainLight).Brightness == 2, "edits are dimmed too");
        now = Time(12);
        await schedule.Check();
        await service.Undo();
        Check(service.Board!.Brightness(false) == 10 && board.ReadLight(HeroKeyboard.MainLight).Brightness == 5, "undo keeps to the level of the moment, and the schedule takes no undo step");
        await service.SelectOnboard(1);
        writes = board.Writes;
        await schedule.Check();
        Check(board.Writes == writes && service.Board!.Dimming == 1, "on-board memory isn't dimmed");
        await service.SelectProfile(service.Profiles.Active!.Id);
        Check(board.ReadLight(HeroKeyboard.MainLight).Brightness == 5, "coming back is dimmed at once");
        service.Dispose();

        KeyboardService again = new(() => board, folder);
        ScheduledBrightness resumed = new(again, settings, file, () => now);
        writes = board.Writes;
        await resumed.Check();
        await again.Tick();
        Check(board.Writes == writes && again.Board!.Brightness(false) == 10, "a restart neither flashes nor mistakes the dimmed light for the chosen one");
        File.WriteAllText(file, "{ half");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        await resumed.Check();
        Check(board.Writes == writes, "a file being saved doesn't disturb it");
        File.WriteAllText(file, Settings(points, ",\"adjustmentTimesActive\":false"));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(2));
        await resumed.Check();
        Check(board.ReadLight(HeroKeyboard.MainLight).Brightness == 10 && notices.Count == 0, "pausing it in Twinkle Tray brings the full brightness back");
        again.Dispose();
    }

    // Service: edit, undo, redo
    {
        (KeyboardService service, DemoKeyboard board, List<string> notices) = await Connected("edit");
        Check(service.State == ConnectionState.Connected && service.PollingHz == 1000, "connects");
        Check(await service.Edit(b => b.WithActuation([30], 0.5)) && board.ReadActuation([30])[30].Distance == 50, "edit reaches the keyboard");
        Check(board.Writes == 1, "only the difference is written");
        Check(await service.Edit(b => b) && board.Writes == 1, "no change writes nothing");
        await Task.WhenAll(service.Edit(b => b.WithActuation([31], 0.6)), service.Edit(b => b.WithActuation([32], 0.7)));
        Check(board.ReadActuation([31, 32]) is var two && two[31].Distance == 60 && two[32].Distance == 70, "quick edits build on each other");
        await service.Undo(); await service.Undo(); await service.Undo(); await service.Undo();
        Check(board.ReadActuation([30])[30].Distance == 100 && service.Board!.Actuation[30].Distance == 100, "undo restores the keyboard");
        Check(!await service.Undo() && notices.Contains("Nothing to undo"), "undo stops at the start");
        await service.Redo();
        Check(board.ReadActuation([30])[30].Distance == 50, "redo");
        await service.Edit(b => b.WithActuation([30], 0.5));
        Check(await service.Undo() && board.ReadActuation([30])[30].Distance == 100, "choosing the value a key already has doesn't use up an undo");
    }
    // Service: on-board memory
    {
        (KeyboardService service, DemoKeyboard board, List<string> notices) = await Connected("onboard");
        Check(service.Profiles is { HomeSlot: 0, Active: { Name: "Default", IsDefault: true } } && board.Writes == 0, "the first connection makes a default profile of what the keyboard has, and changes nothing");
        Check(service.OnboardSlots.SequenceEqual([1, 2]) && !service.OnBoard, "the other slots are on-board memory");
        await service.Edit(b => b.WithActuation([30], 0.5));
        await service.SelectOnboard(1);
        Check(service.OnBoard && service.ProfileName == "Profile 2" && service.Board!.Actuation[30].Distance == 100, "on-board profiles are separate");
        Check(!await service.Undo(), "undo doesn't cross profiles");
        await service.Edit(b => b.WithActuation([31], 0.4));
        Check(service.Profiles.Active!.Settings.Actuation[31].Distance == 100, "editing an on-board profile leaves the app's alone");
        board.WriteProfile(2); // As if switched with Fn.
        int writes = board.Writes;
        Check(!await service.Edit(b => b.WithActuation([30], 0.7)) && board.Writes == writes && service.Slot == 2, "never writes into a profile the user didn't see");
        await service.SelectProfile(service.Profiles.Active!.Id);
        Check(!service.OnBoard && board.ReadProfile() == 0 && service.Board!.Actuation[30].Distance == 50, "back to the app's profile");
        board.WriteProfile(1);
        await service.Tick();
        Check(service.OnBoard && service.Board!.Actuation[31].Distance == 40, "notices a switch made with Fn");
        Check(await service.CopyOnboard(1, service.Profiles.Active!.Id) && service.OnBoard && service.Profiles.Active!.Settings.Actuation[31].Distance == 40, "copy an on-board profile");
        await service.SelectProfile(service.Profiles.Active!.Id);
        Check(await service.CopyOnboard(2, service.Profiles.Active!.Id) && board.ReadProfile() == 0 && board.ReadActuation([31])[31].Distance == 100, "copying a slot that isn't active comes back");
        Check(await service.Undo() && board.ReadActuation([31])[31].Distance == 40 && service.Profiles.Active!.Settings.Actuation[31].Distance == 40, "copying can be undone");
        service.Dispose();
        DemoKeyboard other = new();
        other.WriteProfile(1);
        KeyboardService again = new(() => other, Path.Combine(data, "onboard"));
        await again.Tick();
        Check(again.OnBoard && other.Writes == 0, "connecting leaves an on-board profile in use");
    }
    // Service: key depth
    {
        (KeyboardService service, DemoKeyboard board, List<string> notices) = await Connected("depth");
        Check((await service.ReadDepth()).Count == 0, "no depth without calibration");
        board.Depths = new() { [72] = 0.5 };
        service.RestartDepth();
        IReadOnlyDictionary<int, double> depths = await service.ReadDepth();
        Check(depths.Count == 84 && depths[72] == 0.5 && depths[30] == 0, "reads every key's depth, Fn included");
        Check(board.Writes == 0, "reading depth changes nothing");
        board.Unplugged = true;
        Check((await service.ReadDepth()).Count == 0 && service.State == ConnectionState.Disconnected && notices.Count == 0, "unplugging while reading depth just disconnects");
        board.Unplugged = false;
        await service.Tick();
        Check((await service.ReadDepth()).Count == 84, "depth comes back after reconnecting");
    }
    // Service: gamepad
    {
        (KeyboardService service, DemoKeyboard board, _) = await Connected("gamepad");
        board.Depths = new() { [30] = 1 };
        FakePad pad = new();
        int blockers = 0;
        Func<uint, bool>? blocks = null;
        IDisposable Block(Func<uint, bool> which) { blocks = which; Interlocked.Increment(ref blockers); return new Undo(() => Interlocked.Decrement(ref blockers)); }
        async Task<bool> Soon(Func<bool> done) { for (int i = 0; i < 300 && !done(); i++) await Task.Delay(10); return done(); }
        using GamepadService gamepad = new(service, () => pad, Block);
        gamepad.Switch(true);
        Check(await Soon(() => pad.Last.LeftY == 32767) && gamepad.Status == PadStatus.Running, "key depth reaches the controller");
        gamepad.Edit(m => m with { Keys = GamepadMap.Driving });
        Check(await Soon(() => pad.Last == new PadState(0, 0, 0, 0, 0, 255, 0)), "assignments change while it is on");
        board.Unplugged = true;
        Check(await Soon(() => pad.Last == default && gamepad.Status == PadStatus.WaitingForKeyboard), "unplugging the keyboard lets everything go");
        board.Unplugged = false;
        Check(await Soon(() => pad.Last.RightTrigger == 255), "and it carries on afterwards");
        Check(blockers == 0, "keys keep typing unless asked otherwise");
        gamepad.Edit(m => m with { BlockKeys = true });
        Check(await Soon(() => Volatile.Read(ref blockers) == 1) && blocks!(0x1A) && !blocks(0x08), "the assigned keys stop typing");
        gamepad.NeverBlock = new HashSet<uint> { 0x1A };
        Check(!blocks!(0x1A) && blocks(0x04), "except those in the shortcut");
        board.Unplugged = true;
        Check(await Soon(() => Volatile.Read(ref blockers) == 0), "keys type again without the keyboard's depth");
        board.Unplugged = false;
        Check(await Soon(() => Volatile.Read(ref blockers) == 1), "and stop again when it is back");

        string main = service.Profiles.Active!.Id;
        AppProfile game = service.AddProfile("Game", "game.exe")!;
        Check(game.Gamepad == gamepad.Map, "a new profile starts with the gamepad settings in use");
        await service.SelectProfile(game.Id);
        gamepad.Edit(m => m.With([70], PadInput.A));
        Check(gamepad.On && !pad.Disposed && !service.Profiles.Find(main)!.Gamepad.Keys.ContainsKey(70), "each profile has its own assignments, and switching keeps the controller plugged in");
        await service.SelectProfile(main);
        Check(!gamepad.Map.Keys.ContainsKey(70), "switching profile switches the assignments");
        gamepad.Switch(false);
        Check(await Soon(() => pad.Disposed) && !gamepad.On && gamepad.Status == PadStatus.Off, "switching off unplugs the controller");
        Check(await Soon(() => Volatile.Read(ref blockers) == 0), "and lets the keys type");
        pad.Disposed = false;
        await service.SelectProfile(game.Id);
        Check(await Soon(() => pad.Last.RightTrigger == 255) && gamepad.On, "a profile that uses the controller switches it on");
        await service.SelectProfile(main);
        Check(await Soon(() => pad.Disposed) && !gamepad.On, "and one that doesn't switches it off");
        await service.Copy(game.Id, main);
        Check(gamepad.Map.Keys.ContainsKey(70) && gamepad.On, "copying a profile copies its gamepad");
        gamepad.Switch(false);
        Check(board.Writes == 0, "the gamepad never writes to the keyboard");
        KeyboardService restarted = new(() => null, Path.Combine(data, "gamepad"));
        using GamepadService again = new(restarted, () => throw new DriverMissingException(), Block);
        Check(again.Map == gamepad.Map && again.Map.Keys[30] == PadInput.RightTrigger && restarted.Profiles.Find(game.Id)!.Gamepad.On, "assignments are remembered");
        again.Switch(true);
        Check(await Soon(() => again.Status == PadStatus.DriverMissing) && !again.On, "a missing driver is reported");
        KeyboardService late = new(() => new DemoKeyboard(), Path.Combine(data, "late"));
        using GamepadService early = new(late, () => new FakePad(), Block);
        early.Switch(true);
        Check(early.Error.Length > 0, "the controller needs a keyboard first");
        await late.Tick();
        Check(early.Error == "", "and stops saying so once there is one");
    }
    // Gamepad settings from before profiles had their own
    {
        (KeyboardService service, _, _) = await Connected("oldpad");
        service.AddProfile("Game", "game.exe");
        service.Dispose();
        string folder = Path.Combine(data, "oldpad"), file = Path.Combine(folder, "profiles.json");
        System.Text.Json.Nodes.JsonNode saved = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        foreach (System.Text.Json.Nodes.JsonNode? profile in saved["Profiles"]!.AsArray()) profile!.AsObject().Remove("Gamepad");
        File.WriteAllText(file, saved.ToJsonString());
        File.WriteAllText(Path.Combine(folder, "gamepad.json"), """{"Keys":{"30":"RightTrigger"},"Start":0.1,"Full":0.9,"Curve":1.5,"ButtonPoint":0.3,"IsValid":true}""");
        ProfileStore store = new(folder);
        Check(store.Profiles.Count == 2 && store.Profiles.All(p => p.Gamepad is { Curve: 1.5, On: false } pad && pad.Keys[30] == PadInput.RightTrigger), "the old shared gamepad settings go to every profile");
        File.Delete(Path.Combine(folder, "gamepad.json"));
        Check(new ProfileStore(folder).Profiles.All(p => p.Gamepad == new GamepadMap()), "or the defaults without any");
    }
    // Service: automatic profile switching
    {
        (KeyboardService service, DemoKeyboard board, _) = await Connected("switching");
        string folder = Path.Combine(data, "switching");
        AppSettings settings = new(folder);
        string? front = "chrome";
        ProfileSwitcher switcher = new(service, settings, () => front);
        async Task<string> Now() { await switcher.Check(); await switcher.Check(); return service.ProfileName; }
        Check(await Now() == "Default", "nothing to switch without application profiles");
        AppProfile game = service.AddProfile("Game", @"C:\Games\Game.exe")!, second = service.AddProfile("Second", @"C:\Games\Second.exe")!;
        Check(service.AddProfile("Again", @"c:\games\GAME.EXE") == game && service.Profiles.Profiles.Count == 3, "an application is only added once");
        await service.SelectProfile(game.Id);
        await service.Edit(b => b.WithActuation([30], 0.5));
        Check(await Now() == "Default" && board.ReadActuation([30])[30].Distance == 100, "other applications use the default profile");
        front = "game";
        await switcher.Check();
        Check(service.ProfileName == "Default", "a window that only flashes by is ignored");
        await switcher.Check();
        Check(service.ProfileName == "Game" && board.ReadActuation([30])[30].Distance == 50 && board.ReadProfile() == 0, "the game's settings go on the keyboard, whatever the case of its name");
        await service.SelectProfile(second.Id);
        Check(await Now() == "Second", "a profile picked by hand stays while the same application is in front");
        front = null;
        Check(await Now() == "Second", "nothing changes while this app is in front");
        front = "chrome";
        Check(await Now() == "Default", "leaving the game switches back");
        settings.Edit(o => o with { AutoSwitch = false });
        front = "game";
        Check(await Now() == "Default", "nothing switches when it is off");
        settings.Edit(o => o with { AutoSwitch = true });
        await service.SelectOnboard(2);
        Check(await Now() == "Profile 3", "nothing switches while on-board memory is used");
        await service.SelectProfile(second.Id);
        board.Unplugged = true;
        await Now();
        board.Unplugged = false;
        await service.Tick();
        Check(await Now() == "Game" && board.ReadActuation([30])[30].Distance == 50, "a failed switch is tried again after reconnecting");
        Check(!settings.Options.RunAsAdmin, "running as administrator is off unless chosen");
        settings.Edit(o => o with { RunAsAdmin = true });
        Check(new AppSettings(folder).Options.RunAsAdmin, "running as administrator is remembered");
        File.WriteAllText(Path.Combine(folder, "settings.json"), "{ not json");
        Check(new AppSettings(folder).Options == new AppOptions() && Directory.GetFiles(folder, "settings.json.unreadable-*").Length == 1, "damaged settings are set aside");
    }
    // Merging
    {
        BoardState child = start.WithActuation([30], 0.5);
        BoardState parent = start.WithActuation([30, 31], 2).WithKey(1, [32], _ => 0x05).WithColor([33], new Rgb(1, 2, 3)) with { WinLock = !start.WinLock };
        BoardState merged = child.Merge(start, parent);
        Check(merged.Actuation[30].Distance == 50 && merged.Actuation[31].Distance == 200 && merged.Keymaps[1][32] == 0x05 && merged.Colors[33].B == 3, "a linked profile follows its parent but keeps its own changes");
        Check(merged.WinLock == start.WinLock && child.WithSettingsOf(parent).WinLock == start.WinLock, "keyboard-wide switches aren't copied");
        Check(merged.DifferencesFrom(parent) == (1, false) && parent.DifferencesFrom(parent) == default, "counts what is its own");
        BoardState own = start.WithAdvanced(43, AdvancedKey.ModTap(43, 0x04, 0x10000, 200));
        BoardState pair = start.WithAdvanced(43, AdvancedKey.SnapTap(43, 45, SnapTapMode.LastWins));
        BoardState split = own.Merge(start, pair);
        Check(split.Advanced[43].Type == AdvancedType.ModTap && split.Advanced[45] == AdvancedKey.None, "never inherits half a snap tap pair");
        split.Validate(start);
        Check(start.Merge(start, pair).Advanced[45].Type == AdvancedType.SnapTap && pair.Merge(pair, start).Advanced[43] == AdvancedKey.None, "whole pairs come and go together");
    }
    // Service: copying and linking
    {
        (KeyboardService service, DemoKeyboard board, List<string> notices) = await Connected("links");
        int On(int key) => board.ReadActuation([key])[key].Distance;
        ProfileStore store = service.Profiles;
        string main = store.Active!.Id;
        await service.Edit(b => b.WithActuation([30], 0.5));
        string child = service.AddProfile("Child", "child.exe")!.Id, grandchild = service.AddProfile("Grandchild", "grandchild.exe")!.Id;
        Check(store.Find(child)!.Settings.Actuation[30].Distance == 50 && store.Active!.Id == main, "a new profile starts with the settings in use");
        await service.ChangeProfiles(p => p.Link(child, main));
        await service.ChangeProfiles(p => p.Link(grandchild, child));
        Check(!store.CanLink(main, grandchild) && !store.CanLink(child, child) && store.CanLink(grandchild, main), "profiles can't inherit in a circle");
        await service.SelectProfile(child);
        await service.Edit(b => b.WithActuation([31], 0.7));
        await service.SelectProfile(main);
        await service.Edit(b => b.WithActuation([30, 31, 32], 1.5));
        Check(store.Find(child)!.Settings.Actuation is var c && c[30].Distance == 150 && c[31].Distance == 70 && store.Find(grandchild)!.Settings.Actuation is var g && g[31].Distance == 70 && g[32].Distance == 150,
            "changes reach linked profiles at once, except where they have their own");
        await service.SelectProfile(child);
        Check(On(30) == 150 && On(31) == 70, "and are on the keyboard when used");
        await service.ChangeProfiles(p => p.Update(main, p.Find(main)!.Settings.WithActuation([33], 2)));
        Check(On(33) == 200, "a parent changed in the background updates the profile in use");
        await service.ChangeProfiles(p => p.Update(child, p.Find(child)!.Settings.WithSettingsOf(p.Find(main)!.Settings)));
        Check(On(31) == 150 && await service.Undo() && On(31) == 70 && store.Active!.Settings.Actuation[31].Distance == 70, "resetting overrides can be undone");
        service.Dispose();

        KeyboardService again = new(() => board, Path.Combine(data, "links"));
        await again.Tick();
        store = again.Profiles;
        Check(store.Active!.Name == "Child" && store.Active.Parent == main && store.Find(grandchild)!.Parent == child, "profiles and links are remembered");
        await again.ChangeProfiles(p => p.Rename(child, "Renamed"));
        await again.ChangeProfiles(p => p.Remove(child));
        Check(store.Active!.Id == main && On(31) == 150 && store.Find(grandchild) is { Parent: null } orphan && orphan.Settings.Actuation[31].Distance == 70, "removing a profile goes back to the default, and its children keep their settings");
        await again.ChangeProfiles(p => p.Remove(main));
        Check(store.Default is not null, "the default profile can't be removed");
        await again.Copy(grandchild, main);
        Check(On(31) == 70, "copy another profile");

        // A keyboard that refuses the change must not cause an endless reconnect.
        await again.ChangeProfiles(p => p.Update(grandchild, p.Find(grandchild)!.Settings.WithActuation([40], 3)));
        again.Notice += notices.Add;
        board.IgnoreWrites = true;
        await again.SelectProfile(grandchild);
        Check(again.State == ConnectionState.Connected && again.Board!.Actuation[40].Distance == 100 && notices.Last().Contains("could not take over"), "a refused profile is reported and shows the real values");
        board.IgnoreWrites = false;
        Check(store.Find(grandchild)!.Settings.Actuation[40].Distance == 300, "and the saved profile is kept");
        await again.Edit(b => b.WithActuation([41], 0.9));
        Check(store.Find(grandchild)!.Settings.Actuation is var refused && refused[40].Distance == 300 && refused[41].Distance == 90, "also when something else is edited afterwards");
        board.WriteProfile(1);
        await again.Tick();
        board.WriteProfile(0);
        await again.Tick();
        Check(On(40) == 300 && On(41) == 90, "a refused profile is tried again after using another slot");
        await again.ChangeProfiles(p => p.Update(grandchild, p.Find(grandchild)!.Settings.WithActuation([40], 1)));
        board.Unplugged = true;
        Check(!await again.CopyOnboard(1, main) && again.State == ConnectionState.Disconnected && !again.Busy, "unplugging while copying disconnects");
        await again.SelectProfile(main);
        board.Unplugged = false;
        await again.Tick();
        Check(store.Active!.Id == main && On(40) == 100, "a profile picked without the keyboard is used once it is back");
        again.Dispose();
        string file = Path.Combine(data, "links", "profiles.json");
        File.WriteAllText(file, "{\"HomeSlot\":0,\"ActiveId\":\"a\",\"Profiles\":[{\"Id\":\"a\",\"Name\":\"A\"}]}");
        Check(!new ProfileStore(Path.Combine(data, "links")).Ready && !File.Exists(file) && Directory.GetFiles(Path.Combine(data, "links"), "profiles.json.unreadable-*").Length == 1, "damaged profiles are set aside");
    }
    // Service: failures
    {
        (KeyboardService service, DemoKeyboard board, List<string> notices) = await Connected("failures");
        board.IgnoreWrites = true;
        Check(!await service.Edit(b => b.WithActuation([30], 0.5)) && notices.Last().Contains("did not keep"), "a write that didn't take is reported");
        Check(service.Board!.Actuation[30].Distance == 100, "and the real value is shown");
        board.IgnoreWrites = false;
        board.Unplugged = true;
        Check(!await service.Edit(b => b.WithActuation([30], 0.5)) && service.State == ConnectionState.Disconnected && service.Board is null, "unplugging mid-edit disconnects");
        board.Unplugged = false;
        await service.Tick();
        Check(service.State == ConnectionState.Connected, "reconnects");
        await service.Disconnect();
        await service.Tick();
        Check(service.State == ConnectionState.Disconnected, "stays disconnected when asked to");
    }
    // Window: clicking off a text box
    await FocusCheck.Run(Path.Combine(data, "focus"), Check);
}
finally { if (Directory.Exists(data)) Directory.Delete(data, true); }

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

sealed class Undo(Action action) : IDisposable { public void Dispose() => action(); }

sealed class FakePad : IGamepad
{
    private volatile object last = default(PadState);
    public PadState Last => (PadState)last;
    public volatile bool Disposed;
    public void Send(PadState state) => last = state;
    public void Dispose() => Disposed = true;
}
