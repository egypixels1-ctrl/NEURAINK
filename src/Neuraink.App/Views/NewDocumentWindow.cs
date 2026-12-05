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
    private static DocPreset Q(string name, double w, double h, string ratio) => new() { Name = name, Width = w, Height = h, Unit = "px", Ratio = ratio };

    /// <summary>The Platforms tab: the sizes each social platform asks for (pixels), with their aspect.</summary>
    public static readonly (string Name, DocPreset[] Items)[] Platforms =
    [
        ("Instagram", new[]
        {
            Q("Square Post", 1080, 1080, "1:1"), Q("Portrait Post", 1080, 1350, "4:5"), Q("Full Portrait Post", 1080, 1440, "3:4"), Q("Landscape Post", 1080, 566, "1.91:1"),
            Q("Story", 1080, 1920, "9:16"), Q("Reel", 1080, 1920, "9:16"), Q("Reel Cover", 1080, 1920, "9:16"), Q("Square Carousel", 1080, 1080, "1:1"),
            Q("Portrait Carousel", 1080, 1350, "4:5"), Q("Full Portrait Carousel", 1080, 1440, "3:4"), Q("Landscape Carousel", 1080, 566, "1.91:1"),
            Q("Profile Picture", 320, 320, "1:1"), Q("Highlight Cover", 1080, 1080, "1:1"),
        }),
        ("Facebook", new[] { Q("Square Post", 1080, 1080, "1:1"), Q("Landscape Post", 1200, 630, "1.91:1"), Q("Story", 1080, 1920, "9:16"), Q("Cover", 820, 312, "205:78") }),
        ("Snapchat", new[] { Q("Story", 1080, 1920, "9:16") }),
        ("X (Twitter)", new[] { Q("Landscape Post", 1600, 900, "16:9"), Q("Square Post", 1080, 1080, "1:1"), Q("Header", 1500, 500, "3:1") }),
        ("TikTok", new[] { Q("Video", 1080, 1920, "9:16") }),
        ("YouTube", new[] { Q("Thumbnail", 1280, 720, "16:9"), Q("Channel Banner", 2560, 1440, "16:9"), Q("Shorts", 1080, 1920, "9:16") }),
        ("LinkedIn", new[] { Q("Square Post", 1200, 1200, "1:1"), Q("Landscape Post", 1200, 627, "1.91:1") }),
    ];

    /// <summary>A size in a unit, rounded neatly (px whole, mm one decimal, the rest two).</summary>
    public static string InUnit(double px, string unit) =>
        (px / PxPer(unit)).ToString(unit switch { "px" => "0", "mm" or "pt" => "0.#", _ => "0.##" }, CultureInfo.InvariantCulture);

    /// <summary>"210 × 297 mm" in the unit chosen.</summary>
    public static string SizeIn(double wPx, double hPx, string unit) => $"{InUnit(wPx, unit)} × {InUnit(hPx, unit)} {unit}";

    /// <summary>The aspect of a size: 1:√2 for the A sizes, small whole numbers when they are, else "1.91:1".</summary>
    public static string RatioOf(double w, double h)
    {
        if (w <= 0 || h <= 0) return "";
        double r = w / h;
        if (Math.Abs(r - 1 / Math.Sqrt(2)) < 0.004) return "1:√2";
        if (Math.Abs(r - Math.Sqrt(2)) < 0.006) return "√2:1";
        foreach (var (a, b) in new[] { (1, 1), (4, 5), (3, 4), (2, 3), (9, 16), (5, 4), (4, 3), (3, 2), (16, 9), (3, 1), (1, 3), (5, 7), (7, 5), (17, 22), (22, 17), (17, 28), (28, 17), (11, 17), (17, 11) })
            if (Math.Abs(r - (double)a / b) < 0.006) return $"{a}:{b}";
        return r >= 1 ? $"{r:0.##}:1" : $"1:{1 / r:0.##}";
    }

    private readonly MainViewModel _main;
    private readonly WrapPanel _tiles = new();
    private readonly TextBox _name = new() { FontSize = 14, Padding = new Thickness(8, 5, 8, 5) };
    private readonly TextBox _w = new() { Width = 96, Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBox _h = new() { Width = 96, Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };
    private readonly ComboBox _unit = new() { Width = 72, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ComboBox _platform = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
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
        foreach (var (key, title) in new[] { ("recent", "Doc.Recent"), ("saved", "Doc.Saved"), ("platforms", "Doc.Platforms"), ("mobile", "Doc.Mobile"), ("web", "Doc.Web"), ("print", "Doc.Print"), ("art", "Doc.Art") })
        {
            var rb = new RadioButton { Content = Loc.T(title), GroupName = "doccat", Tag = key, Margin = new Thickness(0, 0, 6, 4) };
            rb.SetResourceReference(StyleProperty, "PanelTab");
            rb.Checked += (_, _) => { _cat = (string)rb.Tag; FillTiles(); };
            _cats.Add(rb);
            bar.Children.Add(rb);
        }
        DockPanel.SetDock(bar, Dock.Top);
        left.Children.Add(bar);
        // Platforms: which one (Instagram first)
        foreach (var (pn, _) in Platforms) _platform.Items.Add(new ComboBoxItem { Content = pn, Tag = pn });
        _platform.SelectedItem = _platform.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _main.Settings.DocPlatform) ?? _platform.Items[0];
        _platform.SelectionChanged += (_, _) =>
        {
            _main.Settings.DocPlatform = (_platform.SelectedItem as ComboBoxItem)?.Tag as string ?? "Instagram";
            _main.SaveSettings();
            FillTiles();
        };
        DockPanel.SetDock(_platform, Dock.Top);
        left.Children.Add(_platform);
        // room round the tiles: one grows a little under the mouse and must not be cut at the edge
        _tiles.Margin = new Thickness(6, 6, 0, 0);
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
        // the unit last chosen: the sizes of every tile are shown in it
        _shownUnit = Units.Contains(_main.Settings.DocUnit) ? _main.Settings.DocUnit : "px";
        _unit.SelectedItem = _shownUnit;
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
        (_main.Settings.RecentDocs.Count > 0 ? _cats[0] : _cats.First(c => (string)c.Tag == "print")).IsChecked = true;
        Loaded += (_, _) => { AccentService.Apply(ThemeService.Accent, ThemeService.IsLight); _name.Focus(); _name.SelectAll(); };
    }

    /// <summary>A tab of sizes shown (the screenshot test).</summary>
    public void ShowTab(string key) { if (_cats.FirstOrDefault(c => (string)c.Tag == key) is { } rb) rb.IsChecked = true; }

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
        "platforms" => (Platforms.FirstOrDefault(p => p.Name == _main.Settings.DocPlatform).Items ?? Platforms[0].Items).ToList(),
        _ => Builtin.First(b => b.Key == _cat).Items.ToList(),
    };

    private void FillTiles()
    {
        _platform.Visibility = _cat == "platforms" ? Visibility.Visible : Visibility.Collapsed;
        _tiles.Children.Clear();
        _picked = null;
        var list = Shown();
        if (list.Count == 0)
        {
            _tiles.Children.Add(new TextBlock { Text = Loc.T(_cat == "saved" ? "Doc.NoSaved" : "Doc.NoRecent"), Opacity = 0.7, Margin = new Thickness(4, 20, 4, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
            return;
        }
        // the ready sizes: as changed by hand (⋮ ▸ Edit size), else as they came
        bool ready = _cat is not ("recent" or "saved");
        foreach (var p in list)
        {
            if (!ready) { _tiles.Children.Add(Tile(p, null, null)); continue; }
            var key = _cat == "platforms" ? $"platforms/{_main.Settings.DocPlatform}/{p.Name}" : $"{_cat}/{p.Name}";
            var shown = _main.Settings.DocOverrides.TryGetValue(key, out var o) ? o : p;
            _tiles.Children.Add(Tile(shown, p, key));
        }
    }

    private Border Tile(DocPreset p, DocPreset? original, string? key)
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
        // its aspect, small
        stack.Children.Add(new TextBlock { Text = p.RatioText ?? p.Ratio ?? RatioOf(p.Width * PxPer(p.Unit), p.Height * PxPer(p.Unit)), FontSize = 10, Opacity = 0.5, TextAlignment = TextAlignment.Center, FlowDirection = FlowDirection.LeftToRight });
        // ⋮ in its corner (shown with the mouse over it; always when it was changed by hand), and a dot when it was
        bool changed = original != null && !ReferenceEquals(p, original);
        var more = new Button
        {
            Content = Icon("\uE712", 12), Width = 24, Height = 24, Padding = new Thickness(0), MinWidth = 0, MinHeight = 0, Focusable = false, Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, -4, 0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Opacity = changed ? 1 : 0, ToolTip = Loc.T("Preset.More"),
        };
        ((TextBlock)more.Content).RenderTransform = new RotateTransform(90, 6, 6);
        var face = new Grid();
        face.Children.Add(stack);
        face.Children.Add(more);
        if (changed && original != null)
        {
            var dot = new Border
            {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 2, 0, 0),
                ToolTip = Loc.F("Preset.Changed", SizeIn(original.Width * PxPer(original.Unit), original.Height * PxPer(original.Unit), _shownUnit)),
            };
            dot.SetResourceReference(Border.BackgroundProperty, "BrandBrush");
            face.Children.Add(dot);
        }
        var tile = new Border { Width = 132, Height = 142, Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = face, Tag = p };
        // the mouse over it: it grows a little, softly, and its ⋮ shows
        var grow = new ScaleTransform(1, 1);
        tile.RenderTransform = grow;
        tile.RenderTransformOrigin = new Point(0.5, 0.5);
        void Grow(double to)
        {
            var a = new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(120)) { EasingFunction = new System.Windows.Media.Animation.QuadraticEase() };
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            grow.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        tile.MouseEnter += (_, _) =>
        {
            Grow(1.04);
            Panel.SetZIndex(tile, 1);
            more.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
            if (tile != _picked) tile.SetResourceReference(Border.BorderBrushProperty, "BrandBrush");
        };
        tile.MouseLeave += (_, _) =>
        {
            Grow(1);
            Panel.SetZIndex(tile, 0);
            more.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(changed ? 1 : 0, TimeSpan.FromMilliseconds(120)));
            if (tile != _picked) tile.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        };
        more.Click += (_, e) => { e.Handled = true; PresetMenu(more, p, original, key); };
        tile.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        tile.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        tile.MouseLeftButtonDown += (_, e) =>
        {
            Pick(tile);
            Use(p, keepName: true);
            if (e.ClickCount >= 2) Create();
        };
        tile.MouseRightButtonUp += (_, e) => { e.Handled = true; PresetMenu(tile, p, original, key); };
        return tile;
    }

    /// <summary>
    /// ⋮ (or a right click): a ready size — Edit size…, Back to its own size (when changed), Copy to Saved; a saved one — Edit,
    /// Delete; a recent one — Remove from the list.
    /// </summary>
    private void PresetMenu(FrameworkElement at, DocPreset p, DocPreset? original, string? key)
    {
        var menu = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem Item(string text, Action act) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => act(); return mi; }
        switch (_cat)
        {
            case "recent":
                menu.Items.Add(Item(Loc.T("Home.Forget"), () => { _main.Settings.RecentDocs.Remove(p); _main.SaveSettings(); FillTiles(); }));
                break;
            case "saved":
                menu.Items.Add(Item(Loc.T("Preset.Edit"), () =>
                {
                    if (PresetEditWindow.Ask(this, p, _shownUnit) is not { } n) return;
                    int i = _main.Settings.DocPresets.IndexOf(p);
                    if (i >= 0) _main.Settings.DocPresets[i] = n;
                    _main.SaveSettings();
                    FillTiles();
                }));
                menu.Items.Add(Item(Loc.T("Lib.Delete"), () => { _main.Settings.DocPresets.Remove(p); _main.SaveSettings(); FillTiles(); }));
                break;
            default:
                if (key == null) return;
                menu.Items.Add(Item(Loc.T("Preset.Edit"), () =>
                {
                    if (PresetEditWindow.Ask(this, p, _shownUnit) is not { } n) return;
                    n.Ratio = null;
                    _main.Settings.DocOverrides[key] = n;
                    _main.SaveSettings();
                    FillTiles();
                }));
                if (_main.Settings.DocOverrides.ContainsKey(key))
                    menu.Items.Add(Item(Loc.T("Preset.Reset"), () => { _main.Settings.DocOverrides.Remove(key); _main.SaveSettings(); FillTiles(); }));
                menu.Items.Add(Item(Loc.T("Preset.ToSaved"), () => { _main.Settings.DocPresets.Insert(0, p.Copy()); _main.SaveSettings(); }));
                break;
        }
        menu.IsOpen = true;
    }

    private void Pick(Border tile)
    {
        if (_picked != null) _picked.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        _picked = tile;
        tile.SetResourceReference(Border.BorderBrushProperty, "BrandBrush");
    }

    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    /// <summary>A tile's size in the unit chosen (A4 is 210 × 297 mm, 21 × 29.7 cm or 794 × 1123 px).</summary>
    private string SizeText(DocPreset p) => SizeIn(p.Width * PxPer(p.Unit), p.Height * PxPer(p.Unit), _shownUnit);

    // ---- the details
    private void Use(DocPreset p, bool keepName)
    {
        // the size in the unit chosen (the tiles show it so)
        _w.Text = InUnit(p.Width * PxPer(p.Unit), _shownUnit);
        _h.Text = InUnit(p.Height * PxPer(p.Unit), _shownUnit);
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
        _main.Settings.DocUnit = unit;
        ViewModels.HomeViewModel.Unit = unit;
        _main.SaveSettings();
        FillTiles();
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
