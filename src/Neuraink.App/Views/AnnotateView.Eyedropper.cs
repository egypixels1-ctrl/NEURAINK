using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.Views;

/// <summary>
/// The Eyedropper (I) on the page: a click on a drawing takes its look; Shift+click, or a click on no drawing, the colour seen
/// there (as many points as its options say, averaged). Beside the pointer a small square shows what it would take.
/// </summary>
public partial class AnnotateView
{
    /// <summary>What the screen shows (made once, again after a drawing, a scroll or a resize), to read colours from.</summary>
    private RenderTargetBitmap? _seen;
    private Popup? _dropTip;
    private Border? _dropFill, _dropRing;

    /// <summary>The view drew again, scrolled or changed size: the colours seen are read anew.</summary>
    private void ForgetSeen() => _seen = null;

    /// <summary>The colour on the screen at a point of the page (averaged over a square of 1, 3 or 5 points).</summary>
    private Color? SeenAt(Point p)
    {
        try
        {
            if (Scroller.ActualWidth < 1 || Scroller.ActualHeight < 1) return null;
            if (_seen == null)
            {
                // the square beside the pointer is not part of the page
                bool shown = _dropTip?.IsOpen == true;
                if (shown) _dropTip!.IsOpen = false;
                _seen = new RenderTargetBitmap((int)Scroller.ActualWidth, (int)Scroller.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                // drawn through a brush: the view at (0, 0), wherever it sits in the window
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                    dc.DrawRectangle(new VisualBrush(Scroller) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                        null, new Rect(0, 0, Scroller.ActualWidth, Scroller.ActualHeight));
                _seen.Render(dv);
                if (shown) _dropTip!.IsOpen = true;
            }
            var at = Overlay.TranslatePoint(p, Scroller);
            int n = Math.Max(1, _vm?.EyedropperOptions.Sample ?? 1), half = n / 2;
            int x0 = (int)Math.Floor(at.X) - half, y0 = (int)Math.Floor(at.Y) - half;
            x0 = Math.Clamp(x0, 0, Math.Max(0, _seen.PixelWidth - n));
            y0 = Math.Clamp(y0, 0, Math.Max(0, _seen.PixelHeight - n));
            if (at.X < 0 || at.Y < 0 || at.X >= _seen.PixelWidth || at.Y >= _seen.PixelHeight) return null;
            int w = Math.Min(n, _seen.PixelWidth - x0), h = Math.Min(n, _seen.PixelHeight - y0);
            var px = new byte[w * h * 4];
            _seen.CopyPixels(new Int32Rect(x0, y0, w, h), px, w * 4, 0);
            double b = 0, g = 0, r = 0, a = 0;
            for (int i = 0; i < px.Length; i += 4) { b += px[i]; g += px[i + 1]; r += px[i + 2]; a += px[i + 3]; }
            int count = w * h;
            // premultiplied: back to the colour itself (the empty parts of the view are the window's own colour)
            if (a <= 0) return null;
            return Color.FromRgb((byte)Math.Clamp(Math.Round(r / a * 255), 0, 255), (byte)Math.Clamp(Math.Round(g / a * 255), 0, 255), (byte)Math.Clamp(Math.Round(b / a * 255), 0, 255));
        }
        catch { return null; }
    }

    /// <summary>A click with the Eyedropper (true: it was).</summary>
    private bool EyedropperDown(Point p, MouseButtonEventArgs e)
    {
        if (_vm is not { IsEyedropperMode: true }) return false;
        e.Handled = true;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var src = shift ? null : _vm.DropSource(p, 4 / _zoom);
        if (src != null && _vm.DropFrom(src)) { ShowDropTip(p); return true; }
        if (SeenAt(p) is { } c) _vm.DropColor(c);
        ShowDropTip(p);
        return true;
    }

    /// <summary>The small square beside the pointer: the fill (and stroke ring) of the drawing under it, else the colour seen.</summary>
    private void ShowDropTip(Point p)
    {
        if (_vm is not { IsEyedropperMode: true }) { HideDropTip(); return; }
        Color? fill = null, ring = null;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (!shift && _vm.DropSource(p, 4 / _zoom) is { } s)
        {
            var f = s.Fill ?? "#000000";
            if (f != "none" && TryColor(f) is { } fc) fill = fc;
            if (s.StrokeColor is { } sc && TryColor(sc) is { } rc) ring = rc;
        }
        else fill = SeenAt(p);
        if (fill == null && ring == null) { HideDropTip(); return; }
        if (_dropTip == null)
        {
            _dropFill = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = Brushes.White };
            _dropRing = new Border { CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(3), Child = _dropFill };
            var frame = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), Child = _dropRing, Background = Brushes.White };
            _dropTip = new Popup { Child = frame, AllowsTransparency = true, Placement = PlacementMode.AbsolutePoint, IsHitTestVisible = false, Focusable = false };
        }
        _dropFill!.Background = fill is { } fb ? new SolidColorBrush(fb) : Brushes.Transparent;
        _dropRing!.BorderBrush = ring is { } rb ? new SolidColorBrush(rb) : Brushes.Transparent;
        // on the screen (the same side in both directions of writing): above and after the tip of the tool
        var screen = Overlay.PointToScreen(p);
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } ct) screen = ct.TransformFromDevice.Transform(screen);
        _dropTip.HorizontalOffset = screen.X + 16;
        _dropTip.VerticalOffset = screen.Y - 44;
        _dropTip.IsOpen = true;
    }

    private void HideDropTip() { if (_dropTip != null) _dropTip.IsOpen = false; }

    private static Color? TryColor(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return null; }
    }

    /// <summary>A double click on the tool: its options.</summary>
    private void OnEyedropperOptions(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null) return;
        e.Handled = true;
        if (EyedropperOptionsWindow.Ask(Window.GetWindow(this), _vm.EyedropperOptions) is { } o) _vm.SaveEyedropperOptions(o);
    }
}
