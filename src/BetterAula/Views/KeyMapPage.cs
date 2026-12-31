using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BetterAula.Core;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>What each key sends, on the main layer and while Fn or Fn1 is held.</summary>
internal sealed class KeyMapPage : UserControl, IPage
{
    private static readonly string[] Layers = ["Main", "Fn", "Fn1"];
    private readonly KeyboardService service;
    private readonly KeyboardView keys = new();
    private readonly TextBlock scope = Ui.Text("", "Body");
    private readonly Button reset;
    private readonly MenuItem clear = new() { Header = "Clear" }, resetItem = new() { Header = "Reset to default" };
    private readonly Launcher launcher;
    private readonly ActionList picker;
    private int layer;

    public KeyMapPage(KeyboardService service, Launcher launcher)
    {
        this.service = service;
        this.launcher = launcher;
        picker = new ActionList(launcher);
        StackPanel tabs = new() { Orientation = Orientation.Horizontal };
        for (int i = 0; i < Layers.Length; i++)
        {
            int target = i;
            RadioButton tab = new() { Content = Layers[i], Style = Ui.Style("Segment"), GroupName = "Layer", IsChecked = i == 0 };
            tab.Click += (_, _) => { layer = target; Refresh(); };
            tabs.Children.Add(tab);
        }
        reset = Ui.Button("Reset to default", Reset);
        DockPanel bar = new() { Margin = new Thickness(0, 0, 0, 12) };
        Border tabHost = new() { Style = Ui.Style("SegmentHost"), Child = tabs };
        DockPanel.SetDock(reset, Dock.Right);
        bar.Children.Add(reset);
        bar.Children.Add(tabHost);
        scope.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(scope.With(new Thickness(16, 0, 0, 0)));

        picker.Picked += code => Assign(_ => code);
        picker.AddProgram += () =>
        {
            if (Ui.PickLaunchFile(Window.GetWindow(this)) is string path && launcher.Add(path, CodesInUse()) is uint code) Assign(_ => code);
        };
        picker.RemoveProgram += code =>
        {
            if (CodesInUse().Contains(code)) Ui.Toast("A key still opens this. Change that key first, in every profile that has it.");
            else launcher.Remove(code);
        };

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
        clear.Click += (_, _) => Clear();
        resetItem.Click += (_, _) => Reset();
        keys.ContextMenu = new ContextMenu { Items = { clear, resetItem } };
        keys.ContextMenuOpening += (_, e) =>
        {
            if (service.Board is not BoardState board || keys.Selected.Count == 0) { e.Handled = true; return; }
            // On the main layer both would do the same.
            clear.Visibility = layer == 0 ? Visibility.Collapsed : Visibility.Visible;
            clear.IsEnabled = keys.Selected.Any(p => board.Keymaps[layer][p] != KeyLayout.At(p).FactoryCode);
            resetItem.IsEnabled = keys.Selected.Any(p => board.Keymaps[layer][p] != KeyLayout.DefaultCode(layer, p));
        };
    }

    /// <summary>Makes the selected keys send their own key again. On the Fn layers that is what a key without a binding holds.</summary>
    private void Clear() => Assign(p => KeyLayout.At(p).FactoryCode);

    /// <summary>Gives the selected keys back what this layer had from the factory.</summary>
    private void Reset()
    {
        int on = layer;
        Assign(p => KeyLayout.DefaultCode(on, p));
    }

    /// <summary>Everything keys send in the app's profiles and the slot in use.</summary>
    private HashSet<uint> CodesInUse() =>
        [.. service.Profiles.Profiles.Select(p => p.Settings).Append(service.Board).OfType<BoardState>().SelectMany(b => b.Keymaps).SelectMany(map => map.Values)];

    private string NameOf(uint code) => launcher.Programs.TryGetValue(code, out string? path) ? Launcher.Name(path) : KeyCodes.Name(code);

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

    public KeyboardView? Keys => keys;

    public void Refresh()
    {
        BoardState? board = service.Board;
        keys.IsEnabled = board is not null;
        keys.Opacity = board is null ? 0.45 : 1;
        picker.IsEnabled = board is not null && keys.Selected.Count > 0;
        picker.Opacity = picker.IsEnabled ? 1 : 0.45;
        reset.IsEnabled = picker.IsEnabled;
        reset.Opacity = picker.Opacity;
        scope.Text = board is null ? "Connect the keyboard to see its settings."
            : keys.Selected.Count == 0 ? "Select a key, then choose what it should send."
            : keys.Selected.Count == 1 ? $"{(launcher.Programs.ContainsKey(board.Keymaps[layer][keys.Selected.First()]) ? "Now opens" : "Now sends")}: {NameOf(board.Keymaps[layer][keys.Selected.First()])}" : $"{keys.Selected.Count} keys selected.";
        if (board is null) { keys.Show(k => (k.Label, "", null)); return; }
        Color changed = ((SolidColorBrush)Ui.Brush("AccentDim")).Color;
        keys.Show(k =>
        {
            uint code = board.Keymaps[layer][k.Position];
            return code == k.FactoryCode ? (k.Label, "", null) : (NameOf(code), k.Label, changed);
        });
    }
}
