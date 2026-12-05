using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neuraink.Core;

/// <summary>A white artboard the calligrapher writes on directly (optionally over a reference picture).</summary>
public sealed class Artboard
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("width")] public int Width { get; set; } = 2000;
    [JsonPropertyName("height")] public int Height { get; set; } = 2000;
    [JsonPropertyName("created")] public string Created { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    /// <summary>Reference pictures (to trace over; never part of the training data). Several per artboard, each placed on its own.</summary>
    [JsonPropertyName("pictures")] public List<RefPicture> Pictures { get; set; } = [];
    /// <summary>The single reference picture of artboards before 0.10 (moved into <see cref="Pictures"/> when read).</summary>
    [JsonPropertyName("reference")] public string? Reference { get; set; }
    [JsonPropertyName("ref_x")] public double RefX { get; set; }
    [JsonPropertyName("ref_y")] public double RefY { get; set; }
    [JsonPropertyName("ref_scale")] public double RefScale { get; set; } = 1;
    [JsonPropertyName("ref_opacity")] public double RefOpacity { get; set; } = 0.35;
    /// <summary>The style folder of the library the artboard is saved into (as a .ai piece); null until its first save.</summary>
    [JsonPropertyName("style")] public string? Style { get; set; }
    /// <summary>Its file name in that style folder (without .ai): the text, or "text (2)" when the name was taken.</summary>
    [JsonPropertyName("library_name")] public string? LibraryName { get; set; }
    /// <summary>A document of Design Mode (File ▸ New Document): not training data, not in the library; saved as a .ai where the user chooses.</summary>
    [JsonPropertyName("design")] public bool Design { get; set; }
    /// <summary>Design Mode: the page's colour — "white", "black", "transparent" or #RRGGBB.</summary>
    [JsonPropertyName("background")] public string? Background { get; set; }
    /// <summary>Design Mode: the .ai file it was saved to (Ctrl+S writes it again).</summary>
    [JsonPropertyName("document")] public string? DocumentPath { get; set; }
    /// <summary>Design Mode: the artboards of the document (like Illustrator's), in its picture's pixels; null: one, the page itself.</summary>
    [JsonPropertyName("frames")] public List<BoardFrame>? Frames { get; set; }
}

/// <summary>An artboard of a Design Mode document: its name and where it is (pixels; the first page starts at 0, 0).</summary>
public sealed class BoardFrame
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("w")] public double W { get; set; }
    [JsonPropertyName("h")] public double H { get; set; }
    /// <summary>The layer made with it (named after it, the paste and the drawing on it go there); 0: none.</summary>
    [JsonPropertyName("layer")] public int Layer { get; set; }
    public BoardFrame Copy() => new() { Name = Name, X = X, Y = Y, W = W, H = H, Layer = Layer };
}

/// <summary>A reference picture placed on an artboard: where, how big, and its state in the Layers panel.</summary>
public sealed class RefPicture
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("scale")] public double Scale { get; set; } = 1;
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("hidden")] public bool Hidden { get; set; }
    [JsonPropertyName("locked")] public bool Locked { get; set; }
    [JsonPropertyName("layer")] public int Layer { get; set; } = 1;
    /// <summary>Its own opacity (the studio's Opacity); null = the artboard's older shared picture opacity.</summary>
    [JsonPropertyName("opacity")] public double? Opacity { get; set; }
    public RefPicture Copy() => new() { File = File, X = X, Y = Y, Scale = Scale, Name = Name, Hidden = Hidden, Locked = Locked, Layer = Layer, Opacity = Opacity };
}

