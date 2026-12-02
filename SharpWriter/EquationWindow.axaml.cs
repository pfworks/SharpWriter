using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using SharpWriter.Model;
using SharpWriter.TextMode;
using SkiaSharp;

namespace SharpWriter;

/// <summary>
/// Writes or edits an equation: LaTeX in, typeset preview out, as it is typed.
/// A palette of structures and symbols inserts their LaTeX at the caret, so
/// nobody has to remember \frac or \sqrt[n]{} to get started.
/// </summary>
public partial class EquationWindow : DialogWindowBase
{
    /// <summary>A palette entry: what its button shows, and the LaTeX it inserts.</summary>
    public sealed record Snippet(string Label, string Latex, string Tip);

    /// <summary>Templates for the shapes maths takes. Every one typesets (checked against CSharpMath).</summary>
    public static readonly IReadOnlyList<Snippet> Structures = new Snippet[]
    {
        new("a/b", @"\frac{a}{b}", "Fraction"),
        new("√x", @"\sqrt{x}", "Square root"),
        new("ⁿ√x", @"\sqrt[n]{x}", "Root"),
        new("xⁿ", @"x^{n}", "Superscript"),
        new("xᵢ", @"x_{i}", "Subscript"),
        new("Σ", @"\sum_{i=1}^{n}", "Sum"),
        new("∏", @"\prod_{i=1}^{n}", "Product"),
        new("∫", @"\int_{a}^{b}", "Integral"),
        new("∬", @"\iint", "Double integral"),
        new("∮", @"\oint", "Contour integral"),
        new("lim", @"\lim_{x \to \infty}", "Limit"),
        new("( )", @"\left( x \right)", "Brackets that grow"),
        new("[ ]", @"\left[ x \right]", "Square brackets that grow"),
        new("{ }", @"\left\{ x \right\}", "Braces that grow"),
        new("|x|", @"\left| x \right|", "Absolute value"),
        new("(ⁿₖ)", @"\binom{n}{k}", "Binomial coefficient"),
        new("matrix", @"\begin{pmatrix} a & b \\ c & d \end{pmatrix}", "Matrix in parentheses"),
        new("[matrix]", @"\begin{bmatrix} a & b \\ c & d \end{bmatrix}", "Matrix in brackets"),
        new("det", @"\begin{vmatrix} a & b \\ c & d \end{vmatrix}", "Determinant"),
        new("cases", @"f(x) = \begin{cases} 0 & x < 0 \\ 1 & x \geq 0 \end{cases}", "Cases"),
        new("align", @"\begin{aligned} a &= b + c \\ &= d \end{aligned}", "Aligned lines"),
        new("x̄", @"\bar{x}", "Bar"),
        new("x̂", @"\hat{x}", "Hat"),
        new("vec", @"\vec{v}", "Vector arrow"),
        new("ẋ", @"\dot{x}", "Dot"),
        new("x̃", @"\tilde{x}", "Tilde"),
        new("sin", @"\sin x", @"Sine (and \cos, \tan, \log, \ln...)"),
        new("text", @"\text{ if }", "Words inside an equation"),
    };

