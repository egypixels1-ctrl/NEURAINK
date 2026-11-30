using System.Windows;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// Tarteesh (الترتيش): the pointed end of a letter, made by the brush. While drawing, Ctrl + wheel sets how long the point is,
/// and with Ctrl held the mouse drags the end of the stroke (it follows smoothly, the point kept). A brush can taper every
/// stroke by itself (Brush Options). With the Curvature tool, the point of a picked stroke has its own handles: the end
/// (drag it), where the cut starts (a diamond), and the two handles of the cut curve; Alt + click on the diamond turns the
/// kept edge over.
/// </summary>
public sealed partial class AnnotateViewModel
{
    // ------------------------------------------------------------------ while drawing
    private double _liveTaper;
    private Point? _grabFrom;
    private Vector _grabOff, _grabOff0;
    private int? _liveSide;

    /// <summary>The stroke being drawn has a point, or its end is being dragged: it is drawn whole at every move.</summary>
    public bool LiveTapered => CurrentStroke.Count > 0 && (_liveTaper > 0 || _grabFrom != null);

    /// <summary>The end is being dragged (Ctrl held while drawing): the mouse no longer adds to the stroke.</summary>
    public bool IsGrabbingTip => _grabFrom != null;

    public double LiveTaperLength => _liveTaper;

    private void ResetLiveTaper()
    {
        _liveTaper = Tip.AutoTaper ? Math.Max(0, Tip.TaperLength) : 0;
        _grabFrom = null;
        _grabOff = _grabOff0 = default;
        _liveSide = null;
    }

    private double CurrentLength()
    {
        double len = 0;
        for (int i = 1; i < CurrentStroke.Count; i++)
            len += Math.Sqrt(Math.Pow(CurrentStroke[i][0] - CurrentStroke[i - 1][0], 2) + Math.Pow(CurrentStroke[i][1] - CurrentStroke[i - 1][1], 2));
        return len;
    }

    /// <summary>Ctrl + wheel while drawing: a longer (+1) or shorter (−1) point. Returns the new length.</summary>
    public double AdjustLiveTaper(int dir)
    {
        if (CurrentStroke.Count < 2) return _liveTaper;
        double tot = Math.Max(1, CurrentLength()), step = Math.Max(4, tot * 0.04);
        _liveTaper = Math.Clamp(Math.Min(_liveTaper, tot) + dir * step, 0, tot);
        LiveStroke?.Invoke();
        return _liveTaper;
    }

    /// <summary>Ctrl held while drawing: the end of the stroke follows the mouse (the stroke itself stops growing).</summary>
    public void GrabTip(Point p)
    {
        if (CurrentStroke.Count < 2) return;
        if (_grabFrom == null)
        {
            _grabFrom = p;
            _grabOff0 = _grabOff;
            _liveSide ??= TaperShape.AutoSide(LiveSpine(), Math.Max(_liveTaper, 40));   // the kept edge does not turn over while dragging
        }
        _grabOff = _grabOff0 + (p - _grabFrom.Value);
        LiveStroke?.Invoke();
    }

    /// <summary>The stroke being drawn, lightly smoothed (and dragged by its end): what the live picture shows.</summary>
    private List<double[]> LiveSpine()
    {
        var pts = StrokeGeometry.Smooth(CurrentStroke, 2);
        if (_grabOff.Length > 0.01)
        {
            double tot = StrokeFit.Arc(pts) is { Length: > 0 } s ? s[^1] : 0;
            pts = TaperShape.WarpPoints(pts, _grabOff.X, _grabOff.Y, TaperShape.WarpReach(tot, _liveTaper, _grabOff.Length));
        }
        return pts;
    }

    /// <summary>The whole stroke being drawn with its point (rebuilt at every move while the point shows).</summary>
    public Geometry LiveTaperGeometry()
    {
        var spine = LiveSpine();
        if (_liveTaper < 2 || spine.Count < 8) return StrokeGeometry.Build(spine, Tip, 0);
        var t = new Taper
        {
            Length = _liveTaper, Fill = Tip.TaperFill, Bend = Tip.TaperBend,
            Side = _liveSide ?? TaperShape.AutoSide(spine, _liveTaper),
        };
        return StrokeGeometry.BuildTapered(spine, Tip, t);
    }

