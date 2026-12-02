using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SharpWriter.Model;

/// <summary>
/// The native document format (.swdoc): the run tree as JSON.
///
/// Saving as .txt flattens everything to plain text, so without this there was
/// no way to reopen a document and get its formatting back. JSON keeps it
/// diffable and readable rather than opaque.
/// </summary>
public static class DocumentFile
{
    public const string Extension = "swdoc";

    /// <summary>Bumped when the shape changes in a way older readers cannot handle.</summary>
    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },

        // Null, not WhenWritingDefault. That compares against the CLR default
        // rather than the property's own initialiser, so any property whose
        // initialiser differs — ShowOnFirstPage (true), TableFormat.BorderWidth
        // (0.75) — silently vanished when set to false or 0 and came back at
        // its initialiser. Turning table borders off did not survive a save.
        // Callers still null out whole blocks that match the default.
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class DocumentDto
    {
        public int Version { get; set; } = CurrentVersion;
        public string Generator { get; set; } = "SharpWriter";

        /// <summary>
        /// The document's styles. Null in files written before styles existed;
        /// those load with the built-in set, which is what their paragraphs
        /// were formatted against anyway.
        /// </summary>
        public List<ParagraphStyle>? Styles { get; set; }

        /// <summary>The document's list definitions (Phase 46); null when it has none of its own.</summary>
        public List<ListDefinition>? Lists { get; set; }

        /// <summary>Null in files written before headers and footers existed.</summary>
        public PageFurniture? Header { get; set; }
        public PageFurniture? Footer { get; set; }

        /// <summary>
        /// The last section's page. Null in files written before documents
        /// carried their own page setup; those open with the caller's default.
        /// Earlier sections keep theirs on the paragraph marks that end them.
        /// </summary>
        public PageSetup? PageSetup { get; set; }

        /// <summary>The last section uses the previous one's header or footer.</summary>
        public bool? HeaderLinked { get; set; }
        public bool? FooterLinked { get; set; }

        /// <summary>The last section restarts page numbering at this number.</summary>
        public int? PageNumberStart { get; set; }

        /// <summary>The last section's page-number format, when not plain figures.</summary>
        public PageNumberFormat? PageNumberFormat { get; set; }

        /// <summary>The last section's odd and even pages and first page, with their own headers and footers (Phase 47); null when it has none.</summary>
        public bool? OddEven { get; set; }
        public PageFurniture? EvenHeader { get; set; }
        public PageFurniture? EvenFooter { get; set; }
        public bool? DifferentFirst { get; set; }
        public PageFurniture? FirstHeader { get; set; }
        public PageFurniture? FirstFooter { get; set; }

        /// <summary>The last section's watermark and page border (Phase 53); null for none.</summary>
        public Watermark? Watermark { get; set; }
        public PageBorder? PageBorder { get; set; }

        /// <summary>The last section's line numbers (Phase 54); null for none.</summary>
        public LineNumbering? LineNumbers { get; set; }

        /// <summary>The game system, when the document is an adventure.</summary>
        public AdventureSettings? Adventure { get; set; }

        /// <summary>The comments and replies; null when there are none.</summary>
        public List<Comment>? Comments { get; set; }

        /// <summary>True when edits are tracked; null otherwise.</summary>
        public bool? TrackChanges { get; set; }

        /// <summary>Hyphenation (Phase 55), when not Word's defaults; null otherwise.</summary>
        public HyphenationSettings? Hyphenation { get; set; }

        /// <summary>The sources citations name (Phase 58); null when there are none.</summary>
        public List<Source>? Sources { get; set; }

        /// <summary>Table styles of the document's own (Phase 61.2); null when there are none.</summary>
        public List<TableStyleDefinition>? TableStyles { get; set; }

        /// <summary>The citation style, when not APA; null otherwise.</summary>
        public CitationStyle? CitationStyle { get; set; }

        /// <summary>Title, author and the rest; null when there are none.</summary>
        public DocumentProperties? Properties { get; set; }

        /// <summary>The mail merge's recipient list and fields; null for an ordinary document.</summary>
        public MailMergeSettings? MailMerge { get; set; }

        public List<ParagraphDto> Paragraphs { get; set; } = new();

        /// <summary>The saved versions, oldest first (Phase 38); null when there are none.</summary>
        public List<DocumentVersion>? History { get; set; }

        /// <summary>The pictures the versions show, each once, by hash; null when there are none.</summary>
        public Dictionary<string, string>? HistoryPictures { get; set; }
    }

    private sealed class ParagraphDto
    {
        public ParagraphFormat? Format { get; set; }
        public List<RunDto> Runs { get; set; } = new();
    }

    private sealed class RunDto
    {
        public string Text { get; set; } = "";
        public CharacterFormat? Format { get; set; }

        /// <summary>Present only on image runs; the bytes travel as base64.</summary>
        public ImageContent? Image { get; set; }

        /// <summary>Present only on equation runs: the LaTeX source and display flag.</summary>
        public EquationContent? Equation { get; set; }

        /// <summary>Present only on a note's reference: its kind and its own paragraphs.</summary>
        public NoteDto? Note { get; set; }

        /// <summary>Present only on a table of contents: its title and depth. Its entries are never stored.</summary>
        public TocContent? Toc { get; set; }

        /// <summary>Present only on a stat block: the whole creature.</summary>
        public StatBlockContent? StatBlock { get; set; }

        /// <summary>Present only on a cross-reference: its heading and what it shows.</summary>
        public CrossRefContent? CrossRef { get; set; }

        /// <summary>Present only on a caption's number: its label and how it is written.</summary>
        public SequenceContent? Sequence { get; set; }

        /// <summary>Present only on an index mark: its entry and any cross-reference.</summary>
        public IndexMarkContent? IndexMark { get; set; }

        /// <summary>Present only on an index: its columns and look.</summary>
        public IndexContent? Index { get; set; }

        /// <summary>Present only on a date field (Phase 52): which date, and its picture.</summary>
        public DateFieldContent? DateField { get; set; }

        /// <summary>Present only on a citation (Phase 58): its source's tag and the pages cited.</summary>
        public CitationContent? Citation { get; set; }

        /// <summary>Present only on a bibliography (Phase 58).</summary>
        public BibliographyContent? Bibliography { get; set; }
    }

    private sealed class NoteDto
    {
        public NoteKind Kind { get; set; }
        public List<ParagraphDto> Paragraphs { get; set; } = new();
    }

    /// <summary>
    /// A paragraph as the file has it. With <paramref name="pictures"/>, for a
    /// version's snapshot, each picture's bytes go there, by their hash, and
    /// the picture names its hash instead ("#" and the hash).
    /// </summary>
    private static ParagraphDto ToDto(Paragraph p, Dictionary<string, string>? pictures = null) => new()
    {
        Format = p.Format.Equals(ParagraphFormat.Default) ? null : p.Format,
        Runs = p.Runs.Select(r => new RunDto
        {
            Text = r.Text,
            Format = r.Format.Equals(CharacterFormat.Default) ? null : r.Format,
            Image = r.Image is { } image && pictures != null ? image with { Data = "#" + Store(pictures, image.Data) } : r.Image,
            Equation = r.Equation,
            Note = r.Note == null ? null : new NoteDto { Kind = r.Note.Kind, Paragraphs = r.Note.Paragraphs.Select(n => ToDto(n, pictures)).ToList() },
            Toc = r.Toc,
            StatBlock = r.StatBlock,
            CrossRef = r.CrossRef,
            Sequence = r.Sequence,
            IndexMark = r.IndexMark,
            Index = r.Index,
            DateField = r.DateField,
            Citation = r.Citation,
            Bibliography = r.Bibliography,
        }).ToList(),
    };

    /// <summary>A picture's bytes kept once, by their hash; the hash.</summary>
    private static string Store(Dictionary<string, string> pictures, string data)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(data)))[..32];
        pictures[hash] = data;
        return hash;
    }

    /// <summary>A picture as a version's snapshot names it, with its bytes back from the shared ones.</summary>
    private static ImageContent Picture(ImageContent image, IReadOnlyDictionary<string, string>? pictures) =>
        image.Data.StartsWith('#') && pictures != null
            ? image with { Data = pictures.TryGetValue(image.Data[1..], out var data) ? data : "" }
            : image;

    private static Paragraph FromDto(ParagraphDto p) => FromDto(p, null);

    private static Paragraph FromDto(ParagraphDto p, IReadOnlyDictionary<string, string>? pictures) => new(
        p.Runs
            .Where(r => !string.IsNullOrEmpty(r.Text))
            .Select(r => r.Image != null
                ? Run.ForImage(Picture(r.Image, pictures), r.Format ?? CharacterFormat.Default)
                : r.Equation != null
                    ? Run.ForEquation(r.Equation, r.Format ?? CharacterFormat.Default)
                    : r.Note != null
                        ? Run.ForNote(new NoteContent { Kind = r.Note.Kind, Paragraphs = NoteParagraphs(r.Note, pictures) }, r.Format ?? CharacterFormat.Default)
                        : r.Toc != null
                            ? Run.ForToc(r.Toc, r.Format ?? CharacterFormat.Default)
                            : r.StatBlock != null
                                ? Run.ForStatBlock(r.StatBlock, r.Format ?? CharacterFormat.Default)
                                : r.CrossRef != null
                                    ? Run.ForCrossRef(r.CrossRef, r.Format ?? CharacterFormat.Default)
                                    : r.Sequence != null
                                        ? Run.ForSequence(r.Sequence, r.Format ?? CharacterFormat.Default)
                                        : r.IndexMark != null
                                            ? Run.ForIndexMark(r.IndexMark, r.Format ?? CharacterFormat.Default)
                                            : r.Index != null
                                                ? Run.ForIndex(r.Index, r.Format ?? CharacterFormat.Default)
                                                : r.DateField != null
                                                    ? Run.ForDateField(r.DateField, r.Format ?? CharacterFormat.Default)
                                                    : r.Citation != null
                                                        ? Run.ForCitation(r.Citation, r.Format ?? CharacterFormat.Default)
                                                        : r.Bibliography != null
                                                            ? Run.ForBibliography(r.Bibliography, r.Format ?? CharacterFormat.Default)
                                                            : new Run(r.Text, r.Format ?? CharacterFormat.Default))
            .ToList(),
        p.Format ?? ParagraphFormat.Default);

    private static IReadOnlyList<Paragraph> NoteParagraphs(NoteDto note, IReadOnlyDictionary<string, string>? pictures) =>
        note.Paragraphs.Count == 0 ? new[] { Paragraph.Empty } : note.Paragraphs.Select(n => FromDto(n, pictures)).ToList();

    public static string Serialize(TextDocument document) => Serialize(document, null, withHistory: true);

    /// <summary>
    /// A version's snapshot of the document: all of it but its history, its
    /// pictures named by hash and added to <paramref name="pictures"/>, gzipped
    /// and in base64, as <see cref="DocumentVersion.Snapshot"/> keeps it.
    /// </summary>
    public static string Snapshot(TextDocument document, Dictionary<string, string> pictures)
    {
        var json = Serialize(document, pictures, withHistory: false);
        using var buffer = new MemoryStream();
        using (var zip = new System.IO.Compression.GZipStream(buffer, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
        using (var writer = new StreamWriter(zip, new System.Text.UTF8Encoding(false)))
            writer.Write(json);
        return Convert.ToBase64String(buffer.ToArray());
    }

    /// <summary>The document a version's snapshot holds, its pictures from <paramref name="pictures"/>; null leaves them named by hash.</summary>
    public static TextDocument FromSnapshot(string snapshot, IReadOnlyDictionary<string, string>? pictures)
    {
        using var zip = new System.IO.Compression.GZipStream(new MemoryStream(Convert.FromBase64String(snapshot)), System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(zip);
        return Deserialize(reader.ReadToEnd(), null, pictures);
    }

    private static string Serialize(TextDocument document, Dictionary<string, string>? pictures, bool withHistory)
    {
        var dto = new DocumentDto
        {
            Styles = document.Styles.Styles.OrderBy(s => s.Name).ToList(),
            Lists = document.Styles.Lists.Count == 0 ? null : document.Styles.Lists.ToList(),
            Header =document.Header.IsEmpty ? null : document.Header,
            Footer = document.Footer.IsEmpty ? null : document.Footer,
            PageSetup = document.PageSetup,
            HeaderLinked = document.FinalSection.HeaderLinked ? true : null,
            FooterLinked = document.FinalSection.FooterLinked ? true : null,
            PageNumberStart = document.FinalSection.PageNumberStart,
            PageNumberFormat = document.FinalSection.PageNumberFormat == Model.PageNumberFormat.Decimal
                ? null : document.FinalSection.PageNumberFormat,
            OddEven = document.FinalSection.OddEven ? true : null,
            EvenHeader = document.FinalSection.EvenHeader,
            EvenFooter = document.FinalSection.EvenFooter,
            DifferentFirst = document.FinalSection.DifferentFirst ? true : null,
            FirstHeader = document.FinalSection.FirstHeader,
            FirstFooter = document.FinalSection.FirstFooter,
            Watermark = document.FinalSection.Watermark,
            PageBorder = document.FinalSection.PageBorder,
            LineNumbers = document.FinalSection.LineNumbers,
            Adventure = document.Adventure,
            Comments = document.Comments.Count > 0 ? document.Comments.ToList() : null,
            TrackChanges = document.TrackChanges ? true : null,
            Hyphenation = document.Hyphenation == HyphenationSettings.Default ? null : document.Hyphenation,
            Sources = document.Sources.Count > 0 ? document.Sources.ToList() : null,
            TableStyles = document.TableStyles.Count > 0 ? document.TableStyles.ToList() : null,
            CitationStyle = document.CitationStyle == Model.CitationStyle.Apa ? null : document.CitationStyle,
            Properties = document.Properties.IsEmpty ? null : document.Properties,
            MailMerge = document.MailMerge,
            Paragraphs = document.Paragraphs.Select(p => ToDto(p, pictures)).ToList(),
            History = withHistory && document.History.Count > 0 ? document.History.ToList() : null,
            HistoryPictures = withHistory && document.History.Count > 0 && document.HistoryPictures.Count > 0
                ? document.HistoryPictures.ToDictionary(p => p.Key, p => p.Value) : null,
        };

        return JsonSerializer.Serialize(dto, Options);
    }

    /// <summary>
    /// A document from its JSON. <paramref name="defaultSetup"/> is the page
    /// for a file written before documents carried their own.
    /// </summary>
    public static TextDocument Deserialize(string json, PageSetup? defaultSetup = null) => Deserialize(json, defaultSetup, null);

    private static TextDocument Deserialize(string json, PageSetup? defaultSetup, IReadOnlyDictionary<string, string>? pictures)
    {
        var dto = JsonSerializer.Deserialize<DocumentDto>(json, Options)
                  ?? throw new InvalidDataException("The document is empty or unreadable.");

        if (dto.Version > CurrentVersion)
            throw new InvalidDataException(
                $"This document was written by a newer version of #Writer (format {dto.Version}).");

        var styles = dto.Styles is { Count: > 0 }
            ? new StyleSheet(dto.Styles, dto.Lists)
            : dto.Lists is { Count: > 0 } ? new StyleSheet(StyleSheet.CreateDefault().Styles, dto.Lists) : StyleSheet.CreateDefault();

        var final = new SectionFormat
        {
            Setup = (dto.PageSetup ?? defaultSetup ?? PageSetup.Default).Sanitized(),
            Header = dto.Header ?? PageFurniture.Empty,
            Footer = dto.Footer ?? PageFurniture.Empty,
            HeaderLinked = dto.HeaderLinked == true,
            FooterLinked = dto.FooterLinked == true,
            PageNumberStart = dto.PageNumberStart is { } start
                ? Math.Clamp(start, 0, SectionFormat.MaximumPageNumberStart)
                : null,
            PageNumberFormat = dto.PageNumberFormat ?? Model.PageNumberFormat.Decimal,
            OddEven = dto.OddEven == true,
            EvenHeader = dto.EvenHeader,
            EvenFooter = dto.EvenFooter,
            DifferentFirst = dto.DifferentFirst == true,
            FirstHeader = dto.FirstHeader,
            FirstFooter = dto.FirstFooter,
            Watermark = dto.Watermark,
            PageBorder = dto.PageBorder,
            LineNumbers = dto.LineNumbers,
        };

        var comments = (IReadOnlyList<Comment>?)dto.Comments ?? Array.Empty<Comment>();
        var document = dto.Paragraphs.Count == 0 ? new TextDocument() : new TextDocument(dto.Paragraphs.Select(p => FromDto(p, pictures)));
        document.Styles = styles;
        document.FinalSection = final;
        document.Adventure = dto.Adventure;
        document.Comments = comments;
        document.TrackChanges = dto.TrackChanges == true;
        document.Hyphenation = dto.Hyphenation?.Sanitized() ?? HyphenationSettings.Default;
        document.Sources = (IReadOnlyList<Source>?)dto.Sources?.Where(s => s.Tag.Length > 0).ToList() ?? Array.Empty<Source>();
        document.TableStyles = (IReadOnlyList<TableStyleDefinition>?)dto.TableStyles?.Where(s => s.Name.Length > 0).ToList() ?? Array.Empty<TableStyleDefinition>();
        document.CitationStyle = dto.CitationStyle ?? Model.CitationStyle.Apa;
        document.Properties = dto.Properties ?? DocumentProperties.Empty;
        document.MailMerge = dto.MailMerge;
        document.History = (IReadOnlyList<DocumentVersion>?)dto.History ?? Array.Empty<DocumentVersion>();
        document.HistoryPictures = dto.HistoryPictures ?? new Dictionary<string, string>();
        return document;
    }

    public static void Save(TextDocument document, string path)
        => File.WriteAllText(path, Serialize(document));

    public static TextDocument Load(string path, PageSetup? defaultSetup = null)
        => Deserialize(File.ReadAllText(path), defaultSetup);

    /// <summary>True when the path looks like a native document.</summary>
    public static bool IsNativePath(string? path) =>
        path != null &&
        Path.GetExtension(path).TrimStart('.')
            .Equals(Extension, StringComparison.OrdinalIgnoreCase);
}
