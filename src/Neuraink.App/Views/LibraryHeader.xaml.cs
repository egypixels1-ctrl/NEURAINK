using System.Windows;
using System.Windows.Controls;

namespace Neuraink.App.Views;

/// <summary>
/// The header of the Library's pages (Gallery, Letter Library, Tashkeel, Ornaments): the same place for the title, the pages'
/// bar, the style and the search box on each of them, so only what is under it changes.
/// </summary>
public partial class LibraryHeader : UserControl
{
    public LibraryHeader() => InitializeComponent();

    /// <summary>The page's buttons beside the style (Add designs, Rebuild …).</summary>
    public object? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }
    public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register(nameof(Actions), typeof(object), typeof(LibraryHeader));

    /// <summary>The page's controls beside the search box (filters, sort …).</summary>
    public object? Tools { get => GetValue(ToolsProperty); set => SetValue(ToolsProperty, value); }
    public static readonly DependencyProperty ToolsProperty = DependencyProperty.Register(nameof(Tools), typeof(object), typeof(LibraryHeader));

    /// <summary>What the search box asks for (by name or phrase, by letter …).</summary>
    public string SearchHint { get => (string)GetValue(SearchHintProperty); set => SetValue(SearchHintProperty, value); }
    public static readonly DependencyProperty SearchHintProperty = DependencyProperty.Register(nameof(SearchHint), typeof(string), typeof(LibraryHeader), new PropertyMetadata(""));

    private static ViewModels.MainViewModel? Main => ViewModels.MainViewModel.Current;

    private void OnAddStyle(object sender, RoutedEventArgs e) => Main?.AddStyle();

    private void OnRenameStyle(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ViewModels.StyleOption o) { StyleBox.IsDropDownOpen = false; Main?.RenameStyle(o.Folder); }
    }

    private void OnDeleteStyle(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ViewModels.StyleOption o) { StyleBox.IsDropDownOpen = false; Main?.DeleteStyle(o.Folder); }
    }
}
