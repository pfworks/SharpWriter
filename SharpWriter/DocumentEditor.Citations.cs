using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using SharpWriter.Model;

namespace SharpWriter;

// Citations and the bibliography (Phase 58), as Word's References tab makes
// them. A citation is one object character showing what its source and the
// document's style make of it, as a cross-reference shows its words. The
// bibliography is, like the index, one object character in its own
// paragraph, a thin row that holds the caret, with its entries built afresh
// from the document's sources at every layout and placed below it: one row
// an entry, wrapped with Word's half-inch hanging indent, its titles in
// italics, an entry kept whole on a page unless it is taller than one.
public partial class DocumentEditor
{
    /// <summary>One row of a bibliography where it was placed: an entry's lines as wrapped, or its own thin row.</summary>
    private sealed class BibliographyRow
    {
        public int Offset;
        public IReadOnlyList<IReadOnlyList<Styled>> Lines = Array.Empty<IReadOnlyList<Styled>>();
        public string Number = "";          // a numbered style's "[1]", set before the entry
        public double LineHeight;
        public Rect Bounds;
        public int Page = -1;
        public CharacterFormat Format = CharacterFormat.Default;
    }

    private readonly List<BibliographyRow> _bibliographyRows = new();

    /// <summary>Word's Bibliography style's hanging indent: half an inch.</summary>
    private const double BibliographyHang = 36;

    /// <summary>The numbers a numbered style gives the sources, as of this layout; null for a style by author.</summary>
    private Dictionary<string, int>? _citationNumbers;

    /// <summary>What a citation shows now.</summary>
    private string ShownCitation(CitationContent citation) => Citations.Shown(_document, citation, _citationNumbers);

    /// <summary>
    /// What every citation shows, as one string: when a source or the style
    /// changes, the lines that show them are no longer right, though their own
    /// paragraphs have not changed. Works out the numbers as it goes.
    /// </summary>
    private string CitationStamp()
    {
        _citationNumbers = Citations.IsNumbered(_document.CitationStyle) ? Citations.Numbers(_document.Sources, Citations.CitedInOrder(_document)) : null;
        if (!_document.Paragraphs.Any(p => p.Runs.Any(r => r.IsCitation || r.IsBibliography))) return "";
        var sb = new StringBuilder().Append(_document.CitationStyle).Append('\n');
        foreach (var source in _document.Sources) sb.Append(source.GetHashCode()).Append(' ');
        foreach (var tag in Citations.CitedInOrder(_document)) sb.Append(tag).Append(' ');
        return sb.ToString();
    }

    /// <summary>The bibliography in a paragraph, and where its character is, or null.</summary>
    private (int Offset, CharacterFormat Format)? BibliographyIn(int paragraphIndex)
    {
        var inner = 0;
        foreach (var run in Laid[paragraphIndex].Runs)
        {
            if (run.IsBibliography) return (_paras[paragraphIndex].Start + inner, run.Format);
            inner += run.Length;
        }
        return null;
    }

    /// <summary>
    /// After a paragraph's lines are placed: if it holds a bibliography, its
    /// entries go below, a row each. <paramref name="room"/> is given a row's
    /// height, moves on to the next column or page if need be, and says where
    /// the row goes; <paramref name="used"/> takes the height. Returns how far down the rows went.
    /// </summary>
    private double PlaceBibliographyRows(int paragraphIndex, Func<double, (double X, double Y, double Width, int Page)> room, Action<double> used)
    {
        if (BibliographyIn(paragraphIndex) is not { } found) return 0;
        var (offset, format) = found;
        var own = _lines.LastOrDefault(l => l.Para == paragraphIndex && l.AbsStart <= offset && offset < Math.Max(l.AbsEnd, l.AbsStart + 1));
        if (own == null) return 0;
        _bibliographyRows.Add(new BibliographyRow { Offset = offset, Format = format, Page = own.Page, Bounds = new Rect(own.X, own.Y, Math.Max(10, own.Clip.Right - own.X), own.Height) });

        var paragraphFormat = Laid[paragraphIndex].Format;
        var indentLeft = paragraphFormat.EffectiveIndentLeft * Scale;
        var indentRight = paragraphFormat.IndentRight * Scale;
        var width = Math.Max(40, own.ColumnWidth - indentLeft - indentRight);
        var hang = InTextMode ? 4 * TextCell.Width : BibliographyHang * Scale;
        var lineHeight = IndexLineHeight(format);
        var gap = InTextMode ? 0 : paragraphFormat.SpaceAfter * Scale;
        var total = 0.0;
        foreach (var entry in Citations.Entries(_document))
        {
            // A numbered style's number stands in the hang, the entry all at the indent.
            var number = "";
            var parts = entry.ToList();
            if (parts.Count > 0 && parts[0].Text.IndexOf('\t') is var tab and >= 0)
            {
                number = parts[0].Text[..tab];
                parts[0] = parts[0] with { Text = parts[0].Text[(tab + 1)..] };
            }
            var lines = WrapStyled(parts, format, number.Length > 0 ? width - hang : width, width - hang);
            var height = lines.Count * lineHeight + gap;
            var (x, y, slotWidth, page) = room(height);
            _bibliographyRows.Add(new BibliographyRow
            {
                Offset = offset, Format = format, Lines = lines, Number = number, LineHeight = lineHeight, Page = page,
                Bounds = new Rect(x + indentLeft, y, Math.Max(40, slotWidth - indentLeft - indentRight), lines.Count * lineHeight),
            });
            used(height);
            total += height;
        }
        return total;
    }

