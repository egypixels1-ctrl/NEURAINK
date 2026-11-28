using System.Text.Json.Serialization;

namespace Neuraink.Core;

/// <summary>
/// Tarteesh (الترتيش): the pointed end calligraphers give a letter. Today they draw the letter, turn it to an outline in
/// Illustrator and cut its end away with the pen tool. Here the brush does it: one edge of the stroke (the kept edge) stays
/// exactly as drawn, and the other edge is replaced, over the last <see cref="Length"/> pixels, by one smooth curve — leaving
/// that edge as a tangent (no corner), bending one way only, and meeting the kept edge in a sharp point at the end.
/// The stroke stays a live brush stroke: length and shape can be changed at any time, and the model learns them as data.
/// </summary>
public sealed class Taper
{
    /// <summary>How far from the end the cut starts, in picture pixels along the stroke.</summary>
    [JsonPropertyName("len")] public double Length { get; set; }
    /// <summary>How full the cut curve is: its handles as a part of the cut's chord (0.05 … 0.9).</summary>
    [JsonPropertyName("fill")] public double Fill { get; set; } = DefaultFill;
    /// <summary>How the cut comes into the point: 0 straight along the chord … 1 a symmetrical arc (… 1.2).</summary>
    [JsonPropertyName("bend")] public double Bend { get; set; } = DefaultBend;
    /// <summary>The kept edge: +1 the left side of the path (as drawn), -1 the right side.</summary>
    [JsonPropertyName("side")] public int Side { get; set; } = 1;

    public const double DefaultFill = 0.38, DefaultBend = 0.6, DefaultLength = 150;

    public Taper Copy() => new() { Length = Length, Fill = Fill, Bend = Bend, Side = Side };
}

/// <summary>The shape of a tapered end, worked out from the stroke's path and its nib (pure geometry, no drawing).</summary>
public static class TaperShape
{
    public sealed class Result
    {
        /// <summary>Index of the path point where the cut starts (the stroke is swept by its nib up to here).</summary>
        public int J { get; init; }
        /// <summary>The kept edge from J to the end, then the point of the letter.</summary>
        public List<(double X, double Y)> Kept { get; init; } = [];
        /// <summary>The cut: from the other edge at J to the point (97 points).</summary>
        public List<(double X, double Y)> Cut { get; init; } = [];
        /// <summary>The cut as one Bézier curve: start, its handle, the point's handle, the point.</summary>
        public (double X, double Y)[] Curve { get; init; } = [];
        /// <summary>The other edge, as it would be without the cut (shown dashed while editing).</summary>
        public List<(double X, double Y)> Removed { get; init; } = [];
        public (double X, double Y) T0 { get; init; }
        public (double X, double Y) Chord { get; init; }
        public (double X, double Y) Mirror { get; init; }
        public double ChordLength { get; init; }
        public int Side { get; init; }
        public double Length { get; init; }
        public double Total { get; init; }
    }

    /// <summary>The farthest point of the nib ellipse along the direction (nx, ny), relative to its centre.</summary>
    public static (double X, double Y) Support(double nx, double ny, double size, double angleDeg, double roundness, double scale = 1)
    {
        double a = angleDeg * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        double A = size * scale / 2, B = size * scale * Math.Clamp(roundness, 0.02, 1) / 2;
        double lnx = nx * cos - ny * sin, lny = nx * sin + ny * cos;
        double ux = A * lnx, uy = B * lny, len = Math.Sqrt(ux * ux + uy * uy);
        if (len < 1e-9) return (0, 0);
        double lx = A * ux / len, ly = B * uy / len;
        return (lx * cos + ly * sin, -lx * sin + ly * cos);
    }

    private static double Scale(double[] p) => p.Length > 2 && p[2] > 0 ? Math.Clamp(p[2] * 2, 0.25, 2) : 1;

    /// <summary>Left normal of the path at i (y down: the side to the left of the drawing direction on screen).</summary>
    private static (double X, double Y) Normal(IReadOnlyList<double[]> P, int i)
    {
        int n = P.Count, a = Math.Max(0, i - 2), b = Math.Min(n - 1, i + 2);
        double tx = P[b][0] - P[a][0], ty = P[b][1] - P[a][1], l = Math.Sqrt(tx * tx + ty * ty);
        if (l < 1e-12) return (0, -1);
        return (ty / l, -tx / l);
    }

