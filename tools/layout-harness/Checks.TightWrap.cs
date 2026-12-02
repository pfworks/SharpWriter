using Avalonia;
using SharpWriter;
using SharpWriter.Model;
using SkiaSharp;

namespace wrap;

public static partial class Checks
{
    /// <summary>
    /// A 200 × 200 PNG, opaque where <paramref name="opaque"/> says and
    /// transparent elsewhere, shown at 150 × 150 points.
    /// </summary>
    static ImageContent ShapedImage(Func<int, int, bool> opaque, ImageWrap wrap, ImageWrapStyle style)
    {
        const int size = 200;
        using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                bitmap.SetPixel(x, y, opaque(x, y) ? new SKColor(30, 90, 200, 255) : new SKColor(0, 0, 0, 0));

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new ImageContent
        {
            Data = Convert.ToBase64String(data.ToArray()),
            Format = "png",
            PixelWidth = size, PixelHeight = size,
            Width = 150, Height = 150,
            Wrap = wrap, WrapStyle = style,
        };
    }

    /// <summary>A right triangle with its upright side against the picture's own side: narrow at the top, full at the foot.</summary>
    static bool Triangle(int x, int y, bool onLeft) => onLeft ? x <= y : 199 - x <= y;

    static TextDocument Wrapped(ImageContent image) => FloatDocument(image, image.Wrap, paragraphs: 4);

