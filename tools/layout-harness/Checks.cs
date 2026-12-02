using Avalonia;
using Avalonia.Media;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

/// <summary>
/// Positive checks on the new layout: justification, and text flowing beside a
/// floated picture. Unlike the report, these assert rather than describe.
/// </summary>
public static partial class Checks
{
    private static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Saves pictures of the wrap, so it can be looked at and not only measured.</summary>
    public static void Screenshots(ImageContent image, string directory)
    {
        Directory.CreateDirectory(directory);

        var tall = image.Resized(110, 150, keepAspect: false);

        foreach (var (name, wrap, picture, mode) in new[]
                 {
                     ("wrap-none", ImageWrap.None, tall, EditorViewMode.Draft),
                     ("wrap-left", ImageWrap.Left, tall, EditorViewMode.Draft),
                     ("wrap-right", ImageWrap.Right, tall, EditorViewMode.Draft),
                     ("wrap-left-page", ImageWrap.Left, tall, EditorViewMode.Page),
                 })
        {
            var floated = picture with { Wrap = wrap };

            var paragraphs = new List<Paragraph>
            {
                new(new[] { Run.ForImage(floated), new Run(Body) }, new ParagraphFormat()),
            };
            for (var i = 0; i < 3; i++)
                paragraphs.Add(new Paragraph(new[] { new Run(Body) }, new ParagraphFormat()));

            var editor = Harness.NewEditor(new TextDocument(paragraphs), mode);

            var w = mode == EditorViewMode.Page ? 700 : 480;
            const int h = 520;

            editor.Measure(new Size(w, h));
            editor.Arrange(new Rect(0, 0, w, h));

            using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(
                new PixelSize(w, h), new Vector(96, 96));
            bmp.Render(editor);
            bmp.Save(Path.Combine(directory, name + ".png"));
        }

        Console.WriteLine($"  screenshots in {directory}");
    }

