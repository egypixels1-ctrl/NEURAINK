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
    /// <summary>The drawings shown (hidden ones are not written, like hidden layers in Illustrator), each as its own shape.</summary>
    private List<Geometry> ShownShapes() =>
        DrawOrder().Where(s => s.Stroke is { Count: > 0 } && s.Brush != null && !IsHidden(s))
                   .Select(s => (Geometry)StrokeGeometry.Outline([s])).ToList();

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
            var pics = new List<DocumentFiles.Picture>();
            foreach (var p in Pictures.Where(p => p.Image != null && !p.Data.Hidden && !IsLayerHidden(p.Data.Layer)))
                pics.Add(new DocumentFiles.Picture(DocumentFiles.Jpeg(p.Image!), p.Image!.PixelWidth, p.Image.PixelHeight, p.Rect));
            // a library piece: its scan under the drawings, like a placed picture
            if (_board == null && Image != null)
                pics.Insert(0, new DocumentFiles.Picture(DocumentFiles.Jpeg(Image), Image.PixelWidth, Image.PixelHeight, new Rect(0, 0, Image.PixelWidth, Image.PixelHeight)));
            DocumentFiles.SaveAi(path, ShownShapes(), pics, _board?.RefOpacity ?? 0.35, Image.PixelWidth, Image.PixelHeight, Package());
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
        SaveInPlace();
        WriteDocument(d.FileName);
    }

    /// <summary>File ▸ Save: the work saved; a tab that came from (or went to) a .ai document writes it again.</summary>
    public void SaveDocument()
    {
        SaveInPlace();
        if (CurrentTab?.DocumentPath is { } path) WriteDocument(path);
    }

    /// <summary>File ▸ Export: PNG (×1, ×2, ×4, transparent), SVG or PDF of the drawings shown.</summary>
    public void Export(string format)
    {
        if (Item == null || Image == null) { ShowToast(Loc.T("File.NothingOpen")); return; }
        var shapes = ShownShapes();
        if (shapes.Count == 0) { ShowToast(Loc.T("Pdf.Nothing")); return; }
        double scale = 1;
        if (format == "png")
        {
            int pick = Views.ChoiceWindow.Ask(Loc.T("File.PngScale"), ["×1", "×2", "×4", Loc.T("Common.Cancel")], accent: 1, cancel: 3);
            if (pick < 0 || pick == 3) return;
            scale = pick switch { 1 => 2, 2 => 4, _ => 1 };
        }
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Filter = format.ToUpperInvariant() + "|*." + format, FileName = DocumentName() + "." + format, DefaultExt = "." + format,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (d.ShowDialog(Application.Current?.MainWindow) != true) return;
        try
        {
            switch (format)
            {
                case "png": DocumentFiles.SavePng(d.FileName, shapes, Image.PixelWidth, Image.PixelHeight, scale); break;
                case "svg": DocumentFiles.SaveSvg(d.FileName, shapes, Image.PixelWidth, Image.PixelHeight); break;
                default: PaperWriter.Pdf(d.FileName, shapes, Image.PixelWidth, Image.PixelHeight); break;
            }
            ShowToast(Loc.F("File.Saved", Path.GetFileName(d.FileName)));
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
