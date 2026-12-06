using System.Windows;
using System.Windows.Threading;
using Neuraink.App.Services;
using Neuraink.App.ViewModels;
using Neuraink.Core;

namespace Neuraink.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        NumberWheel.Register();
        DispatcherUnhandledException += OnUnhandled;

        var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        DataVersion.Engine = $"{v?.Major}.{v?.Minor}.{v?.Build}";
        var settings = SettingsStore.Load();
        ThemeService.Accent = string.IsNullOrWhiteSpace(settings.Accent) ? "auto" : settings.Accent;
        ThemeService.Apply(settings.Theme);
        LanguageService.Apply(settings.Language);

        var window = new MainWindow();
        MainWindow = window;
        AccentService.Apply(ThemeService.Accent, ThemeService.IsLight);
        window.FlowDirection = LanguageService.CurrentFlow;
        // the screenshot test answers no window by itself (the library's move into folders keeps the old SVGs)
        MainViewModel.Unattended = e.Args.Contains("--page");
        var vm = new MainViewModel(settings);
        window.DataContext = vm;
        // the window as it was closed (the screenshot test keeps its own size)
        if (!MainViewModel.Unattended) window.RestorePlacement(settings);
        window.Show();
        if (vm.TakeMigratedText() is { } moved && !MainViewModel.Unattended) Dispatcher.BeginInvoke(() => Dialogs.Info(moved), DispatcherPriority.ContextIdle);

        // --page <dashboard|library|annotate|annotate-demo|letters|settings|colorpicker>  (screenshot smoke test)
        var i = Array.IndexOf(e.Args, "--page");
        if (i >= 0 && i + 1 < e.Args.Length) ScreenshotPage(vm, window, e.Args[i + 1].ToLowerInvariant());
        // opened from Explorer ("Open with ▸ NEURAINK" on a .ai, or a picture): the document opens
        if (e.Args.FirstOrDefault(a => !a.StartsWith("--") && File.Exists(a)) is { } doc)
            Dispatcher.BeginInvoke(() => vm.OpenDocument(doc), DispatcherPriority.ContextIdle);
    }

    private void ScreenshotPage(MainViewModel vm, Window window, string arg)
    {
        switch (arg)
        {
            case "library": vm.Go(vm.LibraryPage); break;
            case "letters": vm.Go(vm.LettersPage); break;
            case "letters-detail":
                vm.Go(vm.LettersPage);
                Dispatcher.BeginInvoke(() => vm.LettersPage.Selected = vm.LettersPage.Cards.FirstOrDefault(), DispatcherPriority.ContextIdle);
                break;
            case "settings": vm.Go(vm.SettingsPage); break;
            case "annotate": vm.Go(vm.Annotate); break;
            case "annotate-demo":
                vm.Go(vm.Annotate);
                // outlines two letters and a join, like a user at work (nothing is saved)
                Dispatcher.BeginInvoke(() => DemoSegments(vm.Annotate), DispatcherPriority.ContextIdle);
                break;
            case "annotate-save":
                // the same, then Save: the letters are cut into the letter library (checks the exporter)
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() => { DemoSegments(vm.Annotate); vm.Annotate.CancelDrawing(); vm.Annotate.Save(); }, DispatcherPriority.ContextIdle);
                break;
            case "annotate-brush":
                // the brush: two letters traced with a 70° nib, the picture faded to 45 % (nothing is saved)
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() => DemoBrush(vm.Annotate), DispatcherPriority.ContextIdle);
                break;
            case "artboard":
                // a new artboard «محمد» with a faded reference picture and two strokes fitted into smooth curves
                Dispatcher.BeginInvoke(() =>
                {
                    if (vm.NewArtboard("محمد", 1200, 1200) is not { } board) return;
                    vm.OpenAnnotate(board.Id);
                    var refPic = vm.Library.Items.Select(i => vm.FullPath(i.Png)).FirstOrDefault(File.Exists);
                    if (refPic != null) vm.Annotate.SetReference(refPic);
                    // the picture just placed must not hold the tools: the brush draws at once
                    DemoBrush(vm.Annotate);
                    Check(!vm.Annotate.AdjustReference && !vm.Annotate.IsSelectMode && vm.Annotate.Ann.Segments.Count(x => x.Kind == "stroke") >= 2,
                        "artboard: the brush did not draw after the reference picture was placed");
                }, DispatcherPriority.ContextIdle);
                break;
            case "artboard-reference":
                // a reference picture just placed: picked with the Selection tool and its box (like Illustrator), no old adjust mode
                Dispatcher.BeginInvoke(() =>
                {
                    if (vm.NewArtboard("ايمان", 1200, 1200) is not { } board) return;
                    vm.OpenAnnotate(board.Id);
                    var refPic = vm.Library.Items.Select(i => vm.FullPath(i.Png)).FirstOrDefault(File.Exists);
                    if (refPic == null) return;
                    vm.Annotate.SetReference(refPic);
                    Check(vm.Annotate.IsSelectMode && vm.Annotate.ReferenceSelected && !vm.Annotate.AdjustReference,
                        "artboard-reference: the picture is not picked with the Selection tool");
                }, DispatcherPriority.ContextIdle);
                break;
            case "tarteesh":
                // tarteesh: a «د» drawn, Ctrl + wheel for its point, Ctrl + drag moving its end; then its handles (Curvature)
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var a = vm.Annotate;
                    if (a.Image is not { } img) return;
                    double w = img.PixelWidth, h = img.PixelHeight, sc = Math.Min(w / 300, h / 470) * 0.9;
                    double ox = (w - 300 * sc) / 2, oy = (h - 470 * sc) / 2;
                    a.SetToolByKey(6);
                    a.PictureOpacity = 45;
                    a.BrushSize = 36 * sc;
                    double[][] dal = [[134, 46], [160, 74], [188, 108], [212, 146], [228, 190], [236, 240], [232, 290], [214, 333], [184, 366], [146, 389], [104, 403], [66, 411], [34, 416]];
                    Point P(double x, double y) => new(ox + x * sc, oy + y * sc);
                    a.BeginStroke(P(dal[0][0], dal[0][1]), 0);
                    for (int i = 1; i < dal.Length; i++)
                        for (int k = 1; k <= 10; k++)
                        {
                            double t = k / 10.0;
                            a.ExtendStroke(P(dal[i - 1][0] + (dal[i][0] - dal[i - 1][0]) * t + Math.Sin(k * 1.9 + i) * 0.6,
                                             dal[i - 1][1] + (dal[i][1] - dal[i - 1][1]) * t + Math.Cos(k * 1.3 + i) * 0.6), 0, 0.5);
                        }
                    for (int k = 0; k < 9; k++) a.AdjustLiveTaper(1);
                    var end = P(34, 416);
                    a.GrabTip(end);
                    a.GrabTip(new Point(end.X - 4 * sc, end.Y + 10 * sc));
                    a.EndStroke(stay: true, zoom: 1);
                    var made = a.Ann.Segments.LastOrDefault(x => x.Kind == "stroke");
                    Check(made?.Taper is { Length: > 2 }, "tarteesh: the stroke has no tarteesh");
                    a.UseCurvature();
                    a.SelectStroke(made);
                }, DispatcherPriority.ContextIdle);
                break;
            case "file-menu":
                // the top bar: logo, File (open), the pages
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    if (window.FindName("FileButton") is System.Windows.Controls.Button b && b.ContextMenu is { } m) { m.PlacementTarget = b; m.IsOpen = true; }
                }, DispatcherPriority.ContextIdle);
                break;
            case "theme-graphite":
                ThemeService.Apply(AppTheme.Graphite);
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() => DemoBrush(vm.Annotate), DispatcherPriority.ContextIdle);
                break;
            case "theme-silver":
                ThemeService.Apply(AppTheme.Silver);
                vm.Go(vm.LibraryPage);
                break;
            case "settings-shortcuts":
                // the shortcuts open, scrolled to them: the tools' keys (each can be changed), the arrow keys' step
                vm.Go(vm.SettingsPage);
                Dispatcher.BeginInvoke(() =>
                {
                    vm.SettingsPage.ToggleShortcutsCommand.Execute(null);
                    Check(vm.SettingsPage.ToolKeyRows.Count == Services.ToolKeys.Tools.Length, "settings-shortcuts: the tools' keys are not listed");
                    Dispatcher.BeginInvoke(() =>
                    {
                        var queue = new Queue<DependencyObject>([window]);
                        while (queue.Count > 0)
                        {
                            var d = queue.Dequeue();
                            if (d is System.Windows.Controls.ScrollViewer { ScrollableHeight: > 100 } sv) { sv.ScrollToVerticalOffset(sv.ScrollableHeight - 260); break; }
                            for (int k = 0; k < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); k++) queue.Enqueue(System.Windows.Media.VisualTreeHelper.GetChild(d, k));
                        }
                    }, DispatcherPriority.ContextIdle);
                }, DispatcherPriority.ContextIdle);
                break;
            case "layers":
                // the Layers panel: strokes, a group (Ctrl+G), a new layer collecting one stroke
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var a = vm.Annotate;
                    DemoBrush(a);
                    var strokes = a.Ann.Segments.Where(x => x.Kind == "stroke").ToList();
                    if (strokes.Count >= 2)
                    {
                        a.UseSelect();
                        a.Selection.Clear(); a.Selection.Add(strokes[0]); a.Selection.Add(strokes[1]);
                        a.GroupSelection();
                    }
                    a.Selection.Clear();
                    a.NewLayerCommand.Execute(null);
                    Check(a.LayerRows.Count(r => r.IsLayer) >= 2 && a.LayerRows.Any(r => r.Kind == "group"), "layers: no second layer or group in the panel");
                }, DispatcherPriority.ContextIdle);
                break;
            case "ai-roundtrip":
                // File ▸ Save As .ai, then File ▸ Open of it: everything back, live, in a new tab
                Dispatcher.BeginInvoke(() =>
                {
                    if (vm.NewArtboard("محمد", 1600, 1200) is not { } board) return;
                    vm.OpenAnnotate(board.Id);
                    var refPic = vm.Library.Items.Select(i => vm.FullPath(i.Png)).FirstOrDefault(File.Exists);
                    if (refPic != null) vm.Annotate.SetReference(refPic);
                    DemoBrush(vm.Annotate);
                    int n = vm.Annotate.Ann.Segments.Count(x => x.Kind == "stroke");
                    var path = Path.Combine(Path.GetTempPath(), "neuraink-roundtrip.ai");
                    vm.Annotate.PickStyleDialog = (_, ready) => ready ?? vm.CurrentStyle;   // the style window answered
                    vm.Annotate.SaveInPlace();
                    bool written = vm.Annotate.WriteDocument(path);
                    var pkg = Services.DocumentFiles.ReadAi(path);
                    Check(written && pkg?.Annotation?.Segments.Count(x => x.Kind == "stroke") == n && (refPic == null || pkg.Pictures.Count == 1),
                        "ai-roundtrip: the .ai did not carry the drawings and pictures back");
                    var bytes = File.ReadAllBytes(path);
                    Check(System.Text.Encoding.ASCII.GetString(bytes, 0, 8).StartsWith("%PDF-"), "ai-roundtrip: the .ai is not PDF-compatible");
                    vm.OpenDocument(path);
                }, DispatcherPriority.ContextIdle);
                break;
            case "library-ai":
                // an artboard saved (Ctrl+S): its style asked (answered here), its .ai and picture in the library, marked "ai"
                Dispatcher.BeginInvoke(() =>
                {
                    var text = vm.Library.Items.Select(i => i.Text).FirstOrDefault(t => t.Length > 0) ?? "محمد";
                    if (vm.NewArtboard(text, 1400, 1000) is not { } board) return;
                    vm.OpenAnnotate(board.Id);
                    DemoBrush(vm.Annotate);
                    vm.Annotate.PickStyleDialog = (_, ready) => ready ?? vm.CurrentStyle;
                    Check(vm.Annotate.SaveInPlace(), "library-ai: not saved");
                    var piece = vm.Library.Items.FirstOrDefault(i => i.Id == board.Id);
                    Check(piece is { IsAi: true } && File.Exists(piece.PathOf(piece.Ai)) && File.Exists(piece.PathOf(piece.Png)),
                        "library-ai: the artboard is not in the library as a .ai piece");
                    Check(piece == null || System.Text.RegularExpressions.Regex.IsMatch(piece.Ai, @"\(\d+\)\.ai$"), "library-ai: a name taken already did not become «name (n)»");
                    vm.Go(vm.LibraryPage);
                    vm.LibraryPage.OnlyAi = true;
                }, DispatcherPriority.ContextIdle);
                break;
            case "shapes":
                // the Shape tools: a star, a rounded rectangle, an ellipse drawn as ink; all picked (Ctrl+A), Opacity 50 %
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var a = vm.Annotate;
                    if (a.Image is not { } img) return;
                    double w = img.PixelWidth, h = img.PixelHeight;
                    a.SetToolByKey(6);
                    a.PictureOpacity = 45;
                    a.UseShape(ShapeBuilder.Star);
                    a.AddShape(ShapeBuilder.Star, a.ShapeFit(ShapeBuilder.Star, new Point(w * 0.25, h * 0.3), new Point(w * 0.25, h * 0.12), false, false));
                    a.UseShape(ShapeBuilder.Rounded);
                    a.AddShape(ShapeBuilder.Rounded, a.ShapeFit(ShapeBuilder.Rounded, new Point(w * 0.45, h * 0.15), new Point(w * 0.8, h * 0.4), false, false));
                    a.UseShape(ShapeBuilder.Ellipse);
                    a.AddShape(ShapeBuilder.Ellipse, a.ShapeFit(ShapeBuilder.Ellipse, new Point(w * 0.2, h * 0.55), new Point(w * 0.5, h * 0.85), false, false));
                    a.UseShape(ShapeBuilder.Polygon);
                    a.AddShape(ShapeBuilder.Polygon, a.ShapeFit(ShapeBuilder.Polygon, new Point(w * 0.72, h * 0.7), new Point(w * 0.72, h * 0.52), true, false));
                    a.SelectAll();
                    a.SetOpacity(50);
                    Check(a.Ann.Segments.Count(x => x.Shape != null) == 4, "shapes: the four shapes were not made");
                    Check(a.Selection.Count >= 4 && a.Selection.All(x => Math.Abs((x.Opacity ?? 1) - 0.5) < 0.01) && a.OpacityText == "50%",
                        "shapes: Select All / Opacity did not reach every shape");
                    // copy and paste in place: four more, picked
                    a.CopySelection();
                    a.Paste("inplace", null);
                    Check(a.Ann.Segments.Count(x => x.Shape != null) == 8 && a.Selection.Count >= 4, "shapes: copy / paste in place did not make copies");
                    a.UndoStep();
                    a.UseShape(ShapeBuilder.Star);
                }, DispatcherPriority.ContextIdle);
                break;
            case "letters-rows":
                // the Letters list: a row for each word, small tiles, the first letter black
                Dispatcher.BeginInvoke(() =>
                {
                    if (vm.NewArtboard("عمر و سلمى احباب قلبي", 1600, 1000) is not { } board) return;
                    vm.OpenAnnotate(board.Id);
                    var a = vm.Annotate;
                    Check(a.ChipWords.Count == 5 && a.ChipWords[1].Chips.Count == 1, "letters-rows: the words are not one row each");
                    Check(AnnotateViewModel.ChipColor(0) == System.Windows.Media.Colors.Black, "letters-rows: the first letter is not black");
                    DemoBrush(a);
                    a.UseCurvature();
                    a.SelectStroke(a.Ann.Segments.FirstOrDefault(x => x.Kind == "stroke"));
                    a.CurvPoint = 1;
                }, DispatcherPriority.ContextIdle);
                break;
            case "ornaments":
                // Library ▸ Ornaments: an ornament drawn (tool 8) and saved, then its page
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var a = vm.Annotate;
                    if (a.Image is not { } img) return;
                    double w = img.PixelWidth, h = img.PixelHeight;
                    DemoBrush(a);
                    a.SetToolByKey(8);
                    a.BeginStroke(new Point(w * 0.2, h * 0.8), 0);
                    for (int k = 1; k <= 30; k++) a.ExtendStroke(new Point(w * (0.2 + 0.5 * k / 30), h * (0.8 - 0.15 * Math.Sin(k / 30.0 * Math.PI))), 0, 0.5);
                    a.EndStroke(stay: true, zoom: 0.5);
                    a.Save();
                    vm.Go(vm.OrnamentsPage);
                    Check(vm.OrnamentsPage.Tiles.Count > 0, "ornaments: the ornament is not in Library ▸ Ornaments");
                }, DispatcherPriority.ContextIdle);
                break;
            case "scissors-anchors":
                // a stroke picked, then the Scissors: its anchors show by themselves
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    DemoBrush(vm.Annotate);
                    var a = vm.Annotate;
                    a.UseSelect();
                    if (a.Ann.Segments.FirstOrDefault(x => x.Kind == "stroke") is { } st)
                    {
                        var b = AnnotateViewModel.ShapeOf(st).Bounds;
                        a.SelectIn(b, false);
                    }
                    a.UseScissors();
                    Check(a.CutTargets.Count > 0, "scissors-anchors: no anchors shown with the Scissors");
                }, DispatcherPriority.ContextIdle);
                break;
            case "tabs":
                // three pieces in tabs (Illustrator style), the one in front with unsaved strokes
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    foreach (var it in vm.Library.Items.Skip(1).Take(2)) vm.Annotate.OpenInNewTab(it.Id);
                    DemoBrush(vm.Annotate);
                }, DispatcherPriority.ContextIdle);
                break;
            case "annotate-edit":
                // a stroke selected for editing (Ctrl + click): its anchors and handles
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    DemoBrush(vm.Annotate);
                    vm.Annotate.SelectStroke(vm.Annotate.Ann.Segments.FirstOrDefault(x => x.Kind == "stroke"));
                }, DispatcherPriority.ContextIdle);
                break;
            case "select-tool":
                // the Selection tool: a stroke picked, its box with eight handles
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    DemoBrush(vm.Annotate);
                    vm.Annotate.UseSelect();
                    if (vm.Annotate.Ann.Segments.FirstOrDefault(x => x.Kind == "stroke") is { } st)
                    {
                        var b = AnnotateViewModel.ShapeOf(st).Bounds;
                        vm.Annotate.SelectAt(new Point(b.X + b.Width / 2, b.Y + b.Height / 2), 40, false);
                        if (!vm.Annotate.HasSelection) vm.Annotate.SelectIn(b, false);
                    }
                }, DispatcherPriority.ContextIdle);
                break;
            case "curvature":
                // the Curvature tool: a stroke's points, and a new stroke built point by point
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    DemoBrush(vm.Annotate);
                    var a = vm.Annotate;
                    if (a.Image is not { } img) return;
                    double w = img.PixelWidth, h = img.PixelHeight;
                    a.UseCurvature();
                    a.AddCurvPoint(new Point(w * 0.20, h * 0.80), false);
                    a.AddCurvPoint(new Point(w * 0.35, h * 0.62), false);
                    a.AddCurvPoint(new Point(w * 0.50, h * 0.85), true);
                    a.AddCurvPoint(new Point(w * 0.66, h * 0.70), false);
                    a.FinishCurvDraft();
                    a.CurvPoint = 1;
                }, DispatcherPriority.ContextIdle);
                break;
            case "scissors":
                // a stroke cut in two with the Scissors: the pieces go to two letters, the cut marked
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var a = vm.Annotate;
                    if (a.Image is not { } img) return;
                    double w = img.PixelWidth, h = img.PixelHeight;
                    a.SetToolByKey(6);
                    a.PictureOpacity = 45;
                    a.BrushSize = Math.Max(8, w / 22);
                    a.BeginStroke(new Point(w * 0.85, h * 0.30), 0);
                    for (int k = 1; k <= 40; k++) a.ExtendStroke(new Point(w * (0.85 - 0.6 * k / 40), h * (0.30 + 0.4 * Math.Sin(k / 40.0 * Math.PI))), 0, 0.5);
                    a.EndStroke(stay: true, zoom: 0.5);
                    a.UseScissors();
                    a.CutAt(new Point(w * 0.55, h * (0.30 + 0.4 * Math.Sin(0.5 * Math.PI))), 30);
                }, DispatcherPriority.ContextIdle);
                break;
            case "rulers":
                // rulers on, two guides
                vm.Settings.ShowRulers = true;
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    DemoBrush(vm.Annotate);
                    if (vm.Annotate.Image is not { } img) return;
                    vm.Annotate.AddGuide('h', img.PixelHeight * 0.7);
                    vm.Annotate.AddGuide('v', img.PixelWidth * 0.5);
                    vm.Annotate.UseSelect();
                }, DispatcherPriority.ContextIdle);
                break;
            case "library-folders":
                // the Gallery in folders: the old layout moved (clean_png … gone), a folder made in Gallery with designs moved in
                Dispatcher.BeginInvoke(() =>
                {
                    Check(!LibraryFolders.NeedsMigration(vm.StyleRoot), "library-folders: the library is still in the old layout");
                    Check(vm.Library.Items.All(i => !i.Png.Replace('\\', '/').Contains("clean_png/")), "library-folders: a design still in clean_png");
                    Check(LibraryFolders.SubFolders(vm.StyleRoot, "").Contains(LibraryFolders.DefaultFolder), "library-folders: no Gallery folder");
                    var made = vm.NewFolder(LibraryFolders.DefaultFolder);
                    Check(made != null && Directory.Exists(LibraryFolders.Full(vm.StyleRoot, made)), "library-folders: New Folder made nothing");
                    if (made == null) return;
                    var fame = LibraryFolders.Join(LibraryFolders.DefaultFolder, "Hall of fame");
                    if (!Directory.Exists(LibraryFolders.Full(vm.StyleRoot, fame))) made = vm.RenameFolder(made, "Hall of fame") ?? made;
                    var ids = vm.Library.Items.Where(i => !i.IsArtboard && i.Dir == LibraryFolders.DefaultFolder).Take(3).Select(i => i.Id).ToList();
                    Check(vm.MoveDesigns(ids, made) == ids.Count, "library-folders: the designs did not move");
                    Check(ids.All(id => vm.Library.Get(id) is { } it && it.Dir == made && File.Exists(it.PathOf(it.Png))), "library-folders: a moved design lost its picture");
                    vm.Go(vm.LibraryPage);
                    vm.LibraryPage.CurrentDir = LibraryFolders.DefaultFolder;
                }, DispatcherPriority.ContextIdle);
                break;
            case "design-mode":
                // Design Mode: a new document, a rectangle filled red with a blue 6 pt stroke, an ellipse with no fill; the
                // Swatches & Color panel; saved as .ai and opened again in Design Mode, its colours kept
                Dispatcher.BeginInvoke(() =>
                {
                    var d = vm.Design;
                    vm.Go(d);
                    d.NewDocument("Poster", 1200, 900, "white");
                    Check(d.IsDesign && d.Item is { IsArtboard: true } && d.Chips.Count == 0, "design-mode: the new document did not open in Design Mode");
                    Check(vm.Artboards.Get(d.Item?.Id ?? 0)?.Design == true, "design-mode: the document is not marked as a design");
                    Check(!vm.LibraryPage.Tiles.Any(t => t.Item.Id == d.Item?.Id), "design-mode: the document shows in the library");
                    double w = 1200, h = 900;
                    d.DefaultColors();
                    d.SetColor("#C00000", stroke: false);
                    d.SetColor("#1F4E79", stroke: true);
                    d.StrokeWidth = 6;
                    d.UseShape(ShapeBuilder.Rectangle);
                    d.AddShape(ShapeBuilder.Rectangle, d.ShapeFit(ShapeBuilder.Rectangle, new Point(w * 0.1, h * 0.15), new Point(w * 0.5, h * 0.6), false, false));
                    d.ClearSelection();
                    d.SetColor(AnnotateViewModel.None, stroke: false);
                    d.SetColor("#E8B84A", stroke: true);
                    d.UseShape(ShapeBuilder.Ellipse);
                    d.AddShape(ShapeBuilder.Ellipse, d.ShapeFit(ShapeBuilder.Ellipse, new Point(w * 0.55, h * 0.3), new Point(w * 0.9, h * 0.85), false, false));
                    var shapes = d.Ann.Segments.Where(x => x.Shape != null).ToList();
                    Check(shapes.Count == 2 && shapes[0].Fill == "#C00000" && shapes[0].StrokeColor == "#1F4E79" && Math.Abs((shapes[0].StrokeWidth ?? 0) - 6) < 0.01,
                        "design-mode: the rectangle did not take the fill and stroke");
                    Check(shapes.Count == 2 && shapes[1].Fill == AnnotateViewModel.None && shapes[1].StrokeColor == "#E8B84A", "design-mode: the ellipse did not take None and its stroke");
                    // the training never sees it
                    Check(vm.Annotations.State(d.Item?.Id ?? 0) is not ("done" or "partial"), "design-mode: the document became training data");
                    var path = Path.Combine(Path.GetTempPath(), "neuraink-design-test.ai");
                    Check(d.WriteDocument(path) && DocumentFiles.ReadAi(path) is { Design: true } pkg && pkg.Annotation?.Segments.Any(x => x.Fill == "#C00000") == true,
                        "design-mode: the .ai did not keep the document and its colours");
                    d.UseSelect();
                    d.SelectAll();
                }, DispatcherPriority.ContextIdle);
                break;
            case "new-document":
                // File ▸ New Document: the sizes (Print) and the details
                Dispatcher.BeginInvoke(() => new Views.NewDocumentWindow(vm) { Owner = window }.Show(), DispatcherPriority.ContextIdle);
                break;
            case "view-menu":
                // the View menu between Training and Settings, white whatever the theme; its Guides submenu open
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var view = vm.Nav.First(n => n.IsMenu);
                    Check(vm.Nav.IndexOf(view) == vm.Nav.IndexOf(vm.Nav.First(n => n.Key == "Nav.Settings")) - 1, "view-menu: View is not just before Settings");
                    vm.NavigateCommand.Execute(view);
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (window.TryFindResource("ViewMenu") is System.Windows.Controls.ContextMenu m)
                        {
                            Check(m.IsOpen, "view-menu: the menu did not open");
                            if (m.Items.OfType<System.Windows.Controls.MenuItem>().FirstOrDefault(i => i.Header as string == Loc.T("View.Guides")) is { } g) g.IsSubmenuOpen = true;
                        }
                    }, DispatcherPriority.ApplicationIdle);
                }, DispatcherPriority.ContextIdle);
                break;
            case "brush-groups":
                // the Brushes list: two brushes grouped and named, one pinned (a new brush goes round it), the hover of the tool bar
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var a = vm.Annotate;
                    a.SetToolByKey(6);
                    a.BrushesOpen = true;
                    var list = vm.Settings.Brushes;
                    var pinned = list[1];
                    a.TogglePinCommand.Execute(a.BrushList.First(b => b.Tip == pinned));
                    Check(pinned.Pin == 1, "brush-groups: Pin did not keep the place");
                    // a brush moved to the top: the pinned one stays second
                    var mover = list[4];
                    a.MoveBrush(a.BrushList.First(b => b.Tip == mover), a.BrushList.First(b => b.Tip == list[0]), after: false);
                    Check(list[0] == mover && list[1] == pinned, "brush-groups: the pinned brush moved");
                    a.ClearBrushMarks();
                    a.MarkBrush(a.BrushList.First(b => b.Tip == list[3]));
                    a.MarkBrush(a.BrushList.First(b => b.Tip == list[5]));
                    a.GroupBrushes(null);
                    var g = vm.Settings.BrushGroups.LastOrDefault();
                    Check(g != null && list.Count(b => b.Group == g.Id) == 2, "brush-groups: the group was not made");
                    Check(g != null && list.IndexOf(list.First(b => b.Group == g.Id)) + 1 == list.FindLastIndex(b => b.Group == g!.Id), "brush-groups: the group's brushes are not together");
                    if (g != null) { g.Name = "Thuluth nibs"; a.LoadBrushes(); }
                    Check(a.BrushList.Any(r => r.IsGroup && r.Name == "Thuluth nibs"), "brush-groups: the group's row is not shown");
                    Check(list[1] == pinned, "brush-groups: grouping moved the pinned brush");
                }, DispatcherPriority.ContextIdle);
                break;
            case "layer-groups":
                // the Layers panel: a group named, a drawing moved into it, the group renamed and still named after a reload
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var a = vm.Annotate;
                    DemoBrush(a);
                    if (a.Image is { } img)
                    {
                        a.UseShape(ShapeBuilder.Ellipse);
                        a.AddShape(ShapeBuilder.Ellipse, a.ShapeFit(ShapeBuilder.Ellipse, new Point(img.PixelWidth * 0.1, img.PixelHeight * 0.1), new Point(img.PixelWidth * 0.3, img.PixelHeight * 0.3), false, false));
                    }
                    var segs = a.Ann.Segments.Where(x => x.Stroke is { Count: > 0 } || x.Shape != null).ToList();
                    if (segs.Count < 3) { Check(false, $"layer-groups: only {segs.Count} drawings"); return; }
                    a.UseSelect();
                    a.Selection.Clear();
                    a.Selection.Add(segs[0]); a.Selection.Add(segs[1]);
                    a.GroupSelection();
                    var gid = segs[0].Group;
                    a.ClearSelection();
                    var grow = a.LayerRows.FirstOrDefault(r => r.IsGroup && r.GroupId == gid);
                    Check(grow != null, "layer-groups: the group's row is not shown");
                    if (grow == null || gid == null) return;
                    a.AskName = (_, _) => "Signature";
                    a.RenameRow(grow);
                    Check(a.LayerRows.Any(r => r.IsGroup && r.Name == "Signature"), "layer-groups: the group's name was not kept");
                    var item = a.LayerRows.First(r => r.Seg == segs[2]);
                    a.MoveRow(item, a.LayerRows.First(r => r.IsGroup && r.GroupId == gid), "into");
                    Check(segs[2].Group == gid, "layer-groups: the drawing did not go into the group");
                    Check(a.Ann.GroupNames.GetValueOrDefault(gid.Value.ToString()) == "Signature", "layer-groups: the name is not in the document");
                }, DispatcherPriority.ContextIdle);
                break;
            case "delete-design":
                // Knowledge Studio's Delete: the design's files aside, the next design open, Undo brings it back
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    var a = vm.Annotate;
                    if (a.Item is not { } item || item.Id >= ArtboardStore.FirstId) { Check(false, "delete-design: no design of the library open"); return; }
                    var png = item.PathOf(item.Png);
                    a.DeleteDesignCommand.Execute(null);
                    Check(!File.Exists(png), "delete-design: the picture is still there");
                    Check(a.Item?.Id != item.Id, "delete-design: the next design did not open");
                    Check(a.DeletedText.Length > 0, "delete-design: no Undo bar");
                    a.UndoDeleteCommand.Execute(null);
                    Check(File.Exists(png), "delete-design: Undo did not bring the picture back");
                    Check(a.Item?.Id == item.Id, "delete-design: Undo did not open the design again");
                    a.DeleteDesignCommand.Execute(null);   // shown with its bar
                }, DispatcherPriority.ContextIdle);
                break;
            case "type-tools":
                // the Type tools in Design Mode: point type (right to left, Arabic with a Latin word and digits), area type in a dragged
                // box, vertical type; the Control bar shows Character / Paragraph; the .ai keeps the texts; the Character panel opens
                Dispatcher.BeginInvoke(() =>
                {
                    var d = vm.Design;
                    vm.Go(d);
                    d.NewDocument("Type", 1400, 900, "white");
                    d.UseType("rtl");
                    Check(d.IsTypeMode && d.ShowTextBar, "type-tools: the Type tool did not come with its Control bar");
                    d.TextFont = "Arial";
                    d.TextSize = 60;
                    d.BeginTextAt(new Point(1250, 160), null, 1);
                    Check(d.EditingText != null, "type-tools: a click did not start a text");
                    d.CommitText("مرحبا NEURAINK 2026");
                    d.TextDigits = "hindi";
                    d.TextSize = 24;
                    d.BeginTextAt(new Point(700, 300), new Rect(700, 300, 600, 400), 1);
                    d.CommitText("هذا نص داخل مربع يلتف من تلقاء نفسه عندما يصل إلى حافة المربع، تمامًا مثل Illustrator. الرقم 123 بالأرقام الهندية.");
                    d.UseType("vertical");
                    d.TextDigits = "arabic";
                    d.TextSize = 40;
                    d.BeginTextAt(new Point(200, 250), null, 1);
                    d.CommitText("NEURAINK");
                    var texts = d.Ann.Segments.Where(x => x.TextObj != null).ToList();
                    Check(texts.Count == 3, $"type-tools: {texts.Count} texts instead of 3");
                    Check(texts.All(x => !TextLayout.Outline(x.TextObj!).IsEmpty()), "type-tools: a text has no outline");
                    Check(texts.Count == 3 && texts[0].TextObj!.Mode == "point" && texts[1].TextObj!.Mode == "area" && texts[2].TextObj!.Mode == "vertical", "type-tools: the kinds of type");
                    Check(texts.Count == 3 && TextLayout.Bounds(texts[1].TextObj!).Width <= 620, "type-tools: the area text did not wrap in its box");
                    var path = Path.Combine(Path.GetTempPath(), "neuraink-type-test.ai");
                    Check(d.WriteDocument(path) && DocumentFiles.ReadAi(path)?.Annotation?.Segments.Count(x => x.TextObj != null) == 3, "type-tools: the .ai did not keep the texts");
                    // one picked: the bar shows its settings
                    d.UseSelect();
                    d.Selection.Clear();
                    d.Selection.Add(texts[0]);
                    d.NotifyTextBar(); d.NotifyTextStyle();
                    Check(d.ShowTextBar && Math.Abs(d.TextSize - 60) < 0.01, "type-tools: the picked text's size is not shown");
                    d.UseType("rtl");
                    Dispatcher.BeginInvoke(() => { if (FindView(window) is { } view) view.OpenCharacterPanel(); }, DispatcherPriority.ApplicationIdle);
                }, DispatcherPriority.ContextIdle);
                break;
            case "type-editor":
                // NEURAINK's own editor: typed letters go straight into the text; a word picked and made bigger and red; the
                // harakat moved and coloured apart; kerning at the caret; Ctrl+Z; the font list open with its search
                Dispatcher.BeginInvoke(() =>
                {
                    var d = vm.Design;
                    vm.Go(d);
                    d.NewDocument("Editor", 1400, 900, "white");
                    d.UseType("rtl");
                    d.TextFont = "Arial";
                    d.TextSize = 54;
                    d.SetColor("#000000", false);
                    // the view takes the Design studio first (its events), then the click of the Type tool
                    Dispatcher.BeginInvoke(() =>
                    {
                    d.BeginTextAt(new Point(1250, 200), null, 1);
                    Dispatcher.BeginInvoke(() =>
                    {
                        var view = FindView(window);
                        var ed = view?.Editor;
                        Check(ed != null, "type-editor: no editor over the new text");
                        if (ed == null || d.EditingText?.TextObj is not { } t) return;
                        ed.Insert("بِسْمِ اللَّهِ NEURAINK 2026");
                        Check(t.Content == "بِسْمِ اللَّهِ NEURAINK 2026", $"type-editor: typed '{t.Content}'");
                        // the first word picked: bigger, red, its harakat higher and blue
                        ed.SetCaret(0, 6);
                        d.TextSize = 90;
                        d.SetColor("#C00000", false);
                        d.TextMarkYText = "6";
                        Check(TextRuns.StyleAt(t, 2).Size == 90 && TextRuns.StyleAt(t, 10).Size == 54, "type-editor: the size did not go to the picked word only");
                        Check(TextRuns.StyleAt(t, 2).Fill == "#C00000" && TextRuns.StyleAt(t, 10).Fill != "#C00000", "type-editor: the fill did not go to the picked word only");
                        Check(t.Spans is { Count: >= 2 }, "type-editor: the text has no runs");
                        Check(TextLayout.PiecesOf(t).Any(p => p.Fill == "#C00000"), "type-editor: no red piece drawn");
                        // the Latin word: tracking 200
                        int n = t.Content.IndexOf("NEURAINK", StringComparison.Ordinal);
                        ed.SetCaret(n + 8, n);
                        double before = TextLayout.Bounds(t).Width;
                        d.TextTrackingText = "200";
                        Check(TextLayout.Bounds(t).Width > before + 20, "type-editor: tracking did not widen the text");
                        // Ctrl+Z (the editor's own) takes the last typing back
                        ed.SetCaret(t.Content.Length);
                        ed.Insert("!");
                        Check(t.Content.EndsWith('!'), "type-editor: '!' not typed");
                        ed.Undo();
                        Check(!t.Content.EndsWith('!'), "type-editor: Ctrl+Z did not take '!' back");
                        ed.SetCaret(6, 0);
                        view!.OpenFontList();
                    }, DispatcherPriority.ApplicationIdle);
                    }, DispatcherPriority.ApplicationIdle);
                }, DispatcherPriority.ContextIdle);
                break;
            case "home":
                // Home: the recent works (designs of Knowledge Studio opened), in a grid; the sizes to start fast
                Dispatcher.BeginInvoke(() =>
                {
                    foreach (var it in vm.Library.Items.Take(4).Reverse()) vm.RememberPiece(it.Id);
                    vm.GoHomeCommand.Execute(null);
                    vm.Home.Refresh();
                    Check(vm.CurrentPage == vm.Home, "home: the Home screen is not shown");
                    Check(vm.Home.Works.Count >= 1, "home: no recent work listed");
                    Check(vm.Nav.All(n => n.Key != "Nav.Dashboard") && vm.LibrarySections.FirstOrDefault()?.Key == "dashboard", "home: the Dashboard is not the Library's first page");
                }, DispatcherPriority.ContextIdle);
                break;
            case "home-charcoal":
            case "home-light":
                // Home on another theme, with a light accent (the text and marks must still read): Charcoal / Light
                ThemeService.Apply(arg == "home-light" ? AppTheme.Light : AppTheme.Charcoal);
                ThemeService.ApplyAccent("#E6E6E6");
                Dispatcher.BeginInvoke(() =>
                {
                    foreach (var it in vm.Library.Items.Take(3).Reverse()) vm.RememberPiece(it.Id);
                    vm.GoHomeCommand.Execute(null);
                    vm.Home.Refresh();
                }, DispatcherPriority.ContextIdle);
                break;
            case "new-document-platforms":
                // File ▸ New Document: the Platforms tab (Instagram), the sizes in cm
                Dispatcher.BeginInvoke(() =>
                {
                    vm.Settings.DocUnit = "cm";
                    vm.Settings.DocPlatform = "Instagram";
                    // a size changed by hand (a platform changed it): its tile shows the dot and the new size
                    vm.Settings.DocOverrides["platforms/Instagram/Story"] = new DocPreset { Name = "Story", Width = 1080, Height = 1350, Unit = "px" };
                    var w = new Views.NewDocumentWindow(vm) { Owner = window };
                    w.Show();
                    w.ShowTab("platforms");
                }, DispatcherPriority.ContextIdle);
                break;
            case "dashboard":
                vm.Go(vm.Dashboard);
                Dispatcher.BeginInvoke(() => Check(vm.CurrentPage == vm.Dashboard && vm.SelectedNav?.Key == "Nav.Library", "dashboard: not shown as a page of the Library"), DispatcherPriority.ContextIdle);
                break;
            case "artboards":
                // Design Mode: two artboards (a layer each, named after them, the oldest on top); + beside the first puts one between
                // (the other moves along and becomes "… copy"); one below; a copy with what is on it; two picked and nudged; a text
                // copied with Alt + drag; a name Alt-dragged (the mouse's way); a picture pasted into the artboard in front and its
                // layer; Arrange; Shift-click in the Layers panel; a straight stroke with Shift; the .ai keeps it all, and where it was
                Dispatcher.BeginInvoke(() =>
                {
                    var d = vm.Design;
                    vm.Go(d);
                    d.NewDocument("Boards", 800, 560, "white", 2);
                    Check(d.Frames.Count == 2 && d.Ann.Layers.Count == 2, $"artboards: a new document of 2 artboards has {d.Frames.Count} artboards and {d.Ann.Layers.Count} layers");
                    Check(d.Ann.Layers[0].Name == d.Frames[0].Name && d.Ann.Layers[1].Name == d.Frames[1].Name, $"artboards: the layers are '{d.Ann.Layers[0].Name}', '{d.Ann.Layers[1].Name}', not the artboards' names in order");
                    d.CurrentFrame = 0;
                    d.DefaultColors();
                    d.SetColor("#C00000", stroke: false);
                    d.UseShape(ShapeBuilder.Rectangle);
                    d.AddShape(ShapeBuilder.Rectangle, d.ShapeFit(ShapeBuilder.Rectangle, new Point(100, 100), new Point(400, 300), false, false));
                    d.SetColor("#1F4E79", stroke: false);
                    d.UseShape(ShapeBuilder.Ellipse);
                    d.AddShape(ShapeBuilder.Ellipse, d.ShapeFit(ShapeBuilder.Ellipse, new Point(250, 200), new Point(600, 450), false, false));
                    Check(d.Ann.Segments.All(x => x.Layer == d.Frames[0].Layer), "artboards: what is drawn on Artboard 1 is not in its layer");
                    var second = d.Frames[1].Name;
                    d.CurrentFrame = 0;
                    d.AddFrame("right");
                    Check(d.Frames.Count == 3 && d.Frames[1].Name == second && d.Frames[1].X == 800 + AnnotateViewModel.FrameGap && d.Frames[2].Name == second + " copy" && d.Frames[2].X > d.Frames[1].X,
                        $"artboards: + beside Artboard 1 gave {string.Join(", ", d.Frames.Select(f => $"{f.Name}@{f.X}"))}");
                    d.AddFrame("down");
                    Check(d.Frames.Count == 4 && d.Frames.Any(f => f.Y >= 560 + AnnotateViewModel.FrameGap - 1), "artboards: + below did not add an artboard under");
                    int before = d.Ann.Segments.Count;
                    d.CopyFrame(0, new Vector(0, -(560 + AnnotateViewModel.FrameGap)), withContent: true);
                    var copy = d.Frames[^1];
                    Check(d.Frames.Count == 5 && d.Ann.Segments.Count == before + 2 && d.Ann.Layers.Count == 5 && d.Ann.Segments.Count(x => x.Layer == copy.Layer) == 2,
                        "artboards: the copy of Artboard 1 is not there with its two shapes in a layer of its own");
                    // two picked (Ctrl), nudged together with what is on them
                    d.PickFrame(0, false, false);
                    d.PickFrame(1, true, false);
                    double x0 = d.Frames[0].X, x1 = d.Frames[1].X;
                    d.NudgeFrames(new Vector(10, 0));
                    Check(d.PickedFrameCount == 2 && d.Frames[0].X == x0 + 10 && d.Frames[1].X == x1 + 10, "artboards: two picked artboards were not nudged together");
                    d.NudgeFrames(new Vector(-10, 0));
                    d.CurrentFrame = 0;
                    d.PickOnlyCurrentFrame();
                    // Arrange: the red rectangle of the copy to the front of its layer
                    var red = d.Ann.Segments.First(x => x.Fill == "#C00000" && x.Layer == copy.Layer);
                    d.UseSelect();
                    d.ClearSelection();
                    d.Selection.Add(red);
                    d.Arrange("front");
                    var inLayer = d.Ann.Segments.Where(x => x.Layer == red.Layer).ToList();
                    Check(inLayer.Count >= 2 && inLayer[^1] == red, "artboards: Bring to Front did not bring the rectangle to the front of its layer");
                    // Shift-click in the Layers panel: a run of rows picked
                    d.ClearSelection();
                    var items = d.LayerRows.Where(r => r.Kind == "item").ToList();
                    if (items.Count >= 3)
                    {
                        d.ClickRow(items[0], shift: false, ctrl: false);
                        d.ClickRow(items[2], shift: true, ctrl: false);
                        Check(d.Selection.Count == 3, $"artboards: Shift-click in the Layers panel picked {d.Selection.Count} instead of 3");
                    }
                    // a text copied with Alt + drag: the copy is picked (it is what the drag moves)
                    d.UseType("rtl");
                    d.BeginTextAt(new Point(700, 480), null, 1);
                    d.CommitText("سلام");
                    var text = d.Ann.Segments.LastOrDefault(x => x.TextObj != null);
                    if (text != null)
                    {
                        d.UseSelect();
                        d.ClearSelection();
                        d.Selection.Add(text);
                        d.DuplicateSelection();
                        Check(d.Selection.Count == 1 && d.Selection[0] != text && d.Selection[0].TextObj?.Content == "سلام", "artboards: Alt + drag did not pick the copy of the text");
                        d.ClearSelection();
                    }
                    else Check(false, "artboards: the text was not written");
                    // a picture copied in Windows, pasted (Ctrl+V): in the middle of the artboard in front, in its layer
                    d.CurrentFrame = 0;
                    var dv = new System.Windows.Media.DrawingVisual();
                    using (var dc = dv.RenderOpen()) { dc.DrawRectangle(System.Windows.Media.Brushes.Gold, null, new Rect(0, 0, 160, 100)); dc.DrawEllipse(System.Windows.Media.Brushes.SeaGreen, null, new Point(80, 50), 40, 40); }
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(160, 100, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(dv);
                    try { Clipboard.SetImage(bmp); } catch { }
                    d.PasteAny("center", new Point(5000, 5000));
                    var pic = d.Pictures.LastOrDefault();
                    Check(pic != null && pic.Data.Layer == d.Frames[0].Layer && d.FrameRects()[0].Contains(new Point(pic.Rect.X + pic.Rect.Width / 2, pic.Rect.Y + pic.Rect.Height / 2)),
                        "artboards: the picture was not pasted into the middle of Artboard 1 and its layer");
                    // a straight stroke with Shift (the hand wobbles; the stroke is a line of two points)
                    d.UseBrushCommand.Execute(null);
                    d.BeginStroke(new Point(120, 480), 1);
                    d.ExtendStroke(new Point(160, 470), 1, 0.5, straight: true);
                    d.ExtendStroke(new Point(260, 495), 1, 0.5, straight: true);
                    d.ExtendStroke(new Point(400, 470), 1, 0.5, straight: true);
                    d.EndStroke(false, 1);
                    var line = d.Ann.Segments.LastOrDefault(x => x.Kind == "stroke" && x.Brush != null);
                    Check(line?.Stroke?.Count == 2 && line.Fit?.Count == 1, "artboards: Shift did not draw a straight stroke of two points");
                    d.UseSelect();
                    Dispatcher.BeginInvoke(() =>
                    {
                        // a name Alt-dragged, the way the mouse does it (with the Selection tool): a copy
                        var view = FindView(window);
                        int n = d.Frames.Count;
                        view?.DragFrameName(0, new Vector(0, 2 * (560 + AnnotateViewModel.FrameGap) + 200), alt: true);
                        Check(d.Frames.Count == n + 1, $"artboards: Alt + drag on a name made {d.Frames.Count - n} copies instead of 1");
                        Check(d.FrameEditing, "artboards: the Selection tool on a name did not take the artboard (handles, Control bar)");
                        var path = Path.Combine(Path.GetTempPath(), "neuraink-boards.ai");
                        Check(d.WriteDocument(path) && DocumentFiles.ReadAi(path) is { Frames.Count: > 5, View: not null }, "artboards: the .ai did not keep the artboards and where the work was");
                        d.CurrentFrame = 0;
                        view?.FitNow();
                    }, DispatcherPriority.ApplicationIdle);
                }, DispatcherPriority.ContextIdle);
                break;
            case "eyedropper":
                // the Eyedropper: a stroke picked takes the look of another (fill, stroke, its weight, the nib); then its options
                Dispatcher.BeginInvoke(() =>
                {
                    var d = vm.Design;
                    vm.Go(d);
                    d.NewDocument("Eyedropper", 900, 600, "white", 1);
                    d.UseBrushCommand.Execute(null);
                    Segment Stroke(double y)
                    {
                        var p0 = new Point(150, y);
                        d.BeginStroke(p0, 1);
                        for (int j = 1; j <= 40; j++) d.ExtendStroke(p0 + new Vector(j * 14, Math.Sin(j / 4.0) * 40), 0.6, 0.5);
                        d.EndStroke(false, 1);
                        return d.Ann.Segments[^1];
                    }
                    var a = Stroke(200);
                    var b = Stroke(420);
                    a.Fill = "#E53935"; a.StrokeColor = "#1E88E5"; a.StrokeWidth = 4; a.Opacity = 0.8;
                    a.Brush = a.Brush!.Copy(); a.Brush.Size = 60; a.Brush.Angle = 30;
                    d.UseSelect();
                    d.Selection.Add(b);
                    d.UseEyedropper();
                    Check(d.Selection.Contains(b), "eyedropper: the picked stroke was let go when the tool was chosen");
                    Check(d.DropFrom(a), "eyedropper: nothing was taken");
                    Check(b.Fill == "#E53935" && b.StrokeColor == "#1E88E5" && b.StrokeWidth == 4 && b.Opacity == 0.8, $"eyedropper: the look was not given ({b.Fill} {b.StrokeColor} {b.StrokeWidth} {b.Opacity})");
                    Check(b.Brush is { Size: 60, Angle: 30 } && !ReferenceEquals(b.Brush, a.Brush), "eyedropper: the nib was not given");
                    // nothing picked: its colours become the ones to draw with
                    d.Selection.Clear();
                    d.DropFrom(a);
                    Check(d.FillHex == "#E53935" && d.StrokeHex == "#1E88E5", "eyedropper: the colours to draw with did not follow");
                    d.Selection.Add(b);
                    FindView(window)?.FitNow();
                    Dispatcher.BeginInvoke(() => new Views.EyedropperOptionsWindow(d.EyedropperOptions) { Owner = window }.Show(), DispatcherPriority.ApplicationIdle);
                }, DispatcherPriority.ContextIdle);
                break;

            case "perf":
                // speed: a big document (6 artboards, 300 brush strokes) — a move of the mouse before (every drawing worked out and
                // drawn again) and now (floating), artboards moved and copied, the lists made again, saved and read back
                Dispatcher.BeginInvoke(() =>
                {
                    var d = vm.Design;
                    vm.Go(d);
                    d.NewDocument("Speed", 1000, 700, "white", 6);
                    d.UseBrushCommand.Execute(null);
                    var rnd = new Random(7);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    using (d.Batch())
                    for (int f = 0; f < 6; f++)
                    {
                        var r = d.FrameRects()[f];
                        d.CurrentFrame = f;
                        for (int k = 0; k < 50; k++)
                        {
                            var p0 = new Point(r.X + 60 + rnd.NextDouble() * (r.Width - 200), r.Y + 60 + rnd.NextDouble() * (r.Height - 160));
                            d.BeginStroke(p0, 1);
                            for (int j = 1; j <= 40; j++) d.ExtendStroke(p0 + new Vector(j * 3, Math.Sin(j / 4.0) * 25), 0.5 + 0.5 * Math.Sin(j / 9.0), 0.5);
                            d.EndStroke(false, 1);
                        }
                    }
                    Perf($"perf: 300 strokes drawn in {sw.ElapsedMilliseconds} ms");
                    Dispatcher.BeginInvoke(() =>
                    {
                        Perf($"perf: the screen was free again {sw.ElapsedMilliseconds} ms after the start");
                        var view = FindView(window);
                        if (view == null) { Perf("perf: no Design view found"); return; }
                        double draw = view.MeasureDraw();
                        // a move of the mouse with every drawing picked, before (worked out + drawn again) and now (floating)
                        d.UseSelect();
                        d.ClearSelection();
                        d.Selection.AddRange(d.Ann.Segments);
                        d.BeginTransform();
                        var t = System.Diagnostics.Stopwatch.StartNew();
                        for (int i = 1; i <= 3; i++) { d.ApplyTransformNow(new System.Windows.Media.Matrix(1, 0, 0, 1, i, i)); view.MeasureDraw(); }
                        double before = t.Elapsed.TotalMilliseconds / 3;
                        t.Restart();
                        for (int i = 1; i <= 10; i++) { d.ApplyTransform(new System.Windows.Media.Matrix(1, 0, 0, 1, i, i)); }
                        double now = t.Elapsed.TotalMilliseconds / 10;
                        d.ApplyTransform(System.Windows.Media.Matrix.Identity);
                        d.EndTransform();
                        Perf($"perf: one mouse move, all 300 picked — before {before:0.0} ms, now {now:0.00} ms; a whole drawing {draw:0.0} ms");
                        Check(now < before, "perf: floating is not faster than working everything out");
                        // all the artboards moved together (with what is on them), then three copied
                        d.ClearSelection();
                        d.PickAllFrames();
                        t.Restart();
                        d.BeginFrameMove(0, withContent: true);
                        long fb = t.ElapsedMilliseconds; t.Restart();
                        for (int i = 1; i <= 10; i++) d.FrameMoveTo(new Vector(i * 3, 0));
                        double fm = t.Elapsed.TotalMilliseconds / 10; t.Restart();
                        d.EndFrameMove();
                        Perf($"perf: 6 artboards moved — taking them {fb} ms, each mouse move {fm:0.0} ms, letting go {t.ElapsedMilliseconds} ms");
                        d.CurrentFrame = 0;
                        d.PickOnlyCurrentFrame();
                        d.PickFrame(1, true, false);
                        d.PickFrame(2, true, false);
                        t.Restart();
                        d.CopyFrame(0, new Vector(0, 900), withContent: true);
                        Perf($"perf: 3 artboards with 150 strokes copied in {t.ElapsedMilliseconds} ms");
                        t.Restart();
                        d.Refresh();
                        Perf($"perf: lists made again (layers, drawings) in {t.ElapsedMilliseconds} ms");
                        var path = Path.Combine(Path.GetTempPath(), "neuraink-speed.ai");
                        t.Restart();
                        d.WriteDocument(path);
                        long first = t.ElapsedMilliseconds; t.Restart();
                        d.LastThumbs?.Join(60000);
                        long thumbs = t.ElapsedMilliseconds; t.Restart();
                        d.WriteDocument(path);
                        Perf($"perf: saved in {first} ms the first time, {t.ElapsedMilliseconds} ms again ({new FileInfo(path).Length / 1024} KB); the pictures for Home {thumbs} ms on their own thread");
                        d.LastThumbs?.Join(60000);
                        t.Restart();
                        var back = DocumentFiles.ReadAi(path);
                        Perf($"perf: read back in {t.ElapsedMilliseconds} ms");
                        Check(back?.Annotation?.Segments.Count == d.Ann.Segments.Count, "perf: the big document did not come back whole");
                        // opened (a new tab), then until the screen is free again (its first drawing done)
                        Services.PerfLog.Start();
                        System.Windows.Media.CompositionTarget.Rendering += FirstFrame;
                        void FirstFrame(object? _, EventArgs __) => Services.PerfLog.Frame();
                        t.Restart();
                        // as File ▸ Open does: the shapes made ahead on every core while the file is read
                        if (back?.Annotation?.Segments is { } bs) Services.StrokeGeometry.Warm(bs);
                        long warm = t.ElapsedMilliseconds;
                        if (back != null) d.OpenPackage(back, path);
                        long opened = t.ElapsedMilliseconds;
                        Dispatcher.BeginInvoke(() =>
                        {
                            System.Windows.Media.CompositionTarget.Rendering -= FirstFrame;
                            Perf($"perf: opened in {opened} ms (shapes made ahead {warm} ms), on the screen and free after {t.ElapsedMilliseconds} ms");
                            Perf("perf: opening step by step — " + Services.PerfLog.Stop());
                            FindView(window)?.FitNow();
                        }, DispatcherPriority.ApplicationIdle);
                    }, DispatcherPriority.Background);
                }, DispatcherPriority.ContextIdle);
                break;
            case "send-to-ks":
                // Send to Knowledge Studio: a copy of an artboard opens there with everything on it; the artboard stays
                Dispatcher.BeginInvoke(() =>
                {
                    var d = vm.Design;
                    vm.Go(d);
                    d.NewDocument("محمد", 900, 600, "white");
                    d.SetColor("#000000", stroke: false);
                    d.UseShape(ShapeBuilder.Ellipse);
                    d.AddShape(ShapeBuilder.Ellipse, d.ShapeFit(ShapeBuilder.Ellipse, new Point(200, 150), new Point(700, 450), false, false));
                    int frames = d.Frames.Count;
                    d.SendFramesToKnowledge();
                    Check(d.Frames.Count == frames, "send-to-ks: the artboard did not stay in Design Mode");
                    Check(vm.CurrentPage == vm.Annotate && vm.Annotate.Item?.IsArtboard == true && vm.Annotate.Ann.Segments.Count == 1, "send-to-ks: Knowledge Studio did not open the artboard with its shape");
                    Check(vm.Annotate.Ann.Segments.FirstOrDefault()?.Fill == "#000000", "send-to-ks: the shape did not keep its black");
                }, DispatcherPriority.ContextIdle);
                break;
            case "png-options":
                // PNG Options (like Illustrator's): white background by default, 300 ppi, the size in pixels shown
                Dispatcher.BeginInvoke(() =>
                {
                    var d = vm.Design;
                    vm.Go(d);
                    d.NewDocument("Png", 1000, 700, "white");
                    d.SetColor("#7C5CFF", stroke: false);
                    d.UseShape(ShapeBuilder.Star);
                    d.AddShape(ShapeBuilder.Star, d.ShapeFit(ShapeBuilder.Star, new Point(500, 350), new Point(500, 120), false, false));
                    vm.Settings.PngBackground = "white";
                    vm.Settings.PngPpi = 300;
                    Dispatcher.BeginInvoke(() => d.AskPngOptions(), DispatcherPriority.ApplicationIdle);
                }, DispatcherPriority.ContextIdle);
                break;
            case "letters-search":
                // the same header on the Letter library: a letter typed in the search box
                vm.Go(vm.LettersPage);
                Dispatcher.BeginInvoke(() => vm.LettersPage.Search = vm.Letters.Groups().FirstOrDefault()?.Letter ?? "م", DispatcherPriority.ContextIdle);
                break;
            case "library-move":
                // a piece copied to a new style folder, the undo bar; the style folder shown can be switched
                Dispatcher.BeginInvoke(() =>
                {
                    vm.Go(vm.LibraryPage);
                    var it = vm.Library.Items.FirstOrDefault();
                    if (it == null) return;
                    Directory.CreateDirectory(Path.Combine(vm.Database.LibraryRoot, "thuluth"));
                    vm.MovePieces([it], "thuluth", copy: true);
                }, DispatcherPriority.ContextIdle);
                break;
            case "compact":
                // the menu folded to its icons and the side panel folded: the picture takes the room
                vm.NavCollapsed = true;
                vm.Settings.SidePanelCollapsed = true;
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() => DemoBrush(vm.Annotate), DispatcherPriority.ContextIdle);
                break;
            case "library-add":
                // a picture added to the library (cleaned, traced to SVG, thumbnail, report row), then two pieces ticked
                Dispatcher.BeginInvoke(async () =>
                {
                    var src = vm.Library.Items.Select(i => vm.FullPath(i.Png)).FirstOrDefault(File.Exists);
                    if (src == null) return;
                    var dir = Path.Combine(Path.GetTempPath(), "neuraink-add");
                    Directory.CreateDirectory(dir);
                    var pic = Path.Combine(dir, "سامي (2).png");
                    File.Copy(src, pic, true);
                    vm.Go(vm.LibraryPage);
                    await vm.AddToLibrary(false, [pic], vm.Library.Folder, moveFiles: false, confirm: false);
                    foreach (var t in vm.LibraryPage.Tiles.Skip(1).Take(2)) t.IsSelected = true;
                }, DispatcherPriority.ContextIdle);
                break;
            case "brush-options-taper":
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    vm.Annotate.SetToolByKey(6);
                    var t = vm.Annotate.Tip.Copy();
                    t.AutoTaper = true;
                    new Views.BrushOptionsWindow(t, false) { Owner = window }.Show();
                }, DispatcherPriority.ContextIdle);
                break;
            case "brush-options":
                vm.Go(vm.Annotate);
                Dispatcher.BeginInvoke(() =>
                {
                    vm.Annotate.SetToolByKey(6);
                    new Views.BrushOptionsWindow(vm.Annotate.Tip.Copy(), false) { Owner = window }.Show();
                }, DispatcherPriority.ContextIdle);
                break;
            case "colorpicker":
                vm.Go(vm.SettingsPage);
                Dispatcher.BeginInvoke(() => new Views.ColorPickerWindow(System.Windows.Media.Color.FromRgb(0x7C, 0x5C, 0xFF)) { Owner = window }.Show(),
                    DispatcherPriority.ContextIdle);
                break;
        }
    }

    /// <summary>A check of the screenshot test: written to error.log (printed by the build) when it fails.</summary>
    /// <summary>A measure written to the log (the build shows it).</summary>
    private static void Perf(string what)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            File.AppendAllText(Path.Combine(SettingsStore.Folder, "error.log"), $"[{DateTime.Now:u}] PERF {what}\n");
        }
        catch { }
    }

    private static void Check(bool ok, string what)
    {
        if (ok) return;
        try
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            File.AppendAllText(Path.Combine(SettingsStore.Folder, "error.log"), $"[{DateTime.Now:u}] CHECK FAILED: {what}\n");
        }
        catch { }
    }

    private static void DemoSegments(AnnotateViewModel a)
    {
        if (a.Image is not { } img) return;
        double w = img.PixelWidth, h = img.PixelHeight;
        void Box(double x0, double y0, double x1, double y1)
        {
            a.Click(new Point(w * x0, h * y0), 1); a.Click(new Point(w * x1, h * y0), 1);
            a.Click(new Point(w * x1, h * y1), 1); a.Click(new Point(w * x0, h * y1), 1);
            a.CloseShape();
        }
        Box(0.70, 0.20, 0.95, 0.80);
        if (a.Tool == "entry") a.Click(new Point(w * 0.72, h * 0.6), 1);
        if (a.Tool == "exit") a.Click(new Point(w * 0.71, h * 0.62), 1);
        Box(0.45, 0.25, 0.70, 0.85);
        a.Click(new Point(w * 0.68, h * 0.62), 1);
        a.Click(new Point(w * 0.30, h * 0.30), 1);
        a.Click(new Point(w * 0.40, h * 0.30), 1);
        a.Click(new Point(w * 0.40, h * 0.50), 1);
    }

    private static void DemoBrush(AnnotateViewModel a)
    {
        if (a.Image is not { } img) return;
        double w = img.PixelWidth, h = img.PixelHeight;
        a.SetToolByKey(6);
        a.PictureOpacity = 45;
        a.BrushSize = Math.Max(8, w / 22);
        void Stroke(params (double x, double y)[] pts)
        {
            a.BeginStroke(new Point(w * pts[0].x, h * pts[0].y), 0);
            for (int i = 1; i < pts.Length; i++)
                for (int k = 1; k <= 12; k++)
                {
                    double t = k / 12.0;
                    var x = pts[i - 1].x + (pts[i].x - pts[i - 1].x) * t + Math.Sin(k * 2.1 + i) * 0.004;
                    var y = pts[i - 1].y + (pts[i].y - pts[i - 1].y) * t + Math.Cos(k * 1.7 + i) * 0.004;
                    a.ExtendStroke(new Point(w * x, h * y), 0, 0.5);
                }
            a.EndStroke(stay: false, zoom: 0.5);
        }
        Stroke((0.80, 0.30), (0.88, 0.45), (0.82, 0.62), (0.72, 0.70));
        a.StepLetter(1);   // a right click: the next letter
        Stroke((0.62, 0.35), (0.58, 0.55), (0.50, 0.68), (0.40, 0.70));
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            File.AppendAllText(Path.Combine(SettingsStore.Folder, "error.log"), $"[{DateTime.Now:u}] {e.Exception}\n\n");
        }
        catch { }
        MessageBox.Show(e.Exception.Message, "NEURAINK", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static Views.AnnotateView? FindView(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is Views.AnnotateView v) return v;
            if (FindView(c) is { } found) return found;
        }
        return null;
    }
}
