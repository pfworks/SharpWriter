using System;
using System.Linq;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Version history (Phase 38): every save as .swdoc keeps a version in the file
// (the user's choice: every save; .swdoc only). File ▸ Version History views,
// compares, restores and deletes them.
public partial class MainWindow
{
    /// <summary>The comment the next save records its version with: File ▸ Version History's Save Now.</summary>
    private string _versionComment = "";

    /// <summary>Before a save as .swdoc: the document as it is now becomes its newest version, unless nothing changed.</summary>
    private void RecordVersion()
    {
        if (Editor.Document.ReadOnlyReason != null) return;
        DocumentHistory.Record(Editor.Document, AuthorName, _versionComment, DateTime.Now);
        _versionComment = "";
    }

    /// <summary>An edit refused because the document is a saved version, being looked at: say so.</summary>
    private void OnEditRefused(TextDocument document)
    {
        if (document != Editor.Document) return;
        SetStatus($"Read only: {document.ReadOnlyReason}. To edit it, restore it from File ▸ Version History in its own document.");
    }

    private async void OnVersionHistory(object? sender, RoutedEventArgs e)
    {
        var document = Editor.Document;
        if (document.ReadOnlyReason != null)
        {
            SetStatus($"This is {document.ReadOnlyReason}: its own document's File ▸ Version History has the others");
            return;
        }
        var name = DocumentName;
        var choice = await VersionsWindow.ShowAsync(this, document.History, name, DocumentFile.IsNativePath(_currentFilePath));
        if (choice == null) { Editor.Focus(); return; }

        var version = document.History.FirstOrDefault(v => choice.Numbers.Count > 0 && v.Number == choice.Numbers[0]);
        switch (choice.Action)
        {
            case VersionAction.View when version != null:
                OpenReadOnly(DocumentHistory.Open(document, version, name), $"{name} (version {version.Number})");
                SetStatus($"{version.Describe()}: read only. Copy from it, or restore it from File ▸ Version History");
                break;

            case VersionAction.Compare when version != null:
            {
                var older = DocumentHistory.Open(document, version, name);
                var compared = DocumentHistory.Compare(older, document, $"Since version {version.Number}", DateTime.Now,
                                                       $"what changed from version {version.Number} of {name} to now");
                OpenReadOnly(compared, $"{name} (since version {version.Number})");
                SetStatus($"Changes since {version.Describe()}: taken out struck through, put in underlined. Read only");
                break;
            }

            case VersionAction.Restore when version != null:
            {
                var old = DocumentHistory.Open(document, version, name);
                Editor.RestyleDocument(old.Paragraphs.ToList(), new DocumentState(old.Styles, old.Adventure, old.Comments, old.FinalSection));
                SyncToolbarToCaret();
                SetStatus($"Restored version {version.Number}. Undo takes it back; the next save keeps it as a new version, the others as they were");
                break;
            }

            case VersionAction.Delete:
                DocumentHistory.Delete(document, choice.Numbers);
                _modified = true;
                UpdateTitle();
                SetStatus($"Deleted version{(choice.Numbers.Count == 1 ? "" : "s")} {string.Join(", ", choice.Numbers.OrderBy(n => n))} from the history: " +
                          "gone from the file when it is next saved, kept if it is closed without saving");
                break;

            case VersionAction.SaveNow:
                _versionComment = choice.Comment.Trim();
                if (await SaveAsync() && DocumentFile.IsNativePath(_currentFilePath))
                    SetStatus($"Saved {DocumentName} as version {Editor.Document.History.LastOrDefault()?.Number}" +
                              (choice.Comment.Trim().Length > 0 ? $": {choice.Comment.Trim()}" : ""));
                _versionComment = "";
                break;
        }
        Editor.Focus();
    }

    /// <summary>A saved version, or a comparison, in a tab of its own: read only, named for what it is, never saved over anything.</summary>
    private void OpenReadOnly(TextDocument document, string displayName)
    {
        var tab = new DocumentTab { DisplayName = displayName };
        AddTab(tab, copyViewFrom: _tab);
        SwitchTo(tab);
        LoadDocument(document, null);
        UpdateTitle();
    }
}
