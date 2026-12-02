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
using Style = DocumentFormat.OpenXml.Wordprocessing.Style;
using TabStop = DocumentFormat.OpenXml.Wordprocessing.TabStop;

namespace SharpWriter;

// The index (Phase 45) in Word's terms: each mark an XE field, the index an
// INDEX field whose result is an entry a paragraph in Word's Index styles.
public static partial class ExportHelper
{
    /// <summary>Each index mark's page as the editor laid it out, by offset, while a DOCX or RTF is written.</summary>
    private static IReadOnlyDictionary<int, string>? _indexPages;

    private static string? IndexPage(int mark) => _indexPages != null && _indexPages.TryGetValue(mark, out var page) ? page : null;

    /// <summary>What Word writes when nothing is marked.</summary>
    private const string NoIndexEntries = Indexing.NoEntries;

    private static Run FieldMark(FieldCharValues kind) => new(new FieldChar { FieldCharType = kind });
    private static Run FieldInstruction(string code) => new(new FieldCode(code) { Space = SpaceProcessingModeValues.Preserve });
    private static Run TextRun(string text) => new(new Text(text) { Space = SpaceProcessingModeValues.Preserve });

    /// <summary>A mark as Word writes it: the XE field's begin, its instruction, its end; no result.</summary>
    private static IEnumerable<OpenXmlElement> DocxIndexMark(IndexMarkContent mark) => new OpenXmlElement[]
    {
        FieldMark(FieldCharValues.Begin), FieldInstruction(" " + mark.FieldInstruction + " "), FieldMark(FieldCharValues.End),
    };

    /// <summary>
    /// An index's paragraphs: the field begins in the first and ends in the
    /// last; an entry a paragraph, in Index 1, 2, 3 or Index Heading. Set in
    /// columns, it begins and ends in paragraphs of its own, for the section
    /// breaks the caller puts in them, as Word has it.
    /// </summary>
    private static List<Paragraph> BuildDocxIndex(TextDocument document, IndexContent index, double contentWidth)
    {
        var instruction = " " + index.FieldInstruction + " ";
        var columnWidth = (contentWidth - 36 * (index.Columns - 1)) / Math.Max(1, index.Columns);
        var lines = Indexing.Build(document.Paragraphs, index.LetterHeadings);

        Paragraph Entry(IndexLine line)
        {
            var properties = new ParagraphProperties(new ParagraphStyleId { Val = line.Heading ? "IndexHeading" : $"Index{Math.Min(line.Level, 3)}" });
            if (index.RightAlign && !line.Heading)
                properties.Append(new Tabs(new TabStop { Val = TabStopValues.Right, Leader = TabStopLeaderCharValues.Dot, Position = (int)Math.Round(columnWidth * 20) }));
            var paragraph = new Paragraph(properties);
            var parts = line.Display(IndexPage, index.RightAlign).Split('\t');
            for (var i = 0; i < parts.Length; i++)
            {
                if (i > 0) paragraph.Append(new Run(new TabChar()));
                if (parts[i].Length > 0) paragraph.Append(TextRun(parts[i]));
            }
            return paragraph;
        }

        var paragraphs = new List<Paragraph>();
        var own = index.Columns > 1;
        if (own) paragraphs.Add(new Paragraph());
        if (lines.Count == 0) paragraphs.Add(new Paragraph(TextRun(NoIndexEntries)));
        else paragraphs.AddRange(lines.Select(Entry));
        if (own) paragraphs.Add(new Paragraph());

        // The field around them: begun at the first paragraph's start, ended at the last's end.
        var first = paragraphs[0];
        var after = first.ParagraphProperties as OpenXmlElement;
        var begin = new OpenXmlElement[] { FieldMark(FieldCharValues.Begin), FieldInstruction(instruction), FieldMark(FieldCharValues.Separate) };
        if (after != null) foreach (var element in begin.Reverse()) after.InsertAfterSelf(element);
        else foreach (var element in begin.Reverse()) first.PrependChild(element);
        paragraphs[^1].Append(FieldMark(FieldCharValues.End));
        return paragraphs;
    }

    /// <summary>
    /// The section properties for the part of a section after an index set in
    /// columns: continuous, with no headers or footers of its own (so the same
    /// as before) and its page numbers not restarted.
    /// </summary>
    private static SectionProperties ContinuedSection(SectionProperties full)
    {
        var continued = (SectionProperties)full.CloneNode(true);
        foreach (var element in continued.ChildElements.Where(e => e is HeaderReference or FooterReference or TitlePage or SectionType).ToList()) element.Remove();
        if (continued.GetFirstChild<PageNumberType>() is { } numbers) numbers.Start = null;
        continued.GetFirstChild<PageSize>()!.InsertBeforeSelf(new SectionType { Val = SectionMarkValues.Continuous });
        return continued;
    }

