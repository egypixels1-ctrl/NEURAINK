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
    [ObservableProperty] private bool _isPicked;
}

/// <summary>
/// The artboards of a Design Mode document (like Illustrator's, added like Photoshop's): several pages side by side on one big
/// pasteboard. Each has a layer of its own (named after it, the oldest on top): what is drawn or pasted on it goes there.
/// + adds one right beside it (the ones past it move along); the Artboard tool (Shift+O) — or the Selection tool on an
/// artboard's name — moves them (with what is on them), sizes them, makes copies (Alt + drag). Several are picked like files
/// in Windows (Ctrl: one more, Shift: a run, Shift + drag: a box) and moved, copied, nudged or deleted together.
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

    public List<Rect> FrameRects() => Frames.Select(RectOf).ToList();
    private static Rect RectOf(BoardFrame f) => new(f.X, f.Y, Math.Max(1, f.W), Math.Max(1, f.H));

    /// <summary>All the artboards together (the view fits to them).</summary>
    public Rect FramesBounds()
    {
        var r = Rect.Empty;
        foreach (var f in FrameRects()) r.Union(f);
        return r;
    }

    public ObservableCollection<FrameRow> FrameRows { get; } = [];

    /// <summary>The artboards picked (the one in front is always among them).</summary>
    private readonly HashSet<BoardFrame> _framePick = [];
    public bool IsFramePicked(int i) => i >= 0 && i < Frames.Count && (_framePick.Contains(Frames[i]) || i == CurrentFrame);
    public List<int> PickedFrames() => Enumerable.Range(0, Frames.Count).Where(IsFramePicked).ToList();
    public int PickedFrameCount => PickedFrames().Count;
    private int _frameAnchor;

    [ObservableProperty] private int _currentFrame;
    partial void OnCurrentFrameChanged(int value)
    {
        foreach (var r in FrameRows) { r.IsCurrent = r.Index == value; r.IsPicked = IsFramePicked(r.Index); }
        // the layer of the artboard in front becomes the current one (what is drawn or pasted on it goes there)
        if (HasFrames && value >= 0 && value < Frames.Count && LayerOf(Frames[value]) is { } l && !l.Locked && !l.Hidden && _currentLayer != l.Id)
        {
            _currentLayer = l.Id;
            SyncLayerSelection();
        }
        NotifyFrameFields();
        FramesRedraw?.Invoke();
    }

    private LayerInfo? LayerOf(BoardFrame f) => f.Layer > 0 ? Ann.Layers.FirstOrDefault(l => l.Id == f.Layer) : null;

    /// <summary>The artboards changed: the view draws them again.</summary>
    public event Action? FramesRedraw;

    /// <summary>The artboard in front (written out by Export ▸ the artboard).</summary>
    public Rect CurrentFrameRect => Frames.Count == 0 ? Rect.Empty : FrameRects()[Math.Clamp(CurrentFrame, 0, Frames.Count - 1)];

    /// <summary>The number at the foot of the Artboards panel.</summary>
    public string ArtboardsCount => HasFrames ? FrameRows.Count.ToString() : ArtboardRows.Count.ToString();

    public void RefreshFrames()
    {
        FrameRows.Clear();
        if (HasFrames)
        {
            var list = Frames;
            _framePick.RemoveWhere(f => !list.Contains(f));
            if (CurrentFrame >= list.Count) CurrentFrame = list.Count - 1;
            for (int i = 0; i < list.Count; i++) FrameRows.Add(new FrameRow { Frame = list[i], Index = i, IsCurrent = i == CurrentFrame, IsPicked = IsFramePicked(i) });
        }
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

    // ================================================================== picking artboards (like files in Windows)
    /// <summary>A click on an artboard (its name, its row, or inside it with the Artboard tool): Ctrl one more or less, Shift a run.</summary>
    public void PickFrame(int i, bool ctrl, bool shift)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count) return;
        if (shift)
        {
            if (!ctrl) _framePick.Clear();
            for (int k = Math.Min(_frameAnchor, i); k <= Math.Max(_frameAnchor, i); k++) if (k < Frames.Count) _framePick.Add(Frames[k]);
        }
        else if (ctrl)
        {
            var f = Frames[i];
            // a second Ctrl-click takes it away again (the one in front gives its place to another picked one)
            if (_framePick.Contains(f) && i != CurrentFrame) { _framePick.Remove(f); NotifyFramePick(); return; }
            if (i == CurrentFrame && _framePick.Count > 1)
            {
                _framePick.Remove(f);
                CurrentFrame = Frames.IndexOf(_framePick.First());
                NotifyFramePick();
                return;
            }
            _framePick.Add(Frames[CurrentFrame]);
            _frameAnchor = i;
        }
        else
        {
            // a plain click on one of several picked keeps them (a drag then moves them all)
            if (!IsFramePicked(i) || PickedFrameCount <= 1) _framePick.Clear();
            _frameAnchor = i;
        }
        _framePick.Add(Frames[i]);
        if (CurrentFrame != i) CurrentFrame = i; else NotifyFramePick();
    }

    /// <summary>Only the artboard in front picked (a click away, Esc).</summary>
    public void PickOnlyCurrentFrame()
    {
        if (_framePick.Count <= 1) return;
        _framePick.Clear();
        NotifyFramePick();
    }

    public void PickAllFrames()
    {
        if (!HasFrames) return;
        foreach (var f in Frames) _framePick.Add(f);
        NotifyFramePick();
    }

    /// <summary>Shift + drag a box on the pasteboard: the artboards it touches are picked (Ctrl: added).</summary>
    public void PickFramesIn(Rect box, bool add)
    {
        if (!HasFrames) return;
        if (!add) _framePick.Clear();
        var rects = FrameRects();
        int first = -1;
        for (int i = 0; i < rects.Count; i++)
            if (rects[i].IntersectsWith(box)) { _framePick.Add(Frames[i]); if (first < 0) first = i; }
        if (first < 0) { NotifyFramePick(); return; }
        _frameAnchor = first;
        if (!_framePick.Contains(Frames[CurrentFrame])) CurrentFrame = first; else NotifyFramePick();
    }

    private void NotifyFramePick()
    {
        foreach (var r in FrameRows) r.IsPicked = IsFramePicked(r.Index);
        NotifyFrameFields();
        FramesRedraw?.Invoke();
    }

    // ================================================================== adding
    private string NewFrameName()
    {
        int n = Frames.Count + 1;
        while (Frames.Any(f => f.Name == Loc.F("Artboards.Default", n))) n++;
        return Loc.F("Artboards.Default", n);
    }

    /// <summary>
    /// The layer of a new artboard, named after it: the layers of the artboards keep their order (the oldest on top), so it
    /// goes right under the layer of the artboard before it (none: at the bottom).
    /// </summary>
    private void NewFrameLayer(BoardFrame f)
    {
        EnsureLayers();
        int id = Ann.Layers.Max(l => l.Id) + 1;
        var layer = new LayerInfo { Id = id, Name = f.Name, Color = LayerInfo.Colors[(id - 1) % LayerInfo.Colors.Length] };
        int at = Ann.Layers.Count;
        int fi = Frames.IndexOf(f);
        bool placed = false;
        for (int k = fi - 1; k >= 0 && !placed; k--)
            if (LayerOf(Frames[k]) is { } before) { at = Ann.Layers.IndexOf(before) + 1; placed = true; }
        for (int k = fi + 1; k < Frames.Count && !placed; k++)
            if (LayerOf(Frames[k]) is { } after) { at = Ann.Layers.IndexOf(after); placed = true; }
        Ann.Layers.Insert(Math.Clamp(at, 0, Ann.Layers.Count), layer);
        f.Layer = id;
        _currentLayer = id;
    }

    /// <summary>A new document: its first artboard and its first layer are one (named "Artboard 1").</summary>
    private void LinkFirstFrame()
    {
        if (!HasFrames) return;
        EnsureLayers();
        var f = Frames[0];
        var l = Ann.Layers[^1];
        f.Layer = l.Id;
        l.Name = f.Name;
        _currentLayer = l.Id;
        SaveBoard(now: true);
    }

    /// <summary>
    /// Where a paste goes: the middle of the artboard in front, into its layer (when that layer can take it: there, not
    /// hidden, not locked; else the current layer, with a word about it).
    /// </summary>
    private Point? PasteCenter()
    {
        if (!HasFrames) return null;
        var f = Frames[Math.Clamp(CurrentFrame, 0, Frames.Count - 1)];
        if (LayerOf(f) is { } l)
        {
            if (!l.Hidden && !l.Locked) _currentLayer = l.Id;
            else ShowToast(Loc.T("Artboards.LayerClosed"));
        }
        var r = RectOf(f);
        return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    /// <summary>
    /// + (and the + beside an artboard): a new artboard of the same size right beside the one in front. The artboards past it on
    /// that side move along (with what is on them); the one whose place it takes gives it its name and becomes "… copy".
    /// </summary>
    [RelayCommand]
    public void AddFrame(string? side)
    {
        if (!HasFrames || Item == null) return;
        using var batch = Batch();
        Checkpoint();
        side ??= "right";
        var cur = Frames[Math.Clamp(CurrentFrame, 0, Frames.Count - 1)];
        var from = RectOf(cur);
        var r = side switch
        {
            "left" => new Rect(from.X - FrameGap - from.Width, from.Y, from.Width, from.Height),
            "up" => new Rect(from.X, from.Y - FrameGap - from.Height, from.Width, from.Height),
            "down" => new Rect(from.X, from.Bottom + FrameGap, from.Width, from.Height),
            _ => new Rect(from.Right + FrameGap, from.Y, from.Width, from.Height),
        };
        bool horizontal = side is "left" or "right";
        var room = r;
        room.Inflate(FrameGap / 2 - 1, FrameGap / 2 - 1);
        BoardFrame? displaced = null;
        if (Frames.Any(f => f != cur && RectOf(f).IntersectsWith(room)))
        {
            // the artboards on that side, in its row (or its column), move along by one place, with what is on them
            Vector shift = side switch
            {
                "left" => new Vector(-(r.Width + FrameGap), 0),
                "up" => new Vector(0, -(r.Height + FrameGap)),
                "down" => new Vector(0, r.Height + FrameGap),
                _ => new Vector(r.Width + FrameGap, 0),
            };
            var beyond = Frames.Where(f =>
            {
                if (f == cur) return false;
                var b = RectOf(f);
                return horizontal
                    ? b.Top < from.Bottom && b.Bottom > from.Top && (side == "right" ? b.X >= from.Right - 1 : b.Right <= from.Left + 1)
                    : b.Left < from.Right && b.Right > from.Left && (side == "down" ? b.Y >= from.Bottom - 1 : b.Bottom <= from.Top + 1);
            }).ToList();
            // the nearest one gives its place (and its name)
            displaced = beyond.OrderBy(f => horizontal ? Math.Abs(RectOf(f).X - r.X) : Math.Abs(RectOf(f).Y - r.Y)).FirstOrDefault();
            foreach (var f in beyond) MoveFrameWithContent(f, shift);
        }
        string name = NewFrameName();
        if (displaced != null)
        {
            name = displaced.Name;
            RenameFrameTo(displaced, Loc.F("Artboards.CopyName", displaced.Name));
        }
        var made = new BoardFrame { Name = name, X = Math.Round(r.X), Y = Math.Round(r.Y), W = r.Width, H = r.Height };
        // its place in the list: right after the one it stands beside (before it, on the left / above)
        int ci = Frames.IndexOf(cur);
        Frames.Insert(side is "left" or "up" ? ci : ci + 1, made);
        NewFrameLayer(made);
        _framePick.Clear();
        CurrentFrame = Frames.IndexOf(made);
        FramesChanged();
        Refresh();
        LayersChanged?.Invoke();
        FrameAdded?.Invoke(CurrentFrame);
    }

    /// <summary>An artboard moved, with what is on it.</summary>
    private void MoveFrameWithContent(BoardFrame f, Vector d)
    {
        var i = Frames.IndexOf(f);
        var (segs, pics) = ContentOf(i);
        var m = new Matrix(1, 0, 0, 1, d.X, d.Y);
        foreach (var s in segs.Where(s => !IsFrozen(s))) CopyTransformed(Clone(s), s, m);
        foreach (var p in pics.Where(p => !p.Data.Locked)) { p.Data.X += d.X; p.Data.Y += d.Y; }
        if (pics.Count > 0) NotifyReference();
        f.X = Math.Round(f.X + d.X);
        f.Y = Math.Round(f.Y + d.Y);
    }

    /// <summary>An artboard added (+): the view brings it into sight.</summary>
    public event Action<int>? FrameAdded;

    /// <summary>A new artboard of a size typed in (Alt + the + button), beside the current one.</summary>
    public void AddFrameOfSize(double w, double h, string? name)
    {
        if (!HasFrames || Item == null || w < 1 || h < 1) return;
        Checkpoint();
        var r = FreeBeside(CurrentFrameRect, new Size(w, h));
        var made = new BoardFrame { Name = string.IsNullOrWhiteSpace(name) ? NewFrameName() : name.Trim(), X = Math.Round(r.X), Y = Math.Round(r.Y), W = w, H = h };
        Frames.Add(made);
        NewFrameLayer(made);
        _framePick.Clear();
        CurrentFrame = Frames.Count - 1;
        FramesChanged();
        Refresh();
        LayersChanged?.Invoke();
        FrameAdded?.Invoke(CurrentFrame);
    }

    /// <summary>A free place for an artboard of this size to the right of <paramref name="from"/>, not over any other.</summary>
    private Rect FreeBeside(Rect from, Size size)
    {
        var rects = FrameRects();
        var r = new Rect(new Point(from.Right + FrameGap, from.Y), size);
        for (int k = 0; k < 400 && rects.Any(x => x.IntersectsWith(r)); k++) r.X += size.Width + FrameGap;
        return r;
    }

    /// <summary>The Artboard tool dragged on the pasteboard: a new artboard there (with a layer of its own).</summary>
    public void AddFrameRect(Rect r)
    {
        if (!HasFrames || Item == null) return;
        Checkpoint();
        var made = new BoardFrame { Name = NewFrameName(), X = Math.Round(r.X), Y = Math.Round(r.Y), W = Math.Round(r.Width), H = Math.Round(r.Height) };
        Frames.Add(made);
        NewFrameLayer(made);
        _framePick.Clear();
        CurrentFrame = Frames.Count - 1;
        FramesChanged();
        Refresh();
        LayersChanged?.Invoke();
    }

    // ================================================================== what lies on an artboard
    /// <summary>What lies on an artboard (its middle inside it): drawings and pictures.</summary>
    private (List<Segment> Segs, List<PlacedPicture> Pics) ContentOf(int i)
    {
        var segs = new List<Segment>();
        var pics = new List<PlacedPicture>();
        if (i < 0 || i >= Frames.Count) return (segs, pics);
        var r = FrameRects()[i];
        foreach (var s in Ann.Segments)
        {
            try
            {
                var b = ShapeOf(s).Bounds;
                if (!b.IsEmpty && r.Contains(new Point(b.X + b.Width / 2, b.Y + b.Height / 2))) segs.Add(s);
            }
            catch { }
        }
        pics.AddRange(Pictures.Where(p => !p.Rect.IsEmpty && r.Contains(new Point(p.Rect.X + p.Rect.Width / 2, p.Rect.Y + p.Rect.Height / 2))));
        return (segs, pics);
    }

    /// <summary>What is on artboards as one shape (the ghost of an Alt-drag copy).</summary>
    public Geometry? FramesContentGeometry(IEnumerable<int> frames)
    {
        if (!HasFrames) return null;
        var g = new GeometryGroup();
        foreach (var i in frames)
        {
            var (segs, pics) = ContentOf(i);
            foreach (var s in segs) { try { g.Children.Add(ShapeOf(s)); } catch { } }
            foreach (var p in pics) g.Children.Add(new RectangleGeometry(p.Rect));
        }
        g.Freeze();
        return g;
    }

    // ================================================================== moving (all the picked ones, with what is on them)
    private sealed record FrameMove(BoardFrame Frame, double X, double Y, List<(Segment Seg, Segment Base)> Segs, List<(PlacedPicture P, double X, double Y)> Pics);
    private List<FrameMove>? _frameDrag;

    public void BeginFrameMove(int i, bool withContent)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count) return;
        Checkpoint();
        if (!IsFramePicked(i)) PickFrame(i, false, false);
        else if (CurrentFrame != i) CurrentFrame = i;
        var moves = new List<FrameMove>();
        foreach (var k in PickedFrames())
        {
            var (segs, pics) = ContentOf(k);
            if (!withContent) { segs.Clear(); pics.Clear(); }
            var f = Frames[k];
            moves.Add(new FrameMove(f, f.X, f.Y, segs.Where(s => !IsFrozen(s)).Select(s => (s, Clone(s))).ToList(),
                pics.Where(p => !p.Data.Locked).Select(p => (p, p.Data.X, p.Data.Y)).ToList()));
        }
        _frameDrag = moves;
    }

    public void FrameMoveTo(Vector d)
    {
        if (_frameDrag == null) return;
        d = new Vector(Math.Round(d.X), Math.Round(d.Y));
        bool pics = false;
        foreach (var fm in _frameDrag)
        {
            fm.Frame.X = fm.X + d.X;
            fm.Frame.Y = fm.Y + d.Y;
            foreach (var (p, x, y) in fm.Pics) { p.Data.X = x + d.X; p.Data.Y = y + d.Y; pics = true; }
        }
        // what is on them floats (the view moves it; it is written where it lands)
        FloatingSet ??= _frameDrag.SelectMany(fm => fm.Segs.Select(x => x.Seg)).ToHashSet();
        FloatMatrix = new Matrix(1, 0, 0, 1, d.X, d.Y);
        if (pics) NotifyReference();
        NotifyFrameFields();
        FramesRedraw?.Invoke();
        Floated?.Invoke();
    }

    public void EndFrameMove()
    {
        if (_frameDrag == null) return;
        if (FloatingSet != null) foreach (var fm in _frameDrag) foreach (var (s, b) in fm.Segs) CopyTransformed(b, s, FloatMatrix);
        Land();
        _frameDrag = null;
        FramesChanged();
        Refresh();
    }

    /// <summary>Esc while moving: the artboards (and what moved with them) back where they were.</summary>
    public void CancelFrameMove()
    {
        if (_frameDrag == null) return;
        FrameMoveTo(new Vector());
        Land();
        _frameDrag = null;
        FramesRedraw?.Invoke();
        Redraw?.Invoke();
    }

    /// <summary>The arrows with artboards picked (the Artboard tool, or one taken by its name): they move with what is on them.</summary>
    public void NudgeFrames(Vector d)
    {
        if (!HasFrames) return;
        using var batch = Batch();
        BeginFrameMove(CurrentFrame, withContent: true);
        FrameMoveTo(d);
        EndFrameMove();
    }

    // ================================================================== copies
    /// <summary>Alt + drag: copies of the picked artboards (with what is on them, or the frames alone), each with its own layer.</summary>
    public void CopyFrame(int i, Vector d, bool withContent)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count || Item == null) return;
        if (!IsFramePicked(i)) PickFrame(i, false, false);
        CopyFrames(PickedFrames(), d, withContent);
    }

    private void CopyFrames(List<int> indexes, Vector d, bool withContent)
    {
        if (indexes.Count == 0) return;
        using var batch = Batch();
        Checkpoint();
        var mode = EditMode;
        var made = new List<BoardFrame>();
        // what is on them first (the places of the originals), then the copies
        var sources = indexes.Select(i => Frames[i]).ToList();
        var contents = indexes.Select(ContentOf).ToList();
        for (int k = 0; k < sources.Count; k++)
        {
            var src = sources[k];
            var copy = src.Copy();
            copy.Name = Loc.F("Artboards.CopyName", src.Name);
            copy.X = Math.Round(src.X + d.X);
            copy.Y = Math.Round(src.Y + d.Y);
            copy.Layer = 0;
            Frames.Add(copy);
            NewFrameLayer(copy);
            var (segs, pics) = contents[k];
            if (withContent && (segs.Count > 0 || pics.Count > 0))
            {
                Selection.Clear();
                PictureSelection.Clear();
                Insert(segs.Select(Clone).ToList(), pics.Select(p => p.Data.Copy()).ToList(), "front", new Matrix(1, 0, 0, 1, copy.X - src.X, copy.Y - src.Y));
                // they go into the copy's own layer
                foreach (var s in Selection) s.Layer = copy.Layer;
                foreach (var p in PictureSelection) p.Data.Layer = copy.Layer;
            }
            made.Add(copy);
        }
        // the tool in hand stays; the copies are what is picked now
        if (EditMode != mode) { EditMode = mode; NotifyModeButtons(); }
        Selection.Clear();
        PictureSelection.Clear();
        _framePick.Clear();
        foreach (var f in made) _framePick.Add(f);
        _frameAnchor = Frames.IndexOf(made[0]);
        CurrentFrame = Frames.IndexOf(made[0]);
        FramesChanged();
        Refresh();
        LayersChanged?.Invoke();
    }

    /// <summary>Ctrl+C with artboards picked (the Artboard tool): they and what is on them, ready for Ctrl+V.</summary>
    private List<BoardFrame>? _frameClip;

    public void CopyFramesToClip()
    {
        if (!HasFrames) return;
        _frameClip = PickedFrames().Select(i => Frames[i]).ToList();
    }

    public bool CanPasteFrames => HasFrames && _frameClip is { Count: > 0 } c && c.Any(Frames.Contains);

    /// <summary>Ctrl+V: copies of the artboards copied, after the last one of the row, in their order (their names + "copy").</summary>
    public void PasteFrames()
    {
        if (!CanPasteFrames) return;
        var idx = _frameClip!.Where(Frames.Contains).Select(f => Frames.IndexOf(f)).OrderBy(i => i).ToList();
        var all = FramesBounds();
        var group = Rect.Empty;
        foreach (var i in idx) group.Union(FrameRects()[i]);
        CopyFrames(idx, new Vector(all.Right + FrameGap - group.X, 0), withContent: true);
    }

    // ================================================================== sizing, deleting, renaming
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
        DeleteFrames([i], withContent);
    }

    /// <summary>Delete (Shift+Delete: with what is on them) with artboards picked.</summary>
    public void DeletePickedFrames(bool withContent) => DeleteFrames(PickedFrames(), withContent);

    private void DeleteFrames(List<int> indexes, bool withContent)
    {
        if (!HasFrames || indexes.Count == 0) return;
        using var batch = Batch();
        if (indexes.Count >= Frames.Count) { ShowToast(Loc.T("Artboards.LastOne")); return; }
        Checkpoint();
        var gone = indexes.Select(i => Frames[i]).ToList();
        if (withContent)
        {
            foreach (var i in indexes)
            {
                var (segs, pics) = ContentOf(i);
                foreach (var s in segs.Where(s => !IsFrozen(s))) Ann.Segments.Remove(s);
                foreach (var p in pics) { Pictures.Remove(p); _board!.Pictures.Remove(p.Data); }
                if (pics.Count > 0) NotifyReference();
            }
            Selection.Clear();
            PictureSelection.Clear();
        }
        var front = Frames[Math.Clamp(CurrentFrame, 0, Frames.Count - 1)];
        foreach (var f in gone) Frames.Remove(f);
        _framePick.Clear();
        CurrentFrame = Frames.Contains(front) ? Frames.IndexOf(front) : Math.Clamp(indexes.Min() - 1, 0, Frames.Count - 1);
        FramesChanged();
        Refresh();
        LayersChanged?.Invoke();
    }

    public void RenameFrame(int i)
    {
        if (!HasFrames || i < 0 || i >= Frames.Count) return;
        if (AskName?.Invoke(Loc.T("Layers.Rename"), Frames[i].Name) is not { } name || name.Trim().Length == 0) return;
        Checkpoint();
        RenameFrameTo(Frames[i], name.Trim());
        FramesChanged();
        LayersChanged?.Invoke();
    }

    /// <summary>An artboard's new name; its layer follows (unless that was named by hand).</summary>
    private void RenameFrameTo(BoardFrame f, string name)
    {
        if (LayerOf(f) is { } l && l.Name == f.Name) l.Name = name;
        f.Name = name;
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

    private List<int> RowTargets(FrameRow r) => IsFramePicked(r.Index) ? PickedFrames() : new List<int> { r.Index };

    [RelayCommand] private void DeleteFrameRow(FrameRow? r) { if (r != null) DeleteFrames(RowTargets(r), withContent: false); }
    [RelayCommand] private void DeleteFrameRowWithContent(FrameRow? r) { if (r != null) DeleteFrames(RowTargets(r), withContent: true); }
    [RelayCommand] private void RenameFrameRow(FrameRow? r) { if (r != null) RenameFrame(r.Index); }

    /// <summary>The copy button of a row: a copy of it (and the others picked with it) after the last artboard of the row.</summary>
    [RelayCommand]
    private void DuplicateFrameRow(FrameRow? r)
    {
        if (r == null) return;
        var idx = RowTargets(r);
        var all = FramesBounds();
        var group = Rect.Empty;
        foreach (var i in idx) group.Union(FrameRects()[i]);
        CopyFrames(idx, new Vector(all.Right + FrameGap - group.X, 0), withContent: true);
    }

    /// <summary>Duplicate (the menu of a name): copies of the picked artboards after the last one of the row.</summary>
    public void DuplicatePickedFrames()
    {
        if (!HasFrames) return;
        var idx = PickedFrames();
        var all = FramesBounds();
        var group = Rect.Empty;
        foreach (var i in idx) group.Union(FrameRects()[i]);
        CopyFrames(idx, new Vector(all.Right + FrameGap - group.X, 0), withContent: true);
    }

    /// <summary>
    /// Send to Knowledge Studio: a copy of each picked artboard becomes an artboard of Knowledge Studio (its size, everything on
    /// it, its name as the text), opened there at once. The style is asked when it is saved, as for any handwritten artboard.
    /// The artboards stay here as they are.
    /// </summary>
    public void SendFramesToKnowledge()
    {
        if (!HasFrames || Item == null) return;
        using var batch = Batch();
        var sent = new List<int>();
        foreach (var i in PickedFrames())
        {
            var f = Frames[i];
            var r = RectOf(f);
            var (segs, pics) = ContentOf(i);
            if (_main.NewArtboard(f.Name, (int)Math.Round(r.Width), (int)Math.Round(r.Height)) is not { } item || _main.Artboards.Get(item.Id) is not { } b) continue;
            // everything moved to the new artboard's corner
            var m = new Matrix(1, 0, 0, 1, -r.X, -r.Y);
            b.Pictures = pics.Select(p => { var c = p.Data.Copy(); c.X -= r.X; c.Y -= r.Y; return c; }).ToList();
            _main.Artboards.Save(b);
            var copy = System.Text.Json.JsonSerializer.Deserialize<Annotation>(System.Text.Json.JsonSerializer.Serialize(Ann))!;
            copy.Id = item.Id;
            copy.Text = f.Name;
            copy.Segments = segs.Select(s => { var c = Clone(s); CopyTransformed(Clone(s), c, m); return c; }).ToList();
            // a shape keeps its own colour there (Design Mode's black is "no colour given")
            foreach (var c in copy.Segments) if (c.Shape != null && c.Fill == null) c.Fill = "#000000";
            var used = copy.Segments.Select(x => x.Layer).Concat(b.Pictures.Select(p => p.Layer)).ToHashSet();
            copy.Layers = copy.Layers.Where(l => used.Contains(l.Id)).ToList();
            _main.Annotations.Save(copy);
            sent.Add(item.Id);
        }
        if (sent.Count == 0) return;
        _main.LibraryPage.Reload();
        foreach (var id in sent) _main.OpenAnnotate(id, newTab: true);
        _main.Annotate.ShowToast(Loc.F("Artboards.SentToKs", sent.Count));
    }

    // ================================================================== the Artboard tool, and an artboard taken by its name
    /// <summary>Alt + drag copies an artboard with what is on it (the wheel switches; the last choice is kept).</summary>
    public bool FrameCopyContent
    {
        get => _main.Settings.FrameCopyContent;
        set { _main.Settings.FrameCopyContent = value; _main.SaveSettings(); }
    }

    public bool IsArtboardMode => EditMode == "artboard";

    /// <summary>An artboard taken by its name with the Selection tool: its handles, its + and the Control bar, like the Artboard tool.</summary>
    [ObservableProperty] private bool _frameFocus;
    partial void OnFrameFocusChanged(bool value) { NotifyFrameFields(); NotifyTextBar(); FramesRedraw?.Invoke(); }

    /// <summary>The handles, the + and the Control bar of artboards are shown.</summary>
    public bool FrameEditing => HasFrames && (IsArtboardMode || FrameFocus && IsSelectMode);
    public bool ShowFrameBar => FrameEditing;

    [RelayCommand]
    public void UseArtboard()
    {
        if (!HasFrames) return;
        EditMode = "artboard";
        NotifyFrameFields();
        NotifyTextBar();
        FramesRedraw?.Invoke();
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

    // ---- the Control bar: the name, X, Y, W, H of the picked artboards (blank when they differ; typed: all of them)
    private List<BoardFrame> PickedFrameList => HasFrames ? PickedFrames().Select(i => Frames[i]).ToList() : [];

    private static string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    private static double? ParseN(string? s) =>
        double.TryParse((s ?? "").Replace("px", "").Replace(',', '.').Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    private string Shown(Func<BoardFrame, double> get)
    {
        var list = PickedFrameList;
        if (list.Count == 0) return "";
        var v = get(list[0]);
        return list.All(f => Math.Abs(get(f) - v) < 0.005) ? N(v) : "";
    }

    public string FrameName
    {
        get
        {
            var list = PickedFrameList;
            return list.Count == 1 ? list[0].Name : list.Count > 1 ? Loc.F("Artboards.Picked", list.Count) : "";
        }
        set
        {
            var list = PickedFrameList;
            if (list.Count != 1 || string.IsNullOrWhiteSpace(value) || value.Trim() == list[0].Name) { NotifyFrameFields(); return; }
            Checkpoint();
            RenameFrameTo(list[0], value.Trim());
            FramesChanged();
            LayersChanged?.Invoke();
        }
    }
    public bool CanRenameFrameHere => PickedFrameList.Count == 1;
    public string FrameX { get => Shown(f => f.X); set => SetFrameField(value, (f, v) => f.X = v); }
    public string FrameY { get => Shown(f => f.Y); set => SetFrameField(value, (f, v) => f.Y = v); }
    public string FrameW { get => Shown(f => f.W); set => SetFrameField(value, (f, v) => f.W = Math.Max(1, v)); }
    public string FrameH { get => Shown(f => f.H); set => SetFrameField(value, (f, v) => f.H = Math.Max(1, v)); }

    private void SetFrameField(string? text, Action<BoardFrame, double> set)
    {
        var list = PickedFrameList;
        if (list.Count == 0 || ParseN(text) is not { } v) { NotifyFrameFields(); return; }
        Checkpoint();
        foreach (var f in list) set(f, Math.Clamp(v, -Pasteboard, Pasteboard));
        FramesChanged();
    }

    private void NotifyFrameFields()
    {
        foreach (var n in new[] { nameof(FrameName), nameof(FrameX), nameof(FrameY), nameof(FrameW), nameof(FrameH), nameof(ShowFrameBar), nameof(IsArtboardMode),
                     nameof(FrameEditing), nameof(CanRenameFrameHere), nameof(PickedFrameCount) })
            OnPropertyChanged(n);
    }
}
