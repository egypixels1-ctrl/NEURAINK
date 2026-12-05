using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Neuraink.App.Services;
using Neuraink.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Neuraink.App.ViewModels;

// ====================================================================== Dashboard
public sealed class CoverageRow
{
    public required string Letter { get; init; }
    public int Count { get; init; }
    public double Percent => Math.Min(100, Count * 100.0 / LetterLibrary.Target);
    public string Text => $"{Count:N0} / {LetterLibrary.Target:N0}";
}

public sealed class RoadmapStep
{
    public int Number { get; init; }
    public required string TitleKey { get; init; }
    public required string SubKey { get; init; }
    public bool Done { get; init; }
    public bool Now { get; init; }
    public string Title => Loc.T(TitleKey);
    public string Sub => Loc.T(SubKey);
    public string Mark => Done ? "" : "";
}

public sealed partial class DashboardViewModel(MainViewModel main) : ObservableObject
{
    [ObservableProperty] private string _usable = "0";
    [ObservableProperty] private string _texts = "0";
    [ObservableProperty] private string _segmented = "0";
    [ObservableProperty] private string _pieces = "0";
    [ObservableProperty] private string _hallOfFame = "0";
    [ObservableProperty] private bool _libraryMissing;
    [ObservableProperty] private bool _databaseMissing;
    [ObservableProperty] private bool _noLetters = true;
    public ObservableCollection<CoverageRow> Coverage { get; } = [];
    public ObservableCollection<RoadmapStep> Roadmap { get; } = [];
    public string Subtitle => Loc.F("Dash.Sub", MainViewModel.StyleDisplay(main.CurrentStyle));

    public void Refresh()
    {
        var lib = main.Library;
        DatabaseMissing = !main.Database.Exists;
        LibraryMissing = main.Database.Exists && !lib.Found;
        Usable = lib.Designs.Count.ToString("N0");
        Texts = lib.Items.Select(i => i.Text).Distinct().Count().ToString("N0");
        Segmented = main.Annotations.CountSegmented.ToString("N0");
        HallOfFame = lib.Designs.Count(i => i.Tier.Length > 0).ToString("N0");
        var groups = main.Letters.Groups();
        Pieces = groups.Sum(g => g.Count).ToString("N0");
        Coverage.Clear();
        foreach (var g in groups.Take(14)) Coverage.Add(new CoverageRow { Letter = g.Letter, Count = g.Count });
        NoLetters = Coverage.Count == 0;
        Roadmap.Clear();
        for (int i = 1; i <= 5; i++)
            Roadmap.Add(new RoadmapStep { Number = i, TitleKey = $"Road.{i}", SubKey = $"Road.{i}s", Done = i < 2, Now = i == 2 });
        OnPropertyChanged(nameof(Subtitle));
    }

    [RelayCommand] private void Continue() => main.Go(main.Annotate);

    [RelayCommand] private void ChooseDatabase() => main.ChooseDatabase();
}

// ====================================================================== Library
/// <summary>A folder of the Gallery (a real folder of the style folder): its name, how many designs are in it.</summary>
public sealed partial class FolderTile : ObservableObject
{
    public required string Dir { get; init; }
    public string Name => System.IO.Path.GetFileName(Dir);
    public required int Count { get; init; }
    public string CountText => Loc.F(Count == 1 ? "Lib.CountOne" : "Lib.Count", Count.ToString("N0"));
    /// <summary>Its name being typed (a new folder, or Rename / F2).</summary>
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private string _editName = "";
    /// <summary>Designs are dragged over it.</summary>
    [ObservableProperty] private bool _isDropTarget;
}

/// <summary>A part of the path over the grid (Diwani › Gallery › Hall of fame); a click goes back to it.</summary>
public sealed partial class CrumbItem : ObservableObject
{
    public required string Dir { get; init; }
    public required string Title { get; init; }
    public bool IsLast { get; init; }
    [ObservableProperty] private bool _isDropTarget;
}

