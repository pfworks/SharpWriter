using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SharpWriter.Model;

/// <summary>
/// The document: an ordered list of immutable paragraphs.
///
/// Positions are absolute character offsets over the whole document, with each
/// paragraph break counting as one character — so an offset here matches an
/// index into <see cref="GetText"/>. That is deliberate: it lets Find/Replace
/// and the word counter keep working on a plain string without a second
/// coordinate system to keep in sync.
///
/// Every mutation funnels through <see cref="Replace"/>, which returns what it
/// displaced. Undo is just replaying those in reverse.
/// </summary>
public sealed class TextDocument
{
    private readonly List<Paragraph> _paragraphs;

    public TextDocument()
        : this(new[] { Paragraph.Empty })
    {
    }

    public TextDocument(IEnumerable<Paragraph> paragraphs)
    {
        _paragraphs = paragraphs.ToList();
        if (_paragraphs.Count == 0) _paragraphs.Add(Paragraph.Empty);
    }

    public static TextDocument FromText(string text, CharacterFormat? format = null)
        => new(DocumentFragment.FromText(text, format).Paragraphs);

    public IReadOnlyList<Paragraph> Paragraphs => _paragraphs;

    /// <summary>
    /// The text Find searches (Phase 62): <see cref="GetText"/>, but each
    /// object character a footnote's mark, an endnote's or a picture is shown
    /// as Find's own character for it, so Word's ^f, ^e and ^g find them. The
    /// same length, every offset the same.
    /// </summary>
    public string SearchText()
    {
        var text = new System.Text.StringBuilder(Length);
        for (var i = 0; i < _paragraphs.Count; i++)
        {
            if (i > 0) text.Append('\n');
            foreach (var run in _paragraphs[i].Runs)
            {
                if (run.Note is { } note) text.Append(note.Kind == NoteKind.Footnote ? '\uE000' : '\uE001');
                else if (run.Image != null) text.Append('\uE002');
                else text.Append(run.Text);
            }
        }
        return text.ToString();
    }

    /// <summary>
    /// Works out every table formula again (Phase 61.3), in place, for a
    /// document just read from a file: readers keep the formula, and its
    /// result is the table's as it stands. Not undoable: for loading only.
    /// </summary>
    public void RecalculateFormulas()
    {
        if (TableFormulas.UpdateAll(_paragraphs) is not { } updated) return;
        _paragraphs.Clear();
        _paragraphs.AddRange(updated);
    }

    /// <summary>The document's named styles.</summary>
    public StyleSheet Styles { get; set; } = StyleSheet.CreateDefault();

    /// <summary>
    /// Table styles of the document's own (Phase 61.2): those a Word document
    /// brought that are not in Word's gallery, found by name before the gallery's.
    /// </summary>
    public IReadOnlyList<TableStyleDefinition> TableStyles { get; set; } = Array.Empty<TableStyleDefinition>();

    /// <summary>The game system the document is an adventure for; null for an ordinary document.</summary>
    public AdventureSettings? Adventure { get; set; }

    /// <summary>The document's comments and their replies; the text each is on carries its id (<see cref="CharacterFormat.Comments"/>).</summary>
    public IReadOnlyList<Comment> Comments { get; set; } = Array.Empty<Comment>();

    /// <summary>Whether edits are tracked: kept with the document, as Word keeps it, and never part of undo.</summary>
    public bool TrackChanges { get; set; }

    /// <summary>Hyphenation (Phase 55): Word's is the document's, kept with it and, like tracking, not part of undo.</summary>
    public HyphenationSettings Hyphenation { get; set; } = HyphenationSettings.Default;

    /// <summary>The sources citations name (Phase 58), as Word keeps them with the document; not part of undo, as Word's are not.</summary>
    public IReadOnlyList<Source> Sources { get; set; } = Array.Empty<Source>();

    /// <summary>The style citations and the bibliography are in (Phase 58): Word's is the document's.</summary>
    public CitationStyle CitationStyle { get; set; } = CitationStyle.Apa;

    /// <summary>Title, author and the rest (File ▸ Properties): kept with the document and never part of undo, as Word keeps them.</summary>
    public DocumentProperties Properties { get; set; } = DocumentProperties.Empty;

