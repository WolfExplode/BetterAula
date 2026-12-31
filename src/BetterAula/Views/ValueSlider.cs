using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace BetterAula.Views;

/// <summary>A labelled slider with a box for typing. <see cref="Committed"/> fires once per change, on release, so a drag is one write to the keyboard.</summary>
internal sealed class ValueSlider : StackPanel
{
    private readonly Slider slider;
    private readonly TextBox box;
    private string format;
    private bool updating, dragging, moved;
    private double? shown;

    public event Action<double>? Committed;

    public ValueSlider(string label, double min, double max, double step, string unit = "mm", string format = "0.00")
    {
        this.format = format;
        Margin = new Thickness(0, 0, 0, 14);
        slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 10, IsMoveToPointEnabled = true, Style = Ui.Style("ValueSlider") };
        box = new TextBox { Width = 64, Padding = new Thickness(8, 4, 8, 4), TextAlignment = TextAlignment.Right };
        AutomationProperties.SetName(slider, label);
        AutomationProperties.SetName(box, label + " value");
        DockPanel head = new() { Margin = new Thickness(0, 0, 0, 6) };
        StackPanel value = Ui.Row(6, box);
        if (unit.Length > 0) value.Children.Add(Ui.Text(unit, "Body").With(new Thickness(6, 0, 0, 0)));
        foreach (FrameworkElement part in value.Children) part.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(value, Dock.Right);
        head.Children.Add(value);
        TextBlock name = Ui.Text(label, bold: true);
        name.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(name);
        Children.Add(head);
        Children.Add(slider);

        slider.ValueChanged += (_, _) =>
        {
            if (updating) return;
            moved = true;
            box.Text = Text(slider.Value);
            // Screen readers set the value without a mouse or key release to wait for.
            if (!dragging && Mouse.LeftButton != MouseButtonState.Pressed && !slider.IsKeyboardFocusWithin) CommitSlider();
        };
        slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => dragging = true));
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => { dragging = false; CommitSlider(); }));
        slider.PreviewMouseLeftButtonUp += (_, _) => { if (!dragging) Dispatcher.BeginInvoke(CommitSlider); };
        slider.KeyUp += (_, _) => CommitSlider();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitText(); };
        box.LostKeyboardFocus += (_, _) => CommitText();
    }

    private string Text(double value) => value.ToString(format, CultureInfo.CurrentCulture);

    /// <summary>Changes how fine the slider is. Call before <see cref="Set"/>.</summary>
    public void SetStep(double step, string newFormat)
    {
        if (dragging) return;
        format = newFormat;
        slider.TickFrequency = slider.SmallChange = step;
        slider.LargeChange = step * 10;
    }

    /// <summary>Shows a value, or a blank box when the selected keys differ (null).</summary>
    public void Set(double? value)
    {
        if (dragging) return;
        updating = true;
        moved = false;
        shown = value;
        if (value is double v) slider.Value = v;
        box.Text = value is double t ? Text(t) : "";
        box.ToolTip = value is null ? "The selected keys have different values" : null;
        updating = false;
    }

    /// <summary>Only after the user moved it: with mixed values the slider rests at a position that means nothing.</summary>
    private void CommitSlider() { if (moved) Commit(slider.Value); }

    private void CommitText()
    {
        if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) && double.IsFinite(value))
        {
            value = Math.Clamp(value, slider.Minimum, slider.Maximum);
            if (shown is double old && Text(old) == Text(value)) { box.Text = Text(old); return; }
            Commit(value);
        }
        else Set(shown);
    }

    private void Commit(double value)
    {
        if (shown is double old && Math.Abs(old - value) < 1e-6) return;
        Set(value);
        Committed?.Invoke(value);
    }
}
