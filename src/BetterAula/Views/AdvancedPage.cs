using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BetterAula.Core;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>Snap tap (SOCD), mod-tap and toggle keys on the main layer.</summary>
internal sealed class AdvancedPage : UserControl, IPage
{
    private static readonly (AdvancedType Type, string Name, string Help)[] Kinds =
    [
        (AdvancedType.SnapTap, "Snap tap", "Decides what happens when two opposite keys, such as A and D, are held together. Also called SOCD. Some online games and tournaments ban it, so check the rules first."),
        (AdvancedType.ModTap, "Mod-tap", "One action when tapped and another when held."),
        (AdvancedType.Toggle, "Toggle", "A tap keeps the action held down until the next tap. Holding the key works normally.")
    ];

    private readonly KeyboardService service;
    private readonly KeyboardView keys = new();
    private readonly TextBlock scope = Ui.Text("", "Body");
    private readonly StackPanel editor = new();
    private readonly WrapPanel presets = new();
    private readonly ActionList actions = new() { Width = 640, Height = 320 };
    private readonly Popup popup;
    private Action<uint>? picking;

    // The unsaved choices for the selected keys.
    private AdvancedType kind;
    private uint first, second;
    private int delay = 200;
    private SnapTapMode mode = SnapTapMode.LastWins;
    private (string Keys, AdvancedKey Stored) loaded;

    public AdvancedPage(KeyboardService service)
    {
        this.service = service;
        popup = new Popup
        {
            StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Top,
            Child = new Border { Style = Ui.Style("Card"), Background = Ui.Brush("Surface"), BorderBrush = Ui.Brush("LineStrong"), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 6), Child = actions }
        };
        actions.Picked += code => { popup.IsOpen = false; picking?.Invoke(code); Render(); };

