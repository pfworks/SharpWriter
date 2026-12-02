using Avalonia;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// Phase 58: citations showing what their sources make of them in the
    /// document's style, and the bibliography laid out below its line, an
    /// entry a row with Word's hanging indent, over pages, following the style.
    /// </summary>
    static void CitationChecks()
    {
        Console.WriteLine("Citations and the bibliography");
        var sheet = StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 12 });
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        Run T(string text) => new(text, body);
        Run C(string tag, string pages = "") => Run.ForCitation(new CitationContent(tag, pages), body);
        var smith = new Source { Tag = "Smi19", Type = SourceType.Book, Authors = new[] { new Person("Smith", "John", "A.") }, Title = "The Art of Gardening", Year = "2019", City = "London", Publisher = "Green Press" };
        var taylor = new Source
        {
            Tag = "Tay20", Type = SourceType.JournalArticle, Authors = new[] { new Person("Taylor", "Emma", "R.") }, Title = "Pollinators in Decline",
            JournalName = "Journal of Ecology", Year = "2020", Volume = "45", Issue = "3", Pages = "112-130",
        };

        TextDocument Sample() => new(new[]
        {
            new Paragraph(new[] { T("Gardens "), C("Smi19", "23"), T(" and bees "), C("Tay20"), T(".") }),
            new Paragraph(new[] { Run.ForBibliography(new BibliographyContent(), body) }),
        }) { Styles = sheet, Sources = new[] { taylor, smith } };

        var (editor, probe) = Laid(Sample(), EditorViewMode.Page, 900, 1300);
        string Shown() => editor.Document.Paragraphs[0].Runs.Aggregate("", (s, r) => s + (r.Citation is { } c ? "⟨" + Citations.Shown(editor.Document, c) + "⟩" : r.Text));
        Check("APA: the citations as Word's", Shown() == "Gardens ⟨(Smith, 2019, p. 23)⟩ and bees ⟨(Taylor, 2020)⟩.", Shown());
        var rows = editor.BibliographyRowsLaid();
        string Texts() => string.Join(" | ", editor.BibliographyRowsLaid().Select(r => string.Join(" ", r.Lines)));
        Check("the bibliography lists both, by author, italics where Word's are", Texts() ==
              "Smith, J. A. (2019). *The Art of Gardening.* London: Green Press. | Taylor, E. R. (2020). Pollinators in Decline. *Journal of Ecology, 45*(3), 112-130.", Texts());
        Check("below the bibliography's line, on its page", rows.All(r => r.Page == 0) && rows[0].Bounds.Y > probe.CaretRect().Y, string.Join(",", rows.Select(r => r.Page)));

        // A citation takes the room of what it shows.
        var gardens = "Gardens ".Length;
        editor.SetSelection(gardens, gardens);
        var before = probe.CaretRect().X;
        editor.SetSelection(gardens + 1, gardens + 1);
        Check("a citation is as wide as its words", probe.CaretRect().X - before > 80, $"{probe.CaretRect().X - before:F1} DIPs");

        // Wrapped: a long entry's later lines hang half an inch in.
        var narrow = Sample();
        narrow.Sources = new[] { taylor with { Title = "Pollinators in Decline: A Very Long Title About Bees and Butterflies and Moths and Their Many Flowers" } };
        var (thin, _) = Laid(narrow, EditorViewMode.Page, 500, 1300);
        var wrapped = thin.BibliographyRowsLaid()[0];
        Check("a long entry wraps to more than one line", wrapped.Lines.Count > 1, string.Join(" / ", wrapped.Lines));

        // IEEE: numbered by first citation, the number in the hang.
        editor.SetCitationStyle(CitationStyle.Ieee);
        Check("IEEE: [1, p. 23] and [2]", Shown() == "Gardens ⟨[1, p. 23]⟩ and bees ⟨[2]⟩.", Shown());
        Check("IEEE: the bibliography in citation order, numbered", Texts().StartsWith("[1]\tJ. A. Smith, The Art of Gardening") && Texts().Contains("| [2]\tE. R. Taylor"), Texts());

        // Chicago, and a source changed: both follow.
        editor.SetCitationStyle(CitationStyle.Chicago);
        editor.SetSources(new[] { smith with { Year = "2018" }, taylor });
        Check("Chicago, the year changed: (Smith 2018, 23)", Shown().Contains("⟨(Smith 2018, 23)⟩"), Shown());
        Check("and the entry too", Texts().StartsWith("Smith, John A. 2018. *The Art of Gardening.*"), Texts());

        // No sources: Word's words.
        editor.SetSources(Array.Empty<Source>());
        Check("no sources: Word's note", Texts() == BibliographyContent.Empty, Texts());
        Check("a citation of a missing source says so", Shown().Contains(Citations.InvalidSource), Shown());
        editor.SetSources(new[] { smith, taylor });

        // Many sources run over pages, each entry whole on one.
        var many = Sample();
        many.Sources = Enumerable.Range(1, 60).Select(i => smith with { Tag = "S" + i, Title = "Book Number " + i.ToString("00") }).ToList();
        var (long_, _) = Laid(many, EditorViewMode.Page, 900, 1300);
        var manyRows = long_.BibliographyRowsLaid();
        Check("sixty entries, over more than one page", manyRows.Count == 60 && manyRows.Select(r => r.Page).Distinct().Count() > 1, string.Join(",", manyRows.Select(r => r.Page).Distinct()));

        // Draft view: below its line too.
        var (draft, _) = Laid(Sample(), EditorViewMode.Draft, 900, 1300);
        Check("draft view lays it out too", draft.BibliographyRowsLaid().Count == 2 && draft.BibliographyRowsLaid().All(r => r.Page == -1));


        // Editing: a citation inserted at the caret, undone; a bibliography inserted with its heading.
        var (edited, _) = Laid(Sample(), EditorViewMode.Page, 900, 1300);
        var end = edited.Document.Paragraphs[0].Length;
        edited.SetSelection(end, end);
        edited.InsertCitation(new CitationContent("Tay20", "5"));
        string Cites(DocumentEditor e) => string.Join(",", e.Document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsCitation).Select(r => r.Citation!.Tag + ":" + r.Citation.Pages));
        Check("Insert Citation puts one at the caret", Cites(edited) == "Smi19:23,Tay20:,Tay20:5", Cites(edited));
        Check("and the caret is just after it, where Edit Citation finds it", edited.CurrentCitation?.Citation.Pages == "5");
        edited.ReplaceCitation(edited.CurrentCitation!.Value.Offset, new CitationContent("Tay20", "6-7"));
        Check("Edit Citation changes its pages", Cites(edited) == "Smi19:23,Tay20:,Tay20:6-7", Cites(edited));
        edited.PerformUndo();
        edited.PerformUndo();
        Check("undo takes both back", Cites(edited) == "Smi19:23,Tay20:", Cites(edited));
        edited.SetSelection(edited.Document.Length, edited.Document.Length);
        edited.InsertBibliography();
        var bibliographies = edited.Document.Paragraphs.Count(p => p.Runs.Any(r => r.IsBibliography));
        Check("Bibliography inserts a heading and the bibliography", bibliographies == 2 && edited.Document.Paragraphs.Any(p => p.Text == "Bibliography" && p.Format.StyleName == "Heading 1"),
              string.Join(" | ", edited.Document.Paragraphs.Select(p => p.Text)));
        using var bmp = new RenderTargetBitmap(new PixelSize(900, 700), new Vector(96, 96));
        editor.SetCitationStyle(CitationStyle.Apa);
        editor.SetSelection(0, 0);
        bmp.Render(editor);
        bmp.Save(Path.Combine(AppContext.BaseDirectory, "shots", "citations.png"));
    }
}
