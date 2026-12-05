using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>
/// File ▸ New Document (Ctrl+N), like Illustrator's: the sizes on the left (Recent, Saved, Mobile, Web, Print, Art &amp;
/// Illustration), the details on the right (name, width and height in px / pt / mm / cm / in, orientation, background), a
/// button that saves the size as a preset. The document opens in Design Mode.
/// </summary>
public sealed class NewDocumentWindow : Window
{
    public sealed record Result(string Name, int Width, int Height, string Background, int Artboards = 1);

    private static readonly string[] Units = ["px", "pt", "mm", "cm", "in"];

    /// <summary>Pixels in one unit (96 dpi, as the documents are written: 1 pt = 1.333 px).</summary>
    public static double PxPer(string unit) => unit switch { "pt" => 96 / 72.0, "mm" => 96 / 25.4, "cm" => 96 / 2.54, "in" => 96, _ => 1 };

    private static readonly (string Key, DocPreset[] Items)[] Builtin =
    [
        ("mobile", new DocPreset[] { P("iPhone 15 Pro", 393, 852), P("iPhone 15 Pro Max", 430, 932), P("Android", 360, 800), P("iPad", 834, 1194), P("iPad Pro", 1024, 1366) }),
        ("web", new DocPreset[] { P("Web", 1920, 1080), P("Web Large", 2560, 1440), P("Web Medium", 1366, 768), P("Web Small", 1280, 800), P("Instagram Post", 1080, 1080), P("Instagram Story", 1080, 1920) }),
        ("print", new DocPreset[] { P("A4", 210, 297, "mm"), P("A3", 297, 420, "mm"), P("A5", 148, 210, "mm"), P("Letter", 8.5, 11, "in"), P("Legal", 8.5, 14, "in"), P("Tabloid", 11, 17, "in") }),
        ("art", new DocPreset[] { P("Square", 2000, 2000), P("Postcard", 6, 4, "in"), P("Poster", 18, 24, "in"), P("Calligraphy panel", 50, 70, "cm"), P("Wall art", 70, 100, "cm") }),
    ];

    private static DocPreset P(string name, double w, double h, string unit = "px") => new() { Name = name, Width = w, Height = h, Unit = unit };

