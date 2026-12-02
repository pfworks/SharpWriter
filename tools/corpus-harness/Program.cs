// Reads every Word document in a folder as #Writer opens one, and writes what
// it made of each, a JSON line a file: whether it opened (and how long it took),
// the words, and the counts of paragraphs, tables, pictures, notes, sections,
// links, list items and headings, and pages in page view. word-facts.ps1 asks
// Word the same of the same files; compare.ps1 sets the two side by side.
//
//   dotnet run --project tools/corpus-harness -- <folder> <out.jsonl> [--pdf <dir>] [--dump]
//
// With --pdf, each document is also exported to PDF, to look at beside Word's
// pages; with --dump, each paragraph's format is printed in brief. A document
// that cannot be read is reported, never fatal.

using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using SharpWriter;
using SharpWriter.Import;
using SharpWriter.Model;

if (args.Length < 2)
{
    Console.WriteLine("usage: corpus-harness <folder> <out.jsonl> [--pdf <dir>]");
    return 2;
}
var folder = args[0];
var output = args[1];
var pdfAt = Array.IndexOf(args, "--pdf");
var pdfDir = pdfAt >= 0 && pdfAt + 1 < args.Length ? args[pdfAt + 1] : null;
if (pdfDir != null) Directory.CreateDirectory(pdfDir);
var dump = args.Contains("--dump");

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var options = new JsonSerializerOptions { WriteIndented = false };
using var writer = new StreamWriter(output, append: false);
var files = Directory.GetFiles(folder, "*.docx").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
var failed = 0;
foreach (var path in files)
{
    var name = Path.GetFileName(path);
    var facts = new Dictionary<string, object?> { ["file"] = name };
    var clock = Stopwatch.StartNew();
    try
    {
        var document = DocxImporter.Read(File.ReadAllBytes(path));
        facts["readMs"] = (int)clock.Elapsed.TotalMilliseconds;
        Describe(document, facts);

        clock.Restart();
        var editor = new DocumentEditor { Document = document };
        facts["pages"] = editor.PrepareForPrint(PageSetup.PointsPerInch);
        facts["layoutMs"] = (int)clock.Elapsed.TotalMilliseconds;

        if (pdfDir != null) PdfExporter.Export(document, Path.Combine(pdfDir, Path.ChangeExtension(name, ".pdf")), name);
        if (dump) Dump(document);
        facts["ok"] = true;
    }
    catch (Exception exception)
    {
        failed++;
        facts["ok"] = false;
        facts["error"] = exception.GetType().Name + ": " + exception.Message;
        facts["at"] = exception.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("SharpWriter"))?.Trim();
    }
    writer.WriteLine(JsonSerializer.Serialize(facts, options));
    writer.Flush();
    Console.WriteLine($"{(facts["ok"] is true ? "  ok  " : "  FAIL")} {name}{(facts["ok"] is true ? "" : "   " + facts["error"])}");
}
Console.WriteLine($"{files.Count} files, {failed} could not be read");
return 0;

/// <summary>Each paragraph as read, its format in brief, to see why a page lays out as it does.</summary>
static void Dump(TextDocument document)
{
    for (var i = 0; i < document.Paragraphs.Count; i++)
    {
        var p = document.Paragraphs[i];
        var f = p.Format;
        var size = p.Runs.FirstOrDefault()?.Format.FontSize;
        var text = p.Text.Length > 40 ? p.Text[..40] : p.Text;
        Console.WriteLine($"  {i,4} {f.StyleName,-12} size {size} line {f.LineSpacing:0.##} before {f.SpaceBefore:0.#} after {f.SpaceAfter:0.#}" +
            $"{(f.InTable ? " cell" : "")}{(f.BreakBefore != BreakKind.None ? " break " + f.BreakBefore : "")}{(f.SectionEnd != null ? " section-end " + f.SectionEnd.Break : "")} | {text}");
    }
}

/// <summary>What a document holds, in the terms Word's object model counts.</summary>
static void Describe(TextDocument document, Dictionary<string, object?> facts)
{
    var paragraphs = document.Paragraphs;
    var tables = document.Tables();
    facts["paragraphs"] = paragraphs.Count;
    facts["tables"] = tables.Count(t => t.Depth == 0);
    facts["nestedTables"] = tables.Count(t => t.Depth > 0);
    facts["tableShapes"] = tables.Where(t => t.Depth == 0).Select(t => $"{t.RowCount}x{t.ColumnCount}").ToList();
    var runs = paragraphs.SelectMany(p => p.Runs).ToList();
    var notes = runs.Where(r => r.Note != null).Select(r => r.Note!).ToList();
    facts["pictures"] = runs.Count(r => r.IsImage) + notes.SelectMany(n => n.Paragraphs).SelectMany(p => p.Runs).Count(r => r.IsImage);
    facts["equations"] = runs.Count(r => r.IsEquation);
    facts["charts"] = paragraphs.Count(p => p.Text.StartsWith("[Chart: ", StringComparison.Ordinal));
    facts["footnotes"] = notes.Count(n => n.Kind == NoteKind.Footnote);
    facts["endnotes"] = notes.Count(n => n.Kind == NoteKind.Endnote);
    facts["sections"] = document.Sections().Count;
    facts["links"] = paragraphs.Sum(p => p.Runs.Select(r => r.Format.Link).Where((l, k) => l != null && (k == 0 || p.Runs[k - 1].Format.Link != l)).Count());
    facts["listParagraphs"] = paragraphs.Count(p => p.Format.IsList);
    facts["headings"] = DocumentOutline.Of(document).Count(e => document.Paragraphs[e.Paragraph].Format.StyleName != "Title");   // Word gives Title no outline level
    facts["contents"] = runs.Count(r => r.IsToc);
    facts["comments"] = document.Comments.Count;
    facts["trackedChanges"] = runs.Count(r => r.Format.Revision != null);
    facts["header"] = document.Sections().Select(s => s.Header).FirstOrDefault(h => !h.IsEmpty) is { } header ? (header.Left + " " + header.Center + " " + header.Right).Trim() : "";
    facts["columns"] = document.Sections().Max(s => s.Setup.Columns);

    // The text as Word's Content.Text has it: the body's, table cells included,
    // a note as its reference only, objects as nothing.
    facts["text"] = string.Join("\n", paragraphs.Where(p => !p.Text.StartsWith("[Chart: ", StringComparison.Ordinal)).Select(p => string.Concat(p.Runs.Select(r =>
        r.CrossRef is { } c ? CrossReferences.Shown(document, 0, c, null) : r.IsObject ? "" : r.Text))));
    facts["bold"] = runs.Where(r => !r.IsObject && r.Format.Bold).Sum(r => r.Text.Length);
    facts["italic"] = runs.Where(r => !r.IsObject && r.Format.Italic).Sum(r => r.Text.Length);
    facts["fonts"] = runs.Where(r => !r.IsObject && r.Text.Trim().Length > 0).GroupBy(r => r.Format.FontFamily)
        .OrderByDescending(g => g.Sum(r => r.Text.Length)).Take(3).Select(g => g.Key).ToList();
}
