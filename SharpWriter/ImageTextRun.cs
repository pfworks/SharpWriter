using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// Decoded bitmaps, kept so a picture is not re-decoded on every render.
///
/// Keyed by the image's base64 payload, which is also its identity: two runs
/// holding the same bytes share one bitmap, and resizing an image does not
/// force a decode because only its display size changed.
/// </summary>
public static class ImageCache
{
    private const int Capacity = 64;

    private static readonly Dictionary<string, Bitmap?> Decoded = new();
    private static readonly Queue<string> Order = new();

    public static Bitmap? Get(ImageContent image)
    {
        if (image.Data.Length == 0) return null;

        if (Decoded.TryGetValue(image.Data, out var cached)) return cached;

        Bitmap? bitmap = null;
        try
        {
            using var stream = new MemoryStream(image.ToBytes());
            bitmap = new Bitmap(stream);
        }
        catch
        {
            // A corrupt or unsupported payload caches as null, so the failure
            // costs one decode attempt rather than one per frame.
        }

        Decoded[image.Data] = bitmap;
        Order.Enqueue(image.Data);

        while (Order.Count > Capacity)
        {
            var oldest = Order.Dequeue();
            if (Decoded.Remove(oldest, out var evicted) && !ReferenceEquals(evicted, bitmap))
                evicted?.Dispose();
        }

        return bitmap;
    }
}

/// <summary>
/// One embedded picture, as far as the text layout engine is concerned.
///
/// Avalonia lays out a <see cref="DrawableTextRun"/> alongside real glyphs, so
/// an image wraps, aligns and sits on the baseline like any other character —
/// which is what makes it genuinely inline rather than a box floating over the
/// text.
/// </summary>
public sealed class ImageTextRun : DrawableTextRun
{
    private readonly ImageContent _image;
    private readonly IBrush? _placeholder;

    /// <summary>
    /// Set in text mode: the picture shows as this label in the line's own
    /// font and colour, filling whole cells. A text screen cannot draw a
    /// picture; it can say one is there.
    /// </summary>
    private readonly string? _label;

    public ImageTextRun(
        ImageContent image, double scale, IBrush? placeholder, TextRunProperties properties,
        string? label = null, double labelWidth = 0)
    {
        _image = image;
        _placeholder = placeholder;
        _label = label;
        Properties = properties;

        if (label != null)
        {
            // One line of cells: as tall as the font's line, as wide as the label.
            var probe = new TextLayout(label, properties.Typeface, properties.FontRenderingEmSize, properties.ForegroundBrush);
            Size = new Size(labelWidth, probe.Height);
            _labelBaseline = probe.Baseline;
            return;
        }

        // The picture stands on the baseline, and the run reaches the font's
        // descent below it: Avalonia makes a line as tall as its tallest run,
        // so a picture taller than the text would otherwise leave no room for
        // the text's descenders, and the next line would ride up over them.
        var metrics = properties.Typeface.GlyphTypeface.Metrics;
        var descent = metrics.DesignEmHeight > 0 ? Math.Max(0, metrics.Descent) * properties.FontRenderingEmSize / metrics.DesignEmHeight : 0;
        _pictureHeight = Math.Max(1, image.Height * scale);
        Size = new Size(Math.Max(1, image.Width * scale), _pictureHeight + descent);
    }

    private readonly double _labelBaseline;

    /// <summary>The picture's own height: the run's, less the descent below it.</summary>
    private readonly double _pictureHeight;

    public override Size Size { get; }

    /// <summary>
    /// Not optional: the line asks a drawable run for its properties to work
    /// out the baseline offset, and throws on a run that has none.
    /// </summary>
    public override TextRunProperties Properties { get; }

    /// <summary>
    /// Distance from the top of the run to the text baseline. Sitting the whole
    /// picture above the baseline is what lines it up with the surrounding text
    /// rather than letting it hang below.
    /// </summary>
    public override double Baseline => _label != null ? _labelBaseline : _pictureHeight;