public sealed partial class LibraryTile : ObservableObject
{
    public required LibraryItem Item { get; init; }
    public required string State { get; init; }
    public string Text => Item.Text;
    public bool IsBest => Item.Tier.Length > 0;
    public bool IsArtboard => Item.IsArtboard;
    /// <summary>A piece written on an artboard and saved into the library as a .ai document.</summary>
    public bool IsAi => Item.IsAi || HasDrawing;
    /// <summary>A brush drawing made over it is kept as an .ai copy beside it (one card shows both).</summary>
    public bool HasDrawing { get; init; }
    public string AiTip => Loc.T(HasDrawing && !Item.IsAi ? "Lib.AiDrawnTip" : "Lib.AiTip");
    public string Badge => State switch
    {
        "done" => Loc.T("State.Done"),
        "partial" => Loc.T("State.Partial"),
        "rejected" => Loc.T("State.Rejected"),
        _ => Item.IsArtboard ? Loc.T("Board.Badge") : "×" + Item.Freq.ToString("N0"),
    };
    public bool IsDone => State is "done" or "partial";
    public bool IsRejected => State == "rejected";
    /// <summary>The design that opens: an .ai copy of a drawing opens the design it was drawn over.</summary>
    public int OpenId => Item.SourceId > 0 ? Item.SourceId : Item.Id;
    [ObservableProperty] private BitmapSource? _image;
    /// <summary>Ticked for removing several pieces at once.</summary>
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class LibraryViewModel : ObservableObject
{
    private const int PageSize = 120;
    private readonly MainViewModel _main;
    private List<LibraryItem> _matches = [];
    private CancellationTokenSource? _loading;

    public ObservableCollection<LibraryTile> Tiles { get; } = [];
    /// <summary>The folders of the folder open (shown before the designs, like Explorer).</summary>
    public ObservableCollection<FolderTile> Folders { get; } = [];
    /// <summary>The path over the grid: the style, then each folder.</summary>
    public ObservableCollection<CrumbItem> Crumbs { get; } = [];
    /// <summary>The folder of the Gallery open, relative to the style folder ("" = the style folder).</summary>
    [ObservableProperty] private string _currentDir = "";
    [ObservableProperty] private bool _hasFolders;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _filter = "all";        // all | todo | done | rejected
    [ObservableProperty] private bool _singleWord;
    /// <summary>Only the pieces saved from artboards (.ai).</summary>
    [ObservableProperty] private bool _onlyAi;
    [ObservableProperty] private int _sortIndex;                 // 0 alphabetical (ا → ي), 1 frequent, 2 best, 3 file order, 4 added last
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _libraryMissing;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyText = "";
    public bool HasSelection => SelectedCount > 0;
    /// <summary>Where the list was scrolled to (kept when another page is shown and the library comes back).</summary>
    public double ScrollOffset { get; set; }
    public string SelectedText => Loc.F("Lib.Selected", SelectedCount);
    partial void OnSelectedCountChanged(int value) { OnPropertyChanged(nameof(HasSelection)); OnPropertyChanged(nameof(SelectedText)); }

    public LibraryViewModel(MainViewModel main)
    {
        _main = main;
        Reload();
    }

    partial void OnSearchChanged(string value) => Reload();
    partial void OnFilterChanged(string value) => Reload();
    partial void OnSingleWordChanged(bool value) => Reload();
    partial void OnOnlyAiChanged(bool value) => Reload();
    partial void OnSortIndexChanged(int value) => Reload();
    partial void OnCurrentDirChanged(string value) { ScrollOffset = 0; Reload(); }

    /// <summary>A search or a filter shows the designs of the folder open and of every folder inside it, without the folders.</summary>
    private bool Flat => (Search ?? "").Trim().Length > 0 || Filter != "all" || SingleWord || OnlyAi;

    public void Reload()
    {
        OnPropertyChanged(nameof(Styles));
        OnPropertyChanged(nameof(SelectedStyle));
        var lib = _main.Library;
        LibraryMissing = !lib.Found;
        var q = (Search ?? "").Trim();
        var dir = CurrentDir ?? "";
        if (dir.Length > 0 && lib.Found && !System.IO.Directory.Exists(LibraryFolders.Full(lib.Folder, dir))) { CurrentDir = ""; return; }   // the folder went (in Explorer)
        bool flat = Flat;
        // the artboards not saved into a style yet (handwritten designs) at the top of the style; the rest by folder
        // a design drawn over with the brush shows once (its .ai copy is its "ai" mark, not a design of its own)
        IEnumerable<LibraryItem> items = lib.Designs.Where(i => flat ? i.Dir == dir || dir.Length == 0 || i.Dir.StartsWith(dir + "/", StringComparison.Ordinal) : i.Dir == dir);
        if (dir.Length == 0) items = _main.Artboards.All().Where(a => string.IsNullOrEmpty(a.Style) && !a.Design).Select(_main.Artboards.ToItem).Concat(items);
        if (q.Length > 0) items = items.Where(i => i.Text.Contains(q, StringComparison.Ordinal) || i.File.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (SingleWord) items = items.Where(i => i.Words == 1);
        if (OnlyAi) items = items.Where(i => i.IsAi || lib.Drawn.Contains(i.Id));
        items = Filter switch
        {
            "todo" => items.Where(i => _main.Annotations.State(i.Id) == ""),
            "done" => items.Where(i => _main.Annotations.IsSegmented(i.Id)),
            "rejected" => items.Where(i => _main.Annotations.State(i.Id) == "rejected"),
            _ => items,
        };
        items = SortIndex switch
        {
            1 => items.OrderBy(i => !i.IsArtboard).ThenByDescending(i => i.Freq).ThenBy(i => i.Text, StringComparer.Ordinal).ThenBy(i => i.Id),
            2 => items.OrderBy(i => i.Tier.Length == 0).ThenByDescending(i => i.Freq).ThenBy(i => i.Id),
            3 => items.OrderBy(i => i.Id),
            4 => items.OrderByDescending(i => i.IsArtboard ? 0 : i.Id),   // the pieces added last first
            _ => items.OrderBy(i => i.Text, Arabic.Alphabetical).ThenBy(i => i.Id),   // ا … ي (أ إ آ under ا)
        };
        _matches = items.ToList();
        // the folders of this folder (not while searching), and the path over the grid
        Folders.Clear();
        if (!flat && lib.Found)
            foreach (var f in LibraryFolders.SubFolders(lib.Folder, dir))
            {
                var fd = LibraryFolders.Join(dir, f);
                Folders.Add(new FolderTile { Dir = fd, Count = LibraryFolders.CountIn(lib.Designs, fd) });
            }
        HasFolders = Folders.Count > 0;
        Crumbs.Clear();
        Crumbs.Add(new CrumbItem { Dir = "", Title = MainViewModel.StyleDisplay(_main.CurrentStyle), IsLast = dir.Length == 0 });
        var parts = dir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int k = 0; k < parts.Length; k++)
            Crumbs.Add(new CrumbItem { Dir = string.Join("/", parts.Take(k + 1)), Title = parts[k], IsLast = k == parts.Length - 1 });
        int count = flat ? _matches.Count : LibraryFolders.CountIn(lib.Designs, dir) + (dir.Length == 0 ? _matches.Count(i => i.IsArtboard) : 0);
        if (dir.Length == 0 && !flat) count = lib.Designs.Count + _matches.Count(i => i.IsArtboard);
        CountText = Loc.F(count == 1 ? "Lib.CountOne" : "Lib.Count", count.ToString("N0"));
        IsEmpty = lib.Found && _matches.Count == 0 && Folders.Count == 0;
        Tiles.Clear();
        SelectedCount = 0;
        _loading?.Cancel();
        _loading = new CancellationTokenSource();
        AddPage(_loading.Token);
    }

    [RelayCommand]
    private void LoadMore() => AddPage(_loading?.Token ?? CancellationToken.None);

    private void AddPage(CancellationToken ct)
    {
        var page = _matches.Skip(Tiles.Count).Take(PageSize).ToList();
        var lib = _main.Library;
        foreach (var it in page)
        {
            var tile = new LibraryTile { Item = it, State = _main.Annotations.State(it.SourceId > 0 ? it.SourceId : it.Id), HasDrawing = lib.Drawn.Contains(it.Id) };
            tile.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LibraryTile.IsSelected)) SelectedCount = Tiles.Count(t => t.IsSelected); };
            Tiles.Add(tile);
            var path = lib.FullPath(it.Png);
            _ = Task.Run(() =>
            {
                if (ct.IsCancellationRequested) return;
                var img = Images.Load(path, 220);
                if (img != null && !ct.IsCancellationRequested)
                    Application.Current?.Dispatcher.BeginInvoke(() => tile.Image = img);
            }, ct);
        }
        HasMore = Tiles.Count < _matches.Count;
    }

    /// <summary>A click opens the piece (Ctrl: in a new tab); while pieces are ticked, a click ticks it too.</summary>
    [RelayCommand]
    private void Open(LibraryTile? tile)
    {
        if (tile == null) return;
        if (HasSelection) { tile.IsSelected = !tile.IsSelected; return; }
        bool ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
        _main.OpenAnnotate(tile.OpenId, newTab: ctrl);
    }

    [RelayCommand] private void OpenNewTab(LibraryTile? tile) { if (tile != null) _main.OpenAnnotate(tile.OpenId, newTab: true); }

    // ---- the folders of the Gallery (real folders on the disk, kept in step)
    [RelayCommand] private void OpenFolder(FolderTile? f) { if (f != null && !f.IsEditing) CurrentDir = f.Dir; }
    [RelayCommand] private void GoTo(CrumbItem? c) { if (c != null) CurrentDir = c.Dir; }

    /// <summary>One folder up (the mouse's back button / Alt+← in the Gallery, Backspace).</summary>
    public bool Up()
    {
        if (string.IsNullOrEmpty(CurrentDir)) return false;
        CurrentDir = CurrentDir.Contains('/') ? CurrentDir[..CurrentDir.LastIndexOf('/')] : "";
        return true;
    }

    /// <summary>Right click on the grid ▸ New Folder: made at once, its name ready to type.</summary>
    [RelayCommand]
    private void NewFolder()
    {
        if (!_main.Library.Found) return;
        if (Flat) { Search = ""; Filter = "all"; SingleWord = false; OnlyAi = false; }
        var made = _main.NewFolder(CurrentDir ?? "");
        if (made == null) return;
        Reload();
        if (Folders.FirstOrDefault(f => f.Dir == made) is { } tile) { tile.EditName = tile.Name; tile.IsEditing = true; }
    }

    [RelayCommand] private void RenameFolder(FolderTile? f) { if (f != null) { foreach (var x in Folders) x.IsEditing = false; f.EditName = f.Name; f.IsEditing = true; } }

    /// <summary>The name typed (Enter); Esc keeps the old one.</summary>
    public void CommitFolderName(FolderTile f, bool keep)
    {
        if (!f.IsEditing) return;
        f.IsEditing = false;
        var name = (f.EditName ?? "").Trim();
        if (keep && name.Length > 0 && name != f.Name) _main.RenameFolder(f.Dir, name);
        Reload();
    }

    [RelayCommand] private void DeleteFolder(FolderTile? f) { if (f != null && _main.DeleteFolder(f.Dir)) Reload(); }
    [RelayCommand] private void ShowFolderInExplorer(FolderTile? f) => _main.ShowInExplorer(f?.Dir ?? CurrentDir ?? "");

    /// <summary>Designs dropped on a folder (or on a part of the path): the ticked ones, or the one dragged.</summary>
    public void DropDesigns(IReadOnlyCollection<int> ids, string targetDir)
    {
        var from = ids.Select(id => _main.Library.Get(id)).Where(i => i != null).GroupBy(i => i!.Dir).ToDictionary(g => g.Key, g => g.Select(i => i!.Id).ToList());
        int n = _main.MoveDesigns(ids, targetDir);
        if (n == 0) return;
        var where = string.IsNullOrEmpty(targetDir) ? MainViewModel.StyleDisplay(_main.CurrentStyle) : System.IO.Path.GetFileName(targetDir);
        OfferUndo(Loc.F("Folders.Moved", n, where), () => { foreach (var (dir, list) in from) _main.MoveDesigns(list, dir); });
    }

    public void DropFolder(string dir, string targetDir) { if (_main.MoveFolder(dir, targetDir)) Reload(); }

    /// <summary>The designs a drag carries: the ticked ones when it starts on a ticked one, else that one.</summary>
    public List<int> DragIds(LibraryTile t)
    {
        var list = t.IsSelected ? Tiles.Where(x => x.IsSelected).ToList() : new List<LibraryTile> { t };
        return list.Where(x => !x.IsArtboard).Select(x => x.Item.Id).ToList();
    }

    // ---- Ctrl+X, then Ctrl+V in another folder: the designs move there
    private List<int> _cut = [];
    public bool CutSelected()
    {
        _cut = Tiles.Where(t => t.IsSelected && !t.IsArtboard).Select(t => t.Item.Id).ToList();
        return _cut.Count > 0;
    }

    public bool PasteCut()
    {
        if (_cut.Count == 0) return false;
        DropDesigns(_cut, CurrentDir ?? "");
        _cut = [];
        return true;
    }
    [RelayCommand] private void ClearSelection() { foreach (var t in Tiles) t.IsSelected = false; }

    /// <summary>Removes the ticked pieces (or this one): to the Recycle Bin, with their SVG and thumbnail.</summary>
    [RelayCommand]
    private void Delete(LibraryTile? tile)
    {
        var list = tile != null && !tile.IsSelected ? new List<LibraryTile> { tile } : Tiles.Where(t => t.IsSelected).ToList();
        if (list.Count == 0) return;
        _main.DeletePieces(WithDrawings(list.Select(t => t.Item)));
    }

    /// <summary>The designs and the .ai copies of the brush drawings made over them (they go together).</summary>
    private List<LibraryItem> WithDrawings(IEnumerable<LibraryItem> items)
    {
        var list = items.ToList();
        var ids = list.Select(i => i.Id).ToHashSet();
        list.AddRange(_main.Library.Items.Where(i => i.SourceId > 0 && ids.Contains(i.SourceId) && !ids.Contains(i.Id)));
        return list;
    }

    /// <summary>The .ai document of a design: its own, or the one of the brush drawing over it.</summary>
    public string? AiOf(LibraryTile t)
    {
        var it = t.Item;
        if (it.IsAi) return it.PathOf(it.Ai);
        var copy = _main.Library.Items.FirstOrDefault(i => i.SourceId == it.Id && i.IsAi);
        return copy?.PathOf(copy.Ai);
    }

    /// <summary>Add pieces: a whole folder or some files, to a style folder of Library\ (see MainViewModel.AddToLibrary).</summary>
    [RelayCommand]
    private async Task Add()
    {
        int how = Views.ChoiceWindow.Ask(Loc.T("Lib.AddHow"), [Loc.T("Lib.AddFolder"), Loc.T("Lib.AddFiles"), Loc.T("Common.Cancel")], accent: 0, cancel: 2);
        if (how is 0 or 1) await _main.AddToLibrary(folder: how == 0);
    }

    /// <summary>Pictures dropped on the library.</summary>
    public Task AddFiles(IReadOnlyList<string> files) => files.Count == 0 ? Task.CompletedTask : _main.AddToLibrary(false, files);

    /// <summary>After adding: the pieces added last first, nothing filtered.</summary>
    public void ShowAddedLast() { Search = ""; Filter = "all"; SortIndex = 4; Reload(); }

    // ---- the style folders (Library\diwani, Library\thuluth …): which one is shown
    public List<StyleOption> Styles => _main.StyleFolders.Select(f => new StyleOption(f, MainViewModel.StyleDisplay(f))).ToList();
    public StyleOption? SelectedStyle
    {
        get => Styles.FirstOrDefault(o => o.Folder == _main.CurrentStyle);
        set { if (value != null && value.Folder != _main.CurrentStyle) _main.SwitchStyle(value.Folder); }
    }

    /// <summary>Move to › / Copy to › on the ticked pieces (or this one); "New style folder…" makes one first.</summary>
    public void MoveTo(LibraryTile? tile, string? style, bool copy)
    {
        var list = tile != null && !tile.IsSelected ? new List<LibraryTile> { tile } : Tiles.Where(t => t.IsSelected).ToList();
        if (list.Count == 0) return;
        style ??= _main.NewStyleFolder();
        if (string.IsNullOrWhiteSpace(style)) return;
        _main.MovePieces(WithDrawings(list.Select(t => t.Item)), style, copy);
    }

    // ---- "Moved 12 pieces to Thuluth · Undo" for a few seconds
    [ObservableProperty] private string _undoText = "";
    private Action? _undo;
    private System.Windows.Threading.DispatcherTimer? _undoTimer;

    public void OfferUndo(string text, Action undo)
    {
        _undo = undo;
        UndoText = text;
        _undoTimer?.Stop();
        _undoTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _undoTimer.Tick += (_, _) => { _undoTimer?.Stop(); UndoText = ""; _undo = null; };
        _undoTimer.Start();
    }

    [RelayCommand]
    private void Undo()
    {
        var u = _undo;
        _undo = null;
        UndoText = "";
        _undoTimer?.Stop();
        u?.Invoke();
    }

    [RelayCommand] private void SetFilter(string? f) => Filter = f ?? "all";
}

