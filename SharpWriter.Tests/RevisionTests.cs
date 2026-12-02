using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>Tracked changes and comments in the model (16.1).</summary>
public class RevisionTests
{
    static readonly DateTime When = new(2026, 10, 21, 9, 30, 0);
    static readonly CharacterFormat Plain = CharacterFormat.Default;

    static TextDocument Doc(params string[] paragraphs) => new(paragraphs.Select(t => new Paragraph(t, Plain)));

    /// <summary>Applies a span replacement as the editor will, through the document's own Replace.</summary>
    static void Apply(TextDocument d, (int Start, int Length, DocumentFragment Fragment) edit) => d.Replace(edit.Start, edit.Length, edit.Fragment);

    static void Track(TextDocument d, int start, int length, string text, string author = "Rory")
    {
        var fragment = text.Length == 0 ? DocumentFragment.Empty : DocumentFragment.FromText(text, Plain);
        var (s, l, f, _) = Revisions.TrackedReplace(d, start, length, fragment, author, When);
        d.Replace(s, l, f);
    }

    /// <summary>The text with insertions in [+…] and deletions in [-…], paragraph marks as | (a changed one as |+ or |-).</summary>
    static string Marked(TextDocument d) => string.Join("", d.Paragraphs.Select((p, i) =>
        string.Concat(p.Runs.Select(r => r.Format.Revision?.Kind switch
        {
            RevisionKind.Insert => "[+" + r.Text + "]",
            RevisionKind.Delete => "[-" + r.Text + "]",
            _ => r.Text,
        })) + (i < d.Paragraphs.Count - 1 ? p.Format.MarkRevision?.Kind switch { RevisionKind.Insert => "|+", RevisionKind.Delete => "|-", _ => "|" } : "")));

    [Fact]
    public void Typing_over_a_word_while_tracking_keeps_it_marked_deleted_and_the_new_text_after_it()
    {
        var d = Doc("The garden grew 40 kinds.");
        Track(d, 16, 2, "42");
        Assert.Equal("The garden grew [-40][+42] kinds.", Marked(d));
        Assert.Equal("The garden grew 4042 kinds.", d.GetText());   // deleted text is still text: offsets still index it
    }

    [Fact]
    public void Deleting_your_own_insertion_takes_it_out_altogether()
    {
        var d = Doc("Plain text.");
        Track(d, 5, 0, " added");
        Assert.Equal("Plain[+ added] text.", Marked(d));
        Track(d, 5, 6, "");
        Assert.Equal("Plain text.", Marked(d));
    }

    [Fact]
    public void Someone_elses_insertion_is_marked_deleted_not_removed()
    {
        var d = Doc("Plain text.");
        Track(d, 5, 0, " theirs", author: "Sam");
        Track(d, 5, 7, "", author: "Rory");
        Assert.Equal("Plain[- theirs] text.", Marked(d));
        Assert.Equal("Rory", d.Paragraphs[0].Runs[1].Format.Revision!.Author);
    }

    [Fact]
    public void Deleting_deleted_text_again_changes_nothing()
    {
        var d = Doc("abc def");
        Track(d, 0, 3, "");
        var once = Marked(d);
        Track(d, 0, 3, "");
        Assert.Equal(once, Marked(d));
    }

    [Fact]
    public void A_tracked_Enter_inserts_a_marked_paragraph_mark_and_deleting_a_mark_marks_it()
    {
        var d = Doc("First second");
        Track(d, 5, 0, "\n");
        Assert.Equal("First|+ second", Marked(d));
        Assert.Equal(2, d.Paragraphs.Count);

        var e = Doc("One", "Two");
        Track(e, 3, 1, "");
        Assert.Equal("One|-Two", Marked(e));
        Assert.Equal(2, e.Paragraphs.Count);   // still two until accepted
    }

    [Fact]
    public void Word_packed_times_round_trip_to_the_minute()
    {
        Assert.Equal(When, Revisions.FromDttm(Revisions.ToDttm(When)));
        Assert.Equal(new DateTime(2099, 12, 31, 23, 59, 0), Revisions.FromDttm(Revisions.ToDttm(new DateTime(2099, 12, 31, 23, 59, 0))));
        Assert.Equal(0, Revisions.ToDttm(default));
        Assert.Equal(default, Revisions.FromDttm(0));
        // RTF numbers are signed 32-bit: a late weekday sets the top bit, which a reader sees negative.
        var saturday = new DateTime(2026, 10, 24, 8, 0, 0);
        Assert.Equal(saturday, Revisions.FromDttm((uint)(int)Revisions.ToDttm(saturday)));
    }

