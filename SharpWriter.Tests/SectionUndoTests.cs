using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Section properties — page setup, headers and footers, numbering — undone and redone like text.</summary>
public class SectionUndoTests
{
    private static readonly PageSetup Landscape = PageSetup.Default with { Orientation = PageOrientation.Landscape };

    /// <summary>"a", "b", "c" in three sections, the first two ending at "a" and "b".</summary>
    private static TextDocument ThreeSections()
    {
        var paragraphs = TextDocument.FromText("a\nb\nc").Paragraphs.ToList();
        for (var i = 0; i < 2; i++)
            paragraphs[i] = paragraphs[i].WithFormat(paragraphs[i].Format with { SectionEnd = new SectionFormat() });
        return new TextDocument(paragraphs);
    }

    private static List<SectionFormat> With(TextDocument d, int index, Func<SectionFormat, SectionFormat> change)
    {
        var formats = d.SectionFormats().ToList();
        formats[index] = change(formats[index]);
        return formats;
    }

    [Fact]
    public void APageSetupChangeUndoesAndRedoes()
    {
        var d = ThreeSections();
        var undo = new UndoStack();

        undo.ApplySections(d, With(d, 2, f => f with { Setup = Landscape }), 0);
        Assert.Equal(PageOrientation.Landscape, d.PageSetup.Orientation);

        Assert.Equal(0, undo.Undo(d));
        Assert.True(undo.LastWasSectionEdit);
        Assert.Equal(PageOrientation.Portrait, d.PageSetup.Orientation);

        undo.Redo(d);
        Assert.Equal(PageOrientation.Landscape, d.PageSetup.Orientation);
    }

    [Fact]
    public void AMiddleSectionsHeaderAndNumberingUndoWithoutTouchingTheOthers()
    {
        var d = ThreeSections();
        var undo = new UndoStack();
        var before = d.SectionFormats();

        undo.ApplySections(d, With(d, 1, f => f with { Header = new PageFurniture { Center = "Middle" }, PageNumberStart = 5 }), 0);
        var sections = d.Sections();
        Assert.Equal(("", "Middle", ""), (sections[0].Header.Center, sections[1].Header.Center, sections[2].Header.Center));
        Assert.Equal(5, sections[1].Format.PageNumberStart);

        undo.Undo(d);
        Assert.Equal(before, d.SectionFormats());
        Assert.Equal("a|b|c", string.Join("|", d.Paragraphs.Select(p => p.Text)));
    }

    [Fact]
    public void SectionEditsAndTypingUndoInTurn()
    {
        var d = ThreeSections();
        var undo = new UndoStack();

        undo.Apply(d, 0, 0, DocumentFragment.FromText("x"), 0, coalescable: true);
        undo.ApplySections(d, With(d, 0, f => f with { Setup = Landscape }), 1);
        undo.Apply(d, 1, 0, DocumentFragment.FromText("y"), 1, coalescable: true);

        Assert.Equal(("xya", PageOrientation.Landscape), (d.Paragraphs[0].Text, d.Sections()[0].Setup.Orientation));

        undo.Undo(d);   // the "y": it must not have coalesced into the section edit
        Assert.Equal(("xa", PageOrientation.Landscape), (d.Paragraphs[0].Text, d.Sections()[0].Setup.Orientation));
        Assert.False(undo.LastWasSectionEdit);

        undo.Undo(d);   // the page
        Assert.Equal(("xa", PageOrientation.Portrait), (d.Paragraphs[0].Text, d.Sections()[0].Setup.Orientation));

        undo.Undo(d);   // the "x"
        Assert.Equal("a", d.Paragraphs[0].Text);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void ASectionEditDropsWhatCouldBeRedone()
    {
        var d = ThreeSections();
        var undo = new UndoStack();
        undo.Apply(d, 0, 0, DocumentFragment.FromText("x"), 0);
        undo.Undo(d);
        Assert.True(undo.CanRedo);

        undo.ApplySections(d, With(d, 2, f => f with { Setup = Landscape }), 0);
        Assert.False(undo.CanRedo);
    }
}
