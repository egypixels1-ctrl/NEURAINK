using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Neuraink.App.Services;
using Neuraink.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Neuraink.App.ViewModels;

public sealed partial class ChipVm : ObservableObject
{
    public required LetterChip Chip { get; init; }
    public required Color Color { get; init; }
    public string Letter => Chip.Ch;
    public string FormText => Loc.T("Form." + Arabic.FormKey(Chip.Form));
    public Brush ColorBrush => new SolidColorBrush(Color);
    /// <summary>The colour on the dark panels: a black letter (the first one) shows light grey there, black on the paper.</summary>
    public Color UiColor => Color.R * 0.3 + Color.G * 0.59 + Color.B * 0.11 < 60 ? Color.FromRgb(0xC8, 0xC8, 0xC8) : Color;
    public Brush UiBrush => new SolidColorBrush(UiColor);
    public Brush SoftBrush => new SolidColorBrush(Color.FromArgb(64, UiColor.R, UiColor.G, UiColor.B));
    /// <summary>First letter of a new word: a small gap before it.</summary>
    public Thickness Gap => Chip.Index > 0 && Chip.Word > 0 && IsFirstOfWord ? new Thickness(14, 0, 0, 0) : new Thickness(0);
    public bool IsFirstOfWord { get; init; }
    /// <summary>The word the letter is in (for the tooltip).</summary>
    public string Word { get; init; } = "";
    /// <summary>"ل · initial · word سلمى" (a word of one letter: "و · isolated").</summary>
    public string Tip => Word.Length > 1 ? $"{Letter} · {FormText} · {Loc.F("Chip.Word", Word)}" : $"{Letter} · {FormText}";
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isDone;
}

/// <summary>The letters of one word: a row of the Letters list.</summary>
public sealed class ChipWord
{
    public List<ChipVm> Chips { get; } = [];
}

/// <summary>An anchor of the pen tool (Illustrator style): a click makes a corner, a drag pulls out its two handles.</summary>
public sealed class PenNode
{
    public Point A { get; set; }
    public Point? In { get; set; }
    public Point? Out { get; set; }
}

/// <summary>A row of the Brushes panel.</summary>
public sealed partial class BrushItem : ObservableObject
{
    public required BrushTip Tip { get; init; }
    public required int Index { get; init; }
    public string Name => Group?.Name ?? Tip.Name;
    /// <summary>A group's row (its name, the arrow that folds it) instead of a brush.</summary>
    public BrushGroup? Group { get; init; }
    public bool IsGroup => Group != null;
    public bool IsBrush => Group == null;
    public bool IsFolded => Group?.Folded ?? false;
    /// <summary>A brush inside a group (shown a little to the right).</summary>
    public bool InGroup { get; init; }
    /// <summary>Pinned to its place in the list (Pin / Unpin).</summary>
    public bool IsPinned => Group == null && Tip.Pin != null;
    public string PinText => Loc.T(IsPinned ? "Brushes.Unpin" : "Brushes.Pin");
    /// <summary>Picked with Ctrl + right click (to be grouped).</summary>
    [ObservableProperty] private bool _isMarked;
    /// <summary>A brush dragged over a group's row goes into it (a frame shows).</summary>
    [ObservableProperty] private bool _dropInto;
    /// <summary>The angle, from the brush's settings (not from its name).</summary>
    public string AngleText => Tip.Roundness >= 0.99 ? "●" : $"{Tip.Angle:0}°";
    [ObservableProperty] private bool _isRenaming;
    [ObservableProperty] private string _editName = "";
    public void Refresh() { OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(AngleText)); OnPropertyChanged(nameof(Angle)); OnPropertyChanged(nameof(Details)); OnPropertyChanged(nameof(Roundness)); }
    public double Angle => Tip.Angle;
    public double Roundness => Tip.Roundness;
    public string Details => $"{Tip.Angle:0}° · {Tip.Roundness * 100:0}% · {Tip.Size:0} · {Tip.Opacity * 100:0}%";
    [ObservableProperty] private bool _isSelected;
    /// <summary>Right click › Delete: not for the last brush.</summary>
    public bool CanDelete { get; init; } = true;
    /// <summary>A brush dragged over this one lands above / below it (a line shows where).</summary>
    [ObservableProperty] private bool _dropAbove;
    [ObservableProperty] private bool _dropBelow;
}

/// <summary>Result of the Brush Options window.</summary>
public sealed record BrushEdit(BrushTip Tip, bool Delete);

/// <summary>The work saved for undo: the regions and strokes, the open pen path, the letter, the tool and the text.</summary>
public sealed record Snapshot(string Segments, List<PenNode> Drawing, int Active, string Tool, string Text, string Brushes = "", int BrushIndex = 0,
    string? Pictures = null, List<double>? GuidesH = null, List<double>? GuidesV = null);

/// <summary>
/// A piece open in a tab (like Illustrator documents): each tab keeps its own work, undo history, zoom and scroll while
/// another one is in front.
/// </summary>
public sealed partial class DocTab : ObservableObject
{
    [ObservableProperty] private int _id;
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private bool _isActive;
    /// <summary>Zoom of the picture (1 = 100 %); 0 = fit it when shown.</summary>
    [ObservableProperty] private double _zoom;
    [ObservableProperty] private string _fileInfo = "";
    /// <summary>The .ai document this tab was saved to or opened from (Ctrl+S writes it again).</summary>
    public string? DocumentPath { get; set; }
    /// <summary>A document opened where its work was: the middle of the view to show (once).</summary>
    public Point? Center { get; set; }
    public double ScrollH { get; set; }
    public double ScrollV { get; set; }
    public string IdText => $"#{Id}";
    public string ZoomText => Zoom > 0 ? $"@ {Zoom * 100:0}%" : "";
    partial void OnIdChanged(int value) => OnPropertyChanged(nameof(IdText));
    partial void OnZoomChanged(double value) => OnPropertyChanged(nameof(ZoomText));

    // the work kept while another tab is in front (null: not opened yet — read from the disk)
    internal Annotation? Ann { get; set; }
    internal List<PenNode> Drawing { get; set; } = [];
    internal Stack<Snapshot> Undo { get; } = new();
    internal Stack<Snapshot> Redo { get; } = new();
    internal Stack<int> History { get; } = new();
    internal int Active { get; set; }
    internal string Tool { get; set; } = "letter";
    internal int StrokeOrder { get; set; }
}

public sealed class SegmentRow
{
    public required Segment Segment { get; init; }
    public required Brush Brush { get; init; }
    public required string Label { get; init; }
}

public sealed partial class ToolItem : ObservableObject
{
    [ObservableProperty] private bool _isActive;
    public required string Key { get; init; }
    public required string Shortcut { get; init; }
    public required Brush Brush { get; init; }
    public string Title => Loc.T("Tool." + Key);
}

/// <summary>
/// Letter segmentation of one piece: the text is split into letters with their forms; for each letter the user
/// outlines the body (and dots), then clicks the entry and exit joins; ornaments / frames / signatures can be excluded.
/// </summary>
public sealed partial class AnnotateViewModel : ObservableObject
{
    public static readonly Color ExcludeColor = Color.FromRgb(0xFF, 0x5D, 0x5D);
    public static readonly Color EntryColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
    public static readonly Color ExitColor = Color.FromRgb(0xFF, 0xA5, 0x3D);
    public static readonly Color OrnamentColor = Color.FromRgb(0xE8, 0xB9, 0x3A);
    public static readonly Color DiacriticColor = Color.FromRgb(0x4F, 0xC3, 0xF7);

    /// <summary>Calligraphic brush presets (angle / roundness), like the user's Illustrator brushes.</summary>
    public static readonly BrushTip[] Presets =
    [
        new() { Name = "●", Angle = 0, Roundness = 1 },
        new() { Name = "45°", Angle = 45, Roundness = 0.2 },
        new() { Name = "50°", Angle = 50, Roundness = 0.2 },
        new() { Name = "55°", Angle = 55, Roundness = 0.2 },
        new() { Name = "60°", Angle = 60, Roundness = 0.2 },
        new() { Name = "65°", Angle = 65, Roundness = 0.2 },
        new() { Name = "70°", Angle = 70, Roundness = 0.2 },
        new() { Name = "75°", Angle = 75, Roundness = 0.2 },
        new() { Name = "80°", Angle = 80, Roundness = 0.2 },
        new() { Name = "85°", Angle = 85, Roundness = 0.2 },
        new() { Name = "90°", Angle = 90, Roundness = 0.2 },
        new() { Name = "136°", Angle = 136, Roundness = 0.2 },
    ];

    private readonly MainViewModel _main;
    private Stack<int> _history = new();
    private bool _settingText;

    /// <summary>Design Mode (File ▸ New Document): one's own documents — no letters, no segmentation, colours of one's own; never training data.</summary>
    public bool IsDesign { get; }
    public bool IsKnowledge => !IsDesign;

    public AnnotateViewModel(MainViewModel main, bool design = false)
    {
        _main = main;
        IsDesign = design;
        Tools =
        [
            new ToolItem { Key = "letter", Shortcut = "1", Brush = Frozen(ThemeService.AccentColor) },
            new ToolItem { Key = "dots", Shortcut = "2", Brush = Frozen(ThemeService.AccentColor, 0.55) },
            new ToolItem { Key = "entry", Shortcut = "3", Brush = Frozen(EntryColor) },
            new ToolItem { Key = "exit", Shortcut = "4", Brush = Frozen(ExitColor) },
            new ToolItem { Key = "exclude", Shortcut = "5", Brush = Frozen(ExcludeColor) },
            new ToolItem { Key = "brush", Shortcut = "6", Brush = Frozen(ThemeService.AccentColor) },
            new ToolItem { Key = "diacritic", Shortcut = "7", Brush = Frozen(DiacriticColor) },
            new ToolItem { Key = "ornament", Shortcut = "8", Brush = Frozen(OrnamentColor) },
        ];
        Tools[0].IsActive = true;
        LoadBrushes();
        if (design) _tool = "brush";
        LoadColors();
        LanguageService.Changed += () => { if (Item != null) { RebuildChips(); UpdateHint(); } };
    }

    // ------------------------------------------------------------------ state
    public LibraryItem? Item { get; private set; }
    public Annotation Ann { get; private set; } = new();
    public List<PenNode> Drawing { get; } = [];
    public List<ToolItem> Tools { get; }
    public ObservableCollection<ChipVm> Chips { get; } = [];
    /// <summary>The Letters list: one row per word (a letter alone, like «و», is a row of its own).</summary>
    public ObservableCollection<ChipWord> ChipWords { get; } = [];
    public RangeCollection<SegmentRow> Segments { get; } = [];

