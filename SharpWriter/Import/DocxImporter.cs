using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Model;
using A = DocumentFormat.OpenXml.Drawing;
using Dw = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using M = DocumentFormat.OpenXml.Math;
using V = DocumentFormat.OpenXml.Vml;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace SharpWriter.Import;

/// <summary>
/// Reads a Word document (.docx) into a document: text, character and
/// paragraph formatting as Word resolves it through document defaults, styles
/// and theme fonts; named styles; lists; tables with merged cells; pictures,
/// inline or floated left or right; and the header and footer.
///
/// Formatting in DOCX is mostly inherited — a run's font is often nowhere on
/// the run itself but in its paragraph's style, the style that is based on,
/// the document defaults, and the theme those name. Every run and paragraph is
/// resolved through that chain to what Word would show, then stored as direct
/// formatting, which is all SharpWriter's model has.
///
/// Tracked changes (insertions, deletions and moves, and changed paragraph
/// marks) and comments with their replies are kept as #Writer's own.
///
/// What the model has no place for is left out quietly: text boxes and
/// shapes, formatting changes that were tracked, fields' instructions (their
/// results are kept), pictures in formats SharpWriter cannot draw, page size
/// and margins (preferences here, not the document's), and first-page-only
/// headers.
/// </summary>
public static partial class DocxImporter
{
    /// <summary>Whether bytes are a Word document package, whatever the file is called.</summary>
    public static bool LooksLikeDocx(byte[] data)
    {
        if (data.Length < 4 || data[0] != 'P' || data[1] != 'K' || data[2] != 3 || data[3] != 4) return false;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            return zip.Entries.Any(e => e.FullName.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase)) &&
                   zip.Entries.Any(e => e.FullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Reads a Word document. <paramref name="defaultSetup"/> is the page for
    /// a document that does not say what its page is.
    /// </summary>
    public static TextDocument Read(byte[] data, PageSetup? defaultSetup = null)
    {
        if (!LooksLikeDocx(data)) throw new FormatException("This is not a Word document.");

        using var stream = new MemoryStream(data);
        using var package = WordprocessingDocument.Open(stream, false);
        var main = package.MainDocumentPart ?? throw new FormatException("The document has no main part.");
        RefuseTooDeep(package);
        var document = new Reader(main, defaultSetup ?? PageSetup.Default).Read();
        document.Properties = Properties(package);
        document.RecalculateFormulas();   // table formulas, worked out from the table as read (Phase 61.3)
        return document;
    }

    /// <summary>
    /// Makes a picture nothing in the reader can draw — EMF, WMF, TIFF — into
    /// PNG bytes, given its bytes, its content type and the size it is shown
    /// at in points (null where the file does not say); null when it cannot.
    /// Set by the app, which has Windows' decoders; the reader has none of its own.
    /// </summary>
    public static Func<byte[], string, double?, double?, byte[]?>? ConvertPicture { get; set; }

    /// <summary>The most rows and columns a table can have in Word, and so in a file #Writer reads.</summary>
    public const int MostRows = 32767, MostColumns = 63;

    /// <summary>
    /// A w:t's text as Word reads it: spaces at its ends count only when it
    /// says xml:space="preserve" — without, Word drops them, as XML allows.
    /// </summary>
    private static string TextOf(W.Text t)
    {
        var text = t.Text;
        return t.Space?.Value == SpaceProcessingModeValues.Preserve ? text : text.Trim(' ', '\t', '\r', '\n');
    }

    /// <summary>How deep a part's XML may nest: a hundred tables one inside another and more.</summary>
    public const int MostDepth = 512;

    /// <summary>
    /// Refuses a document whose XML nests deeper than <see cref="MostDepth"/>.
    /// The Open XML library loads a part by recursing an element at a time, and
    /// one nested thousands deep (a fuzzer's, or a broken writer's) overflows
    /// the stack — which no catch can stop, and which would end the app, with
    /// every other open document. Each part is streamed first, recursing nowhere.
    /// </summary>
    private static void RefuseTooDeep(WordprocessingDocument package)
    {
        var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
        foreach (var part in package.GetAllParts())
        {
            if (!part.ContentType.EndsWith("xml", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var partStream = part.GetStream(FileMode.Open, FileAccess.Read);
                using var reader = System.Xml.XmlReader.Create(partStream, settings);
                while (reader.Read())
                    if (reader.Depth > MostDepth)
                        throw new FormatException($"This document nests its contents more than {MostDepth} deep, which #Writer does not read.");
            }
            catch (System.Xml.XmlException)
            {
                // A part that is not well-formed is the library's to report, as it always was.
            }
        }
    }

    /// <summary>The core properties (docProps/core.xml): title, author and the rest.</summary>
    private static DocumentProperties Properties(WordprocessingDocument package)
    {
        try
        {
            var core = package.PackageProperties;
            return new DocumentProperties
            {
                Title = core.Title ?? "",
                Subject = core.Subject ?? "",
                Author = core.Creator ?? "",
                Keywords = core.Keywords ?? "",
                Description = core.Description ?? "",
                LastModifiedBy = core.LastModifiedBy ?? "",
                Created = core.Created?.ToLocalTime(),
                Modified = core.Modified?.ToLocalTime(),
            };
        }
        catch (Exception exception) when (exception is System.Xml.XmlException or FormatException or InvalidOperationException)
        {
            return DocumentProperties.Empty;   // a damaged core.xml costs the properties, not the document
        }
    }

    // ---------------------------------------------------------------------

    /// <summary>Run properties as Word inherits them: null means "not said here".</summary>
    private sealed record RunProps(
        string? Font = null, double? Size = null, bool? Bold = null, bool? Italic = null,
        bool? Underline = null, bool? Strike = null, string? Color = null, string? Highlight = null,
        bool? Hidden = null, UnderlineStyle? UnderStyle = null, string? UnderColour = null,
        VerticalPosition? Position = null, bool? SmallCaps = null, bool? AllCaps = null)
    {
        public RunProps Over(RunProps? top) => top == null ? this : new RunProps(
            top.Font ?? Font, top.Size ?? Size, top.Bold ?? Bold, top.Italic ?? Italic,
            top.Underline ?? Underline, top.Strike ?? Strike, top.Color ?? Color,
            top.Highlight ?? Highlight, top.Hidden ?? Hidden, top.UnderStyle ?? UnderStyle, top.UnderColour ?? UnderColour,
            top.Position ?? Position, top.SmallCaps ?? SmallCaps, top.AllCaps ?? AllCaps);
    }

    /// <summary>Paragraph properties, likewise. Lengths in points; a negative first line hangs.</summary>
    private sealed record ParaProps(
        ParagraphAlignment? Align = null, double? Left = null, double? Right = null, double? FirstLine = null,
        double? Before = null, double? After = null, double? Line = null, bool? LineIsMultiple = null, bool? LineAtLeast = null,
        int? NumId = null, int? Level = null, ParagraphBox? Box = null, bool? KeepNext = null, bool? KeepLines = null,
        int? Outline = null, bool? Contextual = null, bool? Widows = null, TabStops? Tabs = null, IReadOnlyList<double>? Cleared = null, bool? SuppressLines = null, bool? NoHyphens = null,
        IReadOnlyDictionary<string, string>? Frame = null)
    {
        public ParaProps Over(ParaProps? top) => top == null ? this : new ParaProps(
            top.Align ?? Align, top.Left ?? Left, top.Right ?? Right, top.FirstLine ?? FirstLine,
            top.Before ?? Before, top.After ?? After, top.Line ?? Line, top.LineIsMultiple ?? LineIsMultiple,
            top.Line != null ? top.LineAtLeast : LineAtLeast,
            top.NumId ?? NumId, top.Level ?? Level, top.Box ?? Box, top.KeepNext ?? KeepNext, top.KeepLines ?? KeepLines,
            top.Outline ?? Outline, top.Contextual ?? Contextual, top.Widows ?? Widows,
            MergeTabs(Tabs, top.Tabs, top.Cleared), null, top.SuppressLines ?? SuppressLines, top.NoHyphens ?? NoHyphens,
            MergeFrame(Frame, top.Frame));

        /// <summary>
        /// A frame as Word inherits one (Phase 60): the style's w:framePr, each
        /// attribute the paragraph's own states put in place of it — an
        /// envelope's address says only wrap="auto" and keeps its style's frame.
        /// </summary>
        private static IReadOnlyDictionary<string, string>? MergeFrame(IReadOnlyDictionary<string, string>? under, IReadOnlyDictionary<string, string>? over)
        {
            if (over == null) return under;
            if (under == null) return over;
            var merged = new Dictionary<string, string>(under);
            foreach (var (name, value) in over) merged[name] = value;
            return merged;
        }

        /// <summary>Tab stops as Word inherits them: the style's, less those cleared here, with these added.</summary>
        private static TabStops? MergeTabs(TabStops? under, TabStops? over, IReadOnlyList<double>? cleared)
        {
            if (over == null && cleared == null) return under;
            var merged = under ?? TabStops.None;
            foreach (var at in cleared ?? Array.Empty<double>()) merged = merged.Without(at);
            foreach (var stop in over ?? TabStops.None) merged = merged.With(stop);
            return merged.Count == 0 ? TabStops.None : merged;
        }
    }

    private sealed partial class Reader
    {
        private readonly MainDocumentPart _main;
        private readonly Dictionary<string, W.Style> _styles = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (ParaProps Para, RunProps Run)> _resolved = new(StringComparer.OrdinalIgnoreCase);
        private readonly RunProps _defaultRun;
        private readonly ParaProps _defaultPara;
        private readonly string? _defaultParagraphStyle;
        private readonly string _majorFont, _minorFont;
        private readonly Dictionary<int, (int AbstractId, Dictionary<int, int> Overrides)> _nums = new();
        private readonly Dictionary<int, W.AbstractNum> _abstracts = new();

        /// <summary>The document's variables (w:docVars), by name: an adventure's system, stat blocks whole.</summary>
        private readonly Dictionary<string, string> _variables = new(StringComparer.Ordinal);

        /// <summary>An adventure's system, from the document variable #Writer writes; null for an ordinary document.</summary>
        private readonly AdventureSettings? _adventure;

        /// <summary>The styles the document is read into: an adventure's system's, or the built-in set.</summary>
        private StyleSheet _modelStyleSheet;   // and the file's own styles, as paragraphs use them (OwnStyle)
        private IReadOnlyList<string> ModelStyles;

        /// <summary>Table styles the document uses that are not Word's gallery's, by name (Phase 61.2).</summary>
        private readonly Dictionary<string, TableStyleDefinition> OwnTableStyles = new(StringComparer.OrdinalIgnoreCase);

        // Output.
        private readonly List<Paragraph> _body = new();
        private int _tableId;

        // Comments: their words from comments.xml, which are replies (whose
        // ranges the text does not carry), and the comments whose text is
        // being read. And whether the document tracks changes.
        private readonly List<Comment> _comments = new();
        private readonly HashSet<int> _replies = new();
        private readonly List<int> _openComments = new();
        private readonly bool _trackChanges;
        private readonly bool _oddEvenHeaders;   // Word's different odd and even pages (Phase 47)

        private readonly PageSetup _defaultSetup;

        public Reader(MainDocumentPart main, PageSetup defaultSetup)
        {
            _main = main;
            _defaultSetup = defaultSetup;

            foreach (var variable in main.DocumentSettingsPart?.Settings?.GetFirstChild<W.DocumentVariables>()?.Elements<W.DocumentVariable>()
                                     ?? Enumerable.Empty<W.DocumentVariable>())
                if (variable.Name?.Value is { } variableName && variable.Val?.Value is { } value) _variables[variableName] = value;
            _trackChanges = main.DocumentSettingsPart?.Settings?.GetFirstChild<W.TrackRevisions>() is { } track && track.Val?.Value != false;
            _oddEvenHeaders = main.DocumentSettingsPart?.Settings?.GetFirstChild<W.EvenAndOddHeaders>() is { } oddEven && oddEven.Val?.Value != false;
            ReadComments(main);
            var system = _variables.TryGetValue(AdventureSettings.DocumentVariable, out var named) ? named : null;
            if (system != null) _adventure = new AdventureSettings { System = system };
            _modelStyleSheet = _adventure is { } adventure
                ? adventure.Definition.Styles(StyleSheet.CreateDefault(adventure.Definition.BodyFormat))
                : StyleSheet.CreateDefault();
            ModelStyles = _modelStyleSheet.Names;

            var font = main.ThemePart?.Theme?.ThemeElements?.FontScheme;
            _majorFont = font?.MajorFont?.LatinFont?.Typeface?.Value is { Length: > 0 } major ? major : "Calibri Light";
            _minorFont = font?.MinorFont?.LatinFont?.Typeface?.Value is { Length: > 0 } minor ? minor : "Calibri";

            var styles = main.StyleDefinitionsPart?.Styles;
            foreach (var style in styles?.Elements<W.Style>() ?? Enumerable.Empty<W.Style>())
            {
                if (style.StyleId?.Value is { } id) _styles[id] = style;
                if (style.Type?.InnerText == "paragraph" && style.Default?.Value == true) _defaultParagraphStyle = style.StyleId?.Value;
            }

            // Word's own defaults when a document states none: 10pt, single spaced.
            var defaults = styles?.DocDefaults;
            _defaultRun = new RunProps(Font: _minorFont, Size: 10, Bold: false, Italic: false, Underline: false,
                                       Strike: false, Color: "", Hidden: false)
                .Over(ReadRun(defaults?.RunPropertiesDefault?.RunPropertiesBaseStyle));
            _defaultPara = new ParaProps(ParagraphAlignment.Left, 0, 0, 0, 0, 0, 1, true)
                .Over(ReadPara(defaults?.ParagraphPropertiesDefault?.ParagraphPropertiesBaseStyle));

            var numbering = main.NumberingDefinitionsPart?.Numbering;
            foreach (var abs in numbering?.Elements<W.AbstractNum>() ?? Enumerable.Empty<W.AbstractNum>())
                if (abs.AbstractNumberId?.Value is { } id) _abstracts[id] = abs;
            foreach (var num in numbering?.Elements<W.NumberingInstance>() ?? Enumerable.Empty<W.NumberingInstance>())
            {
                if (num.NumberID?.Value is not { } id || num.AbstractNumId?.Val?.Value is not { } abstractId) continue;
                // A level's start overridden: a restart, as Word writes Restart Numbering and Set Numbering Value.
                var overrides = new Dictionary<int, int>();
                foreach (var over in num.Elements<W.LevelOverride>())
                    if (over.LevelIndex?.Value is { } at && over.StartOverrideNumberingValue?.Val?.Value is { } start) overrides[at] = start;
                _nums[id] = (abstractId, overrides);
            }
        }

        public TextDocument Read()
        {
            var body = _main.Document?.Body;
            if (body != null) Blocks(body.ChildElements, _body, inCell: false);

            if (_body.Count == 0 || _body[^1].Format.InTable)
                _body.Add(new Paragraph(Array.Empty<Run>(), new ParagraphFormat()));

            ContextualSpacing();
            SectionMarksOnTheirOwn();
            BreaksOnTheirOwn();
            StyleLists();
            var final = ReadSections(body);
            var document = _adventure == null
                ? new TextDocument(_body) { FinalSection = final, Styles = _modelStyleSheet }
                : new TextDocument(_body) { FinalSection = final, Styles = _modelStyleSheet, Adventure = _adventure };
            document.Comments = _comments;
            document.TrackChanges = _trackChanges;
            document.Hyphenation = HyphenationOf(_main.DocumentSettingsPart?.Settings);
            ReadSources(document);
            if (OwnTableStyles.Count > 0) document.TableStyles = OwnTableStyles.Values.ToList();
            if (_mergeFields.Count > 0) document.MailMerge = new MailMergeSettings { Fields = _mergeFields.ToList() };

            // Links to a bookmark: to the heading it marks, by that paragraph's text.
            if (body != null)
            {
                var marked = new Dictionary<string, string>();
                foreach (var start in body.Descendants<W.BookmarkStart>())
                    if (start.Name?.Value is { Length: > 0 } name && start.Ancestors<W.Paragraph>().FirstOrDefault() is { } paragraph)
                        marked[name] = string.Concat(paragraph.Descendants<W.Text>().Select(t => t.Text));
                Hyperlinks.ResolvePlaces(document, marked);
            }
            return document;
        }

        // ---- comments and changes ------------------------------------------

        /// <summary>
        /// comments.xml: each comment's author, time and words, a line a
        /// paragraph. commentsExtended.xml (Word 2013 on) names each by its
        /// last paragraph's id, and says which reply to which and which are resolved.
        /// </summary>
        private void ReadComments(MainDocumentPart main)
        {
            var extended = new Dictionary<string, (string? Parent, bool Done)>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in main.WordprocessingCommentsExPart?.CommentsEx?.Elements<DocumentFormat.OpenXml.Office2013.Word.CommentEx>()
                                  ?? Enumerable.Empty<DocumentFormat.OpenXml.Office2013.Word.CommentEx>())
                if (entry.ParaId?.Value is { } paragraphId) extended[paragraphId] = (entry.ParaIdParent?.Value, entry.Done?.Value == true);

            var byParagraph = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var read = new List<(Comment Comment, string? Parent)>();
            foreach (var element in main.WordprocessingCommentsPart?.Comments?.Elements<W.Comment>() ?? Enumerable.Empty<W.Comment>())
            {
                if (!int.TryParse(element.Id?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                var paragraphs = element.Elements<W.Paragraph>().ToList();
                var text = string.Join("\n", paragraphs.Select(p => string.Concat(p.Descendants<W.Text>().Select(t => t.Text))));
                var last = paragraphs.LastOrDefault()?.ParagraphId?.Value;
                var (parent, done) = last != null && extended.TryGetValue(last, out var ex) ? ex : (null, false);
                if (last != null) byParagraph[last] = id;
                var date = element.Date?.Value is { } when ? DateTime.SpecifyKind(when, DateTimeKind.Unspecified) : default;
                read.Add((new Comment { Id = id, Author = element.Author?.Value ?? "", Date = date, Text = text.Trim(), Done = done }, parent));
            }

            foreach (var (comment, parent) in read)
            {
                var parentId = parent != null && byParagraph.TryGetValue(parent, out var p) && p != comment.Id ? p : (int?)null;
                if (parentId != null) _replies.Add(comment.Id);
                _comments.Add(comment with { ParentId = parentId });
            }
        }

        /// <summary>The comments whose text is being read, as a run's format carries them.</summary>
        private string? OpenComments() => Revisions.Joined(_openComments);

        /// <summary>A run's tracked change: from the w:ins or w:del (or a move's) it is in.</summary>
        private static Revision? RevisionOf(OpenXmlElement run)
        {
            foreach (var ancestor in run.Ancestors())
            {
                switch (ancestor)
                {
                    case W.InsertedRun ins: return new Revision(RevisionKind.Insert, ins.Author?.Value ?? "", When(ins.Date));
                    case W.MoveToRun to: return new Revision(RevisionKind.Insert, to.Author?.Value ?? "", When(to.Date));
                    case W.DeletedRun del: return new Revision(RevisionKind.Delete, del.Author?.Value ?? "", When(del.Date));
                    case W.MoveFromRun from: return new Revision(RevisionKind.Delete, from.Author?.Value ?? "", When(from.Date));
                    case W.Paragraph: return null;
                }
            }
            return null;
        }

        /// <summary>A paragraph mark's tracked change, from w:ins or w:del in the paragraph's own w:rPr.</summary>
        private static Revision? MarkRevisionOf(W.Paragraph p)
        {
            var mark = p.ParagraphProperties?.ParagraphMarkRunProperties;
            if (mark?.GetFirstChild<W.Inserted>() is { } ins) return new Revision(RevisionKind.Insert, ins.Author?.Value ?? "", When(ins.Date));
            if (mark?.GetFirstChild<W.Deleted>() is { } del) return new Revision(RevisionKind.Delete, del.Author?.Value ?? "", When(del.Date));
            return null;
        }

        /// <summary>A change's time as the clock read it: Word writes the local time and calls it UTC.</summary>
        private static DateTime When(DateTimeValue? value) =>
            value?.Value is { } date ? DateTime.SpecifyKind(date, DateTimeKind.Unspecified) : default;

        // ---- blocks ------------------------------------------------------

        private void Blocks(IEnumerable<OpenXmlElement> elements, List<Paragraph> into, bool inCell)
        {
            var body = !inCell && ReferenceEquals(into, _body);
            foreach (var element in elements)
            {
                // The rest of a table of contents field already read as one:
                // its entries, up to the field's end.
                if (_contentsDepth > 0 && element is W.Paragraph inContents)
                {
                    _contentsDepth += FieldDepth(inContents);
                    if (inContents.ParagraphProperties?.SectionProperties is { } ending && _body.Count > 0) AddBreak(_body.Count - 1, ending);
                    continue;
                }
                // (A bibliography in IEEE's style is a table inside its field.)
                if (_contentsDepth > 0 && element is W.Table inField)
                {
                    _contentsDepth += FieldDepth(inField);
                    continue;
                }

                switch (element)
                {
                    // An index (Word's INDEX field): one paragraph, whose entries the
                    // editor makes from the marks. Word sets its columns as two
                    // continuous section breaks inside the field; they are its
                    // columns here, so the section around it stays one.
                    case W.Paragraph opening when body && FirstFieldInstruction(opening) is { } indexField && IndexContent.FromField(indexField) is { } index:
                        _body.Add(new Paragraph(new[] { Run.ForIndex(index, FormatOf(_defaultRun.Over(Resolve(_defaultParagraphStyle).Run))) }, ParagraphFormat.Default));
                        _contentsDepth = FieldDepth(opening);
                        if (opening.ParagraphProperties?.SectionProperties is { } before)
                        {
                            if (index.Columns > 1 && _contentsDepth > 0) (_indexHead, _indexColumns) = (before, index.Columns);
                            else AddBreak(_body.Count - 1, before);
                        }
                        break;

                    // A bibliography (Word's BIBLIOGRAPHY field; Phase 58): one paragraph, whose entries the editor makes from the sources.
                    case W.Paragraph opening when body && Citations.IsBibliographyField(FirstFieldInstruction(opening)):
                        _body.Add(new Paragraph(new[] { Run.ForBibliography(new BibliographyContent(), FormatOf(_defaultRun.Over(Resolve(_defaultParagraphStyle).Run))) },
                                                ParagraphFormat.Default));
                        _contentsDepth = FieldDepth(opening);
                        if (opening.ParagraphProperties?.SectionProperties is { } bibliographyEnd) AddBreak(_body.Count - 1, bibliographyEnd);
                        break;

                    // A table of contents in Word's content control, or a bare TOC
                    // field: a table of contents, whose entries the editor makes.
                    // A stat block #Writer wrote: its content control names the variable holding it whole.
                    case W.SdtBlock stat when body && StatBlockOf(stat) is { } block:
                        _body.Add(new Paragraph(new[] { Run.ForStatBlock(block, _modelStyleSheet.Get(StyleSheet.NormalStyle).Character) }, ParagraphFormat.Default));
                        foreach (var inner in stat.Descendants<W.SectionProperties>())
                            _breaks.Add((_body.Count - 1, inner));
                        break;

                    case W.SdtBlock contents when body && IsContentsControl(contents):
                        _body.Add(ContentsParagraph(ContentsInstruction(contents) ?? "", ContentsTitle(contents)));
                        foreach (var inner in contents.Descendants<W.SectionProperties>())
                            _breaks.Add((_body.Count - 1, inner));
                        break;

                    case W.Paragraph opening when body && ContentsInstruction(opening) is { } instruction:
                        _body.Add(ContentsParagraph(instruction, "Contents"));
                        _contentsDepth = FieldDepth(opening);
                        if (opening.ParagraphProperties?.SectionProperties is { } sectionAt) AddBreak(_body.Count - 1, sectionAt);
                        break;

                    // A drop cap's frame (Phase 48): its letter goes to the front of the paragraph after it, which has the drop cap.
                    case W.Paragraph frame when frame.ParagraphProperties?.FrameProperties?.DropCap?.InnerText is "drop" or "margin":
                        var letter = Paragraphs(frame, _main).SelectMany(p => p.Runs).Where(r => !r.IsObject && r.Text.Length > 0).ToList();
                        var properties = frame.ParagraphProperties!.FrameProperties!;
                        _pendingDropCap = (letter, new DropCap(
                            properties.DropCap!.InnerText == "margin" ? DropCapKind.InMargin : DropCapKind.Dropped,
                            Math.Clamp(properties.Lines?.Value ?? 3, 1, DropCap.MaximumLines),
                            Twips(properties.HorizontalSpace?.Value) ?? 0,
                            letter.FirstOrDefault()?.Format.FontFamily));
                        break;

                    case W.Paragraph paragraph:
                        // A table cell keeps no page or column breaks.
                        var read = Paragraphs(paragraph, _main);
                        if (_pendingDropCap is { } dropping && read.Count > 0)
                        {
                            _pendingDropCap = null;
                            var firstFont = read[0].Runs.FirstOrDefault(r => !r.IsObject)?.Format;
                            var letters = dropping.Letter.Select(r => new Run(r.Text, firstFont ?? r.Format)).ToList();
                            var drop = dropping.Cap with { Font = dropping.Cap.Font != null && dropping.Cap.Font != firstFont?.FontFamily ? dropping.Cap.Font : null };
                            read[0] = new Paragraph(letters.Concat(read[0].Runs).ToList(), read[0].Format with { DropCap = drop });
                        }

                        // "Page break before" on the document's first paragraph does nothing
                        // in Word; a page break character there makes a blank first page.
                        if (!inCell && ReferenceEquals(into, _body) && _body.Count == 0 && read.Count > 0 &&
                            read[0].Format.BreakBefore == BreakKind.Page && !StartsWithPageBreak(paragraph))
                            read[0] = read[0].WithFormat(read[0].Format with { BreakBefore = BreakKind.None });

                        into.AddRange(inCell || !ReferenceEquals(into, _body)
                            ? read.Select(r => r.Format.BreakBefore == BreakKind.None ? r : r.WithFormat(r.Format with { BreakBefore = BreakKind.None }))
                            : read);

                        // A section ends with this paragraph's mark.
                        if (!inCell && ReferenceEquals(into, _body) &&
                            paragraph.ParagraphProperties?.SectionProperties is { } section)
                            AddBreak(_body.Count - 1, section);
                        break;

                    // A table inside a cell nests there: its paragraphs carry
                    // its own level, and the table around it adds its level
                    // above when it takes in the cell's content.
                    case W.Table table when inCell:
                        into.AddRange(ReadTable(table));
                        break;

                    case W.Table table:
                        // A body paragraph before a table at the very start, as
                        // the table operations expect; the one after is added
                        // at the end if needed.
                        if (_body.Count == 0) _body.Add(new Paragraph(Array.Empty<Run>(), new ParagraphFormat()));
                        _body.AddRange(ReadTable(table));
                        break;

                    case W.SdtBlock sdt:
                        Blocks(sdt.SdtContentBlock?.ChildElements ?? Enumerable.Empty<OpenXmlElement>(), into, inCell);
                        break;

                    case W.CustomXmlBlock custom:
                        Blocks(custom.ChildElements, into, inCell);
                        break;
                }
            }
        }

        // ---- tables of contents -----------------------------------------

        /// <summary>Fields still open from a bare TOC field being skipped.</summary>
        private int _contentsDepth;

        /// <summary>A drop cap's frame just read (Phase 48): its letter, and the drop cap the next paragraph takes.</summary>
        private (List<Run> Letter, DropCap Cap)? _pendingDropCap;

        /// <summary>
        /// An index's columns, while it is read: the section properties of the
        /// paragraph its field begins in, held back (they are the section's
        /// around the index), and the column count of the break that closes it,
        /// which is dropped.
        /// </summary>
        private W.SectionProperties? _indexHead;
        private int _indexColumns;

        /// <summary>
        /// A section ending at a paragraph: except the break that sets an index's
        /// columns, dropped; and the first break after an index ends the section
        /// that was around it, with its properties.
        /// </summary>
        private void AddBreak(int paragraph, W.SectionProperties properties)
        {
            if (_indexColumns > 0 && properties.GetFirstChild<W.Columns>()?.ColumnCount?.Value == _indexColumns &&
                properties.GetFirstChild<W.SectionType>()?.Val?.InnerText == "continuous")
            {
                _indexColumns = 0;
                return;
            }
            if (_indexHead != null && _indexColumns == 0)
            {
                properties = _indexHead;
                _indexHead = null;
            }
            _breaks.Add((paragraph, properties));
        }

        /// <summary>The document's sources and citation style (Phase 58): Word's customXml part of b:Sources.</summary>
        private void ReadSources(TextDocument document)
        {
            foreach (var part in _main.CustomXmlParts)
            {
                System.Xml.Linq.XElement root;
                try
                {
                    using var stream = part.GetStream();
                    root = System.Xml.Linq.XElement.Load(stream);
                }
                catch (Exception exception) when (exception is System.Xml.XmlException or IOException or InvalidOperationException) { continue; }
                if (!SourcesXml.IsSources(root)) continue;
                var (sources, style) = SourcesXml.Read(root);
                document.Sources = sources;
                if (style is { } chosen) document.CitationStyle = chosen;
                return;
            }
        }

        /// <summary>The instruction of the first field begun in a paragraph, whatever it is.</summary>
        private static string? FirstFieldInstruction(OpenXmlElement element)
        {
            StringBuilder? instruction = null;
            foreach (var d in element.Descendants())
            {
                if (d is W.FieldChar { FieldCharType: { } kind })
                {
                    if (instruction != null) break;
                    if (kind.InnerText == "begin") instruction = new StringBuilder();
                }
                else if (d is W.FieldCode code && instruction != null) instruction.Append(code.Text);
                else if (d is W.SimpleField simple && instruction == null) return simple.Instruction?.Value;
            }
            return instruction?.ToString().Trim();
        }

        /// <summary>The stat block a content control stands for: its tag names the document variable holding it. Null for any other.</summary>
        private StatBlockContent? StatBlockOf(W.SdtBlock sdt) =>
            sdt.SdtProperties?.GetFirstChild<W.Tag>()?.Val?.Value is { } tag && tag.StartsWith("SharpWriter.StatBlock.", StringComparison.Ordinal) &&
            _variables.TryGetValue(tag, out var json) ? StatBlockContent.FromJson(json) : null;

        private static bool IsContentsControl(W.SdtBlock sdt) =>
            sdt.SdtProperties?.Descendants<W.DocPartGallery>().Any(g =>
                string.Equals(g.Val?.Value, "Table of Contents", StringComparison.OrdinalIgnoreCase)) == true;

        /// <summary>The instruction of the first field begun in an element, when it is a TOC field.</summary>
        private static string? ContentsInstruction(OpenXmlElement element)
        {
            StringBuilder? instruction = null;
            foreach (var d in element.Descendants())
            {
                if (d is W.FieldChar { FieldCharType: { } kind })
                {
                    if (instruction != null) break;   // its instruction ends at the next field mark
                    if (kind.InnerText == "begin") instruction = new StringBuilder();
                }
                else if (d is W.FieldCode code && instruction != null) instruction.Append(code.Text);
                else if (d is W.SimpleField simple && instruction == null &&
                         simple.Instruction?.Value?.TrimStart().StartsWith("TOC", StringComparison.OrdinalIgnoreCase) == true)
                    return simple.Instruction.Value;
            }
            var text = instruction?.ToString().Trim();
            return text != null && text.StartsWith("TOC", StringComparison.OrdinalIgnoreCase) ? text : null;
        }

        /// <summary>Fields opened in a paragraph and not closed in it, less those it closes.</summary>
        private static int FieldDepth(OpenXmlElement element) =>
            element.Descendants<W.FieldChar>().Sum(c => c.FieldCharType?.InnerText switch { "begin" => 1, "end" => -1, _ => 0 });

        /// <summary>A content control's heading: its first paragraph outside any field with text.</summary>
        private static string ContentsTitle(W.SdtBlock sdt)
        {
            foreach (var p in sdt.SdtContentBlock?.Elements<W.Paragraph>() ?? Enumerable.Empty<W.Paragraph>())
            {
                if (p.Descendants<W.FieldChar>().Any() || p.Descendants<W.SimpleField>().Any()) break;
                var text = string.Concat(p.Descendants<W.Text>().Select(t => t.Text)).Trim();
                if (text.Length > 0) return text;
            }
            return "Contents";
        }

        private Paragraph ContentsParagraph(string instruction, string title)
        {
            var format = FormatOf(_defaultRun.Over(Resolve(_defaultParagraphStyle).Run));
            var toc = new TocContent { Title = title, Levels = TocContent.LevelsOfField(instruction), Caption = TocContent.CaptionOfField(instruction) };
            return new Paragraph(new[] { Run.ForToc(toc, format) }, ParagraphFormat.Default);
        }

        // ---- paragraphs --------------------------------------------------

        /// <summary>
        /// One w:p, which may become several paragraphs: a page or column break
        /// part-way through starts a new one there. A plain w:br is a line break
        /// within the paragraph (<see cref="TextDocument.LineBreak"/>), as RTF's
        /// \line is.
        /// </summary>
        private List<Paragraph> Paragraphs(W.Paragraph p, OpenXmlPart part)
        {
            var styleId = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? _defaultParagraphStyle;
            var (stylePara, styleRun) = Resolve(styleId);
            var direct = ReadPara(p.ParagraphProperties);
            var para = _defaultPara.Over(stylePara).Over(direct);
            var baseRun = _defaultRun.Over(styleRun);
            var baseFormat = FormatOf(baseRun);

            // Display maths is centred by its own m:oMathParaPr, not the paragraph's w:jc.
            ParagraphAlignment? displayAlignment = null;

            var result = new List<Paragraph>();
            var runs = new List<Run>();
            var text = new StringBuilder();
            CharacterFormat? textFormat = null;

            void FlushText()
            {
                if (text.Length > 0 && textFormat != null) runs.Add(new Run(text.ToString(), textFormat));
                text.Clear();
                textFormat = null;
            }

            // What a text box holds, and a chart's placeholder, go after the
            // paragraph they are anchored in: the model has no floating boxes,
            // and losing their words would be worse than their place.
            var after = new List<Paragraph>();
            var graphics = 0;

            void Graphic(OpenXmlElement element, CharacterFormat format)
            {
                switch (element)
                {
                    case AlternateContent alternate:
                        // The modern branch, else the older copy Word keeps beside it: never both.
                        var before = graphics;
                        foreach (var choice in alternate.Elements<AlternateContentChoice>().Take(1))
                            foreach (var inner in choice.ChildElements) Graphic(inner, format);
                        if (graphics == before)
                            foreach (var inner in alternate.GetFirstChild<AlternateContentFallback>()?.ChildElements ?? Enumerable.Empty<OpenXmlElement>())
                                Graphic(inner, format);
                        break;
                    case W.Drawing drawing:
                        if (DrawingImage(drawing, part) is { } image) AddPicture(image, format);
                        else if (ChartName(drawing) is { } chart)
                        {
                            graphics++;
                            after.Add(new Paragraph(new[] { new Run($"[Chart: {chart}]", baseFormat with { Italic = true, Foreground = "#5B6573" }) },
                                                    ParagraphFormat.Default with { Alignment = ParagraphAlignment.Center, Box = TextBoxBox, SpaceAfter = 6 }));
                        }
                        TextBoxes(drawing);
                        break;
                    case W.Picture vml:
                        if (VmlImage(vml, part) is { } old) AddPicture(old, format);
                        TextBoxes(vml);
                        break;
                    case W.EmbeddedObject embedded:
                        // An embedded spreadsheet or document: the picture Word shows of it.
                        if (VmlImage(embedded, part) is { } preview) AddPicture(preview, format);
                        break;
                }
            }

            void AddPicture(ImageContent image, CharacterFormat format)
            {
                graphics++;
                FlushText();
                runs.Add(Run.ForImage(image, format));
            }

            // Each text box's contents, read as a body is, ruled round.
            void TextBoxes(OpenXmlElement element)
            {
                foreach (var content in OutermostTextBoxes(element))
                {
                    graphics++;
                    var inside = new List<Paragraph>();
                    Blocks(content.ChildElements, inside, inCell: false);
                    var kept = inside.Where(x => x.Text.Trim().Length > 0 || x.Format.InTable).ToList();
                    if (kept.Count == 0) continue;

                    // The shape's fill, when it names a colour, shades the box, so white words on it
                    // show as in Word; with none the model can draw, light words are made dark.
                    var fill = ShapeFill(element);
                    var box = fill == null ? TextBoxBox : TextBoxBox with { Fill = fill };
                    if (fill == null) kept = kept.Select(x => new Paragraph(x.Runs.Select(r => IsLight(r.Format.Foreground) ? r.WithFormat(r.Format with { Foreground = "" }) : r).ToList(), x.Format)).ToList();

                    // One box after another would join into one frame, as boxes the same do: a gap between.
                    if (after.Count > 0 && after[^1].Format.Box?.Border == TextBoxBox.Border) after.Add(new Paragraph(Array.Empty<Run>(), ParagraphFormat.Default with { SpaceAfter = 0 }));
                    after.AddRange(kept.Select(x => x.Format.InTable ? x : x.WithFormat(x.Format with
                    {
                        Box = x.Format.Box ?? box,
                        IndentLeft = x.Format.IndentLeft + TextBoxInset,
                        IndentRight = x.Format.IndentRight + TextBoxInset,
                    })));
                }
            }

            // A REF or PAGEREF field being read: its result is gathered, to be
            // what the cross-reference last showed, not text.
            (string Bookmark, CrossRefKind Kind)? crossRef = null;
            var crossRefDepth = 0;
            var sequenceDepth = 0;   // inside a SEQ field's result: its number is #Writer's to count, so the text Word cached is skipped
            var citationAt = -1;     // a citation whose lettering is its result's, still to be read (Phase 58)
            var crossRefText = new StringBuilder();
            CharacterFormat? crossRefFormat = null;

            void Append(string s, CharacterFormat format)
            {
                if (crossRef != null)
                {
                    crossRefFormat ??= format;
                    crossRefText.Append(s);
                    return;
                }
                if (textFormat != null && textFormat != format) FlushText();
                textFormat = format;
                text.Append(s);
            }

            // A page or column break before the paragraph being read: from
            // w:pageBreakBefore, or a w:br met before any of its text.
            var breakBefore = p.ParagraphProperties?.PageBreakBefore is { } pbb && pbb.Val?.Value != false
                ? BreakKind.Page
                : BreakKind.None;
            var breakFromCharacter = false;

            void Add()
            {
                var format = ParagraphFormatOf(para, direct?.Left, styleId, runs, listFromStyle: direct?.NumId == null && para.NumId is > 0);

                // An empty paragraph is as tall as its mark's lettering, as in Word.
                if (runs.Count == 0)
                    format = format with { MarkFormat = FormatOf(baseRun.Over(ReadRun(p.ParagraphProperties?.ParagraphMarkRunProperties))) };
                if (displayAlignment is { } aligned && runs.Count > 0 && runs.All(r => r.Equation is { Display: true }))
                    format = format with { Alignment = aligned };
                displayAlignment = null;
                var added = new Paragraph(runs, breakBefore == BreakKind.None ? format : format with { BreakBefore = breakBefore });
                result.Add(added);
                if (para.Contextual == true) _contextual[added] = styleId ?? "";
                if (breakBefore == BreakKind.Page && breakFromCharacter && runs.Count == 0) _breakOnly.Add(added);
                breakBefore = BreakKind.None;
                breakFromCharacter = false;
            }

            void Break()
            {
                FlushText();
                Add();
                runs = new List<Run>();
            }

            // A page or column break: mid-paragraph it splits it there, and
            // what follows starts the next page or column; at the start it is
            // a break before the paragraph.
            void PageBreak(BreakKind kind)
            {
                FlushText();
                if (runs.Count > 0) Break();
                breakBefore = kind;
                breakFromCharacter = true;
            }

            var fields = new Stack<(StringBuilder Instruction, bool InResult)>();

            foreach (var element in RunsOf(p))
            {
                // Where a comment's text begins and ends: the runs between carry its id. A reply's range is its comment's.
                if (element is W.CommentRangeStart { Id.Value: var started } &&
                    int.TryParse(started, NumberStyles.Integer, CultureInfo.InvariantCulture, out var startId))
                {
                    if (!_replies.Contains(startId) && !_openComments.Contains(startId)) _openComments.Add(startId);
                    continue;
                }
                if (element is W.CommentRangeEnd { Id.Value: var ended } &&
                    int.TryParse(ended, NumberStyles.Integer, CultureInfo.InvariantCulture, out var endId))
                {
                    _openComments.Remove(endId);
                    continue;
                }

                // A Word equation, as LaTeX, in the size and colour of its own runs.
                if (element is M.OfficeMath or M.Paragraph)
                {
                    FlushText();
                    var display = element is M.Paragraph;
                    var maths = display ? element.Elements<M.OfficeMath>().ToList() : new List<M.OfficeMath> { (M.OfficeMath)element };
                    foreach (var math in maths)
                    {
                        var mathProps = baseRun.Over(ReadRun(math.Descendants<M.Run>().FirstOrDefault()?.GetFirstChild<W.RunProperties>()));
                        var mathFormat = FormatOf(mathProps) with { FontFamily = baseFormat.FontFamily };
                        var latex = OmmlReader.ToLatex(math);
                        if (latex.Length > 0)
                            runs.Add(Run.ForEquation(new EquationContent { Latex = latex, Display = display }, mathFormat));
                    }
                    if (display) displayAlignment ??= MathParagraphAlignment((M.Paragraph)element);
                    continue;
                }

                // A caption's number (w:fldSimple SEQ): one that counts itself, whatever Word last showed.
                if (element is W.SimpleField seqField && Captions.FromField(seqField.Instruction?.Value) is { } simpleSeq)
                {
                    FlushText();
                    var first = seqField.Descendants<W.Run>().FirstOrDefault();
                    var seqProps = baseRun.Over(Resolve(first?.RunProperties?.RunStyle?.Val?.Value).Run).Over(ReadRun(first?.RunProperties));
                    runs.Add(Run.ForSequence(simpleSeq, FormatOf(seqProps) with { Comments = OpenComments() }));
                    continue;
                }

                // A citation (w:fldSimple CITATION; Phase 58): what it shows is worked out anew from its source.
                if (element is W.SimpleField citeField && Citations.FromField(citeField.Instruction?.Value) is { } simpleCite)
                {
                    FlushText();
                    var first = citeField.Descendants<W.Run>().FirstOrDefault();
                    var citeProps = baseRun.Over(Resolve(first?.RunProperties?.RunStyle?.Val?.Value).Run).Over(ReadRun(first?.RunProperties));
                    var shown = string.Concat(citeField.Descendants<W.Text>().Select(t => t.Text));
                    runs.Add(Run.ForCitation(simpleCite with { LastShown = shown.Length > 0 ? shown : null }, FormatOf(citeProps) with { Comments = OpenComments() }));
                    continue;
                }

                // A date field (w:fldSimple DATE, TIME, CREATEDATE, SAVEDATE; Phase 52): the date it shows is worked out anew.
                if (element is W.SimpleField dateField && DateFields.FromField(dateField.Instruction?.Value) is { } simpleDate)
                {
                    FlushText();
                    var first = dateField.Descendants<W.Run>().FirstOrDefault();
                    var dateProps = baseRun.Over(Resolve(first?.RunProperties?.RunStyle?.Val?.Value).Run).Over(ReadRun(first?.RunProperties));
                    runs.Add(Run.ForDateField(simpleDate, FormatOf(dateProps) with { Comments = OpenComments() }));
                    continue;
                }

                // An index entry's mark, as a simple field.
                if (element is W.SimpleField xeField && Indexing.FromField(xeField.Instruction?.Value) is { } simpleMark)
                {
                    FlushText();
                    runs.Add(Run.ForIndexMark(simpleMark, FormatOf(baseRun) with { Comments = OpenComments() }));
                    continue;
                }

                // A cross-reference (w:fldSimple REF or PAGEREF): to its bookmark, named once all is read.
                if (element is W.SimpleField refField && CrossReferences.FromField(refField.Instruction?.Value) is { } simpleRef)
                {
                    FlushText();
                    var first = refField.Descendants<W.Run>().FirstOrDefault();
                    var refProps = baseRun.Over(Resolve(first?.RunProperties?.RunStyle?.Val?.Value).Run).Over(ReadRun(first?.RunProperties));
                    var shown = string.Concat(refField.Descendants<W.Text>().Select(t => t.Text));
                    runs.Add(Run.ForCrossRef(new CrossRefContent("bm:" + simpleRef.Bookmark, simpleRef.Kind, shown),
                                             FormatOf(refProps) with { Comments = OpenComments() }));
                    continue;
                }

                // A mail merge field (w:fldSimple): «Name», in its result's lettering, whatever result Word last showed.
                if (element is W.SimpleField merge && MergeFieldName(merge.Instruction?.Value) is { } mergeName)
                {
                    var first = merge.Descendants<W.Run>().FirstOrDefault();
                    var mergeProps = baseRun.Over(Resolve(first?.RunProperties?.RunStyle?.Val?.Value).Run).Over(ReadRun(first?.RunProperties));
                    Append(MailMerge.FieldText(mergeName), FormatOf(mergeProps) with { Comments = OpenComments() });
                    if (!_mergeFields.Contains(mergeName, StringComparer.OrdinalIgnoreCase)) _mergeFields.Add(mergeName);
                    continue;
                }

                var run = (W.Run)element;
                var props = baseRun.Over(Resolve(run.RunProperties?.RunStyle?.Val?.Value).Run).Over(ReadRun(run.RunProperties));
                var format = FormatOf(props) with { Revision = RevisionOf(run), Comments = OpenComments() };

                // A link: a w:hyperlink or HYPERLINK field around the run, or a
                // complex HYPERLINK field whose result it is in. The colour and
                // underline Word's Hyperlink style gives it are the editor's to
                // show, so only the run's own are kept.
                if ((LinkAround(run, part) ?? fields.Where(f => f.InResult).Select(f => Hyperlinks.FieldTarget(f.Instruction.ToString())).FirstOrDefault(a => a != null)) is { } link)
                {
                    var own = FormatOf(baseRun.Over(ReadRun(run.RunProperties)));
                    format = format with { Link = link, Foreground = own.Foreground, Underline = own.Underline };
                }

                foreach (var child in run.ChildElements)
                {
                    // Inside a field: its instruction is not text, its result is.
                    switch (child)
                    {
                        case W.FieldChar { FieldCharType: { } kind }:
                            var k = kind.InnerText;
                            if (k == "begin") fields.Push((new StringBuilder(), false));
                            else if (k == "separate" && fields.Count > 0 && MergeFieldName(fields.Peek().Instruction.ToString()) is { } complexName)
                            {
                                // A mail merge field: «Name» in place of whatever result Word last showed, which is then skipped.
                                Append(MailMerge.FieldText(complexName), format);
                                if (!_mergeFields.Contains(complexName, StringComparer.OrdinalIgnoreCase)) _mergeFields.Add(complexName);
                            }
                            else if (k == "separate" && fields.Count > 0)
                            {
                                if (sequenceDepth == 0 && Captions.FromField(fields.Peek().Instruction.ToString()) is { } complexSeq)
                                {
                                    FlushText();
                                    runs.Add(Run.ForSequence(complexSeq, format));
                                    sequenceDepth = fields.Count;
                                }
                                else if (sequenceDepth == 0 && Citations.FromField(fields.Peek().Instruction.ToString()) is { } complexCite)
                                {
                                    // A citation: as a date, its result worked out anew.
                                    FlushText();
                                    citationAt = runs.Count;
                                    runs.Add(Run.ForCitation(complexCite, format));
                                    sequenceDepth = fields.Count;
                                }
                                else if (sequenceDepth == 0 && DateFields.FromField(fields.Peek().Instruction.ToString()) is { } complexDate)
                                {
                                    // A date field: as a caption's number, the result Word cached is skipped.
                                    FlushText();
                                    runs.Add(Run.ForDateField(complexDate, format));
                                    sequenceDepth = fields.Count;
                                }
                                else if (crossRef == null && CrossReferences.FromField(fields.Peek().Instruction.ToString()) is { } complexRef)
                                {
                                    FlushText();
                                    (crossRef, crossRefDepth, crossRefFormat) = (complexRef, fields.Count, null);
                                    crossRefText.Clear();
                                }
                                fields.Push((fields.Pop().Instruction, true));
                            }
                            else if (k == "end" && fields.Count > 0)
                            {
                                // An index entry's mark: an XE field, which has no result.
                                if (!fields.Peek().InResult && sequenceDepth == 0 && crossRef == null &&
                                    Indexing.FromField(fields.Peek().Instruction.ToString()) is { } complexMark)
                                {
                                    FlushText();
                                    runs.Add(Run.ForIndexMark(complexMark, format with { Comments = OpenComments() }));
                                }
                                if (sequenceDepth > 0 && fields.Count == sequenceDepth) sequenceDepth = 0;
                                if (crossRef is { } finished && fields.Count == crossRefDepth)
                                {
                                    crossRef = null;
                                    runs.Add(Run.ForCrossRef(new CrossRefContent("bm:" + finished.Bookmark, finished.Kind, crossRefText.ToString()),
                                                             crossRefFormat ?? format));
                                }
                                fields.Pop();
                            }
                            continue;
                        case W.FieldCode code when fields.Count > 0:
                            fields.Peek().Instruction.Append(code.Text);
                            continue;
                        case W.DeletedFieldCode deletedCode when fields.Count > 0:
                            fields.Peek().Instruction.Append(deletedCode.Text);
                            continue;
                    }
                    if (fields.Count > 0 && !fields.Peek().InResult) continue;
                    if (sequenceDepth > 0 && fields.Count >= sequenceDepth)
                    {
                        // A citation takes its result's lettering, as Word keeps it.
                        if (citationAt >= 0 && child is W.Text && citationAt < runs.Count && runs[citationAt].Citation is { } pending)
                        {
                            runs[citationAt] = Run.ForCitation(pending, format);
                            citationAt = -1;
                        }
                        continue;
                    }
                    // Hidden text is kept, as hidden text (since Phase 43): it takes no room until formatting marks show it.

                    switch (child)
                    {
                        case W.Text t:
                            Append(TextOf(t), format);
                            break;
                        // Deleted text is still text here, marked deleted.
                        case W.DeletedText d:
                            Append(d.Text, format);
                            break;
                        case W.TabChar:
                        case W.PositionalTab:
                            Append("\t", format);
                            break;
                        case W.NoBreakHyphen:
                            Append(((char)0x2011).ToString(), format);
                            break;
                        case W.SoftHyphen:
                            Append(((char)0x00AD).ToString(), format);   // an optional hyphen (Phase 55)
                            break;
                        case W.Break { Type: { } type } when type.InnerText is "page" or "column":
                            PageBreak(type.InnerText == "page" ? BreakKind.Page : BreakKind.Column);
                            break;
                        // A line break within the paragraph (Word's Shift+Enter).
                        case W.Break:
                        case W.CarriageReturn:
                            Append(TextDocument.LineBreak.ToString(), format);
                            break;
                        // A picture, a text box, an embedded object's preview or a chart, wherever Word put it.
                        case W.Drawing or W.Picture or W.EmbeddedObject or AlternateContent:
                            Graphic(child, format);
                            break;

                        // A footnote's or endnote's reference: the note's text from its part.
                        case W.FootnoteReference { Id.Value: var footnoteId } when Note(NoteKind.Footnote, footnoteId) is { } footnote:
                            FlushText();
                            runs.Add(Run.ForNote(footnote, format with { FontSize = baseFormat.FontSize }));
                            break;
                        case W.EndnoteReference { Id.Value: var endnoteId } when Note(NoteKind.Endnote, endnoteId) is { } endnote:
                            FlushText();
                            runs.Add(Run.ForNote(endnote, format with { FontSize = baseFormat.FontSize }));
                            break;
                    }
                }
            }

            FlushText();
            Add();

            // A changed paragraph mark is the last paragraph's: one a break split this one into ends at the break.
            if (MarkRevisionOf(p) is { } markRevision && result.Count > 0)
                result[^1] = result[^1].WithFormat(result[^1].Format with { MarkRevision = markRevision });
            result.AddRange(after);
            return result;
        }

        /// <summary>How a text box's paragraphs are set off once they are in the text: a thin grey rule round them.</summary>
        private static readonly ParagraphBox TextBoxBox = new() { Border = "#8C8C8C", BorderWidth = 0.75, Edges = BoxEdges.All };

        /// <summary>
        /// A shape's solid fill as #RRGGBB, when it says it plainly: DrawingML's
        /// shape properties (wps:spPr, not the text's), or VML's fillcolor. A
        /// theme colour, a gradient or no fill: null.
        /// </summary>
        private static string? ShapeFill(OpenXmlElement shape)
        {
            foreach (var properties in shape.Descendants().Where(e => e.LocalName == "spPr"))
            {
                if (properties.Elements().FirstOrDefault(e => e.LocalName is "solidFill" or "noFill" or "gradFill" or "pattFill" or "blipFill") is not { LocalName: "solidFill" } solid) return null;
                var rgb = solid.Elements().FirstOrDefault(e => e.LocalName == "srgbClr")?.GetAttributes().FirstOrDefault(a => a.LocalName == "val").Value;
                return rgb is { Length: 6 } ? "#" + rgb.ToUpperInvariant() : null;
            }
            var vml = shape.Descendants().FirstOrDefault(e => e.LocalName is "shape" or "rect" or "roundrect" or "oval");
            var filled = vml?.GetAttributes().FirstOrDefault(a => a.LocalName == "filled").Value;
            var colour = vml?.GetAttributes().FirstOrDefault(a => a.LocalName == "fillcolor").Value;
            return filled is "f" or "false" || colour is not { Length: 7 } || colour[0] != '#' ? null : colour.ToUpperInvariant();
        }

        /// <summary>Whether a colour (#RRGGBB) is so light it would not show on white.</summary>
        private static bool IsLight(string colour)
        {
            if (colour is not { Length: 7 } || colour[0] != '#' || !int.TryParse(colour[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return false;
            var (r, g, b) = ((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
            return 0.299 * r + 0.587 * g + 0.114 * b > 220;
        }

        /// <summary>How far a text box's words sit in from its rule, each side, in points.</summary>
        private const double TextBoxInset = 6;

        /// <summary>The text boxes in a drawing or a VML shape, a box inside a box read with the outer one.</summary>
        private static IEnumerable<W.TextBoxContent> OutermostTextBoxes(OpenXmlElement element)
        {
            foreach (var child in element.ChildElements)
            {
                if (child is W.TextBoxContent content) yield return content;
                else foreach (var inner in OutermostTextBoxes(child)) yield return inner;
            }
        }

        /// <summary>A chart's name (its title, else what Word calls it, "Chart 1"), if the drawing is one; null otherwise.</summary>
        private static string? ChartName(W.Drawing drawing)
        {
            var uri = drawing.Descendants<A.GraphicData>().FirstOrDefault()?.Uri?.Value ?? "";
            if (!uri.Contains("chart", StringComparison.OrdinalIgnoreCase)) return null;
            var properties = drawing.Inline?.DocProperties ?? drawing.Anchor?.GetFirstChild<Dw.DocProperties>();
            var name = properties?.Title?.Value is { Length: > 0 } title ? title
                     : properties?.Description?.Value is { Length: > 0 } description ? description
                     : properties?.Name?.Value is { Length: > 0 } named ? named : "a chart";
            return name;
        }

        /// <summary>
        /// The runs of a paragraph in reading order, through everything that
        /// merely wraps them: links, simple fields (their result), content
        /// controls, smart tags, and tracked insertions, deletions and moves.
        /// Comment ranges' starts and ends come in their places.
        /// </summary>
        /// <summary>A smart tag's runs, as typed runs, through smart tags inside it.</summary>
        private static IEnumerable<OpenXmlElement> SmartTagRuns(OpenXmlElement smartTag)
        {
            foreach (var child in smartTag.ChildElements)
            {
                if (child.LocalName == "smartTag") { foreach (var inner in SmartTagRuns(child)) yield return inner; continue; }
                if (child.LocalName != "r" || child.NamespaceUri != "http://schemas.openxmlformats.org/wordprocessingml/2006/main") continue;
                W.Run? run = null;
                try { run = new W.Run(child.OuterXml); } catch (System.Xml.XmlException) { }
                if (run != null) yield return run;
            }
        }

        /// <summary>How display maths is aligned: its own justification, centred unless it says otherwise.</summary>
        private static ParagraphAlignment MathParagraphAlignment(M.Paragraph paragraph)
        {
            var jc = paragraph.ParagraphProperties?.Justification?.Val?.Value;
            if (jc == M.JustificationValues.Left) return ParagraphAlignment.Left;
            if (jc == M.JustificationValues.Right) return ParagraphAlignment.Right;
            return ParagraphAlignment.Center;
        }

        /// <summary>
        /// A note's text from footnotes.xml or endnotes.xml, by its id, read as
        /// body paragraphs are. Word's own reference mark at its start is not text,
        /// and the space it puts after it is dropped.
        /// </summary>
        private NoteContent? Note(NoteKind kind, long id)
        {
            OpenXmlPart? part = kind == NoteKind.Footnote ? _main.FootnotesPart : _main.EndnotesPart;
            OpenXmlElement? root = kind == NoteKind.Footnote ? _main.FootnotesPart?.Footnotes : _main.EndnotesPart?.Endnotes;
            var element = root?.ChildElements.FirstOrDefault(e =>
                e.GetAttributes().Any(a => a.LocalName == "id" && a.Value == id.ToString(CultureInfo.InvariantCulture)));
            if (element == null || part == null) return null;

            var paragraphs = element.Elements<W.Paragraph>().SelectMany(p => Paragraphs(p, part)).ToList();
            if (paragraphs.Count == 0) return null;

            var first = paragraphs[0];
            if (first.Runs.Count > 0 && !first.Runs[0].IsObject && first.Runs[0].Text.StartsWith(' '))
            {
                var runs = first.Runs.ToList();
                runs[0] = runs[0].WithText(runs[0].Text[1..]);
                paragraphs[0] = new Paragraph(runs, first.Format);
            }
            return new NoteContent { Kind = kind, Paragraphs = paragraphs.Select(p => p.WithFormat(ParagraphFormat.Default)).ToList() };
        }

        /// <summary>The fields' names, in the order met: the document is a mail merge with them.</summary>
        private readonly List<string> _mergeFields = new();

        private static string? MergeFieldName(string? instruction) => MailMerge.FieldNameOf(instruction);

        /// <summary>Whether a paragraph's first content is a page break character (w:br w:type="page").</summary>
        private static bool StartsWithPageBreak(W.Paragraph paragraph)
        {
            foreach (var element in paragraph.Descendants())
            {
                if (element is W.Break { Type.Value: var type } && type == W.BreakValues.Page) return true;
                if (element is W.Text { Text.Length: > 0 } or W.Drawing or W.TabChar) return false;
            }
            return false;
        }

        /// <summary>
        /// The address of the w:hyperlink (by its relationship, in this part) or
        /// HYPERLINK w:fldSimple a run is in; null for none, or a link only to a
        /// place in the document (w:anchor), which #Writer does not keep.
        /// </summary>
        private static string? LinkAround(OpenXmlElement run, OpenXmlPart part)
        {
            foreach (var ancestor in run.Ancestors())
            {
                if (ancestor is W.Paragraph) break;
                if (ancestor is W.Hyperlink { Id.Value: { } id })
                    return part.HyperlinkRelationships.FirstOrDefault(r => r.Id == id)?.Uri.OriginalString;
                if (ancestor is W.Hyperlink { Anchor.Value: { Length: > 0 } anchor })
                    return Hyperlinks.ToBookmark(anchor);   // a place in the document, resolved once all is read
                if (ancestor is W.SimpleField simple && Hyperlinks.FieldTarget(simple.Instruction?.Value) is { } address) return address;
            }
            return null;
        }

        private static IEnumerable<OpenXmlElement> RunsOf(OpenXmlElement container)
        {
            foreach (var child in container.ChildElements)
            {
                switch (child)
                {
                    // Runs, and equations: inline (m:oMath) and display (m:oMathPara).
                    case W.Run or M.OfficeMath or M.Paragraph or W.CommentRangeStart or W.CommentRangeEnd:
                        yield return child;
                        break;
                    case W.ParagraphProperties:
                        break;
                    // A mail merge field whole, to be read as «Name».
                    case W.SimpleField merge when MergeFieldName(merge.Instruction?.Value) != null:
                        yield return child;
                        break;
                    // An index mark whole.
                    case W.SimpleField mark when Indexing.FromField(mark.Instruction?.Value) != null:
                        yield return child;
                        break;
                    // A caption's number whole, to be read as one.
                    case W.SimpleField sequence when Captions.FromField(sequence.Instruction?.Value) != null:
                        yield return child;
                        break;
                    // A citation whole (Phase 58), to be read as one.
                    case W.SimpleField cite when Citations.FromField(cite.Instruction?.Value) != null:
                        yield return child;
                        break;
                    // A date field whole (Phase 52), to be read as one.
                    case W.SimpleField date when DateFields.FromField(date.Instruction?.Value) != null:
                        yield return child;
                        break;
                    // And a cross-reference, to be read as one.
                    case W.SimpleField reference when CrossReferences.FromField(reference.Instruction?.Value) != null:
                        yield return child;
                        break;
                    case W.Hyperlink or W.SimpleField or W.InsertedRun or W.MoveToRun or W.DeletedRun or W.MoveFromRun or
                         W.CustomXmlRun or W.SdtContentRun:
                        foreach (var inner in RunsOf(child)) yield return inner;
                        break;
                    // A smart tag (old Word's, which the library no longer knows by type) only wraps its runs.
                    // Inside it the library knows nothing by type either, so its runs are made runs again from their XML.
                    case OpenXmlUnknownElement { LocalName: "smartTag" } smartTag:
                        foreach (var inner in SmartTagRuns(smartTag)) yield return inner;
                        break;
                    case W.SdtRun sdt when sdt.SdtContentRun != null:
                        foreach (var inner in RunsOf(sdt.SdtContentRun)) yield return inner;
                        break;
                }
            }
        }

        private ParagraphFormat ParagraphFormatOf(ParaProps p, double? directLeft, string? styleId, List<Run> runs, bool listFromStyle = false, bool forStyle = false)
        {
            var list = ListOfWord(p, count: !forStyle);
            var (kind, level, listIndent) = (list.Kind, list.Level, list.Definition?.Level(list.Level).TextAt);

            // A multiple of the font's line, or at least or exactly a height, as Word's rules.
            var rule = p.Line == null || p.LineIsMultiple != false ? LineSpacingRule.Multiple
                     : p.LineAtLeast == true ? LineSpacingRule.AtLeast : LineSpacingRule.Exactly;
            var spacing = rule == LineSpacingRule.Multiple ? p.Line ?? 1.0 : 1.0;

            var left = p.Left ?? 0;
            var format = new ParagraphFormat
            {
                Alignment = p.Align ?? ParagraphAlignment.Left,
                LineSpacing = Math.Clamp(spacing, 0.5, 4),
                LineRule = rule,
                LinePoints = rule == LineSpacingRule.Multiple ? 0 : Math.Clamp(p.Line ?? 12, 1, 1584),
                SpaceBefore = Math.Max(0, p.Before ?? 0),
                SpaceAfter = Math.Max(0, p.After ?? 0),
                IndentLeft = Math.Max(0, left),
                IndentRight = Math.Max(0, p.Right ?? 0),
                FirstLineIndent = p.FirstLine ?? 0,
                StyleName = HeadingByOutline(ModelStyleName(styleId), p.Outline),
                List = kind,
                ListLevel = level,
                Box = p.Box,
                KeepWithNext = p.KeepNext == true,
                KeepTogether = p.KeepLines == true,
                SuppressLineNumbers = p.SuppressLines == true,
                NoHyphenation = p.NoHyphens == true,
                WidowControl = p.Widows != false,   // on unless said off, as Word reads it
                Tabs = p.Tabs is { Count: > 0 } stops ? stops : null,
                Frame = FrameOf(p.Frame),
            };

            // In Word a list paragraph's indent is its own if it has one, else
            // its numbering level's, else its style's; the model adds a level's
            // indent to the paragraph's. So what is kept is whatever the
            // paragraph sits beyond its level's place.
            if (kind != ListKind.None)
            {
                var textAt = listIndent ?? (level + 1) * ParagraphFormat.ListIndentPerLevel;
                var total = directLeft ?? listIndent ?? p.Left ?? textAt;
                format = format with
                {
                    IndentLeft = Math.Max(0, total - textAt),
                    FirstLineIndent = 0,
                    // Its definition (Phase 46): the list it counts in, where its text stands, a restart.
                    ListId = list.Definition?.Id,
                    ListTextAt = list.Definition != null ? textAt : null,
                    ListStartAt = list.StartAt,
                    ListFromStyle = listFromStyle,
                };
            }

            return format;
        }

        /// <summary>A paragraph's list: kind, level, and the indent its level definition gives.</summary>
        private (ListKind Kind, int Level, double? Indent) ListOf(ParaProps p)
        {
            var list = ListOfWord(p, count: false);
            return (list.Kind, list.Level, list.Definition?.Level(list.Level).TextAt);
        }

        /// <summary>
        /// A paragraph's list (Phase 46): its kind and level, the definition its
        /// numbering is (one a Word abstract numbering, so instances of one count
        /// on as Word's do), and a restart where a numbering instance overrides
        /// the level's start and this is its first item there. <paramref name="count"/>
        /// marks that first item as used, for the paragraphs read in order.
        /// </summary>
        private (ListKind Kind, int Level, ListDefinition? Definition, int? StartAt) ListOfWord(ParaProps p, bool count)
        {
            if (p.NumId is not { } numId || numId == 0 || !_nums.TryGetValue(numId, out var num) || ListDefinitionOf(num.AbstractId) is not { } definition)
                return (ListKind.None, 0, null, null);
            var level = Math.Clamp(p.Level ?? 0, 0, 8);
            var own = definition.Level(level);
            if (own.Style == ListNumberStyle.None && own.Pattern.Length == 0) return (ListKind.None, 0, null, null);
            int? startAt = null;
            if (num.Overrides.TryGetValue(level, out var start) && (!count || _overridesUsed.Add((numId, level)))) startAt = count ? start : null;
            return (own.IsBullet ? ListKind.Bullet : ListKind.Number, level, definition, startAt);
        }

        /// <summary>
        /// Numbered headings: a style whose paragraphs have their list from it
        /// carries that list itself, so a new paragraph in it numbers itself.
        /// </summary>
        private void StyleLists()
        {
            foreach (var p in _body.Where(p => p.Format.IsList && p.Format.ListFromStyle && p.Format.StyleName != null))
            {
                if (!_modelStyleSheet.Contains(p.Format.StyleName!)) continue;
                var style = _modelStyleSheet.Get(p.Format.StyleName);
                if (style.Paragraph.IsList) continue;
                _modelStyleSheet = _modelStyleSheet.With(style with
                {
                    Paragraph = style.Paragraph with
                    {
                        List = p.Format.List, ListId = p.Format.ListId, ListLevel = p.Format.ListLevel, ListTextAt = p.Format.ListTextAt, ListFromStyle = true,
                    },
                });
            }
        }

        /// <summary>Numbering instances' level overrides already given to their first item.</summary>
        private readonly HashSet<(int NumId, int Level)> _overridesUsed = new();

        /// <summary>Each abstract numbering read as a list definition, by its id.</summary>
        private readonly Dictionary<int, ListDefinition?> _listDefinitions = new();

        /// <summary>
        /// An abstract numbering as a list definition, put in the document's
        /// sheet: its levels, or, when it names a numbering style, that style's
        /// (a list style, kept under its name).
        /// </summary>
        private ListDefinition? ListDefinitionOf(int abstractId)
        {
            if (_listDefinitions.TryGetValue(abstractId, out var known)) return known;
            _listDefinitions[abstractId] = null;   // not again while it is read
            if (!_abstracts.TryGetValue(abstractId, out var abs)) return null;

            string? styleName = null;
            var levelsFrom = abs;
            if (abs.GetFirstChild<W.NumberingStyleLink>()?.Val?.Value is { } link)
            {
                styleName = _styles.TryGetValue(link, out var linked) ? linked.StyleName?.Val?.Value ?? link : link;
                levelsFrom = _abstracts.Values.FirstOrDefault(a => a.GetFirstChild<W.StyleLink>()?.Val?.Value == link) ?? abs;
            }
            else if (abs.GetFirstChild<W.StyleLink>()?.Val?.Value is { } own)
                styleName = _styles.TryGetValue(own, out var linked) ? linked.StyleName?.Val?.Value ?? own : own;

            var levels = Enumerable.Range(0, ListLibrary.Levels).Select(l => ReadLevel(levelsFrom.Elements<W.Level>().FirstOrDefault(x => x.LevelIndex?.Value == l), l)).ToList();
            var definition = new ListDefinition { Id = $"docx-{abstractId}", Name = styleName, Levels = levels };
            // A list style itself too, by its name, for the gallery.
            if (styleName != null && _modelStyleSheet.List(ListLibrary.StylePrefix + styleName) == null)
                _modelStyleSheet = _modelStyleSheet.WithList(definition with { Id = ListLibrary.StylePrefix + styleName });
            _modelStyleSheet = _modelStyleSheet.WithList(definition);
            return _listDefinitions[abstractId] = definition;
        }

        /// <summary>A Word numbering level as a list level: its number style, text, start, positions, legal numbering, bullet font and linked style.</summary>
        private ListLevelFormat ReadLevel(W.Level? level, int index)
        {
            if (level == null) return ListLibrary.DefaultNumbers.Level(index);
            var style = level.NumberingFormat?.Val?.InnerText switch
            {
                "decimalZero" => ListNumberStyle.DecimalZero,
                "lowerLetter" => ListNumberStyle.LowerLetter,
                "upperLetter" => ListNumberStyle.UpperLetter,
                "lowerRoman" => ListNumberStyle.LowerRoman,
                "upperRoman" => ListNumberStyle.UpperRoman,
                "bullet" => ListNumberStyle.Bullet,
                "none" => ListNumberStyle.None,
                _ => ListNumberStyle.Decimal,
            };
            var text = level.LevelText?.Val?.Value ?? (style == ListNumberStyle.Bullet ? "•" : $"%{index + 1}.");
            var font = level.NumberingSymbolRunProperties?.RunFonts?.Ascii?.Value;
            // Word's own bullets, from symbol fonts, as the characters they show.
            if (style == ListNumberStyle.Bullet && font is "Symbol" && text is "" or "·") (text, font) = ("•", null);
            else if (style == ListNumberStyle.Bullet && font is "Wingdings" && text is "" or "§") (text, font) = ("▪", null);
            var ind = level.PreviousParagraphProperties?.Indentation;
            var left = Twips(ind?.Left?.Value ?? ind?.Start?.Value) ?? ListLibrary.DefaultNumbers.Level(index).TextAt;
            var numberAt = ind?.Hanging?.Value is { } hanging ? left - (Twips(hanging) ?? 0) : ind?.FirstLine?.Value is { } first ? left + (Twips(first) ?? 0) : left;
            var linked = level.ParagraphStyleIdInLevel?.Val?.Value is { } styleId ? ModelStyleName(styleId) : null;
            return new ListLevelFormat
            {
                Style = style,
                Pattern = text,
                Font = style == ListNumberStyle.Bullet ? font : null,
                Start = level.StartNumberingValue?.Val?.Value ?? 1,
                NumberAt = numberAt,
                TextAt = left,
                Align = level.LevelJustification?.Val?.InnerText switch { "right" or "end" => ListNumberAlign.Right, "center" => ListNumberAlign.Center, _ => ListNumberAlign.Left },
                Legal = level.IsLegalNumberingStyle != null && level.IsLegalNumberingStyle.Val?.Value != false,
                LinkedStyle = linked,
            };
        }

        /// <summary>
        /// A paragraph Word counts as a heading by its outline level — its own,
        /// or its style's however far back, as a custom or translated heading
        /// style has — is filed as the heading of that level, its look its own:
        /// so it is in the navigation pane, the contents and the PDF's
        /// bookmarks, as it is in Word's. Levels past the third stay as they are,
        /// and so does a style #Writer knows (an adventure's Area has an outline level).
        /// </summary>
        private static string HeadingByOutline(string styleName, int? outline) =>
            outline is >= 0 and <= 2 && styleName == StyleSheet.NormalStyle   // a style #Writer knows keeps its own name
                ? $"Heading {outline + 1}"
                : styleName;

        private string ModelStyleName(string? styleId)
        {
            if (styleId == null || !_styles.TryGetValue(styleId, out var style)) return StyleSheet.NormalStyle;
            var name = style.StyleName?.Val?.Value ?? "";
            return ModelStyles.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                   ?? OwnStyle(styleId, style, name)
                   ?? StyleSheet.NormalStyle;
        }

        /// <summary>
        /// A paragraph style of the file's own, one #Writer has none of, made a
        /// #Writer style the first time a paragraph uses it: its lettering and
        /// paragraph formatting as Word resolves them, its outline level, and
        /// the style after it. So a style the user made, saved to Word and
        /// opened again, is still theirs. Word's table of contents styles are
        /// #Writer's own business, and stay Normal.
        /// </summary>
        private string? OwnStyle(string styleId, W.Style style, string name)
        {
            if (style.Type?.InnerText != "paragraph" || name.Length == 0 ||
                name.StartsWith("toc ", StringComparison.OrdinalIgnoreCase) || name.Equals("TOC Heading", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("index ", StringComparison.OrdinalIgnoreCase) ||   // and its index styles: index 1 to 9, index heading
                _modelStyleSheet.NameProblem(name) != null)
                return null;

            // Named first, so reading its own formatting finds it and does not come here again.
            ModelStyles = ModelStyles.Append(name).ToList();
            _modelStyleSheet = _modelStyleSheet.With(new ParagraphStyle { Name = name });

            var (para, run) = Resolve(styleId);
            var resolved = _defaultPara.Over(para);
            var format = ParagraphFormatOf(resolved, null, styleId, new List<Run>(), listFromStyle: true, forStyle: true) with { StyleName = name };
            var next = style.NextParagraphStyle?.Val?.Value is { } nextId && _styles.TryGetValue(nextId, out var nextStyle)
                ? nextStyle.StyleName?.Val?.Value : null;
            _modelStyleSheet = _modelStyleSheet.With(new ParagraphStyle
            {
                Name = name,
                Character = FormatOf(_defaultRun.Over(run)),
                Paragraph = format,
                OutlineLevel = resolved.Outline is >= 0 and <= 8 ? resolved.Outline.Value + 1 : 0,
                NextStyle = next != null && !string.Equals(next, name, StringComparison.OrdinalIgnoreCase) ? next : null,
            });
            return name;
        }

        // ---- styles and properties -------------------------------------

        /// <summary>A style's properties with everything it is based on underneath.</summary>
        private (ParaProps Para, RunProps Run) Resolve(string? styleId, int depth = 0)
        {
            if (styleId == null || depth > 20 || !_styles.TryGetValue(styleId, out var style))
                return (new ParaProps(), new RunProps());
            if (_resolved.TryGetValue(styleId, out var known)) return known;

            var (basePara, baseRun) = Resolve(style.BasedOn?.Val?.Value, depth + 1);
            var result = (basePara.Over(ReadPara(style.StyleParagraphProperties)),
                          baseRun.Over(ReadRun(style.StyleRunProperties)));
            _resolved[styleId] = result;
            return result;
        }

        private RunProps? ReadRun(OpenXmlElement? rPr)
        {
            if (rPr == null) return null;

            static bool? On(OpenXmlElement? toggle) => toggle == null ? null :
                toggle.GetAttributes().FirstOrDefault(a => a.LocalName == "val").Value is not { } v ? true :
                v is not ("0" or "false" or "off" or "none");

            var fonts = rPr.GetFirstChild<W.RunFonts>();
            string? font = fonts?.Ascii?.Value ?? fonts?.HighAnsi?.Value;
            if (font == null && (fonts?.AsciiTheme ?? fonts?.HighAnsiTheme) is { } theme)
                font = theme.InnerText?.StartsWith("major", StringComparison.Ordinal) == true ? _majorFont : _minorFont;

            double? size = double.TryParse(rPr.GetFirstChild<W.FontSize>()?.Val?.Value, NumberStyles.Number,
                                           CultureInfo.InvariantCulture, out var half) ? half / 2 : null;

            var underline = rPr.GetFirstChild<W.Underline>();
            bool? underlined = underline == null ? null : underline.Val?.InnerText is not ("none" or null) || underline.Val == null;

            var strike = On(rPr.GetFirstChild<W.Strike>());
            var doubleStrike = On(rPr.GetFirstChild<W.DoubleStrike>());

            string? color = rPr.GetFirstChild<W.Color>()?.Val?.Value is { } c
                ? (c.Equals("auto", StringComparison.OrdinalIgnoreCase) || c.Length != 6 ? "" : "#" + c.ToUpperInvariant())
                : null;

            string? highlight = null;
            if (rPr.GetFirstChild<W.Highlight>()?.Val?.InnerText is { } named)
                highlight = named == "none" ? "" : NamedHighlight(named);
            else if (rPr.GetFirstChild<W.Shading>()?.Fill?.Value is { Length: 6 } fill && !fill.Equals("auto", StringComparison.OrdinalIgnoreCase))
                highlight = "#" + fill.ToUpperInvariant();

            // The underline's style and colour; a style #Writer has not got is the nearest it has.
            UnderlineStyle? underStyle = underline?.Val?.InnerText switch
            {
                null => null,
                "double" => UnderlineStyle.Double,
                "thick" => UnderlineStyle.Thick,
                "dotted" or "dottedHeavy" => UnderlineStyle.Dotted,
                "dash" or "dashedHeavy" or "dashLong" or "dashLongHeavy" or "dotDash" or "dashDotHeavy" or "dotDotDash" or "dashDotDotHeavy" => UnderlineStyle.Dashed,
                "wave" or "wavyHeavy" or "wavyDouble" => UnderlineStyle.Wavy,
                "words" => UnderlineStyle.Words,
                _ => UnderlineStyle.Single,
            };
            string? underColour = underline?.Color?.Value is { } uc
                ? (uc.Equals("auto", StringComparison.OrdinalIgnoreCase) || uc.Length != 6 ? "" : "#" + uc.ToUpperInvariant())
                : null;

            VerticalPosition? position = rPr.GetFirstChild<W.VerticalTextAlignment>()?.Val?.InnerText switch
            {
                null => null,
                "superscript" => VerticalPosition.Superscript,
                "subscript" => VerticalPosition.Subscript,
                _ => VerticalPosition.Normal,
            };

            return new RunProps(font, size, On(rPr.GetFirstChild<W.Bold>()), On(rPr.GetFirstChild<W.Italic>()),
                                underlined, strike ?? doubleStrike, color, highlight, On(rPr.GetFirstChild<W.Vanish>()),
                                underStyle, underColour, position, On(rPr.GetFirstChild<W.SmallCaps>()), On(rPr.GetFirstChild<W.Caps>()));
        }

        private static string NamedHighlight(string name) => name switch
        {
            "yellow" => "#FFFF00",
            "green" => "#00FF00",
            "cyan" => "#00FFFF",
            "magenta" => "#FF00FF",
            "blue" => "#0000FF",
            "red" => "#FF0000",
            "darkBlue" => "#000080",
            "darkCyan" => "#008080",
            "darkGreen" => "#008000",
            "darkMagenta" => "#800080",
            "darkRed" => "#800000",
            "darkYellow" => "#808000",
            "darkGray" => "#808080",
            "lightGray" => "#C0C0C0",
            "black" => "#000000",
            "white" => "#FFFFFF",
            _ => "#FFFF00",
        };

        private static ParaProps? ReadPara(OpenXmlElement? pPr)
        {
            if (pPr == null) return null;

            ParagraphAlignment? align = pPr.GetFirstChild<W.Justification>()?.Val?.InnerText switch
            {
                "center" => ParagraphAlignment.Center,
                "right" or "end" => ParagraphAlignment.Right,
                "both" or "distribute" or "mediumKashida" or "highKashida" or "lowKashida" or "thaiDistribute" => ParagraphAlignment.Justify,
                "left" or "start" => ParagraphAlignment.Left,
                _ => null,
            };

            var ind = pPr.GetFirstChild<W.Indentation>();
            double? first = Twips(ind?.FirstLine?.Value) is { } f ? f :
                            Twips(ind?.Hanging?.Value) is { } h ? -h : null;

            var spacing = pPr.GetFirstChild<W.SpacingBetweenLines>();
            double? line = null;
            bool? multiple = null, atLeast = null;
            if (double.TryParse(spacing?.Line?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var l))
            {
                multiple = spacing!.LineRule?.InnerText is null or "auto";
                atLeast = spacing.LineRule?.InnerText == "atLeast";
                line = multiple == true ? l / 240 : l / 20;
            }

            var numbering = pPr.GetFirstChild<W.NumberingProperties>();
            // Tab stops: each set, or cleared (one the style has, taken away here).
            TabStops? tabs = null;
            List<double>? cleared = null;
            foreach (var tab in pPr.GetFirstChild<W.Tabs>()?.Elements<W.TabStop>() ?? Enumerable.Empty<W.TabStop>())
            {
                if (tab.Position?.Value is not { } position) continue;
                var at = position / 20.0;
                var kind = tab.Val?.InnerText;
                if (kind == "clear") { (cleared ??= new()).Add(at); continue; }
                if (kind is "bar" or "num") continue;
                tabs = (tabs ?? TabStops.None).With(new TabStop(Math.Max(0, at),
                    kind switch { "center" => TabAlignment.Center, "right" or "end" => TabAlignment.Right, "decimal" => TabAlignment.Decimal, _ => TabAlignment.Left },
                    tab.Leader?.InnerText switch { "dot" or "middleDot" => TabLeader.Dots, "hyphen" => TabLeader.Dashes, "underscore" or "heavy" => TabLeader.Line, _ => TabLeader.None }));
            }

            return new ParaProps(
                align,
                Twips(ind?.Left?.Value ?? ind?.Start?.Value),
                Twips(ind?.Right?.Value ?? ind?.End?.Value),
                first,
                Twips(spacing?.Before?.Value),
                Twips(spacing?.After?.Value),
                line, multiple, atLeast,
                numbering?.NumberingId?.Val?.Value,
                numbering?.NumberingLevelReference?.Val?.Value,
                ReadBox(pPr),
                OnOff(pPr.GetFirstChild<W.KeepNext>()),
                OnOff(pPr.GetFirstChild<W.KeepLines>()),
                pPr.GetFirstChild<W.OutlineLevel>()?.Val?.Value,
                OnOff(pPr.GetFirstChild<W.ContextualSpacing>()),
                OnOff(pPr.GetFirstChild<W.WidowControl>()),
                tabs, cleared,
                OnOff(pPr.GetFirstChild<W.SuppressLineNumbers>()),
                OnOff(pPr.GetFirstChild<W.SuppressAutoHyphens>()),
                pPr.GetFirstChild<W.FrameProperties>() is { } framePr
                    ? framePr.GetAttributes().ToDictionary(a => a.LocalName, a => a.Value ?? "")
                    : null);
        }

        /// <summary>
        /// A frame from w:framePr's attributes (Phase 60), or null: none, or a
        /// drop cap's (read as a drop cap). Word's defaults where it says
        /// nothing: across from the column, down from the margin, as tall as its text.
        /// </summary>
        internal static ParagraphFrame? FrameOf(IReadOnlyDictionary<string, string>? attributes)
        {
            if (attributes == null) return null;
            string? Get(string name) => attributes.TryGetValue(name, out var value) ? value : null;
            if (Get("dropCap") is { } drop && drop != "none") return null;
            static double Points(string? twips) =>
                double.TryParse(twips, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t / 20 : 0;
            static FrameAnchor Anchor(string? value) => value switch
            {
                "page" => FrameAnchor.Page,
                "margin" => FrameAnchor.Margin,
                _ => FrameAnchor.Text,
            };
            static FrameAlign Align(string? value) => value switch
            {
                "left" or "top" or "inside" => FrameAlign.Start,
                "center" => FrameAlign.Center,
                "right" or "bottom" or "outside" => FrameAlign.End,
                _ => FrameAlign.None,
            };
            var height = Points(Get("h"));
            return new ParagraphFrame
            {
                Width = Math.Clamp(Points(Get("w")), 0, 31680),
                Height = Math.Clamp(height, 0, 31680),
                ExactHeight = height > 0 && Get("hRule") == "exact",
                HorizontalSpace = Math.Clamp(Points(Get("hSpace")), 0, 1584),
                VerticalSpace = Math.Clamp(Points(Get("vSpace")), 0, 1584),
                HorizontalAnchor = Anchor(Get("hAnchor")),
                VerticalAnchor = Get("vAnchor") is { } v ? Anchor(v) : FrameAnchor.Margin,
                HorizontalAlign = Align(Get("xAlign")),
                VerticalAlign = Get("yAlign") is "inline" ? FrameAlign.None : Align(Get("yAlign")),
                X = Math.Clamp(Points(Get("x")), -31680, 31680),
                Y = Math.Clamp(Points(Get("y")), -31680, 31680),
            };
        }

        /// <summary>An on/off property: on when there, unless it says val="false" or "0"; null when absent.</summary>
        private static bool? OnOff(W.OnOffType? element) => element == null ? null : element.Val?.Value != false;

        /// <summary>
        /// A paragraph's borders and shading as a box: which sides are ruled
        /// (all four, the left alone, or top and bottom), in the colour and
        /// width of the first rule; the shading's fill. Null when it has neither.
        /// </summary>
        private static ParagraphBox? ReadBox(OpenXmlElement pPr)
        {
            static bool Ruled(W.BorderType? b) => b?.Val?.Value is { } v && v != W.BorderValues.Nil && v != W.BorderValues.None;
            var borders = pPr.GetFirstChild<W.ParagraphBorders>();
            var (top, left, bottom, right) = (borders?.TopBorder, borders?.LeftBorder, borders?.BottomBorder, borders?.RightBorder);
            var sides = new W.BorderType?[] { top, left, bottom, right }.Where(Ruled).ToList();
            var fill = pPr.GetFirstChild<W.Shading>()?.Fill?.Value;
            var shaded = fill is { Length: 6 } && !string.Equals(fill, "auto", StringComparison.OrdinalIgnoreCase);
            if (sides.Count == 0 && !shaded) return null;

            var edges = (Ruled(top) ? BoxEdges.Top : 0) | (Ruled(left) ? BoxEdges.Left : 0) |
                        (Ruled(bottom) ? BoxEdges.Bottom : 0) | (Ruled(right) ? BoxEdges.Right : 0);
            var style = sides.FirstOrDefault()?.Val?.Value is { } kind
                ? kind == W.BorderValues.Double || kind == W.BorderValues.Triple || kind == W.BorderValues.ThinThickSmallGap || kind == W.BorderValues.ThickThinSmallGap ? Model.BorderStyle.Double
                : kind == W.BorderValues.Dotted || kind == W.BorderValues.DotDash || kind == W.BorderValues.DotDotDash ? Model.BorderStyle.Dotted
                : kind == W.BorderValues.Dashed || kind == W.BorderValues.DashSmallGap || kind == W.BorderValues.DashDotStroked ? Model.BorderStyle.Dashed
                : Model.BorderStyle.Single
                : Model.BorderStyle.Single;
            var rule = sides.FirstOrDefault();
            var colour = rule?.Color?.Value is { Length: 6 } c && !string.Equals(c, "auto", StringComparison.OrdinalIgnoreCase) ? "#" + c.ToUpperInvariant() : "#000000";
            return new ParagraphBox
            {
                Fill = shaded ? "#" + fill!.ToUpperInvariant() : "",
                Border = colour,
                BorderWidth = sides.Count == 0 ? 0 : (rule?.Size?.Value ?? 4) / 8.0,
                Edges = edges,
                Style = style,
            };
        }

        private static double? Twips(string? value) =>
            double.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var twips) ? twips / 20 : null;

        private static CharacterFormat FormatOf(RunProps p)
        {
            var color = p.Color ?? "";
            return new CharacterFormat
            {
                FontFamily = p.Font is { Length: > 0 } font ? font : "Calibri",
                FontSize = Math.Clamp(p.Size ?? 10, 1, 1638),
                Bold = p.Bold == true,
                Italic = p.Italic == true,
                Underline = p.Underline == true,
                Strikethrough = p.Strike == true,
                // Black is Word's "automatic" too: it follows the theme here.
                Foreground = color == "#000000" ? "" : color,
                Highlight = p.Highlight is { Length: > 0 } h ? h : null,
                UnderlineStyle = p.UnderStyle ?? UnderlineStyle.Single,
                UnderlineColour = p.UnderColour ?? "",
                Position = p.Position ?? VerticalPosition.Normal,
                SmallCaps = p.SmallCaps == true,
                AllCaps = p.AllCaps == true,
                Hidden = p.Hidden == true,
            };
        }

        // ---- pictures ----------------------------------------------------

        private const double EmusPerPoint = 12700;

        private static ImageContent? DrawingImage(W.Drawing drawing, OpenXmlPart part)
        {
            var embed = drawing.Descendants<A.Blip>().FirstOrDefault()?.Embed?.Value;
            var extent = drawing.Inline?.Extent ?? drawing.Anchor?.Extent;
            var description = drawing.Inline?.DocProperties ?? drawing.Anchor?.GetFirstChild<Dw.DocProperties>();

            var image = Picture(embed, part,
                                extent?.Cx?.Value / EmusPerPoint, extent?.Cy?.Value / EmusPerPoint,
                                description?.Description?.Value ?? "");
            if (image == null || drawing.Anchor is not { } anchor) return image;

            // Floating: square, tight and through wrapping are text beside the
            // picture; anything else (in front, behind, top and bottom) is not
            // something the model does, and sits in the line instead.
            var wrap = anchor.GetFirstChild<Dw.WrapSquare>()?.WrapText?.InnerText ??
                       anchor.GetFirstChild<Dw.WrapTight>()?.WrapText?.InnerText ??
                       anchor.GetFirstChild<Dw.WrapThrough>()?.WrapText?.InnerText;
            if (wrap == null) return image;

            var side = wrap switch
            {
                "left" => ImageWrap.Right,    // text only on the left: the picture is on the right
                "right" => ImageWrap.Left,
                _ => anchor.HorizontalPosition?.HorizontalAlignment?.Text switch
                {
                    "right" or "outside" => ImageWrap.Right,
                    "left" or "inside" => ImageWrap.Left,
                    _ => long.TryParse(anchor.HorizontalPosition?.PositionOffset?.Text, out var offset) &&
                         offset / EmusPerPoint > 200 ? ImageWrap.Right : ImageWrap.Left,
                },
            };
            // Tight and through follow the picture's outline; SharpWriter works
            // that out from the picture itself rather than Word's polygon.
            var style = anchor.GetFirstChild<Dw.WrapTight>() != null ? ImageWrapStyle.Tight
                : anchor.GetFirstChild<Dw.WrapThrough>() != null ? ImageWrapStyle.Through
                : ImageWrapStyle.Square;
            return image with { Wrap = side, WrapStyle = style };
        }

        /// <summary>
        /// An old-style VML picture: <c>v:imagedata</c> inside a shape that gives
        /// its size — in a w:pict, or in a w:object, an embedded object's preview.
        /// </summary>
        private static ImageContent? VmlImage(OpenXmlElement picture, OpenXmlPart part)
        {
            var data = picture.Descendants<V.ImageData>().FirstOrDefault();
            if (data?.RelationshipId?.Value is not { } id) return null;

            var style = picture.Descendants<V.Shape>().FirstOrDefault()?.Style?.Value ?? "";
            double? Length(string name)
            {
                var match = System.Text.RegularExpressions.Regex.Match(style, name + @"\s*:\s*([\d.]+)(pt|in|px)?");
                if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) return null;
                return match.Groups[2].Value switch { "in" => v * 72, "px" => v * 0.75, _ => v };
            }

            return Picture(id, part, Length("width"), Length("height"), data.Title?.Value ?? "");
        }

        private static ImageContent? Picture(string? relationshipId, OpenXmlPart part, double? width, double? height, string alt)
        {
            if (relationshipId == null) return null;

            ImagePart image;
            try { image = (ImagePart)part.GetPartById(relationshipId); }
            catch { return null; }

            var format = image.ContentType.ToLowerInvariant() switch
            {
                "image/png" => "png",
                "image/jpeg" or "image/jpg" => "jpeg",
                "image/gif" => "gif",
                "image/bmp" => "bmp",
                _ => null,   // EMF, WMF, TIFF and the like: converted below, where the app can
            };

            byte[] bytes;
            using (var stream = image.GetStream(FileMode.Open, FileAccess.Read))
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                bytes = copy.ToArray();
            }

            // A picture nothing here can draw, made a PNG by whatever the app has for it
            // (Windows' own decoders: ConvertPicture); without one, left out as before.
            if (format == null)
            {
                if (ConvertPicture?.Invoke(bytes, image.ContentType, width, height) is not { Length: > 0 } png) return null;
                (bytes, format) = (png, "png");
            }

            var (pixelWidth, pixelHeight) = ImageSize.Of(bytes, format);
            if (pixelWidth <= 0 || pixelHeight <= 0) return null;

            var (naturalWidth, naturalHeight) = ImageContent.NaturalSize(pixelWidth, pixelHeight);
            return new ImageContent
            {
                Data = Convert.ToBase64String(bytes),
                Format = format,
                PixelWidth = pixelWidth,
                PixelHeight = pixelHeight,
                Width = Math.Clamp(width is > 0 ? width.Value : naturalWidth, 4, 4000),
                Height = Math.Clamp(height is > 0 ? height.Value : naturalHeight, 4, 4000),
                AltText = alt,
            };
        }

        // ---- tables ------------------------------------------------------

        private sealed class Owner
        {
            public int Row, Column, RowSpan = 1, ColumnSpan = 1;
            public List<Paragraph> Paragraphs = new();
        }

        /// <summary>
        /// A table's rows, through the content controls and custom XML that can
        /// wrap them (w:sdt, w:customXml around w:tr), as a form or a cover page has.
        /// </summary>
        private static IEnumerable<W.TableRow> RowsOf(OpenXmlElement table)
        {
            foreach (var child in table.ChildElements)
            {
                switch (child)
                {
                    case W.TableRow row: yield return row; break;
                    case W.SdtRow sdt when sdt.SdtContentRow != null: foreach (var row in RowsOf(sdt.SdtContentRow)) yield return row; break;
                    case W.CustomXmlRow custom: foreach (var row in RowsOf(custom)) yield return row; break;
                }
            }
        }

        /// <summary>A row's cells, likewise through the content controls and custom XML around them.</summary>
        private static IEnumerable<W.TableCell> CellsOf(OpenXmlElement row)
        {
            foreach (var child in row.ChildElements)
            {
                switch (child)
                {
                    case W.TableCell cell: yield return cell; break;
                    case W.SdtCell sdt when sdt.SdtContentCell != null: foreach (var cell in CellsOf(sdt.SdtContentCell)) yield return cell; break;
                    case W.CustomXmlCell custom: foreach (var cell in CellsOf(custom)) yield return cell; break;
                }
            }
        }

        /// <summary>A table's paragraphs, cell by cell, each tagged with this table's level above any it already has.</summary>
        private List<Paragraph> ReadTable(W.Table table)
        {
            var properties = table.GetFirstChild<W.TableProperties>();
            var styleProperties = TableStyleProperties(properties?.TableStyle?.Val?.Value);

            var grid = table.GetFirstChild<W.TableGrid>()?.Elements<W.GridColumn>()
                .Select(g => Twips(g.Width?.Value) ?? 0).ToList() ?? new List<double>();

            var rows = RowsOf(table).ToList();
            if (rows.Count == 0) return new List<Paragraph>();

            var columnCount = Math.Max(grid.Count, rows.Max(r =>
                (r.TableRowProperties?.GetFirstChild<W.GridBefore>()?.Val?.Value ?? 0) +
                CellsOf(r).Sum(c => Math.Max(1, c.TableCellProperties?.GridSpan?.Val?.Value ?? 1))));
            // Word's own limits, not the Insert Table dialog's: a file's table comes in whole.
            columnCount = Math.Clamp(columnCount, 1, MostColumns);
            var rowCount = Math.Min(rows.Count, MostRows);

            var owners = new Owner?[rowCount, columnCount];
            var anchors = new List<Owner>();

            for (var r = 0; r < rowCount; r++)
            {
                var column = Math.Clamp(rows[r].TableRowProperties?.GetFirstChild<W.GridBefore>()?.Val?.Value ?? 0, 0, columnCount - 1);
                foreach (var cell in CellsOf(rows[r]))
                {
                    if (column >= columnCount) break;
                    var span = Math.Clamp(cell.TableCellProperties?.GridSpan?.Val?.Value ?? 1, 1, columnCount - column);

                    var content = new List<Paragraph>();
                    Blocks(cell.ChildElements, content, inCell: true);

                    var merge = cell.TableCellProperties?.VerticalMerge;
                    var continues = merge != null && merge.Val?.InnerText != "restart";

                    Owner owner;
                    if (continues && r > 0 && owners[r - 1, column] is { } above && above.Column == column)
                    {
                        owner = above;
                        owner.RowSpan = r - owner.Row + 1;
                        owner.Paragraphs.AddRange(content.Where(p => p.Length > 0));
                    }
                    else
                    {
                        owner = new Owner { Row = r, Column = column, ColumnSpan = span, Paragraphs = content };
                        anchors.Add(owner);
                    }

                    for (var c = column; c < column + span; c++) owners[r, c] = owner;
                    column += span;
                }

                for (var c = 0; c < columnCount; c++)
                {
                    if (owners[r, c] != null) continue;
                    var filler = new Owner { Row = r, Column = c };
                    owners[r, c] = filler;
                    anchors.Add(filler);
                }
            }

            // Borders: the table's own, else its style's.
            var borders = properties?.TableBorders ?? styleProperties?.TableBorders;
            var edge = (OpenXmlElement?)borders?.TopBorder ?? (OpenXmlElement?)borders?.InsideHorizontalBorder ?? borders?.LeftBorder;
            var edgeKind = edge?.GetAttributes().FirstOrDefault(a => a.LocalName == "val").Value;
            var edgeSize = edge?.GetAttributes().FirstOrDefault(a => a.LocalName == "sz").Value;
            var edgeColor = edge?.GetAttributes().FirstOrDefault(a => a.LocalName == "color").Value;
            var borderWidth = edge == null || edgeKind is "none" or "nil" ? 0 :
                double.TryParse(edgeSize, NumberStyles.Number, CultureInfo.InvariantCulture, out var eighths) ? eighths / 8 : 0.5;

            var margins = properties?.TableCellMarginDefault ?? styleProperties?.TableCellMarginDefault;
            var padding = margins?.TableCellLeftMargin?.Width?.Value is short leftTwips ? leftTwips / 20.0 : Twips(margins?.StartMargin?.Width?.Value) ?? 5.4;

            // Above and below: as the table says; else none, Word's default, in
            // another program's file. #Writer's before 0.29 wrote no such margin
            // and padded all round; it wrote no docProps/app.xml either.
            var padAbove = Twips(margins?.TopMargin?.Width?.Value) ?? (FromAnotherProgram ? 0 : (double?)null);

            var firstRow = rows[0];

            // Header rows: those marked w:tblHeader, running down from the top.
            var headerRows = rows.TakeWhile(row => row.TableRowProperties?.GetFirstChild<W.TableHeader>() is { } th &&
                                                   th.Val?.InnerText is not ("0" or "false" or "off")).Count();
            var shading = CellsOf(firstRow).Select(c => c.TableCellProperties?.Shading?.Fill?.Value)
                .FirstOrDefault(f => f is { Length: 6 } && !f.Equals("auto", StringComparison.OrdinalIgnoreCase));

            var widths = grid.Count == columnCount && grid.All(w => w > 0) ? grid : new List<double>();

            // How Word fits its columns (Phase 61): 100% of the text is to the window; a fixed
            // layout is fixed; no layout, an auto width and auto cells is to the contents.
            var tablePr = table.GetFirstChild<W.TableProperties>();
            var tableWidth = tablePr?.GetFirstChild<W.TableWidth>();
            var fit = tableWidth?.Type?.InnerText == "pct" && int.TryParse(tableWidth.Width?.Value?.TrimEnd('%'), out var share) && share >= 4900
                ? TableFit.Window
                : tablePr?.GetFirstChild<W.TableLayout>()?.Type?.InnerText == "fixed"
                    ? TableFit.Fixed
                    : tableWidth?.Type?.InnerText is null or "auto" &&
                      rows.SelectMany(CellsOf).All(c => c.TableCellProperties?.TableCellWidth is not { } w || w.Type?.InnerText is "auto" or "nil" || w.Width?.Value == "0")
                        ? TableFit.Contents
                        : TableFit.Fixed;

            // Its style (Phase 61.2): Word's gallery's by name, else one of the document's own, read from its definition.
            string? styleName = null;
            if (tablePr?.GetFirstChild<W.TableStyle>()?.Val?.Value is { } styleId && _styles.TryGetValue(styleId, out var tableStyle) &&
                tableStyle.Type?.InnerText == "table")
            {
                var parsed = TableStyles.Parse(System.Xml.Linq.XElement.Parse(tableStyle.OuterXml));
                var named = TableStyles.Gallery.FirstOrDefault(g => TableStyles.Same(g.Name, parsed.Name) ||
                                                                    g.Name == "Table Grid Light" && TableStyles.Same(parsed.Name, "Grid Table Light"));
                if (named != null) styleName = named.Name;
                else if (parsed.Parts.Count > 0 || parsed.Borders.Top != null || parsed.Borders.InsideH != null)
                {
                    OwnTableStyles[parsed.Name] = parsed;
                    styleName = parsed.Name;
                }
            }
            var lookElement = tablePr?.GetFirstChild<W.TableLook>();
            TableLook? look = null;
            if (styleName != null && lookElement != null)
            {
                // Word 2010's attributes, or the older bits of its val.
                var bits = int.TryParse(lookElement.Val?.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : 0x04A0;
                look = new TableLook
                {
                    HeaderRow = lookElement.FirstRow?.Value ?? (bits & 0x20) != 0,
                    TotalRow = lookElement.LastRow?.Value ?? (bits & 0x40) != 0,
                    FirstColumn = lookElement.FirstColumn?.Value ?? (bits & 0x80) != 0,
                    LastColumn = lookElement.LastColumn?.Value ?? (bits & 0x100) != 0,
                    BandedRows = !(lookElement.NoHorizontalBand?.Value ?? (bits & 0x200) != 0),
                    BandedColumns = !(lookElement.NoVerticalBand?.Value ?? (bits & 0x400) != 0),
                };
                if (look == TableLook.Default) look = null;
            }

            var format = new TableFormat
            {
                StyleName = styleName,
                Look = look,
                Fit = fit,
                Id = ++_tableId,
                RowCount = rowCount,
                ColumnCount = columnCount,
                ColumnWidths = widths,
                BorderWidth = borderWidth,
                BorderColor = edgeColor is { Length: 6 } ink && !ink.Equals("auto", StringComparison.OrdinalIgnoreCase)
                    ? "#" + ink.ToUpperInvariant() : "#000000",
                CellPadding = Math.Clamp(padding, 0, 36),
                CellPaddingVertical = padAbove is { } vertical ? Math.Clamp(vertical, 0, 36) : null,
                HeaderRows = headerRows,
                HeaderShading = shading != null ? "#" + shading.ToUpperInvariant() : "",
                // Each row's w:trHeight (Phase 60): at least it unless hRule says exact; "auto" is none.
                RowHeights = rows.Count == rowCount && rows.Any(r => r.TableRowProperties?.GetFirstChild<W.TableRowHeight>() != null)
                    ? rows.Select(r => r.TableRowProperties?.GetFirstChild<W.TableRowHeight>() is { Val.Value: var twips } height && twips > 0
                        ? height.HeightType?.InnerText switch
                        {
                            "exact" => -Math.Min(twips / 20.0, 1584),
                            "auto" => 0,
                            _ => Math.Min(twips / 20.0, 1584),
                        }
                        : 0).ToList()
                    : new List<double>(),
            };

            var result = new List<Paragraph>();
            foreach (var owner in anchors.OrderBy(a => a.Row).ThenBy(a => a.Column))
            {
                var reference = new TableCellRef
                {
                    Row = owner.Row,
                    Column = owner.Column,
                    RowSpan = Math.Clamp(owner.RowSpan, 1, rowCount - owner.Row),
                    ColumnSpan = Math.Clamp(owner.ColumnSpan, 1, columnCount - owner.Column),
                };
                var paragraphs = owner.Paragraphs.Count > 0
                    ? owner.Paragraphs
                    : new List<Paragraph> { new(Array.Empty<Run>(), new ParagraphFormat()) };
                // This table's level, outermost of the paragraph's: anything
                // already there is a table nested in this cell.
                var here = new TableLevel(format, reference);
                foreach (var paragraph in paragraphs)
                    result.Add(paragraph.WithFormat(paragraph.Format
                        .WithTableLevels(new[] { here }.Concat(paragraph.Format.TableLevels()).ToArray())));
            }
            return result;
        }

        private W.StyleTableProperties? TableStyleProperties(string? styleId)
        {
            for (var depth = 0; styleId != null && depth < 20 && _styles.TryGetValue(styleId, out var style); depth++)
            {
                if (style.StyleTableProperties is { } properties &&
                    (properties.TableBorders != null || properties.TableCellMarginDefault != null))
                    return properties;
                styleId = style.BasedOn?.Val?.Value;
            }
            return null;
        }

        // ---- headers and footers ------------------------------------------

        /// <summary>
        /// Every section: one ends at each paragraph whose properties carry a
        /// w:sectPr, and the last is the body's own. A section's w:type says
        /// how it begins, which in the model belongs to the break before it.
        /// </summary>
        private SectionFormat ReadSections(W.Body? body)
        {
            var final = body?.Elements<W.SectionProperties>().LastOrDefault();
            // An index in the last section: the section around it is that one.
            if (_indexHead != null && _indexColumns == 0) (final, _indexHead) = (_indexHead, null);
            for (var i = 0; i < _breaks.Count; i++)
            {
                var (paragraph, properties) = _breaks[i];
                var next = i + 1 < _breaks.Count ? _breaks[i + 1].Properties : final;
                var start = next?.GetFirstChild<W.SectionType>()?.Val?.InnerText switch
                {
                    "continuous" => SectionStart.Continuous,
                    "oddPage" => SectionStart.OddPage,
                    "evenPage" => SectionStart.EvenPage,
                    _ => SectionStart.NextPage,
                };

                var format = Section(properties, i) with { Break = start };
                _body[paragraph] = _body[paragraph].WithFormat(_body[paragraph].Format with { SectionEnd = format });
            }

            return Section(final, _breaks.Count);
        }

        /// <summary>
        /// One section from its w:sectPr: its page, and its header and footer.
        /// No default reference means none of its own: after the first
        /// section, that is Word's "same as previous".
        /// </summary>
        private SectionFormat Section(W.SectionProperties? section, int index)
        {
            if (section == null) return new SectionFormat { Setup = _defaultSetup, HeaderLinked = index > 0, FooterLinked = index > 0 };

            static double? Twip(string? value) =>
                double.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var twips) ? twips / 20 : null;

            var size = section.GetFirstChild<W.PageSize>();
            var margin = section.GetFirstChild<W.PageMargin>();
            var setup = ImportedPage.From(_defaultSetup,
                size?.Width?.Value / 20.0, size?.Height?.Value / 20.0,
                margin?.Left?.Value / 20.0, margin?.Right?.Value / 20.0,
                margin?.Top?.Value / 20.0, margin?.Bottom?.Value / 20.0);

            // Newspaper columns, when there are more than one. Unequal ones
            // (w:equalWidth="0") list each w:col, and may leave w:num out.
            if (section.GetFirstChild<W.Columns>() is { } cols)
            {
                var each = cols.Elements<W.Column>().ToList();
                var unequal = cols.EqualWidth?.Value == false && each.Count > 1;
                var count = unequal ? each.Count : cols.ColumnCount?.Value ?? 1;
                if (count > 1)
                {
                    var widths = each.Select(c => Twip(c.Width?.Value) ?? 0).ToList();
                    setup = (setup with
                    {
                        Columns = count,
                        ColumnSpacing = (unequal ? Twip(each[0].Space?.Value) : null) ?? Twip(cols.Space?.Value) ?? 36,
                        LineBetween = cols.Separator?.Value == true,
                        ColumnShares = unequal && widths.All(w => w > 0) ? new ColumnShares(widths) : null,
                    }).Sanitized();
                }
            }

            var titlePage = section.GetFirstChild<W.TitlePage>() is { } tp && tp.Val?.Value != false;

            OpenXmlPart? Part(string? id)
            {
                if (id == null) return null;
                try { return _main.GetPartById(id); } catch { return null; }
            }

            // The all-pages ("default") one; the first page's own is not kept.
            static bool IsDefault(EnumValue<W.HeaderFooterValues>? type) => type == null || type.InnerText == "default";

            var headerReference = section.Elements<W.HeaderReference>().FirstOrDefault(h => IsDefault(h.Type));
            var footerReference = section.Elements<W.FooterReference>().FirstOrDefault(f => IsDefault(f.Type));

            PageFurniture Own(PageFurniture furniture) =>
                furniture.IsEmpty ? furniture : furniture with { ShowOnFirstPage = !titlePage };

            // The first page's and the even pages' own (Phase 47).
            PageFurniture? HeaderOf(string kind) =>
                section.Elements<W.HeaderReference>().FirstOrDefault(r => r.Type?.InnerText == kind) is { } r &&
                Part(r.Id?.Value) is HeaderPart { Header: { } x } p ? Furniture(x, p) : null;
            PageFurniture? FooterOf(string kind) =>
                section.Elements<W.FooterReference>().FirstOrDefault(r => r.Type?.InnerText == kind) is { } r &&
                Part(r.Id?.Value) is FooterPart { Footer: { } x } p ? Furniture(x, p) : null;
            var firstHeader = titlePage ? HeaderOf("first") : null;
            var firstFooter = titlePage ? FooterOf("first") : null;
            // A first page with something of its own is a different first page; a bare one is the header left off it, as before.
            var differentFirst = titlePage && (firstHeader is { IsEmpty: false } || firstFooter is { IsEmpty: false });

            var header = Part(headerReference?.Id?.Value) is HeaderPart { Header: { } h } headerPart
                ? (differentFirst ? Furniture(h, headerPart) : Own(Furniture(h, headerPart))) : PageFurniture.Empty;
            var footer = Part(footerReference?.Id?.Value) is FooterPart { Footer: { } f } footerPart
                ? (differentFirst ? Furniture(f, footerPart) : Own(Furniture(f, footerPart))) : PageFurniture.Empty;

            return new SectionFormat
            {
                Setup = setup,
                Header = header,
                Footer = footer,
                DifferentFirst = differentFirst,
                FirstHeader = differentFirst ? firstHeader ?? PageFurniture.Empty : null,
                FirstFooter = differentFirst ? firstFooter ?? PageFurniture.Empty : null,
                OddEven = _oddEvenHeaders,
                EvenHeader = HeaderOf("even"),
                EvenFooter = FooterOf("even"),
                HeaderLinked = headerReference == null && index > 0,
                FooterLinked = footerReference == null && index > 0,

                // A watermark in the headers and a page border (Phase 53).
                Watermark = SectionWatermark(section, setup, index, Part),
                PageBorder = PageBorderOf(section),
                LineNumbers = LineNumbersOf(section),

                // A start number restarts the section's page numbering; without one it carries on.
                PageNumberStart = section.GetFirstChild<W.PageNumberType>()?.Start?.Value is int start
                    ? Math.Clamp(start, 0, SectionFormat.MaximumPageNumberStart)
                    : null,

                // How the numbers are written; anything SharpWriter has no form for stays figures.
                PageNumberFormat = section.GetFirstChild<W.PageNumberType>()?.Format?.InnerText switch
                {
                    "lowerRoman" => PageNumberFormat.LowerRoman,
                    "upperRoman" => PageNumberFormat.UpperRoman,
                    "lowerLetter" => PageNumberFormat.LowerLetter,
                    "upperLetter" => PageNumberFormat.UpperLetter,
                    _ => PageNumberFormat.Decimal,
                },
            };
        }

        /// <summary>
        /// The paragraphs read with Word's "Don't add space between paragraphs
        /// of the same style" (w:contextualSpacing), and their Word style.
        /// </summary>
        private readonly Dictionary<Paragraph, string> _contextual = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Word's contextual spacing, applied once on reading: such a paragraph
        /// adds no space before or after where its neighbour is of its style,
        /// as a list's items sit close. The model has no such setting; the
        /// spacing it leaves out is simply not there.
        /// </summary>
        private void ContextualSpacing()
        {
            if (_contextual.Count == 0) return;
            var styles = _body.Select(p => (Style: _contextual.TryGetValue(p, out var s) ? s : null, Contextual: _contextual.ContainsKey(p))).ToList();
            string StyleAt(int i) => styles[i].Style ?? "\0" + i;   // a paragraph not recorded matches none
            for (var i = 0; i + 1 < _body.Count; i++)
            {
                if (_body[i].Format.InTable != _body[i + 1].Format.InTable || StyleAt(i) != StyleAt(i + 1)) continue;
                if (styles[i].Contextual && _body[i].Format.SpaceAfter > 0)
                    Replace(i, _body[i].Format with { SpaceAfter = 0 });
                if (styles[i + 1].Contextual && _body[i + 1].Format.SpaceBefore > 0)
                    Replace(i + 1, _body[i + 1].Format with { SpaceBefore = 0 });
            }

            // The paragraph made anew is still the one a page break was alone in.
            void Replace(int i, ParagraphFormat format)
            {
                var old = _body[i];
                _body[i] = old.WithFormat(format);
                if (_breakOnly.Remove(old)) _breakOnly.Add(_body[i]);
            }
        }

        /// <summary>
        /// An empty paragraph whose mark is a section break (Word's Insert >
        /// Break > Continuous makes one): Word sets the mark at the end of the
        /// line before and gives it no height, spacing and all, so the next
        /// section starts straight below. Here the paragraph before ends the
        /// section instead and the empty one goes, when that paragraph is the
        /// body's and ends no section of its own.
        /// </summary>
        private void SectionMarksOnTheirOwn()
        {
            for (var b = 0; b < _breaks.Count; b++)
            {
                var at = _breaks[b].Paragraph;
                if (at < 1 || at >= _body.Count) continue;
                var (here, before) = (_body[at], _body[at - 1]);
                if (here.Length > 0 || here.Format.InTable || here.Format.Box != null || here.Format.BreakBefore != BreakKind.None ||
                    before.Format.InTable || _breaks.Any(x => x.Paragraph == at - 1)) continue;

                _body.RemoveAt(at);
                for (var k = 0; k < _breaks.Count; k++)
                    if (_breaks[k].Paragraph >= at) _breaks[k] = (_breaks[k].Paragraph - 1, _breaks[k].Properties);
            }
        }

        /// <summary>
        /// Whether another program wrote the file: Word, LibreOffice and the
        /// libraries write docProps/app.xml, naming themselves; #Writer did not.
        /// </summary>
        private bool FromAnotherProgram =>
            _main.OpenXmlPackage is WordprocessingDocument { ExtendedFilePropertiesPart: { } app } &&
            !(app.Properties?.Application?.Text ?? "").Contains("SharpWriter", StringComparison.OrdinalIgnoreCase);

        /// <summary>The empty paragraphs left by a page break character with nothing after it.</summary>
        private readonly HashSet<Paragraph> _breakOnly = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// A paragraph that is nothing but a page break (Word's Ctrl+Enter makes
        /// one): Word keeps its mark on the page the break ends, and the next
        /// paragraph starts the new page, with no empty line above it. So the
        /// break moves to that paragraph, when it is the body's and has none.
        /// </summary>
        private void BreaksOnTheirOwn()
        {
            if (_breakOnly.Count == 0) return;
            for (var i = 0; i + 1 < _body.Count; i++)
            {
                // One that ends a section too hands its break to the next section's first paragraph.
                var (here, next) = (_body[i], _body[i + 1]);
                if (!_breakOnly.Contains(here) || here.Format.InTable ||
                    next.Format.InTable || next.Format.BreakBefore != BreakKind.None) continue;
                _body[i] = here.WithFormat(here.Format with { BreakBefore = BreakKind.None });
                _body[i + 1] = next.WithFormat(next.Format with { BreakBefore = BreakKind.Page });
            }
        }

        /// <summary>Where each section but the last ends: a body paragraph, and its w:sectPr.</summary>
        private readonly List<(int Paragraph, W.SectionProperties Properties)> _breaks = new();

        /// <summary>
        /// A header's text, as SharpWriter's three slots. Page-number fields
        /// stay fields — {page} and {pages} — rather than the number Word last
        /// showed; anything else is its text.
        /// </summary>
        private PageFurniture Furniture(OpenXmlCompositeElement root, OpenXmlPart part)
        {
            var text = new StringBuilder();
            CharacterFormat? format = null;
            ParagraphAlignment? alignment = null;

            foreach (var paragraph in root.Descendants<W.Paragraph>())
            {
                if (text.Length > 0) text.Append(' ');
                var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? _defaultParagraphStyle;
                var (stylePara, styleRun) = Resolve(styleId);
                alignment ??= _defaultPara.Over(stylePara).Over(ReadPara(paragraph.ParagraphProperties)).Align;
                var baseRun = _defaultRun.Over(styleRun);

                var field = new StringBuilder();
                var depth = 0;
                var inResult = false;
                var emitted = false;

                foreach (var element in paragraph.Descendants())
                {
                    switch (element)
                    {
                        case W.SimpleField simple when FieldToken(simple.Instruction?.Value) is { } token:
                            text.Append(token);
                            continue;
                        case W.FieldChar { FieldCharType: { } kind }:
                            switch (kind.InnerText)
                            {
                                case "begin":
                                    depth++;
                                    field.Clear();
                                    inResult = false;
                                    emitted = false;
                                    break;
                                case "separate":
                                    inResult = true;
                                    if (FieldToken(field.ToString()) is { } token) { text.Append(token); emitted = true; }
                                    break;
                                case "end":
                                    if (!emitted && FieldToken(field.ToString()) is { } late) text.Append(late);
                                    depth = Math.Max(0, depth - 1);
                                    inResult = false;
                                    emitted = false;
                                    break;
                            }
                            continue;
                        case W.FieldCode code when depth > 0:
                            field.Append(code.Text);
                            continue;
                    }

                    // A page field's result is the number Word last showed: not kept.
                    if (depth > 0 && (!inResult || emitted)) continue;
                    if (element.Ancestors<W.SimpleField>().Any(s => FieldToken(s.Instruction?.Value) != null)) continue;

                    switch (element)
                    {
                        case W.Text t:
                            if (t.Parent is W.Run run)
                                format ??= FormatOf(baseRun.Over(Resolve(run.RunProperties?.RunStyle?.Val?.Value).Run).Over(ReadRun(run.RunProperties)));
                            text.Append(TextOf(t));
                            break;
                        case W.TabChar or W.PositionalTab:
                            text.Append('\t');
                            break;
                    }
                }
            }

            var furniture = FurnitureSlots.From(text.ToString(), alignment ?? ParagraphAlignment.Left);
            return format == null ? furniture : furniture with { Format = format with { Highlight = null } };
        }

        private static string? FieldToken(string? instruction)
        {
            var name = instruction?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant();
            return name switch
            {
                "PAGE" => PageFields.Page,
                "NUMPAGES" or "SECTIONPAGES" => PageFields.PageCount,
                _ => null,
            };
        }
    }
}
