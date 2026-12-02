using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace srd;

/// <summary>For looking at the PDF: each line of a page range, with its words' fonts and sizes.</summary>
static class Dump
{
    public static void Pages(string pdf, int from, int to, TextWriter output)
    {
        using var document = PdfDocument.Open(pdf);
        output.WriteLine($"{document.NumberOfPages} pages");
        for (var n = from; n <= Math.Min(to, document.NumberOfPages); n++)
        {
            output.WriteLine($"=== page {n} ===");
            foreach (var line in Lines(document.GetPage(n)))
                output.WriteLine($"{line.X,5:0} {line.Y,5:0} {string.Join(" ", line.Words.Select(w => $"{w.Text}<{Short(w)}>"))}");
        }
    }

    static string Short(Word w)
    {
        var letter = w.Letters.FirstOrDefault();
        if (letter == null) return "";
        var font = letter.FontName ?? "";
        var plus = font.IndexOf('+');
        return $"{(plus >= 0 ? font[(plus + 1)..] : font)}:{letter.PointSize:0.#}";
    }

    public sealed record Line(double X, double Y, List<Word> Words);

    /// <summary>A page's words grouped into lines, column by column (left half, then right), top to bottom.</summary>
    public static List<Line> Lines(Page page)
    {
        var middle = page.Width / 2;
        var lines = new List<Line>();
        foreach (var column in page.GetWords().GroupBy(w => w.BoundingBox.Left < middle - 4 ? 0 : 1).OrderBy(g => g.Key))
        {
            foreach (var row in column.GroupBy(w => Math.Round(w.BoundingBox.Bottom / 2.5)).OrderByDescending(g => g.Key))
            {
                var words = row.OrderBy(w => w.BoundingBox.Left).ToList();
                lines.Add(new Line(words[0].BoundingBox.Left, words[0].BoundingBox.Bottom, words));
            }
        }
        return lines;
    }
}
