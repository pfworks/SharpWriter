using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Envelopes and labels (Phase 60), held to what Word makes (hidden Word:
/// Envelope.Insert and MailingLabel.CreateNewDocument, the documents' XML
/// read back): the envelope's section, styles and frame, Change Document, a
/// sheet of labels as a table of exact rows, and the frames and row heights
/// they need, in the model and through the files.
/// </summary>
public class EnvelopeTests
{
    static readonly EnvelopeOptions Sample = new()
    {
        Delivery = "Jane Smith\n123 Main Street\nSpringfield, IL 62701",
        Return = "A. Sender\n1 Elm Road\nOakville, CA 94000",
    };

    static StyleSheet Sheet() => Envelopes.WithStyles(StyleSheet.CreateDefault());

    [Fact]
    public void Word_s_envelope_sizes()
    {
        Assert.Equal(15, EnvelopeSize.Standard.Count);
        Assert.Equal("Size 10 (4 1/8 x 9 1/2 in)", EnvelopeSize.Size10.Display);
        var page = Envelopes.Page(EnvelopeSize.Size10);
        // Word: 684 x 297, landscape, margins 28.8 left, 36 right, 18 top, 36 bottom.
        Assert.Equal((684, 297), (page.PageWidth, page.PageHeight));
        Assert.Equal(PageOrientation.Landscape, page.Orientation);
        Assert.Equal((28.8, 36, 18, 36), (page.MarginLeft, page.MarginRight, page.MarginTop, page.MarginBottom));
        Assert.Equal(623.7, Envelopes.Page(EnvelopeSize.Named("DL")!).PageWidth);
        Assert.Same(EnvelopeSize.Size10, EnvelopeSize.Matching(297, 684));
        var custom = EnvelopeSize.CustomOf(300, 600);
        Assert.Equal((600, 300, EnvelopeSize.Custom), (custom.Long, custom.Short, custom.Name));
        Assert.Equal(0, Envelopes.Section(EnvelopeSize.Size10).PageNumberStart);
    }

    [Fact]
    public void The_envelope_styles_are_Word_s()
    {
        var sheet = Sheet();
        var address = sheet.Get(Envelopes.AddressStyle);
        Assert.Equal(12, address.Character.FontSize);
        Assert.Equal(144, address.Paragraph.IndentLeft);      // w:ind w:left="2880"
        Assert.Equal(ParagraphFrame.EnvelopeAddress, address.Paragraph.Frame);
        var frame = address.Paragraph.Frame!;
        Assert.Equal((396, 99, true), (frame.Width, frame.Height, frame.ExactHeight));   // 7920 x 1980, exact
        Assert.Equal((FrameAnchor.Page, FrameAlign.Center, FrameAlign.End), (frame.HorizontalAnchor, frame.HorizontalAlign, frame.VerticalAlign));
        Assert.Equal(10, sheet.Get(Envelopes.ReturnStyle).Character.FontSize);
        Assert.Same(sheet, Envelopes.WithStyles(sheet));    // added once
        Assert.Equal((288, 162), Envelopes.AutoDelivery(EnvelopeSize.Size10));
    }

    [Fact]
    public void Add_to_document_puts_the_envelope_first_in_a_section_of_its_own()
    {
        var sheet = Sheet();
        var letter = new[] { new Paragraph("Dear Jane,"), new Paragraph("Text.") };
        var all = Envelopes.AddTo(letter, Sample, sheet);
        Assert.Equal(new[] { "A. Sender", "1 Elm Road", "Oakville, CA 94000", "Jane Smith", "123 Main Street", "Springfield, IL 62701", "", "Dear Jane,", "Text." },
                     all.Select(p => p.Text));
        Assert.All(all.Take(3), p => Assert.Equal(Envelopes.ReturnStyle, p.Format.StyleName));
        Assert.All(all.Skip(3).Take(3), p => Assert.Equal(ParagraphFrame.EnvelopeAddress, p.Format.Frame));
        Assert.NotNull(all[6].Format.SectionEnd);
        Assert.Equal(684, all[6].Format.SectionEnd!.Setup.PageWidth);
        Assert.Equal((0, 6), Envelopes.Find(all));

        // Change Document: the envelope replaced.
        var changed = Envelopes.AddTo(all, Sample with { Delivery = "Bob\nElsewhere", Size = EnvelopeSize.Named("DL")! }, sheet);
        Assert.Equal(8, changed.Count);
        Assert.Equal("Bob", changed[3].Text);
        Assert.Equal(623.7, changed[5].Format.SectionEnd!.Setup.PageWidth);

        var read = Envelopes.Read(changed)!;
        Assert.Equal("Bob\nElsewhere", read.Delivery);
        Assert.Equal(Sample.Return, read.Return);
        Assert.Equal("DL", read.Size.Name);
        Assert.Null(Envelopes.Read(letter));
    }

    [Fact]
    public void Omit_and_positions()
    {
        var sheet = Sheet();
        var omitted = Envelopes.Paragraphs(Sample with { OmitReturn = true }, sheet);
        Assert.Equal(4, omitted.Count);
        Assert.Equal("", omitted[0].Text);
        Assert.Equal(Envelopes.ReturnStyle, omitted[0].Format.StyleName);

        var placed = Envelopes.Paragraphs(Sample with { DeliveryFromLeft = 300, DeliveryFromTop = 150, ReturnFromLeft = 20 }, sheet);
        var delivery = placed[3].Format.Frame!;
        Assert.Equal((FrameAnchor.Page, FrameAnchor.Page, FrameAlign.None, FrameAlign.None, 300.0, 150.0),
                     (delivery.HorizontalAnchor, delivery.VerticalAnchor, delivery.HorizontalAlign, delivery.VerticalAlign, delivery.X, delivery.Y));
        Assert.Equal(0, placed[3].Format.IndentLeft);
        Assert.Equal((20, Envelopes.MarginTop), (placed[0].Format.Frame!.X, placed[0].Format.Frame!.Y));

        Assert.Equal(new[] { "a", "", "b" }, Envelopes.Lines("\n\na\r\n\nb  \n\n"));
    }

    [Fact]
    public void A_sheet_of_5160_labels_is_Word_s_table()
    {
        var document = Labels.Document(new LabelOptions { Text = "Jane Smith\n123 Main Street" });
        var setup = document.PageSetup;
        // Word: 612 x 792, margins 13.5 at the sides, 36 at the top, none at the foot.
        Assert.Equal((13.5, 13.5, 36, 0), (setup.MarginLeft, setup.MarginRight, setup.MarginTop, setup.MarginBottom));
        var table = document.Tables().Single().Format;
        Assert.Equal((10, 5), (table.RowCount, table.ColumnCount));
        Assert.Equal(new double[] { 189, 9, 189, 9, 189 }, table.ColumnWidths);   // 3780, 180 twips
        Assert.All(table.RowHeights, h => Assert.Equal(-72, h));               // exactly 1440 twips
        Assert.Equal((0.0, 0.75, (double?)0), (table.BorderWidth, table.CellPadding, table.CellPaddingVertical));
        var first = document.Paragraphs.First(p => p.Text == "Jane Smith");
        Assert.Equal((5.0, 4.5, 4.5), (first.Format.SpaceBefore, first.Format.IndentLeft, first.Format.IndentRight));   // before 100, ind 90
        Assert.Equal(30, document.Paragraphs.Count(p => p.Text == "Jane Smith"));
        Assert.True(document.Paragraphs[^1].Format.MarkFormat!.Hidden);
    }

    [Fact]
    public void Gaps_down_make_spacer_rows_and_one_label_alone()
    {
        // Word's custom label 2.5 x 1 in, pitch 2.75 x 1.25: rows 1440, 360, 1440...
        var product = LabelProduct.Default with { Vendor = "Custom", Width = 180, Height = 72, HorizontalPitch = 198, VerticalPitch = 90, SideMargin = 18, Down = 8 };
        var table = Labels.Document(new LabelOptions { Text = "x", Product = product }).Tables().Single().Format;
        Assert.Equal(15, table.RowCount);
        Assert.Equal(new double[] { -72, -18, -72 }, table.RowHeights.Take(3));
        Assert.Equal(new double[] { 180, 18, 180, 18, 180 }, table.ColumnWidths);

        var one = Labels.Document(new LabelOptions { Text = "Solo", Single = true, Row = 3, Column = 2 });
        var solo = Assert.Single(one.Paragraphs, p => p.Text == "Solo");
        Assert.Equal((2, 2), (solo.Format.Cell!.Row, solo.Format.Cell!.Column));   // the third row; the second label is column 2 past the gap
    }

    [Fact]
    public void Every_product_fits_its_paper()
    {
        foreach (var product in LabelProduct.Products) Assert.Null(product.Problem());
        Assert.Equal("5160", LabelProduct.Default.Number);
        Assert.Equal(30, LabelProduct.Default.PerSheet);
        Assert.NotNull((LabelProduct.Default with { Across = 4 }).Problem());
        Assert.NotNull((LabelProduct.Default with { HorizontalPitch = 100 }).Problem());
        Assert.NotNull((LabelProduct.Default with { Down = 0 }).Problem());
        Assert.Equal(108, LabelProduct.Numbered("l7163")!.Height);
    }

    [Fact]
    public void Row_heights_follow_rows_inserted_deleted_and_sorted()
    {
        var document = Labels.Document(new LabelOptions { Text = "x", Product = LabelProduct.Default with { Vendor = "Custom", VerticalPitch = 90, Down = 2 } });
        var region = document.Tables()[0];
        Assert.Equal(new double[] { -72, -18, -72 }, region.Format.RowHeights);
        var (start, length) = document.SpanOf(region);
        document.Replace(start, length, TableOperations.InsertRow(region, document.Paragraphs, 1));
        Assert.Equal(new double[] { -72, -72, -18, -72 }, document.Tables()[0].Format.RowHeights);   // the new row as the one it came from

        region = document.Tables()[0];
        (start, length) = document.SpanOf(region);
        document.Replace(start, length, TableOperations.DeleteRow(region, document.Paragraphs, 2));
        Assert.Equal(new double[] { -72, -72, -72 }, document.Tables()[0].Format.RowHeights);
        Assert.Equal(0, new TableFormat().RowHeightOf(3));
    }

    [Fact]
    public void Frames_and_row_heights_are_kept_in_swdoc()
    {
        var document = new TextDocument(Envelopes.AddTo(new[] { new Paragraph("Letter") }, Sample, Sheet())) { Styles = Sheet() };
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(document));
        Assert.Equal(ParagraphFrame.EnvelopeAddress, back.Paragraphs[3].Format.Frame);
        Assert.Equal(ParagraphFrame.EnvelopeAddress, back.Styles.Get(Envelopes.AddressStyle).Paragraph.Frame);

        var labels = Labels.Document(new LabelOptions { Text = "x" });
        var again = DocumentFile.Deserialize(DocumentFile.Serialize(labels));
        Assert.Equal(labels.Tables()[0].Format.RowHeights, again.Tables()[0].Format.RowHeights);
        Assert.DoesNotContain("Frame", DocumentFile.Serialize(TextDocument.FromText("plain")));
    }

    [Fact]
    public void Rtf_frames_and_row_heights_are_read()
    {
        // As Word writes an envelope's address and a row of exact height.
        var d = RtfImporter.Read(@"{\rtf1\ansi{\fonttbl{\f0 Arial;}}" +
            @"\pard\absw7920\absh-1980\phpg\posxc\pvmrg\posyb\dxfrtext180\dfrmtxtx180\li2880 Jane Smith\par" +
            @"\trowd\trrh-1440\cellx3780\cellx3960\pard\intbl A\cell\pard\intbl\cell\row" +
            @"\pard After\par}");
        var frame = d.Paragraphs.First(p => p.Text == "Jane Smith").Format.Frame!;
        Assert.Equal((396, 99, true), (frame.Width, frame.Height, frame.ExactHeight));
        Assert.Equal((FrameAnchor.Page, FrameAlign.Center, FrameAnchor.Margin, FrameAlign.End),
                     (frame.HorizontalAnchor, frame.HorizontalAlign, frame.VerticalAnchor, frame.VerticalAlign));
        Assert.Equal(9, frame.HorizontalSpace);
        Assert.Null(d.Paragraphs.First(p => p.Text == "After").Format.Frame);
        Assert.Equal(new double[] { -72 }, d.Tables()[0].Format.RowHeights);
    }
}
