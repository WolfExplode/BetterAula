using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;
using BetterAula.Core;
using BetterAula.Input;

namespace BetterAula.Services;

/// <summary>
/// Opens programs from keys. The keyboard can only send key presses, so each program gets a shortcut nobody types by hand. The key map
/// stores that, and Windows tells the app when it is pressed. Programs are shared by all profiles. For the UI thread.
/// </summary>
internal sealed class Launcher : IDisposable
{
    private const int FirstId = 100;
    /// <summary>Ctrl+Shift+Alt with F1 to F12, then with 1 to 0.</summary>
    public static readonly IReadOnlyList<uint> Triggers =
        [.. Enumerable.Range(0x3A, 12).Concat(Enumerable.Range(0x1E, 10)).Select(key => KeyCodes.Combo(KeyCodes.Modifiers.Ctrl | KeyCodes.Modifiers.Shift | KeyCodes.Modifiers.Alt, (uint)key))];

    private readonly AppSettings settings;
    private readonly Action<string> start;
    private readonly Dictionary<uint, GlobalHotkey> held = [];
    private readonly HashSet<uint> refused = [];
    private nint? window;

    public event Action? Changed;
    public event Action<string>? Notice;

    public Launcher(AppSettings settings, Action<string>? start = null)
    {
        this.settings = settings;
        this.start = start ?? Start;
        settings.Changed += Update;
    }

    /// <summary>Paths by the code a key sends for them.</summary>
    public ImmutableDictionary<uint, string> Programs => settings.Options.Programs ?? ImmutableDictionary<uint, string>.Empty;

    public static string Name(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>Starts listening; Windows sends the shortcuts to this window as <see cref="GlobalHotkey.Message"/>.</summary>
    public void Attach(nint handle)
    {
        window = handle;
        Register();
    }

    private void Update()
    {
        Register();
        Changed?.Invoke();
    }

    private void Register()
    {
        if (window is null) return;
        foreach (uint code in held.Keys.Where(c => !Programs.ContainsKey(c)).ToList())
        {
            held[code].Set(null);
            held.Remove(code);
        }
        refused.IntersectWith(Programs.Keys);
        foreach ((uint code, string path) in Programs)
            if (Triggers.Contains(code) && !held.ContainsKey(code) && !Hold(code) && refused.Add(code))
                Notice?.Invoke($"Another program uses {KeyCodes.Name(code)}, so keys can't open {Name(path)}");
    }

    private bool Hold(uint code)
    {
        int index = Triggers.TakeWhile(t => t != code).Count();
        Key key = index < 12 ? Key.F1 + index : index == 21 ? Key.D0 : Key.D1 + (index - 12);
        GlobalHotkey hotkey = new(window!.Value, FirstId + index);
        if (!hotkey.Set(new Hotkey(ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt, key))) return false;
        held[code] = hotkey;
        return true;
    }

    /// <summary>The code that opens a program, setting one aside if it is new. Null when all are taken.</summary>
    /// <param name="used">Codes that keys send now. A program no key opens any more gives up its place when there is no other left.</param>
    public uint? Add(string path, IReadOnlySet<uint> used)
    {
        if (Programs.FirstOrDefault(p => string.Equals(p.Value, path, StringComparison.OrdinalIgnoreCase)) is { Key: not 0 } known) return known.Key;
        // Not a shortcut some key already sends for another purpose, nor one another program has.
        foreach (uint code in Triggers.Where(t => !Programs.ContainsKey(t) && !used.Contains(t)))
            if (window is null || Hold(code)) return Set(code);
        foreach (uint code in Triggers.Where(t => held.ContainsKey(t) && !used.Contains(t))) return Set(code);
        Notice?.Invoke($"Keys can open up to {Triggers.Count} programs. Remove one from the list first.");
        return null;

        uint Set(uint code)
        {
            settings.Edit(o => o with { Programs = Programs.SetItem(code, path) });
            return code;
        }
    }

    public void Remove(uint code) => settings.Edit(o => o with { Programs = Programs.Remove(code) });

    /// <summary>Handles a shortcut by the id Windows gives with it.</summary>
    public void Pressed(int id)
    {
        int index = id - FirstId;
        if (index < 0 || index >= Triggers.Count || !Programs.TryGetValue(Triggers[index], out string? path)) return;
        try { start(path); }
        catch (Exception error) when (error is Win32Exception or IOException or InvalidOperationException) { Notice?.Invoke($"Could not open {Name(path)}: {error.Message}"); }
    }

    private static void Start(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("the file is gone. Choose it again on the Key map page.");
        // Through Explorer, so the program doesn't become administrator just because BetterAula is.
        ProcessStartInfo info = Elevation.IsElevated
            ? new("explorer.exe", $"\"{path}\"") { UseShellExecute = true }
            : new(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" };
        Process.Start(info)?.Dispose();
    }

    public void Dispose()
    {
        settings.Changed -= Update;
        foreach (GlobalHotkey hotkey in held.Values) hotkey.Set(null);
        held.Clear();
    }
}
