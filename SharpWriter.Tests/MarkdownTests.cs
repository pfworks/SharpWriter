using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Markdown (Phase 23): writing it, reading it, and the trip there and back.</summary>
public class MarkdownTests
{
    static readonly CharacterFormat Plain = CharacterFormat.Default;

    static Paragraph Styled(TextDocument d, string style, params Run[] runs) =>
        new(runs, StyleSheet.ApplyTo(ParagraphFormat.Default, d.Styles.Get(style)));

    static string Write(TextDocument d) => MarkdownWriter.Write(d, "doc-images").Text;

    // ---- writing ----------------------------------------------------------

    [Fact]
    public void Headings_go_one_deeper_under_a_title()
    {
        var d = new TextDocument();
        d = new TextDocument(new[]
        {
            Styled(d, "Title", new Run("The Garden", Plain)),
            Styled(d, "Heading 1", new Run("Roses", Plain)),
            Styled(d, "Heading 2", new Run("Pruning", Plain)),
        });
        Assert.Equal("# The Garden\n\n## Roses\n\n### Pruning\n", Write(d));

        var untitled = new TextDocument(new[] { Styled(d, "Heading 1", new Run("Roses", Plain)) });
        Assert.Equal("# Roses\n", Write(untitled));
    }

    [Fact]
    public void Emphasis_keeps_its_spaces_outside_and_neighbouring_runs_join()
    {
        var d = new TextDocument(new[]
        {
            new Paragraph(new[]
            {
                new Run("A ", Plain), new Run("bold ", Plain with { Bold = true }), new Run("word", Plain with { Bold = true }),
                new Run(", an ", Plain), new Run("italic", Plain with { Italic = true }), new Run(", ", Plain),
                new Run("gone", Plain with { Strikethrough = true }), new Run(" and ", Plain), new Run("under", Plain with { Underline = true }), new Run(".", Plain),
            }, ParagraphFormat.Default),
        });
        Assert.Equal("A **bold word**, an *italic*, ~~gone~~ and <u>under</u>.\n", Write(d));
    }

    [Fact]
    public void Lists_quotes_breaks_and_escapes()
    {
        var d = new TextDocument();
        d = new TextDocument(new[]
        {
            new Paragraph("Before", Plain),
            new Paragraph(new[] { new Run("One", Plain) }, ParagraphFormat.Default with { List = ListKind.Bullet }),
            new Paragraph(new[] { new Run("Inner", Plain) }, ParagraphFormat.Default with { List = ListKind.Number, ListLevel = 1 }),
            new Paragraph(new[] { new Run("Two", Plain) }, ParagraphFormat.Default with { List = ListKind.Bullet }),
            Styled(d, "Quote", new Run("Said" + TextDocument.LineBreak + "twice", Plain)),
            new Paragraph("1. not a list, *not* bold, $5 | [x] # x", Plain),
        });
        Assert.Equal("Before\n\n- One\n    1. Inner\n- Two\n\n> Said\\\n> twice\n\n1\\. not a list, \\*not\\* bold, \\$5 \\| \\[x\\] \\# x\n", Write(d));
    }

    [Fact]
    public void Tables_maths_notes_and_the_front_matter()
    {
        var d = TextDocument.FromText("See the table");
        d.Insert(d.Length, TableOperations.BuildTable(1, 2, 2));
        var t = d.Tables()[0];
        void Cell(int r, int c, string text) => d.Replace(d.StartOfParagraph(t.Cell(r, c)[0]), 0, DocumentFragment.FromText(text, Plain));
        Cell(0, 0, "Name"); Cell(0, 1, "Amount"); Cell(1, 0, "Ada"); Cell(1, 1, "£40 | more");
        d.Insert(d.Length, new DocumentFragment(new[]
        {
            Paragraph.Empty,
            new Paragraph(new[] { new Run("Area ", Plain), Run.ForEquation(new EquationContent { Latex = @"\pi r^2" }, Plain),
                                  Run.ForNote(new NoteContent { Kind = NoteKind.Footnote, Paragraphs = new[] { new Paragraph("A note.", Plain) } }, Plain) },
                          ParagraphFormat.Default),
            new Paragraph(new[] { Run.ForEquation(new EquationContent { Latex = "E = mc^2", Display = true }, Plain) }, ParagraphFormat.Default),
        }));
        d.Properties = new DocumentProperties { Title = "Sums \"and\" more", Author = "Ada" };
        var md = Write(d);
        Assert.StartsWith("---\ntitle: \"Sums \\\"and\\\" more\"\nauthor: \"Ada\"\n---\n", md);
        Assert.Contains("| Name | Amount |\n| --- | --- |\n| Ada | £40 \\| more |", md);
        Assert.Contains(@"Area $\pi r^2$[^1]", md);
        Assert.Contains("$$\nE = mc^2\n$$", md);
        Assert.EndsWith("[^1]: A note.\n", md);
    }

