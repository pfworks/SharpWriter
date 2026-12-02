using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>Tracked changes and comments through every format, and back (16.4).</summary>
static class Review
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static readonly DateTime Monday = new(2026, 10, 19, 9, 30, 0);
    static readonly DateTime Tuesday = new(2026, 10, 20, 14, 5, 0);
    const string Rory = "Rory";
    const string Zoe = "Zoë O'Brien {editor}";   // characters RTF must escape

    static void Track(TextDocument d, int start, int length, string text, string author, DateTime when)
    {
        var fragment = text.Length == 0 ? DocumentFragment.Empty : DocumentFragment.FromText(text, CharacterFormat.Default);
        var (s, l, f, _) = Revisions.TrackedReplace(d, start, length, fragment, author, when);
        d.Replace(s, l, f);
    }

    static void Comment(TextDocument d, int start, int length, Comment comment)
    {
        var (s, l, f, comments) = Revisions.AddComment(d, start, length, comment);
        d.Replace(s, l, f);
        d.Comments = comments;
    }

    /// <summary>
    /// Changes by two authors in two paragraphs, a deleted paragraph mark and
    /// an inserted one, an insertion in a table cell; comments that overlap and
    /// one that crosses a paragraph, a reply, and one resolved.
    /// </summary>
    public static TextDocument Sample()
    {
        var d = new TextDocument(new[]
        {
            new Paragraph("The garden grew 40 kinds of rose.", CharacterFormat.Default),
            new Paragraph("Second paragraph, with a comment on it.", CharacterFormat.Default),
            new Paragraph("Third, which is joined to the second.", CharacterFormat.Default),
        });
        Track(d, 16, 2, "42", Rory, Monday);                     // 40 → 42
        Track(d, 26, 8, "", Zoe, Tuesday);                       // " of rose" deleted: the 40 is still text
        Track(d, 0, 0, "Now: ", Zoe, Tuesday);                   // inserted at the start
        var secondEnd = d.StartOfParagraph(1) + d.Paragraphs[1].Length;
        Track(d, secondEnd, 1, "", Rory, Monday);                // the mark between the second and third, deleted
        Track(d, d.StartOfParagraph(1) + 6, 0, "\n", Rory, Monday);   // "Second" ends a paragraph of its own: an inserted mark

        // A table, a word inserted in its first cell.
        d.Insert(d.Length, TableOperations.BuildTable(TableOperations.NextTableId(d), 1, 2));
        var cell = d.Tables()[0].Cell(0, 0)[0];
        d.Replace(d.StartOfParagraph(cell), 0, DocumentFragment.FromText("Cell", CharacterFormat.Default));
        Track(d, d.StartOfParagraph(cell) + 4, 0, " text", Zoe, Tuesday);

        // Comments: on "comment", with a reply; one resolved that runs from "rose" over the paragraph's end into "Second".
        var text = d.GetText();
        var commentAt = text.IndexOf("comment on", StringComparison.Ordinal);
        Comment(d, commentAt, 7, new Comment { Id = 1, Author = Rory, Date = Monday, Text = "Is \"this\" right? {braces} and \\ too.\nA second line." });
        d.Comments = d.Comments.Append(new Comment { Id = 2, Author = Zoe, Date = Tuesday, Text = "Yes — checked.", ParentId = 1 }).ToList();
        var roseAt = text.IndexOf("rose", StringComparison.Ordinal);
        var secondAt = text.IndexOf("Second", StringComparison.Ordinal);
        Comment(d, roseAt, secondAt + 6 - roseAt, new Comment { Id = 3, Author = Zoe, Date = Tuesday, Text = "Resolved one.", Done = true });
        Comment(d, commentAt + 3, 10, new Comment { Id = 4, Author = Rory, Date = Monday, Text = "Overlapping." });

        d.TrackChanges = true;
        return d;
    }

    /// <summary>
    /// What a document says about its changes and comments, character by
    /// character so that how its runs are split does not matter: each stretch
    /// of text with its change (who, when) and comment ids, each paragraph mark
    /// with its change, then every comment and whether changes are tracked.
    /// </summary>
    static string Signature(TextDocument d)
    {
        static string Key(Revision? r, string? comments) =>
            (r == null ? "" : (r.Kind == RevisionKind.Insert ? "+" : "-") + r.Author + "@" + r.Date.ToString("MM-dd HH:mm")) +
            (comments == null ? "" : "#" + comments);

        var sb = new StringBuilder();
        string? current = null;
        void Text(string key, string text)
        {
            if (key != current)
            {
                if (current is { Length: > 0 }) sb.Append(']');
                if (key.Length > 0) sb.Append('[').Append(key).Append(' ');
                current = key;
            }
            sb.Append(text);
        }

        for (var i = 0; i < d.Paragraphs.Count; i++)
        {
            var p = d.Paragraphs[i];
            foreach (var run in p.Runs)
                foreach (var c in run.Text) Text(Key(run.Format.Revision, run.Format.Comments), c.ToString());
            if (i < d.Paragraphs.Count - 1) Text("", p.Format.MarkRevision is { } m ? "¶" + Key(m, null) + " " : "¶ ");
        }
        if (current is { Length: > 0 }) sb.Append(']');

        sb.Append(" || ");
        foreach (var c in d.Comments.OrderBy(c => c.Id))
            sb.Append($"{c.Id}:{c.Author}@{c.Date:MM-dd HH:mm}:{c.Text.Replace('\n', '/')}:{c.ParentId}:{(c.Done ? "done" : "open")}; ");
        sb.Append(d.TrackChanges ? "tracked" : "untracked");
        return sb.ToString();
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Tracked changes and comments (16.4)");
        var document = Sample();
        var expected = Signature(document);
        var changes = Revisions.Changes(document);
        Check("the sample: changes by two authors, a deleted mark and an inserted one, one in a cell; four comments",
              changes.Count >= 7 && changes.Count(c => c.IsParagraphMark) == 2 && Revisions.Authors(document).Count == 2 && document.Comments.Count == 4,
              $"{changes.Count} changes");

        // ---- DOCX ----
        var docx = Path.Combine(directory, "review.docx");
        ExportHelper.ExportToDocx(document, docx, "review");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var main = package.MainDocumentPart!;
            var body = main.Document.Body!;
            Check("docx: w:ins and w:del around the changed runs, deleted text as w:delText, by their authors",
                  body.Descendants<W.InsertedRun>().Any(i => i.Author?.Value == Zoe) && body.Descendants<W.DeletedRun>().Any(i => i.Author?.Value == Zoe) &&
                  body.Descendants<W.DeletedText>().Any(t => t.Text == "40") && !body.Descendants<W.DeletedRun>().SelectMany(r => r.Descendants<W.Text>()).Any());
            Check("docx: the changed paragraph marks in their w:pPr/w:rPr",
                  body.Descendants<W.ParagraphMarkRunProperties>().Count(m => m.GetFirstChild<W.Deleted>() != null) == 1 &&
                  body.Descendants<W.ParagraphMarkRunProperties>().Count(m => m.GetFirstChild<W.Inserted>() != null) == 1);
            Check("docx: comment ranges and references in the text, the reply's with its comment's",
                  body.Descendants<W.CommentRangeStart>().Count() == 4 && body.Descendants<W.CommentRangeEnd>().Count() == 4 &&
                  body.Descendants<W.CommentReference>().Count() == 4);
            var comments = main.WordprocessingCommentsPart?.Comments?.Elements<W.Comment>().ToList() ?? new();
            var extended = main.WordprocessingCommentsExPart?.CommentsEx?.Elements<DocumentFormat.OpenXml.Office2013.Word.CommentEx>().ToList() ?? new();
            Check("docx: comments.xml with each comment's words, a line a paragraph; commentsExtended.xml with the reply's parent and the resolved one",
                  comments.Count == 4 && comments.First(c => c.Id?.Value == "1").Elements<W.Paragraph>().Count() == 2 &&
                  extended.Count == 4 && extended.Count(e => e.ParaIdParent != null) == 1 && extended.Count(e => e.Done?.Value == true) == 1);
            Check("docx: w:trackRevisions in the settings", main.DocumentSettingsPart?.Settings?.GetFirstChild<W.TrackRevisions>() != null);
        }
        var fromDocx = Signature(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
        Check("docx: read back, every change and comment where it was, by whom and when", fromDocx == expected,
              fromDocx == expected ? "" : $"\n          was {expected}\n          now {fromDocx}");

        // ---- RTF ----
        var rtf = Path.Combine(directory, "review.rtf");
        ExportHelper.ExportToRtf(document, rtf, "review");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: \\revtbl, \\revised and \\deleted with their authors and times, and \\revisions",
              rtfText.Contains(@"{\*\revtbl {Unknown;}") && rtfText.Contains(@"\revised\revauth") && rtfText.Contains(@"\deleted\revauthdel") &&
              rtfText.Contains(@"\revisions"));
        var starts = System.Text.RegularExpressions.Regex.Matches(rtfText, @"\{\\\*\\atrfstart ").Count;
        var annotations = System.Text.RegularExpressions.Regex.Matches(rtfText, @"\{\\\*\\annotation").Count;
        // A reply has a range of its own, its comment's, and \atnparent: Word will not open a file whose replies share one.
        Check("rtf: comments as \\atrfstart and \\atrfend around their text, then an \\annotation each; a reply its own range and \\atnparent",
              starts == 4 && annotations == 4 && rtfText.Contains(@"{\*\atnref 2}{\*\atndate 1206559621}{\*\atnparent -1}"),
              $"{starts} starts, {annotations} annotations");
        // Groups, not escaped braces: a name or comment may have those.
        var depth = 0;
        var lowest = 0;
        for (var k = 0; k < rtfText.Length; k++)
        {
            if (rtfText[k] == '\\') { k++; continue; }
            if (rtfText[k] == '{') depth++;
            else if (rtfText[k] == '}') lowest = Math.Min(lowest, --depth);
        }
        Check("rtf: its groups balance, and the escaped braces in a name and a comment are text", depth == 0 && lowest == 0 &&
              rtfText.Contains(@"\'7beditor\'7d") && rtfText.Contains(@"\{braces\}"), $"{depth} groups left open");
        // Word reads \revised0 and \deleted0 as on (they are flags), and splits a \revtbl name at \{.
        Check("rtf: no \\revised0 or \\deleted0, a change ends with its group; names in \\revtbl hex-escaped",
              !rtfText.Contains(@"\revised0") && !rtfText.Contains(@"\deleted0") &&
rtfText.Contains(@"{Zo\'eb O'Brien \'7beditor\'7d;}") && rtfText.Contains(@"{\revised\revauth"));
        var fromRtf = Signature(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
        Check("rtf: read back, every change and comment where it was, by whom and when", fromRtf == expected,
              fromRtf == expected ? "" : $"\n          was {expected}\n          now {fromRtf}");

        // ---- LaTeX and PDF: the final text ----
        var final = Revisions.Resolved(document);
        var tex = Path.Combine(directory, "review.tex");
        LatexWriter.Export(document, tex, "review");
        var texText = File.ReadAllText(tex);
        Check("latex: the final text, no deleted words, no comments", texText.Contains("Now: The garden grew 42 kinds.") && !texText.Contains("40") &&
              !texText.Contains("of rose") && !texText.Contains("Overlapping"));
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        var fromTex = SharpWriter.Import.LatexImporter.Load(tex);
        string Words(TextDocument t) => string.Join(" ", t.GetText().Split(new[] { ' ', '\n', '\t', Run.ObjectReplacement }, StringSplitOptions.RemoveEmptyEntries));
        Check("latex: read back, the final text", Words(fromTex).Contains(Words(new TextDocument(final.Paragraphs.Where(p => !p.Format.InTable)))),
              $"{Words(fromTex)}");

        var pdf = Path.Combine(directory, "review.pdf");
        ExportHelper.ExportToPdf(document, pdf, "review");
        Check("pdf: written", new FileInfo(pdf).Length > 1000);
        Check("the final text joins the paragraph whose mark was deleted, and keeps the one inserted",
              final.Paragraphs.Count == document.Paragraphs.Count - 1 && final.Paragraphs[0].Text == "Now: The garden grew 42 kinds." &&
              final.Paragraphs[1].Text == "Second" && final.Paragraphs[2].Text == " paragraph, with a comment on it.Third, which is joined to the second.",
              string.Join(" | ", final.Paragraphs.Take(3).Select(p => p.Text)));

        // ---- .swdoc ----
        var native = Signature(DocumentFile.Deserialize(DocumentFile.Serialize(document)));
        Check(".swdoc: read back the same", native == expected, native == expected ? "" : $"\n          now {native}");

        Check("exporting leaves the document as it was", Signature(document) == expected);
        return _failures;
    }
}
