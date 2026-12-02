using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SharpWriter;
using SharpWriter.Model;
using SharpWriter.Spelling;

namespace wrap;

/// <summary>
/// Reaches into DocumentEditor's private geometry so a refactor of it can be
/// checked against what it did before. Everything here is observation only.
/// </summary>
public sealed class Probe
{
    private static readonly BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Instance;

    private readonly DocumentEditor _editor;
    private readonly Type _type = typeof(DocumentEditor);

    public Probe(DocumentEditor editor) => _editor = editor;

    public Rect CaretRect() => (Rect)_type.GetMethod("CaretRect", Priv)!.Invoke(_editor, null)!;

    public int OffsetFromPoint(Point p) =>
        (int)_type.GetMethod("OffsetFromPoint", Priv)!.Invoke(_editor, new object?[] { p })!;

    public int OffsetOnAdjacentLine(int direction) =>
        (int)_type.GetMethod("OffsetOnAdjacentLine", Priv)!.Invoke(_editor, new object?[] { direction })!;

    public (int Start, int End) VisualLineBounds(int offset)
    {
        var result = _type.GetMethod("VisualLineBounds", Priv)!.Invoke(_editor, new object?[] { offset })!;
        var t = result.GetType();
        return ((int)t.GetField("Item1")!.GetValue(result)!,
                (int)t.GetField("Item2")!.GetValue(result)!);
    }

    private System.Collections.IList Field(string name) =>
        (System.Collections.IList)_type.GetField(name, Priv)!.GetValue(_editor)!;

    /// <summary>
    /// How many laid-out pieces the document produced. Bands before the
    /// refactor, placed lines after: the number is not comparable, only its
    /// presence, so the report states it separately from the invariants.
    /// </summary>
    public int PieceCount =>
        _type.GetField("_bands", Priv) != null ? Field("_bands").Count : Field("_lines").Count;

    public int PageBoxCount => Field("_pages").Count;

    public double TotalHeight => (double)_type.GetField("_totalHeight", Priv)!.GetValue(_editor)!;
    public double TotalWidth => (double)_type.GetField("_totalWidth", Priv)!.GetValue(_editor)!;

    public sealed record Placed(
        int Para, double X, double Y, double Width, double ColumnWidth,
        double Height, int AbsStart, int AbsEnd, bool Justified, int Page = -1);

    public sealed record PlacedNote(NoteKind Kind, int Page, Rect Bounds, int Offset, string Text);

    /// <summary>Footnotes and endnotes as the last page layout placed them.</summary>
    public List<PlacedNote> Notes()
    {
        var result = new List<PlacedNote>();
        foreach (var block in Field("_noteBlocks"))
        {
            var t = block!.GetType();
            var note = (NoteContent)t.GetField("Note")!.GetValue(block)!;
            result.Add(new PlacedNote(note.Kind, (int)t.GetField("Page")!.GetValue(block)!,
                                      (Rect)t.GetField("Bounds")!.GetValue(block)!, (int)t.GetField("Offset")!.GetValue(block)!, note.Text));
        }
        return result;
    }

    /// <summary>The placed lines, post-refactor only.</summary>
    public List<Placed> Lines() => Lines("_lines");

    /// <summary>The lines of header rows repeated on later pages: drawn only.</summary>
    public List<Placed> RepeatedLines() => Lines("_repeatedLines");

    private List<Placed> Lines(string name)
    {
        var result = new List<Placed>();

        var field = _type.GetField(name, Priv);
        if (field == null) return result;

        foreach (var line in (System.Collections.IList)field.GetValue(_editor)!)
        {
            var t = line!.GetType();
            double D(string n) => (double)t.GetField(n)!.GetValue(line)!;
            int I(string n) => (int)t.GetField(n)!.GetValue(line)!;

            var textLine = t.GetField("Line")!.GetValue(line)!;
            var width = (double)textLine.GetType().GetProperty("Width")!.GetValue(textLine)!;

            result.Add(new Placed(
                I("Para"), D("X"), D("Y"), width, D("ColumnWidth"), D("Height"),
                I("AbsStart"), I("AbsEnd"), (bool)t.GetField("Justified")!.GetValue(line)!, I("Page")));
        }

        return result;
    }

