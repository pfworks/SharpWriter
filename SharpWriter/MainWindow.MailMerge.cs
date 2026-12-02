using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SharpWriter.Model;

namespace SharpWriter;

// Tools ▸ Mail Merge (MailMergeWindow): the document's recipient list, its
// fields, and the merge, to a new document or to PDF files. The merging is
// Model/MailMerge.cs's.
public partial class MainWindow
{
    private async void OnMailMerge(object? sender, RoutedEventArgs e)
    {
        var record = 0;
        while (true)
        {
            var (data, problem) = ReadRecipients(Editor.Document.MailMerge);
            var action = await MailMergeWindow.ShowAsync(this, Editor.Document, data, problem, record, InsertMergeField);
            if (action == null) break;
            record = action.Record;

            switch (action.Kind)
            {
                case MergeAction.Kinds.ChooseList:
                    await ChooseRecipientsAsync();
                    record = 0;
                    continue;
                case MergeAction.Kinds.Detach:
                    Editor.Document.MailMerge = null;
                    MarkChanged("No longer a mail merge: the «fields» are ordinary text now");
                    continue;
                case MergeAction.Kinds.ToDocument when data != null:
                    MergeToDocument(data);
                    return;
                case MergeAction.Kinds.ToPdfs when data != null:
                    await MergeToPdfsAsync(data, action.NameBy);
                    return;
            }
        }
        Editor.Focus();
    }

    /// <summary>The list the settings name, read; or why it cannot be.</summary>
    private static (MergeData? Data, string? Problem) ReadRecipients(MailMergeSettings? settings)
    {
        if (settings is not { DataSource.Length: > 0 } s) return (null, null);
        if (!File.Exists(s.DataSource)) return (null, $"“{Path.GetFileName(s.DataSource)}” is not where it was: choose the list again.");
        try { return (MailMerge.ReadCsv(File.ReadAllText(s.DataSource)), null); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, $"“{Path.GetFileName(s.DataSource)}” cannot be read: {exception.Message}");
        }
    }

    /// <summary>A field, as the text «Name», at the caret.</summary>
    private void InsertMergeField(string name)
    {
        Editor.InsertText(MailMerge.FieldText(name));
        Editor.Focus();
    }

    private void MarkChanged(string status)
    {
        _modified = true;
        UpdateTitle();
        SetStatus(status);
    }

    /// <summary>A CSV chosen as the document's recipient list: its columns become the fields.</summary>
    private async Task ChooseRecipientsAsync()
    {
        var files = await OpenFilesAsync(new FilePickerOpenOptions
        {
            Title = "Choose the Recipient List",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Lists (CSV)") { Patterns = new[] { "*.csv", "*.txt", "*.tsv" } },
                new FilePickerFileType("All Files") { Patterns = new[] { "*.*" } },
            },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        AttachRecipients(path);
    }

    /// <summary>Makes the document a mail merge for a list: its file and columns kept with the document.</summary>
    private void AttachRecipients(string path)
    {
        MergeData data;
        try { data = MailMerge.ReadCsv(File.ReadAllText(path)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _ = MessageBox.ShowInfoAsync(this, "#Writer", $"“{Path.GetFileName(path)}” could not be read.", exception.Message);
            return;
        }
        if (data.Fields.Count == 0)
        {
            _ = MessageBox.ShowInfoAsync(this, "#Writer", $"“{Path.GetFileName(path)}” has no columns.",
                "A recipient list's first row names its columns: FirstName, Town and so on.");
            return;
        }
        Editor.Document.MailMerge = new MailMergeSettings { DataSource = path, Fields = data.Fields };
        MarkChanged($"Mail merge with {Path.GetFileName(path)}: {MailMergeWindow.Summary(data)}");
    }

    /// <summary>Every recipient's copy in a new, untitled document.</summary>
    private void MergeToDocument(MergeData data)
    {
        var merged = MailMerge.MergeAll(Editor.Document, Editor.Document.MailMerge!, data);
        var tab = new DocumentTab();
        AddTab(tab, copyViewFrom: _tab);
        SwitchTo(tab);
        LoadDocument(merged, null);
        SetStatus($"Merged: {data.Rows.Count} {(data.Rows.Count == 1 ? "copy" : "copies")} in a new document, each on a page of its own");
    }

    /// <summary>
    /// A PDF for each recipient, in the folder of the file name chosen: that
    /// name and their number, or that name and their value of a field.
    /// </summary>
    private async Task MergeToPdfsAsync(MergeData data, string? nameBy)
    {
        var file = await SaveFileAsync(new FilePickerSaveOptions
        {
            Title = "Merge to PDF Files: the folder, and the start of each file's name",
            SuggestedFileName = Path.GetFileNameWithoutExtension(DocumentName) + ".pdf",
            DefaultExtension = "pdf",
            FileTypeChoices = new[] { new FilePickerFileType("PDF") { Patterns = new[] { "*.pdf" } } },
        });
        if (file?.TryGetLocalPath() is not { } chosen) return;

        var folder = Path.GetDirectoryName(chosen)!;
        var stem = Path.GetFileNameWithoutExtension(chosen);
        var settings = Editor.Document.MailMerge!;
        var written = 0;
        try
        {
            foreach (var path in MergeFileNames(data, folder, stem, nameBy))
            {
                var row = written;
                var copy = MailMerge.Fill(Editor.Document, settings, data.Record(row));
                ExportHelper.ExportToPdf(copy, path, Path.GetFileName(path));
                written++;
            }
            SetStatus($"Merged: {written} PDF {(written == 1 ? "file" : "files")} in {folder}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer", $"Merging stopped after {written} of {data.Rows.Count}.", exception.Message);
        }
        Editor.Focus();
    }

    /// <summary>Each recipient's file: "Letter 1.pdf", or "Letter - Ada.pdf" by a field, kept apart when two would share a name.</summary>
    internal static IEnumerable<string> MergeFileNames(MergeData data, string folder, string stem, string? nameBy)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var invalid = Path.GetInvalidFileNameChars();
        for (var row = 0; row < data.Rows.Count; row++)
        {
            var value = nameBy == null ? "" : data.Record(row).GetValueOrDefault(nameBy, "").Trim();
            value = new string(value.Select(c => invalid.Contains(c) ? '-' : c).ToArray());
            var name = value.Length > 0 ? $"{stem} - {value}" : $"{stem} {row + 1}";
            var unique = name;
            for (var n = 2; !used.Add(unique); n++) unique = $"{name} ({n})";
            yield return Path.Combine(folder, unique + ".pdf");
        }
    }
}
