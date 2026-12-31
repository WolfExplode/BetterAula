using System.Text.Json;
using BetterAula.Core;

namespace BetterAula.Services;

/// <summary>
/// Dims the keyboard along with Twinkle Tray's schedule. It reads that app's settings file and never writes to it, so changes
/// made there are followed and it doesn't have to be running. For the UI thread.
/// </summary>
internal sealed class ScheduledBrightness(KeyboardService service, AppSettings settings, string? path = null, Func<DateTime>? clock = null)
{
    /// <summary>The keyboard stores every change, so a slow fade goes in steps of this size: 20 for a whole one.</summary>
    private const double Step = 0.05;
    private readonly string path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "twinkle-tray", "settings.json");
    private BrightnessSchedule? schedule;
    private DateTime readVersion;

    public event Action? Changed;
    /// <summary>What it is doing, for the Lighting page.</summary>
    public string Status { get; private set; } = "";

    /// <summary>Call every second or two, and before connecting so the keyboard doesn't start at full brightness.</summary>
    public async Task Check()
    {
        AppOptions options = settings.Options;
        double level = 1;
        string status = "";
        if (options.FollowTwinkleTray)
        {
            Read();
            if (schedule is null) status = "No Twinkle Tray schedule was found on this PC.";
            else if (!schedule.Active) status = "The schedule is empty or paused in Twinkle Tray, so the full brightness is used.";
            else if (schedule.At(clock?.Invoke() ?? DateTime.Now) is not double value) status = "Twinkle Tray's schedule has no usable times today.";
            else
            {
                level = Math.Clamp(Math.Max(Math.Round(value / 100 / Step) * Step, options.ScheduleMinimum), 0, 1);
                status = service.OnBoard ? "Paused while the keyboard uses its on-board memory." : $"Now {level:P0} of the brightness set above.";
            }
        }
        if (status != Status) { Status = status; Changed?.Invoke(); }
        await service.SetDimming(level);
    }

    private void Read()
    {
        try
        {
            if (!File.Exists(path)) { schedule = null; readVersion = default; return; }
            DateTime version = File.GetLastWriteTimeUtc(path);
            if (version == readVersion) return;
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new(stream);
            schedule = BrightnessSchedule.Parse(reader.ReadToEnd());
            readVersion = version;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { /* Twinkle Tray may be saving it. Keep the last one and try again. */ }
    }
}
