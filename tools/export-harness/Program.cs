using Avalonia;
using Avalonia.Headless;

// Writes the export files into this project's output directory, so the repo
// never collects stray .docx/.pdf/.rtf.

// PDF export lays the document out in the editor: Avalonia, headless, drawing with Skia.
AppBuilder.Configure<SharpWriter.App>()
    .UseSkia()
    .UseHeadless(new Avalonia.Headless.AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var failures = exp.Float.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Merged.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.ImportRoundTrip.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Equations.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Latex.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Notes.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Contents.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Adventure.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.StatBlocks.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Review.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Properties.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.MergeFields.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Markdown.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.PdfExport.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Hyperlinks.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.SmallGaps.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.CrossRefs.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.RichClipboard.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.Keep.Go(AppContext.BaseDirectory);
Console.WriteLine();
failures += exp.CellLists.Go(AppContext.BaseDirectory);
failures += exp.CellPadding.Go(AppContext.BaseDirectory);
failures += exp.Widows.Go(AppContext.BaseDirectory);
failures += exp.Pathfinder.Go(AppContext.BaseDirectory);
failures += exp.History.Go(AppContext.BaseDirectory);
failures += exp.Lettering.Go(AppContext.BaseDirectory);
failures += exp.Tabs.Go(AppContext.BaseDirectory);
failures += exp.Spacing.Go(AppContext.BaseDirectory);
failures += exp.OwnStyles.Go(AppContext.BaseDirectory);
failures += exp.HiddenText.Go(AppContext.BaseDirectory);
failures += exp.CaptionsExport.Go(AppContext.BaseDirectory);
failures += exp.IndexExport.Go(AppContext.BaseDirectory);
failures += exp.ListsExport.Go(AppContext.BaseDirectory);
failures += exp.OddEvenExport.Go(AppContext.BaseDirectory);
failures += exp.DropCapExport.Go(AppContext.BaseDirectory);
failures += exp.DateFieldExport.Go(AppContext.BaseDirectory);
failures += exp.PageBackgroundExport.Go(AppContext.BaseDirectory);
failures += exp.LineNumbersExport.Go(AppContext.BaseDirectory);
failures += exp.HyphenationExport.Go(AppContext.BaseDirectory);
failures += exp.OdtExport.Go(AppContext.BaseDirectory);
failures += exp.HtmlExport.Go(AppContext.BaseDirectory);
failures += exp.CitationsExport.Go(AppContext.BaseDirectory);
failures += exp.EnvelopesExport.Go(AppContext.BaseDirectory);
failures += exp.TableFitExport.Go(AppContext.BaseDirectory);
failures += exp.TableStylesExport.Go(AppContext.BaseDirectory);
failures += exp.TableFormulaExport.Go(AppContext.BaseDirectory);
return failures;
