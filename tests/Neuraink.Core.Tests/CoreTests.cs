using Neuraink.Core;

public class ArabicTests
{
    private static string Forms(string text) =>
        string.Join(" ", Arabic.Letters(text).Select(c => c.Ch + ":" + Arabic.FormKey(c.Form)));

    [Fact]
    public void Muhammad() =>
        Assert.Equal("م:initial ح:medial م:medial د:final", Forms("محمد"));

    [Fact]
    public void NonJoiningLetters() =>
        Assert.Equal("ا:isolated ح:initial م:medial د:final", Forms("احمد"));

    [Fact]
    public void WordsAndTashkeel()
    {
        var l = Arabic.Letters("عَبْد الله");
        Assert.Equal(7, l.Count);
        Assert.Equal(0, l[2].Word);
        Assert.Equal(1, l[3].Word);
        Assert.Equal(LetterForm.Isolated, l[3].Form);   // ا
        Assert.Equal(LetterForm.Final, l[6].Form);      // ه
    }

    [Fact]
    public void EntryAndExit()
    {
        var l = Arabic.Letters("محمد");
        Assert.False(l[0].NeedsEntry); Assert.True(l[0].NeedsExit);
        Assert.True(l[3].NeedsEntry); Assert.False(l[3].NeedsExit);
    }

    [Fact]
    public void CodeRoundTrip() => Assert.Equal("م", Arabic.FromCode(Arabic.Code("م")));
}

public class LibraryTests
{
    private const string Report =
        "﻿id,file,folder,status,text,tier,width,height,duplicate_of,similar_to,clean_png,svg,thumb,note\n" +
        "1,Gallery\\محمد.jpg,Gallery,clean,محمد,,800,800,,,clean_png/00001_محمد.png,svg/00001_محمد.svg,thumbs/00001_محمد.jpg,\n" +
        "2,\"Gallery\\ابتسام, الغالية.jpg\",Gallery,needs_cleaning,ابتسام الغالية,hall_of_fame,800,800,,,clean_png\\00002_x.png,,,\n" +
        "3,Gallery\\a.jpg,Gallery,complex,a,,1,1,,,,,,\n" +
        "4,Gallery\\محمد 2.jpg,Gallery,inverted,محمد,,800,800,,,clean_png/00004_محمد.png,,,\n";

    [Fact]
    public void ParsesUsableRows()
    {
        var items = Library.Parse(Report);
        Assert.Equal(3, items.Count);
        Assert.Equal("Gallery\\ابتسام, الغالية.jpg", items[1].File);
        Assert.Equal("clean_png/00002_x.png", items[1].Png);
        Assert.Equal(2, items[1].Words);
    }

    [Fact]
    public void Frequencies()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neuraink-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "report.csv"), Report);
        var lib = new Library(dir);
        Assert.True(lib.Found);
        Assert.Equal(2, lib.Get(1)!.Freq);
        Assert.Equal(1, lib.Get(2)!.Freq);
    }

    [Fact]
    public void AnnotationRoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neuraink-test-" + Guid.NewGuid().ToString("N"));
        var store = new AnnotationStore(Path.Combine(dir, "annotations"));
        store.Save(new Annotation
        {
            Id = 7, Text = "محمد", State = "done",
            Segments = [new Segment { Kind = "letter", Chip = 0, Letter = "م", Form = "initial", Points = [[1, 2], [3, 4], [5, 6]], Exit = [3, 3] }],
        });
        var again = new AnnotationStore(Path.Combine(dir, "annotations"));
        Assert.Equal("done", again.State(7));
        var a = again.Load(7)!;
        Assert.Equal("م", a.Segments[0].Letter);
        Assert.Equal(3, a.Segments[0].Points.Count);
        Assert.Contains("محمد", File.ReadAllText(Path.Combine(dir, "annotations", "00007.json")));
    }

    [Fact]
    public void ReadsBrowserVersionFormat()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neuraink-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "annotations"));
        File.WriteAllText(Path.Combine(dir, "annotations", "01513.json"),
            "{\"text\":\"سيما\",\"state\":\"done\",\"segments\":[{\"kind\":\"letter\",\"chip\":0,\"letter\":\"س\",\"form\":\"initial\",\"points\":[[100,50],[250,50],[250,300]],\"entry\":null,\"exit\":[240,200]}],\"id\":1513}");
        var store = new AnnotationStore(Path.Combine(dir, "annotations"));
        Assert.Equal("done", store.State(1513));
        Assert.Equal(new[] { 240.0, 200.0 }, store.Load(1513)!.Segments[0].Exit);
    }
}

