using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neuraink.Core;

/// <summary>A calligraphic brush tip (like an Illustrator calligraphic brush): size in picture pixels, angle in degrees, roundness 0–1.</summary>
public sealed class BrushTip
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("size")] public double Size { get; set; } = 24;
    [JsonPropertyName("angle")] public double Angle { get; set; } = 70;
    [JsonPropertyName("roundness")] public double Roundness { get; set; } = 0.2;
    /// <summary>How opaque the strokes look while drawing (display only; saved letters are always solid black).</summary>
    [JsonPropertyName("opacity")] public double Opacity { get; set; } = 1;
    /// <summary>Automatic tarteesh: every stroke drawn with this brush ends in a point (like a tapered Procreate brush).</summary>
    [JsonPropertyName("taper")] public bool AutoTaper { get; set; }
    /// <summary>Tarteesh of new strokes: length (picture pixels), fullness and bend of the cut (see <see cref="Taper"/>).</summary>
    [JsonPropertyName("taper_len")] public double TaperLength { get; set; } = Taper.DefaultLength;
    [JsonPropertyName("taper_fill")] public double TaperFill { get; set; } = Taper.DefaultFill;
    [JsonPropertyName("taper_bend")] public double TaperBend { get; set; } = Taper.DefaultBend;
    /// <summary>The Brushes list: the group it is in (its id), and the place it is pinned to (Pin) — neither is copied to strokes.</summary>
    [JsonPropertyName("group")] public string? Group { get; set; }
    [JsonPropertyName("pin")] public int? Pin { get; set; }
    public BrushTip Copy() => new()
    {
        Name = Name, Size = Size, Angle = Angle, Roundness = Roundness, Opacity = Opacity,
        AutoTaper = AutoTaper, TaperLength = TaperLength, TaperFill = TaperFill, TaperBend = TaperBend,
    };

    /// <summary>Roundness of every new brush (6 %).</summary>
    public const double DefaultRoundness = 0.06;

    /// <summary>The starting Brushes list: round, then flat nibs from 45° to 136°.</summary>
    public static List<BrushTip> Defaults()
    {
        var list = new List<BrushTip> { new() { Name = "Round", Size = 20, Angle = 0, Roundness = 1 } };
        foreach (var a in new[] { 45, 50, 55, 60, 65, 70, 75, 80, 85, 90, 136 })
            list.Add(new BrushTip { Name = "Calligraphic", Size = 20, Angle = a, Roundness = DefaultRoundness });
        return list;
    }
}