        StackPanel page = new() { Margin = new Thickness(36, 16, 36, 28) };
        page.Children.Add(scope.With(new Thickness(0, 0, 0, 12)));
        page.Children.Add(keys);
        StackPanel ready = new();
        ready.Children.Add(Ui.Text("Presets", "H2"));
        ready.Children.Add(Ui.Text("Each sets up the keys it names and replaces what they had. Click one that is on to remove it. Ctrl+Z undoes.", "Body", size: 12, wrap: true).With(new Thickness(0, 4, 0, 12)));
        ready.Children.Add(presets);
        page.Children.Add(Ui.Card(ready).With(new Thickness(0, 14, 0, 0)));
        page.Children.Add(Ui.Card(editor).With(new Thickness(0, 14, 0, 0)));
        page.Children.Add(popup);
        Content = Ui.Scroll(page);
        keys.SelectionChanged += Refresh;
    }

    public KeyboardView? Keys => keys;

    /// <summary>The selected keys in board order, so a pair always reads the same way.</summary>
    private int[] Target => [.. KeyLayout.Keys.Where(k => keys.Selected.Contains(k.Position)).Select(k => k.Position)];

    private static string Label(int position) => KeyLayout.Keys.First(k => k.Position == position).Label;

    private static string KindName(AdvancedType type) => type switch
    {
        AdvancedType.SnapTap => "Snap tap",
        AdvancedType.ModTap => "Mod-tap",
        AdvancedType.Toggle => "Toggle",
        AdvancedType.DynamicKeystroke => "DKS",
        AdvancedType.MultiPoint => "Multi-point",
        AdvancedType.EndKey => "On release",
        _ => "Other"
    };

    internal void Select(params int[] positions) => keys.Select(positions);

    public void Refresh()
    {
        BoardState? board = service.Board;
        keys.IsEnabled = editor.IsEnabled = presets.IsEnabled = board is not null;
        ShowPresets(board);
        keys.Opacity = presets.Opacity = board is null ? 0.45 : 1;
        if (board is null)
        {
            scope.Text = "Connect the keyboard to see its settings.";
            keys.Show(k => (k.Label, "", null));
            loaded = default;
            editor.Children.Clear();
            editor.Children.Add(Ui.Text("Not connected.", "Body"));
            return;
        }
        Color marked = ((SolidColorBrush)Ui.Brush("AccentDim")).Color;
        keys.Show(k => board.Advanced[k.Position] is { Type: not AdvancedType.None } set ? (k.Label, KindName(set.Type), marked) : (k.Label, "", null));

        int[] target = Target;
        scope.Text = target.Length switch
        {
            0 => "Select one key for a mod-tap or toggle, or two keys for snap tap.",
            1 => $"{Label(target[0])} selected. Ctrl+click a second key for snap tap.",
            2 => $"{Label(target[0])} and {Label(target[1])} selected.",
            _ => "Select one or two keys."
        };
        // Reload the editor only when the selection or what is stored changed, so other updates don't discard choices being made.
        AdvancedKey stored = target.Length is 1 or 2 ? board.Advanced[target[0]] : AdvancedKey.None;
        if (target.Length == 2 && board.Advanced[target[1]] != stored) stored = AdvancedKey.None;
        (string, AdvancedKey) now = (string.Join(',', target), stored);
        if (now != loaded || editor.Children.Count == 0) { loaded = now; Load(stored, target.Length); }
        Render();
    }

    private void ShowPresets(BoardState? board)
    {
        presets.Children.Clear();
        foreach (AdvancedPreset preset in AdvancedPreset.All)
        {
            bool on = board is not null && preset.IsOn(board);
            Button button = Ui.Button(preset.Name, () => Apply(on ? preset.Remove : preset.Apply), on ? "PrimaryBtn" : "Btn", on ? "\uE73E" : null, preset.Help);
            System.Windows.Automation.AutomationProperties.SetName(button, preset.Name + (on ? ", on" : ""));
            presets.Children.Add(button.With(new Thickness(0, 0, 8, 8)));
        }
    }

    private void Load(AdvancedKey stored, int count)
    {
        (kind, first, second, delay, mode) = (count == 2 ? AdvancedType.SnapTap : AdvancedType.ModTap, 0, 0, 200, SnapTapMode.LastWins);
        switch (stored.Type)
        {
            case AdvancedType.SnapTap: kind = AdvancedType.SnapTap; mode = stored.AsSnapTap().Mode; break;
            case AdvancedType.ModTap: kind = AdvancedType.ModTap; (first, second, delay) = stored.AsModTap(); break;
            case AdvancedType.Toggle: kind = AdvancedType.Toggle; (first, delay) = stored.AsToggle(); break;
        }
    }

    private void Render()
    {
        editor.Children.Clear();
        if (service.Board is not BoardState board) return;
        int[] target = Target;
        if (target.Length is not (1 or 2)) { editor.Children.Add(Ui.Text("Nothing selected to set up.", "Body")); return; }
        int key = target[0];
        AdvancedKey stored = loaded.Stored;

        // A stored snap tap belongs to two keys, so show the pair even when only one of them is selected.
        int[]? pair = target.Length == 2 ? target : stored.Type == AdvancedType.SnapTap && stored.IsValidFor(key) ? [stored.AsSnapTap().First, stored.AsSnapTap().Second] : null;
        if (pair is not null && stored.Type == AdvancedType.SnapTap && stored.IsValidFor(key)) pair = [stored.AsSnapTap().First, stored.AsSnapTap().Second];

        DockPanel head = new() { Margin = new Thickness(0, 0, 0, 10) };
        StackPanel buttons = Ui.Row(8);
        if (target.Any(k => board.Advanced[k].Type != AdvancedType.None))
            buttons.Children.Add(Ui.Button(stored.Type == AdvancedType.None ? "Remove from both" : $"Remove {KindName(stored.Type)}", () => Apply(b => target.Aggregate(b, (s, k) => s.WithAdvanced(k, AdvancedKey.None)))));
        AdvancedKey? wanted = Wanted(key, pair);
        Button apply = Ui.Button("Apply", () => { if (wanted is AdvancedKey value) Apply(b => b.WithAdvanced(key, value)); }, "PrimaryBtn");
        apply.IsEnabled = wanted is not null && wanted != stored;
        apply.Opacity = apply.IsEnabled ? 1 : 0.45;
        buttons.Children.Add(apply.With(new Thickness(8, 0, 0, 0)));
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        StackPanel tiles = new() { Orientation = Orientation.Horizontal };
        foreach ((AdvancedType type, string name, _) in Kinds)
        {
            bool fits = type == AdvancedType.SnapTap ? pair is not null : target.Length == 1;
            RadioButton tile = new()
            {
                Content = name, Style = Ui.Style("Tile"), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0), GroupName = "AdvancedKind",
                IsChecked = type == kind, IsEnabled = fits, Opacity = fits ? 1 : 0.4
            };
            tile.Click += (_, _) => { kind = type; Render(); };
            tiles.Children.Add(tile);
        }
        head.Children.Add(tiles);
        editor.Children.Add(head);
        editor.Children.Add(Ui.Text(Kinds.First(k => k.Type == kind).Help, "Body", wrap: true).With(new Thickness(0, 0, 0, 16)));
        if (stored.Type is not (AdvancedType.None or AdvancedType.SnapTap or AdvancedType.ModTap or AdvancedType.Toggle))
            editor.Children.Add(Ui.Text($"This key has a {KindName(stored.Type)} setting made elsewhere. BetterAula can keep or remove it, but not edit it. Applying replaces it.", color: "Warning", wrap: true).With(new Thickness(0, 0, 0, 16)));

        switch (kind)
        {
            case AdvancedType.SnapTap when pair is not null:
                StackPanel modes = new() { Orientation = Orientation.Horizontal };
                foreach ((SnapTapMode value, string text) in new[]
                {
                    (SnapTapMode.LastWins, "Last pressed wins"), (SnapTapMode.FirstKeyWins, $"{Label(pair[0])} always wins"),
                    (SnapTapMode.SecondKeyWins, $"{Label(pair[1])} always wins"), (SnapTapMode.BothCancel, "They cancel out")
                })
                {
                    RadioButton choice = new() { Content = text, Style = Ui.Style("Segment"), GroupName = "SnapTapMode", IsChecked = value == mode };
                    choice.Click += (_, _) => { mode = value; Render(); };
                    modes.Children.Add(choice);
                }
                editor.Children.Add(Field($"When {Label(pair[0])} and {Label(pair[1])} are both held", new Border { Style = Ui.Style("SegmentHost"), Child = modes }));
                break;
            case AdvancedType.ModTap:
                editor.Children.Add(Ui.Row(28, Field("Tapped", Picker(first, code => first = code)), Field("Held", Picker(second, code => second = code)), Delay("Counts as held after")));
                break;
            case AdvancedType.Toggle:
                editor.Children.Add(Ui.Row(28, Field("Action", Picker(first, code => first = code)), Delay("Works normally if held for")));
                break;
        }
    }

    /// <summary>What Apply would store, or null while something is still missing.</summary>
    private AdvancedKey? Wanted(int key, int[]? pair) => kind switch
    {
        AdvancedType.SnapTap when pair is not null => AdvancedKey.SnapTap(pair[0], pair[1], mode),
        AdvancedType.ModTap when first != 0 && second != 0 => AdvancedKey.ModTap(key, first, second, delay),
        AdvancedType.Toggle when first != 0 => AdvancedKey.Toggle(key, first, delay),
        _ => null
    };

    private static StackPanel Field(string title, UIElement content)
    {
        StackPanel field = new();
        field.Children.Add(Ui.Text(title, bold: true).With(new Thickness(0, 0, 0, 8)));
        field.Children.Add(content);
        return field;
    }

    private Button Picker(uint code, Action<uint> set)
    {
        Button button = null!;
        button = Ui.Button(code == 0 ? "Choose…" : KeyCodes.Name(code), () =>
        {
            picking = set;
            popup.PlacementTarget = button;
            popup.IsOpen = true;
            // After the popup is up and the click has let go of the focus, so typing goes to the search box.
            Dispatcher.BeginInvoke(actions.Restart, System.Windows.Threading.DispatcherPriority.Input);
        });
        button.MinWidth = 150;
        return button;
    }

    private ValueSlider Delay(string title)
    {
        ValueSlider slider = new(title, 50, 1000, 10, "ms", "0") { Width = 300 };
        slider.Set(delay);
        slider.Committed += value => { delay = (int)Math.Round(value); Dispatcher.BeginInvoke(Render); };
        return slider;
    }

    private async void Apply(Func<BoardState, BoardState> change) => await service.Edit(change);
}
