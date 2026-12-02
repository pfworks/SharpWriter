using System.Text;
using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Rich copy and paste (Phase 31): HTML for other programs, Windows' CF_HTML, and RTF pasted in.</summary>
public class RichClipboardTests
{
    static readonly CharacterFormat Plain = CharacterFormat.Default;

    static TextDocument Sample()
    {
        var styles = StyleSheet.CreateDefault();
        return new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("Roses", styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1"))),
            new Paragraph(new[]
            {
                new Run("Prune ", Plain), new Run("hard", Plain with { Bold = true }), new Run(" in <March> & ", Plain),
                new Run("see this", Plain with { Link = "https://example.com/a?b=1&c=2" }), new Run(".", Plain),
            }, ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center }),
            new Paragraph("Spade", Plain, ParagraphFormat.Default with { List = ListKind.Bullet }),
            new Paragraph("Shears", Plain, ParagraphFormat.Default with { List = ListKind.Bullet, ListLevel = 1 }),
            new Paragraph("Done.", Plain),
        }) { Styles = styles };
    }

    [Fact]
    public void HTML_has_headings_lettering_links_and_lists()
    {
        var html = HtmlWriter.Body(Sample());
        Assert.StartsWith("<h1", html);
        Assert.Contains("><b>Roses</b></span></h1>", html);   // the heading's bold is its style's
        Assert.Contains("<b>hard</b>", html);
        Assert.Contains(" in &lt;March&gt; &amp; ", html);
        Assert.Contains("<a href=\"https://example.com/a?b=1&amp;c=2\">", html);
        Assert.Contains("text-align:center", html);
        Assert.Contains("font-family:'Consolas'".Replace("Consolas", Plain.FontFamily), html);
        Assert.Matches("<ul><li[^>]*>.*Spade.*</li><ul><li[^>]*>.*Shears.*</li></ul></ul><p", html);
        Assert.EndsWith("Done.</span></p>", html);
    }

    [Fact]
    public void HTML_tables_keep_merged_cells_and_the_header()
    {
        var table = TableOperations.BuildTable(1, 2, 2, Plain, new TableFormat { HeaderRows = 1 }).Paragraphs.ToList();
        var d = new TextDocument(table.Append(new Paragraph("After.")).ToList());
        var html = HtmlWriter.Body(d);
        Assert.Equal(1, html.Split("<table").Length - 1);
        Assert.Equal(2, html.Split("<th").Length - 1);
        Assert.Equal(2, html.Split("<td").Length - 1);
        Assert.Contains("After.", html[html.IndexOf("</table>", StringComparison.Ordinal)..]);
    }

    [Theory]
    [InlineData("a  b", "a &nbsp;b")]
    [InlineData("x\u2028y", "x<br>y")]
    [InlineData("\"q\"", "&quot;q&quot;")]
    public void HTML_text_is_escaped_with_spacing_kept(string text, string expected) => Assert.Equal(expected, HtmlWriter.Escape(text));

    [Fact]
    public void CF_HTML_offsets_point_at_the_page_and_the_fragment()
    {
        var body = "<p>Café ✓</p>";
        var bytes = HtmlWriter.ClipboardHtml(body);
        var text = Encoding.UTF8.GetString(bytes);
        int Offset(string name) => int.Parse(System.Text.RegularExpressions.Regex.Match(text, name + @":(\d{10})").Groups[1].Value);
        Assert.Equal("<html>", Encoding.UTF8.GetString(bytes, Offset("StartHTML"), 6));
        Assert.Equal(body, Encoding.UTF8.GetString(bytes, Offset("StartFragment"), Offset("EndFragment") - Offset("StartFragment")));
        Assert.Equal(bytes.Length, Offset("EndHTML"));
    }

    static DocumentFragment Paste(string rtf, TextDocument? target = null) =>
        ClipboardImport.FromRtf(Encoding.Latin1.GetBytes(rtf), target ?? TextDocument.FromText("x"))!;

    [Fact]
    public void RTF_part_of_a_paragraph_pastes_into_the_one_at_the_caret()
    {
        var f = Paste(@"{\rtf1\ansi{\fonttbl{\f0 Georgia;}}\pard\f0\fs24 Some {\b bold} words}" + "\0\0\0");
        Assert.Single(f.Paragraphs);
        Assert.Equal("Some bold words", f.Text);
        Assert.True(f.Paragraphs[0].Runs.Single(r => r.Text == "bold").Format.Bold);
        Assert.Equal("Georgia", f.Paragraphs[0].Runs[0].Format.FontFamily);
    }

    [Fact]
    public void RTF_whole_paragraphs_bring_their_marks()
    {
        var f = Paste(@"{\rtf1\ansi\pard One\par\pard Two\par}");
        Assert.Equal(new[] { "One", "Two", "" }, f.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void RTF_changes_are_taken_as_they_stand_and_comments_left_behind()
    {
        var f = Paste(@"{\rtf1\ansi{\*\revtbl{Unknown;}{Jo Marsh;}}\pard Keep{\deleted\revauthdel1 gone} this " +
                      @"{\*\atrfstart 1}noted{\*\atrfend 1}{\*\atnid JM}{\*\atnauthor Jo Marsh}\chatn{\*\annotation{\*\atnref 1}\pard Why?}}");
        Assert.Equal("Keep this noted", f.Text);
        Assert.All(f.Paragraphs.SelectMany(p => p.Runs), r => Assert.True(r.Format.Revision == null && r.Format.Comments == null));
    }

    [Fact]
    public void RTF_cross_references_to_headings_not_here_become_their_words()
    {
        var rtf = @"{\rtf1\ansi\pard See {\field{\*\fldinst { REF _Ref9 \\h }}{\fldrslt {Part 2}}} now.}";
        Assert.Equal("See Part 2 now.", Paste(rtf).Text);

        var styles = StyleSheet.CreateDefault();
        var target = new TextDocument(new[] { new Paragraph(new[] { new Run("Part 2", styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1"))) }) { Styles = styles };
        // Named by a heading the paste brings: kept a reference.
        var withHeading = @"{\rtf1\ansi{\stylesheet{\s1 heading 1;}}\pard\s1\outlinelevel0{\*\bkmkstart _Ref9}Part 2{\*\bkmkend _Ref9}\par\pard See {\field{\*\fldinst { REF _Ref9 \\h }}{\fldrslt {Part 2}}} now.}";
        Assert.Contains(Paste(withHeading, target).Paragraphs.SelectMany(p => p.Runs), r => r.CrossRef?.Heading == "Part 2");
    }

    [Fact]
    public void Word_made_RTF_pastes_whole_with_its_formatting()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "word-sample.rtf"));
        var read = Revisions.Resolved(RtfImporter.Read(bytes));
        var f = ClipboardImport.FromRtf(bytes, TextDocument.FromText(""))!;
        Assert.Equal(read.Paragraphs.Select(p => p.Text), f.Paragraphs.Take(read.Paragraphs.Count).Select(p => p.Text));
        Assert.Equal(read.Paragraphs.SelectMany(p => p.Runs).Count(r => r.Format.Bold), f.Paragraphs.SelectMany(p => p.Runs).Count(r => r.Format.Bold));
        Assert.Equal(read.Tables().Count, new TextDocument(f.Paragraphs.ToList()).Tables().Count);
        Assert.All(f.Paragraphs, p => Assert.Null(p.Format.SectionEnd));
    }

    [Fact]
    public void Not_RTF_is_nothing_to_paste() => Assert.Null(ClipboardImport.FromRtf(Encoding.ASCII.GetBytes("hello"), TextDocument.FromText("")));
}
