using System;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;

namespace SharpWriter;

// Drop caps (Phase 48) as Word writes them: the letter alone in a frame
// paragraph before its paragraph (w:framePr w:dropCap; RTF \dropcapt), its
// size, exact line height and lowering worked out as Word's are, the
// paragraph after it without the letter.
public static partial class ExportHelper
{
    /// <summary>A drop cap's letter size, its frame's exact line height and how far the letter is lowered, all in points.</summary>
    internal static (double Size, double Line, double Lower) DropCapMetrics(SharpWriter.Model.Paragraph paragraph)
    {
        var drop = paragraph.Format.DropCap!;
        var first = paragraph.Runs.First(r => !r.IsObject).Format;
        var lines = Math.Clamp(drop.Lines, 1, DropCap.MaximumLines);
        var lineHeight = first.FontSize * 1.17 * Math.Max(1, paragraph.Format.LineSpacing);
        // As the editor sizes it: from the first line's capitals to the last dropped line's baseline, capitals 0.69 of the size.
        var size = Math.Max(first.FontSize, ((lines - 1) * lineHeight + first.FontSize * 0.69) / 0.69);
        // Word's frame: its line about 0.84 of the letter, the letter lowered about a fourteenth of its size.
        return (size, lines * lineHeight, size * 0.07);
    }

    /// <summary>The letter in its frame paragraph, as Word's DOCX has it.</summary>
    private static DocumentFormat.OpenXml.Wordprocessing.Paragraph BuildDocxDropCap(SharpWriter.Model.Paragraph paragraph)
    {
        var drop = paragraph.Format.DropCap!;
        var (size, line, lower) = DropCapMetrics(paragraph);
        var first = paragraph.Runs.First(r => !r.IsObject);
        var font = drop.Font ?? first.Format.FontFamily;
        RunProperties Lettering() => new(
            new RunFonts { Ascii = font, HighAnsi = font },
            new Position { Val = (-(int)Math.Round(lower * 2)).ToString() },
            new FontSize { Val = ((int)Math.Round(size * 2)).ToString() });
        var frame = new FrameProperties
        {
            DropCap = drop.Kind == DropCapKind.InMargin ? DropCapLocationValues.Margin : DropCapLocationValues.Drop,
            Lines = Math.Clamp(drop.Lines, 1, DropCap.MaximumLines),
            Wrap = TextWrappingValues.Around,
            VerticalPosition = VerticalAnchorValues.Text,
            HorizontalPosition = drop.Kind == DropCapKind.InMargin ? HorizontalAnchorValues.Page : HorizontalAnchorValues.Text,
        };
        // Set only when there is one: OpenXml writes an empty attribute for a null, which is invalid.
        if (drop.Distance > 0) frame.HorizontalSpace = Twips(drop.Distance);
        var properties = new ParagraphProperties(
            new KeepNext(),
            frame,
            new SpacingBetweenLines { After = "0", Line = Twips(line), LineRule = LineSpacingRuleValues.Exact },
            new TextAlignment { Val = VerticalTextAlignmentValues.Baseline },
            new ParagraphMarkRunProperties(new RunFonts { Ascii = font, HighAnsi = font }, new Position { Val = (-(int)Math.Round(lower * 2)).ToString() },
                                           new FontSize { Val = ((int)Math.Round(size * 2)).ToString() }));
        return new DocumentFormat.OpenXml.Wordprocessing.Paragraph(properties,
            new DocumentFormat.OpenXml.Wordprocessing.Run(Lettering(), new Text(first.Text[..1])));
    }

    /// <summary>A built paragraph without its first character, which its drop cap's frame has.</summary>
    private static void DropFirstLetter(DocumentFormat.OpenXml.Wordprocessing.Paragraph built)
    {
        if (built.Descendants<Text>().FirstOrDefault(t => t.Text.Length > 0) is { } text)
        {
            text.Text = text.Text[1..];
            text.Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve;
        }
    }

    /// <summary>The letter in its frame paragraph, as Word's RTF has it.</summary>
    private static void AppendRtfDropCap(StringBuilder sb, SharpWriter.Model.Paragraph paragraph, System.Collections.Generic.List<string> fonts, System.Collections.Generic.List<string> colors)
    {
        var drop = paragraph.Format.DropCap!;
        var (size, line, lower) = DropCapMetrics(paragraph);
        var first = paragraph.Runs.First(r => !r.IsObject);
        var font = drop.Font ?? first.Format.FontFamily;
        var distance = (int)Math.Round(drop.Distance * 20);
        sb.Append($@"\pard\plain\ql\sl-{(int)Math.Round(line * 20)}\slmult0\keepn\pvpara{(drop.Kind == DropCapKind.InMargin ? @"\phpg" : "")}\dxfrtext{distance}\dfrmtxtx{distance}\dfrmtxty0\wraparound");
        sb.Append($@"\dropcapli{Math.Clamp(drop.Lines, 1, DropCap.MaximumLines)}\dropcapt{(drop.Kind == DropCapKind.InMargin ? 2 : 1)} ");
        sb.Append($@"{{\f{Math.Max(0, fonts.IndexOf(font))}\fs{(int)Math.Round(size * 2)}\dn{(int)Math.Round(lower * 2)}\cf{Math.Max(0, colors.IndexOf(InkOf(first.Format))) + 1} ");
        sb.Append(EscapeRtf(first.Text[..1])).AppendLine(@"}\par");
    }

    /// <summary>A paragraph without its first letter, the drop cap's, for writing what follows the frame.</summary>
    private static SharpWriter.Model.Paragraph WithoutFirstLetter(SharpWriter.Model.Paragraph paragraph)
    {
        var first = paragraph.Runs[0];
        var runs = (first.Length > 1 ? new[] { first.Slice(1, first.Length - 1) } : Array.Empty<SharpWriter.Model.Run>()).Concat(paragraph.Runs.Skip(1)).ToList();
        return new SharpWriter.Model.Paragraph(runs, paragraph.Format with { DropCap = null });
    }

    /// <summary>Whether a paragraph's drop cap can be written: it has one, and starts with its letter.</summary>
    private static bool HasDropCap(SharpWriter.Model.Paragraph paragraph) =>
        paragraph.Format.DropCap != null && paragraph.Runs.Count > 0 && paragraph.Runs[0] is { IsObject: false, Length: > 0 } r && !char.IsWhiteSpace(r.Text[0]);
}
