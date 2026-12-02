using System;
using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace SharpWriter;

/// <summary>
/// Justifies a single text line.
///
/// Avalonia justifies inside <see cref="TextLayout"/>, which the editor no
/// longer uses: a layout wraps every line to one width, and a floating picture
/// makes the width vary down a paragraph. Formatting line by line means
/// justifying line by line too.
///
/// <c>TextLine.Justify</c> is public and takes a public abstract
/// <c>JustificationProperties</c>. Avalonia's own, <c>InterWordJustification</c>
/// (internal, 11.1), gives every space of the line to its first shaped run:
/// it empties its queue of spaces while widening that run, and the glyph each
/// later space is looked up at is clamped to that run's last. So a line whose
/// words change format ("The " plain, "day " highlighted, the rest plain) put
/// all its stretch after its first word. <see cref="InterWord"/> does the same
/// job, run by run, with only the public members of the shaped runs.
/// </summary>
internal static class TextJustification
{
    public static bool Available => true;

    /// <summary>
    /// Spreads a line's inter-word spacing to fill a width.
    ///
    /// The last line of a paragraph is never justified — stretching four words
    /// across a full column is the classic sign of a word processor that does
    /// not know where the paragraph ends. Avalonia's own layout did stretch it,
    /// and to slightly *past* the column edge.
    /// </summary>
    public static void Apply(TextLine line, double width)
    {
        if (width <= 0 || double.IsInfinity(width)) return;

        try
        {
            line.Justify(new InterWord(width));
        }
        catch
        {
            // Justification is cosmetic: a line that will not stretch is still
            // a perfectly readable line.
        }
    }

    /// <summary>
    /// Widens each space between words, the spare width shared out evenly:
    /// every space with a word after it on the line, in whichever run it is.
    /// Spaces at the line's end, which the next line follows, are not widened.
    /// </summary>
    private sealed class InterWord : JustificationProperties
    {
        public InterWord(double width) => Width = width;

        public override double Width { get; }

        public override void Justify(TextLine textLine)
        {
            var runs = textLine.TextRuns;

            // Where the line's last word ends: spaces after it are trailing.
            var lastWord = -1;
            var position = 0;
            foreach (var run in runs)
            {
                var text = run.Text.Span;
                for (var k = 0; k < text.Length; k++)
                    if (!char.IsWhiteSpace(text[k])) lastWord = position + k;
                position += run.Length;
            }

            // Each run's spaces between words, by their place in it.
            var spaces = new List<(ShapedTextRun Run, List<int> At)>();
            var count = 0;
            position = 0;
            foreach (var run in runs)
            {
                if (run is ShapedTextRun shaped)
                {
                    var text = run.Text.Span;
                    List<int>? at = null;
                    for (var k = 0; k < text.Length; k++)
                        if (text[k] == ' ' && position + k < lastWord) (at ??= new()).Add(k);
                    if (at != null)
                    {
                        spaces.Add((shaped, at));
                        count += at.Count;
                    }
                }
                position += run.Length;
            }
            if (count == 0) return;

            var spacing = Math.Max(0, Width - textLine.WidthIncludingTrailingWhitespace) / count;
            if (spacing <= 0) return;

            foreach (var (run, at) in spaces)
            {
                var glyphRun = run.GlyphRun;
                var buffer = run.ShapedBuffer;
                var first = glyphRun.Metrics.FirstCluster;
                foreach (var k in at)
                {
                    var glyph = glyphRun.FindGlyphIndex(first + k);
                    var info = buffer[glyph];
                    buffer[glyph] = new GlyphInfo(info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance + spacing);
                }
                glyphRun.GlyphInfos = buffer;
            }
        }
    }
}
