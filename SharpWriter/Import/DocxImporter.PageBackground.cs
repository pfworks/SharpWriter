using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using SharpWriter.Model;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace SharpWriter.Import;

// Watermarks and page borders (Phase 53), read as Word writes them: the
// watermark a VML shape in a section's header (words on a v:textpath, or a
// picture's v:imagedata), the page border w:pgBorders.
public static partial class DocxImporter
{
    private sealed partial class Reader
    {
        private const string Vml = "urn:schemas-microsoft-com:vml";

        /// <summary>The last section's watermark: a section that takes its headers from the one before takes its watermark too.</summary>
        private Watermark? _lastWatermark;

        private static string? AttributeOf(OpenXmlElement element, string name) =>
            element.GetAttributes().FirstOrDefault(a => a.LocalName == name).Value;

        /// <summary>A VML style's declarations: "width:528pt;rotation:315" by name.</summary>
        private static Dictionary<string, string> StyleOf(string? style)
        {
            var declarations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (style ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = part.IndexOf(':');
                if (colon > 0) declarations[part[..colon].Trim()] = part[(colon + 1)..].Trim().Trim('"').Replace("&quot;", "");
            }
            return declarations;
        }

        /// <summary>A VML length in points: "528pt", "7.3in", "40px", a bare number of points.</summary>
        private static double? Points(string? length)
        {
            if (string.IsNullOrWhiteSpace(length)) return null;
            var match = System.Text.RegularExpressions.Regex.Match(length.Trim(), @"^(-?[\d.]+)\s*(pt|in|px|cm|mm)?$");
            if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) return null;
            return match.Groups[2].Value switch { "in" => v * 72, "px" => v * 0.75, "cm" => v * 72 / 2.54, "mm" => v * 72 / 25.4, _ => v };
        }

