using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Format ▸ Multilevel List and Format ▸ List Numbering (Phase 46).
public partial class MainWindow
{
    /// <summary>Format ▸ Multilevel List: a scheme from the gallery, or one defined anew, for the selection or the caret's list.</summary>
    private async void OnMultilevelList(object? sender, RoutedEventArgs e)
    {
        var current = Editor.CurrentListDefinition;
        var chosen = await ListGalleryWindow.ShowAsync(this, current, Editor.Document.Styles.Lists, DefineList,
                                                       name => Editor.DeleteListStyle(name) ? Editor.ListStyles : null);
        if (chosen == null) return;
        Editor.ApplyListDefinition(chosen);
        var name = chosen.Name ?? ListLibrary.Gallery.FirstOrDefault(g => g.Definition.Equivalent(chosen)).Name ?? "your own";
        SetStatus(current != null ? $"The list is now {name}" : $"List {name}: Tab and Shift+Tab move an item a level in or out");
        Editor.Focus();
    }

    /// <summary>Define New Multilevel List, from a scheme; the Symbol dialog for a bullet.</summary>
    private Task<ListDefinition?> DefineList(ListDefinition from) =>
        ListDefineWindow.ShowAsync(OwnedWindows.OfType<ListGalleryWindow>().LastOrDefault() as Avalonia.Controls.Window ?? this, from, PickBullet);

    /// <summary>A symbol for a bullet, from the Symbol dialog: the last one chosen there.</summary>
    private async Task<(string Symbol, string? Font)?> PickBullet()
    {
        (string, string?)? picked = null;
        var owner = OwnedWindows.OfType<ListGalleryWindow>().LastOrDefault()?.OwnedWindows.OfType<ListDefineWindow>().LastOrDefault() as Avalonia.Controls.Window ?? this;
        await SymbolWindow.ShowAsync(owner, Editor.CurrentFormat.FontFamily, FontFamilies, _prefs.RecentSymbols, (symbol, font) =>
        {
            picked = (symbol, font);
            (owner.OwnedWindows.OfType<SymbolWindow>().LastOrDefault())?.Close();
        });
        return picked;
    }

    /// <summary>Insert ▸ Drop Capital (Phase 48): the caret's paragraph's first letter dropped, in the margin, or not.</summary>
    private async void OnDropCap(object? sender, RoutedEventArgs e)
    {
        var paragraph = Editor.Document.Paragraphs[Editor.CaretParagraph];
        var font = paragraph.Runs.FirstOrDefault(r => !r.IsObject)?.Format.FontFamily ?? Editor.CurrentFormat.FontFamily;
        var choice = await DropCapWindow.ShowAsync(this, Editor.CurrentDropCap, font, FontFamilies);
        if (choice == null) return;
        SetStatus(!Editor.SetDropCap(choice.Cap) ? "A drop cap needs a paragraph that starts with a letter"
            : choice.Cap == null ? "Drop cap taken off"
            : choice.Cap.Kind == DropCapKind.InMargin ? $"Drop cap in the margin, {choice.Cap.Lines} lines tall"
            : $"Drop cap, {choice.Cap.Lines} lines dropped");
        Editor.Focus();
    }

    /// <summary>Insert ▸ Watermark (Phase 53): words or a picture behind every page, or none.</summary>
    private async void OnWatermark(object? sender, RoutedEventArgs e)
    {
        var choice = await WatermarkWindow.ShowAsync(this, Editor.CurrentWatermark, FontFamilies, () => PickPictureAsync("Insert Picture Watermark"));
        if (choice == null) return;
        Editor.SetWatermark(choice.Watermark);
        if (choice.Watermark != null && Editor.ViewMode != EditorViewMode.Page) SetViewMode(EditorViewMode.Page, announce: false);
        SetStatus(choice.Watermark is not { } mark ? "Watermark taken off"
            : mark.Kind == WatermarkKind.Picture ? "Picture watermark on every page"
            : $"Watermark “{mark.Text}” on every page");
        Editor.Focus();
    }

