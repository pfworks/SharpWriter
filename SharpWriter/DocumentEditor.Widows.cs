using System.Collections.Generic;

namespace SharpWriter;

// Widow and orphan control (Phase 36), as Word's paragraph setting, on unless
// turned off: where a page (or column) splits a paragraph, at least two of its
// lines stay on each side. Before a paragraph's lines are placed, and again at
// the top of each page it runs on to, its lines are measured ahead (as keeping
// does) and counted into the room there; a lone first line at the foot (an
// orphan) takes the whole paragraph over, and a lone last line at the head of
// the next (a widow) takes the line before it along.
public partial class DocumentEditor
{
    /// <summary>
    /// How many of a paragraph's lines, from line <paramref name="from"/>, go in
    /// a slot with <paramref name="room"/> left, widows and orphans kept apart:
    /// all of them when the rest fits. 0 for none here, which the caller only
    /// acts on when the slot already holds something.
    /// </summary>
    private static int LinesForSlot(IReadOnlyList<double> heights, int from, double room)
    {
        var fit = 0;
        var sum = 0.0;
        while (from + fit < heights.Count && sum + heights[from + fit] <= room + 0.5)
        {
            sum += heights[from + fit];
            fit++;
        }

        var left = heights.Count - from - fit;
        if (left <= 0) return fit;

        if (left == 1 && fit > 0) fit--;     // a widow: the line before goes over with it
        if (from == 0 && fit == 1) fit = 0;  // an orphan: the paragraph goes over whole
        return fit;
    }
}
