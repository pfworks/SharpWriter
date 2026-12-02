using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>
/// Table formulas (Phase 61.3), Word's = field: an expression over numbers,
/// cells (A1, B2:C4) and the cells ABOVE, BELOW, LEFT and RIGHT of the
/// formula, with Word's eighteen functions, shown in a number picture
/// (<c>\# "#,##0.00"</c>). Every rule is one Word showed (hidden Word,
/// Cell.Formula, FEATURES.md 61.3): ABOVE skips the cells that are not numbers
/// next to the formula, then takes numbers until one is not; a number's
/// currency and grouping are taken up by the result when no picture says
/// otherwise; a picture's # left unused is a space, its % only a sign.
/// </summary>
public static class TableFormulas
{
    /// <summary>Word's Paste function list, in its order.</summary>
    public static readonly IReadOnlyList<string> Functions = new[]
    {
        "ABS", "AND", "AVERAGE", "COUNT", "DEFINED", "FALSE", "IF", "INT", "MAX", "MIN", "MOD", "NOT", "OR", "PRODUCT", "ROUND", "SIGN", "SUM", "TRUE",
    };

    /// <summary>Word's Number format list, in its order.</summary>
    public static readonly IReadOnlyList<string> Pictures = new[] { "#,##0", "#,##0.00", "$#,##0.00;($#,##0.00)", "0", "0%", "0.00", "0.00%" };

    /// <summary>A table's cells as text, by grid row and column (covered places empty), and where the formula is.</summary>
    public sealed record Grid(IReadOnlyList<IReadOnlyList<string>> Cells, int Row, int Column)
    {
        public static readonly Grid None = new(Array.Empty<IReadOnlyList<string>>(), -1, -1);
        public int Rows => Cells.Count;
        public int Columns => Cells.Count == 0 ? 0 : Cells.Max(r => r.Count);
        public string At(int row, int column) => row >= 0 && row < Rows && column >= 0 && column < Cells[row].Count ? Cells[row][column] : "";
    }

    /// <summary>What a formula shows: its result in the picture (Word's general format when none), or Word's error.</summary>
    public static string Evaluate(string formula, string picture, Grid grid)
    {
        var context = new Context(grid);
        try
        {
            var parser = new Parser(formula, context);
            var value = parser.Parse();
            return Show(value, picture, context);
        }
        catch (FormulaError error) { return error.Message; }
    }

    /// <summary>The field the dialog first offers, as Word's: SUM of the numbers above, else of those to the left, else nothing.</summary>
    public static string Guess(Grid grid)
    {
        if (Numeric(grid.At(grid.Row - 1, grid.Column)) != null) return "=SUM(ABOVE)";
        if (Numeric(grid.At(grid.Row, grid.Column - 1)) != null) return "=SUM(LEFT)";
        return "=";
    }

    // ---- numbers in cells ----

    private static readonly Regex NumberShape = new(@"^\s*(?<open>\()?\s*(?<sign>-)?\s*(?<cur>\$)?\s*(?<n>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d*\.?\d+)\s*(?<pct>%)?\s*(?<close>\))?\s*$", RegexOptions.CultureInvariant);