    /// <summary>Each placed line's first text colour, as drawn — what a stale kept line would get wrong.</summary>
    public List<string> LineColours()
    {
        var result = new List<string>();
        foreach (var line in Field("_lines"))
        {
            var textLine = (Avalonia.Media.TextFormatting.TextLine)line!.GetType().GetField("Line")!.GetValue(line)!;
            var brush = textLine.TextRuns.Select(r => r.Properties?.ForegroundBrush).FirstOrDefault(b => b != null);
            result.Add(brush is Avalonia.Media.ISolidColorBrush solid ? solid.Color.ToString() : "-");
        }
        return result;
    }

    /// <summary>Up/Down's table-aware step: the offset in the cell above or below, or null.</summary>
    public int? OffsetInAdjacentRow(int direction) =>
        (int?)_type.GetMethod("OffsetInAdjacentRow", Priv)!.Invoke(_editor, new object?[] { direction });

    /// <summary>Every table cell's box, as drawn for borders and shading.</summary>
    public List<Rect> TableCells()
    {
        var result = new List<Rect>();
        foreach (var box in Field("_tableCells"))
            result.Add((Rect)box!.GetType().GetField("Bounds")!.GetValue(box)!);
        return result;
    }

    /// <summary>The cell boxes of repeated header rows.</summary>
    public List<Rect> RepeatedCells()
    {
        var result = new List<Rect>();
        foreach (var box in Field("_tableCells"))
            if ((bool)box!.GetType().GetField("Repeat")!.GetValue(box)!)
                result.Add((Rect)box.GetType().GetField("Bounds")!.GetValue(box)!);
        return result;
    }

    /// <summary>Each page's text area, in page view.</summary>
    public List<Rect> PageContents()
    {
        var result = new List<Rect>();
        foreach (var page in Field("_pages"))
            result.Add((Rect)page!.GetType().GetField("Content")!.GetValue(page)!);
        return result;
    }

    public sealed record PageInfo(Rect Paper, Rect Content, int Section, bool FirstOfSection, double HeaderWidth, double FooterWidth);

    /// <summary>Each page: its sheet, its section, and how wide its header and footer text came out (0 for none).</summary>
    public List<PageInfo> Pages()
    {
        var result = new List<PageInfo>();
        foreach (var page in Field("_pages"))
        {
            var t = page!.GetType();
            object? F(string n) => t.GetField(n)!.GetValue(page);

            double Width(object? line)
            {
                if (line == null) return 0;
                var lt = line.GetType();
                var total = 0.0;
                foreach (var slot in new[] { "Left", "Center", "Right" })
                    if (lt.GetField(slot)!.GetValue(line) is { } layout)
                        total += (double)layout.GetType().GetProperty("WidthIncludingTrailingWhitespace")!.GetValue(layout)!;
                return total;
            }

            result.Add(new PageInfo((Rect)F("Paper")!, (Rect)F("Content")!, (int)F("Section")!, (bool)F("FirstOfSection")!,
                                    Width(F("Header")), Width(F("Footer"))));
        }
        return result;
    }

    /// <summary>Each page's header or footer as it reads, fields filled in: "left|centre|right", or "" for none.</summary>
    public List<string> FurnitureTexts(bool footer)
    {
        var result = new List<string>();
        foreach (var page in Field("_pages"))
        {
            var line = page!.GetType().GetField(footer ? "Footer" : "Header")!.GetValue(page);
            result.Add(line == null ? "" : (string)line.GetType().GetField("Text")!.GetValue(line)!);
        }
        return result;
    }

    /// <summary>The lines drawn between columns, each from its top to its foot.</summary>
    public List<(Point From, Point To)> ColumnRules()
    {
        var result = new List<(Point, Point)>();
        foreach (var rule in Field("_columnRules"))
        {
            var t = rule!.GetType();
            result.Add(((Point)t.GetField("Item1")!.GetValue(rule)!, (Point)t.GetField("Item2")!.GetValue(rule)!));
        }
        return result;
    }

    /// <summary>Section, page and column breaks as draft view draws them.</summary>
    public List<Rect> SectionMarks()
    {
        var result = new List<Rect>();
        foreach (var mark in Field("_sectionMarks"))
            result.Add((Rect)mark!.GetType().GetField("Item1")!.GetValue(mark)!);
        return result;
    }

    /// <summary>The floating pictures, post-refactor only.</summary>
    public List<Rect> Floats()
    {
        var result = new List<Rect>();

        var field = _type.GetField("_floats", Priv);
        if (field == null) return result;

        foreach (var box in (System.Collections.IList)field.GetValue(_editor)!)
            result.Add((Rect)box!.GetType().GetField("Bounds")!.GetValue(box)!);

        return result;
    }

