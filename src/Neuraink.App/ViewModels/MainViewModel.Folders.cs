using System.IO;
using System.Windows;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// The Gallery's folders, real folders of the style folder kept in step both ways (see <see cref="LibraryFolders"/>): the
/// older layout moved into them once (asked whether the old SVG files go), what is done in Explorer found again when the
/// library is read, and a watch on the library so a folder brought back from the Recycle Bin shows by itself.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Before the library is read: the report brought back up (moved by hand), the older layout into folders, the moves made in Explorer.</summary>
    private void PrepareFolders()
    {
        try
        {
            LibraryFolders.LiftReports(Database.LibraryRoot);
            foreach (var st in Database.Styles())
            {
                var root = Path.Combine(Database.LibraryRoot, st);
                if (LibraryFolders.NeedsMigration(root))
                {
                    int svgs = LibraryFolders.CountSvgs(root);
                    bool drop = svgs > 0 && !Unattended && Views.ChoiceWindow.Ask(Loc.F("Folders.SvgAsk", svgs.ToString("N0")),
                        [Loc.T("Folders.SvgDelete"), Loc.T("Folders.SvgKeep")], accent: 0, cancel: 1) == 0;
                    _suppressWatch = DateTime.Now.AddSeconds(30);
                    int n = LibraryFolders.Migrate(root, drop);
                    _migratedText = Loc.F("Folders.Migrated", n.ToString("N0"), StyleDisplay(st));
                }
                LibraryFolders.Sync(root);
            }
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
        Library.HideMissing = true;
    }

    private string? _migratedText;

    /// <summary>The screenshot test: no question is asked.</summary>
    public static bool Unattended { get; set; }

    /// <summary>Shown once after the library moved into its folders.</summary>
    public string? TakeMigratedText() { var t = _migratedText; _migratedText = null; return t; }

    // ---- the library watched: what changes on the disk (Explorer, the Recycle Bin) shows in the program by itself
    private FileSystemWatcher? _watcher;
    private string _watched = "";
    private System.Windows.Threading.DispatcherTimer? _watchTimer;
    private DateTime _suppressWatch = DateTime.MinValue;

    /// <summary>The program's own moves (a short quiet time: the watcher does not answer them).</summary>
    public void QuietWatch(double seconds = 2) => _suppressWatch = DateTime.Now.AddSeconds(seconds);

    private void WatchLibrary()
    {
        var root = Library.Found ? Library.Folder : "";
        if (root == _watched) return;
        _watched = root;
        try { _watcher?.Dispose(); } catch { }
        _watcher = null;
        if (root.Length == 0 || !Directory.Exists(root)) return;
        try
        {
            _watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            };
            FileSystemEventHandler on = (_, e) => Changed(e.FullPath);
            _watcher.Created += on;
            _watcher.Deleted += on;
            _watcher.Renamed += (_, e) => Changed(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }
        catch { _watcher = null; }
    }

    private void Changed(string path)
    {
        var name = Path.GetFileName(path);
        if (name.StartsWith("report.", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (DateTime.Now < _suppressWatch) return;
            _watchTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(900), System.Windows.Threading.DispatcherPriority.Background,
                (_, _) => { _watchTimer!.Stop(); if (DateTime.Now >= _suppressWatch) RefreshLibrary(); }, Application.Current.Dispatcher);
            _watchTimer.Stop();
            _watchTimer.Start();
        });
    }

    // ---- the folders, from the Gallery
    /// <summary>The style folder shown (Library\diwani).</summary>
    public string StyleRoot => Library.Found ? Library.Folder : Database.LibraryFolder(Settings.Style);

    public string? NewFolder(string dir)
    {
        try
        {
            QuietWatch();
            var made = LibraryFolders.CreateFolder(StyleRoot, dir, Loc.T("Folders.NewName"));
            QuietWatch();
            return made;
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return null; }
    }

    public string? RenameFolder(string dir, string name)
    {
        try
        {
            QuietWatch();
            var to = LibraryFolders.RenameFolder(StyleRoot, dir, name);
            if (to == null) { Dialogs.Error(Loc.F("Folders.Taken", name)); return null; }
            RefreshLibrary();
            QuietWatch();
            return to;
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return null; }
    }

    /// <summary>A folder (with everything in it) to the Recycle Bin; brought back from there, it shows again by itself.</summary>
    public bool DeleteFolder(string dir)
    {
        var full = LibraryFolders.Full(StyleRoot, dir);
        int n = LibraryFolders.CountIn(Library.Items, dir);
        if (!Dialogs.Confirm(Loc.F("Folders.DeleteAsk", Path.GetFileName(dir), n.ToString("N0")))) return false;
        try
        {
            QuietWatch();
            Annotate.Forget(Library.Items.Where(i => i.Dir == dir || i.Dir.StartsWith(dir + "/", StringComparison.Ordinal)).Select(i => i.Id).ToList());
            RecycleBin.Send([full]);
            RefreshLibrary();
            QuietWatch();
            return true;
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return false; }
    }

    public bool MoveFolder(string dir, string targetDir)
    {
        try
        {
            QuietWatch();
            var to = LibraryFolders.MoveFolder(StyleRoot, dir, targetDir);
            RefreshLibrary();
            QuietWatch();
            return to != null;
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return false; }
    }

    /// <summary>Designs dragged onto a folder (or cut and pasted into it).</summary>
    public int MoveDesigns(IReadOnlyCollection<int> ids, string targetDir)
    {
        if (ids.Count == 0) return 0;
        try
        {
            QuietWatch();
            int n = LibraryFolders.MoveDesigns(StyleRoot, ids, targetDir);
            RefreshLibrary();
            QuietWatch();
            return n;
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return 0; }
    }

    public void ShowInExplorer(string dir)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"\"{LibraryFolders.Full(StyleRoot, dir)}\""); } catch { }
    }
}
