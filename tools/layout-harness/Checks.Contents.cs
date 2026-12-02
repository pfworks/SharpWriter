using System.Reflection;
using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>The table of contents' rows as the editor placed them: entry, bounds, page.</summary>
    static List<(int Entry, Rect Bounds, int Page)> ContentsRows(DocumentEditor editor)
    {
        var rows = (System.Collections.IEnumerable)typeof(DocumentEditor).GetField("_contentsRows", Hidden)!.GetValue(editor)!;
        var list = new List<(int, Rect, int)>();
        foreach (var row in rows)
        {
            var t = row.GetType();
            list.Add(((int)t.GetField("Entry")!.GetValue(row)!, (Rect)t.GetField("Bounds")!.GetValue(row)!, (int)t.GetField("Page")!.GetValue(row)!));
        }
        return list;
    }

    static IReadOnlyList<OutlineEntry> LaidOutline(DocumentEditor editor) =>
        (IReadOnlyList<OutlineEntry>)typeof(DocumentEditor).GetField("_outline", Hidden)!.GetValue(editor)!;

    static Dictionary<int, string> HeadingPages(DocumentEditor editor) =>
        (Dictionary<int, string>)typeof(DocumentEditor).GetField("_headingPages", Hidden)!.GetValue(editor)!;

    /// <summary>A table of contents, then <paramref name="chapters"/> chapters of a heading and some long paragraphs.</summary>
    static TextDocument Book(int chapters, int paragraphsEach)
    {
        var styles = StyleSheet.CreateDefault();
        var body = styles.Get("Normal");
        var list = new List<Paragraph> { new(new[] { Run.ForToc(new TocContent(), body.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, body)) };
        for (var c = 1; c <= chapters; c++)
        {
            var h = styles.Get(c % 3 == 0 ? "Heading 2" : "Heading 1");
            list.Add(new Paragraph(new[] { new Run($"Chapter {c}", h.Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, h)));
            for (var p = 0; p < paragraphsEach; p++)
                list.Add(new Paragraph(new[] { new Run($"Chapter {c}, paragraph {p}: " + string.Concat(Enumerable.Repeat("plain words to fill the line ", 10)), body.Character) },
                                       StyleSheet.ApplyTo(ParagraphFormat.Default, body)));
        }
        list.Add(new Paragraph("", body.Character));
        return new TextDocument(list) { Styles = styles };
    }

    static void TableOfContents()
    {
        Console.WriteLine("The table of contents");

        var (editor, probe) = Laid(Book(8, 6), EditorViewMode.Page, 900, 900);
        var rows = ContentsRows(editor);
        var outline = LaidOutline(editor);
        Check("its rows: a title, then a row a heading", rows.Count == 1 + 8 && rows[0].Entry == -1 && rows.Skip(1).Select(r => r.Entry).SequenceEqual(Enumerable.Range(0, 8)),
              $"{rows.Count} rows: {string.Join(",", rows.Select(r => r.Entry))}");

        // Each entry's page number is the page its heading landed on.
        var lines = probe.Lines();
        var pages = HeadingPages(editor);
        var wrong = outline.Where(e =>
        {
            var page = lines.First(l => l.AbsStart >= editor.Document.StartOfParagraph(e.Paragraph)).Page + 1;
            return !pages.TryGetValue(e.Paragraph, out var label) || label != page.ToString();
        }).Select(e => e.Text).ToList();
        Check("each entry's number is the page its heading is on", wrong.Count == 0 && pages.Values.Distinct().Count() > 2,
              wrong.Count > 0 ? string.Join(",", wrong) : string.Join(",", outline.Select(e => pages[e.Paragraph])));

        // The rows run down the page below its line, without overlapping the text after.
        var firstText = lines.First(l => l.AbsStart >= editor.Document.StartOfParagraph(1));
        var lastRow = rows[^1].Bounds;
        Check("the rows stack below its line, and the text after starts below them",
              rows.Zip(rows.Skip(1)).All(p => p.Second.Bounds.Y >= p.First.Bounds.Bottom - 0.5) && firstText.Y >= lastRow.Bottom - 0.5,
              $"last row ends {lastRow.Bottom:F0}, next text at {firstText.Y:F0}");

        // Live: a heading renamed, and one added, show at once.
        var third = outline[2].Paragraph;
        editor.Document.Replace(editor.Document.StartOfParagraph(third), editor.Document.Paragraphs[third].Length,
            new DocumentFragment(new[] { new Paragraph(new[] { new Run("Renamed chapter", editor.Document.Paragraphs[third].Runs[0].Format) }, editor.Document.Paragraphs[third].Format) }));
        editor.SelectRange(editor.Document.Length, 0);
        editor.InsertParagraphBreak();
        editor.ApplyStyle("Heading 1");
        editor.InsertText("Appendix");
        Relayout(editor, 900, 900);
        outline = LaidOutline(editor);
        rows = ContentsRows(editor);
        Check("it is live: a heading renamed and one added appear without asking",
              outline.Any(e => e.Text == "Renamed chapter") && outline[^1].Text == "Appendix" && rows.Count == 1 + 9,
              $"{rows.Count} rows; last {outline[^1].Text}");

        // Ctrl+click on an entry goes to its heading; a plain click selects the contents.
        var appendixRow = ContentsRows(editor)[^1].Bounds;
        typeof(DocumentEditor).GetMethod("ClickContents", Hidden)!.Invoke(editor, new object[] { appendixRow.Center, true });
        Check("Ctrl+click on an entry goes to its heading", editor.CaretParagraph == outline[^1].Paragraph, $"paragraph {editor.CaretParagraph}");
        typeof(DocumentEditor).GetMethod("ClickContents", Hidden)!.Invoke(editor, new object[] { appendixRow.Center, false });
        Check("a plain click selects the table of contents", editor.Selection == (0, 1), $"{editor.Selection}");

        // Many headings: the rows go on to the next page as lines do.
        var (long_, _) = Laid(Book(70, 0), EditorViewMode.Page, 900, 900);
        var longRows = ContentsRows(long_);
        var rowPages = longRows.Select(r => r.Page).Distinct().ToList();
        var contentBottoms = (IReadOnlyList<object>)typeof(DocumentEditor).GetField("_pages", Hidden)!.GetValue(long_)!.As<System.Collections.IList>().Cast<object>().ToList();
        var overflow = longRows.Count(r =>
        {
            var page = contentBottoms[r.Page];
            var member = (MemberInfo?)page.GetType().GetProperty("Content") ?? page.GetType().GetField("Content")!;
            var content = (Rect)(member is PropertyInfo p ? p.GetValue(page) : ((FieldInfo)member).GetValue(page))!;
            return r.Bounds.Bottom > content.Bottom + 0.5;
        });
        Check("a long table of contents goes on over pages, never past a page's foot",
              longRows.Count == 71 && rowPages.Count >= 2 && overflow == 0, $"{longRows.Count} rows over pages {string.Join(",", rowPages)}, {overflow} past a foot");

        // Draft view: the rows, with no page numbers to give.
        var (draft, _) = Laid(Book(4, 2), EditorViewMode.Draft, 900, 900);
        Check("in draft view the entries are there, without page numbers", ContentsRows(draft).Count == 5 && HeadingPages(draft).Count == 0);

        // The text screen: rows on the grid, with numbers.
        var (text, _) = Laid(Book(4, 2), EditorViewMode.Text, 900, 900);
        var cellHeight = ((Size)typeof(DocumentEditor).GetProperty("TextCell", Hidden | BindingFlags.Public)!.GetValue(text)!).Height;
        Check("on the text screen, a row a cell high, with page numbers",
              ContentsRows(text).Count == 5 && ContentsRows(text).All(r => Math.Abs(r.Bounds.Height - cellHeight) < 0.5) && HeadingPages(text).Count == 4,
              $"{ContentsRows(text).Count} rows, {HeadingPages(text).Count} numbers");

        // Inserting one is a single undo step, and it stands in a paragraph of its own.
        var styles = StyleSheet.CreateDefault();
        var plain = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("Before and after", styles.Get("Normal").Character) }),
            new Paragraph(new[] { new Run("A heading", styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1"))),
        }) { Styles = styles };
        var (inserting, _) = Laid(plain, EditorViewMode.Page, 900, 900);
        inserting.SelectRange(7, 0);    // between "Before " and "and after"
        inserting.InsertContents(new TocContent());
        var texts = inserting.Document.Paragraphs.Select(p => p.Text.Replace(Run.ObjectReplacement, '#')).ToList();
        Check("Insert puts it in a paragraph of its own, splitting the one it was in", string.Join("|", texts) == "Before |#|and after|A heading",
              string.Join("|", texts));
        inserting.PerformUndo();
        Check("and one undo takes it out", string.Join("|", inserting.Document.Paragraphs.Select(p => p.Text)) == "Before and after|A heading");
    }

    static T As<T>(this object o) => (T)o;
}
