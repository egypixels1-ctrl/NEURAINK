using System.Windows;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.Core;
using CommunityToolkit.Mvvm.Input;

namespace Neuraink.App.ViewModels;

/// <summary>
/// The Eyedropper (I), like Illustrator's: a click on a drawing takes its look (fill, stroke, opacity, the brush, a text's
/// character and paragraph settings — as its options say) and gives it to the drawings picked; nothing picked, its colours
/// become the ones to draw with. Shift+click (or a click on no drawing: a picture, the page) takes the colour seen under it.
/// </summary>
public sealed partial class AnnotateViewModel
{
    public bool IsEyedropperMode => EditMode == "eyedropper";

    [RelayCommand] public void UseEyedropper() => EditMode = "eyedropper";

    public EyedropperOptions EyedropperOptions => _main.Settings.Eyedropper;

    public void SaveEyedropperOptions(EyedropperOptions o)
    {
        _main.Settings.Eyedropper = o;
        _main.SaveSettings();
    }

    /// <summary>The drawings the Eyedropper gives to: the picked ones (and the text being written).</summary>
    private List<Segment> DropTargets()
    {
        var list = new List<Segment>();
        if (EditingText is { } et) list.Add(et);
        foreach (var s in Selection)
            if (!list.Contains(s) && (IsText(s) || s.Brush != null && s.Stroke is { Count: > 0 })) list.Add(s);
        return list;
    }

    /// <summary>The drawing the Eyedropper would take from at a point (null: none; then the colour seen is taken).</summary>
    public Segment? DropSource(Point p, double tol) => HitAny(p, tol);

    private static string DropFillOf(Segment s)
    {
        string? f = s.Fill;
        if (s.TextObj is { } t)
        {
            var first = t.Spans is { Count: > 0 } sp && sp[0].Start == 0 ? sp[0].Style : t.Style;
            f = first.Fill ?? s.Fill;
        }
        return f == None ? None : Norm(f ?? "#000000") ?? "#000000";
    }

    /// <summary>
    /// A click with the Eyedropper on a drawing: what its options take, given to the drawings picked (one step of Ctrl+Z), or
    /// — none picked — its colours (and stroke weight) to draw with. False when nothing was taken.
    /// </summary>
    public bool DropFrom(Segment src)
    {
        var o = EyedropperOptions;
        var targets = DropTargets().Where(t => !ReferenceEquals(t, src)).ToList();
        string fill = DropFillOf(src);
        string stroke = src.StrokeColor is { } sc ? Norm(sc) ?? None : None;
        double? weight = src.StrokeColor != null ? src.StrokeWidth : null;
        var srcText = src.TextObj;
        var srcChars = srcText == null ? null : (srcText.Spans is { Count: > 0 } sp && sp[0].Start == 0 ? sp[0].Style : srcText.Style);
        bool srcBrush = src.TextObj == null && src.Shape == null && src.Brush != null && src.Stroke is { Count: > 0 };

        if (targets.Count == 0)
        {
            // nothing picked: the colours to draw with (like Illustrator)
            if (!o.GiveAppearance) return false;
            _syncingColors = true;
            try
            {
                if (o.FillColor) _fillHex = fill;
                if (o.StrokeColor) _strokeHex = stroke;
                if (o.StrokeWeight && weight is > 0) _strokeWidth = weight.Value;
            }
            finally { _syncingColors = false; }
            NotifyColors();
            OnPropertyChanged(nameof(StrokeWidth));
            SaveColors();
            return true;
        }

        Checkpoint();
        bool any = false;
        foreach (var t in targets)
        {
            if (o.GiveAppearance)
            {
                if (o.Opacity) { t.Opacity = src.Opacity; any = true; }
                if (o.FillColor) { t.Fill = fill == "#000000" ? null : fill; any = true; }
                if (o.StrokeColor)
                {
                    t.StrokeColor = stroke == None ? null : stroke;
                    if (stroke != None && (t.StrokeWidth ?? 0) <= 0) t.StrokeWidth = weight is > 0 ? weight : _strokeWidth > 0 ? _strokeWidth : 1;
                    any = true;
                }
                if (o.StrokeWeight && weight is > 0) { t.StrokeWidth = weight; any = true; }
                // the nib of a brush stroke (its size, angle, roundness …): from one stroke to another
                if (o.Brush && srcBrush && t.TextObj == null && t.Shape == null && t.Brush != null && t.Stroke is { Count: > 0 })
                {
                    t.Brush = src.Brush!.Copy();
                    any = true;
                }
            }
            if (srcChars != null && t.TextObj != null)
            {
                if (o.Character && o.GiveCharacter) { TextRuns.ApplyAll(t.TextObj, st => CopyChars(srcChars, st)); any = true; }
                if (o.Paragraph && o.GiveParagraph) { TextRuns.ApplyAll(t.TextObj, st => { st.Align = srcText!.Style.Align; st.Leading = srcChars.Leading; }); any = true; }
            }
        }
        if (!any) return false;
        // the squares show what was taken
        _syncingColors = true;
        try
        {
            if (o.GiveAppearance && o.FillColor) _fillHex = fill;
            if (o.GiveAppearance && o.StrokeColor) _strokeHex = stroke;
        }
        finally { _syncingColors = false; }
        NotifyColors();
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        NotifyTextStyle();
        Refresh();
        return true;
    }

    /// <summary>A colour seen on the screen (a picture, the page …): the fill, or the stroke when it is in front.</summary>
    public void DropColor(Color c)
    {
        var hex = HexOf(c);
        if (DropTargets().Count > 0) SetColor(hex, _strokeActive);
        else
        {
            if (_strokeActive) _strokeHex = hex; else _fillHex = hex;
            NotifyColors();
            SaveColors();
        }
    }

    /// <summary>The character settings of a text (its paragraph's aside).</summary>
    private static void CopyChars(TextStyle f, TextStyle t)
    {
        t.Font = f.Font; t.Weight = f.Weight; t.Italic = f.Italic; t.Size = f.Size; t.Tracking = f.Tracking; t.Kerning = f.Kerning;
        t.HScale = f.HScale; t.VScale = f.VScale; t.Baseline = f.Baseline; t.Rotation = f.Rotation; t.Underline = f.Underline; t.Strike = f.Strike;
        t.AllCaps = f.AllCaps; t.SmallCaps = f.SmallCaps; t.Superscript = f.Superscript; t.Subscript = f.Subscript; t.Ligatures = f.Ligatures;
        t.Lang = f.Lang; t.Digits = f.Digits;
    }
}