    /// <summary>At the end of a stroke: its point and the drag of its end, written into the fitted stroke.</summary>
    private void ApplyLiveTaper(Segment made, List<double[]> raw)
    {
        if (made.Fit is not { Count: > 0 } fit) return;
        if (_grabOff.Length > 0.01)
        {
            double tot = StrokeFit.Arc(StrokeGeometry.SampleFit(fit)) is { Length: > 0 } s ? s[^1] : 0;
            made.Fit = TaperShape.Warp(fit, _grabOff.X, _grabOff.Y, TaperShape.WarpReach(tot, _liveTaper, _grabOff.Length));
            made.Raw = raw;   // the hand as it moved; the stroke is where its end was dragged
            made.Stroke = StrokeGeometry.SampleFit(made.Fit).Select(q => new[] { Math.Round(q[0], 2), Math.Round(q[1], 2), Math.Round(q[2], 3), 0 }).ToList();
        }
        if (_liveTaper >= 2)
        {
            var spine = StrokeGeometry.SampleFit(made.Fit);
            made.Taper = new Taper
            {
                Length = Math.Round(_liveTaper, 1), Fill = Tip.TaperFill, Bend = Tip.TaperBend,
                Side = _liveSide ?? TaperShape.AutoSide(spine, _liveTaper),
            };
        }
    }

    private bool _lowZoomShown;

    /// <summary>Drawing below 50 % zoom: the hand moves over few screen pixels and the stroke loses detail — said once.</summary>
    public void LowZoomHint()
    {
        if (_lowZoomShown) return;
        _lowZoomShown = true;
        ShowToast(Loc.T("Brush.LowZoom"));
    }

    // ------------------------------------------------------------------ the point of a picked stroke (Curvature tool)
    /// <summary>The handles of the point of the picked stroke: D where the cut starts, H1 / H2 the cut's handles, P its end
    /// point (on the cut), T the end of the stroke (dragged to move it).</summary>
    public sealed record TaperHandles(Point D, Point? H1, Point? H2, Point? P, Point T, TaperShape.Result? Shape);

    public TaperHandles? TaperHandlesOf(Segment? s)
    {
        if (s == null || s.Filled || s.Fit is not { Count: > 0 } fit || s.Brush is not { } b) return null;
        var spine = StrokeGeometry.SampleFit(fit);
        if (spine.Count < 8) return null;
        int side = s.Taper?.Side ?? _editSide ?? TaperShape.AutoSide(spine, Taper.DefaultLength);
        var tip = TaperShape.TipOf(spine, b.Size, b.Angle, b.Roundness, side);
        var shape = s.Taper is { Length: >= 2 } t ? TaperShape.Build(spine, b.Size, b.Angle, b.Roundness, t) : null;
        if (shape == null)
        {
            // no point yet: the diamond waits at the end, on the other edge — drag it along the stroke to make one
            var other = TaperShape.TipOf(spine, b.Size, b.Angle, b.Roundness, -side);
            return new TaperHandles(new Point(other.X, other.Y), null, null, null, new Point(tip.X, tip.Y), null);
        }
        var c = shape.Curve;
        return new TaperHandles(new Point(c[0].X, c[0].Y), new Point(c[1].X, c[1].Y), new Point(c[2].X, c[2].Y), new Point(c[3].X, c[3].Y),
            new Point(tip.X, tip.Y), shape);
    }

    /// <summary>What a click lands on among the point's handles (T, H1, H2, D), or null.</summary>
    public string? HitTaper(Point p, double r)
    {
        if (TaperHandlesOf(SelectedStroke) is not { } h) return null;
        bool Near(Point? q) => q is { } v && (v - p).Length <= r;
        if (Near(h.T)) return "T";
        if (Near(h.H1)) return "H1";
        if (Near(h.H2)) return "H2";
        if (Near(h.D)) return "D";
        return null;
    }

    private int? _editSide;
    private List<double[]>? _tipBase;
    private Vector _tipOff;

    /// <summary>A handle of the point taken in hand.</summary>
    public void BeginTaperEdit(string part)
    {
        if (SelectedStroke is not { Fit: { Count: > 0 } fit } s) return;
        Checkpoint();
        var spine = StrokeGeometry.SampleFit(fit);
        _editSide = s.Taper?.Side ?? TaperShape.AutoSide(spine, Taper.DefaultLength);
        if (part == "T") { _tipBase = fit.Select(x => (double[])x.Clone()).ToList(); _tipOff = default; }
        if (part == "D" && s.Taper == null)
            s.Taper = new Taper { Length = 0, Fill = s.Brush?.TaperFill ?? Taper.DefaultFill, Bend = s.Brush?.TaperBend ?? Taper.DefaultBend, Side = _editSide.Value };
    }

