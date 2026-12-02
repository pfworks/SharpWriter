using System;
using System.Collections.Generic;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// An equation's LaTeX as the typesetter takes it.
///
/// CSharpMath knows the core of TeX's maths but not every amsmath command a
/// paper uses. Each one it lacks that has an equal, or a close one, it has is
/// rewritten here — \tfrac to \frac, \lvert to |, \boldsymbol to \mathbf,
/// \overset{a}{b} to b with a above — for drawing and for Word's equations
/// only. The equation keeps what was written, so a .tex export gives it back
/// as it came. Checked against CSharpMath; UI-free, so tested.
/// </summary>
public static class MathLatex
{
    /// <summary>Commands with no argument, renamed: from, to.</summary>
    private static readonly (string From, string To)[] Renamed =
    {
        ("tfrac", @"\frac"), ("dfrac", @"\frac"), ("cfrac", @"\frac"), ("tbinom", @"\binom"), ("dbinom", @"\binom"),
        ("lvert", "|"), ("rvert", "|"), ("lVert", @"\|"), ("rVert", @"\|"), ("vert", "|"), ("Vert", @"\|"),
        ("implies", @"\Rightarrow"), ("impliedby", @"\Leftarrow"), ("lnot", @"\neg"), ("smallint", @"\int"),
        ("boldsymbol", @"\mathbf"), ("bm", @"\mathbf"), ("mathscr", @"\mathcal"), ("mathbfit", @"\mathbf"),
        ("textbf", @"\mathbf"), ("textit", @"\mathit"), ("textrm", @"\mathrm"), ("textsf", @"\mathsf"), ("texttt", @"\mathtt"),
        ("textup", @"\mathrm"), ("textnormal", @"\mathrm"),
        ("bmod", @"\mathrm{mod}"), ("mod", @"\quad\mathrm{mod}\;"), ("prime", "'"),
        ("dotsc", @"\ldots"), ("dotsb", @"\cdots"), ("dotsm", @"\cdots"), ("dotsi", @"\cdots"), ("dotso", @"\ldots"),
    };

    /// <summary>Sizing commands that only make a delimiter bigger: dropped, the delimiter kept.</summary>
    private static readonly HashSet<string> Sizers = new()
    {
        "big", "Big", "bigg", "Bigg", "bigl", "bigr", "Bigl", "Bigr", "biggl", "biggr", "Biggl", "Biggr", "bigm", "Bigm",
    };

    /// <summary>The LaTeX, rewritten where CSharpMath lacks a command, for typesetting only.</summary>
    public static string ForTypesetting(string latex)
    {
        if (string.IsNullOrEmpty(latex) || !latex.Contains('\\')) return latex ?? "";

        var s = latex;
        s = s.Replace(@"\operatorname*", @"\operatorname").Replace(@"\not=", @"\neq").Replace(@"\not\in", @"\notin");
        s = s.Replace(@"\begin{smallmatrix}", @"\begin{matrix}").Replace(@"\end{smallmatrix}", @"\end{matrix}");
        // Centred lines are a one-column matrix; aligned lines each need an alignment point.
        s = s.Replace(@"\begin{gathered}", @"\begin{matrix}").Replace(@"\end{gathered}", @"\end{matrix}");
        s = AlignEveryLine(s);

        s = Rewrite(s, (name, args) => name switch
        {
            // Something set above or below: a script carries it.
            "overset" or "stackrel" => (2, a => "{" + a[1] + "}^{" + a[0] + "}"),
            "underset" => (2, a => "{" + a[1] + "}_{" + a[0] + "}"),
            "xrightarrow" => (1, a => @"{\rightarrow}^{" + a[0] + "}"),
            "xleftarrow" => (1, a => @"{\leftarrow}^{" + a[0] + "}"),
            "underbrace" => (1, a => @"\underline{" + a[0] + "}"),
            "overbrace" => (1, a => @"\overline{" + a[0] + "}"),
            "overleftarrow" or "overleftrightarrow" => (1, a => @"\overline{" + a[0] + "}"),
            "overrightarrow" => (1, a => @"\vec{" + a[0] + "}"),
            "pmod" => (1, a => @"\quad(\mathrm{mod}\;" + a[0] + ")"),
            "substack" => (1, a => @"\begin{matrix} " + a[0] + @" \end{matrix}"),
            "textcolor" => (2, a => @"\color{" + a[0] + "}{" + a[1] + "}"),
            // Boxes, strike-outs and space-holders: the content, or nothing.
            "boxed" or "cancel" or "bcancel" or "xcancel" or "fbox" or "mbox" => (1, a => "{" + a[0] + "}"),
            "phantom" or "hphantom" or "vphantom" => (1, _ => ""),
            _ => (0, null),
        });

        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 >= s.Length || !char.IsLetter(s[i + 1])) { sb.Append(s[i]); continue; }
            var j = i + 1;
            while (j < s.Length && char.IsLetter(s[j])) j++;
            var name = s[(i + 1)..j];
            if (Sizers.Contains(name)) { i = j - 1; continue; }

