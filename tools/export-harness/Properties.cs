using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>Document properties through every format, and back (Phase 20).</summary>
static class Properties
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static readonly DocumentProperties Sample = new()
    {
        Title = "The Garden {and} \\ more",                 // characters RTF and LaTeX must escape
        Subject = "Roses & soil",
        Author = "Zoë O'Brien",
        Keywords = "roses, soil, 100%",
        Description = "A first line.\nA second.",
        Created = new DateTime(2026, 10, 19, 9, 30, 0),
        Modified = new DateTime(2026, 10, 26, 14, 5, 0),
        LastModifiedBy = "Rory",
    };

    /// <summary>
    /// A PDF holds a value, as text or as UTF-16 in hex: in the file, or in a
    /// compressed stream, where the info dictionary goes when objects are packed.
    /// </summary>
    internal static bool PdfHas(byte[] pdf, string value)
    {
        // In hex the FEFF mark starts the whole string, not the part looked for.
        var hex = string.Concat(Encoding.BigEndianUnicode.GetBytes(value).Select(b => b.ToString("X2")));
        bool In(string text) => text.Contains(value) || text.Contains(hex, StringComparison.OrdinalIgnoreCase);
        var latin = Encoding.Latin1.GetString(pdf);
        if (In(latin)) return true;
        foreach (var text in Streams(pdf, latin)) if (In(text)) return true;
        return false;
    }

    /// <summary>Every Flate stream's contents, inflated, as Latin-1.</summary>
    internal static IEnumerable<string> Streams(byte[] pdf, string latin)
    {
        for (var at = latin.IndexOf("stream", StringComparison.Ordinal); at >= 0; at = latin.IndexOf("stream", at + 6, StringComparison.Ordinal))
        {
            if (at >= 3 && latin.Substring(at - 3, 3) == "end") continue;
            var start = at + 6;
            if (start < latin.Length && latin[start] == '\r') start++;
            if (start < latin.Length && latin[start] == '\n') start++;
            var end = latin.IndexOf("endstream", start, StringComparison.Ordinal);
            if (end < 0) yield break;
            string? text = null;
            try
            {
                using var input = new MemoryStream(pdf, start, end - start);
                using var zlib = new System.IO.Compression.ZLibStream(input, System.IO.Compression.CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                text = Encoding.Latin1.GetString(output.ToArray());
            }
            catch (InvalidDataException) { }
            if (text != null) yield return text;
        }
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Document properties (20)");
        var document = TextDocument.FromText("Body text.");
        document.Properties = Sample;

        // DOCX
        var docx = Path.Combine(directory, "properties.docx");
        ExportHelper.ExportToDocx(document, docx, "properties");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            var core = package.PackageProperties;
            Check("docx: core properties: title, subject, creator, keywords, description, last modified by, both times",
                  core.Title == Sample.Title && core.Subject == Sample.Subject && core.Creator == Sample.Author && core.Keywords == Sample.Keywords &&
                  core.Description == Sample.Description && core.LastModifiedBy == "Rory" &&
                  core.Created?.ToLocalTime() == Sample.Created && core.Modified?.ToLocalTime() == Sample.Modified,
                  $"{core.Title} / {core.Creator} / {core.Created:u}");
        }
        var fromDocx = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)).Properties;
        Check("docx: read back the same", fromDocx == Sample, fromDocx.ToString());

        // RTF: whole minutes, and the description on one line.
        var rtf = Path.Combine(directory, "properties.rtf");
        ExportHelper.ExportToRtf(document, rtf, "properties");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: {\\info} with \\title, \\author, \\keywords, \\doccomm, \\creatim and \\revtim, escaped",
              rtfText.Contains(@"{\info{\title The Garden \{and\} \\ more}") && rtfText.Contains(@"{\author Zo\u235? O'Brien}") &&
              rtfText.Contains(@"{\creatim\yr2026\mo10\dy19\hr9\min30}") && rtfText.Contains(@"{\doccomm A first line. A second.}"));
        var fromRtf = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)).Properties;
        Check("rtf: read back the same, the description on one line", fromRtf == Sample with { Description = "A first line. A second." }, fromRtf.ToString());

        // PDF: the metadata, and #Writer as the program.
        var pdf = Path.Combine(directory, "properties.pdf");
        ExportHelper.ExportToPdf(document, pdf, "properties");
        var pdfBytes = File.ReadAllBytes(pdf);
        Check("pdf: title, author, subject and keywords in its metadata, #Writer the creator",
              PdfHas(pdfBytes, "The Garden") && PdfHas(pdfBytes, "O'Brien") && PdfHas(pdfBytes, "Roses") && PdfHas(pdfBytes, "soil, 100") && PdfHas(pdfBytes, "#Writer"));

        // LaTeX: hyperref's, and compiled.
        var tex = Path.Combine(directory, "properties.tex");
        LatexWriter.Export(document, tex, "properties");
        var texText = File.ReadAllText(tex);
        Check("latex: hyperref with pdftitle, pdfauthor, pdfsubject and pdfkeywords, escaped",
              texText.Contains(@"\usepackage[hidelinks]{hyperref}") && texText.Contains(@"pdftitle={The Garden \{and\} \textbackslash{} more}") &&
              texText.Contains("pdfkeywords={roses, soil, 100\\%}"), texText.Split('\n').FirstOrDefault(l => l.Contains("hypersetup")) ?? "");
        if (Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC") is { Length: > 0 } tectonic && File.Exists(tectonic))
        {
            var (ok, output) = Latex.Compile(tectonic, tex, directory);
            Check("latex: compiles", ok, ok ? "" : string.Join(" | ", output.Where(l => l.Contains("rror") || l.StartsWith("!")).Take(4)));
        }
        var fromTex = SharpWriter.Import.LatexImporter.Load(tex).Properties;
        Check("latex: read back the title, author, subject and keywords",
              (fromTex.Title, fromTex.Author, fromTex.Subject, fromTex.Keywords) == (Sample.Title, Sample.Author, Sample.Subject, Sample.Keywords), fromTex.ToString());

        // A document with none writes none.
        var plain = TextDocument.FromText("Plain.");
        var plainRtf = Path.Combine(directory, "properties-none.rtf");   // files of their own, so properties.* stay for Word to check
        var plainTex = Path.Combine(directory, "properties-none.tex");
        ExportHelper.ExportToRtf(plain, plainRtf, "plain");
        LatexWriter.Export(plain, plainTex, "plain");
        Check("none: no {\\info} in RTF, no hyperref in LaTeX", !File.ReadAllText(plainRtf).Contains(@"{\info") && !File.ReadAllText(plainTex).Contains("hyperref"));
        return _failures;
    }
}
