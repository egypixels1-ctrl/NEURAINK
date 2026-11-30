namespace Neuraink.Core;

/// <summary>
/// The Shape tools of Illustrator (Rectangle, Rounded Rectangle, Ellipse, Polygon, Star) as closed paths: one cubic curve per
/// side (x0, y0, x1, y1, x2, y2, x3, y3, 0, 0 — the format of a stroke's fitted curves), the last ending where the first starts.
/// Straight sides keep their handles on their anchors (corner points), the round parts are exact quarter arcs.
/// </summary>
public static class ShapeBuilder
{
    public const string Rectangle = "rectangle", Rounded = "rounded", Ellipse = "ellipse", Polygon = "polygon", Star = "star";
    public static readonly string[] All = [Rectangle, Rounded, Ellipse, Polygon, Star];

    /// <summary>How far the handles of a quarter arc reach (4/3 · (√2 − 1)).</summary>
    public const double Kappa = 0.5522847498;

    private static double[] Line(double ax, double ay, double bx, double by) => [ax, ay, ax, ay, bx, by, bx, by, 0, 0];

    private static List<double[]> ThroughCorners(IReadOnlyList<(double X, double Y)> pts)
    {
        var fit = new List<double[]>(pts.Count);
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % pts.Count];
            fit.Add(Line(a.X, a.Y, b.X, b.Y));
        }
        return fit;
    }

    public static List<double[]> Rect(double x, double y, double w, double h) =>
        ThroughCorners([(x, y), (x + w, y), (x + w, y + h), (x, y + h)]);

    /// <summary>Corners rounded with radius r (at most half the shorter side; 0: a plain rectangle).</summary>
    public static List<double[]> RoundedRect(double x, double y, double w, double h, double r)
    {
        r = Math.Clamp(r, 0, Math.Min(Math.Abs(w), Math.Abs(h)) / 2);
        if (r < 1e-6) return Rect(x, y, w, h);
        double k = r * Kappa, x1 = x + w, y1 = y + h;
        var fit = new List<double[]>
        {
            Line(x + r, y, x1 - r, y),
            [x1 - r, y, x1 - r + k, y, x1, y + r - k, x1, y + r, 0, 0],
            Line(x1, y + r, x1, y1 - r),
            [x1, y1 - r, x1, y1 - r + k, x1 - r + k, y1, x1 - r, y1, 0, 0],
            Line(x1 - r, y1, x + r, y1),
            [x + r, y1, x + r - k, y1, x, y1 - r + k, x, y1 - r, 0, 0],
            Line(x, y1 - r, x, y + r),
            [x, y + r, x, y + r - k, x + r - k, y, x + r, y, 0, 0],
        };
        return fit;
    }

    public static List<double[]> EllipseIn(double x, double y, double w, double h)
    {
        double rx = w / 2, ry = h / 2, cx = x + rx, cy = y + ry, kx = rx * Kappa, ky = ry * Kappa;
        return
        [
            [cx, cy - ry, cx + kx, cy - ry, cx + rx, cy - ky, cx + rx, cy, 0, 0],
            [cx + rx, cy, cx + rx, cy + ky, cx + kx, cy + ry, cx, cy + ry, 0, 0],
            [cx, cy + ry, cx - kx, cy + ry, cx - rx, cy + ky, cx - rx, cy, 0, 0],
            [cx - rx, cy, cx - rx, cy - ky, cx - kx, cy - ry, cx, cy - ry, 0, 0],
        ];
    }

    /// <summary>A regular polygon around a centre, its first point straight up (like Illustrator); 3 … 1000 sides.</summary>
    public static List<double[]> RegularPolygon(double cx, double cy, double r, int sides, double turn = 0)
    {
        sides = Math.Clamp(sides, 3, 1000);
        var pts = new List<(double, double)>(sides);
        for (int i = 0; i < sides; i++)
        {
            double a = -Math.PI / 2 + turn + i * 2 * Math.PI / sides;
            pts.Add((cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
        }
        return ThroughCorners(pts);
    }

    /// <summary>A star: its points on the outer radius, the dips between them on the inner one; 3 … 1000 points.</summary>
    public static List<double[]> StarShape(double cx, double cy, double outer, double inner, int points, double turn = 0)
    {
        points = Math.Clamp(points, 3, 1000);
        var pts = new List<(double, double)>(points * 2);
        for (int i = 0; i < points * 2; i++)
        {
            double r = i % 2 == 0 ? outer : inner, a = -Math.PI / 2 + turn + i * Math.PI / points;
            pts.Add((cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
        }
        return ThroughCorners(pts);
    }
}
