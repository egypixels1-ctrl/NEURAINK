using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>A size of the Home screen's "Start a new file fast" (in pixels at 96 dpi, as the documents are written).</summary>
public sealed record HomePreset(string TitleKey, string Glyph, int Width, int Height)
{
    /// <summary>A name given by hand (⋮ ▸ Edit size), and whether the size was changed.</summary>
    public string? Custom { get; init; }
    public bool Changed { get; init; }
    public string Title => Custom ?? Loc.T(TitleKey);
    /// <summary>Its size in the unit chosen in File ▸ New Document (px, mm, cm, in, pt), and its aspect.</summary>
    public string SizeText => Views.NewDocumentWindow.SizeIn(Width, Height, HomeViewModel.Unit);
    public string RatioText => Views.NewDocumentWindow.RatioOf(Width, Height);
}

/// <summary>A work of the Home screen's Recent: a document, or a design of Knowledge Studio.</summary>
public sealed partial class HomeWork : ObservableObject
{
    public required RecentWork Data { get; init; }
    public required string Name { get; init; }
    /// <summary>Where it is (the document's folder, or the design's number and style).</summary>
    public required string Where { get; init; }
    public long Size { get; init; }
    public string? PictureFile { get; init; }
    public bool IsDesign => Data.Kind == "design";
    public string KindText => Loc.T(IsDesign ? "Nav.Design" : "Nav.Annotate");
    public string Ago => HomeViewModel.AgoText(Data.At);
    public string SizeText => Size <= 0 ? "" : Size < 1024 * 1024 ? $"{Size / 1024.0:0} KB" : $"{Size / 1024.0 / 1024.0:0.0} MB";
    [ObservableProperty] private BitmapSource? _thumb;

    /// <summary>A document of several artboards: their pictures (Home turns through them with ‹ ›).</summary>
    public int Pages { get; init; } = 1;
    public bool HasPages => Pages > 1;
    public string PagesText => Loc.F("Home.Artboards", Pages);
    [ObservableProperty] private int _page;
    public string PageText => $"{Page + 1} / {Pages}";
    partial void OnPageChanged(int value) => OnPropertyChanged(nameof(PageText));
    /// <summary>Over the picture: where it is and when it was changed.</summary>
    public string Tip => Data.Path != null ? $"{Data.Path}\n{System.IO.File.GetLastWriteTime(Data.Path):yyyy-MM-dd HH:mm}" : Where;
}

