using System;

namespace SharpWriter;

/// <summary>
/// Counts behind the Word Count dialog and the live status-bar readout.
/// Kept UI-free so it can be unit tested and later re-pointed at the document
/// model rather than a flat string.
/// </summary>
public readonly record struct DocumentStats(
    int Words,
    int Characters,
    int CharactersNoSpaces,
    int Paragraphs,
    int Lines,
    int Pages)
{
    /// <summary>
    /// Lines that fit on a Letter page at 1" margins in 12pt Times New Roman.
    /// Page count here is an estimate from the text alone; the editor's own
    /// layout, which printing and PDF export use, has the real pages.
    /// </summary>
    private const int LinesPerPage = 46;

    /// <summary>
    /// U+FFFC stands in for an embedded image. It separates words rather than
    /// forming one, and is not counted as a character — an illustration is not
    /// a word, which is what Word's own counter does too.
    /// </summary>
    private const char ObjectReplacement = '￼';

    private static readonly char[] WordSeparators =
        { ' ', '\t', '\n', '\r', '\f', '\v', LineSeparator, ObjectReplacement };

    /// <summary>A line break within a paragraph (Shift+Enter): it separates words, and starts a line.</summary>
    private const char LineSeparator = (char)0x2028;

    public static DocumentStats Compute(string? text)
    {
        text ??= "";

        var words = text.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries).Length;

        var characters = 0;
        var charactersNoSpaces = 0;
        var lines = 1;

        foreach (var c in text)
        {
            if (c == ObjectReplacement) continue;

            characters++;
            if (c == '\n' || c == LineSeparator) lines++;
            else if (!char.IsWhiteSpace(c)) charactersNoSpaces++;
        }

        // A paragraph is a line with something on it; runs of blank lines are
        // spacing, not content.
        var paragraphs = 0;
        foreach (var line in text.Split('\n'))
        {
            if (!string.IsNullOrWhiteSpace(line)) paragraphs++;
        }

        var pages = Math.Max(1, (int)Math.Ceiling(lines / (double)LinesPerPage));

        return new DocumentStats(
            Words: words,
            Characters: characters,
            CharactersNoSpaces: charactersNoSpaces,
            Paragraphs: paragraphs,
            Lines: lines,
            Pages: pages);
    }
}