    /// <summary>Styled words wrapped: the first line to <paramref name="first"/>, the rest to <paramref name="rest"/>.</summary>
    private List<IReadOnlyList<Styled>> WrapStyled(IReadOnlyList<Styled> parts, CharacterFormat format, double first, double rest)
    {
        var words = parts.SelectMany(p => Regex.Split(p.Text, @"(?<= )").Where(w => w.Length > 0).Select(w => new Styled(w, p.Italic))).ToList();
        double Width(IEnumerable<Styled> line) => line.Sum(w => IndexWidth(w.Text, format with { Italic = w.Italic }));
        var lines = new List<IReadOnlyList<Styled>>();
        var current = new List<Styled>();
        var limit = first;
        foreach (var word in words)
        {
            var trimmed = current.Append(word with { Text = word.Text.TrimEnd() });
            if (current.Count == 0 || Width(trimmed) <= limit) { current.Add(word); continue; }
            lines.Add(current);
            current = new List<Styled> { word };
            limit = rest;
        }
        lines.Add(current);
        return lines;
    }

    /// <summary>Draws the bibliographies' rows on screen, or one sheet's when printing.</summary>
    private void DrawBibliography(DrawingContext context, Rect? sheet = null)
    {
        if (_bibliographyRows.Count == 0) return;
        var (selStart, selLength) = Selection;
        var scale = Scale;
        var hang = InTextMode ? 4 * TextCell.Width : BibliographyHang * scale;
        foreach (var row in _bibliographyRows)
        {
            if (sheet is { } paper) { if (row.Bounds.Bottom <= paper.Y || row.Bounds.Y >= paper.Bottom) continue; }
            else if (!OnScreen(row.Bounds.Y, row.Bounds.Bottom)) continue;
            var selected = sheet == null && selLength > 0 && selStart <= row.Offset && row.Offset < selStart + selLength;
            if (selected) context.FillRectangle(InTextMode ? PaletteBrush(_textPalette.SelectionBackground) : SelectionBrush ?? Brushes.CornflowerBlue, row.Bounds);
            if (row.Lines.Count == 0) continue;
            TextLayout Layout(string text, bool italic)
            {
                var format = row.Format with { Italic = italic };
                var brush = selected ? (InTextMode ? PaletteBrush(_textPalette.SelectionForeground) : SelectionForeground ?? Brushes.White) : BrushFor(format);
                return InTextMode
                    ? new TextLayout(text, new Typeface(TextModeFont), TextFontPoints * scale, brush, letterSpacing: TextLetterSpacing)
                    : new TextLayout(text, TypefaceFor(format), format.FontSize * scale, brush);
            }
            if (row.Number.Length > 0) Layout(row.Number, false).Draw(context, row.Bounds.TopLeft);
            for (var i = 0; i < row.Lines.Count; i++)
            {
                var x = row.Bounds.X + (i > 0 || row.Number.Length > 0 ? hang : 0);
                var y = row.Bounds.Y + i * row.LineHeight;
                foreach (var word in row.Lines[i])
                {
                    var layout = Layout(word.Text, word.Italic);
                    layout.Draw(context, new Point(x, y));
                    x += layout.WidthIncludingTrailingWhitespace;
                }
            }
        }
    }

    /// <summary>A click on a bibliography's entries selects the bibliography. True if it was on one.</summary>
    private bool ClickBibliography(Point point)
    {
        if (_bibliographyRows.FirstOrDefault(r => r.Bounds.Contains(point)) is not { } row) return false;
        SetSelection(row.Offset, row.Offset + 1);
        return true;
    }