    /// <summary>The recipient list this document is a mail merge for, and its fields; null for an ordinary document.</summary>
    public MailMergeSettings? MailMerge { get; set; }

    /// <summary>
    /// The document's saved versions, oldest first (Phase 38): one each time it
    /// was saved as .swdoc, carried in the file. Never part of undo.
    /// </summary>
    public IReadOnlyList<DocumentVersion> History { get; set; } = Array.Empty<DocumentVersion>();

    /// <summary>The pictures the versions show, each once, by the hash a version's snapshot names it with.</summary>
    public IReadOnlyDictionary<string, string> HistoryPictures { get; set; } = new Dictionary<string, string>();

    /// <summary>
    /// Why the document cannot be changed — "Version 3 of Notes, saved …" —
    /// or null when it can. Every edit goes through the undo stack, which
    /// refuses them while this is set.
    /// </summary>
    public string? ReadOnlyReason { get; set; }

    /// <summary>
    /// The last section's properties — for a document of one section, the
    /// whole document's page setup, header and footer. Earlier sections keep
    /// theirs on the paragraph mark that ends them (<see cref="ParagraphFormat.SectionEnd"/>).
    ///
    /// Changed through the undo stack as a whole-section edit
    /// (<see cref="UndoStack.ApplySections"/>), not as text.
    /// </summary>
    public SectionFormat FinalSection { get; set; } = SectionFormat.Default;

    /// <summary>
    /// A line break within a paragraph (Shift+Enter): Unicode's LINE SEPARATOR,
    /// an ordinary character in the paragraph's text, so offsets still index
    /// <c>GetText()</c>. The text formatter ends a line at it, as it ends one
    /// at a paragraph; unlike a paragraph mark it keeps the paragraph whole —
    /// one list item, one set of spacing.
    /// </summary>
    public const char LineBreak = (char)0x2028;

    /// <summary>The last section's header: the whole document's, when there is one section.</summary>
    public PageFurniture Header
    {
        get => FinalSection.Header;
        set => FinalSection = FinalSection with { Header = value };
    }

    /// <summary>The last section's footer: the whole document's, when there is one section.</summary>
    public PageFurniture Footer
    {
        get => FinalSection.Footer;
        set => FinalSection = FinalSection with { Footer = value };
    }

    /// <summary>The last section's page setup: the whole document's, when there is one section.</summary>
    public PageSetup PageSetup
    {
        get => FinalSection.Setup;
        set => FinalSection = FinalSection with { Setup = value };
    }

    /// <summary>The sections, in order, with links between their headers and footers followed.</summary>
    public IReadOnlyList<SectionRegion> Sections() => Model.Sections.FindAll(_paragraphs, FinalSection);

    /// <summary>The section a paragraph is in.</summary>
    public SectionRegion SectionOf(int paragraph)
    {
        var sections = Sections();
        foreach (var section in sections)
            if (section.Contains(paragraph)) return section;
        return sections[^1];
    }

    /// <summary>
    /// Replaces one section's own properties: on the mark that ends it, or the
    /// document's own for the last. Not itself an undoable edit: the editor
    /// records section changes through <see cref="UndoStack.ApplySections"/>.
    /// </summary>
    public void SetSection(int index, SectionFormat format)
    {
        var sections = Sections();
        if (index < 0 || index >= sections.Count) return;

        if (index == sections.Count - 1)
        {
            FinalSection = format;
            return;
        }

        var last = sections[index].LastParagraph;
        var paragraph = _paragraphs[last];
        _paragraphs[last] = paragraph.WithFormat(paragraph.Format with { SectionEnd = format });
    }

    /// <summary>Every section's own properties, in order — what a section edit's undo restores.</summary>
    public IReadOnlyList<SectionFormat> SectionFormats() => Sections().Select(s => s.Format).ToList();

    /// <summary>Sets every section's own properties at once; the sections themselves must be the same ones.</summary>
    public void SetSectionFormats(IReadOnlyList<SectionFormat> formats)
    {
        for (var i = 0; i < formats.Count; i++) SetSection(i, formats[i]);
    }

    /// <summary>Markers for every list paragraph, empty for the rest.</summary>
    public IReadOnlyList<string> ListMarkers() => ListNumbering.ComputeMarkers(_paragraphs, Styles);