    /// <summary>A cell's text as a number, as Word reads one ("$1,200.50", "(5)", "7%"), with what it says of its format; null when it is not one.</summary>
    internal static (double Value, bool Currency, bool Grouped, int Decimals)? Numeric(string text)
    {
        var match = NumberShape.Match(text);
        if (!match.Success || match.Groups["open"].Success != match.Groups["close"].Success) return null;
        var digits = match.Groups["n"].Value;
        if (!double.TryParse(digits.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return null;
        if (match.Groups["sign"].Success || match.Groups["open"].Success) value = -value;
        if (match.Groups["pct"].Success) value /= 100;
        var point = digits.IndexOf('.');
        return (value, match.Groups["cur"].Success, digits.Contains(','), point < 0 ? 0 : digits.Length - point - 1);
    }

    private sealed class FormulaError : Exception
    {
        public FormulaError(string message) : base(message) { }
    }

    /// <summary>What the evaluation has seen of the numbers it took: currency, grouping, the literals' decimals.</summary>
    private sealed class Context
    {
        public readonly Grid Grid;
        public bool Currency, Grouped;
        public int LiteralDecimals;
        public Context(Grid grid) => Grid = grid;

        /// <summary>
        /// A cell named outright (A1, or in a range): its number, or the first
        /// number in its words ("about 3 units" is 3), as Word reads one; 0 for none.
        /// </summary>
        public double Cell(int row, int column)
        {
            var text = Grid.At(row, column);
            if ((Numeric(text) ?? (Within.Match(text) is { Success: true } m ? Numeric(m.Value) : null)) is not { } n) return 0;
            Take(n);
            return n.Value;
        }

        private static readonly Regex Within = new(@"-?\$?\d[\d,]*(?:\.\d+)?%?", RegexOptions.CultureInvariant);

        /// <summary>Whether a named cell gives a number at all, for the lists functions count.</summary>
        public bool HasNumber(int row, int column) =>
            Numeric(Grid.At(row, column)) != null || Within.IsMatch(Grid.At(row, column));

        public void Take((double Value, bool Currency, bool Grouped, int Decimals) n)
        {
            Currency |= n.Currency;
            Grouped |= n.Grouped;
        }

        /// <summary>The numbers ABOVE (or BELOW, LEFT, RIGHT) the formula: those that are not numbers next to it skipped, then numbers until one is not.</summary>
        public List<double> Direction(int dRow, int dColumn)
        {
            var found = new List<double>();
            var (row, column) = (Grid.Row + dRow, Grid.Column + dColumn);
            var started = false;
            while (row >= 0 && column >= 0 && row < Grid.Rows && column < Grid.Columns)
            {
                if (Numeric(Grid.At(row, column)) is { } n) { Take(n); found.Add(n.Value); started = true; }
                else if (started) break;
                (row, column) = (row + dRow, column + dColumn);
            }
            return found;
        }
    }

    // ---- the expression ----

    private sealed class Parser
    {
        private readonly List<string> _tokens;
        private readonly Context _context;
        private int _at;

        public Parser(string formula, Context context)
        {
            _context = context;
            var text = formula.Trim();
            if (text.StartsWith('=')) text = text[1..];
            _tokens = Tokens(text);
        }

        private static List<string> Tokens(string text)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (char.IsDigit(c) || c == '.')
                {
                    var start = i;
                    while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.')) i++;
                    tokens.Add(text[start..i]);
                    continue;
                }
                if (char.IsLetter(c))
                {
                    var start = i;
                    while (i < text.Length && char.IsLetterOrDigit(text[i])) i++;
                    tokens.Add(text[start..i].ToUpperInvariant());
                    continue;
                }
                if (i + 1 < text.Length && text.Substring(i, 2) is "<=" or ">=" or "<>") { tokens.Add(text.Substring(i, 2)); i += 2; continue; }
                tokens.Add(c.ToString());
                i++;
            }
            return tokens;
        }

        private string? Peek => _at < _tokens.Count ? _tokens[_at] : null;
        private string Next() => _at < _tokens.Count ? _tokens[_at++] : throw new FormulaError("!Unexpected End of Formula");
        private void Expect(string token)
        {
            var next = Next();
            if (next != token) throw new FormulaError("!Syntax Error, " + next);
        }

        public double Parse()
        {
            if (_tokens.Count == 0) throw new FormulaError("!Unexpected End of Formula");
            var value = Comparison();
            if (Peek is { } extra) throw new FormulaError("!Syntax Error, " + extra);
            return value;
        }

        private double Comparison()
        {
            var left = Sum();
            while (Peek is "=" or "<" or ">" or "<=" or ">=" or "<>")
            {
                var op = Next();
                var right = Sum();
                left = op switch
                {
                    "=" => left == right, "<" => left < right, ">" => left > right,
                    "<=" => left <= right, ">=" => left >= right, _ => left != right,
                } ? 1 : 0;
            }
            return left;
        }

        private double Sum()
        {
            var left = Product();
            while (Peek is "+" or "-")
                left = Next() == "+" ? left + Product() : left - Product();
            return left;
        }

        private double Product()
        {
            var left = Power();
            while (Peek is "*" or "/")
            {
                var op = Next();
                var right = Power();
                if (op == "/" && right == 0) throw new FormulaError("!Zero Divide");
                left = op == "*" ? left * right : left / right;
            }
            return left;
        }

        private double Power()
        {
            var left = Unary();
            while (Peek == "^") { Next(); left = Math.Pow(left, Unary()); }
            return left;
        }

        private double Unary()
        {
            if (Peek == "-") { Next(); return -Unary(); }
            if (Peek == "+") { Next(); return Unary(); }
            var value = Primary();
            while (Peek == "%") { Next(); value /= 100; }
            return value;
        }

        private double Primary()
        {
            var token = Next();
            if (token == "(")
            {
                var inner = Comparison();
                Expect(")");
                return inner;
            }
            if (char.IsDigit(token[0]) || token[0] == '.')
            {
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) throw new FormulaError("!Syntax Error, " + token);
                var point = token.IndexOf('.');
                if (point >= 0) _context.LiteralDecimals = Math.Max(_context.LiteralDecimals, token.Length - point - 1);
                return number;
            }
            if (token == "TRUE") { OptionalEmptyCall(); return 1; }
            if (token == "FALSE") { OptionalEmptyCall(); return 0; }
            if (Functions.Contains(token) && Peek == "(") return Call(token);
            if (CellOf(token) is { } cell)
                return _context.Cell(cell.Row, cell.Column);
            throw new FormulaError("!Syntax Error, " + (Peek ?? token));
        }

