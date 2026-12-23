using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BetterAula.Core;
using BetterAula.Input;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>Assigns keys to a virtual Xbox controller whose sticks and triggers follow how far down the keys are.</summary>
internal sealed class GamepadPage : UserControl, IPage
{
    private const string DriverPage = "https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0";
    private const double StickSize = 76;
    private readonly KeyboardService service;
    private readonly GamepadService gamepad;
    private readonly AppSettings settings;
    private readonly KeyboardView keys = new();
    private readonly TextBlock scope = Ui.Text("", "Body"), status = Ui.Text("", "Body", size: 12, wrap: true), pressed = Ui.Text("", "Body", size: 12);
    private readonly CheckBox on = new() { Style = Ui.Style("Switch"), Content = Ui.Text("Virtual controller", "H2"), Margin = new Thickness(0, 0, 0, 6) };
    private readonly CheckBox block = new() { Style = Ui.Style("Switch"), Content = Ui.Text("Stop these keys from typing", bold: true) };
    private readonly Button driver, shortcut, clearShortcut;
    private readonly TextBlock shortcutHelp = Ui.Text("", "Body", size: 12, wrap: true);
    private bool recording;
    private readonly StackPanel picker = new();
    private readonly ValueSlider start = new("Starts at", 0, 40, 1, "%", "0"), full = new("Full at", 50, 100, 1, "%", "0"),
        curve = new("Curve", 0.5, 3, 0.05, "", "0.00"), button = new("Buttons press at", 5, 95, 1, "%", "0");
    private readonly Ellipse left = Dot(), right = Dot();
    private readonly Border leftTrigger = Bar(), rightTrigger = Bar();