    public override int Length => 1;

    public override void Draw(DrawingContext context, Point origin)
    {
        // Avalonia has already applied Baseline to place the run box, so origin
        // is its top-left corner, not the baseline.
        var bounds = new Rect(origin.X, origin.Y, Size.Width, Size.Height);

        if (_label != null)
        {
            if (Properties.BackgroundBrush is { } background) context.FillRectangle(background, bounds);

            // Character by character, one per cell, so the label sits on the
            // grid like any other text.
            var cell = Size.Width / _label.Length;
            for (var i = 0; i < _label.Length; i++)
            {
                var glyph = new TextLayout(_label[i].ToString(), Properties.Typeface,
                    Properties.FontRenderingEmSize, Properties.ForegroundBrush);
                glyph.Draw(context, new Point(origin.X + i * cell, origin.Y));
            }
            return;
        }

        bounds = bounds.WithHeight(_pictureHeight);
        var bitmap = ImageCache.Get(_image);
        if (bitmap != null)
        {
            context.DrawImage(bitmap, bounds);
            return;
        }

        // A picture that will not decode still takes up its space, with a frame
        // and a cross, rather than vanishing and shifting the text.
        if (_placeholder == null) return;

        var pen = new Pen(_placeholder, 1);
        context.DrawRectangle(null, pen, bounds);
        context.DrawLine(pen, bounds.TopLeft, bounds.BottomRight);
        context.DrawLine(pen, bounds.TopRight, bounds.BottomLeft);
    }
}

/// <summary>
/// Text the view leaves out — a tracked change in the Final or Original view —
/// standing in for all its characters at once and taking no room. A drawable
/// run rather than zero-width characters, because the text screen's letter
/// spacing would give each of those a sliver of a cell.
/// </summary>
public sealed class HiddenTextRun : DrawableTextRun
{
    public HiddenTextRun(int length, TextRunProperties properties)
    {
        Length = length;
        Properties = properties;
        var em = properties.FontRenderingEmSize;
        Size = new Size(0, em);
        Baseline = em * 0.8;
    }

    public override int Length { get; }
    public override Size Size { get; }
    public override TextRunProperties Properties { get; }
    public override double Baseline { get; }
    public override void Draw(DrawingContext drawingContext, Point origin) { }
}

/// <summary>
/// Feeds one paragraph to the layout engine.
///
/// This is the only path the editor uses. It emits plain characters for text, a
/// drawable run where an inline picture sits, and a zero-width space where a
/// *floating* picture is anchored — the anchor still occupies its one text
/// position, so every offset in the document keeps its meaning, but it takes no
/// room on the line because the picture is drawn in its own rectangle.
///
/// Runs are split wherever the selection starts or ends, which is what lets the
/// selected part of a run take the selection colours.
/// </summary>
public sealed class ParagraphTextSource : ITextSource
{
    private readonly record struct Piece(
        int Start, int Length, Run Run, TextRunProperties Properties, int RunOffset);

    /// <summary>
    /// Stands in for a floating picture's anchor. Chosen over a zero-size
    /// drawable run because it renders nothing at all — no .notdef box — and
    /// keeps the line's natural height and baseline, so a paragraph holding
    /// only an anchor is still a normal, clickable line.
    /// </summary>
    private const string FloatAnchor = "​";

    /// <summary>
    /// An empty paragraph still needs one line to put a caret on, and
    /// FormatLine gives nothing back for a source that yields nothing.
    /// </summary>
    private const string EmptyParagraph = "​";

    private readonly List<Piece> _pieces = new();
    private readonly double _scale;
    private readonly IBrush? _placeholder;
    private readonly int _length;

    /// <summary>Non-zero in text mode: pictures become a label this many DIPs wide.</summary>
    private readonly double _pictureLabelWidth;
    private readonly TextRunProperties? _emptyProperties;

    /// <summary>Each note's number, for drawing its reference.</summary>
    private readonly IReadOnlyDictionary<NoteContent, string>? _noteMarkers;