    [ObservableProperty] private BitmapSource? _image;
    [ObservableProperty] private BitmapSource? _original;
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private string _tool = "letter";
    [ObservableProperty] private int _active;
    [ObservableProperty] private string _hint = "";
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _fileInfo = "";
    [ObservableProperty] private bool _hasItem;
    [ObservableProperty] private bool _nothingLeft;
    [ObservableProperty] private string _toast = "";
    /// <summary>This piece belongs to the test set: never trained on, used to measure the model.</summary>
    public bool IsTestSet
    {
        get => (string.IsNullOrEmpty(Ann.Split) ? DataVersion.SplitFor(Ann.Text) : Ann.Split) == "test";
        set { Ann.Split = value ? "test" : "train"; OnPropertyChanged(); }
    }
    public bool ShowOriginal => !IsDesign && _main.Settings.ShowOriginal && Original != null;

    /// <summary>Raised when the drawing must be repainted.</summary>
    public event Action? Redraw;
    /// <summary>Raised when a new picture is opened (zoom to fit).</summary>
    public event Action? Opened;

    private static Brush Frozen(Color c, double opacity = 1)
    {
        var b = new SolidColorBrush(c) { Opacity = opacity };
        b.Freeze();
        return b;
    }

    /// <summary>The colour of a letter: the first is pure black (like ink), the next ones each their own hue.</summary>
    public static Color ChipColor(int i)
    {
        if (i == 0) return Colors.Black;
        double h = (i * 67 + 200) % 360 / 60.0, s = 0.85, l = 0.58;
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch
        {
            < 1 => (c, x, 0d), < 2 => (x, c, 0d), < 3 => (0d, c, x), < 4 => (0d, x, c), < 5 => (x, 0d, c), _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    public Color ColorOf(Segment s) => IsDesign ? FillOf(s) ?? StrokeOf(s) ?? Colors.Black : s.Kind switch { "exclude" => ExcludeColor, "ornament" => OrnamentColor, "diacritic" => DiacriticColor, _ => ChipColor(s.Chip) };

    // ------------------------------------------------------------------ tabs (like Illustrator documents)
    public ObservableCollection<DocTab> Tabs { get; } = [];
    [ObservableProperty] private DocTab? _currentTab;
    /// <summary>Every tab is closed.</summary>
    [ObservableProperty] private bool _noTabs;
    partial void OnNoTabsChanged(bool value) { if (value && IsDesign) OnPropertyChanged(nameof(RecentDesigns)); }

    /// <summary>Design Mode with no document: the last five of its documents (a click opens one).</summary>
    public IReadOnlyList<HomeWork> RecentDesigns => IsDesign ? _main.Home.RecentOf("design", 5) : Array.Empty<HomeWork>();

    [RelayCommand] private void OpenRecentDesign(HomeWork? w) => _main.Home.OpenCommand.Execute(w);
    [RelayCommand] private void OpenFileHere() => _main.FileOpenCommand.Execute(null);
    /// <summary>The view writes its zoom and scroll into the tab before another one comes to the front.</summary>
    public event Action<DocTab>? SavingView;

    partial void OnCurrentTabChanged(DocTab? value)
    {
        foreach (var t in Tabs) t.IsActive = t == value;
    }

    private Stack<Snapshot> _undo = new(), _redo = new();

    private DocTab NewTab(int id) => new()
    {
        Id = id, Text = _main.GetItem(id)?.Text ?? "",
        DocumentPath = IsDesign ? _main.Artboards.Get(id)?.DocumentPath : null,
    };

    /// <summary>The work of the tab in front is kept in it (another tab comes to the front).</summary>
    private void Stash()
    {
        EndNudge();
        if (CurrentTab is not { } t) return;
        SavingView?.Invoke(t);
        if (Item == null) return;
        t.Ann = Ann;
        t.Drawing = Drawing.Select(d => new PenNode { A = d.A, In = d.In, Out = d.Out }).ToList();
        t.Active = Active;
        t.Tool = Tool;
        t.StrokeOrder = _strokeOrder;
        CurrentStroke.Clear();
        SelectedOrder = 0;
    }

    /// <summary>Brings a tab to the front, with its work as it was left.</summary>
    [RelayCommand]
    public void Activate(DocTab? tab)
    {
        if (tab == null || tab == CurrentTab) return;
        Stash();
        CurrentTab = tab;
        Load(tab.Id, remember: false, keep: true);
        SaveTabs();
    }

    /// <summary>Opens a piece in a new tab (or brings its tab to the front).</summary>
    public void OpenInNewTab(int id)
    {
        if (Tabs.FirstOrDefault(t => t.Id == id) is { } open) { Activate(open); return; }
        if (_main.GetItem(id) == null) return;
        Stash();
        var tab = NewTab(id);
        int at = CurrentTab != null ? Tabs.IndexOf(CurrentTab) + 1 : Tabs.Count;
        Tabs.Insert(Math.Clamp(at, 0, Tabs.Count), tab);
        CurrentTab = tab;
        NoTabs = false;
        Load(id, remember: false, keep: false);
        SaveTabs();
    }

    /// <summary>Asks Save / Don't save / Cancel for a tab with unsaved changes (true, false, null).</summary>
    public Func<string, bool?>? AskSaveDialog { get; set; }

    [RelayCommand]
    public void CloseTab(DocTab? tab)
    {
        tab ??= CurrentTab;
        if (tab == null) return;
        if (tab.IsDirty)
        {
            if (tab != CurrentTab) Activate(tab);
            var answer = AskSaveDialog?.Invoke(Loc.F("Tabs.AskSave", tab.Text.Length > 0 ? tab.Text : tab.IdText)) ?? false;
            if (answer == null) return;
            if (answer == true && !SaveInPlace()) return;
        }
        int idx = Tabs.IndexOf(tab);
        bool front = tab == CurrentTab;
        if (front) { SavingView?.Invoke(tab); CurrentTab = null; }
        Tabs.Remove(tab);
        if (front)
        {
            if (Tabs.Count > 0) { CurrentTab = Tabs[Math.Clamp(idx, 0, Tabs.Count - 1)]; Load(CurrentTab.Id, remember: false, keep: true); }
            else ClearView(nothingLeft: false);
        }
        NoTabs = Tabs.Count == 0;
        SaveTabs();
        // the last document of Design Mode closed: back to Home (like Illustrator), the document first in its Recent
        if (IsDesign && Tabs.Count == 0 && _main.CurrentPage == this) _main.GoHomeCommand.Execute(null);
    }

    /// <summary>Ctrl+Tab / Ctrl+Shift+Tab.</summary>
    public void CycleTab(int step)
    {
        if (Tabs.Count < 2 || CurrentTab == null) return;
        int i = (Tabs.IndexOf(CurrentTab) + step + Tabs.Count) % Tabs.Count;
        Activate(Tabs[i]);
    }

    /// <summary>The open tabs are remembered (they open again with the program).</summary>
    private void SaveTabs()
    {
        if (IsDesign)
        {
            _main.Settings.DesignTabs = Tabs.Select(t => t.Id).ToList();
            _main.Settings.DesignActiveTab = CurrentTab?.Id ?? 0;
        }
        else
        {
            _main.Settings.OpenTabs = Tabs.Select(t => t.Id).ToList();
            _main.Settings.ActiveTab = CurrentTab?.Id ?? 0;
        }
        _main.SaveSettings();
    }

    /// <summary>First visit of the page: the tabs of the last session, else the next piece to segment.</summary>
    public void RestoreTabs()
    {
        if (Tabs.Count > 0) return;
        // each studio its own documents: the training artboards in Knowledge Studio, the documents in Design Mode
        var ids = IsDesign ? _main.Settings.DesignTabs : _main.Settings.OpenTabs;
        foreach (var id in ids.Where(i => _main.GetItem(i) != null && IsMine(i)).Distinct())
            Tabs.Add(NewTab(id));
        if (Tabs.Count == 0)
        {
            if (IsDesign) { NoTabs = true; return; }
            OpenNext(0);
            return;
        }
        var front = Tabs.FirstOrDefault(t => t.Id == (IsDesign ? _main.Settings.DesignActiveTab : _main.Settings.ActiveTab)) ?? Tabs[0];
        CurrentTab = front;
        NoTabs = false;
        Load(front.Id, remember: false, keep: false);
    }

    /// <summary>Whether a piece belongs in this studio (a Design Mode document only in Design Mode).</summary>
    private bool IsMine(int id) => id < ArtboardStore.FirstId ? !IsDesign : (_main.Artboards.Get(id)?.Design ?? false) == IsDesign;

    /// <summary>Pieces removed from the library: their tabs close (nothing to save — they are gone).</summary>
    public void Forget(IReadOnlyCollection<int> ids)
    {
        foreach (var t in Tabs.Where(t => ids.Contains(t.Id)).ToList()) { t.IsDirty = false; CloseTab(t); }
    }

    /// <summary>Unsaved tabs when the program closes: save them all, leave them, or stay. False = stay.</summary>
    public bool ConfirmClose()
    {
        Stash();
        var dirty = Tabs.Where(t => t.IsDirty && t.Ann != null).ToList();
        if (dirty.Count == 0) return true;
        var r = System.Windows.MessageBox.Show(Application.Current?.MainWindow!, Loc.F("Tabs.AskSaveAll", dirty.Count), "NEURAINK",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Cancel) return false;
        if (r == MessageBoxResult.Yes)
        {
            if (IsDesign)
            {
                // each document written to its .ai (asked where, when it has none yet)
                foreach (var t in dirty)
                {
                    Activate(t);
                    if (!SaveDesign(askPath: false)) return false;
                }
                return true;
            }
            foreach (var t in dirty)
                if (_main.GetItem(t.Id) is { } item && t.Ann is { Segments.Count: > 0 } ann) SaveWork(item, ann);
        }
        return true;
    }

    private void ClearView(bool nothingLeft)
    {
        Item = null; HasItem = false; NothingLeft = nothingLeft; Image = null; Original = null; _board = null; Pictures.Clear(); PictureSelection.Clear(); NotifyReference();
        Chips.Clear(); ChipWords.Clear(); Segments.Clear(); Drawing.Clear(); CurrentStroke.Clear();
        SelectedOrder = 0;
        Hint = "";
        Redraw?.Invoke();
    }

    // ------------------------------------------------------------------ open
    public void OpenNext(int after)
    {
        if (IsDesign)
        {
            // Design Mode has no "next piece": the documents open stay
            NoTabs = Tabs.Count == 0;
            if (NoTabs) ClearView(nothingLeft: false);
            return;
        }
        var others = Tabs.Where(t => t != CurrentTab).Select(t => t.Id).ToHashSet();
        var id = _main.NextToSegment(after, others);
        if (id is { } i) Open(i, remember: after != 0);
        else
        {
            if (CurrentTab != null) { Tabs.Remove(CurrentTab); CurrentTab = null; }
            if (Tabs.Count > 0) { CurrentTab = Tabs[0]; Load(CurrentTab.Id, remember: false, keep: true); ShowToast(Loc.T("Ann.None")); }
            else ClearView(nothingLeft: true);
            NoTabs = false;
            SaveTabs();
        }
    }

    /// <summary>Opens a piece in the tab in front (its tab comes to the front if it is open already).</summary>
    public void Open(int id, bool remember)
    {
        if (_main.GetItem(id) == null) return;
        if (Tabs.FirstOrDefault(t => t.Id == id) is { } open && open != CurrentTab) { Activate(open); return; }
        if (CurrentTab?.Id == id && Item?.Id == id) return;   // in front already (its unsaved work stays)
        if (CurrentTab == null)
        {
            CurrentTab = NewTab(id);
            Tabs.Add(CurrentTab);
        }
        else if (CurrentTab.Id != id && CurrentTab.IsDirty) { OpenInNewTab(id); return; }   // unsaved work stays in its tab
        NoTabs = false;
        Load(id, remember, keep: false);
        SaveTabs();
    }

    /// <summary>
    /// Shows a piece in the tab in front. <paramref name="keep"/>: the tab's own work (undo, pen path, letter, tool) as it
    /// was left; otherwise the piece is read from the disk.
    /// </summary>
    private void Load(int id, bool remember, bool keep)
    {
        var item = _main.GetItem(id);
        var tab = CurrentTab!;
        if (item == null) return;
        if (remember && Item != null && Item.Id != id) tab.History.Push(Item.Id);
        bool fresh = !keep || tab.Ann == null;
        if (!keep)
        {
            if (tab.Id != id) tab.Zoom = 0;
            tab.Undo.Clear(); tab.Redo.Clear();
            tab.IsDirty = false;
        }
        tab.Id = id;
        _history = tab.History;
        _undo = tab.Undo;
        _redo = tab.Redo;
        Item = item;
        if (!IsDesign && !keep) _main.RememberPiece(id);
        if (!keep) LastStrokeEnd = null;
        HasItem = true;
        NothingLeft = false;
        SelectedOrder = 0;
        Selection.Clear();
        CurvDraft.Clear();
        CurvPoint = -1;
        CurrentStroke.Clear();
        if (fresh)
        {
            Ann = _main.Annotations.Load(id) ?? new Annotation { Id = id, File = item.File, Text = item.Text };
            Ann.Id = id;
            Ann.File = item.File;
            if (string.IsNullOrWhiteSpace(Ann.Text)) Ann.Text = item.Text;
            PerfLog.Mark("annotation read");
        }
        else Ann = tab.Ann!;
        tab.Ann = Ann;
        tab.Text = Ann.Text;
        tab.FileInfo = item.File;
        Title = $"#{item.Id}";
        FileInfo = item.File;
        Drawing.Clear();
        if (!fresh) Drawing.AddRange(tab.Drawing.Select(d => new PenNode { A = d.A, In = d.In, Out = d.Out }));
        Image = Images.Load(item.PathOf(item.Png));
        PerfLog.Mark("page image");
        _board = item.IsArtboard ? _main.Artboards.Get(item.Id) : null;
        if (!keep) { CurrentFrame = 0; FrameFocus = false; }
        RefreshFrames();
        PerfLog.Mark("artboards");
        LoadPictures();
        PerfLog.Mark("pictures");
        AdjustReference = false;
        NotifyReference();
        Original = _main.Settings.ShowOriginal ? Images.Load(item.PathOf(item.Thumb), 320) : null;
        OnPropertyChanged(nameof(ShowOriginal));
        OnPropertyChanged(nameof(IsTestSet));
        _settingText = true;
        Text = Ann.Text;
        _settingText = false;
        RebuildChips();
        _strokeOrder = Ann.Segments.Count == 0 ? 0 : Ann.Segments.Max(x => x.Order);
        if (fresh)
        {
            var first = Chips.FirstOrDefault(c => !IsDone(c.Chip.Index));
            Active = first?.Chip.Index ?? 0;
            Tool = IsDesign ? "brush" : first == null ? "letter" : StepFor(first.Chip.Index);
        }
        else
        {
            Active = Math.Min(tab.Active, Math.Max(0, Chips.Count - 1));
            _restoring = true;
            Tool = tab.Tool;
            _restoring = false;
            OnPropertyChanged(nameof(IsBrushTool)); OnPropertyChanged(nameof(IsPenTool));
        }
        PerfLog.Mark("tool");
        Refresh();
        PerfLog.Mark("lists");
        Opened?.Invoke();
        PerfLog.Mark("opened");
    }

    private void RebuildChips()
    {
        Chips.Clear();
        ChipWords.Clear();
        if (IsDesign) return;   // a document's name is not letters to segment
        var letters = Arabic.Letters(Ann.Text);
        int lastWord = 0;
        var words = letters.GroupBy(l => l.Word).ToDictionary(g => g.Key, g => string.Concat(g.Select(x => x.Ch)));
        ChipWord? row = null;
        foreach (var l in letters)
        {
            var chip = new ChipVm { Chip = l, Color = ChipColor(l.Index), IsFirstOfWord = l.Word != lastWord, Word = words.GetValueOrDefault(l.Word, "") };
            Chips.Add(chip);
            if (row == null || chip.IsFirstOfWord) { row = new ChipWord(); ChipWords.Add(row); }
            row.Chips.Add(chip);
            lastWord = l.Word;
        }
    }

    partial void OnTextChanged(string value)
    {
        if (_settingText || Item == null) return;
        Checkpoint();
        Ann.Text = (value ?? "").Trim();
        if (CurrentTab != null) CurrentTab.Text = Ann.Text;
        var letters = Arabic.Letters(Ann.Text);
        // keep the regions that still match the same letter at the same place
        Ann.Segments = Ann.Segments.Where(s => s.Kind == "exclude" || (s.Chip >= 0 && s.Chip < letters.Count && letters[s.Chip].Ch == s.Letter)).ToList();
        foreach (var s in Ann.Segments.Where(s => s.Kind != "exclude")) s.Form = Arabic.FormKey(letters[s.Chip].Form);
        RebuildChips();
        Active = Math.Min(Active, Math.Max(0, Chips.Count - 1));
        Refresh();
    }

    // ------------------------------------------------------------------ helpers
    private Segment? Body(int chip) => Ann.Segments.FirstOrDefault(s => s.Kind == "letter" && s.Chip == chip);
    private LetterChip? ChipAt(int i) => i >= 0 && i < Chips.Count ? Chips[i].Chip : null;

    private bool HasStrokes(int chip) => Ann.Segments.Any(s => s.Kind == "stroke" && s.Chip == chip);

    public bool IsDone(int i)
    {
        if (HasStrokes(i)) return true;   // drawn with the brush: its joins are the stroke ends
        var b = Body(i);
        var c = ChipAt(i);
        if (b == null || c == null) return false;
        return (!c.NeedsEntry || b.Entry != null || b.EntrySkipped) && (!c.NeedsExit || b.Exit != null || b.ExitSkipped);
    }

    /// <summary>The next step for a letter: body, then entry, then exit.</summary>
    private string StepFor(int i)
    {
        if (Tool == "brush") return "brush";
        var b = Body(i);
        var c = ChipAt(i);
        if (b == null || c == null) return "letter";
        if (c.NeedsEntry && b.Entry == null && !b.EntrySkipped) return "entry";
        if (c.NeedsExit && b.Exit == null && !b.ExitSkipped) return "exit";
        return "letter";
    }

    public void Refresh()
    {
        // several changes in one go (artboards copied, moved, deleted): the lists and the picture made once, at the end
        if (_batch > 0) { _refreshPending = true; return; }
        foreach (var c in Chips)
        {
            c.IsActive = c.Chip.Index == Active;
            c.IsDone = IsDone(c.Chip.Index);
        }
        Segments.ResetTo(Ann.Segments.Select(s =>
            new SegmentRow
            {
                Segment = s,
                Brush = Frozen(ColorOf(s)),
                Label = s.Kind is "exclude" or "ornament" ? Loc.T("Tool." + s.Kind)
                    : s.Kind == "diacritic" ? $"{s.Letter}  ·  {Loc.T("Tool.diacritic")}"
                    : $"{s.Letter}  ·  {Loc.T("Tool." + s.Kind)}" + (s.Kind == "letter" ? (s.Entry != null ? "  ↘" : "") + (s.Exit != null ? "  ↗" : "") : ""),
            }));
        UpdateHint();
        try { RebuildLayers(); } catch { }
        Redraw?.Invoke();
    }

    private int _batch;
    private bool _refreshPending;

    /// <summary>Several changes made as one: the lists and the picture are made again once, when the last one ends.</summary>
    internal IDisposable Batch()
    {
        _batch++;
        return new BatchEnd(this);
    }

    private sealed class BatchEnd(AnnotateViewModel vm) : IDisposable
    {
        private bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (--vm._batch == 0 && vm._refreshPending) { vm._refreshPending = false; vm.Refresh(); }
        }
    }

    private void UpdateHint()
    {
        if (IsDesign) { Hint = ""; return; }   // the guidance is about letters
        var c = ChipAt(Active);
        if (Tool == "exclude") Hint = Loc.T("Hint.exclude");
        else if (Tool == "ornament") Hint = Loc.T("Hint.ornament");
        else if (Tool == "diacritic" && c != null) Hint = Loc.F("Hint.diacritic", c.Ch);
        else if (c == null) Hint = "";
        else if (Chips.Count > 0 && Chips.All(x => IsDone(x.Chip.Index))) Hint = Loc.T("Hint.done");
        else Hint = Loc.F("Hint." + Tool, c.Ch, Loc.T("Form." + Arabic.FormKey(c.Form)));
    }

    partial void OnToolChanged(string value)
    {
        foreach (var t in Tools) t.IsActive = t.Key == value;
        NotifyModeButtons();
        if (_restoring) { OnPropertyChanged(nameof(IsBrushTool)); OnPropertyChanged(nameof(IsPenTool)); UpdateHint(); return; }
        CurrentStroke.Clear();
        SelectedOrder = 0;
        OnPropertyChanged(nameof(IsBrushTool));
        OnPropertyChanged(nameof(IsPenTool));
        Drawing.Clear();
        UpdateHint();
        Redraw?.Invoke();
    }

    // ------------------------------------------------------------------ input from the view
    /// <summary>A click on the picture (pixel coordinates). <paramref name="closeRadius"/> = 10 screen pixels in picture units.</summary>
    public void Click(Point p, double closeRadius)
    {
        if (Item == null) return;
        if (Tool is "entry" or "exit")
        {
            var b = Body(Active);
            if (b == null) { ShowToast(Loc.T("Ann.NeedBody")); return; }
            Checkpoint();
            var pt = new[] { Math.Round(p.X, 1), Math.Round(p.Y, 1) };
            if (Tool == "entry") { b.Entry = pt; b.EntrySkipped = false; } else { b.Exit = pt; b.ExitSkipped = false; }
            Advance();
            return;
        }
        if (Drawing.Count >= 3 && (Drawing[0].A - p).Length < closeRadius) { CloseShape(); return; }
        Checkpoint();
        Drawing.Add(new PenNode { A = p });
        Redraw?.Invoke();
    }

    /// <summary>True when a click at <paramref name="p"/> closes the shape (on the first anchor).</summary>
    public bool IsOnFirstAnchor(Point p, double radius) => Drawing.Count >= 3 && (Drawing[0].A - p).Length < radius;

    /// <summary>Pen tool: a new anchor (its handles are pulled out by <see cref="DragHandles"/>).</summary>
    public PenNode? AddAnchor(Point p)
    {
        if (Item == null || Tool is "entry" or "exit") return null;
        Checkpoint();
        var n = new PenNode { A = p };
        Drawing.Add(n);
        Redraw?.Invoke();
        return n;
    }

    /// <summary>
    /// Pen tool: dragging from an anchor makes it smooth — the out handle follows the mouse and the in handle mirrors it;
    /// with Alt only the out handle moves (the in side keeps its shape).
    /// </summary>
    public void DragHandles(PenNode n, Point to, bool alt = false)
    {
        n.Out = to;
        if (!alt) n.In = new Point(2 * n.A.X - to.X, 2 * n.A.Y - to.Y);
        Redraw?.Invoke();
    }

    /// <summary>What a click lands on in the pen path: an anchor, its in handle or its out handle.</summary>
    public (PenNode Node, string Part)? HitPen(Point p, double radius)
    {
        for (int i = Drawing.Count - 1; i >= 0; i--)
        {
            var n = Drawing[i];
            if (n.Out is { } o && (o - p).Length <= radius) return (n, "out");
            if (n.In is { } q && (q - p).Length <= radius) return (n, "in");
        }
        for (int i = Drawing.Count - 1; i >= 0; i--)
            if ((Drawing[i].A - p).Length <= radius) return (Drawing[i], "anchor");
        return null;
    }

    public bool IsLastAnchor(PenNode n) => Drawing.Count > 0 && ReferenceEquals(Drawing[^1], n);

    /// <summary>Moves an anchor with its handles.</summary>
    public void MoveAnchor(PenNode n, Point to)
    {
        var d = to - n.A;
        n.A = to;
        if (n.In is { } i) n.In = i + d;
        if (n.Out is { } o) n.Out = o + d;
        Redraw?.Invoke();
    }

    /// <summary>Moves a handle; the opposite handle mirrors its direction (keeping its own length) unless Alt breaks them apart.</summary>
    public void MoveHandle(PenNode n, bool outHandle, Point to, bool alt)
    {
        if (outHandle) n.Out = to; else n.In = to;
        var other = outHandle ? n.In : n.Out;
        if (!alt && other is { } ot)
        {
            var dir = n.A - to;
            if (dir.Length > 1e-6)
            {
                dir.Normalize();
                var p = n.A + dir * (ot - n.A).Length;
                if (outHandle) n.In = p; else n.Out = p;
            }
        }
        Redraw?.Invoke();
    }

    /// <summary>Alt + click on the last anchor: its out handle is removed (the next part starts straight or anew).</summary>
    public void CutOutHandle(PenNode n)
    {
        if (n.Out == null) return;
        Checkpoint();
        n.Out = null;
        Redraw?.Invoke();
    }

    /// <summary>The shape as straight lines (Bézier curves sampled), in picture pixels.</summary>
    public static List<Point> Flatten(IReadOnlyList<PenNode> nodes, bool closed)
    {
        var pts = new List<Point>();
        int n = nodes.Count;
        if (n == 0) return pts;
        int segs = closed ? n : n - 1;
        pts.Add(nodes[0].A);
        for (int i = 0; i < segs; i++)
        {
            var a = nodes[i]; var b = nodes[(i + 1) % n];
            if (a.Out == null && b.In == null) { pts.Add(b.A); continue; }
            Point p0 = a.A, p1 = a.Out ?? a.A, p2 = b.In ?? b.A, p3 = b.A;
            for (int k = 1; k <= 16; k++)
            {
                double t = k / 16.0, u = 1 - t;
                pts.Add(new Point(
                    u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X,
                    u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y));
            }
        }
        if (closed && pts.Count > 1 && (pts[^1] - pts[0]).Length < 0.01) pts.RemoveAt(pts.Count - 1);
        return pts;
    }

    public void CloseShape()
    {
        if (Drawing.Count < 3) return;
        Checkpoint();
        var pts = Flatten(Drawing, closed: true).Select(d => new[] { Math.Round(d.X, 1), Math.Round(d.Y, 1) }).ToList();
        // the pen path itself: anchor x, y, in-handle x, y, out-handle x, y (the vector outline for later)
        var bez = Drawing.Select(d => new[]
        {
            Math.Round(d.A.X, 2), Math.Round(d.A.Y, 2),
            Math.Round((d.In ?? d.A).X, 2), Math.Round((d.In ?? d.A).Y, 2),
            Math.Round((d.Out ?? d.A).X, 2), Math.Round((d.Out ?? d.A).Y, 2),
        }).ToList();
        var c = ChipAt(Active);
        if (Tool == "exclude") Ann.Segments.Add(new Segment { Kind = "exclude", Points = pts, Bezier = bez });
        else if (c != null && Tool == "letter")
        {
            var old = Body(Active);
            if (old != null) Ann.Segments.Remove(old);
            Ann.Segments.Add(new Segment
            {
                Kind = "letter", Chip = Active, Letter = c.Ch, Form = Arabic.FormKey(c.Form), Points = pts, Bezier = bez,
                Entry = old?.Entry, Exit = old?.Exit, EntrySkipped = old?.EntrySkipped ?? false, ExitSkipped = old?.ExitSkipped ?? false,
            });
        }
        else if (c != null && Tool == "dots")
            Ann.Segments.Add(new Segment { Kind = "dots", Chip = Active, Letter = c.Ch, Form = Arabic.FormKey(c.Form), Points = pts, Bezier = bez });
        Drawing.Clear();
        if (Tool == "letter") Advance(); else Refresh();
    }

    /// <summary>After a step: entry → exit → the next unfinished letter.</summary>
    private void Advance()
    {
        var step = StepFor(Active);
        if (Body(Active) != null && step != "letter") { Tool = step; Refresh(); return; }
        // this letter is complete: the next unfinished one
        int n = Chips.Count;
        for (int k = 1; k <= n; k++)
        {
            int i = (Active + k) % Math.Max(1, n);
            if (!IsDone(i)) { Active = i; Tool = StepFor(i); Refresh(); return; }
        }
        Tool = "letter";
        Refresh();
    }

    // ------------------------------------------------------------------ brush (calligraphic strokes traced over the letter)
    /// <summary>The stroke being drawn: raw points x, y, pressure, milliseconds since the stroke began (speed and rhythm).</summary>
    public List<double[]> CurrentStroke { get; } = [];
    private readonly System.Diagnostics.Stopwatch _strokeClock = new();
    private int _strokeOrder;
    // ---- Brushes panel (like Illustrator): a list of named brushes; double-click edits, + adds
    public ObservableCollection<BrushItem> BrushList { get; } = [];
    public BrushTip Tip
    {
        get
        {
            var b = _main.Settings.Brushes;
            if (b.Count == 0) b.AddRange(BrushTip.Defaults());
            return b[Math.Clamp(_main.Settings.BrushIndex, 0, b.Count - 1)];
        }
    }
    public double BrushSize
    {
        get => Tip.Size;
        set
        {
            var v = Math.Clamp(Math.Round(value, 1), 1, 400);
            if (Math.Abs(v - Tip.Size) < 0.01) return;
            // Ctrl held over picked strokes: they change with it, in a brush of their own
            if (CtrlBrush() is { } own) { own.Size = v; OnPropertyChanged(); GiveBrush(own); return; }
            BrushCheckpoint();
            Tip.Size = v; OnPropertyChanged(); SaveBrush();
        }
    }
    public int Fidelity
    {
        get => _main.Settings.Fidelity;
        set
        {
            var v = Math.Clamp(value, 0, 4);
            if (v == _main.Settings.Fidelity) return;
            BrushCheckpoint();
            _main.Settings.Fidelity = v; OnPropertyChanged(); _main.SaveSettings(); Redraw?.Invoke();
        }
    }
    /// <summary>
    /// Smoothing, like the Illustrator Paintbrush: the stroke follows the hand exactly while drawing, and is smoothed the moment
    /// the hand leaves the paper (0 … 100 %). (Kept under its first name, StreamLine, in the settings and the data.)
    /// </summary>
    public double StreamLine
    {
        get => _main.Settings.StreamLine;
        set
        {
            var v = (int)Math.Clamp(Math.Round(value), 0, 100);
            if (v == _main.Settings.StreamLine) return;
            BrushCheckpoint();
            _main.Settings.StreamLine = v; OnPropertyChanged(); SaveBrush();
        }
    }
    public bool AutoNextLetter { get => _main.Settings.AutoNextLetter; set { _main.Settings.AutoNextLetter = value; OnPropertyChanged(); _main.SaveSettings(); } }
    public double PictureOpacity
    {
        get => Math.Round((_board != null ? _board.RefOpacity : _main.Settings.PictureOpacity) * 100);
        set
        {
            var v = Math.Clamp(value / 100, 0.05, 1);
            if (_board != null) { _board.RefOpacity = v; SaveBoard(); }
            else { _main.Settings.PictureOpacity = v; _main.SaveSettings(); }
            OnPropertyChanged(); OnPropertyChanged(nameof(PictureOpacityValue)); OnPropertyChanged(nameof(RefOpacity));
        }
    }
    /// <summary>Opacity of the piece's picture (an artboard's white page always shows fully).</summary>
    public double PictureOpacityValue => _board != null ? 1 : _main.Settings.PictureOpacity;

    // ------------------------------------------------------------------ artboard (written directly, over an optional reference picture)
    private Artboard? _board;
    public bool IsArtboard => _board != null;
    /// <summary>Kept false: the old "adjust the picture" mode held every click (the Selection tool does it now).</summary>
    [ObservableProperty] private bool _adjustReference;
    public double RefOpacity => _board?.RefOpacity ?? 0.35;
    /// <summary>Raised when the pictures change (moved, added, removed): the view places them again.</summary>
    public event Action? PicturesChanged;

    private DateTime _lastBoardSave;
    private void SaveBoard(bool now = false)
    {
        if (_board == null) return;
        if (!now && (DateTime.Now - _lastBoardSave).TotalMilliseconds < 300) return;
        _lastBoardSave = DateTime.Now;
        try { _main.Artboards.Save(_board); } catch { }
    }

    private void NotifyReference()
    {
        PicturesChanged?.Invoke();
        OnPropertyChanged(nameof(RefOpacity)); OnPropertyChanged(nameof(HasReference)); OnPropertyChanged(nameof(IsArtboard));
        OnPropertyChanged(nameof(PictureOpacity)); OnPropertyChanged(nameof(PictureOpacityValue));
    }

    /// <summary>Saves the strokes of this piece as a vector PDF (pure black on white); the window opens on the Desktop.</summary>
    [RelayCommand]
    private void ExportPdf()
    {
        if (Item == null || Image == null) return;
        var strokes = Ann.Segments.Where(x => x.Kind is "stroke" or "diacritic" or "ornament" && x.Stroke is { Count: > 0 } && x.Brush != null).ToList();
        if (strokes.Count == 0) { ShowToast(Loc.T("Pdf.Nothing")); return; }
        var name = string.Join("_", (Ann.Text.Length > 0 ? Ann.Text : $"NEURAINK {Item.Id}").Split(System.IO.Path.GetInvalidFileNameChars()));
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "PDF|*.pdf", FileName = name + ".pdf", DefaultExt = ".pdf",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        try
        {
            var outline = StrokeGeometry.Outline(strokes);
            PaperWriter.Pdf(d.FileName, [outline], Image.PixelWidth, Image.PixelHeight);
            ShowToast(Loc.F("Pdf.Saved", System.IO.Path.GetFileName(d.FileName)));
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
    }
    public bool IsBrushTool => Tool is "brush" or "ornament" or "diacritic";
    public bool IsPenTool => !IsBrushTool && Tool is not ("entry" or "exit");
    public Color BrushColor => Tool switch { "ornament" => OrnamentColor, "diacritic" => DiacriticColor, _ => ChipColor(Active) };

    public void LoadBrushes()
    {
        BrushList.Clear();
        var list = _main.Settings.Brushes;
        if (list.Count == 0) list.AddRange(BrushTip.Defaults());
        ArrangeBrushes();
        // the rows: the brushes, a group as its row then (unless folded) its brushes a little to the right
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.Group != null && _main.Settings.BrushGroups.FirstOrDefault(g => g.Id == b.Group) is { } g)
            {
                if (i == 0 || list[i - 1].Group != b.Group)
                    BrushList.Add(new BrushItem { Tip = new BrushTip { Name = g.Name }, Index = -1, Group = g, CanDelete = list.Count(x => x.Group != g.Id) > 0 });
                if (g.Folded) continue;
            }
            BrushList.Add(new BrushItem
            {
                Tip = b, Index = i, IsSelected = i == _main.Settings.BrushIndex, CanDelete = list.Count > 1, InGroup = b.Group != null, IsMarked = _markedBrushes.Contains(b),
            });
        }
        OnPropertyChanged(nameof(BrushSize));
        OnPropertyChanged(nameof(BrushInUse));
    }

