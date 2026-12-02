using System.Text.RegularExpressions;
using SharpWriter;
using SharpWriter.Model;

namespace exp;

/// <summary>Web pages (57): the document of everything (OdtExport's) as an HTML5 page, its markup sound, and kept whole in a saved one. The page goes to Word and a browser.</summary>
static class HtmlExport
{
    static int _failures;

    static void Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}{(detail.Length > 0 ? "   " + detail : "")}");
        if (!ok) _failures++;
    }

    static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase) { "br", "img", "meta", "hr", "link", "input", "col", "path", "rect", "use", "stop" };

    /// <summary>Whether every element opened is closed, in order: the first that is not, or null.</summary>
    static string? Unbalanced(string html)
    {
        var body = Regex.Replace(html, "<script[^>]*>.*?</script>|<style>.*?</style>|<!DOCTYPE[^>]*>|<!--.*?-->", "", RegexOptions.Singleline);
        var stack = new Stack<string>();
        foreach (Match m in Regex.Matches(body, @"<(/?)([a-zA-Z][a-zA-Z0-9]*)([^>]*?)(/?)>"))
        {
            var name = m.Groups[2].Value.ToLowerInvariant();
            if (m.Groups[4].Value == "/" || Void.Contains(name)) continue;
            if (m.Groups[1].Value == "") { stack.Push(name); continue; }
            if (stack.Count == 0 || stack.Peek() != name) return $"</{name}> where <{(stack.Count > 0 ? stack.Peek() : "nothing")}> is open";
            stack.Pop();
        }
        return stack.Count == 0 ? null : $"<{stack.Peek()}> never closed";
    }

    public static int Go(string directory)
    {
        Console.WriteLine("Web pages (57)");
        var document = OdtExport.Sample();
        // A table of contents first, and a link to a heading, for the ids to be gone to.
        var paragraphs = document.Paragraphs.ToList();
        paragraphs.Insert(0, new Paragraph(new[] { Run.ForToc(new TocContent { Title = "Contents" }) }));
        paragraphs.Insert(2, new Paragraph(new[] { new Run("Back to "), new Run("the report", CharacterFormat.Default with { Link = "#The Garden Report" }), new Run(".") }));
        var withContents = new TextDocument(paragraphs) { Styles = document.Styles, Properties = document.Properties, FinalSection = document.FinalSection };
        withContents.Comments = document.Comments;

        var path = Path.Combine(directory, "web-page.html");
        ExportHelper.ExportToHtml(withContents, path, "web-page.html");
        var html = File.ReadAllText(path);
        Check("HTML5: the doctype, the language, UTF-8, the title and the document's properties in the head",
              html.StartsWith("<!DOCTYPE html>") && html.Contains("<html lang=\"en\">") && html.Contains("<meta charset=\"utf-8\">") &&
              html.Contains("<title>The Garden</title>") && html.Contains("<meta name=\"author\" content=\"A. Gardener\">") && html.Contains("<meta name=\"keywords\" content=\"roses, soil\">"));
        Check("a style sheet: the page for printing, the text's width, each style a class",
              html.Contains("@page { size: 612pt 792pt; margin: 72pt 72pt 72pt 72pt; }") && html.Contains("max-width: 468pt") &&
              html.Contains(".s-normal {") && html.Contains(".s-heading-1 {") && html.Contains("font-family: 'Georgia', serif"));
        Check("its markup sound: every element closed, in order", Unbalanced(html) is null, Unbalanced(html) ?? "");
        Check("a heading with an id, which the contents and a link go to",
              html.Contains("<h1 id=\"the-garden-report\" class=\"s-heading-1\"") && html.Contains("<a href=\"#the-garden-report\">The Garden Report</a>") &&
              Regex.Matches(html, "href=\"#the-garden-report\"").Count >= 2);
        Check("paragraphs say only how they differ from their style; bold and italic as tags",
              Regex.IsMatch(html, "<p class=\"s-normal\"[^>]*>Plain, <b>bold</b>, <i>italic</i>, <u>underlined</u>, <span style=\"color:#C00000\">red</span>") &&
              html.Contains("<sup>2</sup>") && html.Contains("<span style=\"font-variant:small-caps\">small caps</span>"));
        Check("nested lists, numbered and bulleted", Regex.IsMatch(html, @"<ul><li[^>]*>A bullet<ul><li|<ul><li[^>]*>A bullet</li><ul>|<ul><li[^>]*>A bullet") && html.Contains("<ol>"));
        Check("notes linked to the text and back, endnotes in roman as Word's",
              html.Contains("<a href=\"#fn1\" id=\"fnref1\" class=\"sw-note-ref\" role=\"doc-noteref\">1</a>") && Regex.IsMatch(html, "<li id=\"fn1\"><p>(<span[^>]*>)?The footnote[.](</span>)? <a href=\"#fnref1\"") &&
              html.Contains(">i</a></sup>") && html.Contains("role=\"doc-endnotes\""));
        Check("the equation drawn in the page as SVG, labelled with its LaTeX; the picture in the page with its words",
              html.Contains("<span class=\"sw-equation\"><svg") && html.Contains("aria-label=\"E = mc^2\"") && html.Contains("alt=\"a dot\"") && html.Contains("src=\"data:image/png;base64,"));
        Check("the table: header cells, a merged cell, a table in a cell", html.Contains("<th") && html.Contains("colspan=\"2\"") && Regex.Matches(html, "<table").Count == 2);
        Check("hidden text and index marks left out; the page break and the box as style",
              !html.Contains("(hidden)") && html.Contains("break-before:page") && html.Contains("background-color:#EEEEEE"));
        Check("a page exported is filtered: no copy of the document in it", HtmlWriter.Embedded(html) == null);

        var saved = Path.Combine(directory, "web-page-saved.html");
        ExportHelper.ExportToHtml(withContents, saved, "web-page-saved.html", keep: true);
        var kept = HtmlWriter.Embedded(File.ReadAllText(saved));
        Check("saved as a page, it keeps the document whole, to open again as it was",
              kept != null && DocumentFile.Serialize(DocumentFile.Deserialize(kept)) == DocumentFile.Serialize(withContents));
        return _failures;
    }
}