    /// <summary>Runs the view leaves out (tracked changes in the Final or Original view): each character a zero-width one.</summary>
    private readonly Func<Run, bool>? _hidden;

    /// <summary>What each cross-reference shows now: the heading's words, its page, or which way it is.</summary>
    private readonly Func<CrossRefContent, string>? _crossRefs;

    /// <summary>What the caption number at a place in the paragraph shows now: its count of its label.</summary>
    private readonly Func<int, string>? _sequences;

    /// <summary>What each date field shows now (Phase 52).</summary>
    private readonly Func<DateFieldContent, string>? _dates;

    /// <summary>What each citation shows now (Phase 58).</summary>
    private readonly Func<CitationContent, string>? _citations;

    public ParagraphTextSource(
        Paragraph paragraph,
        Func<Run, int, int, TextRunProperties> propertiesFor,
        double scale,
        IBrush? placeholder,
        int selectionStart = 0,
        int selectionLength = 0,
        double pictureLabelWidth = 0,
        IReadOnlyDictionary<NoteContent, string>? noteMarkers = null,
        Func<Run, bool>? hidden = null,
        Func<CrossRefContent, string>? crossRefs = null,
        Func<int, string>? sequences = null,
        Func<DateFieldContent, string>? dates = null,
        Func<CitationContent, string>? citations = null)
    {
        _citations = citations;
        _sequences = sequences;
        _dates = dates;
        _noteMarkers = noteMarkers;
        _crossRefs = crossRefs;
        _hidden = hidden;
        _scale = scale;
        _placeholder = placeholder;
        _pictureLabelWidth = pictureLabelWidth;
        _paragraph = paragraph;
        HasTabs = paragraph.Text.Contains('\t');

        var selectionEnd = selectionStart + selectionLength;
        var start = 0;

        foreach (var run in paragraph.Runs)
        {
            if (run.Length == 0) continue;

            // A picture or equation is atomic: it is never split, whatever the
            // selection does, because half a picture is not a thing.
            if (run.IsObject)
            {
                _pieces.Add(new Piece(start, run.Length, run,
                                      propertiesFor(run, start, run.Length), 0));
                start += run.Length;
                continue;
            }

            foreach (var (from, to) in Split(start, run.Length, selectionStart, selectionEnd, selectionLength))
            {
                _pieces.Add(new Piece(from, to - from, run,
                                      propertiesFor(run, from, to - from), from - start));
            }

            start += run.Length;
        }

        _length = start;

        if (_length == 0)
        {
            _emptyProperties = propertiesFor(
                paragraph.Runs.Count > 0 ? paragraph.Runs[0] : new Run("", paragraph.Format.MarkFormat), 0, 0);
        }
    }

    /// <summary>Run boundaries, plus the selection edges that fall inside it.</summary>
    private static IEnumerable<(int From, int To)> Split(
        int runStart, int runLength, int selectionStart, int selectionEnd, int selectionLength)
    {
        var runEnd = runStart + runLength;
        var cuts = new List<int> { runStart, runEnd };

        if (selectionLength > 0)
        {
            if (selectionStart > runStart && selectionStart < runEnd) cuts.Add(selectionStart);
            if (selectionEnd > runStart && selectionEnd < runEnd) cuts.Add(selectionEnd);
        }

        cuts.Sort();

        for (var i = 0; i < cuts.Count - 1; i++)
        {
            if (cuts[i + 1] > cuts[i]) yield return (cuts[i], cuts[i + 1]);
        }
    }

    /// <summary>Characters the source will produce, which is the paragraph's length.</summary>
    public int Length => _length;

