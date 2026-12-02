using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Import;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace SharpWriter.Tests;

/// <summary>Phase 41: line spacing by Word's rules, borders on any side in a style, and the Paragraph dialog's changes.</summary>
public class ParagraphDialogTests
{
    private static TextDocument One(ParagraphFormat format) => new(new[] { new Paragraph("text", null, format) });

    [Theory]
    [InlineData("All", BoxEdges.All)]
    [InlineData("Left", BoxEdges.Left)]
    [InlineData("TopBottom", BoxEdges.TopBottom)]
    [InlineData("None", BoxEdges.None)]
    public void Edges_saved_before_any_side_could_be_ruled_read_as_they_did(string written, BoxEdges expected)
    {
        var json = DocumentFile.Serialize(One(ParagraphFormat.Default with { Box = new ParagraphBox { Fill = "#EEEEEE" } }))
            .Replace("\"Edges\": \"All\"", $"\"Edges\": \"{written}\"").Replace("\"Edges\":\"All\"", $"\"Edges\":\"{written}\"");
        Assert.Equal(expected, DocumentFile.Deserialize(json).Paragraphs[0].Format.Box!.Edges);
    }

    [Fact]
    public void Any_sides_and_a_style_are_kept_in_swdoc()
    {
        var box = new ParagraphBox { Edges = BoxEdges.Top | BoxEdges.Right, Style = BorderStyle.Double, BorderWidth = 1.5, Border = "#C00000" };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(One(ParagraphFormat.Default with { Box = box }))).Paragraphs[0].Format.Box;
        Assert.Equal(box, back);
        Assert.True(back!.Has(BoxEdges.Top) && back.Has(BoxEdges.Right) && !back.Has(BoxEdges.Left));
    }

    [Fact]
    public void The_line_rules_are_kept_in_swdoc_and_restamped()
    {
        var exact = ParagraphFormat.Default with { LineRule = LineSpacingRule.Exactly, LinePoints = 18 };
        Assert.Equal(exact, DocumentFile.Deserialize(DocumentFile.Serialize(One(exact))).Paragraphs[0].Format with { StyleName = exact.StyleName });
        var restamped = StyleSheet.RestampParagraph(ParagraphFormat.Default, ParagraphFormat.Default, exact);
        Assert.Equal((LineSpacingRule.Exactly, 18.0), (restamped.LineRule, restamped.LinePoints));
        Assert.False(exact.SingleSpaced);
        Assert.True(ParagraphFormat.Default.SingleSpaced);
    }

    [Fact]
    public void The_dialog_changes_only_what_was_changed()
    {
        var shown = ParagraphFormat.Default with { SpaceAfter = 6, IndentLeft = 36 };
        var chosen = shown with { IndentLeft = 72, LineRule = LineSpacingRule.AtLeast, LinePoints = 16, KeepWithNext = true };
        var other = ParagraphFormat.Default with { SpaceAfter = 12, Alignment = ParagraphAlignment.Center };

        var applied = ParagraphLook.Apply(other, shown, chosen);
        Assert.Equal(72, applied.IndentLeft);
        Assert.Equal(12, applied.SpaceAfter);                    // its own: not changed
        Assert.Equal(ParagraphAlignment.Center, applied.Alignment);
        Assert.Equal((LineSpacingRule.AtLeast, 16.0), (applied.LineRule, applied.LinePoints));
        Assert.True(applied.KeepWithNext);
    }

    [Theory]
    [InlineData("Single", "", LineSpacingRule.Multiple, 1.0, 0)]
    [InlineData("1.5 lines", "", LineSpacingRule.Multiple, 1.5, 0)]
    [InlineData("Double", "", LineSpacingRule.Multiple, 2.0, 0)]
    [InlineData("At least", "14", LineSpacingRule.AtLeast, 1.0, 14)]
    [InlineData("Exactly", "0.25in", LineSpacingRule.Exactly, 1.0, 18)]
    [InlineData("Multiple", "1.25", LineSpacingRule.Multiple, 1.25, 0)]
    public void Line_choices(string choice, string amount, LineSpacingRule rule, double multiple, double points)
    {
        var f = ParagraphLook.WithLine(ParagraphFormat.Default, choice, amount);
        Assert.Equal((rule, multiple, points), (f.LineRule, f.LineSpacing, f.LinePoints));
        Assert.Equal(choice, ParagraphLook.DescribeLine(f).Choice);
    }

    [Theory]
    [InlineData("6", 6)]
    [InlineData("6 pt", 6)]
    [InlineData("0.5in", 36)]
    [InlineData("1cm", 28.346)]
    public void Spacing_is_points_unless_it_says(string text, double points) =>
        Assert.Equal(points, Measurement.ParsePoints(text)!.Value, 2);

    [Fact]
    public void Rtf_reads_the_rules_and_the_sides()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}{\colortbl;\red0\green0\blue0;}" +
            @"\pard\sl-360\slmult0 exact\par\pard\sl300\slmult0 at least\par\pard\sl360\slmult1 multiple\par" +
            @"\pard\brdrt\brdrdb\brdrw15\brdrr\brdrdb\brdrw15 boxed\par}");
        Assert.Equal((LineSpacingRule.Exactly, 18.0), (d.Paragraphs[0].Format.LineRule, d.Paragraphs[0].Format.LinePoints));
        Assert.Equal((LineSpacingRule.AtLeast, 15.0), (d.Paragraphs[1].Format.LineRule, d.Paragraphs[1].Format.LinePoints));
        Assert.Equal((LineSpacingRule.Multiple, 1.5), (d.Paragraphs[2].Format.LineRule, d.Paragraphs[2].Format.LineSpacing));
        var box = d.Paragraphs[3].Format.Box!;
        Assert.Equal((BoxEdges.Top | BoxEdges.Right, BorderStyle.Double), (box.Edges, box.Style));
    }

    [Fact]
    public void Docx_reads_the_rules_and_the_sides()
    {
        using var stream = new MemoryStream();
        using (var word = WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = word.AddMainDocumentPart();
            W.Paragraph P(string text, params DocumentFormat.OpenXml.OpenXmlElement[] properties) =>
                new(new W.ParagraphProperties(properties), new W.Run(new W.Text(text)));
            main.Document = new W.Document(new W.Body(
                P("exact", new W.SpacingBetweenLines { Line = "360", LineRule = W.LineSpacingRuleValues.Exact }),
                P("at least", new W.SpacingBetweenLines { Line = "300", LineRule = W.LineSpacingRuleValues.AtLeast }),
                P("boxed", new W.ParagraphBorders(
                    new W.BottomBorder { Val = W.BorderValues.Dotted, Size = 8 },
                    new W.LeftBorder { Val = W.BorderValues.Dotted, Size = 8 }))));
        }
        var d = DocxImporter.Read(stream.ToArray());
        Assert.Equal((LineSpacingRule.Exactly, 18.0), (d.Paragraphs[0].Format.LineRule, d.Paragraphs[0].Format.LinePoints));
        Assert.Equal((LineSpacingRule.AtLeast, 15.0), (d.Paragraphs[1].Format.LineRule, d.Paragraphs[1].Format.LinePoints));
        var box = d.Paragraphs[2].Format.Box!;
        Assert.Equal((BoxEdges.Bottom | BoxEdges.Left, BorderStyle.Dotted, 1.0), (box.Edges, box.Style, box.BorderWidth));
    }
}
