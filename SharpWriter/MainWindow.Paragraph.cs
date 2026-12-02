using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Format ▸ Paragraph ▸ Paragraph and Borders and Shading (Phase 41).
public partial class MainWindow
{
    private async void OnParagraphDialog(object? sender, RoutedEventArgs e)
    {
        var shown = Editor.CurrentParagraphFormat;
        var chosen = await ParagraphWindow.ShowAsync(this, shown, Editor.CurrentFormat, Editor);
        if (chosen == null || chosen == shown) return;

        Editor.ApplyParagraphFormat(f => ParagraphLook.Apply(f, shown, chosen));
        SyncToolbarToCaret();
        SetStatus("Paragraph formatting changed");
        Editor.Focus();
    }

    private async void OnBordersDialog(object? sender, RoutedEventArgs e)
    {
        var shown = Editor.CurrentParagraphFormat.Box;
        var box = await BordersWindow.ShowAsync(this, shown, Editor, PickerFor);
        if (box == null) return;

        // Rules or shading; else none, which takes the box away.
        var kept = box.HasBorder || box.Fill.Length > 0 ? box : null;
        Editor.ApplyParagraphFormat(f => f with { Box = kept });
        SetStatus(kept == null ? "Borders and shading removed" : "Borders and shading set");
        Editor.Focus();
    }
}
