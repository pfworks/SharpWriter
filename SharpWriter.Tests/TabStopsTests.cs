using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Import;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace SharpWriter.Tests;

/// <summary>Phase 40: tab stops, the default stops, lengths as typed, and reading them from Word's files.</summary>
public class TabStopsTests
{
    private static TabStops Stops(params TabStop[] stops) => new(stops);

    [Fact]
    public void Stops_are_kept_in_order_and_one_to_a_place()
    {
        var stops = Stops(new TabStop(144), new TabStop(72, TabAlignment.Right), new TabStop(144.2, TabAlignment.Center));
        Assert.Equal(new[] { 72.0, 144.2 }, stops.Select(s => s.Position));
        Assert.Equal(TabAlignment.Center, stops.At(144)!.Alignment);   // the later of two at one place
        Assert.Single(stops.Without(144));
        Assert.Equal(3, stops.With(new TabStop(10)).Count);
    }

    [Fact]
    public void Stops_compare_by_value_so_formats_holding_them_are_equal()
    {
        var a = ParagraphFormat.Default with { Tabs = Stops(new TabStop(72, TabAlignment.Right, TabLeader.Dots)) };
        var b = ParagraphFormat.Default with { Tabs = Stops(new TabStop(72, TabAlignment.Right, TabLeader.Dots)) };
        Assert.Equal(a, b);
        Assert.NotEqual(a, b with { Tabs = Stops(new TabStop(72)) });
    }

    [Theory]
    [InlineData(0, 36)]
    [InlineData(10, 36)]
    [InlineData(36, 72)]
    [InlineData(35.995, 72)]
    [InlineData(100, 108)]
    public void Default_stops_are_every_half_inch(double x, double expected) =>
        Assert.Equal(expected, TabStops.Next(null, x).Position, 3);

    [Fact]
    public void Before_a_stop_of_its_own_the_defaults_are_gone_and_after_the_last_they_come_back()
    {
        var stops = Stops(new TabStop(100), new TabStop(200, TabAlignment.Decimal));
        Assert.Equal(100, TabStops.Next(stops, 5).Position);
        Assert.Equal(TabAlignment.Decimal, TabStops.Next(stops, 150).Alignment);
        Assert.Equal(216, TabStops.Next(stops, 201).Position);   // the default stops after the last
    }

    [Fact]
    public void A_hanging_indent_is_a_stop_of_its_own()
    {
        Assert.Equal(36, TabStops.Next(null, 10, hanging: 36).Position);
        Assert.Equal(20, TabStops.Next(Stops(new TabStop(20)), 10, hanging: 36).Position);   // a nearer stop first
        Assert.Equal(72, TabStops.Next(null, 40, hanging: 36).Position);                     // past it: the defaults
    }

    [Fact]
    public void The_first_line_lead()
    {
        Assert.Equal(18, (ParagraphFormat.Default with { IndentLeft = 36, FirstLineIndent = 18 }).FirstLineLead);
        Assert.Equal(-36, (ParagraphFormat.Default with { IndentLeft = 36, FirstLineIndent = -50 }).FirstLineLead);   // never past the margin
        Assert.Equal(0, (ParagraphFormat.Default with { List = ListKind.Bullet, FirstLineIndent = 20 }).FirstLineLead);
        Assert.Equal(36, (ParagraphFormat.Default with { IndentLeft = 36, FirstLineIndent = -36 }).HangingStop);
        Assert.Null((ParagraphFormat.Default with { IndentLeft = 36 }).HangingStop);
    }

    [Theory]
    [InlineData("1.5", 108)]
    [InlineData("1.5in", 108)]
    [InlineData("1.5\"", 108)]
    [InlineData(" 2 inches ", 144)]
    [InlineData("2.54cm", 72)]
    [InlineData("25.4 mm", 72)]
    [InlineData("36pt", 36)]
    [InlineData(".5", 36)]
    public void Lengths_as_typed(string text, double points) =>
        Assert.Equal(points, Measurement.Parse(text)!.Value, 3);

    [Theory]
    [InlineData("")]
    [InlineData("inch")]
    [InlineData("1.5 furlongs")]
    [InlineData("-")]
    public void Not_lengths(string text) => Assert.Null(Measurement.Parse(text));

