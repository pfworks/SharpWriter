using System;

namespace SharpWriter.Model;

/// <summary>
/// A stretch of text sharing one <see cref="CharacterFormat"/>, or a single
/// embedded object: a picture or an equation. Immutable, so undo fragments can
/// hold references to runs without defensive copying.
/// </summary>
public sealed class Run
{
    /// <summary>
    /// U+FFFC OBJECT REPLACEMENT CHARACTER: what an image occupies in the text.
    ///
    /// An image counts as exactly one character, so absolute offsets still
    /// index <c>GetText()</c> and selection, deletion, undo and Find all treat
    /// a picture as an ordinary character with no special handling. It is the
    /// same convention Word and WPF use. Equations follow it too.
    /// </summary>
    public const char ObjectReplacement = '￼';

    public const string ObjectReplacementText = "￼";

    public string Text { get; }
    public CharacterFormat Format { get; }

    /// <summary>The picture, when this run is one. Null for ordinary text.</summary>
    public ImageContent? Image { get; }

    /// <summary>The equation, when this run is one. Null otherwise.</summary>
    public EquationContent? Equation { get; }

    /// <summary>The footnote or endnote, when this run is a note's reference. Null otherwise.</summary>
    public NoteContent? Note { get; }

    /// <summary>The table of contents, when this run is one. Null otherwise.</summary>
    public TocContent? Toc { get; }

    /// <summary>The stat block, when this run is one. Null otherwise.</summary>
    public StatBlockContent? StatBlock { get; }

    /// <summary>The cross-reference, when this run is one. Null otherwise.</summary>
    public CrossRefContent? CrossRef { get; }

    /// <summary>A caption's number, when this run is one. Null otherwise.</summary>
    public SequenceContent? Sequence { get; }

    /// <summary>An index entry's mark (Word's XE), when this run is one: no room until formatting marks show it. Null otherwise.</summary>
    public IndexMarkContent? IndexMark { get; }

    /// <summary>The index, when this run is one. Null otherwise.</summary>
    public IndexContent? Index { get; }

    /// <summary>A date field (Word's DATE, TIME, CREATEDATE, SAVEDATE), when this run is one. Null otherwise.</summary>
    public DateFieldContent? DateField { get; }

    /// <summary>A citation (Word's CITATION), when this run is one. Null otherwise.</summary>
    public CitationContent? Citation { get; }

    /// <summary>A bibliography (Word's BIBLIOGRAPHY), when this run is one. Null otherwise.</summary>
    public BibliographyContent? Bibliography { get; }

    public Run(string text, CharacterFormat? format = null, ImageContent? image = null, EquationContent? equation = null, NoteContent? note = null, TocContent? toc = null, StatBlockContent? statBlock = null, CrossRefContent? crossRef = null, SequenceContent? sequence = null,
               IndexMarkContent? indexMark = null, IndexContent? index = null, DateFieldContent? dateField = null,
               CitationContent? citation = null, BibliographyContent? bibliography = null)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Format = format ?? CharacterFormat.Default;
        Image = image;
        Equation = equation;
        Note = note;
        Toc = toc;
        StatBlock = statBlock;
        CrossRef = crossRef;
        Sequence = sequence;
        IndexMark = indexMark;
        Index = index;
        DateField = dateField;
        Citation = citation;
        Bibliography = bibliography;

        if ((image != null ? 1 : 0) + (equation != null ? 1 : 0) + (note != null ? 1 : 0) + (toc != null ? 1 : 0) + (statBlock != null ? 1 : 0) + (crossRef != null ? 1 : 0) + (sequence != null ? 1 : 0) +
            (indexMark != null ? 1 : 0) + (index != null ? 1 : 0) + (dateField != null ? 1 : 0) + (citation != null ? 1 : 0) + (bibliography != null ? 1 : 0) > 1)
            throw new ArgumentException("A run is one object: a picture, an equation, a note, a table of contents, a stat block, a cross-reference, a caption's number, an index mark, an index, a date field, a citation or a bibliography.", nameof(equation));