/// <summary>A region drawn on a piece: a letter body, its dots, or an ornament / frame / signature to exclude.</summary>
public sealed class Segment
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "letter";   // letter | dots | exclude | stroke | diacritic (linguistic tashkeel, per letter) | ornament (decoration)
    [JsonPropertyName("chip")] public int Chip { get; set; } = -1;            // index of the letter in the text
    [JsonPropertyName("letter")] public string Letter { get; set; } = "";
    [JsonPropertyName("form")] public string Form { get; set; } = "";
    [JsonPropertyName("points")] public List<double[]> Points { get; set; } = [];
    /// <summary>The pen path (Illustrator style): per anchor x, y, in-handle x, y, out-handle x, y. Empty for older regions.</summary>
    [JsonPropertyName("bezier")] public List<double[]>? Bezier { get; set; }
    /// <summary>Brush strokes (kind stroke / ornament): the tip and the path as x, y, pressure — in the order they were drawn.</summary>
    [JsonPropertyName("brush")] public BrushTip? Brush { get; set; }
    /// <summary>Raw points as drawn (no smoothing): x, y, pressure (0 = mouse), milliseconds since the stroke began.</summary>
    [JsonPropertyName("stroke")] public List<double[]>? Stroke { get; set; }
    /// <summary>
    /// Brush strokes: the path rebuilt from a few smooth Bézier curves when the stroke ended (like the Illustrator Paintbrush):
    /// per curve x0, y0, x1, y1, x2, y2, x3, y3, pressure at the start, pressure at the end.
    /// </summary>
    [JsonPropertyName("fit")] public List<double[]>? Fit { get; set; }
    /// <summary>
    /// The hand exactly as it moved, when <see cref="Stroke"/> no longer is: the stroke followed StreamLine (live smoothing),
    /// or was edited afterwards (anchors dragged, a part redrawn). Same format as <see cref="Stroke"/>.
    /// </summary>
    [JsonPropertyName("raw")] public List<double[]>? Raw { get; set; }
    /// <summary>Brush strokes: the StreamLine used while drawing (0 … 100 %).</summary>
    [JsonPropertyName("streamline")] public int StreamLine { get; set; }
    /// <summary>
    /// Brush strokes cut with the Scissors / Knife: the stroke they come from (its order when it was drawn whole) and where the
    /// piece starts along it (in pixels). The pieces of one stroke go to the letters in this order.
    /// </summary>
    [JsonPropertyName("cut_from")] public int CutFrom { get; set; }
    [JsonPropertyName("cut_pos")] public double CutPos { get; set; }
    /// <summary>The letter was chosen by the user (right click): the automatic assignment leaves it as it is.</summary>
    [JsonPropertyName("manual")] public bool Manual { get; set; }
    /// <summary>Brush strokes: built point by point with the Curvature tool (not a movement of the hand).</summary>
    [JsonPropertyName("built")] public bool Built { get; set; }
    /// <summary>Brush strokes: edited after drawing (anchors or a redrawn part).</summary>
    [JsonPropertyName("edited")] public bool Edited { get; set; }
    /// <summary>Brush strokes: the smoothing used (0 accurate … 4 smooth); the raw points stay as drawn.</summary>
    [JsonPropertyName("fidelity")] public int Fidelity { get; set; } = 4;
    /// <summary>Brush strokes: their order in the piece (1, 2, 3 …) — the calligrapher's sequence.</summary>
    [JsonPropertyName("order")] public int Order { get; set; }
    /// <summary>Layers panel: the layer (0 until placed), a group it belongs to, its own name, and whether it is hidden or locked.
    /// Only for organising the work: what a drawing teaches the model does not depend on them.</summary>
    [JsonPropertyName("layer")] public int Layer { get; set; }
    [JsonPropertyName("group")] public int? Group { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("hidden")] public bool Hidden { get; set; }
    [JsonPropertyName("locked")] public bool Locked { get; set; }
    /// <summary>Brush strokes: the tarteesh (pointed end) of the stroke; null when it ends with the plain nib.</summary>
    [JsonPropertyName("taper")] public Taper? Taper { get; set; }
    /// <summary>How opaque the drawing shows (the Opacity of the studio's bar, like Illustrator's); null = fully. Display and
    /// exported files only: the letters the model learns from are always solid.</summary>
    [JsonPropertyName("opacity")] public double? Opacity { get; set; }
    /// <summary>Design Mode: the fill (#RRGGBB, or "none"); null = black. The training data is always black.</summary>
    [JsonPropertyName("fill")] public string? Fill { get; set; }
    /// <summary>Design Mode: the stroke round the outline (#RRGGBB); null = none; its weight in points.</summary>
    [JsonPropertyName("stroke_color")] public string? StrokeColor { get; set; }
    [JsonPropertyName("stroke_width")] public double? StrokeWidth { get; set; }
    /// <summary>A text of the Type tools (kind "text"): never training data — shown, saved and exported only.</summary>
    [JsonPropertyName("text_obj")] public TextData? TextObj { get; set; }
    /// <summary>A closed shape drawn with a Shape tool (rectangle, rounded, ellipse, polygon, star): its curves (<see cref="Fit"/>)
    /// close on themselves and the inside is filled, instead of the nib running along them. Null for a brush stroke.</summary>
    [JsonPropertyName("shape")] public string? Shape { get; set; }
    [JsonIgnore] public bool Filled => Shape != null;
    [JsonPropertyName("entry")] public double[]? Entry { get; set; }
    [JsonPropertyName("exit")] public double[]? Exit { get; set; }
    [JsonPropertyName("entrySkipped")] public bool EntrySkipped { get; set; }
    [JsonPropertyName("exitSkipped")] public bool ExitSkipped { get; set; }
}