    private DateTime _lastBrushSave;
    private void SaveBrush()
    {
        Redraw?.Invoke();
        if ((DateTime.Now - _lastBrushSave).TotalMilliseconds < 400) return;
        _lastBrushSave = DateTime.Now;
        _main.SaveSettings();
    }

    [RelayCommand]
    private void SelectBrush(BrushItem? b)
    {
        if (b == null) return;
        if (b.IsGroup) { ToggleBrushGroup(b); return; }
        if (b.Index != _main.Settings.BrushIndex) BrushCheckpoint();
        _main.Settings.BrushIndex = b.Index;
        foreach (var x in BrushList) x.IsSelected = x == b;
        OnPropertyChanged(nameof(BrushSize));
        OnPropertyChanged(nameof(BrushInUse));
        _main.SaveSettings();
        if (!IsBrushTool) Tool = "brush";
        Redraw?.Invoke();
    }

    /// <summary>Brush Options window (double-click or a new brush). Returns false when cancelled.</summary>
    public Func<BrushTip, bool, BrushEdit?>? EditBrushDialog { get; set; }

    [RelayCommand]
    private void EditBrush(BrushItem? b)
    {
        if (b == null || EditBrushDialog == null) return;
        if (b.IsGroup) { RenameBrush(b); return; }
        // Ctrl held when the options open, over picked strokes: what is set there goes to a new brush of those strokes
        bool ctrl = CtrlDown && BrushTargets().Count > 0;
        var r = EditBrushDialog(b.Tip.Copy(), false);
        if (r == null) return;
        // its group and its pinned place stay
        r.Tip.Group = b.Tip.Group;
        r.Tip.Pin = b.Tip.Pin;
        if (ctrl && !r.Delete)
        {
            var targets = BrushTargets();
            if (targets.Count > 0)
            {
                Checkpoint();
                var made = r.Tip.Copy();
                if (made.Name == b.Tip.Name) made.Name = FreeBrushName(made);
                int at = Math.Clamp(_main.Settings.BrushIndex + 1, 0, _main.Settings.Brushes.Count);
                _main.Settings.Brushes.Insert(at, made);
                _main.Settings.BrushIndex = at;
                _forked = null;
                LoadBrushes();
                foreach (var s in targets) s.Brush = made.Copy();
                if (CurrentTab != null) CurrentTab.IsDirty = true;
                _main.SaveSettings();
                Refresh();
                return;
            }
        }
        _lastBrushStep = DateTime.MinValue;
        BrushCheckpoint();
        var list = _main.Settings.Brushes;
        if (r.Delete && list.Count > 1)
        {
            list.RemoveAt(b.Index);
            _main.Settings.BrushIndex = Math.Clamp(_main.Settings.BrushIndex >= b.Index ? _main.Settings.BrushIndex - 1 : _main.Settings.BrushIndex, 0, list.Count - 1);
        }
        else if (!r.Delete)
        {
            list[b.Index] = r.Tip;
            _main.Settings.BrushIndex = b.Index;
        }
        _main.SaveSettings();
        LoadBrushes();
        Redraw?.Invoke();
    }

