using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;

using TabStop = DocumentFormat.OpenXml.Wordprocessing.TabStop;
using Captions = SharpWriter.Model.Captions;

namespace SharpWriter;

/// <summary>
/// Document export. Every exporter walks the run tree, so bold, italic,
/// underline, fonts, sizes, colours and paragraph formatting survive the trip
/// out — they were all flattened to Times New Roman 12pt before the document
/// model existed.
/// </summary>
public static partial class ExportHelper
{
    /// <summary>Black, used when a run says "follow the theme" (empty colour).</summary>
    private const string DefaultInk = "#000000";

    internal static string InkOf(CharacterFormat f) =>
        string.IsNullOrEmpty(f.Foreground) ? DefaultInk : f.Foreground;

    /// <summary>A paragraph's tab stops as Word's w:tabs, or null for none.</summary>
    private static Tabs? DocxTabs(TabStops? stops)
    {
        if (stops is not { Count: > 0 }) return null;
        var tabs = new Tabs();
        foreach (var stop in stops)
            tabs.Append(new TabStop
            {
                Val = stop.Alignment switch
                {
                    TabAlignment.Center => TabStopValues.Center,
                    TabAlignment.Right => TabStopValues.Right,
                    TabAlignment.Decimal => TabStopValues.Decimal,
                    _ => TabStopValues.Left,
                },
                Leader = stop.Leader switch
                {
                    TabLeader.Dots => TabStopLeaderCharValues.Dot,
                    TabLeader.Dashes => TabStopLeaderCharValues.Hyphen,
                    TabLeader.Line => TabStopLeaderCharValues.Underscore,
                    _ => TabStopLeaderCharValues.None,
                },
                Position = (int)Math.Round(stop.Position * 20),
            });
        return tabs;
    }

    /// <summary>A paragraph's tab stops in RTF: each stop's alignment and leader, then its place.</summary>
    private static string RtfTabs(TabStops? stops)
    {
        if (stops is not { Count: > 0 }) return "";
        var sb = new StringBuilder();
        foreach (var stop in stops)
        {
            sb.Append(stop.Alignment switch { TabAlignment.Center => @"\tqc", TabAlignment.Right => @"\tqr", TabAlignment.Decimal => @"\tqdec", _ => "" });
            sb.Append(stop.Leader switch { TabLeader.Dots => @"\tldot", TabLeader.Dashes => @"\tlhyph", TabLeader.Line => @"\tlul", _ => "" });
            sb.Append(@"\tx").Append((int)Math.Round(stop.Position * 20));
        }
        return sb.ToString();
    }

    /// <summary>The document's properties, while a DOCX or RTF is written: what its CREATEDATE and SAVEDATE fields show (Phase 52).</summary>
    private static DocumentProperties? _dateProperties;

    /// <summary>
    /// Word updates a date field when it opens the file, and the date takes the
    /// lettering of the result it replaces only with this switch (Word, Phase 52).
    /// </summary>
    private const string MergeFormat = @" \* MERGEFORMAT ";

    /// <summary>Each caption label's count so far, while a DOCX or RTF is written in the document's order.</summary>
    private static Dictionary<string, int>? _sequenceCounts;

    /// <summary>The number the next caption of its label shows: as the editor numbers them, counting through the document.</summary>
    private static string NextSequence(SequenceContent sequence)
    {
        var counts = _sequenceCounts ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var key = Captions.FieldLabel(sequence.Label);
        counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
        return PageNumbering.Format(counts[key], sequence.Format);
    }

    /// <summary>A run's underline as Word writes it: its style, and its colour when it has one of its own.</summary>
    private static Underline DocxUnderline(CharacterFormat f)
    {
        var underline = new Underline { Val = DocxUnderlineStyle(f.UnderlineStyle) };
        // Only when it has one: an empty colour is not one Word reads.
        if (f.UnderlineColour.Length > 0) underline.Color = f.UnderlineColour.TrimStart('#');
        return underline;
    }

    private static UnderlineValues DocxUnderlineStyle(UnderlineStyle style) =>
        style switch
        {
            UnderlineStyle.Double => UnderlineValues.Double,
            UnderlineStyle.Thick => UnderlineValues.Thick,
            UnderlineStyle.Dotted => UnderlineValues.Dotted,
            UnderlineStyle.Dashed => UnderlineValues.Dash,
            UnderlineStyle.Wavy => UnderlineValues.Wave,
            UnderlineStyle.Words => UnderlineValues.Words,
            _ => UnderlineValues.Single,
        };

    /// <summary>A run's underline in RTF: its control word, and its colour's, when it has one of its own.</summary>
    private static string RtfUnderline(CharacterFormat f, Func<string, int> colourIndex) =>
        f.UnderlineStyle switch
        {
            UnderlineStyle.Double => @"\uldb",
            UnderlineStyle.Thick => @"\ulth",
            UnderlineStyle.Dotted => @"\uld",
            UnderlineStyle.Dashed => @"\uldash",
            UnderlineStyle.Wavy => @"\ulwave",
            UnderlineStyle.Words => @"\ulw",
            _ => @"\ul",
        } + (f.UnderlineColour.Length > 0 ? @"\ulc" + colourIndex(f.UnderlineColour) : "");

    /// <summary>A run's position and capitals in RTF.</summary>
    private static string RtfLettering(CharacterFormat f) =>
        (f.Position == VerticalPosition.Superscript ? @"\super" : f.Position == VerticalPosition.Subscript ? @"\sub" : "") +
        (f.SmallCaps ? @"\scaps" : "") + (f.AllCaps ? @"\caps" : "") + (f.Hidden ? @"\v" : "");

    /// <summary>
    /// One equation run as a picture of itself, for where a format takes only
    /// pictures (RTF; DOCX when Word's equations have no counterpart): at its
    /// size and colour, four times over for print, its LaTeX the alt text. As
    /// its LaTeX between dollars if it will not typeset. Any other run is
    /// returned as it is.
    /// </summary>
    internal static Model.Run EquationAsPicture(Model.Run run)
    {
        if (run.Equation is not { } equation) return run;
        var png = EquationRenderer.ToPng(equation, run.Format.FontSize, EquationRenderer.ColourOf(InkOf(run.Format)));
        if (png is not { } typeset)
            return new Model.Run((equation.Display ? "$$" : "$") + equation.Latex + (equation.Display ? "$$" : "$"), run.Format);

        return Model.Run.ForImage(new ImageContent
        {
            Data = Convert.ToBase64String(typeset.Png),
            Format = "png",
            PixelWidth = typeset.PixelWidth,
            PixelHeight = typeset.PixelHeight,
            Width = typeset.Box.Width,
            Height = typeset.Box.Height,
            AltText = equation.Latex,
        }, run.Format);
    }

    // ========================================
    // PDF
    // ========================================

    /// <summary>The document as PDF: the editor's own pages (see <see cref="PdfExporter"/>).</summary>
    public static void ExportToPdf(TextDocument document, string outputPath, string documentName = "Document") =>
        PdfExporter.Export(document, outputPath, documentName);

    // ========================================
    // DOCX
    // ========================================

