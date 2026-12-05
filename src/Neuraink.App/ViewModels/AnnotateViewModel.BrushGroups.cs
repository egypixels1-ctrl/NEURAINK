using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// The Brushes list kept in order: groups (Ctrl + right click picks brushes, Group / Ctrl+G makes a group of them; a group
/// folds, is renamed, ungrouped or deleted with its brushes), brushes pinned to their place (Pin: new, moved or deleted brushes
/// go round them), and the list folded with the brush's settings still shown.
/// </summary>
public sealed partial class AnnotateViewModel
{
    private readonly HashSet<BrushTip> _markedBrushes = [];

    /// <summary>The brush in use (the one row shown when the list is folded).</summary>
    /// <summary>Under the name of the brush in use: its size and smoothing.</summary>
    public string BrushInUseInfo => $"{BrushSize:0} px · {Loc.T("Brush.StreamLine")} {StreamLine:0}%";

    /// <summary>The size, the smoothing or the brush changed: the line under its name follows; a new brush: the card glows once.</summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(BrushSize) or nameof(StreamLine) or nameof(BrushInUse)) base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(BrushInUseInfo)));
        if (e.PropertyName == nameof(BrushInUse) && _main.Settings.BrushIndex != _lastBrushShown) { _lastBrushShown = _main.Settings.BrushIndex; BrushChangedGlow?.Invoke(); }
    }

    private int _lastBrushShown = -1;
    public event Action? BrushChangedGlow;

    /// <summary>The brush in use (the folded list shows it): the one drawing now, even inside a folded group.</summary>
    public BrushItem? BrushInUse => BrushList.FirstOrDefault(b => b.IsBrush && b.Index == _main.Settings.BrushIndex)
        ?? (_main.Settings.Brushes.Count > 0 ? new BrushItem { Tip = Tip, Index = _main.Settings.BrushIndex } : null);

    /// <summary>The Brushes card: the list open (folded, the brush's settings stay).</summary>
    public bool BrushesOpen
    {
        get => !_main.Settings.BrushesFolded;
        set
        {
            _main.Settings.BrushesFolded = !value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(BrushInUse));
            _main.SaveSettings();
            // opened: the list shows the brush in use (scrolled to it)
            if (value) BrushListOpened?.Invoke(BrushInUse);
        }
    }

    [RelayCommand] private void ToggleBrushes() => BrushesOpen = !BrushesOpen;
    public event Action<BrushItem?>? BrushListOpened;

    /// <summary>
    /// The order of the list: a group's brushes together (where its first brush is), then the pinned brushes back at their
    /// places — among the rows of the list (a group counts as one), or among the brushes of their group.
    /// </summary>
    private void ArrangeBrushes()
    {
        var st = _main.Settings;
        var list = st.Brushes;
        if (list.Count == 0) return;
        var inUse = st.BrushIndex >= 0 && st.BrushIndex < list.Count ? list[st.BrushIndex] : null;
        var groups = st.BrushGroups;
        foreach (var b in list) if (b.Group != null && !groups.Any(g => g.Id == b.Group)) b.Group = null;
        var units = new List<object>();
        var seen = new HashSet<string>();
        foreach (var b in list)
        {
            if (b.Group == null) units.Add(b);
            else if (seen.Add(b.Group)) units.Add(groups.First(g => g.Id == b.Group));
        }
        Settle(units, u => u is BrushTip t ? t.Pin : null);
        var flat = new List<BrushTip>();
        foreach (var u in units)
        {
            if (u is BrushTip t) { flat.Add(t); continue; }
            var g = (BrushGroup)u;
            var members = list.Where(x => x.Group == g.Id).ToList();
            Settle(members, x => x.Pin);
            flat.AddRange(members);
        }
        groups.RemoveAll(g => !flat.Any(x => x.Group == g.Id));
        list.Clear();
        list.AddRange(flat);
        if (inUse != null) st.BrushIndex = Math.Max(0, list.IndexOf(inUse));
        _markedBrushes.RemoveWhere(b => !list.Contains(b));
    }

    private static void Settle<T>(List<T> items, Func<T, int?> pin)
    {
        var pinned = items.Where(x => pin(x) != null).OrderBy(x => pin(x)).ToList();
        if (pinned.Count == 0) return;
        foreach (var p in pinned) items.Remove(p);
        foreach (var p in pinned) items.Insert(Math.Clamp(pin(p)!.Value, 0, items.Count), p);
    }

    /// <summary>Where a brush is in its part of the list (the rows of the list, or the brushes of its group).</summary>
    private int PlaceOf(BrushTip t)
    {
        var list = _main.Settings.Brushes;
        if (t.Group != null) return list.Where(x => x.Group == t.Group).ToList().IndexOf(t);
        int n = 0;
        string? last = null;
        foreach (var b in list)
        {
            if (b == t) return n;
            if (b.Group == null) n++;
            else if (b.Group != last) n++;
            last = b.Group;
        }
        return n;
    }

    /// <summary>Right click › Pin / Unpin: the brush keeps its place when brushes are made, moved or deleted.</summary>
    [RelayCommand]
    private void TogglePin(BrushItem? b)
    {
        if (b == null || b.IsGroup) return;
        b.Tip.Pin = b.Tip.Pin == null ? PlaceOf(b.Tip) : null;
        _main.SaveSettings();
        LoadBrushes();
    }

    private BrushTip? _lastMarked;

    /// <summary>Ctrl + click: the brush picked to be grouped (or no longer).</summary>
    public void MarkBrush(BrushItem b)
    {
        if (b.IsGroup) return;
        if (!_markedBrushes.Remove(b.Tip)) _markedBrushes.Add(b.Tip);
        b.IsMarked = _markedBrushes.Contains(b.Tip);
        _lastMarked = b.Tip;
    }

    /// <summary>Shift + click: every brush between the last one picked (or the one in use) and this one.</summary>
    public void MarkBrushRun(BrushItem b)
    {
        if (b.IsGroup) return;
        var rows = BrushList.Where(x => x.IsBrush).ToList();
        var from = rows.FindIndex(x => x.Tip == (_lastMarked ?? Tip));
        var to = rows.IndexOf(b);
        if (from < 0) from = to;
        for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) { _markedBrushes.Add(rows[i].Tip); rows[i].IsMarked = true; }
        _lastMarked = b.Tip;
    }

    public bool HasMarkedBrushes => _markedBrushes.Count > 0;

    public void ClearBrushMarks()
    {
        _markedBrushes.Clear();
        foreach (var x in BrushList) x.IsMarked = false;
    }

    /// <summary>Right click › Group, or Ctrl+G over the list: the picked brushes (else the one clicked, or the one in use) become a group.</summary>
    [RelayCommand]
    public void GroupBrushes(BrushItem? clicked)
    {
        var st = _main.Settings;
        var list = st.Brushes;
        var members = list.Where(_markedBrushes.Contains).ToList();
        if (clicked is { IsGroup: false } c && !members.Contains(c.Tip)) members.Add(c.Tip);
        if (members.Count == 0 && st.BrushIndex >= 0 && st.BrushIndex < list.Count) members.Add(list[st.BrushIndex]);
        if (members.Count == 0) return;
        members = members.OrderBy(list.IndexOf).ToList();
        int n = 1;
        while (st.BrushGroups.Any(g => g.Name == Loc.F("Brushes.GroupName", n))) n++;
        var group = new BrushGroup { Name = Loc.F("Brushes.GroupName", n) };
        st.BrushGroups.Add(group);
        // where its first brush was (as a row of the list)
        int at = list.IndexOf(members[0]);
        foreach (var m in members) { list.Remove(m); m.Group = group.Id; m.Pin = null; }
        list.InsertRange(Math.Clamp(at, 0, list.Count), members);
        ClearBrushMarks();
        _main.SaveSettings();
        LoadBrushes();
    }

    /// <summary>Right click › Ungroup: the group goes, its brushes stay where they are.</summary>
    [RelayCommand]
    private void UngroupBrushes(BrushItem? b)
    {
        var id = b?.Group?.Id ?? b?.Tip.Group;
        if (id == null) return;
        foreach (var t in _main.Settings.Brushes.Where(x => x.Group == id)) { t.Group = null; t.Pin = null; }
        _main.Settings.BrushGroups.RemoveAll(g => g.Id == id);
        _main.SaveSettings();
        LoadBrushes();
    }

    /// <summary>A group's row clicked: folded / open.</summary>
    public void ToggleBrushGroup(BrushItem b)
    {
        if (b.Group is not { } g) return;
        g.Folded = !g.Folded;
        _main.SaveSettings();
        LoadBrushes();
    }

    /// <summary>Right click › Delete on a group: asked first, then the group with its brushes (the last brushes are kept).</summary>
    public void DeleteBrushGroup(BrushItem b)
    {
        if (b.Group is not { } g) return;
        var list = _main.Settings.Brushes;
        var members = list.Where(x => x.Group == g.Id).ToList();
        if (members.Count >= list.Count) { ShowToast(Loc.T("Brushes.LastOne")); return; }
        if (!Dialogs.Confirm(Loc.F("Brushes.DeleteGroupAsk", g.Name, members.Count))) return;
        var inUse = _main.Settings.BrushIndex >= 0 && _main.Settings.BrushIndex < list.Count ? list[_main.Settings.BrushIndex] : null;
        foreach (var m in members) list.Remove(m);
        _main.Settings.BrushGroups.Remove(g);
        _main.Settings.BrushIndex = inUse != null && list.Contains(inUse) ? list.IndexOf(inUse) : 0;
        _main.SaveSettings();
        LoadBrushes();
        Redraw?.Invoke();
    }

    /// <summary>
    /// A brush dragged in the list: above / below another brush (into that brush's group, or out of any), onto a group's row
    /// (into it), or above a group's row (out, before it). A pinned brush does not move.
    /// </summary>
    public void MoveBrush(BrushItem from, BrushItem to, bool after, bool into = false)
    {
        if (from == to || from.IsGroup) return;
        if (from.IsPinned) { ShowToast(Loc.T("Brushes.PinnedMove")); return; }
        var list = _main.Settings.Brushes;
        var inUse = Tip;
        if (!list.Remove(from.Tip)) return;
        if (to.Group is { } g)
        {
            var members = list.Where(x => x.Group == g.Id).ToList();
            int first = members.Count > 0 ? list.IndexOf(members[0]) : list.Count;
            if (into || after)
            {
                from.Tip.Group = g.Id;
                int at = into && members.Count > 0 ? list.IndexOf(members[^1]) + 1 : first;
                list.Insert(Math.Clamp(at, 0, list.Count), from.Tip);
            }
            else
            {
                from.Tip.Group = null;
                list.Insert(Math.Clamp(first, 0, list.Count), from.Tip);
            }
        }
        else
        {
            from.Tip.Group = to.Tip.Group;
            int b = list.IndexOf(to.Tip) + (after ? 1 : 0);
            list.Insert(Math.Clamp(b, 0, list.Count), from.Tip);
        }
        // a brush that leaves its group for another place is no longer pinned there
        _main.Settings.BrushIndex = Math.Max(0, list.IndexOf(inUse));
        LoadBrushes();
        _main.SaveSettings();
    }
}
