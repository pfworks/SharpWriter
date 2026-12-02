using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    static void TrackedChanges()
    {
        Console.WriteLine("Tracked changes (16.2)");

        // ---- editing while tracking ----
        var (editor, _) = Laid(TextDocument.FromText("The garden grew 40 kinds."), EditorViewMode.Page);
        editor.Author = "Rory";
        editor.TrackChanges = true;
        editor.SetSelection(16, 18);
        editor.InsertText("4");
        editor.InsertText("2");
        string Marked(TextDocument d) => string.Concat(d.Paragraphs.SelectMany(p => p.Runs).Select(r => r.Format.Revision?.Kind switch
        {
            RevisionKind.Insert => "[+" + r.Text + "]",
            RevisionKind.Delete => "[-" + r.Text + "]",
            _ => r.Text,
        }));
        Check("typing over a selection: the old text marked deleted, the new after it, inserted, as one run",
              Marked(editor.Document) == "The garden grew [-40][+42] kinds." && editor.CaretIndex == 20, Marked(editor.Document));

        editor.SetSelection(26, 26);   // after "kinds"
        editor.DeleteSelectionOr(-1);
        editor.DeleteSelectionOr(-1);
        Check("Backspace marks the character before deleted and steps over it",
              Marked(editor.Document) == "The garden grew [-40][+42] kin[-ds]." && editor.CaretIndex == 24, $"{Marked(editor.Document)} caret {editor.CaretIndex}");
        editor.SetSelection(18, 18);
        editor.DeleteSelectionOr(+1);
        Check("Delete takes out your own insertion altogether", Marked(editor.Document) == "The garden grew [-40][+2] kin[-ds].", Marked(editor.Document));
        editor.PerformUndo();
        Check("undo puts it back", Marked(editor.Document) == "The garden grew [-40][+42] kin[-ds].", Marked(editor.Document));

        editor.SetSelection(editor.Document.Length, editor.Document.Length);
        editor.InsertParagraphBreak();
        Check("Enter while tracking inserts a marked paragraph mark",
              editor.Document.Paragraphs.Count == 2 && editor.Document.Paragraphs[0].Format.MarkRevision?.Kind == RevisionKind.Insert);
        editor.PerformUndo();

        // ---- Replace All is tracked too ----
        var (replacing, _) = Laid(TextDocument.FromText("red, red and red"), EditorViewMode.Page);
        replacing.Author = "Rory";
        replacing.TrackChanges = true;
        replacing.ReplaceSpans(new[] { new TextReplacement(0, 3, "blue"), new TextReplacement(5, 3, "blue"), new TextReplacement(13, 3, "blue") });
        Check("Replace All while tracking marks each match deleted and its replacement inserted",
              Marked(replacing.Document) == "[-red][+blue], [-red][+blue] and [-red][+blue]", Marked(replacing.Document));

        // ---- untracked typing beside a change is plain ----
        editor.TrackChanges = false;
        editor.SetSelection(18, 18);   // after the deleted "40"
        editor.InsertText("x");
        Check("with tracking off, text typed beside a change is plain",
              editor.Document.Paragraphs[0].Runs.Any(r => r.Text.Contains('x') && r.Format.Revision == null), Marked(editor.Document));
        editor.PerformUndo();

        // ---- reviewing ----
        editor.SetSelection(0, 0);
        Check("Next Change selects the first", editor.GoToChange(+1) && editor.Selection == (16, 2) && editor.CurrentChange?.Revision.Kind == RevisionKind.Delete);
        Check("and the next after it", editor.GoToChange(+1) && editor.Selection == (18, 2));
        Check("Previous Change goes back", editor.GoToChange(-1) && editor.Selection == (16, 2));
        Check("accepting the deletion takes the text out and selects the next change",
              editor.ResolveChanges(accept: true) && Marked(editor.Document) == "The garden grew [+42] kin[-ds]." && editor.Selection == (16, 2), Marked(editor.Document));
        Check("rejecting an insertion takes it out", editor.ResolveChanges(accept: false) && Marked(editor.Document) == "The garden grew  kin[-ds].", Marked(editor.Document));
        editor.PerformUndo();
        editor.PerformUndo();
        Check("each one undo step", Marked(editor.Document) == "The garden grew [-40][+42] kin[-ds].", Marked(editor.Document));
        Check("Accept All leaves no change", editor.ResolveChanges(accept: true, all: true) && editor.Changes.Count == 0 &&
              editor.Document.GetText() == "The garden grew 42 kin.", editor.Document.GetText());
        Check("and nothing to accept then", !editor.ResolveChanges(accept: true));
        editor.PerformUndo();

        // ---- the views ----
        var plainFinal = Laid(TextDocument.FromText("The garden grew 42 kin."), EditorViewMode.Page).Item1;
        var plainOriginal = Laid(TextDocument.FromText("The garden grew 40 kinds."), EditorViewMode.Page).Item1;
        double EndX(DocumentEditor e) { e.SetSelection(e.Document.Paragraphs[0].Length, e.Document.Paragraphs[0].Length); return new Probe(e).CaretRect().X; }
        var allX = EndX(editor);
        editor.MarkupView = MarkupView.Final;
        Laid(editor);
        var finalX = EndX(editor);
        editor.MarkupView = MarkupView.Original;
        Laid(editor);
        var originalX = EndX(editor);
        Check("Final shows the line as if accepted, Original as if rejected, All with both",
              Math.Abs(finalX - EndX(plainFinal)) < 0.5 && Math.Abs(originalX - EndX(plainOriginal)) < 0.5 && allX > originalX + 1,
              $"all {allX:0.#}, final {finalX:0.#} (plain {EndX(plainFinal):0.#}), original {originalX:0.#} (plain {EndX(plainOriginal):0.#})");
        Check("and no offset moves: the text is the same", editor.Document.GetText() == "The garden grew 4042 kinds.");
        editor.MarkupView = MarkupView.All;

        // ---- what is drawn ----
        const int w = 900, h = 420;
        var shown = Harness.NewEditor(editor.Document, EditorViewMode.Page);
        shown.Zoom = 1.5;
        shown.Author = "Rory";
        var pixels = Harness.Render(shown, w, h);
        var colour = shown.AuthorColour("Rory");
        var (cr, cg, cb) = (Convert.ToInt32(colour[1..3], 16), Convert.ToInt32(colour[3..5], 16), Convert.ToInt32(colour[5..7], 16));
        var authorInk = Harness.ColourInk(pixels, w, h, cr, cg, cb, 40);
        var text = Harness.DarkInk(pixels, w, h);
        Check("the changes in their author's colour", authorInk.Count > 100, authorInk.ToString());
        Check("a second author gets another colour", shown.AuthorColour("Sam") != colour);
        SaveShot(shown, w, h, "tracked-changes.png");

        shown.MarkupView = MarkupView.Final;
        var finalPixels = Harness.Render(shown, w, h);
        // On the page only: the desk around it is a dark grey too.
        static Harness.Ink OnPage(byte[] p, int w, int h) =>
            Harness.Measure(p, w, h, (r, g, b, a) => a > 40 && r < 90 && g < 90 && b < 90);
        var (allInk, finalInk) = (OnPage(pixels, w, h), OnPage(finalPixels, w, h));
        Check("a bar in the margin beside the changed line, left of the text", allInk.MinX < finalInk.MinX - 3, $"ink from x {allInk.MinX}, text from {finalInk.MinX}");
        var finalColour = Harness.ColourInk(finalPixels, w, h, cr, cg, cb, 40);
        // A few reddish pixels are the anti-aliasing at black glyphs' edges, not markup.
        Check("Final: no markup, no bar", finalColour.Count < 20, finalColour.ToString());
        SaveShot(shown, w, h, "tracked-changes-final.png");

        // The text screen: the author's colour as near as sixteen get.
        var (screen, _) = Laid(editor.Document, EditorViewMode.Text);
        SaveShot(screen, w, h, "tracked-changes-text.png");
        screen.MarkupView = MarkupView.Final;
        Laid(screen);
        var plainScreen = Laid(TextDocument.FromText("The garden grew 42 kin."), EditorViewMode.Text).Item1;
        Check("the text screen's Final view hides deleted text in whole cells",
              Math.Abs(EndX(screen) - EndX(plainScreen)) < 0.5, $"{EndX(screen):0.#} against {EndX(plainScreen):0.#}");

        // ---- kept with the document ----
        var saved = DocumentFile.Deserialize(DocumentFile.Serialize(editor.Document));
        Check(".swdoc keeps whether changes are tracked, and the changes", !saved.TrackChanges && Marked(saved) == Marked(editor.Document) &&
              DocumentFile.Deserialize(DocumentFile.Serialize(new TextDocument { TrackChanges = true })).TrackChanges);
    }

    static void Comments()
    {
        Console.WriteLine("Comments (16.3)");

        var (editor, _) = Laid(TextDocument.FromText("The garden grew forty kinds of rose."), EditorViewMode.Page);
        editor.Author = "Rory";
        editor.SetSelection(18, 18);   // in "forty"
        var id = editor.AddComment("Is that right?");
        Check("with nothing selected, a comment goes on the word at the caret, and selects it",
              id == 1 && Revisions.RangeOf(editor.Document, 1) == (16, 5) && editor.Selection == (16, 5));
        Check("the text is unchanged", editor.Document.GetText() == "The garden grew forty kinds of rose.");
        editor.SetSelection(22, 27);   // "kinds"
        Check("on a selection, the selection", editor.AddComment("Which?") == 2 && Revisions.RangeOf(editor.Document, 2) == (22, 5));
        editor.SetSelection(18, 18);
        Check("the comment the caret is in", editor.CommentAtCaret == 1);

        editor.ReplyToComment(1, "Yes, counted.");
        editor.ReplyToComment(3, "Thanks.");   // a reply to a reply joins the thread
        Check("replies join the comment's thread, in order", Revisions.Thread(editor.Document).Select(t => t.Comment.Id).SequenceEqual(new[] { 1, 3, 4, 2 }) &&
              editor.Document.Comments.Single(c => c.Id == 4).ParentId == 1);
        editor.EditComment(1, "Is forty right?");
        Check("edited", editor.Document.Comments.Single(c => c.Id == 1).Text == "Is forty right?");
        editor.PerformUndo();
        Check("and undo takes the edit back", editor.Document.Comments.Single(c => c.Id == 1).Text == "Is that right?");

        // ---- drawn ----
        const int w = 900, h = 300;
        static bool Shade(int r, int g, int b) => r > 230 && g > 200 && g < 245 && b > 110 && b < 170;
        int Shaded(DocumentEditor e) { var p = Harness.Render(e, w, h); return Harness.Measure(p, w, h, (r, g, b, a) => a > 200 && Shade(r, g, b)).Count; }
        editor.Zoom = 1.5;
        editor.SetSelection(0, 0);
        var open = Shaded(editor);
        Check("commented text is shaded pale yellow", open > 400, $"{open}px");
        SaveShot(editor, w, h, "comments.png");
        editor.SetCommentDone(1, true);
        var resolvedOne = Shaded(editor);
        Check("resolving one takes its shading away, the other's stays", resolvedOne > 100 && resolvedOne < open * 0.75, $"{resolvedOne}px of {open}");
        Check("resolving resolves its replies too", editor.Document.Comments.Where(c => c.Id == 1 || c.ParentId == 1).All(c => c.Done));
        editor.SetCommentDone(1, false);

        // ---- deleting ----
        editor.DeleteComment(3);
        Check("deleting a reply leaves the comment", editor.Document.Comments.Select(c => c.Id).SequenceEqual(new[] { 1, 2, 4 }));
        editor.DeleteComment(1);
        Check("deleting a comment takes its replies and its mark", editor.Document.Comments.Select(c => c.Id).SequenceEqual(new[] { 2 }) &&
              Revisions.RangeOf(editor.Document, 1) == null && Revisions.RangeOf(editor.Document, 2) == (22, 5));
        editor.PerformUndo();
        Check("which undo takes back, words and mark", editor.Document.Comments.Count == 3 && Revisions.RangeOf(editor.Document, 1) == (16, 5));

        editor.SetSelection(4, 4);
        editor.InsertText("big ");
        Check("typing before a comment moves it along", Revisions.RangeOf(editor.Document, 1) == (20, 5));

        // The text screen shades it in a colour it has.
        var (screen, _) = Laid(editor.Document, EditorViewMode.Text);
        SaveShot(screen, w, h, "comments-text.png");

        var empty = new TextDocument();
        var (blank, _) = Laid(empty, EditorViewMode.Page);
        Check("no comment where there is no word", blank.AddComment("Nothing") == null && blank.Document.Comments.Count == 0);
    }

    static void SaveShot(DocumentEditor editor, int w, int h, string name)
    {
        editor.Measure(new Size(w, h));
        editor.Arrange(new Rect(0, 0, w, h));
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bitmap.Render(editor);
        var shots = Path.Combine(AppContext.BaseDirectory, "shots");
        Directory.CreateDirectory(shots);
        bitmap.Save(Path.Combine(shots, name));
    }
}
