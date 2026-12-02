using System;
using System.Collections.Generic;
using Avalonia;
using SharpWriter.Model;

namespace SharpWriter;

// Frames (Phase 60): a paragraph, or a run of paragraphs with the same frame,
// placed on the page out of the flow (ParagraphFrame) — an envelope's delivery
// address. Page view only: draft view and the text screen keep them in the text.
public partial class DocumentEditor
{
    /// <summary>The frame being filled: its format, page, left, width, cut-off and where its next paragraph goes.</summary>
    private (ParagraphFrame Frame, int Page, double X, double Width, double Bottom, double NextY, int LastParagraph)? _frameFilling;

    /// <summary>Each placed frame's box, by page, for drawing nothing and hit-testing nothing more than its lines.</summary>
    private readonly List<(int Page, Rect Bounds)> _frameBoxes = new();

    /// <summary>
    /// Places paragraph <paramref name="index"/> in its frame on page
    /// <paramref name="pageIndex"/>: the frame's first paragraph sets where
    /// the frame stands, the rest follow it down inside. The flow is not moved.
    /// <paramref name="flowY"/> and the slot are where the paragraph would have
    /// stood in the text, for a frame anchored to it.
    /// </summary>
    private void PlaceFramed(int index, ParagraphFrame frame, PageBox page, int pageIndex, double flowY, double slotX, double slotWidth)
    {
        var scale = Scale;
        var format = Laid[index].Format;

        if (_frameFilling is not { } filling || filling.Frame != frame || filling.Page != pageIndex || filling.LastParagraph != index - 1)
        {
            var across = frame.HorizontalAnchor switch
            {
                FrameAnchor.Page => (page.Paper.X, page.Paper.Width),
                FrameAnchor.Margin => (page.Content.X, page.Content.Width),
                _ => (slotX, slotWidth),
            };
            var width = frame.Width > 0 ? frame.Width * scale : across.Item2;

            // The frame's height: its own if exact, else its text's, at least its own.
            var text = 0.0;
            for (var j = index; j < Laid.Count && Laid[j].Format.Frame == frame && !Laid[j].Format.InTable; j++)
                text += ParagraphHeightIn(j, width);
            var height = frame.Height > 0 && frame.ExactHeight ? frame.Height * scale : Math.Max(text, frame.Height * scale);

            var down = frame.VerticalAnchor switch
            {
                FrameAnchor.Page => (page.Paper.Y, page.Paper.Height),
                FrameAnchor.Margin => (page.Content.Y, page.Content.Height),
                _ => (flowY, page.Content.Bottom - flowY),
            };
            var (x, y) = frame.Place(across, down, width, height, scale);
            var bottom = frame.ExactHeight && frame.Height > 0 ? y + height : double.PositiveInfinity;
            filling = (frame, pageIndex, x, width, bottom, y, index - 1);
            _frameBoxes.Add((pageIndex, new Rect(x, y, width, height)));
        }

        var (_, _, frameX, frameWidth, cut, top, _) = filling;
        top += format.SpaceBefore * scale;

        var indentLeft = format.EffectiveIndentLeft * scale;
        var textWidth = Math.Max(8, frameWidth - indentLeft - format.IndentRight * scale);
        var info = _paras[index];
        var first = true;
        foreach (var line in FormatFixed(index, textWidth))
        {
            var clip = new Rect(frameX + indentLeft, top, textWidth, Math.Max(line.Height, 1));
            if (clip.Bottom > cut) clip = new Rect(clip.X, top, textWidth, Math.Max(0, cut - top));
            _lines.Add(new PlacedLine
            {
                Para = index,
                Line = line.Line,
                Incoming = line.Incoming,
                InnerStart = line.InnerStart,
                InnerLength = line.InnerLength,
                X = frameX + indentLeft + line.XOffset + GridNudge(line.Line),
                Y = top,
                Height = line.Height,
                ColumnWidth = line.ColumnWidth,
                Justified = line.Justified,
                Clip = clip,
                First = first,
                Page = pageIndex,
                AbsStart = info.Start + line.InnerStart,
                AbsEnd = info.Start + line.InnerStart + line.InnerLength,
            });
            top += line.Height;
            first = false;
        }
        top += format.SpaceAfter * scale;

        _frameFilling = filling with { NextY = top, LastParagraph = index };
    }

    /// <summary>A paragraph's height at a frame's width: its space, and its lines inside its indents.</summary>
    private double ParagraphHeightIn(int index, double width)
    {
        var format = Laid[index].Format;
        var textWidth = Math.Max(8, width - format.EffectiveIndentLeft * Scale - format.IndentRight * Scale);
        var height = (format.SpaceBefore + format.SpaceAfter) * Scale;
        foreach (var line in FormatFixed(index, textWidth)) height += line.Height;
        return height;
    }

    /// <summary>The frames placed on a page, for checks and the PDF writer.</summary>
    internal IReadOnlyList<Rect> FramesOnPage(int page)
    {
        EnsureLayout(Bounds.Width > 0 ? Bounds.Width : _builtForWidth + PadLeft + PadRight);
        var found = new List<Rect>();
        foreach (var (onPage, bounds) in _frameBoxes)
            if (onPage == page) found.Add(bounds);
        return found;
    }
}
