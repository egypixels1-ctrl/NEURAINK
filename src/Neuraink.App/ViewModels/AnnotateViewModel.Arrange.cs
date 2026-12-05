using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// Object ▸ Arrange (like Illustrator's): what is picked brought to the front of its layer, a step forward, a step backward,
/// sent to the back, or into the layer chosen in the Layers panel. Inside a group the order changes inside the group; a whole
/// group picked moves as one; several layers: each in its own. And the clipboard of Windows: a picture copied anywhere is
/// pasted onto the artboard; what is copied here goes there too (as a picture, for other programs).
/// </summary>
public sealed partial class AnnotateViewModel
{
    /// <summary>The order of the drawings changed (front, forward, backward, back) — "front" | "forward" | "backward" | "back".</summary>
    public void Arrange(string how)
    {
        if (Item == null || !HasSelection) return;
        Checkpoint();
        bool changed = false;
        foreach (var layer in Selection.Select(s => s.Layer).Distinct().ToList())
        {
            var inLayer = Selection.Where(s => s.Layer == layer).ToList();
            // all picked in one group (not the whole group): their order inside it
            var groups = inLayer.Select(s => s.Group).Distinct().ToList();
            bool insideGroup = groups.Count == 1 && groups[0] is int g0 && Ann.Segments.Count(s => s.Layer == layer && s.Group == g0) > inLayer.Count;
            var scope = Ann.Segments.Where(s => s.Layer == layer && (!insideGroup || s.Group == groups[0])).ToList();
            changed |= ArrangeIn(scope, insideGroup, how);
        }
        // the pictures: their own order in their layer
        if (_board != null && PictureSelection.Count > 0)
            foreach (var layer in PictureSelection.Select(p => p.Data.Layer).Distinct().ToList())
            {
                var scope = _board.Pictures.Where(p => p.Layer == layer).ToList();
                var units = scope.Select(p => new List<RefPicture> { p }).ToList();
                var picked = PictureSelection.Select(p => p.Data).ToHashSet();
                if (!Reorder(units, u => picked.Contains(u[0]), how)) continue;
                var slots = _board.Pictures.Select((p, i) => (p, i)).Where(x => x.p.Layer == layer).Select(x => x.i).ToList();
                var flat = units.SelectMany(u => u).ToList();
                for (int k = 0; k < slots.Count; k++) _board.Pictures[slots[k]] = flat[k];
                Pictures.Sort((a, b) => _board.Pictures.IndexOf(a.Data).CompareTo(_board.Pictures.IndexOf(b.Data)));
                SaveBoard(now: true);
                NotifyReference();
                changed = true;
            }
        if (CurrentTab != null && changed) CurrentTab.IsDirty = true;
        Refresh();
        LayersChanged?.Invoke();
    }

    /// <summary>The drawings of one layer (or one group) in a new order; the others keep their places in the list.</summary>
    private bool ArrangeIn(List<Segment> scope, bool insideGroup, string how)
    {
        // the units: a whole group (outside a group) moves as one; a drawing alone is its own unit
        var units = new List<List<Segment>>();
        var byGroup = new Dictionary<int, List<Segment>>();
        foreach (var s in scope)
        {
            if (!insideGroup && s.Group is int g)
            {
                if (!byGroup.TryGetValue(g, out var u)) { u = []; byGroup[g] = u; units.Add(u); }
                u.Add(s);
            }
            else units.Add([s]);
        }
        if (!Reorder(units, u => u.Any(Selection.Contains), how)) return false;
        var slots = Ann.Segments.Select((s, i) => (s, i)).Where(x => scope.Contains(x.s)).Select(x => x.i).ToList();
        var flat = units.SelectMany(u => u).ToList();
        for (int k = 0; k < slots.Count && k < flat.Count; k++) Ann.Segments[slots[k]] = flat[k];
        return true;
    }