// ====================================================================== Letters
public sealed record StyleOption(string Folder, string Name)
{
    public override string ToString() => Name;
}

public sealed partial class LetterCard : ObservableObject
{
    public required LetterGroup Group { get; init; }
    public string Letter => Group.Letter;
    public string Count => Group.Count.ToString("N0");
    public double Percent => Math.Min(100, Group.Count * 100.0 / LetterLibrary.Target);
    public string TestText => Group.TestCount > 0 ? Loc.F("Let.TestCount", Group.TestCount.ToString("N0")) : "";
    public string Forms => string.Join("  ·  ", Group.Forms.OrderByDescending(f => f.Value).Select(f => $"{Loc.T("Form." + (f.Key.Length > 0 ? f.Key : "isolated"))} {f.Value:N0}"));
    public ObservableCollection<BitmapSource> Samples { get; } = [];
}

/// <summary>A cut-out in the letter's page: its picture, where it came from, and its set (train / test).</summary>
public sealed partial class LetterSampleVm : ObservableObject
{
    public required LetterSampleInfo Info { get; init; }
    [ObservableProperty] private BitmapSource? _image;
    public bool IsTest => Info.Meta?.Split == "test";
    public bool IsBrush => Info.Meta?.SourceKind == "brush";
    public string Caption => Info.Meta is { } m ? $"#{m.SourceId}  ·  {Loc.T("Form." + (m.Form.Length > 0 ? m.Form : "isolated"))}" : "";
    public string Tip => Info.Meta is { } m ? $"{m.SourceText}\n{m.SourceFile}\nv{m.Engine} · schema {m.Schema} · {m.SourceKind} · {m.Split}" : Info.Png;
}

