using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Footnotes and endnotes in the model: a reference character carrying the note's own text.</summary>
public class NoteTests
{
    private static NoteContent Foot(string text) => NoteContent.FromText(NoteKind.Footnote, text);
    private static NoteContent End(string text) => NoteContent.FromText(NoteKind.Endnote, text);

    private static TextDocument Document(params Run[] runs) => new(new[] { new Paragraph(runs) });

    [Fact]
    public void AReferenceIsOneCharacterAndCarriesTheNote()
    {
        var note = Foot("A source.");
        var d = Document(new Run("Claim"), Run.ForNote(note), new Run(" and more."));
        Assert.Equal("Claim" + Run.ObjectReplacement + " and more.", d.GetText());
        Assert.Same(note, d.NoteAt(5));
        Assert.Null(d.NoteAt(4));
        Assert.Null(d.EquationAt(5));
        Assert.True(d.Paragraphs[0].Runs[1].IsObject);
    }

    [Fact]
    public void FootnotesAndEndnotesAreNumberedApartInTheOrderTheyStand()
    {
        var f1 = Foot("one");
        var e1 = End("first end");
        var f2 = Foot("two");
        var e2 = End("second end");
        var markers = NoteNumbering.Markers(new[]
        {
            new Paragraph(new[] { new Run("a"), Run.ForNote(f1), Run.ForNote(e1) }),
            new Paragraph(new[] { Run.ForNote(f2), new Run("b"), Run.ForNote(e2) }),
        });
        Assert.Equal(("1", "2", "i", "ii"), (markers[f1], markers[f2], markers[e1], markers[e2]));
    }

    [Fact]
    public void DeletingANoteRenumbersTheOnesAfterIt()
    {
        var f1 = Foot("one");
        var f2 = Foot("two");
        var d = Document(Run.ForNote(f1), new Run("x"), Run.ForNote(f2));
        d.Replace(0, 1, DocumentFragment.Empty);
        Assert.Equal("1", NoteNumbering.Markers(d.Paragraphs)[f2]);
    }

    [Fact]
    public void NotesAreNeverMergedAndTheirTextKeepsItsFormatting()
    {
        var bold = CharacterFormat.Default with { Bold = true };
        var note = new NoteContent { Paragraphs = new[] { new Paragraph(new[] { new Run("plain "), new Run("bold", bold) }) } };
        var p = new Paragraph(new[] { Run.ForNote(note), Run.ForNote(Foot("other")) });
        Assert.Equal(2, p.Runs.Count);
        Assert.Equal("plain bold", note.Text);
        Assert.True(note.Paragraphs[0].Runs[1].Format.Bold);
        Assert.Same(note, p.Runs[0].Slice(0, 1).Note);
        Assert.Same(note, p.Runs[0].WithFormat(bold).Note);
    }

    [Fact]
    public void ARunIsOneObjectOnly() =>
        Assert.Throws<ArgumentException>(() => new Run(Run.ObjectReplacementText, null, equation: new EquationContent(), note: Foot("x")));

    [Fact]
    public void SameAsComparesWhatTheNoteSays()
    {
        Assert.True(Foot("same").SameAs(Foot("same")));
        Assert.False(Foot("same").SameAs(Foot("other")));
        Assert.False(Foot("same").SameAs(End("same")));
    }

    [Fact]
    public void NotesTravelInTheFileWithTheirFormatting()
    {
        var bold = CharacterFormat.Default with { Bold = true, FontSize = 10 };
        var note = new NoteContent
        {
            Kind = NoteKind.Endnote,
            Paragraphs = new[] { new Paragraph(new[] { new Run("See "), new Run("here", bold) }), new Paragraph("Second.") },
        };
        var d = Document(new Run("Text"), Run.ForNote(note));
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(d));
        var read = back.NoteAt(4)!;
        Assert.Equal(NoteKind.Endnote, read.Kind);
        Assert.True(read.SameAs(note));
        Assert.DoesNotContain("Note", DocumentFile.Serialize(TextDocument.FromText("plain")));
    }

    [Fact]
    public void NotesAreFoundInOrder()
    {
        var a = Foot("a");
        var b = End("b");
        var d = new TextDocument(new[] { new Paragraph(new[] { Run.ForNote(a) }), new Paragraph(new[] { new Run("xy"), Run.ForNote(b) }) });
        Assert.Equal(new[] { (0, a), (4, b) }, d.Notes().ToArray());
    }
}
