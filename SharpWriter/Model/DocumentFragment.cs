using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// A slice of document content: one or more paragraphs, where N paragraphs
/// carry N-1 paragraph breaks. A single-paragraph fragment is inline text.
///
/// Every edit in the model is "replace this range with this fragment", which
/// makes each one exactly invertible — that is what undo is built on.
/// </summary>
public sealed class DocumentFragment
{
    public IReadOnlyList<Paragraph> Paragraphs { get; }

    /// <summary>
    /// Whether this fragment's paragraph formatting should override the
    /// destination's when it replaces whole paragraphs.
    ///
    /// Normally the destination wins, so deleting the text of a bulleted item
    /// leaves it a bulleted item. Structural replacements — removing a table by
    /// deleting its last row — need the opposite, and say so explicitly rather
    /// than the rule being loosened for everything.
    /// </summary>
    public bool FormatIsAuthoritative { get; init; }

    /// <summary>The same paragraphs, claiming authority over the format of those they replace.</summary>
    public DocumentFragment AsAuthoritative() =>
        FormatIsAuthoritative ? this : new DocumentFragment(Paragraphs) { FormatIsAuthoritative = true };

    public static DocumentFragment Empty { get; } = new(new[] { Paragraph.Empty });

    /// <summary>A bare paragraph break, as produced by pressing Enter.</summary>
    public static DocumentFragment ParagraphBreak(ParagraphFormat? format = null)
    {
        // A new mark never ends a section, and a new paragraph never starts a
        // page, whatever the paragraph they were made from.
        var plain = format == null ? null : format with { SectionEnd = null, BreakBefore = BreakKind.None };
        return new(new[]
        {
            new Paragraph(Array.Empty<Run>(), plain),
            new Paragraph(Array.Empty<Run>(), plain),
        });
    }

    public DocumentFragment(IReadOnlyList<Paragraph> paragraphs)
    {
        if (paragraphs.Count == 0)
            throw new ArgumentException("A fragment needs at least one paragraph.", nameof(paragraphs));
        Paragraphs = paragraphs;
    }

    public static DocumentFragment FromText(string text, CharacterFormat? format = null,
                                            ParagraphFormat? paragraphFormat = null)
    {
        // Normalise line endings so pasted CRLF text does not create empty
        // paragraphs. Word's plain text marks a line break (Shift+Enter) with a
        // vertical tab; that is a line break here too.
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', TextDocument.LineBreak).Split('\n');

        // Typed or pasted text makes paragraph marks, never section, page or column breaks.
        var plain = paragraphFormat == null ? null : paragraphFormat with { SectionEnd = null, BreakBefore = BreakKind.None };
        return new DocumentFragment(
            lines.Select(l => new Paragraph(l, format, plain)).ToList());
    }

    /// <summary>Characters spanned, counting each paragraph break as one.</summary>
    public int Length
    {
        get
        {
            var total = Paragraphs.Count - 1;
            foreach (var p in Paragraphs) total += p.Length;
            return total;
        }
    }

    public bool IsEmpty => Paragraphs.Count == 1 && Paragraphs[0].Length == 0;

    public string Text
    {
        get
        {
            var sb = new StringBuilder();
            for (var i = 0; i < Paragraphs.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(Paragraphs[i].Text);
            }
            return sb.ToString();
        }
    }

    public override string ToString() => $"Fragment(\"{Text}\")";
}
