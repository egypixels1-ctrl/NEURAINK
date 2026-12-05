using System.Collections.ObjectModel;
using Neuraink.App.Services;
using Neuraink.Core;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Neuraink.App.ViewModels;

public sealed partial class NavItem : ObservableObject
{
    public required string Key { get; init; }       // localization key
    public required string Glyph { get; init; }     // Segoe Fluent Icons glyph
    /// <summary>A drawn icon instead of the glyph (a resource key, e.g. BrainGeometry).</summary>
    public string? IconKey { get; init; }
    public System.Windows.Media.Geometry? Icon => IconKey != null ? Application.Current?.TryFindResource(IconKey) as System.Windows.Media.Geometry : null;
    public bool HasIcon => IconKey != null;
    public required Func<object?> Page { get; init; }
    /// <summary>Planned page: shown with a "Soon" badge, not selectable.</summary>
    public bool IsSoon { get; init; }
    /// <summary>A menu of the bar (View) instead of a page: a click opens it.</summary>
    public bool IsMenu { get; init; }
    /// <summary>Not in the bar (Home: opened from its own icon by the logo).</summary>
    public bool IsHidden { get; init; }
    public bool IsEnabled => !IsSoon;
    /// <summary>The first row (Dashboard) carries the arrow that folds the menu.</summary>
    public bool IsFirst { get; init; }
    public string Title => Loc.T(Key);
    public void Refresh() => OnPropertyChanged(nameof(Title));
    [ObservableProperty] private string _count = "";
    /// <summary>The page shown (its name in the top bar is underlined).</summary>
    [ObservableProperty] private bool _isSelected;
}

/// <summary>A page of the Library's own bar (Pieces · Letter Library · Tashkeel · Ornaments).</summary>
public sealed partial class SectionItem : ObservableObject
{
    public required string Key { get; init; }
    public required string TitleKey { get; init; }
    public string Title => Loc.T(TitleKey);
    public void Refresh() => OnPropertyChanged(nameof(Title));
    [ObservableProperty] private bool _isSelected;
}

