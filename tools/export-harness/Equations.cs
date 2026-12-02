using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>Equations in each export format.</summary>
static class Equations
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    public const string Inline = @"e^{i\pi} + 1 = 0";
    public const string Display = @"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}";

    /// <summary>A sentence with an inline equation, then a display equation in a centred paragraph of its own.</summary>
    public static TextDocument Sample() => new(new[]
    {
        new Paragraph(new[]
        {
            new Run("Euler's identity, "),
            Run.ForEquation(new EquationContent { Latex = Inline }),
            new Run(", and the quadratic formula:"),
        }),
        new Paragraph(new[] { Run.ForEquation(new EquationContent { Latex = Display, Display = true }) },
                      ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center }),
        new Paragraph("After the maths."),
    });

    /// <summary>The palette's structures and the commoner things beyond it: each a construct Word has.</summary>
    public static List<string> Gallery() => new()
    {
        @"\frac{a}{b}", @"\sqrt{x}", @"\sqrt[n]{x}", @"x^{n}", @"x_{i}", @"x_{i}^{2}", @"\sum_{i=1}^{n} i^2",
        @"\prod_{k=1}^{n} k", @"\int_{a}^{b} f(x)\,dx", @"\iint_D f", @"\oint_C F \cdot dr", @"\lim_{x \to \infty} \frac{1}{x} = 0",
        @"\left( \frac{a}{b} \right)", @"\left[ x \right]", @"\left\{ x \right\}", @"\left| x \right|", @"\binom{n}{k}",
        @"\begin{pmatrix} a & b \\ c & d \end{pmatrix}", @"\begin{bmatrix} 1 & 0 \\ 0 & 1 \end{bmatrix}",
        @"\begin{vmatrix} a & b \\ c & d \end{vmatrix}", @"f(x) = \begin{cases} 0 & x < 0 \\ 1 & x \geq 0 \end{cases}",
        @"\begin{aligned} a &= b + c \\ &= d \end{aligned}", @"\bar{x} + \hat{y} + \vec{v} + \dot{x} + \tilde{z}",
        @"\overline{AB} = \underline{x}", @"\sin^2 x + \cos^2 x = 1", @"\log_2 n", @"\operatorname{tr} A",
        @"x \in \mathbb{R}", @"\mathbf{v} \cdot \mathbf{w}", @"\mathcal{L}", @"\text{if } x > 0", @"\alpha \beta \Gamma \Omega",
        @"\leq \geq \neq \approx \equiv \to \Rightarrow \forall \exists \infty \partial \nabla",
        @"f'(x) = \lim_{h \to 0} \frac{f(x+h) - f(x)}{h}", @"e^{i\pi} + 1 = 0", @"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}",
    };

    /// <summary>Two LaTeX sources that make the same Word equation.</summary>
    static bool Same(string a, string b) =>
        OmmlWriter.ToOfficeMath(new EquationContent { Latex = a }, CharacterFormat.Default)?.OuterXml is { } x &&
        x == OmmlWriter.ToOfficeMath(new EquationContent { Latex = b }, CharacterFormat.Default)?.OuterXml;

    /// <summary>Everyday amsmath that CSharpMath lacks, each of which must typeset once translated (MathLatex).</summary>
    public static readonly string[] Translated =
    {
        @"\tfrac{1}{2}", @"\dfrac{1}{2}", @"\cfrac{1}{2}", @"\tbinom{n}{k}", @"\dbinom{n}{k}", @"\lvert x \rvert", @"\lVert x \rVert",
        @"\left\lvert x \right\rvert", @"P \implies Q", @"\boldsymbol{x}", @"\bm{x}", @"\operatorname*{argmax}_x f",
        @"\underbrace{a+b}_{n}", @"\overbrace{a+b}^{n}", @"\overset{!}{=}", @"\underset{x}{\max}", @"\stackrel{?}{=}", @"\xrightarrow{f}",
        @"a \equiv b \pmod{n}", @"a \bmod n", @"a \mod n", @"\lnot p", @"\mathscr{L}", @"x^{\prime}", @"\big( x \big)", @"\Big[ x \Big]",
        @"\bigg\{ x \bigg\}", @"\bigl( x \bigr)", @"\textbf{x}", @"\textit{x}", @"\overleftarrow{x}", @"a \not= b", @"\smallint",
        @"\begin{smallmatrix} a & b \end{smallmatrix}", @"\begin{gathered} a \\ b \end{gathered}", @"\sum_{\substack{i<n \\ i \ne 2}} i",
        @"x\phantom{y}", @"\textcolor{red}{x}", @"\boxed{x = 1}", @"\cancel{x}",
    };

    public static int Go(string directory)
    {
        Console.WriteLine("Equations");

        var refused = Translated.Where(l => EquationRenderer.ErrorIn(l) != null).ToList();
        Check($"all {Translated.Length} everyday commands CSharpMath lacks typeset once translated", refused.Count == 0,
              string.Join(" ;; ", refused.Select(l => $"{l}: {EquationRenderer.ErrorIn(l)!.Split('\n')[0]}")));
        var notWord = Translated.Where(l => OmmlWriter.ToOfficeMath(new EquationContent { Latex = l }, CharacterFormat.Default) == null).ToList();
        Check("and all become Word equations", notWord.Count == 0, string.Join(" ;; ", notWord));
        var document = Sample();

        var pdf = Path.Combine(directory, "equations.pdf");
        ExportHelper.ExportToPdf(document, pdf, "equations");
        Check("pdf: written with its equations", new FileInfo(pdf).Length > 2000);

        var pdfText = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdf));
        Check("pdf: the equations are vector paths, not pictures",
              !System.Text.RegularExpressions.Regex.IsMatch(pdfText, @"/Subtype\s*/Image"));

        var docx = Path.Combine(directory, "equations.docx");
        ExportHelper.ExportToDocx(document, docx, "equations");
        using (var package = WordprocessingDocument.Open(docx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check("docx: valid Open XML", errors.Count == 0, string.Join(" | ", errors.Take(3).Select(e => e.Description)));
            var xml = package.MainDocumentPart!.Document.OuterXml;
            Check("docx: no object-replacement character reaches the text", !xml.Contains('￼'));

            var body = package.MainDocumentPart.Document.Body!;
            var paragraphs = body.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().ToList();
            Check("docx: the inline equation is a Word equation in its sentence (m:oMath)",
                  paragraphs[0].Elements<DocumentFormat.OpenXml.Math.OfficeMath>().Count() == 1 &&
                  paragraphs[0].Descendants<DocumentFormat.OpenXml.Math.Superscript>().Any());
            Check("docx: the display one is Word's display maths (m:oMathPara), with its fraction, root and scripts",
                  paragraphs[1].Elements<DocumentFormat.OpenXml.Math.Paragraph>().Count() == 1 &&
                  paragraphs[1].Descendants<DocumentFormat.OpenXml.Math.Fraction>().Any() &&
                  paragraphs[1].Descendants<DocumentFormat.OpenXml.Math.Radical>().Any());
            Check("docx: no pictures were needed", !body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Drawing>().Any());
        }

        // Everything the palette offers, and more, as Word equations that validate.
        var gallery = Gallery();
        var galleryDocx = Path.Combine(directory, "equation-gallery.docx");
        var galleryDocument = new TextDocument(gallery.Select(latex =>
            new Paragraph(new[] { Run.ForEquation(new EquationContent { Latex = latex, Display = true }) },
                          ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center })));
        ExportHelper.ExportToDocx(galleryDocument, galleryDocx, "gallery");
        using (var package = WordprocessingDocument.Open(galleryDocx, false))
        {
            var errors = new OpenXmlValidator().Validate(package).ToList();
            Check($"docx: {gallery.Count} kinds of equation are all valid Word equations", errors.Count == 0,
                  string.Join(" | ", errors.Take(3).Select(e => $"{e.Path?.XPath}: {e.Description}")));
            var body = package.MainDocumentPart!.Document.Body!;
            var asPictures = body.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>()
                .Select((p, i) => (p, i)).Where(x => x.p.Descendants<DocumentFormat.OpenXml.Wordprocessing.Drawing>().Any())
                .Select(x => gallery[x.i]).ToList();
            Check("docx: and none of them fell back to a picture", asPictures.Count == 0, string.Join(" ; ", asPictures));
        }

        // Word's equations back to LaTeX: each gallery equation, through OMML and
        // back, must make the same OMML again — the same equation, however the
        // LaTeX happens to be spelled the second time.
        var drifted = new List<string>();
        foreach (var latex in gallery)
        {
            var first = OmmlWriter.ToOfficeMath(new EquationContent { Latex = latex }, CharacterFormat.Default);
            var again = first == null ? null : SharpWriter.Import.OmmlReader.ToLatex(first);
            var second = again == null ? null : OmmlWriter.ToOfficeMath(new EquationContent { Latex = again }, CharacterFormat.Default);
            if (first == null || second == null || first.OuterXml != second.OuterXml) drifted.Add($"{latex}  ->  {again ?? "(none)"}");
        }
        Check($"docx: all {gallery.Count} come back from Word's form as the same equation", drifted.Count == 0,
              string.Join(" ;; ", drifted.Take(4)));

        // And as a file: the sentence and the display equation, where they were.
        var back = SharpWriter.Import.DocxImporter.Read(File.ReadAllBytes(docx));
        var equations = back.Equations().ToList();
        var display = equations.FirstOrDefault(e => e.Equation.Display);
        Check("docx: read back, the inline equation is in its sentence and the display one alone, centred",
              equations.Count == 2 && !equations[0].Equation.Display &&
              back.Paragraphs[0].Text.StartsWith("Euler's identity, ") &&
              display.Equation != null && back.Paragraphs[1].Runs.Count == 1 &&
              back.Paragraphs[1].Format.Alignment == ParagraphAlignment.Center,
              string.Join(" | ", equations.Select(e => $"{(e.Equation.Display ? "D" : "I")}:{e.Equation.Latex}")));
        Check("docx: with the same maths", equations.Count == 2 &&
              Same(equations[0].Equation.Latex, Inline) && Same(display.Equation?.Latex ?? "", Display),
              string.Join(" | ", equations.Select(e => e.Equation.Latex)));

        var rtf = Path.Combine(directory, "equations.rtf");
        ExportHelper.ExportToRtf(document, rtf, "equations");
        var rtfText = File.ReadAllText(rtf);
        Check("rtf: no object-replacement character reaches the text", !rtfText.Contains(@"敓2") && !rtfText.Contains('￼'));
        Check("rtf: each equation is its LaTeX, ignorable, then a picture any reader shows",
              rtfText.Contains(@"{\*\swequation e^\{i\\pi\} + 1 = 0}") &&
              System.Text.RegularExpressions.Regex.Matches(rtfText, @"\{\\\*\\swequation").Count == 2 &&
              rtfText.Contains(@"\swdisplay ") && System.Text.RegularExpressions.Regex.Matches(rtfText, @"\\pict").Count == 2);

        var rtfBack = SharpWriter.Import.RtfImporter.Read(File.ReadAllBytes(rtf));
        var rtfEquations = rtfBack.Equations().ToList();
        Check("rtf: read back, the equations come back as equations, not pictures, with their LaTeX and style",
              rtfEquations.Count == 2 && !rtfBack.Images().Any() &&
              rtfEquations[0].Equation == new EquationContent { Latex = Inline } &&
              rtfEquations[1].Equation == new EquationContent { Latex = Display, Display = true } &&
              rtfBack.Paragraphs[0].Text.StartsWith("Euler's identity, "),
              string.Join(" | ", rtfEquations.Select(e => $"{(e.Equation.Display ? "D" : "I")}:{e.Equation.Latex}")) + $", pictures {rtfBack.Images().Count()}");

        // The document is unchanged by being exported.
        Check("exporting leaves the document's equations as equations", document.Equations().Count() == 2);
        return _failures;
    }
}