    /// <summary>
    /// Each entry of the bibliography as laid out: its page (-1 in draft
    /// view), its box, and its lines as shown, italics between asterisks.
    /// </summary>
    public IReadOnlyList<(int Page, Rect Bounds, IReadOnlyList<string> Lines)> BibliographyRowsLaid()
    {
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        return _bibliographyRows.Where(r => r.Lines.Count > 0)
            .Select(r => (r.Page, r.Bounds, (IReadOnlyList<string>)r.Lines.Select((l, i) => (i == 0 && r.Number.Length > 0 ? r.Number + "\t" : "") + Citations.Marked(l).Replace("**", "").TrimEnd()).ToList()))
            .ToList();
    }

    // ---- editing ------------------------------------------------------------

    /// <summary>The document's sources.</summary>
    public IReadOnlyList<Source> Sources => _document.Sources;

    /// <summary>The document's citation style.</summary>
    public CitationStyle CitationStyle => _document.CitationStyle;

    /// <summary>Sets the document's sources (Manage Sources): kept with the document, not undone, as Word's are not.</summary>
    public void SetSources(IReadOnlyList<Source> sources)
    {
        _document.Sources = sources.ToList();
        CitationsChanged();
    }

    /// <summary>Sets the style every citation and the bibliography are in.</summary>
    public void SetCitationStyle(CitationStyle style)
    {
        if (_document.CitationStyle == style) return;
        _document.CitationStyle = style;
        CitationsChanged();
    }

    private void CitationsChanged()
    {
        InvalidateLayoutCache();
        RaiseTextChanged();
    }

    /// <summary>Inserts a citation at the caret, in the lettering there. One undo step.</summary>
    public void InsertCitation(CitationContent citation)
    {
        var (start, length) = Selection;
        var end = start + length;
        SetSelection(end, end);
        ReplaceSelection(new DocumentFragment(new[] { new Paragraph(new[] { Run.ForCitation(citation, MarkFormatAt(end)) }) }));
    }

    /// <summary>The citation the caret is just after or on, and its offset, if any.</summary>
    public (CitationContent Citation, int Offset)? CurrentCitation
    {
        get
        {
            var (start, length) = Selection;
            foreach (var at in length == 1 ? new[] { start } : new[] { start - 1, start })
            {
                if (at < 0 || at >= _document.Length) continue;
                var (index, inner) = _document.Locate(at);
                var offset = 0;
                foreach (var run in _document.Paragraphs[index].Runs)
                {
                    if (inner >= offset && inner < offset + run.Length && run.Citation is { } citation) return (citation, at - inner + offset);
                    offset += run.Length;
                }
            }
            return null;
        }
    }

    /// <summary>Changes a citation (its pages): one undo step.</summary>
    public void ReplaceCitation(int offset, CitationContent citation)
    {
        var (index, inner) = _document.Locate(offset);
        var format = CharacterFormat.Default;
        var at = 0;
        foreach (var run in _document.Paragraphs[index].Runs)
        {
            if (inner >= at && inner < at + run.Length && run.IsCitation) { format = run.Format; break; }
            at += run.Length;
        }
        SetSelection(offset, offset + 1);
        ReplaceSelection(new DocumentFragment(new[] { new Paragraph(new[] { Run.ForCitation(citation, format) }) }));
        SetSelection(offset + 1, offset + 1);
    }

    /// <summary>
    /// Inserts a bibliography at the caret: a "Bibliography" heading (Word's
    /// Bibliography building block) and the bibliography in a paragraph of
    /// its own after it. One undo step.
    /// </summary>
    public void InsertBibliography(string? heading = "Bibliography")
    {
        var start = Selection.Start;
        var (index, inner) = _document.Locate(start);
        var paragraph = _document.Paragraphs[index];
        var normal = StyleSheet.ApplyTo(paragraph.Format with { SectionEnd = null, BreakBefore = BreakKind.None }, _document.Styles.Get(StyleSheet.NormalStyle)) with { List = ListKind.None };
        var parts = new List<Paragraph>();
        if (paragraph.Length > 0 && inner > 0) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));
        if (heading is { Length: > 0 } && _document.Styles.Get("Heading 1") is { } h1)
            parts.Add(new Paragraph(new[] { new Run(heading, h1.Character) }, StyleSheet.ApplyTo(normal, h1)));
        parts.Add(new Paragraph(new[] { Run.ForBibliography(new BibliographyContent(), _document.Styles.Get(StyleSheet.NormalStyle).Character) }, normal));
        if (paragraph.Length > 0 && inner < paragraph.Length) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));
        if (paragraph.Length == 0) parts.Add(new Paragraph(Array.Empty<Run>(), paragraph.Format));
        ReplaceSelection(new DocumentFragment(parts));
    }

    /// <summary>The bibliography's text, for plain text and HTML: its entries, a line each.</summary>
    private string BibliographyText() => string.Join("\n", Citations.Entries(_document).Select(Citations.Plain));
}
