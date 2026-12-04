using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using HarfBuzzSharp;
using Neuraink.Core;
using HbBuffer = HarfBuzzSharp.Buffer;
using HbFont = HarfBuzzSharp.Font;
using WpfGeometry = System.Windows.Media.Geometry;

namespace Neuraink.App.Services;

/// <summary>
/// NEURAINK's text engine. Each character is shaped by HarfBuzz (the Arabic letters joined, their marks placed, the font's
/// kerning and ligatures) in its own run's font and size, then laid out by us: lines broken, the bidirectional order of
/// Arabic with Latin words and numbers, the alignment, and every character's own settings — tracking, manual kerning, scale,
/// baseline shift, rotation, superscript, small capitals, its fill — down to a single haraka moved or coloured apart from its
/// letter. The result keeps, for the editor, where every character and every caret position is.
/// </summary>
public static class TextEngine
{
    public const double PxPerPt = 1 / 0.75;

    // ------------------------------------------------------------------ fonts
    /// <summary>A face ready to shape and draw: WPF's (its outlines, metrics, character map) and HarfBuzz's (shaping).</summary>
    public sealed class FontFace
    {
        public required GlyphTypeface Glyphs { get; init; }
        public required HbFont Hb { get; init; }
        public required int Upem { get; init; }
        public bool Has(int codepoint) => Glyphs.CharacterToGlyphMap.ContainsKey(codepoint);
    }

    private static readonly Dictionary<string, FontFace?> _faces = [];
    private static readonly Dictionary<string, (HbFont Font, int Upem)> _hbByFile = [];

    /// <summary>The face of a family, weight and italic (the nearest the family has).</summary>
    public static FontFace? FaceOf(string family, int weight, bool italic)
    {
        var key = $"{family}|{weight}|{italic}";
        if (_faces.TryGetValue(key, out var f)) return f;
        f = null;
        try
        {
            var tf = new Typeface(new FontFamily(family), italic ? FontStyles.Italic : FontStyles.Normal, FontWeight.FromOpenTypeWeight(Math.Clamp(weight, 1, 999)), FontStretches.Normal);
            if (tf.TryGetGlyphTypeface(out var gt) && gt.FontUri is { } uri)
            {
                var path = uri.IsFile ? uri.LocalPath : uri.ToString();
                int index = 0;
                if (!string.IsNullOrEmpty(uri.Fragment) && int.TryParse(uri.Fragment.TrimStart('#'), out var fi)) index = fi;
                var fileKey = path + "#" + index;
                if (!_hbByFile.TryGetValue(fileKey, out var hb))
                {
                    var blob = Blob.FromFile(path);
                    var face = new Face(blob, index);
                    int upem = face.UnitsPerEm;
                    var font = new HbFont(face);
                    font.SetFunctionsOpenType();
                    hb = (font, Math.Max(16, upem));
                    _hbByFile[fileKey] = hb;
                }
                f = new FontFace { Glyphs = gt, Hb = hb.Font, Upem = hb.Upem };
            }
        }
        catch { f = null; }
        _faces[key] = f;
        return f;
    }

    private static readonly string[] Fallbacks = ["Segoe UI", "Arial", "Tahoma", "Times New Roman", "Segoe UI Symbol", "Segoe UI Emoji"];

    /// <summary>The face that draws a character: the run's font, else the first fallback that has it.</summary>
    private static FontFace? FaceFor(TextStyle st, int cp)
    {
        var main = FaceOf(st.Font, st.Weight, st.Italic);
        if (main != null && (main.Has(cp) || IsControl(cp))) return main;
        foreach (var fb in Fallbacks)
        {
            var f = FaceOf(fb, st.Weight, st.Italic);
            if (f != null && f.Has(cp)) return f;
        }
        return main ?? FaceOf("Arial", 400, false);
    }

    private static bool IsControl(int cp) => cp < 0x20 || cp is 0x200C or 0x200D or 0x200E or 0x200F || cp is >= 0x202A and <= 0x202E;

