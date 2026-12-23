using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using BetterAula.Core;

namespace BetterAula.Input;

/// <summary>
/// Keeps chosen keys from reaching other programs. It has its own thread because Windows holds up every key press until the hook answers.
/// The hook can't tell keyboards apart, so the same keys on another keyboard are held back too.
/// </summary>
internal sealed class KeyBlocker : IDisposable
{
    private readonly Thread thread;
    private Dispatcher? dispatcher;

    /// <param name="blocks">Says whether to hold back a key map code. Called on the hook's thread.</param>
    public KeyBlocker(Func<uint, bool> blocks)
    {
        TaskCompletionSource ready = new();
        thread = new Thread(() =>
        {
            try
            {
                using KeyboardHook hook = new(press => Blocks(press, blocks) && !AppInFront());
                dispatcher = Dispatcher.CurrentDispatcher;
                ready.SetResult();
                Dispatcher.Run();
            }
            catch (Win32Exception error) { ready.TrySetException(error); }
        }) { IsBackground = true, Name = "Key blocker", Priority = ThreadPriority.Highest };
        thread.Start();
        ready.Task.GetAwaiter().GetResult();
    }

    /// <summary>Releases always go through, so a key held while blocking starts can't get stuck down.</summary>
    internal static bool Blocks(KeyPress press, Func<uint, bool> blocks)
    {
        // Windows marks right Shift and Num Lock as extended here, unlike in raw input. Other unknown extended codes are media keys,
        // which share their scan codes with letters.
        bool extended = press.Extended && press.Scan is not (0x36 or 0x45);
        return press.Down && ScanCodes.ToKeyCode(press.Scan, extended) is uint code && blocks(code);
    }

    /// <summary>BetterAula itself still gets the keys, to show them and to type names.</summary>
    private static bool AppInFront()
    {
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out uint id);
        return id == Environment.ProcessId;
    }

    public void Dispose()
    {
        dispatcher?.InvokeShutdown();
        thread.Join(1000);
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
