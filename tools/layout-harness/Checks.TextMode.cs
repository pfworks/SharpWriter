using Avalonia;
using Avalonia.Media;
using SharpWriter;
using SharpWriter.Model;
using SharpWriter.TextMode;

namespace wrap;

/// <summary>
/// Text mode: every character on an exact cell, the text column at the page's
/// line length, page breaks every N lines, tables on the grid, emphasis as
/// colour attributes — and offsets that still mean what they mean everywhere
/// else, which is what lets editing work unchanged.
/// </summary>
public static partial class Checks
{
    static DocumentEditor TextEditor(TextDocument document, string theme = "dos")
    {
        var editor = Harness.NewEditor(document, EditorViewMode.Text);
        editor.TextPalette = ThemeCatalog.Get(theme).Text;
        LayText(editor);
        return editor;
    }

    /// <summary>The editor laid out as an 80-column screen.</summary>
    static void LayText(DocumentEditor editor, double height = 2000)
    {
        var width = editor.TextCell.Width * 80;
        editor.Measure(new Size(width, height));
        editor.Arrange(new Rect(0, 0, width, height));
    }

    static bool OnGrid(double value, double cell) =>
        Math.Abs(value / cell - Math.Round(value / cell)) < 0.01;

    static void TextMode(ImageContent image)
    {
        TextModeGrid(image);
        TextModeFlow();
        TextModeTables();
        TextModeAttributes();
    }

    static void TextModeGrid(ImageContent image)
    {
        Console.WriteLine("Text mode: the grid");

        var editor = TextEditor(Harness.TortureDocument(image));
        var probe = new Probe(editor);
        var cell = editor.TextCell;

        Check("a cell is 10 to the inch by 6 to the inch",
              Math.Abs(cell.Width - 96.0 / 10) < 0.01 && Math.Abs(cell.Height - 96.0 / 6) < 0.01,
              $"{cell.Width:F2} x {cell.Height:F2}");

        // Every offset in a document that exercises every layout feature: the
        // caret must sit exactly on a cell corner, and hit-test back to itself.
        var offGrid = new List<int>();
        var roundTrip = new List<int>();
        for (var offset = 0; offset <= editor.Text.Length; offset++)
        {
            editor.SetSelection(offset, offset);
            var caret = probe.CaretRect();
            if (!OnGrid(caret.X, cell.Width) || !OnGrid(caret.Y, cell.Height)) offGrid.Add(offset);

            var back = probe.OffsetFromPoint(new Point(caret.X + 0.5, caret.Y + caret.Height / 2));
            if (back != offset) roundTrip.Add(offset);
        }

        Check("the caret is on a cell corner at every offset", offGrid.Count == 0,
              offGrid.Count == 0 ? $"{editor.Text.Length + 1} offsets" : $"{offGrid.Count} off, first at {string.Join(",", offGrid.Take(5))}");
        Check("and every offset hit-tests back to itself", roundTrip.Count == 0,
              roundTrip.Count == 0 ? "" : $"{roundTrip.Count}, first at {string.Join(",", roundTrip.Take(5))}");

        var lines = probe.Lines();
        Check("every line is one row of cells, or two when double spaced",
              lines.All(l => Math.Abs(l.Height - cell.Height) < 0.01 || Math.Abs(l.Height - 2 * cell.Height) < 0.01),
              string.Join(",", lines.Select(l => (l.Height / cell.Height).ToString("F2")).Distinct()));

        Check("the text is the document's own, character for character",
              editor.Text == editor.Document.GetText());
    }

    static void TextModeFlow()
    {
        Console.WriteLine("Text mode: line length and pages");

        const string sentence = "The quick brown fox jumps over the lazy dog. ";
        var paragraphs = Enumerable.Range(0, 60)
            .Select(i => new Paragraph(new[] { new Run($"{i}. " + string.Concat(Enumerable.Repeat(sentence, 3))) },
                                       new ParagraphFormat()))
            .ToList();

        var editor = TextEditor(new TextDocument(paragraphs));
        var probe = new Probe(editor);
        var cell = editor.TextCell;
        var lines = probe.Lines();

        // Letter at 1-inch margins: a 6.5-inch line is 65 columns.
        Check("the line length is the page's, at 10 to the inch", editor.TextColumns == 65, $"{editor.TextColumns}");

        var longest = lines.Max(l => (int)Math.Round(l.Width / cell.Width));
        Check("no line runs past it, and wrapped lines come close", longest <= 65 && longest >= 58, $"longest {longest}");

        var left = lines.Min(l => l.X);
        Check("the text starts ten columns in, as a 1-inch margin showed",
              Math.Abs(left - 10 * cell.Width) < 0.01, $"{left / cell.Width:F2} columns");

        // 9 inches of text at 6 lines to the inch.
        var pages = probe.PageContents();
        Check("a page holds 54 lines", editor.TextLinesPerPage == 54, $"{editor.TextLinesPerPage}");
        Check("a long document breaks into pages", pages.Count >= 2, $"{pages.Count} pages");

        var perPage = pages.Select(p => lines.Count(l => l.Y >= p.Top - 0.5 && l.Y < p.Bottom - 0.5)).ToList();
        Check("no page holds more lines than fit", perPage.All(n => n <= 54), string.Join(",", perPage));
        Check("and the break comes one line before the next page, for its marker row",
              pages.Zip(pages.Skip(1)).All(p => Math.Abs(p.Second.Top - p.First.Bottom - cell.Height) < 0.01));

        Check("the page count reads the same as the status bar will show",
              editor.PageCount == pages.Count, $"{editor.PageCount}");
    }

