// Builds the user manual: docs/SharpWriter-User-Manual.pdf from docs/manual/manual.md.
//
//   dotnet run --project tools/manual              screenshots, then the PDF
//   dotnet run --project tools/manual -- --reuse   the PDF only, with the last screenshots
//
// The screenshots are of the real window on Avalonia's headless platform, so
// nothing appears on screen. The manual itself is a #Writer document, laid out
// and exported to PDF by #Writer (ManualDocument). Key, menu and equation
// tables come from the app's own tables and renderer, so they cannot drift
// from what the app does.

using manual;
using SharpWriter;

var root = FindRepoRoot();
var source = Path.Combine(root, "docs", "manual", "manual.md");
var shots = Path.Combine(AppContext.BaseDirectory, "shots");
var output = Path.Combine(root, "docs", "SharpWriter-User-Manual.pdf");

Headless.Start();
if (!args.Contains("--reuse") || !Directory.Exists(shots))
{
    Console.WriteLine("Screenshots");
    Shots.Take(shots);
}

Console.WriteLine("Manual");
Cover.Draw(shots, ManualDocument.Version(), DateTime.Now.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture));
var blocks = Markdown.Parse(File.ReadAllText(source));
var (document, problems) = ManualDocument.Build(blocks, shots, Path.Combine(root, "SharpWriter", "MainWindow.axaml"));
var moved = ManualDocument.KeepHeadingsWithText(document);
Console.WriteLine($"  {moved} heading{(moved == 1 ? "" : "s")} moved to a new page, to stay with their text");
PdfExporter.Export(document, output, "#Writer User Manual");

// --look: the first pages as pictures, as the PDF draws them, to look at without a PDF reader.
if (args.Contains("--look"))
{
    var look = new DocumentEditor { Document = document };
    var pages = look.PrepareForPrint(96);
    for (var page = 0; page < Math.Min(3, pages); page++)
    {
        var size = look.PrintPageSizeOf(page);
        using var sheet = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)size.Width, (int)size.Height), new Avalonia.Vector(96, 96));
        using (var ctx = sheet.CreateDrawingContext()) look.RenderPageForPrint(ctx, page);
        sheet.Save(Path.Combine(shots, $"look-page-{page + 1}.png"));
    }
    Console.WriteLine($"  {pages} pages; the first three in {shots}");
}
foreach (var problem in problems) Console.WriteLine("  PROBLEM  " + problem);
Console.WriteLine($"  wrote {output} ({new FileInfo(output).Length / 1024} KB)");
return problems.Count == 0 ? 0 : 1;

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SharpWriter.sln"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Run from inside the repository.");
}
