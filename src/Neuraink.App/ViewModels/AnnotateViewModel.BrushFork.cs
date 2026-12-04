using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// Ctrl held with strokes picked: the size and the brush options change those strokes at once, and the first change makes a
/// new brush of them (added to the list after the one in use); the brush they had keeps its own strokes. Ctrl + a click on a
/// brush of the list gives them that brush as it is. One Ctrl+Z takes it all back.
/// </summary>
public sealed partial class AnnotateViewModel
{
    /// <summary>The brush made by this press of Ctrl (the next changes go on into it); none after Ctrl is let go.</summary>
    private BrushTip? _forked;

    private static bool CtrlDown => (Keyboard.Modifiers & ModifierKeys.Control) != 0;

    /// <summary>The picked brush strokes (Selection tool), or the stroke in hand.</summary>
    private List<Segment> BrushTargets()
    {
        var list = new List<Segment>();
        if (Item == null) return list;
        if (IsSelectMode) list.AddRange(Selection.Where(s => s.Brush != null && s.Stroke is { Count: > 0 }));
        else if (SelectedStroke is { Brush: not null } s) list.Add(s);
        return list;
    }

    /// <summary>Ctrl let go (or the window left): the next Ctrl makes a new brush again.</summary>
    public void EndCtrlBrush() => _forked = null;

    /// <summary>A name for a new brush after its kind: "Calligraphic", then "Calligraphic 2", "Calligraphic 3" …</summary>
    private string FreeBrushName(BrushTip t)
    {
        var kind = t.Roundness >= 0.99 ? "Round" : "Calligraphic";
        var names = _main.Settings.Brushes.Select(b => b.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(kind)) return kind;
        for (int n = 2; ; n++) if (!names.Contains($"{kind} {n}")) return $"{kind} {n}";
    }

    /// <summary>
    /// When Ctrl is held over picked strokes: the brush the changes go into (made from their brush the first time, one step of
    /// Ctrl+Z before it), now the brush in use. Null without Ctrl or without strokes: the change is for the strokes to come.
    /// </summary>
    private BrushTip? CtrlBrush(BrushTip? from = null)
    {
        if (!CtrlDown) return null;
        var targets = BrushTargets();
        if (targets.Count == 0) return null;
        var list = _main.Settings.Brushes;
        if (_forked != null && list.Contains(_forked)) return _forked;
        Checkpoint();
        var made = (from ?? targets[0].Brush!).Copy();
        made.Name = FreeBrushName(made);
        made.Group = Tip.Group;
        int at = Math.Clamp(_main.Settings.BrushIndex + 1, 0, list.Count);
        list.Insert(at, made);
        _main.Settings.BrushIndex = at;
        _forked = made;
        _lastBrushStep = DateTime.Now;
        LoadBrushes();
        return made;
    }

    /// <summary>The picked strokes take this brush (each its own copy, as every stroke keeps).</summary>
    private void GiveBrush(BrushTip tip)
    {
        foreach (var s in BrushTargets()) s.Brush = tip.Copy();
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        _main.SaveSettings();
        foreach (var b in BrushList) if (b.IsSelected) b.Refresh();
        Refresh();
    }

    /// <summary>A brush of the list dropped on strokes: each takes its own copy (size, angle, roundness, opacity, taper); one Ctrl+Z.</summary>
    public void GiveBrushTo(IReadOnlyList<Segment> targets, BrushTip tip)
    {
        if (targets.Count == 0) return;
        Checkpoint();
        foreach (var s in targets) s.Brush = tip.Copy();
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        Refresh();
    }

    /// <summary>Right click on a brush › Delete (asked first: it cannot be undone). Its strokes keep their brush.</summary>
    [RelayCommand]
    private void DeleteBrush(BrushItem? b)
    {
        var list = _main.Settings.Brushes;
        if (b?.IsGroup == true) { DeleteBrushGroup(b); return; }
        if (b == null || list.Count <= 1 || b.Index < 0 || b.Index >= list.Count) return;
        if (!Dialogs.Confirm(Loc.F("Brushes.DeleteAsk", b.Tip.Name))) return;
        list.RemoveAt(b.Index);
        var i = _main.Settings.BrushIndex;
        // the brush in use deleted: the next one (the one now in its place) is taken
        _main.Settings.BrushIndex = Math.Clamp(i > b.Index ? i - 1 : i, 0, list.Count - 1);
        if (_forked == b.Tip) _forked = null;
        _main.SaveSettings();
        LoadBrushes();
        Redraw?.Invoke();
    }
}
