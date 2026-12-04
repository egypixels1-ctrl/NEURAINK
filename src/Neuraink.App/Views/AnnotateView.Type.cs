using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;
using Neuraink.Core;
using Shapes = System.Windows.Shapes;

namespace Neuraink.App.Views;

/// <summary>
/// The Type tools in the studio: the button and its list of ten (opened by resting the mouse on it), the I-beam, a click or a
/// drag on the artboard to write, the editor over the text (in the artboard's units, so it zooms with it), the Control bar's
/// Character / Paragraph fields and the Character panel of the thin bar.
/// </summary>
public partial class AnnotateView
{
    // ------------------------------------------------------------------ the button and its list
    private Popup? _typePopup;
    private System.Windows.Threading.DispatcherTimer? _typeHover, _typeAway;

    /// <summary>The Type button shows the tool in use: T, with its marks (the area box, the path, the vertical arrow, RTL).</summary>
    private void UpdateTypeIcon()
    {
        if (_vm == null) return;
        var glyph = TypeGlyph(_vm.TypeTool, Brushes.White, 18);
        // the icon follows the button's ink (dark under the mouse, like the other tools)
        foreach (var child in ((Grid)glyph).Children.OfType<FrameworkElement>())
        {
            var bind = new System.Windows.Data.Binding("Foreground") { Source = TypeButton };
            if (child is TextBlock t) t.SetBinding(TextBlock.ForegroundProperty, bind);
            else if (child is Shapes.Shape sh) sh.SetBinding(Shapes.Shape.StrokeProperty, bind);
        }
        TypeIcon.Content = glyph;
    }

