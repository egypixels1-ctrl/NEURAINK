using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Neuraink.Core;

namespace Neuraink.App.Services;

/// <summary>
/// Lays out a text of the Type tools (point, area or vertical type) and gives its outline: what is drawn on the artboard,
/// hit by the mouse, picked, moved and exported (as outlines, like "Create Outlines" in the files written).
/// </summary>
public static class TextLayout
{
    /// <summary>1 pt in the artboard's pixels (96 dpi: 1 pt = 1.333 px), as the documents are written.</summary>
    public const double PxPerPt = 1 / 0.75;

    private sealed class Cached { public string Key = ""; public Geometry Geometry = System.Windows.Media.Geometry.Empty; public Rect Box; }
    private static readonly ConditionalWeakTable<TextData, Cached> _cache = new();

    public static Typeface TypefaceOf(TextStyle st) =>
        new(new FontFamily(string.IsNullOrWhiteSpace(st.Font) ? "Arial" : st.Font), st.Italic ? FontStyles.Italic : FontStyles.Normal,
            FontWeight.FromOpenTypeWeight(Math.Clamp(st.Weight, 1, 999)), FontStretches.Normal);

    public static CultureInfo CultureOf(string lang)
    {
        try { return CultureInfo.GetCultureInfo(lang switch { "en" => "en-US", "fa" => "fa-IR", "ur" => "ur-PK", "he" => "he-IL", _ => "ar-EG" }); }
        catch { return CultureInfo.InvariantCulture; }
    }

