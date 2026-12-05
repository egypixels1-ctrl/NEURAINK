using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>A row of the Artboards panel of a Design Mode document.</summary>
public sealed partial class FrameRow : ObservableObject
{
    public required BoardFrame Frame { get; init; }
    public required int Index { get; init; }
    public string Name => Frame.Name;
    public string Info => $"{Frame.W:0} × {Frame.H:0}";
    public string Number => (Index + 1).ToString("00");
    [ObservableProperty] private bool _isCurrent;
}

/// <summary>
/// The artboards of a Design Mode document (like Illustrator's, added like Photoshop's): several pages side by side on one big
/// pasteboard. + adds one beside the current (same size) with a layer of its own; the Artboard tool (Shift+O) moves them (with
/// what is on them), sizes them, makes copies (Alt + drag; with or without what is on them); their names stand above them.
/// The layers stay apart from them, like Illustrator's: an artboard only frames what is written out.
/// </summary>
public sealed partial class AnnotateViewModel
{
    /// <summary>The gap between artboards set side by side (pixels).</summary>
    public const double FrameGap = 80;

    /// <summary>The pasteboard: about 11.5 m on each side (twice Illustrator's), in pixels.</summary>
    public const double Pasteboard = 43690;

    public bool HasFrames => IsDesign && _board != null;

    /// <summary>The artboards (the first is the page itself, unless moved).</summary>
    public List<BoardFrame> Frames
    {
        get
        {
            if (_board == null) return [];
            if (_board.Frames is not { Count: > 0 })
                _board.Frames = [new BoardFrame { Name = Loc.F("Artboards.Default", 1), X = 0, Y = 0, W = _board.Width, H = _board.Height }];
            return _board.Frames;
        }
    }

    public List<Rect> FrameRects() => Frames.Select(f => new Rect(f.X, f.Y, Math.Max(1, f.W), Math.Max(1, f.H))).ToList();

    /// <summary>All the artboards together (the view fits to them).</summary>
    public Rect FramesBounds()
    {
        var r = Rect.Empty;
        foreach (var f in FrameRects()) r.Union(f);
        return r;
    }

    public ObservableCollection<FrameRow> FrameRows { get; } = [];

    [ObservableProperty] private int _currentFrame;
    partial void OnCurrentFrameChanged(int value)
    {
        foreach (var r in FrameRows) r.IsCurrent = r.Index == value;
        NotifyFrameFields();
        FramesRedraw?.Invoke();
    }

    /// <summary>The artboards changed: the view draws them again.</summary>
    public event Action? FramesRedraw;

    /// <summary>The artboard in front (written out by Export ▸ the artboard).</summary>
    public Rect CurrentFrameRect => Frames.Count == 0 ? Rect.Empty : FrameRects()[Math.Clamp(CurrentFrame, 0, Frames.Count - 1)];

    /// <summary>The number at the foot of the Artboards panel.</summary>
    public string ArtboardsCount => HasFrames ? FrameRows.Count.ToString() : ArtboardRows.Count.ToString();

    public void RefreshFrames()
    {
        OnPropertyChanged(nameof(ArtboardsCount));
        FrameRows.Clear();
        if (!HasFrames) return;
        var list = Frames;
        if (CurrentFrame >= list.Count) CurrentFrame = list.Count - 1;
        for (int i = 0; i < list.Count; i++) FrameRows.Add(new FrameRow { Frame = list[i], Index = i, IsCurrent = i == CurrentFrame });
        OnPropertyChanged(nameof(ArtboardsCount));
        NotifyFrameFields();
    }

    /// <summary>Something changed the artboards: kept, listed, drawn.</summary>
    private void FramesChanged()
    {
        RefreshFrames();
        SaveBoard(now: true);
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        FramesRedraw?.Invoke();
    }

    /// <summary>The artboard under a point (the last on top), or -1.</summary>
    public int FrameAt(Point p)
    {
        var rects = FrameRects();
        for (int i = rects.Count - 1; i >= 0; i--) if (rects[i].Contains(p)) return i;
        return -1;
    }

    /// <summary>A free place for an artboard of this size beside <paramref name="from"/> (to the right; or the side asked), not over any other.</summary>
    private Rect FreeBeside(Rect from, Size size, string side)
    {
        var rects = FrameRects();
        Vector step = side switch
        {
            "left" => new Vector(-(size.Width + FrameGap), 0),
            "up" => new Vector(0, -(size.Height + FrameGap)),
            "down" => new Vector(0, from.Height + FrameGap),
            _ => new Vector(from.Width + FrameGap, 0),
        };
        var r = new Rect(new Point(from.X + step.X, from.Y + step.Y), size);
        if (side is "left") r.X = from.X - FrameGap - size.Width;
        if (side is "up") r.Y = from.Y - FrameGap - size.Height;
        for (int k = 0; k < 200 && rects.Any(x => x.IntersectsWith(r)); k++)
        {
            if (side is "up" or "down") r.Y += side == "up" ? -(size.Height + FrameGap) : size.Height + FrameGap;
            else r.X += side == "left" ? -(size.Width + FrameGap) : size.Width + FrameGap;
        }
        return r;
    }