    /// <summary>The kept edge chosen by itself: the inner side of the end's curve (toward its centre), like a cut from below.</summary>
    public static int AutoSide(IReadOnlyList<double[]> P, double length)
    {
        int n = P.Count;
        if (n < 5) return 1;
        var s = StrokeFit.Arc(P);
        double tot = s[^1], from = tot - Math.Max(length, 40);
        double step = tot / Math.Max(1, n - 1);
        int g = Math.Max(2, (int)Math.Round(6 / Math.Max(0.1, step)));
        double sum = 0;
        for (int i = g; i < n - g; i++)
        {
            if (s[i] < from) continue;
            double kx = P[i + g][0] - 2 * P[i][0] + P[i - g][0], ky = P[i + g][1] - 2 * P[i][1] + P[i - g][1];
            var nn = Normal(P, i);
            sum += nn.X * kx + nn.Y * ky;
        }
        return sum >= 0 ? 1 : -1;
    }

    /// <summary>The tapered end of a stroke whose path is <paramref name="P"/> (x, y, pressure, about 1–2 px apart); null if none.</summary>
    public static Result? Build(IReadOnlyList<double[]> P, double size, double angle, double roundness, Taper t)
    {
        int n = P.Count;
        if (n < 8 || t.Length < 2) return null;
        var s = StrokeFit.Arc(P);
        double tot = s[^1];
        if (tot < 4) return null;
        double L = Math.Min(t.Length, tot * 0.98);
        int j = 0;
        while (j < n - 1 && s[j] < tot - L) j++;
        j = Math.Clamp(j, 1, n - 4);
        int side = t.Side >= 0 ? 1 : -1;

        int from = Math.Max(0, j - 4);
        var K = new (double X, double Y)[n];
        var F = new (double X, double Y)[n];
        for (int i = from; i < n; i++)
        {
            var nn = Normal(P, i);
            var sp = Support(nn.X, nn.Y, size, angle, roundness, Scale(P[i]));
            K[i] = (P[i][0] + side * sp.X, P[i][1] + side * sp.Y);
            F[i] = (P[i][0] - side * sp.X, P[i][1] - side * sp.Y);
        }
        int Q(int k) => Math.Clamp(k, from, n - 1);
        var P0 = F[j];
        var T0 = Unit(F[Q(j + 4)].X - F[Q(j - 4)].X, F[Q(j + 4)].Y - F[Q(j - 4)].Y);
        var P3 = K[n - 1];
        double ch = Math.Sqrt((P3.X - P0.X) * (P3.X - P0.X) + (P3.Y - P0.Y) * (P3.Y - P0.Y));
        if (ch < 1e-6) ch = 1;
        var C = ((P3.X - P0.X) / ch, (P3.Y - P0.Y) / ch);
        double dt = T0.X * C.Item1 + T0.Y * C.Item2;
        var R = (2 * dt * C.Item1 - T0.X, 2 * dt * C.Item2 - T0.Y);

        // the cut never leaves the stroke: if it would cross the kept edge (or bulge past the other one), it bends less
        // how far the cut strays out of the stroke (0: inside), measured across the nib between the two edges
        double Stray(List<(double X, double Y)> pts)
        {
            double worst = 0;
            for (int k = 2; k < pts.Count - 3; k++)
            {
                var p = pts[k];
                int b = j; double bd = double.MaxValue;
                for (int i = j; i < n; i++)
                {
                    double d = (P[i][0] - p.X) * (P[i][0] - p.X) + (P[i][1] - p.Y) * (P[i][1] - p.Y);
                    if (d < bd) { bd = d; b = i; }
                }
                double kx = F[b].X - K[b].X, ky = F[b].Y - K[b].Y, kk = kx * kx + ky * ky;
                if (kk < 1e-9) continue;
                double tt = ((p.X - K[b].X) * kx + (p.Y - K[b].Y) * ky) / kk;
                worst = Math.Max(worst, Math.Max(-0.01 - tt, tt - 1.03));
            }
            return worst;
        }
        // the cut never leaves the stroke: if it would cross the kept edge (or bulge past the other one), it bends less and
        // its fullness goes back toward the usual one
        double hb = t.Bend, ha = Math.Clamp(t.Fill, 0.02, 1.2);
        (double X, double Y)[] curve = [];
        var cut = new List<(double X, double Y)>();
        double bestStray = double.MaxValue;
        for (int it = 0; it < 20; it++)
        {
            var D = Unit(C.Item1 + hb * (R.Item1 - C.Item1), C.Item2 + hb * (R.Item2 - C.Item2));
            var P1 = (P0.X + ha * ch * T0.X, P0.Y + ha * ch * T0.Y);
            var P2 = (P3.X - ha * ch * D.X, P3.Y - ha * ch * D.Y);
            (double X, double Y)[] cv = [P0, P1, P2, P3];
            var pts = new List<(double X, double Y)>(97);
            for (int k = 0; k <= 96; k++) pts.Add(Bez(cv, k / 96.0));
            double e = Stray(pts);
            if (e < bestStray) { bestStray = e; curve = cv; cut = pts; }
            if (e <= 0) break;
            hb = hb > 0.05 ? hb * 0.7 : 0;
            ha += (Taper.DefaultFill - ha) * 0.3;
        }
        var kept = new List<(double X, double Y)>(n - j);
        var removed = new List<(double X, double Y)>(n - j);
        for (int i = j; i < n; i++) { kept.Add(K[i]); removed.Add(F[i]); }
        return new Result
        {
            J = j, Kept = kept, Cut = cut, Curve = curve, Removed = removed, T0 = T0, Chord = C, Mirror = R, ChordLength = ch,
            Side = side, Length = L, Total = tot,
        };
    }

