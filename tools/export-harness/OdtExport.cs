using System.IO.Compression;
using System.Xml.Linq;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>OpenDocument Text (56): a document with a little of everything, written as .odt and read back the same. The file goes to Word.</summary>
static class OdtExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static TextDocument Sample()
    {
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Georgia", FontSize = 11 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        Paragraph P(ParagraphFormat format, params Run[] runs) => new(runs, format);
        Run R(string text, CharacterFormat? f = null) => new(text, f ?? body);
        var normal = ParagraphFormat.Default;
        var heading = sheet.Get("Heading 1");

        var table = TableOperations.BuildTable(1, 3, 3).Paragraphs.Where(p => p.Format.InTable).ToList();
        var tableFormat = table[0].Format.Table! with { HeaderRows = 1, HeaderShading = "#D9E2F3", BorderWidth = 0.75, BorderColor = "#000000" };
        Paragraph Cell(int row, int column, string text, int columnSpan = 1) =>
            new(new[] { new Run(text, body) }, normal.WithTableLevels(new[] { new TableLevel(tableFormat, new TableCellRef { Row = row, Column = column, ColumnSpan = columnSpan }) }));
        var innerFormat = new TableFormat { Id = 2, RowCount = 1, ColumnCount = 2 };
        Paragraph Inner(int column, string text) =>
            new(new[] { new Run(text, body) }, normal.WithTableLevels(new[]
            {
                new TableLevel(tableFormat, new TableCellRef { Row = 2, Column = 2 }),
                new TableLevel(innerFormat, new TableCellRef { Row = 0, Column = column }),
            }));

        var picture = Float.TinyPng() with { Width = 36, Height = 36, AltText = "a dot" };
        var paragraphs = new List<Paragraph>
        {
            P(heading.Paragraph with { StyleName = "Heading 1" }, new Run("The Garden Report", heading.Character)),
            P(normal, R("Plain, "), R("bold", body with { Bold = true }), R(", "), R("italic", body with { Italic = true }), R(", "),
                      R("underlined", body with { Underline = true }), R(", "), R("red", body with { Foreground = "#C00000" }), R(", "),
                      R("highlighted", body with { Highlight = "#FFFF00" }), R(" and x"), R("2", body with { Position = VerticalPosition.Superscript }),
                      R(" with "), R("small caps", body with { SmallCaps = true }), R(" and a link to "), R("the site", body with { Link = "https://example.org/" }), R(".")),
            P(normal with { Alignment = ParagraphAlignment.Center, SpaceBefore = 12, KeepWithNext = true }, R("Centred,\ttabbed,\u2028broken,  two spaces.")),
            P(normal with { List = ListKind.Bullet }, R("A bullet")),
            P(normal with { List = ListKind.Bullet, ListLevel = 1 }, R("A bullet within it")),
            P(normal with { List = ListKind.Bullet }, R("Another bullet")),
            P(normal with { List = ListKind.Number }, R("First")),
            P(normal with { List = ListKind.Number }, R("Second")),
            P(normal, R("A picture "), Run.ForImage(picture, body), R(" in the line, a note"), Run.ForNote(new NoteContent { Kind = NoteKind.Footnote, Paragraphs = new List<Paragraph> { new("The footnote.") } }, body),
                      R(" and an endnote"), Run.ForNote(new NoteContent { Kind = NoteKind.Endnote, Paragraphs = new List<Paragraph> { new("The endnote.") } }, body), R(".")),
            P(normal, R("Figure "), Run.ForSequence(new SequenceContent("Figure"), body), R(": a caption, an index mark"), Run.ForIndexMark(new IndexMarkContent("Fruit:Apples"), body),
                      R(", a date "), Run.ForDateField(new DateFieldContent(DateFieldKind.Date, "d MMMM yyyy"), body), R(", an equation "),
                      Run.ForEquation(new EquationContent { Latex = @"E = mc^2" }, body), R(" and hidden text"), R(" (hidden)", body with { Hidden = true }), R(".")),
            P(normal, R("Commented words.", body with { Comments = "1" })),
            Cell(0, 0, "Name"), Cell(0, 1, "Kind"), Cell(0, 2, "Count"),
            Cell(1, 0, "Two columns merged", columnSpan: 2), Cell(1, 2, "3"),
            Cell(2, 0, "Plums"), Cell(2, 1, "Stone fruit"), Inner(0, "inner one"), Inner(1, "inner two"),
            P(normal with { BreakBefore = BreakKind.Page, Box = new ParagraphBox { Fill = "#EEEEEE", Edges = BoxEdges.All, BorderWidth = 1 } }, R("A boxed paragraph on a new page.")),
            P(normal with { SectionEnd = SectionFormat.Default with { Setup = PageSetup.Default, Header = PageFurniture.Empty with { Center = "Report" }, Footer = PageFurniture.Empty with { Right = "Page {page} of {pages}" } } }, R("The end of the first section.")),
            P(normal, R("The second section, in landscape.")),
        };
        var document = new TextDocument(paragraphs)
        {
            Styles = sheet,
            Properties = new DocumentProperties { Title = "The Garden", Author = "A. Gardener", Keywords = "roses, soil", Created = new DateTime(2024, 3, 3, 9, 30, 0) },
        };
        document.Comments = new[] { new Comment { Id = 1, Author = "A. Gardener", Date = new DateTime(2025, 1, 2, 10, 0, 0), Text = "Is this right?" } };
        document.FinalSection = document.FinalSection with
        {
            Setup = PageSetup.Default with { Orientation = PageOrientation.Landscape },
            Header = PageFurniture.Empty with { Left = "Second section" },
        };
        return document;
    }

    /// <summary>What a reader of the file should find: each paragraph's words and what it is, the objects, the sections.</summary>
    static string Describe(TextDocument d)
    {
        string Kind(Paragraph p) =>
            (p.Format.StyleName != StyleSheet.NormalStyle ? $"[{p.Format.StyleName}]" : "") +
            (p.Format.IsList ? $"[{p.Format.List} {p.Format.ListLevel}]" : "") +
            (p.Format.TableLevels() is { Count: > 0 } t ? "[" + string.Join(">", t.Select(l => $"{l.Cell.Row},{l.Cell.Column}{(l.Cell.ColumnSpan > 1 ? "x" + l.Cell.ColumnSpan : "")}")) + "]" : "") +
            (p.Format.Alignment != ParagraphAlignment.Left ? $"[{p.Format.Alignment}]" : "") +
            (p.Format.BreakBefore != BreakKind.None ? "[break]" : "") + (p.Format.Box != null ? "[box]" : "") + (p.Format.KeepWithNext ? "[keep]" : "");
        string Run(Run r) => r.IsImage ? "<picture>" : r.IsNote ? $"<{r.Note!.Kind}: {r.Note.Text}>" : r.IsSequence ? $"<{r.Sequence!.Label}>" : r.IsIndexMark ? $"<index {r.IndexMark!.Entry}>"
            : r.IsDateField ? $"<{r.DateField!.FieldInstruction}>" : r.IsEquation ? $"<${r.Equation!.Latex}$>"
            : (r.Format.Bold ? "*" : "") + (r.Format.Italic ? "/" : "") + (r.Format.Underline ? "_" : "") + (r.Format.Foreground.Length > 0 ? r.Format.Foreground : "") +
              (r.Format.Highlight ?? "") + (r.Format.Position == VerticalPosition.Superscript ? "^" : "") + (r.Format.SmallCaps ? "sc" : "") + (r.Format.Hidden ? "hidden" : "") +
              (r.Format.Link != null ? "@" + r.Format.Link : "") + (r.Format.Comments != null ? "#" : "") + "'" + r.Text + "'";
        var lines = d.Paragraphs.Select(p => Kind(p) + string.Concat(p.Runs.Select(Run)));
        var sections = d.Sections().Select(s => $"{s.Setup.Orientation} header '{s.Header.Left}|{s.Header.Center}|{s.Header.Right}' footer '{s.Footer.Left}|{s.Footer.Center}|{s.Footer.Right}'");
        return string.Join("\n", lines.Concat(sections).Append($"comments: {string.Join(",", d.Comments.Select(c => c.Author + ":" + c.Text))}")
            .Append($"properties: {d.Properties.Title} / {d.Properties.Author} / {d.Properties.Keywords} / {d.Properties.Created:yyyy-MM-dd}"));
    }

    public static int Go(string directory)
    {
        Console.WriteLine("OpenDocument (56)");
        var document = Sample();
        var odt = Path.Combine(directory, "opendocument.odt");
        ExportHelper.ExportToOdt(document, odt, "opendocument.odt");

        var bytes = File.ReadAllBytes(odt);
        Check("the package: mimetype first and stored, as ODF requires", System.Text.Encoding.ASCII.GetString(bytes, 30, 8) == "mimetype" &&
              System.Text.Encoding.ASCII.GetString(bytes, 38, 39) == "application/vnd.oasis.opendocument.text");
        using (var zip = ZipFile.OpenRead(odt))
        {
            Check("its parts: content, styles, meta, the manifest, the pictures", new[] { "content.xml", "styles.xml", "meta.xml", "META-INF/manifest.xml" }.All(p => zip.GetEntry(p) != null) &&
                  zip.Entries.Count(e => e.FullName.StartsWith("Pictures/")) == 2);
            XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var content = XDocument.Load(zip.GetEntry("content.xml")!.Open());
            Check("ODF's own: a heading, nested lists, notes, a table in a table, a merged cell, a sequence, an index mark, a date",
                  content.Descendants(text + "h").Count() == 1 && content.Descendants(text + "list").Count() >= 3 && content.Descendants(text + "note").Count() == 2 &&
                  content.Descendants(table + "table").Count() == 2 && content.Descendants(table + "covered-table-cell").Any() && content.Descendants(text + "sequence").Any() &&
                  content.Descendants(text + "alphabetical-index-mark").Any() && content.Descendants(text + "date").Any());
            var styles = XDocument.Load(zip.GetEntry("styles.xml")!.Open());
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            Check("two master pages, their headers and footers, with ODF's page fields", styles.Descendants(style + "master-page").Count() == 2 &&
                  styles.Descendants(text + "page-number").Any() && styles.Descendants(text + "page-count").Any());
        }

        var read = SharpWriter.Import.OdtImporter.Read(bytes);
        var expected = Describe(document);
        var found = Describe(read);
        var wanted = expected.Split('\n');
        var got = found.Split('\n');
        var differ = wanted.Zip(got).Select((p, i) => (p, i)).Where(x => x.p.First != x.p.Second).Select(x => $"\n      line {x.i}: wrote {x.p.First}\n              read  {x.p.Second}").Take(6).ToList();
        Check("read back the same: every paragraph, its lettering and objects, the sections, comments and properties",
              found == expected, (wanted.Length != got.Length ? $"{wanted.Length} lines written, {got.Length} read" : "") + string.Concat(differ));
        Check("an .odt is known by its bytes, a .docx is not one", SharpWriter.Import.OdtImporter.LooksLikeOdt(bytes) &&
              !SharpWriter.Import.OdtImporter.LooksLikeOdt(File.ReadAllBytes(Path.Combine(directory, "date-fields.docx"))));
        return _failures;
    }
}
