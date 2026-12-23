using System.Windows;
using System.Windows.Controls;
using BetterAula.Core;

namespace BetterAula.Views;

/// <summary>A searchable list of everything a key can send, optionally combined with modifiers.</summary>
internal sealed class ActionList : DockPanel
{
    private readonly StackPanel list = new();
    private readonly TextBox search = new() { Width = 260 };
    private readonly CheckBox[] held;

    public event Action<uint>? Picked;

    public ActionList()
    {
        held = new[] { "Ctrl", "Shift", "Alt", "Win" }.Select(name => new CheckBox { Content = name, Style = Ui.Style("Switch"), Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }).ToArray();
        StackPanel combo = Ui.Row(0, Ui.Text("Hold with it:", "Body"));
        combo.VerticalAlignment = VerticalAlignment.Center;
        foreach (CheckBox modifier in held) { modifier.Click += (_, _) => Fill(); combo.Children.Add(modifier); }
        DockPanel tools = new() { Margin = new Thickness(0, 0, 0, 10) };
        SetDock(combo, Dock.Right);
        tools.Children.Add(combo);
        search.TextChanged += (_, _) => Fill();
        Grid searchBox = Ui.Placeholder(search, "Search keys and actions");
        search.Padding = new Thickness(32, 7, 10, 7);
        searchBox.HorizontalAlignment = HorizontalAlignment.Left;
        tools.Children.Add(searchBox);
        SetDock(tools, Dock.Top);
        Children.Add(tools);
        Children.Add(Ui.Scroll(list));
        Fill();
    }

    /// <summary>Clears the search and modifiers and puts the cursor in the search box.</summary>
    public void Restart()
    {
        foreach (CheckBox modifier in held) modifier.IsChecked = false;
        search.Text = "";
        Fill();
        search.Focus();
    }

    private void Fill()
    {
        list.Children.Clear();
        string filter = search.Text.Trim();
        KeyCodes.Modifiers modifiers = held.Select((box, i) => box.IsChecked == true ? (KeyCodes.Modifiers)(1 << i) : 0).Aggregate((a, b) => a | b);
        foreach (IGrouping<string, KeyCodes.Entry> group in KeyCodes.All
            .Where(e => (modifiers == 0 || KeyCodes.IsPlainKey(e.Code)) && (e.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || e.Group.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
            .GroupBy(e => e.Group))
        {
            list.Children.Add(Ui.Text(group.Key.ToUpperInvariant(), "Overline").With(new Thickness(0, 6, 0, 6)));
            WrapPanel row = new();
            foreach (KeyCodes.Entry entry in group)
            {
                uint code = modifiers == 0 ? entry.Code : KeyCodes.Combo(modifiers, entry.Code);
                Button pick = Ui.Button(entry.Name, () => Picked?.Invoke(code));
                pick.Padding = new Thickness(11, 6, 11, 6);
                pick.MinWidth = 38;
                row.Children.Add(pick.With(new Thickness(0, 0, 6, 6)));
            }
            list.Children.Add(row);
        }
        if (list.Children.Count == 0) list.Children.Add(Ui.Text("Nothing matches that search.", "Body"));
    }
}
