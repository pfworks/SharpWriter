using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 60: an envelope before a letter, where Word puts its addresses
    /// (the delivery address in its frame, out of the flow), a position of
    /// one's own, draft view keeping a frame in the text, and a sheet of
    /// labels: its exact rows and columns, its text's place, one label alone.
    /// </summary>
    static void EnvelopeChecks()
    {
        Console.WriteLine("Envelopes and labels");
        const double dips = PageSetup.PointsToDips;
        var body = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };

        // A two-paragraph letter with an envelope before it.
        TextDocument Enveloped(EnvelopeOptions envelope)
        {
            var styles = Envelopes.WithStyles(StyleSheet.CreateDefault(body));
            var letter = new[] { new Paragraph("Dear Jane,", body), new Paragraph("The letter's text.", body) };
            return new TextDocument(Envelopes.AddTo(letter, envelope, styles)) { Styles = styles };
        }

        var options = new EnvelopeOptions
        {
            Delivery = "Jane Smith\n123 Main Street\nSpringfield, IL 62701",
            Return = "A. Sender\n1 Elm Road\nOakville, CA 94000",
        };
        var letter = Enveloped(options);
        var (editor, probe) = Laid(letter, EditorViewMode.Page);
        var pages = probe.Pages();
        Check("an envelope goes before the letter on a page of its own", pages.Count == 2 && pages[0].Section == 0 && pages[1].Section == 1,
              string.Join(" ", pages.Select(p => $"s{p.Section}")));
        if (pages.Count < 2) return;
        var paper = pages[0].Paper;
        Check("the page is a Size 10 envelope, landscape: 9½ by 4⅛ inches",
              Math.Abs(paper.Width - 684 * dips) < 1 && Math.Abs(paper.Height - 297 * dips) < 1, paper.Size.ToString());

        var lines = probe.Lines();
        var back = lines.Where(l => l.Para <= 2).OrderBy(l => l.Para).ToList();
        var to = lines.Where(l => l.Para is >= 3 and <= 5).OrderBy(l => l.Para).ToList();
        Check("the return address at the margins' top left", back.Count == 3 &&
              Math.Abs(back[0].X - (paper.X + Envelopes.MarginLeft * dips)) < 2 && Math.Abs(back[0].Y - (paper.Y + Envelopes.MarginTop * dips)) < 2,
              back.Count > 0 ? $"{(back[0].X - paper.X) / dips:F1}, {(back[0].Y - paper.Y) / dips:F1} pt" : "none");
        var (autoLeft, autoTop) = Envelopes.AutoDelivery(EnvelopeSize.Size10);
        Check("the delivery address where Word's frame puts it: 4 inches in, 2¼ down", to.Count == 3 &&
              Math.Abs(autoLeft - 288) < 0.01 && Math.Abs(autoTop - 162) < 0.01 &&
              Math.Abs(to[0].X - (paper.X + 288 * dips)) < 2 && Math.Abs(to[0].Y - (paper.Y + 162 * dips)) < 2,
              to.Count > 0 ? $"{(to[0].X - paper.X) / dips:F1}, {(to[0].Y - paper.Y) / dips:F1} pt" : "none");
        Check("its lines one under another", to.Count == 3 && to[1].Y > to[0].Y && to[2].Y > to[1].Y && Math.Abs(to[1].X - to[0].X) < 0.5);
        Check("and on the envelope's page", to.All(l => l.Page == 0) && back.All(l => l.Page == 0));
        var framed = editor.FramesOnPage(0);
        Check("its frame 5½ inches wide, 1⅜ high, centred", framed.Count == 1 &&
              Math.Abs(framed[0].Width - 396 * dips) < 1 && Math.Abs(framed[0].Height - 99 * dips) < 1 &&
              Math.Abs(framed[0].X - paper.X - (paper.Width - framed[0].Width) / 2) < 1,
              framed.Count > 0 ? framed[0].ToString() : "none");
        var text = lines.Where(l => l.Para >= 7).ToList();
        Check("the letter starts at the top of its own page", text.Count > 0 && text[0].Page == 1 && Math.Abs(text[0].Y - pages[1].Content.Y) < 1,
              text.Count > 0 ? $"page {text[0].Page}" : "none");

        // Change Document: the envelope replaced, not added again.
        var changed = Envelopes.AddTo(letter.Paragraphs, options with { Delivery = "Bob Brown\nElsewhere" }, letter.Styles);
        Check("Change Document replaces the envelope", changed.Count == letter.Paragraphs.Count - 1 && changed[3].Text == "Bob Brown" &&
              Envelopes.Find(changed) == (0, 5), $"{changed.Count} paragraphs");

        // A place of its own for the delivery address, and the return address left out.
        var placed = Enveloped(options with { DeliveryFromLeft = 300, DeliveryFromTop = 150, OmitReturn = true });
        var (_, placedProbe) = Laid(placed, EditorViewMode.Page);
        var placedPaper = placedProbe.Pages()[0].Paper;
        var first = placedProbe.Lines().First(l => l.Para == 1);
        Check("an address placed where asked: 300 pt in, 150 down", Math.Abs(first.X - (placedPaper.X + 300 * dips)) < 2 && Math.Abs(first.Y - (placedPaper.Y + 150 * dips)) < 2,
              $"{(first.X - placedPaper.X) / dips:F1}, {(first.Y - placedPaper.Y) / dips:F1} pt");
        Check("the return address left out leaves one empty paragraph, as Word's", placed.Paragraphs[0].Length == 0 &&
              placed.Paragraphs[0].Format.StyleName == Envelopes.ReturnStyle && placed.Paragraphs[1].Text == "Jane Smith");

        // Draft view keeps the frame's paragraphs in the text, as Word's draft does.
        var (_, draft) = Laid(Enveloped(options), EditorViewMode.Draft);
        var draftLines = draft.Lines().OrderBy(l => l.Para).ToList();
        Check("draft view: the delivery address under the return address", draftLines.Count >= 6 &&
              draftLines.Zip(draftLines.Skip(1)).All(p => p.Second.Y > p.First.Y - 0.5));

        // A sheet of Avery 5160: 3 across, 10 down, a narrow column between.
        var labels = Labels.Document(new LabelOptions { Text = "Jane Smith\n123 Main Street" });
        var (_, sheet) = Laid(labels, EditorViewMode.Page);
        var cells = sheet.TableCells();
        var sheetPages = sheet.Pages();
        Check("a sheet of 5160 labels is one page", sheetPages.Count == 1, sheetPages.Count.ToString());
        Check("five columns by ten rows of cells", cells.Count == 50, cells.Count.ToString());
        var lefts = cells.Select(c => Math.Round(c.X, 1)).Distinct().OrderBy(x => x).ToList();
        var tops = cells.Select(c => Math.Round(c.Y, 1)).Distinct().OrderBy(y => y).ToList();
        var page = sheetPages[0].Paper;
        Check("the labels 2⅝ inches wide, ⅛ apart, from 3/16 in", lefts.Count == 5 &&
              Math.Abs(lefts[0] - (page.X + 13.5 * dips)) < 1 && Math.Abs(lefts[1] - lefts[0] - 189 * dips) < 1 && Math.Abs(lefts[2] - lefts[0] - 198 * dips) < 1,
              string.Join(", ", lefts.Select(x => ((x - page.X) / dips).ToString("F1"))));
        Check("each row exactly an inch, from half an inch down", tops.Count == 10 &&
              Math.Abs(tops[0] - (page.Y + 36 * dips)) < 1 && tops.Zip(tops.Skip(1)).All(p => Math.Abs(p.Second - p.First - 72 * dips) < 0.5),
              string.Join(", ", tops.Take(3).Select(y => ((y - page.Y) / dips).ToString("F1"))));
        var label = sheet.Lines().OrderBy(l => l.AbsStart).First(l => l.AbsEnd > l.AbsStart);
        Check("a label's text 5¼ points in and 5 down", Math.Abs(label.X - (page.X + (13.5 + Labels.CellSide + Labels.TextIndent) * dips)) < 1.5 &&
              Math.Abs(label.Y - (page.Y + (36 + Labels.TextAbove) * dips)) < 1.5,
              $"{(label.X - page.X) / dips:F1}, {(label.Y - page.Y) / dips:F1} pt");
        Check("every label filled, the gaps empty", labels.Paragraphs.Count(p => p.Text == "Jane Smith") == 30);

        // Text taller than a label is cut off by its exact row, not let grow.
        var tall = Labels.Document(new LabelOptions { Text = string.Join("\n", Enumerable.Range(1, 8).Select(n => $"Line {n}")) });
        var tallCells = new Probe(Laid(tall, EditorViewMode.Page).Editor).TableCells();
        Check("an exact row does not grow for its text", tallCells.Select(c => c.Height).Max() < 72 * dips + 0.5,
              (tallCells.Select(c => c.Height).Max() / dips).ToString("F1"));

        // One label, on a sheet partly used: row 2, column 3.
        var one = Labels.Document(new LabelOptions { Text = "Solo", Single = true, Row = 2, Column = 3 });
        var filled = one.Paragraphs.Where(p => p.Text == "Solo").ToList();
        Check("a single label: only that one has the text", filled.Count == 1 && filled[0].Format.Cell is { Row: 1, Column: 4 },
              filled.Count == 1 ? filled[0].Format.Cell!.ToString() : filled.Count.ToString());

        // A sheet with room between rows: a spacer row between each two, as Word's.
        var gapped = Labels.Document(new LabelOptions { Text = "x", Product = LabelProduct.Default with { Vendor = "Custom", Height = 54, VerticalPitch = 72, Down = 4 } });
        var rowRules = gapped.Paragraphs[0].Format.Table!.RowHeights;
        Check("room between rows makes spacer rows", rowRules.SequenceEqual(new double[] { -54, -18, -54, -18, -54, -18, -54 }), string.Join(",", rowRules));
    }
}
