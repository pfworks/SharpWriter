using System;
using System.IO;
using System.Text;
using SharpWriter.Model;

namespace SharpWriter;

// Web pages (Phase 57): the document as an HTML5 page of its own, as Word's
// Save as Web Page. "Filtered" (Export as Web Page) is the page alone; saved as
// a .html, the page also keeps the document as #Writer saves it, so #Writer
// opens it again with nothing lost, as Word keeps its own in its web pages.
public static partial class ExportHelper
{
    /// <summary>Writes a document as a web page; <paramref name="keep"/> keeps the document in it for #Writer.</summary>
    public static void ExportToHtml(TextDocument document, string outputPath, string documentName = "Document", bool keep = false) =>
        File.WriteAllText(outputPath, HtmlPage(document, documentName, keep), new UTF8Encoding(false));

    /// <summary>The page: its equations drawn in it as SVG, the paths of their glyphs, so no font is needed to see them.</summary>
    public static string HtmlPage(TextDocument document, string documentName = "Document", bool keep = false)
    {
        var resolved = Revisions.Resolved(document);
        return HtmlWriter.Page(resolved, new HtmlPageOptions
        {
            Title = Path.GetFileNameWithoutExtension(documentName),
            Equation = (_, run) => EquationSvg(run),
            Embedded = keep ? DocumentFile.Serialize(document) : null,
        });
    }

    /// <summary>An equation as inline SVG, sized in points, its baseline on the text's; null when it will not typeset.</summary>
    private static string? EquationSvg(SharpWriter.Model.Run run)
    {
        if (run.Equation is not { } equation) return null;
        var size = run.Format.FontSize * (equation.Display ? 1.2 : 1);
        if (EquationRenderer.ToSvg(equation, size, EquationRenderer.ColourOf(run.Format.Foreground)) is not { } drawn) return null;
        var svg = drawn.Svg;
        var start = svg.IndexOf("<svg", StringComparison.Ordinal);
        if (start < 0) return null;
        svg = svg[start..];
        // Sized in points, and lowered so its baseline is the line's: an SVG in the line sits on its bottom edge.
        var descent = Math.Max(0, drawn.Height - drawn.Box.Ascent);
        var label = System.Security.SecurityElement.Escape(equation.Latex);
        var open = svg.IndexOf('>');
        var attributes = $" role=\"img\" aria-label=\"{label}\" style=\"width:{Pt(drawn.Width)}pt;height:{Pt(drawn.Height)}pt;vertical-align:-{Pt(descent)}pt\"";
        return svg[..open] + attributes + svg[open..] + $"<span hidden>{label}</span>";
    }
}
