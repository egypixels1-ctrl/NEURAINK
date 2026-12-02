using System.Text.RegularExpressions;

namespace Neuraink.Core;

/// <summary>
/// The Gallery's folders are real folders of the style folder on the disk (Library\diwani\Gallery\Hall of fame …), kept in
/// step both ways: a folder made, renamed, moved or deleted in the program is made, renamed … on the disk, and what the user
/// does in Windows' Explorer is found again when the library is read.
/// <code>
/// Library\diwani\
///   report.csv                      one row per design; its paths are relative to the style folder
///   Gallery\
///     05147_محمد.png                the design's picture (what Explorer shows)
///     محمد (2).ai                   a design drawn in the program: its Illustrator document
///     .neuraink\                    hidden: thumbnails (and the SVG of older designs)
///     Hall of fame\ …
/// </code>
/// The older layout (clean_png\ svg\ thumbs\ ai\ next to report.csv) is moved into this one once.
/// </summary>
public static class LibraryFolders
{
    /// <summary>The hidden folder of each folder: thumbnails (and older SVGs).</summary>
    public const string DataDir = ".neuraink";
    public const string DefaultFolder = "Gallery";
    /// <summary>The folders of the older layout (never shown as folders of the Gallery).</summary>
    public static readonly string[] Legacy = ["clean_png", "svg", "thumbs", "ai"];
    private static readonly string[] PathColumns = ["clean_png", "svg", "thumb", "ai"];

    /// <summary>The folder part of a design's relative path ("Gallery/Hall of fame" for "Gallery/Hall of fame/05_x.png").</summary>
    public static string DirOf(string rel)
    {
        rel = (rel ?? "").Replace('\\', '/');
        int i = rel.LastIndexOf('/');
        if (i < 0) return "";
        var dir = rel[..i];
        // the older layout: clean_png/x.png is in the style folder itself
        foreach (var l in Legacy)
        {
            if (dir == l) return "";
            if (dir.EndsWith("/" + l, StringComparison.Ordinal)) return dir[..^(l.Length + 1)];
        }
        if (dir == DataDir) return "";
        if (dir.EndsWith("/" + DataDir, StringComparison.Ordinal)) return dir[..^(DataDir.Length + 1)];
        return dir;
    }

    /// <summary>The folder a folder is in ("Gallery" for "Gallery/Hall of fame", "" for "Gallery").</summary>
    public static string ParentOf(string dir)
    {
        dir = (dir ?? "").Replace('\\', '/').TrimEnd('/');
        int i = dir.LastIndexOf('/');
        return i < 0 ? "" : dir[..i];
    }

    public static string Join(string dir, string name) => string.IsNullOrEmpty(dir) ? name : dir.TrimEnd('/') + "/" + name;

    public static string Full(string styleRoot, string rel) =>
        Path.Combine(styleRoot, (rel ?? "").Replace('/', Path.DirectorySeparatorChar));

