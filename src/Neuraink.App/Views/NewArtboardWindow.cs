using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>New Artboard: the text to write (its letters guide the work) and the size of the white page.</summary>
public sealed class NewArtboardWindow : Window
{
    private readonly TextBox _text = new() { FontSize = 18, Padding = new Thickness(8, 5, 8, 5), FlowDirection = FlowDirection.RightToLeft };
    private readonly TextBox _w = new() { Text = "2000", Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBox _h = new() { Text = "2000", Padding = new Thickness(6, 4, 6, 4), FlowDirection = FlowDirection.LeftToRight };

    public string ResultText => _text.Text.Trim();
    /// <summary>The reference picture chosen in the window (placed on the new artboard).</summary>
    public string? ResultPicture { get; private set; }
    private readonly TextBlock _picName = new() { FontSize = 11.5, Opacity = 0.8, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    private readonly TextBlock _picHint = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };

    /// <summary>The Arabic name in a picture's file name ("05151_محمد.png" → "محمد"); "" when it has none.</summary>
    public static string ArabicName(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var only = new string(name.Select(ch => ch is >= '\u0600' and <= '\u06FF' && !char.IsDigit(ch) || ch is >= '\u0750' and <= '\u077F' || ch == ' ' ? ch : ' ').ToArray());
        only = string.Join(" ", only.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return Arabic.Letters(only).Count > 0 ? only : "";
    }
    public int ResultW => int.TryParse(_w.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, 200, 8000) : 2000;
    public int ResultH => int.TryParse(_h.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, 200, 8000) : 2000;

    public NewArtboardWindow()
    {
        Title = Loc.T("Board.New");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FlowDirection = LanguageService.CurrentFlow;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");

        var root = new StackPanel { Margin = new Thickness(20), Width = 340 };
        // "Text to write" and, on its row, the reference picture button: a picture with an Arabic name makes the artboard at once
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var pick = new Button { Padding = new Thickness(7, 3, 7, 3), ToolTip = Loc.T("Board.AddReference"), Focusable = false };
        pick.Content = new TextBlock { Text = "\uE91B", FontSize = 14, FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FlowDirection = FlowDirection.LeftToRight };
        pick.Click += (_, _) => PickPicture();
        DockPanel.SetDock(pick, Dock.Right);
        head.Children.Add(pick);
        DockPanel.SetDock(_picName, Dock.Right);
        head.Children.Add(_picName);
        head.Children.Add(new TextBlock { Text = Loc.T("Board.Text"), VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(head);
        root.Children.Add(_text);
        _picHint.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        root.Children.Add(_picHint);
        root.Children.Add(new TextBlock { Text = Loc.T("Board.TextHint"), FontSize = 11.5, Opacity = 0.7, Margin = new Thickness(0, 4, 0, 14), TextWrapping = TextWrapping.Wrap });

        root.Children.Add(new TextBlock { Text = Loc.T("Board.Size"), Margin = new Thickness(0, 0, 0, 4) });
        var size = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
        _w.Width = 90; _h.Width = 90;
        size.Children.Add(_w);
        size.Children.Add(new TextBlock { Text = "×", Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        size.Children.Add(_h);
        size.Children.Add(new TextBlock { Text = "px", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 });
        root.Children.Add(size);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var ok = new Button { Content = Loc.T("Board.Create"), MinWidth = 110, Padding = new Thickness(0, 7, 0, 7), IsDefault = true };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) =>
        {
            if (Arabic.Letters(ResultText).Count == 0) { _text.Focus(); return; }
            DialogResult = true;
        };
        var cancel = new Button { Content = Loc.T("Common.Cancel"), MinWidth = 96, Padding = new Thickness(0, 7, 0, 7), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => { AccentService.Apply(ThemeService.Accent, ThemeService.IsLight); _text.Focus(); };
    }

    private void PickPicture()
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Filter = Loc.T("Board.Pictures") + "|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (d.ShowDialog(this) != true) return;
        UsePicture(d.FileName);
    }

    /// <summary>A picture chosen: an Arabic name makes the artboard at once; otherwise the name is asked (the picture kept).</summary>
    private void UsePicture(string file)
    {
        ResultPicture = file;
        _picName.Text = Path.GetFileName(file);
        var name = ArabicName(file);
        if (name.Length > 0) { _text.Text = name; DialogResult = true; return; }
        _picHint.Text = Loc.T("Board.NameNotArabic");
        _picHint.Visibility = Visibility.Visible;
        _text.Focus();
    }

    public static (string Text, int W, int H, string? Picture)? Ask() => Ask(null);

    /// <summary>The window (with a picture already chosen, e.g. File ▸ Open of a picture whose name is not Arabic).</summary>
    public static (string Text, int W, int H, string? Picture)? Ask(string? picture)
    {
        var w = new NewArtboardWindow();
        if (Application.Current?.MainWindow is { IsLoaded: true } owner) w.Owner = owner;
        if (picture != null) w.Loaded += (_, _) => w.UsePicture(picture);
        return w.ShowDialog() == true ? (w.ResultText, w.ResultW, w.ResultH, w.ResultPicture) : null;
    }
}
