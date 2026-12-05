using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;

namespace Neuraink.App.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();
        PreviewKeyDown += OnKey;
        Drop += OnDrop;
        DragOver += (_, e) => { if (e.Handled) return; e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        // back to the library (mouse back button, Alt + ←): the list where it was left
        Loaded += (_, _) =>
        {
            if (Vm is not { } vm || vm.ScrollOffset <= 0) { _restored = true; return; }
            Dispatcher.BeginInvoke(() => { TilesScroll.ScrollToVerticalOffset(vm.ScrollOffset); _restored = true; }, System.Windows.Threading.DispatcherPriority.Loaded);
        };
        Unloaded += (_, _) => _restored = false;
        TilesScroll.ScrollChanged += (_, e) => { if (_restored && Vm is { } vm) vm.ScrollOffset = TilesScroll.VerticalOffset; };
    }

    private bool _restored;

    private LibraryViewModel? Vm => DataContext as LibraryViewModel;
    private static LibraryTile? TileOf(object sender) => (sender as FrameworkElement)?.DataContext as LibraryTile;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Vm == null || Keyboard.FocusedElement is TextBox) return;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.Delete && Vm.HasSelection) { Vm.DeleteCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.Delete && FolderUnderMouse() is { } fd) { Vm.DeleteFolderCommand.Execute(fd); e.Handled = true; }
        else if (e.Key == Key.F2 && FolderUnderMouse() is { } fr) { Vm.RenameFolderCommand.Execute(fr); e.Handled = true; }
        else if (e.Key == Key.Escape && Vm.HasSelection) { Vm.ClearSelectionCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.N && ctrl && shift) { Vm.NewFolderCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.X && ctrl) e.Handled = Vm.CutSelected();
        else if (e.Key == Key.V && ctrl) e.Handled = Vm.PasteCut();
        else if (e.Key == Key.Back) e.Handled = Vm.Up();
    }

    /// <summary>The folder under the mouse (F2, Delete).</summary>
    private static FolderTile? FolderUnderMouse()
    {
        var d = Mouse.DirectlyOver as DependencyObject;
        while (d != null && !(d is FrameworkElement { DataContext: FolderTile })) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return (d as FrameworkElement)?.DataContext as FolderTile;
    }

    private void OnPasteMenu(object sender, RoutedEventArgs e) => Vm?.PasteCut();

    // ---- folders: a click opens; dragged onto another folder, it moves into it
    private Point? _folderDown;

    private void OnFolderDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FolderTile { IsEditing: false }) return;
        _folderDown = e.GetPosition(this);
    }

    private void OnFolderUp(object sender, MouseButtonEventArgs e)
    {
        if (_folderDown == null) return;
        _folderDown = null;
        if ((sender as FrameworkElement)?.DataContext is FolderTile { IsEditing: false } f) Vm?.OpenFolderCommand.Execute(f);
    }

    private void OnFolderMove(object sender, MouseEventArgs e)
    {
        if (_folderDown is not { } d || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - d).Length < 6) return;
        _folderDown = null;
        if ((sender as FrameworkElement)?.DataContext is not FolderTile f) return;
        try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject("neuraink-folder", f.Dir), DragDropEffects.Move); } catch { }
    }

    private static (List<int>? Ids, string? Folder) Dragged(DragEventArgs e) =>
        (e.Data.GetData("neuraink-designs") as List<int>, e.Data.GetData("neuraink-folder") as string);

    private void OnFolderDragOver(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FolderTile f) return;
        var (ids, folder) = Dragged(e);
        bool ok = ids is { Count: > 0 } || (folder != null && folder != f.Dir && !f.Dir.StartsWith(folder + "/", StringComparison.Ordinal));
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        f.IsDropTarget = ok;
        e.Handled = true;
    }

    private void OnFolderDragLeave(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderTile f) f.IsDropTarget = false;
    }

    private void OnFolderDrop(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FolderTile f || Vm == null) return;
        f.IsDropTarget = false;
        e.Handled = true;
        var (ids, folder) = Dragged(e);
        if (ids is { Count: > 0 }) Vm.DropDesigns(ids, f.Dir);
        else if (folder != null && folder != f.Dir) Vm.DropFolder(folder, f.Dir);
    }

    // ---- the path over the grid: designs and folders dropped on a part of it go up there
    private void OnCrumbDragOver(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CrumbItem c) return;
        var (ids, folder) = Dragged(e);
        bool ok = !c.IsLast && (ids is { Count: > 0 } || folder != null);
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        c.IsDropTarget = ok;
        e.Handled = true;
    }

    private void OnCrumbDragLeave(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CrumbItem c) c.IsDropTarget = false;
    }

    private void OnCrumbDrop(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CrumbItem c || Vm == null || c.IsLast) return;
        c.IsDropTarget = false;
        e.Handled = true;
        var (ids, folder) = Dragged(e);
        if (ids is { Count: > 0 }) Vm.DropDesigns(ids, c.Dir);
        else if (folder != null) Vm.DropFolder(folder, c.Dir);
    }

    // ---- a folder's name typed in its tile (new folder, Rename / F2)
    private void OnFolderNameShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox t && t.IsVisible) Dispatcher.BeginInvoke(() => { t.Focus(); t.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnFolderNameKey(object sender, KeyEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FolderTile f || Vm == null) return;
        if (e.Key == Key.Enter) { Vm.CommitFolderName(f, true); e.Handled = true; Focus(); }
        else if (e.Key == Key.Escape) { Vm.CommitFolderName(f, false); e.Handled = true; Focus(); }
    }

    private void OnFolderNameLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderTile f) Vm?.CommitFolderName(f, true);
    }

    // ---- designs dragged onto a folder (the ticked ones when the drag starts on a ticked one)
    private Point? _tileDown;
    private LibraryTile? _tileDownItem;

    private void OnTileDragStart(object sender, MouseButtonEventArgs e)
    {
        _tileDown = e.GetPosition(this);
        _tileDownItem = TileOf(sender);
    }

    private void OnTileDragMove(object sender, MouseEventArgs e)
    {
        if (_tileDown is not { } d || _tileDownItem is not { } t || Vm == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _tileDown = null; return; }
        if ((e.GetPosition(this) - d).Length < 8) return;
        _tileDown = null;
        var ids = Vm.DragIds(t);
        if (ids.Count == 0) return;
        try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject("neuraink-designs", ids), DragDropEffects.Move); } catch { }
        if (sender is UIElement u && u.IsMouseCaptured) u.ReleaseMouseCapture();
    }

    /// <summary>Pictures dropped from Explorer are added to the library.</summary>
    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (Vm == null || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        var pics = files.Where(PieceImporter.IsPicture).ToList();
        if (pics.Count > 0) await Vm.AddFiles(pics);
    }

    /// <summary>The middle button opens the piece in a new tab (like a browser).</summary>
    private void OnTileMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && TileOf(sender) is { } t) { Vm?.OpenNewTabCommand.Execute(t); e.Handled = true; }
    }

    private void OnMenuOpen(object sender, RoutedEventArgs e)
    {
        if (TileOf(sender) is { } t && MainViewModel.Current is { } m) m.OpenAnnotate(t.Item.Id);
    }

    /// <summary>Its .ai document in Illustrator (or the program .ai files open with).</summary>
    private void OnMenuOpenAi(object sender, RoutedEventArgs e)
    {
        if (TileOf(sender) is { } t && Vm?.AiOf(t) is { } ai) Neuraink.App.Services.Shell.Open(ai);
    }

    /// <summary>Its files in Explorer (the .ai picked when it has one).</summary>
    private void OnMenuReveal(object sender, RoutedEventArgs e)
    {
        if (TileOf(sender) is not { } t || Vm == null) return;
        var file = Vm.AiOf(t) ?? t.Item.PathOf(t.Item.Png);
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\""); } catch { }
    }

    private void OnMenuOpenNewTab(object sender, RoutedEventArgs e) { if (TileOf(sender) is { } t) Vm?.OpenNewTabCommand.Execute(t); }
    private void OnMenuSelect(object sender, RoutedEventArgs e) { if (TileOf(sender) is { } t) t.IsSelected = !t.IsSelected; }
    /// <summary>Move to › / Copy to ›: the style folders of Library\, then "New style folder…".</summary>
    private void OnStylesMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem parent || e.OriginalSource != parent || Vm == null || MainViewModel.Current is not { } m) return;
        var tile = TileOf(parent);
        bool copy = (parent.Tag as string) == "copy";
        parent.Items.Clear();
        foreach (var st in m.StyleFolders)
        {
            var it = new MenuItem { Header = MainViewModel.StyleDisplay(st), IsEnabled = copy || st != m.CurrentStyle || tile?.Item.IsArtboard == true };
            var folder = st;
            it.Click += (_, _) => Vm.MoveTo(tile, folder, copy);
            parent.Items.Add(it);
        }
        parent.Items.Add(new Separator());
        var add = new MenuItem { Header = Loc.T("Lib.NewStyleItem") };
        add.Click += (_, _) => Vm.MoveTo(tile, null, copy);
        parent.Items.Add(add);
    }

    private void OnMenuDelete(object sender, RoutedEventArgs e) { if (TileOf(sender) is { } t) Vm?.DeleteCommand.Execute(t); }
}