    public TextRun? GetTextRun(int textSourceIndex)
    {
        if (_length == 0)
        {
            // Pattern-matched rather than compared: TextRunProperties defines
            // its own != operator, which does not take a null.
            return textSourceIndex == 0 && _emptyProperties is { } empty
                ? new TextCharacters(EmptyParagraph, empty)
                : null;
        }

        if (textSourceIndex >= _length) return null;

        foreach (var piece in _pieces)
        {
            if (textSourceIndex >= piece.Start + piece.Length) continue;

            // Left out of the view, but still there: every offset keeps its character.
            if (_hidden?.Invoke(piece.Run) == true)
                return new HiddenTextRun(piece.Start + piece.Length - textSourceIndex, piece.Properties);

            // A note's reference: its number raised, or on a text screen in brackets, one cell a character.
            if (piece.Run.Note is { } note)
            {
                var marker = _noteMarkers != null && _noteMarkers.TryGetValue(note, out var m) ? m : "*";
                if (_pictureLabelWidth > 0)
                {
                    var label = "[" + marker + "]";
                    var cell = _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length;
                    return new ImageTextRun(new ImageContent(), _scale, null, piece.Properties, label, cell * label.Length);
                }
                return new NoteReferenceRun(marker, piece.Properties);
            }

            // An index mark, shown only with formatting marks: its field, as Word shows it, in the hidden text's dotted underline.
            if (piece.Run.IndexMark is { } mark)
            {
                var shown = mark.Shown;
                if (_pictureLabelWidth > 0)
                {
                    var cell = _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length;
                    return new ImageTextRun(new ImageContent(), _scale, null, piece.Properties, shown, cell * shown.Length);
                }
                return new CrossRefTextRun(shown, piece.Properties);
            }

            // An index: a thin row; the editor draws its entries below it.
            if (piece.Run.Index != null || piece.Run.Bibliography != null)
            {
                var cell = _pictureLabelWidth > 0 ? _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length : 1;
                return new StatBlockTextRun(piece.Properties, cell);
            }

            // A caption's number: its count now, in its lettering; on a text screen, a cell a figure.
            if (piece.Run.Sequence != null)
            {
                var shown = _sequences?.Invoke(piece.Start) ?? "?";
                if (_pictureLabelWidth > 0)
                {
                    var cell = _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length;
                    return new ImageTextRun(new ImageContent(), _scale, null, piece.Properties, shown, cell * shown.Length);
                }
                return new CrossRefTextRun(shown, piece.Properties);
            }

            // A citation (Phase 58): what its source makes of it in the document's style; on a text screen, a cell a character.
            if (piece.Run.Citation is { } citation)
            {
                var shown = _citations?.Invoke(citation) ?? citation.LastShown ?? "(" + citation.Tag + ")";
                if (_pictureLabelWidth > 0)
                {
                    var cell = _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length;
                    return new ImageTextRun(new ImageContent(), _scale, null, piece.Properties, shown, cell * shown.Length);
                }
                return new CrossRefTextRun(shown, piece.Properties);
            }

            // A date field: the date it shows now, in its own lettering; on a text screen, a cell a character.
            if (piece.Run.DateField is { } date)
            {
                var shown = _dates?.Invoke(date) ?? DateFields.Shown(date, null);
                if (_pictureLabelWidth > 0)
                {
                    var cell = _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length;
                    return new ImageTextRun(new ImageContent(), _scale, null, piece.Properties, shown, cell * shown.Length);
                }
                return new CrossRefTextRun(shown, piece.Properties);
            }

            // A cross-reference: what it shows now, in its own lettering; on a text screen, a cell a character.
            if (piece.Run.CrossRef is { } reference)
            {
                var shown = _crossRefs?.Invoke(reference) ?? reference.Heading;
                if (_pictureLabelWidth > 0)
                {
                    var cell = _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length;
                    return new ImageTextRun(new ImageContent(), _scale, null, piece.Properties, shown, cell * shown.Length);
                }
                return new CrossRefTextRun(shown, piece.Properties);
            }

            // A table of contents: one row tall, drawn by the editor from its layout.
            if (piece.Run.Toc != null)
            {
                var cell = _pictureLabelWidth > 0 ? _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length : 1;
                return new ContentsTextRun(piece.Properties, cell);
            }

            // A stat block: a thin row, its top; the editor draws the rest below it.
            if (piece.Run.StatBlock != null)
            {
                var cell = _pictureLabelWidth > 0 ? _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length : 1;
                return new StatBlockTextRun(piece.Properties, cell);
            }

            if (piece.Run.Equation is { } equation)
            {
                // A text screen shows the source, in whole cells; anywhere else, the typeset maths.
                if (_pictureLabelWidth > 0)
                {
                    var label = TextMode.TextModeProjection.EquationLabel(equation);
                    var cell = _pictureLabelWidth / TextMode.TextModeProjection.PictureLabel.Length;
                    return new ImageTextRun(new ImageContent(), _scale, null, piece.Properties, label, cell * label.Length);
                }
                return new EquationTextRun(equation, piece.Properties);
            }

            if (piece.Run.Image is { } image)
            {
                // Atomic: only ever returned from its own first index.
                if (_pictureLabelWidth > 0)
                {
                    return new ImageTextRun(image, _scale, _placeholder, piece.Properties,
                        TextMode.TextModeProjection.PictureLabel, _pictureLabelWidth);
                }

                return image.IsFloating
                    ? new TextCharacters(FloatAnchor, piece.Properties)
                    : new ImageTextRun(image, _scale, _placeholder, piece.Properties);
            }

            // Text may be entered part-way through, after a line break.
            var within = textSourceIndex - piece.Start;
            var text = piece.Run.Text.Substring(piece.RunOffset + within, piece.Length - within);

            // A tab is a run of its own, as wide as it takes to reach its stop;
            // the text before one ends at it.
            if (text[0] == '\t') return Tab(textSourceIndex, piece.Properties);
            if (text.IndexOf('\t') is var tab and > 0) text = text.Substring(0, tab);

            var format = piece.Run.Format;
            if (format.SmallCaps || format.AllCaps || (format.Underline && format.UnderlineStyle == UnderlineStyle.Words))
                return Lettered(text, format, piece.Properties);
            return new TextCharacters(text, piece.Properties);
        }

        return null;
    }

