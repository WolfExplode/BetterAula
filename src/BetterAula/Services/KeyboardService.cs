using System.Collections.Immutable;
using System.Diagnostics;
using BetterAula.Core;
using BetterAula.Device;

namespace BetterAula.Services;

internal enum ConnectionState { Disconnected, Connecting, Connected }

/// <summary>
/// Sits between the pages and the keyboard. All members are for the UI thread; keyboard I/O runs on worker threads, one job at a time.
/// </summary>
internal sealed class KeyboardService(Func<IKeyboard?> open, string dataFolder) : IDisposable
{
    private const int AutomaticBackupsKept = 30;
    private readonly SemaphoreSlim turn = new(1, 1);
    private readonly Stack<BoardState> undo = new(), redo = new();
    private readonly HashSet<int> backedUp = [];
    private IKeyboard? keyboard;
    private bool wanted = true, disposed;

    public event Action? Changed;
    public event Action<string>? Notice;

    public ConnectionState State { get; private set; }
    public string Detail { get; private set; } = "Looking for the keyboard…";
    /// <summary>What the keyboard holds, or null while it isn't connected.</summary>
    public BoardState? Board { get; private set; }
    public int Profile { get; private set; }
    public string Firmware { get; private set; } = "";
    public int? PollingHz { get; private set; }
    public bool Busy { get; private set; }
    public string BackupFolder => Path.Combine(dataFolder, "backups");

    // ── Connection ────────────────────────────────────────────────────────────

    public Task Connect() { wanted = true; return Tick(); }

    public Task Disconnect() => InTurn(() =>
    {
        wanted = false;
        Drop("Disconnected");
        return Task.CompletedTask;
    });

