using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CSharpMath.Atom;
using CSharpMath.Atom.Atoms;
using DocumentFormat.OpenXml;
using SharpWriter.Model;
using Comment = CSharpMath.Atom.Atoms.Comment;
using M = DocumentFormat.OpenXml.Math;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace SharpWriter;

/// <summary>
/// An equation as a Word equation (OMML), so it stays editable in Word.
///
/// The LaTeX is parsed by CSharpMath — the parser the editor typesets with —
/// and its atoms map one for one onto Word's: a fraction onto m:f, a root onto
/// m:rad, \left( \right) onto m:d, a matrix onto m:m inside the brackets its
/// environment names, a sum or integral onto m:nary taking the operand that
/// follows it, \sin and \lim onto m:func. Anything without a counterpart makes
/// the conversion give up (null), and the caller writes a picture instead.
/// </summary>
public static class OmmlWriter
{
    /// <summary>The equation as m:oMath, or null when it will not parse or has something Word's equations lack.</summary>
    public static M.OfficeMath? ToOfficeMath(EquationContent equation, CharacterFormat format)
    {
        var (list, error) = LaTeXParser.MathListFromLaTeX(MathLatex.ForTypesetting(equation.Latex));
        if (error != null || list == null) return null;

        try
        {
            var math = new M.OfficeMath();
            foreach (var element in new Writer(format).List(list)) math.Append(element);
            return math;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>A display equation: m:oMathPara, aligned as its paragraph is.</summary>
    public static M.Paragraph? ToMathParagraph(EquationContent equation, CharacterFormat format, ParagraphAlignment alignment)
    {
        var math = ToOfficeMath(equation, format);
        if (math == null) return null;

        var justification = alignment switch
        {
            ParagraphAlignment.Left => M.JustificationValues.Left,
            ParagraphAlignment.Right => M.JustificationValues.Right,
            _ => M.JustificationValues.Center,
        };
        return new M.Paragraph(new M.ParagraphProperties(new M.Justification { Val = justification }), math);
    }

    private sealed class Writer
    {
        private readonly CharacterFormat _format;

        public Writer(CharacterFormat format) => _format = format;

        /// <summary>A list of atoms as OMML elements. Plain atoms in a row with one style share a run.</summary>
        public List<OpenXmlElement> List(MathList? list)
        {
            var output = new List<OpenXmlElement>();
            if (list == null) return output;
            var atoms = list.Atoms;

            for (var i = 0; i < atoms.Count; i++)
            {
                var atom = atoms[i];
                if (atom is Style or Comment) continue;

                if (atom is LargeOperator op)
                {
                    output.Add(Operator(op, atoms, ref i));
                    continue;
                }

                if (IsPlain(atom) && !HasScripts(atom))
                {
                    var text = new StringBuilder(TextOf(atom));
                    while (i + 1 < atoms.Count && IsPlain(atoms[i + 1]) && !HasScripts(atoms[i + 1]) &&
                           atoms[i + 1].FontStyle == atom.FontStyle)
                    {
                        i++;
                        text.Append(TextOf(atoms[i]));
                    }
                    if (text.Length > 0) output.Add(Run(text.ToString(), atom.FontStyle));
                    continue;
                }

                output.Add(WithScripts(Base(atom), atom));
            }
            return output;
        }

        private static bool IsPlain(MathAtom atom) =>
            atom is Variable or Number or Ordinary or BinaryOperator or UnaryOperator or Relation or Open or Close
                 or Punctuation or Prime or Space or Placeholder;

        private static bool HasScripts(MathAtom atom) =>
            atom.Superscript is { Count: > 0 } || atom.Subscript is { Count: > 0 };

        /// <summary>An atom's own text. Spaces become the Unicode space of their width: thin, medium, thick, quad.</summary>
        private static string TextOf(MathAtom atom) => atom switch
        {
            Space space when space.IsMu => space.Length switch
            {
                <= 0 => "",
                <= 3 => "\u2009",
                <= 4 => "\u205F",
                <= 5 => "\u2004",
                <= 18 => "\u2003",
                _ => "\u2003\u2003",
            },
            Space => " ",
            Placeholder => "",
            _ => atom.Nucleus ?? "",
        };

        /// <summary>One atom's element, before its scripts.</summary>
        private OpenXmlElement Base(MathAtom atom)
        {
            switch (atom)
            {
                case Fraction fraction:
                {
                    var f = new M.Fraction();
                    if (!fraction.HasRule)
                        f.Append(new M.FractionProperties(new M.FractionType { Val = M.FractionTypeValues.NoBar }));
                    f.Append(new M.Numerator(List(fraction.Numerator)), new M.Denominator(List(fraction.Denominator)));

                    // \binom: a fraction with no rule, in the brackets it carries.
                    var left = fraction.LeftDelimiter.Nucleus ?? "";
                    var right = fraction.RightDelimiter.Nucleus ?? "";
                    return left.Length == 0 && right.Length == 0 ? f : Delimited(left, right, f);
                }

                case Radical radical:
                {
                    var hasDegree = radical.Degree is { Count: > 0 };
                    var r = new M.Radical();
                    if (!hasDegree)
                        r.Append(new M.RadicalProperties(new M.HideDegree { Val = M.BooleanValues.One }));
                    r.Append(new M.Degree(List(radical.Degree)), new M.Base(List(radical.Radicand)));
                    return r;
                }

                case Inner inner:
                {
                    var left = inner.LeftBoundary.Nucleus ?? "";
                    var right = inner.RightBoundary.Nucleus ?? "";

                    // A matrix in its brackets (pmatrix, cases...) is the
                    // brackets around an m:m, which is how Word builds one.
                    var content = inner.InnerList.Atoms.Where(a => a is not Space and not Style).ToList();
                    if (content is [Table table] && !HasScripts(table))
                        return Delimited(left, right, Table(table));

                    return Delimited(left, right, List(inner.InnerList).ToArray());
                }

                case Table table:
                    return Table(table);

                case Accent accent:
                    return new M.Accent(
                        new M.AccentProperties(new M.AccentChar { Val = accent.Nucleus }),
                        new M.Base(List(accent.InnerList)));

                case Overline over:
                    return new M.Bar(new M.BarProperties(new M.Position { Val = M.VerticalJustificationValues.Top }),
                                     new M.Base(List(over.InnerList)));

                case Underline under:
                    return new M.Bar(new M.BarProperties(new M.Position { Val = M.VerticalJustificationValues.Bottom }),
                                     new M.Base(List(under.InnerList)));

                // Colour and boxes have no OMML of their own; the content goes in a box.
                case Colored colored:
                    return new M.Box(new M.Base(List(colored.InnerList)));
                case ColorBox box:
                    return new M.Box(new M.Base(List(box.InnerList)));
                case RaiseBox raise:
                    return new M.Box(new M.Base(List(raise.InnerList)));

                default:
                    if (IsPlain(atom)) return Run(TextOf(atom), atom.FontStyle);
                    throw new NotSupportedException(atom.GetType().Name);
            }
        }

        private OpenXmlElement WithScripts(OpenXmlElement element, MathAtom atom)
        {
            var sup = atom.Superscript is { Count: > 0 };
            var sub = atom.Subscript is { Count: > 0 };

            if (sup && sub)
                return new M.SubSuperscript(new M.Base(element), new M.SubArgument(List(atom.Subscript)),
                                            new M.SuperArgument(List(atom.Superscript)));
            if (sup) return new M.Superscript(new M.Base(element), new M.SuperArgument(List(atom.Superscript)));
            if (sub) return new M.Subscript(new M.Base(element), new M.SubArgument(List(atom.Subscript)));
            return element;
        }

        private static M.Delimiter Delimited(string left, string right, params OpenXmlElement[] content) =>
            new(new M.DelimiterProperties(new M.BeginChar { Val = left }, new M.EndChar { Val = right }),
                new M.Base(content));

        /// <summary>
        /// A table: aligned lines become m:eqArr, each line's cells joined by
        /// "&amp;", which in an equation array is Word's alignment point, as in
        /// LaTeX; anything else a matrix.
        /// </summary>
        private OpenXmlElement Table(Table table)
        {
            if (table.Environment is "aligned" or "align" or "gathered" or "split" or "eqnarray")
            {
                var lines = new M.EquationArray();
                foreach (var row in table.Cells)
                {
                    var line = new List<OpenXmlElement>();
                    for (var c = 0; c < row.Count; c++)
                    {
                        if (c > 0) line.Add(Run("&", FontStyle.Default));
                        line.AddRange(List(row[c]));
                    }
                    lines.Append(new M.Base(line));
                }
                return lines;
            }

            var columns = Math.Max(1, table.NColumns);
            var matrix = new M.Matrix(new M.MatrixProperties(new M.MatrixColumns(new M.MatrixColumn(
                new M.MatrixColumnProperties(
                    new M.MatrixColumnCount { Val = columns },
                    new M.MatrixColumnJustification { Val = M.HorizontalAlignmentValues.Center })))));
            foreach (var row in table.Cells)
            {
                var mr = new M.MatrixRow();
                for (var c = 0; c < columns; c++)
                    mr.Append(new M.Base(c < row.Count ? List(row[c]) : new List<OpenXmlElement>()));
                matrix.Append(mr);
            }
            return matrix;
        }

        /// <summary>
        /// A large operator and its operand: what follows it, up to the next
        /// relation or binary operator at this level (\sum_i x_i + 1: the
        /// operand is x_i). A sum or integral becomes m:nary; a named function
        /// (\sin, \lim, \operatorname) becomes m:func, with \lim's limit under it.
        /// </summary>
        private OpenXmlElement Operator(LargeOperator op, List<MathAtom> atoms, ref int i)
        {
            var operand = new List<MathAtom>();
            while (i + 1 < atoms.Count && atoms[i + 1] is not (Relation or BinaryOperator or Punctuation) &&
                   !(atoms[i + 1] is LargeOperator next && IsNary(next)))
            {
                i++;
                operand.Add(atoms[i]);
            }
            var operandList = new MathList();
            foreach (var a in operand) operandList.Add(a);

            var nucleus = op.Nucleus ?? "";
            if (IsNary(op))
            {
                var sub = op.Subscript is { Count: > 0 };
                var sup = op.Superscript is { Count: > 0 };
                var integral = nucleus is "∫" or "∬" or "∭" or "∮";
                var properties = new M.NaryProperties(new M.AccentChar { Val = nucleus },
                    new M.LimitLocation { Val = integral && op.Limits != true ? M.LimitLocationValues.SubscriptSuperscript : M.LimitLocationValues.UnderOver });
                if (!sub) properties.Append(new M.HideSubArgument { Val = M.BooleanValues.One });
                if (!sup) properties.Append(new M.HideSuperArgument { Val = M.BooleanValues.One });
                return new M.Nary(properties, new M.SubArgument(List(op.Subscript)), new M.SuperArgument(List(op.Superscript)),
                                  new M.Base(List(operandList)));
            }

            // A function: lim, max, min take their limit underneath when it has one.
            OpenXmlElement name = Run(nucleus, FontStyle.Roman);
            var limitsBelow = op.Limits != false && !op.ForceNoLimits && op.Subscript is { Count: > 0 };
            if (limitsBelow)
            {
                name = new M.LimitLower(new M.Base(name), new M.Limit(List(op.Subscript)));
                if (op.Superscript is { Count: > 0 })
                    name = new M.Superscript(new M.Base(name), new M.SuperArgument(List(op.Superscript)));
            }
            else
            {
                name = WithScripts(name, op);
            }

            return new M.MathFunction(new M.FunctionName(name), new M.Base(List(operandList)));
        }

        private static bool IsNary(LargeOperator op) =>
            (op.Nucleus ?? "").Length == 1 && MathSymbols.LargeOperators.Values.Contains(op.Nucleus);

        /// <summary>A run of maths text in a style, in the run's size and colour and Word's maths font.</summary>
        private M.Run Run(string text, FontStyle style)
        {
            var run = new M.Run();

            var mathProperties = new M.RunProperties();
            var hasStyle = false;
            switch (style)
            {
                case FontStyle.Roman when text.Contains(' '):
                    // Words with spaces in them are \text: Word's ordinary text in an equation.
                    mathProperties.Append(new M.NormalText());
                    hasStyle = true;
                    break;
                case FontStyle.Roman:
                    mathProperties.Append(new M.Style { Val = M.StyleValues.Plain });
                    hasStyle = true;
                    break;
                case FontStyle.Bold:
                    mathProperties.Append(new M.Style { Val = M.StyleValues.Bold });
                    hasStyle = true;
                    break;
                case FontStyle.BoldItalic:
                    mathProperties.Append(new M.Style { Val = M.StyleValues.BoldItalic });
                    hasStyle = true;
                    break;
                case FontStyle.Blackboard:
                    mathProperties.Append(new M.Script { Val = M.ScriptValues.DoubleStruck });
                    hasStyle = true;
                    break;
                case FontStyle.Caligraphic:
                    mathProperties.Append(new M.Script { Val = M.ScriptValues.Script });
                    hasStyle = true;
                    break;
                case FontStyle.Fraktur:
                    mathProperties.Append(new M.Script { Val = M.ScriptValues.Fraktur });
                    hasStyle = true;
                    break;
                case FontStyle.SansSerif:
                    mathProperties.Append(new M.Script { Val = M.ScriptValues.SansSerif });
                    hasStyle = true;
                    break;
                case FontStyle.Typewriter:
                    mathProperties.Append(new M.Script { Val = M.ScriptValues.Monospace });
                    hasStyle = true;
                    break;
            }
            if (hasStyle) run.Append(mathProperties);

            // Word's own maths font, at the run's size and colour.
            var wordProperties = new W.RunProperties(new W.RunFonts { Ascii = "Cambria Math", HighAnsi = "Cambria Math" });
            var ink = ExportHelper.InkOf(_format).TrimStart('#');
            if (!string.Equals(ink, "000000", StringComparison.OrdinalIgnoreCase))
                wordProperties.Append(new W.Color { Val = ink });
            wordProperties.Append(new W.FontSize { Val = ((int)Math.Round(_format.FontSize * 2)).ToString(System.Globalization.CultureInfo.InvariantCulture) });
            run.Append(wordProperties);

            run.Append(new M.Text(text) { Space = SpaceProcessingModeValues.Preserve });
            return run;
        }
    }
}