    // ---- tabs ----------------------------------------------------------

    /// <summary>
    /// Where the line being formatted starts in the paragraph. The editor sets
    /// it before each line, so a tab knows how far along its line it is; a
    /// tab's width depends on it, and on nothing else that changes.
    /// </summary>
    public int LineStart { get; set; }

    /// <summary>The paragraph's properties without wrapping, for measuring a stretch of a line.</summary>
    public TextParagraphProperties? MeasureProperties { get; set; }

    /// <summary>On a text screen, the cell width every tab ends on a multiple of; 0 elsewhere.</summary>
    public double SnapWidth { get; set; }

    /// <summary>Whether the paragraph has a tab: its lines are formatted afresh from their start, never from a break's left-over runs, which would keep a tab's width from another line.</summary>
    public bool HasTabs { get; }

    private readonly Paragraph _paragraph;
    private readonly Dictionary<(int Line, int At), (double Width, TabLeader Leader)> _tabs = new();

    /// <summary>
    /// A tab at <paramref name="at"/>: to the next stop past where it stands,
    /// measured from the margin as Word measures; for a right, centred or
    /// decimal stop, less the text after it up to the next tab.
    /// </summary>
    private TextRun Tab(int at, TextRunProperties properties)
    {
        if (!_tabs.TryGetValue((LineStart, at), out var tab))
        {
            var format = _paragraph.Format;
            var x = Measure(LineStart, at);
            var origin = (format.EffectiveIndentLeft + (LineStart == 0 ? format.FirstLineLead : 0)) * _scale;
            var stop = TabStops.Next(format.Tabs, (origin + x) / _scale, LineStart == 0 ? format.HangingStop : null);
            var width = stop.Position * _scale - origin - x;
            if (stop.Alignment != TabAlignment.Left)
            {
                var (end, point) = Segment(at + 1);
                width -= stop.Alignment switch
                {
                    TabAlignment.Right => Measure(at + 1, end),
                    TabAlignment.Center => Measure(at + 1, end) / 2,
                    _ => Measure(at + 1, point),
                };
            }

            // Text too wide to end at its stop pushes on past it, as in Word.
            width = Math.Max(0, width);
            if (SnapWidth > 0) width = Math.Max(0, Math.Round((x + width) / SnapWidth) * SnapWidth - x);
            _tabs[(LineStart, at)] = tab = (width, stop.Leader);
        }
        return new TabTextRun(tab.Width, properties, tab.Leader);
    }
    /// <summary>The text after a tab that its stop lines up: to the next tab, line break or the end; and where its decimal point is.</summary>
    private (int End, int Point) Segment(int from)
    {
        var text = _paragraph.Text;
        var separator = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var end = from;
        var point = -1;
        while (end < text.Length && text[end] != '\t' && text[end] != TextDocument.LineBreak)
        {
            if (point < 0 && separator.Length > 0 && text[end] == separator[0]) point = end;
            end++;
        }
        return (end, point < 0 ? end : point);
    }