/// <summary>The segmentation of one piece (annotations\00042.json). Same format as the first browser version.</summary>
public sealed class Annotation
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("state")] public string State { get; set; } = "";       // done | partial | rejected
    [JsonPropertyName("segments")] public List<Segment> Segments { get; set; } = [];
    /// <summary>Guides dragged from the rulers (like Illustrator): horizontal ones (y) and vertical ones (x), in pixels.</summary>
    [JsonPropertyName("guides_h")] public List<double> GuidesH { get; set; } = [];
    [JsonPropertyName("guides_v")] public List<double> GuidesV { get; set; } = [];
    /// <summary>The names given to groups in the Layers panel (by the group's number).</summary>
    [JsonPropertyName("group_names")] public Dictionary<string, string> GroupNames { get; set; } = [];
    /// <summary>The layers of the Layers panel, top first (like Illustrator); one "Layer 1" when there are none.</summary>
    [JsonPropertyName("layers")] public List<LayerInfo> Layers { get; set; } = [];
    [JsonPropertyName("savedAt")] public string SavedAt { get; set; } = "";
    /// <summary>Data format of this file (see <see cref="DataVersion.Schema"/>).</summary>
    [JsonPropertyName("schema")] public int Schema { get; set; }
    /// <summary>NEURAINK version that saved it (its drawing engine: brush geometry, pressure, export).</summary>
    [JsonPropertyName("engine")] public string Engine { get; set; } = "";
    /// <summary>train | test — test pieces are never used for training: they measure the model objectively.</summary>
    [JsonPropertyName("split")] public string Split { get; set; } = "";
}

/// <summary>Versions written with every saved sample, so samples made by an older engine can be found and re-processed.</summary>
public static class DataVersion
{
    /// <summary>1: polygons (browser version) · 2: + pen Bézier, brush strokes (x, y, pressure, ms), order, tashkeel, versions, split
    /// · 3: + stroke fidelity (smoothing) · 4: + fitted Bézier curves per stroke, artboards (handwritten pieces)
    /// · 5: strokes fitted as a smooth spline, StreamLine, raw hand kept apart from an edited stroke
    /// · 6: strokes fitted with few curves, corners kept (shrink-free smoothing + Schneider); tarteesh (tapered ends).</summary>
    public const int Schema = 6;
    public static string Engine { get; set; } = "0.0.0";

    /// <summary>
    /// About one piece in ten goes to the test set, chosen by its text (the same name never lands in both sets),
    /// and stable: the same text always gets the same answer.
    /// </summary>
    public static string SplitFor(string text)
    {
        uint h = 2166136261;
        foreach (var c in Arabic.Clean(text ?? "").Replace(" ", "")) { h ^= c; h *= 16777619; }
        return h % 10 == 0 ? "test" : "train";
    }
}

public sealed class AnnotationStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Folder { get; }
    private readonly Dictionary<int, string> _states = [];

    public AnnotationStore(string folder)
    {
        Folder = folder;
        try
        {
            Directory.CreateDirectory(Folder);
            foreach (var f in Directory.EnumerateFiles(Folder, "*.json"))
            {
                if (!int.TryParse(Path.GetFileNameWithoutExtension(f), out var id)) continue;
                var a = Read(f);
                // "rejected" (Reject is gone — Delete took its place): to do again
                if (a != null) _states[id] = string.IsNullOrEmpty(a.State) ? "done" : a.State == "rejected" ? "" : a.State;
            }
        }
        catch { }
    }

    private string PathOf(int id) => Path.Combine(Folder, $"{id:00000}.json");

    /// <summary>"" (not segmented), done, partial or rejected.</summary>
    public string State(int id) => _states.GetValueOrDefault(id, "");
    public bool IsSegmented(int id) => State(id) is "done" or "partial";
    public IEnumerable<int> Ids => _states.Keys;
    public int CountSegmented => _states.Values.Count(s => s is "done" or "partial");
    public int CountRejected => _states.Values.Count(s => s == "rejected");

    public Annotation? Load(int id) => Read(PathOf(id));

    private static Annotation? Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Annotation>(File.ReadAllText(path), Json) : null; }
        catch { return null; }
    }

    public void Save(Annotation a)
    {
        Directory.CreateDirectory(Folder);
        a.SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        a.Schema = DataVersion.Schema;
        a.Engine = DataVersion.Engine;
        if (string.IsNullOrEmpty(a.Split)) a.Split = DataVersion.SplitFor(a.Text);
        var path = PathOf(a.Id);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(a, Json));
        File.Move(tmp, path, overwrite: true);
        _states[a.Id] = a.State;
    }

    public void Delete(int id)
    {
        try { File.Delete(PathOf(id)); } catch { }
        _states.Remove(id);
    }
}

