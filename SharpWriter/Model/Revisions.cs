using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SharpWriter.Model;

public enum RevisionKind { Insert, Delete }

/// <summary>A tracked change: what it did, who did it, and when.</summary>
public sealed record Revision(RevisionKind Kind, string Author, DateTime Date)
{
    /// <summary>The time a change is stamped with: to the minute, so a run of typing stays one change.</summary>
    public static DateTime Now() { var now = DateTime.Now; return new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Local); }
}

/// <summary>How tracked changes are shown: with their markup, as if all were accepted, or as if none were.</summary>
public enum MarkupView { All, Final, Original }

/// <summary>A comment on the text carrying its id, or a reply to another (<see cref="ParentId"/>).</summary>
public sealed record Comment
{
    public int Id { get; init; }
    public string Author { get; init; } = "";
    public DateTime Date { get; init; }
    public string Text { get; init; } = "";

    /// <summary>The comment this replies to; null for a comment on the text.</summary>
    public int? ParentId { get; init; }

    /// <summary>Marked resolved: kept, but shown greyed.</summary>
    public bool Done { get; init; }
}

/// <summary>One tracked change as it stands in the document: where, and what. A paragraph mark's change is the mark's one character.</summary>
public sealed record RevisionSpan(int Start, int Length, Revision Revision, bool IsParagraphMark);

/// <summary>
/// Tracked changes and comments (16.1), UI-free. Every operation returns new
/// paragraphs to replace a span with — one undoable edit — and never touches
/// the document itself. Deleted text stays in the document until its deletion
/// is accepted, so offsets keep indexing the text: a deletion is a format, not
/// a hole.
/// </summary>
public static class Revisions
{
    // ========================================
    // FINDING THEM
    // ========================================

    /// <summary>Every tracked change in order, neighbouring runs of one revision as one, each paragraph mark's change on its own.</summary>
    public static IReadOnlyList<RevisionSpan> Changes(TextDocument document)
    {
        var spans = new List<RevisionSpan>();
        var offset = 0;
        foreach (var paragraph in document.Paragraphs)
        {
            foreach (var run in paragraph.Runs)
            {
                if (run.Format.Revision is { } revision)
                {
                    if (spans.Count > 0 && spans[^1] is { IsParagraphMark: false } last && last.Revision == revision && last.Start + last.Length == offset)
                        spans[^1] = last with { Length = last.Length + run.Length };
                    else spans.Add(new RevisionSpan(offset, run.Length, revision, false));
                }
                offset += run.Length;
            }
            if (paragraph.Format.MarkRevision is { } mark && offset < document.Length) spans.Add(new RevisionSpan(offset, 1, mark, true));
            offset += 1;
        }
        return spans;
    }

    public static bool HasChanges(TextDocument document) => Changes(document).Count > 0;

    /// <summary>The authors of the document's changes and comments, in the order they first appear: each gets a colour by place.</summary>
    public static IReadOnlyList<string> Authors(TextDocument document) =>
        Changes(document).Select(c => c.Revision.Author).Concat(document.Comments.Select(c => c.Author)).Distinct().ToList();

    // ========================================
    // THE REWRITE THEY ALL SHARE
    // ========================================

    /// <summary>What becomes of a paragraph mark in a range: kept as it is, given a new revision (or none), or removed, joining the next paragraph.</summary>
    private readonly record struct MarkAction(bool Remove, Revision? Revision, bool Change);

    private static readonly MarkAction Keep = new(false, null, false);

