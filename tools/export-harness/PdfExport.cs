using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SharpWriter;
using SharpWriter.Model;
using SharpWriter.Pdf;

namespace exp;

/// <summary>
/// The PDF as the editor's pages (25): each contents entry a link to a
/// destination that is there, on its heading's page; the headings as nested
/// bookmarks; every font cut down to the glyphs drawn, its text still
/// readable; and the files small.
/// </summary>
static class PdfExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static int Go(string directory)
    {
        Console.WriteLine("PDF export (the editor's pages)");
        var document = Contents.Sample();
        var path = Path.Combine(directory, "pdf-contents.pdf");
        PdfExporter.Export(document, path, "contents");
        var bytes = File.ReadAllBytes(path);
        var pdf = PdfFile.Read(bytes);
        Check("written, and reads back as a PDF", pdf != null && Encoding.ASCII.GetString(bytes, 0, 5) == "%PDF-", $"{bytes.Length / 1024} KB");
        if (pdf == null) return _failures;

        // Pages, in order, by object number.
        var pages = PageOrder(pdf);
        Check("two pages: the last chapter starts a page", pages.Count == 2, $"{pages.Count}");

        // ---- links and destinations ----
        var catalog = pdf.Objects[pdf.TrailerReference("Root")!.Value].Body;
        var destinations = new Dictionary<string, int>();
        if (PdfFile.Reference(catalog, "Dests") is { } dests)
            foreach (Match m in Regex.Matches(pdf.Objects[dests].Body, @"/([\w.-]+)\s*\[\s*(\d+)\s+0\s+R"))
                destinations[m.Groups[1].Value] = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var outline = DocumentOutline.Of(document);
        Check("a destination at every heading", outline.All(h => destinations.ContainsKey($"heading-{h.Paragraph}")),
              string.Join(", ", destinations.Keys));

        var links = pdf.Objects.Values.Select(o => Regex.Match(o.Body, @"/Subtype\s*/Link\b[\s\S]*/Dest\s*/([\w.-]+)"))
                                      .Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        var listed = DocumentOutline.ContentsOf(document, new TocContent { Levels = 2 });
        Check("a link from each contents entry, and only those", links.Count == listed.Count, $"{links.Count} links, {listed.Count} entries");
        Check("each link goes to a destination that is there", links.Count > 0 && links.All(destinations.ContainsKey));
        var results = outline.Last();
        Check("the last chapter's destination is on the second page",
              destinations.TryGetValue($"heading-{results.Paragraph}", out var page) && pages.IndexOf(page) == 1);

        // ---- bookmarks ----
        var outlinesNumber = PdfFile.Reference(catalog, "Outlines");
        Check("bookmarks, shown when the PDF opens", outlinesNumber != null && catalog.Contains("/PageMode /UseOutlines"));
        if (outlinesNumber is { } root)
        {
            // A bookmark has a parent; the information dictionary, also titled, has none.
            var items = pdf.Objects.Where(o => Regex.IsMatch(o.Value.Body, @"^<</Title\b[\s\S]*/Parent\b")).ToList();
            Check("a bookmark a heading", items.Count == outline.Count, $"{items.Count} bookmarks, {outline.Count} headings");
            Check("the outline counts them all", Regex.IsMatch(pdf.Objects[root].Body, $@"/Count {outline.Count}\b"), pdf.Objects[root].Body);
            Check("bookmark titles in the clear, brackets escaped",
                  items.Any(i => i.Value.Body.Contains("(Background & aims)")) && items.Any(i => i.Value.Body.Contains(@"(Results \(draft\))")));
            Check("a Heading 2 is nested under its Heading 1",
                  items.First(i => i.Value.Body.Contains("(Background & aims)")).Value.Body is var aims &&
                  PdfFile.Reference(aims, "Parent") is { } parent && pdf.Objects[parent].Body.Contains("(Introduction)"));
        }

        // ---- fonts ----
        var fontFiles = pdf.Objects.Where(o => Regex.IsMatch(o.Value.Body, @"/Length1\s+\d+")).ToList();
        var largest = fontFiles.Count == 0 ? 0 : fontFiles.Max(f => int.Parse(Regex.Match(f.Value.Body, @"/Length1\s+(\d+)").Groups[1].Value, CultureInfo.InvariantCulture));
        Check("fonts embedded, each cut down to its glyphs", fontFiles.Count > 0 && largest < 150_000, $"{fontFiles.Count} fonts, the largest {largest / 1024} KB");
        var type0 = pdf.Objects.Values.Where(o => Regex.IsMatch(o.Body, @"/Subtype\s*/Type0\b")).ToList();
        Check("each font named as a subset", type0.Count > 0 && type0.All(f => Regex.IsMatch(f.Body, @"/BaseFont\s*/[A-Z]{6}\+")));
        Check("each font maps its glyphs back to text", type0.All(f => PdfFile.Reference(f.Body, "ToUnicode") != null));
        foreach (var file in fontFiles)
        {
            var font = file.Value.Decoded();
            if (font == null || font.Length < 12) { Check("a font file unpacks", false); continue; }
            var tables = Enumerable.Range(0, (font[4] << 8) | font[5]).Select(i => Encoding.ASCII.GetString(font, 12 + i * 16, 4)).ToList();
            if (!new[] { "glyf", "head", "hhea", "hmtx", "loca", "maxp" }.All(tables.Contains))
                Check("a subset font keeps the tables a PDF needs", false, string.Join(",", tables));
        }
        Check("small: under 120 KB", bytes.Length < 120_000, $"{bytes.Length / 1024} KB");

        // ---- the text is in it, as glyphs of the right fonts ----
        var subsetAgain = PdfFile.Read(bytes)!;
        Check("subsetting again cuts nothing more", PdfFonts.Subset(subsetAgain) == 0);

        // ---- metadata ----
        var info = pdf.TrailerReference("Info") is { } infoNumber ? pdf.Objects[infoNumber].Body : "";
        Check("#Writer made it, the document's name its title", info.Contains("/Creator (#Writer)") && info.Contains("/Title (contents)"), info);

        return _failures;
    }

    /// <summary>The page objects in reading order, from the page tree.</summary>
    static List<int> PageOrder(PdfFile pdf)
    {
        var order = new List<int>();
        void Walk(int number)
        {
            var body = pdf.Objects[number].Body;
            if (Regex.IsMatch(body, @"/Type\s*/Page\b")) { order.Add(number); return; }
            var kids = Regex.Match(body, @"/Kids\s*\[([^\]]*)\]");
            foreach (Match k in Regex.Matches(kids.Groups[1].Value, @"(\d+)\s+0\s+R"))
                Walk(int.Parse(k.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        var catalog = pdf.Objects[pdf.TrailerReference("Root")!.Value].Body;
        if (PdfFile.Reference(catalog, "Pages") is { } pages) Walk(pages);
        return order;
    }
}
