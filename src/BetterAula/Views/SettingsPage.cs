using System.Windows;
using System.Windows.Controls;
using BetterAula.Core;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>Keyboard-wide switches, how the app runs, and device information.</summary>
internal sealed class SettingsPage : UserControl, IPage
{
    private readonly KeyboardService service;
    private readonly AppSettings settings;
    private const string AdminHelp = "Lets the window picker on the Profiles page click programs that run as administrator.";
    private readonly CheckBox startup, admin, tray;
    private readonly List<(CheckBox Box, Func<BoardState, bool> Get)> switches = [];
    private readonly StackPanel options = new();
    private readonly TextBlock firmware = Ui.Text(""), polling = Ui.Text("");

    public SettingsPage(KeyboardService service, AppSettings settings, Func<bool>? restartElevated)
    {
        this.service = service;
        this.settings = settings;
        StackPanel app = new();
        startup = Switch(app, "Start with Windows", "Starts in the tray when you sign in.");
        startup.Click += (_, _) =>
        {
            SetStartup(startup.IsChecked == true);
            Refresh();
        };
        admin = Switch(app, "Run as administrator", AdminHelp);
        admin.IsEnabled = restartElevated is not null;
        admin.Click += (_, _) =>
        {
            bool on = admin.IsChecked == true;
            settings.Edit(o => o with { RunAsAdmin = on });
            if (AutoStart.IsEnabled) SetStartup(true);
            if (on && !Elevation.IsElevated && !restartElevated!())
            {
                settings.Edit(o => o with { RunAsAdmin = false });
                Toast("Not running as administrator: Windows' prompt was declined.");
            }
            else if (!on && Elevation.IsElevated) Toast("BetterAula stops running as administrator the next time it starts.");
        };
        tray = Switch(app, "Keep running in the tray when closed", "Automatic profile switching and the virtual controller only work while BetterAula runs.");
        tray.Click += (_, _) => { bool on = tray.IsChecked == true; settings.Edit(o => o with { CloseToTray = on }); };
        AddSwitch("Windows key lock", "Turns off the Windows key so it can't interrupt a game.", b => b.WinLock, (b, on) => b with { WinLock = on });
        AddSwitch("Mac mode", "Uses the Mac arrangement of the modifier keys.", b => b.MacMode, (b, on) => b with { MacMode = on });
        AddSwitch("Debounce", "The keyboard's filter against unintended repeat presses.", b => b.Debounce, (b, on) => b with { Debounce = on });
        AddSwitch("Automatic calibration", "Lets the keyboard keep adjusting to its switches as you type.", b => b.AutoCalibration, (b, on) => b with { AutoCalibration = on });

        StackPanel about = new();
        about.Children.Add(Ui.Text("Device", "H2").With(new Thickness(0, 0, 0, 12)));
        foreach ((string name, TextBlock value) in new[] { ("Keyboard", Ui.Text("AULA HERO 84 HE")), ("Firmware", firmware), ("Polling rate", polling) })
        {
            DockPanel row = new() { Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(Ui.Text(name, "Body").With(new Thickness(0)));
            ((TextBlock)row.Children[0]).Width = 130;
            row.Children.Add(value);
            about.Children.Add(row);
        }
        about.Children.Add(Ui.Text("BetterAula is unofficial and not connected to AULA. It shows the polling rate but doesn't change it, because that hasn't been proven safe on this model. "
            + "It never touches firmware. Close AULA's web page while using it: two programs talking to the keyboard at once garble each other's answers.", "Body", size: 12, wrap: true).With(new Thickness(0, 10, 0, 0)));

        StackPanel page = new() { Margin = new Thickness(36, 16, 36, 28), MaxWidth = 900 };
        page.Children.Add(Ui.Card(options));
        page.Children.Add(Ui.Card(app).With(new Thickness(0, 14, 0, 0)));
        page.Children.Add(Ui.Card(about).With(new Thickness(0, 14, 0, 0)));
        Content = Ui.Scroll(page);
    }

    private void SetStartup(bool on)
    {
        try { AutoStart.Set(on, settings.Options.RunAsAdmin); }
        catch (Exception error) { Toast("Could not change startup: " + error.Message); }
    }

    private void Toast(string text) => (Window.GetWindow(this) as MainWindow)?.ShowToast(text);

    private void AddSwitch(string title, string help, Func<BoardState, bool> get, Func<BoardState, bool, BoardState> set)
    {
        CheckBox box = Switch(options, title, help);
        box.Click += async (_, _) => { bool on = box.IsChecked == true; await service.Edit(b => set(b, on)); };
        switches.Add((box, get));
    }

    private static CheckBox Switch(StackPanel host, string title, string help)
    {
        StackPanel text = new();
        text.Children.Add(Ui.Text(title, bold: true));
        text.Children.Add(Ui.Text(help, "Body", size: 12, wrap: true).With(new Thickness(0, 2, 0, 0)));
        CheckBox box = new() { Style = Ui.Style("Switch"), Content = text, Margin = new Thickness(0, host.Children.Count == 0 ? 0 : 18, 0, 0) };
        host.Children.Add(box);
        return box;
    }

    public void Refresh()
    {
        BoardState? board = service.Board;
        options.IsEnabled = board is not null;
        options.Opacity = board is null ? 0.45 : 1;
        foreach ((CheckBox box, Func<BoardState, bool> get) in switches) box.IsChecked = board is not null && get(board);
        startup.IsChecked = AutoStart.IsEnabled;
        admin.IsChecked = settings.Options.RunAsAdmin;
        ((TextBlock)((StackPanel)admin.Content).Children[1]).Text = settings.Options.RunAsAdmin && !Elevation.IsElevated
            ? "Not running as administrator right now: Windows' prompt was declined." : AdminHelp;
        tray.IsChecked = settings.Options.CloseToTray;
        firmware.Text = board is null ? "—" : service.Firmware;
        polling.Text = board is not null && service.PollingHz is int hz ? $"{hz} Hz" : "—";
    }
}
