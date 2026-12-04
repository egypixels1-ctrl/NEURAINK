using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>A tool of the Type group (Illustrator's ten): its key, name, icon, and whether it works yet.</summary>
public sealed record TypeToolInfo(string Key, string Name, string Glyph, bool Ready, string? Shortcut);

/// <summary>
/// The Type tools (T): a click writes point type, a drag writes in a box (area type), a click on a closed shape writes in it;
/// vertical type puts each character under the one before. A text is never training data. The Control bar and the Character
/// panel set its font, size and the rest — of the text being written or picked, else of the next one.
/// </summary>
public sealed partial class AnnotateViewModel
{
    public static IReadOnlyList<TypeToolInfo> TypeTools { get; } =
    [
        new("rtl", "Type.Rtl", "T", true, "T"),
        new("rtl-area", "Type.RtlArea", "T", true, null),
        new("rtl-path", "Type.RtlPath", "T", false, null),
        new("type", "Type.Plain", "T", true, null),
        new("area", "Type.Area", "T", true, null),
        new("path", "Type.Path", "T", false, null),
        new("vertical", "Type.Vertical", "T", true, null),
        new("vertical-area", "Type.VerticalArea", "T", false, null),
        new("vertical-path", "Type.VerticalPath", "T", false, null),
        new("touch", "Type.Touch", "T", false, "Shift+T"),
    ];

    public bool IsTypeMode => EditMode == "type";

    /// <summary>The Type tool the button shows (the last one picked).</summary>
    public string TypeTool
    {
        get => TypeTools.Any(t => t.Key == _main.Settings.TypeTool && t.Ready) ? _main.Settings.TypeTool : "rtl";
        set { _main.Settings.TypeTool = value; OnPropertyChanged(); _main.SaveSettings(); }
    }

    /// <summary>T: the Type tool in use; a tool of the next stage says so.</summary>
    [RelayCommand]
    public void UseType(string? kind)
    {
        if (kind != null && TypeTools.FirstOrDefault(t => t.Key == kind) is { } tool)
        {
            if (!tool.Ready) { ShowToast(Loc.T("Type.Soon")); return; }
            TypeTool = kind;
        }
        EditMode = "type";
        NotifyModeButtons();
        OnPropertyChanged(nameof(IsTypeMode));
        NotifyTextBar();
        Redraw?.Invoke();
    }

    // ------------------------------------------------------------------ writing
    /// <summary>The text being written (its editor shows over the artboard).</summary>
    [ObservableProperty] private Segment? _editingText;
    partial void OnEditingTextChanged(Segment? value) { NotifyTextBar(); NotifyTextStyle(); }

    /// <summary>The view shows the editor over a text (a new one, or one to change).</summary>
    public event Action<Segment>? TextEditRequested;

    private string _textBefore = "";
    private bool _textIsNew;

    /// <summary>
    /// A click (point type) or a drag (a box: area type) of the Type tool. With an Area Type tool a click on a closed shape writes
    /// in it (the shape becomes the box); a click on a text writes in that text.
    /// </summary>
    public void BeginTextAt(Point p, Rect? box, double tol)
    {
        if (Item == null) return;
        if (box == null && HitAny(p, tol) is { TextObj: not null } existing) { EditText(existing); return; }
        string tool = TypeTool;
        bool area = box != null || tool is "area" or "rtl-area";
        Segment? shape = null;
        if (box == null && tool is "area" or "rtl-area")
        {
            shape = HitAny(p, tol) is { } h && (h.Shape != null || IsShape(h)) ? h : null;
            if (shape != null) box = ShapeOf(shape).Bounds;
            else area = false;   // no shape there: point type, like a click of the Type tool
        }
        Checkpoint();
        if (shape != null) { Ann.Segments.Remove(shape); Selection.Remove(shape); }
        var st = _main.Settings.TextDefaults.Copy();
        bool rtl = tool.StartsWith("rtl", StringComparison.Ordinal);
        if (!rtl && st.Align == "right") st.Align = "left";
        if (rtl && st.Align == "left") st.Align = "right";
        var t = new TextData
        {
            Mode = tool.StartsWith("vertical", StringComparison.Ordinal) ? "vertical" : area ? "area" : "point",
            Rtl = rtl, Style = st,
        };
        if (t.Mode == "area" && box is { } b) { t.X = b.X; t.Y = b.Y; t.W = Math.Max(20, b.Width); t.H = Math.Max(20, b.Height); }
        else
        {
            // the click is where the first line starts (its baseline sits a little under it, like Illustrator)
            t.X = p.X;
            t.Y = p.Y - TextLayout.SizePx(st) * 0.85;
        }
        var seg = new Segment { Kind = "text", TextObj = t, Layer = CurrentLayerId };
        ApplyCurrentColors(seg);
        if (_fillHex == None && _strokeHex == None) seg.Fill = null;   // a text with no colour at all would not show
        Ann.Segments.Add(seg);
        _textIsNew = true;
        _textBefore = "";
        EditingText = seg;
        Selection.Clear();
        Redraw?.Invoke();
        TextEditRequested?.Invoke(seg);
    }

    /// <summary>A text written in again (a click of the Type tool on it, or a double click with the Selection tool).</summary>
    public void EditText(Segment s)
    {
        if (s.TextObj == null) return;
        if (EditingText != null && EditingText != s) CommitText(null);
        Checkpoint();
        _textIsNew = false;
        _textBefore = s.TextObj.Content;
        EditingText = s;
        Redraw?.Invoke();
        TextEditRequested?.Invoke(s);
    }

    /// <summary>The editor's text kept (Esc, another tool, a click away): an empty text goes.</summary>
    public void CommitText(string? content)
    {
        if (EditingText is not { TextObj: { } t } s) return;
        if (content != null) t.Content = content.Replace("\r\n", "\n").Replace('\r', '\n');
        EditingText = null;
        if (t.Content.Trim().Length == 0) Ann.Segments.Remove(s);
        else if (t.Content != _textBefore || _textIsNew) { if (CurrentTab != null) CurrentTab.IsDirty = true; }
        Refresh();
    }

    /// <summary>The editor's text as it is typed (the layers' name follows at the end).</summary>
    public void TypingText(string content)
    {
        if (EditingText?.TextObj is { } t) t.Content = content.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    // ------------------------------------------------------------------ the text's settings (Control bar, Character panel)
    /// <summary>What the settings change: the text being written, else the picked texts; none: the next text's settings.</summary>
    private List<TextData> TextTargets()
    {
        if (EditingText?.TextObj is { } e) return [e];
        return Selection.Where(IsText).Select(s => s.TextObj!).ToList();
    }

    private TextStyle StyleShown => TextTargets().FirstOrDefault()?.Style ?? _main.Settings.TextDefaults;

    /// <summary>The Control bar shows the Type settings (a Type tool, or a text written or picked).</summary>
    public bool ShowTextBar => IsTypeMode || EditingText != null || Selection.Any(IsText);
    public bool ShowColorBar => !ShowTextBar;

    public void NotifyTextBar() { OnPropertyChanged(nameof(ShowTextBar)); OnPropertyChanged(nameof(ShowColorBar)); }

    /// <summary>A setting changed: the editor (if open) takes it at once.</summary>
    public event Action? TextStyleChanged;

    private DateTime _lastTextStep;

    private void SetStyle(Action<TextStyle> change)
    {
        var targets = TextTargets();
        if (targets.Count > 0)
        {
            // a run of changes (the wheel, the arrows) is one step of Ctrl+Z
            if (EditingText == null && (DateTime.Now - _lastTextStep).TotalSeconds > 1) Checkpoint();
            _lastTextStep = DateTime.Now;
            foreach (var t in targets) change(t.Style);
            if (CurrentTab != null) CurrentTab.IsDirty = true;
        }
        // the settings of the next text follow what is set (like Illustrator)
        change(_main.Settings.TextDefaults);
        _main.SaveSettings();
        NotifyTextStyle();
        TextStyleChanged?.Invoke();
        Redraw?.Invoke();
    }

    public void NotifyTextStyle()
    {
        foreach (var n in new[] { nameof(TextFont), nameof(TextFaces), nameof(TextFace), nameof(TextSize), nameof(TextSizeText), nameof(TextLeadingText),
                     nameof(TextHScaleText), nameof(TextVScaleText), nameof(TextBaselineText), nameof(TextUnderline), nameof(TextStrike), nameof(TextCaps),
                     nameof(TextLang), nameof(TextDigits), nameof(TextAlign), nameof(TextAlignLeft), nameof(TextAlignCenter), nameof(TextAlignRight), nameof(TextAlignJustify) })
            OnPropertyChanged(n);
    }

    public IReadOnlyList<string> FontNames => TextLayout.FontNames;

    public string TextFont
    {
        get => StyleShown.Font;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == StyleShown.Font) return;
            // the new font: its face nearest to the one in use
            var faces = TextLayout.FacesOf(value);
            var cur = StyleShown;
            var face = faces.OrderBy(f => f.Italic != cur.Italic ? 1000 : 0).ThenBy(f => Math.Abs(f.Weight - cur.Weight)).First();
            SetStyle(s => { s.Font = value; s.Weight = face.Weight; s.Italic = face.Italic; });
        }
    }

    public IReadOnlyList<string> TextFaces => TextLayout.FacesOf(StyleShown.Font).Select(f => f.Name).ToList();

    public string TextFace
    {
        get
        {
            var st = StyleShown;
            var faces = TextLayout.FacesOf(st.Font);
            return faces.FirstOrDefault(f => f.Weight == st.Weight && f.Italic == st.Italic).Name ?? faces[0].Name;
        }
        set
        {
            if (value == null) return;
            var faces = TextLayout.FacesOf(StyleShown.Font).Where(f => f.Name == value).ToList();
            if (faces.Count == 0) return;
            int w = faces[0].Weight;
            bool it = faces[0].Italic;
            SetStyle(s => { s.Weight = w; s.Italic = it; });
        }
    }

    public static IReadOnlyList<string> TextSizes { get; } =
        new double[] { 6, 7, 8, 9, 10, 11, 12, 14, 18, 21, 24, 30, 36, 48, 60, 72 }.Select(v => $"{v} pt").ToList();
    public IReadOnlyList<string> TextSizeItems => TextSizes;

    public double TextSize { get => StyleShown.Size; set { var v = Math.Clamp(Math.Round(value, 2), 0.5, 1296); SetStyle(s => s.Size = v); } }

    private static string Pt(double v) => $"{v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} pt";
    private static string Pc(double v) => $"{v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%";

    private static bool Num(string? text, out double v)
    {
        var t = (text ?? "").Replace("pt", "", StringComparison.OrdinalIgnoreCase).Replace("%", "").Replace("(", "").Replace(")", "").Replace(',', '.').Trim();
        return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
    }

    public string TextSizeText
    {
        get => Pt(StyleShown.Size);
        set { if (Num(value, out var v) && v > 0) TextSize = v; else OnPropertyChanged(); }
    }

    /// <summary>Leading: Auto shows the size it gives in brackets, like Illustrator: (28.8 pt).</summary>
    public string TextLeadingText
    {
        get => StyleShown.Leading > 0 ? Pt(StyleShown.Leading) : $"({Pt(StyleShown.Size * 1.2)})";
        set
        {
            if ((value ?? "").Trim().Equals("auto", StringComparison.OrdinalIgnoreCase) || (value ?? "").Trim().StartsWith("(")) { SetStyle(s => s.Leading = 0); return; }
            if (Num(value, out var v) && v >= 0) SetStyle(s => s.Leading = Math.Min(v, 5000)); else OnPropertyChanged();
        }
    }

    public string TextHScaleText { get => Pc(StyleShown.HScale); set { if (Num(value, out var v) && v >= 1) SetStyle(s => s.HScale = Math.Min(v, 10000)); else OnPropertyChanged(); } }
    public string TextVScaleText { get => Pc(StyleShown.VScale); set { if (Num(value, out var v) && v >= 1) SetStyle(s => s.VScale = Math.Min(v, 10000)); else OnPropertyChanged(); } }
    public string TextBaselineText { get => Pt(StyleShown.Baseline); set { if (Num(value, out var v)) SetStyle(s => s.Baseline = Math.Clamp(v, -5000, 5000)); else OnPropertyChanged(); } }

    public bool TextUnderline { get => StyleShown.Underline; set => SetStyle(s => s.Underline = value); }
    public bool TextStrike { get => StyleShown.Strike; set => SetStyle(s => s.Strike = value); }
    public bool TextCaps { get => StyleShown.AllCaps; set => SetStyle(s => s.AllCaps = value); }

    public static IReadOnlyList<KeyValuePair<string, string>> TextLangs { get; } =
    [
        new("ar", "Arabic"), new("en", "English"), new("fa", "Persian"), new("ur", "Urdu"), new("he", "Hebrew"),
    ];
    public IReadOnlyList<KeyValuePair<string, string>> TextLangItems => TextLangs;
    public string TextLang { get => StyleShown.Lang; set { if (!string.IsNullOrEmpty(value)) SetStyle(s => s.Lang = value); } }

    public static IReadOnlyList<KeyValuePair<string, string>> TextDigitKinds { get; } =
    [
        new("arabic", "Arabic (0123456789)"), new("hindi", "Hindi (٠١٢٣٤٥٦٧٨٩)"), new("persian", "Farsi (۰۱۲۳۴۵۶۷۸۹)"),
    ];
    public IReadOnlyList<KeyValuePair<string, string>> TextDigitItems => TextDigitKinds;
    public string TextDigits { get => StyleShown.Digits; set { if (!string.IsNullOrEmpty(value)) SetStyle(s => s.Digits = value); } }

    public string TextAlign => StyleShown.Align;
    public bool TextAlignLeft => TextAlign == "left";
    public bool TextAlignCenter => TextAlign == "center";
    public bool TextAlignRight => TextAlign == "right";
    public bool TextAlignJustify => TextAlign == "justify";

    [RelayCommand] private void SetTextAlign(string? a) { if (a is "left" or "center" or "right" or "justify") SetStyle(s => s.Align = a); }
    [RelayCommand] private void ToggleUnderline() => TextUnderline = !TextUnderline;
    [RelayCommand] private void ToggleStrike() => TextStrike = !TextStrike;
    [RelayCommand] private void ToggleCaps() => TextCaps = !TextCaps;
}