/// <summary>A layer of the Layers panel.</summary>
public sealed class LayerInfo
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("hidden")] public bool Hidden { get; set; }
    [JsonPropertyName("locked")] public bool Locked { get; set; }
    /// <summary>Its colour in the panel and on the selection (Illustrator's layer colours, in turn).</summary>
    [JsonPropertyName("color")] public string Color { get; set; } = "#4F80FF";

    public static readonly string[] Colors = ["#4F80FF", "#FF4F4F", "#4FFF4F", "#4F4FFF", "#FFFF4F", "#FF4FFF", "#4FFFFF", "#808080"];
}

/// <summary>
/// A text written with the Type tools: point type (from a click), area type (in a box dragged, or in a closed shape), or
/// vertical type. Laid out from <see cref="X"/>, <see cref="Y"/> (point: the start of the line — its right end for right-to-left;
/// area: the box's corner), then moved, scaled and turned by <see cref="Matrix"/>. Its characters are styled in runs
/// (<see cref="Spans"/>): a word, a letter or a single haraka can have a font, size, colour … of its own.
/// </summary>
public sealed class TextData
{
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    /// <summary>point · area · vertical</summary>
    [JsonPropertyName("mode")] public string Mode { get; set; } = "point";
    [JsonPropertyName("rtl")] public bool Rtl { get; set; } = true;
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    /// <summary>Area type: the box's size.</summary>
    [JsonPropertyName("w")] public double W { get; set; }
    [JsonPropertyName("h")] public double H { get; set; }
    /// <summary>m11, m12, m21, m22, dx, dy (null: none).</summary>
    [JsonPropertyName("matrix")] public double[]? Matrix { get; set; }
    /// <summary>The paragraph's settings (alignment), and the characters' style where no run says otherwise.</summary>
    [JsonPropertyName("style")] public TextStyle Style { get; set; } = new();
    /// <summary>The characters' styles, run by run (null: all of them in <see cref="Style"/>).</summary>
    [JsonPropertyName("spans")] public List<TextSpan>? Spans { get; set; }
}

/// <summary>A run of characters with one style.</summary>
public sealed class TextSpan
{
    [JsonPropertyName("start")] public int Start { get; set; }
    [JsonPropertyName("length")] public int Length { get; set; }
    [JsonPropertyName("style")] public TextStyle Style { get; set; } = new();
}

