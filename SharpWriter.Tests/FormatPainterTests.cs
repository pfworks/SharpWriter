using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>The format painter's rules (Phase 17).</summary>
public class FormatPainterTests
{
    static readonly CharacterFormat Plain = CharacterFormat.Default;
    static readonly CharacterFormat Fancy = Plain with { Bold = true, Italic = true, FontFamily = "Georgia", FontSize = 20, Foreground = "#C00000", Highlight = "#FFFF00" };
    static readonly ParagraphFormat Centred = ParagraphFormat.Default with
    {
        Alignment = ParagraphAlignment.Center, SpaceBefore = 12, SpaceAfter = 6, IndentLeft = 36, FirstLineIndent = -18,
        LineSpacing = 1.5, StyleName = "Quote", List = ListKind.Bullet, ListLevel = 1,
    };

    /// <summary>"Fancy words here." centred and fancy in its first word; then "plain text." plain.</summary>
    static TextDocument Sample()
    {
        var d = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("Fancy", Fancy), new Run(" words here.", Plain) }, Centred),
            new Paragraph("plain text.", Plain),
        });
        return d;
    }

    [Fact]
    public void A_bare_caret_picks_up_the_letters_typing_would_get_and_the_paragraph()
    {
        var d = Sample();
        var picked = FormatPainter.Copy(d, 3, 0);
        Assert.Equal(Fancy, picked.Character);
        Assert.Equal(Centred, picked.Paragraph);
    }

    [Fact]
    public void A_selection_inside_a_paragraph_picks_up_its_first_letters_only()
    {
        var picked = FormatPainter.Copy(Sample(), 1, 6);
        Assert.Equal(Fancy, picked.Character);
        Assert.Null(picked.Paragraph);
    }

    [Fact]
    public void A_selection_over_a_paragraph_mark_or_a_whole_paragraph_takes_the_paragraph_too()
    {
        var d = Sample();
        Assert.Equal(Centred, FormatPainter.Copy(d, 10, 10).Paragraph);                       // across the mark
        Assert.Equal(Centred, FormatPainter.Copy(d, 0, d.Paragraphs[0].Length).Paragraph);   // a triple-click
        Assert.Equal(ParagraphFormat.Default, FormatPainter.Copy(d, d.StartOfParagraph(1), d.Paragraphs[1].Length).Paragraph);
    }

    [Fact]
    public void Painting_letters_keeps_the_targets_change_and_comments()
    {
        var change = new Revision(RevisionKind.Insert, "Zoe", new DateTime(2026, 10, 22, 10, 0, 0));
        var target = Plain with { Revision = change, Comments = "3 7" };
        var source = Fancy with { Revision = new Revision(RevisionKind.Delete, "Rory", default), Comments = "1" };
        var painted = FormatPainter.Paint(target, source);
        Assert.Equal(Fancy with { Revision = change, Comments = "3 7" }, painted);
    }

    [Fact]
    public void A_pick_up_never_carries_a_change_or_comments()
    {
        var d = Sample();
        d.MapCharacterFormat(0, 5, f => f with { Revision = new Revision(RevisionKind.Insert, "Zoe", default), Comments = "1" });
        var picked = FormatPainter.Copy(d, 0, 5);
        Assert.Null(picked.Character.Revision);
        Assert.Null(picked.Character.Comments);
    }

    [Fact]
    public void Painting_a_paragraph_keeps_its_place_and_its_marks_change()
    {
        var table = new TableFormat();
        var cell = new TableCellRef { Row = 0, Column = 0 };
        var section = new SectionFormat();
        var change = new Revision(RevisionKind.Delete, "Zoe", default);
        var box = new ParagraphBox();
        var target = ParagraphFormat.Default with
        {
            Table = table, Cell = cell, SectionEnd = section, BreakBefore = BreakKind.Page, MarkRevision = change,
        };
        var painted = FormatPainter.Paint(target, Centred with { Box = box, MarkRevision = null, BreakBefore = BreakKind.None });

        Assert.Equal((ParagraphAlignment.Center, 12.0, 6.0, 36.0, -18.0, 1.5, "Quote", ListKind.Bullet, 1),
            (painted.Alignment, painted.SpaceBefore, painted.SpaceAfter, painted.IndentLeft, painted.FirstLineIndent, painted.LineSpacing,
             painted.StyleName, painted.List, painted.ListLevel));
        Assert.Same(table, painted.Table);
        Assert.Same(cell, painted.Cell);
        Assert.Same(section, painted.SectionEnd);
        Assert.Equal(BreakKind.Page, painted.BreakBefore);
        Assert.Same(change, painted.MarkRevision);
        Assert.Null(painted.Box);   // a cell's paragraph takes no box

        Assert.Same(box, FormatPainter.Paint(ParagraphFormat.Default, Centred with { Box = box }).Box);
    }
}
