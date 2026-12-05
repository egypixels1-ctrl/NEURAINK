using System.Text;

namespace Neuraink.Core;

/// <summary>One usable piece of the library (a row of report.csv made by tools/diwani_triage.py).</summary>
public sealed class LibraryItem
{
    public int Id { get; init; }
    public string Text { get; set; } = "";
    public string File { get; init; } = "";
    public string Status { get; init; } = "";
    public string Tier { get; init; } = "";
    public string Png { get; init; } = "";
    public string Svg { get; init; } = "";
    public string Thumb { get; init; } = "";
    public int Freq { get; set; }
    /// <summary>library (a piece of the triage library) or artboard (written directly on a white artboard).</summary>
    public string Source { get; init; } = "library";
    public bool IsArtboard => Source == "artboard";
    /// <summary>The library folder the piece belongs to (Library\&lt;style&gt;); its file paths are relative to it.</summary>
    public string Folder { get; set; } = "";
    /// <summary>The style of the piece: the name of its library folder (diwani, thuluth …).</summary>
    public string Style => Path.GetFileName(Folder.TrimEnd('\\', '/'));
    /// <summary>A file of the piece as a full path (artboard paths are full already).</summary>
    public string PathOf(string relative) =>
        string.IsNullOrEmpty(relative) ? "" : Path.IsPathRooted(relative) ? relative
            : Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
    public int Words => Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
    /// <summary>A piece written on an artboard and saved into the library: its .ai document (relative to the style folder).</summary>
    public string Ai { get; init; } = "";
    public bool IsAi => Ai.Length > 0;
    /// <summary>The .ai copy of a drawing made over another design of the library: that design's id (it opens instead); 0 otherwise.</summary>
    public int SourceId { get; init; }
    /// <summary>The folder of the design in the Gallery, relative to its style folder ("" = the style folder itself; "Gallery/Hall of fame").</summary>
    public string Dir => LibraryFolders.DirOf(Png);
}

/// <summary>Reads the library folder (report.csv + clean_png / svg / thumbs).</summary>
public sealed class Library
{
    public static readonly string[] UsableStatuses = ["clean", "needs_cleaning", "inverted"];

    public string Folder { get; }
    public IReadOnlyList<LibraryItem> Items { get; }
    public bool Found { get; }

    /// <summary>
    /// The designs as one sees them: an .ai copy of a brush drawing made over another design is not a design of its own (that
    /// design shows its "ai" mark instead), unless the design it was drawn over is gone.
    /// </summary>
    public IReadOnlyList<LibraryItem> Designs { get; }

    /// <summary>The designs that have a brush drawing over them kept as an .ai copy beside them.</summary>
    public IReadOnlySet<int> Drawn { get; }

    private readonly Dictionary<int, LibraryItem> _byId;

    /// <summary>Designs whose picture is not on the disk (in the Recycle Bin, moved away) are left out (set by the program; tests read every row).</summary>
    public static bool HideMissing { get; set; }

    public Library(string folder)
    {
        Folder = folder ?? "";
        var items = new List<LibraryItem>();
        var report = Path.Combine(Folder, "report.csv");
        Found = System.IO.File.Exists(report);
        if (Found)
        {
            try { items = Parse(System.IO.File.ReadAllText(report, Encoding.UTF8)); }
            catch { Found = false; }
        }
        foreach (var i in items) i.Folder = Folder;
        if (HideMissing) items = items.Where(i => System.IO.File.Exists(i.PathOf(i.Png))).ToList();
        var freq = items.GroupBy(i => i.Text).ToDictionary(g => g.Key, g => g.Count());
        foreach (var i in items) i.Freq = freq[i.Text];
        Items = items;
        _byId = items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        Drawn = items.Where(i => i.SourceId > 0 && _byId.ContainsKey(i.SourceId)).Select(i => i.SourceId).ToHashSet();
        Designs = items.Where(i => !(i.SourceId > 0 && _byId.ContainsKey(i.SourceId))).ToList();
    }

    public LibraryItem? Get(int id) => _byId.GetValueOrDefault(id);

