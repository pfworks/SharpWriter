using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SharpWriter.Model;

/// <summary>One replacement in the AutoCorrect list: "teh" by "the", "(c)" by "©".</summary>
public sealed record AutoCorrectEntry(string From, string To);

/// <summary>
/// What AutoCorrect does, as Tools ▸ AutoCorrect Options sets it. Each kind
/// can be turned off by itself, and <see cref="Enabled"/> turns off the lot
/// (Tools ▸ AutoCorrect) without losing the choices.
/// </summary>
public sealed record AutoCorrectOptions
{
    public bool Enabled { get; init; } = true;
    public bool SmartQuotes { get; init; } = true;
    public bool Dashes { get; init; } = true;
    public bool Fractions { get; init; } = true;
    public bool CapitalizeSentences { get; init; } = true;
    public bool TwoInitialCapitals { get; init; } = true;
    public bool ReplaceText { get; init; } = true;
    public bool AutomaticLists { get; init; } = true;

    /// <summary>A web or e-mail address typed, then a space or Enter, becomes a link (Word's "Internet and network paths with hyperlinks").</summary>
    public bool LinkAddresses { get; init; } = true;
    public IReadOnlyList<AutoCorrectEntry> Entries { get; init; } = AutoCorrect.DefaultEntries;

    public static readonly AutoCorrectOptions Default = new();
}

/// <summary>A correction to make, in the paragraph text it was worked out from: replace Length characters at Start.</summary>
public sealed record Correction(int Start, int Length, string Replacement);

/// <summary>
/// AutoCorrect's rules, as Word has them, worked out from the paragraph's text
/// up to the caret just after a character was typed. Pure: the editor applies
/// what comes back as an undo step of its own, so Ctrl+Z gives back exactly
/// what was typed.
/// </summary>
public static class AutoCorrect
{
    /// <summary>Word's starting list, the symbols and the commonest slips.</summary>
    public static readonly IReadOnlyList<AutoCorrectEntry> DefaultEntries = new AutoCorrectEntry[]
    {
        new("(c)", "©"), new("(r)", "®"), new("(tm)", "™"), new("(e)", "€"), new("...", "…"),
        new("->", "→"), new("<-", "←"), new("=>", "⇒"), new("<=", "⇐"), new("<=>", "⇔"), new("<->", "↔"),
        new(":)", "☺"), new(":(", "☹"),
        new("i", "I"), new("teh", "the"), new("adn", "and"), new("hte", "the"), new("taht", "that"), new("thier", "their"),
        new("recieve", "receive"), new("recieved", "received"), new("beleive", "believe"), new("acheive", "achieve"),
        new("wierd", "weird"), new("seperate", "separate"), new("definately", "definitely"), new("occured", "occurred"),
        new("untill", "until"), new("accomodate", "accommodate"), new("tommorow", "tomorrow"), new("alot", "a lot"),
        new("dont", "don't"), new("doesnt", "doesn't"), new("didnt", "didn't"), new("cant", "can't"), new("wont", "won't"),
        new("isnt", "isn't"), new("wasnt", "wasn't"), new("im", "I'm"), new("ive", "I've"), new("youre", "you're"),
        new("thats", "that's"), new("becuase", "because"), new("wich", "which"), new("whcih", "which"), new("woudl", "would"),
        new("shoudl", "should"), new("coudl", "could"), new("goverment", "government"), new("enviroment", "environment"),
        new("neccessary", "necessary"), new("occassion", "occasion"), new("publically", "publicly"), new("truely", "truly"),
    };

    private static readonly Dictionary<string, string> FractionsOf = new() { ["1/2"] = "½", ["1/4"] = "¼", ["3/4"] = "¾" };

