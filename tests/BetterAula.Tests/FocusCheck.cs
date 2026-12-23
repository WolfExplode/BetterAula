using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BetterAula.Device;
using BetterAula.Services;
using BetterAula.Views;

/// <summary>Uses a real window, placed off screen and never activated, because WPF decides itself where focus ends up.</summary>
internal static class FocusCheck
{
    public static Task Run(string folder, Action<bool, string> check)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? failure = null;
        Thread thread = new(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            // Not BetterAula.App: that would start the real app.
            Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/BetterAula;component/Theme/Theme.xaml") });
            async void Start()
            {
                try { await Clicks(folder, check); }
                catch (Exception error) { failure = error; }
                finally { app.Shutdown(); }
            }
            app.Dispatcher.BeginInvoke(Start);
            app.Run();
            if (failure is null) done.SetResult(); else done.SetException(failure);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return done.Task;
    }

    private static async Task Clicks(string folder, Action<bool, string> check)
    {
        KeyboardService service = new(() => new DemoKeyboard(), folder);
        using GamepadService gamepad = new(service, () => throw new DriverMissingException(), _ => throw new InvalidOperationException());
        await service.Tick();
        AppSettings settings = new(folder);
        MainWindow window = new(service, gamepad, settings, new ProfileSwitcher(service, settings, () => null)) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        window.Navigate("Lighting");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        TextBox box = Boxes(window).First(b => b.IsVisible && b.IsEnabled && System.Windows.Automation.AutomationProperties.GetName(b).EndsWith(" value"));
        box.Focus();
        check(Keyboard.FocusedElement == box, "a text box can be focused");
        string typed = box.Text == "7" ? "8" : "7";
        box.Text = typed;
        int changes = 0;
        service.Changed += () => changes++;

        window.PageTitle.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        check(!box.IsKeyboardFocused && Keyboard.FocusedElement is not TextBox, "clicking off a text box leaves it");
        for (int i = 0; i < 100 && (changes == 0 || service.Busy); i++) await Task.Delay(20);
        check(changes > 0 && box.Text == typed, "and applies what was typed");

        window.ConnectButton.Focus();
        window.PageTitle.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        // The release only runs in an active window, which this one may not be.
        check(!window.IsActive || !window.ConnectButton.IsKeyboardFocused, "a click takes focus off buttons");
        window.Close();
    }

    private static IEnumerable<TextBox> Boxes(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBox box) yield return box;
            foreach (TextBox inner in Boxes(child)) yield return inner;
        }
    }
}
