using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>
/// A click with a Shape tool (no drag), like Illustrator: the exact sizes of the shape — width and height (and the corners of
/// the Rounded Rectangle), the radius and sides of the Polygon, the two radii and points of the Star.
/// </summary>
public sealed class ShapeOptionsWindow : Window
{
    private readonly List<(TextBox Box, Action<double> Set)> _fields = [];

    private ShapeOptionsWindow(string kind, AnnotateViewModel vm)
    {
        Title = Loc.T("ToolName." + kind);
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FlowDirection = LanguageService.CurrentFlow;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        var root = new StackPanel { Margin = new Thickness(20), Width = 300 };
        root.Children.Add(new TextBlock { Text = Title, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 12) });

        void Field(string label, double value, Action<double> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var box = new TextBox { Width = 110, Text = value.ToString("0.##", CultureInfo.InvariantCulture), Padding = new Thickness(6, 3, 6, 3), FlowDirection = FlowDirection.LeftToRight };
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(row);
            _fields.Add((box, set));
        }

        double w = 0, h = 0;
        switch (kind)
        {
            case ShapeBuilder.Polygon:
                Field(Loc.T("Shape.Radius"), vm.LastShapeW / 2, v => w = v);
                Field(Loc.T("Shape.Sides"), vm.PolygonSides, v => vm.PolygonSides = (int)Math.Clamp(Math.Round(v), 3, 1000));
                break;
            case ShapeBuilder.Star:
                Field(Loc.T("Shape.Radius1"), vm.LastShapeW / 2, v => w = v);
                Field(Loc.T("Shape.Radius2"), vm.LastShapeW / 2 * vm.StarInner, v => h = v);
                Field(Loc.T("Shape.Points"), vm.StarPoints, v => vm.StarPoints = (int)Math.Clamp(Math.Round(v), 3, 1000));
                break;
            default:
                Field(Loc.T("Shape.Width"), vm.LastShapeW, v => w = v);
                Field(Loc.T("Shape.Height"), vm.LastShapeH, v => h = v);
                if (kind == ShapeBuilder.Rounded) Field(Loc.T("Shape.Corner"), vm.CornerRadius, v => vm.CornerRadius = Math.Max(0, v));
                break;
        }
        root.Children.Add(new TextBlock { Text = Loc.T("Shape.Px"), FontSize = 11.5, Opacity = 0.65 });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = Loc.T("Common.OK"), MinWidth = 90, Padding = new Thickness(0, 7, 0, 7), IsDefault = true };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) =>
        {
            foreach (var (box, set) in _fields)
            {
                var t = Digits(box.Text);
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0) set(v);
                else { box.Focus(); box.SelectAll(); return; }
            }
            if (kind is ShapeBuilder.Polygon) h = w;
            if (kind is ShapeBuilder.Star && w > 0) vm.StarInner = Math.Clamp(h / w, 0.02, 1);
            W = w; H = h;
            DialogResult = true;
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = Loc.T("Common.Cancel"), MinWidth = 90, Padding = new Thickness(0, 7, 0, 7), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) });
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) =>
        {
            AccentService.Apply(ThemeService.Accent, ThemeService.IsLight);
            if (_fields.Count > 0) { _fields[0].Box.Focus(); _fields[0].Box.SelectAll(); }
        };
    }

    public double W { get; private set; }
    public double H { get; private set; }

    /// <summary>Arabic-Indic digits and the Arabic decimal comma read as numbers.</summary>
    public static string Digits(string s)
    {
        var chars = (s ?? "").Trim().Replace("%", "").Replace("px", "").Replace('٫', '.').Replace(',', '.').ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] >= '٠' && chars[i] <= '٩') chars[i] = (char)('0' + chars[i] - '٠');
            else if (chars[i] >= '۰' && chars[i] <= '۹') chars[i] = (char)('0' + chars[i] - '۰');
        }
        return new string(chars).Trim();
    }

    /// <summary>The sizes asked (for a Polygon / Star: W = the radius, H = the inner radius); null when cancelled.</summary>
    public static (double W, double H)? Ask(string kind, AnnotateViewModel vm)
    {
        var w = new ShapeOptionsWindow(kind, vm);
        if (Application.Current?.MainWindow is { IsLoaded: true } owner) w.Owner = owner;
        return w.ShowDialog() == true ? (w.W, w.H) : null;
    }
}
