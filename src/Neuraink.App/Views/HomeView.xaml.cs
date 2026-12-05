using System.Windows;
using System.Windows.Controls;
using Neuraink.App.ViewModels;

namespace Neuraink.App.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as HomeViewModel)?.Refresh();
    }

    private HomeViewModel? Vm => DataContext as HomeViewModel;

    /// <summary>Sort: the menu opens under its button (Recent / Name / Size / Kind, then All / Design Mode / Knowledge Studio).</summary>
    private void OnSortMenu(object sender, RoutedEventArgs e)
    {
        SortMenu.PlacementTarget = SortButton;
        SortMenu.DataContext = DataContext;
        SortMenu.IsOpen = true;
    }

    private void OnWorkClick(object sender, RoutedEventArgs e) => Vm?.OpenCommand.Execute((sender as FrameworkElement)?.Tag as HomeWork);

    private static HomeWork? WorkOf(object sender) =>
        ((sender as MenuItem)?.Parent as ContextMenu)?.PlacementTarget is FrameworkElement fe ? fe.Tag as HomeWork : null;

    private void OnWorkOpen(object sender, RoutedEventArgs e) => Vm?.OpenCommand.Execute(WorkOf(sender));
    private void OnWorkReveal(object sender, RoutedEventArgs e) => Vm?.RevealCommand.Execute(WorkOf(sender));
    private void OnWorkForget(object sender, RoutedEventArgs e) => Vm?.ForgetCommand.Execute(WorkOf(sender));
}