public sealed partial class LettersViewModel(MainViewModel main) : ObservableObject
{
    public ObservableCollection<LetterCard> Cards { get; } = [];
    public ObservableCollection<LetterSampleVm> Detail { get; } = [];
    [ObservableProperty] private LetterCard? _selected;
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private string _outdatedText = "";
    [ObservableProperty] private bool _hasOutdated;
    /// <summary>A letter typed (م), or its name: only its card shows.</summary>
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _countText = "";
    partial void OnSearchChanged(string value) => Refresh();

    public void Refresh()
    {
        var keep = Selected?.Letter;
        Cards.Clear();
        Selected = null;
        var q = (Search ?? "").Trim();
        var groups = main.Letters.Groups();
        CountText = Loc.F("Let.CountN", groups.Sum(g => g.Samples.Count).ToString("N0"));
        foreach (var g in groups)
        {
            if (q.Length > 0 && !q.Contains(g.Letter, StringComparison.Ordinal) && !g.Letter.Contains(q, StringComparison.Ordinal)) continue;
            var card = new LetterCard { Group = g };
            Cards.Add(card);
            var paths = g.Samples.Take(6).ToList();
            _ = Task.Run(() =>
            {
                var imgs = paths.Select(p => Images.Load(p, 120)).Where(i => i != null).ToList();
                Application.Current?.Dispatcher.BeginInvoke(() => { foreach (var i in imgs) card.Samples.Add(i!); });
            });
        }
        IsEmpty = Cards.Count == 0;
        int old = main.Letters.CountOutdated(DataVersion.Engine);
        HasOutdated = old > 0;
        OutdatedText = Loc.F("Let.Outdated", old.ToString("N0"));
        if (keep != null) Selected = Cards.FirstOrDefault(c => c.Letter == keep);
    }

