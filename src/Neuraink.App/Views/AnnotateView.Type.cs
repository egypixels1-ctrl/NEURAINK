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

    // ------------------------------------------------------------------ the editor
    private TextBox? _editor;
    private Segment? _editorSeg;

    private void OnTextEditRequested(Segment s)
    {
        CloseEditor();
        if (s.TextObj is not { } t || _vm == null) return;
        _editorSeg = s;
        var tb = new TextBox
        {
            Text = t.Content, AcceptsReturn = true, AcceptsTab = false, BorderThickness = new Thickness(0), Padding = new Thickness(0), Background = Brushes.Transparent,
            MinWidth = 4, Focusable = true, CaretBrush = new SolidColorBrush(ThemeService.AccentColor), SelectionBrush = new SolidColorBrush(ThemeService.AccentColor),
            Style = null, Template = EditorTemplate(), RenderTransformOrigin = new Point(0, 0),
        };
        NumberWheel.SetOff(tb, true);
        _editor = tb;
        StyleEditor();
        tb.TextChanged += (_, _) => { _vm?.TypingText(tb.Text); PlaceEditor(); };
        tb.SizeChanged += (_, _) => PlaceEditor();
        tb.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { CommitEditor(); _vm?.UseSelect(); Focus(); e.Handled = true; }
        };
        TextLayer.Children.Add(tb);
        Draw();
        Dispatcher.BeginInvoke(() => { tb.Focus(); tb.CaretIndex = tb.Text.Length; PlaceEditor(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>A bare editor: no frame, no margins, so its letters sit where the text is drawn.</summary>
    private static ControlTemplate EditorTemplate()
    {
        var t = new ControlTemplate(typeof(TextBox));
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
        host.SetValue(Control.PaddingProperty, new Thickness(0));
        t.VisualTree = host;
        return t;
    }

    /// <summary>The editor takes the text's font, size, colour, alignment and digits.</summary>
    private void StyleEditor()
    {
        if (_editor is not { } tb || _editorSeg?.TextObj is not { } t || _vm == null) return;
        var st = t.Style;
        var face = TextLayout.TypefaceOf(st);
        tb.FontFamily = face.FontFamily;
        tb.FontWeight = face.Weight;
        tb.FontStyle = face.Style;
        tb.FontSize = TextLayout.SizePx(st);
        var fill = _vm.FillOf(_editorSeg) ?? _vm.StrokeOf(_editorSeg) ?? Colors.Black;
        tb.Foreground = new SolidColorBrush(fill);
        tb.FlowDirection = t.Rtl && t.Mode != "vertical" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        // in the editor's own direction: "right" is its start when it runs right to left
        var align = t.Mode == "vertical" ? TextAlignment.Center : st.Align switch
        {
            "center" => TextAlignment.Center,
            "justify" => TextAlignment.Justify,
            "left" => t.Rtl ? TextAlignment.Right : TextAlignment.Left,
            _ => t.Rtl ? TextAlignment.Left : TextAlignment.Right,
        };
        tb.TextAlignment = align;
        TextBlock.SetLineHeight(tb, TextLayout.LeadingPx(st));
        TextBlock.SetLineStackingStrategy(tb, LineStackingStrategy.BlockLineHeight);
        tb.Language = System.Windows.Markup.XmlLanguage.GetLanguage(TextLayout.CultureOf(st.Lang).IetfLanguageTag);
        if (st.Digits == "arabic") NumberSubstitution.SetSubstitution(tb, NumberSubstitutionMethod.European);
        else
        {
            NumberSubstitution.SetCultureSource(tb, NumberCultureSource.Override);
            NumberSubstitution.SetCultureOverride(tb, CultureInfo.GetCultureInfo(st.Digits == "persian" ? "fa-IR" : "ar-SA"));
            NumberSubstitution.SetSubstitution(tb, NumberSubstitutionMethod.Traditional);
        }
        switch (t.Mode)
        {
            case "area":
                tb.TextWrapping = TextWrapping.Wrap; tb.Width = t.W; tb.Height = t.H; tb.MaxWidth = double.PositiveInfinity;
                break;
            case "vertical":
                tb.TextWrapping = TextWrapping.Wrap; tb.Width = TextLayout.SizePx(st) * 1.35; tb.Height = double.NaN;
                break;
            default:
                tb.TextWrapping = TextWrapping.NoWrap; tb.Width = double.NaN; tb.Height = double.NaN;
                break;
        }
        PlaceEditor();
    }

    /// <summary>The editor over the text: its box, then the text's scale, baseline and matrix (a turned text is written turned).</summary>
    private void PlaceEditor()
    {
        if (_editor is not { } tb || _editorSeg?.TextObj is not { } t) return;
        double w = tb.ActualWidth > 0 ? tb.ActualWidth : 4, h = tb.ActualHeight > 0 ? tb.ActualHeight : TextLayout.LeadingPx(t.Style);
        var box = t.Mode switch
        {
            "area" => new Rect(t.X, t.Y, t.W, t.H),
            "vertical" => new Rect(t.X - w / 2, t.Y, w, h),
            _ => new Rect(t.Rtl ? t.X - w : t.X, t.Y, w, h),
        };
        Canvas.SetLeft(tb, 0);
        Canvas.SetTop(tb, 0);
        tb.RenderTransform = new MatrixTransform(TextLayout.PlacementOf(t, box));
    }

    /// <summary>The text written is kept (an empty one goes) and the editor closes.</summary>
    private void CommitEditor()
    {
        if (_editor == null || _vm == null) return;
        var text = _editor.Text;
        CloseEditor();
        _vm.CommitText(text);
    }

    private void CloseEditor()
    {
        if (_editor != null) TextLayer.Children.Remove(_editor);
        _editor = null;
        _editorSeg = null;
    }

    /// <summary>The text being written is drawn by its editor (not twice).</summary>
    private bool IsBeingWritten(Segment s) => _editorSeg == s && _editor != null;

    // ------------------------------------------------------------------ the Control bar's and the Character panel's fields
    private void OnFontPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_vm == null || sender is not ComboBox c || c.SelectedItem is not string f) return;
        _vm.TextFont = f;
        c.SelectedIndex = -1;
        c.Text = _vm.TextFont;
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