    private static bool Hidden(string name) => name.StartsWith('.') || Legacy.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The folders inside a folder of the Gallery (by name; the hidden and older ones left out).</summary>
    public static List<string> SubFolders(string styleRoot, string dir)
    {
        try
        {
            var full = Full(styleRoot, dir);
            if (!Directory.Exists(full)) return [];
            return Directory.EnumerateDirectories(full).Select(d => Path.GetFileName(d)!).Where(n => !Hidden(n))
                .Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch { return []; }
    }

    // ================================================================== the older layout, moved once
    /// <summary>
    /// A style folder whose report.csv was put in one of its folders by hand (e.g. everything moved into Gallery\): the
    /// report comes back up to the style folder, its paths now inside that folder. Returns the styles fixed.
    /// </summary>
    public static List<string> LiftReports(string libraryRoot)
    {
        var fixedStyles = new List<string>();
        try
        {
            if (!Directory.Exists(libraryRoot)) return fixedStyles;
            foreach (var style in Directory.EnumerateDirectories(libraryRoot))
            {
                if (File.Exists(Path.Combine(style, "report.csv"))) continue;
                var sub = Directory.EnumerateDirectories(style).FirstOrDefault(d => File.Exists(Path.Combine(d, "report.csv")));
                if (sub == null) continue;
                var prefix = Path.GetFileName(sub)! + "/";
                var rows = LibraryEditor.ReadRows(sub);
                if (rows.Count == 0) continue;
                var head = rows[0].Select(h => h.Trim().TrimStart('﻿')).ToList();
                foreach (var col in PathColumns.Select(c => head.IndexOf(c)).Where(c => c >= 0))
                    for (int r = 1; r < rows.Count; r++)
                        if (col < rows[r].Length && rows[r][col].Trim().Length > 0 && !Path.IsPathRooted(rows[r][col]))
                            rows[r][col] = prefix + rows[r][col].Replace('\\', '/');
                LibraryEditor.Write(style, rows);
                File.Move(Path.Combine(sub, "report.csv"), Path.Combine(style, "report.before-folders.csv"), overwrite: true);
                foreach (var extra in new[] { "report.html", "summary.json" })
                {
                    var f = Path.Combine(sub, extra);
                    if (File.Exists(f) && !File.Exists(Path.Combine(style, extra))) File.Move(f, Path.Combine(style, extra));
                }
                fixedStyles.Add(Path.GetFileName(style)!);
            }
        }
        catch { }
        return fixedStyles;
    }

    private static readonly Regex LegacyPath = new(@"^(?<pre>(?:.*/)?)(?<kind>clean_png|svg|thumbs|ai)/(?<file>[^/]+)$", RegexOptions.Compiled);

    /// <summary>Rows still in the older layout (clean_png\ …).</summary>
    public static bool NeedsMigration(string styleRoot) =>
        LibraryEditor.Column(styleRoot, "clean_png").Any(p => LegacyPath.IsMatch(p.Replace('\\', '/')));

    /// <summary>The SVG files of the older layout (asked before the move: kept or deleted).</summary>
    public static int CountSvgs(string styleRoot) =>
        LibraryEditor.Column(styleRoot, "svg").Count(p => p.Trim().Length > 0 && File.Exists(Full(styleRoot, p)));

    /// <summary>
    /// The older layout into folders: each design's picture (and .ai) into its folder (the style folder's own designs into
    /// Gallery\), its thumbnail (and its SVG, unless <paramref name="deleteSvgs"/>) into the folder's hidden .neuraink\. The
    /// report is copied first (report.before-folders.csv). Returns the designs moved.
    /// </summary>
    public static int Migrate(string styleRoot, bool deleteSvgs)
    {
        var rows = LibraryEditor.ReadRows(styleRoot);
        if (rows.Count == 0) return 0;
        var backup = Path.Combine(styleRoot, "report.before-folders.csv");
        if (!File.Exists(backup)) File.Copy(Path.Combine(styleRoot, "report.csv"), backup);
        var head = rows[0].Select(h => h.Trim().TrimStart('﻿')).ToList();
        var cols = PathColumns.ToDictionary(c => c, c => head.IndexOf(c));
        int moved = 0;
        for (int r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            bool any = false;
            foreach (var (name, col) in cols)
            {
                if (col < 0 || col >= row.Length) continue;
                var rel = row[col].Trim().Replace('\\', '/');
                var m = LegacyPath.Match(rel);
                if (!m.Success) continue;
                var pre = m.Groups["pre"].Value;
                if (pre.Length == 0) pre = DefaultFolder + "/";
                var file = m.Groups["file"].Value;
                var kind = m.Groups["kind"].Value;
                var from = Full(styleRoot, rel);
                if (kind == "svg" && deleteSvgs)
                {
                    try { if (File.Exists(from)) File.Delete(from); } catch { }
                    row[col] = "";
                    any = true;
                    continue;
                }
                var to = kind is "thumbs" or "svg" ? pre + DataDir + "/" + file : pre + file;
                var target = Full(styleRoot, to);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (kind is "thumbs" or "svg") HideData(Path.GetDirectoryName(target)!);
                    if (File.Exists(from) && !File.Exists(target)) File.Move(from, target);
                    if (File.Exists(target) || !File.Exists(from)) { row[col] = to; any = true; }
                }
                catch { }
            }
            // a thumbnail that was the picture itself (designs of artboards) follows it
            if (any) moved++;
        }
        LibraryEditor.Write(styleRoot, rows);
        foreach (var l in Legacy)
        {
            foreach (var d in new[] { Path.Combine(styleRoot, l), Path.Combine(styleRoot, DefaultFolder, l) })
                try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        }
        return moved;
    }

