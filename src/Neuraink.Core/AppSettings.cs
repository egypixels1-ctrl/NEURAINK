using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neuraink.Core;

public enum AppLanguage { English, Arabic }
/// <summary>Dark and Light, and the three brightness levels of Illustrator (Charcoal #323232, Graphite #535353, Silver #B8B8B8).</summary>
public enum AppTheme { Dark, Light, Charcoal, Graphite, Silver }

/// <summary>Program settings (%APPDATA%\NEURAINK\settings.json).</summary>
public sealed class AppSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AppLanguage Language { get; set; } = AppLanguage.Arabic;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AppTheme Theme { get; set; } = AppTheme.Dark;

    /// <summary>Accent colour: "auto" (Windows accent) or #RRGGBB. NEURAINK violet by default.</summary>
    public string Accent { get; set; } = "#7C5CFF";

    // ---- the window as it was closed: maximized, or its place and size
    public bool WindowMaximized { get; set; }
    public double WindowLeft { get; set; }
    public double WindowTop { get; set; }
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    /// <summary>View ▸ Show Transform Controls: the box and its handles round what is picked.</summary>
    public bool ShowTransform { get; set; } = true;
    /// <summary>The Brushes card: the list folded (the brush's settings stay shown).</summary>
    public bool BrushesFolded { get; set; }
    /// <summary>The Type tool last used (the button shows it), and the style of the next text.</summary>
    public string TypeTool { get; set; } = "rtl";
    public TextStyle TextDefaults { get; set; } = new();
    /// <summary>The fonts starred in the font list (shown first, and alone with the ★ filter).</summary>
    public List<string> FavoriteFonts { get; set; } = [];
    /// <summary>The fonts used last (the top of the font list).</summary>
    public List<string> RecentFonts { get; set; } = [];
    /// <summary>The groups of the Brushes list (their brushes say which group they are in).</summary>
    public List<BrushGroup> BrushGroups { get; set; } = [];

    // ---- Design Mode
    /// <summary>The documents open in Design Mode, and the one in front.</summary>
    public List<int> DesignTabs { get; set; } = [];
    public int DesignActiveTab { get; set; }
    /// <summary>Fill and stroke for what is drawn next (#RRGGBB or "none"), the stroke's weight (pt), which square is in front.</summary>
    public string DesignFill { get; set; } = "#000000";
    public string DesignStroke { get; set; } = "none";
    public double DesignStrokeWidth { get; set; } = 1;
    public bool DesignStrokeActive { get; set; }
    /// <summary>The Swatches panel: the user's colours (after None, White, Black), and shown as a list instead of a grid.</summary>
    public List<string> Swatches { get; set; } = ["#C00000", "#E8B84A", "#1F4E79", "#385723", "#7C5CFF"];
    public bool SwatchesAsList { get; set; }
    /// <summary>New Document: sizes saved as presets, and the last sizes made.</summary>
    public List<DocPreset> DocPresets { get; set; } = [];
    public List<DocPreset> RecentDocs { get; set; } = [];
    /// <summary>File ▸ New Document: the unit its sizes are shown in (px | pt | mm | cm | in), and the platform of its Platforms tab.</summary>
    public string DocUnit { get; set; } = "px";
    public string DocPlatform { get; set; } = "Instagram";
    /// <summary>The ready sizes changed by hand (⋮ ▸ Edit size): "web/Web Large", "platforms/Instagram/Story", "home/Home.A4" → the size used instead.</summary>
    public Dictionary<string, DocPreset> DocOverrides { get; set; } = [];
    /// <summary>Design Mode: what the Eyedropper (I) takes and gives (its options, double click on the tool).</summary>
    public EyedropperOptions Eyedropper { get; set; } = new();
    /// <summary>Last picked accent colours (newest first, up to 6).</summary>
    public List<string> RecentAccents { get; set; } = [];
    /// <summary>Last colours picked in the colour window (newest first).</summary>
    public List<string> RecentColors { get; set; } = [];
    /// <summary>Settings › Appearance: the accent colour part is open.</summary>
    public bool AppearanceOpen { get; set; } = true;

    /// <summary>The NEURAINK Database folder (library, annotations, letters, models, engine).</summary>
    public string DatabasePath { get; set; } = "";
    /// <summary>Older versions: the library and workspace folders (read once to fill DatabasePath).</summary>
    public string? LibraryPath { get; set; }
    public string? DataPath { get; set; }
    /// <summary>Script style recorded with every segmented letter.</summary>
    public string Style { get; set; } = "ديواني";
    /// <summary>Older versions: one brush (replaced by <see cref="Brushes"/>).</summary>
    public BrushTip? Brush { get; set; }
    /// <summary>Segmentation › Brushes: the user's calligraphic brushes (like the Illustrator Brushes panel).</summary>
    public List<BrushTip> Brushes { get; set; } = [];
    /// <summary>Index of the brush in use.</summary>
    public int BrushIndex { get; set; }
    /// <summary>Brush smoothing, like the Illustrator Paintbrush Fidelity: 0 accurate … 4 smooth.</summary>
    public int Fidelity { get; set; } = 4;
    /// <summary>Segmentation: after a brush stroke, move on to the next letter (Shift keeps the same letter).</summary>
    public bool AutoNextLetter { get; set; } = true;
    /// <summary>Segmentation: opacity of the reference picture (0.05–1), to trace over it.</summary>
    public double PictureOpacity { get; set; } = 1;
    /// <summary>Show a small picture of the original while segmenting.</summary>
    public bool ShowOriginal { get; set; } = true;
    /// <summary>Brush StreamLine, like Procreate: live smoothing of the hand while drawing, 0 (off) … 100 %.</summary>
    public int StreamLine { get; set; } = 30;
    /// <summary>Segmentation: width of the side panel (it can be dragged), and whether it is folded away.</summary>
    public double SidePanelWidth { get; set; } = 340;
    public bool SidePanelCollapsed { get; set; }
    /// <summary>The main menu folded to its icons.</summary>
    public bool NavCollapsed { get; set; }
    /// <summary>Knowledge Studio: rulers (Ctrl+R), guides shown (Ctrl+;), guides locked (Ctrl+Alt+;), snapping to them.</summary>
    public bool ShowRulers { get; set; }
    public bool ShowGuides { get; set; } = true;
    public bool GuidesLocked { get; set; }
    public bool SnapToGuides { get; set; } = true;
    /// <summary>Segmentation: the pieces open in tabs (ids), and the tab in front.</summary>
    public List<int> OpenTabs { get; set; } = [];
    /// <summary>File ▸ Open Recent: the documents (.ai) saved or opened last, newest first.</summary>
    public List<string> RecentFiles { get; set; } = [];
    /// <summary>The Home screen's Recent: documents saved / opened (a path) and designs of Knowledge Studio opened (an id), newest first.</summary>
    public List<RecentWork> RecentWork { get; set; } = [];
    /// <summary>The Home screen's Recent: sort (recent | name | size | kind), its direction, what shows (all | design | knowledge), list or grid.</summary>
    public string HomeSort { get; set; } = "recent";
    public bool HomeSortUp { get; set; }
    public string HomeShow { get; set; } = "all";
    public bool HomeList { get; set; }
    /// <summary>What the program opens on: home (the Home screen) | last (the page shown when it was closed).</summary>
    public string StartPage { get; set; } = "home";
    public string LastPage { get; set; } = "";
    public int ActiveTab { get; set; }
    /// <summary>Knowledge Studio's side panel: the Letters and Tools lists open or folded.</summary>
    public bool LettersOpen { get; set; } = true;
    public bool ToolsOpen { get; set; } = true;
    /// <summary>How far an arrow key moves what is picked (picture pixels; Shift: ten times), like Illustrator's Keyboard Increment.</summary>
    public double NudgeStep { get; set; } = 5;
    /// <summary>File ▸ Export (Ctrl+E): the format picked last (png | svg | pdf) and the size of a PNG (1, 2 or 4).</summary>
    public string ExportFormat { get; set; } = "png";
    public double ExportPngScale { get; set; } = 1;
    /// <summary>PNG Options (like Illustrator's): resolution (ppi), smoothing, interlaced, background (white | transparent | black), what (artboard | selection | bounds).</summary>
    public double PngPpi { get; set; } = 300;
    public bool PngSmooth { get; set; } = true;
    public bool PngInterlaced { get; set; }
    public string PngBackground { get; set; } = "white";
    public string PngArea { get; set; } = "artboard";
    /// <summary>Alt + drag with the Artboard tool copies what is on the artboard too (the mouse wheel switches while dragging).</summary>
    public bool FrameCopyContent { get; set; } = true;
    /// <summary>The Shape tool shown in the tool bar (rectangle | rounded | ellipse | polygon | star).</summary>
    public string ShapeTool { get; set; } = "rectangle";
    /// <summary>The keys of the tools, changed by the user in Settings (tool → key, e.g. "star" → "Shift+S"); missing = the default.</summary>
    public Dictionary<string, string> ToolKeys { get; set; } = [];
    /// <summary>The style folder picked last for a piece written on an artboard (the style window starts on it).</summary>
    public string LastBoardStyle { get; set; } = "";

    /// <summary>Settings of older versions: the folder that held the library becomes the database folder.</summary>
    public void FillDefaults()
    {
        if (string.IsNullOrWhiteSpace(DatabasePath) && !string.IsNullOrWhiteSpace(LibraryPath) && Directory.GetParent(LibraryPath) is { } p)
            DatabasePath = p.FullName;
        LibraryPath = null;
        DataPath = null;
        if (Brushes.Count == 0) { Brushes = BrushTip.Defaults(); BrushIndex = 6; }   // start on the 70° calligraphic nib
        BrushIndex = Math.Clamp(BrushIndex, 0, Brushes.Count - 1);
        // the angle is shown next to the icon now: the starting names lose their "75°"
        foreach (var b in Brushes)
            if (System.Text.RegularExpressions.Regex.IsMatch(b.Name ?? "", @"^Calligraphic \d+°$")) b.Name = "Calligraphic";
        Brush = null;
        StreamLine = Math.Clamp(StreamLine, 0, 100);
        if (SidePanelWidth < 260 || SidePanelWidth > 900) SidePanelWidth = 340;
        OpenTabs = OpenTabs.Distinct().Take(30).ToList();
        if (NudgeStep <= 0 || NudgeStep > 500) NudgeStep = 5;
        if (ExportPngScale is not (1 or 2 or 4)) ExportPngScale = 1;
        if (ExportFormat is not ("png" or "svg" or "pdf")) ExportFormat = "png";
        ToolKeys ??= [];
    }
}

