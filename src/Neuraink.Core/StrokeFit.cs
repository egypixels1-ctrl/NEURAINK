namespace Neuraink.Core;

/// <summary>
/// The brush stroke fitted when the hand leaves the paper, like the Illustrator Paintbrush — and better at corners:
/// 1. the hand's path is smoothed without shrinking (Taubin), so a smooth curve stays where it was drawn;
/// 2. corners and peaks are found, and only those the smooth curve misses by more than 3 screen pixels are held
///    (a smooth curve is never dented by a corner that is not there);
/// 3. a smoothing cubic B-spline is fitted through the result (knots at the held corners and peaks);
/// 4. that shape is written again with as few Bézier curves as it needs (Schneider, 2.5 screen pixels), so the stroke has
///    few anchors and stays easy to edit, like a stroke drawn in Illustrator.
/// Tuned on real strokes of the user (piece 5151, «محمد») and approved in the lab (27/11/2026).
/// Points are x, y, pressure (more values are ignored); curves are x0, y0, x1, y1, x2, y2, x3, y3, pressure at start, at end.
/// </summary>
public static class StrokeFit
{
    /// <summary>The stroke as Bézier curves. <paramref name="zoom"/>: screen pixels per picture pixel while drawing;
    /// <paramref name="smoothing"/>: 0 (accurate) … 1 (smooth).</summary>
    public static List<double[]> Fit(IReadOnlyList<double[]> raw, double zoom, double smoothing)
    {
        var res = new List<double[]>();
        if (raw.Count < 2) return res;
        zoom = Math.Max(0.05, zoom);
        smoothing = Math.Clamp(smoothing, 0, 1);
        var q = Resample(raw, 1.0);
        if (q.Count < 4) return res;
        var shape = Shape(q, zoom, smoothing);
        // the ends stay exactly where the hand put them
        shape[0] = [q[0][0], q[0][1], q[0][2]];
        shape[^1] = [q[^1][0], q[^1][1], q[^1][2]];
        var S = Resample(shape, 1.0);
        if (S.Count < 2) return res;
        S[^1] = [shape[^1][0], shape[^1][1], shape[^1][2]];

        // corners of the smooth shape: where it really turns (more than 75°); the curves meet there with a sharp point
        int w = Math.Max(4, (int)Math.Round(6 / zoom));
        var cuts = new List<int> { 0 };
        for (int i = w; i < S.Count - w; i++)
        {
            if (Turn(S, i, w) <= 75) continue;
            int best = i; double bg = 0;
            for (int k = i; k < Math.Min(S.Count - w, i + w); k++) { var g = Turn(S, k, w); if (g > bg) { bg = g; best = k; } }
            cuts.Add(best);
            i = best + w - 1;
        }
        cuts.Add(S.Count - 1);

        // pressure along the curves: taken from the hand at the same place along the stroke
        var sq = Arc(q); var ss = Arc(S);
        double totQ = sq[^1], totS = Math.Max(1e-9, ss[^1]);
        double PressureAt(double sAlong)
        {
            double target = sAlong / totS * totQ;
            int lo = 0, hi = q.Count - 1;
            while (lo < hi) { int mid = (lo + hi) / 2; if (sq[mid] < target) lo = mid + 1; else hi = mid; }
            return q[lo][2];
        }

        double tol = 2.5 / zoom;
        for (int c = 0; c + 1 < cuts.Count; c++)
        {
            int a = cuts[c], b = cuts[c + 1];
            if (b - a < 1) continue;
            var P = S.GetRange(a, b - a + 1);
            int n = P.Count;
            var t1 = Unit(P[Math.Min(3, n - 1)][0] - P[0][0], P[Math.Min(3, n - 1)][1] - P[0][1]);
            var t2 = Unit(P[Math.Max(0, n - 4)][0] - P[n - 1][0], P[Math.Max(0, n - 4)][1] - P[n - 1][1]);
            var curves = new List<double[][]>();
            Schneider(P, t1, t2, tol, curves, 0);
            // the arc length where each curve starts and ends (for the pressure)
            double s0 = ss[a];
            foreach (var cv in curves)
            {
                double len = Dist(cv[0], cv[3]);
                res.Add([cv[0][0], cv[0][1], cv[1][0], cv[1][1], cv[2][0], cv[2][1], cv[3][0], cv[3][1],
                         Math.Round(PressureAt(s0), 3), Math.Round(PressureAt(Math.Min(totS, s0 + len)), 3)]);
                s0 += len;
            }
        }
        return res;
    }

