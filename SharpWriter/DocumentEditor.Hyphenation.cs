using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using SharpWriter.Model;

namespace SharpWriter;

// Hyphenation (Phase 55), as Word's: with automatic hyphenation on, a line
// that would leave more room at its end than the hyphenation zone takes as
// much of the next word as fits, broken where TeX's patterns allow, and a
// hyphen; a word with an optional hyphen (Ctrl+-) breaks only there, and a
// line ending at one shows it. The text is never changed: the hyphen is drawn.
public partial class DocumentEditor
{
    /// <summary>The optional hyphen, U+00AD: invisible unless a line ends at it.</summary>
    public const char OptionalHyphen = '­';

    /// <summary>The non-breaking hyphen, U+2011: a hyphen a line never ends at.</summary>
    public const char NonBreakingHyphen = '‑';

    /// <summary>A line that ends in a hyphen the editor draws: the lettering of the word it breaks, and the hyphen's width.</summary>
    private sealed record HyphenMark(TextRunProperties Properties, double Width);

    /// <summary>The lines that end in a drawn hyphen.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextLine, HyphenMark> Hyphenated = new();

    /// <summary>A paragraph's runs, ending at a place: the line formatted from it ends there.</summary>
    private sealed class Cut : ITextSource
    {
        private readonly ITextSource _source;
        private readonly int _end;

        public Cut(ITextSource source, int end) => (_source, _end) = (source, end);

        public TextRun? GetTextRun(int textSourceIndex)
        {
            if (textSourceIndex >= _end) return new TextEndOfLine(0);
            var run = _source.GetTextRun(textSourceIndex);
            if (run is TextCharacters characters && textSourceIndex + characters.Length > _end)
                return new TextCharacters(characters.Text.Slice(0, _end - textSourceIndex), characters.Properties!);
            return run;
        }
    }

    private static HyphenMark MarkFor(TextRunProperties properties)
    {
        var hyphen = new FormattedText("-", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, properties.Typeface, properties.FontRenderingEmSize, properties.ForegroundBrush);
        return new HyphenMark(properties, hyphen.WidthIncludingTrailingWhitespace);
    }

    /// <summary>The lettering a line's last characters are drawn in.</summary>
    private static TextRunProperties? LastProperties(TextLine line) =>
        line.TextRuns.Reverse().Select(r => r.Properties).FirstOrDefault(p => p != null);

    /// <summary>Letters, for a word to break: a to z either case, as TeX's patterns know them.</summary>
    private static bool IsLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    /// <summary>
    /// A line taking part of the next word, broken by the patterns, as Word's
    /// automatic hyphenation: when the line as it stands leaves more than the
    /// zone at its end, the longest part that fits with its hyphen; null when
    /// there is none, or the word may not be broken.
    /// </summary>
    private static TextLine? HyphenatedLine(ParagraphPlan plan, int start, TextLine line, double width, TextLineBreak? incoming)
    {
        if (plan.Hyphenation is not { } settings || plan.Paragraph is not { } paragraph) return null;
        var end = start + line.Length;
        var text = paragraph.Text;
        if (end >= text.Length || end <= start || !IsLetter(text[end])) return null;
        if (end > 0 && IsLetter(text[end - 1])) return null;   // the line already broke inside a word: too long to help

        // The next word, as far as its letters go; one with an optional hyphen breaks only there, as Word's.
        var wordEnd = end;
        while (wordEnd < text.Length && (IsLetter(text[wordEnd]) || text[wordEnd] == OptionalHyphen)) wordEnd++;
        var word = text[end..wordEnd];
        if (word.Contains(OptionalHyphen)) return null;
        if (!settings.Caps && word.All(char.IsUpper)) return null;

        // Word's zone: room at the line's end up to it is left alone.
        if (width - line.Width <= plan.ZoneDips) return null;

        var properties = LastProperties(line) ?? plan.Properties.DefaultTextRunProperties;
        var mark = MarkFor(properties);
        var points = Hyphenator.English.Points(word);
        for (var i = points.Count - 1; i >= 0; i--)
        {
            var limit = end + points[i];
            plan.Source.LineStart = start;
            var shorter = TextFormatter.Current.FormatLine(new Cut(plan.Source, limit), start, Math.Max(8, width - mark.Width), plan.Properties, incoming);
            if (shorter == null || start + shorter.Length != limit) continue;
            Hyphenated.AddOrUpdate(shorter, mark with { Properties = LastProperties(shorter) ?? properties });
            return shorter;
        }
        return null;
    }

    /// <summary>A line that ends at an optional hyphen shows it, automatic hyphenation or not.</summary>
    private static void MarkOptionalHyphen(ParagraphPlan plan, int start, TextLine line)
    {
        var end = start + line.Length;
        if (plan.Paragraph is not { } paragraph || end <= start || end > paragraph.Length || end >= paragraph.Length) return;
        if (paragraph.Text[end - 1] != OptionalHyphen || Hyphenated.TryGetValue(line, out _)) return;
        if (LastProperties(line) is { } properties) Hyphenated.AddOrUpdate(line, MarkFor(properties));
    }

    /// <summary>The hyphen at the end of a line that has one, after its last letter (at the column's edge when justified).</summary>
    private static void DrawHyphen(DrawingContext context, PlacedLine placed, TextLine drawn)
    {
        if (!Hyphenated.TryGetValue(placed.Line, out var mark)) return;
        var properties = drawn == placed.Line ? mark.Properties : LastProperties(drawn) ?? mark.Properties;
        var hyphen = new FormattedText("-", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, properties.Typeface, properties.FontRenderingEmSize, properties.ForegroundBrush);
        var x = placed.Justified ? placed.X + placed.ColumnWidth - mark.Width : placed.X + placed.Line.Start + placed.Line.Width;
        context.DrawText(hyphen, new Point(x, placed.Y + placed.Line.Baseline - hyphen.Baseline));
    }

    /// <summary>The width a line is justified to: its column's, less the hyphen drawn after it.</summary>
    private static double JustifyWidth(TextLine line, double width) =>
        Hyphenated.TryGetValue(line, out var mark) ? width - mark.Width : width;

    /// <summary>
    /// Turns automatic hyphenation on or off, or changes how it is done, for
    /// the whole document, as Word's. Not an undo step: as Word's, it is a
    /// setting of the document's, like tracking changes.
    /// </summary>
    public void SetHyphenation(HyphenationSettings settings)
    {
        _document.Hyphenation = settings.Sanitized();
        InvalidateLayoutCache();
        RaiseTextChanged();
    }

    /// <summary>For checks: each laid line's text that ends in a hyphen, as drawn ("hy-").</summary>
    internal System.Collections.Generic.IReadOnlyList<string> HyphenatedForTesting() =>
        _lines.Where(l => Hyphenated.TryGetValue(l.Line, out _))
              .Select(l => _document.Paragraphs[l.Para].Text.Substring(l.InnerStart, l.InnerLength).TrimEnd(OptionalHyphen) + "-").ToList();
}