        private void OptionalEmptyCall()
        {
            if (Peek != "(") return;
            Next();
            Expect(")");
        }

        /// <summary>A function's arguments: each a list of numbers (a range or a direction gives several).</summary>
        private double Call(string name)
        {
            Expect("(");
            var lists = new List<List<double>>();
            var defined = true;
            if (Peek != ")")
            {
                while (true)
                {
                    if (name == "DEFINED")
                    {
                        try { lists.Add(Argument()); } catch (FormulaError) { defined = false; while (Peek is not (null or ")")) Next(); }
                    }
                    else lists.Add(Argument());
                    if (Peek == ",") { Next(); continue; }
                    break;
                }
            }
            Expect(")");
            var all = lists.SelectMany(l => l).ToList();
            double One(int k) => k < lists.Count && lists[k].Count > 0 ? lists[k][0] : 0;
            return name switch
            {
                "SUM" => all.Sum(),
                "AVERAGE" => all.Count == 0 ? 0 : all.Average(),
                "COUNT" => all.Count,
                "MAX" => all.Count == 0 ? 0 : all.Max(),
                "MIN" => all.Count == 0 ? 0 : all.Min(),
                "PRODUCT" => all.Count == 0 ? 0 : all.Aggregate(1.0, (a, b) => a * b),
                "ABS" => Math.Abs(One(0)),
                "INT" => Math.Truncate(One(0)),
                "SIGN" => Math.Sign(One(0)),
                "ROUND" => Math.Round(One(0), (int)One(1), MidpointRounding.AwayFromZero),
                "MOD" => One(1) == 0 ? throw new FormulaError("!Zero Divide") : One(0) % One(1),
                "AND" => One(0) != 0 && One(1) != 0 ? 1 : 0,
                "OR" => One(0) != 0 || One(1) != 0 ? 1 : 0,
                "NOT" => One(0) == 0 ? 1 : 0,
                "IF" => One(0) != 0 ? One(1) : One(2),
                "DEFINED" => defined ? 1 : 0,
                "TRUE" => 1,
                "FALSE" => 0,
                _ => throw new FormulaError("!Syntax Error, " + name),
            };
        }

