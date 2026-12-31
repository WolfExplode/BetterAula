using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BetterAula.Device;
using BetterAula.Input;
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
        List<string> started = [];
        Launcher launcher = new(settings, started.Add);
        MainWindow window = new(service, gamepad, settings, new ProfileSwitcher(service, settings, () => null), launcher: launcher) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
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

        window.Navigate("Key map");
        await service.Edit(b => b.WithKey(1, [43, 44, 45], _ => 0x8000001).WithKey(0, [43], _ => 0x05));
        KeyMapPage map = window.Page<KeyMapPage>();
        KeyboardView keys = map.Keys!;
        map.Show(1, 43, 44);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        RightClick(keys, 44);
        check(keys.Selected.Order().SequenceEqual([43, 44]), "right-clicking a selected key keeps the selection");
        ((MenuItem)keys.ContextMenu.Items[0]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        for (int i = 0; i < 100 && (service.Busy || service.Board!.Keymaps[1][44] != 0x16); i++) await Task.Delay(20);
        check(service.Board!.Keymaps[1][43] == 0x04 && service.Board.Keymaps[1][44] == 0x16, "Clear removes the bindings of every selected key");
        check(service.Board.Keymaps[1][45] == 0x8000001 && service.Board.Keymaps[0][43] == 0x05, "and leaves other keys and layers alone");
        ((MenuItem)keys.ContextMenu.Items[1]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        for (int i = 0; i < 100 && (service.Busy || service.Board!.Keymaps[1][44] != 0x700000F); i++) await Task.Delay(20);
        check(service.Board!.Keymaps[1][43] == 0x700000E && service.Board.Keymaps[1][44] == 0x700000F, "Reset to default brings the factory Fn bindings back");
        RightClick(keys, 45);
        check(keys.Selected.SequenceEqual([45]), "right-clicking another key selects it");

        uint? code = launcher.Add(@"C:\Tools\Some App.exe", new HashSet<uint>());
        check(code is not null, "a program gets a shortcut");
        nint handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        for (int id = 100; id < 100 + Launcher.Triggers.Count; id++) _ = SendMessage(handle, GlobalHotkey.Message, id, 0);
        check(started.SequenceEqual([@"C:\Tools\Some App.exe"]), "its shortcut opens it, and only it");
        await service.Edit(b => b.WithKey(1, [45], _ => code!.Value));
        check(Texts(keys).Contains("Some App"), "the key shows the program's name");
        window.Close();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    private static IEnumerable<string> Texts(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBlock text) yield return text.Text;
            foreach (string inner in Texts(child)) yield return inner;
        }
    }

    private static void RightClick(DependencyObject parent, int key)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is Border { Tag: int position } cap && position == key)
                cap.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right) { RoutedEvent = Mouse.MouseDownEvent });
            else RightClick(child, key);
        }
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
