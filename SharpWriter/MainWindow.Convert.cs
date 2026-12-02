using System;
using System.Linq;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Table ▸ Convert and Table ▸ AutoFit (Phase 61).
public partial class MainWindow
{
    private async void OnConvertTextToTable(object? sender, RoutedEventArgs e)
    {
        if (Editor.ParagraphsToConvert() is not { } paragraphs)
        {
            SetStatus("The selection is in a table: Table to Text makes it text again");
            return;
        }
        var choice = await ConvertTableWindow.ShowToTableAsync(this, paragraphs);
        if (choice == null) { Editor.Focus(); return; }
        Editor.ConvertTextToTable(choice.Separator, choice.Other, choice.Columns, choice.Fit);
        var table = Editor.CurrentTable;
        UpdateTableMenu();
        SetStatus(table == null ? "Converted" : $"Converted to a table of {table.RowCount} row{(table.RowCount == 1 ? "" : "s")} and {table.ColumnCount} column{(table.ColumnCount == 1 ? "" : "s")}");
        Editor.Focus();
    }

    private async void OnConvertTableToText(object? sender, RoutedEventArgs e)
    {
        if (Editor.CurrentTable == null) { SetStatus("The caret is not in a table"); return; }
        var choice = await ConvertTableWindow.ShowToTextAsync(this);
        if (choice == null) { Editor.Focus(); return; }
        Editor.ConvertTableToText(choice.Separator, choice.Other);
        UpdateTableMenu();
        SetStatus("The table is text again");
        Editor.Focus();
    }

    /// <summary>Table ▸ Table Styles (Phase 61.2): a style from Word's gallery for the caret's table, and which of its parts show.</summary>
    private async void OnTableStyles(object? sender, RoutedEventArgs e)
    {
        if (Editor.CurrentTable is not { } table) { SetStatus("The caret is not in a table"); return; }
        var choice = await TableStylesWindow.ShowAsync(this, table.Format.StyleName, table.Format.ShownLook, Editor.Document.TableStyles);
        if (choice == null) { Editor.Focus(); return; }
        Editor.UpdateTableFormat(f => f with { StyleName = choice.StyleName, Look = choice.Look == TableLook.Default ? null : choice.Look });
        UpdateTableMenu();
        SetStatus(choice.StyleName == null ? "Table style cleared: the table's own borders again" : $"Table style: {choice.StyleName}");
        Editor.Focus();
    }

    /// <summary>Table ▸ Formula (Phase 61.3): Word's = field at the caret, its result worked out now.</summary>
    private async void OnFormula(object? sender, RoutedEventArgs e)
    {
        var choice = await FormulaWindow.ShowAsync(this, Editor.FormulaGrid());
        if (choice == null) { Editor.Focus(); return; }
        Editor.InsertFormula(choice.Formula, choice.Picture);
        var shown = Editor.Document.Paragraphs[Editor.CaretParagraph].Runs.Select(r => r.DateField).LastOrDefault(f => f?.Kind == DateFieldKind.Formula)?.Result;
        SetStatus($"Formula {choice.Formula}: {shown}. Table ▸ Update Formulas works it out again when the table changes");
        Editor.Focus();
    }

    /// <summary>Table ▸ Update Formulas: every formula worked out again, as Word's F9.</summary>
    private void OnUpdateFormulas(object? sender, RoutedEventArgs e)
    {
        SetStatus(Editor.UpdateFormulas() ? "Formulas updated" : "The formulas are up to date");
        Editor.Focus();
    }

    private void OnAutoFitContents(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.AutoFitTable(TableFit.Contents), "AutoFit to contents: the columns as wide as their text, refitted as it changes");

    private void OnAutoFitWindow(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.AutoFitTable(TableFit.Window), "AutoFit to window: the table the text's full width");

    private void OnFixedColumnWidth(object? sender, RoutedEventArgs e) =>
        OnTable(() => Editor.AutoFitTable(TableFit.Fixed), "Fixed column width: the columns stay as they are");
}
