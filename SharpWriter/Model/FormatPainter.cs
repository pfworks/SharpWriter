using System;
using System.Linq;

namespace SharpWriter.Model;

/// <summary>
/// Formatting picked up by the format painter (or Ctrl+Shift+C): the
/// lettering, and the paragraph's formatting when the pick-up took in a whole
/// paragraph or was a bare caret. Null <see cref="Paragraph"/> paints letters only.
/// </summary>
public sealed record PaintedFormat(CharacterFormat Character, ParagraphFormat? Paragraph);

/// <summary>
/// The format painter's rules, as Word has them. What is copied is how text
/// looks, never what it is: a tracked change and a comment belong to the
/// text painted over, and a paragraph keeps its table, its section and page
/// breaks, and its mark's change.
/// </summary>
public static class FormatPainter
{
    /// <summary>
    /// What a pick-up at a range takes. Letters: the first character's (a
    /// bare caret, what typing there would get). Paragraph: the first
    /// paragraph's, when the range is a bare caret, takes in a paragraph mark,
    /// or covers a whole paragraph (a triple-click).
    /// </summary>
    public static PaintedFormat Copy(TextDocument document, int start, int length)
    {
        start = Math.Clamp(start, 0, document.Length);
        length = Math.Clamp(length, 0, document.Length - start);

        var character = length > 0 ? document.CharacterFormatsIn(start, length).First() : document.CharacterFormatAt(start);
        character = character with { Revision = null, Comments = null, Link = null, Bookmarks = null };

        var (index, offset) = document.Locate(start);
        var wholeParagraph = length == 0
            || document.GetText(start, length).Contains('\n')
            || (offset == 0 && length >= document.Paragraphs[index].Length);
        return new PaintedFormat(character, wholeParagraph ? document.Paragraphs[index].Format : null);
    }

    /// <summary>Lettering painted over a character: everything but its change, its comments and its link.</summary>
    public static CharacterFormat Paint(CharacterFormat target, CharacterFormat source) =>
        source with { Revision = target.Revision, Comments = target.Comments, Link = target.Link };

    /// <summary>
    /// A paragraph's formatting painted over another's: alignment, spacing,
    /// indents, style, list and box. Its place (table, section end, break
    /// before) and its mark's change stay; a cell's paragraph takes no box,
    /// which belongs to body text.
    /// </summary>
    public static ParagraphFormat Paint(ParagraphFormat target, ParagraphFormat source) => target with
    {
        Alignment = source.Alignment,
        LineSpacing = source.LineSpacing,
        LineRule = source.LineRule,
        LinePoints = source.LinePoints,
        SpaceBefore = source.SpaceBefore,
        SpaceAfter = source.SpaceAfter,
        IndentLeft = source.IndentLeft,
        IndentRight = source.IndentRight,
        FirstLineIndent = source.FirstLineIndent,
        Tabs = source.Tabs,
        StyleName = source.StyleName,
        List = source.List,
        ListLevel = source.ListLevel,
        Box = target.InTable ? target.Box : source.Box,
    };
}
