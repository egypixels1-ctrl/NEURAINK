using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// The Shape tools of Illustrator (Rectangle M, Rounded Rectangle, Ellipse L, Polygon, Star): dragged on the artboard — Shift
/// keeps them in proportion, Alt draws from the centre, ↑ ↓ change the sides / points / corners while dragging — or clicked
/// for a window with exact sizes. With the Pen's tools (letter body, dots, ornament / frame) a shape is a region like a closed
/// pen path; with the Brush's tools it is ink of the letter (a filled shape, edited with the Curvature tool like a stroke).
/// </summary>
public sealed partial class AnnotateViewModel
{
    public bool IsShapeMode => EditMode == "shape";

    /// <summary>The Shape tool shown in the tool bar (the last one picked, like Illustrator).</summary>
    public string ShapeTool
    {
        get => ShapeBuilder.All.Contains(_main.Settings.ShapeTool) ? _main.Settings.ShapeTool : ShapeBuilder.Rectangle;
        set { _main.Settings.ShapeTool = value; OnPropertyChanged(); _main.SaveSettings(); }
    }

    /// <summary>Sides of the Polygon, points of the Star, how deep the Star's dips go (inner / outer radius), the corners of the
    /// Rounded Rectangle (pixels): changed by ↑ ↓ (← → for the corners) while dragging, or in the window of a click.</summary>
    public int PolygonSides { get; set; } = 6;
    public int StarPoints { get; set; } = 5;
    public double StarInner { get; set; } = 0.5;
    public double CornerRadius { get; set; } = 24;
    /// <summary>The sizes of the last shape made by a click (the window shows them again).</summary>
    public double LastShapeW { get; set; } = 200;
    public double LastShapeH { get; set; } = 200;

    [RelayCommand]
    public void UseShape(string? kind)
    {
        if (kind != null && ShapeBuilder.All.Contains(kind)) ShapeTool = kind;
        EditMode = "shape";
        NotifyModeButtons();
        OnPropertyChanged(nameof(IsShapeMode));
        Redraw?.Invoke();
    }

    /// <summary>
    /// The curves of a shape dragged from <paramref name="from"/> to <paramref name="to"/>. Rectangles and ellipses go corner to
    /// corner (Shift: square / circle; Alt: from the centre); polygons and stars grow from the centre and turn with the mouse
    /// (Shift: upright). <paramref name="innerFixed"/>: the star's outer radius held while Ctrl changes the inner one.
    /// </summary>
    public List<double[]> ShapeFit(string kind, Point from, Point to, bool shift, bool alt, double? innerFixed = null)
    {
        if (kind is ShapeBuilder.Polygon or ShapeBuilder.Star)
        {
            var d = to - from;
            double r = Math.Max(0.5, d.Length), turn = shift || d.Length < 1e-6 ? 0 : Math.Atan2(d.Y, d.X) + Math.PI / 2;
            if (kind == ShapeBuilder.Polygon) return ShapeBuilder.RegularPolygon(from.X, from.Y, r, PolygonSides, turn);
            if (innerFixed is { } outer)
            {
                StarInner = Math.Clamp(r / Math.Max(1, outer), 0.02, 1);
                r = outer;
            }
            return ShapeBuilder.StarShape(from.X, from.Y, r, r * StarInner, StarPoints, turn);
        }
        double dx = to.X - from.X, dy = to.Y - from.Y;
        if (shift) { double m = Math.Max(Math.Abs(dx), Math.Abs(dy)); dx = m * (dx < 0 ? -1 : 1); dy = m * (dy < 0 ? -1 : 1); }
        double x = alt ? from.X - Math.Abs(dx) : Math.Min(from.X, from.X + dx);
        double y = alt ? from.Y - Math.Abs(dy) : Math.Min(from.Y, from.Y + dy);
        double w = Math.Max(0.5, Math.Abs(dx) * (alt ? 2 : 1)), h = Math.Max(0.5, Math.Abs(dy) * (alt ? 2 : 1));
        return kind switch
        {
            ShapeBuilder.Ellipse => ShapeBuilder.EllipseIn(x, y, w, h),
            ShapeBuilder.Rounded => ShapeBuilder.RoundedRect(x, y, w, h, CornerRadius),
            _ => ShapeBuilder.Rect(x, y, w, h),
        };
    }

