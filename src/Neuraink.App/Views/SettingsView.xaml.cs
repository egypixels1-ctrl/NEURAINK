using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Neuraink.App.ViewModels;

namespace Neuraink.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    /// <summary>A tool's key clicked: it waits for the new key.</summary>
    private void OnToolKeyClick(object sender, RoutedEventArgs e)
    {
        if (Vm == null || (sender as FrameworkElement)?.DataContext is not ToolKeyRow row) return;
        foreach (var r in Vm.ToolKeyRows) r.IsCapturing = r == row;
        (sender as Button)?.Focus();
    }

    private void OnToolKeyPress(object sender, KeyEventArgs e)
    {
        if (Vm == null || (sender as FrameworkElement)?.DataContext is not ToolKeyRow { IsCapturing: true } row) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        if (key == Key.Escape) { row.IsCapturing = false; return; }
        if (key is Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl) return;   // waits for the key itself
        if (Vm.AssignToolKey(row, key, Keyboard.Modifiers)) Keyboard.ClearFocus();
    }

    private void OnToolKeyLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ToolKeyRow row) row.IsCapturing = false;
    }
}