/// <summary>The Character / Paragraph settings (Illustrator's), of a run of characters or of a text.</summary>
public sealed class TextStyle
{
    [JsonPropertyName("font")] public string Font { get; set; } = "Arial";
    [JsonPropertyName("weight")] public int Weight { get; set; } = 400;
    [JsonPropertyName("italic")] public bool Italic { get; set; }
    /// <summary>The size in points.</summary>
    [JsonPropertyName("size")] public double Size { get; set; } = 24;
    /// <summary>The distance between lines in points (0: Auto, 120 % of the size).</summary>
    [JsonPropertyName("leading")] public double Leading { get; set; }
    /// <summary>Tracking: space added after each character, in thousandths of an em.</summary>
    [JsonPropertyName("tracking")] public double Tracking { get; set; }
    /// <summary>Kerning: auto (the font's pairs) · optical · metrics · none.</summary>
    [JsonPropertyName("kerning")] public string Kerning { get; set; } = "auto";
    /// <summary>Manual kerning after this character, in thousandths of an em (Alt+← / Alt+→ between two letters).</summary>
    [JsonPropertyName("kern")] public double Kern { get; set; }
    [JsonPropertyName("hscale")] public double HScale { get; set; } = 100;
    [JsonPropertyName("vscale")] public double VScale { get; set; } = 100;
    /// <summary>Baseline shift in points (up).</summary>
    [JsonPropertyName("baseline")] public double Baseline { get; set; }
    /// <summary>Character rotation in degrees (each character turns on its own).</summary>
    [JsonPropertyName("rotation")] public double Rotation { get; set; }
    [JsonPropertyName("underline")] public bool Underline { get; set; }
    [JsonPropertyName("strike")] public bool Strike { get; set; }
    [JsonPropertyName("caps")] public bool AllCaps { get; set; }
    [JsonPropertyName("smallcaps")] public bool SmallCaps { get; set; }
    [JsonPropertyName("super")] public bool Superscript { get; set; }
    [JsonPropertyName("sub")] public bool Subscript { get; set; }
    [JsonPropertyName("ligatures")] public bool Ligatures { get; set; } = true;
    /// <summary>ar · en · fa · ur · he</summary>
    [JsonPropertyName("lang")] public string Lang { get; set; } = "ar";
    /// <summary>arabic (0123) · hindi (٠١٢٣) · persian (۰۱۲۳)</summary>
    [JsonPropertyName("digits")] public string Digits { get; set; } = "arabic";
    /// <summary>The characters' fill (#RRGGBB, "none"); null: the text's fill.</summary>
    [JsonPropertyName("fill")] public string? Fill { get; set; }
    /// <summary>The harakat (fatha, damma, kasra, shadda …): their own fill (null: the letters'), and where they sit
    /// apart from their letter (points: right / up).</summary>
    [JsonPropertyName("mark_fill")] public string? MarkFill { get; set; }
    [JsonPropertyName("mark_x")] public double MarkX { get; set; }
    [JsonPropertyName("mark_y")] public double MarkY { get; set; }
    /// <summary>The paragraph: left · center · right · justify.</summary>
    [JsonPropertyName("align")] public string Align { get; set; } = "right";

    public TextStyle Copy() => (TextStyle)MemberwiseClone();

    /// <summary>The same character settings (the paragraph's alignment aside).</summary>
    public bool SameChars(TextStyle o) =>
        Font == o.Font && Weight == o.Weight && Italic == o.Italic && Size == o.Size && Leading == o.Leading && Tracking == o.Tracking &&
        Kerning == o.Kerning && Kern == o.Kern && HScale == o.HScale && VScale == o.VScale && Baseline == o.Baseline && Rotation == o.Rotation &&
        Underline == o.Underline && Strike == o.Strike && AllCaps == o.AllCaps && SmallCaps == o.SmallCaps && Superscript == o.Superscript &&
        Subscript == o.Subscript && Ligatures == o.Ligatures && Lang == o.Lang && Digits == o.Digits && Fill == o.Fill && MarkFill == o.MarkFill &&
        MarkX == o.MarkX && MarkY == o.MarkY;
}

/// <summary>
/// Editing on style runs: what each character looks like, typing (the new text takes the style of the character before it,
/// or the style chosen for the caret), deleting, and styling a range (runs split and merged again).
/// </summary>
public static class TextRuns
{
    /// <summary>The runs of a text, whole and in order (one run of <see cref="TextData.Style"/> when it has none).</summary>
    public static List<TextSpan> Of(TextData t)
    {
        var len = t.Content.Length;
        var list = new List<TextSpan>();
        int at = 0;
        foreach (var s in (t.Spans ?? []).OrderBy(s => s.Start))
        {
            int start = Math.Max(at, s.Start), end = Math.Min(len, s.Start + s.Length);
            if (start > at) list.Add(new TextSpan { Start = at, Length = start - at, Style = t.Style.Copy() });
            if (end > start) { list.Add(new TextSpan { Start = start, Length = end - start, Style = s.Style }); at = end; }
        }
        if (at < len || list.Count == 0) list.Add(new TextSpan { Start = at, Length = len - at, Style = list.Count > 0 ? list[^1].Style.Copy() : t.Style.Copy() });
        return list;
    }

    /// <summary>The style of character <paramref name="i"/> (at the end: of the last one).</summary>
    public static TextStyle StyleAt(TextData t, int i)
    {
        var runs = Of(t);
        foreach (var r in runs) if (i >= r.Start && i < r.Start + r.Length) return r.Style;
        return runs.Count > 0 ? runs[^1].Style : t.Style;
    }

