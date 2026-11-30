using System.IO;
using System.Windows;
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

    /// <summary>The artboard in front written into its style folder of the library (.ai, PNG, row); its row is kept up to date.</summary>
    private void PublishToLibrary()
    {
        if (_board is not { Style: { Length: > 0 } style } board || Item == null || Image == null || !_main.Database.Exists) return;
        try
        {
            var folder = Path.Combine(_main.Database.LibraryRoot, style);
            var text = Ann.Text.Trim();
            var baseName = SafeName(text.Length > 0 ? text : $"NEURAINK {board.Id}");
            // the name: kept once given (while the text stays the same); else the text, or "text (2)" … when it is taken
            var name = board.LibraryName;
            if (name == null || BaseOf(name) != baseName)
            {
                if (name != null) RemoveFiles(folder, name);
                var others = new Library(folder).Items.Where(i => i.Id != board.Id).ToList();
                name = LibraryEditor.FreeName(baseName, n =>
                    File.Exists(Path.Combine(folder, "ai", n + ".ai")) || File.Exists(Path.Combine(folder, "clean_png", n + ".png")) ||
                    (n == baseName && others.Any(i => SafeName(i.Text) == baseName)));
                board.LibraryName = name;
                SaveBoard(now: true);
            }
            Directory.CreateDirectory(Path.Combine(folder, "ai"));
            Directory.CreateDirectory(Path.Combine(folder, "clean_png"));
            var shapes = ShownShapes();
            DocumentFiles.SaveAi(Path.Combine(folder, "ai", name + ".ai"), shapes, ShownPictures(), Image.PixelWidth, Image.PixelHeight, Package());
            // the picture of the grid: the drawing, black on white, cut to its ink with a margin
            var box = Rect.Empty;
            foreach (var s in shapes) box.Union(s.Outline.Bounds);
            if (box.IsEmpty) box = new Rect(0, 0, Image.PixelWidth, Image.PixelHeight);
            else
            {
                double pad = Math.Max(24, Math.Max(box.Width, box.Height) * 0.06);
                box.Inflate(pad, pad);
                box.Intersect(new Rect(0, 0, Image.PixelWidth, Image.PixelHeight));
            }
            DocumentFiles.SavePng(Path.Combine(folder, "clean_png", name + ".png"), shapes, Image.PixelWidth, Image.PixelHeight, 1, transparent: false, crop: box);
            var row = new Dictionary<string, string>
            {
                ["id"] = board.Id.ToString(), ["file"] = $"ai/{name}.ai", ["status"] = "clean", ["text"] = Ann.Text.Trim(),
                ["clean_png"] = $"clean_png/{name}.png", ["svg"] = "", ["thumb"] = $"clean_png/{name}.png", ["ai"] = $"ai/{name}.ai",
                ["width"] = ((int)box.Width).ToString(), ["height"] = ((int)box.Height).ToString(), ["note"] = $"artboard #{board.Id}",
            };
            if (!LibraryEditor.UpdateRow(folder, board.Id, row)) LibraryEditor.AddRow(folder, row);
            _main.RefreshLibrary();
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
    }

    private static void RemoveFiles(string folder, string name)
    {
        foreach (var rel in new[] { Path.Combine("ai", name + ".ai"), Path.Combine("clean_png", name + ".png") })
            try { var f = Path.Combine(folder, rel); if (File.Exists(f)) File.Delete(f); } catch { }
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
            LibraryEditor.RemoveRows(folder, [_board.Id]);
            RemoveFiles(folder, name);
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
