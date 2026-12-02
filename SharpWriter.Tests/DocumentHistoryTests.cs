using System.Text.RegularExpressions;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>
/// A document's history (Phase 38): a version each save, carried in the
/// .swdoc; looked at read-only, compared, restored, deleted.
/// </summary>
public class DocumentHistoryTests
{
    static readonly DateTime When = new(2026, 11, 5, 10, 30, 0, DateTimeKind.Local);

    static TextDocument Doc(params string[] paragraphs) => new(paragraphs.Select(t => new Paragraph(t)).ToList());

    static byte[] Bytes(int count) { var bytes = new byte[count]; new Random(37).NextBytes(bytes); return bytes; }

    static void Type(TextDocument d, string text) => d.Replace(d.Length, 0, new DocumentFragment(new[] { new Paragraph(text) }));

    [Fact]
    public void A_save_that_only_stamps_its_time_is_not_a_new_version()
    {
        // Found in Phase 43: each save stamps when it was saved, which made every save after the first differ.
        var d = Doc("Unchanged.");
        d.Properties = d.Properties with { Modified = When, LastModifiedBy = "A. Gardener" };
        Assert.True(DocumentHistory.Record(d, "A. Gardener", "", When));
        d.Properties = d.Properties with { Modified = When.AddMinutes(5), LastModifiedBy = "Sam Field" };
        Assert.False(DocumentHistory.Record(d, "Sam Field", "", When.AddMinutes(5)));
        Assert.Equal(When.AddMinutes(5), d.Properties.Modified);   // the document's own stamp is left as it was
    }

    [Fact]
    public void Each_save_records_a_version_but_not_one_the_same_as_the_last()
    {
        var d = Doc("First draft.");
        Assert.True(DocumentHistory.Record(d, "A. Gardener", "", When));
        Assert.False(DocumentHistory.Record(d, "A. Gardener", "", When.AddMinutes(1)));   // nothing changed
        Assert.True(DocumentHistory.Record(d, "A. Gardener", "Before the big edit", When.AddMinutes(2)));   // a comment is worth a version
        Type(d, " More.");
        Assert.True(DocumentHistory.Record(d, "A. Gardener", "", When.AddMinutes(3)));
        Assert.Equal(new[] { 1, 2, 3 }, d.History.Select(v => v.Number));
        Assert.Equal("Version 2, 5 Nov 2026 10:32, by A. Gardener: Before the big edit", d.History[1].Describe());
    }

    [Fact]
    public void The_swdoc_carries_the_history_and_each_version_opens_as_it_was()
    {
        var d = Doc("One.");
        DocumentHistory.Record(d, "Jo Marsh", "", When);
        Type(d, "Two.");
        DocumentHistory.Record(d, "Jo Marsh", "", When.AddHours(1));
        var back = DocumentFile.Deserialize(DocumentFile.Serialize(d));
        Assert.Equal(2, back.History.Count);
        Assert.Equal("One.", DocumentHistory.Open(back, back.History[0], "Notes").GetText());
        Assert.Equal(d.GetText(), DocumentHistory.Open(back, back.History[1], "Notes").GetText());
        Assert.Empty(DocumentHistory.Open(back, back.History[1], "Notes").History);   // a version has no history of its own
    }

    [Fact]
    public void A_picture_is_kept_once_however_many_versions_show_it()
    {
        var picture = new ImageContent { Data = Convert.ToBase64String(Bytes(3000)), PixelWidth = 10, PixelHeight = 10 };
        var d = new TextDocument(new[] { new Paragraph(new[] { Run.ForImage(picture, CharacterFormat.Default) }), new Paragraph("Caption.") });
        for (var k = 0; k < 4; k++)
        {
            Type(d, $"Edit {k}.");
            DocumentHistory.Record(d, "", "", When.AddMinutes(k));
        }
        Assert.Equal(4, d.History.Count);
        Assert.Single(d.HistoryPictures);
        var json = DocumentFile.Serialize(d);
        var escaped = System.Text.Json.JsonSerializer.Serialize(picture.Data)[1..201];   // as the file has it, + escaped
        Assert.Equal(2, Regex.Matches(json, Regex.Escape(escaped)).Count);   // the document's own, and the history's one
        var first = DocumentHistory.Open(DocumentFile.Deserialize(json), d.History[0], "Notes");
        Assert.Equal(picture.Data, first.Paragraphs[0].Runs[0].Image!.Data);
    }