    /// <summary>Picked units to the front (the end of the list), a step forward, a step backward, or to the back.</summary>
    private static bool Reorder<T>(List<T> units, Func<T, bool> picked, string how)
    {
        var before = units.ToList();
        switch (how)
        {
            case "front":
            {
                var moved = units.Where(picked).ToList();
                units.RemoveAll(u => picked(u));
                units.AddRange(moved);
                break;
            }
            case "back":
            {
                var moved = units.Where(picked).ToList();
                units.RemoveAll(u => picked(u));
                units.InsertRange(0, moved);
                break;
            }
            case "forward":
                for (int i = units.Count - 2; i >= 0; i--)
                    if (picked(units[i]) && !picked(units[i + 1])) (units[i], units[i + 1]) = (units[i + 1], units[i]);
                break;
            case "backward":
                for (int i = 1; i < units.Count; i++)
                    if (picked(units[i]) && !picked(units[i - 1])) (units[i], units[i - 1]) = (units[i - 1], units[i]);
                break;
        }
        return !before.SequenceEqual(units);
    }

    /// <summary>Whether Arrange can move what is picked that way (the menu greys out the rest).</summary>
    public bool CanArrange(string how)
    {
        if (Item == null || !HasSelection) return false;
        foreach (var layer in Selection.Select(s => s.Layer).Distinct())
        {
            var scope = Ann.Segments.Where(s => s.Layer == layer).ToList();
            bool front = how is "front" or "forward";
            // already at the very top (or bottom) of its layer: nothing to do
            var picked = scope.Where(Selection.Contains).ToList();
            var rest = scope.Where(s => !Selection.Contains(s)).ToList();
            if (rest.Count == 0) continue;
            int last = scope.IndexOf(picked[^1]), first = scope.IndexOf(picked[0]);
            if (front && scope.Skip(first).Any(s => !Selection.Contains(s) && !(s.Group != null && picked.Any(p => p.Group == s.Group)))) return true;
            if (!front && scope.Take(last + 1).Any(s => !Selection.Contains(s) && !(s.Group != null && picked.Any(p => p.Group == s.Group)))) return true;
        }
        return PictureSelection.Count > 0 && _board != null && _board.Pictures.Count > 1;
    }

    /// <summary>Send to Current Layer: what is picked goes to the layer chosen in the Layers panel, on top of it.</summary>
    public void SendToCurrentLayer()
    {
        if (Item == null || !HasSelection) return;
        int layer = CurrentLayerId;
        if (Selection.All(s => s.Layer == layer) && PictureSelection.All(p => p.Data.Layer == layer)) return;
        Checkpoint();
        var moved = Ann.Segments.Where(Selection.Contains).ToList();
        foreach (var s in moved) Ann.Segments.Remove(s);
        foreach (var s in moved) { s.Layer = layer; s.Group = null; }
        Ann.Segments.AddRange(moved);
        foreach (var p in PictureSelection) p.Data.Layer = layer;
        if (PictureSelection.Count > 0) { SaveBoard(now: true); NotifyReference(); }
        if (CurrentTab != null) CurrentTab.IsDirty = true;
        Refresh();
        LayersChanged?.Invoke();
    }

    public bool CanSendToCurrentLayer => HasSelection && (Selection.Any(s => s.Layer != CurrentLayerId) || PictureSelection.Any(p => p.Data.Layer != CurrentLayerId));

    // ================================================================== the clipboard of Windows
    /// <summary>What NEURAINK puts on the clipboard with a copy (so a paste knows it is its own).</summary>
    private const string ClipFormat = "NEURAINK.Copy";
    private static string _clipStamp = "";

    /// <summary>A copy here goes to Windows' clipboard too: a mark (pasted here: the drawings themselves) and a PNG for other programs.</summary>
    private void CopyToWindows()
    {
        try
        {
            _clipStamp = Guid.NewGuid().ToString("N");
            var data = new DataObject();
            data.SetData(ClipFormat, _clipStamp);
            var shapes = PickedShapes();
            if (shapes.Count > 0)
            {
                var box = DocumentFiles.BoundsOf(shapes);
                box.Inflate(4, 4);
                double scale = Math.Min(2, 4000 / Math.Max(1, Math.Max(box.Width, box.Height)));
                var bmp = DocumentFiles.RenderPng(shapes, box, scale, Colors.White, smooth: true);
                data.SetImage(bmp);
                using var ms = new MemoryStream();
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                enc.Save(ms);
                data.SetData("PNG", new MemoryStream(ms.ToArray()));
            }
            Clipboard.SetDataObject(data, copy: true);
        }
        catch { }
    }

