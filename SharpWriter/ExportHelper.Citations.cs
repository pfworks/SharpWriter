using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.CustomXmlDataProperties;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;

using Paragraph = DocumentFormat.OpenXml.Wordprocessing.Paragraph;
using Run = DocumentFormat.OpenXml.Wordprocessing.Run;
using Style = DocumentFormat.OpenXml.Wordprocessing.Style;

namespace SharpWriter;

// Citations and the bibliography (Phase 58) in Word's terms: the sources a
// customXml part of b:Sources, its StyleName the style; a citation Word's
// CITATION field in its citation content control; the bibliography Word's
// BIBLIOGRAPHY field, its result an entry a paragraph in Word's Bibliography
// style with its half-inch hanging indent. In RTF the same fields, and the
// sources' XML in #Writer's own group.
public static partial class ExportHelper
{
    /// <summary>The document being written, for what its citations and bibliography show.</summary>
    private static TextDocument? _citeDocument;

    private static Dictionary<string, int>? _citeNumbers;

    private static void BeginCitations(TextDocument document)
    {
        _citeDocument = document;
        _citeNumbers = Citations.IsNumbered(document.CitationStyle) ? Citations.Numbers(document.Sources, Citations.CitedInOrder(document)) : null;
    }

    private static string CitationWords(CitationContent citation) =>
        _citeDocument is { } document ? Citations.Shown(document, citation, _citeNumbers) : citation.LastShown ?? Citations.InvalidSource;

    private static bool HasCitations(TextDocument document) =>
        document.Sources.Count > 0 || document.CitationStyle != CitationStyle.Apa || document.Paragraphs.Any(p => p.Runs.Any(r => r.IsCitation || r.IsBibliography));

    /// <summary>The sources, as Word keeps them: a customXml part with its properties naming the bibliography schema.</summary>
    private static void AddDocxSources(MainDocumentPart mainPart, TextDocument document)
    {
        if (!HasCitations(document)) return;
        var part = mainPart.AddCustomXmlPart(CustomXmlPartType.CustomXml);
        var xml = new XDocument(new XDeclaration("1.0", "UTF-8", "no"), SourcesXml.Write(document.Sources, document.CitationStyle, Citations.CitedInOrder(document)));
        using (var stream = part.GetStream(System.IO.FileMode.Create))
        using (var writer = new System.IO.StreamWriter(stream, new UTF8Encoding(false)))
            xml.Save(writer, SaveOptions.DisableFormatting);
        var properties = part.AddNewPart<CustomXmlPropertiesPart>();
        properties.DataStoreItem = new DataStoreItem(new SchemaReferences(new SchemaReference { Uri = SourcesXml.B.NamespaceName }))
        {
            ItemId = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}",
        };
    }

    /// <summary>A citation: Word's CITATION field in its citation content control, its result what it shows.</summary>
    private static OpenXmlElement DocxCitation(CitationContent citation, RunProperties properties, int id) =>
        new SdtRun(
            new SdtProperties(new SdtId { Val = id }, new SdtContentCitation()),
            new SdtContentRun(
                FieldMark(FieldCharValues.Begin),
                FieldInstruction(" " + Citations.FieldInstruction(citation)),
                FieldMark(FieldCharValues.Separate),
                DocxTextRun(properties, CitationWords(citation)),
                FieldMark(FieldCharValues.End)));

    private static int _citationIds;

    /// <summary>The bibliography: the BIBLIOGRAPHY field, begun in its first entry's paragraph and ended after its last.</summary>
    private static List<Paragraph> BuildDocxBibliography(TextDocument document)
    {
        var paragraphs = new List<Paragraph>();
        foreach (var entry in Citations.Entries(document))
        {
            var paragraph = new Paragraph(new ParagraphProperties(new ParagraphStyleId { Val = "Bibliography" }, new Indentation { Left = "720", Hanging = "720" }));
            foreach (var part in entry)
            {
                var pieces = part.Text.Split('\t');
                for (var i = 0; i < pieces.Length; i++)
                {
                    if (i > 0) paragraph.Append(new Run(new TabChar()));
                    if (pieces[i].Length == 0) continue;
                    var run = TextRun(pieces[i]);
                    if (part.Italic) run.PrependChild(new RunProperties(new Italic(), new ItalicComplexScript()));
                    paragraph.Append(run);
                }
            }
            paragraphs.Add(paragraph);
        }
        var first = paragraphs[0];
        var after = (OpenXmlElement)first.ParagraphProperties!;
        foreach (var element in new OpenXmlElement[] { FieldMark(FieldCharValues.Begin), FieldInstruction(" " + Citations.BibliographyInstruction + " "), FieldMark(FieldCharValues.Separate) }.Reverse())
            after.InsertAfterSelf(element);
        paragraphs.Add(new Paragraph(FieldMark(FieldCharValues.End)));
        return paragraphs;
    }

    /// <summary>Word's Bibliography style: Normal's, as Word defines it.</summary>
    private static void AddDocxBibliographyStyle(Styles styles) =>
        styles.Append(new Style(
            new StyleName { Val = "Bibliography" },
            new BasedOn { Val = DocxStyleId(StyleSheet.NormalStyle) },
            new NextParagraphStyle { Val = DocxStyleId(StyleSheet.NormalStyle) },
            new UIPriority { Val = 37 },
            new UnhideWhenUsed())
        { Type = StyleValues.Paragraph, StyleId = "Bibliography" });

    // ---- RTF ----------------------------------------------------------------

    /// <summary>The sources in #Writer's own group, Word's XML as text, which other readers skip.</summary>
    private static void AppendRtfSources(StringBuilder sb, TextDocument document)
    {
        if (!HasCitations(document)) return;
        var xml = SourcesXml.Write(document.Sources, document.CitationStyle, Citations.CitedInOrder(document)).ToString(SaveOptions.DisableFormatting);
        sb.Append(@"{\*\swsources ").Append(EscapeRtf(xml)).AppendLine("}");
        // And as Word keeps them, its custom XML store, which is what Word reads.
        var store = SourcesXml.DataStore(document.Sources, document.CitationStyle, Citations.CitedInOrder(document));
        sb.Append(@"{\*\datastore ");
        for (var i = 0; i < store.Length; i++)
        {
            if (i % 64 == 0) sb.AppendLine();
            sb.Append(store[i].ToString("x2"));
        }
        sb.AppendLine("}");
    }

    /// <summary>The bibliography: the BIBLIOGRAPHY field, an entry a paragraph with Word's hanging indent as its result.</summary>
    private static void AppendRtfBibliography(StringBuilder sb, TextDocument document, string formatting)
    {
        sb.Append(@"\pard\plain\fi-720\li720 ").Append(formatting).Append(@" {\field{\*\fldinst { BIBLIOGRAPHY }}{\fldrslt {");
        var entries = Citations.Entries(document);
        for (var e = 0; e < entries.Count; e++)
        {
            if (e > 0) sb.Append(@"\par ");
            foreach (var part in entries[e])
            {
                var text = EscapeRtf(part.Text).Replace("\t", @"\tab ");
                sb.Append(part.Italic ? @"{\i " + text + "}" : text);
            }
        }
        sb.AppendLine(@"}}}\par");
    }
}
