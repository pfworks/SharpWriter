using SharpWriter;
using SharpWriter.Model;

namespace wrap;

/// <summary>
/// Phase 34: a long document's lines formatted ahead on every core. The layout
/// must come out exactly as it does without — every line in the same place,
/// the same length, on the same page — whatever the document holds.
/// </summary>
public static partial class Checks
{
    /// <summary>A long document of most kinds: headings, emphasis, lists, spacing, justified text, columns, a floated picture, a table.</summary>
    static TextDocument LongMixed()
    {
        var styles = StyleSheet.CreateDefault();
        var plain = CharacterFormat.Default;
        var paragraphs = new List<Paragraph>();
        for (var i = 0; i < 260; i++)
        {
            if (i % 40 == 0)
            {
                paragraphs.Add(new Paragraph(new[] { new Run($"Part {i / 40 + 1}", styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1"))));
                continue;
            }
            var format = (i % 7) switch
            {
                1 => ParagraphFormat.Default with { List = ListKind.Bullet },
                2 => ParagraphFormat.Default with { LineSpacing = 1.5 },
                3 => ParagraphFormat.Default with { Alignment = ParagraphAlignment.Justify },
                4 => ParagraphFormat.Default with { IndentLeft = 36, FirstLineIndent = -18 },
                _ => ParagraphFormat.Default,
            };
            var runs = new List<Run>
            {
                new($"Paragraph {i}. ", plain with { Bold = true }),
                new("Words that wrap across the column, ", plain),
                new("some of them italic, ", plain with { Italic = true }),
                new(i % 3 == 0 ? Long : "and a short ending.", plain with { FontSize = i % 5 == 0 ? 18 : 14 }),
            };
            if (i == 75) runs.Insert(1, Run.ForImage(WrapPicture(ImageWrap.Left), plain));   // a float: lines beside it are narrower
            paragraphs.Add(new Paragraph(runs, format));
        }

        // A table partway through, and the last third in two columns.
        var table = TableOperations.BuildTable(77, 3, 2, plain).Paragraphs.Where(p => p.Format.InTable)
            .Select((p, k) => new Paragraph(new[] { new Run($"Cell {k}. " + (k % 2 == 0 ? Long : "Short.")) }, p.Format));
        paragraphs.InsertRange(120, table);
        var split = 180;
        paragraphs[split] = paragraphs[split].WithFormat(paragraphs[split].Format with
        {
            SectionEnd = new SectionFormat { Break = SectionStart.Continuous },
        });
        return new TextDocument(paragraphs)
        {
            Styles = styles,
            FinalSection = new SectionFormat { Break = SectionStart.Continuous, Setup = PageSetup.Default with { Columns = 2 } },
        };
    }

    static ImageContent WrapPicture(ImageWrap wrap)
    {
        // A 2x2 PNG, made by hand.
        byte[] png =
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02, 0x08, 0x02, 0x00, 0x00, 0x00, 0xFD, 0xD4, 0x9A,
            0x73, 0x00, 0x00, 0x00, 0x16, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0xFC, 0xCF, 0xC0, 0xF0,
            0x9F, 0x81, 0xE1, 0x3F, 0x00, 0x15, 0xC6, 0x03, 0xFA, 0x5E, 0x5E, 0x3A, 0x1B, 0x00, 0x00, 0x00,
            0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
        };
        return new ImageContent { Data = Convert.ToBase64String(png), Format = "png", PixelWidth = 2, PixelHeight = 2, Width = 150, Height = 150, Wrap = wrap };
    }

    static void Prefetch()
    {
        Console.WriteLine("A long document's lines formatted ahead (34)");
        foreach (var mode in new[] { EditorViewMode.Page, EditorViewMode.Draft })
        {
            string Layout(bool ahead)
            {
                DocumentEditor.PrefetchEnabled = ahead;
                try
                {
                    var (_, probe) = Laid(LongMixed(), mode);
                    return string.Join("\n", probe.Lines().Select(l => $"{l.Para} {l.AbsStart}-{l.AbsEnd} p{l.Page} {l.X:F2},{l.Y:F2} w{l.Width:F2} h{l.Height:F2}"));
                }
                finally { DocumentEditor.PrefetchEnabled = true; }
            }
            var without = Layout(false);
            var with = Layout(true);
            var lines = without.Split('\n').Length;
            var firstDifference = without.Split('\n').Zip(with.Split('\n')).Select((pair, k) => (pair, k)).FirstOrDefault(x => x.pair.First != x.pair.Second);
            Check($"{mode} view: every line in the same place with lines formatted ahead ({lines} lines)", without == with,
                  without == with ? "" : $"line {firstDifference.k}: {firstDifference.pair.First} / {firstDifference.pair.Second}");
        }
    }
}
