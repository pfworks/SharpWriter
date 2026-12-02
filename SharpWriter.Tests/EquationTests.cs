using SharpWriter.Model;
using SharpWriter.TextMode;

namespace SharpWriter.Tests;

/// <summary>Equations in the model: one atomic character holding its LaTeX.</summary>
public class EquationTests
{
    private static readonly EquationContent Quadratic = new() { Latex = @"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}" };

    private static TextDocument WithEquation(EquationContent equation) =>
        new(new[] { new Paragraph(new[] { new Run("Solve "), Run.ForEquation(equation), new Run(" now.") }) });

    [Theory]
    [InlineData(@"$x^2$", "x^2")]
    [InlineData(@"$$\sum x$$", @"\sum x")]
    [InlineData(@"\(a+b\)", "a+b")]
    [InlineData(@"\[ \int f \]", @"\int f")]
    [InlineData(@"  x  ", "x")]
    [InlineData(@"\$5", @"\$5")]   // an escaped dollar is not a delimiter
    public void PastedDelimitersComeOff(string typed, string kept) =>
        Assert.Equal(kept, EquationContent.StripDelimiters(typed));

    [Fact]
    public void AnEquationIsOneCharacterAndTheOffsetsHold()
    {
        var d = WithEquation(Quadratic);
        Assert.Equal("Solve " + Run.ObjectReplacement + " now.", d.GetText());
        Assert.Equal(Quadratic, d.EquationAt(6));
        Assert.Null(d.EquationAt(5));
        Assert.Null(d.ImageAt(6));
        Assert.Equal(new[] { (6, Quadratic) }, d.Equations().ToArray());
    }

    [Fact]
    public void EquationRunsAreNeverMergedOrSplit()
    {
        var a = Run.ForEquation(new EquationContent { Latex = "a" });
        var b = Run.ForEquation(new EquationContent { Latex = "b" });
        var paragraph = new Paragraph(new[] { a, b });
        Assert.Equal(2, paragraph.Runs.Count);
        Assert.Equal("b", paragraph.Runs[1].Equation!.Latex);

        Assert.Equal("a", a.Slice(0, 1).Equation!.Latex);
        Assert.False(a.Slice(0, 0).IsEquation);
        Assert.True(a.IsObject && !a.IsImage);
        Assert.Equal("a", a.WithFormat(CharacterFormat.Default with { Bold = true }).Equation!.Latex);
    }

    [Fact]
    public void AnObjectRunIsAPictureOrAnEquationNotBoth()
    {
        Assert.Throws<ArgumentException>(() => new Run(Run.ObjectReplacementText, null, new ImageContent(), new EquationContent()));
        Assert.Throws<ArgumentException>(() => new Run("xy", null, equation: new EquationContent()));
    }

    [Fact]
    public void DeletingAndUndoingCarryTheEquation()
    {
        var d = WithEquation(Quadratic);
        var removed = d.Extract(6, 1);
        d.Replace(6, 1, DocumentFragment.Empty);
        Assert.Empty(d.Equations());
        d.Replace(6, 0, removed);
        Assert.Equal(Quadratic, d.EquationAt(6));
    }

    [Fact]
    public void EquationsTravelInTheFile()
    {
        var display = new EquationContent { Latex = @"\int_0^1 x\,dx", Display = true };
        var d = WithEquation(display);
        var json = DocumentFile.Serialize(d);
        var back = DocumentFile.Deserialize(json);
        Assert.Equal(display, back.EquationAt(6));
        Assert.DoesNotContain("Equation", DocumentFile.Serialize(TextDocument.FromText("plain")));
    }

    [Fact]
    public void TheTextScreenShowsTheSourceBetweenDollars()
    {
        Assert.Equal("$x^2$", TextModeProjection.EquationLabel(new EquationContent { Latex = "x^2" }));
        Assert.Equal("$$a$$", TextModeProjection.EquationLabel(new EquationContent { Latex = "a", Display = true }));
        var longOne = TextModeProjection.EquationLabel(new EquationContent { Latex = new string('x', 80) });
        Assert.EndsWith("...$", longOne);
        Assert.Equal(TextModeProjection.EquationLabelLimit + 2, longOne.Length);
        Assert.Equal("$a b$", TextModeProjection.EquationLabel(new EquationContent { Latex = "a\n  b" }));
    }
}