    /// <summary>Lines per paragraph, however the editor records them.</summary>
    public int[] LinesPerParagraph()
    {
        var layouts = _type.GetField("_layouts", Priv);
        if (layouts != null)
        {
            var list = (System.Collections.IList)layouts.GetValue(_editor)!;
            var counts = new int[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var pl = list[i]!;
                counts[i] = (int)pl.GetType().GetProperty("LineCount")!.GetValue(pl)!;
            }
            return counts;
        }

        // Post-refactor: count placed lines per paragraph.
        var lines = Field("_lines");
        var byPara = new Dictionary<int, int>();
        foreach (var line in lines)
        {
            var para = (int)line!.GetType().GetField("Para")!.GetValue(line)!;
            byPara[para] = byPara.TryGetValue(para, out var n) ? n + 1 : 1;
        }
        var max = byPara.Count == 0 ? 0 : byPara.Keys.Max() + 1;
        var result = new int[max];
        foreach (var (para, n) in byPara) result[para] = n;
        return result;
    }
}

public static class Harness
{
    // ---- pixels ----------------------------------------------------------

    public sealed record Ink(int Count, int MinX, int MaxX, int MinY, int MaxY)
    {
        public override string ToString() =>
            Count == 0 ? "none" : $"{Count}px x[{MinX}..{MaxX}] y[{MinY}..{MaxY}]";
    }

    public static byte[] Render(Control control, int w, int h)
    {
        control.Measure(new Size(w, h));
        control.Arrange(new Rect(0, 0, w, h));

        using var bmp = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bmp.Render(control);
        return Pixels(bmp, w, h);
    }

    public static byte[] Pixels(RenderTargetBitmap bmp, int w, int h)
    {
        var stride = w * 4;
        var buffer = new byte[stride * h];
        var handle = System.Runtime.InteropServices.Marshal.AllocHGlobal(buffer.Length);
        try
        {
            bmp.CopyPixels(new PixelRect(0, 0, w, h), handle, buffer.Length, stride);
            System.Runtime.InteropServices.Marshal.Copy(handle, buffer, 0, buffer.Length);
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(handle); }
        return buffer;
    }

    /// <summary>Extent of pixels matching a predicate on (r,g,b,a), in BGRA order.</summary>
    public static Ink Measure(byte[] pixels, int w, int h, Func<int, int, int, int, bool> match)
    {
        int count = 0, minX = int.MaxValue, maxX = -1, minY = int.MaxValue, maxY = -1;

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = (y * w + x) * 4;
            if (!match(pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3])) continue;

