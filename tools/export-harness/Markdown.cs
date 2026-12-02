using SharpWriter;
using SharpWriter.Import;
using SharpWriter.Model;

namespace exp;

/// <summary>Markdown (Phase 23): real Markdown read and written back, and a document with everything through it.</summary>
static class Markdown
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SharpWriter", "SharpWriter.csproj"))) dir = dir.Parent;
        return dir!.FullName;
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Markdown (23)");

        // The project's own Markdown, as real Markdown to read: read, written, read again the same.
        var root = RepoRoot();
        foreach (var name in new[] { "README.md", "FEATURES.md", "HANDOFF.md", Path.Combine("docs", "manual", "manual.md") })
        {
            var text = File.ReadAllText(Path.Combine(root, name));
            var first = MarkdownImporter.Read(text, Path.GetDirectoryName(Path.Combine(root, name)));
            var written = MarkdownWriter.Write(first, "x").Text;
            var second = MarkdownImporter.Read(written);
            var again = MarkdownWriter.Write(second, "x").Text;
            var headings = first.Paragraphs.Count(p => p.Format.StyleName.StartsWith("Heading") || p.Format.StyleName == "Title");
            Check($"{name}: read ({first.Paragraphs.Count} paragraphs, {headings} headings, {first.Tables().Count} tables), written, read again the same",
                  first.GetText() == second.GetText() && written == again && headings > 0,
                  first.GetText() != second.GetText() ? FirstDifference(first.GetText(), second.GetText()) : written != again ? "markdown " + FirstDifference(written, again) : "");
        }

        // A document with everything Markdown can say, written beside its pictures and read back.
        var document = Sample();
        var path = Path.Combine(directory, "markdown.md");
        var output = MarkdownWriter.Write(document, "markdown-images");
        foreach (var (relative, bytes) in output.Pictures)
        {
            var file = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
        File.WriteAllText(path, output.Text);
        Check("written: the picture saved beside it, and linked", output.Pictures.Count == 1 &&
              File.Exists(Path.Combine(directory, "markdown-images", "picture-1.png")) && output.Text.Contains("](markdown-images/picture-1.png)"));
        var back = MarkdownImporter.Read(File.ReadAllText(path), directory);
        Check("read back: the same words, the picture, the table, the note, the equation, the list",
              Words(back) == Words(Resolved(document)) && back.Paragraphs.SelectMany(p => p.Runs).Count(r => r.Image != null) == 1 &&
              back.Tables().Count == 1 && back.Paragraphs.SelectMany(p => p.Runs).Count(r => r.Note != null) == 1 &&
              back.Paragraphs.SelectMany(p => p.Runs).Count(r => r.Equation != null) == 1 && back.Paragraphs.Count(p => p.Format.IsList) == 2,
              $"{Words(back)}\n          was {Words(Resolved(document))}");
        Check("tracked changes go as the final text, comments not at all", !output.Text.Contains("deleted") && output.Text.Contains("kept"));
        return _failures;
    }

    static TextDocument Resolved(TextDocument d) => Revisions.Resolved(d);

    static string Words(TextDocument d) => string.Join(" ", d.GetText().Split(new[] { ' ', '\n', '\t', TextDocument.LineBreak, Run.ObjectReplacement }, StringSplitOptions.RemoveEmptyEntries));

    static string FirstDifference(string a, string b)
    {
        var i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        return $"at {i}: «{a.Substring(Math.Max(0, i - 30), Math.Min(60, a.Length - Math.Max(0, i - 30)))}» / «{b.Substring(Math.Max(0, i - 30), Math.Min(60, b.Length - Math.Max(0, i - 30)))}»";
    }

    static TextDocument Sample()
    {
        var plain = CharacterFormat.Default;
        var d = new TextDocument();
        ParagraphFormat Style(string s) => StyleSheet.ApplyTo(ParagraphFormat.Default, d.Styles.Get(s));
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        d = new TextDocument(new[]
        {
            new Paragraph(new[] { new Run("A Garden", plain) }, Style("Title")),
            new Paragraph(new[] { new Run("Roses", plain) }, Style("Heading 1")),
            new Paragraph(new[]
            {
                new Run("Some ", plain), new Run("bold", plain with { Bold = true }), new Run(" text deleted kept, ", plain),
                Run.ForEquation(new EquationContent { Latex = "a^2+b^2" }, plain), new Run(" and a note", plain),
                Run.ForNote(new NoteContent { Kind = NoteKind.Footnote, Paragraphs = new[] { new Paragraph("Its text.", plain) } }, plain),
                new Run(". A picture: ", plain),
                Run.ForImage(new ImageContent { Data = Convert.ToBase64String(png), Format = "png", AltText = "dot", PixelWidth = 1, PixelHeight = 1 }, plain),
            }, ParagraphFormat.Default),
            new Paragraph(new[] { new Run("First", plain) }, ParagraphFormat.Default with { List = ListKind.Bullet }),
            new Paragraph(new[] { new Run("Second", plain) }, ParagraphFormat.Default with { List = ListKind.Number, ListLevel = 1 }),
            new Paragraph("After.", plain),
        });
        d.Insert(d.Length, TableOperations.BuildTable(1, 2, 2));
        var t = d.Tables()[0];
        foreach (var (r, c, text) in new[] { (0, 0, "Name"), (0, 1, "Amount"), (1, 0, "Ada"), (1, 1, "£40") })
            d.Replace(d.StartOfParagraph(t.Cell(r, c)[0]), 0, DocumentFragment.FromText(text, plain));

        // A tracked deletion of "deleted ", which the Markdown leaves out.
        var at = d.GetText().IndexOf("deleted ", StringComparison.Ordinal);
        var (s, l, f, _) = Revisions.TrackedReplace(d, at, 8, DocumentFragment.Empty, "Rory", DateTime.Now);
        d.Replace(s, l, f);
        return d;
    }
}
