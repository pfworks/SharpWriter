using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>
/// One saved version of a document (Phase 38): its number, when and by whom
/// it was saved, the comment given with it, and the document as it was
/// (<see cref="DocumentFile.Snapshot"/>: gzipped JSON, its pictures by hash).
/// </summary>
public sealed record DocumentVersion(int Number, DateTime Saved, string Author, string Comment, string Snapshot)
{
    /// <summary>"Version 3, 4 Nov 2026 14:05, by A. Gardener: first draft".</summary>
    public string Describe() =>
        $"Version {Number}, {Saved.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)}" +
        (Author.Length > 0 ? $", by {Author}" : "") + (Comment.Length > 0 ? $": {Comment}" : "");
}

/// <summary>
/// A document's history (Phase 38): every save as .swdoc records a version,
/// which the file carries; a version can be looked at (read-only), compared
/// with the document now, restored, or deleted. UI-free.
/// </summary>
public static class DocumentHistory
{
    /// <summary>
    /// Records the document as it is now, as its newest version: unless it is
    /// the same as the newest already is and there is no comment to add, in
    /// which case nothing changes. Returns whether a version was added.
    /// </summary>
    public static bool Record(TextDocument document, string author, string comment, DateTime saved)
    {
        var pictures = document.HistoryPictures.ToDictionary(p => p.Key, p => p.Value);

        // Without when it was last saved and by whom: each save stamps those, so
        // with them every save would differ from the last, changed or not. A
        // version has its own time and author.
        var properties = document.Properties;
        document.Properties = properties with { Modified = null, LastModifiedBy = "" };
        string snapshot;
        try { snapshot = DocumentFile.Snapshot(document, pictures); }
        finally { document.Properties = properties; }
        var last = document.History.LastOrDefault();
        if (last != null && last.Snapshot == snapshot && comment.Trim().Length == 0) return false;

        var number = (last?.Number ?? 0) + 1;
        document.History = document.History.Append(new DocumentVersion(number, saved, author.Trim(), comment.Trim(), snapshot)).ToList();
        document.HistoryPictures = pictures;
        return true;
    }

    /// <summary>The document a version holds, read-only, saying which version it is.</summary>
    public static TextDocument Open(TextDocument document, DocumentVersion version, string documentName)
    {
        var old = DocumentFile.FromSnapshot(version.Snapshot, document.HistoryPictures);
        old.ReadOnlyReason = $"{version.Describe()}, of {documentName}";
        return old;
    }