/// <summary>A work of the Home screen's Recent: a document (Path) or a design of Knowledge Studio (Id), and when.</summary>
public sealed class RecentWork
{
    public string? Path { get; set; }
    public int Id { get; set; }
    /// <summary>design | knowledge (the studio it opens in).</summary>
    public string Kind { get; set; } = "design";
    public DateTime At { get; set; } = DateTime.Now;
}

public static class SettingsStore
{
    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NEURAINK");

    public static string FilePath => Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        AppSettings s = new();
        try
        {
            if (File.Exists(FilePath))
                s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
        }
        catch { /* corrupt settings: start fresh */ }
        s.FillDefaults();
        return s;
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }
}

/// <summary>A size of New Document (Illustrator's presets): its name, width and height in its unit (px, pt, mm, cm, in).</summary>
/// <summary>
/// The Eyedropper's options (like Illustrator's): what it takes from a drawing clicked, what it gives to the ones picked, and
/// how much of a picture it reads (1: the point; 3, 5: the average of a square round it).
/// </summary>
public sealed class EyedropperOptions
{
    public int Sample { get; set; } = 1;
    public bool Opacity { get; set; } = true;
    public bool FillColor { get; set; } = true;
    public bool StrokeColor { get; set; } = true;
    public bool StrokeWeight { get; set; } = true;
    public bool Brush { get; set; } = true;
    public bool Character { get; set; } = true;
    public bool Paragraph { get; set; } = true;
    public bool GiveAppearance { get; set; } = true;
    public bool GiveCharacter { get; set; } = true;
    public bool GiveParagraph { get; set; } = true;

    public EyedropperOptions Copy() => (EyedropperOptions)MemberwiseClone();
}

public sealed class DocPreset
{
    public string Name { get; set; } = "";
    public double Width { get; set; }
    public double Height { get; set; }
    public string Unit { get; set; } = "px";
    /// <summary>Its aspect as the platform gives it ("4:5", "1.91:1"); null: worked out from the size.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Ratio { get; set; }
    /// <summary>A ratio typed by hand (kept with a size changed by hand).</summary>
    public string? RatioText { get; set; }
    public DocPreset Copy() => new() { Name = Name, Width = Width, Height = Height, Unit = Unit, Ratio = Ratio, RatioText = RatioText };
}

/// <summary>A group of the Brushes list: its name, and whether it is folded.</summary>
public sealed class BrushGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public bool Folded { get; set; }
}
