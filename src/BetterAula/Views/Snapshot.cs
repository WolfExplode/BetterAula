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
        MainWindow window = new(service)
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
            Save(window, Path.Combine(folder, name + (small ? "-small" : "") + ".png"));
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
        window.Navigate("Key map");
        await Shot("keymap");
        window.Page<KeyMapPage>().Show(0, 101);
        await Shot("keymap-selected");
        window.Navigate("Lighting");
        await Shot("lighting");
        window.Page<LightingPage>().ShowSide(true);
        await Shot("lighting-side");
        window.Page<LightingPage>().ShowSide(false);
        await service.Edit(b => (b with { MainLight = b.MainLight with { Mode = LightEffects.PerKey } })
            .WithColor(KeyLayout.Positions, new Rgb(0, 40, 90)).WithColor([30, 43, 44, 45], new Rgb(255, 180, 0)));
        await Shot("lighting-perkey");
        service.BackUpNow();
        window.Navigate("Profiles");
        await Shot("profiles");
        window.Navigate("Settings");
        await Shot("settings");
        Application.Current.Shutdown();
    }

    private static void Save(Window window, string path)
    {
        FrameworkElement root = (FrameworkElement)window.Content;
        RenderTargetBitmap bitmap = new((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        DrawingVisual visual = new();
        using (DrawingContext context = visual.RenderOpen())
        {
            Rect area = new(0, 0, root.ActualWidth, root.ActualHeight);
            context.DrawRectangle(window.Background, null, area);
            context.DrawRectangle(new VisualBrush(root), null, area);
        }
        bitmap.Render(visual);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }
}