    partial void OnSelectedChanged(LetterCard? value)
    {
        Detail.Clear();
        if (value == null) return;
        foreach (var p in value.Group.Samples.Take(400))
        {
            var vm = new LetterSampleVm { Info = LetterLibrary.Info(p) };
            Detail.Add(vm);
            _ = Task.Run(() =>
            {
                var img = Images.Load(p, 200);
                if (img != null) Application.Current?.Dispatcher.BeginInvoke(() => vm.Image = img);
            });
        }
    }

    [RelayCommand] private void Show(LetterCard? card) => Selected = card;
    [RelayCommand] private void Back() => Selected = null;
    [RelayCommand] private void Start() => main.Go(main.Annotate);

    /// <summary>Opens the piece of this cut-out in Letter Segmentation (to redo the letter).</summary>
    [RelayCommand] private void OpenSource(LetterSampleVm? s) { if (s?.Info.Meta is { } m) main.OpenAnnotate(m.SourceId); }

    [RelayCommand]
    private void Delete(LetterSampleVm? s)
    {
        if (s == null || !Dialogs.Confirm(Loc.T("Let.DeleteAsk"))) return;
        main.DeleteLetter(s.Info);
        Refresh();
    }

    [RelayCommand]
    private void Rebuild()
    {
        if (!Dialogs.Confirm(Loc.T("Let.RebuildAsk"))) return;
        var n = main.RebuildLetters();
        Refresh();
        Dialogs.Info(Loc.F("Let.Rebuilt", n.ToString("N0")));
    }
}

// ====================================================================== Library ▸ Tashkeel / Ornaments
/// <summary>A tashkeel or ornament drawn in a piece (its cut-out in Letters\diacritic or Letters\ornament).</summary>
public sealed partial class MarkTile : ObservableObject
{
    public required LetterSampleInfo Info { get; init; }
    [ObservableProperty] private BitmapSource? _image;
    /// <summary>The piece it came from (and the letter of a tashkeel).</summary>
    public string Caption => Info.Meta is { } m
        ? (m.Form != "ornament" && m.Letter.Length > 0 ? $"{m.SourceText}  ·  {m.Letter}" : m.SourceText)
        : Path.GetFileNameWithoutExtension(Info.Png);
    public string Tip => Info.Meta is { } m ? $"#{m.SourceId} · {m.SourceText}" : "";
}

