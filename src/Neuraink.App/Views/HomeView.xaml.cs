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

    /// <summary>⋮ on a size: Edit size…, Back to its own size.</summary>
    private void OnPresetMore(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (Vm == null || sender is not FrameworkElement fe || fe.Tag is not HomePreset p) return;
        var menu = new ContextMenu { PlacementTarget = fe, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var edit = new MenuItem { Header = Services.Loc.T("Preset.Edit") };
        edit.Click += (_, _) => Vm.EditPreset(p);
        menu.Items.Add(edit);
        if (p.Changed)
        {
            var reset = new MenuItem { Header = Services.Loc.T("Preset.Reset") };
            reset.Click += (_, _) => Vm.ResetPreset(p);
            menu.Items.Add(reset);
        }
        menu.IsOpen = true;
    }

    private void OnWorkClick(object sender, RoutedEventArgs e) => Vm?.OpenCommand.Execute((sender as FrameworkElement)?.Tag as HomeWork);

    private static HomeWork? WorkOf(object sender) =>
        ((sender as MenuItem)?.Parent as ContextMenu)?.PlacementTarget is FrameworkElement fe ? fe.Tag as HomeWork : null;

    private void OnWorkOpen(object sender, RoutedEventArgs e) => Vm?.OpenCommand.Execute(WorkOf(sender));
    private void OnWorkReveal(object sender, RoutedEventArgs e) => Vm?.RevealCommand.Execute(WorkOf(sender));
    private void OnWorkForget(object sender, RoutedEventArgs e) => Vm?.ForgetCommand.Execute(WorkOf(sender));
}
