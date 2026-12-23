using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BetterAula.Core;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>What each key sends, on the normal layer and while Fn is held.</summary>
internal sealed class KeyMapPage : UserControl, IPage
{
    private static readonly string[] Layers = ["Main", "Fn", "Fn1"];
    private readonly KeyboardService service;
    private readonly KeyboardView keys = new();
    private readonly TextBlock scope = Ui.Text("", "Body");
    private readonly StackPanel list = new();
    private readonly TextBox search = new();
    private readonly CheckBox[] held;
    private readonly Button reset;
    private readonly DockPanel picker = new();
    private int layer;

    public KeyMapPage(KeyboardService service)
    {
        this.service = service;
        StackPanel tabs = new() { Orientation = Orientation.Horizontal };
        for (int i = 0; i < Layers.Length; i++)
        {
            int target = i;
            RadioButton tab = new() { Content = Layers[i], Style = Ui.Style("Segment"), GroupName = "Layer", IsChecked = i == 0 };
            tab.Click += (_, _) => { layer = target; Refresh(); };
            tabs.Children.Add(tab);
        }
        reset = Ui.Button("Reset to default", () => Assign(p => KeyLayout.Keys.First(k => k.Position == p).FactoryCode));
        DockPanel bar = new() { Margin = new Thickness(0, 0, 0, 12) };
        Border tabHost = new() { Style = Ui.Style("SegmentHost"), Child = tabs };
        DockPanel.SetDock(reset, Dock.Right);
        bar.Children.Add(reset);
        bar.Children.Add(tabHost);
        scope.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(scope.With(new Thickness(16, 0, 0, 0)));

        held = new[] { "Ctrl", "Shift", "Alt", "Win" }.Select(name => new CheckBox { Content = name, Style = Ui.Style("Switch"), Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }).ToArray();
        StackPanel combo = Ui.Row(0, Ui.Text("Hold with it:", "Body"));
        combo.VerticalAlignment = VerticalAlignment.Center;
        foreach (CheckBox modifier in held) { modifier.Click += (_, _) => FillList(); combo.Children.Add(modifier); }
        DockPanel tools = new() { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(combo, Dock.Right);
        tools.Children.Add(combo);
        search.Width = 260;
        search.TextChanged += (_, _) => FillList();
        Grid searchBox = Ui.Placeholder(search, "Search keys and actions");
        search.Padding = new Thickness(32, 7, 10, 7);
        searchBox.HorizontalAlignment = HorizontalAlignment.Left;
        tools.Children.Add(searchBox);
        DockPanel.SetDock(tools, Dock.Top);
        picker.Children.Add(tools);
        picker.Children.Add(Ui.Scroll(list));

        Grid page = new() { Margin = new Thickness(36, 16, 36, 28) };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.35, GridUnitType.Star), MaxHeight = 460 });
        page.RowDefinitions.Add(new RowDefinition());
        page.Children.Add(bar);
        Grid.SetRow(keys, 1);
        page.Children.Add(keys);
        Border card = Ui.Card(picker, new Thickness(18, 14, 18, 14)).With(new Thickness(0, 14, 0, 0));
        Grid.SetRow(card, 2);
        page.Children.Add(card);
        Content = page;

        keys.SelectionChanged += Refresh;
        FillList();
    }

    private KeyCodes.Modifiers Held => held.Select((box, i) => box.IsChecked == true ? (KeyCodes.Modifiers)(1 << i) : 0).Aggregate((a, b) => a | b);

    private void FillList()
    {
        list.Children.Clear();
        string filter = search.Text.Trim();
        KeyCodes.Modifiers modifiers = Held;
        foreach (IGrouping<string, KeyCodes.Entry> group in KeyCodes.All
            .Where(e => (modifiers == 0 || KeyCodes.IsPlainKey(e.Code)) && (e.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || e.Group.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
            .GroupBy(e => e.Group))
        {
            list.Children.Add(Ui.Text(group.Key.ToUpperInvariant(), "Overline").With(new Thickness(0, 6, 0, 6)));
            WrapPanel row = new();
            foreach (KeyCodes.Entry entry in group)
            {
                uint code = modifiers == 0 ? entry.Code : KeyCodes.Combo(modifiers, entry.Code);
                Button pick = Ui.Button(entry.Name, () => Assign(_ => code));
                pick.Padding = new Thickness(11, 6, 11, 6);
                pick.MinWidth = 38;
                row.Children.Add(pick.With(new Thickness(0, 0, 6, 6)));
            }
            list.Children.Add(row);
        }
        if (list.Children.Count == 0) list.Children.Add(Ui.Text("Nothing matches that search.", "Body"));
    }

    private async void Assign(Func<int, uint> code)
    {
        int[] target = [.. keys.Selected];
        int on = layer;
        if (target.Length > 0) await service.Edit(board => board.WithKey(on, target, code));
    }

    internal void Show(int showLayer, params int[] positions)
    {
        layer = showLayer;
        keys.Select(positions);
        Refresh();
    }

    public void Refresh()
    {
        BoardState? board = service.Board;
        keys.IsEnabled = board is not null;
        keys.Opacity = board is null ? 0.45 : 1;
        picker.IsEnabled = board is not null && keys.Selected.Count > 0;
        picker.Opacity = picker.IsEnabled ? 1 : 0.45;
        // Only the main layer's factory codes are known.
        reset.Visibility = layer == 0 ? Visibility.Visible : Visibility.Collapsed;
        reset.IsEnabled = picker.IsEnabled;
        reset.Opacity = picker.Opacity;
        scope.Text = board is null ? "Connect the keyboard to see its settings."
            : keys.Selected.Count == 0 ? "Select a key, then choose what it should send."
            : keys.Selected.Count == 1 ? $"Now sends: {KeyCodes.Name(board.Keymaps[layer][keys.Selected.First()])}" : $"{keys.Selected.Count} keys selected.";
        if (board is null) { keys.Show(k => (k.Label, "", null)); return; }
        Color changed = ((SolidColorBrush)Ui.Brush("AccentDim")).Color;
        keys.Show(k =>
        {
            uint code = board.Keymaps[layer][k.Position];
            return code == k.FactoryCode ? (k.Label, "", null) : (KeyCodes.Name(code), k.Label, changed);
        });
    }
}
