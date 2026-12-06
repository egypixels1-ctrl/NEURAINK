using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>A row of the Layers panel: a layer, a group, a drawing or a picture.</summary>
public sealed partial class LayerRow : ObservableObject
{
    public required string Kind { get; init; }          // layer | group | item | picture
    public int Depth { get; init; }
    public int LayerId { get; init; }
    public int? GroupId { get; init; }
    public Segment? Seg { get; init; }
    public PlacedPicture? Pic { get; init; }
    public string Name { get; init; } = "";
    public Geometry? Thumb { get; init; }
    public ImageSource? Image { get; init; }
    public Brush LayerBrush { get; init; } = Brushes.SteelBlue;
    public Brush ThumbBrush { get; init; } = Brushes.Black;
    public bool HasChildren { get; init; }
    public bool IsLayer => Kind == "layer";
    public bool IsContainer => Kind is "layer" or "group";
    public Thickness Indent => new(Depth * 14, 0, 0, 0);
    [ObservableProperty] private bool _hidden;
    [ObservableProperty] private bool _locked;
    [ObservableProperty] private bool _selected;
    [ObservableProperty] private bool _expanded = true;
    /// <summary>The layer new drawings go to.</summary>
    [ObservableProperty] private bool _current;
    /// <summary>A row dragged over this one: the thin line above / below it, or a frame (into a layer or a group).</summary>
    [ObservableProperty] private bool _dropAbove;
    [ObservableProperty] private bool _dropBelow;
    [ObservableProperty] private bool _dropInto;
    public bool IsGroup => Kind == "group";
}

/// <summary>
/// The Layers panel, like Illustrator's: "Layer 1" holds everything in the order it was drawn (the newest on top); layers and
/// groups can be made by the user, each row can be hidden, locked, picked, renamed, moved; the magnifier finds the picked
/// drawing in the list. Only for organising the work: hidden or locked drawings stay part of what the model learns.
/// </summary>
public sealed partial class AnnotateViewModel
{
    public RangeCollection<LayerRow> LayerRows { get; } = [];
    public event Action? LayersChanged;
    private readonly HashSet<string> _collapsed = [];
    private int _currentLayer;

    [ObservableProperty] private string _layersCount = "";

    /// <summary>The layers of the piece open (at least one: "Layer 1").</summary>
    private List<LayerInfo> EnsureLayers()
    {
        if (Ann.Layers.Count == 0) Ann.Layers.Add(new LayerInfo { Id = 1, Name = Loc.F("Layers.Default", 1), Color = LayerInfo.Colors[0] });
        int first = Ann.Layers[0].Id;
        foreach (var s in Ann.Segments) if (s.Layer == 0 || Ann.Layers.All(l => l.Id != s.Layer)) s.Layer = CurrentLayerId;
        foreach (var p in Pictures) if (Ann.Layers.All(l => l.Id != p.Data.Layer)) p.Data.Layer = first;
        return Ann.Layers;
    }

    /// <summary>The layer new drawings go to (the one last picked in the panel; the top one by default).</summary>
    public int CurrentLayerId
    {
        get
        {
            if (Ann.Layers.Count == 0) return 1;
            return Ann.Layers.Any(l => l.Id == _currentLayer) ? _currentLayer : Ann.Layers[0].Id;
        }
    }

    public bool IsLayerHidden(int id) => Ann.Layers.FirstOrDefault(l => l.Id == id)?.Hidden == true;
    public bool IsLayerLocked(int id) => Ann.Layers.FirstOrDefault(l => l.Id == id)?.Locked == true;
    /// <summary>Not drawn (itself or its layer hidden).</summary>
    public bool IsHidden(Segment s) => s.Hidden || IsLayerHidden(s.Layer);
    /// <summary>Cannot be picked or changed on the artboard (hidden, or locked, or its layer).</summary>
    public bool IsFrozen(Segment s) => IsHidden(s) || s.Locked || IsLayerLocked(s.Layer);

