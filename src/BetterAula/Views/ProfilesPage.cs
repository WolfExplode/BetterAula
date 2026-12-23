using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BetterAula.Input;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>The app's profiles, one per application plus the default, and the keyboard's own memory.</summary>
internal sealed class ProfilesPage : UserControl, IPage
{
    private readonly KeyboardService service;
    private readonly AppSettings settings;
    private readonly WrapPanel tiles = new();
    private readonly ContentControl details = new() { Focusable = false }, onboard = new() { Focusable = false };
    private readonly CheckBox autoSwitch = new() { Style = Ui.Style("Switch"), VerticalAlignment = VerticalAlignment.Center };
    private string? selected; // A profile's id.
    private WindowPicker? picker;

    public ProfilesPage(KeyboardService service, AppSettings settings)
    {
        this.service = service;
        this.settings = settings;
        autoSwitch.Content = Ui.Text("Switch profiles automatically when an application gets focus", color: "Text");
        autoSwitch.Click += (_, _) => { bool on = autoSwitch.IsChecked == true; settings.Edit(o => o with { AutoSwitch = on }); };
        DockPanel top = new() { Margin = new Thickness(0, 0, 0, 16) };
        StackPanel add = Ui.Row(8, Ui.Button("", PickWindow, "Btn", "\uEF3C", "Pick an application by clicking its window"), Ui.Button("Add application", AddApplication, "PrimaryBtn", "\uE710"));
        AutomationProperties.SetName(add.Children[0], "Pick an application by clicking its window");
        DockPanel.SetDock(add, Dock.Right);
        top.Children.Add(add);
        top.Children.Add(autoSwitch);

        StackPanel page = new() { Margin = new Thickness(36, 16, 36, 28) };
        page.Children.Add(top);
        page.Children.Add(tiles);
        page.Children.Add(details);
        page.Children.Add(onboard.With(new Thickness(0, 14, 0, 0)));
        Content = Ui.Scroll(page);
    }

    internal void Select(string? id)
    {
        selected = id;
        Refresh();
    }

    public void Refresh()
    {
        ProfileStore profiles = service.Profiles;
        autoSwitch.IsChecked = settings.Options.AutoSwitch;
        AppProfile? profile = profiles.Find(selected) ?? profiles.Active;
        selected = profile?.Id;
        tiles.Children.Clear();
        foreach (AppProfile each in profiles.Profiles) tiles.Children.Add(Tile(each));
        if (profiles.Ready) tiles.Children.Add(AddTile());
        // A rename in progress must survive the refreshes that come from elsewhere.
        if (!(details.Content is Border { Tag: string shown } card && shown == selected && card.IsKeyboardFocusWithin && System.Windows.Input.Keyboard.FocusedElement is TextBox))
            details.Content = profile is null ? Ui.Card(Ui.Text("Connect the keyboard to create the first profile from its settings.", "Body")) : Details(profile);
        ShowOnboard();
    }

    // ── Adding applications ───────────────────────────────────────────────────

    private void AddApplication()
    {
        Microsoft.Win32.OpenFileDialog dialog = new() { Filter = "Applications (*.exe)|*.exe", Title = "Choose a game or application" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Add(dialog.FileName);
    }

    private void PickWindow()
    {
        MainWindow window = (MainWindow)Window.GetWindow(this);
        WindowState previous = window.WindowState;
        PickHighlight highlight = new();
        try
        {
            picker = new WindowPicker(path =>
            {
                picker = null;
                highlight.Close();
                window.WindowState = previous;
                window.Activate();
                if (path is null) window.ShowToast("No application picked");
                else Add(path);
            });
            picker.Hover += highlight.Track;
        }
        catch (System.ComponentModel.Win32Exception error) { highlight.Close(); window.ShowToast(error.Message); return; }
        window.WindowState = WindowState.Minimized; // Get out of the way of the window being picked.
    }

    private void Add(string path)
    {
        string? description = null;
        try { description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); }
        catch (IOException) { /* The file name will do. */ }
        if (service.AddProfile(description is { Length: > 0 and < 40 } ? description : Path.GetFileNameWithoutExtension(path), path) is AppProfile added) Select(added.Id);
    }

    // ── Profiles ──────────────────────────────────────────────────────────────