        /// <summary>One argument: ABOVE and its kin, a range of cells, or an expression.</summary>
        private List<double> Argument()
        {
            switch (Peek)
            {
                case "ABOVE": Next(); return _context.Direction(-1, 0);
                case "BELOW": Next(); return _context.Direction(1, 0);
                case "LEFT": Next(); return _context.Direction(0, -1);
                case "RIGHT": Next(); return _context.Direction(0, 1);
            }
            if (Peek is { } first && CellOf(first) is { } from && _at + 2 < _tokens.Count && _tokens[_at + 1] == ":" && CellOf(_tokens[_at + 2]) is { } to)
            {
                _at += 3;
                var values = new List<double>();
                for (var r = Math.Min(from.Row, to.Row); r <= Math.Max(from.Row, to.Row); r++)
                    for (var c = Math.Min(from.Column, to.Column); c <= Math.Max(from.Column, to.Column); c++)
                        if (_context.HasNumber(r, c)) values.Add(_context.Cell(r, c));
                return values;
            }
            return new List<double> { Comparison() };
        }

        /// <summary>A cell named as Word names them: its column's letters, then its row's number, from A1.</summary>
        private static (int Row, int Column)? CellOf(string token)
        {
            var letters = 0;
            while (letters < token.Length && char.IsLetter(token[letters])) letters++;
            if (letters == 0 || letters > 2 || letters == token.Length || !int.TryParse(token[letters..], out var row) || row < 1) return null;
            var column = 0;
            foreach (var c in token[..letters]) column = column * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
            return (row - 1, column - 1);
        }
    }

    // ---- showing the result ----

    private static string Show(double value, string picture, Context context)
    {
        if (picture.Length > 0) return Picture(value, picture);
        if (context.Currency) return Picture(value, "$#,##0.00;($#,##0.00)").Replace(" ", "");
        var decimals = Math.Max(2, context.LiteralDecimals);
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        var text = rounded.ToString(context.Grouped ? "#,##0." + new string('#', decimals) : "0." + new string('#', decimals), CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    /// <summary>
    /// A number in a Word number picture: sections for positive, negative and
    /// zero split at ';'; 0 a digit always shown, # one shown when there is
    /// one and a space when not, a ',' grouping the whole number in threes,
    /// '.' the decimal point; anything else, % and $ among it, as it is.
    /// </summary>
    public static string Picture(double value, string picture)
    {
        var sections = picture.Split(';');
        var section = sections[0];
        var negativeSection = value < 0 && sections.Length > 1;
        if (negativeSection) section = sections[1];
        else if (value == 0 && sections.Length > 2) section = sections[2];
        var number = negativeSection ? Math.Abs(value) : value;

        var point = section.IndexOf('.');
        var integerPart = point < 0 ? section : section[..point];
        var decimalPart = point < 0 ? "" : section[(point + 1)..];
        var decimals = decimalPart.Count(c => c is '0' or '#');
        var rounded = Math.Round(Math.Abs(number), decimals, MidpointRounding.AwayFromZero);
        var digits = rounded.ToString("F" + decimals, CultureInfo.InvariantCulture);
        var whole = digits.Split('.')[0];
        var fraction = decimals > 0 ? digits.Split('.')[1] : "";
        if (whole == "0" && integerPart.Count(c => c == '0') == 0) whole = "";

        // The whole number: placeholders filled from the right; more digits than places go before them.
        var places = integerPart.Count(c => c is '0' or '#');
        var grouped = integerPart.Contains(',');
        var firstPlace = integerPart.IndexOfAny(new[] { '0', '#', ',' });
        var lastPlace = integerPart.LastIndexOfAny(new[] { '0', '#', ',' });
        var prefix = firstPlace < 0 ? integerPart : integerPart[..firstPlace];
        var suffix = lastPlace < 0 ? "" : integerPart[(lastPlace + 1)..];
        var placeChars = firstPlace < 0 ? "" : integerPart[firstPlace..(lastPlace + 1)].Replace(",", "");
        var shown = new StringBuilder();
        var digitIndex = whole.Length - 1;
        var digitsShown = new List<char>();
        for (var k = placeChars.Length - 1; k >= 0; k--)
        {
            if (digitIndex >= 0) digitsShown.Insert(0, whole[digitIndex--]);
            else digitsShown.Insert(0, placeChars[k] == '0' ? '0' : ' ');
        }
        while (digitIndex >= 0) digitsShown.Insert(0, whole[digitIndex--]);
        // Grouping between real digits only, in threes from the right.
        var realDigits = digitsShown.Count(char.IsDigit);
        var seen = 0;
        foreach (var c in digitsShown)
        {
            shown.Append(c);
            if (char.IsDigit(c))
            {
                seen++;
                if (grouped && seen < realDigits && (realDigits - seen) % 3 == 0) shown.Append(',');
            }
        }

        var result = new StringBuilder();
        if (value < 0 && !negativeSection) result.Append('-');
        result.Append(prefix.Replace("\"", "")).Append(shown).Append(suffix.Replace("\"", ""));
        if (point >= 0)
        {
            result.Append('.');
            var f = 0;
            foreach (var c in decimalPart)
                result.Append(c is '0' or '#' ? (f < fraction.Length ? fraction[f++] : '0') : c);
        }
        return result.ToString();
    }

    // ---- in a document ----

    /// <summary>A formula's table, as its cells' text (a formula there showing its result), and its place in it; None outside a table.</summary>
    public static Grid GridFor(IReadOnlyList<Paragraph> paragraphs, int index)
    {
        var levels = paragraphs[index].Format.TableLevels();
        if (levels.Count == 0) return Grid.None;
        var depth = levels.Count - 1;
        var region = TableRegions.InnermostAt(TableRegions.FindNested(paragraphs), index);
        if (region == null) return Grid.None;
        var cells = new List<IReadOnlyList<string>>();
        for (var r = 0; r < region.RowCount; r++)
        {
            var row = new List<string>();
            for (var c = 0; c < region.ColumnCount; c++)
            {
                var anchor = region.CellAt(r, c);
                row.Add(anchor == null || anchor.Row != r || anchor.Column != c ? "" :
                    string.Join(" ", region.Cell(r, c).Where(i => paragraphs[i].Format.TableDepth == region.Depth + 1).Select(i => TextOf(paragraphs[i]))).Trim());
            }
            cells.Add(row);
        }
        var cell = levels[depth].Cell;
        return new Grid(cells, cell.Row, cell.Column);
    }

    private static string TextOf(Paragraph paragraph) =>
        string.Concat(paragraph.Runs.Select(r => r.DateField is { Kind: DateFieldKind.Formula } f ? f.Result : r.Length != r.Text.Length ? "" : r.Text));

    /// <summary>
    /// Every formula worked out again, in the document's order (one feeding a
    /// later one), as Word's Update Field does: the paragraphs with the new
    /// results, the same objects where nothing changed; null when none did.
    /// </summary>
    public static List<Paragraph>? UpdateAll(IReadOnlyList<Paragraph> paragraphs)
    {
        if (!paragraphs.Any(p => p.Runs.Any(r => r.DateField is { Kind: DateFieldKind.Formula }))) return null;
        var result = paragraphs.ToList();
        var changed = false;
        for (var i = 0; i < result.Count; i++)
        {
            if (!result[i].Runs.Any(r => r.DateField is { Kind: DateFieldKind.Formula })) continue;
            var grid = GridFor(result, i);
            var runs = result[i].Runs.Select(r =>
            {
                if (r.DateField is not { Kind: DateFieldKind.Formula } f) return r;
                var shown = Evaluate(f.Formula, f.Picture, grid);
                return shown == f.Result ? r : Run.ForDateField(f with { Result = shown }, r.Format);
            }).ToList();
            if (runs.SequenceEqual(result[i].Runs)) continue;
            result[i] = new Paragraph(runs, result[i].Format);
            changed = true;
        }
        return changed ? result : null;
    }
}
