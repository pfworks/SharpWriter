using System;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SharpWriter.Model;

namespace SharpWriter;

// The format painter, as in Word: pick up the formatting at the caret or
// selection, then the next selection made with the mouse takes it (a plain
// click, the word clicked). Armed for one go, or kept armed until Esc or the
// brush is pressed again. Ctrl+Shift+C and Ctrl+Shift+V do the same from
// the keyboard. Painting is one undo step and copies how text looks, never
// its tracked changes or comments (see Model/FormatPainter.cs).
public partial class DocumentEditor
{
    private PaintedFormat? _painter;

    /// <summary>True while the next mouse selection will be painted.</summary>
    public bool FormatPainterArmed => _painter != null;

    /// <summary>True when the painter stays armed after painting (a double-click on the brush).</summary>
    public bool FormatPainterSticky { get; private set; }

    public event EventHandler? FormatPainterChanged;

    /// <summary>Picks up the formatting at the caret or selection and arms the painter.</summary>
    public void ArmFormatPainter(bool sticky)
    {
        var (start, length) = Selection;
        _painter = FormatPainter.Copy(_document, start, length);
        FormatPainterSticky = sticky;
        Cursor = BrushCursor();
        FormatPainterChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DisarmFormatPainter()
    {
        if (_painter == null) return;
        _painter = null;
        FormatPainterSticky = false;
        Cursor = null;
        FormatPainterChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ctrl+Shift+C: the formatting at the caret or selection. The window keeps it, so it pastes into any document.</summary>
    public PaintedFormat CopyFormat()
    {
        var (start, length) = Selection;
        return FormatPainter.Copy(_document, start, length);
    }

    /// <summary>Ctrl+Shift+V: paints formatting over the selection, or with none the word at the caret.</summary>
    public void PasteFormat(PaintedFormat format)
    {
        var (start, length) = Selection;
        if (length == 0) (start, length) = WordToPaint(start);
        PaintFormat(format, start, length);
    }

    /// <summary>A mouse selection has been made: paint it, if the painter is armed.</summary>
    private void PaintAfterMouse()
    {
        if (_painter is not { } painter) return;
        var (start, length) = Selection;
        if (length == 0) (start, length) = WordToPaint(start);
        PaintFormat(painter, start, length);
        if (!FormatPainterSticky) DisarmFormatPainter();
    }

    /// <summary>The word a bare caret paints: the one it is in or at the end of; none between words.</summary>
    private (int Start, int Length) WordToPaint(int caret)
    {
        var text = Text;
        var at = caret < text.Length && IsWordChar(text[caret]) ? caret
               : caret > 0 && IsWordChar(text[caret - 1]) ? caret - 1
               : -1;
        if (at < 0) return (caret, 0);
        var (start, end) = WordAt(at);
        return (start, end - start);
    }

    /// <summary>
    /// Paints formatting over a range, as one undo step: the lettering over
    /// its characters, and the paragraph formatting, when there is some, over
    /// every paragraph the range touches.
    /// </summary>
    private void PaintFormat(PaintedFormat painted, int start, int length)
    {
        // Letters only, and no letters: nothing changes but what typing there gets.
        if (length == 0 && painted.Paragraph == null)
        {
            SetSelectionSilently(start, start);
            _pendingFormat = painted.Character;
            RaiseSelectionChanged();
            return;
        }

        var (fromIndex, _) = _document.Locate(start);
        var (toIndex, _) = _document.Locate(start + length);
        var spanStart = _document.StartOfParagraph(fromIndex);
        var spanLength = _document.StartOfParagraph(toIndex) + _document.Paragraphs[toIndex].Length - spanStart;

        // Authoritative both ways, as in ApplyStyle, so undo restores the paragraph formatting too.
        var before = _document.Extract(spanStart, spanLength).AsAuthoritative();
        if (length > 0) _document.MapCharacterFormat(start, length, f => FormatPainter.Paint(f, painted.Character));
        if (painted.Paragraph is { } paragraph) _document.MapParagraphFormat(start, length, f => FormatPainter.Paint(f, paragraph));
        var after = _document.Extract(spanStart, spanLength).AsAuthoritative();

        _document.Replace(spanStart, spanLength, before);
        Undo.Apply(_document, spanStart, spanLength, after, _caretIndex);

        SetSelectionSilently(start, start + length);

        // Nothing to letter: what is typed there next takes the painted lettering.
        if (length == 0) _pendingFormat = painted.Character;

        InvalidateLayoutCache();
        RaiseSelectionChanged();
    }

    private static Cursor? _brushCursor;

    /// <summary>An I-beam with a brush beside it, as Word shows; the hand where a platform has no bitmap cursors.</summary>
    private static Cursor BrushCursor()
    {
        if (_brushCursor != null) return _brushCursor;
        try
        {
            var bitmap = new RenderTargetBitmap(new PixelSize(32, 32), new Vector(96, 96));
            using (var context = bitmap.CreateDrawingContext())
            {
                var ink = new Pen(Brushes.Black, 1.5);
                var halo = new Pen(Brushes.White, 3.5);
                // The I-beam, haloed so it shows on dark paper too.
                foreach (var pen in new[] { halo, ink })
                {
                    context.DrawLine(pen, new Point(6, 4), new Point(6, 24));
                    context.DrawLine(pen, new Point(3, 4), new Point(9, 4));
                    context.DrawLine(pen, new Point(3, 24), new Point(9, 24));
                }
                // The brush: a handle, a ferrule and bristles.
                var bristles = new StreamGeometry();
                using (var g = bristles.Open())
                {
                    g.BeginFigure(new Point(13, 20), true);
                    g.LineTo(new Point(21, 20));
                    g.LineTo(new Point(20, 27));
                    g.LineTo(new Point(14, 27));
                    g.EndFigure(true);
                }
                context.DrawRectangle(Brushes.SaddleBrown, new Pen(Brushes.White, 1), new Rect(15, 6, 4, 10));
                context.DrawRectangle(Brushes.Silver, new Pen(Brushes.Black, 1), new Rect(13, 16, 8, 4));
                context.DrawGeometry(Brushes.Black, new Pen(Brushes.White, 1), bristles);
            }
            _brushCursor = new Cursor(bitmap, new PixelPoint(6, 14));
        }
        catch (Exception)
        {
            _brushCursor = new Cursor(StandardCursorType.Hand);
        }
        return _brushCursor;
    }
}
