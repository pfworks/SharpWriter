using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SharpWriter.Keyboard;

namespace SharpWriter;

/// <summary>
/// The F1–F10 legend along the bottom of the window, after the strip of
/// function-key labels DOS word processors kept on screen.
///
/// Ten equal cells, each a key number and a label in reverse video. It shows
/// whichever layer the held modifier selects, so holding Ctrl reveals what
/// Ctrl+F2 does before pressing it — the job a paper keyboard template used to
/// do. A cell can also be clicked. Drawn by hand rather than built from ten
/// buttons: it is one strip of text, and a text-mode rendition of it is the
/// same strip.
/// </summary>
public sealed class FunctionKeyBar : Control
{
    public static readonly StyledProperty<FunctionKeyLayer> LayerProperty =
        AvaloniaProperty.Register<FunctionKeyBar, FunctionKeyLayer>(nameof(Layer));

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<FunctionKeyBar, IBrush?>(nameof(Background));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<FunctionKeyBar, IBrush?>(nameof(Foreground));

    public static readonly StyledProperty<IBrush?> KeyBackgroundProperty =
        AvaloniaProperty.Register<FunctionKeyBar, IBrush?>(nameof(KeyBackground));

    public static readonly StyledProperty<IBrush?> KeyForegroundProperty =
        AvaloniaProperty.Register<FunctionKeyBar, IBrush?>(nameof(KeyForeground));

    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        Avalonia.Controls.Documents.TextElement.FontFamilyProperty.AddOwner<FunctionKeyBar>();

    static FunctionKeyBar()
    {
        AffectsRender<FunctionKeyBar>(LayerProperty, BackgroundProperty, ForegroundProperty,
            KeyBackgroundProperty, KeyForegroundProperty, FontFamilyProperty);
    }

    public FunctionKeyLayer Layer
    {
        get => GetValue(LayerProperty);
        set => SetValue(LayerProperty, value);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>The label's background: the reverse-video half of each cell.</summary>
    public IBrush? KeyBackground
    {
        get => GetValue(KeyBackgroundProperty);
        set => SetValue(KeyBackgroundProperty, value);
    }

    public IBrush? KeyForeground
    {
        get => GetValue(KeyForegroundProperty);
        set => SetValue(KeyForegroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    /// <summary>Raised when a bound cell is clicked.</summary>
    public event Action<FunctionKeyBinding>? KeyInvoked;

    private const double BarHeight = 20;
    private const double FontSize = 11.5;

    private int _hover = -1;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, BarHeight);

    /// <summary>The cell under a point, 0-based, or -1.</summary>
    private int CellAt(Point point)
    {
        if (Bounds.Width <= 0) return -1;
        var cell = (int)(point.X / (Bounds.Width / 10));
        return cell is >= 0 and < 10 ? cell : -1;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var cell = CellAt(e.GetPosition(this));
        if (cell == _hover) return;
        _hover = cell;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left) return;

        var cell = CellAt(e.GetPosition(this));
        if (cell < 0) return;

        // A click acts on the layer showing, so Shift-clicking a cell is the
        // same as pressing Shift with that key.
        if (FunctionKeyMap.Find(cell + 1, Layer) is { } binding) KeyInvoked?.Invoke(binding);
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Background != null) context.FillRectangle(Background, bounds);

        var cells = FunctionKeyMap.Layer(Layer);
        var width = bounds.Width / 10;
        var typeface = new Typeface(FontFamily);
        var foreground = Foreground ?? Brushes.Black;
        var keyForeground = KeyForeground ?? Brushes.White;

        for (var i = 0; i < 10; i++)
        {
            var x = i * width;
            var binding = cells[i];

            var number = Text((i + 1).ToString(CultureInfo.InvariantCulture), typeface, foreground);
            var numberWidth = Math.Max(number.Width, Text("10", typeface, foreground).Width) + 4;
            context.DrawText(number, new Point(x + numberWidth - number.Width - 2, (BarHeight - number.Height) / 2));

            // The label sits in reverse video; a free key shows an empty cell,
            // so the grid of ten never shifts as layers change.
            var label = new Rect(x + numberWidth, 2, Math.Max(0, width - numberWidth - 3), BarHeight - 4);
            if (binding != null && KeyBackground != null)
            {
                context.FillRectangle(KeyBackground, label);
                if (i == _hover)
                    context.FillRectangle(new SolidColorBrush(Colors.White, 0.18), label);
            }

            if (binding == null) continue;

            var text = Text(binding.Label, typeface, keyForeground);
            using (context.PushClip(label))
                context.DrawText(text, new Point(label.X + 3, label.Y + (label.Height - text.Height) / 2));
        }
    }

    private static FormattedText Text(string text, Typeface typeface, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, brush);
}
