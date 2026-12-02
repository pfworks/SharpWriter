using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Phase 48: drop caps, kept with their paragraph, read from Word's frames, written for LaTeX and HTML.</summary>
public class DropCapTests
{
    private static Paragraph Dropped(DropCap cap) => new(new[] { new Run("Once upon a time.") }, ParagraphFormat.Default with { DropCap = cap });

    [Fact]
    public void Swdoc_keeps_a_drop_cap()
    {
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(new TextDocument(new[] { Dropped(new DropCap(DropCapKind.InMargin, 2, 4, "Georgia")) })));
        Assert.Equal(new DropCap(DropCapKind.InMargin, 2, 4, "Georgia"), back.Paragraphs[0].Format.DropCap);
        Assert.Equal("Once upon a time.", back.Paragraphs[0].Text);
    }

    [Fact]
    public void Word_s_frame_paragraph_is_read_as_the_next_paragraph_s_drop_cap()
    {
        // As Word wrote it (FEATURES.md, Phase 48).
        var body =
            """<w:p><w:pPr><w:keepNext/><w:framePr w:dropCap="drop" w:lines="3" w:hSpace="80" w:wrap="around" w:vAnchor="text" w:hAnchor="text"/><w:spacing w:after="0" w:line="947" w:lineRule="exact"/><w:textAlignment w:val="baseline"/></w:pPr>""" +
            """<w:r><w:rPr><w:rFonts w:ascii="Georgia" w:hAnsi="Georgia"/><w:position w:val="-8"/><w:sz w:val="113"/></w:rPr><w:t>O</w:t></w:r></w:p>""" +
            """<w:p><w:r><w:rPr><w:rFonts w:ascii="Georgia" w:hAnsi="Georgia"/></w:rPr><w:t>nce upon a time.</w:t></w:r></w:p>""" +
            """<w:p><w:pPr><w:framePr w:dropCap="margin" w:lines="2" w:wrap="around" w:vAnchor="text" w:hAnchor="page"/></w:pPr><w:r><w:t>M</w:t></w:r></w:p>""" +
            """<w:p><w:r><w:t>argin.</w:t></w:r></w:p>""";
        var d = DocxImporter.Read(DocxImporterTests.Docx(body, ""));
        Assert.Equal(new[] { "Once upon a time.", "Margin." }, d.Paragraphs.Select(p => p.Text).Where(t => t.Length > 0));
        Assert.Equal(new DropCap(DropCapKind.Dropped, 3, 4, null), d.Paragraphs[0].Format.DropCap);   // the letter in the paragraph's own font: no font of its own
        Assert.Equal(DropCapKind.InMargin, d.Paragraphs[1].Format.DropCap!.Kind);
        Assert.Equal(2, d.Paragraphs[1].Format.DropCap!.Lines);
        // The letter in the text's own size (not Word's 56.5pt): the drop cap sizes it.
        Assert.Equal(d.Paragraphs[0].Runs.Last().Format.FontSize, d.Paragraphs[0].Runs[0].Format.FontSize);
        Assert.NotEqual(56.5, d.Paragraphs[0].Runs[0].Format.FontSize);
    }

    [Fact]
    public void Word_s_rtf_frame_is_read_too()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Georgia;}}\pard\plain\ql\sl-947\slmult0\keepn\pvpara\dxfrtext80\dfrmtxtx80\dfrmtxty0\wraparound\dropcapli3\dropcapt1 {\f0\fs113\dn8 O}\par" +
                                 @"\pard\plain\f0\fs24 nce upon a time.\par}");
        Assert.Equal("Once upon a time.", d.Paragraphs[0].Text);
        Assert.Equal(new DropCap(DropCapKind.Dropped, 3, 4, null), d.Paragraphs[0].Format.DropCap);
    }

    [Fact]
    public void Latex_writes_lettrine_HTML_a_floated_letter_Markdown_the_text()
    {
        var d = new TextDocument(new[] { Dropped(new DropCap()), Dropped(new DropCap(DropCapKind.InMargin, 2)) });
        var tex = LatexWriter.ToLatex(d, "", _ => "");
        Assert.Contains(@"\usepackage{lettrine}", tex);
        Assert.Contains(@"\lettrine[lines=3]{O}{}nce upon a time.", tex.Replace("\n", " ").Replace(@"\fontsize{12pt}{14pt}\selectfont ", ""));
        Assert.Contains(@"\lettrine[lines=2,lhang=1]{O}{}", tex);
        var html = HtmlWriter.Body(d);
        Assert.Matches("<span style=\"float:left;font-size:[0-9.]+pt[^\"]*\">O</span>", html);
        Assert.Contains("Once upon a time.", MarkdownWriter.Write(d, "img").Text);
    }
}