    /// <summary>Letters and signs, shown as themselves.</summary>
    public static readonly IReadOnlyList<Snippet> Symbols = new (string Label, string Latex)[]
    {
        ("α", @"\alpha"), ("β", @"\beta"), ("γ", @"\gamma"), ("δ", @"\delta"), ("ε", @"\epsilon"), ("ζ", @"\zeta"),
        ("η", @"\eta"), ("θ", @"\theta"), ("κ", @"\kappa"), ("λ", @"\lambda"), ("μ", @"\mu"), ("ν", @"\nu"),
        ("ξ", @"\xi"), ("π", @"\pi"), ("ρ", @"\rho"), ("σ", @"\sigma"), ("τ", @"\tau"), ("φ", @"\phi"),
        ("χ", @"\chi"), ("ψ", @"\psi"), ("ω", @"\omega"), ("Γ", @"\Gamma"), ("Δ", @"\Delta"), ("Θ", @"\Theta"),
        ("Λ", @"\Lambda"), ("Π", @"\Pi"), ("Σ", @"\Sigma"), ("Φ", @"\Phi"), ("Ψ", @"\Psi"), ("Ω", @"\Omega"),
        ("±", @"\pm"), ("∓", @"\mp"), ("×", @"\times"), ("÷", @"\div"), ("·", @"\cdot"), ("≤", @"\leq"),
        ("≥", @"\geq"), ("≠", @"\neq"), ("≈", @"\approx"), ("≡", @"\equiv"), ("∼", @"\sim"), ("∝", @"\propto"),
        ("∞", @"\infty"), ("∂", @"\partial"), ("∇", @"\nabla"), ("→", @"\to"), ("↦", @"\mapsto"), ("⇒", @"\Rightarrow"),
        ("⇔", @"\Leftrightarrow"), ("∈", @"\in"), ("∉", @"\notin"), ("⊂", @"\subset"), ("⊆", @"\subseteq"), ("∪", @"\cup"),
        ("∩", @"\cap"), ("∅", @"\emptyset"), ("∀", @"\forall"), ("∃", @"\exists"), ("¬", @"\neg"), ("∧", @"\land"),
        ("∨", @"\lor"), ("ℝ", @"\mathbb{R}"), ("ℕ", @"\mathbb{N}"), ("ℤ", @"\mathbb{Z}"), ("ℚ", @"\mathbb{Q}"), ("ℂ", @"\mathbb{C}"),
        ("°", @"^{\circ}"), ("…", @"\ldots"), ("⋯", @"\cdots"), ("ℏ", @"\hbar"), ("ℓ", @"\ell"), ("⟨⟩", @"\langle x \rangle"),
    }.Select(s => new Snippet(s.Label, s.Latex, s.Latex)).ToList();

    private bool _editing;

    public EquationWindow()
    {
        InitializeComponent();
        Fill(StructurePanel, Structures);
        Fill(SymbolPanel, Symbols);
    }

    protected override void CancelDialog() => Close(null);

    /// <summary>The equation written, or null if cancelled. <paramref name="existing"/> to edit one.</summary>
    public static Task<EquationContent?> ShowAsync(Window owner, EquationContent? existing = null)
    {
        if (owner is ITextScreenHost { InTextScreen: true } host)
            return ShowTextAsync(host, existing);

        var dialog = new EquationWindow();
        dialog.Load(existing);
        return dialog.ShowDialog<EquationContent?>(owner);
    }

    /// <summary>
    /// The equation on the text screen: the LaTeX in a field, the palette as a
    /// list whose entries add their LaTeX, and whether it typesets in words —
    /// the screen cannot show the maths, so it says whether it would.
    /// </summary>
    private static async Task<EquationContent?> ShowTextAsync(ITextScreenHost host, EquationContent? existing)
    {
        var box = new TextDialog(existing == null ? "Insert Equation" : "Edit Equation", 72, 21);

        box.Add(new TextLabel("_LaTeX:") { Column = 2, Row = 1 });
        var latex = box.Add(new TextField(existing?.Latex ?? "") { Column = 10, Row = 1, Width = 58 });
        var display = box.Add(new TextCheck("On its _own line (display style)", existing?.Display ?? false) { Column = 10, Row = 3 });

        box.Add(new TextLabel("_Add:") { Column = 2, Row = 5 });
        var palette = Structures.Concat(Symbols).ToList();
        var list = box.Add(new TextList(palette.Select(s => $"{s.Label,-8} {s.Latex}").ToList()) { Column = 10, Row = 5, Width = 58, Height = 9 });
        var status = box.Add(TextLabel.Literal("", 2, 16));

        var buttons = box.Buttons(("OK", "ok", true, false), ("Cancel", "cancel", false, true));

        void Check()
        {
            var error = EquationRenderer.ErrorIn(EquationContent.StripDelimiters(latex.Text));
            status.Text = error == null ? "Typesets." : FirstLine(error);
            buttons[0].Enabled = error == null;
        }

        latex.TextChanged += _ => Check();
        list.Chosen += index =>
        {
            var text = latex.Text;
            latex.Text = text.Length == 0 || text.EndsWith(' ') ? text + palette[index].Latex : text + " " + palette[index].Latex;
            Check();
            box.Focus(latex);
        };
        Check();

        if (await host.ShowTextDialogAsync(box) != "ok") return null;
        return new EquationContent { Latex = EquationContent.StripDelimiters(latex.Text), Display = display.IsChecked };
    }