    /// <summary>The curves of a shape made by a click (the window's sizes): rectangles and ellipses from the point, polygons and
    /// stars around it.</summary>
    public List<double[]> ShapeAt(string kind, Point p, double w, double h)
    {
        bool round = kind is ShapeBuilder.Polygon or ShapeBuilder.Star;
        LastShapeW = round ? 2 * w : w;
        LastShapeH = round ? 2 * w : h;
        return kind switch
        {
            ShapeBuilder.Polygon => ShapeBuilder.RegularPolygon(p.X, p.Y, w, PolygonSides),
            ShapeBuilder.Star => ShapeBuilder.StarShape(p.X, p.Y, w, h, StarPoints),
            ShapeBuilder.Ellipse => ShapeBuilder.EllipseIn(p.X, p.Y, w, h),
            ShapeBuilder.Rounded => ShapeBuilder.RoundedRect(p.X, p.Y, w, h, CornerRadius),
            _ => ShapeBuilder.Rect(p.X, p.Y, w, h),
        };
    }

    /// <summary>↑ ↓ while dragging: more or fewer sides / points, larger or smaller corners; ← → corners square / fully round.</summary>
    public void ShapeKey(string kind, int step, bool extreme)
    {
        switch (kind)
        {
            case ShapeBuilder.Polygon: PolygonSides = Math.Clamp(PolygonSides + step, 3, 1000); break;
            case ShapeBuilder.Star: StarPoints = Math.Clamp(StarPoints + step, 3, 1000); break;
            case ShapeBuilder.Rounded: CornerRadius = extreme ? (step > 0 ? 100000 : 0) : Math.Max(0, CornerRadius + step * 2); break;
        }
    }

    /// <summary>A shape made: a region (the Pen's tools) or ink of the active letter (the Brush's tools).</summary>
    public void AddShape(string kind, List<double[]> fit)
    {
        if (Item == null || fit.Count < 2) return;
        if (IsPenTool && Tool is "letter" or "dots" or "exclude")
        {
            // like a closed pen path: anchors with the handles of the curves around them
            Drawing.Clear();
            int n = fit.Count;
            for (int k = 0; k < n; k++)
            {
                var c = fit[k];
                var prev = fit[(k - 1 + n) % n];
                var a = new Point(c[0], c[1]);
                Point? outH = new Point(c[2], c[3]), inH = new Point(prev[4], prev[5]);
                Drawing.Add(new PenNode { A = a, Out = (outH.Value - a).Length < 1e-6 ? null : outH, In = (inH.Value - a).Length < 1e-6 ? null : inH });
            }
            CloseShape();
            return;
        }
        Checkpoint();
        var made = NewStroke();
        if (made == null) { Redraw?.Invoke(); return; }
        made.Shape = kind;
        // Knowledge Studio: a shape takes the colours of the Control bar when they are not the default (black, no stroke)
        if (!IsDesign && (_fillHex != "#000000" || _strokeHex != None)) ApplyCurrentColors(made);
        made.Fit = fit.Select(c => c.Select(v => Math.Round(v, 2)).ToArray()).ToList();
        made.Fidelity = Fidelity;
        made.Built = true;
        made.Stroke = StrokeGeometry.SampleFit(made.Fit).Select(q => new[] { Math.Round(q[0], 2), Math.Round(q[1], 2), 0, 0 }).ToList();
        made.Layer = CurrentLayerId;
        Ann.Segments.Add(made);
        Refresh();
    }
}
