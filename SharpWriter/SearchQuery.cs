using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpWriter;

/// <summary>One match: where it starts, how long it is, and for a pattern, what it captured.</summary>
public readonly record struct SearchMatch(int Index, int Length, Match? Captures = null);

/// <summary>
/// A search term made ready to search with: plain text, or a .NET regular
/// expression. Plain text searches as <see cref="TextSearch"/> always has. A
/// pattern searches the document's text, where a paragraph mark is <c>\n</c>,
/// so <c>^</c> and <c>$</c> mean the start and end of a paragraph and <c>.</c>
/// stays within one. Matches are taken left to right without overlapping, and a
/// pattern's empty matches are not matches here: there is nothing to select.
/// </summary>
public sealed class SearchQuery
{
    private readonly string _term;
    private readonly bool _matchCase;
    private readonly bool _wholeWord;
    private readonly Regex? _regex;

    /// <summary>How long a pattern may search before it is given up on, so a runaway pattern cannot hang the window.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    private SearchQuery(string term, bool matchCase, bool wholeWord, Regex? regex)
    {
        _term = term;
        _matchCase = matchCase;
        _wholeWord = wholeWord;
        _regex = regex;
    }

    public bool IsPattern => _regex != null;

    /// <summary>How the replacement is read: .NET's ($1), Word's (^p, ^&amp; and, with wildcards, \1), or as typed.</summary>
    private ReplaceSyntax _syntax;

    private enum ReplaceSyntax { AsTyped, DotNet, Word, WordWildcards }

    // Word's characters for what the document holds as one object character (U+FFFC):
    // the search text has each as one of these instead, at the same place (IFindTarget.SearchText).
    public const char FootnoteMark = '\uE000', EndnoteMark = '\uE001', GraphicMark = '\uE002';

    /// <summary>
    /// The query for a term, or why there is none: an empty term, or a pattern
    /// that does not parse, said as "Pattern error: Not enough )'s (at character 4)."
    /// </summary>
    public static (SearchQuery? Query, string? Error) Create(string term, bool matchCase, bool wholeWord, bool useRegex) =>
        Create(term, new SearchOptions(matchCase, wholeWord, useRegex));

    /// <summary>
    /// The query for a term with all of Find's options (Phase 62): a .NET
    /// pattern; Word's wildcards; or plain text, where Word's special
    /// characters (^p, ^t, ^#…) and Match prefix and suffix make a pattern of it.
    /// </summary>
    public static (SearchQuery? Query, string? Error) Create(string term, SearchOptions find)
    {
        if (string.IsNullOrEmpty(term)) return (null, "Enter text to find.");
        var (matchCase, wholeWord, useRegex) = (find.MatchCase, find.WholeWord, find.UseRegex);
        if (!useRegex && (find.Wildcards || term.Contains('^') || find.Prefix || find.Suffix))
        {
            var (wordPattern, problem) = find.Wildcards ? WordSearch.Wildcards(term) : WordSearch.Special(term);
            if (problem != null) return (null, problem);
            const string word = @"[\p{L}\p{Nd}_]";
            if (!find.Wildcards && (wholeWord || find.Prefix)) wordPattern = $"(?<!{word})" + wordPattern;
            if (!find.Wildcards && (wholeWord || find.Suffix)) wordPattern += $"(?!{word})";
            var flags = RegexOptions.Multiline | RegexOptions.CultureInvariant;
            if (!matchCase && !find.Wildcards) flags |= RegexOptions.IgnoreCase;   // wildcards are always case-sensitive, as Word's
            try
            {
                return (new SearchQuery(term, matchCase, wholeWord, new Regex(wordPattern, flags, Timeout))
                    { _syntax = find.Wildcards ? ReplaceSyntax.WordWildcards : ReplaceSyntax.Word }, null);
            }
            catch (ArgumentException)
            {
                return (null, find.Wildcards ? "The Find What text contains a Pattern Match expression which is not valid." : "That is not a search #Writer can make.");
            }
        }
        if (!useRegex) return (new SearchQuery(term, matchCase, wholeWord, null) { _syntax = term.Length > 0 ? ReplaceSyntax.Word : ReplaceSyntax.AsTyped }, null);

        // Whole word means what it means for plain text: no word character
        // either side of the match.
        var pattern = wholeWord ? $@"(?<![\p{{L}}\p{{Nd}}_])(?:{term})(?![\p{{L}}\p{{Nd}}_])" : term;
        var options = RegexOptions.Multiline | RegexOptions.CultureInvariant;
        if (!matchCase) options |= RegexOptions.IgnoreCase;

        try
        {
            // The term is parsed alone first, so an error's position is in what was typed.
            if (wholeWord) _ = new Regex(term, options);
            return (new SearchQuery(term, matchCase, wholeWord, new Regex(pattern, options, Timeout)) { _syntax = ReplaceSyntax.DotNet }, null);
        }
        catch (RegexParseException e)
        {
            return (null, $"Pattern error: {Describe(e)} (at character {e.Offset}).");
        }
        catch (ArgumentException e)
        {
            return (null, $"Pattern error: {e.Message}");
        }
    }

