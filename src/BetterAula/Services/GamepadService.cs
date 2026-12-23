using System.Runtime.InteropServices;
using BetterAula.Core;
using BetterAula.Device;
using BetterAula.Input;
using Microsoft.Win32.SafeHandles;

namespace BetterAula.Services;

internal enum PadStatus { Off, Starting, Running, WaitingForKeyboard, DriverMissing, Failed }

/// <summary>
/// Turns key depth into a virtual controller while switched on, following the active profile's settings, also when the app isn't in front. Only the assigned keys are read.
/// It has its own thread, so a busy window doesn't delay the controller. Public members are for the UI thread.
/// </summary>
internal sealed class GamepadService : IDisposable
{
    private sealed record Run(CancellationTokenSource Stop) { public Thread? Thread; }

    private readonly KeyboardService service;
    private readonly Func<IGamepad> connect;
    private readonly Func<Func<uint, bool>, IDisposable> block;
    private readonly object gate = new();
    private volatile GamepadMap map = new();
    private volatile IReadOnlySet<uint> neverBlock = new HashSet<uint>();
    private string? followed;
    private Run? run;

    /// <summary>May be raised on any thread.</summary>
    public event Action? Changed;

    public PadStatus Status { get; private set; }
    public string Error { get; private set; } = "";
    public bool On { get { lock (gate) return run is not null; } }
    public GamepadMap Map => map;
    /// <summary>Key map codes that are always let through, so the on/off shortcut keeps working.</summary>
    public IReadOnlySet<uint> NeverBlock { set => neverBlock = value; }

    /// <param name="block">Holds back the key map codes it is asked about, until disposed. Normally a <see cref="KeyBlocker"/>.</param>
    public GamepadService(KeyboardService service, Func<IGamepad> connect, Func<Func<uint, bool>, IDisposable> block)
    {
        this.service = service;
        this.connect = connect;
        this.block = block;
        service.Changed += Follow;
        Follow();
    }

    /// <summary>Takes over the active profile's settings when they or the profile changed.</summary>
    private void Follow()
    {
        if (service.Profiles.Active is not AppProfile active) return;
        bool switched = active.Id != followed, toggled = active.Gamepad.On != map.On;
        followed = active.Id;
        if (!switched && active.Gamepad == map) return;
        map = active.Gamepad;
        if (switched) lock (gate) Error = ""; // It was about the previous profile, or about having none.
        if (switched || toggled) { if (map.On) Start(); else Stop(); }
        Changed?.Invoke();
    }

    /// <summary>Changes the active profile. Takes effect at once, also while the controller is on.</summary>
    public void Edit(Func<GamepadMap, GamepadMap> change)
    {
        if (service.Profiles.Active is not AppProfile active) Error = "Connect the keyboard first.";
        else
        {
            GamepadMap next = change(active.Gamepad);
            if (!next.IsValid) return;
            Error = "";
            if (next != active.Gamepad) service.Profiles.Update(active.Id, gamepad: next);
            Follow();
        }
        Changed?.Invoke();
    }

    /// <summary>Switches the controller, and remembers it for the active profile.</summary>
    public void Switch(bool on)
    {
        Edit(m => m with { On = on });
        if (service.Profiles.Active is null) return;
        // Also when the profile already said so, such as when trying again after installing the driver.
        if (on) Start(); else Stop();
    }

    private void Start()
    {
        lock (gate)
        {
            if (run is not null) return;
            Run started = run = new Run(new CancellationTokenSource());
            Status = PadStatus.Starting;
            Error = "";
            started.Thread = new Thread(() => Work(started)) { IsBackground = true, Name = "Gamepad", Priority = ThreadPriority.AboveNormal };
            started.Thread.Start();
        }
        Changed?.Invoke();
    }

    private void Stop() => End(null, PadStatus.Off, "");

    /// <summary>Ends <paramref name="which"/>, or whatever is running. A run that was already replaced can't end its successor.</summary>
    private void End(Run? which, PadStatus status, string error)
    {
        lock (gate)
        {
            if (run is null || which is not null && run != which) return;
            run.Stop.Cancel();
            run = null;
            Status = status;
            Error = error;
        }
        Changed?.Invoke();
    }