    static void TightWrap()
    {
        Console.WriteLine("Tight and through wrapping");
        const double dips = PageSetup.PointsToDips;

        foreach (var side in new[] { ImageWrap.Left, ImageWrap.Right })
        {
            var onLeft = side == ImageWrap.Left;
            var name = onLeft ? "floated left" : "floated right";

            var (_, square) = Laid(Wrapped(ShapedImage((x, y) => Triangle(x, y, onLeft), side, ImageWrapStyle.Square)), EditorViewMode.Draft);
            var (_, tight) = Laid(Wrapped(ShapedImage((x, y) => Triangle(x, y, onLeft), side, ImageWrapStyle.Tight)), EditorViewMode.Draft);

            var box = tight.Floats()[0];
            var image = ShapedImage((x, y) => Triangle(x, y, onLeft), side, ImageWrapStyle.Tight);
            var outline = ImageOutline.Of(image)!;

            List<Probe.Placed> Beside(Probe probe) =>
                probe.Lines().Where(l => l.Y + l.Height > box.Y + 1 && l.Y < box.Bottom - 1).OrderBy(l => l.Y).ToList();

            // The edge of the text facing the picture.
            double Edge(Probe.Placed l) => onLeft ? l.X : l.X + l.ColumnWidth;

            var tightLines = Beside(tight);
            var squareLines = Beside(square);
            var gutter = ImageContent.FloatGutter * dips;

            Check($"{name}, square: every line beside it keeps clear of the whole rectangle",
                  squareLines.Count > 4 && squareLines.All(l => onLeft ? Edge(l) >= box.Right + gutter - 0.5 : Edge(l) <= box.X - gutter + 0.5));
            Check($"{name}, tight: the lines come in closer where the picture is narrow",
                  tightLines.Count > 4 &&
                  (onLeft ? Edge(tightLines[0]) < Edge(squareLines[0]) - 50 : Edge(tightLines[0]) > Edge(squareLines[0]) + 50),
                  $"first line's edge {Edge(tightLines[0]):F0} against {Edge(squareLines[0]):F0}");
            Check($"{name}, tight: and step back out as it widens",
                  tightLines.Zip(tightLines.Skip(1)).All(p => onLeft ? Edge(p.Second) >= Edge(p.First) - 0.5 : Edge(p.Second) <= Edge(p.First) + 0.5));
            Check($"{name}, tight: no line reaches the picture's opaque part, gutter kept",
                  tightLines.All(l =>
                  {
                      var top = (Math.Max(l.Y, box.Y) - box.Y) / box.Height;
                      var foot = (Math.Min(l.Y + l.Height, box.Bottom) - box.Y) / box.Height;
                      if (outline.Extent(top, foot) is not { } extent) return true;
                      return onLeft
                          ? Edge(l) >= box.X + extent.To * box.Width + gutter - 0.5
                          : Edge(l) <= box.X + extent.From * box.Width - gutter + 0.5;
                  }));
            Check($"{name}, tight: the picture stays where square wrapping puts it", square.Floats()[0] == box);
        }

        // Through wraps as tight does.
        var (_, through) = Laid(Wrapped(ShapedImage((x, y) => Triangle(x, y, true), ImageWrap.Left, ImageWrapStyle.Through)), EditorViewMode.Draft);
        var (_, tightAgain) = Laid(Wrapped(ShapedImage((x, y) => Triangle(x, y, true), ImageWrap.Left, ImageWrapStyle.Tight)), EditorViewMode.Draft);
        Check("through wraps as tight does",
              through.Lines().Select(l => (l.X, l.Y)).SequenceEqual(tightAgain.Lines().Select(l => (l.X, l.Y))));

        // A band of nothing: text runs straight across it.
        var (_, band) = Laid(Wrapped(ShapedImage((x, y) => y < 60 || y >= 140, ImageWrap.Left, ImageWrapStyle.Tight)), EditorViewMode.Draft);
        var bandBox = band.Floats()[0];
        var across = band.Lines().Where(l => l.Y >= bandBox.Y + bandBox.Height * 0.32 && l.Y + l.Height <= bandBox.Y + bandBox.Height * 0.68).ToList();
        Check("across a transparent band, the text runs the whole width",
              across.Count > 0 && across.All(l => l.X < bandBox.X + 1), $"{across.Count} lines");

        // No transparency: tight is square.
        var solid = Harness.MakeImage(200, 200, Avalonia.Media.Color.FromRgb(30, 90, 200));
        var (_, solidTight) = Laid(FloatDocument(solid with { Width = 150, Height = 150, WrapStyle = ImageWrapStyle.Tight }, ImageWrap.Left, 4), EditorViewMode.Draft);
        var (_, solidSquare) = Laid(FloatDocument(solid with { Width = 150, Height = 150 }, ImageWrap.Left, 4), EditorViewMode.Draft);
        Check("a picture with no transparency wraps tight exactly as square",
              solidTight.Lines().Select(l => (l.X, l.Y)).SequenceEqual(solidSquare.Lines().Select(l => (l.X, l.Y))));

        // Page view too, and a picture of it.
        var shots = Path.Combine(AppContext.BaseDirectory, "shots");
        var round = ShapedImage((x, y) => (x - 100) * (x - 100) + (y - 100) * (y - 100) < 100 * 100, ImageWrap.Left, ImageWrapStyle.Tight);
        var (shown, roundProbe) = Laid(Wrapped(round), EditorViewMode.Page);
        var roundBox = roundProbe.Floats()[0];
        var middle = roundProbe.Lines().Where(l => l.Y + l.Height > roundBox.Y && l.Y < roundBox.Bottom)
                                       .OrderBy(l => Math.Abs(l.Y + l.Height / 2 - (roundBox.Y + roundBox.Height / 2))).First();
        var rim = roundProbe.Lines().Where(l => l.Y + l.Height > roundBox.Y && l.Y < roundBox.Bottom).OrderBy(l => l.Y).First();
        Check("in page view a round picture's text curves round it: closer at the rim than the middle",
              rim.X < middle.X - 20, $"rim {rim.X:F0}, middle {middle.X:F0}");
        using (var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1300, 900), new Vector(96, 96)))
        {
            bitmap.Render(shown);
            bitmap.Save(Path.Combine(shots, "tight-wrap.png"));
        }
    }

    /// <summary>
    /// A lead paragraph, then a one-row, two-column table whose first cell
    /// holds a picture floated to <paramref name="wrap"/> and a long paragraph
    /// beside and below it; a paragraph after.
    /// </summary>
    static TextDocument CellFloatDocument(ImageContent image)
    {
        var document = TextDocument.FromText("Before the table.");
        document.Insert(document.Length, TableOperations.BuildTable(1, 1, 2));
        var region = document.Tables()[0];

        var beside = document.StartOfParagraph(region.Cell(0, 1)[0]);
        document.Replace(beside, 0, DocumentFragment.FromText("The other cell."));

        var at = document.StartOfParagraph(document.Tables()[0].Cell(0, 0)[0]);
        document.Replace(at, 0, new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForImage(image), new Run(string.Join(" ", Enumerable.Repeat(Body, 3))) },
                          document.Paragraphs[document.Locate(at).Index].Format),
        }));
        document.Replace(document.Length, 0, DocumentFragment.FromText($"After the table. {Body}"));
        return document;
    }

    static void CellFloats()
    {
        Console.WriteLine("Floating pictures in table cells");

        foreach (var (name, image) in new[]
                 {
                     ("left", Harness.MakeImage(120, 90, Avalonia.Media.Color.FromRgb(200, 60, 40)) with { Width = 90, Height = 68, Wrap = ImageWrap.Left }),
                     ("right", Harness.MakeImage(120, 90, Avalonia.Media.Color.FromRgb(200, 60, 40)) with { Width = 90, Height = 68, Wrap = ImageWrap.Right }),
                 })
        {
            foreach (var mode in new[] { EditorViewMode.Draft, EditorViewMode.Page })
            {
                var label = $"{name}, {(mode == EditorViewMode.Page ? "page view" : "draft")}";
                var document = CellFloatDocument(image);
                var (_, probe) = Laid(document, mode, 900, 900);
                var floats = probe.Floats();
                var cells = probe.TableCells().OrderBy(c => c.X).ToList();
                var cell = cells[0];
                var anchor = document.Tables()[0].Cell(0, 0)[0];
                var cellLines = probe.Lines().Where(l => l.Para == anchor).OrderBy(l => l.Y).ToList();

                Check($"{label}: the picture is drawn, inside its cell", floats.Count == 1 &&
                      floats[0].X >= cell.X && floats[0].Right <= cell.Right + 0.5 &&
                      floats[0].Y >= cell.Y && floats[0].Bottom <= cell.Bottom + 0.5,
                      floats.Count == 0 ? "none" : $"{floats[0]} in {cell}");
                if (floats.Count != 1) continue;
                var f = floats[0];

                var besideIt = cellLines.Where(l => l.Y < f.Bottom - 1).ToList();
                var below = cellLines.Where(l => l.Y >= f.Bottom).ToList();
                Check($"{label}: the cell's lines beside it keep clear of it",
                      besideIt.Count > 1 && besideIt.All(l => name == "left" ? l.X >= f.Right + 5 : l.X + l.ColumnWidth <= f.X - 5));
                Check($"{label}: and below it take the cell's full width again",
                      below.Count > 0 && below.All(l => l.ColumnWidth > besideIt[0].ColumnWidth + 50));
                Check($"{label}: the other cell, and the text after the table, are untouched",
                      probe.Lines().Where(l => l.Para == document.Tables()[0].Cell(0, 1)[0]).All(l => l.X >= cells[1].X) &&
                      probe.Lines().Where(l => l.Para == document.Paragraphs.Count - 1)
                           .All(l => l.X <= cell.X + 1 && l.Y >= cell.Bottom - 0.5));
            }
        }

        // A short cell grows to hold its picture.
        var tall = Harness.MakeImage(60, 200, Avalonia.Media.Color.FromRgb(200, 60, 40)) with { Width = 45, Height = 150, Wrap = ImageWrap.Left };
        var shortDocument = TextDocument.FromText("Before.");
        shortDocument.Insert(shortDocument.Length, TableOperations.BuildTable(1, 1, 2));
        var at = shortDocument.StartOfParagraph(shortDocument.Tables()[0].Cell(0, 0)[0]);
        shortDocument.Replace(at, 0, new DocumentFragment(new[]
        {
            new Paragraph(new[] { Run.ForImage(tall), new Run("Short.") }, shortDocument.Paragraphs[shortDocument.Locate(at).Index].Format),
        }));
        var (_, shortProbe) = Laid(shortDocument, EditorViewMode.Draft, 900, 900);
        Check("a cell grows to hold a picture taller than its text",
              shortProbe.TableCells().All(c => c.Bottom >= shortProbe.Floats()[0].Bottom - 0.5) &&
              shortProbe.TableCells().Min(c => c.Height) >= 150 * PageSetup.PointsToDips);

        // Tight inside a cell, and a picture of it.
        var shaped = ShapedImage((x, y) => Triangle(x, y, true), ImageWrap.Left, ImageWrapStyle.Tight) with { Width = 100, Height = 100 };
        var (cellTight, cellTightProbe) = Laid(CellFloatDocument(shaped), EditorViewMode.Page, 900, 900);
        var shapedFloat = cellTightProbe.Floats()[0];
        var shapedLines = cellTightProbe.Lines().Where(l => l.Y + l.Height > shapedFloat.Y && l.Y < shapedFloat.Bottom).OrderBy(l => l.Y).ToList();
        Check("tight wrapping works inside a cell too", shapedLines.Count > 2 && shapedLines[0].X < shapedLines[^1].X - 20,
              string.Join(" ", shapedLines.Select(l => l.X.ToString("F0"))));
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(900, 900), new Vector(96, 96));
        bitmap.Render(cellTight);
        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "shots", "cell-float.png"));
    }
}