    /// <summary>File ▸ Page Borders (Phase 53): a border round the pages, or none.</summary>
    private async void OnPageBorders(object? sender, RoutedEventArgs e)
    {
        var choice = await PageBordersWindow.ShowAsync(this, Editor.CurrentPageBorder, Editor.Sections.Count > 1);
        if (choice == null) return;
        Editor.SetPageBorder(choice.Border, choice.WholeDocument);
        if (choice.Border != null && Editor.ViewMode != EditorViewMode.Page) SetViewMode(EditorViewMode.Page, announce: false);
        SetStatus(choice.Border == null ? "Page border taken off" : choice.WholeDocument ? "Page border on every page" : "Page border on this section");
        Editor.Focus();
    }

    /// <summary>Insert ▸ Date and Time (Phase 52): a date in one of Word's formats, as text or as a field.</summary>
    private async void OnInsertDateTime(object? sender, RoutedEventArgs e)
    {
        var choice = await DateTimeWindow.ShowAsync(this, Editor.DateShown);
        if (choice is not { } chosen) return;
        Editor.InsertDate(chosen.Field, chosen.AsField);
        SetStatus(chosen.AsField ? $"Date field: {Editor.DateShown(chosen.Field)}, kept up to date" : $"Inserted {Editor.DateShown(chosen.Field)}");
        Editor.Focus();
    }

    /// <summary>Table ▸ Sort (Phase 49): the table's rows, or the selected paragraphs.</summary>
    private async void OnSort(object? sender, RoutedEventArgs e)
    {
        if (Editor.SortProblem() is { } problem) { SetStatus(problem); return; }
        var table = Editor.CurrentTable;
        IReadOnlyList<string> headers = Array.Empty<string>();
        int fields;
        if (table != null)
        {
            fields = table.ColumnCount;
            headers = Enumerable.Range(0, table.ColumnCount)
                .Select(c => string.Join(" ", table.Cell(0, c).Select(i => Editor.Document.Paragraphs[i].Text)).Trim()).ToList();
        }
        else
        {
            var (start, length) = Editor.Selection;
            var first = Editor.Document.Locate(start).Index;
            var last = Editor.Document.Locate(Math.Max(start, start + length - 1)).Index;
            fields = Enumerable.Range(first, last - first + 1).Max(i => Editor.Document.Paragraphs[i].Text.Split('\t').Length);
        }
        var options = await SortWindow.ShowAsync(this, table != null, fields, headers, table?.Format.HeaderRows > 0);
        if (options == null) return;
        SetStatus(Editor.Sort(options) ? (table != null ? "Table rows sorted" : "Paragraphs sorted") : Editor.SortProblem() ?? "Not sorted");
        Editor.Focus();
    }

    private void OnRestartNumbering(object? sender, RoutedEventArgs e)
    {
        SetStatus(Editor.SetListNumber() ? $"Numbering restarted at {Editor.CurrentListMarker}" : "Restart Numbering is for a numbered list item: put the caret in one");
        Editor.Focus();
    }

    private void OnContinueNumbering(object? sender, RoutedEventArgs e)
    {
        SetStatus(Editor.CurrentListMarker == null ? "Continue Numbering is for a numbered list item: put the caret in one"
            : Editor.ContinueListNumbering() ? $"Numbering continued: this item is {Editor.CurrentListMarker}"
            : "There is no numbered list before this one to continue");
        Editor.Focus();
    }

    /// <summary>Set Numbering Value: the caret's item's number, the list counting on from it.</summary>
    private async void OnSetNumberingValue(object? sender, RoutedEventArgs e)
    {
        if (Editor.CurrentListMarker is not { } shown)
        {
            SetStatus("Set Numbering Value is for a numbered list item: put the caret in one");
            return;
        }
        var typed = await NameWindow.ShowAsync(this, "Set Numbering Value", "Set value to:", new string(shown.Where(char.IsDigit).ToArray()) is { Length: > 0 } digits ? digits : "1",
                                               "This item takes the number, and the list counts on from it. Letters and roman numerals count as numbers: 3 is c or iii.");
        if (string.IsNullOrWhiteSpace(typed)) return;
        if (!int.TryParse(typed.Trim(), out var value) || value < 0)
        {
            SetStatus($"\"{typed.Trim()}\" is not a number");
            return;
        }
        Editor.SetListNumber(value);
        SetStatus($"Numbering set: this item is {Editor.CurrentListMarker}");
        Editor.Focus();
    }
}
