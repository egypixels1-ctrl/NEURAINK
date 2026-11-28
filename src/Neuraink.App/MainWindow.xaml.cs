using System.Windows;

namespace Neuraink.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // small screens: the window never opens larger than the work area
        var area = SystemParameters.WorkArea;
        if (Width > area.Width || Height > area.Height)
        {
            Width = Math.Min(Width, area.Width);
            Height = Math.Min(Height, area.Height);
            MinWidth = Math.Min(MinWidth, area.Width);
            MinHeight = Math.Min(MinHeight, area.Height);
            WindowState = WindowState.Maximized;
        }
        // unsaved tabs of Letter Segmentation: save them, leave them, or stay
        Closing += (_, e) => { if (DataContext is ViewModels.MainViewModel vm && !vm.ConfirmClose()) e.Cancel = true; };
        // the mouse's back / forward buttons and Alt + ← / →: the pages seen before, like Windows (each page as it was left)
        PreviewMouseDown += (_, e) =>
        {
            if (DataContext is not ViewModels.MainViewModel vm) return;
            if (e.ChangedButton == System.Windows.Input.MouseButton.XButton1 && vm.GoBack()) e.Handled = true;
            else if (e.ChangedButton == System.Windows.Input.MouseButton.XButton2 && vm.GoForward()) e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (DataContext is not ViewModels.MainViewModel vm) return;
            var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            bool alt = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0;
            if ((alt && key == System.Windows.Input.Key.Left || key == System.Windows.Input.Key.BrowserBack) && vm.GoBack()) e.Handled = true;
            else if ((alt && key == System.Windows.Input.Key.Right || key == System.Windows.Input.Key.BrowserForward) && vm.GoForward()) e.Handled = true;
        };
    }
}
