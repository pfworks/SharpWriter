using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    static TextDocument Columned(int columns, int paragraphs, double spacing = 36)
    {
        var list = new List<Paragraph>();
        for (var i = 0; i < paragraphs; i++) list.Add(new Paragraph($"Column text, paragraph {i + 1}. {Long}"));
        return new TextDocument(list) { PageSetup = PageSetup.Default with { Columns = columns, ColumnSpacing = spacing } };
    }

    static void Columns()
    {
        Console.WriteLine("Columns");
        const double dips = PageSetup.PointsToDips;
        var setup = PageSetup.Default with { Columns = 2 };
        var columnWidth = setup.ColumnWidth * dips;
        var step = (setup.ColumnWidth + setup.ColumnSpacing) * dips;

        // Two columns: the first fills before the second starts.
        var (_, probe) = Laid(Columned(2, 14), EditorViewMode.Page);
        var pages = probe.Pages();
        var lines = probe.Lines();
        var content = pages[0].Content;
        var onFirst = lines.Where(l => l.Y < pages[0].Paper.Bottom).ToList();
        var left = onFirst.Where(l => l.X < content.X + step - 1).ToList();
        var right = onFirst.Where(l => l.X >= content.X + step - 1).ToList();

        // Down to the foot, less up to two lines a widow or an orphan moved over (36).
        var twoLines = 2 * lines.Max(l => l.Height) + 1;
        Check("two columns: text runs down the first, then the second",
              left.Count > 0 && right.Count > 0 &&
              left.Max(l => l.AbsEnd) <= right.Min(l => l.AbsStart) &&
              left.Max(l => l.Y + l.Height) > content.Bottom - twoLines &&
              right.Min(l => l.Y) < content.Y + 1,
              $"{left.Count} lines, then {right.Count}");
        Check("every line stays inside its column",
              lines.All(l => l.ColumnWidth <= columnWidth + 0.5 && l.Width <= columnWidth + 0.5) &&
              right.All(l => l.X >= content.X + step - 0.5),
              $"column {columnWidth:F0} px, widest line {lines.Max(l => l.Width):F0}");
        Check("and the second column fills before the next page starts",
              pages.Count > 1 && right.Max(l => l.Y + l.Height) > content.Bottom - twoLines &&
              lines.Where(l => l.Y > pages[0].Paper.Bottom).Min(l => l.AbsStart) >= right.Max(l => l.AbsEnd),
              $"{pages.Count} pages; second column ends {right.Max(l => l.Y + l.Height):F0} of {content.Bottom:F0}");

        // Three columns.
        var (_, three) = Laid(Columned(3, 20), EditorViewMode.Page);
        var threeXs = three.Lines().Where(l => l.Y < three.Pages()[0].Paper.Bottom)
            .Select(l => Math.Round(l.X - three.Pages()[0].Content.X)).Distinct().Count();
        Check("three columns use three column positions", threeXs == 3, $"{threeXs}");

        // Into columns and out again, on one page, with continuous breaks:
        // the columns before the second break are balanced.
        var paragraphs = new List<Paragraph> { new("A single-column introduction.") };
        for (var i = 0; i < 5; i++) paragraphs.Add(new Paragraph($"Balanced, paragraph {i + 1}. {Long}"));
        paragraphs.Add(new Paragraph("A single-column ending."));
        paragraphs[0] = paragraphs[0].WithFormat(paragraphs[0].Format with
        {
            SectionEnd = new SectionFormat { Setup = PageSetup.Default, Break = SectionStart.Continuous },
        });
        paragraphs[5] = paragraphs[5].WithFormat(paragraphs[5].Format with
        {
            SectionEnd = new SectionFormat { Setup = setup, Break = SectionStart.Continuous },
        });
        var mixed = new TextDocument(paragraphs) { PageSetup = PageSetup.Default };
        var (_, balanced) = Laid(mixed, EditorViewMode.Page);
        var bal = balanced.Lines();
        var middle = bal.Where(l => l.Para is >= 1 and <= 5).ToList();
        var x0 = balanced.Pages()[0].Content.X;
        var firstColumn = middle.Where(l => l.X < x0 + step - 1).ToList();
        var secondColumn = middle.Where(l => l.X >= x0 + step - 1).ToList();
        var lineHeight = middle.Max(l => l.Height);
        var ending = bal.Where(l => l.Para == 6).ToList();
        Check("continuous breaks keep all three sections on one page", balanced.Pages().Count == 1, $"{balanced.Pages().Count} pages");
        Check("the columns start below the introduction",
              middle.Min(l => l.Y) >= bal.Where(l => l.Para == 0).Max(l => l.Y + l.Height) - 0.5);
        if (firstColumn.Count > 0 && secondColumn.Count > 0)
        {
            var (bottom1, bottom2) = (firstColumn.Max(l => l.Y + l.Height), secondColumn.Max(l => l.Y + l.Height));
            Check("and are balanced: their bottoms within a line of each other",
                  Math.Abs(bottom1 - bottom2) <= lineHeight * 2 + 1, $"{bottom1:F0} and {bottom2:F0}, line {lineHeight:F0}");
            Check("the ending starts below the balanced columns, back at full width",
                  ending.Min(l => l.Y) >= Math.Max(bottom1, bottom2) - 0.5 && ending.Max(l => l.ColumnWidth) > columnWidth * 1.5);
        }
        else
        {
            Check("and are balanced: their bottoms within a line of each other", false, $"{firstColumn.Count} and {secondColumn.Count} lines");
        }

        // Draft view does not show columns.
        var (_, draft) = Laid(Columned(2, 3), EditorViewMode.Draft, 700);
        Check("draft view runs the text at full width, as Word's does",
              draft.Lines().Max(l => l.ColumnWidth) > 600, $"{draft.Lines().Max(l => l.ColumnWidth):F0}");

        // Text mode: columns of whole cells.
        var (textEditor, text) = Laid(Columned(2, 10), EditorViewMode.Text);
        var cellWidth = textEditor.TextCell.Width;
        var textLines = text.Lines();
        var textX0 = text.Pages()[0].Content.X;
        var offsets = textLines.Select(l => (l.X - textX0) / cellWidth).Distinct().ToList();
        Check("on the text screen each column starts on a whole cell, and lines fit their column",
              offsets.All(o => Math.Abs(o - Math.Round(o)) < 0.01) && offsets.Count == 2 &&
              textLines.Max(l => l.AbsEnd - l.AbsStart) <= 30,
              $"columns at cells {string.Join(",", offsets.Select(o => o.ToString("F0")))}; longest line {textLines.Max(l => l.AbsEnd - l.AbsStart)}");

        // A float in the first column leaves the second alone.
        var picture = Harness.MakeImage(60, 120, Avalonia.Media.Color.Parse("#008000")) with { Wrap = ImageWrap.Right };
        var withFloat = Columned(2, 14);
        var floated = withFloat.Paragraphs.ToList();
        floated[0] = new Paragraph(new[] { Run.ForImage(picture.Resized(60, 150, false)), new Run(Long) }, new ParagraphFormat());
        var (_, floatProbe) = Laid(new TextDocument(floated) { PageSetup = withFloat.PageSetup }, EditorViewMode.Page);
        var floatBox = floatProbe.Floats().First();
        var beside = floatProbe.Lines().Where(l => l.Y < floatBox.Bottom && l.Y + l.Height > floatBox.Y).ToList();
        Check("a picture floated in one column narrows only that column",
              beside.Where(l => l.X >= x0 + step - 1).All(l => l.ColumnWidth > columnWidth - 1) &&
              beside.Where(l => l.X < x0 + step - 1).All(l => l.ColumnWidth < columnWidth - 20),
              $"{beside.Count} lines beside it");

        // A table in a column is the column's width.
        var tabled = TextDocument.FromText("Before the table.");
        tabled.Insert(tabled.Length, TableOperations.BuildTable(1, 2, 3));
        tabled.PageSetup = setup;
        var (_, tableProbe) = Laid(tabled, EditorViewMode.Page);
        var cells = tableProbe.TableCells();
        Check("a table in a column fits the column", cells.Count > 0 && cells.Max(c => c.Right) - cells.Min(c => c.X) <= columnWidth + 2,
              cells.Count == 0 ? "no cells" : $"{cells.Max(c => c.Right) - cells.Min(c => c.X):F0} of {columnWidth:F0}");

        // A table as Word has it, with no room above and below its cells'
        // text, has rows shorter by just that room than #Writer's own.
        double RowHeight(TableFormat? template)
        {
            var d = TextDocument.FromText("Before the table.");
            d.Insert(d.Length, TableOperations.BuildTable(1, 2, 2, null, template));
            var (_, p) = Laid(d, EditorViewMode.Page);
            return p.TableCells().Min(c => c.Height);
        }
        var (padded, close) = (RowHeight(null), RowHeight(new TableFormat { CellPadding = 4, CellPaddingVertical = 0 }));
        Check("a Word table's rows have no room above and below the text: shorter by 2 x 4 pt",
              Math.Abs(padded - close - 8 * dips) < 1, $"{padded:F1} and {close:F1} px");

        // A table too long for its column runs on into the next, at that
        // column's left: its rows once stayed at the first column's.
        var longTable = TextDocument.FromText("Before the table.");
        longTable.Insert(longTable.Length, TableOperations.BuildTable(1, 60, 2));
        longTable.PageSetup = setup;
        var (_, longProbe) = Laid(longTable, EditorViewMode.Page);
        var longCells = longProbe.TableCells();
        var longX = longProbe.Pages()[0].Content.X;
        bool InAColumn(Rect c) =>
            (c.X >= longX - 0.5 && c.Right <= longX + columnWidth + 1) ||
            (c.X >= longX + step - 0.5 && c.Right <= longX + step + columnWidth + 1);
        var secondColumnCells = longCells.Count(c => c.Y < longProbe.Pages()[0].Paper.Bottom && c.X >= longX + step - 0.5);
        Check("a table too long for its column runs on at the next column's left",
              secondColumnCells > 0 && longCells.All(InAColumn),
              $"{longCells.Count} cells, {secondColumnCells} in the first page's second column, {longCells.Count(c => !InAColumn(c))} astray");

        // Footnotes in columns stand at the foot of their reference's column,
        // as Word sets them, and no text runs over them.
        var noted = Columned(2, 14);
        var notedParagraphs = noted.Paragraphs.Select((p, k) => new Paragraph(
            p.Runs.Append(Run.ForNote(Footnote($"Footnote {k + 1}, set in its column."))).ToList(), p.Format)).ToList();
        var (_, noteProbe) = Laid(new TextDocument(notedParagraphs) { PageSetup = noted.PageSetup }, EditorViewMode.Page);
        var columnNotes = noteProbe.Notes();
        var noteLines = noteProbe.Lines();
        var astray = columnNotes.Where(n =>
        {
            var reference = noteLines.First(l => n.Offset >= l.AbsStart && n.Offset < Math.Max(l.AbsEnd, l.AbsStart + 1));
            return reference.Page != n.Page || Math.Abs(n.Bounds.X - reference.X) > 1 || n.Bounds.Width > columnWidth + 1;
        }).ToList();
        var covered = columnNotes.Count(n => noteLines.Any(l => l.Page == n.Page &&
            new Rect(l.X, l.Y, Math.Max(1, l.Width), l.Height).Intersects(n.Bounds.Deflate(0.5))));
        Check("footnotes in columns stand at their column's foot, and no text runs over them",
              columnNotes.Count == 14 && astray.Count == 0 && covered == 0,
              $"{columnNotes.Count} notes, {astray.Count} away from their column, {covered} under text");

        // Pictures, to look at.
        var shots = Path.Combine(AppContext.BaseDirectory, "shots");
        Directory.CreateDirectory(shots);
        foreach (var (name, document, mode, zoom) in new[]
                 {
                     ("columns-page", Columned(2, 14), EditorViewMode.Page, 0.6),
                     ("columns-balanced", mixed, EditorViewMode.Page, 0.6),
                     ("columns-text", Columned(2, 10), EditorViewMode.Text, 1.0),
                 })
        {
            var shown = Harness.NewEditor(document, mode);
            shown.Zoom = zoom;
            const int w = 900, h = 760;
            shown.Measure(new Size(w, h));
            shown.Arrange(new Rect(0, 0, w, h));
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            bitmap.Render(shown);
            bitmap.Save(Path.Combine(shots, name + ".png"));
        }
    }
}
