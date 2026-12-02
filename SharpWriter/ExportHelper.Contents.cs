using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;
using Paragraph = DocumentFormat.OpenXml.Wordprocessing.Paragraph;
using Run = DocumentFormat.OpenXml.Wordprocessing.Run;
using Style = DocumentFormat.OpenXml.Wordprocessing.Style;

using TabStop = DocumentFormat.OpenXml.Wordprocessing.TabStop;
using Captions = SharpWriter.Model.Captions;

namespace SharpWriter;

// Styles and the table of contents in Word and RTF files (13.4).
//
// Word builds a table of contents from heading styles, so a .docx names each
// paragraph's style and defines the styles, with outline levels for Heading
// 1-3 (not the Title, which Word leaves out, as the editor does). The table of
// contents itself is Word's own: a TOC field inside the content control Word
// puts one in, its entries filled in and linked to bookmarks on the headings,
// with page numbers from the editor's layout when it has them; the file asks
// Word to update its fields on opening, so the numbers come out as Word lays
// the pages. RTF has the same field, its entries as the result, the headings
// bookmarked and given outline levels.
public static partial class ExportHelper
{
    /// <summary>The style sheet of the document being written as DOCX, so runs can say where they differ from their style.</summary>
    [ThreadStatic] private static StyleSheet? _docxStyles;

    /// <summary>A style's id in Word: its name without spaces ("Heading 1" is Heading1), as Word's own are.</summary>
    internal static string DocxStyleId(string name) => name.Replace(" ", "");

    /// <summary>A style's name in Word: the headings as Word's built-in "heading 1".</summary>
    private static string WordStyleName(string name) =>
        name.StartsWith("Heading ", StringComparison.Ordinal) ? "heading " + name[8..] : name;

    private static bool HasContents(TextDocument document) =>
        document.Paragraphs.Any(p => p.Runs.Any(r => r.IsToc));

    /// <summary>Each listed heading's bookmark, by paragraph: _Toc1, _Toc2 ... for links and page references.</summary>
    private static Dictionary<int, string> ContentsBookmarks(TextDocument document)
    {
        var bookmarks = new Dictionary<int, string>();
        if (!HasContents(document)) return bookmarks;
        var tocs = document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.IsToc).Select(r => r.Toc!).ToList();
        var deepest = tocs.Where(t => t.Caption == null).Select(t => t.Levels).DefaultIfEmpty(0).Max();
        var n = 1;
        var listed = deepest > 0 ? DocumentOutline.ContentsOf(document, new TocContent { Levels = deepest }) : Array.Empty<OutlineEntry>();
        // And each caption a table of figures lists.
        foreach (var label in tocs.Select(t => t.Caption).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            listed = listed.Concat(DocumentOutline.ContentsOf(document, new TocContent { Caption = label })).ToList();
        foreach (var entry in listed)
            if (!bookmarks.ContainsKey(entry.Paragraph)) bookmarks[entry.Paragraph] = $"_Toc{n++}";
        return bookmarks;
    }

    /// <summary>
    /// The bookmarks on headings a file needs: the table of contents' (_Toc1 …),
    /// then one on each other heading a link goes to (_Ref1 …, as Word names
    /// a cross-reference's), by paragraph.
    /// </summary>
    private static Dictionary<int, string> HeadingBookmarks(TextDocument document)
    {
        var bookmarks = ContentsBookmarks(document);
        var n = 1;
        var addresses = document.Paragraphs.SelectMany(p => p.Runs).Select(r => r.CrossRef?.Address ?? r.Format.Link);
        foreach (var address in addresses.Where(l => l != null && Hyperlinks.IsInternal(l)).Distinct())
            if (Hyperlinks.Target(document, address!) is { } paragraph && !bookmarks.ContainsKey(paragraph))
                bookmarks[paragraph] = $"_Ref{n++}";
        return bookmarks;
    }

