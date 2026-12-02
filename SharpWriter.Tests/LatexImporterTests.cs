using SharpWriter.Import;
using SharpWriter.Model;

namespace SharpWriter.Tests;

/// <summary>LaTeX as people write it, not only as #Writer writes it.</summary>
public class LatexImporterTests
{
    private const string Paper = @"\documentclass[11pt]{article}
\usepackage{amsmath}
\usepackage[a4paper,margin=2cm]{geometry}
% a comment that is not text
\title{On the \emph{Quadratic} Formula}
\author{A. Writer}
\date{}
\begin{document}
\maketitle

\begin{abstract}
We solve it.
\end{abstract}

\section{Introduction}\label{sec:intro}
The formula, see~\cite{euler}, is ``well known'' -- and old --- very\footnote{Really.} old.
Caf\'e and na\""ive; 50\% off \& \$5.

\begin{equation}
  x = \frac{-b \pm \sqrt{b^2-4ac}}{2a} \label{eq:q}
\end{equation}
and inline $e^{i\pi}+1=0$ too.

\begin{align}
  a &= b + c \\
  &= d \nonumber
\end{align}

\subsection*{Lists}
\begin{itemize}
  \item First, \textbf{bold \textit{and italic}}
  \begin{enumerate}
    \item Nested
  \end{enumerate}
  \item Second {\bfseries grouped} plain
\end{itemize}

\begin{tabular}{|l|c|r|}
\hline
A & B & C \\ \hline
1 & 2 & 3 \\ \hline
\end{tabular}

\begin{figure}[h]
\centering
\includegraphics[width=3in]{missing-figure}
\caption{A figure}
\end{figure}

Line one\\
line two.
\newpage
\begin{theorem}
Every even number greater than two is the sum of two primes.
\end{theorem}
\end{document}";

    private static TextDocument Read() => LatexImporter.Read(Paper);

    private static Paragraph Find(TextDocument d, string start) => d.Paragraphs.First(p => p.Text.StartsWith(start));

    [Fact]
    public void TitleAuthorAndHeadingsBecomeStyles()
    {
        var d = Read();
        Assert.Equal("Title", d.Paragraphs[0].Format.StyleName);
        Assert.Equal("On the Quadratic Formula", d.Paragraphs[0].Text);
        Assert.Equal("A. Writer", d.Paragraphs[1].Text);
        Assert.Equal(ParagraphAlignment.Center, d.Paragraphs[1].Format.Alignment);
        Assert.Equal("Heading 1", Find(d, "Introduction").Format.StyleName);
        Assert.Equal("Heading 2", Find(d, "Lists").Format.StyleName);
        Assert.Equal("Heading 3", Find(d, "Abstract").Format.StyleName);
        Assert.Contains(d.Paragraphs[0].Runs, r => r.Format.Italic && r.Text == "Quadratic");
    }

    [Fact]
    public void TextIsUnescapedWithTexsQuotesDashesAndAccents()
    {
        var d = Read();
        var text = Find(d, "The formula").Text;
        Assert.Contains("\u201Cwell known\u201D \u2013 and old \u2014 very", text);
        Assert.Contains("see\u00A0", text);
        Assert.EndsWith(" old. Caf\u00E9 and na\u00EFve; 50% off & $5.", text);   // the next line: the same paragraph
        Assert.DoesNotContain(d.Paragraphs, p => p.Text.Contains("a comment"));
    }

    [Fact]
    public void WhatCannotBePlacedStaysVisibleAsLatex()
    {
        var d = Read();
        var text = Find(d, "The formula").Text;
        Assert.Contains(@"\cite{euler}", text);
        Assert.DoesNotContain(@"\footnote", text);   // a footnote is a note now (Phase 11.3)
        Assert.Equal("Really.", d.Notes().Single().Note.Text);
        Assert.Equal(NoteKind.Footnote, d.Notes().Single().Note.Kind);
        Assert.DoesNotContain(@"\label", string.Concat(d.Paragraphs.Select(p => p.Text)));   // labels say nothing to a reader
        Assert.Contains(d.Paragraphs, p => p.Text == @"\begin{theorem}");
        Assert.Contains(d.Paragraphs, p => p.Text.StartsWith("Every even number"));
        Assert.Contains(d.Paragraphs, p => p.Text == @"\end{theorem}");
        Assert.Contains(d.Paragraphs, p => p.Text.Contains(@"\includegraphics{missing-figure}"));   // a picture not found, said so
    }

