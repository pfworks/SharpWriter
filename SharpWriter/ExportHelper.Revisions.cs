using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;
using W15 = DocumentFormat.OpenXml.Office2013.Word;

namespace SharpWriter;

// Tracked changes and comments in files (16.4).
//
// DOCX and RTF carry both natively, as Word writes them:
// - DOCX: w:ins and w:del around changed runs, with w:delText for deleted
//   text; a changed paragraph mark in its w:pPr/w:rPr; comment ranges and
//   references in the text, the words in comments.xml, and replies and
//   resolved comments in commentsExtended.xml; w:trackRevisions in the
//   settings.
// - RTF: \revised and \deleted with their author (\revtbl) and time; the
//   comments as \atrfstart, \atrfend and \annotation, with #Writer's
//   {\*\swcomment} saying which reply to which and which are resolved;
//   \revisions.
// PDF and LaTeX are given the final text: every change accepted, no comments.
public static partial class ExportHelper
{
    /// <summary>The changes and comments a DOCX being written is carrying: ids given out, and the comments whose text is open.</summary>
    private sealed class DocxReview
    {
        private int _nextRevision = 1000;
        private readonly Dictionary<int, List<int>> _replies;
        private readonly HashSet<int> _known;
        public readonly List<int> Open = new();

        public DocxReview(TextDocument document)
        {
            _known = document.Comments.Where(c => c.ParentId == null).Select(c => c.Id).ToHashSet();
            _replies = document.Comments.Where(c => c.ParentId != null).GroupBy(c => c.ParentId!.Value)
                .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Date).ThenBy(c => c.Id).Select(c => c.Id).ToList());
        }

        public bool IsComment(int id) => _known.Contains(id);

        /// <summary>A comment's text begins: its range starts, and its replies' with it.</summary>
        public IEnumerable<OpenXmlElement> Begin(int id)
        {
            Open.Add(id);
            foreach (var each in WithReplies(id)) yield return new W.CommentRangeStart { Id = Id(each) };
        }

        /// <summary>A comment's text ends: its range ends, and a reference to it follows, as Word puts one.</summary>
        public IEnumerable<OpenXmlElement> End(int id)
        {
            Open.Remove(id);
            foreach (var each in WithReplies(id))
            {
                yield return new W.CommentRangeEnd { Id = Id(each) };
                yield return new W.Run(new W.CommentReference { Id = Id(each) });
            }
        }

        private IEnumerable<int> WithReplies(int id) =>
            new[] { id }.Concat(_replies.TryGetValue(id, out var replies) ? replies : Enumerable.Empty<int>());

        public OpenXmlCompositeElement Wrapper(Revision revision)
        {
            var id = (_nextRevision++).ToString(CultureInfo.InvariantCulture);
            return revision.Kind == RevisionKind.Insert
                ? new W.InsertedRun { Id = id, Author = revision.Author, Date = Unzoned(revision.Date) }
                : new W.DeletedRun { Id = id, Author = revision.Author, Date = Unzoned(revision.Date) };
        }

        public OpenXmlElement MarkRevision(Revision revision)
        {
            var id = (_nextRevision++).ToString(CultureInfo.InvariantCulture);
            return revision.Kind == RevisionKind.Insert
                ? new W.Inserted { Id = id, Author = revision.Author, Date = Unzoned(revision.Date) }
                : new W.Deleted { Id = id, Author = revision.Author, Date = Unzoned(revision.Date) };
        }
    }

    private static DocxReview? _docxReview;

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>A time as Word writes one: the clock's reading, with no zone.</summary>
    private static DateTime Unzoned(DateTime date) => DateTime.SpecifyKind(date, DateTimeKind.Unspecified);

    /// <summary>
    /// After a run's elements have been added to a paragraph, from
    /// <paramref name="from"/> on: comments whose text ends before it are
    /// closed, those that begin with it opened, and a changed run is wrapped
    /// in w:ins or w:del — deleted text as w:delText.
    /// </summary>
    private static void DocxReviewRun(W.Paragraph p, int from, CharacterFormat format)
    {
        if (_docxReview is not { } review) return;
        var elements = p.ChildElements.Skip(from).ToList();

        var ids = Revisions.CommentIds(format).Where(review.IsComment).ToList();
        var markers = new List<OpenXmlElement>();
        foreach (var open in review.Open.Where(o => !ids.Contains(o)).ToList()) markers.AddRange(review.End(open));
        foreach (var id in ids.Where(i => !review.Open.Contains(i))) markers.AddRange(review.Begin(id));

        OpenXmlElement? first = elements.FirstOrDefault();
        if (format.Revision is { } revision && elements.Count > 0)
        {
            var wrapper = review.Wrapper(revision);
            elements[0].InsertBeforeSelf(wrapper);
            foreach (var element in elements)
            {
                element.Remove();
                if (revision.Kind == RevisionKind.Delete) Deleted(element);
                wrapper.Append(element);
            }
            first = wrapper;
        }

        foreach (var marker in markers)
        {
            if (first != null) first.InsertBeforeSelf(marker);
            else p.Append(marker);
        }
    }

    /// <summary>Deleted text is w:delText, and a deleted field's code w:delInstrText.</summary>
    private static void Deleted(OpenXmlElement element)
    {
        foreach (var text in element.Descendants<W.Text>().ToList())
            text.InsertBeforeSelf(new W.DeletedText(text.Text) { Space = SpaceProcessingModeValues.Preserve }).Parent!.RemoveChild(text);
        foreach (var code in element.Descendants<W.FieldCode>().ToList())
            code.InsertBeforeSelf(new W.DeletedFieldCode(code.Text) { Space = SpaceProcessingModeValues.Preserve }).Parent!.RemoveChild(code);
    }

    /// <summary>A changed paragraph mark: w:ins or w:del in the paragraph's own w:rPr, the last of its properties.</summary>
    private static void DocxReviewMark(W.ParagraphProperties properties, ParagraphFormat format)
    {
        if (_docxReview is not { } review || format.MarkRevision is not { } revision) return;
        properties.Append(new W.ParagraphMarkRunProperties(review.MarkRevision(revision)));
    }

    /// <summary>Comments still open at the end close in the last paragraph.</summary>
    private static void DocxCloseComments(W.Body body)
    {
        if (_docxReview is not { Open.Count: > 0 } review) return;
        var last = body.Elements<W.Paragraph>().LastOrDefault();
        if (last == null)
        {
            last = new W.Paragraph();
            if (body.GetFirstChild<W.SectionProperties>() is { } section) section.InsertBeforeSelf(last);
            else body.Append(last);
        }
        foreach (var open in review.Open.ToList())
            foreach (var marker in review.End(open)) last.Append(marker);
    }

    /// <summary>comments.xml, each comment's words a paragraph a line; and commentsExtended.xml, saying which reply to which and which are resolved.</summary>
    private static void AddDocxComments(MainDocumentPart main, TextDocument document)
    {
        if (document.Comments.Count == 0) return;

        // Each comment's last paragraph has an id, which commentsExtended.xml names it by.
        static string ParagraphId(int comment, int line) => (0x10000000 + comment * 64 + Math.Min(line, 63)).ToString("X8", CultureInfo.InvariantCulture);
        var lastParagraph = new Dictionary<int, string>();

        // Paragraph ids are Word 2010's (w14), which readers that do not know them are told to ignore, as Word tells them.
        var comments = new W.Comments();
        comments.AddNamespaceDeclaration("mc", "http://schemas.openxmlformats.org/markup-compatibility/2006");
        comments.AddNamespaceDeclaration("w14", "http://schemas.microsoft.com/office/word/2010/wordml");
        comments.MCAttributes = new MarkupCompatibilityAttributes { Ignorable = "w14" };
        foreach (var comment in document.Comments)
        {
            var lines = comment.Text.Replace("\r\n", "\n").Split('\n');
            var element = new W.Comment { Id = Id(comment.Id), Author = comment.Author, Initials = Initials(comment.Author) };
            if (comment.Date != default) element.Date = Unzoned(comment.Date);
            for (var k = 0; k < lines.Length; k++)
            {
                var paragraph = new W.Paragraph { ParagraphId = ParagraphId(comment.Id, k) };
                if (k == 0) paragraph.Append(new W.Run(new W.AnnotationReferenceMark()));
                if (lines[k].Length > 0) paragraph.Append(new W.Run(new W.Text(lines[k]) { Space = SpaceProcessingModeValues.Preserve }));
                element.Append(paragraph);
            }
            lastParagraph[comment.Id] = ParagraphId(comment.Id, lines.Length - 1);
            comments.Append(element);
        }
        main.AddNewPart<WordprocessingCommentsPart>().Comments = comments;

        var extended = new W15.CommentsEx();
        foreach (var comment in document.Comments)
        {
            var entry = new W15.CommentEx { ParaId = lastParagraph[comment.Id], Done = comment.Done };
            if (comment.ParentId is { } parent && lastParagraph.TryGetValue(parent, out var parentParagraph)) entry.ParaIdParent = parentParagraph;
            extended.Append(entry);
        }
        main.AddNewPart<WordprocessingCommentsExPart>().CommentsEx = extended;
    }

    /// <summary>A name's initials, as Word shows on a comment: "Rory Toma" is RT.</summary>
    private static string Initials(string name)
    {
        var initials = string.Concat(name.Split(' ', '.', '_', '-')
            .Select(w => w.FirstOrDefault(char.IsLetterOrDigit)).Where(c => c != default).Select(char.ToUpperInvariant));
        return initials.Length == 0 ? "?" : initials;
    }

    // ========================================
    // RTF
    // ========================================

    /// <summary>The authors of a document's changes, for \revtbl: entry 0 is Word's "Unknown".</summary>
    private static List<string> RtfAuthors(TextDocument document)
    {
        var authors = new List<string> { "Unknown" };
        foreach (var change in Revisions.Changes(document))
            if (!authors.Contains(change.Revision.Author)) authors.Add(change.Revision.Author);
        return authors;
    }

    /// <summary>{\*\revtbl ...}, when there are changes.</summary>
    private static void AppendRtfRevisionTable(StringBuilder sb, List<string> authors)
    {
        if (authors.Count <= 1) return;
        sb.Append(@"{\*\revtbl ");
        foreach (var author in authors) sb.Append('{').Append(EscapeRtfName(author)).Append(";}");
        sb.Append('}');
    }

    /// <summary>
    /// A name for \revtbl or a comment's author. Word reads these more simply
    /// than text: an escaped brace splits a \revtbl entry, and the space after
    /// a \u's fallback is lost. Hex bytes it reads as they are, so braces,
    /// backslashes, semicolons and Latin-1 go as \'xx (cp1252 is Latin-1 from
    /// A0 up); only what is beyond goes as \u.
    /// </summary>
    private static string EscapeRtfName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (ch is '\\' or '{' or '}' or ';' || ch is >= '\u00A0' and <= '\u00FF') sb.Append($@"\'{(int)ch:x2}");
            else if (ch > 127) sb.Append($@"\u{(int)ch}\'3f");
            else if (ch < ' ') sb.Append(' ');
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>A run's change as RTF character properties, after its \plain; the run is in a group of its own.</summary>
    private static string RtfRevision(Revision? revision, List<string> authors)
    {
        if (revision == null) return "";
        var author = Math.Max(0, authors.IndexOf(revision.Author));
        var time = Revisions.ToDttm(revision.Date);
        return revision.Kind == RevisionKind.Insert
            ? $@"\revised\revauth{author}\revdttm{time}"
            : $@"\deleted\revauthdel{author}\revdttmdel{time}";
    }

    /// <summary>
    /// A paragraph's mark: a changed one in a group of its own with its change,
    /// as Word writes it, so the change ends with the group. \revised and
    /// \deleted are flags, not toggles: Word reads \revised0 as on, so a change
    /// can only be ended by a group closing (changed runs have groups too).
    /// </summary>
    private static string RtfPar(SharpWriter.Model.Paragraph paragraph, string mark) =>
        paragraph.Format.MarkRevision is { } revision ? "{" + RtfRevision(revision, _rtfAuthors) + mark + "}" : mark;

    /// <summary>The comments an RTF being written has open, and what each opens and closes as.</summary>
    private sealed class RtfReview
    {
        private readonly TextDocument _document;
        public readonly List<int> Open = new();
        public RtfReview(TextDocument document) => _document = document;

        public bool IsComment(int id) => _document.Comments.Any(c => c.Id == id && c.ParentId == null);

        private List<Comment> Replies(int id) =>
            _document.Comments.Where(c => c.ParentId == id).OrderBy(c => c.Date).ThenBy(c => c.Id).ToList();

        /// <summary>
        /// The comment marks a run needs before it: ends of comments it is not
        /// in, starts of those it begins. A reply has a range of its own, the
        /// same as its comment's: Word will not open a file whose replies share
        /// their comment's.
        /// </summary>
        public string Before(CharacterFormat format)
        {
            var ids = Revisions.CommentIds(format).Where(IsComment).ToList();
            var sb = new StringBuilder();
            foreach (var open in Open.Where(o => !ids.Contains(o)).ToList()) End(sb, open);
            foreach (var id in ids.Where(i => !Open.Contains(i)))
            {
                Open.Add(id);
                sb.Append(@"{\*\atrfstart ").Append(id).Append('}');
                foreach (var reply in Replies(id)) sb.Append(@"{\*\atrfstart ").Append(reply.Id).Append('}');
            }
            return sb.ToString();
        }

        public string CloseAll()
        {
            var sb = new StringBuilder();
            foreach (var open in Open.ToList()) End(sb, open);
            return sb.ToString();
        }

        /// <summary>
        /// A comment's text ends: its range and annotation, then each reply's,
        /// as Word writes them. A reply's \atnparent counts back through the
        /// annotations to its comment's: -1 the one just before.
        /// </summary>
        private void End(StringBuilder sb, int id)
        {
            Open.Remove(id);
            var thread = _document.Comments.Where(c => c.Id == id).Concat(Replies(id)).ToList();
            for (var k = 0; k < thread.Count; k++)
            {
                var comment = thread[k];
                sb.Append(@"{\*\atrfend ").Append(comment.Id).Append('}');
                sb.Append(@"{\*\atnid ").Append(EscapeRtfName(Initials(comment.Author))).Append('}');
                sb.Append(@"{\*\atnauthor ").Append(EscapeRtfName(comment.Author)).Append('}');
                // Plain, so the reference takes no change or style from the run before it.
                sb.Append(@"\plain\chatn{\*\annotation{\*\atnref ").Append(comment.Id).Append('}');
                if (comment.Date != default) sb.Append(@"{\*\atndate ").Append(Revisions.ToDttm(comment.Date)).Append('}');
                if (k > 0) sb.Append(@"{\*\atnparent -").Append(k).Append('}');
                sb.Append(@"{\*\swcomment ").Append(comment.Id).Append(' ').Append(comment.ParentId ?? 0).Append(' ').Append(comment.Done ? 1 : 0).Append('}');
                sb.Append(@"\pard\plain\chatn ");
                sb.Append(string.Join(@"\par ", comment.Text.Replace("\r\n", "\n").Split('\n').Select(EscapeRtf)));
                sb.Append('}');
            }
        }
    }

    private static RtfReview? _rtfReview;
    private static List<string> _rtfAuthors = new() { "Unknown" };

    /// <summary>A run's changes and comment marks, written as part of its properties: the marks before \plain, the change after it.</summary>
    private static string RtfReviewBefore(CharacterFormat format) => _rtfReview?.Before(format) ?? "";
}
