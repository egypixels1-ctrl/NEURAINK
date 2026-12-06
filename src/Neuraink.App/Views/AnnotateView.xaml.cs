using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;
using Neuraink.Core;
using Shapes = System.Windows.Shapes;

namespace Neuraink.App.Views;

/// <summary>The drawing surface of the letter segmentation: zoom, clicks, keys and the painted regions.</summary>
public partial class AnnotateView : UserControl
{
    private AnnotateViewModel? _vm;
    private double _zoom = 1;

    public AnnotateView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        SetRailColors();
        ThemeService.Changed += SetRailColors;
        // pictures dragged from the Desktop onto the canvas (a .ai opens)
        Spectrum.Source = MakeSpectrum();
        Scroller.AllowDrop = true;
        Scroller.DragEnter += OnFileDragOver;
        Scroller.DragOver += OnFileDragOver;
        Scroller.DragLeave += (_, _) =>
        {
            if (_fileDrag || _brushDropTargets.Count > 0) { _fileDrag = false; _brushDropTargets = []; DrawLive(); }
        };
        Scroller.Drop += OnFileDrop;
        Unloaded += (_, _) => { if (_vm?.CurrentTab is { } t) OnSavingView(t); Attach(null); };
        // Knowledge Studio ⇄ Design Mode: the same view shows the other studio (its tabs, its zoom)
        DataContextChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            if (_vm?.CurrentTab is { } was) OnSavingView(was);
            Attach(DataContext as AnnotateViewModel);
            OnOpened();
        };
        // the keys are taken from the whole window while the studio is shown: the tool shortcuts (V, P, B, C, K …) work
        // wherever the focus is (a button of the panel, the menu), except while typing in a text box
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } w && w != _keysFrom)
            {
                if (_keysFrom != null) { _keysFrom.PreviewKeyDown -= OnKey; _keysFrom.PreviewKeyUp -= OnKeyUp; }
                _keysFrom = w;
                w.PreviewKeyDown += OnKey;
                w.PreviewKeyUp += OnKeyUp;
            }
        };
        Unloaded += (_, _) =>
        {
            if (_keysFrom != null) { _keysFrom.PreviewKeyDown -= OnKey; _keysFrom.PreviewKeyUp -= OnKeyUp; _keysFrom = null; }
        };
        SizeChanged += (_, _) => { if (_vm?.Image != null && _zoom == _fitZoom) Fit(); };
    }

    private double _fitZoom = -1;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Attach(DataContext as AnnotateViewModel);
        ApplyPanel();
        Dispatcher.BeginInvoke(() => { ShowTabView(); Focus(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Attach(AnnotateViewModel? vm)
    {
        if (_vm != null)
        {
            _vm.Redraw -= RequestDraw; _vm.Floated -= OnFloated; _vm.Opened -= OnOpened; _vm.LiveStroke -= OnLiveStroke; _vm.BrushReverted -= OnBrushReverted; _vm.BrushFollowed -= OnBrushFollowed;
            _vm.PropertyChanged -= OnVmChanged; _vm.SavingView -= OnSavingView; _vm.PicturesChanged -= UpdateReference; _vm.LocateRow -= OnLocateRow;
            _vm.TextEditRequested -= OnTextEditRequested; _vm.TextStyleChanged -= StyleEditor; _vm.TextRestyled -= StyleEditor; _vm.BrushListOpened -= OnBrushListOpened; _vm.FramesRedraw -= OnFramesRedraw; _vm.BrushChangedGlow -= OnBrushGlow; _vm.FrameAdded -= OnFrameAdded; _vm.TextWillChange -= RememberEditor;
            CommitEditor();
        }
        _vm = vm;
        if (_vm != null)
        {
            _vm.Redraw += RequestDraw; _vm.Floated += OnFloated; _vm.Opened += OnOpened; _vm.LiveStroke += OnLiveStroke;
            _vm.BrushReverted += OnBrushReverted; _vm.BrushFollowed += OnBrushFollowed;
            _vm.EditBrushDialog = BrushOptionsWindow.Show;
            _vm.NewArtboardDialog = NewArtboardWindow.Ask;
            _vm.PickStyleDialog = StylePickerWindow.Ask;
            _vm.AskSaveDialog = AskSave;
            _vm.SavingView += OnSavingView;
            _vm.PropertyChanged += OnVmChanged;
            _vm.PicturesChanged += UpdateReference;
            _vm.AskName = (title, value) => TextPromptWindow.Ask(title, "", value);
            _vm.PickColorDialog = initial =>
            {
                var w = new ColorPickerWindow(initial) { Owner = Window.GetWindow(this) };
                return w.ShowDialog() == true ? w.Selected : null;
            };
            _vm.LocateRow += OnLocateRow;
            _vm.TextEditRequested += OnTextEditRequested;
            _vm.TextStyleChanged += StyleEditor;
            _vm.TextRestyled += StyleEditor;
            _vm.BrushListOpened += OnBrushListOpened;
            _vm.FramesRedraw += OnFramesRedraw;
            _vm.ViewCenterOf = () => Scroller.ViewportWidth > 0 ? Scroller.TranslatePoint(new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2), Overlay) : null;
            _vm.BrushChangedGlow += OnBrushGlow;
            _vm.FrameAdded += OnFrameAdded;
            _vm.TextWillChange += RememberEditor;
            // the Artboards panel shows this studio's list (the document's artboards in Design Mode)
            Dispatcher.BeginInvoke(() => { if (LayersTab != null) OnPanelTab(this, new RoutedEventArgs()); DrawFrames(); }, System.Windows.Threading.DispatcherPriority.Loaded);
            UpdateShapeIcon();
            UpdateTypeIcon();
            UpdateReference();
            Draw();
        }
    }

    private string _lastHint = "";

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AnnotateViewModel.Hint):
                if (_vm != null && _vm.Hint != _lastHint && _vm.Hint.Length > 0) { _lastHint = _vm.Hint; PulseHint(); }
                break;
            case nameof(AnnotateViewModel.RefOpacity) or nameof(AnnotateViewModel.IsArtboard):
                UpdateReference();
                break;
            case nameof(AnnotateViewModel.ShapeTool):
                UpdateShapeIcon();
                break;
            case nameof(AnnotateViewModel.TypeTool):
                UpdateTypeIcon();
                break;
            case nameof(AnnotateViewModel.EditingText):
                if (_vm?.EditingText == null && _editor != null) { CloseEditor(); Draw(); }
                break;
            case nameof(AnnotateViewModel.ShowRulers):
                Dispatcher.BeginInvoke(DrawRulers, System.Windows.Threading.DispatcherPriority.Loaded);
                break;
        }
    }

    /// <summary>A soft, calm pulse of the yellow "!" when the guidance changes (its light fades a little and comes back).</summary>
    private void OnHintClosed(object? sender, EventArgs e) => HintToggle.IsChecked = false;

    private void PulseHint()
    {
        Dispatcher.BeginInvoke(() =>
        {
            HintToggle.ApplyTemplate();
            if (HintToggle.Template?.FindName("Mark", HintToggle) is not UIElement mark) return;
            var anim = new System.Windows.Media.Animation.DoubleAnimation(1, 0.4, TimeSpan.FromMilliseconds(700))
            {
                AutoReverse = true, RepeatBehavior = new System.Windows.Media.Animation.RepeatBehavior(2),
                EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut },
            };
            mark.BeginAnimation(OpacityProperty, anim);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ------------------------------------------------------------------ tabs
    private static bool? AskSave(string message)
    {
        var r = MessageBox.Show(Application.Current?.MainWindow!, message, "NEURAINK", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return r switch { MessageBoxResult.Yes => true, MessageBoxResult.No => false, _ => null };
    }

    /// <summary>Another tab comes to the front: this one keeps its zoom and scroll.</summary>
    private void OnSavingView(DocTab tab)
    {
        if (_vm?.Image == null) return;
        tab.Zoom = _zoom;
        tab.ScrollH = Scroller.HorizontalOffset;
        tab.ScrollV = Scroller.VerticalOffset;
    }

    /// <summary>The tab in front shows as it was left (zoom, scroll), or fitted when it is new.</summary>
    private void ShowTabView()
    {
        PerfLog.Mark("view shown");
        if (_vm?.CurrentTab is not { Zoom: > 0 } t || _vm.Image is not { } img) { Fit(); return; }
        UpdateWorld();
        var box = FitBox();
        double vw = Math.Max(100, Scroller.ActualWidth - 70), vh = Math.Max(100, Scroller.ActualHeight - 70);
        _fitZoom = Math.Min(Math.Min(vw / Math.Max(1, box.Width), vh / Math.Max(1, box.Height)), 3);
        SetZoom(t.Zoom);
        // a document opened where its work was left: that place in the middle
        if (t.Center is { } c0)
        {
            t.Center = null;
            Dispatcher.BeginInvoke(() => { CenterOn(c0); if (ViewIsLost()) Fit(); }, System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        double h = t.ScrollH, v = t.ScrollV;
        Dispatcher.BeginInvoke(() =>
        {
            Scroller.ScrollToHorizontalOffset(h);
            Scroller.ScrollToVerticalOffset(v);
            Scroller.UpdateLayout();
            // a tab left by an older version (its scroll was of the page alone), or nothing of it in sight: fitted
            if (ViewIsLost()) Fit();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnTabMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.DataContext is not DocTab tab) return;
        if (e.ChangedButton == MouseButton.Middle) _vm.CloseTab(tab);
        else if (e.ChangedButton == MouseButton.Left) _vm.Activate(tab);
        Focus();
        e.Handled = true;
    }

    private void OnTabClose(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DocTab tab) _vm?.CloseTab(tab);
        Focus();
    }

    private void OnTabsWheel(object sender, MouseWheelEventArgs e)
    {
        TabScroller.ScrollToHorizontalOffset(TabScroller.HorizontalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    // ------------------------------------------------------------------ the side panel: its width is dragged on its edge; folded to a slim bar
    private const double PanelNormal = 340, PanelMin = 260, PanelMax = 620, PanelFoldAt = 200, PanelSlim = 40;
    private double _dragWidth;

    private Neuraink.Core.AppSettings? Settings => MainViewModel.Current?.Settings;

    private void ApplyPanel()
    {
        if (Settings is not { } st) return;
        bool folded = st.SidePanelCollapsed;
        PanelCol.Width = new GridLength(folded ? PanelSlim : Math.Clamp(st.SidePanelWidth, PanelMin, PanelMax));
        PanelScroll.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        PanelFolded.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
        _dragWidth = PanelCol.Width.Value;
    }

    private void OnFoldPanel(object sender, RoutedEventArgs e)
    {
        if (Settings is not { } st) return;
        st.SidePanelCollapsed = !st.SidePanelCollapsed;
        MainViewModel.Current?.SaveSettings();
        ApplyPanel();
        Focus();
    }

    private void OnPanelDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (Settings is not { } st) return;
        // the panel is on the far side of its edge: dragging away from it makes it narrower (mirrored in Arabic as well)
        _dragWidth -= e.HorizontalChange;
        if (_dragWidth < PanelFoldAt)
        {
            if (!st.SidePanelCollapsed) { st.SidePanelCollapsed = true; ApplyPanel(); _dragWidth = PanelFoldAt - 1; }
            return;
        }
        if (st.SidePanelCollapsed) { st.SidePanelCollapsed = false; st.SidePanelWidth = PanelMin; ApplyPanel(); }
        double w = Math.Clamp(_dragWidth, PanelMin, PanelMax);
        PanelCol.Width = new GridLength(w);
        st.SidePanelWidth = w;
    }

    private void OnPanelDragDone(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        _dragWidth = PanelCol.Width.Value;
        MainViewModel.Current?.SaveSettings();
    }

    private void OnPanelReset(object sender, MouseButtonEventArgs e)
    {
        if (Settings is not { } st) return;
        st.SidePanelCollapsed = false;
        st.SidePanelWidth = PanelNormal;
        MainViewModel.Current?.SaveSettings();
        ApplyPanel();
        e.Handled = true;
    }

    /// <summary>Places the artboard's reference pictures (each at its place and size; hidden ones and hidden layers not shown).</summary>
    private void UpdateReference()
    {
        RefLayer.Children.Clear();
        if (_vm == null) return;
        if (_vm.Image is { } img) { RefLayer.Width = img.PixelWidth; RefLayer.Height = img.PixelHeight; }
        foreach (var pic in _vm.Pictures)
        {
            if (pic.Image == null || pic.Data.Hidden || _vm.IsLayerHidden(pic.Data.Layer)) continue;
            var r = pic.Rect;
            var im = new Image { Source = pic.Image, Stretch = Stretch.Fill, Width = r.Width, Height = r.Height, Opacity = _vm.PictureOpacityOf(pic) };
            RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
            Canvas.SetLeft(im, r.X); Canvas.SetTop(im, r.Y);
            RefLayer.Children.Add(im);
        }
    }

    private void OnOpened() => Dispatcher.BeginInvoke(() => { ShowTabView(); Focus(); }, System.Windows.Threading.DispatcherPriority.Loaded);

    // ------------------------------------------------------------------ zoom
    /// <summary>The smallest zoom: the whole pasteboard in sight (1.5 %).</summary>
    private const double MinZoom = 0.015;

    /// <summary>An artboard added (+): it comes into sight if it is not.</summary>
    private void OnFrameAdded(int i)
    {
        if (_vm == null) return;
        UpdateWorld();
        DrawFrames();
        Dispatcher.BeginInvoke(() =>
        {
            if (_vm == null || i >= _vm.FrameRects().Count) return;
            var r = _vm.FrameRects()[i];
            var a = Scroller.TranslatePoint(new Point(0, 0), Overlay);
            var b = Scroller.TranslatePoint(new Point(Scroller.ViewportWidth, Scroller.ViewportHeight), Overlay);
            if (!new Rect(a, b).Contains(r)) CenterOn(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void SetZoom(double z)
    {
        _zoom = Math.Clamp(z, MinZoom, 8);
        Zoom.ScaleX = Zoom.ScaleY = _zoom;
        if (_vm?.CurrentTab is { } tab && _vm.Image != null) tab.Zoom = _zoom;
        UpdateReference();
        // the lines that keep one screen pixel are drawn again once the zoom settles (the wheel turning fast: once, not per notch)
        _zoomSettle ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(70), System.Windows.Threading.DispatcherPriority.Render,
            (_, _) => { _zoomSettle!.Stop(); DrawFrames(); Draw(); }, Dispatcher);
        _zoomSettle.Stop();
        _zoomSettle.Start();
        Dispatcher.BeginInvoke(DrawRulers, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private System.Windows.Threading.DispatcherTimer? _zoomSettle;

    /// <summary>
    /// Zoom that keeps one point still (like Illustrator and Photoshop): the point under the mouse stays under the mouse while
    /// the picture grows or shrinks around it. <paramref name="at"/>: a point of the view (null: the middle of the view).
    /// </summary>
    private void ZoomAt(double z, Point? at)
    {
        if (_vm?.Image == null) { SetZoom(z); return; }
        var vp = at ?? new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2);
        var pic = Scroller.TranslatePoint(vp, Overlay);
        SetZoom(z);
        Scroller.UpdateLayout();
        var now = Overlay.TranslatePoint(pic, Scroller);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + (now.X - vp.X));
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + (now.Y - vp.Y));
    }

    /// <summary>The mouse over the view, if it is there (for the zoom keys).</summary>
    private Point? MouseInView()
    {
        var p = Mouse.GetPosition(Scroller);
        return p.X >= 0 && p.Y >= 0 && p.X <= Scroller.ViewportWidth && p.Y <= Scroller.ViewportHeight ? p : null;
    }

    private void Fit()
    {
        if (_vm?.Image is not { } img) { Draw(); return; }
        UpdateWorld();
        // all the artboards (Design Mode), or the page, in the middle of the view
        var box = FitBox();
        double vw = Math.Max(100, Scroller.ActualWidth - 70), vh = Math.Max(100, Scroller.ActualHeight - 70);
        _fitZoom = Math.Clamp(Math.Min(Math.Min(vw / Math.Max(1, box.Width), vh / Math.Max(1, box.Height)), 3), MinZoom, 8);
        SetZoom(_fitZoom);
        Dispatcher.BeginInvoke(() => CenterOn(new Point(box.X + box.Width / 2, box.Y + box.Height / 2)), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => ZoomAt(_zoom * 1.25, null);
    private void OnZoomOut(object sender, RoutedEventArgs e) => ZoomAt(_zoom / 1.25, null);
    private void OnZoomFit(object sender, RoutedEventArgs e) => Fit();

    private string? _angleFlash;
    private DateTime _angleFlashUntil;

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (FrameWheel()) { e.Handled = true; return; }
        var mods = Keyboard.Modifiers;
        if (_stroking && (mods & ModifierKeys.Control) != 0 && _vm != null)
        {
            // Ctrl + wheel while drawing: the tarteesh (how long the pointed end is)
            var len = _vm.AdjustLiveTaper(e.Delta > 0 ? 1 : -1);
            Flash(Loc.F("Taper.Flash", len.ToString("0")), e.GetPosition(Overlay));
            e.Handled = true;
            return;
        }
        if (_xDown && _vm != null)
        {
            // X + wheel: the brush size (bigger steps on big brushes)
            _xWheel = true;
            double sz = _vm.BrushSize, step = sz >= 40 ? 4 : sz >= 20 ? 2 : 1;
            _vm.BrushSize = Math.Clamp(sz + (e.Delta > 0 ? step : -step), 1, 400);
            Flash($"{_vm.BrushSize:0} px", e.GetPosition(Overlay));
            e.Handled = true;
            return;
        }
        if ((mods & ModifierKeys.Alt) != 0 && _vm?.IsBrushTool == true)
        {
            // Alt + wheel turns the brush: 5° a notch, 1° with Shift
            double step = (mods & ModifierKeys.Shift) != 0 ? 1 : 5;
            var a = _vm.RotateBrush(e.Delta > 0 ? step : -step);
            Flash($"{a:0}°", e.GetPosition(Overlay));
            e.Handled = true;
            return;
        }
        if ((mods & ModifierKeys.Control) != 0)
        {
            e.Handled = true;
            ZoomAt(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), e.GetPosition(Scroller));
            return;
        }
    }

    /// <summary>A small label by the mouse for a moment (the brush angle or size).</summary>
    private void Flash(string text, Point at)
    {
        _angleFlash = text;
        _angleFlashUntil = DateTime.Now.AddMilliseconds(900);
        _mouse = at;
        DrawLive();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        t.Tick += (_, _) => { t.Stop(); DrawLive(); };
        t.Start();
    }

    private bool _xDown, _xWheel;

    /// <summary>Ctrl+Z gave the brush back as it was: what changed shows by the mouse.</summary>
    private void OnBrushReverted(string what)
    {
        var at = _mouse ?? (Overlay.IsMouseOver ? Mouse.GetPosition(Overlay) : new Point(Overlay.ActualWidth / 2, Overlay.ActualHeight / 2));
        Flash(what, at);
    }

    /// <summary>Another brush in hand: its card glows once in the brand colour.</summary>
    private void OnBrushGlow()
    {
        if (BrushNow == null) return;
        var c = Accent;
        var b = new SolidColorBrush(Color.FromArgb(0x70, c.R, c.G, c.B));
        BrushNow.BorderBrush = b;
        var fade = new System.Windows.Media.Animation.ColorAnimation(Color.FromArgb(0, c.R, c.G, c.B), TimeSpan.FromMilliseconds(900)) { BeginTime = TimeSpan.FromMilliseconds(250) };
        fade.Completed += (_, _) => BrushNow.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        b.BeginAnimation(SolidColorBrush.ColorProperty, fade);
    }

    /// <summary>The Brushes list opened: scrolled to the brush in use.</summary>
    private void OnBrushListOpened(BrushItem? b)
    {
        if (b == null) return;
        Dispatcher.BeginInvoke(() => { if (_vm?.BrushList.FirstOrDefault(x => x.IsBrush && x.Index == b.Index) is { } row) BrushListBox.ScrollIntoView(row); },
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>A stroke taken in hand: its brush is shown in the Brushes list.</summary>
    private void OnBrushFollowed(BrushItem? b)
    {
        if (b == null) return;
        Dispatcher.BeginInvoke(() => BrushListBox.ScrollIntoView(b), System.Windows.Threading.DispatcherPriority.Loaded);
        if (_mouse is { } m) Flash($"{b.Tip.Name} · {b.Tip.Angle:0}° · {b.Tip.Size:0} px", m);
    }

    // ------------------------------------------------------------------ input: pen tool (Illustrator style)
    private PenNode? _dragNode;
    private Point _downAt;
    private Point? _mouse;
    private bool _stroking;
    private (PenNode Node, string Part)? _edit;
    private (int K, string Part)? _fitEdit;
    private Point? _refDrag;

    /// <summary>Pen pressure of a tablet (0–1); 0 for a mouse (the nib keeps its size).</summary>
    private double Pressure(MouseEventArgs e)
    {
        if (e.StylusDevice == null) return 0;
        var pts = e.StylusDevice.GetStylusPoints(Overlay);
        return pts.Count > 0 ? pts[^1].PressureFactor : 0;
    }

    private void OnOverlayDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        FinishNudge();
        if (_vm == null || _space) return;
        var p = e.GetPosition(Overlay);
        if (_editor != null && !_vm.IsTypeMode) CommitEditor();
        // the Artboard tool; with any other tool a click on an artboard brings it in front
        if (FrameToolDown(p, e)) { e.Handled = true; return; }
        if (_vm.HasFrames && _vm.FrameAt(p) is var fi && fi >= 0 && fi != _vm.CurrentFrame) _vm.CurrentFrame = fi;
        if (_vm.IsTypeMode) { TypeDown(p, e); return; }
        if (_vm.IsShapeMode)
        {
            // a Shape tool: dragged from here (a click without a drag asks the exact sizes)
            p = _vm.Snap(p, 6 / _zoom);
            _shapeFrom = p; _shapeTo = p; _shapeLast = p; _shapeKind = _vm.ShapeTool; _shapeOuter = null;
            Overlay.CaptureMouse();
            e.Handled = true;
            DrawLive();
            return;
        }
        if (_vm.IsDrawPen || _vm.IsCurvatureMode) p = _vm.Snap(p, 6 / _zoom);   // pen anchors and Curvature points snap to the guides
        if (_vm.Tool is "entry" or "exit") { _vm.Click(p, 10 / _zoom); return; }
        if (_vm.IsSelectMode) { SelectDown(p, e); return; }
        if (EyedropperDown(p, e)) return;
        if (_vm.IsScissorsMode) { _vm.CutAt(p, 6 / _zoom); e.Handled = true; return; }
        if (_vm.IsKnifeMode) { _knife = [p]; Overlay.CaptureMouse(); e.Handled = true; return; }
        if (_vm.IsCurvatureMode) { CurvatureDown(p, e); return; }
        if (_vm.IsBrushTool)
        {
            // Ctrl + click: select a stroke to edit it (like the selection tool under Ctrl in Illustrator); on nothing: none
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                _vm.SelectStroke(_vm.HitStroke(p, 6 / _zoom));
                e.Handled = true;
                return;
            }
            // an anchor or a handle of the selected stroke: dragged
            if (_vm.HitFit(p, 7 / _zoom) is { } fh)
            {
                _vm.Checkpoint();
                _fitEdit = fh;
                Overlay.CaptureMouse();
                e.Handled = true;
                return;
            }
            _vm.BeginStroke(p, Pressure(e));
            _strokeDownAt = p;
            if (_zoom < 0.5) _vm.LowZoomHint();
            Overlay.CaptureMouse();
            _stroking = true;
            e.Handled = true;
            return;
        }
        bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (_vm.IsOnFirstAnchor(p, 10 / _zoom) && !alt) { _vm.CloseShape(); return; }
        // editing the path: drag an anchor or a handle (Alt breaks the handles apart); Alt + click on the last anchor cuts its out handle
        if (_vm.HitPen(p, 7 / _zoom) is { } hit)
        {
            if (alt && hit.Part == "anchor" && _vm.IsLastAnchor(hit.Node)) { _vm.CutOutHandle(hit.Node); e.Handled = true; return; }
            _vm.Checkpoint();
            _edit = hit;
            Overlay.CaptureMouse();
            e.Handled = true;
            return;
        }
        // a click adds a corner anchor; dragging before releasing pulls out smooth curve handles
        _dragNode = _vm.AddAnchor(p);
        _downAt = p;
        if (_dragNode != null) Overlay.CaptureMouse();
        e.Handled = true;
    }

    private void OnOverlayMove(object sender, MouseEventArgs e)
    {
        if (_vm == null) return;
        var p = e.GetPosition(Overlay);
        _mouse = p;
        if (_frameOp != null) { if (e.LeftButton == MouseButtonState.Pressed) FrameToolMove(p); else FrameToolUp(p); return; }
        if (e.LeftButton != MouseButtonState.Pressed && FrameHover(p)) return;
        if (_shapeFrom is { } sf0)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { _shapeFrom = null; DrawLive(); return; }
            if (_space) { var d = p - _shapeLast; _shapeFrom = sf0 + d; _shapeTo = (_shapeTo ?? sf0) + d; }   // Space: the shape moves
            else _shapeTo = _vm.Snap(p, 6 / _zoom);
            _shapeLast = p;
            // Ctrl on a star: its points stay, the dips between them follow the mouse
            if (_shapeKind == ShapeBuilder.Star && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
                _shapeOuter ??= Math.Max(1, ((_shapeTo ?? p) - sf0).Length);
            else _shapeOuter = null;
            DrawLive();
            return;
        }
        if (TypeMove(e.GetPosition(Overlay))) return;
        if (_vm.IsShapeMode) { DrawLive(); return; }
        if (_vm.IsSelectMode) { SelectMove(p, e); return; }
        if (_vm.IsEyedropperMode) { ShowDropTip(p); return; }
        HideDropTip();
        if (_vm.IsKnifeMode || _vm.IsScissorsMode)
        {
            if (_knife != null && e.LeftButton == MouseButtonState.Pressed && (p - _knife[^1]).Length * _zoom > 2) _knife.Add(p);
            DrawLive();
            return;
        }
        if (_vm.IsCurvatureMode)
        {
            if (_taperDrag != null && e.LeftButton == MouseButtonState.Pressed) { _vm.MoveTaper(_taperDrag, p); return; }
            if (_curvDrag >= 0 && e.LeftButton == MouseButtonState.Pressed) _vm.MoveCurvPoint(_curvDrag, _vm.Snap(p, 6 / _zoom));
            else { UpdateCurvCursor(p); DrawLive(); }
            return;
        }
        if (_edit is { } ed && e.LeftButton == MouseButtonState.Pressed)
        {
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            if (ed.Part == "anchor") _vm.MoveAnchor(ed.Node, p);
            else _vm.MoveHandle(ed.Node, ed.Part == "out", p, alt);
            return;
        }
        if (_fitEdit is { } fe && e.LeftButton == MouseButtonState.Pressed)
        {
            if (fe.Part == "anchor") _vm.MoveFitAnchor(fe.K, p);
            else _vm.MoveFitHandle(fe.K, fe.Part == "out", p, (Keyboard.Modifiers & ModifierKeys.Alt) != 0);
            return;
        }
        if (_stroking && e.LeftButton == MouseButtonState.Pressed)
        {
            // Ctrl held: the end of the stroke follows the mouse (smart smoothing), the point kept
            if (_vm.IsGrabbingTip || (Keyboard.Modifiers & ModifierKeys.Control) != 0) { _vm.GrabTip(p); return; }
            // Shift: a straight line from where the stroke began (Shift+Alt: at steps of 15°)
            bool straight = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (straight) { _vm.ExtendStroke(p, Pressure(e), 0.6 / _zoom, straight: true, snap: (Keyboard.Modifiers & ModifierKeys.Alt) != 0); return; }
            foreach (var q in Between(p)) _vm.ExtendStroke(q, Pressure(e), 0.6 / _zoom);
            _vm.ExtendStroke(p, Pressure(e), 0.6 / _zoom);
            return;
        }
        if (_vm.IsBrushTool) { DrawLive(); return; }   // nib preview follows the mouse
        if (_dragNode != null && e.LeftButton == MouseButtonState.Pressed)
        {
            if ((p - _downAt).Length * _zoom > 3) _vm.DragHandles(_dragNode, p, (Keyboard.Modifiers & ModifierKeys.Alt) != 0);
            return;
        }
        DrawLive();   // rubber band and pen cursor follow the mouse
    }

    private readonly Point[] _between = new Point[64];

    /// <summary>
    /// The mouse positions Windows saw since the last move (a fast hand skips many of them): the stroke gets every one,
    /// so quick curves keep their shape. Only those between the stroke's last point and the mouse, in order.
    /// </summary>
    private List<Point> Between(Point p)
    {
        var res = new List<Point>();
        if (_vm == null || _vm.CurrentStroke.Count == 0) return res;
        int n;
        try { n = Mouse.GetIntermediatePoints(Overlay, _between); } catch { n = -1; }
        if (n <= 1) return res;
        var last = new Point(_vm.CurrentStroke[^1][0], _vm.CurrentStroke[^1][1]);
        var pts = _between.Take(Math.Min(n, _between.Length)).ToList();
        if ((pts[0] - last).Length > (pts[^1] - last).Length) pts.Reverse();
        double reach = (p - last).Length + 2 / _zoom;
        foreach (var q in pts)
            if ((q - p).Length >= 0.3 / _zoom && (q - last).Length <= reach) res.Add(q);
        return res;
    }

    private void OnOverlayUp(object sender, MouseButtonEventArgs e)
    {
        if (FrameToolUp(e.GetPosition(Overlay))) { e.Handled = true; return; }
        if (TypeUp(e.GetPosition(Overlay))) { e.Handled = true; return; }
        if (_shapeFrom is { } sf && _vm != null)
        {
            var to = _shapeTo ?? sf;
            var kind = _shapeKind;
            var outer = _shapeOuter;
            _shapeFrom = null;
            if (Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            if ((to - sf).Length * _zoom < 3)
            {
                // a click: the window of exact sizes, the shape made at the point
                if (ShapeOptionsWindow.Ask(kind, _vm) is { } r) _vm.AddShape(kind, _vm.ShapeAt(kind, sf, r.W, r.H));
            }
            else _vm.AddShape(kind, _vm.ShapeFit(kind, sf, to, shift, alt, outer));
            DrawLive();
            Focus();
            return;
        }
        if (_stroking)
        {
            _stroking = false;
            // Shift + click (no drag): a straight stroke from where the last one ended
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            var up = e.GetPosition(Overlay);
            if (shift && _vm != null && (up - _strokeDownAt).Length * _zoom < 3)
                _vm.ConnectFromLast(up, snap: (Keyboard.Modifiers & ModifierKeys.Alt) != 0);
            _vm?.EndStroke(stay: shift, zoom: _zoom);
        }
        if (_fitEdit != null) { _fitEdit = null; _vm?.EndFitEdit(); }
        if (_curvDrag >= 0) { _curvDrag = -1; _vm?.EndCurvEdit(); }
        if (_taperDrag != null) { var part = _taperDrag; _taperDrag = null; _vm?.EndTaperEdit(part); }
        if (_vm?.IsSelectMode == true) SelectUp(e.GetPosition(Overlay));
        if (_knife != null)
        {
            var line = _knife;
            _knife = null;
            if (line.Count >= 2) _vm?.KnifeCut(line);
            DrawLive();
        }
        _dragNode = null;
        _edit = null;
        _refDrag = null;
        if (Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
    }

    private void OnOverlayLeave(object sender, MouseEventArgs e)
    {
        if (_stroking || _dragNode != null) return;
        _mouse = null;
        HideDropTip();
        DrawLive();
    }

    /// <summary>Right click: the next letter (Shift: the one before) — when a letter is finished, like turning a page.</summary>
    private void OnOverlayRight(object sender, MouseButtonEventArgs e)
    {
        Focus();
        if (_vm == null || _stroking) return;
        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0 && _vm.IsSelectMode)
        {
            // Alt + right-button drag: copies of the picked drawings move with the mouse (the originals stay)
            _rightDrag = true;
            SelectDown(e.GetPosition(Overlay), e);
            return;
        }
        // Design Mode: the menu of the artboard (Cut, Copy, Paste, Paste special, Arrange), like Illustrator's
        if (_vm.IsDesign) { _rightMenuAt = e.GetPosition(Overlay); return; }
        // on a drawing: its letter (to check what the cut gave, or change it); on nothing: the next letter — when the button
        // is let go (the menu then stays open: it is not closed by the button coming up)
        _rightPending = e.GetPosition(Overlay);
    }

    private Point? _rightPending;
    private System.Windows.Controls.Primitives.Popup? _letterPopup;

    private List<Point>? _knife;
    private bool _rightDrag;

    private Point? _rightMenuAt;

    private void OnOverlayRightUp(object sender, MouseButtonEventArgs e)
    {
        if (_rightMenuAt is { } mp && _vm != null)
        {
            _rightMenuAt = null;
            e.Handled = true;
            ShowArtboardMenu(mp);
            return;
        }
        if (_rightPending is { } rp && !_rightDrag && _vm != null)
        {
            _rightPending = null;
            e.Handled = true;
            var targets = _vm.IsDesign ? new List<Segment>() : _vm.TargetsAt(rp, 4 / _zoom);
            if (targets.Count > 0) ShowLetterMenu(targets);
            else _vm.StepLetter((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
            return;
        }
        _rightPending = null;
        if (!_rightDrag) return;
        _rightDrag = false;
        SelectUp(e.GetPosition(Overlay));
        if (Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
        e.Handled = true;
    }

    /// <summary>
    /// The artboard's menu (right click, Design Mode), like Illustrator's: Cut, Copy, Paste, Paste ▸ (in Front, in Back, in
    /// Place), Arrange ▸ (to the Front, Forward, Backward, to the Back, to the Current Layer). A drawing not picked under the
    /// mouse is picked first. What cannot be done now is greyed out.
    /// </summary>
    private void ShowArtboardMenu(Point at)
    {
        if (_vm == null) return;
        if (_vm.HitAny(at, 4 / _zoom) is { } hit && !_vm.Selection.Contains(hit))
        {
            if (!_vm.IsSelectMode) _vm.UseSelect();
            _vm.Selection.Clear();
            _vm.PictureSelection.Clear();
            _vm.Selection.Add(hit);
            _vm.SyncLayerSelection();
            Draw();
        }
        bool sel = _vm.HasSelection, paste = _vm.CanPasteAny;
        var menu = new ContextMenu { PlacementTarget = Overlay, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        MenuItem Item(string key, string gesture, bool on, Action act)
        {
            var mi = new MenuItem { Header = Loc.T(key), InputGestureText = gesture, IsEnabled = on };
            mi.Click += (_, _) => { act(); Draw(); };
            return mi;
        }
        menu.Items.Add(Item("Menu.Cut", "Ctrl+X", sel, () => _vm.CutSelection()));
        menu.Items.Add(Item("Menu.Copy", "Ctrl+C", sel, () => _vm.CopySelection()));
        menu.Items.Add(Item("Menu.Paste", "Ctrl+V", paste, () => _vm.PasteAny("center", at)));
        var special = new MenuItem { Header = Loc.T("Menu.PasteSpecial"), IsEnabled = paste };
        special.Items.Add(Item("Menu.PasteFront", "Ctrl+F", _vm.CanPaste, () => _vm.Paste("front", null)));
        special.Items.Add(Item("Menu.PasteBack", "Ctrl+B", _vm.CanPaste, () => _vm.Paste("back", null)));
        special.Items.Add(Item("Menu.PasteInPlace", "Shift+Ctrl+V", paste, () => _vm.PasteAny("inplace", null)));
        menu.Items.Add(special);
        menu.Items.Add(new Separator());
        var arrange = new MenuItem { Header = Loc.T("Menu.Arrange"), IsEnabled = sel };
        arrange.Items.Add(Item("Menu.BringFront", "Shift+Ctrl+]", _vm.CanArrange("front"), () => _vm.Arrange("front")));
        arrange.Items.Add(Item("Menu.BringForward", "Ctrl+]", _vm.CanArrange("forward"), () => _vm.Arrange("forward")));
        arrange.Items.Add(Item("Menu.SendBackward", "Ctrl+[", _vm.CanArrange("backward"), () => _vm.Arrange("backward")));
        arrange.Items.Add(Item("Menu.SendBack", "Shift+Ctrl+[", _vm.CanArrange("back"), () => _vm.Arrange("back")));
        arrange.Items.Add(new Separator());
        arrange.Items.Add(Item("Menu.SendToLayer", "", _vm.CanSendToCurrentLayer, () => _vm.SendToCurrentLayer()));
        menu.Items.Add(arrange);
        // inside an artboard: send it (a copy) to Knowledge Studio
        if (_vm.HasFrames && _vm.FrameAt(at) is var fi && fi >= 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Artboards.SendToKs", "", true, () => { if (!_vm.IsFramePicked(fi)) _vm.PickFrame(fi, false, false); _vm.SendFramesToKnowledge(); }));
        }
        menu.IsOpen = true;
    }

    /// <summary>
    /// The letters menu: the letters of the text as tiles (like the Letters panel), the one the drawing belongs to ticked;
    /// a row to make it the tashkeel of a letter, and an ornament button.
    /// </summary>
    private void ShowLetterMenu(List<Segment> targets)
    {
        if (_vm == null) return;
        var first = targets[0];
        string mode = first.Kind == "diacritic" ? "diacritic" : "stroke";
        bool strokes = targets.Any(t => t.Brush != null);
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, StaysOpen = false, AllowsTransparency = true,
            PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade,
        };
        var root = new StackPanel { Margin = new Thickness(12) };
        var card = new Border
        {
            Child = root, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(248, 32, 32, 36)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.5 },
            FlowDirection = FlowDirection,
        };
        popup.Child = card;
        _letterPopup?.SetCurrentValue(System.Windows.Controls.Primitives.Popup.IsOpenProperty, false);
        _letterPopup = popup;
        // the title, and an X that closes it
        var head = new DockPanel { Margin = new Thickness(2, 0, 0, 8) };
        var close = new Button
        {
            Content = new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Foreground = Brushes.White },
            Width = 26, Height = 24, Padding = new Thickness(0), Focusable = false, Cursor = Cursors.Hand, ToolTip = Loc.T("Win.Close"),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(10, -4, -4, 0),
        };
        close.Click += (_, _) => popup.IsOpen = false;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock
        {
            Text = targets.Count > 1 ? Loc.F("Menu.LetterOfN", targets.Count) : Loc.T("Menu.LetterOf"), Foreground = Brushes.White,
            Opacity = 0.75, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
        });
        root.Children.Add(head);
        var tiles = new WrapPanel { FlowDirection = FlowDirection.RightToLeft, MaxWidth = 380 };
        void Fill()
        {
            tiles.Children.Clear();
            foreach (var c in _vm.Chips)
            {
                int idx = c.Chip.Index;
                bool tick = first.Chip == idx && first.Kind == mode;
                var col = c.UiColor;
                var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                stack.Children.Add(new TextBlock { Text = c.Letter, FontSize = 22, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.RightToLeft });
                stack.Children.Add(new TextBlock { Text = c.FormText, FontSize = 10, Foreground = Brushes.White, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center });
                var grid = new Grid();
                grid.Children.Add(stack);
                if (tick) grid.Children.Add(new TextBlock { Text = "✓", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(col), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, -2, 0) });
                var b = new Button
                {
                    Content = grid, Width = 58, Height = 62, Margin = new Thickness(3), Padding = new Thickness(0), Cursor = Cursors.Hand,
                    Background = new SolidColorBrush(tick ? Color.FromArgb(80, col.R, col.G, col.B) : Color.FromArgb(28, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(col), BorderThickness = new Thickness(tick ? 2.5 : 1.5), Focusable = false,
                };
                b.Click += (_, _) => { popup.IsOpen = false; _vm.AssignLetter(targets, idx, mode); };
                tiles.Children.Add(b);
            }
        }
        if (strokes)
        {
            // letter or tashkeel of the letter
            var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (key, kind) in new[] { ("Menu.AsLetter", "stroke"), ("Menu.AsTashkeel", "diacritic") })
            {
                var rb = new RadioButton { Content = Loc.T(key), IsChecked = mode == kind, Foreground = Brushes.White, Margin = new Thickness(2, 0, 14, 0), GroupName = "lettermode", Focusable = false };
                var k = kind;
                rb.Checked += (_, _) => { mode = k; Fill(); };
                modes.Children.Add(rb);
            }
            root.Children.Add(modes);
        }
        Fill();
        root.Children.Add(tiles);
        if (strokes)
        {
            var orn = new Button { Content = Loc.T("Menu.AsOrnament"), Margin = new Thickness(3, 10, 3, 0), Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Stretch, Focusable = false };
            orn.Click += (_, _) => { popup.IsOpen = false; _vm.AssignLetter(targets, -1, "ornament"); };
            root.Children.Add(orn);
        }
        popup.PlacementTarget = Overlay;
        popup.IsOpen = true;
    }

    // ------------------------------------------------------------------ Selection tool (V): pick, move, scale, turn (Illustrator)
    private string? _tMode;          // move | scale | rotate | marquee
    private Point _tFrom;
    private Rect _tBox;
    private (double X, double Y) _tHandle;
    private bool _tMoved;

    /// <summary>The handle of the box under the mouse: (0|0.5|1, 0|0.5|1) — or a rotation zone just outside a corner.</summary>
    private (string Kind, double X, double Y)? BoxPart(Point p)
    {
        if (_vm == null || !_vm.HasSelection || !_vm.ShowTransform) return null;
        var b = _vm.SelectionBounds();
        if (b.IsEmpty) return null;
        double r = 6 / _zoom;
        foreach (var hx in new[] { 0, 0.5, 1 })
            foreach (var hy in new[] { 0, 0.5, 1 })
            {
                if (hx == 0.5 && hy == 0.5) continue;
                var h = new Point(b.X + b.Width * hx, b.Y + b.Height * hy);
                if ((h - p).Length <= r) return ("scale", hx, hy);
            }
        foreach (var hx in new[] { 0.0, 1 })
            foreach (var hy in new[] { 0.0, 1 })
            {
                var h = new Point(b.X + b.Width * hx, b.Y + b.Height * hy);
                double d = (h - p).Length * _zoom;
                if (d > 6 && d < 22 && !b.Contains(p)) return ("rotate", hx, hy);
            }
        return null;
    }

    private void SelectDown(Point p, MouseButtonEventArgs e)
    {
        // a double click on a text writes in it (the Type tool comes, like Illustrator)
        if (e.ClickCount >= 2 && _vm!.HitAny(p, 4 / _zoom) is { TextObj: not null } txt)
        {
            _vm.UseType(null);
            UpdateTypeIcon();
            _vm.EditText(txt);
            e.Handled = true;
            return;
        }
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        _tFrom = p;
        _tMoved = false;
        if (BoxPart(p) is { } part)
        {
            _tMode = part.Kind;
            _tHandle = (part.X, part.Y);
            _tBox = _vm!.SelectionBounds();
            _vm.BeginTransform();
        }
        else
        {
            var hit = _vm!.HitAny(p, 4 / _zoom);
            _vm.SelectedGuide = null;
            if (hit == null && _vm.HitGuide(p, 4 / _zoom) is { } g)
            {
                // a guide: moved; dragged off the picture it goes
                _vm.BeginGuideDrag();
                _vm.SelectedGuide = g;
                _guideDrag = g;
                _tMode = "guide";
                Overlay.CaptureMouse();
                e.Handled = true;
                Draw();
                return;
            }
            if (hit == null && _vm.HitPicture(p) is { } pic)
            {
                // a reference picture (under the drawings): taken and moved like a drawing
                if (!_vm.PictureSelection.Contains(pic) || shift) _vm.SelectPicture(pic, shift);
                _tMode = "move"; _tBox = _vm.SelectionBounds(); BeginMove();
            }
            else if (hit == null) { if (!shift) _vm.ClearSelection(); _tMode = "marquee"; }
            else
            {
                bool was = _vm.Selection.Contains(hit);
                if (!was || shift) _vm.SelectAt(p, 4 / _zoom, shift);
                if (_vm.Selection.Contains(hit)) { _tMode = "move"; _tBox = _vm.SelectionBounds(); BeginMove(); }
                else _tMode = null;
            }
        }
        Overlay.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>A move begins; with Alt the copies are made when the mouse starts moving (a click alone copies nothing).</summary>
    private void BeginMove()
    {
        _altCopy = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (!_altCopy) _vm?.BeginTransform();
    }

    private bool _altCopy;

    private void SelectMove(Point p, MouseEventArgs e)
    {
        if (_vm == null) return;
        bool held = e.LeftButton == MouseButtonState.Pressed || (_rightDrag && e.RightButton == MouseButtonState.Pressed);
        if (!held || _tMode == null) { UpdateSelectCursor(p); DrawLive(); return; }
        if (!_tMoved && (p - _tFrom).Length * _zoom < 2) return;
        if (!_tMoved && _altCopy && _tMode == "move")
        {
            _altCopy = false;
            if (_vm.DuplicateSelection()) { _vm.BeginTransform(checkpoint: false); _tBox = _vm.SelectionBounds(); }
        }
        _tMoved = true;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        var m = Matrix.Identity;
        switch (_tMode)
        {
            case "guide" when _guideDrag is { } gd: _vm.MoveGuide(gd, gd.Dir == 'h' ? p.Y : p.X); return;
            case "marquee": DrawLive(); return;
            case "move":
            {
                var d = p - _tFrom;
                if (shift) { if (Math.Abs(d.X) > Math.Abs(d.Y)) d.Y = 0; else d.X = 0; }
                d = _vm.SnapMove(_tBox, d, 6 / _zoom);
                m.Translate(d.X, d.Y);
                break;
            }
            case "scale":
            {
                var (hx, hy) = _tHandle;
                var anchor = alt ? new Point(_tBox.X + _tBox.Width / 2, _tBox.Y + _tBox.Height / 2)
                                 : new Point(_tBox.X + _tBox.Width * (1 - hx), _tBox.Y + _tBox.Height * (1 - hy));
                double sx = 1, sy = 1;
                if (hx != 0.5 && Math.Abs(_tFrom.X - anchor.X) > 1e-6) sx = (p.X - anchor.X) / (_tFrom.X - anchor.X);
                if (hy != 0.5 && Math.Abs(_tFrom.Y - anchor.Y) > 1e-6) sy = (p.Y - anchor.Y) / (_tFrom.Y - anchor.Y);
                if (shift)
                {
                    if (hx == 0.5) sx = sy;
                    else if (hy == 0.5) sy = sx;
                    else { var u = Math.Abs(sx) > Math.Abs(sy) ? sx : sy; sx = sy = u; }
                }
                sx = Math.Abs(sx) < 0.01 ? 0.01 * Math.Sign(sx == 0 ? 1 : sx) : sx;
                sy = Math.Abs(sy) < 0.01 ? 0.01 * Math.Sign(sy == 0 ? 1 : sy) : sy;
                m.Translate(-anchor.X, -anchor.Y);
                m.Scale(sx, sy);
                m.Translate(anchor.X, anchor.Y);
                break;
            }
            case "rotate":
            {
                var c = new Point(_tBox.X + _tBox.Width / 2, _tBox.Y + _tBox.Height / 2);
                double a = (Math.Atan2(p.Y - c.Y, p.X - c.X) - Math.Atan2(_tFrom.Y - c.Y, _tFrom.X - c.X)) * 180 / Math.PI;
                if (shift) a = Math.Round(a / 45) * 45;
                m.RotateAt(a, c.X, c.Y);
                Flash($"{(a % 360 + 360) % 360:0}°", p);
                break;
            }
        }
        _vm.ApplyTransform(m);
    }

    private void SelectUp(Point p)
    {
        if (_vm == null) return;
        if (_tMode == "guide" && _guideDrag is { } gd)
        {
            double pos = gd.Dir == 'h' ? p.Y : p.X, max = gd.Dir == 'h' ? Overlay.Height : Overlay.Width;
            if (pos < 0 || pos > max) _vm.RemoveGuide(gd, checkpoint: false);
            _guideDrag = null;
        }
        else if (_tMode == "marquee" && _tMoved)
            _vm.SelectIn(new Rect(_tFrom, p), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        else if (_tMode is "move" or "scale" or "rotate") { _vm.EndTransform(); UpdateWorld(); }
        _tMode = null;
        _altCopy = false;
        DrawLive();
    }

    private void UpdateSelectCursor(Point p)
    {
        if (_space || _panning) return;
        var part = BoxPart(p);
        Overlay.Cursor = part switch
        {
            { Kind: "rotate" } => Cursors.None,   // a turning arrow is drawn by the mouse
            { Kind: "scale", X: 0.5 } => Cursors.SizeNS,
            { Kind: "scale", Y: 0.5 } => Cursors.SizeWE,
            { Kind: "scale" } k => (k.X == k.Y) ? Cursors.SizeNWSE : Cursors.SizeNESW,
            // Alt over what is picked: the double arrow (a drag copies)
            _ when (Keyboard.Modifiers & ModifierKeys.Alt) != 0 && _vm != null && (_vm.HitAny(p, 4 / _zoom) is { } h && _vm.Selection.Contains(h)
                   || _vm.HitPicture(p) is { } hp && _vm.PictureSelection.Contains(hp)) => CursorFactory.CopyArrow,
            _ => Cursors.Arrow,
        };
        _rotateCursor = part is { Kind: "rotate" };
    }

    private bool _rotateCursor;
    private (char Dir, int Index)? _guideDrag;

    // ------------------------------------------------------------------ rulers and guides (Ctrl+R, like Illustrator)
    private char? _guideNew;
    private double _guideNewPos;

    private void OnScrolled(object sender, ScrollChangedEventArgs e) { ForgetSeen(); DrawRulers(); }

    /// <summary>A guide pulled out of a ruler: the top one gives a horizontal guide, the left one a vertical guide.</summary>
    private void OnRulerDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm?.Image == null || sender is not Canvas c) return;
        _guideNew = (c.Tag as string) == "h" ? 'h' : 'v';
        if (!_vm.ShowGuides) _vm.ShowGuides = true;
        c.CaptureMouse();
        e.Handled = true;
    }

    private void OnRulerMove(object sender, MouseEventArgs e)
    {
        if (_guideNew is not { } dir || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(Overlay);
        _guideNewPos = dir == 'h' ? p.Y : p.X;
        _mouse = p;
        Flash($"{_guideNewPos:0} px", p);
    }

    private void OnRulerUp(object sender, MouseButtonEventArgs e)
    {
        if (_guideNew is not { } dir || sender is not Canvas c) return;
        c.ReleaseMouseCapture();
        _guideNew = null;
        // dropped on the picture's view (not back on the ruler): the guide stays
        var v = e.GetPosition(Scroller);
        bool onView = v.X > RulerLeft.ActualWidth && v.Y > RulerTop.ActualHeight && v.X < Scroller.ActualWidth && v.Y < Scroller.ActualHeight;
        if (onView && _vm != null) _vm.AddGuide(dir, _guideNewPos);
        DrawLive();
    }

    /// <summary>The rulers: ticks in picture pixels, following the zoom and the scroll, and a mark where the mouse is.</summary>
    private void DrawRulers()
    {
        if (_vm?.Image == null || !_vm.ShowRulers || RulerTop.ActualWidth <= 0) { RulerTop.Children.Clear(); RulerLeft.Children.Clear(); return; }
        RulerTop.Children.Clear();
        RulerLeft.Children.Clear();
        // a tick every 1, 2 or 5 × 10ⁿ pixels, at least 60 screen pixels apart for the numbered ones
        double major = 1;
        foreach (var k in new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000 }) { major = k; if (k * _zoom >= 60) break; }
        double minor = major / 10;
        var tick = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255));
        void Axis(Canvas c, bool horizontal)
        {
            double len = horizontal ? c.ActualWidth : c.ActualHeight;
            var a = c.TranslatePoint(new Point(0, 0), Overlay);
            var b = c.TranslatePoint(horizontal ? new Point(len, 0) : new Point(0, len), Overlay);
            double from = horizontal ? a.X : a.Y, to = horizontal ? b.X : b.Y;
            for (double v = Math.Floor(from / minor) * minor; v <= to; v += minor)
            {
                var sp = Overlay.TranslatePoint(horizontal ? new Point(v, 0) : new Point(0, v), c);
                double at = horizontal ? sp.X : sp.Y;
                bool big = Math.Abs(v / major - Math.Round(v / major)) < 1e-6;
                bool mid = !big && Math.Abs(v / (major / 2) - Math.Round(v / (major / 2))) < 1e-6;
                double h = big ? 18 : mid ? 8 : 4;
                var line = horizontal
                    ? new Shapes.Line { X1 = at, X2 = at, Y1 = 18 - h, Y2 = 18, Stroke = tick, StrokeThickness = 1 }
                    : new Shapes.Line { Y1 = at, Y2 = at, X1 = 18 - h, X2 = 18, Stroke = tick, StrokeThickness = 1 };
                c.Children.Add(line);
                if (big)
                {
                    var t = new TextBlock { Text = v.ToString("0"), FontSize = 9, Foreground = tick };
                    if (horizontal) { Canvas.SetLeft(t, at + 2); Canvas.SetTop(t, 0); }
                    else { t.LayoutTransform = new RotateTransform(-90); Canvas.SetLeft(t, 0); Canvas.SetTop(t, at - 2 - t.Text.Length * 5.5); }
                    c.Children.Add(t);
                }
            }
            if (_mouse is { } m)
            {
                var sp = Overlay.TranslatePoint(m, c);
                double at = horizontal ? sp.X : sp.Y;
                c.Children.Add(horizontal
                    ? new Shapes.Line { X1 = at, X2 = at, Y1 = 0, Y2 = 18, Stroke = new SolidColorBrush(Accent), StrokeThickness = 1 }
                    : new Shapes.Line { Y1 = at, Y2 = at, X1 = 0, X2 = 18, Stroke = new SolidColorBrush(Accent), StrokeThickness = 1 });
            }
        }
        Axis(RulerTop, true);
        Axis(RulerLeft, false);
    }

    // ------------------------------------------------------------------ Curvature tool (Shift+~)
    private int _curvDrag = -1;
    private string? _taperDrag;

    private void CurvatureDown(Point p, MouseButtonEventArgs e)
    {
        var vm = _vm!;
        e.Handled = true;
        if (vm.CurvDraft.Count > 0)
        {
            if (vm.IsOnFirstCurvPoint(p, 8 / _zoom)) { vm.FinishCurvDraft(close: true); return; }
            if (e.ClickCount >= 2) vm.CornerLastCurvPoint(); else vm.AddCurvPoint(p, false);
            return;
        }
        if (vm.SelectedStroke != null && vm.HitTaper(p, 7 / _zoom) is { } part)
        {
            // the point of the letter (tarteesh): its end, where its cut starts, its cut's two handles
            if (part == "D" && (Keyboard.Modifiers & ModifierKeys.Alt) != 0) { vm.FlipTaperSide(); return; }
            vm.BeginTaperEdit(part);
            _taperDrag = part;
            Overlay.CaptureMouse();
            return;
        }
        if (vm.SelectedStroke is { } sel)
        {
            double pathTol = Math.Max(6 / _zoom, (sel.Brush?.Size ?? 0) / 2);
            if (vm.HitCurv(p, 7 / _zoom, pathTol) is { } h)
            {
                if (h.Part == "anchor" && e.ClickCount >= 2) { vm.ToggleCorner(h.K); return; }
                vm.BeginCurvEdit(h.K);
                _curvDrag = h.K;
                Overlay.CaptureMouse();
                return;
            }
        }
        if (vm.HitStroke(p, 6 / _zoom) is { } other) { vm.SelectStroke(other); vm.CurvPoint = -1; return; }
        vm.AddCurvPoint(p, false);
    }

    // ------------------------------------------------------------------ the stroke being drawn: only its new part is drawn
    private StrokeGeometry.NibSweep? _sweep;
    private Shapes.Path? _livePath;

    private void OnLiveStroke()
    {
        if (_vm == null || _sweep == null || _livePath == null) { DrawLive(); return; }
        if (_vm.LiveTapered)
        {
            // with a point (or its end dragged) the stroke is drawn whole — at most once a frame
            if (_liveRebuild) return;
            _liveRebuild = true;
            Dispatcher.BeginInvoke(() =>
            {
                _liveRebuild = false;
                if (_vm?.LiveTapered == true && _livePath != null) _livePath.Data = _vm.LiveTaperGeometry();
            }, System.Windows.Threading.DispatcherPriority.Render);
            return;
        }
        if (_vm.LiveRebuilt) { _vm.LiveRebuilt = false; DrawLive(); return; }
        if (!ReferenceEquals(_livePath.Data, _sweep.Group)) { DrawLive(); return; }
        for (int i = _sweep.Count; i < _vm.CurrentStroke.Count; i++) _sweep.Add(_vm.CurrentStroke[i]);
    }

    private bool _liveRebuild;

    /// <summary>Shift / Alt pressed or let go while drawing: the stroke straight (to the mouse) or the hand's again.</summary>
    private void RestraightenAfterKey()
    {
        if (_vm == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_vm == null || !_stroking) return;
            var m = Mouse.GetPosition(Overlay);
            var mods = Keyboard.Modifiers;
            _vm.StraightenStroke(m, (mods & ModifierKeys.Shift) != 0, (mods & ModifierKeys.Alt) != 0);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }
    private Point _strokeDownAt;

    // ------------------------------------------------------------------ Brushes panel
    private void OnBrushClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.DataContext is not BrushItem b) return;
        _brushDownAt = null;
        if (b.IsRenaming) return;
        // Ctrl + click picks brushes one by one; Shift + click picks a run of them (to be grouped)
        var mods = Keyboard.Modifiers;
        if (b.IsBrush && (mods & ModifierKeys.Control) != 0) { _vm.MarkBrush(b); e.Handled = true; return; }
        if (b.IsBrush && (mods & ModifierKeys.Shift) != 0) { _vm.MarkBrushRun(b); e.Handled = true; return; }
        if (b.IsGroup && e.ClickCount >= 2)
        {
            // a group's row: a click folds it, a double click names it (the fold of the first click undone)
            _vm.ToggleBrushGroup(b);
            if (_vm.BrushList.FirstOrDefault(x => x.Group == b.Group) is { } row) _vm.RenameBrushCommand.Execute(row);
        }
        else if (e.ClickCount >= 2) _vm.EditBrushCommand.Execute(b);
        else
        {
            if (_vm.HasMarkedBrushes && !b.IsGroup) _vm.ClearBrushMarks();
            _vm.SelectBrushCommand.Execute(b);
            // held and moved: the brush is dragged to another place of the list
            _brushDownAt = e.GetPosition(BrushListBox);
            _brushDownItem = b;
        }
        e.Handled = true;
    }

    private void OnBrushRenameMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrushItem b) _vm?.RenameBrushCommand.Execute(b);
    }

    private void OnRenameShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox t && t.IsVisible) Dispatcher.BeginInvoke(() => { t.Focus(); t.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnRenameKey(object sender, KeyEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BrushItem b || _vm == null) return;
        if (e.Key == Key.Enter) { _vm.CommitRename(b, keep: true); Focus(); e.Handled = true; }
        else if (e.Key == Key.Escape) { _vm.CommitRename(b, keep: false); Focus(); e.Handled = true; }
    }

    private void OnRenameLost(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrushItem b) _vm?.CommitRename(b, keep: true);
    }

    private void OnBrushEditMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrushItem b) _vm?.EditBrushCommand.Execute(b);
    }

    private void OnBrushPinMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrushItem b) _vm?.TogglePinCommand.Execute(b);
    }

    private void OnBrushGroupMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrushItem b) _vm?.GroupBrushes(b);
    }

    private void OnBrushUngroupMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrushItem b) _vm?.UngroupBrushesCommand.Execute(b);
    }

    private void OnBrushDuplicateMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrushItem b) _vm?.DuplicateBrushCommand.Execute(b);
    }

    // ------------------------------------------------------------------ input: hand tool (hold Space, or the middle button)
    private bool _space, _panning;
    private Point _panFrom;
    private double _panH, _panV;

    /// <summary>The pointer of the tool in use (the pen and the brush draw their own).</summary>
    private Cursor ModeCursor() =>
        _vm == null ? Cursors.Arrow
        : _vm.AdjustReference && _vm.IsArtboard ? Cursors.SizeAll
        : _vm.IsSelectMode ? Cursors.Arrow
        : _vm.IsArtboardMode ? Cursors.SizeAll
        : _vm.IsCurvatureMode ? CursorFactory.Curvature
        : _vm.IsTypeMode ? Cursors.IBeam
        : _vm.IsShapeMode ? Cursors.Cross
        : _vm.IsScissorsMode || _vm.IsKnifeMode ? Cursors.Cross
        : _vm.IsEyedropperMode ? CursorFactory.Eyedropper
        : _vm.Tool is "entry" or "exit" ? Cursors.Cross : Cursors.None;

    private void SetHand(bool on)
    {
        Overlay.Cursor = on ? Cursors.Hand : ModeCursor();
        Scroller.Cursor = on ? Cursors.Hand : null;
    }

    private void OnPanDown(object sender, MouseButtonEventArgs e)
    {
        bool middle = e.ChangedButton == MouseButton.Middle;
        if (!(middle || (_space && e.ChangedButton == MouseButton.Left))) return;
        _panning = true;
        _panFrom = e.GetPosition(Scroller);
        _panH = Scroller.HorizontalOffset;
        _panV = Scroller.VerticalOffset;
        SetHand(true);
        Scroller.CaptureMouse();
        e.Handled = true;
    }

    private void OnPanMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        var d = e.GetPosition(Scroller) - _panFrom;
        Scroller.ScrollToHorizontalOffset(_panH - d.X);
        Scroller.ScrollToVerticalOffset(_panV - d.Y);
        e.Handled = true;
    }

    private void OnPanUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning) return;
        _panning = false;
        Scroller.ReleaseMouseCapture();
        SetHand(_space);
        e.Handled = true;
    }

    private Window? _keysFrom;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_vm == null || !IsVisible || Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox || Keyboard.FocusedElement is TextEditorSurface) return;
        if (Keyboard.FocusedElement is DependencyObject fe && Window.GetWindow(fe) is { } fw && fw != _keysFrom) return;   // a dialog
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool arrow = key is Key.Left or Key.Right or Key.Up or Key.Down;
        // Ctrl+Alt+Shift+P: how long a drawing takes, in a corner (to tell where it feels heavy)
        if (key == Key.P && ctrl && shift && (Keyboard.Modifiers & ModifierKeys.Alt) != 0) { _perf = !_perf; Draw(); e.Handled = true; return; }
        if (key == Key.Escape && CancelFrameOp()) { e.Handled = true; return; }
        // artboards in hand (the Artboard tool, or one taken by its name): arrows, Delete, Ctrl+A / C / V, Esc
        if (Keyboard.FocusedElement is not TextBox && FrameKey(key, (Keyboard.Modifiers & ModifierKeys.Control) != 0, (Keyboard.Modifiers & ModifierKeys.Shift) != 0)) { e.Handled = true; return; }
        // Shift (or Alt) pressed while drawing: the stroke turns straight at once, without waiting for the mouse
        if (_stroking && key is Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt) { RestraightenAfterKey(); e.Handled = key is Key.LeftAlt or Key.RightAlt; return; }
        // a shape being dragged: ↑ ↓ more or fewer sides / points (larger / smaller corners), ← → square / round corners
        if (_shapeFrom != null)
        {
            if (arrow)
            {
                _vm.ShapeKey(_shapeKind, key is Key.Up or Key.Right ? 1 : -1, key is Key.Left or Key.Right);
                DrawLive();
                e.Handled = true;
                return;
            }
            Dispatcher.BeginInvoke(DrawLive, System.Windows.Threading.DispatcherPriority.Input);   // Shift / Alt change it at once
        }
        if (!arrow) FinishNudge();
        // Ctrl+; guides shown / hidden · Ctrl+Alt+; locked (with Alt the key comes as a "system" key)
        if (ctrl && (e.Key == Key.Oem1 || e.Key == Key.System && e.SystemKey == Key.Oem1))
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) _vm.GuidesLocked = !_vm.GuidesLocked; else _vm.ShowGuides = !_vm.ShowGuides;
            e.Handled = true;
            return;
        }
        // the keys of the tools (V, P, B, Shift+~, C, K, M, L … — Settings ▸ Keyboard shortcuts)
        if (!ctrl && Settings is { } st && ToolKeys.Gesture(key, Keyboard.Modifiers) is { } g && ToolKeys.ToolFor(st, g) is { } tool)
        {
            UseTool(tool);
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.T when !ctrl && !shift: _vm.UseType(null); UpdateTypeIcon(); break;
            case Key.T when shift && !ctrl: _vm.UseType("touch"); break;
            case Key.B when ctrl && shift: MainViewModel.Current?.ViewToggleTransformCommand.Execute(null); break;
            case Key.R when ctrl: _vm.ShowRulers = !_vm.ShowRulers; Dispatcher.BeginInvoke(DrawRulers, System.Windows.Threading.DispatcherPriority.Loaded); break;
            case Key.F2 when _vm.IsBrushTool: _vm.RenameBrushCommand.Execute(null); break;
            case Key.System when e.SystemKey is Key.LeftAlt or Key.RightAlt:   // Alt alone: no menu focus (the double arrow shows)
                if (_vm.IsSelectMode && _mouse is { } am) UpdateSelectCursor(am);
                break;
            case Key.Space:
                if (!_space) { _space = true; SetHand(true); }
                break;
            // like Illustrator: Select All, Copy, Cut, Paste (in the middle, in place, in front, behind)
            case Key.A when ctrl && shift: _vm.ClearSelection(); break;
            case Key.A when ctrl: _vm.SelectAll(); break;
            case Key.C when ctrl: _vm.CopySelection(); break;
            case Key.X when ctrl: _vm.CutSelection(); break;
            case Key.V when ctrl && shift: _vm.PasteAny("inplace", null); break;
            case Key.V when ctrl: _vm.PasteAny("center", ViewCenter()); break;
            // Object ▸ Arrange: Shift+Ctrl+] to the front, Ctrl+] a step forward, Ctrl+[ a step backward, Shift+Ctrl+[ to the back
            case Key.OemCloseBrackets when ctrl: _vm.Arrange(shift ? "front" : "forward"); break;
            case Key.OemOpenBrackets when ctrl: _vm.Arrange(shift ? "back" : "backward"); break;
            case Key.F when ctrl: _vm.Paste("front", null); break;
            case Key.B when ctrl: _vm.Paste("back", null); break;
            // Design Mode: Shift+X swaps the fill and stroke colours; X alone (let go without the wheel) brings the other square in front
            case Key.X when shift: _vm.SwapColors(); break;
            case Key.X: if (!_xDown) _xWheel = false; _xDown = true; break;
            case Key.D when !ctrl: _vm.DefaultColors(); break;
            case Key.Oem2 or Key.Divide when !ctrl: _vm.NoneColor(); break;
            case Key.Left or Key.Right or Key.Up or Key.Down when _vm.IsSelectMode && _vm.HasSelection:
            {
                // the step of Settings (Shift: ten times); a run of presses is drawn smoothly and undone at once
                double step = _vm.NudgeStep * (shift ? 10 : 1);
                QueueNudge(new Vector(e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0, e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0));
                break;
            }
            case Key.Enter when _vm.CurvDraft.Count > 0: _vm.FinishCurvDraft(); break;
            case Key.Enter: _vm.CloseShape(); break;
            case Key.Back or Key.Delete when _vm.IsSelectMode && _vm.SelectedGuide is { } sg: _vm.RemoveGuide(sg); break;
            case Key.Back when _vm.IsSelectMode: _vm.DeleteSelection(); break;
            case Key.Back when _vm.IsCurvatureMode && _vm.CurvPoint >= 0: _vm.DeleteCurvPoint(); break;
            case Key.Back: _vm.BackspacePoint(); break;
            case Key.Escape when _letterPopup is { IsOpen: true }: _letterPopup.IsOpen = false; break;
            case Key.Escape when _shapePopup is { IsOpen: true }: _shapePopup.IsOpen = false; break;
            case Key.Escape when _vm.CurvDraft.Count > 0: _vm.FinishCurvDraft(); break;
            case Key.Escape when _vm.IsSelectMode || _vm.IsCurvatureMode: _vm.ClearSelection(); break;
            case Key.Escape: _vm.CancelDrawing(); break;
            case Key.Tab when ctrl: _vm.CycleTab((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); break;
            case Key.W when ctrl: _vm.CloseTab(null); break;
            case Key.Tab when _vm.IsKnowledge: _vm.SkipStep(); break;
            case Key.Delete when shift && _vm.IsKnowledge: _vm.DeleteDesignCommand.Execute(null); break;
            case Key.Delete:
                if (!(_vm.IsSelectMode ? _vm.DeleteSelection() : _vm.IsCurvatureMode && _vm.CurvPoint >= 0 ? _vm.DeleteCurvPoint() : _vm.DeleteSelectedStroke())) return;
                break;
            case Key.G when ctrl && (Keyboard.Modifiers & ModifierKeys.Shift) != 0: _vm.UngroupSelection(); break;
            // over the Brushes list, Ctrl+G groups the brushes picked (Ctrl + right click); elsewhere the drawings picked
            case Key.G when ctrl && BrushListBox.IsMouseOver: _vm.GroupBrushes(null); break;
            case Key.G when ctrl: _vm.GroupSelection(); break;
            case Key.Z when ctrl && (Keyboard.Modifiers & ModifierKeys.Shift) != 0: _vm.RedoStep(); break;
            case Key.Z when ctrl: _vm.UndoStep(); break;
            case Key.Y when ctrl: _vm.RedoStep(); break;
            case Key.OemOpenBrackets: _vm.BrushSize = Math.Max(2, _vm.BrushSize - (_vm.BrushSize > 20 ? 4 : 1)); break;
            case Key.OemCloseBrackets: _vm.BrushSize = _vm.BrushSize + (_vm.BrushSize >= 20 ? 4 : 1); break;
            case Key.OemPlus or Key.Add when ctrl: ZoomAt(_zoom * 1.25, MouseInView()); break;
            case Key.OemMinus or Key.Subtract when ctrl: ZoomAt(_zoom / 1.25, MouseInView()); break;
            case Key.D0 or Key.NumPad0 when ctrl: Fit(); break;
            case Key.S when ctrl: _vm.SaveInPlace(); break;
            // the keys of segmentation are Knowledge Studio's only (Design Mode has no letters)
            case Key.S when !ctrl && _vm.IsKnowledge: _vm.Save(); break;
            case Key.D1 or Key.NumPad1 when _vm.IsKnowledge: _vm.SetToolByKey(1); break;
            case Key.D2 or Key.NumPad2 when _vm.IsKnowledge: _vm.SetToolByKey(2); break;
            case Key.D3 or Key.NumPad3 when _vm.IsKnowledge: _vm.SetToolByKey(3); break;
            case Key.D4 or Key.NumPad4 when _vm.IsKnowledge: _vm.SetToolByKey(4); break;
            case Key.D5 or Key.NumPad5 when _vm.IsKnowledge: _vm.SetToolByKey(5); break;
            case Key.D6 or Key.NumPad6: _vm.SetToolByKey(6); break;
            case Key.D7 or Key.NumPad7 when _vm.IsKnowledge: _vm.SetToolByKey(7); break;
            case Key.D8 or Key.NumPad8 when _vm.IsKnowledge: _vm.SetToolByKey(8); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>A tool started by its key.</summary>
    private void UseTool(string id)
    {
        if (_vm == null) return;
        switch (id)
        {
            case "select": _vm.UseSelect(); break;
            case "pen": _vm.UsePenCommand.Execute(null); break;
            case "brush": _vm.UseBrushCommand.Execute(null); break;
            case "curvature": _vm.UseCurvature(); break;
            case "scissors": _vm.UseScissors(); break;
            case "knife": _vm.UseKnife(); break;
            case "artboard": _vm.UseArtboard(); break;
            case "eyedropper": if (_vm.IsDesign) _vm.UseEyedropper(); break;
            default: _vm.UseShape(id); break;
        }
    }

    /// <summary>The middle of the view, in picture pixels (where Ctrl+V pastes).</summary>
    private Point ViewCenter() => Scroller.TranslatePoint(new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2), Overlay);

    // ---- the arrow keys: the presses of a run are added up and drawn once a frame; the run ends a moment after the last press
    private Vector _pendingNudge;
    private bool _nudgeQueued;
    private System.Windows.Threading.DispatcherTimer? _nudgeTimer;

    private void QueueNudge(Vector v)
    {
        _pendingNudge += v;
        if (!_nudgeQueued)
        {
            _nudgeQueued = true;
            Dispatcher.BeginInvoke(() =>
            {
                _nudgeQueued = false;
                var d = _pendingNudge;
                _pendingNudge = new Vector();
                if (d.LengthSquared > 0) _vm?.NudgeBy(d.X, d.Y);
            }, System.Windows.Threading.DispatcherPriority.Render);
        }
        _nudgeTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(650), System.Windows.Threading.DispatcherPriority.Background, (_, _) => FinishNudge(), Dispatcher);
        _nudgeTimer.Stop();
        _nudgeTimer.Start();
    }

    private void FinishNudge()
    {
        _nudgeTimer?.Stop();
        if (_pendingNudge.LengthSquared > 0 && _vm != null) { var d = _pendingNudge; _pendingNudge = new Vector(); _vm.NudgeBy(d.X, d.Y); }
        _vm?.EndNudge();
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl) _vm?.EndCtrlBrush();
        if (_stroking && (e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt) RestraightenAfterKey();
        if (_shapeFrom != null) Dispatcher.BeginInvoke(DrawLive, System.Windows.Threading.DispatcherPriority.Input);
        if ((e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftAlt or Key.RightAlt && _vm?.IsSelectMode == true && _mouse is { } am) UpdateSelectCursor(am);
        if (e.Key == Key.X)
        {
            if (_xDown && !_xWheel && _vm != null && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) _vm.SwapActive();
            _xDown = false;
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Space) return;
        _space = false;
        if (!_panning) SetHand(false);
        e.Handled = true;
    }

    // ------------------------------------------------------------------ painting
    /// <summary>The whole picture: the regions and strokes (only when they change), then what follows the mouse.</summary>
    private void Draw()
    {
        _drawPending = false;
        ForgetSeen();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        DrawScene();
        DrawLive();
        ShowPerf(sw.Elapsed.TotalMilliseconds);
        PerfLog.Took("draw", sw.Elapsed.TotalMilliseconds);
    }

    // ---- speed: the picture is drawn once for everything that changed in one go (not once per change)
    private bool _drawPending;

    /// <summary>Something changed: drawn once, just before the screen is shown again (many changes in one go: one drawing).</summary>
    private void RequestDraw()
    {
        if (_drawPending) return;
        _drawPending = true;
        Dispatcher.BeginInvoke(() => { if (_drawPending) Draw(); }, System.Windows.Threading.DispatcherPriority.Render);
    }

    /// <summary>What each drawing put on the overlay (floating drawings are moved, not drawn again).</summary>
    private readonly Dictionary<Segment, List<UIElement>> _drawn = new(ReferenceEqualityComparer.Instance);
    private readonly MatrixTransform _float = new();

    private void Track(Segment s, UIElement el)
    {
        if (!_drawn.TryGetValue(s, out var list)) _drawn[s] = list = [];
        list.Add(el);
        if (_vm?.FloatingSet is { } fs && fs.Contains(s)) el.RenderTransform = _float;
    }

    /// <summary>The floating drawings moved: their shapes on the overlay go through the matrix (nothing drawn again).</summary>
    private void OnFloated()
    {
        if (_vm?.FloatingSet is not { } fs) return;
        _float.Matrix = _vm.FloatMatrix;
        foreach (var s in fs)
            if (_drawn.TryGetValue(s, out var list))
                foreach (var el in list) if (!ReferenceEquals(el.RenderTransform, _float)) el.RenderTransform = _float;
        DrawLive();
        if (_vm.Pictures.Count > 0) UpdateReference();
    }

    // ---- Ctrl+Alt+Shift+P: how long a drawing takes (ms) and how many shapes, in a corner
    private bool _perf;
    private TextBlock? _perfText;

    private void ShowPerf(double ms)
    {
        if (!_perf) { if (_perfText != null) _perfText.Visibility = Visibility.Collapsed; return; }
        if (_perfText == null)
        {
            _perfText = new TextBlock
            {
                Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), Padding = new Thickness(8, 4, 8, 4), FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 24), IsHitTestVisible = false,
                FlowDirection = FlowDirection.LeftToRight,
            };
            if (Scroller.Parent is Panel host) host.Children.Add(_perfText);
        }
        _perfText.Visibility = Visibility.Visible;
        _perfText.Text = $"{ms:0.0} ms · {Overlay.Children.Count} shapes · {_vm?.Ann.Segments.Count ?? 0} drawings · zoom {_zoom * 100:0}%";
    }

    private static Color Accent => ThemeService.AccentColor;

    private void DrawScene()
    {
        _drawPending = false;
        Overlay.Children.Clear();
        _drawn.Clear();
        if (_vm?.FloatingSet == null) _float.Matrix = Matrix.Identity;
        if (_vm?.Image is not { } img) { Live.Children.Clear(); return; }
        Overlay.Width = Live.Width = img.PixelWidth;
        Overlay.Height = Live.Height = img.PixelHeight;
        // the whole pasteboard takes the mouse (what lies outside the page is picked and moved like the rest)
        if (_world > 0)
        {
            var catcher = new Shapes.Rectangle { Width = _world, Height = _world, Fill = Brushes.Transparent };
            Canvas.SetLeft(catcher, -_origin.X);
            Canvas.SetTop(catcher, -_origin.Y);
            Overlay.Children.Add(catcher);
        }
        double px = 1 / _zoom;   // one screen pixel in picture units
        if (!_space && !_panning) Overlay.Cursor = ModeCursor();

        _vm.SyncLayerSelection();
        foreach (var s in _vm.DrawOrder().Where(x => !_vm.IsHidden(x) && x.TextObj == null))
        {
            var c = _vm.ColorOf(s);
            bool on = s.Kind != "exclude" && s.Chip == _vm.Active;
            var poly = new Shapes.Polygon
            {
                Points = new PointCollection(s.Points.Select(p => new Point(p[0], p[1]))),
                Fill = new SolidColorBrush(Color.FromArgb((byte)(s.Kind == "exclude" ? 46 : on ? 72 : 40), c.R, c.G, c.B)),
                Stroke = new SolidColorBrush(c),
                StrokeThickness = (on ? 2.4 : 1.6) * px,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false,
            };
            if (s.Kind == "dots") poly.StrokeDashArray = new DoubleCollection { 4, 3 };
            if (s.Opacity is { } so) poly.Opacity = Math.Clamp(so, 0, 1);
            Overlay.Children.Add(poly);
            Track(s, poly);
            if (s.Kind == "letter")
            {
                if (s.Entry is { } en) Dot(en[0], en[1], 7 * px, AnnotateViewModel.EntryColor, px);
                if (s.Exit is { } ex) Dot(ex[0], ex[1], 7 * px, AnnotateViewModel.ExitColor, px);
            }
        }

        // brush strokes: the letter traced with the calligraphic nib, in its colour
        foreach (var s in _vm.DrawOrder().Where(x => (x.Stroke is { Count: > 0 } && x.Brush != null || x.TextObj != null) && !_vm.IsHidden(x)))
        {
            if (s.TextObj is { } txt)
            {
                // a text (the one being written is shown by its editor)
                // each run in its own fill (a letter, a word or a haraka coloured apart); the text's stroke round all of it
                foreach (var (pg, pf) in TextLayout.PiecesOf(txt))
                {
                    var tp = new Shapes.Path { Data = pg, IsHitTestVisible = false, Opacity = Math.Clamp(s.Opacity ?? 1, 0, 1), StrokeLineJoin = PenLineJoin.Round };
                    var fillColor = pf == null ? _vm.FillOf(s) : AnnotateViewModel.ParseHex(pf);
                    if (fillColor is { } tf) tp.Fill = new SolidColorBrush(tf);
                    if (_vm.StrokeOf(s) is { } ts) { tp.Stroke = new SolidColorBrush(ts); tp.StrokeThickness = _vm.StrokePxOf(s); }
                    Overlay.Children.Add(tp);
                    Track(s, tp);
                }
                // the box of area type being written or picked (thin, like Illustrator's)
                if (txt.Mode == "area" && (_vm.EditingText == s || _vm.Selection.Contains(s)))
                {
                    var bx = TextLayout.LocalBox(txt);
                    var frame = new Shapes.Rectangle
                    {
                        Width = bx.Width, Height = bx.Height, Stroke = new SolidColorBrush(Color.FromRgb(0x2E, 0x8B, 0xFF)), StrokeThickness = 1 / _zoom, IsHitTestVisible = false,
                        RenderTransform = new MatrixTransform(TextLayout.PlacementOf(txt, bx)),
                    };
                    Overlay.Children.Add(frame);
                }
                continue;
            }
            if (_vm.HasOwnColors(s))
            {
                // Design Mode (and a shape coloured in Knowledge Studio): the drawing's own fill and stroke
                double fade = Math.Clamp(s.Brush!.Opacity, 0.05, 1) * Math.Clamp(s.Opacity ?? 1, 0, 1);
                var path = new Shapes.Path { Data = StrokeGeometry.ForSegment(s), IsHitTestVisible = false, Opacity = fade, StrokeLineJoin = PenLineJoin.Round };
                if (_vm.FillOf(s) is { } fc) path.Fill = new SolidColorBrush(fc);
                if (_vm.StrokeOf(s) is { } sc) { path.Stroke = new SolidColorBrush(sc); path.StrokeThickness = _vm.StrokePxOf(s); }
                Overlay.Children.Add(path);
                Track(s, path);
                continue;
            }
            var c = _vm.ColorOf(s);
            var ink = new Shapes.Path
            {
                Data = StrokeGeometry.ForSegment(s),
                Fill = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(s.Brush!.Opacity, 0.05, 1) * Math.Clamp(s.Opacity ?? 1, 0, 1)), c.R, c.G, c.B)),
                IsHitTestVisible = false,
            };
            Overlay.Children.Add(ink);
            Track(s, ink);
        }
        var accent = ThemeService.AccentColor;
        var ab = new SolidColorBrush(accent);
        // the stroke picked for editing (Ctrl + click, or the Curvature tool): its path and points in the colour of its layer,
        // like Illustrator (the ink keeps its own colour, so the path shows on it); the point in hand filled
        if (_vm.SelectedStroke is { } sel)
        {
            var layerC = _vm.LayerColorOf(sel);
            var lb = new SolidColorBrush(layerC);
            if (sel.Fit is { Count: > 0 } fit)
            {
                Overlay.Children.Add(new Shapes.Path { Data = Spine(fit, sel.Filled), Stroke = lb, StrokeThickness = 1 * px, IsHitTestVisible = false });
                bool curv = _vm.IsCurvatureMode;
                int last = sel.Filled ? fit.Count - 1 : fit.Count;   // a closed shape: its last point is its first
                for (int k = 0; k <= last; k++)
                {
                    var a = AnnotateViewModel.AnchorOf(fit, k);
                    bool inHand = curv && k == _vm.CurvPoint;
                    var fill = inHand ? layerC : Colors.White;
                    var edge = inHand ? Colors.White : layerC;
                    if (!curv)
                    {
                        if (k < fit.Count) Handle(a, new Point(fit[k][2], fit[k][3]));
                        if (k > 0) Handle(a, new Point(fit[k - 1][4], fit[k - 1][5]));
                        Square(a.X, a.Y, 3 * px, Colors.White, layerC, px);
                    }
                    else if (AnnotateViewModel.IsCorner(fit, k)) Square(a.X, a.Y, (inHand ? 3.6 : 3) * px, fill, edge, px);
                    else Dot(a.X, a.Y, (inHand ? 4.2 : 3.6) * px, fill, px * 0.7, edge);
                }
                if (curv) TaperHandles(sel, px);
                void Handle(Point a, Point h)
                {
                    if ((h - a).Length < 0.5 * px) return;
                    Overlay.Children.Add(new Shapes.Line { X1 = a.X, Y1 = a.Y, X2 = h.X, Y2 = h.Y, Stroke = lb, StrokeThickness = 1 * px, IsHitTestVisible = false });
                    Dot(h.X, h.Y, 2.6 * px, layerC, px * 0.6, layerC);
                }
            }
            else Overlay.Children.Add(new Shapes.Path { Data = StrokeGeometry.ForSegment(sel), Stroke = lb, StrokeThickness = 1 * px, IsHitTestVisible = false });
        }
        // guides (cyan, like Illustrator), longer than the picture
        if (_vm.ShowGuides)
        {
            var gb = new SolidColorBrush(Color.FromRgb(0x29, 0xB6, 0xF6));
            var gs = new SolidColorBrush(accent);
            double w = img.PixelWidth, h = img.PixelHeight;
            for (int i = 0; i < _vm.GuidesH.Count; i++)
            {
                bool gsel = _vm.SelectedGuide is { Dir: 'h' } sg && sg.Index == i;
                Overlay.Children.Add(new Shapes.Line { X1 = -w, X2 = 2 * w, Y1 = _vm.GuidesH[i], Y2 = _vm.GuidesH[i], Stroke = gsel ? gs : gb, StrokeThickness = (gsel ? 1.6 : 1) * px, IsHitTestVisible = false });
            }
            for (int i = 0; i < _vm.GuidesV.Count; i++)
            {
                bool gsel = _vm.SelectedGuide is { Dir: 'v' } sg && sg.Index == i;
                Overlay.Children.Add(new Shapes.Line { Y1 = -h, Y2 = 2 * h, X1 = _vm.GuidesV[i], X2 = _vm.GuidesV[i], Stroke = gsel ? gs : gb, StrokeThickness = (gsel ? 1.6 : 1) * px, IsHitTestVisible = false });
            }
        }
        // Scissors / Knife: the picked strokes show their path and anchors (where a cut keeps the curves as they are)
        if ((_vm.IsScissorsMode || _vm.IsKnifeMode) && _vm.CutTargets.Count > 0)
            foreach (var cs in _vm.CutTargets)
            {
                if (cs.Fit is not { Count: > 0 } cf || !_vm.Ann.Segments.Contains(cs)) continue;
                Overlay.Children.Add(new Shapes.Path { Data = Spine(cf), Stroke = ab, StrokeThickness = 1 * px, IsHitTestVisible = false });
                for (int k = 0; k <= cf.Count; k++)
                {
                    var a = AnnotateViewModel.AnchorOf(cf, k);
                    Square(a.X, a.Y, 3.5 * px, Colors.White, accent, px);
                }
            }
        // the last cut (Scissors / Knife): a small mark
        if (_vm.LastCut is { } lc)
        {
            double r = 5 * px;
            Overlay.Children.Add(new Shapes.Line { X1 = lc.X - r, Y1 = lc.Y - r, X2 = lc.X + r, Y2 = lc.Y + r, Stroke = ab, StrokeThickness = 2 * px, IsHitTestVisible = false });
            Overlay.Children.Add(new Shapes.Line { X1 = lc.X - r, Y1 = lc.Y + r, X2 = lc.X + r, Y2 = lc.Y - r, Stroke = ab, StrokeThickness = 2 * px, IsHitTestVisible = false });
        }
        // the Selection tool: each picked drawing outlined, and one box with its eight handles
        if (_vm.IsSelectMode && _vm.HasSelection)
        {
            foreach (var s in _vm.Selection)
            {
                var outline = new Shapes.Path { Data = AnnotateViewModel.ShapeOf(s), Stroke = ab, StrokeThickness = 1.2 * px, IsHitTestVisible = false };
                Overlay.Children.Add(outline);
                Track(s, outline);
            }
            var b = _vm.SelectionBounds();
            // while floating, the box follows on the live layer
            if (!b.IsEmpty && _vm.ShowTransform && _vm.FloatingSet == null)
            {
                var box = new Shapes.Rectangle { Width = b.Width, Height = b.Height, Stroke = ab, StrokeThickness = 1 * px, IsHitTestVisible = false };
                Canvas.SetLeft(box, b.X); Canvas.SetTop(box, b.Y);
                Overlay.Children.Add(box);
                foreach (var hx in new[] { 0, 0.5, 1 })
                    foreach (var hy in new[] { 0, 0.5, 1 })
                        if (!(hx == 0.5 && hy == 0.5)) Square(b.X + b.Width * hx, b.Y + b.Height * hy, 3.5 * px, Colors.White, accent, px);
            }
        }
        _vm.UpdateOpacityField();
    }

    /// <summary>
    /// The point of the picked stroke with the Curvature tool: the cut curve (violet) and the edge it replaces (dashed), the
    /// diamond where the cut starts, the two handles of the cut, and a blue square at the end of the stroke.
    /// </summary>
    private void TaperHandles(Segment sel, double px)
    {
        if (_vm?.TaperHandlesOf(sel) is not { } h) return;
        var violet = Color.FromRgb(0x7F, 0x77, 0xDD);
        var deep = Color.FromRgb(0x53, 0x4A, 0xB7);
        if (h.Shape is { } sh)
        {
            var removed = new Shapes.Polyline { Stroke = new SolidColorBrush(Color.FromArgb(150, violet.R, violet.G, violet.B)), StrokeThickness = 1 * px, StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false };
            foreach (var q in sh.Removed) removed.Points.Add(new Point(q.X, q.Y));
            Overlay.Children.Add(removed);
            var cut = new Shapes.Polyline { Stroke = new SolidColorBrush(violet), StrokeThickness = 2 * px, IsHitTestVisible = false };
            foreach (var q in sh.Cut) cut.Points.Add(new Point(q.X, q.Y));
            Overlay.Children.Add(cut);
            if (h.H1 is { } h1) { Overlay.Children.Add(new Shapes.Line { X1 = h.D.X, Y1 = h.D.Y, X2 = h1.X, Y2 = h1.Y, Stroke = new SolidColorBrush(deep), StrokeThickness = 1 * px, IsHitTestVisible = false }); Dot(h1.X, h1.Y, 4.5 * px, Colors.White, px * 0.75, deep); }
            if (h.H2 is { } h2 && h.P is { } pp) { Overlay.Children.Add(new Shapes.Line { X1 = pp.X, Y1 = pp.Y, X2 = h2.X, Y2 = h2.Y, Stroke = new SolidColorBrush(deep), StrokeThickness = 1 * px, IsHitTestVisible = false }); Dot(h2.X, h2.Y, 4.5 * px, Colors.White, px * 0.75, deep); }
        }
        // the end of the stroke: drag it, the stroke follows smoothly
        Square(h.T.X, h.T.Y, 4.5 * px, Color.FromRgb(0x37, 0x8A, 0xDD), Colors.White, px);
        // where the cut starts: a diamond
        double r = 6.5 * px;
        var diamond = new Shapes.Polygon
        {
            Points = new PointCollection { new(h.D.X, h.D.Y - r), new(h.D.X + r, h.D.Y), new(h.D.X, h.D.Y + r), new(h.D.X - r, h.D.Y) },
            Fill = Brushes.White, Stroke = new SolidColorBrush(deep), StrokeThickness = 1.5 * px, IsHitTestVisible = false,
        };
        Overlay.Children.Add(diamond);
    }

    private static PathGeometry Spine(List<double[]> fit, bool closed = false)
    {
        var g = new PathGeometry();
        var fig = new PathFigure { StartPoint = new Point(fit[0][0], fit[0][1]), IsClosed = closed, IsFilled = false };
        foreach (var c0 in fit) fig.Segments.Add(new BezierSegment(new Point(c0[2], c0[3]), new Point(c0[4], c0[5]), new Point(c0[6], c0[7]), true));
        g.Figures.Add(fig);
        return g;
    }

    /// <summary>What follows the mouse, drawn alone on its own layer (cheap at every move).</summary>
    private void DrawLive()
    {
        if (_vm?.ShowRulers == true) DrawRulers();
        Live.Children.Clear();
        _livePath = null;
        _sweep = null;
        if (_vm?.Image == null) return;
        DrawTypeBox();
        // drawings floating (moved, scaled, turned): their box goes with them
        if (_vm.FloatingSet != null && _vm.IsSelectMode && _vm.SelectionBounds() is { IsEmpty: false } fb)
        {
            var fbox = new Shapes.Rectangle { Width = fb.Width, Height = fb.Height, Stroke = new SolidColorBrush(Accent), StrokeThickness = 1 / _zoom, IsHitTestVisible = false };
            Canvas.SetLeft(fbox, fb.X); Canvas.SetTop(fbox, fb.Y);
            Live.Children.Add(fbox);
        }
        // a brush dragged over strokes: they show in the accent (they will take it)
        foreach (var t in _brushDropTargets)
            Live.Children.Add(new Shapes.Path
            {
                Data = StrokeGeometry.ForSegment(t), Stroke = new SolidColorBrush(ThemeService.AccentColor), StrokeThickness = 2.5 / _zoom,
                Fill = new SolidColorBrush(Color.FromArgb(40, ThemeService.AccentColor.R, ThemeService.AccentColor.G, ThemeService.AccentColor.B)), IsHitTestVisible = false,
            });
        if (_fileDrag)
        {
            // files dragged over the artboard: a frame in the accent says they will be taken
            Live.Children.Add(new Shapes.Rectangle
            {
                Width = _vm.Image.PixelWidth, Height = _vm.Image.PixelHeight, Stroke = new SolidColorBrush(ThemeService.AccentColor),
                StrokeThickness = 3 / _zoom, IsHitTestVisible = false,
            });
        }
        double px = 1 / _zoom;
        var target = Live.Children;

        // the stroke being drawn: exactly where the hand goes; new points are added to it as they come (OnLiveStroke)
        if (_vm.CurrentStroke.Count > 0)
        {
            var c = _vm.BrushColor;
            _sweep = new StrokeGeometry.NibSweep(_vm.Tip);
            Geometry data;
            if (_vm.LiveTapered) data = _vm.LiveTaperGeometry();
            else { foreach (var q in _vm.CurrentStroke) _sweep.Add(q); data = _sweep.Group; }
            _livePath = new Shapes.Path
            {
                Data = data,
                Fill = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(_vm.Tip.Opacity, 0.05, 1)), c.R, c.G, c.B)),
                IsHitTestVisible = false,
            };
            target.Add(_livePath);
        }
        if (_vm.IsDrawBrush && _mouse is { } nib && !_stroking && !_space && !_vm.AdjustReference)
        {
            // the nib under the mouse: its size, angle and roundness before drawing
            var c = _vm.BrushColor;
            target.Add(new Shapes.Path
            {
                Data = StrokeGeometry.Build([[nib.X, nib.Y, 0]], _vm.Tip),
                Stroke = new SolidColorBrush(c), StrokeThickness = 1.2 * px,
                Fill = new SolidColorBrush(Color.FromArgb(60, c.R, c.G, c.B)),
                IsHitTestVisible = false,
            });
        }

        // Curvature: the new stroke so far, bending to the mouse
        if (_vm.IsCurvatureMode && _vm.CurvDraft.Count > 0)
        {
            var pts = _vm.CurvDraft.ToList();
            if (_mouse is { } mm && !_vm.IsOnFirstCurvPoint(mm, 8 * px)) pts.Add((mm, false));
            var fit = AnnotateViewModel.CurvFit(pts);
            var c = _vm.BrushColor;
            var lc = _vm.CurrentLayerColor;
            if (fit.Count > 0)
            {
                target.Add(new Shapes.Path
                {
                    Data = StrokeGeometry.Build(StrokeGeometry.SampleFit(fit), _vm.Tip),
                    Fill = new SolidColorBrush(Color.FromArgb(150, c.R, c.G, c.B)), IsHitTestVisible = false,
                });
                target.Add(new Shapes.Path { Data = Spine(fit), Stroke = new SolidColorBrush(lc), StrokeThickness = 1 * px, IsHitTestVisible = false });
            }
            for (int i = 0; i < _vm.CurvDraft.Count; i++)
            {
                var (pt, corner) = _vm.CurvDraft[i];
                if (corner) Square(pt.X, pt.Y, 3 * px, Colors.White, lc, px, target);
                else Dot(pt.X, pt.Y, 3.6 * px, i == 0 ? lc : Colors.White, px * 0.7, i == 0 ? Colors.White : lc, target);
            }
        }

        // a shape being dragged (Shape tools): filled like what it will be, its path in the layer's colour
        if (_shapeFrom is { } sf && _shapeTo is { } st)
        {
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            var fit = _vm.ShapeFit(_shapeKind, sf, st, shift, alt, _shapeOuter);
            if (fit.Count > 1)
            {
                var g = StrokeGeometry.ClosedShape(fit);
                bool region = _vm.IsPenTool && _vm.Tool is "letter" or "dots" or "exclude";
                var c = region ? (_vm.Tool == "exclude" ? AnnotateViewModel.ExcludeColor : AnnotateViewModel.ChipColor(_vm.Active)) : _vm.BrushColor;
                target.Add(new Shapes.Path { Data = g, Fill = new SolidColorBrush(Color.FromArgb(region ? (byte)60 : (byte)150, c.R, c.G, c.B)), IsHitTestVisible = false });
                target.Add(new Shapes.Path { Data = g, Stroke = new SolidColorBrush(_vm.CurrentLayerColor), StrokeThickness = 1 * px, IsHitTestVisible = false });
            }
        }

        // a guide being pulled out of a ruler
        if (_guideNew is { } gn)
        {
            double w = Live.Width, h = Live.Height;
            target.Add(gn == 'h'
                ? new Shapes.Line { X1 = -w, X2 = 2 * w, Y1 = _guideNewPos, Y2 = _guideNewPos, Stroke = new SolidColorBrush(Color.FromRgb(0x29, 0xB6, 0xF6)), StrokeThickness = px, IsHitTestVisible = false }
                : new Shapes.Line { Y1 = -h, Y2 = 2 * h, X1 = _guideNewPos, X2 = _guideNewPos, Stroke = new SolidColorBrush(Color.FromRgb(0x29, 0xB6, 0xF6)), StrokeThickness = px, IsHitTestVisible = false });
        }
        // Scissors: where a click would cut — the anchor near the mouse lit, or a mark on the path
        if (_vm.IsScissorsMode && _mouse is { } sm && !_space && _vm.CutPreview(sm, 6 * px, 8 * px) is { } cp)
        {
            if (cp.OnAnchor) Square(cp.At.X, cp.At.Y, 4.5 * px, Accent, Colors.White, px, target);
            else
            {
                double r = 5 * px;
                var mark = new SolidColorBrush(Accent);
                target.Add(new Shapes.Line { X1 = cp.At.X - r, Y1 = cp.At.Y - r, X2 = cp.At.X + r, Y2 = cp.At.Y + r, Stroke = mark, StrokeThickness = 1.5 * px, IsHitTestVisible = false });
                target.Add(new Shapes.Line { X1 = cp.At.X - r, Y1 = cp.At.Y + r, X2 = cp.At.X + r, Y2 = cp.At.Y - r, Stroke = mark, StrokeThickness = 1.5 * px, IsHitTestVisible = false });
            }
        }
        // Knife: the line being drawn
        if (_knife is { Count: > 1 } kl)
        {
            var pl = new Shapes.Polyline { Stroke = new SolidColorBrush(Accent), StrokeThickness = 1.5 * px, StrokeDashArray = new DoubleCollection { 3, 2 }, IsHitTestVisible = false };
            foreach (var q in kl) pl.Points.Add(q);
            target.Add(pl);
        }
        // Selection tool: the marquee, and the turning arrow outside a corner
        if (_vm.IsSelectMode && _tMode == "marquee" && _tMoved && _mouse is { } mq)
        {
            var r = new Rect(_tFrom, mq);
            var box = new Shapes.Rectangle
            {
                Width = r.Width, Height = r.Height, Stroke = new SolidColorBrush(Accent), StrokeThickness = 1 * px,
                StrokeDashArray = new DoubleCollection { 4, 3 }, Fill = new SolidColorBrush(Color.FromArgb(24, Accent.R, Accent.G, Accent.B)), IsHitTestVisible = false,
            };
            Canvas.SetLeft(box, r.X); Canvas.SetTop(box, r.Y);
            target.Add(box);
        }
        if (_vm.IsSelectMode && _rotateCursor && _mouse is { } rc && _tMode == null)
        {
            var t = new TextBlock { Text = "\u21BB", FontSize = 20 * px, Foreground = Brushes.White, IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 1, Color = Colors.Black } };
            Canvas.SetLeft(t, rc.X - 8 * px); Canvas.SetTop(t, rc.Y - 13 * px);
            target.Add(t);
        }

        if (_vm.Drawing.Count > 0)
        {
            var c = _vm.Tool == "exclude" ? AnnotateViewModel.ExcludeColor : AnnotateViewModel.ChipColor(_vm.Active);
            var brush = new SolidColorBrush(c);
            // the path so far (curves where anchors have handles), then a thin line to the mouse
            var line = AnnotateViewModel.Flatten(_vm.Drawing, closed: false);
            target.Add(new Shapes.Polyline
            {
                Points = new PointCollection(line), Stroke = brush, StrokeThickness = 2 * px,
                StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
            });
            if (_mouse is { } m && _dragNode == null)
                target.Add(new Shapes.Line
                {
                    X1 = _vm.Drawing[^1].A.X, Y1 = _vm.Drawing[^1].A.Y, X2 = m.X, Y2 = m.Y,
                    Stroke = brush, StrokeThickness = 1 * px, StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false,
                });
            for (int i = 0; i < _vm.Drawing.Count; i++)
            {
                var n = _vm.Drawing[i];
                // handles of smooth anchors
                foreach (var h in new[] { n.In, n.Out })
                {
                    if (h is not { } hp) continue;
                    target.Add(new Shapes.Line { X1 = n.A.X, Y1 = n.A.Y, X2 = hp.X, Y2 = hp.Y, Stroke = brush, StrokeThickness = 1 * px, IsHitTestVisible = false });
                    Dot(hp.X, hp.Y, 3 * px, c, px, c, target);
                }
                Square(n.A.X, n.A.Y, (i == 0 ? 5 : 3.5) * px, i == 0 ? Colors.White : c, c, px, target);
            }
        }
        if (_vm.IsDrawPen && _mouse is { } pm && !_space && !_panning && _dragNode == null && !_vm.AdjustReference) PenCursor(pm, px);
        if (_angleFlash != null && DateTime.Now < _angleFlashUntil && _mouse is { } am)
        {
            var label = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 28, 28, 30)), CornerRadius = new CornerRadius(4 * px),
                Padding = new Thickness(6 * px, 2 * px, 6 * px, 2 * px), IsHitTestVisible = false,
                Child = new TextBlock { Text = _angleFlash, Foreground = Brushes.White, FontSize = 12 * px, FontWeight = FontWeights.SemiBold },
            };
            Canvas.SetLeft(label, am.X + 16 * px);
            Canvas.SetTop(label, am.Y + 12 * px);
            target.Add(label);
        }
    }

    /// <summary>The pen tool cursor: the fountain-pen nib of Illustrator, its tip on the mouse.</summary>
    private void PenCursor(Point m, double px)
    {
        if (TryFindResource("PenNibGeometry") is not Geometry nib) return;
        var g = nib.Clone();
        var t = new TransformGroup();
        t.Children.Add(new TranslateTransform(-12, -1.5));          // the tip of the nib on the hot spot
        t.Children.Add(new RotateTransform(-45));                   // pointing up-left, like Illustrator
        t.Children.Add(new ScaleTransform(px * 0.95, px * 0.95));   // about 23 screen pixels at any zoom
        t.Children.Add(new TranslateTransform(m.X, m.Y));
        g.Transform = t;
        Live.Children.Add(new Shapes.Path { Data = g, Fill = Brushes.Black, Stroke = Brushes.White, StrokeThickness = 1.1 * px, IsHitTestVisible = false });
    }

    /// <summary>An anchor: a small square, like Illustrator.</summary>
    private void Square(double x, double y, double r, Color fill, Color stroke, double px, UIElementCollection? into = null)
    {
        var e = new Shapes.Rectangle
        {
            Width = 2 * r, Height = 2 * r, Fill = new SolidColorBrush(fill), Stroke = new SolidColorBrush(stroke),
            StrokeThickness = 1.5 * px, IsHitTestVisible = false,
        };
        Canvas.SetLeft(e, x - r);
        Canvas.SetTop(e, y - r);
        (into ?? Overlay.Children).Add(e);
    }

    private void Dot(double x, double y, double r, Color fill, double px, Color? stroke = null, UIElementCollection? into = null)
    {
        var e = new Shapes.Ellipse
        {
            Width = 2 * r, Height = 2 * r,
            Fill = new SolidColorBrush(fill),
            Stroke = new SolidColorBrush(stroke ?? Colors.White),
            StrokeThickness = 2 * px,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(e, x - r);
        Canvas.SetTop(e, y - r);
        (into ?? Overlay.Children).Add(e);
    }

    // ------------------------------------------------------------------ Layers | Artboards panel
    private void OnPanelTab(object sender, RoutedEventArgs e)
    {
        if (LayersList == null || ArtboardsList == null) return;
        bool layers = LayersTab.IsChecked == true, frames = _vm?.HasFrames == true;
        LayersList.Visibility = LayersBar.Visibility = layers ? Visibility.Visible : Visibility.Collapsed;
        ArtboardsBar.Visibility = layers ? Visibility.Collapsed : Visibility.Visible;
        // Design Mode: the artboards of the document; Knowledge Studio: its handwritten artboards
        FramesList.Visibility = !layers && frames ? Visibility.Visible : Visibility.Collapsed;
        ArtboardsList.Visibility = !layers && !frames ? Visibility.Visible : Visibility.Collapsed;
        if (!layers && !frames) _vm?.RefreshArtboards();
        if (!layers && frames) _vm?.RefreshFrames();
    }

    private Point? _rowDown;
    private LayerRow? _rowDrag;

    private void OnLayerRowDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.DataContext is not LayerRow r) return;
        if (e.ClickCount == 2) { _vm.RenameRow(r); e.Handled = true; return; }
        _vm.ClickRow(r, shift: (Keyboard.Modifiers & ModifierKeys.Shift) != 0, ctrl: (Keyboard.Modifiers & ModifierKeys.Control) != 0);
        _rowDown = e.GetPosition(LayersList);
        _rowDrag = r;
    }

    private void OnLayerRowMove(object sender, MouseEventArgs e)
    {
        if (_rowDown is not { } d || _rowDrag is not { } r || e.LeftButton != MouseButtonState.Pressed) { _rowDown = null; return; }
        if ((e.GetPosition(LayersList) - d).Length < 5) return;
        _rowDown = null;
        try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(LayerRow), r), DragDropEffects.Move); } catch { }
        _rowDrag = null;
        ClearLayerMarks();
        BinGlow.Visibility = Visibility.Collapsed;
    }

    /// <summary>Where a dragged row lands on this one: above / below it, or into it (the middle of a layer's or a group's row).</summary>
    private static string LayerDropPlace(LayerRow from, LayerRow to, FrameworkElement row, DragEventArgs e)
    {
        double y = e.GetPosition(row).Y, h = Math.Max(1, row.ActualHeight);
        if (from.IsLayer) return y < h / 2 ? "above" : "below";
        if (to.IsLayer) return y < h * 0.3 ? "above" : "into";
        if (to.IsGroup && from.Kind != "group") return y < h * 0.25 ? "above" : y > h * 0.75 ? "below" : "into";
        return y < h / 2 ? "above" : "below";
    }

    private void OnLayerRowDragOver(object sender, DragEventArgs e)
    {
        if (_vm == null || sender is not FrameworkElement fe || fe.DataContext is not LayerRow to || e.Data.GetData(typeof(LayerRow)) is not LayerRow from) return;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
        var place = from == to ? "" : LayerDropPlace(from, to, fe, e);
        // a layer above the first layer: shown as the line above it; a layer's row as a target of a drawing: the frame
        foreach (var r in _vm.LayerRows)
        {
            bool on = r == to;
            r.DropAbove = on && place == "above" && !(to.IsLayer && !from.IsLayer);
            r.DropBelow = on && place == "below";
            r.DropInto = on && (place == "into" || place == "above" && to.IsLayer && !from.IsLayer);
        }
        // near the top or the end the list scrolls by itself
        if (FindChild<ScrollViewer>(LayersList) is { } sv)
        {
            double y = e.GetPosition(LayersList).Y;
            if (y < 18) sv.LineUp(); else if (y > LayersList.ActualHeight - 18) sv.LineDown();
        }
    }

    private void OnLayerRowDragLeave(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LayerRow r) { r.DropAbove = r.DropBelow = r.DropInto = false; }
    }

    private void ClearLayerMarks()
    {
        if (_vm == null) return;
        foreach (var r in _vm.LayerRows) { r.DropAbove = r.DropBelow = r.DropInto = false; }
    }

    private void OnLayerRowDrop(object sender, DragEventArgs e)
    {
        if (_vm == null || sender is not FrameworkElement fe || fe.DataContext is not LayerRow to) return;
        ClearLayerMarks();
        if (e.Data.GetData(typeof(LayerRow)) is LayerRow from && from != to)
        {
            var place = LayerDropPlace(from, to, fe, e);
            _vm.MoveRow(from, to, to.IsLayer && !from.IsLayer ? "into" : place);
        }
        e.Handled = true;
    }

    // the bin of the Layers panel: a row dropped on it goes
    private void OnBinDragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent(typeof(LayerRow));
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        BinGlow.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        ClearLayerMarks();
        e.Handled = true;
    }

    private void OnBinDragLeave(object sender, DragEventArgs e) => BinGlow.Visibility = Visibility.Collapsed;

    private void OnBinDrop(object sender, DragEventArgs e)
    {
        BinGlow.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(typeof(LayerRow)) is LayerRow r) _vm?.DeleteRow(r);
        e.Handled = true;
    }

    private void OnLayerRenameMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LayerRow r) _vm?.RenameRow(r);
    }

    private void OnLayerUngroupMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LayerRow r) _vm?.UngroupRow(r);
    }

    private void OnLayerDeleteMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LayerRow r) _vm?.DeleteRow(r);
    }

    private void OnLocateRow(LayerRow row)
    {
        LayersTab.IsChecked = true;
        Dispatcher.BeginInvoke(() => LayersList.ScrollIntoView(row), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>+ of the Artboards panel: Design Mode, a new artboard beside the one in front (Alt: of a size typed in); else a new handwritten artboard.</summary>
    private void OnArtboardsPlus(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        if (!_vm.HasFrames) { _vm.NewArtboardCommand.Execute(null); return; }
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            var cur = _vm.CurrentFrameRect;
            if (_vm.AskName?.Invoke(Loc.T("Artboards.Size"), $"{cur.Width:0} x {cur.Height:0}") is not { } t) return;
            var parts = t.ToLowerInvariant().Replace("×", "x").Replace("px", "").Split('x', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)
                && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h))
                _vm.AddFrameOfSize(Math.Clamp(w, 1, 20000), Math.Clamp(h, 1, 20000), null);
            return;
        }
        _vm.AddFrame("right");
    }

    private Point? _frameRowDown;
    private FrameRow? _frameRowDrag;

    private void OnFrameRowDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.DataContext is not FrameRow r) return;
        if (e.ClickCount == 2) { _vm.RenameFrame(r.Index); e.Handled = true; return; }
        // like files in Windows: Ctrl one more, Shift a run
        var mods = Keyboard.Modifiers;
        _vm.PickFrame(r.Index, (mods & ModifierKeys.Control) != 0, (mods & ModifierKeys.Shift) != 0);
        if ((mods & (ModifierKeys.Control | ModifierKeys.Shift)) != 0) { e.Handled = true; return; }
        var rect = _vm.FrameRects()[r.Index];
        CenterOn(new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        _frameRowDown = e.GetPosition(FramesList);
        _frameRowDrag = r;
    }

    private void OnFrameRowRight(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.DataContext is not FrameRow r) return;
        if (!_vm.IsFramePicked(r.Index)) _vm.PickFrame(r.Index, false, false);
        ShowFrameMenu(r.Index);
        e.Handled = true;
    }

    private void OnFrameRowMove(object sender, MouseEventArgs e)
    {
        if (_frameRowDown is not { } d || _frameRowDrag is not { } r || e.LeftButton != MouseButtonState.Pressed) { _frameRowDown = null; return; }
        if ((e.GetPosition(FramesList) - d).Length < 5) return;
        _frameRowDown = null;
        try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(FrameRow), r), DragDropEffects.Move); } catch { }
        _frameRowDrag = null;
    }

    private void OnFrameRowDrop(object sender, DragEventArgs e)
    {
        if (_vm == null || e.Data.GetData(typeof(FrameRow)) is not FrameRow from || (sender as FrameworkElement)?.DataContext is not FrameRow to) return;
        _vm.MoveFrameInList(from.Index, to.Index);
        e.Handled = true;
    }

    private void OnArtboardRowDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || (sender as FrameworkElement)?.DataContext is not ArtboardRow r) return;
        if (e.ClickCount == 2) { _vm.RenameArtboardCommand.Execute(r); e.Handled = true; return; }
        _vm.OpenArtboardCommand.Execute(r);
    }

    // ------------------------------------------------------------------ Shape tools (Rectangle, Rounded Rectangle, Ellipse, Polygon, Star)
    private Point? _shapeFrom, _shapeTo;
    private Point _shapeLast;
    private string _shapeKind = ShapeBuilder.Rectangle;
    private double? _shapeOuter;
    private System.Windows.Threading.DispatcherTimer? _shapeHold;
    private bool _shapeFlyoutShown;

    /// <summary>The outline of a Shape tool (its icon in the tool bar and in its list).</summary>
    private static Geometry ShapeGlyph(string kind) => kind switch
    {
        ShapeBuilder.Rounded => new RectangleGeometry(new Rect(1, 3, 16, 12), 4, 4),
        ShapeBuilder.Ellipse => new EllipseGeometry(new Point(9, 9), 8, 7),
        ShapeBuilder.Polygon => Geometry.Parse("M9,1 L16,5 L16,13 L9,17 L2,13 L2,5 Z"),
        ShapeBuilder.Star => Geometry.Parse("M9,1 L11.2,6.6 L17,6.9 L12.5,10.6 L14,16.4 L9,13.2 L4,16.4 L5.5,10.6 L1,6.9 L6.8,6.6 Z"),
        _ => new RectangleGeometry(new Rect(1, 3, 16, 12)),
    };

    private void UpdateShapeIcon()
    {
        if (_vm == null) return;
        ShapeIcon.Data = ShapeGlyph(_vm.ShapeTool);
        var key = Settings != null ? ToolKeys.Get(Settings, _vm.ShapeTool) : "";
        var name = Loc.T("ToolName." + _vm.ShapeTool);
        ShapeButton.ToolTip = (key.Length > 0 ? $"{name} ({ToolKeys.Display(key)})" : name) + " — " + Loc.T("Tool.ShapeHold");
    }

    /// <summary>A press on the Shape button: a click picks the tool shown; held, the list of the Shape tools opens (like Illustrator).</summary>
    private void OnShapeDown(object sender, MouseButtonEventArgs e)
    {
        _shapeFlyoutShown = false;
        _shapeHold?.Stop();
        _shapeHold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        _shapeHold.Tick += (_, _) =>
        {
            _shapeHold?.Stop();
            _shapeFlyoutShown = true;
            if (Mouse.Captured is IInputElement c) c.ReleaseMouseCapture();
            ShowShapeFlyout();
        };
        _shapeHold.Start();
    }

    private void OnShapeUp(object sender, MouseButtonEventArgs e)
    {
        _shapeHold?.Stop();
        if (!_shapeFlyoutShown) _vm?.UseShape(null);
    }

    // the mouse resting on the button opens the list (no long press needed); it closes when the mouse leaves both
    private System.Windows.Threading.DispatcherTimer? _shapeHover, _shapeAway;
    private System.Windows.Controls.Primitives.Popup? _shapePopup;

    private void OnShapeEnter(object sender, MouseEventArgs e)
    {
        _shapeAway?.Stop();
        if (_shapePopup is { IsOpen: true }) return;
        _shapeHover?.Stop();
        _shapeHover = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _shapeHover.Tick += (_, _) =>
        {
            _shapeHover?.Stop();
            if (ShapeButton.IsMouseOver && Mouse.LeftButton != MouseButtonState.Pressed) ShowShapeFlyout(hover: true);
        };
        _shapeHover.Start();
    }

    private void OnShapeLeave(object sender, MouseEventArgs e)
    {
        _shapeHover?.Stop();
        CloseShapeFlyoutSoon();
    }

    private void CloseShapeFlyoutSoon()
    {
        if (_shapePopup is not { IsOpen: true }) return;
        _shapeAway?.Stop();
        _shapeAway = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _shapeAway.Tick += (_, _) =>
        {
            _shapeAway?.Stop();
            if (_shapePopup is { IsOpen: true } p && !ShapeButton.IsMouseOver && !(p.Child?.IsMouseOver ?? false)) p.IsOpen = false;
        };
        _shapeAway.Start();
    }

    private void OnShapeRight(object sender, MouseButtonEventArgs e)
    {
        _shapeHold?.Stop();
        ShowShapeFlyout();
        e.Handled = true;
    }

    /// <summary>The Shape tools in a list beside the tool bar: icon, name, key.</summary>
    private void ShowShapeFlyout(bool hover = false)
    {
        if (_vm == null) return;
        if (_shapePopup is { IsOpen: true }) { if (!hover) _shapePopup.StaysOpen = false; return; }
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = ShapeButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Right, HorizontalOffset = 2,
            // opened by the mouse resting on the button: it stays while the mouse is on the button or the list
            StaysOpen = hover, AllowsTransparency = true, PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade,
        };
        _shapePopup = popup;
        var list = new StackPanel { Margin = new Thickness(4) };
        foreach (var kind in ShapeBuilder.All)
        {
            var row = new DockPanel { MinWidth = 230, Background = Brushes.Transparent };
            var key = Settings is { } st ? ToolKeys.Get(st, kind) : "";
            var keyText = new TextBlock { Text = key.Length > 0 ? $"({ToolKeys.Display(key)})" : "", Foreground = Brushes.White, Opacity = 0.6, FontSize = 12, Margin = new Thickness(16, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(keyText, Dock.Right);
            row.Children.Add(keyText);
            var mark = new TextBlock { Text = kind == _vm.ShapeTool ? "■" : "", Width = 14, FontSize = 7, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(mark);
            row.Children.Add(new System.Windows.Shapes.Path { Data = ShapeGlyph(kind), Stroke = Brushes.White, StrokeThickness = 1.4, Width = 16, Height = 16, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = Loc.T("ToolName." + kind), Foreground = Brushes.White, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = row, Padding = new Thickness(8, 6, 8, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, Cursor = Cursors.Hand };
            var k = kind;
            b.Click += (_, _) => { popup.IsOpen = false; _vm.UseShape(k); Focus(); };
            list.Children.Add(b);
        }
        popup.Child = new Border
        {
            Child = list, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(250, 38, 38, 42)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), BorderThickness = new Thickness(1), FlowDirection = FlowDirection.LeftToRight,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.5 },
        };
        popup.Child.MouseEnter += (_, _) => _shapeAway?.Stop();
        popup.Child.MouseLeave += (_, _) => CloseShapeFlyoutSoon();
        popup.IsOpen = true;
    }

    // ------------------------------------------------------------------ Curvature tool: the pointer says what a click does
    private void UpdateCurvCursor(Point p)
    {
        if (_vm == null || _space || _panning) return;
        string? part = null;
        if (_vm.CurvDraft.Count > 0) part = _vm.IsOnFirstCurvPoint(p, 8 / _zoom) ? "close" : null;
        else if (_vm.SelectedStroke is { } sel)
        {
            if (_vm.HitTaper(p, 7 / _zoom) != null) part = "anchor";
            else part = _vm.CurvHover(p, 7 / _zoom, Math.Max(6 / _zoom, sel.Filled ? 0 : (sel.Brush?.Size ?? 0) / 2));
        }
        Overlay.Cursor = part switch
        {
            "anchor" => Cursors.SizeAll,
            "path" => CursorFactory.CurvaturePlus,
            "close" => CursorFactory.CurvatureClose,
            _ => CursorFactory.Curvature,
        };
    }

    // ------------------------------------------------------------------ the wheel over a list of the panel: at its top or end the panel scrolls on
    private void OnListWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject d || FindChild<ScrollViewer>(d) is not { } sv) return;
        bool atTop = sv.VerticalOffset <= 0.5, atEnd = sv.VerticalOffset >= sv.ScrollableHeight - 0.5;
        if (sv.ScrollableHeight > 0.5 && !(e.Delta > 0 && atTop) && !(e.Delta < 0 && atEnd)) return;   // the list scrolls itself
        PanelScroll.ScrollToVerticalOffset(PanelScroll.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var d = queue.Dequeue();
            if (d is T t && d != root) return t;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) queue.Enqueue(VisualTreeHelper.GetChild(d, i));
        }
        return null;
    }

    // ------------------------------------------------------------------ Brushes: dragged (left button) to put them in another order
    private Point? _brushDownAt;
    private BrushItem? _brushDownItem;

    private void OnBrushDragMove(object sender, MouseEventArgs e)
    {
        if (_brushDownAt is not { } d || _brushDownItem is not { } b) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _brushDownAt = null; return; }
        if ((e.GetPosition(BrushListBox) - d).Length < 5) return;
        _brushDownAt = null;
        if (b.IsGroup) return;
        if (b.IsPinned) { _vm?.ShowToast(Loc.T("Brushes.PinnedMove")); return; }
        try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(BrushItem), b), DragDropEffects.Move); } catch { }
        ClearBrushMarks();
    }

    private void OnBrushDeleteMenu(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrushItem b) _vm?.DeleteBrushCommand.Execute(b);
    }

    /// <summary>The brush under the mouse and whether the dragged one lands below it.</summary>
    private (BrushItem Item, bool After, bool Into)? BrushTarget(DragEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d != null && d is not ListBoxItem) d = VisualTreeHelper.GetParent(d);
        if (d is not ListBoxItem li || li.DataContext is not BrushItem b) return null;
        double y = e.GetPosition(li).Y, h = li.ActualHeight;
        // a group's row: its top quarter puts the brush before the group, the rest into it
        if (b.IsGroup) return (b, y > h * 0.25, y > h * 0.25);
        return (b, y > h / 2, false);
    }

    private void OnBrushDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BrushItem)) is not BrushItem from) return;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
        var t = BrushTarget(e);
        var over = t?.Item;
        bool after = t?.After ?? false, into = t?.Into ?? false;
        if (_vm != null)
            foreach (var x in _vm.BrushList)
            {
                bool on = over == x && x != from;
                x.DropInto = on && into;
                x.DropAbove = on && !after && !into;
                x.DropBelow = on && after && !into;
            }
        // near the top or the end the list scrolls by itself
        if (FindChild<ScrollViewer>(BrushListBox) is { } sv)
        {
            double y = e.GetPosition(BrushListBox).Y;
            if (y < 18) sv.LineUp(); else if (y > BrushListBox.ActualHeight - 18) sv.LineDown();
        }
    }

    private void OnBrushDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BrushItem)) is BrushItem from && BrushTarget(e) is { } t) _vm?.MoveBrush(from, t.Item, t.After, t.Into);
        ClearBrushMarks();
        e.Handled = true;
    }

    private void OnBrushDragLeave(object sender, DragEventArgs e)
    {
        var p = e.GetPosition(BrushListBox);
        if (p.X < 0 || p.Y < 0 || p.X > BrushListBox.ActualWidth || p.Y > BrushListBox.ActualHeight) ClearBrushMarks();
    }

    private void ClearBrushMarks()
    {
        if (_vm == null) return;
        foreach (var x in _vm.BrushList) { x.DropAbove = false; x.DropBelow = false; x.DropInto = false; }
    }

    // ------------------------------------------------------------------ Opacity (the bar by the page's name)
    private void OnOpacityKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitOpacity(); Focus(); e.Handled = true; }
        else if (e.Key == Key.Escape) { OpacityBox.Text = _vm?.OpacityText ?? ""; Focus(); e.Handled = true; }
    }

    private void OnOpacityFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() => OpacityBox.SelectAll(), System.Windows.Threading.DispatcherPriority.Input);

    private void OnOpacityLost(object sender, KeyboardFocusChangedEventArgs e) => CommitOpacity();

    /// <summary>The value typed (50, 50 %, ٥٠) is given to what is picked.</summary>
    private void CommitOpacity()
    {
        if (_vm == null) return;
        var t = ShapeOptionsWindow.Digits(OpacityBox.Text);
        if (t.Length > 0 && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
        {
            v = Math.Clamp(v, 0, 100);
            if (_vm.OpacityText != $"{v:0}%") _vm.SetOpacity(v);
        }
        OpacityBox.Text = _vm.OpacityText;
    }

    private void OnOpacityDragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) => _vm?.BeginOpacity();
    private void OnOpacityDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) => _vm?.EndOpacity();

    private void OnOpacityPopupClosed(object sender, EventArgs e)
    {
        OpacityArrow.IsChecked = false;
        _vm?.EndOpacity();
    }

    // ------------------------------------------------------------------ pictures dragged from the Desktop
    private bool _fileDrag;

    private static List<string> DroppedFiles(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(f => PieceImporter.IsPicture(f) || f.EndsWith(".ai", StringComparison.OrdinalIgnoreCase)).ToList()
            : [];

    // ---- a brush dragged from the list onto the strokes: they take it (the picked ones together, else the one under the mouse)
    private List<Segment> _brushDropTargets = [];

    private List<Segment> BrushDropTargets(DragEventArgs e)
    {
        if (_vm == null) return [];
        return _vm.TargetsAt(e.GetPosition(Overlay), 4 / _zoom).Where(x => x.Brush != null && x.Shape == null && x.Stroke is { Count: > 0 }).ToList();
    }

    private void OnFileDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BrushItem)) is BrushItem)
        {
            var t = BrushDropTargets(e);
            e.Effects = t.Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            if (!t.SequenceEqual(_brushDropTargets)) { _brushDropTargets = t; DrawLive(); }
            return;
        }
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        bool ok = DroppedFiles(e).Count > 0;
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (ok != _fileDrag) { _fileDrag = ok; DrawLive(); }
    }

    /// <summary>
    /// Let go: on an artboard the pictures are placed where they fell (all picked, one Ctrl+Z); on a design of the library a
    /// picture becomes a new artboard (File ▸ Open); a .ai opens in its tab.
    /// </summary>
    private void OnFileDrop(object sender, DragEventArgs e)
    {
        _fileDrag = false;
        if (e.Data.GetData(typeof(BrushItem)) is BrushItem brush)
        {
            var targets = BrushDropTargets(e);
            _brushDropTargets = [];
            DrawLive();
            e.Handled = true;
            if (targets.Count > 0) _vm?.GiveBrushTo(targets, brush.Tip);
            Focus();
            return;
        }
        DrawLive();
        if (_vm == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        var files = DroppedFiles(e);
        if (files.Count == 0)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 }) _vm.ShowToast(Loc.T("Drop.NotPicture"));
            return;
        }
        var pics = files.Where(PieceImporter.IsPicture).ToList();
        var docs = files.Except(pics).ToList();
        if (pics.Count > 0)
        {
            if (_vm.IsArtboard) _vm.DropPictures(pics, e.GetPosition(Overlay));
            else if (MainViewModel.Current is { } m) foreach (var p in pics) m.OpenDocument(p);
        }
        if (MainViewModel.Current is { } main) foreach (var d in docs) main.OpenDocument(d);
        Focus();
    }

    /// <summary>The Character panel: its icon only for now (the work on text comes next).</summary>

    /// <summary>The hover of the tool bar: light grey with a dark icon (a darker grey with a light icon in a light theme).</summary>
    private void SetRailColors()
    {
        bool light = ThemeService.IsLight;
        Resources["RailHoverBrush"] = new SolidColorBrush(light ? Color.FromRgb(0x5A, 0x5A, 0x5E) : Color.FromRgb(0xD9, 0xD9, 0xD9));
        Resources["RailHoverInkBrush"] = new SolidColorBrush(light ? Colors.White : Color.FromRgb(0x1E, 0x1E, 0x1E));
    }

    // ------------------------------------------------------------------ Design Mode: Fill / Stroke, Swatches & Color
    private void OnSwatchPopupPick(object sender, RoutedEventArgs e)
    {
        FillArrow.IsChecked = false;
        StrokeArrow.IsChecked = false;
    }

    /// <summary>The stroke weight's arrows: Illustrator's steps (by 1 pt; below 1 pt by 0.25).</summary>
    private void OnStrokeUp(object sender, RoutedEventArgs e) { if (_vm != null) _vm.StrokeWidth = _vm.StrokeWidth < 1 ? _vm.StrokeWidth + 0.25 : Math.Floor(_vm.StrokeWidth) + 1; }
    private void OnStrokeDown(object sender, RoutedEventArgs e) { if (_vm != null) _vm.StrokeWidth = _vm.StrokeWidth <= 1 ? Math.Max(0, _vm.StrokeWidth - 0.25) : Math.Ceiling(_vm.StrokeWidth) - 1; }

    private void OnStrokeWeightKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _vm == null) return;
        _vm.StrokeWidthText = StrokeWeightBox.Text;
        e.Handled = true;
        Focus();
    }

    // ---- the wheel over the Stroke weight and Opacity (no click), ↑ ↓ while typing; one Ctrl+Z for a run of steps
    private System.Windows.Threading.DispatcherTimer? _weightIdle, _opacityIdle;

    private void StepWeight(int dir)
    {
        if (_vm == null) return;
        var list = AnnotateViewModel.StrokeWeights.Select(w => double.Parse(w.Replace(" pt", ""), CultureInfo.InvariantCulture)).ToList();
        double now = _vm.StrokeWidth, next;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) next = Math.Max(0, now + dir * 10);
        else next = dir > 0 ? list.FirstOrDefault(v => v > now + 1e-6, list[^1]) : list.LastOrDefault(v => v < now - 1e-6, 0);
        if (_weightIdle == null)
        {
            _vm.BeginColorDrag();
            _weightIdle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _weightIdle.Tick += (_, _) => { _weightIdle?.Stop(); _weightIdle = null; _vm?.EndColorDrag(); };
        }
        _weightIdle.Stop();
        _weightIdle.Start();
        _vm.StrokeWidth = next;
        StrokeWeightBox.Text = _vm.StrokeWidthText;
    }

    private void OnStrokeWeightWheel(object sender, MouseWheelEventArgs e) { StepWeight(e.Delta > 0 ? 1 : -1); e.Handled = true; }

    private void OnStrokeWeightArrows(object sender, KeyEventArgs e)
    {
        if (StrokeWeightBox.IsDropDownOpen || e.Key is not (Key.Up or Key.Down)) return;
        StepWeight(e.Key == Key.Up ? 1 : -1);
        e.Handled = true;
    }

    private void StepOpacity(int dir)
    {
        if (_vm == null || !_vm.OpacityEnabled) return;
        double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        if (_opacityIdle == null)
        {
            _vm.BeginOpacity();
            _opacityIdle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _opacityIdle.Tick += (_, _) => { _opacityIdle?.Stop(); _opacityIdle = null; _vm?.EndOpacity(); };
        }
        _opacityIdle.Stop();
        _opacityIdle.Start();
        _vm.SetOpacity(Math.Clamp(_vm.OpacityValue + dir * step, 0, 100));
        OpacityBox.Text = _vm.OpacityText;
    }

    private void OnOpacityWheel(object sender, MouseWheelEventArgs e) { StepOpacity(e.Delta > 0 ? 1 : -1); e.Handled = true; }

    private void OnOpacityArrows(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down)) return;
        StepOpacity(e.Key == Key.Up ? 1 : -1);
        e.Handled = true;
    }

    private void OnStrokeWeightPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_vm == null || StrokeWeightBox.SelectedItem is not string w) return;
        _vm.StrokeWidthText = w;
        StrokeWeightBox.SelectedIndex = -1;
        StrokeWeightBox.Text = _vm.StrokeWidthText;
        Focus();
    }

    private void OnColorTab(object sender, RoutedEventArgs e)
    {
        if (SwatchesPane == null || ColorPane == null) return;
        bool sw = SwatchesTab.IsChecked == true;
        SwatchesPane.Visibility = sw ? Visibility.Visible : Visibility.Collapsed;
        ColorPane.Visibility = sw ? Visibility.Collapsed : Visibility.Visible;
        SwatchViewButton.Visibility = SwatchesPane.Visibility;
    }

    private void OnFillSquareDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null) return;
        if (e.ClickCount >= 2) _vm.EditColorCommand.Execute("fill"); else _vm.StrokeActive = false;
        e.Handled = true;
    }

    private void OnStrokeSquareDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null) return;
        if (e.ClickCount >= 2) _vm.EditColorCommand.Execute("stroke"); else _vm.StrokeActive = true;
        e.Handled = true;
    }

    private void OnHexKey(object sender, KeyEventArgs e)
    {
        if (_vm == null) return;
        if (e.Key == Key.Enter) { _vm.SetActiveHexText(HexBox.Text); e.Handled = true; Focus(); }
        else if (e.Key == Key.Escape) { HexBox.Text = _vm.ActiveHexText; e.Handled = true; Focus(); }
    }

    private void OnHexLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_vm != null && HexBox.Text.Trim().TrimStart('#') != _vm.ActiveHexText && HexBox.Text.Trim().Length > 0) _vm.SetActiveHexText(HexBox.Text);
    }

    // the copy icon of the Color tab: the code copied, a ✓ for a moment, then the icon again (a second click starts it again)
    private System.Windows.Threading.DispatcherTimer? _copiedTimer;

    private void OnCopyHex(object sender, RoutedEventArgs e)
    {
        if (_vm == null || _vm.ActiveHex == AnnotateViewModel.None) return;
        try { Clipboard.SetText(_vm.ActiveHex.ToUpperInvariant()); } catch { return; }
        CopyHexButton.ToolTip = Loc.T("Color.Copied");
        SwapGlyphs(CopyGlyph, CopiedGlyph);
        _copiedTimer?.Stop();
        _copiedTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _copiedTimer.Tick += (_, _) =>
        {
            _copiedTimer?.Stop();
            SwapGlyphs(CopiedGlyph, CopyGlyph);
            CopyHexButton.ToolTip = Loc.T("Color.CopyTip");
        };
        _copiedTimer.Start();
    }

    /// <summary>One glyph shrinks away while the other grows in.</summary>
    private static void SwapGlyphs(FrameworkElement from, FrameworkElement to)
    {
        var d = new Duration(TimeSpan.FromMilliseconds(160));
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        void Anim(FrameworkElement el, double scale, double opacity)
        {
            if (el.RenderTransform is not ScaleTransform st || st.IsFrozen) el.RenderTransform = st = new ScaleTransform(1, 1);
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(scale, d) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(scale, d) { EasingFunction = ease });
            el.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(opacity, d));
        }
        Anim(from, 0.4, 0);
        Anim(to, 1, 1);
    }

    private void OnMiniNone(object sender, RoutedEventArgs e) => _vm?.SetActiveColor(AnnotateViewModel.None);
    private void OnMiniWhite(object sender, RoutedEventArgs e) => _vm?.SetActiveColor("#FFFFFF");
    private void OnMiniBlack(object sender, RoutedEventArgs e) => _vm?.SetActiveColor("#000000");

    // the spectrum: hue across, white at the top, the pure colour in the middle, black at the bottom
    private const int SpecW = 360, SpecH = 100;

    private static System.Windows.Media.Imaging.BitmapSource MakeSpectrum()
    {
        var px = new byte[SpecW * SpecH * 4];
        for (int y = 0; y < SpecH; y++)
            for (int x = 0; x < SpecW; x++)
            {
                var c = SpectrumColor(x / (double)(SpecW - 1), y / (double)(SpecH - 1));
                int i = (y * SpecW + x) * 4;
                px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = 255;
            }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(SpecW, SpecH, 96, 96, PixelFormats.Bgra32, null, px, SpecW * 4);
        bmp.Freeze();
        return bmp;
    }

    private static Color SpectrumColor(double fx, double fy)
    {
        double h = Math.Clamp(fx, 0, 1) * 360, k = Math.Clamp(fy, 0, 1);
        double r, g, b;
        double hp = h / 60, xx = 1 - Math.Abs(hp % 2 - 1);
        if (hp < 1) (r, g, b) = (1d, xx, 0d);
        else if (hp < 2) (r, g, b) = (xx, 1d, 0d);
        else if (hp < 3) (r, g, b) = (0d, 1d, xx);
        else if (hp < 4) (r, g, b) = (0d, xx, 1d);
        else if (hp < 5) (r, g, b) = (xx, 0d, 1d);
        else (r, g, b) = (1d, 0d, xx);
        if (k < 0.5) { double t = k / 0.5; r = 1 + (r - 1) * t; g = 1 + (g - 1) * t; b = 1 + (b - 1) * t; }
        else { double t = (k - 0.5) / 0.5; r *= 1 - t; g *= 1 - t; b *= 1 - t; }
        return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }

    private void PickSpectrum(MouseEventArgs e)
    {
        if (_vm == null || Spectrum.ActualWidth <= 0) return;
        var p = e.GetPosition(Spectrum);
        var c = SpectrumColor(p.X / Spectrum.ActualWidth, p.Y / Spectrum.ActualHeight);
        _vm.SetActiveColor(AnnotateViewModel.HexOf(c));
    }

    private void OnSpectrumDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null) return;
        Spectrum.CaptureMouse();
        _vm.BeginColorDrag();
        PickSpectrum(e);
        e.Handled = true;
    }

    private void OnSpectrumMove(object sender, MouseEventArgs e)
    {
        if (Spectrum.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) PickSpectrum(e);
    }

    private void OnSpectrumUp(object sender, MouseButtonEventArgs e)
    {
        if (!Spectrum.IsMouseCaptured) return;
        Spectrum.ReleaseMouseCapture();
        _vm?.EndColorDrag();
    }
}