            var renamed = Array.Find(Renamed, r => r.From == name).To;
            sb.Append(renamed ?? s[i..j]);
            i = j - 1;
        }
        return sb.ToString();
    }

    /// <summary>
    /// In aligned, a line with no &amp; — which LaTeX allows — gets one at its
    /// start: CSharpMath wants every line to have its two columns.
    /// </summary>
    private static string AlignEveryLine(string s)
    {
        const string open = @"\begin{aligned}", close = @"\end{aligned}";
        var at = s.IndexOf(open, StringComparison.Ordinal);
        if (at < 0) return s;
        var end = s.IndexOf(close, at, StringComparison.Ordinal);
        if (end < 0) return s;
        var body = s[(at + open.Length)..end];
        var lines = body.Split(@"\\");
        for (var i = 0; i < lines.Length; i++)
            if (!lines[i].Contains('&') && lines[i].Trim().Length > 0) lines[i] = " &" + lines[i];
        return s[..(at + open.Length)] + string.Join(@"\\", lines) + close + AlignEveryLine(s[(end + close.Length)..]);
    }

    /// <summary>
    /// Replaces each command the rule knows, with its arguments, by what the
    /// rule makes of them. An argument is a {group} or a single token.
    /// </summary>
    private static string Rewrite(string s, Func<string, string[], (int Count, Func<string[], string>? Make)> rule)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 >= s.Length || !char.IsLetter(s[i + 1])) { sb.Append(s[i]); continue; }
            var j = i + 1;
            while (j < s.Length && char.IsLetter(s[j])) j++;
            var name = s[(i + 1)..j];
            var (count, make) = rule(name, Array.Empty<string>());
            if (make == null) { sb.Append(s[i..j]); i = j - 1; continue; }

            var args = new string[count];
            var k = j;
            for (var a = 0; a < count; a++) args[a] = Argument(s, ref k);
            sb.Append(make(Array.ConvertAll(args, arg => Rewrite(arg, rule))));
            i = k - 1;
        }
        return sb.ToString();
    }

    /// <summary>The next argument from position i: a braced group's content, or one token. i ends after it.</summary>
    private static string Argument(string s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i >= s.Length) return "";
        if (s[i] == '{')
        {
            var depth = 0;
            var start = i + 1;
            for (; i < s.Length; i++)
            {
                if (s[i] == '\\') { i++; continue; }
                if (s[i] == '{') depth++;
                else if (s[i] == '}' && --depth == 0) return s[start..i++];
            }
            return s[start..];
        }
        if (s[i] == '\\')
        {
            var start = i++;
            while (i < s.Length && char.IsLetter(s[i])) i++;
            if (i == start + 1 && i < s.Length) i++;
            return s[start..i];
        }
        return s[i++].ToString();
    }
}
