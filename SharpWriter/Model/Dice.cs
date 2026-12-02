using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>One die thrown: what it came up, and whether it counts (a dropped die does not).</summary>
public sealed record DieRoll(int Sides, int Value, bool Kept = true);

/// <summary>
/// One part of a roll: dice of one size (2d6, 4d6 keep 3), or a number added
/// or taken away. <see cref="Sign"/> is +1 or -1.
/// </summary>
public sealed record DiceTerm(int Sign, int Count, int Sides, DiceKeep Keep = DiceKeep.All, int KeepCount = 0, int Constant = 0)
{
    public bool IsConstant => Sides == 0;

    /// <summary>The term as written, without its sign: "2d6", "4d6dl1", "d%", "3".</summary>
    public string Text => IsConstant
        ? Constant.ToString(CultureInfo.InvariantCulture)
        : (Count == 1 ? "" : Count.ToString(CultureInfo.InvariantCulture)) + "d" + (Sides == 100 && Count == 1 ? "%" : Sides.ToString(CultureInfo.InvariantCulture)) + Keep switch
        {
            DiceKeep.Highest => "kh" + KeepCount,
            DiceKeep.Lowest => "kl" + KeepCount,
            _ => "",
        };

    /// <summary>How many of the dice count.</summary>
    public int Counted => Keep == DiceKeep.All ? Count : Math.Min(KeepCount, Count);
}

/// <summary>Which of a term's dice count: all, or the highest or lowest so many.</summary>
public enum DiceKeep { All, Highest, Lowest }

/// <summary>A term rolled: its dice (constants have none) and what it adds.</summary>
public sealed record RolledTerm(DiceTerm Term, IReadOnlyList<DieRoll> Dice, int Value);

/// <summary>A roll made: the expression, each part, and the total.</summary>
public sealed record DiceResult(string Expression, IReadOnlyList<RolledTerm> Terms, int Total)
{
    /// <summary>
    /// How it came out, part by part: "[4, 3] + 1"; a dropped die in brackets
    /// of its own, "[6, 5, 3, (1)]".
    /// </summary>
    public string Breakdown
    {
        get
        {
            var sb = new StringBuilder();
            for (var i = 0; i < Terms.Count; i++)
            {
                var term = Terms[i];
                if (i > 0 || term.Term.Sign < 0) sb.Append(term.Term.Sign < 0 ? (i > 0 ? " − " : "−") : " + ");
                sb.Append(term.Term.IsConstant
                    ? term.Term.Constant.ToString(CultureInfo.InvariantCulture)
                    : "[" + string.Join(", ", term.Dice.Select(d => d.Kept ? d.Value.ToString(CultureInfo.InvariantCulture) : $"({d.Value})")) + "]");
            }
            return sb.ToString();
        }
    }

    /// <summary>"2d6+1 = 8: [4, 3] + 1", as the history and the status bar say it.</summary>
    public string Described => $"{Expression} = {Total.ToString(CultureInfo.InvariantCulture)}: {Breakdown}";

    /// <summary>What Insert puts in the text: the total, then the roll, as a stat block writes hit points: "8 (2d6+1)".</summary>
    public string ForText => $"{Total.ToString(CultureInfo.InvariantCulture)} ({Expression})";

    /// <summary>
    /// A lone d20 that counts and came up 20 or 1: a natural 20 (5e's
    /// critical hit, DCC's crit) or a natural 1 (a miss; DCC's fumble).
    /// Null otherwise.
    /// </summary>
    public string? Natural
    {
        get
        {
            var d20s = Terms.Where(t => t.Term.Sides == 20).SelectMany(t => t.Dice).Where(d => d.Kept).ToList();
            if (d20s.Count != 1) return null;
            return d20s[0].Value switch { 20 => "A natural 20!", 1 => "A natural 1.", _ => null };
        }
    }
}

/// <summary>
/// Dice for 5e and DCC: expressions as their books write them — 2d6+1, d20,
/// d%, 4d6 drop the lowest (4d6dl1), advantage (2d20kh1) — and DCC's dice
/// chain, d3 to d30, which a roll steps up or down.
/// </summary>
public static class Dice
{
    /// <summary>The dice the dialog offers: DCC's chain with d2 and d100 about it.</summary>
    public static readonly IReadOnlyList<int> Offered = new[] { 2, 3, 4, 5, 6, 7, 8, 10, 12, 14, 16, 20, 24, 30, 100 };