/// <summary>A document of File ▸ Open Recent.</summary>
public sealed record RecentFile(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

public sealed partial class MainViewModel : ObservableObject
{
    public static MainViewModel? Current { get; private set; }

    public AppSettings Settings { get; }
    public NeurainkDatabase Database { get; private set; } = null!;
    public Library Library { get; private set; } = null!;
    public AnnotationStore Annotations { get; private set; } = null!;
    public LetterLibrary Letters { get; private set; } = null!;
    public ArtboardStore Artboards { get; private set; } = null!;

    /// <summary>A piece by id: from the library, or an artboard (ids from 900001).</summary>
    public LibraryItem? GetItem(int id)
    {
        if (id >= ArtboardStore.FirstId) return Artboards.Get(id) is { } a ? Artboards.ToItem(a) : null;
        if (Library.Get(id) is { } here) return here;
        // a piece of another style folder (a tab opened before switching styles, a segmentation …)
        foreach (var lib in OtherLibraries) if (lib.Get(id) is { } other) return other;
        return null;
    }

    private List<Library>? _others;
    private List<Library> OtherLibraries => _others ??= Database.Exists
        ? Database.Styles().Select(st => Path.Combine(Database.LibraryRoot, st))
            .Where(f => !string.Equals(f, Library.Folder, StringComparison.OrdinalIgnoreCase)).Select(f => new Library(f)).ToList()
        : [];

    /// <summary>Full path of a piece's file (library paths are relative; artboard paths are already full).</summary>
    public string FullPath(string path) => Library.FullPath(path);
    public string FullPath(LibraryItem item, string path) => item.PathOf(path);

    /// <summary>
    /// A new white artboard to write on directly: its picture is a white page of the chosen size; its letters are
    /// handwritten training data (origin "artboard").
    /// </summary>
    public LibraryItem? NewArtboard(string text, int width, int height, bool design = false, string? background = null)
    {
        if (!Database.Exists) { Dialogs.Error(Loc.T("Db.NotSet")); return null; }
        var a = new Artboard { Id = Artboards.NextId(), Text = text.Trim(), Width = width, Height = height, Design = design, Background = design ? background ?? "white" : null };
        Directory.CreateDirectory(Artboards.Folder);
        if (design) Services.PaperWriter.PagePng(Artboards.PngPath(a.Id), width, height, a.Background);
        else Services.PaperWriter.WhitePng(Artboards.PngPath(a.Id), width, height);
        Artboards.Save(a);
        LibraryPage.Reload();
        return Artboards.ToItem(a);
    }

    /// <summary>A copy of an artboard (its drawings and pictures), named "… copy".</summary>
    public LibraryItem? DuplicateArtboard(int id)
    {
        if (Artboards.Get(id) is not { } a) return null;
        if (NewArtboard(a.Text, a.Width, a.Height, a.Design, a.Background) is not { } item || Artboards.Get(item.Id) is not { } b) return null;
        b.Pictures = a.Pictures.Select(p => p.Copy()).ToList();
        b.RefOpacity = a.RefOpacity;
        b.Frames = a.Frames?.Select(f => f.Copy()).ToList();
        Artboards.Save(b);
        if (Annotations.Load(id) is { } ann)
        {
            var copy = System.Text.Json.JsonSerializer.Deserialize<Annotation>(System.Text.Json.JsonSerializer.Serialize(ann))!;
            copy.Id = item.Id;
            Annotations.Save(copy);
        }
        LibraryPage.Reload();
        return item;
    }

    /// <summary>An artboard deleted: its page, data and drawings go to the Recycle Bin (its letters leave the letter library).</summary>
    public void DeleteArtboard(int id)
    {
        var files = new List<string> { Artboards.JsonPath(id), Artboards.PngPath(id) }.Where(File.Exists).ToList();
        try { if (files.Count > 0) Services.RecycleBin.Send(files); } catch { }
        try { Annotations.Delete(id); } catch { }
        try { Letters.RemoveSource(id); } catch { }
        LibraryPage.Reload();
        Dashboard.Refresh();
    }

    public DashboardViewModel Dashboard { get; }
    public LibraryViewModel LibraryPage { get; }
    /// <summary>The Home screen (like Illustrator's): new file, open, the sizes to start fast, the recent works.</summary>
    public HomeViewModel Home { get; }
    public AnnotateViewModel Annotate { get; }
    /// <summary>Design Mode: the same studio for one's own documents (File ▸ New Document), apart from the training.</summary>
    public AnnotateViewModel Design { get; }
    /// <summary>The studio shown (Knowledge Studio, or Design Mode); Knowledge Studio when neither is.</summary>
    public AnnotateViewModel Studio => CurrentPage == Design ? Design : Annotate;
    public LettersViewModel LettersPage { get; }
    public MarksViewModel TashkeelPage { get; }
    public MarksViewModel OrnamentsPage { get; }
    public SettingsViewModel SettingsPage { get; }

    public ObservableCollection<NavItem> Nav { get; } = [];

    /// <summary>The main menu folded to its icons (the names show as tooltips); remembered.</summary>
    public bool NavCollapsed
    {
        get => Settings.NavCollapsed;
        set { Settings.NavCollapsed = value; OnPropertyChanged(); SaveSettings(); }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand] private void ToggleNav() => NavCollapsed = !NavCollapsed;
    [ObservableProperty] private NavItem? _selectedNav;
    [ObservableProperty] private object? _currentPage;

    public string VersionText
    {
        get
        {
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            return $"v{v?.Major}.{v?.Minor}.{v?.Build}";
        }
    }

    public MainViewModel(AppSettings settings)
    {
        Current = this;
        Settings = settings;
        LoadData();
        Dashboard = new DashboardViewModel(this);
        Home = new HomeViewModel(this);
        LibraryPage = new LibraryViewModel(this);
        Annotate = new AnnotateViewModel(this);
        Design = new AnnotateViewModel(this, design: true);
        LettersPage = new LettersViewModel(this);
        TashkeelPage = new MarksViewModel(this, "diacritic");
        OrnamentsPage = new MarksViewModel(this, "ornament");
        SettingsPage = new SettingsViewModel(this);

        // the top bar: Home is its icon by the logo; the Dashboard is the first page of the Library now (left of the Gallery)
        Nav.Add(new NavItem { Key = "Nav.Home", Glyph = "\uE80F", Page = () => Home, IsFirst = true, IsHidden = true });
        Nav.Add(new NavItem { Key = "Nav.Design", Glyph = "\uE790", Page = () => Design });
        Nav.Add(new NavItem { Key = "Nav.Annotate", Glyph = "\uE70F", IconKey = "BrainGeometry", Page = () => Annotate });
        Nav.Add(new NavItem { Key = "Nav.Library", Glyph = "\uE8F1", Page = SectionPage });
        Nav.Add(new NavItem { Key = "Nav.Compose", Glyph = "\uE945", Page = () => null, IsSoon = true });
        Nav.Add(new NavItem { Key = "Nav.Train", Glyph = "\uE99A", Page = () => null, IsSoon = true });
        Nav.Add(new NavItem { Key = "Menu.View", Glyph = "\uE890", Page = () => null, IsMenu = true });
        Nav.Add(new NavItem { Key = "Nav.Settings", Glyph = "\uE713", Page = () => SettingsPage });
        foreach (var (key, title) in new[] { ("dashboard", "Nav.Dashboard"), ("pieces", "LibTab.Pieces"), ("letters", "Nav.Letters"), ("tashkeel", "LibTab.Tashkeel"), ("ornaments", "LibTab.Ornaments") })
            LibrarySections.Add(new SectionItem { Key = key, TitleKey = title, IsSelected = key == "pieces" });

        LanguageService.Changed += () => { foreach (var n in Nav) n.Refresh(); foreach (var x in LibrarySections) x.Refresh(); RefreshCounts(); };
        RefreshCounts();
        LoadRecent();
        // the program opens on Home, or (Settings) on the page shown when it was closed
        var last = Settings.StartPage == "last" ? Settings.LastPage : "";
        if (last.StartsWith("lib:")) ShowSection(last[4..]);
        else SelectedNav = Nav.FirstOrDefault(n => n.Key == last && !n.IsSoon && !n.IsMenu) ?? Nav[0];
    }

    /// <summary>(Re)opens the library, the annotations and the letter library from the paths in Settings.</summary>
    public void LoadData()
    {
        Database = new NeurainkDatabase(Settings.DatabasePath);
        // a database of an older version gets the folders added since (e.g. Artboards); nothing is replaced
        if (Database.Exists && !Database.IsComplete) try { Database.CreateMissing(); } catch { }
        // older layout: a style folder next to Library\ (e.g. diwani) moves into Library\
        if (Database.Exists) Database.MoveLegacyStyles();
        // the Gallery's folders: an older library moved into them once, then what was done in Explorer found again
        if (Database.Exists) PrepareFolders();
        _others = null;
        Artboards = new ArtboardStore(Database.IsSet ? Database.ArtboardsFolder : "");
        Library = new Library(Database.LibraryFolder(Settings.Style));
        WatchLibrary();
        Annotations = new AnnotationStore(Database.IsSet ? Database.AnnotationsFolder : "");
        Letters = new LetterLibrary(Database.IsSet ? Database.LettersFolder : "");
    }

    public void ReloadAll()
    {
        LoadData();
        RefreshCounts();
        LibraryPage.Reload();
        Dashboard.Refresh();
        LettersPage.Refresh();
        SettingsPage?.RefreshDatabase();
    }

    public void RefreshCounts()
    {
        foreach (var n in Nav)
            n.Count = n.Key switch
            {
                "Nav.Library" => Library.Designs.Count > 0 ? Library.Designs.Count.ToString("N0") : "",
                "Nav.Annotate" => Annotations.CountSegmented > 0 ? Annotations.CountSegmented.ToString("N0") : "",
                _ => "",
            };
    }

    // ---- page history, like Windows: the mouse's back / forward buttons and Alt + ← / → (the drawing is not undone)
    private readonly Stack<NavItem> _back = new(), _forward = new();
    private NavItem? _shownNav;
    private bool _historyMove;

    public bool GoBack()
    {
        if (_back.Count == 0) return false;
        if (_shownNav != null) _forward.Push(_shownNav);
        _historyMove = true;
        try { SelectedNav = _back.Pop(); } finally { _historyMove = false; }
        return true;
    }

    public bool GoForward()
    {
        if (_forward.Count == 0) return false;
        if (_shownNav != null) _back.Push(_shownNav);
        _historyMove = true;
        try { SelectedNav = _forward.Pop(); } finally { _historyMove = false; }
        return true;
    }

    partial void OnSelectedNavChanged(NavItem? value)
    {
        if (value == null) return;
        if (value.IsSoon) return;
        if (!_historyMove && _shownNav != null && _shownNav != value)
        {
            _back.Push(_shownNav);
            _forward.Clear();
        }
        _shownNav = value;
        foreach (var n in Nav) n.IsSelected = n == value;
        Settings.LastPage = value.Key == "Nav.Library" ? "lib:" + _librarySection : value.Key;
        var page = value.Page();
        RefreshPage(page);
        if (page is AnnotateViewModel studio && studio.Item == null && studio.Tabs.Count == 0 && !studio.NoTabs) studio.RestoreTabs();
        CurrentPage = page;
    }

    private void RefreshPage(object? page)
    {
        if (page == Dashboard) Dashboard.Refresh();
        if (page == Home) Home.Refresh();
        if (page == LettersPage) LettersPage.Refresh();
        if (page is MarksViewModel marks) marks.Refresh();
    }

    /// <summary>Knowledge Studio keeps its own margins; the other pages stand a little further from the window's edge.</summary>
    public bool IsStudio => CurrentPage is AnnotateViewModel;
    /// <summary>Pages without the window's margins (the studios, Home).</summary>
    public bool IsFullPage => CurrentPage is AnnotateViewModel or HomeViewModel;
    partial void OnCurrentPageChanged(object? value) { OnPropertyChanged(nameof(IsStudio)); OnPropertyChanged(nameof(IsFullPage)); }

    /// <summary>The house by the logo: the Home screen.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void GoHome() => SelectedNav = Nav[0];

    /// <summary>A page name clicked in the top bar (Library: always its Pieces).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Navigate(NavItem? n)
    {
        if (n == null || n.IsSoon) return;
        if (n.IsMenu) { RefreshViewMenu(); MenuRequested?.Invoke(n); return; }
        // the Library: the Dashboard the first time (and when clicked while in it); afterwards the page of it shown last
        if (n.Key == "Nav.Library")
        {
            bool inside = SelectedNav?.Key == "Nav.Library";
            ShowSection(!_libraryShown || inside ? "dashboard" : _librarySection);
            return;
        }
        SelectedNav = n;
    }

    // ---- the Library's own bar: Pieces · Letter Library · Tashkeel · Ornaments (more pages of the library can join it)
    public ObservableCollection<SectionItem> LibrarySections { get; } = [];
    private string _librarySection = "pieces";
    /// <summary>The Library was shown in this run (it then opens on the page of it shown last).</summary>
    private bool _libraryShown;
    private NavItem? LibraryNav => Nav.FirstOrDefault(n => n.Key == "Nav.Library");

    private object? SectionPage() => _librarySection switch
    {
        "dashboard" => Dashboard, "letters" => LettersPage, "tashkeel" => TashkeelPage, "ornaments" => OrnamentsPage, _ => LibraryPage,
    };

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ShowLibrarySection(string? key) => ShowSection(key ?? "pieces");

    public void ShowSection(string key)
    {
        _librarySection = key;
        _libraryShown = true;
        foreach (var x in LibrarySections) x.IsSelected = x.Key == key;
        Settings.LastPage = "lib:" + key;
        if (LibraryNav is not { } nav) return;
        if (SelectedNav == nav)
        {
            var page = SectionPage();
            RefreshPage(page);
            CurrentPage = page;
        }
        else SelectedNav = nav;
    }

    // ------------------------------------------------------------------ File menu (like Illustrator's)
    public ObservableCollection<RecentFile> RecentFiles { get; } = [];

    private void LoadRecent()
    {
        RecentFiles.Clear();
        foreach (var f in Settings.RecentFiles.Where(System.IO.File.Exists).Take(10)) RecentFiles.Add(new RecentFile(f));
    }

    /// <summary>A document saved or opened: File ▸ Open Recent, and the Home screen's Recent (as a work of its studio).</summary>
    public void RememberFile(string path, string kind)
    {
        RememberWork(new RecentWork { Path = path, Kind = kind });
        RememberFile(path);
    }

    /// <summary>A design of Knowledge Studio opened: the Home screen's Recent.</summary>
    public void RememberPiece(int id)
    {
        if (id <= 0) return;
        RememberWork(new RecentWork { Id = id, Kind = "knowledge" });
        SaveSettings();
    }

    private void RememberWork(RecentWork w)
    {
        var list = Settings.RecentWork;
        list.RemoveAll(r => w.Path != null ? string.Equals(r.Path, w.Path, StringComparison.OrdinalIgnoreCase) : r.Path == null && r.Id == w.Id);
        list.Insert(0, w);
        if (list.Count > 40) list.RemoveRange(40, list.Count - 40);
        Home.Changed();
    }

    public void RememberFile(string path)
    {
        Settings.RecentFiles.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        Settings.RecentFiles.Insert(0, path);
        if (Settings.RecentFiles.Count > 10) Settings.RecentFiles.RemoveRange(10, Settings.RecentFiles.Count - 10);
        SaveSettings();
        LoadRecent();
    }

    // ---- View (like Illustrator's): Transform Controls, Rulers, Guides — shared by both studios
    /// <summary>A menu of the bar was clicked (the window opens it under its word).</summary>
    public event Action<NavItem>? MenuRequested;

    public string ViewTransformText => Loc.T(Settings.ShowTransform ? "View.HideTransform" : "View.ShowTransform");
    public string ViewRulersText => Loc.T(Settings.ShowRulers ? "View.HideRulers" : "View.ShowRulers");
    public string ViewGuidesText => Loc.T(Settings.ShowGuides ? "View.HideGuides" : "View.ShowGuides");
    public string ViewLockText => Loc.T(Settings.GuidesLocked ? "View.UnlockGuides" : "View.LockGuides");
    public bool ViewSnap => Settings.SnapToGuides;
    public bool ViewHasGuides => IsStudio && Studio.HasGuides;

    public void RefreshViewMenu()
    {
        foreach (var n in new[] { nameof(ViewTransformText), nameof(ViewRulersText), nameof(ViewGuidesText), nameof(ViewLockText), nameof(ViewSnap), nameof(ViewHasGuides) })
            OnPropertyChanged(n);
    }

    private void ViewChanged()
    {
        SaveSettings();
        Annotate.NotifyView();
        Design.NotifyView();
        RefreshViewMenu();
    }

    [RelayCommand] private void ViewToggleTransform() { Settings.ShowTransform = !Settings.ShowTransform; ViewChanged(); }
    [RelayCommand] private void ViewToggleRulers() { Settings.ShowRulers = !Settings.ShowRulers; ViewChanged(); RulersChanged?.Invoke(); }
    [RelayCommand] private void ViewToggleGuides() { Settings.ShowGuides = !Settings.ShowGuides; ViewChanged(); }
    [RelayCommand] private void ViewToggleLock() { Settings.GuidesLocked = !Settings.GuidesLocked; ViewChanged(); }
    [RelayCommand] private void ViewToggleSnap() { Settings.SnapToGuides = !Settings.SnapToGuides; ViewChanged(); }
    [RelayCommand] private void ViewClearGuides() { if (IsStudio) Studio.ClearGuides(); RefreshViewMenu(); }
    /// <summary>The rulers shown or hidden from the menu: the studio draws them again.</summary>
    public event Action? RulersChanged;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FileNew()
    {
        if (!Database.Exists) { Dialogs.Error(Loc.T("Db.NotSet")); return; }
        if (Views.NewDocumentWindow.Ask(this) is not { } r) return;
        Go(Design);
        Design.NewDocument(r.Name, r.Width, r.Height, r.Background, r.Artboards);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FileOpen()
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Filter = Loc.T("File.OpenFilter") + "|*.ai;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff|NEURAINK / Illustrator (*.ai)|*.ai|" +
                     Loc.T("Board.Pictures") + "|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff",
            InitialDirectory = Settings.RecentFiles.FirstOrDefault() is { } last && System.IO.Path.GetDirectoryName(last) is { } dir && System.IO.Directory.Exists(dir)
                ? dir : Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        OpenDocument(d.FileName);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FileOpenRecent(string? path) { if (path != null) OpenDocument(path); }

    /// <summary>
    /// Opens a file: a NEURAINK document (.ai / .pdf it saved) becomes an artboard with everything live; a picture becomes a
    /// new artboard with it as reference; any other .ai is offered to its own program (Illustrator).
    /// </summary>
    public async void OpenDocument(string path)
    {
        if (!System.IO.File.Exists(path)) { Dialogs.Error(Loc.F("File.Missing", path)); return; }
        if (!Database.Exists) { Dialogs.Error(Loc.T("Db.NotSet")); return; }
        // a picture opens in the studio shown; a document of Design Mode opens there again
        if (PieceImporter.IsPicture(path)) { var st = Studio; Go(st); st.OpenPictureAsArtboard(path); return; }
        // read in the background (the bar shows it), then opened
        BeginWork(Loc.T("Work.Opening"));
        ReportWork(0.15);
        NeurainkPackage? pkg = null;
        try
        {
            pkg = await Task.Run(() =>
            {
                var p = DocumentFiles.ReadAi(path);
                // its strokes' shapes made ahead on every core (the first drawing then only takes them)
                if (p?.Annotation?.Segments is { Count: > 20 } segs) try { Services.StrokeGeometry.Warm(segs); } catch { }
                return p;
            });
        }
        catch { }
        ReportWork(0.7);
        if (pkg != null)
        {
            var to = pkg.Design ? Design : Annotate;
            Go(to);
            bool ok = to.OpenPackage(pkg, path);
            EndWork(null);
            if (ok) return;
        }
        else EndWork(null);
        if (Dialogs.Confirm(Loc.F("File.NotNeuraink", System.IO.Path.GetFileName(path)))) Shell.Open(path);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FileSave() { if (CurrentPage is AnnotateViewModel st) st.SaveDocument(); else Annotate.ShowToast(Loc.T("File.NothingOpen")); }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FileSaveAs() { var st = Studio; Go(st); st.SaveDocumentAs(); }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FilePlace() { var st = Studio; Go(st); st.AddReferenceCommand.Execute(null); }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FileExport(string? format) { var st = Studio; Go(st); st.Export(format); }

    /// <summary>File ▸ PNG size: ×1, ×2 or ×4 for File ▸ Export.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FilePngScale(string? scale)
    {
        if (double.TryParse(scale, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v is 1 or 2 or 4)
            Annotate.ExportPngScale = v;
        OnPropertyChanged(nameof(PngScale1)); OnPropertyChanged(nameof(PngScale2)); OnPropertyChanged(nameof(PngScale4));
    }

    public bool PngScale1 => Settings.ExportPngScale == 1;
    public bool PngScale2 => Settings.ExportPngScale == 2;
    public bool PngScale4 => Settings.ExportPngScale == 4;

    /// <summary>File ▸ Change style…: the piece of the artboard in front moves to another style folder of the library.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FileChangeStyle()
    {
        if (CurrentPage == Design) { Design.ShowToast(Loc.T("Style.OnlyArtboards")); return; }
        Go(Annotate);
        Annotate.ChangeStyleCommand.Execute(null);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void FileClose() { if (CurrentPage is AnnotateViewModel st) st.CloseTab(null); }

    public void Go(object page)
    {
        if (page == LibraryPage) { ShowSection("pieces"); return; }
        if (page == Dashboard) { ShowSection("dashboard"); return; }
        if (page == LettersPage) { ShowSection("letters"); return; }
        if (page == TashkeelPage) { ShowSection("tashkeel"); return; }
        if (page == OrnamentsPage) { ShowSection("ornaments"); return; }
        var nav = Nav.FirstOrDefault(n => n.Page() == page);
        if (nav != null) SelectedNav = nav;
    }

    /// <summary>The library of the style shown read again (after a piece of an artboard was saved into it).</summary>
    public void RefreshLibrary()
    {
        if (Database.Exists) try { LibraryFolders.Sync(Database.LibraryFolder(Settings.Style)); } catch { }
        Library = new Library(Database.LibraryFolder(Settings.Style));
        _others = null;
        RefreshCounts();
        LibraryPage.Reload();
    }

    public void OpenAnnotate(int id, bool newTab = false)
    {
        if (Annotate.Tabs.Count == 0 && !Annotate.NoTabs) Annotate.RestoreTabs();
        if (newTab) Annotate.OpenInNewTab(id); else Annotate.Open(id, remember: true);
        Go(Annotate);
    }

    // ------------------------------------------------------------------ adding and removing pieces of the library
    /// <summary>A long job in progress (adding a folder …), shown at the bottom of the window.</summary>
    [ObservableProperty] private string _busyText = "";

    // ---- saving, opening, exporting: a thin bar in the brand colour under the top bar, and how far it is (%)
    [ObservableProperty] private bool _working;
    [ObservableProperty] private double _workProgress;
    [ObservableProperty] private string _workText = "";
    private string _workTitle = "";
    private int _workRun;

    public string WorkLabel => WorkProgress >= 1 && _workTitle.Length == 0 ? WorkText : $"{WorkText} {WorkProgress * 100:0}%";
    partial void OnWorkProgressChanged(double value) => OnPropertyChanged(nameof(WorkLabel));
    partial void OnWorkTextChanged(string value) => OnPropertyChanged(nameof(WorkLabel));

    /// <summary>A job begins (Saving… / Opening… / Exporting…): the bar shows from 0 %.</summary>
    public void BeginWork(string text)
    {
        _workRun++;
        _workTitle = text;
        WorkText = text;
        WorkProgress = 0;
        Working = true;
    }

    public void ReportWork(double fraction) => WorkProgress = Math.Clamp(fraction, 0, 1);

    /// <summary>The job done: the bar full, a word (Saved ✓) for a moment, then it goes.</summary>
    public async void EndWork(string? done)
    {
        int run = _workRun;
        _workTitle = "";
        WorkText = done ?? "";
        WorkProgress = 1;
        await Task.Delay(done == null ? 250 : 1200);
        if (run == _workRun) Working = false;
    }

    /// <summary>The style folders of Library\ (diwani, thuluth …).</summary>
    public List<string> StyleFolders => Database.Exists ? Database.Styles() : [];
    /// <summary>The style folder shown in the library and segmented in Knowledge Studio.</summary>
    public string CurrentStyle => Library.Found ? Path.GetFileName(Library.Folder) : Settings.Style;
    /// <summary>The style written into the letters (its Arabic name, as before: ديواني).</summary>
    public string StyleLabelOf(LibraryItem item) => StyleNames.Arabic(item.IsArtboard || item.Folder.Length == 0 ? CurrentStyle : item.Style);

    /// <summary>Shows another style folder in the library (and in Knowledge Studio's "next piece").</summary>
    public void SwitchStyle(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder == CurrentStyle) return;
        Settings.Style = folder;
        SaveSettings();
        ReloadAll();
    }

    /// <summary>
    /// Add to library (Knowledge Studio's + and the library's "Add pieces"): a folder of pictures (or some files) → a style
    /// folder of Library\ → move or copy → each picture cleaned, traced to SVG, given a thumbnail and a row → the count, with
    /// OK to keep them or Cancel to take everything back (moved pictures included). The text comes from the file name.
    /// </summary>
    public async Task AddToLibrary(bool folder, IReadOnlyList<string>? given = null, string? into = null, bool? moveFiles = null, bool confirm = true)
    {
        if (!Database.Exists) { Dialogs.Error(Loc.T("Db.NotSet")); return; }
        if (BusyText.Length > 0) return;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        List<string> files;
        if (given != null) files = given.ToList();
        else if (folder)
        {
            if (Dialogs.PickFolder(desktop, Loc.T("Lib.PickSource")) is not { } src) return;
            files = Directory.EnumerateFiles(src).Where(PieceImporter.IsPicture).OrderBy(f => f, StringComparer.Ordinal).ToList();
            if (files.Count == 0) { Dialogs.Error(Loc.T("Lib.NoPictures")); return; }
        }
        else
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Filter = Loc.T("Board.Pictures") + "|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff",
                Multiselect = true, InitialDirectory = desktop,
            };
            if (d.ShowDialog(Application.Current?.MainWindow) != true || d.FileNames.Length == 0) return;
            files = d.FileNames.ToList();
        }
        // the style folder: a folder of Library\ (a new one can be made in the window)
        Directory.CreateDirectory(Database.LibraryRoot);
        var start = Database.LibraryRoot;
        var target = into ?? Dialogs.PickFolder(start, Loc.T("Lib.PickStyle"));
        if (target == null) return;
        if (!string.Equals(Path.GetFullPath(Path.GetDirectoryName(target.TrimEnd('\\', '/')) ?? ""), Path.GetFullPath(Database.LibraryRoot).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            Dialogs.Error(Loc.F("Lib.NotAStyle", Database.LibraryRoot));
            return;
        }
        var style = Path.GetFileName(target.TrimEnd('\\', '/'));
        int how = moveFiles is { } mf ? (mf ? 0 : 1) : Views.ChoiceWindow.Ask(Loc.F("Lib.MoveOrCopy", files.Count, StyleDisplay(style)),
            [Loc.T("Lib.Move"), Loc.T("Lib.Copy"), Loc.T("Common.Cancel")], accent: 1, cancel: 2);
        if (how is < 0 or 2) return;
        bool move = how == 0;

        // into the Gallery's folder that is open (the style shown), else the style folder itself
        var dir = string.Equals(style, CurrentStyle, StringComparison.OrdinalIgnoreCase) ? LibraryPage.CurrentDir : "";
        QuietWatch(60);
        var used = Database.UsedIds();
        var hashes = new HashSet<string>(Database.Styles().SelectMany(st => LibraryEditor.Column(Path.Combine(Database.LibraryRoot, st), "hash")));
        var added = new List<PieceImporter.Added>();
        var done = new List<string>();
        var noName = new List<string>();
        var failed = new List<string>();
        int dupes = 0, n = 0;
        try
        {
            foreach (var f in files)
            {
                BusyText = Loc.F("Lib.Adding", ++n, files.Count);
                if (LibraryEditor.CleanName(Path.GetFileNameWithoutExtension(f)).Length == 0) { noName.Add(Path.GetFileName(f)); continue; }
                try
                {
                    var r = await Task.Run(() => PieceImporter.Import(f, target, used, hashes, dir));
                    used.Add(r.Id);
                    added.Add(r);
                    done.Add(f);
                }
                catch (PieceImporter.DuplicateException) { dupes++; }
                catch (Exception ex) { failed.Add($"{Path.GetFileName(f)} — {ex.Message}"); }
            }
        }
        finally { BusyText = ""; }

        var msg = Loc.F("Lib.AddedN", added.Count, StyleDisplay(style));
        if (dupes > 0) msg += "\n" + Loc.F("Lib.Dupes", dupes);
        if (noName.Count > 0) msg += "\n\n" + Loc.F("Lib.Skipped", noName.Count) + "\n" + string.Join("\n", noName.Take(15)) + (noName.Count > 15 ? "\n…" : "");
        if (failed.Count > 0) msg += "\n\n" + Loc.F("Lib.AddFailed", string.Join("\n", failed.Take(10)));
        bool keep = added.Count == 0 || !confirm || Views.ChoiceWindow.Ask(msg, [Loc.T("Common.OK"), Loc.T("Common.Cancel")], accent: 0, cancel: 1) == 0;
        if (added.Count == 0 && confirm) Dialogs.Info(msg);
        if (!keep)
        {
            // everything taken back: the files made and the rows (the pictures were not moved yet)
            foreach (var f in added.SelectMany(a => a.Files)) try { if (File.Exists(f)) File.Delete(f); } catch { }
            LibraryEditor.RemoveRows(target, added.Select(a => a.Id).ToList());
            ReloadAll();
            return;
        }
        if (move && done.Count > 0) { try { RecycleBin.Send(done); } catch (Exception ex) { Dialogs.Error(ex.Message); } }
        Settings.Style = style;
        SaveSettings();
        ReloadAll();
        LibraryPage.ShowAddedLast();
    }

    /// <summary>
    /// Move to › / Copy to › (right click in the library): pieces go to another style folder. A move keeps the id, the
    /// segmentation and the letters (their style is written again); a copy is a new piece (new id, to do). Undo takes it back.
    /// </summary>
    public void MovePieces(IReadOnlyList<LibraryItem> items, string targetStyle, bool copy)
    {
        var target = Path.Combine(Database.LibraryRoot, targetStyle);
        QuietWatch(30);
        var list = items.Where(i => !i.IsArtboard && !i.IsAi && !string.Equals(i.Folder.TrimEnd('\\', '/'), target, StringComparison.OrdinalIgnoreCase)).ToList();
        if (list.Count == 0) return;
        Directory.CreateDirectory(target);
        var used = Database.UsedIds();
        var undo = new List<Action>();
        int count = 0;
        foreach (var it in list)
        {
            try
            {
                var row = LibraryEditor.GetRow(it.Folder, it.Id) ?? new Dictionary<string, string>
                {
                    ["id"] = it.Id.ToString(), ["text"] = it.Text, ["file"] = it.File, ["status"] = it.Status, ["tier"] = it.Tier,
                    ["clean_png"] = it.Png, ["svg"] = it.Svg, ["thumb"] = it.Thumb,
                };
                var orig = new Dictionary<string, string>(row);
                int id = copy ? NextFree(used) : it.Id;
                used.Add(id);
                var name = LibraryEditor.BaseName(id, it.Text);
                var made = new List<(string From, string To)>();
                // into the other style folder itself: the picture there, its thumbnail (and older SVG) in its hidden .neuraink
                foreach (var (col, rel) in new[] { ("clean_png", it.Png), ("svg", it.Svg), ("thumb", it.Thumb) })
                {
                    if (string.IsNullOrWhiteSpace(rel)) { row[col] = ""; continue; }
                    if (col != "clean_png" && rel == it.Png) { row[col] = row["clean_png"]; continue; }
                    var from = it.PathOf(rel);
                    if (!File.Exists(from)) continue;
                    var sub = col == "clean_png" ? "" : LibraryFolders.DataDir;
                    var dirFull = Path.Combine(target, sub);
                    if (sub.Length > 0) LibraryFolders.HideData(dirFull); else Directory.CreateDirectory(dirFull);
                    var to = Path.Combine(dirFull, name + Path.GetExtension(from));
                    if (copy) File.Copy(from, to, overwrite: true); else File.Move(from, to, overwrite: true);
                    made.Add((from, to));
                    row[col] = LibraryFolders.Join(sub, Path.GetFileName(to));
                }
                row["id"] = id.ToString();
                if (copy) { row["note"] = $"copied from #{it.Id} ({it.Style})"; row.Remove("hash"); }
                LibraryEditor.AddRow(target, row);
                if (!copy) LibraryEditor.RemoveRows(it.Folder, [it.Id]);
                var src = it;
                undo.Add(() =>
                {
                    LibraryEditor.RemoveRows(target, [id]);
                    foreach (var (from, to) in made)
                        try { if (copy) File.Delete(to); else File.Move(to, from, overwrite: true); } catch { }
                    if (!copy) LibraryEditor.AddRow(src.Folder, orig);
                });
                // a moved piece that is segmented: its letters are written again under the new style
                if (!copy && Annotations.IsSegmented(id) && Annotations.Load(id) is { } ann)
                {
                    var moved = new Library(target).Get(id);
                    if (moved != null) LetterExporter.Export(moved, ann, moved.PathOf(moved.Png), Letters, StyleNames.Arabic(targetStyle));
                }
                count++;
            }
            catch (Exception ex) { Dialogs.Error($"#{it.Id} — {ex.Message}"); }
        }
        ReloadAll();
        var text = Loc.F(copy ? "Lib.CopiedN" : "Lib.MovedN", count, StyleDisplay(targetStyle));
        LibraryPage.OfferUndo(text, () =>
        {
            for (int i = undo.Count - 1; i >= 0; i--) try { undo[i](); } catch { }
            ReloadAll();
        });
    }

    /// <summary>A style folder as it reads in the language of the program (ديواني / Diwani).</summary>
    public static string StyleDisplay(string folder) =>
        LanguageService.CurrentFlow == FlowDirection.RightToLeft ? StyleNames.Arabic(folder) : StyleNames.English(folder);

    private static int NextFree(HashSet<int> used)
    {
        int id = used.Where(i => i < ArtboardStore.FirstId).DefaultIfEmpty(0).Max() + 1;
        return id;
    }

    /// <summary>Makes a new style folder in Library\ (its name in Latin letters, e.g. thuluth); null if cancelled.</summary>
    public string? NewStyleFolder()
    {
        var name = Views.TextPromptWindow.Ask(Loc.T("Lib.NewStyle"), Loc.T("Lib.NewStyleHint"), "");
        if (CleanStyleName(name) is not { } clean) return null;
        if (StyleFolders.Any(f => string.Equals(f, clean, StringComparison.OrdinalIgnoreCase))) { Dialogs.Error(Loc.F("Styles.Taken", clean)); return null; }
        var dir = Path.Combine(Database.LibraryRoot, clean);
        Directory.CreateDirectory(Path.Combine(dir, LibraryFolders.DefaultFolder));
        // a style shows in the list once it has its report (empty: its header)
        if (!File.Exists(Path.Combine(dir, "report.csv"))) LibraryEditor.Write(dir, [[.. LibraryEditor.Header]]);
        return clean;
    }

    private static string? CleanStyleName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var clean = string.Join("_", name.Trim().Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>The + of the styles list: a new style (Library\name\Gallery), shown at once.</summary>
    public void AddStyle()
    {
        if (!Database.Exists) { Dialogs.Error(Loc.T("Db.NotSet")); return; }
        if (NewStyleFolder() is not { } made) return;
        QuietWatch(5);
        Settings.Style = made;
        SaveSettings();
        ReloadAll();
    }

    /// <summary>Right click › Rename on a style: its folder takes the new name (everything in it stays).</summary>
    public void RenameStyle(string folder)
    {
        var name = Views.TextPromptWindow.Ask(Loc.T("Styles.Rename"), "", StyleDisplay(folder));
        if (CleanStyleName(name) is not { } clean || clean == folder) return;
        if (StyleFolders.Any(f => f != folder && string.Equals(f, clean, StringComparison.OrdinalIgnoreCase))) { Dialogs.Error(Loc.F("Styles.Taken", clean)); return; }
        try
        {
            QuietWatch(10);
            var from = Path.Combine(Database.LibraryRoot, folder);
            var to = Path.Combine(Database.LibraryRoot, clean);
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            {
                // only the letter case changes: through a passing name
                var temp = to + "_" + Guid.NewGuid().ToString("N")[..6];
                Directory.Move(from, temp);
                Directory.Move(temp, to);
            }
            else Directory.Move(from, to);
            foreach (var a in Artboards.All().Where(a => a.Style == folder).ToList()) { a.Style = clean; Artboards.Save(a); }
            if (Settings.Style == folder) { Settings.Style = clean; SaveSettings(); }
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return; }
        ReloadAll();
    }

    /// <summary>Right click › Delete on a style: asked (with its count), then its folder to the Recycle Bin. The last one stays.</summary>
    public void DeleteStyle(string folder)
    {
        var all = StyleFolders;
        if (all.Count <= 1) { Dialogs.Error(Loc.T("Styles.LastOne")); return; }
        var dir = Path.Combine(Database.LibraryRoot, folder);
        int n = 0;
        try { n = new Library(dir).Designs.Count; } catch { }
        if (!Dialogs.Confirm(Loc.F("Styles.DeleteAsk", StyleDisplay(folder), n))) return;
        try
        {
            QuietWatch(10);
            RecycleBin.Send([dir]);
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return; }
        if (Settings.Style == folder || CurrentStyle == folder) { Settings.Style = all.First(f => f != folder); SaveSettings(); }
        ReloadAll();
    }

    /// <summary>
    /// Removes pieces: their files (picture, SVG, thumbnail; an artboard's page) go to the Recycle Bin and their rows leave
    /// report.csv. When some are segmented, the user chooses whether their segmentation and letters go too.
    /// </summary>
    public bool DeletePieces(IReadOnlyList<LibraryItem> items)
    {
        if (items.Count == 0) return false;
        var name = items.Count == 1 ? $"«{items[0].Text}» #{items[0].Id}" : Loc.F("Lib.NPieces", items.Count);
        if (!Dialogs.Confirm(Loc.F("Lib.DeleteAsk", name))) return false;
        bool dropWork = false;
        int worked = items.Count(i => Annotations.State(i.Id) != "");
        if (worked > 0)
        {
            var r = MessageBox.Show(Application.Current?.MainWindow!, Loc.F("Lib.DeleteWork", worked), "NEURAINK",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            dropWork = r == MessageBoxResult.Yes;
        }
        var files = new List<string>();
        var rows = new List<int>();
        var work = new List<int>();
        foreach (var it in items)
        {
            if (it.IsArtboard) { files.Add(Artboards.JsonPath(it.Id)); files.Add(Artboards.PngPath(it.Id)); }
            else
            {
                rows.Add(it.Id);
                foreach (var rel in new[] { it.Png, it.Svg, it.Thumb, it.Ai }.Distinct())
                    if (!string.IsNullOrWhiteSpace(rel)) files.Add(it.PathOf(rel));
                // a piece of an artboard: the artboard stays (it shows as an artboard again)
                if (it.IsAi && Artboards.Get(it.Id) is { } board) { board.Style = null; board.LibraryName = null; Artboards.Save(board); }
            }
            if (dropWork && Annotations.State(it.Id) != "")
            {
                Letters.RemoveSource(it.Id);
                var ann = Path.Combine(Annotations.Folder, $"{it.Id:00000}.json");
                if (File.Exists(ann)) files.Add(ann);
                work.Add(it.Id);
            }
        }
        Annotate.Forget(items.Select(i => i.Id).ToList());
        try
        {
            // the rows stay: a design brought back from the Recycle Bin shows again by itself (until then it is hidden)
            QuietWatch();
            RecycleBin.Send(files.Where(File.Exists).ToList());
            // the .ai designs of artboards go for good (the artboard itself stays and shows as an artboard again)
            foreach (var g in items.Where(i => i.IsAi && i.Id >= ArtboardStore.FirstId).GroupBy(i => i.Folder))
                LibraryEditor.RemoveRows(g.Key, g.Select(i => i.Id).ToList());
            foreach (var id in work) Annotations.Delete(id);   // its file is in the Recycle Bin already
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
        ReloadAll();
        return true;
    }

    /// <summary>The window is closing: unsaved tabs are asked about. False = stay open.</summary>
    public bool ConfirmClose()
    {
        if (!(Annotate.ConfirmClose() && Design.ConfirmClose())) return false;
        Annotate.FlushDeleted();   // a design deleted a moment ago goes to the Recycle Bin now
        return true;
    }

    /// <summary>
    /// Settings / Dashboard: pick the NEURAINK Database folder. A folder that is not a complete database is completed
    /// (only the missing folders and files are created, like the Database folder of DEEPMATH).
    /// </summary>
    public bool ChooseDatabase()
    {
        if (Dialogs.PickFolder(Database.Exists ? Database.Root : null) is not { } folder) return false;
        var db = new NeurainkDatabase(folder);
        var missing = db.Missing();
        if (missing.Count > 0)
        {
            if (!Dialogs.Confirm(Loc.F("Db.Missing", string.Join("\n", missing)))) return false;
            try { db.CreateMissing(); }
            catch (Exception ex) { Dialogs.Error(ex.Message); return false; }
        }
        Settings.DatabasePath = db.Root;
        SaveSettings();
        ReloadAll();
        return true;
    }

    /// <summary>
    /// Re-makes every cut-out from the saved segmentations with the current engine (after a fix in the brush, the pressure
    /// or the export): the drawing work is kept, only the letter library is rebuilt.
    /// </summary>
    public int RebuildLetters()
    {
        int n = 0;
        foreach (var id in Annotations.Ids.ToList())
        {
            if (!Annotations.IsSegmented(id) || GetItem(id) is not { } item || Annotations.Load(id) is not { } ann) continue;
            n += LetterExporter.Export(item, ann, item.PathOf(item.Png), Letters, StyleLabelOf(item));
        }
        RefreshCounts();
        return n;
    }

    /// <summary>
    /// Deletes a cut-out for good: its regions / strokes leave the segmentation (so a rebuild does not bring it back)
    /// and the piece is exported again; the letter shows as not done in Letter Segmentation.
    /// </summary>
    public void DeleteLetter(LetterSampleInfo info)
    {
        if (info.Meta is not { } m) { try { File.Delete(info.Png); } catch { } return; }
        var ann = Annotations.Load(m.SourceId);
        bool rewritten = false;
        if (ann != null)
        {
            if (m.Form == "ornament" || m.Chip < 0)
            {
                var orders = (m.Strokes ?? new List<Segment>()).Select(x => x.Order).ToHashSet();
                ann.Segments.RemoveAll(x => x.Kind == "ornament" && orders.Contains(x.Order));
            }
            else
                ann.Segments.RemoveAll(x => x.Chip == m.Chip && x.Kind is "letter" or "dots" or "stroke" or "diacritic");
            ann.State = ann.Segments.Any(x => x.Kind is "letter" or "stroke") ? "partial" : "";
            if (ann.State == "") Annotations.Delete(ann.Id);
            else Annotations.Save(ann);
            if (GetItem(m.SourceId) is { } item)
            {
                if (ann.State == "") Letters.RemoveSource(item.Id);
                else LetterExporter.Export(item, ann, item.PathOf(item.Png), Letters, StyleLabelOf(item));
                rewritten = true;
            }
        }
        if (!rewritten)
            foreach (var ext in new[] { ".png", ".json", ".svg" })
                try { var f = Path.ChangeExtension(info.Png, ext); if (File.Exists(f)) File.Delete(f); } catch { }
        RefreshCounts();
    }

    public void SaveSettings()
    {
        try { SettingsStore.Save(Settings); } catch { }
    }

    /// <summary>Order of the work: single words first, most frequent texts first.</summary>
    public int? NextToSegment(int after, IReadOnlySet<int>? skip = null)
    {
        var order = Library.Items.Where(i => !i.IsAi)
            .OrderBy(i => i.Words != 1).ThenByDescending(i => i.Freq).ThenBy(i => i.Text, StringComparer.Ordinal).ThenBy(i => i.Id)
            .ToList();
        int start = after == 0 ? 0 : order.FindIndex(i => i.Id == after) + 1;
        for (int k = 0; k < order.Count; k++)
        {
            var it = order[(start + k) % order.Count];
            if (it.Id != after && Annotations.State(it.Id) == "" && skip?.Contains(it.Id) != true) return it.Id;
        }
        return null;
    }
}
