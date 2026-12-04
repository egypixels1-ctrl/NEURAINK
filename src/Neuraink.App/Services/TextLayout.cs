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

    public static Typeface TypefaceOf(TextStyle st) =>
        new(new FontFamily(string.IsNullOrWhiteSpace(st.Font) ? "Arial" : st.Font), st.Italic ? FontStyles.Italic : FontStyles.Normal,
            FontWeight.FromOpenTypeWeight(Math.Clamp(st.Weight, 1, 999)), FontStretches.Normal);

    public static CultureInfo CultureOf(string lang)
    {
        try { return CultureInfo.GetCultureInfo(lang switch { "en" => "en-US", "fa" => "fa-IR", "ur" => "ur-PK", "he" => "he-IL", _ => "ar-EG" }); }
        catch { return CultureInfo.InvariantCulture; }
    }

    public static double SizePx(TextStyle st) => Math.Max(1, st.Size) * PxPerPt;

    /// <summary>The distance between lines in pixels (Auto: 120 % of the size).</summary>
    public static double LeadingPx(TextStyle st) => (st.Leading > 0 ? st.Leading : st.Size * 1.2) * PxPerPt;

    private sealed class Cached
    {
        public string Key = "";
        public TextEngine.Layout Layout = new();
        public List<TextEngine.Piece> Pieces = [];
        public Geometry Outline = Geometry.Empty;
        public string PlaceKey = "";
    }

    private static readonly ConditionalWeakTable<TextData, Cached> _cache = new();

    /// <summary>The text laid out by NEURAINK's engine (kept until the text changes).</summary>
    public static TextEngine.Layout LayoutOf(TextData t) => Get(t).Layout;

    private static Cached Get(TextData t)
    {
        var c = _cache.GetOrCreateValue(t);
        // the matrix alone does not lay the text out again
        var m = t.Matrix;
        t.Matrix = null;
        string key;
        try { key = JsonSerializer.Serialize(t); }
        finally { t.Matrix = m; }
        if (c.Key != key)
        {
            c.Key = key;
            try
            {
                c.Layout = TextEngine.Build(t);
                c.Pieces = TextEngine.Pieces(c.Layout, t);
            }
            catch
            {
                c.Layout = new TextEngine.Layout { Box = new Rect(t.X, t.Y, 1, 1) };
                c.Pieces = [];
            }
            c.PlaceKey = "";
        }
        var place = m == null ? "" : string.Join(",", m);
        if (c.PlaceKey != place + "|" || c.Outline == Geometry.Empty)
        {
            c.PlaceKey = place + "|";
            var g = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var p in c.Pieces) g.Children.Add(p.Geometry);
            g.Transform = new MatrixTransform(PlacementOf(t, c.Layout.Box));
            g.Freeze();
            c.Outline = g;
        }
        return c;
    }

    /// <summary>The box the text is laid out in (before its matrix).</summary>
    public static Rect LocalBox(TextData t) => Get(t).Layout.Box;

    /// <summary>The outline of all of the text on the artboard (to hit, pick, frame and export it in one colour).</summary>
    public static Geometry Outline(TextData t) => Get(t).Outline;

    /// <summary>The text's parts on the artboard by fill (null: the text's own fill).</summary>
    public static List<(Geometry Geometry, string? Fill)> PiecesOf(TextData t)
    {
        var c = Get(t);
        var place = new MatrixTransform(PlacementOf(t, c.Layout.Box));
        place.Freeze();
        return c.Pieces.Select(p =>
        {
            var g = p.Geometry.Clone();
            g.Transform = place;
            g.Freeze();
            return (g, p.Fill);
        }).ToList<(Geometry, string?)>();
    }

    /// <summary>The text's matrix (identity when none).</summary>
    public static Matrix MatrixOf(TextData t) =>
        t.Matrix is { Length: 6 } m ? new Matrix(m[0], m[1], m[2], m[3], m[4], m[5]) : Matrix.Identity;

    public static void SetMatrix(TextData t, Matrix m) =>
        t.Matrix = m.IsIdentity ? null : [m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY];

    /// <summary>From the box's own units (its corner at 0, 0) to the artboard: the box's place, then the matrix.</summary>
    public static Matrix PlacementOf(TextData t, Rect box)
    {
        var m = Matrix.Identity;
        m.Translate(box.X, box.Y);
        m.Append(MatrixOf(t));
        return m;
    }

    /// <summary>The text's box on the artboard (to pick it, and to show where an empty text is).</summary>
    public static Rect Bounds(TextData t)
    {
        var c = Get(t);
        var box = c.Layout.Box;
        var r = new Rect(0, 0, Math.Max(1, box.Width), Math.Max(1, box.Height));
        r.Transform(PlacementOf(t, box));
        if (!c.Outline.IsEmpty()) r.Union(c.Outline.Bounds);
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
    private static readonly Dictionary<string, bool> _arabic = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The font has Arabic letters (ب) in its regular face (the font list's Arabic filter).</summary>
    public static bool HasArabic(string font)
    {
        lock (_arabic)
            if (_arabic.TryGetValue(font, out var known)) return known;
        bool has = false;
        try
        {
            var tf = new Typeface(new FontFamily(font), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            has = tf.TryGetGlyphTypeface(out var g) && g.CharacterToGlyphMap.ContainsKey(0x0628) && g.CharacterToGlyphMap.ContainsKey(0x0645);
        }
        catch { }
        lock (_arabic) _arabic[font] = has;
        return has;
    }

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