    /// <summary>The text as drawn: capitals, the digits of the chosen kind.</summary>
    public static string Shown(TextData t)
    {
        var s = t.Content ?? "";
        if (t.Style.AllCaps) s = s.ToUpperInvariant();
        char zero = t.Style.Digits switch { "hindi" => '٠', "persian" => '۰', _ => '0' };
        if (zero != '0')
        {
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s) sb.Append(ch is >= '0' and <= '9' ? (char)(zero + (ch - '0')) : ch);
            s = sb.ToString();
        }
        return s;
    }

    public static double SizePx(TextStyle st) => Math.Max(1, st.Size) * PxPerPt;

    /// <summary>The distance between lines in pixels (Auto: 120 % of the size).</summary>
    public static double LeadingPx(TextStyle st) => (st.Leading > 0 ? st.Leading : st.Size * 1.2) * PxPerPt;

    private static FormattedText Format(TextData t, string text, double? width)
    {
        var st = t.Style;
        // the lines of right-to-left text keep their order with Latin words and numbers in them (an RTL embedding per line)
        if (t.Rtl && t.Mode != "vertical") text = string.Join("\n", text.Split('\n').Select(l => "‫" + l + "‬"));
        // vertical type: one character under another (each its own line)
        if (t.Mode == "vertical")
        {
            var chars = System.Globalization.StringInfo.GetTextElementEnumerator(text);
            var parts = new List<string>();
            while (chars.MoveNext()) parts.Add((string)chars.Current);
            text = string.Join("\n", parts.Where(p => p != "\n" && p != "\r"));
        }
        var ft = new FormattedText(text.Length == 0 ? " " : text, CultureOf(st.Lang), FlowDirection.LeftToRight, TypefaceOf(st), SizePx(st), Brushes.Black, 1.0)
        {
            LineHeight = LeadingPx(st),
            Trimming = TextTrimming.None,   // never "…": every letter shows
        };
        if (width is { } w) ft.MaxTextWidth = Math.Max(1, w);
        if (t.Mode == "area" && t.H > 0) ft.MaxTextHeight = Math.Max(ft.LineHeight, t.H);
        ft.TextAlignment = t.Mode == "vertical" ? TextAlignment.Center : st.Align switch
        {
            "left" => TextAlignment.Left,
            "center" => TextAlignment.Center,
            "justify" => TextAlignment.Justify,
            _ => TextAlignment.Right,
        };
        var deco = new TextDecorationCollection();
        if (st.Underline) foreach (var d in TextDecorations.Underline) deco.Add(d);
        if (st.Strike) foreach (var d in TextDecorations.Strikethrough) deco.Add(d);
        if (deco.Count > 0) ft.SetTextDecorations(deco);
        return ft;
    }

    /// <summary>The box the text is laid out in (before its matrix): where it starts, how wide and high.</summary>
    public static Rect LocalBox(TextData t) => Get(t).Box;

    /// <summary>The outline of the text on the artboard (laid out, scaled, shifted, moved / turned by its matrix).</summary>
    public static Geometry Outline(TextData t) => Get(t).Geometry;

    /// <summary>The text's matrix (identity when none).</summary>
    public static Matrix MatrixOf(TextData t) =>
        t.Matrix is { Length: 6 } m ? new Matrix(m[0], m[1], m[2], m[3], m[4], m[5]) : Matrix.Identity;

    public static void SetMatrix(TextData t, Matrix m) =>
        t.Matrix = m.IsIdentity ? null : [m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY];

    /// <summary>The transform from the layout box (its corner at 0, 0) to the artboard: scale, baseline, the box's place, the matrix.</summary>
    public static Matrix PlacementOf(TextData t, Rect box)
    {
        var st = t.Style;
        var m = Matrix.Identity;
        m.Scale(Math.Max(1, st.HScale) / 100, Math.Max(1, st.VScale) / 100);
        m.Translate(box.X, box.Y - st.Baseline * PxPerPt);
        // the horizontal scale keeps the start of the line where it is (the right end for right-to-left point type)
        if (t.Mode == "point" && t.Rtl) m.Translate(box.Width * (1 - Math.Max(1, st.HScale) / 100), 0);
        m.Append(MatrixOf(t));
        return m;
    }

    private static Cached Get(TextData t)
    {
        var key = JsonSerializer.Serialize(t);
        var c = _cache.GetOrCreateValue(t);
        if (c.Key == key) return c;
        c.Key = key;
        try
        {
            var text = Shown(t);
            var st = t.Style;
            FormattedText ft;
            Rect box;
            switch (t.Mode)
            {
                case "area":
                    ft = Format(t, text, t.W);
                    box = new Rect(t.X, t.Y, Math.Max(1, t.W), Math.Max(1, t.H));
                    break;
                case "vertical":
                    {
                        // one character under another: a column one character wide, centred on the click
                        double col = SizePx(st) * 1.35;
                        ft = Format(t, text, col);
                        box = new Rect(t.X - col / 2, t.Y, col, Math.Max(ft.Height, LeadingPx(st)));
                        break;
                    }
                default:
                    {
                        var measure = Format(t, text, null);
                        double w = Math.Max(1, measure.WidthIncludingTrailingWhitespace);
                        ft = Format(t, text, w);
                        box = new Rect(t.Rtl ? t.X - w : t.X, t.Y, w, Math.Max(ft.Height, LeadingPx(st)));
                        break;
                    }
            }
            var g = text.Length == 0 ? System.Windows.Media.Geometry.Empty.Clone() : ft.BuildGeometry(new Point(0, 0));
            var place = PlacementOf(t, box);
            g.Transform = new MatrixTransform(place);
            g.Freeze();
            c.Geometry = g;
            c.Box = box;
        }
        catch
        {
            c.Geometry = System.Windows.Media.Geometry.Empty;
            c.Box = new Rect(t.X, t.Y, 1, 1);
        }
        return c;
    }

    /// <summary>The corners of the text's box on the artboard (to pick it, and to show where an empty text is).</summary>
    public static Rect Bounds(TextData t)
    {
        var box = LocalBox(t);
        var m = PlacementOf(t, box);
        var r = new Rect(0, 0, box.Width, box.Height);
        r.Transform(m);
        var g = Outline(t);
        if (!g.IsEmpty()) r.Union(g.Bounds);
        return r;
    }

    /// <summary>The fonts of the computer, by name (for the Character panel and the Control bar).</summary>
    public static IReadOnlyList<string> FontNames
    {
        get
        {
            if (_fonts != null) return _fonts;
            var en = System.Windows.Markup.XmlLanguage.GetLanguage("en-us");
            _fonts = Fonts.SystemFontFamilies
                .Select(f => f.FamilyNames.TryGetValue(en, out var n) ? n : f.Source)
                .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            return _fonts;
        }
    }

    private static List<string>? _fonts;

    /// <summary>The weights and styles a font has (Regular, Bold, Italic …): their names, OpenType weights and italic.</summary>
    public static IReadOnlyList<(string Name, int Weight, bool Italic)> FacesOf(string font)
    {
        var list = new List<(string, int, bool)>();
        try
        {
            var en = System.Windows.Markup.XmlLanguage.GetLanguage("en-us");
            foreach (var f in new FontFamily(font).FamilyTypefaces)
            {
                if (f.Stretch != FontStretches.Normal) continue;
                int w = f.Weight.ToOpenTypeWeight();
                bool it = f.Style != FontStyles.Normal;
                var name = f.AdjustedFaceNames.TryGetValue(en, out var n) ? n : $"{f.Weight}{(it ? " Italic" : "")}";
                if (!list.Any(x => x.Item2 == w && x.Item3 == it)) list.Add((name, w, it));
            }
        }
        catch { }
        if (list.Count == 0) list.Add(("Regular", 400, false));
        return list.OrderBy(x => x.Item3).ThenBy(x => x.Item2).ToList();
    }
}
