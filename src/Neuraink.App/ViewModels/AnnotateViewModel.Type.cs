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

    /// <summary>The writing finished (Esc, another tool, a click away): an empty text goes.</summary>
    public void CommitText(string? content)
    {
        if (EditingText is not { TextObj: { } t } s) return;
        if (content != null && content != t.Content) TextRuns.Replace(t, 0, t.Content.Length, content.Replace("\r\n", "\n").Replace('\r', '\n'), TextRuns.InsertionStyle(t, 0, 0));
        EditingText = null;
        _caretStyle = null;
        _sel = (0, 0, 0);
        if (t.Content.Trim().Length == 0) Ann.Segments.Remove(s);
        else if (t.Content != _textBefore || _textIsNew) { if (CurrentTab != null) CurrentTab.IsDirty = true; }
        Refresh();
    }

    // ------------------------------------------------------------------ the editor's selection
    private (int Start, int End, int Caret) _sel;
    /// <summary>The style chosen at the caret with nothing selected (the next letters typed take it).</summary>
    private TextStyle? _caretStyle;

    /// <summary>The editor's selection moved: the bar shows the settings there.</summary>
    public void EditSelection(int start, int end, int caret)
    {
        if (_sel != (start, end, caret)) _caretStyle = null;
        _sel = (start, end, caret);
        NotifyTextStyle();
        NotifyColorsOfText();
    }

    /// <summary>The style for the next letter typed (chosen at the caret), taken once.</summary>
    public TextStyle? TakeCaretStyle()
    {
        var s = _caretStyle;
        _caretStyle = null;
        return s;
    }

    /// <summary>The text changed in the editor: drawn again (the layers' name at the end).</summary>
    public void TextEdited()
    {
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        Redraw?.Invoke();
    }

    /// <summary>The editor asks to be laid out again (a setting changed).</summary>
    public event Action? TextRestyled;
    /// <summary>A setting is about to change the text being written: the editor remembers it for its Ctrl+Z.</summary>
    public event Action? TextWillChange;

    // ------------------------------------------------------------------ the text's settings (Control bar, Character panel)
    /// <summary>What the settings change: the text being written, else the picked texts; none: the next text's settings.</summary>
    private List<TextData> TextTargets()
    {
        if (EditingText?.TextObj is { } e) return [e];
        return Selection.Where(IsText).Select(s => s.TextObj!).ToList();
    }

    /// <summary>The settings shown: at the caret / the selection's first letter while writing, else the first picked text's.</summary>
    private TextStyle StyleShown
    {
        get
        {
            if (EditingText?.TextObj is { } e)
                return _caretStyle ?? (_sel.End > _sel.Start ? TextRuns.StyleAt(e, _sel.Start) : TextRuns.InsertionStyle(e, _sel.Caret, _sel.Caret));
            if (TextTargets().FirstOrDefault() is { } t) return TextRuns.StyleAt(t, 0);
            return _main.Settings.TextDefaults;
        }
    }

    /// <summary>The Control bar shows the Type settings (a Type tool, or a text written or picked).</summary>
    public bool ShowTextBar => IsTypeMode || EditingText != null || Selection.Any(IsText);
    public bool ShowColorBar => !ShowTextBar && !ShowFrameBar;

    public void NotifyTextBar() { OnPropertyChanged(nameof(ShowTextBar)); OnPropertyChanged(nameof(ShowColorBar)); OnPropertyChanged(nameof(ShowFrameBar)); }

    /// <summary>A setting changed: the editor (if open) takes it at once.</summary>
    public event Action? TextStyleChanged;

    private DateTime _lastTextStep;

    /// <summary>
    /// A character setting changed: while writing, on the selected letters (none selected: for the next letters typed); else on
    /// the whole of each picked text. The next texts take it too, like Illustrator.
    /// </summary>
    private void SetStyle(Action<TextStyle> change)
    {
        if (EditingText?.TextObj is { } e)
        {
            if (_sel.End > _sel.Start) { TextWillChange?.Invoke(); TextRuns.Apply(e, _sel.Start, _sel.End, change); TextRestyled?.Invoke(); }
            else { var cs = (_caretStyle ?? TextRuns.InsertionStyle(e, _sel.Caret, _sel.Caret)).Copy(); change(cs); _caretStyle = cs; if (e.Content.Length == 0) change(e.Style); TextRestyled?.Invoke(); }
            if (CurrentTab != null) CurrentTab.IsDirty = true;
        }
        else
        {
            var targets = TextTargets();
            if (targets.Count > 0)
            {
                // a run of changes (the wheel, the arrows) is one step of Ctrl+Z
                if ((DateTime.Now - _lastTextStep).TotalSeconds > 1) Checkpoint();
                _lastTextStep = DateTime.Now;
                foreach (var t in targets) TextRuns.ApplyAll(t, change);
                if (CurrentTab != null) CurrentTab.IsDirty = true;
            }
        }
        change(_main.Settings.TextDefaults);
        _main.SaveSettings();
        var keepCaret = _caretStyle;
        NotifyTextStyle();
        _caretStyle = keepCaret;
        TextStyleChanged?.Invoke();
        Redraw?.Invoke();
    }

    public void NotifyTextStyle()
    {
        foreach (var n in new[] { nameof(TextFont), nameof(TextFaces), nameof(TextFace), nameof(TextSize), nameof(TextSizeText), nameof(TextLeadingText),
                     nameof(TextHScaleText), nameof(TextVScaleText), nameof(TextBaselineText), nameof(TextTrackingText), nameof(TextKerning), nameof(TextRotationText),
                     nameof(TextUnderline), nameof(TextStrike), nameof(TextCaps), nameof(TextSmallCaps), nameof(TextSuper), nameof(TextSub), nameof(TextLigatures),
                     nameof(TextMarkXText), nameof(TextMarkYText), nameof(TextMarkFillBrush), nameof(TextMarkHasFill),
                     nameof(TextLang), nameof(TextDigits), nameof(TextAlign), nameof(TextAlignLeft), nameof(TextAlignCenter), nameof(TextAlignRight), nameof(TextAlignJustify) })
            OnPropertyChanged(n);
    }

    /// <summary>Writing with letters picked: the colour squares show their fill.</summary>
    private void NotifyColorsOfText()
    {
        if (EditingText?.TextObj is not { } e) return;
        var st = StyleShown;
        var fill = st.Fill ?? EditingText.Fill;
        var hex = fill == None ? None : ParseHex(fill) is { } c ? HexOf(c) : "#000000";
        if (hex == _fillHex) return;
        _syncingColors = true;
        try { _fillHex = hex; NotifyColors(); }
        finally { _syncingColors = false; }
    }

    /// <summary>While writing with letters selected: the fill goes to them (else to the whole text).</summary>
    private bool FillOfSelectedLetters(string hex)
    {
        if (EditingText?.TextObj is not { } e) return false;
        var value = hex == "#000000" && EditingText.Fill == null ? null : hex;
        if (_sel.End > _sel.Start) { TextWillChange?.Invoke(); TextRuns.Apply(e, _sel.Start, _sel.End, s => s.Fill = value); }
        else { var cs = (_caretStyle ?? TextRuns.InsertionStyle(e, _sel.Caret, _sel.Caret)).Copy(); cs.Fill = value; _caretStyle = cs; }
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        TextRestyled?.Invoke();
        Redraw?.Invoke();
        return true;
    }

    // ---- the keys of the editor: Ctrl+Shift+&gt; / &lt; (size), Alt+← / → (tracking or kerning), Alt+↑ / ↓ (leading)
    public void NudgeSize(int dir, double step) { var v = Math.Max(0.5, StyleShown.Size + dir * step); SetStyle(s => s.Size = v); }

    public void NudgeLeading(int dir, double step)
    {
        var st = StyleShown;
        var now = st.Leading > 0 ? st.Leading : st.Size * 1.2;
        var v = Math.Max(0, now + dir * step);
        SetStyle(s => s.Leading = v);
    }

    /// <summary>Alt+← / →: tracking of the letters selected, or kerning after the letter before the caret.</summary>
    public void NudgeSpacing(int dir, double step)
    {
        if (EditingText?.TextObj is not { } e) return;
        if (_sel.End > _sel.Start) { var v = StyleShown.Tracking + dir * step; SetStyle(s => s.Tracking = v); return; }
        if (_sel.Caret <= 0) return;
        var k = TextRuns.StyleAt(e, _sel.Caret - 1).Kern + dir * step;
        TextWillChange?.Invoke();
        TextRuns.Apply(e, _sel.Caret - 1, _sel.Caret, s => s.Kern = k);
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        TextRestyled?.Invoke();
        Redraw?.Invoke();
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
            // the recent fonts (the font list's Recent filter)
            var recent = _main.Settings.RecentFonts;
            recent.RemoveAll(r => r.Equals(value, StringComparison.OrdinalIgnoreCase));
            recent.Insert(0, value);
            if (recent.Count > 12) recent.RemoveRange(12, recent.Count - 12);
            _main.SaveSettings();
        }
    }

    public List<string> FavoriteFonts => _main.Settings.FavoriteFonts;
    public List<string> RecentFonts => _main.Settings.RecentFonts;

    /// <summary>A font starred (or not) in the font list.</summary>
    public void SetFavoriteFont(string name, bool fav)
    {
        var list = _main.Settings.FavoriteFonts;
        list.RemoveAll(f => f.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (fav) list.Add(name);
        _main.SaveSettings();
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
    private static string Nm(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static bool Num(string? text, out double v)
    {
        var t = (text ?? "").Replace("pt", "", StringComparison.OrdinalIgnoreCase).Replace("%", "").Replace("°", "").Replace("(", "").Replace(")", "").Replace(',', '.').Trim();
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
    public string TextTrackingText { get => Nm(StyleShown.Tracking); set { if (Num(value, out var v)) SetStyle(s => s.Tracking = Math.Clamp(v, -1000, 10000)); else OnPropertyChanged(); } }
    public string TextRotationText { get => $"{Nm(StyleShown.Rotation)}°"; set { if (Num(value, out var v)) SetStyle(s => s.Rotation = Math.Clamp(v, -360, 360)); else OnPropertyChanged(); } }

    public static IReadOnlyList<KeyValuePair<string, string>> KerningKinds { get; } =
    [
        new("auto", "Auto"), new("metrics", "Metrics"), new("optical", "Optical"), new("none", "0"),
    ];
    public IReadOnlyList<KeyValuePair<string, string>> KerningItems => KerningKinds;
    public string TextKerning { get => StyleShown.Kerning; set { if (!string.IsNullOrEmpty(value)) SetStyle(s => s.Kerning = value); } }

    /// <summary>The harakat apart from their letters: where (points, right / up) and their own fill.</summary>
    public string TextMarkXText { get => Pt(StyleShown.MarkX); set { if (Num(value, out var v)) SetStyle(s => s.MarkX = Math.Clamp(v, -500, 500)); else OnPropertyChanged(); } }
    public string TextMarkYText { get => Pt(StyleShown.MarkY); set { if (Num(value, out var v)) SetStyle(s => s.MarkY = Math.Clamp(v, -500, 500)); else OnPropertyChanged(); } }
    public bool TextMarkHasFill => StyleShown.MarkFill != null;
    public Brush TextMarkFillBrush => StyleShown.MarkFill is { } h ? SwatchBrush(h) : Brushes.Transparent;

    /// <summary>The colour in front becomes the harakat's (a second click: they take the letters' colour again).</summary>
    [RelayCommand]
    private void ToggleMarkFill()
    {
        var hex = TextMarkHasFill ? null : (_fillHex == None ? None : _fillHex);
        SetStyle(s => s.MarkFill = hex);
    }

    public bool TextUnderline { get => StyleShown.Underline; set => SetStyle(s => s.Underline = value); }
    public bool TextStrike { get => StyleShown.Strike; set => SetStyle(s => s.Strike = value); }
    public bool TextCaps { get => StyleShown.AllCaps; set => SetStyle(s => s.AllCaps = value); }
    public bool TextSmallCaps { get => StyleShown.SmallCaps; set => SetStyle(s => s.SmallCaps = value); }
    public bool TextSuper { get => StyleShown.Superscript; set => SetStyle(s => { s.Superscript = value; if (value) s.Subscript = false; }); }
    public bool TextSub { get => StyleShown.Subscript; set => SetStyle(s => { s.Subscript = value; if (value) s.Superscript = false; }); }
    public bool TextLigatures { get => StyleShown.Ligatures; set => SetStyle(s => s.Ligatures = value); }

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

    /// <summary>The paragraph's alignment (of the whole text).</summary>
    public string TextAlign => EditingText?.TextObj?.Style.Align ?? TextTargets().FirstOrDefault()?.Style.Align ?? _main.Settings.TextDefaults.Align;
    public bool TextAlignLeft => TextAlign == "left";
    public bool TextAlignCenter => TextAlign == "center";
    public bool TextAlignRight => TextAlign == "right";
    public bool TextAlignJustify => TextAlign == "justify";

    [RelayCommand]
    private void SetTextAlign(string? a)
    {
        if (a is not ("left" or "center" or "right" or "justify")) return;
        var targets = TextTargets();
        if (targets.Count > 0 && EditingText == null) Checkpoint();
        if (EditingText != null) TextWillChange?.Invoke();
        foreach (var t in targets) { t.Style.Align = a; if (t.Spans != null) foreach (var sp in t.Spans) sp.Style.Align = a; }
        _main.Settings.TextDefaults.Align = a;
        _main.SaveSettings();
        if (CurrentTab != null && targets.Count > 0) CurrentTab.IsDirty = true;
        NotifyTextStyle();
        TextRestyled?.Invoke();
        Redraw?.Invoke();
    }

    [RelayCommand] private void ToggleUnderline() => TextUnderline = !TextUnderline;
    [RelayCommand] private void ToggleStrike() => TextStrike = !TextStrike;
    [RelayCommand] private void ToggleCaps() => TextCaps = !TextCaps;
    [RelayCommand] private void ToggleSmallCaps() => TextSmallCaps = !TextSmallCaps;
    [RelayCommand] private void ToggleSuper() => TextSuper = !TextSuper;
    [RelayCommand] private void ToggleSub() => TextSub = !TextSub;
}