    // ------------------------------------------------------------------ characters
    /// <summary>An Arabic (or Hebrew) mark: harakat, tanween, shadda, sukun, the dagger alef, Quranic marks.</summary>
    public static bool IsMark(char c) =>
        c is >= 'ؐ' and <= 'ؚ' or >= 'ً' and <= 'ٟ' or 'ٰ' or >= 'ۖ' and <= 'ۜ' or >= '۟' and <= 'ۤ'
          or >= 'ۧ' and <= 'ۨ' or >= '۪' and <= 'ۭ' or >= '֑' and <= 'ׇ' or >= '࣓' and <= 'ࣿ';

    private static bool IsRtlChar(char c) =>
        c is >= '֐' and <= 'ࣿ' or >= 'יִ' and <= '﷿' or >= 'ﹰ' and <= '﻿';

    private static bool IsLtrChar(char c) => char.IsLetter(c) && !IsRtlChar(c);
    private static bool IsDigit(char c) => c is >= '0' and <= '9' || c is >= '٠' and <= '٩' || c is >= '۰' and <= '۹';

    /// <summary>A character as drawn: capitals, small capitals, the chosen digits (one character for one: the indices stay).</summary>
    private static char Shown(char c, TextStyle st)
    {
        if (st.AllCaps || st.SmallCaps) c = char.ToUpperInvariant(c);
        if (c is >= '0' and <= '9' && st.Digits != "arabic") c = (char)((st.Digits == "persian" ? '۰' : '٠') + (c - '0'));
        return c;
    }

    /// <summary>The size a character is set in (superscript, subscript and synthesized small capitals are smaller).</summary>
    private static double EmOf(TextStyle st, char original)
    {
        double em = Math.Max(0.5, st.Size) * PxPerPt;
        if (st.Superscript || st.Subscript) em *= 0.583;
        if (st.SmallCaps && char.IsLower(original)) em *= 0.75;
        return em;
    }

    private static double ShiftOf(TextStyle st)
    {
        double em = Math.Max(0.5, st.Size) * PxPerPt;
        double up = st.Baseline * PxPerPt;
        if (st.Superscript) up += em * 0.333;
        if (st.Subscript) up -= em * 0.15;
        return up;
    }

    // ------------------------------------------------------------------ the result
    /// <summary>A glyph placed: its face, size, where its origin is (on the baseline), its scale and turn, the character it comes from.</summary>
    public sealed class Glyph
    {
        public required FontFace Face;
        public ushort Id;
        public double Em, X, Y, ScaleX = 1, ScaleY = 1, Rotation, Advance;
        public int Char;
        public bool Mark;
        public required TextStyle Style;
    }

    public sealed class Line
    {
        public int Start, End;            // its characters (End: after the last one, its line break not included)
        public double Top, Baseline, Height, Width, Ascent;
        public List<Glyph> Glyphs = [];
        /// <summary>Every character's left and right on the line (in visual order of their x), and whether it runs right to left.</summary>
        public Dictionary<int, (double X0, double X1, bool Rtl)> Chars = [];
        public bool ParagraphRtl;
        public double StartX, EndX;       // where the line's text begins and ends (an empty line: both at its alignment)
        /// <summary>Vertical type: each character's top and bottom down the column.</summary>
        public Dictionary<int, (double Top, double Bottom)>? VerticalTops;
    }

    public sealed class Layout
    {
        public List<Line> Lines = [];
        public Rect Box;                  // the text's box in its own place (before the matrix)
        public bool Overflow;             // area type: text that did not fit
    }

    /// <summary>The text laid out in its box (the box's corner at <see cref="Layout.Box"/>.X, Y): lines, glyphs, characters.</summary>
    public static Layout Build(TextData t)
    {
        var runs = TextRuns.Of(t);
        var styles = new TextStyle[t.Content.Length];
        foreach (var r in runs) for (int i = r.Start; i < r.Start + r.Length && i < styles.Length; i++) styles[i] = r.Style;
        var layout = new Layout();
        return t.Mode == "vertical" ? BuildVertical(t, styles, layout) : BuildHorizontal(t, styles, layout);
    }