            count++;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }

        return count == 0 ? new Ink(0, 0, 0, 0, 0) : new Ink(count, minX, maxX, minY, maxY);
    }

    /// <summary>Anything appreciably darker than paper: the text itself.</summary>
    public static Ink DarkInk(byte[] pixels, int w, int h) =>
        Measure(pixels, w, h, (r, g, b, a) => a > 40 && r < 120 && g < 120 && b < 120);

    public static Ink ColourInk(byte[] pixels, int w, int h, int tr, int tg, int tb, int tolerance) =>
        Measure(pixels, w, h, (r, g, b, a) =>
            a > 40 && Math.Abs(r - tr) <= tolerance
                   && Math.Abs(g - tg) <= tolerance
                   && Math.Abs(b - tb) <= tolerance);

    // ---- a small PNG, so the torture document can hold a real picture ----

    public static ImageContent MakeImage(int px, int py, Color color)
    {
        var canvas = new SolidCanvas(color);
        canvas.Measure(new Size(px, py));
        canvas.Arrange(new Rect(0, 0, px, py));

        using var bmp = new RenderTargetBitmap(new PixelSize(px, py), new Vector(96, 96));
        bmp.Render(canvas);

        using var stream = new MemoryStream();
        bmp.Save(stream);

        var (w, h) = ImageContent.NaturalSize(px, py);
        return new ImageContent
        {
            Data = Convert.ToBase64String(stream.ToArray()),
            Format = "png",
            PixelWidth = px,
            PixelHeight = py,
            Width = w,
            Height = h,
            AltText = "test",
        };
    }

    private sealed class SolidCanvas : Control
    {
        private readonly Color _color;
        public SolidCanvas(Color color) => _color = color;
        public override void Render(DrawingContext context) =>
            context.FillRectangle(new SolidColorBrush(_color), new Rect(Bounds.Size));
    }

    // ---- the torture document -------------------------------------------

    /// <summary>
    /// Every layout feature at once: wrapping, all four alignments, spacing,
    /// indents, line spacing, nested lists, a table, an inline picture, and
    /// enough text to need a second page.
    /// </summary>
    public static TextDocument TortureDocument(ImageContent image)
    {
        const string body =
            "The quick brown fox jumps over the lazy dog, and then keeps running well " +
            "past the edge of the column so that this paragraph is certain to wrap onto " +
            "several lines however wide the window happens to be.";

        var paragraphs = new List<Paragraph>
        {
            new(new[] { new Run("A Heading", CharacterFormat.Default with { FontSize = 24, Bold = true }) },
                new ParagraphFormat { SpaceAfter = 8 }),

            new(new[] { new Run(body) }, new ParagraphFormat()),

            new(new[] { new Run("Centred text here.") },
                new ParagraphFormat { Alignment = ParagraphAlignment.Center }),

            new(new[] { new Run("Right aligned text.") },
                new ParagraphFormat { Alignment = ParagraphAlignment.Right }),

            new(new[] { new Run(body) },
                new ParagraphFormat { Alignment = ParagraphAlignment.Justify }),

            new(new[] { new Run("First bullet item that is long enough to wrap around once or twice.") },
                new ParagraphFormat { List = ListKind.Bullet }),

            new(new[] { new Run("Nested bullet") },
                new ParagraphFormat { List = ListKind.Bullet, ListLevel = 1 }),

            new(new[] { new Run("Numbered one") }, new ParagraphFormat { List = ListKind.Number }),
            new(new[] { new Run("Numbered two") }, new ParagraphFormat { List = ListKind.Number }),

            new(new[] { new Run(body) },
                new ParagraphFormat
                {
                    IndentLeft = 36, IndentRight = 18, FirstLineIndent = 18,
                    SpaceBefore = 6, SpaceAfter = 6, LineSpacing = 1.5,
                }),

            // Mixed formatting within one paragraph, plus an inline picture.
            new(new[]
            {
                new Run("Before "),
                Run.ForImage(image),
                new Run(" after, with "),
                new Run("bold", CharacterFormat.Default with { Bold = true }),
                new Run(" and "),
                new Run("coloured", CharacterFormat.Default with { Foreground = "#CC0000" }),
                new Run(" runs to finish the line off properly."),
            }, new ParagraphFormat()),

            new(new[] { new Run("") }, new ParagraphFormat()),
        };

        // A 2x2 table, then a long tail so the document needs more than one page.
        var document = new TextDocument(paragraphs);

        var table = TableOperations.BuildTable(TableOperations.NextTableId(document), 2, 2);
        document.Replace(document.Length, 0, table);

        var tail = new List<Paragraph>();
        for (var i = 0; i < 12; i++)
            tail.Add(new Paragraph(new[] { new Run($"Tail paragraph {i}. {body}") }, new ParagraphFormat()));

        document.Replace(document.Length, 0, new DocumentFragment(tail));
        return document;
    }

    public static DocumentEditor NewEditor(TextDocument document, EditorViewMode mode)
    {
        var editor = new DocumentEditor
        {
            Foreground = Brushes.Black,
            Background = Brushes.White,
            SelectionBrush = new SolidColorBrush(Color.Parse("#0078D4")),
            SelectionForeground = Brushes.White,
            SpellErrorBrush = new SolidColorBrush(Color.Parse("#E81123")),
            DeskBackground = new SolidColorBrush(Color.Parse("#7A7A7A")),
            PageBackground = Brushes.White,
            ViewMode = mode,
        };
        editor.Document = document;
        return editor;
    }

    // ---- the report ------------------------------------------------------

    public static string Report(TextDocument document)
    {
        var sb = new StringBuilder();

        foreach (var (mode, w, h) in new[]
                 {
                     (EditorViewMode.Draft, 700, 900),
                     (EditorViewMode.Page, 900, 1000),
                 })
        {
            var editor = NewEditor(document, mode);
            var probe = new Probe(editor);

            editor.Measure(new Size(w, h));
            editor.Arrange(new Rect(0, 0, w, h));

            sb.AppendLine($"## {mode} view at {w}x{h}");
            sb.AppendLine($"  totalWidth  {probe.TotalWidth:F1}");
            sb.AppendLine($"  totalHeight {probe.TotalHeight:F1}");
            sb.AppendLine($"  pages       {probe.PageBoxCount}");
            sb.AppendLine($"  lines/para  {string.Join(",", probe.LinesPerParagraph())}");

            // Caret geometry at sampled offsets.
            var length = editor.TextLength;
            sb.AppendLine("  caret rects (offset: x,y,w,h)");
            for (var offset = 0; offset <= length; offset += 37)
            {
                editor.SetSelection(offset, offset);
                var r = probe.CaretRect();
                sb.AppendLine($"    {offset,5}: {r.X:F1},{r.Y:F1},{r.Width:F1},{r.Height:F1}");
            }

            // The strong invariant: clicking where the caret is puts it back.
            var roundTripFailures = new List<string>();
            for (var offset = 0; offset <= length; offset++)
            {
                editor.SetSelection(offset, offset);
                var r = probe.CaretRect();
                var mid = new Point(r.X + 0.5, r.Y + r.Height / 2);
                var back = probe.OffsetFromPoint(mid);
                if (back != offset && roundTripFailures.Count < 12)
                    roundTripFailures.Add($"{offset}->{back}");
            }
            sb.AppendLine($"  caret->point->offset mismatches: {roundTripFailures.Count}" +
                          (roundTripFailures.Count > 0 ? "  [" + string.Join(" ", roundTripFailures) + "]" : ""));

            // Down then Up should come home, except at the document's edges.
            var navFailures = new List<string>();
            for (var offset = 0; offset <= length; offset += 13)
            {
                editor.SetSelection(offset, offset);
                var down = probe.OffsetOnAdjacentLine(1);
                editor.SetSelection(down, down);
                var back = probe.OffsetOnAdjacentLine(-1);

                var (homeStart, homeEnd) = probe.VisualLineBounds(offset);
                if ((back < homeStart || back > homeEnd) && navFailures.Count < 12)
                    navFailures.Add($"{offset}->{down}->{back} (line {homeStart}..{homeEnd})");
            }
            sb.AppendLine($"  down/up off-line: {navFailures.Count}" +
                          (navFailures.Count > 0 ? "  [" + string.Join(" ", navFailures) + "]" : ""));

            sb.AppendLine("  visual line bounds");
            for (var offset = 0; offset <= length; offset += 97)
            {
                var (from, to) = probe.VisualLineBounds(offset);
                sb.AppendLine($"    {offset,5}: {from}..{to}");
            }

            // Rendered output.
            editor.SetSelection(0, 0);
            var plain = Render(editor, w, h);
            sb.AppendLine($"  ink            {DarkInk(plain, w, h)}");
            sb.AppendLine($"  red run        {ColourInk(plain, w, h, 0xCC, 0x00, 0x00, 60)}");
            sb.AppendLine($"  picture        {ColourInk(plain, w, h, 0x00, 0x80, 0x00, 60)}");

            foreach (var (from, len) in new[] { (0, 9), (40, 120), (300, 400) })
            {
                editor.SelectRange(from, len);
                var painted = Render(editor, w, h);
                sb.AppendLine($"  selection {from}+{len}  {ColourInk(painted, w, h, 0x00, 0x78, 0xD4, 40)}");
            }

            // Spell squiggles, with errors supplied directly rather than from a
            // dictionary, so the report does not depend on the OS word list.
            editor.SetSelection(0, 0);
            editor.SpellErrors = new[]
            {
                new SpellError(2, 7, "Heading"),
                new SpellError(60, 5, "jumps"),
                new SpellError(400, 4, "word"),
            };
            var squiggled = Render(editor, w, h);
            sb.AppendLine($"  squiggles      {ColourInk(squiggled, w, h, 0xE8, 0x11, 0x23, 50)}");
            editor.SpellErrors = Array.Empty<SpellError>();

            sb.AppendLine();
        }

        // Print path: the same layout, drawn per sheet.
        var printer = NewEditor(document, EditorViewMode.Page);
        var pages = printer.PrepareForPrint(96);
        sb.AppendLine($"## print at 96dpi");
        sb.AppendLine($"  pages {pages}");

        var size = printer.PrintPageSize;
        var pw = (int)Math.Ceiling(size.Width);
        var ph = (int)Math.Ceiling(size.Height);

        for (var page = 0; page < Math.Min(pages, 3); page++)
        {
            using var bmp = new RenderTargetBitmap(new PixelSize(pw, ph), new Vector(96, 96));
            using (var ctx = bmp.CreateDrawingContext())
            {
                printer.RenderPageForPrint(ctx, page);
            }

            var pixels = Pixels(bmp, pw, ph);
            sb.AppendLine($"  page {page + 1} ink {DarkInk(pixels, pw, ph)}");
        }

        return sb.ToString();
    }
}