    private void Report(Run which, PadStatus status)
    {
        lock (gate)
        {
            if (run != which || Status == status) return;
            Status = status;
        }
        Changed?.Invoke();
    }

    private void Work(Run mine)
    {
        IDisposable? blocker = null;
        try
        {
            IReadOnlySet<uint> blocked = new HashSet<uint>();
            (GamepadMap?, BoardState?) blockedFor = default;
            bool cantBlock = false;
            using IGamepad pad = connect();
            using Pause pause = new();
            pad.Send(default);
            PadState last = default;
            IKeyboard? source = null;
            DepthMeter? meter = null;
            while (!mine.Stop.IsCancellationRequested)
            {
                GamepadMap current = map;
                PadState next = default; // Without a keyboard everything is let go.
                bool reading = false;
                try
                {
                    if (service.Live is IKeyboard live)
                    {
                        if (live != source || meter is null) meter = new DepthMeter(live.ReadSensorRanges(KeyLayout.Positions));
                        source = live;
                        next = current.Compute(meter.Update(live.ReadSensors(current.Keys.Keys)));
                        reading = true;
                    }
                }
                catch (Exception error) when (error is not OutOfMemoryException) { source = null; } // KeyboardService notices unplugging and reconnects.
                if (next != last) pad.Send(next);
                last = next;
                Report(mine, reading ? PadStatus.Running : PadStatus.WaitingForKeyboard);
                BoardState? board = service.Board;
                bool blocking = reading && current.BlockKeys && board is not null && !cantBlock;
                if (blocking && blockedFor != (current, board))
                {
                    Volatile.Write(ref blocked, current.TypedCodes(board!));
                    blockedFor = (current, board);
                }
                if (blocking && blocker is null)
                {
                    try { blocker = block(code => Volatile.Read(ref blocked).Contains(code) && !neverBlock.Contains(code)); }
                    catch (System.ComponentModel.Win32Exception error)
                    {
                        cantBlock = true;
                        lock (gate) if (run == mine) Error = "The controller is on, but its keys still type: " + error.Message;
                        Changed?.Invoke();
                    }
                }
                else if (!blocking && blocker is not null) { blocker.Dispose(); blocker = null; }
                // The short rest lets the rest of the app reach the keyboard too.
                if (reading) pause.For(1);
                else mine.Stop.Token.WaitHandle.WaitOne(200);
            }
        }
        catch (DriverMissingException) { End(mine, PadStatus.DriverMissing, ""); }
        catch (Exception error) when (error is not OutOfMemoryException) { End(mine, PadStatus.Failed, "The virtual controller stopped: " + error.Message); }
        finally { blocker?.Dispose(); }
    }

    public void Dispose()
    {
        service.Changed -= Follow;
        Thread? thread;
        lock (gate) thread = run?.Thread;
        Stop();
        thread?.Join(2000); // Lets it unplug the controller.
    }

    /// <summary>Waits a millisecond or so. Thread.Sleep would often take fifteen.</summary>
    private sealed class Pause : IDisposable
    {
        private sealed class TimerHandle : WaitHandle { public TimerHandle(nint handle) => SafeWaitHandle = new SafeWaitHandle(handle, true); }
        private readonly TimerHandle? timer;

        public Pause()
        {
            nint handle = CreateWaitableTimerEx(0, null, 2, 0x1F0003); // High resolution, Windows 10 1803 and later.
            if (handle != 0) timer = new TimerHandle(handle);
        }

        public void For(int milliseconds)
        {
            long due = -10_000L * milliseconds;
            if (timer is not null && SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, 0, 0, false)) timer.WaitOne();
            else Thread.Sleep(milliseconds);
        }

        public void Dispose() => timer?.Dispose();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWaitableTimerEx(nint security, string? name, uint flags, uint access);
        [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, nint routine, nint argument, bool resume);
    }
}