    public static int RunAll(ImageContent image)
    {
        Justification();
        FloatGeometry(image);
        FloatWrapping(image);
        FloatPixels(image);
        FloatEditing(image);
        MergedTables();
        TextMode(image);
        Sections();
        Columns();
        TallBands();
        HeaderRows();
        PageNumbers();
        Breaks();
        TightWrap();
        CellFloats();
        LineBreaks();
        SectionUndo();
        UnequalColumns();
        LineCache(image);
        NestedTables();
        Equations();
        NoteReferences();
        NotesOnThePage();
        RegexReplace();
        TypingInStyles();
        TableOfContents();
        Adventure();
        StatBlocks();
        TrackedChanges();
        Comments();
        SmallGaps();
        Keep();
        Widows();
        Prefetch();
        Lettering();
        Tabs();
        Spacing();
        Marks();
        CaptionChecks();
        IndexChecks();
        ListDefinitionChecks();
        DropCapChecks();
        HyphenationChecks();
        CitationChecks();
        ThesaurusChecks();
        EnvelopeChecks();
        TableFitChecks();
        TableStyleChecks();

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : $"{_failures} CHECK(S) FAILED");
        return _failures;
    }

    // ---- justification ---------------------------------------------------

    static void Justification()
    {
        Console.WriteLine("Justified paragraphs");

        const string body =
            "The quick brown fox jumps over the lazy dog, and then keeps running well " +
            "past the edge of the column so that this paragraph wraps onto four lines.";

        var document = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run(body) },
                new ParagraphFormat { Alignment = ParagraphAlignment.Justify }),
        });

        var editor = Harness.NewEditor(document, EditorViewMode.Draft);
        editor.Measure(new Size(400, 400));
        editor.Arrange(new Rect(0, 0, 400, 400));

        var lines = new Probe(editor).Lines();
        Check("wraps onto several lines", lines.Count >= 3, $"{lines.Count} lines");
        if (lines.Count < 3) return;

        var column = lines[0].ColumnWidth;
        var filled = lines.Take(lines.Count - 1).All(l => l.Width >= column - 12);

        Check("every line but the last fills the column", filled,
              string.Join(" ", lines.Select(l => $"{l.Width:F0}/{column:F0}")));

        Check("all but the last are marked justified",
              lines.Take(lines.Count - 1).All(l => l.Justified) && !lines[^1].Justified);

        // The bug in the old path: it stretched the last line, and to past the
        // column edge.
        Check("the last line is not stretched", lines[^1].Width < column - 12,
              $"{lines[^1].Width:F0} < {column:F0}");
        Check("no line overruns the column", lines.All(l => l.Width <= column + 1),
              $"widest {lines.Max(l => l.Width):F1} vs {column:F1}");
    }

    // ---- floats ----------------------------------------------------------

    const string Body =
        "The quick brown fox jumps over the lazy dog, and then keeps running well past " +
        "the edge of the column so that this paragraph is certain to wrap onto several " +
        "lines however wide the window happens to be, which is the whole point here.";

    static TextDocument FloatDocument(ImageContent image, ImageWrap wrap, int paragraphs = 3)
    {
        var floated = image with { Wrap = wrap };

        var list = new List<Paragraph>
        {
            new(new[] { Run.ForImage(floated), new Run(Body) }, new ParagraphFormat()),
        };

        for (var i = 1; i < paragraphs; i++)
            list.Add(new Paragraph(new[] { new Run($"Paragraph {i}. {Body}") }, new ParagraphFormat()));

        return new TextDocument(list);
    }

    static void FloatGeometry(ImageContent image)
    {
        Console.WriteLine("Float geometry");

        foreach (var wrap in new[] { ImageWrap.Left, ImageWrap.Right })
        {
            var editor = Harness.NewEditor(FloatDocument(image, wrap), EditorViewMode.Draft);
            editor.Measure(new Size(500, 600));
            editor.Arrange(new Rect(0, 0, 500, 600));

            var probe = new Probe(editor);
            var floats = probe.Floats();
            var lines = probe.Lines();

            Check($"{wrap}: one float recorded", floats.Count == 1, $"{floats.Count}");
            if (floats.Count != 1) continue;

            var box = floats[0];
            var beside = lines.Where(l => l.Y < box.Bottom - 1 && l.Y + l.Height > box.Y + 1).ToList();

            Check($"{wrap}: some lines sit beside the picture", beside.Count > 0, $"{beside.Count}");

            // Nothing beside it may overlap it.
            var overlapping = beside.Where(l =>
                l.X < box.Right && l.X + l.ColumnWidth > box.X).ToList();

            Check($"{wrap}: no line overlaps the picture", overlapping.Count == 0,
                  overlapping.Count == 0 ? "" : $"{overlapping.Count} overlap");

            // And it must be on the side asked for.
            if (wrap == ImageWrap.Left)
                Check("Left: text starts to the right of the picture",
                      beside.All(l => l.X >= box.Right - 0.5),
                      $"leftmost text x {beside.Min(l => l.X):F1}, picture right {box.Right:F1}");
            else
                Check("Right: text ends to the left of the picture",
                      beside.All(l => l.X + l.ColumnWidth <= box.X + 0.5),
                      $"rightmost text {beside.Max(l => l.X + l.ColumnWidth):F1}, picture left {box.X:F1}");

            // Lines clear of the picture get the whole column back.
            var below = lines.Where(l => l.Y >= box.Bottom - 0.5).ToList();
            if (below.Count > 0 && beside.Count > 0)
            {
                Check($"{wrap}: lines below the picture are wider again",
                      below.Max(l => l.ColumnWidth) > beside.Max(l => l.ColumnWidth) + 10,
                      $"below {below.Max(l => l.ColumnWidth):F0} vs beside {beside.Max(l => l.ColumnWidth):F0}");
            }
        }
    }

    static void FloatWrapping(ImageContent image)
    {
        Console.WriteLine("Wrap reaches past the anchor paragraph");

        // A picture taller than its own paragraph's text: the point of choosing
        // document-wide scope is that the *next* paragraph flows beside it too.
        var tall = image.Resized(120, 300, keepAspect: false) with { Wrap = ImageWrap.Left };

        var paragraphs = new List<Paragraph>
        {
            new(new[] { Run.ForImage(tall), new Run("Short anchor paragraph.") },
                new ParagraphFormat()),
        };

        // Enough text to run past the bottom of a 300pt picture, so there is
        // something below it to check.
        for (var i = 0; i < 6; i++)
            paragraphs.Add(new Paragraph(new[] { new Run(Body) }, new ParagraphFormat()));

        var editor = Harness.NewEditor(new TextDocument(paragraphs), EditorViewMode.Draft);
        editor.Measure(new Size(500, 1600));
        editor.Arrange(new Rect(0, 0, 500, 1600));

        var probe = new Probe(editor);
        var floats = probe.Floats();
        var lines = probe.Lines();

        Check("the tall picture is placed", floats.Count == 1);
        if (floats.Count != 1) return;

        var box = floats[0];
        var beside = lines.Where(l => l.Y < box.Bottom - 1 && l.Y + l.Height > box.Y + 1).ToList();

        Check("the picture outlasts its own paragraph",
              box.Bottom > lines.Where(l => l.Para == 0).Max(l => l.Y + l.Height),
              $"picture bottom {box.Bottom:F0}");

        Check("a later paragraph flows beside it too",
              beside.Any(l => l.Para > 0),
              "paragraphs beside: " + string.Join(",", beside.Select(l => l.Para).Distinct()));

        Check("nothing beside it overlaps it",
              beside.All(l => l.X >= box.Right - 0.5));

        var clear = lines.Where(l => l.Y >= box.Bottom - 0.5).ToList();
        Check("text eventually returns to the full column",
              clear.Count > 0 && clear.Max(l => l.ColumnWidth) > beside.Max(l => l.ColumnWidth) + 10,
              $"{clear.Count} lines clear, widest {(clear.Count > 0 ? clear.Max(l => l.ColumnWidth) : 0):F0} " +
              $"vs beside {beside.Max(l => l.ColumnWidth):F0}");

        // The wrap must end at the picture, not continue down the page.
        Check("no line below the picture is still indented",
              clear.All(l => l.X <= lines.Where(c => c.Y >= box.Bottom - 0.5).Min(c => c.X) + 0.5),
              $"leftmost clear x {(clear.Count > 0 ? clear.Min(l => l.X) : 0):F1}");
    }

    static void FloatPixels(ImageContent image)
    {
        Console.WriteLine("What actually gets painted");

        const int w = 500, h = 600;

        foreach (var wrap in new[] { ImageWrap.None, ImageWrap.Left, ImageWrap.Right })
        {
            var editor = Harness.NewEditor(FloatDocument(image, wrap), EditorViewMode.Draft);
            var pixels = Harness.Render(editor, w, h);

            var picture = Harness.ColourInk(pixels, w, h, 0x00, 0x80, 0x00, 60);
            var ink = Harness.DarkInk(pixels, w, h);

            Check($"{wrap}: the picture is painted", picture.Count > 500, picture.ToString());

            if (wrap == ImageWrap.None) continue;

            // Text on the same rows as the picture must be entirely on the
            // correct side of it: the strongest evidence that wrap works.
            var rows = Enumerable.Range(picture.MinY, picture.MaxY - picture.MinY + 1);
            var strayed = 0;

            foreach (var y in rows)
            for (var x = picture.MinX; x <= picture.MaxX; x++)
            {
                var i = (y * w + x) * 4;
                // Dark pixels inside the picture's own rectangle would be text
                // drawn over it.
                if (pixels[i + 3] > 40 && pixels[i + 2] < 90 && pixels[i + 1] < 90 && pixels[i] < 90)
                    strayed++;
            }

            Check($"{wrap}: no text inside the picture's rectangle", strayed == 0, $"{strayed}px");

            var textInRows = Harness.Measure(pixels, w, h, (r, g, b, a) => a > 40 && r < 120 && g < 120 && b < 120);
            Check($"{wrap}: there is text level with the picture",
                  textInRows.MinY <= picture.MaxY && textInRows.MaxY >= picture.MinY,
                  $"text y[{textInRows.MinY}..{textInRows.MaxY}] picture y[{picture.MinY}..{picture.MaxY}]");
        }
    }

    static void FloatEditing(ImageContent image)
    {
        Console.WriteLine("A float is still one character");

        var editor = Harness.NewEditor(FloatDocument(image, ImageWrap.Left), EditorViewMode.Draft);
        editor.Measure(new Size(500, 600));
        editor.Arrange(new Rect(0, 0, 500, 600));

        var before = editor.Text.Length;
        Check("the anchor occupies exactly one offset",
              editor.Document.ImageAt(0) != null && editor.Text[0] == '￼',
              $"length {before}");

        // Selectable, deletable, undoable — the invariant the whole design rests on.
        editor.SelectRange(0, 1);
        Check("selecting the anchor selects one character", editor.SelectedText.Length == 1);

        editor.DeleteSelectionOr(1);
        Check("deleting it removes one character", editor.Text.Length == before - 1);
        Check("and the float goes with it", new Probe(editor).Floats().Count == 0);

        editor.PerformUndo();
        editor.Measure(new Size(500, 600));
        editor.Arrange(new Rect(0, 0, 500, 600));

        Check("undo brings it back", editor.Text.Length == before);
        Check("still floating after undo",
              editor.Document.ImageAt(0)?.Wrap == ImageWrap.Left &&
              new Probe(editor).Floats().Count == 1);

        // Word count must not see a picture as a word.
        var stats = DocumentStats.Compute(editor.Text);
        Check("the anchor is not counted as a character",
              stats.Characters == editor.Text.Length - 1,
              $"{stats.Characters} vs {editor.Text.Length}");
    }
}
