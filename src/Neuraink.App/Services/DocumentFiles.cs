using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Neuraink.Core;

namespace Neuraink.App.Services;

/// <summary>
/// The files of File ▸ Save As / Export: the .ai document (its PDF part is what Illustrator opens: the drawings as filled
/// vector shapes, the reference pictures under them; inside it the NEURAINK data, so NEURAINK opens it with its brushes,
/// tarteesh and letters live), and PNG / SVG.
/// </summary>
public static class DocumentFiles
{
    private const double K = 0.75;   // 1 px = 0.75 pt (96 dpi)
    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A shape as PDF path operators (y up), Bézier curves kept.</summary>
    private static void AppendPdfPath(StringBuilder c, PathGeometry shape, double H)
    {
        StringBuilder P(Point p) => c.Append(F(p.X * K)).Append(' ').Append(F((H - p.Y) * K));
        foreach (var (op, pts) in Commands(shape))
        {
            switch (op)
            {
                case 'M': P(pts[0]).Append(" m\n"); break;
                case 'L': P(pts[0]).Append(" l\n"); break;
                case 'C': P(pts[0]).Append(' '); P(pts[1]).Append(' '); P(pts[2]).Append(" c\n"); break;
                case 'Z': c.Append("h\n"); break;
            }
        }
    }

    /// <summary>The figures of a shape as M / L / C / Z commands (arcs and quadratic curves made cubic).</summary>
    public static IEnumerable<(char Op, Point[] Pts)> Commands(Geometry shape) => Commands(shape as PathGeometry ?? PathGeometry.CreateFromGeometry(shape));

    private static IEnumerable<(char Op, Point[] Pts)> Commands(PathGeometry pg)
    {
        if (pg.Figures.SelectMany(f => f.Segments).Any(s => s is ArcSegment))
            pg = pg.GetFlattenedPathGeometry(0.02, ToleranceType.Absolute);
        foreach (var fig in pg.Figures)
        {
            var cur = fig.StartPoint;
            yield return ('M', new[] { cur });
            foreach (var seg in fig.Segments)
            {
                switch (seg)
                {
                    case LineSegment l: yield return ('L', new[] { l.Point }); cur = l.Point; break;
                    case PolyLineSegment pl: foreach (var q in pl.Points) yield return ('L', new[] { q }); if (pl.Points.Count > 0) cur = pl.Points[^1]; break;
                    case BezierSegment b: yield return ('C', new[] { b.Point1, b.Point2, b.Point3 }); cur = b.Point3; break;
                    case PolyBezierSegment pb:
                        for (int i = 0; i + 2 < pb.Points.Count; i += 3) yield return ('C', new[] { pb.Points[i], pb.Points[i + 1], pb.Points[i + 2] });
                        if (pb.Points.Count > 0) cur = pb.Points[^1];
                        break;
                    case QuadraticBezierSegment qb:
                    {
                        var c1 = cur + (qb.Point1 - cur) * (2.0 / 3); var c2 = qb.Point2 + (qb.Point1 - qb.Point2) * (2.0 / 3);
                        yield return ('C', new[] { c1, c2, qb.Point2 }); cur = qb.Point2;
                        break;
                    }
                    case PolyQuadraticBezierSegment pq:
                        for (int i = 0; i + 1 < pq.Points.Count; i += 2)
                        {
                            var ctl = pq.Points[i]; var end = pq.Points[i + 1];
                            var c1 = cur + (ctl - cur) * (2.0 / 3); var c2 = end + (ctl - end) * (2.0 / 3);
                            yield return ('C', new[] { c1, c2, end }); cur = end;
                        }
                        break;
                }
            }
            if (fig.IsClosed) yield return ('Z', Array.Empty<Point>());
        }
    }

    public sealed record Picture(byte[] Jpeg, int PixelWidth, int PixelHeight, Rect At, double Opacity = 1);

    /// <summary>A drawing as it is written: its filled outline and how opaque it shows.</summary>
    public sealed record Shape(Geometry Outline, double Opacity = 1, Color? Fill = null, Color? Stroke = null, double StrokeWidth = 0, bool NoFill = false)
    {
        /// <summary>Its colour: black (the calligraphy), or the colour of its letter when a picked part is exported.</summary>
        public Color Ink => Fill ?? Colors.Black;
        /// <summary>Design Mode: a line round the outline (its weight in pixels).</summary>
        public bool HasStroke => Stroke != null && StrokeWidth > 0;
    }