    /// <summary>
    /// The end of a stroke dragged by its point (smart smoothing): the curves near the end follow, smoothly (smoothstep over
    /// <paramref name="reach"/> pixels), and the end itself moves by exactly (dx, dy) without turning.
    /// </summary>
    public static List<double[]> Warp(IReadOnlyList<double[]> fit, double dx, double dy, double reach)
    {
        // arc length at each curve's ends and at its Greville points (t = 1/3, 2/3), where its handles are moved
        var res = new List<double[]>(fit.Count);
        var at = new List<double[]>();
        double acc = 0;
        foreach (var c in fit)
        {
            double s0 = acc, len13 = 0, len23 = 0, prevX = c[0], prevY = c[1], cum = 0;
            for (int k = 1; k <= 24; k++)
            {
                double t = k / 24.0, m = 1 - t;
                double x = m * m * m * c[0] + 3 * m * m * t * c[2] + 3 * m * t * t * c[4] + t * t * t * c[6];
                double y = m * m * m * c[1] + 3 * m * m * t * c[3] + 3 * m * t * t * c[5] + t * t * t * c[7];
                cum += Math.Sqrt((x - prevX) * (x - prevX) + (y - prevY) * (y - prevY));
                prevX = x; prevY = y;
                if (k == 8) len13 = cum;
                if (k == 16) len23 = cum;
            }
            at.Add([s0, s0 + len13, s0 + len23, s0 + cum]);
            acc += cum;
        }
        double tot = acc, D = Math.Clamp(reach, 1, Math.Max(1, tot));
        double W(double s)
        {
            double x = (s - (tot - D)) / D;
            return x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);
        }
        for (int i = 0; i < fit.Count; i++)
        {
            var c = (double[])fit[i].Clone();
            var a = at[i];
            for (int k = 0; k < 4; k++) { double w = W(a[k]); c[2 * k] += w * dx; c[2 * k + 1] += w * dy; }
            res.Add(c);
        }
        return res;
    }

    /// <summary>Points dragged the same way as <see cref="Warp"/> (the stroke being drawn).</summary>
    public static List<double[]> WarpPoints(IReadOnlyList<double[]> P, double dx, double dy, double reach)
    {
        var s = StrokeFit.Arc(P);
        double tot = s.Length > 0 ? s[^1] : 0, D = Math.Clamp(reach, 1, Math.Max(1, tot));
        var res = new List<double[]>(P.Count);
        for (int i = 0; i < P.Count; i++)
        {
            double x = (s[i] - (tot - D)) / D, w = x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);
            var q = (double[])P[i].Clone();
            q[0] += w * dx; q[1] += w * dy;
            res.Add(q);
        }
        return res;
    }

    /// <summary>How far back along the stroke the end drags: longer for a longer cut or a bigger move.</summary>
    public static double WarpReach(double total, double taperLength, double moved) =>
        Math.Min(total, Math.Max(Math.Max(90, taperLength * 1.4), moved * 5));

    /// <summary>The point of the letter (the kept edge at the very end) for a path and nib.</summary>
    public static (double X, double Y) TipOf(IReadOnlyList<double[]> P, double size, double angle, double roundness, int side)
    {
        int n = P.Count;
        if (n == 0) return (0, 0);
        var nn = Normal(P, n - 1);
        var sp = Support(nn.X, nn.Y, size, angle, roundness, Scale(P[n - 1]));
        int sg = side >= 0 ? 1 : -1;
        return (P[n - 1][0] + sg * sp.X, P[n - 1][1] + sg * sp.Y);
    }

    private static (double X, double Y) Bez((double X, double Y)[] c, double t)
    {
        double m = 1 - t, a = m * m * m, b = 3 * m * m * t, d = 3 * m * t * t, e = t * t * t;
        return (a * c[0].X + b * c[1].X + d * c[2].X + e * c[3].X, a * c[0].Y + b * c[1].Y + d * c[2].Y + e * c[3].Y);
    }

    private static (double X, double Y) Unit(double x, double y)
    {
        double l = Math.Sqrt(x * x + y * y);
        return l < 1e-12 ? (1, 0) : (x / l, y / l);
    }
}
