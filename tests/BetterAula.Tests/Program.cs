using System.IO;
using BetterAula.Core;
using BetterAula.Device;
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

    // Edits
    BoardState start = BoardState.Read(new DemoKeyboard());
    Check(start.WithActuation([30], 1.25).Actuation[30] == new Actuation(125, 1), "one key gets its own value");
    Check(start.WithActuation(KeyLayout.Positions, 1.25).Actuation[30] == new Actuation(125, 0), "all keys together are not marked custom");
    Check(start.WithActuation([30], 99).Actuation[30].Distance == 340 && start.WithActuation([30], 0).Actuation[30].Distance == 10, "actuation is limited to the travel");
    Check(start.WithRapidTrigger([30], true).RapidTrigger[30] == new RapidTrigger(1, 30, 30, 1), "Rapid Trigger never turns on with zero distances");
    Check(start.WithRapidTrigger([30], press: 0.1).RapidTrigger[30].Mode == 0, "distance change doesn't turn Rapid Trigger on");

    // Files
    BoardState edited = start.WithActuation([30], 0.5).WithKey(1, [43], _ => 0x00010600).WithColor([30], new Rgb(1, 2, 3)).WithDeadZones([5], true, 0.1);
    string json = edited.ToJson();
    BoardState loaded = BoardState.FromJson(json);
    Check(loaded.ToJson() == json && loaded.Actuation[30].Distance == 50 && loaded.Keymaps[1][43] == 0x00010600 && loaded.Colors[30] == new Rgb(1, 2, 3), "backup round trip");
    Check(Throws(() => (start with { Actuation = start.Actuation.Remove(30) }).Validate(start)), "missing key is rejected");
    Check(Throws(() => (start with { Actuation = start.Actuation.SetItem(30, new Actuation(5000, 0)) }).Validate(start)), "impossible distance is rejected");
    Check(Throws(() => (start with { MainLight = start.MainLight with { Mode = 200 } }).Validate(start)), "unknown effect is rejected");
    BoardState odd = start with { MainLight = start.MainLight with { Mode = 25 } };
    Check(!Throws(() => odd.WithActuation([30], 1.5).Validate(odd)), "an unexpected value already on the board doesn't block other edits");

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
        Check(service.Backups().Count(b => b.Automatic) == 1, "one automatic backup per profile");
        Check(BoardState.FromJson(File.ReadAllText(service.Backups()[0].Path)).Actuation[30].Distance == 100, "the backup holds the original settings");
    }
    // Service: profiles
    {
        (KeyboardService service, DemoKeyboard board, List<string> notices) = await Connected("profiles");
        await service.Edit(b => b.WithActuation([30], 0.5));
        await service.SelectProfile(1);
        Check(service.Profile == 1 && service.Board!.Actuation[30].Distance == 100, "profiles are separate");
        Check(!await service.Undo(), "undo doesn't cross profiles");
        board.WriteProfile(2); // As if switched with Fn.
        int writes = board.Writes;
        Check(!await service.Edit(b => b.WithActuation([30], 0.7)) && board.Writes == writes && service.Profile == 2, "never writes into a profile the user didn't see");
        board.WriteProfile(0);
        await service.Tick();
        Check(service.Profile == 0 && service.Board!.Actuation[30].Distance == 50, "notices a profile switch");
        KeyboardService.Backup original = service.Backups().Last();
        await service.Restore(original);
        Check(board.ReadActuation([30])[30].Distance == 100, "restore a backup");
        File.WriteAllText(original.Path, "{ not json");
        writes = board.Writes;
        await service.Restore(original);
        Check(board.Writes == writes && notices.Last().StartsWith("Could not read"), "damaged backup is refused");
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
}
finally { if (Directory.Exists(data)) Directory.Delete(data, true); }

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