    /// <summary>The handle follows the mouse.</summary>
    public void MoveTaper(string part, Point p)
    {
        if (SelectedStroke is not { Fit: { Count: > 0 } fit, Brush: { } b } s) return;
        var spine = StrokeGeometry.SampleFit(fit);
        switch (part)
        {
            case "D" when s.Taper != null:
            {
                var arc = StrokeFit.Arc(spine);
                int best = 0; double bd = double.MaxValue;
                for (int i = 0; i < spine.Count; i++)
                {
                    double d = (spine[i][0] - p.X) * (spine[i][0] - p.X) + (spine[i][1] - p.Y) * (spine[i][1] - p.Y);
                    if (d < bd) { bd = d; best = i; }
                }
                s.Taper.Length = Math.Round(Math.Max(0, arc[^1] - arc[best]), 1);
                break;
            }
            case "H1" or "H2" when s.Taper != null && TaperShape.Build(spine, b.Size, b.Angle, b.Roundness, s.Taper) is { } sh:
            {
                var c = sh.Curve;
                if (part == "H1")
                {
                    double v = ((p.X - c[0].X) * sh.T0.X + (p.Y - c[0].Y) * sh.T0.Y) / sh.ChordLength;
                    s.Taper.Fill = Math.Round(Math.Clamp(v, 0.05, 0.9), 3);
                }
                else
                {
                    double vx = c[3].X - p.X, vy = c[3].Y - p.Y;
                    double angV = Math.Atan2(sh.Chord.X * vy - sh.Chord.Y * vx, sh.Chord.X * vx + sh.Chord.Y * vy);
                    double angR = Math.Atan2(sh.Chord.X * sh.Mirror.Y - sh.Chord.Y * sh.Mirror.X, sh.Chord.X * sh.Mirror.X + sh.Chord.Y * sh.Mirror.Y);
                    s.Taper.Bend = Math.Abs(angR) > 1e-3 ? Math.Round(Math.Clamp(angV / angR, 0, 1.2), 3) : 0;
                }
                break;
            }
            case "T" when _tipBase != null:
            {
                // the end lands exactly under the mouse; the curves near it follow smoothly (smart smoothing)
                int side = _editSide ?? 1;
                double tot = StrokeFit.Arc(StrokeGeometry.SampleFit(_tipBase)) is { Length: > 0 } a ? a[^1] : 0;
                double len = s.Taper?.Length ?? 0;
                var tip0 = TaperShape.TipOf(StrokeGeometry.SampleFit(_tipBase), b.Size, b.Angle, b.Roundness, side);
                var off = new Vector(p.X - tip0.X, p.Y - tip0.Y);
                List<double[]> moved = _tipBase;
                for (int k = 0; k < 3; k++)
                {
                    moved = TaperShape.Warp(_tipBase, off.X, off.Y, TaperShape.WarpReach(tot, len, off.Length));
                    var tip = TaperShape.TipOf(StrokeGeometry.SampleFit(moved), b.Size, b.Angle, b.Roundness, side);
                    off += new Vector(p.X - tip.X, p.Y - tip.Y);
                }
                fit.Clear();
                fit.AddRange(moved);
                _tipOff = off;
                break;
            }
        }
        Redraw?.Invoke();
    }

    /// <summary>The handle let go: a point shorter than 2 pixels goes; a dragged end becomes the stroke's points.</summary>
    public void EndTaperEdit(string part)
    {
        _editSide = null;
        if (SelectedStroke is not { } s) return;
        if (s.Taper is { Length: < 2 }) s.Taper = null;
        if (part == "T" && _tipBase != null)
        {
            _tipBase = null;
            if (_tipOff.Length > 0.01) { EndFitEdit(); return; }
        }
        Refresh();
    }

    /// <summary>Alt + click on the diamond: the other edge is kept (the cut comes from the other side).</summary>
    public void FlipTaperSide()
    {
        if (SelectedStroke is not { Taper: { } t }) return;
        Checkpoint();
        t.Side = -t.Side;
        Refresh();
    }
}
