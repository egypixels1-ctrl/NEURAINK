using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>
/// ⋮ ▸ Edit size: the name, the width and height (in the unit chosen) and the ratio of a ready size — when a platform changes
/// its size, it is changed here and kept (it can go back to the size it came with).
/// </summary>
public sealed class PresetEditWindow : Window
{
    private readonly TextBox _name = new() { Padding = new Thickness(6, 4, 6, 4) };
    private readonly TextBox _w = new() { Width = 110, Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBox _h = new() { Width = 110, Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBox _ratio = new() { Width = 110, Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };
    private readonly string _unit;
    private bool _ratioTyped;

    public DocPreset? Answer { get; private set; }

    public PresetEditWindow(DocPreset p, string unit)
    {
        _unit = unit;
        Title = Loc.T("Preset.Edit");
        Width = 360; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FlowDirection = LanguageService.CurrentFlow;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(Label("Doc.Name"));
        _name.Text = p.Name;
        root.Children.Add(_name);
        var size = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        size.Children.Add(Field("Doc.Width", _w));
        size.Children.Add(Field("Doc.Height", _h));
        root.Children.Add(size);
        var unitNote = new TextBlock { Text = unit, Opacity = 0.6, Margin = new Thickness(2, 4, 0, 0), FlowDirection = FlowDirection.LeftToRight };
        root.Children.Add(unitNote);
        root.Children.Add(Field("Preset.Ratio", _ratio));
        _w.Text = NewDocumentWindow.InUnit(p.Width * NewDocumentWindow.PxPer(p.Unit), unit);
        _h.Text = NewDocumentWindow.InUnit(p.Height * NewDocumentWindow.PxPer(p.Unit), unit);
        _ratio.Text = p.RatioText ?? p.Ratio ?? NewDocumentWindow.RatioOf(p.Width, p.Height);
        // the ratio follows the size, unless it was typed
        _w.TextChanged += (_, _) => FollowRatio();
        _h.TextChanged += (_, _) => FollowRatio();
        _ratio.TextChanged += (_, _) => { if (_ratio.IsKeyboardFocused) _ratioTyped = true; };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = Loc.T("Common.Ok"), MinWidth = 96, Padding = new Thickness(0, 6, 0, 6), IsDefault = true };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => Done(p);
        var cancel = new Button { Content = Loc.T("Common.Cancel"), MinWidth = 96, Padding = new Thickness(0, 6, 0, 6), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => { _w.Focus(); _w.SelectAll(); };
    }

    private static TextBlock Label(string key) => new() { Text = Loc.T(key), Margin = new Thickness(0, 0, 0, 4), Opacity = 0.85 };

    private static FrameworkElement Field(string key, TextBox box)
    {
        var st = new StackPanel { Margin = new Thickness(0, 8, 12, 0) };
        st.Children.Add(Label(key));
        st.Children.Add(box);
        return st;
    }

    private static double Read(TextBox t) =>
        double.TryParse(t.Text.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 0;

    private void FollowRatio()
    {
        if (_ratioTyped) return;
        double w = Read(_w), h = Read(_h);
        if (w > 0 && h > 0) _ratio.Text = NewDocumentWindow.RatioOf(w, h);
    }

    private void Done(DocPreset p)
    {
        double w = Read(_w), h = Read(_h);
        if (w <= 0 || h <= 0) return;
        Answer = new DocPreset
        {
            Name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : p.Name, Width = w, Height = h, Unit = _unit,
            RatioText = _ratioTyped && _ratio.Text.Trim().Length > 0 ? _ratio.Text.Trim() : null,
        };
        DialogResult = true;
    }

    public static DocPreset? Ask(Window? owner, DocPreset p, string unit)
    {
        var w = new PresetEditWindow(p, unit);
        if (owner is { IsLoaded: true }) w.Owner = owner; else if (Application.Current?.MainWindow is { IsLoaded: true } m) w.Owner = m;
        return w.ShowDialog() == true ? w.Answer : null;
    }
}
