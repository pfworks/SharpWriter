using System;
using System.Collections.Generic;
using System.Linq;
using SharpWriter.Model;

namespace SharpWriter;

// Keep with next and keep lines together (Phase 33), as Word's paragraph
// settings: before a paragraph that has either is placed, the room it needs is
// measured — the paragraph whole, and with "keep with next" the paragraphs it
// keeps with, as far as the first line of the one after the last — and when
// that is more than is left of the page (or column) but fits an empty one, the
// paragraph starts the next. More than a whole page is placed as it comes, as
// Word does.
public partial class DocumentEditor
{
    /// <summary>The most paragraphs a chain of "keep with next" is followed through.</summary>
    private const int KeepChainLimit = 64;

    /// <summary>
    /// The heights of a paragraph's lines at a width, with no picture in the
    /// way; <paramref name="most"/> lines at most. The lines are the ones the
    /// layout will place, kept in the line cache, so measuring first costs
    /// nothing later.
    /// </summary>
    private List<double> LineHeightsOf(int index, double width, int most = int.MaxValue)
    {
        var paragraph = Laid[index];
        var info = _paras[index];
        var pf = paragraph.Format;
        var scale = Scale;
        var span = Math.Max(20, width - pf.EffectiveIndentLeft * scale - pf.IndentRight * scale);

        var cursor = new LineCursor(LayoutPlan(paragraph, info.LineHeight));
        var heights = new List<double>();
        var guard = 0;
        while (!cursor.Done && heights.Count < most && guard++ < 8192)
        {
            var (x, w) = (0.0, span);
            var line = FormatToFit(cursor, ref x, ref w, _ => (0, span));
            if (line == null) break;
            cursor.Advance(line);
            heights.Add(line.Height);
        }
        return heights;
    }

    /// <summary>
    /// The room the paragraph at a place in the flow must have on one page or
    /// column, space before it left out; null when it asks for none. Its own
    /// lines, all of them; with "keep with next", each paragraph it keeps with
    /// (whole, if that keeps too, else its first line), or the table band it
    /// meets. A chain ends at a page break, a table, or another section.
    /// </summary>
    private double? KeepNeed(int flowIndex, double width, int section)
    {
        var item = _flow[flowIndex];
        if (item.IsTableRow) return null;
        var format = Laid[item.Paragraph].Format;
        if (!format.KeepWithNext && !format.KeepTogether) return null;

        var scale = Scale;
        var need = LineHeightsOf(item.Paragraph, width).Sum();
        var previous = item.Paragraph;
        for (var k = flowIndex + 1; format.KeepWithNext && k < _flow.Count && k - flowIndex <= KeepChainLimit; k++)
        {
            var next = _flow[k];
            if (next.IsTableRow)
            {
                // A heading before a table keeps with its first band.
                if (SectionFor(next.Region!.FirstParagraph).Index == section)
                    need += SpaceAfterOf(previous) * scale + BandHeight(next.Region, next.Row, next.RowCount, scale);
                break;
            }

            var nextFormat = Laid[next.Paragraph].Format;
            if (nextFormat.BreakBefore != BreakKind.None || SectionFor(next.Paragraph).Index != section) break;

            need += SpaceAfterOf(previous) * scale + SpaceBeforeOf(next.Paragraph) * scale;
            // Its first line; under widow and orphan control, which leaves no line
            // alone (DocumentEditor.Widows.cs), its first two, or all of one of
            // three lines or fewer, since such a paragraph only goes over whole.
            if (nextFormat.KeepWithNext || nextFormat.KeepTogether)
                need += LineHeightsOf(next.Paragraph, width).Sum();
            else if (nextFormat.WidowControl)
            {
                var lines = LineHeightsOf(next.Paragraph, width, most: 4);
                need += (lines.Count <= 3 ? lines : lines.Take(2)).Sum();
            }
            else
                need += LineHeightsOf(next.Paragraph, width, most: 1).Sum();
            previous = next.Paragraph;
            format = nextFormat;
        }
        return need;
    }
}
