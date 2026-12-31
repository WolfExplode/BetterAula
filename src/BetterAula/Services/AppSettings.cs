using System.Collections.Immutable;
using System.Text.Json;
using BetterAula.Input;

namespace BetterAula.Services;

/// <summary>The app's own settings, as opposed to the profiles.</summary>
internal sealed record AppOptions
{
    public bool AutoSwitch { get; init; } = true;
    public bool CloseToTray { get; init; } = true;
    public bool TrayHintShown { get; init; }
    /// <summary>Start elevated, so the window picker also reaches programs that run as administrator.</summary>
    public bool RunAsAdmin { get; init; }
    /// <summary>Switches the virtual controller on and off from any program.</summary>
    public Hotkey? GamepadHotkey { get; init; }
    /// <summary>Dim the lighting along with Twinkle Tray's schedule; see <see cref="ScheduledBrightness"/>.</summary>
    public bool FollowTwinkleTray { get; init; }
    /// <summary>The least the schedule dims to, from 0 to 1, as a share of the chosen brightness.</summary>
    public double ScheduleMinimum { get; init; } = 0.1;
    /// <summary>Programs that keys open; see <see cref="Launcher"/>.</summary>
    public ImmutableDictionary<uint, string> Programs { get; init; } = ImmutableDictionary<uint, string>.Empty;
}

/// <summary>Loads and saves <see cref="AppOptions"/>. For the UI thread.</summary>
internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string path;

    public event Action? Changed;
    public event Action<string>? Notice;
    public AppOptions Options { get; private set; } = new();

    public AppSettings(string dataFolder)
    {
        path = Path.Combine(dataFolder, "settings.json");
        try
        {
            if (!File.Exists(path)) return;
            Options = JsonSerializer.Deserialize<AppOptions>(File.ReadAllText(path), Json) ?? throw new JsonException("Empty");
        }
        catch (JsonException)
        {
            // Set it aside; the next save writes a new file.
            try { File.Move(path, $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}"); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Start with the defaults. */ }
    }

    public void Edit(Func<AppOptions, AppOptions> change)
    {
        AppOptions next = change(Options);
        if (next == Options) return;
        Options = next;
        try { SafeFile.Write(path, JsonSerializer.Serialize(next, Json)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Notice?.Invoke("Could not save the settings: " + error.Message); }
        Changed?.Invoke();
    }
}
