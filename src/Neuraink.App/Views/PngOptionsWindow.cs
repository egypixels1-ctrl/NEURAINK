using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>
/// PNG Options (like Illustrator's, a little more): the resolution (Screen 72 / Medium 150 / High 300 ppi or any), the size it
/// gives in pixels, smoothing, interlaced, what is written (the artboard, the picked drawings, or the drawings' bounds), the
/// background (white by default: every viewer shows it right; transparent shows as a checkerboard in the preview, with a
/// word on viewers that show it black). The choices are kept for next time.
/// </summary>
public sealed class PngOptionsWindow : Window
{
    /// <summary>The boxes written: one file each (several artboards: their names added to the file's).</summary>
    public sealed record Result(List<(Rect Box, string? Suffix)> Boxes, double Scale, Color? Background, bool Smooth, bool Interlaced, double Ppi, bool PickedOnly)
    {
        public Rect Box => Boxes[0].Box;
    }

    /// <summary>The biggest picture written (pixels): bigger ones would not fit in memory.</summary>
    private const double MaxPixels = 400_000_000;

    private readonly AppSettings _st;
    private readonly List<DocumentFiles.Shape> _all, _picked;
    private readonly Rect _artboard;
    private readonly List<DocumentFiles.Placed> _pictures;
    private readonly List<(string Name, Rect R)> _frames;
    private readonly int _current;
    private readonly TextBox _range = new() { Margin = new Thickness(120, 6, 0, 0), FlowDirection = FlowDirection.LeftToRight, Visibility = Visibility.Collapsed };
    private readonly ComboBox _res = new(), _aa = new(), _area = new(), _bg = new();
    private readonly TextBox _ppi = new() { Width = 70, Margin = new Thickness(8, 0, 0, 0), FlowDirection = FlowDirection.LeftToRight, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox _interlaced = new() { Content = "Interlaced", Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _pixels = new() { Opacity = 0.75, Margin = new Thickness(0, 6, 0, 0), FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBlock _warn = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)) };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private readonly Button _ok;
    private bool _ready;

    public Result? Answer { get; private set; }

    public PngOptionsWindow(AppSettings st, List<DocumentFiles.Shape> all, List<DocumentFiles.Shape> picked, Rect artboard, List<DocumentFiles.Placed> pictures,
        List<(string Name, Rect R)> frames, int current)
    {
        _st = st; _all = all; _picked = picked; _artboard = artboard; _pictures = pictures; _frames = frames; _current = current;
        Title = Loc.T("Png.Title");
        Width = 470; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FlowDirection = LanguageService.CurrentFlow;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");

        var root = new StackPanel { Margin = new Thickness(18) };

        // ---- Options
        var opt = new StackPanel();
        foreach (var (title, ppi) in new[] { ("Png.Screen", 72), ("Png.Medium", 150), ("Png.High", 300) })
            _res.Items.Add(new ComboBoxItem { Content = Loc.T(title), Tag = (double)ppi });
        _res.Items.Add(new ComboBoxItem { Content = Loc.T("Png.Other"), Tag = -1.0 });
        var resRow = new DockPanel();
        _ppi.Text = st.PngPpi.ToString("0.##", CultureInfo.InvariantCulture);
        var ppiUnit = new TextBlock { Text = "ppi", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Opacity = 0.75 };
        var ppiBox = new StackPanel { Orientation = Orientation.Horizontal };
        ppiBox.Children.Add(_ppi);
        ppiBox.Children.Add(ppiUnit);
        DockPanel.SetDock(ppiBox, Dock.Right);
        resRow.Children.Add(ppiBox);
        resRow.Children.Add(_res);
        opt.Children.Add(Row("Png.Resolution", resRow));
        opt.Children.Add(_pixels);

        _aa.Items.Add(new ComboBoxItem { Content = Loc.T("Png.AaNone"), Tag = false });
        _aa.Items.Add(new ComboBoxItem { Content = Loc.T("Png.AaArt"), Tag = true });
        _aa.SelectedIndex = st.PngSmooth ? 1 : 0;
        opt.Children.Add(Row("Png.Aa", _aa));

        // what is written: the artboard in front; with several, all of them (a file each) or some by number; the picked drawings; the drawings' bounds
        bool many = frames.Count > 1;
        _area.Items.Add(new ComboBoxItem { Content = many ? $"{Loc.T("Png.AreaCurrent")} ({current + 1:00} - {frames[current].Name})" : Loc.T("Png.AreaArtboard"), Tag = "artboard" });
        if (many)
        {
            _area.Items.Add(new ComboBoxItem { Content = Loc.T("Png.AreaAll"), Tag = "all" });
            _area.Items.Add(new ComboBoxItem { Content = Loc.T("Png.AreaRange"), Tag = "range" });
        }
        _area.Items.Add(new ComboBoxItem { Content = Loc.T("Png.AreaSelection"), Tag = "selection", IsEnabled = picked.Count > 0 });
        _area.Items.Add(new ComboBoxItem { Content = Loc.T("Png.AreaBounds"), Tag = "bounds" });
        var area = st.PngArea == "selection" && picked.Count == 0 || !many && st.PngArea is "all" or "range" ? "artboard" : st.PngArea;
        _area.SelectedItem = _area.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == area) ?? _area.Items[0];
        opt.Children.Add(Row("Png.Area", _area));
        _range.Text = $"1-{frames.Count}";
        _range.ToolTip = "1-3, 5";
        _range.TextChanged += (_, _) => Update();
        opt.Children.Add(_range);