    /// <summary>Drawings in the order they are drawn: the bottom layer first, each layer in the order drawn.</summary>
    public IEnumerable<Segment> DrawOrder()
    {
        var order = Ann.Layers.Select((l, i) => (l.Id, i)).ToDictionary(x => x.Id, x => x.i);
        return Ann.Segments.Select((s, i) => (s, i))
            .OrderByDescending(x => order.TryGetValue(x.s.Layer, out var k) ? k : 0).ThenBy(x => x.i)
            .Select(x => x.s);
    }

    /// <summary>The colour of a drawing's layer (its path and points show in it when picked, like Illustrator).</summary>
    public Color LayerColorOf(Segment s) => LayerColor(s.Layer);
    /// <summary>The colour of the layer new drawings go to.</summary>
    public Color CurrentLayerColor => LayerColor(CurrentLayerId);

    private Color LayerColor(int id)
    {
        var hex = Ann.Layers.FirstOrDefault(l => l.Id == id)?.Color ?? LayerInfo.Colors[0];
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Color.FromRgb(0x4F, 0x7F, 0xFF); }
    }

    private static Brush BrushOf(string hex)
    {
        try { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        catch { return Brushes.SteelBlue; }
    }

    private string RowName(Segment s)
    {
        if (!string.IsNullOrWhiteSpace(s.Name)) return s.Name!;
        string kind = s.Kind switch
        {
            "stroke" => Loc.T("Layers.Stroke"),
            "diacritic" => Loc.T("Layers.Diacritic"),
            "ornament" => Loc.T("Layers.Ornament"),
            "dots" => Loc.T("Layers.Dots"),
            "exclude" => Loc.T("Layers.Exclude"),
            _ => Loc.T("Layers.Region"),
        };
        if (s.Shape != null) kind = Loc.T("ToolName." + s.Shape);
        // a text: its first words, like Illustrator's layer of a text
        if (s.TextObj is { } t)
        {
            var words = (t.Content ?? "").Replace('\n', ' ').Trim();
            return words.Length == 0 ? $"<{Loc.T("Layers.Text")}>" : words.Length > 28 ? words[..28] + "…" : words;
        }
        return s.Letter is { Length: > 0 } l ? $"<{kind}> {l}" : $"<{kind}>";
    }

    /// <summary>The rows of the panel built again (after any change of the drawings or the layers).</summary>
    public void RebuildLayers()
    {
        var pt = System.Diagnostics.Stopwatch.StartNew();
        try { RebuildLayersNow(); } finally { PerfLog.Took("layers", pt.Elapsed.TotalMilliseconds); }
    }

    private void RebuildLayersNow()
    {
        var rows = new List<LayerRow>();
        if (Item == null) { LayerRows.ResetTo(rows); LayersCount = ""; return; }
        var layers = EnsureLayers();
        foreach (var l in layers)
        {
            var lb = BrushOf(l.Color);
            var items = Ann.Segments.Where(s => s.Layer == l.Id).Reverse().ToList();   // the newest on top
            var byGroup = items.Where(x => x.Group != null).GroupBy(x => x.Group!.Value).ToDictionary(g => g.Key, g => g.ToList());
            var pics = Pictures.Where(p => p.Data.Layer == l.Id).Reverse().ToList();
            string lkey = "L" + l.Id;
            var lrow = new LayerRow
            {
                Kind = "layer", Depth = 0, LayerId = l.Id, Name = l.Name, LayerBrush = lb, HasChildren = items.Count + pics.Count > 0,
                Hidden = l.Hidden, Locked = l.Locked, Expanded = !_collapsed.Contains(lkey), Current = l.Id == CurrentLayerId,
            };
            rows.Add(lrow);
            if (!lrow.Expanded) continue;
            var groupsDone = new HashSet<int>();
            foreach (var s in items)
            {
                if (s.Group is int g)
                {
                    if (!groupsDone.Add(g)) continue;
                    var members = byGroup[g];
                    string gkey = $"G{l.Id}:{g}";
                    var grow = new LayerRow
                    {
                        Kind = "group", Depth = 1, LayerId = l.Id, GroupId = g, Name = GroupName(g), LayerBrush = lb, HasChildren = true,
                        Thumb = GroupThumb(members), ThumbBrush = Brushes.Black,
                        Hidden = members.All(x => x.Hidden), Locked = members.All(x => x.Locked), Expanded = !_collapsed.Contains(gkey),
                    };
                    rows.Add(grow);
                    if (grow.Expanded) foreach (var m in members) rows.Add(ItemRow(m, 2, lb));
                    continue;
                }
                rows.Add(ItemRow(s, 1, lb));
            }
            foreach (var p in pics)
                rows.Add(new LayerRow
                {
                    Kind = "picture", Depth = 1, LayerId = l.Id, Pic = p, Name = $"<{Loc.T("Layers.Image")}> {p.Name}", Image = p.Image, LayerBrush = lb,
                    Hidden = p.Data.Hidden, Locked = p.Data.Locked,
                });
        }
        LayerRows.ResetTo(rows);
        LayersCount = Loc.F(layers.Count == 1 ? "Layers.CountOne" : "Layers.Count", layers.Count);
        SyncLayerSelection();
    }

    private LayerRow ItemRow(Segment s, int depth, Brush lb)
    {
        Geometry? thumb = null;
        try { thumb = ShapeOf(s); } catch { }
        var c = ColorOf(s);
        var tb = new SolidColorBrush(c); tb.Freeze();
        return new LayerRow { Kind = "item", Depth = depth, LayerId = s.Layer, GroupId = s.Group, Seg = s, Name = RowName(s), Thumb = thumb, ThumbBrush = tb, LayerBrush = lb, Hidden = s.Hidden, Locked = s.Locked };
    }

    private Geometry? GroupThumb(List<Segment> members)
    {
        try
        {
            var g = new GeometryGroup();
            foreach (var m in members) g.Children.Add(ShapeOf(m));
            g.Freeze();
            return g;
        }
        catch { return null; }
    }

    /// <summary>The rows of what is picked on the artboard light up (called as the picture is drawn: cheap).</summary>
    public void SyncLayerSelection()
    {
        foreach (var r in LayerRows)
        {
            bool sel = r.Kind switch
            {
                "item" => r.Seg != null && (Selection.Contains(r.Seg) || SelectedStroke == r.Seg),
                "picture" => r.Pic != null && PictureSelection.Contains(r.Pic),
                "group" => Selection.Any(x => x.Group == r.GroupId && x.Layer == r.LayerId),
                _ => false,
            };
            if (r.Selected != sel) r.Selected = sel;
            if (r.IsLayer) { bool cur = r.LayerId == CurrentLayerId; if (r.Current != cur) r.Current = cur; }
        }
    }

    // ------------------------------------------------------------------ what the rows do
    /// <summary>Where a Shift-click range starts (the row clicked last without Shift): what it shows, as rows are made again.</summary>
    private (string Kind, Segment? Seg, int? Group, int Layer, PlacedPicture? Pic)? _rowAnchor;

    private static (string, Segment?, int?, int, PlacedPicture?) KeyOf(LayerRow r) => (r.Kind, r.Seg, r.GroupId, r.LayerId, r.Pic);

    /// <summary>
    /// A click on a row (like Illustrator's Layers panel): its drawing (or group, picture) picked on the artboard. Ctrl: added or
    /// taken away; Shift: everything from the row clicked last to this one, as the list shows them (Ctrl+Shift: added to what is
    /// picked). A group open in the list counts by its rows; a folded one as one. A layer becomes current.
    /// </summary>
    public void ClickRow(LayerRow r, bool add) => ClickRow(r, shift: false, ctrl: add);

    public void ClickRow(LayerRow r, bool shift, bool ctrl)
    {
        if (r.IsLayer) { _currentLayer = r.LayerId; _rowAnchor = KeyOf(r); SyncLayerSelection(); return; }
        _currentLayer = r.LayerId;
        if (EditMode != "select") { EditMode = "select"; NotifyModeButtons(); }
        int anchor = _rowAnchor is { } k ? LayerRows.ToList().FindIndex(x => KeyOf(x) == k) : -1;
        if (shift && anchor >= 0)
        {
            int at = LayerRows.IndexOf(r);
            if (!ctrl) { Selection.Clear(); PictureSelection.Clear(); SelectedOrder = 0; }
            for (int i = Math.Min(anchor, at); i <= Math.Max(anchor, at); i++) Pick(LayerRows[i], toggle: false, range: true);
            SyncLayerSelection();
            Redraw?.Invoke();
            return;
        }
        if (!ctrl) { Selection.Clear(); PictureSelection.Clear(); SelectedOrder = 0; }
        Pick(r, toggle: ctrl);
        _rowAnchor = KeyOf(r);
        SyncLayerSelection();
        Redraw?.Invoke();
    }

    /// <summary>A row's drawings picked (toggle: taken away when they already are).</summary>
    private void Pick(LayerRow r, bool toggle, bool range = false)
    {
        void Toggle(Segment s)
        {
            if (range && IsFrozen(s)) return;
            if (toggle && Selection.Contains(s)) Selection.Remove(s); else if (!Selection.Contains(s)) Selection.Add(s);
        }
        switch (r.Kind)
        {
            case "item" when r.Seg != null: Toggle(r.Seg); break;
            // an open group is picked by its rows (they are in the range too)
            case "group" when !toggle && r.Expanded && r.HasChildren: break;
            case "group": foreach (var s in Ann.Segments.Where(x => x.Group == r.GroupId && x.Layer == r.LayerId)) Toggle(s); break;
            case "picture" when r.Pic != null:
                if (range && (r.Pic.Data.Hidden || r.Pic.Data.Locked)) return;
                if (toggle && PictureSelection.Contains(r.Pic)) PictureSelection.Remove(r.Pic); else if (!PictureSelection.Contains(r.Pic)) PictureSelection.Add(r.Pic);
                break;
        }
    }

    [RelayCommand]
    private void ToggleRowHidden(LayerRow? r)
    {
        if (r == null) return;
        Checkpoint();
        bool v = !r.Hidden;
        switch (r.Kind)
        {
            case "layer": if (Ann.Layers.FirstOrDefault(l => l.Id == r.LayerId) is { } l) l.Hidden = v; break;
            case "group": foreach (var s in Ann.Segments.Where(x => x.Group == r.GroupId && x.Layer == r.LayerId)) s.Hidden = v; break;
            case "item" when r.Seg != null: r.Seg.Hidden = v; break;
            case "picture" when r.Pic != null: r.Pic.Data.Hidden = v; SaveBoard(now: true); break;
        }
        if (v) { Selection.RemoveAll(IsFrozen); PictureSelection.RemoveAll(p => p.Data.Hidden || IsLayerHidden(p.Data.Layer)); }
        NotifyReference();
        Refresh();
    }

    [RelayCommand]
    private void ToggleRowLocked(LayerRow? r)
    {
        if (r == null) return;
        Checkpoint();
        bool v = !r.Locked;
        switch (r.Kind)
        {
            case "layer": if (Ann.Layers.FirstOrDefault(l => l.Id == r.LayerId) is { } l) l.Locked = v; break;
            case "group": foreach (var s in Ann.Segments.Where(x => x.Group == r.GroupId && x.Layer == r.LayerId)) s.Locked = v; break;
            case "item" when r.Seg != null: r.Seg.Locked = v; break;
            case "picture" when r.Pic != null: r.Pic.Data.Locked = v; SaveBoard(now: true); break;
        }
        if (v) { Selection.RemoveAll(IsFrozen); PictureSelection.RemoveAll(p => p.Data.Locked || IsLayerLocked(p.Data.Layer)); }
        Refresh();
    }

    [RelayCommand]
    private void ToggleRowExpanded(LayerRow? r)
    {
        if (r == null || !r.IsContainer) return;
        string key = r.IsLayer ? "L" + r.LayerId : $"G{r.LayerId}:{r.GroupId}";
        if (!_collapsed.Remove(key)) _collapsed.Add(key);
        RebuildLayers();
    }

    /// <summary>Double-click on a row's name: a new name (a layer, a drawing, a picture).</summary>
    public Func<string, string, string?>? AskName { get; set; }

    public void RenameRow(LayerRow r)
    {
        var now = r.IsLayer ? r.Name : r.IsGroup && r.GroupId is int gid ? Ann.GroupNames.GetValueOrDefault(gid.ToString(), "") : r.Seg?.Name ?? r.Pic?.Data.Name ?? "";
        if (AskName?.Invoke(Loc.T("Layers.Rename"), now) is not { } name) return;
        name = name.Trim();
        Checkpoint();
        switch (r.Kind)
        {
            case "layer": if (name.Length > 0 && Ann.Layers.FirstOrDefault(l => l.Id == r.LayerId) is { } l) l.Name = name; break;
            case "item" when r.Seg != null: r.Seg.Name = name.Length > 0 ? name : null; break;
            // a group's name (empty: <Group> again)
            case "group" when r.GroupId is int g:
                if (name.Length > 0) Ann.GroupNames[g.ToString()] = name; else Ann.GroupNames.Remove(g.ToString());
                if (CurrentTab != null) CurrentTab.IsDirty = true;
                break;
            case "picture" when r.Pic != null: r.Pic.Data.Name = name.Length > 0 ? name : null; SaveBoard(now: true); break;
        }
        Refresh();
    }

    /// <summary>A new layer on top (it becomes the current one: what is drawn next goes to it).</summary>
    [RelayCommand]
    private void NewLayer()
    {
        if (Item == null) return;
        Checkpoint();
        EnsureLayers();
        int id = Ann.Layers.Max(l => l.Id) + 1;
        Ann.Layers.Insert(0, new LayerInfo { Id = id, Name = Loc.F("Layers.Default", id), Color = LayerInfo.Colors[(id - 1) % LayerInfo.Colors.Length] });
        _currentLayer = id;
        Refresh();
    }

    /// <summary>The picked drawings moved to a new layer of their own (like "Collect in New Layer").</summary>
    [RelayCommand]
    private void NewSublayer()
    {
        if (Item == null) return;
        if (Selection.Count == 0 && PictureSelection.Count == 0) { NewLayer(); return; }
        Checkpoint();
        EnsureLayers();
        int id = Ann.Layers.Max(l => l.Id) + 1;
        int at = Math.Max(0, Ann.Layers.FindIndex(l => l.Id == CurrentLayerId));
        Ann.Layers.Insert(at, new LayerInfo { Id = id, Name = Loc.F("Layers.Default", id), Color = LayerInfo.Colors[(id - 1) % LayerInfo.Colors.Length] });
        foreach (var s in Selection) s.Layer = id;
        foreach (var p in PictureSelection) p.Data.Layer = id;
        SaveBoard(now: true);
        _currentLayer = id;
        Refresh();
    }

    /// <summary>The trash button: the picked drawings go; with nothing picked, the current layer and what it holds.</summary>
    [RelayCommand]
    private void DeleteLayerSelection()
    {
        if (Item == null) return;
        if (HasSelection) { DeleteSelection(); return; }
        EnsureLayers();
        if (Ann.Layers.Count <= 1) return;
        var layer = Ann.Layers.FirstOrDefault(l => l.Id == CurrentLayerId);
        if (layer == null) return;
        int n = Ann.Segments.Count(s => s.Layer == layer.Id) + Pictures.Count(p => p.Data.Layer == layer.Id);
        if (n > 0 && !Dialogs.Confirm(Loc.F("Layers.DeleteAsk", layer.Name, n))) return;
        Checkpoint();
        Ann.Segments.RemoveAll(s => s.Layer == layer.Id);
        DeletePictures(Pictures.Where(p => p.Data.Layer == layer.Id));
        Ann.Layers.Remove(layer);
        _currentLayer = Ann.Layers[0].Id;
        Refresh();
    }

    /// <summary>The magnifier: the list opens where the picked drawing is, and its row lights up (like Illustrator's Locate Object).</summary>
    public event Action<LayerRow>? LocateRow;

    [RelayCommand]
    private void LocateObject()
    {
        var seg = Selection.FirstOrDefault() ?? SelectedStroke;
        var pic = PictureSelection.FirstOrDefault();
        if (seg == null && pic == null) { ShowToast(Loc.T("Layers.NothingPicked")); return; }
        // open the layer (and group) that holds it
        int layer = seg?.Layer ?? pic!.Data.Layer;
        _collapsed.Remove("L" + layer);
        if (seg?.Group is int g) _collapsed.Remove($"G{layer}:{g}");
        RebuildLayers();
        var row = LayerRows.FirstOrDefault(r => seg != null ? r.Seg == seg : r.Pic == pic);
        if (row != null) LocateRow?.Invoke(row);
    }

    /// <summary>Ctrl+G: the picked drawings become a group (picked and moved together); Shift+Ctrl+G takes it apart.</summary>
    public void GroupSelection()
    {
        var picked = Selection.Where(s => !IsFrozen(s)).ToList();
        if (picked.Count < 2) return;
        Checkpoint();
        int id = Ann.Segments.Select(s => s.Group ?? 0).DefaultIfEmpty(0).Max() + 1;
        int layer = picked[0].Layer;
        foreach (var s in picked) { s.Group = id; s.Layer = layer; }
        Refresh();
    }

    public void UngroupSelection()
    {
        var picked = Selection.Where(s => s.Group != null).ToList();
        if (picked.Count == 0) return;
        Checkpoint();
        var groups = picked.Select(s => s.Group).ToHashSet();
        foreach (var s in Ann.Segments.Where(s => groups.Contains(s.Group))) s.Group = null;
        foreach (var g in groups) if (g is int gi) Ann.GroupNames.Remove(gi.ToString());
        Refresh();
    }

    /// <summary>A drawing picked on the artboard brings the rest of its group with it.</summary>
    private void ExpandToGroups()
    {
        var groups = Selection.Where(s => s.Group != null).Select(s => (s.Layer, s.Group)).ToHashSet();
        if (groups.Count == 0) return;
        foreach (var s in Ann.Segments)
            if (s.Group != null && groups.Contains((s.Layer, s.Group)) && !Selection.Contains(s) && !IsFrozen(s)) Selection.Add(s);
    }

    /// <summary>A group's name in the Layers panel (&lt;Group&gt; until it is named).</summary>
    private string GroupName(int g) => Ann.GroupNames.TryGetValue(g.ToString(), out var n) && n.Length > 0 ? n : $"<{Loc.T("Layers.Group")}>";

    /// <summary>
    /// A row dragged onto another, where the line (or the frame) showed: above or below a drawing (into its group, or out of
    /// any), into a group or a layer (on top of it), above or below a group (out of groups), a layer above or below a layer.
    /// </summary>
    public void MoveRow(LayerRow from, LayerRow to, string where = "above")
    {
        if (from == to) return;
        Checkpoint();
        if (from.IsLayer)
        {
            var a = Ann.Layers.FirstOrDefault(l => l.Id == from.LayerId);
            var b = Ann.Layers.FirstOrDefault(l => l.Id == to.LayerId);
            if (a == null || b == null || a == b) { Refresh(); return; }
            Ann.Layers.Remove(a);
            Ann.Layers.Insert(Math.Clamp(Ann.Layers.IndexOf(b) + (where == "below" ? 1 : 0), 0, Ann.Layers.Count), a);
            Refresh();
            return;
        }
        if (from.Kind == "picture" && from.Pic != null)
        {
            from.Pic.Data.Layer = to.LayerId;
            if (to.Pic != null && _board != null)
            {
                _board.Pictures.Remove(from.Pic.Data);
                _board.Pictures.Insert(Math.Clamp(_board.Pictures.IndexOf(to.Pic.Data) + (where == "below" ? 0 : 1), 0, _board.Pictures.Count), from.Pic.Data);
                Pictures.Remove(from.Pic);
                Pictures.Insert(Math.Clamp(Pictures.IndexOf(to.Pic) + (where == "below" ? 0 : 1), 0, Pictures.Count), from.Pic);
            }
            SaveBoard(now: true);
            NotifyReference();
            Refresh();
            return;
        }
        var moving = from.Kind == "group"
            ? Ann.Segments.Where(s => s.Group == from.GroupId && s.Layer == from.LayerId).ToList()
            : from.Seg != null ? new List<Segment> { from.Seg } : new List<Segment>();
        if (moving.Count == 0 || to.Seg != null && moving.Contains(to.Seg)) { Refresh(); return; }
        foreach (var s in moving) Ann.Segments.Remove(s);
        // the list shows the newest on top: "above" a row is after it in the drawing order
        int at;
        int? group;
        if (to.Seg != null)
        {
            at = Ann.Segments.IndexOf(to.Seg) + (where == "below" ? 0 : 1);
            group = to.Seg.Group;
        }
        else if (to.Kind == "group")
        {
            int first = Ann.Segments.FindIndex(s => s.Group == to.GroupId && s.Layer == to.LayerId);
            int last = Ann.Segments.FindLastIndex(s => s.Group == to.GroupId && s.Layer == to.LayerId);
            at = where == "below" ? first : last + 1;
            group = where == "into" ? to.GroupId : null;
        }
        else
        {
            at = Ann.Segments.FindLastIndex(s => s.Layer == to.LayerId) + 1;   // on top of the layer
            group = null;
        }
        if (at < 0) at = Ann.Segments.Count;
        at = Math.Clamp(at, 0, Ann.Segments.Count);
        foreach (var s in moving)
        {
            s.Layer = to.LayerId;
            // a group keeps its own number; a drawing takes the group it lands in (or none)
            if (from.Kind != "group") s.Group = group;
        }
        Ann.Segments.InsertRange(at, moving);
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        Refresh();
    }

    /// <summary>
    /// A row dropped on the bin of the Layers panel: it goes (with the rows picked with it). A group or a layer with drawings
    /// asks first; the last layer stays. One Ctrl+Z brings it back.
    /// </summary>
    public void DeleteRow(LayerRow r)
    {
        if (Item == null) return;
        // one of the picked drawings: all of them
        if (r.Kind is "item" or "picture" && (r.Seg != null && Selection.Contains(r.Seg) || r.Pic != null && PictureSelection.Contains(r.Pic)) && HasSelection)
        {
            DeleteSelection();
            return;
        }
        switch (r.Kind)
        {
            case "item" when r.Seg != null:
                Checkpoint();
                Ann.Segments.Remove(r.Seg);
                Selection.Remove(r.Seg);
                break;
            case "picture" when r.Pic != null:
                Checkpoint();
                DeletePictures(new[] { r.Pic });
                break;
            case "group" when r.GroupId is int g:
                var members = Ann.Segments.Where(s => s.Group == g && s.Layer == r.LayerId).ToList();
                if (members.Count > 0 && !Dialogs.Confirm(Loc.F("Layers.DeleteGroupAsk", GroupName(g), members.Count))) return;
                Checkpoint();
                foreach (var s in members) { Ann.Segments.Remove(s); Selection.Remove(s); }
                Ann.GroupNames.Remove(g.ToString());
                break;
            case "layer":
                EnsureLayers();
                if (Ann.Layers.Count <= 1) { ShowToast(Loc.T("Layers.LastOne")); return; }
                var layer = Ann.Layers.FirstOrDefault(l => l.Id == r.LayerId);
                if (layer == null) return;
                int n = Ann.Segments.Count(s => s.Layer == layer.Id) + Pictures.Count(p => p.Data.Layer == layer.Id);
                if (n > 0 && !Dialogs.Confirm(Loc.F("Layers.DeleteAsk", layer.Name, n))) return;
                Checkpoint();
                Ann.Segments.RemoveAll(s => s.Layer == layer.Id);
                DeletePictures(Pictures.Where(p => p.Data.Layer == layer.Id).ToList());
                Ann.Layers.Remove(layer);
                if (_currentLayer == layer.Id) _currentLayer = Ann.Layers[0].Id;
                break;
            default: return;
        }
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        Refresh();
    }

    /// <summary>Right click › Ungroup on a group's row (Shift+Ctrl+G with it picked): its drawings stay where they are.</summary>
    public void UngroupRow(LayerRow r)
    {
        if (r.GroupId is not int g) return;
        Checkpoint();
        foreach (var s in Ann.Segments.Where(s => s.Group == g && s.Layer == r.LayerId)) s.Group = null;
        Ann.GroupNames.Remove(g.ToString());
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        Refresh();
    }
}

