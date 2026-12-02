using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// Editing like Illustrator: Select All, Copy / Cut / Paste (in the middle, in place, in front, behind), Alt-drag copies, the
/// arrow keys (one undo step for a run of presses), the Opacity of what is picked; the side panel's lists folded, the
/// brushes put in order by dragging.
/// </summary>
public sealed partial class AnnotateViewModel
{
    // ================================================================== the side panel: Letters and Tools fold away
    public bool LettersOpen
    {
        get => _main.Settings.LettersOpen;
        set { _main.Settings.LettersOpen = value; OnPropertyChanged(); _main.SaveSettings(); }
    }

    public bool ToolsOpen
    {
        get => _main.Settings.ToolsOpen;
        set { _main.Settings.ToolsOpen = value; OnPropertyChanged(); _main.SaveSettings(); }
    }

    [RelayCommand] private void ToggleLetters() => LettersOpen = !LettersOpen;
    [RelayCommand] private void ToggleTools() => ToolsOpen = !ToolsOpen;

    // ================================================================== Brushes: put in order by dragging (right button)
    /// <summary>A brush dropped above (or below) another one: the list takes the new order; the brush in use stays in use.</summary>
    public void MoveBrush(BrushItem from, BrushItem to, bool after)
    {
        if (from == to) return;
        var list = _main.Settings.Brushes;
        var inUse = Tip;
        int a = list.IndexOf(from.Tip);
        if (a < 0 || !list.Contains(to.Tip)) return;
        list.RemoveAt(a);
        int b = list.IndexOf(to.Tip) + (after ? 1 : 0);
        list.Insert(Math.Clamp(b, 0, list.Count), from.Tip);
        _main.Settings.BrushIndex = Math.Max(0, list.IndexOf(inUse));
        LoadBrushes();
        _main.SaveSettings();
    }

    // ================================================================== Select All (Ctrl+A), like Illustrator
    /// <summary>Everything on the artboard that is shown and not locked (drawings and pictures); the Selection tool comes up.</summary>
    public void SelectAll()
    {
        if (Item == null) return;
        if (EditMode != "select") { EditMode = "select"; NotifyModeButtons(); }
        Selection.Clear();
        PictureSelection.Clear();
        SelectedOrder = 0;
        foreach (var s in Ann.Segments.Where(x => (IsStrokeKind(x) || IsShape(x)) && !IsFrozen(x))) Selection.Add(s);
        foreach (var p in Pictures)
            if (p.Image != null && !p.Data.Hidden && !p.Data.Locked && !IsLayerHidden(p.Data.Layer) && !IsLayerLocked(p.Data.Layer)) PictureSelection.Add(p);
        Redraw?.Invoke();
        LayersChanged?.Invoke();
    }

    // ================================================================== Copy, Cut, Paste (the same for every tab)
    private static string? _clipSegments;
    private static List<RefPicture> _clipPictures = [];
    private static Rect _clipBounds = Rect.Empty;

    public bool CanPaste => _clipSegments != null || _clipPictures.Count > 0;

    /// <summary>Ctrl+C: what is picked is kept (it can be pasted in any tab).</summary>
    public bool CopySelection()
    {
        if (Item == null || !HasSelection) return false;
        var segs = Ann.Segments.Where(s => Selection.Contains(s)).ToList();   // in the order they are drawn
        _clipSegments = JsonSerializer.Serialize(segs);
        _clipPictures = PictureSelection.Select(p => p.Data.Copy()).ToList();
        _clipBounds = SelectionBounds();
        return true;
    }

    /// <summary>Ctrl+X: copied, then removed.</summary>
    public bool CutSelection() => CopySelection() && DeleteSelection();

    /// <summary>
    /// Pastes what was copied: "center" in the middle of the view (Ctrl+V), "inplace" where it was (Shift+Ctrl+V), "front" or
    /// "back" right in front of / behind what is picked (Ctrl+F / Ctrl+B), into its layer. What is pasted is picked.
    /// </summary>
    public void Paste(string mode, Point? viewCenter)
    {
        if (Item == null || !CanPaste) return;
        List<Segment> segs = new();
        if (_clipSegments is { } js) segs = JsonSerializer.Deserialize<List<Segment>>(js) ?? new List<Segment>();
        List<RefPicture> pics = new();
        if (_board != null) pics = _clipPictures.Select(p => p.Copy()).ToList();
        if (segs.Count == 0 && pics.Count == 0) { if (_clipPictures.Count > 0) ShowToast(Loc.T("Board.PlaceOnArtboard")); return; }
        Checkpoint();
        var m = Matrix.Identity;
        if (mode == "center" && viewCenter is { } c && !_clipBounds.IsEmpty)
            m.Translate(c.X - (_clipBounds.X + _clipBounds.Width / 2), c.Y - (_clipBounds.Y + _clipBounds.Height / 2));
        Insert(segs, pics, mode, m);
    }

