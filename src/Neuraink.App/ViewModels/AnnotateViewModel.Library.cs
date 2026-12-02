using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// A piece written on an artboard goes into the library when it is saved (Ctrl+S, Save &amp; next): its .ai document into the
/// folder of its style (asked the first time, in a window of the style cards), a PNG of it for the library's grid, and a row
/// of the report — marked "ai" in the library. A name taken already becomes "name (2)", "name (3)" … without asking.
/// </summary>
public sealed partial class AnnotateViewModel
{
    /// <summary>The window of the style cards (style folders, the one ready) → the folder picked, or null (set by the view).</summary>
    public Func<IReadOnlyList<string>, string?, string?>? PickStyleDialog { get; set; }

    /// <summary>The style of the artboard in front ("" for a library piece or an artboard not saved yet).</summary>
    public string BoardStyle => _board?.Style ?? "";

    /// <summary>
    /// Before an artboard is saved: its style, asked once (then remembered). False when the window was cancelled — then
    /// nothing is saved.
    /// </summary>
    private bool EnsureStyle()
    {
        if (_board == null || !_main.Database.Exists || !string.IsNullOrEmpty(_board.Style)) return true;
        var ready = _main.Settings.LastBoardStyle is { Length: > 0 } last && _main.StyleFolders.Contains(last) ? last : _main.CurrentStyle;
        var pick = PickStyleDialog?.Invoke(_main.StyleFolders, ready);
        if (string.IsNullOrWhiteSpace(pick)) return false;
        _board.Style = pick;
        _main.Settings.LastBoardStyle = pick;
        _main.SaveSettings();
        SaveBoard(now: true);
        return true;
    }