    [Fact]
    public void EquationsAndTheirEnvironments()
    {
        var d = Read();
        var equations = d.Equations().Select(e => e.Equation).ToList();
        Assert.Equal(3, equations.Count);
        Assert.Equal(new EquationContent { Latex = @"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}", Display = true }, equations[0]);
        Assert.Equal(new EquationContent { Latex = @"e^{i\pi}+1=0" }, equations[1]);
        Assert.True(equations[2].Display);
        Assert.StartsWith(@"\begin{aligned}", equations[2].Latex);
        Assert.DoesNotContain("nonumber", equations[2].Latex);
        Assert.Contains(@"a &= b + c", equations[2].Latex);
        Assert.Equal(ParagraphAlignment.Center, d.Paragraphs.First(p => p.Runs.Any(r => r.IsEquation && r.Equation!.Display)).Format.Alignment);
    }

    [Fact]
    public void ListsNestAndFormattingNests()
    {
        var d = Read();
        var first = Find(d, "First");
        Assert.Equal((ListKind.Bullet, 0), (first.Format.List, first.Format.ListLevel));
        var nested = Find(d, "Nested");
        Assert.Equal((ListKind.Number, 1), (nested.Format.List, nested.Format.ListLevel));
        var second = Find(d, "Second");
        Assert.Equal((ListKind.Bullet, 0), (second.Format.List, second.Format.ListLevel));

        Assert.Contains(first.Runs, r => r.Text == "and italic" && r.Format.Bold && r.Format.Italic);
        Assert.Contains(second.Runs, r => r.Text == "grouped" && r.Format.Bold);
        Assert.Contains(second.Runs, r => r.Text.Contains("plain") && !r.Format.Bold);   // the group's declaration ends with it
    }

    [Fact]
    public void ATabularIsATable()
    {
        var d = Read();
        var table = d.Tables().Single();
        Assert.Equal((2, 3), (table.RowCount, table.ColumnCount));
        Assert.True(table.Format.BorderWidth > 0);
        Assert.Equal("C", d.Paragraphs[table.Cell(0, 2)[0]].Text);
        Assert.Equal("2", d.Paragraphs[table.Cell(1, 1)[0]].Text);
    }

    [Fact]
    public void PageSetupLineBreaksAndPageBreaks()
    {
        var d = Read();
        Assert.Equal("A4", d.FinalSection.Setup.Paper.Name);
        Assert.Equal(2 * 72 / 2.54, d.FinalSection.Setup.MarginLeft, 1);
        Assert.Equal("Line one" + TextDocument.LineBreak + "line two.", Find(d, "Line one").Text);
        Assert.Equal(BreakKind.Page, d.Paragraphs.First(p => p.Text == @"\begin{theorem}").Format.BreakBefore);
        Assert.Equal(11, Find(d, "The formula").Runs[0].Format.FontSize);   // the class's 11pt
    }

    [Fact]
    public void AFragmentWithoutADocumentIsReadToo()
    {
        var d = LatexImporter.Read(@"Just \textit{some} text, $x^2$.");
        Assert.Equal("Just some text, " + Run.ObjectReplacement + ".", d.GetText());
        Assert.True(LatexImporter.LooksLikeLatex(Paper));
        Assert.False(LatexImporter.LooksLikeLatex("plain words"));
    }

    [Theory]
    [InlineData("12pt", 12)]
    [InlineData("1in", 72)]
    [InlineData("2.54cm", 72)]
    [InlineData("10mm", 28.346)]
    [InlineData("0.5\\linewidth", 234)]
    public void LengthsAreInPoints(string length, double points) =>
        Assert.Equal(points, LatexImporter.Length(length)!.Value, 2);
}