    /// <summary>Alt + drag with the Selection tool: copies of what is picked, right above it, picked (the drag then moves them).</summary>
    public bool DuplicateSelection()
    {
        if (Item == null || !HasSelection) return false;
        Checkpoint();
        var segs = Ann.Segments.Where(s => Selection.Contains(s)).Select(Clone).ToList();
        var pics = PictureSelection.Select(p => p.Data.Copy()).ToList();
        Insert(segs, pics, "front", Matrix.Identity);
        return true;
    }

    private void Insert(List<Segment> segs, List<RefPicture> pics, string mode, Matrix m)
    {
        int layer = CurrentLayerId, at = Ann.Segments.Count;
        var picked = Ann.Segments.Select((s, i) => (s, i)).Where(x => Selection.Contains(x.s)).ToList();
        if (mode is "front" or "back" && picked.Count > 0)
        {
            layer = picked[^1].s.Layer;
            at = mode == "front" ? picked.Max(x => x.i) + 1 : picked.Min(x => x.i);
        }
        else if (mode == "back")
        {
            int first = Ann.Segments.FindIndex(s => s.Layer == layer);
            at = first < 0 ? Ann.Segments.Count : first;
        }
        // groups stay groups, as new ones; strokes come last in the writing order; letters of another text go to the active one
        int nextGroup = Ann.Segments.Select(s => s.Group ?? 0).DefaultIfEmpty(0).Max() + 1;
        var groups = new Dictionary<int, int>();
        foreach (var s in segs)
        {
            CopyTransformed(s, s, m);
            s.Layer = layer;
            s.Hidden = false;
            s.Locked = false;
            if (s.Group is int g) { if (!groups.TryGetValue(g, out var ng)) groups[g] = ng = nextGroup++; s.Group = ng; }
            if (IsStrokeKind(s)) s.Order = ++_strokeOrder;
            if (s.Kind is "stroke" or "letter" or "dots" or "diacritic")
            {
                var chip = s.Chip >= 0 && s.Chip < Chips.Count && Chips[s.Chip].Letter == s.Letter ? Chips[s.Chip] : ChipAt(Active) is { } ca ? Chips.FirstOrDefault(x => x.Chip.Index == ca.Index) : null;
                if (chip != null) { s.Chip = chip.Chip.Index; s.Letter = chip.Letter; s.Form = Arabic.FormKey(chip.Chip.Form); }
            }
        }
        Ann.Segments.InsertRange(Math.Clamp(at, 0, Ann.Segments.Count), segs);
        var placed = new List<PlacedPicture>();
        if (_board != null)
            foreach (var d in pics)
            {
                var tl = m.Transform(new Point(d.X, d.Y));
                d.X = tl.X; d.Y = tl.Y;
                d.Layer = layer;
                d.Hidden = false;
                d.Locked = false;
                _board.Pictures.Add(d);
                var p = new PlacedPicture { Data = d, Image = System.IO.File.Exists(d.File) ? Images.Load(d.File) : null };
                Pictures.Add(p);
                placed.Add(p);
            }
        if (placed.Count > 0) { SaveBoard(now: true); NotifyReference(); }
        if (EditMode != "select") { EditMode = "select"; NotifyModeButtons(); }
        Selection.Clear();
        Selection.AddRange(segs.Where(s => IsStrokeKind(s) || IsShape(s)));
        PictureSelection.Clear();
        PictureSelection.AddRange(placed);
        SelectedOrder = 0;
        Refresh();
        LayersChanged?.Invoke();
    }

    // ================================================================== the arrow keys
    private bool _nudging;
    private Vector _nudged;

    /// <summary>How far one press moves (picture pixels); Shift: ten times.</summary>
    public double NudgeStep => _main.Settings.NudgeStep;