    [Fact]
    public void Swdoc_keeps_them_and_writes_none_for_a_paragraph_without()
    {
        var stops = Stops(new TabStop(72, TabAlignment.Right, TabLeader.Dots), new TabStop(200, TabAlignment.Decimal));
        var doc = new TextDocument(new[] { new Paragraph("a\tb", null, ParagraphFormat.Default with { Tabs = stops }), new Paragraph("plain") });
        var json = DocumentFile.Serialize(doc);
        var back = DocumentFile.Deserialize(json);
        Assert.Equal(stops, back.Paragraphs[0].Format.Tabs);
        Assert.Null(back.Paragraphs[1].Format.Tabs);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(json, "\"Tabs\"").Count);
    }

    [Fact]
    public void Rtf_reads_them()
    {
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\pard\tx720\tqr\tldot\tx4320\tqc\tx2880\tqdec\tlhyph\tx5000 a\tab b\par\pard plain\par}");
        var tabs = d.Paragraphs[0].Format.Tabs!;
        Assert.Equal(new[] { 36.0, 144, 216, 250 }, tabs.Select(t => t.Position));
        Assert.Equal(TabAlignment.Left, tabs[0].Alignment);
        Assert.Equal((TabAlignment.Center, TabLeader.None), (tabs[1].Alignment, tabs[1].Leader));
        Assert.Equal((TabAlignment.Right, TabLeader.Dots), (tabs[2].Alignment, tabs[2].Leader));
        Assert.Equal((TabAlignment.Decimal, TabLeader.Dashes), (tabs[3].Alignment, tabs[3].Leader));
        Assert.Null(d.Paragraphs[1].Format.Tabs);   // \pard clears them
    }

    [Fact]
    public void Docx_reads_them_with_the_style_s_less_the_cleared()
    {
        using var stream = new MemoryStream();
        using (var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = word.AddMainDocumentPart();
            var styles = main.AddNewPart<StyleDefinitionsPart>();
            styles.Styles = new W.Styles(new W.Style(
                new W.StyleName { Val = "Listing" },
                new W.StyleParagraphProperties(new W.Tabs(
                    new W.TabStop { Val = W.TabStopValues.Left, Position = 1440 },
                    new W.TabStop { Val = W.TabStopValues.Right, Leader = W.TabStopLeaderCharValues.Dot, Position = 7200 })))
            { Type = W.StyleValues.Paragraph, StyleId = "Listing" });
            main.Document = new W.Document(new W.Body(
                new W.Paragraph(
                    new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Listing" },
                        new W.Tabs(new W.TabStop { Val = W.TabStopValues.Clear, Position = 1440 },
                                   new W.TabStop { Val = W.TabStopValues.Center, Position = 4320 })),
                    new W.Run(new W.Text("a"), new W.TabChar(), new W.Text("b"))),
                new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Listing" }), new W.Run(new W.Text("styled")))));
        }

        var d = DocxImporter.Read(stream.ToArray());
        var own = d.Paragraphs[0].Format.Tabs!;
        Assert.Equal(new[] { 216.0, 360 }, own.Select(t => t.Position));
        Assert.Equal(TabAlignment.Center, own[0].Alignment);
        Assert.Equal((TabAlignment.Right, TabLeader.Dots), (own[1].Alignment, own[1].Leader));
        Assert.Equal(new[] { 72.0, 360 }, d.Paragraphs[1].Format.Tabs!.Select(t => t.Position));
        Assert.Equal("a\tb", d.Paragraphs[0].Text);
    }

    [Fact]
    public void A_style_edit_restamps_the_stops_by_delta_and_the_painter_carries_them()
    {
        var old = ParagraphFormat.Default;
        var next = old with { Tabs = Stops(new TabStop(100)) };
        Assert.Equal(next.Tabs, StyleSheet.RestampParagraph(old, old, next).Tabs);
        var own = old with { Tabs = Stops(new TabStop(50)) };
        Assert.Equal(own.Tabs, StyleSheet.RestampParagraph(own, old, next).Tabs);
    }
}
