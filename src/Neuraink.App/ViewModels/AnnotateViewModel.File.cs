using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>File menu work of the piece in front: save as a .ai document, export PNG / SVG / PDF, open a document.</summary>
public sealed partial class AnnotateViewModel
{
    /// <summary>The drawings shown (hidden ones are not written, like hidden layers in Illustrator), each as its own shape with its opacity.</summary>
    private List<DocumentFiles.Shape> ShownShapes() =>
        DrawOrder().Where(s => (s.Stroke is { Count: > 0 } && s.Brush != null || IsText(s)) && !IsHidden(s))
                   .SelectMany(s => IsText(s) ? TextShapes(s) : new List<DocumentFiles.Shape> { IsDesign ? DesignShape(s) : new DocumentFiles.Shape(StrokeGeometry.OutlineOf(s), Math.Clamp(s.Opacity ?? 1, 0, 1)) }).ToList();

    /// <summary>A text written out: each run in its own fill (a word, a letter or the harakat coloured apart), the text's stroke round each.</summary>
    private List<DocumentFiles.Shape> TextShapes(Segment s)
    {
        var list = new List<DocumentFiles.Shape>();
        foreach (var (g, f) in TextLayout.PiecesOf(s.TextObj!))
        {
            var fill = f == null ? FillOf(s) : ParseHex(f);
            list.Add(new(g, Math.Clamp(s.Opacity ?? 1, 0, 1), fill, StrokeOf(s), StrokePxOf(s), fill == null));
        }
        return list;
    }

    /// <summary>Design Mode: a drawing with its own fill and stroke (the training never sees these colours).</summary>
    private DocumentFiles.Shape DesignShape(Segment s) =>
        new(s.TextObj is { } t ? TextLayout.Outline(t) : StrokeGeometry.OutlineOf(s), Math.Clamp(s.Opacity ?? 1, 0, 1) * Math.Clamp(s.Brush?.Opacity ?? 1, 0.05, 1),
            FillOf(s), StrokeOf(s), StrokePxOf(s), FillOf(s) == null);

    /// <summary>
    /// File ▸ Export with something picked (Ctrl+A …): only the picked drawings, each in the colour of its letter as it shows on
    /// the artboard (to show how the letters were cut); with nothing picked, everything in black.
    /// </summary>
    private List<DocumentFiles.Shape> PickedShapes()
    {
        var picked = new HashSet<Segment>();
        if (IsSelectMode) picked.UnionWith(Selection);
        else if (SelectedStroke is { } s1) picked.Add(s1);
        return DrawOrder().Where(s => picked.Contains(s) && (s.Stroke is { Count: > 0 } && s.Brush != null || IsText(s)) && !IsHidden(s))
                          .Select(s => IsDesign || IsText(s) ? DesignShape(s) : new DocumentFiles.Shape(StrokeGeometry.OutlineOf(s), Math.Clamp(s.Opacity ?? 1, 0, 1), ColorOf(s))).ToList();
    }

    /// <summary>The pictures shown, for the PDF part of a document (a library piece's own picture under them).</summary>
    private List<DocumentFiles.Picture> ShownPictures()
    {
        var pics = new List<DocumentFiles.Picture>();
        foreach (var p in Pictures.Where(p => p.Image != null && !p.Data.Hidden && !IsLayerHidden(p.Data.Layer)))
            pics.Add(new DocumentFiles.Picture(DocumentFiles.Jpeg(p.Image!), p.Image!.PixelWidth, p.Image.PixelHeight, p.Rect, PictureOpacityOf(p)));
        if (_board == null && Image != null)
            pics.Insert(0, new DocumentFiles.Picture(DocumentFiles.Jpeg(Image), Image.PixelWidth, Image.PixelHeight, new Rect(0, 0, Image.PixelWidth, Image.PixelHeight), Math.Clamp(_main.Settings.PictureOpacity, 0.05, 1)));
        return pics;
    }

