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
        Boards.Children.Clear();
        FrameLabels.Children.Clear();
        if (_vm == null || !_vm.HasFrames) return;
        double px = 1 / _zoom;
        var page = _vm.PageColorOrNull();
        var rects = _vm.FrameRects();
        var frames = _vm.Frames;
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
            bool cur = i == _vm.CurrentFrame;
            if (cur && rects.Count > 1 || _vm.IsArtboardMode && cur)
            {
                var ring = new Shapes.Rectangle { Width = r.Width + 2 * px, Height = r.Height + 2 * px, Stroke = new SolidColorBrush(Accent), StrokeThickness = 1.5 * px };
                Canvas.SetLeft(ring, r.X - px); Canvas.SetTop(ring, r.Y - px);
                Boards.Children.Add(ring);
            }
            // its name above it: click → in front, drag → moved (with what is on it), double click → renamed
            var name = new TextBlock
            {
                Text = $"{i + 1:00} - {frames[i].Name}", FontSize = 12 * px, Cursor = Cursors.SizeAll, Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(cur ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0xB8, 0xB8, 0xB8)), FontWeight = cur ? FontWeights.SemiBold : FontWeights.Normal,
                Padding = new Thickness(0, 0, 0, 3 * px), MaxWidth = Math.Max(40 * px, r.Width), TextTrimming = TextTrimming.CharacterEllipsis, Tag = i,
                ToolTip = Loc.T("Artboards.LabelTip"),
            };
            name.MouseLeftButtonDown += OnFrameLabelDown;
            name.MouseMove += OnFrameLabelMove;
            name.MouseLeftButtonUp += OnFrameLabelUp;
            Canvas.SetLeft(name, r.X);
            Canvas.SetTop(name, r.Y - 20 * px);
            FrameLabels.Children.Add(name);
        }
        // the Artboard tool: the + on each side of the artboard in front (a new one there), and its handles
        if (_vm.IsArtboardMode && _vm.CurrentFrame < rects.Count)
        {
            var r = rects[_vm.CurrentFrame];
            foreach (var (side, x, y) in new[] { ("right", r.Right + 18 * px, r.Y + r.Height / 2), ("left", r.X - 18 * px, r.Y + r.Height / 2), ("down", r.X + r.Width / 2, r.Bottom + 18 * px), ("up", r.X + r.Width / 2, r.Y - 34 * px) })
            {
                var plus = new Border
                {
                    Width = 22 * px, Height = 22 * px, CornerRadius = new CornerRadius(11 * px), Background = new SolidColorBrush(Accent), Cursor = Cursors.Hand,
                    Child = new TextBlock { Text = "+", FontSize = 15 * px, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2 * px, 0, 0) },
                    ToolTip = Loc.T("Artboards.AddSide"), Tag = side, Opacity = 0.9,
                };
                plus.MouseLeftButtonDown += (s, e) => { _vm?.AddFrame((string)((FrameworkElement)s).Tag); e.Handled = true; };
                Canvas.SetLeft(plus, x - 11 * px); Canvas.SetTop(plus, y - 11 * px);
                FrameLabels.Children.Add(plus);
            }
            foreach (var h in FrameHandles(r))
            {
                var dot = new Shapes.Rectangle { Width = 8 * px, Height = 8 * px, Fill = Brushes.White, Stroke = new SolidColorBrush(Accent), StrokeThickness = px, IsHitTestVisible = false };
                Canvas.SetLeft(dot, h.P.X - 4 * px); Canvas.SetTop(dot, h.P.Y - 4 * px);
                FrameLabels.Children.Add(dot);
            }
        }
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

    // ------------------------------------------------------------------ the names: click, drag, double click
    private Point? _labelDown;
    private bool _labelMoving;
    private int _labelIndex = -1;

    private void OnFrameLabelDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || sender is not FrameworkElement fe || fe.Tag is not int i) return;
        e.Handled = true;
        if (e.ClickCount == 2) { _vm.RenameFrame(i); return; }
        _vm.CurrentFrame = i;
        _labelIndex = i;
        _labelDown = e.GetPosition(Overlay);
        _labelMoving = false;
        fe.CaptureMouse();
    }

    private void OnFrameLabelMove(object sender, MouseEventArgs e)
    {
        if (_vm == null || _labelDown is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(Overlay);
        if (!_labelMoving)
        {
            if ((p - d).Length * _zoom < 4) return;
            _labelMoving = true;
            _vm.BeginFrameMove(_labelIndex, withContent: true);
        }
        var v = p - d;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) v = Math.Abs(v.X) > Math.Abs(v.Y) ? new Vector(v.X, 0) : new Vector(0, v.Y);
        _vm.FrameMoveTo(v);
    }

    private void OnFrameLabelUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.IsMouseCaptured) fe.ReleaseMouseCapture();
        if (_labelMoving) { _vm?.EndFrameMove(); UpdateWorld(); }
        _labelDown = null;
        _labelMoving = false;
        e.Handled = true;
    }

    // ------------------------------------------------------------------ the Artboard tool on the pasteboard
    private sealed class FrameOp
    {
        public required string Kind;            // move | copy | size | new
        public int Index;
        public Point From;
        public Rect Base;
        public int Dx, Dy;
        public bool WithContent = true;
        public Point To;
        public Geometry? Ghost;
    }

    private FrameOp? _frameOp;

    /// <summary>A press with the Artboard tool: a handle sizes, inside an artboard moves it (Alt: a copy), outside draws a new one.</summary>
    private bool FrameToolDown(Point p, MouseButtonEventArgs e)
    {
        if (_vm == null || !_vm.IsArtboardMode) return false;
        var rects = _vm.FrameRects();
        double tol = 6 / _zoom;
        if (_vm.CurrentFrame < rects.Count)
            foreach (var h in FrameHandles(rects[_vm.CurrentFrame]))
                if ((h.P - p).Length <= tol)
                {
                    _vm.Checkpoint();
                    _frameOp = new FrameOp { Kind = "size", Index = _vm.CurrentFrame, From = p, Base = rects[_vm.CurrentFrame], Dx = h.Dx, Dy = h.Dy, To = p };
                    Overlay.CaptureMouse();
                    return true;
                }
        int i = _vm.FrameAt(p);
        bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (i >= 0)
        {
            _vm.CurrentFrame = i;
            if (alt)
            {
                _frameOp = new FrameOp { Kind = "copy", Index = i, From = p, Base = rects[i], To = p, WithContent = _vm.FrameCopyContent };
                _frameOp.Ghost = _vm.FrameContentGeometry(i);
            }
            else
            {
                _frameOp = new FrameOp { Kind = "move", Index = i, From = p, Base = rects[i], To = p };
                _vm.BeginFrameMove(i, withContent: true);
            }
        }
        else _frameOp = new FrameOp { Kind = "new", From = p, To = p };
        Overlay.CaptureMouse();
        DrawFrameLive();
        return true;
    }

    private bool FrameToolMove(Point p)
    {
        if (_vm == null || _frameOp is not { } op) return false;
        op.To = p;
        var v = p - op.From;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (shift && op.Kind is "move" or "copy") v = Math.Abs(v.X) > Math.Abs(v.Y) ? new Vector(v.X, 0) : new Vector(0, v.Y);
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
        var v = p - op.From;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && op.Kind is "move" or "copy") v = Math.Abs(v.X) > Math.Abs(v.Y) ? new Vector(v.X, 0) : new Vector(0, v.Y);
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

    /// <summary>What follows the mouse: the copy's ghost (dashed; what is on it in light blue), the new artboard, and the tip.</summary>
    private void DrawFrameLive()
    {
        Live.Children.Clear();
        if (_vm == null || _frameOp is not { } op) return;
        double px = 1 / _zoom;
        var accent = new SolidColorBrush(Accent);
        var v = op.To - op.From;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && op.Kind is "move" or "copy") v = Math.Abs(v.X) > Math.Abs(v.Y) ? new Vector(v.X, 0) : new Vector(0, v.Y);
        Rect shown = Rect.Empty;
        if (op.Kind == "copy")
        {
            shown = new Rect(op.Base.X + v.X, op.Base.Y + v.Y, op.Base.Width, op.Base.Height);
            var ghost = new Shapes.Rectangle { Width = shown.Width, Height = shown.Height, Fill = new SolidColorBrush(Color.FromArgb(70, 160, 160, 160)), Stroke = accent, StrokeThickness = px, StrokeDashArray = new DoubleCollection { 4, 3 } };
            Canvas.SetLeft(ghost, shown.X); Canvas.SetTop(ghost, shown.Y);
            Live.Children.Add(ghost);
            if (op.WithContent && op.Ghost != null)
                Live.Children.Add(new Shapes.Path { Data = op.Ghost, Fill = new SolidColorBrush(Color.FromArgb(150, 120, 170, 255)), RenderTransform = new TranslateTransform(v.X, v.Y) });
        }
        else if (op.Kind == "new")
        {
            shown = new Rect(op.From, op.To);
            var box = new Shapes.Rectangle { Width = shown.Width, Height = shown.Height, Stroke = accent, StrokeThickness = px, StrokeDashArray = new DoubleCollection { 4, 3 } };
            Canvas.SetLeft(box, shown.X); Canvas.SetTop(box, shown.Y);
            Live.Children.Add(box);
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