    private static string SafeName(string text) =>
        string.Join("_", (text ?? "").Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();

    /// <summary>The name without its "(2)".</summary>
    private static string BaseOf(string name) => System.Text.RegularExpressions.Regex.Replace(name, @"\s*\(\d+\)$", "");

    /// <summary>
    /// After a save: an artboard goes into its style folder of the library (.ai, picture, row); a design of the library drawn
    /// over with the brush gets an .ai copy of the drawing beside it ("محمد (2)"). Saved again, the same files are updated.
    /// </summary>
    private void PublishToLibrary()
    {
        if (Item == null || Image == null || !_main.Database.Exists) return;
        try
        {
            if (_board != null) PublishBoard(_board);
            else PublishDrawing(Item);
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
    }

    private void PublishBoard(Artboard board)
    {
        if (string.IsNullOrEmpty(board.Style)) return;
        var folder = Path.Combine(_main.Database.LibraryRoot, board.Style);
        var lib = new Library(folder);
        var mine = lib.Items.FirstOrDefault(i => i.Id == board.Id);
        // its folder: where it is already; a new one goes into the Gallery's folder that is open (the same style), else the style folder
        var dir = mine?.Dir ?? (string.Equals(board.Style, _main.CurrentStyle, StringComparison.OrdinalIgnoreCase) ? _main.LibraryPage.CurrentDir : "");
        var text = Ann.Text.Trim();
        var baseName = SafeName(text.Length > 0 ? text : $"NEURAINK {board.Id}");
        var name = board.LibraryName;
        if (name == null || BaseOf(name) != baseName)
        {
            if (name != null) RemoveFiles(folder, mine?.Dir ?? dir, name);
            name = FreeIn(folder, dir, baseName, lib.Items.Where(i => i.Id != board.Id));
            board.LibraryName = name;
            SaveBoard(now: true);
        }
        WriteDesign(folder, dir, name, board.Id, 0, withPictures: true);
    }

    /// <summary>A design of the library drawn over with the brush: its drawing as an .ai design beside it.</summary>
    private void PublishDrawing(LibraryItem item)
    {
        if (item.IsArtboard || item.Folder.Length == 0 || item.IsAi) return;
        if (!Ann.Segments.Any(s => s.Brush != null && s.Stroke is { Count: > 0 } && !IsHidden(s))) return;
        var folder = item.Folder;
        var lib = new Library(folder);
        var copy = lib.Items.FirstOrDefault(i => i.SourceId == item.Id);
        string dir, name;
        int id;
        if (copy != null)
        {
            dir = copy.Dir;
            name = Path.GetFileNameWithoutExtension(copy.Ai);
            id = copy.Id;
        }
        else
        {
            dir = item.Dir;
            var text = item.Text.Trim();
            name = FreeIn(folder, dir, SafeName(text.Length > 0 ? text : $"NEURAINK {item.Id}"), lib.Items.Where(i => i.Id != item.Id).Append(item));
            id = LibraryEditor.NextId(folder, _main.Database.UsedIds());
        }
        WriteDesign(folder, dir, name, id, item.Id, withPictures: false);
    }

    /// <summary>The text when it is free in the folder (and no other design has it), else "text (2)", "text (3)" …</summary>
    private static string FreeIn(string folder, string dir, string baseName, IEnumerable<LibraryItem> others)
    {
        var all = others.ToList();
        return LibraryEditor.FreeName(baseName, n =>
            File.Exists(LibraryFolders.Full(folder, LibraryFolders.Join(dir, n + ".ai"))) ||
            File.Exists(LibraryFolders.Full(folder, LibraryFolders.Join(dir, n + ".png"))) ||
            (n == baseName && all.Any(i => SafeName(i.Text) == baseName)));
    }

    /// <summary>The .ai document and the picture of the grid (the drawing, black on white, cut to its ink) in a folder, and the row.</summary>
    private void WriteDesign(string folder, string dir, string name, int id, int source, bool withPictures)
    {
        _main.QuietWatch(5);
        var full = LibraryFolders.Full(folder, dir);
        Directory.CreateDirectory(full);
        var shapes = ShownShapes();
        string aiRel = LibraryFolders.Join(dir, name + ".ai"), pngRel = LibraryFolders.Join(dir, name + ".png");
        DocumentFiles.SaveAi(LibraryFolders.Full(folder, aiRel), shapes, withPictures ? ShownPictures() : new List<DocumentFiles.Picture>(), Image!.PixelWidth, Image.PixelHeight, Package());
        var box = Rect.Empty;
        foreach (var s in shapes) box.Union(s.Outline.Bounds);
        if (box.IsEmpty) box = new Rect(0, 0, Image.PixelWidth, Image.PixelHeight);
        else
        {
            double pad = Math.Max(24, Math.Max(box.Width, box.Height) * 0.06);
            box.Inflate(pad, pad);
            box.Intersect(new Rect(0, 0, Image.PixelWidth, Image.PixelHeight));
        }
        DocumentFiles.SavePng(LibraryFolders.Full(folder, pngRel), shapes, Image.PixelWidth, Image.PixelHeight, 1, transparent: false, crop: box);
        var row = new Dictionary<string, string>
        {
            ["id"] = id.ToString(), ["file"] = aiRel, ["status"] = "clean", ["text"] = Ann.Text.Trim(),
            ["clean_png"] = pngRel, ["svg"] = "", ["thumb"] = pngRel, ["ai"] = aiRel, ["source"] = source > 0 ? source.ToString() : "",
            ["width"] = ((int)box.Width).ToString(), ["height"] = ((int)box.Height).ToString(),
            ["note"] = source > 0 ? $"drawn over #{source}" : $"artboard #{id}",
        };
        if (!LibraryEditor.UpdateRow(folder, id, row)) LibraryEditor.AddRow(folder, row);
        _main.RefreshLibrary();
        _main.QuietWatch(3);
    }

    private static void RemoveFiles(string folder, string dir, string name)
    {
        foreach (var rel in new[] { LibraryFolders.Join(dir, name + ".ai"), LibraryFolders.Join(dir, name + ".png") })
            try { var f = LibraryFolders.Full(folder, rel); if (File.Exists(f)) File.Delete(f); } catch { }
    }

    /// <summary>File ▸ Change style…: the artboard's piece moves to another style folder of the library.</summary>
    [RelayCommand]
    public void ChangeStyle()
    {
        if (_board == null || Item == null) { ShowToast(Loc.T("Style.OnlyArtboards")); return; }
        if (!_main.Database.Exists) { Dialogs.Error(Loc.T("Db.NotSet")); return; }
        var pick = PickStyleDialog?.Invoke(_main.StyleFolders, _board.Style ?? _main.CurrentStyle);
        if (string.IsNullOrWhiteSpace(pick) || pick == _board.Style) return;
        if (_board.Style is { Length: > 0 } old && _board.LibraryName is { } name)
        {
            var folder = Path.Combine(_main.Database.LibraryRoot, old);
            var was = new Library(folder).Items.FirstOrDefault(i => i.Id == _board.Id);
            LibraryEditor.RemoveRows(folder, [_board.Id]);
            RemoveFiles(folder, was?.Dir ?? "", name);
        }
        _board.Style = pick;
        _board.LibraryName = null;
        _main.Settings.LastBoardStyle = pick;
        _main.SaveSettings();
        SaveBoard(now: true);
        if (Ann.Segments.Count > 0)
        {
            SaveWork(Item, Ann);
            PublishToLibrary();
            if (CurrentTab != null) CurrentTab.IsDirty = false;
        }
        else _main.RefreshLibrary();
        OnPropertyChanged(nameof(BoardStyle));
        ShowToast(Loc.F("Style.Moved", MainViewModel.StyleDisplay(pick)));
    }

    /// <summary>After a piece is opened from the Tashkeel / Ornaments pages: its drawing of that order picked.</summary>
    public void PickByOrder(int order, string kind)
    {
        var s = Ann.Segments.FirstOrDefault(x => x.Order == order && x.Kind == kind) ?? Ann.Segments.FirstOrDefault(x => x.Kind == kind);
        if (s == null) return;
        if (EditMode != "select") { EditMode = "select"; NotifyModeButtons(); }
        Selection.Clear();
        PictureSelection.Clear();
        Selection.Add(s);
        ExpandToGroups();
        Redraw?.Invoke();
        LayersChanged?.Invoke();
    }
}
