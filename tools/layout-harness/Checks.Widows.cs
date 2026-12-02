using SharpWriter;
using SharpWriter.Model;

namespace wrap;

/// <summary>
/// Phase 36: widow and orphan control, on unless turned off, as in Word. A
/// paragraph is slid down a page a line at a time by filler before it; wherever
/// a page (or column) splits it, at least two lines stay on each side. With the
/// control off, the same sweep finds a lone first line and a lone last line, so
/// the checks see what they claim to mend.
/// </summary>
public static partial class Checks
{
    /// <summary>
    /// For each filler count, how a paragraph after the filler is split: its
    /// lines in each place (page, or page and column) it is in.
    /// </summary>
    static List<List<int>> WidowSweep(Paragraph paragraph, bool control, PageSetup? setup = null, int most = 90)
    {
        var splits = new List<List<int>>();
        for (var f = 1; f <= most; f++)
        {
            var document = KeepDocument(f, new[] { paragraph, Text("After.") }, setup);
            if (!control) document.MapParagraphFormat(0, document.Length, x => x with { WidowControl = false });
            var (_, probe) = Laid(document, EditorViewMode.Page);
            var places = probe.Lines().Where(l => l.Para == f)
                .GroupBy(l => (l.Page, Column: Math.Round(l.X / 100)))   // columns are hundreds of pixels apart
                .Select(g => g.Count()).ToList();
            splits.Add(places);
        }
        return splits;
    }

    static void Widows()
    {
        Console.WriteLine("Widow and orphan control (36)");
        Check("a new paragraph has widow/orphan control on, as in Word", ParagraphFormat.Default.WidowControl && new Paragraph("x").Format.WidowControl);

        var paragraph = Text("A paragraph of several lines, " + Long + " " + Long);
        var off = WidowSweep(paragraph, control: false);
        var on = WidowSweep(paragraph, control: true);
        var lines = off.Max(s => s.Sum());
        Check("without it, the sweep finds a lone first line at a page's foot", off.Any(s => s.Count > 1 && s[0] == 1), $"{lines} lines");
        Check("and a lone last line at the head of the next", off.Any(s => s.Count > 1 && s[^1] == 1));
        Check("with it, every split leaves two lines or more on each side",
              on.Where(s => s.Count > 1).All(s => s.All(c => c >= 2)) && on.Any(s => s.Count > 1),
              string.Join(" ", on.Where(s => s.Count > 1).Select(s => string.Join("+", s)).Distinct()));
        Check("and every line is still placed", on.All(s => s.Sum() == lines));

        // Three lines cannot be split two and two: such a paragraph goes over whole.
        // Words enough for three lines exactly, measured.
        var three = Text("x");
        for (var words = 6; words < 30; words++)
        {
            three = Text("Three lines: " + string.Concat(Enumerable.Repeat("words in the paragraph ", words)));
            var (_, measured) = Laid(new TextDocument(new[] { three }), EditorViewMode.Page);
            if (measured.Lines().Count == 3) break;
        }
        var threeOn = WidowSweep(three, control: true);
        var threeLines = threeOn.Max(s => s.Sum());
        Check("a paragraph of three lines is never split", threeLines == 3 && threeOn.All(s => s.Count == 1),
              $"{threeLines} lines; splits {string.Join(" ", threeOn.Where(s => s.Count > 1).Select(s => string.Join("+", s)))}");

        // A heading kept with such a paragraph goes over with all of it, not left alone.
        var stranded = 0;
        for (var f = 1; f <= 90; f++)
        {
            var (_, probe) = Laid(KeepDocument(f, new[] { KeepHeading("Part One"), three, Text("After.") }), EditorViewMode.Page);
            var placed = probe.Lines();
            var heading = placed.First(l => l.Para == f);
            if (placed.Where(l => l.Para == f + 1).Any(l => l.Page != heading.Page)) stranded++;
        }
        Check("a heading before a three-line paragraph is never left without all of it", stranded == 0, $"{stranded} of 90");

        // In columns: the same, column by column.
        var columns = WidowSweep(paragraph, control: true, PageSetup.Default with { Columns = 2 }, most: 120);
        Check("in two columns too, two lines or more each side of every split",
              columns.Where(s => s.Count > 1).All(s => s.All(c => c >= 2)) && columns.Any(s => s.Count > 1),
              string.Join(" ", columns.Where(s => s.Count > 1).Select(s => string.Join("+", s)).Distinct()));
    }
}
