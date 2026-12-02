using Avalonia.Interactivity;

namespace SharpWriter;

// View ▸ Formatting Marks (Phase 43): ¶, ·, →, ↵ and °, and hidden text shown, in every document's editor.
public partial class MainWindow
{
    private bool _showMarks;

    private void OnToggleMarks(object? sender, RoutedEventArgs e)
    {
        _showMarks = !_showMarks;
        foreach (var tab in Tabs) foreach (var pane in tab.Editors) pane.ShowMarks = _showMarks;
        UpdateMarksMenu();
        SetStatus(_showMarks ? "Formatting marks shown, and hidden text" : "Formatting marks hidden");
        Editor.Focus();
    }

    private void UpdateMarksMenu()
    {
        MenuMarks.Header = (_showMarks ? "✓ " : "  ") + "Formatting M_arks";
        BtnMarks.IsChecked = _showMarks;
    }
}