    [Fact]
    public void Splitting_a_paragraph_whose_mark_is_deleted_keeps_the_deletion_on_its_mark()
    {
        var d = Doc("One two", "Three");
        Track(d, 7, 1, "");          // the mark after "two", deleted
        Track(d, 3, 0, "\n");        // then "One" split off
        Assert.Equal("One|+ two|-Three", Marked(d));
    }

    [Fact]
    public void Accepting_everything_applies_the_changes_and_rejecting_takes_them_back()
    {
        var d = Doc("The garden grew 40 kinds.", "Next.");
        Track(d, 16, 2, "42");
        Track(d, 27, 1, "");                       // the mark: "40" is still text
        Track(d, 0, 0, "Now: ");
        var marked = Marked(d);
        Assert.Equal("[+Now: ]The garden grew [-40][+42] kinds.|-Next.", marked);

        var accepted = Doc(); accepted = new TextDocument(d.Paragraphs);
        Apply(accepted, Revisions.Accept(accepted, 0, accepted.Length));
        Assert.Equal("Now: The garden grew 42 kinds.Next.", Marked(accepted));

        var rejected = new TextDocument(d.Paragraphs);
        Apply(rejected, Revisions.Reject(rejected, 0, rejected.Length));
        Assert.Equal("The garden grew 40 kinds.|Next.", Marked(rejected));
    }

    [Fact]
    public void Accepting_one_change_leaves_the_others()
    {
        var d = Doc("abc def ghi");
        Track(d, 0, 3, "");
        Track(d, 8, 3, "");   // offsets still count the deleted abc
        var changes = Revisions.Changes(d);
        Assert.Equal(2, changes.Count);
        Apply(d, Revisions.Accept(d, changes[1].Start, changes[1].Length));
        Assert.Equal("[-abc] def ", Marked(d));
    }

    [Fact]
    public void Changes_are_listed_in_order_with_their_authors()
    {
        var d = Doc("abc", "def");
        Track(d, 0, 0, "x", author: "Sam");
        Track(d, 4, 1, "", author: "Rory");     // the mark after "xabc"
        var changes = Revisions.Changes(d);
        Assert.Equal(new[] { (0, 1, RevisionKind.Insert, false), (4, 1, RevisionKind.Delete, true) },
                     changes.Select(c => (c.Start, c.Length, c.Revision.Kind, c.IsParagraphMark)));
        Assert.Equal(new[] { "Sam", "Rory" }, Revisions.Authors(d));
    }

    [Fact]
    public void A_mark_between_table_cells_never_joins_them()
    {
        var d = Doc("Before");
        d.Insert(d.Length, TableOperations.BuildTable(1, 1, 2));
        var before = d.Paragraphs.Count;
        var (s, l, f) = Revisions.Accept(d, 0, d.Length);   // nothing tracked: nothing joins
        d.Replace(s, l, f);
        Assert.Equal(before, d.Paragraphs.Count);
    }

    [Fact]
    public void The_resolved_document_is_the_final_text_without_comments()
    {
        var d = Doc("Keep this, drop that.");
        Track(d, 10, 11, "");
        var (s, l, f, comments) = Revisions.AddComment(d, 0, 4, new Comment { Id = 1, Author = "Rory", Text = "Good." });
        d.Replace(s, l, f);
        d.Comments = comments;
        var final = Revisions.Resolved(d);
        Assert.Equal("Keep this,", final.GetText());
        Assert.All(final.Paragraphs.SelectMany(p => p.Runs), r => Assert.Null(r.Format.Comments));
        Assert.Equal("Keep this, drop that.", Revisions.Resolved(d, reject: true).GetText());
    }