    public string FullPath(string relative) =>
        string.IsNullOrEmpty(relative) ? "" : Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    public static List<LibraryItem> Parse(string csv)
    {
        var rows = Csv.Read(csv);
        if (rows.Count == 0) return [];
        var head = rows[0].Select((h, i) => (h.Trim().TrimStart('﻿'), i)).ToDictionary(x => x.Item1, x => x.i);
        string Get(string[] r, string k) => head.TryGetValue(k, out var i) && i < r.Length ? r[i] : "";
        var list = new List<LibraryItem>();
        foreach (var r in rows.Skip(1))
        {
            var status = Get(r, "status");
            var png = Get(r, "clean_png");
            if (!UsableStatuses.Contains(status) || string.IsNullOrWhiteSpace(png)) continue;
            if (!int.TryParse(Get(r, "id"), out var id)) continue;
            list.Add(new LibraryItem
            {
                Id = id, Text = Get(r, "text").Trim(), File = Get(r, "file"), Status = status, Tier = Get(r, "tier"),
                Png = png.Replace('\\', '/'), Svg = Get(r, "svg").Replace('\\', '/'), Thumb = Get(r, "thumb").Replace('\\', '/'),
                Ai = Get(r, "ai").Replace('\\', '/'),
                SourceId = int.TryParse(Get(r, "source"), out var src) ? src : 0,
            });
        }
        return list;
    }
}

/// <summary>
/// Adds and removes pieces of a library folder (report.csv + clean_png\ svg\ thumbs\): the rows keep the columns of the
/// triage report; ids continue after the largest id of the report (every row, usable or not).
/// </summary>
public static class LibraryEditor
{
    public static readonly string[] Header = ["id", "file", "folder", "status", "text", "tier", "width", "height", "duplicate_of", "similar_to", "clean_png", "svg", "thumb", "note"];

