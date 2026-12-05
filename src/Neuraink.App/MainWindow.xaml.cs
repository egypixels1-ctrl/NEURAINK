using System.Windows;
using System.Windows.Input;
using Neuraink.App.Services;

namespace Neuraink.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // the work bar fills smoothly to where the job is
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.MainViewModel vm)
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ViewModels.MainViewModel.WorkProgress))
                        WorkScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
                            new System.Windows.Media.Animation.DoubleAnimation(vm.WorkProgress, TimeSpan.FromMilliseconds(vm.WorkProgress <= 0 ? 0 : 180)) { EasingFunction = new System.Windows.Media.Animation.QuadraticEase() });
                };
        };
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
        // View: a word of the bar like the pages; its menu opens under it
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ViewModels.MainViewModel old) old.MenuRequested -= OpenBarMenu;
            if (e.NewValue is ViewModels.MainViewModel vm) vm.MenuRequested += OpenBarMenu;
        };
        StateChanged += (_, _) => UpdateWindowState();
        Loaded += (_, _) => UpdateWindowState();
        Closing += (_, e) =>
        {
            if (DataContext is not ViewModels.MainViewModel vm) return;
            if (!vm.ConfirmClose()) { e.Cancel = true; return; }
            if (!ViewModels.MainViewModel.Unattended) SavePlacement(vm);
        };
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
                // Ctrl+Q: quit (unsaved work is asked about first, like the window's ×)
                if (key == Key.Q && !shift) { e.Handled = true; Close(); return; }
                if (key == Key.O && !shift) { vm.FileOpenCommand.Execute(null); e.Handled = true; return; }
                if (key == Key.S && shift) { vm.FileSaveAsCommand.Execute(null); e.Handled = true; return; }
                if (key == Key.P && shift) { vm.FilePlaceCommand.Execute(null); e.Handled = true; return; }
                // Ctrl+E: Export — Windows' save window, the format picked in it (PNG, SVG, PDF)
                if (key == Key.E && !shift && Keyboard.FocusedElement is not System.Windows.Controls.TextBox && Keyboard.FocusedElement is not Views.TextEditorSurface) { vm.FileExportCommand.Execute(null); e.Handled = true; return; }
            }
            if ((alt && key == System.Windows.Input.Key.Left || key == System.Windows.Input.Key.BrowserBack) && (vm.CurrentPage == vm.LibraryPage && vm.LibraryPage.Up() || vm.GoBack())) e.Handled = true;
            else if ((alt && key == System.Windows.Input.Key.Right || key == System.Windows.Input.Key.BrowserForward) && vm.GoForward()) e.Handled = true;
        };
    }

    /// <summary>
    /// The window opens as it was closed: maximized, or at its place and size (kept inside a screen that is there — a screen
    /// taken away or a smaller resolution brings it back where it can be seen).
    /// </summary>
    public void RestorePlacement(Neuraink.Core.AppSettings st)
    {
        if (st.WindowWidth >= 200 && st.WindowHeight >= 200)
        {
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
            double w = Math.Min(st.WindowWidth, vw), h = Math.Min(st.WindowHeight, vh);
            double l = st.WindowLeft, t = st.WindowTop;
            // at least its top bar on a screen
            if (l + w < vl + 80 || l > vl + vw - 80 || t < vt || t > vt + vh - 60)
            {
                var a = SystemParameters.WorkArea;
                w = Math.Min(w, a.Width); h = Math.Min(h, a.Height);
                l = a.Left + (a.Width - w) / 2; t = a.Top + (a.Height - h) / 2;
            }
            WindowStartupLocation = WindowStartupLocation.Manual;
            MinWidth = Math.Min(MinWidth, w); MinHeight = Math.Min(MinHeight, h);
            Left = l; Top = t; Width = w; Height = h;
        }
        if (st.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void SavePlacement(ViewModels.MainViewModel vm)
    {
        var st = vm.Settings;
        // the size it comes back to from maximized (Windows keeps it), or minimized: the state before
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        st.WindowMaximized = WindowState == WindowState.Maximized || WindowState == WindowState.Minimized && _wasMaximized;
        if (!r.IsEmpty && r.Width >= 200 && r.Height >= 200) { st.WindowLeft = r.Left; st.WindowTop = r.Top; st.WindowWidth = r.Width; st.WindowHeight = r.Height; }
        vm.SaveSettings();
    }

    private bool _wasMaximized;

    private void UpdateWindowState()
    {
        bool max = WindowState == WindowState.Maximized;
        if (WindowState != WindowState.Minimized) _wasMaximized = max;
        var t = SystemParameters.WindowResizeBorderThickness;
        Root.Margin = max ? new Thickness(t.Left + 4, t.Top + 4, t.Right + 4, t.Bottom + 4) : new Thickness(0);
        MaxGlyph.Text = max ? "\uE923" : "\uE922";
        MaxButton.ToolTip = Loc.T(max ? "Win.Restore" : "Win.Maximize");
    }

    private void OpenBarMenu(ViewModels.NavItem n)
    {
        if (TryFindResource("ViewMenu") is not System.Windows.Controls.ContextMenu menu) return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = NavBar.ItemContainerGenerator.ContainerFromItem(n) as UIElement ?? NavBar;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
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
