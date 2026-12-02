using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// Find and Replace in footnotes and endnotes (Phase 62.3), as Word's: Replace
/// All goes through every note too, the count says how many were in notes,
/// and Find Next goes on into a note at its mark's place.
/// </summary>
public class FindInNotesTests
{
    sealed class Target : IFindTarget
    {
        public TextDocument Document;
        public Target(TextDocument document) => Document = document;
        public string DocumentText => Document.GetText();
        public (int Start, int Length) Selection { get; set; }
        public int CaretIndex => Selection.Start;
        public void SelectRange(int start, int length) => Selection = (start, length);
        public void ReplaceRange(int start, int length, string replacement) { }
        public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements) => Body.AddRange(replacements);
        public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements, Func<NoteContent, NoteContent?> notes)
        {
            Body.AddRange(replacements);
            foreach (var (_, note) in Document.Notes()) if (notes(note) is { } changed) Changed.Add(changed);
        }
        public IReadOnlyList<(int Offset, NoteContent Note)> Notes => Document.Notes().ToList();
        public IReadOnlyList<Paragraph> Paragraphs => Document.Paragraphs;
        public readonly List<TextReplacement> Body = new();
        public readonly List<NoteContent> Changed = new();
    }

    // "A cat[1] and a dog[i]. The end cat." — footnote 1 about a cat, endnote i about cats and a cat.
    static TextDocument Sample() => new(new[]
    {
        new Paragraph(new[]
        {
            new Run("A cat"), Run.ForNote(NoteContent.FromText(NoteKind.Footnote, "The cat is grey.")),
            new Run(" and a dog"), Run.ForNote(NoteContent.FromText(NoteKind.Endnote, "Cats, and one more cat.")),
            new Run(". The end cat."),
        }),
    });

    [Fact]
    public void The_count_says_how_many_are_in_notes()
    {
        var session = new FindSession(new Target(Sample())) { Term = "cat" };
        Assert.Equal("5 matches (3 in notes).", session.Count());
        Assert.Equal("2 matches.", new FindSession(new Target(Sample())) { Term = "cat", IncludeNotes = false }.Count());
    }

    [Fact]
    public void Find_next_goes_on_into_a_note_at_its_mark()
    {
        var target = new Target(Sample());
        var session = new FindSession(target) { Term = "cat" };
        session.FindNext();
        Assert.Equal((2, 3), target.Selection);            // "cat" in the body
        var said = session.FindNext();
        Assert.Equal((5, 1), target.Selection);            // footnote 1's mark
        Assert.Equal("In footnote 1: “The cat is grey.”.", said);
        said = session.FindNext();
        Assert.Equal((16, 1), target.Selection);           // the endnote's mark
        Assert.StartsWith("In endnote i (2 matches):", said);
        session.FindNext();
        Assert.Equal((27, 3), target.Selection);           // the last cat in the body
        Assert.Contains("wrapped to top", session.FindNext());
    }

    [Fact]
    public void Replace_all_goes_through_the_notes()
    {
        var target = new Target(Sample());
        var said = new FindSession(target) { Term = "cat", Replacement = "dog" }.ReplaceAll();
        Assert.Equal("Replaced 5 occurrences (3 in notes).", said);
        Assert.Equal(2, target.Body.Count);
        Assert.Equal(new[] { "The dog is grey.", "Dogs, and one more dog." }, target.Changed.Select(n => n.Text));   // "Cats" gives "Dogs", as Word's
    }

    [Fact]
    public void A_note_s_replacements_keep_its_lettering()
    {
        var italic = CharacterFormat.Default with { Italic = true };
        var note = NoteContent.FromText(NoteKind.Footnote, "A grey cat.", italic);
        var changed = NoteSearch.Apply(note, new[] { new TextReplacement(7, 3, "dog", new FindFormat { Bold = true }) });
        Assert.Equal("A grey dog.", changed.Text);
        var dog = changed.Paragraphs[0].Runs.Single(r => r.Text == "dog");
        Assert.True(dog.Format.Italic && dog.Format.Bold);
        Assert.Equal(NoteKind.Footnote, changed.Kind);
    }
}