    // ------------------------------------------------------------------ 1–3: the smooth shape, corners kept
    private static List<double[]> Shape(List<double[]> q, double z, double s)
    {
        int w = Math.Max(5, (int)Math.Round(10 / z));
        var calm = Taubin(q, (int)Math.Round(10 + 30 * s), null);
        var (cs, pk) = Features(calm, w, 75, 35);
        double spacing = 90 / z * (1 + 0.6 * s), tol = 6 / z, miss = 3 / z;

        List<double[]> Run(List<int> corners, List<int> peaks)
        {
            var fixedIdx = new HashSet<int>(corners); fixedIdx.UnionWith(peaks);
            var qn = Taubin(q, (int)Math.Round(4 + 30 * s), fixedIdx);
            var cuts = new List<int> { 0 };
            cuts.AddRange(corners);
            cuts.Add(q.Count - 1);
            var pts = new List<double[]>();
            for (int c = 0; c + 1 < cuts.Count; c++)
            {
                int a = cuts[c], b = cuts[c + 1];
                if (b - a < 2) continue;
                var holds = peaks.Where(p => p > a && p < b).Select(p => p - a).ToList();
                var piece = BSpline(qn.GetRange(a, b - a + 1), spacing, tol, holds);
                pts.AddRange(pts.Count == 0 ? piece : piece.Skip(1));
            }
            return pts;
        }

        var smooth = Run([], []);
        if (smooth.Count < 2) return q;
        double Miss(double[] p)
        {
            double m = double.MaxValue;
            foreach (var r in smooth) m = Math.Min(m, (r[0] - p[0]) * (r[0] - p[0]) + (r[1] - p[1]) * (r[1] - p[1]));
            return Math.Sqrt(m);
        }
        cs = cs.Where(i => Miss(calm[i]) > miss).ToList();
        pk = pk.Where(i => Miss(calm[i]) > miss).ToList();
        if (cs.Count == 0 && pk.Count == 0) return smooth;
        var held = Run(cs, pk);
        return held.Count >= 2 ? held : smooth;
    }

    /// <summary>Smoothing that does not shrink the path (Taubin λ|μ); the ends and the given points stay.</summary>
    internal static List<double[]> Taubin(List<double[]> q, int iterations, HashSet<int>? fixedIdx)
    {
        var P = q.Select(p => new[] { p[0], p[1], p[2] }).ToList();
        int n = P.Count;
        var lx = new double[n]; var ly = new double[n];
        for (int k = 0; k < iterations; k++)
            foreach (var f in new[] { 0.5, -0.53 })
            {
                for (int i = 0; i < n; i++)
                {
                    if (i == 0 || i == n - 1 || fixedIdx != null && fixedIdx.Contains(i)) { lx[i] = ly[i] = 0; continue; }
                    lx[i] = (P[i - 1][0] + P[i + 1][0]) / 2 - P[i][0];
                    ly[i] = (P[i - 1][1] + P[i + 1][1]) / 2 - P[i][1];
                }
                for (int i = 0; i < n; i++) { P[i][0] += f * lx[i]; P[i][1] += f * ly[i]; }
            }
        return P;
    }