/// <summary>A row of the Artboards panel.</summary>
public sealed partial class ArtboardRow : ObservableObject
{
    public required Artboard Board { get; init; }
    public string Name => Board.Text.Length > 0 ? Board.Text : $"#{Board.Id}";
    public string Info => $"#{Board.Id}  ·  {Board.Width} × {Board.Height}";
    public Geometry? Thumb { get; init; }
    public double Aspect => Board.Height > 0 ? Board.Width / (double)Board.Height : 1;
    [ObservableProperty] private bool _isOpen;
}

public sealed partial class AnnotateViewModel
{
    /// <summary>The artboards made (newest first), like Illustrator's Artboards panel: click opens one in a tab.</summary>
    public ObservableCollection<ArtboardRow> ArtboardRows { get; } = [];

    public void RefreshArtboards()
    {
        ArtboardRows.Clear();
        foreach (var b in _main.Artboards.All().Where(a => a.Design == IsDesign))
        {
            Geometry? thumb = null;
            try
            {
                if (_main.Annotations.Load(b.Id) is { } ann)
                {
                    var g = new GeometryGroup();
                    foreach (var s in ann.Segments.Where(x => x.Brush != null && x.Stroke is { Count: > 0 })) g.Children.Add(StrokeGeometry.ForSegment(s));
                    // the page itself, so the drawing sits where it is on it
                    g.Children.Add(new RectangleGeometry(new Rect(0, 0, b.Width, b.Height)));
                    g.Freeze();
                    thumb = g;
                }
            }
            catch { }
            ArtboardRows.Add(new ArtboardRow { Board = b, Thumb = thumb, IsOpen = Tabs.Any(t => t.Id == b.Id) });
        }
        OnPropertyChanged(nameof(ArtboardsCount));
    }