        /// <summary>VML's colour names Word writes for its watermark colours, as #RRGGBB; a #colour as it is.</summary>
        private static string ColourOf(string? vml)
        {
            var value = (vml ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (value.StartsWith('#') && value.Length == 7) return value.ToUpperInvariant();
            if (value.StartsWith('#') && value.Length == 4) return ("#" + string.Concat(value[1..].Select(c => $"{c}{c}"))).ToUpperInvariant();
            return value.ToLowerInvariant() switch
            {
                "black" => "#000000", "white" => "#FFFFFF", "gray" or "grey" => "#808080", "red" => "#FF0000", "green" => "#008000",
                "blue" => "#0000FF", "yellow" => "#FFFF00", "maroon" => "#800000", "navy" => "#000080", "olive" => "#808000",
                "purple" => "#800080", "teal" => "#008080", "aqua" => "#00FFFF", "fuchsia" => "#FF00FF", "lime" => "#00FF00",
                _ => "#C0C0C0",   // silver, Word's own
            };
        }

        /// <summary>
        /// A watermark in a header part: Word's PowerPlusWaterMarkObject (words) or
        /// WordPictureWatermark (a picture), or any shape of words or a picture
        /// behind the text centred on the margins. Its size is Auto when it is
        /// the size Auto would give it here.
        /// </summary>
        private Watermark? WatermarkIn(HeaderPart part, PageSetup setup)
        {
            if (part.Header is not { } header) return null;
            foreach (var shape in header.Descendants().Where(e => e.LocalName == "shape" && e.NamespaceUri == Vml))
            {
                var id = AttributeOf(shape, "id") ?? "";
                var style = StyleOf(AttributeOf(shape, "style"));
                var named = id.StartsWith("PowerPlusWaterMarkObject", StringComparison.OrdinalIgnoreCase) || id.StartsWith("WordPictureWatermark", StringComparison.OrdinalIgnoreCase);
                var centred = style.TryGetValue("mso-position-horizontal", out var h) && h == "center" && style.TryGetValue("mso-position-vertical", out var v) && v == "center";
                if (!named && !centred) continue;
                var width = Points(style.GetValueOrDefault("width")) ?? 0;
                var height = Points(style.GetValueOrDefault("height")) ?? 0;
                bool Near(double a, double b) => Math.Abs(a - b) <= Math.Max(2, b * 0.03);

                if (shape.ChildElements.FirstOrDefault(c => c.LocalName == "textpath") is { } path && AttributeOf(path, "string") is { Length: > 0 } words)
                {
                    var pathStyle = StyleOf(AttributeOf(path, "style"));
                    var font = pathStyle.GetValueOrDefault("font-family") is { Length: > 0 } family ? family : "Calibri";
                    var size = Points(pathStyle.GetValueOrDefault("font-size")) ?? 1;
                    var rotation = double.TryParse(style.GetValueOrDefault("rotation"), NumberStyles.Number, CultureInfo.InvariantCulture, out var r) ? r : 0;
                    var opacity = shape.ChildElements.FirstOrDefault(c => c.LocalName == "fill") is { } fill && AttributeOf(fill, "opacity") is { } o
                        ? (o.EndsWith('f') && double.TryParse(o[..^1], NumberStyles.Number, CultureInfo.InvariantCulture, out var fixedPoint) ? fixedPoint / 65536
                           : double.TryParse(o, NumberStyles.Number, CultureInfo.InvariantCulture, out var plain) ? plain : 1)
                        : 1;
                    var watermark = new Watermark
                    {
                        Kind = WatermarkKind.Text,
                        Text = words,
                        Font = font,
                        Colour = ColourOf(AttributeOf(shape, "fillcolor")),
                        SemiTransparent = opacity < 0.95,
                        Diagonal = Math.Abs(rotation) > 1,
                    };
                    if (size > 1) return watermark with { Size = size };
                    var auto = ExportedAutoWidth(watermark, setup);
                    return Near(width, auto) || auto <= 0 ? watermark : watermark with { Size = Math.Round(height) };
                }

                if (shape.ChildElements.FirstOrDefault(c => c.LocalName == "imagedata") is { } data &&
                    Picture(AttributeOf(data, "id"), part, width > 0 ? width : null, height > 0 ? height : null, "") is { } picture)
                {
                    var natural = ImageContent.NaturalSize(picture.PixelWidth, picture.PixelHeight);
                    var watermark = new Watermark
                    {
                        Kind = WatermarkKind.Picture,
                        Picture = picture with { Width = natural.Width, Height = natural.Height },
                        Washout = AttributeOf(data, "gain") != null || AttributeOf(data, "blacklevel") != null,
                    };
                    var (autoWidth, _) = watermark.BoxSize(setup.ContentWidth, setup.ContentHeight);
                    return Near(width, autoWidth) ? watermark : watermark with { Scale = Math.Round(width / natural.Width * 100) };
                }
            }
            return null;
        }

        /// <summary>How wide an Auto text watermark is on this page, as #Writer writes it (and as Word's are, within a few points).</summary>
        private static double ExportedAutoWidth(Watermark watermark, PageSetup setup) =>
            watermark.BoxSize(setup.ContentWidth, setup.ContentHeight).Width;

        /// <summary>The section's watermark: in its headers, the all-pages one first; or the section before's, when it has none of its own.</summary>
        private Watermark? SectionWatermark(W.SectionProperties section, PageSetup setup, int index, Func<string?, OpenXmlPart?> part)
        {
            var references = section.Elements<W.HeaderReference>().ToList();
            if (references.Count == 0) return index > 0 ? _lastWatermark : null;
            foreach (var reference in references.OrderBy(r => r.Type?.InnerText is null or "default" ? 0 : 1))
                if (part(reference.Id?.Value) is HeaderPart header && WatermarkIn(header, setup) is { } found)
                    return _lastWatermark = found;
            return _lastWatermark = null;
        }

        /// <summary>The document's hyphenation from Word's settings (Phase 55): Word's defaults where it says nothing.</summary>
        private static HyphenationSettings HyphenationOf(W.Settings? settings)
        {
            if (settings == null) return HyphenationSettings.Default;
            static bool On(W.OnOffType? element) => element != null && element.Val?.Value != false;
            var zone = settings.GetFirstChild<W.HyphenationZone>()?.Val?.Value is { } twips && double.TryParse(twips, NumberStyles.Number, CultureInfo.InvariantCulture, out var z) ? z / 20 : 18;
            return new HyphenationSettings
            {
                Automatic = On(settings.GetFirstChild<W.AutoHyphenation>()),
                Caps = !On(settings.GetFirstChild<W.DoNotHyphenateCaps>()),
                Zone = zone,
                ConsecutiveLimit = settings.GetFirstChild<W.ConsecutiveHyphenLimit>()?.Val?.Value ?? 0,
            }.Sanitized();
        }

        /// <summary>Line numbers from w:lnNumType (Phase 54): its w:start is one less than the first number; no count, none.</summary>
        private static LineNumbering? LineNumbersOf(W.SectionProperties section)
        {
            if (section.GetFirstChild<W.LineNumberType>() is not { } type) return null;
            var countBy = type.CountBy?.Value ?? 0;
            if (countBy <= 0) return null;
            return new LineNumbering
            {
                CountBy = countBy,
                Start = (type.Start?.Value ?? 0) + 1,
                Distance = double.TryParse(type.Distance?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var twips) ? twips / 20 : 0,
                Restart = type.Restart?.InnerText switch
                {
                    "continuous" => LineNumberRestart.Continuous,
                    "newSection" => LineNumberRestart.EachSection,
                    _ => LineNumberRestart.EachPage,
                },
            }.Sanitized();
        }

        /// <summary>A page border from w:pgBorders: the sides there, the first side's rule for all, as #Writer has one rule.</summary>
        private static PageBorder? PageBorderOf(W.SectionProperties section)
        {
            if (section.GetFirstChild<W.PageBorders>() is not { } borders) return null;
            var sides = new (W.BorderType? Side, BoxEdges Edge)[]
            {
                (borders.TopBorder, BoxEdges.Top), (borders.LeftBorder, BoxEdges.Left), (borders.BottomBorder, BoxEdges.Bottom), (borders.RightBorder, BoxEdges.Right),
            };
            var ruled = sides.Where(s => s.Side?.Val?.InnerText is { } val && val is not ("nil" or "none")).ToList();
            if (ruled.Count == 0) return null;
            var first = ruled[0].Side!;
            double Space(W.BorderType? side) => side?.Space?.Value ?? 24;
            var colour = first.Color?.Value is { Length: 6 } hex && hex != "auto" ? "#" + hex.ToUpperInvariant() : "#000000";
            return new PageBorder
            {
                Edges = ruled.Aggregate(BoxEdges.None, (all, s) => all | s.Edge),
                Style = first.Val!.InnerText switch
                {
                    "double" => BorderStyle.Double,
                    "dotted" => BorderStyle.Dotted,
                    "dashed" or "dashSmallGap" or "dotDash" => BorderStyle.Dashed,
                    _ => BorderStyle.Single,
                },
                Width = Math.Max(0.25, (first.Size?.Value ?? 4) / 8.0),
                Colour = colour,
                FromText = borders.OffsetFrom?.InnerText != "page",
                Top = Space(borders.TopBorder),
                Bottom = Space(borders.BottomBorder),
                Left = Space(borders.LeftBorder),
                Right = Space(borders.RightBorder),
                Pages = borders.Display?.InnerText switch
                {
                    "firstPage" => PageBorderPages.FirstOnly,
                    "notFirstPage" => PageBorderPages.AllButFirst,
                    _ => PageBorderPages.All,
                },
            };
        }
    }
}
