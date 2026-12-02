using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SharpWriter.Model;

namespace SharpWriter;

// A long document's first layout (Phase 34). Almost all of it is formatting
// lines, one paragraph after another; a paragraph's lines, at the width they
// will have when nothing floats beside them, do not depend on any other
// paragraph. So before the pages are arranged, the paragraphs with no lines
// yet are formatted at that width on every core, into the line cache the
// arrangement then reads. Only plain text is: a paragraph holding a picture,
// an equation, a note, a cross-reference, a contents or a stat block, or a
// tracked change, measures through code of its own, and is left to the UI
// thread as before. A line that comes out at another width after all — beside
// a floated picture — is simply formatted then: the layout is the same.
public partial class DocumentEditor
{
    /// <summary>Fewer paragraphs than this to format, and it is not worth the threads.</summary>
    private const int PrefetchThreshold = 64;

    /// <summary>For the benchmark: whether lines are formatted ahead in parallel. On.</summary>
    internal static bool PrefetchEnabled { get; set; } = true;

    /// <summary>
    /// Formats ahead, in parallel, every plain paragraph that has no lines at
    /// its nominal width yet. Its plan is made here, on the UI thread; each
    /// paragraph's lines are written by one thread only, into its own cache.
    /// </summary>
    private void PrefetchLines()
    {
        // Not on the text screen, whose lines come out at the grid's own widths.
        if (!PrefetchEnabled || Environment.ProcessorCount < 2 || InTextMode) return;

        var work = new List<(ParagraphPlan Plan, double Width)>();
        for (var i = 0; i < Laid.Count; i++)
        {
            var info = _paras[i];
            if (info.InCell || info.Floats.Count > 0) continue;
            var paragraph = Laid[i];
            if (paragraph.Length == 0 || !IsPlain(paragraph)) continue;

            var width = Math.Max(8, info.NominalWidth);
            var plan = LayoutPlan(paragraph, info.LineHeight);
            if (plan.Cache == null || plan.Cache.Lines.ContainsKey((0, (long)Math.Round(width * 64)))) continue;
            work.Add((plan, width));
        }
        if (work.Count < PrefetchThreshold) return;

        // Formatting ahead is only a head start: should it fail, the layout
        // formats whatever is missing itself, as it always did.
        try
        {
            Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, item =>
            {
                var cursor = new LineCursor(item.Plan);
                var guard = 0;
                while (!cursor.Done && guard++ < 8192)
                {
                    var line = cursor.Format(item.Width);
                    if (line == null) break;
                    cursor.Advance(line);
                }
            });
        }
        catch (AggregateException)
        {
            // A paragraph's half-made cache holds only whole lines, each right for its place.
        }
    }

    /// <summary>Text only, measured by the text formatter alone: no object, no tracked change.</summary>
    private static bool IsPlain(Paragraph paragraph)
    {
        // A first line indented or hanging is narrower or wider than the nominal width.
        if (Math.Abs(paragraph.Format.FirstLineLead) > 0.001) return false;
        foreach (var run in paragraph.Runs)
            if (run.IsObject || run.Format.Revision != null) return false;
        return true;
    }
}