/// <summary>
/// The NEURAINK data kept inside a saved .ai file (an embedded file of its PDF part): the artboard, its drawings with their
/// brushes and tarteesh, and its pictures — so NEURAINK opens the file with everything live; Illustrator shows the shapes.
/// </summary>
public sealed class NeurainkPackage
{
    [JsonPropertyName("format")] public string Format { get; set; } = "neuraink-document";
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("width")] public int Width { get; set; } = 2000;
    [JsonPropertyName("height")] public int Height { get; set; } = 2000;
    [JsonPropertyName("ref_opacity")] public double RefOpacity { get; set; } = 0.35;
    /// <summary>A Design Mode document (it opens there again), and its page colour.</summary>
    [JsonPropertyName("design")] public bool Design { get; set; }
    [JsonPropertyName("background")] public string? Background { get; set; }
    /// <summary>Design Mode: its artboards (null: one, the page).</summary>
    [JsonPropertyName("frames")] public List<BoardFrame>? Frames { get; set; }
    [JsonPropertyName("annotation")] public Annotation? Annotation { get; set; }
    [JsonPropertyName("pictures")] public List<PackagePicture> Pictures { get; set; } = [];
    /// <summary>Design Mode: where the work was when it was saved (it opens there again).</summary>
    [JsonPropertyName("view")] public PackageView? View { get; set; }
}

/// <summary>Where the work was when a Design Mode document was saved: the artboard in front, the zoom, the middle of the view, the layer, the tool.</summary>
public sealed class PackageView
{
    [JsonPropertyName("frame")] public int Frame { get; set; }
    [JsonPropertyName("zoom")] public double Zoom { get; set; }
    [JsonPropertyName("cx")] public double CenterX { get; set; }
    [JsonPropertyName("cy")] public double CenterY { get; set; }
    [JsonPropertyName("layer")] public int Layer { get; set; }
    [JsonPropertyName("tool")] public string Tool { get; set; } = "";
}

public sealed class PackagePicture
{
    [JsonPropertyName("picture")] public RefPicture Picture { get; set; } = new();
    /// <summary>The picture file itself (base64), so the document opens on another computer.</summary>
    [JsonPropertyName("data")] public string Data { get; set; } = "";
    [JsonPropertyName("ext")] public string Ext { get; set; } = ".png";
}

/// <summary>Database\Artboards: one .json per artboard and its white .png (the size of the page).</summary>
public sealed class ArtboardStore
{
    /// <summary>Artboard ids start here, far from the library ids.</summary>
    public const int FirstId = 900001;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Folder { get; }
    public ArtboardStore(string folder) => Folder = folder;

    public string JsonPath(int id) => Path.Combine(Folder, $"{id}.json");
    public string PngPath(int id) => Path.Combine(Folder, $"{id}.png");
    /// <summary>Where pictures that came inside an opened document are kept.</summary>
    public string PicturesFolder => Path.Combine(Folder, "Pictures");

    public List<Artboard> All()
    {
        var list = new List<Artboard>();
        try
        {
            if (!Directory.Exists(Folder)) return list;
            foreach (var f in Directory.EnumerateFiles(Folder, "*.json"))
                if (Load(f) is { } a) list.Add(a);
        }
        catch { }
        return list.OrderByDescending(a => a.Id).ToList();
    }

    public Artboard? Get(int id) => Load(JsonPath(id));

    private static Artboard? Load(string path)
    {
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize<Artboard>(File.ReadAllText(path), Json) is not { } a) return null;
            // before 0.10 an artboard had one reference picture: it becomes the first of its pictures
            if (!string.IsNullOrEmpty(a.Reference))
            {
                if (a.Pictures.Count == 0)
                    a.Pictures.Add(new RefPicture { File = a.Reference, X = a.RefX, Y = a.RefY, Scale = a.RefScale, Name = Path.GetFileNameWithoutExtension(a.Reference) });
                a.Reference = null;
            }
            return a;
        }
        catch { return null; }
    }

    public int NextId()
    {
        var ids = All().Select(a => a.Id).ToList();
        return ids.Count == 0 ? FirstId : ids.Max() + 1;
    }

    public void Save(Artboard a)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(JsonPath(a.Id), JsonSerializer.Serialize(a, Json));
    }

    /// <summary>The artboard as a piece the segmentation can open.</summary>
    public LibraryItem ToItem(Artboard a) => new()
    {
        Id = a.Id, Text = a.Text, File = $"Artboards\\{a.Id}", Status = "artboard", Source = "artboard",
        Png = PngPath(a.Id), Thumb = "", Freq = 1,
    };
}