    [Fact]
    public void A_table_of_contents_is_links_to_the_headings_and_pictures_go_beside()
    {
        var d = new TextDocument();
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        d = new TextDocument(new[]
        {
            new Paragraph(new[] { Run.ForToc(new TocContent(), Plain) }, ParagraphFormat.Default),
            Styled(d, "Heading 1", new Run("Roses & Soil", Plain)),
            Styled(d, "Heading 2", new Run("Pruning", Plain)),
            new Paragraph(new[] { Run.ForImage(new ImageContent { Data = Convert.ToBase64String(png), Format = "png", AltText = "A dot" }, Plain) }, ParagraphFormat.Default),
        });
        var output = MarkdownWriter.Write(d, "my doc-images");
        Assert.Contains("**Contents**\n\n- [Roses & Soil](#roses--soil)\n    - [Pruning](#pruning)", output.Text.Replace("Roses \\& Soil", "Roses & Soil"));
        Assert.Contains("![A dot](my%20doc-images/picture-1.png)", output.Text);
        Assert.Equal("my doc-images/picture-1.png", output.Pictures[0].Path);
        Assert.Equal(png, output.Pictures[0].Bytes);
    }

    // ---- reading ----------------------------------------------------------

    static string Marked(TextDocument d) => string.Join("|", d.Paragraphs.Select(p => string.Concat(p.Runs.Select(r =>
        (r.Format.Bold ? "B" : "") + (r.Format.Italic ? "I" : "") + (r.Format.Strikethrough ? "S" : "") + (r.Format.Underline ? "U" : "") +
        (r.Format.FontFamily == MarkdownImporter.CodeFont ? "C" : "") + "[" + (r.Equation?.Latex ?? r.Text) + "]"))));

    [Theory]
    [InlineData("A **bold** and *italic* and ***both***.", "[A ]B[bold][ and ]I[italic][ and ]BI[both][.]")]
    [InlineData("__bold__ _it_ ~~gone~~ <u>under</u>", "B[bold][ ]I[it][ ]S[gone][ ]U[under]")]
    [InlineData("snake_case_name and 2 * 3 * 4", "[snake_case_name and 2 * 3 * 4]")]
    [InlineData("**unclosed and *half", "[**unclosed and *half]")]
    [InlineData(@"\*not\* `co*de*` [a link](http://x.y) <b>tag</b>", "[*not* ]C[co*de*][ ][a link][ tag]")]
    [InlineData("costs $5 and $6, but $x^2$ is maths", "[costs $5 and $6, but ][x^2][ is maths]")]
    public void Inline_markup(string markdown, string expected) => Assert.Equal(expected, Marked(MarkdownImporter.Read(markdown)));

    [Fact]
    public void Blocks_headings_lists_quotes_code_and_breaks()
    {
        var d = MarkdownImporter.Read(
            "Setext\n======\n\n## Atx ##\n\nA line  \nbroken and\njoined.\n\n- one\n- two\n  carried on\n    1. inner\n- three\n\n> quoted\n> still\n\n```\nx = 1\n  y\n```\n\n---\n\n    indented code\n");
        Assert.Equal(new[] { "Title", "Heading 1", "Normal", "Normal", "Normal", "Normal", "Normal", "Quote", "Normal", "Normal" },   // a lone # over ## is the title
                     d.Paragraphs.Select(p => p.Format.StyleName));
        Assert.Equal("A line" + TextDocument.LineBreak + "broken and joined.", d.Paragraphs[2].Text);
        Assert.Equal(new[] { (ListKind.Bullet, 0, "one"), (ListKind.Bullet, 0, "two carried on"), (ListKind.Number, 1, "inner"), (ListKind.Bullet, 0, "three") },
                     d.Paragraphs.Skip(3).Take(4).Select(p => (p.Format.List, p.Format.ListLevel, p.Text)));
        Assert.Equal("quoted still", d.Paragraphs[7].Text);
        Assert.Equal("x = 1" + TextDocument.LineBreak + "  y", d.Paragraphs[8].Text);
        Assert.Equal(MarkdownImporter.CodeFont, d.Paragraphs[8].Runs[0].Format.FontFamily);
        Assert.Equal("indented code", d.Paragraphs[9].Text);
    }

