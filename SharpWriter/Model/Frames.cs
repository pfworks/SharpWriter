using System;

namespace SharpWriter.Model;

/// <summary>What a frame's place is measured from (Word's <c>hAnchor</c>/<c>vAnchor</c>).</summary>
public enum FrameAnchor
{
    /// <summary>The text where the frame's paragraphs stand: the column across, the paragraph's place down.</summary>
    Text,
    /// <summary>The page's margins.</summary>
    Margin,
    /// <summary>The paper's edges.</summary>
    Page,
}

/// <summary>Where a frame stands within its anchor, or at an offset (<see cref="FrameAlign.None"/>).</summary>
public enum FrameAlign
{
    None,
    /// <summary>Left, or top.</summary>
    Start,
    Center,
    /// <summary>Right, or bottom.</summary>
    End,
}

/// <summary>
/// A frame (Phase 60): a paragraph, or a run of consecutive paragraphs with
/// the same frame, taken out of the flow of text and placed on the page —
/// Word's <c>w:framePr</c>, RTF's <c>\absw</c>/<c>\posx</c> family. An
/// envelope's delivery address is one, from Word's "Envelope Address" style:
/// 5½ inches wide, 1⅜ inches high exactly, centred across the paper and at
/// the foot of the margins.
///
/// The text it leaves is not wrapped around it: what follows runs on where
/// it would without the frame (an envelope has nothing after it). Draft view
/// and the text screen show its paragraphs in the text, as Word's draft does.
/// </summary>
public sealed record ParagraphFrame
{
    /// <summary>The frame's width in points; 0 for as wide as its anchor's text.</summary>
    public double Width { get; init; }

    /// <summary>Its height in points; 0 for as tall as its text.</summary>
    public double Height { get; init; }

    /// <summary>Whether <see cref="Height"/> is exact, the text beyond it cut off, or a least.</summary>
    public bool ExactHeight { get; init; }

    public FrameAnchor HorizontalAnchor { get; init; } = FrameAnchor.Text;
    public FrameAnchor VerticalAnchor { get; init; } = FrameAnchor.Margin;

    public FrameAlign HorizontalAlign { get; init; }
    public FrameAlign VerticalAlign { get; init; }

    /// <summary>From its anchor's left, in points, when <see cref="HorizontalAlign"/> is None.</summary>
    public double X { get; init; }

    /// <summary>From its anchor's top, in points, when <see cref="VerticalAlign"/> is None.</summary>
    public double Y { get; init; }

    /// <summary>The room kept clear beside it (Word's <c>hSpace</c>), in points.</summary>
    public double HorizontalSpace { get; init; }

    /// <summary>The room kept clear above and below it (<c>vSpace</c>), in points.</summary>
    public double VerticalSpace { get; init; }

    /// <summary>
    /// The frame of Word's "Envelope Address" style: 7920 × 1980 twips, the
    /// height exact, 180 twips beside, centred on the paper, at the foot of the margins.
    /// </summary>
    public static readonly ParagraphFrame EnvelopeAddress = new()
    {
        Width = 396,
        Height = 99,
        ExactHeight = true,
        HorizontalSpace = 9,
        HorizontalAnchor = FrameAnchor.Page,
        VerticalAnchor = FrameAnchor.Margin,
        HorizontalAlign = FrameAlign.Center,
        VerticalAlign = FrameAlign.End,
    };

    /// <summary>
    /// Where the frame stands: its left and top, in the units of the areas
    /// given, from its anchors' areas (<paramref name="across"/> for
    /// across, <paramref name="down"/> for down), its width and height, and
    /// the scale from points.
    /// </summary>
    public (double X, double Y) Place(
        (double Start, double Length) across, (double Start, double Length) down,
        double width, double height, double scale)
    {
        static double Along(FrameAlign align, (double Start, double Length) area, double size, double offset) => align switch
        {
            FrameAlign.Start => area.Start,
            FrameAlign.Center => area.Start + (area.Length - size) / 2,
            FrameAlign.End => area.Start + area.Length - size,
            _ => area.Start + offset,
        };
        return (Along(HorizontalAlign, across, width, X * scale), Along(VerticalAlign, down, height, Y * scale));
    }
}
