using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>
/// NEURAINK's own text editor, laid over the text being written (in its box's units, so it zooms and turns with it). What is
/// typed goes straight into the text's runs and is drawn by the engine — what shows while writing is the text itself. It
/// keeps the caret and the selection, moves through Arabic and Latin words in their visual order, and has the shortcuts of
/// Illustrator's Type tool: Shift / Ctrl with the arrows, Ctrl+A, Ctrl+C / X / V, Ctrl+Z / Ctrl+Shift+Z, Ctrl+Shift+&gt; / &lt;
/// (size), Alt+← / → (tracking of a selection, kerning at the caret), Alt+↑ / ↓ (leading), Esc to finish.
/// </summary>
public sealed class TextEditorSurface : FrameworkElement
{
    private readonly AnnotateViewModel _vm;
    public Segment Segment { get; }
    private TextData T => Segment.TextObj!;

    /// <summary>The caret (where typing goes) and the other end of the selection.</summary>
    public int Caret { get; private set; }
    public int Anchor { get; private set; }
    public int SelStart => Math.Min(Caret, Anchor);
    public int SelEnd => Math.Max(Caret, Anchor);

    private readonly System.Windows.Threading.DispatcherTimer _blink;
    private bool _caretOn = true;
    private double? _goalX;   // ↑ ↓ keep the caret's x
    private readonly List<(string Json, int Caret, int Anchor)> _undo = [], _redo = [];
    private readonly Brush _selBrush, _caretBrush;

    /// <summary>Esc: the writing is finished.</summary>
    public event Action? Finished;

