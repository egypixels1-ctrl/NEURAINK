using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;
using Neuraink.Core;
using Shapes = System.Windows.Shapes;

namespace Neuraink.App.Views;

/// <summary>
/// The pasteboard and the artboards: the page sits in the middle of a pasteboard about 11.5 m wide (twice Illustrator's), so
/// what lies outside the artboards can be picked and moved like the rest; it grows when something goes past it. Design Mode
/// draws its artboards there (their page colour, their names above them), and the Artboard tool (Shift+O) moves, sizes and
/// copies them: Alt + drag makes a copy — with what is on it by default; the mouse wheel switches, the tip by the mouse says so.
/// </summary>
public partial class AnnotateView
{
    /// <summary>Where the page's corner is on the pasteboard (pasteboard pixels).</summary>
    private Vector _origin;
    private double _world;

    /// <summary>The pasteboard sized round the page (and the artboards, and what lies about); the view stays where it was.</summary>
    private void UpdateWorld()
    {
        if (_vm?.Image is not { } img) return;
        double w = img.PixelWidth, h = img.PixelHeight;
        // everything the document has: the page, its artboards, its drawings
        var all = new Rect(0, 0, w, h);
        if (_vm.HasFrames) all.Union(_vm.FramesBounds());
        try { var c = _vm.ContentBounds(); if (!c.IsEmpty) all.Union(c); } catch { }
        double half = Math.Max(Math.Max(Math.Abs(all.Left - w / 2), Math.Abs(all.Right - w / 2)), Math.Max(Math.Abs(all.Top - h / 2), Math.Abs(all.Bottom - h / 2)));
        double world = Math.Max(AnnotateViewModel.Pasteboard, 2 * half + 4000);
        var origin = new Vector(Math.Round(world / 2 - w / 2), Math.Round(world / 2 - h / 2));
        bool moved = origin != _origin && _world > 0;
        var shift = origin - _origin;
        _world = world;
        _origin = origin;
        Paper.Width = Paper.Height = world;
        Page.Width = w;
        Page.Height = h;
        Page.Margin = new Thickness(origin.X, origin.Y, 0, 0);
        // the page itself: Design Mode draws its artboards instead
        bool frames = _vm.HasFrames;
        PaperSheet.Visibility = Pic.Visibility = frames ? Visibility.Hidden : Visibility.Visible;
        if (moved)
        {
            Scroller.UpdateLayout();
            Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + shift.X * _zoom);
            Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + shift.Y * _zoom);
        }
    }

    /// <summary>The speed test: one whole drawing of the picture, in milliseconds.</summary>
    public double MeasureDraw()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Draw();
        return sw.Elapsed.TotalMilliseconds;
    }

    /// <summary>The speed test: one move of floating drawings (what the mouse costs now), in milliseconds.</summary>
    public double MeasureFloat()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        OnFloated();
        return sw.Elapsed.TotalMilliseconds;
    }

    /// <summary>The view fitted to the artboards (the screenshot test).</summary>
    public void FitNow() => Fit();

    /// <summary>A point of the page brought to the middle of the view.</summary>
    private void CenterOn(Point p)
    {
        Scroller.UpdateLayout();
        var now = Overlay.TranslatePoint(p, Scroller);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + now.X - Scroller.ViewportWidth / 2);
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + now.Y - Scroller.ViewportHeight / 2);
    }

    /// <summary>What the view fits to: all the artboards (Design Mode), or the page.</summary>
    private Rect FitBox() => _vm?.HasFrames == true ? _vm.FramesBounds() : _vm?.Image is { } img ? new Rect(0, 0, img.PixelWidth, img.PixelHeight) : Rect.Empty;

    /// <summary>The view shows nothing of the document (a tab saved by an older version, or scrolled far away).</summary>
    private bool ViewIsLost()
    {
        var box = FitBox();
        if (box.IsEmpty || Scroller.ViewportWidth <= 0) return false;
        var a = Scroller.TranslatePoint(new Point(0, 0), Overlay);
        var b = Scroller.TranslatePoint(new Point(Scroller.ViewportWidth, Scroller.ViewportHeight), Overlay);
        return !new Rect(a, b).IntersectsWith(box);
    }

    // ------------------------------------------------------------------ the artboards drawn
    private void OnFramesRedraw() => DrawFrames();

    private void DrawFrames()
    {
        var pt = System.Diagnostics.Stopwatch.StartNew();
        try { DrawFramesNow(); } finally { PerfLog.Took("artboard frames", pt.Elapsed.TotalMilliseconds); }
    }

    private void DrawFramesNow()
    {
        Boards.Children.Clear();
        FrameLabels.Children.Clear();
        if (_vm == null || !_vm.HasFrames) return;
        double px = 1 / _zoom;
        var page = _vm.PageColorOrNull();
        var rects = _vm.FrameRects();
        var frames = _vm.Frames;
        bool editing = _vm.FrameEditing;
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            // a soft shadow, then the page in its colour (transparent: grey and white squares)
            var shadow = new Shapes.Rectangle { Width = r.Width, Height = r.Height, Fill = new SolidColorBrush(Color.FromArgb(50, 0, 0, 0)) };
            Canvas.SetLeft(shadow, r.X + 3 * px); Canvas.SetTop(shadow, r.Y + 3 * px);
            Boards.Children.Add(shadow);
            var sheet = new Shapes.Rectangle { Width = r.Width, Height = r.Height, Fill = page is { } pc ? new SolidColorBrush(pc) : Checker(px) };
            Canvas.SetLeft(sheet, r.X); Canvas.SetTop(sheet, r.Y);
            Boards.Children.Add(sheet);
            bool cur = i == _vm.CurrentFrame, picked = _vm.IsFramePicked(i);
            // the picked ones framed in the brand colour (several: all of them)
            if (picked && (rects.Count > 1 || editing))
            {
                var ring = new Shapes.Rectangle { Width = r.Width + 2 * px, Height = r.Height + 2 * px, Stroke = new SolidColorBrush(Accent), StrokeThickness = (cur ? 1.6 : 1.1) * px };
                Canvas.SetLeft(ring, r.X - px); Canvas.SetTop(ring, r.Y - px);
                Boards.Children.Add(ring);
            }
            // its name above it: click → picked (Ctrl / Shift: more) · drag → moved with what is on it · Alt + drag → a copy · double click → renamed
            var name = new TextBlock
            {
                Text = $"{i + 1:00} - {frames[i].Name}", FontSize = 12 * px, Cursor = Cursors.SizeAll, Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(picked ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0xB8, 0xB8, 0xB8)), FontWeight = picked ? FontWeights.SemiBold : FontWeights.Normal,
                Padding = new Thickness(0, 0, 0, 3 * px), MaxWidth = Math.Max(40 * px, r.Width), TextTrimming = TextTrimming.CharacterEllipsis, Tag = i,
                ToolTip = Loc.T("Artboards.LabelTip") + "\n" + Loc.T("Artboards.CopyTip"),
            };
            name.MouseLeftButtonDown += OnFrameLabelDown;
            name.MouseMove += OnFrameLabelMove;
            name.MouseLeftButtonUp += OnFrameLabelUp;
            name.MouseRightButtonUp += OnFrameLabelRight;
            Canvas.SetLeft(name, r.X);
            Canvas.SetTop(name, r.Y - 20 * px);
            FrameLabels.Children.Add(name);
        }
        // the Artboard tool (or an artboard taken by its name): the + on each side of the one picked, and its handles
        if (editing && _vm.PickedFrameCount == 1 && _vm.CurrentFrame < rects.Count)
        {
            var r = rects[_vm.CurrentFrame];
            foreach (var (side, x, y) in new[] { ("right", r.Right + 18 * px, r.Y + r.Height / 2), ("left", r.X - 18 * px, r.Y + r.Height / 2), ("down", r.X + r.Width / 2, r.Bottom + 18 * px), ("up", r.X + r.Width / 2, r.Y - 34 * px) })
            {
                var plus = new Border
                {
                    Width = 22 * px, Height = 22 * px, CornerRadius = new CornerRadius(11 * px), Background = new SolidColorBrush(Accent), Cursor = Cursors.Hand,
                    Child = new TextBlock { Text = "+", FontSize = 15 * px, Foreground = OnAccent(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2 * px, 0, 0) },
                    ToolTip = Loc.T("Artboards.AddSide"), Tag = side, Opacity = 0.92,
                };
                plus.MouseLeftButtonDown += (s, e) => { _vm?.AddFrame((string)((FrameworkElement)s).Tag); e.Handled = true; };
                Canvas.SetLeft(plus, x - 11 * px); Canvas.SetTop(plus, y - 11 * px);
                FrameLabels.Children.Add(plus);
            }
            foreach (var h in FrameHandles(r))
            {
                // the handle under the mouse: bigger, in the brand colour (it is the one a press takes)
                bool hot = _hotHandle == (h.Dx, h.Dy);
                double size = (hot ? 11 : 8) * px;
                var dot = new Shapes.Rectangle { Width = size, Height = size, Fill = hot ? new SolidColorBrush(Accent) : Brushes.White, Stroke = new SolidColorBrush(Accent), StrokeThickness = px, IsHitTestVisible = false };
                Canvas.SetLeft(dot, h.P.X - size / 2); Canvas.SetTop(dot, h.P.Y - size / 2);
                FrameLabels.Children.Add(dot);
            }
        }
    }

    // ---- the mouse over an artboard (Artboard tool, or one taken by its name): an arrow on its handles, like Illustrator
    private (int, int)? _hotHandle;

    /// <summary>The arrow for a handle: ↖↘ / ↗↙ on the corners, ↕ on the top and bottom, ↔ on the sides.</summary>
    private static Cursor HandleCursor(int dx, int dy) =>
        dx == 0 ? Cursors.SizeNS : dy == 0 ? Cursors.SizeWE : dx == dy ? Cursors.SizeNWSE : Cursors.SizeNESW;

    /// <summary>
    /// The mouse moves (no button) with artboards in hand: on a handle, its arrow (and the handle grows); inside an artboard,
    /// the move cursor; on the pasteboard with the Artboard tool, a cross (a new one is drawn there). True: the cursor is set.
    /// </summary>
    private bool FrameHover(Point p)
    {
        if (_vm == null || !_vm.FrameEditing) { SetHotHandle(null); return false; }
        var rects = _vm.FrameRects();
        double tol = 8 / _zoom;
        if (_vm.PickedFrameCount == 1 && _vm.CurrentFrame < rects.Count)
            foreach (var h in FrameHandles(rects[_vm.CurrentFrame]))
                if (Math.Abs(h.P.X - p.X) <= tol && Math.Abs(h.P.Y - p.Y) <= tol)
                {
                    SetHotHandle((h.Dx, h.Dy));
                    Overlay.Cursor = HandleCursor(h.Dx, h.Dy);
                    return true;
                }
        SetHotHandle(null);
        if (!_vm.IsArtboardMode) return false;
        Overlay.Cursor = _vm.FrameAt(p) >= 0 ? Cursors.SizeAll : Cursors.Cross;
        return true;
    }

    private void SetHotHandle((int, int)? h)
    {
        if (_hotHandle == h) return;
        _hotHandle = h;
        DrawFrames();
    }

    /// <summary>White or black, whichever reads on the accent (a light accent: black marks).</summary>
    private static Brush OnAccent()
    {
        var c = Accent;
        double lum = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
        return lum > 0.55 ? Brushes.Black : Brushes.White;
    }

    private static Brush Checker(double px)
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var grey = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));
        g.Children.Add(new GeometryDrawing(grey, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        g.Children.Add(new GeometryDrawing(grey, null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
        return new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16 * px, 16 * px), ViewportUnits = BrushMappingMode.Absolute };
    }

    /// <summary>The 8 handles of an artboard (corners and sides) and which edges each one moves.</summary>
    private static IEnumerable<(Point P, int Dx, int Dy)> FrameHandles(Rect r)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (dx != 0 || dy != 0)
                    yield return (new Point(r.X + r.Width * (dx + 1) / 2, r.Y + r.Height * (dy + 1) / 2), dx, dy);
    }

    // ------------------------------------------------------------------ the names: click, drag, Alt + drag, double click, right click
    private (int Index, Point From, bool Alt)? _labelDown;

    private void OnFrameLabelDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || sender is not FrameworkElement fe || fe.Tag is not int i) return;
        e.Handled = true;
        if (e.ClickCount == 2) { _vm.RenameFrame(i); return; }
        var mods = Keyboard.Modifiers;
        if (LabelDown(i, e.GetPosition(Overlay), (mods & ModifierKeys.Control) != 0, (mods & ModifierKeys.Shift) != 0, (mods & ModifierKeys.Alt) != 0)) fe.CaptureMouse();
    }

    private void OnFrameLabelMove(object sender, MouseEventArgs e)
    {
        if (_vm == null || e.LeftButton != MouseButtonState.Pressed) return;
        LabelMove(e.GetPosition(Overlay), (Keyboard.Modifiers & ModifierKeys.Alt) != 0);
    }

    private void OnFrameLabelUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.IsMouseCaptured) fe.ReleaseMouseCapture();
        LabelUp(e.GetPosition(Overlay));
        e.Handled = true;
    }

    /// <summary>A press on a name: picked (Ctrl / Shift: more); the Selection tool takes the artboard like the Artboard tool. True: a drag may follow.</summary>
    private bool LabelDown(int i, Point p, bool ctrl, bool shift, bool alt)
    {
        if (_vm == null) return false;
        _vm.PickFrame(i, ctrl, shift);
        // the Selection tool on a name: the artboard is taken as with the Artboard tool (its handles, its +, the Control bar)
        if (_vm.IsSelectMode)
        {
            _vm.Selection.Clear();
            _vm.PictureSelection.Clear();
            _vm.FrameFocus = true;
            Draw();
        }
        if (ctrl || shift) return false;
        _labelDown = (i, p, alt);
        return true;
    }

    /// <summary>The name dragged: the picked artboards move with what is on them; Alt: copies (the wheel switches what is copied).</summary>
    private void LabelMove(Point p, bool altNow)
    {
        if (_vm == null) return;
        if (_frameOp != null) { FrameToolMove(p); return; }
        if (_labelDown is not { } d || (p - d.From).Length * _zoom < 4) return;
        var rects = _vm.FrameRects();
        if (d.Alt || altNow)
            _frameOp = new FrameOp { Kind = "copy", Index = d.Index, From = d.From, Base = rects[d.Index], To = p, WithContent = _vm.FrameCopyContent, Ghost = _vm.FramesContentGeometry(_vm.PickedFrames()) };
        else
        {
            _frameOp = new FrameOp { Kind = "move", Index = d.Index, From = d.From, Base = rects[d.Index], To = p };
            _vm.BeginFrameMove(d.Index, withContent: true);
        }
        _labelDown = null;
        FrameToolMove(p);
    }

    private void LabelUp(Point p)
    {
        if (_frameOp != null) FrameToolUp(p);
        _labelDown = null;
    }

    /// <summary>The screenshot test: a name pressed, dragged and let go (Alt: a copy), the same way the mouse does it.</summary>
    public void DragFrameName(int i, Vector by, bool alt)
    {
        if (_vm == null || i < 0 || i >= _vm.Frames.Count) return;
        var r = _vm.FrameRects()[i];
        var from = new Point(r.X + 10, r.Y - 8);
        if (!LabelDown(i, from, false, false, alt)) return;
        LabelMove(from + by / 2, alt);
        LabelMove(from + by, alt);
        LabelUp(from + by);
    }

    /// <summary>Right click on a name: Rename, Duplicate, Send to Knowledge Studio, Delete, Delete with what is on it.</summary>
    private void OnFrameLabelRight(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.Tag is not int i) return;
        e.Handled = true;
        if (!_vm.IsFramePicked(i)) _vm.PickFrame(i, false, false);
        ShowFrameMenu(i);
    }

    /// <summary>The artboards' menu (a name, a row of the Artboards panel, the Artboard tool).</summary>
    private void ShowFrameMenu(int i)
    {
        if (_vm == null) return;
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        MenuItem Item(string key, string gesture, bool on, Action act)
        {
            var mi = new MenuItem { Header = Loc.T(key), InputGestureText = gesture, IsEnabled = on };
            mi.Click += (_, _) => { act(); Draw(); };
            return mi;
        }
        int n = _vm.PickedFrameCount;
        menu.Items.Add(Item("Layers.Rename", "", n == 1, () => _vm.RenameFrame(i)));
        menu.Items.Add(Item("Artboards.Duplicate", "", true, () => _vm.DuplicatePickedFrames()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Artboards.SendToKs", "", true, () => _vm.SendFramesToKnowledge()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Common.Delete", "Delete", n < _vm.Frames.Count, () => _vm.DeletePickedFrames(withContent: false)));
        menu.Items.Add(Item("Artboards.DeleteWith", "Shift+Delete", n < _vm.Frames.Count, () => _vm.DeletePickedFrames(withContent: true)));
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ the Artboard tool on the pasteboard
    private sealed class FrameOp
    {
        public required string Kind;            // move | copy | size | new | box
        public int Index;
        public Point From;
        public Rect Base;
        public int Dx, Dy;
        public bool WithContent = true;
        public Point To;
        public Geometry? Ghost;
        public bool Add;
    }

    private FrameOp? _frameOp;

    /// <summary>
    /// A press with the Artboard tool (or on the handles of an artboard taken by its name): a handle sizes; inside an artboard
    /// picks it (Ctrl / Shift: more) and moves the picked ones (Alt: copies); outside draws a new one (Shift: a box that picks).
    /// </summary>
    private bool FrameToolDown(Point p, MouseButtonEventArgs e)
    {
        if (_vm == null || !_vm.FrameEditing) return false;
        var rects = _vm.FrameRects();
        double tol = 6 / _zoom;
        if (_vm.PickedFrameCount == 1 && _vm.CurrentFrame < rects.Count)
            foreach (var h in FrameHandles(rects[_vm.CurrentFrame]))
                if ((h.P - p).Length <= tol)
                {
                    _vm.Checkpoint();
                    _frameOp = new FrameOp { Kind = "size", Index = _vm.CurrentFrame, From = p, Base = rects[_vm.CurrentFrame], Dx = h.Dx, Dy = h.Dy, To = p };
                    Overlay.CaptureMouse();
                    return true;
                }
        // the Selection tool: anything but the handles ends the artboard taken by its name
        if (!_vm.IsArtboardMode) { _vm.FrameFocus = false; _vm.PickOnlyCurrentFrame(); return false; }
        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0, alt = (mods & ModifierKeys.Alt) != 0;
        int i = _vm.FrameAt(p);
        if (i >= 0)
        {
            _vm.PickFrame(i, ctrl, shift);
            if (ctrl || shift) { DrawFrames(); return true; }
            if (alt)
                _frameOp = new FrameOp { Kind = "copy", Index = i, From = p, Base = rects[i], To = p, WithContent = _vm.FrameCopyContent, Ghost = _vm.FramesContentGeometry(_vm.PickedFrames()) };
            else
            {
                _frameOp = new FrameOp { Kind = "move", Index = i, From = p, Base = rects[i], To = p };
                _vm.BeginFrameMove(i, withContent: true);
            }
        }
        else if (shift || ctrl) _frameOp = new FrameOp { Kind = "box", From = p, To = p, Add = ctrl };
        else _frameOp = new FrameOp { Kind = "new", From = p, To = p };
        Overlay.CaptureMouse();
        DrawFrameLive();
        return true;
    }

    private Vector Constrained(FrameOp op)
    {
        var v = op.To - op.From;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && op.Kind is "move" or "copy") v = Math.Abs(v.X) > Math.Abs(v.Y) ? new Vector(v.X, 0) : new Vector(0, v.Y);
        return v;
    }

    private bool FrameToolMove(Point p)
    {
        if (_vm == null || _frameOp is not { } op) return false;
        op.To = p;
        var v = Constrained(op);
        switch (op.Kind)
        {
            case "move": _vm.FrameMoveTo(v); break;
            case "size":
            {
                var b = op.Base;
                double l = b.Left, t = b.Top, r = b.Right, bt = b.Bottom;
                if (op.Dx < 0) l = Math.Min(r - 1, b.Left + v.X);
                if (op.Dx > 0) r = Math.Max(l + 1, b.Right + v.X);
                if (op.Dy < 0) t = Math.Min(bt - 1, b.Top + v.Y);
                if (op.Dy > 0) bt = Math.Max(t + 1, b.Bottom + v.Y);
                _vm.ResizeFrame(op.Index, new Rect(new Point(l, t), new Point(r, bt)), done: false);
                break;
            }
        }
        DrawFrameLive();
        return true;
    }

    private bool FrameToolUp(Point p)
    {
        if (_vm == null || _frameOp is not { } op) return false;
        _frameOp = null;
        if (Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
        op.To = p;
        var v = Constrained(op);
        switch (op.Kind)
        {
            case "move": _vm.EndFrameMove(); break;
            case "size": _vm.ResizeFrame(op.Index, _vm.FrameRects()[op.Index], done: true); break;
            case "copy":
                if (v.Length * _zoom >= 4) { _vm.FrameCopyContent = op.WithContent; _vm.CopyFrame(op.Index, v, op.WithContent); }
                break;
            case "new":
                var r = new Rect(op.From, p);
                if (r.Width * _zoom >= 6 && r.Height * _zoom >= 6) _vm.AddFrameRect(r);
                else _vm.PickOnlyCurrentFrame();
                break;
            case "box":
                _vm.PickFramesIn(new Rect(op.From, p), op.Add);
                break;
        }
        Live.Children.Clear();
        UpdateWorld();
        DrawFrames();
        return true;
    }

    /// <summary>Esc while working on an artboard: it goes back as it was.</summary>
    private bool CancelFrameOp()
    {
        if (_frameOp is not { } op || _vm == null) return false;
        _frameOp = null;
        if (Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
        if (Mouse.Captured is FrameworkElement fe) fe.ReleaseMouseCapture();
        if (op.Kind == "move") _vm.CancelFrameMove();
        if (op.Kind == "size") _vm.ResizeFrame(op.Index, op.Base, done: false);
        Live.Children.Clear();
        DrawFrames();
        return true;
    }

    /// <summary>The wheel while Alt-dragging a copy: with what is on it, or the frame alone.</summary>
    private bool FrameWheel()
    {
        if (_frameOp is not { Kind: "copy" } op) return false;
        op.WithContent = !op.WithContent;
        DrawFrameLive();
        return true;
    }

    /// <summary>
    /// The keys with artboards in hand (the Artboard tool, or one taken by its name): the arrows move them (Shift: 10 px),
    /// Delete deletes them (Shift: with what is on them), Ctrl+A picks them all, Ctrl+C / Ctrl+V copy them, Esc lets them go.
    /// </summary>
    private bool FrameKey(Key key, bool ctrl, bool shift)
    {
        if (_vm == null || !_vm.FrameEditing) return false;
        double step = shift ? 10 : 1;
        switch (key)
        {
            case Key.Left: _vm.NudgeFrames(new Vector(-step, 0)); break;
            case Key.Right: _vm.NudgeFrames(new Vector(step, 0)); break;
            case Key.Up: _vm.NudgeFrames(new Vector(0, -step)); break;
            case Key.Down: _vm.NudgeFrames(new Vector(0, step)); break;
            case Key.Delete or Key.Back: _vm.DeletePickedFrames(withContent: shift); break;
            case Key.A when ctrl: _vm.PickAllFrames(); break;
            case Key.C when ctrl: _vm.CopyFramesToClip(); break;
            case Key.V when ctrl && _vm.CanPasteFrames: _vm.PasteFrames(); break;
            case Key.Escape:
                _vm.PickOnlyCurrentFrame();
                if (!_vm.IsArtboardMode) _vm.FrameFocus = false;
                break;
            default: return false;
        }
        UpdateWorld();
        Draw();
        return true;
    }

    /// <summary>What follows the mouse: the copies' ghost (dashed; what is on them in light blue), the new artboard, the box, and the tip.</summary>
    private void DrawFrameLive()
    {
        Live.Children.Clear();
        if (_vm == null || _frameOp is not { } op) return;
        double px = 1 / _zoom;
        var accent = new SolidColorBrush(Accent);
        var v = Constrained(op);
        Rect shown;
        if (op.Kind == "copy")
        {
            var rects = _vm.FrameRects();
            foreach (var k in _vm.PickedFrames())
            {
                var g = rects[k];
                var ghost = new Shapes.Rectangle { Width = g.Width, Height = g.Height, Fill = new SolidColorBrush(Color.FromArgb(70, 160, 160, 160)), Stroke = accent, StrokeThickness = px, StrokeDashArray = new DoubleCollection { 4, 3 } };
                Canvas.SetLeft(ghost, g.X + v.X); Canvas.SetTop(ghost, g.Y + v.Y);
                Live.Children.Add(ghost);
            }
            shown = new Rect(op.Base.X + v.X, op.Base.Y + v.Y, op.Base.Width, op.Base.Height);
            if (op.WithContent && op.Ghost != null)
                Live.Children.Add(new Shapes.Path { Data = op.Ghost, Fill = new SolidColorBrush(Color.FromArgb(150, 120, 170, 255)), RenderTransform = new TranslateTransform(v.X, v.Y) });
        }
        else if (op.Kind is "new" or "box")
        {
            shown = new Rect(op.From, op.To);
            var box = new Shapes.Rectangle
            {
                Width = shown.Width, Height = shown.Height, Stroke = accent, StrokeThickness = px, StrokeDashArray = new DoubleCollection { 4, 3 },
                Fill = op.Kind == "box" ? new SolidColorBrush(Color.FromArgb(30, Accent.R, Accent.G, Accent.B)) : null,
            };
            Canvas.SetLeft(box, shown.X); Canvas.SetTop(box, shown.Y);
            Live.Children.Add(box);
            if (op.Kind == "box") return;
        }
        else shown = _vm.FrameRects()[op.Index];
        // the tip by the mouse: where it is, and (a copy) what is copied and how to switch
        var lines = new List<string> { $"X: {shown.X:0.##} px", $"Y: {shown.Y:0.##} px" };
        if (op.Kind is "size" or "new") lines.Add($"{shown.Width:0} × {shown.Height:0} px");
        if (op.Kind == "copy") { lines.Add(Loc.T(op.WithContent ? "Artboards.CopyWith" : "Artboards.CopyFrame")); lines.Add(Loc.T("Artboards.WheelTip")); }
        var tip = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 236, 236, 236)), CornerRadius = new CornerRadius(3 * px), Padding = new Thickness(6 * px, 3 * px, 6 * px, 3 * px),
            Child = new TextBlock { Text = string.Join("\n", lines), FontSize = 11 * px, Foreground = Brushes.Black, FlowDirection = FlowDirection.LeftToRight },
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(tip, op.To.X + 14 * px);
        Canvas.SetTop(tip, op.To.Y + 14 * px);
        Live.Children.Add(tip);
    }
}
