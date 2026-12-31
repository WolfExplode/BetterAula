using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BetterAula.Core;

namespace BetterAula.Views;

/// <summary>The 84 keys, drawn to scale. Click selects, Ctrl or Shift+click adds, dragging selects a box, Ctrl+A selects all. Right-clicking a key outside the selection selects it.</summary>
internal sealed class KeyboardView : Border
{
    private const double Unit = 58, Gap = 5;
    private sealed record Cap(Border Border, Border Glow, TextBlock Main, TextBlock Sub);

    private readonly Canvas canvas = new() { Width = KeyLayout.Columns * Unit, Height = KeyLayout.Rows * Unit, Background = Brushes.Transparent };
    private readonly Dictionary<int, Cap> caps = [];
    private readonly Rectangle box = new() { Stroke = Ui.Brush("Accent"), StrokeThickness = 1, Fill = new SolidColorBrush(Color.FromArgb(36, 46, 197, 234)), Visibility = Visibility.Collapsed };
    private readonly HashSet<int> selected = [];
    private IReadOnlySet<int> pressed = new HashSet<int>();
    private IReadOnlyDictionary<int, double> depths = new Dictionary<int, double>();
    private HashSet<int> beforeDrag = [];
    private Point? dragFrom;

    public event Action? SelectionChanged;
    public IReadOnlyCollection<int> Selected => selected;
    /// <summary>The selected keys, or every key when none is selected.</summary>
    public IReadOnlyCollection<int> SelectedOrAll => selected.Count > 0 ? selected.ToArray() : KeyLayout.Positions;

