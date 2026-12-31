using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BetterAula.Core;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>A searchable list of everything a key can send, optionally combined with modifiers.</summary>
internal sealed class ActionList : DockPanel
{
    private readonly StackPanel list = new();
    private readonly TextBox search = new() { Width = 260 };
    private readonly CheckBox[] held;
    private readonly Launcher? launcher;

    public event Action<uint>? Picked;

    /// <summary>"Choose a program…" was clicked.</summary>
    public event Action? AddProgram;
    public event Action<uint>? RemoveProgram;

    /// <param name="launcher">Lists programs to open too, where given.</param>
    public ActionList(Launcher? launcher = null)
    {
        this.launcher = launcher;
        if (launcher is not null) launcher.Changed += Fill;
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
        if (launcher is not null && modifiers == 0) FillPrograms(launcher, filter);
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

    private void FillPrograms(Launcher source, string filter)
    {
        const string Title = "Launch application";
        bool all = new[] { Title, "open program", "software" }.Any(t => t.Contains(filter, StringComparison.CurrentCultureIgnoreCase));
        WrapPanel row = new();
        foreach ((uint code, string path) in source.Programs.OrderBy(p => Launcher.Name(p.Value), StringComparer.CurrentCultureIgnoreCase))
        {
            string name = Launcher.Name(path);
            if (!all && !name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)) continue;
            Button pick = Ui.Button(name, () => Picked?.Invoke(code), tooltip: path);
            pick.Content = Ui.Row(8, ShellIcons.Element(path, 16), new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            pick.Padding = new Thickness(11, 6, 11, 6);
            AutomationProperties.SetName(pick, "Launch " + name);
            MenuItem remove = new() { Header = "Remove from list" };
            remove.Click += (_, _) => RemoveProgram?.Invoke(code);
            pick.ContextMenu = new ContextMenu { Items = { remove } };
            row.Children.Add(pick.With(new Thickness(0, 0, 6, 6)));
        }
        if (all) row.Children.Add(Ui.Button("Choose a program…", () => AddProgram?.Invoke(), "GhostBtn", "\uE710").With(new Thickness(0, 0, 6, 6)));
        if (row.Children.Count == 0) return;
        list.Children.Add(Ui.Text(Title.ToUpperInvariant(), "Overline").With(new Thickness(0, 6, 0, 6)));
        list.Children.Add(row);
    }
}
