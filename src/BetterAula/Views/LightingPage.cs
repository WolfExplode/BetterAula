using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BetterAula.Core;
using BetterAula.Device;
using BetterAula.Services;

namespace BetterAula.Views;

/// <summary>Effects for the keys and the side strip, and per-key colours.</summary>
internal sealed class LightingPage : UserControl, IPage
{
    private static readonly string[] Swatches = ["FFFFFF", "FF0000", "FF5000", "FFB400", "FFFF00", "50FF00", "00FF50", "00FFFF", "0080FF", "0000FF", "8000FF", "FF00C8", "000000"];
    private readonly KeyboardService service;
    private readonly KeyboardView keys = new();
    private readonly WrapPanel effects = new();
    private readonly StackPanel color = new();
    private readonly TextBox hex = new() { Width = 96, Padding = new Thickness(8, 5, 8, 5), MaxLength = 7 };
    private readonly Border current = new() { Width = 30, Height = 30, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1) };
    private readonly CheckBox multicolor = new() { Style = Ui.Style("Switch"), Content = "Multicolour", Margin = new Thickness(0, 0, 0, 16) };
    private readonly TextBlock scope = Ui.Text("", "Body", wrap: true);
    private readonly ValueSlider mainBright, sideBright, speed;
    private readonly Grid cards = new();
    private readonly AppSettings settings;
    private readonly ScheduledBrightness schedule;
    private readonly CheckBox follow = new() { Style = Ui.Style("Switch"), Content = "Follow Twinkle Tray's schedule" };
    private readonly ValueSlider minimum = new("Never dim below", 0, 100, 1, "%", "0");
    private readonly TextBlock scheduleStatus = Ui.Text("", "Body", wrap: true);
    private bool side;

    public LightingPage(KeyboardService service, AppSettings settings, ScheduledBrightness schedule)
    {
        this.service = service;
        this.settings = settings;
        this.schedule = schedule;
        mainBright = new("Brightness", 0, LightEffects.MainBrightness, 1, "", "0");
        sideBright = new("Brightness", 0, LightEffects.SideBrightness, 1, "", "0");
        speed = new("Speed", 0, LightEffects.Speed, 1, "", "0");
        mainBright.Committed += async v => await service.Edit(b => b.WithBrightness(false, v));
        sideBright.Committed += async v => await service.Edit(b => b.WithBrightness(true, v));
        // Rounded, because a typed value can have decimals.
        speed.Committed += v => EditLight(l => l with { Speed = (byte)Math.Round(v) });

        StackPanel tabs = new() { Orientation = Orientation.Horizontal };
        foreach (bool isSide in new[] { false, true })
        {
            RadioButton tab = new() { Content = isSide ? "Side strip" : "Keys", Style = Ui.Style("Segment"), GroupName = "LightZone", IsChecked = !isSide };
            tab.Click += (_, _) => { side = isSide; Refresh(); };
            tabs.Children.Add(tab);
        }
        DockPanel bar = new() { Margin = new Thickness(0, 0, 0, 12) };
        bar.Children.Add(new Border { Style = Ui.Style("SegmentHost"), Child = tabs });
        scope.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(scope.With(new Thickness(16, 0, 0, 0)));

        multicolor.Click += (_, _) =>
        {
            byte index = multicolor.IsChecked == true ? LightEffects.Multicolor : LightEffects.SingleColor;
            EditLight(l => l with { ColorByte = (byte)(l.ColorByte & 0xF0 | index) });
        };
        WrapPanel swatches = new() { Margin = new Thickness(0, 0, 0, 12) };
        foreach (string value in Swatches)
        {
            Rgb rgb = Parse(value)!.Value;
            Button swatch = Ui.Button("", () => SetColor(rgb), "GhostBtn", null, "#" + value);
            AutomationProperties.SetName(swatch, "#" + value);
            swatch.Padding = new Thickness(3);
            swatch.Content = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(6), Background = Paint(rgb), BorderBrush = Ui.Brush("LineStrong"), BorderThickness = new Thickness(1) };
            swatches.Children.Add(swatch);
        }
        color.Children.Add(swatches);
        current.BorderBrush = Ui.Brush("LineStrong");
        AutomationProperties.SetName(hex, "Colour code");
        color.Children.Add(Ui.Row(10, current, hex));
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitHex(); };
        hex.LostKeyboardFocus += (_, _) => CommitHex();

        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        StackPanel colorCard = new();
        colorCard.Children.Add(multicolor);
        colorCard.Children.Add(color);
        AddCard(0, "Effect", effects);
        AddCard(1, "Colour", colorCard);
        StackPanel sliders = new();
        foreach (ValueSlider slider in new[] { mainBright, sideBright, speed }) sliders.Children.Add(slider);
        AddCard(2, "Intensity", sliders);

        StackPanel page = new() { Margin = new Thickness(36, 16, 36, 28) };
        page.Children.Add(bar);
        page.Children.Add(keys);
        page.Children.Add(cards.With(new Thickness(0, 14, 0, 0)));
        page.Children.Add(ScheduleCard().With(new Thickness(0, 14, 0, 0)));
        Content = Ui.Scroll(page);
        keys.SelectionChanged += Refresh;
    }

    private Border ScheduleCard()
    {
        follow.Click += async (_, _) => { bool on = follow.IsChecked == true; settings.Edit(o => o with { FollowTwinkleTray = on }); await schedule.Check(); };
        minimum.Committed += async v => { settings.Edit(o => o with { ScheduleMinimum = Math.Round(v) / 100 }); await schedule.Check(); };
        schedule.Changed += ShowSchedule;
        StackPanel left = new();
        left.Children.Add(Ui.Text("Schedule", "H2").With(new Thickness(0, 0, 0, 14)));
        left.Children.Add(follow);
        left.Children.Add(scheduleStatus.With(new Thickness(0, 10, 24, 0)));
        Grid row = new();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.4, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(left);
        minimum.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(minimum, 1);
        row.Children.Add(minimum);
        return Ui.Card(row);
    }

    private void ShowSchedule()
    {
        bool on = settings.Options.FollowTwinkleTray;
        follow.IsChecked = on;
        minimum.Set(settings.Options.ScheduleMinimum * 100);
        minimum.IsEnabled = on;
        minimum.Opacity = on ? 1 : 0.35;
        scheduleStatus.Text = on ? schedule.Status : "Dims the keys and the side strip along with your screens. The brightness you set here is used at 100%.";
    }

    private void AddCard(int column, string title, UIElement content)
    {
        StackPanel panel = new();
        panel.Children.Add(Ui.Text(title, "H2").With(new Thickness(0, 0, 0, 14)));
        panel.Children.Add(content);
        Border card = Ui.Card(panel).With(new Thickness(column == 0 ? 0 : 8, 0, column == 2 ? 0 : 8, 0));
        Grid.SetColumn(card, column);
        cards.Children.Add(card);
    }

    private static SolidColorBrush Paint(Rgb c) => new(Color.FromRgb(c.R, c.G, c.B));

    internal static Rgb? Parse(string text)
    {
        text = text.Trim().TrimStart('#');
        return text.Length == 6 && int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value)
            ? new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value) : null;
    }

    private bool PerKey => !side && service.Board?.MainLight.Mode == LightEffects.PerKey;

    private async void EditLight(Func<Light, Light> change)
    {
        bool onSide = side;
        await service.Edit(b => onSide ? b with { SideLight = change(b.SideLight) } : b with { MainLight = change(b.MainLight) });
    }

    private async void SetColor(Rgb rgb)
    {
        if (PerKey)
        {
            IReadOnlyCollection<int> target = keys.SelectedOrAll;
            await service.Edit(b => b.WithColor(target, rgb));
        }
        else EditLight(l => l with { Color = rgb, ColorByte = (byte)(l.ColorByte & 0xF0 | LightEffects.SingleColor) });
    }

    private void CommitHex()
    {
        if (service.Board is not BoardState board) return;
        if (Parse(hex.Text) is Rgb rgb) { if (rgb != Shown(board)) SetColor(rgb); }
        else hex.Text = Shown(board) is Rgb old ? Format(old) : "";
    }

    private static string Format(Rgb c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>The colour being edited, or null when the selected keys have different ones.</summary>
    private Rgb? Shown(BoardState board)
    {
        if (!PerKey) return side ? board.SideLight.Color : board.MainLight.Color;
        Rgb[] colors = [.. keys.SelectedOrAll.Select(k => board.Colors[k]).Distinct().Take(2)];
        return colors.Length == 1 ? colors[0] : null;
    }

    internal void ShowSide(bool showSide) { side = showSide; Refresh(); }

    public KeyboardView? Keys => keys;

    public void Refresh()
    {
        ShowSchedule();
        BoardState? board = service.Board;
        cards.IsEnabled = keys.IsEnabled = board is not null;
        cards.Opacity = keys.Opacity = board is null ? 0.45 : 1;
        if (board is null) { scope.Text = "Connect the keyboard to see its settings."; keys.Show(k => (k.Label, "", null)); return; }

        Light light = side ? board.SideLight : board.MainLight;
        LightEffects.Effect[] all = side ? LightEffects.Side : LightEffects.Main;
        LightEffects.Effect effect = light.Mode < all.Length ? all[light.Mode] : new LightEffects.Effect("Unknown");
        bool multi = (light.ColorByte & 0x0F) == LightEffects.Multicolor;
        effects.Children.Clear();
        for (int i = 0; i < all.Length; i++)
        {
            byte mode = (byte)i;
            RadioButton pick = new() { Content = all[i].Name, Style = Ui.Style("Tile"), Padding = new Thickness(11, 7, 11, 7), Margin = new Thickness(0, 0, 6, 6), IsChecked = i == light.Mode, GroupName = "Effect" };
            pick.Click += (_, _) => EditLight(l => l with { Mode = mode });
            effects.Children.Add(pick);
        }
        scope.Text = PerKey ? keys.Selected.Count == 0 ? "Select keys, then pick their colour. With none selected, the colour goes to every key." : $"{keys.Selected.Count} selected."
            : side ? "The light strip on the side of the keyboard." : "Choose Per-key colours to paint individual keys.";
        multicolor.Visibility = effect.HasColor ? Visibility.Visible : Visibility.Collapsed;
        multicolor.IsChecked = multi;
        bool pickable = PerKey || effect.HasColor;
        color.IsEnabled = pickable;
        color.Opacity = pickable ? 1 : 0.35;
        Rgb? shown = Shown(board);
        hex.Text = shown is Rgb value ? Format(value) : "";
        current.Background = shown is Rgb c ? Paint(c) : Brushes.Transparent;

        ValueSlider bright = side ? sideBright : mainBright;
        bool fine = LightEffects.CanDim(light, side);
        bright.SetStep(fine ? 0.01 : 1, fine ? "0.00" : "0");
        bright.ToolTip = fine ? null : "This effect makes its own colours, so only the keyboard's whole steps work.";
        bright.Set(board.Brightness(side));
        mainBright.Visibility = side ? Visibility.Collapsed : Visibility.Visible;
        sideBright.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        speed.Set(light.Speed);
        speed.IsEnabled = effect.HasSpeed;

        keys.Show(k => (k.Label, "", PerKey ? Color.FromRgb(board.Colors[k.Position].R, board.Colors[k.Position].G, board.Colors[k.Position].B) : null));
    }
}