/// <summary>
/// Library ▸ Tashkeel and Library ▸ Ornaments: every shape the user marked as tashkeel (tool 7) or ornament (tool 8), from all
/// the pieces, newest first; a search by the piece's text; a double click opens its piece with the shape picked.
/// </summary>
public sealed partial class MarksViewModel(MainViewModel main, string kind) : ObservableObject
{
    public string Kind => kind;
    public string Sub => Loc.T(kind == "diacritic" ? "Marks.TashkeelSub" : "Marks.OrnamentsSub");
    public ObservableCollection<MarkTile> Tiles { get; } = [];
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private bool _isEmpty;
    private List<LetterSampleInfo> _all = [];
    private CancellationTokenSource? _loading;

    public void Refresh()
    {
        _all = [];
        try
        {
            var dir = Path.Combine(main.Letters.Folder, kind);
            if (Directory.Exists(dir))
                _all = new DirectoryInfo(dir).GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => LetterLibrary.Info(f.FullName)).ToList();
        }
        catch { }
        OnPropertyChanged(nameof(Sub));
        Fill();
    }

    partial void OnSearchChanged(string value) => Fill();

    private void Fill()
    {
        _loading?.Cancel();
        _loading = new CancellationTokenSource();
        var ct = _loading.Token;
        Tiles.Clear();
        var q = (Search ?? "").Trim();
        var list = _all.Where(i => q.Length == 0 || (i.Meta?.SourceText ?? "").Contains(q, StringComparison.Ordinal) || (i.Meta?.Letter ?? "") == q).ToList();
        CountText = Loc.F("Marks.Count", list.Count.ToString("N0"));
        IsEmpty = list.Count == 0;
        foreach (var info in list.Take(800))
        {
            var tile = new MarkTile { Info = info };
            Tiles.Add(tile);
            _ = Task.Run(() =>
            {
                if (ct.IsCancellationRequested) return;
                var img = Images.Load(info.Png, 200);
                if (img != null && !ct.IsCancellationRequested) Application.Current?.Dispatcher.BeginInvoke(() => tile.Image = img);
            }, ct);
        }
    }

    /// <summary>The piece of the shape opens in Knowledge Studio, the shape picked.</summary>
    [RelayCommand]
    private void Open(MarkTile? t)
    {
        if (t?.Info.Meta is not { } m) return;
        main.OpenAnnotate(m.SourceId);
        int order = m.Strokes?.FirstOrDefault()?.Order ?? 0;
        main.Annotate.PickByOrder(order, kind);
    }
}

// ====================================================================== Settings
/// <summary>A colour square of the accent palette (Settings → Appearance).</summary>
public sealed partial class AccentSwatch : ObservableObject
{
    public required string Hex { get; init; }
    public Brush Brush => new SolidColorBrush((Color)ColorConverter.ConvertFromString(Hex));
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private bool _loading;

    /// <summary>The NEURAINK colours first, then the Windows accent palette.</summary>
    /// <summary>What the program opens on: home | last.</summary>
    public string StartPage
    {
        get => _main.Settings.StartPage;
        set { if (value is "home" or "last") { _main.Settings.StartPage = value; _main.SaveSettings(); OnPropertyChanged(); } }
    }

    public static readonly string[] BrandColors = ["#7C5CFF", "#5B8CFF", "#00B7C3", "#10B981", "#C9A227", "#F59E0B", "#F43F5E", "#E3008C"];

    public List<AccentSwatch> AccentPalette { get; } =
        BrandColors.Concat(AccentService.Palette).Distinct(StringComparer.OrdinalIgnoreCase).Select(h => new AccentSwatch { Hex = h }).ToList();
    public ObservableCollection<AccentSwatch> RecentAccents { get; } = [];
    public bool HasRecentAccents => RecentAccents.Count > 0;

    [ObservableProperty] private bool _isArabic;
    [ObservableProperty] private bool _isLight;

    // ---- keyboard shortcuts (moved here from the studio's side panel): a list that opens, with a search
    [ObservableProperty] private bool _shortcutsOpen;
    [ObservableProperty] private string _shortcutSearch = "";
    public ObservableCollection<ShortcutRow> Shortcuts { get; } = [];
    private static readonly (string Keys, string Desc)[] AllShortcuts =
    [
        ("Ctrl+N", "Menu.New"), ("Ctrl+O", "Menu.Open"), ("Ctrl+S", "Menu.Save"), ("Shift+Ctrl+S", "Menu.SaveAs"), ("Shift+Ctrl+P", "Menu.Place"),
        ("Ctrl+W", "Menu.Close"), ("Alt + ← · →", "Key.History"),
        ("Ctrl+E", "Menu.ExportDots"), ("Ctrl+A · Shift+Ctrl+A", "Key.SelectAll"), ("Ctrl+C · Ctrl+X · Ctrl+V", "Key.Clipboard"),
        ("Shift+Ctrl+V", "Key.PasteInPlace"), ("Ctrl+F · Ctrl+B", "Key.PasteFrontBack"), ("Alt + Drag (Selection)", "Key.AltCopy"),
        ("← ↑ → ↓ · Shift", "Key.Arrows"), ("Shift · Alt · ↑ ↓ (Shapes)", "Key.ShapeKeys"),
        ("Click / Drag", "Key.Pen"), ("Space", "Key.Space"), ("Enter", "Key.Enter"), ("Backspace", "Key.Back"),
        ("Ctrl+Z · Ctrl+Shift+Z", "Key.Undo"), ("Tab", "Key.Tab"), ("S", "Key.S"), ("1 – 8", "Key.Num"),
        ("Ctrl+Wheel", "Key.Wheel"), ("Shift", "Key.Shift"), ("Alt + Wheel", "Key.AltWheel"), ("Alt + Drag", "Key.AltDrag"),
        ("X + Wheel", "Key.XWheel"), ("[ · ]", "Key.Brackets"), ("Ctrl + Wheel (drawing)", "Key.Taper"), ("Ctrl + Drag (drawing)", "Key.TaperDrag"),
        ("Ctrl + Click", "Key.CtrlClick"), ("Delete", "Key.Delete"), ("Ctrl+Tab · Ctrl+W", "Key.Tabs"), ("Right click", "Key.RightClick"),
        ("Ctrl+G · Shift+Ctrl+G", "Key.Group"), ("Ctrl + R", "Key.Rulers"), ("Ctrl + ;", "Key.Guides"),
    ];