    /// <summary>DCC's dice chain, smallest to largest.</summary>
    public static readonly IReadOnlyList<int> Chain = new[] { 3, 4, 5, 6, 7, 8, 10, 12, 14, 16, 20, 24, 30 };

    /// <summary>The most dice one term may throw, and the most sides a die may have.</summary>
    public const int MostDice = 1000, MostSides = 10000;

    /// <summary>A die thrown: 1 to its sides. Replaceable, so tests can say what comes up.</summary>
    public static Func<int, int> Throw { get; set; } = sides => Random.Shared.Next(1, sides + 1);

    private static readonly Regex Token = new(
        @"\G\s*(?:(?<sign>[+\-−–])\s*)?(?:(?<count>\d+)?\s*[dD]\s*(?<sides>\d+|%)(?:\s*(?<keep>kh|kl|dh|dl|k)\s*(?<keepCount>\d+)?)?|(?<number>\d+))\s*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// An expression read: its terms, or why it cannot be. Also takes the
    /// words "advantage" and "disadvantage" (2d20 keeping the higher or the
    /// lower), and "adv"/"dis", alone or with a modifier: "adv+5".
    /// </summary>
    public static (IReadOnlyList<DiceTerm>? Terms, string? Error) Parse(string expression)
    {
        var text = expression.Trim();
        var words = Regex.Match(text, @"^(advantage|adv|disadvantage|dis)\b(.*)$", RegexOptions.IgnoreCase);
        if (words.Success)
        {
            var advantage = words.Groups[1].Value.StartsWith("adv", StringComparison.OrdinalIgnoreCase);
            text = (advantage ? "2d20kh1" : "2d20kl1") + words.Groups[2].Value;
        }
        if (text.Length == 0) return (null, "Type a roll: 2d6+1, d20, 4d6dl1, d%, adv.");

        var terms = new List<DiceTerm>();
        var at = 0;
        while (at < text.Length)
        {
            var match = Token.Match(text, at);
            if (!match.Success || match.Length == 0) return (null, $"Not a roll from “{text[at..].Trim()}”: write dice as 2d6, d20 or d%, with + or − between.");
            var hasSign = match.Groups["sign"].Success;
            if (terms.Count > 0 && !hasSign) return (null, $"A + or − is needed before “{match.Value.Trim()}”.");
            var sign = hasSign && match.Groups["sign"].Value != "+" ? -1 : 1;
            at += match.Length;

            if (match.Groups["number"].Success)
            {
                if (!int.TryParse(match.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > 1_000_000)
                    return (null, "That number is too big.");
                terms.Add(new DiceTerm(sign, 0, 0, Constant: number));
                continue;
            }

            var count = match.Groups["count"].Success ? int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture) : 1;
            var sides = match.Groups["sides"].Value == "%" ? 100 : int.TryParse(match.Groups["sides"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : -1;
            if (count < 1 || count > MostDice) return (null, $"Roll 1 to {MostDice} dice at a time.");
            if (sides < 1 || sides > MostSides) return (null, $"A die has 1 to {MostSides} sides.");

            var keep = DiceKeep.All;
            var keepCount = 0;
            if (match.Groups["keep"].Success)
            {
                var n = match.Groups["keepCount"].Success ? int.Parse(match.Groups["keepCount"].Value, CultureInfo.InvariantCulture) : 1;
                (keep, keepCount) = match.Groups["keep"].Value.ToLowerInvariant() switch
                {
                    "kl" => (DiceKeep.Lowest, n),
                    "dl" => (DiceKeep.Highest, count - n),   // dropping the lowest keeps the highest
                    "dh" => (DiceKeep.Lowest, count - n),
                    _ => (DiceKeep.Highest, n),
                };
                if (keepCount < 1 || keepCount > count) return (null, $"Keep 1 to {count} of {count} dice.");
                if (keepCount == count) keep = DiceKeep.All;
            }
            terms.Add(new DiceTerm(sign, count, sides, keep, keepCount));
        }
        if (terms.All(t => t.IsConstant)) return (null, "There are no dice in that: write one as d20, 2d6 or d%.");
        return (terms, null);
    }

    /// <summary>Terms written back as an expression: "2d6+1", "2d20kh1-2".</summary>
    public static string Write(IReadOnlyList<DiceTerm> terms)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < terms.Count; i++)
        {
            if (terms[i].Sign < 0) sb.Append('-');
            else if (i > 0) sb.Append('+');
            sb.Append(terms[i].Text);
        }
        return sb.ToString();
    }

    /// <summary>Rolls an expression; null with the reason when it is not one.</summary>
    public static (DiceResult? Result, string? Error) Roll(string expression)
    {
        var (terms, error) = Parse(expression);
        if (terms == null) return (null, error);
        // Said as it was written ("4d6dl1", "adv"), only its spacing tidied.
        return (Roll(terms) with { Expression = Regex.Replace(expression.Trim(), @"\s+", "") }, null);
    }

    /// <summary>Rolls terms already read.</summary>
    public static DiceResult Roll(IReadOnlyList<DiceTerm> terms)
    {
        var rolled = new List<RolledTerm>();
        foreach (var term in terms)
        {
            if (term.IsConstant)
            {
                rolled.Add(new RolledTerm(term, Array.Empty<DieRoll>(), term.Sign * term.Constant));
                continue;
            }
            var values = Enumerable.Range(0, term.Count).Select(_ => Math.Clamp(Throw(term.Sides), 1, term.Sides)).ToList();

            // Which count: the highest or lowest so many, the first of equals kept.
            var kept = new bool[values.Count];
            var order = Enumerable.Range(0, values.Count);
            order = term.Keep == DiceKeep.Lowest ? order.OrderBy(i => values[i]).ThenBy(i => i) : order.OrderByDescending(i => values[i]).ThenBy(i => i);
            foreach (var i in order.Take(term.Counted)) kept[i] = true;

            var dice = values.Select((v, i) => new DieRoll(term.Sides, v, kept[i])).ToList();
            rolled.Add(new RolledTerm(term, dice, term.Sign * dice.Where(d => d.Kept).Sum(d => d.Value)));
        }
        return new DiceResult(Write(terms), rolled, rolled.Sum(t => t.Value));
    }

    /// <summary>The least and most a roll can come to.</summary>
    public static (int Least, int Most) Range(IReadOnlyList<DiceTerm> terms)
    {
        int least = 0, most = 0;
        foreach (var t in terms)
        {
            var (low, high) = t.IsConstant ? (t.Constant, t.Constant) : (t.Counted, t.Counted * t.Sides);
            if (t.Sign > 0) { least += low; most += high; }
            else { least -= high; most -= low; }
        }
        return (least, most);
    }

    /// <summary>
    /// The expression with each die moved <paramref name="steps"/> along DCC's
    /// dice chain (d20 up one is d24, down one d16), as the judge calls for;
    /// a die off the chain, or at its end, stays. Null when it is not a roll.
    /// </summary>
    public static string? Step(string expression, int steps)
    {
        var (terms, _) = Parse(expression);
        if (terms == null) return null;
        return Write(terms.Select(t =>
        {
            var at = t.IsConstant ? -1 : IndexOf(Chain, t.Sides);
            return at < 0 ? t : t with { Sides = Chain[Math.Clamp(at + steps, 0, Chain.Count - 1)] };
        }).ToList());
    }

    private static int IndexOf(IReadOnlyList<int> list, int value)
    {
        for (var i = 0; i < list.Count; i++) if (list[i] == value) return i;
        return -1;
    }

    // A roll written in a line: "2d6", "1d8 + 2", "d20", "4d6dl1", "d%".
    // Not inside a word, so "nd6x" or "Fd2" are left alone.
    private static readonly Regex InText = new(
        @"(?<![\p{L}\p{N}_])\d{0,4}[dD](?:\d{1,5}|%)(?:(?:kh|kl|dh|dl|k)\d{0,3})?(?:\s?[+\-−–]\s?\d{1,6}(?![dD\p{L}\p{N}]))?(?![\p{L}\p{N}_])",
        RegexOptions.Compiled);

    /// <summary>
    /// The roll written at <paramref name="index"/> in a line of text, with
    /// where it is, if there is one there (just after its end counts too).
    /// </summary>
    public static (int Start, int Length, string Expression)? ExpressionAt(string text, int index)
    {
        foreach (Match match in InText.Matches(text))
        {
            if (index < match.Index || index > match.Index + match.Length) continue;
            var written = match.Value;
            if (Parse(written).Terms == null) continue;
            return (match.Index, match.Length, Regex.Replace(written, @"\s", "").Replace('−', '-').Replace('–', '-'));
        }
        return null;
    }
}
