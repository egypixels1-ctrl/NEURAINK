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
        DrawOrder().Where(s => s.Stroke is { Count: > 0 } && s.Brush != null && !IsHidden(s))
                   .Select(s => new DocumentFiles.Shape(StrokeGeometry.Outline([s]), Math.Clamp(s.Opacity ?? 1, 0, 1))).ToList();

    /// <summary>
    /// File ▸ Export with something picked (Ctrl+A …): only the picked drawings, each in the colour of its letter as it shows on
    /// the artboard (to show how the letters were cut); with nothing picked, everything in black.
    /// </summary>
    private List<DocumentFiles.Shape> PickedShapes()
    {
        var picked = new HashSet<Segment>();
        if (IsSelectMode) picked.UnionWith(Selection);
        else if (SelectedStroke is { } s1) picked.Add(s1);
        return DrawOrder().Where(s => picked.Contains(s) && s.Stroke is { Count: > 0 } && s.Brush != null && !IsHidden(s))
                          .Select(s => new DocumentFiles.Shape(StrokeGeometry.Outline([s]), Math.Clamp(s.Opacity ?? 1, 0, 1), ColorOf(s))).ToList();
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
            DocumentFiles.SaveAi(path, ShownShapes(), ShownPictures(), Image.PixelWidth, Image.PixelHeight, Package());
            if (CurrentTab != null) CurrentTab.DocumentPath = path;
            _main.RememberFile(path);
            ShowToast(Loc.F("File.Saved", Path.GetFileName(path)));
            return true;
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return false; }
    }

    /// <summary>File ▸ Save As: the piece as a .ai document (Illustrator opens it; NEURAINK opens it live).</summary>
    public void SaveDocumentAs()
    {
        if (Item == null) { ShowToast(Loc.T("File.NothingOpen")); return; }
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Adobe Illustrator (*.ai)|*.ai", FileName = DocumentName() + ".ai", DefaultExt = ".ai",
            InitialDirectory = CurrentTab?.DocumentPath is { } dp ? Path.GetDirectoryName(dp) : Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        if (!SaveInPlace()) return;
        WriteDocument(d.FileName);
    }

    /// <summary>File ▸ Save: the work saved; a tab that came from (or went to) a .ai document writes it again.</summary>
    public void SaveDocument()
    {
        if (!SaveInPlace()) return;
        if (CurrentTab?.DocumentPath is { } path) WriteDocument(path);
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
    public void Export(string? format = null)
    {
        if (Item == null || Image == null) { ShowToast(Loc.T("File.NothingOpen")); return; }
        var picked = PickedShapes();
        var shapes = picked.Count > 0 ? picked : ShownShapes();
        if (shapes.Count == 0) { ShowToast(Loc.T("Pdf.Nothing")); return; }
        var formats = new[] { "png", "svg", "pdf" };
        var last = format ?? _main.Settings.ExportFormat;
        int index = Math.Max(0, Array.IndexOf(formats, last));
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Filter = $"PNG (×{ExportPngScale:0})|*.png|SVG|*.svg|PDF|*.pdf", FilterIndex = index + 1,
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
                case "png": DocumentFiles.SavePng(file, shapes, Image.PixelWidth, Image.PixelHeight, ExportPngScale); break;
                case "svg": DocumentFiles.SaveSvg(file, shapes, Image.PixelWidth, Image.PixelHeight); break;
                default: DocumentFiles.SaveAi(file, shapes, [], Image.PixelWidth, Image.PixelHeight, null); break;
            }
            ShowToast(Loc.F("File.Saved", Path.GetFileName(file)));
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
    }

    /// <summary>A NEURAINK document opened: it becomes an artboard (drawings, brushes, tarteesh, letters, pictures) in a new tab.</summary>
    public bool OpenPackage(NeurainkPackage pkg, string path)
    {
        if (_main.NewArtboard(pkg.Text, pkg.Width, pkg.Height) is not { } item || _main.Artboards.Get(item.Id) is not { } board) return false;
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
        _main.Artboards.Save(board);
        if (pkg.Annotation is { } ann)
        {
            ann.Id = item.Id;
            ann.Text = pkg.Text;
            _main.Annotations.Save(ann);
        }
        _main.LibraryPage.Reload();
        _main.OpenAnnotate(item.Id, newTab: true);
        if (CurrentTab != null) CurrentTab.DocumentPath = path;
        _main.RememberFile(path);
        return true;
    }

    /// <summary>A picture opened with File ▸ Open: a new artboard with it as its reference (named after it when the name is Arabic).</summary>
    public void OpenPictureAsArtboard(string file)
    {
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
}
