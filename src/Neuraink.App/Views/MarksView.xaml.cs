using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Neuraink.App.ViewModels;

namespace Neuraink.App.Views;

public partial class MarksView : UserControl
{
    public MarksView() => InitializeComponent();

    /// <summary>A double click on a shape opens its piece with the shape picked.</summary>
    private void OnTileDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount < 2 || (sender as FrameworkElement)?.DataContext is not MarkTile t || DataContext is not MarksViewModel vm) return;
        vm.OpenCommand.Execute(t);
        e.Handled = true;
    }
}