    /// <summary>
    /// The paragraphs a range touches, rewritten: each run inside the range
    /// passed to <paramref name="run"/> (null drops it), each paragraph mark
    /// inside passed to <paramref name="mark"/>. A removed mark joins its
    /// paragraph to the next — never across table cells, where it is kept.
    /// Returns where the touched paragraphs start, how long they were, and
    /// what replaces them (authoritative).
    /// </summary>
    private static (int SpanStart, int SpanLength, List<Paragraph> Paragraphs) Rewrite(
        IReadOnlyList<Paragraph> paragraphs, int start, int length, Func<Run, Run?> run, Func<Paragraph, MarkAction> mark)
    {
        var document = new TextDocument(paragraphs);
        start = Math.Clamp(start, 0, document.Length);
        length = Math.Clamp(length, 0, document.Length - start);
        var end = start + length;
        var (first, _) = document.Locate(start);
        var (last, _) = document.Locate(end);
        // A range ending just after a paragraph's mark takes in the mark: the next paragraph joins in.
        var spanStart = document.StartOfParagraph(first);

        var result = new List<Paragraph>();
        var joinNext = false;
        for (var i = first; i <= last; i++)
        {
            var paragraph = paragraphs[i];
            var paragraphStart = document.StartOfParagraph(i);
            var (from, to) = (Math.Max(start, paragraphStart) - paragraphStart, Math.Min(end, paragraphStart + paragraph.Length) - paragraphStart);

            var runs = new List<Run>();
            var at = 0;
            foreach (var r in paragraph.Runs)
            {
                var (rs, re) = (at, at + r.Length);
                at = re;
                if (re <= from || rs >= to || to <= from) { runs.Add(r); continue; }
                if (r.IsObject)
                {
                    if (run(r) is { } kept) runs.Add(kept);
                    continue;
                }
                var (a, b) = (Math.Max(rs, from), Math.Min(re, to));
                if (a > rs) runs.Add(r.Slice(0, a - rs));
                if (run(r.Slice(a - rs, b - a)) is { } inside) runs.Add(inside);
                if (re > b) runs.Add(r.Slice(b - rs, re - b));
            }
            var format = paragraph.Format;

            // The mark, when the range takes it in.
            var markOffset = paragraphStart + paragraph.Length;
            var action = markOffset >= start && markOffset < end && i < paragraphs.Count - 1 ? mark(paragraph) : Keep;
            if (action.Remove && !CanJoin(paragraph, paragraphs[i + 1])) action = Keep;
            if (action.Change && !action.Remove) format = format with { MarkRevision = action.Revision };

            var rebuilt = new Paragraph(runs.Where(r => r.Length > 0).ToList(), format);
            if (joinNext && result.Count > 0)
            {
                // This paragraph's text joins the one before; the mark and what belongs to it are this one's.
                var before = result[^1];
                result[^1] = new Paragraph(before.Runs.Concat(rebuilt.Runs).ToList(),
                    before.Format with { SectionEnd = format.SectionEnd, MarkRevision = format.MarkRevision });
            }
            else result.Add(rebuilt);
            joinNext = action.Remove;

            // A removed mark at the span's end brings the next paragraph into the span.
            if (joinNext && i == last && last + 1 < paragraphs.Count) last++;
        }
        var spanEnd = document.StartOfParagraph(last) + paragraphs[last].Length;
        return (spanStart, spanEnd - spanStart, result);
    }

    /// <summary>Whether a paragraph can join the next: both in the same cell of the same tables, or both outside any.</summary>
    private static bool CanJoin(Paragraph a, Paragraph b) =>
        a.Format.TableLevels().SequenceEqual(b.Format.TableLevels());

    private static Run WithRevision(Run run, Revision? revision) => run.WithFormat(run.Format with { Revision = revision });

    // ========================================
    // ACCEPTING AND REJECTING
    // ========================================

    /// <summary>
    /// Accepts the changes in a range: insertions become plain text, deleted
    /// text goes, an inserted mark stays, a deleted mark joins its paragraph to
    /// the next. Returns the span to replace and what replaces it.
    /// </summary>
    public static (int SpanStart, int SpanLength, DocumentFragment Replacement) Accept(TextDocument document, int start, int length)
    {
        var (spanStart, spanLength, paragraphs) = Rewrite(document.Paragraphs, start, length,
            run => run.Format.Revision?.Kind switch { RevisionKind.Delete => null, RevisionKind.Insert => WithRevision(run, null), _ => run },
            p => p.Format.MarkRevision?.Kind switch
            {
                RevisionKind.Delete => new MarkAction(true, null, true),
                RevisionKind.Insert => new MarkAction(false, null, true),
                _ => Keep,
            });
        return (spanStart, spanLength, new DocumentFragment(paragraphs).AsAuthoritative());
    }