    /// <summary>The history without some versions, and without the pictures no version left shows.</summary>
    public static void Delete(TextDocument document, IEnumerable<int> numbers)
    {
        var gone = numbers.ToHashSet();
        document.History = document.History.Where(v => !gone.Contains(v.Number)).ToList();
        var used = new HashSet<string>();
        foreach (var version in document.History)
            foreach (var hash in PicturesIn(DocumentFile.FromSnapshot(version.Snapshot, null)))
                used.Add(hash);
        document.HistoryPictures = document.HistoryPictures.Where(p => used.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
    }

    /// <summary>The hashes a snapshot's pictures are named by, read without their bytes.</summary>
    private static IEnumerable<string> PicturesIn(TextDocument snapshot) =>
        snapshot.Paragraphs.SelectMany(p => p.Runs.Concat(p.Runs.Where(r => r.Note != null).SelectMany(r => r.Note!.Paragraphs.SelectMany(n => n.Runs))))
            .Where(r => r.Image != null)
            .Select(r => r.Image!.Data)
            .Where(d => d.Length == 0 || d.StartsWith('#'))
            .Select(d => d.TrimStart('#'));

    // ========================================
    // COMPARING
    // ========================================

    /// <summary>
    /// How an old version became the document now, as tracked changes in the
    /// document now: what was taken out is struck through, what was put in is
    /// underlined, both by <paramref name="author"/>. Paragraphs are matched
    /// by their text; a paragraph changed is compared word by word. A
    /// change of formatting alone is not shown. Read-only.
    /// </summary>
    public static TextDocument Compare(TextDocument older, TextDocument newer, string author, DateTime when, string description)
    {
        var a = older.Paragraphs.Where(p => !p.Format.InTable).ToList();
        var b = newer.Paragraphs.ToList();
        var result = new List<Paragraph>();
        var inserted = new Revision(RevisionKind.Insert, author, when);
        var deleted = new Revision(RevisionKind.Delete, author, when);

        Paragraph Marked(Paragraph p, Revision revision) =>
            new(p.Runs.Select(r => r.WithFormat(r.Format with { Revision = revision })).ToList(), p.Format with { MarkRevision = revision });

        // Paragraphs in tables are kept as they are now: a table's shape is not compared.
        var bodyB = b.Select((p, i) => (p, i)).Where(x => !x.p.Format.InTable).Select(x => x.i).ToList();
        var matches = Lcs(a.Select(p => p.Text).ToList(), bodyB.Select(i => b[i].Text).ToList());

        int ai = 0, bi = 0;   // bi indexes bodyB
        var bAt = 0;          // the next paragraph of b to copy
        void CopyTo(int index)
        {
            while (bAt < index) result.Add(b[bAt++]);   // table paragraphs between, as they are
        }

        foreach (var (ma, mb) in matches.Append((a.Count, bodyB.Count)))
        {
            // The gap before the match: a's paragraphs taken out, b's put in; pairs compared word by word.
            var removed = a.GetRange(ai, ma - ai);
            var added = bodyB.GetRange(bi, mb - bi);
            for (var k = 0; k < Math.Max(removed.Count, added.Count); k++)
            {
                if (k < added.Count) CopyTo(added[k]);
                if (k < removed.Count && k < added.Count)
                {
                    result.Add(WordDiff(removed[k], b[added[k]], inserted, deleted));
                    bAt = added[k] + 1;
                }
                else if (k < removed.Count) result.Add(Marked(removed[k], deleted));
                else
                {
                    result.Add(Marked(b[added[k]], inserted));
                    bAt = added[k] + 1;
                }
            }
            if (ma < a.Count)
            {
                CopyTo(bodyB[mb]);
                result.Add(b[bodyB[mb]]);
                bAt = bodyB[mb] + 1;
            }
            ai = ma + 1;
            bi = mb + 1;
        }
        CopyTo(b.Count);

        var compared = new TextDocument(result)
        {
            Styles = newer.Styles, FinalSection = newer.FinalSection, Adventure = newer.Adventure, Comments = newer.Comments,
            Properties = newer.Properties, ReadOnlyReason = description,
        };
        return compared;
    }

    /// <summary>One paragraph changed into another, word by word: each word in the look it had in its own version.</summary>
    private static Paragraph WordDiff(Paragraph before, Paragraph after, Revision inserted, Revision deleted)
    {
        var oldTokens = Tokens(before.Text);
        var newTokens = Tokens(after.Text);
        var same = Lcs(oldTokens.Select(t => t.Text).ToList(), newTokens.Select(t => t.Text).ToList());
        var runs = new List<Run>();
        int oi = 0, ni = 0;
        void Add(Paragraph from, (string Text, int At) token, Revision? revision)
        {
            // An object (a picture, a note) is its own run and comes whole.
            if (RunAt(from, token.At) is { IsObject: true } obj) { runs.Add(revision == null ? obj : obj.WithFormat(obj.Format with { Revision = revision })); return; }
            var format = from.FormatAt(token.At);
            runs.Add(new Run(token.Text, revision == null ? format : format with { Revision = revision }));
        }
        foreach (var (mo, mn) in same.Append((oldTokens.Count, newTokens.Count)))
        {
            for (; oi < mo; oi++) Add(before, oldTokens[oi], deleted);
            for (; ni < mn; ni++) Add(after, newTokens[ni], inserted);
            if (mo < oldTokens.Count) Add(after, newTokens[mn], null);
            oi = mo + 1;
            ni = mn + 1;
        }
        return new Paragraph(runs, after.Format);
    }

    /// <summary>The run a paragraph's character is in.</summary>
    private static Run? RunAt(Paragraph paragraph, int offset)
    {
        var at = 0;
        foreach (var run in paragraph.Runs)
        {
            if (offset < at + run.Length) return run;
            at += run.Length;
        }
        return null;
    }

    /// <summary>A paragraph's words, spaces and marks, each with where it starts; an object character is a token of its own.</summary>
    private static List<(string Text, int At)> Tokens(string text) =>
        Regex.Matches(text, @"\w+|\s+|[^\w\s]").Select(m => (m.Value, m.Index)).ToList();

    /// <summary>The longest common subsequence's pairs of indices, in order.</summary>
    private static List<(int A, int B)> Lcs(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        // Equal ends are matched first, so a long document with a change in the middle costs only the middle.
        var pairs = new List<(int, int)>();
        int start = 0, endA = a.Count, endB = b.Count;
        while (start < endA && start < endB && a[start] == b[start]) { pairs.Add((start, start)); start++; }
        var tail = new List<(int, int)>();
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; tail.Add((endA, endB)); }

        var (n, m) = (endA - start, endB - start);
        if (n > 0 && m > 0 && (long)n * m <= 25_000_000)
        {
            var lengths = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    lengths[i, j] = a[start + i] == b[start + j] ? lengths[i + 1, j + 1] + 1 : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            for (int i = 0, j = 0; i < n && j < m;)
            {
                if (a[start + i] == b[start + j]) { pairs.Add((start + i, start + j)); i++; j++; }
                else if (lengths[i + 1, j] >= lengths[i, j + 1]) i++;
                else j++;
            }
        }
        tail.Reverse();
        pairs.AddRange(tail);
        return pairs;
    }
}
