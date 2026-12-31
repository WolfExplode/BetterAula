using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using BetterAula.Device;
using BetterAula.Input;
using BetterAula.Services;
using BetterAula.Views;

namespace BetterAula;

public partial class App : Application
{
    private const string InstanceName = "BetterAula.SingleInstance", ActivateName = "BetterAula.Activate";
    private Mutex? singleInstance;
    private EventWaitHandle? activateSignal;
    private KeyboardService? service;
    private GamepadService? gamepad;
    private TrayIcon? tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? After(string name) => Array.IndexOf(e.Args, name) is int i and >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null;

        // A new build taking over from an older one; see Updater.
        bool handedOver = e.Args is ["--install", _, _, ..];
        if (handedOver || Updater.OpenedDirectly is not null)
        {
            try
            {
                if (handedOver) Updater.Install(e.Args[1], e.Args[2], e.Args[3..]);
                else Updater.Install(Updater.OpenedDirectly!, null, e.Args);
            }
            catch (Exception error)
            {
                MessageBox.Show("The new version could not replace the old one. Close BetterAula and try again.\n\n" + error.Message, "BetterAula", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            Shutdown();
            return;
        }
        bool justInstalled = After("--installed") is not null;
        if (After("--installed") is string installer) Updater.Finish(installer);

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
            // --after <pid>: an instance handing over to this one (to run as administrator); let it finish exiting first.
            if (int.TryParse(After("--after"), out int previousId))
            {
                try { using Process previous = Process.GetProcessById(previousId); previous.WaitForExit(10_000); }
                catch (Exception) { /* Already gone. */ }
            }
            else if (!Elevation.IsElevated && new AppSettings(data).Options.RunAsAdmin && Elevation.TryStartElevated(e.Args))
            {
                Shutdown();
                return;
            }

            bool created;
            try { singleInstance = new Mutex(true, InstanceName, out created); }
            catch (UnauthorizedAccessException) { created = false; } // Held by an instance running as administrator.
            if (!created)
            {
                try { if (EventWaitHandle.TryOpenExisting(ActivateName, out EventWaitHandle? existing)) { existing.Set(); existing.Dispose(); } }
                catch (UnauthorizedAccessException) { /* That instance can't be reached from here. */ }
                Shutdown();
                return;
            }
            // An update that was never restarted into goes in now. Not straight after one, so a leftover file can't cause a loop.
            if (!justInstalled && Updater.Ready && Updater.HandOver(e.Args))
            {
                Shutdown();
                return;
            }
            activateSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateName);
            ThreadPool.RegisterWaitForSingleObject(activateSignal, (_, _) => Dispatcher.BeginInvoke(BringForward), null, -1, false);
        }
        if (demo) data = Path.Combine(Path.GetTempPath(), "BetterAula-demo");
        service = new KeyboardService(demo ? () => new DemoKeyboard() : HeroKeyboard.Open, data);
        gamepad = new GamepadService(service, VirtualPad.Connect, blocks => new KeyBlocker(blocks));
        AppSettings settings = new(data);
        MainWindow window = new(service, gamepad, settings, new ProfileSwitcher(service, settings, ProfileSwitcher.ForegroundProgram), anyKeyboard: demo);
        MainWindow = window;
        if (!demo)
        {
            bool asAdmin = settings.Options.RunAsAdmin;
            Task.Run(() => AutoStart.RefreshPath(asAdmin));
            window.RestartElevated = () =>
            {
                if (!Elevation.TryStartElevated(["--after", Environment.ProcessId.ToString()])) return false;
                window.Quit();
                return true;
            };
            AddTray(window, service, gamepad, settings);
        }
        // --minimized: start in the tray, as "Start with Windows" does. The handle alone gets the window's timers going.
        if (!demo && e.Args.Contains("--minimized")) new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        else window.Show();
    }

    private void AddTray(MainWindow window, KeyboardService service, GamepadService gamepad, AppSettings settings)
    {
        TrayIcon icon = tray = new TrayIcon();
        void Describe() => icon.SetTooltip("BetterAula · " + (service.State == ConnectionState.Connected ? service.ProfileName : service.State.ToString()));
        icon.Activated += window.BringForward;
        icon.MenuItems = () =>
        [
            new("Open BetterAula", window.BringForward),
            null,
            new("Profile", null, service.Profiles.Ready, Children:
            [
                .. service.Profiles.Profiles.Select(p => new TrayIcon.MenuItem(p.Name, async () => await service.SelectProfile(p.Id), Checked: !service.OnBoard && p == service.Profiles.Active)),
                null,
                .. service.OnboardSlots.Select(slot => new TrayIcon.MenuItem($"On-board profile {slot + 1}", async () => await service.SelectOnboard(slot), Checked: slot == service.Slot))
            ]),
            new("Switch profiles automatically", () => settings.Edit(o => o with { AutoSwitch = !o.AutoSwitch }), Checked: settings.Options.AutoSwitch),
            null,
            new("Virtual controller", () => gamepad.Switch(!gamepad.On), Checked: gamepad.On),
            null,
            new("Quit BetterAula", window.Quit)
        ];
        service.Changed += Describe;
        Describe();
        window.NotifyFromTray = text => icon.ShowBalloon("BetterAula", text);
        window.ClosedToTray = () =>
        {
            if (settings.Options.TrayHintShown) return;
            icon.ShowBalloon("BetterAula is still running", "Right-click its tray icon to quit. You can change this in Settings.");
            settings.Edit(o => o with { TrayHintShown = true });
        };
    }

    private void BringForward()
    {
        if (MainWindow is MainWindow window) window.BringForward();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        gamepad?.Dispose();
        service?.Dispose();
        activateSignal?.Dispose();
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
