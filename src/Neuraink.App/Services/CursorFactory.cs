using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Neuraink.App.Services;

/// <summary>
/// Mouse pointers drawn by the program, like Illustrator's: the Curvature tool (a pen with a small curve; with "+" over a path
/// where a click adds a point; with "o" over the first point, which closes the path) and the Selection tool's double arrow of
/// Alt (a drag copies). Each is a 32 × 32 cursor made in memory; if Windows refuses one, a standard pointer is used.
/// </summary>
public static class CursorFactory
{
    private static Cursor? _curv, _curvPlus, _curvClose, _copy;

    public static Cursor Curvature => _curv ??= Make(dc => CurvGlyph(dc, null), 3, 3) ?? Cursors.Pen;
    public static Cursor CurvaturePlus => _curvPlus ??= Make(dc => CurvGlyph(dc, "+"), 3, 3) ?? Cursors.Pen;
    public static Cursor CurvatureClose => _curvClose ??= Make(dc => CurvGlyph(dc, "o"), 3, 3) ?? Cursors.Pen;
    public static Cursor CopyArrow => _copy ??= Make(CopyGlyph, 1, 1) ?? Cursors.Arrow;
    private static Cursor? _dropper;
    /// <summary>The Eyedropper: its tip on the hot spot (bottom left).</summary>
    public static Cursor Eyedropper => _dropper ??= Make(DropperGlyph, 3, 28) ?? Cursors.Cross;

    /// <summary>The eyedropper's shape (a glass tube with its bulb), its tip at (2.5, 21.5) — drawn 1.3 times bigger in the 32 × 32 pointer.</summary>
    public const string DropperPath = "M2.5,21.5 L4,17 L12.5,8.5 L15.5,11.5 L7,20 Z M10,8 L13,5 L19,11 L16,14 Z M14.5,6.5 L17,4 C17.5,2 19.5,0.8 21.2,1.6 C23,2.4 23.4,4.8 21.8,6.6 L19.5,9.5 Z";

    private static void DropperGlyph(DrawingContext dc)
    {
        var g = Geometry.Parse(DropperPath).Clone();
        g.Transform = new ScaleTransform(1.3, 1.3);
        dc.DrawGeometry(null, new Pen(Brushes.White, 3.2) { LineJoin = PenLineJoin.Round }, g);
        dc.DrawGeometry(Brushes.Black, new Pen(Brushes.Black, 1.3) { LineJoin = PenLineJoin.Round }, g);
    }

    private static readonly Pen Halo = Frozen(new Pen(Brushes.White, 3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen Ink = Frozen(new Pen(Brushes.Black, 1.4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    private static Pen Frozen(Pen p) { p.Freeze(); return p; }

    /// <summary>The pen nib, its tip on the hot spot (3, 3), a small curve under it, and the mark of what a click does.</summary>
    private static void CurvGlyph(DrawingContext dc, string? mark)
    {
        if (Application.Current?.TryFindResource("PenNibGeometry") is Geometry nib)
        {
            var g = nib.Clone();
            var t = new TransformGroup();
            t.Children.Add(new TranslateTransform(-12, -1.5));
            t.Children.Add(new RotateTransform(-45));
            t.Children.Add(new ScaleTransform(0.62, 0.62));
            t.Children.Add(new TranslateTransform(3, 3));
            g.Transform = t;
            dc.DrawGeometry(Brushes.Black, new Pen(Brushes.White, 1.2), g);
        }
        else
        {
            var tip = Geometry.Parse("M3,3 L13,7 L16,16 L7,13 Z");
            dc.DrawGeometry(Brushes.Black, new Pen(Brushes.White, 1.2), tip);
        }
        // the curve of the tool
        var curve = Geometry.Parse("M12,27 C15,20 22,20 26,25");
        dc.DrawGeometry(null, Halo, curve);
        dc.DrawGeometry(null, Ink, curve);
        switch (mark)
        {
            case "+":
            {
                var plus = Geometry.Parse("M25,9 L25,17 M21,13 L29,13");
                dc.DrawGeometry(null, Halo, plus);
                dc.DrawGeometry(null, Ink, plus);
                break;
            }
            case "o":
                dc.DrawEllipse(null, Halo, new Point(25, 13), 3.2, 3.2);
                dc.DrawEllipse(null, Ink, new Point(25, 13), 3.2, 3.2);
                break;
        }
    }

    /// <summary>The black arrow and a small white one beside it (Alt: a drag copies), like Illustrator.</summary>
    private static void CopyGlyph(DrawingContext dc)
    {
        var arrow = Geometry.Parse("M1,1 L1,16 L5,12.4 L7.8,18.6 L10.2,17.5 L7.5,11.5 L12.5,11.5 Z");
        dc.DrawGeometry(Brushes.Black, new Pen(Brushes.White, 1.1), arrow);
        var small = arrow.Clone();
        var t = new TransformGroup();
        t.Children.Add(new ScaleTransform(0.72, 0.72));
        t.Children.Add(new TranslateTransform(12, 11));
        small.Transform = t;
        dc.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.1), small);
    }

    /// <summary>A .cur file in memory (32-bit colour with alpha) from a drawing.</summary>
    private static Cursor? Make(Action<DrawingContext> draw, int hotX, int hotY)
    {
        try
        {
            const int S = 32;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) draw(dc);
            var rtb = new RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new byte[S * S * 4];
            rtb.CopyPixels(px, S * 4, 0);
            // the cursor wants straight alpha (the render is premultiplied)
            for (int i = 0; i < px.Length; i += 4)
            {
                int a = px[i + 3];
                if (a is > 0 and < 255)
                    for (int c = 0; c < 3; c++) px[i + c] = (byte)Math.Min(255, px[i + c] * 255 / a);
            }
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
            {
                int image = 40 + S * S * 4 + S * 4;
                // ICONDIR + one entry (type 2: a cursor, with its hot spot)
                w.Write((short)0); w.Write((short)2); w.Write((short)1);
                w.Write((byte)S); w.Write((byte)S); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)hotX); w.Write((short)hotY);
                w.Write(image); w.Write(22);
                // BITMAPINFOHEADER (height doubled: colour then mask)
                w.Write(40); w.Write(S); w.Write(S * 2); w.Write((short)1); w.Write((short)32); w.Write(0);
                w.Write(S * S * 4 + S * 4); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                for (int y = S - 1; y >= 0; y--) w.Write(px, y * S * 4, S * 4);   // rows bottom up
                for (int y = 0; y < S; y++) w.Write(0);                            // the AND mask: all shown (alpha decides)
            }
            ms.Position = 0;
            return new Cursor(ms);
        }
        catch { return null; }
    }
}