    [RelayCommand]
    private void AddBrush()
    {
        if (EditBrushDialog == null) return;
        var n = _main.Settings.Brushes.Count + 1;
        var fresh = new BrushTip { Name = Loc.F("Brushes.NewName", n), Size = Tip.Size, Angle = 45, Roundness = BrushTip.DefaultRoundness };
        var r = EditBrushDialog(fresh, true);
        if (r == null || r.Delete) return;
        _lastBrushStep = DateTime.MinValue;
        BrushCheckpoint();
        _main.Settings.Brushes.Add(r.Tip);
        _main.Settings.BrushIndex = _main.Settings.Brushes.Count - 1;
        _main.SaveSettings();
        LoadBrushes();
        if (!IsBrushTool) Tool = "brush";
        Redraw?.Invoke();
    }

    [RelayCommand]
    private void DuplicateBrush(BrushItem? b)
    {
        if (b == null) return;
        _lastBrushStep = DateTime.MinValue;
        BrushCheckpoint();
        if (b.IsGroup) return;
        var c = b.Tip.Copy();
        c.Name += " 2";
        c.Group = b.Tip.Group;
        _main.Settings.Brushes.Insert(b.Index + 1, c);
        _main.Settings.BrushIndex = b.Index + 1;
        _main.SaveSettings();
        LoadBrushes();
    }

