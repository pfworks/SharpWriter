using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SharpWriter;

/// <summary>The formats a document can be saved as, decided by the file's extension.</summary>
public enum DocumentKind
{
    Native,
    Text,
    Rtf,
    Docx,
    Latex,
    Markdown,
    Odt,
    Html,
}

// Reading files of every kind SharpWriter understands, and writing a document
// back in the format its file is in.
public partial class MainWindow
{

    /// <summary>
    /// A document from a file's bytes. A .swdoc is the native format; anything
    /// that is RTF or a Word document inside is read as that whatever its name;
    /// everything else is text. Throws on a file that claims a format and is
    /// not valid in it, and on the binary formats that would otherwise open as
    /// a screenful of nonsense.
    /// </summary>
    private Model.TextDocument ReadDocument(byte[] data, string name)
    {
        if (Model.DocumentFile.IsNativePath(name) || Path.GetExtension(name).Equals(Model.Templates.Extension, StringComparison.OrdinalIgnoreCase))
            return Model.DocumentFile.Deserialize(DecodeText(data), DefaultPageSetup());

        if (Import.RtfImporter.LooksLikeRtf(data))
            return Import.RtfImporter.Read(data, DefaultPageSetup());

        // A web page #Writer saved (Phase 57): the document it keeps in it, whole.
        if (KindForPath(name) == DocumentKind.Html && Model.HtmlWriter.Embedded(DecodeText(data)) is { } kept)
            return Model.DocumentFile.Deserialize(kept, DefaultPageSetup());

        // OpenDocument Text (Phase 56): a zip too, so before Word's.
        if (Import.OdtImporter.LooksLikeOdt(data))
            return Import.OdtImporter.Read(data, DefaultPageSetup());

        if (Import.DocxImporter.LooksLikeDocx(data))
            return Import.DocxImporter.Read(data, DefaultPageSetup());

        // Markdown, by its name; its pictures are looked for beside it.
        if (KindForPath(name) == DocumentKind.Markdown)
            return Import.MarkdownImporter.Read(DecodeText(data), Path.IsPathRooted(name) ? Path.GetDirectoryName(name) : null,
                                               DefaultPageSetup(), DefaultCharacterFormat());

        // LaTeX, by its name; its pictures are looked for beside it.
        if (KindForPath(name) == DocumentKind.Latex)
            return Import.LatexImporter.Read(DecodeText(data), Path.IsPathRooted(name) ? Path.GetDirectoryName(name) : null);

        // The compound-file signature: Word 97-2003 documents, and any Office
        // document saved with a password.
        if (data.Length >= 8 && data[0] == 0xD0 && data[1] == 0xCF && data[2] == 0x11 && data[3] == 0xE0)
            throw new FormatException(
                "This is a Word 97-2003 document, or one protected by a password. " +
                "Open it in Word and save it as a .docx or .rtf without a password, then open that here.");

        return TextDocumentFrom(DecodeText(data));
    }

    /// <summary>Plain text as a document, on the page new documents start with.</summary>
    private Model.TextDocument TextDocumentFrom(string text)
    {
        var document = Model.TextDocument.FromText(text, DefaultCharacterFormat());
        document.PageSetup = DefaultPageSetup();
        return document;
    }

