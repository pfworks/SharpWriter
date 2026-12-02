using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpWriter;

/// <summary>Find's options (Phase 62): Word's, and #Writer's .NET patterns.</summary>
public sealed record SearchOptions(bool MatchCase = false, bool WholeWord = false, bool UseRegex = false,
                                   bool Wildcards = false, bool Prefix = false, bool Suffix = false);

/// <summary>
/// Word's Find syntax (Phase 62) made into .NET patterns, every rule one Word
/// showed (hidden Word, Find.Execute on a known text):
/// <list type="bullet">
/// <item>its special characters, in plain text and with wildcards: ^p a
/// paragraph mark, ^t a tab, ^l a line break, ^? any character, ^# any digit,
/// ^$ any letter, ^w white space, ^s a non-breaking space, ^~ a non-breaking
/// hyphen, ^- an optional hyphen, ^+ an em dash, ^= an en dash, ^f a footnote
/// mark, ^e an endnote mark, ^g a picture, ^^ a caret, ^0013 a character by its code;</item>
/// <item>its wildcards: ? any one character, * any run of them (as few as
/// will do, across paragraphs), @ one or more of what is before, {n}, {n,},
/// {n,m}, [abc], [a-z], [!a-z], &lt; and &gt; a word's start and end (an
/// apostrophe within it), ( ) a group, \ the next character as it is;
/// always case-sensitive;</item>
/// <item>its replacements: those characters, ^&amp; the text found, and with
/// wildcards \1 to \9 the groups.</item>
/// </list>
/// </summary>
public static class WordSearch
{
    private const string WordCharacter = @"[\p{L}\p{Nd}'’_]";

    /// <summary>A special character's pattern, or null when it is not one Word has; <paramref name="code"/> the letter after ^.</summary>
    private static string? SpecialPattern(char code, bool wildcards) => code switch
    {
        'p' => @"\n",
        't' => @"\t",
        'l' => @"\u2028",
        '?' when !wildcards => @"[^\n]",
        '#' when !wildcards => @"[0-9]",
        '$' when !wildcards => @"\p{L}",
        'w' => @"[ \t\u00A0\u2002-\u200A]+",
        's' => @"\u00A0",
        '~' => @"\u2011",
        '-' => @"\u00AD",
        '+' => @"\u2014",
        '=' => @"\u2013",
        'f' => @"\uE000",
        'e' => @"\uE001",
        'g' => @"\uE002",
        '^' => @"\^",
        _ => null,
    };

    /// <summary>What #Writer says of a special character Word has and it cannot find: what it is instead.</summary>
    private static string? NotACharacter(char code) => code switch
    {
        'm' => "A page break is not a character in #Writer: it is a paragraph's (Format ▸ Line and Page Breaks).",
        'n' => "A column break is not a character in #Writer: it is a paragraph's.",
        'b' => "A section break is not a character in #Writer: Insert ▸ Section Break makes one.",
        'c' => "^c (the clipboard) goes in Replace with only.",
        '&' => "^& (the text found) goes in Replace with only.",
        _ => null,
    };

