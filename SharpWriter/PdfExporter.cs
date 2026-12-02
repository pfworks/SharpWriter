using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using SharpWriter.Model;
using SharpWriter.Pdf;
using SkiaSharp;

namespace SharpWriter;

/// <summary>
/// Export as PDF: the editor's own pages, as Print Preview and vector printing
/// have them — laid out at 72 to the inch, one unit a point, each recorded as
/// Skia drawing commands and played into Skia's PDF writer, so text stays text
/// in its own fonts. Every tracked change is accepted and comments left out,
/// as for the other formats' final text. Each table of contents entry links to
/// its heading and each hyperlink to its address, the headings are the PDF's bookmarks, the document's
/// properties its metadata; and each font is cut down to the glyphs it draws.
/// </summary>
public static class PdfExporter
{
    public static void Export(TextDocument document, string outputPath, string documentName = "Document")
    {
        document = Revisions.Resolved(document);
        var source = new DocumentEditor
        {
            Document = document,
            Foreground = Avalonia.Media.Brushes.Black,
            PageBackground = Avalonia.Media.Brushes.White,
            Background = Avalonia.Media.Brushes.White,
            ShowMarginGuides = false,
        };
        var pageCount = source.PrepareForPrint(PageSetup.PointsPerInch);
        var headings = source.HeadingPlaces();
        var links = source.ContentsLinks();
        var hyperlinks = source.LinkAreas();

        using var raw = new MemoryStream();
        using (var pdf = SKDocument.CreatePdf(raw, Metadata(document.Properties, documentName)))
        {
            for (var i = 0; i < pageCount; i++)
            {
                var size = source.PrintPageSizeOf(i);
                var canvas = pdf.BeginPage((float)size.Width, (float)size.Height);
                using (var picture = DocumentPrinter.Record(source, i)) canvas.DrawPicture(picture);

                foreach (var heading in headings.Where(h => h.Page == i))
                    canvas.DrawNamedDestinationAnnotation(new SKPoint(0, (float)heading.Top), Destination(heading.Heading.Paragraph));
                foreach (var link in links.Where(l => l.Page == i))
                    canvas.DrawLinkDestinationAnnotation(SKRect.Create((float)link.Bounds.X, (float)link.Bounds.Y,
                                                                       (float)link.Bounds.Width, (float)link.Bounds.Height),
                                                         Destination(link.Heading));
                foreach (var area in hyperlinks.Where(a => a.Page == i))
                    if (Hyperlinks.IsInternal(area.Address))
                    {
                        // A place in the document: its heading's destination.
                        if (Hyperlinks.Target(document, area.Address) is { } heading)
                            canvas.DrawLinkDestinationAnnotation(SKRect.Create((float)area.Bounds.X, (float)area.Bounds.Y,
                                                                               (float)area.Bounds.Width, (float)area.Bounds.Height), Destination(heading));
                    }
                    else if (Uri.TryCreate(area.Address, UriKind.Absolute, out var uri))
                        canvas.DrawUrlAnnotation(SKRect.Create((float)area.Bounds.X, (float)area.Bounds.Y,
                                                               (float)area.Bounds.Width, (float)area.Bounds.Height), uri.AbsoluteUri);
                pdf.EndPage();
            }
            pdf.Close();
        }

        // Skia's PDF as it is, should it ever write one this cannot read.
        var bytes = raw.ToArray();
        if (PdfFile.Read(bytes) is { } file)
        {
            PdfFonts.Subset(file);
            AddBookmarks(file, headings.Select(h => (h.Heading.Level, h.Heading.Shown, Destination(h.Heading.Paragraph))).ToList());
            bytes = file.Write();
        }
        File.WriteAllBytes(outputPath, bytes);
    }

    private static string Destination(int paragraph) => $"heading-{paragraph}";

    /// <summary>The PDF's metadata: the properties, and #Writer as the program that made it.</summary>
    private static SKDocumentPdfMetadata Metadata(DocumentProperties properties, string documentName)
    {
        var metadata = SKDocumentPdfMetadata.Default;
        metadata.Title = properties.Title.Length > 0 ? properties.Title : documentName;
        metadata.Creator = "#Writer";
        metadata.Producer = "#Writer";
        if (properties.Author.Length > 0) metadata.Author = properties.Author;
        if (properties.Subject.Length > 0) metadata.Subject = properties.Subject;
        if (properties.Keywords.Length > 0) metadata.Keywords = properties.Keywords;
        if (properties.Created is { } created) metadata.Creation = created;
        if (properties.Modified is { } modified) metadata.Modified = modified;
        return metadata;
    }

    /// <summary>
    /// The headings as the PDF's bookmarks (its outline), nested by level as
    /// the navigation pane shows them, each going to its named destination;
    /// and the viewer asked to show them. Nothing for no headings.
    /// </summary>
    internal static void AddBookmarks(PdfFile pdf, IReadOnlyList<(int Level, string Text, string Destination)> headings)
    {
        if (headings.Count == 0 || pdf.TrailerReference("Root") is not { } root || !pdf.Objects.TryGetValue(root, out var catalog)) return;

        // Numbered first, so each can name its neighbours.
        var outlines = pdf.Add("");
        var numbers = headings.Select(_ => pdf.Add("")).ToList();
        var parents = new int[headings.Count];
        var children = new Dictionary<int, List<int>> { [outlines] = new() };
        var open = new Stack<(int Level, int Number)>();
        for (var i = 0; i < headings.Count; i++)
        {
            while (open.Count > 0 && open.Peek().Level >= headings[i].Level) open.Pop();
            parents[i] = open.Count > 0 ? open.Peek().Number : outlines;
            children[parents[i]].Add(numbers[i]);
            children[numbers[i]] = new List<int>();
            open.Push((headings[i].Level, numbers[i]));
        }

        // Every bookmark under one, however deep: the count a viewer shows open.
        int Descendants(int number) => children[number].Sum(c => 1 + Descendants(c));
        string Kids(int number) => children[number] is { Count: > 0 } kids
            ? FormattableString.Invariant($"\n/First {kids[0]} 0 R\n/Last {kids[^1]} 0 R\n/Count {Descendants(number)}")
            : "";

        for (var i = 0; i < headings.Count; i++)
        {
            var siblings = children[parents[i]];
            var at = siblings.IndexOf(numbers[i]);
            var body = FormattableString.Invariant($"<</Title {PdfFile.TextString(headings[i].Text)}\n/Parent {parents[i]} 0 R\n/Dest /{headings[i].Destination}");
            if (at > 0) body += FormattableString.Invariant($"\n/Prev {siblings[at - 1]} 0 R");
            if (at < siblings.Count - 1) body += FormattableString.Invariant($"\n/Next {siblings[at + 1]} 0 R");
            pdf.Objects[numbers[i]].Body = body + Kids(numbers[i]) + ">>";
        }
        pdf.Objects[outlines].Body = "<</Type /Outlines" + Kids(outlines) + ">>";

        var end = catalog.Body.LastIndexOf(">>", StringComparison.Ordinal);
        catalog.Body = catalog.Body[..end] + FormattableString.Invariant($"\n/Outlines {outlines} 0 R\n/PageMode /UseOutlines") + catalog.Body[end..];
    }
}
