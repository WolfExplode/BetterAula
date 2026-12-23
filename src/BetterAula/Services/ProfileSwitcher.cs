using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BetterAula.Services;

/// <summary>
/// Uses the profile that belongs to the application in front. It acts only when that changes, so a profile picked by hand stays until
/// then, and not at all while the keyboard uses its on-board memory. <paramref name="foreground"/> gives the program's name without .exe, or null to leave things be.
/// </summary>
internal sealed class ProfileSwitcher(KeyboardService service, AppSettings settings, Func<string?> foreground)
{
    private string? seen, applied;
    private bool checking;

    /// <summary>Call a few times a second.</summary>
    public async Task Check()
    {
        ProfileStore profiles = service.Profiles;
        if (!settings.Options.AutoSwitch || service.OnBoard || profiles.Profiles.All(p => p.IsDefault)) { applied = seen = null; return; }
        if (checking || service.State != ConnectionState.Connected || foreground() is not string name || profiles.Match(name) is not AppProfile wanted) return;
        // Seen twice in a row, so passing through another window with Alt+Tab doesn't switch back and forth.
        bool settled = seen == wanted.Id;
        seen = wanted.Id;
        if (!settled || wanted.Id == applied) return;
        checking = true;
        try
        {
            await service.SelectProfile(wanted.Id);
            if (service.State == ConnectionState.Connected && !service.OnBoard && profiles.Active?.Id == wanted.Id) applied = wanted.Id;
        }
        finally { checking = false; }
    }

    /// <summary>The program in front. Null while it is this app, so its profile can be edited, or when Windows won't say.</summary>
    public static string? ForegroundProgram()
    {
        nint window = GetForegroundWindow();
        if (window == 0) return null;
        _ = GetWindowThreadProcessId(window, out uint id);
        if (id == 0 || id == Environment.ProcessId) return null;
        try { using Process process = Process.GetProcessById((int)id); return process.ProcessName; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
