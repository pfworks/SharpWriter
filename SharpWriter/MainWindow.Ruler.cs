using System;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// The ruler (View ▸ Ruler) and Format ▸ Paragraph ▸ Tabs (Phase 40).
public partial class MainWindow
{
    /// <summary>Whether the ruler is wanted; it is never shown on the text screen.</summary>
    private bool _rulerWanted = true;

    private void SetUpRuler()
    {
        RulerBar.EditorOf = () => _tab?.Editor;
        RulerBar.Changed += (change, said) =>
        {
            Editor.ApplyParagraphFormat(change);
            SetStatus(said);
            Editor.Focus();
        };
        RulerBar.TabsRequested += () => OnTabsDialog(this, new RoutedEventArgs());
        UpdateRulerVisibility();
    }

    private void UpdateRulerVisibility()
    {
        RulerBorder.IsVisible = _rulerWanted && !InTextScreen;
        MenuRuler.Header = (_rulerWanted ? "✓ " : "  ") + "R_uler";
    }

    private void OnToggleRuler(object? sender, RoutedEventArgs e)
    {
        _rulerWanted = !_rulerWanted;
        UpdateRulerVisibility();
        if (InTextScreen) SetStatus(_rulerWanted ? "Shown when you leave text mode" : "Hidden when you leave text mode");
    }

    /// <summary>The ruler follows the caret, the layout and the scroll: redrawn whenever any moves.</summary>
    private void RedrawRuler()
    {
        if (RulerBorder.IsVisible) RulerBar.InvalidateVisual();
    }

    private async void OnTabsDialog(object? sender, RoutedEventArgs e)
    {
        var stops = await TabsWindow.ShowAsync(this, Editor.CurrentParagraphFormat.Tabs);
        if (stops == null) return;
        var final = stops.Count == 0 ? null : stops;
        Editor.ApplyParagraphFormat(f => f with { Tabs = final });
        SetStatus(final == null
            ? "Tab stops cleared: tabs go to the default stops, every half inch"
            : "Tab stops: " + string.Join("; ", System.Linq.Enumerable.Select(final, TabsWindow.Describe)));
        RedrawRuler();
        Editor.Focus();
    }
}
