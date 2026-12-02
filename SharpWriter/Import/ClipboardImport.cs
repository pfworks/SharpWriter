using System;
using System.Collections.Generic;
using System.Linq;
using SharpWriter.Model;

namespace SharpWriter.Import;

/// <summary>
/// Rich text pasted from another program — Word, WordPad, a browser that
/// offers RTF — read as #Writer's own, the way Word keeps the source's
/// formatting on paste.
/// </summary>
public static class ClipboardImport
{
    /// <summary>
    /// The clipboard's "Rich Text Format" as a fragment to paste into
    /// <paramref name="target"/>; null when it is not RTF. What only made
    /// sense in the document it came from is left behind: tracked changes are
    /// taken as they stand (deleted text gone), comments' marks dropped, and
    /// no section breaks come in. A cross-reference to a heading neither the
    /// paste nor <paramref name="target"/> has becomes the words it showed.
    /// Whole paragraphs copied bring their last paragraph mark; part of one
    /// goes into the paragraph at the caret.
    /// </summary>
    public static DocumentFragment? FromRtf(byte[] data, TextDocument target)
    {
        // The clipboard's memory can run on past the text in zeros.
        var length = data.Length;
        while (length > 0 && data[length - 1] == 0) length--;

        TextDocument read;
        bool endsInParagraph;
        try
        {
            read = Revisions.Resolved(RtfImporter.ReadForPaste(data[..length], out endsInParagraph));
        }
        catch (FormatException)
        {
            return null;
        }

        var paragraphs = new List<Paragraph>();
        for (var i = 0; i < read.Paragraphs.Count; i++)
        {
            var p = read.Paragraphs[i];
            var runs = p.Runs.Select(r => Pasted(read, i, r, target)).ToList();
            paragraphs.Add(new Paragraph(runs, p.Format with { SectionEnd = null, MarkRevision = null }));
        }

        // The reader puts a paragraph after a closing table itself; else whole
        // paragraphs need an empty one after their last mark.
        var tableClosed = paragraphs.Count > 1 && paragraphs[^1].Length == 0 && paragraphs[^2].Format.InTable;
        if (!endsInParagraph && !tableClosed) paragraphs.Add(new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default));
        return new DocumentFragment(paragraphs);
    }

    /// <summary>A run as pasted: no comment marks, and a cross-reference that would go nowhere as its words.</summary>
    private static Run Pasted(TextDocument read, int paragraph, Run run, TextDocument target)
    {
        var format = run.Format.Comments == null && run.Format.Bookmarks == null ? run.Format : run.Format with { Comments = null, Bookmarks = null };
        if (run.CrossRef is { } reference &&
            Hyperlinks.Target(read, reference.Address) == null && Hyperlinks.Target(target, reference.Address) == null)
            return new Run(reference.LastShown ?? CrossReferences.Shown(read, paragraph, reference, null), format);
        return ReferenceEquals(format, run.Format) ? run : run.WithFormat(format);
    }
}