        if ((image != null || equation != null || note != null || toc != null || statBlock != null || crossRef != null || sequence != null || indexMark != null || index != null || dateField != null || citation != null || bibliography != null) && text != ObjectReplacementText)
        {
            throw new ArgumentException(
                "An object run must hold exactly the object-replacement character.",
                nameof(text));
        }
    }

    /// <summary>Builds a one-character run carrying a picture.</summary>
    public static Run ForImage(ImageContent image, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, image);

    /// <summary>Builds a one-character run carrying an equation.</summary>
    public static Run ForEquation(EquationContent equation, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, equation: equation);

    /// <summary>Builds a one-character run carrying a note's reference and its text.</summary>
    public static Run ForNote(NoteContent note, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, note: note);

    /// <summary>Builds a one-character run carrying a table of contents.</summary>
    public static Run ForToc(TocContent toc, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, toc: toc);

    /// <summary>Builds a one-character run carrying a stat block.</summary>
    public static Run ForStatBlock(StatBlockContent statBlock, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, statBlock: statBlock);

    /// <summary>Builds a one-character run carrying a cross-reference.</summary>
    public static Run ForCrossRef(CrossRefContent crossRef, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, crossRef: crossRef);

    /// <summary>Builds a one-character run carrying a caption's number.</summary>
    public static Run ForSequence(SequenceContent sequence, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, sequence: sequence);

    /// <summary>Builds a one-character run marking an index entry; it is always hidden text, as Word's XE is.</summary>
    public static Run ForIndexMark(IndexMarkContent mark, CharacterFormat? format = null) =>
        new(ObjectReplacementText, (format ?? CharacterFormat.Default) with { Hidden = true }, indexMark: mark);

    /// <summary>Builds a one-character run carrying an index.</summary>
    public static Run ForIndex(IndexContent index, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, index: index);

    /// <summary>Builds a one-character run carrying a date field.</summary>
    public static Run ForDateField(DateFieldContent field, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, dateField: field);

    /// <summary>Builds a one-character run carrying a citation.</summary>
    public static Run ForCitation(CitationContent citation, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, citation: citation);

    /// <summary>Builds a one-character run carrying a bibliography.</summary>
    public static Run ForBibliography(BibliographyContent bibliography, CharacterFormat? format = null) =>
        new(ObjectReplacementText, format, bibliography: bibliography);

    public int Length => Text.Length;

    public bool IsImage => Image != null;

    public bool IsEquation => Equation != null;

    public bool IsNote => Note != null;

    public bool IsToc => Toc != null;

    public bool IsStatBlock => StatBlock != null;

    public bool IsCrossRef => CrossRef != null;

    public bool IsSequence => Sequence != null;

    public bool IsIndexMark => IndexMark != null;

    public bool IsIndex => Index != null;

    public bool IsDateField => DateField != null;

    public bool IsCitation => Citation != null;

    public bool IsBibliography => Bibliography != null;

    /// <summary>A picture, an equation, a note, a table of contents, a stat block, a cross-reference, a caption's number, an index mark or an index: one atomic character that is never merged or split.</summary>
    public bool IsObject => Image != null || Equation != null || Note != null || Toc != null || StatBlock != null || CrossRef != null || Sequence != null || IndexMark != null || Index != null || DateField != null || Citation != null || Bibliography != null;

    public Run WithText(string text) => new(text, Format);

    public Run WithFormat(CharacterFormat format) => new(Text, format, Image, Equation, Note, Toc, StatBlock, CrossRef, Sequence, IndexMark, Index, DateField, Citation, Bibliography);

    public Run WithImage(ImageContent image) => new(ObjectReplacementText, Format, image);

    public Run WithEquation(EquationContent equation) => new(ObjectReplacementText, Format, equation: equation);

    public Run WithNote(NoteContent note) => new(ObjectReplacementText, Format, note: note);

    /// <summary>
    /// Characters [start, start+length) as a new run with the same format.
    /// An object is atomic: any slice that includes its character carries the
    /// whole of it, and any other slice is empty text.
    /// </summary>
    public Run Slice(int start, int length)
    {
        if (!IsObject) return new Run(Text.Substring(start, length), Format);

        return length > 0
            ? new Run(ObjectReplacementText, Format, Image, Equation, Note, Toc, StatBlock, CrossRef, Sequence, IndexMark, Index, DateField, Citation, Bibliography)
            : new Run("", Format);
    }

    public override string ToString() =>
        IsImage ? "Run(image)" : IsEquation ? $"Run(equation {Equation!.Latex})" : IsNote ? $"Run({Note!.Kind} {Note.Text})" : IsToc ? "Run(contents)" : IsStatBlock ? $"Run(stat block {StatBlock!.Name})" : IsCrossRef ? $"Run(cross-reference {CrossRef!.Kind} {CrossRef.Heading})" : IsSequence ? $"Run(number of {Sequence!.Label})" : IsIndexMark ? $"Run(index mark {IndexMark!.Entry})" : IsIndex ? "Run(index)" : IsDateField ? $"Run(field {DateField!.FieldInstruction})" : IsCitation ? $"Run(citation {Citation!.Tag})" : IsBibliography ? "Run(bibliography)" : $"Run(\"{Text}\")";
}
