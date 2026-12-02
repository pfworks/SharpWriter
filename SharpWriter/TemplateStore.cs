using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>
/// The user's templates, in <see cref="AppPaths.Templates"/>: those saved with
/// File ▸ Save as Template (.swdot), and any Word template (.dotx) put there.
/// Also a template's first page as a picture, for the gallery.
/// </summary>
public static class TemplateStore
{
    /// <summary>Whether a file is a template: opening one starts a new document from it.</summary>
    public static bool IsTemplatePath(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is Templates.Extension or ".dotx";

    /// <summary>The user's templates, by name; none when the folder is not there.</summary>
    public static IReadOnlyList<DocumentTemplate> Mine()
    {
        if (!Directory.Exists(AppPaths.Templates)) return Array.Empty<DocumentTemplate>();
        return Directory.EnumerateFiles(AppPaths.Templates)
            .Where(IsTemplatePath)
            .OrderBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.CurrentCultureIgnoreCase)
            .Select(path => new DocumentTemplate(
                Path.GetFileNameWithoutExtension(path),
                Path.GetExtension(path).Equals(".dotx", StringComparison.OrdinalIgnoreCase) ? "Your Word template." : "Your template.",
                (page, _) => Load(path, page)) { Path = path })
            .ToList();
    }

    /// <summary>A new document from a template file: its contents, without its history.</summary>
    public static TextDocument Load(string path, PageSetup page)
    {
        var data = File.ReadAllBytes(path);
        var document = Path.GetExtension(path).Equals(Templates.Extension, StringComparison.OrdinalIgnoreCase)
            ? DocumentFile.Deserialize(System.Text.Encoding.UTF8.GetString(data), page)
            : Import.DocxImporter.Read(data, page);
        return Templates.FromTemplate(document);
    }

    /// <summary>Saves a document as one of the user's templates, by name; the path it went to.</summary>
    public static string Save(TextDocument document, string name)
    {
        Directory.CreateDirectory(AppPaths.Templates);
        var path = Path.Combine(AppPaths.Templates, Templates.FileName(name));
        File.WriteAllText(path, DocumentFile.Serialize(document));
        return path;
    }

    /// <summary>
    /// A template's first page as a picture: laid out by a throwaway editor as
    /// printing does, at a size the gallery scales down (drawn smaller, the
    /// text's anti-aliasing tints it).
    /// </summary>
    public static Bitmap? Thumbnail(TextDocument document, double dpi = 72)
    {
        try
        {
            var editor = new DocumentEditor
            {
                Document = document,
                Foreground = Brushes.Black,
                PageBackground = Brushes.White,
                Background = Brushes.White,
                ShowMarginGuides = false,
            };
            editor.PrepareForPrint(dpi);
            var size = editor.PrintPageSize;
            var bitmap = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)size.Width), Math.Max(1, (int)size.Height)));
            using (var context = bitmap.CreateDrawingContext()) editor.RenderPageForPrint(context, 0);
            return bitmap;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
