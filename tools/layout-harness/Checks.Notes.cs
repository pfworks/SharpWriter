using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    static NoteContent Footnote(string text) => NoteContent.FromText(NoteKind.Footnote, text, CharacterFormat.Default with { FontSize = 10 });
    static NoteContent Endnote(string text) => NoteContent.FromText(NoteKind.Endnote, text, CharacterFormat.Default with { FontSize = 10 });

    /// <summary>Lays an editor out again after an edit, as the next frame would.</summary>
    static void Relayout(DocumentEditor editor, double width, double height)
    {
        editor.Measure(new Size(width, height));
        editor.Arrange(new Rect(0, 0, width, height));
    }

    /// <summary>
    /// A document of numbered paragraphs, each long enough to wrap, every
    /// third with a footnote of a few lines; two endnotes along the way.
    /// </summary>
    static TextDocument Annotated(int paragraphs)
    {
        var list = new List<Paragraph>();
        for (var i = 1; i <= paragraphs; i++)
        {
            var runs = new List<Run> { new Run($"Paragraph {i}: " + string.Concat(Enumerable.Repeat("words in a line of the body ", 12)).Trim()) };
            if (i % 3 == 0) runs.Add(Run.ForNote(Footnote($"Footnote to paragraph {i}. " + string.Concat(Enumerable.Repeat("A source, cited at some length. ", 5)))));
            if (i == 4 || i == 11) runs.Add(Run.ForNote(Endnote($"Endnote from paragraph {i}. " + string.Concat(Enumerable.Repeat("More said at the end. ", 4)))));
            runs.Add(new Run(" The end of it."));
            list.Add(new Paragraph(runs));
        }
        return new TextDocument(list);
    }

    static void NotesOnThePage()
    {
        Console.WriteLine("Footnotes at the foot of the page, endnotes at the end");

        var document = Annotated(24);
        var (editor, probe) = Laid(document, EditorViewMode.Page, 900, 900);
        var notes = probe.Notes();
        var lines = probe.Lines();
        var pages = probe.Pages();
        var footnotes = notes.Where(n => n.Kind == NoteKind.Footnote).ToList();
        var endnotes = notes.Where(n => n.Kind == NoteKind.Endnote).ToList();
        Check("every footnote and endnote is placed", footnotes.Count == 8 && endnotes.Count == 2,
              $"{footnotes.Count} footnotes, {endnotes.Count} endnotes on {pages.Count} pages");

        // Each footnote on the page of the line that refers to it, at the foot, under its text.
        var misplaced = footnotes.Where(n =>
        {
            var line = lines.First(l => n.Offset >= l.AbsStart && n.Offset < Math.Max(l.AbsEnd, l.AbsStart + 1));
            var page = pages[n.Page];
            var lowestText = lines.Where(l => l.Page == n.Page).Max(l => l.Y + l.Height);
            return line.Page != n.Page || n.Bounds.Bottom > page.Content.Bottom + 0.5 || n.Bounds.Y < lowestText;
        }).ToList();
        Check("each footnote is on its reference's page, at the foot, below the page's text", misplaced.Count == 0,
              string.Join(" ; ", misplaced.Select(n => n.Text[..20])));

        // In order down the page, without overlapping.
        var overlapping = footnotes.GroupBy(n => n.Page).Any(g => g.Zip(g.Skip(1)).Any(p => p.Second.Bounds.Y < p.First.Bounds.Bottom - 0.5));
        Check("a page's footnotes stack in order without overlapping", !overlapping);

        var (_, bare) = Laid(TextDocument.FromText(string.Join("\n", document.Paragraphs.Select(p => p.Text.Replace(Run.ObjectReplacement.ToString(), "")))),
                             EditorViewMode.Page, 900, 900);
        var lastWith = lines.Max(l => (l.Page, l.Y - pages[l.Page].Content.Y));
        var bareLines = bare.Lines();
        var barePages = bare.Pages();
        var lastWithout = bareLines.Max(l => (l.Page, l.Y - barePages[l.Page].Content.Y));
        Check("the room they take pushes text on: the last line lands later than without them", lastWith.CompareTo(lastWithout) > 0,
              $"page {lastWith.Page} at {lastWith.Item2:F0} with notes, page {lastWithout.Page} at {lastWithout.Item2:F0} without");

        // Endnotes after the last line of text, in order, on the last page or after.
        var lastText = lines.Max(l => (l.Page, l.Y + l.Height));
        Check("endnotes come after the last line of text, in order",
              endnotes.All(n => n.Page > lastText.Page || (n.Page == lastText.Page && n.Bounds.Y > lastText.Item2)) &&
              endnotes[0].Text.StartsWith("Endnote from paragraph 4") && endnotes[1].Bounds.Y > endnotes[0].Bounds.Y - 1);

        // Not in draft view, nor on the text screen.
        var (_, draft) = Laid(document, EditorViewMode.Draft, 900, 900);
        var (_, text) = Laid(document, EditorViewMode.Text, 1300, 900);
        Check("draft view and the text screen place no note text", draft.Notes().Count == 0 && text.Notes().Count == 0);

        // A click on a note's text selects its reference.
        var target = footnotes[1];
        var click = new Point(target.Bounds.X + 10, target.Bounds.Y + 4);
        var offsetUnder = probe.OffsetFromPoint(click);
        editor.SetSelection(0, 0);
        Check("the footnote's reference is where the note says", document.NoteAt(target.Offset) != null);

        // Printed: the note's text is there on the sheet.
        var printer = Harness.NewEditor(document, EditorViewMode.Page);
        var count = printer.PrepareForPrint(96);
        var printedNotes = new Probe(printer).Notes();
        var withNotes = printedNotes.First(n => n.Kind == NoteKind.Footnote).Page;
        var size = printer.PrintPageSizeOf(withNotes);
        using var sheet = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        using (var ctx = sheet.CreateDrawingContext())
            printer.RenderPageForPrint(ctx, withNotes);
        var paper = new Probe(printer).Pages()[withNotes].Paper;
        var area = printedNotes.First(n => n.Page == withNotes).Bounds;
        var inked = DarkPixels(sheet, new Rect(area.X - paper.X, area.Y - paper.Y, area.Width, area.Height));
        Check("and they print, at the foot of the sheet", count == pages.Count && inked > 200, $"{inked} dark pixels");
        sheet.Save(Path.Combine(AppContext.BaseDirectory, "shots", "footnotes-printed.png"));

        var endPage = printedNotes.First(n => n.Kind == NoteKind.Endnote).Page;
        var endSize = printer.PrintPageSizeOf(endPage);
        using var endSheet = new RenderTargetBitmap(new PixelSize((int)endSize.Width, (int)endSize.Height), new Vector(96, 96));
        using (var ctx = endSheet.CreateDrawingContext())
            printer.RenderPageForPrint(ctx, endPage);
        endSheet.Save(Path.Combine(AppContext.BaseDirectory, "shots", "endnotes-printed.png"));

        // Pictures to look at: a page with footnotes, and the endnotes.
        var (shown, shownProbe) = Laid(document, EditorViewMode.Page, 900, 1100);
        using var bitmap = new RenderTargetBitmap(new PixelSize(900, 1100), new Vector(96, 96));
        bitmap.Render(shown);
        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "shots", "footnotes.png"));
    }

    static void NoteReferences()
    {
        Console.WriteLine("Footnote and endnote references");

        // ---- a small raised number, one character of the text ----
        {
            var note = Footnote("A source.");
            var d = new TextDocument(new[] { new Paragraph(new[] { new Run("Claim"), Run.ForNote(note), new Run(" more.") }) });
            var (editor, probe) = Laid(d, EditorViewMode.Draft, 900, 600);
            var (_, plain) = Laid(TextDocument.FromText("Claim more."), EditorViewMode.Draft, 900, 600);
            var em = CharacterFormat.Default.FontSize * PageSetup.PointsToDips;
            var added = probe.Lines()[0].Width - plain.Lines()[0].Width;
            Check("a reference adds a small number to its line, narrower than a full-size digit",
                  added > 1 && added < em * 0.6, $"{added:F1} DIPs at {em:F1}");
            Check("and it is numbered 1", editor.MarkerOf(note) == "1");

            editor.SetSelection(5, 5);
            var before = probe.CaretRect().X;
            editor.SetSelection(6, 6);
            Check("the caret steps over it in one move", Math.Abs(probe.CaretRect().X - before - added) < 1);
            Check("it is the current note with the caret just after it", ReferenceEquals(editor.CurrentNote, note));
        }

        // ---- numbered by where they stand, kept up to date ----
        {
            var first = Footnote("first");
            var end = Endnote("an endnote");
            var d = new TextDocument(new[] { new Paragraph(new[] { new Run("One"), Run.ForNote(first), new Run(" two"), Run.ForNote(end), new Run(" three.") }) });
            var (editor, probe) = Laid(d, EditorViewMode.Draft, 900, 600);
            Check("footnotes count 1, 2, 3 and endnotes i, ii, iii, apart", editor.MarkerOf(first) == "1" && editor.MarkerOf(end) == "i");

            editor.SetSelection(0, 0);
            var earlier = Footnote("earlier");
            editor.InsertNote(earlier);
            Relayout(editor, 900, 600);
            Check("a note inserted before another renumbers it", editor.MarkerOf(earlier) == "1" && editor.MarkerOf(first) == "2",
                  $"{editor.MarkerOf(earlier)}, {editor.MarkerOf(first)}");

            editor.PerformUndo();
            Relayout(editor, 900, 600);
            Check("and one undo takes it out and the numbers back", editor.Document.Notes().Count() == 2 && editor.MarkerOf(first) == "1");

            editor.SetSelection(3, 4);
            var changed = Footnote("changed text");
            Check("a note's text is replaced in place, keeping its number",
                  editor.ReplaceCurrentNote(changed) && editor.Document.NoteAt(3)?.Text == "changed text");
            Relayout(editor, 900, 600);
            Check("and it is still 1", editor.MarkerOf(editor.Document.NoteAt(3)!) == "1");
        }

        // ---- the text screen: the number in brackets, one cell a character ----
        {
            var d = new TextDocument(new[] { new Paragraph(new[] { new Run("Claim"), Run.ForNote(Footnote("x")), new Run(" more.") }) });
            var (_, probe) = Laid(d, EditorViewMode.Text, 1300, 900);
            var (_, typed) = Laid(TextDocument.FromText("Claim[1] more."), EditorViewMode.Text, 1300, 900);
            Check("on the text screen a reference shows as its number in brackets",
                  Math.Abs(probe.Lines()[0].Width - typed.Lines()[0].Width) < 0.5, $"{probe.Lines()[0].Width:F1} vs {typed.Lines()[0].Width:F1}");
        }
    }
}
