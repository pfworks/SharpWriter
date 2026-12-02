using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// The ruler above the document, as Word's: inches along the caret's column,
/// its margins shaded, the paragraph's indents as markers and its tab stops
/// as their glyphs, the default stops as ticks past the last.
///
/// <list type="bullet">
/// <item>Click the box at the left end to choose what kind of stop a click sets: left, centre, right or decimal.</item>
/// <item>Click on the ruler to set a stop there; drag one to move it, or down off the ruler to take it away.</item>
/// <item>Drag the top triangle for the first line's indent, the bottom one for the rest of the lines (the first staying put), the box under it for both, and the right triangle for the right indent.</item>
/// <item>Double-click a stop for the Tabs dialog.</item>
/// </list>
///
/// Positions snap to a sixteenth of an inch; hold Alt to place freely.
/// Each drag is one change, given to the window to make (<see cref="Changed"/>).
/// </summary>
public sealed class Ruler : Control
{
    public const double RulerHeight = 26;

    /// <summary>The selector's width at the left end.</summary>
    private const double Selector = 22;

    /// <summary>How near the pointer must be to take hold of a marker, in DIPs.</summary>
    private const double Reach = 5;

    /// <summary>The editor whose caret the ruler follows.</summary>
    public Func<DocumentEditor?>? EditorOf { get; set; }

    /// <summary>A change to the caret's paragraphs, and what to call it in the status bar.</summary>
    public event Action<Func<ParagraphFormat, ParagraphFormat>, string>? Changed;

    /// <summary>A stop double-clicked: the Tabs dialog, please.</summary>
    public event Action? TabsRequested;

    /// <summary>What kind of stop a click sets.</summary>
    public TabAlignment Kind { get; set; } = TabAlignment.Left;