    /// <summary>Words ending in a full stop that do not end a sentence.</summary>
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "e.g.", "i.e.", "etc.", "vs.", "cf.", "approx.", "fig.", "no.", "p.", "pp.", "vol.", "ch.", "ed.", "et al.", "a.m.", "p.m.",
    };

    /// <summary>
    /// The correction a typed character calls for, or null. <paramref name="before"/>
    /// is the paragraph's text up to the caret, the typed character last.
    /// A quote mark becomes a curly one; a space, punctuation or the end of
    /// the paragraph (pass "\n" as the typed character, after the text) ends a
    /// word, which may then be replaced, have its dashes made, its capitals
    /// set right, or be capitalised as a sentence's first.
    /// </summary>
    public static Correction? AfterTyping(string before, AutoCorrectOptions options)
    {
        if (!options.Enabled || before.Length == 0) return null;
        var typed = before[^1];
        var text = typed == '\n' ? before[..^1] : before;

        // The quote mark itself, curled. It also ends a word, as a closing quote does.
        string? quote = null;
        if (options.SmartQuotes && typed is '"' or '\'') quote = CurlQuote(text[..^1], typed).ToString();

        if (!IsWordEnd(typed)) return quote == null ? null : new Correction(before.Length - 1, 1, quote);

        var end = typed == '\n' ? text.Length : text.Length - 1;   // the word ends here
        var word = WordCorrection(text[..end], options);
        if (word == null) return quote == null ? null : new Correction(before.Length - 1, 1, quote);
        return quote == null ? word : new Correction(word.Start, end - word.Start + 1, word.Replacement + text[end..^1] + quote);
    }

    private static bool IsWordEnd(char c) => char.IsWhiteSpace(c) || c is '.' or ',' or ';' or ':' or '!' or '?' or ')' or ']' or '}' or '"' or '\'';

    /// <summary>An opening quote at the start, after a space, a bracket, a dash or another opening quote; else a closing one (an apostrophe too).</summary>
    private static char CurlQuote(string before, char quote)
    {
        var previous = before.Length == 0 ? ' ' : before[^1];
        var opening = char.IsWhiteSpace(previous) || previous is '(' or '[' or '{' or '—' or '–' or '-' or '“' or '‘' or '/';
        return quote == '"' ? (opening ? '“' : '”') : (opening ? '‘' : '’');
    }

    /// <summary>The word just finished, corrected: replaced, dashed, capitals fixed, capitalised. Null when it is right as it is.</summary>
    private static Correction? WordCorrection(string text, AutoCorrectOptions options)
    {
        // The token: back to the last space (it may hold symbols, as "(c)" and "->" do).
        var start = text.Length;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1])) start--;
        var token = text[start..];
        if (token.Length == 0) return null;

        string? replaced = null;
        var at = start;

        // Dashes: word--word makes an em dash; a hyphen (or two) between spaces before a word, an en dash.
        if (options.Dashes)
        {
            var em = Regex.Match(token, @"^(.*\w)--(\w.*)$");
            if (em.Success) replaced = em.Groups[1].Value + "—" + em.Groups[2].Value;
            else
            {
                var en = Regex.Match(text, @"(\S) --? (\S+)$");
                if (en.Success && token == en.Groups[2].Value)
                {
                    at = en.Index + 1;
                    replaced = " – " + token;
                }
            }
        }

        // The AutoCorrect list and fractions: the token whole, or the token without a bracket or quote before it.
        if (replaced == null)
        {
            var lead = 0;
            while (lead < token.Length - 1 && token[lead] is '(' or '"' or '“' or '‘' or '\'' && EntryFor(token[lead..], options) == null) lead++;
            var body = token[lead..];
            if (options.Fractions && FractionsOf.TryGetValue(body, out var fraction)) { replaced = fraction; at = start + lead; }
            else if (options.ReplaceText && EntryFor(body, options) is { } entry) { replaced = entry; at = start + lead; }
            else if (options.ReplaceText && options.Entries.Where(e => e.From.Length > 0 && !char.IsLetterOrDigit(e.From[0]) && token.EndsWith(e.From, StringComparison.Ordinal))
                         .OrderByDescending(e => e.From.Length).FirstOrDefault() is { } symbol)
            {
                // A symbol's entry ending a word ("Wait..." by "Wait…"): each dot ended a word, so it is never seen whole.
                at = text.Length - symbol.From.Length;
                replaced = symbol.To;
            }
        }

        // TWo INitial CApitals.
        var current = replaced ?? text[at..];
        if (options.TwoInitialCapitals && Regex.IsMatch(current, @"^\p{Lu}\p{Lu}\p{Ll}{2,}$"))
            replaced = current[0] + char.ToLowerInvariant(current[1]).ToString() + current[2..];

        // The first word of a sentence.
        current = replaced ?? text[at..];
        var open = 0;   // an opening quote or bracket before the word
        while (open < current.Length && current[open] is '"' or '“' or '‘' or '\'' or '(' or '[') open++;
        var core = current[open..];
        if (options.CapitalizeSentences && core.Length > 0 && char.IsLower(core[0]) && core.All(c => char.IsLetter(c) || c is '\'' or '’' or '-') &&
            StartsSentence(text[..at] + current[..open]))
            replaced = current[..open] + char.ToUpperInvariant(core[0]) + core[1..];

        return replaced == null || replaced == text[at..] ? null : new Correction(at, text.Length - at, replaced);
    }

    /// <summary>The list's replacement for a token: exactly, or a lower-case entry for a capitalised word, capitalised ("Teh" is "The").</summary>
    private static string? EntryFor(string token, AutoCorrectOptions options)
    {
        foreach (var entry in options.Entries)
            if (entry.From == token) return entry.To;
        if (token.Length > 1 && char.IsUpper(token[0]) && token[1..].All(c => !char.IsUpper(c)))
        {
            var lower = char.ToLowerInvariant(token[0]) + token[1..];
            foreach (var entry in options.Entries)
                if (entry.From == lower && entry.To.Length > 0 && char.IsLetter(entry.From[0]))
                    return char.ToUpperInvariant(entry.To[0]) + entry.To[1..];
        }
        return null;
    }

    /// <summary>Whether a word after this text starts a sentence: nothing before it in the paragraph, or a sentence's end and a space.</summary>
    private static bool StartsSentence(string before)
    {
        // An opening quote or bracket straight before the word belongs to it.
        var open = before.TrimEnd('"', '“', '‘', '\'', '(', '[');
        if (open.Length == 0) return true;
        if (!char.IsWhiteSpace(open[^1])) return false;   // inside a word, or after other punctuation
        var trimmed = open.TrimEnd().TrimEnd('"', '”', '’', '\'', ')', ']');
        if (trimmed.Length == 0) return true;
        if (trimmed[^1] is not ('.' or '!' or '?')) return false;
        if (trimmed[^1] == '.')
        {
            var last = trimmed[(trimmed.LastIndexOf(' ') + 1)..];
            if (Abbreviations.Contains(last) || last.Length == 2 && char.IsLetter(last[0])) return false;   // "e.g." and initials ("J.")
        }
        return true;
    }

    /// <summary>
    /// The address a space, tab or Enter just finished (pass "\n" for Enter,
    /// after the text), to be made a link: where it starts in the text, its
    /// length and the address. Null when none was, or the option is off.
    /// </summary>
    public static (int Start, int Length, string Address)? LinkAfterTyping(string before, AutoCorrectOptions options)
    {
        if (!options.Enabled || !options.LinkAddresses || before.Length < 2 || !char.IsWhiteSpace(before[^1])) return null;
        return Hyperlinks.TypedAt(before[..^1]);
    }

    /// <summary>
    /// A list begun by typing: "1. " or "1) " starts a numbered list, "* ",
    /// "- " or "• " a bulleted one, typed at the very start of a paragraph
    /// that is not a list already. (#Writer numbers 1, 2, 3 only, so "a. " is
    /// left as it is.) The marker's length, to delete, and the kind; null otherwise.
    /// </summary>
    public static (int Length, ListKind Kind)? ListStart(string before, AutoCorrectOptions options)
    {
        if (!options.Enabled || !options.AutomaticLists) return null;
        if (before is "* " or "- " or "• ") return (2, ListKind.Bullet);
        if (before is "1. " or "1) ") return (3, ListKind.Number);
        return null;
    }
}