    [Fact]
    public void A_comment_marks_its_text_and_is_found_again_and_removed_with_its_replies()
    {
        var d = Doc("The garden grew 42 kinds.");
        var (s, l, f, comments) = Revisions.AddComment(d, 16, 8, new Comment { Id = 1, Author = "Rory", Text = "Is that right?", Date = When });
        d.Replace(s, l, f);
        d.Comments = comments.Append(new Comment { Id = 2, Author = "Sam", Text = "Yes, counted.", ParentId = 1, Date = When.AddMinutes(5) }).ToList();

        Assert.Equal((16, 8), Revisions.RangeOf(d, 1));
        Assert.Equal("The garden grew 42 kinds.", d.GetText());
        var thread = Revisions.Thread(d);
        Assert.Equal(new[] { 1, 2 }, thread.Select(t => t.Comment.Id));
        Assert.Equal(3, Revisions.NextCommentId(d));

        // A second comment overlapping the first.
        (s, l, f, comments) = Revisions.AddComment(d, 11, 7, new Comment { Id = 3, Author = "Sam", Text = "Grew where?" });
        d.Replace(s, l, f);
        d.Comments = comments;
        Assert.Equal(new[] { 1, 3 }, Revisions.CommentIds(d.Paragraphs[0].Runs.Single(r => r.Text.Contains("42")).Format));

        (s, l, f, comments) = Revisions.DeleteComment(d, 1);
        d.Replace(s, l, f);
        d.Comments = comments;
        Assert.Null(Revisions.RangeOf(d, 1));
        Assert.Equal(new[] { 3 }, d.Comments.Select(c => c.Id));
        Assert.Equal((11, 7), Revisions.RangeOf(d, 3));
    }

    [Fact]
    public void Changes_and_comments_survive_a_swdoc()
    {
        var d = Doc("The garden grew 40 kinds.", "Next.");
        Track(d, 16, 2, "42");
        Track(d, 27, 1, "");
        var (s, l, f, comments) = Revisions.AddComment(d, 0, 3, new Comment { Id = 1, Author = "Rory", Text = "Title?", Date = When, Done = true });
        d.Replace(s, l, f);
        d.Comments = comments;

        var back = DocumentFile.Deserialize(DocumentFile.Serialize(d));
        Assert.Equal(Marked(d), Marked(back));
        Assert.Equal(d.Comments, back.Comments);
        Assert.Equal((0, 3), Revisions.RangeOf(back, 1));
        Assert.Equal(Revisions.Changes(d), Revisions.Changes(back));
    }

    [Fact]
    public void Undo_takes_back_a_comment_and_its_place_in_the_document()
    {
        var d = Doc("Some text here.");
        var undo = new UndoStack();
        var (s, l, f, comments) = Revisions.AddComment(d, 5, 4, new Comment { Id = 1, Author = "Rory", Text = "Why?" });
        undo.ApplyWithState(d, s, l, f, DocumentState.Of(d) with { Comments = comments }, 0);
        Assert.Single(d.Comments);
        undo.Undo(d);
        Assert.Empty(d.Comments);
        Assert.Null(Revisions.RangeOf(d, 1));
    }

    [Fact]
    public void Rtf_replies_as_Word_writes_them_belong_to_their_comment()
    {
        // Word's own form: each reply a range of its own and \atnparent counting back; keys that are not small numbers;
        // a name in \revtbl and \atnauthor with hex-escaped braces and Latin-1.
        var d = SharpWriter.Import.RtfImporter.Read(
            @"{\rtf1\ansi\ansicpg1252{\*\revtbl {Unknown;}{Zo\'eb \'7bed\'7d;}}\pard Some {\*\atrfstart 1208353416}{\*\atrfstart 189093956}" +
            @"{\revised\revauth1\revdttm669686366 text}{\*\atrfend 1208353416}{\*\atnid R}{\*\atnauthor Rory}\chatn{\*\annotation{\*\atnref 1208353416}{\*\atndate 669686366}\pard\plain{\chatn }{Why?}}" +
            @"{\*\atrfend 189093956}{\*\atnid Z}{\*\atnauthor Zo\'eb \'7bed\'7d}\chatn{\*\annotation{\*\atnref 189093956}{\*\atnparent -1}\pard\plain{\chatn }{Because.}}" +
            @" here.\par}");
        Assert.Equal("Some text here.", d.GetText());
        var comment = Assert.Single(d.Comments, c => c.ParentId == null);
        var reply = Assert.Single(d.Comments, c => c.ParentId != null);
        Assert.Equal(("Rory", "Why?"), (comment.Author, comment.Text));
        Assert.Equal(("Zoë {ed}", "Because.", comment.Id), (reply.Author, reply.Text, reply.ParentId));
        Assert.Equal((5, 4), Revisions.RangeOf(d, comment.Id));
        Assert.Null(Revisions.RangeOf(d, reply.Id));   // the text carries only the comment's id
        Assert.Equal("Zoë {ed}", Assert.Single(Revisions.Changes(d)).Revision.Author);
    }
}