    /// <summary>How much the path turns at i (degrees), looking w points back and ahead.</summary>
    internal static double Turn(List<double[]> Q, int i, int w)
    {
        var a = Q[Math.Max(0, i - w)]; var b = Q[i]; var c = Q[Math.Min(Q.Count - 1, i + w)];
        double ax = b[0] - a[0], ay = b[1] - a[1], bx = c[0] - b[0], by = c[1] - b[1];
        double na = Math.Sqrt(ax * ax + ay * ay), nb = Math.Sqrt(bx * bx + by * by);
        if (na < 1e-9 || nb < 1e-9) return 0;
        return Math.Acos(Math.Clamp((ax * bx + ay * by) / (na * nb), -1, 1)) * 180 / Math.PI;
    }

    /// <summary>Corners (turning ≥ <paramref name="corner"/>°) and peaks (≥ <paramref name="peak"/>°): local maxima of the turning.</summary>
    internal static (List<int> Corners, List<int> Peaks) Features(List<double[]> Q, int w, double corner, double peak)
    {
        int n = Q.Count;
        var ang = new double[n];
        for (int i = 0; i < n; i++) ang[i] = Turn(Q, i, w);
        var cs = new List<int>(); var pk = new List<int>();
        int k = w;
        while (k < n - w)
        {
            double mx = 0;
            for (int j = Math.Max(0, k - w); j <= Math.Min(n - 1, k + w); j++) mx = Math.Max(mx, ang[j]);
            if (ang[k] >= peak && ang[k] == mx) { (ang[k] >= corner ? cs : pk).Add(k); k += w; continue; }
            k++;
        }
        return (cs, pk);
    }

    /// <summary>A smoothing cubic B-spline through a piece (ends and held peaks weighted), sampled densely.</summary>
    private static List<double[]> BSpline(List<double[]> Q, double spacing, double tol, List<int> holds)
    {
        int m = Q.Count;
        double L = 0;
        for (int i = 1; i < m; i++) L += Dist(Q[i], Q[i - 1]);
        var t = new double[m];
        for (int i = 0; i < m; i++) t[i] = m == 1 ? 0 : i / (double)(m - 1);
        var wt = new double[m];
        for (int i = 0; i < m; i++) wt[i] = 1;
        wt[0] = wt[m - 1] = 1e4;
        foreach (var h in holds) wt[h] = 2e3;

        double[] knots = [];
        double[][] ctrl = [];
        for (int it = 0; it < 8; it++)
        {
            int ns = Math.Max(1, (int)Math.Round(L / spacing));
            var inner = new SortedSet<double>();
            for (int i = 1; i < ns; i++) inner.Add(Math.Round(i / (double)ns, 6));
            foreach (var h in holds) inner.Add(Math.Round(t[h], 6));
            inner.RemoveWhere(u => u <= 0 || u >= 1);
            knots = [0, 0, 0, 0, .. inner, 1, 1, 1, 1];
            ctrl = Solve(Q, t, wt, knots, 0.5);
            double err = 0;
            for (int i = 0; i < m; i++) err = Math.Max(err, Dist(Eval(knots, ctrl, t[i]), Q[i]));
            if (err <= tol || ns > m / 4) break;
            spacing *= 0.8;
        }
        int cnt = Math.Max(8, (int)Math.Ceiling(L * 2));
        var outp = new List<double[]>(cnt + 1);
        for (int i = 0; i <= cnt; i++) outp.Add(Eval(knots, ctrl, Math.Min(1, i / (double)cnt)));
        return outp;
    }

