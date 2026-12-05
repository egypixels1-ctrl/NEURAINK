using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>A reference picture placed on the artboard (its data, and the picture loaded).</summary>
public sealed class PlacedPicture
{
    public required RefPicture Data { get; init; }
    public BitmapSource? Image { get; set; }
    public Rect Rect => Image is { } i ? new Rect(Data.X, Data.Y, i.PixelWidth * Data.Scale, i.PixelHeight * Data.Scale) : Rect.Empty;
    public string Name => !string.IsNullOrWhiteSpace(Data.Name) ? Data.Name! : Path.GetFileNameWithoutExtension(Data.File);
}

/// <summary>
/// Reference pictures of an artboard (several, each moved / scaled / removed on its own with the Selection tool; a new one is
/// placed at its own size, a little apart from the others, so a small or poor picture is not blown up).
/// </summary>
public sealed partial class AnnotateViewModel
{
    public List<PlacedPicture> Pictures { get; } = [];
    public List<PlacedPicture> PictureSelection { get; } = [];
    public bool ReferenceSelected => PictureSelection.Count > 0;
    public bool HasReference => Pictures.Count > 0;

    /// <summary>The pictures of the artboard, loaded (when a piece opens, after undo).</summary>
    private void LoadPictures()
    {
        Pictures.Clear();
        PictureSelection.Clear();
        if (_board == null) return;
        foreach (var d in _board.Pictures)
            Pictures.Add(new PlacedPicture { Data = d, Image = File.Exists(d.File) ? Images.Load(d.File) : null });
    }

    /// <summary>A click on a picture (drawings above it are taken first): the top one that is shown and not locked.</summary>
    public PlacedPicture? HitPicture(Point p)
    {
        if (!IsArtboard) return null;
        for (int i = Pictures.Count - 1; i >= 0; i--)
        {
            var pic = Pictures[i];
            if (pic.Data.Hidden || pic.Data.Locked || IsLayerLocked(pic.Data.Layer) || IsLayerHidden(pic.Data.Layer)) continue;
            if (pic.Rect.Contains(p)) return pic;
        }
        return null;
    }

    public void SelectPicture(PlacedPicture pic, bool add)
    {
        if (!add) { Selection.Clear(); SelectedOrder = 0; PictureSelection.Clear(); }
        if (add && PictureSelection.Contains(pic)) PictureSelection.Remove(pic);
        else if (!PictureSelection.Contains(pic)) PictureSelection.Add(pic);
        Redraw?.Invoke();
        LayersChanged?.Invoke();
    }

    public Rect PicturesBounds()
    {
        var r = Rect.Empty;
        foreach (var p in PictureSelection) if (!p.Rect.IsEmpty) r.Union(p.Rect);
        return r;
    }

    /// <summary>File ▸ Place, or the picture button: a picture placed on the artboard (several can be).</summary>
    [RelayCommand]
    private void AddReference()
    {
        if (_board == null) { ShowToast(Loc.T("Board.PlaceOnArtboard")); return; }
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Filter = Loc.T("Board.Pictures") + "|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Multiselect = true,
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        foreach (var f in d.FileNames) SetReference(f);
    }

    /// <summary>
    /// A picture placed on the artboard, like Place in Illustrator: at its own size (only a picture larger than the page is
    /// fitted), each new one a little apart from the last, then picked with the Selection tool.
    /// </summary>
    public void SetReference(string file, Point? at = null, bool checkpoint = true, bool keepPicked = false)
    {
        if (_board == null) return;
        var img = Images.Load(file);
        if (img == null) { Dialogs.Error(Loc.T("Board.BadPicture") + "\n" + Path.GetFileName(file)); return; }
        if (checkpoint) Checkpoint();
        double sc = Math.Min(1, Math.Min(_board.Width * 0.9 / img.PixelWidth, _board.Height * 0.9 / img.PixelHeight));
        double w = img.PixelWidth * sc, h = img.PixelHeight * sc;
        double step = 40 * Pictures.Count;
        double x = Math.Clamp((_board.Width - w) / 2 + step, 0, Math.Max(0, _board.Width - w));
        double y = Math.Clamp((_board.Height - h) / 2 + step, 0, Math.Max(0, _board.Height - h));
        // dropped from Explorer: its middle where it was let go
        if (at is { } c) { x = c.X - w / 2; y = c.Y - h / 2; }
        // Design Mode: a picture is part of the work (shown whole); Knowledge Studio: a faint reference to trace over
        var data = new RefPicture { File = file, X = x, Y = y, Scale = sc, Name = Path.GetFileNameWithoutExtension(file), Layer = CurrentLayerId, Opacity = IsDesign ? 1 : null };
        _board.Pictures.Add(data);
        var pic = new PlacedPicture { Data = data, Image = img };
        Pictures.Add(pic);
        AdjustReference = false;
        SaveBoard(now: true);
        NotifyReference();
        // like placing a picture in Illustrator: the Selection tool, the picture picked with its box (move, scale at once);
        // any tool picked after lets it go and works straight away
        EditMode = "select";
        Selection.Clear();
        SelectedOrder = 0;
        if (!keepPicked) PictureSelection.Clear();
        PictureSelection.Add(pic);
        NotifyModeButtons();
        Redraw?.Invoke();
        LayersChanged?.Invoke();
    }