        _interlaced.IsChecked = st.PngInterlaced;
        _interlaced.ToolTip = Loc.T("Png.InterlacedTip");
        opt.Children.Add(_interlaced);
        root.Children.Add(Group("Png.Options", opt));

        // ---- Preview
        var prev = new StackPanel();
        foreach (var (title, key) in new[] { ("Png.BgTransparent", "transparent"), ("Png.BgWhite", "white"), ("Png.BgBlack", "black") })
            _bg.Items.Add(new ComboBoxItem { Content = Loc.T(title), Tag = key });
        _bg.SelectedIndex = st.PngBackground switch { "transparent" => 0, "black" => 2, _ => 1 };
        prev.Children.Add(Row("Png.Background", _bg));
        var frame = new Border
        {
            Width = 240, Height = 170, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), Background = Checker(), Child = _preview,
        };
        prev.Children.Add(frame);
        prev.Children.Add(_warn);
        root.Children.Add(Group("Png.Preview", prev));

        // ---- OK / Cancel
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        _ok = new Button { Content = Loc.T("Common.Ok"), MinWidth = 100, Padding = new Thickness(0, 6, 0, 6), IsDefault = true };
        _ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        _ok.Click += (_, _) => Done();
        var cancel = new Button { Content = Loc.T("Common.Cancel"), MinWidth = 100, Padding = new Thickness(0, 6, 0, 6), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(_ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;

        // the resolution: one of the three, else Other with its number
        int ri = st.PngPpi switch { 72 => 0, 150 => 1, 300 => 2, _ => 3 };
        _res.SelectedIndex = ri;
        _res.SelectionChanged += (_, _) =>
        {
            if (_res.SelectedItem is ComboBoxItem { Tag: double v } && v > 0) _ppi.Text = v.ToString(CultureInfo.InvariantCulture);
            Update();
        };
        _ppi.TextChanged += (_, _) =>
        {
            if (!_ready) return;
            // a number typed: the list follows it (one of the three, or Other)
            if (Ppi() is { } v)
            {
                int i = v switch { 72 => 0, 150 => 1, 300 => 2, _ => 3 };
                if (_res.SelectedIndex != i) { _ready = false; _res.SelectedIndex = i; _ready = true; }
            }
            Update();
        };
        foreach (var c in new[] { _aa, _area, _bg }) c.SelectionChanged += (_, _) => Update();
        _ready = true;
        Loaded += (_, _) => Update();
    }

    private static FrameworkElement Row(string label, FrameworkElement field)
    {
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var l = new TextBlock { Text = Loc.T(label), Width = 120, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(l, Dock.Left);
        row.Children.Add(l);
        row.Children.Add(field);
        return row;
    }

    private static FrameworkElement Group(string title, FrameworkElement content)
    {
        var box = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 10, 14, 14), Margin = new Thickness(0, 0, 0, 12),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)),
        };
        var st = new StackPanel();
        st.Children.Add(new TextBlock { Text = Loc.T(title), FontWeight = FontWeights.SemiBold, Opacity = 0.85 });
        st.Children.Add(content);
        box.Child = st;
        return box;
    }

    /// <summary>The grey and white squares under a transparent picture.</summary>
    private static Brush Checker()
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var grey = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC));
        g.Children.Add(new GeometryDrawing(grey, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        g.Children.Add(new GeometryDrawing(grey, null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
        return new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
    }

    private double? Ppi() =>
        double.TryParse(_ppi.Text.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 1 && v <= 2400 ? v : null;

    private string Area => (_area.SelectedItem as ComboBoxItem)?.Tag as string ?? "artboard";
    private List<DocumentFiles.Shape> Shapes => Area == "selection" ? _picked : _all;

    /// <summary>The artboards asked for by number ("1-3, 5").</summary>
    private List<int> RangeOf(string text)
    {
        var res = new List<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ab = part.Split('-', StringSplitOptions.TrimEntries);
            if (ab.Length == 1 && int.TryParse(ab[0], out var one)) res.Add(one - 1);
            else if (ab.Length == 2 && int.TryParse(ab[0], out var a) && int.TryParse(ab[1], out var b))
                for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) res.Add(i - 1);
        }
        return res.Where(i => i >= 0 && i < _frames.Count).Distinct().ToList();
    }

    /// <summary>Every box written (several artboards: one file each, named after them).</summary>
    private List<(Rect Box, string? Suffix)> Boxes()
    {
        if (Area is "all" or "range")
        {
            var idx = Area == "all" ? Enumerable.Range(0, _frames.Count).ToList() : RangeOf(_range.Text);
            return idx.Select(i => (_frames[i].R, (string?)$"{i + 1:00} {_frames[i].Name}")).ToList();
        }
        return [(Box(), null)];
    }

    private Rect Box()
    {
        if (Area == "artboard") return _frames.Count > 0 ? _frames[_current].R : _artboard;
        if (Area is "all" or "range") return Boxes() is { Count: > 0 } bx ? bx[0].Box : _artboard;
        var b = DocumentFiles.BoundsOf(Shapes);
        if (Area == "bounds") foreach (var p in _pictures) b.Union(p.At);
        if (b.IsEmpty) return _artboard;
        b.Inflate(2, 2);
        return b;
    }

    private Color? Background => ((_bg.SelectedItem as ComboBoxItem)?.Tag as string) switch
    {
        "transparent" => null, "black" => Colors.Black, _ => Colors.White,
    };

    private void Update()
    {
        if (!_ready) return;
        _ppi.Visibility = Visibility.Visible;
        _range.Visibility = Area == "range" ? Visibility.Visible : Visibility.Collapsed;
        var ppi = Ppi();
        var box = Box();
        var boxes = Boxes();
        bool fits = false;
        if (ppi is { } v)
        {
            double scale = v / 96, w = Math.Round(box.Width * scale), h = Math.Round(box.Height * scale);
            fits = boxes.Count > 0 && boxes.All(b => Math.Round(b.Box.Width * scale) * Math.Round(b.Box.Height * scale) <= MaxPixels) && w >= 1 && h >= 1;
            _pixels.Text = !fits ? Loc.T("Png.TooBig") : boxes.Count > 1 ? $"{boxes.Count} × PNG  ·  {w:0} × {h:0} px …" : $"{w:0} × {h:0} px";
        }
        else _pixels.Text = Loc.T("Png.BadPpi");
        _ok.IsEnabled = ppi != null && fits;
        _warn.Text = Background == null ? Loc.T("Png.TransparentWarn") : "";
        _warn.Visibility = Background == null ? Visibility.Visible : Visibility.Collapsed;
        // the preview: small, with the background chosen (transparent: the squares show through)
        try
        {
            double s = Math.Min(238 / Math.Max(1, box.Width), 168 / Math.Max(1, box.Height));
            _preview.Source = DocumentFiles.RenderPng(Shapes, box, s, Background, ((_aa.SelectedItem as ComboBoxItem)?.Tag as bool?) ?? true, 96, Area == "selection" ? null : _pictures);
        }
        catch { _preview.Source = null; }
    }

    private void Done()
    {
        if (Ppi() is not { } ppi) return;
        bool smooth = ((_aa.SelectedItem as ComboBoxItem)?.Tag as bool?) ?? true;
        _st.PngPpi = ppi;
        _st.PngSmooth = smooth;
        _st.PngInterlaced = _interlaced.IsChecked == true;
        _st.PngBackground = ((_bg.SelectedItem as ComboBoxItem)?.Tag as string) ?? "white";
        _st.PngArea = Area;
        Answer = new Result(Boxes(), ppi / 96, Background, smooth, _st.PngInterlaced, ppi, Area == "selection");
        DialogResult = true;
    }

    public static Result? Ask(AppSettings st, List<DocumentFiles.Shape> all, List<DocumentFiles.Shape> picked, Rect artboard, List<DocumentFiles.Placed> pictures,
        List<(string Name, Rect R)> frames, int current)
    {
        var w = new PngOptionsWindow(st, all, picked, artboard, pictures, frames, current);
        if (Application.Current?.MainWindow is { IsLoaded: true } owner) w.Owner = owner;
        return w.ShowDialog() == true ? w.Answer : null;
    }
}