    /// <summary>How wide characters [from, to) of the paragraph are on one line, in DIPs.</summary>
    private double Measure(int from, int to)
    {
        if (to <= from || MeasureProperties == null) return 0;
        var line = TextFormatter.Current.FormatLine(new Stretch(this, to), from, 1e6, MeasureProperties);
        return line?.WidthIncludingTrailingWhitespace ?? 0;
    }

    /// <summary>The paragraph's runs, ending at a place.</summary>
    private sealed class Stretch : ITextSource
    {
        private readonly ParagraphTextSource _source;
        private readonly int _end;

        public Stretch(ParagraphTextSource source, int end) => (_source, _end) = (source, end);

        public TextRun? GetTextRun(int textSourceIndex)
        {
            if (textSourceIndex >= _end) return new TextEndOfParagraph();
            var run = _source.GetTextRun(textSourceIndex);
            if (run is TextCharacters characters && textSourceIndex + characters.Length > _end)
                return new TextCharacters(characters.Text.Slice(0, _end - textSourceIndex), characters.Properties!);
            return run ?? new TextEndOfParagraph();
        }
    }

    /// <summary>
    /// Text in capitals, small capitals, or underlined under its words only:
    /// as far as the first character that is drawn differently from the
    /// first, in the case it is shown in. One character for one, always.
    /// </summary>
    private static TextCharacters Lettered(string text, CharacterFormat format, TextRunProperties properties)
    {
        var words = format.Underline && format.UnderlineStyle == UnderlineStyle.Words;
        (bool Small, bool Gap) Kind(char c) => (format.IsSmallCap(c), words && char.IsWhiteSpace(c));

        var kind = Kind(text[0]);
        var end = 1;
        while (end < text.Length && Kind(text[end]) == kind) end++;

        var shown = format.Shown(text.Substring(0, end));
        if (!kind.Small && !kind.Gap) return new TextCharacters(shown, properties);

        var decorations = properties.TextDecorations;
        if (kind.Gap && decorations != null)
        {
            var kept = new TextDecorationCollection();
            foreach (var d in decorations)
                if (d.Location != TextDecorationLocation.Underline) kept.Add(d);
            decorations = kept.Count == 0 ? null : kept;
        }

        var em = properties.FontRenderingEmSize * (kind.Small ? CharacterFormat.SmallCapsShare : 1);
        var drawn = properties as DrawnRunProperties;
        return new TextCharacters(shown, new DrawnRunProperties(
            properties, em, decorations, drawn?.Raise ?? 0, kind.Gap ? null : drawn?.Wave));
    }
}

/// <summary>
/// A tab in a line: one character of the document, as wide as the source
/// worked out it must be to reach its stop, and filled with its stop's
/// leader. Avalonia gives a tab a fixed width and knows no stops, so it is
/// never handed one as text.
/// </summary>
public sealed class TabTextRun : DrawableTextRun
{
    private readonly TabLeader _leader;