    /// <summary>
    /// Pictures dragged from the Desktop (or any folder) and let go on the artboard: placed where they were let go, each a
    /// little apart from the one before, all picked; one step of Ctrl+Z takes them all back.
    /// </summary>
    public void DropPictures(IReadOnlyList<string> files, Point at)
    {
        if (_board == null || files.Count == 0) return;
        // Design Mode: dropped on an artboard, it comes in front (its layer takes them)
        if (HasFrames && FrameAt(at) is var fi && fi >= 0 && fi != CurrentFrame) CurrentFrame = fi;
        Checkpoint();
        PictureSelection.Clear();
        for (int i = 0; i < files.Count; i++) SetReference(files[i], at + new Vector(40 * i, 40 * i), checkpoint: false, keepPicked: true);
    }

    /// <summary>The picture button of the panel: the pictures picked with the Selection tool.</summary>
    [RelayCommand]
    private void ToggleAdjustReference()
    {
        if (!HasReference) return;
        AdjustReference = false;
        EditMode = "select";
        Selection.Clear();
        SelectedOrder = 0;
        PictureSelection.Clear();
        PictureSelection.AddRange(Pictures.Where(p => !p.Data.Hidden && !p.Data.Locked));
        NotifyModeButtons();
        Redraw?.Invoke();
        LayersChanged?.Invoke();
    }

    private List<(PlacedPicture P, double X, double Y, double S)>? _picBase;

    private void BeginPictureTransform() =>
        _picBase = PictureSelection.Count > 0 ? PictureSelection.Select(p => (p, p.Data.X, p.Data.Y, p.Data.Scale)).ToList() : null;

    private void ApplyPictureTransform(System.Windows.Media.Matrix m)
    {
        if (_picBase == null) return;
        double k = Math.Sqrt(Math.Abs(m.M11 * m.M22 - m.M12 * m.M21));
        foreach (var (p, x, y, s) in _picBase)
        {
            // a picture moves and scales with the rest (it does not turn)
            var tl = m.Transform(new Point(x, y));
            p.Data.Scale = Math.Clamp(s * k, 0.02, 40);
            p.Data.X = tl.X; p.Data.Y = tl.Y;
        }
        NotifyReference();
    }

    private void EndPictureTransform()
    {
        if (_picBase == null) return;
        _picBase = null;
        SaveBoard(now: true);
    }

    private void DeletePictures(IEnumerable<PlacedPicture> pics)
    {
        if (_board == null) return;
        foreach (var p in pics.ToList()) { _board.Pictures.Remove(p.Data); Pictures.Remove(p); PictureSelection.Remove(p); }
        SaveBoard(now: true);
        NotifyReference();
    }

    /// <summary>The pictures (and the artboards of a Design Mode document) as text, for undo.</summary>
    private string PicturesState() => _board == null ? "" :
        System.Text.Json.JsonSerializer.Serialize(_board.Pictures) + "\u0001" + System.Text.Json.JsonSerializer.Serialize(_board.Frames);

    private void RestorePictures(string? state)
    {
        if (_board == null || state == null || state == PicturesState()) return;
        try
        {
            var parts = state.Split('\u0001');
            var list = System.Text.Json.JsonSerializer.Deserialize<List<RefPicture>>(parts[0]) ?? [];
            if (parts.Length > 1) { _board.Frames = System.Text.Json.JsonSerializer.Deserialize<List<BoardFrame>>(parts[1]); FramesChanged(); }
            var images = Pictures.Where(p => p.Image != null).GroupBy(p => p.Data.File).ToDictionary(g => g.Key, g => g.First().Image);
            _board.Pictures = list;
            Pictures.Clear();
            PictureSelection.Clear();
            foreach (var d in list)
                Pictures.Add(new PlacedPicture { Data = d, Image = images.TryGetValue(d.File, out var im) ? im : File.Exists(d.File) ? Images.Load(d.File) : null });
            SaveBoard(now: true);
            NotifyReference();
        }
        catch { }
    }
}
