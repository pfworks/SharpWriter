using System;
using System.Globalization;
using System.IO;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SharpWriter.Model;

namespace SharpWriter;

// Watermarks and page borders (Phase 53) as Word writes them: the watermark a
// VML shape in a paragraph of its own in each of the section's headers (DOCX
// v:shape with v:textpath or v:imagedata, named PowerPlusWaterMarkObject or
// WordPictureWatermark; RTF \shp with gtext or pib), behind the text and
// centred on the margins; the page border w:pgBorders, RTF \pgbrdr.
public static partial class ExportHelper
{
    private static string Pt(double points) => Math.Round(points, 2).ToString(CultureInfo.InvariantCulture);

    /// <summary>A watermark's box in points, for a section's text area, as Word sizes its own.</summary>
    internal static (double Width, double Height) WatermarkBox(Watermark watermark, PageSetup setup) =>
        watermark.BoxSize(setup.ContentWidth, setup.ContentHeight);

    private const string VmlNamespaces =
        "xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" " +
        "xmlns:w10=\"urn:schemas-microsoft-com:office:word\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    /// <summary>Word's WordArt shape type for a text watermark, as Word writes it.</summary>
    private const string TextPathShapeType =
        "<v:shapetype " + VmlNamespaces + " id=\"_x0000_t136\" coordsize=\"21600,21600\" o:spt=\"136\" adj=\"10800\" path=\"m@7,l@8,m@5,21600l@6,21600e\">" +
        "<v:formulas><v:f eqn=\"sum #0 0 10800\"/><v:f eqn=\"prod #0 2 1\"/><v:f eqn=\"sum 21600 0 @1\"/><v:f eqn=\"sum 0 0 @2\"/><v:f eqn=\"sum 21600 0 @3\"/>" +
        "<v:f eqn=\"if @0 @3 0\"/><v:f eqn=\"if @0 21600 @1\"/><v:f eqn=\"if @0 0 @2\"/><v:f eqn=\"if @0 @4 21600\"/><v:f eqn=\"mid @5 @6\"/><v:f eqn=\"mid @8 @5\"/>" +
        "<v:f eqn=\"mid @7 @8\"/><v:f eqn=\"mid @6 @7\"/><v:f eqn=\"sum @6 0 @5\"/></v:formulas>" +
        "<v:path textpathok=\"t\" o:connecttype=\"custom\" o:connectlocs=\"@9,0;@10,10800;@11,21600;@12,10800\" o:connectangles=\"270,180,90,0\"/>" +
        "<v:textpath on=\"t\" fitshape=\"t\"/><v:handles><v:h position=\"#0,bottomRight\" xrange=\"6629,14971\"/></v:handles><o:lock v:ext=\"edit\" text=\"t\" shapetype=\"t\"/></v:shapetype>";

    private static string VmlStyle(double width, double height, bool diagonal, string zIndex) =>
        $"position:absolute;margin-left:0;margin-top:0;width:{Pt(width)}pt;height:{Pt(height)}pt;" + (diagonal ? "rotation:315;" : "") +
        $"z-index:{zIndex};mso-position-horizontal:center;mso-position-horizontal-relative:margin;mso-position-vertical:center;mso-position-vertical-relative:margin";

    private static string Attr(string text) => System.Security.SecurityElement.Escape(text) ?? "";