    public GamepadPage(KeyboardService service, GamepadService gamepad, AppSettings settings)
    {
        this.service = service;
        this.gamepad = gamepad;
        this.settings = settings;
        shortcut = Ui.Button("", () => { recording = !recording; ShowShortcut(); }, tooltip: "Click, then press the shortcut");
        clearShortcut = Ui.Button("Clear", () => { recording = false; settings.Edit(o => o with { GamepadHotkey = null }); ShowShortcut(); }, "GhostBtn");
        System.Windows.Automation.AutomationProperties.SetName(shortcut, "On/off shortcut");
        driver = Ui.Button("Get the driver", () => Process.Start(new ProcessStartInfo(DriverPage) { UseShellExecute = true }), "PrimaryBtn", tooltip: DriverPage);

        StackPanel tools = Ui.Row(8,
            Ui.Button("Movement", () => gamepad.Edit(m => m with { Keys = GamepadMap.Movement }), "GhostBtn", tooltip: "WASD moves the left stick. Replaces all assignments."),
            Ui.Button("Driving", () => gamepad.Edit(m => m with { Keys = GamepadMap.Driving }), "GhostBtn", tooltip: "W and S are the triggers, A and D steer. Replaces all assignments."));
        DockPanel bar = new() { Margin = new Thickness(0, 12, 0, 12) };
        DockPanel.SetDock(tools, Dock.Right);
        bar.Children.Add(tools);
        scope.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(scope);

        Grid cards = new();
        for (int i = 0; i < 3; i++) cards.ColumnDefinitions.Add(new ColumnDefinition());
        void AddCard(int column, params UIElement[] children)
        {
            StackPanel panel = new();
            foreach (UIElement child in children) panel.Children.Add(child);
            Border card = Ui.Card(panel).With(new Thickness(column == 0 ? 0 : 8, 0, column == 2 ? 0 : 8, 0));
            Grid.SetColumn(card, column);
            cards.Children.Add(card);
        }
        driver.HorizontalAlignment = HorizontalAlignment.Left;
        StackPanel preview = Ui.Row(12, Holder(leftTrigger), Stick(left), Stick(right), Holder(rightTrigger));
        AddCard(0, on, status.With(new Thickness(0, 4, 0, 12)), driver.With(new Thickness(0, 0, 0, 14)), preview, pressed.With(new Thickness(0, 8, 0, 12)),
            block, Ui.Text("While the controller is on, except in BetterAula. Another keyboard's same keys are blocked too. Some games see the keys anyway, and some anti-cheat may object; "
                + "setting the keys to Nothing on the Key map page avoids both.", "Body", size: 12, wrap: true).With(new Thickness(0, 4, 0, 16)),
            Ui.Text("On/off shortcut", bold: true).With(new Thickness(0, 0, 0, 6)), Ui.Row(8, shortcut, clearShortcut), shortcutHelp.With(new Thickness(0, 6, 0, 0)));
        AddCard(1, Ui.Text("Selected keys drive", "H2").With(new Thickness(0, 0, 0, 8)), picker);
        AddCard(2, Ui.Text("Response", "H2"), Ui.Text("How far down a key must be. A higher curve gives finer control near the top.", "Body", size: 12, wrap: true).With(new Thickness(0, 4, 0, 16)),
            start, full, curve, button);
        foreach ((string title, PadInput first, PadInput last) in new[] { ("Left stick", PadInput.LeftUp, PadInput.LeftRight), ("Right stick", PadInput.RightUp, PadInput.RightRight),
            ("Triggers and bumpers", PadInput.LeftTrigger, PadInput.RightTrigger), ("Buttons", PadInput.A, PadInput.Y), ("", PadInput.Back, PadInput.RightStick), ("D-pad", PadInput.PadUp, PadInput.PadRight) })
        {
            if (title.Length > 0) picker.Children.Add(Ui.Text(title.ToUpperInvariant(), "Overline").With(new Thickness(0, 4, 0, 6)));
            WrapPanel row = new();
            IEnumerable<PadInput> inputs = Enumerable.Range((int)first, last - first + 1).Select(i => (PadInput)i);
            if (first == PadInput.LeftTrigger) inputs = inputs.Concat([PadInput.LeftBumper, PadInput.RightBumper]);
            foreach (PadInput input in inputs)
            {
                string text = input is <= PadInput.RightRight or >= PadInput.PadUp ? GamepadMap.Name(input)[^1..] : GamepadMap.ShortName(input);
                row.Children.Add(Pick(text, input, GamepadMap.Name(input)));
            }
            picker.Children.Add(row);
        }
        picker.Children.Add(Pick("Remove", null, "The selected keys stop driving the controller").With(new Thickness(0, 8, 0, 0)));

        StackPanel page = new() { Margin = new Thickness(36, 16, 36, 28) };
        page.Children.Add(keys);
        page.Children.Add(bar);
        page.Children.Add(cards);
        Content = Ui.Scroll(page);

        keys.SelectionChanged += Refresh;
        gamepad.Changed += () => Dispatcher.BeginInvoke(Refresh);
        on.Click += (_, _) => { bool wanted = on.IsChecked == true; gamepad.Switch(wanted); Refresh(); };
        block.Click += (_, _) => { bool wanted = block.IsChecked == true; gamepad.Edit(m => m with { BlockKeys = wanted }); };
        IsVisibleChanged += (_, _) => StopRecording();
        start.Committed += v => gamepad.Edit(m => m with { Start = v / 100 });
        full.Committed += v => gamepad.Edit(m => m with { Full = v / 100 });
        curve.Committed += v => gamepad.Edit(m => m with { Curve = v });
        button.Committed += v => gamepad.Edit(m => m with { ButtonPoint = v / 100 });
        ShowDepth(new Dictionary<int, double>());
    }

    private Button Pick(string text, PadInput? input, string tooltip)
    {
        Button pick = Ui.Button(text, () => { int[] target = [.. keys.Selected]; gamepad.Edit(m => m.With(target, input)); }, tooltip: tooltip);
        System.Windows.Automation.AutomationProperties.SetName(pick, input is PadInput value ? GamepadMap.Name(value) : text);
        pick.Padding = new Thickness(11, 6, 11, 6);
        pick.MinWidth = 38;
        pick.HorizontalAlignment = HorizontalAlignment.Left;
        return pick.With(new Thickness(0, 0, 6, 6));
    }

    private static Ellipse Dot() => new() { Width = 14, Height = 14, Fill = Ui.Brush("Accent") };
    private static Border Bar() => new() { Background = Ui.Brush("Accent"), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(3) };
    private static Border Holder(Border bar) => new() { Width = 14, Height = StickSize, Background = Ui.Brush("Surface2"), CornerRadius = new CornerRadius(3), Child = bar };
    private static Canvas Stick(Ellipse dot)
    {
        Canvas area = new() { Width = StickSize, Height = StickSize };
        area.Children.Add(new Ellipse { Width = StickSize, Height = StickSize, Fill = Ui.Brush("Surface2"), Stroke = Ui.Brush("LineStrong"), StrokeThickness = 1.5 });
        area.Children.Add(dot);
        return area;
    }

    // ── On/off shortcut ───────────────────────────────────────────────────────