    public KeyboardView()
    {
        Style = Ui.Style("Card");
        Padding = new Thickness(16);
        Focusable = true;
        FocusVisualStyle = null;
        foreach (BoardKey key in KeyLayout.Keys)
        {
            TextBlock main = new() { FontWeight = FontWeights.SemiBold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            TextBlock sub = new() { FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
            StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) };
            text.Children.Add(main);
            text.Children.Add(sub);
            Border glow = new() { Background = Ui.Brush("Accent"), CornerRadius = new CornerRadius(5.5), Opacity = 0, IsHitTestVisible = false };
            Border cap = new()
            {
                Width = key.Width * Unit - Gap, Height = Unit - Gap, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1.5),
                Child = new Grid { Children = { glow, text } }, Cursor = Cursors.Hand, Tag = key.Position
            };
            Canvas.SetLeft(cap, key.X * Unit + Gap / 2);
            Canvas.SetTop(cap, key.Row * Unit + Gap / 2);
            canvas.Children.Add(cap);
            caps[key.Position] = new Cap(cap, glow, main, sub);
        }
        canvas.Children.Add(box);
        Child = new Viewbox { Child = canvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, MaxHeight = 420 };
        canvas.MouseLeftButtonDown += Press;
        canvas.MouseRightButtonDown += (_, e) =>
        {
            if (ContextMenu is null) return;
            Focus();
            if (KeyAt(e.OriginalSource) is int key && !selected.Contains(key)) Select([key]);
        };
        canvas.MouseMove += Drag;
        canvas.MouseLeftButtonUp += (_, _) => canvas.ReleaseMouseCapture();
        canvas.LostMouseCapture += (_, _) => { dragFrom = null; box.Visibility = Visibility.Collapsed; };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { Select(KeyLayout.Positions); e.Handled = true; }
            else if (e.Key == Key.Escape) { Select([]); e.Handled = true; }
        };
        PaintSelection();
    }

    /// <summary>Sets each key's label, smaller second line and fill. A null fill is the plain key colour.</summary>
    public void Show(Func<BoardKey, (string Main, string Sub, Color? Fill)> look)
    {
        foreach (BoardKey key in KeyLayout.Keys)
        {
            (string main, string sub, Color? fill) = look(key);
            Cap cap = caps[key.Position];
            cap.Main.Text = main;
            cap.Main.FontSize = main.Length > 7 && key.Width < 1.5 ? 9.5 : main.Length > 4 && key.Width < 1.5 ? 11 : 13;
            cap.Sub.Text = sub;
            cap.Sub.Visibility = sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            cap.Border.ToolTip = main.Length > 7 ? main : null;
            cap.Border.Background = fill is Color color ? new SolidColorBrush(color) : Ui.Brush("Surface2");
            bool light = fill is Color c && c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 150;
            cap.Main.Foreground = light ? Ui.Brush("OnAccent") : Ui.Brush("Text");
            cap.Sub.Foreground = light ? Ui.Brush("OnAccent") : Ui.Brush("Muted");
            AutomationProperties.SetName(cap.Border, $"{key.Label} {main} {sub}");
        }
    }

    /// <summary>
    /// Fills each key from the top by how far down it is: dim, or bright while Windows sees it pressed. Keys missing from
    /// <paramref name="down"/> can't be measured, so they light up whole while pressed. No fades or smoothing.
    /// </summary>
    public void ShowPressed(IEnumerable<int> keys, IReadOnlyDictionary<int, double> down)
    {
        HashSet<int> next = [.. keys];
        foreach ((int key, Cap cap) in caps)
        {
            double depth = DepthOf(key, next, down);
            bool on = next.Contains(key);
            if (depth == DepthOf(key, pressed, depths) && on == pressed.Contains(key)) continue;
            cap.Glow.Opacity = depth == 0 ? 0 : on ? 0.7 : 0.3;
            cap.Glow.Clip = depth is 0 or 1 ? null : new RectangleGeometry(new Rect(0, 0, cap.Border.Width, (cap.Border.Height - 3) * depth));
        }
        pressed = next;
        depths = down;
    }

    private static double DepthOf(int key, IReadOnlySet<int> on, IReadOnlyDictionary<int, double> down) =>
        down.TryGetValue(key, out double depth) ? depth : on.Contains(key) ? 1 : 0;

    public void Select(IEnumerable<int> keys)
    {
        HashSet<int> next = [.. keys];
        if (next.SetEquals(selected)) return;
        selected.Clear();
        selected.UnionWith(next);
        PaintSelection();
        SelectionChanged?.Invoke();
    }

    private void PaintSelection()
    {
        foreach ((int position, Cap cap) in caps)
            cap.Border.BorderBrush = Ui.Brush(selected.Contains(position) ? "Accent" : "LineStrong");
    }

    private static int? KeyAt(object source)
    {
        for (DependencyObject? at = source as DependencyObject; at is not null and not Canvas; at = VisualTreeHelper.GetParent(at))
            if (at is Border { Tag: int position }) return position;
        return null;
    }

    private void Press(object sender, MouseButtonEventArgs e)
    {
        Focus();
        bool add = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
        beforeDrag = add ? [.. selected] : [];
        dragFrom = e.GetPosition(canvas);
        if (KeyAt(e.OriginalSource) is int key)
        {
            if (add) Select(selected.Contains(key) ? selected.Where(k => k != key).ToArray() : [.. selected, key]);
            else Select(selected.Count == 1 && selected.Contains(key) ? [] : [key]);
        }
        else if (!add) Select([]);
        canvas.CaptureMouse();
        e.Handled = true;
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (dragFrom is not Point from) return;
        Rect area = new(from, e.GetPosition(canvas));
        if (box.Visibility != Visibility.Visible && area.Width < 8 && area.Height < 8) return;
        box.Visibility = Visibility.Visible;
        Canvas.SetLeft(box, area.X);
        Canvas.SetTop(box, area.Y);
        box.Width = area.Width;
        box.Height = area.Height;
        Select(beforeDrag.Concat(KeyLayout.Keys.Where(k => area.IntersectsWith(new Rect(k.X * Unit, k.Row * Unit, k.Width * Unit, Unit))).Select(k => k.Position)));
    }
}
