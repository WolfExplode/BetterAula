using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>Backups of a profile's settings, and restoring them into the active profile.</summary>
internal sealed class ProfilesPage : UserControl, IPage
{
    private readonly KeyboardService service;
    private readonly StackPanel list = new();
    private readonly Button save;

    public ProfilesPage(KeyboardService service)
    {
        this.service = service;
        save = Ui.Button("Back up now", service.BackUpNow, "PrimaryBtn");
        Button folder = Ui.Button("Open folder", () =>
        {
            Directory.CreateDirectory(service.BackupFolder);
            Process.Start(new ProcessStartInfo(service.BackupFolder) { UseShellExecute = true });
        });
        DockPanel head = new() { Margin = new Thickness(0, 0, 0, 6) };
        StackPanel buttons = Ui.Row(8, folder, save);
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(Ui.Text("Backups", "H2"));
        StackPanel card = new();
        card.Children.Add(head);
        card.Children.Add(Ui.Text("The keyboard stores three profiles itself; switch between them at the top right. BetterAula backs up a profile before the first change you make to it each time the app runs. "
            + "Restoring replaces the settings of the profile that is active now.", "Body", wrap: true).With(new Thickness(0, 0, 0, 16)));
        card.Children.Add(list);
        StackPanel page = new() { Margin = new Thickness(36, 16, 36, 28), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Stretch };
        page.Children.Add(Ui.Card(card));
        Content = Ui.Scroll(page);
    }

    public void Refresh()
    {
        bool connected = service.Board is not null;
        save.IsEnabled = connected;
        save.Opacity = connected ? 1 : 0.45;
        list.Children.Clear();
        IReadOnlyList<KeyboardService.Backup> backups = service.Backups();
        if (backups.Count == 0) list.Children.Add(Ui.Text("No backups yet.", "Body", color: "Faint"));
        foreach (KeyboardService.Backup backup in backups)
        {
            DockPanel row = new() { Margin = new Thickness(0, 8, 0, 8) };
            Button restore = Ui.Button($"Restore to profile {service.Profile + 1}", async () => await service.Restore(backup));
            restore.IsEnabled = connected;
            restore.Opacity = connected ? 1 : 0.45;
            DockPanel.SetDock(restore, Dock.Right);
            row.Children.Add(restore);
            StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center };
            string from = backup.Name.Split('-') is [_, var profile, ..] && profile.StartsWith("profile", StringComparison.Ordinal) ? $"Profile {profile[7..]}" : backup.Name;
            text.Children.Add(Ui.Text($"{from} · {backup.Saved:g}", bold: true));
            text.Children.Add(Ui.Text(backup.Automatic ? "Automatic, before a change" : "Saved by you", "Body", size: 12));
            row.Children.Add(text);
            list.Children.Add(row);
        }
    }
}
