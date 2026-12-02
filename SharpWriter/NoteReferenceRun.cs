using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace SharpWriter;

/// <summary>
/// A footnote's or endnote's reference in the line: its number, small and
/// raised, as a superscript is. The number is not in the text — the reference
/// is one character — so it is drawn by a run of its own, in the run's colour.
/// </summary>
public sealed class NoteReferenceRun : DrawableTextRun
{
    /// <summary>The reference's size, and how far its baseline is raised, as shares of the text's size.</summary>
    public const double SizeShare = 0.65, RaiseShare = 0.38;

    private readonly TextLayout _layout;

    public NoteReferenceRun(string marker, TextRunProperties properties)
    {
        Properties = properties;
        var em = properties.FontRenderingEmSize;
        _layout = new TextLayout(marker, properties.Typeface, Math.Max(1, em * SizeShare), properties.ForegroundBrush);

        // A hair of room after the number, so it does not touch the next word.
        Size = new Size(_layout.Width + em * 0.08, _layout.Height + em * RaiseShare);
        Baseline = _layout.Baseline + em * RaiseShare;
    }

    public override Size Size { get; }

    /// <inheritdoc cref="ImageTextRun.Properties"/>
    public override TextRunProperties Properties { get; }

    public override double Baseline { get; }

    public override int Length => 1;

    public override void Draw(DrawingContext context, Point origin)
    {
        if (Properties.BackgroundBrush is { } background) context.FillRectangle(background, new Rect(origin, Size));
        _layout.Draw(context, origin);
    }
}