    [Fact]
    public void A_version_opened_is_read_only_every_edit_refused()
    {
        var d = Doc("Kept as it was.");
        DocumentHistory.Record(d, "", "", When);
        var old = DocumentHistory.Open(d, d.History[0], "Notes");
        Assert.StartsWith("Version 1", old.ReadOnlyReason);

        TextDocument? refused = null;
        void Note(TextDocument doc) => refused = doc;
        UndoStack.Refused += Note;
        try
        {
            var undo = new UndoStack();
            undo.Apply(old, 0, 4, new DocumentFragment(new[] { new Paragraph("Changed") }), 0);
            undo.ApplySections(old, old.SectionFormats(), 0);
            undo.ApplyWithState(old, 0, old.Length, DocumentFragment.Empty, DocumentState.Of(old), 0);
            Assert.False(undo.CanUndo);
        }
        finally { UndoStack.Refused -= Note; }
        Assert.Same(old, refused);
        Assert.Equal("Kept as it was.", old.GetText());
    }

    [Fact]
    public void Deleting_versions_drops_the_pictures_none_left_shows()
    {
        var picture = new ImageContent { Data = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }) };
        var d = new TextDocument(new[] { new Paragraph(new[] { Run.ForImage(picture, CharacterFormat.Default) }) });
        DocumentHistory.Record(d, "", "", When);
        d.Replace(0, d.Length, new DocumentFragment(new[] { new Paragraph("No picture now.") }));
        DocumentHistory.Record(d, "", "", When.AddMinutes(1));
        Assert.Single(d.HistoryPictures);

        DocumentHistory.Delete(d, new[] { 2 });
        Assert.Single(d.HistoryPictures);   // version 1 still shows it
        DocumentHistory.Delete(d, new[] { 1 });
        Assert.Empty(d.History);
        Assert.Empty(d.HistoryPictures);
    }

    [Fact]
    public void Comparing_marks_what_went_and_what_came_word_by_word()
    {
        var older = Doc("The cat sat.", "A line that goes.", "The end.");
        var newer = Doc("The black cat sat.", "The end.", "A new last line.");
        var compared = DocumentHistory.Compare(older, newer, "A. Gardener", When, "Version 1 compared");

        string Marked(Paragraph p) => string.Concat(p.Runs.Select(r => r.Format.Revision?.Kind switch
        {
            RevisionKind.Insert => "+" + r.Text + "+", RevisionKind.Delete => "-" + r.Text + "-", _ => r.Text,
        }));
        Assert.Equal(new[] { "The +black +cat sat.", "-A line that goes.-", "The end.", "+A new last line.+" }, compared.Paragraphs.Select(Marked));
        Assert.Equal(RevisionKind.Delete, compared.Paragraphs[1].Format.MarkRevision?.Kind);
        Assert.Equal("A. Gardener", compared.Paragraphs[0].Runs.First(r => r.Format.Revision != null).Format.Revision!.Author);
        Assert.Equal("Version 1 compared", compared.ReadOnlyReason);
    }

    [Fact]
    public void Restoring_a_version_is_one_undo_step_its_page_and_all()
    {
        var d = Doc("Old words.");
        d.FinalSection = d.FinalSection with { Setup = PageSetup.Default with { Columns = 2 } };
        DocumentHistory.Record(d, "", "", When);
        d.Replace(0, d.Length, new DocumentFragment(new[] { new Paragraph("New words.") }));
        d.FinalSection = d.FinalSection with { Setup = PageSetup.Default };

        var old = DocumentHistory.Open(d, d.History[0], "Notes");
        var undo = new UndoStack();
        undo.ApplyWithState(d, 0, d.Length, new DocumentFragment(old.Paragraphs.ToList()).AsAuthoritative(),
                            new DocumentState(old.Styles, old.Adventure, old.Comments, old.FinalSection), 0);
        Assert.Equal("Old words.", d.GetText());
        Assert.Equal(2, d.FinalSection.Setup.Columns);
        undo.Undo(d);
        Assert.Equal("New words.", d.GetText());
        Assert.Equal(1, d.FinalSection.Setup.Columns);
    }
}