    /// <summary>Alt + wheel: turns the brush (5° a notch, 1° with Shift); returns the new angle.</summary>
    public double RotateBrush(double degrees)
    {
        if (CtrlBrush() is { } own)
        {
            var oa = (own.Angle + degrees) % 180;
            if (oa < 0) oa += 180;
            own.Angle = Math.Round(oa);
            GiveBrush(own);
            return own.Angle;
        }
        BrushCheckpoint();
        var a = (Tip.Angle + degrees) % 180;
        if (a < 0) a += 180;
        Tip.Angle = Math.Round(a);
        foreach (var b in BrushList) if (b.IsSelected) b.Refresh();
        OnPropertyChanged(nameof(BrushInUse));
        SaveBrush();
        return Tip.Angle;
    }

    // ---- rename a brush in its row (right-click › Rename, or F2)
    [RelayCommand]
    private void RenameBrush(BrushItem? b)
    {
        b ??= BrushList.FirstOrDefault(x => x.IsSelected);
        if (b == null) return;
        foreach (var x in BrushList) x.IsRenaming = false;
        b.EditName = b.Name;
        b.IsRenaming = true;
    }

    public void CommitRename(BrushItem b, bool keep)
    {
        if (!b.IsRenaming) return;
        b.IsRenaming = false;
        if (keep && !string.IsNullOrWhiteSpace(b.EditName) && b.Group is { } g)
        {
            g.Name = b.EditName.Trim();
            _main.SaveSettings();
            LoadBrushes();
            return;
        }
        if (keep && !string.IsNullOrWhiteSpace(b.EditName))
        {
            b.Tip.Name = b.EditName.Trim();
            b.Refresh();
            _main.SaveSettings();
        }
    }

