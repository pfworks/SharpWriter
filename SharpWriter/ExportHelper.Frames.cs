using System;
using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;

namespace SharpWriter;

// Frames and row heights in files (Phase 60): Word's w:framePr and w:trHeight,
// RTF's \absw/\posx family and \trrh.
public static partial class ExportHelper
{
    /// <summary>A frame as Word's w:framePr: its size, room beside, anchors, and alignment or place.</summary>
    internal static FrameProperties DocxFrame(ParagraphFrame frame)
    {
        var properties = new FrameProperties { Wrap = TextWrappingValues.Around };
        if (frame.Width > 0) properties.Width = Twips(frame.Width);
        if (frame.Height > 0)
        {
            properties.Height = (uint)Math.Round(frame.Height * 20);
            properties.HeightType = frame.ExactHeight ? HeightRuleValues.Exact : HeightRuleValues.AtLeast;
        }
        if (frame.HorizontalSpace > 0) properties.HorizontalSpace = Twips(frame.HorizontalSpace);
        if (frame.VerticalSpace > 0) properties.VerticalSpace = Twips(frame.VerticalSpace);
        properties.HorizontalPosition = frame.HorizontalAnchor switch
        {
            FrameAnchor.Page => HorizontalAnchorValues.Page,
            FrameAnchor.Margin => HorizontalAnchorValues.Margin,
            _ => HorizontalAnchorValues.Text,
        };
        properties.VerticalPosition = frame.VerticalAnchor switch
        {
            FrameAnchor.Page => VerticalAnchorValues.Page,
            FrameAnchor.Margin => VerticalAnchorValues.Margin,
            _ => VerticalAnchorValues.Text,
        };
        if (frame.HorizontalAlign == FrameAlign.None) properties.X = ((int)Math.Round(frame.X * 20)).ToString(CultureInfo.InvariantCulture);
        else properties.XAlign = frame.HorizontalAlign switch
        {
            FrameAlign.Start => HorizontalAlignmentValues.Left,
            FrameAlign.Center => HorizontalAlignmentValues.Center,
            _ => HorizontalAlignmentValues.Right,
        };
        if (frame.VerticalAlign == FrameAlign.None) properties.Y = ((int)Math.Round(frame.Y * 20)).ToString(CultureInfo.InvariantCulture);
        else properties.YAlign = frame.VerticalAlign switch
        {
            FrameAlign.Start => VerticalAlignmentValues.Top,
            FrameAlign.Center => VerticalAlignmentValues.Center,
            _ => VerticalAlignmentValues.Bottom,
        };
        return properties;
    }

    /// <summary>A row's height as Word's w:trHeight, or null for as tall as its text.</summary>
    internal static TableRowHeight? DocxRowHeight(TableFormat format, int row)
    {
        var rule = format.RowHeightOf(row);
        if (Math.Abs(rule) < 0.01) return null;
        return new TableRowHeight
        {
            Val = (uint)Math.Round(Math.Abs(rule) * 20),
            HeightType = rule < 0 ? HeightRuleValues.Exact : HeightRuleValues.AtLeast,
        };
    }

    /// <summary>
    /// A frame as RTF's paragraph positioning: <c>\absw</c> and <c>\absh</c>
    /// (negative for exact), <c>\phpg</c>/<c>\phmrg</c>/<c>\phcol</c> and
    /// <c>\pvpg</c>/<c>\pvmrg</c>/<c>\pvpara</c>, then <c>\posxc</c> and the
    /// like or <c>\posx</c>, <c>\posyb</c> or <c>\posy</c>, and the room beside.
    /// </summary>
    internal static void RtfFrame(StringBuilder sb, ParagraphFrame frame)
    {
        static string N(double points) => ((int)Math.Round(points * 20)).ToString(CultureInfo.InvariantCulture);
        if (frame.Width > 0) sb.Append(@"\absw").Append(N(frame.Width));
        if (frame.Height > 0) sb.Append(@"\absh").Append(frame.ExactHeight ? "-" : "").Append(N(frame.Height));
        sb.Append(frame.HorizontalAnchor switch { FrameAnchor.Page => @"\phpg", FrameAnchor.Margin => @"\phmrg", _ => @"\phcol" });
        sb.Append(frame.VerticalAnchor switch { FrameAnchor.Page => @"\pvpg", FrameAnchor.Margin => @"\pvmrg", _ => @"\pvpara" });
        sb.Append(frame.HorizontalAlign switch
        {
            FrameAlign.Start => @"\posxl",
            FrameAlign.Center => @"\posxc",
            FrameAlign.End => @"\posxr",
            _ => (frame.X < 0 ? @"\posnegx" : @"\posx") + N(frame.X),
        });
        sb.Append(frame.VerticalAlign switch
        {
            FrameAlign.Start => @"\posyt",
            FrameAlign.Center => @"\posyc",
            FrameAlign.End => @"\posyb",
            _ => (frame.Y < 0 ? @"\posnegy" : @"\posy") + N(frame.Y),
        });
        if (frame.HorizontalSpace > 0) sb.Append(@"\dfrmtxtx").Append(N(frame.HorizontalSpace));
        if (frame.VerticalSpace > 0) sb.Append(@"\dfrmtxty").Append(N(frame.VerticalSpace));
        sb.Append(' ');
    }
}