    /// <summary>Each paragraph's list marker with its font and where it stands (Phase 46).</summary>
    public IReadOnlyList<ListMarker> ListMarkerInfo() => ListNumbering.Compute(_paragraphs, Styles);

    /// <summary>The image at an offset, if a picture sits exactly there.</summary>
    public ImageContent? ImageAt(int offset)
    {
        var (index, inner) = Locate(offset);
        var paragraph = _paragraphs[index];

        var pos = 0;
        foreach (var run in paragraph.Runs)
        {
            if (run.IsImage && inner == pos) return run.Image;
            pos += run.Length;
        }
        return null;
    }

    /// <summary>Replaces the picture at an offset, keeping its run's formatting.</summary>
    public bool ReplaceImageAt(int offset, ImageContent image)
    {
        var (index, inner) = Locate(offset);
        var paragraph = _paragraphs[index];

        var runs = new List<Run>(paragraph.Runs);
        var pos = 0;

        for (var i = 0; i < runs.Count; i++)
        {
            if (runs[i].IsImage && inner == pos)
            {
                runs[i] = runs[i].WithImage(image);
                _paragraphs[index] = new Paragraph(runs, paragraph.Format);
                return true;
            }
            pos += runs[i].Length;
        }
        return false;
    }

    /// <summary>The equation at an offset, if one sits exactly there.</summary>
    public EquationContent? EquationAt(int offset)
    {
        if (offset < 0 || offset >= Length) return null;
        var (index, inner) = Locate(offset);

        var pos = 0;
        foreach (var run in _paragraphs[index].Runs)
        {
            if (run.IsEquation && inner == pos) return run.Equation;
            pos += run.Length;
        }
        return null;
    }

    /// <summary>The note whose reference is at an offset, if one is there.</summary>
    public StatBlockContent? StatBlockAt(int offset)
    {
        if (offset < 0 || offset >= Length) return null;
        var (index, inner) = Locate(offset);

        var pos = 0;
        foreach (var run in _paragraphs[index].Runs)
        {
            if (run.IsStatBlock && inner == pos) return run.StatBlock;
            pos += run.Length;
        }
        return null;
    }

    public NoteContent? NoteAt(int offset)
    {
        if (offset < 0 || offset >= Length) return null;
        var (index, inner) = Locate(offset);

        var pos = 0;
        foreach (var run in _paragraphs[index].Runs)
        {
            if (run.IsNote && inner == pos) return run.Note;
            pos += run.Length;
        }
        return null;
    }

    /// <summary>Every note in the document, in order, with the offset of its reference.</summary>
    public IEnumerable<(int Offset, NoteContent Note)> Notes()
    {
        var offset = 0;
        foreach (var paragraph in _paragraphs)
        {
            var pos = offset;
            foreach (var run in paragraph.Runs)
            {
                if (run.Note != null) yield return (pos, run.Note);
                pos += run.Length;
            }
            offset += paragraph.Length + 1;
        }
    }

    /// <summary>Every equation in the document, with the offset it sits at.</summary>
    public IEnumerable<(int Offset, EquationContent Equation)> Equations()
    {
        var offset = 0;
        foreach (var paragraph in _paragraphs)
        {
            var pos = offset;
            foreach (var run in paragraph.Runs)
            {
                if (run.Equation != null) yield return (pos, run.Equation);
                pos += run.Length;
            }
            offset += paragraph.Length + 1;
        }
    }

    /// <summary>Every picture in the document, with the offset it sits at.</summary>
    public IEnumerable<(int Offset, ImageContent Image)> Images()
    {
        var offset = 0;
        foreach (var paragraph in _paragraphs)
        {
            var pos = offset;
            foreach (var run in paragraph.Runs)
            {
                if (run.Image != null) yield return (pos, run.Image);
                pos += run.Length;
            }
            offset += paragraph.Length + 1;
        }
    }

    /// <summary>Tables recovered from the paragraph tagging.</summary>
    public IReadOnlyList<TableRegion> Tables() => TableRegions.FindAll(_paragraphs);

    /// <summary>Every table at every depth: the body's, and those nested in their cells.</summary>
    public IReadOnlyList<TableRegion> AllTables() => TableRegions.FindNested(_paragraphs);

