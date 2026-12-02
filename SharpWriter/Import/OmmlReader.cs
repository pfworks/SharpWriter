using System.Collections.Generic;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml;
using SharpWriter.Model;
using M = DocumentFormat.OpenXml.Math;

namespace SharpWriter.Import;

/// <summary>
/// A Word equation (OMML) as LaTeX: the reverse of <c>OmmlWriter</c>, so an
/// equation that went out to Word comes back as it was, and one written in
/// Word arrives editable here.
///
/// Each OMML structure has its LaTeX: m:f is \frac, m:rad \sqrt, m:nary \sum
/// or \int with its limits, m:d \left( \right) — or, around a matrix, the
/// matrix environment its brackets name — m:func \sin or \operatorname, m:acc
/// an accent, m:eqArr aligned lines. Characters with commands are spelled as
/// commands (α as \alpha). UI-free, so tested.
/// </summary>
public static class OmmlReader
{
    /// <summary>An m:oMath, or any OMML element, as LaTeX in math mode.</summary>
    public static string ToLatex(OpenXmlElement math) => Tidy(Children(math));

    private static string Children(OpenXmlElement element)
    {
        var sb = new StringBuilder();
        foreach (var child in element.ChildElements) sb.Append(Element(child));
        return sb.ToString();
    }

    /// <summary>The LaTeX of one element's argument (m:e, m:num...), or empty when it is missing.</summary>
    private static string Arg(OpenXmlElement? element) => element == null ? "" : Children(element);

    private static string Element(OpenXmlElement element)
    {
        switch (element)
        {
            case M.Run run:
                return RunText(run);

            case M.Fraction f:
            {
                var noBar = f.FractionProperties?.FractionType?.Val?.Value == M.FractionTypeValues.NoBar;
                var num = Arg(f.Numerator);
                var den = Arg(f.Denominator);
                // One over the other with no rule: \atop, which CSharpMath typesets (\genfrac it does not).
                return noBar ? $@"{{{num} \atop {den}}}" : $@"\frac{{{num}}}{{{den}}}";
            }

            case M.Radical r:
            {
                var degree = Arg(r.Degree);
                var hidden = r.RadicalProperties?.HideDegree is { } hide && hide.Val?.Value != M.BooleanValues.Zero &&
                             hide.Val?.Value != M.BooleanValues.Off && hide.Val?.Value != M.BooleanValues.False;
                return hidden || degree.Length == 0 ? $@"\sqrt{{{Arg(r.Base)}}}" : $@"\sqrt[{degree}]{{{Arg(r.Base)}}}";
            }

            case M.Superscript s:
                return Group(Arg(s.Base)) + "^" + Braced(Arg(s.SuperArgument));

            case M.Subscript s:
                return Group(Arg(s.Base)) + "_" + Braced(Arg(s.SubArgument));

            case M.SubSuperscript s:
                return Group(Arg(s.Base)) + "_" + Braced(Arg(s.SubArgument)) + "^" + Braced(Arg(s.SuperArgument));

            case M.PreSubSuper s:
                return "{}_" + Braced(Arg(s.SubArgument)) + "^" + Braced(Arg(s.SuperArgument)) + Group(Arg(s.Base));

            case M.Nary n:
                return Nary(n);

            case M.Delimiter d:
                return Delimiter(d);

            case M.Matrix m:
                return Matrix(m, "matrix");

            // In an equation array "&" is the alignment point, as in LaTeX: unescaped.
            case M.EquationArray array:
                return @"\begin{aligned} " +
                       string.Join(@" \\ ", array.Elements<M.Base>().Select(line => Children(line).Replace(@"\&", "&"))) +
                       @" \end{aligned}";

            case M.Accent a:
            {
                var chr = a.AccentProperties?.AccentChar?.Val?.Value ?? "\u0302";
                var command = MathSymbols.AccentFor(chr) ?? "hat";
                return $@"\{command}{{{Arg(a.Base)}}}";
            }

            case M.Bar b:
                return b.BarProperties?.Position?.Val?.Value == M.VerticalJustificationValues.Top
                    ? $@"\overline{{{Arg(b.Base)}}}"
                    : $@"\underline{{{Arg(b.Base)}}}";

            case M.MathFunction func:
                return Function(func);

            case M.LimitLower low:
                return Group(Arg(low.Base)) + "_" + Braced(Arg(low.Limit));

            case M.LimitUpper up:
                return Group(Arg(up.Base)) + "^" + Braced(Arg(up.Limit));

            case M.GroupChar g:
                return Arg(g.Base);

            case M.Box or M.BorderBox or M.Phantom:
                return Arg(element.GetFirstChild<M.Base>());

            case M.OfficeMath:
                return Children(element);

            // Properties and control elements carry no maths of their own.
            default:
                return "";
        }
    }