    public TabTextRun(double width, TextRunProperties properties, TabLeader leader)
    {
        Properties = properties;
        _leader = leader;
        var layout = new TextLayout(" ", properties.Typeface, properties.FontRenderingEmSize, properties.ForegroundBrush);
        Size = new Size(width, layout.Height);
        Baseline = layout.Baseline;
    }

    public override Size Size { get; }
    public override TextRunProperties Properties { get; }
    public override double Baseline { get; }
    public override int Length => 1;

    public override void Draw(DrawingContext context, Point origin)
    {
        if (Properties.BackgroundBrush is { } background) context.FillRectangle(background, new Rect(origin, Size));
        if (_leader == TabLeader.None || Size.Width < 1 || Properties.ForegroundBrush is not { } ink) return;

        var em = Properties.FontRenderingEmSize;
        var y = origin.Y + Baseline;
        var right = origin.X + Size.Width;
        switch (_leader)
        {
            case TabLeader.Dots:
            {
                // Dots on a grid from the line's start, so the rows of dots in a table of contents line up.
                var step = Math.Max(2, em * 0.3);
                var radius = Math.Max(0.5, em * 0.045);
                for (var x = Math.Ceiling((origin.X + step / 2) / step) * step; x < right - step / 3; x += step)
                    context.DrawEllipse(ink, null, new Point(x, y - radius), radius, radius);
                break;
            }
            case TabLeader.Dashes:
            {
                var pen = new Pen(ink, Math.Max(0.6, em / 18));
                var step = Math.Max(3, em * 0.45);
                for (var x = Math.Ceiling(origin.X / step) * step + step * 0.15; x + step * 0.5 < right; x += step)
                    context.DrawLine(pen, new Point(x, y - em * 0.25), new Point(x + step * 0.55, y - em * 0.25));
                break;
            }
            default:
                context.DrawLine(new Pen(ink, Math.Max(0.6, em / 16)), new Point(origin.X + 1, y + em * 0.08), new Point(right - 1, y + em * 0.08));
                break;
        }
    }
}

/// <summary>
/// A run's properties with what Avalonia cannot draw by itself, for the
/// editor's own line drawing: how far it is raised (superscript) or lowered
/// (subscript), and the brush of a wavy underline. They stay with the shaped
/// runs a line is made of, whatever the formatter splits.
/// </summary>
public sealed class DrawnRunProperties : GenericTextRunProperties
{
    public DrawnRunProperties(TextRunProperties properties, double em, TextDecorationCollection? decorations, double raise, IBrush? wave)
        : base(properties.Typeface, em, decorations, properties.ForegroundBrush, properties.BackgroundBrush,
               properties.BaselineAlignment, properties.CultureInfo)
    {
        Raise = raise;
        Wave = wave;
    }

    /// <summary>In DIPs, up being positive.</summary>
    public double Raise { get; }

    public IBrush? Wave { get; }
}

/// <summary>
/// A cross-reference in a line: the words it shows now, set as the text
/// around it is, on the baseline. One character of the document, whatever it
/// shows, so the caret steps over it in one move.
/// </summary>
public sealed class CrossRefTextRun : DrawableTextRun
{
    private readonly TextLayout _layout;

    public CrossRefTextRun(string shown, TextRunProperties properties)
    {
        Properties = properties;
        _layout = new TextLayout(shown, properties.Typeface, properties.FontRenderingEmSize, properties.ForegroundBrush,
                                 textDecorations: properties.TextDecorations);
        Size = new Size(Math.Max(1, _layout.WidthIncludingTrailingWhitespace), _layout.Height);
        Baseline = _layout.Baseline;
    }

    public override Size Size { get; }
    public override TextRunProperties Properties { get; }
    public override double Baseline { get; }

    public override void Draw(DrawingContext drawingContext, Point origin)
    {
        if (Properties.BackgroundBrush is { } background) drawingContext.FillRectangle(background, new Rect(origin, Size));
        _layout.Draw(drawingContext, origin);
    }
}