    /// <summary>Call every second or two: connects when the keyboard appears, and notices unplugging and profile switches made with Fn.</summary>
    public Task Tick() => turn.CurrentCount == 0 ? Task.CompletedTask : InTurn(async () =>
    {
        if (!wanted) return;
        try
        {
            if (keyboard is null)
            {
                IKeyboard? found = await Task.Run(open);
                if (found is null) { SetState(ConnectionState.Disconnected, "Plug the keyboard in with its USB cable"); return; }
                keyboard = found;
                SetState(ConnectionState.Connecting, "Reading settings…");
                await Load();
            }
            else if (await Task.Run(keyboard.ReadProfile) != Profile) await Load();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { Drop(error.Message); }
    });

    private async Task Load()
    {
        IKeyboard source = keyboard!;
        (BoardState board, int profile, byte polling) = await Task.Run(() =>
            (BoardState.Read(source), source.ReadProfile(), source.ReadSetting(HeroKeyboard.Polling)));
        undo.Clear();
        redo.Clear();
        Board = board;
        Profile = profile;
        Firmware = source.Firmware;
        PollingHz = polling < HeroKeyboard.PollingHz.Length ? HeroKeyboard.PollingHz[polling] : null;
        SetState(ConnectionState.Connected, $"Profile {profile + 1} · firmware {Firmware}");
    }

    private void Drop(string detail)
    {
        keyboard?.Dispose();
        keyboard = null;
        Board = null;
        SetState(ConnectionState.Disconnected, detail);
    }

    private void SetState(ConnectionState state, string detail)
    {
        if (State == state && Detail == detail && state == ConnectionState.Disconnected) return;
        State = state;
        Detail = detail;
        Changed?.Invoke();
    }

    private async Task InTurn(Func<Task> job)
    {
        await turn.WaitAsync();
        try { if (!disposed) await job(); }
        finally { turn.Release(); }
    }

    // ── Changes ───────────────────────────────────────────────────────────────

    /// <summary>Changes the keyboard. <paramref name="edit"/> gets the current state, so quick edits in a row build on each other.</summary>
    public Task<bool> Edit(Func<BoardState, BoardState> edit) => Apply(edit, () =>
    {
        undo.Push(Board!);
        redo.Clear();
    });

    public Task<bool> Undo() => Step(undo, redo, "undo");
    public Task<bool> Redo() => Step(redo, undo, "redo");

    private async Task<bool> Step(Stack<BoardState> from, Stack<BoardState> to, string name)
    {
        if (from.Count == 0) { Notice?.Invoke($"Nothing to {name}"); return false; }
        return await Apply(current => from.Count > 0 ? from.Peek() : current, () => { if (from.Count > 0) { from.Pop(); to.Push(Board!); } });
    }

    private async Task<bool> Apply(Func<BoardState, BoardState> edit, Action beforeCommit)
    {
        bool done = false;
        await InTurn(async () =>
        {
            if (keyboard is not IKeyboard target || Board is not BoardState current) { Notice?.Invoke("Connect the keyboard first"); return; }
            Busy = true;
            try
            {
                BoardState wantedState = edit(current);
                wantedState.Validate(current);
                int profile = Profile;
                // The profile may have been switched on the keyboard since the last check; never write one profile's settings into another.
                if (await Task.Run(target.ReadProfile) != profile)
                {
                    await Load();
                    Notice?.Invoke("The keyboard switched profile, so nothing was changed. Try again.");
                    return;
                }
                if (!backedUp.Contains(profile))
                {
                    SaveBackup("auto", current);
                    PruneAutomaticBackups();
                    backedUp.Add(profile);
                }
                await Task.Run(() => wantedState.Write(target, current));
                beforeCommit();
                Board = wantedState;
                done = true;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Notice?.Invoke(error.Message);
                // Part of the change may have been written, so show what the keyboard really holds.
                try { await Load(); }
                catch (Exception lost) when (lost is not OutOfMemoryException) { Drop(lost.Message); }
            }
            finally { Busy = false; Changed?.Invoke(); }
        });
        return done;
    }

    public Task SelectProfile(int slot) => InTurn(async () =>
    {
        if (keyboard is not IKeyboard target || slot == Profile) return;
        try
        {
            await Task.Run(() => target.WriteProfile(slot));
            await Load();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { Notice?.Invoke(error.Message); Drop(error.Message); }
    });

    // ── Backups ───────────────────────────────────────────────────────────────

    public sealed record Backup(string Path, string Name, DateTime Saved, bool Automatic);

    public IReadOnlyList<Backup> Backups() => !Directory.Exists(BackupFolder) ? [] :
        new DirectoryInfo(BackupFolder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new Backup(f.FullName, System.IO.Path.GetFileNameWithoutExtension(f.Name), f.LastWriteTime, f.Name.StartsWith("auto-", StringComparison.Ordinal))).ToList();

    public void BackUpNow()
    {
        if (Board is not BoardState board) { Notice?.Invoke("Connect the keyboard first"); return; }
        try { SaveBackup("manual", board); Notice?.Invoke("Backup saved"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Notice?.Invoke("Could not save the backup: " + error.Message); }
        Changed?.Invoke();
    }

    public async Task Restore(Backup backup)
    {
        BoardState saved;
        try { saved = BoardState.FromJson(await File.ReadAllTextAsync(backup.Path)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            Notice?.Invoke("Could not read that backup: " + error.Message);
            return;
        }
        if (await Edit(_ => saved)) Notice?.Invoke($"Restored to profile {Profile + 1}");
    }

    private void SaveBackup(string kind, BoardState board)
    {
        Directory.CreateDirectory(BackupFolder);
        string path = Path.Combine(BackupFolder, $"{kind}-profile{Profile + 1}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
        File.WriteAllText(path, board.ToJson());
    }

    private void PruneAutomaticBackups()
    {
        // Always keep the very first one of each profile: it is how the keyboard was before this app touched it.
        List<Backup> automatic = Backups().Where(b => b.Automatic).ToList();
        HashSet<string> firsts = automatic.GroupBy(b => b.Name[..13]).Select(g => g.Last().Path).ToHashSet();
        foreach (Backup old in automatic.Skip(AutomaticBackupsKept).Where(b => !firsts.Contains(b.Path)))
            try { File.Delete(old.Path); } catch (IOException error) { Debug.WriteLine(error); }
    }

    public void Dispose()
    {
        disposed = true;
        // Let a write in progress finish rather than cutting it off half way.
        bool free = turn.Wait(0);
        if (free || !Busy) keyboard?.Dispose();
        keyboard = null;
    }
}