    /// <summary>A run's text, its characters spelled as LaTeX, in its style: \mathrm, \mathbf, \mathbb, \text...</summary>
    private static string RunText(M.Run run)
    {
        var text = string.Concat(run.Elements<M.Text>().Select(t => t.Text));
        if (text.Length == 0) return "";

        var properties = run.GetFirstChild<M.RunProperties>();
        if (properties?.GetFirstChild<M.NormalText>() != null)
            return $@"\text{{{EscapeText(text)}}}";

        var spelled = Spell(text);
        var script = properties?.GetFirstChild<M.Script>()?.Val?.Value;
        if (script == M.ScriptValues.DoubleStruck) return $@"\mathbb{{{spelled}}}";
        if (script == M.ScriptValues.Script) return $@"\mathcal{{{spelled}}}";
        if (script == M.ScriptValues.Fraktur) return $@"\mathfrak{{{spelled}}}";
        if (script == M.ScriptValues.SansSerif) return $@"\mathsf{{{spelled}}}";
        if (script == M.ScriptValues.Monospace) return $@"\mathtt{{{spelled}}}";

        var style = properties?.GetFirstChild<M.Style>()?.Val?.Value;
        if (style == M.StyleValues.Bold) return $@"\mathbf{{{spelled}}}";
        if (style == M.StyleValues.BoldItalic) return $@"\boldsymbol{{{spelled}}}";

        // Upright: a function's name is its command (\sin); other letters \mathrm.
        if (style == M.StyleValues.Plain && text.Any(char.IsLetter))
            return MathSymbols.Functions.Contains(text) ? @"\" + text + " " : $@"\mathrm{{{spelled}}}";

        return spelled;
    }