    [RelayCommand] private void UsePen() { EditMode = ""; Tool = "letter"; NotifyModeButtons(); }
    [RelayCommand] private void UseBrush() { EditMode = ""; Tool = "brush"; NotifyModeButtons(); }

    [RelayCommand]
    private void ToggleOriginal()
    {
        _main.Settings.ShowOriginal = !_main.Settings.ShowOriginal;
        _main.SaveSettings();
        if (_main.Settings.ShowOriginal && Original == null && Item != null) Original = Images.Load(Item.PathOf(Item.Thumb), 320);
        OnPropertyChanged(nameof(ShowOriginal));
    }

    // ------------------------------------------------------------------ undo / redo (one step at a time)
    private bool _restoring;
    private static readonly System.Text.Json.JsonSerializerOptions SnapJson = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private Snapshot Take() => new(
        System.Text.Json.JsonSerializer.Serialize(Ann.Segments, SnapJson),
        Drawing.Select(d => new PenNode { A = d.A, In = d.In, Out = d.Out }).ToList(), Active, Tool, Ann.Text,
        System.Text.Json.JsonSerializer.Serialize(_main.Settings.Brushes, SnapJson), _main.Settings.BrushIndex,
        PicturesState(), [.. Ann.GuidesH], [.. Ann.GuidesV]);

    /// <summary>Remembers the state before a change (Ctrl+Z goes back to it).</summary>
    public void Checkpoint() => Checkpoint(dirty: true);

    private void Checkpoint(bool dirty)
    {
        if (dirty && CurrentTab != null) CurrentTab.IsDirty = true;
        _undo.Push(Take());
        if (_undo.Count > 300) { var keep = _undo.Take(200).Reverse().ToList(); _undo.Clear(); foreach (var k in keep) _undo.Push(k); }
        else if (_undo.Count > 20)
        {
            // a big document: the oldest steps let go when they hold too much (the memory, and the app, stay light)
            long size = 0;
            int keepN = 0;
            foreach (var u in _undo) { size += u.Segments.Length + u.Brushes.Length; if (size > 120_000_000 && keepN >= 20) break; keepN++; }
            if (keepN < _undo.Count) { var keep = _undo.Take(keepN).Reverse().ToList(); _undo.Clear(); foreach (var k in keep) _undo.Push(k); }
        }
        _redo.Clear();
    }

    /// <summary>A brush was changed back by Ctrl+Z / Ctrl+Y: what changed, shown by the mouse ("Angle 45°").</summary>
    public event Action<string>? BrushReverted;

    private DateTime _lastBrushStep;

    /// <summary>
    /// Before a change of the brush (size, angle, roundness, opacity, smoothing, another brush): a step for Ctrl+Z. Changes in
    /// a quick run (ten notches of the wheel, a slider dragged) make one step.
    /// </summary>
    private void BrushCheckpoint()
    {
        if (Item != null && (DateTime.Now - _lastBrushStep).TotalMilliseconds > 900) Checkpoint(dirty: false);
        _lastBrushStep = DateTime.Now;
    }

    private void RestoreBrushes(Snapshot s)
    {
        if (string.IsNullOrEmpty(s.Brushes)) return;
        var now = System.Text.Json.JsonSerializer.Serialize(_main.Settings.Brushes, SnapJson);
        if (now == s.Brushes && s.BrushIndex == _main.Settings.BrushIndex) return;
        var before = Tip.Copy();
        var list = System.Text.Json.JsonSerializer.Deserialize<List<BrushTip>>(s.Brushes, SnapJson);
        if (list == null || list.Count == 0) return;
        _main.Settings.Brushes = list;
        _main.Settings.BrushIndex = Math.Clamp(s.BrushIndex, 0, list.Count - 1);
        _main.SaveSettings();
        LoadBrushes();
        OnPropertyChanged(nameof(StreamLine)); OnPropertyChanged(nameof(Fidelity));
        var t = Tip;
        string what =
            before.Name != t.Name || Math.Abs(before.Angle - t.Angle) > 0.01 && Math.Abs(before.Size - t.Size) > 0.01 ? $"{t.Name} · {t.Angle:0}° · {t.Size:0} px"
            : Math.Abs(before.Angle - t.Angle) > 0.01 ? Loc.F("Brush.UndoAngle", t.Angle.ToString("0"))
            : Math.Abs(before.Size - t.Size) > 0.01 ? Loc.F("Brush.UndoSize", t.Size.ToString("0"))
            : Math.Abs(before.Roundness - t.Roundness) > 0.001 ? Loc.F("Brush.UndoRound", (t.Roundness * 100).ToString("0"))
            : Math.Abs(before.Opacity - t.Opacity) > 0.001 ? Loc.F("Brush.UndoOpacity", (t.Opacity * 100).ToString("0"))
            : $"{t.Name} · {t.Angle:0}° · {t.Size:0} px";
        BrushReverted?.Invoke(what);
    }

    /// <summary>
    /// A stroke taken in hand: the Brushes list picks the brush it was drawn with (same angle and roundness) and its size; if
    /// none matches, a brush "Calligraphic" is made with its nib, put in the list by its angle.
    /// </summary>
    public void AdoptBrushOf(Segment s)
    {
        if (s.Brush is not { } nib) return;
        var list = _main.Settings.Brushes;
        int i = list.FindIndex(b => Math.Abs(b.Angle - nib.Angle) < 0.5 && Math.Abs(b.Roundness - nib.Roundness) < 0.005);
        bool same = i >= 0 && i == _main.Settings.BrushIndex && Math.Abs(list[i].Size - nib.Size) < 0.05 && Math.Abs(list[i].Opacity - nib.Opacity) < 0.005;
        if (same) return;
        BrushCheckpoint();
        if (i < 0)
        {
            var made = nib.Copy();
            made.Name = "Calligraphic";
            // its place: among the brushes by angle (the round brush first)
            int at = list.FindIndex(b => b.Roundness < 0.9 && b.Angle > made.Angle);
            if (at < 0) at = list.Count;
            list.Insert(at, made);
            i = at;
        }
        else
        {
            list[i].Size = nib.Size;
            list[i].Opacity = nib.Opacity;
        }
        _main.Settings.BrushIndex = i;
        _main.SaveSettings();
        LoadBrushes();
        BrushFollowed?.Invoke(BrushList.FirstOrDefault(b => b.IsSelected));
    }

    /// <summary>The Brushes list moved to another brush by itself (the list shows it).</summary>
    public event Action<BrushItem?>? BrushFollowed;

    private void Restore(Snapshot s)
    {
        Ann.Segments = System.Text.Json.JsonSerializer.Deserialize<List<Segment>>(s.Segments, SnapJson) ?? [];
        Drawing.Clear();
        Drawing.AddRange(s.Drawing.Select(d => new PenNode { A = d.A, In = d.In, Out = d.Out }));
        if (s.Text != Ann.Text) { Ann.Text = s.Text; _settingText = true; Text = s.Text; _settingText = false; RebuildChips(); }
        Active = Math.Min(s.Active, Math.Max(0, Chips.Count - 1));
        _restoring = true;
        Tool = s.Tool;
        _restoring = false;
        if (CurrentTab != null) { CurrentTab.IsDirty = true; CurrentTab.Text = Ann.Text; }
        if (SelectedStroke == null) SelectedOrder = 0;
        Selection.Clear();
        CurvPoint = -1;
        RestoreBrushes(s);
        // the reference picture of an artboard as it was (moved, scaled or removed)
        RestorePictures(s.Pictures);
        PictureSelection.Clear();
        if (s.GuidesH != null) Ann.GuidesH = [.. s.GuidesH];
        if (s.GuidesV != null) Ann.GuidesV = [.. s.GuidesV];
        Refresh();
    }

    public void UndoStep()
    {
        if (_undo.Count == 0) return;
        _redo.Push(Take());
        Restore(_undo.Pop());
    }

    public void RedoStep()
    {
        if (_redo.Count == 0) return;
        _undo.Push(Take());
        Restore(_redo.Pop());
    }

    /// <summary>A point was added to the stroke being drawn: only it is drawn (the rest of the picture stays as it is).</summary>
    public event Action? LiveStroke;

    public void BeginStroke(Point p, double pressure)
    {
        if (Item == null || !IsBrushTool) return;
        Checkpoint();
        CurrentStroke.Clear();
        ResetLiveTaper();
        _strokeClock.Restart();
        CurrentStroke.Add([Math.Round(p.X, 2), Math.Round(p.Y, 2), Math.Round(pressure, 3), 0]);
        Redraw?.Invoke();
    }

    // ---- a straight stroke (Shift while drawing): from where it began to the mouse; Shift+Alt: at steps of 15°
    /// <summary>The hand's own points while Shift straightens the stroke (Shift let go: the stroke is the hand's again).</summary>
    private List<double[]>? _hand;
    /// <summary>Where the last stroke ended (Shift + click: a straight stroke from there to the click).</summary>
    public Point? LastStrokeEnd { get; private set; }
    /// <summary>The stroke being drawn was made again (straight, or the hand's again): drawn whole.</summary>
    public bool LiveRebuilt { get; set; }
    public bool IsStraightStroke => _hand != null;