    /// <summary>
    /// The document as DOCX, section by section. Each section but the last
    /// ends in a paragraph carrying its section properties (w:pPr/w:sectPr);
    /// the last section's are the body's own, its last child — Word's layout.
    /// </summary>
    /// <param name="headingPages">
    /// Each heading's page number as the editor laid it out, for a table of
    /// contents' entries; Word updates them on opening in any case.
    /// </param>
    /// <param name="indexPages">Each index mark's page as laid out, by its offset, for an index's entries.</param>
    public static void ExportToDocx(TextDocument document, string outputPath, string documentName = "Document",
                                    IReadOnlyDictionary<int, string>? headingPages = null, IReadOnlyDictionary<int, string>? indexPages = null)
    {
        _indexPages = indexPages;
        using var doc = WordprocessingDocument.Create(outputPath, WordprocessingDocumentType.Document);

        var mainPart = doc.AddMainDocumentPart();
        mainPart.Document = new DocumentFormat.OpenXml.Wordprocessing.Document();
        var body = new Body();
        mainPart.Document.Append(body);

        // Picture parts are added to this document while it is being built,
        // and footnotes and endnotes to their own parts.
        _docxImageSink = mainPart;
        _docxLinkPart = mainPart;
        _docxNotes = new DocxNotes(mainPart);
        _docxStyles = document.Styles;
        _redundantBreaks = Sections.RedundantBreaks(document.Paragraphs);
        _docxMergeFields = document.MailMerge;
        _docxReview = Revisions.HasChanges(document) || document.Comments.Count > 0 ? new DocxReview(document) : null;
        try
        {
            // The paragraph styles, so headings are Word's headings; and for a
            // table of contents, bookmarks on the headings it links to.
            // The lists first: the numbered headings' styles name their numbering.
            _docxLists = PlanDocxLists(document);
            AddDocxStyles(mainPart, document, document.Sections()[0].Setup.ContentWidth);
            var bookmarks = HeadingBookmarks(document);
            _docxPlaces = PlaceBookmarks(document, bookmarks);
            _crossRefWords = CrossRefWords(document, headingPages);
            _sequenceCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            _dateProperties = document.Properties;
            BeginCitations(document);
            AddDocxSources(mainPart, document);
            var statBlocks = StatBlocksIn(document);
            AddDocxSettings(mainPart, HasContents(document), document.Adventure, statBlocks, document.TrackChanges, document.Sections().Any(s => s.Format.OddEven), document.Hyphenation);
            AddDocxComments(mainPart, document);
            AddDocxProperties(doc, document.Properties);
            var bookmarkId = 0;

            // Word needs real numbering definitions for these to behave as lists
            // rather than paragraphs that happen to start with a bullet character.
            AddDocxNumbering(mainPart, _docxLists);

            var regions = document.Tables();
            var sections = document.Sections();

            foreach (var section in sections)
            {
                DocumentFormat.OpenXml.Wordprocessing.Paragraph? last = null;
                SectionProperties? continued = null;   // the section after an index set in columns
                var index = section.FirstParagraph;
                while (index <= section.LastParagraph)
                {
                    var region = TableRegions.At(regions, index);
                    if (region != null)
                    {
                        body.Append(BuildDocxTable(document, region, section.Setup.ContentWidth));
                        last = null;
                        index = region.LastParagraph + 1;
                        continue;
                    }

                    // An index is Word's INDEX field; its columns, as Word sets them, two
                    // continuous section breaks inside it, the section around it carrying on after.
                    if (document.Paragraphs[index].Runs.FirstOrDefault(r => r.IsIndex)?.Index is { } indexContent)
                    {
                        var parts = BuildDocxIndex(document, indexContent, section.Setup.ContentWidth);
                        if (indexContent.Columns > 1)
                        {
                            var before = continued?.CloneNode(true) as SectionProperties ?? BuildDocxSection(mainPart, document, section, documentName);
                            continued ??= ContinuedSection(before);
                            (parts[0].ParagraphProperties ?? parts[0].PrependChild(new ParagraphProperties())).Append(before);
                            var columns = new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new ParagraphProperties(ColumnsSection(continued, indexContent.Columns)));
                            parts.Insert(parts.Count - 1, columns);
                        }
                        foreach (var part in parts) body.Append(part);
                        last = parts[^1];
                        index++;
                        continue;
                    }

                    // A bibliography (Phase 58): Word's BIBLIOGRAPHY field, an entry a paragraph.
                    if (document.Paragraphs[index].Runs.Any(r => r.IsBibliography))
                    {
                        var parts = BuildDocxBibliography(document);
                        foreach (var part in parts) body.Append(part);
                        last = parts[^1];
                        index++;
                        continue;
                    }

                    // A table of contents is Word's own, in its content control; a
                    // stat block is its lines, in a content control naming the
                    // document variable that holds the whole creature.
                    var objectRun = document.Paragraphs[index].Runs.FirstOrDefault(r => r.IsToc || r.IsStatBlock);
                    if (objectRun != null)
                    {
                        body.Append(objectRun.Toc is { } toc
                            ? BuildDocxContents(document, toc, headingPages, bookmarks)
                            : BuildDocxStatBlock(objectRun.StatBlock!, statBlocks.IndexOf(objectRun.StatBlock!) + 1, objectRun.Format));
                        last = null;
                        // A section that ends on it needs a paragraph for its properties.
                        if (index == section.LastParagraph && section.Index < sections.Count - 1)
                        {
                            last = new DocumentFormat.OpenXml.Wordprocessing.Paragraph();
                            body.Append(last);
                        }
                        index++;
                        continue;
                    }

                    // A drop cap (Phase 48): the letter in its frame paragraph first, as Word has it, then the paragraph without it.
                    if (HasDropCap(document.Paragraphs[index])) body.Append(BuildDocxDropCap(document.Paragraphs[index]));
                    last = BuildDocxParagraph(document.Paragraphs[index]);
                    if (HasDropCap(document.Paragraphs[index])) DropFirstLetter(last);
                    if (bookmarks.TryGetValue(index, out var bookmark)) BookmarkDocxParagraph(last, bookmark, bookmarkId++);
                    body.Append(last);
                    index++;
                }

                // After an index in columns, the section carries on from it: continuous, its headers the same.
                var properties = continued ?? BuildDocxSection(mainPart, document, section, documentName);
                if (section.Index == sections.Count - 1)
                {
                    body.Append(properties);
                }
                else if (last != null)
                {
                    // A section never ends inside a table, so its last element
                    // is a paragraph; w:sectPr closes that paragraph's w:pPr.
                    var paragraphProperties = last.ParagraphProperties ?? last.PrependChild(new ParagraphProperties());
                    paragraphProperties.Append(properties);
                }
            }

            DocxCloseComments(body);
        }
        finally
        {
            _docxImageSink = null;
            _docxLinkPart = null;
            _docxPlaces = null;
            _crossRefWords = null;
            _sequenceCounts = null;
            _dateProperties = null;
            _indexPages = null;
            _docxLists = null;
            _docxNotes = null;
            _docxStyles = null;
            _docxMergeFields = null;
            _docxReview = null;
        }
    }

    /// <summary>
    /// The notes a DOCX is gathering: footnotes.xml and endnotes.xml, each made
    /// when its first note comes, with the separator entries Word expects (ids
    /// -1 and 0); a note's own id counts from 1.
    /// </summary>
    private sealed class DocxNotes
    {
        private readonly MainDocumentPart _main;
        private Footnotes? _footnotes;
        private Endnotes? _endnotes;

        public DocxNotes(MainDocumentPart main) => _main = main;

        /// <summary>Adds a note's text to its part, returning the id its reference names.</summary>
        public int Add(NoteContent note, double size)
        {
            // A note is written in the middle of a body paragraph: the body's open
            // comments are not the note's. Changes in a note are not carried.
            var review = _docxReview;
            _docxReview = null;
            try { return AddNote(note, size); }
            finally { _docxReview = review; }
        }

        private int AddNote(NoteContent note, double size)
        {
            // The part first: a link in the note is a relationship of the part it is in.
            OpenXmlPart part = note.Kind == NoteKind.Footnote ? FootnotesPart() : EndnotesPart();
            var outer = _docxLinkPart;
            _docxLinkPart = part;
            try { return AddNote(note, size, part); }
            finally { _docxLinkPart = outer; }
        }

        private FootnotesPart FootnotesPart()
        {
            if (_footnotes == null)
            {
                _footnotes = new Footnotes(
                    new Footnote(new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new SeparatorMark()))) { Type = FootnoteEndnoteValues.Separator, Id = -1 },
                    new Footnote(new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new ContinuationSeparatorMark()))) { Type = FootnoteEndnoteValues.ContinuationSeparator, Id = 0 });
                _main.AddNewPart<FootnotesPart>().Footnotes = _footnotes;
            }
            return _main.FootnotesPart!;
        }

        private EndnotesPart EndnotesPart()
        {
            if (_endnotes == null)
            {
                _endnotes = new Endnotes(
                    new Endnote(new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new SeparatorMark()))) { Type = FootnoteEndnoteValues.Separator, Id = -1 },
                    new Endnote(new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new ContinuationSeparatorMark()))) { Type = FootnoteEndnoteValues.ContinuationSeparator, Id = 0 });
                _main.AddNewPart<EndnotesPart>().Endnotes = _endnotes;
            }
            return _main.EndnotesPart!;
        }

        private int AddNote(NoteContent note, double size, OpenXmlPart part)
        {
            var paragraphs = new List<DocumentFormat.OpenXml.Wordprocessing.Paragraph>();
            for (var k = 0; k < note.Paragraphs.Count; k++)
            {
                var p = BuildDocxParagraph(note.Paragraphs[k]);
                if (k == 0)
                {
                    // The note's own number, raised, then a space: what Word puts there.
                    var mark = new DocumentFormat.OpenXml.Wordprocessing.Run(
                        new RunProperties(Size(size), new VerticalTextAlignment { Val = VerticalPositionValues.Superscript }),
                        note.Kind == NoteKind.Footnote ? new FootnoteReferenceMark() : new EndnoteReferenceMark());
                    var space = new DocumentFormat.OpenXml.Wordprocessing.Run(new Text(" ") { Space = SpaceProcessingModeValues.Preserve });
                    if (p.ParagraphProperties is { } properties) { properties.InsertAfterSelf(space); properties.InsertAfterSelf(mark); }
                    else { p.PrependChild(space); p.PrependChild(mark); }
                }
                paragraphs.Add(p);
            }

            if (note.Kind == NoteKind.Footnote)
            {
                var id = _footnotes!.Elements<Footnote>().Count() - 1;
                _footnotes.Append(new Footnote(paragraphs) { Id = id });
                return id;
            }

            var endId = _endnotes!.Elements<Endnote>().Count() - 1;
            _endnotes.Append(new Endnote(paragraphs) { Id = endId });
            return endId;
        }

        private static FontSize Size(double points) => new() { Val = ((int)Math.Round(points * 2)).ToString(CultureInfo.InvariantCulture) };
    }

    private static DocxNotes? _docxNotes;

    /// <summary>The breaks the DOCX or RTF being written leaves out: those at the top of a section's new page.</summary>
    private static HashSet<SharpWriter.Model.Paragraph>? _redundantBreaks;

    /// <summary>
    /// One section's w:sectPr: header and footer references, how it starts,
    /// its page, and whether its first page leaves them off. Children in the
    /// schema's order, which Word insists on.
    /// </summary>
    private static SectionProperties BuildDocxSection(
        MainDocumentPart mainPart, TextDocument document, SectionRegion section, string documentName)
    {
        var properties = new SectionProperties();
        var geometry = section.Setup.Sanitized();

        // A linked header or footer writes no reference at all: that is how
        // Word says "the same as the previous section". An unlinked one always
        // writes one after the first section, even for nothing, or Word would
        // inherit the previous section's instead of showing none.
        var linkedHeader = section.Index > 0 && section.Format.HeaderLinked;
        var linkedFooter = section.Index > 0 && section.Format.FooterLinked;

        // But where no section has any, there is nothing to inherit, and none is
        // written: Word lets an empty header written for a later section push
        // an earlier one's text down (an envelope's, at a quarter inch from the top).
        var bare = document.Sections().All(s => s.Header.IsEmpty && s.Footer.IsEmpty && s.Format.Watermark == null &&
                                                !s.Format.DifferentFirst && !s.Format.OddEven && !s.HeaderFirstDiffers && !s.FooterFirstDiffers);
        if (bare) linkedHeader = linkedFooter = true;

        // A watermark (Phase 53) lives in the headers, so a section with one has a header even with nothing else in it.
        var watermarks = 0;
        if (!linkedHeader && (section.Index > 0 || !section.Header.IsEmpty || section.Format.Watermark != null))
        {
            var part = mainPart.AddNewPart<HeaderPart>();
            part.Header = section.Header.IsEmpty
                ? new Header(new DocumentFormat.OpenXml.Wordprocessing.Paragraph())
                : BuildDocxHeader(section.Header, documentName);
            AddDocxWatermark(part, section, ref watermarks);
            properties.Append(new HeaderReference { Type = HeaderFooterValues.Default, Id = mainPart.GetIdOfPart(part) });
        }

        if (!linkedFooter && (section.Index > 0 || !section.Footer.IsEmpty))
        {
            var part = mainPart.AddNewPart<FooterPart>();
            part.Footer = section.Footer.IsEmpty
                ? new Footer(new DocumentFormat.OpenXml.Wordprocessing.Paragraph())
                : BuildDocxFooter(section.Footer, documentName);
            properties.Append(new FooterReference { Type = HeaderFooterValues.Default, Id = mainPart.GetIdOfPart(part) });
        }

        // A different first page (Phase 47; or one left bare, as before) needs its own
        // first-page references and the titlePg switch; different odd and even pages, even ones.
        var suppressFirst = section.HeaderFirstDiffers || section.FooterFirstDiffers;
        void Part(HeaderFooterValues type, PageFurniture header, PageFurniture footer)
        {
            var headerPart = mainPart.AddNewPart<HeaderPart>();
            headerPart.Header = header.IsEmpty ? new Header(new DocumentFormat.OpenXml.Wordprocessing.Paragraph()) : BuildDocxHeader(header, documentName);
            AddDocxWatermark(headerPart, section, ref watermarks);
            properties.Append(new HeaderReference { Type = type, Id = mainPart.GetIdOfPart(headerPart) });
            var footerPart = mainPart.AddNewPart<FooterPart>();
            footerPart.Footer = footer.IsEmpty ? new Footer(new DocumentFormat.OpenXml.Wordprocessing.Paragraph()) : BuildDocxFooter(footer, documentName);
            properties.Append(new FooterReference { Type = type, Id = mainPart.GetIdOfPart(footerPart) });
        }
        if (suppressFirst && !(linkedHeader && linkedFooter))
            Part(HeaderFooterValues.First, section.Format.DifferentFirst ? section.FirstHeader : PageFurniture.Empty,
                                           section.Format.DifferentFirst ? section.FirstFooter : PageFurniture.Empty);
        if (section.Format.OddEven && !(linkedHeader && linkedFooter))
            Part(HeaderFooterValues.Even, section.EvenHeader, section.EvenFooter);

        // How this section begins: Word's default is a new page.
        if (section.Index > 0 && section.Start != SectionStart.NextPage)
            properties.Append(new SectionType
            {
                Val = section.Start switch
                {
                    SectionStart.OddPage => SectionMarkValues.OddPage,
                    SectionStart.EvenPage => SectionMarkValues.EvenPage,
                    _ => SectionMarkValues.Continuous,
                },
            });

        properties.Append(
            new DocumentFormat.OpenXml.Wordprocessing.PageSize
            {
                Width = (uint)Math.Round(geometry.PageWidth * 20),      // twips
                Height = (uint)Math.Round(geometry.PageHeight * 20),
                Orient = geometry.Orientation == PageOrientation.Landscape
                    ? PageOrientationValues.Landscape
                    : PageOrientationValues.Portrait,
            },
            new PageMargin
            {
                Left = (uint)Math.Round(geometry.MarginLeft * 20),
                Right = (uint)Math.Round(geometry.MarginRight * 20),
                Top = (int)Math.Round(geometry.MarginTop * 20),
                Bottom = (int)Math.Round(geometry.MarginBottom * 20),
                Header = 720,
                Footer = 720,
                Gutter = 0,
            });

        // A page border (Phase 53): after the margins, before the page numbering, in the schema's order.
        if (section.Format.PageBorder is { } pageBorder) properties.Append(DocxPageBorders(pageBorder));

        // Line numbers (Phase 54), as Word writes them: w:start one less than the first number (none for 1),
        // w:distance in twips (none for Auto), w:restart newSection or continuous (none for each page).
        if (section.Format.LineNumbers?.Sanitized() is { } lines)
        {
            var type = new LineNumberType { CountBy = (short)lines.CountBy };
            if (lines.Start > 1) type.Start = (short)(lines.Start - 1);
            if (lines.Distance > 0) type.Distance = Twips(lines.Distance).ToString();
            if (lines.Restart != LineNumberRestart.EachPage)
                type.Restart = lines.Restart == LineNumberRestart.Continuous ? LineNumberRestartValues.Continuous : LineNumberRestartValues.NewSection;
            properties.Append(type);
        }

        // Restarted or lettered page numbering: after the margins, before the columns.
        var numberFormat = section.Format.PageNumberFormat;
        if (section.Format.PageNumberStart != null || numberFormat != PageNumberFormat.Decimal)
        {
            var numbering = new PageNumberType();
            if (numberFormat != PageNumberFormat.Decimal)
                numbering.Format = numberFormat switch
                {
                    PageNumberFormat.LowerRoman => NumberFormatValues.LowerRoman,
                    PageNumberFormat.UpperRoman => NumberFormatValues.UpperRoman,
                    PageNumberFormat.LowerLetter => NumberFormatValues.LowerLetter,
                    _ => NumberFormatValues.UpperLetter,
                };
            if (section.Format.PageNumberStart is { } start) numbering.Start = start;
            properties.Append(numbering);
        }

        // Newspaper columns: after the margins, before titlePg, in the schema's order.
        if (geometry.Columns > 1)
        {
            var columns = new DocumentFormat.OpenXml.Wordprocessing.Columns
            {
                ColumnCount = (short)geometry.Columns,
                Space = Twips(geometry.ColumnSpacing),
                Separator = geometry.LineBetween ? true : null,
            };

            // Unequal widths: each column's width, and the gap after it.
            if (geometry.HasUnequalColumns)
            {
                columns.EqualWidth = false;
                var widths = geometry.ColumnWidths();
                for (var c = 0; c < widths.Length; c++)
                {
                    // The last has no gap after it; a null still writes an empty attribute.
                    var column = new DocumentFormat.OpenXml.Wordprocessing.Column { Width = Twips(widths[c]) };
                    if (c < widths.Length - 1) column.Space = Twips(geometry.ColumnSpacing);
                    columns.Append(column);
                }
            }
            properties.Append(columns);
        }

        if (suppressFirst) properties.Append(new TitlePage());
        return properties;
    }

    /// <summary>
    /// Where DOCX image parts get created during an export.
    ///
    /// The paragraph builder is static and shared with header/footer building,
    /// so the current document's part is handed to it here rather than threaded
    /// through every signature. Set and cleared inside ExportToDocx.
    /// </summary>
    private static MainDocumentPart? _docxImageSink;

    /// <summary>
    /// A w:drawing holding one picture. DOCX measures images in EMUs —
    /// 914,400 to the inch, so 12,700 to the point.
    /// </summary>
    private static DocumentFormat.OpenXml.Wordprocessing.Run? BuildDocxImageRun(
        ImageContent image, MainDocumentPart mainPart)
    {
        if (image.Data.Length == 0) return null;

        const long EmusPerPoint = 12700;

        var partType = image.Format.ToLowerInvariant() switch
        {
            "jpeg" or "jpg" => ImagePartType.Jpeg,
            "gif" => ImagePartType.Gif,
            "bmp" => ImagePartType.Bmp,
            _ => ImagePartType.Png,
        };

        var imagePart = mainPart.AddImagePart(partType);
        using (var stream = new MemoryStream(image.ToBytes()))
        {
            imagePart.FeedData(stream);
        }

        var relationshipId = mainPart.GetIdOfPart(imagePart);
        var widthEmu = (long)Math.Round(image.Width * EmusPerPoint);
        var heightEmu = (long)Math.Round(image.Height * EmusPerPoint);

        // Ids only need to be unique within the document.
        var id = (uint)Math.Abs(relationshipId.GetHashCode() % 100000) + 1;
        var name = string.IsNullOrEmpty(image.AltText) ? "Picture" : image.AltText;

        // The picture itself is identical whether it floats or not; only the
        // wrapper around it differs.
        DocumentFormat.OpenXml.Drawing.Graphic Graphic() =>
            new(new DocumentFormat.OpenXml.Drawing.GraphicData(
                    new DocumentFormat.OpenXml.Drawing.Pictures.Picture(
                        new DocumentFormat.OpenXml.Drawing.Pictures.NonVisualPictureProperties(
                            new DocumentFormat.OpenXml.Drawing.Pictures.NonVisualDrawingProperties
                            {
                                Id = 0,
                                Name = name,
                            },
                            new DocumentFormat.OpenXml.Drawing.Pictures.NonVisualPictureDrawingProperties()),
                        new DocumentFormat.OpenXml.Drawing.Pictures.BlipFill(
                            new DocumentFormat.OpenXml.Drawing.Blip { Embed = relationshipId },
                            new DocumentFormat.OpenXml.Drawing.Stretch(
                                new DocumentFormat.OpenXml.Drawing.FillRectangle())),
                        new DocumentFormat.OpenXml.Drawing.Pictures.ShapeProperties(
                            new DocumentFormat.OpenXml.Drawing.Transform2D(
                                new DocumentFormat.OpenXml.Drawing.Offset { X = 0, Y = 0 },
                                new DocumentFormat.OpenXml.Drawing.Extents
                                {
                                    Cx = widthEmu,
                                    Cy = heightEmu,
                                }),
                            new DocumentFormat.OpenXml.Drawing.PresetGeometry(
                                new DocumentFormat.OpenXml.Drawing.AdjustValueList())
                            {
                                Preset = DocumentFormat.OpenXml.Drawing.ShapeTypeValues.Rectangle,
                            })))
                {
                    Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture",
                });

        var extent = new DocumentFormat.OpenXml.Drawing.Wordprocessing.Extent
        {
            Cx = widthEmu,
            Cy = heightEmu,
        };

        var effect = new DocumentFormat.OpenXml.Drawing.Wordprocessing.EffectExtent
        {
            LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0,
        };

        var properties = new DocumentFormat.OpenXml.Drawing.Wordprocessing.DocProperties
        {
            Id = id,
            Name = name,
            Description = image.AltText,
        };

        var locks = new DocumentFormat.OpenXml.Drawing.Wordprocessing
            .NonVisualGraphicFrameDrawingProperties(
                new DocumentFormat.OpenXml.Drawing.GraphicFrameLocks { NoChangeAspect = true });

        DocumentFormat.OpenXml.Wordprocessing.Drawing drawing;

        if (image.IsFloating)
        {
            var gutterEmu = (long)Math.Round(ImageContent.FloatGutter * EmusPerPoint);
            var left = image.Wrap == ImageWrap.Left;

            // Child order is fixed by the schema: simplePos, positionH,
            // positionV, extent, effectExtent, the wrap, docPr,
            // cNvGraphicFramePr, graphic. Getting it wrong is how a DOCX ends
            // up reported as corrupt.
            var anchor = new DocumentFormat.OpenXml.Drawing.Wordprocessing.Anchor(
                new DocumentFormat.OpenXml.Drawing.Wordprocessing.SimplePosition { X = 0, Y = 0 },
                new DocumentFormat.OpenXml.Drawing.Wordprocessing.HorizontalPosition(
                    new DocumentFormat.OpenXml.Drawing.Wordprocessing.HorizontalAlignment(
                        left ? "left" : "right"))
                {
                    RelativeFrom = DocumentFormat.OpenXml.Drawing.Wordprocessing
                        .HorizontalRelativePositionValues.Column,
                },
                new DocumentFormat.OpenXml.Drawing.Wordprocessing.VerticalPosition(
                    new DocumentFormat.OpenXml.Drawing.Wordprocessing.PositionOffset("0"))
                {
                    RelativeFrom = DocumentFormat.OpenXml.Drawing.Wordprocessing
                        .VerticalRelativePositionValues.Paragraph,
                },
                extent,
                effect,
                // Text flows on the side the picture is not on.
                DocxWrap(image, left),
                properties,
                locks,
                Graphic())
            {
                DistanceFromTop = 0,
                DistanceFromBottom = 0,
                DistanceFromLeft = (uint)(left ? 0 : gutterEmu),
                DistanceFromRight = (uint)(left ? gutterEmu : 0),
                SimplePos = false,
                RelativeHeight = id,
                BehindDoc = false,
                Locked = false,
                LayoutInCell = true,
                AllowOverlap = true,
            };

            drawing = new DocumentFormat.OpenXml.Wordprocessing.Drawing(anchor);
        }
        else
        {
            drawing = new DocumentFormat.OpenXml.Wordprocessing.Drawing(
                new DocumentFormat.OpenXml.Drawing.Wordprocessing.Inline(
                    extent, effect, properties, locks, Graphic())
                {
                    DistanceFromTop = 0,
                    DistanceFromBottom = 0,
                    DistanceFromLeft = 0,
                    DistanceFromRight = 0,
                });
        }

        return new DocumentFormat.OpenXml.Wordprocessing.Run(drawing);
    }

    private static Header BuildDocxHeader(PageFurniture furniture, string documentName) =>
        new(BuildFurnitureParagraph(furniture, documentName));

    private static Footer BuildDocxFooter(PageFurniture furniture, string documentName) =>
        new(BuildFurnitureParagraph(furniture, documentName));

    /// <summary>
    /// One paragraph with centre and right tab stops, so the three slots land
    /// where they should. This is how Word's own headers are built.
    /// </summary>
    private static DocumentFormat.OpenXml.Wordprocessing.Paragraph BuildFurnitureParagraph(
        PageFurniture furniture, string documentName)
    {
        var contentWidth = PageSetup.Default.ContentWidth;

        var paragraph = new DocumentFormat.OpenXml.Wordprocessing.Paragraph();
        paragraph.Append(new ParagraphProperties(
            new Tabs(
                new TabStop
                {
                    Val = TabStopValues.Center,
                    Position = (int)Math.Round(contentWidth / 2 * 20),
                },
                new TabStop
                {
                    Val = TabStopValues.Right,
                    Position = (int)Math.Round(contentWidth * 20),
                })));

        AppendFurnitureRuns(paragraph, furniture, furniture.Left, documentName);
        paragraph.Append(new DocumentFormat.OpenXml.Wordprocessing.Run(new TabChar()));
        AppendFurnitureRuns(paragraph, furniture, furniture.Center, documentName);
        paragraph.Append(new DocumentFormat.OpenXml.Wordprocessing.Run(new TabChar()));
        AppendFurnitureRuns(paragraph, furniture, furniture.Right, documentName);

        return paragraph;
    }

    /// <summary>
    /// Emits slot text, turning {page} and {pages} into PAGE and NUMPAGES field
    /// codes so Word keeps them live rather than freezing today's numbers in.
    /// </summary>
    private static void AppendFurnitureRuns(
        DocumentFormat.OpenXml.Wordprocessing.Paragraph paragraph,
        PageFurniture furniture, string template, string documentName)
    {
        if (string.IsNullOrEmpty(template)) return;

        var context = new PageFieldContext(1, 1, documentName, DateTime.Now);
        var format = furniture.Format;

        RunProperties Props() => new(
            new RunFonts { Ascii = format.FontFamily, HighAnsi = format.FontFamily },
            new DocumentFormat.OpenXml.Wordprocessing.Color { Val = InkOf(format).TrimStart('#') },
            new FontSize { Val = ((int)Math.Round(format.FontSize * 2)).ToString(CultureInfo.InvariantCulture) });

        void Literal(string text)
        {
            if (text.Length == 0) return;
            var run = new DocumentFormat.OpenXml.Wordprocessing.Run(Props());
            run.Append(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
            paragraph.Append(run);
        }

        void Field(string instruction)
        {
            paragraph.Append(new DocumentFormat.OpenXml.Wordprocessing.Run(
                Props(), new FieldChar { FieldCharType = FieldCharValues.Begin }));
            paragraph.Append(new DocumentFormat.OpenXml.Wordprocessing.Run(
                Props(), new FieldCode(instruction) { Space = SpaceProcessingModeValues.Preserve }));
            paragraph.Append(new DocumentFormat.OpenXml.Wordprocessing.Run(
                Props(), new FieldChar { FieldCharType = FieldCharValues.End }));
        }

        var index = 0;
        while (index < template.Length)
        {
            var open = template.IndexOf('{', index);
            if (open < 0) { Literal(PageFields.Expand(template[index..], context)); break; }

            if (open > index) Literal(PageFields.Expand(template[index..open], context));

            var close = template.IndexOf('}', open);
            if (close < 0) { Literal(template[open..]); break; }

            var token = template.Substring(open, close - open + 1).ToLowerInvariant();

            if (token == PageFields.Page) Field(" PAGE ");
            else if (token == PageFields.PageCount) Field(" NUMPAGES ");
            else Literal(PageFields.Expand(token, context));

            index = close + 1;
        }
    }

    /// <summary>
    /// A w:tbl for one table region. Cell content reuses the ordinary paragraph
    /// builder, so formatting inside a cell behaves exactly as it does outside.
    /// </summary>
    private static Table BuildDocxTable(TextDocument document, TableRegion region, double contentWidth)
    {
        var format = region.Format;
        var table = new Table();

        // Schema order in w:tbl: tblPr, tblGrid, then the rows.
        var borderSize = (uint)Math.Max(1, Math.Round(format.BorderWidth * 8));  // eighths of a point
        var borderColor = format.BorderColor.TrimStart('#');

        BorderType Edge<T>() where T : BorderType, new() => new T
        {
            Val = format.BorderWidth > 0 ? BorderValues.Single : BorderValues.None,
            Size = borderSize,
            Color = borderColor,
        };

        // How the columns take their widths (Phase 61), as Word writes each AutoFit:
        // fixed, a fixed layout; to the window, 100% of the text; to the contents, auto.
        // A styled table (Phase 61.2) names its style first and says no borders of its own, or they would be over the style's.
        var styled = format.StyleName != null && TableStyles.Find(format.StyleName, document.TableStyles) != null;
        var tableProperties = new TableProperties();
        if (styled) tableProperties.Append(new TableStyle { Val = DocxTableStyleId(TableStyles.Find(format.StyleName, document.TableStyles)!.Name) });
        tableProperties.Append(format.Fit == TableFit.Window
            ? new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct }
            : new TableWidth { Width = "0", Type = TableWidthUnitValues.Auto });
        if (!styled)
            tableProperties.Append(new TableBorders(
                Edge<TopBorder>(), Edge<LeftBorder>(), Edge<BottomBorder>(),
                Edge<RightBorder>(), Edge<InsideHorizontalBorder>(), Edge<InsideVerticalBorder>()));
        if (format.Fit == TableFit.Fixed) tableProperties.Append(new TableLayout { Type = TableLayoutValues.Fixed });
        // Above and below as well: Word's default there is none.
        tableProperties.Append(new TableCellMarginDefault(
            new TopMargin { Width = Twips(format.VerticalPadding), Type = TableWidthUnitValues.Dxa },
            new LeftMargin { Width = Twips(format.CellPadding), Type = TableWidthUnitValues.Dxa },
            new BottomMargin { Width = Twips(format.VerticalPadding), Type = TableWidthUnitValues.Dxa },
            new RightMargin { Width = Twips(format.CellPadding), Type = TableWidthUnitValues.Dxa }));
        // Which of its style's parts show, Word's Table Style Options, last in w:tblPr.
        if (styled)
        {
            var look = format.ShownLook;
            tableProperties.Append(new DocumentFormat.OpenXml.Wordprocessing.TableLook
            {
                Val = ((look.HeaderRow ? 0x20 : 0) | (look.TotalRow ? 0x40 : 0) | (look.FirstColumn ? 0x80 : 0) | (look.LastColumn ? 0x100 : 0) |
                       (look.BandedRows ? 0 : 0x200) | (look.BandedColumns ? 0 : 0x400)).ToString("X4", CultureInfo.InvariantCulture),
                // The bits alone, as Office 2007 has them: Word reads them, and 2010's attributes are not 2007's schema.
            });
        }
        table.Append(tableProperties);

        // Widths resolve against the text column of a Letter page at 1" margins,
        // which is what the editor lays out against by default.
        var widths = format.ResolveWidths(contentWidth);

        var grid = new TableGrid();
        foreach (var width in widths)
            grid.Append(new GridColumn { Width = Twips(width) });
        table.Append(grid);

        // Tables nested in this one's cells, written in place as w:tbl inside the w:tc.
        var nested = TableRegions.InnerTables(document.Paragraphs, region);

        for (var row = 0; row < region.RowCount; row++)
        {
            var tableRow = new TableRow();

            // The row's height (Phase 60) and whether it repeats as a header.
            var rowHeight = DocxRowHeight(format, row);
            if (format.IsHeaderRow(row) || rowHeight != null)
            {
                var rowProperties = new TableRowProperties();
                if (rowHeight != null) { rowProperties.Append(new CantSplit()); rowProperties.Append(rowHeight); }
                if (format.IsHeaderRow(row)) rowProperties.Append(new TableHeader());
                tableRow.Append(rowProperties);
            }

            for (var column = 0; column < region.ColumnCount; column++)
            {
                // A merge is written the way Word writes one: across, a single
                // w:tc with a gridSpan; down, a w:tc in every row it covers,
                // the first restarting a vMerge and the rest continuing it.
                var owner = region.CellAt(row, column)!;
                if (owner.Column != column) continue;   // inside a gridSpan already written

                var continues = owner.Row != row;
                var cell = new TableCell();

                var spanWidth = 0.0;
                for (var c = owner.Column; c <= owner.LastColumn; c++)
                    spanWidth += widths[Math.Min(c, widths.Count - 1)];

                // Schema order in w:tcPr: tcW, gridSpan, vMerge, then shd.
                var cellProperties = new TableCellProperties(format.Fit switch
                {
                    // As Word writes them: auto when fitted to the contents, a share of 5000 when to the window.
                    TableFit.Contents => new TableCellWidth { Width = "0", Type = TableWidthUnitValues.Auto },
                    TableFit.Window => new TableCellWidth
                    {
                        Width = ((int)Math.Round(5000 * spanWidth / Math.Max(1, widths.Sum()))).ToString(CultureInfo.InvariantCulture),
                        Type = TableWidthUnitValues.Pct,
                    },
                    _ => new TableCellWidth { Width = Twips(spanWidth), Type = TableWidthUnitValues.Dxa },
                });

                if (owner.ColumnSpan > 1)
                    cellProperties.Append(new GridSpan { Val = owner.ColumnSpan });

                if (owner.RowSpan > 1)
                {
                    cellProperties.Append(continues
                        ? new VerticalMerge()   // no val: continue
                        : new VerticalMerge { Val = MergedCellValues.Restart });
                }

                if (!styled && format.IsHeaderRow(owner.Row) && !string.IsNullOrEmpty(format.HeaderShading))
                {
                    cellProperties.Append(new Shading
                    {
                        Val = ShadingPatternValues.Clear,
                        Fill = format.HeaderShading.TrimStart('#'),
                    });
                }

                cell.Append(cellProperties);

                IReadOnlyList<int> paragraphs = continues ? Array.Empty<int>() : region.Cell(row, column);
                if (paragraphs.Count == 0)
                {
                    // A w:tc must contain at least one block-level element.
                    cell.Append(new DocumentFormat.OpenXml.Wordprocessing.Paragraph());
                }
                else
                {
                    for (var k = 0; k < paragraphs.Count; k++)
                    {
                        var index = paragraphs[k];
                        if (nested.FirstOrDefault(t => t.Contains(index)) is { } inner)
                        {
                            cell.Append(BuildDocxTable(document, inner, Math.Max(36, spanWidth - 2 * format.CellPadding)));
                            while (k + 1 < paragraphs.Count && inner.Contains(paragraphs[k + 1])) k++;
                            continue;
                        }
                        cell.Append(BuildDocxParagraph(document.Paragraphs[index]));
                    }

                    // A w:tc must end with a paragraph, even after a nested table.
                    if (cell.LastChild is Table) cell.Append(new DocumentFormat.OpenXml.Wordprocessing.Paragraph());
                }

                tableRow.Append(cell);
            }

            table.Append(tableRow);
        }

        return table;
    }

    private static DocumentFormat.OpenXml.Wordprocessing.Paragraph BuildDocxParagraph(
        SharpWriter.Model.Paragraph paragraph)
    {
        {
            var p = new DocumentFormat.OpenXml.Wordprocessing.Paragraph();
            var pf = paragraph.Format;

            // Open XML fixes the order of children inside w:pPr (CT_PPr):
            // ... numPr, spacing, ind, jc ... Out of order, Word reports the
            // file as corrupt and offers to repair it, so append in schema order.
            var properties = new ParagraphProperties();

            // Its style first, as the schema has it: what makes a heading a
            // heading to Word, its navigation pane and its table of contents.
            if (_docxStyles != null && pf.StyleName is { Length: > 0 } styleName && _docxStyles.Contains(styleName))
                properties.Append(new ParagraphStyleId { Val = DocxStyleId(styleName) });

            // Keep with next and keep lines together, next in the schema; said to
            // be off where the style has them on, or the style would supply them.
            var keepStyle = _docxStyles != null && pf.StyleName is { Length: > 0 } keepName && _docxStyles.Contains(keepName) ? _docxStyles.Get(keepName).Paragraph : null;
            if (pf.KeepWithNext) properties.Append(new KeepNext());
            else if (keepStyle?.KeepWithNext == true) properties.Append(new KeepNext { Val = false });
            if (pf.KeepTogether) properties.Append(new KeepLines());
            else if (keepStyle?.KeepTogether == true) properties.Append(new KeepLines { Val = false });

            // A frame (Phase 60), next in the schema: its own, or its style's said again.
            if (pf.Frame is { } frame) properties.Append(DocxFrame(frame));

            // Widow/orphan control, after them in the schema: said where it differs from the style's (on when there is none).
            if (pf.WidowControl != (keepStyle?.WidowControl ?? true)) properties.Append(new WidowControl { Val = pf.WidowControl });

            // Its list: its list's numbering instance (a numbered heading counting on needs none: its style has it).
            if (pf.IsList && DocxNumbering(paragraph, pf) is { } numbering) properties.Append(numbering);
            // A paragraph in a numbered style that is not an item, said so, or the style would number it.
            else if (!pf.IsList && _docxStyles != null && pf.StyleName is { Length: > 0 } unlisted && _docxStyles.Contains(unlisted) && _docxStyles.Get(unlisted).Paragraph.IsList)
                properties.Append(new NumberingProperties(new NumberingId { Val = 0 }));

            // Suppress line numbers (Phase 54): after the numbering, before the borders, in the schema's order.
            if (pf.SuppressLineNumbers) properties.Append(new SuppressLineNumbers());

            // A box: Word's paragraph borders and shading, which it joins across
            // neighbours with the same, as the editor does.
            if (!pf.InTable) foreach (var part in DocxBox(pf.Box)) properties.Append(part);

            // Spacing and indents the style has are stated, even as none, or the style would supply them.
            var ofStyle = _docxStyles != null && pf.StyleName is { Length: > 0 } named && _docxStyles.Contains(named) ? _docxStyles.Get(named).Paragraph : null;

            var spacing = new SpacingBetweenLines();
            var hasSpacing = false;

            if (pf.SpaceBefore > 0 || ofStyle?.SpaceBefore > 0) { spacing.Before = Twips(pf.SpaceBefore); hasSpacing = true; }
            if (pf.SpaceAfter > 0 || ofStyle?.SpaceAfter > 0) { spacing.After = Twips(pf.SpaceAfter); hasSpacing = true; }
            if (pf.LineRule != LineSpacingRule.Multiple && pf.LinePoints > 0)
            {
                // At least or exactly a height, in twips.
                spacing.Line = ((int)Math.Round(pf.LinePoints * 20)).ToString(CultureInfo.InvariantCulture);
                spacing.LineRule = pf.LineRule == LineSpacingRule.Exactly ? LineSpacingRuleValues.Exact : LineSpacingRuleValues.AtLeast;
                hasSpacing = true;
            }
            else if (Math.Abs(pf.LineSpacing - 1.0) > 0.001)
            {
                // 240 twentieths of a point is single spacing in Word's model.
                spacing.Line = ((int)Math.Round(pf.LineSpacing * 240)).ToString(CultureInfo.InvariantCulture);
                spacing.LineRule = LineSpacingRuleValues.Auto;
                hasSpacing = true;
            }
            // Tab stops, after the borders and before the spacing (CT_PPr's order).
            if (DocxTabs(pf.Tabs) is { } tabs) properties.Append(tabs);
            // Don't hyphenate (Phase 55): after the tabs, before the spacing.
            if (pf.NoHyphenation) properties.Append(new SuppressAutoHyphens());

            if (hasSpacing) properties.Append(spacing);

            // Word measures indents in twips (1/20 pt) and spacing in the same.
            // A list item's indent comes from its numbering level — unless the
            // item has its own, which in Word replaces the level's rather than
            // adding to it. So an indented list item states the whole of it,
            // with the marker's hanging indent.
            if (pf.IsList && pf.IndentLeft > 0)
            {
                var indent = new Indentation
                {
                    Left = Twips(pf.EffectiveIndentLeft),
                    Hanging = Twips(DocxHanging(pf)),
                };
                if (pf.IndentRight > 0) indent.Right = Twips(pf.IndentRight);
                properties.Append(indent);
            }
            else if (pf.IndentLeft > 0 || pf.IndentRight > 0 || (!pf.IsList && Math.Abs(pf.FirstLineIndent) > 0.01) ||
                     ofStyle?.IndentLeft > 0 || ofStyle?.IndentRight > 0)
            {
                var indent = new Indentation();
                if (pf.IndentLeft > 0 || ofStyle?.IndentLeft > 0) indent.Left = Twips(pf.IndentLeft);
                if (pf.IndentRight > 0 || ofStyle?.IndentRight > 0) indent.Right = Twips(pf.IndentRight);
                if (!pf.IsList && pf.FirstLineIndent > 0) indent.FirstLine = Twips(pf.FirstLineIndent);
                else if (!pf.IsList && pf.FirstLineIndent < 0) indent.Hanging = Twips(-pf.FirstLineIndent);
                properties.Append(indent);
            }

            properties.Append(new Justification
            {
                Val = pf.Alignment switch
                {
                    ParagraphAlignment.Center => JustificationValues.Center,
                    ParagraphAlignment.Right => JustificationValues.Right,
                    ParagraphAlignment.Justify => JustificationValues.Both,
                    _ => JustificationValues.Left,
                },
            });

            // A tracked change to the paragraph's mark, last of its properties.
            DocxReviewMark(properties, pf);

            // An empty paragraph's mark: its lettering, which sets how tall the paragraph is.
            if (paragraph.Length == 0 && pf.MarkFormat is { } mark)
            {
                var markProperties = properties.GetFirstChild<ParagraphMarkRunProperties>() ?? properties.AppendChild(new ParagraphMarkRunProperties());
                markProperties.Append(new RunFonts { Ascii = mark.FontFamily, HighAnsi = mark.FontFamily });
                markProperties.Append(new FontSize { Val = ((int)Math.Round(mark.FontSize * 2)).ToString(CultureInfo.InvariantCulture) });
            }

            p.Append(properties);

            // A page or column break before the paragraph is Word's break
            // character at its start, which is what Ctrl+Enter makes there.
            if (pf.BreakBefore != BreakKind.None && !pf.InTable && _redundantBreaks?.Contains(paragraph) != true)
                p.Append(new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Break
                {
                    Type = pf.BreakBefore == BreakKind.Page ? BreakValues.Page : BreakValues.Column,
                }));

            // A display equation alone in its paragraph is Word's display maths, m:oMathPara.
            if (paragraph.Runs is [{ Equation: { Display: true } display } only] &&
                OmmlWriter.ToMathParagraph(display, only.Format, pf.Alignment) is { } mathParagraph)
            {
                p.Append(mathParagraph);
                return p;
            }

            var linked = new List<(int From, int To, string Address)>();
            foreach (var source in paragraph.Runs)
            {
                // Then, around what the run became, its tracked change and comment marks.
                var from = p.ChildElements.Count;
                AppendRun(source);
                DocxReviewRun(p, from, source.Format);
                if (source.Format.Link is { } address && p.ChildElements.Count > from)
                {
                    if (linked.Count > 0 && linked[^1].Address == address && linked[^1].To == from) linked[^1] = (linked[^1].From, p.ChildElements.Count, address);
                    else linked.Add((from, p.ChildElements.Count, address));
                }
            }

            // Each link's runs inside a w:hyperlink, last first so the earlier places hold:
            // to its relationship, or to a place in the document by its bookmark (w:anchor).
            for (var k = linked.Count - 1; k >= 0; k--)
            {
                Hyperlink hyperlink;
                if (Hyperlinks.IsInternal(linked[k].Address))
                {
                    if (_docxPlaces?.Invoke(linked[k].Address) is not { } anchor) continue;
                    hyperlink = new Hyperlink { Anchor = anchor, History = true };
                }
                else if (DocxLinkId(linked[k].Address) is { } id) hyperlink = new Hyperlink { Id = id, History = true };
                else continue;
                var parts = p.ChildElements.Skip(linked[k].From).Take(linked[k].To - linked[k].From).ToList();
                parts[0].InsertBeforeSelf(hyperlink);
                foreach (var part in parts) { part.Remove(); hyperlink.Append(part); }
            }

            return p;

            void AppendRun(SharpWriter.Model.Run source)
            {
                var run = source;

                // A note: its reference, raised, here; its text in the notes part.
                if (run.Note is { } note)
                {
                    if (_docxNotes == null) return;
                    var id = _docxNotes.Add(note, run.Format.FontSize);
                    var referenceProperties = new RunProperties(
                        new FontSize { Val = ((int)Math.Round(run.Format.FontSize * 2)).ToString(CultureInfo.InvariantCulture) },
                        new VerticalTextAlignment { Val = VerticalPositionValues.Superscript });
                    p.Append(new DocumentFormat.OpenXml.Wordprocessing.Run(referenceProperties,
                        note.Kind == NoteKind.Footnote ? new FootnoteReference { Id = id } : new EndnoteReference { Id = id }));
                    return;
                }

                // An equation is a Word equation, editable there; one that has no
                // OMML counterpart goes as a picture of itself.
                if (run.Equation is { } equation)
                {
                    if (OmmlWriter.ToOfficeMath(equation, run.Format) is { } math)
                    {
                        p.Append(math);
                        return;
                    }
                    run = EquationAsPicture(run);
                }

                if (run.Image is { } picture && _docxImageSink != null)
                {
                    var drawingRun = BuildDocxImageRun(picture, _docxImageSink);
                    if (drawingRun != null) p.Append(drawingRun);
                    return;
                }

                var f = run.Format;
                var rp = new RunProperties();

                // Schema order for w:rPr (CT_RPr): rStyle, rFonts, b, i, strike, color,
                // sz, u, shd. Same rule as w:pPr above. A link's text is in Word's
                // Hyperlink style, which gives it the colour and underline.
                if (f.Link != null) rp.Append(new RunStyle { Val = DocxHyperlinkStyle });
                rp.Append(new RunFonts { Ascii = f.FontFamily, HighAnsi = f.FontFamily });

                // Bold or italic the style has and this text has not is said
                // to be off, or the style would put it back.
                var styled = _docxStyles?.Contains(pf.StyleName ?? "") == true ? _docxStyles.Get(pf.StyleName).Character : null;
                if (f.Bold) rp.Append(new DocumentFormat.OpenXml.Wordprocessing.Bold());
                else if (styled?.Bold == true) rp.Append(new DocumentFormat.OpenXml.Wordprocessing.Bold { Val = false });
                if (f.Italic) rp.Append(new DocumentFormat.OpenXml.Wordprocessing.Italic());
                else if (styled?.Italic == true) rp.Append(new DocumentFormat.OpenXml.Wordprocessing.Italic { Val = false });
                if (f.AllCaps) rp.Append(new Caps());
                if (f.SmallCaps) rp.Append(new SmallCaps());
                if (f.Strikethrough) rp.Append(new Strike());
                if (f.Hidden) rp.Append(new Vanish());   // after strike, before colour (CT_RPr)

                var ink = InkOf(f).TrimStart('#');
                if (!string.Equals(ink, "000000", StringComparison.OrdinalIgnoreCase))
                    rp.Append(new DocumentFormat.OpenXml.Wordprocessing.Color { Val = ink });

                // Word stores font size in half-points.
                rp.Append(new FontSize { Val = ((int)Math.Round(f.FontSize * 2)).ToString(CultureInfo.InvariantCulture) });

                if (f.Underline) rp.Append(DocxUnderline(f));

                if (!string.IsNullOrEmpty(f.Highlight))
                    rp.Append(new Shading
                    {
                        Val = ShadingPatternValues.Clear,
                        Fill = f.Highlight.TrimStart('#'),
                    });

                if (f.Position != VerticalPosition.Normal)
                    rp.Append(new VerticalTextAlignment
                    {
                        Val = f.Position == VerticalPosition.Superscript ? VerticalPositionValues.Superscript : VerticalPositionValues.Subscript,
                    });

                // A cross-reference is Word's REF or PAGEREF field to its heading's
                // bookmark, its result what #Writer shows; to no heading, the words.
                // A caption's number is Word's SEQ field, its result the number it shows now.
                // An index entry's mark is Word's XE field, which has no result.
                if (run.IndexMark is { } mark)
                {
                    foreach (var element in DocxIndexMark(mark)) p.Append(element);
                    return;
                }

                if (run.Sequence is { } sequence)
                {
                    p.Append(new SimpleField(DocxTextRun(rp, NextSequence(sequence))) { Instruction = " " + sequence.FieldInstruction + " " });
                    return;
                }
                // A date field (Phase 52): Word's DATE, TIME, CREATEDATE or SAVEDATE, its result what it shows now.
                if (run.DateField is { } date)
                {
                    p.Append(new SimpleField(DocxTextRun(rp, DateFields.Shown(date, _dateProperties))) { Instruction = " " + date.FieldInstruction + MergeFormat });
                    return;
                }

                // A citation (Phase 58): Word's CITATION field in its content control; tracked, its words.
                if (run.Citation is { } citation)
                {
                    if (f.Revision == null) p.Append(DocxCitation(citation, rp, ++_citationIds));
                    else p.Append(DocxTextRun(rp, CitationWords(citation)));
                    return;
                }

                if (run.CrossRef is { } reference)
                {
                    var words = _crossRefWords?.Invoke(paragraph, reference) ?? CrossReferences.Missing;
                    // (Tracked, it is its words: a field cannot sit in w:ins.)
                    if (f.Revision == null && _docxPlaces?.Invoke(reference.Address) is { } target)
                        p.Append(new SimpleField(DocxTextRun(rp, words)) { Instruction = CrossReferences.FieldInstruction(reference.Kind, target) });
                    else p.Append(DocxTextRun(rp, words));
                    return;
                }

                // Mail merge fields as Word's own: MERGEFIELD, its result the «Name» #Writer shows.
                // Not in tracked text, whose runs the review markup wraps one by one.
                if (_docxMergeFields is { } merge && f.Revision == null && run.Text.Contains(Model.MailMerge.Open))
                {
                    var at = 0;
                    foreach (var (start, length, name) in Model.MailMerge.Matches(run.Text, merge))
                    {
                        if (start > at) p.Append(DocxTextRun(rp, run.Text[at..start]));
                        p.Append(new SimpleField(DocxTextRun(rp, run.Text.Substring(start, length)))
                        {
                            Instruction = Model.MailMerge.Instruction(name),
                        });
                        at = start + length;
                    }
                    if (at < run.Text.Length) p.Append(DocxTextRun(rp, run.Text[at..]));
                    return;
                }

                p.Append(DocxTextRun(rp, run.Text));
            }
        }
    }

    /// <summary>The document's mail merge, while it is written: its fields go as MERGEFIELDs.</summary>
    private static MailMergeSettings? _docxMergeFields;

    /// <summary>The bookmark a link to a place in the document names, while a DOCX is written.</summary>
    private static Func<string, string?>? _docxPlaces;

    /// <summary>The same, while an RTF is written.</summary>
    private static Func<string, string?>? _rtfPlaces;

    /// <summary>The part whose paragraphs are being written — the body, or a notes part — which a link's relationship belongs to.</summary>
    private static OpenXmlPart? _docxLinkPart;

    /// <summary>Word's character style for links.</summary>
    internal const string DocxHyperlinkStyle = "Hyperlink";

    /// <summary>The relationship id for a link to an address, from the part being written; null for an address that is not a URI.</summary>
    private static string? DocxLinkId(string address)
    {
        if (_docxLinkPart == null || !Uri.TryCreate(address, UriKind.Absolute, out var uri)) return null;
        var existing = _docxLinkPart.HyperlinkRelationships.FirstOrDefault(r => r.Uri == uri);
        return existing?.Id ?? _docxLinkPart.AddHyperlinkRelationship(uri, true).Id;
    }

    /// <summary>A w:r of text in these properties; a line break within the paragraph is Word's w:br between the pieces.</summary>
    private static DocumentFormat.OpenXml.Wordprocessing.Run DocxTextRun(RunProperties properties, string text)
    {
        var r = new DocumentFormat.OpenXml.Wordprocessing.Run((RunProperties)properties.CloneNode(true));
        var pieces = text.Split(TextDocument.LineBreak);
        for (var piece = 0; piece < pieces.Length; piece++)
        {
            if (piece > 0) r.Append(new DocumentFormat.OpenXml.Wordprocessing.Break());
            var piece_ = pieces[piece];
            var from = 0;
            for (var at = 0; at <= piece_.Length; at++)
            {
                var hyphen = at < piece_.Length ? piece_[at] : '\0';
                if (at < piece_.Length && hyphen != DocumentEditor.OptionalHyphen && hyphen != DocumentEditor.NonBreakingHyphen) continue;
                if (at > from) r.Append(new Text(piece_[from..at]) { Space = SpaceProcessingModeValues.Preserve });
                if (hyphen == DocumentEditor.OptionalHyphen) r.Append(new SoftHyphen());
                else if (hyphen == DocumentEditor.NonBreakingHyphen) r.Append(new NoBreakHyphen());
                from = at + 1;
            }
        }
        return r;
    }

    private static string Twips(double points) =>
        ((int)Math.Round(points * 20)).ToString(CultureInfo.InvariantCulture);

    // ========================================
    // RTF
    // ========================================

    public static void ExportToRtf(
        TextDocument document, string outputPath, string documentName = "Document",
        IReadOnlyDictionary<int, string>? headingPages = null, IReadOnlyDictionary<int, string>? indexPages = null) =>
        File.WriteAllText(outputPath, RtfText(document, documentName, headingPages, indexPages: indexPages), Encoding.ASCII);

    /// <summary>
    /// The document as RTF, all ASCII. <paramref name="closingMark"/> false
    /// leaves off the last paragraph's mark, as Word's clipboard does when
    /// the copy ends inside a paragraph, so a paste starts no new line.
    /// </summary>
    public static string RtfText(
        TextDocument document, string documentName = "Document",
        IReadOnlyDictionary<int, string>? headingPages = null, bool closingMark = true, IReadOnlyDictionary<int, string>? indexPages = null)
    {
        _indexPages = indexPages;
        // RTF refers to fonts and colours by index, so both tables have to be
        // collected before any body text can be written.
        var fonts = new List<string>();
        var colors = new List<string>();

        // A note's own text is written too, so its fonts and colours count.
        var noteParagraphs = document.Notes().SelectMany(n => n.Note.Paragraphs);
        foreach (var paragraph in document.Paragraphs.Concat(noteParagraphs))
        {
            foreach (var run in paragraph.Runs)
            {
                if (!fonts.Contains(run.Format.FontFamily)) fonts.Add(run.Format.FontFamily);

                var ink = InkOf(LinkStyled(run.Format));
                if (!colors.Contains(ink)) colors.Add(ink);

                if (!string.IsNullOrEmpty(run.Format.Highlight) && !colors.Contains(run.Format.Highlight))
                    colors.Add(run.Format.Highlight);
                if (run.Format.UnderlineColour.Length > 0 && !colors.Contains(run.Format.UnderlineColour))
                    colors.Add(run.Format.UnderlineColour);
            }

            // Table borders and header shading need colour-table entries too.
            if (paragraph.Format.Table is { } table)
            {
                if (!colors.Contains(table.BorderColor)) colors.Add(table.BorderColor);
                if (!string.IsNullOrEmpty(table.HeaderShading) && !colors.Contains(table.HeaderShading))
                    colors.Add(table.HeaderShading);
                // And a style's (Phase 61.2): its rules' and fills' colours.
                if (TableStyles.Find(table.StyleName, document.TableStyles) is { } tableStyle)
                    foreach (var colour in new[] { tableStyle.Borders.Top, tableStyle.Borders.Left, tableStyle.Borders.Bottom, tableStyle.Borders.Right, tableStyle.Borders.InsideH, tableStyle.Borders.InsideV }
                                 .Concat(tableStyle.Parts.Values.SelectMany(p => new[] { p.Borders?.Top, p.Borders?.Left, p.Borders?.Bottom, p.Borders?.Right, p.Borders?.InsideH, p.Borders?.InsideV }))
                                 .Where(b => b is { Shown: true }).Select(b => b!.Colour)
                                 .Concat(tableStyle.Parts.Values.Select(p => p.Fill).OfType<string>()))
                        if (!colors.Contains(colour)) colors.Add(colour);
            }
        }

        var sections = document.Sections();
        _redundantBreaks = Sections.RedundantBreaks(document.Paragraphs);
        foreach (var colour in sections.Select(s => s.Format.PageBorder?.Colour).OfType<string>())
            if (!colors.Contains(colour)) colors.Add(colour);
        foreach (var watermark in sections.Select(s => s.Format.Watermark).OfType<Watermark>())
            if (!fonts.Contains(watermark.Font)) fonts.Add(watermark.Font);
        foreach (var furniture in sections.SelectMany(s => new[] { s.Header, s.Footer }))
        {
            if (furniture.IsEmpty) continue;
            if (!fonts.Contains(furniture.Format.FontFamily)) fonts.Add(furniture.Format.FontFamily);
            if (!colors.Contains(InkOf(furniture.Format))) colors.Add(InkOf(furniture.Format));
        }

        // The styles' fonts, for the style sheet; and the boxes' colours, the styles' and the paragraphs'.
        foreach (var style in document.Styles.Styles)
            if (!fonts.Contains(style.Character.FontFamily)) fonts.Add(style.Character.FontFamily);
        // And the lists' bullets' fonts, which their levels name, and the drop caps' own (Phase 48).
        foreach (var font in RtfListFonts(document).Concat(document.Paragraphs.Select(p => p.Format.DropCap?.Font).OfType<string>()))
            if (!fonts.Contains(font)) fonts.Add(font);
        foreach (var colour in document.Styles.Styles.SelectMany(s => BoxColours(s.Paragraph.Box))
                                 .Concat(document.Paragraphs.SelectMany(p => BoxColours(p.Format.Box)))
                                 .Concat(document.Paragraphs.Any(p => p.Runs.Any(r => r.IsStatBlock)) ? new[] { StatLine.Accent, StatLine.Background } : Array.Empty<string>()))
            if (!colors.Contains(colour)) colors.Add(colour);

        if (fonts.Count == 0) fonts.Add("Times New Roman");
        if (!colors.Contains(DefaultInk)) colors.Insert(0, DefaultInk);

        var sb = new StringBuilder();
        sb.Append(@"{\rtf1\ansi\ansicpg1252\deff0");

        sb.Append(@"{\fonttbl");
        for (var i = 0; i < fonts.Count; i++)
            sb.Append($@"{{\f{i}\fnil\fcharset0 {fonts[i]};}}");
        sb.Append('}');

        sb.Append(@"{\colortbl;");
        foreach (var color in colors)
        {
            var c = ParseHex(color);
            sb.Append($@"\red{c.R}\green{c.G}\blue{c.B};");
        }
        sb.Append('}');

        // Who made the changes, which the runs name by number; and the comments still to close.
        _rtfAuthors = RtfAuthors(document);
        _rtfMergeFields = document.MailMerge;
        AppendRtfRevisionTable(sb, _rtfAuthors);
        _rtfReview = document.Comments.Count > 0 ? new RtfReview(document) : null;

        // The lists first: a numbered heading's style names its list.
        _rtfSheet = document.Styles;
        _rtfLists = PlanRtfLists(document, fonts);
        var styleNumbers = AppendRtfStyleSheet(sb, document, fonts, colors);
        AppendRtfListTables(sb, _rtfLists);
        AppendRtfInfo(sb, document.Properties);
        AppendRtfAdventure(sb, document.Adventure);

        // The document's page, which readers that know nothing of sections
        // use; each section then states its own.
        // Where no section has a header or footer, none is written, not even an empty one (as for DOCX, BuildDocxSection).
        _rtfBare = sections.All(s => s.Header.IsEmpty && s.Footer.IsEmpty && s.Format.Watermark == null &&
                                     !s.Format.DifferentFirst && !s.Format.OddEven && !s.HeaderFirstDiffers && !s.FooterFirstDiffers);
        var page = sections[0].Setup.Sanitized();
        sb.Append($@"\paperw{Twip(page.PageWidth)}\paperh{Twip(page.PageHeight)}");
        if (sections.Any(s => s.Format.OddEven)) sb.Append(@"\facingp");   // different odd and even pages, the document's (Phase 47)
        // Hyphenation (Phase 55), the document's, as Word's RTF says it: on or off, capitals, the zone, a limit.
        var hyphenation = document.Hyphenation;
        sb.Append(hyphenation.Automatic ? @"\hyphauto1" : @"\hyphauto0").Append(hyphenation.Caps ? @"\hyphcaps1" : @"\hyphcaps0")
          .Append(@"\hyphhotz").Append(Twip(hyphenation.Zone));
        if (hyphenation.ConsecutiveLimit > 0) sb.Append(@"\hyphconsec").Append(hyphenation.ConsecutiveLimit);
        sb.Append($@"\margl{Twip(page.MarginLeft)}\margr{Twip(page.MarginRight)}\margt{Twip(page.MarginTop)}\margb{Twip(page.MarginBottom)}");

        // Footnotes at the foot of the page, endnotes at the end of the document numbered i, ii, iii.
        if (document.Notes().Any()) sb.Append(@"\fet2\ftnbj\aenddoc\aftnnrlc");
        // Landscape for the document only when every section is: Word gives each
        // section the document's, so a portrait letter after an envelope would turn too.
        if (sections.All(s => s.Setup.Orientation == PageOrientation.Landscape)) sb.Append(@"\landscape");
        if (document.TrackChanges) sb.Append(@"\revisions");

        sb.AppendLine(@"\viewkind4\uc1");

        var markers = document.ListMarkers();
        var regions = document.Tables();
        var startsAt = sections.ToDictionary(s => s.FirstParagraph);
        var endsAt = sections.Take(sections.Count - 1).Select(s => s.LastParagraph).ToHashSet();
        var bookmarks = HeadingBookmarks(document);
        _rtfPlaces = PlaceBookmarks(document, bookmarks);
        _crossRefWords = CrossRefWords(document, headingPages);
        _sequenceCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        _dateProperties = document.Properties;
        BeginCitations(document);
        AppendRtfSources(sb, document);

        for (var index = 0; index < document.Paragraphs.Count; index++)
        {
            // Each section opens with its own properties: RTF keeps a
            // section's header and footer with the section, before its text.
            if (startsAt.TryGetValue(index, out var section))
                AppendRtfSection(sb, section, fonts, colors, documentName);

            // RTF tables are paragraphs marked \intbl and terminated by \row,
            // which is the same shape the document model uses.
            var region = TableRegions.At(regions, index);
            if (region != null)
            {
                AppendRtfTable(sb, document, region, fonts, colors, document.SectionOf(index).Setup.ContentWidth);
                index = region.LastParagraph;
                continue;
            }

            var paragraph = document.Paragraphs[index];
            var pf = paragraph.Format;
            var marker = markers[index];

            // A table of contents: the TOC field, with its entries as the result.
            if (paragraph.Runs.FirstOrDefault(r => r.IsToc) is { Toc: { } toc } tocRun)
            {
                AppendRtfContents(sb, document, toc, headingPages, tocRun.Format, fonts, colors, document.SectionOf(index).Setup.ContentWidth);
                if (endsAt.Contains(index)) sb.AppendLine(@"\pard\sect");
                continue;
            }

            // A bibliography (Phase 58): the BIBLIOGRAPHY field, an entry a paragraph as its result.
            if (paragraph.Runs.FirstOrDefault(r => r.IsBibliography) is { } bibliographyRun)
            {
                var bf = bibliographyRun.Format;
                AppendRtfBibliography(sb, document, $@"\f{Math.Max(0, fonts.IndexOf(bf.FontFamily))}\fs{(int)Math.Round(bf.FontSize * 2)}");
                if (endsAt.Contains(index)) sb.AppendLine(@"\pard\sect");
                continue;
            }

            // An index: the INDEX field, an entry a paragraph as its result; in columns, inside section breaks as Word has it.
            if (paragraph.Runs.FirstOrDefault(r => r.IsIndex) is { Index: { } indexContent } indexRun)
            {
                AppendRtfIndex(sb, document, indexContent, indexRun.Format, fonts, colors, document.SectionOf(index));
                if (endsAt.Contains(index)) sb.AppendLine(@"\pard\sect");
                continue;
            }

            // A stat block: the creature whole for #Writer, its lines for everyone.
            if (paragraph.Runs.FirstOrDefault(r => r.IsStatBlock) is { StatBlock: { } statBlock } statRun)
            {
                AppendRtfStatBlock(sb, statBlock, statRun.Format, fonts, colors);
                if (endsAt.Contains(index)) sb.AppendLine(@"\pard\sect");
                continue;
            }

            // A drop cap (Phase 48): the letter in its frame paragraph first, the paragraph written after without it.
            if (HasDropCap(paragraph)) { AppendRtfDropCap(sb, paragraph, fonts, colors); paragraph = WithoutFirstLetter(paragraph); }

            sb.Append(@"\pard");

            // Its style, and a heading's outline level, so other readers see a heading.
            var styled = document.Styles.Contains(pf.StyleName ?? "") ? document.Styles.Get(pf.StyleName) : null;
            if (styled != null && styleNumbers.TryGetValue(styled.Name, out var styleNumber) && styleNumber > 0)
                sb.Append($@"\s{styleNumber}");
            // The Title has none, as in the style sheet and in DOCX, or Word's table of contents lists it.
            if (pf.StyleName != "Title" && DocumentOutline.LevelOf(document, paragraph) is > 0 and var outline) sb.Append($@"\outlinelevel{outline - 1}");

            // Keep with next, keep lines together.
            if (pf.KeepWithNext && !pf.InTable) sb.Append(@"\keepn");
            if (pf.KeepTogether && !pf.InTable) sb.Append(@"\keep");
            if (pf.Frame is { } frame && !pf.InTable) RtfFrame(sb, frame);   // a frame (Phase 60)
            if (pf.SuppressLineNumbers) sb.Append(@"\noline");
            if (pf.NoHyphenation) sb.Append(@"\hyphpar0");

            // Widow/orphan control: RTF's default is off, so it is said either way, as Word does.
            sb.Append(pf.WidowControl ? @"\widctlpar" : @"\nowidctlpar");

            // A page or column break before the paragraph: the break character
            // first, ahead of any list marker, so the whole item moves.
            // Not one at the top of a section's new page, which #Writer ignores and Word would obey (Sections.RedundantBreaks).
            var redundant = _redundantBreaks?.Contains(paragraph) == true;
            if (pf.BreakBefore == BreakKind.Page && !redundant) sb.Append(@"\page");
            else if (pf.BreakBefore == BreakKind.Column && !redundant) sb.Append(@"\column");

            sb.Append(pf.Alignment switch
            {
                ParagraphAlignment.Center => @"\qc",
                ParagraphAlignment.Right => @"\qr",
                ParagraphAlignment.Justify => @"\qj",
                _ => @"\ql",
            });

            // A list item: its \ls and level from the list tables (Phase 46), and
            // its marker as \listtext for readers that know no list tables.
            if (marker.Length > 0)
            {
                AppendRtfListItem(sb, paragraph, marker);
            }
            else if (pf.IndentLeft > 0)
            {
                sb.Append($@"\li{(int)Math.Round(pf.IndentLeft * 20)}");
            }

            else if (styled?.Paragraph.IndentLeft > 0)
            {
                sb.Append(@"\li0");   // none, where the style has some
            }

            if (pf.IndentRight > 0 || styled?.Paragraph.IndentRight > 0) sb.Append($@"\ri{(int)Math.Round(pf.IndentRight * 20)}");

            // A list item's first-line indent is the hanging indent set above.
            if (marker.Length == 0 && Math.Abs(pf.FirstLineIndent) > 0.01)
                sb.Append($@"\fi{(int)Math.Round(pf.FirstLineIndent * 20)}");
            if (pf.SpaceBefore > 0 || styled?.Paragraph.SpaceBefore > 0) sb.Append($@"\sb{(int)Math.Round(pf.SpaceBefore * 20)}");
            if (pf.SpaceAfter > 0 || styled?.Paragraph.SpaceAfter > 0) sb.Append($@"\sa{(int)Math.Round(pf.SpaceAfter * 20)}");
            sb.Append(RtfBox(pf.Box, colors));
            // At least is a positive \sl in twips, exactly a negative one; a multiple is in 240ths of a line.
            if (pf.LineRule != LineSpacingRule.Multiple && pf.LinePoints > 0)
                sb.Append($@"\sl{(pf.LineRule == LineSpacingRule.Exactly ? -1 : 1) * (int)Math.Round(pf.LinePoints * 20)}\slmult0");
            else if (Math.Abs(pf.LineSpacing - 1.0) > 0.001)
                sb.Append($@"\sl{(int)Math.Round(pf.LineSpacing * 240)}\slmult1");
            sb.Append(RtfTabs(pf.Tabs));

            // A heading a table of contents links to is bookmarked.
            bookmarks.TryGetValue(index, out var bookmark);
            if (bookmark != null) sb.Append(@"{\*\bkmkstart ").Append(bookmark).Append('}');

            string? link = null;
            foreach (var run in paragraph.Runs)
            {
                RtfLink(sb, ref link, run.Format.Link);

                // Where comments begin and end, before whatever the run is.
                sb.Append(RtfReviewBefore(run.Format));

                if (run.Note != null)
                {
                    AppendRtfNote(sb, run, fonts, colors);
                    continue;
                }
                if (run.Equation != null)
                {
                    AppendRtfEquation(sb, run);
                    continue;
                }

                if (run.IndexMark is { } mark)
                {
                    sb.Append(RtfIndexMark(mark));
                    continue;
                }

                if (run.Image is { } picture)
                {
                    AppendRtfPicture(sb, picture);
                    continue;
                }

                var f = LinkStyled(run.Format);
                var (words, field) = RtfCrossRef(sb, paragraph, run);

                if (f.Revision != null) sb.Append('{');   // a change ends only with its group
                sb.Append(@"\plain");
                sb.Append(RtfRevision(f.Revision, _rtfAuthors));
                sb.Append($@"\f{fonts.IndexOf(f.FontFamily)}");
                sb.Append($@"\fs{(int)Math.Round(f.FontSize * 2)}");   // half-points
                sb.Append($@"\cf{colors.IndexOf(InkOf(f)) + 1}");      // colortbl is 1-based

                // Off where the style has it on, so a style-reading reader keeps it off.
                if (f.Bold) sb.Append(@"\b");
                else if (styled?.Character.Bold == true) sb.Append(@"\b0");
                if (f.Italic) sb.Append(@"\i");
                else if (styled?.Character.Italic == true) sb.Append(@"\i0");
                if (f.Underline) sb.Append(RtfUnderline(f, c => colors.IndexOf(c) + 1));
                if (f.Strikethrough) sb.Append(@"\strike");
                sb.Append(RtfLettering(f));
                if (!string.IsNullOrEmpty(f.Highlight))
                    sb.Append($@"\highlight{colors.IndexOf(f.Highlight) + 1}");

                sb.Append(' ');
                sb.Append(RtfRunText(words ?? run.Text, f));
                if (f.Revision != null) sb.Append('}');
                if (field) sb.Append("}}}");
            }
            RtfLink(sb, ref link, null);

            if (bookmark != null) sb.Append(@"{\*\bkmkend ").Append(bookmark).Append('}');

            // Comments open at the end close in the last paragraph, not one of their own after it.
            if (index == document.Paragraphs.Count - 1 && _rtfReview != null) sb.Append(_rtfReview.CloseAll());

            // A section's last paragraph mark is its break: \sect in place of \par, as Word writes it.
            if (index == document.Paragraphs.Count - 1 && !closingMark) continue;
            sb.AppendLine(RtfPar(paragraph, endsAt.Contains(index) ? @"\sect" : @"\par"));
        }

        if (_rtfReview != null) sb.Append(_rtfReview.CloseAll());
        _rtfReview = null;
        _rtfPlaces = null;
        _crossRefWords = null;
        _sequenceCounts = null;
        _dateProperties = null;
        _indexPages = null;
        _rtfLists = null;
        _rtfSheet = null;
        sb.Append('}');
        return sb.ToString();
    }

    private static int Twip(double points) => (int)Math.Round(points * 20);

    /// <summary>
    /// A section's opening: \sectd, how it begins, its page, whether its first
    /// page leaves the header and footer off, and the header and footer
    /// themselves. A linked one is not written — a section without one uses
    /// the previous section's — and an unlinked empty one is written empty,
    /// so it is not inherited.
    /// </summary>
    /// <param name="continued">
    /// The part of a section after (or inside) an index set in columns: it
    /// carries straight on, with no header, footer or page restart of its own,
    /// in <paramref name="columns"/> when given.
    /// </param>
    /// <summary>No section of the RTF being written has a header or footer.</summary>
    [ThreadStatic] private static bool _rtfBare;

    private static void AppendRtfSection(
        StringBuilder sb, SectionRegion section, List<string> fonts, List<string> colors, string documentName,
        bool continued = false, int? columns = null)
    {
        var page = section.Setup.Sanitized();
        if (columns is { } count) page = page with { Columns = count, ColumnSpacing = 36, ColumnShares = null };
        sb.Append(@"\sectd");
        sb.Append(continued ? @"\sbknone" : section.Index == 0 ? @"\sbkpage" : section.Start switch
        {
            SectionStart.Continuous => @"\sbknone",
            SectionStart.OddPage => @"\sbkodd",
            SectionStart.EvenPage => @"\sbkeven",
            _ => @"\sbkpage",
        });
        sb.Append($@"\pgwsxn{Twip(page.PageWidth)}\pghsxn{Twip(page.PageHeight)}");
        sb.Append($@"\marglsxn{Twip(page.MarginLeft)}\margrsxn{Twip(page.MarginRight)}\margtsxn{Twip(page.MarginTop)}\margbsxn{Twip(page.MarginBottom)}");
        if (page.Orientation == PageOrientation.Landscape) sb.Append(@"\lndscpsxn");
        if (page.Columns > 1) sb.Append($@"\cols{page.Columns}\colsx{Twip(page.ColumnSpacing)}");
        if (page.Columns > 1 && page.LineBetween) sb.Append(@"\linebetcol");
        if (page.HasUnequalColumns)
        {
            // Unequal widths: each column numbered, with its width and the gap to its right.
            var widths = page.ColumnWidths();
            for (var c = 0; c < widths.Length; c++)
                sb.Append($@"\colno{c + 1}\colw{Twip(widths[c])}" + (c < widths.Length - 1 ? $@"\colsr{Twip(page.ColumnSpacing)}" : ""));
        }
        if (section.Format.PageNumberStart is { } start && !continued) sb.Append($@"\pgnrestart\pgnstarts{start}");
        // Line numbers (Phase 54), as Word's RTF has them: \linemod, \linex, \linestarts, and when they restart.
        if (section.Format.LineNumbers?.Sanitized() is { } lines && !continued)
        {
            sb.Append($@"\linemod{lines.CountBy}");
            if (lines.Distance > 0) sb.Append($@"\linex{Twip(lines.Distance)}");
            sb.Append($@"\linestarts{lines.Start}");
            sb.Append(lines.Restart switch { LineNumberRestart.Continuous => @"\linecont", LineNumberRestart.EachSection => @"\linerestart", _ => @"\lineppage" });
        }
        if (section.Format.PageBorder is { } pageBorder && !continued)
            sb.Append(RtfPageBorder(pageBorder).Replace("{BORDERCOLOUR}", (Math.Max(0, colors.IndexOf(pageBorder.Colour)) + 1).ToString(CultureInfo.InvariantCulture)));
        sb.Append(section.Format.PageNumberFormat switch
        {
            PageNumberFormat.LowerRoman => @"\pgnlcrm",
            PageNumberFormat.UpperRoman => @"\pgnucrm",
            PageNumberFormat.LowerLetter => @"\pgnlcltr",
            PageNumberFormat.UpperLetter => @"\pgnucltr",
            _ => "",
        });

        if (continued)
        {
            sb.AppendLine();
            return;
        }

        // \titlepg makes the section's first page use its own furniture: \headerf and \footerf, empty or not.
        if (section.HeaderFirstDiffers || section.FooterFirstDiffers)
            sb.Append(@"\titlepg");

        // A watermark (Phase 53) goes in each of the section's headers, as Word's does.
        void Part(string control, PageFurniture furniture, bool linked)
        {
            if (section.Index > 0 && (linked || _rtfBare)) return;   // none at all where no section has any (_rtfBare)
            var shape = control.StartsWith(@"\header", StringComparison.Ordinal) && section.Format.Watermark is { } mark ? RtfWatermark(mark, page) : "";
            if (!furniture.IsEmpty) AppendRtfFurniture(sb, control, furniture, fonts, colors, documentName, page.ContentWidth, shape);
            else if (section.Index > 0 || shape.Length > 0) sb.Append('{').Append(control).Append(@"\pard\plain ").Append(shape).Append(@"\par}");
        }

        // With odd and even pages (Phase 47, \facingp in the document), odd pages' are \headerr, even pages' \headerl.
        var oddEven = section.Format.OddEven;
        Part(oddEven ? @"\headerr" : @"\header", section.Header with { ShowOnFirstPage = true }, section.Format.HeaderLinked);
        Part(oddEven ? @"\footerr" : @"\footer", section.Footer with { ShowOnFirstPage = true }, section.Format.FooterLinked);
        if (oddEven)
        {
            Part(@"\headerl", section.EvenHeader, section.Format.HeaderLinked);
            Part(@"\footerl", section.EvenFooter, section.Format.FooterLinked);
        }
        if (section.Format.DifferentFirst)
        {
            Part(@"\headerf", section.FirstHeader, section.Format.HeaderLinked);
            Part(@"\footerf", section.FirstFooter, section.Format.FooterLinked);
        }
        sb.AppendLine();
    }

    /// <summary>
    /// A header or footer group. Slots are separated by centre and right tab
    /// stops, and {page}/{pages} become \chpgn and a NUMPAGES field so readers
    /// keep them live.
    /// </summary>
    private static void AppendRtfFurniture(
        StringBuilder sb, string control, PageFurniture furniture,
        List<string> fonts, List<string> colors, string documentName, double contentWidth, string watermark = "")
    {
        if (furniture.IsEmpty) return;
        var format = furniture.Format;
        var context = new PageFieldContext(1, 1, documentName, DateTime.Now);

        sb.Append('{').Append(control);
        sb.Append(@"\pard\plain");
        sb.Append($@"\tqc\tx{(int)Math.Round(contentWidth / 2 * 20)}");
        sb.Append($@"\tqr\tx{(int)Math.Round(contentWidth * 20)}");
        sb.Append($@"\f{Math.Max(0, fonts.IndexOf(format.FontFamily))}");
        sb.Append($@"\fs{(int)Math.Round(format.FontSize * 2)}");
        sb.Append($@"\cf{Math.Max(0, colors.IndexOf(InkOf(format))) + 1} ");
        sb.Append(watermark);

        Slot(furniture.Left);
        sb.Append(@"\tab ");
        Slot(furniture.Center);
        sb.Append(@"\tab ");
        Slot(furniture.Right);

        sb.AppendLine(@"\par}");

        void Slot(string template)
        {
            if (string.IsNullOrEmpty(template)) return;

            var index = 0;
            while (index < template.Length)
            {
                var open = template.IndexOf('{', index);
                if (open < 0)
                {
                    sb.Append(EscapeRtf(PageFields.Expand(template[index..], context)));
                    break;
                }

                if (open > index)
                    sb.Append(EscapeRtf(PageFields.Expand(template[index..open], context)));

                var close = template.IndexOf('}', open);
                if (close < 0) { sb.Append(EscapeRtf(template[open..])); break; }

                var token = template.Substring(open, close - open + 1).ToLowerInvariant();

                if (token == PageFields.Page)
                {
                    sb.Append(@"\chpgn ");
                }
                else if (token == PageFields.PageCount)
                {
                    sb.Append(@"{\field{\*\fldinst NUMPAGES }{\fldrslt 1}}");
                }
                else
                {
                    sb.Append(EscapeRtf(PageFields.Expand(token, context)));
                }

                index = close + 1;
            }
        }
    }

    /// <summary>
    /// Writes one table. RTF has no cell containers: each row declares its
    /// column edges with \cellx, then the cell contents follow, each ended by
    /// \cell, and \row closes the row.
    ///
    /// A table nested in a cell is written as Word writes one: its paragraphs
    /// marked \itapN with their level, its cells ended by \nestcell, and each
    /// row's definition after its cells, in a paragraph of its own level
    /// holding {\*\nesttableprops ...\nestrow}, with empty {\nonesttables}
    /// paragraphs for readers that know nothing of nesting.
    /// </summary>
    private static void AppendRtfTable(
        StringBuilder sb, TextDocument document, TableRegion region,
        List<string> fonts, List<string> colors, double contentWidth)
    {
        AppendRtfTableAt(sb, document, region, fonts, colors, contentWidth);
        sb.Append(@"\pard");
    }

    private static void AppendRtfTableAt(
        StringBuilder sb, TextDocument document, TableRegion region,
        List<string> fonts, List<string> colors, double contentWidth)
    {
        var markers = document.ListMarkers();   // a list item in a cell is marked as one
        var format = region.Format;
        var widths = format.ResolveWidths(contentWidth);
        var padding = (int)Math.Round(format.CellPadding * 20);
        var vertical = (int)Math.Round(format.VerticalPadding * 20);
        var level = region.Depth + 1;   // RTF's \itap: 1 for the body's table
        var nested = TableRegions.InnerTables(document.Paragraphs, region);

        var borderColorIndex = colors.IndexOf(format.BorderColor) + 1;
        if (borderColorIndex <= 0) borderColorIndex = 1;

        // A styled table (Phase 61.2): each cell as its style draws it, and the style named for #Writer to read back.
        var style = TableStyles.Find(format.StyleName, document.TableStyles);
        if (style != null && level == 1)
        {
            var look = format.ShownLook;
            sb.Append(@"{\*\swtablestyle ").Append(EscapeRtf(style.Name)).Append(';')
              .Append(look.HeaderRow ? 'h' : '-').Append(look.TotalRow ? 't' : '-').Append(look.BandedRows ? 'r' : '-')
              .Append(look.FirstColumn ? 'f' : '-').Append(look.LastColumn ? 'l' : '-').Append(look.BandedColumns ? 'c' : '-').Append('}');
        }
        string RtfEdge(string side, StyleBorder border)
        {
            if (!border.Shown) return side + @"\brdrnil";
            var colour = colors.IndexOf(border.Colour) + 1;
            return side + (border.Kind switch { BorderStyle.Double => @"\brdrdb", BorderStyle.Dotted => @"\brdrdot", BorderStyle.Dashed => @"\brdrdash", _ => @"\brdrs" }) +
                   @"\brdrw" + (int)Math.Round(border.Width * 20) + (colour > 0 ? @"\brdrcf" + colour : "");
        }

        for (var row = 0; row < region.RowCount; row++)
        {
            // The cells this row actually emits. Across, a merge is one wider
            // cell — which is how Word itself writes it, rather than the
            // \clmgf/\clmrg pair readers handle unevenly. Down, every row it
            // covers gets a cell: \clvmgf to start the merge, \clvmrg after.
            var emitted = new List<TableCellRef>();
            for (var column = 0; column < region.ColumnCount; column++)
            {
                var owner = region.CellAt(row, column)!;
                if (owner.Column == column) emitted.Add(owner);
            }

            // The row's definition: before its cells at the top level, after
            // them (in \nesttableprops) for a nested table.
            var definition = new StringBuilder();
            definition.Append(@"\trowd\trgaph").Append(padding).Append(@"\trleft0")
                      .Append(@"\trpaddt").Append(vertical).Append(@"\trpaddb").Append(vertical).Append(@"\trpaddft3\trpaddfb3");
            if (format.IsHeaderRow(row)) definition.Append(@"\trhdr");
            // Its height (Phase 60): RTF's rule is #Writer's, positive at least, negative exactly.
            if (Math.Abs(format.RowHeightOf(row)) >= 0.05)
                definition.Append(@"\trkeep\trrh").Append((int)Math.Round(format.RowHeightOf(row) * 20));
            // How its columns are fitted (Phase 61): Word's AutoFit on, with auto cells,
            // for the contents; 100% of the text for the window; off, for fixed.
            definition.Append(format.Fit switch
            {
                TableFit.Contents => @"\trftsWidth1\trautofit1",
                TableFit.Window => @"\trftsWidth2\trwWidth5000\trautofit1",
                _ => @"\trautofit0",
            });

            // Column edges are cumulative offsets from the left margin.
            var edge = 0.0;
            foreach (var owner in emitted)
            {
                for (var column = owner.Column; column <= owner.LastColumn; column++)
                    edge += widths[Math.Min(column, widths.Count - 1)];

                if (owner.RowSpan > 1)
                    definition.Append(owner.Row == row ? @"\clvmgf" : @"\clvmrg");

                if (style != null)
                {
                    var look = TableStyles.LookOf(style, format.ShownLook, region.RowCount, region.ColumnCount, owner);
                    definition.Append(RtfEdge(@"\clbrdrt", look.Top)).Append(RtfEdge(@"\clbrdrl", look.Left))
                              .Append(RtfEdge(@"\clbrdrb", look.Bottom)).Append(RtfEdge(@"\clbrdrr", look.Right));
                    if (look.Fill is { } fill && colors.IndexOf(fill) + 1 is > 0 and var shade) definition.Append(@"\clcbpat").Append(shade);
                }
                else if (format.BorderWidth > 0)
                {
                    var thickness = (int)Math.Round(format.BorderWidth * 20);
                    foreach (var side in new[] { @"\clbrdrt", @"\clbrdrl", @"\clbrdrb", @"\clbrdrr" })
                        definition.Append(side).Append(@"\brdrs\brdrw").Append(thickness)
                                  .Append(@"\brdrcf").Append(borderColorIndex);
                }

                if (style == null && format.IsHeaderRow(owner.Row) && !string.IsNullOrEmpty(format.HeaderShading))
                {
                    var shade = colors.IndexOf(format.HeaderShading) + 1;
                    if (shade > 0) definition.Append(@"\clcbpat").Append(shade);
                }

                // A cell of a table fitted to its contents is auto, as Word writes it.
                if (format.Fit == TableFit.Contents) definition.Append(@"\clftsWidth1");
                definition.Append(@"\cellx").Append((int)Math.Round(edge * 20));
            }

            if (level == 1) sb.Append(definition);

            var paragraphStart = level == 1 ? @"\pard\intbl" : $@"\pard\intbl\itap{level}";
            foreach (var owner in emitted)
            {
                // A continuing cell of a vertical merge is empty; the text is in the first.
                IReadOnlyList<int> paragraphs = owner.Row == row
                    ? region.Cell(owner.Row, owner.Column)
                    : Array.Empty<int>();

                // Its own paragraphs, each ended by \par but the last, which
                // the cell's end closes; a nested table in place, after which
                // the cell needs a paragraph of its own level to end on.
                var spanWidth = 0.0;
                for (var c = owner.Column; c <= owner.LastColumn; c++) spanWidth += widths[Math.Min(c, widths.Count - 1)];

                var open = false;   // a paragraph of this level has been started and not ended
                var last = -1;      // and which
                for (var k = 0; k < paragraphs.Count; k++)
                {
                    var index = paragraphs[k];
                    if (nested.FirstOrDefault(t => t.Contains(index)) is { } inner)
                    {
                        if (open) { sb.Append(RtfPar(document.Paragraphs[last], @"\par ")); open = false; }
                        AppendRtfTableAt(sb, document, inner, fonts, colors, Math.Max(36, spanWidth - 2 * format.CellPadding));
                        while (k + 1 < paragraphs.Count && inner.Contains(paragraphs[k + 1])) k++;
                        if (level == 1) sb.Append(definition);   // Word restates the top row after a nested table
                        continue;
                    }

                    if (open) sb.Append(RtfPar(document.Paragraphs[last], @"\par "));
                    sb.Append(paragraphStart);
                    // A list item in a cell, marked as one in the body is (Phase 35).
                    if (markers[index].Length > 0) AppendRtfListItem(sb, document.Paragraphs[index], markers[index]);
                    sb.Append(RtfTabs(document.Paragraphs[index].Format.Tabs));
                    AppendRtfRuns(sb, document.Paragraphs[index], fonts, colors);
                    open = true;
                    last = index;
                }

                if (!open) sb.Append(paragraphStart).Append(' ');
                sb.Append(level == 1 ? @"\cell" : @"\nestcell{\nonesttables\par }");
            }

            // Word wants a nested row's definition in a paragraph of its own
            // level, and the top row's definition again before \row, the
            // nested definitions having come between.
            if (level == 1) sb.Append(nested.Count > 0 ? definition.ToString() : "").AppendLine(@"\row");
            else sb.Append(paragraphStart).Append(@"{{\*\nesttableprops").Append(definition)
                   .Append(@"\nestrow}{\nonesttables\par }}").AppendLine();
        }
    }
    /// <summary>Writes a paragraph's runs with their formatting, without the paragraph reset.</summary>
    private static void AppendRtfRuns(
        StringBuilder sb, SharpWriter.Model.Paragraph paragraph,
        List<string> fonts, List<string> colors)
    {
        string? link = null;
        foreach (var run in paragraph.Runs)
        {
            RtfLink(sb, ref link, run.Format.Link);
            sb.Append(RtfReviewBefore(run.Format));

            if (run.Note != null)
            {
                AppendRtfNote(sb, run, fonts, colors);
                continue;
            }
            if (run.Equation != null)
            {
                AppendRtfEquation(sb, run);
                continue;
            }

            if (run.IndexMark is { } mark)
            {
                sb.Append(RtfIndexMark(mark));
                continue;
            }

            if (run.Image is { } picture)
            {
                AppendRtfPicture(sb, picture);
                continue;
            }

            var f = LinkStyled(run.Format);
            var (words, field) = RtfCrossRef(sb, paragraph, run);

            if (f.Revision != null) sb.Append('{');   // a change ends only with its group
            sb.Append(@"\plain");
            sb.Append(RtfRevision(f.Revision, _rtfAuthors));
            // Word reads a bare \intbl as the body's table: restate a nested level.
            if (paragraph.Format.InTable) sb.Append(@"\intbl");
            if (paragraph.Format.TableDepth > 1) sb.Append(@"\itap").Append(paragraph.Format.TableDepth);
            sb.Append($@"\f{Math.Max(0, fonts.IndexOf(f.FontFamily))}");
            sb.Append($@"\fs{(int)Math.Round(f.FontSize * 2)}");
            sb.Append($@"\cf{Math.Max(0, colors.IndexOf(InkOf(f))) + 1}");

            if (f.Bold) sb.Append(@"\b");
            if (f.Italic) sb.Append(@"\i");
            if (f.Underline) sb.Append(RtfUnderline(f, c => Math.Max(0, colors.IndexOf(c)) + 1));
            if (f.Strikethrough) sb.Append(@"\strike");
            sb.Append(RtfLettering(f));
            if (!string.IsNullOrEmpty(f.Highlight) && colors.IndexOf(f.Highlight) is >= 0 and var shade)
                sb.Append($@"\highlight{shade + 1}");

            sb.Append(' ');
            sb.Append(RtfRunText(words ?? run.Text, f));
            if (f.Revision != null) sb.Append('}');
            if (field) sb.Append("}}}");
        }
        RtfLink(sb, ref link, null);
    }

    /// <summary>
    /// A cross-reference's words, and Word's REF or PAGEREF field opened round
    /// them when it has a heading to go to (and is not tracked): the caller
    /// closes it after the run. Null words for any other run.
    /// </summary>
    private static (string? Words, bool Field) RtfCrossRef(StringBuilder sb, SharpWriter.Model.Paragraph paragraph, SharpWriter.Model.Run run)
    {
        // A caption's number: Word's SEQ field, its result the number.
        if (run.Sequence is { } sequence)
        {
            sb.Append(@"{\field{\*\fldinst {").Append(EscapeRtf(sequence.FieldInstruction)).Append(@"}}{\fldrslt {");
            return (NextSequence(sequence), true);
        }        // A date field (Phase 52): Word's DATE and the rest, its result the date it shows now.
        if (run.DateField is { } date)
        {
            sb.Append(@"{\field{\*\fldinst {").Append(EscapeRtf(date.FieldInstruction + MergeFormat)).Append(@"}}{\fldrslt {");
            return (DateFields.Shown(date, _dateProperties), true);
        }
        // A citation (Phase 58): Word's CITATION, its result what it shows; tracked, its words.
        if (run.Citation is { } citation)
        {
            if (run.Format.Revision != null) return (CitationWords(citation), false);
            sb.Append(@"{\field{\*\fldinst {").Append(EscapeRtf(" " + Citations.FieldInstruction(citation))).Append(@"}}{\fldrslt {");
            return (CitationWords(citation), true);
        }
        if (run.CrossRef is not { } reference) return (null, false);
        var words = _crossRefWords?.Invoke(paragraph, reference) ?? CrossReferences.Missing;
        if (run.Format.Revision != null || _rtfPlaces?.Invoke(reference.Address) is not { } bookmark) return (words, false);
        sb.Append(@"{\field{\*\fldinst {").Append(EscapeRtf(CrossReferences.FieldInstruction(reference.Kind, bookmark))).Append(@"}}{\fldrslt {");
        return (words, true);
    }

    /// <summary>
    /// A link is a HYPERLINK field, its runs the field's result, as Word writes
    /// it: closes the one open, if the address changes, and opens the next.
    /// </summary>
    private static void RtfLink(StringBuilder sb, ref string? open, string? address)
    {
        if (address == open) return;
        if (open != null) sb.Append("}}}");
        if (address != null)
        {
            // A place in the document: Word's \l to the heading's bookmark.
            var instruction = Hyperlinks.IsInternal(address)
                ? _rtfPlaces?.Invoke(address) is { } bookmark ? Hyperlinks.BookmarkFieldInstruction(bookmark) : null
                : Hyperlinks.FieldInstruction(address);
            if (instruction == null) { open = null; return; }
            sb.Append(@"{\field{\*\fldinst {").Append(EscapeRtf(instruction)).Append(@"}}{\fldrslt {");
        }
        open = address;
    }

    /// <summary>
    /// A link's text as it looks, for formats that take only direct formatting
    /// (RTF; Markdown and LaTeX style links themselves): underlined, and in
    /// the link colour unless it has its own. Anything else as it is.
    /// </summary>
    internal static CharacterFormat LinkStyled(CharacterFormat f) =>
        f.Link == null ? f : f with { Underline = true, Foreground = f.Foreground.Length > 0 ? f.Foreground : DocumentEditor.LinkColour };

    /// <summary>
    /// A picture: in the line, as a \pict group; floated, as a shape that
    /// carries the same \pict and says where it sits and how text wraps round
    /// it — with the inline picture again as the result shown by readers that
    /// do not know shapes.
    /// </summary>
    /// <summary>
    /// An equation in RTF: a picture of it, which any reader shows, after its
    /// LaTeX in an ignorable {\*\swequation} group that #Writer reads back as
    /// the equation in place of the picture. Word's own RTF maths ({\mmath})
    /// is not written.
    /// </summary>
    /// <summary>
    /// A note as Word writes one: its number in the text ({\super\chftn}), then
    /// {\footnote ...} holding its own paragraphs, which start with the number
    /// again; \ftnalt makes it an endnote.
    /// </summary>
    private static void AppendRtfNote(StringBuilder sb, SharpWriter.Model.Run run, List<string> fonts, List<string> colors)
    {
        var note = run.Note!;
        var size = (int)Math.Round(run.Format.FontSize * 2);
        sb.Append($@"{{\plain\fs{size}\super\chftn}}");
        sb.Append(note.Kind == NoteKind.Endnote ? @"{\footnote\ftnalt" : @"{\footnote");
        // The body's open comments are not the note's.
        var review = _rtfReview;
        _rtfReview = null;
        for (var k = 0; k < note.Paragraphs.Count; k++)
        {
            var paragraph = note.Paragraphs[k];
            var noteSize = (int)Math.Round((paragraph.Runs.FirstOrDefault()?.Format.FontSize ?? run.Format.FontSize) * 2);
            sb.Append(@"\pard\plain ");
            if (k == 0) sb.Append($@"{{\plain\fs{noteSize}\super\chftn}} ");
            AppendRtfRuns(sb, paragraph.WithFormat(ParagraphFormat.Default), fonts, colors);
            if (k < note.Paragraphs.Count - 1) sb.Append(@"\par");
        }
        _rtfReview = review;
        sb.Append('}');
    }

    private static void AppendRtfEquation(StringBuilder sb, SharpWriter.Model.Run run)
    {
        var equation = run.Equation!;
        sb.Append(@"{\*\swequation").Append(equation.Display ? @"\swdisplay " : " ").Append(EscapeRtf(equation.Latex)).Append('}');

        var picture = EquationAsPicture(run);
        if (picture.Image is { } image) AppendRtfPicture(sb, image);
        else sb.Append(@"\plain ").Append(EscapeRtf(picture.Text));
    }

    private static void AppendRtfPicture(StringBuilder sb, ImageContent image)
    {
        var picture = RtfPict(image);
        if (picture == null) return;

        if (!image.IsFloating)
        {
            sb.Append(picture);
            return;
        }

        var left = image.Wrap == ImageWrap.Left;
        var widthTwips = (int)Math.Round(image.Width * 20);
        var heightTwips = (int)Math.Round(image.Height * 20);
        var gutterEmu = (long)Math.Round(ImageContent.FloatGutter * 12700);

        void Property(string name, string value) =>
            sb.Append(@"{\sp{\sn ").Append(name).Append(@"}{\sv ").Append(value).Append("}}");

        // Positioned against the column and the anchor paragraph, wrapped
        // with text on its open side only (\shpwrk2 for a left float, 1 for a
        // right one) — the same float the DOCX export writes as a wp:anchor.
        sb.Append(@"{\shp{\*\shpinst");
        sb.Append($@"\shpleft0\shptop0\shpright{widthTwips}\shpbottom{heightTwips}");
        // \shpwr2 is square, 4 tight and 5 through.
        var wrap = image.WrapStyle switch { ImageWrapStyle.Tight => 4, ImageWrapStyle.Through => 5, _ => 2 };
        sb.Append($@"\shpfhdr0\shpbxcolumn\shpbxignore\shpbypara\shpbyignore\shpwr{wrap}\shpwrk{(left ? 2 : 1)}\shpfblwtxt0\shpz0\shplid1025");
        Property("shapeType", "75");                       // a picture frame
        Property("posh", left ? "1" : "3");                // aligned left or right...
        Property("posrelh", "2");                          // ...within the column
        Property("posv", "0");
        Property("posrelv", "2");                          // from the anchor paragraph
        Property(left ? "dxWrapDistRight" : "dxWrapDistLeft", gutterEmu.ToString(CultureInfo.InvariantCulture));
        Property(left ? "dxWrapDistLeft" : "dxWrapDistRight", "0");
        Property("fLayoutInCell", "1");
        Property("fBehindDocument", "0");
        if (image.WrapStyle != ImageWrapStyle.Square)
        {
            var points = WrapPolygon(image);
            Property("pWrapPolygonVertices",
                $"8;{points.Count};" + string.Join(";", points.Select(p => $"({p.X},{p.Y})")));
        }
        Property("pib", picture);
        sb.Append('}');
        sb.Append(@"{\shprslt ").Append(picture).Append('}');
        sb.Append('}');
    }

    /// <summary>
    /// A floated picture's wrap polygon in Word's 21600-unit square: down the
    /// side the text is on, following the outline, and back up the other — the
    /// rectangle for a picture with no outline. What tight and through
    /// wrapping need in DOCX (wp:wrapPolygon) and RTF (pWrapPolygonVertices).
    /// </summary>
    private static List<(long X, long Y)> WrapPolygon(ImageContent image)
    {
        const long full = 21600;
        var outline = ImageOutline.Of(image);
        if (outline == null)
            return new() { (0, 0), (0, full), (full, full), (full, 0), (0, 0) };

        const int samples = 24;
        var right = new List<(long, long)>();
        var left = new List<(long, long)>();
        for (var i = 0; i <= samples; i++)
        {
            var top = Math.Max(0, (i - 0.5) / samples);
            var foot = Math.Min(1, (i + 0.5) / samples);
            var y = (long)Math.Round(full * i / (double)samples);
            if (outline.Extent(top, foot) is not { } extent) continue;
            left.Add(((long)Math.Round(extent.From * full), y));
            right.Add(((long)Math.Round(extent.To * full), y));
        }

        if (left.Count == 0) return new() { (0, 0), (0, full), (full, full), (full, 0), (0, 0) };

        var polygon = new List<(long X, long Y)>(left);
        right.Reverse();
        polygon.AddRange(right);
        polygon.Add(polygon[0]);
        return polygon;
    }

    /// <summary>The wrap element of a floated picture's wp:anchor: square, or tight or through with its polygon.</summary>
    private static OpenXmlElement DocxWrap(ImageContent image, bool left)
    {
        var side = left
            ? DocumentFormat.OpenXml.Drawing.Wordprocessing.WrapTextValues.Right
            : DocumentFormat.OpenXml.Drawing.Wordprocessing.WrapTextValues.Left;

        if (image.WrapStyle == ImageWrapStyle.Square)
            return new DocumentFormat.OpenXml.Drawing.Wordprocessing.WrapSquare { WrapText = side };

        var points = WrapPolygon(image);
        var polygon = new DocumentFormat.OpenXml.Drawing.Wordprocessing.WrapPolygon { Edited = false };
        polygon.Append(new DocumentFormat.OpenXml.Drawing.Wordprocessing.StartPoint { X = points[0].X, Y = points[0].Y });
        foreach (var (x, y) in points.Skip(1))
            polygon.Append(new DocumentFormat.OpenXml.Drawing.Wordprocessing.LineTo { X = x, Y = y });

        return image.WrapStyle == ImageWrapStyle.Through
            ? new DocumentFormat.OpenXml.Drawing.Wordprocessing.WrapThrough(polygon) { WrapText = side }
            : new DocumentFormat.OpenXml.Drawing.Wordprocessing.WrapTight(polygon) { WrapText = side };
    }

    /// <summary>
    /// A picture as an RTF \pict group: the bytes as hex, with the display size
    /// in twips and the natural size in the \picw/\pich fields that readers use
    /// to work out the scale. Null for a format RTF cannot carry.
    /// </summary>
    private static string? RtfPict(ImageContent image)
    {
        var bytes = image.ToBytes();
        if (bytes.Length == 0) return null;

        var kind = image.Format.ToLowerInvariant() switch
        {
            "jpeg" or "jpg" => @"\jpegblip",
            "png" => @"\pngblip",
            _ => null,
        };

        // RTF's \pict carries only a handful of formats; anything else would
        // have to be transcoded, which export does not do.
        if (kind == null) return null;

        // \picw/\pich are in the picture's own units, \picwgoal/\pichgoal in twips.
        var widthTwips = (int)Math.Round(image.Width * 20);
        var heightTwips = (int)Math.Round(image.Height * 20);

        var sb = new StringBuilder(bytes.Length * 2 + 80);
        sb.Append(@"{\pict");
        sb.Append(kind);
        sb.Append($@"\picw{image.PixelWidth}\pich{image.PixelHeight}");
        sb.Append($@"\picwgoal{widthTwips}\pichgoal{heightTwips} ");

        foreach (var b in bytes) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));

        sb.Append('}');
        return sb.ToString();
    }

    private static (int R, int G, int B) ParseHex(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6) return (0, 0, 0);
        return (
            Convert.ToInt32(h.Substring(0, 2), 16),
            Convert.ToInt32(h.Substring(2, 2), 16),
            Convert.ToInt32(h.Substring(4, 2), 16));
    }

    private static string EscapeRtf(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '\\': sb.Append(@"\\"); break;
                case '{': sb.Append(@"\{"); break;
                case '}': sb.Append(@"\}"); break;
                case '\t': sb.Append(@"\tab "); break;
                case TextDocument.LineBreak: sb.Append(@"\line "); break;
                case DocumentEditor.OptionalHyphen: sb.Append(@"\-"); break;
                case DocumentEditor.NonBreakingHyphen: sb.Append(@"\_"); break;
                default:
                    if (ch > 127) sb.Append($@"\u{(int)ch}?");
                    else sb.Append(ch);
                    break;
            }
        }
        return sb.ToString();
    }
}
