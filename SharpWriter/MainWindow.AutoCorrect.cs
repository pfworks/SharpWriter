using Avalonia.Interactivity;

namespace SharpWriter;

// Tools ▸ AutoCorrect (all of it on or off) and AutoCorrect Options (each
// kind, and the list). The setting is the preferences', and every document's
// editor follows it.
public partial class MainWindow
{
    /// <summary>Every document corrects, or not, as the preferences say; the menu's tick says which.</summary>
    private void ApplyAutoCorrect()
    {
        foreach (var tab in _tabs) foreach (var pane in tab.Editors) pane.AutoCorrectOptions = _prefs.AutoCorrect;
        MenuAutoCorrect.Header = (_prefs.AutoCorrect.Enabled ? "✓ " : "  ") + "_AutoCorrect";
    }

    private void OnToggleAutoCorrect(object? sender, RoutedEventArgs e)
    {
        _prefs.AutoCorrect = _prefs.AutoCorrect with { Enabled = !_prefs.AutoCorrect.Enabled };
        ApplyAutoCorrect();
        SetStatus(_prefs.AutoCorrect.Enabled ? "AutoCorrect is on" : "AutoCorrect is off");
        Editor.Focus();
    }

    private async void OnAutoCorrectOptions(object? sender, RoutedEventArgs e)
    {
        var chosen = await AutoCorrectWindow.ShowAsync(this, _prefs.AutoCorrect);
        if (chosen != null)
        {
            _prefs.AutoCorrect = chosen;
            ApplyAutoCorrect();
            SetStatus(chosen.Enabled ? "AutoCorrect options saved" : "AutoCorrect is off");
        }
        Editor.Focus();
    }
}