    private readonly MainViewModel _main;
    private readonly WrapPanel _tiles = new();
    private readonly TextBox _name = new() { FontSize = 14, Padding = new Thickness(8, 5, 8, 5) };
    private readonly TextBox _w = new() { Width = 96, Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBox _h = new() { Width = 96, Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };
    private readonly ComboBox _unit = new() { Width = 72, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ComboBox _bg = new();
    private readonly TextBox _count = new() { Width = 96, Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight, Text = "1" };
    private readonly ToggleButton _portrait = new(), _landscape = new();
    private readonly List<RadioButton> _cats = [];
    private string _cat = "recent";
    private string _shownUnit = "px";
    private Border? _picked;

    public Result? Answer { get; private set; }

    public NewDocumentWindow(MainViewModel main)
    {
        _main = main;
        Title = Loc.T("Doc.NewTitle");
        Width = 900; Height = 580;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        MinWidth = 760; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FlowDirection = LanguageService.CurrentFlow;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");

        var grid = new Grid { Margin = new Thickness(20) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });

        // ---- left: the kinds of sizes, and their tiles
        var left = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var (key, title) in new[] { ("recent", "Doc.Recent"), ("saved", "Doc.Saved"), ("mobile", "Doc.Mobile"), ("web", "Doc.Web"), ("print", "Doc.Print"), ("art", "Doc.Art") })
        {
            var rb = new RadioButton { Content = Loc.T(title), GroupName = "doccat", Tag = key, Margin = new Thickness(0, 0, 6, 4) };
            rb.SetResourceReference(StyleProperty, "PanelTab");
            rb.Checked += (_, _) => { _cat = (string)rb.Tag; FillTiles(); };
            _cats.Add(rb);
            bar.Children.Add(rb);
        }
        DockPanel.SetDock(bar, Dock.Top);
        left.Children.Add(bar);
        left.Children.Add(new ScrollViewer { Content = _tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        grid.Children.Add(left);

        // ---- right: the details
        var right = new DockPanel();
        Grid.SetColumn(right, 2);
        var details = new StackPanel();
        details.Children.Add(new TextBlock { Text = Loc.T("Doc.Details"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        var nameRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var save = new Button { Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(6, 0, 0, 0), ToolTip = Loc.T("Doc.SavePreset"), Focusable = false };
        save.Content = Icon("", 13);
        save.Click += (_, _) => SavePreset();
        DockPanel.SetDock(save, Dock.Right);
        nameRow.Children.Add(save);
        nameRow.Children.Add(_name);
        details.Children.Add(Label("Doc.Name"));
        details.Children.Add(nameRow);

        foreach (var u in Units) _unit.Items.Add(u);
        _unit.SelectedItem = "px";
        _unit.SelectionChanged += (_, _) => ChangeUnit(_unit.SelectedItem as string ?? "px");
        details.Children.Add(Label("Doc.Width"));
        var wRow = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 0, 10) };
        wRow.Children.Add(_w);
        wRow.Children.Add(_unit);
        details.Children.Add(wRow);
        details.Children.Add(Label("Doc.Height"));
        var hRow = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 0, 12) };
        hRow.Children.Add(_h);
        // orientation: portrait / landscape (the two sides swap)
        _portrait.Content = Page(12, 17); _landscape.Content = Page(17, 12);
        foreach (var t in new[] { _portrait, _landscape }) { t.Padding = new Thickness(7, 4, 7, 4); t.Margin = new Thickness(8, 0, 0, 0); t.Focusable = false; }
        _portrait.ToolTip = Loc.T("Doc.Portrait"); _landscape.ToolTip = Loc.T("Doc.Landscape");
        _portrait.Click += (_, _) => Orient(portrait: true);
        _landscape.Click += (_, _) => Orient(portrait: false);
        hRow.Children.Add(_portrait);
        hRow.Children.Add(_landscape);
        details.Children.Add(hRow);
        _w.TextChanged += (_, _) => UpdateOrientation();
        _h.TextChanged += (_, _) => UpdateOrientation();

        details.Children.Add(Label("Doc.Background"));
        foreach (var (key, title) in new[] { ("white", "Doc.BgWhite"), ("black", "Doc.BgBlack"), ("transparent", "Doc.BgTransparent") })
            _bg.Items.Add(new ComboBoxItem { Content = Loc.T(title), Tag = key });
        _bg.SelectedIndex = 0;
        details.Children.Add(_bg);
        // how many artboards side by side (each with a layer of its own)
        var countLabel = Label("Doc.Artboards");
        countLabel.Margin = new Thickness(0, 12, 0, 4);
        details.Children.Add(countLabel);
        Services.NumberWheel.SetStep(_count, 1);
        Services.NumberWheel.SetMin(_count, 1);
        Services.NumberWheel.SetMax(_count, 100);
        _count.HorizontalAlignment = HorizontalAlignment.Left;
        details.Children.Add(_count);
        details.Children.Add(new TextBlock { Text = Loc.T("Doc.Hint"), FontSize = 11.5, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = Loc.T("Doc.Create"), MinWidth = 110, Padding = new Thickness(0, 7, 0, 7), IsDefault = true };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => Create();
        var close = new Button { Content = Loc.T("Win.Close"), MinWidth = 96, Padding = new Thickness(0, 7, 0, 7), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        right.Children.Add(buttons);
        right.Children.Add(details);
        grid.Children.Add(right);
        Content = grid;

        _name.Text = $"{Loc.T("Doc.Untitled")}-{_main.Artboards.All().Count(a => a.Design) + 1}";
        // the last size made, or A4
        Use(_main.Settings.RecentDocs.FirstOrDefault() ?? Builtin[2].Items[0], keepName: true);
        (_main.Settings.RecentDocs.Count > 0 ? _cats[0] : _cats[4]).IsChecked = true;
        Loaded += (_, _) => { AccentService.Apply(ThemeService.Accent, ThemeService.IsLight); _name.Focus(); _name.SelectAll(); };
    }

    private static TextBlock Label(string key) => new() { Text = Loc.T(key), Margin = new Thickness(0, 0, 0, 4), Opacity = 0.85 };

    private static TextBlock Icon(string glyph, double size) =>
        new() { Text = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FlowDirection = FlowDirection.LeftToRight };

    private static FrameworkElement Page(double w, double h)
    {
        var b = new Border { Width = w, Height = h, BorderThickness = new Thickness(1.4) };
        b.SetResourceReference(Border.BorderBrushProperty, "TextFillColorPrimaryBrush");
        return new Grid { Width = 18, Height = 18, Children = { b } };
    }

    // ---- the tiles
    private List<DocPreset> Shown() => _cat switch
    {
        "recent" => _main.Settings.RecentDocs,
        "saved" => _main.Settings.DocPresets,
        _ => Builtin.First(b => b.Key == _cat).Items.ToList(),
    };

    private void FillTiles()
    {
        _tiles.Children.Clear();
        _picked = null;
        var list = Shown();
        if (list.Count == 0)
        {
            _tiles.Children.Add(new TextBlock { Text = Loc.T(_cat == "saved" ? "Doc.NoSaved" : "Doc.NoRecent"), Opacity = 0.7, Margin = new Thickness(4, 20, 4, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
            return;
        }
        foreach (var p in list) _tiles.Children.Add(Tile(p));
    }

    private Border Tile(DocPreset p)
    {
        // the page's shape, in proportion
        double ratio = p.Height <= 0 ? 1 : p.Width / p.Height;
        double pw = ratio >= 1 ? 54 : 54 * ratio, ph = ratio >= 1 ? 54 / ratio : 54;
        var page = new Border { Width = Math.Max(10, pw), Height = Math.Max(10, ph), BorderThickness = new Thickness(1.2), Background = Brushes.White, Margin = new Thickness(0, 6, 0, 10) };
        page.SetResourceReference(Border.BorderBrushProperty, "TextFillColorSecondaryBrush");
        var pageBox = new Grid { Height = 66, Children = { page } };
        var stack = new StackPanel();
        stack.Children.Add(pageBox);
        stack.Children.Add(new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(new TextBlock { Text = SizeText(p), FontSize = 11, Opacity = 0.7, TextAlignment = TextAlignment.Center, FlowDirection = FlowDirection.LeftToRight });
        var tile = new Border { Width = 132, Height = 130, Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = stack, Tag = p };
        tile.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        tile.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        tile.MouseLeftButtonDown += (_, e) =>
        {
            Pick(tile);
            Use(p, keepName: true);
            if (e.ClickCount >= 2) Create();
        };
        if (_cat == "saved")
        {
            var del = new MenuItem { Header = Loc.T("Lib.Delete") };
            del.Click += (_, _) => { _main.Settings.DocPresets.Remove(p); _main.SaveSettings(); FillTiles(); };
            tile.ContextMenu = new ContextMenu { Items = { del } };
        }
        return tile;
    }

    private void Pick(Border tile)
    {
        if (_picked != null) _picked.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        _picked = tile;
        tile.SetResourceReference(Border.BorderBrushProperty, "BrandBrush");
    }

    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    private static string SizeText(DocPreset p) => $"{Num(p.Width)} × {Num(p.Height)} {p.Unit}";

    // ---- the details
    private void Use(DocPreset p, bool keepName)
    {
        _shownUnit = Units.Contains(p.Unit) ? p.Unit : "px";
        _w.Text = Num(p.Width);
        _h.Text = Num(p.Height);
        _unit.SelectedItem = _shownUnit;
        if (!keepName) _name.Text = p.Name;
        UpdateOrientation();
    }

    private static double Read(TextBox t) =>
        double.TryParse(t.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 0;

    private void ChangeUnit(string unit)
    {
        if (unit == _shownUnit) return;
        double k = PxPer(_shownUnit) / PxPer(unit);
        double w = Read(_w), h = Read(_h);
        _shownUnit = unit;
        if (w > 0) _w.Text = Num(Math.Round(w * k, unit == "px" ? 0 : 2));
        if (h > 0) _h.Text = Num(Math.Round(h * k, unit == "px" ? 0 : 2));
    }

    private void Orient(bool portrait)
    {
        double w = Read(_w), h = Read(_h);
        if (w > 0 && h > 0 && (portrait ? w > h : h > w)) (_w.Text, _h.Text) = (_h.Text, _w.Text);
        UpdateOrientation();
    }

    private void UpdateOrientation()
    {
        double w = Read(_w), h = Read(_h);
        _portrait.IsChecked = h >= w;
        _landscape.IsChecked = w > h;
    }

    private int Px(TextBox t) => (int)Math.Clamp(Math.Round(Read(t) * PxPer(_shownUnit)), 16, 10000);

    private void SavePreset()
    {
        double w = Read(_w), h = Read(_h);
        if (w <= 0 || h <= 0) { _w.Focus(); return; }
        var name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : $"{Num(w)} × {Num(h)} {_shownUnit}";
        _main.Settings.DocPresets.RemoveAll(x => x.Name == name);
        _main.Settings.DocPresets.Insert(0, new DocPreset { Name = name, Width = w, Height = h, Unit = _shownUnit });
        _main.SaveSettings();
        _cats[1].IsChecked = true;
        FillTiles();
    }

    private void Create()
    {
        double w = Read(_w), h = Read(_h);
        if (w <= 0) { _w.Focus(); return; }
        if (h <= 0) { _h.Focus(); return; }
        // the size made comes first in Recent
        var recent = _main.Settings.RecentDocs;
        recent.RemoveAll(x => Math.Abs(x.Width - w) < 0.001 && Math.Abs(x.Height - h) < 0.001 && x.Unit == _shownUnit);
        var label = _picked?.Tag is DocPreset dp && Math.Abs(dp.Width - w) < 0.001 && Math.Abs(dp.Height - h) < 0.001 ? dp.Name : $"{Num(w)} × {Num(h)}";
        recent.Insert(0, new DocPreset { Name = label, Width = w, Height = h, Unit = _shownUnit });
        if (recent.Count > 8) recent.RemoveRange(8, recent.Count - 8);
        _main.SaveSettings();
        int count = int.TryParse(_count.Text.Trim(), out var n) ? Math.Clamp(n, 1, 100) : 1;
        Answer = new Result(_name.Text.Trim(), Px(_w), Px(_h), (_bg.SelectedItem as ComboBoxItem)?.Tag as string ?? "white", count);
        DialogResult = true;
    }

    public static Result? Ask(MainViewModel main)
    {
        var w = new NewDocumentWindow(main);
        if (Application.Current?.MainWindow is { IsLoaded: true } owner) w.Owner = owner;
        return w.ShowDialog() == true ? w.Answer : null;
    }
}
