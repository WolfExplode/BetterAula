using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BetterAula.Core;
using BetterAula.Device;
using BetterAula.Input;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>Implemented by pages so the shell can refresh them when the keyboard's state changes.</summary>
internal interface IPage
{
    void Refresh();
    /// <summary>The page's keyboard, if it has one, so pressed keys can light up on it.</summary>
    KeyboardView? Keys => null;
    /// <summary>Called with fresh key depths, 0 to 1, while the window is in front.</summary>
    void ShowDepth(IReadOnlyDictionary<int, double> depths) { }
}

public partial class MainWindow : Window
{
    private readonly KeyboardService service;
    private readonly GamepadService gamepad;
    private readonly AppSettings settings;
    private readonly ProfileSwitcher switcher;
    private readonly KeyPresses presses;
    private readonly Launcher launcher;
    private readonly ScheduledBrightness schedule;
    private GlobalHotkey? hotkey;
    private static readonly IReadOnlyDictionary<int, double> NoDepths = new Dictionary<int, double>();
    private IReadOnlyDictionary<int, double> depths = NoDepths;
    private bool readingDepth;
    private readonly Dictionary<string, FrameworkElement> pages = [];
    private readonly DispatcherTimer pollTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private readonly DispatcherTimer appTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    internal MainWindow(KeyboardService service, GamepadService gamepad, AppSettings settings, ProfileSwitcher switcher, bool anyKeyboard = false, Launcher? launcher = null, ScheduledBrightness? schedule = null)
    {
        this.service = service;
        this.gamepad = gamepad;
        this.settings = settings;
        this.switcher = switcher;
        this.launcher = launcher ??= new Launcher(settings);
        this.schedule = schedule ??= new ScheduledBrightness(service, settings);
        presses = new KeyPresses(anyKeyboard);
        InitializeComponent();
        service.Changed += Update;
        service.Notice += ShowToast;
        settings.Notice += ShowToast;
        launcher.Notice += text => { if (!IsActive && NotifyFromTray is not null) NotifyFromTray(text); else ShowToast(text); };
        settings.Changed += Update;
        settings.Changed += SetHotkey;
        appTimer.Tick += async (_, _) => await switcher.Check();
        pollTimer.Tick += async (_, _) =>
        {
            ShowUpdate(Updater.Ready);
            // A change of level refreshes the page, which would undo what is being typed.
            if (!IsActive || Keyboard.FocusedElement is not TextBoxBase) await this.schedule.Check();
            await service.Tick();
        };
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        StateChanged += (_, _) => UpdateMaximized();
        SizeChanged += (_, _) => UpdateCompact();
        // Not Loaded, which never comes when starting in the tray.
        SourceInitialized += async (_, _) => { WatchKeys(); SetHotkey(); this.launcher.Attach(new WindowInteropHelper(this).Handle); pollTimer.Start(); appTimer.Start(); await this.schedule.Check(); await service.Tick(); };
        Activated += (_, _) =>
        {
            service.RestartDepth();
            CompositionTarget.Rendering -= ReadDepth;
            CompositionTarget.Rendering += ReadDepth;
        };
        Deactivated += (_, _) => { StopWatching(); CloseProfileMenu(); };
        Closed += (_, _) => StopWatching();
        PreviewMouseDown += (_, _) =>
        {
            LeaveTextBox();
            // Clicks inside the menu land in its own window, so anything seen here is outside it.
            if (ProfilePopup.IsOpen && !ProfileToggle.IsMouseOver) CloseProfileMenu();
        };
        AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => Dispatcher.BeginInvoke(ReleaseFocus)), true);
        Navigate("Actuation");
        Update();
    }

    // ── Key presses ───────────────────────────────────────────────────────────

    private void WatchKeys()
    {
        nint handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(OnMessage);
        try { presses.Register(handle); }
        catch (Win32Exception error) { ShowToast(error.Message); }
        hotkey = new GlobalHotkey(handle);
    }

    private void SetHotkey()
    {
        Hotkey? wanted = settings.Options.GamepadHotkey;
        gamepad.NeverBlock = wanted?.Codes ?? new HashSet<uint>();
        if (hotkey?.Set(wanted) == false) ShowToast($"Windows or another program already uses {wanted?.Name}");
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x00FF && presses.Read(lParam)) ShowPresses(); // WM_INPUT
        if (message == GlobalHotkey.Message && wParam != GlobalHotkey.DefaultId) launcher.Pressed((int)wParam);
        else if (message == GlobalHotkey.Message && !(PageHost.Content is GamepadPage page && page.StopRecording())) gamepad.Switch(!gamepad.On);
        if (message == 0x00A1) { LeaveTextBox(); CloseProfileMenu(); } // WM_NCLBUTTONDOWN: the title area sends no WPF mouse events
        return 0;
    }

    /// <summary>Runs before each frame while the window is in front, so typing in other programs is never watched.</summary>
    private async void ReadDepth(object? sender, EventArgs e)
    {
        if (readingDepth || (PageHost.Content as IPage)?.Keys is null) return;
        readingDepth = true;
        try
        {
            IReadOnlyDictionary<int, double> read = await service.ReadDepth();
            if (!IsActive) return;
            depths = read;
            ShowPresses();
        }
        finally { readingDepth = false; }
    }

    private void StopWatching()
    {
        CompositionTarget.Rendering -= ReadDepth;
        presses.Clear();
        depths = NoDepths;
        ShowPresses();
    }

    /// <summary>Windows reports what a key sends, so the key map tells which physical key that is.</summary>
    private void ShowPresses()
    {
        KeyboardView? view = (PageHost.Content as IPage)?.Keys;
        view?.ShowPressed(service.Board is BoardState board ? KeysSending(board, presses.Held) : [], depths);
        (PageHost.Content as IPage)?.ShowDepth(depths);
    }

    internal static IEnumerable<int> KeysSending(BoardState board, IReadOnlySet<uint> codes) =>
        board.Keymaps[0].Where(k => codes.Contains(k.Value)).Select(k => k.Key);

    /// <summary>After a click, takes focus off buttons, switches and sliders so trying out keys such as Space or the arrows doesn't operate them.</summary>
    private void ReleaseFocus()
    {
        if (IsActive && Mouse.LeftButton == MouseButtonState.Released && Keyboard.FocusedElement is not (TextBoxBase or KeyboardView)) Root.Focus();
    }

    /// <summary>Pressing the mouse anywhere outside the text box being edited leaves it, which commits its value before the click acts.
    /// Focus goes to Root because the window itself hands it straight back to whatever had it last.</summary>
    private void LeaveTextBox()
    {
        if (Keyboard.FocusedElement is TextBoxBase { IsMouseOver: false }) Root.Focus();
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
                "Key map" => new KeyMapPage(service, launcher),
                "Advanced keys" => new AdvancedPage(service),
                "Gamepad" => new GamepadPage(service, gamepad, settings),
                "Lighting" => new LightingPage(service, settings, schedule),
                "Profiles" => new ProfilesPage(service, settings),
                _ => new SettingsPage(service, settings, RestartElevated)
            };
        ((IPage)page).Refresh();
        (PageHost.Content as IPage)?.Keys?.ShowPressed([], NoDepths);
        PageHost.Content = page;
        ShowPresses();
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
        AppProfile? profile = service.Profiles.Active;
        ProfileToggle.IsEnabled = profile is not null;
        ProfileToggle.Opacity = profile is not null ? 1 : 0.4;
        ProfileKind.Text = service.OnBoard ? "ON-BOARD MEMORY" : profile?.App is null ? "DESKTOP" : "APPLICATION";
        ProfileName.Text = profile is null ? "Not connected yet" : service.ProfileName;
        ProfileIcon.Content = service.OnBoard ? ShellIcons.Slot(service.Slot, 18) : ShellIcons.Element(profile?.App, 18);
        (PageHost.Content as IPage)?.Refresh();
    }

    private async void ConnectClick(object sender, RoutedEventArgs e)
    {
        if (service.State == ConnectionState.Connected) await service.Disconnect();
        else await service.Connect();
    }

    internal void ShowUpdate(bool ready) => UpdateButton.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateClick(object sender, RoutedEventArgs e)
    {
        if (Updater.HandOver([])) Quit();
        else ShowToast("Could not start the new version");
    }

    private void CompactStatusClick(object sender, RoutedEventArgs e) => Navigate("Settings");

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (PageHost.Content is GamepadPage page && page.Record(e)) { e.Handled = true; return; }
        if (e.Key == Key.Escape && ProfilePopup.IsOpen) { CloseProfileMenu(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBoxBase || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.Z && !shift) { e.Handled = true; if (await service.Undo()) ShowToast("Undone"); }
        else if (e.Key == Key.Y || e.Key == Key.Z) { e.Handled = true; if (await service.Redo()) ShowToast("Redone"); }
    }

    // ── Profile menu ──────────────────────────────────────────────────────────
    // Opened and closed here rather than with StaysOpen="False": that closes the popup on mouse-down, so the same click on the
    // toggle reopened it, and it can't animate closing.
    private bool profileMenuClosing;

    private void ProfileToggleClick(object sender, RoutedEventArgs e)
    {
        if (ProfileToggle.IsChecked == true) OpenProfileMenu();
        else CloseProfileMenu();
    }

    private void OpenProfileMenu()
    {
        BuildProfileList();
        profileMenuClosing = false;
        if (!ProfilePopup.IsOpen)
        {
            ProfileMenu.BeginAnimation(OpacityProperty, null);
            ProfileMenuSlide.BeginAnimation(TranslateTransform.YProperty, null);
            ProfileMenu.Opacity = 0;
            ProfileMenuSlide.Y = -8;
            ProfilePopup.IsOpen = true;
        }
        AnimateProfileMenu(1, 0, TimeSpan.FromMilliseconds(170), new CubicEase { EasingMode = EasingMode.EaseOut }, null);
    }

    private void CloseProfileMenu()
    {
        ProfileToggle.IsChecked = false;
        if (!ProfilePopup.IsOpen || profileMenuClosing) return;
        profileMenuClosing = true;
        AnimateProfileMenu(0, -8, TimeSpan.FromMilliseconds(120), new CubicEase { EasingMode = EasingMode.EaseIn }, () =>
        {
            if (!profileMenuClosing) return; // Reopened mid-animation.
            profileMenuClosing = false;
            ProfilePopup.IsOpen = false;
        });
    }

    private void AnimateProfileMenu(double opacity, double offset, TimeSpan duration, IEasingFunction ease, Action? completed)
    {
        DoubleAnimation fade = new(opacity, duration) { EasingFunction = ease };
        if (completed is not null) fade.Completed += (_, _) => completed();
        ProfileMenu.BeginAnimation(OpacityProperty, fade);
        ProfileMenuSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset, duration) { EasingFunction = ease });
    }

    /// <summary>The app's profiles, then the slots in the keyboard's own memory.</summary>
    private void BuildProfileList()
    {
        ProfileList.Children.Clear();
        void Add(string name, FrameworkElement icon, bool active, string? tooltip, Func<Task> choose)
        {
            DockPanel content = new();
            content.Children.Add(icon.With(new Thickness(0, 0, 10, 0)));
            content.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis });
            RadioButton row = new() { Style = Ui.Style("Row"), IsChecked = active, Content = content, GroupName = "ProfilePick", ToolTip = tooltip };
            AutomationProperties.SetName(row, name);
            row.Click += async (_, _) => { CloseProfileMenu(); await choose(); };
            ProfileList.Children.Add(row);
        }
        foreach (AppProfile profile in service.Profiles.Profiles)
            Add(profile.Name, ShellIcons.Element(profile.App, 16), !service.OnBoard && profile.Id == service.Profiles.Active?.Id, null, () => service.SelectProfile(profile.Id));
        if (service.OnboardSlots.Any()) ProfileList.Children.Add(Ui.Text("ON-BOARD MEMORY", "Overline").With(new Thickness(12, 12, 0, 4)));
        foreach (int slot in service.OnboardSlots)
            Add($"Profile {slot + 1}", ShellIcons.Slot(slot, 16), service.Slot == slot, "Use this slot of the keyboard's own memory. Changes you make are saved to it.", () => service.SelectOnboard(slot));
        Button manage = Ui.Button("Manage profiles…", () => { CloseProfileMenu(); Navigate("Profiles"); }, "GhostBtn");
        manage.HorizontalContentAlignment = HorizontalAlignment.Left;
        ProfileList.Children.Add(manage.With(new Thickness(0, 4, 0, 0)));
    }

    /// <summary>For --snapshot: the menu laid out without opening it, which would show it on the real screen.</summary>
    internal FrameworkElement ProfileMenuForSnapshot()
    {
        BuildProfileList();
        ProfileMenu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        ProfileMenu.Arrange(new Rect(ProfileMenu.DesiredSize));
        ProfileMenu.UpdateLayout();
        return ProfileMenu;
    }

    // ── Closing ───────────────────────────────────────────────────────────────

    /// <summary>Set when there is a tray icon to go to; called after closing hid the window.</summary>
    internal Action? ClosedToTray { get; set; }
    /// <summary>Shows a message while the window isn't in front. Not set without a tray icon.</summary>
    internal Action<string>? NotifyFromTray { get; set; }
    /// <summary>Hands over to a copy running as administrator; false when Windows' prompt was declined. Not set in the demo.</summary>
    internal Func<bool>? RestartElevated { get; set; }
    private bool quitting;

    /// <summary>Closes for real, also when closing normally goes to the tray.</summary>
    internal void Quit()
    {
        quitting = true;
        Close();
    }

    internal void BringForward()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        launcher.Dispose();
        pollTimer.Stop();
        appTimer.Stop();
        Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!quitting && ClosedToTray is not null && settings.Options.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            ClosedToTray();
            return;
        }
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