    [Fact]
    public void Tables_footnotes_front_matter_and_a_title()
    {
        var d = MarkdownImporter.Read(
            "---\ntitle: \"The Garden\"\nauthor: Ada\nkeywords: [roses, soil]\n---\n# The Garden\n\n## Roses\n\nText[^n].\n\n| Name | Amount |\n|:--|--:|\n| Ada | £40 \\| more |\n| Alan |\n\n[^n]: The note.\n");
        Assert.Equal(("The Garden", "Ada", "roses, soil"), (d.Properties.Title, d.Properties.Author, d.Properties.Keywords));
        Assert.Equal("Title", d.Paragraphs[0].Format.StyleName);
        Assert.Equal("Heading 1", d.Paragraphs[1].Format.StyleName);
        var note = d.Paragraphs[2].Runs.Single(r => r.Note != null).Note!;
        Assert.Equal("The note.", note.Paragraphs[0].Text);
        var table = Assert.Single(d.Tables());
        Assert.Equal((3, 2, 1), (table.RowCount, table.ColumnCount, table.Format.HeaderRows));
        Assert.Equal("£40 | more", d.Paragraphs[table.Cell(1, 1)[0]].Text);
        Assert.True(d.Paragraphs[table.Cell(0, 0)[0]].Runs[0].Format.Bold);
        Assert.Equal("", d.Paragraphs[table.Cell(2, 1)[0]].Text);
    }

    [Fact]
    public void Pictures_are_read_from_beside_the_file_or_named()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"md-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(folder, "pics"));
        try
        {
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
            File.WriteAllBytes(Path.Combine(folder, "pics", "a dot.png"), png);
            var d = MarkdownImporter.Read("![A dot](pics/a%20dot.png) and ![gone](missing.png)", folder);
            var picture = d.Paragraphs[0].Runs[0].Image!;
            Assert.Equal(("png", "A dot", 1), (picture.Format, picture.AltText, picture.PixelWidth));
            Assert.Contains("[gone]", d.GetText());
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---- there and back ---------------------------------------------------

    [Fact]
    public void A_document_goes_to_Markdown_and_back_as_it_was()
    {
        var md = "---\ntitle: \"Notes\"\n---\n# Notes\n\n## Part *one*\n\nSome **bold**, *italic*, ~~gone~~ and <u>under</u> text, $a^2$ and a note[^1].\\\nA second line.\n\n- one\n    1. inner\n- two\n\n> A quote.\n\n| A | B |\n| --- | --- |\n| 1 | 2 |\n\n[^1]: Noted.\n";
        var first = MarkdownImporter.Read(md);
        var again = MarkdownImporter.Read(MarkdownWriter.Write(first, "x").Text);
        Assert.Equal(Marked(first), Marked(again));
        Assert.Equal(first.Paragraphs.Select(p => (p.Format.StyleName, p.Format.List, p.Format.ListLevel)), again.Paragraphs.Select(p => (p.Format.StyleName, p.Format.List, p.Format.ListLevel)));
        Assert.Equal(first.Properties, again.Properties);
        Assert.Equal(MarkdownWriter.Write(first, "x").Text, MarkdownWriter.Write(again, "x").Text);
    }

    [Fact]
    public void A_line_after_a_line_break_that_looks_like_a_list_comes_back_as_text()
    {
        // FEATURES.md had one: "1. Dig", a line break, "2. Sow" lost its "2.".
        var d = new TextDocument(new[] { new Paragraph("Steps: 1. Dig" + TextDocument.LineBreak + "2. Sow" + TextDocument.LineBreak + "- Water") });
        var again = MarkdownImporter.Read(Write(d));
        Assert.Equal(d.Paragraphs[0].Text, again.Paragraphs[0].Text);
    }
}