    private RadioButton Tile(AppProfile profile)
    {
        bool active = !service.OnBoard && profile.Id == service.Profiles.Active?.Id;
        FrameworkElement icon = ShellIcons.Element(profile.App, 38);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        StackPanel face = new() { Width = 150 };
        face.Children.Add(new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(16), Background = Ui.Brush("Surface2"), HorizontalAlignment = HorizontalAlignment.Center, Child = icon });
        TextBlock Line(TextBlock line, double top)
        {
            line.TextAlignment = TextAlignment.Center;
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            return line.With(new Thickness(0, top, 0, 0));
        }
        face.Children.Add(Line(Ui.Text(profile.Name, size: 14, color: "Text", bold: true), 14));
        face.Children.Add(Line(Ui.Text(profile.App is string app ? Path.GetFileName(app) : "Everything else", size: 11.5, color: "Muted"), 2));
        Border badge = Ui.Badge(active ? "ACTIVE" : profile.IsDefault ? "DESKTOP" : "APP", active ? "OnAccent" : "Muted", active ? "Accent" : "Surface2");
        badge.HorizontalAlignment = HorizontalAlignment.Center;
        face.Children.Add(badge.With(new Thickness(0, 12, 0, 0)));
        RadioButton tile = new() { Style = Ui.Style("Tile"), Content = face, GroupName = "Profiles", IsChecked = profile.Id == selected, Padding = new Thickness(14, 20, 14, 16), Margin = new Thickness(0, 0, 14, 14) };
        AutomationProperties.SetName(tile, profile.Name + (active ? ", active" : ""));
        tile.Click += (_, _) => Select(profile.Id);
        return tile;
    }

    private Button AddTile()
    {
        StackPanel face = new() { Width = 150, VerticalAlignment = VerticalAlignment.Center };
        TextBlock plus = Ui.Glyph("\uE710", 26, "Muted");
        plus.HorizontalAlignment = HorizontalAlignment.Center;
        face.Children.Add(plus);
        TextBlock label = Ui.Text("Add game or app", size: 12.5, color: "Muted", bold: true);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        face.Children.Add(label.With(new Thickness(0, 12, 0, 0)));
        Button button = new() { Style = Ui.Style("GhostBtn"), Content = face, Padding = new Thickness(14), Margin = new Thickness(0, 0, 14, 14), BorderBrush = Ui.Brush("LineStrong"), BorderThickness = new Thickness(1.5), MinHeight = 206 };
        AutomationProperties.SetName(button, "Add game or app");
        button.Click += (_, _) => AddApplication();
        return button;
    }

    private Border Details(AppProfile profile)
    {
        ProfileStore profiles = service.Profiles;
        StackPanel body = new();
        DockPanel head = new();
        StackPanel actions = new() { Orientation = Orientation.Horizontal };
        void Action(Button button) => actions.Children.Add(button.With(new Thickness(8, 0, 0, 0)));
        if (service.OnBoard || profile.Id != profiles.Active?.Id) Action(Ui.Button("Use now", async () => await service.SelectProfile(profile.Id), "Btn", "\uE768"));
        Action(Menu("Copy settings from…", "Replace this profile's settings with an independent copy.", "\uE8C8",
        [
            .. profiles.Profiles.Where(p => p.Id != profile.Id).Select(p => (p.Name, (Func<Task>)(async () => { await service.Copy(p.Id, profile.Id); Toast($"Copied {p.Name} into {profile.Name}"); }))),
            .. service.OnboardSlots.Select(slot => ($"On-board profile {slot + 1}", (Func<Task>)(async () => { if (await service.CopyOnboard(slot, profile.Id)) Toast($"Copied on-board profile {slot + 1} into {profile.Name}"); })))
        ]));
        if (!profile.IsDefault) Action(Ui.DeleteButton("Remove", async () => await service.ChangeProfiles(p => p.Remove(profile.Id))));
        DockPanel.SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        TextBox name = new() { Text = profile.Name, Style = Ui.Style("TitleBox"), FontSize = 20, MaxLength = 60, Margin = new Thickness(-6, 0, 16, 0) };
        AutomationProperties.SetName(name, "Profile name");
        name.LostKeyboardFocus += async (_, _) => { string text = name.Text.Trim(); await service.ChangeProfiles(p => p.Rename(profile.Id, text)); };
        name.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) System.Windows.Input.Keyboard.ClearFocus(); };
        head.Children.Add(name);
        body.Children.Add(head);
        body.Children.Add(Ui.Text(profile.App is string app ? $"Active while {app} has focus." : "Used whenever no application profile matches the focused window.", "Body", wrap: true).With(new Thickness(0, 4, 0, 18)));

        AppProfile? parent = profiles.Find(profile.Parent);
        WrapPanel link = new();
        link.Children.Add(Menu(parent is null ? "Link to parent…" : "Change parent…",
            parent is null ? "Start with the parent's settings. Changes you make afterward stay in this profile." : "Keep this profile's overrides and inherit the rest from a different parent.", null,
            [.. profiles.Profiles.Where(p => p.Id != profile.Parent && profiles.CanLink(profile.Id, p.Id)).Select(p => (p.Name, (Func<Task>)(() => service.ChangeProfiles(s => s.Link(profile.Id, p.Id)))))]));
        if (parent is not null)
        {
            (int keyCount, bool lighting) = profile.Settings.DifferencesFrom(parent.Settings);
            List<string> changed = [];
            if (keyCount > 0) changed.Add($"settings on {keyCount} key{(keyCount == 1 ? "" : "s")}");
            if (lighting) changed.Add("lighting effect");
            if (profile.Gamepad != parent.Gamepad) changed.Add("gamepad");
            string own = changed.Count == 0 ? "nothing changed here" : "with its own " + string.Join(" and ", changed);
            link.Children.Add(Ui.Text($"Inherits from {parent.Name}, {own}", "Body").With(new Thickness(12, 8, 8, 0)));
            if (changed.Count > 0)
                link.Children.Add(Ui.Button("Reset overrides", async () => await service.ChangeProfiles(s => s.CopyFrom(profile.Id, s.Find(parent.Id)!)), "GhostBtn", null, "Use the parent's settings for every setting in this profile."));
            link.Children.Add(Ui.Button("Unlink", async () => await service.ChangeProfiles(s => s.Unlink(profile.Id)), "GhostBtn", null, "Remove the link and keep the settings this profile currently uses."));
        }
        body.Children.Add(link);
        Border card = Ui.Card(body, new Thickness(24, 20, 24, 20));
        card.Tag = profile.Id;
        return card;
    }

    private void Toast(string text) => ((MainWindow)Window.GetWindow(this)).ShowToast(text);

    private static Button Menu(string label, string tooltip, string? glyph, IReadOnlyList<(string Name, Func<Task> Choose)> options)
    {
        Button button = Ui.Button(label, () => { }, "Btn", glyph, tooltip);
        Popup popup = new() { PlacementTarget = button, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true };
        StackPanel items = new();
        foreach ((string name, Func<Task> choose) in options)
        {
            Button item = Ui.Button(name, async () => { popup.IsOpen = false; await choose(); }, "GhostBtn");
            item.HorizontalContentAlignment = HorizontalAlignment.Left;
            items.Children.Add(item);
        }
        popup.Child = new Border { Background = Ui.Brush("Surface"), BorderBrush = Ui.Brush("LineStrong"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(6), MinWidth = 200, Child = items };
        button.IsEnabled = options.Count > 0;
        button.Opacity = button.IsEnabled ? 1 : 0.45;
        button.Click += (_, _) => popup.IsOpen = true;
        return button;
    }

    // ── On-board memory ───────────────────────────────────────────────────────

    private void ShowOnboard()
    {
        if (!service.OnboardSlots.Any()) { onboard.Content = null; return; }
        StackPanel body = new();
        body.Children.Add(Ui.Text("On-board memory", "H2"));
        body.Children.Add(Ui.Text($"Profiles kept in the keyboard itself, also usable without BetterAula. The profiles above use the keyboard's slot {service.Profiles.HomeSlot + 1}. "
            + "While an on-board profile is in use, changes are saved to it and nothing switches automatically.", "Body", size: 12, wrap: true).With(new Thickness(0, 4, 0, 8)));
        foreach (int slot in service.OnboardSlots)
        {
            DockPanel row = new() { Margin = new Thickness(0, 8, 0, 0), MinHeight = 36 };
            FrameworkElement state = slot == service.Slot ? Ui.Badge("ACTIVE", "OnAccent", "Accent") : Ui.Button("Use now", async () => await service.SelectOnboard(slot), "Btn", "\uE768");
            DockPanel.SetDock(state, Dock.Right);
            row.Children.Add(state);
            row.Children.Add(ShellIcons.Slot(slot, 20));
            TextBlock name = Ui.Text($"Profile {slot + 1}", bold: true);
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(name.With(new Thickness(12, 0, 0, 0)));
            body.Children.Add(row);
        }
        onboard.Content = Ui.Card(body, new Thickness(24, 20, 24, 20));
    }
}