public class DatabaseTests
{
    private static string Temp() => Path.Combine(Path.GetTempPath(), "neuraink-db-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void CreatesOnlyWhatIsMissing()
    {
        var root = Temp();
        Directory.CreateDirectory(Path.Combine(root, "Letters"));
        File.WriteAllText(Path.Combine(root, "Letters", "keep.txt"), "x");
        var db = new NeurainkDatabase(root);
        Assert.Contains("Library\\", db.Missing());
        Assert.DoesNotContain("Letters\\", db.Missing());
        db.CreateMissing();
        Assert.True(db.IsComplete);
        Assert.Equal("x", File.ReadAllText(Path.Combine(root, "Letters", "keep.txt")));
    }

    [Fact]
    public void FindsTheLibraryOfAStyle()
    {
        var root = Temp();
        var db = new NeurainkDatabase(root);
        db.CreateMissing();
        var style = Path.Combine(root, "Library", "ديواني");
        Directory.CreateDirectory(style);
        File.WriteAllText(Path.Combine(style, "report.csv"), "id\n");
        Assert.Equal(style, db.LibraryFolder("ديواني"));
        Assert.Equal(style, db.LibraryFolder("ثلث"));   // only style: used
        Assert.Equal(new[] { "ديواني" }, db.Styles());
    }

    [Fact]
    public void FindsAnOlderLibraryNextToIt()
    {
        var root = Temp();
        var old = Path.Combine(root, "diwani");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "report.csv"), "id\n");
        Assert.Equal(old, new NeurainkDatabase(root).LibraryFolder("ديواني"));
    }

    [Fact]
    public void OldSettingsBecomeADatabase()
    {
        var s = new AppSettings { LibraryPath = @"C:\CalligraphyAI\diwani" };
        s.FillDefaults();
        Assert.Equal(@"C:\CalligraphyAI", s.DatabasePath);
        Assert.Null(s.LibraryPath);
    }
}

public class VersioningTests
{
    [Fact]
    public void SplitIsStableAndByText()
    {
        Assert.Equal(DataVersion.SplitFor("محمد"), DataVersion.SplitFor("مُحَمَّد"));
        var texts = Enumerable.Range(0, 2000).Select(i => "اسم" + i).ToList();
        int test = texts.Count(t => DataVersion.SplitFor(t) == "test");
        Assert.InRange(test, 120, 280);   // about one in ten
    }

    [Fact]
    public void SavedSamplesCarryTheirVersions()
    {
        DataVersion.Engine = "9.9.9";
        var dir = Path.Combine(Path.GetTempPath(), "neuraink-v-" + Guid.NewGuid().ToString("N"));
        var store = new AnnotationStore(dir);
        store.Save(new Annotation { Id = 1, Text = "محمد", State = "done" });
        var a = store.Load(1)!;
        Assert.Equal(DataVersion.Schema, a.Schema);
        Assert.Equal("9.9.9", a.Engine);
        Assert.Equal(DataVersion.SplitFor("محمد"), a.Split);
    }
}

public class LibraryEditorTests
{
    [Fact]
    public void CleanNameLikeTheTriage() => Assert.Equal("محمد", LibraryEditor.CleanName("محمد (2) final_v3"));

