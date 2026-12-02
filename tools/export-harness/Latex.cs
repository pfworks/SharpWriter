using System.Diagnostics;
using System.Text.RegularExpressions;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// .tex export: documents using everything the format carries, written as
/// LaTeX and — when a TeX engine is given in SHARPWRITER_TECTONIC — compiled,
/// because LaTeX that does not compile is not an export.
/// </summary>
static class Latex
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>A title, headings, maths of every kind, a list, and a table nested in a table.</summary>
    public static TextDocument Maths()
    {
        var styles = StyleSheet.CreateDefault();
        Paragraph Styled(string style, string text) =>
            new Paragraph(text, styles.Get(style)?.Character ?? CharacterFormat.Default).WithFormat(
                (styles.Get(style)?.Paragraph ?? ParagraphFormat.Default) with { StyleName = style });

        var paragraphs = new List<Paragraph>
        {
            Styled("Title", "Notes on Mathematics"),
            Styled("Heading 1", "Equations"),
            new(new[] { new Run("Inline, "), Run.ForEquation(new EquationContent { Latex = Equations.Inline }),
                        new Run(", in a sentence with 100% of the special characters: # $ & _ { } ~ ^ \\.") }),
        };
        foreach (var latex in Equations.Gallery())
            paragraphs.Add(new Paragraph(new[] { Run.ForEquation(new EquationContent { Latex = latex, Display = true }) },
                                         ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center }));
        paragraphs.Add(Styled("Heading 2", "A list"));
        paragraphs.Add(new Paragraph("First").WithFormat(ParagraphFormat.Default with { List = ListKind.Number }));
        paragraphs.Add(new Paragraph("Nested").WithFormat(ParagraphFormat.Default with { List = ListKind.Bullet, ListLevel = 1 }));
        paragraphs.Add(new Paragraph("Second").WithFormat(ParagraphFormat.Default with { List = ListKind.Number }));
        paragraphs.Add(Styled("Quote", "A quotation, set in from both sides."));
        paragraphs.Add(new Paragraph("Before the table."));

        var d = new TextDocument(paragraphs) { Styles = styles };
        d.Insert(d.Length, TableOperations.BuildTable(TableOperations.NextTableId(d), 2, 2));
        var cell = d.Tables()[0].Cell(0, 0)[0];
        d.Replace(d.StartOfParagraph(cell), 0,
                  TableOperations.NestIn(TableOperations.BuildTable(TableOperations.NextTableId(d), 2, 2), d.Paragraphs[cell].Format));
        d.Replace(d.Length, 0, DocumentFragment.FromText("After the table."));
        return d;
    }

    public static int Go(string directory)
    {
        Console.WriteLine("LaTeX export");
        var tectonic = Environment.GetEnvironmentVariable("SHARPWRITER_TECTONIC");
        if (string.IsNullOrEmpty(tectonic) || !File.Exists(tectonic))
        {
            Console.WriteLine("  (no TeX engine in SHARPWRITER_TECTONIC: written and checked, not compiled)");
            tectonic = null;
        }

        var documents = new (string Name, TextDocument Document)[]
        {
            ("latex-maths", Maths()),
            ("latex-formatted", WithRealPictures(ImportRoundTrip.Formatted(floated: true))),
            ("latex-sections", ImportRoundTrip.Sectioned()),
            ("latex-merged", Merged.Document()),
        };

        foreach (var (name, document) in documents)
        {
            var path = Path.Combine(directory, name + ".tex");
            LatexWriter.Export(document, path, name);
            var tex = File.ReadAllText(path);

            var begins = Regex.Matches(tex, @"\\begin\{(\w+\*?)\}").Select(m => m.Groups[1].Value).ToList();
            var ends = Regex.Matches(tex, @"\\end\{(\w+\*?)\}").Select(m => m.Groups[1].Value).ToList();
            var unescaped = Regex.Replace(tex, @"\\[{}]", "");
            Check($"{name}: every \\begin has its \\end, and braces balance",
                  begins.OrderBy(b => b).SequenceEqual(ends.OrderBy(e => e)) &&
                  unescaped.Count(c => c == '{') == unescaped.Count(c => c == '}'),
                  $"{begins.Count} environments");

            if (tectonic == null) continue;
            var (ok, output) = Compile(tectonic, path, directory);
            var pdf = Path.ChangeExtension(path, ".pdf");
            Check($"{name}: compiles", ok && File.Exists(pdf),
                  ok ? $"{new FileInfo(pdf).Length / 1024} KB" : string.Join(" | ", output.Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase) || l.StartsWith("!")).Take(4)));
        }

        var maths = File.ReadAllText(Path.Combine(directory, "latex-maths.tex"));
        Check("maths: the title is \\maketitle's, headings are \\section* and \\subsection*",
              maths.Contains(@"\title{Notes on Mathematics}") && maths.Contains(@"\maketitle") &&
              maths.Contains(@"\section*{Equations}") && maths.Contains(@"\subsection*{A list}"));
        Check("maths: inline maths between dollars, display maths in \\[ \\]",
              maths.Contains("$" + Equations.Inline + "$") && maths.Contains(@"\[ " + Equations.Display + @" \]"));
        Check("maths: special characters escaped",
              maths.Contains(@"100\% of the special characters: \# \$ \& \_ \{ \} \textasciitilde{} \textasciicircum{} \textbackslash{}."));
        Check("maths: a numbered list with a bulleted one inside, and a quote",
              Regex.IsMatch(maths, @"\\begin\{enumerate\}\s*\\item First\s*\\begin\{itemize\}\s*\\item Nested\s*\\end\{itemize\}\s*\\item Second\s*\\end\{enumerate\}") &&
              maths.Contains(@"\begin{quote}"));
        Check("maths: the table, and the table nested in its cell", Regex.Matches(maths, @"\\begin\{tabular\}").Count == 2);

        var formatted = File.ReadAllText(Path.Combine(directory, "latex-formatted.tex"));
        Check("formatted: bold, italic, colour, underline, strike and highlight",
              formatted.Contains(@"\textbf{") && formatted.Contains(@"\textit{") && formatted.Contains(@"\textcolor[HTML]{") &&
              formatted.Contains(@"\uline{") && formatted.Contains(@"\sout{") && formatted.Contains(@"\colorbox[HTML]{"));
        Check("formatted: pictures in the line and floated, as files beside the .tex",
              formatted.Contains(@"\includegraphics[") && formatted.Contains(@"\begin{wrapfigure}") &&
              File.Exists(Path.Combine(directory, "latex-formatted-figure-1.png")));

        var sections = File.ReadAllText(Path.Combine(directory, "latex-sections.tex"));
        Check("sections: page setup per section, columns, page numbering and the header's fields",
              sections.Contains(@"\newgeometry{") && sections.Contains(@"\begin{multicols}") &&
              sections.Contains(@"\setcounter{page}{") && sections.Contains(@"\fancyhead") && sections.Contains(@"\thepage"));

        var merged = File.ReadAllText(Path.Combine(directory, "latex-merged.tex"));
        Check("merged: \\multicolumn, \\multirow and a shaded header row",
              merged.Contains(@"\multicolumn{") && merged.Contains(@"\multirow{") && merged.Contains(@"\rowcolor[HTML]{"));

        // ---- and back: each .tex read by the importer, against the document it came from ----
        Console.WriteLine("LaTeX import, of what was exported");
        foreach (var (name, original) in documents)
        {
            var back = SharpWriter.Import.LatexImporter.Load(Path.Combine(directory, name + ".tex"));
            string Texts(TextDocument d) => string.Join(" | ", d.Paragraphs.Where(p => !p.Format.InTable && p.Text.Trim(Run.ObjectReplacement).Length > 0)
                                                                     .Select(p => p.Text.Replace(TextDocument.LineBreak, '/')));
            Check($"{name}: the same paragraphs of text, outside tables", Texts(back) == Texts(original),
                  Texts(back) == Texts(original) ? "" : $"was: {Texts(original)}\n          now: {Texts(back)}");

            var styles = (Func<TextDocument, string>)(d => string.Join(",", d.Paragraphs.Where(p => p.Format.StyleName != StyleSheet.NormalStyle).Select(p => p.Format.StyleName)));
            Check($"{name}: the same styles", styles(back) == styles(original), $"was {styles(original)}; now {styles(back)}");

            var lists = (Func<TextDocument, string>)(d => string.Join(",", d.Paragraphs.Where(p => p.Format.IsList).Select(p => $"{p.Format.List}{p.Format.ListLevel}")));
            Check($"{name}: the same lists", lists(back) == lists(original), $"was {lists(original)}; now {lists(back)}");

            var equations = (Func<TextDocument, string>)(d => string.Join(" ;; ", d.Equations().Select(e => (e.Equation.Display ? "D:" : "I:") + e.Equation.Latex)));
            Check($"{name}: the same equations, inline and display", equations(back) == equations(original),
                  equations(back) == equations(original) ? $"{back.Equations().Count()}" : $"now {equations(back)}");

            var tables = (Func<TextDocument, string>)(d => string.Join(",", d.AllTables().Select(t => $"{t.Depth}:{t.RowCount}x{t.ColumnCount}h{t.Format.HeaderRows}")));
            Check($"{name}: the same tables, nested ones included", tables(back) == tables(original), $"was {tables(original)}; now {tables(back)}");

            var cells = (Func<TextDocument, string>)(d => string.Join(",", d.AllTables().SelectMany(t =>
                Enumerable.Range(0, t.RowCount).SelectMany(r => Enumerable.Range(0, t.ColumnCount).Select(c => t.CellAt(r, c)!))
                    .Distinct().Select(o => $"{o.Row}{o.Column}:{o.RowSpan}x{o.ColumnSpan}={string.Concat(t.Cell(o.Row, o.Column).Select(i => d.Paragraphs[i].Text))}"))));
            Check($"{name}: the same cells, spans and text", cells(back) == cells(original), $"was {cells(original)}\n          now {cells(back)}");

            var pictures = (Func<TextDocument, string>)(d => string.Join(",", d.Images().Select(i => $"{i.Image.Wrap}{Math.Round(i.Image.Width)}x{Math.Round(i.Image.Height)}")));
            Check($"{name}: the same pictures, sizes and wraps", pictures(back) == pictures(original), $"was {pictures(original)}; now {pictures(back)}");

            var formatting = (Func<TextDocument, string>)(d => string.Join(",", d.Paragraphs.SelectMany(p => p.Runs).Where(r => !r.IsObject && r.Text.Trim().Length > 0)
                .Select(r => $"{(r.Format.Bold ? "b" : "")}{(r.Format.Italic ? "i" : "")}{(r.Format.Underline ? "u" : "")}{(r.Format.Strikethrough ? "s" : "")}{r.Format.Foreground}{r.Format.Highlight}")
                .Where(s => s.Length > 0)));
            Check($"{name}: the same bold, italic, underline, strike, colours", formatting(back) == formatting(original),
                  $"was {formatting(original)}; now {formatting(back)}");

            var alignment = (Func<TextDocument, string>)(d => string.Join(",", d.Paragraphs.Where(p => !p.Format.InTable && p.Length > 0).Select(p => p.Format.Alignment.ToString()[0])));
            Check($"{name}: the same alignment", alignment(back) == alignment(original), $"was {alignment(original)}; now {alignment(back)}");

            // The paper is the document's in LaTeX: only the first section's is compared.
            var sectionsOf = (Func<TextDocument, string>)(d => string.Join(" ; ", d.Sections().Select(s =>
                (s.Index == 0 ? $"{s.Setup.Paper.Name}/{s.Setup.Orientation}/" : "") +
                $"{s.Setup.MarginLeft:0}/{s.Setup.Columns}/{s.Format.PageNumberStart}/{s.Format.PageNumberFormat}/{s.Header.Left}{s.Header.Center}{s.Footer.Center}{s.Footer.Right}")));
            Check($"{name}: the same sections, pages, columns, numbering and furniture", sectionsOf(back) == sectionsOf(original),
                  $"was {sectionsOf(original)}\n          now {sectionsOf(back)}");
        }

        return _failures;
    }

    /// <summary>
    /// The round-trip document's pictures are a PNG header only, which byte
    /// comparison needs and TeX rightly refuses: here each becomes a real
    /// picture, a striped block drawn with Skia, at the same size and wrap.
    /// </summary>
    static TextDocument WithRealPictures(TextDocument document)
    {
        using var bitmap = new SkiaSharp.SKBitmap(64, 32);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        {
            canvas.Clear(SkiaSharp.SKColors.SteelBlue);
            using var paint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Orange };
            for (var x = 0; x < 64; x += 16) canvas.DrawRect(x, 0, 8, 32, paint);
        }
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var png = Convert.ToBase64String(data.ToArray());

        var paragraphs = document.Paragraphs.Select(p => p.Runs.Any(r => r.IsImage)
            ? new Paragraph(p.Runs.Select(r => r.Image is { } image ? r.WithImage(image with { Data = png, PixelWidth = 64, PixelHeight = 32 }) : r).ToList(), p.Format)
            : p);
        return new TextDocument(paragraphs) { Styles = document.Styles, FinalSection = document.FinalSection };
    }

    /// <summary>Compiles a .tex with Tectonic into the same directory; true when it succeeds.</summary>
    public static (bool Ok, List<string> Output) Compile(string tectonic, string tex, string outdir)
    {
        var start = new ProcessStartInfo(tectonic)
        {
            WorkingDirectory = outdir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "-X", "compile", tex, "--outdir", outdir }) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var output = new List<string>();
        process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.Add(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.Add(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(300000)) { process.Kill(); output.Add("timed out"); return (false, output); }
        process.WaitForExit();
        return (process.ExitCode == 0, output);
    }
}