    /// <summary>The section an index's columns are: the continued one, in so many columns, a half-inch apart as Word sets them.</summary>
    private static SectionProperties ColumnsSection(SectionProperties continued, int columns)
    {
        var section = (SectionProperties)continued.CloneNode(true);
        var set = new Columns { ColumnCount = (short)columns, Space = "720" };
        if (section.GetFirstChild<Columns>() is { } existing) existing.InsertBeforeSelf(set).NextSibling()!.Remove();
        else
        {
            // In CT_SectPr's order: after the page numbering and what comes before it.
            OpenXmlElement? anchor = section.GetFirstChild<PageNumberType>() ?? (OpenXmlElement?)section.GetFirstChild<LineNumberType>()
                                     ?? section.GetFirstChild<PageBorders>() ?? (OpenXmlElement?)section.GetFirstChild<PaperSource>()
                                     ?? section.GetFirstChild<PageMargin>();
            if (anchor != null) anchor.InsertAfterSelf(set);
            else section.Append(set);
        }
        return section;
    }

    // ========================================
    // RTF
    // ========================================

    /// <summary>A mark as Word writes it in RTF: <c>{\xe {Apples\:Green}{\txe See Fruit}}</c>, the levels apart by <c>\:</c>.</summary>
    private static string RtfIndexMark(IndexMarkContent mark)
    {
        var sb = new StringBuilder(@"{\xe {");
        sb.Append(string.Join(@"\:", mark.Levels.Select(EscapeRtf))).Append('}');
        if (!string.IsNullOrWhiteSpace(mark.See)) sb.Append(@"{\txe ").Append(EscapeRtf(mark.See!)).Append('}');
        return sb.Append('}').ToString();
    }

    /// <summary>
    /// An index: the INDEX field, its result an entry a paragraph, indented by
    /// level with a hanging indent as Word's Index styles are. Set in columns,
    /// the result is between two section breaks, as Word writes it: one that
    /// begins the columns, and one that ends them, the section carrying on.
    /// </summary>
    private static void AppendRtfIndex(StringBuilder sb, TextDocument document, IndexContent index, CharacterFormat format,
                                       List<string> fonts, List<string> colors, SectionRegion section)
    {
        var font = $@"\f{Math.Max(0, fonts.IndexOf(format.FontFamily))}\fs{(int)Math.Round(format.FontSize * 2)}\cf{colors.IndexOf(InkOf(format)) + 1}";
        var columnWidth = (section.Setup.ContentWidth - 36 * (index.Columns - 1)) / Math.Max(1, index.Columns);
        sb.Append(@"{\field{\*\fldinst {").Append(EscapeRtf(index.FieldInstruction).Replace("\t", @"\tab ")).Append(@"}}{\fldrslt ");
        if (index.Columns > 1)
        {
            sb.Append(@"\pard\plain\sect ");
            AppendRtfSection(sb, section, fonts, colors, "", continued: true, columns: index.Columns);
        }

        var lines = Indexing.Build(document.Paragraphs, index.LetterHeadings);
        if (lines.Count == 0) sb.Append(@"\pard\ql\plain").Append(font).Append(' ').Append(NoIndexEntries).AppendLine(@"\par");
        foreach (var line in lines)
        {
            sb.Append(@"\pard\ql");
            if (line.Heading) sb.Append(@"\keepn\sb120\plain").Append(font).Append(@"\b ");
            else
            {
                sb.Append($@"\li{line.Level * 240}\fi-240");
                if (index.RightAlign) sb.Append($@"\tqr\tldot\tx{Twip(columnWidth)}");
                sb.Append(@"\plain").Append(font).Append(' ');
            }
            sb.Append(string.Join(@"\tab ", line.Display(IndexPage, index.RightAlign).Split('\t').Select(EscapeRtf))).AppendLine(@"\par");
        }

        if (index.Columns > 1)
        {
            sb.Append(@"\pard\plain\sect ");
            AppendRtfSection(sb, section, fonts, colors, "", continued: true);
        }
        sb.AppendLine("}}");
        // Again after the field, as Word writes it: closing its group may put back the section from before it.
        if (index.Columns > 1) AppendRtfSection(sb, section, fonts, colors, "", continued: true);
    }

    /// <summary>Word's index styles: Index 1 to 3 indented by level with a hanging indent, and Index Heading.</summary>
    private static void AddDocxIndexStyles(Styles styles)
    {
        for (var level = 1; level <= 3; level++)
            styles.Append(new Style(
                new StyleName { Val = $"index {level}" },
                new BasedOn { Val = DocxStyleId(StyleSheet.NormalStyle) },
                new NextParagraphStyle { Val = DocxStyleId(StyleSheet.NormalStyle) },
                new UIPriority { Val = 99 },
                new UnhideWhenUsed(),
                new StyleParagraphProperties(
                    new SpacingBetweenLines { After = "0" },
                    new Indentation { Left = (level * 240).ToString(CultureInfo.InvariantCulture), Hanging = "240" }))
            { Type = StyleValues.Paragraph, StyleId = $"Index{level}" });
        styles.Append(new Style(
            new StyleName { Val = "index heading" },
            new BasedOn { Val = DocxStyleId(StyleSheet.NormalStyle) },
            new NextParagraphStyle { Val = "Index1" },
            new UIPriority { Val = 99 },
            new UnhideWhenUsed(),
            new StyleParagraphProperties(new KeepNext(), new SpacingBetweenLines { Before = "120", After = "0" }),
            new StyleRunProperties(new Bold()))
        { Type = StyleValues.Paragraph, StyleId = "IndexHeading" });
    }
}
