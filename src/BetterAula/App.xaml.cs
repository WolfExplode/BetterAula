using System.Windows;
using System.Windows.Threading;
using BetterAula.Device;
using BetterAula.Services;
using BetterAula.Views;

namespace BetterAula;

public partial class App : Application
{
    private const string InstanceName = "BetterAula.SingleInstance", ActivateName = "BetterAula.Activate";
    private Mutex? singleInstance;
    private EventWaitHandle? activateSignal;
    private KeyboardService? service;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? After(string name) => Array.IndexOf(e.Args, name) is int i and >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null;

        // --probe <file>: read-only report of the connected keyboard.
        if (After("--probe") is string probe)
        {
            string report;
            try { report = Probe.Run(); }
            catch (Exception error) { report = error.ToString(); }
            File.WriteAllText(probe, report);
            Shutdown();
            return;
        }

        string data = Environment.GetEnvironmentVariable("BETTERAULA_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BetterAula");

        // --snapshot <folder> [--small]: render every page with a simulated keyboard, for design review.
        if (After("--snapshot") is string folder)
        {
            DispatcherUnhandledException += (_, error) =>
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.Exception.ToString());
                error.Handled = true;
                Shutdown(1);
            };
            Snapshot.Run(folder, e.Args.Contains("--small"));
            return;
        }

        DispatcherUnhandledException += (_, error) =>
        {
            MessageBox.Show(error.Exception.Message, "BetterAula error", MessageBoxButton.OK, MessageBoxImage.Error);
            error.Handled = true;
        };

        // --demo: a simulated keyboard with its own data folder; the real one is never opened.
        bool demo = e.Args.Contains("--demo");
        if (!demo)
        {
            singleInstance = new Mutex(true, InstanceName, out bool created);
            if (!created)
            {
                if (EventWaitHandle.TryOpenExisting(ActivateName, out EventWaitHandle? existing)) { existing.Set(); existing.Dispose(); }
                Shutdown();
                return;
            }
            activateSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateName);
            ThreadPool.RegisterWaitForSingleObject(activateSignal, (_, _) => Dispatcher.BeginInvoke(BringForward), null, -1, false);
        }
        service = demo ? new KeyboardService(() => new DemoKeyboard(), Path.Combine(Path.GetTempPath(), "BetterAula-demo")) : new KeyboardService(HeroKeyboard.Open, data);
        MainWindow = new MainWindow(service);
        MainWindow.Show();
    }

    private void BringForward()
    {
        if (MainWindow is not Window window) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        service?.Dispose();
        activateSignal?.Dispose();
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
