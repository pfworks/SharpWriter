using DocumentFormat.OpenXml;
using SharpWriter.Import;
using M = DocumentFormat.OpenXml.Math;

namespace SharpWriter.Tests;

/// <summary>Word's equations (OMML) as LaTeX, from OMML written the way Word writes it.</summary>
public class OmmlReaderTests
{
    private const string Ns = "xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"";

    private static string Latex(string inner) => OmmlReader.ToLatex(new M.OfficeMath($"<m:oMath {Ns}>{inner}</m:oMath>"));

    private static string R(string text) => $"<m:r><m:t>{text}</m:t></m:r>";

    [Fact]
    public void LettersSymbolsAndScripts()
    {
        Assert.Equal("x^{2}", Latex($"<m:sSup><m:e>{R("x")}</m:e><m:sup>{R("2")}</m:sup></m:sSup>"));
        Assert.Equal("a_{i}^{n}", Latex($"<m:sSubSup><m:e>{R("a")}</m:e><m:sub>{R("i")}</m:sub><m:sup>{R("n")}</m:sup></m:sSubSup>"));
        Assert.Equal(@"\alpha \leq \beta", Latex(R("α≤β")));
        Assert.Equal(@"{\frac{a}{b}}^{2}", Latex($"<m:sSup><m:e><m:f><m:num>{R("a")}</m:num><m:den>{R("b")}</m:den></m:f></m:e><m:sup>{R("2")}</m:sup></m:sSup>"));
    }

    [Fact]
    public void FractionsAndRoots()
    {
        Assert.Equal(@"\frac{1}{2}", Latex($"<m:f><m:num>{R("1")}</m:num><m:den>{R("2")}</m:den></m:f>"));
        Assert.Equal(@"{a \atop b}", Latex($"<m:f><m:fPr><m:type m:val=\"noBar\"/></m:fPr><m:num>{R("a")}</m:num><m:den>{R("b")}</m:den></m:f>"));
        Assert.Equal(@"\binom{n}{k}", Latex(
            $"<m:d><m:e><m:f><m:fPr><m:type m:val=\"noBar\"/></m:fPr><m:num>{R("n")}</m:num><m:den>{R("k")}</m:den></m:f></m:e></m:d>"));
        Assert.Equal(@"\sqrt{x}", Latex($"<m:rad><m:radPr><m:degHide m:val=\"1\"/></m:radPr><m:deg/><m:e>{R("x")}</m:e></m:rad>"));
        Assert.Equal(@"\sqrt[3]{x}", Latex($"<m:rad><m:deg>{R("3")}</m:deg><m:e>{R("x")}</m:e></m:rad>"));
    }

    [Fact]
    public void AnNaryWithNoCharacterIsWordsDefaultIntegral()
    {
        Assert.Equal(@"\int_{0}^{1} f", Latex($"<m:nary><m:sub>{R("0")}</m:sub><m:sup>{R("1")}</m:sup><m:e>{R("f")}</m:e></m:nary>"));
        Assert.Equal(@"\sum_{i=1} i", Latex(
            $"<m:nary><m:naryPr><m:chr m:val=\"∑\"/><m:supHide m:val=\"1\"/></m:naryPr><m:sub>{R("i=1")}</m:sub><m:sup/><m:e>{R("i")}</m:e></m:nary>"));
    }

    [Fact]
    public void BracketsAreLeftAndRightOrTheMatrixTheyName()
    {
        Assert.Equal(@"\left( x \right)", Latex($"<m:d><m:e>{R("x")}</m:e></m:d>"));   // Word's default is parentheses
        Assert.Equal(@"\left[ a \middle| b \right]", Latex(
            $"<m:d><m:dPr><m:begChr m:val=\"[\"/><m:endChr m:val=\"]\"/></m:dPr><m:e>{R("a")}</m:e><m:e>{R("b")}</m:e></m:d>"));
        const string matrix = "<m:m><m:mr><m:e><m:r><m:t>1</m:t></m:r></m:e><m:e><m:r><m:t>0</m:t></m:r></m:e></m:mr>" +
                              "<m:mr><m:e><m:r><m:t>0</m:t></m:r></m:e><m:e><m:r><m:t>1</m:t></m:r></m:e></m:mr></m:m>";
        Assert.Equal(@"\begin{pmatrix} 1 & 0 \\ 0 & 1 \end{pmatrix}", Latex($"<m:d><m:e>{matrix}</m:e></m:d>"));
        Assert.Equal(@"\begin{cases} 1 & 0 \\ 0 & 1 \end{cases}", Latex(
            $"<m:d><m:dPr><m:begChr m:val=\"{{\"/><m:endChr m:val=\"\"/></m:dPr><m:e>{matrix}</m:e></m:d>"));
    }