    static void TextModeTables()
    {
        Console.WriteLine("Text mode: tables on the grid");

        var document = TextDocument.FromText("Before");
        document.Insert(document.Length, TableOperations.BuildTable(1, 2, 3));
        var region = document.Tables()[0];
        var (start, length) = document.SpanOf(region);
        document.Replace(start, length,
            TableOperations.MergeCells(region, document.Paragraphs, 0, 0, 0, 1)!);

        var editor = TextEditor(document);
        var probe = new Probe(editor);
        var cell = editor.TextCell;

        var boxes = probe.TableCells();
        Check("every cell box starts on a cell corner",
              boxes.All(b => OnGrid(b.X, cell.Width) && OnGrid(b.Y, cell.Height)) && boxes.Count == 5,
              $"{boxes.Count} boxes");
        Check("and is a whole number of cells",
              boxes.All(b => OnGrid(b.Width, cell.Width) && OnGrid(b.Height, cell.Height)));

        // Text inside a cell starts one cell right of its box and one line
        // down, leaving the column and line the rule runs through.
        var cellLines = probe.Lines().Where(l => l.Para > 0 && l.Para < document.Paragraphs.Count - 1).ToList();
        var inside = cellLines.All(l => boxes.Any(b =>
            Math.Abs(l.X - (b.X + cell.Width)) < 0.01 && Math.Abs(l.Y - (b.Y + cell.Height)) < 0.01));
        Check("cell text sits one cell in from the rule", inside, $"{cellLines.Count} lines");

        var table = boxes.Aggregate((a, b) => a.Union(b));
        var after = probe.Lines().Last();
        Check("the closing rule has a line of its own before the next text",
              after.Y >= table.Bottom + cell.Height - 0.01, $"text at {after.Y / cell.Height:F1}, table ends {table.Bottom / cell.Height:F1}");
    }

    static void TextModeAttributes()
    {
        Console.WriteLine("Text mode: emphasis as attributes");

        var plain = CharacterFormat.Default;
        var document = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("plain ", plain),
                new Run("BOLD", plain with { Bold = true }),
                new Run(" ", plain),
                new Run("italic", plain with { Italic = true }),
                new Run(" ", plain),
                new Run("red", plain with { Foreground = "#D02020" }),
            }, new ParagraphFormat()),
        });

        var editor = TextEditor(document);
        var probe = new Probe(editor);
        var cell = editor.TextCell;

        var w = (int)(cell.Width * 80);
        var h = (int)(cell.Height * 3);
        var pixels = Harness.Render(editor, w, h);

        // Colours actually painted within a run's cells.
        int Painted(int from, int to, string hex, int tolerance = 40)
        {
            editor.SetSelection(from, from);
            var x0 = (int)probe.CaretRect().X;
            editor.SetSelection(to, to);
            var x1 = (int)probe.CaretRect().X;
            var c = Color.Parse(hex);

            var count = 0;
            for (var y = 0; y < (int)cell.Height; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = (y * w + x) * 4;
                if (Math.Abs(pixels[i + 2] - c.R) < tolerance &&
                    Math.Abs(pixels[i + 1] - c.G) < tolerance &&
                    Math.Abs(pixels[i] - c.B) < tolerance) count++;
            }
            return count;
        }

        var palette = editor.TextPalette;
        Check("bold is the bright attribute", Painted(6, 10, palette.Bright) > 20, $"{Painted(6, 10, palette.Bright)}px");
        Check("plain text is not bright", Painted(0, 5, palette.Bright) < 3, $"{Painted(0, 5, palette.Bright)}px");
        Check("italic has its own colour", Painted(11, 17, palette.Italic) > 20, $"{Painted(11, 17, palette.Italic)}px");

        // A document colour is held to the sixteen: this red becomes CGA red.
        Check("a document colour is held to the CGA sixteen",
              Painted(18, 21, TextModePalette.Cga[4]) > 10, $"{Painted(18, 21, TextModePalette.Cga[4])}px");

        var bg = Color.Parse(palette.Background);
        var corner = (((int)cell.Height * 2) * w + w - 2) * 4;
        Check("the background is the palette's",
              Math.Abs(pixels[corner + 2] - bg.R) < 3 && Math.Abs(pixels[corner + 1] - bg.G) < 3 && Math.Abs(pixels[corner] - bg.B) < 3);
    }

    /// <summary>Pictures of text mode, in each theme's palette.</summary>
    public static void TextModeScreenshots(ImageContent image, string directory)
    {
        foreach (var theme in new[] { "dos", "amber" })
        {
            var editor = Harness.NewEditor(Harness.TortureDocument(image), EditorViewMode.Text);
            editor.TextPalette = ThemeCatalog.Get(theme).Text;

            var w = (int)(editor.TextCell.Width * 80);
            var h = (int)(editor.TextCell.Height * 25);
            editor.Measure(new Size(w, 4000));
            editor.Arrange(new Rect(0, 0, w, 4000));

            using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            bmp.Render(editor);
            bmp.Save(Path.Combine(directory, $"text-{theme}.png"));
        }
    }
}