/// <summary>
/// The Home screen (like Illustrator's): New file and Open on the left; the sizes to start a file fast; the recent works with
/// their pictures, sorted (Recent / Name / Size / Kind, up or down), shown all or one studio's, filtered by name, as a grid or
/// a list. The program opens on it (or, by Settings, on the page shown last).
/// </summary>
public sealed partial class HomeViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    public HomeViewModel(MainViewModel main) { _main = main; Unit = main.Settings.DocUnit; }

    /// <summary>The unit sizes are shown in (File ▸ New Document's).</summary>
    public static string Unit { get; set; } = "px";

    /// <summary>The picture of one artboard of a document (Home turns through them).</summary>
    public static string PagePath(string thumb, int i) => Path.Combine(Path.GetDirectoryName(thumb)!, $"{Path.GetFileNameWithoutExtension(thumb)}-{i}.png");

    /// <summary>Where the pictures of the documents are kept (with the settings).</summary>
    public static string ThumbPath(string document)
    {
        uint h = 2166136261;
        foreach (var c in document.ToLowerInvariant()) { h ^= c; h *= 16777619; }
        return Path.Combine(SettingsStore.Folder, "Thumbs", $"{h:x8}.png");
    }

    /// <summary>The five sizes, as changed by hand (⋮ ▸ Edit size) or as they came.</summary>
    public IReadOnlyList<HomePreset> Presets => AllPresets.Select(p =>
        _main.Settings.DocOverrides.TryGetValue("home/" + p.TitleKey, out var o)
            ? p with { Width = (int)Math.Round(o.Width * Views.NewDocumentWindow.PxPer(o.Unit)), Height = (int)Math.Round(o.Height * Views.NewDocumentWindow.PxPer(o.Unit)), Custom = o.Name, Changed = true }
            : p).ToList();

    /// <summary>⋮ ▸ Edit size of a size on Home.</summary>
    public void EditPreset(HomePreset p)
    {
        var shown = new DocPreset { Name = p.Title, Width = p.Width, Height = p.Height, Unit = "px" };
        if (Views.PresetEditWindow.Ask(null, shown, Unit) is not { } n) return;
        _main.Settings.DocOverrides["home/" + p.TitleKey] = n;
        _main.SaveSettings();
        OnPropertyChanged(nameof(Presets));
    }

    /// <summary>⋮ ▸ Back to its own size.</summary>
    public void ResetPreset(HomePreset p)
    {
        if (_main.Settings.DocOverrides.Remove("home/" + p.TitleKey)) { _main.SaveSettings(); OnPropertyChanged(nameof(Presets)); }
    }

    public static IReadOnlyList<HomePreset> AllPresets { get; } =
    [
        new("Home.A4", "", 794, 1123),
        new("Home.Card", "", 321, 208),
        new("Home.Panel", "", 1890, 2646),
        new("Home.Square", "", 1080, 1080),
        new("Home.FullHd", "", 1920, 1080),
    ];

    public ObservableCollection<HomeWork> Works { get; } = [];
    [ObservableProperty] private bool _isEmpty;

    [ObservableProperty] private string _filter = "";
    partial void OnFilterChanged(string value) => Refresh();

    public string Sort => _main.Settings.HomeSort;
    public bool SortUp => _main.Settings.HomeSortUp;
    public string Show => _main.Settings.HomeShow;
    public bool IsList => _main.Settings.HomeList;
    public bool IsGrid => !IsList;
    public string SortText => Loc.T(Sort switch { "name" => "Home.SortName", "size" => "Home.SortSize", "kind" => "Home.SortKind", _ => "Home.SortRecent" });

    public bool SortRecent => Sort == "recent";
    public bool SortName => Sort == "name";
    public bool SortSize => Sort == "size";
    public bool SortKind => Sort == "kind";
    public bool ShowAll => Show == "all";
    public bool ShowDesign => Show == "design";
    public bool ShowKnowledge => Show == "knowledge";

    [RelayCommand]
    private void SetSort(string? key)
    {
        if (key is not ("recent" or "name" or "size" or "kind")) return;
        _main.Settings.HomeSort = key;
        Save();
    }

    [RelayCommand]
    private void SetShow(string? key)
    {
        if (key is not ("all" or "design" or "knowledge")) return;
        _main.Settings.HomeShow = key;
        Save();
    }

    [RelayCommand] private void FlipSort() { _main.Settings.HomeSortUp = !_main.Settings.HomeSortUp; Save(); }
    [RelayCommand] private void SetList(string? list) { _main.Settings.HomeList = list == "list"; Save(); }

    private void Save()
    {
        _main.SaveSettings();
        foreach (var n in new[] { nameof(Sort), nameof(SortUp), nameof(Show), nameof(IsList), nameof(IsGrid), nameof(SortText), nameof(SortRecent), nameof(SortName),
                     nameof(SortSize), nameof(SortKind), nameof(ShowAll), nameof(ShowDesign), nameof(ShowKnowledge) })
            OnPropertyChanged(n);
        Refresh();
    }

    /// <summary>Something was saved or opened: the list is read again when Home shows.</summary>
    public void Changed() { if (_main.CurrentPage == this) Refresh(); }

    public void Refresh()
    {
        var works = new List<HomeWork>();
        foreach (var r in _main.Settings.RecentWork.ToList())
            if (Make(r) is { } w) works.Add(w);
        IEnumerable<HomeWork> list = works;
        if (Show != "all") list = list.Where(w => w.Data.Kind == Show);
        var words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        list = list.Where(w => words.All(q => w.Name.Contains(q, StringComparison.OrdinalIgnoreCase)));
        // the direction: newest / A→Z / biggest / Design Mode first … and the arrow turns it round
        list = Sort switch
        {
            "name" => list.OrderBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase),
            "size" => list.OrderByDescending(w => w.Size),
            "kind" => list.OrderBy(w => w.IsDesign ? 0 : 1).ThenByDescending(w => w.Data.At),
            _ => list.OrderByDescending(w => w.Data.At),
        };
        var shown = list.ToList();
        if (SortUp) shown.Reverse();
        Works.Clear();
        foreach (var w in shown) Works.Add(w);
        IsEmpty = Works.Count == 0;
        foreach (var w in shown) LoadThumb(w);
    }

    private HomeWork? Make(RecentWork r)
    {
        try
        {
            if (r.Path != null)
            {
                if (!File.Exists(r.Path)) return null;
                var thumb = ThumbPath(r.Path);
                // its artboards: how many, and the one in front when it was saved
                int pages = 1, current = 0;
                try
                {
                    var info = Path.ChangeExtension(thumb, ".json");
                    if (File.Exists(info))
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(info));
                        pages = Math.Max(1, doc.RootElement.GetProperty("count").GetInt32());
                        current = Math.Clamp(doc.RootElement.GetProperty("current").GetInt32(), 0, pages - 1);
                    }
                }
                catch { }
                return new HomeWork
                {
                    Data = r, Name = Path.GetFileName(r.Path), Where = Path.GetDirectoryName(r.Path) ?? "", Size = new FileInfo(r.Path).Length,
                    PictureFile = File.Exists(thumb) ? thumb : null, Pages = pages, Page = current,
                };
            }
            if (_main.GetItem(r.Id) is not { } item) return null;
            var png = item.PathOf(item.Png);
            return new HomeWork
            {
                Data = r, Name = string.IsNullOrWhiteSpace(item.Text) ? $"#{item.Id}" : item.Text, Where = $"#{item.Id}",
                Size = File.Exists(png) ? new FileInfo(png).Length : 0, PictureFile = File.Exists(png) ? png : null,
            };
        }
        catch { return null; }
    }

    private static async void LoadThumb(HomeWork w)
    {
        if (w.PictureFile == null) return;
        try { w.Thumb = await Images.LoadAsync(w.PictureFile, 360); } catch { }
    }

    /// <summary>The last works of a studio (the empty page of Design Mode lists them).</summary>
    public IReadOnlyList<HomeWork> RecentOf(string kind, int count)
    {
        var list = new List<HomeWork>();
        foreach (var r in _main.Settings.RecentWork.Where(r => r.Kind == kind).OrderByDescending(r => r.At))
        {
            if (Make(r) is { } w) list.Add(w);
            if (list.Count >= count) break;
        }
        foreach (var w in list) LoadThumb(w);
        return list;
    }

    /// <summary>"14 hours ago", "3 days ago" … like Illustrator's Recent.</summary>
    public static string AgoText(DateTime at)
    {
        var d = DateTime.Now - at;
        if (d.TotalMinutes < 1) return Loc.T("Home.Now");
        if (d.TotalHours < 1) return Loc.F("Home.Minutes", (int)d.TotalMinutes);
        if (d.TotalDays < 1) return Loc.F("Home.Hours", (int)d.TotalHours);
        if (d.TotalDays < 30) return Loc.F("Home.Days", (int)d.TotalDays);
        if (d.TotalDays < 365) return Loc.F("Home.Months", (int)(d.TotalDays / 30));
        return at.ToString("yyyy-MM-dd");
    }

    /// <summary>‹ › over a document's picture: its other artboards.</summary>
    [RelayCommand] private void NextPage(HomeWork? w) => TurnPage(w, 1);
    [RelayCommand] private void PrevPage(HomeWork? w) => TurnPage(w, -1);

    private static async void TurnPage(HomeWork? w, int step)
    {
        if (w is not { HasPages: true, Data.Path: { } path }) return;
        w.Page = (w.Page + step + w.Pages) % w.Pages;
        var file = PagePath(ThumbPath(path), w.Page);
        if (File.Exists(file)) { try { w.Thumb = await Images.LoadAsync(file, 360); } catch { } }
    }

    // ------------------------------------------------------------------ actions
    [RelayCommand] private void NewFile() => _main.FileNewCommand.Execute(null);
    [RelayCommand] private void OpenFile() => _main.FileOpenCommand.Execute(null);

    [RelayCommand]
    private void NewFrom(HomePreset? p)
    {
        if (p == null) return;
        if (!_main.Database.Exists) { Dialogs.Error(Loc.T("Db.NotSet")); return; }
        _main.Go(_main.Design);
        _main.Design.NewDocument(p.Title, p.Width, p.Height, "white");
    }

    [RelayCommand]
    private void Open(HomeWork? w)
    {
        if (w == null) return;
        if (w.Data.Path != null) { _main.OpenDocument(w.Data.Path); return; }
        _main.OpenAnnotate(w.Data.Id, newTab: true);
    }

    [RelayCommand]
    private void Reveal(HomeWork? w)
    {
        if (w == null) return;
        var file = w.Data.Path ?? w.PictureFile;
        if (file == null) return;
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\""); } catch { }
    }

    [RelayCommand]
    private void Forget(HomeWork? w)
    {
        if (w == null) return;
        _main.Settings.RecentWork.Remove(w.Data);
        _main.SaveSettings();
        Works.Remove(w);
        IsEmpty = Works.Count == 0;
    }
}