    [RelayCommand]
    private void OpenArtboard(ArtboardRow? r)
    {
        if (r == null) return;
        if (Tabs.FirstOrDefault(t => t.Id == r.Board.Id) is { } tab) Activate(tab);
        else OpenInNewTab(r.Board.Id);
        foreach (var x in ArtboardRows) x.IsOpen = Tabs.Any(t => t.Id == x.Board.Id);
    }

    [RelayCommand]
    private void RenameArtboard(ArtboardRow? r)
    {
        if (r == null || AskName?.Invoke(Loc.T("Layers.Rename"), r.Board.Text) is not { } name || name.Trim().Length == 0) return;
        r.Board.Text = name.Trim();
        _main.Artboards.Save(r.Board);
        if (Tabs.FirstOrDefault(t => t.Id == r.Board.Id) is { } tab) tab.Text = r.Board.Text;
        if (Item?.Id == r.Board.Id) { Text = r.Board.Text; }
        RefreshArtboards();
        _main.LibraryPage.Reload();
    }

    [RelayCommand]
    private void DuplicateArtboard(ArtboardRow? r)
    {
        if (r == null) return;
        if (_main.DuplicateArtboard(r.Board.Id) is { } item) { RefreshArtboards(); OpenInNewTab(item.Id); }
    }

    [RelayCommand]
    private void DeleteArtboard(ArtboardRow? r)
    {
        if (r == null || !Dialogs.Confirm(Loc.F("Artboards.DeleteAsk", r.Name))) return;
        if (Tabs.FirstOrDefault(t => t.Id == r.Board.Id) is { } tab) CloseTab(tab);
        if (Tabs.Any(t => t.Id == r.Board.Id)) return;   // its unsaved work kept: not deleted
        _main.DeleteArtboard(r.Board.Id);
        RefreshArtboards();
    }
}