    private string NewFrameName()
    {
        int n = Frames.Count + 1;
        while (Frames.Any(f => f.Name == Loc.F("Artboards.Default", n))) n++;
        return Loc.F("Artboards.Default", n);
    }

    /// <summary>A new layer on top for a new artboard (what is drawn on it goes there): Layer 2, Layer 3 …</summary>
    private int NewFrameLayer()
    {
        EnsureLayers();
        int id = Ann.Layers.Max(l => l.Id) + 1;
        Ann.Layers.Insert(0, new LayerInfo { Id = id, Name = Loc.F("Layers.Default", id), Color = LayerInfo.Colors[(id - 1) % LayerInfo.Colors.Length] });
        _currentLayer = id;
        return id;
    }

    /// <summary>+ (and the + beside an artboard): a new artboard of the same size beside the current one, with a layer of its own.</summary>
    [RelayCommand]
    public void AddFrame(string? side)
    {
        if (!HasFrames || Item == null) return;
        Checkpoint();
        var from = CurrentFrameRect;
        var r = FreeBeside(from, from.Size, side ?? "right");
        Frames.Add(new BoardFrame { Name = NewFrameName(), X = Math.Round(r.X), Y = Math.Round(r.Y), W = r.Width, H = r.Height });
        NewFrameLayer();
        CurrentFrame = Frames.Count - 1;
        FramesChanged();
        Refresh();
        FrameAdded?.Invoke(CurrentFrame);
    }

    /// <summary>An artboard added: the view brings it into sight.</summary>
    public event Action<int>? FrameAdded;

    /// <summary>A new artboard of a size typed in (Alt + the + button), beside the current one.</summary>
    public void AddFrameOfSize(double w, double h, string? name)
    {
        if (!HasFrames || Item == null || w < 1 || h < 1) return;
        Checkpoint();
        var r = FreeBeside(CurrentFrameRect, new Size(w, h), "right");
        Frames.Add(new BoardFrame { Name = string.IsNullOrWhiteSpace(name) ? NewFrameName() : name.Trim(), X = Math.Round(r.X), Y = Math.Round(r.Y), W = w, H = h });
        NewFrameLayer();
        CurrentFrame = Frames.Count - 1;
        FramesChanged();
        Refresh();
        FrameAdded?.Invoke(CurrentFrame);
    }

    /// <summary>What lies on an artboard (its middle inside it): drawings and pictures.</summary>
    private (List<Segment> Segs, List<PlacedPicture> Pics) ContentOf(int i)
    {
        var r = FrameRects()[i];
        var segs = new List<Segment>();
        foreach (var s in Ann.Segments)
        {
            try
            {
                var b = ShapeOf(s).Bounds;
                if (!b.IsEmpty && r.Contains(new Point(b.X + b.Width / 2, b.Y + b.Height / 2))) segs.Add(s);
            }
            catch { }
        }
        var pics = Pictures.Where(p => !p.Rect.IsEmpty && r.Contains(new Point(p.Rect.X + p.Rect.Width / 2, p.Rect.Y + p.Rect.Height / 2))).ToList();
        return (segs, pics);
    }

    // ---- moving an artboard (the Artboard tool, or its name dragged): with what is on it, like Illustrator's default
    private (int Index, BoardFrame Base, List<(Segment Seg, Segment Base)> Segs, List<(PlacedPicture P, double X, double Y)> Pics)? _frameDrag;