    /// <summary>The end of a straight line from <paramref name="a"/> towards <paramref name="p"/> (snap: the angle at steps of 15°).</summary>
    public static Point StraightEnd(Point a, Point p, bool snap)
    {
        if (!snap) return p;
        var v = p - a;
        double len = v.Length;
        if (len < 1e-6) return p;
        double ang = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 12)) * (Math.PI / 12);
        // the length along the snapped direction (where the mouse falls on it)
        double along = v.X * Math.Cos(ang) + v.Y * Math.Sin(ang);
        return new Point(a.X + Math.Cos(ang) * along, a.Y + Math.Sin(ang) * along);
    }

    /// <summary>The stroke drawn as a straight line from <paramref name="a"/> to <paramref name="b"/> (points along it, the pressure of its start).</summary>
    private void LineStroke(double[] a, Point b)
    {
        var from = new Point(a[0], a[1]);
        double len = (b - from).Length, pr = a.Length > 2 ? a[2] : 1;
        int n = Math.Clamp((int)(len / 3), 1, 400);
        long t = _strokeClock.ElapsedMilliseconds;
        CurrentStroke.Clear();
        for (int i = 0; i <= n; i++)
        {
            double k = (double)i / n;
            CurrentStroke.Add([Math.Round(from.X + (b.X - from.X) * k, 2), Math.Round(from.Y + (b.Y - from.Y) * k, 2), pr, Math.Round(t * k)]);
        }
        LiveRebuilt = true;
    }

    /// <summary>Shift held (or let go) while drawing: the stroke becomes the straight line to <paramref name="p"/> (or the hand's again).</summary>
    public void StraightenStroke(Point p, bool straight, bool snap)
    {
        if (CurrentStroke.Count == 0 || IsGrabbingTip) return;
        if (straight)
        {
            _hand ??= CurrentStroke.Select(q => (double[])q.Clone()).ToList();
            LineStroke(_hand[0], StraightEnd(new Point(_hand[0][0], _hand[0][1]), p, snap));
        }
        else if (_hand != null)
        {
            CurrentStroke.Clear();
            CurrentStroke.AddRange(_hand);
            _hand = null;
            LiveRebuilt = true;
        }
        else return;
        LiveStroke?.Invoke();
    }

    /// <summary>Shift + click (no drag): a straight stroke from where the last one ended to the click.</summary>
    public bool ConnectFromLast(Point p, bool snap)
    {
        if (LastStrokeEnd is not { } a || CurrentStroke.Count == 0) return false;
        var pr = CurrentStroke[0].Length > 2 ? CurrentStroke[0][2] : 1;
        _hand = [[a.X, a.Y, pr, 0]];
        LineStroke(_hand[0], StraightEnd(a, p, snap));
        return true;
    }

    /// <summary>The stroke follows the hand exactly while drawing (no lag); it is smoothed when the hand leaves the paper.</summary>
    public void ExtendStroke(Point p, double pressure, double minStep, bool straight = false, bool snap = false)
    {
        if (CurrentStroke.Count == 0 || IsGrabbingTip) return;
        if (straight || _hand != null)
        {
            if (straight)
            {
                // the hand's points are kept (Shift let go: they come back)
                _hand ??= CurrentStroke.Select(q => (double[])q.Clone()).ToList();
                var lh = _hand[^1];
                if (Math.Abs(p.X - lh[0]) + Math.Abs(p.Y - lh[1]) >= minStep)
                    _hand.Add([Math.Round(p.X, 2), Math.Round(p.Y, 2), Math.Round(pressure, 3), _strokeClock.ElapsedMilliseconds]);
                LineStroke(_hand[0], StraightEnd(new Point(_hand[0][0], _hand[0][1]), p, snap));
                LiveStroke?.Invoke();
                return;
            }
            StraightenStroke(p, false, false);
        }
        var last = CurrentStroke[^1];
        if (Math.Abs(p.X - last[0]) + Math.Abs(p.Y - last[1]) < minStep) return;
        CurrentStroke.Add([Math.Round(p.X, 2), Math.Round(p.Y, 2), Math.Round(pressure, 3), _strokeClock.ElapsedMilliseconds]);
        LiveStroke?.Invoke();
    }

    /// <summary>
    /// The stroke is kept for the active letter (or as an ornament), smoothed at once like the Illustrator Paintbrush.
    /// The letter stays the same: a right click moves on to the next one.
    /// </summary>
    public void EndStroke(bool stay, double zoom = 1)
    {
        if (CurrentStroke.Count == 0) return;
        var pts = CurrentStroke.ToList();
        CurrentStroke.Clear();
        bool straight = _hand != null;
        _hand = null;
        if (pts.Count > 0) LastStrokeEnd = new Point(pts[^1][0], pts[^1][1]);
        double smoothing = Math.Clamp(StreamLine / 100.0, 0, 1);
        // a part of the selected stroke drawn again (like Illustrator "Edit Selected Paths") — not a straight line
        if (!straight && SelectedStroke is { Filled: false } sel && _grabFrom == null && RedrawPart(sel, pts, 12 / Math.Max(0.05, zoom), zoom)) { ResetLiveTaper(); Refresh(); return; }
        // a straight line: its two ends (a path of two points, like Illustrator's)
        if (straight && pts.Count >= 2) pts = [pts[0], pts[^1]];
        List<double[]>? fit = null;
        if (straight && pts.Count == 2)
        {
            // one straight curve: its handles a third of the way along it
            double ax = pts[0][0], ay = pts[0][1], bx = pts[1][0], by = pts[1][1], pa = pts[0].Length > 2 ? pts[0][2] : 1;
            fit = [[ax, ay, ax + (bx - ax) / 3, ay + (by - ay) / 3, ax + 2 * (bx - ax) / 3, ay + 2 * (by - ay) / 3, bx, by, pa, pa]];
        }
        else try { fit = pts.Count >= 2 ? StrokeGeometry.Fit(pts, zoom, Fidelity, smoothing) : null; } catch { fit = null; }
        var made = NewStroke();
        if (made != null)
        {
            made.Fidelity = Fidelity;
            made.StreamLine = (int)StreamLine;
            made.Stroke = pts;
            made.Fit = fit;
            try { ApplyLiveTaper(made, pts); } catch { }
            Ann.Segments.Add(made);
        }
        ResetLiveTaper();
        SelectedOrder = 0;
        Refresh();
    }

    /// <summary>A new stroke for the active letter (its tashkeel, or an ornament), with the brush in use; not yet added.</summary>
    private Segment? NewStroke()
    {
        var c = ChipAt(Active);
        Segment? made = null;
        if (IsDesign)
        {
            // Design Mode: a drawing of one's own, in the fill and stroke of the Swatches & Color panel
            made = new Segment { Kind = "stroke" };
            ApplyCurrentColors(made);
        }
        else if (Tool == "ornament")
            made = new Segment { Kind = "ornament" };
        else if (Tool == "diacritic" && c != null)   // linguistic tashkeel belongs to its letter
            made = new Segment { Kind = "diacritic", Chip = Active, Letter = c.Ch, Form = Arabic.FormKey(c.Form) };
        else if (c != null)
            made = new Segment { Kind = "stroke", Chip = Active, Letter = c.Ch, Form = Arabic.FormKey(c.Form) };
        if (made == null) return null;
        made.Order = ++_strokeOrder;
        made.Brush = Tip.Copy();
        return made;
    }

    /// <summary>Right click: the next letter not done yet (Shift + right click: the letter before).</summary>
    public void StepLetter(int dir)
    {
        if (IsDesign || Item == null || Chips.Count == 0) return;
        if (dir < 0) { Active = (Active - 1 + Chips.Count) % Chips.Count; Refresh(); ShowLetterToast(); return; }
        for (int k = 1; k <= Chips.Count; k++)
        {
            int i = (Active + k) % Chips.Count;
            if (!IsDone(i)) { Active = i; Refresh(); ShowLetterToast(); return; }
        }
        ShowToast(Loc.T("Ann.AllDone"));
    }

    private void ShowLetterToast()
    {
        if (ChipAt(Active) is { } c) ShowToast(Loc.F("Ann.NowLetter", c.Ch, Loc.T("Form." + Arabic.FormKey(c.Form))));
    }

    // ------------------------------------------------------------------ editing a stroke after drawing (like Illustrator)
    /// <summary>The stroke selected for editing (Ctrl + click): its anchors and handles show and can be dragged.</summary>
    [ObservableProperty] private int _selectedOrder;
    partial void OnSelectedOrderChanged(int value) => Redraw?.Invoke();

    private static bool IsStrokeKind(Segment s) => s.Kind is "stroke" or "diacritic" or "ornament" && s.Brush != null && s.Stroke is { Count: > 0 };

    public Segment? SelectedStroke => SelectedOrder == 0 ? null : Ann.Segments.FirstOrDefault(s => s.Order == SelectedOrder && IsStrokeKind(s));

    /// <summary>The stroke under a point (the top one): inside its ink, or within <paramref name="tol"/> of its path.</summary>
    public Segment? HitStroke(Point p, double tol)
    {
        Segment? best = null;
        double bestD = tol;
        foreach (var s in Ann.Segments.Where(x => IsStrokeKind(x) && !IsFrozen(x)).OrderByDescending(x => x.Order))
        {
            try { if (StrokeGeometry.ForSegment(s).FillContains(p)) return s; } catch { }
            foreach (var q in PathOf(s))
            {
                double d = Math.Sqrt((q[0] - p.X) * (q[0] - p.X) + (q[1] - p.Y) * (q[1] - p.Y));
                if (d < bestD) { bestD = d; best = s; }
            }
        }
        return best;
    }

    public void SelectStroke(Segment? s)
    {
        SelectedOrder = s?.Order ?? 0;
        if (s != null) AdoptBrushOf(s);
        if (s != null && s.Chip >= 0 && s.Chip < Chips.Count && s.Kind != "ornament") { Active = s.Chip; Refresh(); }
    }

    /// <summary>The path a stroke follows: its fitted curves sampled, else its points.</summary>
    private static List<double[]> PathOf(Segment s) =>
        s.Fit is { Count: > 0 } f ? StrokeGeometry.SampleFit(f) : s.Stroke!.Select(p => new[] { p[0], p[1], p.Length > 2 ? p[2] : 0 }).ToList();

    /// <summary>Anchors of the selected stroke: the ends of its curves.</summary>
    public static Point AnchorOf(List<double[]> fit, int k) => k < fit.Count ? new Point(fit[k][0], fit[k][1]) : new Point(fit[^1][6], fit[^1][7]);

    /// <summary>What a click lands on in the selected stroke: anchor k, its in handle or its out handle.</summary>
    public (int K, string Part)? HitFit(Point p, double r)
    {
        if (SelectedStroke?.Fit is not { Count: > 0 } fit) return null;
        for (int k = 0; k <= fit.Count; k++)
        {
            if (k < fit.Count && Near(fit[k][2], fit[k][3])) return (k, "out");
            if (k > 0 && Near(fit[k - 1][4], fit[k - 1][5])) return (k, "in");
        }
        for (int k = 0; k <= fit.Count; k++)
        {
            var a = AnchorOf(fit, k);
            if (Near(a.X, a.Y)) return (k, "anchor");
        }
        return null;
        bool Near(double x, double y) => (x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y) <= r * r;
    }

    /// <summary>Moves anchor k of the selected stroke with its handles.</summary>
    public void MoveFitAnchor(int k, Point to)
    {
        if (SelectedStroke?.Fit is not { Count: > 0 } fit) return;
        var a = AnchorOf(fit, k);
        double dx = to.X - a.X, dy = to.Y - a.Y;
        if (k < fit.Count) { fit[k][0] += dx; fit[k][1] += dy; fit[k][2] += dx; fit[k][3] += dy; }
        if (k > 0) { fit[k - 1][6] += dx; fit[k - 1][7] += dy; fit[k - 1][4] += dx; fit[k - 1][5] += dy; }
        Redraw?.Invoke();
    }

    /// <summary>Moves a handle; the opposite one turns with it (a smooth anchor stays smooth) unless Alt breaks them apart.</summary>
    public void MoveFitHandle(int k, bool outHandle, Point to, bool alt)
    {
        if (SelectedStroke?.Fit is not { Count: > 0 } fit) return;
        var a = AnchorOf(fit, k);
        if (outHandle && k < fit.Count) { fit[k][2] = to.X; fit[k][3] = to.Y; }
        if (!outHandle && k > 0) { fit[k - 1][4] = to.X; fit[k - 1][5] = to.Y; }
        if (!alt)
        {
            var dir = a - to;
            if (dir.Length > 1e-6)
            {
                dir.Normalize();
                if (outHandle && k > 0)
                {
                    double len = new Vector(fit[k - 1][4] - a.X, fit[k - 1][5] - a.Y).Length;
                    fit[k - 1][4] = a.X + dir.X * len; fit[k - 1][5] = a.Y + dir.Y * len;
                }
                else if (!outHandle && k < fit.Count)
                {
                    double len = new Vector(fit[k][2] - a.X, fit[k][3] - a.Y).Length;
                    fit[k][2] = a.X + dir.X * len; fit[k][3] = a.Y + dir.Y * len;
                }
            }
        }
        Redraw?.Invoke();
    }

    /// <summary>After dragging anchors or handles: the stroke's points follow its new curves (the hand stays in Raw).</summary>
    public void EndFitEdit()
    {
        if (SelectedStroke is not { Fit: { Count: > 0 } fit } s) return;
        s.Raw ??= s.Stroke;
        s.Stroke = StrokeGeometry.SampleFit(fit).Select(q => new[] { Math.Round(q[0], 2), Math.Round(q[1], 2), Math.Round(q[2], 3), 0 }).ToList();
        s.Edited = true;
        Refresh();
    }

    /// <summary>
    /// A new stroke that starts on the selected one redraws that part of it: between where it starts and where it ends on
    /// the stroke, or from where it starts to the end it heads for. Returns false when it does not start on the stroke.
    /// </summary>
    private bool RedrawPart(Segment sel, List<double[]> pts, double tol, double zoom)
    {
        if (pts.Count < 2) return false;
        var path = PathOf(sel).Select(q => new[] { q[0], q[1], q.Length > 2 ? q[2] : 0, 0 }).ToList();
        if (path.Count < 2) return false;
        (int I, double D) Nearest(double[] p)
        {
            int bi = 0; double bd = double.MaxValue;
            for (int i = 0; i < path.Count; i++)
            {
                double d = (path[i][0] - p[0]) * (path[i][0] - p[0]) + (path[i][1] - p[1]) * (path[i][1] - p[1]);
                if (d < bd) { bd = d; bi = i; }
            }
            return (bi, Math.Sqrt(bd));
        }
        var (ia, da) = Nearest(pts[0]);
        if (da > tol) return false;
        var (ib, db) = Nearest(pts[^1]);
        List<double[]> joined;
        if (db <= tol && Math.Abs(ib - ia) > 2)
        {
            if (ia <= ib) joined = [.. path.Take(ia), .. pts, .. path.Skip(ib + 1)];
            else { var rev = Enumerable.Reverse(pts).ToList(); joined = [.. path.Take(ib), .. rev, .. path.Skip(ia + 1)]; }
        }
        else
        {
            // heading along the stroke: its tail is replaced; heading back: its head
            int j = Math.Min(ia + 1, path.Count - 1), i0 = Math.Max(0, j - 1);
            double tx = path[j][0] - path[i0][0], ty = path[j][1] - path[i0][1];
            var far = pts[Math.Min(pts.Count - 1, 8)];
            bool forward = (far[0] - pts[0][0]) * tx + (far[1] - pts[0][1]) * ty >= 0;
            if (forward) joined = [.. path.Take(ia), .. pts];
            else { var rev = Enumerable.Reverse(pts).ToList(); joined = [.. rev, .. path.Skip(ia + 1)]; }
        }
        if (joined.Count < 2) return false;
        sel.Raw ??= sel.Stroke;
        sel.Stroke = joined;
        try { sel.Fit = StrokeGeometry.Fit(joined, zoom, Fidelity, Math.Clamp(StreamLine / 100.0, 0, 1)); } catch { sel.Fit = null; }
        sel.Edited = true;
        return true;
    }

    /// <summary>Delete: the selected stroke goes.</summary>
    public bool DeleteSelectedStroke()
    {
        if (SelectedStroke is not { } s) return false;
        Checkpoint();
        Ann.Segments.Remove(s);
        SelectedOrder = 0;
        Refresh();
        return true;
    }

    public void BackspacePoint()
    {
        if (Drawing.Count > 0) { Checkpoint(); Drawing.RemoveAt(Drawing.Count - 1); Redraw?.Invoke(); }
    }

    public void CancelDrawing() { Drawing.Clear(); SelectedOrder = 0; Redraw?.Invoke(); }

    public void Undo() => UndoStep();

    /// <summary>Tab: skip the entry / exit of this letter, or move to the next letter.</summary>
    public void SkipStep()
    {
        var b = Body(Active);
        if (b != null && Tool == "entry") b.EntrySkipped = true;
        if (b != null && Tool == "exit") b.ExitSkipped = true;
        if (b == null && Tool == "letter" && Chips.Count > 0) { Active = (Active + 1) % Chips.Count; Refresh(); return; }
        Advance();
    }

    public void SetToolByKey(int n)
    {
        if (n < 1 || n > Tools.Count) return;
        EditMode = "";
        Tool = Tools[n - 1].Key;
    }

    internal async void ShowToast(string text)
    {
        Toast = text;
        await Task.Delay(2600);
        if (Toast == text) Toast = "";
    }

    // ------------------------------------------------------------------ commands
    [RelayCommand] private void SelectChip(ChipVm? chip)
    {
        if (chip == null) return;
        Active = chip.Chip.Index;
        Tool = StepFor(Active);
        Refresh();
    }

    /// <summary>A tool picked in the Tools panel: it works at once (a picked drawing or picture is let go).</summary>
    [RelayCommand] private void SetTool(string? key) { if (key == null) return; EditMode = ""; Tool = key; NotifyModeButtons(); }

    [RelayCommand] private void DeleteSegment(SegmentRow? row)
    {
        if (row == null) return;
        Checkpoint();
        Ann.Segments.Remove(row.Segment);
        Refresh();
    }

    [RelayCommand] private void ClearAll()
    {
        Checkpoint();
        Ann.Segments.Clear();
        Drawing.Clear();
        Active = 0;
        Tool = "letter";
        Refresh();
    }

    [RelayCommand]
    public void Save()
    {
        if (IsDesign) { SaveDocument(); return; }
        if (Item == null) return;
        if (Ann.Segments.Count == 0) { ShowToast(Loc.T("Ann.NeedBody")); return; }
        if (!EnsureStyle()) return;   // an artboard: its style first (cancelled: nothing is saved)
        var (all, n) = SaveWork(Item, Ann);
        PublishToLibrary();
        ShowToast(all ? Loc.F("Ann.Saved", n) : Loc.T("Ann.Partial"));
        if (CurrentTab != null) CurrentTab.IsDirty = false;
        OpenNext(Item.Id);
    }

    /// <summary>Saves the tab in front without moving on (Ctrl+S; closing a tab: "Save"). False when the style window was cancelled.</summary>
    public bool SaveInPlace()
    {
        if (IsDesign) return SaveDesign(askPath: false);
        if (Item == null || Ann.Segments.Count == 0) { if (CurrentTab != null) CurrentTab.IsDirty = false; return true; }
        if (!EnsureStyle()) return false;
        SaveWork(Item, Ann);
        PublishToLibrary();
        if (CurrentTab != null) CurrentTab.IsDirty = false;
        return true;
    }

    /// <summary>Writes a segmentation and cuts its letters into the letter library: (every letter done, letters cut).</summary>
    private (bool All, int Letters) SaveWork(LibraryItem item, Annotation ann)
    {
        var letters = Arabic.Letters(ann.Text);
        bool all = letters.Count > 0 && letters.All(c => ann.Segments.Any(x => x.Chip == c.Index && x.Kind is "letter" or "stroke"));
        ann.State = all ? "done" : "partial";
        try { _main.Annotations.Save(ann); }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
        int n = LetterExporter.Export(item, ann, item.PathOf(item.Png), _main.Letters, _main.StyleLabelOf(item));
        _main.RefreshCounts();
        return (all, n);
    }

    /// <summary>Asks the text and size of a new artboard, then opens it.</summary>
    public Func<(string Text, int W, int H, string? Picture)?>? NewArtboardDialog { get; set; }

    [RelayCommand]
    private void NewArtboard()
    {
        // Design Mode: a new document (Knowledge Studio's + makes a training artboard)
        if (IsDesign) { _main.FileNewCommand.Execute(null); return; }
        if (NewArtboardDialog?.Invoke() is not { } r) return;
        if (_main.NewArtboard(r.Text, r.W, r.H) is { } item)
        {
            OpenInNewTab(item.Id);
            if (r.Picture is { } pic) SetReference(pic);   // the picture chosen in the window, placed and picked
        }
    }

    /// <summary>Every tab closed: the next piece to segment opens.</summary>
    [RelayCommand] private void OpenNextPiece() { NoTabs = false; OpenNext(0); }

    [RelayCommand] private void Skip() { if (Item != null && LeaveCurrent()) OpenNext(Item.Id); }

    [RelayCommand]
    private void Previous()
    {
        if (_history.Count == 0 || !LeaveCurrent()) return;
        Open(_history.Pop(), remember: false);
    }

    /// <summary>Before the tab in front shows another piece: its unsaved work is saved, dropped, or the move is cancelled.</summary>
    private bool LeaveCurrent()
    {
        if (CurrentTab is not { IsDirty: true } t) return true;
        var answer = AskSaveDialog?.Invoke(Loc.F("Tabs.AskSave", t.Text.Length > 0 ? t.Text : t.IdText)) ?? false;
        if (answer == null) return false;
        if (answer == true && !SaveInPlace()) return false;
        t.IsDirty = false;
        return true;
    }

    private void Persist()
    {
        try { _main.Annotations.Save(Ann); }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
    }
}