    /// <summary>A code by number after ^ ("^0013", "^9"), as Word takes one: 13 is a paragraph mark.</summary>
    private static (string Pattern, int Length)? Numbered(string term, int at)
    {
        var digits = 0;
        while (at + digits < term.Length && digits < 5 && char.IsDigit(term[at + digits])) digits++;
        if (digits == 0 || !int.TryParse(term.AsSpan(at, digits), NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is <= 0 or > 0xFFFF) return null;
        return (value switch { 13 or 10 => @"\n", 11 => @"\u2028", _ => Regex.Escape(((char)value).ToString()) }, digits);
    }

    /// <summary>Plain text with Word's special characters, as a pattern; or why it is not one.</summary>
    public static (string Pattern, string? Error) Special(string term)
    {
        var pattern = new StringBuilder();
        for (var i = 0; i < term.Length; i++)
        {
            var c = term[i];
            if (c != '^' || i + 1 >= term.Length) { pattern.Append(Regex.Escape(c.ToString())); continue; }
            if (Numbered(term, i + 1) is { } numbered) { pattern.Append(numbered.Pattern); i += numbered.Length; continue; }
            var code = char.ToLowerInvariant(term[i + 1]);
            if (SpecialPattern(code, wildcards: false) is { } special) { pattern.Append(special); i++; continue; }
            return ("", NotACharacter(code) ?? $"^{term[i + 1]} is not a special character. Choose one from Special.");
        }
        return (pattern.ToString(), null);
    }

    /// <summary>Word's wildcards, as a pattern; or Word's own message for one that is not right.</summary>
    public static (string Pattern, string? Error) Wildcards(string term)
    {
        const string invalid = "The Find What text contains a Pattern Match expression which is not valid.";
        var pattern = new StringBuilder();
        var depth = 0;
        for (var i = 0; i < term.Length; i++)
        {
            var c = term[i];
            switch (c)
            {
                case '?': pattern.Append(@"[\s\S]"); break;
                case '*': pattern.Append(@"[\s\S]*?"); break;
                case '@': pattern.Append('+'); break;
                case '<': pattern.Append($"(?<!{WordCharacter})(?={WordCharacter})"); break;
                case '>': pattern.Append($"(?<={WordCharacter})(?!{WordCharacter})"); break;
                case '(': depth++; pattern.Append('('); break;
                case ')': if (--depth < 0) return ("", invalid); pattern.Append(')'); break;
                case '{':
                {
                    var close = term.IndexOf('}', i);
                    if (close < 0 || !Regex.IsMatch(term[(i + 1)..close], @"^\d+(,\d*)?$")) return ("", invalid);
                    pattern.Append(term, i, close - i + 1);
                    i = close;
                    break;
                }
                case '[':
                {
                    var close = term.IndexOf(']', i + 1);
                    if (close < 0) return ("", invalid);
                    var inside = term[(i + 1)..close];
                    var negated = inside.StartsWith('!');
                    if (negated) inside = inside[1..];
                    var set = new StringBuilder(negated ? "[^" : "[");
                    for (var k = 0; k < inside.Length; k++)
                    {
                        var ch = inside[k];
                        if (ch == '\\' && k + 1 < inside.Length) { set.Append(Regex.Escape(inside[++k].ToString())); continue; }
                        set.Append(ch is '-' ? "-" : ch is '^' or '[' or ']' or '\\' ? "\\" + ch : ch.ToString());
                    }
                    pattern.Append(set).Append(']');
                    i = close;
                    break;
                }
                case '\\':
                    if (i + 1 >= term.Length) return ("", invalid);
                    pattern.Append(Regex.Escape(term[++i].ToString()));
                    break;
                case '^' when i + 1 < term.Length:
                {
                    if (Numbered(term, i + 1) is { } numbered) { pattern.Append(numbered.Pattern); i += numbered.Length; break; }
                    var code = char.ToLowerInvariant(term[i + 1]);
                    if (SpecialPattern(code, wildcards: true) is not { } special) return ("", NotACharacter(code) ?? invalid);
                    pattern.Append(special);
                    i++;
                    break;
                }
                default: pattern.Append(Regex.Escape(c.ToString())); break;
            }
        }
        return depth != 0 ? ("", invalid) : (pattern.ToString(), null);
    }

    /// <summary>
    /// A replacement given the found text's capitals, as Word's Replace does
    /// with Match case off (hidden Word: "CAT" and "C" make "DOG", "Cat" and
    /// "Cats" make "Dog", "Dogs", "big dog" for "Cat" is "Big dog"); text
    /// found in small letters, or a mixture, leaves it as typed.
    /// </summary>
    public static string MatchCaseOf(string found, string replacement)
    {
        var letters = found.Where(char.IsLetter).ToList();
        if (letters.Count == 0 || replacement.Length == 0) return replacement;
        if (letters.All(char.IsUpper)) return replacement.ToUpper(CultureInfo.CurrentCulture);
        var first = replacement.IndexOf(replacement.FirstOrDefault(char.IsLetter));
        if (char.IsUpper(letters[0]) && first >= 0)
            return replacement[..first] + char.ToUpper(replacement[first], CultureInfo.CurrentCulture) + replacement[(first + 1)..];
        return replacement;
    }

    /// <summary>
    /// A replacement in Word's syntax: its special characters, ^&amp; the text
    /// found, and, with wildcards' <paramref name="captures"/>, \1 to \9.
    /// </summary>
    public static string Replacement(string replacement, string found, Match? captures)
    {
        if (replacement.IndexOf('^') < 0 && (captures == null || replacement.IndexOf('\\') < 0)) return replacement;
        var sb = new StringBuilder(replacement.Length);
        for (var i = 0; i < replacement.Length; i++)
        {
            var c = replacement[i];
            if (c == '\\' && captures != null && i + 1 < replacement.Length)
            {
                var next = replacement[i + 1];
                if (char.IsDigit(next) && next != '0') { sb.Append(captures.Groups[next - '0'].Value); i++; continue; }
                sb.Append(next);
                i++;
                continue;
            }
            if (c != '^' || i + 1 >= replacement.Length) { sb.Append(c); continue; }
            var code = replacement[i + 1];
            string? text = char.ToLowerInvariant(code) switch
            {
                'p' => "\n", 't' => "\t", 'l' => "\u2028", 's' => "\u00A0", '~' => "\u2011", '-' => "\u00AD",
                '+' => "\u2014", '=' => "\u2013", '^' => "^", '&' => found,
                _ => null,
            };
            if (text == null && char.IsDigit(code) && Numbered(replacement, i + 1) is { } numbered)
            {
                var digits = numbered.Length;
                var value = int.Parse(replacement.AsSpan(i + 1, digits), CultureInfo.InvariantCulture);
                sb.Append(value is 13 or 10 ? "\n" : value == 11 ? "\u2028" : ((char)value).ToString());
                i += digits;
                continue;
            }
            if (text == null) { sb.Append(c); continue; }
            sb.Append(text);
            i++;
        }
        return sb.ToString();
    }
}
