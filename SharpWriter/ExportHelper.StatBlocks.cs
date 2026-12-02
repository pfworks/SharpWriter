using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;
using Paragraph = DocumentFormat.OpenXml.Wordprocessing.Paragraph;
using Run = DocumentFormat.OpenXml.Wordprocessing.Run;

using TabStop = DocumentFormat.OpenXml.Wordprocessing.TabStop;

namespace SharpWriter;

// Stat blocks in files (14.2). Each format sets the block's lines
// (StatBlockContent.Lines) as the editor does: shaded, a bar at the top and
// foot, the name in the accent colour, the abilities on tab stops or in a
// table. Each also carries the creature whole, so it opens as a stat block
// again: in DOCX a document variable named by the block's content control,
// in RTF a {\*\swstatblock} group ahead of its paragraphs and
// {\*\swstatblockend} after them. PDF only shows it.
public static partial class ExportHelper
{
    /// <summary>The document variable holding the <paramref name="number"/>th stat block (from 1), and its content control's tag.</summary>
    public static string StatBlockVariable(int number) => "SharpWriter.StatBlock." + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The document's stat blocks, each once, in order: what the variables number.</summary>
    private static List<StatBlockContent> StatBlocksIn(TextDocument document) =>
        document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsStatBlock).Select(r => r.StatBlock!).Distinct().ToList();

    /// <summary>The ability table's stops in a third of the block, in points from the third's left: score, modifier and save each end at one.</summary>
    private static (double Unit, double Score, double Modifier, double Save) AbilityStops(double third, double fontSize)
    {
        var unit = Math.Min(fontSize, third / 9.3);
        return (unit, 3.9 * unit, 6.0 * unit, 8.3 * unit);
    }

    /// <summary>The ability table's cells for one row, tab-separated: name, score, modifier, save for each third; the heads alone for the header.</summary>
    private static string AbilityTabs(StatLine line) =>
        string.Concat(Enumerable.Range(0, 3).Select(c => (c > 0 ? "\t" : "") + (line.Kind == StatLineKind.AbilityHeader
            ? "\t\tMOD\tSAVE"
            : $"{line.Abilities![c].Label}\t{line.Abilities[c].Score}\t{line.Abilities[c].Modifier}\t{line.Abilities[c].Save}")));

    // ========================================
    // DOCX
    // ========================================

    /// <summary>
    /// A stat block as Word paragraphs in a content control tagged with the
    /// document variable that holds it: shaded, ruled where the block has rules,
    /// the abilities on right-aligned tab stops.
    /// </summary>
    private static SdtBlock BuildDocxStatBlock(StatBlockContent block, int number, CharacterFormat format)
    {
        var tag = StatBlockVariable(number);
        SdtProperties Properties() => new(new SdtAlias { Val = "Stat Block: " + block.Name }, new Tag { Val = tag }, new SdtId { Val = 7000 + number });

        // DCC's line: one paragraph, the name in bold.
        if (block.Kind == StatBlockKind.Line)
        {
            var paragraph = new Paragraph(new ParagraphProperties(new SpacingBetweenLines { Before = "60", After = "120" }));
            foreach (var span in block.Lines()[0].Spans)
            {
                var properties = new RunProperties(new RunFonts { Ascii = format.FontFamily, HighAnsi = format.FontFamily });
                if (span.Bold) properties.Append(new Bold());
                properties.Append(new FontSize { Val = ((int)Math.Round(format.FontSize * 2)).ToString(CultureInfo.InvariantCulture) });
                paragraph.Append(new Run(properties, new Text(span.Text) { Space = SpaceProcessingModeValues.Preserve }));
            }
            return new SdtBlock(Properties(), new SdtContentBlock(paragraph));
        }

        var accent = StatLine.Accent.TrimStart('#');
        var fill = StatLine.Background.TrimStart('#');
        var lines = block.Lines();
        var column = 3.4 * 72;   // a two-column page's column, near enough: Word lays the stops out within it
        var third = (column - 16) / 3;
        var stops = AbilityStops(third, format.FontSize);
        string Half(double points) => ((int)Math.Round(points * 2)).ToString(CultureInfo.InvariantCulture);
        string TwipsOf(double points) => ((int)Math.Round(points * 20)).ToString(CultureInfo.InvariantCulture);

        Run Text(string text, bool bold, bool italic, double size, string? colour)
        {
            var properties = new RunProperties(new RunFonts { Ascii = format.FontFamily, HighAnsi = format.FontFamily });
            if (bold) properties.Append(new Bold());
            if (italic) properties.Append(new Italic());
            if (colour != null) properties.Append(new Color { Val = colour });
            properties.Append(new FontSize { Val = Half(size) });
            var run = new Run(properties);
            var parts = text.Split('\t');
            for (var k = 0; k < parts.Length; k++)
            {
                if (k > 0) run.Append(new TabChar());
                if (parts[k].Length > 0) run.Append(new Text(parts[k]) { Space = SpaceProcessingModeValues.Preserve });
            }
            return run;
        }

        // No line kept with the next: a long block runs on to the next page, as #Writer
        // lays it out and as the printed books do (the user's choice, 2026-11-16).
        Paragraph Line(bool first, bool last, bool rule, double after, Tabs? tabs = null)
        {
            var properties = new ParagraphProperties();
            var borders = new ParagraphBorders();
            if (first) borders.Append(new TopBorder { Val = BorderValues.Single, Size = 24, Space = 1, Color = accent });
            if (last) borders.Append(new BottomBorder { Val = BorderValues.Single, Size = 24, Space = 1, Color = accent });
            else if (rule) borders.Append(new BottomBorder { Val = BorderValues.Single, Size = 8, Space = 1, Color = accent });
            if (borders.HasChildren) properties.Append(borders);
            properties.Append(new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = fill });
            if (tabs != null) properties.Append(tabs);
            properties.Append(new SpacingBetweenLines { Before = "0", After = TwipsOf(after) });
            properties.Append(new Indentation { Left = "120", Right = "120" });
            return new Paragraph(properties);
        }

        var content = new SdtContentBlock();
        for (var k = 0; k < lines.Count; k++)
        {
            var line = lines[k];
            var (first, last) = (k == 0, false);   // the foot, below, closes the block
            switch (line.Kind)
            {
                case StatLineKind.Rule:
                    // A rule: the paragraph before it ruled beneath.
                    if (content.LastChild is Paragraph previous && previous.ParagraphProperties is { } pp)
                    {
                        var borders = pp.ParagraphBorders ?? pp.InsertAt(new ParagraphBorders(), pp.KeepNext != null ? 1 : 0);
                        if (borders.BottomBorder == null) borders.Append(new BottomBorder { Val = BorderValues.Single, Size = 8, Space = 1, Color = accent });
                    }
                    break;

                case StatLineKind.AbilityHeader:
                case StatLineKind.Abilities:
                {
                    var tabs = new Tabs();
                    for (var c = 0; c < 3; c++)
                    {
                        var left = c * third;
                        if (c > 0) tabs.Append(new TabStop { Val = TabStopValues.Left, Position = (int)Math.Round(left * 20) });
                        foreach (var stop in new[] { stops.Score, stops.Modifier, stops.Save })
                            tabs.Append(new TabStop { Val = TabStopValues.Right, Position = (int)Math.Round((left + stop) * 20) });
                    }
                    var paragraph = Line(first, last, false, 0, tabs);
                    var header = line.Kind == StatLineKind.AbilityHeader;
                    paragraph.Append(Text(AbilityTabs(line), header, false, header ? stops.Unit * 0.68 : stops.Unit, header ? accent : null));
                    content.Append(paragraph);
                    break;
                }

                case StatLineKind.Name:
                {
                    var paragraph = Line(first, last, false, 0);
                    paragraph.Append(Text(line.Text, true, false, format.FontSize * 1.55, accent));
                    content.Append(paragraph);
                    break;
                }

                case StatLineKind.SectionHeading:
                {
                    var paragraph = Line(first, last, true, 2);
                    paragraph.ParagraphProperties!.SpacingBetweenLines!.Before = "80";
                    paragraph.Append(Text(line.Text.ToUpperInvariant(), true, false, format.FontSize * 1.1, accent));
                    content.Append(paragraph);
                    break;
                }

                default:
                {
                    var paragraph = Line(first, last, false, line.Kind == StatLineKind.Entry ? 3 : 0);
                    foreach (var span in line.Spans) paragraph.Append(Text(span.Text, span.Bold, span.Italic, format.FontSize, null));
                    content.Append(paragraph);
                    break;
                }
            }
        }

        // The foot: a closing paragraph, ruled thick beneath, whatever the last line was.
        var foot = Line(false, true, false, 6);
        foot.Append(Text("", false, false, 4, null));
        content.Append(foot);

        return new SdtBlock(Properties(), content);
    }

    // ========================================
    // RTF
    // ========================================

    /// <summary>
    /// A stat block in RTF: the creature whole in {\*\swstatblock}, for #Writer;
    /// then its lines as shaded paragraphs for every reader, ruled as the block
    /// is; then {\*\swstatblockend}.
    /// </summary>
    private static void AppendRtfStatBlock(StringBuilder sb, StatBlockContent block, CharacterFormat format, List<string> fonts, List<string> colors)
    {
        var accent = colors.IndexOf(StatLine.Accent) + 1;
        var fill = colors.IndexOf(StatLine.Background) + 1;
        var font = $@"\f{Math.Max(0, fonts.IndexOf(format.FontFamily))}";
        int Half(double points) => (int)Math.Round(points * 2);
        var third = (3.4 * 72 - 16) / 3;
        var stops = AbilityStops(third, format.FontSize);

        sb.Append(@"{\*\swstatblock ").Append(block.ToBase64()).AppendLine("}");

        // DCC's line: one paragraph, the name in bold.
        if (block.Kind == StatBlockKind.Line)
        {
            sb.Append(@"\pard\ql\sb60\sa120");
            foreach (var span in block.Lines()[0].Spans)
                sb.Append($@"\plain{font}\fs{Half(format.FontSize)}").Append(span.Bold ? @"\b" : "").Append(' ').Append(EscapeRtf(span.Text));
            sb.AppendLine(@"\par");
            sb.AppendLine(@"{\*\swstatblockend}");
            return;
        }

        var lines = block.Lines();
        for (var k = 0; k < lines.Count; k++)
        {
            var line = lines[k];
            if (line.Kind == StatLineKind.Rule) continue;   // drawn as the rule under the line before
            var ruledBelow = k + 1 < lines.Count && lines[k + 1].Kind == StatLineKind.Rule || line.Kind == StatLineKind.SectionHeading;

            sb.Append(@"\pard\li120\ri120\sa").Append(line.Kind == StatLineKind.Entry ? 60 : 0).Append(@"\cbpat").Append(fill);
            if (k == 0) sb.Append($@"\brdrt\brdrs\brdrw30\brsp20\brdrcf{accent}");
            if (ruledBelow) sb.Append($@"\brdrb\brdrs\brdrw10\brsp20\brdrcf{accent}");
            if (line.Kind is StatLineKind.Abilities or StatLineKind.AbilityHeader)
                for (var c = 0; c < 3; c++)
                {
                    if (c > 0) sb.Append($@"\tx{Twip(c * third)}");
                    foreach (var stop in new[] { stops.Score, stops.Modifier, stops.Save }) sb.Append($@"\tqr\tx{Twip(c * third + stop)}");
                }

            switch (line.Kind)
            {
                case StatLineKind.Name:
                    sb.Append($@"\plain{font}\fs{Half(format.FontSize * 1.55)}\b\cf{accent} ").Append(EscapeRtf(line.Text));
                    break;
                case StatLineKind.SectionHeading:
                    sb.Append($@"\sb80\plain{font}\fs{Half(format.FontSize * 1.1)}\b\cf{accent} ").Append(EscapeRtf(line.Text.ToUpperInvariant()));
                    break;
                case StatLineKind.AbilityHeader:
                    sb.Append($@"\plain{font}\fs{Half(stops.Unit * 0.68)}\b\cf{accent} ").Append(EscapeRtf(AbilityTabs(line)).Replace("\t", @"\tab "));
                    break;
                case StatLineKind.Abilities:
                    sb.Append($@"\plain{font}\fs{Half(stops.Unit)} ").Append(EscapeRtf(AbilityTabs(line)).Replace("\t", @"\tab "));
                    break;
                default:
                    foreach (var span in line.Spans)
                        sb.Append($@"\plain{font}\fs{Half(format.FontSize)}").Append(span.Bold ? @"\b" : "").Append(span.Italic ? @"\i" : "")
                          .Append(' ').Append(EscapeRtf(span.Text));
                    break;
            }
            sb.AppendLine(@"\par");
        }

        // The foot: a thin paragraph ruled thick beneath.
        sb.AppendLine($@"\pard\li120\ri120\sa120\cbpat{fill}\brdrb\brdrs\brdrw30\brsp20\brdrcf{accent}\plain\fs8 \par");
        sb.AppendLine(@"{\*\swstatblockend}");
    }
}