    /// <summary>Characters as LaTeX: α as \alpha, spaces by width, { } and other specials escaped.</summary>
    private static string Spell(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text)
        {
            var s = c.ToString();
            switch (c)
            {
                case '\u2009': sb.Append(@"\,"); continue;
                case '\u205F': sb.Append(@"\:"); continue;
                case '\u2004': sb.Append(@"\;"); continue;
                case '\u2003': sb.Append(@"\quad "); continue;
                case '{': sb.Append(@"\{"); continue;
                case '}': sb.Append(@"\}"); continue;
                case '#' or '%' or '&' or '_' or '$': sb.Append('\\').Append(c); continue;
                case '\u2032': sb.Append('\''); continue;
                case '\u2033': sb.Append("''"); continue;
                case '\u2212': sb.Append('-'); continue;
            }
            if (MathSymbols.CommandFor(s) is { } command) sb.Append('\\').Append(command).Append(' ');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static string EscapeText(string text) =>
        text.Replace(@"\", @"\textbackslash{}").Replace("{", @"\{").Replace("}", @"\}")
            .Replace("#", @"\#").Replace("%", @"\%").Replace("&", @"\&").Replace("_", @"\_").Replace("$", @"\$");

    private static string Nary(M.Nary n)
    {
        var chr = n.NaryProperties?.GetFirstChild<M.AccentChar>()?.Val?.Value ?? "\u222B";   // Word's default is the integral
        var command = MathSymbols.LargeOperators.FirstOrDefault(p => p.Value == chr).Key;
        var sb = new StringBuilder(command != null ? @"\" + command : Spell(chr));

        var hideSub = n.NaryProperties?.HideSubArgument is { } hs && IsOn(hs.Val?.Value);
        var hideSup = n.NaryProperties?.HideSuperArgument is { } hp && IsOn(hp.Val?.Value);
        var sub = Arg(n.SubArgument);
        var sup = Arg(n.SuperArgument);
        if (!hideSub && sub.Length > 0) sb.Append('_').Append(Braced(sub));
        if (!hideSup && sup.Length > 0) sb.Append('^').Append(Braced(sup));
        sb.Append(' ').Append(Arg(n.Base));
        return sb.ToString();
    }

    private static bool IsOn(M.BooleanValues? value) =>
        value == null || value == M.BooleanValues.One || value == M.BooleanValues.On || value == M.BooleanValues.True;

    /// <summary>
    /// Brackets: around a lone matrix, the environment they name (pmatrix,
    /// bmatrix, vmatrix, cases...); otherwise \left and \right, with the
    /// separator between several parts.
    /// </summary>
    private static string Delimiter(M.Delimiter d)
    {
        var properties = d.DelimiterProperties;
        var begin = properties?.BeginChar?.Val?.Value ?? "(";
        var end = properties?.EndChar?.Val?.Value ?? ")";
        var parts = d.Elements<M.Base>().ToList();

        // Word puts its control properties (m:ctrlPr) beside the content; they are not part of it.
        var content = parts.Count == 1 ? parts[0].ChildElements.Where(c => c is not M.ControlProperties).ToList() : null;
        if (content is { Count: 1 })
        {
            switch (content[0])
            {
                case M.Matrix m:
                    var environment = (begin, end) switch
                    {
                        ("(", ")") => "pmatrix",
                        ("[", "]") => "bmatrix",
                        ("{", "}") => "Bmatrix",
                        ("|", "|") => "vmatrix",
                        ("\u2016", "\u2016") => "Vmatrix",
                        ("{", "") => "cases",
                        _ => null,
                    };
                    if (environment != null) return Matrix(m, environment);
                    break;
                case M.EquationArray array when begin == "{" && end == "":
                    return @"\begin{cases} " + string.Join(@" \\ ", array.Elements<M.Base>().Select(Children)) + @" \end{cases}";
                case M.Fraction { FractionProperties.FractionType.Val.Value: var type } f
                    when type == M.FractionTypeValues.NoBar && begin == "(" && end == ")":
                    return $@"\binom{{{Arg(f.Numerator)}}}{{{Arg(f.Denominator)}}}";
            }
        }

        var separator = properties?.SeparatorChar?.Val?.Value ?? "|";
        var inner = string.Join(@" \middle" + Fence(separator) + " ", parts.Select(Children));
        return @"\left" + Fence(begin) + " " + inner + @" \right" + Fence(end);
    }

    /// <summary>A bracket as \left or \right takes it: "" is the invisible ".", braces are escaped.</summary>
    private static string Fence(string chr) => chr switch
    {
        "" => ".",
        "{" => @"\{",
        "}" => @"\}",
        "\u2016" => @"\|",
        "\u27E8" => @"\langle",
        "\u27E9" => @"\rangle",
        "\u230A" => @"\lfloor",
        "\u230B" => @"\rfloor",
        "\u2308" => @"\lceil",
        "\u2309" => @"\rceil",
        _ => chr,
    };

    private static string Matrix(M.Matrix m, string environment) =>
        $@"\begin{{{environment}}} " +
        string.Join(@" \\ ", m.Elements<M.MatrixRow>().Select(row => string.Join(" & ", row.Elements<M.Base>().Select(Children)))) +
        $@" \end{{{environment}}}";

    /// <summary>A function: \sin x, \lim_{x \to 0} f, \operatorname{tr} A.</summary>
    private static string Function(M.MathFunction func)
    {
        var argument = Arg(func.Base);
        var name = func.FunctionName;
        if (name == null) return argument;

        // lim, max and min with their limit underneath.
        if (name.GetFirstChild<M.LimitLower>() is { } low)
            return Operator(Arg(low.Base)) + "_" + Braced(Arg(low.Limit)) + " " + argument;

        // A function raised to a power: \sin^2 x.
        if (name.GetFirstChild<M.Superscript>() is { } power)
            return Operator(Arg(power.Base)) + "^" + Braced(Arg(power.SuperArgument)) + " " + argument;
        if (name.GetFirstChild<M.Subscript>() is { } subscript)
            return Operator(Arg(subscript.Base)) + "_" + Braced(Arg(subscript.SubArgument)) + " " + argument;

        return Operator(Children(name)) + " " + argument;
    }

    /// <summary>A function's name: its own command when LaTeX has one, \operatorname otherwise.</summary>
    private static string Operator(string spelled)
    {
        var plain = spelled.Trim();
        if (plain.StartsWith(@"\mathrm{") && plain.EndsWith("}")) plain = plain[8..^1];
        if (plain.StartsWith(@"\") && MathSymbols.Functions.Contains(plain[1..].Trim())) return plain.Trim();
        return MathSymbols.Functions.Contains(plain) ? @"\" + plain : $@"\operatorname{{{plain}}}";
    }

    /// <summary>
    /// A base for a script: a single character or bare command as it is (x^2,
    /// \alpha^2), anything else in braces ({\frac{a}{b}}^2, {(a+b)}^2) — braces
    /// LaTeX does not need but never minds.
    /// </summary>
    private static string Group(string latex)
    {
        var t = latex.Trim();
        return t.Length == 1 || System.Text.RegularExpressions.Regex.IsMatch(t, @"^\\[A-Za-z]+$") ? t : "{" + t + "}";
    }

    private static string Braced(string latex) => "{" + latex.Trim() + "}";

    /// <summary>Spaces where a command meets a letter are kept; doubled and trailing spaces go.</summary>
    private static string Tidy(string latex)
    {
        var sb = new StringBuilder();
        foreach (var c in latex)
        {
            if (c == ' ' && (sb.Length == 0 || sb[^1] == ' ')) continue;
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }
}
