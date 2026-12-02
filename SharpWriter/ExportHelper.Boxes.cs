using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;
using Paragraph = SharpWriter.Model.Paragraph;

namespace SharpWriter;

// Paragraph boxes and adventure documents in files (14.1).
//
// A box is Word's own paragraph border and shading in DOCX (w:pBdr, w:shd) and
// RTF (\brdrl and the like, \cbpat): Word joins neighbouring paragraphs whose
// borders are the same into one box, as the editor does. PDF has the editor's
// own drawing of it. That a document
// is an adventure, and for which system, is a document variable in DOCX and RTF
// (SharpWriter.Adventure), which Word keeps and shows nowhere.
public static partial class ExportHelper
{
    // ========================================
    // DOCX
    // ========================================

    /// <summary>A box as Word's paragraph borders, with the space between text and rule; null when it has no rules.</summary>
    private static ParagraphBorders? DocxBorders(ParagraphBox box)
    {
        if (!box.HasBorder) return null;
        var size = (uint)Math.Clamp(Math.Round(box.BorderWidth * 8), 2, 96);   // eighths of a point
        var colour = box.Border.TrimStart('#');
        var style = box.Style switch
        {
            Model.BorderStyle.Double => BorderValues.Double,
            Model.BorderStyle.Dotted => BorderValues.Dotted,
            Model.BorderStyle.Dashed => BorderValues.Dashed,
            _ => BorderValues.Single,
        };
        T Rule<T>(double space) where T : BorderType, new() =>
            new() { Val = style, Size = size, Space = (uint)Math.Round(space), Color = colour };

        // In the schema's order: top, left, bottom, right.
        var borders = new ParagraphBorders();
        if (box.Has(BoxEdges.Top)) borders.Append(Rule<TopBorder>(ParagraphBox.Padding));
        if (box.Has(BoxEdges.Left)) borders.Append(Rule<LeftBorder>(ParagraphBox.Inset));
        if (box.Has(BoxEdges.Bottom)) borders.Append(Rule<BottomBorder>(ParagraphBox.Padding));
        if (box.Has(BoxEdges.Right)) borders.Append(Rule<RightBorder>(ParagraphBox.Inset));
        return borders;
    }

    private static Shading? DocxShading(ParagraphBox box) =>
        box.Fill.Length == 0 ? null : new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = box.Fill.TrimStart('#') };

    /// <summary>A box's borders and shading, in that order, for a paragraph's or a style's properties (after numPr, before spacing).</summary>
    private static IEnumerable<DocumentFormat.OpenXml.OpenXmlElement> DocxBox(ParagraphBox? box)
    {
        if (box == null) yield break;
        if (DocxBorders(box) is { } borders) yield return borders;
        if (DocxShading(box) is { } shading) yield return shading;
    }

    /// <summary>
    /// The settings part, when the document needs one: Word asked to update
    /// fields on opening (for a table of contents), and the adventure's system
    /// as a document variable.
    /// </summary>
    private static void AddDocxSettings(MainDocumentPart main, bool updateFields, AdventureSettings? adventure, IReadOnlyList<StatBlockContent> statBlocks,
                                        bool trackRevisions = false, bool oddEvenHeaders = false, HyphenationSettings? hyphenation = null)
    {
        var hyphenate = hyphenation != null && hyphenation != HyphenationSettings.Default;
        if (!updateFields && adventure == null && statBlocks.Count == 0 && !trackRevisions && !oddEvenHeaders && !hyphenate) return;
        var settings = new Settings();
        // In the schema's order: whether changes are tracked comes well before the rest.
        if (trackRevisions) settings.Append(new TrackRevisions());
        // Hyphenation (Phase 55), as Word writes it: after the tracking, before the odd and even pages.
        if (hyphenate && hyphenation != null)
        {
            if (hyphenation.Automatic) settings.Append(new AutoHyphenation());
            if (hyphenation.ConsecutiveLimit > 0) settings.Append(new ConsecutiveHyphenLimit { Val = (ushort)hyphenation.ConsecutiveLimit });
            settings.Append(new HyphenationZone { Val = Twips(hyphenation.Zone) });
            if (!hyphenation.Caps) settings.Append(new DoNotHyphenateCaps());
        }
        if (oddEvenHeaders) settings.Append(new EvenAndOddHeaders());   // different odd and even pages, the document's (Phase 47)
        if (updateFields) settings.Append(new UpdateFieldsOnOpen { Val = true });

        // The adventure's system, and each stat block whole, as document variables.
        var variables = new DocumentVariables();
        if (adventure != null) variables.Append(new DocumentVariable { Name = AdventureSettings.DocumentVariable, Val = adventure.System });
        for (var n = 0; n < statBlocks.Count; n++)
            variables.Append(new DocumentVariable { Name = StatBlockVariable(n + 1), Val = statBlocks[n].ToJson() });
        if (variables.HasChildren) settings.Append(variables);
        main.AddNewPart<DocumentSettingsPart>().Settings = settings;
    }

    // ========================================
    // RTF
    // ========================================

    /// <summary>A box's colours, for the colour table.</summary>
    private static IEnumerable<string> BoxColours(ParagraphBox? box)
    {
        if (box == null) yield break;
        if (box.Fill.Length > 0) yield return box.Fill;
        if (box.HasBorder) yield return box.Border;
    }

    /// <summary>A box as RTF paragraph borders (\brdrt and the like, each with its width, space and colour) and shading.</summary>
    private static string RtfBox(ParagraphBox? box, List<string> colors)
    {
        if (box == null) return "";
        var sb = new StringBuilder();
        if (box.HasBorder)
        {
            var colour = colors.IndexOf(box.Border) + 1;
            var width = Twip(Math.Clamp(box.BorderWidth, 0.25, 6));   // \brdrw is in twips, at most 75 for a single rule's own scale
            var style = box.Style switch
            {
                Model.BorderStyle.Double => @"\brdrdb",
                Model.BorderStyle.Dotted => @"\brdrdot",
                Model.BorderStyle.Dashed => @"\brdrdash",
                _ => @"\brdrs",
            };
            void Side(string side, double space) => sb.Append($@"\brdr{side}{style}\brdrw{width}\brsp{Twip(space)}\brdrcf{colour}");
            if (box.Has(BoxEdges.Top)) Side("t", ParagraphBox.Padding);
            if (box.Has(BoxEdges.Left)) Side("l", ParagraphBox.Inset);
            if (box.Has(BoxEdges.Bottom)) Side("b", ParagraphBox.Padding);
            if (box.Has(BoxEdges.Right)) Side("r", ParagraphBox.Inset);
        }
        if (box.Fill.Length > 0) sb.Append($@"\cbpat{colors.IndexOf(box.Fill) + 1}");
        return sb.ToString();
    }

    /// <summary>The adventure's system as an RTF document variable, which Word keeps.</summary>
    private static void AppendRtfAdventure(StringBuilder sb, AdventureSettings? adventure)
    {
        if (adventure == null) return;
        sb.Append(@"{\*\docvar {").Append(AdventureSettings.DocumentVariable).Append("}{").Append(EscapeRtf(adventure.System)).AppendLine("}}");
    }
}
