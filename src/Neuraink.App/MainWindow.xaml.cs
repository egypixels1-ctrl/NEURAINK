using System.Windows;
using System.Windows.Input;
using Neuraink.App.Services;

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
        // the program's own top bar: a maximized window keeps its edges on the screen, the button shows restore
        StateChanged += (_, _) => UpdateWindowState();
        Loaded += (_, _) => UpdateWindowState();
        Closing += (_, e) => { if (DataContext is ViewModels.MainViewModel vm && !vm.ConfirmClose()) e.Cancel = true; };
        // the mouse's back / forward buttons and Alt + ← / →: the pages seen before, like Windows (each page as it was left)
        PreviewMouseDown += (_, e) =>
        {
            if (DataContext is not ViewModels.MainViewModel vm) return;
            // in the Gallery, back goes up a folder first (like Explorer)
            if (e.ChangedButton == System.Windows.Input.MouseButton.XButton1 && (vm.CurrentPage == vm.LibraryPage && vm.LibraryPage.Up() || vm.GoBack())) e.Handled = true;
            else if (e.ChangedButton == System.Windows.Input.MouseButton.XButton2 && vm.GoForward()) e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (DataContext is not ViewModels.MainViewModel vm) return;
            var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            bool alt = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0;
            // File menu shortcuts (like Illustrator); Ctrl+S and Ctrl+W stay with the studio
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (ctrl && !alt)
            {
                if (key == Key.N && !shift) { vm.FileNewCommand.Execute(null); e.Handled = true; return; }
                if (key == Key.O && !shift) { vm.FileOpenCommand.Execute(null); e.Handled = true; return; }
                if (key == Key.S && shift) { vm.FileSaveAsCommand.Execute(null); e.Handled = true; return; }
                if (key == Key.P && shift) { vm.FilePlaceCommand.Execute(null); e.Handled = true; return; }
                // Ctrl+E: Export — Windows' save window, the format picked in it (PNG, SVG, PDF)
                if (key == Key.E && !shift && Keyboard.FocusedElement is not System.Windows.Controls.TextBox) { vm.FileExportCommand.Execute(null); e.Handled = true; return; }
            }
            if ((alt && key == System.Windows.Input.Key.Left || key == System.Windows.Input.Key.BrowserBack) && (vm.CurrentPage == vm.LibraryPage && vm.LibraryPage.Up() || vm.GoBack())) e.Handled = true;
            else if ((alt && key == System.Windows.Input.Key.Right || key == System.Windows.Input.Key.BrowserForward) && vm.GoForward()) e.Handled = true;
        };
    }

    private void UpdateWindowState()
    {
        bool max = WindowState == WindowState.Maximized;
        var t = SystemParameters.WindowResizeBorderThickness;
        Root.Margin = max ? new Thickness(t.Left + 4, t.Top + 4, t.Right + 4, t.Bottom + 4) : new Thickness(0);
        MaxGlyph.Text = max ? "\uE923" : "\uE922";
        MaxButton.ToolTip = Loc.T(max ? "Win.Restore" : "Win.Maximize");
    }

    private void OnFileMenu(object sender, RoutedEventArgs e)
    {
        FileMenu.PlacementTarget = FileButton;
        FileMenu.IsOpen = true;
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
