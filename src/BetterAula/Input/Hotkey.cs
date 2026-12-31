using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Windows.Input;
using BetterAula.Core;

namespace BetterAula.Input;

/// <summary>A shortcut that works in every program.</summary>
internal readonly record struct Hotkey(ModifierKeys Modifiers, Key Key)
{
    public static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    /// <summary>Needs Ctrl, Alt or Win, or a function key: anything else would take away a key used for typing.</summary>
    [JsonIgnore] public bool IsUsable => Key != Key.None && !IsModifier(Key) && ((Modifiers & ~ModifierKeys.Shift) != 0 || Key is >= Key.F1 and <= Key.F24);

    [JsonIgnore] public string Name
    {
        get
        {
            string name = "";
            if (Modifiers.HasFlag(ModifierKeys.Control)) name += "Ctrl+";
            if (Modifiers.HasFlag(ModifierKeys.Shift)) name += "Shift+";
            if (Modifiers.HasFlag(ModifierKeys.Alt)) name += "Alt+";
            if (Modifiers.HasFlag(ModifierKeys.Windows)) name += "Win+";
            return name + (MainCode is uint code ? KeyCodes.Name(code) : Key.ToString());
        }
    }

    private uint? MainCode
    {
        get
        {
            uint scan = MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(Key), 4);
            return ScanCodes.ToKeyCode((int)(scan & 0xFF), scan >> 8 == 0xE0);
        }
    }

    /// <summary>The key map codes of every key that takes part in it, on either side of the keyboard.</summary>
    [JsonIgnore] public IReadOnlySet<uint> Codes
    {
        get
        {
            HashSet<uint> codes = [];
            if (MainCode is uint main) codes.Add(main);
            if (Modifiers.HasFlag(ModifierKeys.Control)) codes.UnionWith([0x10000, 0x100000]);
            if (Modifiers.HasFlag(ModifierKeys.Shift)) codes.UnionWith([0x20000, 0x200000]);
            if (Modifiers.HasFlag(ModifierKeys.Alt)) codes.UnionWith([0x40000, 0x400000]);
            if (Modifiers.HasFlag(ModifierKeys.Windows)) codes.UnionWith([0x80000, 0x800000]);
            return codes;
        }
    }

    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);
}

/// <summary>Has Windows send <see cref="Message"/> to a window when the shortcut is pressed. No hook, so other keys are never seen.</summary>
internal sealed class GlobalHotkey(nint window, int id = GlobalHotkey.DefaultId)
{
    public const int Message = 0x0312; // WM_HOTKEY
    /// <summary>Comes with the message, to tell shortcuts of one window apart.</summary>
    public const int DefaultId = 1;
    private Hotkey? current;

    /// <summary>Replaces the shortcut. False when another program already has it.</summary>
    public bool Set(Hotkey? hotkey)
    {
        if (hotkey == current) return true;
        if (current is not null) _ = UnregisterHotKey(window, id);
        current = hotkey;
        // Windows uses the same modifier bits as WPF. 0x4000: holding it down counts once.
        return hotkey is not Hotkey wanted || RegisterHotKey(window, id, (uint)wanted.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(wanted.Key));
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