    [Fact]
    public void AddAndRemoveRows()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neuraink-lib-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(1, LibraryEditor.NextId(dir));
            LibraryEditor.AddRow(dir, new Dictionary<string, string> { ["id"] = "7", ["text"] = "سامي, الغالي", ["status"] = "clean", ["clean_png"] = "clean_png/00007_x.png" });
            LibraryEditor.AddRow(dir, new Dictionary<string, string> { ["id"] = "8", ["text"] = "محمد", ["status"] = "clean", ["clean_png"] = "clean_png/00008_y.png" });
            Assert.Equal(9, LibraryEditor.NextId(dir));
            Assert.Equal(12, LibraryEditor.NextId(dir, [11, 900005]));
            var lib = new Library(dir);
            Assert.Equal(2, lib.Items.Count);
            Assert.Equal("سامي, الغالي", lib.Get(7)!.Text);
            Assert.Equal(1, LibraryEditor.RemoveRows(dir, [7]));
            lib = new Library(dir);
            Assert.Single(lib.Items);
            Assert.Null(lib.Get(7));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

public class TracerTests
{
    [Fact]
    public void TracesARingWithItsHole()
    {
        int w = 40, h = 40;
        var ink = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double d = Math.Sqrt((x + 0.5 - 20) * (x + 0.5 - 20) + (y + 0.5 - 20) * (y + 0.5 - 20));
                ink[y * w + x] = d < 15 && d > 8;
            }
        var loops = Tracer.Trace(ink, w, h);
        Assert.Equal(2, loops.Count);   // outer edge and hole
        // every point of the curves lies on the ring (its edges are at radius 8 and 15)
        foreach (var l in loops)
            foreach (var c in l)
                for (int k = 0; k <= 8; k++)
                {
                    double t = k / 8.0, u = 1 - t;
                    double x = u * u * u * c[0] + 3 * u * u * t * c[2] + 3 * u * t * t * c[4] + t * t * t * c[6];
                    double y = u * u * u * c[1] + 3 * u * u * t * c[3] + 3 * u * t * t * c[5] + t * t * t * c[7];
                    double d = Math.Sqrt((x - 20) * (x - 20) + (y - 20) * (y - 20));
                    Assert.InRange(d, 6.5, 16.5);
                }
        var svg = Tracer.ToSvg(ink, w, h);
        Assert.Contains("fill-rule=\"evenodd\"", svg);
        Assert.Equal(2, svg.Count(ch => ch == 'Z'));
    }

    [Fact]
    public void KeepsSquareCorners()
    {
        int w = 30, h = 30;
        var ink = new bool[w * h];
        for (int y = 5; y < 25; y++) for (int x = 5; x < 25; x++) ink[y * w + x] = true;
        var l = Assert.Single(Tracer.Trace(ink, w, h));
        // the four corners of the square are anchors of the outline
        foreach (var (cx, cy) in new[] { (5.5, 5.0), (25.0, 5.5), (24.5, 25.0), (5.0, 24.5) })
            Assert.Contains(l, c => Math.Abs(c[0] - cx) < 1.6 && Math.Abs(c[1] - cy) < 1.6);
    }
}