    /// <summary>Rejects the changes in a range: inserted text goes, deleted text stays as plain text; an inserted mark joins its paragraph to the next.</summary>
    public static (int SpanStart, int SpanLength, DocumentFragment Replacement) Reject(TextDocument document, int start, int length)
    {
        var (spanStart, spanLength, paragraphs) = Rewrite(document.Paragraphs, start, length,
            run => run.Format.Revision?.Kind switch { RevisionKind.Insert => null, RevisionKind.Delete => WithRevision(run, null), _ => run },
            p => p.Format.MarkRevision?.Kind switch
            {
                RevisionKind.Insert => new MarkAction(true, null, true),
                RevisionKind.Delete => new MarkAction(false, null, true),
                _ => Keep,
            });
        return (spanStart, spanLength, new DocumentFragment(paragraphs).AsAuthoritative());
    }

    /// <summary>The document as if every change were accepted (or, with <paramref name="reject"/>, rejected), comments and all left out: what PDF and LaTeX are given.</summary>
    public static TextDocument Resolved(TextDocument document, bool reject = false, bool keepComments = false)
    {
        if (!HasChanges(document) && (keepComments || document.Comments.Count == 0)) return document;
        var (_, _, replacement) = reject ? Reject(document, 0, document.Length) : Accept(document, 0, document.Length);
        var paragraphs = replacement.Paragraphs.Select(p => new Paragraph(
            p.Runs.Select(r => r.WithFormat(r.Format with { Comments = keepComments ? r.Format.Comments : null, Revision = null })).ToList(), p.Format with { MarkRevision = null })).ToList();
        var resolved = new TextDocument(paragraphs)
        {
            Styles = document.Styles, FinalSection = document.FinalSection, Adventure = document.Adventure, Properties = document.Properties,
            MailMerge = document.MailMerge, Hyphenation = document.Hyphenation, Sources = document.Sources, CitationStyle = document.CitationStyle,
        };
        if (keepComments) resolved.Comments = document.Comments;
        return resolved;
    }

    // ========================================
    // TRACKED EDITING
    // ========================================

