using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>A colour of the Swatches panel: None, White and Black first (they stay), then the user's own.</summary>
public sealed partial class SwatchItem : ObservableObject
{
    public required string Hex { get; init; }
    public bool IsNone => Hex == "none";
    /// <summary>None, White, Black: always there (not deleted).</summary>
    public bool IsFixed { get; init; }
    public Brush Brush => AnnotateViewModel.SwatchBrush(Hex);
    public string Name => IsNone ? Loc.T("Color.None") : Hex.ToUpperInvariant();
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// Design Mode's colours, like Illustrator: a Fill and a Stroke for what is drawn next and for what is picked (they change it at
/// once), the stroke's weight, the Swatches & Color panel. X: the other square in front · Shift+X: the two colours swapped ·
/// D: black fill, no stroke · /: None. Knowledge Studio keeps the colours of the letters (the program's).
/// </summary>
public sealed partial class AnnotateViewModel
{
    public const string None = "none";
    private const double PtToPx = 1 / 0.75;   // 1 pt = 1.333 px (96 dpi), as the .ai document writes them

    public ObservableCollection<SwatchItem> Swatches { get; } = [];

    private string _fillHex = "#000000", _strokeHex = None;
    private double _strokeWidth = 1;
    private bool _strokeActive, _syncingColors;

    public string FillHex => _fillHex;
    public string StrokeHex => _strokeHex;
    public Brush FillBrush => SwatchBrush(_fillHex);
    public Brush StrokeBrush => SwatchBrush(_strokeHex);
    public bool FillIsNone => _fillHex == None;
    public bool StrokeIsNone => _strokeHex == None;
    /// <summary>Which square is in front (the swatches and the # field work on it).</summary>
    public bool StrokeActive { get => _strokeActive; set { if (_strokeActive == value) return; _strokeActive = value; NotifyColors(); SaveColors(); } }
    public bool FillActive { get => !_strokeActive; set => StrokeActive = !value; }
    public string ActiveHex => _strokeActive ? _strokeHex : _fillHex;
    /// <summary>The # field: the colour in front without its #, empty for None.</summary>
    public string ActiveHexText => ActiveHex == None ? "" : ActiveHex.TrimStart('#').ToUpperInvariant();
    public bool SwatchesAsList { get => _main.Settings.SwatchesAsList; set { _main.Settings.SwatchesAsList = value; OnPropertyChanged(); _main.SaveSettings(); } }

    /// <summary>The weight of the stroke (pt), like Illustrator's Stroke field.</summary>
    public double StrokeWidth
    {
        get => _strokeWidth;
        set
        {
            var v = Math.Clamp(Math.Round(value, 2), 0, 1000);
            if (Math.Abs(v - _strokeWidth) < 0.001) return;
            _strokeWidth = v;
            if (!_syncingColors)
            {
                var targets = ColorTargets();
                if (targets.Count > 0)
                {
                    if (!_colorLive) Checkpoint();
                    foreach (var s in targets)
                    {
                        s.StrokeWidth = v;
                        // a weight given to a drawing with no stroke gives it the stroke colour (black when None)
                        if (s.StrokeColor == null && v > 0) s.StrokeColor = _strokeHex != None ? _strokeHex : "#000000";
                    }
                    Refresh();
                }
                SaveColors();
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(StrokeWidthText));
        }
    }