    /// <summary>
    /// The table containing an offset, or null — the innermost, where tables
    /// nest, since that is the one the caret is typing in and table commands
    /// act on.
    /// </summary>
    public TableRegion? TableAt(int offset)
    {
        var (index, _) = Locate(offset);
        return TableRegions.InnermostAt(AllTables(), index);
    }

    /// <summary>Absolute offset range a table's paragraphs occupy.</summary>
    public (int Start, int Length) SpanOf(TableRegion region)
    {
        var start = StartOfParagraph(region.FirstParagraph);
        var end = StartOfParagraph(region.LastParagraph) + _paragraphs[region.LastParagraph].Length;
        return (start, end - start);
    }

    /// <summary>Total characters, counting each paragraph break as one.</summary>
    public int Length
    {
        get
        {
            var total = _paragraphs.Count - 1;
            foreach (var p in _paragraphs) total += p.Length;
            return total;
        }
    }

    public string GetText()
    {
        if (_paragraphs.Count == 1) return _paragraphs[0].Text;

        var sb = new StringBuilder(Length);
        for (var i = 0; i < _paragraphs.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(_paragraphs[i].Text);
        }
        return sb.ToString();
    }

    // ========================================
    // POSITIONS
    // ========================================

    /// <summary>
    /// Offset of the start of a 1-based line, where a line is a paragraph —
    /// what Go To means by "line", and what the status bar counts.
    /// Out-of-range numbers clamp to the first or last line.
    /// </summary>
    public int StartOfLine(int line)
    {
        var index = Math.Clamp(line - 1, 0, _paragraphs.Count - 1);
        return StartOfParagraph(index);
    }

    /// <summary>Total lines, matching the status bar's Ln readout.</summary>
    public int LineCount => _paragraphs.Count;

    /// <summary>Absolute offset of the first character of a paragraph.</summary>
    public int StartOfParagraph(int index)
    {
        var offset = 0;
        for (var i = 0; i < index; i++) offset += _paragraphs[i].Length + 1;
        return offset;
    }

    /// <summary>Maps an absolute offset to a paragraph index and an offset inside it.</summary>
    public (int Index, int Offset) Locate(int absolute)
    {
        absolute = Math.Clamp(absolute, 0, Length);

        var pos = 0;
        for (var i = 0; i < _paragraphs.Count; i++)
        {
            var end = pos + _paragraphs[i].Length;
            // <= so an offset at a paragraph's end belongs to that paragraph,
            // not to the start of the next one.
            if (absolute <= end) return (i, absolute - pos);
            pos = end + 1; // step over the break
        }

        var last = _paragraphs.Count - 1;
        return (last, _paragraphs[last].Length);
    }

    // ========================================
    // READING
    // ========================================

    public DocumentFragment Extract(int start, int length)
    {
        start = Math.Clamp(start, 0, Length);
        length = Math.Clamp(length, 0, Length - start);

        var (fromIndex, fromOffset) = Locate(start);
        var (toIndex, toOffset) = Locate(start + length);

        if (fromIndex == toIndex)
        {
            return new DocumentFragment(new[]
            {
                _paragraphs[fromIndex].Slice(fromOffset, toOffset - fromOffset),
            });
        }

        var result = new List<Paragraph>
        {
            _paragraphs[fromIndex].Slice(fromOffset, _paragraphs[fromIndex].Length - fromOffset),
        };
        for (var i = fromIndex + 1; i < toIndex; i++) result.Add(_paragraphs[i]);
        result.Add(_paragraphs[toIndex].Slice(0, toOffset));

        return new DocumentFragment(result);
    }

    public string GetText(int start, int length) => Extract(start, length).Text;

    // ========================================
    // WRITING
    // ========================================

