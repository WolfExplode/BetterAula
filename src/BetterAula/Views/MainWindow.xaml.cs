using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>Implemented by pages so the shell can refresh them when the keyboard's state changes.</summary>
internal interface IPage
{
    void Refresh();
}

public partial class MainWindow : Window
{
    private readonly KeyboardService service;
    private readonly Dictionary<string, FrameworkElement> pages = [];
    private readonly DispatcherTimer pollTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    internal MainWindow(KeyboardService service)
    {
        this.service = service;
        InitializeComponent();
        for (int slot = 0; slot < 3; slot++)
        {
            int target = slot;
            RadioButton pick = new() { Content = $"Profile {slot + 1}", Style = Ui.Style("Segment"), GroupName = "Profile", ToolTip = "Profiles are stored in the keyboard" };
            pick.Click += async (_, _) => { await service.SelectProfile(target); Update(); };
            ProfilePicker.Children.Add(pick);
        }
        service.Changed += Update;
        service.Notice += ShowToast;
        pollTimer.Tick += async (_, _) => await service.Tick();
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        StateChanged += (_, _) => UpdateMaximized();
        SizeChanged += (_, _) => UpdateCompact();
        Loaded += async (_, _) => { pollTimer.Start(); await service.Tick(); };
        Navigate("Actuation");
        Update();
    }

    // ── Navigation ────────────────────────────────────────────────────────────

    private void NavChecked(object sender, RoutedEventArgs e) => Navigate(AutomationProperties.GetName((RadioButton)sender));

    internal void Navigate(string name)
    {
        PageTitle.Text = name;
        if (!pages.TryGetValue(name, out FrameworkElement? page))
            pages[name] = page = name switch
            {
                "Actuation" => new ActuationPage(service),
                "Key map" => new KeyMapPage(service),
                "Lighting" => new LightingPage(service),
                "Profiles" => new ProfilesPage(service),
                _ => new SettingsPage(service)
            };
        ((IPage)page).Refresh();
        PageHost.Content = page;
        foreach (RadioButton item in Nav.Children.OfType<RadioButton>())
            if (AutomationProperties.GetName(item) == name) item.IsChecked = true;
    }

    internal T Page<T>() where T : FrameworkElement => pages.Values.OfType<T>().First();

    // ── Chrome ────────────────────────────────────────────────────────────────

    private void Update()
    {
        (string title, string dot) = service.State switch
        {
            ConnectionState.Connected => ("Connected", "Success"),
            ConnectionState.Connecting => ("Connecting", "Warning"),
            _ => ("Disconnected", "Faint")
        };
        StatusTitle.Text = title;
        StatusDot.Fill = CompactDot.Fill = Ui.Brush(dot);
        StatusDetail.Text = service.Detail;
        CompactStatus.ToolTip = $"{title} · {service.Detail}";
        bool connected = service.State == ConnectionState.Connected;
        ConnectButton.Content = connected ? "Disconnect" : "Connect keyboard";
        ConnectButton.Style = Ui.Style(connected ? "Btn" : "PrimaryBtn");
        ProfilePicker.IsEnabled = connected;
        ProfilePicker.Opacity = connected ? 1 : 0.4;
        for (int i = 0; i < 3; i++) ((RadioButton)ProfilePicker.Children[i]).IsChecked = connected && service.Profile == i;
        (PageHost.Content as IPage)?.Refresh();
    }

    private async void ConnectClick(object sender, RoutedEventArgs e)
    {
        if (service.State == ConnectionState.Connected) await service.Disconnect();
        else await service.Connect();
    }

    private void CompactStatusClick(object sender, RoutedEventArgs e) => Navigate("Settings");

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Keyboard.FocusedElement is TextBoxBase || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.Z && !shift) { e.Handled = true; if (await service.Undo()) ShowToast("Undone"); }
        else if (e.Key == Key.Y || e.Key == Key.Z) { e.Handled = true; if (await service.Redo()) ShowToast("Redone"); }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!service.Busy) return;
        // Finish the write in progress, then close.
        e.Cancel = true;
        void CloseWhenIdle() { if (service.Busy) return; service.Changed -= CloseWhenIdle; Dispatcher.BeginInvoke(Close); }
        service.Changed += CloseWhenIdle;
    }

    internal void ShowToast(string text)
    {
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        toastTimer.Stop();
        toastTimer.Start();
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaximized()
    {
        // A chromeless maximized window overhangs the screen by the resize border.
        bool maximized = WindowState == WindowState.Maximized;
        Root.Margin = maximized ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = maximized ? "\uE923" : "\uE922";
    }

    /// <summary>In a narrow window the rail collapses to icons so the pages keep their room.</summary>
    private void UpdateCompact()
    {
        bool compact = ActualWidth < 1220;
        RailColumn.Width = new GridLength(compact ? 76 : 232);
        RailPanel.Margin = compact ? new Thickness(12, 0, 12, 12) : new Thickness(16, 0, 16, 16);
        Wordmark.Visibility = ConnectionCard.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactStatus.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        foreach (RadioButton item in Nav.Children.OfType<RadioButton>())
        {
            string name = AutomationProperties.GetName(item);
            item.Content = compact ? null : name;
            item.ToolTip = compact ? name : null;
        }
    }
}