    public string StrokeWidthText
    {
        get => $"{_strokeWidth.ToString("0.##", CultureInfo.InvariantCulture)} pt";
        set
        {
            var t = (value ?? "").Replace("pt", "", StringComparison.OrdinalIgnoreCase).Replace(',', '.').Trim();
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) StrokeWidth = v;
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<string> StrokeWeightItems => StrokeWeights;

    /// <summary>The weights of the Stroke list, like Illustrator's.</summary>
    public static IReadOnlyList<string> StrokeWeights { get; } =
        new double[] { 0.25, 0.5, 0.75, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20, 40, 60, 80, 100 }
            .Select(v => v.ToString("0.##", CultureInfo.InvariantCulture) + " pt").ToList();

    // ------------------------------------------------------------------ reading colours
    public static Color? ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex == None) return null;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 3) h = string.Concat(h.Select(ch => $"{ch}{ch}"));
        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8 & 0xFF), (byte)(v & 0xFF));
    }

    public static string HexOf(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static readonly Dictionary<string, Brush> _brushes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A swatch's brush; None shows as white with Illustrator's red slash (drawn by the view).</summary>
    public static Brush SwatchBrush(string hex)
    {
        if (_brushes.TryGetValue(hex, out var b)) return b;
        var c = ParseHex(hex);
        b = c is { } col ? new SolidColorBrush(col) : Brushes.White;
        b.Freeze();
        _brushes[hex] = b;
        return b;
    }

    /// <summary>A drawing's fill in Design Mode (null: None).</summary>
    public Color? FillOf(Segment s) => s.Fill == None ? null : ParseHex(s.Fill) ?? Colors.Black;
    /// <summary>A drawing's stroke (null: none).</summary>
    public Color? StrokeOf(Segment s) => s.StrokeColor is { } h && (s.StrokeWidth ?? 1) > 0 ? ParseHex(h) : null;
    /// <summary>The weight of a drawing's stroke in pixels.</summary>
    public double StrokePxOf(Segment s) => StrokeOf(s) == null ? 0 : (s.StrokeWidth ?? 1) * PtToPx;

    // ------------------------------------------------------------------ the colours kept
    private void LoadColors()
    {
        var st = _main.Settings;
        _fillHex = Norm(st.DesignFill) ?? "#000000";
        _strokeHex = Norm(st.DesignStroke) ?? None;
        _strokeWidth = st.DesignStrokeWidth > 0 ? st.DesignStrokeWidth : 1;
        _strokeActive = st.DesignStrokeActive;
        LoadSwatches();
    }

    private static string? Norm(string? hex) => hex == None ? None : ParseHex(hex) is { } c ? HexOf(c) : null;

    private void SaveColors()
    {
        if (_syncingColors) return;
        var st = _main.Settings;
        st.DesignFill = _fillHex;
        st.DesignStroke = _strokeHex;
        st.DesignStrokeWidth = _strokeWidth;
        st.DesignStrokeActive = _strokeActive;
        if (!_colorLive) _main.SaveSettings();
    }

    private void LoadSwatches()
    {
        Swatches.Clear();
        Swatches.Add(new SwatchItem { Hex = None, IsFixed = true });
        Swatches.Add(new SwatchItem { Hex = "#FFFFFF", IsFixed = true });
        Swatches.Add(new SwatchItem { Hex = "#000000", IsFixed = true });
        foreach (var h in _main.Settings.Swatches.Select(Norm).OfType<string>().Where(h => h != None).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!Swatches.Any(x => string.Equals(x.Hex, h, StringComparison.OrdinalIgnoreCase))) Swatches.Add(new SwatchItem { Hex = h });
        MarkSwatch();
    }

    private void MarkSwatch()
    {
        foreach (var w in Swatches) w.IsSelected = string.Equals(w.Hex, ActiveHex, StringComparison.OrdinalIgnoreCase);
    }

    private void NotifyColors()
    {
        OnPropertyChanged(nameof(ColorsApply));
        foreach (var n in new[] { nameof(FillHex), nameof(StrokeHex), nameof(FillBrush), nameof(StrokeBrush), nameof(FillIsNone), nameof(StrokeIsNone),
                     nameof(StrokeActive), nameof(FillActive), nameof(ActiveHex), nameof(ActiveHexText), nameof(StrokeWidth), nameof(StrokeWidthText) })
            OnPropertyChanged(n);
        MarkSwatch();
    }

    /// <summary>A new drawing takes the colours in use (black fill, no stroke by default).</summary>
    private void ApplyCurrentColors(Segment made)
    {
        made.Fill = _fillHex == "#000000" ? null : _fillHex;
        made.StrokeColor = _strokeHex == None ? null : _strokeHex;
        made.StrokeWidth = _strokeHex == None ? null : _strokeWidth;
    }

    /// <summary>What a colour changes: the picked drawings (Selection tool), or the stroke in hand.</summary>
    private List<Segment> ColorTargets()
    {
        var list = new List<Segment>();
        if (Item == null) return list;
        // Knowledge Studio: the shapes only (the brush strokes keep the colours of their letters)
        if (EditingText is { } et) { list.Add(et); return list; }
        if (IsSelectMode) list.AddRange(Selection.Where(s => IsText(s) || s.Brush != null && s.Stroke is { Count: > 0 } && (IsDesign || s.Shape != null)));
        else if (SelectedStroke is { } s && (IsDesign || s.Shape != null)) list.Add(s);
        return list;
    }

    /// <summary>The squares show the colours of what is picked (like Illustrator), without changing it.</summary>
    public void SyncColorsFromSelection()
    {
        if (_colorLive) return;
        var t = ColorTargets();
        if (t.Count == 0) return;
        var s = t[0];
        var fill = s.Fill == None ? None : HexOf(FillOf(s) ?? Colors.Black);
        var stroke = s.StrokeColor is { } h && ParseHex(h) is { } c ? HexOf(c) : None;
        var w = s.StrokeWidth ?? _strokeWidth;
        if (fill == _fillHex && stroke == _strokeHex && Math.Abs(w - _strokeWidth) < 0.001) return;
        _syncingColors = true;
        try { _fillHex = fill; _strokeHex = stroke; _strokeWidth = w; NotifyColors(); }
        finally { _syncingColors = false; }
    }

    // ------------------------------------------------------------------ changing colours
    private bool _colorLive;

    /// <summary>The spectrum dragged: one step of Ctrl+Z for the whole drag.</summary>
    public void BeginColorDrag()
    {
        if (ColorTargets().Count > 0) Checkpoint();
        _colorLive = true;
    }

    public void EndColorDrag()
    {
        _colorLive = false;
        SaveColors();
        Refresh();
    }

    /// <summary>A colour for the fill or the stroke: kept for the next drawings, and given to what is picked.</summary>
    public void SetColor(string hex, bool stroke)
    {
        hex = Norm(hex) ?? None;
        if (stroke ? hex == _strokeHex : hex == _fillHex) return;
        if (stroke) _strokeHex = hex; else _fillHex = hex;
        // writing: the fill goes to the letters selected (or the next ones typed), like Illustrator
        if (!stroke && FillOfSelectedLetters(hex)) { NotifyColors(); SaveColors(); return; }
        var targets = ColorTargets();
        if (targets.Count > 0)
        {
            if (!_colorLive) Checkpoint();
            foreach (var s in targets)
            {
                if (stroke)
                {
                    s.StrokeColor = hex == None ? null : hex;
                    if (hex != None && (s.StrokeWidth ?? 0) <= 0) s.StrokeWidth = _strokeWidth > 0 ? _strokeWidth : 1;
                }
                else s.Fill = hex == "#000000" ? null : hex;
            }
            if (CurrentTab != null) CurrentTab.IsDirty = true;
            if (_colorLive) Redraw?.Invoke(); else Refresh();
        }
        NotifyColors();
        SaveColors();
    }

    /// <summary>The colour of the square in front.</summary>
    public void SetActiveColor(string hex) => SetColor(hex, _strokeActive);

    /// <summary>The # field: a colour typed (3 or 6 digits).</summary>
    public bool SetActiveHexText(string text)
    {
        if (ParseHex(text) is not { } c) { OnPropertyChanged(nameof(ActiveHexText)); return false; }
        SetActiveColor(HexOf(c));
        return true;
    }

    [RelayCommand] private void ActivateFill() => StrokeActive = false;
    [RelayCommand] private void ActivateStroke() => StrokeActive = true;

    /// <summary>X: the other square comes in front.</summary>
    [RelayCommand] public void SwapActive() => StrokeActive = !StrokeActive;

    /// <summary>A drawing with colours of its own (Design Mode, or a shape coloured in Knowledge Studio).</summary>
    public bool HasOwnColors(Segment s) => IsDesign || IsText(s) || s.Shape != null && (s.Fill != null || s.StrokeColor != null);

    /// <summary>Knowledge Studio: the colour squares are dim while only brush strokes are picked (they keep their letters' colours).</summary>
    public bool ColorsApply => IsDesign || !HasSelection && SelectedStroke == null || ColorTargets().Count > 0;

    /// <summary>Shift+X: the fill takes the stroke's colour and the stroke the fill's.</summary>
    [RelayCommand]
    public void SwapColors()
    {
        var (f, st) = (_fillHex, _strokeHex);
        var targets = ColorTargets();
        if (targets.Count > 0) Checkpoint();
        _colorLive = true;
        try { SetColor(st, stroke: false); SetColor(f, stroke: true); }
        finally { _colorLive = false; }
        SaveColors();
        if (targets.Count > 0) Refresh();
    }

    /// <summary>D: black fill and no stroke (Illustrator's default).</summary>
    [RelayCommand]
    public void DefaultColors()
    {
        var targets = ColorTargets();
        if (targets.Count > 0) Checkpoint();
        _colorLive = true;
        try { SetColor("#000000", stroke: false); SetColor(None, stroke: true); }
        finally { _colorLive = false; }
        SaveColors();
        if (targets.Count > 0) Refresh();
    }

    /// <summary>/: None for the square in front.</summary>
    [RelayCommand] public void NoneColor() => SetActiveColor(None);

    [RelayCommand] private void PickSwatch(SwatchItem? w) { if (w != null) SetActiveColor(w.Hex); }
    [RelayCommand] private void PickFillSwatch(SwatchItem? w) { if (w != null) { StrokeActive = false; SetColor(w.Hex, stroke: false); } }
    [RelayCommand] private void PickStrokeSwatch(SwatchItem? w) { if (w != null) { StrokeActive = true; SetColor(w.Hex, stroke: true); } }

    /// <summary>+ of the Swatches panel: the colour in front becomes a swatch.</summary>
    [RelayCommand]
    private void AddSwatch()
    {
        var hex = ActiveHex;
        if (hex == None || Swatches.Any(x => string.Equals(x.Hex, hex, StringComparison.OrdinalIgnoreCase))) { MarkSwatch(); return; }
        Swatches.Add(new SwatchItem { Hex = hex });
        _main.Settings.Swatches = Swatches.Where(x => !x.IsFixed).Select(x => x.Hex).ToList();
        _main.SaveSettings();
        MarkSwatch();
    }

    /// <summary>The bin of the Swatches panel: the swatch picked goes (None, White and Black stay).</summary>
    [RelayCommand]
    private void DeleteSwatch(SwatchItem? w)
    {
        w ??= Swatches.FirstOrDefault(x => x.IsSelected && !x.IsFixed);
        if (w == null || w.IsFixed) return;
        Swatches.Remove(w);
        _main.Settings.Swatches = Swatches.Where(x => !x.IsFixed).Select(x => x.Hex).ToList();
        _main.SaveSettings();
    }

    [RelayCommand] private void ToggleSwatchView() => SwatchesAsList = !SwatchesAsList;

    /// <summary>A double click on a square: Windows' colour window for it.</summary>
    public Func<Color?, Color?>? PickColorDialog { get; set; }

    [RelayCommand]
    private void EditColor(string? which)
    {
        bool stroke = which == "stroke" || which == null && _strokeActive;
        StrokeActive = stroke;
        if (PickColorDialog?.Invoke(ParseHex(stroke ? _strokeHex : _fillHex)) is { } c) SetColor(HexOf(c), stroke);
    }
}