    /// <summary>
    /// Replaces [start, start+length) with <paramref name="fragment"/> and
    /// returns what was displaced, so the caller can invert the edit.
    ///
    /// The paragraph containing <paramref name="start"/> keeps its own
    /// paragraph format; the tail takes the format of the fragment's last
    /// paragraph. That pairing is what makes Replace exactly invertible: the
    /// fragment captured by <see cref="Extract"/> carries the original formats
    /// back with it.
    /// </summary>
    public DocumentFragment Replace(int start, int length, DocumentFragment fragment)
    {
        start = Math.Clamp(start, 0, Length);
        length = Math.Clamp(length, 0, Length - start);

        var removed = Extract(start, length);

        var (fromIndex, fromOffset) = Locate(start);
        var (toIndex, toOffset) = Locate(start + length);

        var first = _paragraphs[fromIndex];
        var last = _paragraphs[toIndex];

        var head = first.Slice(0, fromOffset);
        var tail = last.Slice(toOffset, last.Length - toOffset);

        var inserted = fragment.Paragraphs;
        var rebuilt = new List<Paragraph>();

        if (inserted.Count == 1)
        {
            // Inline: everything collapses into one paragraph, keeping the
            // destination paragraph's own formatting — unless the fragment
            // replaces whole paragraphs and claims authority over their format.
            var inline = head.Append(inserted[0]).Append(tail);

            if (fragment.FormatIsAuthoritative && head.Length == 0 && tail.Length == 0)
                inline = inline.WithFormat(inserted[0].Format);

            // A section break belongs to a paragraph mark, and the mark that
            // survives here is the last paragraph's. Deleting a break's mark
            // deletes the break; undo's fragment puts the mark, and it, back.
            // A page or column break belongs to the paragraph's start, which
            // is the first's — unless a whole paragraph's format is being set.
            var keepsBreak = !(fragment.FormatIsAuthoritative && head.Length == 0 && tail.Length == 0);
            inline = keepsBreak ? WithBreak(inline, first.Format.BreakBefore) : inline;
            rebuilt.Add(WithSectionEnd(inline, last.Format.SectionEnd));
        }
        else
        {
            // The destination paragraph normally keeps its own formatting. But
            // when it contributes no text to the merge — an insertion at a
            // paragraph boundary — it contributes no formatting either, and the
            // fragment's own format wins. Without this a table, or any pasted
            // paragraph carrying structure, loses it on the very first
            // paragraph. Undo is unaffected: a fragment from Extract at a
            // boundary carries the same format the destination had.
            var merged = head.Append(inserted[0]);
            if (head.Length == 0) merged = merged.WithFormat(inserted[0].Format);

            // The first paragraph starts where the destination did, so it keeps
            // the destination's page or column break: Enter at the start of a
            // paragraph after a page break leaves the break above both. Only a
            // fragment setting whole paragraphs' formats replaces it.
            if (!(fragment.FormatIsAuthoritative && head.Length == 0))
                merged = WithBreak(merged, first.Format.BreakBefore);

            // Each paragraph's section break comes with the mark it ends in:
            // the first's is the fragment's first mark, the last's is the
            // original last paragraph's.
            rebuilt.Add(WithSectionEnd(merged, inserted[0].Format.SectionEnd));

            for (var i = 1; i < inserted.Count - 1; i++) rebuilt.Add(inserted[i]);

            var lastInserted = inserted[^1];
            rebuilt.Add(WithSectionEnd(lastInserted.Append(tail).WithFormat(lastInserted.Format), last.Format.SectionEnd));
        }

        _paragraphs.RemoveRange(fromIndex, toIndex - fromIndex + 1);
        _paragraphs.InsertRange(fromIndex, rebuilt);

        Changed?.Invoke(new TextChange(start, length, fragment.Length));
        return removed;
    }

    private static Paragraph WithBreak(Paragraph paragraph, BreakKind breakBefore) =>
        paragraph.Format.BreakBefore == breakBefore
            ? paragraph
            : paragraph.WithFormat(paragraph.Format with { BreakBefore = breakBefore });

    private static Paragraph WithSectionEnd(Paragraph paragraph, SectionFormat? sectionEnd) =>
        paragraph.Format.SectionEnd == sectionEnd
            ? paragraph
            : paragraph.WithFormat(paragraph.Format with { SectionEnd = sectionEnd });

    /// <summary>
    /// Raised after every <see cref="Replace"/> — which is every edit, undo and
    /// redo included, since they are all the same primitive. Lets anything that
    /// remembers an offset (WordStar's block and place markers) follow the
    /// text rather than drift off it.
    /// </summary>
    public event Action<TextChange>? Changed;

    public DocumentFragment Insert(int offset, DocumentFragment fragment)
        => Replace(offset, 0, fragment);

    public DocumentFragment Delete(int start, int length)
        => Replace(start, length, DocumentFragment.Empty);

    // ========================================
    // FORMATTING
    // ========================================

