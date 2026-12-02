using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    /// <summary>The editor as Find and Replace sees it, as the main window presents it.</summary>
    sealed class EditorFindTarget : IFindTarget
    {
        readonly DocumentEditor _editor;
        public EditorFindTarget(DocumentEditor editor) => _editor = editor;
        public string DocumentText => _editor.Text;
        public (int Start, int Length) Selection => _editor.Selection;
        public int CaretIndex => _editor.CaretIndex;
        public void SelectRange(int start, int length) => _editor.SelectRange(start, length);
        public void ReplaceRange(int start, int length, string replacement)
        {
            _editor.SelectRange(start, length);
            _editor.InsertText(replacement);
        }
        public void ReplaceSpans(IReadOnlyList<TextReplacement> replacements) => _editor.ReplaceSpans(replacements);
    }

    static void RegexReplace()
    {
        Console.WriteLine("Find and Replace with regular expressions, in the editor");

        var bold = CharacterFormat.Default with { Bold = true };
        var italic = CharacterFormat.Default with { Italic = true };
        TextDocument Sample() => new(new List<Paragraph>
        {
            new(new[] { new Run("Due "), new Run("2026-10-16", bold), new Run(", paid "), new Run("2025-01-02", italic), new Run(".") }),
            new(new[] { new Run("Smith, Ada") }),
            new(new[] { new Run("Lovelace, Augusta"), Run.ForNote(Footnote("A note.")) }),
        });

        var document = Sample();
        var (editor, _) = Laid(document, EditorViewMode.Page, 900, 900);
        var target = new EditorFindTarget(editor);
        var original = editor.Text;

        // Dates turned round, each keeping its own formatting.
        var dates = new FindSession(target) { Term = @"(\d{4})-(\d\d)-(\d\d)", Replacement = "$3/$2/$1", UseRegex = true };
        var said = dates.ReplaceAll();
        var first = editor.Document.Paragraphs[0];
        Check("Replace All with groups: each match becomes its own text", said == "Replaced 2 occurrences." &&
              first.Text == "Due 16/10/2026, paid 02/01/2025.", $"{said} \"{first.Text}\"");
        Check("each replacement keeps the formatting it replaced",
              first.Runs.Any(r => r.Text == "16/10/2026" && r.Format.Bold) && first.Runs.Any(r => r.Text == "02/01/2025" && r.Format.Italic),
              string.Join(" | ", first.Runs.Select(r => $"{r.Text}{(r.Format.Bold ? "[b]" : "")}{(r.Format.Italic ? "[i]" : "")}")));

        // Names turned round, paragraph by paragraph; the note rides along untouched.
        var names = new FindSession(target) { Term = @"^(\w+), (\w+)", Replacement = "$2 $1", UseRegex = true };
        names.ReplaceAll();
        Check("^ anchors each paragraph, and a note after the match stays where it was",
              editor.Document.Paragraphs[1].Text == "Ada Smith" &&
              editor.Document.Paragraphs[2].Text == "Augusta Lovelace" + Run.ObjectReplacement &&
              editor.Document.Notes().Single().Note.Text == "A note.",
              $"\"{editor.Document.Paragraphs[1].Text}\" \"{editor.Document.Paragraphs[2].Text}\"");

        editor.PerformUndo();
        editor.PerformUndo();
        Check("each Replace All is one undo step", editor.Text == original);

        // A paragraph mark in the replacement makes a paragraph like its own.
        var listed = new TextDocument(new List<Paragraph>
        {
            new(new[] { new Run("red; green; blue") }, ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center }),
        });
        var (split, _) = Laid(listed, EditorViewMode.Page, 900, 900);
        new FindSession(new EditorFindTarget(split)) { Term = "; ", Replacement = @"\n", UseRegex = true }.ReplaceAll();
        var paragraphs = split.Document.Paragraphs;
        Check("\\n in the replacement starts a paragraph, formatted as the one it was in",
              paragraphs.Count == 3 && paragraphs.Select(p => p.Text).SequenceEqual(new[] { "red", "green", "blue" }) &&
              paragraphs.All(p => p.Format.Alignment == ParagraphAlignment.Center),
              string.Join(" / ", paragraphs.Select(p => $"{p.Text}:{p.Format.Alignment}")));

        // And a pattern can join paragraphs back up.
        new FindSession(new EditorFindTarget(split)) { Term = @"\n", Replacement = ", ", UseRegex = true }.ReplaceAll();
        Check("\\n in the pattern finds a paragraph mark, and replacing it joins paragraphs",
              split.Document.Paragraphs.Count == 1 && split.Document.Paragraphs[0].Text == "red, green, blue",
              split.Document.Paragraphs[0].Text);

        // Find Next selects the whole match, whatever its length.
        var (finder, _) = Laid(Sample(), EditorViewMode.Page, 900, 900);
        var find = new FindSession(new EditorFindTarget(finder)) { Term = @"\b[A-Z]\w+", UseRegex = true, MatchCase = true };
        var steps = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            find.FindNext();
            var (s, l) = finder.Selection;
            steps.Add(finder.Text.Substring(s, l));
        }
        Check("Find Next selects each whole match in turn, then wraps",
              string.Join(",", steps) == "Due,Smith,Ada,Lovelace,Augusta,Due", string.Join(",", steps));
    }
}