    // ------------------------------------------------------------------ horizontal (point and area type)
    private sealed class Shaped
    {
        public required string Para;          // the paragraph's text
        public int Offset;                    // its first character in the whole text
        public required int[] Levels;
        public double[] Width = [];           // each character's width (its glyphs' advances, tracking, kerning)
        public List<Glyph>[] GlyphsOf = [];   // each character's glyphs, in visual order within its run
        public int[] RunOf = [];              // each character's run (for the visual order)
        public List<(int Start, int End, int Level)> Runs = [];
    }

    private static Layout BuildHorizontal(TextData t, TextStyle[] styles, Layout layout)
    {
        var text = t.Content;
        double maxWidth = t.Mode == "area" ? Math.Max(1, t.W) : double.PositiveInfinity;
        var lines = new List<Line>();
        int pos = 0;
        foreach (var para in text.Split('\n'))
        {
            var sh = Shape(t, para, pos, styles);
            // an empty paragraph keeps the style of the character before it (its line has that height)
            var lineStyle = styles.Length == 0 ? t.Style : styles[Math.Clamp(pos > 0 ? pos - 1 : 0, 0, styles.Length - 1)];
            BreakLines(sh, maxWidth, t.Rtl, lines, lineStyle);
            pos += para.Length + 1;
        }
        // the vertical places: the first baseline under the box's top by its tallest ascent, then line by line by the leading
        double y = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (i == 0) { l.Baseline = l.Ascent; l.Top = 0; }
            else { l.Baseline = lines[i - 1].Baseline + l.Height; l.Top = lines[i - 1].Baseline + (l.Height - l.Ascent); }
            y = l.Baseline + (l.Height - l.Ascent);
        }
        double width = t.Mode == "area" ? Math.Max(1, t.W) : Math.Max(1, lines.Count == 0 ? 1 : lines.Max(l => l.Width));
        double height = t.Mode == "area" ? Math.Max(1, t.H) : Math.Max(1, y);
        // the alignment
        foreach (var l in lines)
        {
            string a = t.Style.Align;
            double dx = a switch
            {
                "left" => 0,
                "center" => (width - l.Width) / 2,
                "justify" => l.ParagraphRtl ? width - l.Width : 0,
                _ => width - l.Width,
            };
            if (a == "justify" && l.End < LineParagraphEnd(text, l)) Justify(l, text, width);
            else if (dx != 0) Shift(l, dx);
            l.StartX += dx; l.EndX += dx;
        }
        if (t.Mode == "area" && t.H > 0)
        {
            int keep = lines.FindLastIndex(l => l.Baseline + (l.Height - l.Ascent) * 0.2 <= t.H + 0.5) + 1;
            if (keep < lines.Count) { layout.Overflow = true; lines.RemoveRange(Math.Max(1, keep), lines.Count - Math.Max(1, keep)); }
        }
        layout.Lines = lines;
        layout.Box = t.Mode == "area" ? new Rect(t.X, t.Y, width, height) : new Rect(t.Rtl ? t.X - width : t.X, t.Y, width, height);
        return layout;
    }

    private static int LineParagraphEnd(string text, Line l)
    {
        int i = text.IndexOf('\n', l.Start);
        return i < 0 ? text.Length : i;
    }

    private static void Shift(Line l, double dx)
    {
        foreach (var g in l.Glyphs) g.X += dx;
        foreach (var k in l.Chars.Keys.ToList()) { var c = l.Chars[k]; l.Chars[k] = (c.X0 + dx, c.X1 + dx, c.Rtl); }
    }

    /// <summary>Justify: the space between words grows so the line fills the width (the last line of a paragraph stays).</summary>
    private static void Justify(Line l, string text, double width)
    {
        var spaces = Enumerable.Range(l.Start, l.End - l.Start).Where(i => text[i] == ' ' && l.Chars.ContainsKey(i)).ToList();
        if (spaces.Count == 0) return;
        double extra = (width - l.Width) / spaces.Count;
        var order = l.Chars.OrderBy(c => c.Value.X0).Select(c => c.Key).ToList();
        double add = 0;
        var shift = new Dictionary<int, double>();
        foreach (var i in order) { shift[i] = add; if (text[i] == ' ') add += extra; }
        foreach (var g in l.Glyphs) if (shift.TryGetValue(g.Char, out var s)) g.X += s;
        foreach (var i in order) { var c = l.Chars[i]; l.Chars[i] = (c.X0 + shift[i], c.X1 + shift[i] + (text[i] == ' ' ? extra : 0), c.Rtl); }
        l.Width = width;
        l.EndX = l.StartX + width;
    }

    /// <summary>The bidirectional levels of a paragraph (a simplified Unicode Bidi: strong letters, numbers, neutrals between).</summary>
    private static int[] Levels(string p, bool rtl)
    {
        int n = p.Length, b = rtl ? 1 : 0;
        var kind = new char[n];   // R, L, N (neutral), M (a mark: as the character before it), D (digit)
        for (int i = 0; i < n; i++)
        {
            char c = p[i];
            kind[i] = IsMark(c) || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark ? 'M' : IsRtlChar(c) && !IsDigit(c) ? 'R' : IsDigit(c) ? 'D' : IsLtrChar(c) ? 'L' : 'N';
        }
        for (int i = 0; i < n; i++) if (kind[i] == 'M') kind[i] = i > 0 ? kind[i - 1] : (rtl ? 'R' : 'L');
        // digits: left to right (they keep their order), after an RTL letter as part of the RTL text around them
        var lv = new int[n];
        for (int i = 0; i < n; i++)
            lv[i] = kind[i] switch { 'R' => 1, 'L' => rtl ? 2 : 0, 'D' => rtl ? 2 : 0, _ => -1 };
        // neutrals: the level of their sides when both sides agree on the direction, else the paragraph's
        for (int i = 0; i < n; i++)
        {
            if (lv[i] >= 0) continue;
            int j = i;
            while (j < n && lv[j] < 0) j++;
            int left = i > 0 ? lv[i - 1] : b, right = j < n ? lv[j] : b;
            bool lOdd = (left & 1) == 1, rOdd = (right & 1) == 1;
            int level = lOdd == rOdd ? (lOdd ? 1 : rtl ? 2 : 0) : b;
            // numbers joined by a separator (1,000 or 12:30) stay one number
            if (left == right && kind.Skip(i).Take(j - i).All(k => k == 'N') && j - i == 1 && i > 0 && j < n && kind[i - 1] == 'D' && kind[j] == 'D' && ".,:/-".Contains(p[i])) level = left;
            for (int k = i; k < j; k++) lv[k] = level;
            i = j - 1;
        }
        return lv;
    }

    private static Shaped Shape(TextData t, string para, int offset, TextStyle[] styles)
    {
        int n = para.Length;
        var sh = new Shaped { Para = para, Offset = offset, Levels = Levels(para, t.Rtl), Width = new double[n], GlyphsOf = new List<Glyph>[n], RunOf = new int[n] };
        for (int i = 0; i < n; i++) sh.GlyphsOf[i] = [];
        if (n == 0) return sh;
        // the characters as shown (capitals, digits): one for one, so the clusters are the characters' indices
        var shown = new char[n];
        for (int i = 0; i < n; i++) shown[i] = Shown(para[i], styles[offset + i]);
        var shownText = new string(shown);
        // runs to shape: one level, one face, one size and the same shaping settings
        var faces = new FontFace?[n];
        for (int i = 0; i < n; i++)
        {
            int cp = char.IsHighSurrogate(shownText[i]) && i + 1 < n ? char.ConvertToUtf32(shownText[i], shownText[i + 1]) : shownText[i];
            faces[i] = IsMark(para[i]) && i > 0 ? faces[i - 1] : FaceFor(styles[offset + i], cp);
            if (char.IsLowSurrogate(shownText[i]) && i > 0) faces[i] = faces[i - 1];
        }
        string Key(int i)
        {
            var s = styles[offset + i];
            return $"{sh.Levels[i]}|{faces[i]?.GetHashCode()}|{EmOf(s, para[i]):0.###}|{s.Kerning}|{s.Ligatures}|{s.Lang}|{s.SmallCaps && char.IsLower(para[i])}";
        }
        int start = 0;
        for (int i = 1; i <= n; i++)
        {
            // a mark that only differs in paint or place stays with its letter (its joining and attachment unbroken)
            if (i < n && (Key(i) == Key(i - 1) || IsMark(para[i]) && sh.Levels[i] == sh.Levels[i - 1] && faces[i] == faces[i - 1])) continue;
            sh.Runs.Add((start, i, sh.Levels[start]));
            ShapeRun(sh, shownText, start, i, faces[start], styles, offset);
            start = i;
        }
        for (int r = 0; r < sh.Runs.Count; r++) for (int i = sh.Runs[r].Start; i < sh.Runs[r].End; i++) sh.RunOf[i] = r;
        return sh;
    }

    private static void ShapeRun(Shaped sh, string text, int start, int end, FontFace? face, TextStyle[] styles, int offset)
    {
        if (face == null) return;
        var st = styles[offset + start];
        double em = EmOf(st, sh.Para[start]);
        double unit = em / face.Upem;
        bool rtl = (sh.Levels[start] & 1) == 1;
        using var buf = new HbBuffer();
        buf.AddUtf16(text, start, end - start);
        buf.Direction = rtl ? Direction.RightToLeft : Direction.LeftToRight;
        buf.ClusterLevel = ClusterLevel.Characters;
        buf.Language = new Language(st.Lang switch { "en" => "en", "fa" => "fa", "ur" => "ur", "he" => "he", _ => "ar" });
        buf.GuessSegmentProperties();
        var feats = new List<Feature>();
        if (st.Kerning == "none") feats.Add(new Feature(Tag.Parse("kern"), 0u));
        if (!st.Ligatures) { feats.Add(new Feature(Tag.Parse("liga"), 0u)); feats.Add(new Feature(Tag.Parse("clig"), 0u)); }
        face.Hb.Shape(buf, feats.ToArray());
        var infos = buf.GlyphInfos;
        var poss = buf.GlyphPositions;
        for (int g = 0; g < infos.Length; g++)
        {
            int ci = (int)infos[g].Cluster;
            if (ci < start || ci >= end) ci = Math.Clamp(ci, start, end - 1);
            var cst = styles[offset + ci];
            double adv = poss[g].XAdvance * unit * Math.Max(1, cst.HScale) / 100;
            bool mark = IsMark(sh.Para[ci]) && Math.Abs(poss[g].XAdvance) < 1;
            var glyph = new Glyph
            {
                Face = face, Id = (ushort)infos[g].Codepoint, Em = em, Char = offset + ci, Mark = mark, Style = cst, Advance = adv,
                X = poss[g].XOffset * unit * Math.Max(1, cst.HScale) / 100, Y = -poss[g].YOffset * unit,
                ScaleX = Math.Max(1, cst.HScale) / 100, ScaleY = Math.Max(1, cst.VScale) / 100, Rotation = cst.Rotation,
            };
            // a haraka moved apart from its letter (right / up, in points)
            if (mark) { glyph.X += cst.MarkX * PxPerPt; glyph.Y -= cst.MarkY * PxPerPt; }
            sh.GlyphsOf[ci].Add(glyph);
            sh.Width[ci] += adv;
        }
        // tracking and manual kerning: after each character (not after a mark: it sits on its letter)
        for (int i = start; i < end; i++)
        {
            var cst = styles[offset + i];
            if (IsMark(sh.Para[i]) || sh.Para[i] == '\r') continue;
            double emc = Math.Max(0.5, cst.Size) * PxPerPt;
            sh.Width[i] += (cst.Tracking + cst.Kern) / 1000 * emc;
        }
    }

    /// <summary>The paragraph broken into lines that fit the width (after the spaces; a word longer than the line: anywhere).</summary>
    private static void BreakLines(Shaped sh, double maxWidth, bool rtl, List<Line> lines, TextStyle lineStyle)
    {
        int n = sh.Para.Length;
        int start = 0;
        while (true)
        {
            int end = n;
            if (!double.IsInfinity(maxWidth))
            {
                double w = 0;
                int lastBreak = -1;
                for (int i = start; i < n; i++)
                {
                    if (sh.Para[i] != ' ' && w + sh.Width[i] > maxWidth + 0.01 && i > start)
                    {
                        end = lastBreak > start ? lastBreak : i;
                        break;
                    }
                    w += sh.Width[i];
                    if (sh.Para[i] == ' ' || sh.Para[i] == '-' || sh.Para[i] == '​') lastBreak = i + 1;
                }
            }
            lines.Add(PlaceLine(sh, start, end, rtl, lineStyle));
            if (end >= n) break;
            start = end;
        }
    }

    /// <summary>A line's glyphs set left to right in their visual order (the runs of the bidirectional text reordered).</summary>
    private static Line PlaceLine(Shaped sh, int start, int end, bool rtl, TextStyle lineStyle)
    {
        var line = new Line { Start = sh.Offset + start, End = sh.Offset + end, ParagraphRtl = rtl };
        // the pieces of runs on this line, then the standard reordering (L2): from the highest level down to the lowest odd one
        var pieces = new List<(int Start, int End, int Level)>();
        foreach (var r in sh.Runs)
        {
            int a = Math.Max(r.Start, start), b = Math.Min(r.End, end);
            if (b > a) pieces.Add((a, b, r.Level));
        }
        // trailing spaces of a wrapped line: at its end in the paragraph's direction (they do not count in its width)
        int maxLevel = pieces.Count == 0 ? 0 : pieces.Max(p => p.Level);
        int minOdd = pieces.Where(p => (p.Level & 1) == 1).Select(p => p.Level).DefaultIfEmpty(int.MaxValue).Min();
        var order = pieces.ToList();
        for (int lv = maxLevel; lv >= Math.Min(minOdd, maxLevel + 1) && lv >= 1; lv--)
        {
            for (int i = 0; i < order.Count;)
            {
                if (order[i].Level < lv) { i++; continue; }
                int j = i;
                while (j < order.Count && order[j].Level >= lv) j++;
                order.Reverse(i, j - i);
                i = j;
            }
        }
        double x = 0, ascent = 0, height = 0;
        void Measure(TextStyle st, FontFace? face)
        {
            double em = Math.Max(0.5, st.Size) * PxPerPt;
            ascent = Math.Max(ascent, (face?.Glyphs.Baseline ?? 0.9) * em * st.VScale / 100 + Math.Max(0, ShiftOf(st)));
            height = Math.Max(height, (st.Leading > 0 ? st.Leading : st.Size * 1.2) * PxPerPt);
        }
        foreach (var p in order)
        {
            bool prtl = (p.Level & 1) == 1;
            // within a piece, the characters in visual order (right to left: from its last one), as HarfBuzz gave the glyphs
            var idx = Enumerable.Range(p.Start, p.End - p.Start);
            if (prtl) idx = idx.Reverse();
            foreach (var i in idx)
            {
                double x0 = x, pen = x;
                foreach (var g in sh.GlyphsOf[i])
                {
                    line.Glyphs.Add(new Glyph
                    {
                        Face = g.Face, Id = g.Id, Em = g.Em, Char = g.Char, Mark = g.Mark, Style = g.Style, Advance = g.Advance,
                        X = pen + g.X, Y = g.Y, ScaleX = g.ScaleX, ScaleY = g.ScaleY, Rotation = g.Rotation,
                    });
                    pen += g.Advance;
                }
                x = x0 + sh.Width[i];
                line.Chars[sh.Offset + i] = (x0, x, prtl);
                if (sh.GlyphsOf[i].Count > 0) Measure(sh.GlyphsOf[i][0].Style, sh.GlyphsOf[i][0].Face);
            }
        }
        // an empty line (an empty paragraph): the size of the style there
        if (height == 0) Measure(lineStyle, FaceOf(lineStyle.Font, lineStyle.Weight, lineStyle.Italic));
        // the vertical place of each glyph: its baseline shift (superscript, subscript, Baseline Shift)
        foreach (var g in line.Glyphs) g.Y -= ShiftOf(g.Style);
        // the line's width without its trailing spaces (right to left: they are at its visual left)
        double trailing = 0;
        for (int i = end - 1; i >= start && sh.Para[i] == ' '; i--) trailing += sh.Width[i];
        line.Width = Math.Max(0, x - trailing);
        if (rtl && trailing > 0) Shift(line, -trailing);
        line.Ascent = ascent;
        line.Height = height;
        line.StartX = rtl ? line.Width : 0;
        line.EndX = rtl ? 0 : line.Width;
        return line;
    }

    // ------------------------------------------------------------------ vertical type
    private static Layout BuildVertical(TextData t, TextStyle[] styles, Layout layout)
    {
        var lines = new List<Line>();
        double y = 0, col = 0;
        var text = t.Content;
        var e = StringInfo.GetTextElementEnumerator(text);
        var line = new Line { Start = 0, End = text.Length };
        var tops = new Dictionary<int, (double Top, double Bottom)>();
        while (e.MoveNext())
        {
            int i = e.ElementIndex;
            var el = (string)e.Current;
            if (el == "\n" || el == "\r") continue;
            var st = styles[i];
            double em = EmOf(st, text[i]);
            var face = FaceFor(st, char.ConvertToUtf32(el, 0));
            if (face == null) continue;
            var sh = new Shaped { Para = el, Offset = i, Levels = new int[el.Length], Width = new double[el.Length], GlyphsOf = new List<Glyph>[el.Length], RunOf = new int[el.Length] };
            for (int k = 0; k < el.Length; k++) sh.GlyphsOf[k] = [];
            var shown = new string(el.Select((c, k) => Shown(c, styles[i + k])).ToArray());
            ShapeRun(sh, shown, 0, el.Length, face, styles, i);
            double w = sh.Width.Sum();
            double lead = (st.Leading > 0 ? st.Leading : st.Size * 1.2) * PxPerPt;
            double baseline = y + face.Glyphs.Baseline * em;
            col = Math.Max(col, w);
            double x = 0;
            for (int k = 0; k < el.Length; k++)
                foreach (var g in sh.GlyphsOf[k])
                {
                    g.X += x - w / 2; g.Y += baseline - ShiftOf(st);
                    line.Glyphs.Add(g);
                    x += g.Advance;
                }
            line.Chars[i] = (-w / 2, w / 2, false);
            // where the character is down the column (the caret of vertical type goes by it)
            tops[i] = (y, y + lead);
            y += lead;
        }
        double width = Math.Max(col, Math.Max(0.5, t.Style.Size) * PxPerPt);
        foreach (var g in line.Glyphs) g.X += width / 2;
        foreach (var k in line.Chars.Keys.ToList()) { var c = line.Chars[k]; line.Chars[k] = (c.X0 + width / 2, c.X1 + width / 2, false); }
        line.Height = y; line.Width = width; line.Baseline = 0; line.Top = 0;
        line.VerticalTops = tops;
        lines.Add(line);
        layout.Lines = lines;
        layout.Box = new Rect(t.X - width / 2, t.Y, width, Math.Max(y, Math.Max(0.5, t.Style.Size) * PxPerPt * 1.2));
        return layout;
    }

    // ------------------------------------------------------------------ drawing
    /// <summary>A painted part of a text: the outlines of its glyphs of one fill (null: the text's own fill).</summary>
    public sealed record Piece(WpfGeometry Geometry, string? Fill);

    /// <summary>The glyphs' outlines in the box's own units (its corner at 0, 0), grouped by fill; underlines and strikes too.</summary>
    public static List<Piece> Pieces(Layout layout, TextData t)
    {
        var groups = new Dictionary<string, GeometryGroup>();
        GeometryGroup Group(string? fill)
        {
            var k = fill ?? "";
            if (!groups.TryGetValue(k, out var g)) { g = new GeometryGroup { FillRule = FillRule.Nonzero }; groups[k] = g; }
            return g;
        }
        foreach (var line in layout.Lines)
        {
            foreach (var gl in line.Glyphs)
            {
                if (char.IsWhiteSpace(t.Content.ElementAtOrDefault(gl.Char))) continue;
                WpfGeometry? outline;
                try { outline = gl.Face.Glyphs.GetGlyphOutline(gl.Id, gl.Em, gl.Em); } catch { outline = null; }
                if (outline == null || outline.IsEmpty()) continue;
                var m = Matrix.Identity;
                m.Scale(gl.ScaleX, gl.ScaleY);
                if (gl.Rotation != 0)
                {
                    // a character turns about the middle of its own box
                    double cx = gl.Advance / 2, cy = -gl.Em * 0.35;
                    m.RotateAt(-gl.Rotation, cx, cy);
                }
                m.Translate(gl.X, line.Baseline + gl.Y);
                var g = outline.Clone();
                g.Transform = new MatrixTransform(m);
                var fill = gl.Mark && gl.Style.MarkFill != null ? gl.Style.MarkFill : gl.Style.Fill;
                if (fill == "none") continue;
                Group(fill).Children.Add(g);
            }
            // underline and strikethrough, run by run along the line
            foreach (var deco in new[] { "u", "s" })
            {
                var chars = line.Chars.Where(c => c.Key < t.Content.Length && TextRuns.StyleAt(t, c.Key) is var st && (deco == "u" ? st.Underline : st.Strike))
                                      .OrderBy(c => c.Value.X0).ToList();
                if (chars.Count == 0) continue;
                double x0 = chars[0].Value.X0, x1 = chars[0].Value.X1;
                var st0 = TextRuns.StyleAt(t, chars[0].Key);
                void Bar()
                {
                    var face = FaceOf(st0.Font, st0.Weight, st0.Italic);
                    double em = Math.Max(0.5, st0.Size) * PxPerPt;
                    double thick = Math.Max(0.6, (face?.Glyphs.UnderlineThickness ?? 0.05) * em);
                    double y = deco == "u" ? line.Baseline - (face?.Glyphs.UnderlinePosition ?? -0.1) * em : line.Baseline - (face?.Glyphs.StrikethroughPosition ?? 0.3) * em;
                    Group(st0.Fill).Children.Add(new RectangleGeometry(new Rect(x0, y - thick / 2, Math.Max(0, x1 - x0), thick)));
                }
                for (int k = 1; k < chars.Count; k++)
                {
                    if (Math.Abs(chars[k].Value.X0 - x1) < 0.5) { x1 = chars[k].Value.X1; continue; }
                    Bar();
                    x0 = chars[k].Value.X0; x1 = chars[k].Value.X1; st0 = TextRuns.StyleAt(t, chars[k].Key);
                }
                Bar();
            }
        }
        return groups.Select(kv => { kv.Value.Freeze(); return new Piece(kv.Value, kv.Key.Length == 0 ? null : kv.Key); }).ToList();
    }
}