    private void LoadShortcuts()
    {
        Shortcuts.Clear();
        var q = ShortcutSearch.Trim();
        foreach (var (keys, desc) in AllShortcuts)
        {
            var text = Loc.T(desc);
            if (q.Length > 0 && !text.Contains(q, StringComparison.OrdinalIgnoreCase) && !keys.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            Shortcuts.Add(new ShortcutRow(keys, text));
        }
    }

    partial void OnShortcutSearchChanged(string value) => LoadShortcuts();

    // ---- the keys of the tools: the user gives each tool its key (like Illustrator's Edit ▸ Keyboard Shortcuts)
    public ObservableCollection<ToolKeyRow> ToolKeyRows { get; } = [];
    [ObservableProperty] private string _toolKeyNote = "";

    public void LoadToolKeys()
    {
        ToolKeyRows.Clear();
        foreach (var t in ToolKeys.Tools)
            ToolKeyRows.Add(new ToolKeyRow { Id = t.Id, Title = Loc.T(t.TitleKey), Keys = ToolKeys.Display(ToolKeys.Get(_main.Settings, t.Id)) });
    }

    /// <summary>A key pressed for a tool (Backspace / Delete: no key). Returns false for a key the studio keeps for itself.</summary>
    public bool AssignToolKey(ToolKeyRow row, System.Windows.Input.Key key, System.Windows.Input.ModifierKeys mods)
    {
        string gesture;
        if (key is System.Windows.Input.Key.Back or System.Windows.Input.Key.Delete) gesture = "";
        else
        {
            if (ToolKeys.IsReserved(key)) { ToolKeyNote = Loc.T("Keys.Reserved"); return false; }
            if (ToolKeys.Gesture(key, mods) is not { } g) return false;
            gesture = g;
        }
        var other = ToolKeys.Assign(_main.Settings, row.Id, gesture);
        _main.SaveSettings();
        ToolKeyNote = other != null ? Loc.F("Keys.Moved", ToolKeys.Display(gesture), Loc.T("ToolName." + other)) : "";
        LoadToolKeys();
        return true;
    }

    [RelayCommand]
    private void ResetToolKeys()
    {
        _main.Settings.ToolKeys.Clear();
        _main.SaveSettings();
        ToolKeyNote = "";
        LoadToolKeys();
    }

    /// <summary>How far the arrow keys move what is picked (picture pixels), like Illustrator's Keyboard Increment.</summary>
    public string NudgeStepText
    {
        get => _main.Settings.NudgeStep.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            var t = Views.ShapeOptionsWindow.Digits(value);
            if (double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 && v <= 500)
            {
                _main.Settings.NudgeStep = v;
                _main.SaveSettings();
            }
            OnPropertyChanged();
        }
    }
    [RelayCommand] private void ToggleShortcuts() { ShortcutsOpen = !ShortcutsOpen; if (ShortcutsOpen) { LoadShortcuts(); LoadToolKeys(); } }

    /// <summary>The brightness of the program, like Illustrator's: our Dark and Light, and its three grey levels.</summary>
    public ObservableCollection<ThemeChoice> Themes { get; } = [];

