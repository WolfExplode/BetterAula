using System.Collections.Immutable;
using System.Diagnostics;
using BetterAula.Core;
using BetterAula.Device;

namespace BetterAula.Services;

internal enum ConnectionState { Disconnected, Connecting, Connected }

/// <summary>
/// Sits between the pages and the keyboard. All members are for the UI thread; keyboard I/O runs on worker threads, one job at a time.
/// </summary>
internal sealed class KeyboardService : IDisposable
{
    private readonly Func<IKeyboard?> open;
    private readonly SemaphoreSlim turn = new(1, 1);
    private readonly Stack<BoardState> undo = new(), redo = new();
    private IKeyboard? keyboard;
    private DepthMeter? meter;
    private bool depthFailed, syncFailed;
    private bool wanted = true, disposed;
    private double dimming = 1;

    public KeyboardService(Func<IKeyboard?> open, string dataFolder)
    {
        this.open = open;
        Profiles = new ProfileStore(dataFolder) { Notice = message => Notice?.Invoke(message) };
    }

    public event Action? Changed;
    public event Action<string>? Notice;

    public ConnectionState State { get; private set; }
    public string Detail { get; private set; } = "Looking for the keyboard…";
    /// <summary>What the keyboard holds, or null while it isn't connected.</summary>
    public BoardState? Board { get; private set; }
    /// <summary>The keyboard while it is connected and ready. Unlike the rest, safe to use from any thread, for reading only.</summary>
    public IKeyboard? Live => Board is null ? null : keyboard;
    /// <summary>The app's own profiles.</summary>
    public ProfileStore Profiles { get; }
    /// <summary>The keyboard's active slot, 0 to 2.</summary>
    public int Slot { get; private set; }
    /// <summary>The keyboard uses a profile from its own memory instead of one of the app's.</summary>
    public bool OnBoard => Board is not null && Slot != Profiles.HomeSlot;
    public IEnumerable<int> OnboardSlots => Board is null ? [] : Enumerable.Range(0, 3).Where(slot => slot != Profiles.HomeSlot);
    public string ProfileName => OnBoard ? $"Profile {Slot + 1}" : Profiles.Active?.Name ?? "";
    public string Firmware { get; private set; } = "";
    public int? PollingHz { get; private set; }
    public bool Busy { get; private set; }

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
            else if (await Task.Run(keyboard.ReadProfile) != Slot) await Load();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { Drop(error.Message); }
    });

    private async Task Load()
    {
        IKeyboard source = keyboard!;
        (BoardState board, int slot, byte polling) = await Task.Run(() =>
        {
            for (int attempt = 0; ; attempt++)
            {
                int before = source.ReadProfile();
                BoardState read = BoardState.Read(source);
                // Switched with Fn while reading: that would be a mix of two profiles.
                if (source.ReadProfile() == before) return (read, before, source.ReadSetting(HeroKeyboard.Polling));
                if (attempt == 5) throw new IOException("The keyboard keeps switching profile");
            }
        });
        if (!Profiles.Ready) Profiles.Start(slot, board);
        if (slot == Profiles.HomeSlot) board = await Sync(source, board);
        else syncFailed = false; // Coming back to the home slot is worth another try.
        undo.Clear();
        redo.Clear();
        Board = board;
        Slot = slot;
        Firmware = source.Firmware;
        PollingHz = polling < HeroKeyboard.PollingHz.Length ? HeroKeyboard.PollingHz[polling] : null;
        Describe();
    }

    private void Describe() => SetState(ConnectionState.Connected, $"{ProfileName} · firmware {Firmware}");

    private void Drop(string detail)
    {
        keyboard?.Dispose();
        keyboard = null;
        meter = null;
        depthFailed = syncFailed = false;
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

    // ── Profiles ──────────────────────────────────────────────────────────────

    /// <summary>Uses one of the app's profiles. Without a keyboard it takes effect on the next connection.</summary>
    public Task SelectProfile(string id) => InTurn(async () =>
    {
        if (Profiles.Find(id) is null || Profiles.Active?.Id == id && !OnBoard) return;
        syncFailed = false;
        Profiles.Activate(id);
        await UseHomeSlot(keepUndo: false);
    });

    /// <summary>Uses a profile from the keyboard's own memory. Edits then change that slot.</summary>
    public Task SelectOnboard(int slot) => InTurn(async () =>
    {
        if (keyboard is not IKeyboard target || slot == Slot) return;
        try
        {
            await Task.Run(() => target.WriteProfile(slot));
            await Load();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { Notice?.Invoke(error.Message); Drop(error.Message); }
    });

    /// <summary>Changes the app's profiles, then the keyboard if that affects the active one.</summary>
    public Task ChangeProfiles(Action<ProfileStore> change) => InTurn(async () =>
    {
        string? active = Profiles.Active?.Id;
        change(Profiles);
        if (Board is BoardState board && !OnBoard && Profiles.Active is AppProfile now && now.Settings.DifferencesFrom(board) != default)
        {
            syncFailed = false;
            await UseHomeSlot(keepUndo: now.Id == active);
        }
        else Changed?.Invoke();
    });

    /// <summary>Replaces a profile's settings with an independent copy of another profile's.</summary>
    public Task Copy(string from, string to) => ChangeProfiles(p => { if (p.Find(from) is AppProfile source) { p.Unlink(to); p.CopyFrom(to, source); } });

    /// <summary>The same, from the keyboard's own memory, which has no gamepad settings.</summary>
    public async Task<bool> CopyOnboard(int slot, string to)
    {
        if (await ReadOnboard(slot) is not BoardState settings) return false;
        await ChangeProfiles(p =>
        {
            if (p.Find(to) is not AppProfile target) return;
            p.Unlink(to);
            p.Update(to, target.Settings.WithSettingsOf(settings));
        });
        return true;
    }

    /// <summary>Adds a profile for an application, starting with the settings in use now.</summary>
    public AppProfile? AddProfile(string name, string app)
    {
        if ((OnBoard ? Board : Profiles.Active?.Settings) is not BoardState settings) { Notice?.Invoke("Connect the keyboard first"); return null; }
        AppProfile added = Profiles.Add(name, app, settings);
        Changed?.Invoke();
        return added;
    }

    /// <summary>Puts the active profile on the keyboard.</summary>
    private async Task UseHomeSlot(bool keepUndo)
    {
        if (keyboard is not IKeyboard source || Board is not BoardState board) { Changed?.Invoke(); return; }
        Busy = true;
        try
        {
            if (Slot == Profiles.HomeSlot && await Task.Run(source.ReadProfile) == Slot)
            {
                if (keepUndo) undo.Push(board); else undo.Clear();
                redo.Clear();
                Board = await Sync(source, board);
            }
            else
            {
                await Task.Run(() => source.WriteProfile(Profiles.HomeSlot));
                await Load();
            }
            Describe();
        }
        catch (Exception error) when (error is not OutOfMemoryException) { Notice?.Invoke(error.Message); Drop(error.Message); }
        finally { Busy = false; Changed?.Invoke(); }
    }

    /// <summary>Writes the active profile over what the home slot holds. Returns what the keyboard has afterwards.</summary>
    private async Task<BoardState> Sync(IKeyboard source, BoardState board)
    {
        if (syncFailed || Profiles.Active is not AppProfile active) return board;
        BoardState target = board.WithSettingsOf(active.Settings) with { Dimming = dimming };
        if (target.DifferencesFrom(board) == default && target.Dimming == board.Dimming) return board;
        int home = Profiles.HomeSlot;
        bool wasBusy = Busy;
        Busy = true;
        try
        {
            target.Validate(board);
            await Task.Run(() =>
            {
                if (source.ReadProfile() != home) throw new IOException("the keyboard switched profile");
                target.Write(source, board);
            });
            return target;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            syncFailed = true; // Until something changes, so a value the keyboard refuses isn't sent over and over.
            Notice?.Invoke($"The keyboard could not take over {active.Name}: {error.Message}");
            return await Task.Run(() => BoardState.Read(source));
        }
        finally { Busy = wasBusy; }
    }

    /// <summary>Reads a slot that isn't active. The keyboard only shows the active one, so this switches to it for a moment.</summary>
    private async Task<BoardState?> ReadOnboard(int slot)
    {
        BoardState? result = null;
        await InTurn(async () =>
        {
            if (keyboard is not IKeyboard source || Board is null) { Notice?.Invoke("Connect the keyboard first"); return; }
            if (slot == Slot) { result = Board; return; }
            int back = Slot;
            Busy = true;
            try
            {
                result = await Task.Run(() =>
                {
                    try
                    {
                        source.WriteProfile(slot);
                        BoardState other = BoardState.Read(source);
                        return source.ReadProfile() == slot ? other : throw new IOException("The keyboard switched profile. Try again.");
                    }
                    finally { source.WriteProfile(back); }
                });
            }
            catch (Exception error) when (error is not OutOfMemoryException) { Notice?.Invoke(error.Message); Drop(error.Message); }
            finally { Busy = false; Changed?.Invoke(); }
        });
        return result;
    }

    // ── Live key depth ────────────────────────────────────────────────────────

    /// <summary>Makes the next <see cref="ReadDepth"/> fetch the calibration again; the keyboard can adjust it by itself.</summary>
    public void RestartDepth() => meter = null;

    /// <summary>
    /// How far down each key is right now, from 0 to 1, without the keys that can't be measured. Doesn't wait for other work:
    /// the keyboard answers one request at a time, so this fits in between.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, double>> ReadDepth()
    {
        Dictionary<int, double> none = [];
        if (keyboard is not IKeyboard source || Board is null || depthFailed) return none;
        try
        {
            DepthMeter current = meter ?? await Task.Run(() => new DepthMeter(source.ReadSensorRanges(KeyLayout.Positions)));
            IReadOnlyDictionary<int, double> depths = await Task.Run(() => current.Update(source.ReadSensors(KeyLayout.Positions)));
            if (keyboard != source) return none;
            meter = current;
            return depths;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (keyboard != source) return none;
            depthFailed = true; // Until the next connection.
            await Tick(); // Disconnects if the keyboard is gone, which needs no message of its own.
            if (keyboard == source) Notice?.Invoke("Live key depth is off: " + error.Message);
            return none;
        }
    }

    // ── Changes ───────────────────────────────────────────────────────────────

    /// <summary>Changes the keyboard. <paramref name="edit"/> gets the current state, so quick edits in a row build on each other.</summary>
    public Task<bool> Edit(Func<BoardState, BoardState> edit) => Apply(edit, (before, after) =>
    {
        if (after.SameAs(before)) return; // Such as choosing the effect that is already on.
        undo.Push(before);
        redo.Clear();
    });

    /// <summary>
    /// Sends the lighting of the app's profiles at a share of its brightness, without changing the profiles. On-board memory is left
    /// alone, because there the keyboard's copy is the only one.
    /// </summary>
    public Task SetDimming(double level)
    {
        dimming = level; // Also without a keyboard, for the next connection.
        return Board is null || Board.Dimming == Wanted(Board) ? Task.CompletedTask : Apply(b => b, (_, _) => { }, quiet: true);
    }

    /// <summary>After a failed sync the board holds colours that are dimmed already.</summary>
    private double Wanted(BoardState board) => OnBoard || syncFailed ? board.Dimming : dimming;

    public Task<bool> Undo() => Step(undo, redo, "undo");
    public Task<bool> Redo() => Step(redo, undo, "redo");

    private async Task<bool> Step(Stack<BoardState> from, Stack<BoardState> to, string name)
    {
        if (from.Count == 0) { Notice?.Invoke($"Nothing to {name}"); return false; }
        return await Apply(current => from.Count > 0 ? from.Peek() : current, (before, _) => { if (from.Count > 0) { from.Pop(); to.Push(before); } });
    }

    private async Task<bool> Apply(Func<BoardState, BoardState> edit, Action<BoardState, BoardState> remember, bool quiet = false)
    {
        bool done = false;
        await InTurn(async () =>
        {
            if (keyboard is not IKeyboard target || Board is not BoardState current) { if (!quiet) Notice?.Invoke("Connect the keyboard first"); return; }
            Busy = true;
            try
            {
                BoardState wantedState = edit(current) with { Dimming = Wanted(current) };
                wantedState.Validate(current);
                int slot = Slot;
                // The profile may have been switched on the keyboard since the last check; never write one profile's settings into another.
                if (await Task.Run(target.ReadProfile) != slot)
                {
                    await Load();
                    if (!quiet) Notice?.Invoke("The keyboard switched profile, so nothing was changed. Try again.");
                    return;
                }
                await Task.Run(() => wantedState.Write(target, current));
                remember(current, wantedState);
                Board = wantedState;
                // Only what changed: after a failed sync the keyboard doesn't hold the profile's other settings.
                if (!OnBoard && Profiles.Active is AppProfile active) Profiles.Update(active.Id, wantedState.Merge(current, active.Settings));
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

    public void Dispose()
    {
        disposed = true;
        // Let a write in progress finish rather than cutting it off half way.
        bool free = turn.Wait(0);
        if (free || !Busy) keyboard?.Dispose();
        keyboard = null;
    }
}