    /// <summary>
    /// The Type tools' icons, drawn: a T (for vertical, a T turned); an area tool puts it in a box, a path tool on a curve, a
    /// right-to-left tool adds a small arrow under it, Touch Type a T with a small handle.
    /// </summary>
    public static FrameworkElement TypeGlyph(string key, Brush ink, double size)
    {
        var g = new Grid { Width = size, Height = size };
        bool vertical = key.StartsWith("vertical", StringComparison.Ordinal);
        var t = new TextBlock
        {
            Text = "T", FontFamily = new FontFamily("Times New Roman"), FontSize = size * 0.95, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -size * 0.1, 0, 0), RenderTransformOrigin = new Point(0.5, 0.5),
        };
        if (vertical) t.RenderTransform = new RotateTransform(90);
        g.Children.Add(t);
        if (key.Contains("area"))
            g.Children.Add(new Shapes.Rectangle { Stroke = ink, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 1.5 } });
        if (key.Contains("path"))
            g.Children.Add(new Shapes.Path { Data = Geometry.Parse("M0,13 C4,7 10,17 16,11"), Stroke = ink, StrokeThickness = 1.1, Stretch = Stretch.None, VerticalAlignment = VerticalAlignment.Bottom });
        if (key.StartsWith("rtl", StringComparison.Ordinal))
            g.Children.Add(new Shapes.Path { Data = Geometry.Parse("M9,0 L1,0 M3,-2 L1,0 L3,2"), Stroke = ink, StrokeThickness = 1, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2) });
        if (key == "touch")
            g.Children.Add(new Shapes.Rectangle { Width = 5, Height = 5, Stroke = ink, StrokeThickness = 1, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top });
        return g;
    }

    private void OnTypeClick(object sender, RoutedEventArgs e)
    {
        if (_typePopup is { IsOpen: true }) _typePopup.IsOpen = false;
        _vm?.UseType(null);
        Focus();
    }

    private void OnTypeRight(object sender, MouseButtonEventArgs e) { ShowTypeFlyout(hover: false); e.Handled = true; }

    private void OnTypeEnter(object sender, MouseEventArgs e)
    {
        _typeAway?.Stop();
        if (_typePopup is { IsOpen: true }) return;
        _typeHover?.Stop();
        _typeHover = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _typeHover.Tick += (_, _) =>
        {
            _typeHover?.Stop();
            if (TypeButton.IsMouseOver && Mouse.LeftButton != MouseButtonState.Pressed) ShowTypeFlyout(hover: true);
        };
        _typeHover.Start();
    }

    private void OnTypeLeave(object sender, MouseEventArgs e)
    {
        _typeHover?.Stop();
        CloseTypeFlyoutSoon();
    }

    private void CloseTypeFlyoutSoon()
    {
        if (_typePopup is not { IsOpen: true }) return;
        _typeAway?.Stop();
        _typeAway = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _typeAway.Tick += (_, _) =>
        {
            _typeAway?.Stop();
            if (_typePopup is { IsOpen: true } p && !TypeButton.IsMouseOver && !(p.Child?.IsMouseOver ?? false)) p.IsOpen = false;
        };
        _typeAway.Start();
    }

    private void ShowTypeFlyout(bool hover)
    {
        if (_vm == null) return;
        if (_typePopup is { IsOpen: true }) { if (!hover) _typePopup.StaysOpen = false; return; }
        var popup = new Popup
        {
            PlacementTarget = TypeButton, Placement = PlacementMode.Right, HorizontalOffset = 2, StaysOpen = hover, AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
        };
        _typePopup = popup;
        var list = new StackPanel { Margin = new Thickness(4) };
        foreach (var tool in AnnotateViewModel.TypeTools)
        {
            var row = new DockPanel { MinWidth = 290, Background = Brushes.Transparent, Opacity = tool.Ready ? 1 : 0.5 };
            var keyText = new TextBlock { Text = tool.Shortcut is { } k ? $"({k})" : "", Foreground = Brushes.White, Opacity = 0.6, FontSize = 12, Margin = new Thickness(16, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(keyText, Dock.Right);
            row.Children.Add(keyText);
            row.Children.Add(new TextBlock { Text = tool.Key == _vm.TypeTool ? "■" : "", Width = 14, FontSize = 7, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
            var icon = TypeGlyph(tool.Key, Brushes.White, 16);
            icon.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = Loc.T(tool.Name), Foreground = Brushes.White, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button
            {
                Content = row, Padding = new Thickness(8, 6, 8, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), Focusable = false, Cursor = Cursors.Hand, ToolTip = tool.Ready ? null : Loc.T("Type.Soon"),
            };
            var key = tool.Key;
            b.Click += (_, _) => { popup.IsOpen = false; _vm.UseType(key); UpdateTypeIcon(); Focus(); };
            list.Children.Add(b);
        }
        popup.Child = new Border
        {
            Child = list, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(250, 38, 38, 42)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), BorderThickness = new Thickness(1), FlowDirection = FlowDirection.LeftToRight,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.5 },
        };
        popup.Child.MouseEnter += (_, _) => _typeAway?.Stop();
        popup.Child.MouseLeave += (_, _) => CloseTypeFlyoutSoon();
        popup.IsOpen = true;
    }

    // ------------------------------------------------------------------ writing on the artboard
    private Point? _typeFrom, _typeTo;

    /// <summary>The Type tool pressed on the artboard: a click writes there, a drag draws the box to write in.</summary>
    private void TypeDown(Point p, MouseButtonEventArgs e)
    {
        CommitEditor();
        _typeFrom = p; _typeTo = p;
        Overlay.CaptureMouse();
        e.Handled = true;
    }

    private bool TypeMove(Point p)
    {
        if (_typeFrom == null) return false;
        _typeTo = p;
        DrawLive();
        return true;
    }

    private bool TypeUp(Point p)
    {
        if (_typeFrom is not { } a || _vm == null) return false;
        _typeFrom = null; _typeTo = null;
        if (Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
        DrawLive();
        var r = new Rect(a, p);
        if (r.Width > 6 / _zoom && r.Height > 6 / _zoom) _vm.BeginTextAt(a, r, 4 / _zoom);
        else _vm.BeginTextAt(a, null, 4 / _zoom);
        return true;
    }

    /// <summary>The box being dragged: a thin blue rectangle, its width and height beside it (like Illustrator).</summary>
    private void DrawTypeBox()
    {
        if (_typeFrom is not { } a || _typeTo is not { } b) return;
        var r = new Rect(a, b);
        if (r.Width < 2 / _zoom && r.Height < 2 / _zoom) return;
        var blue = new SolidColorBrush(Color.FromRgb(0x2E, 0x8B, 0xFF));
        var box = new Shapes.Rectangle { Width = r.Width, Height = r.Height, Stroke = blue, StrokeThickness = 1 / _zoom, IsHitTestVisible = false };
        Canvas.SetLeft(box, r.X); Canvas.SetTop(box, r.Y);
        Live.Children.Add(box);
        var label = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(230, 200, 200, 200)), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 2, 6, 2),
            Child = new TextBlock { Text = $"W: {r.Width:0.##} px\nH: {r.Height:0.##} px", FontSize = 11, Foreground = Brushes.Black },
            LayoutTransform = new ScaleTransform(1 / _zoom, 1 / _zoom), IsHitTestVisible = false,
        };
        Canvas.SetLeft(label, b.X + 10 / _zoom); Canvas.SetTop(label, b.Y + 10 / _zoom);
        Live.Children.Add(label);
    }

    // ------------------------------------------------------------------ the editor (NEURAINK's own, over the text)
    private TextEditorSurface? _editor;
    private Segment? _editorSeg;
    /// <summary>The editor open over a text (the screenshot test).</summary>
    public TextEditorSurface? Editor => _editor;
    /// <summary>The font list opened from the Control bar (the screenshot test).</summary>
    public void OpenFontList() => OnFontButton(FontBox, new RoutedEventArgs());

    private void OnTextEditRequested(Segment s)
    {
        CloseEditor();
        if (s.TextObj == null || _vm == null) return;
        _editorSeg = s;
        var ed = new TextEditorSurface(_vm, s, Color.FromRgb(0x2E, 0x8B, 0xFF));
        ed.Finished += () => { CommitEditor(); _vm?.UseSelect(); Focus(); };
        _editor = ed;
        TextLayer.Children.Add(ed);
        Draw();
        Dispatcher.BeginInvoke(() =>
        {
            ed.Focus();
            Keyboard.Focus(ed);
            // opened by a click on the text: the caret where it was clicked; else at the end
            var at = Mouse.GetPosition(ed);
            bool onIt = at.X >= 0 && at.Y >= 0 && at.X <= ed.ActualWidth && at.Y <= ed.ActualHeight;
            ed.SetCaret(onIt && s.TextObj.Content.Length > 0 ? ed.HitIndex(at - new Vector(4, 2)) : s.TextObj.Content.Length);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>A setting changed from the bar or the panel: the editor follows the new layout (and keeps the keyboard).</summary>
    private void StyleEditor() => _editor?.Restyled();
    private void RememberEditor() => _editor?.Snapshot();

    /// <summary>The writing is kept (an empty text goes) and the editor closes.</summary>
    private void CommitEditor()
    {
        if (_editor == null || _vm == null) return;
        CloseEditor();
        _vm.CommitText(null);
    }

    private void CloseEditor()
    {
        if (_editor != null) TextLayer.Children.Remove(_editor);
        _editor = null;
        _editorSeg = null;
    }


    // ------------------------------------------------------------------ the font list (note 107)
    /// <summary>A font of the list: its name, and its star (a favourite).</summary>
    public sealed class FontItem(string name, bool fav) : System.ComponentModel.INotifyPropertyChanged
    {
        public string Name { get; } = name;
        private bool _fav = fav;
        public bool Favorite { get => _fav; set { _fav = value; PropertyChanged?.Invoke(this, new(nameof(Star))); } }
        /// <summary>★ (a favourite) or ☆.</summary>
        public string Star => _fav ? "\uE735" : "\uE734";
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private List<FontItem>? _fontItems;
    private bool _arabicKnown;

    private void OnFontButton(object sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not FrameworkElement b) return;
        var favs = _vm.FavoriteFonts;
        _fontItems = TextLayout.FontNames.Select(n => new FontItem(n, favs.Contains(n, StringComparer.OrdinalIgnoreCase))).ToList();
        FontPopup.PlacementTarget = b;
        FontSearch.Text = "";
        FilterFonts();
        FontPopup.IsOpen = true;
        // the font in use: picked and in sight
        var cur = _fontItems.FirstOrDefault(f => f.Name.Equals(_vm.TextFont, StringComparison.OrdinalIgnoreCase));
        if (cur != null && FontList.Items.Contains(cur)) { FontList.SelectedItem = cur; FontList.ScrollIntoView(cur); }
        Dispatcher.BeginInvoke(() => { FontSearch.Focus(); Keyboard.Focus(FontSearch); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnFontPopupClosed(object? sender, EventArgs e) => ReturnToEditor();

    private void OnFontSearch(object sender, TextChangedEventArgs e) => FilterFonts();

    private void OnFontFilter(object sender, RoutedEventArgs e)
    {
        if (_fontItems == null) return;
        if (FontArabic.IsChecked == true && !_arabicKnown)
        {
            // which fonts have Arabic letters: looked up once, away from the window
            FontCount.Text = "…";
            var names = _fontItems.Select(f => f.Name).ToList();
            System.Threading.Tasks.Task.Run(() => { foreach (var n in names) TextLayout.HasArabic(n); })
                .ContinueWith(_ => Dispatcher.BeginInvoke(() => { _arabicKnown = true; FilterFonts(); }));
            return;
        }
        FilterFonts();
    }

    /// <summary>The list as searched and filtered: the words typed anywhere in the name (all of them), favourites first.</summary>
    private void FilterFonts()
    {
        if (_fontItems == null || _vm == null) return;
        var q = FontSearch.Text.Trim();
        FontSearchHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<FontItem> list = _fontItems.Where(f => words.All(w => f.Name.Contains(w, StringComparison.OrdinalIgnoreCase)));
        if (FontFav.IsChecked == true) list = list.Where(f => f.Favorite);
        else if (FontRecent.IsChecked == true)
        {
            var recent = _vm.RecentFonts;
            list = list.Where(f => recent.Contains(f.Name, StringComparer.OrdinalIgnoreCase)).OrderBy(f => recent.FindIndex(r => r.Equals(f.Name, StringComparison.OrdinalIgnoreCase)));
        }
        else if (FontArabic.IsChecked == true && _arabicKnown) list = list.Where(f => TextLayout.HasArabic(f.Name));
        if (FontRecent.IsChecked != true) list = list.OrderBy(f => f.Favorite ? 0 : 1).ThenBy(f => q.Length > 0 && f.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : 1);
        var shown = list.ToList();
        FontList.ItemsSource = shown;
        FontCount.Text = string.Format(Loc.T("Type.FontsCount"), shown.Count);
        if (shown.Count > 0 && q.Length > 0) { FontList.SelectedIndex = 0; FontList.ScrollIntoView(shown[0]); }
    }

    /// <summary>↑ ↓ through the list from the search field, Enter takes the font, Esc closes.</summary>
    private void OnFontSearchKey(object sender, KeyEventArgs e)
    {
        int n = FontList.Items.Count;
        switch (e.Key)
        {
            case Key.Down or Key.Up when n > 0:
                int i = Math.Clamp(FontList.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, n - 1);
                FontList.SelectedIndex = i;
                FontList.ScrollIntoView(FontList.SelectedItem);
                if (sender == FontList) FontSearch.Focus();
                break;
            case Key.Enter:
                if ((FontList.SelectedItem ?? (n > 0 ? FontList.Items[0] : null)) is FontItem f) PickFont(f.Name);
                break;
            case Key.Escape: FontPopup.IsOpen = false; break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnFontListClick(object sender, MouseButtonEventArgs e)
    {
        // the star is not a pick
        for (var d = e.OriginalSource as DependencyObject; d != null && d != FontList; d = VisualTreeHelper.GetParent(d))
            if (d is Button) return;
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FontItem f) PickFont(f.Name);
    }

    private void OnFontStar(object sender, RoutedEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.Tag is not FontItem f) return;
        f.Favorite = !f.Favorite;
        _vm.SetFavoriteFont(f.Name, f.Favorite);
        if (FontFav.IsChecked == true) FilterFonts();
        e.Handled = true;
    }

    private void PickFont(string name)
    {
        if (_vm == null) return;
        FontPopup.IsOpen = false;
        _vm.TextFont = name;
        ReturnToEditor();
    }

    private void OnSizePicked(object sender, SelectionChangedEventArgs e)
    {
        if (_vm == null || sender is not ComboBox c || c.SelectedItem is not string s) return;
        _vm.TextSizeText = s;
        c.SelectedIndex = -1;
        c.Text = _vm.TextSizeText;
        ReturnToEditor();
    }

    /// <summary>Enter in a field of the Control bar / Character panel: the value is taken, and the writing goes on.</summary>
    private void OnTextFieldKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        switch (sender)
        {
            case ComboBox c: c.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource(); break;
            case TextBox t: t.GetBindingExpression(TextBox.TextProperty)?.UpdateSource(); break;
        }
        e.Handled = true;
        ReturnToEditor();
    }

    private void ReturnToEditor()
    {
        if (_editor != null) Dispatcher.BeginInvoke(() => _editor?.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnCharacterPanel(object sender, RoutedEventArgs e) => CharacterPopup.IsOpen = !CharacterPopup.IsOpen;

    /// <summary>The Character panel opened (the screenshot test).</summary>
    public void OpenCharacterPanel() => CharacterPopup.IsOpen = true;
    private void OnCharacterLink(object sender, MouseButtonEventArgs e) => CharacterPopup.IsOpen = true;
    private void OnCharacterClose(object sender, RoutedEventArgs e) => CharacterPopup.IsOpen = false;
    private void OnTouchType(object sender, RoutedEventArgs e) => _vm?.UseType("touch");
}