    public Ruler()
    {
        Height = RulerHeight;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Arrow);
    }

    // ---- where things are ----

    private enum Part { None, Selector, Tab, FirstLine, Hanging, LeftBox, Right }

    private sealed record Frame(double Left, double Right, double Scale, ParagraphFormat Format);

    /// <summary>The caret's column, in the ruler's coordinates.</summary>
    private Frame? Current()
    {
        var editor = EditorOf?.Invoke();
        if (editor == null || editor.RulerFrame() is not { } frame) return null;
        var left = editor.TranslatePoint(new Point(frame.Left, 0), this);
        var right = editor.TranslatePoint(new Point(frame.Right, 0), this);
        if (left == null || right == null) return null;
        return new Frame(left.Value.X, right.Value.X, frame.Scale, editor.CurrentParagraphFormat);
    }

    private static double ListOffset(ParagraphFormat f) => f.EffectiveIndentLeft - f.IndentLeft;

    // ---- the drag ----

    private Part _dragging;
    private TabStop? _tab;           // the stop being dragged, as it was
    private double _at;              // where the dragged marker is now, in points from the margin
    private bool _off;               // dragged down off the ruler: let go to take it away
    private Frame? _frame;

    private double Snap(double points, KeyModifiers modifiers) =>
        modifiers.HasFlag(KeyModifiers.Alt) ? points : Math.Round(points / 4.5) * 4.5;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetPosition(this);
        if (point.X < Selector)
        {
            Kind = (TabAlignment)(((int)Kind + 1) % 4);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (Current() is not { } frame) return;
        _frame = frame;
        var f = frame.Format;
        double X(double points) => frame.Left + points * frame.Scale;
        var points = (point.X - frame.Left) / frame.Scale;

        // Indent markers first, then stops; a click elsewhere sets a stop.
        var low = point.Y > Bounds.Height / 2;
        var firstX = X(f.EffectiveIndentLeft + f.FirstLineLead);
        var leftX = X(f.EffectiveIndentLeft);
        var rightX = frame.Right - f.IndentRight * frame.Scale;

        _dragging = Part.None;
        if (!low && !f.IsList && Math.Abs(point.X - firstX) <= Reach) _dragging = Part.FirstLine;
        else if (low && point.Y > Bounds.Height - 7 && Math.Abs(point.X - leftX) <= Reach) _dragging = Part.LeftBox;
        else if (low && Math.Abs(point.X - leftX) <= Reach) _dragging = Part.Hanging;
        else if (low && Math.Abs(point.X - rightX) <= Reach) _dragging = Part.Right;
        else if (f.Tabs?.FirstOrDefault(t => Math.Abs(X(t.Position) - point.X) <= Reach) is { } stop)
        {
            if (e.ClickCount >= 2) { TabsRequested?.Invoke(); e.Handled = true; return; }
            (_dragging, _tab) = (Part.Tab, stop);
        }
        else if (point.X >= frame.Left && point.X <= frame.Right)
        {
            // A new stop: set where clicked, and held to be dragged into place.
            (_dragging, _tab) = (Part.Tab, null);
        }

        if (_dragging == Part.None) return;
        _at = _dragging switch
        {
            Part.FirstLine => f.EffectiveIndentLeft + f.FirstLineLead,
            Part.Hanging or Part.LeftBox => f.EffectiveIndentLeft,
            Part.Right => f.IndentRight,
            _ => _tab?.Position ?? Math.Max(0, Snap(points, e.KeyModifiers)),
        };
        _off = false;
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_dragging == Part.None || _frame is not { } frame)
        {
            ToolTip.SetTip(this, point.X < Selector ? $"{KindName(Kind)} tab: click to change" : null);
            return;
        }

        var points = (point.X - frame.Left) / frame.Scale;
        _at = _dragging == Part.Right
            ? Math.Max(0, Snap((frame.Right - point.X) / frame.Scale, e.KeyModifiers))
            : Math.Max(_dragging is Part.Hanging or Part.LeftBox ? ListOffset(frame.Format) : 0, Snap(points, e.KeyModifiers));
        _off = _dragging == Part.Tab && point.Y > Bounds.Height + 14;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragging == Part.None || _frame is not { } frame) return;
        var part = _dragging;
        _dragging = Part.None;
        e.Pointer.Capture(null);
        InvalidateVisual();

        var f = frame.Format;
        var at = _at;
        switch (part)
        {
            case Part.Tab:
            {
                var stops = f.Tabs ?? TabStops.None;
                if (_tab != null) stops = stops.Without(_tab.Position);
                string said;
                if (_off) said = _tab == null ? "" : $"Tab stop at {Measurement.Inches(_tab.Position)} cleared";
                else
                {
                    var placed = (_tab ?? new TabStop(at, Kind)) with { Position = at };
                    stops = stops.With(placed);
                    said = _tab == null ? $"{KindName(placed.Alignment)} tab set at {Measurement.Inches(at)}"
                                        : $"Tab stop moved to {Measurement.Inches(at)}";
                }
                if (said.Length == 0) return;
                var final = stops.Count == 0 ? null : stops;
                Changed?.Invoke(p => p with { Tabs = final }, said);
                break;
            }
            case Part.FirstLine:
                Changed?.Invoke(p => p with { FirstLineIndent = at - p.EffectiveIndentLeft }, $"First line at {Measurement.Inches(at)}");
                break;
            case Part.Hanging:
            {
                // The rest of the lines move; the first stays where it was on the page.
                var firstAt = f.EffectiveIndentLeft + f.FirstLineIndent;
                Changed?.Invoke(p => p with
                {
                    IndentLeft = Math.Max(0, at - ListOffset(p)),
                    FirstLineIndent = p.IsList ? p.FirstLineIndent : firstAt - Math.Max(ListOffset(p), at),
                }, $"Left indent at {Measurement.Inches(at)}");
                break;
            }
            case Part.LeftBox:
                Changed?.Invoke(p => p with { IndentLeft = Math.Max(0, at - ListOffset(p)) }, $"Left indent at {Measurement.Inches(at)}, the first line with it");
                break;
            case Part.Right:
                Changed?.Invoke(p => p with { IndentRight = Math.Max(0, at) }, $"Right indent {Measurement.Inches(at)} from the margin");
                break;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = Part.None;
        InvalidateVisual();
    }

    public static string KindName(TabAlignment kind) => kind switch
    {
        TabAlignment.Center => "Centre",
        TabAlignment.Right => "Right",
        TabAlignment.Decimal => "Decimal",
        _ => "Left",
    };

    // ---- drawing ----

    private IBrush Brush(string key, IBrush fallback) => this.FindResource(key) as IBrush ?? fallback;

    public override void Render(DrawingContext context)
    {
        var chrome = Brush("SwChromeBackground", Brushes.Gainsboro);
        var ink = Brush("SwChromeForeground", Brushes.Black);
        var border = Brush("SwChromeBorder", Brushes.Gray);
        var paper = Brush("SwEditorBackground", Brushes.White);
        var text = Brush("SwEditorForeground", Brushes.Black);
        var h = Bounds.Height;
        context.FillRectangle(chrome, new Rect(Bounds.Size));

        var frame = _dragging != Part.None && _frame != null ? _frame : Current();
        if (frame != null)
        {
            var f = frame.Format;
            double X(double points) => frame.Left + points * frame.Scale;
            var band = new Rect(0, 4, Bounds.Width, h - 8);

            // The column white, the margins shaded either side (in the border's colour, faint, so every theme shows them).
            using (context.PushOpacity(0.13)) context.FillRectangle(Brushes.Black, band);
            context.FillRectangle(paper, new Rect(Math.Max(Selector, frame.Left), band.Y, Math.Max(0, frame.Right - Math.Max(Selector, frame.Left)), band.Height));
            var pen = new Pen(text, 1);
            var faint = new Pen(text, 1) { DashStyle = null };

            // Ticks every eighth of an inch from the margin, numbered at each inch, both ways.
            var typeface = new Typeface(FontFamily.Default);
            for (var k = (int)Math.Floor(-(frame.Left - Selector) / frame.Scale / 9); ; k++)
            {
                var x = X(k * 9.0);
                if (x > Bounds.Width) break;
                if (x < Selector) continue;
                var y = band.Bottom;
                if (k % 8 == 0)
                {
                    if (k != 0)
                    {
                        var label = new FormattedText(Math.Abs(k / 8).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                                                      FlowDirection.LeftToRight, typeface, 9, text);
                        context.DrawText(label, new Point(x - label.Width / 2, band.Y + (band.Height - label.Height) / 2));
                    }
                }
                else
                {
                    var length = k % 4 == 0 ? 5 : k % 2 == 0 ? 3 : 2;
                    context.DrawLine(faint, new Point(Math.Round(x) + 0.5, band.Center.Y - length / 2.0), new Point(Math.Round(x) + 0.5, band.Center.Y + length / 2.0));
                }
            }
            context.DrawRectangle(null, new Pen(border, 1), band);

            // The default stops: faint ticks along the foot, past the last stop of the paragraph's own.
            var last = f.Tabs is { Count: > 0 } own ? own[^1].Position : 0;
            for (var at = (Math.Floor(last / TabStops.DefaultInterval) + 1) * TabStops.DefaultInterval; X(at) < frame.Right; at += TabStops.DefaultInterval)
                context.DrawLine(new Pen(border, 1), new Point(Math.Round(X(at)) + 0.5, band.Bottom), new Point(Math.Round(X(at)) + 0.5, band.Bottom + 3));

            // The stops, the one being dragged where it is going.
            foreach (var stop in f.Tabs ?? TabStops.None)
            {
                if (_dragging == Part.Tab && _tab == stop) continue;
                DrawStop(context, X(stop.Position), band.Bottom - 1, stop.Alignment, ink, 1);
            }
            if (_dragging == Part.Tab && !_off) DrawStop(context, X(_at), band.Bottom - 1, _tab?.Alignment ?? Kind, ink, 1);

            // The indents: the first line's at the top, the rest's at the foot with its box, the right's.
            var first = _dragging == Part.FirstLine ? _at : f.EffectiveIndentLeft + f.FirstLineLead;
            var left = _dragging is Part.Hanging or Part.LeftBox ? _at : f.EffectiveIndentLeft;
            if (_dragging == Part.LeftBox) first = _at + f.FirstLineLead;
            var right = frame.Right - (_dragging == Part.Right ? _at : f.IndentRight) * frame.Scale;
            var marker = Brush("SwChromeBackground", Brushes.LightGray);
            if (!f.IsList) Triangle(context, X(first), 0, true, marker, ink);
            Triangle(context, X(left), h - 11, false, marker, ink);
            context.DrawRectangle(marker, new Pen(ink, 1), new Rect(Math.Round(X(left)) - 4.5, h - 5.5, 9, 5));
            Triangle(context, right, h - 11, false, marker, ink);

            // While dragging, a line down the page is shown in Word; here, the place in words.
            if (_dragging != Part.None)
            {
                var tip = _off ? "Let go to clear" : Measurement.Inches(_at);
                var label = new FormattedText(tip, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 9, ink);
                var x = (_dragging == Part.Right ? frame.Right - _at * frame.Scale : X(_at)) + 6;
                context.FillRectangle(chrome, new Rect(x - 2, 0, label.Width + 4, label.Height));
                context.DrawText(label, new Point(x, 0));
            }
        }

        // The kind of stop a click sets.
        var box = new Rect(3, 4, Selector - 6, h - 8);
        context.FillRectangle(paper, box);
        context.DrawRectangle(null, new Pen(border, 1), box);
        DrawStop(context, box.Center.X - 1, box.Bottom - 4, Kind, text, 1.5);
    }

    /// <summary>A stop's glyph, its foot on <paramref name="y"/>: └ left, ┴ centre, ┘ right, ┴ with a dot for decimal.</summary>
    private static void DrawStop(DrawingContext context, double x, double y, TabAlignment kind, IBrush ink, double weight)
    {
        var pen = new Pen(ink, weight * 1.5);
        x = Math.Round(x) + 0.5;
        const double up = 7, across = 5;
        context.DrawLine(pen, new Point(x, y - up), new Point(x, y));
        switch (kind)
        {
            case TabAlignment.Left: context.DrawLine(pen, new Point(x, y), new Point(x + across, y)); break;
            case TabAlignment.Right: context.DrawLine(pen, new Point(x - across, y), new Point(x, y)); break;
            default:
                context.DrawLine(pen, new Point(x - across, y), new Point(x + across, y));
                if (kind == TabAlignment.Decimal) context.DrawEllipse(ink, null, new Point(x + 3, y - 4), 1.2, 1.2);
                break;
        }
    }

    /// <summary>An indent marker: a triangle pointing down from the top, or up from <paramref name="top"/>.</summary>
    private static void Triangle(DrawingContext context, double x, double top, bool down, IBrush fill, IBrush ink)
    {
        x = Math.Round(x) + 0.5;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            if (down)
            {
                g.BeginFigure(new Point(x - 4.5, top + 0.5), true);
                g.LineTo(new Point(x + 4.5, top + 0.5));
                g.LineTo(new Point(x, top + 6.5));
            }
            else
            {
                g.BeginFigure(new Point(x, top), true);
                g.LineTo(new Point(x + 4.5, top + 5.5));
                g.LineTo(new Point(x - 4.5, top + 5.5));
            }
            g.EndFigure(true);
        }
        context.DrawGeometry(fill, new Pen(ink, 1), geometry);
    }
}
