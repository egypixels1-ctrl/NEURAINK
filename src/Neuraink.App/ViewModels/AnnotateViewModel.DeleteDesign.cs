using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neuraink.App.Services;
using Neuraink.Core;

namespace Neuraink.App.ViewModels;

/// <summary>
/// Knowledge Studio's Delete (Shift+Delete): the design open goes from the library — its picture, thumbnail and .ai to the
/// Recycle Bin, its letters out of the letter library — and the next design opens at once. No question: a bar says
/// "Deleted · Undo" for a few seconds (the files wait aside until then, so Undo brings everything back as it was).
/// </summary>
public sealed partial class AnnotateViewModel
{
    /// <summary>"Deleted «محمد» · Undo" (empty: no bar).</summary>
    [ObservableProperty] private string _deletedText = "";

    private sealed record HeldDesign(int Id, List<(string From, string Held)> Files, Annotation? Ann);
    private HeldDesign? _held;
    private System.Windows.Threading.DispatcherTimer? _heldTimer;

    private string HoldDir => Path.Combine(_main.Database.Root, ".neuraink-deleted");

    [RelayCommand]
    private void DeleteDesign()
    {
        if (Item == null || IsDesign) return;
        var item = Item;
        // an artboard of one's own (not a design of the library): asked first, like the library's Delete
        if (item.Id >= ArtboardStore.FirstId && !item.IsAi)
        {
            if (_main.DeletePieces([item])) OpenNext(item.Id);
            return;
        }
        FlushDeleted();
        var files = new List<string>();
        foreach (var rel in new[] { item.Png, item.Svg, item.Thumb, item.Ai }.Distinct())
            if (!string.IsNullOrWhiteSpace(rel) && item.PathOf(rel) is { } f && File.Exists(f)) files.Add(f);
        var ann = _main.Annotations.Load(item.Id);
        var held = new List<(string, string)>();
        try
        {
            Directory.CreateDirectory(HoldDir);
            _main.QuietWatch(30);
            foreach (var f in files)
            {
                var to = Path.Combine(HoldDir, $"{item.Id}_{held.Count}_{Path.GetFileName(f)}");
                if (File.Exists(to)) File.Delete(to);
                File.Move(f, to);
                held.Add((f, to));
            }
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); return; }
        // its letters leave the letter library; its segmentation waits with the files
        _main.Letters.RemoveSource(item.Id);
        if (ann != null) _main.Annotations.Delete(item.Id);
        if (CurrentTab != null) CurrentTab.IsDirty = false;
        _held = new HeldDesign(item.Id, held, ann);
        DeletedText = Loc.F("Ann.Deleted", item.Text);
        _heldTimer?.Stop();
        _heldTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _heldTimer.Tick += (_, _) => FlushDeleted();
        _heldTimer.Start();
        int id = item.Id;
        OpenNext(id);
        Forget([id]);
        _main.RefreshLibrary();
        _main.RefreshCounts();
    }

    /// <summary>The bar's Undo: the files back where they were, its segmentation and letters again, and the design open.</summary>
    [RelayCommand]
    private void UndoDelete()
    {
        if (_held is not { } h) return;
        _heldTimer?.Stop();
        _held = null;
        DeletedText = "";
        try
        {
            _main.QuietWatch(30);
            foreach (var (from, at) in h.Files)
                if (File.Exists(at)) { Directory.CreateDirectory(Path.GetDirectoryName(from)!); File.Move(at, from, overwrite: true); }
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
        _main.RefreshLibrary();
        if (h.Ann != null)
        {
            _main.Annotations.Save(h.Ann);
            if (_main.GetItem(h.Id) is { } item && h.Ann.State is "done" or "partial")
                LetterExporter.Export(item, h.Ann, item.PathOf(item.Png), _main.Letters, _main.StyleLabelOf(item));
        }
        _main.RefreshCounts();
        OpenInNewTab(h.Id);
    }

    /// <summary>The bar gone (or the next Delete, or the program closing): the files go to the Recycle Bin.</summary>
    public void FlushDeleted()
    {
        _heldTimer?.Stop();
        DeletedText = "";
        if (_held is not { } h) return;
        _held = null;
        try
        {
            var left = h.Files.Select(f => f.Held).Where(File.Exists).ToList();
            if (left.Count > 0) RecycleBin.Send(left);
        }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
    }
}
