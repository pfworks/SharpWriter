using Avalonia.Input;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// The format painter's brush on the toolbar, Format ▸ Format Painter, and
// Copy and Paste Formatting (Ctrl+Shift+C, Ctrl+Shift+V). The painting
// itself is the editor's (DocumentEditor.Painter.cs).
public partial class MainWindow
{
    /// <summary>What Copy Formatting picked up: the window's, so it pastes into any of its documents.</summary>
    private PaintedFormat? _copiedFormat;

    /// <summary>The click count of the last press on the brush: a double-click keeps the painter armed.</summary>
    private int _brushClicks;

    private void SetUpFormatPainter()
    {
        // The button's Click does not say how many clicks made it; the press does, on its way in.
        BtnFormatPainter.AddHandler(PointerPressedEvent, (_, e) => _brushClicks = e.ClickCount, RoutingStrategies.Tunnel);
    }

    private void UpdateFormatPainter()
    {
        BtnFormatPainter.IsChecked = Editor.FormatPainterArmed;
        MenuFormatPainter.Header = (Editor.FormatPainterArmed ? "✓ " : "  ") + "Format _Painter";
    }

    /// <summary>The brush: a click arms it for one go (or puts it down), a double-click keeps it armed.</summary>
    private void OnFormatPainterButton(object? sender, RoutedEventArgs e)
    {
        var clicks = _brushClicks;
        _brushClicks = 0;
        if (clicks >= 2) ArmPainter(sticky: true);
        else if (Editor.FormatPainterArmed) Editor.DisarmFormatPainter();
        else ArmPainter(sticky: false);
        UpdateFormatPainter();
        Editor.Focus();
    }

    /// <summary>Format ▸ Format Painter: arms it for one go, or puts it down.</summary>
    private void OnFormatPainter(object? sender, RoutedEventArgs e)
    {
        if (Editor.FormatPainterArmed) Editor.DisarmFormatPainter();
        else ArmPainter(sticky: false);
        UpdateFormatPainter();
        Editor.Focus();
    }

    private void ArmPainter(bool sticky)
    {
        Editor.ArmFormatPainter(sticky);
        SetStatus(sticky
            ? "Format Painter: select text to paint it, as often as you like; Esc stops"
            : "Format Painter: select text, or click a word, to paint it; Esc cancels");
    }

    private void OnCopyFormatting(object? sender, RoutedEventArgs e)
    {
        _copiedFormat = Editor.CopyFormat();
        SetStatus(_copiedFormat.Paragraph == null ? "Formatting copied" : "Formatting copied, with the paragraph's");
    }

    private void OnPasteFormatting(object? sender, RoutedEventArgs e)
    {
        if (_copiedFormat == null)
        {
            SetStatus("Nothing to paste: copy formatting first (Ctrl+Shift+C)");
            return;
        }
        Editor.PasteFormat(_copiedFormat);
        SyncToolbarToCaret();
    }
}