    /// <summary>Text in whatever Unicode encoding its byte-order mark says, UTF-8 otherwise.</summary>
    private static string DecodeText(byte[] data)
    {
        using var reader = new StreamReader(new MemoryStream(data), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>The kind a path will be saved as, from its extension.</summary>
    private static DocumentKind KindForPath(string path) =>
        Model.DocumentFile.IsNativePath(path) ? DocumentKind.Native :
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".rtf" => DocumentKind.Rtf,
            ".docx" => DocumentKind.Docx,
            ".odt" => DocumentKind.Odt,
            ".html" or ".htm" => DocumentKind.Html,
            ".tex" or ".ltx" => DocumentKind.Latex,
            ".md" or ".markdown" or ".mdown" or ".mkd" => DocumentKind.Markdown,
            _ => DocumentKind.Text,
        };

    /// <summary>
    /// Before Save writes over a file in a format that cannot hold all of the
    /// document, asks once per document whether to keep that format. True:
    /// write it. False: the user cancelled. Null: they chose the native
    /// format, which is Save As's job.
    /// </summary>
    private async Task<bool?> ConfirmFormatAsync(string path)
    {
        var kind = KindForPath(path);
        if (kind is not (DocumentKind.Rtf or DocumentKind.Docx or DocumentKind.Latex or DocumentKind.Markdown or DocumentKind.Odt or DocumentKind.Html) || _formatConfirmed) return true;

        var label = kind switch { DocumentKind.Rtf => "RTF", DocumentKind.Docx => "DOCX", DocumentKind.Markdown => "Markdown", DocumentKind.Odt => "OpenDocument", DocumentKind.Html => "web page", _ => "LaTeX" };
        var answer = await MessageBox.ShowKeepFormatAsync(this, Path.GetFileName(path), label);
        switch (answer)
        {
            case MessageBoxResult.KeepFormat:
                _formatConfirmed = true;
                return true;
            case MessageBoxResult.NativeFormat:
                return null;
            default:
                return false;
        }
    }

    /// <summary>File ▸ Properties: title, author and the rest. Not an edit to undo, as in Word, but a change to save.</summary>
    private async void OnProperties(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var current = Editor.Document.Properties;
        var chosen = await PropertiesWindow.ShowAsync(this, current, DocumentName);
        if (chosen != null && chosen != current)
        {
            Editor.Document.Properties = chosen;
            _modified = true;
            UpdateTitle();
            SetStatus("Properties changed: they are kept when the document is saved");
        }
        Editor.Focus();
    }

    /// <summary>A document as Markdown at a path, its pictures in a folder beside it named for it ("Notes-images").</summary>
    internal static void WriteMarkdown(Model.TextDocument document, string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        var output = Model.MarkdownWriter.Write(document, Path.GetFileNameWithoutExtension(path) + "-images");
        foreach (var (relative, bytes) in output.Pictures)
        {
            var file = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
        File.WriteAllText(path, output.Text, new UTF8Encoding(false));
    }

    /// <summary>Writes the document to a local path, in the format its extension names.</summary>
    private Task WriteDocumentAsync(string path)
    {
        // A save says when, and by whom; and names an author if the document has none, as Word does.
        Editor.Document.Properties = Editor.Document.Properties.Saved(AuthorName, DateTime.Now);

        // The exporters run on this thread: the document must not change while it is written.
        switch (KindForPath(path))
        {
            case DocumentKind.Native:
                RecordVersion();
                return File.WriteAllTextAsync(path, Model.DocumentFile.Serialize(Editor.Document));
            case DocumentKind.Rtf:
                ExportHelper.ExportToRtf(Editor.Document, path, Path.GetFileName(path), Editor.HeadingPageNumbers, Editor.IndexPageNumbers);
                return Task.CompletedTask;
            case DocumentKind.Docx:
                ExportHelper.ExportToDocx(Editor.Document, path, Path.GetFileName(path), Editor.HeadingPageNumbers, Editor.IndexPageNumbers);
                return Task.CompletedTask;
            case DocumentKind.Latex:
                LatexWriter.Export(Editor.Document, path, Path.GetFileNameWithoutExtension(path));
                return Task.CompletedTask;
            case DocumentKind.Odt:
                ExportHelper.ExportToOdt(Editor.Document, path, Path.GetFileName(path));
                return Task.CompletedTask;
            case DocumentKind.Html:
                // Saved as a web page: the document kept in it, so it opens here again whole.
                ExportHelper.ExportToHtml(Editor.Document, path, Path.GetFileName(path), keep: true);
                return Task.CompletedTask;
            case DocumentKind.Markdown:
                WriteMarkdown(Editor.Document, path);
                return Task.CompletedTask;
            default:
                // Plain text is the final text: deleted text is still in the editor's.
                return File.WriteAllTextAsync(path, Model.CrossReferences.PlainText(Model.Revisions.Resolved(Editor.Document), Editor.PageOfCrossRef));
        }
    }
}