    /// <summary>The watermark's paragraph, for one of the section's header parts (its picture in that part).</summary>
    private static DocumentFormat.OpenXml.Wordprocessing.Paragraph? BuildDocxWatermark(Watermark watermark, PageSetup setup, HeaderPart part, int number)
    {
        var (width, height) = WatermarkBox(watermark, setup);
        if (width <= 0 || height <= 0) return null;
        string xml;
        if (watermark.Kind == WatermarkKind.Picture)
        {
            if (watermark.Picture is not { Data.Length: > 0 } picture) return null;
            var image = part.AddImagePart(picture.Format.ToLowerInvariant() switch
            {
                "jpeg" or "jpg" => ImagePartType.Jpeg,
                "gif" => ImagePartType.Gif,
                "bmp" => ImagePartType.Bmp,
                _ => ImagePartType.Png,
            });
            using (var stream = new MemoryStream(picture.ToBytes())) image.FeedData(stream);
            var washout = watermark.Washout ? " gain=\"19661f\" blacklevel=\"22938f\"" : "";
            xml = $"<v:shape {VmlNamespaces} id=\"WordPictureWatermark{number}\" o:spid=\"_x0000_s{2050 + number}\" style=\"{VmlStyle(width, height, false, "-251656192")}\" o:allowincell=\"f\">" +
                  $"<v:imagedata r:id=\"{part.GetIdOfPart(image)}\" o:title=\"\"{washout}/></v:shape>";
        }
        else
        {
            if (watermark.Text.Length == 0) return null;
            var fill = watermark.SemiTransparent ? "<v:fill opacity=\".5\"/>" : "";
            var size = watermark.Size > 0 ? Pt(watermark.Size) : "1";
            xml = TextPathShapeType +
                  $"<v:shape {VmlNamespaces} id=\"PowerPlusWaterMarkObject{number}\" o:spid=\"_x0000_s{2049 + number}\" type=\"#_x0000_t136\" style=\"{VmlStyle(width, height, watermark.Diagonal, "-251657216")}\" " +
                  $"o:allowincell=\"f\" fillcolor=\"{watermark.Colour.ToLowerInvariant()}\" stroked=\"f\">{fill}" +
                  $"<v:textpath style=\"font-family:&quot;{Attr(watermark.Font)}&quot;;font-size:{size}pt\" string=\"{Attr(watermark.Text)}\"/>" +
                  "<w10:wrap anchorx=\"margin\" anchory=\"margin\"/></v:shape>";
        }
        return new DocumentFormat.OpenXml.Wordprocessing.Paragraph(
            new DocumentFormat.OpenXml.Wordprocessing.Run(new RunProperties(new NoProof()), new Picture { InnerXml = xml }));
    }

    /// <summary>Puts the section's watermark, if it has one, at the top of a header part it writes.</summary>
    private static void AddDocxWatermark(HeaderPart part, SectionRegion section, ref int number)
    {
        if (section.Format.Watermark is not { } watermark || part.Header is not { } header) return;
        if (BuildDocxWatermark(watermark, section.Setup.Sanitized(), part, ++number) is { } paragraph)
            header.PrependChild(paragraph);
    }

    /// <summary>Word's w:pgBorders for a page border: each side's rule (its width in eighths of a point), how far, which pages.</summary>
    private static PageBorders DocxPageBorders(PageBorder border)
    {
        var borders = new PageBorders();
        if (!border.FromText) borders.OffsetFrom = PageBorderOffsetValues.Page;
        if (border.Pages != PageBorderPages.All)
            borders.Display = border.Pages == PageBorderPages.FirstOnly ? PageBorderDisplayValues.FirstPage : PageBorderDisplayValues.NotFirstPage;
        T Side<T>(double space) where T : BorderType, new() => new()
        {
            Val = border.Style switch
            {
                BorderStyle.Double => BorderValues.Double,
                BorderStyle.Dotted => BorderValues.Dotted,
                BorderStyle.Dashed => BorderValues.Dashed,
                _ => BorderValues.Single,
            },
            Size = (uint)Math.Clamp(Math.Round(border.Width * 8), 2, 96),
            Space = (uint)Math.Clamp(Math.Round(space), 0, 31),
            Color = border.Colour.TrimStart('#'),
        };
        // Word keeps each side's distance to 31 points; from the page's edge they are commonly 24.
        if (border.Has(BoxEdges.Top)) borders.Append(Side<TopBorder>(border.Top));
        if (border.Has(BoxEdges.Left)) borders.Append(Side<LeftBorder>(border.Left));
        if (border.Has(BoxEdges.Bottom)) borders.Append(Side<BottomBorder>(border.Bottom));
        if (border.Has(BoxEdges.Right)) borders.Append(Side<RightBorder>(border.Right));
        return borders;
    }

    // ========================================
    // RTF
    // ========================================

