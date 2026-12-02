using System;
using System.IO;
using Avalonia.Interactivity;
using SharpWriter.Model;

namespace SharpWriter;

// Templates: File ▸ New from Template (#Writer's and the user's own), File ▸
// Save as Template, and a template file opened, which starts a new document
// from it as double-clicking one does in Word. The templates themselves are
// Model/Templates.cs; the user's files, TemplateStore.
public partial class MainWindow
{
    private async void OnNewFromTemplate(object? sender, RoutedEventArgs e)
    {
        DocumentTemplate? select = null;
        while (true)
        {
            var choice = await TemplatesWindow.ShowAsync(this, Templates.BuiltIn, TemplateStore.Mine(), MakeFromTemplate, select);
            if (choice == null) break;
            if (!choice.Delete)
            {
                StartFromTemplate(choice.Template);
                return;
            }

            // A template of the user's own, deleted once they say so; then the gallery again.
            var answer = await MessageBox.ShowAsync(this, "Delete Template", $"Delete your template “{choice.Template.Name}”?",
                "Documents made from it are not affected.", ("Delete", MessageBoxResult.Ok, false), ("Cancel", MessageBoxResult.Cancel, true));
            if (answer == MessageBoxResult.Ok && choice.Template.Path != null)
            {
                try
                {
                    File.Delete(choice.Template.Path);
                    SetStatus($"Template “{choice.Template.Name}” deleted");
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    await MessageBox.ShowInfoAsync(this, "#Writer", $"“{choice.Template.Name}” could not be deleted.", exception.Message);
                }
            }
            else select = choice.Template;
        }
        Editor.Focus();
    }

    /// <summary>A template's document on the page and in the font new documents start with.</summary>
    private TextDocument MakeFromTemplate(DocumentTemplate template) => template.Make(DefaultPageSetup(), DefaultCharacterFormat());

    /// <summary>A new, untitled document from a template, in a tab of its own, its first [placeholder] selected to type over.</summary>
    private void StartFromTemplate(DocumentTemplate template)
    {
        TextDocument document;
        try { document = MakeFromTemplate(template); }
        catch (Exception exception) when (exception is IOException or FormatException or InvalidDataException or UnauthorizedAccessException)
        {
            _ = MessageBox.ShowInfoAsync(this, "#Writer", $"The template “{template.Name}” could not be read.", exception.Message);
            return;
        }
        StartFromTemplate(document, template.Name);
    }

    private void StartFromTemplate(TextDocument document, string name)
    {
        var tab = new DocumentTab();
        AddTab(tab, copyViewFrom: _tab);
        SwitchTo(tab);
        LoadDocument(document, null);
        if (Templates.FirstPlaceholder(Editor.Document) is { } placeholder)
        {
            Editor.SelectRange(placeholder.Start, placeholder.Length);
            SetStatus(WithColumnsHint($"New document from “{name}”: type over the [bracketed] text"));
        }
        else SetStatus(WithColumnsHint($"New document from “{name}”"));
        Editor.Focus();
    }

    private async void OnSaveAsTemplate(object? sender, RoutedEventArgs e)
    {
        var name = await NameWindow.ShowAsync(this, "Save as Template", "Template name:",
            Editor.Document.Properties.Title is { Length: > 0 } title ? title : Path.GetFileNameWithoutExtension(DocumentName),
            "It goes among your templates, which File ▸ New from Template offers. A template of the same name is replaced.");
        if (name == null) { Editor.Focus(); return; }
        try
        {
            var path = TemplateStore.Save(Editor.Document, name);
            SetStatus($"Saved as the template “{Path.GetFileNameWithoutExtension(path)}”: File ▸ New from Template offers it");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await MessageBox.ShowInfoAsync(this, "#Writer", "The template could not be saved.", exception.Message);
        }
        Editor.Focus();
    }
}