    /// <summary>
    /// A replacement made while changes are tracked: the text in the range is
    /// marked deleted — except what <paramref name="author"/> inserted, which
    /// simply goes, as in Word — and the new text goes in after it, marked
    /// inserted, its paragraph breaks too. Returns the span to replace, what
    /// replaces it, and where the caret goes: after the new text.
    /// </summary>
    public static (int SpanStart, int SpanLength, DocumentFragment Replacement, int Caret) TrackedReplace(
        TextDocument document, int start, int length, DocumentFragment fragment, string author, DateTime date)
    {
        var deleted = new Revision(RevisionKind.Delete, author, date);
        var inserted = new Revision(RevisionKind.Insert, author, date);
        bool Mine(Revision? r) => r is { Kind: RevisionKind.Insert } && r.Author == author;

        // First the new text, after the range, into a copy of the paragraphs it touches.
        var (first, _) = document.Locate(start);
        var (last, _) = document.Locate(start + length);
        var spanStart = document.StartOfParagraph(first);
        var copy = new TextDocument(document.Paragraphs.Skip(first).Take(last - first + 1).ToList());
        var at = start + length - spanStart;
        var (insertAt, _) = copy.Locate(at);
        var keptMark = copy.Paragraphs[insertAt].Format.MarkRevision;
        var newText = Marked(fragment, inserted);
        copy.Replace(at, 0, newText);

        // The paragraph marks the new text brought, marked inserted. The
        // paragraph it split ends, as before, on its own mark, and that keeps
        // whatever change it had.
        if (newText.Paragraphs.Count > 1)
        {
            var tail = insertAt + newText.Paragraphs.Count - 1;
            var marked = copy.Paragraphs.Select((p, i) =>
                i >= insertAt && i < tail ? p.WithFormat(p.Format with { MarkRevision = inserted }) :
                i == tail ? p.WithFormat(p.Format with { MarkRevision = keptMark }) : p).ToList();
            copy = new TextDocument(marked);
        }

        // Then the range itself, marked deleted, in the copy.
        var (rewriteStart, rewriteLength, rewritten) = Rewrite(copy.Paragraphs, start - spanStart, length,
            run => Mine(run.Format.Revision) ? null : run.Format.Revision is { Kind: RevisionKind.Delete } ? run : WithRevision(run, deleted),
            p => Mine(p.Format.MarkRevision) ? new MarkAction(true, null, true)
               : p.Format.MarkRevision is { Kind: RevisionKind.Delete } ? Keep
               : new MarkAction(false, deleted, true));
        // The rewrite stands for the copy's paragraphs it spanned; the rest of the copy is as it was.
        var (rangeFirst, _) = copy.Locate(rewriteStart);
        var (rangeLast, _) = copy.Locate(rewriteStart + rewriteLength);
        var paragraphs = copy.Paragraphs.Take(rangeFirst).Concat(rewritten).Concat(copy.Paragraphs.Skip(rangeLast + 1)).ToList();

        // Where the new text ends: what of the range survived, and the new text.
        var survived = new TextDocument(paragraphs);
        var removed = copy.Length - survived.Length;
        var caret = spanStart + at + newText.Length - removed;

        var originalSpan = document.StartOfParagraph(last) + document.Paragraphs[last].Length - spanStart;
        return (spanStart, originalSpan, new DocumentFragment(paragraphs).AsAuthoritative(), caret);
    }

    /// <summary>A fragment's text marked as one change: every run, and every paragraph mark it brings.</summary>
    public static DocumentFragment Marked(DocumentFragment fragment, Revision revision) => new(fragment.Paragraphs.Select(p =>
        new Paragraph(p.Runs.Select(r => WithRevision(r, revision)).ToList(), p.Format)).ToList())
    { FormatIsAuthoritative = fragment.FormatIsAuthoritative };

    // ========================================
    // COMMENTS
    // ========================================

    /// <summary>The ids in a format's <see cref="CharacterFormat.Comments"/>.</summary>
    public static IReadOnlyList<int> CommentIds(CharacterFormat format) =>
        format.Comments is { Length: > 0 } ids
            ? ids.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToList()
            : Array.Empty<int>();

