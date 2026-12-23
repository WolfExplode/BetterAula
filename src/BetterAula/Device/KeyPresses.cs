using System.ComponentModel;
using System.Runtime.InteropServices;
using BetterAula.Core;

namespace BetterAula.Device;

/// <summary>
/// Which keys are held, from Windows' raw input for one window. Windows only delivers it while that window is in front, so typing
/// in other programs is never seen. Other keyboards are ignored unless <paramref name="anyKeyboard"/> is set.
/// </summary>
internal sealed class KeyPresses(bool anyKeyboard)
{
    private const uint KeyboardType = 1;
    private readonly HashSet<uint> held = [];
    private readonly Dictionary<nint, bool> devices = [];

    /// <summary>Held keys as key map codes.</summary>
    public IReadOnlySet<uint> Held => held;

    public void Register(nint window)
    {
        RawDevice[] device = [new() { UsagePage = 1, Usage = 6, Window = window }];
        if (!RegisterRawInputDevices(device, 1, Marshal.SizeOf<RawDevice>())) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not watch key presses");
    }

    /// <summary>Handles a WM_INPUT message; true when a key went down or up.</summary>
    public bool Read(nint rawInput)
    {
        int headerSize = Marshal.SizeOf<Header>();
        int size = Marshal.SizeOf<KeyboardInput>();
        // Other device types can need more room; those calls fail and are ignored.
        if (GetRawInputData(rawInput, 0x10000003, out KeyboardInput input, ref size, headerSize) <= 0 || input.Header.Type != KeyboardType || !IsOurs(input.Header.Device)) return false;
        return Update(input.MakeCode, input.Flags);
    }

    /// <summary>Flags: 1 key up, 2 extended (E0), 4 the Pause key's own prefix (E1).</summary>
    internal bool Update(int scan, int flags)
    {
        if ((flags & 4) != 0 || ScanCodes.ToKeyCode(scan, (flags & 2) != 0) is not uint code) return false;
        return (flags & 1) != 0 ? held.Remove(code) : held.Add(code);
    }

    /// <summary>Forgets held keys. Needed when the window loses focus, because their release won't be reported.</summary>
    public bool Clear()
    {
        bool any = held.Count > 0;
        held.Clear();
        return any;
    }

    private bool IsOurs(nint device)
    {
        if (anyKeyboard) return true;
        if (devices.TryGetValue(device, out bool ours)) return ours;
        char[] name = new char[512];
        int length = name.Length;
        int copied = GetRawInputDeviceInfo(device, 0x20000007, name, ref length); // RIDI_DEVICENAME
        return devices[device] = copied > 0 && new string(name, 0, copied)
            .Contains($"VID_{HeroKeyboard.VendorId:X4}&PID_{HeroKeyboard.ProductId:X4}", StringComparison.OrdinalIgnoreCase);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RawDevice { public ushort UsagePage, Usage; public uint Flags; public nint Window; }
    [StructLayout(LayoutKind.Sequential)] private struct Header { public uint Type, Size; public nint Device, WParam; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { public Header Header; public ushort MakeCode, Flags, Reserved, VKey; public uint Message, Extra; }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices([In] RawDevice[] devices, int count, int size);
    [DllImport("user32.dll")] private static extern int GetRawInputData(nint input, uint command, out KeyboardInput data, ref int size, int headerSize);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetRawInputDeviceInfo(nint device, uint command, [Out] char[] data, ref int size);
}