public class LibraryStylesTests
{
    [Fact]
    public void LegacyStyleMovesIntoLibraryAndColumnsGrow()
    {
        var root = Path.Combine(Path.GetTempPath(), "neuraink-db-" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new NeurainkDatabase(root);
            db.CreateMissing();
            var legacy = Path.Combine(root, "diwani");
            LibraryEditor.AddRow(legacy, new Dictionary<string, string> { ["id"] = "5", ["text"] = "محمد", ["status"] = "clean", ["clean_png"] = "clean_png/00005.png" });
            Assert.Equal(new[] { "diwani" }, db.MoveLegacyStyles());
            Assert.False(Directory.Exists(legacy));
            var lib = Path.Combine(db.LibraryRoot, "diwani");
            Assert.Equal(new[] { "diwani" }, db.Styles());
            // a new column (hash) is added to the report; older rows get it empty
            LibraryEditor.AddRow(lib, new Dictionary<string, string> { ["id"] = "6", ["text"] = "علي", ["status"] = "clean", ["clean_png"] = "clean_png/00006.png", ["hash"] = "abc" });
            Assert.Equal(["abc"], LibraryEditor.Column(lib, "hash"));
            Assert.Equal("علي", LibraryEditor.GetRow(lib, 6)!["text"]);
            Assert.Equal("", LibraryEditor.GetRow(lib, 5)!["hash"]);
            var l = new Library(lib);
            Assert.Equal(2, l.Items.Count);
            Assert.Equal("diwani", l.Get(5)!.Style);
            Assert.EndsWith(Path.Combine("diwani", "clean_png", "00005.png"), l.Get(5)!.PathOf(l.Get(5)!.Png));
            Assert.Equal(new HashSet<int> { 5, 6 }, db.UsedIds());
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}

/// <summary>The brush fitting (0.9): smooth curves stay, corners and peaks kept, few anchors — and nothing it fixed broken.</summary>
public class StrokeFitTests
{
    private static List<double[]> Noisy(Func<double, (double X, double Y)> f, int n, double noise, int seed = 7)
    {
        var rnd = new Random(seed);
        var pts = new List<double[]>();
        for (int i = 0; i <= n; i++)
        {
            var (x, y) = f(i / (double)n);
            pts.Add([x + (rnd.NextDouble() - 0.5) * 2 * noise, y + (rnd.NextDouble() - 0.5) * 2 * noise, 0, i * 8]);
        }
        return pts;
    }

    private static double Nearest(List<double[]> spine, double x, double y) =>
        spine.Min(p => Math.Sqrt((p[0] - x) * (p[0] - x) + (p[1] - y) * (p[1] - y)));

    [Fact]
    public void SmoothArcStaysWhereItWasDrawn()
    {
        // a half circle, radius 200, drawn with a shaky hand: no dent, no shrinking, few curves
        var raw = Noisy(t => (300 + 200 * Math.Cos(Math.PI * t), 300 - 200 * Math.Sin(Math.PI * t)), 400, 1.2);
        var fit = StrokeFit.Fit(raw, 1, 0.6);
        Assert.InRange(fit.Count, 1, 5);
        var spine = StrokeFit.Sample(fit);
        foreach (var p in spine)
        {
            double r = Math.Sqrt((p[0] - 300) * (p[0] - 300) + (p[1] - 300) * (p[1] - 300));
            Assert.InRange(r, 196.5, 203.5);
        }
    }

    [Fact]
    public void CornerIsKept()
    {
        // a sharp «V»: the fitted stroke still reaches the corner
        var raw = Noisy(t => t < 0.5 ? (100 + 400 * t, 100 + 600 * t) : (300 + 400 * (t - 0.5), 400 - 600 * (t - 0.5)), 300, 0.6);
        var fit = StrokeFit.Fit(raw, 1, 0.6);
        Assert.True(Nearest(StrokeFit.Sample(fit, 0.5), 300, 400) < 3.5);
    }

    [Fact]
    public void PeakIsKept()
    {
        // a peak of about 50° on a gentle path is held when the smooth curve would miss it
        var raw = Noisy(t => (100 + 400 * t, 300 - 60 * Math.Max(0, 1 - Math.Abs(t - 0.5) / 0.08)), 400, 0.4);
        var fit = StrokeFit.Fit(raw, 1, 0.6);
        Assert.True(Nearest(StrokeFit.Sample(fit, 0.5), 300, 240) < 4);
    }

    [Fact]
    public void LongShakyStrokeHasFewAnchors()
    {
        // a long S drawn with a shaky hand: few anchors, like Illustrator (easy to edit)
        var raw = Noisy(t => (100 + 600 * t, 300 + 120 * Math.Sin(t * Math.PI * 2)), 600, 1.5);
        var fit = StrokeFit.Fit(raw, 1, 0.6);
        Assert.InRange(fit.Count, 2, 12);
        Assert.True(Math.Abs(fit[0][0] - raw[0][0]) < 0.01 && Math.Abs(fit[^1][7] - raw[^1][1]) < 0.01);   // the ends stay where drawn
    }

    [Fact]
    public void TooShortGivesNothing() => Assert.Empty(StrokeFit.Fit([[0, 0, 0], [1, 1, 0]], 1, 0.5));
}

/// <summary>Tarteesh: the pointed end of a stroke.</summary>
public class TaperTests
{
    // a «د»-like tail: going left and curving up at the end (y down)
    private static List<double[]> Tail()
    {
        var pts = new List<double[]>();
        for (int i = 0; i <= 300; i++)
        {
            double t = i / 300.0;
            pts.Add([400 - 350 * t, 300 + 80 * Math.Sin(t * Math.PI * 0.9), 0]);
        }
        return pts;
    }

    [Fact]
    public void PointIsSharpAndOnTheKeptEdge()
    {
        var P = Tail();
        int side = TaperShape.AutoSide(P, 150);
        var r = TaperShape.Build(P, 36, 80, 0.06, new Taper { Length = 150, Side = side })!;
        Assert.NotNull(r);
        var tip = r.Cut[^1];
        var kept = r.Kept[^1];
        Assert.True(Math.Abs(tip.X - kept.X) < 1e-6 && Math.Abs(tip.Y - kept.Y) < 1e-6);   // the cut ends on the kept edge
        // the cut starts on the other edge, where the stroke still has its full width
        var start = r.Cut[0];
        var removed = r.Removed[0];
        Assert.True(Math.Abs(start.X - removed.X) < 1e-6 && Math.Abs(start.Y - removed.Y) < 1e-6);
    }

    [Fact]
    public void CutStaysInsideTheStroke()
    {
        var P = Tail();
        foreach (var bend in new[] { 0.0, 0.6, 1.2 })
        foreach (var fill in new[] { 0.1, 0.38, 0.8 })
        {
            var r = TaperShape.Build(P, 36, 80, 0.06, new Taper { Length = 200, Bend = bend, Fill = fill, Side = 1 })!;
            // every point of the cut lies between the two edges (projected on the nib line)
            for (int k = 3; k < r.Cut.Count - 3; k++)
            {
                var p = r.Cut[k];
                int b = 0; double bd = double.MaxValue;
                for (int i = 0; i < r.Kept.Count; i++)
                {
                    var q = P[r.J + i];
                    double d = (q[0] - p.X) * (q[0] - p.X) + (q[1] - p.Y) * (q[1] - p.Y);
                    if (d < bd) { bd = d; b = i; }
                }
                var K = r.Kept[b]; var F = r.Removed[b];
                double kx = F.X - K.X, ky = F.Y - K.Y, tt = ((p.X - K.X) * kx + (p.Y - K.Y) * ky) / (kx * kx + ky * ky);
                Assert.InRange(tt, -0.02, 1.04);
            }
        }
    }

    [Fact]
    public void NoTaperWithoutLength() => Assert.Null(TaperShape.Build(Tail(), 36, 80, 0.06, new Taper { Length = 0 }));

    [Fact]
    public void DraggedEndMovesExactlyAndTheStartStays()
    {
        var fit = StrokeFit.Fit(Tail().Select(p => new[] { p[0], p[1], 0.0 }).ToList(), 1, 0.6);
        var moved = TaperShape.Warp(fit, -5, 14, 120);
        Assert.Equal(fit[^1][6] - 5, moved[^1][6], 6);
        Assert.Equal(fit[^1][7] + 14, moved[^1][7], 6);
        Assert.Equal(fit[0][0], moved[0][0], 6);
        Assert.Equal(fit[0][1], moved[0][1], 6);
    }

    [Fact]
    public void SavedAndReadBack()
    {
        var s = new Segment { Kind = "stroke", Taper = new Taper { Length = 120, Fill = 0.4, Bend = 0.7, Side = -1 } };
        var json = System.Text.Json.JsonSerializer.Serialize(s);
        Assert.Contains("\"taper\"", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<Segment>(json)!;
        Assert.Equal(120, back.Taper!.Length);
        Assert.Equal(-1, back.Taper.Side);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<Segment>("{\"kind\":\"stroke\"}")!.Taper);   // older strokes: no point
    }
}

public class AlphabeticalTests
{
    [Fact]
    public void AlifFormsSortTogetherAndAlBeginsUnderAlif()
    {
        var names = new List<string> { "محمد", "إيمان", "أحمد", "باسم", "الله", "آمال", "يوسف", "ابراهيم" };
        names.Sort(Arabic.Alphabetical);
        Assert.Equal("محمد", names[^2]);
        Assert.Equal("يوسف", names[^1]);
        Assert.Equal("باسم", names[5]);
        Assert.All(names.Take(5), n => Assert.Equal('ا', Arabic.SortKey(n)[0]));
    }
}

public class ShapeTests
{
    private static void Closed(List<double[]> fit)
    {
        Assert.True(fit.Count >= 3);
        for (int i = 0; i < fit.Count; i++)
        {
            var next = fit[(i + 1) % fit.Count];
            Assert.Equal(fit[i][6], next[0], 6);   // each curve ends where the next begins …
            Assert.Equal(fit[i][7], next[1], 6);   // … and the last where the first begins
        }
    }

    [Fact]
    public void ShapesAreClosedPathsOfTheirSize()
    {
        var rect = ShapeBuilder.Rect(10, 20, 100, 50);
        Closed(rect);
        Assert.Equal(4, rect.Count);
        Assert.Equal(110, rect.Max(c => c[0]), 6);
        var rounded = ShapeBuilder.RoundedRect(0, 0, 100, 60, 1000);   // corners at most half the shorter side
        Closed(rounded);
        Assert.Equal(8, rounded.Count);
        var ellipse = ShapeBuilder.EllipseIn(0, 0, 200, 100);
        Closed(ellipse);
        Assert.Equal(200, ellipse.Max(c => c[0]), 6);
        Assert.Equal(100, ellipse.Max(c => c[7]), 6);
        var poly = ShapeBuilder.RegularPolygon(0, 0, 50, 6);
        Closed(poly);
        Assert.Equal(6, poly.Count);
        Assert.Equal(-50, poly[0][1], 6);   // the first point straight up, like Illustrator
        var star = ShapeBuilder.StarShape(0, 0, 50, 20, 5);
        Closed(star);
        Assert.Equal(10, star.Count);
        Assert.Equal(20, Math.Sqrt(star[1][0] * star[1][0] + star[1][1] * star[1][1]), 6);
        Assert.Equal(3, ShapeBuilder.RegularPolygon(0, 0, 10, 1).Count);   // at least a triangle
    }

    [Fact]
    public void ShapeAndOpacityAreSavedAndOldDrawingsHaveNone()
    {
        var s = new Segment { Kind = "stroke", Shape = ShapeBuilder.Star, Opacity = 0.5 };
        var back = System.Text.Json.JsonSerializer.Deserialize<Segment>(System.Text.Json.JsonSerializer.Serialize(s))!;
        Assert.True(back.Filled);
        Assert.Equal(0.5, back.Opacity);
        var old = System.Text.Json.JsonSerializer.Deserialize<Segment>("{\"kind\":\"stroke\"}")!;
        Assert.False(old.Filled);
        Assert.Null(old.Opacity);
    }
}

public class LibraryAiTests
{
    [Fact]
    public void ATakenNameGetsTheNextNumber()
    {
        var taken = new HashSet<string> { "محمد", "محمد (2)" };
        Assert.Equal("محمد (3)", LibraryEditor.FreeName("محمد", taken.Contains));
        Assert.Equal("سلمى", LibraryEditor.FreeName("سلمى", taken.Contains));
    }

    [Fact]
    public void AiRowsAreReadAndUpdated()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neuraink-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            LibraryEditor.AddRow(dir, new Dictionary<string, string> { ["id"] = "1", ["text"] = "محمد", ["status"] = "clean", ["clean_png"] = "clean_png/1.png" });
            LibraryEditor.AddRow(dir, new Dictionary<string, string> { ["id"] = "900001", ["text"] = "محمد", ["status"] = "clean", ["clean_png"] = "clean_png/محمد (2).png", ["ai"] = "ai/محمد (2).ai" });
            var lib = new Library(dir);
            Assert.Equal(2, lib.Items.Count);
            Assert.True(lib.Get(900001)!.IsAi);
            Assert.False(lib.Get(1)!.IsAi);
            Assert.Equal(2, lib.Get(1)!.Freq);   // "محمد (2)" counts with the other «محمد»
            Assert.True(LibraryEditor.UpdateRow(dir, 900001, new Dictionary<string, string> { ["text"] = "محمد علي", ["note"] = "x" }));
            Assert.Equal("محمد علي", new Library(dir).Get(900001)!.Text);
            Assert.False(LibraryEditor.UpdateRow(dir, 5, new Dictionary<string, string> { ["text"] = "?" }));
            Assert.Equal(2, LibraryEditor.NextId(dir));   // artboard ids never push the library's ids
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ArtboardKeepsItsStyleAndPicturesTheirOpacity()
    {
        var a = new Artboard { Id = 900001, Style = "diwani", LibraryName = "محمد (2)", Pictures = [new RefPicture { File = "x.png", Opacity = 0.4 }] };
        var back = System.Text.Json.JsonSerializer.Deserialize<Artboard>(System.Text.Json.JsonSerializer.Serialize(a))!;
        Assert.Equal("diwani", back.Style);
        Assert.Equal("محمد (2)", back.LibraryName);
        Assert.Equal(0.4, back.Pictures[0].Opacity);
        Assert.Equal(0.4, back.Pictures[0].Copy().Opacity);
    }

    private static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "neuraink-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    private static void Touch(string root, string rel)
    {
        var f = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, "x");
    }

    [Fact]
    public void ReportMovedByHandIsLiftedThenMigratedIntoFolders()
    {
        var lib = TempDir();
        try
        {
            // what the user did: everything of diwani moved into diwani\Gallery, report.csv with it
            var style = Path.Combine(lib, "diwani");
            var gallery = Path.Combine(style, "Gallery");
            Directory.CreateDirectory(gallery);
            Touch(gallery, "clean_png/1_a.png"); Touch(gallery, "svg/1_a.svg"); Touch(gallery, "thumbs/1_a.jpg");
            LibraryEditor.AddRow(gallery, new Dictionary<string, string> { ["id"] = "1", ["text"] = "a", ["status"] = "clean", ["clean_png"] = "clean_png/1_a.png", ["svg"] = "svg/1_a.svg", ["thumb"] = "thumbs/1_a.jpg" });
            Directory.CreateDirectory(Path.Combine(style, "Hall of fame"));

            Assert.Equal(new[] { "diwani" }, LibraryFolders.LiftReports(lib));
            Assert.True(File.Exists(Path.Combine(style, "report.csv")));
            Assert.True(LibraryFolders.NeedsMigration(style));
            Assert.Equal(1, LibraryFolders.CountSvgs(style));
            Assert.Equal(1, LibraryFolders.Migrate(style, deleteSvgs: true));
            Assert.False(LibraryFolders.NeedsMigration(style));
            var item = new Library(style).Get(1)!;
            Assert.Equal("Gallery/1_a.png", item.Png);
            Assert.Equal("Gallery", item.Dir);
            Assert.True(File.Exists(Path.Combine(gallery, "1_a.png")));
            Assert.True(File.Exists(Path.Combine(gallery, ".neuraink", "1_a.jpg")));
            Assert.False(File.Exists(Path.Combine(gallery, "svg", "1_a.svg")));
            Assert.Equal(new[] { "Gallery", "Hall of fame" }, LibraryFolders.SubFolders(style, ""));
        }
        finally { try { Directory.Delete(lib, true); } catch { } }
    }

    [Fact]
    public void DesignsMoveBetweenFoldersAndAreFoundAgainWhenMovedByHand()
    {
        var style = TempDir();
        try
        {
            Touch(style, "Gallery/a.png"); Touch(style, "Gallery/.neuraink/a.jpg");
            LibraryEditor.AddRow(style, new Dictionary<string, string> { ["id"] = "1", ["text"] = "a", ["status"] = "clean", ["clean_png"] = "Gallery/a.png", ["thumb"] = "Gallery/.neuraink/a.jpg" });
            var fame = LibraryFolders.CreateFolder(style, "Gallery", "Hall of fame");
            Assert.Equal("Gallery/Hall of fame", fame);
            Assert.Equal(1, LibraryFolders.MoveDesigns(style, [1], fame));
            Assert.Equal("Gallery/Hall of fame/a.png", new Library(style).Get(1)!.Png);
            Assert.True(File.Exists(Path.Combine(style, "Gallery", "Hall of fame", ".neuraink", "a.jpg")));

            // renamed in the program: the report follows
            Assert.Equal("Gallery/Best", LibraryFolders.RenameFolder(style, fame, "Best"));
            Assert.Equal("Gallery/Best/a.png", new Library(style).Get(1)!.Png);

            // moved by hand in Explorer: found again by its name, its thumbnail brought beside it
            Directory.CreateDirectory(Path.Combine(style, "Other"));
            File.Move(Path.Combine(style, "Gallery", "Best", "a.png"), Path.Combine(style, "Other", "a.png"));
            Assert.Equal(1, LibraryFolders.Sync(style));
            var it = new Library(style).Get(1)!;
            Assert.Equal("Other/a.png", it.Png);
            Assert.Equal("Other/.neuraink/a.jpg", it.Thumb);
            Assert.Equal(1, LibraryFolders.CountIn(new Library(style).Items, "Other"));
            Assert.Null(LibraryFolders.MoveFolder(style, "Gallery", "Gallery/Best"));   // not into itself
        }
        finally { try { Directory.Delete(style, true); } catch { } }
    }

    [Fact]
    public void BrushDrawingCopyIsNotADesignOfItsOwn()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neuraink-drawn-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "report.csv"),
                "id,file,status,text,clean_png,svg,thumb,ai,source\n" +
                "1,egypt.png,clean,مصر,egypt.png,,egypt.png,,\n" +
                "2,egypt (2).ai,clean,مصر,egypt (2).png,,egypt (2).png,egypt (2).ai,1\n" +
                "3,lone.ai,clean,وحيد,lone.png,,lone.png,lone.ai,99\n");
            var lib = new Library(dir);
            Assert.Equal(3, lib.Items.Count);
            // the copy of a drawing over design 1 is shown as design 1's "ai" mark; one whose design is gone shows on its own
            Assert.Equal(new[] { 1, 3 }, lib.Designs.Select(i => i.Id).ToArray());
            Assert.Contains(1, lib.Drawn);
            Assert.DoesNotContain(3, lib.Drawn);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void TextRunsSplitMergeAndFollowTyping()
    {
        var t = new TextData { Content = "محمد سمير", Style = new TextStyle { Size = 24 } };
        // a word made bigger: three runs, then the same size again: one
        TextRuns.Apply(t, 5, 9, s => s.Size = 48);
        Assert.Equal(2, t.Spans!.Count);
        Assert.Equal(48, TextRuns.StyleAt(t, 6).Size);
        Assert.Equal(24, TextRuns.StyleAt(t, 2).Size);
        // typing at the end takes the style of the character before the caret
        TextRuns.Replace(t, 9, 9, "!", TextRuns.InsertionStyle(t, 9, 9));
        Assert.Equal("محمد سمير!", t.Content);
        Assert.Equal(48, TextRuns.StyleAt(t, 9).Size);
        // deleting across the two runs keeps both sides' styles
        TextRuns.Replace(t, 3, 6, "", TextRuns.InsertionStyle(t, 3, 6));
        Assert.Equal("محممير!", t.Content);
        Assert.Equal(24, TextRuns.StyleAt(t, 1).Size);
        Assert.Equal(48, TextRuns.StyleAt(t, 4).Size);
        TextRuns.ApplyAll(t, s => s.Size = 30);
        Assert.Null(t.Spans);
        Assert.Equal(30, t.Style.Size);
        // a haraka of its own colour
        var h = new TextData { Content = "مُحمد" };
        TextRuns.Apply(h, 1, 2, s => s.MarkFill = "#C00000");
        Assert.Equal("#C00000", TextRuns.StyleAt(h, 1).MarkFill);
        Assert.Null(TextRuns.StyleAt(h, 0).MarkFill);
    }
}