    /// <summary>A parse error in words, from .NET's message, which ends with them.</summary>
    private static string Describe(RegexParseException e)
    {
        var message = e.Message;
        var at = message.IndexOf(" at offset ", StringComparison.Ordinal);
        var stop = at < 0 ? -1 : message.IndexOf(". ", at, StringComparison.Ordinal);
        var words = stop < 0 ? e.Error.ToString() : message[(stop + 2)..].Trim();
        return words.TrimEnd('.');
    }

    /// <summary>Every match, left to right, not overlapping.</summary>
    /// <exception cref="RegexMatchTimeoutException">A pattern ran longer than <see cref="Timeout"/>.</exception>
    public List<SearchMatch> All(string text)
    {
        var found = new List<SearchMatch>();
        if (_regex == null)
        {
            var pos = 0;
            while (true)
            {
                var idx = TextSearch.FindNext(text, _term, pos, _matchCase, _wholeWord, wrap: false);
                if (idx < 0) break;
                found.Add(new SearchMatch(idx, _term.Length));
                pos = idx + _term.Length;
            }
            return found;
        }

        for (var m = _regex.Match(text); m.Success; m = m.NextMatch())
            if (m.Length > 0) found.Add(new SearchMatch(m.Index, m.Length, m));
        return found;
    }

    /// <summary>The first match starting at or after <paramref name="from"/>, else, when wrapping, the first of all.</summary>
    public SearchMatch? Next(string text, int from, bool wrap)
    {
        var all = All(text);
        foreach (var m in all)
            if (m.Index >= from) return m;
        return wrap && all.Count > 0 ? all[0] : null;
    }

    /// <summary>The last match starting before <paramref name="from"/>, else, when wrapping, the last of all.</summary>
    public SearchMatch? Previous(string text, int from, bool wrap)
    {
        var all = All(text);
        for (var i = all.Count - 1; i >= 0; i--)
            if (all[i].Index < from) return all[i];
        return wrap && all.Count > 0 ? all[^1] : null;
    }

    /// <summary>The match that is exactly this span, if it is one.</summary>
    public SearchMatch? At(string text, int start, int length)
    {
        if (length <= 0) return null;
        foreach (var m in All(text))
        {
            if (m.Index == start && m.Length == length) return m;
            if (m.Index > start) break;
        }
        return null;
    }

    /// <summary>
    /// What a match is replaced with. Plain text: the replacement as typed. A
    /// pattern: <c>$1</c>, <c>${name}</c>, <c>$0</c> and <c>$$</c> as .NET has
    /// them, and <c>\t</c> a tab, <c>\n</c> a paragraph mark, <c>\\</c> a backslash.
    /// </summary>
    public string Expand(SearchMatch match, string replacement, string found = "") => _syntax switch
    {
        ReplaceSyntax.DotNet when match.Captures != null => match.Captures.Result(Unescape(replacement)),
        // Word's: ^p, ^t, ^& the text found, ^^ a caret; with wildcards \1 a group.
        ReplaceSyntax.Word or ReplaceSyntax.WordWildcards =>
            WordSearch.Replacement(replacement, match.Captures?.Value ?? found, _syntax == ReplaceSyntax.WordWildcards ? match.Captures : null),
        _ => replacement,
    };

    private static string Unescape(string replacement)
    {
        if (replacement.IndexOf('\\') < 0) return replacement;
        var sb = new StringBuilder(replacement.Length);
        for (var i = 0; i < replacement.Length; i++)
        {
            var c = replacement[i];
            if (c == '\\' && i + 1 < replacement.Length)
            {
                var next = replacement[i + 1];
                var meant = next switch { 't' => '\t', 'n' => '\n', '\\' => '\\', _ => (char?)null };
                if (meant is { } m) { sb.Append(m); i++; continue; }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