    /// <summary>A colour as RTF shape properties take it: blue, green, red in one number (Word's BGR).</summary>
    private static int ShapeColour(string hex)
    {
        var colour = hex.TrimStart('#');
        if (colour.Length != 6 || !int.TryParse(colour, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return 0xC0C0C0;
        return ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);
    }

    /// <summary>The watermark as Word's RTF has it in a header: a shape behind the text, centred on the margins.</summary>
    private static string RtfWatermark(Watermark watermark, PageSetup setup)
    {
        var (width, height) = WatermarkBox(watermark, setup);
        if (width <= 0 || height <= 0) return "";
        var sb = new StringBuilder();
        void Prop(string name, string value) => sb.Append(@"{\sp{\sn ").Append(name).Append(@"}{\sv ").Append(value).Append("}}");
        var left = (setup.ContentWidth - width) / 2;
        var top = (setup.ContentHeight - height) / 2;
        sb.Append(@"{\shp{\*\shpinst").Append($@"\shpleft{Twip(left)}\shptop{Twip(top)}\shpright{Twip(left + width)}\shpbottom{Twip(top + height)}");
        sb.Append(@"\shpfhdr1\shpbxmargin\shpbxignore\shpbymargin\shpbyignore\shpwr3\shpwrk0\shpfblwtxt1\shpz0\shplid2049");
        if (watermark.Kind == WatermarkKind.Picture)
        {
            if (watermark.Picture is not { Data.Length: > 0 } picture) return "";
            Prop("shapeType", "75");
            Prop("wzName", "WordPictureWatermark1");
            if (watermark.Washout) { Prop("pictureContrast", "19661"); Prop("pictureBrightness", "22938"); }
            var picturePart = new StringBuilder();
            AppendRtfPicture(picturePart, picture with { Width = width, Height = height });
            Prop("pib", picturePart.ToString());
        }
        else
        {
            Prop("shapeType", "136");
            if (watermark.Diagonal) Prop("rotation", (315 * 65536).ToString(CultureInfo.InvariantCulture));
            Prop("gtextUNICODE", EscapeRtf(watermark.Text));
            Prop("gtextSize", ((int)Math.Round((watermark.Size > 0 ? watermark.Size : 1) * 65536)).ToString(CultureInfo.InvariantCulture));
            Prop("gtextFont", EscapeRtf(watermark.Font));
            Prop("fGtext", "1");
            Prop("gtextFStretch", "1");
            Prop("fillColor", ShapeColour(watermark.Colour).ToString(CultureInfo.InvariantCulture));
            if (watermark.SemiTransparent) Prop("fillOpacity", "32768");
            Prop("fLine", "0");
            Prop("wzName", "PowerPlusWaterMarkObject1");
        }
        Prop("posh", "2");
        Prop("posrelh", "0");
        Prop("posv", "2");
        Prop("posrelv", "0");
        Prop("fBehindDocument", "1");
        sb.Append("}}");
        return sb.ToString();
    }

    /// <summary>Word's RTF page border: \pgbrdropt (32 from the page's edge, 1 the first page only, 2 all but the first), then each side.</summary>
    private static string RtfPageBorder(PageBorder border)
    {
        var sb = new StringBuilder();
        var options = (border.FromText ? 0 : 32) + border.Pages switch { PageBorderPages.FirstOnly => 1, PageBorderPages.AllButFirst => 2, _ => 0 };
        sb.Append(@"\pgbrdropt").Append(options);
        var style = border.Style switch
        {
            BorderStyle.Double => @"\brdrdb",
            BorderStyle.Dotted => @"\brdrdot",
            BorderStyle.Dashed => @"\brdrdash",
            _ => @"\brdrs",
        };
        void Side(string control, double space) => sb.Append(control).Append(style).Append($@"\brdrw{Twip(border.Width)}\brsp{Twip(space)}").Append(@"\brdrcf{BORDERCOLOUR}");
        if (border.Has(BoxEdges.Top)) Side(@"\pgbrdrt", border.Top);
        if (border.Has(BoxEdges.Left)) Side(@"\pgbrdrl", border.Left);
        if (border.Has(BoxEdges.Bottom)) Side(@"\pgbrdrb", border.Bottom);
        if (border.Has(BoxEdges.Right)) Side(@"\pgbrdrr", border.Right);
        return sb.ToString();
    }
}
