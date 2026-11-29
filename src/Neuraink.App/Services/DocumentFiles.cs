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
    private static void AppendPdfPath(StringBuilder c, Geometry shape, double H)
    {
        string P(Point p) => $"{F(p.X * K)} {F((H - p.Y) * K)}";
        foreach (var (op, pts) in Commands(shape))
        {
            switch (op)
            {
                case 'M': c.Append(P(pts[0])).Append(" m\n"); break;
                case 'L': c.Append(P(pts[0])).Append(" l\n"); break;
                case 'C': c.Append(P(pts[0])).Append(' ').Append(P(pts[1])).Append(' ').Append(P(pts[2])).Append(" c\n"); break;
                case 'Z': c.Append("h\n"); break;
            }
        }
    }

    /// <summary>The figures of a shape as M / L / C / Z commands (arcs and quadratic curves made cubic).</summary>
    public static IEnumerable<(char Op, Point[] Pts)> Commands(Geometry shape)
    {
        var pg = PathGeometry.CreateFromGeometry(shape);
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

    public sealed record Picture(byte[] Jpeg, int PixelWidth, int PixelHeight, Rect At);

    /// <summary>
    /// Saves a .ai document: a one-page PDF (what Illustrator opens) — the pictures faded under the drawings, each drawing a
    /// black filled shape — with the NEURAINK data embedded in it (an attached file "neuraink.json", compressed).
    /// </summary>
    public static void SaveAi(string path, IReadOnlyList<Geometry> shapes, IReadOnlyList<Picture> pictures, double pictureOpacity,
        double width, double height, NeurainkPackage data)
    {
        var c = new StringBuilder();
        c.Append("1 1 1 rg 0 0 ").Append(F(width * K)).Append(' ').Append(F(height * K)).Append(" re f\n");
        for (int i = 0; i < pictures.Count; i++)
        {
            var r = pictures[i].At;
            c.Append("q /GS1 gs ").Append(F(r.Width * K)).Append(" 0 0 ").Append(F(r.Height * K)).Append(' ')
             .Append(F(r.X * K)).Append(' ').Append(F((height - r.Y - r.Height) * K)).Append(" cm /Im").Append(i + 1).Append(" Do Q\n");
        }
        c.Append("0 0 0 rg\n");
        foreach (var shape in shapes)
        {
            var pg = PathGeometry.CreateFromGeometry(shape);
            AppendPdfPath(c, shape, height);
            c.Append(pg.FillRule == FillRule.EvenOdd ? "f*\n" : "f\n");
        }
        var content = Encoding.ASCII.GetBytes(c.ToString());

        var json = JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        byte[] packed;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(json, 0, json.Length);
            packed = ms.ToArray();
        }

        // objects: 1 catalog, 2 pages, 3 page, 4 content, 5 file spec, 6 embedded data, 7 graphics state, 8.. pictures
        var xobjects = string.Join(" ", pictures.Select((_, i) => $"/Im{i + 1} {8 + i} 0 R"));
        var objs = new List<(string Dict, byte[]? Stream)>
        {
            ("<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles << /Names [(neuraink.json) 5 0 R] >> >> >>", null),
            ("<< /Type /Pages /Kids [3 0 R] /Count 1 >>", null),
            ($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(width * K)} {F(height * K)}] /Contents 4 0 R " +
             $"/Resources << /ExtGState << /GS1 7 0 R >> /XObject << {xobjects} >> >> >>", null),
            ($"<< /Length {content.Length} >>", content),
            ("<< /Type /Filespec /F (neuraink.json) /UF (neuraink.json) /EF << /F 6 0 R >> /Desc (NEURAINK document data) >>", null),
            ($"<< /Type /EmbeddedFile /Subtype /application#2Fjson /NEURAINK 1 /Filter /FlateDecode /Length {packed.Length} >>", packed),
            ($"<< /Type /ExtGState /ca {F(Math.Clamp(pictureOpacity, 0.05, 1))} /CA {F(Math.Clamp(pictureOpacity, 0.05, 1))} >>", null),
        };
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
        File.WriteAllBytes(path, outp.ToArray());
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
    public static byte[] Jpeg(BitmapSource src)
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
    public static void SaveSvg(string path, IEnumerable<Geometry> shapes, double width, double height)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(width)}\" height=\"{F(height)}\" viewBox=\"0 0 {F(width)} {F(height)}\">\n");
        sb.Append("<!-- NEURAINK -->\n");
        foreach (var shape in shapes)
        {
            var pg = PathGeometry.CreateFromGeometry(shape);
            var d = new StringBuilder();
            foreach (var (op, pts) in Commands(shape))
            {
                d.Append(op);
                foreach (var p in pts) d.Append(F(p.X)).Append(',').Append(F(p.Y)).Append(' ');
            }
            sb.Append($"<path fill=\"#000\" fill-rule=\"{(pg.FillRule == FillRule.EvenOdd ? "evenodd" : "nonzero")}\" d=\"{d.ToString().Trim()}\"/>\n");
        }
        sb.Append("</svg>\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>The drawings as a PNG, black on a transparent page, at a scale (×1, ×2, ×4).</summary>
    public static void SavePng(string path, IEnumerable<Geometry> shapes, double width, double height, double scale, bool transparent = true)
    {
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (!transparent) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            dc.PushTransform(new ScaleTransform(scale, scale));
            foreach (var g in shapes) dc.DrawGeometry(Brushes.Black, null, g);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