    /// <summary>Takes a key press while a shortcut is being chosen; false when none is. Called by the window, since clicking a button doesn't leave the focus on it.</summary>
    internal bool Record(KeyEventArgs e)
    {
        if (!recording) return false;
        Key key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
        if (Hotkey.IsModifier(key)) return true;
        Hotkey pressed = new(Keyboard.Modifiers, key);
        if (key == Key.Escape && pressed.Modifiers == 0) return StopRecording();
        if (!pressed.IsUsable) { shortcutHelp.Text = "Add Ctrl, Alt or Win, or use a function key."; return true; }
        recording = false;
        settings.Edit(o => o with { GamepadHotkey = pressed });
        ShowShortcut();
        return true;
    }

    /// <summary>True when a shortcut was being chosen.</summary>
    internal bool StopRecording()
    {
        if (!recording) return false;
        recording = false;
        ShowShortcut();
        return true;
    }

    private void ShowShortcut()
    {
        Hotkey? current = settings.Options.GamepadHotkey;
        shortcut.Content = recording ? "Press the shortcut…" : current?.Name ?? "Choose…";
        clearShortcut.Visibility = current is null ? Visibility.Collapsed : Visibility.Visible;
        shortcutHelp.Text = recording ? "Esc cancels." : "Works in every program and for every profile. The keys in it are never stopped from typing.";
    }

    internal void SelectKeys(params int[] positions) => keys.Select(positions);

    public KeyboardView? Keys => keys;

    /// <summary>Previews the output, also while the controller is off.</summary>
    public void ShowDepth(IReadOnlyDictionary<int, double> depths)
    {
        PadState state = gamepad.Map.Compute(depths);
        void Place(Ellipse dot, short x, short y)
        {
            double centre = (StickSize - dot.Width) / 2;
            Canvas.SetLeft(dot, centre + centre * x / short.MaxValue);
            Canvas.SetTop(dot, centre - centre * y / short.MaxValue);
        }
        Place(left, state.LeftX, state.LeftY);
        Place(right, state.RightX, state.RightY);
        leftTrigger.Height = StickSize * state.LeftTrigger / 255;
        rightTrigger.Height = StickSize * state.RightTrigger / 255;
        pressed.Text = "Buttons: " + (state.Buttons == 0 ? "none"
            : string.Join(", ", Enum.GetValues<PadInput>().Where(i => i >= PadInput.A && state.Buttons.HasFlag(Enum.Parse<PadButtons>(i.ToString()))).Select(GamepadMap.ShortName)));
    }

    public void Refresh()
    {
        GamepadMap map = gamepad.Map;
        on.IsChecked = gamepad.On;
        block.IsChecked = map.BlockKeys;
        if (!recording) ShowShortcut();
        driver.Visibility = gamepad.Status == PadStatus.DriverMissing ? Visibility.Visible : Visibility.Collapsed;
        status.Text = gamepad.Error.Length > 0 ? gamepad.Error : gamepad.Status switch
        {
            PadStatus.Starting => "Plugging in the controller…",
            PadStatus.Running => "On for this profile. Games see an Xbox 360 controller, also while BetterAula is minimized or in the tray.",
            PadStatus.WaitingForKeyboard => "On, waiting for the keyboard.",
            PadStatus.DriverMissing => "This needs the free ViGEmBus driver, which isn't installed. Install it, then switch this on again.",
            _ => "Off for this profile. Games see an Xbox 360 controller while this is on."
        };
        scope.Text = keys.Selected.Count == 0 ? "Select keys, then choose what they should drive."
            : keys.Selected.Count == 1 ? $"Drives: {(map.Keys.TryGetValue(keys.Selected.First(), out PadInput input) ? GamepadMap.Name(input) : "nothing")}" : $"{keys.Selected.Count} keys selected.";
        if (service.OnBoard && service.Profiles.Active is AppProfile active) scope.Text += $" On-board memory has no gamepad settings, so these are {active.Name}'s.";
        picker.IsEnabled = keys.Selected.Count > 0;
        picker.Opacity = picker.IsEnabled ? 1 : 0.45;
        start.Set(map.Start * 100);
        full.Set(map.Full * 100);
        curve.Set(map.Curve);
        button.Set(map.ButtonPoint * 100);
        Color used = ((SolidColorBrush)Ui.Brush("AccentDim")).Color;
        keys.Show(k => map.Keys.TryGetValue(k.Position, out PadInput value) ? (GamepadMap.ShortName(value), k.Label, used) : (k.Label, "", null));
    }
}