    /// <summary>
    /// An arrow key: what is picked moves by the step. The presses of a run add up from the same start, so the run is one
    /// step of Ctrl+Z; it ends with <see cref="EndNudge"/>.
    /// </summary>
    public void NudgeBy(double dx, double dy)
    {
        if (!HasSelection) return;
        if (!_nudging) { BeginTransform(); _nudging = true; _nudged = new Vector(); }
        _nudged += new Vector(dx, dy);
        ApplyTransform(new Matrix(1, 0, 0, 1, _nudged.X, _nudged.Y));
    }

    public void EndNudge()
    {
        if (!_nudging) return;
        _nudging = false;
        EndTransform();
    }

    // ================================================================== Opacity (the bar by the page's name), like Illustrator
    /// <summary>The field shows a value (something is picked).</summary>
    [ObservableProperty] private bool _opacityEnabled;
    /// <summary>"35%", or empty when the picked drawings differ.</summary>
    [ObservableProperty] private string _opacityText = "";
    [ObservableProperty] private double _opacityValue = 100;
    private bool _opacityLive, _settingOpacity;

    /// <summary>What the Opacity works on: the picked drawings and pictures (with the Curvature tool the bent stroke); with
    /// nothing picked on a library piece, its picture (as the old slider did).</summary>
    private (List<Segment> Segs, List<PlacedPicture> Pics, bool Piece) OpacityTargets()
    {
        var segs = new List<Segment>();
        var pics = new List<PlacedPicture>();
        if (Item == null) return (segs, pics, false);
        if (IsSelectMode) { segs.AddRange(Selection); pics.AddRange(PictureSelection); }
        else if (SelectedStroke is { } s) segs.Add(s);
        return (segs, pics, segs.Count == 0 && pics.Count == 0 && _board == null && Image != null);
    }

    public double PictureOpacityOf(PlacedPicture p) => Math.Clamp(p.Data.Opacity ?? _board?.RefOpacity ?? 0.35, 0, 1);

    /// <summary>The field follows what is picked (called whenever the picture is drawn: it only changes what differs).</summary>
    public void UpdateOpacityField()
    {
        SyncColorsFromSelection();
        if (_opacityLive) return;
        var (segs, pics, piece) = OpacityTargets();
        var values = segs.Select(s => s.Opacity ?? 1).Concat(pics.Select(PictureOpacityOf)).ToList();
        if (piece) values.Add(_main.Settings.PictureOpacity);
        OpacityEnabled = values.Count > 0;
        _settingOpacity = true;
        try
        {
            if (values.Count > 0 && values.All(v => Math.Abs(v - values[0]) < 0.005)) { OpacityText = $"{values[0] * 100:0}%"; OpacityValue = Math.Round(values[0] * 100); }
            else { OpacityText = ""; OpacityValue = 100; }
        }
        finally { _settingOpacity = false; }
    }

    /// <summary>The slider taken in hand: one step of Ctrl+Z for the whole drag.</summary>
    public void BeginOpacity()
    {
        if (_opacityLive || !OpacityEnabled) return;
        var (segs, pics, _) = OpacityTargets();
        if (segs.Count + pics.Count > 0) Checkpoint();
        _opacityLive = true;
    }

    public void EndOpacity()
    {
        if (!_opacityLive) return;
        _opacityLive = false;
        SaveBoard(now: true);
        Refresh();
    }

    /// <summary>A value typed (Enter) or picked on the slider: 0 … 100 %.</summary>
    public void SetOpacity(double percent)
    {
        var (segs, pics, piece) = OpacityTargets();
        if (segs.Count == 0 && pics.Count == 0 && !piece) return;
        double v = Math.Clamp(percent, 0, 100) / 100;
        if (!_opacityLive && segs.Count + pics.Count > 0) Checkpoint();
        foreach (var s in segs) s.Opacity = v >= 0.999 ? null : Math.Round(v, 3);
        foreach (var p in pics) p.Data.Opacity = Math.Round(v, 3);
        if (piece) PictureOpacity = Math.Max(5, v * 100);
        _settingOpacity = true;
        try { OpacityText = $"{v * 100:0}%"; OpacityValue = Math.Round(v * 100); }
        finally { _settingOpacity = false; }
        if (pics.Count > 0) { NotifyReference(); if (!_opacityLive) SaveBoard(now: true); }
        if (_opacityLive) Redraw?.Invoke(); else Refresh();
    }

    partial void OnOpacityValueChanged(double value)
    {
        if (_settingOpacity) return;
        SetOpacity(value);
    }
}
