using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Exports a table with merged cells and inspects each format's encoding of
/// the merge — the three are entirely different, so each is checked on its own
/// terms.
/// </summary>
static class Merged
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>
    /// 4 × 3, with a header merged across the top and a cell merged down
    /// column 0 through rows 1-3:
    ///
    ///   | Wide (header)        |
    ///   | Tall | r1c1 | r1c2   |
    ///   |  ..  | r2c1 | r2c2   |
    ///   |  ..  | r3c1 | r3c2   |
    /// </summary>
    public static TextDocument Document()
    {
        var document = TextDocument.FromText("Before the table.");
        document.Insert(document.Length, TableOperations.BuildTable(1, 4, 3));

        var texts = new Dictionary<(int, int), string>
        {
            [(0, 0)] = "Wide",
            [(1, 0)] = "Tall",
            [(1, 1)] = "r1c1", [(1, 2)] = "r1c2",
            [(2, 1)] = "r2c1", [(2, 2)] = "r2c2",
            [(3, 1)] = "r3c1", [(3, 2)] = "r3c2",
        };

        foreach (var ((row, column), text) in texts.OrderByDescending(t => t.Key))
        {
            var at = document.StartOfParagraph(document.Tables()[0].Cell(row, column)[0]);
            document.Replace(at, 0, DocumentFragment.FromText(text));
        }

        Reshape(document, (r, p) => TableOperations.MergeCells(r, p, 0, 0, 0, 2));
        Reshape(document, (r, p) => TableOperations.MergeCells(r, p, 1, 0, 3, 0));
        Reshape(document, (r, p) => TableOperations.WithFormat(r, p, r.Format with { HeaderRow = true }));
        return document;
    }

    static void Reshape(TextDocument document,
        Func<TableRegion, IReadOnlyList<SharpWriter.Model.Paragraph>, DocumentFragment?> edit)
    {
        var region = document.Tables()[0];
        var (start, length) = document.SpanOf(region);
        document.Replace(start, length, edit(region, document.Paragraphs)!);
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Merged table cells");

        var document = Document();
        var docx = Path.Combine(directory, "merged.docx");
        var pdf = Path.Combine(directory, "merged.pdf");
        var rtf = Path.Combine(directory, "merged.rtf");

        ExportHelper.ExportToDocx(document, docx, "merged test");
        ExportHelper.ExportToPdf(document, pdf, "merged test");
        ExportHelper.ExportToRtf(document, rtf, "merged test");

        Docx(docx);
        Pdf(pdf);
        Rtf(rtf);

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "ALL MERGE EXPORT CHECKS PASSED" : $"{_failures} FAILED");
        return _failures;
    }

    static void Docx(string path)
    {
        using var package = WordprocessingDocument.Open(path, false);

        var errors = new OpenXmlValidator().Validate(package).ToList();
        Check("DOCX is schema-valid", errors.Count == 0,
              errors.Count == 0 ? "" : string.Join(" | ", errors.Take(3).Select(e => e.Description)));

        var table = package.MainDocumentPart!.Document.Body!.Elements<Table>().Single();
        var grid = table.GetFirstChild<TableGrid>()!.Elements<GridColumn>().Count();
        var rows = table.Elements<TableRow>().ToList();

        Check("four rows over a three-column grid", rows.Count == 4 && grid == 3,
              $"{rows.Count} rows, {grid} grid columns");

        // Every row must account for the whole grid, counting spans.
        var widths = rows.Select(r => r.Elements<TableCell>()
            .Sum(c => c.TableCellProperties?.GridSpan?.Val?.Value ?? 1)).ToList();
        Check("every row covers exactly the grid", widths.All(w => w == grid), string.Join(",", widths));

        var top = rows[0].Elements<TableCell>().ToList();
        Check("the header is one cell spanning three columns",
              top.Count == 1 && top[0].TableCellProperties?.GridSpan?.Val?.Value == 3);
        Check("and is still marked as a repeating header row",
              rows[0].TableRowProperties?.GetFirstChild<TableHeader>() != null);

        string Merge(int row) =>
            rows[row].Elements<TableCell>().First().TableCellProperties?.VerticalMerge is { } v
                ? v.Val?.Value == MergedCellValues.Restart ? "restart" : "continue"
                : "none";

        var column0 = string.Join(",", Enumerable.Range(1, 3).Select(Merge));
        Check("the tall cell restarts a vMerge, then continues it twice",
              column0 == "restart,continue,continue", column0);

        var continuing = rows.Skip(2).Select(r => r.Elements<TableCell>().First().InnerText).ToList();
        Check("continuing cells are empty; the text stays in the first",
              continuing.All(t => t.Length == 0) &&
              rows[1].Elements<TableCell>().First().InnerText == "Tall");

        var body = string.Concat(rows.SelectMany(r => r.Elements<TableCell>()).Select(c => c.InnerText));
        Check("every cell's text is exported once", body == "WideTallr1c1r1c2r2c1r2c2r3c1r3c2", body);
    }

    static void Pdf(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Check("PDF written", bytes.Length > 500 && Encoding.ASCII.GetString(bytes, 0, 5) == "%PDF-",
              $"{bytes.Length} bytes");
    }

    static void Rtf(string path)
    {
        var text = File.ReadAllText(path);

        Check("RTF braces balance", text.Count(c => c == '{') == text.Count(c => c == '}'));

        // One \trowd ... \row per table row.
        var rows = Regex.Matches(text, @"\\trowd(.*?)\\row\b", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).ToList();
        Check("four rows", rows.Count == 4, $"{rows.Count}");
        if (rows.Count != 4) return;

        static int Count(string s, string word) =>
            Regex.Matches(s, Regex.Escape(word) + @"(?![a-z])").Count;

        var defined = rows.Select(r => Count(r, @"\cellx")).ToList();
        var ended = rows.Select(r => Count(r, @"\cell")).ToList();
        Check("the header row is one wide cell; the rest have three",
              string.Join(",", defined) == "1,3,3,3", string.Join(",", defined));
        Check("every row ends as many cells as it defines",
              defined.SequenceEqual(ended), $"{string.Join(",", ended)}");

        // The last cell edge of every row is the same: the table is square.
        var edges = rows.Select(r => Regex.Matches(r, @"\\cellx(\d+)").Last().Groups[1].Value).Distinct().ToList();
        Check("every row ends at the same right edge", edges.Count == 1, string.Join(",", edges));

        var vertical = string.Join(",", rows.Skip(1).Select(r =>
            Count(r, @"\clvmgf") == 1 ? "first" : Count(r, @"\clvmrg") == 1 ? "merged" : "none"));
        Check("the tall cell is \\clvmgf, then \\clvmrg twice", vertical == "first,merged,merged", vertical);

        Check("no \\clmgf: a wide cell is written as one cell, as Word does",
              Count(text, @"\clmgf") == 0 && Count(text, @"\clmrg") == 0);
    }
}
