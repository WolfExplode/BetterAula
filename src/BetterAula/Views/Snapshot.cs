using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterAula.Core;
using BetterAula.Device;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>Renders every page to PNG off screen, using a simulated keyboard.</summary>
internal static class Snapshot
{
    public static async void Run(string folder, bool small)
    {
        Directory.CreateDirectory(folder);
        bool present = false;
        KeyboardService service = new(() => present ? new DemoKeyboard() : null, Path.Combine(folder, "data"));
        GamepadService gamepad = new(service, () => throw new DriverMissingException(), _ => throw new InvalidOperationException());
        AppSettings settings = new(Path.Combine(folder, "data"));
        string twinkle = Path.Combine(folder, "data", "twinkle.json");
        ScheduledBrightness schedule = new(service, settings, twinkle);
        MainWindow window = new(service, gamepad, settings, new ProfileSwitcher(service, settings, () => null), schedule: schedule)
        {
            Width = small ? 1040 : 1320, Height = small ? 680 : 840, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false
        };
        Application.Current.MainWindow = window;
        window.Show();
        async Task Shot(string name)
        {
            for (int i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(80);
            Save((FrameworkElement)window.Content, Path.Combine(folder, name + (small ? "-small" : "") + ".png"));
        }

        await Shot("disconnected");
        present = true;
        while (service.Board is null) { await service.Tick(); await Task.Delay(20); }
        await service.Edit(b => b.WithRapidTrigger([30, 43, 44, 45], true, 0.15, 0.2).WithActuation([30, 43, 44, 45], 0.8)
            .WithKey(0, [42], _ => 0x10000).WithKey(0, [101], _ => KeyCodes.Combo(KeyCodes.Modifiers.Ctrl | KeyCodes.Modifiers.Shift, 0x29)));
        await Shot("actuation");
        window.Page<ActuationPage>().SelectKeys(30, 43, 44, 45);
        await Shot("actuation-selected");
        window.Page<ActuationPage>().SelectKeys(30, 31);
        await Shot("actuation-mixed");
        ((IPage)window.Page<ActuationPage>()).Keys!.ShowPressed([44, 70], new Dictionary<int, double>());
        await Shot("actuation-pressed");
        // S and Space are registered; W and Fn are only part of the way down.
        ((IPage)window.Page<ActuationPage>()).Keys!.ShowPressed([44, 70], KeyLayout.Positions.ToDictionary(k => k, k => k switch { 44 => 0.6, 70 => 1, 30 => 0.25, 72 => 0.8, _ => 0.0 }));
        await Shot("actuation-depth");
        window.Navigate("Key map");
        await Shot("keymap");
        window.Page<KeyMapPage>().Show(0, 101);
        await Shot("keymap-selected");
        uint notes = Launcher.Triggers[^1];
        settings.Edit(o => o with { Programs = o.Programs.Add(notes, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe")) });
        await service.Edit(b => b.WithKey(1, [62], _ => notes));
        window.Page<KeyMapPage>().Show(1, 62);
        await Shot("keymap-launch");
        await service.Edit(b => b.WithAdvanced(43, AdvancedKey.SnapTap(43, 45, SnapTapMode.LastWins)).WithAdvanced(42, AdvancedKey.ModTap(42, 0x29, 0x10000, 200)));
        window.Navigate("Advanced keys");
        await Shot("advanced");
        window.Page<AdvancedPage>().Select(43);
        await Shot("advanced-snaptap");
        await service.Edit(AdvancedPreset.All.First(p => p.Name == "Auto-run").Apply);
        window.Page<AdvancedPage>().Select(42);
        await Shot("advanced-modtap");
        window.Navigate("Gamepad");
        await Shot("gamepad");
        ((System.Windows.Controls.ScrollViewer)window.Page<GamepadPage>().Content).ScrollToEnd();
        await Shot("gamepad-lower");
        ((System.Windows.Controls.ScrollViewer)window.Page<GamepadPage>().Content).ScrollToTop();
        window.Page<GamepadPage>().SelectKeys(30);
        Dictionary<int, double> down = KeyLayout.Positions.ToDictionary(k => k, k => k switch { 30 => 0.8, 45 => 0.4, _ => 0.0 });
        window.Page<GamepadPage>().ShowDepth(down);
        ((IPage)window.Page<GamepadPage>()).Keys!.ShowPressed([30], down);
        gamepad.Switch(true);
        while (gamepad.On) await Task.Delay(20);
        await Shot("gamepad-no-driver");
        window.Navigate("Lighting");
        await Shot("lighting");
        window.Page<LightingPage>().ShowSide(true);
        await Shot("lighting-side");
        window.Page<LightingPage>().ShowSide(false);
        await service.Edit(b => (b with { MainLight = b.MainLight with { Mode = LightEffects.PerKey } })
            .WithColor(KeyLayout.Positions, new Rgb(0, 40, 90)).WithColor([30, 43, 44, 45], new Rgb(255, 180, 0)));
        await Shot("lighting-perkey");
        ((System.Windows.Controls.ScrollViewer)window.Page<LightingPage>().Content).ScrollToEnd();
        await Shot("lighting-schedule-off");
        Directory.CreateDirectory(Path.GetDirectoryName(twinkle)!);
        File.WriteAllText(twinkle, """{"adjustmentTimes":[{"time":"07:00","brightness":60}]}""");
        settings.Edit(o => o with { FollowTwinkleTray = true });
        await schedule.Check();
        await Shot("lighting-schedule");
        window.Navigate("Profiles");
        await Shot("profiles");
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        AppProfile notepad = service.AddProfile("Notepad", Path.Combine(windows, "notepad.exe"))!;
        service.AddProfile("Registry Editor", Path.Combine(windows, "regedit.exe"));
        await service.ChangeProfiles(p => p.Link(notepad.Id, p.Default!.Id));
        await service.SelectProfile(notepad.Id);
        await service.Edit(b => b.WithActuation([30, 31], 0.3));
        window.Page<ProfilesPage>().Select(notepad.Id);
        await Shot("profiles-linked");
        Save(window.ProfileMenuForSnapshot(), Path.Combine(folder, "profile-menu" + (small ? "-small" : "") + ".png"));
        await service.SelectOnboard(1);
        await Shot("profiles-onboard");
        window.Navigate("Settings");
        window.ShowUpdate(true);
        await Shot("settings");
        Application.Current.Shutdown();
    }

    private static void Save(FrameworkElement root, string path)
    {
        RenderTargetBitmap bitmap = new((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        DrawingVisual visual = new();
        using (DrawingContext context = visual.RenderOpen())
        {
            Rect area = new(0, 0, root.ActualWidth, root.ActualHeight);
            context.DrawRectangle(Ui.Brush("Bg"), null, area);
            context.DrawRectangle(new VisualBrush(root), null, area);
        }
        bitmap.Render(visual);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }
}