    /// <summary>The style typed text takes at a caret: the character before it (Illustrator's rule), else the first.</summary>
    public static TextStyle InsertionStyle(TextData t, int start, int end)
    {
        if (end > start) return StyleAt(t, start).Copy();
        return StyleAt(t, Math.Max(0, start - 1)).Copy();
    }

    /// <summary>Equal neighbours merged, empty runs dropped; the runs written back (none when one style covers it all).</summary>
    public static void Normalize(TextData t, List<TextSpan> runs)
    {
        var outList = new List<TextSpan>();
        foreach (var r in runs.Where(r => r.Length > 0).OrderBy(r => r.Start))
        {
            if (outList.Count > 0 && outList[^1].Style.SameChars(r.Style) && outList[^1].Start + outList[^1].Length == r.Start) outList[^1].Length += r.Length;
            else outList.Add(new TextSpan { Start = r.Start, Length = r.Length, Style = r.Style.Copy() });
        }
        if (outList.Count == 0) { t.Spans = null; return; }
        // the text's own style follows its first run (what a new text and an empty one show)
        var align = t.Style.Align;
        if (outList.Count == 1) { t.Style = outList[0].Style.Copy(); t.Style.Align = align; t.Spans = null; return; }
        t.Spans = outList;
    }

    /// <summary><paramref name="text"/> typed over <paramref name="start"/>..<paramref name="end"/>, in <paramref name="style"/>.</summary>
    public static void Replace(TextData t, int start, int end, string text, TextStyle style)
    {
        start = Math.Clamp(start, 0, t.Content.Length);
        end = Math.Clamp(end, start, t.Content.Length);
        var runs = Of(t);
        var outList = new List<TextSpan>();
        foreach (var r in runs)
        {
            int rs = r.Start, re = r.Start + r.Length;
            // the part before the range, then (shifted) the part after it
            if (rs < start) outList.Add(new TextSpan { Start = rs, Length = Math.Min(re, start) - rs, Style = r.Style });
            if (re > end) { int s0 = Math.Max(rs, end); outList.Add(new TextSpan { Start = s0 - (end - start) + text.Length, Length = re - s0, Style = r.Style }); }
        }
        if (text.Length > 0) outList.Add(new TextSpan { Start = start, Length = text.Length, Style = style.Copy() });
        t.Content = t.Content[..start] + text + t.Content[end..];
        if (t.Content.Length == 0) { var align = t.Style.Align; t.Style = style.Copy(); t.Style.Align = align; t.Spans = null; return; }
        Normalize(t, outList);
    }

    /// <summary>A setting changed on <paramref name="start"/>..<paramref name="end"/> (the runs split at its ends).</summary>
    public static void Apply(TextData t, int start, int end, Action<TextStyle> change)
    {
        start = Math.Clamp(start, 0, t.Content.Length);
        end = Math.Clamp(end, start, t.Content.Length);
        var outList = new List<TextSpan>();
        foreach (var r in Of(t))
        {
            int rs = r.Start, re = r.Start + r.Length;
            int a = Math.Max(rs, start), b = Math.Min(re, end);
            if (b <= a) { outList.Add(new TextSpan { Start = rs, Length = r.Length, Style = r.Style.Copy() }); continue; }
            if (a > rs) outList.Add(new TextSpan { Start = rs, Length = a - rs, Style = r.Style.Copy() });
            var st = r.Style.Copy(); change(st);
            outList.Add(new TextSpan { Start = a, Length = b - a, Style = st });
            if (re > b) outList.Add(new TextSpan { Start = b, Length = re - b, Style = r.Style.Copy() });
        }
        Normalize(t, outList);
    }

    /// <summary>A setting changed on the whole text (its runs and its own style).</summary>
    public static void ApplyAll(TextData t, Action<TextStyle> change)
    {
        if (t.Content.Length > 0) Apply(t, 0, t.Content.Length, change);
        // runs of several styles (or no text): the text's own style too (what an emptied text shows)
        if (t.Spans != null || t.Content.Length == 0) change(t.Style);
    }
}