    /// <summary>Applies a character-format transform across a range, splitting runs as needed.</summary>
    public void MapCharacterFormat(int start, int length, Func<CharacterFormat, CharacterFormat> transform)
    {
        if (length <= 0) return;

        start = Math.Clamp(start, 0, Length);
        length = Math.Clamp(length, 0, Length - start);

        var (fromIndex, fromOffset) = Locate(start);
        var (toIndex, toOffset) = Locate(start + length);

        for (var i = fromIndex; i <= toIndex; i++)
        {
            var p = _paragraphs[i];
            var from = i == fromIndex ? fromOffset : 0;
            var to = i == toIndex ? toOffset : p.Length;
            if (to > from) _paragraphs[i] = p.MapFormat(from, to - from, transform);
        }
    }

    /// <summary>
    /// Puts other letters in a range, one for one, every run keeping its
    /// formatting: <paramref name="letters"/> is the range's text as it should
    /// be (<see cref="GetText()"/>'s, paragraph marks and all, the same length).
    /// Pictures, notes and the rest are never changed. For Change Case.
    /// </summary>
    public void ReplaceLetters(int start, string letters)
    {
        if (letters.Length == 0) return;
        start = Math.Clamp(start, 0, Length);
        var length = Math.Min(letters.Length, Length - start);

        var (fromIndex, fromOffset) = Locate(start);
        var (toIndex, toOffset) = Locate(start + length);

        var at = 0;   // into letters, at the paragraph's first character in range
        for (var i = fromIndex; i <= toIndex; i++)
        {
            var p = _paragraphs[i];
            var from = i == fromIndex ? fromOffset : 0;
            var to = i == toIndex ? toOffset : p.Length;

            var runs = new List<Run>(p.Runs.Count);
            var changed = false;
            var position = 0;
            foreach (var run in p.Runs)
            {
                var lo = Math.Max(from, position);
                var hi = Math.Min(to, position + run.Length);
                if (hi > lo && !run.IsObject)
                {
                    var text = run.Text.ToCharArray();
                    for (var k = lo; k < hi; k++) text[k - position] = letters[at + k - from];
                    var updated = new string(text);
                    if (updated != run.Text)
                    {
                        runs.Add(new Run(updated, run.Format));
                        changed = true;
                        position += run.Length;
                        continue;
                    }
                }
                runs.Add(run);
                position += run.Length;
            }
            if (changed) _paragraphs[i] = new Paragraph(runs, p.Format);

            at += to - from + 1;   // and the paragraph mark
        }
    }

    /// <summary>
    /// Puts in each run what <paramref name="map"/> makes of it, the paragraphs
    /// it leaves alone untouched: for a reader's last pass over what it read
    /// (a cross-reference's heading named once the bookmarks are known). The
    /// map keeps each run's length.
    /// </summary>
    public void MapRuns(Func<Run, Run> map)
    {
        for (var i = 0; i < _paragraphs.Count; i++)
        {
            var p = _paragraphs[i];
            var runs = p.Runs.Select(map).ToList();
            if (!runs.Zip(p.Runs).All(pair => ReferenceEquals(pair.First, pair.Second))) _paragraphs[i] = new Paragraph(runs, p.Format);
        }
    }

    /// <summary>Applies a paragraph-format transform to every paragraph the range touches.</summary>
    public void MapParagraphFormat(int start, int length, Func<ParagraphFormat, ParagraphFormat> transform)
    {
        start = Math.Clamp(start, 0, Length);
        length = Math.Clamp(length, 0, Length - start);

        var (fromIndex, _) = Locate(start);
        var (toIndex, _) = Locate(start + length);

        for (var i = fromIndex; i <= toIndex; i++)
            _paragraphs[i] = _paragraphs[i].WithFormat(transform(_paragraphs[i].Format));
    }

    /// <summary>
    /// Stamps a named style across a range: the style's paragraph format, and
    /// its character format merged into each run.
    ///
    /// Runs keep whatever they had set differently from the style they were
    /// carrying, so applying Heading 1 to a paragraph containing one italic
    /// word leaves that word italic.
    /// </summary>
    public void ApplyStyle(int start, int length, ParagraphStyle style)
    {
        start = Math.Clamp(start, 0, Length);
        length = Math.Clamp(length, 0, Length - start);

        var (fromIndex, _) = Locate(start);
        var (toIndex, _) = Locate(start + length);

        for (var i = fromIndex; i <= toIndex; i++)
        {
            var paragraph = _paragraphs[i];
            var previous = Styles.Get(paragraph.Format.StyleName).Character;

            var runs = paragraph.Runs
                .Select(r => r.WithFormat(StyleSheet.Restamp(r.Format, previous, style.Character)))
                .ToList();

            _paragraphs[i] = new Paragraph(runs, StyleSheet.ApplyTo(paragraph.Format, style));
        }
    }