    /// <summary>
    /// What each cross-reference shows, as a file's field result: as the
    /// editor shows it, its page from the editor's layout when there is one.
    /// A reader updating the fields works them out again in any case.
    /// </summary>
    private static Func<SharpWriter.Model.Paragraph, CrossRefContent, string> CrossRefWords(TextDocument document, IReadOnlyDictionary<int, string>? headingPages)
    {
        var index = new Dictionary<SharpWriter.Model.Paragraph, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < document.Paragraphs.Count; i++) index.TryAdd(document.Paragraphs[i], i);
        return (paragraph, reference) => CrossReferences.Shown(document, index.TryGetValue(paragraph, out var i) ? i : 0, reference,
                                                                heading => headingPages != null && headingPages.TryGetValue(heading, out var page) ? page : null);
    }

    /// <summary>What cross-references show, while a DOCX or RTF is written.</summary>
    private static Func<SharpWriter.Model.Paragraph, CrossRefContent, string>? _crossRefWords;

    /// <summary>The bookmark a link to a place in the document names; null when the place is no heading there is.</summary>
    private static Func<string, string?> PlaceBookmarks(TextDocument document, IReadOnlyDictionary<int, string> bookmarks) =>
        address => Hyperlinks.Target(document, address) is { } paragraph && bookmarks.TryGetValue(paragraph, out var name) ? name : null;

    // ========================================
    // DOCX
    // ========================================

    /// <summary>The styles part: the document's paragraph styles, and Word's table of contents styles.</summary>
    private static void AddDocxStyles(MainDocumentPart main, TextDocument document, double contentWidth)
    {
        // The document's defaults, said outright: with none, Word supplies its
        // own (1.08 lines and 8 pt after each paragraph), and every paragraph
        // that says nothing of its spacing opens looser than #Writer laid it.
        var styles = new Styles(new DocDefaults(
            new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(
                new SpacingBetweenLines { Before = "0", After = "0", Line = "240", LineRule = LineSpacingRuleValues.Auto }))));
        foreach (var style in document.Styles.Styles)
        {
            var normal = style.Name == StyleSheet.NormalStyle;
            var paragraph = new StyleParagraphProperties();
            if (style.Paragraph.KeepWithNext) paragraph.Append(new KeepNext());
            if (style.Paragraph.KeepTogether) paragraph.Append(new KeepLines());
            if (style.Paragraph.Frame is { } frame) paragraph.Append(DocxFrame(frame));
            paragraph.Append(new WidowControl { Val = style.Paragraph.WidowControl });   // said either way: Word's and the spec's defaults differ
            if (DocxStyleNumbering(style) is { } numbered) paragraph.Append(numbered);   // a numbered heading's style: its list
            foreach (var part in DocxBox(style.Paragraph.Box)) paragraph.Append(part);
            if (DocxTabs(style.Paragraph.Tabs) is { } tabs) paragraph.Append(tabs);
            var spacing = new SpacingBetweenLines();
            var sp = style.Paragraph;
            // Said as none where Normal, which the style is based on, has some, or Word would supply Normal's.
            var under = normal ? null : document.Styles.Get(StyleSheet.NormalStyle).Paragraph;
            if (sp.SpaceBefore > 0 || under?.SpaceBefore > 0) spacing.Before = Twips(sp.SpaceBefore);
            if (sp.SpaceAfter > 0 || under?.SpaceAfter > 0) spacing.After = Twips(sp.SpaceAfter);
            if (sp.LineRule != LineSpacingRule.Multiple && sp.LinePoints > 0)
            {
                spacing.Line = ((int)Math.Round(sp.LinePoints * 20)).ToString(CultureInfo.InvariantCulture);
                spacing.LineRule = sp.LineRule == LineSpacingRule.Exactly ? LineSpacingRuleValues.Exact : LineSpacingRuleValues.AtLeast;
            }
            else if (Math.Abs(sp.LineSpacing - 1) > 0.001)
            {
                spacing.Line = ((int)Math.Round(sp.LineSpacing * 240)).ToString(CultureInfo.InvariantCulture);
                spacing.LineRule = LineSpacingRuleValues.Auto;
            }
            if (spacing.HasAttributes) paragraph.Append(spacing);
            if (sp.IndentLeft > 0 || sp.IndentRight > 0 || Math.Abs(sp.FirstLineIndent) > 0.01)
            {
                var indent = new Indentation { Left = Twips(sp.IndentLeft), Right = Twips(sp.IndentRight) };
                if (sp.FirstLineIndent > 0) indent.FirstLine = Twips(sp.FirstLineIndent);
                else if (sp.FirstLineIndent < 0) indent.Hanging = Twips(-sp.FirstLineIndent);
                paragraph.Append(indent);
            }
            if (style.Paragraph.Alignment != ParagraphAlignment.Left)
                paragraph.Append(new Justification
                {
                    Val = style.Paragraph.Alignment switch
                    {
                        ParagraphAlignment.Center => JustificationValues.Center,
                        ParagraphAlignment.Right => JustificationValues.Right,
                        _ => JustificationValues.Both,
                    },
                });
            // Word's outline level is one less than ours; the Title has none, so no table of contents lists it.
            if (style.IsHeading && style.Name != "Title") paragraph.Append(new OutlineLevel { Val = style.OutlineLevel - 1 });

            var c = style.Character;
            // In CT_RPr's order: fonts, b, i, caps, smallCaps, strike, color, sz, u, vertAlign.
            var run = new StyleRunProperties(new RunFonts { Ascii = c.FontFamily, HighAnsi = c.FontFamily });
            if (c.Bold) run.Append(new Bold());
            if (c.Italic) run.Append(new Italic());
            if (c.AllCaps) run.Append(new Caps());
            if (c.SmallCaps) run.Append(new SmallCaps());
            if (c.Strikethrough) run.Append(new Strike());
            if (c.Foreground.Length > 0) run.Append(new Color { Val = c.Foreground.TrimStart('#') });
            run.Append(new FontSize { Val = ((int)Math.Round(c.FontSize * 2)).ToString(CultureInfo.InvariantCulture) });
            if (c.Underline) run.Append(DocxUnderline(c));
            if (c.Position != VerticalPosition.Normal)
                run.Append(new VerticalTextAlignment { Val = c.Position == VerticalPosition.Superscript ? VerticalPositionValues.Superscript : VerticalPositionValues.Subscript });

            var definition = new Style(new StyleName { Val = WordStyleName(style.Name) })
            {
                Type = StyleValues.Paragraph,
                StyleId = DocxStyleId(style.Name),
                Default = normal ? true : null,
            };
            if (!normal) definition.Append(new BasedOn { Val = DocxStyleId(StyleSheet.NormalStyle) });
            if (style.NextStyle != null) definition.Append(new NextParagraphStyle { Val = DocxStyleId(style.NextStyle) });
            definition.Append(new PrimaryStyle());
            if (paragraph.HasChildren) definition.Append(paragraph);
            definition.Append(run);
            styles.Append(definition);
        }

        // The table of contents: its heading (body level, so it is not listed
        // itself) and a style per level, indented, with a dotted tab to the
        // page number at the right margin.
        var heading1 = document.Styles.Get("Heading 1");
        styles.Append(new Style(
            new StyleName { Val = "TOC Heading" },
            new BasedOn { Val = DocxStyleId(heading1.Name) },
            new NextParagraphStyle { Val = DocxStyleId(StyleSheet.NormalStyle) },
            new UIPriority { Val = 39 },
            new UnhideWhenUsed(),
            new PrimaryStyle(),
            new StyleParagraphProperties(new OutlineLevel { Val = 9 }))
        { Type = StyleValues.Paragraph, StyleId = "TOCHeading" });

        for (var level = 1; level <= DocumentOutline.DeepestLevel; level++)
        {
            styles.Append(new Style(
                new StyleName { Val = $"toc {level}" },
                new BasedOn { Val = DocxStyleId(StyleSheet.NormalStyle) },
                new NextParagraphStyle { Val = DocxStyleId(StyleSheet.NormalStyle) },
                new UIPriority { Val = 39 },
                new UnhideWhenUsed(),
                new StyleParagraphProperties(
                    new Tabs(new TabStop { Val = TabStopValues.Right, Leader = TabStopLeaderCharValues.Dot, Position = (int)Math.Round(contentWidth * 20) }),
                    new SpacingBetweenLines { After = "100" },
                    new Indentation { Left = ((level - 1) * 240).ToString(CultureInfo.InvariantCulture) }))
            { Type = StyleValues.Paragraph, StyleId = $"TOC{level}" });
        }

        AddDocxIndexStyles(styles);
        AddDocxBibliographyStyle(styles);

        // The list styles, as Word's numbering styles.
        foreach (var numberingStyle in _docxLists?.NumberingStyles ?? new List<Style>()) styles.Append(numberingStyle.CloneNode(true));

        // Links: Word's own Hyperlink character style, its colour and underline.
        styles.Append(new Style(
            new StyleName { Val = "Hyperlink" },
            new UIPriority { Val = 99 },
            new UnhideWhenUsed(),
            new StyleRunProperties(
                new Color { Val = DocumentEditor.LinkColour.TrimStart('#'), ThemeColor = ThemeColorValues.Hyperlink },
                new Underline { Val = UnderlineValues.Single }))
        { Type = StyleValues.Character, StyleId = DocxHyperlinkStyle });

        // The table styles the document's tables use (Phase 61.2), Word's definitions written again from #Writer's.
        var used = document.Paragraphs.SelectMany(p => p.Format.TableLevels()).Select(l => l.Table.StyleName).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var name in used)
            if (TableStyles.Find(name, document.TableStyles) is { } definition)
                styles.Append(new Style(DocxTableStyle(definition).ToString(System.Xml.Linq.SaveOptions.DisableFormatting)));

        main.AddNewPart<StyleDefinitionsPart>().Styles = styles;
    }

    /// <summary>
    /// A table style as Word's w:style of type table: its name as Word's XML
    /// has it (no dash before the accent, so Word knows its own), its rules,
    /// its band sizes, and each part's emphasis, rules and fill.
    /// </summary>
    /// <summary>A table style's id, as Word's own: "GridTable4-Accent1", "GridTableLight" for Table Grid Light.</summary>
    internal static string DocxTableStyleId(string name) => TableStyles.IdOf(name == "Table Grid Light" ? "Grid Table Light" : name);

    internal static System.Xml.Linq.XElement DocxTableStyle(TableStyleDefinition style)
    {
        System.Xml.Linq.XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        System.Xml.Linq.XElement? Edges(string element, StyleEdges? edges)
        {
            if (edges == null) return null;
            var result = new System.Xml.Linq.XElement(w + element);
            foreach (var (name, border) in new[] { ("top", edges.Top), ("left", edges.Left), ("bottom", edges.Bottom), ("right", edges.Right), ("insideH", edges.InsideH), ("insideV", edges.InsideV) })
            {
                if (border == null) continue;
                result.Add(border.Shown
                    ? new System.Xml.Linq.XElement(w + name,
                        new System.Xml.Linq.XAttribute(w + "val", border.Kind switch { BorderStyle.Double => "double", BorderStyle.Dotted => "dotted", BorderStyle.Dashed => "dashed", _ => "single" }),
                        new System.Xml.Linq.XAttribute(w + "sz", ((int)Math.Round(border.Width * 8)).ToString(CultureInfo.InvariantCulture)),
                        new System.Xml.Linq.XAttribute(w + "space", "0"),
                        new System.Xml.Linq.XAttribute(w + "color", border.Colour.TrimStart('#')))
                    : new System.Xml.Linq.XElement(w + name, new System.Xml.Linq.XAttribute(w + "val", "nil")));
            }
            return result;
        }
        System.Xml.Linq.XElement? RunLook(StylePartLook part)
        {
            var rPr = new System.Xml.Linq.XElement(w + "rPr");
            if (part.Bold is { } b) { rPr.Add(new System.Xml.Linq.XElement(w + "b", b ? null : new System.Xml.Linq.XAttribute(w + "val", "0"))); rPr.Add(new System.Xml.Linq.XElement(w + "bCs", b ? null : new System.Xml.Linq.XAttribute(w + "val", "0"))); }
            if (part.Italic is { } i) { rPr.Add(new System.Xml.Linq.XElement(w + "i", i ? null : new System.Xml.Linq.XAttribute(w + "val", "0"))); rPr.Add(new System.Xml.Linq.XElement(w + "iCs", i ? null : new System.Xml.Linq.XAttribute(w + "val", "0"))); }
            if (part.Caps is { } c) rPr.Add(new System.Xml.Linq.XElement(w + "caps", c ? null : new System.Xml.Linq.XAttribute(w + "val", "0")));
            if (part.Colour is { } colour) rPr.Add(new System.Xml.Linq.XElement(w + "color", new System.Xml.Linq.XAttribute(w + "val", colour.TrimStart('#'))));
            return rPr.HasElements ? rPr : null;
        }
        System.Xml.Linq.XElement? CellLook(StylePartLook part)
        {
            var tcPr = new System.Xml.Linq.XElement(w + "tcPr");
            if (Edges("tcBorders", part.Borders) is { } borders) tcPr.Add(borders);
            if (part.Fill is { } fill)
                tcPr.Add(new System.Xml.Linq.XElement(w + "shd", new System.Xml.Linq.XAttribute(w + "val", "clear"), new System.Xml.Linq.XAttribute(w + "color", "auto"),
                                                     new System.Xml.Linq.XAttribute(w + "fill", fill.TrimStart('#'))));
            return tcPr.HasElements ? tcPr : null;
        }
        string Kind(TablePart part) => part switch
        {
            TablePart.FirstRow => "firstRow", TablePart.LastRow => "lastRow", TablePart.FirstCol => "firstCol", TablePart.LastCol => "lastCol",
            TablePart.Band1Vert => "band1Vert", TablePart.Band2Vert => "band2Vert", TablePart.Band1Horz => "band1Horz", TablePart.Band2Horz => "band2Horz",
            TablePart.NeCell => "neCell", TablePart.NwCell => "nwCell", TablePart.SeCell => "seCell", TablePart.SwCell => "swCell", _ => "wholeTable",
        };

        var xmlName = style.Name == "Table Grid Light" ? "Grid Table Light" : style.Name.Replace(" - ", " ");
        var element = new System.Xml.Linq.XElement(w + "style",
            new System.Xml.Linq.XAttribute(System.Xml.Linq.XNamespace.Xmlns + "w", w.NamespaceName),
            new System.Xml.Linq.XAttribute(w + "type", "table"),
            new System.Xml.Linq.XAttribute(w + "styleId", DocxTableStyleId(style.Name)),
            new System.Xml.Linq.XElement(w + "name", new System.Xml.Linq.XAttribute(w + "val", xmlName)),
            new System.Xml.Linq.XElement(w + "pPr", new System.Xml.Linq.XElement(w + "spacing", new System.Xml.Linq.XAttribute(w + "after", "0"),
                new System.Xml.Linq.XAttribute(w + "line", "240"), new System.Xml.Linq.XAttribute(w + "lineRule", "auto"))));
        var tblPr = new System.Xml.Linq.XElement(w + "tblPr");
        if (style.Parts.Keys.Any(k => k is TablePart.Band1Horz or TablePart.Band2Horz)) tblPr.Add(new System.Xml.Linq.XElement(w + "tblStyleRowBandSize", new System.Xml.Linq.XAttribute(w + "val", style.RowBand)));
        if (style.Parts.Keys.Any(k => k is TablePart.Band1Vert or TablePart.Band2Vert)) tblPr.Add(new System.Xml.Linq.XElement(w + "tblStyleColBandSize", new System.Xml.Linq.XAttribute(w + "val", style.ColumnBand)));
        if (Edges("tblBorders", style.Borders) is { HasElements: true } tableBorders) tblPr.Add(tableBorders);
        // CT_Style's order: pPr, rPr, tblPr, trPr, tcPr, then the parts.
        style.Parts.TryGetValue(TablePart.WholeTable, out var whole);
        if (whole != null && RunLook(whole) is { } wholeRun) element.Add(wholeRun);
        element.Add(tblPr);
        if (whole != null && CellLook(whole) is { } wholeCell) element.Add(wholeCell);
        foreach (var (part, look) in style.Parts.OrderBy(p => p.Key))
        {
            if (part == TablePart.WholeTable) continue;
            var pr = new System.Xml.Linq.XElement(w + "tblStylePr", new System.Xml.Linq.XAttribute(w + "type", Kind(part)));
            if (RunLook(look) is { } rPr) pr.Add(rPr);
            if (CellLook(look) is { } tcPr) { pr.Add(new System.Xml.Linq.XElement(w + "tblPr")); pr.Add(tcPr); }
            element.Add(pr);
        }
        return element;
    }

    /// <summary>
    /// A table of contents as Word writes one: in a content control, a heading,
    /// then the TOC field whose result is an entry a paragraph — the heading's
    /// text linked to its bookmark, a tab, and a page reference.
    /// </summary>
    private static SdtBlock BuildDocxContents(TextDocument document, TocContent toc, IReadOnlyDictionary<int, string>? pages,
                                              IReadOnlyDictionary<int, string> bookmarks)
    {
        Run Plain(string text) => new(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        Run Char(FieldCharValues kind) => new(new FieldChar { FieldCharType = kind });
        Run Code(string code) => new(new FieldCode(code) { Space = SpaceProcessingModeValues.Preserve });
        ParagraphProperties Style(string id) => new(new ParagraphStyleId { Val = id });

        var content = new SdtContentBlock();
        content.Append(new Paragraph(Style("TOCHeading"), Plain(toc.Title)));

        var entries = DocumentOutline.ContentsOf(document, toc);
        // A table of figures is Word's too: a TOC field of one caption label's.
        var instruction = toc.Caption is { } label ? $" TOC \\h \\z \\c \"{Captions.FieldLabel(label)}\" " : $" TOC \\o \"1-{toc.Levels}\" \\h \\z \\u ";
        if (entries.Count == 0)
        {
            content.Append(new Paragraph(Char(FieldCharValues.Begin), Code(instruction), Char(FieldCharValues.Separate),
                                         Plain("No table of contents entries found."), Char(FieldCharValues.End)));
        }
        else
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var bookmark = bookmarks.TryGetValue(entry.Paragraph, out var b) ? b : "";
                var page = pages != null && pages.TryGetValue(entry.Paragraph, out var p) ? p : "";
                var paragraph = new Paragraph(Style($"TOC{entry.Level}"));
                if (i == 0) paragraph.Append(Char(FieldCharValues.Begin), Code(instruction), Char(FieldCharValues.Separate));
                paragraph.Append(new Hyperlink(
                    Plain(entry.Shown), new Run(new TabChar()),
                    Char(FieldCharValues.Begin), Code($" PAGEREF {bookmark} \\h "), Char(FieldCharValues.Separate),
                    Plain(page), Char(FieldCharValues.End))
                { Anchor = bookmark, History = true });
                if (i == entries.Count - 1) paragraph.Append(Char(FieldCharValues.End));
                content.Append(paragraph);
            }
        }

        return new SdtBlock(
            new SdtProperties(new SdtContentDocPartObject(new DocPartGallery { Val = "Table of Contents" }, new DocPartUnique())),
            content);
    }

    /// <summary>Wraps a heading paragraph's content in its bookmark.</summary>
    private static void BookmarkDocxParagraph(Paragraph paragraph, string name, int id)
    {
        // After the paragraph's properties and any page or column break before its
        // text: Word drops a bookmark that starts before such a break, and a
        // table of contents' page reference to it then reads "Error! Bookmark not defined."

        var start = new BookmarkStart { Name = name, Id = id.ToString(CultureInfo.InvariantCulture) };
        var text = paragraph.ChildElements.FirstOrDefault(c => c is not ParagraphProperties &&
            !(c is Run run && run.ChildElements.All(e => e is RunProperties or Break)));
        if (text != null) text.InsertBeforeSelf(start);
        else paragraph.Append(start);
        paragraph.Append(new BookmarkEnd { Id = id.ToString(CultureInfo.InvariantCulture) });
    }

    // ========================================
    // RTF
    // ========================================

    /// <summary>
    /// The style sheet: each paragraph style numbered (Normal is 0), with its
    /// spacing, outline level and character format, under Word's names, so
    /// headings are headings to Word and come back as themselves.
    /// </summary>
    private static Dictionary<string, int> AppendRtfStyleSheet(StringBuilder sb, TextDocument document, List<string> fonts, List<string> colors)
    {
        var numbers = new Dictionary<string, int>();
        var next = 1;
        foreach (var style in document.Styles.Styles)
            numbers[style.Name] = style.Name == StyleSheet.NormalStyle ? 0 : next++;

        sb.Append(@"{\stylesheet");
        foreach (var style in document.Styles.Styles)
        {
            var n = numbers[style.Name];
            var p = style.Paragraph;
            var c = style.Character;
            sb.Append('{').Append(n > 0 ? $@"\s{n}" : "").Append(p.Alignment switch
            {
                ParagraphAlignment.Center => @"\qc",
                ParagraphAlignment.Right => @"\qr",
                ParagraphAlignment.Justify => @"\qj",
                _ => @"\ql",
            });
            if (p.SpaceBefore > 0) sb.Append($@"\sb{Twip(p.SpaceBefore)}");
            if (p.SpaceAfter > 0) sb.Append($@"\sa{Twip(p.SpaceAfter)}");
            if (style.IsHeading && style.Name != "Title") sb.Append($@"\outlinelevel{style.OutlineLevel - 1}");
            if (p.KeepWithNext) sb.Append(@"\keepn");
            if (p.KeepTogether) sb.Append(@"\keep");
            if (p.Frame is { } frame) RtfFrame(sb, frame);
            sb.Append(p.WidowControl ? @"\widctlpar" : @"\nowidctlpar");
            sb.Append(RtfBox(p.Box, colors));
            sb.Append(RtfStyleNumbering(style));   // a numbered heading's style: its list
            if (n > 0) sb.Append(@"\sbasedon0");
            if (style.NextStyle != null && numbers.TryGetValue(style.NextStyle, out var following)) sb.Append($@"\snext{following}");
            sb.Append($@"\f{Math.Max(0, fonts.IndexOf(c.FontFamily))}\fs{(int)Math.Round(c.FontSize * 2)}");
            if (c.Bold) sb.Append(@"\b");
            if (c.Italic) sb.Append(@"\i");
            sb.Append(' ').Append(EscapeRtf(WordStyleName(style.Name))).Append(";}");
        }
        sb.AppendLine("}");
        return numbers;
    }

    /// <summary>
    /// A table of contents in RTF: its heading, marked {\*\swtoctitle} so
    /// #Writer reads it back as the title rather than as a paragraph, then the
    /// TOC field with an entry a paragraph as its result.
    /// </summary>
    private static void AppendRtfContents(StringBuilder sb, TextDocument document, TocContent toc, IReadOnlyDictionary<int, string>? pages,
                                          CharacterFormat format, List<string> fonts, List<string> colors, double contentWidth)
    {
        var font = $@"\f{Math.Max(0, fonts.IndexOf(format.FontFamily))}\fs{(int)Math.Round(format.FontSize * 2)}\cf{colors.IndexOf(InkOf(format)) + 1}";
        sb.Append(@"\pard\ql\sa120{\*\swtoctitle}\plain").Append(font).Append(@"\b ").Append(EscapeRtf(toc.Title)).AppendLine(@"\par");

        if (toc.Caption is { } label)
            sb.Append(@"{\field{\*\fldinst {TOC \\h \\z \\c """).Append(EscapeRtf(Captions.FieldLabel(label))).Append(@""" }}{\fldrslt ");
        else
            sb.Append(@"{\field{\*\fldinst {TOC \\o ""1-").Append(toc.Levels).Append(@""" \\h \\z \\u }}{\fldrslt ");
        var entries = DocumentOutline.ContentsOf(document, toc);
        var tab = $@"\tqr\tldot\tx{Twip(contentWidth)}";
        if (entries.Count == 0)
            sb.Append(@"\pard\ql\plain").Append(font).Append(" No table of contents entries found.\\par");
        foreach (var entry in entries)
        {
            var page = pages != null && pages.TryGetValue(entry.Paragraph, out var p) ? p : "";
            sb.Append(@"\pard\ql").Append(tab).Append($@"\li{(entry.Level - 1) * 240}\sa100\plain").Append(font).Append(' ')
              .Append(EscapeRtf(entry.Shown)).Append(@"\tab ").Append(EscapeRtf(page)).AppendLine(@"\par");
        }
        sb.AppendLine("}}");
    }
}
