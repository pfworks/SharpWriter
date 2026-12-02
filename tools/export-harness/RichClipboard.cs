using System.Text;
using SharpWriter;
using SharpWriter.Import;
using SharpWriter.Model;

namespace exp;

/// <summary>
/// Rich copy and paste (31): a copy's RTF, as other programs get it, read back
/// as a paste from one would be — every kind of lettering, a heading, a link,
/// a list, a table, a footnote and a picture — and its HTML.
/// </summary>
static class RichClipboard
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    /// <summary>Each run as text and the lettering that matters, paragraph by paragraph.</summary>
    static string Shape(IEnumerable<Paragraph> paragraphs) => string.Join(" ¶ ", paragraphs.Select(p =>
        $"[{p.Format.StyleName}{(p.Format.IsList ? " list" : "")}{(p.Format.InTable ? " cell" : "")}] " +
        string.Join("|", p.Runs.Select(r => r.IsImage ? "picture" : r.IsNote ? "note:" + r.Note!.Text :
            $"{r.Text}{(r.Format.Bold ? "+b" : "")}{(r.Format.Italic ? "+i" : "")}{(r.Format.Underline ? "+u" : "")}" +
            $"{(r.Format.Foreground.Length > 0 ? "+" + r.Format.Foreground : "")}{(r.Format.Link != null ? "→" + r.Format.Link : "")}" +
            $"@{r.Format.FontFamily}/{r.Format.FontSize}"))));

    public static int Go(string directory)
    {
        Console.WriteLine("Rich copy and paste (31)");
        var styles = StyleSheet.CreateDefault();
        var plain = styles.Get(StyleSheet.NormalStyle).Character with { FontFamily = "Georgia", FontSize = 12 };
        var table = TableOperations.BuildTable(7, 1, 2, plain).Paragraphs
            .Where(p => p.Format.InTable).Select((p, i) => new Paragraph(new[] { new Run(i == 0 ? "Spade" : "Fork", plain) }, p.Format)).ToList();
        var paragraphs = new List<Paragraph>
        {
            new(new[] { new Run("Roses", styles.Get("Heading 1").Character) }, StyleSheet.ApplyTo(ParagraphFormat.Default, styles.Get("Heading 1"))),
            new(new Run[]
            {
                new("Prune ", plain), new("hard", plain with { Bold = true }), new(", ", plain), new("early", plain with { Italic = true, Foreground = "#C00000" }),
                new(" and ", plain), new("well", plain with { Underline = true, FontSize = 16 }), new(". ", plain),
                new("A guide", plain with { Link = "https://example.com/roses" }), Run.ForNote(new NoteContent { Kind = NoteKind.Footnote, Paragraphs = new[] { new Paragraph("In March.", plain) } }, plain),
                new(" ", plain), Run.ForImage(Float.TinyPng(), plain),
            }, ParagraphFormat.Default),
            new("Gloves", plain, ParagraphFormat.Default with { List = ListKind.Bullet }),
        };
        paragraphs.AddRange(table);
        paragraphs.Add(new Paragraph("And the end of a para", plain));
        var document = new TextDocument(paragraphs) { Styles = styles };
        var expected = Shape(document.Paragraphs);

        // Copying: the RTF other programs get, its last paragraph's mark left off.
        var rtf = ExportHelper.RtfText(document, "Clipboard", closingMark: false);
        Check("rtf: ASCII, without a mark after the last paragraph", rtf.All(c => c < 128) && !rtf.TrimEnd().TrimEnd('}').TrimEnd().EndsWith(@"\par"),
              rtf[^Math.Min(40, rtf.Length)..].Replace("\r", "").Replace("\n", " "));

        // Pasting it, as from another program: the same.
        var pasted = ClipboardImport.FromRtf(Encoding.ASCII.GetBytes(rtf).Concat(new byte[16]).ToArray(), TextDocument.FromText(""));
        var got = pasted == null ? "nothing" : Shape(pasted.Paragraphs);
        Check("paste of the copy: every paragraph and run as it was", got == expected, got == expected ? "" : $"\n      expected {expected}\n      got      {got}");
        Check("paste of the copy: it ends inside its last paragraph", pasted?.Paragraphs[^1].Text == "And the end of a para");
        Check("paste of the copy: the picture whole", pasted?.Paragraphs.SelectMany(p => p.Runs).FirstOrDefault(r => r.IsImage)?.Image?.Data == Float.TinyPng().Data);

        // A whole-paragraph copy ends with its mark, and so does its paste.
        var whole = ExportHelper.RtfText(new TextDocument(new[] { new Paragraph("Whole.", plain), Paragraph.Empty }) { Styles = styles }, "Clipboard", closingMark: false);
        var wholePaste = ClipboardImport.FromRtf(Encoding.ASCII.GetBytes(whole), TextDocument.FromText(""));
        Check("a whole paragraph copied pastes as one, with its mark", wholePaste?.Paragraphs.Select(p => p.Text).SequenceEqual(new[] { "Whole.", "" }) == true,
              string.Join("|", wholePaste?.Paragraphs.Select(p => p.Text) ?? Array.Empty<string>()));

        // HTML: the same things, as a browser's editor takes them.
        var html = HtmlWriter.Body(document);
        Check("html: heading, emphasis, colour, link, list, table, picture",
              html.StartsWith("<h1") && html.Contains("<b>hard</b>") && html.Contains("<i>early</i>") && html.Contains("color:#C00000") &&
              html.Contains("<a href=\"https://example.com/roses\">") && html.Contains("<ul><li") && html.Contains("<table") &&
              html.Contains("<img src=\"data:image/png;base64,") && html.Contains("font-family:'Georgia';font-size:12pt"));
        var cf = Encoding.UTF8.GetString(HtmlWriter.ClipboardHtml(html));
        Check("html: as Windows' HTML Format", cf.StartsWith("Version:0.9\r\nStartHTML:") && cf.Contains("<!--StartFragment-->" + html + "<!--EndFragment-->"));
        File.WriteAllText(Path.Combine(directory, "clipboard.html"), "<!doctype html><meta charset=\"utf-8\">" + html);
        File.WriteAllText(Path.Combine(directory, "clipboard.rtf"), rtf, Encoding.ASCII);

        Check("copying leaves the document as it was", Shape(document.Paragraphs) == expected);
        return _failures;
    }
}