    /// <summary>The clipboard holds NEURAINK's own copy (the drawings are pasted, not a picture of them).</summary>
    private static bool ClipboardIsOurs()
    {
        try { return Clipboard.ContainsData(ClipFormat) && Clipboard.GetData(ClipFormat) as string == _clipStamp; }
        catch { return false; }
    }

    /// <summary>A picture on Windows' clipboard (copied in a browser, Photoshop, a screenshot, or picture files copied in Explorer).</summary>
    public static bool ClipboardHasPicture()
    {
        try
        {
            if (ClipboardIsOurs()) return false;
            if (Clipboard.ContainsImage() || Clipboard.ContainsData("PNG")) return true;
            if (Clipboard.ContainsFileDropList()) return Clipboard.GetFileDropList().Cast<string>().Any(PieceImporter.IsPicture);
        }
        catch { }
        return false;
    }

    /// <summary>Ctrl+V with a picture copied elsewhere: it is placed on the artboard (in the middle of the view), picked.</summary>
    public bool PastePicture(Point? at)
    {
        if (!ClipboardHasPicture()) return false;
        if (_board == null) { ShowToast(Loc.T("Board.PlaceOnArtboard")); return true; }
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().Where(PieceImporter.IsPicture).ToList();
                if (files.Count > 0) { DropPictures(files, at ?? new Point(_board.Width / 2, _board.Height / 2)); return true; }
            }
            BitmapSource? img = null;
            // a PNG keeps its transparency (browsers and Photoshop put one); else the plain picture
            if (Clipboard.ContainsData("PNG") && Clipboard.GetData("PNG") is MemoryStream png)
                img = BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            img ??= Clipboard.GetImage();
            if (img == null) return false;
            var folder = _main.Artboards.PicturesFolder;
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"Pasted {DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(img));
            using (var fs = File.Create(file)) enc.Save(fs);
            // Design Mode: the middle of the artboard in front, into its layer; bigger than it: made to fit (90 %)
            var center = PasteCenter();
            SetReference(file, center ?? at);
            if (Pictures.LastOrDefault() is { } p)
            {
                p.Data.Name = Loc.T("Paste.Picture");
                if (center is { } c) FitInFrame(p, c);
            }
            SaveBoard(now: true);
            LayersChanged?.Invoke();
            if (CurrentTab != null) CurrentTab.IsDirty = true;
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
        return true;
    }

    /// <summary>Paste of the menu and Ctrl+V: a picture copied elsewhere, else what was copied here (Design Mode: on the artboard in front).</summary>
    public void PasteAny(string mode, Point? viewCenter)
    {
        if (mode == "center" && PastePicture(viewCenter)) return;
        if (mode == "inplace" && PastePicture(null)) return;
        if (mode == "center" && PasteCenter() is { } c) viewCenter = c;
        Paste(mode, viewCenter);
    }

    /// <summary>A picture pasted on an artboard: in its middle, made smaller when it is bigger than 90 % of it.</summary>
    private void FitInFrame(PlacedPicture p, Point center)
    {
        if (p.Image == null || !HasFrames) return;
        var fr = CurrentFrameRect;
        if (p.Image.PixelWidth <= 0 || p.Image.PixelHeight <= 0) return;
        // its true size when it fits; else as big as 90 % of the artboard
        p.Data.Scale = Math.Min(1, Math.Min(fr.Width * 0.9 / p.Image.PixelWidth, fr.Height * 0.9 / p.Image.PixelHeight));
        double w, h;
        w = p.Image.PixelWidth * p.Data.Scale; h = p.Image.PixelHeight * p.Data.Scale;
        p.Data.X = center.X - w / 2;
        p.Data.Y = center.Y - h / 2;
        NotifyReference();
    }

    public bool CanPasteAny => CanPaste || ClipboardHasPicture();
}
