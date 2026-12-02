using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>Exports a document with a floated picture and inspects the result.</summary>
static class Float
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>A 2x2 PNG, built by hand so this needs no Avalonia.</summary>
    internal static ImageContent TinyPng()
    {
        // A minimal valid PNG: 2x2, 8-bit RGB.
        byte[] bytes =
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02,
            0x08, 0x02, 0x00, 0x00, 0x00, 0xFD, 0xD4, 0x9A,
            0x73, 0x00, 0x00, 0x00, 0x16, 0x49, 0x44, 0x41,
            0x54, 0x78, 0x9C, 0x63, 0xFC, 0xCF, 0xC0, 0xF0,
            0x9F, 0x81, 0xE1, 0x3F, 0x00, 0x15, 0xC6, 0x03,
            0xFA, 0x5E, 0x5E, 0x3A, 0x1B, 0x00, 0x00, 0x00,
            0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60,
            0x82,
        };

        return new ImageContent
        {
            Data = Convert.ToBase64String(bytes),
            Format = "png",
            PixelWidth = 2,
            PixelHeight = 2,
            Width = 72,
            Height = 54,
            AltText = "a test picture",
        };
    }

    public static int Go(string directory)
    {
        Directory.CreateDirectory(directory);

        const string body =
            "The quick brown fox jumps over the lazy dog and keeps running well past " +
            "the edge of the column so that this paragraph certainly wraps.";

        foreach (var wrap in new[] { ImageWrap.None, ImageWrap.Left, ImageWrap.Right })
        {
            Console.WriteLine($"Wrap = {wrap}");

            var picture = TinyPng() with { Wrap = wrap };
            var document = new TextDocument(new[]
            {
                new Paragraph(new[] { Run.ForImage(picture), new Run(body) }, new ParagraphFormat()),
                new Paragraph(new[] { new Run(body) }, new ParagraphFormat()),
            });

            var docx = Path.Combine(directory, $"float-{wrap}.docx");
            var pdf = Path.Combine(directory, $"float-{wrap}.pdf");
            var rtf = Path.Combine(directory, $"float-{wrap}.rtf");

            ExportHelper.ExportToDocx(document, docx, "float test");
            ExportHelper.ExportToPdf(document, pdf, "float test");
            ExportHelper.ExportToRtf(document, rtf, "float test");

            // DOCX must be schema-valid: child order inside the anchor is
            // fixed, and getting it wrong is what Word reports as corrupt.
            using (var package = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(package).ToList();
                Check($"{wrap}: DOCX is schema-valid", errors.Count == 0,
                      errors.Count == 0 ? "" : string.Join(" | ", errors.Take(3).Select(e => e.Description)));

                var xml = package.MainDocumentPart!.Document.OuterXml;

                if (wrap == ImageWrap.None)
                {
                    Check("None: emitted as wp:inline",
                          xml.Contains("<wp:inline", StringComparison.Ordinal) &&
                          !xml.Contains("<wp:anchor", StringComparison.Ordinal));
                }
                else
                {
                    Check($"{wrap}: emitted as wp:anchor",
                          xml.Contains("<wp:anchor", StringComparison.Ordinal) &&
                          !xml.Contains("<wp:inline", StringComparison.Ordinal));

                    Check($"{wrap}: square text wrapping",
                          xml.Contains("<wp:wrapSquare", StringComparison.Ordinal));

                    var side = wrap == ImageWrap.Left ? "left" : "right";
                    Check($"{wrap}: anchored to the {side} of the column",
                          xml.Contains($"<wp:align>{side}</wp:align>", StringComparison.Ordinal),
                          Extract(xml, "<wp:align>", "</wp:align>"));

                    var flows = wrap == ImageWrap.Left ? "right" : "left";
                    Check($"{wrap}: text flows on the {flows}",
                          xml.Contains($"wrapText=\"{flows}\"", StringComparison.Ordinal),
                          Extract(xml, "wrapText=\"", "\""));
                }

                Check($"{wrap}: the picture part is present",
                      package.MainDocumentPart.ImageParts.Any());
            }

            Check($"{wrap}: PDF written", new FileInfo(pdf).Length > 500,
                  $"{new FileInfo(pdf).Length} bytes");

            // A valid PDF starts with a version header and ends with EOF.
            var head = File.ReadAllBytes(pdf).Take(8).ToArray();
            Check($"{wrap}: PDF header", Encoding.ASCII.GetString(head).StartsWith("%PDF-"),
                  Encoding.ASCII.GetString(head).Trim());

            var rtfText = File.ReadAllText(rtf);
            Check($"{wrap}: RTF holds the picture", rtfText.Contains("\\pict", StringComparison.Ordinal));

            // A float is a shape wrapped square and aligned to its side; an
            // inline picture is a bare \pict. (Word itself was checked to read
            // these as floating when they were written: see FEATURES.md 7.2.)
            var shape = rtfText.Contains("{\\shp{\\*\\shpinst", StringComparison.Ordinal);
            var posh = wrap == ImageWrap.Left ? "{\\sp{\\sn posh}{\\sv 1}}" : "{\\sp{\\sn posh}{\\sv 3}}";
            Check($"{wrap}: RTF {(wrap == ImageWrap.None ? "keeps the picture in the line" : "floats it as a square-wrapped shape on its side")}",
                  wrap == ImageWrap.None
                      ? !shape
                      : shape && rtfText.Contains(wrap == ImageWrap.Left ? "\\shpwr2\\shpwrk2" : "\\shpwr2\\shpwrk1", StringComparison.Ordinal) && rtfText.Contains(posh, StringComparison.Ordinal));
            Check($"{wrap}: RTF braces balance",
                  rtfText.Count(c => c == '{') == rtfText.Count(c => c == '}'),
                  $"{{ {rtfText.Count(c => c == '{')} vs }} {rtfText.Count(c => c == '}')}");
        }

        // Tight and through: a triangle with transparency around it, so the
        // wrap polygon follows a real outline.
        foreach (var style in new[] { ImageWrapStyle.Tight, ImageWrapStyle.Through })
        {
            Console.WriteLine($"Wrap = Left, {style}");

            var picture = TriangleImage() with { Wrap = ImageWrap.Left, WrapStyle = style };
            var document = new TextDocument(new[]
            {
                new Paragraph(new[] { Run.ForImage(picture), new Run(body) }, new ParagraphFormat()),
                new Paragraph(new[] { new Run(body) }, new ParagraphFormat()),
            });

            var docx = Path.Combine(directory, $"float-{style}.docx");
            var rtf = Path.Combine(directory, $"float-{style}.rtf");
            ExportHelper.ExportToDocx(document, docx, "float test");
            ExportHelper.ExportToRtf(document, rtf, "float test");

            var element = style == ImageWrapStyle.Tight ? "wrapTight" : "wrapThrough";
            using (var package = WordprocessingDocument.Open(docx, false))
            {
                var errors = new OpenXmlValidator().Validate(package).ToList();
                Check($"{style}: DOCX is schema-valid", errors.Count == 0,
                      errors.Count == 0 ? "" : string.Join(" | ", errors.Take(3).Select(e => e.Description)));

                var xml = package.MainDocumentPart!.Document.OuterXml;
                var points = System.Text.RegularExpressions.Regex.Matches(xml, "<wp:lineTo ").Count;
                Check($"{style}: wp:{element}, with a polygon following the outline",
                      xml.Contains($"<wp:{element} wrapText=\"right\"", StringComparison.Ordinal) &&
                      xml.Contains("<wp:wrapPolygon", StringComparison.Ordinal) && points > 8,
                      $"{points} points");
            }

            var rtfText = File.ReadAllText(rtf);
            Check($"{style}: RTF shape wrapped {(style == ImageWrapStyle.Tight ? "\\shpwr4" : "\\shpwr5")}, with its polygon",
                  rtfText.Contains(style == ImageWrapStyle.Tight ? "\\shpwr4\\shpwrk2" : "\\shpwr5\\shpwrk2", StringComparison.Ordinal) &&
                  rtfText.Contains("{\\sp{\\sn pWrapPolygonVertices}{\\sv 8;", StringComparison.Ordinal));

            foreach (var (file, read) in new (string, Func<string, TextDocument>)[]
                     {
                         (docx, p => SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(p))),
                         (rtf, p => SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(p))),
                     })
            {
                var back = read(file).Paragraphs.SelectMany(p => p.Runs).First(r => r.IsImage).Image!;
                Check($"{style}: {Path.GetExtension(file)} reads back as {style}, on the left",
                      back.WrapStyle == style && back.Wrap == ImageWrap.Left, $"{back.Wrap}, {back.WrapStyle}");
            }
        }

        // PDF pictures (9.5): one inline mid-sentence, a float with the short
        // paragraphs after it beside it, and a table cell holding one of each.
        {
            Console.WriteLine("PDF pictures");
            var inline = TriangleImage() with { Width = 24, Height = 24 };
            var floatLeft = TriangleImage() with { Width = 110, Height = 110, Wrap = ImageWrap.Left };
            var paragraphs = new List<Paragraph>
            {
                new(new[] { new Run("A picture "), Run.ForImage(inline), new Run(" sits in the middle of this sentence, on its line.") }, new ParagraphFormat()),
                new(new[] { Run.ForImage(floatLeft), new Run("Floated left. The paragraphs after this one sit beside the picture too.") }, new ParagraphFormat()),
            };
            for (var i = 1; i <= 6; i++) paragraphs.Add(new Paragraph($"Short paragraph {i}, beside the picture until its foot."));
            paragraphs.Add(new Paragraph("Below the picture, across the whole width again. " + body));
            var document = new TextDocument(paragraphs);
            document.Insert(document.Length, TableOperations.BuildTable(1, 1, 2));
            var at = document.StartOfParagraph(document.Tables()[0].Cell(0, 0)[0]);
            document.Replace(at, 0, new DocumentFragment(new[]
            {
                new Paragraph(new[] { Run.ForImage(TriangleImage() with { Width = 40, Height = 40, Wrap = ImageWrap.Right }),
                                      new Run("A cell with a floated picture, and an inline one: "), Run.ForImage(inline), new Run(" there.") },
                              document.Paragraphs[document.Locate(at).Index].Format),
            }));

            var pdf = Path.Combine(directory, "pictures.pdf");
            string? failure = null;
            try { ExportHelper.ExportToPdf(document, pdf, "pictures"); }
            catch (Exception e) { failure = e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
            Check("PDF with inline, floated and in-cell pictures is written", failure == null, failure ?? pdf);

            // Each placed picture is drawn (before 9.5 the cell's two were
            // dropped): the same picture is stored once and drawn where it goes,
            // so count the pages' drawings of image objects (Skia names one
            // after its object: /X5 is object 5).
            var images = 0;
            if (failure == null && SharpWriter.Pdf.PdfFile.Read(File.ReadAllBytes(pdf)) is { } file)
            {
                var stored = file.Objects.Where(o => System.Text.RegularExpressions.Regex.IsMatch(o.Value.Body, @"/Subtype\s*/Image\b"))
                                 .Select(o => o.Key).ToHashSet();
                foreach (var (number, entry) in file.Objects)
                    if (!stored.Contains(number) && entry.Decoded() is { } content)
                        images += System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(content), @"/X(\d+)\s+Do\b")
                                        .Count(m => stored.Contains(int.Parse(m.Groups[1].Value)));
            }
            Check("every picture is in the PDF, the cell's included", images >= 4, $"{images} pictures drawn");
        }

        // Nested tables (9.7): a table in a cell, and one in a cell of that,
        // through DOCX and back — every paragraph's text and depth the same.
        {
            Console.WriteLine("Nested tables");
            var nested = TextDocument.FromText("Before");
            nested.Insert(nested.Length, TableOperations.BuildTable(TableOperations.NextTableId(nested), 2, 2));
            var outerCell = nested.Tables()[0].Cell(0, 0)[0];
            nested.Replace(nested.StartOfParagraph(outerCell), 0, DocumentFragment.FromText("Under the inner table"));
            nested.Replace(nested.StartOfParagraph(outerCell), 0,
                TableOperations.NestIn(TableOperations.BuildTable(TableOperations.NextTableId(nested), 2, 2), nested.Paragraphs[outerCell].Format));
            var innerCell = nested.AllTables().Single(t => t.Depth == 1).Cell(1, 1)[0];
            nested.Replace(nested.StartOfParagraph(innerCell), 0,
                TableOperations.NestIn(TableOperations.BuildTable(TableOperations.NextTableId(nested), 1, 2), nested.Paragraphs[innerCell].Format));
            var deepest = nested.AllTables().Single(t => t.Depth == 2);
            nested.Replace(nested.StartOfParagraph(deepest.Cell(0, 1)[0]), 0, DocumentFragment.FromText("three deep"));
            nested.Replace(nested.Length, 0, DocumentFragment.FromText("After"));

            string Shape(TextDocument d) => string.Join(" | ", d.Paragraphs.Select(p => $"{p.Format.TableDepth}:{p.Text}"));

            foreach (var extension in new[] { "docx", "rtf" })
            {
                var path = Path.Combine(directory, $"nested.{extension}");
                if (extension == "rtf")
                {
                    ExportHelper.ExportToRtf(nested, path, "nested");
                    var rtf = File.ReadAllText(path);
                    Check("rtf: nested cells end \\nestcell, at \\itap2 and \\itap3, rows in \\nesttableprops",
                          rtf.Contains(@"\itap2") && rtf.Contains(@"\itap3") && rtf.Contains(@"\nestcell") &&
                          rtf.Contains(@"{\*\nesttableprops\trowd") && rtf.Contains(@"\nestrow}"));
                    // Word (checked, 2026-10-13) reads a bare \intbl as the body's
                    // table, and wants each nested row's definition in a paragraph
                    // of its own level.
                    Check("rtf: nested runs restate their level, rows end in a paragraph of their level, as Word writes them",
                          System.Text.RegularExpressions.Regex.IsMatch(rtf, @"\\plain\\intbl\\itap3\\f\d+\\fs\d+\\cf\d+ three deep") &&
                          rtf.Contains(@"\pard\intbl\itap2{{\*\nesttableprops") && rtf.Contains(@"\nestcell{\nonesttables\par }"));
                    Check("rtf: braces balance", rtf.Count(c => c == '{') == rtf.Count(c => c == '}'));
                }
                else ExportHelper.ExportToDocx(nested, path, "nested");

                if (extension == "docx")
                using (var package = WordprocessingDocument.Open(path, false))
                {
                    var errors = new OpenXmlValidator().Validate(package).ToList();
                    Check($"{extension}: nested tables are valid Open XML", errors.Count == 0,
                          string.Join(" | ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
                    var depth = package.MainDocumentPart!.Document.Descendants<DocumentFormat.OpenXml.Wordprocessing.Table>()
                        .Max(t => t.Ancestors<DocumentFormat.OpenXml.Wordprocessing.Table>().Count());
                    Check($"{extension}: written as w:tbl inside w:tc, three deep", depth == 2, $"deepest has {depth} tables around it");
                }

                var back = extension == "docx"
                    ? SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(path))
                    : SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(path));
                Check($"{extension}: read back, the same tables at the same depths", back.AllTables().Select(t => t.Depth).SequenceEqual(nested.AllTables().Select(t => t.Depth)),
                      string.Join(",", back.AllTables().Select(t => t.Depth)));
                Check($"{extension}: and every paragraph at its depth with its text", Shape(back) == Shape(nested),
                      Shape(back) == Shape(nested) ? "" : $"{Shape(nested)}  ->  {Shape(back)}");
            }

            // PDF: tables inside cells, drawn as tables (for looking at).
            var nestedPdf = Path.Combine(directory, "nested.pdf");
            string? pdfFailure = null;
            try { ExportHelper.ExportToPdf(nested, nestedPdf, "nested"); }
            catch (Exception e) { pdfFailure = e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
            Check("pdf: nested tables are written", pdfFailure == null, pdfFailure ?? nestedPdf);
        }

        // A picture floated inside a table cell stays floated, and in its cell.
        {
            Console.WriteLine("Floated in a table cell");
            var celled = TextDocument.FromText("Before");
            celled.Insert(celled.Length, TableOperations.BuildTable(1, 1, 2));
            var at = celled.StartOfParagraph(celled.Tables()[0].Cell(0, 0)[0]);
            celled.Replace(at, 0, new DocumentFragment(new[]
            {
                new Paragraph(new[] { Run.ForImage(TriangleImage() with { Wrap = ImageWrap.Right, WrapStyle = ImageWrapStyle.Tight }), new Run(body) },
                              celled.Paragraphs[celled.Locate(at).Index].Format),
            }));

            foreach (var extension in new[] { "docx", "rtf" })
            {
                var path = Path.Combine(directory, $"float-in-cell.{extension}");
                if (extension == "docx") ExportHelper.ExportToDocx(celled, path, "cell float");
                else ExportHelper.ExportToRtf(celled, path, "cell float");

                var back = extension == "docx"
                    ? SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(path))
                    : SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(path));
                var holder = back.Paragraphs.FirstOrDefault(p => p.Runs.Any(r => r.IsImage));
                var image = holder?.Runs.First(r => r.IsImage).Image;
                Check($"{extension}: still floated right, tight, in the cell",
                      holder is { Format.InTable: true } && image is { Wrap: ImageWrap.Right, WrapStyle: ImageWrapStyle.Tight },
                      holder == null ? "no picture" : $"in table {holder.Format.InTable}, {image!.Wrap}, {image.WrapStyle}");
            }
        }

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "ALL EXPORT CHECKS PASSED" : $"{_failures} FAILED");
        return _failures;
    }

    /// <summary>A 100 × 100 PNG: an opaque right triangle, transparent elsewhere.</summary>
    static ImageContent TriangleImage()
    {
        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(100, 100, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul));
        for (var y = 0; y < 100; y++)
            for (var x = 0; x < 100; x++)
                bitmap.SetPixel(x, y, x <= y ? new SkiaSharp.SKColor(30, 90, 200) : SkiaSharp.SKColors.Transparent);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return new ImageContent
        {
            Data = Convert.ToBase64String(data.ToArray()),
            Format = "png",
            PixelWidth = 100, PixelHeight = 100,
            Width = 72, Height = 72,
            AltText = "a triangle",
        };
    }

    static string Extract(string text, string from, string to)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        if (start < 0) return "(absent)";
        start += from.Length;

        var end = text.IndexOf(to, start, StringComparison.Ordinal);
        return end < 0 ? "(unterminated)" : text[start..end];
    }
}