    /// <summary>
    /// Redefines a style and re-stamps every paragraph using it — the point of
    /// having named styles at all.
    /// </summary>
    public void UpdateStyle(ParagraphStyle updated)
    {
        var previous = Styles.Get(updated.Name);
        Styles = Styles.With(updated);

        for (var i = 0; i < _paragraphs.Count; i++)
        {
            var paragraph = _paragraphs[i];
            if (!string.Equals(paragraph.Format.StyleName, updated.Name, StringComparison.OrdinalIgnoreCase))
                continue;

            var runs = paragraph.Runs
                .Select(r => r.WithFormat(
                    StyleSheet.Restamp(r.Format, previous.Character, updated.Character)))
                .ToList();

            // By delta too: an indent the paragraph was given of its own stays.
            _paragraphs[i] = new Paragraph(runs, StyleSheet.RestampParagraph(paragraph.Format, previous.Paragraph, updated.Paragraph));
        }
    }

    /// <summary>The style in force at an offset.</summary>
    public ParagraphStyle StyleAt(int offset) => Styles.Get(ParagraphFormatAt(offset).StyleName);

    /// <summary>Every distinct character format used across a range.</summary>
    public IReadOnlyList<CharacterFormat> CharacterFormatsIn(int start, int length)
    {
        start = Math.Clamp(start, 0, Length);
        length = Math.Clamp(length, 0, Length - start);

        if (length <= 0) return new[] { CharacterFormatAt(start) };

        var (fromIndex, fromOffset) = Locate(start);
        var (toIndex, toOffset) = Locate(start + length);

        var formats = new List<CharacterFormat>();
        for (var i = fromIndex; i <= toIndex; i++)
        {
            var p = _paragraphs[i];
            var from = i == fromIndex ? fromOffset : 0;
            var to = i == toIndex ? toOffset : p.Length;
            formats.AddRange(p.FormatsIn(from, to - from));
        }

        return formats.Count == 0 ? new[] { CharacterFormatAt(start) } : formats;
    }

    /// <summary>Formatting that text typed at <paramref name="offset"/> would inherit.</summary>
    public CharacterFormat CharacterFormatAt(int offset)
    {
        var (index, inner) = Locate(offset);
        var paragraph = _paragraphs[index];
        if (paragraph.Runs.Count > 0) return paragraph.FormatAt(inner);

        // An empty paragraph with nothing in it to say: what is typed there
        // carries on the text before, as Word's does, when that is in the same
        // style; otherwise it takes its own style's lettering. Never the bare
        // default, which is no one's chosen font.
        var style = Styles.Get(paragraph.Format.StyleName);
        for (var i = index - 1; i >= 0; i--)
        {
            var before = _paragraphs[i];
            if (before.Runs.Count == 0) continue;
            if (before.Format.StyleName == paragraph.Format.StyleName) return before.Runs[^1].Format;
            break;
        }
        return style.Character;
    }

    public ParagraphFormat ParagraphFormatAt(int offset)
    {
        var (index, _) = Locate(offset);
        return _paragraphs[index].Format;
    }

    /// <summary>Every distinct paragraph format the range touches.</summary>
    public IReadOnlyList<ParagraphFormat> ParagraphFormatsIn(int start, int length)
    {
        start = Math.Clamp(start, 0, Length);
        length = Math.Clamp(length, 0, Length - start);

        var (fromIndex, _) = Locate(start);
        var (toIndex, _) = Locate(start + length);

        var formats = new List<ParagraphFormat>();
        for (var i = fromIndex; i <= toIndex; i++) formats.Add(_paragraphs[i].Format);
        return formats;
    }

    /// <summary>Deep-ish copy. Paragraphs are immutable, so the list is all that needs copying.</summary>
    public TextDocument Clone() => new(_paragraphs);
}
