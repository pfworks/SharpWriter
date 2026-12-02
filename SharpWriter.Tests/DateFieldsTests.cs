using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 52: date fields as Word's. Every expected result here is the one Word gave at 2:23:14 PM on 15 November 2026 (FEATURES.md, Phase 52).</summary>
public class DateFieldsTests
{
    private static readonly DateTime When = new(2026, 11, 15, 14, 23, 14);

    [Theory]
    [InlineData("M/d/yyyy", "11/15/2026")]
    [InlineData("dddd, MMMM d, yyyy", "Sunday, November 15, 2026")]
    [InlineData("MMMM d, yyyy", "November 15, 2026")]
    [InlineData("M/d/yy", "11/15/26")]
    [InlineData("yyyy-MM-dd", "2026-11-15")]
    [InlineData("d-MMM-yy", "15-Nov-26")]
    [InlineData("M.d.yyyy", "11.15.2026")]
    [InlineData("MMM. d, yy", "Nov. 15, 26")]
    [InlineData("d MMMM yyyy", "15 November 2026")]
    [InlineData("MMMM yy", "November 26")]
    [InlineData("MMM-yy", "Nov-26")]
    [InlineData("M/d/yyyy h:mm am/pm", "11/15/2026 2:23 PM")]
    [InlineData("M/d/yyyy h:mm:ss am/pm", "11/15/2026 2:23:14 PM")]
    [InlineData("h:mm am/pm", "2:23 PM")]
    [InlineData("h:mm:ss am/pm", "2:23:14 PM")]
    [InlineData("HH:mm", "14:23")]
    [InlineData("HH:mm:ss", "14:23:14")]
    [InlineData("h:mm AM/PM", "2:23 PM")]
    [InlineData("'Today is' dddd", "Today is Sunday")]
    [InlineData("D/M/Y", "15/11/26")]
    [InlineData("dd MM yy", "15 11 26")]
    [InlineData("ddd", "Sun")]
    [InlineData("H", "14")]
    [InlineData("mm", "23")]
    [InlineData("x M y", "x 11 26")]
    [InlineData("MMMM, 'yy", DateFields.UnmatchedQuotes)]
    public void Pictures_show_dates_as_Word_s(string picture, string expected) =>
        Assert.Equal(expected, DateFields.Format(When, picture));

    [Fact]
    public void Each_field_without_a_picture_shows_Word_s_default()
    {
        var clock = DateFields.Clock;
        DateFields.Clock = () => When;
        try
        {
            var made = new DocumentProperties { Created = When };
            Assert.Equal("11/15/2026", DateFields.Shown(new DateFieldContent(DateFieldKind.Date), made));
            Assert.Equal("2:23 PM", DateFields.Shown(new DateFieldContent(DateFieldKind.Time), made));
            Assert.Equal("11/15/2026 2:23:00 PM", DateFields.Shown(new DateFieldContent(DateFieldKind.CreateDate), made));   // to the minute, as Word keeps it
            Assert.Equal("0/0/0000 0:00:00 AM", DateFields.Shown(new DateFieldContent(DateFieldKind.SaveDate), made));      // never saved
        }
        finally
        {
            DateFields.Clock = clock;
        }
    }

    [Fact]
    public void Field_instructions_read_and_written_as_Word_s()
    {
        Assert.Equal(new DateFieldContent(DateFieldKind.Date, "dddd, MMMM d, yyyy"), DateFields.FromField(" DATE \\@ \"dddd, MMMM d, yyyy\" "));
        Assert.Equal(new DateFieldContent(DateFieldKind.Date, "M/d/yyyy"), DateFields.FromField("DATE \\@ \"M/d/yyyy\" \\* MERGEFORMAT"));
        Assert.Equal(new DateFieldContent(DateFieldKind.Time), DateFields.FromField(" TIME  \\* MERGEFORMAT "));
        Assert.Equal(DateFieldKind.SaveDate, DateFields.FromField("savedate")!.Kind);
        Assert.Null(DateFields.FromField("SEQ Figure"));
        Assert.Null(DateFields.FromField("DATEX"));
        Assert.Equal("DATE \\@ \"M/d/yyyy\"", new DateFieldContent(DateFieldKind.Date, "M/d/yyyy").FieldInstruction);
        Assert.Equal("CREATEDATE", new DateFieldContent(DateFieldKind.CreateDate).FieldInstruction);
    }

    [Fact]
    public void A_date_field_is_one_character_and_kept_in_swdoc()
    {
        var field = new DateFieldContent(DateFieldKind.Date, "d MMMM yyyy");
        var document = new TextDocument(new[] { new Paragraph(new[] { new Run("Written "), Run.ForDateField(field) }) });
        Assert.Equal("Written ".Length + 1, document.Length);
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal(field, back.Paragraphs[0].Runs.Last().DateField);
    }

    [Fact]
    public void Docx_and_rtf_read_date_fields_their_cached_dates_left_behind()
    {
        var body =
            """<w:p><w:r><w:t xml:space="preserve">On </w:t></w:r><w:fldSimple w:instr=" DATE \@ &quot;M/d/yyyy&quot; "><w:r><w:t>1/1/2001</w:t></w:r></w:fldSimple></w:p>""" +
            """<w:p><w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:instrText xml:space="preserve"> TIME \@ "HH:mm" </w:instrText></w:r><w:r><w:fldChar w:fldCharType="separate"/></w:r><w:r><w:t>09:00</w:t></w:r><w:r><w:fldChar w:fldCharType="end"/></w:r><w:r><w:t xml:space="preserve"> sharp</w:t></w:r></w:p>""";
        var docx = DocxImporter.Read(DocxImporterTests.Docx(body, ""));
        Assert.Equal(new DateFieldContent(DateFieldKind.Date, "M/d/yyyy"), docx.Paragraphs[0].Runs.Last().DateField);
        Assert.Equal(new DateFieldContent(DateFieldKind.Time, "HH:mm"), docx.Paragraphs[1].Runs[0].DateField);
        Assert.Equal(Run.ObjectReplacementText + " sharp", docx.Paragraphs[1].Text);

        var rtf = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\pard Saved {\field{\*\fldinst { SAVEDATE \\@ ""MMMM d, yyyy"" }}{\fldrslt {March 3, 2003}}}.\par}");
        Assert.Equal(new DateFieldContent(DateFieldKind.SaveDate, "MMMM d, yyyy"), rtf.Paragraphs[0].Runs.First(r => r.IsDateField).DateField);
        Assert.Equal("Saved " + Run.ObjectReplacementText + ".", rtf.Paragraphs[0].Text);
    }

    [Fact]
    public void Plain_text_markdown_and_html_show_the_date()
    {
        var clock = DateFields.Clock;
        DateFields.Clock = () => When;
        try
        {
            var document = new TextDocument(new[] { new Paragraph(new[] { new Run("Today is "), Run.ForDateField(new DateFieldContent(DateFieldKind.Date, "dddd")) }) });
            Assert.Equal("Today is Sunday", CrossReferences.PlainText(document, null));
            Assert.Contains("Today is Sunday", MarkdownWriter.Write(document, "img").Text);
            Assert.Contains("Sunday", HtmlWriter.Body(document, null));   // in a span of its own
        }
        finally
        {
            DateFields.Clock = clock;
        }
    }
}
