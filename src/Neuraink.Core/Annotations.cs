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
/// area: the box's corner), then moved, scaled and turned by <see cref="Matrix"/>.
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
    [JsonPropertyName("style")] public TextStyle Style { get; set; } = new();
}

/// <summary>The Character / Paragraph settings of a text (Illustrator's).</summary>
public sealed class TextStyle
{
    [JsonPropertyName("font")] public string Font { get; set; } = "Arial";
    [JsonPropertyName("weight")] public int Weight { get; set; } = 400;
    [JsonPropertyName("italic")] public bool Italic { get; set; }
    /// <summary>The size in points.</summary>
    [JsonPropertyName("size")] public double Size { get; set; } = 24;
    /// <summary>The distance between lines in points (0: Auto, 120 % of the size).</summary>
    [JsonPropertyName("leading")] public double Leading { get; set; }
    [JsonPropertyName("hscale")] public double HScale { get; set; } = 100;
    [JsonPropertyName("vscale")] public double VScale { get; set; } = 100;
    /// <summary>Baseline shift in points (up).</summary>
    [JsonPropertyName("baseline")] public double Baseline { get; set; }
    [JsonPropertyName("underline")] public bool Underline { get; set; }
    [JsonPropertyName("strike")] public bool Strike { get; set; }
    [JsonPropertyName("caps")] public bool AllCaps { get; set; }
    /// <summary>ar · en · fa · ur · he</summary>
    [JsonPropertyName("lang")] public string Lang { get; set; } = "ar";
    /// <summary>arabic (0123) · hindi (٠١٢٣) · persian (۰۱۲۳)</summary>
    [JsonPropertyName("digits")] public string Digits { get; set; } = "arabic";
    /// <summary>left · center · right · justify</summary>
    [JsonPropertyName("align")] public string Align { get; set; } = "right";

    public TextStyle Copy() => (TextStyle)MemberwiseClone();
}