    [Fact]
    public void FunctionsLimitsAndAccents()
    {
        Assert.Equal(@"\sin x", Latex($"<m:func><m:fName><m:r><m:rPr><m:sty m:val=\"p\"/></m:rPr><m:t>sin</m:t></m:r></m:fName><m:e>{R("x")}</m:e></m:func>"));
        Assert.Equal(@"\lim_{n\to \infty} a", Latex(
            $"<m:func><m:fName><m:limLow><m:e><m:r><m:rPr><m:sty m:val=\"p\"/></m:rPr><m:t>lim</m:t></m:r></m:e><m:lim>{R("n→∞")}</m:lim></m:limLow></m:fName><m:e>{R("a")}</m:e></m:func>"));
        Assert.Equal(@"\operatorname{tr} A", Latex($"<m:func><m:fName><m:r><m:rPr><m:sty m:val=\"p\"/></m:rPr><m:t>tr</m:t></m:r></m:fName><m:e>{R("A")}</m:e></m:func>"));
        Assert.Equal(@"\vec{v}", Latex($"<m:acc><m:accPr><m:chr m:val=\"⃗\"/></m:accPr><m:e>{R("v")}</m:e></m:acc>"));
        Assert.Equal(@"\hat{y}", Latex($"<m:acc><m:e>{R("y")}</m:e></m:acc>"));   // Word's default accent is the hat
        Assert.Equal(@"\overline{AB}", Latex($"<m:bar><m:barPr><m:pos m:val=\"top\"/></m:barPr><m:e>{R("AB")}</m:e></m:bar>"));
    }

    [Fact]
    public void StylesAndText()
    {
        Assert.Equal(@"\mathbb{R}", Latex("<m:r><m:rPr><m:scr m:val=\"double-struck\"/></m:rPr><m:t>R</m:t></m:r>"));
        Assert.Equal(@"\mathbf{v}", Latex("<m:r><m:rPr><m:sty m:val=\"b\"/></m:rPr><m:t>v</m:t></m:r>"));
        Assert.Equal(@"\text{if }x", Latex("<m:r><m:rPr><m:nor/></m:rPr><m:t xml:space=\"preserve\">if </m:t></m:r>" + R("x")));
        Assert.Equal(@"\mathrm{d}x", Latex("<m:r><m:rPr><m:sty m:val=\"p\"/></m:rPr><m:t>d</m:t></m:r>" + R("x")));
    }

    /// <summary>
    /// Six equations Word built itself from its linear format (Word 365,
    /// 2026-10-14), kept as their document.xml: each comes in as display
    /// maths, centred, as the LaTeX for what Word shows.
    /// </summary>
    [Fact]
    public void EquationsWordMadeComeInAsLatex()
    {
        var xml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "word-equations-document.xml"));
        using var stream = new MemoryStream();
        using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
            package.AddMainDocumentPart().FeedData(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml)));

        var d = DocxImporter.Read(stream.ToArray());
        var equations = d.Equations().Select(e => e.Equation).ToList();
        Assert.All(equations, e => Assert.True(e.Display));
        Assert.All(d.Paragraphs, p => Assert.Equal(SharpWriter.Model.ParagraphAlignment.Center, p.Format.Alignment));
        Assert.Equal(new[]
        {
            @"x=\frac{-b\pm \sqrt{b^{2}-4ac}}{2a}",
            @"\sum_{i=1}^{n} i^{2}=\frac{n\left( n+1 \right)\left( 2n+1 \right)}{6}",
            @"\int_{0}^{1} x^{2}dx=\frac{1}{3}",
            @"A=\begin{pmatrix} a & b \\ c & d \end{pmatrix}",
            @"f\left( x \right)=\begin{cases} 0 & x<0 \\ 1 & x\geq 0 \end{cases}",
            @"e^{i\pi}+1=0",
        }, equations.Select(e => e.Latex));
    }

    [Fact]
    public void AlignedLinesKeepTheirAlignmentPoints()
    {
        Assert.Equal(@"\begin{aligned} a&=b \\ &=c \end{aligned}", Latex(
            $"<m:eqArr><m:e>{R("a&amp;=b")}</m:e><m:e>{R("&amp;=c")}</m:e></m:eqArr>"));
    }
}
