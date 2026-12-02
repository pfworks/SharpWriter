using System.Globalization;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace exp;

/// <summary>
/// Envelopes and labels (60): an envelope before a letter and a sheet of
/// labels through DOCX (valid; Word's framePr and trHeight), RTF and ODT and
/// back, frames and row heights kept; the PDF's first page the envelope's
/// size. The same files go to Word.
/// </summary>
static class EnvelopesExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public static TextDocument Envelope()
    {
        var sheet = Envelopes.WithStyles(StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 }));
        var body = sheet.Get(StyleSheet.NormalStyle).Character;
        var letter = new[] { new Paragraph("Dear Jane,", body), new Paragraph("Here is the letter the envelope is for.", body) };
        var options = new EnvelopeOptions
        {
            Delivery = "Jane Smith\n123 Main Street\nSpringfield, IL 62701",
            Return = "A. Sender\n1 Elm Road\nOakville, CA 94000",
        };
        return new TextDocument(Envelopes.AddTo(letter, options, sheet)) { Styles = sheet };
    }

    public static TextDocument Sheet() => Labels.Document(new LabelOptions { Text = "Jane Smith\n123 Main Street\nSpringfield, IL 62701" },
                                                          StyleSheet.CreateDefault(CharacterFormat.Default with { FontFamily = "Arial", FontSize = 11 }));

    /// <summary>What must survive: each paragraph's frame and style, the envelope's page, the sheet's rows and columns.</summary>
    static string Looks(TextDocument d)
    {
        static string Frame(ParagraphFrame? f) => f == null ? "-" :
            FormattableString.Invariant($"{f.Width:0}x{f.Height:0}{(f.ExactHeight ? "!" : "")} {f.HorizontalAnchor}/{f.HorizontalAlign}@{f.X:0} {f.VerticalAnchor}/{f.VerticalAlign}@{f.Y:0}");
        var parts = d.Paragraphs.Where(p => p.Text.Length > 0 && !p.Format.InTable)
            .Select(p => $"{p.Text}:{p.Format.StyleName.ToLowerInvariant()}:{Frame(p.Format.Frame)}").ToList();
        var sections = d.Sections().Select(s => FormattableString.Invariant($"{s.Format.Setup.PageWidth:0}x{s.Format.Setup.PageHeight:0}#{s.Format.PageNumberStart}"));
        var tables = d.Tables().Select(t => FormattableString.Invariant(
            $"{t.RowCount}x{t.ColumnCount} [{string.Join(",", t.Format.ColumnWidths.Select(w => w.ToString("0.#", CultureInfo.InvariantCulture)))}] [{string.Join(",", t.Format.RowHeights.Distinct())}]"));
        return string.Join(" | ", parts) + " || " + string.Join(" ", sections) + " || " + string.Join(" ", tables);
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Envelopes and labels (60)");
        foreach (var (name, document) in new[] { ("envelope", Envelope()), ("labels", Sheet()) })
        {
            var expected = Looks(document);

            var docx = Path.Combine(directory, name + ".docx");
            ExportHelper.ExportToDocx(document, docx, name);
            using (var package = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(package).ToList();
                Check($"{name}.docx: valid", errors.Count == 0, string.Join("; ", errors.Take(3).Select(e => e.Description)));
                var body = package.MainDocumentPart!.Document.Body!;
                if (name == "envelope")
                {
                    var frames = body.Descendants<W.FrameProperties>().ToList();
                    Check("docx: the address's frame as Word's: 7920 x 1980 exact, centred on the page, at the margin's foot", frames.Count == 3 &&
                          frames.All(f => f.Width?.Value == "7920" && f.Height?.Value == 1980 && f.HeightType?.Value == W.HeightRuleValues.Exact &&
                                          f.HorizontalPosition?.Value == W.HorizontalAnchorValues.Page && f.XAlign?.Value == W.HorizontalAlignmentValues.Center &&
                                          f.VerticalPosition?.Value == W.VerticalAnchorValues.Margin && f.YAlign?.Value == W.VerticalAlignmentValues.Bottom),
                          frames.FirstOrDefault()?.OuterXml ?? "none");
                    var styleFrame = package.MainDocumentPart.StyleDefinitionsPart!.Styles!.Elements<W.Style>()
                        .FirstOrDefault(s => s.StyleName?.Val?.Value == Envelopes.AddressStyle)?.StyleParagraphProperties?.FrameProperties;
                    Check("docx: and in the Envelope Address style", styleFrame?.Width?.Value == "7920");
                    var section = body.Descendants<W.SectionProperties>().First();
                    Check("docx: the envelope's section: 13680 x 5940 landscape, pages from 0",
                          section.GetFirstChild<W.PageSize>() is { Width.Value: 13680, Height.Value: 5940 } size && size.Orient?.Value == W.PageOrientationValues.Landscape &&
                          section.GetFirstChild<W.PageNumberType>()?.Start?.Value == 0,
                          section.GetFirstChild<W.PageSize>()?.OuterXml ?? "");
                }
                else
                {
                    var heights = body.Descendants<W.TableRowHeight>().ToList();
                    Check("docx: each row exactly 1440 twips", heights.Count == 10 && heights.All(h => h.Val?.Value == 1440 && h.HeightType?.Value == W.HeightRuleValues.Exact),
                          heights.FirstOrDefault()?.OuterXml ?? "none");
                    var grid = body.Descendants<W.GridColumn>().Select(g => g.Width?.Value).ToList();
                    Check("docx: the grid as Word's: 3780, 180, 3780, 180, 3780", grid.SequenceEqual(new[] { "3780", "180", "3780", "180", "3780" }), string.Join(",", grid));
                }
            }
            var fromDocx = Looks(SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx)));
            Check($"{name}.docx: read back the same", fromDocx == expected, fromDocx == expected ? "" : $"\n      wrote {expected}\n      read  {fromDocx}");

            var rtf = Path.Combine(directory, name + ".rtf");
            ExportHelper.ExportToRtf(document, rtf, name);
            var fromRtf = Looks(SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf)));
            Check($"{name}.rtf: read back the same", fromRtf == expected, fromRtf == expected ? "" : $"\n      wrote {expected}\n      read  {fromRtf}");

            if (name == "labels")
            {
                var odt = Path.Combine(directory, name + ".odt");
                ExportHelper.ExportToOdt(document, odt, name);
                var fromOdt = SharpWriter.Import.OdtImporter.Read(File.ReadAllBytes(odt));
                Check("labels.odt: the rows' exact heights read back", fromOdt.Tables()[0].Format.RowHeights.SequenceEqual(document.Tables()[0].Format.RowHeights),
                      string.Join(",", fromOdt.Tables()[0].Format.RowHeights.Distinct()));
                var html = Model_Html(document);
                Check("labels.html: each row an inch", Regex.Matches(html, @"<tr style=""height:72pt"">").Count == 10);
            }

            var pdf = Path.Combine(directory, name + ".pdf");
            PdfExporter.Export(document, pdf, name);
            var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdf));
            var boxes = Regex.Matches(text, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]")
                .Select(m => $"{double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture):0}x{double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture):0}").ToList();
            var want = name == "envelope" ? new[] { "684x297", "612x792" } : new[] { "612x792" };
            Check($"{name}.pdf: its pages {string.Join(", then ", want)}", boxes.SequenceEqual(want), string.Join(" ", boxes));
        }
        return _failures;
    }

    static string Model_Html(TextDocument document) => HtmlWriter.Page(document);
}