    private string DocumentName() =>
        string.Join("_", (Ann.Text.Length > 0 ? Ann.Text : $"NEURAINK {Item?.Id}").Split(Path.GetInvalidFileNameChars()));

    /// <summary>The piece as a NEURAINK package (everything needed to open it live again).</summary>
    private NeurainkPackage Package()
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<Annotation>(System.Text.Json.JsonSerializer.Serialize(Ann))!;
        var pkg = new NeurainkPackage
        {
            Text = Ann.Text, Width = Image?.PixelWidth ?? 2000, Height = Image?.PixelHeight ?? 2000,
            RefOpacity = _board?.RefOpacity ?? 0.35, Annotation = copy,
            Design = IsDesign, Background = IsDesign ? _board?.Background : null,
            Frames = IsDesign ? _board?.Frames?.Select(f => f.Copy()).ToList() : null,
            View = IsDesign ? ViewNow() : null,
        };
        foreach (var p in Pictures)
        {
            try
            {
                if (!File.Exists(p.Data.File)) continue;
                pkg.Pictures.Add(new PackagePicture { Picture = p.Data.Copy(), Data = Convert.ToBase64String(File.ReadAllBytes(p.Data.File)), Ext = Path.GetExtension(p.Data.File) });
            }
            catch { }
        }
        return pkg;
    }

    /// <summary>Writes the .ai document of the piece in front.</summary>
    public bool WriteDocument(string path)
    {
        if (Item == null || Image == null) return false;
        try
        {
            StrokeGeometry.MakeOutlines(StrokeGeometry.OutlinesToMake(DrawOrder()));
            var shapes = ShownShapes();
            DocumentFiles.SaveAi(path, shapes, ShownPictures(), Image.PixelWidth, Image.PixelHeight, Package(), PageColor(), IsDesign ? FrameRects() : null);
            if (CurrentTab != null) CurrentTab.DocumentPath = path;
            if (IsDesign && _board != null && _board.DocumentPath != path) { _board.DocumentPath = path; SaveBoard(now: true); }
            WriteThumb(path, shapes);
            _main.RememberFile(path, IsDesign ? "design" : "knowledge");
            ShowToast(Loc.F("File.Saved", Path.GetFileName(path)));
            return true;
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return false; }
    }

    /// <summary>
    /// The document written in the background (Ctrl+S, Save As): what it holds is gathered here, then written while the work
    /// goes on; the bar under the top bar shows how far it is. Its pictures for Home are made after, when nothing else runs.
    /// </summary>
    public async Task<bool> WriteDocumentAsync(string path)
    {
        if (Item == null || Image == null) return false;
        _main.BeginWork(Loc.T("Work.Saving"));
        try
        {
            // the outlines worked out on every core while the screen goes on (the slowest part of a big document)
            var jobs = StrokeGeometry.OutlinesToMake(DrawOrder());
            if (jobs.Count > 0) await Task.Run(() => StrokeGeometry.MakeOutlines(jobs));
            var shapes = DocumentFiles.Frozen(ShownShapes());
            var pics = ShownPictures();
            // the document as it is now (the work may go on while it is written)
            var pkg = System.Text.Json.JsonSerializer.Deserialize<NeurainkPackage>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Package()))!;
            var page = PageColor();
            var frames = IsDesign ? FrameRects() : null;
            int w = Image.PixelWidth, h = Image.PixelHeight;
            _main.ReportWork(0.08);
            var progress = new Progress<double>(v => _main.ReportWork(0.08 + 0.9 * v));
            await Task.Run(() => DocumentFiles.SaveAi(path, shapes, pics, w, h, pkg, page, frames, progress));
            if (CurrentTab != null) CurrentTab.DocumentPath = path;
            if (IsDesign && _board != null && _board.DocumentPath != path) { _board.DocumentPath = path; SaveBoard(now: true); }
            _main.RememberFile(path, IsDesign ? "design" : "knowledge");
            _main.EndWork(Loc.F("Work.Saved", Path.GetFileName(path)));
            // the pictures for Home, when nothing else is running
            Application.Current?.Dispatcher.BeginInvoke(() => WriteThumb(path, shapes), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            return true;
        }
        catch (Exception ex)
        {
            _main.EndWork(null);
            Dialogs.Error(ex.Message);
            return false;
        }
    }

    /// <summary>Design Mode: the pictures placed on the artboard are part of the work (under the drawings, in a PNG).</summary>
    private List<DocumentFiles.Placed> PlacedPictures() => IsDesign
        ? Pictures.Where(p => p.Image != null && !p.Data.Hidden && !IsLayerHidden(p.Data.Layer)).Select(p => new DocumentFiles.Placed(p.Image!, p.Rect, PictureOpacityOf(p))).ToList()
        : new List<DocumentFiles.Placed>();

    /// <summary>PNG Options (like Illustrator's): resolution, smoothing, what is written (an artboard, all of them …), the background.</summary>
    public Views.PngOptionsWindow.Result? AskPngOptions(List<DocumentFiles.Shape>? all = null, List<DocumentFiles.Shape>? picked = null)
    {
        if (Image == null) return null;
        all ??= ShownShapes();
        picked ??= PickedShapes();
        var frames = HasFrames ? Frames.Select(f => (f.Name, new Rect(f.X, f.Y, Math.Max(1, f.W), Math.Max(1, f.H)))).ToList() : new List<(string, Rect)>();
        return Views.PngOptionsWindow.Ask(_main.Settings, all, picked, new Rect(0, 0, Image.PixelWidth, Image.PixelHeight), PlacedPictures(), frames,
            Math.Clamp(CurrentFrame, 0, Math.Max(0, frames.Count - 1)));
    }

    /// <summary>The middle of the view now (the view tells it), for a document saved.</summary>
    public Func<Point?>? ViewCenterOf { get; set; }

    private PackageView ViewNow()
    {
        var c = ViewCenterOf?.Invoke();
        return new PackageView
        {
            Frame = CurrentFrame, Zoom = CurrentTab?.Zoom ?? 0, CenterX = c?.X ?? 0, CenterY = c?.Y ?? 0, Layer = _currentLayer,
            Tool = IsArtboardMode ? "artboard" : IsSelectMode ? "select" : "",
        };
    }

    /// <summary>A document opened where its work was left.</summary>
    private void RestoreView(PackageView v)
    {
        if (HasFrames && Frames.Count > 0) CurrentFrame = Math.Clamp(v.Frame, 0, Frames.Count - 1);
        if (Ann.Layers.Any(l => l.Id == v.Layer)) { _currentLayer = v.Layer; SyncLayerSelection(); }
        if (CurrentTab != null && v.Zoom > 0)
        {
            CurrentTab.Zoom = v.Zoom;
            CurrentTab.Center = new Point(v.CenterX, v.CenterY);
        }
        if (v.Tool == "artboard") UseArtboard();
        else if (v.Tool == "select") UseSelect();
    }

    /// <summary>
    /// The pictures of a document on the Home screen, kept with the settings: the artboard in front when it was saved (its
    /// page, pictures, drawings and texts), and each artboard of it (Home turns through them).
    /// </summary>
    private void WriteThumb(string path, List<DocumentFiles.Shape>? shown = null)
    {
        try
        {
            if (Image == null) return;
            var file = HomeViewModel.ThumbPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var shapes = DocumentFiles.Frozen(shown ?? ShownShapes());
            // the pictures made on their own thread (the work goes on): what they need is fixed now
            var placed = PlacedPictures().Select(p => p with { Image = p.Image.IsFrozen ? p.Image : (BitmapSource)p.Image.GetCurrentValueAsFrozen() }).ToList();
            var bg = (IsDesign ? PageColor() : null) ?? Colors.White;
            var boxes = HasFrames ? FrameRects() : new List<Rect> { new(0, 0, Image.PixelWidth, Image.PixelHeight) };
            int cur = HasFrames ? Math.Clamp(CurrentFrame, 0, boxes.Count - 1) : 0;
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    var at = shapes.Select(x => { var b = x.Outline.Bounds; if (!b.IsEmpty && x.HasStroke) b.Inflate(x.StrokeWidth, x.StrokeWidth); return b; }).ToList();
                    void Write(string to, Rect box)
                    {
                        // only what reaches this artboard
                        var mine = boxes.Count == 1 ? shapes : shapes.Where((_, i) => at[i].IsEmpty || at[i].IntersectsWith(box)).ToList();
                        double scale = Math.Min(1, 600 / Math.Max(1, Math.Max(box.Width, box.Height)));
                        var bmp = DocumentFiles.RenderPng(mine, box, scale, bg, smooth: true, 96, placed);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(bmp));
                        using var fs = File.Create(to);
                        enc.Save(fs);
                    }
                    Write(file, boxes[cur]);
                    for (int i = 0; i < boxes.Count && boxes.Count > 1; i++) Write(HomeViewModel.PagePath(file, i), boxes[i]);
                    File.WriteAllText(Path.ChangeExtension(file, ".json"), $"{{\"count\":{boxes.Count},\"current\":{cur}}}");
                }
                catch { }
                finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            }) { IsBackground = true, Name = "thumbs" };
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
            LastThumbs = t;
        }
        catch { }
    }

    /// <summary>The speed test: the thread making the pictures for Home (to wait for it).</summary>
    internal System.Threading.Thread? LastThumbs { get; private set; }

    /// <summary>File ▸ Save As: the piece as a .ai document (Illustrator opens it; NEURAINK opens it live).</summary>
    public void SaveDocumentAs()
    {
        if (Item == null) { ShowToast(Loc.T("File.NothingOpen")); return; }
        if (IsDesign) { SaveDesignAsync(askPath: true); return; }
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Adobe Illustrator (*.ai)|*.ai", FileName = DocumentName() + ".ai", DefaultExt = ".ai",
            InitialDirectory = CurrentTab?.DocumentPath is { } dp ? Path.GetDirectoryName(dp) : Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        if (!SaveInPlace()) return;
        _ = WriteDocumentAsync(d.FileName);
    }

    /// <summary>File ▸ Save: the work saved; a tab that came from (or went to) a .ai document writes it again.</summary>
    public void SaveDocument()
    {
        if (IsDesign) { SaveDesignAsync(askPath: false); return; }
        if (!SaveInPlace()) return;
        if (CurrentTab?.DocumentPath is { } path) _ = WriteDocumentAsync(path);
    }

    /// <summary>File ▸ PNG size (×1, ×2, ×4) of File ▸ Export.</summary>
    public double ExportPngScale
    {
        get => _main.Settings.ExportPngScale;
        set { _main.Settings.ExportPngScale = value; _main.SaveSettings(); }
    }

    /// <summary>
    /// File ▸ Export (Ctrl+E): Windows' save window on the Desktop, named after the text; the format is picked in its "Save as
    /// type" list (PNG, SVG, PDF — the last one used comes first). A PNG has the size of File ▸ PNG size, transparent.
    /// </summary>
    public async void Export(string? format = null)
    {
        if (Item == null || Image == null) { ShowToast(Loc.T("File.NothingOpen")); return; }
        // the outlines worked out on every core first (the screen goes on meanwhile)
        var jobs = StrokeGeometry.OutlinesToMake(DrawOrder());
        if (jobs.Count > 0) await Task.Run(() => StrokeGeometry.MakeOutlines(jobs));
        var picked = PickedShapes();
        var shapes = picked.Count > 0 ? picked : ShownShapes();
        if (shapes.Count == 0 && !(IsDesign && Pictures.Count > 0)) { ShowToast(Loc.T("Pdf.Nothing")); return; }
        var formats = new[] { "png", "svg", "pdf" };
        var last = format ?? _main.Settings.ExportFormat;
        int index = Math.Max(0, Array.IndexOf(formats, last));
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "PNG|*.png|SVG|*.svg|PDF|*.pdf", FilterIndex = index + 1,
            FileName = DocumentName(), DefaultExt = "." + formats[index], AddExtension = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        var ext = Path.GetExtension(d.FileName).TrimStart('.').ToLowerInvariant();
        var fmt = formats.Contains(ext) ? ext : formats[Math.Clamp(d.FilterIndex - 1, 0, 2)];
        var file = formats.Contains(ext) ? d.FileName : d.FileName + "." + fmt;
        _main.Settings.ExportFormat = fmt;
        _main.SaveSettings();
        try
        {
            switch (fmt)
            {
                case "png":
                {
                    // PNG Options (like Illustrator's): resolution, smoothing, what is written, the background (white unless chosen)
                    var all = ShownShapes();
                    var placed = PlacedPictures();
                    if (AskPngOptions(all, picked) is not { } o) return;
                    _main.SaveSettings();
                    _main.BeginWork(Loc.T("Work.Exporting"));
                    int k = 0;
                    foreach (var (box, suffix) in o.Boxes)
                    {
                        // several artboards: a file each, named after its artboard (the bar shows how many are done)
                        var one = suffix == null ? file : Path.Combine(Path.GetDirectoryName(file) ?? "", $"{Path.GetFileNameWithoutExtension(file)} - {string.Join("_", suffix.Split(Path.GetInvalidFileNameChars()))}.png");
                        var bmp = DocumentFiles.RenderPng(o.PickedOnly ? picked : all, box, o.Scale, o.Background, o.Smooth, o.Ppi, o.PickedOnly ? null : placed);
                        bool lace = o.Interlaced;
                        await Task.Run(() =>
                        {
                            var enc = new PngBitmapEncoder { Interlace = lace ? PngInterlaceOption.On : PngInterlaceOption.Off };
                            enc.Frames.Add(BitmapFrame.Create(bmp));
                            using var fs = File.Create(one);
                            enc.Save(fs);
                        });
                        _main.ReportWork(++k / (double)o.Boxes.Count);
                    }
                    break;
                }
                case "svg": DocumentFiles.SaveSvg(file, shapes, Image.PixelWidth, Image.PixelHeight, HasFrames ? CurrentFrameRect : null); break;
                // a PDF: a page for each artboard (several picked: those), written in the background
                default:
                {
                    _main.BeginWork(Loc.T("Work.Exporting"));
                    var frozen = DocumentFiles.Frozen(shapes);
                    var pics = IsDesign && picked.Count == 0 ? ShownPictures() : new List<DocumentFiles.Picture>();
                    var page = IsDesign ? PageColor() : null;
                    var pages = HasFrames ? (PickedFrameCount > 1 ? PickedFrames().Select(i => FrameRects()[i]).ToList() : FrameRects()) : null;
                    int w = Image.PixelWidth, h = Image.PixelHeight;
                    var progress = new Progress<double>(v => _main.ReportWork(v));
                    await Task.Run(() => DocumentFiles.SaveAi(file, frozen, pics, w, h, null, page, pages, progress));
                    break;
                }
            }
            _main.EndWork(fmt == "svg" ? null : Loc.F("Work.Saved", Path.GetFileName(file)));
            ShowToast(Loc.F("File.Saved", Path.GetFileName(file)));
        }
        catch (Exception ex) { _main.EndWork(null); Dialogs.Error(ex.Message); }
    }

    /// <summary>A NEURAINK document opened: it becomes an artboard (drawings, brushes, tarteesh, letters, pictures) in a new tab.</summary>
    public bool OpenPackage(NeurainkPackage pkg, string path)
    {
        if (_main.NewArtboard(pkg.Text, pkg.Width, pkg.Height, IsDesign, pkg.Background) is not { } item || _main.Artboards.Get(item.Id) is not { } board) return false;
        Directory.CreateDirectory(_main.Artboards.PicturesFolder);
        int n = 0;
        foreach (var pp in pkg.Pictures)
        {
            try
            {
                var file = Path.Combine(_main.Artboards.PicturesFolder, $"{item.Id}_{++n}{(pp.Ext.StartsWith('.') ? pp.Ext : ".png")}");
                File.WriteAllBytes(file, Convert.FromBase64String(pp.Data));
                var data = pp.Picture.Copy();
                data.File = file;
                board.Pictures.Add(data);
            }
            catch { }
        }
        board.RefOpacity = pkg.RefOpacity;
        board.Frames = pkg.Frames?.Select(f => f.Copy()).ToList();
        if (IsDesign) board.DocumentPath = path;
        _main.Artboards.Save(board);
        if (pkg.Annotation is { } ann)
        {
            ann.Id = item.Id;
            ann.Text = pkg.Text;
            _main.Annotations.Save(ann);
        }
        _main.LibraryPage.Reload();
        if (IsDesign) { _main.Go(this); if (Tabs.Count == 0 && !NoTabs) RestoreTabs(); OpenInNewTab(item.Id); }
        else _main.OpenAnnotate(item.Id, newTab: true);
        if (CurrentTab != null) CurrentTab.DocumentPath = path;
        // Design Mode: where the work was when it was saved (the artboard, the zoom and place, the layer, the tool)
        if (IsDesign && pkg.View is { } v && Item?.Id == item.Id) RestoreView(v);
        // its pictures for Home: made again only when they are missing or older than the file (opening stays light)
        bool fresh = false;
        try { var th = HomeViewModel.ThumbPath(path); fresh = File.Exists(th) && File.GetLastWriteTimeUtc(th) >= File.GetLastWriteTimeUtc(path).AddSeconds(-5); } catch { }
        if (!fresh) Application.Current?.Dispatcher.BeginInvoke(() => WriteThumb(path), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        _main.RememberFile(path, IsDesign ? "design" : "knowledge");
        return true;
    }

    /// <summary>A picture opened with File ▸ Open: a new artboard with it as its reference (named after it when the name is Arabic).</summary>
    public void OpenPictureAsArtboard(string file)
    {
        if (IsDesign)
        {
            // Design Mode: a document of the picture's own size (pixels), with the picture on it
            var img = Images.Load(file);
            if (img == null) { Dialogs.Error(Loc.T("Board.BadPicture")); return; }
            NewDocument(Path.GetFileNameWithoutExtension(file), img.PixelWidth, img.PixelHeight, "white");
            if (_board != null) SetReference(file);
            return;
        }
        var name = Views.NewArtboardWindow.ArabicName(file);
        if (name.Length == 0)
        {
            if (NewArtboardDialog is null) return;
            var r = Views.NewArtboardWindow.Ask(file);
            if (r == null) return;
            if (_main.NewArtboard(r.Value.Text, r.Value.W, r.Value.H) is { } it) { OpenInNewTab(it.Id); if (r.Value.Picture is { } pf) SetReference(pf); }
            return;
        }
        if (_main.NewArtboard(name, 2000, 2000) is { } item) { OpenInNewTab(item.Id); SetReference(file); }
    }

    // ------------------------------------------------------------------ Design Mode documents
    /// <summary>The empty Design Mode: File ▸ New Document.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand] private void AskNewDocument() => _main.FileNewCommand.Execute(null);

    /// <summary>File ▸ New Document (Ctrl+N): a document of its own, opened in a new tab of Design Mode.</summary>
    public void NewDocument(string name, int width, int height, string background, int artboards = 1)
    {
        if (!IsDesign) { _main.Design.NewDocument(name, width, height, background, artboards); return; }
        if (Tabs.Count == 0 && !NoTabs) RestoreTabs();
        if (_main.NewArtboard(name.Trim().Length > 0 ? name.Trim() : Loc.T("Doc.Untitled"), width, height, design: true, background) is { } item)
        {
            OpenInNewTab(item.Id);
            // the first artboard and the first layer are one ("Artboard 1")
            if (Item?.Id == item.Id) LinkFirstFrame();
            // several artboards: side by side, each with its layer; the first stays in front
            for (int i = 1; i < artboards && Item?.Id == item.Id; i++) { CurrentFrame = i - 1; AddFrame("right"); }
            CurrentFrame = 0;
            if (CurrentTab != null) { CurrentTab.Undo.Clear(); CurrentTab.Redo.Clear(); }
            if (Item?.Id == item.Id && Frames.Count > 0 && Frames[0].Layer > 0) _currentLayer = Frames[0].Layer;
            if (artboards > 1) FrameAdded?.Invoke(0);
            LayersChanged?.Invoke();
        }
    }

    /// <summary>The page's colour in a saved document (null: transparent — no page drawn).</summary>
    private Color? PageColor()
    {
        if (!IsDesign) return Colors.White;
        var bg = _board?.Background ?? "white";
        if (bg == "transparent") return null;
        if (bg == "black") return Colors.Black;
        if (bg == "white") return Colors.White;
        return ParseHex(bg) ?? Colors.White;
    }

    /// <summary>
    /// Design Mode Ctrl+S: the document written to its .ai (where the user chose; asked the first time, or with Save As).
    /// False when the save window was cancelled.
    /// </summary>
    /// <summary>Ctrl+S / Save As in Design Mode: asked where (the first time), then written in the background.</summary>
    public async void SaveDesignAsync(bool askPath)
    {
        if (Item == null) return;
        Persist();
        if (DesignPath(askPath) is not { } path) return;
        var tab = CurrentTab;
        if (await WriteDocumentAsync(path) && tab != null) tab.IsDirty = false;
    }

    /// <summary>Where a Design Mode document is written: its own file, or one chosen (the first time, or Save As).</summary>
    private string? DesignPath(bool askPath)
    {
        var path = askPath ? null : CurrentTab?.DocumentPath ?? _board?.DocumentPath;
        if (path != null) return path;
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Adobe Illustrator (*.ai)|*.ai", FileName = DocumentName() + ".ai", DefaultExt = ".ai",
            InitialDirectory = CurrentTab?.DocumentPath is { } dp ? Path.GetDirectoryName(dp)
                : _main.Settings.RecentFiles.FirstOrDefault() is { } last && Path.GetDirectoryName(last) is { } dir && Directory.Exists(dir) ? dir
                : Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        return d.ShowDialog(Application.Current?.MainWindow) == true ? d.FileName : null;
    }

    public bool SaveDesign(bool askPath)
    {
        if (Item == null) return true;
        Persist();
        var path = askPath ? null : CurrentTab?.DocumentPath ?? _board?.DocumentPath;
        if (path == null)
        {
            var d = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Adobe Illustrator (*.ai)|*.ai", FileName = DocumentName() + ".ai", DefaultExt = ".ai",
                InitialDirectory = CurrentTab?.DocumentPath is { } dp ? Path.GetDirectoryName(dp)
                    : _main.Settings.RecentFiles.FirstOrDefault() is { } last && Path.GetDirectoryName(last) is { } dir && Directory.Exists(dir) ? dir
                    : Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            };
            if (d.ShowDialog(Application.Current?.MainWindow) != true) return false;
            path = d.FileName;
        }
        if (!WriteDocument(path)) return false;
        if (CurrentTab != null) CurrentTab.IsDirty = false;
        return true;
    }
}
