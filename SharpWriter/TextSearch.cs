using System;
using System.Text;

namespace SharpWriter;

/// <summary>
/// Plain-text search primitives behind Find and Replace. Deliberately free of
/// any UI or editor dependency: when the document model lands this is the piece
/// that gets pointed at a run tree instead of a string, and it is the natural
/// first target for unit tests.
/// </summary>
public static class TextSearch
{
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>True when the span at <paramref name="index"/> is not butted up
    /// against a word character on either side.</summary>
    public static bool IsWholeWordAt(string text, int index, int length)
    {
        var before = index - 1;
        var after = index + length;
        if (before >= 0 && IsWordChar(text[before])) return false;
        if (after < text.Length && IsWordChar(text[after])) return false;
        return true;
    }

    private static StringComparison Comparison(bool matchCase) =>
        matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>First match at or after <paramref name="start"/>, or -1.</summary>
    private static int IndexOfFrom(
        string text, string term, int start, StringComparison cmp, bool wholeWord)
    {
        if (start < 0) start = 0;
        while (start <= text.Length - term.Length)
        {
            var idx = text.IndexOf(term, start, cmp);
            if (idx < 0) return -1;
            if (!wholeWord || IsWholeWordAt(text, idx, term.Length)) return idx;
            start = idx + 1;
        }
        return -1;
    }

    /// <summary>Last match beginning strictly before <paramref name="before"/>, or -1.</summary>
    private static int LastIndexOfBefore(
        string text, string term, int before, StringComparison cmp, bool wholeWord)
    {
        // Greatest index at which an acceptable match may begin.
        var maxStart = Math.Min(before - 1, text.Length - term.Length);

        while (maxStart >= 0)
        {
            // LastIndexOf takes the index of the last character it may examine,
            // and will not return a match that runs past it — so this has to
            // reach to the end of a candidate starting at maxStart, not to
            // maxStart itself.
            var searchFrom = Math.Min(maxStart + term.Length - 1, text.Length - 1);

            var idx = text.LastIndexOf(term, searchFrom, searchFrom + 1, cmp);
            if (idx < 0 || idx > maxStart) return -1;
            if (!wholeWord || IsWholeWordAt(text, idx, term.Length)) return idx;
            maxStart = idx - 1;
        }
        return -1;
    }

    /// <summary>
    /// Index of the next match at or after <paramref name="from"/>, wrapping to
    /// the start of the document when <paramref name="wrap"/> is set. -1 if none.
    /// </summary>
    public static int FindNext(
        string text, string term, int from, bool matchCase, bool wholeWord, bool wrap)
    {
        if (string.IsNullOrEmpty(term) || term.Length > text.Length) return -1;
        var cmp = Comparison(matchCase);

        var idx = IndexOfFrom(text, term, from, cmp, wholeWord);
        if (idx >= 0) return idx;

        // Nothing ahead: anything found from position 0 is necessarily behind us.
        return wrap ? IndexOfFrom(text, term, 0, cmp, wholeWord) : -1;
    }

    /// <summary>
    /// Index of the last match beginning before <paramref name="from"/>, wrapping
    /// to the end of the document when <paramref name="wrap"/> is set. -1 if none.
    /// </summary>
    public static int FindPrevious(
        string text, string term, int from, bool matchCase, bool wholeWord, bool wrap)
    {
        if (string.IsNullOrEmpty(term) || term.Length > text.Length) return -1;
        var cmp = Comparison(matchCase);

        var idx = LastIndexOfBefore(text, term, from, cmp, wholeWord);
        if (idx >= 0) return idx;

        return wrap ? LastIndexOfBefore(text, term, text.Length, cmp, wholeWord) : -1;
    }

    /// <summary>Total non-overlapping matches in the document.</summary>
    public static int CountMatches(string text, string term, bool matchCase, bool wholeWord)
    {
        if (string.IsNullOrEmpty(term) || term.Length > text.Length) return 0;
        var cmp = Comparison(matchCase);

        int count = 0, pos = 0;
        while (true)
        {
            var idx = IndexOfFrom(text, term, pos, cmp, wholeWord);
            if (idx < 0) break;
            count++;
            pos = idx + term.Length;
        }
        return count;
    }

    /// <summary>
    /// 1-based ordinal of the match starting at <paramref name="index"/>, for the
    /// "3 of 12" readout. 0 when <paramref name="index"/> is not a match start.
    /// </summary>
    public static int OrdinalOfMatchAt(
        string text, string term, int index, bool matchCase, bool wholeWord)
    {
        if (string.IsNullOrEmpty(term) || index < 0) return 0;
        var cmp = Comparison(matchCase);

        int ordinal = 0, pos = 0;
        while (true)
        {
            var idx = IndexOfFrom(text, term, pos, cmp, wholeWord);
            if (idx < 0) return 0;
            ordinal++;
            if (idx == index) return ordinal;
            pos = idx + term.Length;
        }
    }

    /// <summary>
    /// Replaces every non-overlapping match. Walking into a fresh buffer means a
    /// replacement that contains the search term cannot be re-matched.
    /// </summary>
    public static string ReplaceAll(
        string text, string term, string replacement,
        bool matchCase, bool wholeWord, out int count)
    {
        count = 0;
        if (string.IsNullOrEmpty(term) || term.Length > text.Length) return text;
        var cmp = Comparison(matchCase);

        var sb = new StringBuilder(text.Length);
        var pos = 0;
        while (true)
        {
            var idx = IndexOfFrom(text, term, pos, cmp, wholeWord);
            if (idx < 0) break;
            sb.Append(text, pos, idx - pos);
            sb.Append(replacement);
            pos = idx + term.Length;
            count++;
        }

        if (count == 0) return text;
        sb.Append(text, pos, text.Length - pos);
        return sb.ToString();
    }

    /// <summary>True when the span at <paramref name="index"/> is itself a match.</summary>
    public static bool IsMatchAt(
        string text, string term, int index, int length, bool matchCase, bool wholeWord)
    {
        if (string.IsNullOrEmpty(term) || length != term.Length) return false;
        if (index < 0 || index + term.Length > text.Length) return false;
        if (string.Compare(text, index, term, 0, term.Length, Comparison(matchCase)) != 0)
            return false;
        return !wholeWord || IsWholeWordAt(text, index, term.Length);
    }
}
