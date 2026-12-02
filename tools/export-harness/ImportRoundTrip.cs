using SharpWriter;
using SharpWriter.Import;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Exports documents to RTF and to DOCX and reads them back with the
/// importers: whatever the format can carry should come back as it went out.
/// Checked field by field, so a failure names what was lost.
/// </summary>
static class ImportRoundTrip
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static readonly byte[] TinyPng =
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        0x00, 0x00, 0x00, 0x40, 0x00, 0x00, 0x00, 0x20,   // 64 x 32
        0x08, 0x06, 0x00, 0x00, 0x00, 0x11, 0x22, 0x33, 0x44,
    };

    internal static TextDocument Formatted(bool floated)
    {
        var f = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        var picture = new ImageContent
        {
            Data = Convert.ToBase64String(TinyPng),
            Format = "png",
            PixelWidth = 64,
            PixelHeight = 32,
            Width = 96,
            Height = 48,
        };

        var unicode = "Unicode: caf" + (char)0xE9 + " " + (char)0x2014 + " " + (char)0x6771 + (char)0x4EAC + " " + (char)0x20AC;

        var document = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("Plain ", f),
                new Run("bold ", f with { Bold = true }),
                new Run("italic red ", f with { FontFamily = "Georgia", FontSize = 16, Italic = true, Foreground = "#D02020" }),
                new Run("underlined struck ", f with { Underline = true, Strikethrough = true }),
                new Run("highlighted", f with { Highlight = "#FFFF00" }),
            }, new ParagraphFormat
            {
                Alignment = ParagraphAlignment.Justify,
                SpaceBefore = 6, SpaceAfter = 12, LineSpacing = 1.5,
                IndentLeft = 36, IndentRight = 18, FirstLineIndent = 18,
            }),
            new Paragraph("Centred", f, new ParagraphFormat { Alignment = ParagraphAlignment.Center }),
            new Paragraph("Right", f, new ParagraphFormat { Alignment = ParagraphAlignment.Right }),
            new Paragraph("Bullet one", f, new ParagraphFormat { List = ListKind.Bullet }),
            new Paragraph("Bullet nested", f, new ParagraphFormat { List = ListKind.Bullet, ListLevel = 1 }),
            new Paragraph("Bullet indented", f, new ParagraphFormat { List = ListKind.Bullet, IndentLeft = 18 }),
            new Paragraph("Number one", f, new ParagraphFormat { List = ListKind.Number }),
            new Paragraph("Number nested", f, new ParagraphFormat { List = ListKind.Number, ListLevel = 2 }),
            new Paragraph("Number two", f, new ParagraphFormat { List = ListKind.Number }),
            new Paragraph(unicode, f),
            new Paragraph("Braces {page} and \\ backslash\tand a tab" + TextDocument.LineBreak + "and a line break", f),
            new Paragraph(new[] { new Run("Picture: ", f), Run.ForImage(picture, f), new Run(" after", f) }, new ParagraphFormat()),
            new Paragraph(new[] { Run.ForImage(picture with { Wrap = floated ? ImageWrap.Right : ImageWrap.None }, f), new Run("Beside a floated picture", f) }, new ParagraphFormat()),
            new Paragraph("", f),
        });

        document.Header = new PageFurniture
        {
            Left = "Report", Center = "Draft", Right = "Page {page} of {pages}", ShowOnFirstPage = false,
            Format = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 9, Foreground = "#555555" },
        };
        document.Footer = new PageFurniture { Center = "Confidential", ShowOnFirstPage = false };
        return document;
    }

    /// <summary>Runs merged where their formats match, so a split in one place and not the other is no difference.</summary>
    static List<(string Text, CharacterFormat Format)> Runs(Paragraph paragraph)
    {
        var runs = new List<(string, CharacterFormat)>();
        foreach (var run in paragraph.Runs)
        {
            if (run.Length == 0) continue;

            // A picture has no font to show; DOCX gives its run no formatting at all.
            if (run.IsImage) { runs.Add(("<picture>", CharacterFormat.Default)); continue; }

            var format = run.Format.Foreground == "#000000" ? run.Format with { Foreground = "" } : run.Format;
            if (runs.Count > 0 && runs[^1].Item2 == format && !run.IsImage)
                runs[^1] = (runs[^1].Item1 + run.Text, format);
            else
                runs.Add((run.Text, format));
        }
        return runs;
    }

    static string Describe(CharacterFormat f) =>
        $"{f.FontFamily} {f.FontSize}{(f.Bold ? " b" : "")}{(f.Italic ? " i" : "")}{(f.Underline ? " u" : "")}" +
        $"{(f.Strikethrough ? " s" : "")} ink={f.Foreground} hl={f.Highlight}";

    static string Describe(ParagraphFormat f) =>
        $"{f.Alignment} sb={f.SpaceBefore} sa={f.SpaceAfter} ls={f.LineSpacing} li={f.IndentLeft} ri={f.IndentRight} " +
        $"fi={f.FirstLineIndent} list={f.List}/{f.ListLevel}";

    static TextDocument RoundTrip(TextDocument document, string path)
    {
        if (path.EndsWith(".docx"))
        {
            ExportHelper.ExportToDocx(document, path, "round trip");
            return DocxImporter.Read(File.ReadAllBytes(path));
        }
        ExportHelper.ExportToRtf(document, path, "round trip");
        return RtfImporter.Read(File.ReadAllBytes(path));
    }

    public static int Go(string directory)
    {
        Format("rtf", directory);
        Console.WriteLine();
        Format("docx", directory);
        Console.WriteLine();
        SectionsRoundTrip("rtf", directory);
        SectionsRoundTrip("docx", directory);
        SectionsPdf(directory);
        Console.WriteLine(_failures == 0 ? "ALL IMPORT ROUND-TRIP CHECKS PASSED" : $"{_failures} IMPORT ROUND-TRIP CHECK(S) FAILED");
        return _failures;
    }

    static readonly PageSetup A4Landscape = new()
    {
        Paper = PaperSize.A4, Orientation = PageOrientation.Landscape,
        MarginLeft = 54, MarginRight = 54, MarginTop = 36, MarginBottom = 36,
        Columns = 2, ColumnSpacing = 27, LineBetween = true, ColumnShares = PageSetup.NarrowLeft,
    };

    /// <summary>
    /// Three sections: a Letter report with its own header and footer; a
    /// landscape A4 appendix carrying on continuously, sharing the report's
    /// header but with a footer of its own; then back matter on a new Letter
    /// page whose header is left off its first page, with the footer linked.
    /// </summary>
    internal static TextDocument Sectioned()
    {
        var f = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 };
        var paragraphs = new List<Paragraph>
        {
            new("Report, first paragraph", f), new("Report, last paragraph", f),
            new("Appendix, first paragraph", f), new("Appendix, last paragraph", f),
            new("Back matter", f),
        };

        Paragraph Ending(Paragraph p, SectionFormat s) => p.WithFormat(p.Format with { SectionEnd = s });
        Paragraph Broken(Paragraph p, BreakKind kind) => p.WithFormat(p.Format with { BreakBefore = kind });

        // A column break inside the appendix's columns, and a page break
        // before the back matter (which a next-page section starts anyway).
        paragraphs[3] = Broken(paragraphs[3], BreakKind.Column);
        paragraphs[4] = Broken(paragraphs[4], BreakKind.Page);

        var furniture = CharacterFormat.Default with { FontFamily = "Arial", FontSize = 9, Foreground = "#555555" };
        paragraphs[1] = Ending(paragraphs[1], new SectionFormat
        {
            Setup = PageSetup.Default,
            Header = new PageFurniture { Left = "Report", Format = furniture },
            Footer = new PageFurniture { Right = "Page {page}", Format = furniture },
            Break = SectionStart.Continuous,
            PageNumberFormat = PageNumberFormat.LowerRoman,
        });
        paragraphs[3] = Ending(paragraphs[3], new SectionFormat
        {
            Setup = A4Landscape,
            HeaderLinked = true,
            Footer = new PageFurniture { Center = "Appendix", Format = furniture },
            Break = SectionStart.NextPage,
            PageNumberStart = 1,
        });

        return new TextDocument(paragraphs)
        {
            FinalSection = new SectionFormat
            {
                Setup = PageSetup.Default with { MarginLeft = 90 },
                Header = new PageFurniture { Center = "Back matter", ShowOnFirstPage = false, Format = furniture },
                FooterLinked = true,
                PageNumberStart = 7,
            },
        };
    }

    static string Describe(SectionRegion s) =>
        $"[{s.FirstParagraph}-{s.LastParagraph}] {s.Start} {s.Setup.Paper.Name} {s.Setup.Orientation} " +
        $"m{s.Setup.MarginLeft:0}/{s.Setup.MarginRight:0}/{s.Setup.MarginTop:0}/{s.Setup.MarginBottom:0} " +
        $"cols={s.Setup.Columns}/{s.Setup.ColumnSpacing:0}{(s.Setup.LineBetween ? " lined" : "")}" +
        $"{(s.Setup.HasUnequalColumns ? " widths=" + string.Join(":", s.Setup.ColumnWidths().Select(w => w.ToString("0"))) : "")} " +
        $"h=\"{s.Header.Left}|{s.Header.Center}|{s.Header.Right}\"{(s.Header.IsEmpty || s.Header.ShowOnFirstPage ? "" : " not-first")}" +
        $"{(s.Format.HeaderLinked ? " linked" : "")} " +
        $"f=\"{s.Footer.Left}|{s.Footer.Center}|{s.Footer.Right}\"{(s.Format.FooterLinked ? " linked" : "")}" +
        $"{(s.Format.PageNumberStart is { } start ? $" pages-from-{start}" : "")}" +
        $"{(s.Format.PageNumberFormat != PageNumberFormat.Decimal ? $" numbered-{s.Format.PageNumberFormat}" : "")}";

    static void SectionsRoundTrip(string extension, string directory)
    {
        Console.WriteLine($"{extension.ToUpperInvariant()} round trip: sections");
        var original = Sectioned();
        var back = RoundTrip(original, Path.Combine(directory, $"roundtrip-sections.{extension}"));

        Check("the same paragraphs", original.Paragraphs.Select(p => p.Text).SequenceEqual(back.Paragraphs.Select(p => p.Text)),
              string.Join(" | ", back.Paragraphs.Select(p => p.Text)));
        // A break at the top of a section's new page is left out (Sections.RedundantBreaks):
        // #Writer ignores it, and Word would leave a blank page for it.
        var redundant = Sections.RedundantBreaks(original.Paragraphs);
        var expected = original.Paragraphs.Select(p => redundant.Contains(p) ? BreakKind.None : p.Format.BreakBefore);
        Check("the same page and column breaks, less one at the top of a section's new page",
              redundant.Count == 1 && expected.SequenceEqual(back.Paragraphs.Select(p => p.Format.BreakBefore)),
              string.Join(",", back.Paragraphs.Select(p => p.Format.BreakBefore)));

        if (extension == "docx")
        {
            // Section properties have a fixed child order; out of it, Word calls the file corrupt.
            using var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(
                Path.Combine(directory, "roundtrip-sections.docx"), false);
            var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).ToList();
            Check("the DOCX is valid Open XML", errors.Count == 0,
                  string.Join("; ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
        }

        var (before, after) = (original.Sections(), back.Sections());
        Check("the same three sections", after.Count == before.Count, $"{after.Count}");
        for (var i = 0; i < Math.Min(before.Count, after.Count); i++)
            Check($"section {i + 1}: page, start, header and footer", Describe(before[i]) == Describe(after[i]),
                  Describe(before[i]) == Describe(after[i]) ? Describe(after[i]) : $"{Describe(before[i])}  ->  {Describe(after[i])}");
    }

    /// <summary>A PDF's pages: each sheet's size, from its MediaBox, in order.</summary>
    static void SectionsPdf(string directory)
    {
        Console.WriteLine("PDF: sections");
        var path = Path.Combine(directory, "roundtrip-sections.pdf");
        ExportHelper.ExportToPdf(Sectioned(), path, "sections");

        // Each page's MediaBox is written in the clear.
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var boxes = System.Text.RegularExpressions.Regex.Matches(text, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]")
            .Select(m => $"{double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture):0}x" +
                         $"{double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture):0}")
            .ToList();

        // The continuous break into a page of another size cannot share a page.
        Check("one page per section, each its own size", boxes.SequenceEqual(new[] { "612x792", "842x595", "612x792" }),
              string.Join(" ", boxes));

        // But into columns and out again on the same page, it can.
        var paragraphs = Enumerable.Range(0, 7).Select(i => new Paragraph($"Paragraph {i}: " + string.Concat(Enumerable.Repeat("columns in a PDF. ", 8)))).ToList();
        Paragraph Ending(Paragraph p, PageSetup s) => p.WithFormat(p.Format with { SectionEnd = new SectionFormat { Setup = s, Break = SectionStart.Continuous } });
        paragraphs[0] = Ending(paragraphs[0], PageSetup.Default);
        paragraphs[5] = Ending(paragraphs[5], PageSetup.Default with { Columns = 2 });
        var mixedPath = Path.Combine(directory, "roundtrip-columns.pdf");
        ExportHelper.ExportToPdf(new TextDocument(paragraphs) { PageSetup = PageSetup.Default }, mixedPath, "columns");
        var pagesInMixed = System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(mixedPath)), @"/MediaBox").Count;
        Check("one column, two balanced columns and one column again share a single PDF page", pagesInMixed == 1, $"{pagesInMixed} pages");

        // A table cell holding more than a page: the PDF must run it on, not refuse it.
        var tall = TextDocument.FromText("Before the table.");
        tall.Insert(tall.Length, TableOperations.BuildTable(1, 1, 2));
        var cell = tall.StartOfParagraph(tall.Tables()[0].Cell(0, 0)[0]);
        tall.Replace(cell, 0, DocumentFragment.FromText(string.Concat(Enumerable.Repeat("A cell taller than a page. ", 900))));
        var tallPath = Path.Combine(directory, "tall-row.pdf");
        string? failure = null;
        try { ExportHelper.ExportToPdf(tall, tallPath, "tall row"); }
        catch (Exception e) { failure = e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
        var tallPages = failure == null
            ? System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(tallPath)), @"/MediaBox").Count
            : 0;
        Check("a table cell taller than a page runs on across PDF pages", failure == null && tallPages >= 2,
              failure ?? $"{tallPages} pages");

        // A long table with a header row, which the editor repeats on each page.
        // (Whether it does is for looking at: the PDF's text is compressed.)
        var headed = TextDocument.FromText("Before the table.");
        headed.Insert(headed.Length, TableOperations.BuildTable(1, 80, 2));
        var headedTable = headed.Tables()[0];
        for (var row = 79; row >= 0; row--)
            for (var column = 1; column >= 0; column--)
                headed.Replace(headed.StartOfParagraph(headed.Tables()[0].Cell(row, column)[0]), 0,
                    DocumentFragment.FromText(row == 0 ? $"Head {(char)('A' + column)}" : $"Row {row}, column {column + 1}"));
        headedTable = headed.Tables()[0];
        var (headedStart, headedLength) = headed.SpanOf(headedTable);
        headed.Replace(headedStart, headedLength, TableOperations.WithFormat(headedTable, headed.Paragraphs,
            headedTable.Format with { HeaderRows = 2, HeaderShading = "#D9D9D9" }));
        var headedPath = Path.Combine(directory, "header-rows.pdf");
        failure = null;
        try { ExportHelper.ExportToPdf(headed, headedPath, "header rows"); }
        catch (Exception e) { failure = e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
        var headedPages = failure == null
            ? System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(headedPath)), @"/MediaBox").Count
            : 0;
        Check("a table with a header row exports across PDF pages", failure == null && headedPages >= 2,
              failure ?? $"{headedPages} pages, {headedPath}");

        // Its two header rows survive DOCX and RTF.
        foreach (var extension in new[] { "docx", "rtf" })
        {
            var headedBack = RoundTrip(headed, Path.Combine(directory, $"header-rows.{extension}"));
            var rows = headedBack.Paragraphs.First(p => p.Format.InTable).Format.Table!.HeaderRows;
            Check($"{extension}: two header rows come back as two", rows == 2, $"{rows}");
        }

        // Page numbers restarting: four sections of two pages each, the second
        // restarting at 1, the third carrying on from it on pages of its own,
        // and the fourth restarting at 20 — the first written i, ii and the last
        // lettered. The editor fills each page's number in as it lays it out; whether they read
        // i ii 1 2 3 4 T U is for looking at.
        var numbered = new List<Paragraph>();
        for (var i = 0; i < 4 * 70; i++) numbered.Add(new Paragraph($"Section {i / 70 + 1}, paragraph {i % 70 + 1}."));
        Paragraph Restart(Paragraph p, int? start) => p.WithFormat(p.Format with
        {
            SectionEnd = new SectionFormat { Footer = new PageFurniture { Center = "Page {page} of {pages}" }, FooterLinked = start != null, PageNumberStart = start },
        });
        numbered[69] = Restart(numbered[69], null);
        numbered[69] = numbered[69].WithFormat(numbered[69].Format with
        {
            SectionEnd = numbered[69].Format.SectionEnd! with { PageNumberFormat = PageNumberFormat.LowerRoman },
        });
        numbered[139] = Restart(numbered[139], 1);
        numbered[209] = numbered[209].WithFormat(numbered[209].Format with { SectionEnd = new SectionFormat { FooterLinked = true } });
        var numberedDocument = new TextDocument(numbered)
        {
            FinalSection = new SectionFormat { FooterLinked = true, PageNumberStart = 20, PageNumberFormat = PageNumberFormat.UpperLetter },
        };
        var numberedPath = Path.Combine(directory, "page-numbers.pdf");
        failure = null;
        try { ExportHelper.ExportToPdf(numberedDocument, numberedPath, "page numbers"); }
        catch (Exception e) { failure = e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
        var numberedPages = failure == null
            ? System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(numberedPath)), @"/MediaBox").Count
            : 0;
        Check("a document whose sections restart page numbering exports to PDF", failure == null && numberedPages == 8,
              failure ?? $"{numberedPages} pages, {numberedPath}");

        // Breaks: in two lined columns, a column break moves to the second
        // column and a page break to the next page; then, in one column, a page
        // break and a column break (which is a page break there) each start a
        // page. Five pages, and the first is for looking at.
        Paragraph P(string text, BreakKind kind = BreakKind.None) =>
            new Paragraph(text).WithFormat(ParagraphFormat.Default with { BreakBefore = kind });
        var breaks = new List<Paragraph>
        {
            P("A1, first column."), P("A2, first column."), P("A3, first column."),
            P("A4, after a column break: second column.", BreakKind.Column),
            P("A5, after a page break: page 2.", BreakKind.Page), P("A6, still page 2."),
            P("B1, a section of one column: page 3."), P("B2, after a page break: page 4.", BreakKind.Page),
            P("B3, after a column break in one column: page 5.", BreakKind.Column),
        };
        breaks[5] = breaks[5].WithFormat(breaks[5].Format with
        {
            SectionEnd = new SectionFormat { Setup = PageSetup.Default with { Columns = 2, LineBetween = true } },
        });
        var breaksPath = Path.Combine(directory, "breaks.pdf");
        failure = null;
        try { ExportHelper.ExportToPdf(new TextDocument(breaks), breaksPath, "breaks"); }
        catch (Exception e) { failure = e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
        var breaksPages = failure == null
            ? System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(breaksPath)), @"/MediaBox").Count
            : 0;
        Check("page and column breaks start the PDF's pages and columns", failure == null && breaksPages == 5,
              failure ?? $"{breaksPages} pages, {breaksPath}");
    }

    static void Format(string extension, string directory)
    {
        var name = extension.ToUpperInvariant();

        Console.WriteLine($"{name} round trip: formatting");
        var original = Formatted(floated: true);
        var back = RoundTrip(original, Path.Combine(directory, $"roundtrip-formatted.{extension}"));

        Check("the same paragraphs, with the same text",
              original.Paragraphs.Select(p => p.Text).SequenceEqual(back.Paragraphs.Select(p => p.Text)),
              string.Join(" | ", back.Paragraphs.Select(p => p.Text)));

        var count = Math.Min(original.Paragraphs.Count, back.Paragraphs.Count);
        for (var i = 0; i < count; i++)
        {
            var (a, b) = (original.Paragraphs[i], back.Paragraphs[i]);
            var label = a.Text.Length > 0 ? a.Text[..Math.Min(18, a.Text.Length)] : "(empty)";

            Check($"paragraph format: {label}", Describe(a.Format) == Describe(b.Format),
                  Describe(a.Format) == Describe(b.Format) ? "" : $"{Describe(a.Format)}  ->  {Describe(b.Format)}");

            var (ra, rb) = (Runs(a), Runs(b));
            var same = ra.Count == rb.Count && ra.Zip(rb).All(p => p.First.Text == p.Second.Text &&
                                                                  Describe(p.First.Format) == Describe(p.Second.Format));
            if (a.Text.Length > 0)
                Check($"runs and their formats: {label}", same,
                      same ? "" : string.Join("; ", rb.Select(r => $"\"{r.Text}\" {Describe(r.Format)}")));
        }

        var image = back.Paragraphs.SelectMany(p => p.Runs).FirstOrDefault(r => r.IsImage)?.Image;
        {
            var floated = back.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsImage).Select(r => r.Image!.Wrap).ToList();
            Check("a floated picture floats on the same side", floated.SequenceEqual(new[] { ImageWrap.None, ImageWrap.Right }),
                  string.Join(",", floated));
        }

        Check("the picture comes back: bytes, pixels and size",
              image != null && image.ToBytes().SequenceEqual(TinyPng) &&
              (image.PixelWidth, image.PixelHeight, image.Width, image.Height) == (64, 32, 96.0, 48.0),
              image == null ? "no picture" : $"{image.PixelWidth}x{image.PixelHeight} at {image.Width}x{image.Height}");

        Check("the header's three slots, page fields included",
              (back.Header.Left, back.Header.Center, back.Header.Right) == ("Report", "Draft", "Page {page} of {pages}"),
              $"{back.Header.Left} / {back.Header.Center} / {back.Header.Right}");
        Check("the header's format", Describe(back.Header.Format) == Describe(original.Header.Format), Describe(back.Header.Format));
        Check("the footer", back.Footer.Center == "Confidential" && back.Footer.Left == "" && back.Footer.Right == "");
        Check("not on the first page", !back.Header.ShowOnFirstPage && !back.Footer.ShowOnFirstPage);

        Console.WriteLine();
        Console.WriteLine($"{name} round trip: a table with merged cells");
        var merged = Merged.Document();
        var table = merged.Paragraphs.First(p => p.Format.InTable).Format.Table!;
        merged.MapParagraphFormat(0, merged.Length, f => f.Table == null ? f : f with { Table = f.Table with { HeaderShading = "#C0C0C0" } });
        var tall = merged.GetText().IndexOf("Tall", StringComparison.Ordinal);
        merged.MapCharacterFormat(tall, 4, f => f with { Highlight = "#00FF00", Bold = true });
        var mergedBack = RoundTrip(merged, Path.Combine(directory, $"roundtrip-merged.{extension}"));

        var (before, after) = (merged.Tables().Single(), mergedBack.Tables().SingleOrDefault());
        Check("one table, the same size", after != null && (after.RowCount, after.ColumnCount) == (before.RowCount, before.ColumnCount),
              after == null ? "no table" : $"{after.RowCount}x{after.ColumnCount}");
        if (after != null)
        {
            var shapes = (TableRegion r) => string.Join(" ", r.Cells().Select(c => c.ToString()));
            Check("the same cells, spans included", shapes(before) == shapes(after), shapes(after));

            var texts = (TextDocument d, TableRegion r) => string.Join(" ",
                r.Cells().Select(c => string.Join("/", r.Cell(c.Row, c.Column).Select(i => d.Paragraphs[i].Text))));
            Check("with the same text in each", texts(merged, before) == texts(mergedBack, after), texts(mergedBack, after));

            var tallRun = mergedBack.Paragraphs.SelectMany(p => p.Runs).FirstOrDefault(r => r.Text == "Tall");
            Check("formatting inside a cell, highlight included",
                  tallRun is { Format: { Bold: true, Highlight: "#00FF00" } },
                  tallRun == null ? "no run" : Describe(tallRun.Format));

            var f = after.Format;
            Check("header row, shading and borders",
                  f.HeaderRow && f.HeaderShading == "#C0C0C0" && Math.Abs(f.BorderWidth - table.BorderWidth) < 0.01 && f.BorderColor == table.BorderColor,
                  $"header={f.HeaderRow} shading={f.HeaderShading} border={f.BorderWidth} {f.BorderColor}");
            Check("columns filling the page's width", Math.Abs(f.ColumnWidths.Sum() - PageSetup.Default.ContentWidth) < 1,
                  string.Join(",", f.ColumnWidths));
        }
        Check("and the text around the table",
              merged.Paragraphs.Where(p => !p.Format.InTable).Select(p => p.Text)
                    .SequenceEqual(mergedBack.Paragraphs.Where(p => !p.Format.InTable).Select(p => p.Text)),
              string.Join(" | ", mergedBack.Paragraphs.Where(p => !p.Format.InTable).Select(p => p.Text)));

    }
}