    /// <summary>CSharpMath's message, first line only, without its "Error:" prefix.</summary>
    private static string FirstLine(string error)
    {
        var line = error.Split('\n')[0].Trim();
        return line.StartsWith("Error:", StringComparison.Ordinal) ? line["Error:".Length..].Trim() : line;
    }

    private void Fill(WrapPanel panel, IEnumerable<Snippet> snippets)
    {
        foreach (var snippet in snippets)
        {
            var button = new Button
            {
                Content = snippet.Label,
                MinWidth = 34,
                Margin = new Avalonia.Thickness(0, 0, 4, 4),
                Padding = new Avalonia.Thickness(6, 2),
                Tag = snippet.Latex,
            };
            ToolTip.SetTip(button, snippet.Tip == snippet.Latex ? snippet.Latex : $"{snippet.Tip}: {snippet.Latex}");
            button.Click += (_, _) => InsertSnippet(snippet.Latex);
            panel.Children.Add(button);
        }
    }

    /// <summary>Puts a snippet's LaTeX at the caret, replacing any selection, and keeps typing there.</summary>
    internal void InsertSnippet(string snippet)
    {
        var text = LatexBox.Text ?? "";
        var start = Math.Min(LatexBox.SelectionStart, LatexBox.SelectionEnd);
        var end = Math.Max(LatexBox.SelectionStart, LatexBox.SelectionEnd);
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);

        // After a command, a snippet starting with a letter needs a space, or
        // \alpha then x would read as one command, \alphax. A backslash ends a command by itself.
        var before = text[..start];
        var spacer = before.Length > 0 && char.IsLetter(before[^1]) && char.IsLetter(snippet[0]) ? " " : "";
        LatexBox.Text = before + spacer + snippet + text[end..];
        LatexBox.CaretIndex = start + spacer.Length + snippet.Length;
        LatexBox.Focus();
    }

    internal void Load(EquationContent? existing)
    {
        _editing = existing != null;
        TitleText.Text = _editing ? "Edit Equation" : "Insert Equation";
        Title = TitleText.Text;
        LatexBox.Text = existing?.Latex ?? "";
        DisplayBox.IsChecked = existing?.Display ?? false;
        UpdatePreview();
    }

    private EquationContent Current => new()
    {
        Latex = EquationContent.StripDelimiters(LatexBox.Text ?? ""),
        Display = DisplayBox.IsChecked == true,
    };

    private void OnLatexChanged(object? sender, TextChangedEventArgs e) => UpdatePreview();

    private void OnDisplayChanged(object? sender, RoutedEventArgs e) => UpdatePreview();

    /// <summary>Typesets what has been typed so far, or says why it will not.</summary>
    private void UpdatePreview()
    {
        if (PreviewImage == null || ErrorText == null || OkButton == null) return;

        var equation = Current;
        var error = EquationRenderer.ErrorIn(equation.Latex);
        OkButton.IsEnabled = error == null;

        if (error != null)
        {
            PreviewImage.Source = null;
            ErrorText.Text = string.IsNullOrWhiteSpace(equation.Latex) ? "" : FirstLine(error);
            ErrorText.IsVisible = ErrorText.Text.Length > 0;
            return;
        }

        ErrorText.IsVisible = false;

        // At 18pt, drawn two pixels to the DIP so it stays sharp on a high-DPI screen.
        const double points = 18;
        const double pixelsPerPoint = 2 * 96.0 / 72;
        if (EquationRenderer.ToPng(equation, points, SKColors.Black, pixelsPerPoint) is { } typeset)
        {
            using var stream = new MemoryStream(typeset.Png);
            var bitmap = new Bitmap(stream);
            PreviewImage.Source = bitmap;
            PreviewImage.Width = typeset.PixelWidth / 2.0;
            PreviewImage.Height = typeset.PixelHeight / 2.0;
        }
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (EquationRenderer.ErrorIn(Current.Latex) != null) return;
        Close(Current);
    }
}
