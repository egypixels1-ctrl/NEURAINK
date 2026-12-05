using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>
/// The style of a piece written on an artboard, asked when it is saved the first time: a card for each style folder of the
/// library (its name, a piece of it, how many pieces), the one picked last ready; "New style…" makes another folder.
/// </summary>
public sealed class StylePickerWindow : Window
{
    private readonly StackPanel _cards = new() { Orientation = Orientation.Horizontal };
    private readonly List<(string Style, Border Card)> _all = [];
    private string? _picked;

    private StylePickerWindow(IReadOnlyList<string> styles, string? current)
    {
        Title = Loc.T("Style.Title");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FlowDirection = LanguageService.CurrentFlow;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");

        var root = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
        root.Children.Add(new TextBlock { Text = Loc.T("Style.Title"), FontSize = 19, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock { Text = Loc.T("Style.Sub"), FontSize = 12.5, Opacity = 0.7, Margin = new Thickness(0, 4, 0, 16), TextWrapping = TextWrapping.Wrap, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left });
        root.Children.Add(new ScrollViewer
        {
            Content = _cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxWidth = 660, Padding = new Thickness(0, 0, 0, 10),
        });
        foreach (var st in styles) AddCard(st);
        AddNewCard();
        Pick(styles.Contains(current ?? "") ? current : styles.FirstOrDefault());

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = Loc.T("Style.Save"), MinWidth = 110, Padding = new Thickness(14, 7, 14, 7), IsDefault = true };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => { if (_picked != null) DialogResult = true; };
        row.Children.Add(ok);
        row.Children.Add(new Button { Content = Loc.T("Common.Cancel"), MinWidth = 100, Padding = new Thickness(14, 7, 14, 7), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) });
        root.Children.Add(row);
        Content = root;
        Loaded += (_, _) => AccentService.Apply(ThemeService.Accent, ThemeService.IsLight);
    }

    private Border Card(UIElement content)
    {
        var card = new Border
        {
            Width = 150, Height = 178, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 12, 0), Padding = new Thickness(8),
            BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = content,
        };
        card.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return card;
    }

    private void AddCard(string style)
    {
        var lib = MainViewModel.Current?.Database is { Exists: true } db ? new Library(Path.Combine(db.LibraryRoot, style)) : null;
        var sample = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
        RenderOptions.SetBitmapScalingMode(sample, BitmapScalingMode.HighQuality);
        var paper = new Border { Height = 112, CornerRadius = new CornerRadius(8), Background = Brushes.White, Child = sample };
        var stack = new StackPanel();
        stack.Children.Add(paper);
        stack.Children.Add(new TextBlock { Text = MainViewModel.StyleDisplay(style), FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 8, 2, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(new TextBlock { Text = Loc.F("Style.Count", (lib?.Designs.Count ?? 0).ToString("N0")), FontSize = 11.5, Opacity = 0.65, Margin = new Thickness(2, 1, 2, 0) });
        var card = Card(stack);
        card.MouseLeftButtonDown += (_, e) => { Pick(style); if (e.ClickCount >= 2 && _picked != null) DialogResult = true; };
        _cards.Children.Add(card);
        _all.Add((style, card));
        // a piece of the style, as its picture (the shortest name: a clear word)
        var path = lib?.Items.Where(i => !i.IsAi).OrderBy(i => i.Text.Length).Select(i => i.PathOf(i.Png)).FirstOrDefault(File.Exists);
        if (path != null)
            _ = Task.Run(() =>
            {
                var img = Images.Load(path, 260);
                if (img != null) Dispatcher.BeginInvoke(() => sample.Source = img);
            });
    }

    private void AddNewCard()
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock { Text = "+", FontSize = 34, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.75 });
        stack.Children.Add(new TextBlock { Text = Loc.T("Lib.NewStyleItem"), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
        var card = Card(new Grid { Children = { stack } });
        card.MouseLeftButtonDown += (_, _) =>
        {
            if (MainViewModel.Current?.NewStyleFolder() is not { } made) return;
            _cards.Children.Remove(card);
            AddCard(made);
            _cards.Children.Add(card);
            Pick(made);
        };
        _cards.Children.Add(card);
    }

    private void Pick(string? style)
    {
        _picked = style;
        foreach (var (st, card) in _all)
        {
            bool on = st == style;
            card.BorderThickness = new Thickness(on ? 2.5 : 1.5);
            if (on) card.SetResourceReference(Border.BorderBrushProperty, "BrandBrush");
            else card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        }
    }

    /// <summary>The style folder picked; null when cancelled.</summary>
    public static string? Ask(IReadOnlyList<string> styles, string? current)
    {
        var w = new StylePickerWindow(styles, current);
        if (Application.Current?.MainWindow is { IsLoaded: true } owner) w.Owner = owner;
        return w.ShowDialog() == true ? w._picked : null;
    }
}