    public TextEditorSurface(AnnotateViewModel vm, Segment seg, Color accent)
    {
        _vm = vm;
        Segment = seg;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.IBeam;
        InputMethod.SetIsInputMethodEnabled(this, true);
        _selBrush = new SolidColorBrush(Color.FromArgb(90, accent.R, accent.G, accent.B));
        _caretBrush = new SolidColorBrush(accent);
        Caret = Anchor = T.Content.Length;
        _blink = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(530) };
        _blink.Tick += (_, _) => { _caretOn = !_caretOn; InvalidateVisual(); };
        _blink.Start();
        Unloaded += (_, _) => _blink.Stop();
        Place();
    }

    /// <summary>The caret at a place (a click on the text: where it was clicked).</summary>
    public void SetCaret(int caret, int? anchor = null)
    {
        Caret = Math.Clamp(caret, 0, T.Content.Length);
        Anchor = Math.Clamp(anchor ?? caret, 0, T.Content.Length);
        Changed(selectionOnly: true);
    }

    public void SelectAll() => SetCaret(T.Content.Length, 0);

    /// <summary>Ctrl+Z / Ctrl+Shift+Z of the editor.</summary>
    public void Undo() => Restore(_undo, _redo);
    public void Redo() => Restore(_redo, _undo);

    // ------------------------------------------------------------------ place and draw
    private TextEngine.Layout Layout => TextLayout.LayoutOf(T);

    /// <summary>Over the text: its box (with room for the caret), through the text's placement on the artboard.</summary>
    public void Place()
    {
        var box = Layout.Box;
        Width = Math.Max(4, box.Width) + 8;
        Height = Math.Max(4, box.Height) + 4;
        var m = Matrix.Identity;
        m.Translate(-4, -2);
        m.Append(TextLayout.PlacementOf(T, box));
        RenderTransform = new MatrixTransform(m);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new TranslateTransform(4, 2));
        // a hit area over the whole box (clicks land here)
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(-4, -2, Width, Height));
        var lay = Layout;
        // the selection: each line's characters in it, in visual runs
        if (SelEnd > SelStart)
            foreach (var l in lay.Lines)
            {
                var xs = l.Chars.Where(c => c.Key >= SelStart && c.Key < SelEnd).Select(c => c.Value).OrderBy(v => v.X0).ToList();
                if (l.VerticalTops is { } vt)
                {
                    foreach (var kv in vt.Where(q => q.Key >= SelStart && q.Key < SelEnd))
                        dc.DrawRectangle(_selBrush, null, new Rect(0, kv.Value.Top, Width - 8, Math.Max(1, kv.Value.Bottom - kv.Value.Top)));
                    continue;
                }
                double top = l.Baseline - l.Ascent, bottom = l.Baseline + Math.Max(2, l.Height - l.Ascent);
                int i = 0;
                while (i < xs.Count)
                {
                    double a = xs[i].X0, b = xs[i].X1;
                    while (i + 1 < xs.Count && xs[i + 1].X0 <= b + 0.5) { i++; b = Math.Max(b, xs[i].X1); }
                    dc.DrawRectangle(_selBrush, null, new Rect(a, top, Math.Max(1, b - a), bottom - top));
                    i++;
                }
            }
        if (_caretOn && IsKeyboardFocused)
        {
            var (p0, p1) = CaretLine(Caret);
            dc.DrawLine(new Pen(_caretBrush, 1.4 / Zoom()), p0, p1);
        }
        dc.Pop();
    }

    private double Zoom()
    {
        // the artboard's zoom (the editor lives in its units): the caret stays thin on screen
        var src = PresentationSource.FromVisual(this);
        if (src?.CompositionTarget == null) return 1;
        try
        {
            var t = TransformToAncestor((Visual)src.RootVisual).Transform(new Point(1, 0)) - TransformToAncestor((Visual)src.RootVisual).Transform(new Point(0, 0));
            return Math.Max(0.05, t.Length);
        }
        catch { return 1; }
    }

    // ------------------------------------------------------------------ carets
    /// <summary>The line a caret position is on (at a wrap: the line that starts there).</summary>
    private TextEngine.Line? LineOf(int i)
    {
        var lines = Layout.Lines;
        if (lines.Count == 0) return null;
        for (int k = 0; k < lines.Count; k++)
        {
            var l = lines[k];
            bool last = k == lines.Count - 1;
            if (i >= l.Start && (i < l.End || i == l.End && (last || lines[k + 1].Start > i))) return l;
        }
        return lines[^1];
    }

    /// <summary>Where the caret at <paramref name="i"/> is on its line (before character i, in its direction).</summary>
    private static double CaretX(TextEngine.Line l, int i)
    {
        if (l.Chars.TryGetValue(i, out var c)) return c.Rtl ? c.X1 : c.X0;
        if (l.Chars.TryGetValue(i - 1, out var b)) return b.Rtl ? b.X0 : b.X1;
        return l.ParagraphRtl ? Math.Max(l.StartX, l.EndX) : Math.Min(l.StartX, l.EndX);
    }

    private (Point, Point) CaretLine(int i)
    {
        var l = LineOf(i);
        if (l == null) { double h = TextLayout.LeadingPx(T.Style); return (new Point(0, 0), new Point(0, h)); }
        if (l.VerticalTops is { } vt)
        {
            double y = vt.TryGetValue(i, out var v) ? v.Top : vt.TryGetValue(i - 1, out var p) ? p.Bottom : 0;
            return (new Point(0, y), new Point(Width - 8, y));
        }
        double x = CaretX(l, i);
        return (new Point(x, l.Baseline - l.Ascent), new Point(x, l.Baseline + Math.Max(2, l.Height - l.Ascent)));
    }

    /// <summary>The caret position nearest a point of the box.</summary>
    public int HitIndex(Point local)
    {
        var lay = Layout;
        if (lay.Lines.Count == 0) return 0;
        var l0 = lay.Lines[0];
        if (l0.VerticalTops is { } vt)
        {
            foreach (var kv in vt.OrderBy(q => q.Value.Top)) if (local.Y < (kv.Value.Top + kv.Value.Bottom) / 2) return kv.Key;
            return T.Content.Length;
        }
        var line = lay.Lines.OrderBy(l => local.Y < l.Baseline - l.Ascent ? (l.Baseline - l.Ascent) - local.Y : local.Y > l.Baseline + (l.Height - l.Ascent) ? local.Y - (l.Baseline + l.Height - l.Ascent) : 0).First();
        int best = line.Start;
        double bestD = double.MaxValue;
        for (int i = line.Start; i <= line.End; i++)
        {
            double d = Math.Abs(CaretX(line, i) - local.X);
            if (d < bestD - 0.01) { bestD = d; best = i; }
        }
        return best;
    }

    /// <summary>← → in visual order: the next caret position to the left or right on the line; past its end, the next line.</summary>
    private int MoveVisual(int i, int dir)
    {
        var l = LineOf(i);
        if (l == null) return i;
        if (l.VerticalTops != null) return Math.Clamp(i + dir, 0, T.Content.Length);
        double x = CaretX(l, i);
        int best = -1;
        double bestX = dir > 0 ? double.MaxValue : double.MinValue;
        for (int k = l.Start; k <= l.End; k++)
        {
            if (k == i) continue;
            double kx = CaretX(l, k);
            if (dir > 0 ? kx > x + 0.01 && kx < bestX : kx < x - 0.01 && kx > bestX) { bestX = kx; best = k; }
        }
        if (best >= 0) return best;
        // the edge of the line: on to the next or the previous one (right to left: → goes back)
        bool forward = dir > 0 ^ l.ParagraphRtl;
        return forward ? Math.Min(T.Content.Length, l.End + (l.End < T.Content.Length && T.Content[l.End] == '\n' ? 1 : 0)) : Math.Max(0, l.Start - (l.Start > 0 && T.Content[l.Start - 1] == '\n' ? 1 : 0));
    }

    private int MoveLine(int i, int dir)
    {
        var lines = Layout.Lines;
        var l = LineOf(i);
        if (l == null) return i;
        int k = lines.IndexOf(l) + dir;
        if (l.VerticalTops != null) return dir < 0 ? 0 : T.Content.Length;
        if (k < 0) return 0;
        if (k >= lines.Count) return T.Content.Length;
        double x = _goalX ?? CaretX(l, i);
        _goalX = x;
        var t = lines[k];
        int best = t.Start;
        double bestD = double.MaxValue;
        for (int j = t.Start; j <= t.End; j++) { double d = Math.Abs(CaretX(t, j) - x); if (d < bestD - 0.01) { bestD = d; best = j; } }
        return best;
    }

    private int WordEdge(int i, int dir)
    {
        var s = T.Content;
        if (dir > 0)
        {
            while (i < s.Length && !char.IsLetterOrDigit(s[i])) i++;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || TextEngine.IsMark(s[i]))) i++;
        }
        else
        {
            while (i > 0 && !char.IsLetterOrDigit(s[i - 1])) i--;
            while (i > 0 && (char.IsLetterOrDigit(s[i - 1]) || TextEngine.IsMark(s[i - 1]))) i--;
        }
        return i;
    }

    // ------------------------------------------------------------------ editing
    /// <summary>The text as it is now, for Ctrl+Z (before a change from the bar or the panel too).</summary>
    public void Snapshot()
    {
        _undo.Add((JsonSerializer.Serialize(T), Caret, Anchor));
        if (_undo.Count > 200) _undo.RemoveAt(0);
        _redo.Clear();
    }

    private void Restore(List<(string Json, int Caret, int Anchor)> from, List<(string Json, int Caret, int Anchor)> to)
    {
        if (from.Count == 0) return;
        to.Add((JsonSerializer.Serialize(T), Caret, Anchor));
        var (json, c, a) = from[^1];
        from.RemoveAt(from.Count - 1);
        var back = JsonSerializer.Deserialize<TextData>(json)!;
        T.Content = back.Content; T.Spans = back.Spans; T.Style = back.Style;
        Caret = Math.Min(c, T.Content.Length); Anchor = Math.Min(a, T.Content.Length);
        Changed();
    }

    /// <summary>Text typed over the selection, in the style of the caret (or the style chosen for it).</summary>
    public void Insert(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Length == 0) return;
        Snapshot();
        var style = _vm.TakeCaretStyle() ?? TextRuns.InsertionStyle(T, SelStart, SelEnd);
        int at = SelStart;
        TextRuns.Replace(T, SelStart, SelEnd, text, style);
        Caret = Anchor = at + text.Length;
        Changed();
    }

    private void DeleteRange(int a, int b)
    {
        if (b <= a) return;
        Snapshot();
        TextRuns.Replace(T, a, b, "", TextRuns.InsertionStyle(T, a, b));
        Caret = Anchor = a;
        Changed();
    }

    /// <summary>The text changed (or only the selection): drawn again, and the bar shows the caret's settings.</summary>
    private void Changed(bool selectionOnly = false)
    {
        _caretOn = true;
        _blink.Stop(); _blink.Start();
        _vm.EditSelection(SelStart, SelEnd, Caret);
        if (!selectionOnly) _vm.TextEdited();
        Place();
    }

    /// <summary>A setting changed from the bar or the Character panel: the text is laid out again.</summary>
    public void Restyled() => Place();

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        var s = e.Text;
        if (string.IsNullOrEmpty(s) || s.Any(c => c < 0x20 && c != '\n' && c != '\r' && c != '\t')) return;
        Insert(s.Replace('\t', ' '));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        int len = T.Content.Length;
        void Go(int to) { Caret = Math.Clamp(to, 0, len); if (!shift) Anchor = Caret; Changed(selectionOnly: true); }
        if (key is not (Key.Up or Key.Down)) _goalX = null;
        switch (key)
        {
            case Key.Escape: Finished?.Invoke(); break;
            // Alt + arrows: tracking (a selection) or kerning (at the caret); leading
            case Key.Left or Key.Right when alt:
                _vm.NudgeSpacing(key == Key.Right ^ T.Rtl ? 1 : -1, shift ? 100 : 20);
                break;
            case Key.Up or Key.Down when alt:
                _vm.NudgeLeading(key == Key.Up ? -1 : 1, shift ? 10 : 2);
                break;
            case Key.Left: Go(ctrl ? WordEdge(Caret, T.Rtl ? 1 : -1) : !shift && SelEnd > SelStart ? (T.Rtl ? SelEnd : SelStart) : MoveVisual(Caret, -1)); break;
            case Key.Right: Go(ctrl ? WordEdge(Caret, T.Rtl ? -1 : 1) : !shift && SelEnd > SelStart ? (T.Rtl ? SelStart : SelEnd) : MoveVisual(Caret, 1)); break;
            case Key.Up: Go(MoveLine(Caret, -1)); break;
            case Key.Down: Go(MoveLine(Caret, 1)); break;
            case Key.Home: Go(ctrl ? 0 : LineOf(Caret)?.Start ?? 0); break;
            case Key.End: Go(ctrl ? len : LineOf(Caret)?.End ?? len); break;
            case Key.Back:
                if (SelEnd > SelStart) DeleteRange(SelStart, SelEnd);
                else if (Caret > 0) DeleteRange(ctrl ? WordEdge(Caret, -1) : Caret - (Caret >= 2 && char.IsLowSurrogate(T.Content[Caret - 1]) ? 2 : 1), Caret);
                break;
            case Key.Delete:
                if (SelEnd > SelStart) DeleteRange(SelStart, SelEnd);
                else if (Caret < len) DeleteRange(Caret, ctrl ? WordEdge(Caret, 1) : Caret + (char.IsHighSurrogate(T.Content[Caret]) && Caret + 1 < len ? 2 : 1));
                break;
            case Key.Enter: Insert("\n"); break;
            case Key.Tab: Insert(" "); break;
            case Key.A when ctrl: SelectAll(); break;
            case Key.C when ctrl: Copy(); break;
            case Key.X when ctrl: Copy(); DeleteRange(SelStart, SelEnd); break;
            case Key.V when ctrl: try { if (Clipboard.ContainsText()) Insert(Clipboard.GetText()); } catch { } break;
            case Key.Z when ctrl && shift: Restore(_redo, _undo); break;
            case Key.Z when ctrl: Restore(_undo, _redo); break;
            case Key.Y when ctrl: Restore(_redo, _undo); break;
            // Ctrl+Shift+> / <: the size up / down (2 pt; with Alt: 10)
            case Key.OemPeriod when ctrl && shift: _vm.NudgeSize(1, alt ? 10 : 2); break;
            case Key.OemComma when ctrl && shift: _vm.NudgeSize(-1, alt ? 10 : 2); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Copy()
    {
        if (SelEnd <= SelStart) return;
        try { Clipboard.SetText(T.Content[SelStart..SelEnd]); } catch { }
    }

    // ------------------------------------------------------------------ the mouse
    private bool _dragging;

    private Point Local(MouseEventArgs e) => e.GetPosition(this) - new Vector(4, 2);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        int i = HitIndex(Local(e));
        if (e.ClickCount == 2) { SetCaret(WordEdge(i, 1), WordEdge(i, -1)); }
        else if (e.ClickCount >= 3)
        {
            // the paragraph
            int a = T.Content.LastIndexOf('\n', Math.Max(0, i - 1)) + 1, b = T.Content.IndexOf('\n', i);
            SetCaret(b < 0 ? T.Content.Length : b, i > 0 && a <= i ? a : 0);
        }
        else
        {
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            SetCaret(i, shift ? Anchor : i);
            _dragging = true;
            CaptureMouse();
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return;
        Caret = HitIndex(Local(e));
        Changed(selectionOnly: true);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { _caretOn = true; InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
}