    /// <summary>Ids as <see cref="CharacterFormat.Comments"/> holds them: in order, once each; null for none.</summary>
    public static string? Joined(IEnumerable<int> ids)
    {
        var list = ids.Distinct().OrderBy(i => i).ToList();
        return list.Count == 0 ? null : string.Join(" ", list.Select(i => i.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Word's packed time (DTTM), as RTF's \revdttm and \atndate take it:
    /// minute, hour, day, month, years since 1900 and weekday, in bits from
    /// the lowest. Zero for no time.
    /// </summary>
    public static long ToDttm(DateTime date) =>
        date == default ? 0 :
        (long)date.Minute | ((long)date.Hour << 6) | ((long)date.Day << 11) | ((long)date.Month << 16) |
        ((long)(date.Year - 1900) << 20) | ((long)date.DayOfWeek << 29);

    public static DateTime FromDttm(long packed)
    {
        if (packed <= 0) return default;
        var minute = (int)(packed & 63);
        var hour = (int)((packed >> 6) & 31);
        var day = (int)((packed >> 11) & 31);
        var month = Math.Clamp((int)((packed >> 16) & 15), 1, 12);
        var year = (int)((packed >> 20) & 511) + 1900;
        return new DateTime(year, month, Math.Clamp(day, 1, DateTime.DaysInMonth(year, month)), Math.Min(hour, 23), Math.Min(minute, 59), 0);
    }

    /// <summary>Paragraphs with some comment ids taken off their text: replies', which a file gave ranges of their own.</summary>
    public static IReadOnlyList<Paragraph> WithoutCommentIds(IReadOnlyList<Paragraph> paragraphs, ICollection<int> ids)
    {
        if (ids.Count == 0) return paragraphs;
        return paragraphs.Select(p => p.Runs.Any(r => r.Format.Comments != null)
            ? new Paragraph(p.Runs.Select(r => r.Format.Comments == null ? r
                : r.WithFormat(r.Format with { Comments = Joined(CommentIds(r.Format).Where(i => !ids.Contains(i))) })).ToList(), p.Format)
            : p).ToList();
    }

    /// <summary>Where a comment's text is: its first character to its last; null when no text carries it.</summary>
    public static (int Start, int Length)? RangeOf(TextDocument document, int id)
    {
        int? first = null, last = null;
        var offset = 0;
        foreach (var paragraph in document.Paragraphs)
        {
            foreach (var run in paragraph.Runs)
            {
                if (CommentIds(run.Format).Contains(id)) { first ??= offset; last = offset + run.Length; }
                offset += run.Length;
            }
            offset += 1;
        }
        return first is { } a && last is { } b ? (a, b - a) : null;
    }

    /// <summary>The next comment id: one more than any in use.</summary>
    public static int NextCommentId(TextDocument document) => document.Comments.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;

    /// <summary>A comment on a range: its id added to the text there, and the comment to the document's. Returns the span, its replacement, and the comments.</summary>
    public static (int SpanStart, int SpanLength, DocumentFragment Replacement, IReadOnlyList<Comment> Comments) AddComment(
        TextDocument document, int start, int length, Comment comment)
    {
        var (spanStart, spanLength, paragraphs) = Rewrite(document.Paragraphs, start, Math.Max(1, length),
            run => run.WithFormat(run.Format with { Comments = Joined(CommentIds(run.Format).Append(comment.Id)) }), _ => Keep);
        return (spanStart, spanLength, new DocumentFragment(paragraphs).AsAuthoritative(), document.Comments.Append(comment).ToList());
    }

    /// <summary>A comment taken out, with its replies, and its id from the text. A reply is taken out alone.</summary>
    public static (int SpanStart, int SpanLength, DocumentFragment Replacement, IReadOnlyList<Comment> Comments) DeleteComment(TextDocument document, int id)
    {
        var comments = document.Comments.Where(c => c.Id != id && c.ParentId != id).ToList();
        if (RangeOf(document, id) is not { } range)
            return (0, 0, DocumentFragment.Empty, comments);
        var (spanStart, spanLength, paragraphs) = Rewrite(document.Paragraphs, range.Start, range.Length,
            run => run.WithFormat(run.Format with { Comments = Joined(CommentIds(run.Format).Where(i => i != id)) }), _ => Keep);
        return (spanStart, spanLength, new DocumentFragment(paragraphs).AsAuthoritative(), comments);
    }

    /// <summary>The comments on the text, in the order their text comes, each with its replies after it.</summary>
    public static IReadOnlyList<(Comment Comment, (int Start, int Length)? Range)> Thread(TextDocument document)
    {
        var roots = document.Comments.Where(c => c.ParentId == null)
            .Select(c => (Comment: c, Range: RangeOf(document, c.Id)))
            .OrderBy(x => x.Range?.Start ?? int.MaxValue).ThenBy(x => x.Comment.Id).ToList();
        var result = new List<(Comment, (int, int)?)>();
        foreach (var (comment, range) in roots)
        {
            result.Add((comment, range));
            foreach (var reply in document.Comments.Where(c => c.ParentId == comment.Id).OrderBy(c => c.Date).ThenBy(c => c.Id))
                result.Add((reply, range));
        }
        return result;
    }
}