    public static void HideData(string dataDir)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            var info = new DirectoryInfo(dataDir);
            if (!info.Attributes.HasFlag(FileAttributes.Hidden)) info.Attributes |= FileAttributes.Hidden;
        }
        catch { }
    }

    // ================================================================== what the user did in Explorer, found again
    /// <summary>
    /// Designs moved by hand (in Explorer, or brought back from the Recycle Bin into another folder): found again by their
    /// file name, their thumbnail brought along into the hidden folder beside them. Returns the rows changed.
    /// </summary>
    public static int Sync(string styleRoot)
    {
        var rows = LibraryEditor.ReadRows(styleRoot);
        if (rows.Count < 2) return 0;
        var head = rows[0].Select(h => h.Trim().TrimStart('﻿')).ToList();
        int png = head.IndexOf("clean_png"), thumb = head.IndexOf("thumb"), svg = head.IndexOf("svg"), ai = head.IndexOf("ai");
        if (png < 0) return 0;
        Dictionary<string, List<string>>? index = null;
        Dictionary<string, List<string>> Index()
        {
            if (index != null) return index;
            index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in Directory.EnumerateFiles(styleRoot, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(styleRoot, f).Replace('\\', '/');
                    var name = Path.GetFileName(f);
                    if (!index.TryGetValue(name, out var l)) index[name] = l = [];
                    l.Add(rel);
                }
            }
            catch { }
            return index;
        }
        int changed = 0;
        for (int r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (png >= row.Length) continue;
            var rel = row[png].Trim().Replace('\\', '/');
            if (rel.Length == 0 || Path.IsPathRooted(rel) || File.Exists(Full(styleRoot, rel))) continue;
            // the picture is elsewhere: the first file of that name (not in a hidden folder)
            var found = Index().GetValueOrDefault(Path.GetFileName(rel))?.FirstOrDefault(p => !p.Split('/').Any(seg => seg == DataDir));
            if (found == null) continue;   // not on the disk (deleted, in the Recycle Bin): hidden until it comes back
            var dir = DirOf(found);
            row[png] = found;
            foreach (var col in new[] { thumb, svg })
            {
                if (col < 0 || col >= row.Length) continue;
                var old = row[col].Trim().Replace('\\', '/');
                if (old.Length == 0) continue;
                if (old == rel) { row[col] = found; continue; }   // the thumbnail is the picture itself
                var want = Join(Join(dir, DataDir), Path.GetFileName(old));
                var have = File.Exists(Full(styleRoot, old)) ? old : Index().GetValueOrDefault(Path.GetFileName(old))?.FirstOrDefault();
                if (have == null) continue;
                try
                {
                    if (have != want && !File.Exists(Full(styleRoot, want)))
                    {
                        HideData(Path.GetDirectoryName(Full(styleRoot, want))!);
                        File.Move(Full(styleRoot, have), Full(styleRoot, want));
                        have = want;
                    }
                }
                catch { }
                row[col] = have;
            }
            if (ai >= 0 && ai < row.Length && row[ai].Trim().Length > 0 && !File.Exists(Full(styleRoot, row[ai])))
            {
                var name = Path.GetFileName(row[ai].Replace('\\', '/'));
                var aiFound = Index().GetValueOrDefault(name)?.FirstOrDefault(p => DirOf(p) == dir) ?? Index().GetValueOrDefault(name)?.FirstOrDefault();
                if (aiFound != null) row[ai] = aiFound;
            }
            changed++;
        }
        if (changed > 0) LibraryEditor.Write(styleRoot, rows);
        return changed;
    }

    // ================================================================== folders made, renamed, moved in the program
    /// <summary>A new folder in a folder of the Gallery ("New folder", "New folder (2)" …); its relative path.</summary>
    public static string CreateFolder(string styleRoot, string dir, string name)
    {
        name = Clean(name);
        if (name.Length == 0) name = "New folder";
        var free = LibraryEditor.FreeName(name, n => Directory.Exists(Full(styleRoot, Join(dir, n))) || File.Exists(Full(styleRoot, Join(dir, n))));
        Directory.CreateDirectory(Full(styleRoot, Join(dir, free)));
        return Join(dir, free);
    }

    /// <summary>A name Windows takes for a folder (no \ / : * ? " &lt; &gt; |, not only dots or spaces).</summary>
    public static string Clean(string name) =>
        string.Join("_", (name ?? "").Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim().Trim('.').Trim();

    /// <summary>A folder renamed (on the disk and in the report). Returns its new relative path, or null when the name is taken.</summary>
    public static string? RenameFolder(string styleRoot, string dir, string newName)
    {
        newName = Clean(newName);
        if (newName.Length == 0 || Hidden(newName)) return null;
        var parent = ParentOf(dir);
        var to = Join(parent, newName);
        if (string.Equals(to, dir, StringComparison.Ordinal)) return dir;
        var fullTo = Full(styleRoot, to);
        bool caseOnly = string.Equals(to, dir, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (Directory.Exists(fullTo) || File.Exists(fullTo))) return null;
        if (caseOnly)
        {
            var tmp = Full(styleRoot, dir) + ".renaming";
            Directory.Move(Full(styleRoot, dir), tmp);
            Directory.Move(tmp, fullTo);
        }
        else Directory.Move(Full(styleRoot, dir), fullTo);
        RewritePrefix(styleRoot, dir, to);
        return to;
    }

    /// <summary>A folder moved into another one (dragged onto it). Returns its new relative path, or null.</summary>
    public static string? MoveFolder(string styleRoot, string dir, string targetDir)
    {
        if (dir.Length == 0 || targetDir == dir || targetDir.StartsWith(dir + "/", StringComparison.Ordinal) || ParentOf(dir) == targetDir) return null;
        var name = Path.GetFileName(dir);
        var free = LibraryEditor.FreeName(name, n => Directory.Exists(Full(styleRoot, Join(targetDir, n))));
        var to = Join(targetDir, free);
        Directory.CreateDirectory(Full(styleRoot, targetDir));
        Directory.Move(Full(styleRoot, dir), Full(styleRoot, to));
        RewritePrefix(styleRoot, dir, to);
        return to;
    }

    /// <summary>The report's paths of a folder that moved (and of everything inside it).</summary>
    public static void RewritePrefix(string styleRoot, string from, string to)
    {
        var rows = LibraryEditor.ReadRows(styleRoot);
        if (rows.Count < 2) return;
        var head = rows[0].Select(h => h.Trim().TrimStart('﻿')).ToList();
        var cols = PathColumns.Select(c => head.IndexOf(c)).Where(c => c >= 0).ToList();
        bool changed = false;
        for (int r = 1; r < rows.Count; r++)
            foreach (var c in cols)
            {
                if (c >= rows[r].Length) continue;
                var v = rows[r][c].Replace('\\', '/');
                if (v.StartsWith(from + "/", StringComparison.Ordinal)) { rows[r][c] = to + v[from.Length..]; changed = true; }
            }
        if (changed) LibraryEditor.Write(styleRoot, rows);
    }

    /// <summary>
    /// Designs moved into a folder (dragged onto it, or cut and pasted): their picture, .ai, thumbnail and SVG go with them.
    /// Returns how many moved.
    /// </summary>
    public static int MoveDesigns(string styleRoot, IReadOnlyCollection<int> ids, string targetDir)
    {
        var rows = LibraryEditor.ReadRows(styleRoot);
        if (rows.Count < 2) return 0;
        var head = rows[0].Select(h => h.Trim().TrimStart('﻿')).ToList();
        int idCol = head.IndexOf("id");
        var cols = PathColumns.ToDictionary(c => c, c => head.IndexOf(c));
        Directory.CreateDirectory(Full(styleRoot, targetDir));
        int moved = 0;
        for (int r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (idCol < 0 || idCol >= row.Length || !int.TryParse(row[idCol], out var id) || !ids.Contains(id)) continue;
            if (cols["clean_png"] is var pc && pc >= 0 && pc < row.Length && DirOf(row[pc]) == targetDir) continue;
            var done = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, col) in cols)
            {
                if (col < 0 || col >= row.Length) continue;
                var rel = row[col].Trim().Replace('\\', '/');
                if (rel.Length == 0 || Path.IsPathRooted(rel)) continue;
                if (done.TryGetValue(rel, out var already)) { row[col] = already; continue; }   // the thumbnail is the picture
                bool data = name is "thumb" or "svg";
                var folder = data ? Join(targetDir, DataDir) : targetDir;
                var file = Path.GetFileName(rel);
                var to = Join(folder, file);
                try
                {
                    var from = Full(styleRoot, rel);
                    if (!File.Exists(from)) continue;
                    if (data) HideData(Full(styleRoot, folder));
                    if (File.Exists(Full(styleRoot, to)))
                    {
                        var stem = Path.GetFileNameWithoutExtension(file);
                        var ext = Path.GetExtension(file);
                        to = Join(folder, LibraryEditor.FreeName(stem, n => File.Exists(Full(styleRoot, Join(folder, n + ext)))) + ext);
                    }
                    File.Move(from, Full(styleRoot, to));
                    row[col] = to;
                    done[rel] = to;
                }
                catch { }
            }
            moved++;
        }
        LibraryEditor.Write(styleRoot, rows);
        return moved;
    }

    /// <summary>How many designs are in a folder and the folders inside it.</summary>
    public static int CountIn(IEnumerable<LibraryItem> items, string dir) =>
        items.Count(i => i.Dir == dir || i.Dir.StartsWith(dir + "/", StringComparison.Ordinal));
}