    /// <summary>The text of a piece from its file name, like the triage: no numbers, (2), Latin letters, brackets or kashida.</summary>
    public static string CleanName(string stem)
    {
        var s = stem ?? "";
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\(\s*\d+\s*\)", " ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[\]\[~_\-.,،]+", " ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[0-9\u0660-\u0669]+", " ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"[A-Za-z]+", " ");
        s = s.Replace("ـ", "");
        return System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>A file-name-safe base: 00042_محمد.</summary>
    public static string BaseName(int id, string text)
    {
        var safe = string.Join("_", (text ?? "").Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        return safe.Length > 0 ? $"{id:00000}_{safe}" : $"{id:00000}";
    }

    /// <summary>"text" when it is free, else "text (2)", "text (3)" … the first free one.</summary>
    public static string FreeName(string text, Func<string, bool> taken)
    {
        if (!taken(text)) return text;
        for (int n = 2; n < 100000; n++)
        {
            var name = $"{text} ({n})";
            if (!taken(name)) return name;
        }
        return $"{text} ({Guid.NewGuid():N})";
    }

    /// <summary>Changes the cells of a piece's row (by column name; a missing column is added). False when there is no such row.</summary>
    public static bool UpdateRow(string folder, int id, IReadOnlyDictionary<string, string> values)
    {
        var rows = ReadRows(folder);
        if (rows.Count == 0) return false;
        var head = rows[0].Select(h => h.Trim().TrimStart('\uFEFF')).ToList();
        int idCol = head.IndexOf("id");
        if (idCol < 0) return false;
        int at = rows.FindIndex(1, r => idCol < r.Length && int.TryParse(r[idCol], out var v) && v == id);
        if (at < 0) return false;
        foreach (var k in values.Keys.Where(k => !head.Contains(k)).ToList())
        {
            head.Add(k);
            for (int i = 1; i < rows.Count; i++) rows[i] = [.. rows[i], .. Enumerable.Repeat("", head.Count - rows[i].Length)];
        }
        rows[0] = [.. head];
        string[] row = rows[at].Length < head.Count ? [.. rows[at], .. Enumerable.Repeat("", head.Count - rows[at].Length)] : rows[at];
        foreach (var (k, v) in values) row[head.IndexOf(k)] = v;
        rows[at] = row;
        Write(folder, rows);
        return true;
    }

    public static List<string[]> ReadRows(string folder)
    {
        var f = Path.Combine(folder, "report.csv");
        return System.IO.File.Exists(f) ? Csv.Read(System.IO.File.ReadAllText(f, Encoding.UTF8)) : [];
    }

    /// <summary>The next free id (after every row of the report and every id already <paramref name="used"/>, e.g. kept segmentations).</summary>
    public static int NextId(string folder, IEnumerable<int>? used = null)
    {
        var rows = ReadRows(folder);
        int max = 0;
        if (rows.Count > 0)
        {
            int col = Array.FindIndex(rows[0], h => h.Trim().TrimStart('\uFEFF') == "id");
            if (col < 0) col = 0;
            foreach (var r in rows.Skip(1))
                if (col < r.Length && int.TryParse(r[col], out var v) && v > max && v < ArtboardStore.FirstId) max = v;
        }
        foreach (var u in used ?? []) if (u > max && u < ArtboardStore.FirstId) max = u;
        return max + 1;
    }

    /// <summary>Adds a row (by column name); the report is created with the triage header when missing.</summary>
    public static void AddRow(string folder, IReadOnlyDictionary<string, string> values)
    {
        Directory.CreateDirectory(folder);
        var rows = ReadRows(folder);
        if (rows.Count == 0) rows.Add([.. Header]);
        var head = rows[0].Select(h => h.Trim().TrimStart('\uFEFF')).ToList();
        // a column the report does not have yet (e.g. "hash") is added at its end
        foreach (var k in values.Keys.Where(k => !head.Contains(k)).ToList())
        {
            head.Add(k);
            for (int i = 1; i < rows.Count; i++) rows[i] = [.. rows[i], .. Enumerable.Repeat("", head.Count - rows[i].Length)];
        }
        rows[0] = [.. head];
        rows.Add(head.Select(h => values.TryGetValue(h, out var v) ? v : "").ToArray());
        Write(folder, rows);
    }

    /// <summary>The row of a piece by column name (null when the report has no such id).</summary>
    public static Dictionary<string, string>? GetRow(string folder, int id)
    {
        var rows = ReadRows(folder);
        if (rows.Count == 0) return null;
        var head = rows[0].Select(h => h.Trim().TrimStart('\uFEFF')).ToArray();
        int col = Array.IndexOf(head, "id");
        if (col < 0) return null;
        var r = rows.Skip(1).FirstOrDefault(x => col < x.Length && int.TryParse(x[col], out var v) && v == id);
        if (r == null) return null;
        var d = new Dictionary<string, string>();
        for (int i = 0; i < head.Length; i++) d[head[i]] = i < r.Length ? r[i] : "";
        return d;
    }

    /// <summary>Every id of a report (usable or not).</summary>
    public static IEnumerable<int> Ids(string folder)
    {
        var rows = ReadRows(folder);
        if (rows.Count == 0) yield break;
        int col = Array.FindIndex(rows[0], h => h.Trim().TrimStart('\uFEFF') == "id");
        if (col < 0) yield break;
        foreach (var r in rows.Skip(1))
            if (col < r.Length && int.TryParse(r[col], out var v)) yield return v;
    }

    /// <summary>The values of one column (e.g. the content hashes of the pieces added by NEURAINK).</summary>
    public static IEnumerable<string> Column(string folder, string name)
    {
        var rows = ReadRows(folder);
        if (rows.Count == 0) yield break;
        int col = Array.FindIndex(rows[0], h => h.Trim().TrimStart('\uFEFF') == name);
        if (col < 0) yield break;
        foreach (var r in rows.Skip(1))
            if (col < r.Length && r[col].Length > 0) yield return r[col];
    }

    /// <summary>Removes the rows of these ids; returns how many were removed.</summary>
    public static int RemoveRows(string folder, IReadOnlyCollection<int> ids)
    {
        var rows = ReadRows(folder);
        if (rows.Count == 0) return 0;
        int col = Array.FindIndex(rows[0], h => h.Trim().TrimStart('\uFEFF') == "id");
        if (col < 0) return 0;
        int before = rows.Count;
        rows = rows.Take(1).Concat(rows.Skip(1).Where(r => !(col < r.Length && int.TryParse(r[col], out var v) && ids.Contains(v)))).ToList();
        if (rows.Count == before) return 0;
        Write(folder, rows);
        return before - rows.Count;
    }

    public static void Write(string folder, List<string[]> rows)
    {
        var sb = new StringBuilder();
        rows[0] = rows[0].Select(h => h.TrimStart('\uFEFF')).ToArray();
        foreach (var r in rows) sb.Append(string.Join(",", r.Select(Csv.Quote))).Append("\r\n");
        var f = Path.Combine(folder, "report.csv");
        var tmp = f + ".tmp";
        System.IO.File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));   // with BOM: Excel reads Arabic
        System.IO.File.Move(tmp, f, overwrite: true);
    }
}

/// <summary>Minimal RFC 4180 reader (quotes, commas and new lines inside quotes).</summary>
public static class Csv
{
    public static string Quote(string v)
    {
        v ??= "";
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    public static List<string[]> Read(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': quoted = true; break;
                case ',': row.Add(cell.ToString()); cell.Clear(); break;
                case '\r': break;
                case '\n':
                    row.Add(cell.ToString()); cell.Clear();
                    if (row.Count > 1 || row[0].Length > 0) rows.Add([.. row]);
                    row.Clear();
                    break;
                default: cell.Append(c); break;
            }
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add([.. row]); }
        return rows;
    }
}
