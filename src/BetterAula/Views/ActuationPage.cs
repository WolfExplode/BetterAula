using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BetterAula.Core;
using BetterAula.Device;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>How far keys travel before they register: actuation point, Rapid Trigger and dead zones, per key.</summary>
internal sealed class ActuationPage : UserControl, IPage
{
    private readonly KeyboardService service;
    private readonly KeyboardView keys = new();
    private readonly TextBlock scope = Ui.Text("", "Body");
    private readonly ValueSlider point = new("Actuation point", BoardState.MinActuation, BoardState.MaxTravel, 0.01);
    private readonly CheckBox rapid = Toggle("Rapid Trigger"), dead = Toggle("Dead zones");
    private readonly ValueSlider press = new("Press", 0.01, BoardState.MaxSensitivity, 0.01), release = new("Release", 0.01, BoardState.MaxSensitivity, 0.01);
    private readonly ValueSlider top = new("Top", 0, BoardState.MaxDeadZone, 0.01), bottom = new("Bottom", 0, BoardState.MaxDeadZone, 0.01);
    private readonly Grid cards = new();

    public ActuationPage(KeyboardService service)
    {
        this.service = service;
        StackPanel tools = Ui.Row(8,
            Ui.Button("All", () => keys.Select(KeyLayout.Positions), "GhostBtn"),
            Ui.Button("WASD", () => keys.Select([30, 43, 44, 45]), "GhostBtn"),
            Ui.Button("Clear", () => keys.Select([]), "GhostBtn"));
        DockPanel bar = new() { Margin = new Thickness(0, 12, 0, 12) };
        DockPanel.SetDock(tools, Dock.Right);
        bar.Children.Add(tools);
        scope.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(scope);

        for (int i = 0; i < 3; i++) cards.ColumnDefinitions.Add(new ColumnDefinition());
        AddCard(0, "Actuation", "How far down a key registers. Lower is faster, higher prevents accidental presses.", point);
        AddCard(1, null, "Resets a key as soon as it moves up and fires again as soon as it moves down, by these distances.", rapid, press, release);
        AddCard(2, null, "Ignores movement at the very top and bottom of the key's travel.", dead, top, bottom);

        StackPanel page = new() { Margin = new Thickness(36, 16, 36, 28) };
        page.Children.Add(keys);
        page.Children.Add(bar);
        page.Children.Add(cards);
        Content = Ui.Scroll(page);

        keys.SelectionChanged += Refresh;
        point.Committed += mm => Edit((b, k) => b.WithActuation(k, mm));
        rapid.Click += (_, _) => { bool on = rapid.IsChecked == true; Edit((b, k) => b.WithRapidTrigger(k, on)); };
        press.Committed += mm => Edit((b, k) => b.WithRapidTrigger(k, press: mm));
        release.Committed += mm => Edit((b, k) => b.WithRapidTrigger(k, release: mm));
        dead.Click += (_, _) => { bool on = dead.IsChecked == true; Edit((b, k) => b.WithDeadZones(k, on)); };
        top.Committed += mm => Edit((b, k) => b.WithDeadZones(k, top: mm));
        bottom.Committed += mm => Edit((b, k) => b.WithDeadZones(k, bottom: mm));
    }

    private static CheckBox Toggle(string text) => new() { Style = Ui.Style("Switch"), Content = Ui.Text(text, "H2"), Margin = new Thickness(0, 0, 0, 6) };

    private void AddCard(int column, string? title, string help, params UIElement[] children)
    {
        StackPanel panel = new();
        TextBlock text = Ui.Text(help, "Body", size: 12, wrap: true).With(new Thickness(0, 4, 0, 16));
        if (title is not null) panel.Children.Add(Ui.Text(title, "H2"));
        else { panel.Children.Add(children[0]); children = children[1..]; }
        panel.Children.Add(text);
        foreach (UIElement child in children) panel.Children.Add(child);
        Border card = Ui.Card(panel).With(new Thickness(column == 0 ? 0 : 8, 0, column == 2 ? 0 : 8, 0));
        Grid.SetColumn(card, column);
        cards.Children.Add(card);
    }

    private async void Edit(Func<BoardState, IReadOnlyCollection<int>, BoardState> change)
    {
        IReadOnlyCollection<int> target = keys.SelectedOrAll;
        await service.Edit(board => change(board, target));
    }

    internal void SelectKeys(params int[] positions) => keys.Select(positions);

    public KeyboardView? Keys => keys;

    public void Refresh()
    {
        BoardState? board = service.Board;
        cards.IsEnabled = keys.IsEnabled = board is not null;
        cards.Opacity = keys.Opacity = board is null ? 0.45 : 1;
        scope.Text = board is null ? "Connect the keyboard to see its settings."
            : keys.Selected.Count == 0 ? "Editing all keys. Click or drag over keys to change only those."
            : keys.Selected.Count == 1 ? "Editing 1 key." : $"Editing {keys.Selected.Count} keys.";
        if (board is null) { keys.Show(k => (k.Label, "", null)); return; }

        keys.Show(k =>
        {
            RapidTrigger rt = board.RapidTrigger[k.Position];
            return (k.Label, $"{board.ToMm(board.Actuation[k.Position].Distance):0.00}{(rt.Mode != 0 ? " RT" : "")}",
                rt.Mode != 0 ? ((SolidColorBrush)Ui.Brush("AccentDim")).Color : null);
        });
        int[] target = [.. keys.SelectedOrAll];
        double? Same<T>(Func<int, T> value, Func<T, double> convert) where T : struct
        {
            T first = value(target[0]);
            return target.All(k => value(k).Equals(first)) ? convert(first) : null;
        }
        double? Mm(Func<int, int> units) => Same(units, board.ToMm);
        bool? On(Func<int, bool> value) => Same(value, v => v ? 1 : 0) is double same ? same == 1 : null;
        point.Set(Mm(k => board.Actuation[k].Distance));
        rapid.IsChecked = On(k => board.RapidTrigger[k].Mode != 0);
        press.Set(Mm(k => board.RapidTrigger[k].Press));
        release.Set(Mm(k => board.RapidTrigger[k].Release));
        press.IsEnabled = release.IsEnabled = rapid.IsChecked != false;
        dead.IsChecked = On(k => board.DeadZones[k].Enabled != 0);
        top.Set(Mm(k => board.DeadZones[k].Top));
        bottom.Set(Mm(k => board.DeadZones[k].Bottom));
        top.IsEnabled = bottom.IsEnabled = dead.IsChecked != false;
    }
}
