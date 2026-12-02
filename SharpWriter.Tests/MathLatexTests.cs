using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>amsmath that CSharpMath lacks, rewritten for typesetting only.</summary>
public class MathLatexTests
{
    [Theory]
    [InlineData(@"\tfrac{1}{2}", @"\frac{1}{2}")]
    [InlineData(@"\left\lvert x \right\rvert", @"\left| x \right|")]
    [InlineData(@"\boldsymbol{v}", @"\mathbf{v}")]
    [InlineData(@"\overset{!}{=}", @"{=}^{!}")]
    [InlineData(@"\underset{x}{\max}", @"{\max}_{x}")]
    [InlineData(@"a \pmod{n}", @"a \quad(\mathrm{mod}\;n)")]
    [InlineData(@"\big( x \bigr)", @"( x )")]
    [InlineData(@"\boxed{x}", @"{x}")]
    [InlineData(@"x\phantom{y}z", @"xz")]
    [InlineData(@"\operatorname*{argmax}", @"\operatorname{argmax}")]
    [InlineData(@"\begin{gathered} a \\ b \end{gathered}", @"\begin{matrix} a \\ b \end{matrix}")]
    [InlineData(@"\begin{aligned} a &= b \\ c \end{aligned}", @"\begin{aligned} a &= b \\ & c \end{aligned}")]
    [InlineData(@"\frac{a}{b} + \alpha", @"\frac{a}{b} + \alpha")]   // what CSharpMath has is left alone
    public void CommandsAreRewrittenToOnesThatTypeset(string written, string typeset) =>
        Assert.Equal(typeset, MathLatex.ForTypesetting(written));

    [Fact]
    public void ArgumentsAreRewrittenInsideToo() =>
        Assert.Equal(@"{{=}^{a}}^{\frac{1}{2}}", MathLatex.ForTypesetting(@"\overset{\tfrac{1}{2}}{\overset{a}{=}}"));
}