    [RelayCommand]
    private void PickTheme(ThemeChoice? t)
    {
        if (t == null) return;
        foreach (var x in Themes) x.IsSelected = x == t;
        _main.Settings.Theme = t.Theme;
        ThemeService.Apply(t.Theme);
        _main.SaveSettings();
    }
    [ObservableProperty] private bool _useWindowsAccent;
    [ObservableProperty] private bool _appearanceOpen;
    [ObservableProperty] private string _databasePath = "";
    [ObservableProperty] private bool _databaseOk;
    [ObservableProperty] private bool _databaseIncomplete;
    [ObservableProperty] private string _databaseStatus = "";
    [ObservableProperty] private string _libraryStatus = "";
    [ObservableProperty] private string _style = "";
    [ObservableProperty] private bool _showOriginal;
    public string AccentHex { get; private set; } = "";
    public string Version => _main.VersionText;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        _loading = true;
        var s = main.Settings;
        IsArabic = s.Language == AppLanguage.Arabic;
        IsLight = ThemeService.IsLightTheme(s.Theme);
        foreach (var t in new[] { AppTheme.Dark, AppTheme.Charcoal, AppTheme.Graphite, AppTheme.Silver, AppTheme.Light })
            Themes.Add(new ThemeChoice(t) { IsSelected = t == s.Theme });
        AppearanceOpen = s.AppearanceOpen;
        RefreshDatabase();
        Style = s.Style;
        ShowOriginal = s.ShowOriginal;
        LoadAccent();
        _loading = false;
    }

    private void LoadAccent()
    {
        var a = _main.Settings.Accent ?? "auto";
        _loading = true;
        UseWindowsAccent = a.Equals("auto", StringComparison.OrdinalIgnoreCase);
        _loading = false;
        AccentHex = UseWindowsAccent ? "" : a.ToUpperInvariant();
        RecentAccents.Clear();
        foreach (var h in _main.Settings.RecentAccents.Take(6)) RecentAccents.Add(new AccentSwatch { Hex = h });
        OnPropertyChanged(nameof(HasRecentAccents));
        foreach (var sw in AccentPalette.Concat(RecentAccents))
            sw.IsSelected = !UseWindowsAccent && string.Equals(sw.Hex, AccentHex, StringComparison.OrdinalIgnoreCase);
    }

    private void SetAccent(string accent)
    {
        _main.Settings.Accent = accent;
        if (!accent.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var list = _main.Settings.RecentAccents;
            list.RemoveAll(x => string.Equals(x, accent, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, accent.ToUpperInvariant());
            if (list.Count > 6) list.RemoveRange(6, list.Count - 6);
        }
        _main.SaveSettings();
        ThemeService.ApplyAccent(accent);
        LoadAccent();
    }

    partial void OnUseWindowsAccentChanged(bool value)
    {
        if (_loading) return;
        SetAccent(value ? "auto" : (_main.Settings.RecentAccents.FirstOrDefault() ?? BrandColors[0]));
    }

    [RelayCommand] private void PickAccent(AccentSwatch? swatch) { if (swatch != null) SetAccent(swatch.Hex); }

    [RelayCommand]
    private void CustomAccent()
    {
        Color? initial = null;
        try { if (AccentHex.Length > 0) initial = (Color)ColorConverter.ConvertFromString(AccentHex); } catch { }
        if (ColorPicker.Pick(initial) is { } c) SetAccent($"#{c.R:X2}{c.G:X2}{c.B:X2}");
    }

    [RelayCommand]
    private void ToggleAppearance()
    {
        AppearanceOpen = !AppearanceOpen;
        _main.Settings.AppearanceOpen = AppearanceOpen;
        _main.SaveSettings();
    }

    partial void OnIsArabicChanged(bool value)
    {
        if (_loading) return;
        _main.Settings.Language = value ? AppLanguage.Arabic : AppLanguage.English;
        LanguageService.Apply(_main.Settings.Language);
        _main.SaveSettings();
        _main.Dashboard.Refresh();
        _main.LibraryPage.Reload();
    }



    partial void OnShowOriginalChanged(bool value)
    {
        if (_loading) return;
        _main.Settings.ShowOriginal = value;
        _main.SaveSettings();
    }

    /// <summary>Path, completeness and library of the database (shown in Settings › Database).</summary>
    public void RefreshDatabase()
    {
        var db = _main.Database;
        DatabasePath = db.IsSet ? db.Root : Loc.T("Db.NotSet");
        DatabaseOk = db.IsComplete;
        DatabaseIncomplete = db.Exists && !db.IsComplete;
        DatabaseStatus = !db.IsSet ? Loc.T("Db.NotSet") : !db.Exists ? Loc.T("Db.NotFound")
            : db.IsComplete ? Loc.T("Db.Ok") : Loc.F("Db.Incomplete", string.Join("  ", db.Missing()));
        var lib = _main.Library;
        LibraryStatus = lib.Found ? Loc.F("Db.LibraryAt", lib.Items.Count.ToString("N0"), lib.Folder) : Loc.T("Db.NoLibrary");
    }

    [RelayCommand]
    private void ChangeDatabase()
    {
        _main.ChooseDatabase();
        RefreshDatabase();
    }

    [RelayCommand]
    private void CreateMissing()
    {
        try { _main.Database.CreateMissing(); }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
        _main.ReloadAll();
        RefreshDatabase();
    }

    [RelayCommand] private void OpenDatabase() { if (_main.Database.Exists) Shell.ShowInFolder(_main.Database.Root); }
    [RelayCommand] private void OpenLibrary() { if (_main.Library.Found) Shell.ShowInFolder(_main.Library.Folder); }

    [RelayCommand]
    private void SaveStyle()
    {
        _main.Settings.Style = (Style ?? "").Trim();
        _main.SaveSettings();
        _main.ReloadAll();
        RefreshDatabase();
    }
}

/// <summary>One brightness level of the program (a swatch in Settings, like Illustrator's User Interface brightness).</summary>
public sealed partial class ThemeChoice : ObservableObject
{
    public AppTheme Theme { get; }
    public ThemeChoice(AppTheme theme) => Theme = theme;
    public System.Windows.Media.SolidColorBrush Swatch => new(ThemeService.BackgroundOf(Theme));
    public string Name => Loc.T("Theme." + Theme);
    [ObservableProperty] private bool _isSelected;
}

public sealed record ShortcutRow(string Keys, string Text);

/// <summary>A tool and its key in Settings ▸ Keyboard shortcuts (a click on the key, then the new key).</summary>
public sealed partial class ToolKeyRow : ObservableObject
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Keys { get; init; }
    [ObservableProperty] private bool _isCapturing;
}
