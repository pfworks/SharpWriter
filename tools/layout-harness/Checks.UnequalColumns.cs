using Avalonia;
using SharpWriter;
using SharpWriter.Model;

namespace wrap;

public static partial class Checks
{
    static void UnequalColumns()
    {
        Console.WriteLine("Unequal newspaper columns");
        const double dips = PageSetup.PointsToDips;

        foreach (var shares in new[] { PageSetup.NarrowLeft, PageSetup.NarrowRight })
        {
            var name = shares == PageSetup.NarrowLeft ? "narrow left" : "narrow right";
            var setup = PageSetup.Default with { Columns = 2, ColumnShares = shares, LineBetween = true };
            var document = Columned(2, 30);
            document.PageSetup = setup;
            var (_, probe) = Laid(document, EditorViewMode.Page);
            var content = probe.Pages()[0].Content;
            var widths = setup.ColumnWidths().Select(w => w * dips).ToArray();
            var lefts = setup.ColumnLefts().Select(l => content.X + l * dips).ToArray();
            var lines = probe.Lines().Where(l => l.Y >= content.Y && l.Y < content.Bottom).ToList();
            var first = lines.Where(l => l.X < lefts[1] - 1).ToList();
            var second = lines.Where(l => l.X >= lefts[1] - 1).ToList();

            Check($"{name}: each column's lines start at its own left edge and wrap to its own width",
                  first.Count > 3 && second.Count > 3 &&
                  first.All(l => Math.Abs(l.X - lefts[0]) < 1 && l.ColumnWidth <= widths[0] + 0.5) &&
                  second.All(l => Math.Abs(l.X - lefts[1]) < 1 && l.ColumnWidth <= widths[1] + 0.5) &&
                  first.Max(l => l.ColumnWidth) > widths[0] - 2 && second.Max(l => l.ColumnWidth) > widths[1] - 2,
                  $"widths {widths[0]:F0}/{widths[1]:F0}, lines {first.Count}/{second.Count}");
            Check($"{name}: no line runs past its column",
                  first.All(l => l.X + l.Width <= lefts[0] + widths[0] + 0.5) &&
                  second.All(l => l.X + l.Width <= lefts[1] + widths[1] + 0.5));

            var rule = probe.ColumnRules().First();
            var gapMiddle = (lefts[0] + widths[0] + lefts[1]) / 2;
            Check($"{name}: the line between runs down the middle of the gap", Math.Abs(rule.From.X - gapMiddle) < 0.5,
                  $"{rule.From.X:F1} vs {gapMiddle:F1}");
        }

        // The text screen: whole cells, in the same proportion.
        {
            var document = Columned(2, 30);
            document.PageSetup = PageSetup.Default with { Columns = 2, ColumnShares = PageSetup.NarrowLeft };
            var (_, probe) = Laid(document, EditorViewMode.Text);
            var lines = probe.Lines();
            var xs = lines.Select(l => Math.Round(l.X)).Distinct().OrderBy(x => x).ToList();
            var narrow = lines.Where(l => Math.Round(l.X) == xs[0]).Max(l => l.ColumnWidth);
            var wide = lines.Where(l => Math.Round(l.X) == xs[^1]).Max(l => l.ColumnWidth);
            Check("on the text screen too: a narrow column, then one about twice as wide",
                  xs.Count == 2 && wide > narrow * 1.6 && wide < narrow * 2.4, $"{narrow:F0} and {wide:F0}");
        }

        // A table in unequal columns is sized to the narrower, so it fits either.
        {
            var document = TextDocument.FromText("Before the table.");
            document.Insert(document.Length, TableOperations.BuildTable(1, 2, 2));
            document.PageSetup = PageSetup.Default with { Columns = 2, ColumnShares = PageSetup.NarrowLeft };
            var (_, probe) = Laid(document, EditorViewMode.Page);
            var boxes = probe.TableCells();
            var narrowWidth = document.PageSetup.ColumnWidths()[0] * dips;
            Check("a table in unequal columns is no wider than the narrower column",
                  boxes.Count > 0 && boxes.Max(b => b.Right) - boxes.Min(b => b.X) <= narrowWidth + 1);
        }

        // Before a continuous break unequal columns are left as they fell: a
        // line wrapped for one column cannot simply move to the other.
        {
            var paragraphs = Enumerable.Range(0, 6).Select(i => new Paragraph($"Paragraph {i}. {Long}")).ToList();
            paragraphs[3] = paragraphs[3].WithFormat(paragraphs[3].Format with
            {
                SectionEnd = new SectionFormat { Setup = PageSetup.Default with { Columns = 2, ColumnShares = PageSetup.NarrowLeft }, Break = SectionStart.Continuous },
            });
            var (_, probe) = Laid(new TextDocument(paragraphs) { PageSetup = PageSetup.Default }, EditorViewMode.Page);
            var lines = probe.Lines();
            var narrow = PageSetup.Default with { Columns = 2, ColumnShares = PageSetup.NarrowLeft };
            var firstSection = lines.Where(l => l.Para <= 3).ToList();
            Check("unequal columns before a continuous break keep each line within its own column",
                  firstSection.All(l => l.Width <= narrow.ColumnWidths().Max() * dips + 0.5) &&
                  lines.Where(l => l.Para > 3).All(l => l.Y >= firstSection.Max(f => f.Y + f.Height) - 0.5));
        }

        // A picture of it.
        var shown = Columned(2, 30);
        shown.PageSetup = PageSetup.Default with { Columns = 2, ColumnShares = PageSetup.NarrowLeft, LineBetween = true };
        var (editor, _) = Laid(shown, EditorViewMode.Page);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1300, 900), new Vector(96, 96));
        bitmap.Render(editor);
        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "shots", "columns-unequal.png"));
    }
}