    private static int Span(double[] k, int n, double u)
    {
        if (u >= k[n]) return n - 1;
        int lo = 3, hi = n;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (u < k[mid]) hi = mid; else lo = mid; }
        return lo;
    }

    /// <summary>The four non-zero cubic basis functions at u (span s), "The NURBS Book" A2.2.</summary>
    private static double[] Basis(double[] k, int s, double u)
    {
        var N = new double[4]; var left = new double[4]; var right = new double[4];
        N[0] = 1;
        for (int j = 1; j <= 3; j++)
        {
            left[j] = u - k[s + 1 - j]; right[j] = k[s + j] - u;
            double saved = 0;
            for (int r = 0; r < j; r++)
            {
                double den = right[r + 1] + left[j - r];
                double tmp = den == 0 ? 0 : N[r] / den;
                N[r] = saved + right[r + 1] * tmp;
                saved = left[j - r] * tmp;
            }
            N[j] = saved;
        }
        return N;
    }

    private static double[] Eval(double[] k, double[][] c, double u)
    {
        int n = c.Length, s = Span(k, n, u);
        var N = Basis(k, s, u);
        var p = new double[3];
        for (int i = 0; i < 4; i++) for (int d = 0; d < 3; d++) p[d] += N[i] * c[s - 3 + i][d];
        return p;
    }

    /// <summary>Weighted least squares with a small penalty on the bending of the control polygon.</summary>
    private static double[][] Solve(List<double[]> q, double[] t, double[] wt, double[] k, double lambda)
    {
        int n = k.Length - 4, m = q.Count;
        var A = new double[n, n];
        var rhs = new double[n, 3];
        for (int i = 0; i < m; i++)
        {
            int s = Span(k, n, t[i]);
            var N = Basis(k, s, t[i]);
            for (int a = 0; a < 4; a++)
            {
                int ra = s - 3 + a;
                for (int b = 0; b < 4; b++) A[ra, s - 3 + b] += wt[i] * N[a] * N[b];
                for (int d = 0; d < 3; d++) rhs[ra, d] += wt[i] * N[a] * q[i][d];
            }
        }
        for (int i = 0; i + 2 < n; i++)
        {
            double[] dv = [1, -2, 1];
            for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) A[i + a, i + b] += lambda * dv[a] * dv[b];
        }
        for (int col = 0; col < n; col++)
        {
            int piv = col;
            for (int r = col + 1; r < n; r++) if (Math.Abs(A[r, col]) > Math.Abs(A[piv, col])) piv = r;
            if (piv != col)
            {
                for (int cc = 0; cc < n; cc++) (A[col, cc], A[piv, cc]) = (A[piv, cc], A[col, cc]);
                for (int d = 0; d < 3; d++) (rhs[col, d], rhs[piv, d]) = (rhs[piv, d], rhs[col, d]);
            }
            double diag = Math.Abs(A[col, col]) < 1e-12 ? 1e-12 : A[col, col];
            for (int r = col + 1; r < n; r++)
            {
                double f = A[r, col] / diag;
                if (f == 0) continue;
                for (int cc = col; cc < n; cc++) A[r, cc] -= f * A[col, cc];
                for (int d = 0; d < 3; d++) rhs[r, d] -= f * rhs[col, d];
            }
        }
        var x = new double[n][];
        for (int r = n - 1; r >= 0; r--)
        {
            x[r] = new double[3];
            double diag = Math.Abs(A[r, r]) < 1e-12 ? 1e-12 : A[r, r];
            for (int d = 0; d < 3; d++)
            {
                double sum = rhs[r, d];
                for (int cc = r + 1; cc < n; cc++) sum -= A[r, cc] * x[cc][d];
                x[r][d] = sum / diag;
            }
        }
        return x;
    }

    // ------------------------------------------------------------------ 4: few Bézier curves (Schneider, "Graphics Gems")
    private static double[] Bz(double[][] c, double t)
    {
        double m = 1 - t, a = m * m * m, b = 3 * m * m * t, d = 3 * m * t * t, e = t * t * t;
        return [a * c[0][0] + b * c[1][0] + d * c[2][0] + e * c[3][0], a * c[0][1] + b * c[1][1] + d * c[2][1] + e * c[3][1]];
    }

    private static double[] ChordParams(List<double[]> P)
    {
        var d = new double[P.Count];
        for (int i = 1; i < P.Count; i++) d[i] = d[i - 1] + Dist(P[i], P[i - 1]);
        double L = d[^1] > 0 ? d[^1] : 1;
        for (int i = 0; i < d.Length; i++) d[i] /= L;
        return d;
    }

    private static double[][] Generate(List<double[]> P, double[] u, double[] t1, double[] t2)
    {
        double c00 = 0, c01 = 0, c11 = 0, x0 = 0, x1 = 0;
        var p0 = P[0]; var p3 = P[^1];
        for (int i = 0; i < P.Count; i++)
        {
            double t = u[i], m = 1 - t, b0 = m * m * m, b1 = 3 * m * m * t, b2 = 3 * m * t * t, b3 = t * t * t;
            double a1x = t1[0] * b1, a1y = t1[1] * b1, a2x = t2[0] * b2, a2y = t2[1] * b2;
            c00 += a1x * a1x + a1y * a1y; c01 += a1x * a2x + a1y * a2y; c11 += a2x * a2x + a2y * a2y;
            double qx = (b0 + b1) * p0[0] + (b2 + b3) * p3[0], qy = (b0 + b1) * p0[1] + (b2 + b3) * p3[1];
            double tx = P[i][0] - qx, ty = P[i][1] - qy;
            x0 += a1x * tx + a1y * ty; x1 += a2x * tx + a2y * ty;
        }
        double det = c00 * c11 - c01 * c01, seg = Dist(p0, p3);
        double al = 0, ar = 0;
        if (Math.Abs(det) > 1e-12) { al = (x0 * c11 - x1 * c01) / det; ar = (c00 * x1 - c01 * x0) / det; }
        if (al < 1e-6 * seg || ar < 1e-6 * seg) al = ar = seg / 3;
        return [[p0[0], p0[1]], [p0[0] + t1[0] * al, p0[1] + t1[1] * al], [p3[0] + t2[0] * ar, p3[1] + t2[1] * ar], [p3[0], p3[1]]];
    }

    private static double[] Reparam(double[][] c, List<double[]> P, double[] u)
    {
        var o = new double[u.Length];
        for (int i = 0; i < u.Length; i++)
        {
            double t = u[i], m = 1 - t;
            var q = Bz(c, t);
            double d1x = 3 * (m * m * (c[1][0] - c[0][0]) + 2 * m * t * (c[2][0] - c[1][0]) + t * t * (c[3][0] - c[2][0]));
            double d1y = 3 * (m * m * (c[1][1] - c[0][1]) + 2 * m * t * (c[2][1] - c[1][1]) + t * t * (c[3][1] - c[2][1]));
            double d2x = 6 * (m * (c[2][0] - 2 * c[1][0] + c[0][0]) + t * (c[3][0] - 2 * c[2][0] + c[1][0]));
            double d2y = 6 * (m * (c[2][1] - 2 * c[1][1] + c[0][1]) + t * (c[3][1] - 2 * c[2][1] + c[1][1]));
            double dx = q[0] - P[i][0], dy = q[1] - P[i][1];
            double num = dx * d1x + dy * d1y, den = d1x * d1x + d1y * d1y + dx * d2x + dy * d2y;
            o[i] = Math.Abs(den) > 1e-12 ? Math.Clamp(t - num / den, 0, 1) : t;
        }
        return o;
    }

    private static void Schneider(List<double[]> P, double[] t1, double[] t2, double err, List<double[][]> outp, int depth)
    {
        int n = P.Count;
        if (n == 2 || depth > 12)
        {
            double d = Dist(P[0], P[^1]) / 3;
            outp.Add([[P[0][0], P[0][1]], [P[0][0] + t1[0] * d, P[0][1] + t1[1] * d], [P[^1][0] + t2[0] * d, P[^1][1] + t2[1] * d], [P[^1][0], P[^1][1]]]);
            return;
        }
        var u = ChordParams(P);
        var c = Generate(P, u, t1, t2);
        int split = 1;
        for (int it = 0; it < 5; it++)
        {
            double mx = 0;
            for (int i = 0; i < n; i++) { var q = Bz(c, u[i]); double d = Dist(q, P[i]); if (d > mx) { mx = d; split = i; } }
            if (mx < err) { outp.Add(c); return; }
            if (mx > err * 4) break;
            u = Reparam(c, P, u);
            c = Generate(P, u, t1, t2);
        }
        split = Math.Clamp(split, 1, n - 2);
        var tc = Unit(P[split - 1][0] - P[split + 1][0], P[split - 1][1] - P[split + 1][1]);
        Schneider(P.GetRange(0, split + 1), t1, tc, err, outp, depth + 1);
        Schneider(P.GetRange(split, n - split), [-tc[0], -tc[1]], t2, err, outp, depth + 1);
    }

    // ------------------------------------------------------------------ helpers
    /// <summary>Points evenly spaced along the path (x, y, pressure).</summary>
    public static List<double[]> Resample(IReadOnlyList<double[]> raw, double step)
    {
        var outp = new List<double[]>();
        if (raw.Count == 0) return outp;
        static double Pr(double[] p) => p.Length > 2 ? p[2] : 0;
        outp.Add([raw[0][0], raw[0][1], Pr(raw[0])]);
        double carry = 0;
        for (int i = 1; i < raw.Count; i++)
        {
            double x0 = raw[i - 1][0], y0 = raw[i - 1][1], x1 = raw[i][0], y1 = raw[i][1];
            double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            if (len < 1e-9) continue;
            double t = step - carry;
            while (t <= len)
            {
                double f = t / len;
                outp.Add([x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, Pr(raw[i - 1]) + (Pr(raw[i]) - Pr(raw[i - 1])) * f]);
                t += step;
            }
            carry = len - (t - step);
        }
        var l = raw[^1];
        if (Math.Abs(outp[^1][0] - l[0]) + Math.Abs(outp[^1][1] - l[1]) > 0.3) outp.Add([l[0], l[1], Pr(l)]);
        return outp;
    }

    /// <summary>The curves sampled about every <paramref name="step"/> pixels (x, y, pressure).</summary>
    public static List<double[]> Sample(IReadOnlyList<double[]> fit, double step = 1.5)
    {
        var outp = new List<double[]>();
        foreach (var c in fit)
        {
            double len = Math.Sqrt(Sq(c[2] - c[0]) + Sq(c[3] - c[1])) + Math.Sqrt(Sq(c[4] - c[2]) + Sq(c[5] - c[3])) + Math.Sqrt(Sq(c[6] - c[4]) + Sq(c[7] - c[5]));
            int n = Math.Max(3, (int)Math.Ceiling(len / step));
            for (int i = outp.Count == 0 ? 0 : 1; i <= n; i++)
            {
                double t = i / (double)n, mt = 1 - t, b0 = mt * mt * mt, b1 = 3 * t * mt * mt, b2 = 3 * t * t * mt, b3 = t * t * t;
                outp.Add([c[0] * b0 + c[2] * b1 + c[4] * b2 + c[6] * b3, c[1] * b0 + c[3] * b1 + c[5] * b2 + c[7] * b3, c[8] + (c[9] - c[8]) * t]);
            }
        }
        return outp;
    }

    /// <summary>Distance along the path at every point.</summary>
    public static double[] Arc(IReadOnlyList<double[]> P)
    {
        var s = new double[P.Count];
        for (int i = 1; i < P.Count; i++) s[i] = s[i - 1] + Dist(P[i], P[i - 1]);
        return s;
    }

    private static double Sq(double v) => v * v;
    private static double Dist(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
    private static double[] Unit(double x, double y) { double l = Math.Sqrt(x * x + y * y); return l < 1e-12 ? [1, 0] : [x / l, y / l]; }
}