    private static string Gs(double o) => "GS" + ((int)Math.Round(Math.Clamp(o, 0, 1) * 1000)).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Saves a .ai document: a one-page PDF (what Illustrator opens) — the pictures under the drawings, each drawing a black
    /// filled shape, each with its own opacity — with the NEURAINK data embedded in it (an attached file "neuraink.json",
    /// compressed). Without <paramref name="data"/> it is a plain PDF (File ▸ Export).
    /// </summary>
    public static void SaveAi(string path, IReadOnlyList<Shape> shapes, IReadOnlyList<Picture> pictures, double width, double height, NeurainkPackage? data, Color? page = null,
        IReadOnlyList<Rect>? artboards = null, IProgress<double>? progress = null)
    {
        // the pages: one per artboard (Illustrator opens the first; a PDF shows them all), each cut from the same drawing
        IReadOnlyList<Rect> pages = artboards is { Count: > 0 } ? artboards : new List<Rect> { new Rect(0, 0, width, height) };
        var c = new StringBuilder();
        var states = new SortedSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < pictures.Count; i++)
        {
            var r = pictures[i].At;
            var gs = Gs(pictures[i].Opacity);
            states.Add(gs);
            c.Append("q /").Append(gs).Append(" gs ").Append(F(r.Width * K)).Append(" 0 0 ").Append(F(r.Height * K)).Append(' ')
             .Append(F(r.X * K)).Append(' ').Append(F((height - r.Y - r.Height) * K)).Append(" cm /Im").Append(i + 1).Append(" Do Q\n");
        }
        var head = c.ToString();
        // each drawing written once, with where it is: a page takes only what reaches it (six artboards are not six times the file)
        var pieces = new List<(string Text, Rect At)>(shapes.Count);
        int done = 0, total = Math.Max(1, shapes.Count);
        foreach (var shape in shapes)
        {
            if (++done % 64 == 0) progress?.Report(0.8 * done / total);
            c.Clear();
            var pg = PathGeometry.CreateFromGeometry(shape.Outline);
            bool faded = shape.Opacity < 0.999;
            if (faded) { var gs = Gs(shape.Opacity); states.Add(gs); c.Append("q /").Append(gs).Append(" gs\n"); }
            var ink = shape.Ink;
            c.Append(F(ink.R / 255.0)).Append(' ').Append(F(ink.G / 255.0)).Append(' ').Append(F(ink.B / 255.0)).Append(" rg\n");
            if (shape.HasStroke)
            {
                var sc = shape.Stroke!.Value;
                c.Append(F(sc.R / 255.0)).Append(' ').Append(F(sc.G / 255.0)).Append(' ').Append(F(sc.B / 255.0)).Append(" RG ")
                 .Append(F(shape.StrokeWidth * K)).Append(" w 1 j\n");
            }
            AppendPdfPath(c, pg, height);
            bool odd = pg.FillRule == FillRule.EvenOdd;
            c.Append(shape.NoFill ? (shape.HasStroke ? "S\n" : "n\n") : shape.HasStroke ? (odd ? "B*\n" : "B\n") : odd ? "f*\n" : "f\n");
            if (faded) c.Append("Q\n");
            var at = shape.Outline.Bounds;
            if (!at.IsEmpty && shape.HasStroke) at.Inflate(shape.StrokeWidth, shape.StrokeWidth);
            pieces.Add((c.ToString(), at));
        }
        // the page (white; a Design Mode document its own colour, or none when transparent), then the drawing moved onto it
        var pc = data?.Design == true ? page : page ?? Colors.White;
        var contents = new List<byte[]>();
        foreach (var f in pages)
        {
            var pc0 = new StringBuilder();
            if (pc is { } pg0) pc0.Append(F(pg0.R / 255.0)).Append(' ').Append(F(pg0.G / 255.0)).Append(' ').Append(F(pg0.B / 255.0)).Append(" rg 0 0 ").Append(F(f.Width * K)).Append(' ').Append(F(f.Height * K)).Append(" re f\n");
            pc0.Append("q 1 0 0 1 ").Append(F(-f.X * K)).Append(' ').Append(F((f.Height + f.Y - height) * K)).Append(" cm\n").Append(head);
            var reach = f;
            reach.Inflate(2, 2);
            foreach (var (text, at) in pieces)
                if (pages.Count == 1 || at.IsEmpty || at.IntersectsWith(reach)) pc0.Append(text);
            pc0.Append("Q\n");
            // packed (as Illustrator does): many times smaller, written and read faster
            var raw = Encoding.ASCII.GetBytes(pc0.ToString());
            using var zs = new MemoryStream();
            using (var z = new ZLibStream(zs, CompressionLevel.Fastest, leaveOpen: true)) z.Write(raw, 0, raw.Length);
            contents.Add(zs.ToArray());
            progress?.Report(0.8 + 0.1 * contents.Count / pages.Count);
        }