    public void BeginFrameMove(int i, bool withContent)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count) return;
        Checkpoint();
        var (segs, pics) = withContent ? ContentOf(i) : (new List<Segment>(), new List<PlacedPicture>());
        segs = segs.Where(s => !IsFrozen(s)).ToList();
        _frameDrag = (i, Frames[i].Copy(), segs.Select(s => (s, Clone(s))).ToList(), pics.Where(p => !p.Data.Locked).Select(p => (p, p.Data.X, p.Data.Y)).ToList());
        CurrentFrame = i;
    }

    public void FrameMoveTo(Vector d)
    {
        if (_frameDrag is not { } fd) return;
        var f = Frames[fd.Index];
        f.X = Math.Round(fd.Base.X + d.X);
        f.Y = Math.Round(fd.Base.Y + d.Y);
        var real = new Vector(f.X - fd.Base.X, f.Y - fd.Base.Y);
        var m = new Matrix(1, 0, 0, 1, real.X, real.Y);
        foreach (var (s, b) in fd.Segs) CopyTransformed(b, s, m);
        foreach (var (p, x, y) in fd.Pics) { p.Data.X = x + real.X; p.Data.Y = y + real.Y; }
        if (fd.Pics.Count > 0) NotifyReference();
        FramesRedraw?.Invoke();
        Redraw?.Invoke();
    }

    public void EndFrameMove()
    {
        if (_frameDrag == null) return;
        _frameDrag = null;
        FramesChanged();
        Refresh();
    }

    /// <summary>Esc while moving: the artboard (and what moved with it) back where it was.</summary>
    public void CancelFrameMove()
    {
        if (_frameDrag == null) return;
        FrameMoveTo(new Vector());
        _frameDrag = null;
        FramesRedraw?.Invoke();
    }

    /// <summary>Alt + drag with the Artboard tool: a copy of the artboard (with what is on it, or the frame alone), with its own layer.</summary>
    public void CopyFrame(int i, Vector d, bool withContent)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count || Item == null) return;
        Checkpoint();
        var src = Frames[i];
        var (segs, pics) = withContent ? ContentOf(i) : (new List<Segment>(), new List<PlacedPicture>());
        var copy = src.Copy();
        copy.Name = Loc.F("Artboards.CopyName", src.Name);
        copy.X = Math.Round(src.X + d.X);
        copy.Y = Math.Round(src.Y + d.Y);
        Frames.Add(copy);
        NewFrameLayer();
        if (segs.Count > 0 || pics.Count > 0)
        {
            var mode = EditMode;
            Insert(segs.Select(Clone).ToList(), pics.Select(p => p.Data.Copy()).ToList(), "front", new Matrix(1, 0, 0, 1, copy.X - src.X, copy.Y - src.Y));
            // the Artboard tool stays in hand
            if (EditMode != mode) { EditMode = mode; NotifyModeButtons(); }
        }
        CurrentFrame = Frames.Count - 1;
        FramesChanged();
        Refresh();
    }

    /// <summary>The handles of the Artboard tool: the artboard sized (what is on it stays).</summary>
    public void ResizeFrame(int i, Rect r, bool done)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count) return;
        var f = Frames[i];
        f.X = Math.Round(r.X); f.Y = Math.Round(r.Y);
        f.W = Math.Max(1, Math.Round(r.Width)); f.H = Math.Max(1, Math.Round(r.Height));
        if (done) FramesChanged(); else { NotifyFrameFields(); FramesRedraw?.Invoke(); }
    }

    /// <summary>Deleted: the frame only (what was on it stays, like Illustrator), or with what is on it.</summary>
    public void DeleteFrame(int i, bool withContent)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count) return;
        if (Frames.Count == 1) { ShowToast(Loc.T("Artboards.LastOne")); return; }
        Checkpoint();
        if (withContent)
        {
            var (segs, pics) = ContentOf(i);
            foreach (var s in segs.Where(s => !IsFrozen(s))) Ann.Segments.Remove(s);
            if (pics.Count > 0) { foreach (var p in pics) { Pictures.Remove(p); _board!.Pictures.Remove(p.Data); } NotifyReference(); }
            Selection.Clear();
            PictureSelection.Clear();
        }
        Frames.RemoveAt(i);
        CurrentFrame = Math.Clamp(CurrentFrame >= i ? CurrentFrame - 1 : CurrentFrame, 0, Frames.Count - 1);
        FramesChanged();
        Refresh();
        LayersChanged?.Invoke();
    }

    public void RenameFrame(int i)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count) return;
        if (AskName?.Invoke(Loc.T("Layers.Rename"), Frames[i].Name) is not { } name || name.Trim().Length == 0) return;
        Checkpoint();
        Frames[i].Name = name.Trim();
        FramesChanged();
    }

    /// <summary>An artboard dragged to another place in the Artboards list (the order of the pages written out).</summary>
    public void MoveFrameInList(int from, int to)
    {
        if (!HasFrames || from == to || from < 0 || to < 0 || from >= Frames.Count || to >= Frames.Count) return;
        Checkpoint();
        var f = Frames[from];
        Frames.RemoveAt(from);
        Frames.Insert(to, f);
        CurrentFrame = to;
        FramesChanged();
    }

    [RelayCommand] private void DeleteFrameRow(FrameRow? r) { if (r != null) DeleteFrame(r.Index, withContent: false); }
    [RelayCommand] private void DeleteFrameRowWithContent(FrameRow? r) { if (r != null) DeleteFrame(r.Index, withContent: true); }
    [RelayCommand] private void RenameFrameRow(FrameRow? r) { if (r != null) RenameFrame(r.Index); }

    /// <summary>The copy button of a row: a copy beside it, with what is on it.</summary>
    [RelayCommand]
    private void DuplicateFrameRow(FrameRow? r)
    {
        if (r == null) return;
        var rect = FrameRects()[r.Index];
        var free = FreeBeside(rect, rect.Size, "right");
        CopyFrame(r.Index, new Vector(free.X - rect.X, free.Y - rect.Y), withContent: true);
    }

    /// <summary>Alt + drag copies an artboard with what is on it (the wheel switches; the last choice is kept).</summary>
    public bool FrameCopyContent
    {
        get => _main.Settings.FrameCopyContent;
        set { _main.Settings.FrameCopyContent = value; _main.SaveSettings(); }
    }

    /// <summary>What is on an artboard as one shape (the ghost of an Alt-drag copy).</summary>
    public Geometry? FrameContentGeometry(int i)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count) return null;
        var (segs, pics) = ContentOf(i);
        var g = new GeometryGroup();
        foreach (var s in segs) { try { g.Children.Add(ShapeOf(s)); } catch { } }
        foreach (var p in pics) g.Children.Add(new RectangleGeometry(p.Rect));
        g.Freeze();
        return g;
    }

    /// <summary>The Artboard tool dragged on the pasteboard: a new artboard there (with a layer of its own).</summary>
    public void AddFrameRect(Rect r)
    {
        if (!HasFrames || Item == null) return;
        Checkpoint();
        Frames.Add(new BoardFrame { Name = NewFrameName(), X = Math.Round(r.X), Y = Math.Round(r.Y), W = Math.Round(r.Width), H = Math.Round(r.Height) });
        NewFrameLayer();
        CurrentFrame = Frames.Count - 1;
        FramesChanged();
        Refresh();
    }

    /// <summary>The bounds of all the drawings and pictures (the pasteboard grows round them).</summary>
    public Rect ContentBounds()
    {
        var r = Rect.Empty;
        foreach (var s in Ann.Segments)
        {
            // the points are enough (cheap): the ink spreads a little past them
            foreach (var list in new[] { s.Points, s.Stroke })
                if (list != null) foreach (var q in list) if (q.Length >= 2 && !double.IsNaN(q[0])) r.Union(new Point(q[0], q[1]));
            if (s.TextObj is { } t) r.Union(new Point(t.X, t.Y));
        }
        foreach (var p in Pictures) if (!p.Rect.IsEmpty) r.Union(p.Rect);
        return r;
    }

    /// <summary>The page colour of the document (null: transparent).</summary>
    public Color? PageColorOrNull() => PageColor();

    // ---- the Control bar of the Artboard tool: the name, X, Y, W, H of the artboard in front
    public bool IsArtboardMode => EditMode == "artboard";
    public bool ShowFrameBar => IsArtboardMode && HasFrames;

    [RelayCommand]
    public void UseArtboard()
    {
        if (!HasFrames) return;
        EditMode = "artboard";
        OnPropertyChanged(nameof(IsArtboardMode));
        OnPropertyChanged(nameof(ShowFrameBar));
        NotifyTextBar();
        FramesRedraw?.Invoke();
    }

    private BoardFrame? Cur => HasFrames && Frames.Count > 0 ? Frames[Math.Clamp(CurrentFrame, 0, Frames.Count - 1)] : null;

    private static string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    private static double? ParseN(string? s) =>
        double.TryParse((s ?? "").Replace("px", "").Replace(',', '.').Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    public string FrameName { get => Cur?.Name ?? ""; set { if (Cur is { } f && !string.IsNullOrWhiteSpace(value) && value != f.Name) { Checkpoint(); f.Name = value.Trim(); FramesChanged(); } } }
    public string FrameX { get => Cur is { } f ? N(f.X) : ""; set => SetFrameField(value, (f, v) => f.X = v); }
    public string FrameY { get => Cur is { } f ? N(f.Y) : ""; set => SetFrameField(value, (f, v) => f.Y = v); }
    public string FrameW { get => Cur is { } f ? N(f.W) : ""; set => SetFrameField(value, (f, v) => f.W = Math.Max(1, v)); }
    public string FrameH { get => Cur is { } f ? N(f.H) : ""; set => SetFrameField(value, (f, v) => f.H = Math.Max(1, v)); }

    private void SetFrameField(string? text, Action<BoardFrame, double> set)
    {
        if (Cur is not { } f || ParseN(text) is not { } v) { NotifyFrameFields(); return; }
        Checkpoint();
        set(f, Math.Clamp(v, -Pasteboard, Pasteboard));
        FramesChanged();
    }

    private void NotifyFrameFields()
    {
        foreach (var n in new[] { nameof(FrameName), nameof(FrameX), nameof(FrameY), nameof(FrameW), nameof(FrameH), nameof(ShowFrameBar), nameof(IsArtboardMode) })
            OnPropertyChanged(n);
    }
}
