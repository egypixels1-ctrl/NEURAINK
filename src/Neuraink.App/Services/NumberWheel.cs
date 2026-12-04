using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Neuraink.App.Services;

/// <summary>
/// Every number of the program changes with the mouse wheel when the mouse is over it (no click needed), and with ↑ / ↓ while
/// typing in it; Shift makes the step ten times bigger. Sliders too. A field can set its own step, limits, or opt out (Off).
/// </summary>
public static partial class NumberWheel
{
    public static readonly DependencyProperty StepProperty = DependencyProperty.RegisterAttached("Step", typeof(double), typeof(NumberWheel), new PropertyMetadata(0.0));
    public static double GetStep(DependencyObject d) => (double)d.GetValue(StepProperty);
    public static void SetStep(DependencyObject d, double v) => d.SetValue(StepProperty, v);

    public static readonly DependencyProperty MinProperty = DependencyProperty.RegisterAttached("Min", typeof(double), typeof(NumberWheel), new PropertyMetadata(double.NegativeInfinity));
    public static double GetMin(DependencyObject d) => (double)d.GetValue(MinProperty);
    public static void SetMin(DependencyObject d, double v) => d.SetValue(MinProperty, v);

    public static readonly DependencyProperty MaxProperty = DependencyProperty.RegisterAttached("Max", typeof(double), typeof(NumberWheel), new PropertyMetadata(double.PositiveInfinity));
    public static double GetMax(DependencyObject d) => (double)d.GetValue(MaxProperty);
    public static void SetMax(DependencyObject d, double v) => d.SetValue(MaxProperty, v);

    /// <summary>The field handles the wheel itself (or must not take it).</summary>
    public static readonly DependencyProperty OffProperty = DependencyProperty.RegisterAttached("Off", typeof(bool), typeof(NumberWheel), new PropertyMetadata(false));
    public static bool GetOff(DependencyObject d) => (bool)d.GetValue(OffProperty);
    public static void SetOff(DependencyObject d, bool v) => d.SetValue(OffProperty, v);

    [GeneratedRegex(@"^\s*(-?\d+(?:[.,]\d+)?)\s*(pt|px|%|°|mm|cm|in)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberText();

    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnBoxWheel));
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnBoxKey));
        EventManager.RegisterClassHandler(typeof(Slider), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnSliderWheel));
    }

    private static bool Shift => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

    private static bool Skip(TextBox t) =>
        GetOff(t) || t.TemplatedParent is ComboBox c && GetOff(c) || t.IsReadOnly || !t.IsEnabled || t.AcceptsReturn;

    private static void OnBoxWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not TextBox t || Skip(t) || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return;
        if (Step(t, e.Delta > 0 ? 1 : -1)) e.Handled = true;
    }

    private static void OnBoxKey(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox t || Skip(t) || e.Key is not (Key.Up or Key.Down)) return;
        if (t.TemplatedParent is ComboBox { IsDropDownOpen: true }) return;
        if (Step(t, e.Key == Key.Up ? 1 : -1)) e.Handled = true;
    }

    /// <summary>The number of the field one step up or down; its unit and its decimals kept. False: not a number.</summary>
    private static bool Step(TextBox t, int dir)
    {
        var m = NumberText().Match(t.Text ?? "");
        if (!m.Success) return false;
        var num = m.Groups[1].Value.Replace(',', '.');
        if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return false;
        int decimals = num.Contains('.') ? num.Length - num.IndexOf('.') - 1 : 0;
        double step = GetStep(t) is > 0 and var s ? s : decimals > 0 ? Math.Pow(10, -Math.Min(decimals, 2)) : 1;
        v = Math.Round(v + dir * step * (Shift ? 10 : 1), 4);
        v = Math.Clamp(v, GetMin(t), GetMax(t));
        var unit = m.Groups[2].Success ? m.Groups[2].Value : "";
        var text = v.ToString(decimals > 0 ? "0." + new string('#', Math.Max(decimals, 2)) : "0.##", CultureInfo.InvariantCulture);
        t.Text = unit.Length == 0 ? text : unit is "%" or "°" ? text + unit : $"{text} {unit}";
        t.CaretIndex = t.Text.Length;
        t.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        return true;
    }

    private static void OnSliderWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not Slider s || GetOff(s) || !s.IsEnabled || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return;
        double step = GetStep(s) is > 0 and var st ? st : s.SmallChange > 0 && s.SmallChange < (s.Maximum - s.Minimum) ? s.SmallChange : (s.Maximum - s.Minimum) / 100;
        s.Value = Math.Clamp(s.Value + (e.Delta > 0 ? 1 : -1) * step * (Shift ? 10 : 1), s.Minimum, s.Maximum);
        e.Handled = true;
    }
}