        byte[]? packed = null;
        if (data != null)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
            using var ms = new MemoryStream();
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true)) z.Write(json, 0, json.Length);
            packed = ms.ToArray();
        }

        // objects: 1 catalog, 2 pages, then a page and its content for each artboard, [file spec, embedded data], then the pictures
        int n = pages.Count, firstExtra = 3 + 2 * n, firstPic = firstExtra + (packed != null ? 2 : 0);
        var xobjects = string.Join(" ", pictures.Select((_, i) => $"/Im{i + 1} {firstPic + i} 0 R"));
        var gstates = string.Join(" ", states.Select(g => $"/{g} << /ca {F(int.Parse(g[2..], CultureInfo.InvariantCulture) / 1000.0)} /CA {F(int.Parse(g[2..], CultureInfo.InvariantCulture) / 1000.0)} >>"));
        var kids = string.Join(" ", Enumerable.Range(0, n).Select(i => $"{3 + 2 * i} 0 R"));
        var objs = new List<(string Dict, byte[]? Stream)>
        {
            (packed != null ? $"<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles << /Names [(neuraink.json) {firstExtra} 0 R] >> >> >>" : "<< /Type /Catalog /Pages 2 0 R >>", null),
            ($"<< /Type /Pages /Kids [{kids}] /Count {n} >>", null),
        };
        for (int i = 0; i < n; i++)
        {
            objs.Add(($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(pages[i].Width * K)} {F(pages[i].Height * K)}] /Contents {4 + 2 * i} 0 R " +
                      $"/Resources << /ExtGState << {gstates} >> /XObject << {xobjects} >> >> >>", null));
            objs.Add(($"<< /Filter /FlateDecode /Length {contents[i].Length} >>", contents[i]));
        }
        if (packed != null)
        {
            objs.Add(($"<< /Type /Filespec /F (neuraink.json) /UF (neuraink.json) /EF << /F {firstExtra + 1} 0 R >> /Desc (NEURAINK document data) >>", null));
            objs.Add(($"<< /Type /EmbeddedFile /Subtype /application#2Fjson /NEURAINK 1 /Filter /FlateDecode /Length {packed.Length} >>", packed));
        }
        foreach (var p in pictures)
            objs.Add(($"<< /Type /XObject /Subtype /Image /Width {p.PixelWidth} /Height {p.PixelHeight} /ColorSpace /DeviceRGB " +
                      $"/BitsPerComponent 8 /Filter /DCTDecode /Length {p.Jpeg.Length} >>", p.Jpeg));

        using var outp = new MemoryStream();
        void W(string s) { var b = Encoding.ASCII.GetBytes(s); outp.Write(b, 0, b.Length); }
        W("%PDF-1.5\n%NEUR\n");
        var offsets = new List<long>();
        for (int i = 0; i < objs.Count; i++)
        {
            offsets.Add(outp.Position);
            W($"{i + 1} 0 obj\n{objs[i].Dict}\n");
            if (objs[i].Stream is { } st) { W("stream\n"); outp.Write(st, 0, st.Length); W("\nendstream\n"); }
            W("endobj\n");
        }
        long xref = outp.Position;
        W($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:0000000000} 00000 n \n");
        W($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R /Info << /Producer (NEURAINK) /Creator (NEURAINK) >> >>\nstartxref\n{xref}\n%%EOF\n");
        progress?.Report(0.95);
        File.WriteAllBytes(path, outp.ToArray());
        progress?.Report(1);
    }

    /// <summary>The NEURAINK data inside a saved document (.ai / .pdf made by NEURAINK); null for any other file.</summary>
    public static NeurainkPackage? ReadAi(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var text = Encoding.Latin1.GetString(bytes);
            int at = text.IndexOf("/NEURAINK 1", StringComparison.Ordinal);
            if (at < 0) return null;
            int len = text.IndexOf("/Length ", at, StringComparison.Ordinal);
            int dictEnd = text.IndexOf(">>", at, StringComparison.Ordinal);
            if (len < 0 || len > dictEnd) return null;
            int n0 = len + 8, n1 = n0;
            while (n1 < text.Length && char.IsDigit(text[n1])) n1++;
            int length = int.Parse(text[n0..n1], CultureInfo.InvariantCulture);
            int st = text.IndexOf("stream\n", dictEnd, StringComparison.Ordinal);
            if (st < 0) return null;
            st += 7;
            using var ms = new MemoryStream(bytes, st, length);
            using var z = new ZLibStream(ms, CompressionMode.Decompress);
            using var outp = new MemoryStream();
            z.CopyTo(outp);
            var pkg = JsonSerializer.Deserialize<NeurainkPackage>(outp.ToArray());
            return pkg?.Format == "neuraink-document" ? pkg : null;
        }
        catch { return null; }
    }

    /// <summary>A picture as JPEG bytes for the PDF (white under its transparent parts).</summary>
    /// <summary>The JPEG of each picture, made once (saving again does not encode it again).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, byte[]> JpegCache = new();

    /// <summary>The shapes made safe for another thread (saving in the background): their outlines frozen.</summary>
    public static List<Shape> Frozen(IEnumerable<Shape> shapes)
    {
        var list = new List<Shape>();
        foreach (var x in shapes)
        {
            var g = x.Outline;
            if (!g.IsFrozen)
            {
                var c = g.CloneCurrentValue();
                if (c.CanFreeze) c.Freeze();
                else { var flat = g.GetFlattenedPathGeometry(); flat.Freeze(); c = flat; }
                g = c;
            }
            list.Add(x with { Outline = g });
        }
        return list;
    }

    public static byte[] Jpeg(BitmapSource src)
    {
        if (JpegCache.TryGetValue(src, out var done)) return done;
        var made = MakeJpeg(src);
        try { JpegCache.AddOrUpdate(src, made); } catch { }
        return made;
    }

    private static byte[] MakeJpeg(BitmapSource src)
    {
        var flat = new RenderTargetBitmap(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, src.PixelWidth, src.PixelHeight));
            dc.DrawImage(src, new Rect(0, 0, src.PixelWidth, src.PixelHeight));
        }
        flat.Render(dv);
        var enc = new JpegBitmapEncoder { QualityLevel = 88 };
        enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(flat, PixelFormats.Bgr24, null, 0)));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>The drawings as an SVG (black filled shapes on the page's size).</summary>
    public static void SaveSvg(string path, IEnumerable<Shape> shapes, double width, double height, Rect? box = null)
    {
        // an artboard of a Design Mode document: the picture is cut to it
        var b = box ?? new Rect(0, 0, width, height);
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(b.Width)}\" height=\"{F(b.Height)}\" viewBox=\"{F(b.X)} {F(b.Y)} {F(b.Width)} {F(b.Height)}\">\n");
        sb.Append("<!-- NEURAINK -->\n");
        foreach (var item in shapes)
        {
            var shape = item.Outline;
            var pg = PathGeometry.CreateFromGeometry(shape);
            var d = new StringBuilder();
            foreach (var (op, pts) in Commands(shape))
            {
                d.Append(op);
                foreach (var p in pts) d.Append(F(p.X)).Append(',').Append(F(p.Y)).Append(' ');
            }
            var fade = item.Opacity < 0.999 ? $" opacity=\"{F(Math.Clamp(item.Opacity, 0, 1))}\"" : "";
            var ink = item.Ink;
            var fill = item.NoFill ? "none" : $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}";
            var line = item.HasStroke ? $" stroke=\"#{item.Stroke!.Value.R:X2}{item.Stroke.Value.G:X2}{item.Stroke.Value.B:X2}\" stroke-width=\"{F(item.StrokeWidth)}\" stroke-linejoin=\"round\"" : "";
            sb.Append($"<path fill=\"{fill}\"{line}{fade} fill-rule=\"{(pg.FillRule == FillRule.EvenOdd ? "evenodd" : "nonzero")}\" d=\"{d.ToString().Trim()}\"/>\n");
        }
        sb.Append("</svg>\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>The drawings as a PNG, black on a transparent page, at a scale (×1, ×2, ×4).</summary>
    public static void SavePng(string path, IEnumerable<Shape> shapes, double width, double height, double scale, bool transparent = true, Rect? crop = null) =>
        SavePng(path, shapes, crop ?? new Rect(0, 0, width, height), scale, transparent ? null : Colors.White, smooth: true, interlaced: false, ppi: 96 * scale);

    /// <summary>The picture of a PNG (the export, and the preview of PNG Options).</summary>
    /// <summary>A picture placed on the artboard, for a PNG (under the drawings).</summary>
    public sealed record Placed(BitmapSource Image, Rect At, double Opacity = 1);

    public static BitmapSource RenderPng(IEnumerable<Shape> shapes, Rect box, double scale, Color? background, bool smooth, double ppi = 96, IEnumerable<Placed>? pictures = null)
    {
        int w = Math.Max(1, (int)Math.Round(box.Width * scale)), h = Math.Max(1, (int)Math.Round(box.Height * scale));
        var dv = new DrawingVisual();
        // None: the edges pixel by pixel, without smoothing
        if (!smooth) RenderOptions.SetEdgeMode(dv, EdgeMode.Aliased);
        using (var dc = dv.RenderOpen())
        {
            if (background is { } bg) dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, 0, w, h));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.PushTransform(new TranslateTransform(-box.X, -box.Y));
            foreach (var pic in pictures ?? Enumerable.Empty<Placed>())
            {
                dc.PushOpacity(Math.Clamp(pic.Opacity, 0, 1));
                dc.DrawImage(pic.Image, pic.At);
                dc.Pop();
            }
            foreach (var g in shapes)
            {
                bool faded = g.Opacity < 0.999;
                if (faded) dc.PushOpacity(Math.Clamp(g.Opacity, 0, 1));
                dc.DrawGeometry(g.NoFill ? null : g.Fill is { } f ? new SolidColorBrush(f) : Brushes.Black,
                    g.HasStroke ? new Pen(new SolidColorBrush(g.Stroke!.Value), g.StrokeWidth) { LineJoin = PenLineJoin.Round } : null, g.Outline);
                if (faded) dc.Pop();
            }
            dc.Pop();
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        if (Math.Abs(ppi - 96) < 0.01) { bmp.Freeze(); return bmp; }
        // the resolution written in the file (so it prints at its true size)
        var stride = w * 4;
        var px = new byte[(long)stride * h];
        bmp.CopyPixels(px, stride, 0);
        var withDpi = BitmapSource.Create(w, h, ppi, ppi, PixelFormats.Pbgra32, null, px, stride);
        withDpi.Freeze();
        return withDpi;
    }

    /// <summary>A PNG with PNG Options: the box (artboard, picked drawings or the drawings' bounds), the scale, the background, smoothing, interlacing, its ppi.</summary>
    public static void SavePng(string path, IEnumerable<Shape> shapes, Rect box, double scale, Color? background, bool smooth, bool interlaced, double ppi, IEnumerable<Placed>? pictures = null)
    {
        var bmp = RenderPng(shapes, box, scale, background, smooth, ppi, pictures);
        var enc = new PngBitmapEncoder { Interlace = interlaced ? PngInterlaceOption.On : PngInterlaceOption.Off };
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>The bounds of the drawings (their lines too).</summary>
    public static Rect BoundsOf(IEnumerable<Shape> shapes)
    {
        var r = Rect.Empty;
        foreach (var g in shapes)
        {
            var b = g.HasStroke ? g.Outline.GetRenderBounds(new Pen(Brushes.Black, g.StrokeWidth)) : g.Outline.Bounds;
            if (!b.IsEmpty) r.Union(b);
        }
        return r;
    }
}
